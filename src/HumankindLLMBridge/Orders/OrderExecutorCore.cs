using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Amplitude;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Data.World;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Interop.AI;
using Amplitude.Mercury.Sandbox;
using Amplitude.Mercury.Simulation;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using Math = System.Math;
using Stopwatch = System.Diagnostics.Stopwatch;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using UISnapshots = Amplitude.Mercury.Interop.Snapshots;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AIArmy = Amplitude.Mercury.Interop.AI.Entities.Army;

namespace HumankindLLMBridge
{
    // A command can read the current player state and submit at most one native order.
    internal static partial class OrderExecutor
    {
        [ThreadStatic] private static PlayerCommand activeCommand;
        [ThreadStatic] private static bool insideOrderCheck;
        [ThreadStatic] private static string checkIssue;

        // Local pre-dispatch reasons are separate from a native ticket and
        // validation flags. Never expose the contents of a failed selection.
        internal static bool CheckUnavailable(bool busy=false)
        {
            if (insideOrderCheck)checkIssue=busy ? "SnapshotBusy" : "SnapshotUnavailable";
            return false;
        }
        private static GameActionResultDto NoPost(string id,string type,string reason)
        {
            var response=Fail(id,type,reason+". No order sent. Refresh the relevant player panel before deciding.");
            response.OrderResponse=reason;
            return response;
        }
        private static GameActionResultDto NoPost(string id,string type,DispatchWindow refused)
        {
            var result=NoPost(id,type,refused.Refusal);
            if(refused.ExpiryDetail is string detail)result.Message+=" "+detail;
            return result;
        }
        private sealed class PlayerCommand
        {
            internal int Viewer, Turn;
            internal string Load, Id, Type, PathResult;
            internal bool Posted;
            internal volatile bool EnteredPost;
            internal Stopwatch SingleOrderClock;
            internal Func<bool> ExtendedCityLife;
            internal bool Current() => SandboxManager.IsStarted && SnapshotSyncHook.MatchesLoad(Load)
                && AISnapshots.Game?.Turn == Turn;
        }
        private const int DefaultOrderTimeoutMs = 2500;
        private const int MaxRecentActionHistory = 32;
        private static readonly object RecentActionsLock = new object();
        private static readonly Queue<string> RecentActionSummaries = new Queue<string>(MaxRecentActionHistory + 2);

        public static List<string> GetRecentActionSummaries(int maxCount)
        {
            lock (RecentActionsLock)
            {
                var all = RecentActionSummaries.ToArray();
                int take = Math.Min(Math.Max(0, maxCount), all.Length);
                var result = new List<string>(take);
                for (int i = all.Length - 1; i >= all.Length - take; i--)
                {
                    result.Add(all[i]);
                }
                return result;
            }
        }

        private static void RecordRecentAction(int turn, int empireIndex, string actionType, Dictionary<string, string> p, GameActionResultDto res)
        {
            if (string.IsNullOrEmpty(actionType)) return;
            if (actionType.Equals("end_turn", StringComparison.OrdinalIgnoreCase) ||
                actionType.Equals("mark_notification_read", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            string targetHint = ExtractShortParamHint(p);
            string status = res.Succeeded ? "OK" : (res.IsTimeout ? "SENT" : "ERR");

            string line = string.IsNullOrEmpty(targetHint)
                ? $"T{turn} [E{empireIndex}] {actionType} ({status})"
                : $"T{turn} [E{empireIndex}] {actionType}: {targetHint} ({status})";

            lock (RecentActionsLock)
            {
                RecentActionSummaries.Enqueue(line);
                while (RecentActionSummaries.Count > MaxRecentActionHistory)
                    RecentActionSummaries.Dequeue();
            }
        }

        private static string ExtractShortParamHint(Dictionary<string, string> p)
        {
            if (p == null || p.Count == 0) return string.Empty;
            string[] priorityKeys = {
                "factionName", "technologyName", "constructibleName", "civicName", "wonderName",
                "tenetName", "action", "ability", "tileIndex", "armyGuid", "settlementGuid",
                "battleGuid", "otherEmpireIndex" };
            for (int i = 0; i < priorityKeys.Length; i++)
            {
                if (p.TryGetValue(priorityKeys[i], out string val) && !string.IsNullOrWhiteSpace(val))
                {
                    val = val.Trim();
                    return val.Length > 28 ? val.Substring(0, 27) + "..." : val;
                }
            }
            return string.Empty;
        }

        public static GameActionBatchResponse ExecuteBatch(int empireIndex, GameActionBatchRequest request, string expectedLoad = null)
        {
            var gameSnap = AISnapshots.Game;
            int currentTurn = gameSnap != null ? gameSnap.Turn : -1;

            var response = new GameActionBatchResponse
            {
                EmpireIndex = empireIndex,
                Turn = currentTurn
            };

            if (!SandboxManager.IsStarted || gameSnap == null)
            {
                response.Results.Add(new GameActionResultDto
                {
                    ActionId = "batch",
                    ActionType = "batch",
                    Succeeded = false,
                    OrderResponse = "Rejected",
                    Message = "Game sandbox is not started."
                });
                response.FailedCount = 1;
                return response;
            }

            if (request == null || request.Commands == null || request.Commands.Count == 0)
            {
                return response;
            }

            if (request.ExpectedTurn.HasValue && request.ExpectedTurn.Value != currentTurn)
            {
                response.TotalCommands = request.Commands.Count;
                response.FailedCount = request.Commands.Count;
                response.Results.Add(new GameActionResultDto
                {
                    ActionId = "turn-check",
                    ActionType = "turn-check",
                    Succeeded = false,
                    OrderResponse = "Rejected",
                    Message = $"Stale turn: expected Turn {request.ExpectedTurn.Value}, but current game Turn is {currentTurn}."
                });
                return response;
            }

            response.TotalCommands = request.Commands.Count;
            bool anySimOrderSucceeded = false;
            bool mustInvalidateCache = false;

            for (int i = 0; i < request.Commands.Count; i++)
            {
                var cmd = request.Commands[i] ?? new GameActionCommandDto();
                string actionId = !string.IsNullOrEmpty(cmd.ActionId) ? cmd.ActionId : $"cmd-{i + 1}";
                string actionType = (cmd.ActionType ?? string.Empty).Trim();
                Dictionary<string,string> p = null;

                var sw = Stopwatch.StartNew();
                GameActionResultDto res;
                var currentCommand = new PlayerCommand { Viewer=empireIndex, Turn=currentTurn, Load=expectedLoad, Id=actionId, Type=actionType };
                try
                {
                    activeCommand = currentCommand;
                    if (request.Commands.Count==1 && !string.IsNullOrWhiteSpace(cmd.ActionId))
                        currentCommand.SingleOrderClock=BridgeHttpServer.ActiveOrderClock;
                    if (request.ExpectedTurn!=currentTurn || !activeCommand.Current())
                        throw new PlayerInputError("Submit the current player load and turn. No order sent.");
                    p = StrictInput.Parameters(cmd.Parameters);
                    if (actionType.Equals("battle_tactical", StringComparison.OrdinalIgnoreCase) &&
                        (expectedLoad == null || request.ExpectedTurn != currentTurn || request.Commands.Count != 1))
                    {
                        response.Results.Add(Fail(actionId, actionType, "Send a single turn-bound tactical action and refresh."));
                        response.FailedCount++;
                        return response;
                    }
                    res = DispatchSingleCommand(empireIndex, currentTurn, actionId, actionType, p, out bool markedReady, out bool isSimOrder);
                    res.PathResultStatus=activeCommand.PathResult;
                    if (markedReady)
                        response.EmpireMarkedReady = true;
                    if (res.Succeeded && isSimOrder)
                    {
                        anySimOrderSucceeded = true;
                        SnapshotSyncHook.InvalidateCache();
                    }
                    if (isSimOrder && (currentCommand.EnteredPost || res.IsTimeout) &&
                        (res.IsTimeout || res.OutcomeKind == OrderOutcomeKind.PendingOrUnverified ||
                         string.Equals(res.OrderResponse, "Exception", StringComparison.Ordinal)))
                    {
                        mustInvalidateCache = true;
                        SnapshotSyncHook.InvalidateCache();
                    }
                }
                catch (PlayerInputError ex)
                {
                    res=Fail(actionId,actionType,ex.Message);
                    res.OrderResponse="InvalidParameters";
                }
                catch (ArgumentException) when (activeCommand?.Posted!=true)
                {
                    res=Fail(actionId,actionType,"Invalid action arguments. No order sent.");
                    res.OrderResponse="InvalidParameters";
                }
                catch (Exception)
                {
                    if (currentCommand.EnteredPost)
                    {
                        mustInvalidateCache = true;
                        SnapshotSyncHook.InvalidateCache();
                    }
                    res = new GameActionResultDto
                    {
                        ActionId = actionId,
                        ActionType = actionType,
                        Succeeded = false,
                        OrderResponse = "Exception",
                        Message = "The game action did not complete normally. Recheck your own state and refresh before retrying."
                    };
                }
                finally { activeCommand=null; }
                sw.Stop();
                res.DurationMs = sw.Elapsed.TotalMilliseconds;
                RecordRecentAction(currentTurn, empireIndex, actionType, p, res);

                response.Results.Add(res);
                if (res.Succeeded) response.SucceededCount++;
                else response.FailedCount++;
            }

            if (mustInvalidateCache || (anySimOrderSucceeded && !response.EmpireMarkedReady))
            {
                SnapshotSyncHook.InvalidateCache();
            }

            if (anySimOrderSucceeded && response.EmpireMarkedReady)
            {
                // P0-1: Never block POST /actions up to 14s on a synchronous full-world GetOverview(fresh: true).
                // Invalidate cached views immediately so subsequent reads capture fresh state asynchronously.
                SnapshotSyncHook.InvalidateCache();
            }

            return response;
        }
        private static GameActionResultDto DispatchSingleCommand(
            int empireIndex,
            int currentTurn,
            string actionId,
            string actionType,
            Dictionary<string, string> p,
            out bool markedReady,
            out bool isSimOrder)
        {
            markedReady = false;
            isSimOrder = true;
            string key = actionType.ToLowerInvariant();
            GameActionResultDto ownershipFailure = ValidateOwnOnlyEntities(empireIndex, actionId, actionType, key, p);
            if (ownershipFailure != null)
            {
                isSimOrder = false;
                return ownershipFailure;
            }

            return TryDispatchProgressionAndEvents(empireIndex, currentTurn, actionId, actionType, key, p, ref isSimOrder)
                ?? TryDispatchSettlementAndEconomy(empireIndex, currentTurn, actionId, actionType, key, p, ref isSimOrder)
                ?? TryDispatchMilitaryAndCombat(empireIndex, currentTurn, actionId, actionType, key, p, ref isSimOrder)
                ?? TryDispatchDiplomacyAndCongress(empireIndex, currentTurn, actionId, actionType, key, p, ref isSimOrder)
                ?? TryDispatchMetaAndTurnControl(empireIndex, currentTurn, actionId, actionType, key, p, ref markedReady, ref isSimOrder)
                ?? HandleUnknownAction(actionId, actionType, ref isSimOrder);
        }

        private static GameActionResultDto HandleUnknownAction(string actionId, string actionType, ref bool isSimOrder)
        { isSimOrder = false; return Fail(actionId, actionType, $"Unknown ActionType '{actionType}'. See manual 06_action_tools_and_protocol_reference.md."); }

        private static GameActionResultDto TryDispatchMetaAndTurnControl(
            int empireIndex, int currentTurn, string actionId, string actionType, string key,
            Dictionary<string, string> p, ref bool markedReady, ref bool isSimOrder)
        {
            switch (key)
            {
                // =========================================================================
                // Family 7: Cognitive Scratchpad, Diplomatic Telegrams & Turn Completion
                // =========================================================================
                case "create_map_ping":
                case "acknowledge_map_ping":
                case "destroy_map_ping":
                    return SubmitMapPing(empireIndex,currentTurn,actionId,actionType,p);

                case "send_diplomatic_telegram":
                {
                    isSimOrder = false;
                    int recipient = RequireInt(p, "recipientEmpireIndex");
                    string subject = GetString(p, "subject", string.Empty);
                    string message = RequireString(p, "message");
                    var (ok, err, tg) = DiplomaticTelegramBus.SendTelegram(new SendTelegramRequest
                    {
                        SenderEmpireIndex = empireIndex,
                        RecipientEmpireIndex = recipient,
                        Subject = subject,
                        Message = message
                    }, currentTurn,activeCommand?.Load,out bool contactBusy);
                    return new GameActionResultDto
                    {
                        ActionId = actionId,
                        ActionType = actionType,
                        Succeeded = ok,
                        OrderType = "DiplomaticTelegram",
                        FailureCode = contactBusy ? "ContactReadBusy" : null,
                        OrderResponse = "NotGameOrder",
                        Message = ok ? $"Telegram sent (Recipient={tg.RecipientEmpireIndex})." : err
                    };
                }

                case "update_strategic_scratchpad":
                {
                    isSimOrder = false;
                    p.TryGetValue("strategicGoals", out string goals);
                    p.TryGetValue("grudgeAndPromiseLedger", out string ledger);
                    p.TryGetValue("turnNote", out string note);
                    var pad = DiplomaticTelegramBus.UpdateScratchpad(empireIndex, currentTurn, goals, ledger, note);
                    return new GameActionResultDto
                    {
                        ActionId = actionId,
                        ActionType = actionType,
                        Succeeded = true,
                        OrderType = "EmpireMemoryScratchpad",
                        OrderResponse = "NotGameOrder",
                        Message = $"Scratchpad updated at Turn {pad.UpdatedTurn} (Notes={pad.RecentTurnNotes.Count})."
                    };
                }

                case "end_turn":
                {
                    if (p.Count!=0) throw new PlayerInputError("end_turn has no parameters.");
                    var scope=SnapshotSyncHook.CacheKey;
                    var res = PostAndWaitOrder(empireIndex, actionId, actionType, new OrderEmpireReady(), stillCurrent:ReadyLifeReview(empireIndex,currentTurn,scope));
                    markedReady = res.Succeeded;
                    res.PathResultStatus=activeCommand.PathResult;
                    if (markedReady) LlmTurnBarrierController.RecordAcceptedReady(empireIndex, currentTurn, scope);
                    return res;
                }
                default:
                    return null;
            }
        }

        private static GameActionResultDto PostAndWaitOrder(int empireIndex, string actionId, string actionType, Order order, int timeoutMs = DefaultOrderTimeoutMs, Func<bool> stillCurrent = null)
        {
            var command=activeCommand;
            if (command==null || command.Viewer!=empireIndex || command.Id!=actionId ||
                !string.Equals(command.Type,actionType,StringComparison.OrdinalIgnoreCase) || command.Posted)
                return Fail(actionId,actionType,"A new player command is required for this order.");
            command.Posted=true;
            string orderTypeName = order.GetType().Name;
            PostOrderTicket ticket = null;
            var lease=new TicketLease<PostOrderTicket>(t=>t.Close());
            var window=new DispatchWindow(timeoutMs,SnapshotSyncHook.PublicationWaitMs);
            bool enteredPost=false;
            string CheckCurrent()
            {
                // Unity must never wait on the AI snapshot mutex. A later frame
                // must review the same player, turn, load and selection again.
                insideOrderCheck=true;
                checkIssue=null;
                try
                {
                    if (!command.Current())return "PlayerTurnUnavailable";
                    if (stillCurrent!=null && !stillCurrent())return checkIssue??"SelectionUnconfirmed";
                    return null;
                }
                finally { insideOrderCheck=false; checkIssue=null; }
            }
            void PostOnce()
            {
                LlmTurnBarrierController.BeginPlayerOrder(order);
                try { enteredPost=true; command.EnteredPost=true; ticket = SandboxManager.PostAndTrackOrder(order, empireIndex); }
                finally { LlmTurnBarrierController.EndPlayerOrder(); }
                lease.Publish(ticket);
                SandboxManager.RaiseTicketsFromCallingThread(false);
            }
            try
            {
                Plugin.StartMainThreadCoroutine(window.Run(CheckCurrent,PostOnce));
                var status=window.Wait();
                if (status==DispatchWindow.Result.InFlight)
                {
                    return new GameActionResultDto
                    {
                        ActionId = actionId,
                        ActionType = actionType,
                        Succeeded = false,
                        OrderType = orderTypeName,
                        OrderResponse = "Timeout",
                        OutcomeKind = OrderOutcomeKind.PendingOrUnverified,
                        IsTimeout = true,
                        Message = $"Order dispatch was still in progress after {timeoutMs} ms. Verify this seat before retrying."
                    };
                }

                var notSent=window.Refusal!=null?window:null;
                if (notSent!=null)return NoPost(actionId,actionType,notSent);
                Exception postError=window.Error;
                if (!enteredPost && (postError is ArgumentException || postError is PlayerInputError))
                {
                    var invalid=Fail(actionId,actionType,"Invalid action arguments. No order sent.");
                    invalid.OrderResponse="InvalidParameters";
                    return invalid;
                }
                if (!enteredPost && postError!=null)
                    return NoPost(actionId,actionType,"DispatchCheckFailed");
                if (postError != null)
                {
                    return new GameActionResultDto
                    {
                        ActionId = actionId,
                        ActionType = actionType,
                        Succeeded = false,
                        OrderType = orderTypeName,
                        OrderResponse = "Exception",
                        OutcomeKind = OrderOutcomeKind.PendingOrUnverified,
                        Message = "Dispatch raised an exception. Check your own current state before retrying."
                    };
                }

                if (ticket == null)
                {
                    return new GameActionResultDto
                    {
                        ActionId = actionId,
                        ActionType = actionType,
                        Succeeded = false,
                        OrderType = orderTypeName,
                        OrderResponse = "NullTicket",
                        OutcomeKind = OrderOutcomeKind.PendingOrUnverified,
                        Message = "SandboxManager.PostAndTrackOrder returned null."
                    };
                }

                var sw = Stopwatch.StartNew();
                int sleepMs = 8;
                while (!ticket.IsDone && sw.ElapsedMilliseconds < timeoutMs)
                {
                    MainThreadWork.RequestTicketPump();
                    if (ticket.IsDone) break;
                    Thread.Sleep(sleepMs);
                    if (sleepMs < 32) sleepMs *= 2;
                }

                if (!ticket.IsDone)
                {
                    return new GameActionResultDto
                    {
                        ActionId = actionId,
                        ActionType = actionType,
                        Succeeded = false,
                        OrderType = orderTypeName,
                        OrderResponse = "Timeout",
                        OutcomeKind = OrderOutcomeKind.PendingOrUnverified,
                        IsTimeout = true,
                        Message = $"Order did not complete within {timeoutMs} ms; order may have been applied — verify state before retry (do not blindly re-submit)."
                    };
                }
                PostOrderResponse result = ticket.Result; bool ok = result == PostOrderResponse.Valid;
                if (ok && order is OrderCreateBattle direct)OwnDistrictEngagement.Accepted(direct,empireIndex,ticket);
                var dto = new GameActionResultDto
                {
                    ActionId = actionId,
                    ActionType = actionType,
                    Succeeded = ok,
                    OrderType = orderTypeName,
                    OrderResponse = result.ToString(),
                    PostOrderResponse = result.ToString(),
                    PostOrderResponseValue = (byte)result,
                    // Bridge side has no state-diff evidence yet: a Valid ticket is never reported as Applied here;
                    // the orchestrator upgrades it to Applied only after a confirmed simulation state diff.
                    OutcomeKind = ok ? OrderOutcomeKind.PendingOrUnverified : OrderOutcomeKind.Failed,
                    Message = ok ? $"Order {orderTypeName} accepted (Valid)." : BuildOrderFailureMessage(orderTypeName, result)
                };
                if (!ok && command.Current())
                    EnrichFailureOnMainThread(dto,empireIndex,order,command,stillCurrent);
                return dto;
            }
            finally
            {
                lease.Dispose();
            }
        }

        private static AIEmpire FindMajorEmpire(int empireIndex)
        {
            object mutex = SandboxAccess.GetAiApiMutex();
            bool taken = false;
            try
            {
                if (mutex == null || empireIndex < 0) return null;
                int timeout = insideOrderCheck || MainThreadWork.IsInsideDispatchedWork ? 0 : 500;
                Monitor.TryEnter(mutex, timeout, ref taken);
                if (!taken || !ReferenceEquals(mutex, SandboxAccess.GetAiApiMutex()))
                {
                    if (!taken) PlayerRequest.NotifyDispatchBusy();
                    CheckUnavailable(!taken);
                    return null;
                }
                var gameSnap = AISnapshots.Game;
                if (gameSnap?.MajorEmpires == null) return null;
                for (int i = 0; i < gameSnap.MajorEmpires.Length; i++)
                {
                    var me = gameSnap.MajorEmpires[i];
                    if (me != null && me.EmpireIndex == empireIndex)
                        return me;
                }
                return null;
            }
            finally
            {
                if (taken) Monitor.Exit(mutex);
            }
        }

        private static AIArmy FindOwnArmy(int empireIndex, ulong armyGuid) =>
            FindOwnArmy(empireIndex, armyGuid, out _);

        private static AIArmy FindOwnArmy(int empireIndex, ulong armyGuid, out bool mutexBusy)
        {
            mutexBusy = false;
            object mutex = SandboxAccess.GetAiApiMutex();
            bool taken = false;
            try
            {
                if (mutex==null || armyGuid==0 || empireIndex<0) return null;
                int timeout=insideOrderCheck || MainThreadWork.IsInsideDispatchedWork ? 0 : 500;
                Monitor.TryEnter(mutex,timeout,ref taken);
                if (!taken || !ReferenceEquals(mutex,SandboxAccess.GetAiApiMutex()))
                {
                    if (!taken)
                    {
                        mutexBusy = true;
                        PlayerRequest.NotifyDispatchBusy();
                    }
                    CheckUnavailable(!taken);
                    return null;
                }
                var me = FindMajorEmpire(empireIndex);
                if (me?.Armies == null) return null;
                AIArmy match=null;
                foreach (var a in me.Armies)
                {
                    if (a == null || (ulong)a.SimulationEntityGUID != armyGuid)continue;
                    if (a.EmpireIndex!=empireIndex || match!=null)return null;
                    match=a;
                }
                return match;
            }
            finally
            {
                if (taken) Monitor.Exit(mutex);
            }
        }

        private static int? ResolveOptionalTileIndex(Dictionary<string, string> p)
        {
            bool byIndex=p.ContainsKey("tileIndex");
            bool byCoords=p.ContainsKey("row") || p.ContainsKey("column");
            if (!byIndex && !byCoords) return null; // absence, never submitted as a concrete tile
            int index=byIndex ? StrictInput.NonNegative(p,"tileIndex") : -1;
            int col=byCoords ? StrictInput.NonNegative(p,"column") : -1;
            int row=byCoords ? StrictInput.NonNegative(p,"row") : -1;
            var tiles=AISnapshots.World?.Tiles;
            if (!byIndex) index=new WorldPosition(col,row).ToTileIndex();
            if (tiles==null || index<0 || index>=tiles.Length ||
                (byCoords && (tiles[index].WorldPosition.Column!=col || tiles[index].WorldPosition.Row!=row)))
                throw new PlayerInputError("Invalid or conflicting tile coordinates.");
            return index;
        }

        private static int ResolveRequiredTileIndex(Dictionary<string,string> p)
        {
            int? index=ResolveOptionalTileIndex(p);
            if (!index.HasValue) throw new PlayerInputError("Specify tileIndex or column and row.");
            return index.Value;
        }

        private static WorkplaceTypes ParseWorkplaceEnum(string raw) => ParseEnumRequired<WorkplaceTypes>(raw);
        private static ulong ResolveSettlementGuid(Dictionary<string,string> p) => RequireUlong(p,"settlementGuid");

        private static bool NarrativeCurrent(int empireIndex,ulong id,int choice)
        {
            var snap=AISnapshots.NarrativeEvents;
            if (snap?.NarrativeEventInfo.Data==null || snap.DataPerInfo==null ||
                snap.NarrativeEventInfo.Length>snap.NarrativeEventInfo.Data.Length ||
                snap.NarrativeEventInfo.Length>snap.DataPerInfo.Length)return false;
            int matched=0;
            for (int i=0;i<snap.NarrativeEventInfo.Length;i++)
            {
                var info=snap.NarrativeEventInfo[i];
                if (info.PoolAllocationIndex < 0 || info.EmpireIndex!=empireIndex || info.Choice!=-1 ||
                    info.SimulationEntityGUID!=id)continue;
                var definition=snap.DataPerInfo[i].Definition;
                if (!CompleteHumanStateExtractor.PlayerNarrativeMenu(info,i,empireIndex,definition) ||
                    choice<0 || choice>=definition.Choices.Length || definition.Choices[choice]==null ||
                    info.GetFailureFlags((short)choice)!=Amplitude.Mercury.Data.Simulation.FailureFlags.None ||
                    ++matched!=1) return false;
            }
            return matched==1;
        }

        private static bool MatchingOsmosisPopup(int viewer,int turn,string id,Order order)
        {
            var snap=AISnapshots.Culture;
            if (!PlayerEventIdentity.Opaque(id) || snap?.CulturalOsmosisEventInfo.Data==null ||
                snap.CulturalOsmosisEventInfo.Length>snap.CulturalOsmosisEventInfo.Data.Length)return false;
            int index=-1;
            for (int i=0;i<snap.CulturalOsmosisEventInfo.Length;i++)
            {
                var r=snap.CulturalOsmosisEventInfo[i];
                if (r.PoolAllocationIndex!=i || r.ReceivingEmpireIndex!=viewer || !r.IsAChoice() ||
                    id!=SandboxOrderDiagnostics.PopupToken(viewer,turn,r))continue;
                if (index>=0)return false;
                index=i;
            }
            if (index<0 || !SandboxOrderDiagnostics.ReadPopupChecks(viewer,turn,index,id,out var buy,out var discard))return false;
            // Bind the private native slot only under SocietyCurrent at final dispatch.
            if (order is OrderPurchaseCulturalOsmosisEvent purchase && buy==true)
                purchase.CulturalOsmosisEventIndex=index;
            else if (order is OrderDiscardCulturalOsmosisEvent decline && discard==true)
                decline.CulturalOsmosisEventIndex=index;
            else return false;
            return true;
        }

        private static string RequireString(Dictionary<string,string> p,string key) => StrictInput.Text(p,key);
        private static bool RequireBool(Dictionary<string,string> p,string key) => StrictInput.Flag(p,key);
        private static int RequireInt(Dictionary<string,string> p,string key) => StrictInput.Integer(p,key);
        private static ulong RequireUlong(Dictionary<string,string> p,string key) => StrictInput.Guid(RequireString(p,key),key);
        private static TEnum ParseEnumRequired<TEnum>(string raw) where TEnum:struct,Enum => StrictInput.Named<TEnum>(raw);

        private static string GetString(Dictionary<string,string> p,string key,string missing) =>
            p.ContainsKey(key) ? RequireString(p,key) : missing;
        private static int GetInt(Dictionary<string,string> p,string key,int missing) =>
            p.ContainsKey(key) ? RequireInt(p,key) : missing;
        private static ulong GetUlong(Dictionary<string,string> p,string key,ulong missing) =>
            p.ContainsKey(key) ? RequireUlong(p,key) : missing;
        private static bool GetBool(Dictionary<string,string> p,string key,bool missing) =>
            p.ContainsKey(key) ? RequireBool(p,key) : missing;

        private static SimulationEntityGUID[] ParseGuidList(string csv) =>
            Array.ConvertAll(StrictInput.Identifiers(csv,"unitGuids"),id=>new SimulationEntityGUID(id));

        private static StaticString[] ParseStaticStringList(string csv)
        {
            var parts=csv.Split(',');
            return Array.ConvertAll(parts,s=>string.IsNullOrWhiteSpace(s)
                ? throw new PlayerInputError("Empty definition in list.") : new StaticString(s.Trim()));
        }
    }
}
