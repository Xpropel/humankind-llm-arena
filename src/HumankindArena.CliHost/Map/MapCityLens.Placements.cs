using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class LiveMapDatabase
{
    // =========================================================================
    // Pure Deterministic Geometry & Anti-Cheat Helpers (Zero Yield Estimation!)
    // =========================================================================
    public static List<DistrictPlacementOptionDto> ResolvePureEngineValidPlacementOptions(
        SettlementCompleteState settlement,
        AvailableConstructionDto constructible,
        List<TerritoryCompleteState> ownedTerritories,
        Dictionary<int, HexTileCompleteState> hexMap,
        int worldWidth,
        HashSet<string>? appearedSet = null,
        bool liveView = false)
    {
        string def = constructible.DefinitionName ?? string.Empty;
        var queuedTiles = settlement.ConstructionQueue
            .Where(q => q.TargetTileIndex >= 0)
            .Select(q => q.TargetTileIndex)
            .ToHashSet();

        HashSet<int>? occupiedUnicityTerritories = null;
        if (HumanTooltipCalculator.OnePerTerritory(constructible, liveView))
        {
            occupiedUnicityTerritories = new HashSet<int>();
            var matchingTiles = settlement.Districts
                .Where(d => string.Equals(d.DefinitionName, def, StringComparison.OrdinalIgnoreCase) && d.TileIndex >= 0)
                .Select(d => d.TileIndex)
                .Concat(settlement.ConstructionQueue
                    .Where(q => string.Equals(q.DefinitionName, def, StringComparison.OrdinalIgnoreCase) && q.TargetTileIndex >= 0)
                    .Select(q => q.TargetTileIndex))
                .ToList();

            foreach (int mt in matchingTiles)
            {
                // One attachment can be a different territory from the city centre.
                // The player's actual cell takes precedence over an old single-region shortcut.
                if (hexMap.TryGetValue(mt,out var mh) && mh.TerritoryIndex>=0)
                    occupiedUnicityTerritories.Add(mh.TerritoryIndex);
                else if (settlement.MainTerritoryIndex>=0 &&
                    settlement.AttachedTerritoryIndices.All(t=>t==settlement.MainTerritoryIndex))
                    occupiedUnicityTerritories.Add(settlement.MainTerritoryIndex);
            }
        }

        if (constructible.ValidPlacementTiles != null && constructible.ValidPlacementTiles.Count > 0)
        {
            bool requiresLiveVis = HumanTooltipCalculator.LiveVision(constructible);
            return constructible.ValidPlacementTiles
                .Where(t => !queuedTiles.Contains(t.TileIndex) &&
                            ExtractorPlacementCheck.Unconfirmed(settlement,def,t.TileIndex,worldWidth)==null &&
                            (occupiedUnicityTerritories == null || !occupiedUnicityTerritories.Contains(t.TerritoryIndex)) &&
                            (!requiresLiveVis || (hexMap.TryGetValue(t.TileIndex, out var hxVis) && IsLiveHexState(hxVis.VisibilityState))))
                .ToList();
        }

        // A native menu with explicit placement metadata never falls back to name-based guesses.
        if(constructible.IsPositionable.HasValue)return new List<DistrictPlacementOptionDto>();
        // A successful empty evaluation supersedes stale extractor candidates and inferred deposit matches.
        if (constructible.ValidPlacementTilesTotalCount == 0 && constructible.ValidPlacementTileOrder == "EngineEvaluation")
            return new List<DistrictPlacementOptionDto>();

        // Exact deposit coordinate match for Resource Extractors & Wondrous Luxury Manufactories when ValidPlacementTiles is empty
        bool isLux = def.Equals("Extension_Base_Luxury", StringComparison.OrdinalIgnoreCase);
        bool isStrat = def.StartsWith("Extension_Base_Strategic", StringComparison.OrdinalIgnoreCase);
        bool isWondrousLux = def.StartsWith("Extension_Wondrous_Resource", StringComparison.OrdinalIgnoreCase) &&
                             def.Length >= "Extension_Wondrous_Resource".Length + 2;
        var list = new List<DistrictPlacementOptionDto>();
        if (!isLux && !isStrat && !isWondrousLux) return list;
        if (appearedSet == null || appearedSet.Count == 0) return list;

        var builtExtensionByTile = settlement.Districts
            .Where(d => string.Equals(d.DistrictType, "Extension", StringComparison.OrdinalIgnoreCase) && d.TileIndex >= 0)
            .GroupBy(d => d.TileIndex)
            .ToDictionary(g => g.Key, g => g.First());
        string wantedStrat = isStrat ? def["Extension_Base_".Length..] : string.Empty;
        string wantedWondrousLux = isWondrousLux ? "Luxury" + def["Extension_Wondrous_Resource".Length..] : string.Empty;
        var seenDepositTiles = new HashSet<int>();
        foreach (var terr in ownedTerritories)
        {
            if (terr.ExploredResourceDeposits != null)
            {
                foreach (var dep in terr.ExploredResourceDeposits)
                {
                    if (dep.TileIndex < 0 || queuedTiles.Contains(dep.TileIndex) ||
                        !IsResourceRevealed(dep.ResourceName, appearedSet)) continue;
                    string norm = RevealedResourceId(dep.ResourceName,appearedSet);
                    if (isWondrousLux)
                    {
                        if (!string.Equals(norm, wantedWondrousLux, StringComparison.OrdinalIgnoreCase)) continue;
                        // Manufactories upgrade/overbuild an extracted Luxury deposit (or empty deposit), never an already-built Manufactory/Wonder
                        if (builtExtensionByTile.TryGetValue(dep.TileIndex, out var existingExt) &&
                            existingExt.DefinitionName.StartsWith("Extension_Wondrous_", StringComparison.OrdinalIgnoreCase))
                            continue;
                        seenDepositTiles.Add(dep.TileIndex);
                        list.Add(new DistrictPlacementOptionDto
                        {
                            TileIndex = dep.TileIndex,
                            Column = worldWidth > 0 ? dep.TileIndex % worldWidth : dep.Column,
                            Row = worldWidth > 0 ? dep.TileIndex / worldWidth : dep.Row,
                            TerritoryIndex = terr.TerritoryIndex,
                            RawTileFims = hexMap.TryGetValue(dep.TileIndex, out var dhW) ? dhW.BaseFims : null
                        });
                        continue;
                    }
                    if (dep.HasExtractor != false || builtExtensionByTile.ContainsKey(dep.TileIndex)) continue;
                    bool isStratDep = dep.IsStrategic || norm.StartsWith("Strategic", StringComparison.OrdinalIgnoreCase);
                    if (isLux ? !isStratDep : string.Equals(norm, wantedStrat, StringComparison.OrdinalIgnoreCase))
                    {
                        seenDepositTiles.Add(dep.TileIndex);
                        list.Add(new DistrictPlacementOptionDto
                        {
                            TileIndex = dep.TileIndex,
                            Column = worldWidth > 0 ? dep.TileIndex % worldWidth : dep.Column,
                            Row = worldWidth > 0 ? dep.TileIndex / worldWidth : dep.Row,
                            TerritoryIndex = terr.TerritoryIndex,
                            RawTileFims = hexMap.TryGetValue(dep.TileIndex, out var dh) ? dh.BaseFims : null
                        });
                    }
                }
            }

            // Patrol #96 (FB#12): Also match explored hex deposits (e.g. POI_ResourceDeposit01 -> Strategic01)
            // inside ownedTerritories when Bridge v0.6.3 left ExploredResourceDeposits empty.
            // An unlocked extractor by itself cannot authorize revealing a deposit.
            foreach (var hx in hexMap.Values)
            {
                if (hx.TerritoryIndex != terr.TerritoryIndex || hx.TileIndex < 0 ||
                    queuedTiles.Contains(hx.TileIndex) || seenDepositTiles.Contains(hx.TileIndex))
                    continue;
                if (!TryGetRevealedHexDeposit(hx, appearedSet, out string norm, out _, out _)) continue;
                if (isWondrousLux)
                {
                    if (!string.Equals(norm, wantedWondrousLux, StringComparison.OrdinalIgnoreCase)) continue;
                    if (builtExtensionByTile.TryGetValue(hx.TileIndex, out var existingExt) &&
                        existingExt.DefinitionName.StartsWith("Extension_Wondrous_", StringComparison.OrdinalIgnoreCase))
                        continue;
                    seenDepositTiles.Add(hx.TileIndex);
                    list.Add(new DistrictPlacementOptionDto
                    {
                        TileIndex = hx.TileIndex,
                        Column = hx.Column,
                        Row = hx.Row,
                        TerritoryIndex = terr.TerritoryIndex,
                        RawTileFims = hx.BaseFims
                    });
                    continue;
                }
                bool hasBuiltExt = builtExtensionByTile.ContainsKey(hx.TileIndex) ||
                                   (!string.IsNullOrWhiteSpace(hx.DistrictName) &&
                                    hx.DistrictName.StartsWith("Extension_", StringComparison.OrdinalIgnoreCase));
                if (hasBuiltExt) continue;
                bool isStratDep = norm.StartsWith("Strategic", StringComparison.OrdinalIgnoreCase);
                if (isLux ? !isStratDep : string.Equals(norm, wantedStrat, StringComparison.OrdinalIgnoreCase))
                {
                    seenDepositTiles.Add(hx.TileIndex);
                    list.Add(new DistrictPlacementOptionDto
                    {
                        TileIndex = hx.TileIndex,
                        Column = hx.Column,
                        Row = hx.Row,
                        TerritoryIndex = terr.TerritoryIndex,
                        RawTileFims = hx.BaseFims
                    });
                }
            }
        }
        return list;
    }

    public static string FormatCityTerrainFeatureSummary(
        SettlementCompleteState settlement,
        IReadOnlyCollection<HexTileCompleteState> settlementExploredHexes)
    {
        if (settlement == null || settlementExploredHexes == null || settlementExploredHexes.Count == 0)
            return string.Empty;

        var activeTiles = new HashSet<int>();
        if (settlement.Districts != null)
        {
            foreach (var d in settlement.Districts)
            {
                if (d.TileIndex >= 0 &&
                    (string.Equals(d.DistrictType, "Extension", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(d.DistrictType, "Exploitation", StringComparison.OrdinalIgnoreCase)))
                {
                    activeTiles.Add(d.TileIndex);
                }
            }
        }

        int riverTotal = 0, riverActive = 0;
        int forestTotal = 0, forestActive = 0;
        int mountainTotal = 0, mountainActive = 0;
        int coastalTotal = 0, coastalActive = 0;

        foreach (var h in settlementExploredHexes)
        {
            bool active = activeTiles.Contains(h.TileIndex);
            if (NormalizeHasRiver(h))
            {
                riverTotal++;
                if (active) riverActive++;
            }
            string tt = h.TerrainType ?? string.Empty;
            string mt = h.MovementType ?? string.Empty;
            if (tt.Contains("Forest", StringComparison.OrdinalIgnoreCase) ||
                tt.Contains("Wood", StringComparison.OrdinalIgnoreCase))
            {
                forestTotal++;
                if (active) forestActive++;
            }
            if (tt.Contains("Mountain", StringComparison.OrdinalIgnoreCase) ||
                mt.Contains("Mountain", StringComparison.OrdinalIgnoreCase))
            {
                mountainTotal++;
                if (active) mountainActive++;
            }
            if (h.IsWater &&
                !mt.Contains("DeepWater", StringComparison.OrdinalIgnoreCase) &&
                !tt.Contains("Ocean", StringComparison.OrdinalIgnoreCase))
            {
                coastalTotal++;
                if (active) coastalActive++;
            }
        }

        return $"River=`{riverTotal}` (Built/Exploited=`{riverActive}`) | Forest/Woodland=`{forestTotal}` (Built/Exploited=`{forestActive}`) | CoastalWater/Lake=`{coastalTotal}` (Built/Exploited=`{coastalActive}`) | Mountain=`{mountainTotal}` (Built/Exploited=`{mountainActive}`)";
    }
}
