using System;
using System.Collections.Generic;
using Amplitude;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Thread-safe per-(LoadId, Turn, SandboxFrame) cache of engine cost readings computed strictly on the Sandbox
    /// synchronization thread (<see cref="SnapshotSyncHook.IsOnSandboxSyncThread"/> == true).
    /// Allows off-sync HTTP fallback captures and order pre-dispatch guards to reuse verified
    /// same-frame, post-invalidation costs without ever invoking mutating engine cost helpers
    /// concurrently with <c>Sandbox.ThreadStart</c>. Cleared on <see cref="SnapshotSyncHook.InvalidateCache"/>,
    /// mid-turn <c>SandboxFrame</c> advances, and session resets.
    /// </summary>
    internal static class SandboxCostCache
    {
        internal struct SettlementConstructibleCostEntry
        {
            public decimal? InfluenceInstantCost;
            public decimal? InfluenceBuyoutCost;
            public decimal? InfluenceTotalCost;
            public decimal? OrderInfluenceBuyoutExact;
            public decimal? OrderMoneyBuyoutExact;
            public decimal? MoneyInstantCost;
            public decimal? PopulationInstantCost;
        }

        internal struct CivicCostEntry
        {
            public FixedPoint EnactCost;
            public FixedPoint CancelCost;
            public bool CanAffordEnact;
            public bool CanAffordCancel;
        }

        private static readonly object Gate = new object();
        private static long _scopeGeneration;
        private static string _scopeLoadId = string.Empty;
        private static int _scopeTurn = -1;
        private static int _scopeSandboxFrame = -1;

        internal static long CurrentGeneration => System.Threading.Interlocked.Read(ref _scopeGeneration);

        private static readonly Dictionary<string, FixedPoint> SiegePointCosts =
            new Dictionary<string, FixedPoint>(StringComparer.Ordinal);
        private static readonly Dictionary<string, FixedPoint> UnitHealCosts =
            new Dictionary<string, FixedPoint>(StringComparer.Ordinal);
        private static readonly Dictionary<string, FixedPoint> UnitUpgradeCosts =
            new Dictionary<string, FixedPoint>(StringComparer.Ordinal);
        private static readonly Dictionary<string, (decimal Price, decimal? BaseWithoutProximity, string Flags)> MinorTreatyCosts =
            new Dictionary<string, (decimal, decimal?, string)>(StringComparer.Ordinal);
        private static readonly Dictionary<string, decimal> EwcProductionCosts =
            new Dictionary<string, decimal>(StringComparer.Ordinal);
        private static readonly Dictionary<string, SettlementConstructibleCostEntry> SettlementConstructibleCosts =
            new Dictionary<string, SettlementConstructibleCostEntry>(StringComparer.Ordinal);
        private static readonly Dictionary<int, CivicCostEntry> CivicCosts =
            new Dictionary<int, CivicCostEntry>();

        internal static void Reset()
        {
            lock (Gate)
            {
                ClearLocked();
            }
        }

        private static void ClearLocked()
        {
            System.Threading.Interlocked.Increment(ref _scopeGeneration);
            _scopeLoadId = string.Empty;
            _scopeTurn = -1;
            _scopeSandboxFrame = -1;
            SiegePointCosts.Clear();
            UnitHealCosts.Clear();
            UnitUpgradeCosts.Clear();
            MinorTreatyCosts.Clear();
            EwcProductionCosts.Clear();
            SettlementConstructibleCosts.Clear();
            CivicCosts.Clear();
        }

        private static bool TryReadScope(out string loadId, out int turn, out int sandboxFrame)
        {
            loadId = SnapshotSyncHook.CurrentRulesLoadId;
            var game = AISnapshots.Game;
            turn = game != null ? game.Turn : -1;
            int snapFrame = game != null ? game.SandboxFrame : -1;
            int? liveFrame = SnapshotSyncHook.ReadLiveSandboxFrameInternal();
            // Reject frame skew between AISnapshots.Game and live Sandbox.Frame so a stale
            // frame-N cost can never be stamped under frame N+1 and reused after sync.
            if (snapFrame < 0 || (liveFrame.HasValue && liveFrame.Value >= 0 && liveFrame.Value != snapFrame))
            {
                sandboxFrame = -1;
                return false;
            }
            sandboxFrame = snapFrame;
            return !string.IsNullOrEmpty(loadId) && turn >= 0 && sandboxFrame >= 0;
        }

        private static bool MatchesScopeLocked(string loadId, int turn, int sandboxFrame)
        {
            return _scopeTurn == turn &&
                   _scopeSandboxFrame == sandboxFrame &&
                   string.Equals(_scopeLoadId, loadId, StringComparison.Ordinal);
        }

        private static void EnsureScopeLocked(string loadId, int turn, int sandboxFrame)
        {
            if (!MatchesScopeLocked(loadId, turn, sandboxFrame))
            {
                ClearLocked();
                _scopeLoadId = loadId;
                _scopeTurn = turn;
                _scopeSandboxFrame = sandboxFrame;
            }
        }

        private static string Key2(int empireIndex, string name) =>
            string.Concat(empireIndex.ToString(), "|", name ?? string.Empty);

        private static string Key3(int a, long b, long c) =>
            string.Concat(a.ToString(), "|", b.ToString(), "|", c.ToString());

        private static string KeyCityDef(int empireIndex, ulong settlementGuid, string defName) =>
            string.Concat(empireIndex.ToString(), "|", settlementGuid.ToString(), "|", defName ?? string.Empty);

        internal static void StoreSiegePointCost(int empireIndex, string siegeDefName, FixedPoint cost)
        {
            if (empireIndex < 0 || string.IsNullOrEmpty(siegeDefName) || !TryReadScope(out string loadId, out int turn, out int frame))
                return;
            lock (Gate)
            {
                EnsureScopeLocked(loadId, turn, frame);
                SiegePointCosts[Key2(empireIndex, siegeDefName)] = cost;
            }
        }

        internal static bool TryGetSiegePointCost(int empireIndex, string siegeDefName, out FixedPoint cost)
        {
            cost = default(FixedPoint);
            if (empireIndex < 0 || string.IsNullOrEmpty(siegeDefName) || !TryReadScope(out string loadId, out int turn, out int frame))
                return false;
            lock (Gate)
            {
                return MatchesScopeLocked(loadId, turn, frame) &&
                       SiegePointCosts.TryGetValue(Key2(empireIndex, siegeDefName), out cost);
            }
        }

        internal static void StoreUnitHealCost(int empireIndex, ulong unitGuid, long healthRaw, FixedPoint cost)
        {
            if (empireIndex < 0 || unitGuid == 0UL || !TryReadScope(out string loadId, out int turn, out int frame))
                return;
            lock (Gate)
            {
                EnsureScopeLocked(loadId, turn, frame);
                UnitHealCosts[Key3(empireIndex, unchecked((long)unitGuid), healthRaw)] = cost;
            }
        }

        internal static bool TryGetUnitHealCost(int empireIndex, ulong unitGuid, long healthRaw, out FixedPoint cost)
        {
            cost = default(FixedPoint);
            if (empireIndex < 0 || unitGuid == 0UL || !TryReadScope(out string loadId, out int turn, out int frame))
                return false;
            lock (Gate)
            {
                return MatchesScopeLocked(loadId, turn, frame) &&
                       UnitHealCosts.TryGetValue(Key3(empireIndex, unchecked((long)unitGuid), healthRaw), out cost);
            }
        }

        internal static void StoreUnitUpgradeCost(int empireIndex, string upgradeDefName, FixedPoint cost)
        {
            if (empireIndex < 0 || string.IsNullOrEmpty(upgradeDefName) || !TryReadScope(out string loadId, out int turn, out int frame))
                return;
            lock (Gate)
            {
                EnsureScopeLocked(loadId, turn, frame);
                UnitUpgradeCosts[Key2(empireIndex, upgradeDefName)] = cost;
            }
        }

        internal static bool TryGetUnitUpgradeCost(int empireIndex, string upgradeDefName, out FixedPoint cost)
        {
            cost = default(FixedPoint);
            if (empireIndex < 0 || string.IsNullOrEmpty(upgradeDefName) || !TryReadScope(out string loadId, out int turn, out int frame))
                return false;
            lock (Gate)
            {
                return MatchesScopeLocked(loadId, turn, frame) &&
                       UnitUpgradeCosts.TryGetValue(Key2(empireIndex, upgradeDefName), out cost);
            }
        }

        internal static void StoreMinorTreatyCost(
            int viewerIndex, int minorIndex, int treatyValue, decimal price, decimal? baseWithoutProximity, string flags = null)
        {
            if (viewerIndex < 0 || minorIndex < 0 || !TryReadScope(out string loadId, out int turn, out int frame))
                return;
            lock (Gate)
            {
                EnsureScopeLocked(loadId, turn, frame);
                MinorTreatyCosts[Key3(viewerIndex, minorIndex, treatyValue)] = (price, baseWithoutProximity, flags);
            }
        }

        internal static bool TryGetMinorTreatyCost(
            int viewerIndex, int minorIndex, int treatyValue, out decimal price, out decimal? baseWithoutProximity) =>
            TryGetMinorTreatyCost(viewerIndex, minorIndex, treatyValue, out price, out baseWithoutProximity, out _);

        internal static bool TryGetMinorTreatyCost(
            int viewerIndex, int minorIndex, int treatyValue, out decimal price, out decimal? baseWithoutProximity, out string flags)
        {
            price = 0m;
            baseWithoutProximity = null;
            flags = null;
            if (viewerIndex < 0 || minorIndex < 0 || !TryReadScope(out string loadId, out int turn, out int frame))
                return false;
            lock (Gate)
            {
                if (!MatchesScopeLocked(loadId, turn, frame) ||
                    !MinorTreatyCosts.TryGetValue(Key3(viewerIndex, minorIndex, treatyValue), out var entry))
                    return false;
                price = entry.Price;
                baseWithoutProximity = entry.BaseWithoutProximity;
                flags = entry.Flags;
                return true;
            }
        }

        internal static void StoreEwcProductionCost(int empireIndex, string defName, decimal exactCost)
        {
            if (empireIndex < 0 || string.IsNullOrEmpty(defName) || !TryReadScope(out string loadId, out int turn, out int frame))
                return;
            lock (Gate)
            {
                EnsureScopeLocked(loadId, turn, frame);
                EwcProductionCosts[Key2(empireIndex, defName)] = exactCost;
            }
        }

        internal static bool TryGetEwcProductionCost(int empireIndex, string defName, out decimal exactCost)
        {
            exactCost = 0m;
            if (empireIndex < 0 || string.IsNullOrEmpty(defName) || !TryReadScope(out string loadId, out int turn, out int frame))
                return false;
            lock (Gate)
            {
                return MatchesScopeLocked(loadId, turn, frame) &&
                       EwcProductionCosts.TryGetValue(Key2(empireIndex, defName), out exactCost);
            }
        }

        internal static void StoreSettlementConstructibleCost(
            int empireIndex, ulong settlementGuid, string defName, SettlementConstructibleCostEntry entry)
        {
            if (empireIndex < 0 || settlementGuid == 0UL || string.IsNullOrEmpty(defName) ||
                !TryReadScope(out string loadId, out int turn, out int frame))
                return;
            lock (Gate)
            {
                EnsureScopeLocked(loadId, turn, frame);
                SettlementConstructibleCosts[KeyCityDef(empireIndex, settlementGuid, defName)] = entry;
            }
        }

        internal static bool TryGetSettlementConstructibleCost(
            int empireIndex, ulong settlementGuid, string defName, out SettlementConstructibleCostEntry entry) =>
            TryGetSettlementConstructibleCost(empireIndex, settlementGuid, defName, 0L, out entry);

        internal static bool TryGetSettlementConstructibleCost(
            int empireIndex, ulong settlementGuid, string defName, long minGeneration, out SettlementConstructibleCostEntry entry)
        {
            entry = default(SettlementConstructibleCostEntry);
            if (empireIndex < 0 || settlementGuid == 0UL || string.IsNullOrEmpty(defName) ||
                !TryReadScope(out string loadId, out int turn, out int frame))
                return false;
            lock (Gate)
            {
                return (minGeneration <= 0L || _scopeGeneration >= minGeneration) &&
                       MatchesScopeLocked(loadId, turn, frame) &&
                       SettlementConstructibleCosts.TryGetValue(KeyCityDef(empireIndex, settlementGuid, defName), out entry);
            }
        }

        internal static void StoreCivicCosts(int empireIndex, CivicCostEntry entry)
        {
            if (empireIndex < 0 || !TryReadScope(out string loadId, out int turn, out int frame))
                return;
            lock (Gate)
            {
                EnsureScopeLocked(loadId, turn, frame);
                CivicCosts[empireIndex] = entry;
            }
        }

        internal static bool TryGetCivicCosts(int empireIndex, out CivicCostEntry entry)
        {
            entry = default(CivicCostEntry);
            if (empireIndex < 0 || !TryReadScope(out string loadId, out int turn, out int frame))
                return false;
            lock (Gate)
            {
                return MatchesScopeLocked(loadId, turn, frame) &&
                       CivicCosts.TryGetValue(empireIndex, out entry);
            }
        }
    }
}
