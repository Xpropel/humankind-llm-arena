using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 26 Track 3 (Orchestrator IL &amp; Lifecycle + WebDashboard XSS/WatchSeries/Telemetry +
/// OverlayHud Timeout/Bounds/Locking + ScenarioBank/Observer/PlayerDataAudit) deterministic offline tests.
/// </summary>
public static class Round26OrchestratorPlatformAndSecurity20Tests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        foreach (string start in new[]
        {
            AppContext.BaseDirectory,
            Path.GetDirectoryName(typeof(Round26OrchestratorPlatformAndSecurity20Tests).Assembly.Location) ?? string.Empty,
            Directory.GetCurrentDirectory()
        })
        {
            if (string.IsNullOrEmpty(start)) continue;
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "manuals")))
                    return dir.FullName;
            }
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root.");
    }

    private static string ReadRepo(string relPath) =>
        File.ReadAllText(Path.Combine(FindRepoRoot(), relPath.Replace('/', Path.DirectorySeparatorChar)));

    private static Assembly LoadSiblingAssembly(string projectDir, string tfm, string dllName)
    {
        string repo = FindRepoRoot();
        string rel = Path.Combine(repo, "src", projectDir, "bin", "Release", tfm, dllName);
        if (File.Exists(rel)) return Assembly.LoadFrom(rel);
        string dbg = Path.Combine(repo, "src", projectDir, "bin", "Debug", tfm, dllName);
        if (File.Exists(dbg)) return Assembly.LoadFrom(dbg);
        throw new FileNotFoundException($"{dllName} not built; run dotnet build first.");
    }

    private static EmpireCompleteHumanView BuildView(
        int seat = 1, int turn = 40, int frame = 500, bool? isReady = false, int width = 10, int height = 10)
    {
        var v = new EmpireCompleteHumanView
        {
            Meta = new()
            {
                EmpireIndex = seat, Turn = turn, IsAlive = true, IsReady = isReady,
                NumberOfMajorEmpires = 4, GameId = "r26-game", LoadId = "r26-load",
                BridgeVersion = ArenaRelease.Current, SandboxFrame = frame,
                WorldWidth = width, WorldHeight = height, WorldWrap = true,
                KnownFameStandings = Enumerable.Range(0, 4).Select(i => new FameStandingDto
                {
                    EmpireIndex = i, IsSelf = i == seat, IsAlive = true, EmpireName = $"Empire{i}", Rank = i + 1
                }).ToList()
            }
        };
        v.Map.HexTilesIncluded = true;
        return v;
    }

    private static GameActionCommandDto Cmd(string actionType, Dictionary<string, string>? p = null, string id = "r26-1") =>
        new() { ActionId = id, ActionType = actionType, Parameters = p ?? new() };

    private static GameActionResultDto OkTicket(
        string actionType, string orderType, string actionId = "r26-1", string post = "Valid", byte postVal = 1) => new()
    {
        ActionId = actionId, ActionType = actionType, Succeeded = true,
        OrderType = orderType, OrderResponse = "Valid", PostOrderResponse = post, PostOrderResponseValue = postVal
    };

    private static BattleCompleteState BuildBattle(
        ulong bid, int atk, int def, int viewer, string state, int round = 1, int battleTurn = 40,
        bool confirmed = true, bool playerControl = true)
    {
        string role = viewer == atk ? "Attacker" : "Defender";
        return new BattleCompleteState
        {
            BattleGuid = bid, AttackerEmpireIndex = atk, DefenderEmpireIndex = def,
            BattleState = state, CurrentRound = round, MaximumRoundCount = 3,
            EmpirePlayingIndex = viewer, IsFinished = state is "Result" or "ResultAcknowledge",
            AttackerMainArmyGuid = 401UL, DefenderMainArmyGuid = 402UL, ViewerBattleSlot = 0,
            ViewerTurn = new BattleViewerTurnDto
            {
                EmpireIndex = viewer, BattleState = state, ViewerRole = role, OwnGroupRole = role,
                OwnContenderVerified = true, OwnConfirmationReady = confirmed,
                PlayerControlEnabled = playerControl, RequireManualBattles = playerControl, ForceAIControl = false,
                CurrentTurn = battleTurn,
                CanContinueSiegeNow = state is "Siege" or "SiegeContinued",
                WantsToContinueSiege = false,
                CanAbandonSiegeNow = state is "Siege" or "SiegeContinued",
                CanSurrenderNow = state is "Siege" or "SiegeContinued",
                VisibleArenaTiles = new() { 0, 1, 2, 3 }
            },
            Report = new BattleReportDto
            {
                Available = true, SimulationBattleState = state, RoundCount = round, Units = new()
            }
        };
    }

    private static void WriteGzipJson(string path, object payload)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var fs = File.Create(path);
        using var gz = new GZipStream(fs, CompressionLevel.Fastest);
        JsonSerializer.Serialize(gz, payload);
    }

    private sealed class CaptureHandler : HttpMessageHandler
    {
        public string? LastMethod { get; private set; }
        public string? LastPath { get; private set; }
        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            LastMethod = request.Method.Method;
            LastPath = request.RequestUri?.PathAndQuery;
            LastBody = request.Content != null ? await request.Content.ReadAsStringAsync(ct) : null;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"ok\":true}", Encoding.UTF8, "application/json")
            };
        }
    }

    public static void Register(Action<string, Action> run)
    {
        // R26-1 (B-P1-1): Queued Outpost (Camp) Influence buyouts in DecisionQueues
        run("R26-1 (B-P1-1): DecisionQueues allows unchanged Camp queued Influence buyouts while blocking Money/Pop and mutated heads", () =>
        {
            var spec = TurnToolCatalog.AllSpecs["city_buyout"];
            EmpireCompleteHumanView MakeCampView(string status = "Camp", ulong cid = 900UL, int frame = 500)
            {
                var v = BuildView(seat: 0, turn: 25, frame: frame);
                v.Settlements.Add(new SettlementCompleteState
                {
                    SettlementGuid = 5001UL, Name = "OutpostAlpha", Status = status,
                    ObservedConstructionQueueLength = 1,
                    ConstructionQueue = new()
                    {
                        new QueuedConstructionDto
                        {
                            QueueIndex = 0, ConstructionId = cid, TargetTileIndex = 12,
                            DefinitionName = "Extension_Base_Harbour", FailureFlags = "None",
                            Presentation = new QueuePresentationDto
                            {
                                FailureFlags = "None", InitialPopulationAffordable = true,
                                InfluenceAllowed = true, InfluenceAffordable = true, InfluenceCostExact = 80m
                            }
                        }
                    }
                });
                return v;
            }

            var v0 = MakeCampView("Camp", 900UL, 500);
            var dq = EditableQueueToolHandler.DecisionQueues.Capture(v0);

            // Positive: unchanged Camp queued head with mode="influence" is allowed (returns null)
            var infArgs = new Dictionary<string, string> { ["cityId"] = "5001", ["mode"] = "influence", ["index"] = "0" };
            Assert(dq.CheckBuyout("c1", spec, infArgs, MakeCampView("Camp", 900UL, 501)) == null,
                "Unchanged Camp Influence buyout must pass DecisionQueues.CheckBuyout.");

            // Negative 1: Camp Money and Population buyouts MUST still be rejected
            foreach (string mode in new[] { "money", "pop" })
            {
                var badMode = new Dictionary<string, string> { ["cityId"] = "5001", ["mode"] = mode, ["index"] = "0" };
                var res = dq.CheckBuyout("c2", spec, badMode, MakeCampView("Camp", 900UL, 501));
                Assert(res is { Succeeded: false, ErrorCode: "CannotBuyoutOutpost" },
                    $"Camp queued buyout with mode={mode} must be rejected with CannotBuyoutOutpost, got {res?.ErrorCode ?? "null"}.");
            }

            // Negative 2: Mutated Camp queue head [0] MUST return BuyoutRowChanged even for mode="influence"
            var mutated = dq.CheckBuyout("c3", spec, infArgs, MakeCampView("Camp", 901UL, 502));
            Assert(mutated is { Succeeded: false, ErrorCode: "BuyoutRowChanged" },
                $"Changed Camp head must return BuyoutRowChanged, got {mutated?.ErrorCode ?? "null"}.");

            // Negative 3: Status transition Camp -> City mid-response MUST return BuyoutRowChanged
            var evolved = dq.CheckBuyout("c4", spec, infArgs, MakeCampView("City", 900UL, 502));
            Assert(evolved is { Succeeded: false, ErrorCode: "BuyoutRowChanged" },
                $"Camp->City status transition mid-response must return BuyoutRowChanged, got {evolved?.ErrorCode ?? "null"}.");

            // Negative 4: BeingSettled stays blocked
            var settling = MakeCampView("BeingSettled", 900UL, 500);
            var settlingDq = EditableQueueToolHandler.DecisionQueues.Capture(settling);
            Assert(settlingDq.CheckBuyout("c5", spec, infArgs, settling) is { Succeeded: false },
                "BeingSettled queued buyout must remain rejected.");
        });

        // R26-2 (B-P1-2) + SR-20 (SF-06): ProposeInternationalCrisisCompliance diff
        run("R26-2 (B-P1-2): ProposeInternationalCrisisCompliance accepts CrisisClosed OR InternationalCrisisVoteEnded with cleared enforced demand (rejects bare demand count drop)", () =>
        {
            EmpireCompleteHumanView MakeCrisisView(int frame, string status, bool? mustAnswer, int peerDemands, int ownDemands = 0)
            {
                var v = BuildView(seat: 1, turn: 80, frame: frame);
                v.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
                {
                    OtherEmpireIndex = 2, DiplomaticState = "Peace", IsAtWar = false,
                    Conflict = new EmbassyConflictDto
                    {
                        ViewerEmpireIndex = 1, PartnerEmpireIndex = 2,
                        RelationState = "Peace", EffectiveState = "Peace",
                        CrisisStatus = status, MustAnswerEnforcedDemand = mustAnswer
                    }
                });
                for (int i = 0; i < peerDemands; i++)
                    v.Diplomacy.Demands.Add(new DemandDto { Index = i, InitiatorEmpireIndex = 2, TargetEmpireIndex = 1, Status = "Valid" });
                for (int i = 0; i < ownDemands; i++)
                    v.Diplomacy.Demands.Add(new DemandDto { Index = 10 + i, InitiatorEmpireIndex = 1, TargetEmpireIndex = 2, Status = "Valid" });
                return v;
            }

            var cmd = Cmd("diplomatic_action", new() { ["action"] = "ProposeInternationalCrisisCompliance", ["otherEmpireIndex"] = "2" });
            var ticket = OkTicket("diplomatic_action", "OrderDiplomaticAction");
            OrderOutcomeKind Eval(EmpireCompleteHumanView b, EmpireCompleteHumanView a) =>
                SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, b, a).Outcome;

            // Positive A: CrisisClosed -> None
            Assert(Eval(MakeCrisisView(500, "InternationalCrisisVoteInProgress", false, 1),
                        MakeCrisisView(505, "None", false, 0)) == OrderOutcomeKind.Applied,
                "CrisisStatus -> None must verify Applied.");

            // Negative 0 (SR-20 SF-06): InternationalCrisisVoteEnded + bare peer demand count drop without cleared enforced demand
            Assert(Eval(MakeCrisisView(500, "InternationalCrisisVoteInProgress", null, 2),
                        MakeCrisisView(505, "InternationalCrisisVoteEnded", null, 0)) == OrderOutcomeKind.PendingOrUnverified,
                "Bare peer demand count drop with unknown MustAnswerEnforcedDemand must stay PendingOrUnverified.");

            // Positive C: InternationalCrisisVoteEnded + MustAnswerEnforcedDemand cleared (true -> false)
            Assert(Eval(MakeCrisisView(500, "OnGoing", true, 0),
                        MakeCrisisView(505, "InternationalCrisisVoteEnded", false, 0)) == OrderOutcomeKind.Applied,
                "InternationalCrisisVoteEnded with MustAnswerEnforcedDemand true->false must verify Applied.");

            // Negative 1: VoteEnded with NO demand drop and NO enforced demand clear -> false positive blocked
            Assert(Eval(MakeCrisisView(500, "InternationalCrisisVoteInProgress", false, 1),
                        MakeCrisisView(505, "InternationalCrisisVoteEnded", false, 1)) == OrderOutcomeKind.PendingOrUnverified,
                "Unrelated vote expiry without demand drop or enforced clear must stay PendingOrUnverified.");

            // Negative 2: Already InternationalCrisisVoteEnded in before -> no status transition
            Assert(Eval(MakeCrisisView(500, "InternationalCrisisVoteEnded", true, 1),
                        MakeCrisisView(505, "InternationalCrisisVoteEnded", false, 0)) == OrderOutcomeKind.PendingOrUnverified,
                "Already-ended CrisisStatus must not confirm compliance.");

            // Negative 3: Only viewer's own outgoing demands dropped (wrong direction)
            Assert(Eval(MakeCrisisView(500, "InternationalCrisisVoteInProgress", false, 1, ownDemands: 2),
                        MakeCrisisView(505, "InternationalCrisisVoteEnded", false, 1, ownDemands: 0)) == OrderOutcomeKind.PendingOrUnverified,
                "Dropping viewer's own outgoing demands must not confirm peer crisis compliance.");

            // Negative 4: MustAnswerEnforcedDemand still true in after
            Assert(Eval(MakeCrisisView(500, "InternationalCrisisVoteInProgress", true, 2),
                        MakeCrisisView(505, "InternationalCrisisVoteEnded", true, 1)) == OrderOutcomeKind.PendingOrUnverified,
                "MustAnswerEnforcedDemand remaining true must stay PendingOrUnverified.");
        });

        // R26-3 (B-P1-3): Same-turn AfterReady siege_command(action="continue")
        run("R26-3 (B-P1-3): RecordedSiegeChoice allows same-turn AfterReady siege continue while rejecting not-ready->ready transitions", () =>
        {
            const ulong bid = 9200UL;
            EmpireCompleteHumanView SiegeFrame(int frame, bool? ready, bool continued)
            {
                var v = BuildView(seat: 2, turn: 60, frame: frame, isReady: ready);
                var b = BuildBattle(bid, atk: 1, def: 2, viewer: 2, state: "Siege", round: -1, battleTurn: 60);
                b.BattleType = "Siege";
                b.CurrentRound = null;
                b.ViewerTurn.CanContinueSiegeNow = !continued;
                b.ViewerTurn.WantsToContinueSiege = continued;
                v.Military.ActiveBattles.Add(b);
                v.Military.ActiveSieges.Add(new SiegeSummaryDto
                {
                    SiegeGuid = 300UL, BattleGuid = bid, SiegeState = "WaitTurn",
                    BesiegerEmpireIndex = 1, DefenderEmpireIndex = 2, ViewerRole = "Defender",
                    IsVisibleToViewer = true, WaitingForBesiegerFirstAction = true
                });
                return v;
            }

            var cmd = Cmd("manage_siege", new() { ["battleGuid"] = bid.ToString(), ["decision"] = "continue" });
            var ticket = OkTicket("manage_siege", "OrderBattleContinueSiege");

            // Positive: AfterReady (before.IsReady == true && after.IsReady == true) verifies Applied
            var afterReadyRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                2, cmd, ticket, SiegeFrame(500, true, false), SiegeFrame(503, true, true));
            Assert(afterReadyRes.Outcome == OrderOutcomeKind.Applied,
                $"Same-turn AfterReady siege continue must verify Applied, got {afterReadyRes.Outcome}.");

            // Negative 1: not-ready -> ready transition remains rejected (prevents readiness auto-flag false positive)
            var becameReady = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                2, cmd, ticket, SiegeFrame(500, false, false), SiegeFrame(503, true, true));
            Assert(becameReady.Outcome == OrderOutcomeKind.PendingOrUnverified,
                "not-ready -> ready transition must remain PendingOrUnverified.");

            // Negative 2: WantsToContinueSiege stays false even when AfterReady
            var unchanged = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                2, cmd, ticket, SiegeFrame(500, true, false), SiegeFrame(503, true, false));
            Assert(unchanged.Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Unchanged WantsToContinueSiege must stay PendingOrUnverified.");
        });

        // R26-4 (B-P1-4): AfterReady turn-boundary receipts for battle_tactical(end_unit) and undefended manage_siege(assault)
        run("R26-4 (B-P1-4): TryBoundaryEndRound & SimulationOrderToolHandler verify AfterReady battle_tactical(end_unit) and undefended manage_siege(assault)", () =>
        {
            string handlerSrc = ReadRepo("src/HumankindArena.Orchestrator/Tools/Simulation/SimulationOrderToolHandler.cs");
            Assert(handlerSrc.Contains("\"abandon\" or \"continue\" or \"surrender\" or \"assault\"", StringComparison.Ordinal) &&
                   handlerSrc.Contains("TacticalRules.EndPlacement or TacticalRules.EndUnit", StringComparison.Ordinal),
                "SimulationOrderToolHandler AfterReady boundary check must include manage_siege assault and TacticalRules.EndUnit.");

            // (a) battle_tactical(end_unit) across T40 -> T41
            const ulong bid = 9300UL;
            EmpireCompleteHumanView MakeUnitBattleView(int turn, int frame, bool isReady, int? endCount, ulong uGuid = 701UL)
            {
                var v = BuildView(seat: 1, turn: turn, frame: frame, isReady: isReady);
                var b = BuildBattle(bid, atk: 1, def: 2, viewer: 1, state: "ContenderRound", round: 1, battleTurn: turn);
                b.Report.Units.Add(new BattleReportUnitDto
                {
                    BattleUnitGuid = 801UL, UnitGuid = uGuid, ArmyGuid = 401UL, EmpireIndex = 1,
                    DefinitionName = "Unit_Era1_Warrior", BattleUnitState = "Deployed",
                    TileIndex = 1, Column = 1, Row = 0, IsVisibleToViewer = true,
                    ViewerTurn = new()
                    {
                        IsTurnFinished = false, EndUnitOrderCount = endCount
                    }
                });
                v.Military.ActiveBattles.Add(b);
                return v;
            }

            var (euErr, euCmd) = SimulationOrderToolHandler.TranslateToBridgeCommand("r26-1", "battle_command",
                new() { ["battleId"] = bid.ToString(), ["action"] = "end_unit", ["battleUnitId"] = "801" }, MakeUnitBattleView(40, 500, isReady: true, endCount: 0));
            Assert(euErr == null && euCmd != null, $"battle_command(end_unit) translation failed: {euErr}");
            var euTicket = OkTicket("battle_tactical", "OrderBattleEndUnitRound");

            var euBefore = MakeUnitBattleView(40, 500, isReady: true, endCount: 0);
            var euAfter = MakeUnitBattleView(41, 520, isReady: false, endCount: 1);
            var euOk = SimulationOrderToolHandler.TryBoundaryEndRound(1, euCmd!, euTicket, euBefore, euAfter);
            Assert(euOk?.Outcome == OrderOutcomeKind.Applied,
                $"AfterReady end_unit with EndUnitOrderCount 0->1 across T40->T41 must verify Applied, got {euOk?.Outcome}.");

            // Negative: unchanged EndUnitOrderCount (0 -> 0) or jumped (0 -> 2) or swapped UnitGuid -> null
            Assert(SimulationOrderToolHandler.TryBoundaryEndRound(1, euCmd!, euTicket, euBefore, MakeUnitBattleView(41, 520, false, 0)) == null,
                "end_unit with unchanged EndUnitOrderCount must not verify across turn boundary.");
            Assert(SimulationOrderToolHandler.TryBoundaryEndRound(1, euCmd!, euTicket, euBefore, MakeUnitBattleView(41, 520, false, 2)) == null,
                "end_unit with skipped EndUnitOrderCount (0->2) must not verify across turn boundary.");
            Assert(SimulationOrderToolHandler.TryBoundaryEndRound(1, euCmd!, euTicket, euBefore, MakeUnitBattleView(41, 520, false, 1, uGuid: 799UL)) == null,
                "end_unit with mismatched UnitGuid must not verify across turn boundary.");

            // Positive: battle closed across T40 -> T41 with verified RetainedBattleResults
            var euClosed = BuildView(seat: 1, turn: 41, frame: 520, isReady: false);
            euClosed.Military.RetainedBattleResults = new()
            {
                new()
                {
                    BattleGuid = bid, NotificationId = 901, ObservedAtTurn = 40, ObservedAtFrame = 510, ViewerEmpireIndex = 1,
                    GameId = "r26-game", LoadId = "r26-load", OwnGroupRole = "Attacker",
                    GroupResult = "Victory", VictoryType = "Extermination", NumberOfRounds = 1, NumberOfOwnUnits = 1,
                    WasSiege = false, WasAmbush = false
                }
            };
            Assert(SimulationOrderToolHandler.TryBoundaryEndRound(1, euCmd!, euTicket, euBefore, euClosed)?.Outcome == OrderOutcomeKind.Applied,
                "AfterReady end_unit closing battle across T40->T41 with RetainedBattleResults must verify Applied.");
            euClosed.Military.RetainedBattleResults.Clear();
            Assert(SimulationOrderToolHandler.TryBoundaryEndRound(1, euCmd!, euTicket, euBefore, euClosed) == null,
                "AfterReady end_unit with vanished battle and no closure evidence must return null.");

            // (b) Undefended manage_siege(assault) across T40 -> T41
            const ulong sBid = 9400UL;
            const ulong cityGuid = 6001UL;
            var assaultBefore = BuildView(seat: 1, turn: 40, frame: 600, isReady: true);
            var sBattle = BuildBattle(sBid, atk: 1, def: 2, viewer: 1, state: "Siege", round: -1, battleTurn: 40);
            sBattle.BattleType = "Siege";
            sBattle.CurrentRound = null;
            assaultBefore.Military.ActiveBattles.Add(sBattle);
            assaultBefore.Military.ActiveSieges.Add(new SiegeSummaryDto
            {
                SiegeGuid = 400UL, BattleGuid = sBid, SettlementGuid = cityGuid, TileIndex = 23,
                SiegeState = "WaitTurn", BesiegerEmpireIndex = 1, DefenderEmpireIndex = 2,
                ViewerRole = "Besieger", IsVisibleToViewer = true, CanLaunchAssault = true
            });

            EmpireCompleteHumanView MakeAssaultAfter(bool includeNotice = true, bool wasSiege = true, string groupResult = "Victory")
            {
                var v = BuildView(seat: 1, turn: 41, frame: 620, isReady: false);
                v.Settlements.Add(new SettlementCompleteState { SettlementGuid = cityGuid, Status = "City", TileIndex = 23, Name = "CapturedCity" });
                v.Military.RetainedBattleResults = new()
                {
                    new()
                    {
                        BattleGuid = sBid, NotificationId = 902, ObservedAtTurn = 40, ObservedAtFrame = 610, ViewerEmpireIndex = 1,
                        GameId = "r26-game", LoadId = "r26-load", OwnGroupRole = "Attacker",
                        GroupResult = groupResult, VictoryType = "Extermination", NumberOfRounds = 0, NumberOfOwnUnits = 1,
                        WasSiege = wasSiege, WasAmbush = false
                    }
                };
                if (includeNotice)
                {
                    v.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
                    {
                        NotificationId = 777, Category = "CityOwnerChanged", DataType = "CityOwnerChangedNotificationData",
                        Turn = 40, ObservedAtTurn = 41, FirstSeenTurn = 40, IsNewThisTurn = false, ViewerEmpireIndex = 1,
                        Fields = new() { ["CityGUID"] = cityGuid.ToString(), ["NewEmpireIndex"] = "1", ["TileIndex"] = "23" }
                    });
                }
                return v;
            }

            var assaultCmd = Cmd("manage_siege", new() { ["battleGuid"] = sBid.ToString(), ["decision"] = "assault" });
            var assaultTicket = OkTicket("manage_siege", "OrderBattleLaunchCityAssault");
            Assert(SimulationOrderToolHandler.TryBoundaryEndRound(1, assaultCmd, assaultTicket, assaultBefore, MakeAssaultAfter())?.Outcome == OrderOutcomeKind.Applied,
                "AfterReady undefended manage_siege(assault) across T40->T41 must verify Applied.");

            // Negative guards on assault boundary
            Assert(SimulationOrderToolHandler.TryBoundaryEndRound(1, assaultCmd, assaultTicket, assaultBefore, MakeAssaultAfter(includeNotice: false)) == null,
                "Assault boundary without CityOwnerChanged notice must return null.");
            Assert(SimulationOrderToolHandler.TryBoundaryEndRound(1, assaultCmd, assaultTicket, assaultBefore, MakeAssaultAfter(wasSiege: false)) == null,
                "Assault boundary with non-siege RetainedBattleResults must return null.");
            Assert(SimulationOrderToolHandler.TryBoundaryEndRound(1, assaultCmd, assaultTicket, assaultBefore, MakeAssaultAfter(groupResult: "Defeat")) == null,
                "Assault boundary with Defeat result must return null.");
        });

        // R26-5 (B-P1-5), corrected in R279. A missing contact has no decoy verdict.
        run("R26-5 (B-P1-5): track_army & disorganize_army need positive evidence even on a still-visible tile", () =>
        {
            foreach (var (op, order) in new[] { ("track_army", "OrderTrackArmy"), ("disorganize_army", "OrderDisorganizeArmy") })
            {
                EmpireCompleteHumanView MakeFieldView(int frame, string vis, ulong hexArmyGuid, List<ArmyCompleteState>? foreignArmies, bool keepActor = true)
                {
                    var v = BuildView(seat: 1, turn: 50, frame: frame);
                    v.Map.ExploredHexTiles.Add(new HexTileCompleteState
                    {
                        TileIndex = 2, Column = 2, Row = 0, VisibilityState = vis, VisibleArmyGuid = hexArmyGuid
                    });
                    var ownArmy = new ArmyCompleteState
                    {
                        ArmyGuid = 33UL, OwnerEmpireIndex = 1, TileIndex = 1, Column = 1, Row = 0,
                        Units = keepActor ? new() { new UnitCompleteState { UnitGuid = 31UL, DefinitionName = "Unit_Spy" } } : new()
                    };
                    v.Military.OwnArmies.Add(ownArmy);
                    if (foreignArmies != null) v.Military.VisibleForeignArmies.AddRange(foreignArmies);
                    return v;
                }

                var targetArmy = new ArmyCompleteState { ArmyGuid = 500UL, OwnerEmpireIndex = 2, TileIndex = 2, Column = 2, Row = 0 };
                var before = MakeFieldView(500, "LiveVisible", 500UL, new() { targetArmy });
                var cmd = Cmd(op, new()
                {
                    ["armyGuid"] = "33", ["unitGuid"] = "31", ["tileIndex"] = "2",
                    ["targetGuid"] = "500", ["observedOwner"] = "2"
                });
                var ticket = OkTicket(op, order);

                // Only the original hex is still visible. There is no observation of the target's fate.
                var afterLost = MakeFieldView(505, "LiveVisible", 0UL, new());
                var lost = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterLost);
                Assert(lost.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                       lost.Feedback.StartsWith("Do not resubmit automatically.", StringComparison.Ordinal) &&
                       lost.Feedback.Contains("no longer confirms", StringComparison.Ordinal) &&
                       !lost.Feedback.Contains("decoy", StringComparison.OrdinalIgnoreCase) &&
                       !lost.Feedback.Contains("destroy", StringComparison.OrdinalIgnoreCase),
                    $"{op} must leave the contact's fate unverified, got {lost.Outcome}: {lost.Feedback}");

                // Negative 1: target tile became fogged
                var afterFog = MakeFieldView(505, "ExploredNotVisible", 0UL, new());
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterFog).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    $"{op} on fogged tile must remain PendingOrUnverified.");

                // Negative 2: target army 500 moved to another visible tile (not destroyed!)
                var movedArmy = new ArmyCompleteState { ArmyGuid = 500UL, OwnerEmpireIndex = 2, TileIndex = 3, Column = 3, Row = 0 };
                var afterMoved = MakeFieldView(505, "LiveVisible", 0UL, new() { movedArmy });
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterMoved).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    $"{op} when target army moved elsewhere must remain PendingOrUnverified.");

                // Negative 3: acting unit left parent army
                var afterNoActor = MakeFieldView(505, "LiveVisible", 0UL, new(), keepActor: false);
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterNoActor).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    $"{op} without actor remaining in parent must remain PendingOrUnverified.");

                // Negative 4: unbound ticket (PostOrderResponse != "Valid")
                var badTicket = OkTicket(op, order, post: "");
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, badTicket, before, afterLost).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    $"{op} with unbound ticket must remain PendingOrUnverified.");
            }
        });

        // R26-6 (B-P1-6 & B-P1-7): TrialReplies.Recoverable 408/timeout/pre-connect + PlayerTrial history sanitization
        run("R26-6 (B-P1-6 & B-P1-7): TrialReplies.Recoverable handles 408/timeout/connection failures and PlayerTrial sanitizes malformed tool calls", () =>
        {
            var prof = new LlmEndpointProfile { Model = "test-model", ReasoningEffort = "high", MaxOutputTokens = 8192 };
            LlmCallAuditRecord BaseFail(int status, string err = "", Dictionary<int, string>? conn = null) => new()
            {
                Succeeded = false, PhaseKind = "Interactive", SubPhaseIndex = 1, Round = 5,
                HttpStatusCode = status, ErrorMessage = err, StreamRequested = false, Attempts = 1,
                PriorConnectionFailures = conn ?? new(),
                RequestedModel = prof.Model, ReasoningEffort = prof.ReasoningEffort, MaxOutputTokens = prof.MaxOutputTokens
            };

            Assert(TrialReplies.Recoverable(BaseFail(408), 20, prof), "HTTP 408 must be recoverable.");
            Assert(!TrialReplies.Recoverable(BaseFail(0, "Request timeout after 120s (attempt 3/3)."),20,prof),
                "One attempt cannot substantiate a three-attempt timeout string.");
            prof.RequestTimeoutSeconds=120;prof.MaxRetries=3;
            var timed=BaseFail(0,"Request timeout after 120s (attempt 3/3).");
            timed.Attempts=3;timed.TotalElapsedMs=367000;timed.FinalTransportStage="RequestTimeout";
            timed.PriorRetries=[new(1,RetryReason.TimeoutBeforeHeaders,0,120000,2000),new(2,RetryReason.TimeoutBeforeHeaders,0,120000,5000)];
            Assert(TrialReplies.Recoverable(timed,20,prof),"Verified timer exhaustion must stay recoverable.");
            Assert(TrialReplies.Recoverable(BaseFail(0, "connect failed", new() { [1] = "ConnectionRefused" }), 20, prof),
                "HTTP 0 with PriorConnectionFailures must be recoverable.");

            // Negative guards
            Assert(!TrialReplies.Recoverable(BaseFail(0, "Malformed response body"), 20, prof),
                "HTTP 0 without timeout prefix or connection failure must NOT be recoverable.");
            Assert(!TrialReplies.Recoverable(BaseFail(400), 20, prof), "HTTP 400 must NOT be recoverable.");
            var withTokens = BaseFail(408); withTokens.PromptTokens = 10;
            Assert(!TrialReplies.Recoverable(withTokens, 20, prof), "HTTP 408 with non-zero tokens must NOT be recoverable.");
            var withFinish = BaseFail(408); withFinish.FinishReason = "stop";
            Assert(!TrialReplies.Recoverable(withFinish, 20, prof), "HTTP 408 with FinishReason must NOT be recoverable.");

            string trialSrc = ReadRepo("src/HumankindArena.Orchestrator/Scenarios/PlayerTrial.cs");
            Assert(trialSrc.Contains("ToolCalls=EmpireTurnToolSession.SanitizeToolCallsForHistory(result.ToolCalls)", StringComparison.Ordinal),
                "PlayerTrial.cs must sanitize ToolCalls via EmpireTurnToolSession.SanitizeToolCallsForHistory.");
        });

        // R26-7 (B-P2-1, B-P2-2, B-P2-3): Wake-up wave quota charging, resume restoration, monotonic stride, InvalidAgentOp & army_upkeep description
        run("R26-7 (B-P2-1..3): Wake-up wave quota charges attemptedSet only, TrialReplies restores wave counts, constant monotonic stride, InvalidAgentOp & squadronId desc", () =>
        {
            // (a) ApplyAttemptedWakeUpWaveQuota
            var seatReg = new Dictionary<int, int>();
            var targets = new[]
            {
                (0, ArenaMatchRunner.WakeUpWaveKind.Regular, 1),
                (1, ArenaMatchRunner.WakeUpWaveKind.Tactical, 1)
            };
            // Empty attemptedSet -> zero quota burned
            var r0 = ArenaMatchRunner.ApplyAttemptedWakeUpWaveQuota(0, 0, seatReg, targets, new HashSet<int>());
            Assert(r0 == (0, 0) && seatReg.Count == 0, "Empty attemptedSet must not charge any wake-up wave quota.");
            // Only seat 1 (Tactical) attempted -> Seat 0 Regular untouched, Tactical incremented
            var r1 = ArenaMatchRunner.ApplyAttemptedWakeUpWaveQuota(0, 0, seatReg, targets, new HashSet<int> { 1 });
            Assert(r1 == (0, 1) && !seatReg.ContainsKey(0), "Unattempted Regular seat must not burn SeatRegularWaves or RegularWaves.");
            // Both attempted -> both charged
            var r2 = ArenaMatchRunner.ApplyAttemptedWakeUpWaveQuota(0, 1, seatReg, targets, new HashSet<int> { 0, 1 });
            Assert(r2 == (1, 2) && seatReg[0] == 1, "Attempted Regular+Tactical seats must charge respective quotas.");

            // (b) TrialReplies.ComputeSpentWakeUpWaves
            var cfg = new ArenaMatchConfig { EnableTacticalBattles = true, MaxSubPhasesPerTurn = 4, MaxSameTurnWakeUpWaves = 3, MaxTacticalWakeUpWaves = 12 };
            var calls = new List<LlmCallAuditRecord>
            {
                new() { EmpireIndex = 0, PhaseKind = "Interactive", SubPhaseIndex = 1, Round = 1 },
                new() { EmpireIndex = 0, PhaseKind = "WakeUp", SubPhaseIndex = 2, Round = 1, ActiveTools = new() { "diplomacy", "end_turn" } },
                new() { EmpireIndex = 1, PhaseKind = "WakeUp", SubPhaseIndex = 2, Round = 1, ActiveTools = new() { "battle_command" } },
                new() { EmpireIndex = 0, PhaseKind = "WakeUp", SubPhaseIndex = 3, Round = 1, ActiveTools = new() { "resolve_event", "end_turn" } }
            };
            var battlePhases = new HashSet<(int, int)> { (1, 2) };
            var spent = TrialReplies.ComputeSpentWakeUpWaves(cfg, calls, battlePhases);
            Assert(spent.RegularWaves == 2 && spent.TacticalWaves == 1 &&
                   spent.SeatRegularWaves.GetValueOrDefault(0) == 2 && !spent.SeatRegularWaves.ContainsKey(1),
                $"ComputeSpentWakeUpWaves mismatch: reg={spent.RegularWaves}, tac={spent.TacticalWaves}, seat0={spent.SeatRegularWaves.GetValueOrDefault(0)}.");

            // (c) Monotonic ComputeCallIndexWithinTurn with constant stride including TacticalWakeUpRounds
            Assert(EmpireTurnToolSession.ComputeTurnCallStride(14, 30) == 30, "Stride(14, 30) must be 30.");
            Assert(EmpireTurnToolSession.ComputeTurnCallStride(55, 12) == 55, "Stride(55, 12) must be 55.");
            int sp2Last = EmpireTurnToolSession.ComputeCallIndexWithinTurn(2, 25, maxRounds: 30, configuredPlayerRoundsPerTurn: 14, configuredTacticalWakeUpRounds: 30);
            int sp3First = EmpireTurnToolSession.ComputeCallIndexWithinTurn(3, 1, maxRounds: 4, configuredPlayerRoundsPerTurn: 14, configuredTacticalWakeUpRounds: 30);
            Assert(sp2Last == 55 && sp3First == 61 && sp3First > sp2Last,
                $"SubPhase 3 round 1 ({sp3First}) must stay strictly above SubPhase 2 round 25 ({sp2Last}).");

            // (d) MilitaryTranslator unknown agent_action op -> InvalidAgentOp + army_upkeep description mentions squadronId
            var v = BuildView(seat: 1, turn: 30, frame: 100);
            var (agErr, agCmd) = SimulationOrderToolHandler.TranslateToBridgeCommand("ag-bad", "agent_action",
                new() { ["op"] = "sabotage", ["armyId"] = "33", ["x"] = "2", ["y"] = "1" }, v);
            Assert(agCmd == null && agErr != null && agErr.Contains("[InvalidAgentOp]", StringComparison.Ordinal),
                $"Unknown agent_action op must return InvalidAgentOp (not MissingState), got: {agErr}");

            string upkeepDesc = TurnToolCatalog.AllSpecs["army_upkeep"].ShortDescription;
            Assert(upkeepDesc.Contains("squadronId", StringComparison.Ordinal) &&
                   upkeepDesc.Contains("heal/upgrade", StringComparison.Ordinal),
                $"army_upkeep description must document squadronId for heal/upgrade, got: {upkeepDesc}");
        });

        // R26-8 (C-P0-1, C-P1, C-P2 WebDashboard): app.js XSS/labels, WatchSeries, WatchLive map_ping, LiveTelemetryService
        run("R26-8 (WebDashboard): app.js XSS & labels, WatchSeries Stopped/Failed/Aborted timeline alignment, WatchLive map_ping, LiveTelemetryService safe config/sort/IDisposable", () =>
        {
            // (a) app.js XSS & labels runtime verification via Node
            string appJsPath = Path.Combine(FindRepoRoot(), "src", "HumankindArena.WebDashboard", "wwwroot", "app.js");
            string appJs = File.ReadAllText(appJsPath);
            Assert(appJs.Contains("fetch('/api/runs?limit=100')", StringComparison.Ordinal) &&
                   appJs.Contains("statusNorm === 'claimed' ? 'Claimed'", StringComparison.Ordinal),
                "app.js must request /api/runs?limit=100 and label claimed wonders consistently.");

            string nodeScript = @"
const fs = require('node:fs');
const src = fs.readFileSync(process.argv[1], 'utf8');
function block(from, to) {
  const s = src.indexOf('  function ' + from + '(');
  const e = src.indexOf('  function ' + to + '(', s);
  if (s < 0 || e <= s) throw new Error('missing block ' + from);
  return src.slice(s, e);
}
const api = new Function(`
  function empStyle() { return { short: 'E0', color: '#111', rawHex: '#111' }; }
  function toolMeta(n) { return { label: n }; }
  function resolveConstructibleName(n) { return String(n || ''); }
  ${block('esc', 'signedDec')}
  ${block('parseFiniteIntCoord', 'formatStrategicDocHtml')}
  return { parseFiniteIntCoord, summarizeToolOperation, renderVisualOperationCardHtml };
`)();
const xssTc = {
  toolName: 'move_army', empireIndex: 0, turn: 5, round: 1, succeeded: true,
  mapX: '1"" onmouseover=""alert(1)', mapY: 2,
  argumentsJson: JSON.stringify({ armyId: '7', x: '3"" onclick=""alert(2)', y: 4 })
};
const html = api.renderVisualOperationCardHtml(xssTc, 0, false);
if (html.includes('onmouseover=') || html.includes('onclick=') || html.includes('data-hk-fly'))
  throw new Error('XSS payload leaked into data-hk-fly: ' + html);
const buyoutPop = api.summarizeToolOperation({ toolName: 'city_buyout', argumentsJson: JSON.stringify({ mode: 'pop' }) });
const buyoutInf = api.summarizeToolOperation({ toolName: 'city_buyout', argumentsJson: JSON.stringify({ mode: 'influence' }) });
const workers = api.summarizeToolOperation({ toolName: 'city_workers', argumentsJson: JSON.stringify({ job: 'food', toJob: 'science', delta: 2 }) });
if (buyoutPop.chips[0]?.text !== 'Population buyout' || buyoutInf.chips[0]?.text !== 'Influence buyout')
  throw new Error('Buyout labels wrong: ' + JSON.stringify([buyoutPop, buyoutInf]));
if (!workers.chips[0]?.text.includes('Farmers') || !workers.chips[0]?.text.includes('Researchers') || !workers.chips[0]?.text.includes('2'))
  throw new Error('city_workers label wrong: ' + JSON.stringify(workers));
console.log('APPJS_OK');
";
            var psi = new ProcessStartInfo("node", $"-e \"{nodeScript.Replace("\"", "\\\"").Replace("\r", "").Replace("\n", " ")}\" \"{appJsPath}\"")
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false
            };
            using (var proc = Process.Start(psi)!)
            {
                string stdout = proc.StandardOutput.ReadToEnd();
                string stderr = proc.StandardError.ReadToEnd();
                proc.WaitForExit(10000);
                Assert(proc.ExitCode == 0 && stdout.Contains("APPJS_OK", StringComparison.Ordinal),
                    $"app.js node check failed (exit={proc.ExitCode}): {stderr} {stdout}");
            }

            // (b) WatchSeries on Stopped/Failed/Aborted with timeline alignment & WatchLive map_ping
            var webAsm = LoadSiblingAssembly("HumankindArena.WebDashboard", "net8.0", "HumankindArena.WebDashboard.dll");
            var libType = webAsm.GetType("HumankindArena.WebDashboard.WatchLibrary")!;
            string tempRoot = Path.Combine(Path.GetTempPath(), "hk_r26_web_" + Guid.NewGuid().ToString("N")[..8]);
            string runsDir = Path.Combine(tempRoot, "runs");
            string configsDir = Path.Combine(tempRoot, "configs");
            Directory.CreateDirectory(runsDir);
            Directory.CreateDirectory(configsDir);
            try
            {
                static object SeatView(string gid, int turn, int seat, double fame) => new
                {
                    Meta = new { GameId = gid, LoadId = "ld1", Turn = turn, SandboxFrame = turn * 10, EmpireIndex = seat, NumberOfMajorEmpires = 2, WorldWidth = 10, WorldHeight = 10, OwnFame = fame, OwnFameExact = (decimal)fame },
                    EraAndCulture = new { CurrentEraIndex = 1, CurrentFactionName = $"Cult_{seat}" },
                    Economy = new { MoneyStock = 100.0, MoneyNet = 10.0, InfluenceStock = 50.0, ResearchNet = 12.0, TotalCitiesPopulation = 4 },
                    Military = new { OwnArmies = Array.Empty<object>(), ActiveBattles = Array.Empty<object>(), ActiveSieges = Array.Empty<object>() },
                    Settlements = Array.Empty<object>(),
                    Diplomacy = new { NumberOfWars = 0, Demands = Array.Empty<object>(), SurrenderPropositions = Array.Empty<object>() },
                    Technology = new { CompletedCount = 1 }
                };

                foreach (string st in new[] { "Stopped", "Failed", "Aborted" })
                {
                    string rDir = Path.Combine(runsDir, $"run_{st}");
                    Directory.CreateDirectory(rDir);
                    string gid = $"gid-{st}";
                    File.WriteAllText(Path.Combine(rDir, "match_manifest.json"), JsonSerializer.Serialize(new
                    {
                        RunId = $"run_{st}", GameId = gid, LoadId = "ld1", LastLoadId = "ld1",
                        StartedAtUtc = "2026-12-17T00:00:00Z", Status = st,
                        NumberOfMajorEmpires = 2, FirstRecordedTurn = 1, LastRecordedTurn = 3, TotalLlmCalls = 6
                    }));
                    for (int t = 1; t <= 3; t++)
                    {
                        WriteGzipJson(Path.Combine(rDir, "turns", $"turn_{t:D4}", "empire_0", "human_view.json.gz"), SeatView(gid, t, 0, 100 * t));
                        if (t <= 2)
                            WriteGzipJson(Path.Combine(rDir, "turns", $"turn_{t:D4}", "empire_1", "human_view.json.gz"), SeatView(gid, t, 1, 80 * t));
                    }
                }

                using (var lib = (IDisposable)Activator.CreateInstance(libType, BindingFlags.NonPublic | BindingFlags.Instance, null,
                    new object[] { runsDir, Array.Empty<string>(), "http://127.0.0.1:18765" }, null)!)
                {
                    var listMethod = libType.GetMethod("List", BindingFlags.NonPublic | BindingFlags.Instance)!;
                    var seriesMethod = libType.GetMethod("Series", BindingFlags.NonPublic | BindingFlags.Instance)!;
                    var archives = (Array)listMethod.Invoke(lib, new object[] { true })!;
                    Assert(archives.Length == 3, $"Expected 3 Stopped/Failed/Aborted archives, got {archives.Length}.");
                    foreach (var arch in archives)
                    {
                        var godLines = (Array?)seriesMethod.Invoke(lib, new object[] { arch!, -1 });
                        Assert(godLines != null && godLines.Length == 2, "WatchSeries must synthesize both seats on Stopped/Failed/Aborted runs.");
                        var p0 = ((IEnumerable)godLines!.GetValue(0)!.GetType().GetProperty("Points")!.GetValue(godLines.GetValue(0)!)!).Cast<object>().ToArray();
                        var p1 = ((IEnumerable)godLines.GetValue(1)!.GetType().GetProperty("Points")!.GetValue(godLines.GetValue(1)!)!).Cast<object>().ToArray();
                        Assert(p0.Length == 3 && p1.Length == 3, $"Eliminated/missing seat must be padded to identical timeline length 3 (got {p0.Length}, {p1.Length}).");
                        Assert((int)p1[2].GetType().GetProperty("Turn")!.GetValue(p1[2])! == 3 &&
                               p1[2].GetType().GetProperty("Fame")!.GetValue(p1[2]) == null,
                            "Turn 3 padded point for Seat 1 must have Turn=3 and null Fame.");
                    }

                    // WatchLive.ReadActivity keeps map_ping and excludes read-only map lenses
                    var cacheType = libType.GetNestedType("ActivityCache", BindingFlags.NonPublic)!;
                    var readAct = libType.GetMethod("ReadActivity", BindingFlags.NonPublic | BindingFlags.Instance)!;
                    var cacheInst = Activator.CreateInstance(cacheType, nonPublic: true)!;
                    foreach (string tool in new[] { "map_ping", "map_atlas", "map_city", "map_hex", "map_pins", "map_route" })
                    {
                        byte[] raw = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { Turn = 1, EmpireIndex = 0, Round = 1, ToolName = tool, Succeeded = true }));
                        readAct.Invoke(lib, new object[] { cacheInst, raw, raw.Length });
                    }
                    var recentDict = (IDictionary)cacheType.GetField("Recent", BindingFlags.Public | BindingFlags.Instance)!.GetValue(cacheInst)!;
                    var qObj = ((IEnumerable)recentDict[(1, 0)]!).Cast<object>().ToArray();
                    Assert(qObj.Length == 1 && (string)qObj[0].GetType().GetProperty("ToolName")!.GetValue(qObj[0])! == "map_ping",
                        $"WatchLive.ReadActivity must include only map_ping (got {qObj.Length} entries).");
                }

                // (c) LiveTelemetryService IDisposable, numeric sort (call_100 > call_99, turn_10000 > turn_9999), safe regular file check
                var svcType = webAsm.GetType("HumankindArena.WebDashboard.LiveTelemetryService")!;
                Assert(typeof(IDisposable).IsAssignableFrom(svcType), "LiveTelemetryService must implement IDisposable.");
                var parseTurn = svcType.GetMethod("ParseTurnDirNumber", BindingFlags.NonPublic | BindingFlags.Static)!;
                var parseCall = svcType.GetMethod("ParseCallArtifactOrder", BindingFlags.NonPublic | BindingFlags.Static)!;
                Assert((int)parseTurn.Invoke(null, new object[] { "turn_10000" })! > (int)parseTurn.Invoke(null, new object[] { "turn_9999" })!,
                    "turn_10000 must sort numerically above turn_9999.");
                var ord100 = ((int CallIndex, long Seq))parseCall.Invoke(null, new object[] { "call_100_reasoning.md" })!;
                var ord99 = ((int CallIndex, long Seq))parseCall.Invoke(null, new object[] { "call_99_reasoning.md" })!;
                Assert(ord100.CallIndex == 100 && ord99.CallIndex == 99 && ord100.CompareTo(ord99) > 0,
                    "call_100_reasoning.md must sort numerically above call_99_reasoning.md.");

                string empDir = Path.Combine(runsDir, "run_Stopped", "turns", "turn_0003", "empire_0");
                File.WriteAllText(Path.Combine(empDir, "call_99_reasoning.md"), "reasoning from call 99");
                File.WriteAllText(Path.Combine(empDir, "call_100_reasoning.md"), "reasoning from call 100");
                var svc = (IDisposable)Activator.CreateInstance(svcType, new object[] { runsDir, "http://127.0.0.1:18765" })!;
                try
                {
                    var brain = svcType.GetMethod("GetEmpireBrainSnapshot")!.Invoke(svc, new object?[] { "run_Stopped", 0 })!;
                    string label = (string)brain.GetType().GetProperty("latestCallLabel")!.GetValue(brain)!;
                    Assert(label.Contains("call_100", StringComparison.Ordinal),
                        $"GetEmpireBrainSnapshot must select call_100 over call_99, got {label}.");
                }
                finally
                {
                    svc.Dispose();
                    svc.Dispose(); // idempotent disposal
                }
                string teleSrc = ReadRepo("src/HumankindArena.WebDashboard/Telemetry/LiveTelemetryService.cs");
                Assert(teleSrc.Contains("IsSafeDirectory(_configsRoot)", StringComparison.Ordinal) &&
                       teleSrc.Contains("if (!IsSafeRegularFile(f.FullName)) continue;", StringComparison.Ordinal),
                    "LookupConfigMaxTurnsForRunName must enforce IsSafeDirectory and IsSafeRegularFile.");
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
            }
        });

        // R26-9 (C-P1 OverlayHud): Timeout -> PendingVerification, run-switch reset, >4MB skip, AllAiAutoPlay preserved, cache lock & Attached territories
        run("R26-9 (OverlayHud): Timeout->PendingVerification (no v0.3.0), run-switch reset, >4MB non-stall, vision preserves AllAiAutoPlay, cache lock & Attached territories", () =>
        {
            var hudAsm = LoadSiblingAssembly("HumankindArena.OverlayHud", "net8.0-windows", "HumankindArena.OverlayHud.dll");
            var fmtType = hudAsm.GetType("HumankindArena.OverlayHud.ActionSummaryFormatter")!;
            var kindType = hudAsm.GetType("HumankindArena.OverlayHud.ActionOutcomeKind")!;
            var inspType = hudAsm.GetType("HumankindArena.OverlayHud.EmpireInspectorService")!;
            var trackerType = hudAsm.GetType("HumankindArena.OverlayHud.LiveArenaStateTracker")!;

            // (a) Timeout -> PendingVerification (NOT Dispatched / v0.3.0)
            Assert(Enum.GetNames(kindType).Contains("PendingVerification") && !Enum.GetNames(kindType).Contains("Dispatched"),
                "ActionOutcomeKind must replace Dispatched with PendingVerification.");
            var classify = fmtType.GetMethod("ClassifyOutcome", BindingFlags.Public | BindingFlags.Static)!;
            var res = classify.Invoke(null, new object?[] { false, "Timeout" })!;
            object kindVal = res.GetType().GetField("Item1")!.GetValue(res)!;
            string labelVal = (string)res.GetType().GetField("Item2")!.GetValue(res)!;
            Assert(kindVal.ToString() == "PendingVerification" && labelVal.Contains("? Unverified", StringComparison.Ordinal) && !labelVal.Contains("Dispatched", StringComparison.Ordinal),
                $"Timeout must classify as PendingVerification (? Unverified), got ({kindVal}, {labelVal}).");

            var explain = fmtType.GetMethod("ExplainActionAuditDetail", BindingFlags.Public | BindingFlags.Static)!;
            string detail = (string)explain.Invoke(null, new object?[] { "move_army", null, false, "Timeout", "" })!;
            Assert(detail.Contains("Unverified", StringComparison.Ordinal) && !detail.Contains("v0.3.0", StringComparison.Ordinal) &&
                   !detail.Contains("actually spent", StringComparison.Ordinal),
                $"ExplainActionAuditDetail must not claim v0.3.0 execution: {detail}");

            // (b) EmpireInspectorService: cache lock + Attached territories (not Vassal territories)
            Assert(inspType.GetField("_liveCacheLock", BindingFlags.NonPublic | BindingFlags.Instance) != null,
                "EmpireInspectorService must synchronize live view cache with _liveCacheLock.");
            var buildState = inspType.GetMethod("BuildEmpireStateText", BindingFlags.NonPublic | BindingFlags.Static)!;
            var snapType = hudAsm.GetType("HumankindArena.OverlayHud.OverlaySnapshot")!;
            var view = BuildView(seat: 0, turn: 10, frame: 50);
            view.Settlements.Add(new SettlementCompleteState { SettlementGuid = 10UL, Name = "Cap", Status = "City", AttachedTerritoryIndices = new() { 1, 2 } });
            string stateText = (string)buildState.Invoke(null, new object?[] { 0, 10, view, Activator.CreateInstance(snapType)! })!;
            Assert(stateText.Contains("Attached territories: 2", StringComparison.Ordinal) && !stateText.Contains("Vassal territories", StringComparison.Ordinal),
                "AttachedTerritoryIndices must render as Attached territories (not Vassal territories).");

            // (c) LiveArenaStateTracker: vision preserves AllAiAutoPlay, >4MB non-stall, run-switch resets metadata, retention caps
            string tempRoot = Path.Combine(Path.GetTempPath(), "hk_r26_hud_" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(tempRoot);
            try
            {
                string run1 = Path.Combine(tempRoot, "run_1");
                Directory.CreateDirectory(run1);
                File.WriteAllText(Path.Combine(run1, "match_manifest.json"), JsonSerializer.Serialize(new
                {
                    RunId = "run_1",
                    RedactedConfig = new { MaxTurns = 300, DefaultModelProfile = new { Model = "old-model", ReasoningEffort = "xhigh" } }
                }));

                using var handler = new CaptureHandler();
                var ctor = trackerType.GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, null,
                    new[] { typeof(string), typeof(string), typeof(HttpMessageHandler), typeof(bool) }, null)!;
                using var tracker = (IDisposable)ctor.Invoke(new object?[] { "http://127.0.0.1:18780", tempRoot, handler, false });

                // Vision toggle must NOT send AllAiAutoPlay=true
                var setVis = trackerType.GetMethod("SetSpectatorVisionAsync", BindingFlags.Public | BindingFlags.Instance)!;
                bool okVis = ((Task<bool>)setVis.Invoke(tracker, new object[] { "Empire", 2 })!).GetAwaiter().GetResult();
                Assert(okVis && handler.LastBody != null && !handler.LastBody.Contains("AllAiAutoPlay", StringComparison.OrdinalIgnoreCase),
                    $"SetSpectatorVisionAsync must omit/preserve AllAiAutoPlay, sent: {handler.LastBody}");

                // ReadNewLinesShared skips oversized line (> maxChunkBytes) without permanent stall, while holding short partial lines
                var readLines = trackerType.GetMethod("ReadNewLinesShared", BindingFlags.NonPublic | BindingFlags.Instance)!;
                string bigPath = Path.Combine(tempRoot, "oversized.jsonl");
                File.WriteAllText(bigPath, new string('X', 256) + "\n{\"Turn\":7}\n", Encoding.UTF8);
                object[] invokeArgs = { bigPath, 0L, 128 };
                var got = (List<string>)readLines.Invoke(tracker, invokeArgs)!;
                long newOffset = (long)invokeArgs[1];
                Assert(got.Count == 1 && got[0] == "{\"Turn\":7}" && newOffset == new FileInfo(bigPath).Length,
                    $"ReadNewLinesShared must skip oversized line and read subsequent line cleanly (got={got.Count}, offset={newOffset}).");

                string partialPath = Path.Combine(tempRoot, "partial.jsonl");
                File.WriteAllText(partialPath, "{\"Turn\":8", Encoding.UTF8);
                object[] partialArgs = { partialPath, 0L, 128 };
                var partialGot = (List<string>)readLines.Invoke(tracker, partialArgs)!;
                Assert(partialGot.Count == 0 && (long)partialArgs[1] == 0L,
                    "ReadNewLinesShared must hold offset on short unterminated line.");

                // Run-switch resets _maxTurns, _modelName, _reasoningEffort
                var refreshRun = trackerType.GetMethod("RefreshActiveRunDirectory", BindingFlags.NonPublic | BindingFlags.Instance)!;
                var readManifest = trackerType.GetMethod("ReadManifestIfUpdated", BindingFlags.NonPublic | BindingFlags.Instance)!;
                refreshRun.Invoke(tracker, null);
                readManifest.Invoke(tracker, null);
                Assert((int)trackerType.GetField("_maxTurns", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(tracker)! == 300 &&
                       (string)trackerType.GetField("_modelName", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(tracker)! == "old-model",
                    "Run 1 metadata did not load.");

                string run2 = Path.Combine(tempRoot, "run_2");
                Directory.CreateDirectory(run2);
                string m2 = Path.Combine(run2, "match_manifest.json");
                File.WriteAllText(m2, "{\"RunId\":\"run_2\"}");
                File.SetLastWriteTimeUtc(m2, DateTime.UtcNow.AddSeconds(10));
                trackerType.GetField("_lastRunScanUtc", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(tracker, DateTime.MinValue);
                refreshRun.Invoke(tracker, null);
                Assert((int)trackerType.GetField("_maxTurns", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(tracker)! == 150 &&
                       (string)trackerType.GetField("_modelName", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(tracker)! == string.Empty &&
                       (string)trackerType.GetField("_reasoningEffort", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(tracker)! == string.Empty,
                    "Run switch must reset _maxTurns, _modelName, and _reasoningEffort.");

                Assert((int)trackerType.GetField("MaxRetainedLlmCalls", BindingFlags.NonPublic | BindingFlags.Static)!.GetRawConstantValue()! > 0 &&
                       (int)trackerType.GetField("MaxRetainedAuditedActions", BindingFlags.NonPublic | BindingFlags.Static)!.GetRawConstantValue()! > 0 &&
                       (int)trackerType.GetField("MaxRetainedTelegramKeys", BindingFlags.NonPublic | BindingFlags.Static)!.GetRawConstantValue()! > 0,
                    "LiveArenaStateTracker must define bounded retention caps.");
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
            }
        });

        // R26-10: Strict file line caps & zero synthetic secret prefixes
        run("R26-10 (Hygiene): Track 3 modified C# files obey strict line caps and contain zero synthetic secret prefixes", () =>
        {
            (string Rel, int Cap)[] caps =
            {
                ("src/HumankindArena.Orchestrator/Tools/Queues/DecisionBuyout.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/BilateralEvidence.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/BattleOrderEvidence.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/SimulationOrderToolHandler.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/TacticalReceipt.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/ClosedSiegeEvidence.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/FieldOperationEvidence.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Translators/MilitaryTranslator.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/Catalog/MilitaryAndCombatToolDefs.cs", 980),
                ("src/HumankindArena.Orchestrator/Scenarios/TrialReplies.cs", 980),
                ("src/HumankindArena.Orchestrator/Scenarios/PlayerTrial.cs", 980),
                ("src/HumankindArena.Orchestrator/ArenaMatchRunner.cs", 980),
                ("src/HumankindArena.Orchestrator/ArenaMatchRunner.Readiness.cs", 980),
                ("src/HumankindArena.Orchestrator/EmpireTurnToolSession.cs", 998),
                ("src/HumankindArena.Orchestrator/Tests/Round26OrchestratorPlatformAndSecurity20Tests.cs", 980),
                ("src/HumankindArena.WebDashboard/Watch/WatchSeries.cs", 980),
                ("src/HumankindArena.WebDashboard/Watch/WatchLive.cs", 980),
                ("src/HumankindArena.WebDashboard/Telemetry/LiveTelemetryService.cs", 980),
                ("src/HumankindArena.OverlayHud/ActionSummaryFormatter.cs", 980),
                ("src/HumankindArena.OverlayHud/EmpireInspectorService.cs", 980),
                ("src/HumankindArena.OverlayHud/LiveArenaStateTracker.cs", 980),
                ("src/HumankindArena.OverlayHud/LiveArenaStateTracker.LogTailers.cs", 980)
            };
            string root = FindRepoRoot();
            var secretRx = new System.Text.RegularExpressions.Regex(@"\b" + "sk" + @"-[A-Za-z0-9_-]{8,}");
            foreach (var (rel, cap) in caps)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                int lines = File.ReadAllLines(full).Length;
                Assert(lines > 0 && lines <= cap, $"{rel} has {lines} lines (strict cap <= {cap}).");
                string text = File.ReadAllText(full);
                Assert(!secretRx.IsMatch(text),
                    $"{rel} must not contain synthetic secret prefix.");
            }
        });
    }
}
