using System.Net;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    internal static void RunDeepRound04LocksAndVerificationTests(Action<string, Action> Run)
    {
        Run("Round04-1: CityRead.Locked & SocietyCurrent use 500ms worker timeout + NotifyDispatchBusy, and Wonder/NativeExtras previews retry busy locks off the main thread", () =>
        {
            string settle = V065Code("src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.cs");
            int cityReadStart = settle.IndexOf("internal static class CityRead", StringComparison.Ordinal);
            Assert(cityReadStart > 0, "CityRead class not found in SettlementAndEconomyOrders.cs");
            string cityReadBody = settle[cityReadStart..];
            int notifyPos = cityReadBody.IndexOf("PlayerRequest.NotifyDispatchBusy()", StringComparison.Ordinal);
            int checkPos = cityReadBody.IndexOf("OrderExecutor.CheckUnavailable(busy: true)", StringComparison.Ordinal);
            Assert(settle.Contains("internal static bool InsideOrderCheck => insideOrderCheck;", StringComparison.Ordinal) &&
                   cityReadBody.Contains("(OrderExecutor.InsideOrderCheck || MainThreadWork.IsInsideDispatchedWork) ? 0 : 500", StringComparison.Ordinal) &&
                   cityReadBody.Contains("Monitor.TryEnter(mutex, timeout, ref taken)", StringComparison.Ordinal) &&
                   cityReadBody.Contains("out bool mutexBusy", StringComparison.Ordinal) &&
                   notifyPos > 0 && checkPos > notifyPos,
                "CityRead.Locked must use 0ms on main-thread/order-check, 500ms on worker threads, expose mutexBusy, and call PlayerRequest.NotifyDispatchBusy() before CheckUnavailable(busy: true).");

            string prog = V065Code("src/HumankindLLMBridge/Orders/ProgressionAndEventsOrders.cs");
            int socStart = prog.IndexOf("private static bool SocietyCurrent", StringComparison.Ordinal);
            int socEnd = prog.IndexOf("private static bool TenetCurrent", socStart, StringComparison.Ordinal);
            Assert(socStart > 0 && socEnd > socStart, "SocietyCurrent not found in ProgressionAndEventsOrders.cs");
            string socBody = prog[socStart..socEnd];
            int socNotify = socBody.IndexOf("PlayerRequest.NotifyDispatchBusy()", StringComparison.Ordinal);
            int socCheck = socBody.IndexOf("if (!taken)return CheckUnavailable(busy:true);", StringComparison.Ordinal);
            Assert(socBody.Contains("(insideOrderCheck || MainThreadWork.IsInsideDispatchedWork) ? 0 : 500", StringComparison.Ordinal) &&
                   socBody.Contains("Monitor.TryEnter(mutex,0,ref taken)", StringComparison.Ordinal) &&
                   socBody.Contains("Monitor.TryEnter(mutex,timeout,ref taken)", StringComparison.Ordinal) &&
                   socNotify > 0 && socCheck > socNotify,
                "SocietyCurrent must use 0ms inside order check / dispatched work, 500ms on worker threads, and call PlayerRequest.NotifyDispatchBusy() before CheckUnavailable(busy:true).");

            string wonder = V065Code("src/HumankindLLMBridge/Orders/WonderPlacementPreviewOrders.cs");
            var phaseCode=System.Text.RegularExpressions.Regex.Replace(wonder,@"\s+", "");
            Assert(wonder.Contains("out status, out bool dispatchBusy", StringComparison.Ordinal) &&
                   (wonder.Contains("CityRead.Locked(Project, out projectedBusy)", StringComparison.Ordinal) ||
                    wonder.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(Project,", StringComparison.Ordinal)) &&
                   wonder.Contains("MainThreadWork.IsInsideDispatchedWork", StringComparison.Ordinal) &&
                   wonder.Contains("Thread.Sleep(TransientDispatchRetryDelayMs)", StringComparison.Ordinal) &&
                   phaseCode.Contains("boolPrepare(){Volatile.Write(refcheckedSelection,true);boolselected=CityRead.Locked(Current,outboolmutexBusy);"+
                       "if(mutexBusy)Volatile.Write(refcheckedSelection,false);returnselected&&dispatchClock.ElapsedMilliseconds<timeoutMs;}", StringComparison.Ordinal) &&
                   phaseCode.Contains("PreviewLockRetry.TryReadPlayerRequestWithRetry(engineRequest,request.ExpectedTurn.Value,request.LoadId,"+
                       "Prepare,outstatus,outbooldispatchBusy,timeoutMs,TransientDispatchRetryCount,TransientDispatchRetryDelayMs,waitForDispatchMutex:true);"+
                       "if(!completed&&dispatchBusy&&status==Unavailable)status=DispatchUnavailable;"+
                       "if(dispatchClock.ElapsedMilliseconds>=timeoutMs)returnFailedProjectReply(response,Timeout);"+
                       "if(!completed&&status==DispatchUnavailable){if(!SnapshotSyncHook.MatchesLoad(request.LoadId))status=Stale;"+
                       "elseif(Volatile.Read(refcheckedSelection))status=Incomplete;}response.RequestStatus=status;", StringComparison.Ordinal) &&
                   phaseCode.Contains("if(projectedRan||Volatile.Read(refenteredProjection)||MainThreadWork.IsInsideDispatchedWork||"+
                       "projectClock.ElapsedMilliseconds>=timeoutMs)break;", StringComparison.Ordinal),
                "Wonder previews must retain pre-dispatch mutex retries and stop on entry, timeout or a changed load.");

            string extras = V065Code("src/HumankindLLMBridge/Orders/NativeExtrasPreviews.cs");
            Assert(extras.Contains("TryCheckScopeLockedWithRetry", StringComparison.Ordinal) &&
                   extras.Contains("CityRead.Locked(predicate, out busy)", StringComparison.Ordinal) &&
                   extras.Contains("MainThreadWork.IsInsideDispatchedWork", StringComparison.Ordinal) &&
                   extras.Contains("scopeBusy ? DispatchUnavailable : OutOfScope", StringComparison.Ordinal) &&
                   extras.Contains("ReadWithTransientRetry(req, turn, q.LoadId, Current, out string status)", StringComparison.Ordinal),
                "NativeExtrasPreviews must retry worker-thread scope checks on mutex contention (reporting DispatchUnavailable instead of false OutOfScope) and keep ReadWithTransientRetry.");
        });

        Run("Round04-2: ValidationReadings surfaces Accepted=false verdicts & per-unit OwnUnitId attribution while preserving standard EngineFailureFlags formatting", () =>
        {
            // (a) Accepted=false with null / empty / whitespace EngineFailureFlags is never blank.
            foreach (List<string>? emptyFlags in new List<string>?[] { null, new(), new() { "  " } })
            {
                var agencyReject = new GameActionResultDto
                {
                    ActionId = "ewc-1",
                    ActionType = "start_empire_wide_construction",
                    Succeeded = false,
                    OrderResponse = "Invalid",
                    PostOrderResponse = "Invalid",
                    Message = "Order OrderStartEmpireWideConstruction failed (Invalid).",
                    EngineFailureFlags = emptyFlags,
                    ValidationReadings = new List<OrderValidationReading>
                    {
                        new()
                        {
                            Source = "DepartmentOfIndustry.ValidateOrderStartEmpireWideConstruction",
                            Accepted = false
                        }
                    }
                };
                string diag = SimulationOrderToolHandler.FormatValidationDiagnostics(agencyReject);
                Assert(diag.Contains("DepartmentOfIndustry.ValidateOrderStartEmpireWideConstruction: Accepted=false", StringComparison.Ordinal),
                    $"Expected structured source verdict when EngineFailureFlags is empty. Got: '{diag}'");

                string hard = SimulationOrderToolHandler.FormatHardFailure(
                    new GameActionCommandDto { ActionId = "ewc-1", ActionType = "start_empire_wide_construction" },
                    agencyReject);
                Assert(hard.Contains("DepartmentOfIndustry.ValidateOrderStartEmpireWideConstruction: Accepted=false", StringComparison.Ordinal),
                    $"FormatHardFailure must surface Accepted=false validation reading. Got: '{hard}'");
            }

            // (b) QueueExecution surfaces Validate(agency) Accepted=false for rejected queue steps.
            var qView = ExplicitQueueView();
            var qPlan = EditableQueueToolHandler.MakeQueuePlan(
                qView, "q1", new Dictionary<string, string> { ["op"] = "add", ["cityId"] = "791", ["item"] = "Workshop" }, research: false);
            var qRes = EditableQueueToolHandler.ExecuteSteps(
                qView, qPlan, (_, _) => Task.CompletedTask,
                cmd => Task.FromResult(new GameActionResultDto
                {
                    ActionId = cmd.ActionId,
                    ActionType = cmd.ActionType,
                    Succeeded = false,
                    OrderType = "OrderStartEmpireWideConstruction",
                    OrderResponse = "Invalid",
                    Message = "Rejected by department.",
                    EngineFailureFlags = null,
                    ValidationReadings = new List<OrderValidationReading>
                    {
                        new() { Source = "DepartmentOfIndustry.ValidateOrderStartEmpireWideConstruction", Accepted = false }
                    }
                }),
                _ => Task.FromResult<EmpireCompleteHumanView?>(null),
                CancellationToken.None).GetAwaiter().GetResult();
            Assert(!qRes.Succeeded &&
                   qRes.Feedback.Contains("DepartmentOfIndustry.ValidateOrderStartEmpireWideConstruction: Accepted=false", StringComparison.Ordinal),
                $"QueueExecution must surface Accepted=false verdict when EngineFailureFlags is absent. Got:\n{qRes.Feedback}");

            // (c) Multi-unit OwnUnitId attribution identifies only failing units and skips clean units.
            var multiUnitRes = new GameActionResultDto
            {
                ActionId = "heal-1",
                ActionType = "heal_units",
                Succeeded = false,
                OrderType = "OrderHealUnits",
                OrderResponse = "Invalid",
                PostOrderResponse = "Invalid",
                Message = "Order OrderHealUnits failed (Invalid).",
                EngineFailureFlags = new List<string> { "FullLifeUnitCantBeHealed", "NotEnoughMoney", "UnitLocked" },
                ValidationReadings = new List<OrderValidationReading>
                {
                    new() { Source = "DepartmentOfDefense.ValidateOrderHealUnits", Accepted = false },
                    new() { Source = "ArmyActionHelper.FillHealUnitsFailures", Masks = new List<EngineFlags> { new() { MaskHex = "0x0", Names = Array.Empty<string>() } } },
                    new() { Source = "ArmyActionHelper.FillHealUnitsFailuresPerUnit", OwnUnitId = 101UL, Masks = new List<EngineFlags> { new() { MaskHex = "0x0", Names = Array.Empty<string>() } } },
                    new() { Source = "ArmyActionHelper.FillHealUnitsFailuresPerUnit", OwnUnitId = 102UL, Masks = new List<EngineFlags> { new() { MaskHex = "0x8", Names = new[] { "FullLifeUnitCantBeHealed" } } } },
                    new() { Source = "ArmyActionHelper.FillHealUnitsFailuresPerUnit", OwnUnitId = 103UL, Masks = new List<EngineFlags> { new() { MaskHex = "0x18", Names = new[] { "NotEnoughMoney", "UnitLocked" } } } }
                }
            };
            string unitDiag = SimulationOrderToolHandler.FormatValidationDiagnostics(multiUnitRes);
            Assert(unitDiag.Contains("unit=102: FullLifeUnitCantBeHealed", StringComparison.Ordinal) &&
                   unitDiag.Contains("unit=103: NotEnoughMoney|UnitLocked", StringComparison.Ordinal) &&
                   !unitDiag.Contains("unit=101", StringComparison.Ordinal),
                $"Per-unit diagnostics must attribute failing units and omit clean unit 101. Got: '{unitDiag}'");

            // End-to-end SimulationOrderToolHandler failure path surfaces both EngineFailureFlags & ValidationReadings.
            var simView = FieldView();
            var http = new ScriptedObservations();
            http.Add(new GameActionBatchResponse
            {
                Turn = simView.Meta.Turn,
                EmpireIndex = simView.Meta.EmpireIndex,
                TotalCommands = 1,
                FailedCount = 1,
                Results = new List<GameActionResultDto>
                {
                    new()
                    {
                        ActionId = "sel-unit",
                        ActionType = "toggle_auto_explore",
                        Succeeded = false,
                        OrderResponse = "Invalid",
                        PostOrderResponse = "Invalid",
                        Message = "Rejected at dispatch",
                        EngineFailureFlags = new List<string> { "FullLifeUnitCantBeHealed" },
                        ValidationReadings = new List<OrderValidationReading>
                        {
                            new() { Source = "ArmyActionHelper.FillHealUnitsFailuresPerUnit", OwnUnitId = 31UL, Masks = new List<EngineFlags> { new() { MaskHex = "0x8", Names = new[] { "FullLifeUnitCantBeHealed" } } } }
                        }
                    }
                }
            });
            http.Replies.Enqueue(new HttpResponseMessage(HttpStatusCode.NotFound));
            using var bridge = new BridgeApiClient(new HttpClient(http) { BaseAddress = new Uri("http://test.invalid") });
            var ctx = new ToolSessionContext(simView.Meta.Turn, simView.Meta.EmpireIndex, new ArenaMatchConfig(), bridge, null!, null!);
            var simOut = new SimulationOrderToolHandler().ExecuteAsync(
                ctx, new LlmToolCall { Id = "sel-unit", Name = "auto_explore" },
                TurnToolCatalog.AllSpecs["auto_explore"],
                new Dictionary<string, string> { ["armyId"] = "33", ["enabled"] = "false" },
                simView, default).GetAwaiter().GetResult();
            Assert(!simOut.Succeeded &&
                   simOut.Feedback.Contains("Engine validation [FullLifeUnitCantBeHealed].", StringComparison.Ordinal) &&
                   simOut.Feedback.Contains("unit=31: FullLifeUnitCantBeHealed", StringComparison.Ordinal),
                $"SimulationOrderToolHandler must preserve Engine validation [...] and append per-unit attribution. Got:\n{simOut.Feedback}");

            // (d) Standard EngineFailureFlags without per-unit ValidationReadings leaves formatting untouched.
            var stdRes = new GameActionResultDto
            {
                ActionId = "std-1",
                ActionType = "move_army",
                Succeeded = false,
                OrderResponse = "Invalid",
                PostOrderResponse = "Invalid",
                Message = "Rejected at dispatch",
                EngineFailureFlags = new List<string> { "NativeFailure" },
                ValidationReadings = null
            };
            Assert(SimulationOrderToolHandler.FormatValidationDiagnostics(stdRes).Length == 0,
                "Standard EngineFailureFlags without ValidationReadings must emit zero extra suffix.");
        });

        Run("Round04-3: StateDiffVerifier classifies interrupted partial move_army (moved tile + lower MP / new battle / battle lock) as Applied while keeping existing arrival, GoTo and zero-move checks intact", () =>
        {
            static EmpireCompleteHumanView LiveMoveView(int frame, int tile, int col, int row, float mpRatio, int? goTo = null)
            {
                var v = FieldView(1);
                v.Meta.SandboxFrame = frame;
                v.Meta.WorldWidth = 12;
                v.Meta.WorldHeight = 10;
                var army = v.Military.OwnArmies.Single(a => a.ArmyGuid == 33UL);
                army.TileIndex = tile;
                army.Column = col;
                army.Row = row;
                army.MovementSpeed = 4f;
                army.GoToDestinationTileIndex = goTo;
                army.IsLocked = false;
                army.OwnCondition = new OwnArmyConditionDto { IsLockedByBattle = false };
                army.Units.ForEach(u => u.MovementRatio = mpRatio);
                return v;
            }

            var cmd = new GameActionCommandDto
            {
                ActionId = "mv-partial",
                ActionType = "move_army",
                Parameters = new Dictionary<string, string>
                {
                    ["armyGuid"] = "33",
                    ["tileIndex"] = "3" // (3,0) in WorldWidth=12
                }
            };
            var okTicket = new GameActionResultDto { ActionId = "mv-partial", ActionType = "move_army", Succeeded = true, OrderType = "OrderGoTo", OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1 };

            // (a) Moved from (0,0) to (1,0), stopped short of (3,0) with GoTo cleared and MP reduced -> Applied!
            var beforeMp = LiveMoveView(frame: 100, tile: 0, col: 0, row: 0, mpRatio: 1.0f);
            var afterMp = LiveMoveView(frame: 101, tile: 1, col: 1, row: 0, mpRatio: 0.5f, goTo: -1);
            var (mpOutcome, mpFeedback) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, okTicket, beforeMp, afterMp);
            Assert(mpOutcome == OrderOutcomeKind.Applied &&
                   mpFeedback.Contains("(0,0)", StringComparison.Ordinal) &&
                   mpFeedback.Contains("(1,0)", StringComparison.Ordinal) &&
                   mpFeedback.Contains("(3,0)", StringComparison.Ordinal),
                $"Partial move with spent MP must classify as Applied with from/to/target coords. Got: {mpOutcome} | {mpFeedback}");

            // (b) Moved from (0,0) to (2,0) and hit a newly spawned battle (even if MP ratio unchanged) -> Applied + new battle alert!
            var afterBattle = LiveMoveView(frame: 101, tile: 2, col: 2, row: 0, mpRatio: 1.0f, goTo: -1);
            afterBattle.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 9001UL,
                ViewerBattleSlot = 0,
                BattleState = "Confirmation",
                AttackerEmpireIndex = 1,
                DefenderEmpireIndex = 2,
                BattleTileIndex = 2,
                BattleColumn = 2,
                BattleRow = 0
            });
            var (batOutcome, batFeedback) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, okTicket, beforeMp, afterBattle);
            Assert(batOutcome == OrderOutcomeKind.Applied &&
                   batFeedback.Contains("(0,0)", StringComparison.Ordinal) &&
                   batFeedback.Contains("(2,0)", StringComparison.Ordinal) &&
                   batFeedback.Contains("(3,0)", StringComparison.Ordinal) &&
                   batFeedback.Contains("NEW ACTIVE BATTLE ALERT", StringComparison.Ordinal),
                $"Partial move interrupted by newly spawned battle must classify as Applied. Got: {batOutcome} | {batFeedback}");

            // (c) Moved from (0,0) to (1,0) and became locked by battle via OwnCondition.IsLockedByBattle -> Applied!
            var afterLock = LiveMoveView(frame: 101, tile: 1, col: 1, row: 0, mpRatio: 1.0f, goTo: -1);
            afterLock.Military.OwnArmies.Single(a => a.ArmyGuid == 33UL).OwnCondition!.IsLockedByBattle = true;
            var (lockOutcome, _) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, okTicket, beforeMp, afterLock);
            Assert(lockOutcome == OrderOutcomeKind.Applied,
                $"Partial move with OwnCondition.IsLockedByBattle=true must classify as Applied (got {lockOutcome}).");

            // (d) Moved tile WITHOUT MP reduction, new battle, or battle lock -> stays PendingOrUnverified (fail-closed)!
            var afterUnexplained = LiveMoveView(frame: 101, tile: 1, col: 1, row: 0, mpRatio: 1.0f, goTo: -1);
            var (unexpOutcome, _) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, okTicket, beforeMp, afterUnexplained);
            Assert(unexpOutcome == OrderOutcomeKind.PendingOrUnverified,
                $"Unexplained tile change without MP drop or battle must stay PendingOrUnverified (got {unexpOutcome}).");

            // (e) Exact arrival -> Applied; queued GoTo -> Applied; zero movement without GoTo -> PendingOrUnverified.
            var afterArrival = LiveMoveView(frame: 101, tile: 3, col: 3, row: 0, mpRatio: 0.25f, goTo: -1);
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, okTicket, beforeMp, afterArrival).Outcome == OrderOutcomeKind.Applied,
                "Exact arrival must remain Applied.");

            var afterQueued = LiveMoveView(frame: 101, tile: 0, col: 0, row: 0, mpRatio: 0.0f, goTo: 3);
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, okTicket, beforeMp, afterQueued).Outcome == OrderOutcomeKind.Applied,
                "Queued MultiTurnGoTo must remain Applied.");

            var afterZeroMove = LiveMoveView(frame: 101, tile: 0, col: 0, row: 0, mpRatio: 1.0f, goTo: -1);
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, okTicket, beforeMp, afterZeroMove).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Zero movement with no GoTo must remain PendingOrUnverified on live protocol.");
        });

        Run("Round04-4: SimulationOrderToolHandler uses exact BalanceReading.Influence (no -0.5f float tolerance) and all Round 4 files stay within <= 980 lines", () =>
        {
            string handler = V065Code("src/HumankindArena.Orchestrator/Tools/Simulation/SimulationOrderToolHandler.cs");
            Assert(handler.Contains("BalanceReading.Influence(afterView.Economy) < BalanceReading.Influence(view.Economy)", StringComparison.Ordinal) &&
                   !handler.Contains("InfluenceStock - 0.5f", StringComparison.Ordinal) &&
                   handler.Contains("FormatValidationDiagnostics(primaryRes)", StringComparison.Ordinal),
                "SimulationOrderToolHandler must use exact BalanceReading.Influence comparison (zero - 0.5f float tolerance) and surface FormatValidationDiagnostics.");

            string[] ownedFiles =
            {
                "src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.cs",
                "src/HumankindLLMBridge/Orders/ProgressionAndEventsOrders.cs",
                "src/HumankindLLMBridge/Orders/WonderPlacementPreviewOrders.cs",
                "src/HumankindLLMBridge/Orders/NativeExtrasPreviews.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/SimulationOrderToolHandler.cs",
                "src/HumankindArena.Orchestrator/Tools/Queues/QueueExecution.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/StateDiffVerifier.cs",
                "src/HumankindArena.Orchestrator/Tests/DeepRound04LocksAndVerificationTests.cs"
            };
            foreach (string rel in ownedFiles)
            {
                int lines = V065LineCount(rel);
                Assert(lines > 0 && lines <= 980, $"{rel} has {lines} lines (cap 980).");
            }
            Assert(V065LineCount("src/HumankindLLMBridge/Orders/NativeExtrasPreviews.cs") <= 750,
                "NativeExtrasPreviews.cs must stay within its 750-line Cycle3D cap.");
        });
    }
}
