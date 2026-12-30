using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    internal static partial class ZeroRenderBattleAckShim
    {
        internal sealed class Order153BattleSummary
        {
            public ulong BattleGuid;
            public int UniqueOrders;
            public int EntryCount;
            public int InitialPosts;
            public int RetryPosts;
            public int TotalPosts;
            public int WarnedOrders;
            public double RetryRatePer100;
            public long MaxIntervalMs;
            public long MaxElapsedMs;
        }

        internal static Order153BattleSummary ComputeOrder153BattleSummary(
            IEnumerable<Order153TelemetryEntry> entries, ulong battleGuid)
        {
            var summary = new Order153BattleSummary { BattleGuid = battleGuid };
            if (entries == null || battleGuid == 0UL)
                return summary;

            var uniqueUids = new HashSet<ulong>();
            var retriesByUid = new Dictionary<ulong, int>();
            foreach (Order153TelemetryEntry e in entries)
            {
                if (e == null || e.BattleGuid != battleGuid)
                    continue;
                summary.EntryCount++;
                summary.InitialPosts += e.InitialPosts;
                summary.RetryPosts += e.RetryPosts;
                if (e.MaxIntervalMs > summary.MaxIntervalMs)
                    summary.MaxIntervalMs = e.MaxIntervalMs;
                long elapsed = e.LastPostUtcMs >= e.FirstPostUtcMs ? e.LastPostUtcMs - e.FirstPostUtcMs : 0L;
                if (elapsed > summary.MaxElapsedMs)
                    summary.MaxElapsedMs = elapsed;
                if (e.OrderUid != 0UL)
                {
                    uniqueUids.Add(e.OrderUid);
                    int prevRetries;
                    retriesByUid.TryGetValue(e.OrderUid, out prevRetries);
                    retriesByUid[e.OrderUid] = prevRetries + e.RetryPosts;
                }
            }

            summary.UniqueOrders = uniqueUids.Count;
            summary.TotalPosts = summary.InitialPosts + summary.RetryPosts;
            foreach (int uidRetries in retriesByUid.Values)
            {
                if (uidRetries >= BattleAckOrder153Tracker.RetryWarningThreshold)
                    summary.WarnedOrders++;
            }
            if (summary.TotalPosts > 0)
                summary.RetryRatePer100 = Math.Round((summary.RetryPosts * 100.0) / summary.TotalPosts, 1, MidpointRounding.AwayFromZero);
            return summary;
        }

        internal static int TryGetActiveOrder153Count()
        {
            bool entered = false;
            try
            {
                Monitor.TryEnter(StateLock, 0, ref entered);
                return entered ? OrderFirstSeenActiveMs.Count : -1;
            }
            finally
            {
                if (entered) Monitor.Exit(StateLock);
            }
        }

        internal static string FormatOrder137ContextSuffix(
            BattleAckPlannedOrder item, List<BattleAckBattleSnapshot> battles, BattleAckPlanOptions options)
        {
            if (item == null || item.OrderId != BattleAckShimConstants.OrderIdResultAck) return string.Empty;
            bool isContender = false;
            var contenders = new List<string>();
            for (int i = 0; battles != null && i < battles.Count; i++)
            {
                BattleAckBattleSnapshot b = battles[i];
                if (b == null || b.BattleGuid != item.BattleGuid || b.MajorEmpires == null) continue;
                for (int j = 0; j < b.MajorEmpires.Count; j++)
                {
                    BattleAckEmpireSnapshot e = b.MajorEmpires[j];
                    if (e == null || !e.IsParticipant) continue;
                    contenders.Add(e.EmpireIndex.ToString(CultureInfo.InvariantCulture));
                    if (e.EmpireIndex == item.EmpireIndex) isContender = true;
                }
                break;
            }
            string reason = options != null && options.IsZeroRenderOrHeadless && item.BattleState == BattleAckShimConstants.StateResultAcknowledge
                ? "ZeroRenderClientState17Sync" : "BattleAckShimState17Sync";
            return " desktopSlot=" + item.EmpireIndex.ToString(CultureInfo.InvariantCulture) +
                " contenderEmpires=[" + string.Join(",", contenders.ToArray()) + "]" +
                " isContender=" + (isContender ? "true" : "false") + " syncReason=\"" + reason + "\"";
        }

        internal static Order153BattleSummary GetOrder153BattleSummary(ulong battleGuid)
        {
            if (battleGuid == 0UL)
                return new Order153BattleSummary();
            lock (StatsLock)
            {
                return ComputeOrder153BattleSummary(Order153TelemetryMap.Values, battleGuid);
            }
        }

        internal static string FormatOrder153BattleSummary(ulong battleGuid)
        {
            if (battleGuid == 0UL)
                return string.Empty;
            lock (StatsLock)
            {
                return FormatOrder153BattleSummaryLocked(battleGuid);
            }
        }

        private static string FormatOrder153BattleSummaryLocked(ulong battleGuid)
        {
            Order153BattleSummary s = ComputeOrder153BattleSummary(Order153TelemetryMap.Values, battleGuid);
            return "battlePosts=" + s.TotalPosts +
                " battleRetries=" + s.RetryPosts +
                " battleUniqueOrders=" + s.UniqueOrders +
                " battleWarnedOrders=" + s.WarnedOrders +
                " battleRetryRatePer100=" + s.RetryRatePer100.ToString("0.0", CultureInfo.InvariantCulture) +
                " battleMaxIntervalMs=" + s.MaxIntervalMs +
                " battleMaxElapsedMs=" + s.MaxElapsedMs;
        }
    }
}
