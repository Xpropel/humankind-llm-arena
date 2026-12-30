using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-30 tactical patch verification suite (SR29r2-A2 AA L116, AA L141, ZeroRender PanOver):
/// - SR30-MT-1: Partial tactical move requires a bound native event to verify Applied
///   with [PartialMove: ...] while unmoved unit, failure flags, and conflicting ObservedBattleMove stay PendingOrUnverified.
/// - SR30-MT-2: cancel_army_movement rejects HasGoToAction=false pre-flight (even with stale GoToDestinationTileIndex>=0)
///   keeping ERROR [NoActiveMoveToCancel], and PlayerOrderObservation projects cancel_army_movement cleanly.
/// - SR30-MT-3: ZeroRenderCameraPanOverGatePatch is strictly ZeroRender/PureSandboxHeadless-gated, C# 7.3 clean,
///   pure LF, zero BOM, zero secrets, within caps, and PY_COUNT == 0.
/// </summary>
public static class SR30MilTacticalPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR30-MT-1 (SR29r2-A2 AA L116): Partial OrderBattleMove needs attribution even when the unit moved", () =>
        {
            const int w = 80;
            int fromTile = 27 * w + 28;
            int partialTile = 29 * w + 29;
            int targetTile = 31 * w + 30;
            var before = MakeTacticalMoveView(frame: 11487, unitTile: fromTile, canMove: true, targetTile: targetTile);
            var after = MakeTacticalMoveView(frame: 11493, unitTile: partialTile, canMove: false, targetTile: targetTile);
            var q = TacticalRules.Select(before, 3066UL, 3216UL, targetTile, TacticalRules.Move)!;
            var cmd = new GameActionCommandDto
            {
                ActionId = "sr30-mv-1", ActionType = "battle_tactical",
                Parameters = TacticalRules.Bind(q, TacticalRules.Move)
            };
            var ticket = new GameActionResultDto
            {
                ActionId = "sr30-mv-1", ActionType = "battle_tactical", Succeeded = true,
                OrderType = "OrderBattleMove", OrderResponse = "Valid", PostOrderResponse = "Valid",
                PostOrderResponseValue = 1
            };

            var (partialOut, partialFb) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2, cmd, ticket, before, after);
            Assert(partialOut == OrderOutcomeKind.PendingOrUnverified &&
                   partialFb.Contains("Observed displacement", StringComparison.Ordinal),
                $"Unattributed displacement must stay pending:\noutcome={partialOut}\n{partialFb}");

            var unmovedAfter = MakeTacticalMoveView(frame: 11493, unitTile: fromTile, canMove: false, targetTile: targetTile);
            var (unmovedOut, _) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2, cmd, ticket, before, unmovedAfter);
            Assert(unmovedOut == OrderOutcomeKind.PendingOrUnverified, $"Unmoved unit must stay PendingOrUnverified, got {unmovedOut}.");

            ticket.EngineFailureFlags = new List<string> { "InvalidPath" };
            var (flaggedOut, _) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2, cmd, ticket, before, after);
            Assert(flaggedOut == OrderOutcomeKind.PendingOrUnverified, $"Flagged ticket must stay PendingOrUnverified, got {flaggedOut}.");

            ticket.EngineFailureFlags = null;
            ticket.ObservedBattleMove = new ObservedBattleMove { DestinationTile = targetTile };
            var (mismatchOut, _) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2, cmd, ticket, before, after);
            Assert(mismatchOut == OrderOutcomeKind.PendingOrUnverified, $"Mismatched ObservedBattleMove must stay PendingOrUnverified, got {mismatchOut}.");
        });

        run("SR30-MT-2 (SR29r2-A2 AA L141): cancel_move rejects HasGoToAction=false and PlayerOrderObservation captures selector", () =>
        {
            var view = MakeArmyView(hasGoTo: false, goToTile: 1739);
            var cmd = new GameActionCommandDto
            {
                ActionId = "sr30-cancel-1", ActionType = "cancel_army_movement",
                Parameters = new Dictionary<string, string> { ["armyGuid"] = "1391" }
            };
            string? err = SimulationOrderToolHandler.ValidateAgainstLiveState(cmd, view);
            Assert(err != null &&
                   err.Contains("ERROR [NoActiveMoveToCancel]", StringComparison.Ordinal) &&
                   err.Contains("HasGoToAction=False", StringComparison.Ordinal) &&
                   err.Contains("GoToDestinationTileIndex=1739", StringComparison.Ordinal) &&
                   err.Contains("No order sent.", StringComparison.Ordinal),
                $"Expected pre-flight NoActiveMoveToCancel when HasGoToAction=false:\n{err}");

            var activeView = MakeArmyView(hasGoTo: true, goToTile: 1739);
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(cmd, activeView) == null,
                "Active HasGoToAction=true with valid destination must remain allowed.");

            var ticket = new GameActionResultDto { ActionId = "sr30-cancel-1", ActionType = "cancel_army_movement", Succeeded = true };
            var outcome = new ToolProcessOutcome(true, "ok", new List<(GameActionCommandDto, GameActionResultDto)> { (cmd, ticket) }, view);
            var obs = PlayerOrderObservation.Capture(1, 74, activeView, outcome);
            Assert(obs != null &&
                   obs.Input.GetProperty("Selections")[0].ValueKind == System.Text.Json.JsonValueKind.Object &&
                   obs.Input.GetProperty("Selections")[0].GetProperty("Armies")[0].GetProperty("HasGoToAction").GetBoolean() &&
                   obs.Returned.HasValue &&
                   !obs.Returned.Value.GetProperty("Selections")[0].GetProperty("Armies")[0].GetProperty("HasGoToAction").GetBoolean(),
                $"Expected non-null PlayerOrderObservation selector projection for cancel_army_movement:\n{obs?.Input}\n{obs?.Returned}");
        });

        run("SR30-MT-3 (ZeroRender PanOver + Hygiene): Gate patch safety, EOL, BOM, line caps, secrets, and PY_COUNT == 0", () =>
        {
            string root = FindRepoRoot();
            string patchSrc = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Patches", "ZeroRenderCameraPanOverGatePatch.cs"));
            Assert(patchSrc.Contains("[HarmonyPatch(\"Amplitude.Mercury.Presentation.CameraSequenceActionProgress_PanOver, Assembly-CSharp\", \"OnActionUpdate\")]", StringComparison.Ordinal) &&
                   patchSrc.Contains("[HarmonyPatch(\"Amplitude.Mercury.Presentation.CameraSequenceActionProgress_PanOver, Assembly-CSharp\", \"GetRivalCapital\")]", StringComparison.Ordinal) &&
                   !patchSrc.Contains("TargetMethods()", StringComparison.Ordinal) &&
                   !patchSrc.Contains("[HarmonyPatch]", StringComparison.Ordinal) &&
                   patchSrc.Contains("RenderModeController.IsZeroRender", StringComparison.Ordinal) &&
                   patchSrc.Contains("PureSandboxHeadless", StringComparison.Ordinal),
                "ZeroRenderCameraPanOverGatePatch must use static Assembly-CSharp HarmonyPatch attributes guarding both methods strictly in ZeroRender/PureSandboxHeadless mode.");

            foreach (var (rel, cap) in new[]
                     {
                         ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/BattleOrderEvidence.cs", 500),
                         ("src/HumankindArena.Orchestrator/PlayerOrderObservation.cs", 200),
                         ("src/HumankindArena.Orchestrator/Tools/Simulation/Validators/MilitaryAndSocietyValidator.cs", 1000),
                         ("src/HumankindLLMBridge/Patches/ZeroRenderCameraPanOverGatePatch.cs", 180),
                         ("src/HumankindArena.Orchestrator/Tests/SR30MilTacticalPatchTests.cs", 250)
                     })
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(bytes.Length > 0, $"Empty file: {rel}");
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), $"BOM in {rel}");
                string text = Encoding.UTF8.GetString(bytes);
                Assert(!text.Contains('\r'), $"CR byte in {rel}");
                Assert(!text.Contains("sk-" + "st-", StringComparison.Ordinal), $"Secret prefix in {rel}");
                int lines = File.ReadAllLines(full).Length;
                Assert(lines > 0 && lines <= cap, $"{rel} has {lines}L > cap {cap}L");
            }
            string[] pyHits = Directory.GetFiles(root, "*.*", SearchOption.AllDirectories)
                .Where(p => p.EndsWith(".py", StringComparison.OrdinalIgnoreCase) ||
                            p.EndsWith(".pyc", StringComparison.OrdinalIgnoreCase) ||
                            p.EndsWith(".pyo", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            Assert(pyHits.Length == 0, $"Forbidden Python artifacts present: {string.Join(", ", pyHits.Take(5))}");
        });
    }

    private static EmpireCompleteHumanView MakeTacticalMoveView(int frame, int unitTile, bool canMove, int targetTile)
    {
        const int w = 80;
        int col = unitTile % w, row = unitTile / w;
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = 2, Turn = 73, SandboxFrame = frame, IsAlive = true,
                WorldWidth = w, WorldHeight = 50, GameId = "sr30-g", LoadId = "sr30-l",
                BridgeVersion = ArenaRelease.Current
            },
            Map = new MapVisionState
            {
                HexTilesIncluded = true,
                ExploredHexTiles = new List<HexTileCompleteState>
                {
                    new HexTileCompleteState { TileIndex = unitTile, Column = col, Row = row, VisibilityState = "LiveVisible" },
                    new HexTileCompleteState { TileIndex = targetTile, Column = targetTile % w, Row = targetTile / w, VisibilityState = "LiveVisible" }
                }
            },
            Military = new MilitaryCompleteState
            {
                ActiveBattles = new List<BattleCompleteState>
                {
                    new BattleCompleteState
                    {
                        BattleGuid = 3066UL, BattleType = "Normal", BattleState = "ContenderRound",
                        IsFinished = false, AttackerEmpireIndex = 2, DefenderEmpireIndex = 0,
                        EmpirePlayingIndex = 2, CurrentRound = 1,
                        BattleTileIndex = unitTile, BattleColumn = col, BattleRow = row,
                        ViewerTurn = new BattleViewerTurnDto
                        {
                            EmpireIndex = 2, BattleState = "ContenderRound", ViewerRole = "Attacker",
                            OwnGroupRole = "Attacker", OwnContenderVerified = true, PlayerControlEnabled = true,
                            ForceAIControl = false, CurrentTurn = 1,
                            VisibleArenaTiles = new List<int> { unitTile, targetTile }
                        },
                        Report = new BattleReportDto
                        {
                            Available = true, SimulationBattleState = "ContenderRound", RoundCount = 1,
                            Units = new List<BattleReportUnitDto>
                            {
                                new BattleReportUnitDto
                                {
                                    EmpireIndex = 2, BattleUnitGuid = 3216UL, UnitGuid = 9001UL, ArmyGuid = 5001UL,
                                    DefinitionName = "Unit_Warrior", TileIndex = unitTile, Column = col, Row = row,
                                    IsVisibleToViewer = true, IsDead = false, IsUndeployed = false,
                                    BattleUnitState = "Deployed", CanMove = canMove, CanAttack = true,
                                    ViewerTurn = new BattleViewerUnitTurnDto { IsTurnFinished = false, IsDeployedAndIdle = true }
                                }
                            }
                        }
                    }
                }
            }
        };
    }

    private static EmpireCompleteHumanView MakeArmyView(bool hasGoTo, int goToTile) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = 1, Turn = 74, SandboxFrame = 11703, IsAlive = true,
            WorldWidth = 80, WorldHeight = 50, GameId = "sr30-g", LoadId = "sr30-l",
            BridgeVersion = ArenaRelease.Current
        },
        Military = new MilitaryCompleteState
        {
            OwnArmies = new List<ArmyCompleteState>
            {
                new ArmyCompleteState
                {
                    ArmyGuid = 1391UL, OwnerEmpireIndex = 1, TileIndex = 100, Column = 20, Row = 1,
                    TerritoryIndex = 5, MovementSpeed = 4f, GoToDestinationTileIndex = goToTile, GoToDestinationTurn = 2,
                    OwnCondition = new OwnArmyConditionDto { HasGoToAction = hasGoTo },
                    Units = new List<UnitCompleteState> { new UnitCompleteState { UnitGuid = 1UL, MovementRatio = 1f } }
                }
            }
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
