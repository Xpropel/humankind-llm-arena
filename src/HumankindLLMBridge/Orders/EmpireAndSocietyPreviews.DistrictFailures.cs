using System;
using System.Reflection;
using Math = System.Math;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using HarmonyLib;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        private static FieldInfo ExtDfField(Type t, string name) => t != null ? AccessTools.Field(t, name) : null;

        private static readonly Type ExtDfSandboxType = AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox"),
            ExtDfWorldType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.World"),
            ExtDfMajorEmpireSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire"),
            ExtDfNatProjSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.NationalProject"),
            ExtDfDistrictSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.District"),
            ExtDfSimEvaluatorType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.SimulationEvaluator");

        private static readonly FieldInfo FiExtDfSandboxWorld = ExtDfField(ExtDfSandboxType, "World"),
            FiExtDfSandboxMajorEmpires = ExtDfField(ExtDfSandboxType, "MajorEmpires"),
            FiExtDfWorldConstructionInfoMap = ExtDfField(ExtDfWorldType, "ConstructionInfoMap"),
            FiExtDfWorldConstructionInfo = ExtDfField(ExtDfWorldType, "ConstructionInfo"),
            FiExtDfMajorNationalProjects = ExtDfField(ExtDfMajorEmpireSimType, "NationalProjects"),
            FiExtDfNatProjExclusionRadius = ExtDfField(ExtDfNatProjSimType, "ExclusionRadius"),
            FiExtDfNatProjDistrict = ExtDfField(ExtDfNatProjSimType, "District"),
            FiExtDfDistrictWorldPos = ExtDfField(ExtDfDistrictSimType, "WorldPosition");

        private static readonly PropertyInfo PiExtDfNatProjDistrictEntity = FiExtDfNatProjDistrict != null
            ? FiExtDfNatProjDistrict.FieldType.GetProperty("Entity", BindingFlags.Public | BindingFlags.Instance)
            : null;

        private static readonly MethodInfo MiExtDfComputeEmpireWideConstructionRadius = ExtDfSimEvaluatorType != null
            ? AccessTools.Method(ExtDfSimEvaluatorType, "ComputeEmpireWideConstructionRadius", new[] { typeof(NationalProjectDefinition), typeof(int) })
            : null;

        private static DistrictPlacementFailureFlags ResolveMissingDepositFlag(ExtensionDistrictDefinition distDef)
        {
            if (distDef != null)
            {
                var poi = distDef.PointOfInterestPrerequisite;
                switch (poi.Constraint)
                {
                    case Amplitude.Mercury.Data.Simulation.Prerequisites.PointOfInterestPrerequisite.POIConstraint.AnyStrategicDeposit:
                        return DistrictPlacementFailureFlags.POIPrerequisiteAnyStrategicDeposit;
                    case Amplitude.Mercury.Data.Simulation.Prerequisites.PointOfInterestPrerequisite.POIConstraint.AnyLuxuryDeposit:
                        return DistrictPlacementFailureFlags.POIPrerequisiteAnyLuxuryDeposit;
                    case Amplitude.Mercury.Data.Simulation.Prerequisites.PointOfInterestPrerequisite.POIConstraint.AnyResourceDeposit:
                        return DistrictPlacementFailureFlags.POIPrerequisiteAnyResourceDeposit;
                    case Amplitude.Mercury.Data.Simulation.Prerequisites.PointOfInterestPrerequisite.POIConstraint.Authorized:
                        return DistrictPlacementFailureFlags.POIPrerequisiteInvalid;
                }
            }
            return DistrictPlacementFailureFlags.POIPrerequisiteAnyStrategicDeposit;
        }

        private static int? ComputeNationalProjectExclusionRadius(NationalProjectDefinition natDef, int viewer)
        {
            if (natDef == null)
                return null;
            // Synchronous L1 evaluator primary (avoids 1Hz PresentationData lag in ZeroRender).
            int? l1Radius = CompleteHumanStateExtractor.EvaluateNationalProjectExclusionRadiusL1(natDef, viewer);
            if (l1Radius.HasValue)
                return l1Radius.Value;
            if (MiExtDfComputeEmpireWideConstructionRadius == null)
                return null;
            try
            {
                if (SnapshotSyncHook.TryExecuteOnSandboxSyncThread(
                        () => MiExtDfComputeEmpireWideConstructionRadius.Invoke(null, new object[] { natDef, viewer }),
                        out object raw) && raw is int r && r >= 0)
                    return r;
            }
            catch { CaptureDiagnostics.Unavailable(); }
            return null;
        }

        private static DistrictPlacementFailureFlags StripUnrevealedDepositPoiFlags(
            ExtensionDistrictDefinition distDef, DistrictPlacementFailureFlags flags)
        {
            const DistrictPlacementFailureFlags noDepositOracleMask =
                DistrictPlacementFailureFlags.POIPrerequisiteNoResourceDeposit |
                DistrictPlacementFailureFlags.POIPrerequisiteNoStrategicDeposit |
                DistrictPlacementFailureFlags.POIPrerequisiteNoLuxuryDeposit;
            flags &= ~noDepositOracleMask;
            if (distDef != null &&
                distDef.PointOfInterestPrerequisite.Constraint ==
                Amplitude.Mercury.Data.Simulation.Prerequisites.PointOfInterestPrerequisite.POIConstraint.Forbidden)
            {
                flags &= ~DistrictPlacementFailureFlags.POIPrerequisiteInvalid;
            }
            return flags;
        }

        private static bool HasUnexploredTileInNationalProjectRadius(
            int viewer, int centerTile, int exclusionRadius,
            Amplitude.Mercury.Interop.AI.GameSnapshot game, Amplitude.Mercury.Interop.AI.WorldSnapshot world)
        {
            if (game == null || world?.Tiles == null || game.ExplorationMap == null ||
                centerTile < 0 || centerTile >= world.Tiles.Length || centerTile >= game.ExplorationMap.Length)
                return false;
            if (!game.IsPositionExploredFor(centerTile, viewer))
                return true;
            if (exclusionRadius <= 0)
                return false;
            int[] radiusBuf = null;
            int radiusCount = 0;
            if (!WorldPosition.TryFillNeighboursInRadius(centerTile, exclusionRadius, ref radiusBuf, ref radiusCount) ||
                radiusBuf == null || radiusCount <= 0)
                return false;
            int count = Math.Min(radiusCount, radiusBuf.Length);
            for (int k = 0; k < count; k++)
            {
                int nTile = radiusBuf[k];
                if (nTile >= 0 && nTile < world.Tiles.Length && nTile < game.ExplorationMap.Length &&
                    !game.IsPositionExploredFor(nTile, viewer))
                    return true;
            }
            return false;
        }

        private static bool LiveHasVisibleConstructionOrProjectCoveringTile(
            int viewer, int tile, bool tileVisible,
            Amplitude.Mercury.Interop.AI.GameSnapshot game, Amplitude.Mercury.Interop.AI.WorldSnapshot world)
        {
            if (game == null || world?.Tiles == null || tile < 0 || tile >= world.Tiles.Length)
                return false;
            try
            {
                object simWorld = FiExtDfSandboxWorld != null ? FiExtDfSandboxWorld.GetValue(null) : null;
                var map = simWorld != null && FiExtDfWorldConstructionInfoMap != null
                    ? FiExtDfWorldConstructionInfoMap.GetValue(simWorld) as int[]
                    : null;
                var pool = simWorld != null && FiExtDfWorldConstructionInfo != null
                    ? FiExtDfWorldConstructionInfo.GetValue(simWorld) as PoolAllocator<ConstructionInfo>
                    : null;
                if (map != null && pool != null && tile < map.Length)
                {
                    int slot = map[tile];
                    if (slot >= 0 && slot < pool.Capacity)
                    {
                        var info = pool[slot];
                        if (info.PoolAllocationIndex == slot && info.IsInQueue &&
                            (info.EmpireIndex == viewer || tileVisible))
                            return true;
                    }
                }
            }
            catch { CaptureDiagnostics.Unavailable(); }

            try
            {
                var majors = FiExtDfSandboxMajorEmpires != null ? FiExtDfSandboxMajorEmpires.GetValue(null) as Array : null;
                if (majors != null && FiExtDfMajorNationalProjects != null && FiExtDfNatProjExclusionRadius != null &&
                    FiExtDfNatProjDistrict != null && PiExtDfNatProjDistrictEntity != null && FiExtDfDistrictWorldPos != null)
                {
                    for (int e = 0; e < majors.Length; e++)
                    {
                        object maj = majors.GetValue(e);
                        if (maj == null) continue;
                        var projects = SandboxAccess.ReadReferenceCollection(FiExtDfMajorNationalProjects.GetValue(maj));
                        for (int p = 0; p < projects.Count; p++)
                        {
                            object np = projects[p];
                            if (np == null) continue;
                            object distRef = FiExtDfNatProjDistrict.GetValue(np);
                            object dist = distRef != null ? PiExtDfNatProjDistrictEntity.GetValue(distRef, null) : null;
                            if (dist == null || !(FiExtDfDistrictWorldPos.GetValue(dist) is WorldPosition projPos) ||
                                !projPos.IsWorldPositionValid())
                                continue;
                            if (!(FiExtDfNatProjExclusionRadius.GetValue(np) is int rad) || rad < 0)
                                continue;
                            if (projPos.GetDistance(tile) > rad) continue;
                            if (e == viewer) return true;
                            int projTile = projPos.ToTileIndex();
                            if (projTile >= 0 && projTile < world.Tiles.Length &&
                                game.ExplorationMap != null && projTile < game.ExplorationMap.Length &&
                                game.VisibilityMap != null && projTile < game.VisibilityMap.Length &&
                                game.IsPositionExploredFor(projTile, viewer) &&
                                game.IsPositionVisibleFor(projTile, viewer))
                                return true;
                        }
                    }
                }
            }
            catch { CaptureDiagnostics.Unavailable(); }

            return false;
        }

        private static bool HasUnseenTileInNationalProjectRadius(
            int viewer, int centerTile, int exclusionRadius, bool centerVisible,
            Amplitude.Mercury.Interop.AI.GameSnapshot game, Amplitude.Mercury.Interop.AI.WorldSnapshot world)
        {
            if (!centerVisible || game == null || world?.Tiles == null ||
                game.ExplorationMap == null || game.VisibilityMap == null)
                return true;
            if (exclusionRadius <= 0) return false;
            int[] radiusBuf = null;
            int radiusCount = 0;
            if (!WorldPosition.TryFillNeighboursInRadius(centerTile, exclusionRadius, ref radiusBuf, ref radiusCount) ||
                radiusBuf == null || radiusCount <= 0)
                return true;
            int count = Math.Min(radiusCount, radiusBuf.Length);
            for (int k = 0; k < count; k++)
            {
                int nTile = radiusBuf[k];
                if (nTile < 0 || nTile >= world.Tiles.Length ||
                    nTile >= game.ExplorationMap.Length || nTile >= game.VisibilityMap.Length ||
                    !game.IsPositionExploredFor(nTile, viewer) ||
                    !game.IsPositionVisibleFor(nTile, viewer))
                    return true;
            }
            return false;
        }
    }
}
