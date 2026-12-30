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
/// SR-31 tactical suite (FinalIndependentReview F04 — BattleDelta 28/28 invariants):
/// - SR31-MT-1: OrderBattleMove exact-target & partial-move enforce failure flags, PostOrderResponseValue==1,
///   ObservedBattleMove binding (ActionId, OrderType, OwnUnitGuid==UnitGuid, Selection.From==prior, frames),
///   MovementRatio spend, arena visibility, and native attribution for partial movement.
/// - SR31-MT-2: OrderCancelArmyMovement covers all 6 BattleDelta L141 variants.
/// - SR31-MT-3: Hygiene (LF, zero BOM, zero secrets, line caps, PY_COUNT == 0).
/// </summary>
public static class SR31MilTacticalPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR31-MT-1 (F04 BattleDelta L116): Move enforces flags, ObservedBattleMove binding, movement spend, and native attribution", () =>
        {
            const int w = 76, priorTile = 2080, midTile = 2233, goalTile = 2386, altNear = 2004, altFar = 1547;
            var before = MakeMoveView(w, 11487, priorTile, 1f, true);
            var q = TacticalRules.Select(before, 3066UL, 3216UL, goalTile, TacticalRules.Move)!;
            var cmd = new GameActionCommandDto { ActionId = "sr31-mv-1", ActionType = "battle_tactical", Parameters = TacticalRules.Bind(q, TacticalRules.Move) };

            GameActionResultDto OkTicket() => new()
            {
                ActionId = "sr31-mv-1", ActionType = "battle_tactical", Succeeded = true,
                OrderType = "OrderBattleMove", OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1
            };
            OrderOutcomeKind RunMove(int actual, GameActionResultDto ticket, float? afterRatio = 0f, bool afterCanMove = false, bool dropVis = false)
            {
                var after = MakeMoveView(w, 11493, actual, afterRatio, afterCanMove);
                if (dropVis) after.Military.ActiveBattles[0].ViewerTurn.VisibleArenaTiles.Remove(actual);
                return SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2, cmd, ticket, before, after).Outcome;
            }
            ObservedBattleMove BoundObs(int dest, ulong unitGuid = 9001UL, int obsFrame = 11490) => new()
            {
                ActionId = "sr31-mv-1", OrderType = "OrderBattleMove", Selection = q,
                SelectionFrame = 11487, ObservedAtFrame = obsFrame, OwnUnitGuid = unitGuid, DestinationTile = dest
            };

            // L116 displacement without an event and the exact target require different evidence.
            Assert(RunMove(midTile, OkTicket()) == OrderOutcomeKind.PendingOrUnverified, "SR36-23: displacement alone cannot identify the order that caused it.");
            Assert(RunMove(goalTile, OkTicket()) == OrderOutcomeKind.Applied, "Valid on_target move (2080->2386) must apply.");

            // Reject unrelated displacements even if geometry suggests progress.
            Assert(RunMove(altNear, OkTicket()) == OrderOutcomeKind.PendingOrUnverified, "alternate_cell (2004) must fail.");
            Assert(RunMove(altFar, OkTicket()) == OrderOutcomeKind.PendingOrUnverified, "alternate_cell_far (1547) must fail.");
            var bound = OkTicket(); bound.ObservedBattleMove = BoundObs(midTile);
            Assert(RunMove(midTile, bound, afterRatio: 1f, afterCanMove: false) == OrderOutcomeKind.PendingOrUnverified, "unchanged_movement must fail.");
            Assert(RunMove(midTile, bound, dropVis: true) == OrderOutcomeKind.PendingOrUnverified, "Non-visible landing tile must fail.");

            // Reject observed_empty, observed_foreign, observed_conflict, on_target_conflict, BattleUnitGuid spoof, and stale frame.
            var obsEmpty = OkTicket(); obsEmpty.ObservedBattleMove = new ObservedBattleMove { DestinationTile = midTile };
            var obsForeign = OkTicket(); obsForeign.ObservedBattleMove = new ObservedBattleMove
                { DestinationTile = midTile, OwnUnitGuid = 1234UL, ActionId = "different", OrderType = "OrderBattleAttack", ObservedAtFrame = 1 };
            var obsConflict = OkTicket(); obsConflict.ObservedBattleMove = new ObservedBattleMove { DestinationTile = priorTile };
            var obsWrongGuid = OkTicket(); obsWrongGuid.ObservedBattleMove = BoundObs(midTile, unitGuid: 3216UL);
            var obsStaleFrame = OkTicket(); obsStaleFrame.ObservedBattleMove = BoundObs(midTile, obsFrame: 11486);
            Assert(RunMove(midTile, obsEmpty) == OrderOutcomeKind.PendingOrUnverified, "observed_empty must fail.");
            Assert(RunMove(midTile, obsForeign) == OrderOutcomeKind.PendingOrUnverified, "observed_foreign must fail.");
            Assert(RunMove(midTile, obsConflict) == OrderOutcomeKind.PendingOrUnverified, "observed_conflict must fail.");
            Assert(RunMove(goalTile, obsConflict) == OrderOutcomeKind.PendingOrUnverified, "on_target_conflict must fail.");
            Assert(RunMove(midTile, obsWrongGuid) == OrderOutcomeKind.PendingOrUnverified, "BattleUnitGuid in OwnUnitGuid must fail.");
            Assert(RunMove(midTile, obsStaleFrame) == OrderOutcomeKind.PendingOrUnverified, "Pre-before ObservedAtFrame must fail.");

            // Reject on_target_flag and on_target_post_zero.
            var targetFlag = OkTicket(); targetFlag.EngineFailureFlags = new List<string> { "InvalidPath" };
            var targetPostZero = OkTicket(); targetPostZero.PostOrderResponseValue = 0;
            Assert(RunMove(goalTile, targetFlag) == OrderOutcomeKind.PendingOrUnverified, "on_target_flag must fail.");
            Assert(RunMove(goalTile, targetPostZero) == OrderOutcomeKind.PendingOrUnverified, "on_target_post_zero must fail.");

            // Positives with fully bound ObservedBattleMove on partial & exact-target moves.
            var okPartialObs = OkTicket(); okPartialObs.ObservedBattleMove = BoundObs(midTile);
            var okTargetObs = OkTicket(); okTargetObs.ObservedBattleMove = BoundObs(goalTile);
            Assert(RunMove(midTile, okPartialObs) == OrderOutcomeKind.Applied, "Bound ObservedBattleMove on partial move must apply.");
            Assert(RunMove(goalTile, okTargetObs) == OrderOutcomeKind.Applied, "Bound ObservedBattleMove on exact target must apply.");
        });

        run("SR31-MT-2 (F04 BattleDelta L141): All 6 OrderCancelArmyMovement cases stay consistent", () =>
        {
            var cases = new (string Mode, bool? Go, int? Dest, bool ExpectReject, OrderOutcomeKind ExpectOutcome)[]
            {
                ("original", false, null, true, OrderOutcomeKind.PendingOrUnverified),
                ("active", true, 1739, false, OrderOutcomeKind.Applied),
                ("inactive_stale", false, 1739, true, OrderOutcomeKind.PendingOrUnverified),
                ("missing_flag", null, null, false, OrderOutcomeKind.PendingOrUnverified),
                ("missing_flag_stale", null, 1739, false, OrderOutcomeKind.PendingOrUnverified),
                ("active_bad_dest", true, null, false, OrderOutcomeKind.Applied)
            };
            var cmd = new GameActionCommandDto
            {
                ActionId = "sr31-cancel-1", ActionType = "cancel_army_movement",
                Parameters = new Dictionary<string, string> { ["armyGuid"] = "1391" }
            };
            var ticket = new GameActionResultDto
            {
                ActionId = "sr31-cancel-1", ActionType = "cancel_army_movement", Succeeded = true,
                OrderType = "OrderCancelArmyMovement", OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1
            };
            var after = MakeCancelView(11710, false, null);
            foreach (var c in cases)
            {
                var before = MakeCancelView(11703, c.Go, c.Dest);
                string? err = SimulationOrderToolHandler.ValidateAgainstLiveState(cmd, before);
                Assert((err != null) == c.ExpectReject, $"L141 {c.Mode}: reject={err != null}, expected={c.ExpectReject} ({err})");
                if (c.ExpectReject)
                    Assert(err!.Contains("ERROR [NoActiveMoveToCancel]", StringComparison.Ordinal), $"L141 {c.Mode} wrong tag: {err}");
                var outcome = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, after).Outcome;
                Assert(outcome == c.ExpectOutcome, $"L141 {c.Mode}: outcome={outcome}, expected={c.ExpectOutcome}");
            }
        });

        run("SR31-MT-3 (Hygiene): LF, zero BOM, zero secrets, line caps, and PY_COUNT == 0", () =>
        {
            string root = FindRepoRoot();
            foreach (var (rel, cap) in new[]
                     {
                         ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/BattleOrderEvidence.cs", 500),
                         ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/TacticalReceipt.cs", 600),
                         ("src/HumankindArena.Orchestrator/Tests/SR31MilTacticalPatchTests.cs", 250)
                     })
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(bytes.Length > 0 && !(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), $"Empty or BOM file: {rel}");
                string text = Encoding.UTF8.GetString(bytes);
                Assert(!text.Contains('\r') && !text.Contains("sk-" + "st-", StringComparison.Ordinal), $"CR or secret prefix in {rel}");
                int lines = File.ReadAllLines(full).Length;
                Assert(lines > 0 && lines <= cap, $"{rel} has {lines}L > cap {cap}L");
            }
            string[] pyHits = Directory.GetFiles(root, "*.*", SearchOption.AllDirectories)
                .Where(p => p.EndsWith(".py", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".pyc", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".pyo", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            Assert(pyHits.Length == 0, $"Forbidden Python artifacts present: {string.Join(", ", pyHits.Take(5))}");
        });
    }

    private static EmpireCompleteHumanView MakeMoveView(int w, int frame, int unitTile, float? ratio, bool canMove)
    {
        int col = unitTile % w, row = unitTile / w;
        var vis = new List<int> { 2080, 2233, 2386, 2004, 1547 };
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = 2, Turn = 73, SandboxFrame = frame, IsAlive = true,
                WorldWidth = w, WorldHeight = 50, WorldWrap = true, GameId = "sr31-g", LoadId = "sr31-l", BridgeVersion = ArenaRelease.Current
            },
            Map = new MapVisionState
            {
                HexTilesIncluded = true,
                ExploredHexTiles = vis.Select(t => new HexTileCompleteState { TileIndex = t, Column = t % w, Row = t / w, VisibilityState = "LiveVisible" }).ToList()
            },
            Military = new MilitaryCompleteState
            {
                ActiveBattles = new List<BattleCompleteState>
                {
                    new()
                    {
                        BattleGuid = 3066UL, BattleType = "Normal", BattleState = "ContenderRound", IsFinished = false,
                        AttackerEmpireIndex = 2, DefenderEmpireIndex = 0, EmpirePlayingIndex = 2, CurrentRound = 1,
                        BattleTileIndex = unitTile, BattleColumn = col, BattleRow = row,
                        ViewerTurn = new BattleViewerTurnDto
                        {
                            EmpireIndex = 2, BattleState = "ContenderRound", ViewerRole = "Attacker", OwnGroupRole = "Attacker",
                            OwnContenderVerified = true, PlayerControlEnabled = true, ForceAIControl = false, CurrentTurn = 1, VisibleArenaTiles = vis
                        },
                        Report = new BattleReportDto
                        {
                            Available = true, SimulationBattleState = "ContenderRound", RoundCount = 1,
                            Units = new List<BattleReportUnitDto>
                            {
                                new()
                                {
                                    EmpireIndex = 2, BattleUnitGuid = 3216UL, UnitGuid = 9001UL, ArmyGuid = 5001UL,
                                    DefinitionName = "Unit_Warrior", TileIndex = unitTile, Column = col, Row = row,
                                    IsVisibleToViewer = true, IsDead = false, IsUndeployed = false,
                                    BattleUnitState = "Deployed", CanMove = canMove, CanAttack = true,
                                    ViewerTurn = new BattleViewerUnitTurnDto { IsTurnFinished = false, IsDeployedAndIdle = true, MovementRatio = ratio }
                                }
                            }
                        }
                    }
                }
            }
        };
    }

    private static EmpireCompleteHumanView MakeCancelView(int frame, bool? hasGoTo, int? dest) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = 1, Turn = 74, SandboxFrame = frame, IsAlive = true,
            WorldWidth = 76, WorldHeight = 50, WorldWrap = true, GameId = "sr31-g", LoadId = "sr31-l", BridgeVersion = ArenaRelease.Current
        },
        Military = new MilitaryCompleteState
        {
            OwnArmies = new List<ArmyCompleteState>
            {
                new()
                {
                    ArmyGuid = 1391UL, OwnerEmpireIndex = 1, TileIndex = 1890, Column = 66, Row = 24,
                    TerritoryIndex = 5, MovementSpeed = 4f, GoToDestinationTileIndex = dest, GoToDestinationTurn = 2,
                    OwnCondition = new OwnArmyConditionDto { HasGoToAction = hasGoTo },
                    Units = new List<UnitCompleteState> { new() { UnitGuid = 1UL, MovementRatio = 1f } }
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

    private static void Assert(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
