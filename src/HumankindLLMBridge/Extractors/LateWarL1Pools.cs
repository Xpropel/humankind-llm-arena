using System;
using System.Collections.Generic;
using System.Reflection;
using Amplitude;
using Amplitude.Framework.Simulation;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Sandbox;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using Math = System.Math;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Cached read-only L1 reflection helpers for synchronous Sandbox pools used by
    /// late-war telemetry and global pollution participants:
    /// World.DistrictInfo, World.DistrictInfoMap, World.SquadronInfo, World.ArmyInfo,
    /// World.ArmyPathNodes, Empire.AirportUseOilPrerequisite + DepartmentOfResources,
    /// Sandbox.MajorEmpires pollution properties, and PollutionManager.WorldAtmosphere.TopPolluter.
    /// Never mutates simulation state and never reads any UI snapshot.
    /// </summary>
    internal static class LateWarL1Pools
    {
        private static FieldInfo Field(Type type, string name) => type != null ? AccessTools.Field(type, name) : null;

        private static readonly Type SandboxType = AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly Type WorldSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.World");
        private static readonly Type EmpireSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Empire");
        private static readonly Type MajorEmpireSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");
        private static readonly Type DeptResourcesType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfResources");
        private static readonly Type PollutionMgrType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.PollutionManager");
        private static readonly Type WorldAtmosphereType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.WorldAtmosphere");

        private static readonly FieldInfo FiSandboxWorld = Field(SandboxType, "World");
        private static readonly FieldInfo FiSandboxMajorEmpires = Field(SandboxType, "MajorEmpires");
        private static readonly FieldInfo FiSandboxNumberOfMajorEmpires = Field(SandboxType, "NumberOfMajorEmpires");
        private static readonly FieldInfo FiSandboxPollutionManager = Field(SandboxType, "PollutionManager");

        private static readonly FieldInfo FiWorldDistrictInfo = Field(WorldSimType, "DistrictInfo");
        private static readonly FieldInfo FiWorldDistrictInfoMap = Field(WorldSimType, "DistrictInfoMap");
        private static readonly FieldInfo FiWorldSquadronInfo = Field(WorldSimType, "SquadronInfo");
        private static readonly FieldInfo FiWorldArmyInfo = Field(WorldSimType, "ArmyInfo");
        private static readonly FieldInfo FiWorldArmyPathNodes = Field(WorldSimType, "ArmyPathNodes");

        private static readonly FieldInfo FiEmpireIndex = Field(EmpireSimType, "Index");
        private static readonly FieldInfo FiEmpireAirportUseOilPrerequisite = Field(EmpireSimType, "AirportUseOilPrerequisite");
        private static readonly FieldInfo FiEmpirePollutionStock = Field(EmpireSimType, "PollutionStock");
        private static readonly FieldInfo FiEmpirePollutionNet = Field(EmpireSimType, "PollutionNet");
        private static readonly FieldInfo FiMajorPonctualPollution = Field(MajorEmpireSimType, "PonctualPollution");

        private static readonly FieldInfo FiDeptResDefByResourceType = Field(DeptResourcesType, "ResourceDefinitionByResourceType");
        private static readonly FieldInfo FiPollutionWorldAtmosphere = Field(PollutionMgrType, "WorldAtmosphere");
        private static readonly FieldInfo FiPollutionDefinition = Field(PollutionMgrType, "PollutionDefinition");
        private static readonly MethodInfo MiPollutionGetEndGameThreshold = PollutionMgrType != null
            ? AccessTools.Method(PollutionMgrType, "GetEndGamePollutionThreshold", Type.EmptyTypes)
            : null;
        private static readonly FieldInfo FiAtmospherePollutionStock = Field(WorldAtmosphereType, "PollutionStock");
        private static readonly FieldInfo FiAtmospherePollutionNet = Field(WorldAtmosphereType, "PollutionNet");
        private static readonly FieldInfo FiAtmosphereWorldSizeFactor = Field(WorldAtmosphereType, "WorldSizeFactor");
        private static readonly FieldInfo FiAtmosphereTopPolluter = Field(WorldAtmosphereType, "TopPolluter");
        private static readonly PropertyInfo PiTopPolluterEntity = FiAtmosphereTopPolluter != null
            ? FiAtmosphereTopPolluter.FieldType.GetProperty("Entity", BindingFlags.Public | BindingFlags.Instance)
            : null;

        internal struct GlobalPollutionSummary
        {
            internal FixedPoint PollutionStock;
            internal FixedPoint PollutionNet;
            internal FixedPoint LowStatusPollutionThreshold;
            internal FixedPoint EndGamePollutionThreshold;
            internal int TopPolluterEmpireIndex;
        }

        internal static bool TryReadEndGamePollutionThreshold(out FixedPoint threshold)
        {
            threshold = default(FixedPoint);
            if (!SandboxManager.IsStarted || FiSandboxPollutionManager == null || MiPollutionGetEndGameThreshold == null)
                return false;
            try
            {
                object mgr = FiSandboxPollutionManager.GetValue(null);
                if (mgr == null) return false;
                if (MiPollutionGetEndGameThreshold.Invoke(mgr, null) is FixedPoint fp)
                {
                    threshold = fp;
                    return true;
                }
                return false;
            }
            catch { CaptureDiagnostics.Unavailable(); return false; }
        }

        // Mirrors AI.PollutionSnapshot.FirstSynchronize + Synchronize synchronously from L1
        // Sandbox.PollutionManager / WorldAtmosphere / MajorEmpires.PonctualPollution.
        internal static bool TryReadGlobalPollutionSummary(out GlobalPollutionSummary summary)
        {
            summary = default(GlobalPollutionSummary);
            summary.TopPolluterEmpireIndex = -1;
            if (!SandboxManager.IsStarted || FiSandboxPollutionManager == null ||
                FiPollutionWorldAtmosphere == null || MiPollutionGetEndGameThreshold == null ||
                FiAtmospherePollutionStock == null || FiAtmospherePollutionNet == null ||
                FiAtmosphereWorldSizeFactor == null)
            {
                return false;
            }
            try
            {
                object mgr = FiSandboxPollutionManager.GetValue(null);
                object atm = mgr != null ? FiPollutionWorldAtmosphere.GetValue(mgr) : null;
                if (mgr == null || atm == null) return false;

                if (!(MiPollutionGetEndGameThreshold.Invoke(mgr, null) is FixedPoint endGameThreshold))
                    return false;
                if (!TryReadPropertyValue(atm, FiAtmospherePollutionStock, out FixedPoint stock) ||
                    !TryReadPropertyValue(atm, FiAtmospherePollutionNet, out FixedPoint net) ||
                    !TryReadPropertyValue(atm, FiAtmosphereWorldSizeFactor, out FixedPoint worldSizeFactor))
                {
                    return false;
                }

                FixedPoint lowThreshold = endGameThreshold;
                if (FiPollutionDefinition != null &&
                    FiPollutionDefinition.GetValue(mgr) is PollutionDefinition pollDef &&
                    pollDef.AtmospherePollution != null)
                {
                    for (int i = 0; i < pollDef.AtmospherePollution.Length; i++)
                    {
                        FixedPoint scaled = pollDef.GetAtmospherePollutionThresholdValue(i, worldSizeFactor);
                        if (scaled < lowThreshold) lowThreshold = scaled;
                    }
                }

                if (TryReadWorldPonctualPollutionSum(out FixedPoint punctualSum))
                    net = net + punctualSum;

                int topIdx = TryReadTopPolluterIndex(out int l1Top) ? l1Top : -1;
                summary = new GlobalPollutionSummary
                {
                    PollutionStock = stock,
                    PollutionNet = net,
                    LowStatusPollutionThreshold = lowThreshold,
                    EndGamePollutionThreshold = endGameThreshold,
                    TopPolluterEmpireIndex = topIdx
                };
                return true;
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                return false;
            }
        }

        internal static bool TryReadWorldPonctualPollutionSum(out FixedPoint punctualSum)
        {
            punctualSum = FixedPoint.Zero;
            if (!SandboxManager.IsStarted || FiSandboxMajorEmpires == null || FiMajorPonctualPollution == null)
                return false;
            try
            {
                if (!(FiSandboxMajorEmpires.GetValue(null) is Array majorEmpires))
                    return false;
                int totalMajors = majorEmpires.Length;
                if (FiSandboxNumberOfMajorEmpires != null &&
                    FiSandboxNumberOfMajorEmpires.GetValue(null) is int numMajors &&
                    numMajors >= 0 && numMajors < totalMajors)
                {
                    totalMajors = numMajors;
                }
                FixedPoint sum = FixedPoint.Zero;
                for (int i = 0; i < totalMajors; i++)
                {
                    object emp = majorEmpires.GetValue(i);
                    if (emp == null) continue;
                    if (FiMajorPonctualPollution.GetValue(emp) is FixedPoint[] punctual)
                    {
                        for (int k = 0; k < punctual.Length; k++)
                            sum = sum + punctual[k];
                    }
                }
                punctualSum = sum;
                return true;
            }
            catch { CaptureDiagnostics.Unavailable(); return false; }
        }

        // Mirrors PollutionSnapshot.Synchronize for the viewer's own empire:
        // Empire.PollutionNet + sum(MajorEmpire.PonctualPollution[]).
        internal static bool TryReadViewerEmpirePollutionNet(int viewerIndex, out FixedPoint net)
        {
            net = default(FixedPoint);
            if (!SandboxManager.IsStarted || viewerIndex < 0 ||
                FiEmpireIndex == null || FiEmpirePollutionNet == null)
                return false;
            try
            {
                object simViewer = SandboxAccess.TryGetSimMajorEmpire(viewerIndex);
                if (simViewer == null || !(FiEmpireIndex.GetValue(simViewer) is int empIdx) || empIdx != viewerIndex)
                    return false;
                if (!TryReadPropertyValue(simViewer, FiEmpirePollutionNet, out FixedPoint netFp))
                    return false;
                if (FiMajorPonctualPollution != null &&
                    FiMajorPonctualPollution.GetValue(simViewer) is FixedPoint[] punctual)
                {
                    for (int k = 0; k < punctual.Length; k++)
                        netFp = netFp + punctual[k];
                }
                if (!ReferenceEquals(simViewer, SandboxAccess.TryGetSimMajorEmpire(viewerIndex)))
                    return false;
                net = netFp;
                return true;
            }
            catch { CaptureDiagnostics.Unavailable(); return false; }
        }

        private static bool TryGetWorldPool<T>(FieldInfo poolField, out PoolAllocator<T> pool, out int capacity)
            where T : struct, IPoolAllocatable, Amplitude.Serialization.ISerializable
        {
            pool = null;
            capacity = 0;
            if (!SandboxManager.IsStarted || FiSandboxWorld == null || poolField == null) return false;
            try
            {
                object world = FiSandboxWorld.GetValue(null);
                var allocator = world != null ? poolField.GetValue(world) as PoolAllocator<T> : null;
                if (allocator == null) return false;
                int cap = allocator.Capacity;
                if (cap < 0 || allocator.Frame < 0) return false;
                pool = allocator;
                capacity = cap;
                return true;
            }
            catch { CaptureDiagnostics.Unavailable(); return false; }
        }

        internal static bool TryGetDistrictInfoPool(out PoolAllocator<DistrictInfo> pool, out int capacity) =>
            TryGetWorldPool(FiWorldDistrictInfo, out pool, out capacity);

        internal static bool TryGetDistrictInfoMapAndPool(
            out int[] indexMap, out PoolAllocator<DistrictInfo> pool, out int capacity)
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
            catch { CaptureDiagnostics.Unavailable(); return false; }
        }

        internal static bool TryGetSquadronInfoPool(out PoolAllocator<SquadronInfo> pool, out int capacity) =>
            TryGetWorldPool(FiWorldSquadronInfo, out pool, out capacity);

        internal static bool TryGetArmyInfoPool(out PoolAllocator<ArmyInfo> pool, out int capacity) =>
            TryGetWorldPool(FiWorldArmyInfo, out pool, out capacity);

        internal static bool TryGetArmyPathNodesPool(out PoolAllocator<ArmyPathNode> pool, out int capacity) =>
            TryGetWorldPool(FiWorldArmyPathNodes, out pool, out capacity);

        // Mirrors GameSnapshot.InitializeOnLoad (IL_0B1C..0B94) & SynchronizeEmpireInfo (IL_109A..10D8):
        // UseAirportResourceAccess is a 1-element array for ResourceType.Resource06 (Oil),
        // with ResourceDefinitionName from DepartmentOfResources.ResourceDefinitionByResourceType[5]
        // and MinimalLevelAccess = OptimalLevelAccess = Empire.AirportUseOilPrerequisite.Value.
        internal static bool TryReadUseAirportResourceAccess(
            object simMe,
            int viewerIndex,
            out ResourceAccessInfo[] access)
        {
            access = null;
            if (!SandboxManager.IsStarted || simMe == null || viewerIndex < 0 ||
                MajorEmpireSimType == null || !MajorEmpireSimType.IsInstanceOfType(simMe) ||
                FiEmpireIndex == null || FiEmpireAirportUseOilPrerequisite == null ||
                FiDeptResDefByResourceType == null)
            {
                return false;
            }
            try
            {
                if (!(FiEmpireIndex.GetValue(simMe) is int empIdx) || empIdx != viewerIndex)
                    return false;
                var defs = FiDeptResDefByResourceType.GetValue(null) as ResourceDefinition[];
                int oilIdx = (int)ResourceType.Resource06;
                if (defs == null || oilIdx < 0 || oilIdx >= defs.Length)
                    return false;
                ResourceDefinition oilDef = defs[oilIdx];
                if (oilDef == null || StaticString.IsNullOrEmpty(oilDef.Name))
                    return false;
                if (!TryReadPropertyValue(simMe, FiEmpireAirportUseOilPrerequisite, out FixedPoint oilReq))
                    return false;
                access = new[]
                {
                    new ResourceAccessInfo
                    {
                        Resource = ResourceType.Resource06,
                        ResourceDefinitionName = oilDef.Name,
                        MinimalLevelAccess = oilReq,
                        OptimalLevelAccess = oilReq
                    }
                };
                return true;
            }
            catch { CaptureDiagnostics.Unavailable(); return false; }
        }

        internal static bool TryReadTopPolluterIndex(out int topPolluterIndex)
        {
            topPolluterIndex = -1;
            if (!SandboxManager.IsStarted || FiSandboxPollutionManager == null ||
                FiPollutionWorldAtmosphere == null || FiAtmosphereTopPolluter == null ||
                PiTopPolluterEntity == null || FiEmpireIndex == null)
                return false;
            try
            {
                object mgr = FiSandboxPollutionManager.GetValue(null);
                object atm = mgr != null ? FiPollutionWorldAtmosphere.GetValue(mgr) : null;
                if (atm == null) return false;
                object topRef = FiAtmosphereTopPolluter.GetValue(atm);
                object topEmp = topRef != null ? PiTopPolluterEntity.GetValue(topRef, null) : null;
                if (topEmp == null)
                {
                    topPolluterIndex = -1;
                    return true;
                }
                if (FiEmpireIndex.GetValue(topEmp) is int idx && idx >= 0)
                {
                    topPolluterIndex = idx;
                    return true;
                }
                return false;
            }
            catch { CaptureDiagnostics.Unavailable(); return false; }
        }

        // Mirrors PollutionSnapshot.Synchronize (IL_0043..0230):
        // Reads Sandbox.MajorEmpires (Empire.PollutionStock, Empire.PollutionNet +
        // MajorEmpire.PonctualPollution[]) and WorldAtmosphere.TopPolluter synchronously,
        // strictly gated on DiplomaticViewerRules.KnowsMajor(meta, empIdx).
        internal static bool TryReadGlobalPollutionParticipants(
            TurnMetaAndVictoryState meta,
            int fallbackTopPolluterIndex,
            out List<GlobalPollutionParticipantDto> participants)
        {
            participants = null;
            if (!SandboxManager.IsStarted || meta == null || meta.EmpireIndex < 0 ||
                FiSandboxMajorEmpires == null || FiEmpireIndex == null ||
                FiEmpirePollutionStock == null || FiEmpirePollutionNet == null)
                return false;
            try
            {
                var majorEmpires = FiSandboxMajorEmpires.GetValue(null) as Array;
                if (majorEmpires == null) return false;
                int totalMajors = majorEmpires.Length;
                if (FiSandboxNumberOfMajorEmpires != null &&
                    FiSandboxNumberOfMajorEmpires.GetValue(null) is int numMajors &&
                    numMajors >= 0 && numMajors < totalMajors)
                {
                    totalMajors = numMajors;
                }

                int rawTop = TryReadTopPolluterIndex(out int l1Top) ? l1Top : fallbackTopPolluterIndex;
                int topIdx = DiplomaticViewerRules.KnownMajorOrUnknown(meta, rawTop);

                var rows = new List<PollutionRow>();
                for (int i = 0; i < totalMajors; i++)
                {
                    object emp = majorEmpires.GetValue(i);
                    if (emp == null || !(FiEmpireIndex.GetValue(emp) is int empIdx) || empIdx != i)
                        continue;
                    if (!DiplomaticViewerRules.KnowsMajor(meta, empIdx))
                        continue;

                    if (!TryReadPropertyValue(emp, FiEmpirePollutionStock, out FixedPoint stockFp) ||
                        !TryReadPropertyValue(emp, FiEmpirePollutionNet, out FixedPoint netFp))
                        return false;

                    if (FiMajorPonctualPollution != null &&
                        FiMajorPonctualPollution.GetValue(emp) is FixedPoint[] punctual)
                    {
                        for (int k = 0; k < punctual.Length; k++)
                            netFp = netFp + punctual[k];
                    }

                    rows.Add(new PollutionRow { EmpireIndex = empIdx, Stock = stockFp, Net = netFp });
                }

                participants = BuildSortedParticipantDtos(rows, topIdx);
                return true;
            }
            catch
            {
                participants = null;
                return false;
            }
        }

        // Secondary synchronous source from AISnapshots.Game.MajorEmpires + AISnapshots.Pollution
        // when L1 Sandbox.MajorEmpires is unavailable. Enforces identical KnowsMajor isolation.
        internal static bool TryReadAiPollutionParticipants(
            TurnMetaAndVictoryState meta,
            AIEmpire[] aiMajorEmpires,
            int knownTopPolluterIndex,
            out List<GlobalPollutionParticipantDto> participants)
        {
            participants = null;
            if (meta == null || meta.EmpireIndex < 0 || aiMajorEmpires == null) return false;
            int topIdx = DiplomaticViewerRules.KnownMajorOrUnknown(meta, knownTopPolluterIndex);
            var rows = new List<PollutionRow>();
            for (int i = 0; i < aiMajorEmpires.Length; i++)
            {
                var emp = aiMajorEmpires[i];
                if (emp == null || emp.EmpireIndex < 0) continue;
                if (!DiplomaticViewerRules.KnowsMajor(meta, emp.EmpireIndex)) continue;
                rows.Add(new PollutionRow
                {
                    EmpireIndex = emp.EmpireIndex,
                    Stock = emp.PollutionStock,
                    Net = emp.PollutionNet
                });
            }
            participants = BuildSortedParticipantDtos(rows, topIdx);
            return true;
        }

        private static List<GlobalPollutionParticipantDto> BuildSortedParticipantDtos(
            List<PollutionRow> rows, int topIdx)
        {
            rows.Sort((a, b) =>
            {
                int cmp = b.Stock.Raw.CompareTo(a.Stock.Raw);
                return cmp != 0 ? cmp : a.EmpireIndex.CompareTo(b.EmpireIndex);
            });
            var result = new List<GlobalPollutionParticipantDto>(rows.Count);
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                result.Add(new GlobalPollutionParticipantDto
                {
                    EmpireIndex = r.EmpireIndex,
                    PollutionStock = NativeValue.Number(r.Stock),
                    PollutionNet = NativeValue.Number(r.Net),
                    IsTopPolluter = topIdx >= 0 && r.EmpireIndex == topIdx
                });
            }
            return result;
        }

        private static bool TryReadPropertyValue(object target, FieldInfo field, out FixedPoint value)
        {
            value = default(FixedPoint);
            if (target == null || field == null) return false;
            object raw = field.GetValue(target);
            if (raw is Property prop)
            {
                value = prop.Value;
                return true;
            }
            if (raw is EditableProperty editable)
            {
                value = editable.Value;
                return true;
            }
            return false;
        }

        private struct PollutionRow
        {
            public int EmpireIndex;
            public FixedPoint Stock;
            public FixedPoint Net;
        }
    }
}
