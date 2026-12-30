using System;
using System.Reflection;
using Amplitude;
using Amplitude.Mercury.Data.Simulation;
using HarmonyLib;

namespace HumankindLLMBridge
{
    internal static partial class DiplomacyL1Access
    {
        private static class GrievanceMethods
        {
            // Same read-only overload as DiplomaticRelationDetailInfo.Synchronize: the final
            // argument is a repetition count, not a pool slot or empire index.
            internal static readonly MethodInfo GrievanceMoral = MoralHelperType == null || SimAmbassyType == null ? null :
                AccessTools.Method(MoralHelperType, "GetMoralGainAndLoss", new[]
                {
                    SimAmbassyType, typeof(DiplomaticGrievanceAction), typeof(FixedPoint).MakeByRefType(),
                    typeof(FixedPoint).MakeByRefType(), typeof(int)
                });
            internal static readonly MethodInfo CountUsable = BaseDiplomaticStateType == null ? null :
                AccessTools.Method(BaseDiplomaticStateType, "CheckPrerequisitesFor",
                    new[] { typeof(DiplomaticGrievanceAction), typeof(int) });
            private static readonly Type GrievanceConsulate = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DiplomaticConsulatHelper");
            internal static readonly MethodInfo GrievanceLeverage = GrievanceConsulate == null ? null :
                AccessTools.Method(GrievanceConsulate, "GetDiplomaticGrievanceActionLeverageActionPointGain",
                    new[] { typeof(int), typeof(int), typeof(DiplomaticGrievanceAction) });
        }

        // ComputeLeverageActionInfos sets ActionNotReady by comparing this
        // viewer's embassy record with the simulation turn. No duration is read.
        internal static bool? LeverageUsedInTurn(object viewerAmbassy,int turn)
        {
            if (viewerAmbassy==null || SimAmbassyType==null || !SimAmbassyType.IsInstanceOfType(viewerAmbassy) ||
                turn<0 || Amplitude.Mercury.Interop.AI.Snapshots.Game?.Turn!=turn)return null;
            try
            {
                if (AccessTools.Field(SimAmbassyType,"LastLeverageActionTurn")?.GetValue(viewerAmbassy) is int last &&
                    last<=turn)return last==turn;
            }
            catch { SocietyRead.Unavailable(); }
            return null;
        }

        internal static bool TryGetGrievanceMoral(object viewerAmbassy, DiplomaticGrievanceAction action,
            out FixedPoint viewerDelta, out FixedPoint partnerDelta)
        {
            viewerDelta = partnerDelta = default;
            if (!SnapshotSyncHook.IsOnSandboxSyncThread || viewerAmbassy == null || GrievanceMethods.GrievanceMoral == null || !GrievanceMethods.GrievanceMoral.IsStatic) return false;
            try
            {
                object[] args = { viewerAmbassy, action, FixedPoint.Zero, FixedPoint.Zero, 1 };
                GrievanceMethods.GrievanceMoral.Invoke(null, args);
                viewerDelta = (FixedPoint)args[2];
                partnerDelta = (FixedPoint)args[3];
                return NativeValue.Present(viewerDelta) && NativeValue.Present(partnerDelta);
            }
            catch { SocietyRead.Unavailable(); return false; }
        }

        internal static int? CountViewerGrievances(object relation, int viewer, DiplomaticGrievanceAction action)
        {
            if (!SnapshotSyncHook.IsOnSandboxSyncThread || relation == null || viewer < 0 || GrievanceMethods.CountUsable == null || FiRelationDiplomaticState == null) return null;
            try
            {
                var state = FiRelationDiplomaticState.GetValue(relation);
                if (state != null && GrievanceMethods.CountUsable.Invoke(state, new object[] { action, viewer }) is int count)
                    return SocietyRead.Count(count);
            }
            catch { SocietyRead.Unavailable(); /* A missing preview is not a zero count. */ }
            return null;
        }

        internal static decimal? GrievanceLeverageGain(int viewer, int other, DiplomaticGrievanceAction action)
        {
            if (!SnapshotSyncHook.IsOnSandboxSyncThread || viewer < 0 || other < 0 || viewer == other || GrievanceMethods.GrievanceLeverage == null || !GrievanceMethods.GrievanceLeverage.IsStatic)
                return null;
            try
            {
                var gain = (FixedPoint)GrievanceMethods.GrievanceLeverage.Invoke(null, new object[] { viewer, other, action });
                return NativeValue.ExactPrice(gain);
            }
            catch { SocietyRead.Unavailable(); return null; }
        }
    }
}
