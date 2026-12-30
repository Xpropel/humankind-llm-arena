using System;
using System.Collections.Generic;
using System.Reflection;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Interop.AI;
using Amplitude.Mercury.Interop.AI.Data;
using HarmonyLib;
using HumankindArena.Contracts;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AIGameSnapshot = Amplitude.Mercury.Interop.AI.GameSnapshot;
using AISettlement = Amplitude.Mercury.Interop.AI.Entities.Settlement;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using AIWorldSnapshot = Amplitude.Mercury.Interop.AI.WorldSnapshot;
using SimConstructionFailureFlags = Amplitude.Mercury.Simulation.ConstructionFailureFlags;
using SimEntityGUID = Amplitude.Mercury.Simulation.SimulationEntityGUID;
using Math = System.Math;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        // Authoritative L1 native placement handles (ConstructibleHelper + SimulationEvaluator).
        // Replaces AI-heuristic AISnapshots.DistrictPlacement for ExtensionDistrictDefinition
        // (including overbuilds, ArtificialWonders, NationalProjects) and TerraformationDefinition.
        private static readonly Type SimSettlementTypeNp = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Settlement");
        private static readonly Type SimEmpireTypeNp = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Empire");
        private static readonly Type SimEntityTypeNp = AccessTools.TypeByName("Amplitude.Mercury.Simulation.SimulationEntity");
        private static readonly Type SimRegionTypeNp = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Region");
        private static readonly Type SimTerritoryTypeNp = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Territory");
        private static readonly Type ConstructibleHelperTypeNp = AccessTools.TypeByName("Amplitude.Mercury.Simulation.ConstructibleHelper");
        private static readonly Type SimEvaluatorTypeNp = AccessTools.TypeByName("Amplitude.Mercury.Simulation.SimulationEvaluator");

        private static readonly FieldInfo FiSimEntityGuidNp = SimEntityTypeNp != null
            ? AccessTools.Field(SimEntityTypeNp, "GUID")
            : null;
        private static readonly FieldInfo FiSimSettlementRegionNp = SimSettlementTypeNp != null
            ? AccessTools.Field(SimSettlementTypeNp, "Region")
            : null;
        private static readonly PropertyInfo PiSimRegionRefEntityNp = FiSimSettlementRegionNp != null
            ? FiSimSettlementRegionNp.FieldType.GetProperty("Entity", BindingFlags.Public | BindingFlags.Instance)
            : null;
        private static readonly FieldInfo FiSimSettlementEmpireNp = SimSettlementTypeNp != null
            ? AccessTools.Field(SimSettlementTypeNp, "Empire")
            : null;
        private static readonly PropertyInfo PiSimEmpireRefEntityNp = FiSimSettlementEmpireNp != null
            ? FiSimSettlementEmpireNp.FieldType.GetProperty("Entity", BindingFlags.Public | BindingFlags.Instance)
            : null;
        private static readonly FieldInfo FiSimEmpireIndexNp = SimEmpireTypeNp != null
            ? AccessTools.Field(SimEmpireTypeNp, "Index")
            : null;
        private static readonly FieldInfo FiSimRegionTerritoriesNp = SimRegionTypeNp != null
            ? AccessTools.Field(SimRegionTypeNp, "Territories")
            : null;
        private static readonly FieldInfo FiSimTerritoryIndexNp = SimTerritoryTypeNp != null
            ? AccessTools.Field(SimTerritoryTypeNp, "Index")
            : null;
        private static readonly FieldInfo FiSimTerritoryTileIndexesNp = SimTerritoryTypeNp != null
            ? AccessTools.Field(SimTerritoryTypeNp, "TileIndexes")
            : null;

        private static readonly MethodInfo MiFillValidPositionForNp = (ConstructibleHelperTypeNp != null && SimSettlementTypeNp != null)
            ? AccessTools.Method(
                ConstructibleHelperTypeNp,
                "FillValidPositionFor",
                new[] { typeof(ExtensionDistrictDefinition), SimSettlementTypeNp, typeof(CustomTileIndexArea) })
            : null;
        private static readonly MethodInfo MiCheckRadiusNp = ConstructibleHelperTypeNp != null
            ? AccessTools.Method(
                ConstructibleHelperTypeNp,
                "CheckRadius",
                new[] { typeof(int), typeof(int), typeof(int), typeof(DistrictPlacementFailureFlags).MakeByRefType() })
            : null;
        private static readonly MethodInfo MiCheckConstructibleActionPrereqNp = (ConstructibleHelperTypeNp != null && SimSettlementTypeNp != null)
            ? AccessTools.Method(
                ConstructibleHelperTypeNp,
                "CheckPrerequisite",
                new[] { typeof(ConstructibleActionDefinition), SimSettlementTypeNp, typeof(int), typeof(int) })
            : null;
        private static readonly MethodInfo MiComputeEmpireWideConstructionRadiusNp = SimEvaluatorTypeNp != null
            ? AccessTools.Method(
                SimEvaluatorTypeNp,
                "ComputeEmpireWideConstructionRadius",
                new[] { typeof(NationalProjectDefinition), typeof(int) })
            : null;

        private struct NativePlacementResult
        {
            public bool Resolved;
            public bool Complete;
            public HashSet<int> ValidTiles;
            public Dictionary<int, int[]> SimTilesByTerritory;

            public static NativePlacementResult Unresolved()
            {
                return new NativePlacementResult { Resolved = false, Complete = false };
            }

            public static NativePlacementResult Incomplete()
            {
                return new NativePlacementResult { Resolved = true, Complete = false };
            }
        }

        /// <summary>
        /// Strict FoW radius guard matching <c>EmpireAndSocietyPreviews.DistrictFailures</c>:
        /// returns <c>true</c> (unseen -> exclude/fail-closed) whenever the center tile or ANY tile
        /// within <paramref name="exclusionRadius"/> is out of bounds, unexplored, or not live-visible
        /// to <paramref name="viewer"/>. Prevents fogged-but-explored tiles inside the radius from
        /// acting as an enemy-district/construction/NationalProject oracle.
        /// </summary>
        internal static bool HasUnseenTileInPlacementRadius(
            int viewer,
            int centerTile,
            int exclusionRadius,
            AIGameSnapshot game,
            AIWorldSnapshot world,
            ref int[] radiusBuf)
        {
            if (viewer < 0 || game == null || world?.Tiles == null ||
                game.ExplorationMap == null || game.VisibilityMap == null ||
                centerTile < 0 || centerTile >= world.Tiles.Length ||
                centerTile >= game.ExplorationMap.Length || centerTile >= game.VisibilityMap.Length ||
                !game.IsPositionExploredFor(centerTile, viewer) ||
                !game.IsPositionVisibleFor(centerTile, viewer))
            {
                return true;
            }
            if (exclusionRadius <= 0)
                return false;

            int radiusCount = 0;
            if (!WorldPosition.TryFillNeighboursInRadius(centerTile, exclusionRadius, ref radiusBuf, ref radiusCount) ||
                radiusBuf == null || radiusCount <= 0)
            {
                return true;
            }
            int count = Math.Min(radiusCount, radiusBuf.Length);
            for (int k = 0; k < count; k++)
            {
                int nTile = radiusBuf[k];
                if (nTile < 0 || nTile >= world.Tiles.Length ||
                    nTile >= game.ExplorationMap.Length || nTile >= game.VisibilityMap.Length ||
                    !game.IsPositionExploredFor(nTile, viewer) ||
                    !game.IsPositionVisibleFor(nTile, viewer))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool TryPopulateNativeValidPlacementTiles(
            AvailableConstructionDto acDto,
            AvailableConstruction ac,
            AISettlement settlement,
            AIEmpire viewer,
            AIWorldSnapshot worldSnap)
        {
            var extDef = ac.ConstructibleDefinition as ExtensionDistrictDefinition;
            var terraDef = ac.ConstructibleDefinition as TerraformationDefinition;
            if (extDef == null && terraDef == null)
                return false;

            var game = AISnapshots.Game;
            if (game == null || viewer == null || viewer.EmpireIndex < 0 ||
                settlement == null || settlement.Territories == null || (ulong)settlement.SimulationEntityGUID == 0UL ||
                worldSnap?.Tiles == null || worldSnap.TileInfo == null || worldSnap.TerritoryInfo == null)
            {
                return false;
            }

            if (SimSettlementTypeNp == null || FiSimEntityGuidNp == null ||
                FiSimSettlementEmpireNp == null || PiSimEmpireRefEntityNp == null || FiSimEmpireIndexNp == null)
            {
                return false;
            }
            if (extDef != null && MiFillValidPositionForNp == null)
                return false;
            if (extDef is NationalProjectDefinition && MiCheckRadiusNp == null)
                return false;
            if (terraDef != null &&
                (MiCheckConstructibleActionPrereqNp == null || FiSimSettlementRegionNp == null ||
                 PiSimRegionRefEntityNp == null || FiSimRegionTerritoriesNp == null ||
                 FiSimTerritoryIndexNp == null || FiSimTerritoryTileIndexesNp == null))
            {
                return false;
            }

            if (!SnapshotSyncHook.TryExecuteOnSandboxSyncThread(
                    () => EvaluateNativePlacementOnSyncThread(extDef, terraDef, settlement, viewer, game, worldSnap),
                    out NativePlacementResult nativeResult))
            {
                return false;
            }

            if (!nativeResult.Resolved)
                return false;

            if (!nativeResult.Complete || nativeResult.ValidTiles == null)
            {
                acDto.ValidPlacementTiles.Clear();
                return true;
            }

            var seen = new HashSet<int>();
            bool complete = true;
            for (int t = 0; t < settlement.Territories.Length; t++)
            {
                var territory = settlement.Territories[t];
                if (territory == null)
                {
                    complete = false;
                    continue;
                }
                int terrIdx = (int)territory.TerritoryIndex;
                int[] tileIndexes = territory.TileIndexes;
                if (tileIndexes == null && worldSnap.Territories != null &&
                    terrIdx >= 0 && terrIdx < worldSnap.Territories.Length && worldSnap.Territories[terrIdx] != null)
                {
                    tileIndexes = worldSnap.Territories[terrIdx].TileIndexes;
                }
                if (tileIndexes == null && nativeResult.SimTilesByTerritory != null)
                    nativeResult.SimTilesByTerritory.TryGetValue(terrIdx, out tileIndexes);
                if (tileIndexes == null)
                {
                    complete = false;
                    continue;
                }

                for (int k = 0; k < tileIndexes.Length; k++)
                {
                    int tileIndex = tileIndexes[k];
                    if (!nativeResult.ValidTiles.Contains(tileIndex))
                        continue;
                    if (!IsVisibleCityPlacement(game, worldSnap, viewer.EmpireIndex, settlement.SimulationEntityGUID,
                            tileIndex, out int districtTerritory) ||
                        districtTerritory != terrIdx ||
                        !seen.Add(tileIndex))
                    {
                        continue;
                    }
                    var worldPosition = worldSnap.Tiles[tileIndex].WorldPosition;
                    acDto.ValidPlacementTiles.Add(new DistrictPlacementOptionDto
                    {
                        TileIndex = tileIndex,
                        Column = worldPosition.Column,
                        Row = worldPosition.Row,
                        TerritoryIndex = districtTerritory,
                        RawTileFims = MapSafeTileFimsPublic(worldSnap, tileIndex, viewer)
                    });
                }
            }

            if (!complete)
            {
                acDto.ValidPlacementTiles.Clear();
                return true;
            }

            acDto.ValidPlacementTilesLimit = null;
            acDto.ValidPlacementTilesTotalCount = acDto.ValidPlacementTiles.Count;
            acDto.ValidPlacementTilesTruncated = false;
            acDto.ValidPlacementTileOrder = "EngineTerritoryOrder";
            return true;
        }

        private static NativePlacementResult EvaluateNativePlacementOnSyncThread(
            ExtensionDistrictDefinition extDef,
            TerraformationDefinition terraDef,
            AISettlement settlement,
            AIEmpire viewer,
            AIGameSnapshot game,
            AIWorldSnapshot worldSnap)
        {
            ulong settlementGuid = (ulong)settlement.SimulationEntityGUID;
            object simSettlement = SandboxAccess.TryGetRawSimulationEntityObject(settlementGuid);
            if (simSettlement == null || !SimSettlementTypeNp.IsInstanceOfType(simSettlement))
                return NativePlacementResult.Unresolved();

            try
            {
                if (!(FiSimEntityGuidNp.GetValue(simSettlement) is SimEntityGUID liveGuid) ||
                    (ulong)liveGuid != settlementGuid)
                {
                    return NativePlacementResult.Unresolved();
                }

                object empRef = FiSimSettlementEmpireNp.GetValue(simSettlement);
                object empEnt = empRef != null ? PiSimEmpireRefEntityNp.GetValue(empRef, null) : null;
                if (empEnt == null || !(FiSimEmpireIndexNp.GetValue(empEnt) is int simOwner) ||
                    simOwner != viewer.EmpireIndex)
                {
                    return NativePlacementResult.Unresolved();
                }

                var validTiles = new HashSet<int>();
                Dictionary<int, int[]> simTilesByTerritory = null;

                if (extDef != null)
                {
                    var tileArea = new CustomTileIndexArea();
                    MiFillValidPositionForNp.Invoke(null, new object[] { extDef, simSettlement, tileArea });
                    int count = tileArea.TileIndexes != null
                        ? Math.Min(tileArea.TileIndexesCount, tileArea.TileIndexes.Length)
                        : 0;

                    var natDef = extDef as NationalProjectDefinition;
                    if (natDef != null)
                    {
                        int? resolvedRadius = ResolveLiveNationalProjectRadius(natDef, viewer.EmpireIndex);
                        if (!resolvedRadius.HasValue)
                            return NativePlacementResult.Incomplete();
                        int radius = resolvedRadius.Value;
                        int[] radiusBuf = null;
                        for (int i = 0; i < count; i++)
                        {
                            int tile = tileArea.TileIndexes[i];
                            if (!IsVisibleCityPlacement(game, worldSnap, viewer.EmpireIndex,
                                    settlement.SimulationEntityGUID, tile, out _))
                            {
                                continue;
                            }
                            if (radius > 0)
                            {
                                if (HasUnseenTileInPlacementRadius(viewer.EmpireIndex, tile, radius, game, worldSnap, ref radiusBuf))
                                    continue;
                                object[] radiusArgs = new object[]
                                {
                                    tile,
                                    radius,
                                    viewer.EmpireIndex,
                                    DistrictPlacementFailureFlags.None
                                };
                                object okObj = MiCheckRadiusNp.Invoke(null, radiusArgs);
                                bool ok = okObj is bool b && b;
                                DistrictPlacementFailureFlags flags = radiusArgs[3] is DistrictPlacementFailureFlags f
                                    ? f
                                    : DistrictPlacementFailureFlags.None;
                                if (!ok || flags != DistrictPlacementFailureFlags.None)
                                    continue;
                            }
                            validTiles.Add(tile);
                        }
                    }
                    else
                    {
                        for (int i = 0; i < count; i++)
                            validTiles.Add(tileArea.TileIndexes[i]);
                    }
                }
                else if (terraDef != null)
                {
                    object regionRef = FiSimSettlementRegionNp.GetValue(simSettlement);
                    object regionObj = regionRef != null ? PiSimRegionRefEntityNp.GetValue(regionRef, null) : null;
                    if (regionObj == null)
                        return NativePlacementResult.Incomplete();

                    var simTerritories = SandboxAccess.ReadReferenceCollection(FiSimRegionTerritoriesNp.GetValue(regionObj));
                    simTilesByTerritory = new Dictionary<int, int[]>(simTerritories.Count);
                    for (int t = 0; t < simTerritories.Count; t++)
                    {
                        object simTerr = simTerritories[t];
                        if (simTerr == null) continue;
                        var simTiles = FiSimTerritoryTileIndexesNp.GetValue(simTerr) as int[];
                        if (simTiles == null) continue;
                        if (FiSimTerritoryIndexNp.GetValue(simTerr) is int simTerrIdx && simTerrIdx >= 0)
                            simTilesByTerritory[simTerrIdx] = simTiles;

                        for (int k = 0; k < simTiles.Length; k++)
                        {
                            int tile = simTiles[k];
                            if (!IsVisibleCityPlacement(game, worldSnap, viewer.EmpireIndex,
                                    settlement.SimulationEntityGUID, tile, out _))
                            {
                                continue;
                            }
                            object rawFlags = MiCheckConstructibleActionPrereqNp.Invoke(
                                null,
                                new object[] { (ConstructibleActionDefinition)terraDef, simSettlement, tile, -1 });
                            if (rawFlags is SimConstructionFailureFlags flags &&
                                flags == SimConstructionFailureFlags.None)
                            {
                                validTiles.Add(tile);
                            }
                        }
                    }
                }

                return new NativePlacementResult
                {
                    Resolved = true,
                    Complete = true,
                    ValidTiles = validTiles,
                    SimTilesByTerritory = simTilesByTerritory
                };
            }
            catch
            {
                return NativePlacementResult.Unresolved();
            }
        }

        private static int? ResolveLiveNationalProjectRadius(NationalProjectDefinition natDef, int viewerEmpireIndex)
        {
            if (natDef == null || viewerEmpireIndex < 0)
                return null;
            int? l1Radius = EvaluateNationalProjectExclusionRadiusL1(natDef, viewerEmpireIndex);
            if (l1Radius.HasValue && l1Radius.Value >= 0)
                return l1Radius.Value;
            if (MiComputeEmpireWideConstructionRadiusNp != null)
            {
                object raw = MiComputeEmpireWideConstructionRadiusNp.Invoke(null, new object[] { natDef, viewerEmpireIndex });
                if (raw is int r && r >= 0 && r != int.MaxValue)
                    return r;
            }
            return null;
        }
    }
}
