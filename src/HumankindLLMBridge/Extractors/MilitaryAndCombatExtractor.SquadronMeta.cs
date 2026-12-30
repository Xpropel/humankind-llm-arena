using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using HumankindArena.Contracts;
using AIGameSnapshot = Amplitude.Mercury.Interop.AI.GameSnapshot;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using AIWorldSnapshot = Amplitude.Mercury.Interop.AI.WorldSnapshot;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        // Native own-squadron air/missile telemetry handles:
        // - DepartmentOfDefense.GetSquadronType(Simulation.Squadron) -> SquadronType (None/Missile/Aircraft/Empty)
        // - Squadron.TerritoryIndex + Sandbox.World.Territories[t].AdjacentTerritories (matching RegisterPatrolUnitToTerritory)
        private static readonly Type SqMetaSquadronType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Squadron");
        private static readonly Type SqMetaDeptDefenseType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfDefense");
        private static readonly Type SqMetaSquadronTypeEnum = SqMetaDeptDefenseType != null
            ? SqMetaDeptDefenseType.GetNestedType("SquadronType", BindingFlags.Public | BindingFlags.NonPublic)
            : null;
        private static readonly MethodInfo MiSqMetaGetSquadronType = (SqMetaDeptDefenseType != null && SqMetaSquadronType != null)
            ? AccessTools.Method(SqMetaDeptDefenseType, "GetSquadronType", new[] { SqMetaSquadronType })
            : null;
        private static readonly FieldInfo FiSqMetaSquadronTerritoryIndex = SqMetaSquadronType != null
            ? AccessTools.Field(SqMetaSquadronType, "TerritoryIndex")
            : null;
        private static readonly Type SqMetaSandboxType = AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly Type SqMetaWorldType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.World");
        private static readonly Type SqMetaTerritoryType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Territory");
        private static readonly FieldInfo FiSqMetaSandboxWorld = SqMetaSandboxType != null
            ? AccessTools.Field(SqMetaSandboxType, "World")
            : null;
        private static readonly FieldInfo FiSqMetaWorldTerritories = SqMetaWorldType != null
            ? AccessTools.Field(SqMetaWorldType, "Territories")
            : null;
        private static readonly FieldInfo FiSqMetaTerritoryAdjacent = SqMetaTerritoryType != null
            ? AccessTools.Field(SqMetaTerritoryType, "AdjacentTerritories")
            : null;

        /// <summary>
        /// Exact native whole-squadron flight readiness rule matching
        /// <c>DepartmentOfTransportation.ValidateOrderFlyTo_ValidateSquadron</c> and
        /// <c>ValidateOrderFlyTo_ValidateSquadronMovement</c> (<c>FixedPoint.op_Equality(MovementRatio, 1.0f)</c>).
        /// Fails closed to <c>null</c> if any prerequisite reading is unavailable.
        /// </summary>
        internal static bool? ComputeCanFlyWholeSquadronNow(
            decimal? movementRatioExact,
            bool? isLockedByBattle,
            bool? isLockedByAirStrike,
            string ownSquadronType)
        {
            if (string.IsNullOrEmpty(ownSquadronType) ||
                !movementRatioExact.HasValue ||
                !isLockedByBattle.HasValue ||
                !isLockedByAirStrike.HasValue)
            {
                return null;
            }
            return movementRatioExact.Value == 1m &&
                   !isLockedByBattle.Value &&
                   !isLockedByAirStrike.Value &&
                   !string.Equals(ownSquadronType, "None", StringComparison.Ordinal);
        }

        /// <summary>
        /// Pure sorted/deduped 1-hop patrol territory coverage matching
        /// <c>DepartmentOfDefense.RegisterPatrolUnitToTerritory</c> (<c>[squadronTerritory] + AdjacentTerritories</c>),
        /// with optional exploration predicate so completely unexplored territories are never disclosed.
        /// </summary>
        internal static List<int> BuildPatrolCoveredTerritories(
            int squadronTerritoryIndex,
            int[] adjacentTerritories,
            int worldTerritoryCount,
            Func<int, bool> isTerritoryExplored)
        {
            if (squadronTerritoryIndex < 0 ||
                (worldTerritoryCount > 0 && squadronTerritoryIndex >= worldTerritoryCount))
            {
                return null;
            }
            var unique = new HashSet<int>();
            unique.Add(squadronTerritoryIndex);
            if (adjacentTerritories != null)
            {
                for (int i = 0; i < adjacentTerritories.Length; i++)
                {
                    int adj = adjacentTerritories[i];
                    if (adj < 0 || (worldTerritoryCount > 0 && adj >= worldTerritoryCount))
                        continue;
                    if (isTerritoryExplored != null && !isTerritoryExplored(adj))
                        continue;
                    unique.Add(adj);
                }
            }
            var list = new List<int>(unique);
            list.Sort();
            return list;
        }

        private static bool HasAnyPatrollingUnit(List<UnitCompleteState> units)
        {
            if (units == null) return false;
            for (int i = 0; i < units.Count; i++)
            {
                if (units[i] != null && units[i].IsPatrolling == true)
                    return true;
            }
            return false;
        }

        private static bool HasAnyExploredTileInTerritory(
            AIWorldSnapshot worldSnap,
            AIGameSnapshot gameSnap,
            int viewerIndex,
            int territoryIndex)
        {
            if (viewerIndex < 0 || gameSnap?.ExplorationMap == null ||
                worldSnap?.Territories == null || territoryIndex < 0 ||
                territoryIndex >= worldSnap.Territories.Length)
            {
                return false;
            }
            var terr = worldSnap.Territories[territoryIndex];
            var tiles = terr?.TileIndexes;
            if (tiles == null || tiles.Length == 0)
                return false;
            int expLen = gameSnap.ExplorationMap.Length;
            for (int i = 0; i < tiles.Length; i++)
            {
                int tile = tiles[i];
                if (tile >= 0 && tile < expLen && gameSnap.IsPositionExploredFor(tile, viewerIndex))
                    return true;
            }
            return false;
        }

        private static void PopulateOwnSquadronMeta(
            int viewerIndex,
            SquadronCompleteState sqDto,
            object simSq,
            AIGameSnapshot gameSnap)
        {
            if (viewerIndex < 0 || sqDto == null || sqDto.OwnerEmpireIndex != viewerIndex || simSq == null)
                return;

            // 1. Native DepartmentOfDefense.GetSquadronType(simSquadron)
            if (MiSqMetaGetSquadronType != null && SqMetaSquadronTypeEnum != null)
            {
                try
                {
                    object rawType = MiSqMetaGetSquadronType.Invoke(null, new object[] { simSq });
                    if (rawType != null && Enum.IsDefined(SqMetaSquadronTypeEnum, rawType))
                        sqDto.OwnSquadronType = rawType.ToString();
                }
                catch { CaptureDiagnostics.Unavailable(); /* Fail-closed: leave OwnSquadronType null */ }
            }

            // 2. Exact whole-squadron flight readiness
            sqDto.CanFlyWholeSquadronNow = ComputeCanFlyWholeSquadronNow(
                sqDto.MovementRatioExact,
                sqDto.IsLockedByBattle,
                sqDto.IsLockedByAirStrike,
                sqDto.OwnSquadronType);

            // 3. Patrol-covered territories (only when >= 1 unit in this own squadron is actively patrolling)
            if (!HasAnyPatrollingUnit(sqDto.Units))
                return;

            if (FiSqMetaSandboxWorld == null || FiSqMetaWorldTerritories == null || FiSqMetaTerritoryAdjacent == null)
                return;

            try
            {
                var worldSnap = AISnapshots.World;
                int terrIdx = sqDto.TerritoryIndex;
                if (worldSnap?.TileInfo != null && sqDto.TileIndex >= 0 && sqDto.TileIndex < worldSnap.TileInfo.Length)
                {
                    int tileTerr = worldSnap.TileInfo[sqDto.TileIndex].TerritoryIndex;
                    if (tileTerr >= 0 && terrIdx >= 0 && tileTerr != terrIdx)
                        return;
                    if (terrIdx < 0)
                        terrIdx = tileTerr;
                }
                if (FiSqMetaSquadronTerritoryIndex != null &&
                    FiSqMetaSquadronTerritoryIndex.GetValue(simSq) is int simTerrIdx &&
                    simTerrIdx >= 0 && terrIdx >= 0 && simTerrIdx != terrIdx)
                {
                    return;
                }

                object simWorld = FiSqMetaSandboxWorld.GetValue(null);
                var simTerritories = simWorld != null ? FiSqMetaWorldTerritories.GetValue(simWorld) as Array : null;
                if (simTerritories == null || terrIdx < 0 || terrIdx >= simTerritories.Length)
                    return;

                object simTerr = simTerritories.GetValue(terrIdx);
                if (simTerr == null)
                    return;

                var adjArr = FiSqMetaTerritoryAdjacent.GetValue(simTerr) as int[];
                sqDto.OwnPatrolCoveredTerritoryIndices = BuildPatrolCoveredTerritories(
                    terrIdx,
                    adjArr,
                    simTerritories.Length,
                    adj => HasAnyExploredTileInTerritory(worldSnap, gameSnap, viewerIndex, adj));
            }
            catch { CaptureDiagnostics.Unavailable(); /* Fail-closed: leave OwnPatrolCoveredTerritoryIndices null */ }
        }
    }
}
