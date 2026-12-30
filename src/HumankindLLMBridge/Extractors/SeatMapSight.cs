using System;
using Amplitude.Mercury.Interop;
using HarmonyLib;

namespace HumankindLLMBridge
{
    // Shared-vision masks describe who receives vision. The maps have already been
    // distributed by VisibilityController. Intersecting a map with a sharing mask
    // instead of the viewer bit would let a recipient see the sender's private tiles.
    internal sealed class SeatMapSight
    {
        internal int? ExplorationBits, VisibilityBits, DetectionBits;
        internal int[] DetectionMap;

        internal static SeatMapSight Read(int viewer, EmpireInfo? row, GameSnapshot.Data ui)
        {
            var result = new SeatMapSight();
            if (viewer < 0 || viewer >= sizeof(int) * 8) return result;
            object controller = SandboxAccess.ReadMapSightController(viewer);
            if (controller == null)
            {
                // PresentationData has no separate BattleDetectionMap. It can
                // report its own sharing masks but cannot prove a detection count.
                if (row.HasValue && row.Value.EmpireIndex == viewer && ui!=null)
                {
                    result.ExplorationBits=row.Value.ExplorationBits;
                    result.VisibilityBits=row.Value.VisibilityBits;
                    result.DetectionBits=row.Value.DetectionBits;
                }
                return result;
            }
            int[] ReadArray(string name)
            {
                try { return AccessTools.Field(controller.GetType(), name)?.GetValue(controller) as int[]; }
                catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
            }
            int? ReadBits(string name)
            {
                int[] bits = ReadArray(name);
                return bits != null && viewer < bits.Length ? (int?)bits[viewer] : null;
            }
            result.ExplorationBits = ReadBits("EmpireExplorationBits");
            result.VisibilityBits = ReadBits("EmpireVisibilityBits");
            result.DetectionBits = ReadBits("EmpireDetectionBits");
            // VisibilityController.IsWorldPositionDetected combines these maps
            // before checking the viewer bit. Capture a private observation.
            var world=ReadArray("DetectionMap");
            var battle=ReadArray("BattleDetectionMap");
            if (world!=null && battle!=null && world.Length==battle.Length &&
                world.Length==Amplitude.Mercury.Interop.AI.Snapshots.Game?.ExplorationMap?.Length)
            {
                var combined=new int[world.Length];
                for(int i=0;i<combined.Length;i++)combined[i]=world[i] | battle[i];
                result.DetectionMap=combined;
            }
            return result;
        }
    }

    internal static partial class SandboxAccess
    {
        internal static object ReadMapSightController(int viewer)
        {
            try
            {
                if (TryGetSimMajorEmpire(viewer) == null || SandboxType == null) return null;
                return AccessTools.Field(SandboxType, "VisibilityController")?.GetValue(null);
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }
    }
}
