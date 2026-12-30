using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-23r2 tactical/combat verification suite (E24, E26, E27, E28, E08, hygiene).
/// </summary>
public static class SR23r2MilTacticalTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR23r2-MT-1 (E24): 3-level frame-stamped reinforcement join status, anti-backfill, and FormatJoinBattle reconciliation", () =>
        {
            var blockedRow = new BattleReinforcementDto
            {
                ArmyGuid = 3636UL, EmpireIndex = 3, TileIndex = 2422, Role = "Attacker",
                OwnCandidate = true, IsVisibleToViewer = true, IsThirdParty = true,
                CanJoin = true, CanJoinHere = true, OrderCheckFrame = 2152, PositionJoinAllowed = false,
                PositionJoinFailure = new EngineFlags { EnumType = "BattleReinforcementFailureFlags", MaskHex = "0x80", Names = new[] { "CannotIncludeRetreatingArmy" } },
                PositionJoinCheckFrame = 2152
            };
            string three = ReinforcementReadout.ThreeLevelStatus(blockedRow);
            Assert(three.Contains("OrderCheck(ValidateOrderJoinBattle)=True@F2152", StringComparison.Ordinal) &&
                   three.Contains("PositionCheck(RequestJoinBattleAvailability)=Blocked:CannotIncludeRetreatingArmy@F2152", StringComparison.Ordinal) &&
                   three.Contains("Joined=NotConfirmed", StringComparison.Ordinal) &&
                   three.Contains("do NOT repeat reinforce until state changes", StringComparison.Ordinal),
                $"Unexpected ThreeLevelStatus:\n{three}");

            var earlyRow = new BattleReinforcementDto
            {
                ArmyGuid = 3636UL, EmpireIndex = 3, TileIndex = 2422, Role = "Attacker",
                OwnCandidate = true, IsVisibleToViewer = true, CanJoin = true, CanJoinHere = true, OrderCheckFrame = 2152
            };
            string early = ReinforcementReadout.ThreeLevelStatus(earlyRow);
            Assert(early.Contains("PositionCheck(RequestJoinBattleAvailability)=Unknown@F?", StringComparison.Ordinal) &&
                   !early.Contains("CannotIncludeRetreatingArmy", StringComparison.Ordinal),
                $"Earlier snapshot without PositionJoin fields must stay Unknown:\n{early}");

            var concealedRow = new BattleReinforcementDto
            {
                ArmyGuid = 3636UL, EmpireIndex = 3, TileIndex = 2422, OwnCandidate = true, IsVisibleToViewer = true, CanJoinHere = true,
                PositionJoinAllowed = false,
                PositionJoinFailure = new EngineFlags { EnumType = "BattleReinforcementFailureFlags", MaskHex = "0x10", Names = new[] { "OccupiedPosition" } }
            };
            string concealed = ReinforcementReadout.ThreeLevelStatus(concealedRow);
            Assert(concealed.Contains("Blocked:Unknown", StringComparison.Ordinal) && !concealed.Contains("OccupiedPosition", StringComparison.Ordinal),
                $"Non-public OccupiedPosition flag must never leak:\n{concealed}");

            var before = MakeJoinView(2152, earlyRow);
            var afterRow = new BattleReinforcementDto
            {
                ArmyGuid = 3636UL, EmpireIndex = 3, TileIndex = 2422, Role = "Attacker",
                OwnCandidate = true, IsVisibleToViewer = true, IsThirdParty = true,
                CanJoin = true, CanJoinHere = true, OrderCheckFrame = 2155, PositionJoinAllowed = false,
                PositionJoinFailure = blockedRow.PositionJoinFailure, PositionJoinCheckFrame = 2155
            };
            var after = MakeJoinView(2155, afterRow);
            var cmd = new GameActionCommandDto
            {
                ActionId = "join-3636", ActionType = "join_battle",
                Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["armyGuid"] = "3636", ["battleGuid"] = "8532" }
            };
            var res = new GameActionResultDto
            {
                ActionId = "join-3636", ActionType = "join_battle", OrderType = "OrderJoinBattle",
                Succeeded = true, OrderResponse = "Valid", PostOrderResponse = "Valid"
            };
            var (outcome, feedback) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(3, cmd, res, before, after);
            Assert(outcome == OrderOutcomeKind.PendingOrUnverified &&
                   feedback.Contains("Three checks are distinct:", StringComparison.Ordinal) &&
                   feedback.Contains("PositionCheck=Blocked:CannotIncludeRetreatingArmy@F2155", StringComparison.Ordinal) &&
                   feedback.Contains("Joined=PendingOrUnverified", StringComparison.Ordinal),
                $"Unexpected EngagementEvidence join feedback ({outcome}):\n{feedback}");

            var resp = new NativeCombatQueryResponse
            {
                Selection = new NativeCombatQueryRequest { Viewer = 3, GameId = "sr23r2-j", LoadId = "sr23r2-jl", Turn = 151, Kind = CombatPreviewChecks.JoinBattleKind, BattleGuid = 8532UL, ArmyGuid = 3636UL, TileIndex = 2422 },
                SandboxFrame = 2259, Succeeded = true,
                JoinBattle = new JoinBattlePreviewDto { BattleGuid = 8532UL, ArmyGuid = 3636UL, TargetTileIndex = 2422, CanJoin = false, FailureFlags = "CannotIncludeRetreatingArmy" }
            };
            string joinPanel = NativeCombatPreviewPanels.Format(before, resp);
            Assert(joinPanel.Contains("Reconciliation: Snapshot OrderCheck(ValidateOrderJoinBattle)=`True`@F2152", StringComparison.Ordinal) &&
                   joinPanel.Contains("Preview PositionCheck(RequestJoinBattleAvailability)=`False` (`CannotIncludeRetreatingArmy`)@F2259", StringComparison.Ordinal) &&
                   joinPanel.Contains("does not backfill earlier frames", StringComparison.Ordinal),
                $"Unexpected FormatJoinBattle reconciliation:\n{joinPanel}");

            string extractor = File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "HumankindLLMBridge", "Extractors", "OwnReinforcementFacts.cs"));
            Assert(extractor.Contains("FailureFlagOccupiedPosition", StringComparison.Ordinal) &&
                   extractor.Contains("ReadCurrentPositionJoinCheck(", StringComparison.Ordinal) &&
                   extractor.Contains("OrderCheckFrame =", StringComparison.Ordinal) &&
                   extractor.Contains("PositionJoinCheckFrame =", StringComparison.Ordinal),
                "OwnReinforcementFacts.cs must populate OrderCheckFrame/PositionJoin* and fail closed on OccupiedPosition.");
        });

        run("SR23r2-MT-2 (E26): [BattleCreationEligibility] split readout, DirectOrderCheck, V065RenderFacts, and BattlePreviewOrders cap", () =>
        {
            var denied = new BattlePreviewDto
            {
                ViewerEmpireIndex = 2, AttackerEmpireIndex = 2, AttackerArmyGuid = 5874UL, DefenderGuid = 7250UL,
                Turn = 148, GameId = "sr23r2-p", LoadId = "sr23r2-pl", ResultFrame = 776,
                Succeeded = true, IsValid = false, EngineValid = false, IsFinished = false,
                DirectPreviewStatus = "EngineInvalid", DirectEngineValid = false,
                ApproachPreviewStatus = "Fail", PathResultStatus = "Fail"
            };
            var (_, failText) = InspectionAndMetaToolHandler.FormatBattlePreviewFailure(denied);
            Assert(failText.Contains("[BattleCreationEligibility] Visible=true@F776 | Previewable=false | DirectOrderValid=unverified@F776 | GoToOrderValid=unverified | PublicReason=none (boolean-only refusal; engine supplied no reason)", StringComparison.Ordinal),
                $"Unexpected FormatBattlePreviewFailure split:\n{failText}");
            string blocks = InspectionAndMetaToolHandler.FormatSplitPreviewBlocks(null, denied);
            string once = InspectionAndMetaToolHandler.FormatBattlePreviewFailure(denied, includeEligibility:blocks.Length==0).Text + blocks;
            Assert(once.Split("[BattleCreationEligibility]", StringSplitOptions.None).Length==2,
                "A refused preview must contain exactly one eligibility panel.");
            var explicitRejection = new BattlePreviewDto { ResultFrame=777, DirectOrderAllowed=false,
                Succeeded=true, IsValid=false, EngineValid=false, IsFinished=false };
            string proven = InspectionAndMetaToolHandler.FormatBattleCreationEligibilitySplit(explicitRejection);
            Assert(proven.Contains("DirectOrderValid=false@F777",StringComparison.Ordinal),
                "A native order rejection must still be reported as false.");

            var fogged = new BattlePreviewDto
            {
                Succeeded = false, IsValid = false, UnavailableReason = "UnderFog",
                DirectPreviewStatus = "NotVisible", ApproachPreviewStatus = "NotVisible"
            };
            string fogSplit = InspectionAndMetaToolHandler.FormatSplitPreviewBlocks(
                new BattlePreviewRequestDto { ArmyGuid = 5874UL, Approach = new RouteOptions() }, fogged);
            Assert(fogSplit.Contains("[BattleCreationEligibility] Visible=false@F? | Previewable=unknown | DirectOrderValid=unknown@F? | GoToOrderValid=unknown | PublicReason=UnderFog", StringComparison.Ordinal),
                $"Unexpected fog split:\n{fogSplit}");

            var directTicket = new GameActionResultDto
            {
                Succeeded = false, IsTimeout = false, OrderType = "OrderCreateBattle", PostOrderResponse = "Invalid",
                ValidationStatus = "Rechecked", ValidationFrame = 776,
                ValidationReadings = new List<OrderValidationReading>
                {
                    new OrderValidationReading { Source = "DepartmentOfBattles.ValidateBattleCreation", Accepted = false }
                }
            };
            string directMsg = SimulationOrderToolHandler.DirectCheckDetail(directTicket);
            Assert(directMsg.Contains("ValidateBattleCreation=False", StringComparison.Ordinal) &&
                   directMsg.Contains("PublicReason=unknown (boolean-only validator; no hidden blocker inspected)", StringComparison.Ordinal) &&
                   directMsg.Contains("Visibility/war/adjacency alone do not prove DirectOrderValid=true or GoToOrderValid=true", StringComparison.Ordinal),
                $"Unexpected DirectCheckDetail:\n{directMsg}");

            var preflightView = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState { EmpireIndex = 2, Turn = 148, SandboxFrame = 776, IsAlive = true, WorldWidth = 80, WorldHeight = 50, GameId = "sr23r2-p", LoadId = "sr23r2-pl", BridgeVersion = ArenaRelease.Current },
                Military = new MilitaryCompleteState
                {
                    VisibleForeignArmies = new List<ArmyCompleteState> { new ArmyCompleteState { ArmyGuid = 7250UL, OwnerEmpireIndex = 0, TileIndex = 2451, Column = 51, Row = 30, IsAtWarWithViewer = true, IsAdjacentToViewerArmy = true, CanBeAttackPreviewTarget = null } }
                }
            };
            string preflight = EnginePanelInspector.InspectPanel(preflightView, "military", null);
            Assert(preflight.Contains("Atk=UNKNOWN(", StringComparison.Ordinal) && preflight.Contains("DirectOrder=unknown", StringComparison.Ordinal),
                $"Unexpected military preflight tag:\n{preflight}");
        });

        run("SR23r2-MT-3 (E27): :around separation, non-circular no_usable_cursor on 26:8 and 26,8, and anti-leak parity", () =>
        {
            var view = MakeTacticalView(1114);
            var around = LiveBattleCellPanel.ReadAsync(
                view, 1, 148, "battle:7964:unit:7968:around", null,
                (q, _) => Task.FromResult<BattleCellResult?>(null), CancellationToken.None,
                (q, _) => Task.FromResult<BattleTargetHighlights?>(new BattleTargetHighlights
                {
                    Cursor = new BattleCellResult { Succeeded = true, Selection = q, SandboxFrame = 1114, Action = "", Path = new List<int>(), Reachable = new List<int> { 11 * 32 + 25 } },
                    CursorFailureFlags = "CannotTargetYourself", OriginTileIndex = q.From, Tiles = new List<int>()
                })).GetAwaiter().GetResult();
            Assert(around.Succeeded && around.Feedback.Contains("frame=F1114", StringComparison.Ordinal) &&
                   around.Feedback.Contains("Visible highlighted targets: none", StringComparison.Ordinal) &&
                   around.Feedback.Contains("HighlightTargets only", StringComparison.Ordinal) &&
                   around.Feedback.Contains("Visible reachable cells", StringComparison.Ordinal) &&
                   around.Feedback.Contains("MoveCandidates only", StringComparison.Ordinal) &&
                   around.Feedback.Contains("SingleCellCursor: not queried by :around", StringComparison.Ordinal),
                $"Unexpected :around output:\n{around.Feedback}");

            var colon = LiveBattleCellPanel.ReadAsync(view, 1, 148, "battle:7964:unit:7968:26:8", null, (q, _) => Task.FromResult<BattleCellResult?>(null), CancellationToken.None).GetAwaiter().GetResult();
            var comma = LiveBattleCellPanel.ReadAsync(view, 1, 148, "battle:7964:unit:7968:26,8", null, (q, _) => Task.FromResult<BattleCellResult?>(null), CancellationToken.None).GetAwaiter().GetResult();
            Assert(!colon.Succeeded && !comma.Succeeded && colon.Feedback == comma.Feedback &&
                   colon.Feedback.Contains("cell=(26,8)", StringComparison.Ordinal) &&
                   colon.Feedback.Contains("frame=F1114", StringComparison.Ordinal) &&
                   colon.Feedback.Contains("(reason=no_usable_cursor)", StringComparison.Ordinal) &&
                   colon.Feedback.Contains("do not repeat battle:7964:unit:7968:around if already checked on this frame", StringComparison.Ordinal) &&
                   colon.Feedback.Contains("battle:7964:unit:7968:targets", StringComparison.Ordinal),
                $"Expected identical non-circular no_usable_cursor on 26:8 and 26,8:\n{colon.Feedback}\n---\n{comma.Feedback}");
        });

        run("SR23r2-MT-4 (E28): Siege control breakdown separates optional siege_command, required decision, and tactical unit input", () =>
        {
            var view = MakeSiegeView(false);
            var siege = view.Military.ActiveSieges[0];
            var battle = view.Military.ActiveBattles[0];
            string panel = EnginePanelInspector.InspectPanel(view, "military", "battle:8216");
            Assert(panel.Contains("- Optional siege action: `siege_command(battleId=\"8216\", action=<sortie>)`", StringComparison.Ordinal) &&
                   panel.Contains("- Required decision: none (first siege action window is closed; waiting requires no order).", StringComparison.Ordinal) &&
                   panel.Contains("- Tactical unit input: inactive (phase=Siege;", StringComparison.Ordinal) &&
                   panel.Contains("(see Siege control breakdown above)", StringComparison.Ordinal),
                $"Unexpected Siege 8216 panel:\n{panel}");

            siege.WaitingForBesiegerFirstAction = true;
            Assert(EnginePanelInspector.FormatSiegeControlBreakdown(siege, battle, view)
                .Contains("- Required decision: none (waiting for besieger's first action).", StringComparison.Ordinal),
                "Open-window defender breakdown mismatch.");

            var thirdParty = MakeSiegeView(false);
            thirdParty.Meta.EmpireIndex = 2;
            Assert(EnginePanelInspector.FormatSiegeControlBreakdown(siege, battle, thirdParty) == string.Empty,
                "FormatSiegeControlBreakdown must return empty for third-party non-participant.");
        });

        run("SR23r2-MT-5 (E08): IsEliminationCountdownActive drives OccupationReading and Charter stays 15,572 chars", () =>
        {
            var unfounded = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = 0, Turn = 2, SandboxFrame = 40, IsAlive = true,
                    EliminationCountdown = -1, IsEliminationCountdownActive = false,
                    EliminationCountdownDuration = 5, IsEliminationCountdownAllowed = true,
                    HasAlreadyFoundACity = false, GameId = "e08-u", LoadId = "e08-ul", BridgeVersion = ArenaRelease.Current
                },
                Economy = new EconomyAndResourcesState
                {
                    CityCounts = new EmpireCityCountsDto { ViewerEmpireIndex = 0, Turn = 2, SandboxFrame = 40, SettlementCount = 0, CityCount = 0, ArmyCount = 1 }
                }
            };
            Assert(OccupationReading.Alert(unfounded) == string.Empty, "Unfounded 0-settlement seat must not show active alert.");
            string unfoundedPanel = EnginePanelInspector.InspectPanel(unfounded, "empire", null);
            Assert(unfoundedPanel.Contains("EliminationCountdown = inactive", StringComparison.Ordinal) &&
                   unfoundedPanel.Contains("HasAlreadyFoundACity=False", StringComparison.Ordinal),
                $"Unexpected unfounded empire panel:\n{unfoundedPanel}");

            var active = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = 3, Turn = 358, SandboxFrame = 486, IsAlive = true,
                    EliminationCountdown = 2, IsEliminationCountdownActive = true,
                    EliminationCountdownDuration = 5, IsEliminationCountdownAllowed = true,
                    HasAlreadyFoundACity = true, IsAtAllOutWar = true, GameId = "e08-a", LoadId = "e08-al", BridgeVersion = ArenaRelease.Current
                }
            };
            string alert = OccupationReading.Alert(active);
            Assert(alert.Contains("Active per engine IsEliminationCountdownActive=True", StringComparison.Ordinal) &&
                   alert.Contains("zero settlements alone does not always start it", StringComparison.Ordinal) &&
                   !alert.Contains("decrements EliminationCountdown", StringComparison.Ordinal),
                $"Unexpected active countdown alert:\n{alert}");

            string charter = File.ReadAllText(Path.Combine(FindRepoRoot(), "manuals", "00_core_rules_charter.md"));
            Assert(charter.Length == 15_572 &&
                   charter.Contains("Check `IsEliminationCountdownActive` (not 0 settlements alone); armies don't pause it; `0` eliminates.", StringComparison.Ordinal),
                $"Expected charter 15,572 chars (got {charter.Length}).");
        });

        run("SR23r2-MT-6: EOL, zero BOM, line caps, C# 7.3 purity, BattlePreviewOrders.cs cap, and PY_COUNT == 0", () =>
        {
            string root = FindRepoRoot();
            (string Rel, int Cap, bool Cs73)[] files =
            {
                ("src/HumankindArena.Contracts/BattleReportModels.cs", 1000, true),
                ("src/HumankindLLMBridge/Extractors/OwnReinforcementFacts.cs", 1000, true),
                ("src/HumankindLLMBridge/Orders/BattlePreviewOrders.cs", 880, true),
                ("src/HumankindArena.CliHost/Panels/ReinforcementReadout.cs", 1000, false),
                ("src/HumankindArena.CliHost/Panels/BattleTurnPanel.cs", 980, false),
                ("src/HumankindArena.CliHost/Panels/NativeCombatPreviewPanels.cs", 980, false),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/EngagementEvidence.cs", 980, false),
                ("src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.BattlePreview.cs", 980, false),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diagnostics/DirectOrderCheck.cs", 200, false),
                ("src/HumankindArena.CliHost/Panels/V065RenderFacts.cs", 980, false),
                ("src/HumankindArena.Orchestrator/Tools/LiveBattleCellPanel.cs", 980, false),
                ("src/HumankindArena.Orchestrator/Tools/LiveBattleChoices.cs", 980, false),
                ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.MinorHelpers.cs", 980, false),
                ("src/HumankindArena.CliHost/Panels/Batch2PanelRendering.Siege.cs", 980, false),
                ("src/HumankindArena.CliHost/Panels/OccupationReading.cs", 1000, false),
                ("manuals/00_core_rules_charter.md", 100, false),
                ("src/HumankindArena.Orchestrator/Tests/SR23MilTacticalPatchTests.cs", 300, false),
                ("src/HumankindArena.Orchestrator/Tests/SR23r2MilTacticalTests.cs", 400, false)
            };
            foreach (var (rel, cap, cs73) in files)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), $"UTF-8 BOM in {rel}");
                string text = Encoding.UTF8.GetString(bytes);
                Assert(!text.Contains('\r'), $"CR detected in {rel}");
                int lines = text.Split('\n').Length - (text.EndsWith('\n') ? 1 : 0);
                Assert(lines <= cap, $"{rel} has {lines}L > cap {cap}L");
                if (cs73)
                {
                    string code = Regex.Replace(text, @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""", "", RegexOptions.Singleline);
                    Assert(!code.Contains("is not ", StringComparison.Ordinal) && !Regex.IsMatch(code, @"\bnew\s*\(\s*\)"),
                        $"C# 7.3 violation in {rel}");
                }
            }
            int pyCount = Directory.EnumerateFiles(root, "*.py", SearchOption.AllDirectories)
                .Count(p => !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) &&
                            !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase));
            Assert(pyCount == 0, $"Expected PY_COUNT == 0, found {pyCount}.");
        });
    }

    private static EmpireCompleteHumanView MakeJoinView(int frame, BattleReinforcementDto row) => new EmpireCompleteHumanView
    {
        Meta = new TurnMetaAndVictoryState { EmpireIndex = 3, Turn = 151, SandboxFrame = frame, IsAlive = true, WorldWidth = 80, WorldHeight = 50, GameId = "sr23r2-j", LoadId = "sr23r2-jl", BridgeVersion = ArenaRelease.Current },
        Map = new MapVisionState { HexTilesIncluded = true, ExploredHexTiles = new List<HexTileCompleteState> { new HexTileCompleteState { TileIndex = 2422, Column = 22, Row = 30, VisibilityState = "LiveVisible" } } },
        Military = new MilitaryCompleteState
        {
            OwnArmies = new List<ArmyCompleteState> { new ArmyCompleteState { ArmyGuid = 3636UL, OwnerEmpireIndex = 3, TileIndex = 2422, Column = 22, Row = 30, IsLocked = true } },
            ActiveBattles = new List<BattleCompleteState>
            {
                new BattleCompleteState
                {
                    BattleGuid = 8532UL, BattleState = "ContenderRound", CurrentRound = 1, AttackerEmpireIndex = 1, DefenderEmpireIndex = 0,
                    ViewerTurn = new BattleViewerTurnDto { EmpireIndex = 3, BattleState = "ContenderRound", ViewerRole = "Reinforcement", OwnGroupRole = "Attacker", OwnContenderVerified = true },
                    Reinforcements = new List<BattleReinforcementDto> { row }
                }
            }
        }
    };

    private static EmpireCompleteHumanView MakeTacticalView(int frame)
    {
        const int w = 32;
        int[] tiles = { 10 * w + 25, 8 * w + 26, 8 * w + 25, 11 * w + 25 };
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState { EmpireIndex = 1, Turn = 148, SandboxFrame = frame, IsAlive = true, WorldWidth = w, WorldHeight = 20, NumberOfMajorEmpires = 4, GameId = "sr23r2-t", LoadId = "sr23r2-tl", BridgeVersion = ArenaRelease.Current },
            Map = new MapVisionState { HexTilesIncluded = true, ExploredHexTiles = tiles.Select(t => new HexTileCompleteState { TileIndex = t, Column = t % w, Row = t / w, VisibilityState = "LiveVisible" }).ToList() },
            Military = new MilitaryCompleteState
            {
                ActiveBattles = new List<BattleCompleteState>
                {
                    new BattleCompleteState
                    {
                        BattleGuid = 7964UL, BattleState = "ContenderRound", CurrentRound = 1, MaximumRoundCount = 12,
                        AttackerEmpireIndex = 1, DefenderEmpireIndex = 0, EmpirePlayingIndex = 1,
                        ViewerTurn = new BattleViewerTurnDto { EmpireIndex = 1, PlayerControlEnabled = true, BattleState = "ContenderRound", ViewerRole = "Attacker", ForceAIControl = false, CurrentTurn = 0, OwnContenderVerified = true, VisibleArenaTiles = tiles.ToList() },
                        BattleUnits = new List<BattleUnitDto> { new BattleUnitDto { EmpireIndex = 1, TileIndex = tiles[0], Column = 25, Row = 10, IsVisibleToViewer = true } },
                        Report = new BattleReportDto
                        {
                            Available = true, RoundCount = 1, SimulationBattleState = "ContenderRound", AttackerEmpireIndex = 1, DefenderEmpireIndex = 0,
                            Units = new List<BattleReportUnitDto>
                            {
                                new BattleReportUnitDto { EmpireIndex = 1, UnitGuid = 700UL, BattleUnitGuid = 7968UL, TileIndex = tiles[0], Column = 25, Row = 10, BattleUnitState = "Deployed", IsVisibleToViewer = true, CanMove = true, CanAttack = true, DefinitionName = "atk", ViewerTurn = new BattleViewerUnitTurnDto { IsDeployedAndIdle = true, IsTurnFinished = false } }
                            }
                        }
                    }
                }
            }
        };
    }

    private static EmpireCompleteHumanView MakeSiegeView(bool waitingForFirstAction) => new EmpireCompleteHumanView
    {
        Meta = new TurnMetaAndVictoryState { EmpireIndex = 0, Turn = 150, SandboxFrame = 1776, IsAlive = true, WorldWidth = 80, WorldHeight = 50, GameId = "sr23r2-s", LoadId = "sr23r2-sl", BridgeVersion = ArenaRelease.Current },
        Military = new MilitaryCompleteState
        {
            ActiveSieges = new List<SiegeSummaryDto> { new SiegeSummaryDto { SiegeGuid = 8217UL, BattleGuid = 8216UL, SettlementGuid = 1820UL, SettlementName = "Capital", BesiegerEmpireIndex = 2, DefenderEmpireIndex = 0, ViewerRole = "Defender", SiegeState = "WaitTurn", WaitingForBesiegerFirstAction = waitingForFirstAction, CanLaunchSortie = true, CanLaunchAssault = false, SiegeDataStale = false } },
            ActiveBattles = new List<BattleCompleteState> { new BattleCompleteState { BattleGuid = 8216UL, BattleState = "Siege", AttackerEmpireIndex = 2, DefenderEmpireIndex = 0, ViewerTurn = new BattleViewerTurnDto { EmpireIndex = 0, BattleState = "Siege", ViewerRole = "Defender", OwnGroupRole = "Defender", OwnContenderVerified = true, PlayerControlEnabled = true, RequireManualBattles = true } } }
        }
    };

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) && Directory.Exists(Path.Combine(dir.FullName, "docs")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate repository root.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
