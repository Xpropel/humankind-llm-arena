using System;
using System.Collections.Generic;
using System.Reflection;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Cached read-only L1 reflection helpers for synchronous Sandbox world pools
    /// (<c>World.SettlementInfo</c>, <c>World.DistrictInfoMap</c>, <c>World.DistrictInfo</c>,
    /// <c>World.TerritoryInfo</c>, <c>World.CollectibleInfo</c>, <c>World.ResourceDepositInfo</c>,
    /// <c>World.ArmyInfo</c>, <c>MinorFactionManager.SettlementCrisisAllocator</c>,
    /// <c>MercenaryController.MercenaryInfoAllocator</c>) and live settlement adjacency/region links.
    /// Never mutates simulation state.
    /// </summary>
    internal static class WorldL1Pools
    {
        private static FieldInfo Field(Type type, string name) => type != null ? AccessTools.Field(type, name) : null;

        private static readonly Type SandboxType = AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly Type WorldSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.World");
        private static readonly Type MinorFactionMgrType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MinorFactionManager");
        private static readonly Type MercenaryCtrlType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MercenaryController");
        private static readonly Type SimEntityType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.SimulationEntity");
        private static readonly Type SettlementSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Settlement");
        private static readonly Type RegionSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Region");

        private static readonly FieldInfo FiSandboxWorld = Field(SandboxType, "World");
        private static readonly FieldInfo FiSandboxMinorFactionManager = Field(SandboxType, "MinorFactionManager");
        private static readonly FieldInfo FiSandboxMercenaryController = Field(SandboxType, "MercenaryController");

        private static readonly FieldInfo FiWorldSettlementInfo = Field(WorldSimType, "SettlementInfo");
        private static readonly FieldInfo FiWorldDistrictInfo = Field(WorldSimType, "DistrictInfo");
        private static readonly FieldInfo FiWorldDistrictInfoMap = Field(WorldSimType, "DistrictInfoMap");
        private static readonly FieldInfo FiWorldTerritoryInfo = Field(WorldSimType, "TerritoryInfo");
        private static readonly FieldInfo FiWorldCollectibleInfo = Field(WorldSimType, "CollectibleInfo");
        private static readonly FieldInfo FiWorldResourceDepositInfo = Field(WorldSimType, "ResourceDepositInfo");
        private static readonly FieldInfo FiWorldArmyInfo = Field(WorldSimType, "ArmyInfo");
        private static readonly FieldInfo FiMinorSettlementCrisisAllocator = Field(MinorFactionMgrType, "SettlementCrisisAllocator");
        private static readonly FieldInfo FiMercenaryInfoAllocator = Field(MercenaryCtrlType, "MercenaryInfoAllocator");

        private static readonly FieldInfo FiSimEntityGuid = Field(SimEntityType, "GUID");
        private static readonly FieldInfo FiSettlementPoolAllocationIndex = Field(SettlementSimType, "PoolAllocationIndex");
        private static readonly FieldInfo FiSettlementStatus = Field(SettlementSimType, "SettlementStatus");
        private static readonly FieldInfo FiSettlementEntityName = Field(SettlementSimType, "EntityName");
        private static readonly FieldInfo FiSettlementRegion = Field(SettlementSimType, "Region");
        private static readonly PropertyInfo PiSettlementRegionEntity = FiSettlementRegion != null
            ? FiSettlementRegion.FieldType.GetProperty("Entity", BindingFlags.Public | BindingFlags.Instance)
            : null;
        private static readonly FieldInfo FiSettlementAdjacentSettlements = Field(SettlementSimType, "AdjacentSettlements");

        private static readonly FieldInfo FiRegionSurroundingTerritories = Field(RegionSimType, "SurroundingTerritories");
        private static readonly FieldInfo FiRegionTerritoryIndices = Field(RegionSimType, "TerritoryIndices");
        private static readonly Type SurroundingCollectionType = FiRegionSurroundingTerritories != null
            ? FiRegionSurroundingTerritories.FieldType
            : null;
        private static readonly FieldInfo FiSurroundingTerritoryIndexes = Field(SurroundingCollectionType, "TerritoryIndexes");
        private static readonly FieldInfo FiSurroundingTerritoryCount = Field(SurroundingCollectionType, "Count");

        private static bool TryGetPool<T>(FieldInfo ownerField, FieldInfo poolField, out PoolAllocator<T> pool, out int capacity)
            where T : struct, IPoolAllocatable, Amplitude.Serialization.ISerializable
        {
            pool = null;
            capacity = 0;
            if (ownerField == null || poolField == null) return false;
            try
            {
                object owner = ownerField.GetValue(null);
                var allocator = owner != null ? poolField.GetValue(owner) as PoolAllocator<T> : null;
                if (allocator == null) return false;
                int cap = allocator.Capacity;
                if (cap < 0 || allocator.Frame < 0) return false;
                pool = allocator;
                capacity = cap;
                return true;
            }
            catch { CaptureDiagnostics.Unavailable(); return false; }
        }

        internal static bool TryGetSettlementInfoPool(out PoolAllocator<SettlementInfo> pool, out int capacity) =>
            TryGetPool(FiSandboxWorld, FiWorldSettlementInfo, out pool, out capacity);

        internal static bool TryGetSettlementCrisisPool(out PoolAllocator<SettlementCrisisInfo> pool, out int capacity) =>
            TryGetPool(FiSandboxMinorFactionManager, FiMinorSettlementCrisisAllocator, out pool, out capacity);

        internal static bool TryGetCollectibleInfoPool(out PoolAllocator<CollectibleInfo> pool, out int capacity) =>
            TryGetPool(FiSandboxWorld, FiWorldCollectibleInfo, out pool, out capacity);

        internal static bool TryGetResourceDepositInfoPool(out PoolAllocator<ResourceDepositInfo> pool, out int capacity) =>
            TryGetPool(FiSandboxWorld, FiWorldResourceDepositInfo, out pool, out capacity);

        internal static bool TryGetArmyInfoPool(out PoolAllocator<ArmyInfo> pool, out int capacity) =>
            TryGetPool(FiSandboxWorld, FiWorldArmyInfo, out pool, out capacity);

        internal static bool TryGetMercenaryInfoPool(out PoolAllocator<MercenaryInfo> pool, out int capacity) =>
            TryGetPool(FiSandboxMercenaryController, FiMercenaryInfoAllocator, out pool, out capacity);

        internal static bool TryGetDistrictInfoMapAndPool(
            out int[] indexMap, out PoolAllocator<DistrictInfo> pool, out int capacity)
        {
            indexMap = null;
            pool = null;
            capacity = 0;
            if (FiSandboxWorld == null || FiWorldDistrictInfoMap == null || FiWorldDistrictInfo == null) return false;
            try
            {
                object world = FiSandboxWorld.GetValue(null);
                if (world == null) return false;
                var map = FiWorldDistrictInfoMap.GetValue(world) as int[];
                var allocator = FiWorldDistrictInfo.GetValue(world) as PoolAllocator<DistrictInfo>;
                if (map == null || allocator == null) return false;
                int cap = allocator.Capacity;
                if (cap < 0 || allocator.Frame < 0) return false;
                indexMap = map;
                pool = allocator;
                capacity = cap;
                return true;
            }
            catch { CaptureDiagnostics.Unavailable(); return false; }
        }

        internal static bool TryGetSettlementInfo(
            object simSettlement, ulong expectedGuid, int expectedEmpire, int expectedTile,
            SettlementStatuses expectedStatus, out SettlementInfo row, out bool poolAvailable)
        {
            row = default(SettlementInfo);
            poolAvailable = false;
            if (simSettlement == null || SettlementSimType == null || !SettlementSimType.IsInstanceOfType(simSettlement) ||
                FiSettlementPoolAllocationIndex == null || expectedGuid == 0UL || expectedEmpire < 0 || expectedTile < 0)
                return false;
            if (!TryGetSettlementInfoPool(out var pool, out int capacity)) return false;
            poolAvailable = true;
            try
            {
                if (!(FiSettlementPoolAllocationIndex.GetValue(simSettlement) is int slot) || slot < 0 || slot >= capacity)
                    return false;
                var candidate = pool[slot];
                if (candidate.PoolAllocationIndex != slot || candidate.SimulationEntityGUID != expectedGuid ||
                    candidate.EmpireIndex != expectedEmpire || candidate.TileIndex != expectedTile ||
                    candidate.SettlementStatus != expectedStatus)
                    return false;
                row = candidate;
                return true;
            }
            catch { CaptureDiagnostics.Unavailable(); return false; }
        }

        internal static bool TryGetDistrictInfoAtTile(int tile, out DistrictInfo row, out bool poolAvailable)
        {
            row = default(DistrictInfo);
            poolAvailable = false;
            if (tile < 0 || !TryGetDistrictInfoMapAndPool(out var map, out var pool, out int capacity)) return false;
            poolAvailable = true;
            if (tile >= map.Length) return false;
            try
            {
                int slot = map[tile];
                if (slot < 0 || slot >= capacity) return false;
                var candidate = pool[slot];
                if (candidate.PoolAllocationIndex != slot || candidate.TileIndex != tile || candidate.SimulationEntityGUID == 0UL)
                    return false;
                row = candidate;
                return true;
            }
            catch { CaptureDiagnostics.Unavailable(); return false; }
        }

        internal static DistrictInfo? TryGetOwnDistrictInfo(
            int seat, ulong city, ulong district, int tile, out bool poolAvailable)
        {
            poolAvailable = false;
            if (seat < 0 || city == 0UL || district == 0UL || tile < 0) return null;
            if (!TryGetDistrictInfoAtTile(tile, out var row, out poolAvailable)) return null;
            if (row.EmpireIndex != seat || row.SimulationEntityGUID != district || row.SettlementSimulationEntityGUID != city)
                return null;
            return row;
        }

        internal static bool TryGetTerritoryInfo(int territoryIndex, out TerritoryInfo row, out bool poolAvailable)
        {
            row = default(TerritoryInfo);
            poolAvailable = false;
            if (territoryIndex < 0 || FiSandboxWorld == null || FiWorldTerritoryInfo == null) return false;
            try
            {
                object world = FiSandboxWorld.GetValue(null);
                if (world == null || !(FiWorldTerritoryInfo.GetValue(world) is ArrayWithFrame<TerritoryInfo> table) ||
                    table.Data == null || table.Length < 0 || table.Length > table.Data.Length)
                    return false;
                poolAvailable = true;
                if (territoryIndex >= table.Length) return false;
                var candidate = table.Data[territoryIndex];
                if (candidate.TerritoryIndex != territoryIndex) return false;
                row = candidate;
                return true;
            }
            catch { CaptureDiagnostics.Unavailable(); return false; }
        }

        internal static ulong ReadEntityGuid(object simEntity)
        {
            if (simEntity == null || FiSimEntityGuid == null) return 0UL;
            try { return FiSimEntityGuid.GetValue(simEntity) is SimulationEntityGUID guid ? (ulong)guid : 0UL; }
            catch { return 0UL; }
        }

        internal static bool TryReadSettlementStatus(object simSettlement, out SettlementStatuses status)
        {
            status = default(SettlementStatuses);
            if (simSettlement == null || SettlementSimType == null || !SettlementSimType.IsInstanceOfType(simSettlement) ||
                FiSettlementStatus == null) return false;
            try
            {
                if (FiSettlementStatus.GetValue(simSettlement) is SettlementStatuses value) { status = value; return true; }
            }
            catch { CaptureDiagnostics.Unavailable(); }
            return false;
        }

        internal static string ReadSettlementName(object simSettlement)
        {
            if (simSettlement == null || SettlementSimType == null || !SettlementSimType.IsInstanceOfType(simSettlement) ||
                FiSettlementEntityName == null) return string.Empty;
            try { return FiSettlementEntityName.GetValue(simSettlement) is EntityNameInfo n ? (n.ToString() ?? string.Empty) : string.Empty; }
            catch { return string.Empty; }
        }

        internal static List<object> ReadAdjacentSettlements(object simSettlement)
        {
            if (simSettlement == null || SettlementSimType == null || !SettlementSimType.IsInstanceOfType(simSettlement) ||
                FiSettlementAdjacentSettlements == null) return new List<object>(0);
            try { return SandboxAccess.ReadReferenceCollection(FiSettlementAdjacentSettlements.GetValue(simSettlement)); }
            catch { return new List<object>(0); }
        }

        private static object ReadSettlementRegion(object simSettlement)
        {
            if (simSettlement == null || SettlementSimType == null || !SettlementSimType.IsInstanceOfType(simSettlement) ||
                FiSettlementRegion == null || PiSettlementRegionEntity == null) return null;
            object regionRef = FiSettlementRegion.GetValue(simSettlement);
            return regionRef != null ? PiSettlementRegionEntity.GetValue(regionRef, null) : null;
        }

        internal static List<int> ReadSurroundingTerritoryIndices(object simSettlement)
        {
            var result = new List<int>();
            if (FiRegionSurroundingTerritories == null || FiSurroundingTerritoryIndexes == null ||
                FiSurroundingTerritoryCount == null) return result;
            try
            {
                object region = ReadSettlementRegion(simSettlement);
                object surrounding = region != null ? FiRegionSurroundingTerritories.GetValue(region) : null;
                var indexes = surrounding != null ? FiSurroundingTerritoryIndexes.GetValue(surrounding) as short[] : null;
                if (indexes == null || !(FiSurroundingTerritoryCount.GetValue(surrounding) is int count) ||
                    count < 0 || count > indexes.Length) return result;
                for (int i = 0; i < count; i++)
                    if (indexes[i] >= 0) result.Add(indexes[i]);
            }
            catch { result.Clear(); }
            return result;
        }

        internal static bool TryReadCampTerritoryIndex(
            object simCamp, int expectedEmpire, ulong expectedCampGuid, out int territoryIndex)
        {
            territoryIndex = -1;
            if (FiRegionTerritoryIndices == null || expectedEmpire < 0 || expectedCampGuid == 0UL) return false;
            try
            {
                object region = ReadSettlementRegion(simCamp);
                var indices = region != null ? FiRegionTerritoryIndices.GetValue(region) as List<int> : null;
                if (indices == null || indices.Count != 1 || indices[0] < 0) return false;
                int terrIdx = indices[0];
                if (!TryGetTerritoryInfo(terrIdx, out var terrInfo, out _)) return false;
                if (!terrInfo.Claimed || terrInfo.EmpireIndex != expectedEmpire || terrInfo.SettlementGUID != expectedCampGuid)
                    return false;
                territoryIndex = terrIdx;
                return true;
            }
            catch { CaptureDiagnostics.Unavailable(); return false; }
        }
    }
}
