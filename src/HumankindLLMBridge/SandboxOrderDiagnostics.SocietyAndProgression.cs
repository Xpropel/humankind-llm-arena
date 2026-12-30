using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using SimFailureFlags = Amplitude.Mercury.Simulation.FailureFlags;
using DataFailureFlags = Amplitude.Mercury.Data.Simulation.FailureFlags;

namespace HumankindLLMBridge
{
    internal static partial class SandboxOrderDiagnostics
    {
        // All reflection handles for Society & Progression are strictly local to this partial
        // (*SocProg suffix) so static initialization never depends on another partial file's order.
        private static readonly Type MajorEmpireTypeSocProg = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");
        private static readonly Type AgencyTypeSocProg = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Agency");
        private static readonly Type SettlementTypeSocProg = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Settlement");
        private static readonly Type DeptDevTypeSocProg = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfDevelopment");
        private static readonly Type DeptSciTypeSocProg = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfScience");
        private static readonly Type DeptCultureTypeSocProg = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfCulture");
        private static readonly Type DeptReligionTypeSocProg = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfReligion");
        private static readonly Type DeptCommTypeSocProg = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfCommunication");
        private static readonly Type DeptIndustryTypeSocProg = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfIndustry");
        private static readonly Type DeptInteriorTypeSocProg = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfTheInterior");
        private static readonly Type ReligionManagerTypeSocProg = AccessTools.TypeByName("Amplitude.Mercury.Simulation.ReligionManager");
        private static readonly Type ReligionTypeSocProg = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Religion");
        private static readonly Type CultureManagerTypeSocProg = AccessTools.TypeByName("Amplitude.Mercury.Simulation.CultureManager");
        private static readonly Type NarrativeEventTypeSocProg = AccessTools.TypeByName("Amplitude.Mercury.Simulation.NarrativeEvent");
        private static readonly Type NarrativeChoiceTypeSocProg = AccessTools.TypeByName("Amplitude.Mercury.Simulation.NarrativeEventChoice");
        private static readonly Type SandboxTypeSocProg = AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");

        private static readonly FieldInfo FiAgencyEmpireSocProg = FieldSocProg(AgencyTypeSocProg, "Empire");
        private static readonly FieldInfo FiSettlementEmpireSocProg = FieldSocProg(SettlementTypeSocProg, "Empire");
        private static readonly FieldInfo FiEmpireReligionSocProg = FieldSocProg(MajorEmpireTypeSocProg, "Religion");
        private static readonly FieldInfo FiEmpireFactionDefSocProg = FieldSocProg(MajorEmpireTypeSocProg, "FactionDefinition");
        private static readonly FieldInfo FiTurnToggleIndustrySocProg = FieldSocProg(MajorEmpireTypeSocProg, "TurnToggleIndustryMode");
        private static readonly FieldInfo FiTurnToggleScienceSocProg = FieldSocProg(MajorEmpireTypeSocProg, "TurnToggleScienceMode");
        private static readonly FieldInfo FiDeptDevSocProg = FieldSocProg(MajorEmpireTypeSocProg, "DepartmentOfDevelopment");
        private static readonly FieldInfo FiDeptSciSocProg = FieldSocProg(MajorEmpireTypeSocProg, "DepartmentOfScience");
        private static readonly FieldInfo FiDeptCultureSocProg = FieldSocProg(MajorEmpireTypeSocProg, "DepartmentOfCulture");
        private static readonly FieldInfo FiDeptRelSocProg = FieldSocProg(MajorEmpireTypeSocProg, "DepartmentOfReligion");
        private static readonly FieldInfo FiDeptCommSocProg = FieldSocProg(MajorEmpireTypeSocProg, "DepartmentOfCommunication");
        private static readonly FieldInfo FiDeptIndustrySocProg = FieldSocProg(MajorEmpireTypeSocProg, "DepartmentOfIndustry");
        private static readonly FieldInfo FiDeptInteriorSocProg = FieldSocProg(MajorEmpireTypeSocProg, "DepartmentOfTheInterior");

        private static readonly FieldInfo FiDeptDevMajorSocProg = FieldSocProg(DeptDevTypeSocProg, "majorEmpire");
        private static readonly FieldInfo FiDeptDevCivicsSocProg = FieldSocProg(DeptDevTypeSocProg, "Civics");
        private static readonly FieldInfo FiCivicsDataSocProg = FieldSocProg(FiDeptDevCivicsSocProg?.FieldType, "Data");
        private static readonly PropertyInfo PiCivicsLengthSocProg = FiDeptDevCivicsSocProg?.FieldType?.GetProperty("Length", BindingFlags.Instance | BindingFlags.Public);
        private static readonly FieldInfo FiDeptDevNextFactionsSocProg = FieldSocProg(DeptDevTypeSocProg, "NextFactionInfos");
        private static readonly FieldInfo FiDeptSciMajorSocProg = FieldSocProg(DeptSciTypeSocProg, "majorEmpire");
        private static readonly FieldInfo FiDeptCultureMajorSocProg = FieldSocProg(DeptCultureTypeSocProg, "majorEmpire");
        private static readonly FieldInfo FiDeptRelMajorSocProg = FieldSocProg(DeptReligionTypeSocProg, "majorEmpire");
        private static readonly FieldInfo FiDeptIndustryMajorSocProg = FieldSocProg(DeptIndustryTypeSocProg, "majorEmpire");
        private static readonly FieldInfo FiDeptInteriorMajorSocProg = FieldSocProg(DeptInteriorTypeSocProg, "majorEmpire");

        private static readonly FieldInfo FiReligionCurrentTierSocProg = FieldSocProg(ReligionTypeSocProg, "CurrentTierIndex");
        private static readonly FieldInfo FiReligionAffinityDefSocProg = FieldSocProg(ReligionTypeSocProg, "CurrentAffinityDefinition");
        private static readonly FieldInfo FiReligionLeaderSocProg = FieldSocProg(ReligionTypeSocProg, "Leader");
        private static readonly FieldInfo FiSandboxReligionMgrSocProg = FieldSocProg(SandboxTypeSocProg, "ReligionManager");
        private static readonly FieldInfo FiSandboxCultureMgrSocProg = FieldSocProg(SandboxTypeSocProg, "CultureManager");
        private static readonly FieldInfo FiCultureOsmosisPoolSocProg = FieldSocProg(CultureManagerTypeSocProg, "CulturalOsmosisEventInfoPool");
        private static readonly FieldInfo FiNarrativeEventEmpireSocProg = FieldSocProg(NarrativeEventTypeSocProg, "MajorEmpire");
        private static readonly FieldInfo FiNarrativeEventChoicesSocProg = FieldSocProg(NarrativeEventTypeSocProg, "NarrativeEventChoices");
        private static readonly FieldInfo FiNarrativeChoiceFailureFlagsSocProg = FieldSocProg(NarrativeChoiceTypeSocProg, "FailureFlags");

        private static readonly MethodInfo MiValidateActivateCivicSocProg = MethodSocProg(DeptDevTypeSocProg, "ValidateOrderActivateCivic", typeof(OrderActivateCivic));
        private static readonly MethodInfo MiValidateCancelCivicSocProg = MethodSocProg(DeptDevTypeSocProg, "ValidateOrderCancelCivic", typeof(OrderCancelCivic));
        private static readonly MethodInfo MiGetCivicIndexSocProg = MethodSocProg(DeptDevTypeSocProg, "GetCivicIndex", typeof(StaticString));
        private static readonly MethodInfo MiFillCivicActivateFlagsSocProg = MethodSocProg(DeptDevTypeSocProg, "FillCivicActivateFailureFlags", typeof(int), typeof(CivicActionFailureFlag).MakeByRefType());
        private static readonly MethodInfo MiFillCivicCancelFlagsSocProg = MethodSocProg(DeptDevTypeSocProg, "FillCivicCancelFailureFlags", typeof(int), typeof(CivicActionFailureFlag).MakeByRefType());

        private static readonly MethodInfo MiValidateChangeFactionSocProg = MethodSocProg(DeptDevTypeSocProg, "ValidateOrderChangeFaction", typeof(OrderChangeFaction));
        private static readonly MethodInfo MiValidateConfirmChangeFactionSocProg = MethodSocProg(DeptDevTypeSocProg, "ValidateOrderConfirmChangeFaction", typeof(OrderConfirmChangeFaction));
        private static readonly MethodInfo MiValidateCancelChangeFactionSocProg = MethodSocProg(DeptDevTypeSocProg, "ValidateOrderCancelChangeFaction", typeof(OrderCancelChangeFaction));
        private static readonly MethodInfo MiComputeFactionStatusSocProg = MethodSocProg(DeptDevTypeSocProg, "ComputeFactionStatus", typeof(FactionDefinition));

        private static readonly MethodInfo MiValidateCreateFirstReligionSocProg = MethodSocProg(DeptReligionTypeSocProg, "ValidateOrderCreateFirstReligion", typeof(OrderCreateFirstReligion));
        private static readonly MethodInfo MiValidateChooseNextTenetSocProg = MethodSocProg(DeptReligionTypeSocProg, "ValidateOrderChooseNextTenet", typeof(OrderChooseNextTenet));
        private static readonly MethodInfo MiValidateChangeReligionSocProg = MethodSocProg(DeptReligionTypeSocProg, "ValidateOrderChangeReligion", typeof(OrderChangeReligion));
        // ReligionFailureFlags (tenet/state-religion legality) is strictly distinct from EmpireMiscFlags (HasUnlockedReligion=1024, IsAtheist=16384, IsSecular=32768).
        private static readonly MethodInfo MiCanChangeReligionSocProg = MethodSocProg(DeptReligionTypeSocProg, "CanChangeReligion", typeof(int), typeof(ReligionFailureFlags).MakeByRefType());
        private static readonly MethodInfo MiFillNextTenetTierFlagsSocProg = MethodSocProg(DeptReligionTypeSocProg, "FillLocalReligionCanChooseNextTenetTierFailureFlags", Type.EmptyTypes);
        private static readonly MethodInfo MiFillNextTenetFlagsSocProg = MethodSocProg(DeptReligionTypeSocProg, "FillLocalReligionCanChooseNextTenetFailureFlags", typeof(int), typeof(int));
        private static readonly MethodInfo MiGetTenetIndexSocProg = MethodSocProg(ReligionManagerTypeSocProg, "GetTenetIndex", typeof(StaticString));
        private static readonly MethodInfo MiCanPickReligionAffinitySocProg = MethodSocProg(ReligionManagerTypeSocProg, "CanPickReligionAffinity", typeof(ReligionAffinityDefinition), typeof(ReligionFailureFlags).MakeByRefType());

        private static readonly MethodInfo MiValidateEnqueueTechSocProg = MethodSocProg(DeptSciTypeSocProg, "ValidateOrderEnqueueTechnology", typeof(OrderEnqueueTechnology));
        private static readonly MethodInfo MiValidateRemoveTechByNameSocProg = MethodSocProg(DeptSciTypeSocProg, "ValidateOrderRemoveTechnologyByName", typeof(OrderRemoveTechnologyByName));
        private static readonly MethodInfo MiValidateRemoveTechAtSocProg = MethodSocProg(DeptSciTypeSocProg, "ValidateOrderRemoveTechnologyAt", typeof(OrderRemoveTechnologyAt));
        private static readonly MethodInfo MiValidateMoveTechSocProg = MethodSocProg(DeptSciTypeSocProg, "ValidateOrderMoveTechnologyInQueue", typeof(OrderMoveTechnologyInQueue));

        private static readonly MethodInfo MiValidateToggleIndustryModeSocProg = MethodSocProg(DeptIndustryTypeSocProg, "ValidateOrderToggleIndustryModeAt", typeof(OrderToggleIndustryModeAt));
        private static readonly MethodInfo MiValidateToggleScienceModeSocProg = MethodSocProg(DeptSciTypeSocProg, "ValidateOrderToggleScienceModeAt", typeof(OrderToggleScienceModeAt));
        private static readonly MethodInfo MiGetCityModeFailureFlagsSocProg = MethodSocProg(DeptInteriorTypeSocProg, "GetCityModeFailureFlags", typeof(CityFlags), SettlementTypeSocProg, typeof(int));

        private static readonly MethodInfo MiValidateDiscardOsmosisSocProg = MethodSocProg(DeptCultureTypeSocProg, "ValidateOrderDiscardCulturalOsmosisEvent", typeof(OrderDiscardCulturalOsmosisEvent));
        private static readonly MethodInfo MiValidatePurchaseOsmosisSocProg = MethodSocProg(DeptCultureTypeSocProg, "ValidateOrderPurchaseCulturalOsmosisEvent", typeof(OrderPurchaseCulturalOsmosisEvent));
        private static readonly MethodInfo MiInvestorGlobalFailuresSocProg = MethodSocProg(DeptCultureTypeSocProg, "GetResourceDepositInvestmentGlobalFailures", typeof(FixedPoint).MakeByRefType());
        private static readonly MethodInfo MiInvestorPerDepositSocProg = MethodSocProg(DeptCultureTypeSocProg, "ComputeResourceDepositInvestmentInfos", typeof(int), typeof(ResourceDepositInvestmentInfo).MakeByRefType());

        private static readonly MethodInfo MiValidateNarrativeChoiceSocProg = MethodSocProg(DeptCommTypeSocProg, "ValidateOrderMakeNarrativeEventChoice", typeof(OrderMakeNarrativeEventChoice));

        private static FieldInfo FieldSocProg(Type type, string name) =>
            type == null ? null : AccessTools.Field(type, name);

        private static MethodInfo MethodSocProg(Type type, string name, params Type[] signature) =>
            type == null || signature.Any(t => t == null) ? null : AccessTools.Method(type, name, signature);

        private static object ReadEntitySocProg(object reference) =>
            reference?.GetType().GetProperty("Entity", BindingFlags.Instance | BindingFlags.Public)?.GetValue(reference, null);

        private static object OwnAgencySocProg(object owner, FieldInfo departmentField, FieldInfo majorField = null)
        {
            if (owner == null || departmentField == null || FiAgencyEmpireSocProg == null) return null;
            var agency = departmentField.GetValue(owner);
            if (agency == null || !ReferenceEquals(FiAgencyEmpireSocProg.GetValue(agency), owner)) return null;
            if (majorField != null && !ReferenceEquals(majorField.GetValue(agency), owner)) return null;
            return agency;
        }

        private static object OwnsSettlementSocProg(object owner, ulong settlementGuid)
        {
            if (owner == null || settlementGuid == 0UL || SettlementTypeSocProg == null || FiSettlementEmpireSocProg == null) return null;
            var city = SandboxAccess.TryGetSimulationEntity(settlementGuid);
            if (city == null || !SettlementTypeSocProg.IsInstanceOfType(city)) return null;
            return ReferenceEquals(ReadEntitySocProg(FiSettlementEmpireSocProg.GetValue(city)), owner) ? city : null;
        }

        private static void AddReadingSocProg(List<OrderValidationReading> rows, string source, bool? accepted, List<EngineFlags> masks = null)
        {
            if (!accepted.HasValue && (masks == null || masks.Count == 0)) return;
            rows.Add(new OrderValidationReading { Source = source, Accepted = accepted, Masks = masks });
        }

        private static void AddMaskSocProg(List<OrderValidationReading> rows, string source, object rawMask, bool? accepted = null)
        {
            var mask = rawMask as EngineFlags ?? NativeFlags.Read(rawMask);
            AddReadingSocProg(rows, source, accepted, mask == null ? null : new List<EngineFlags> { mask });
        }

        private static void InvokeVerdictSocProg(List<OrderValidationReading> rows, string source, object agency, MethodInfo method, object order)
        {
            if (agency == null || method == null || method.ReturnType != typeof(bool)) return;
            if (InvokeSync(method, agency, new[] { order }) is bool accepted)
                AddReadingSocProg(rows, source, accepted);
        }

        internal static void ReadSocietyAndProgression(List<OrderValidationReading> rows, int seat, Order order)
        {
            if (rows == null || seat < 0 || order == null) return;
            var owner = SandboxAccess.TryGetSimMajorEmpire(seat);
            if (owner == null) return;

            switch (order)
            {
                case OrderActivateCivic x:
                    ReadCivicSocProg(rows, owner, x, x.CivicName, cancel: false);
                    break;
                case OrderCancelCivic x:
                    ReadCivicSocProg(rows, owner, x, x.CivicName, cancel: true);
                    break;
                case OrderCreateFirstReligion x:
                    InvokeVerdictSocProg(rows, "DepartmentOfReligion.ValidateOrderCreateFirstReligion",
                        OwnAgencySocProg(owner, FiDeptRelSocProg, FiDeptRelMajorSocProg),
                        MiValidateCreateFirstReligionSocProg, x);
                    break;
                case OrderChooseNextTenet x:
                    ReadChooseNextTenetSocProg(rows, owner, x);
                    break;
                case OrderChangeReligion x:
                    ReadChangeReligionSocProg(rows, seat, owner, x);
                    break;
                case OrderEnqueueTechnology x:
                    InvokeVerdictSocProg(rows, "DepartmentOfScience.ValidateOrderEnqueueTechnology",
                        OwnAgencySocProg(owner, FiDeptSciSocProg, FiDeptSciMajorSocProg),
                        MiValidateEnqueueTechSocProg, x);
                    break;
                case OrderRemoveTechnologyByName x:
                    InvokeVerdictSocProg(rows, "DepartmentOfScience.ValidateOrderRemoveTechnologyByName",
                        OwnAgencySocProg(owner, FiDeptSciSocProg, FiDeptSciMajorSocProg),
                        MiValidateRemoveTechByNameSocProg, x);
                    break;
                case OrderRemoveTechnologyAt x:
                    InvokeVerdictSocProg(rows, "DepartmentOfScience.ValidateOrderRemoveTechnologyAt",
                        OwnAgencySocProg(owner, FiDeptSciSocProg, FiDeptSciMajorSocProg),
                        MiValidateRemoveTechAtSocProg, x);
                    break;
                case OrderMoveTechnologyInQueue x:
                    InvokeVerdictSocProg(rows, "DepartmentOfScience.ValidateOrderMoveTechnologyInQueue",
                        OwnAgencySocProg(owner, FiDeptSciSocProg, FiDeptSciMajorSocProg),
                        MiValidateMoveTechSocProg, x);
                    break;
                case OrderChangeFaction x:
                    ReadChangeFactionSocProg(rows, owner, x);
                    break;
                case OrderConfirmChangeFaction x:
                    InvokeVerdictSocProg(rows, "DepartmentOfDevelopment.ValidateOrderConfirmChangeFaction",
                        OwnAgencySocProg(owner, FiDeptDevSocProg, FiDeptDevMajorSocProg),
                        MiValidateConfirmChangeFactionSocProg, x);
                    break;
                case OrderCancelChangeFaction x:
                    InvokeVerdictSocProg(rows, "DepartmentOfDevelopment.ValidateOrderCancelChangeFaction",
                        OwnAgencySocProg(owner, FiDeptDevSocProg, FiDeptDevMajorSocProg),
                        MiValidateCancelChangeFactionSocProg, x);
                    break;
                case OrderDiscardCulturalOsmosisEvent x:
                    ReadOsmosisSocProg(rows, seat, owner, x, x.CulturalOsmosisEventIndex, purchase: false);
                    break;
                case OrderPurchaseCulturalOsmosisEvent x:
                    ReadOsmosisSocProg(rows, seat, owner, x, x.CulturalOsmosisEventIndex, purchase: true);
                    break;
                case OrderToggleIndustryModeAt x:
                    ReadCityModeSocProg(rows, owner, x, (ulong)x.SettlementGUID, CityFlags.IndustryMode, isScience: false);
                    break;
                case OrderToggleScienceModeAt x:
                    ReadCityModeSocProg(rows, owner, x, (ulong)x.SettlementGUID, CityFlags.ScienceMode, isScience: true);
                    break;
                case OrderResourceDepositInvestment x:
                    ReadDepositInvestmentSocProg(rows, seat, owner, x.DepositIndex);
                    break;
                case OrderResourceDepositInvestmentBuyout x:
                    ReadDepositInvestmentSocProg(rows, seat, owner, x.DepositIndex);
                    break;
                case OrderMakeNarrativeEventChoice x:
                    ReadNarrativeChoiceSocProg(rows, owner, x);
                    break;
            }
        }

        private static bool IsCivicIndexInBoundsSocProg(object deptDev, int civicIndex)
        {
            if (civicIndex < 0 || deptDev == null || FiDeptDevCivicsSocProg == null || FiCivicsDataSocProg == null) return false;
            var civics = FiDeptDevCivicsSocProg.GetValue(deptDev);
            if (civics == null || !(FiCivicsDataSocProg.GetValue(civics) is Array data) || civicIndex >= data.Length) return false;
            if (PiCivicsLengthSocProg?.GetValue(civics, null) is int length && civicIndex >= length) return false;
            return true;
        }

        private static void ReadCivicSocProg(List<OrderValidationReading> rows, object owner, Order order, StaticString civicName, bool cancel)
        {
            var dept = OwnAgencySocProg(owner, FiDeptDevSocProg, FiDeptDevMajorSocProg);
            if (dept == null) return;
            InvokeVerdictSocProg(rows,
                cancel ? "DepartmentOfDevelopment.ValidateOrderCancelCivic" : "DepartmentOfDevelopment.ValidateOrderActivateCivic",
                dept,
                cancel ? MiValidateCancelCivicSocProg : MiValidateActivateCivicSocProg,
                order);

            if (MiGetCivicIndexSocProg == null || !(MiGetCivicIndexSocProg.Invoke(dept, new object[] { civicName }) is int civicIndex) ||
                !IsCivicIndexInBoundsSocProg(dept, civicIndex))
                return;

            var flagMethod = cancel ? MiFillCivicCancelFlagsSocProg : MiFillCivicActivateFlagsSocProg;
            if (flagMethod == null) return;
            object[] args = { civicIndex, CivicActionFailureFlag.None };
            object flagResult;
            if (!SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() => { flagMethod.Invoke(dept, args); return args[1]; }, out flagResult))
                return;
            AddMaskSocProg(rows,
                cancel ? "DepartmentOfDevelopment.FillCivicCancelFailureFlags" : "DepartmentOfDevelopment.FillCivicActivateFailureFlags",
                flagResult);
        }

        private static void ReadChooseNextTenetSocProg(List<OrderValidationReading> rows, object owner, OrderChooseNextTenet order)
        {
            var dept = OwnAgencySocProg(owner, FiDeptRelSocProg, FiDeptRelMajorSocProg);
            if (dept == null) return;
            InvokeVerdictSocProg(rows, "DepartmentOfReligion.ValidateOrderChooseNextTenet", dept, MiValidateChooseNextTenetSocProg, order);

            var religion = ReadEntitySocProg(FiEmpireReligionSocProg?.GetValue(owner));
            if (religion == null)
            {
                if (MiFillNextTenetTierFlagsSocProg != null)
                {
                    var tierFlags = MiFillNextTenetTierFlagsSocProg.Invoke(dept, null);
                    AddMaskSocProg(rows, "DepartmentOfReligion.FillLocalReligionCanChooseNextTenetTierFailureFlags", tierFlags);
                }
                return;
            }

            var religionMgr = FiSandboxReligionMgrSocProg?.GetValue(null);
            if (religionMgr != null && MiGetTenetIndexSocProg != null && MiFillNextTenetFlagsSocProg != null &&
                FiReligionCurrentTierSocProg?.GetValue(religion) is int currentTier &&
                MiGetTenetIndexSocProg.Invoke(religionMgr, new object[] { order.TenetName }) is int tenetIndex)
            {
                var tenetFlags = MiFillNextTenetFlagsSocProg.Invoke(dept, new object[] { tenetIndex, currentTier + 1 });
                AddMaskSocProg(rows, "DepartmentOfReligion.FillLocalReligionCanChooseNextTenetFailureFlags", tenetFlags);
            }

            if (StaticString.IsNullOrEmpty(order.ReligionAffinity) || religionMgr == null || MiCanPickReligionAffinitySocProg == null)
                return;
            if (!ReferenceEquals(ReadEntitySocProg(FiReligionLeaderSocProg?.GetValue(religion)), owner))
                return;
            var currentAffinity = FiReligionAffinityDefSocProg?.GetValue(religion) as ReligionAffinityDefinition;
            if (currentAffinity != null && currentAffinity.Name == order.ReligionAffinity)
                return;
            var affinityDb = Databases.GetDatabase<ReligionAffinityDefinition>(false);
            if (affinityDb != null && affinityDb.TryGetValue(order.ReligionAffinity, out var affinityDef) && affinityDef != null)
            {
                object[] args = { affinityDef, ReligionFailureFlags.None };
                var accepted = MiCanPickReligionAffinitySocProg.Invoke(religionMgr, args) as bool?;
                AddMaskSocProg(rows, "ReligionManager.CanPickReligionAffinity", args[1], accepted);
            }
        }

        internal static bool IsKnownReligionSocProg(int seat, int religionIndex)
        {
            var majors = AISnapshots.Game?.MajorEmpires;
            AIEmpire me = null;
            if (majors != null)
            {
                for (int i = 0; i < majors.Length; i++)
                {
                    if (majors[i] != null && majors[i].EmpireIndex == seat)
                    {
                        me = majors[i];
                        break;
                    }
                }
            }
            var relSnap = AISnapshots.Religion;
            if (me == null || relSnap == null || relSnap.ReligionInfo.Data == null ||
                religionIndex < 0 || religionIndex >= relSnap.ReligionInfo.Length ||
                religionIndex >= relSnap.ReligionInfo.Data.Length)
                return false;

            var ri = relSnap.ReligionInfo[religionIndex];
            if (ri.ReligionStatus!=ReligionStatuses.Active && religionIndex!=me.ReligionIndex)return false;
            if (religionIndex == me.ReligionIndex || ri.LeaderEmpireIndex == seat)
                return true;
            if (me.CanChangeStateReligionPerReligion != null &&
                religionIndex < me.CanChangeStateReligionPerReligion.Length &&
                me.CanChangeStateReligionPerReligion[religionIndex] == ReligionFailureFlags.None)
                return true;
            var perEmpire = relSnap.ReligionEmpireInfoPerEmpirePerReligion;
            if (perEmpire != null && seat >= 0 && seat < perEmpire.Length)
            {
                var local = perEmpire[seat];
                if (local != null && religionIndex < local.Length &&
                    (local[religionIndex].FollowersCount > 0 || local[religionIndex].InfluencedTerritoriesCount > 0))
                    return true;
            }
            if (ri.ChosenTenetIndexes.Data != null && ri.ChosenTenetIndexes.Length > 0 && relSnap.TenetInfo.Data != null)
            {
                int chosenLen = System.Math.Min(ri.ChosenTenetIndexes.Length, ri.ChosenTenetIndexes.Data.Length);
                int tenetLen = System.Math.Min(relSnap.TenetInfo.Length, relSnap.TenetInfo.Data.Length);
                for (int i = 0; i < chosenLen; i++)
                {
                    int tIdx = ri.ChosenTenetIndexes.Data[i];
                    if (tIdx >= 0 && tIdx < tenetLen && relSnap.TenetInfo[tIdx].TierIndex > 0)
                        return true;
                }
            }
            return false;
        }

        private static void ReadChangeReligionSocProg(List<OrderValidationReading> rows, int seat, object owner, OrderChangeReligion order)
        {
            var dept = OwnAgencySocProg(owner, FiDeptRelSocProg, FiDeptRelMajorSocProg);
            if (dept == null || !CityRead.Locked(() => IsKnownReligionSocProg(seat, order.ReligionIndex))) return;

            InvokeVerdictSocProg(rows, "DepartmentOfReligion.ValidateOrderChangeReligion", dept, MiValidateChangeReligionSocProg, order);
            if (MiCanChangeReligionSocProg == null) return;
            object[] args = { order.ReligionIndex, ReligionFailureFlags.None };
            var accepted = MiCanChangeReligionSocProg.Invoke(dept, args) as bool?;
            AddMaskSocProg(rows, "DepartmentOfReligion.CanChangeReligion", args[1], accepted);
        }

        private static bool IsSeatFactionCandidateSocProg(object owner, object deptDev, StaticString factionName)
        {
            if (StaticString.IsNullOrEmpty(factionName)) return false;
            if (FiEmpireFactionDefSocProg?.GetValue(owner) is FactionDefinition currentDef && currentDef.Name == factionName)
                return true;
            if (!(FiDeptDevNextFactionsSocProg?.GetValue(deptDev) is PoolAllocator<NextFactionInfo> pool))
                return false;
            for (int i = 0; i < pool.Capacity; i++)
            {
                var row = pool[i];
                if (row.PoolAllocationIndex >= 0 && row.FactionDefinitionName == factionName)
                    return true;
            }
            return false;
        }

        private static void ReadChangeFactionSocProg(List<OrderValidationReading> rows, object owner, OrderChangeFaction order)
        {
            if (order.IgnoreFactionStatus) return;
            var dept = OwnAgencySocProg(owner, FiDeptDevSocProg, FiDeptDevMajorSocProg);
            if (dept == null) return;

            InvokeVerdictSocProg(rows, "DepartmentOfDevelopment.ValidateOrderChangeFaction", dept, MiValidateChangeFactionSocProg, order);
            if (MiComputeFactionStatusSocProg == null || !IsSeatFactionCandidateSocProg(owner, dept, order.NextFactionName))
                return;
            var factionDb = Databases.GetDatabase<FactionDefinition>(false);
            if (factionDb != null && factionDb.TryGetValue(order.NextFactionName, out var factionDef) && factionDef != null)
            {
                var status = MiComputeFactionStatusSocProg.Invoke(dept, new object[] { factionDef });
                AddMaskSocProg(rows, "DepartmentOfDevelopment.ComputeFactionStatus", status);
            }
        }

        private static void ReadOsmosisSocProg(List<OrderValidationReading> rows, int seat, object owner, Order order, int eventIndex, bool purchase)
        {
            var dept = OwnAgencySocProg(owner, FiDeptCultureSocProg, FiDeptCultureMajorSocProg);
            if (dept == null || eventIndex < 0) return;
            var cultureMgr = FiSandboxCultureMgrSocProg?.GetValue(null);
            if (cultureMgr == null || !(FiCultureOsmosisPoolSocProg?.GetValue(cultureMgr) is PoolAllocator<CulturalOsmosisEventInfo> pool))
                return;
            if (eventIndex >= pool.Capacity) return;

            var info = pool[eventIndex];
            if (info.PoolAllocationIndex != eventIndex || info.ReceivingEmpireIndex != seat)
                return;
            if (OwnsSettlementSocProg(owner, info.SettlementSimulationEntityGUID) == null)
                return;

            InvokeVerdictSocProg(rows,
                purchase ? "DepartmentOfCulture.ValidateOrderPurchaseCulturalOsmosisEvent" : "DepartmentOfCulture.ValidateOrderDiscardCulturalOsmosisEvent",
                dept,
                purchase ? MiValidatePurchaseOsmosisSocProg : MiValidateDiscardOsmosisSocProg,
                order);

            SimFailureFlags nativeMask = purchase ? info.AcceptFailureFlags : info.DiscardFailureFlags;
            AddMaskSocProg(rows,
                purchase ? "CulturalOsmosisEventInfo.AcceptFailureFlags" : "CulturalOsmosisEventInfo.DiscardFailureFlags",
                nativeMask);
        }

        private static void ReadCityModeSocProg(List<OrderValidationReading> rows, object owner, Order order, ulong settlementGuid, CityFlags modeFlag, bool isScience)
        {
            var settlement = OwnsSettlementSocProg(owner, settlementGuid);
            if (settlement == null) return;

            var modeDept = isScience
                ? OwnAgencySocProg(owner, FiDeptSciSocProg, FiDeptSciMajorSocProg)
                : OwnAgencySocProg(owner, FiDeptIndustrySocProg, FiDeptIndustryMajorSocProg);
            InvokeVerdictSocProg(rows,
                isScience ? "DepartmentOfScience.ValidateOrderToggleScienceModeAt" : "DepartmentOfIndustry.ValidateOrderToggleIndustryModeAt",
                modeDept,
                isScience ? MiValidateToggleScienceModeSocProg : MiValidateToggleIndustryModeSocProg,
                order);

            var interior = OwnAgencySocProg(owner, FiDeptInteriorSocProg, FiDeptInteriorMajorSocProg);
            var turnField = isScience ? FiTurnToggleScienceSocProg : FiTurnToggleIndustrySocProg;
            if (interior == null || MiGetCityModeFailureFlagsSocProg == null || turnField == null ||
                !(turnField.GetValue(owner) is int turnToggle))
                return;

            var flags = InvokeSync(MiGetCityModeFailureFlagsSocProg, interior, new object[] { modeFlag, settlement, turnToggle });
            AddMaskSocProg(rows, "DepartmentOfTheInterior.GetCityModeFailureFlags", flags);
        }

        private static bool IsObservedInvestmentDepositSocProg(int seat, int depositIndex)
        {
            var game = AISnapshots.Game;
            var world = AISnapshots.World;
            if (game?.MajorEmpires == null || world?.ResourceDeposits == null || world.Tiles == null ||
                world.TileInfo == null || world.Territories == null ||
                depositIndex < 0 || depositIndex >= world.ResourceDeposits.Length)
                return false;

            AIEmpire me = null;
            for (int i = 0; i < game.MajorEmpires.Length; i++)
            {
                if (game.MajorEmpires[i] != null && game.MajorEmpires[i].EmpireIndex == seat)
                {
                    me = game.MajorEmpires[i];
                    break;
                }
            }
            if (me?.Resources == null || !me.IsAlive) return false;

            var deposit = world.ResourceDeposits[depositIndex];
            int tile = deposit.TileIndex;
            if (tile < 0 || tile >= world.Tiles.Length || tile >= world.TileInfo.Length ||
                world.Tiles[tile].ResourceDepositIndex != depositIndex)
                return false;

            int territoryIndex = world.TileInfo[tile].TerritoryIndex;
            if (territoryIndex < 0 || territoryIndex >= world.Territories.Length) return false;
            var territory = world.Territories[territoryIndex];
            if (territory?.ResourceDeposits == null || (int)territory.TerritoryIndex != territoryIndex) return false;

            int matches = 0;
            for (int i = 0; i < territory.ResourceDeposits.Length; i++)
            {
                var row = territory.ResourceDeposits[i];
                if (row.TileIndex != tile) continue;
                if (row.Resource != deposit.Resource || ++matches != 1) return false;
            }
            if (matches != 1) return false;

            int resourceIdx = (int)deposit.Resource;
            if (resourceIdx < 0 || resourceIdx >= me.Resources.Length ||
                !me.Resources[resourceIdx].HasAppeared || !me.Resources[resourceIdx].IsDiscovered)
                return false;

            if (!game.IsPositionExploredFor(tile, seat)) return false;
            int? tileOwner = territory.Settlement?.Empire?.EmpireIndex;
            bool ownTerritory = tileOwner.HasValue && tileOwner.Value == seat;
            return ownTerritory || game.IsPositionVisibleFor(tile, seat);
        }

        private static void ReadDepositInvestmentSocProg(List<OrderValidationReading> rows, int seat, object owner, int depositIndex)
        {
            var dept = OwnAgencySocProg(owner, FiDeptCultureSocProg, FiDeptCultureMajorSocProg);
            if (dept == null || MiInvestorGlobalFailuresSocProg == null) return;

            object[] globalArgs = { FixedPoint.MaxValue };
            object globalRes;
            if (SnapshotSyncHook.IsOffSyncFallbackCaptureActive)
                globalRes = MiInvestorGlobalFailuresSocProg.Invoke(dept, globalArgs);
            else if (!SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() => MiInvestorGlobalFailuresSocProg.Invoke(dept, globalArgs), out globalRes))
                return;
            if (!(globalRes is AffinityActionFailureFlags globalFlags))
                return;
            AddMaskSocProg(rows, "DepartmentOfCulture.GetResourceDepositInvestmentGlobalFailures", globalFlags);

            if (globalFlags != AffinityActionFailureFlags.None || MiInvestorPerDepositSocProg == null ||
                !CityRead.Locked(() => IsObservedInvestmentDepositSocProg(seat, depositIndex)))
                return;

            object[] depositArgs = { depositIndex, default(ResourceDepositInvestmentInfo) };
            bool ranPerDeposit;
            if (SnapshotSyncHook.IsOffSyncFallbackCaptureActive)
            {
                MiInvestorPerDepositSocProg.Invoke(dept, depositArgs);
                ranPerDeposit = true;
            }
            else
            {
                ranPerDeposit = SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() =>
                {
                    MiInvestorPerDepositSocProg.Invoke(dept, depositArgs);
                    return true;
                }, out bool invoked) && invoked;
            }
            if (!ranPerDeposit || !(depositArgs[1] is ResourceDepositInvestmentInfo info)) return;

            var masks = new List<EngineFlags>();
            var simMask = NativeFlags.Read(info.FailureFlags);
            if (simMask != null) masks.Add(simMask);
            var affinityMask = NativeFlags.Read(info.AffinityFailureFlags);
            if (affinityMask != null) masks.Add(affinityMask);
            AddReadingSocProg(rows, "DepartmentOfCulture.ComputeResourceDepositInvestmentInfos", null, masks);
        }

        private static void ReadNarrativeChoiceSocProg(List<OrderValidationReading> rows, object owner, OrderMakeNarrativeEventChoice order)
        {
            if (NarrativeEventTypeSocProg == null || FiNarrativeEventEmpireSocProg == null) return;
            var evt = SandboxAccess.TryGetRawSimulationEntityObject((ulong)order.NarrativeEventGUID);
            if (evt == null || !NarrativeEventTypeSocProg.IsInstanceOfType(evt) ||
                !ReferenceEquals(FiNarrativeEventEmpireSocProg.GetValue(evt), owner))
                return;

            InvokeVerdictSocProg(rows, "DepartmentOfCommunication.ValidateOrderMakeNarrativeEventChoice",
                OwnAgencySocProg(owner, FiDeptCommSocProg),
                MiValidateNarrativeChoiceSocProg, order);

            if (order.Choice < 0 || FiNarrativeEventChoicesSocProg == null || FiNarrativeChoiceFailureFlagsSocProg == null)
                return;
            if (!(FiNarrativeEventChoicesSocProg.GetValue(evt) is Array choices) || order.Choice >= choices.Length)
                return;
            var choiceObj = choices.GetValue(order.Choice);
            if (choiceObj != null && FiNarrativeChoiceFailureFlagsSocProg.GetValue(choiceObj) is DataFailureFlags choiceFlags)
                AddMaskSocProg(rows, "NarrativeEventChoice.FailureFlags", choiceFlags);
        }
    }
}
