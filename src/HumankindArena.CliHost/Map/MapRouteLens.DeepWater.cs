using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class LiveMapDatabase
{
    public static bool IsDeepWaterHex(HexTileCompleteState? h)
    {
        if (h == null || !h.IsWater) return false;
        return (h.MovementType?.Contains("DeepWater", StringComparison.OrdinalIgnoreCase) ?? false) ||
               (h.TerrainType?.Contains("Ocean", StringComparison.OrdinalIgnoreCase) ?? false);
    }

    public static (int Land, int CoastalWater, int DeepWater) CountExploredFrontiersByTerrain(
        EmpireCompleteHumanView view,
        ArmyCompleteState? refArmy = null)
    {
        var hexMap = BuildHexLookup(view);
        var (land, coastal, deep) = CollectExploredFrontiersByTerrain(view, hexMap, refArmy);
        return (land.Count, coastal.Count, deep.Count);
    }

    /// <summary>
    /// Formats a strictly FoW-safe, zero-estimation DeepWater / LostAtSea hazard banner for an active
    /// MultiTurnGoTo order using ONLY explored tiles along the engine's own RoutePreviewResponseDto steps.
    /// </summary>
    public static string FormatGoToDeepWaterHazardBanner(
        EmpireCompleteHumanView view,
        ArmyCompleteState army,
        RoutePreviewResponseDto? routePreview) =>
        FormatGoToDeepWaterHazardBanner(view, army, routePreview, maxDeepWaterCoords: DefaultGoToDeepWaterSampleLimit, highCapacity: false);

    public static string FormatGoToDeepWaterHazardBanner(
        EmpireCompleteHumanView view,
        ArmyCompleteState army,
        RoutePreviewResponseDto? routePreview,
        int? maxDeepWaterCoords,
        bool highCapacity = false)
    {
        if (army == null || !army.CanLostAtSea || army.GoToDestinationTileIndex is null or < 0 ||
            routePreview == null || !routePreview.Succeeded || routePreview.StepTileIndices == null || routePreview.StepTileIndices.Count == 0)
            return string.Empty;

        if (!RouteIdentityMatches(routePreview, view.Meta.EmpireIndex, army, army.GoToDestinationTileIndex.Value))
            return string.Empty;

        int worldW = Math.Max(1, view.Meta.WorldWidth);
        var hexMap = BuildHexLookup(view);
        if (RouteNeedsTerrainOnly(routePreview, hexMap)) return string.Empty;
        var deepCoords = new List<string>();
        bool truncated = routePreview.TruncatedByUnexplored;

        foreach (int ti in routePreview.StepTileIndices)
        {
            if (!hexMap.TryGetValue(ti, out var sh))
            {
                truncated = true;
                break;
            }
            if (IsDeepWaterHex(sh))
            {
                string coord = $"({sh.Column},{sh.Row})";
                if (!deepCoords.Contains(coord))
                    deepCoords.Add(coord);
            }
        }

        if (deepCoords.Count == 0 && !truncated)
            return string.Empty;

        string goToCoord = $"({army.GoToDestinationTileIndex % worldW},{army.GoToDestinationTileIndex / worldW})";
        if (deepCoords.Count > 0)
        {
            string sample = FormatDeepWaterSample(deepCoords, DefaultGoToDeepWaterSampleLimit, maxDeepWaterCoords, highCapacity);
            string cloudPart = truncated ? " + an unknown route beyond the explored frontier" : string.Empty;
            string safeRule = EnginePanelInspector.CurrentSeaRisk(army);
            return $" **[DEEP WATER / LOST_AT_SEA GOTO WARNING: Active `MultiTurnGoTo={goToCoord}` crosses `{deepCoords.Count}` explored `DeepWater` hex(es) [{sample}]{cloudPart} while `CanLostAtSea=True`. Ending a turn on `DeepWater` can put this army at risk of `LostAtSea` damage ({safeRule}). Preview the route with `map_route(armyId=\"{army.ArmyGuid}\", x={army.GoToDestinationTileIndex % worldW}, y={army.GoToDestinationTileIndex / worldW}, maxTurns=<positive integer>)`. A preview sends no order. To request cancellation use `army_upkeep(op=\"cancel_move\", armyId=\"{army.ArmyGuid}\")`.]**";
        }
        return $" *[GoTo Note: Active `MultiTurnGoTo={goToCoord}` reaches the explored frontier. The remaining route and hazards are unknown.]*";
    }

    private static (List<HexTileCompleteState> Land, List<HexTileCompleteState> CoastalWater, List<HexTileCompleteState> DeepWater)
        CollectExploredFrontiersByTerrain(
            EmpireCompleteHumanView view,
            Dictionary<int, HexTileCompleteState> hexMap,
            ArmyCompleteState? refArmy, bool terrainOnly = false)
    {
        var m = view.Meta;
        var landFrontiers = new List<HexTileCompleteState>();
        var shallowWaterFrontiers = new List<HexTileCompleteState>();
        var deepWaterFrontiers = new List<HexTileCompleteState>();
        foreach (var hx in hexMap.Values)
        {
            if (hx.NodeFlags == null || !hx.NodeFlags.Contains("Stoppable", StringComparison.OrdinalIgnoreCase))
                continue;
            if (hx.IsWater && !terrainOnly && (refArmy == null || !refArmy.CanMoveOnWater))
                continue;
            var nbs = GetOrComputeNeighbors(hx, hexMap, m.WorldWidth, m.WorldHeight, m.WorldWrap);
            if (!nbs.Any(n => !hexMap.ContainsKey(n.TileIndex) && n.HasRidge != true))
                continue;

            if (!hx.IsWater)
                landFrontiers.Add(hx);
            else if (IsDeepWaterHex(hx))
                deepWaterFrontiers.Add(hx);
            else
                shallowWaterFrontiers.Add(hx);
        }
        return (landFrontiers, shallowWaterFrontiers, deepWaterFrontiers);
    }
}
