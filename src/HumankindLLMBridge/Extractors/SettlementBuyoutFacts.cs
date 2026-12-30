using System;
using System.Reflection;
using Amplitude;
using HarmonyLib;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        private static readonly Type InteriorDepartment = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfTheInterior");
        private static readonly Type NativeSettlement = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Settlement");
        private static readonly FieldInfo InteriorOfEmpire = AccessTools.Field(
            AccessTools.TypeByName("Amplitude.Mercury.Simulation.Empire"), "DepartmentOfTheInterior");
        private static readonly MethodInfo NativePublicOrderGain = InteriorDepartment != null && NativeSettlement != null
            ? AccessTools.Method(InteriorDepartment, "GetSettlementPublicOrderGain", new[] { NativeSettlement }) : null;

        // Native UI provides a scaled fraction. The department returns points before that division.
        internal static void ReadNativePublicOrderGain(SettlementCompleteState dto, int viewerEmpireIndex)
        {
            var m = dto?.LiveMeasures;
            // The UI fraction has already passed through a fixed-point division. It
            // cannot reconstruct the department's exact points, including small changes.
            if (m == null || viewerEmpireIndex < 0 || dto.SettlementGuid == 0 ||
                NativePublicOrderGain == null || InteriorOfEmpire == null ||
                !SnapshotSyncHook.IsOnSandboxSyncThread) return;
            try
            {
                var owner = SandboxAccess.TryGetSimMajorEmpire(viewerEmpireIndex);
                var city = SandboxAccess.TryGetSimulationEntity(dto.SettlementGuid);
                if (!OwnsLiveSettlement(city,owner)) return;
                var interior = InteriorOfEmpire.GetValue(owner);
                if (interior != null && NativePublicOrderGain.Invoke(interior,new object[]{city}) is FixedPoint gain &&
                    ReferenceEquals(owner,SandboxAccess.TryGetSimMajorEmpire(viewerEmpireIndex)) &&
                    ReferenceEquals(city,SandboxAccess.TryGetSimulationEntity(dto.SettlementGuid)) && OwnsLiveSettlement(city,owner))
                    m.NativePublicOrderGainPoints = NativeValue.Exact(gain);
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); }
        }
    }
}
