using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

/// <summary>
/// Match 6 Patrol #27 (FB#32): Viewer-owned, per-turn in-memory registry of engine-evaluated Cultural Wonder
/// placement sites per own City (populated from <see cref="WonderPlacementPreviewDto.PerSettlement"/> and
/// <see cref="WonderPlacementPreviewDto.ValidTiles"/> during pre-claim enrichment).
///
/// Human-UI Parity &amp; Anti-Cheat:
/// - Records ONLY viewer-owned settlements and viewer-explored tile coordinates already returned by the read-only
///   viewer-scoped wonder placement preview endpoint.
/// - Every read cross-checks <see cref="EmpireCompleteHumanView.Settlements"/> so foreign/unowned/stale cities
///   can never be emitted.
/// - Zero Contracts/Bridge schema edits required (pure Tier-1 CliHost + Orchestrator).
/// </summary>
public static class WonderPlacementSiteRegistry
{
    public readonly record struct TileCoord(int TileIndex, int Column, int Row, int TerritoryIndex);

    public sealed record CitySiteBreakdown(
        ulong SettlementGuid,
        string SettlementName,
        int ValidTileCount,
        IReadOnlyList<TileCoord> SampleTiles);

    private readonly record struct EntryKey(string GameId, string LoadId, int EmpireIndex, int Turn, string DefinitionName);

    private static readonly object Sync = new();
    private static readonly Dictionary<EntryKey, IReadOnlyList<CitySiteBreakdown>> Entries = new();

    /// <summary>
    /// Stores the viewer-owned per-settlement placement sites from a successful <see cref="WonderPlacementPreviewDto"/>.
    /// Automatically prunes older turns for the same empire so memory stays bounded across 3,000-turn matches.
    /// </summary>
    public static void RecordFromPreview(
        int empireIndex,
        int turn,
        string? definitionName,
        WonderPlacementPreviewDto? preview, string? gameId = null, string? loadId = null)
    {
        if (empireIndex < 0 || turn < 0 || string.IsNullOrWhiteSpace(definitionName) ||
            preview == null || preview.EmpireIndex != empireIndex || preview.DefinitionName != definitionName ||
            !preview.Succeeded || preview.ValidTileCount is null or <0)
            return;

        string normDef = definitionName.Trim();
        var tileInfoByIdx = new Dictionary<int, TileCoord>();
        if (preview.ValidTiles != null)
        {
            foreach (var vt in preview.ValidTiles)
            {
                if (vt != null && vt.TileIndex >= 0 && !tileInfoByIdx.ContainsKey(vt.TileIndex))
                    tileInfoByIdx[vt.TileIndex] = new TileCoord(vt.TileIndex, vt.Column, vt.Row, vt.TerritoryIndex);
            }
        }

        var list = new List<CitySiteBreakdown>();
        if (preview.PerSettlement != null && preview.PerSettlement.Count > 0)
        {
            foreach (var ps in preview.PerSettlement)
            {
                if (ps == null || ps.SettlementGuid == 0UL || ps.ValidTileCount is not int count || count<=0)
                    continue;
                var sampleTiles = (ps.ValidTileIndices ?? new List<int>())
                    .Where(ti => ti >= 0)
                    .Distinct()
                    .Select(ti => tileInfoByIdx.TryGetValue(ti, out var tc)
                        ? tc
                        : new TileCoord(ti, -1, -1, -1))
                    .ToList();
                list.Add(new CitySiteBreakdown(
                    ps.SettlementGuid,
                    ps.SettlementName ?? string.Empty,
                    count,
                    sampleTiles));
            }
        }

        lock (Sync)
        {
            // Evict prior turns for this empire so stale placement sites never leak across turns.
            var staleKeys = Entries.Keys
                .Where(k => k.EmpireIndex == empireIndex && k.Turn != turn)
                .ToList();
            foreach (var sk in staleKeys)
                Entries.Remove(sk);

            var key = new EntryKey(gameId ?? "", loadId ?? "", empireIndex, turn, normDef);
            if (list.Count == 0) Entries.Remove(key);
            else Entries[key] = list;
        }
    }

    /// <summary>Clears cached per-city wonder placement sites for an empire/turn (e.g. mid-turn city/territory change).</summary>
    public static void ClearEmpireTurn(int empireIndex, int turn)
    {
        lock (Sync)
        {
            var keys = Entries.Keys
                .Where(k => k.EmpireIndex == empireIndex && (turn < 0 || k.Turn == turn))
                .ToList();
            foreach (var k in keys)
                Entries.Remove(k);
        }
    }

    /// <summary>Test hook: clears all cached per-city wonder placement entries.</summary>
    public static void ClearAllForTesting()
    {
        lock (Sync)
            Entries.Clear();
    }

    /// <summary>
    /// Returns the viewer-owned per-city placement breakdown for <paramref name="wonder"/> on the current turn,
    /// strictly filtered to settlements present in <paramref name="view"/>.Settlements (zero FoW/foreign leak).
    /// </summary>
    public static List<CitySiteBreakdown> GetOwnCitySites(EmpireCompleteHumanView? view, ArtificialWonderDto? wonder)
    {
        var result = new List<CitySiteBreakdown>();
        if (view?.Meta == null || wonder == null || string.IsNullOrWhiteSpace(wonder.DefinitionName))
            return result;

        IReadOnlyList<CitySiteBreakdown>? raw;
        lock (Sync)
        {
            Entries.TryGetValue(
                new EntryKey(view.Meta.GameId ?? "", view.Meta.LoadId ?? "", view.Meta.EmpireIndex, view.Meta.Turn, wonder.DefinitionName.Trim()),
                out raw);
        }
        if (raw == null || raw.Count == 0)
            return result;

        var ownByGuid = (view.Settlements ?? new List<SettlementCompleteState>())
            .Where(s => s != null && s.SettlementGuid != 0UL)
            .ToDictionary(s => s.SettlementGuid, s => s);

        foreach (var entry in raw)
        {
            if (!ownByGuid.TryGetValue(entry.SettlementGuid, out var ownSett))
                continue;
            string cleanName = MapIdentity.Name(
                string.IsNullOrWhiteSpace(ownSett.Name) ? entry.SettlementName : ownSett.Name,
                $"City_{entry.SettlementGuid}");
            result.Add(entry with { SettlementName = cleanName });
        }
        return result;
    }

    /// <summary>
    /// Concise inline list of viewer-owned cities &amp; sample coordinates where <paramref name="wonder"/> has
    /// engine-valid placement sites, e.g. <c>Tik'al (`cityId=1314`, 1 site: (37,31)[Terr#33])</c>.
    /// </summary>
    public static string FormatEngineSiteBreakdownForPolicy(
        EmpireCompleteHumanView? view,
        ArtificialWonderDto? wonder,
        PromptBudgetPolicy? policy,
        bool includeCoords = true,
        int legacyMaxCities = 4,
        int legacyMaxCoordsPerCity = 3,
        Dictionary<int, HexTileCompleteState>? hexMap = null) =>
        policy?.IsHighCapacity == true
            ? FormatEngineSiteBreakdown(view, wonder, includeCoords, int.MaxValue, int.MaxValue, hexMap)
            : FormatEngineSiteBreakdown(view, wonder, includeCoords, legacyMaxCities, legacyMaxCoordsPerCity, hexMap);

    public static string FormatEngineSiteBreakdown(
        EmpireCompleteHumanView? view,
        ArtificialWonderDto? wonder,
        bool includeCoords = true,
        int maxCities = 4,
        int maxCoordsPerCity = 3,
        Dictionary<int, HexTileCompleteState>? hexMap = null)
    {
        var sites = GetOwnCitySites(view, wonder);
        if (sites.Count == 0 || view?.Meta == null)
            return string.Empty;

        int worldW = Math.Max(1, view.Meta.WorldWidth);
        if (hexMap == null && includeCoords && view.Map?.ExploredHexTiles != null && view.Map.ExploredHexTiles.Count > 0)
            hexMap = LiveMapDatabase.BuildHexLookup(view);

        bool unboundedCities = maxCities == int.MaxValue;
        int cityLimit = maxCities < 0 ? 0 : maxCities;
        bool unboundedCoords = maxCoordsPerCity == int.MaxValue;
        int coordLimit = maxCoordsPerCity < 0 ? 0 : maxCoordsPerCity;
        IEnumerable<CitySiteBreakdown> chosenSites = unboundedCities ? sites : sites.Take(cityLimit);
        var formatted = new List<string>(unboundedCities ? sites.Count : Math.Min(sites.Count, cityLimit));
        foreach (var s in chosenSites)
        {
            string coordPart = string.Empty;
            if (includeCoords && s.SampleTiles.Count > 0)
            {
                IEnumerable<TileCoord> chosenTiles = unboundedCoords ? s.SampleTiles : s.SampleTiles.Take(coordLimit);
                var coords = new List<string>(unboundedCoords ? s.SampleTiles.Count : Math.Min(s.SampleTiles.Count, coordLimit));
                foreach (var tc in chosenTiles)
                {
                    if (!TryResolveCoord(tc, worldW, hexMap, out int col, out int row, out int terrIdx))
                        continue;
                    string terrTag = terrIdx >= 0 ? $"[Terr#{terrIdx}]" : string.Empty;
                    coords.Add($"({col},{row}){terrTag}");
                }
                if (coords.Count > 0)
                {
                    int totalSiteCount = Math.Max(s.ValidTileCount, s.SampleTiles.Count);
                    string moreSites = totalSiteCount > coords.Count
                        ? $" (+{totalSiteCount - coords.Count} more; use map_city(cityId=\"{s.SettlementGuid}\", previewItem=\"{wonder?.DefinitionName}\"))"
                        : string.Empty;
                    coordPart = ": " + string.Join(", ", coords) + moreSites;
                }
            }
            string siteWord = s.ValidTileCount == 1 ? "site" : "sites";
            formatted.Add($"{s.SettlementName} (`cityId={s.SettlementGuid}`, {s.ValidTileCount} {siteWord}{coordPart})");
        }
        if (!unboundedCities && sites.Count > cityLimit)
            formatted.Add($"+{sites.Count - cityLimit} more own city/cities");
        return string.Join("; ", formatted);
    }

    internal const int LegacyMapCityEligibleCitiesLimit = 6;
    internal const int LegacyMapCityEligibleCoordsLimit = 4;

    /// <summary>
    /// Match 6 Patrol #27 (FB#32): Builds the empire-wide own-city placement summary line inside
    /// <c>map_city(cityId, previewItem="&lt;Wonder&gt;")</c>. Uses exact engine per-settlement sites when
    /// recorded in <see cref="WonderPlacementSiteRegistry"/>, and falls back to scanning the viewer's OTHER
    /// own cities' explored territories when the inspected city has 0 local matches while global
    /// <c>ValidPlacementSiteCount &gt; 0</c> (so the player is never misled into guessing which own city fits).
    /// </summary>
    public static string FormatMapCityEligibleCitiesLine(
        EmpireCompleteHumanView? view,
        SettlementCompleteState? inspectedCity,
        ArtificialWonderDto? wonder,
        string localTerrainScanText,
        Dictionary<int, HexTileCompleteState> hexMap,
        HashSet<string> appearedSet) =>
        FormatMapCityEligibleCitiesLineWithCapacity(
            view, inspectedCity, wonder, localTerrainScanText, hexMap, appearedSet, highCapacity: false);

    public static string FormatMapCityEligibleCitiesLineForPolicy(
        EmpireCompleteHumanView? view,
        SettlementCompleteState? inspectedCity,
        ArtificialWonderDto? wonder,
        string localTerrainScanText,
        Dictionary<int, HexTileCompleteState> hexMap,
        HashSet<string> appearedSet,
        PromptBudgetPolicy? policy) =>
        FormatMapCityEligibleCitiesLineWithCapacity(
            view, inspectedCity, wonder, localTerrainScanText, hexMap, appearedSet, policy?.IsHighCapacity == true);

    public static string FormatMapCityEligibleCitiesLineWithCapacity(
        EmpireCompleteHumanView? view,
        SettlementCompleteState? inspectedCity,
        ArtificialWonderDto? wonder,
        string localTerrainScanText,
        Dictionary<int, HexTileCompleteState> hexMap,
        HashSet<string> appearedSet,
        bool highCapacity)
    {
        if (view?.Meta == null || inspectedCity == null || wonder == null)
            return string.Empty;

        string inspectedName = MapIdentity.Name(inspectedCity.Name, $"City_{inspectedCity.SettlementGuid}");
        string wonderTitle = OfficialEnglishLocalization.ResolveOfficialTitle(wonder.DefinitionName, wonder.LocalizedName) ?? wonder.DefinitionName;
        bool localZero = localTerrainScanText.Contains("HasMatchingOwnHex=False", StringComparison.OrdinalIgnoreCase);

        // 1. Prefer exact engine per-settlement sites recorded from WonderPlacementPreviewDto
        var engineSites = GetOwnCitySites(view, wonder);
        if (engineSites.Count > 0)
        {
            var localEntry = engineSites.FirstOrDefault(s => s.SettlementGuid == inspectedCity.SettlementGuid);
            var otherEntries = engineSites.Where(s => s.SettlementGuid != inspectedCity.SettlementGuid).ToList();
            int maxCities = highCapacity ? int.MaxValue : LegacyMapCityEligibleCitiesLimit;
            int maxCoords = highCapacity ? int.MaxValue : LegacyMapCityEligibleCoordsLimit;
            string allSummary = FormatEngineSiteBreakdown(view, wonder, includeCoords: true, maxCities: maxCities, maxCoordsPerCity: maxCoords, hexMap: hexMap);

            if (localEntry == null && otherEntries.Count > 0)
            {
                string directHint = BuildDirectPlaceHint(view, otherEntries[0], hexMap, wonder.DefinitionName, wonderTitle);
                return $"**0** engine-valid site(s) in **{inspectedName}** (`cityId={inspectedCity.SettlementGuid}`), but **valid site(s) exist in other own city/cities**: {allSummary} — {directHint}";
            }
            return $"Engine-valid own-city placement site(s): {allSummary}.";
        }

        // 2. Fallback when registry wasn't populated (e.g. offline/cached DTO with ValidPlacementSiteCount > 0)
        //    and the currently inspected city has 0 local matches: scan ONLY viewer's OTHER own Cities!
        if (!localZero)
            return string.Empty;

        var otherOwnCities = (view.Settlements ?? new List<SettlementCompleteState>())
            .Where(s => s != null &&
                        s.SettlementGuid != inspectedCity.SettlementGuid &&
                        string.Equals(s.Status, "City", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (otherOwnCities.Count == 0)
            return string.Empty;

        var matchingOthers = new List<string>();
        foreach (var other in otherOwnCities)
        {
            var terrSet = new HashSet<int>();
            if (other.MainTerritoryIndex >= 0) terrSet.Add(other.MainTerritoryIndex);
            if (other.AttachedTerritoryIndices != null)
                foreach (int t in other.AttachedTerritoryIndices)
                    if (t >= 0) terrSet.Add(t);
            string otherScan = highCapacity
                ? LiveMapDatabase.BuildPreClaimWonderTerrainCheck(
                    other, wonder, terrSet, hexMap, appearedSet, view.Meta,
                    maxFreeSamples: null, maxAltSamples: null, highCapacity: true)
                : LiveMapDatabase.BuildPreClaimWonderTerrainCheck(other, wonder, terrSet, hexMap, appearedSet, view.Meta);
            if (!otherScan.Contains("HasMatchingOwnHex=True", StringComparison.OrdinalIgnoreCase))
                continue;
            string oName = MapIdentity.Name(other.Name, $"City_{other.SettlementGuid}");
            int egIdx = otherScan.IndexOf("e.g. ", StringComparison.OrdinalIgnoreCase);
            string coordExcerpt = egIdx >= 0 ? otherScan[(egIdx + 5)..].TrimEnd('.', ')') : $"Terrs=[{string.Join(",", terrSet)}]";
            matchingOthers.Add($"**{oName}** (`cityId={other.SettlementGuid}`: {coordExcerpt})");
        }

        if (matchingOthers.Count == 0)
            return string.Empty;

        return $"**0** matching site(s) in **{inspectedName}** (`cityId={inspectedCity.SettlementGuid}`), but matching explored own-territory terrain exists in other own city/cities: {string.Join("; ", matchingOthers)} — inspect `map_city(cityId=..., previewItem=\"{wonderTitle}\")` on that city.";
    }

    private static bool TryResolveCoord(
        TileCoord tc,
        int worldW,
        Dictionary<int, HexTileCompleteState>? hexMap,
        out int col,
        out int row,
        out int terrIdx)
    {
        terrIdx = tc.TerritoryIndex;
        if (hexMap != null && tc.TileIndex >= 0 && hexMap.TryGetValue(tc.TileIndex, out var hx))
        {
            col = hx.Column;
            row = hx.Row;
            if (terrIdx < 0) terrIdx = hx.TerritoryIndex;
            return true;
        }
        if (tc.Column >= 0 && tc.Row >= 0)
        {
            col = tc.Column;
            row = tc.Row;
            return true;
        }
        if (tc.TileIndex >= 0 && worldW > 0)
        {
            col = tc.TileIndex % worldW;
            row = tc.TileIndex / worldW;
            return true;
        }
        col = -1;
        row = -1;
        return false;
    }

    private static string BuildDirectPlaceHint(
        EmpireCompleteHumanView view,
        CitySiteBreakdown targetCity,
        Dictionary<int, HexTileCompleteState>? hexMap,
        string wonderDef,
        string wonderTitle)
    {
        if (targetCity.SampleTiles.Count > 0 &&
            TryResolveCoord(targetCity.SampleTiles[0], Math.Max(1, view.Meta.WorldWidth), hexMap, out int col, out int row, out _))
        {
            return $"after `claim_wonder`, place via `city_queue(cityId=\"{targetCity.SettlementGuid}\", op=\"start_shared\", item=\"{wonderDef}\", x={col}, y={row})` (or inspect `map_city(cityId=\"{targetCity.SettlementGuid}\", previewItem=\"{wonderTitle}\")`).";
        }
        return $"inspect `map_city(cityId=\"{targetCity.SettlementGuid}\", previewItem=\"{wonderTitle}\")` on **{targetCity.SettlementName}**.";
    }
}
