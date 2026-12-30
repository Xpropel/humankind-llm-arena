using System;
using System.Collections.Generic;
using System.Reflection;
using Amplitude;
using Amplitude.Framework.Simulation;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Sandbox;
using HarmonyLib;
using HumankindArena.Contracts;
using SimEntityGUID = Amplitude.Mercury.Simulation.SimulationEntityGUID;
using SimFailureFlags = Amplitude.Mercury.Simulation.FailureFlags;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Synchronous L1 simulation accessors for Meta, Era/Culture, Legacy, and Resource facts.
    /// Reads only verified viewer-scoped simulation objects and global Timeline/FameRankingController
    /// state so ZeroRender 1Hz UI snapshot lag never drops or stalls turn-current data.
    /// Never mutates simulation state and never reads any desktop-seat cursor or UI snapshot.
    /// </summary>
    internal static partial class MetaEraL1Facts
    {
        private static readonly Type TSandbox = AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly Type TTimeline = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Timeline");
        private static readonly Type TFameRankingController = AccessTools.TypeByName("Amplitude.Mercury.Simulation.FameRankingController");
        private static readonly Type TSimEntity = AccessTools.TypeByName("Amplitude.Mercury.Simulation.SimulationEntity");
        private static readonly Type TEmpire = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Empire");
        private static readonly Type TMajorEmpire = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");
        private static readonly Type TAgency = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Agency");
        private static readonly Type TDeptDev = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfDevelopment");
        private static readonly Type TDeptRes = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfResources");
        private static readonly Type TDeptSci = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfScience");
        private static readonly Type TTechQueue = AccessTools.TypeByName("Amplitude.Mercury.Simulation.TechnologyQueue");

        private static readonly FieldInfo FiSandboxInstance = AccessTools.Field(typeof(SandboxManager), "Sandbox");
        private static readonly PropertyInfo PiSandboxTurn = TSandbox == null ? null : AccessTools.Property(TSandbox, "Turn");
        private static readonly FieldInfo FiSandboxTimeline = TSandbox == null ? null : AccessTools.Field(TSandbox, "Timeline");
        private static readonly FieldInfo FiTimelineStartEra = TTimeline == null ? null : AccessTools.Field(TTimeline, "StartingEraIndex");
        private static readonly FieldInfo FiTimelineEndEra = TTimeline == null ? null : AccessTools.Field(TTimeline, "EndingEraIndex");
        private static readonly FieldInfo FiSandboxFameRanking = TSandbox == null ? null : AccessTools.Field(TSandbox, "FameRankingController");
        private static readonly FieldInfo FiFameRankingFrame = TFameRankingController == null ? null : AccessTools.Field(TFameRankingController, "FameRankingFrame");
        private static readonly FieldInfo FiFameRankingInfos = TFameRankingController == null ? null : AccessTools.Field(TFameRankingController, "FameRankingInfosPerEmpireIndex");

        private static readonly FieldInfo FiSimGuid = TSimEntity == null ? null : AccessTools.Field(TSimEntity, "GUID");
        private static readonly FieldInfo FiEmpireIsAlive = TEmpire == null ? null : AccessTools.Field(TEmpire, "IsAlive");
        private static readonly FieldInfo FiEmpireFactionDef = TEmpire == null ? null : AccessTools.Field(TEmpire, "FactionDefinition");
        private static readonly PropertyInfo PiEmpireIsReady = TEmpire == null ? null : AccessTools.Property(TEmpire, "IsReady");
        private static readonly PropertyInfo PiEmpireIsLocked = TEmpire == null ? null : AccessTools.Property(TEmpire, "IsLockedByMandatories");
        private static readonly PropertyInfo PiEmpireIsInBattle = TEmpire == null ? null : AccessTools.Property(TEmpire, "IsInBattle");
        private static readonly FieldInfo FiEmpireDeptRes = TEmpire == null ? null : AccessTools.Field(TEmpire, "DepartmentOfResources");

        private static readonly FieldInfo FiMajorDeptDev = TMajorEmpire == null ? null : AccessTools.Field(TMajorEmpire, "DepartmentOfDevelopment");
        private static readonly FieldInfo FiMajorCivilizationInfo = TMajorEmpire == null ? null : AccessTools.Field(TMajorEmpire, "CivilizationInfo");
        private static readonly FieldInfo FiMajorEndGameStatus = TMajorEmpire == null ? null : AccessTools.Field(TMajorEmpire, "EmpireEndGameStatus");
        private static readonly FieldInfo FiMajorFameGainBonus = TMajorEmpire == null ? null : AccessTools.Field(TMajorEmpire, "FameGainBonus");
        private static readonly FieldInfo FiMajorCityCapUpkeep = TMajorEmpire == null ? null : AccessTools.Field(TMajorEmpire, "CulturalInfluenceCityCapUpkeep");
        private static readonly FieldInfo FiMajorRevPointStock = TMajorEmpire == null ? null : AccessTools.Field(TMajorEmpire, "RevolutionPointStock");
        private static readonly FieldInfo FiMajorRevPointNet = TMajorEmpire == null ? null : AccessTools.Field(TMajorEmpire, "RevolutionPointNet");
        private static readonly FieldInfo FiMajorRevTimer = TMajorEmpire == null ? null : AccessTools.Field(TMajorEmpire, "RevolutionTimer");
        private static readonly FieldInfo FiMajorDeptSci = TMajorEmpire == null ? null : AccessTools.Field(TMajorEmpire, "DepartmentOfScience");
        private static readonly FieldInfo FiMajorSumOfPopulation = TMajorEmpire == null ? null : AccessTools.Field(TMajorEmpire, "SumOfPopulation");
        private static readonly FieldInfo FiMajorStability = TMajorEmpire == null ? null : AccessTools.Field(TMajorEmpire, "Stability");
        private static readonly FieldInfo FiMajorStabilityDef = TMajorEmpire == null ? null : AccessTools.Field(TMajorEmpire, "EmpireStabilityDefinition");
        private static readonly FieldInfo FiMajorTurnLastCapitalChanged = TMajorEmpire == null ? null : AccessTools.Field(TMajorEmpire, "TurnWhenLastCapitalChanged");
        private static readonly FieldInfo FiMajorChangeCapitalCooldown = TMajorEmpire == null ? null : AccessTools.Field(TMajorEmpire, "ChangeCapitalCooldown");
        private static readonly FieldInfo FiMajorWonderBoostCultureAffinity = TMajorEmpire == null ? null : AccessTools.Field(TMajorEmpire, "WonderBoostFromCultureAffinity");

        private static readonly FieldInfo FiAgencyEmpire = TAgency == null ? null : AccessTools.Field(TAgency, "Empire");
        private static readonly FieldInfo FiDeptDevMajorEmpire = TDeptDev == null ? null : AccessTools.Field(TDeptDev, "majorEmpire");
        private static readonly FieldInfo FiDeptDevCurrentEraIndex = TDeptDev == null ? null : AccessTools.Field(TDeptDev, "CurrentEraIndex");
        private static readonly MethodInfo MiDeptDevGetCurrentEraDef = TDeptDev == null ? null : AccessTools.Method(TDeptDev, "GetCurrentEraDefinition", Type.EmptyTypes);
        private static readonly FieldInfo FiDeptDevEraStarCatchup = TDeptDev == null ? null : AccessTools.Field(TDeptDev, "EraStarCatchupInfo");

        private static readonly MethodInfo MiResGetCategory = TDeptRes == null ? null : AccessTools.Method(TDeptRes, "GetResourceCategory", new[] { typeof(ResourceType) });
        private static readonly MethodInfo MiResHasAppeared = TDeptRes == null ? null : AccessTools.Method(TDeptRes, "HasResourceAppeared", new[] { typeof(ResourceType) });
        private static readonly MethodInfo MiResIsWondrous = TDeptRes == null ? null : AccessTools.Method(TDeptRes, "IsResourceWondrous", new[] { typeof(ResourceType) });
        private static readonly MethodInfo MiResHaveGodAccess = TDeptRes == null ? null : AccessTools.Method(TDeptRes, "HaveGodAccess", new[] { typeof(ResourceType) });
        private static readonly MethodInfo MiResGetAccess = TDeptRes == null ? null : AccessTools.Method(TDeptRes, "GetResourceAccess", new[] { typeof(ResourceType) });
        private static readonly MethodInfo MiResGetFailureFlags = TDeptRes == null ? null : AccessTools.Method(TDeptRes, "GetResourceFailureFlags", new[] { typeof(ResourceType) });
        private static readonly MethodInfo MiResGetStrategicAccess = TDeptRes == null ? null : AccessTools.Method(TDeptRes, "GetStrategicResourceAccess", Type.EmptyTypes);
        private static readonly MethodInfo MiResGetLuxuryAccess = TDeptRes == null ? null : AccessTools.Method(TDeptRes, "GetLuxuryResourceAccess", Type.EmptyTypes);
        private static readonly FieldInfo FiDeptSciResourceUnlockInfo = TDeptSci == null ? null : AccessTools.Field(TDeptSci, "ResourceUnlockInfo");
        private static readonly FieldInfo FiDeptSciTechQueue = TDeptSci == null ? null : AccessTools.Field(TDeptSci, "TechnologyQueue");
        private static readonly FieldInfo FiTechQueueCurrentStock = TTechQueue == null ? null : AccessTools.Field(TTechQueue, "CurrentResourceStock");

        internal struct LegacyGateSnapshot
        {
            internal object Sandbox;
            internal object Timeline;
            internal object SimEmpire;
            internal object DeptDev;
            internal int StartingEraIndex;
            internal int EndingEraIndex;
            internal int SimCivFrame;
            internal EraSummaryInfo[] SimSummaries;
        }

        internal struct MetaAndEconomyL1Reading
        {
            internal bool? IsReady;
            internal bool? IsLockedByMandatories;
            internal bool? IsInBattle;
            internal bool? IsInRevolution;
            internal string EmpireEndGameStatus;
            internal bool HasFameGainBonus;
            internal float? FameGainBonus;
            internal bool HasCityCapUpkeep;
            internal float? CulturalInfluenceCityCapUpkeep;
            internal bool HasRevolutionPointStock;
            internal float? RevolutionPointStock;
            internal bool HasRevolutionPointNet;
            internal float? RevolutionPointNet;
        }

        internal struct EmpireInfoExtraL1Reading
        {
            internal bool HasPopulationTotal;
            internal FixedPoint PopulationTotal;
            internal bool HasResearchStock;
            internal FixedPoint ResearchStock;
            internal bool HasStrategicResourceAccessCount;
            internal FixedPoint StrategicResourceAccessCount;
            internal bool HasLuxuryResourceAccessCount;
            internal FixedPoint LuxuryResourceAccessCount;
            internal bool HasChangeCapitalRemainingCooldown;
            internal int ChangeCapitalRemainingCooldown;
            internal bool HasEmpireStability;
            internal FixedPoint EmpireStability;
            internal bool HasEmpireStabilityDefinitionName;
            internal string EmpireStabilityDefinitionName;
            internal bool HasRevolutionTimer;
            internal FixedPoint RevolutionTimer;
            internal bool HasCultureAffinityWonderPointsBonus;
            internal FixedPoint CultureAffinityWonderPointsBonus;
            internal bool HasMilitiaUnitName;
            internal string MilitiaUnitName;
            internal bool HasNavalTransportName;
            internal string NavalTransportName;
            internal bool HasAvailableSiegeUnit;
            internal StaticString AvailableSiegeUnitName;
            internal FixedPoint AvailableSiegeUnitCost;
            internal bool HasCurrentAgentCount;
            internal FixedPoint CurrentAgentCount;
            internal bool HasOverallAgentCount;
            internal FixedPoint OverallAgentCount;
            internal bool HasArmyUnitSlotUnlockInfos;
            internal ArmyUnitSlotUnlockInfo[] ArmyUnitSlotUnlockInfos;
            internal bool HasArmyReinforcementCap;
            internal FixedPoint ArmyReinforcementCap;
            internal bool HasKnowledgeStock;
            internal FixedPoint KnowledgeStock;
            internal bool HasCapitalSettlementIndex;
            internal int CapitalSettlementIndex;
        }

        private static bool TryReadProperty(object target, FieldInfo field, out FixedPoint value)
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

        private static bool TryGetVerifiedMajorEmpire(int viewer, ulong expectedGuid, out object simEmpire)
        {
            simEmpire = null;
            if (viewer < 0 || !SandboxManager.IsStarted) return false;
            object actor = SandboxAccess.TryGetSimMajorEmpire(viewer);
            if (actor == null) return false;
            if (expectedGuid != 0UL)
            {
                if (FiSimGuid == null || !(FiSimGuid.GetValue(actor) is SimEntityGUID guid) || (ulong)guid != expectedGuid)
                    return false;
            }
            simEmpire = actor;
            return true;
        }

        private static bool TryGetBoundDepartment(object simEmpire, FieldInfo deptField, bool checkMajorBackRef, out object dept)
        {
            dept = null;
            if (simEmpire == null || deptField == null || FiAgencyEmpire == null) return false;
            object value = deptField.GetValue(simEmpire);
            if (value == null || !ReferenceEquals(FiAgencyEmpire.GetValue(value), simEmpire)) return false;
            if (checkMajorBackRef && (FiDeptDevMajorEmpire == null || !ReferenceEquals(FiDeptDevMajorEmpire.GetValue(value), simEmpire)))
                return false;
            dept = value;
            return true;
        }

        internal static bool TryReadLegacyGate(
            int viewer,
            int expectedTurn,
            ulong expectedGuid,
            int expectedEra,
            StaticString expectedFaction,
            out LegacyGateSnapshot gate)
        {
            gate = default(LegacyGateSnapshot);
            if (viewer < 0 || expectedGuid == 0UL || expectedEra < 0 || StaticString.IsNullOrEmpty(expectedFaction))
                return false;
            try
            {
                if (!SandboxManager.IsStarted) return false;
                object sandbox = FiSandboxInstance?.GetValue(null);
                if (sandbox == null || !(PiSandboxTurn?.GetValue(sandbox, null) is int simTurn) || simTurn != expectedTurn)
                    return false;
                object timeline = FiSandboxTimeline?.GetValue(null);
                if (timeline == null || !(FiTimelineStartEra?.GetValue(timeline) is int startEra) ||
                    !(FiTimelineEndEra?.GetValue(timeline) is int endEra) ||
                    startEra > endEra || expectedEra < startEra || expectedEra > endEra)
                    return false;
                if (!TryGetVerifiedMajorEmpire(viewer, expectedGuid, out object simEmpire))
                    return false;
                if (!(FiEmpireIsAlive?.GetValue(simEmpire) is bool alive) || !alive)
                    return false;
                if (!TryGetBoundDepartment(simEmpire, FiMajorDeptDev, true, out object deptDev))
                    return false;
                if (!(FiDeptDevCurrentEraIndex?.GetValue(deptDev) is int simEra) || simEra != expectedEra)
                    return false;
                EraDefinition eraDef = MiDeptDevGetCurrentEraDef?.Invoke(deptDev, null) as EraDefinition;
                if (eraDef == null || eraDef.EraIndex != expectedEra)
                    return false;
                FactionDefinition factionDef = FiEmpireFactionDef?.GetValue(simEmpire) as FactionDefinition;
                if (factionDef == null || StaticString.IsNullOrEmpty(factionDef.Name) || factionDef.Name != expectedFaction)
                    return false;
                if (!(FiMajorCivilizationInfo?.GetValue(simEmpire) is CivilizationInfo simCiv) ||
                    simCiv.EraSummariesByEraIndex == null ||
                    simCiv.EraSummariesLength < 0 ||
                    simCiv.EraSummariesLength > simCiv.EraSummariesByEraIndex.Length ||
                    expectedEra >= simCiv.EraSummariesLength ||
                    simCiv.EraSummariesByEraIndex[expectedEra].FactionDefinitionName != expectedFaction)
                    return false;

                gate = new LegacyGateSnapshot
                {
                    Sandbox = sandbox,
                    Timeline = timeline,
                    SimEmpire = simEmpire,
                    DeptDev = deptDev,
                    StartingEraIndex = startEra,
                    EndingEraIndex = endEra,
                    SimCivFrame = simCiv.Frame,
                    SimSummaries = simCiv.EraSummariesByEraIndex
                };
                return true;
            }
            catch (Exception)
            {
                SocietyRead.Unavailable();
                return false;
            }
        }

        internal static bool VerifyLegacyGate(
            int viewer,
            int expectedTurn,
            ulong expectedGuid,
            int expectedEra,
            StaticString expectedFaction,
            ref LegacyGateSnapshot gate)
        {
            try
            {
                if (!SandboxManager.IsStarted || gate.Sandbox == null || gate.Timeline == null ||
                    gate.SimEmpire == null || gate.DeptDev == null)
                    return false;
                if (!ReferenceEquals(gate.Sandbox, FiSandboxInstance?.GetValue(null)) ||
                    !(PiSandboxTurn?.GetValue(gate.Sandbox, null) is int simTurn) || simTurn != expectedTurn)
                    return false;
                if (!ReferenceEquals(gate.Timeline, FiSandboxTimeline?.GetValue(null)) ||
                    !(FiTimelineStartEra?.GetValue(gate.Timeline) is int startEra) || startEra != gate.StartingEraIndex ||
                    !(FiTimelineEndEra?.GetValue(gate.Timeline) is int endEra) || endEra != gate.EndingEraIndex)
                    return false;
                if (!ReferenceEquals(gate.SimEmpire, SandboxAccess.TryGetSimMajorEmpire(viewer)) ||
                    !(FiSimGuid?.GetValue(gate.SimEmpire) is SimEntityGUID guid) || (ulong)guid != expectedGuid ||
                    !(FiEmpireIsAlive?.GetValue(gate.SimEmpire) is bool alive) || !alive)
                    return false;
                if (!ReferenceEquals(gate.DeptDev, FiMajorDeptDev?.GetValue(gate.SimEmpire)) ||
                    !ReferenceEquals(FiAgencyEmpire?.GetValue(gate.DeptDev), gate.SimEmpire) ||
                    !ReferenceEquals(FiDeptDevMajorEmpire?.GetValue(gate.DeptDev), gate.SimEmpire) ||
                    !(FiDeptDevCurrentEraIndex?.GetValue(gate.DeptDev) is int simEra) || simEra != expectedEra)
                    return false;
                FactionDefinition factionDef = FiEmpireFactionDef?.GetValue(gate.SimEmpire) as FactionDefinition;
                if (factionDef == null || factionDef.Name != expectedFaction)
                    return false;
                if (!(FiMajorCivilizationInfo?.GetValue(gate.SimEmpire) is CivilizationInfo simCiv) ||
                    simCiv.Frame != gate.SimCivFrame ||
                    !ReferenceEquals(simCiv.EraSummariesByEraIndex, gate.SimSummaries))
                    return false;
                return true;
            }
            catch (Exception)
            {
                SocietyRead.Unavailable();
                return false;
            }
        }

        internal static bool TryReadCurrentEraName(int viewer, ulong expectedGuid, int expectedEraIndex, out string eraName)
        {
            eraName = null;
            if (viewer < 0 || expectedEraIndex < 0) return false;
            try
            {
                if (!TryGetVerifiedMajorEmpire(viewer, expectedGuid, out object simEmpire) ||
                    !TryGetBoundDepartment(simEmpire, FiMajorDeptDev, true, out object deptDev))
                    return false;
                if (!(FiDeptDevCurrentEraIndex?.GetValue(deptDev) is int simEra) || simEra != expectedEraIndex)
                    return false;
                EraDefinition eraDef = MiDeptDevGetCurrentEraDef?.Invoke(deptDev, null) as EraDefinition;
                if (eraDef == null || eraDef.EraIndex != expectedEraIndex || StaticString.IsNullOrEmpty(eraDef.Name))
                    return false;
                if (!ReferenceEquals(simEmpire, SandboxAccess.TryGetSimMajorEmpire(viewer)) ||
                    !ReferenceEquals(deptDev, FiMajorDeptDev.GetValue(simEmpire)) ||
                    !(FiDeptDevCurrentEraIndex.GetValue(deptDev) is int afterEra) || afterEra != expectedEraIndex)
                    return false;
                eraName = eraDef.Name.ToString();
                return true;
            }
            catch (Exception)
            {
                SocietyRead.Unavailable();
                return false;
            }
        }

        // Mirrors GameSnapshot.SynchronizeEmpireInfo (IL_137F..13C6):
        // FactionDefinitionNames[i - 1] = CivilizationInfo.EraSummariesByEraIndex[i].FactionDefinitionName for i >= 1.
        internal static bool TryReadHistoricalFactionNames(
            int viewer,
            ulong expectedGuid,
            int expectedEraIndex,
            StaticString expectedFaction,
            AIEmpire me,
            out List<string> names)
        {
            names = null;
            if (viewer < 0 || expectedEraIndex < 0) return false;
            try
            {
                if (TryGetVerifiedMajorEmpire(viewer, expectedGuid, out object simEmpire) &&
                    TryGetBoundDepartment(simEmpire, FiMajorDeptDev, true, out object deptDev) &&
                    FiDeptDevCurrentEraIndex?.GetValue(deptDev) is int simEra && simEra == expectedEraIndex &&
                    FiMajorCivilizationInfo?.GetValue(simEmpire) is CivilizationInfo before &&
                    before.EraSummariesByEraIndex != null &&
                    before.EraSummariesLength >= 0 &&
                    before.EraSummariesLength <= before.EraSummariesByEraIndex.Length)
                {
                    if (expectedEraIndex >= before.EraSummariesLength ||
                        (!StaticString.IsNullOrEmpty(expectedFaction) &&
                         before.EraSummariesByEraIndex[expectedEraIndex].FactionDefinitionName != expectedFaction))
                    {
                        // Current era slot is inconsistent with expected faction; fail closed on L1 read.
                    }
                    else
                    {
                        var collected = new List<string>();
                        for (int i = 1; i < before.EraSummariesLength; i++)
                        {
                            StaticString fn = before.EraSummariesByEraIndex[i].FactionDefinitionName;
                            if (!StaticString.IsNullOrEmpty(fn))
                                collected.Add(fn.ToString());
                        }
                        if (ReferenceEquals(simEmpire, SandboxAccess.TryGetSimMajorEmpire(viewer)) &&
                            ReferenceEquals(deptDev, FiMajorDeptDev.GetValue(simEmpire)) &&
                            FiMajorCivilizationInfo.GetValue(simEmpire) is CivilizationInfo after &&
                            after.Frame == before.Frame &&
                            ReferenceEquals(after.EraSummariesByEraIndex, before.EraSummariesByEraIndex))
                        {
                            names = collected;
                            return true;
                        }
                    }
                }
            }
            catch (Exception)
            {
                SocietyRead.Unavailable();
            }

            // Secondary synchronous source: AI.Entities.MajorEmpire.CivilizationInfo (copied synchronously in AI sync).
            if (me != null && me.EmpireIndex == viewer && me.EraDefinitionIndex == expectedEraIndex)
            {
                CivilizationInfo history = me.CivilizationInfo;
                EraSummaryInfo[] summaries = history.EraSummariesByEraIndex;
                if (summaries != null && history.EraSummariesLength >= 0 &&
                    history.EraSummariesLength <= summaries.Length &&
                    expectedEraIndex < history.EraSummariesLength &&
                    (StaticString.IsNullOrEmpty(expectedFaction) ||
                     summaries[expectedEraIndex].FactionDefinitionName == expectedFaction))
                {
                    var collected = new List<string>();
                    for (int i = 1; i < history.EraSummariesLength; i++)
                    {
                        StaticString fn = summaries[i].FactionDefinitionName;
                        if (!StaticString.IsNullOrEmpty(fn))
                            collected.Add(fn.ToString());
                    }
                    if (history.Frame == me.CivilizationInfo.Frame &&
                        ReferenceEquals(summaries, me.CivilizationInfo.EraSummariesByEraIndex))
                    {
                        names = collected;
                        return true;
                    }
                }
            }

            return false;
        }

        internal static bool TryReadEraStarCatchupInfo(
            int viewer,
            ulong expectedGuid,
            int expectedEraIndex,
            out EraStarCatchupInfo catchup)
        {
            catchup = default(EraStarCatchupInfo);
            if (viewer < 0 || expectedEraIndex < 0) return false;
            try
            {
                if (!TryGetVerifiedMajorEmpire(viewer, expectedGuid, out object simEmpire) ||
                    !TryGetBoundDepartment(simEmpire, FiMajorDeptDev, true, out object deptDev))
                    return false;
                if (!(FiDeptDevCurrentEraIndex?.GetValue(deptDev) is int simEra) || simEra != expectedEraIndex)
                    return false;
                if (!(FiDeptDevEraStarCatchup?.GetValue(deptDev) is EraStarCatchupInfo before))
                    return false;
                EraStarCatchupInfo copy = before;
                copy.UnlockTurn = before.UnlockTurn != null ? (int[])before.UnlockTurn.Clone() : null;
                if (!ReferenceEquals(simEmpire, SandboxAccess.TryGetSimMajorEmpire(viewer)) ||
                    !ReferenceEquals(deptDev, FiMajorDeptDev.GetValue(simEmpire)) ||
                    !(FiDeptDevCurrentEraIndex.GetValue(deptDev) is int afterEra) || afterEra != expectedEraIndex ||
                    !(FiDeptDevEraStarCatchup.GetValue(deptDev) is EraStarCatchupInfo after) ||
                    after.Frame != before.Frame ||
                    !ReferenceEquals(after.UnlockTurn, before.UnlockTurn))
                    return false;
                catchup = copy;
                return true;
            }
            catch (Exception)
            {
                SocietyRead.Unavailable();
                return false;
            }
        }

        // Mirrors GameSnapshot.SynchronizeEmpireInfo resource loop (IL_0F59..108B):
        // reads viewer's DepartmentOfResources + DepartmentOfScience.ResourceUnlockInfo synchronously.
        internal static bool TryApplyL1ResourceFacts(
            EmpireResourceStateDto resDto,
            int viewer,
            ulong expectedGuid,
            int slot,
            Func<object, string> formatFlags,
            Func<ResourceUnlockInfo, string> formatUnlock,
            out bool hiddenByL1)
        {
            hiddenByL1 = false;
            if (resDto == null || !resDto.HasAppeared || !resDto.IsDiscovered ||
                !SandboxTooltipEvaluators.TryResolveResourceType(resDto, out ResourceType resource))
                return false;
            int index = (int)resource;
            if (index != slot || index < 0 || index >= (int)ResourceType.Count)
                return false;
            if (MiResGetCategory == null || MiResHasAppeared == null || MiResHaveGodAccess == null)
                return false;
            try
            {
                if (!TryGetVerifiedMajorEmpire(viewer, expectedGuid, out object simEmpire) ||
                    !TryGetBoundDepartment(simEmpire, FiEmpireDeptRes, false, out object deptRes))
                    return false;

                object[] resArg = { resource };
                if (!(MiResGetCategory.Invoke(null, resArg) is ResourceCategory category) || category == ResourceCategory.None)
                    return false;
                if (!(MiResHasAppeared.Invoke(deptRes, resArg) is bool hasAppeared))
                    return false;
                if (!hasAppeared || !resDto.IsDiscovered)
                {
                    if (ReferenceEquals(simEmpire, SandboxAccess.TryGetSimMajorEmpire(viewer)) &&
                        ReferenceEquals(deptRes, FiEmpireDeptRes.GetValue(simEmpire)))
                    {
                        hiddenByL1 = true;
                        return true;
                    }
                    return false;
                }
                if (!(MiResHaveGodAccess.Invoke(deptRes, resArg) is bool haveGod))
                    return false;

                bool? isWondrous = null;
                SimFailureFlags? failureFlags = null;
                FixedPoint? accessCount = null;
                ResourceUnlockInfo? unlockInfo = null;

                if (!haveGod)
                {
                    if (MiResIsWondrous != null && MiResIsWondrous.Invoke(deptRes, resArg) is bool wondrous)
                        isWondrous = wondrous;
                    if (MiResGetFailureFlags != null && MiResGetFailureFlags.Invoke(deptRes, resArg) is SimFailureFlags flags)
                        failureFlags = flags;
                    if (MiResGetAccess != null && MiResGetAccess.Invoke(deptRes, resArg) is FixedPoint access)
                        accessCount = access;
                    if (FiDeptSciResourceUnlockInfo?.GetValue(null) is ResourceUnlockInfo[] unlocks &&
                        index >= 0 && index < unlocks.Length &&
                        unlocks[index].ResourceType == resource)
                    {
                        unlockInfo = unlocks[index];
                    }
                }

                if (!ReferenceEquals(simEmpire, SandboxAccess.TryGetSimMajorEmpire(viewer)) ||
                    !ReferenceEquals(deptRes, FiEmpireDeptRes.GetValue(simEmpire)))
                    return false;

                resDto.HaveGodAccess = haveGod;
                if (haveGod) return true;

                if (isWondrous.HasValue) resDto.IsWondrous = isWondrous.Value;
                if (failureFlags.HasValue && formatFlags != null)
                    resDto.ResourceFailureFlags = formatFlags(failureFlags.Value);
                if (accessCount.HasValue)
                {
                    decimal? exactAccess = NativeValue.ExactPrice(accessCount.Value);
                    resDto.TotalAccessCountExact = exactAccess;
                    resDto.TotalAccessCount = (float?)exactAccess;
                }
                if (unlockInfo.HasValue)
                {
                    ResourceUnlockInfo unlock = unlockInfo.Value;
                    resDto.NeedToBeUnlocked = unlock.NeedToBeUnlocked;
                    if (unlock.NeedToBeUnlocked && formatUnlock != null)
                        resDto.UnlockInfo = formatUnlock(unlock);
                }
                return true;
            }
            catch (Exception)
            {
                SocietyRead.Unavailable();
                return false;
            }
        }

        internal static bool TryReadMetaAndEconomy(int viewer, ulong expectedGuid, out MetaAndEconomyL1Reading reading)
        {
            reading = default(MetaAndEconomyL1Reading);
            if (viewer < 0) return false;
            try
            {
                if (!TryGetVerifiedMajorEmpire(viewer, expectedGuid, out object simEmpire))
                    return false;

                var result = default(MetaAndEconomyL1Reading);
                if (PiEmpireIsReady?.GetValue(simEmpire, null) is bool isReady)
                    result.IsReady = isReady;
                if (PiEmpireIsLocked?.GetValue(simEmpire, null) is bool isLocked)
                    result.IsLockedByMandatories = isLocked;
                if (PiEmpireIsInBattle?.GetValue(simEmpire, null) is bool isInBattle)
                    result.IsInBattle = isInBattle;

                // Matches EmpireInfo.get_IsInRevolution(): RevolutionTimer != FixedPoint.MaxValue.
                if (TryReadProperty(simEmpire, FiMajorRevTimer, out FixedPoint revTimer))
                    result.IsInRevolution = revTimer != FixedPoint.MaxValue;

                if (FiMajorEndGameStatus?.GetValue(simEmpire) is EmpireEndGameStatus status &&
                    Enum.IsDefined(typeof(EmpireEndGameStatus), status))
                    result.EmpireEndGameStatus = status.ToString();

                if (TryReadProperty(simEmpire, FiMajorFameGainBonus, out FixedPoint fameBonus))
                {
                    result.HasFameGainBonus = true;
                    result.FameGainBonus = NativeValue.Number(fameBonus);
                }
                if (TryReadProperty(simEmpire, FiMajorCityCapUpkeep, out FixedPoint cityCapUpkeep))
                {
                    result.HasCityCapUpkeep = true;
                    result.CulturalInfluenceCityCapUpkeep = NativeValue.Number(cityCapUpkeep);
                }
                if (TryReadProperty(simEmpire, FiMajorRevPointStock, out FixedPoint revStock))
                {
                    result.HasRevolutionPointStock = true;
                    result.RevolutionPointStock = NativeValue.Number(revStock);
                }
                if (TryReadProperty(simEmpire, FiMajorRevPointNet, out FixedPoint revNet))
                {
                    result.HasRevolutionPointNet = true;
                    result.RevolutionPointNet = NativeValue.Number(revNet);
                }

                if (!ReferenceEquals(simEmpire, SandboxAccess.TryGetSimMajorEmpire(viewer)))
                    return false;
                if (expectedGuid != 0UL && (!(FiSimGuid?.GetValue(simEmpire) is SimEntityGUID afterGuid) || (ulong)afterGuid != expectedGuid))
                    return false;

                reading = result;
                return true;
            }
            catch (Exception)
            {
                SocietyRead.Unavailable();
                return false;
            }
        }

        internal static bool TryReadFameGainBonus(int viewer, out FixedPoint fameGainBonus)
        {
            fameGainBonus = default(FixedPoint);
            if (viewer < 0) return false;
            try
            {
                if (!TryGetVerifiedMajorEmpire(viewer, 0UL, out object simEmpire))
                    return false;
                if (!TryReadProperty(simEmpire, FiMajorFameGainBonus, out FixedPoint bonus))
                    return false;
                if (!ReferenceEquals(simEmpire, SandboxAccess.TryGetSimMajorEmpire(viewer)))
                    return false;
                fameGainBonus = bonus;
                return true;
            }
            catch (Exception)
            {
                SocietyRead.Unavailable();
                return false;
            }
        }

        // Mirrors GameSnapshot.SynchronizeEmpireInfo synchronously from L1 Sandbox.MajorEmpire /
        // DepartmentOfScience.TechnologyQueue / DepartmentOfResources so 1Hz ZeroRender UISnapshots
        // lag never drops or stalls turn-current empire stats.
        internal static bool TryReadEmpireInfoExtra(int viewer, out EmpireInfoExtraL1Reading reading)
        {
            reading = default(EmpireInfoExtraL1Reading);
            if (viewer < 0) return false;
            try
            {
                if (!TryGetVerifiedMajorEmpire(viewer, 0UL, out object simEmpire))
                    return false;

                var result = default(EmpireInfoExtraL1Reading);

                if (TryReadProperty(simEmpire, FiMajorSumOfPopulation, out FixedPoint sumPop))
                {
                    result.HasPopulationTotal = true;
                    result.PopulationTotal = sumPop;
                }

                if (TryGetBoundDepartment(simEmpire, FiMajorDeptSci, false, out object deptSci) &&
                    FiDeptSciTechQueue != null && FiTechQueueCurrentStock != null)
                {
                    object queue = FiDeptSciTechQueue.GetValue(deptSci);
                    if (queue != null && FiTechQueueCurrentStock.GetValue(queue) is FixedPoint resStock)
                    {
                        result.HasResearchStock = true;
                        result.ResearchStock = resStock;
                    }
                }

                if (TryGetBoundDepartment(simEmpire, FiEmpireDeptRes, false, out object deptRes))
                {
                    if (MiResGetStrategicAccess != null && MiResGetStrategicAccess.Invoke(deptRes, null) is FixedPoint stratAcc)
                    {
                        result.HasStrategicResourceAccessCount = true;
                        result.StrategicResourceAccessCount = stratAcc;
                    }
                    if (MiResGetLuxuryAccess != null && MiResGetLuxuryAccess.Invoke(deptRes, null) is FixedPoint luxAcc)
                    {
                        result.HasLuxuryResourceAccessCount = true;
                        result.LuxuryResourceAccessCount = luxAcc;
                    }
                }

                if (FiMajorTurnLastCapitalChanged != null && FiSandboxInstance != null && PiSandboxTurn != null)
                {
                    object sandbox = FiSandboxInstance.GetValue(null);
                    if (sandbox != null &&
                        PiSandboxTurn.GetValue(sandbox, null) is int simTurn &&
                        simTurn >= 0 && simTurn < int.MaxValue &&
                        FiMajorTurnLastCapitalChanged.GetValue(simEmpire) is int lastCapTurn &&
                        lastCapTurn != int.MinValue && lastCapTurn != int.MaxValue &&
                        TryReadProperty(simEmpire, FiMajorChangeCapitalCooldown, out FixedPoint capCdFp) &&
                        NativeValue.Cost(capCdFp))
                    {
                        long remainingLong = (long)lastCapTurn + (long)(int)capCdFp - (long)simTurn;
                        if (remainingLong <= int.MaxValue)
                        {
                            int remaining = remainingLong < 0L ? 0 : (int)remainingLong;
                            result.HasChangeCapitalRemainingCooldown = true;
                            result.ChangeCapitalRemainingCooldown = remaining;
                        }
                    }
                }

                if (TryReadProperty(simEmpire, FiMajorStability, out FixedPoint stabFp))
                {
                    result.HasEmpireStability = true;
                    result.EmpireStability = stabFp;
                }
                if (FiMajorStabilityDef != null)
                {
                    EmpireStabilityDefinition stabDef = FiMajorStabilityDef.GetValue(simEmpire) as EmpireStabilityDefinition;
                    result.HasEmpireStabilityDefinitionName = true;
                    result.EmpireStabilityDefinitionName = (stabDef != null && !StaticString.IsNullOrEmpty(stabDef.Name))
                        ? stabDef.Name.ToString()
                        : string.Empty;
                }

                if (TryReadProperty(simEmpire, FiMajorRevTimer, out FixedPoint revTimerFp))
                {
                    result.HasRevolutionTimer = true;
                    result.RevolutionTimer = revTimerFp;
                }

                if (TryReadProperty(simEmpire, FiMajorWonderBoostCultureAffinity, out FixedPoint wonderBoostFp))
                {
                    result.HasCultureAffinityWonderPointsBonus = true;
                    result.CultureAffinityWonderPointsBonus = wonderBoostFp;
                }

                PopulateEmpireInfoExtraRemainingL1(viewer, simEmpire, ref result);

                if (!ReferenceEquals(simEmpire, SandboxAccess.TryGetSimMajorEmpire(viewer)))
                    return false;

                reading = result;
                return true;
            }
            catch (Exception)
            {
                SocietyRead.Unavailable();
                return false;
            }
        }

        internal static bool TryReadFameRankingInfo(int empireIndex, out FameRankingEmpireInfo info)
        {
            info = default(FameRankingEmpireInfo);
            if (empireIndex < 0 || !SandboxManager.IsStarted) return false;
            try
            {
                object ctrl = FiSandboxFameRanking?.GetValue(null);
                if (ctrl == null || !(FiFameRankingFrame?.GetValue(ctrl) is uint beforeFrame) ||
                    !(FiFameRankingInfos?.GetValue(ctrl) is FameRankingEmpireInfo[] infos) ||
                    empireIndex >= infos.Length)
                    return false;
                FameRankingEmpireInfo row = infos[empireIndex];
                if (row.MajorEmpireIndex != empireIndex) return false;
                if (!ReferenceEquals(ctrl, FiSandboxFameRanking.GetValue(null)) ||
                    !(FiFameRankingFrame.GetValue(ctrl) is uint afterFrame) || afterFrame != beforeFrame ||
                    !ReferenceEquals(infos, FiFameRankingInfos.GetValue(ctrl)))
                    return false;
                info = row;
                return true;
            }
            catch (Exception)
            {
                SocietyRead.Unavailable();
                return false;
            }
        }

        internal static int? ReadFameRankOrNull(int empireIndex, int majorCount)
        {
            if (empireIndex < 0 || majorCount <= 0) return null;
            if (!TryReadFameRankingInfo(empireIndex, out FameRankingEmpireInfo info))
                return null;
            if (info.CurrentFameRank < 0 || info.CurrentFameRank >= majorCount)
                return null;
            return info.CurrentFameRank;
        }

        internal static bool TryReadFameRank(int empireIndex, int majorCount, out int rank)
        {
            int? resolved = ReadFameRankOrNull(empireIndex, majorCount);
            if (resolved.HasValue)
            {
                rank = resolved.Value;
                return true;
            }
            rank = default(int);
            return false;
        }
    }
}
