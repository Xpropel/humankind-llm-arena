using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using Amplitude;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;

namespace HumankindLLMBridge
{
    internal static partial class MetaEraL1Facts
    {
        private static readonly Type TDeptDefense = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfDefense");
        private static readonly Type TSiegeUnitHelper = AccessTools.TypeByName("Amplitude.Mercury.Simulation.SiegeUnitHelper");
        private static readonly Type TSettlement = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Settlement");
        private static readonly Type TTechnology = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Technology");

        private static readonly FieldInfo FiEmpireDeptDefense = TEmpire == null ? null : AccessTools.Field(TEmpire, "DepartmentOfDefense");
        private static readonly FieldInfo FiEmpireArmyReinforcementCap = TEmpire == null ? null : AccessTools.Field(TEmpire, "ArmyReinforcementCap");

        private static readonly FieldInfo FiDeptDefBestMilitia = TDeptDefense == null ? null : AccessTools.Field(TDeptDefense, "BestMilitiaDefinition");
        private static readonly FieldInfo FiDeptDefBestNavalTransport = TDeptDefense == null ? null : AccessTools.Field(TDeptDefense, "BestNavalTransportDefinition");
        private static readonly FieldInfo FiDeptDefBestSiege = TDeptDefense == null ? null : AccessTools.Field(TDeptDefense, "BestSiegeUnitDefinition");
        private static readonly MethodInfo MiSiegeGetPointCost = (TSiegeUnitHelper == null || TEmpire == null)
            ? null
            : AccessTools.Method(TSiegeUnitHelper, "GetSiegeUnitPointCost", new[] { typeof(UnitDefinition), TEmpire });

        private static readonly FieldInfo FiMajorAgentCountingTowardHardCap = TMajorEmpire == null ? null : AccessTools.Field(TMajorEmpire, "AgentCountingTowardHardCap");
        private static readonly FieldInfo FiMajorOverallQueuedAgent = TMajorEmpire == null ? null : AccessTools.Field(TMajorEmpire, "OverallQueuedAgent");
        private static readonly FieldInfo FiMajorKnowledgeStock = TMajorEmpire == null ? null : AccessTools.Field(TMajorEmpire, "KnowledgeStock");
        private static readonly FieldInfo FiMajorCapital = TMajorEmpire == null ? null : AccessTools.Field(TMajorEmpire, "Capital");
        private static readonly PropertyInfo PiCapitalRefEntity = FiMajorCapital == null
            ? null
            : FiMajorCapital.FieldType.GetProperty("Entity", BindingFlags.Public | BindingFlags.Instance);
        private static readonly FieldInfo FiSettlementPoolAllocationIndex = TSettlement == null ? null : AccessTools.Field(TSettlement, "PoolAllocationIndex");

        private static readonly FieldInfo FiMajorResearchNet = TMajorEmpire == null ? null : AccessTools.Field(TMajorEmpire, "ResearchNet");
        private static readonly FieldInfo FiMajorTechQueueRef = TMajorEmpire == null ? null : AccessTools.Field(TMajorEmpire, "TechnologyQueue");
        private static readonly PropertyInfo PiTechQueueRefEntity = FiMajorTechQueueRef == null
            ? null
            : FiMajorTechQueueRef.FieldType.GetProperty("Entity", BindingFlags.Public | BindingFlags.Instance);
        private static readonly FieldInfo FiTechQueueIndices = TTechQueue == null ? null : AccessTools.Field(TTechQueue, "TechnologyIndices");

        private static readonly FieldInfo FiDeptSciArmyUnitSlotUnlockInfo = TDeptSci == null ? null : AccessTools.Field(TDeptSci, "ArmyUnitSlotUnlockInfo");
        private static readonly FieldInfo FiDeptSciTechnologies = TDeptSci == null ? null : AccessTools.Field(TDeptSci, "Technologies");
        private static readonly FieldInfo FiTechArrayData = FiDeptSciTechnologies == null
            ? null
            : FiDeptSciTechnologies.FieldType.GetField("Data", BindingFlags.Public | BindingFlags.Instance);
        private static readonly FieldInfo FiTechArrayFrame = FiDeptSciTechnologies == null
            ? null
            : FiDeptSciTechnologies.FieldType.GetField("Frame", BindingFlags.Public | BindingFlags.Instance);
        private static readonly PropertyInfo PiTechArrayLength = FiDeptSciTechnologies == null
            ? null
            : FiDeptSciTechnologies.FieldType.GetProperty("Length", BindingFlags.Public | BindingFlags.Instance);
        private static readonly MethodInfo MiDeptSciGetRemainingResearchTurn = (TDeptSci == null || TTechnology == null)
            ? null
            : AccessTools.Method(TDeptSci, "GetNumberOfRemainingResearchTurn", new[] { TTechnology });

        private static readonly FieldInfo FiTechDef = TTechnology == null ? null : AccessTools.Field(TTechnology, "TechnologyDefinition");
        private static readonly FieldInfo FiTechState = TTechnology == null ? null : AccessTools.Field(TTechnology, "TechnologyState");
        private static readonly FieldInfo FiTechCost = TTechnology == null ? null : AccessTools.Field(TTechnology, "Cost");
        private static readonly FieldInfo FiTechInvested = TTechnology == null ? null : AccessTools.Field(TTechnology, "InvestedResource");
        private static readonly FieldInfo FiTechEraIndex = TTechnology == null ? null : AccessTools.Field(TTechnology, "EraIndex");
        private static readonly FieldInfo FiTechOtherEmpireFlag = TTechnology == null ? null : AccessTools.Field(TTechnology, "OtherEmpireContributingFlag");
        private static readonly FieldInfo FiTechUnlockInfo = TTechnology == null ? null : AccessTools.Field(TTechnology, "UnlockInfo");

        internal struct CurrentTechnologyL1Reading
        {
            internal bool HasActiveTechnology;
            internal StaticString TechnologyDefinitionName;
            internal TechnologyStates TechnologyState;
            internal FixedPoint ResearchCost;
            internal FixedPoint ResearchInvestedInPercent;
            internal FixedPoint ResearchGainInPercent;
            internal int NumberOfRemainingResearchTurn;
            internal int TechnologyEraIndex;
            internal int OtherEmpireContributingFlag;
            internal UnlockInfo[] UnlockInfo;
        }

        // Sandbox.ThreadStart executes ProcessOrder/ProcessRequest/Ancillary.Update WITHOUT holding
        // AIController.apiMutex, so mutating engine cost helpers (which write shared static FixedPoint[]
        // / HashSet scratch buffers) are safe ONLY on the Sandbox sync thread (RunPostSynchronizationPasses).
        internal static bool IsOnSandboxSyncThreadSafe()
        {
            return SnapshotSyncHook.IsOnSandboxSyncThread;
        }

        internal static bool HoldsAiApiLock()
        {
            return IsOnSandboxSyncThreadSafe();
        }

        private static void PopulateEmpireInfoExtraRemainingL1(int viewer, object simEmpire, ref EmpireInfoExtraL1Reading result)
        {
            if (TryGetBoundDepartment(simEmpire, FiEmpireDeptDefense, false, out object deptDef))
            {
                if (FiDeptDefBestMilitia != null)
                {
                    var militiaDef = FiDeptDefBestMilitia.GetValue(deptDef) as UnitDefinition;
                    result.HasMilitiaUnitName = true;
                    result.MilitiaUnitName = (militiaDef != null && !StaticString.IsNullOrEmpty(militiaDef.Name))
                        ? militiaDef.Name.ToString()
                        : string.Empty;
                }

                if (FiDeptDefBestNavalTransport != null)
                {
                    var navalDef = FiDeptDefBestNavalTransport.GetValue(deptDef) as NavalTransportDefinition;
                    result.HasNavalTransportName = true;
                    result.NavalTransportName = (navalDef != null && !StaticString.IsNullOrEmpty(navalDef.Name))
                        ? navalDef.Name.ToString()
                        : string.Empty;
                }

                // SiegeUnitHelper.GetSiegeUnitPointCost mutates DepartmentOfTheTreasury.workingCostModifiersToNotProcess.
                // Only invoke strictly on the Sandbox sync thread (never concurrently from HTTP worker threads!).
                if (FiDeptDefBestSiege != null && MiSiegeGetPointCost != null)
                {
                    var siegeDef = FiDeptDefBestSiege.GetValue(deptDef) as UnitDefinition;
                    if (siegeDef == null || StaticString.IsNullOrEmpty(siegeDef.Name))
                    {
                        result.HasAvailableSiegeUnit = true;
                        result.AvailableSiegeUnitName = StaticString.Empty;
                        result.AvailableSiegeUnitCost = FixedPoint.Zero;
                    }
                    else if (HoldsAiApiLock())
                    {
                        object costObj = MiSiegeGetPointCost.Invoke(null, new object[] { siegeDef, simEmpire });
                        if (costObj is FixedPoint siegeCost)
                        {
                            SandboxCostCache.StoreSiegePointCost(viewer, siegeDef.Name.ToString(), siegeCost);
                            result.HasAvailableSiegeUnit = true;
                            result.AvailableSiegeUnitName = siegeDef.Name;
                            result.AvailableSiegeUnitCost = siegeCost;
                        }
                    }
                    else if (SandboxCostCache.TryGetSiegePointCost(viewer, siegeDef.Name.ToString(), out FixedPoint cachedCost))
                    {
                        result.HasAvailableSiegeUnit = true;
                        result.AvailableSiegeUnitName = siegeDef.Name;
                        result.AvailableSiegeUnitCost = cachedCost;
                    }
                }
            }

            if (TryReadProperty(simEmpire, FiMajorAgentCountingTowardHardCap, out FixedPoint curAgents))
            {
                result.HasCurrentAgentCount = true;
                result.CurrentAgentCount = curAgents;
                if (TryReadProperty(simEmpire, FiMajorOverallQueuedAgent, out FixedPoint queuedAgents))
                {
                    result.HasOverallAgentCount = true;
                    result.OverallAgentCount = curAgents + queuedAgents;
                }
            }

            if (FiDeptSciArmyUnitSlotUnlockInfo != null &&
                FiDeptSciArmyUnitSlotUnlockInfo.GetValue(null) is ArmyUnitSlotUnlockInfo[] slotUnlocks)
            {
                result.HasArmyUnitSlotUnlockInfos = true;
                result.ArmyUnitSlotUnlockInfos = (ArmyUnitSlotUnlockInfo[])slotUnlocks.Clone();
            }

            if (TryReadProperty(simEmpire, FiEmpireArmyReinforcementCap, out FixedPoint reinfCap))
            {
                result.HasArmyReinforcementCap = true;
                result.ArmyReinforcementCap = reinfCap;
            }

            if (TryReadProperty(simEmpire, FiMajorKnowledgeStock, out FixedPoint knowledge))
            {
                result.HasKnowledgeStock = true;
                result.KnowledgeStock = knowledge;
            }

            if (FiMajorCapital != null && PiCapitalRefEntity != null && FiSettlementPoolAllocationIndex != null)
            {
                object capRef = FiMajorCapital.GetValue(simEmpire);
                object capEntity = capRef != null ? PiCapitalRefEntity.GetValue(capRef, null) : null;
                if (capEntity == null)
                {
                    result.HasCapitalSettlementIndex = true;
                    result.CapitalSettlementIndex = -1;
                }
                else if (FiSettlementPoolAllocationIndex.GetValue(capEntity) is int capIdx)
                {
                    result.HasCapitalSettlementIndex = true;
                    result.CapitalSettlementIndex = capIdx;
                }
            }
        }

        // Mirrors GameSnapshot.SynchronizeEmpireInfo (IL_10DD..135C) synchronously from L1
        // MajorEmpire.TechnologyQueue.Entity + DepartmentOfScience.Technologies so ZeroRender
        // 1Hz UISnapshots lag never drops CurrentTechnologyInfo mid-turn.
        internal static bool TryReadCurrentTechnologyInfo(int viewer, out CurrentTechnologyL1Reading reading)
        {
            reading = default(CurrentTechnologyL1Reading);
            if (viewer < 0 || FiMajorTechQueueRef == null || PiTechQueueRefEntity == null ||
                FiTechQueueIndices == null || FiDeptSciTechnologies == null || FiTechArrayData == null ||
                FiTechArrayFrame == null || PiTechArrayLength == null || MiDeptSciGetRemainingResearchTurn == null ||
                FiTechDef == null || FiTechState == null || FiTechCost == null || FiTechInvested == null ||
                FiTechEraIndex == null || FiTechOtherEmpireFlag == null || FiTechUnlockInfo == null)
                return false;

            try
            {
                if (!TryGetVerifiedMajorEmpire(viewer, 0UL, out object simEmpire) ||
                    !TryGetBoundDepartment(simEmpire, FiMajorDeptSci, false, out object deptSci))
                    return false;

                object queueRef = FiMajorTechQueueRef.GetValue(simEmpire);
                object queue = queueRef != null ? PiTechQueueRefEntity.GetValue(queueRef, null) : null;
                var indices = queue != null ? FiTechQueueIndices.GetValue(queue) as List<int> : null;
                if (queue == null || indices == null || indices.Count == 0)
                {
                    if (!ReferenceEquals(simEmpire, SandboxAccess.TryGetSimMajorEmpire(viewer)) ||
                        !ReferenceEquals(deptSci, FiMajorDeptSci.GetValue(simEmpire)))
                        return false;
                    reading = new CurrentTechnologyL1Reading { HasActiveTechnology = false };
                    return true;
                }

                int headIdx = indices[0];
                object techsBefore = FiDeptSciTechnologies.GetValue(deptSci);
                if (techsBefore == null ||
                    !(FiTechArrayFrame.GetValue(techsBefore) is int frameBefore) ||
                    !(PiTechArrayLength.GetValue(techsBefore, null) is int techLen) ||
                    !(FiTechArrayData.GetValue(techsBefore) is Array techData) ||
                    headIdx < 0 || headIdx >= techLen || headIdx >= techData.Length)
                    return false;

                object techObj = techData.GetValue(headIdx);
                if (techObj == null) return false;

                var techDef = FiTechDef.GetValue(techObj) as TechnologyDefinition;
                if (techDef == null || StaticString.IsNullOrEmpty(techDef.Name)) return false;

                if (!(FiTechState.GetValue(techObj) is TechnologyStates techState) ||
                    !(FiTechCost.GetValue(techObj) is FixedPoint cost) ||
                    !(FiTechInvested.GetValue(techObj) is FixedPoint invested) ||
                    !(FiTechEraIndex.GetValue(techObj) is int eraIndex) ||
                    !(FiTechOtherEmpireFlag.GetValue(techObj) is int otherFlag) ||
                    !TryReadProperty(simEmpire, FiMajorResearchNet, out FixedPoint researchNet))
                    return false;

                FixedPoint investedPct = cost == FixedPoint.Zero ? FixedPoint.One : (invested / cost);
                FixedPoint gainPct = cost == FixedPoint.Zero ? FixedPoint.Zero : (researchNet / cost);

                object remObj = MiDeptSciGetRemainingResearchTurn.Invoke(deptSci, new object[] { techObj });
                if (!(remObj is int remainingTurns)) return false;

                var rawUnlocks = FiTechUnlockInfo.GetValue(techObj) as UnlockInfo[];
                UnlockInfo[] clonedUnlocks = rawUnlocks != null ? (UnlockInfo[])rawUnlocks.Clone() : null;

                object techsAfter = FiDeptSciTechnologies.GetValue(deptSci);
                if (!ReferenceEquals(simEmpire, SandboxAccess.TryGetSimMajorEmpire(viewer)) ||
                    !ReferenceEquals(deptSci, FiMajorDeptSci.GetValue(simEmpire)) ||
                    techsAfter == null ||
                    !(FiTechArrayFrame.GetValue(techsAfter) is int frameAfter) ||
                    frameAfter != frameBefore)
                    return false;

                reading = new CurrentTechnologyL1Reading
                {
                    HasActiveTechnology = true,
                    TechnologyDefinitionName = techDef.Name,
                    TechnologyState = techState,
                    ResearchCost = cost,
                    ResearchInvestedInPercent = investedPct,
                    ResearchGainInPercent = gainPct,
                    NumberOfRemainingResearchTurn = remainingTurns,
                    TechnologyEraIndex = eraIndex,
                    OtherEmpireContributingFlag = otherFlag,
                    UnlockInfo = clonedUnlocks
                };
                return true;
            }
            catch (Exception)
            {
                SocietyRead.Unavailable();
                return false;
            }
        }
    }
}
