using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-04 Alpha verification suite:
/// - Pure <see cref="BattleAckShimPlanner"/> state gates (3,4,5,6,7,8,9,11,16,17,18,19),
///   non-participant human auto-ack, strict state-17 lock on Order 137, 250ms vs 0ms Order 153 wait,
///   dedup/2000ms backoff, stuck order tracking (>5s), and never-emit guarantees.
/// - Direct <see cref="ActiveTradeTheftDto.ArmyGuid"/> binding (match vs wrong army at same tile vs 0 vs legacy null).
/// - <c>MilitaryNativeBreakdownPanel</c> <c>AirportSpawnSites</c> wording (REDTEAM_AUDIT_MR03 P2-2).
/// - <c>MilitaryAndDiplomacyModels.cs</c> split hygiene (&lt;= 550L per file, zero PlayerScope/LocalEmpire).
/// </summary>
public static class MR04BattleAckShimAndTradeTheftTests
{
    public static void Register(Action<string, Action> run)
    {
        run("MR04-AckShim-1: disabled shim and player-decision/terminal states (3,6,16,18,19) emit zero orders", () =>
        {
            var members = new List<BattleAckSessionMemberSnapshot>
            {
                new() { NetworkId = 100UL, PlayerBits = 1 }
            };
            var dedup = new Dictionary<BattleAckDedupKey, long>();
            var activeFirst = new Dictionary<BattleAckOrderKey, long>();
            var resultFirst = new Dictionary<BattleAckBattleStateKey, long>();

            var disabledOpts = new BattleAckPlanOptions { IsZeroRenderOrHeadless = false, BarrierEnabled = false, AutoAckBattleResult = true };
            var state17Battle = MakeBattle(7001UL, BattleAckShimConstants.StateResultAcknowledge, 1,
                empires: new[] { Emp(0, true, false, true), Emp(1, true, false, false) });
            var disabledPlan = BattleAckShimPlanner.Plan("g1", "l1", new[] { state17Battle }, members, disabledOpts, 10_000, dedup, activeFirst, resultFirst);
            Assert(disabledPlan.Orders.Count == 0, "Disabled shim must emit zero orders.");

            var enabledOpts = new BattleAckPlanOptions { IsZeroRenderOrHeadless = true, BarrierEnabled = true, AutoAckBattleResult = true, AutoAckBattleResultDelayMs = 0 };
            foreach (int forbiddenState in new[]
            {
                BattleAckShimConstants.StateConfirmation,
                BattleAckShimConstants.StateDeployment,
                BattleAckShimConstants.StateResult,
                BattleAckShimConstants.StateCancelled,
                BattleAckShimConstants.StateFinished
            })
            {
                var b = MakeBattle(7002UL, forbiddenState, 2,
                    unstack: new[] { new KeyValuePair<int, bool>(0, false), new KeyValuePair<int, bool>(1, false) },
                    ordered: new[] { 0, 1 },
                    empires: new[] { Emp(0, true, false, true), Emp(1, true, false, false) },
                    orders: new[] { new BattleAckOrderSnapshot { UniqueId = 55UL, Status = 1, NeedAckBits = 1, HasAckBits = 0 } });
                var plan = BattleAckShimPlanner.Plan("g1", "l1", new[] { b }, members, enabledOpts, 10_000, dedup, activeFirst, resultFirst);
                Assert(plan.Orders.Count == 0, $"State {forbiddenState} must never emit shim orders, got {plan.Orders.Count}.");
            }
        });

        run("MR04-AckShim-2: Order 132 (Unstack) only fires at state 4, uses -1 when covered, and falls back per key when missing", () =>
        {
            var opts = new BattleAckPlanOptions { IsZeroRenderOrHeadless = true };
            var dedup = new Dictionary<BattleAckDedupKey, long>();
            var activeFirst = new Dictionary<BattleAckOrderKey, long>();
            var resultFirst = new Dictionary<BattleAckBattleStateKey, long>();

            // All ready -> zero orders.
            var allReady = MakeBattle(10UL, BattleAckShimConstants.StateUnstack, 0,
                unstack: new[] { new KeyValuePair<int, bool>(0, true), new KeyValuePair<int, bool>(1, true) },
                ordered: new[] { 0, 1 });
            Assert(BattleAckShimPlanner.Plan("g", "l", new[] { allReady }, null, opts, 1000, dedup, activeFirst, resultFirst).Orders.Count == 0,
                "Unstack with all empires ready must emit zero orders.");

            // Unready keys all covered by EmpiresOrdered -> single (-1) order.
            var covered = MakeBattle(11UL, BattleAckShimConstants.StateUnstack, 0,
                unstack: new[] { new KeyValuePair<int, bool>(0, false), new KeyValuePair<int, bool>(1, true), new KeyValuePair<int, bool>(2, false) },
                ordered: new[] { 0, 1, 2 });
            var pCovered = BattleAckShimPlanner.Plan("g", "l", new[] { covered }, null, opts, 1000, dedup, activeFirst, resultFirst);
            Assert(pCovered.Orders.Count == 1 && pCovered.Orders[0].OrderId == 132 && pCovered.Orders[0].EmpireIndex == -1,
                "Unstack covered by EmpiresOrdered must emit a single Order 132 with EmpireIndex=-1.");

            // Unready key 3 missing from EmpiresOrdered -> fallback per unready key, sorted ascending.
            var missing = MakeBattle(12UL, BattleAckShimConstants.StateUnstack, 0,
                unstack: new[] { new KeyValuePair<int, bool>(3, false), new KeyValuePair<int, bool>(1, false), new KeyValuePair<int, bool>(0, true) },
                ordered: new[] { 0, 1 });
            var pMissing = BattleAckShimPlanner.Plan("g", "l", new[] { missing }, null, opts, 1000, dedup, activeFirst, resultFirst);
            Assert(pMissing.Orders.Count == 2 &&
                   pMissing.Orders[0].OrderId == 132 && pMissing.Orders[0].EmpireIndex == 1 &&
                   pMissing.Orders[1].OrderId == 132 && pMissing.Orders[1].EmpireIndex == 3,
                "Unstack missing a key from EmpiresOrdered must emit sorted per-key Order 132 fallbacks.");
        });

        run("MR04-AckShim-3: Orders 134 (state 5) and 135 (state 7) ack every unacked human empire including non-participants", () =>
        {
            var opts = new BattleAckPlanOptions { IsZeroRenderOrHeadless = true };
            var dedup = new Dictionary<BattleAckDedupKey, long>();
            var activeFirst = new Dictionary<BattleAckOrderKey, long>();
            var resultFirst = new Dictionary<BattleAckBattleStateKey, long>();
            var empires = new[]
            {
                Emp(0, isHuman: true, hasAck: true, isParticipant: true),
                Emp(1, isHuman: true, hasAck: false, isParticipant: true),
                Emp(2, isHuman: false, hasAck: false, isParticipant: true),
                Emp(3, isHuman: true, hasAck: false, isParticipant: false)
            };

            var s5 = MakeBattle(20UL, BattleAckShimConstants.StateUnstackAcknowledge, 0, empires: empires);
            var p5 = BattleAckShimPlanner.Plan("g", "l", new[] { s5 }, null, opts, 1000, dedup, activeFirst, resultFirst);
            Assert(p5.Orders.Count == 2 &&
                   p5.Orders.All(o => o.OrderId == 134) &&
                   p5.Orders.Select(o => o.EmpireIndex).SequenceEqual(new[] { 1, 3 }),
                "State 5 must emit Order 134 only for unacked human empires (including non-participant E3).");

            var s7 = MakeBattle(21UL, BattleAckShimConstants.StateDeploymentAcknowledge, 0, empires: empires);
            var p7 = BattleAckShimPlanner.Plan("g", "l", new[] { s7 }, null, opts, 1000, dedup, activeFirst, resultFirst);
            Assert(p7.Orders.Count == 2 &&
                   p7.Orders.All(o => o.OrderId == 135) &&
                   p7.Orders.Select(o => o.EmpireIndex).SequenceEqual(new[] { 1, 3 }),
                "State 7 must emit Order 135 only for unacked human empires (including non-participant E3).");
        });

        run("MR04-AckShim-4: Order 153 waits >=250ms in {2,8,11}, fires immediately in 9 alongside 138, and flags stuck >5s", () =>
        {
            var opts = new BattleAckPlanOptions { IsZeroRenderOrHeadless = true, ActiveOrderWaitMs = 250, StuckOrderThresholdMs = 5000 };
            var members = new List<BattleAckSessionMemberSnapshot>
            {
                new() { NetworkId = 111UL, PlayerBits = 1 },
                new() { NetworkId = 222UL, PlayerBits = 2 },
                new() { NetworkId = 333UL, PlayerBits = 4 }
            };
            var orders = new[]
            {
                new BattleAckOrderSnapshot { UniqueId = 9001UL, Status = 1, NeedAckBits = 3, HasAckBits = 1 }, // needs bit 2 (member 222)
                new BattleAckOrderSnapshot { UniqueId = 9002UL, Status = 2, NeedAckBits = 7, HasAckBits = 0 }, // Terminating -> skip
                new BattleAckOrderSnapshot { UniqueId = 0UL, Status = 1, NeedAckBits = 7, HasAckBits = 0 }     // invalid uid -> skip
            };

            foreach (int delayedState in new[] { BattleAckShimConstants.StateSiege, BattleAckShimConstants.StateContenderRound, BattleAckShimConstants.StateWaitingStrike })
            {
                var dedup = new Dictionary<BattleAckDedupKey, long>();
                var activeFirst = new Dictionary<BattleAckOrderKey, long>();
                var resultFirst = new Dictionary<BattleAckBattleStateKey, long>();
                var b = MakeBattle(30UL, delayedState, 1, empires: new[] { Emp(0, true, false, true) }, orders: orders);

                var p0 = BattleAckShimPlanner.Plan("g", "l", new[] { b }, members, opts, 1000, dedup, activeFirst, resultFirst);
                Assert(p0.Orders.Count == 0 && p0.StuckOrderUniqueIds.Count == 0, $"State {delayedState} must wait at t=0.");

                var p249 = BattleAckShimPlanner.Plan("g", "l", new[] { b }, members, opts, 1249, dedup, activeFirst, resultFirst);
                Assert(p249.Orders.Count == 0, $"State {delayedState} must still wait at +249ms.");

                var p250 = BattleAckShimPlanner.Plan("g", "l", new[] { b }, members, opts, 1250, dedup, activeFirst, resultFirst);
                Assert(p250.Orders.Count == 1 &&
                       p250.Orders[0].OrderId == 153 &&
                       p250.Orders[0].BattleOrderUniqueId == 9001UL &&
                       p250.Orders[0].NetworkId == 222UL,
                    $"State {delayedState} must emit single Order 153 for member 222 at +250ms.");

                var p5999 = BattleAckShimPlanner.Plan("g", "l", new[] { b }, members, opts, 5999, dedup, activeFirst, resultFirst);
                Assert(p5999.StuckOrderUniqueIds.Count == 0, "Order under 5000ms must not be flagged stuck.");

                var p6000 = BattleAckShimPlanner.Plan("g", "l", new[] { b }, members, opts, 6000, dedup, activeFirst, resultFirst);
                Assert(p6000.StuckOrderUniqueIds.SequenceEqual(new[] { 9001UL }), "Order >=5000ms must be reported stuck.");
            }

            // State 9 emits Order 153 immediately (0ms wait) AND Order 138 (never 152!).
            var dedup9 = new Dictionary<BattleAckDedupKey, long>();
            var activeFirst9 = new Dictionary<BattleAckOrderKey, long>();
            var resultFirst9 = new Dictionary<BattleAckBattleStateKey, long>();
            var b9 = MakeBattle(31UL, BattleAckShimConstants.StateContenderRoundAcknowledge, 2,
                empires: new[] { Emp(0, true, false, true), Emp(1, true, true, true), Emp(2, true, false, false) },
                orders: orders);
            var p9 = BattleAckShimPlanner.Plan("g", "l", new[] { b9 }, members, opts, 5000, dedup9, activeFirst9, resultFirst9);
            Assert(p9.Orders.Count == 3 &&
                   p9.Orders.Any(o => o.OrderId == 153 && o.BattleOrderUniqueId == 9001UL && o.NetworkId == 222UL) &&
                   p9.Orders.Count(o => o.OrderId == 138) == 2 &&
                   p9.Orders.Where(o => o.OrderId == 138).Select(o => o.EmpireIndex).SequenceEqual(new[] { 0, 2 }) &&
                   p9.Orders.All(o => o.OrderId != 152 && o.OrderId != 154),
                "State 9 must emit 153 immediately plus 138 for unacked human seats, never 152/154.");
        });

        run("MR04-AckShim-5: Order 137 is locked strictly to state 17, always acks non-participants, and honors toggle + delay for participants", () =>
        {
            var dedup = new Dictionary<BattleAckDedupKey, long>();
            var activeFirst = new Dictionary<BattleAckOrderKey, long>();
            var resultFirst = new Dictionary<BattleAckBattleStateKey, long>();
            var empires = new[]
            {
                Emp(0, isHuman: true, hasAck: false, isParticipant: true),
                Emp(1, isHuman: true, hasAck: false, isParticipant: false),
                Emp(2, isHuman: false, hasAck: false, isParticipant: false)
            };

            // AutoAckBattleResult=false -> non-participant E1 MUST still ack immediately; participant E0 MUST NOT ack.
            var b17 = MakeBattle(40UL, BattleAckShimConstants.StateResultAcknowledge, 3, empires: empires);
            var offOpts = new BattleAckPlanOptions { IsZeroRenderOrHeadless = true, AutoAckBattleResult = false, AutoAckBattleResultDelayMs = 1500 };
            var pOff = BattleAckShimPlanner.Plan("g", "l", new[] { b17 }, null, offOpts, 10_000, dedup, activeFirst, resultFirst);
            Assert(pOff.Orders.Count == 1 && pOff.Orders[0].OrderId == 137 && pOff.Orders[0].EmpireIndex == 1,
                "Non-participant human seat must always ack at state 17 even when AutoAckBattleResult=false.");

            // AutoAckBattleResult=true with 1500ms delay -> participant E0 waits until +1500ms.
            var onOpts = new BattleAckPlanOptions { IsZeroRenderOrHeadless = true, AutoAckBattleResult = true, AutoAckBattleResultDelayMs = 1500 };
            var pBeforeDelay = BattleAckShimPlanner.Plan("g", "l", new[] { b17 }, null, onOpts, 11_499, dedup, activeFirst, resultFirst);
            Assert(pBeforeDelay.Orders.Count == 1 && pBeforeDelay.Orders[0].EmpireIndex == 1,
                "Participant E0 must wait for AutoAckBattleResultDelayMs before Order 137.");

            var pAtDelay = BattleAckShimPlanner.Plan("g", "l", new[] { b17 }, null, onOpts, 11_500, dedup, activeFirst, resultFirst);
            Assert(pAtDelay.Orders.Count == 2 && pAtDelay.Orders.All(o => o.OrderId == 137) &&
                   pAtDelay.Orders.Select(o => o.EmpireIndex).SequenceEqual(new[] { 0, 1 }),
                "Participant E0 must emit Order 137 once elapsed >= AutoAckBattleResultDelayMs.");

            // Confirm 137 never leaks into any other state (e.g., 3,4,5,6,7,8,9,11,16,18,19).
            foreach (int st in new[] { 3, 4, 5, 6, 7, 8, 9, 11, 16, 18, 19 })
            {
                var other = MakeBattle(41UL, st, 1, empires: empires);
                var pOther = BattleAckShimPlanner.Plan("g", "l", new[] { other }, null, onOpts, 20_000, new Dictionary<BattleAckDedupKey, long>(),
                    new Dictionary<BattleAckOrderKey, long>(), new Dictionary<BattleAckBattleStateKey, long>());
                Assert(pOther.Orders.All(o => o.OrderId != 137), $"Order 137 leaked into state {st}!");
            }
        });

        run("MR04-AckShim-6: dedup enforces 2000ms retry backoff and resets across game/load/round transitions", () =>
        {
            var opts = new BattleAckPlanOptions { IsZeroRenderOrHeadless = true, RetryBackoffMs = 2000 };
            var dedup = new Dictionary<BattleAckDedupKey, long>();
            var activeFirst = new Dictionary<BattleAckOrderKey, long>();
            var resultFirst = new Dictionary<BattleAckBattleStateKey, long>();
            var b = MakeBattle(50UL, BattleAckShimConstants.StateDeploymentAcknowledge, 1,
                empires: new[] { Emp(0, true, false, true) });

            var p1 = BattleAckShimPlanner.Plan("g1", "l1", new[] { b }, null, opts, 1000, dedup, activeFirst, resultFirst);
            Assert(p1.Orders.Count == 1, "Initial emit expected.");
            dedup[new BattleAckDedupKey("g1", "l1", 50UL, 7, 1, p1.Orders[0].DedupKey)] = 1000;

            Assert(BattleAckShimPlanner.Plan("g1", "l1", new[] { b }, null, opts, 2999, dedup, activeFirst, resultFirst).Orders.Count == 0,
                "Dedup must suppress retry before 2000ms backoff.");
            Assert(BattleAckShimPlanner.Plan("g1", "l1", new[] { b }, null, opts, 3000, dedup, activeFirst, resultFirst).Orders.Count == 1,
                "Dedup must allow retry at >=2000ms backoff.");
            Assert(BattleAckShimPlanner.Plan("g1", "l2", new[] { b }, null, opts, 1050, dedup, activeFirst, resultFirst).Orders.Count == 1,
                "Load change must bypass prior dedup key.");
            Assert(BattleAckShimPlanner.Plan("g2", "l1", new[] { b }, null, opts, 1050, dedup, activeFirst, resultFirst).Orders.Count == 1,
                "Game change must bypass prior dedup key.");
        });

        run("MR04-AckShim-7: ZeroRenderBattleAckShim source contract uses NetworkdId typo and never emits forbidden orders", () =>
        {
            string root = FindRepoRoot();
            string shim = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "ZeroRenderBattleAckShim.cs"));
            Assert(shim.Contains("NetworkdId = new NetworkIdentifier(", StringComparison.Ordinal) &&
                   shim.Contains("SandboxManager.PostOrder(", StringComparison.Ordinal) &&
                   shim.Contains("DefaultMinPumpIntervalMs", StringComparison.Ordinal) &&
                   shim.Contains("AutoAckBattleResult", StringComparison.Ordinal) &&
                   shim.Contains("StateResultAcknowledge", StringComparison.Ordinal),
                "ZeroRenderBattleAckShim.cs must wire exact IL typo NetworkdId, PostOrder, throttle, AutoAckBattleResult, and state-17 guard.");
            foreach (string forbidden in new[]
            {
                "new OrderBattleConfirmation",
                "new OrderBattleSetInstantResolve",
                "new OrderBattleEndDeployment",
                "new OrderBattleEndRound",
                "new OrderBattleUnitActionAcknowledge",
                "new OrderBattleUnitActionServerAcknowledge"
            })
            {
                Assert(!shim.Contains(forbidden, StringComparison.Ordinal), $"ZeroRenderBattleAckShim.cs must never construct {forbidden}.");
            }

            string http = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "BridgeHttpServer.cs"));
            string workers = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "BridgeHttpServer.Workers.cs"));
            Assert(http.Contains("BuildTurnBarrierStatusWithBattleAck()", StringComparison.Ordinal) &&
                   workers.Contains("ZeroRenderBattleAckShim.GetStats()", StringComparison.Ordinal) &&
                   File.ReadAllLines(Path.Combine(root, "src", "HumankindLLMBridge", "BridgeHttpServer.cs")).Length <= 975,
                "BridgeHttpServer must expose BattleAckShim stats on /api/v1/turn-barrier/status while staying <= 975L.");
        });

        run("MR04-TradeTheft-1: ActiveTradeTheftDto.ArmyGuid binds directly, rejects wrong army at same tile and corrupt 0, preserves legacy null", () =>
        {
            EmpireCompleteHumanView MakeTheftView(int frame, string armyState, params ActiveTradeTheftDto[] thefts)
            {
                var v = BuildMinimalView(seat: 1, turn: 120, frame: frame);
                v.Military.OwnArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = 501UL,
                    OwnerEmpireIndex = 1,
                    TileIndex = 12,
                    Column = 12,
                    Row = 0,
                    State = armyState,
                    UnitsTotalCount = 1,
                    Units = new List<UnitCompleteState> { new() { UnitGuid = 601UL, DefinitionName = "Unit_Spy" } }
                });
                v.Military.ActiveTradeThefts.AddRange(thefts);
                return v;
            }

            // Direct match -> count == 1.
            var matched = MakeTheftView(101, "StealingTrade", new ActiveTradeTheftDto
            {
                AllocationVerified = true, ArmyGuid = 501UL, StealerEmpireIndex = 1, TileIndex = 12, IsStealing = true
            });
            Assert(SimulationOrderToolHandler.CountActiveTradeTheft(matched, 1, 501UL, 12) == 1,
                "Matching ArmyGuid must yield count 1.");

            // Wrong army GUID at same tile -> count == 0 (never matches unrelated army!).
            var wrongArmy = MakeTheftView(101, "StealingTrade", new ActiveTradeTheftDto
            {
                AllocationVerified = true, ArmyGuid = 999UL, StealerEmpireIndex = 1, TileIndex = 12, IsStealing = true
            });
            Assert(SimulationOrderToolHandler.CountActiveTradeTheft(wrongArmy, 1, 501UL, 12) == 0,
                "Wrong ArmyGuid at same tile must return 0.");

            // Corrupt ArmyGuid == 0UL -> null (fail closed; no -1 sentinel).
            var corrupt = MakeTheftView(101, "StealingTrade", new ActiveTradeTheftDto
            {
                AllocationVerified = true, ArmyGuid = 0UL, StealerEmpireIndex = 1, TileIndex = 12, IsStealing = true
            });
            Assert(SimulationOrderToolHandler.CountActiveTradeTheft(corrupt, 1, 501UL, 12) == null,
                "Corrupt ArmyGuid=0 must fail closed (null).");

            // Legacy null ArmyGuid: unique occupancy -> 1; wrong/duplicate occupancy -> null.
            var legacyOk = MakeTheftView(101, "StealingTrade", new ActiveTradeTheftDto
            {
                AllocationVerified = true, ArmyGuid = null, StealerEmpireIndex = 1, TileIndex = 12, IsStealing = true
            });
            Assert(SimulationOrderToolHandler.CountActiveTradeTheft(legacyOk, 1, 501UL, 12) == 1,
                "Legacy null ArmyGuid with unique occupancy must remain compatible.");
            legacyOk.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 502UL, OwnerEmpireIndex = 1, TileIndex = 12, State = "Idle", UnitsTotalCount = 0
            });
            Assert(SimulationOrderToolHandler.CountActiveTradeTheft(legacyOk, 1, 501UL, 12) == null,
                "Legacy null ArmyGuid with ambiguous tile occupancy must fail closed (null).");

            // End-to-end verifier: start with wrong ArmyGuid must remain PendingOrUnverified; matching ArmyGuid is Applied.
            var before = MakeTheftView(100, "Idle");
            var cmd = new GameActionCommandDto
            {
                ActionId = "st-1",
                ActionType = "steal_trade",
                Parameters = new Dictionary<string, string> { { "armyGuid", "501" }, { "tileIndex", "12" }, { "stop", "false" } }
            };
            var ticket = new GameActionResultDto
            {
                ActionId = "st-1",
                ActionType = "steal_trade",
                OrderType = "OrderStealTrade",
                Succeeded = true,
                OrderResponse = "Valid",
                PostOrderResponse = "Valid"
            };
            var rWrong = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, wrongArmy);
            Assert(rWrong.Outcome == OrderOutcomeKind.PendingOrUnverified, "Wrong ArmyGuid at same tile must never verify Applied.");
            var rMatch = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, matched);
            Assert(rMatch.Outcome == OrderOutcomeKind.Applied, "Matching ArmyGuid must verify Applied.");

            // Bridge extractor populates ArmyGuid from world.Tiles[row.TileIndex].Army.
            string cp = File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "HumankindLLMBridge", "Extractors", "MilitaryAndCombatExtractor.CombatProps.cs"));
            Assert(cp.Contains("ArmyGuid=armyGuid", StringComparison.Ordinal) &&
                   cp.Contains("world.Tiles[row.TileIndex].Army", StringComparison.Ordinal),
                "ExtractOwnTradeThefts must populate ActiveTradeTheftDto.ArmyGuid from verified tile army.");
        });

        run("MR04-AirLabel-1: MilitaryNativeBreakdownPanel uses AirportSpawnSites wording and distinguishes native slots vs built districts", () =>
        {
            var v4 = BuildAirView(cityCount: 4);
            string hoisted = EnginePanelInspector.InspectPanel(v4, "military", "air");
            Assert(hoisted.Contains("AirportSpawnSites (0)", StringComparison.Ordinal) &&
                   !hoisted.Contains("| Airports (", StringComparison.Ordinal) &&
                   hoisted.Contains("native `AirFields` spawn-slot registrations only", StringComparison.Ordinal) &&
                   hoisted.Contains("Extension_Base_Airport", StringComparison.Ordinal),
                $"Hoisted military:air header must use AirportSpawnSites (0) and explain native vs built districts:\n{hoisted}");

            var v2 = BuildAirView(cityCount: 2);
            string inline = EnginePanelInspector.InspectPanel(v2, "military", "air");
            Assert(inline.Contains("AirportSpawnSites (0)", StringComparison.Ordinal) &&
                   !inline.Contains("| Airports (", StringComparison.Ordinal) &&
                   inline.Contains("AirportSpawnSites counts native AirFields spawn-slot registrations only", StringComparison.Ordinal),
                $"Inline military:air header must use AirportSpawnSites (0) and explain native vs built districts:\n{inline}");
        });

        run("MR04-Split-1: Contracts split files stay <= 550 lines, clean of PlayerScope/LocalEmpire, and expose ArmyGuid", () =>
        {
            string root = FindRepoRoot();
            string[] splitFiles =
            {
                "src/HumankindArena.Contracts/MilitaryAndDiplomacyModels.cs",
                "src/HumankindArena.Contracts/MilitaryCombatModels.cs",
                "src/HumankindArena.Contracts/DiplomacyAndEspionageModels.cs",
                "src/HumankindArena.Contracts/BattleAckShimModels.cs"
            };
            foreach (string rel in splitFiles)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing split file: {rel}");
                string[] lines = File.ReadAllLines(full);
                Assert(lines.Length > 0 && lines.Length <= 550, $"{rel} has {lines.Length} lines (must be <= 550).");
                string text = string.Join("\n", lines);
                Assert(!text.Contains("PlayerScope", StringComparison.Ordinal) &&
                       !text.Contains("LocalEmpire", StringComparison.Ordinal) &&
                       !text.Contains("EffectMapper", StringComparison.Ordinal),
                    $"{rel} must stay free of PlayerScope/LocalEmpire/EffectMapper.");
            }
            var prop = typeof(ActiveTradeTheftDto).GetProperty(nameof(ActiveTradeTheftDto.ArmyGuid));
            Assert(prop != null && prop.PropertyType == typeof(ulong?), "ActiveTradeTheftDto.ArmyGuid must be ulong?.");
            var shimProp = typeof(TurnBarrierStatusWithBattleAckDto).GetProperty(nameof(TurnBarrierStatusWithBattleAckDto.BattleAckShim));
            Assert(shimProp != null && shimProp.PropertyType == typeof(BattleAckShimStatsDto),
                "TurnBarrierStatusWithBattleAckDto.BattleAckShim must be BattleAckShimStatsDto.");
        });
    }

    private static BattleAckEmpireSnapshot Emp(int idx, bool isHuman, bool hasAck, bool isParticipant) => new()
    {
        EmpireIndex = idx,
        IsControlledByHuman = isHuman,
        HasAcknowledged = hasAck,
        IsParticipant = isParticipant
    };

    private static BattleAckBattleSnapshot MakeBattle(
        ulong guid,
        int state,
        int round,
        IEnumerable<KeyValuePair<int, bool>>? unstack = null,
        IEnumerable<int>? ordered = null,
        IEnumerable<BattleAckEmpireSnapshot>? empires = null,
        IEnumerable<BattleAckOrderSnapshot>? orders = null)
    {
        var b = new BattleAckBattleSnapshot { BattleGuid = guid, BattleState = state, CurrentRound = round };
        if (unstack != null) b.UnstackReadyByEmpire.AddRange(unstack);
        if (ordered != null) foreach (int idx in ordered) b.EmpiresOrdered.Add(idx);
        if (empires != null) b.MajorEmpires.AddRange(empires);
        if (orders != null) b.OngoingOrders.AddRange(orders);
        return b;
    }

    private static EmpireCompleteHumanView BuildMinimalView(int seat, int turn, int frame) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            BridgeVersion = ArenaRelease.Current,
            GameId = "mr04-game",
            LoadId = "mr04-load",
            SandboxFrame = frame,
            Turn = turn,
            WorldWidth = 100,
            WorldHeight = 50,
            EmpireIndex = seat,
            NumberOfMajorEmpires = 4,
            IsAlive = true,
            EmpireName = $"Empire{seat}",
            KnownFameStandings = new List<FameStandingDto> { new() { EmpireIndex = seat, IsSelf = true, IsAlive = true } }
        },
        Military = new MilitaryCompleteState(),
        Economy = new EconomyAndResourcesState(),
        Diplomacy = new DiplomacyCompleteState(),
        EraAndCulture = new EraAndCultureState(),
        Settlements = new List<SettlementCompleteState>(),
        Map = new MapVisionState
        {
            HexTilesIncluded = true,
            TotalWorldTiles = 5000,
            ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 12, Column = 12, Row = 0, TerrainType = "Plain", VisibilityState = "LiveVisible" }
            }
        }
    };

    private static EmpireCompleteHumanView BuildAirView(int cityCount)
    {
        var v = BuildMinimalView(seat: 0, turn: 356, frame: 900);
        int aeroTile = 10 * 100 + 12;
        int extraPortTile = 15 * 100 + 25;
        v.Military.AirportTileIndices.Add(aeroTile);
        for (int i = 0; i < cityCount; i++)
        {
            var districts = new List<DistrictCompleteState>();
            if (i == 0)
                districts.Add(new DistrictCompleteState { DistrictGuid = 50001UL, DefinitionName = "Extension_Base_Airfield", TileIndex = aeroTile, Status = "Normal" });
            if (i == 1)
                districts.Add(new DistrictCompleteState { DistrictGuid = 50002UL, DefinitionName = "Extension_Base_Airport", TileIndex = extraPortTile, Status = "Normal" });
            v.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = (ulong)(1000 + i),
                Name = $"City{i}",
                Status = "City",
                Districts = districts,
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new() { DefinitionName = "AirUnit_Era6_Common_JetFighter", Category = "AirUnit", IsPositionable = false, IsAvailable = false, FailureFlags = "NoAirSpawnPointAvailable" }
                }
            });
        }
        return v;
    }

    private static string FindRepoRoot()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
                    return dir.FullName;
                dir = dir.Parent;
            }
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
