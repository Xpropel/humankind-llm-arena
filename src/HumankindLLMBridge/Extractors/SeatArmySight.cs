using System;
using System.Reflection;
using Amplitude.Mercury;
using HarmonyLib;
using AIArmy = Amplitude.Mercury.Interop.AI.Entities.Army;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        // Both ArmyInfo.IsInvisible and AI.Army.IsInvisible are initialized against
        // Sandbox.LocalEmpireIndex. AI.Army.IsInvisibleFor can grant a treaty exemption
        // but cannot undo an exemption already applied to the presentation seat.
        // StealthAncillary is a read-only status/embassy query on the actual viewer.
        private static class ArmySightMembers
        {
            private static readonly Type Stealth = AccessTools.TypeByName("Amplitude.Mercury.Simulation.StealthAncillary");
            internal static readonly Type Squadron = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Squadron");
            internal static readonly PropertyInfo SquadronOwner = Squadron == null ? null : AccessTools.Property(Squadron, "EmpireIndex");
            internal static readonly FieldInfo Index = EmpireSimType == null ? null : AccessTools.Field(EmpireSimType, "Index");
            internal static readonly FieldInfo Slot = UnitCollectionSimType == null ? null : AccessTools.Field(UnitCollectionSimType, "PoolAllocationIndex");
            internal static readonly MethodInfo Invisible = Stealth == null || UnitCollectionSimType == null ||
                MajorEmpireSimType == null ? null : AccessTools.Method(Stealth, "IsCollectionInvisible",
                new[] { UnitCollectionSimType, MajorEmpireSimType });
        }

        // An unknown reading must not reveal a contact. The caller separately
        // verifies strategic or tactical tile visibility for the selected seat.
        internal static bool IsArmyInvisibleToViewer(AIArmy army, int viewerEmpireIndex) =>
            ReadSeatConcealment(army, viewerEmpireIndex) != false;

        private static bool? ReadSeatConcealment(AIArmy army, int viewerEmpireIndex)
        {
            if (army == null || army.EmpireIndex < 0 || army.TileIndex < 0 || viewerEmpireIndex < 0 ||
                army.SimulationEntityGUID == 0UL) return null;
            try
            {
                var viewer = SandboxAccess.TryGetSimMajorEmpire(viewerEmpireIndex);
                if (viewer == null || !(ArmySightMembers.Index?.GetValue(viewer) is int seat) ||
                    seat != viewerEmpireIndex) return null;
                ulong id = army.SimulationEntityGUID;
                var entity = SandboxAccess.TryGetSimulationEntity(id);
                if (entity == null || TryGetUnitGuid(entity) != id ||
                    !(ArmySightMembers.Slot?.GetValue(entity) is int slot) || slot < 0 ||
                    !(FiUnitCollectionWorldPos?.GetValue(entity) is WorldPosition position) ||
                    !position.IsWorldPositionValid() || position.ToTileIndex() != army.TileIndex) return null;
                var owner = ArmySimType?.IsInstanceOfType(entity) == true ? PiArmyEmpireIndex :
                    ArmySightMembers.Squadron?.IsInstanceOfType(entity) == true ? ArmySightMembers.SquadronOwner : null;
                if (!(owner?.GetValue(entity, null) is int actual) || actual != army.EmpireIndex) return null;
                return ArmySightMembers.Invisible?.Invoke(null, new object[] { entity, viewer }) is bool hidden
                    ? (bool?)hidden : null;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }
    }
}
