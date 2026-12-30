using System;
using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    /// <summary>
    /// Pure, engine-independent state-machine gate planner for <c>ZeroRenderBattleAckShim</c>.
    /// Emits strictly the 6 IL-verified synchronization orders (132, 134, 135, 137, 138, 153)
    /// and can never emit player-decision orders or 152/154.
    /// </summary>
    public static class BattleAckShimPlanner
    {
        public static BattleAckPlanResult Plan(
            string gameId,
            string loadId,
            IList<BattleAckBattleSnapshot> battles,
            IList<BattleAckSessionMemberSnapshot> sessionMembers,
            BattleAckPlanOptions options,
            long nowUtcMs,
            IDictionary<BattleAckDedupKey, long> dedupLastPostedMs,
            IDictionary<BattleAckOrderKey, long> orderFirstSeenActiveMs,
            IDictionary<BattleAckBattleStateKey, long> resultFirstSeenMs)
        {
            var result = new BattleAckPlanResult();
            if (options == null || (!options.IsZeroRenderOrHeadless && !options.BarrierEnabled) || battles == null)
                return result;

            int retryBackoffMs = options.RetryBackoffMs > 0 ? options.RetryBackoffMs : 0;
            int activeOrderWaitMs = options.ActiveOrderWaitMs > 0 ? options.ActiveOrderWaitMs : 0;
            int stuckThresholdMs = options.StuckOrderThresholdMs > 0 ? options.StuckOrderThresholdMs : BattleAckShimConstants.DefaultStuckOrderThresholdMs;
            int resultDelayMs = options.AutoAckBattleResultDelayMs > 0 ? options.AutoAckBattleResultDelayMs : 0;
            var stuckSeen = new HashSet<ulong>();

            for (int b = 0; b < battles.Count; b++)
            {
                BattleAckBattleSnapshot battle = battles[b];
                if (battle == null || battle.BattleGuid == 0UL)
                    continue;

                int state = battle.BattleState;
                // Strictly refuse states where only player decisions or terminal handling belong.
                if (state == BattleAckShimConstants.StateConfirmation ||
                    state == BattleAckShimConstants.StateDeployment ||
                    state == BattleAckShimConstants.StateResult ||
                    state == BattleAckShimConstants.StateCancelled ||
                    state == BattleAckShimConstants.StateFinished)
                    continue;

                if (state == BattleAckShimConstants.StateUnstack)
                {
                    PlanEndUnstack(gameId, loadId, battle, nowUtcMs, retryBackoffMs, dedupLastPostedMs, result.Orders);
                    continue;
                }
                if (state == BattleAckShimConstants.StateUnstackAcknowledge)
                {
                    PlanEmpireAck(gameId, loadId, battle, BattleAckShimConstants.OrderIdUnstackAck, "ack134:", nowUtcMs, retryBackoffMs, dedupLastPostedMs, result.Orders);
                    continue;
                }
                if (state == BattleAckShimConstants.StateDeploymentAcknowledge)
                {
                    PlanEmpireAck(gameId, loadId, battle, BattleAckShimConstants.OrderIdDeploymentAck, "ack135:", nowUtcMs, retryBackoffMs, dedupLastPostedMs, result.Orders);
                    continue;
                }
                if (state == BattleAckShimConstants.StateSiege ||
                    state == BattleAckShimConstants.StateContenderRound ||
                    state == BattleAckShimConstants.StateContenderRoundAcknowledge ||
                    state == BattleAckShimConstants.StateWaitingStrike)
                {
                    int requiredWaitMs = state == BattleAckShimConstants.StateContenderRoundAcknowledge ? 0 : activeOrderWaitMs;
                    PlanClientOrderAcks(
                        gameId, loadId, battle, sessionMembers, nowUtcMs,
                        requiredWaitMs, stuckThresholdMs, retryBackoffMs,
                        dedupLastPostedMs, orderFirstSeenActiveMs,
                        result.ActiveOrderKeys, result.StuckOrderUniqueIds, stuckSeen, result.Orders);

                    if (state == BattleAckShimConstants.StateContenderRoundAcknowledge)
                        PlanEmpireAck(gameId, loadId, battle, BattleAckShimConstants.OrderIdRoundAck, "ack138:", nowUtcMs, retryBackoffMs, dedupLastPostedMs, result.Orders);
                    continue;
                }

                // OrderBattleResultAcknowledge (137): STRICTLY state == 17 (ResultAcknowledge).
                // Engine validator bug permits anything != 19; this guard enforces == 17 unconditionally.
                if (state == BattleAckShimConstants.StateResultAcknowledge)
                {
                    var stateKey = new BattleAckBattleStateKey(battle.BattleGuid, state, battle.CurrentRound);
                    result.ActiveResultStateKeys.Add(stateKey);
                    long firstSeenMs = nowUtcMs;
                    if (resultFirstSeenMs != null && !resultFirstSeenMs.TryGetValue(stateKey, out firstSeenMs))
                    {
                        firstSeenMs = nowUtcMs;
                        resultFirstSeenMs[stateKey] = firstSeenMs;
                    }
                    long elapsedMs = nowUtcMs >= firstSeenMs ? nowUtcMs - firstSeenMs : 0L;
                    if (battle.MajorEmpires == null)
                        continue;

                    for (int e = 0; e < battle.MajorEmpires.Count; e++)
                    {
                        BattleAckEmpireSnapshot emp = battle.MajorEmpires[e];
                        if (emp == null || emp.EmpireIndex < 0 || !emp.IsControlledByHuman || emp.HasAcknowledged)
                            continue;
                        // Non-participant human seats cannot see the battle UI: always ack immediately.
                        if (emp.IsParticipant && (!options.AutoAckBattleResult || elapsedMs < resultDelayMs))
                            continue;

                        string key = "ack137:" + emp.EmpireIndex;
                        if (ShouldEmit(gameId, loadId, battle.BattleGuid, state, battle.CurrentRound, key, nowUtcMs, retryBackoffMs, dedupLastPostedMs))
                        {
                            result.Orders.Add(new BattleAckPlannedOrder
                            {
                                OrderId = BattleAckShimConstants.OrderIdResultAck,
                                BattleGuid = battle.BattleGuid,
                                EmpireIndex = emp.EmpireIndex,
                                BattleState = state,
                                CurrentRound = battle.CurrentRound,
                                DedupKey = key
                            });
                        }
                    }
                }
            }

            return result;
        }

        private static void PlanEndUnstack(
            string gameId, string loadId, BattleAckBattleSnapshot battle, long nowUtcMs, int retryBackoffMs,
            IDictionary<BattleAckDedupKey, long> dedupLastPostedMs, List<BattleAckPlannedOrder> output)
        {
            if (battle.UnstackReadyByEmpire == null || battle.UnstackReadyByEmpire.Count == 0)
                return;

            var unreadyKeys = new List<int>();
            var seen = new HashSet<int>();
            for (int i = 0; i < battle.UnstackReadyByEmpire.Count; i++)
            {
                KeyValuePair<int, bool> kv = battle.UnstackReadyByEmpire[i];
                if (!kv.Value && seen.Add(kv.Key))
                    unreadyKeys.Add(kv.Key);
            }
            if (unreadyKeys.Count == 0)
                return;

            bool allCovered = battle.EmpiresOrdered != null && battle.EmpiresOrdered.Count > 0;
            if (allCovered)
            {
                for (int i = 0; i < unreadyKeys.Count; i++)
                {
                    if (!battle.EmpiresOrdered.Contains(unreadyKeys[i])) { allCovered = false; break; }
                }
            }
            if (allCovered)
            {
                const string allKey = "unstack:-1";
                if (ShouldEmit(gameId, loadId, battle.BattleGuid, battle.BattleState, battle.CurrentRound, allKey, nowUtcMs, retryBackoffMs, dedupLastPostedMs))
                {
                    output.Add(new BattleAckPlannedOrder
                    {
                        OrderId = BattleAckShimConstants.OrderIdEndUnstack,
                        BattleGuid = battle.BattleGuid,
                        EmpireIndex = -1,
                        BattleState = battle.BattleState,
                        CurrentRound = battle.CurrentRound,
                        DedupKey = allKey
                    });
                }
                return;
            }

            unreadyKeys.Sort();
            for (int i = 0; i < unreadyKeys.Count; i++)
            {
                int empireIdx = unreadyKeys[i];
                string key = "unstack:" + empireIdx;
                if (ShouldEmit(gameId, loadId, battle.BattleGuid, battle.BattleState, battle.CurrentRound, key, nowUtcMs, retryBackoffMs, dedupLastPostedMs))
                {
                    output.Add(new BattleAckPlannedOrder
                    {
                        OrderId = BattleAckShimConstants.OrderIdEndUnstack,
                        BattleGuid = battle.BattleGuid,
                        EmpireIndex = empireIdx,
                        BattleState = battle.BattleState,
                        CurrentRound = battle.CurrentRound,
                        DedupKey = key
                    });
                }
            }
        }

        private static void PlanEmpireAck(
            string gameId, string loadId, BattleAckBattleSnapshot battle, int orderId, string keyPrefix,
            long nowUtcMs, int retryBackoffMs, IDictionary<BattleAckDedupKey, long> dedupLastPostedMs,
            List<BattleAckPlannedOrder> output)
        {
            if (battle.MajorEmpires == null)
                return;
            for (int i = 0; i < battle.MajorEmpires.Count; i++)
            {
                BattleAckEmpireSnapshot emp = battle.MajorEmpires[i];
                if (emp == null || emp.EmpireIndex < 0 || !emp.IsControlledByHuman || emp.HasAcknowledged)
                    continue;
                string key = keyPrefix + emp.EmpireIndex;
                if (ShouldEmit(gameId, loadId, battle.BattleGuid, battle.BattleState, battle.CurrentRound, key, nowUtcMs, retryBackoffMs, dedupLastPostedMs))
                {
                    output.Add(new BattleAckPlannedOrder
                    {
                        OrderId = orderId,
                        BattleGuid = battle.BattleGuid,
                        EmpireIndex = emp.EmpireIndex,
                        BattleState = battle.BattleState,
                        CurrentRound = battle.CurrentRound,
                        DedupKey = key
                    });
                }
            }
        }

        private static void PlanClientOrderAcks(
            string gameId, string loadId, BattleAckBattleSnapshot battle,
            IList<BattleAckSessionMemberSnapshot> sessionMembers, long nowUtcMs,
            int requiredWaitMs, int stuckThresholdMs, int retryBackoffMs,
            IDictionary<BattleAckDedupKey, long> dedupLastPostedMs,
            IDictionary<BattleAckOrderKey, long> orderFirstSeenActiveMs,
            HashSet<BattleAckOrderKey> activeOrderKeys, List<ulong> stuckOrders, HashSet<ulong> stuckSeen,
            List<BattleAckPlannedOrder> output)
        {
            if (battle.OngoingOrders == null || battle.OngoingOrders.Count == 0)
                return;
            for (int i = 0; i < battle.OngoingOrders.Count; i++)
            {
                BattleAckOrderSnapshot ord = battle.OngoingOrders[i];
                if (ord == null || ord.Status != BattleAckShimConstants.OrderStatusActive || ord.UniqueId == 0UL)
                    continue;
                var orderKey = new BattleAckOrderKey(battle.BattleGuid, ord.UniqueId);
                activeOrderKeys.Add(orderKey);

                long firstSeenMs = nowUtcMs;
                if (orderFirstSeenActiveMs != null && !orderFirstSeenActiveMs.TryGetValue(orderKey, out firstSeenMs))
                {
                    firstSeenMs = nowUtcMs;
                    orderFirstSeenActiveMs[orderKey] = firstSeenMs;
                }
                long elapsedMs = nowUtcMs >= firstSeenMs ? nowUtcMs - firstSeenMs : 0L;
                if (elapsedMs >= stuckThresholdMs && stuckSeen.Add(ord.UniqueId))
                    stuckOrders.Add(ord.UniqueId);
                if (elapsedMs < requiredWaitMs || sessionMembers == null || sessionMembers.Count == 0)
                    continue;

                for (int m = 0; m < sessionMembers.Count; m++)
                {
                    BattleAckSessionMemberSnapshot member = sessionMembers[m];
                    if (member == null || member.PlayerBits == 0 ||
                        (ord.NeedAckBits & member.PlayerBits) == 0 ||
                        (ord.HasAckBits & member.PlayerBits) != 0)
                        continue;

                    string key = "cack153:" + ord.UniqueId + ":" + member.NetworkId;
                    if (ShouldEmit(gameId, loadId, battle.BattleGuid, battle.BattleState, battle.CurrentRound, key, nowUtcMs, retryBackoffMs, dedupLastPostedMs))
                    {
                        output.Add(new BattleAckPlannedOrder
                        {
                            OrderId = BattleAckShimConstants.OrderIdUnitActionClientAck,
                            BattleGuid = battle.BattleGuid,
                            EmpireIndex = -1,
                            BattleOrderUniqueId = ord.UniqueId,
                            NetworkId = member.NetworkId,
                            BattleState = battle.BattleState,
                            CurrentRound = battle.CurrentRound,
                            DedupKey = key
                        });
                    }
                }
            }
        }

        private static bool ShouldEmit(
            string gameId, string loadId, ulong battleGuid, int battleState, int currentRound,
            string key, long nowUtcMs, int retryBackoffMs, IDictionary<BattleAckDedupKey, long> dedupLastPostedMs)
        {
            if (dedupLastPostedMs == null || retryBackoffMs <= 0)
                return true;
            var dedupKey = new BattleAckDedupKey(gameId, loadId, battleGuid, battleState, currentRound, key);
            if (!dedupLastPostedMs.TryGetValue(dedupKey, out long lastPostedMs))
                return true;
            return nowUtcMs >= lastPostedMs && (nowUtcMs - lastPostedMs) >= retryBackoffMs;
        }
    }
}
