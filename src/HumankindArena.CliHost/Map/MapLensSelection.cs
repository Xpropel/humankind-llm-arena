using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class LiveMapDatabase
{
    private static bool KnownTerritory(EmpireCompleteHumanView v, Dictionary<int, HexTileCompleteState> hexes, int id)
    {
        if (id < 0) return false;
        int records = v.Map.ExploredTerritories.Count(t => t.TerritoryIndex == id);
        return records == 1 || records == 0 && !ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,19)
            && hexes.Values.Any(h => h.TerritoryIndex == id);
    }

    // Reject mixed rosters and foreign pins. A known foreign army can center a
    // hex inspection only if its location is visible in this same observation.
    private static ArmyCompleteState? SelectMapArmy(EmpireCompleteHumanView v,
        Dictionary<int, HexTileCompleteState> hexes, ulong id, bool ownOnly, out bool own)
    {
        own = false;
        if (id == 0) return null;
        var rows = v.Military.OwnArmies.Concat(v.Military.VisibleForeignArmies)
            .Where(a => a.ArmyGuid == id).ToList();
        if (rows.Count != 1) return null;
        var a = rows[0];
        own = v.Military.OwnArmies.Contains(a);
        if (a.Column < 0 || a.Row < 0 || a.Column >= v.Meta.WorldWidth || a.Row >= v.Meta.WorldHeight ||
            (ownOnly && !own)) return null;
        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(v, 0, 6, 19) &&
            !SameObservedArmy(v,hexes,a,own)) return null;
        if (!own && (!hexes.TryGetValue(a.TileIndex, out var tile) || !IsLiveHexState(tile.VisibilityState) ||
            tile.Column != a.Column || tile.Row != a.Row)) return null;
        return a;
    }

    private static bool SameObservedArmy(EmpireCompleteHumanView v, Dictionary<int, HexTileCompleteState> hexes,
        ArmyCompleteState a, bool own) =>
        a.ArmyGuid != 0 && (a.OwnerEmpireIndex == v.Meta.EmpireIndex) == own &&
        a.TileIndex == (long)a.Row * v.Meta.WorldWidth + a.Column &&
        hexes.TryGetValue(a.TileIndex, out var tile) && tile.VisibilityState == "LiveVisible" &&
        tile.Column == a.Column && tile.Row == a.Row &&
        (tile.VisibleArmyGuid == a.ArmyGuid || (!own && tile.VisibleArmyGuid == 0));

    private static bool IsMapConstruction(EmpireCompleteHumanView v, EmpireWideConstructionDto site,
        Dictionary<int, HexTileCompleteState> hexes)
    {
        if (site.TileIndex < 0 || site.TileIndex >= (long)v.Meta.WorldWidth * v.Meta.WorldHeight ||
            string.IsNullOrWhiteSpace(site.DefinitionName) || site.DefinitionName.Equals("Unknown", StringComparison.OrdinalIgnoreCase) ||
            site.Status is "Finished" or "BoughtOut" or "Cancelled") return false;
        bool own = site.EmpireIndex == v.Meta.EmpireIndex;
        if (!ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,19))
            return (own || hexes.TryGetValue(site.TileIndex, out var old) && IsLiveHexState(old.VisibilityState)) &&
                (site.Cost >= 0f || !own && site.IsAllocated && (site.VisibleSiteOnly == true || site.Status == "Visible"));
        if (!site.IsAllocated) return false;
        if (own) return site.VisibleSiteOnly == false;
        // The engine deliberately withholds the cost, timer and current status
        // of foreign sites. They cannot be prerequisites for listing the marker.
        return site.VisibleSiteOnly == true && ProjectViewerRules.VisibleSite(v.Meta,site.EmpireIndex,site.TileIndex,
            tile => hexes.TryGetValue(tile, out var location) && location.VisibilityState == "LiveVisible");
    }

    // Geometric distance is independent of traversal, tile visibility and army
    // movement cost. On staggered rows an extreme lies on a top or bottom row
    // at a west/east edge (wrapped maps have two possible antipodal columns).
    private static int MaximumHexRadius(TurnMetaAndVictoryState m, int x, int y)
    {
        int w = m.WorldWidth;
        int east = m.WorldWrap ? (x + w / 2) % w : w - 1;
        int west = m.WorldWrap ? (x + w - w / 2) % w : 0;
        int Far(int col) => Math.Max(EstimateWrappedHexDistance(x, y, col, 0, w, m.WorldWrap),
            EstimateWrappedHexDistance(x, y, col, m.WorldHeight - 1, w, m.WorldWrap));
        return Math.Max(Far(east), Far(west));
    }

    private static string? SelectHexWindow(EmpireCompleteHumanView v, Dictionary<int, HexTileCompleteState> hexes,
        int? x, int? y, ulong? armyId, int? territoryId, int? radius, out List<HexTileCompleteState> selected,
        out string focus)
    {
        selected = [];
        focus = string.Empty;
        var m = v.Meta;
        if (m.WorldWidth <= 0 || m.WorldHeight <= 0 || 2L*m.WorldWidth + m.WorldHeight > int.MaxValue ||
            (long)m.WorldWidth * m.WorldHeight > int.MaxValue)
            return "World dimensions unavailable.";
        if (x.HasValue && y.HasValue && armyId.HasValue && !territoryId.HasValue)
            return "Choose exactly one map_hex selector. Use x and y for a fixed tile, armyId for the army's observed position, " +
                "or territoryId for a known territory. Check tile and army separately. " +
                "For a route preview, use map_route with your own armyId, destination x and y, and a positive maxTurns.";
        if (x.HasValue != y.HasValue ||
            (x.HasValue ? 1 : 0) + (armyId.HasValue ? 1 : 0) + (territoryId.HasValue ? 1 : 0) != 1)
            return "Choose exactly one map_hex selector: x and y together, one armyId, or one territoryId.";
        if (territoryId is int terr)
        {
            if (radius.HasValue) return "A territory has no radius. Use x and y or armyId for a radius.";
            if (!KnownTerritory(v, hexes, terr)) return "Select one known territoryId from map_atlas.";
            selected = hexes.Values.Where(h => h.TerritoryIndex == terr).OrderBy(h => h.TileIndex).ToList();
            if (selected.Count == 0) return "No explored cells for that territory in this observation.";
            focus = $"Territory #{terr} ({selected.Count} explored hexes)";
            return null;
        }

        if (armyId is ulong id)
        {
            var army = SelectMapArmy(v, hexes, id, false, out bool own);
            if (army == null)
            {
                if(OwnMarkerGap(v,id,null) is {} gap)return gap;
                var desyncRows = v.Military.VisibleForeignArmies.Where(a => a.ArmyGuid == id).Take(2).ToArray();
                if (desyncRows is [var desync] &&
                    hexes.TryGetValue(desync.TileIndex, out var desyncTile) &&
                    desyncTile.VisibilityState == "LiveVisible" &&
                    desyncTile.Column == desync.Column && desyncTile.Row == desync.Row &&
                    desyncTile.VisibleArmyGuid != id)
                {
                    return $"Visible foreign armyId={id} disagrees with its LiveVisible tile marker (VisibleArmyGuid={desyncTile.VisibleArmyGuid}); refresh view_panel(tab=\"military\") and map_hex before targeting.";
                }
                return "Select one own or currently visible armyId from the military panel.";
            }
            x = army.Column;
            y = army.Row;
            focus = $"Army `{id}` @ ({x},{y})";
            if (own)
            {
                float? remaining = EnginePanelInspector.RemainingMovement(army);
                var target = army.GoToDestinationTileIndex;
                string destination = target >= 0 ? $"({target % m.WorldWidth},{target / m.WorldWidth})"
                    : target.HasValue ? "None" : "Unknown";
                focus += $" [LiveMP={EnginePanelInspector.FormatArmyMpDisplay(remaining, army.MovementSpeed)}, GoTo=`{destination}`]" + EnginePanelInspector.ListedRouteNote(v,army);
            }
        }
        else focus = $"Center ({x},{y})";
        if (x is not int col || y is not int row || col < 0 || col >= m.WorldWidth || row < 0 || row >= m.WorldHeight)
            return $"Choose coordinates within x=0..{m.WorldWidth - 1}, y=0..{m.WorldHeight - 1}.";
        int max = MaximumHexRadius(m, col, row);
        if (radius < 0 || radius > max) return $"Radius at ({col},{row}) must be between 0 and {max}.";
        if (radius is null or 0)
        {
            if (hexes.TryGetValue(row * m.WorldWidth + col, out var center)) selected.Add(center);
            focus += ", center cell only";
            return null;
        }
        focus += $", Radius={radius}";
        selected = hexes.Values.Select(h => (Tile: h, Distance: EstimateWrappedHexDistance(col, row, h.Column, h.Row, m.WorldWidth, m.WorldWrap)))
            .Where(t => t.Distance <= radius).OrderBy(t => t.Distance).ThenBy(t => t.Tile.TileIndex).Select(t => t.Tile).ToList();
        return null;
    }
}
