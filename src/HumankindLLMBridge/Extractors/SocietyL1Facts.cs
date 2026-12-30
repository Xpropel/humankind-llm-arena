using System;
using System.Reflection;
using Amplitude;
using Amplitude.Framework.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Sandbox;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using UISnapshots = Amplitude.Mercury.Interop.Snapshots;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Synchronous L1 Simulation.MajorEmpire readers for Domain 6 (Civics costs &amp; affordability)
    /// and Domain 7 (Religion StateReligionHolySiteCount &amp; EmpireDioceseCount).
    /// Mirrors Amplitude.Mercury.Interop.GameSnapshot.SynchronizeEmpireInfo IL verbatim so
    /// ZeroRender 1Hz PresentationData lag never drops or overwrites live simulation values.
    /// </summary>
    internal static class SocietyL1Facts
    {
        private static readonly Type SimEntityType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.SimulationEntity");
        private static readonly Type SimEmpireType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Empire");
        private static readonly Type SimMajorEmpireType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");
        private static readonly Type SimAgencyType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Agency");
        private static readonly Type DeptDevType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfDevelopment");
        private static readonly Type DeptCultureType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfCulture");

        private static readonly FieldInfo FiEntityGuid = SimEntityType != null
            ? AccessTools.Field(SimEntityType, "GUID") : null;
        private static readonly FieldInfo FiEmpireIndex = SimEmpireType != null
            ? AccessTools.Field(SimEmpireType, "Index") : null;
        private static readonly FieldInfo FiEmpireDioceses = SimEmpireType != null
            ? AccessTools.Field(SimEmpireType, "EmpireDioceses") : null;

        private static readonly FieldInfo FiDeptDevelopment = SimMajorEmpireType != null
            ? AccessTools.Field(SimMajorEmpireType, "DepartmentOfDevelopment") : null;
        private static readonly FieldInfo FiDeptCulture = SimMajorEmpireType != null
            ? AccessTools.Field(SimMajorEmpireType, "DepartmentOfCulture") : null;
        private static readonly FieldInfo FiStateReligionHolySiteCount = SimMajorEmpireType != null
            ? AccessTools.Field(SimMajorEmpireType, "StateReligionHolySiteCount") : null;

        private static readonly FieldInfo FiAgencyEmpire = SimAgencyType != null
            ? AccessTools.Field(SimAgencyType, "Empire") : null;
        private static readonly FieldInfo FiAgencyDisposed = SimAgencyType != null
            ? AccessTools.Field(SimAgencyType, "disposed") : null;

        private static readonly FieldInfo FiDeptDevMajor = DeptDevType != null
            ? AccessTools.Field(DeptDevType, "majorEmpire") : null;
        private static readonly MethodInfo MiGetEnactCivicInfluenceCost = DeptDevType != null
            ? AccessTools.Method(DeptDevType, "GetEnactCivicInfluenceCost", Type.EmptyTypes) : null;
        private static readonly MethodInfo MiGetCancelCivicInfluenceCost = DeptDevType != null
            ? AccessTools.Method(DeptDevType, "GetCancelCivicInfluenceCost", Type.EmptyTypes) : null;

        private static readonly FieldInfo FiDeptCultureMajor = DeptCultureType != null
            ? AccessTools.Field(DeptCultureType, "majorEmpire") : null;
        private static readonly MethodInfo MiCanAffordWithInfluence = DeptCultureType != null
            ? AccessTools.Method(DeptCultureType, "CanAffordWithInfluence", new[] { typeof(FixedPoint) }) : null;

        private static bool TryGetVerifiedSimMajorEmpire(AIEmpire me, out object simMajor)
        {
            simMajor = null;
            if (me == null || me.EmpireIndex < 0 || !SandboxManager.IsStarted ||
                SimMajorEmpireType == null || FiEntityGuid == null || FiEmpireIndex == null)
                return false;

            ulong expectedGuid = (ulong)me.SimulationEntityGUID;
            if (expectedGuid == 0UL)
                return false;

            object candidate = SandboxAccess.TryGetSimMajorEmpire(me.EmpireIndex);
            if (!MatchesIdentity(candidate, me.EmpireIndex, expectedGuid))
                return false;

            simMajor = candidate;
            return true;
        }

        private static bool MatchesIdentity(object simMajor, int expectedIndex, ulong expectedGuid)
        {
            if (simMajor == null || SimMajorEmpireType == null || !SimMajorEmpireType.IsInstanceOfType(simMajor))
                return false;
            if (!(FiEmpireIndex.GetValue(simMajor) is int simIndex) || simIndex != expectedIndex)
                return false;
            if (!(FiEntityGuid.GetValue(simMajor) is SimulationEntityGUID simGuid) || (ulong)simGuid != expectedGuid)
                return false;
            return true;
        }

        private static bool IsBoundAgency(object agency, FieldInfo majorField, object simMajor)
        {
            if (agency == null || simMajor == null || FiAgencyEmpire == null || majorField == null)
                return false;
            if (FiAgencyDisposed != null && FiAgencyDisposed.GetValue(agency) is bool isDisposed && isDisposed)
                return false;
            return ReferenceEquals(FiAgencyEmpire.GetValue(agency), simMajor) &&
                   ReferenceEquals(majorField.GetValue(agency), simMajor);
        }

        /// <summary>
        /// Reads live enact/cancel civic influence costs and exact native affordability directly from L1
        /// DepartmentOfDevelopment and DepartmentOfCulture (same calls as GameSnapshot.SynchronizeEmpireInfo).
        /// </summary>
        internal static bool TryReadCivicCostsAndAffordability(
            AIEmpire me,
            out FixedPoint enactCost,
            out FixedPoint cancelCost,
            out bool canAffordEnact,
            out bool canAffordCancel)
        {
            enactCost = default(FixedPoint);
            cancelCost = default(FixedPoint);
            canAffordEnact = false;
            canAffordCancel = false;

            if (FiDeptDevelopment == null || FiDeptCulture == null ||
                MiGetEnactCivicInfluenceCost == null || MiGetCancelCivicInfluenceCost == null ||
                MiCanAffordWithInfluence == null)
                return false;

            if (!SnapshotSyncHook.IsOnSandboxSyncThread)
            {
                if (me != null && me.EmpireIndex >= 0 &&
                    SandboxCostCache.TryGetCivicCosts(me.EmpireIndex, out var cached))
                {
                    enactCost = cached.EnactCost;
                    cancelCost = cached.CancelCost;
                    canAffordEnact = cached.CanAffordEnact;
                    canAffordCancel = cached.CanAffordCancel;
                    return true;
                }
                return false;
            }

            try
            {
                if (!TryGetVerifiedSimMajorEmpire(me, out object simMajor))
                    return false;

                object deptDev = FiDeptDevelopment.GetValue(simMajor);
                object deptCulture = FiDeptCulture.GetValue(simMajor);
                if (!IsBoundAgency(deptDev, FiDeptDevMajor, simMajor) ||
                    !IsBoundAgency(deptCulture, FiDeptCultureMajor, simMajor))
                    return false;

                object rawEnact = MiGetEnactCivicInfluenceCost.Invoke(deptDev, null);
                object rawCancel = MiGetCancelCivicInfluenceCost.Invoke(deptDev, null);
                if (!(rawEnact is FixedPoint enactFp) || !(rawCancel is FixedPoint cancelFp) ||
                    !NativeValue.Present(enactFp) || !NativeValue.Present(cancelFp))
                    return false;

                object rawCanEnact = MiCanAffordWithInfluence.Invoke(deptCulture, new object[] { enactFp });
                object rawCanCancel = MiCanAffordWithInfluence.Invoke(deptCulture, new object[] { cancelFp });
                if (!(rawCanEnact is bool canEnact) || !(rawCanCancel is bool canCancel))
                    return false;

                ulong expectedGuid = (ulong)me.SimulationEntityGUID;
                if (!ReferenceEquals(simMajor, SandboxAccess.TryGetSimMajorEmpire(me.EmpireIndex)) ||
                    !MatchesIdentity(simMajor, me.EmpireIndex, expectedGuid) ||
                    !ReferenceEquals(deptDev, FiDeptDevelopment.GetValue(simMajor)) ||
                    !ReferenceEquals(deptCulture, FiDeptCulture.GetValue(simMajor)) ||
                    !IsBoundAgency(deptDev, FiDeptDevMajor, simMajor) ||
                    !IsBoundAgency(deptCulture, FiDeptCultureMajor, simMajor))
                    return false;

                enactCost = enactFp;
                cancelCost = cancelFp;
                canAffordEnact = canEnact;
                canAffordCancel = canCancel;
                SandboxCostCache.StoreCivicCosts(me.EmpireIndex, new SandboxCostCache.CivicCostEntry
                {
                    EnactCost = enactFp,
                    CancelCost = cancelFp,
                    CanAffordEnact = canEnact,
                    CanAffordCancel = canCancel
                });
                return true;
            }
            catch (Exception)
            {
                SocietyRead.Unavailable();
                return false;
            }
        }

        /// <summary>
        /// Reads live StateReligionHolySiteCount (MajorEmpire.StateReligionHolySiteCount.Value cast to int)
        /// and EmpireDioceseCount (Empire.EmpireDioceses.Count via BaseReference.Count) directly from L1
        /// Simulation.MajorEmpire (same reads as GameSnapshot.SynchronizeEmpireInfo).
        /// </summary>
        internal static bool TryReadReligionCounts(
            AIEmpire me,
            out int? stateReligionHolySiteCount,
            out int? empireDioceseCount)
        {
            stateReligionHolySiteCount = null;
            empireDioceseCount = null;

            if (FiStateReligionHolySiteCount == null && FiEmpireDioceses == null)
                return false;

            try
            {
                if (!TryGetVerifiedSimMajorEmpire(me, out object simMajor))
                    return false;

                int? holySites = null;
                if (FiStateReligionHolySiteCount != null &&
                    FiStateReligionHolySiteCount.GetValue(simMajor) is EditableProperty holySiteProp)
                {
                    FixedPoint fp = holySiteProp.Value;
                    if (NativeValue.Present(fp))
                    {
                        int count = (int)fp;
                        if (count >= 0)
                            holySites = count;
                    }
                }

                int? dioceses = null;
                if (FiEmpireDioceses != null &&
                    FiEmpireDioceses.GetValue(simMajor) is BaseReference dioceseCollection)
                {
                    int count = dioceseCollection.Count;
                    if (count >= 0)
                        dioceses = count;
                }

                ulong expectedGuid = (ulong)me.SimulationEntityGUID;
                if (!ReferenceEquals(simMajor, SandboxAccess.TryGetSimMajorEmpire(me.EmpireIndex)) ||
                    !MatchesIdentity(simMajor, me.EmpireIndex, expectedGuid))
                    return false;

                stateReligionHolySiteCount = holySites;
                empireDioceseCount = dioceses;
                return stateReligionHolySiteCount.HasValue || empireDioceseCount.HasValue;
            }
            catch (Exception)
            {
                SocietyRead.Unavailable();
                return false;
            }
        }

        /// <summary>
        /// Guards fallback reads from PresentationData EmpireInfo so stale-turn or cross-empire
        /// UI snapshots are never consumed when synchronous L1 reads are unavailable.
        /// </summary>
        internal static bool IsCurrentTurnUiInfo(EmpireInfo? uiInfo, AIEmpire me, int expectedTurn)
        {
            if (!uiInfo.HasValue || me == null || me.EmpireIndex < 0)
                return false;

            EmpireInfo ui = uiInfo.Value;
            ulong expectedGuid = (ulong)me.SimulationEntityGUID;
            if (ui.EmpireIndex != me.EmpireIndex ||
                expectedGuid == 0UL ||
                (ulong)ui.SimulationEntityGuid != expectedGuid)
                return false;

            var uiGameData = UISnapshots.GameSnapshot?.PresentationData;
            return uiGameData != null && uiGameData.CurrentTurn == expectedTurn;
        }
    }
}
