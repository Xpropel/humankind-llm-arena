using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class LiveMapDatabase
{
    private static string CurrentForeignSite(EmpireCompleteHumanView v,HexTileCompleteState? h)
    {
        if(!ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,16) || h==null ||
            !IsLiveHexState(h.VisibilityState) || string.IsNullOrWhiteSpace(h.DistrictName))return "";
        var area=v.Map.ExploredTerritories.Find(t=>t.TerritoryIndex==h.TerritoryIndex);
        if(area==null || !AffinityChoices.KnownOwner(v,area))return "";
        var note=$"Visible foreign district at ({h.Column},{h.Row}). Check current entry and stopping rights.";
        if(AffinityChoices.Current(v.EraAndCulture.AffinityOrientation)==AffinityChoices.Expansionist &&
            AffinityChoices.VisibleCenter(v,area,h))
            note+=" Check the cultures panel after arrival. Annexation has a separate eligibility test.";
        return note;
    }

    private static bool RouteIdentityMatches(RoutePreviewResponseDto route, int viewer, ArmyCompleteState army, int target)
    {
        // Unbound archived fixtures lack some IDs. The live client requires every one.
        return (route.ViewerEmpireIndex < 0 || route.ViewerEmpireIndex == viewer) &&
               (route.ArmyGuid == 0 || route.ArmyGuid == army.ArmyGuid) &&
               (route.TargetTileIndex < 0 || route.TargetTileIndex == target) &&
               (route.OriginTileIndex < 0 || route.OriginTileIndex == army.TileIndex);
    }

    private static bool RouteNeedsTerrainOnly(RoutePreviewResponseDto route, IReadOnlyDictionary<int, HexTileCompleteState> hexes)
    {
        if (route.TerrainOnly) return true;
        if (route.ViewerEmpireIndex < 0) return false; // Pre-viewer archives.
        if (hexes.TryGetValue(route.TargetTileIndex, out var target) && !IsLiveHexState(target.VisibilityState))
            return true;

        // A hidden suffix cannot change a visible prefix. Stop at the first missing cell.
        if (route.Steps is { Count: > 0 })
        {
            foreach (var step in route.Steps)
            {
                if (step == null || !step.IsExplored || !hexes.TryGetValue(step.TileIndex, out var cell) ||
                    cell.Column != step.Column || cell.Row != step.Row) break;
                if (!IsLiveHexState(cell.VisibilityState)) return true;
            }
        }
        else if (route.StepTileIndices != null)
        {
            foreach (int tile in route.StepTileIndices)
            {
                if (!hexes.TryGetValue(tile, out var cell)) break;
                if (!IsLiveHexState(cell.VisibilityState)) return true;
            }
        }
        return false;
    }

    private static string PublicRouteFailure(string? message)
    {
        // Never echo raw engine text to a player. Keep enough context to distinguish a
        // blocked move from an unavailable pathfinder or a stale roster.
        if (message == null) return "No verified path.";
        if (message.Contains("UnexploredTarget", StringComparison.Ordinal)) return "UnexploredTarget";
        if (message.Contains("UnexploredRoute", StringComparison.Ordinal)) return "UnexploredRoute";
        if (message.Contains("first step is occupied by a visible foreign army", StringComparison.Ordinal))
            return "At zero MP a visible foreign army occupies the first step. Check the route again after movement refreshes.";
        if (message.Contains("explicit intermediate waypoint", StringComparison.Ordinal))
            return "Pathfinding stopped short of this destination. Select an explicit intermediate waypoint.";
        return "The engine returned no path to this destination. Check live visibility (forest/woods/ridges/elevation can keep adjacent ExploredFogged tiles outside live sight), observed terrain, district passability, access and route length.";
    }

    private static (List<int>? Path, bool TouchedCloud, bool TouchedWaterBarrier) TryFindExploredHexPath(
        int startTile,
        int targetTile,
        bool canMoveOnWater,
        bool waterOnly,
        bool terrainOnly,
        Dictionary<int, HexTileCompleteState> hexMap,
        int worldWidth,
        int worldHeight,
        bool worldWrap)
    {
        if (startTile == targetTile)
            return (new List<int> { startTile }, false, false);
        if (!hexMap.TryGetValue(startTile, out var startHex))
            return (null, true, false);

        var bestCost = new Dictionary<int, float> { [startTile] = 0f };
        var prev = new Dictionary<int, int> { [startTile] = -1 };
        var pq = new PriorityQueue<int, float>();
        pq.Enqueue(startTile, 0f);
        bool touchedCloud = false;
        bool touchedWater = false;

        while (pq.Count > 0)
        {
            if (!pq.TryDequeue(out int curTile, out float curCost))
                break;
            if (bestCost.TryGetValue(curTile, out float recorded) && curCost > recorded + 0.001f)
                continue;

            if (curTile == targetTile)
            {
                var path = new List<int>();
                for (int t = targetTile; t != -1; t = prev[t])
                    path.Add(t);
                path.Reverse();
                return (path, touchedCloud, touchedWater);
            }

            if (!hexMap.TryGetValue(curTile, out var cur))
                continue;
            var edges = GetOrComputeNeighbors(cur, hexMap, worldWidth, worldHeight, worldWrap);
            foreach (var edge in edges)
            {
                if (edge.HasRidge == true)
                    continue;
                if (!hexMap.TryGetValue(edge.TileIndex, out var nhx))
                {
                    touchedCloud = true;
                    continue;
                }
                // Patrol #135 (FB#3): GetOrComputeNeighbors already enforces symmetric IsExploredEdgeBlockedByCliffOrRidge
                // (ignoring Bridge v0.6.8's shifted mountain RidgeBitmask bits while honoring explicit non-mountain flags).
                if (IsExploredEdgeBlockedByCliffOrRidge(cur, nhx, edge.HasRidge))
                    continue;

                if (waterOnly && !nhx.IsWater) continue;
                if (nhx.IsWater && !canMoveOnWater)
                {
                    touchedWater = true;
                    continue;
                }
                bool passable = nhx.NodeFlags != null &&
                                (nhx.NodeFlags.Contains("CanGoThrough", StringComparison.OrdinalIgnoreCase) ||
                                 nhx.NodeFlags.Contains("Stoppable", StringComparison.OrdinalIgnoreCase));
                if (!passable)
                    continue;

                // The shape of a route is observable. Under fog minimize hex count, even when
                // a retained snapshot accidentally carries a stale (or hidden) road discount.
                float stepCost = terrainOnly || !IsLiveHexState(nhx.VisibilityState)
                    ? 1f
                    : (nhx.MovementCost is float moveCost && float.IsFinite(moveCost) ? Math.Max(1f, moveCost) : 1f);
                float nextCost = curCost + stepCost;
                if (!bestCost.TryGetValue(edge.TileIndex, out float oldCost) || nextCost + 0.001f < oldCost)
                {
                    bestCost[edge.TileIndex] = nextCost;
                    prev[edge.TileIndex] = curTile;
                    pq.Enqueue(edge.TileIndex, nextCost);
                }
            }
        }
        return (null, touchedCloud, touchedWater);
    }
}
