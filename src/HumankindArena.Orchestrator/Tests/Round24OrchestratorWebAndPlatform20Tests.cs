using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 24 Track 3 (Orchestrator Multi-Turn Lifecycle/Actions/Diffs + WebDashboard End-to-End Series
/// + ScenarioBank/Observer + LiveCityCatalog offline :placements) regression tests.
/// </summary>
public static class Round24OrchestratorWebAndPlatform20Tests
{
    private static void Assert(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

    private static string FindRepoRoot()
    {
        foreach (string start in new[]
        {
            AppContext.BaseDirectory,
            Path.GetDirectoryName(typeof(Round24OrchestratorWebAndPlatform20Tests).Assembly.Location) ?? string.Empty,
            Directory.GetCurrentDirectory()
        })
        {
            if (string.IsNullOrEmpty(start)) continue;
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "manuals")))
                    return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root.");
    }

    private static string ReadRepo(string relPath) =>
        File.ReadAllText(Path.Combine(FindRepoRoot(), relPath.Replace('/', Path.DirectorySeparatorChar)));

    private static Assembly LoadWebDashboardAssembly()
    {
        string repo = FindRepoRoot();
        string rel = Path.Combine(repo, "src", "HumankindArena.WebDashboard", "bin", "Release", "net8.0", "HumankindArena.WebDashboard.dll");
        if (File.Exists(rel)) return Assembly.LoadFrom(rel);
        string dbg = Path.Combine(repo, "src", "HumankindArena.WebDashboard", "bin", "Debug", "net8.0", "HumankindArena.WebDashboard.dll");
        if (File.Exists(dbg)) return Assembly.LoadFrom(dbg);
        throw new FileNotFoundException("HumankindArena.WebDashboard.dll not built; run dotnet build first.");
    }

    private static EmpireCompleteHumanView BuildLiveView(
        int seat = 1, int turn = 40, int frame = 500, bool isReady = false,
        string? bridgeVersion = null, int width = 20, int height = 20)
    {
        var v = new EmpireCompleteHumanView
        {
            Meta = new()
            {
                EmpireIndex = seat, Turn = turn, IsAlive = true, IsReady = isReady,
                NumberOfMajorEmpires = 4, GameId = "r24-game", LoadId = "r24-load",
                BridgeVersion = bridgeVersion ?? ArenaRelease.Current,
                SandboxFrame = frame, WorldWidth = width, WorldHeight = height,
                KnownFameStandings = Enumerable.Range(0, 4).Select(i => new FameStandingDto
                {
                    EmpireIndex = i, IsSelf = i == seat, IsAlive = true, EmpireName = $"Empire{i}", Rank = i + 1
                }).ToList()
            }
        };
        v.Map.HexTilesIncluded = true;
        return v;
    }

    private static GameActionResultDto OkTicket(
        string actionType, string orderType, string actionId = "call-1",
        string postResponse = "Valid", byte postValue = 1) => new()
    {
        ActionId = actionId, ActionType = actionType, Succeeded = true,
        OrderType = orderType, OrderResponse = "Valid",
        PostOrderResponse = postResponse, PostOrderResponseValue = postValue
    };

    private static GameActionCommandDto Cmd(string actionType, Dictionary<string, string>? p = null, string id = "call-1") =>
        new() { ActionId = id, ActionType = actionType, Parameters = p ?? new() };

    private sealed class ScriptedHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> fn) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => fn(request, ct);
    }

    private static HttpResponseMessage JsonResponse(object payload, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json") };

    private static GameOverviewDto BuildOverview(int turn, int frame, string state = "SandboxState_Turn", params bool[] alive)
    {
        if (alive.Length == 0) alive = [true, true];
        var ov = new GameOverviewDto
        {
            IsInGame = true, Turn = turn, SandboxFrame = frame, GameId = "r24-game", LoadId = "r24-load",
            PluginVersion = ArenaRelease.Current, CurrentSandboxState = state, EndGameStatus = "NotEnded",
            NumberOfMajorEmpires = alive.Length
        };
        for (int i = 0; i < alive.Length; i++)
            ov.MajorEmpires.Add(new EmpireSummaryDto
            {
                EmpireIndex = i, EmpireName = $"Empire{i}", CurrentFactionName = "Mycenaeans",
                IsAlive = alive[i], IsControlledByHuman = i == 0
            });
        return ov;
    }

    private static TurnBarrierStatusDto BuildBarrier(int turn, int frame, int[] controllers, params bool[] alive)
    {
        var b = new TurnBarrierStatusDto
        {
            BarrierEnabled = true, Turn = turn, SandboxFrame = frame, GameId = "r24-game", LoadId = "r24-load",
            Config = new TurnBarrierConfigDto
            {
                Enabled = true, HoldTurnUntilLlmReady = true, SuppressNativeAiBrainOnLlmEmpires = true,
                AutoDelegateActiveBattlesOnEndTurn = false, EnableTacticalBattles = true,
                RequireManualBattles = false, LlmControlledEmpireIndices = controllers.ToList()
            }
        };
        for (int i = 0; i < alive.Length; i++)
            b.Empires.Add(new TurnBarrierEmpireStateDto
            {
                EmpireIndex = i, IsAlive = alive[i], IsLlmControlled = controllers.Contains(i), IsEngineReady = false
            });
        return b;
    }

    private static BattleCompleteState BuildBattle(
        ulong guid, int attacker, int defender, int viewer, string state,
        bool? confirmed = false, bool? wantsInstant = false,
        bool canAck = false, bool playerControl = true, int battleTurn = 40) => new()
    {
        BattleGuid = guid, AttackerEmpireIndex = attacker, DefenderEmpireIndex = defender,
        BattleState = state, CurrentRound = 1, IsFinished = false,
        ViewerTurn = new BattleViewerTurnDto
        {
            EmpireIndex = viewer, BattleState = state, CurrentTurn = battleTurn,
            ViewerRole = viewer == attacker ? "Attacker" : "Defender",
            OwnGroupRole = viewer == attacker ? "Attacker" : "Defender",
            OwnContenderVerified = true, OwnConfirmationReady = confirmed,
            WantsInstantResolve = wantsInstant, CanAcknowledgeResultNow = canAck,
            HasAcknowledgedPhase = canAck ? false : null,
            NativeResultPresentationActive = false, PlayerControlEnabled = playerControl,
            RequireManualBattles = playerControl, WantsToContinueSiege = false,
            CanContinueSiegeNow = state is "Siege" or "SiegeContinued",
            CanAbandonSiegeNow = state is "Siege" or "SiegeContinued",
            CanSurrenderNow = state is "Siege" or "SiegeContinued", CanRetreatNow = true
        }
    };

    private static RetainedBattleResult BuildRetainedResult(
        ulong guid, int seat, int turn, string role, string groupResult = "Victory",
        string victoryType = "Elimination", bool siege = false, int obsFrame = 510, int noteId = 701) => new()
    {
        BattleGuid = guid, ObservedAtTurn = turn, ObservedAtFrame = obsFrame, NotificationId = noteId,
        ViewerEmpireIndex = seat, GameId = "r24-game", LoadId = "r24-load", OwnGroupRole = role,
        GroupResult = groupResult, VictoryType = victoryType, NumberOfRounds = 2,
        NumberOfOwnUnits = 1, WasSiege = siege, WasAmbush = false
    };

    public static void Register(Action<string, Action> run)
    {
        run("R24-1 (B-P0-1): WaitForTurnAdvanceAsync and TryReadTelegramsWithRetryAsync recover from transient 503/504/timeout polls", () =>
        {
            int overviewCalls = 0, telegramCalls = 0, failMode = 0;
            using var handler = new ScriptedHttpHandler((req, _) =>
            {
                string path = req.RequestUri!.AbsolutePath;
                if (path.EndsWith("/api/v1/game/overview", StringComparison.Ordinal))
                {
                    overviewCalls++;
                    if (failMode == 1) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest));
                    if (overviewCalls == 1) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
                    if (overviewCalls == 2) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.GatewayTimeout));
                    if (overviewCalls == 3) throw new TaskCanceledException("Simulated per-call timeout");
                    return Task.FromResult(JsonResponse(BuildOverview(41, 610, "SandboxState_Turn", true, true)));
                }
                if (path.EndsWith("/api/v1/diplomacy/telegrams", StringComparison.Ordinal))
                {
                    telegramCalls++;
                    if (failMode == 2) throw new TaskCanceledException("Persistent telegram timeout");
                    if (telegramCalls == 1) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
                    return Task.FromResult(JsonResponse(new TelegramFeedDto
                    {
                        GameId = "r24-game", LoadId = "r24-load", Audience = "Observer",
                        SinceTurn = 39, Turn = 40, NumberOfMajorEmpires = 2, TotalCount = 0, Telegrams = new()
                    }));
                }
                return Task.FromResult(JsonResponse(new { }));
            });

            var cfg = new ArenaMatchConfig { TurnAdvanceTimeoutSeconds = 30, BattleInactivityTimeoutSeconds = 30, MaxBattleWaitSeconds = 30 };
            using var bridge = new BridgeApiClient(new HttpClient(handler) { BaseAddress = new Uri("http://r24.invalid/") });
            bridge.BindLiveMatch(BuildOverview(40, 500));
            bridge.BindPlayerTurn(40);
            using var llm = new OpenAiStreamingClient();
            var runner = new ArenaMatchRunner(cfg, bridge, llm, new ManualRepository()) { TurnAdvancePollIntervalMs = 1 };

            var waitMethod = typeof(ArenaMatchRunner).GetMethod("WaitForTurnAdvanceAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var inputs = Activator.CreateInstance(typeof(ArenaMatchRunner).GetNestedType("SameTurnInputState", BindingFlags.NonPublic)!)!;
            var advanced = ((Task<GameOverviewDto?>)waitMethod.Invoke(runner, new object?[]
                { 40, BuildOverview(40, 500).MajorEmpires, null, inputs, new Action<int, int, int>((_, _, _) => { }), CancellationToken.None })!).GetAwaiter().GetResult();
            Assert(advanced != null && advanced.Turn == 41 && overviewCalls == 4,
                $"Expected turn advance to T41 after 3 transient poll errors; got Turn={advanced?.Turn}, calls={overviewCalls}");

            failMode = 1;
            bool threwBadReq = false;
            try
            {
                ((Task<GameOverviewDto?>)waitMethod.Invoke(runner, new object?[]
                    { 40, BuildOverview(40, 500).MajorEmpires, null, inputs, new Action<int, int, int>((_, _, _) => { }), CancellationToken.None })!).GetAwaiter().GetResult();
            }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.BadRequest) { threwBadReq = true; }
            Assert(threwBadReq, "Non-transient HTTP 400 must propagate out of WaitForTurnAdvanceAsync.");

            failMode = 0;
            var tgMethod = typeof(ArenaMatchRunner).GetMethod("TryReadTelegramsWithRetryAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var tgOk = ((Task<TelegramFeedDto?>)tgMethod.Invoke(runner, new object[] { 40, CancellationToken.None })!).GetAwaiter().GetResult();
            Assert(tgOk != null && telegramCalls == 2, $"Expected telegram recovery on 2nd attempt; got calls={telegramCalls}");

            failMode = 2;
            telegramCalls = 0;
            var tgNull = ((Task<TelegramFeedDto?>)tgMethod.Invoke(runner, new object[] { 40, CancellationToken.None })!).GetAwaiter().GetResult();
            Assert(tgNull == null && telegramCalls == 3, $"Expected bounded 3-attempt null fallback on persistent telegram stall; got calls={telegramCalls}");
        });

        run("R24-2 (B-P1-1): AfterReady TryBoundaryEndRound verifies instant_resolve_battle, acknowledge_battle_result, battle_surrender, and manage_siege(abandon/continue) across T->T+1", () =>
        {
            const ulong bid = 9001UL, sid = 7001UL;

            var bInst = BuildLiveView(seat: 1, turn: 40, frame: 500, isReady: true);
            bInst.Military.ActiveBattles.Add(BuildBattle(bid, 1, 2, 1, "Confirmation", confirmed: false, wantsInstant: false));
            var aInst = BuildLiveView(seat: 1, turn: 41, frame: 550, isReady: false);
            aInst.Military.RetainedBattleResults.Add(BuildRetainedResult(bid, 1, 40, "Attacker", "Victory", "Elimination"));
            var rInst = SimulationOrderToolHandler.TryBoundaryEndRound(
                1, Cmd("instant_resolve_battle", new() { ["battleGuid"] = bid.ToString() }),
                OkTicket("instant_resolve_battle", "OrderBattleSetInstantResolve"), bInst, aInst);
            Assert(rInst is { Outcome: OrderOutcomeKind.Applied } && !rInst.Value.Feedback.Contains("T41"), $"instant_resolve_battle boundary failed: {rInst}");

            var bAck = BuildLiveView(seat: 1, turn: 40, frame: 500, isReady: true);
            bAck.Military.ActiveBattles.Add(BuildBattle(bid, 1, 2, 1, "Result", confirmed: true, canAck: true));
            var aAck = BuildLiveView(seat: 1, turn: 41, frame: 550, isReady: false);
            var rAck = SimulationOrderToolHandler.TryBoundaryEndRound(
                1, Cmd("acknowledge_battle_result", new() { ["battleGuid"] = bid.ToString() }),
                OkTicket("acknowledge_battle_result", "OrderBattleResultAcknowledge"), bAck, aAck);
            Assert(rAck is { Outcome: OrderOutcomeKind.Applied } && rAck.Value.Feedback.Contains("acknowledged"), $"acknowledge_battle_result boundary failed: {rAck}");

            var bSur = BuildLiveView(seat: 1, turn: 40, frame: 500, isReady: true);
            bSur.Military.ActiveBattles.Add(BuildBattle(bid, 2, 1, 1, "Siege", confirmed: true));
            bSur.Military.ActiveSieges.Add(new SiegeSummaryDto { SiegeGuid = sid, BattleGuid = bid, BesiegerEmpireIndex = 2, DefenderEmpireIndex = 1, ViewerRole = "Defender", SiegeState = "Siege", SettlementGuid = 3001UL, TileIndex = 42 });
            var aSur = BuildLiveView(seat: 1, turn: 41, frame: 550, isReady: false);
            aSur.Military.RetainedBattleResults.Add(BuildRetainedResult(bid, 1, 40, "Defender", "Defeat", "Surrender", siege: true));
            var rSur = SimulationOrderToolHandler.TryBoundaryEndRound(
                1, Cmd("battle_surrender", new() { ["battleGuid"] = bid.ToString() }),
                OkTicket("battle_surrender", "OrderBattleSurrender"), bSur, aSur);
            Assert(rSur is { Outcome: OrderOutcomeKind.Applied }, $"battle_surrender boundary failed: {rSur}");

            var bAb = BuildLiveView(seat: 1, turn: 40, frame: 500, isReady: true);
            bAb.Military.ActiveBattles.Add(BuildBattle(bid, 1, 2, 1, "Siege", confirmed: true));
            bAb.Military.ActiveSieges.Add(new SiegeSummaryDto { SiegeGuid = sid, BattleGuid = bid, BesiegerEmpireIndex = 1, DefenderEmpireIndex = 2, ViewerRole = "Besieger", SiegeState = "Siege", SettlementGuid = 3002UL, TileIndex = 44 });
            var aAb = BuildLiveView(seat: 1, turn: 41, frame: 550, isReady: false);
            // Battle::ProcessOrderBattleAbandonSiege resolves with (BattleVictoryType)4 = Surrender.
            aAb.Military.RetainedBattleResults.Add(BuildRetainedResult(bid, 1, 40, "Attacker", "Defeat", "Surrender", siege: true));
            var rAb = SimulationOrderToolHandler.TryBoundaryEndRound(
                1, Cmd("manage_siege", new() { ["battleGuid"] = bid.ToString(), ["decision"] = "abandon" }),
                OkTicket("manage_siege", "OrderBattleAbandonSiege"), bAb, aAb);
            Assert(rAb is { Outcome: OrderOutcomeKind.Applied }, $"manage_siege(abandon) boundary failed: {rAb}");

            var bCont = BuildLiveView(seat: 1, turn: 40, frame: 500, isReady: true);
            bCont.Military.ActiveBattles.Add(BuildBattle(bid, 1, 2, 1, "Siege", confirmed: true, battleTurn: 40));
            bCont.Military.ActiveSieges.Add(new SiegeSummaryDto { SiegeGuid = sid, BattleGuid = bid, BesiegerEmpireIndex = 1, DefenderEmpireIndex = 2, ViewerRole = "Besieger", SiegeState = "Siege", SettlementGuid = 3002UL, TileIndex = 44, WaitingForBesiegerFirstAction = true });
            var aCont = BuildLiveView(seat: 1, turn: 41, frame: 550, isReady: false);
            var aContBattle = BuildBattle(bid, 1, 2, 1, "SiegeContinued", confirmed: true, battleTurn: 41);
            aContBattle.ViewerTurn.WantsToContinueSiege = true;
            aCont.Military.ActiveBattles.Add(aContBattle);
            aCont.Military.ActiveSieges.Add(new SiegeSummaryDto { SiegeGuid = sid, BattleGuid = bid, BesiegerEmpireIndex = 1, DefenderEmpireIndex = 2, ViewerRole = "Besieger", SiegeState = "SiegeContinued", SettlementGuid = 3002UL, TileIndex = 44, WaitingForBesiegerFirstAction = false });
            var rCont = SimulationOrderToolHandler.TryBoundaryEndRound(
                1, Cmd("manage_siege", new() { ["battleGuid"] = bid.ToString(), ["decision"] = "continue" }),
                OkTicket("manage_siege", "OrderBattleContinueSiege"), bCont, aCont);
            Assert(rCont is { Outcome: OrderOutcomeKind.Applied }, $"manage_siege(continue) boundary failed: {rCont}");

            bInst.Meta.IsReady = false;
            Assert(SimulationOrderToolHandler.TryBoundaryEndRound(
                1, Cmd("instant_resolve_battle", new() { ["battleGuid"] = bid.ToString() }),
                OkTicket("instant_resolve_battle", "OrderBattleSetInstantResolve"), bInst, aInst) == null,
                "TryBoundaryEndRound must reject non-ready before view.");
        });

        run("R24-3 (B-P1-2a): SurrenderEvidence accepts immediate AI surrender settlement on propose/force submit", () =>
        {
            var before = BuildLiveView(seat: 1, turn: 40, frame: 500);
            before.Economy.MoneyStockExact = 500m;
            before.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2, OtherIsAlive = true, IsAtWar = true, DiplomaticState = "War",
                AvailableActions = new() { new DiplomaticActionOptionDto { Action = "DeclareSurrender", IsAvailable = true, CanAfford = true } }
            });
            var draft = new SurrenderPropositionDto
            {
                WinnerEmpireIndex = 1, LoserEmpireIndex = 2, EmpireToFill = 1, Status = "None", EditorSlot = "ForcedOtherToSurrenderProposition",
                PoolAllocationIndex = 7, ReceivesEdits = true, IsForced = true, IncludedTermsComplete = true,
                WinnerWarScoreExact = 100m, WinnerWarScore = 100
            };
            before.Diplomacy.SurrenderPropositions.Add(draft);
            string review = SurrenderSelection.Review(draft);

            var after = BuildLiveView(seat: 1, turn: 40, frame: 505);
            after.Economy.MoneyStockExact = 620m;
            after.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto { OtherEmpireIndex = 2, OtherIsAlive = true, IsAtWar = false, DiplomaticState = "Peace" });

            var cmd = Cmd("configure_surrender_terms", new()
            {
                ["otherEmpireIndex"] = "2", ["op"] = "force", ["submit"] = "true", ["review"] = review
            });
            var ok = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, cmd, OkTicket("configure_surrender_terms", "OrderDiplomaticAction"), before, after);
            Assert(ok.Outcome == OrderOutcomeKind.Applied && ok.Feedback.Contains("War with E2 ended"),
                $"Expected immediate surrender settlement to verify Applied; got {ok.Outcome}: {ok.Feedback}");

            after.Diplomacy.MajorRelations[0].IsAtWar = true;
            after.Diplomacy.MajorRelations[0].DiplomaticState = "War";
            var pending = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, cmd, OkTicket("configure_surrender_terms", "OrderDiplomaticAction"), before, after);
            Assert(pending.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Unconcluded disappeared surrender must remain PendingOrUnverified; got {pending.Outcome}");
        });

        run("R24-4 (B-P1-2b): ConsulateEvidence verifies immediate AI accept and immediate AI refuse while rejecting stale same-turn refuse", () =>
        {
            const string ag = "ShareDiplomatVision";
            EmpireCompleteHumanView MakeConsulateView(int frame, bool active, string? propStatus, int propTurn = 40)
            {
                var v = BuildLiveView(seat: 1, turn: 40, frame: frame);
                v.Diplomacy.ExpansionActive = true;
                v.Diplomacy.HasConsulate = true;
                var rel = new MajorDiplomaticRelationDto
                {
                    OtherEmpireIndex = 2, OtherIsAlive = true, DiplomaticState = "Peace",
                    ConsulateOptions = new() { new ConsulateOption { Viewer = 1, Peer = 2, Turn = 40, Agreement = ag, Action = "Propose", Flags = "None" } }
                };
                if (active) rel.ConsulateAgreements.Add(new ConsulateAgreementDto { AgreementType = ag, State = "Accepted", InitiatorEmpireIndex = 1, TurnActivated = 40 });
                if (propStatus != null) rel.PendingConsulateProposition = new ConsulatePropositionDto { AgreementType = ag, Status = propStatus, InitiatorEmpireIndex = 1, SignerEmpireIndex = 2, TurnProposed = propTurn };
                v.Diplomacy.MajorRelations.Add(rel);
                return v;
            }

            var before = MakeConsulateView(500, active: false, propStatus: null);
            var args = new Dictionary<string, string> { ["otherEmpireIndex"] = "2", ["agreement"] = ag, ["action"] = "Propose" };
            args["review"] = ConsulateChoice.Review(before, "consulate_agreement", args);
            var cmd = Cmd("consulate_agreement", args);
            var ticket = OkTicket("consulate_agreement", "OrderMakeConsulatAgreementAction");

            var resAcc = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, MakeConsulateView(505, active: true, propStatus: null));
            Assert(resAcc.Outcome == OrderOutcomeKind.Applied && resAcc.Feedback.Contains("accepted immediately"), $"Immediate consulate accept failed: {resAcc.Outcome} {resAcc.Feedback}");

            var afterRefuse = MakeConsulateView(505, active: false, propStatus: "Refused", propTurn: 40);
            var resRef = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterRefuse);
            Assert(resRef.Outcome == OrderOutcomeKind.Applied && resRef.Feedback.Contains("refused immediately"), $"Immediate consulate refuse failed: {resRef.Outcome} {resRef.Feedback}");

            var beforeStale = MakeConsulateView(500, active: false, propStatus: "Refused", propTurn: 40);
            var staleArgs = new Dictionary<string, string> { ["otherEmpireIndex"] = "2", ["agreement"] = ag, ["action"] = "Propose" };
            staleArgs["review"] = ConsulateChoice.Review(beforeStale, "consulate_agreement", staleArgs);
            var resStale = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, Cmd("consulate_agreement", staleArgs), ticket, beforeStale, afterRefuse);
            Assert(resStale.Outcome == OrderOutcomeKind.PendingOrUnverified, $"Stale same-turn Refused must stay PendingOrUnverified; got {resStale.Outcome}");
        });

        run("R24-5 (B-P1-2c): BilateralEvidence GiftChange(propose) verifies immediate GiftAccepted/GiftRefused and stays fail-closed on ambiguity", () =>
        {
            EmpireCompleteHumanView MakeGiftView(int frame, bool withDraft, decimal moneyExact, bool ownsCity, TurnNotificationDto? note = null)
            {
                var v = BuildLiveView(seat: 1, turn: 40, frame: frame);
                v.Economy.MoneyStockExact = moneyExact;
                v.Economy.InfluenceStockExact = 200m;
                v.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
                {
                    OtherEmpireIndex = 2, OtherIsAlive = true, DiplomaticState = "Peace",
                    GiftDraft = withDraft ? new OwnGiftDraftDto
                    {
                        Sender = 1, Recipient = 2, Review = "rev-gift-1", Money = 150m, Influence = 0m,
                        Entities = ownsCity ? new() { 4001UL } : new(), CancelOnly = false
                    } : null
                });
                if (ownsCity) v.Settlements.Add(new SettlementCompleteState { SettlementGuid = 4001UL, Name = "GiftTown", Status = "City" });
                if (note != null) v.EventsAndNotifications.RecentNotifications.Add(note);
                return v;
            }

            var before = MakeGiftView(500, withDraft: true, moneyExact: 500m, ownsCity: true);
            var cmd = Cmd("configure_gift", new() { ["otherEmpireIndex"] = "2", ["op"] = "propose", ["review"] = "rev-gift-1" });
            var ticket = OkTicket("configure_gift", "OrderDiplomaticAction");

            var accNote = new TurnNotificationDto { NotificationId = 801, Category = "GiftAccepted", DataType = "GiftAcceptedNotificationData", FirstSeenTurn = 40, ObservedAtTurn = 40, Turn = 40, ViewerEmpireIndex = 1, IsNewThisTurn = true, Fields = new() { ["EmpireWhoAccepted"] = "2" } };
            var rAcc = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, MakeGiftView(505, false, 350m, false, accNote));
            Assert(rAcc.Outcome == OrderOutcomeKind.Applied && rAcc.Feedback.Contains("accepted immediately"), $"Immediate GiftAccepted failed: {rAcc.Outcome} {rAcc.Feedback}");

            var refNote = new TurnNotificationDto { NotificationId = 802, Category = "GiftRefused", DataType = "GiftRefusedNotificationData", FirstSeenTurn = 40, ObservedAtTurn = 40, Turn = 40, ViewerEmpireIndex = 1, IsNewThisTurn = true, Fields = new() { ["EmpireWhoRefused"] = "2" } };
            var rRef = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, MakeGiftView(505, false, 500m, true, refNote));
            Assert(rRef.Outcome == OrderOutcomeKind.Applied && rRef.Feedback.Contains("refused immediately"), $"Immediate GiftRefused failed: {rRef.Outcome} {rRef.Feedback}");

            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, MakeGiftView(505, false, 350m, false, null)).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Spending without GiftAccepted notice must remain PendingOrUnverified.");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, MakeGiftView(505, false, 500m, false, accNote)).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "GiftAccepted without money debit must remain PendingOrUnverified.");
        });

        run("Gift reply 285: distinct directions, complete inboxes and peer isolation at the actual verifier", () =>
        {
            static TurnNotificationDto Reply(bool yes, int id, int peer = 2)
            {
                string kind = yes ? "GiftAccepted" : "GiftRefused";
                string key = yes ? "EmpireWhoAccepted" : "EmpireWhoRefused";
                return new()
                {
                    NotificationId = id, Category = kind, DataType = kind + "NotificationData",
                    ViewerEmpireIndex = 1, ObservedAtTurn = 40, FirstSeenTurn = 40, IsNewThisTurn = true,
                    PayloadComplete = false, Payload = new() { [key] = peer },
                    Fields = new() { [key] = peer.ToString(System.Globalization.CultureInfo.InvariantCulture) }
                };
            }
            static EmpireCompleteHumanView Page(bool draft, params TurnNotificationDto[] notices)
            {
                int frame = draft ? 500 : 505;
                var v = BuildLiveView(1, 40, frame, bridgeVersion: "0.6.20");
                v.Meta.EmpireGuid = 301;
                v.Meta.SeatObservationSequence = draft ? 20 : 21;
                v.Meta.CapturedAtUtc = new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero).AddMilliseconds(frame);
                v.Economy.MoneyStockExact = draft ? 500m : 350m;
                v.Diplomacy.MajorRelations.Add(new()
                {
                    OtherEmpireIndex = 2, OtherIsAlive = true, IsFullyKnown = true, DiplomaticState = "Peace",
                    GiftDraft = draft ? new OwnGiftDraftDto
                    {
                        Sender = 1, Recipient = 2, Review = "current", Money = 150m, Influence = 0m, Entities = new()
                    } : null
                });
                v.EventsAndNotifications = new()
                {
                    RecentNotifications = notices.ToList(), NotificationCount = notices.Length,
                    NotificationsTruncated = false, UnreadableNotificationCount = 0
                };
                return v;
            }
            static (OrderOutcomeKind Outcome, string Feedback) Check(EmpireCompleteHumanView a, EmpireCompleteHumanView b) =>
                SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,
                    Cmd("configure_gift", new() { ["otherEmpireIndex"] = "2", ["op"] = "propose", ["review"] = "current" }),
                    OkTicket("configure_gift", "OrderDiplomaticAction"), a, b);
            static bool Pending(EmpireCompleteHumanView a, EmpireCompleteHumanView b)
            {
                var r = Check(a, b);
                return r.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                       !r.Feedback.Contains("accepted immediately") && !r.Feedback.Contains("refused immediately");
            }

            foreach (bool yes in new[] { true, false })
            {
                var b = Page(false, Reply(yes, 41));
                if (!yes) b.Economy.MoneyStockExact = 500m;
                var single = Check(Page(true), b);
                Assert(single.Outcome == OrderOutcomeKind.Applied &&
                       single.Feedback.Contains(yes ? "accepted immediately" : "refused immediately"),
                    "A single partial native gift notification should preserve the original reply.");
                Assert(Check(Page(true), Page(false, Reply(yes, 41), Reply(!yes, 42, 3))).Outcome == OrderOutcomeKind.Applied,
                    "A different peer must not make this gift ambiguous.");
                Assert(Check(Page(true, Reply(!yes, 40)), Page(false, Reply(!yes, 40), Reply(yes, 41))).Outcome ==
                       OrderOutcomeKind.Applied, "An unchanged notification from before the order is not a new reply.");
                Assert(Pending(Page(true), Page(false, Reply(yes, 41), Reply(!yes, 42), Reply(!yes, 43))),
                    "Two opposite notices must not be treated as zero.");
                Assert(Pending(Page(true), Page(false, Reply(yes, 41), Reply(!yes, 42), Reply(!yes, 42))),
                    "A repeated opposing notification ID must block the apparent single reply.");
                Assert(Pending(Page(true), Page(false, Reply(yes, 41), Reply(!yes, 42), Reply(yes, 42, 3))),
                    "An ID collision across contacts must not pick a winner.");
                Assert(Pending(Page(true, Reply(yes, 40, 3)), Page(false, Reply(!yes, 40), Reply(yes, 41))),
                    "Reusing an earlier ID with changed peer or direction is ambiguous.");
                var missing = Page(true);
                missing.EventsAndNotifications.RecentNotifications = null!;
                Assert(Pending(missing, b), "An absent pre-order inbox was treated as empty.");
                var old = Page(true);
                old.EventsAndNotifications.NotificationCount = null;
                Assert(Pending(old, b), "A partial header fell back to an unframed pair.");
                var partial = Page(false, Reply(yes, 41));
                partial.EventsAndNotifications.NotificationsTruncated = true;
                Assert(Pending(Page(true), partial), "An incomplete result page must not prove exclusivity.");
                var conflict = Reply(yes, 41);
                conflict.Payload[yes ? "EmpireWhoAccepted" : "EmpireWhoRefused"] = 3;
                Assert(Pending(Page(true), Page(false, conflict)), "Peer mismatch across public projections.");
                var serialized = Reply(yes, 41);
                serialized.Payload[yes ? "EmpireWhoAccepted" : "EmpireWhoRefused"] = JsonSerializer.SerializeToElement(2);
                Assert(Check(Page(true), Page(false, serialized)).Outcome == OrderOutcomeKind.Applied,
                    "A deserialized integer contact stopped matching.");
                var incomplete = Page(true);
                incomplete.EventsAndNotifications.UnreadableNotificationCount = 1;
                Assert(Pending(incomplete, b), "A missing earlier notification may already contain this reply.");
                var reused = Page(true, Reply(yes, 40));
                reused.Meta.SeatObservationSequence = b.Meta.SeatObservationSequence;
                Assert(Pending(reused, b), "Non-advancing observations did not prove a fresh reply.");
                var oldReply = Reply(yes, 41);
                oldReply.Turn = 39;
                Assert(Pending(Page(true), Page(false, oldReply)), "A dated earlier reply was credited.");
                var other = Reply(yes, 41);
                other.ViewerEmpireIndex = 3;
                Assert(Pending(Page(true), Page(false, other)), "Another player's notice was used.");

                // A global sequence alone can never replace a missing per-seat clock.
                var start = Page(true);
                var end = Page(false, Reply(yes, 41));
                if (!yes) end.Economy.MoneyStockExact = 500m;
                foreach (var page in new[] { start, end })
                {
                    page.Meta.SeatObservationSequence = null;
                    page.Meta.CapturedAtUtc = default;
                    page.Meta.EmpireGuid = 0;
                    page.EventsAndNotifications.NotificationCount = null;
                    page.EventsAndNotifications.UnreadableNotificationCount = null;
                    page.EventsAndNotifications.NotificationsTruncated = null;
                }
                Assert(Check(start, end) == single, "Unstamped compatibility lost the original verdict or wording.");
                start.Meta.ObservationSequence = 10;
                Assert(Pending(start, end), "A solitary input sequence selected legacy compatibility.");
                end.Meta.ObservationSequence = 11;
                Assert(Pending(start, end), "Global clocks cannot establish seat-local freshness.");
                start.Meta.ObservationSequence = null;
                Assert(Pending(start, end), "A solitary result sequence selected legacy compatibility.");
                var scoped = Page(true);
                scoped.Meta.ObservationSequence = 12;
                Assert(Check(scoped, b) == single, "The optional global clock overrode valid seat observations.");
            }
        });

        run("R24-6 (B-P1-3): CityAdminPreflights liberate_settlement rejects captured/capital cities and permits own non-capital non-captured City", () =>
        {
            var view = BuildLiveView(seat: 1, turn: 40, frame: 500);
            view.Settlements.Add(new SettlementCompleteState { SettlementGuid = 101UL, Name = "CapCity", Status = "City", IsCapital = true, OriginalEmpireIndex = -1 });
            view.Settlements.Add(new SettlementCompleteState { SettlementGuid = 102UL, Name = "CapturedByIdx", Status = "City", IsCapital = false, OriginalEmpireIndex = 2 });
            view.Settlements.Add(new SettlementCompleteState { SettlementGuid = 103UL, Name = "CapturedByFlag", Status = "City", IsCapital = false, OriginalEmpireIndex = -1, CityFlags = "Captured" });
            view.Settlements.Add(new SettlementCompleteState { SettlementGuid = 104UL, Name = "OwnOutpost", Status = "Outpost", IsCapital = false, OriginalEmpireIndex = -1 });
            view.Settlements.Add(new SettlementCompleteState { SettlementGuid = 105UL, Name = "OwnRegularCity", Status = "City", IsCapital = false, OriginalEmpireIndex = -1 });

            string? Check(string id)
            {
                var p = new Dictionary<string, string> { ["settlementGuid"] = id };
                return SimulationOrderToolHandler.ValidateCityAdminOpPreflight(Cmd("liberate_settlement", p), view, p, "liberate_settlement");
            }
            Assert(Check("101")?.Contains("ERROR [CannotLiberateCapital]") == true, $"Capital must be rejected: {Check("101")}");
            Assert(Check("102")?.Contains("ERROR [SettlementCaptured]") == true, $"OriginalEmpireIndex>=0 must be rejected with SettlementCaptured: {Check("102")}");
            Assert(Check("103")?.Contains("ERROR [SettlementCaptured]") == true, $"CityFlags=Captured must be rejected with SettlementCaptured: {Check("103")}");
            Assert(Check("104")?.Contains("ERROR [LiberateNeedsCity]") == true, $"Outpost must be rejected: {Check("104")}");
            Assert(Check("105") == null, $"Own non-capital, non-captured City must pass preflight; got: {Check("105")}");
        });

        run("R24-7 (B-P1-4): SeatElimination.ResolveMissingEndsAsync and TrialReplies.RosterMatches allow all-eliminated roster when confirmed", () =>
        {
            var cfg = new ArenaMatchConfig { EmpireCount = 2, PlayerSeats = new[] { 0, 1 }, EnableTacticalBattles = true, RequireManualBattles = false };
            var opening = BuildOverview(40, 500, "SandboxState_Turn", true, true);
            var allDeadOv = BuildOverview(40, 520, "SandboxState_Turn", false, false);
            var allDeadBarrier = BuildBarrier(40, 525, new[] { 0, 1 }, false, false);

            Assert(TrialReplies.RosterMatches(allDeadOv, allDeadBarrier, cfg, new[] { 0, 1 }, Array.Empty<int>()),
                "RosterMatches must allow living.Length==0 when every controlled seat is ConfirmedElimination.");
            Assert(!TrialReplies.RosterMatches(BuildOverview(40, 520, "SandboxState_Turn", true, false), allDeadBarrier, cfg, new[] { 0, 1 }, Array.Empty<int>()),
                "RosterMatches must reject unconfirmed elimination.");

            using var handler = new ScriptedHttpHandler((req, _) => Task.FromResult(
                req.RequestUri!.AbsolutePath.EndsWith("/api/v1/game/overview", StringComparison.Ordinal) ? JsonResponse(allDeadOv)
                : req.RequestUri.AbsolutePath.EndsWith("/api/v1/turn-barrier/status", StringComparison.Ordinal) ? JsonResponse(allDeadBarrier)
                : JsonResponse(new { })));
            using var bridge = new BridgeApiClient(new HttpClient(handler) { BaseAddress = new Uri("http://r24.invalid/") });
            using var llm = new OpenAiStreamingClient();
            var runner = new ArenaMatchRunner(cfg, bridge, llm, new ManualRepository());
            var exempted = runner.ResolveMissingEndsAsync(opening, new List<EmpireTurnSessionResult>
            {
                new() { EmpireIndex = 0, TotalRounds = 1, PromptTokens = 10, InactiveFrame = 515 },
                new() { EmpireIndex = 1, TotalRounds = 1, PromptTokens = 10, InactiveFrame = 518 }
            }, new List<int> { 0, 1 }, CancellationToken.None).GetAwaiter().GetResult();
            Assert(exempted.SetEquals(new[] { 0, 1 }), $"Expected both eliminated seats exempted; got [{string.Join(",", exempted)}]");
        });

        run("R24-8 (B-P1-5): TrialReplies.SaveClosingReply + LoadPaused restores ClosingReplyAtLimit and ClosingReviewRequired alongside peer provider outage", () =>
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "r24_trial_closing_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            try
            {
                TrialReplies RunPauseScenario(string suffix, bool reviewRequired)
                {
                    string prepId = Guid.NewGuid().ToString("N");
                    var cfg = new ArenaMatchConfig
                    {
                        RunsOutputDirectory = tempRoot, EmpireCount = 2, PlayerSeats = new[] { 0, 1 }, PlayerRoundsPerTurn = 4,
                        MaxTurns = 49, MaxSubPhasesPerTurn = 3, MaxSameTurnWakeUpWaves = 2,
                        RequireModelDecisions = true, AllowClosingReplyAtLimit = true, AllowClosingReviewAfterRejection = true,
                        EnableTacticalBattles = true, RequireManualBattles = false,
                        DefaultModelProfile = new LlmEndpointProfile { BaseUrl = "http://unused.invalid", Model = "model-a", MaxOutputTokens = 4096 }
                    };
                    var ov = BuildOverview(40, 500, "SandboxState_TurnMain", true, true);
                    ov.Spectator = new() { AllAiAutoPlay = true };
                    foreach (var me in ov.MajorEmpires) me.IsReady = false;
                    ov.Session = new() { PreparationId = prepId, PreparationState = "Held", PreparationTurn = 40, PreparationStopTurn = 50 };
                    var barrier = BuildBarrier(40, 505, new[] { 0, 1 }, true, true);
                    var rec = new MatchTelemetryRecorder(cfg, suffix);
                    var v0 = BuildLiveView(seat: 0, turn: 40, frame: 500);
                    var v1 = BuildLiveView(seat: 1, turn: 40, frame: 500);
                    rec.UpdateGameMetadata(ov);
                    rec.RecordPlayerOpening(ov, new Dictionary<int, EmpireCompleteHumanView> { [0] = v0, [1] = v1 }, barrier, cfg, prepId);
                    rec.RecordEmpireHumanView(40, 0, v0);
                    rec.RecordEmpireHumanView(40, 1, v1);

                    string obsDir = Path.Combine(rec.RunDirectory, "scenario", "turns", "turn_0040");
                    Directory.CreateDirectory(obsDir);
                    File.WriteAllText(Path.Combine(obsDir, "observation.json"), JsonSerializer.Serialize(new
                    {
                        Mode = "PlayerOpening", PreparationId = prepId, LoadId = ov.LoadId, GameId = ov.GameId,
                        ObservedDigest = "digest-r24", OpeningDigest = "digest-r24", SandboxFrame = 500, AllSeatsHeld = true
                    }));
                    File.WriteAllText(Path.Combine(rec.RunDirectory, "scenario_reference.json"), JsonSerializer.Serialize(new
                    {
                        Id = prepId, Turn = 40, StopTurn = 50, Fingerprint = "digest-r24", FingerprintVersion = OpeningDecisions.Version,
                        Verified = true, GameId = ov.GameId, LoadId = ov.LoadId, SandboxFrame = 500, Players = new[] { 0, 1 }, RequireManualBattles = false
                    }));
                    File.WriteAllText(Path.Combine(tempRoot, prepId + ".handoff"), JsonSerializer.Serialize(new ExperimentStop
                    {
                        Id = prepId, GameId = ov.GameId, LoadId = ov.LoadId, StartTurn = 40, StopTurn = 50, SeatCount = 2
                    }));

                    for (int r = 1; r <= 4; r++)
                    {
                        rec.RecordLlmCall(40, 1, r, 0, "Empire0", "Mycenaeans", 1, "sys", "user",
                            new LlmStreamCallResult { Succeeded = true, HttpStatusCode = 200, PromptTokens = 100, CompletionTokens = 20, FinishReason = "tool_calls", RequestedModel = "model-a", MaxOutputTokens = 4096 },
                            new ParsedTurnDecision { ParseSucceeded = true, Commands = reviewRequired && r == 4 ? new() { Cmd("queue_production") } : new() },
                            round: r, subPhaseIndex: 1, phaseKind: ActionAuditPhaseKind.Interactive);
                        rec.RecordToolCall(new ToolCallAuditLine
                        {
                            Turn = 40, EmpireIndex = 0, Round = r, ToolCallId = $"c0-{r}",
                            ToolName = reviewRequired && r == 4 ? "queue_production" : "view_panel",
                            Succeeded = !(reviewRequired && r == 4), ErrorCode = reviewRequired && r == 4 ? "InvalidSite" : "",
                            IsEndTurnGate = false, TimestampUtc = DateTimeOffset.UtcNow
                        });
                    }
                    TrialReplies.SaveClosingReply(rec.RunDirectory, v0.Meta, new EmpireTurnSessionResult
                    {
                        EmpireIndex = 0, TotalRounds = 4, PromptTokens = 400,
                        ClosingReplyAtLimit = true, ClosingReviewRequired = reviewRequired, FailedToolAttempts = reviewRequired ? 1 : 0
                    });
                    rec.RecordLlmCall(40, 1, 1, 1, "Empire1", "Mycenaeans", 1, "sys", "user",
                        new LlmStreamCallResult { Attempts = 1, StreamRequested = false, FinalTransportStage = "HttpStatus", Succeeded = false, HttpStatusCode = 503, PromptTokens = 0, CompletionTokens = 0, ReasoningTokens = 0, SseChunkCount = 0, FinishReason = "", RequestedModel = "model-a", ReasoningEffort = cfg.DefaultModelProfile.ReasoningEffort, MaxOutputTokens = 4096 },
                        new ParsedTurnDecision { ParseSucceeded = false }, round: 1, subPhaseIndex: 1, phaseKind: ActionAuditPhaseKind.Interactive);
                    rec.FinalizeRun("PausedProviderOutage", "Seat 1 provider 503");

                    var branch = new PreparedBranch(new ScenarioPlan(), prepId, ov.GameId, ov.LoadId, 40, "digest-r24");
                    return TrialReplies.LoadPaused(rec.RunDirectory, branch, ov, barrier, cfg, id => Path.Combine(tempRoot, id + ".handoff"));
                }

                var clean = RunPauseScenario("clean", reviewRequired: false);
                Assert(clean.Interrupted.ContainsKey(1) && clean.ClosingPending.SequenceEqual(new[] { 0 }) && clean.ReviewPending.Length == 0 && clean.TacticalPending.Length == 0,
                    $"Clean closing reply resume mismatch: Closing=[{string.Join(",", clean.ClosingPending)}], Tactical=[{string.Join(",", clean.TacticalPending)}]");

                var reviewed = RunPauseScenario("review", reviewRequired: true);
                Assert(reviewed.ClosingPending.SequenceEqual(new[] { 0 }) && reviewed.ReviewPending.SequenceEqual(new[] { 0 }),
                    $"Rejected closing review resume mismatch: Closing=[{string.Join(",", reviewed.ClosingPending)}], Review=[{string.Join(",", reviewed.ReviewPending)}]");
            }
            finally { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true); }
        });

        run("R24-9 (B-P2-1): ClosingReview decouples per-seat wave numbering so peer wave 1 never invalidates seat closing privilege", () =>
        {
            var cfg = new ArenaMatchConfig { RequireModelDecisions = true, AllowClosingReplyAtLimit = true, AllowClosingReviewAfterRejection = true, MaxSubPhasesPerTurn = 3, MaxSameTurnWakeUpWaves = 2, PlayerRoundsPerTurn = 4 };
            var review = ClosingReview.Start(cfg, BuildLiveView(0, 40, 500).Meta, new EmpireTurnSessionResult { EmpireIndex = 0, TotalRounds = 4, PromptTokens = 100, ClosingReplyAtLimit = true });
            Assert(review != null, "ClosingReview.Start must create a ClosingReview.");

            var clearScan = new ReplyFrame("r24-game", "r24-load", 505, DateTimeOffset.UtcNow, false,
                new Dictionary<int, ReplyFrame.Signal?>
                {
                    [0] = new ReplyFrame.Signal(Array.Empty<string>(), "", false, false, false, false),
                    [1] = new ReplyFrame.Signal(new[] { "NarrativeEvent" }, "ev1", false, false, true, false)
                });
            Assert(review!.Permits(cfg, clearScan, 0, 40, wave: 2), "ClosingReview.Permits must allow first closing review at wave 2 (<= cap).");
            Assert(review.Open(cfg, clearScan, 0, 40, wave: 2, BuildLiveView(0, 40, 506), new(StringComparer.OrdinalIgnoreCase)), "ClosingReview.Open must succeed at wave 2.");
            Assert(review.Banner().Contains("Closing review wave 2/2"), $"Expected wave 2/2 in banner: {review.Banner()}");
            var msgs = new List<LlmChatMessage> { new() { Role = "user", Content = "hi" } };
            review.AppendLimit(msgs, round: 4, limit: 4);
            Assert((msgs[0].Content ?? "").Contains("No ordinary review responses remain"), "AppendLimit must emit final-wave warning.");

            var seatMapField = typeof(ArenaMatchRunner).GetNestedType("SameTurnInputState", BindingFlags.NonPublic)!.GetField("SeatRegularWaves", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert(seatMapField?.FieldType == typeof(Dictionary<int, int>), "SameTurnInputState.SeatRegularWaves must be per-seat Dictionary<int,int>.");
        });

        run("R24-10 (B-P2-2): EmpireTurnToolSession.SanitizeToolCallsForHistory normalizes malformed JSON arguments without mutating audit calls", () =>
        {
            var rawCalls = new List<LlmToolCall>
            {
                new() { Id = "t1", Name = "view_panel", ArgumentsJson = "{\"tab\":\"cities\"}" },
                new() { Id = "t2", Name = "move_army", ArgumentsJson = "{\"armyGuid\":123, \"x\":" },
                new() { Id = "t3", Name = "end_turn", ArgumentsJson = "" },
                new() { Id = "t4", Name = "view_panel", ArgumentsJson = "[1,2,3]" }
            };
            var sanitized = EmpireTurnToolSession.SanitizeToolCallsForHistory(rawCalls);
            Assert(sanitized.Count == 4 && sanitized[0].ArgumentsJson == "{\"tab\":\"cities\"}" && sanitized[2].ArgumentsJson == "{}", "Valid/empty normalization mismatch.");
            foreach (var s in sanitized) { using var doc = JsonDocument.Parse(s.ArgumentsJson); Assert(doc.RootElement.ValueKind == JsonValueKind.Object, "Every sanitized argument must be a JSON object."); }
            Assert(sanitized[1].ArgumentsJson.Contains("_malformed_raw") && sanitized[3].ArgumentsJson.Contains("_malformed_raw"), "Malformed/non-object arguments must carry _malformed_raw.");
            Assert(rawCalls[1].ArgumentsJson == "{\"armyGuid\":123, \"x\":", "Original call ArgumentsJson must remain untouched for audit.");
        });

        run("R24-11 (B-P2-3): MatchTelemetryRecorder.WriteGzipJson writes atomically without leaving sibling .tmp files", () =>
        {
            string dir = Path.Combine(Path.GetTempPath(), "r24_atomic_gz_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "empire_0_view.json.gz");
                MatchTelemetryRecorder.WriteGzipJson(path, new { Version = 1 });
                MatchTelemetryRecorder.WriteGzipJson(path, new { Version = 2 });
                Assert(Directory.GetFiles(dir, "*.tmp").Length == 0, "Stray .tmp file remained after atomic WriteGzipJson.");
                using var gz = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
                using var doc = JsonDocument.Parse(gz);
                Assert(doc.RootElement.GetProperty("Version").GetInt32() == 2, "Atomic overwrite did not persist updated payload.");
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
        });

        run("R24-12 (BattleOrderEvidence.cs:369): confirm_battle verifies when EnableTacticalBattles==false on non-human seat 1..N", () =>
        {
            const ulong bid = 8100UL;
            var before = BuildLiveView(seat: 1, turn: 40, frame: 500);
            before.Meta.IsControlledByHuman = false;
            before.Military.ActiveBattles.Add(BuildBattle(bid, 1, 2, 1, "Confirmation", confirmed: false, wantsInstant: true, playerControl: false));
            var after = BuildLiveView(seat: 1, turn: 40, frame: 505);
            after.Meta.IsControlledByHuman = false;
            after.Military.ActiveBattles.Add(BuildBattle(bid, 1, 2, 1, "Confirmation", confirmed: true, wantsInstant: true, playerControl: false));

            var cmd = Cmd("confirm_battle", new() { ["battleGuid"] = bid.ToString() });
            var ticket = OkTicket("confirm_battle", "OrderBattleConfirmation");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, after).Outcome == OrderOutcomeKind.Applied,
                "confirm_battle on seat 1 with !PlayerControlEnabled && !IsControlledByHuman must verify Applied.");
            after.Military.ActiveBattles[0].ViewerTurn.PlayerControlEnabled = true;
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, after).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "confirm_battle with PlayerControlEnabled=true and WantsInstantResolve=true must remain PendingOrUnverified.");
        });

        run("R24-13 (C-P1-4): SocietyAndDiplomacyDiffVerifier activate_civic uses live aAx.Sections bounds/effects without hardcoded ±10 or /2", () =>
        {
            EmpireCompleteHumanView MakeCivicView(int frame, bool enacted, int axisVal, string orient)
            {
                var v = BuildLiveView(seat: 1, turn: 40, frame: frame);
                v.Economy.InfluenceStockExact = enacted ? 80m : 100m;
                v.CultureAndCivics.CivicEffectsPopulatedByBridge = true;
                v.CultureAndCivics.Civics.Add(new CivicStateDto
                {
                    DefinitionName = "Civic_LandRights", Status = enacted ? "Enacted" : "Unlocked",
                    ActiveChoiceName = enacted ? "CivicChoice_LandRights_Private" : "",
                    Choices = new() { new CivicChoiceDto { Name = "CivicChoice_LandRights_Private", LocalizedName = "Private Property", EffectLines = new() { "+5 Industry on Makers Quarter" } } }
                });
                v.CultureAndCivics.IdeologicalAxes.Add(new IdeologicalAxisDto
                {
                    AxisName = "IdeologicalAxis_Economy", LocalizedAxisName = "Economy", Value = axisVal,
                    SectionIndex = axisVal == 12 ? 4 : 3, IsActive = true, OrientationName = orient,
                    Sections = new()
                    {
                        new() { SectionIndex = 0, Minimum = -12, Maximum = -8, Orientation = "Extreme Collectivism", EffectLines = new() { "+10% Food" } },
                        new() { SectionIndex = 1, Minimum = -7, Maximum = -3, Orientation = "Collectivism", EffectLines = new() { "+5% Food" } },
                        new() { SectionIndex = 2, Minimum = -2, Maximum = 2, Orientation = "Balanced", EffectLines = new() { "+5 Stability" } },
                        new() { SectionIndex = 3, Minimum = 3, Maximum = 7, Orientation = "Individualism", EffectLines = new() { "+5% Money" } },
                        new() { SectionIndex = 4, Minimum = 8, Maximum = 12, Orientation = "Extreme Individualism", EffectLines = new() { "+15% Money on Cities" } }
                    }
                });
                return v;
            }

            var res = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, Cmd("activate_civic", new() { ["civicName"] = "Civic_LandRights", ["choiceName"] = "CivicChoice_LandRights_Private" }),
                OkTicket("activate_civic", "OrderEnactCivic"),
                MakeCivicView(500, false, 7, "Individualism"),
                MakeCivicView(505, true, 12, "Extreme Individualism"));
            Assert(res.Outcome == OrderOutcomeKind.Applied && res.Feedback.Contains("Sections=5") &&
                   res.Feedback.Contains("[-12..+12]") && res.Feedback.Contains("+15% Money on Cities") &&
                   !res.Feedback.Contains("±10") && !res.Feedback.Contains("/2`"),
                $"Unexpected civic diff feedback: {res.Feedback}");
        });

        run("R24-14 (C-P1-2c): ReadCityPreview permits per-city National Projects (SpaceRace_Level1) while preserving AISnapshot intersection and empire-wide ReadNationalPlacement", () =>
        {
            var view = BuildLiveView(seat: 1, turn: 80, frame: 900);
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 10, OwnerEmpireIndex = 1, SettlementGuid = 818UL });
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 21, Column = 1, Row = 1, TerritoryIndex = 10, VisibilityState = "LiveVisible" });
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 22, Column = 2, Row = 1, TerritoryIndex = 10, VisibilityState = "LiveVisible" });

            var spaceRace = new AvailableConstructionDto { DefinitionName = "SpaceRace_Level1", Category = "NationalProject", IsPositionable = true, IsEmpireWideConstruction = false, AllowsBoroughExtension = true, ValidPlacementTiles = new() { new DistrictPlacementOptionDto { TileIndex = 21, TerritoryIndex = 10, Column = 1, Row = 1 } } };
            var empireWide = new AvailableConstructionDto { DefinitionName = "Extension_NationalProject_BigProject", Category = "NationalProject", IsPositionable = true, IsEmpireWideConstruction = true, AllowsBoroughExtension = true, ValidPlacementTiles = new() { new DistrictPlacementOptionDto { TileIndex = 21, TerritoryIndex = 10, Column = 1, Row = 1 } } };
            var city = new SettlementCompleteState { SettlementGuid = 818UL, Name = "Cahokia", Status = "City", AvailableConstructions = new() { spaceRace, empireWide } };
            view.Settlements.Add(city);

            var preview = InspectionAndMetaToolHandler.ReadCityPreview(view, city, spaceRace, (emp, req, _) =>
                Task.FromResult<DistrictPlacementPreviewResponseDto?>(new DistrictPlacementPreviewResponseDto
                {
                    Succeeded = true, RequestStatus = "Completed", ViewerEmpireIndex = emp,
                    SettlementGuid = req.SettlementGuid, DistrictDefinitionName = req.DistrictDefinitionName, Scope = req.Scope, ResultFrame = 900,
                    ValidTiles = new()
                    {
                        new DistrictPlacementOptionDto { TileIndex = 21, TerritoryIndex = 10, Column = 1, Row = 1 },
                        new DistrictPlacementOptionDto { TileIndex = 22, TerritoryIndex = 10, Column = 2, Row = 1 }
                    }
                }), CancellationToken.None).GetAwaiter().GetResult();
            Assert(preview != null && preview.Build.ValidPlacementTiles.Count == 1 && preview.Build.ValidPlacementTiles[0].TileIndex == 21,
                $"SpaceRace_Level1 must intersect strictly to tile 21; got {preview?.Build.ValidPlacementTiles.Count}");

            string? wideReason = null;
            var blocked = InspectionAndMetaToolHandler.ReadCityPreview(view, city, empireWide, (_, _, _) => throw new InvalidOperationException("Should not call"), CancellationToken.None, onFailure: r => wideReason = r).GetAwaiter().GetResult();
            Assert(blocked == null && wideReason == "SelectionUnavailable", $"Empire-wide project must stay blocked from ReadCityPreview; reason={wideReason}");
        });

        run("R24-15 (C-P2 + C-P1-3): System prompt lists view_panel tab minors and offline :placements returns bridge-required error", () =>
        {
            Assert(LlmResponseParser.BuildToolCallingSystemPrompt(0, "Babylonians", 100, 4).Contains("minors"),
                "BuildToolCallingSystemPrompt must include `minors` in view_panel tabs.");
            var view = BuildLiveView(seat: 0, turn: 40, frame: 500);
            view.Settlements.Add(new SettlementCompleteState { SettlementGuid = 818UL, Name = "Cahokia", Status = "City" });
            var res = InspectionAndMetaToolHandler.ReadPlacementPage(view, 0, 40, "818:placements", "1", request: null, CancellationToken.None).GetAwaiter().GetResult();
            Assert(!res.Succeeded && res.ErrorCode == "PlacementUnavailable" &&
                   res.Feedback == "ERROR [PlacementUnavailable] Live bridge connection is required for :placements survey.",
                $"Expected exact offline :placements error; got: {res.Feedback}");
        });

        run("R24-16 (C-P0-4a): WebDashboard WatchLibrary.Series emits Frame=null for turns/, refreshes live states, and filters Demands to Status==Valid", () =>
        {
            string dir = Path.Combine(Path.GetTempPath(), "r24_watch_series_" + Guid.NewGuid().ToString("N"));
            try
            {
                string runDir = Path.Combine(dir, "run_llm_1");
                Directory.CreateDirectory(runDir);
                void WriteManifest(string status, int lastTurn) => File.WriteAllText(Path.Combine(runDir, "match_manifest.json"),
                    JsonSerializer.Serialize(new { RunId = "run_llm_1", GameId = "g-watch", LoadId = "l-watch", LastLoadId = "l-watch", Status = status, NumberOfMajorEmpires = 2, FirstRecordedTurn = 1, LastRecordedTurn = lastTurn, StartedAtUtc = DateTimeOffset.UtcNow.ToString("O") }));
                void WriteTurn(int turn, int fame0, params object[] demands)
                {
                    string emp0 = Path.Combine(runDir, "turns", $"turn_{turn:D4}", "empire_0");
                    Directory.CreateDirectory(emp0);
                    MatchTelemetryRecorder.WriteGzipJson(Path.Combine(emp0, "human_view.json.gz"), new
                    {
                        Meta = new { EmpireIndex = 0, Turn = turn, GameId = "g-watch", LoadId = "l-watch", NumberOfMajorEmpires = 2, IsAlive = true, SandboxFrame = 100 + turn },
                        EraAndCulture = new { EraIndex = 1, CurrentCultureName = "Egyptians", Fame = fame0 },
                        Economy = new { MoneyStock = 120, NetMoneyPerTurn = 15, InfluenceStock = 40, TotalPopulation = 8, ResearchPerTurn = 12 },
                        Settlements = Array.Empty<object>(),
                        Military = new { Armies = Array.Empty<object>(), ActiveBattles = Array.Empty<object>(), ActiveSieges = Array.Empty<object>() },
                        Diplomacy = new { MajorRelations = new[] { new { OtherEmpireIndex = 1, IsAtWar = false } }, Demands = demands, SurrenderPropositions = Array.Empty<object>() },
                        Technology = new { CompletedTechnologies = Array.Empty<object>() }
                    });
                }

                WriteManifest("PausedProviderOutage", 2);
                WriteTurn(1, 50,
                    new { Status = "Valid", InitiatorEmpireIndex = 0, TargetEmpireIndex = 1 },
                    new { Status = "Expired", InitiatorEmpireIndex = 0, TargetEmpireIndex = 1 },
                    new { Status = "Refused", InitiatorEmpireIndex = 1, TargetEmpireIndex = 0 },
                    new { Status = "Valid", InitiatorEmpireIndex = 1, TargetEmpireIndex = 0 });
                WriteTurn(2, 75,
                    new { Status = "Valid", InitiatorEmpireIndex = 0, TargetEmpireIndex = 1 },
                    new { Status = "Accepted", InitiatorEmpireIndex = 0, TargetEmpireIndex = 1 });

                var libType = LoadWebDashboardAssembly().GetType("HumankindArena.WebDashboard.WatchLibrary", throwOnError: true)!;
                var lib = Activator.CreateInstance(libType, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null, new object[] { dir, "", "http://127.0.0.1:18765" }, null)!;
                var list = libType.GetMethod("List", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var series = libType.GetMethod("Series", BindingFlags.Instance | BindingFlags.NonPublic)!;

                object GetOnlyArchive()
                {
                    var items = (Array)list.Invoke(lib, new object[] { true })!;
                    Assert(items.Length == 1, $"Expected 1 WatchArchive; got {items.Length}");
                    return items.GetValue(0)!;
                }

                var lines1 = (Array?)series.Invoke(lib, new object[] { GetOnlyArchive(), 0 });
                Assert(lines1 != null && lines1.Length == 1, "WatchLibrary.Series returned null/empty for PausedProviderOutage.");
                var pts1 = (IList)lines1!.GetValue(0)!.GetType().GetProperty("Points")!.GetValue(lines1.GetValue(0))!;
                Assert(pts1.Count == 2 && pts1[0]!.GetType().GetProperty("Frame")!.GetValue(pts1[0]) == null &&
                       (int?)pts1[0]!.GetType().GetProperty("Demands")!.GetValue(pts1[0]) == 2 &&
                       (int?)pts1[1]!.GetType().GetProperty("Demands")!.GetValue(pts1[1]) == 1,
                    "WatchLibrary.Series must emit Frame=null and count only Status==Valid demands.");

                WriteManifest("PausedProviderOutage", 3);
                WriteTurn(3, 120);
                var lines2 = (Array?)series.Invoke(lib, new object[] { GetOnlyArchive(), 0 });
                var pts2 = (IList)lines2!.GetValue(0)!.GetType().GetProperty("Points")!.GetValue(lines2.GetValue(0))!;
                Assert(pts2.Count == 3, $"Live cache should invalidate on PausedProviderOutage; got {pts2.Count}");
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
        });

        run("R24-17 (C-P0-4b): watch-series.js and watch.js enable LLM series fetching with null-safe frame matching", () =>
        {
            string ws = ReadRepo("src/HumankindArena.WebDashboard/wwwroot/watch-series.js");
            string wj = ReadRepo("src/HumankindArena.WebDashboard/wwwroot/watch.js");
            Assert(ws.Contains("state.points[k].frame===null||p.frame===state.points[k].frame") &&
                   ws.Contains("saveSeries=m.state===\"SaveSeries\",series=saveSeries||points.length>0") &&
                   wj.Contains("show(\"trends\",!live&&p&&(m?.state===\"SaveSeries\"||n>=2))"),
                "watch-series.js/watch.js LLM series gates missing.");
        });

        run("R24-18 (C-P1-5a): LiveTelemetryService.ListRuns filters before Take(take), sorts by StartedAtUtc desc, and bounds empireIndex", () =>
        {
            string root = Path.Combine(Path.GetTempPath(), "r24_telemetry_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                for (int i = 0; i < 30; i++) Directory.CreateDirectory(Path.Combine(root, $"zzz_noise_{i:D2}"));
                string rOld = Path.Combine(root, "aaa_older_run"), rNew = Path.Combine(root, "bbb_newer_run");
                Directory.CreateDirectory(rOld); Directory.CreateDirectory(rNew);
                File.WriteAllText(Path.Combine(rOld, "match_manifest.json"), JsonSerializer.Serialize(new { RunId = "aaa_older_run", Status = "Completed", EmpireCount = 2, LastRecordedTurn = 5, StartedAtUtc = "2026-01-01T10:00:00Z" }));
                File.WriteAllText(Path.Combine(rNew, "match_manifest.json"), JsonSerializer.Serialize(new { RunId = "bbb_newer_run", Status = "Completed", EmpireCount = 2, LastRecordedTurn = 8, StartedAtUtc = "2026-01-02T10:00:00Z" }));

                var svcType = LoadWebDashboardAssembly().GetType("HumankindArena.WebDashboard.LiveTelemetryService", throwOnError: true)!;
                var svc = Activator.CreateInstance(svcType, new object[] { root, "http://127.0.0.1:18765" })!;
                var runs = (List<object>)svcType.GetMethod("ListRuns", BindingFlags.Instance | BindingFlags.Public)!.Invoke(svc, new object?[] { 25 })!;
                Assert(runs.Count == 2 &&
                       runs[0].GetType().GetProperty("runId")!.GetValue(runs[0])!.ToString() == "bbb_newer_run" &&
                       runs[1].GetType().GetProperty("runId")!.GetValue(runs[1])!.ToString() == "aaa_older_run",
                    $"ListRuns filtering/ordering failed; count={runs.Count}");
                var brain = svcType.GetMethod("GetEmpireBrainSnapshot", BindingFlags.Instance | BindingFlags.Public)!;
                Assert(brain.Invoke(svc, new object?[] { "bbb_newer_run", -1 }) == null && brain.Invoke(svc, new object?[] { "bbb_newer_run", 10 }) == null,
                    "GetEmpireBrainSnapshot must reject empireIndex outside 0..9.");
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
        });

        run("R24-19 (C-P1-5b): WebDashboard research.html and app.js expose /api/compare and /api/export CSV controls", () =>
        {
            string html = ReadRepo("src/HumankindArena.WebDashboard/wwwroot/research.html");
            string js = ReadRepo("src/HumankindArena.WebDashboard/wwwroot/app.js");
            Assert(html.Contains("exportTurnsCsvLink") && html.Contains("exportLlmCallsCsvLink") && html.Contains("exportToolCallsCsvLink") &&
                   html.Contains("compareRunSelect") && html.Contains("compareRunsBtn") &&
                   js.Contains("/api/export/turns.csv") && js.Contains("/api/export/llm-calls.csv") &&
                   js.Contains("/api/export/tool-calls.csv") && js.Contains("/api/compare?runs="),
                "research.html/app.js compare and CSV export wiring missing.");
        });

        run("R24-20 (Hygiene): R24 modified/created files obey line caps and contain zero literal secret-prefix strings", () =>
        {
            string repo = FindRepoRoot();
            var forbidden = new Regex(@"(?<![A-Za-z0-9_])" + "s" + "k" + @"-[A-Za-z0-9]", RegexOptions.Compiled);
            var caps = new (string Rel, int MaxLines)[]
            {
                ("src/HumankindArena.Orchestrator/ArenaMatchRunner.cs", 980),
                ("src/HumankindArena.Orchestrator/ArenaMatchRunner.Readiness.cs", 980),
                ("src/HumankindArena.Orchestrator/ClosingReview.cs", 980),
                ("src/HumankindArena.Orchestrator/SeatElimination.cs", 980),
                ("src/HumankindArena.Orchestrator/Scenarios/TrialReplies.cs", 980),
                ("src/HumankindArena.Orchestrator/EmpireTurnToolSession.cs", 998),
                ("src/HumankindArena.Orchestrator/EmpireTurnToolSession.Input.cs", 980),
                ("src/HumankindArena.Orchestrator/MatchTelemetryRecorder.cs", 980),
                ("src/HumankindArena.Orchestrator/LlmResponseParser.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/LiveCityCatalog.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.Placement.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.PlacementRefresh.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/NationalProjectPlacement.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/SimulationOrderToolHandler.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/TacticalReceipt.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/ClosedSiegeEvidence.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/BattleOrderEvidence.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/SurrenderEvidence.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/ConsulateEvidence.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/BilateralEvidence.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/SocietyAndDiplomacyDiffVerifier.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Validators/CityAdminPreflights.cs", 980),
                ("src/HumankindArena.Orchestrator/Tests/Round24OrchestratorWebAndPlatform20Tests.cs", 1000),
                ("src/HumankindArena.WebDashboard/Watch/WatchSeries.cs", 980),
                ("src/HumankindArena.WebDashboard/Watch/WatchLibrary.cs", 980),
                ("src/HumankindArena.WebDashboard/Telemetry/LiveTelemetryService.cs", 980)
            };
            foreach (var (rel, maxLines) in caps)
            {
                string full = Path.Combine(repo, rel.Replace('/', Path.DirectorySeparatorChar));
                int lines = File.ReadAllLines(full).Length;
                Assert(lines <= maxLines, $"{rel} has {lines} lines (cap {maxLines}).");
                Assert(!forbidden.IsMatch(File.ReadAllText(full)), $"{rel} must not contain secret-prefix token.");
            }
        });
    }
}
