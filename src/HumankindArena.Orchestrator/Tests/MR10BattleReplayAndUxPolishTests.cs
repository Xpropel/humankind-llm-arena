using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-10 Beta verification suite:
/// - BattleTurnPanel AllowedControls (permission flags) vs OwnAIControl/OwnAutoDeploy (live toggles),
///   overlapping terrain bitmask + Regular (bit 1) + sight-filtered arena subset annotations,
///   and non-Ambush round-cap wording.
/// - ResearchTreePanel pinned sidecar header (GameId/LoadId/Turn/Frame), live/sidecar Available vs
///   Queued overlap breakdown, and offline fallback Queued/[Q#i] clarity.
/// - MilitaryNativeBreakdownPanel pre-air Era 3 0 (none built) vs unknown (null DTO) distinction and
///   [active]/[inactive] legend threshold (>= 2 slots).
/// - BattleOrderEvidence fail-closed acknowledge_battle_result (including State 17 -> 19 Finished),
///   end_round null-element guard, and mismatched ActionId rejection.
/// </summary>
public static class MR10BattleReplayAndUxPolishTests
{
    public static void Register(Action<string, Action> run)
    {
        run("MR10-UX-1: BattleTurnPanel separates AllowedControls permission flags from live OwnAIControl/OwnAutoDeploy toggles", () =>
        {
            var view = BuildBaseView(seat: 0, width: 40, height: 30, turn: 93, frame: 42);
            var battle = new BattleCompleteState
            {
                BattleGuid = 5064UL,
                BattleType = "Field",
                BattleState = "ContenderRound",
                IsAmbush = false,
                BattleArenaConfigKind = "Ground",
                CurrentRound = 1,
                MaximumRoundCount = 12,
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                BattleTileIndex = 10 * 40 + 12,
                BattleColumn = 12,
                BattleRow = 10,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 0,
                    BattleState = "ContenderRound",
                    PlayerControlEnabled = true,
                    OwnContenderVerified = true,
                    OwnGroupRole = "Attacker",
                    ForceAIControl = false,
                    AutoDeploy = false,
                    CanSetAiControlNow = true,
                    CanSetAutoDeployNow = true,
                    NativeResultPresentationActive = false,
                    VisibleArenaTiles = new List<int> { 101, 102, 103, 104 }
                },
                Report = new BattleReportDto
                {
                    Available = true,
                    RoundCount = 1,
                    IsAmbush = false,
                    Units = new List<BattleReportUnitDto>()
                }
            };
            view.Military.ActiveBattles.Add(battle);

            string panel = EnginePanelInspector.InspectPanel(view, "military", "battle:5064");
            Assert(panel.Contains("Current live toggles | OwnAIControl=False, OwnAutoDeploy=False", StringComparison.Ordinal) &&
                   panel.Contains("AllowedControls (permission flags, not live state) | ai=True auto_deploy=True", StringComparison.Ordinal) &&
                   !panel.Contains("Own AI control=", StringComparison.Ordinal) &&
                   !panel.Contains("Controls | ai=", StringComparison.Ordinal),
                $"BattleTurnPanel must clearly separate live toggles from permission flags:\n{panel}");

            // Native result transition path also clarifies permission flags vs live state.
            battle.BattleState = "ResultAcknowledge";
            battle.ViewerTurn.BattleState = "ResultAcknowledge";
            battle.ViewerTurn.NativeResultPresentationActive = true;
            battle.ViewerTurn.CanSetAiControlNow = false;
            battle.ViewerTurn.CanSetAutoDeployNow = true;
            string nativePanel = EnginePanelInspector.InspectPanel(view, "military", "battle:5064");
            Assert(nativePanel.Contains("Current live toggles | OwnAIControl=False, OwnAutoDeploy=False", StringComparison.Ordinal) &&
                   nativePanel.Contains("Native validators (permission flags, not live state) | AI control=False empire auto-deployment=True", StringComparison.Ordinal),
                $"Native result path must clarify validator permission flags:\n{nativePanel}");
        });

        run("MR10-UX-2: BattleTurnPanel clarifies overlapping terrain bitmask flags, Regular (bit 1), sight subset, and non-Ambush round-cap", () =>
        {
            var taggedBattle = new BattleCompleteState
            {
                BattleGuid = 5065UL,
                IsAmbush = false,
                BattleArenaConfigKind = "Ground",
                MaximumRoundCount = 12,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 0,
                    VisibleArenaTiles = new List<int> { 101, 102, 103, 104 }
                },
                VisibleTileTerrainTags = new List<BattleTileTerrainTagDto>
                {
                    new() { TileIndex = 101, RawTileTypeFlags = 1, Tags = new List<string> { "Regular" } },
                    new() { TileIndex = 102, RawTileTypeFlags = 6, Tags = new List<string> { "River", "Forest" } }
                }
            };

            string hints = EnginePanelInspector.FormatOptionalBattleTileTerrainHints(taggedBattle);
            Assert(hints.StartsWith("Arena terrain hints: 2 visible tiles tagged [", StringComparison.Ordinal) &&
                   hints.Contains("2/4 arena tiles; unshown filtered by live sight or untagged", StringComparison.Ordinal) &&
                   hints.Contains("3 overlapping bitmask flags across 2 tiles", StringComparison.Ordinal) &&
                   hints.Contains("Regular=plain/open bit 1", StringComparison.Ordinal) &&
                   hints.Contains("Forest=1", StringComparison.Ordinal) &&
                   hints.Contains("Regular=1", StringComparison.Ordinal) &&
                   hints.Contains("River=1", StringComparison.Ordinal) &&
                   hints.Contains("tile=102:River+Forest", StringComparison.Ordinal),
                $"Terrain hints must explain sight subset, overlapping bitmask flags, and Regular=bit 1:\n{hints}");

            string roundCap = EnginePanelInspector.FormatBattleRoundCapNote(taggedBattle);
            Assert(roundCap.Contains("Round-cap mode: Ground, max=12", StringComparison.Ordinal) &&
                   roundCap.Contains("non-Ambush arena kind; Ambush=3 overrides", StringComparison.Ordinal) &&
                   !roundCap.Contains("Ground/NavalLowRange/NavalHighRange", StringComparison.Ordinal),
                $"Known arena kind round-cap note must avoid listing unrelated kinds:\n{roundCap}");

            var singleNonRegular = new BattleCompleteState
            {
                BattleGuid = 5066UL,
                VisibleTileTerrainTags = new List<BattleTileTerrainTagDto>
                {
                    new() { TileIndex = 201, RawTileTypeFlags = 4, Tags = new List<string> { "Forest" } }
                }
            };
            string simpleHints = EnginePanelInspector.FormatOptionalBattleTileTerrainHints(singleNonRegular);
            Assert(simpleHints.Contains("bitmask flags may overlap across tiles", StringComparison.Ordinal) &&
                   !simpleHints.Contains("Regular=plain/open bit 1", StringComparison.Ordinal) &&
                   !simpleHints.Contains("arena tiles;", StringComparison.Ordinal),
                $"Single non-Regular tile should omit Regular and subset notes:\n{simpleHints}");

            Assert(EnginePanelInspector.FormatOptionalBattleTileTerrainHints(null).Length == 0,
                "Null battle must fail closed cleanly.");
        });

        run("MR10-UX-3: ResearchTreePanel prints pinned sidecar metadata and clarifies Available vs Queued overlap", () =>
        {
            var view = BuildBaseView(seat: 0, width: 40, height: 30, turn: 93, frame: 42);
            view.EraAndCulture.CurrentEraIndex = 2;
            view.Technology = new TechnologyCompleteState
            {
                CompletedCount = 1,
                AvailableCount = 2,
                QueueObserved = true,
                ResearchStockExact = 10m,
                ResearchNetExact = 25m,
                Queue = new List<QueuedTechnologyDto>
                {
                    new() { QueueIndex = 0, DefinitionName = "Technology_Era2_Conquest", LocalizedName = "Conquest", EraIndex = 2, CostExact = 100m, InvestedScienceExact = 20m }
                },
                AllTechnologies = new List<TechnologyNodeDto>
                {
                    new() { DefinitionName = "Technology_Era1_Carpentry", LocalizedName = "Carpentry", EraIndex = 1, State = "Completed" },
                    new() { DefinitionName = "Technology_Era2_Conquest", LocalizedName = "Conquest", EraIndex = 2, State = "Available", IsInQueue = true },
                    new() { DefinitionName = "Technology_Era2_Philosophy", LocalizedName = "Philosophy", EraIndex = 2, State = "Available", IsInQueue = false },
                    new() { DefinitionName = "Technology_Era3_Chivalry", LocalizedName = "Chivalry", EraIndex = 3, State = "LockedByTechnology" }
                }
            };

            var tree = new AllTechnologiesSnapshotDto
            {
                GameId = view.Meta.GameId,
                LoadId = view.Meta.LoadId,
                Turn = view.Meta.Turn,
                EmpireIndex = view.Meta.EmpireIndex,
                SandboxFrame = view.Meta.SandboxFrame,
                Technologies = new List<TechnologyTreeNodeDto>
                {
                    new() { DefinitionName = "Technology_Era1_Carpentry", EraIndex = 1, State = "Completed", IndexInQueue = -1 },
                    new() { DefinitionName = "Technology_Era2_Conquest", EraIndex = 2, State = "Available", IndexInQueue = 0 },
                    new() { DefinitionName = "Technology_Era2_Philosophy", EraIndex = 2, State = "Available", IndexInQueue = -1 },
                    new() { DefinitionName = "Technology_Era3_Chivalry", EraIndex = 3, State = "LockedByTechnology", IndexInQueue = 1 }
                }
            };

            WithTempDir(dir =>
            {
                File.WriteAllText(Path.Combine(dir, EnginePanelInspector.TechTreeSidecarFileName), JsonSerializer.Serialize(tree));
                string sidecarText = EnginePanelInspector.InspectPanel(view, "research", "tree", runDirectory: dir);
                Assert(sidecarText.Contains("[offline sidecar: tech-tree.json]", StringComparison.Ordinal) &&
                       sidecarText.Contains("PinnedSidecar: GameId=mr10-game | LoadId=mr10-load | Turn=93 | Frame=42", StringComparison.Ordinal) &&
                       sidecarText.Contains("Total=4 | Completed=1 | Available=2 | Queued=2 | Locked=1", StringComparison.Ordinal) &&
                       sidecarText.Contains("- Counts note: Available=2 (1 unqueued + 1 also queued) vs Queued=2 (entries carrying [Q#i], 1 non-Available/chained; Queued overlaps Available/Locked and is not added to Total=4).", StringComparison.Ordinal),
                    $"Sidecar research:tree must pin GameId/LoadId/Turn/Frame and explain Available vs Queued overlap:\n{sidecarText}");

                tree.LoadId = "";
                File.WriteAllText(Path.Combine(dir, EnginePanelInspector.TechTreeSidecarFileName), JsonSerializer.Serialize(tree));
                string unpinned = EnginePanelInspector.InspectPanel(view, "research", "tree", runDirectory: dir);
                Assert(!unpinned.Contains("PinnedSidecar:", StringComparison.Ordinal) &&
                       unpinned.Contains("ignored out-of-scope or stale", StringComparison.Ordinal),
                    $"Unpinned sidecar must fail closed without PinnedSidecar line:\n{unpinned}");
            });

            tree.LoadId = view.Meta.LoadId;
            string liveText = EnginePanelInspector.FormatTechTreePanel(view, tree);
            Assert(liveText.Contains("[live /tech-tree]", StringComparison.Ordinal) &&
                   !liveText.Contains("PinnedSidecar:", StringComparison.Ordinal) &&
                   liveText.Contains("- Counts note: Available=2 (1 unqueued + 1 also queued)", StringComparison.Ordinal),
                $"Live /tech-tree should omit PinnedSidecar while retaining Available/Queued counts note:\n{liveText}");

            string expectedConquestLabel = OfficialEnglishLocalization.FormatDefinitionLabel("Conquest", "Technology_Era2_Conquest") + " [Q#0]";
            string fallback = EnginePanelInspector.FormatOfflineTechTreeFallback(view);
            Assert(fallback.Contains("Era=2 | Completed=1 | Available=2 | Locked=1", StringComparison.Ordinal) &&
                   fallback.Contains("| Queued=1", StringComparison.Ordinal) &&
                   fallback.Contains(expectedConquestLabel, StringComparison.Ordinal),
                $"Offline research fallback must report Queued=1 and mark queued available node [Q#0] ({expectedConquestLabel}):\n{fallback}");
        });

        run("MR10-UX-4: MilitaryNativeBreakdownPanel distinguishes 0 (none built) from unknown (null DTO) and gates [active]/[inactive] legend to >= 2 slots", () =>
        {
            Assert(EnginePanelInspector.FormatAirInfrastructureCounts(null) == "Aerodromes=`unknown`, AirportSpawnSites=`unknown`",
                "Null view must report unknown air infrastructure counts.");

            var nullMilView = BuildBaseView(seat: 0, width: 40, height: 30, turn: 93, frame: 42);
            nullMilView.Military = null!;
            Assert(EnginePanelInspector.FormatAirInfrastructureCounts(nullMilView) == "Aerodromes=`unknown`, AirportSpawnSites=`unknown`",
                "Null Military DTO must report unknown air infrastructure counts.");

            var nullListView = BuildBaseView(seat: 0, width: 40, height: 30, turn: 93, frame: 42);
            nullListView.Military.AirportTileIndices = null!;
            Assert(EnginePanelInspector.FormatAirInfrastructureCounts(nullListView) == "Aerodromes=`unknown`, AirportSpawnSites=`unknown`",
                "Null AirportTileIndices list must report unknown air infrastructure counts.");

            var nullSettlementsView = BuildBaseView(seat: 0, width: 40, height: 30, turn: 93, frame: 42);
            nullSettlementsView.Settlements = null!;
            string nullSettlementsCounts = EnginePanelInspector.FormatAirInfrastructureCounts(nullSettlementsView);
            Assert(nullSettlementsCounts == "Aerodromes=`0`, AirportSpawnSites=`0`" &&
                   !nullSettlementsCounts.Contains("none built", StringComparison.Ordinal),
                $"Null Settlements must not claim 'none built': '{nullSettlementsCounts}'");

            var era3Empty = BuildAirView(cityCount: 2, airportTiles: new List<int>(), siloTiles: new List<int>(), extraAirportTiles: new List<int>());
            string era3Counts = EnginePanelInspector.FormatAirInfrastructureCounts(era3Empty);
            Assert(era3Counts == "Aerodromes=`0` (none built), AirportSpawnSites=`0` (none built)",
                $"Era 3 pre-air view must distinguish 0 (none built): '{era3Counts}'");
            string era3InlineAir = EnginePanelInspector.InspectPanel(era3Empty, "military", "air");
            Assert(era3InlineAir.Contains("Airfields/Airports (0): AirportSpawnSites (0) (none built) [native AirFields]", StringComparison.Ordinal) &&
                   !era3InlineAir.Contains("[active]=selected spawn slot", StringComparison.Ordinal),
                $"Era 3 inline air panel must show (none built) and omit slot legend:\n{era3InlineAir}");

            // Single slot (1 silo only, 0 airfields, 0 extras) omits [active]/[inactive] legend.
            var oneSiloInline = BuildAirView(cityCount: 2, airportTiles: new List<int>(), siloTiles: new List<int> { 969 }, extraAirportTiles: new List<int>());
            string oneSiloInlineText = EnginePanelInspector.InspectPanel(oneSiloInline, "military", "air");
            Assert(!oneSiloInlineText.Contains("[active]=selected spawn slot", StringComparison.Ordinal),
                $"Single-slot inline air panel must omit [active]/[inactive] legend:\n{oneSiloInlineText}");

            var oneSiloHoisted = BuildAirView(cityCount: 4, airportTiles: new List<int>(), siloTiles: new List<int> { 969 }, extraAirportTiles: new List<int>());
            string oneSiloHoistedText = EnginePanelInspector.InspectPanel(oneSiloHoisted, "military", "air");
            Assert(!oneSiloHoistedText.Contains("[active]=selected spawn slot", StringComparison.Ordinal),
                $"Single-slot hoisted air panel must omit [active]/[inactive] legend:\n{oneSiloHoistedText}");

            // Single extra built airport (totalSlots == 1) keeps AirportSpawnSites note without slot legend.
            var oneExtraInline = BuildAirView(cityCount: 2, airportTiles: new List<int>(), siloTiles: new List<int>(), extraAirportTiles: new List<int> { 972 });
            string oneExtraText = EnginePanelInspector.InspectPanel(oneExtraInline, "military", "air");
            Assert(oneExtraText.Contains("AirportSpawnSites counts native AirFields", StringComparison.Ordinal) &&
                   !oneExtraText.Contains("[active]=selected spawn slot", StringComparison.Ordinal),
                $"Single extra built airport must omit [active]/[inactive] legend:\n{oneExtraText}");

            // Two slots (>= 2) emit full Air & Missile legend.
            var twoSiloHoisted = BuildAirView(cityCount: 4, airportTiles: new List<int>(), siloTiles: new List<int> { 969, 972 }, extraAirportTiles: new List<int>());
            string twoSiloText = EnginePanelInspector.InspectPanel(twoSiloHoisted, "military", "air");
            Assert(twoSiloText.Contains("[active]=selected spawn slot, [inactive]=built secondary slot (both Air & Missile slots)", StringComparison.Ordinal),
                $"Two-slot hoisted air panel must emit [active]/[inactive] legend:\n{twoSiloText}");
        });

        run("MR10-Audit-1: BattleOrderEvidence handles State 17 -> 19 Finished and stays fail-closed on acknowledge_battle_result, end_round, and mismatched ActionId", () =>
        {
            EmpireCompleteHumanView MakeBattleView(int frame, string state, bool isFinished, bool? canAck, bool? hasAck, bool? nativePres)
            {
                var v = BuildBaseView(seat: 0, width: 40, height: 30, turn: 93, frame: frame);
                v.Meta.IsAlive = true;
                v.Military.ActiveBattles.Add(new BattleCompleteState
                {
                    BattleGuid = 5064UL,
                    BattleState = state,
                    IsFinished = isFinished,
                    CurrentRound = 12,
                    AttackerEmpireIndex = 0,
                    DefenderEmpireIndex = 2,
                    ViewerTurn = new BattleViewerTurnDto
                    {
                        EmpireIndex = 0,
                        BattleState = state,
                        OwnContenderVerified = true,
                        OwnGroupRole = "Attacker",
                        ViewerRole = "Attacker",
                        PlayerControlEnabled = true,
                        ForceAIControl = false,
                        AutoDeploy = false,
                        CurrentTurn = 1,
                        CanAcknowledgeResultNow = canAck,
                        HasAcknowledgedPhase = hasAck,
                        NativeResultPresentationActive = nativePres
                    }
                });
                return v;
            }

            var before = MakeBattleView(frame: 350, state: "ResultAcknowledge", isFinished: false, canAck: true, hasAck: false, nativePres: false);
            var afterFinished = MakeBattleView(frame: 351, state: "Finished", isFinished: true, canAck: null, hasAck: null, nativePres: null);
            var cmd = new GameActionCommandDto
            {
                ActionId = "ack-137",
                ActionType = "acknowledge_battle_result",
                Parameters = new Dictionary<string, string> { ["battleGuid"] = "5064" }
            };
            var ticket = new GameActionResultDto
            {
                ActionId = "ack-137",
                ActionType = "acknowledge_battle_result",
                OrderType = "OrderBattleResultAcknowledge",
                Succeeded = true,
                OrderResponse = "Valid",
                PostOrderResponse = "Valid",
                PostOrderResponseValue = 1
            };

            OrderOutcomeKind Eval(EmpireCompleteHumanView b, EmpireCompleteHumanView a, GameActionResultDto t) =>
                SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, t, b, a).Outcome;

            Assert(Eval(before, afterFinished, ticket) == OrderOutcomeKind.Applied,
                "State 17 -> 19 (Finished, IsFinished=true) with matching OrderBattleResultAcknowledge must verify Applied.");

            // Reject contradictory IsFinished=false on Finished.
            afterFinished.Military.ActiveBattles[0].IsFinished = false;
            Assert(Eval(before, afterFinished, ticket) == OrderOutcomeKind.PendingOrUnverified,
                "Finished with IsFinished=false must remain PendingOrUnverified.");
            afterFinished.Military.ActiveBattles[0].IsFinished = true;

            // Reject HasAcknowledgedPhase=false on Finished.
            afterFinished.Military.ActiveBattles[0].ViewerTurn.HasAcknowledgedPhase = false;
            Assert(Eval(before, afterFinished, ticket) == OrderOutcomeKind.PendingOrUnverified,
                "Finished with HasAcknowledgedPhase=false must remain PendingOrUnverified.");
            afterFinished.Military.ActiveBattles[0].ViewerTurn.HasAcknowledgedPhase = null;

            // Reject CanAcknowledgeResultNow=true on Finished.
            afterFinished.Military.ActiveBattles[0].ViewerTurn.CanAcknowledgeResultNow = true;
            Assert(Eval(before, afterFinished, ticket) == OrderOutcomeKind.PendingOrUnverified,
                "Finished with CanAcknowledgeResultNow=true must remain PendingOrUnverified.");
            afterFinished.Military.ActiveBattles[0].ViewerTurn.CanAcknowledgeResultNow = null;

            // Reject contradictory PostOrderResponseValue=0.
            ticket.PostOrderResponseValue = 0;
            Assert(Eval(before, afterFinished, ticket) == OrderOutcomeKind.PendingOrUnverified,
                "PostOrderResponseValue=0 must fail closed even if PostOrderResponse=='Valid'.");
            ticket.PostOrderResponseValue = 1;

            // Reject unknown (null) CanAcknowledgeResultNow while still in ResultAcknowledge.
            var afterStillResult = MakeBattleView(frame: 351, state: "ResultAcknowledge", isFinished: false, canAck: null, hasAck: true, nativePres: false);
            Assert(Eval(before, afterStillResult, ticket) == OrderOutcomeKind.PendingOrUnverified,
                "ResultAcknowledge with null CanAcknowledgeResultNow must fail closed.");
            afterStillResult.Military.ActiveBattles[0].ViewerTurn.CanAcknowledgeResultNow = false;
            Assert(Eval(before, afterStillResult, ticket) == OrderOutcomeKind.Applied,
                "ResultAcknowledge with HasAcknowledgedPhase=true and CanAcknowledgeResultNow=false must verify Applied.");

            // Reject NativeResultPresentationActive=true on after or before.
            afterFinished.Military.ActiveBattles[0].ViewerTurn.NativeResultPresentationActive = true;
            Assert(Eval(before, afterFinished, ticket) == OrderOutcomeKind.PendingOrUnverified,
                "After NativeResultPresentationActive=true must fail closed.");
            afterFinished.Military.ActiveBattles[0].ViewerTurn.NativeResultPresentationActive = null;
            before.Military.ActiveBattles[0].ViewerTurn.NativeResultPresentationActive = true;
            Assert(Eval(before, afterFinished, ticket) == OrderOutcomeKind.PendingOrUnverified,
                "Before NativeResultPresentationActive=true must fail closed.");
            before.Military.ActiveBattles[0].ViewerTurn.NativeResultPresentationActive = false;

            // Reject null entry in after.Military.ActiveBattles for acknowledge_battle_result and end_round.
            var afterNullEntry = BuildBaseView(seat: 0, width: 40, height: 30, turn: 93, frame: 351);
            afterNullEntry.Meta.IsAlive = true;
            afterNullEntry.Military.ActiveBattles.Add(null!);
            Assert(Eval(before, afterNullEntry, ticket) == OrderOutcomeKind.PendingOrUnverified,
                "acknowledge_battle_result must fail closed when ActiveBattles contains null.");

            var beforeEnd = MakeBattleView(frame: 350, state: "ContenderRound", isFinished: false, canAck: null, hasAck: null, nativePres: null);
            beforeEnd.Military.ActiveBattles[0].EmpirePlayingIndex = 0;
            beforeEnd.Military.ActiveBattles[0].Report = new BattleReportDto { Available = true, RoundCount = 12, SimulationBattleState = "ContenderRound", Units = new List<BattleReportUnitDto>() };
            var qEnd = TacticalRules.Select(beforeEnd, 5064UL, 0UL, -1, TacticalRules.EndRound)!;
            var endCmd = new GameActionCommandDto
            {
                ActionId = "end-1",
                ActionType = "battle_tactical",
                Parameters = TacticalRules.Bind(qEnd, TacticalRules.EndRound)
            };
            var endTicket = new GameActionResultDto
            {
                ActionId = "end-1",
                ActionType = "battle_tactical",
                OrderType = "OrderBattleEndRound",
                Succeeded = true,
                OrderResponse = "Valid",
                PostOrderResponse = "Valid",
                ObservedEndRound = qEnd
            };
            var afterEmpty = BuildBaseView(seat: 0, width: 40, height: 30, turn: 93, frame: 351);
            afterEmpty.Meta.IsAlive = true;
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, endCmd, endTicket, beforeEnd, afterEmpty).Outcome == OrderOutcomeKind.Applied,
                "end_round with matching ObservedEndRound and clean empty ActiveBattles must verify Applied.");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, endCmd, endTicket, beforeEnd, afterNullEntry).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "end_round must fail closed when ActiveBattles contains null.");

            // Reject mismatched non-empty ActionId on set_battle_ai_control.
            var aiAfter = MakeBattleView(frame: 351, state: "ContenderRound", isFinished: false, canAck: null, hasAck: null, nativePres: null);
            aiAfter.Military.ActiveBattles[0].ViewerTurn.ForceAIControl = true;
            var aiCmd = new GameActionCommandDto
            {
                ActionId = "ai-1",
                ActionType = "set_battle_ai_control",
                Parameters = new Dictionary<string, string> { ["battleGuid"] = "5064", ["enabled"] = "true" }
            };
            var aiTicket = new GameActionResultDto
            {
                ActionId = "ai-wrong",
                ActionType = "set_battle_ai_control",
                OrderType = "OrderBattleSetForcedAIControl",
                Succeeded = true,
                OrderResponse = "Valid",
                PostOrderResponse = "Valid"
            };
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, aiCmd, aiTicket, beforeEnd, aiAfter).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "set_battle_ai_control must reject mismatched non-empty ActionId.");
            aiTicket.ActionId = "ai-1";
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, aiCmd, aiTicket, beforeEnd, aiAfter).Outcome == OrderOutcomeKind.Applied,
                "set_battle_ai_control with matching ActionId and toggle flip must verify Applied.");
        });

        run("MR10-Hygiene: All MR-10 Beta files stay <= 950 lines with zero unguarded fallback patterns", () =>
        {
            string root = FindRepoRoot();
            string[] files =
            {
                "src/HumankindArena.CliHost/Panels/BattleTurnPanel.cs",
                "src/HumankindArena.CliHost/Panels/ResearchTreePanel.cs",
                "src/HumankindArena.CliHost/Panels/MilitaryNativeBreakdownPanel.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/BattleOrderEvidence.cs",
                "src/HumankindArena.Orchestrator/Tests/MR10BattleReplayAndUxPolishTests.cs"
            };
            foreach (string rel in files)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing file: {rel}");
                string[] lines = File.ReadAllLines(full);
                Assert(lines.Length > 0 && lines.Length <= 950, $"{rel} has {lines.Length} lines (> 950).");
            }

            string evidence = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/BattleOrderEvidence.cs".Replace('/', Path.DirectorySeparatorChar)));
            Assert(!Regex.IsMatch(evidence, @"\?\?\s*(-1[fmdL]?|0UL|0L|0u|0[fmd]?)\b|\.GetValueOrDefault\(\)"),
                "BattleOrderEvidence.cs must not introduce ?? 0 / ?? -1 / GetValueOrDefault().");
        });
    }

    private static EmpireCompleteHumanView BuildBaseView(int seat, int width, int height, int turn, int frame) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            GameId = "mr10-game",
            LoadId = "mr10-load",
            Turn = turn,
            EmpireIndex = seat,
            SandboxFrame = frame,
            WorldWidth = width,
            WorldHeight = height,
            BridgeVersion = "0.6.20"
        },
        Map = new MapVisionState { TotalWorldTiles = width * height },
        Economy = new EconomyAndResourcesState(),
        EraAndCulture = new EraAndCultureState(),
        Religion = new ReligionCompleteState(),
        Technology = new TechnologyCompleteState(),
        Military = new MilitaryCompleteState(),
        Settlements = new List<SettlementCompleteState>(),
        Diplomacy = new DiplomacyCompleteState()
    };

    private static EmpireCompleteHumanView BuildAirView(
        int cityCount,
        List<int> airportTiles,
        List<int> siloTiles,
        List<int> extraAirportTiles)
    {
        var view = BuildBaseView(seat: 0, width: 100, height: 50, turn: 93, frame: 42);
        view.Military.AirportTileIndices.AddRange(airportTiles);
        view.Military.MissileSiloTileIndices.AddRange(siloTiles);

        var districts = new List<DistrictCompleteState>();
        var slots = new List<UnitSpawnSlotDto>();
        ulong nextGuid = 10UL;
        foreach (int t in siloTiles)
        {
            districts.Add(new DistrictCompleteState { DistrictGuid = nextGuid++, DefinitionName = "Extension_Base_MissileSilo", TileIndex = t, Status = "Normal" });
        }
        if (siloTiles.Count > 0)
        {
            slots.Add(new UnitSpawnSlotDto { UnitSpawnType = "Missile", TileIndex = siloTiles[0], HasSpawnPoint = true });
        }
        foreach (int t in extraAirportTiles)
        {
            districts.Add(new DistrictCompleteState { DistrictGuid = nextGuid++, DefinitionName = "Extension_Base_Airport", TileIndex = t, Status = "Normal" });
        }

        view.Settlements.Add(new SettlementCompleteState
        {
            SettlementGuid = 1001UL,
            Name = "Carthage",
            Status = "City",
            Districts = districts,
            UnitSpawnSlots = slots,
            AvailableConstructions = new List<AvailableConstructionDto>()
        });
        for (int i = 1; i < cityCount; i++)
        {
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 1001UL + (ulong)i,
                Name = $"City{i}",
                Status = "City",
                Districts = new List<DistrictCompleteState>(),
                UnitSpawnSlots = new List<UnitSpawnSlotDto>(),
                AvailableConstructions = new List<AvailableConstructionDto>()
            });
        }
        return view;
    }

    private static void WithTempDir(Action<string> action)
    {
        string dir = Path.Combine(Path.GetTempPath(), "hk_mr10_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try { action(dir); }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from " + AppContext.BaseDirectory);
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("MR10 assertion failed: " + message);
    }
}
