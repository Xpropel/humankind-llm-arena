using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    internal static partial class ZeroRenderBattleAckShim
    {
        internal struct Order153TelemetryKey : IEquatable<Order153TelemetryKey>
        {
            public readonly ulong BattleGuid;
            public readonly ulong OrderUid;
            public readonly int BattleState;
            public readonly int CurrentRound;

            public Order153TelemetryKey(ulong battleGuid, ulong orderUid, int battleState, int currentRound)
            {
                BattleGuid = battleGuid;
                OrderUid = orderUid;
                BattleState = battleState;
                CurrentRound = currentRound;
            }

            public bool Equals(Order153TelemetryKey other)
            {
                return BattleGuid == other.BattleGuid &&
                    OrderUid == other.OrderUid &&
                    BattleState == other.BattleState &&
                    CurrentRound == other.CurrentRound;
            }

            public override bool Equals(object obj)
            {
                return obj is Order153TelemetryKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = 17;
                    hash = hash * 31 + BattleGuid.GetHashCode();
                    hash = hash * 31 + OrderUid.GetHashCode();
                    hash = hash * 31 + BattleState;
                    hash = hash * 31 + CurrentRound;
                    return hash;
                }
            }
        }

        internal sealed class Order153TelemetryEntry
        {
            public ulong BattleGuid;
            public ulong OrderUid;
            public int BattleState;
            public int CurrentRound;
            public long FirstPostUtcMs;
            public long LastPostUtcMs;
            public int InitialPosts;
            public int RetryPosts;
            public long LastIntervalMs;
            public long MaxIntervalMs;
        }

        private const int MaxOrder153TelemetryEntries = 512;
        private static readonly Dictionary<Order153TelemetryKey, Order153TelemetryEntry> Order153TelemetryMap =
            new Dictionary<Order153TelemetryKey, Order153TelemetryEntry>();
        private static readonly Queue<Order153TelemetryKey> Order153TelemetryOrder =
            new Queue<Order153TelemetryKey>();

        private static void ResetOrder153Telemetry()
        {
            lock (StatsLock)
            {
                Order153TelemetryMap.Clear();
                Order153TelemetryOrder.Clear();
                Order137Initiators.Clear();
            }
        }

        private static void RecordOrder153Telemetry(BattleAckPlannedOrder item, long nowUtcMs, bool isRetry)
        {
            if (item == null || item.BattleGuid == 0UL || item.BattleOrderUniqueId == 0UL)
                return;

            var key = new Order153TelemetryKey(
                item.BattleGuid, item.BattleOrderUniqueId, item.BattleState, item.CurrentRound);

            lock (StatsLock)
            {
                Order153TelemetryEntry entry;
                if (!Order153TelemetryMap.TryGetValue(key, out entry))
                {
                    while (Order153TelemetryMap.Count >= MaxOrder153TelemetryEntries && Order153TelemetryOrder.Count > 0)
                    {
                        Order153TelemetryKey oldest = Order153TelemetryOrder.Dequeue();
                        Order153TelemetryMap.Remove(oldest);
                    }
                    entry = new Order153TelemetryEntry
                    {
                        BattleGuid = item.BattleGuid,
                        OrderUid = item.BattleOrderUniqueId,
                        BattleState = item.BattleState,
                        CurrentRound = item.CurrentRound,
                        FirstPostUtcMs = nowUtcMs,
                        LastPostUtcMs = nowUtcMs
                    };
                    Order153TelemetryMap[key] = entry;
                    Order153TelemetryOrder.Enqueue(key);
                }
                else
                {
                    long interval = nowUtcMs >= entry.LastPostUtcMs ? nowUtcMs - entry.LastPostUtcMs : 0L;
                    entry.LastIntervalMs = interval;
                    if (interval > entry.MaxIntervalMs)
                        entry.MaxIntervalMs = interval;
                    entry.LastPostUtcMs = nowUtcMs;
                }

                if (isRetry) entry.RetryPosts++;
                else entry.InitialPosts++;
            }
        }

        internal static string FormatOrder153TelemetrySummary(BattleAckPlannedOrder item)
        {
            if (item == null || item.BattleGuid == 0UL || item.BattleOrderUniqueId == 0UL)
                return string.Empty;
            var key = new Order153TelemetryKey(
                item.BattleGuid, item.BattleOrderUniqueId, item.BattleState, item.CurrentRound);
            lock (StatsLock)
            {
                Order153TelemetryEntry entry;
                if (!Order153TelemetryMap.TryGetValue(key, out entry))
                    return string.Empty;
                long elapsedMs = entry.LastPostUtcMs >= entry.FirstPostUtcMs ? entry.LastPostUtcMs - entry.FirstPostUtcMs : 0L;
                return "firstPostUtcMs=" + entry.FirstPostUtcMs +
                    " initialPosts=" + entry.InitialPosts +
                    " retryPosts=" + entry.RetryPosts +
                    " lastIntervalMs=" + entry.LastIntervalMs +
                    " maxIntervalMs=" + entry.MaxIntervalMs +
                    " elapsedMs=" + elapsedMs +
                    " " + FormatOrder153BattleSummaryLocked(item.BattleGuid);
            }
        }

        internal static List<Order153TelemetryEntry> GetOrder153TelemetrySnapshot()
        {
            lock (StatsLock)
            {
                var copy = new List<Order153TelemetryEntry>(Order153TelemetryMap.Count);
                foreach (Order153TelemetryEntry e in Order153TelemetryMap.Values)
                {
                    copy.Add(new Order153TelemetryEntry
                    {
                        BattleGuid = e.BattleGuid,
                        OrderUid = e.OrderUid,
                        BattleState = e.BattleState,
                        CurrentRound = e.CurrentRound,
                        FirstPostUtcMs = e.FirstPostUtcMs,
                        LastPostUtcMs = e.LastPostUtcMs,
                        InitialPosts = e.InitialPosts,
                        RetryPosts = e.RetryPosts,
                        LastIntervalMs = e.LastIntervalMs,
                        MaxIntervalMs = e.MaxIntervalMs
                    });
                }
                return copy;
            }
        }
    }
}
