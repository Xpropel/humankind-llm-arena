using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    /// <summary>
    /// MR-02 Alpha verification suite:
    /// - P0-3: move_army never returns fake Applied when aArmy == null without verified battle,
    ///   RetainedBattleResults destruction, or own-army merge/transfer evidence.
    /// - P1-2: Strict 3-state diff verifiers for watch_city, manipulate_city, disrupt_district,
    ///   exploit_district, and steal_trade (start + stop positive and negative cases).
    /// - P1-6: -1 sentinel values never falsely compare equal in BattleOrderObservation,
    ///   BattleReadAudit, or BattleTurnFacts.
    /// - ds1017_t356: military:air header clearly separates Aerodromes, Airports, Unclassified tiles,
    ///   and built facilities outside native AirFields without fabricating spawn claims.
    /// - IL stealth check: stealth_detection rejects unmet empire identities and raw exact fields.
    /// </summary>
    internal static void RunMR02MilitaryP0FixesTests(Action<string, Action> run)
    {
        static EmpireCompleteHumanView BuildLegacyMoveView(int seat = 0, int turn = 15, int frame = 0) => new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = string.Empty,
                GameId = "mr02-game",
                LoadId = "mr02-load",
                SandboxFrame = frame,
                Turn = turn,
                WorldWidth = 10,
                WorldHeight = 10,
                EmpireIndex = seat,
                NumberOfMajorEmpires = 4,
                IsAlive = true
            },
            Map = new MapVisionState
            {
                HexTilesIncluded = true,
                TotalWorldTiles = 100,
                ExploredHexTiles = Enumerable.Range(0, 10)
                    .Select(i => new HexTileCompleteState
                    {
                        TileIndex = i, Column = i, Row = 0, TerrainType = "Plain",
                        VisibilityState = i <= 4 ? "LiveVisible" : "ExploredFogged"
                    }).ToList()
            },
            Military = new MilitaryCompleteState
            {
                OwnArmies = new List<ArmyCompleteState>
                {
                    new()
                    {
                        ArmyGuid = 101, OwnerEmpireIndex = seat, TileIndex = 1, Column = 1, Row = 0,
                        UnitsTotalCount = 2,
                        Units = new List<UnitCompleteState>
                        {
                            new() { UnitGuid = 1001, DefinitionName = "Unit_Scout" },
                            new() { UnitGuid = 1002, DefinitionName = "Unit_Warrior" }
                        }
                    }
                }
            }
        };

        static EmpireCompleteHumanView BuildLiveAgentView(int seat = 1, int turn = 80, int frame = 200)
        {
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    BridgeVersion = ArenaRelease.Current,
                    GameId = "mr02-agent-game",
                    LoadId = "mr02-agent-load",
                    SandboxFrame = frame,
                    Turn = turn,
                    WorldWidth = 10,
                    WorldHeight = 10,
                    EmpireIndex = seat,
                    NumberOfMajorEmpires = 4,
                    IsAlive = true,
                    KnownFameStandings = new List<FameStandingDto>
                    {
                        new() { EmpireIndex = seat, IsSelf = true, IsAlive = true },
                        new() { EmpireIndex = 2, IsAlive = true }
                    }
                },
                Map = new MapVisionState
                {
                    HexTilesIncluded = true,
                    TotalWorldTiles = 100,
                    ExploredHexTiles = Enumerable.Range(0, 8)
                        .Select(i => new HexTileCompleteState
                        {
                            TileIndex = i, Column = i, Row = 0, TerrainType = "Plain",
                            VisibilityState = i <= 4 ? "LiveVisible" : "ExploredFogged"
                        }).ToList()
                },
                Military = new MilitaryCompleteState
                {
                    OwnArmies = new List<ArmyCompleteState>
                    {
                        new()
                        {
                            ArmyGuid = 501, OwnerEmpireIndex = seat, TileIndex = 2, Column = 2, Row = 0,
                            UnitsTotalCount = 1, IsLocked = false,
                            Units = new List<UnitCompleteState>
                            {
                                new() { UnitGuid = 5001, DefinitionName = "Unit_Agent" }
                            }
                        }
                    }
                }
            };
            return view;
        }

        static GameActionResultDto ValidTicket(string actionId, string actionType, string orderType) => new()
        {
            ActionId = actionId,
            ActionType = actionType,
            OrderType = orderType,
            Succeeded = true,
            OrderResponse = "Valid",
            PostOrderResponse = "Valid"
        };

        // ---------------------------------------------------------------------
        // P0-3: move_army disappearance must require concrete evidence
        // ---------------------------------------------------------------------
        run("MR02-P0-3: move_army rejects unexplained disappearance as PendingOrUnverified (never fake Applied)", () =>
        {
            var before = BuildLegacyMoveView(seat: 0);
            var after = BuildLegacyMoveView(seat: 0);
            after.Military.OwnArmies.Clear(); // army vanishes with NO battle, merge, or battle report
            // Add unrelated battle & foreign army noise to ensure we never accidentally match unrelated state.
            after.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 888, AttackerEmpireIndex = 1, DefenderEmpireIndex = 2,
                AttackerMainArmyGuid = 999, DefenderMainArmyGuid = 777, BattleState = "Confirmation"
            });

            var cmd = new GameActionCommandDto
            {
                ActionId = "mv-1", ActionType = "move_army",
                Parameters = new() { ["armyGuid"] = "101", ["tileIndex"] = "3" }
            };
            var res = ValidTicket("mv-1", "move_army", "OrderGoTo");
            var outcome = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, res, before, after);
            Assert(outcome.Outcome == OrderOutcomeKind.PendingOrUnverified && outcome.Outcome != OrderOutcomeKind.Applied,
                $"Unexplained legacy move_army disappearance must be PendingOrUnverified, got {outcome.Outcome}: {outcome.Feedback}");

            // Missing bArmy must also never be Applied.
            var emptyBefore = BuildLegacyMoveView(seat: 0);
            emptyBefore.Military.OwnArmies.Clear();
            var missingBefore = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, res, emptyBefore, after);
            Assert(missingBefore.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Missing bArmy on move_army must be PendingOrUnverified, got {missingBefore.Outcome}.");

            // RetainedBattleResults with null OwnUnits or foreign viewer must not count as proof.
            var weakHistory = BuildLegacyMoveView(seat: 0);
            weakHistory.Military.OwnArmies.Clear();
            weakHistory.Military.RetainedBattleResults.Add(new RetainedBattleResult
            {
                GameId = "mr02-game", LoadId = "mr02-load", ViewerEmpireIndex = 0,
                BattleGuid = 555, NotificationId = 1, GroupResult = "Defeat", OwnUnits = null
            });
            weakHistory.Military.RetainedBattleResults.Add(new RetainedBattleResult
            {
                GameId = "mr02-game", LoadId = "mr02-load", ViewerEmpireIndex = 2,
                BattleGuid = 556, NotificationId = 2, GroupResult = "Defeat",
                OwnUnits = new List<OwnBattleUnitResult>
                {
                    new() { EmpireIndex = 2, UnitGuid = 1001, IsDead = true },
                    new() { EmpireIndex = 2, UnitGuid = 1002, IsDead = true }
                }
            });
            var weakOut = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, res, before, weakHistory);
            Assert(weakOut.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Null OwnUnits or foreign RetainedBattleResult must not verify destruction, got {weakOut.Outcome}.");

            // Live bridge unexplained disappearance must also remain PendingOrUnverified.
            var liveBefore = BuildLegacyMoveView(seat: 0, frame: 50);
            liveBefore.Meta.BridgeVersion = ArenaRelease.Current;
            var liveAfter = BuildLegacyMoveView(seat: 0, frame: 51);
            liveAfter.Meta.BridgeVersion = ArenaRelease.Current;
            liveAfter.Military.OwnArmies.Clear();
            var liveOut = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, res, liveBefore, liveAfter);
            Assert(liveOut.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Unexplained live move_army disappearance must be PendingOrUnverified, got {liveOut.Outcome}.");
        });

        run("MR02-P0-3: move_army accepts disappearance only with verified battle, merge, or RetainedBattleResults proof", () =>
        {
            var cmd = new GameActionCommandDto
            {
                ActionId = "mv-ok", ActionType = "move_army",
                Parameters = new() { ["armyGuid"] = "101", ["tileIndex"] = "3" }
            };
            var res = ValidTicket("mv-ok", "move_army", "OrderGoTo");

            // 1. Verified new ActiveBattles entry for army 101 & seat 0.
            var beforeBattle = BuildLegacyMoveView(seat: 0);
            var afterBattle = BuildLegacyMoveView(seat: 0);
            afterBattle.Military.OwnArmies.Clear();
            afterBattle.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 9001, AttackerEmpireIndex = 0, DefenderEmpireIndex = 2,
                AttackerMainArmyGuid = 101, DefenderMainArmyGuid = 202, BattleState = "Confirmation"
            });
            var battleOut = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, res, beforeBattle, afterBattle);
            Assert(battleOut.Outcome == OrderOutcomeKind.Applied && battleOut.Feedback.Contains("9001", StringComparison.Ordinal),
                $"Expected Applied battle disappearance proof, got {battleOut.Outcome}: {battleOut.Feedback}");

            // Timeout ticket must downgrade even with battle present.
            var timeoutRes = ValidTicket("mv-ok", "move_army", "OrderGoTo");
            timeoutRes.IsTimeout = true;
            var timeoutOut = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, timeoutRes, beforeBattle, afterBattle);
            Assert(timeoutOut.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Timeout ticket must stay PendingOrUnverified, got {timeoutOut.Outcome}.");

            // 2. Verified merge/transfer: every unit from army 101 is now in own army 205.
            var beforeMerge = BuildLegacyMoveView(seat: 0);
            var afterMerge = BuildLegacyMoveView(seat: 0);
            afterMerge.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new()
                {
                    ArmyGuid = 205, OwnerEmpireIndex = 0, TileIndex = 3, Column = 3, Row = 0,
                    UnitsTotalCount = 3,
                    Units = new List<UnitCompleteState>
                    {
                        new() { UnitGuid = 2001 },
                        new() { UnitGuid = 1001 },
                        new() { UnitGuid = 1002 }
                    }
                }
            };
            var mergeOut = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, res, beforeMerge, afterMerge);
            Assert(mergeOut.Outcome == OrderOutcomeKind.Applied && mergeOut.Feedback.Contains("205", StringComparison.Ordinal),
                $"Expected Applied merge disappearance proof, got {mergeOut.Outcome}: {mergeOut.Feedback}");

            // Partial merge missing unit 1002 must stay PendingOrUnverified.
            afterMerge.Military.OwnArmies[0].UnitsTotalCount = 2;
            afterMerge.Military.OwnArmies[0].Units.RemoveAll(u => u.UnitGuid == 1002);
            var partialMerge = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, res, beforeMerge, afterMerge);
            Assert(partialMerge.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Partial unit accounting must not claim Applied merge, got {partialMerge.Outcome}.");

            // 3. Verified destruction in RetainedBattleResults bound to seat 0.
            var beforeKill = BuildLegacyMoveView(seat: 0);
            var afterKill = BuildLegacyMoveView(seat: 0);
            afterKill.Military.OwnArmies.Clear();
            afterKill.Military.RetainedBattleResults.Add(new RetainedBattleResult
            {
                GameId = "mr02-game", LoadId = "mr02-load", ViewerEmpireIndex = 0,
                BattleGuid = 9002, NotificationId = 77, GroupResult = "Defeat",
                OwnUnits = new List<OwnBattleUnitResult>
                {
                    new() { EmpireIndex = 0, UnitGuid = 1001, IsDead = true },
                    new() { EmpireIndex = 0, UnitGuid = 1002, IsDead = true }
                }
            });
            var killOut = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, res, beforeKill, afterKill);
            Assert(killOut.Outcome == OrderOutcomeKind.Applied && killOut.Feedback.Contains("9002", StringComparison.Ordinal),
                $"Expected Applied RetainedBattleResults destruction proof, got {killOut.Outcome}: {killOut.Feedback}");

            // Re-seeing an already-existing battle result in before must NOT verify a new move disappearance.
            beforeKill.Military.RetainedBattleResults.Add(afterKill.Military.RetainedBattleResults[0]);
            var staleKillOut = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, res, beforeKill, afterKill);
            Assert(staleKillOut.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Pre-existing RetainedBattleResult must not verify disappearance, got {staleKillOut.Outcome}.");
        });

        // ---------------------------------------------------------------------
        // P1-2: All 5 standalone agent orders (positive + negative 3-state)
        // ---------------------------------------------------------------------
        run("MR02-P1-2: all 5 standalone agent orders verify strict 0->1 start and 1->0 stop state diffs", () =>
        {
            var specs = new (string Op, string NativeOrder, string? InfiltrationType)[]
            {
                ("watch_city", "OrderWatchCity", "WatchCity"),
                ("manipulate_city", "OrderManipulateCity", "ManipulateCity"),
                ("disrupt_district", "OrderDisruptDistrict", "DisruptDistrict"),
                ("exploit_district", "OrderExploitDistrict", "ExploitDistrict"),
                ("steal_trade", "OrderStealTrade", null)
            };

            static void AddOp(EmpireCompleteHumanView v, string? infType, int seat = 1, ulong army = 501, int tile = 2,
                bool isFinished = false, bool allocationVerified = true, bool isStealing = true, int setupTurns = 0)
            {
                if (infType == null)
                {
                    v.Military.ActiveTradeThefts.Add(new ActiveTradeTheftDto
                    {
                        StealerEmpireIndex = seat, TileIndex = tile, AllocationVerified = allocationVerified,
                        IsStealing = isStealing, SetupRemainingTurns = setupTurns
                    });
                }
                else
                {
                    v.Military.ActiveInfiltrations.Add(new ActiveInfiltrationDto
                    {
                        ArmyEmpireIndex = seat, ArmyGuid = army, TileIndex = tile,
                        InfiltrationType = infType, IsFinished = isFinished
                    });
                }
            }

            foreach (var (op, nativeOrder, infType) in specs)
            {
                // Positive start (stop=false)
                var startCmd = new GameActionCommandDto
                {
                    ActionId = $"ag-{op}-s", ActionType = op,
                    Parameters = new() { ["armyGuid"] = "501", ["tileIndex"] = "2", ["stop"] = "false" }
                };
                var startTicket = ValidTicket(startCmd.ActionId, op, nativeOrder);
                var bStart = BuildLiveAgentView(frame: 200);
                var aStart = BuildLiveAgentView(frame: 201);
                AddOp(aStart, infType);
                var startOk = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, startCmd, startTicket, bStart, aStart);
                Assert(startOk.Outcome == OrderOutcomeKind.Applied,
                    $"{op} start failed: {startOk.Outcome} - {startOk.Feedback}");

                // Negative: ticket only with no state diff -> PendingOrUnverified
                var noDiff = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, startCmd, startTicket, bStart, BuildLiveAgentView(frame: 201));
                Assert(noDiff.Outcome == OrderOutcomeKind.PendingOrUnverified,
                    $"{op} ticket without diff must be PendingOrUnverified, got {noDiff.Outcome}.");

                // Negative: wrong native OrderType
                var wrongOrder = ValidTicket(startCmd.ActionId, op, "OrderGoTo");
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, startCmd, wrongOrder, bStart, aStart).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    $"{op} wrong OrderType must not be Applied.");

                // Negative: missing PostOrderResponse=Valid
                var badPost = ValidTicket(startCmd.ActionId, op, nativeOrder);
                badPost.PostOrderResponse = "Pending";
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, startCmd, badPost, bStart, aStart).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    $"{op} non-Valid PostOrderResponse must not be Applied.");

                // Negative: timeout ticket
                var timeout = ValidTicket(startCmd.ActionId, op, nativeOrder);
                timeout.IsTimeout = true;
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, startCmd, timeout, bStart, aStart).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    $"{op} timeout ticket must not be Applied.");

                // Negative: stale SandboxFrame
                var staleAfter = BuildLiveAgentView(frame: 200);
                AddOp(staleAfter, infType);
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, startCmd, startTicket, bStart, staleAfter).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    $"{op} equal SandboxFrame must not be Applied.");

                // Negative: duplicate matching entries (Count == 2)
                var dupAfter = BuildLiveAgentView(frame: 201);
                AddOp(dupAfter, infType);
                AddOp(dupAfter, infType);
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, startCmd, startTicket, bStart, dupAfter).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    $"{op} duplicate operation entries must not be Applied.");

                // Negative: foreign empire entry
                var foreignAfter = BuildLiveAgentView(frame: 201);
                AddOp(foreignAfter, infType, seat: 2);
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, startCmd, startTicket, bStart, foreignAfter).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    $"{op} foreign empire operation entry must not be Applied.");

                // Negative: army moved off tileIndex
                var movedAfter = BuildLiveAgentView(frame: 201);
                movedAfter.Military.OwnArmies[0].TileIndex = 3;
                AddOp(movedAfter, infType);
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, startCmd, startTicket, bStart, movedAfter).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    $"{op} army not on tileIndex must not be Applied.");

                // Negative: unverified trade theft allocation / finished infiltration on start
                var invalidOpAfter = BuildLiveAgentView(frame: 201);
                AddOp(invalidOpAfter, infType, isFinished: true, allocationVerified: false);
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, startCmd, startTicket, bStart, invalidOpAfter).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    $"{op} finished/unallocated entry must not verify start.");

                // Negative: non-timeout hard rejection -> Failed
                var hardFail = new GameActionResultDto
                {
                    ActionId = startCmd.ActionId, ActionType = op, OrderType = nativeOrder,
                    Succeeded = false, OrderResponse = "Invalid", Message = "Blocked"
                };
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, startCmd, hardFail, bStart, aStart).Outcome == OrderOutcomeKind.Failed,
                    $"{op} hard failure must return Failed.");

                // Negative: pre-existing active op (1 -> 1)
                var alreadyActive = BuildLiveAgentView(frame: 200);
                AddOp(alreadyActive, infType);
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, startCmd, startTicket, alreadyActive, aStart).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    $"{op} already-active 1->1 must not verify start.");

                // Positive stop (stop=true): 1 -> 0
                var stopCmd = new GameActionCommandDto
                {
                    ActionId = $"ag-{op}-x", ActionType = op,
                    Parameters = new() { ["armyGuid"] = "501", ["tileIndex"] = "2", ["stop"] = "true" }
                };
                var stopTicket = ValidTicket(stopCmd.ActionId, op, nativeOrder);
                var bStop = BuildLiveAgentView(frame: 200);
                AddOp(bStop, infType);
                var aStop = BuildLiveAgentView(frame: 201);
                var stopOk = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, stopCmd, stopTicket, bStop, aStop);
                Assert(stopOk.Outcome == OrderOutcomeKind.Applied,
                    $"{op} stop failed: {stopOk.Outcome} - {stopOk.Feedback}");

                // Negative stop: 0 -> 0 (nothing active before)
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, stopCmd, stopTicket, BuildLiveAgentView(frame: 200), aStop).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    $"{op} stop with 0->0 must not be Applied.");

                // Negative stop: still active (1 -> 1)
                var stillActive = BuildLiveAgentView(frame: 201);
                AddOp(stillActive, infType);
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, stopCmd, stopTicket, bStop, stillActive).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    $"{op} stop with 1->1 must not be Applied.");

                // Negative stop for infiltrations: IsFinished=true in after must not be mistaken for stop
                if (infType != null)
                {
                    var finishedAfter = BuildLiveAgentView(frame: 201);
                    AddOp(finishedAfter, infType, isFinished: true);
                    Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, stopCmd, stopTicket, bStop, finishedAfter).Outcome == OrderOutcomeKind.PendingOrUnverified,
                        $"{op} naturally finished infiltration must not verify stop.");
                }

                // Negative: legacy bridge version never returns fake Applied
                var legB = BuildLiveAgentView(frame: 0);
                legB.Meta.BridgeVersion = string.Empty;
                var legA = BuildLiveAgentView(frame: 1);
                legA.Meta.BridgeVersion = string.Empty;
                AddOp(legA, infType);
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, startCmd, startTicket, legB, legA).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    $"{op} legacy view without live version must be PendingOrUnverified.");
            }
        });

        // ---------------------------------------------------------------------
        // P1-6: -1 sentinel equality guard across battle observation/audit/bridge
        // ---------------------------------------------------------------------
        run("MR02-P1-6: -1 sentinels never falsely match equal in BattleOrderObservation, BattleReadAudit, or BattleTurnFacts", () =>
        {
            static EmpireCompleteHumanView BattleFrame(int frame, int currentTurn, int seat = 1)
            {
                var v = TacticalView(seat);
                v.Meta.IsAlive = true;
                v.Meta.SandboxFrame = frame;
                v.Meta.BridgeVersion = ArenaRelease.Current;
                var b = v.Military.ActiveBattles.Single();
                b.BattleState = b.ViewerTurn.BattleState = b.Report.SimulationBattleState = "ContenderRound";
                b.CurrentRound = b.Report.RoundCount = 0;
                b.ViewerTurn.OwnContenderVerified = true;
                b.ViewerTurn.OwnGroupRole = "Attacker";
                b.ViewerTurn.CurrentTurn = currentTurn;
                return v;
            }

            // BattleOrderObservation: valid CurrentTurn=0 populates SelectedCell; CurrentTurn=-1 must reject it.
            var okA = BattleFrame(300, currentTurn: 0);
            var okZ = BattleFrame(301, currentTurn: 0);
            var qOk = TacticalRules.Select(okA, 99, 88UL, 2, "attack_unit");
            var cmdOk = new GameActionCommandDto { ActionId = "bo-1", ActionType = "battle_tactical", Parameters = TacticalRules.Bind(qOk!, "attack_unit") };
            var obsOk = PlayerOrderObservation.Capture(1, okA.Meta.Turn, okA,
                new(false, "ok", new() { (cmdOk, new GameActionResultDto { ActionId = "bo-1", ActionType = "battle_tactical" }) }, okZ));
            var jsonOk = JsonDocument.Parse(JsonSerializer.Serialize(obsOk!.Returned!.Value));
            Assert(jsonOk.RootElement.GetProperty("Selections")[0].GetProperty("OwnBattle").GetProperty("SelectedCell").ValueKind == JsonValueKind.Object,
                "Valid CurrentTurn=0 must preserve SelectedCell.");

            var badA = BattleFrame(300, currentTurn: -1);
            var badZ = BattleFrame(301, currentTurn: -1);
            var qBad = TacticalRules.Select(badA, 99, 88UL, 2, "attack_unit");
            if (qBad != null)
            {
                var cmdBad = new GameActionCommandDto { ActionId = "bo-2", ActionType = "battle_tactical", Parameters = TacticalRules.Bind(qBad, "attack_unit") };
                var obsBad = PlayerOrderObservation.Capture(1, badA.Meta.Turn, badA,
                    new(false, "ok", new() { (cmdBad, new GameActionResultDto { ActionId = "bo-2", ActionType = "battle_tactical" }) }, badZ));
                if (obsBad?.Returned != null)
                {
                    var sel = JsonDocument.Parse(JsonSerializer.Serialize(obsBad.Returned.Value)).RootElement.GetProperty("Selections")[0];
                    Assert(sel.ValueKind == JsonValueKind.Null || sel.GetProperty("OwnBattle").GetProperty("SelectedCell").ValueKind == JsonValueKind.Null,
                        "CurrentTurn=-1 sentinel must never match -1 == -1 in BattleOrderObservation.");
                }
            }

            // BattleReadAudit CompareAsync & CompareBatchAsync: CurrentTurn=-1 on both snapshots must fail SameRound!
            var opts = new BattleReadAudit.Options(Seat: 1, Battle: 99, X: 2, Y: 0, Unit: null, Page: 1);
            int seq = 0;
            Task<EmpireCompleteHumanView?> CaptureSentinel(CancellationToken _)
            {
                int frame = 400 + seq++;
                return Task.FromResult<EmpireCompleteHumanView?>(BattleFrame(frame, currentTurn: -1));
            }
            Task<BattleCellResult?> InspectSentinel(BattleCellRequest q, CancellationToken _) =>
                Task.FromResult<BattleCellResult?>(new BattleCellResult
                {
                    Succeeded = true,
                    Selection = q,
                    SandboxFrame = 400,
                    Action = "Attack",
                    ActionFailureMask = new EngineFlags { EnumType = "F", Names = Array.Empty<string>(), MaskHex = "0x0" }
                });
            Task<BattleCellResult?[]?> InspectBatchSentinel(IReadOnlyList<BattleCellRequest> qs, CancellationToken ct) =>
                Task.FromResult<BattleCellResult?[]?>(qs.Select(q => InspectSentinel(q, ct).GetAwaiter().GetResult()).ToArray());

            using var sw1 = new StringWriter();
            int rc1 = BattleReadAudit.CompareAsync(opts, CaptureSentinel, InspectSentinel, sw1, CancellationToken.None).GetAwaiter().GetResult();
            Assert(rc1 == 2 && sw1.ToString().Contains("\"equivalent\":false", StringComparison.Ordinal),
                $"BattleReadAudit.CompareAsync must reject CurrentTurn=-1 == -1, got rc={rc1}: {sw1}");

            seq = 0;
            var batchOpts = new BattleReadAudit.Options(Seat: 1, Battle: 99, X: 2, Y: 0, Unit: null, Page: 1, Batch: true);
            using var sw2 = new StringWriter();
            int rc2 = BattleReadAudit.CompareBatchAsync(batchOpts, CaptureSentinel, InspectSentinel, InspectBatchSentinel, sw2, CancellationToken.None).GetAwaiter().GetResult();
            Assert(rc2 == 2 && sw2.ToString().Contains("\"equivalent\":false", StringComparison.Ordinal),
                $"BattleReadAudit.CompareBatchAsync must reject CurrentTurn=-1 == -1, got rc={rc2}: {sw2}");

            // Bridge BattleTurnFacts source check locks in >= 0 guard against -1 == -1.
            string? repoRoot = null;
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src")))
                {
                    repoRoot = dir.FullName;
                    break;
                }
            }
            Assert(repoRoot != null, "Could not locate HumankindLLMArena.sln root from test base directory.");
            string turnFactsSrc = File.ReadAllText(Path.Combine(repoRoot!, "src", "HumankindLLMBridge", "Extractors", "BattleTurnFacts.cs"));
            Assert(turnFactsSrc.Contains("liveTurn<0 || previous.ViewerTurn.CurrentTurn<0", StringComparison.Ordinal) &&
                   turnFactsSrc.Contains("t?.EmpireIndex<0 || t?.EmpireIndex!=me", StringComparison.Ordinal),
                "BattleTurnFacts must guard CurrentTurn and EmpireIndex against -1 sentinel equality.");
        });

        // ---------------------------------------------------------------------
        // ds1017_t356: military:air header clarity (Aerodromes vs City Airports)
        // ---------------------------------------------------------------------
        run("MR02-AirHeader: military:air separates Aerodromes, Airports, Unclassified tiles, and extra built facilities", () =>
        {
            static EmpireCompleteHumanView BuildAirView(int cityCount, List<int> nativeAirFields,
                List<(int CityIdx, string Def, int Tile, string Status)> districts)
            {
                var view = BuildLiveAgentView(seat: 0, turn: 356, frame: 900);
                view.Meta.WorldWidth = 100;
                view.Meta.WorldHeight = 50;
                view.Military.OwnArmies.Clear();
                view.Military.AirportTileIndices.AddRange(nativeAirFields);
                for (int c = 0; c < cityCount; c++)
                {
                    var city = new SettlementCompleteState
                    {
                        SettlementGuid = (ulong)(900 + c),
                        Name = $"City{c}",
                        Status = "City",
                        Districts = new List<DistrictCompleteState>(),
                        AvailableConstructions = new List<AvailableConstructionDto>
                        {
                            new() { DefinitionName = "AirUnit_Era6_Common_JetFighter", Category = "AirUnit", IsPositionable = false, IsAvailable = false, FailureFlags = "NoAirSpawnPointAvailable" }
                        }
                    };
                    foreach (var d in districts.Where(x => x.CityIdx == c))
                        city.Districts.Add(new DistrictCompleteState { DistrictGuid = (ulong)(10000 + d.Tile), DefinitionName = d.Def, TileIndex = d.Tile, Status = d.Status });
                    view.Settlements.Add(city);
                }
                return view;
            }

            // 1. Mixed: 1 Aerodrome + 1 City Airport + 1 unclassified native AirFields tile + 1 extra built City Airport outside AirFields.
            int tAero = 10 * 100 + 12, tPort = 12 * 100 + 18, tUnk = 14 * 100 + 20, tExtraPort = 15 * 100 + 25;
            var mixed = BuildAirView(4, new() { tAero, tPort, tUnk }, new()
            {
                (0, "Extension_Base_Airfield", tAero, "Normal"),
                (1, "Extension_Base_Airport", tPort, "Normal"),
                (2, "Extension_Base_Airport", tExtraPort, "Normal"),
                (3, "Extension_Base_Airport", 16 * 100 + 26, "Ruined") // ruined must be ignored
            });
            string mixedPanel = EnginePanelInspector.InspectPanel(mixed, "military", "air");
            Assert(mixedPanel.Contains("- Airfields/Airports (3): Aerodromes (1): (12,10)[\"City0\"] | AirportSpawnSites (1): (18,12)[\"City1\"] | Unclassified (1): (20,14)", StringComparison.Ordinal) &&
                   mixedPanel.Contains("- Built City Airports outside native AirFields (1): (25,15)[\"City2\"] (district present; verify per-city air spawn slot below)", StringComparison.Ordinal) &&
                   !mixedPanel.Contains("(26,16)", StringComparison.Ordinal),
                $"Mixed military:air header must separate all buckets without double counting or listing ruined airports:\n{mixedPanel}");

            // 2. Empty native AirFields with a built City Airport must NOT claim "none built".
            var extraOnly = BuildAirView(4, new(), new() { (0, "Extension_Base_Airport", tExtraPort, "Normal") });
            string extraOnlyPanel = EnginePanelInspector.InspectPanel(extraOnly, "military", "air");
            Assert(extraOnlyPanel.Contains("- Airfields/Airports (0): none in native AirFields list", StringComparison.Ordinal) &&
                   !extraOnlyPanel.Contains("- Airfields/Airports (0): none built", StringComparison.Ordinal) &&
                   extraOnlyPanel.Contains("- Built City Airports outside native AirFields (1): (25,15)[\"City0\"]", StringComparison.Ordinal),
                $"Empty AirFields with built City Airport must not report 'none built':\n{extraOnlyPanel}");

            // 3. Truly zero built airfields or airports.
            var zero = BuildAirView(4, new(), new());
            string zeroPanel = EnginePanelInspector.InspectPanel(zero, "military", "air");
            Assert(zeroPanel.Contains("- Airfields/Airports (0): none built", StringComparison.Ordinal),
                $"Truly empty air view must report none built:\n{zeroPanel}");

            // 4. All-Airport native list explicitly displays Aerodromes (0) | Airports (2).
            var portsOnly = BuildAirView(4, new() { tPort, tExtraPort }, new()
            {
                (0, "Extension_Base_Airport", tPort, "Normal"),
                (1, "Extension_Base_Airport", tExtraPort, "Normal")
            });
            string portsOnlyPanel = EnginePanelInspector.InspectPanel(portsOnly, "military", "air");
            Assert(portsOnlyPanel.Contains("- Airfields/Airports (2): Aerodromes (0) | AirportSpawnSites (2):", StringComparison.Ordinal),
                $"Airport-only header must show Aerodromes (0) | AirportSpawnSites (2):\n{portsOnlyPanel}");

            // 5. Non-hoisted (<4 cities) inline header also separates Aerodromes vs Airports & extras.
            var small = BuildAirView(2, new() { tAero }, new()
            {
                (0, "Extension_Base_Airfield", tAero, "Normal"),
                (1, "Extension_Base_Airport", tExtraPort, "Normal")
            });
            string smallPanel = EnginePanelInspector.InspectPanel(small, "military", "air");
            Assert(smallPanel.Contains("Airfields/Airports (1): Aerodromes (1): (12,10)[\"City0\"] | AirportSpawnSites (0)", StringComparison.Ordinal) &&
                   smallPanel.Contains("Built City Airports outside native AirFields (1): (25,15)[\"City1\"]", StringComparison.Ordinal),
                $"Small (<4 cities) inline air header must separate Aerodromes, Airports, and extras:\n{smallPanel}");
        });

        // ---------------------------------------------------------------------
        // IL anti-leak regression: stealth_detection never exposes unmet empires or exact values
        // ---------------------------------------------------------------------
        run("MR02-StealthIL: stealth_detection fails closed on unmet HostileDetection empire or raw exact values", () =>
        {
            EmpireCompleteHumanView StealthView()
            {
                var v = BuildLiveAgentView(seat: 0, turn: 100, frame: 300);
                v.Meta.EmpireGuid = 205UL;
                v.Meta.KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, IsSelf = true, IsAlive = true },
                    new() { EmpireIndex = 1, IsSelf = false, IsAlive = true }
                    // Empire 3 is UNMET and must never leak!
                };
                v.EraAndCulture.CurrentEraIndex = 2;
                v.EraAndCulture.CurrentEraName = "Era";
                v.Map.ExploredHexTiles[2].TerritoryIndex = 4;
                v.Map.ExploredHexTiles[2].VisibleDistrictGuid = 202UL;
                v.Map.ExploredTerritories.Add(new TerritoryCompleteState
                {
                    TerritoryIndex = 4, Claimed = true, OwnerEmpireIndex = 1,
                    AdminCenterTileIndex = 2, SettlementGuid = 9UL
                });
                return v;
            }

            static NativeCombatQueryResponse MakeResp(NativeCombatQueryRequest q, int? hostileEmp, int listEmp, decimal? exact = null) => new()
            {
                Selection = q, Succeeded = true, RequestStatus = "Completed", SandboxFrame = 301,
                TerritoryStealth = new TerritoryStealthPreviewDto
                {
                    TerritoryIndex = q.TerritoryIndex!.Value,
                    EmpireDetectionDisplay = "2",
                    HostileDetectionDisplay = "9",
                    EmpireDetectionExact = exact,
                    HostileDetectionExact = exact,
                    DetectionDisplaySource = "FormatUtils.FormatMilitaryStat",
                    HostileDetectionKnownEmpireIndex = hostileEmp,
                    KnownEmpireDetections = new List<EmpireStealthDetectionDto>
                    {
                        new() { EmpireIndex = listEmp, DetectionDisplay = "9", DetectionExact = exact, DetectionDisplaySource = "FormatUtils.FormatAmount" }
                    }
                }
            };

            var v = StealthView();
            var okStealth = LiveCombatPreviewPanel.ReadAsync(v, 0, 100, "military", "stealth_detection:4", null,
                (q, _, _) => Task.FromResult<NativeCombatQueryResponse?>(MakeResp(q, hostileEmp: 1, listEmp: 1)), CancellationToken.None).GetAwaiter().GetResult();
            Assert(okStealth.Succeeded && okStealth.Feedback.Contains("Hostile detection (UI): 9", StringComparison.Ordinal),
                $"Valid stealth_detection:4 control should succeed: {okStealth.ErrorCode} - {okStealth.Feedback}");

            var leakHostile = LiveCombatPreviewPanel.ReadAsync(v, 0, 100, "military", "stealth_detection:4", null,
                (q, _, _) => Task.FromResult<NativeCombatQueryResponse?>(MakeResp(q, hostileEmp: 3, listEmp: 1)), CancellationToken.None).GetAwaiter().GetResult();
            Assert(!leakHostile.Succeeded && leakHostile.ErrorCode == "CombatPreviewUnavailable",
                "Unmet HostileDetectionKnownEmpireIndex must fail closed.");

            var leakList = LiveCombatPreviewPanel.ReadAsync(v, 0, 100, "military", "stealth_detection:4", null,
                (q, _, _) => Task.FromResult<NativeCombatQueryResponse?>(MakeResp(q, hostileEmp: 1, listEmp: 3)), CancellationToken.None).GetAwaiter().GetResult();
            Assert(!leakList.Succeeded && leakList.ErrorCode == "CombatPreviewUnavailable",
                "Unmet empire inside KnownEmpireDetections must fail closed.");

            var leakExact = LiveCombatPreviewPanel.ReadAsync(v, 0, 100, "military", "stealth_detection:4", null,
                (q, _, _) => Task.FromResult<NativeCombatQueryResponse?>(MakeResp(q, hostileEmp: 1, listEmp: 1, exact: 9.123m)), CancellationToken.None).GetAwaiter().GetResult();
            Assert(!leakExact.Succeeded && leakExact.ErrorCode == "CombatPreviewUnavailable",
                "Raw exact detection fields on Stealth52 UI tooltip route must fail closed.");
        });
    }
}
