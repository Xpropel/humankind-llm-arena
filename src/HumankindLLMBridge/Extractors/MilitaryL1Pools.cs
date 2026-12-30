using System;
using System.Reflection;
using Amplitude;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Sandbox;
using HarmonyLib;
using SimEntityGUID = Amplitude.Mercury.Simulation.SimulationEntityGUID;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Cached read-only L1 reflection helpers for synchronous Sandbox pools used by
    /// Military/Squadron extraction, ArmyReadiness, Strike/Report district lookups,
    /// and Stealth/Infiltration/StealingTrade previews:
    /// World.SquadronInfo, World.SquadronUnitInfo, World.ArmyInfo,
    /// World.DistrictInfo / World.DistrictInfoMap, World.TerritoryInfo,
    /// AgentAncillary.InfiltrationInfoAllocator, StealingTradeAncillary.StealingTradeInfoAllocator,
    /// and Sandbox turn / verified MajorEmpire era state.
    /// Never mutates simulation state and never reads any presentation snapshot.
    /// </summary>
    internal static class MilitaryL1Pools
    {
        private static FieldInfo Field(Type type, string name) => type != null ? AccessTools.Field(type, name) : null;

        private static readonly Type SandboxType = AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly Type WorldSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.World");
        private static readonly Type AgentAncillaryType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.AgentAncillary");
        private static readonly Type StealingTradeAncillaryType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.StealingTradeAncillary");
        private static readonly Type SimEntityType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.SimulationEntity");
        private static readonly Type EmpireSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Empire");
        private static readonly Type MajorEmpireSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");
        private static readonly Type AgencySimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Agency");
        private static readonly Type DeptDevType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfDevelopment");

        private static readonly FieldInfo FiSandboxInstance = Field(typeof(SandboxManager), "Sandbox");
        private static readonly PropertyInfo PiSandboxTurn = SandboxType != null ? AccessTools.Property(SandboxType, "Turn") : null;
        private static readonly FieldInfo FiSandboxNumberOfMajorEmpires = Field(SandboxType, "NumberOfMajorEmpires");
        private static readonly FieldInfo FiSandboxWorld = Field(SandboxType, "World");
        private static readonly FieldInfo FiSandboxAgentAncillary = Field(SandboxType, "AgentAncillary");
        private static readonly FieldInfo FiSandboxStealingTradeAncillary = Field(SandboxType, "StealingTradeAncillary");

        private static readonly FieldInfo FiWorldSquadronInfo = Field(WorldSimType, "SquadronInfo");
        private static readonly FieldInfo FiWorldSquadronUnitInfo = Field(WorldSimType, "SquadronUnitInfo");
        private static readonly FieldInfo FiWorldArmyInfo = Field(WorldSimType, "ArmyInfo");
        private static readonly FieldInfo FiWorldDistrictInfo = Field(WorldSimType, "DistrictInfo");
        private static readonly FieldInfo FiWorldDistrictInfoMap = Field(WorldSimType, "DistrictInfoMap");
        private static readonly FieldInfo FiWorldTerritoryInfo = Field(WorldSimType, "TerritoryInfo");

        private static readonly FieldInfo FiInfiltrationInfoAllocator = Field(AgentAncillaryType, "InfiltrationInfoAllocator");
        private static readonly FieldInfo FiStealingTradeInfoAllocator = Field(StealingTradeAncillaryType, "StealingTradeInfoAllocator");

        private static readonly FieldInfo FiSimEntityGuid = Field(SimEntityType, "GUID");
        private static readonly FieldInfo FiEmpireIndex = Field(EmpireSimType, "Index");
        private static readonly FieldInfo FiEmpireIsAlive = Field(EmpireSimType, "IsAlive");
        private static readonly FieldInfo FiMajorDeptDev = Field(MajorEmpireSimType, "DepartmentOfDevelopment");
        private static readonly FieldInfo FiAgencyEmpire = Field(AgencySimType, "Empire");
        private static readonly FieldInfo FiDeptDevMajorEmpire = Field(DeptDevType, "majorEmpire");
        private static readonly FieldInfo FiDeptDevCurrentEraIndex = Field(DeptDevType, "CurrentEraIndex");
        private static readonly MethodInfo MiDeptDevGetCurrentEraDef = DeptDevType != null
            ? AccessTools.Method(DeptDevType, "GetCurrentEraDefinition", Type.EmptyTypes)
            : null;

        private static bool TryGetPool<T>(FieldInfo ownerField, FieldInfo poolField, out PoolAllocator<T> pool, out int capacity)
            where T : struct, IPoolAllocatable, Amplitude.Serialization.ISerializable
        {
            pool = null;
            capacity = 0;
            if (!SandboxManager.IsStarted || ownerField == null || poolField == null) return false;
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
            catch
            {
                pool = null;
                capacity = 0;
                return false;
            }
        }

        internal static bool TryGetSquadronInfoPool(out PoolAllocator<SquadronInfo> pool, out int capacity) =>
            TryGetPool(FiSandboxWorld, FiWorldSquadronInfo, out pool, out capacity);

        internal static bool TryGetSquadronUnitInfoPool(out PoolAllocator<SquadronUnitInfo> pool, out int capacity) =>
            TryGetPool(FiSandboxWorld, FiWorldSquadronUnitInfo, out pool, out capacity);

        internal static bool TryGetArmyInfoPool(out PoolAllocator<ArmyInfo> pool, out int capacity) =>
            TryGetPool(FiSandboxWorld, FiWorldArmyInfo, out pool, out capacity);

        internal static bool TryGetInfiltrationInfoPool(out PoolAllocator<InfiltrationInfo> pool, out int capacity) =>
            TryGetPool(FiSandboxAgentAncillary, FiInfiltrationInfoAllocator, out pool, out capacity);

        internal static bool TryGetStealingTradeInfoPool(out PoolAllocator<StealingTradeInfo> pool, out int capacity) =>
            TryGetPool(FiSandboxStealingTradeAncillary, FiStealingTradeInfoAllocator, out pool, out capacity);

        internal static bool TryGetSquadronPools(
            out PoolAllocator<SquadronInfo> sqPool,
            out int sqCap,
            out PoolAllocator<SquadronUnitInfo> unitPool,
            out int unitCap,
            out PoolAllocator<ArmyInfo> armyPool,
            out int armyCap)
        {
            sqPool = null;
            sqCap = 0;
            unitPool = null;
            unitCap = 0;
            armyPool = null;
            armyCap = 0;
            if (!TryGetSquadronInfoPool(out sqPool, out sqCap)) return false;
            if (!TryGetSquadronUnitInfoPool(out unitPool, out unitCap)) { sqPool = null; sqCap = 0; return false; }
            if (!TryGetArmyInfoPool(out armyPool, out armyCap)) { sqPool = null; sqCap = 0; unitPool = null; unitCap = 0; return false; }
            return true;
        }

        internal static bool TryGetDistrictInfoMapAndPool(
            out int[] indexMap,
            out PoolAllocator<DistrictInfo> pool,
            out int capacity)
        {
            indexMap = null;
            pool = null;
            capacity = 0;
            if (!SandboxManager.IsStarted || FiSandboxWorld == null ||
                FiWorldDistrictInfoMap == null || FiWorldDistrictInfo == null)
                return false;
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
            catch
            {
                indexMap = null;
                pool = null;
                capacity = 0;
                return false;
            }
        }

        internal static bool TryGetDistrictInfoAtTile(
            int tile,
            out DistrictInfo row,
            out int slot,
            out bool poolAvailable)
        {
            row = default(DistrictInfo);
            slot = -1;
            poolAvailable = false;
            if (tile < 0 || !TryGetDistrictInfoMapAndPool(out var map, out var pool, out int capacity))
                return false;
            poolAvailable = true;
            if (tile >= map.Length) return false;
            try
            {
                int frame0 = pool.Frame;
                if (frame0 < 0) { poolAvailable = false; return false; }
                int s = map[tile];
                if (s < 0 || s >= capacity) return false;
                var candidate = pool[s];
                if (pool.Frame != frame0) { poolAvailable = false; return false; }
                if (candidate.PoolAllocationIndex != s || candidate.TileIndex != tile || candidate.SimulationEntityGUID == 0UL)
                    return false;
                row = candidate;
                slot = s;
                return true;
            }
            catch
            {
                poolAvailable = false;
                return false;
            }
        }

        internal static bool TryGetTerritoryInfo(int territoryIndex, out TerritoryInfo row, out bool poolAvailable)
        {
            row = default(TerritoryInfo);
            poolAvailable = false;
            if (!SandboxManager.IsStarted || territoryIndex < 0 || FiSandboxWorld == null || FiWorldTerritoryInfo == null)
                return false;
            try
            {
                object world = FiSandboxWorld.GetValue(null);
                if (world == null || !(FiWorldTerritoryInfo.GetValue(world) is ArrayWithFrame<TerritoryInfo> table) ||
                    table.Data == null || table.Frame < 0 || table.Length < 0 || table.Length > table.Data.Length)
                    return false;
                poolAvailable = true;
                if (territoryIndex >= table.Length) return false;
                var candidate = table.Data[territoryIndex];
                if (candidate.TerritoryIndex != territoryIndex) return false;
                row = candidate;
                return true;
            }
            catch
            {
                poolAvailable = false;
                return false;
            }
        }

        internal static bool TryReadSandboxTurn(out int turn)
        {
            turn = -1;
            if (!SandboxManager.IsStarted || FiSandboxInstance == null || PiSandboxTurn == null)
                return false;
            try
            {
                object sandbox = FiSandboxInstance.GetValue(null);
                if (sandbox != null && PiSandboxTurn.GetValue(sandbox, null) is int simTurn && simTurn >= 0)
                {
                    turn = simTurn;
                    return true;
                }
            }
            catch { CaptureDiagnostics.Unavailable(); }
            return false;
        }

        internal static bool MatchesLiveTurn(int expectedTurn, int? fallbackTurn)
        {
            if (TryReadSandboxTurn(out int liveTurn))
                return liveTurn == expectedTurn;
            return fallbackTurn.HasValue && fallbackTurn.Value == expectedTurn;
        }

        internal static bool TryVerifyLiveMajorEmpireEra(
            int viewer,
            int expectedTurn,
            int expectedMajorCount,
            ulong expectedGuid,
            int expectedEraIndex,
            string expectedEraName,
            out bool l1Available)
        {
            l1Available = false;
            if (!SandboxManager.IsStarted || viewer < 0 || expectedMajorCount <= 0 || viewer >= expectedMajorCount ||
                expectedGuid == 0UL || expectedEraIndex < 0 || string.IsNullOrEmpty(expectedEraName) ||
                FiSandboxInstance == null || PiSandboxTurn == null || FiSandboxNumberOfMajorEmpires == null ||
                MajorEmpireSimType == null || FiSimEntityGuid == null || FiEmpireIndex == null ||
                FiEmpireIsAlive == null || FiMajorDeptDev == null || FiAgencyEmpire == null ||
                FiDeptDevMajorEmpire == null || FiDeptDevCurrentEraIndex == null || MiDeptDevGetCurrentEraDef == null)
            {
                return false;
            }
            try
            {
                object sandbox = FiSandboxInstance.GetValue(null);
                if (sandbox == null || !(PiSandboxTurn.GetValue(sandbox, null) is int simTurn)) return false;
                if (!(FiSandboxNumberOfMajorEmpires.GetValue(null) is int simMajors)) return false;
                object simEmpire = SandboxAccess.TryGetSimMajorEmpire(viewer);
                if (simEmpire == null || !MajorEmpireSimType.IsInstanceOfType(simEmpire)) return false;
                object deptDev = FiMajorDeptDev.GetValue(simEmpire);
                if (deptDev == null) return false;
                EraDefinition eraDef = MiDeptDevGetCurrentEraDef.Invoke(deptDev, null) as EraDefinition;
                if (eraDef == null) return false;

                l1Available = true;
                if (simTurn != expectedTurn || simMajors != expectedMajorCount) return false;
                if (!(FiEmpireIndex.GetValue(simEmpire) is int empIdx) || empIdx != viewer) return false;
                if (!(FiEmpireIsAlive.GetValue(simEmpire) is bool alive) || !alive) return false;
                if (!(FiSimEntityGuid.GetValue(simEmpire) is SimEntityGUID guid) || (ulong)guid != expectedGuid) return false;
                if (!ReferenceEquals(FiAgencyEmpire.GetValue(deptDev), simEmpire) ||
                    !ReferenceEquals(FiDeptDevMajorEmpire.GetValue(deptDev), simEmpire))
                    return false;
                if (!(FiDeptDevCurrentEraIndex.GetValue(deptDev) is int simEra) || simEra != expectedEraIndex) return false;
                if (eraDef.EraIndex != expectedEraIndex || StaticString.IsNullOrEmpty(eraDef.Name)) return false;
                return string.Equals(eraDef.Name.ToString(), expectedEraName, StringComparison.Ordinal);
            }
            catch
            {
                l1Available = false;
                return false;
            }
        }
    }
}
