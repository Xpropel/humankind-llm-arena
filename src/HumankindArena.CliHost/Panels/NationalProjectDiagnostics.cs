using System.Globalization;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static class NationalProjectDiagnostics
{
    public static string FormatExclusionRadiusAndSightNote(
        EmpireCompleteHumanView? view,
        SettlementCompleteState? ownCity,
        NationalProjectDefinitionDto? def)
    {
        if (def?.ExclusionRadius is not int er || er <= 0)
            return string.Empty;

        var sb = new StringBuilder();
        sb.Append(FormattableString.Invariant(
            $"ExclusionRadius={er} is checked against placed National Project districts and queued map constructions (not normal districts) and requires the candidate hex plus its full radius-{er} ring to be LiveVisible (any fogged ring hex fails closed)."));

        if (ownCity != null && view?.Map?.ExploredHexTiles is { Count: > 0 } hexes)
        {
            var terrSet = new HashSet<int>();
            if (ownCity.MainTerritoryIndex >= 0) terrSet.Add(ownCity.MainTerritoryIndex);
            if (ownCity.AttachedTerritoryIndices != null)
            {
                foreach (int ti in ownCity.AttachedTerritoryIndices)
                    if (ti >= 0) terrSet.Add(ti);
            }
            if (terrSet.Count > 0)
            {
                int liveVisible = 0;
                int fogged = 0;
                foreach (var h in hexes)
                {
                    if (h == null || !terrSet.Contains(h.TerritoryIndex)) continue;
                    if (string.Equals(h.VisibilityState, "LiveVisible", StringComparison.Ordinal)) liveVisible++;
                    else if (string.Equals(h.VisibilityState, "ExploredFogged", StringComparison.Ordinal)) fogged++;
                }
                if (liveVisible > 0 || fogged > 0)
                {
                    sb.Append(FormattableString.Invariant(
                        $" City territory sight: {liveVisible} LiveVisible, {fogged} ExploredFogged hex(es)"));
                    sb.Append(fogged > 0
                        ? " (scout fogged territory hexes or check another city with full LiveVisible coverage)."
                        : ".");
                }
            }
        }

        if (view?.WondersAndProjects?.NationalProjects is { Count: > 0 } nps &&
            !string.IsNullOrWhiteSpace(def.Family) &&
            view.Meta.WorldWidth > 0)
        {
            var fam = nps.FirstOrDefault(np => np != null && np.IsOwnEmpire &&
                string.Equals(np.Family, def.Family, StringComparison.OrdinalIgnoreCase) &&
                np.LastCompletionTileIndex is int lt && lt >= 0);
            if (fam?.LastCompletionTileIndex is int lastTile && lastTile >= 0)
            {
                int lx = lastTile % view.Meta.WorldWidth;
                int ly = lastTile / view.Meta.WorldWidth;
                sb.Append(FormattableString.Invariant($" Family LastCompletion=({lx},{ly})."));
            }
        }

        return sb.ToString();
    }

    public static string FormatPreviewExclusionRadiusNote(int? exclusionRadius, int? validTileCount)
    {
        if (exclusionRadius is not int er || er <= 0 || validTileCount != 0)
            return string.Empty;

        return FormattableString.Invariant(
            $" ExclusionRadius={er} is checked against placed National Project districts/queued map constructions and requires the candidate hex plus its full radius-{er} ring to be LiveVisible (fogged ring hexes fail closed; scout fogged territory hexes or inspect another city via map_city).");
    }

    public static string FormatDeedFeasibilityNote(EmpireCompleteHumanView? view, CompetitiveDeedDto? cd)
    {
        if (view == null || cd == null || cd.IsSpecified != true ||
            cd.ViewerEmpireIndex != view.Meta.EmpireIndex ||
            cd.CanBeWonByViewer != true || cd.WonByViewer == true)
            return string.Empty;

        if (string.Equals(cd.DeedType, "PerNationalProject", StringComparison.Ordinal) &&
            !string.IsNullOrWhiteSpace(cd.ElementName))
        {
            var defs = view.WondersAndProjects?.NationalProjectDefinitions;
            if (defs == null || defs.Count == 0) return string.Empty;

            var matched = defs.Where(d => d != null &&
                ((!string.IsNullOrWhiteSpace(d.Family) &&
                    (string.Equals(d.Family, cd.ElementName, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals("NationalProjectFamily_" + d.Family, cd.ElementName, StringComparison.OrdinalIgnoreCase))) ||
                string.Equals(d.DefinitionName, cd.ElementName, StringComparison.OrdinalIgnoreCase))).ToList();
            if (matched.Count == 0) return string.Empty;

            bool anyLock = matched.Any(d => d.LockOnCompletion == true);
            if (!anyLock) return string.Empty;

            bool activeOwn = view.WondersAndProjects?.EmpireWideConstructions?.Any(e =>
                e != null && e.EmpireIndex == view.Meta.EmpireIndex && e.IsAllocated &&
                string.Equals(e.Status, "InConstruction", StringComparison.OrdinalIgnoreCase) &&
                matched.Any(d => string.Equals(d.DefinitionName, e.DefinitionName, StringComparison.OrdinalIgnoreCase))) == true;
            if (activeOwn) return string.Empty;

            bool allForbidden = matched.All(d => d.IsForbidden == true);
            int positiveCities = 0;
            int zeroSiteCities = 0;
            if (view.Settlements != null)
            {
                foreach (var s in view.Settlements)
                {
                    if (s == null || !string.Equals(s.Status, "City", StringComparison.OrdinalIgnoreCase) ||
                        s.AvailableConstructions == null) continue;
                    bool cityPos = false;
                    bool cityZero = false;
                    foreach (var ac in s.AvailableConstructions)
                    {
                        if (ac == null || !ac.IsAvailable) continue;
                        if (!matched.Any(d => string.Equals(d.DefinitionName, ac.DefinitionName, StringComparison.OrdinalIgnoreCase)))
                            continue;
                        if (ac.ValidPlacementTilesTotalCount == 0) cityZero = true;
                        else cityPos = true;
                    }
                    if (cityPos) positiveCities++;
                    else if (cityZero) zeroSiteCities++;
                }
            }

            if (positiveCities > 0) return string.Empty;
            if (allForbidden)
                return "Catalog check: all matching family stages report IsForbidden=True (LockOnCompletion=True); open deed status does not override project locks.";
            if (zeroSiteCities > 0)
                return FormattableString.Invariant(
                    $"Catalog check: 0 own cities report >0 placement sites ({zeroSiteCities} city/cities report PlacementCount=0; LockOnCompletion=True); verify map_city and unlock_fail before planning.");
            return string.Empty;
        }

        if (string.Equals(cd.DefinitionName, "Fame_CompetitiveDeed_AllResourcesAccessed", StringComparison.Ordinal))
        {
            var resources = view.Economy?.Resources;
            if (resources == null || resources.Count == 0) return string.Empty;

            var observed = resources.Where(r => r != null &&
                (r.IsDiscovered || r.HasAppeared || r.WorldTotalDepositsCount.HasValue ||
                 r.TotalAccessCountExact.HasValue || r.TotalAccessCount.HasValue)).ToList();
            if (observed.Count == 0) return string.Empty;

            var missing = observed.Where(r =>
                !(r.TotalAccessCountExact is > 0m || (!r.TotalAccessCountExact.HasValue && r.TotalAccessCount is > 0f))).ToList();
            if (missing.Count == 0) return string.Empty;

            var zeroWorld = missing.Where(r => r.WorldTotalDepositsCount == 0)
                .Select(r => !string.IsNullOrWhiteSpace(r.LocalizedName) ? r.LocalizedName!
                    : (!string.IsNullOrWhiteSpace(r.Name) ? r.Name! : r.MapResourceName))
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            string zeroPart = zeroWorld.Count > 0
                ? FormattableString.Invariant(
                    $" ({zeroWorld.Count} report WorldTotalDepositsCount=0: {string.Join(", ", zeroWorld.Take(4))}{(zeroWorld.Count > 4 ? ", ..." : string.Empty)})")
                : string.Empty;

            return FormattableString.Invariant(
                $"Ledger check: {missing.Count} listed resource(s) at 0 own access{zeroPart}; open deed status does not guarantee visible suppliers or world existence (unexplored fog is unknown).");
        }

        return string.Empty;
    }
}
