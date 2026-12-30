using System.Globalization;
using System.Text;
using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class LiveMapDatabase
{
    // Exact odd-r horizontal offset 6-direction neighbors matching Amplitude.Hexagon.Direction: E, NE, NW, W, SW, SE
    // Note: In HUMANKIND WorldPosition(Column, Row), Row+1 is North and Row-1 is South.
    private static readonly (string Dir, int dCol, int dRow)[] EvenRowDirs =
    {
        ("E",  +1,  0),
        ("NE",  0, +1),
        ("NW", -1, +1),
        ("W",  -1,  0),
        ("SW", -1, -1),
        ("SE",  0, -1)
    };

    private static readonly (string Dir, int dCol, int dRow)[] OddRowDirs =
    {
        ("E",  +1,  0),
        ("NE", +1, +1),
        ("NW",  0, +1),
        ("W",  -1,  0),
        ("SW",  0, -1),
        ("SE", +1, -1)
    };

    public const int DefaultWonderTerrainFreeSampleLimit = 6;
    public const int DefaultWonderTerrainAltSampleLimit = 4;

    private static string FormatSampleHexList(
        IReadOnlyList<HexTileCompleteState> matches, int defaultLimit, int? explicitLimit, bool highCapacity, out bool truncated)
    {
        int? cap = (explicitLimit is int lim && lim > 0) ? lim : (highCapacity ? (int?)null : defaultLimit);
        truncated = cap is int shownCap && matches.Count > shownCap;
        var shown = cap is int c ? matches.Take(c) : matches;
        return string.Join(", ", shown.Select(h => $"({h.Column},{h.Row})[Terr#{h.TerritoryIndex}]"));
    }

    public static string BuildPreClaimWonderTerrainCheck(
        SettlementCompleteState city,
        ArtificialWonderDto matchingWonder,
        HashSet<int> ownedTerrSet,
        Dictionary<int, HexTileCompleteState> hexMap,
        HashSet<string> appearedSet,
        TurnMetaAndVictoryState meta) =>
        BuildPreClaimWonderTerrainCheck(
            city, matchingWonder, ownedTerrSet, hexMap, appearedSet, meta,
            maxFreeSamples: DefaultWonderTerrainFreeSampleLimit, maxAltSamples: DefaultWonderTerrainAltSampleLimit, highCapacity: false);

    public static string BuildPreClaimWonderTerrainCheck(
        SettlementCompleteState city,
        ArtificialWonderDto matchingWonder,
        HashSet<int> ownedTerrSet,
        Dictionary<int, HexTileCompleteState> hexMap,
        HashSet<string> appearedSet,
        TurnMetaAndVictoryState meta,
        int? maxFreeSamples,
        int? maxAltSamples,
        bool highCapacity = false)
    {
        if (matchingWonder == null)
            return string.Empty;
        if (matchingWonder.Prerequisites!=null || matchingWonder.PlacementRulesKnown.HasValue)
            return ActionAvailabilityEvaluator.FormatWonderEngineRequirements(matchingWonder)+
                " | Validate candidate tiles with a wonder placement preview.";
        string def = OfficialEnglishLocalization.ResolveParentEmpireWideDefinitionName(matchingWonder.DefinitionName);
        if (string.IsNullOrWhiteSpace(def) || ownedTerrSet.Count == 0 || hexMap.Count == 0)
            return string.Empty;

        var hardOccupiedTiles = new HashSet<int>();
        var replaceableBuiltTiles = new HashSet<int>();
        foreach (var d in city.Districts.Where(d => string.Equals(d.DistrictType, "Extension", StringComparison.OrdinalIgnoreCase) && d.TileIndex >= 0))
        {
            if (IsWonderOverbuildableQuarter(d))
                replaceableBuiltTiles.Add(d.TileIndex);
            else
                hardOccupiedTiles.Add(d.TileIndex);
        }
        var queuedTiles = new HashSet<int>();
        foreach (var q in city.ConstructionQueue.Where(q => q.TargetTileIndex >= 0))
            queuedTiles.Add(q.TargetTileIndex);
        if (city.TileIndex >= 0)
            hardOccupiedTiles.Add(city.TileIndex);

        string nativeReq = matchingWonder.PlacementRequirements ?? string.Empty;
        // Patrol #103 (FB#49): Prioritize structured Batch 2 L4 boolean flags first! Never run naive
        // .Contains("Lake") / .Contains("Mountain") against raw PlacementRequirements text because
        // standard land wonders say "Forbidden terrain: Ocean|CoastalWater|Lake|CityTerrain; Not a mountain hex",
        // which previously misclassified land wonders like Mausoleum at Halicarnassus as Coastal Water!
        string positiveReqText = StripNegatedTerrainClauses(nativeReq);
        bool hasStructuredFlags = matchingWonder.RequiresLuxuryDeposit || matchingWonder.RequiresCoastalWater == true ||
                                  matchingWonder.RequiresMountain || matchingWonder.RequiresRiver ||
                                  !string.IsNullOrWhiteSpace(matchingWonder.TerrainRequirementSummary);
        bool needLuxury = matchingWonder.RequiresLuxuryDeposit ||
                          positiveReqText.Contains("Luxury", StringComparison.OrdinalIgnoreCase) ||
                          (!hasStructuredFlags && def.Contains("HangingGardens", StringComparison.OrdinalIgnoreCase));
        bool needCoast = matchingWonder.RequiresCoastalWater == true ||
                         positiveReqText.Contains("Coastal Water", StringComparison.OrdinalIgnoreCase) ||
                         positiveReqText.Contains("Lake", StringComparison.OrdinalIgnoreCase) ||
                         (!hasStructuredFlags &&
                          (def.Contains("ColossusOfRhodes", StringComparison.OrdinalIgnoreCase) ||
                           def.Contains("LighthouseOfAlexandria", StringComparison.OrdinalIgnoreCase) ||
                           def.Contains("StatueOfLiberty", StringComparison.OrdinalIgnoreCase) ||
                           def.Contains("SydneyOperaHouse", StringComparison.OrdinalIgnoreCase)));
        bool needMountain = matchingWonder.RequiresMountain ||
                            positiveReqText.Contains("Mountain", StringComparison.OrdinalIgnoreCase) ||
                            (!hasStructuredFlags &&
                             (def.Contains("MachuPicchu", StringComparison.OrdinalIgnoreCase) ||
                              def.Contains("ChristTheRedeemer", StringComparison.OrdinalIgnoreCase) ||
                              def.Contains("MaunaKea", StringComparison.OrdinalIgnoreCase)));
        bool needRiver = !needLuxury && !needCoast && !needMountain &&
                         (matchingWonder.RequiresRiver ||
                          positiveReqText.Contains("River", StringComparison.OrdinalIgnoreCase) ||
                          (!hasStructuredFlags &&
                           (def.Contains("BigBen", StringComparison.OrdinalIgnoreCase) ||
                            def.Contains("TajMahal", StringComparison.OrdinalIgnoreCase))));
        bool forbidResourceDeposit = nativeReq.Contains("No resource deposit", StringComparison.OrdinalIgnoreCase);
        bool forbidWater = nativeReq.Contains("Forbidden terrain", StringComparison.OrdinalIgnoreCase) &&
                           (nativeReq.Contains("Ocean", StringComparison.OrdinalIgnoreCase) ||
                            nativeReq.Contains("CoastalWater", StringComparison.OrdinalIgnoreCase) ||
                            nativeReq.Contains("Lake", StringComparison.OrdinalIgnoreCase));
        bool forbidMountain = nativeReq.Contains("Not a mountain", StringComparison.OrdinalIgnoreCase);

        string evaluatedLabel = needLuxury
            ? (forbidWater ? "Land Luxury Resource Deposit hex (non-water)" : "Luxury Resource Deposit hex")
            : (needCoast
                ? "Coastal Water / Lake hex adjacent to land"
                : (needMountain
                    ? "Mountain hex"
                    : (needRiver
                        ? "Walkable River land hex"
                        : "Walkable land hex")));

        var freeMatches = new List<HexTileCompleteState>();
        var queuedMatches = new List<HexTileCompleteState>();
        var overbuildMatches = new List<HexTileCompleteState>();
        foreach (var hx in hexMap.Values)
        {
            if (!ownedTerrSet.Contains(hx.TerritoryIndex))
                continue;
            if (!needLuxury && hardOccupiedTiles.Contains(hx.TileIndex))
                continue;

            bool terrainOk = false;
            if (needLuxury)
            {
                bool isMtn = (hx.TerrainType?.Contains("Mountain", StringComparison.OrdinalIgnoreCase) ?? false) ||
                             (hx.MovementType?.Contains("Mountain", StringComparison.OrdinalIgnoreCase) ?? false);
                bool terrainAllowed = (!forbidWater || !hx.IsWater) && (!forbidMountain || !isMtn);
                terrainOk = terrainAllowed &&
                            TryGetRevealedHexDeposit(hx, appearedSet, out string normDep, out _, out _) &&
                            normDep.StartsWith("Luxury", StringComparison.OrdinalIgnoreCase);
            }
            else if (needCoast)
            {
                if (hx.IsWater && !(hx.MovementType?.Contains("DeepWater", StringComparison.OrdinalIgnoreCase) ?? false))
                {
                    var nbs = GetOrComputeNeighbors(hx, hexMap, meta.WorldWidth, meta.WorldHeight, meta.WorldWrap);
                    terrainOk = nbs.Any(nb => hexMap.TryGetValue(nb.TileIndex, out var nh) && !nh.IsWater);
                }
            }
            else if (needMountain)
            {
                terrainOk = (hx.TerrainType?.Contains("Mountain", StringComparison.OrdinalIgnoreCase) ?? false) ||
                            (hx.MovementType?.Contains("Mountain", StringComparison.OrdinalIgnoreCase) ?? false);
            }
            else if (needRiver)
            {
                bool stoppable = hx.NodeFlags != null && hx.NodeFlags.Contains("Stoppable", StringComparison.OrdinalIgnoreCase);
                bool noDepositOk = !forbidResourceDeposit || !TryGetRevealedHexDeposit(hx, appearedSet, out _, out _, out _);
                terrainOk = !hx.IsWater && stoppable && NormalizeHasRiver(hx) && noDepositOk;
            }
            else
            {
                bool stoppable = hx.NodeFlags != null && hx.NodeFlags.Contains("Stoppable", StringComparison.OrdinalIgnoreCase);
                bool noDepositOk = !forbidResourceDeposit || !TryGetRevealedHexDeposit(hx, appearedSet, out _, out _, out _);
                terrainOk = !hx.IsWater && stoppable && noDepositOk;
            }

            if (!terrainOk) continue;

            if (needLuxury)
            {
                freeMatches.Add(hx);
            }
            else if (queuedTiles.Contains(hx.TileIndex))
            {
                queuedMatches.Add(hx);
            }
            else if (replaceableBuiltTiles.Contains(hx.TileIndex))
            {
                overbuildMatches.Add(hx);
            }
            else
            {
                freeMatches.Add(hx);
            }
        }

        string cName = MapIdentity.Name(city.Name, $"City_{city.SettlementGuid}");
        int totalMatching = freeMatches.Count + queuedMatches.Count + overbuildMatches.Count;
        if (totalMatching == 0)
            return $"`HasMatchingOwnHex=False` [Evaluated Prerequisite: `{evaluatedLabel}`] (`0` matching terrain hexes found inside **{cName}**'s current territories `[Terrs: {string.Join(",", ownedTerrSet)}]` — do NOT claim for this city without matching terrain!).";
        if (freeMatches.Count > 0)
        {
            string sample = FormatSampleHexList(freeMatches, DefaultWonderTerrainFreeSampleLimit, maxFreeSamples, highCapacity, out bool freeTruncated);
            var extras = new List<string>();
            if (queuedMatches.Count > 0) extras.Add($"+{queuedMatches.Count} currently queued");
            if (overbuildMatches.Count > 0) extras.Add($"+{overbuildMatches.Count} replaceable built Quarter(s)");
            string extraTag = extras.Count > 0 ? $" ({string.Join(", ", extras)})" : string.Empty;
            return $"`HasMatchingOwnHex=True` [Evaluated Prerequisite: `{evaluatedLabel}`] (`{freeMatches.Count}` free matching explored hex(es) in **{cName}**'s territories, e.g. {sample}{(freeTruncated ? ", ..." : "")}{extraTag}).";
        }
        var altParts = new List<string>();
        if (queuedMatches.Count > 0)
        {
            string qSample = FormatSampleHexList(queuedMatches, DefaultWonderTerrainAltSampleLimit, maxAltSamples, highCapacity, out bool qTruncated);
            altParts.Add($"`{queuedMatches.Count}` currently occupied by removable queued build(s) [free via `city_queue(cityId, op=\"remove\", index)`], e.g. {qSample}{(qTruncated ? ", ..." : "")}");
        }
        if (overbuildMatches.Count > 0)
        {
            string obSample = FormatSampleHexList(overbuildMatches, DefaultWonderTerrainAltSampleLimit, maxAltSamples, highCapacity, out bool obTruncated);
            altParts.Add($"`{overbuildMatches.Count}` replaceable built Quarter hex(es) [legal `ReplacesBuilt` Wonder overbuild], e.g. {obSample}{(obTruncated ? ", ..." : "")}");
        }
        return $"`HasMatchingOwnHex=True` [Evaluated Prerequisite: `{evaluatedLabel}`] (`0` currently empty unqueued hexes in **{cName}**'s territories, but `{totalMatching}` valid matching hex(es) available: {string.Join("; ", altParts)}).";
    }

    private static string StripNegatedTerrainClauses(string rawReq)
    {
        if (string.IsNullOrWhiteSpace(rawReq)) return string.Empty;
        var kept = new List<string>();
        foreach (string seg in rawReq.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (seg.StartsWith("Forbidden", StringComparison.OrdinalIgnoreCase) ||
                seg.StartsWith("Not ", StringComparison.OrdinalIgnoreCase) ||
                seg.StartsWith("No ", StringComparison.OrdinalIgnoreCase))
                continue;
            kept.Add(seg);
        }
        return string.Join("; ", kept);
    }

    private static bool IsWonderOverbuildableQuarter(DistrictCompleteState? district)
    {
        if (district == null || district.IsMainBorough || district.IsAdministrative) return false;
        if (district.AllowsBoroughExtension.HasValue)
        {
            string dn = district.DefinitionName?.Trim() ?? string.Empty;
            if (dn.Contains("ArtificialWonder", StringComparison.OrdinalIgnoreCase) ||
                dn.Contains("HolySite", StringComparison.OrdinalIgnoreCase) ||
                dn.Contains("Extractor", StringComparison.OrdinalIgnoreCase) ||
                dn.Contains("Wondrous", StringComparison.OrdinalIgnoreCase))
                return false;
            return district.AllowsBoroughExtension == true;
        }
        return IsWonderOverbuildableQuarter(district.DefinitionName);
    }

    private static bool IsWonderOverbuildableQuarter(string? definitionName)
    {
        if (string.IsNullOrWhiteSpace(definitionName)) return false;
        string d = definitionName.Trim();
        if (d.Contains("CityCenter", StringComparison.OrdinalIgnoreCase) ||
            d.Contains("AdministrativeCenter", StringComparison.OrdinalIgnoreCase) ||
            d.Contains("CampCenter", StringComparison.OrdinalIgnoreCase) ||
            d.Contains("ArtificialWonder", StringComparison.OrdinalIgnoreCase) ||
            d.Contains("HolySite", StringComparison.OrdinalIgnoreCase) ||
            d.Contains("Extractor", StringComparison.OrdinalIgnoreCase) ||
            d.Contains("Wondrous", StringComparison.OrdinalIgnoreCase) ||
            d.Contains("Strategic", StringComparison.OrdinalIgnoreCase) ||
            d.Contains("Luxury", StringComparison.OrdinalIgnoreCase) ||
            d.Contains("Harbour", StringComparison.OrdinalIgnoreCase) ||
            d.Contains("Harbor", StringComparison.OrdinalIgnoreCase))
            return false;
        return d.StartsWith("Extension_", StringComparison.OrdinalIgnoreCase);
    }

    public static Dictionary<int, HexTileCompleteState> BuildHexLookup(EmpireCompleteHumanView view)
    {
        var dict = view.Map.ExploredHexTiles != null
            ? new Dictionary<int, HexTileCompleteState>(view.Map.ExploredHexTiles.Count)
            : new Dictionary<int, HexTileCompleteState>();
        if (view.Map.ExploredHexTiles != null)
        {
            foreach (var h in view.Map.ExploredHexTiles)
            {
                // Old player snapshots can omit the state. Such cells carry terrain only.
                // Never accept an explicit spectator/unexplored state in a player lens.
                if (h == null || h.TileIndex < 0 || !IsPlayerHexState(h.VisibilityState)) continue;
                dict[h.TileIndex] = h;
            }
        }
        return dict;
    }

    // Existing map consumers pass a set. Keep the per-frame identity table with it so
    // a revealed definition cannot accidentally grant the same-numbered map token.
    private sealed class PlayerResourceKeys : HashSet<string>
    {
        private readonly Dictionary<string,EmpireResourceStateDto> byKey=new(StringComparer.Ordinal);
        internal PlayerResourceKeys(EmpireCompleteHumanView view) : base(StringComparer.Ordinal)
        {
            var rows=view.Economy?.Resources;
            if(rows==null)return;
            var claims=new Dictionary<string,List<EmpireResourceStateDto>>(StringComparer.Ordinal);
            foreach(var row in rows)
            {
                if(row==null || string.IsNullOrWhiteSpace(row.Name) ||
                    string.IsNullOrWhiteSpace(row.MapResourceName))continue;
                foreach(string key in new[]{row.Name,row.MapResourceName}.Distinct(StringComparer.Ordinal))
                {
                    if(!claims.TryGetValue(key,out var holders))claims[key]=holders=new();
                    holders.Add(row);
                }
            }
            foreach(var pair in claims)
            {
                var row=pair.Value[0];
                if(!ResourceLedger.Visible(view,row) || claims[row.Name].Count!=1 ||
                    claims[row.MapResourceName].Count!=1)continue;
                Add(pair.Key);
                byKey.Add(pair.Key,row);
            }
        }

        internal EmpireResourceStateDto? Resolve(string? token)
        {
            if(string.IsNullOrEmpty(token))return null;
            if(byKey.TryGetValue(token,out var row))return row;
            const string prefix="POI_ResourceDeposit";
            if(!token.StartsWith(prefix,StringComparison.Ordinal))return null;
            string map="Resource"+token[prefix.Length..];
            return byKey.TryGetValue(map,out row) && row.MapResourceName==map ? row : null;
        }
    }

    public static HashSet<string> BuildAppearedResourceSet(EmpireCompleteHumanView view)
    {
        if(Version.TryParse(view.Meta?.BridgeVersion,out var version) && version>=new Version(0,6,17))
            return new PlayerResourceKeys(view);
        // Earlier recordings may lack the map enum or discovery bit.
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (view.Economy?.Resources == null) return set;
        foreach (var r in view.Economy.Resources)
        {
            if (!ResourceLedger.Revealed(r)) continue;
            string norm = OfficialEnglishLocalization.NormalizeInternalResourceId(r.Name);
            set.Add(r.Name);
            if (!string.IsNullOrWhiteSpace(r.MapResourceName))set.Add(r.MapResourceName);
            if (!string.IsNullOrWhiteSpace(norm)) set.Add(norm);
        }
        return set;
    }

    public static string RevealedResourceId(string? token,HashSet<string>? appeared)
    {
        if (string.IsNullOrWhiteSpace(token) || appeared==null || appeared.Count==0)return string.Empty;
        if (appeared is PlayerResourceKeys keys)return keys.Resolve(token)?.Name??string.Empty;
        string norm=OfficialEnglishLocalization.NormalizeInternalResourceId(token);
        return appeared.Contains(token) || appeared.Contains(norm) ? norm : string.Empty;
    }

    public static bool IsResourceRevealed(string? rawResName, HashSet<string> appearedSet) =>
        RevealedResourceId(rawResName,appearedSet).Length>0;

    public static bool IsBoundMapResource(string? token,HashSet<string> appeared) =>
        appeared is PlayerResourceKeys keys
            ? !string.IsNullOrWhiteSpace(token) && keys.Resolve(token)?.MapResourceName==token
            : IsResourceRevealed(token,appeared);

    /// <summary>
    /// Patrol #96 (FB#12 / FB#14 + FoW leak plug): Extracts the raw deposit token from an explored hex
    /// (<c>ResourceDepositName</c>, or <c>PoiName</c>/<c>LandmarkName</c> when <c>POI_ResourceDeposit*</c>
    /// on Bridge v0.6.3 where <c>StateExtractorCore.HasResourceAppearedForEmpire</c> dropped deposits due to
    /// <c>Resource01</c> vs <c>Strategic01</c> mismatch). Always pair with <see cref="IsResourceRevealed"/>!
    /// </summary>
    public static bool TryGetRawHexDepositResourceId(HexTileCompleteState? hx, out string normalizedResourceId, HashSet<string>? appeared = null)
    {
        normalizedResourceId = string.Empty;
        if (hx == null) return false;
        string? raw = !string.IsNullOrWhiteSpace(hx.ResourceDepositName)
            ? hx.ResourceDepositName
            : (!string.IsNullOrWhiteSpace(hx.PoiName) && hx.PoiName.StartsWith("POI_ResourceDeposit", StringComparison.OrdinalIgnoreCase)
                ? hx.PoiName
                : (!string.IsNullOrWhiteSpace(hx.LandmarkName) && hx.LandmarkName.StartsWith("POI_ResourceDeposit", StringComparison.OrdinalIgnoreCase)
                    ? hx.LandmarkName
                    : null));
        if (string.IsNullOrWhiteSpace(raw)) return false;
        normalizedResourceId = appeared==null ? OfficialEnglishLocalization.NormalizeInternalResourceId(raw) :
            RevealedResourceId(raw,appeared);
        return !string.IsNullOrWhiteSpace(normalizedResourceId);
    }

    /// <summary>
    /// 100% FoW-safe deposit resolver for a single explored hex: returns true ONLY when the deposit's resource
    /// is revealed in <paramref name="appearedSet"/> (<c>HasAppeared == true</c>). Unrevealed future-era Strategic
    /// deposits (Iron/Coal/Oil/Aluminium/Uranium before their unlock) return false and are strictly suppressed.
    /// </summary>
    public static bool TryGetRevealedHexDeposit(
        HexTileCompleteState? hx,
        HashSet<string> appearedSet,
        out string normalizedResourceId,
        out string displayTitle,
        out int depositIndex)
    {
        normalizedResourceId = string.Empty;
        displayTitle = string.Empty;
        depositIndex = 0;
        if (hx == null || !IsPlayerHexState(hx.VisibilityState) ||
            appearedSet is PlayerResourceKeys && !string.IsNullOrEmpty(hx.ResourceDepositName) &&
                !IsBoundMapResource(hx.ResourceDepositName,appearedSet) ||
            !TryGetRawHexDepositResourceId(hx, out string normId,appearedSet))
            return false;
        normalizedResourceId = normId;
        displayTitle = OfficialEnglishLocalization.ResolveOfficialTitle(normId,
            (appearedSet as PlayerResourceKeys)?.Resolve(normId)?.LocalizedName) ?? normId;
        depositIndex = hx!.ResourceDepositIndex;
        return true;
    }

    /// <summary>
    /// Returns all FoW-safe revealed deposits inside <paramref name="territory"/>, merging
    /// <c>territory.ExploredResourceDeposits</c> with explored <c>POI_ResourceDeposit*</c> hexes (deduplicated
    /// by <c>TileIndex</c>) so <c>map_atlas</c>, <c>map_pins</c>, <c>map_city</c>, and <c>[L2.4]</c> stay
    /// consistent with <c>map_hex</c> even on Bridge v0.6.3 while never revealing <c>HasAppeared=False</c> deposits.
    /// </summary>
    public static List<ResourceDepositDto> CollectRevealedTerritoryDeposits(
        EmpireCompleteHumanView view,
        TerritoryCompleteState territory,
        HashSet<string> appearedSet,
        IReadOnlyDictionary<int, HexTileCompleteState>? hexMap = null)
    {
        var result = new List<ResourceDepositDto>();
        if (territory == null) return result;
        var seenTiles = new HashSet<int>();
        hexMap ??= BuildHexLookup(view);

        if (territory.ExploredResourceDeposits != null)
        {
            foreach (var d in territory.ExploredResourceDeposits)
            {
                if (d == null || d.TileIndex < 0 || !IsResourceRevealed(d.ResourceName, appearedSet)) continue;
                if (view.Map.HexTilesIncluded && (!hexMap.TryGetValue(d.TileIndex, out var tile) ||
                    tile.TerritoryIndex != territory.TerritoryIndex || tile.Column != d.Column || tile.Row != d.Row ||
                    appearedSet is PlayerResourceKeys && (tile.ResourceDepositIndex!=d.DepositIndex ||
                        tile.ResourceDepositName!=d.ResourceName || !IsBoundMapResource(tile.ResourceDepositName,appearedSet)))) continue;
                if (!seenTiles.Add(d.TileIndex)) continue;
                result.Add(d);
            }
        }

        if (hexMap.Count > 0)
        {
            foreach (var hx in hexMap.Values)
            {
                if (hx == null || hx.TerritoryIndex != territory.TerritoryIndex || seenTiles.Contains(hx.TileIndex))
                    continue;
                if (!TryGetRevealedHexDeposit(hx, appearedSet, out string normId, out string title, out int depIdx))
                    continue;
                seenTiles.Add(hx.TileIndex);
                result.Add(new ResourceDepositDto
                {
                    DepositIndex = depIdx,
                    ResourceName = normId,
                    LocalizedResourceName = title,
                    IsStrategic = (appearedSet as PlayerResourceKeys)?.Resolve(normId)?.IsStrategic ??
                        normId.StartsWith("Strategic", StringComparison.OrdinalIgnoreCase),
                    TerritoryIndex = territory.TerritoryIndex,
                    OwnerEmpireIndex = territory.OwnerEmpireIndex,
                    TileIndex = hx.TileIndex,
                    Column = hx.Column,
                    Row = hx.Row,
                    // A raw tile name cannot prove the presence or absence of an extractor.
                    ExtractorStateKnown = false
                });
            }
        }

        return result;
    }

    /// <summary>Collects all FoW-safe revealed deposits across all explored territories (merging DTO + explored hexes).</summary>
    public static List<ResourceDepositDto> CollectAllRevealedDeposits(
        EmpireCompleteHumanView view,
        HashSet<string> appearedSet,
        IReadOnlyDictionary<int, HexTileCompleteState>? hexMap = null)
    {
        var all = new List<ResourceDepositDto>();
        var mapLookup = hexMap ?? BuildHexLookup(view);
        foreach (var t in view.Map.ExploredTerritories)
        {
            if (t == null) continue;
            all.AddRange(CollectRevealedTerritoryDeposits(view, t, appearedSet, mapLookup));
        }
        return all;
    }

    public static bool IsSteepElevationCliff(HexTileCompleteState from, HexTileCompleteState to)
    {
        // Exact HUMANKIND engine rule (TransitionEvaluator.ComputeTransitionCost & WorldSnapshot.ComputeTilesTransition):
        // Water<->Water bathymetry (e.g. CoastalWater Elev=3 <-> Ocean Elev=1) is NEVER a cliff edge.
        // Edges touching at least one land hex (Land<->Land or Land<->Water coastal bluffs) enforce |ΔElevation| >= 2.
        if (from.IsWater && to.IsWater)
            return false;
        return Math.Abs(from.Elevation - to.Elevation) >= 2;
    }

    /// <summary>
    /// Patrol #135 (FB#3): Exact HUMANKIND 1.31 IL symmetric cliff/mountain-ridge blockage rule between two
    /// EXPLORED adjacent hexes (<c>World.Load</c> IL_00B2..0x00F2, <c>TerritoryPathfindManager.IsConnectionBlockedBetween</c>
    /// IL_002C..0x0058, <c>TransitionEvaluator.ComputeTransitionCost</c> IL_03B3..0x0439).
    /// <c>TileInfo.HasRidge</c> is NOT a 0-based 6-direction cliff bitmask: bit 0 is a whole-hex impassable
    /// Mountain Ridge flag (<c>(RidgeBitmask &amp; 1) != 0</c>) and bits 1..6 are <c>(RidgeAdjacencies &lt;&lt; 1)</c>.
    /// Enforces 100% symmetry on explored pairs while ignoring Bridge v0.6.8's shifted mountain bitmask bits.
    /// </summary>
    public static bool IsExploredEdgeBlockedByCliffOrRidge(
        HexTileCompleteState from,
        HexTileCompleteState to,
        bool? forwardExplicitHasRidge = null)
    {
        if (from == null || to == null)
            return false;
        if (from.IsWater && to.IsWater)
            return false;
        if (IsSteepElevationCliff(from, to))
            return true;
        if ((from.RidgeBitmask & 1) != 0 || (to.RidgeBitmask & 1) != 0)
            return true;

        bool fwd = from.RidgeBitmask == 0 &&
                   (forwardExplicitHasRidge ??
                    (from.Neighbors?.Any(n => n.TileIndex == to.TileIndex && n.HasRidge == true) ?? false));
        bool rev = to.RidgeBitmask == 0 &&
                   (to.Neighbors?.Any(n => n.TileIndex == from.TileIndex && n.HasRidge == true) ?? false);
        return fwd || rev;
    }

    private static List<HexNeighborEdgeDto> GetOrComputeNeighbors(
        HexTileCompleteState hx,
        Dictionary<int, HexTileCompleteState> hexMap,
        int worldWidth,
        int worldHeight,
        bool worldWrap)
    {
        if (hx.Neighbors != null && hx.Neighbors.Count > 0)
        {
            var resolved = new List<HexNeighborEdgeDto>(hx.Neighbors.Count);
            foreach (var n in hx.Neighbors)
            {
                bool hasKnownNb = hexMap.ContainsKey(n.TileIndex);
                resolved.Add(new HexNeighborEdgeDto
                {
                    Direction = n.Direction,
                    TileIndex = n.TileIndex,
                    Column = n.Column,
                    Row = n.Row,
                    HasRidge = hasKnownNb ? n.HasRidge : null,
                    IsExploitable = hasKnownNb ? n.IsExploitable : null,
                    FlowsToNeighbour = hasKnownNb ? n.FlowsToNeighbour : null,
                    VisibleRoadTypes = hasKnownNb && hx.VisibilityState=="LiveVisible" &&
                        hexMap[n.TileIndex].VisibilityState=="LiveVisible" ? n.VisibleRoadTypes : null,
                    CrossesRiver = hasKnownNb ? n.CrossesRiver : null,
                    RiverDownstreamMask = hasKnownNb ? n.RiverDownstreamMask : null
                });
            }
            return resolved;
        }

        var list = new List<HexNeighborEdgeDto>(6);
        if (worldWidth <= 0 || worldHeight <= 0) return list;

        var dirs = (hx.Row & 1) == 0 ? EvenRowDirs : OddRowDirs;
        for (int i = 0; i < dirs.Length; i++)
        {
            int nr = hx.Row + dirs[i].dRow;
            if (nr < 0 || nr >= worldHeight) continue;
            int nc = hx.Column + dirs[i].dCol;
            if (worldWrap) nc = ((nc % worldWidth) + worldWidth) % worldWidth;
            else if (nc < 0 || nc >= worldWidth) continue;

            int nbTileIdx = nr * worldWidth + nc;

            list.Add(new HexNeighborEdgeDto
            {
                Direction = dirs[i].Dir,
                TileIndex = nbTileIdx,
                Column = nc,
                Row = nr
            });
        }
        return list;
    }

    private static int FindKnownWalkableTileInTerritory(
        TerritoryCompleteState t,
        Dictionary<int, HexTileCompleteState> hexMap,
        HashSet<string> appearedSet,
        EmpireCompleteHumanView view,
        out int col,
        out int row)
    {
        bool IsDepositFreeSettleHex(HexTileCompleteState h) =>
            !h.IsWater &&
            h.NodeFlags != null &&
            h.NodeFlags.Contains("Stoppable", StringComparison.OrdinalIgnoreCase) &&
            (!CanSeeImprovements(view, t.OwnerEmpireIndex, h) || string.IsNullOrEmpty(h.DistrictName)) &&
            !TryGetRevealedHexDeposit(h, appearedSet, out _, out _, out _);

        bool centerKnown = hexMap.TryGetValue(t.VisualCenterTileIndex, out var ch) && ch.TerritoryIndex == t.TerritoryIndex;
        int OrderKey(HexTileCompleteState h) => centerKnown
            ? Math.Abs(h.Column - ch!.Column) + Math.Abs(h.Row - ch.Row) : h.TileIndex;
        if (centerKnown && ch != null && IsDepositFreeSettleHex(ch))
        {
            col = ch.Column;
            row = ch.Row;
            return ch.TileIndex;
        }

        var depositFreeCandidate = hexMap.Values
            .Where(h => h.TerritoryIndex == t.TerritoryIndex && IsDepositFreeSettleHex(h))
            .OrderBy(OrderKey)
            .FirstOrDefault();

        if (depositFreeCandidate != null)
        {
            col = depositFreeCandidate.Column;
            row = depositFreeCandidate.Row;
            return depositFreeCandidate.TileIndex;
        }

        var fallbackWalkable = hexMap.Values
            .Where(h => h.TerritoryIndex == t.TerritoryIndex && !h.IsWater && h.NodeFlags != null && h.NodeFlags.Contains("Stoppable", StringComparison.OrdinalIgnoreCase))
            .OrderBy(OrderKey)
            .FirstOrDefault();

        if (fallbackWalkable != null)
        {
            col = fallbackWalkable.Column;
            row = fallbackWalkable.Row;
            return fallbackWalkable.TileIndex;
        }

        col = 0;
        row = 0;
        return -1;
    }

    private static HashSet<int> GetSettlementTerritorySet(SettlementCompleteState s)
    {
        var set = new HashSet<int>(s.AttachedTerritoryIndices);
        if (s.MainTerritoryIndex >= 0) set.Add(s.MainTerritoryIndex);
        return set;
    }

    public static int EstimateWrappedHexDistance(int c1, int r1, int c2, int r2, int worldWidth, bool wrap)
    {
        // Odd rows are displaced half a column east. Doubling the horizontal
        // coordinate makes the straight hex distance exact across the wrap seam.
        int dx = Math.Abs(2 * (c1 - c2) + (r1 & 1) - (r2 & 1));
        if (wrap && worldWidth > 0)
        {
            dx %= 2 * worldWidth;
            dx = Math.Min(dx, 2 * worldWidth - dx);
        }
        int dy = Math.Abs(r1 - r2);
        return Math.Max(dy, (dx + dy) / 2);
    }

    private static bool IsLiveHexState(string? state) =>
        string.Equals(state, "LiveVisible", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(state, "Visible", StringComparison.OrdinalIgnoreCase);

    private static bool IsPlayerHexState(string? state) =>
        string.IsNullOrEmpty(state) || IsLiveHexState(state) ||
        string.Equals(state, "ExploredFogged", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(state, "Detected", StringComparison.OrdinalIgnoreCase);

    // Detection range alone does not establish current line of sight.
    public static string NormalizeHexVisibilityState(string? rawState) =>
        IsLiveHexState(rawState) ? "LiveVisible" : "ExploredFogged";

    private static bool CanSeeImprovements(EmpireCompleteHumanView view, int? owner, HexTileCompleteState? tile) =>
        ViewerMapProjection.CanSeeImprovements(view.Meta.EmpireIndex, owner, IsLiveHexState(tile?.VisibilityState));

    private static string MovementCostText(HexTileCompleteState tile) =>
        tile.MovementCost is float cost && cost >= 0f ? cost.ToString("0.###", CultureInfo.InvariantCulture)
        : tile.MovementCost < 0f ? "Impassable" : "Unknown";

    internal static bool UnextractedDeposit(EmpireCompleteHumanView view, ResourceDepositDto deposit, bool legacyDistrict)
    {
        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 17))
            return deposit.ExtractorStateKnown && deposit.HasExtractor == false;
        return deposit.HasExtractor != true && !legacyDistrict;
    }

    private static string ExtractorStatus(EmpireCompleteHumanView view, ResourceDepositDto deposit,
        IReadOnlyDictionary<int, HexTileCompleteState> hexes, bool ownDistrict)
    {
        bool modern = ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 17);
        if (!modern && ownDistrict) return "BUILT";
        bool own = BridgeViewerSafetyRules.IsEntityOwnedByViewer(view.Meta.EmpireIndex, deposit.OwnerEmpireIndex);
        bool known = own || (hexes.TryGetValue(deposit.TileIndex, out var tile)
            ? IsLiveHexState(tile.VisibilityState) : deposit.ExtractorStateKnown && !view.Map.HexTilesIncluded);
        if (!known) return "Unknown (fog)";
        if (modern && (!deposit.ExtractorStateKnown || !deposit.HasExtractor.HasValue)) return "Unknown (no extractor reading)";
        return deposit.HasExtractor == true ? "BUILT" : "UNBUILT";
    }

    /// <summary>
    /// Guards against the v0.3.0 Bridge bug where TileInfo.RiverIndex (byte, 255 = no river)
    /// was evaluated as RiverIndex &gt; 0 (marking 99% of dry land &amp; ocean hexes as HasRiver = true).
    /// </summary>
    public static bool NormalizeHasRiver(HexTileCompleteState? hx)
    {
        if (hx == null || hx.IsWater)
            return false;
        return hx.HasRiver;
    }

    public static BattleCompleteState? FindActiveBattleInTerritories(
        EmpireCompleteHumanView view,
        HashSet<int> terrIds,
        Dictionary<int, HexTileCompleteState> hexMap)
    {
        if (terrIds.Count == 0 || view.Military.ActiveBattles.Count == 0)
            return null;

        bool hasBesiegedCityInTerr = view.Settlements.Any(s =>
            s.ActiveSiege != null &&
            (terrIds.Contains(s.MainTerritoryIndex) || s.AttachedTerritoryIndices.Any(terrIds.Contains)));

        foreach (var ab in view.Military.ActiveBattles)
        {
            // A spectator pin does not identify any locked route or actionable battle.
            if (ab.IsFinished || ab.BattleGuid==0) continue;
            if (ab.BattleUnits.Any(bu => hexMap.TryGetValue(bu.TileIndex, out var bh) && terrIds.Contains(bh.TerritoryIndex)))
                return ab;
            var mainOwn = view.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == ab.AttackerMainArmyGuid || a.ArmyGuid == ab.DefenderMainArmyGuid);
            if (mainOwn != null && terrIds.Contains(mainOwn.TerritoryIndex))
                return ab;
            var mainFoe = view.Military.VisibleForeignArmies.FirstOrDefault(a => a.ArmyGuid == ab.AttackerMainArmyGuid || a.ArmyGuid == ab.DefenderMainArmyGuid);
            if (mainFoe != null && terrIds.Contains(mainFoe.TerritoryIndex))
                return ab;
            if (hasBesiegedCityInTerr && ab.BattleType?.Contains("Siege", StringComparison.OrdinalIgnoreCase) == true)
                return ab;
        }
        return null;
    }

    internal sealed class BlankTerrainScienceBaselines
    {
        public Dictionary<(int TerritoryIndex, string TerrainType, bool HasRiver), (float MinScience, int Count)> PerTerritory { get; } = new();
        public Dictionary<(string TerrainType, bool HasRiver), (float MinScience, int Count)> UnclaimedGlobal { get; } = new();
    }

    private static readonly HashSet<string> StandardZeroScienceLandTerrains = new(StringComparer.OrdinalIgnoreCase)
    {
        "TerrainType_DryGrass", "TerrainType_Prairie", "TerrainType_WoodLand", "TerrainType_Forest",
        "TerrainType_RockyField", "TerrainType_StoneField", "TerrainType_Sterile", "TerrainType_Wasteland",
        "TerrainType_Marsh", "TerrainType_Swamp", "TerrainType_Tundra", "TerrainType_Snow", "TerrainType_Mountain"
    };

    private static bool IsBlankTileForHumanBaseFims(
        HexTileCompleteState hx,
        HashSet<string> appearedSet,
        IReadOnlyDictionary<int, DistrictCompleteState>? ownBuiltDistrictByTile)
    {
        if (hx == null || hx.IsWater)
            return false;
        if (!string.IsNullOrWhiteSpace(hx.DistrictName))
            return false;
        if (ownBuiltDistrictByTile != null && ownBuiltDistrictByTile.ContainsKey(hx.TileIndex))
            return false;
        if (!string.IsNullOrWhiteSpace(hx.NaturalWonderName))
            return false;
        if (TryGetRevealedHexDeposit(hx, appearedSet, out _, out _, out _))
            return false;
        if (!string.IsNullOrWhiteSpace(hx.PoiName) &&
            !hx.PoiName.StartsWith("POI_ResourceDeposit", StringComparison.OrdinalIgnoreCase))
            return false;
        if (!string.IsNullOrWhiteSpace(hx.LandmarkName) &&
            hx.LandmarkName.StartsWith("POI_", StringComparison.OrdinalIgnoreCase))
            return false;
        return true;
    }

    /// <summary>
    /// Patrol #136 (FB#5/#6/#7 Anti-Cheat FoW Parity Plug): Amplitude's <c>AI.WorldSnapshot.ComputeFimsByTiles</c>
    /// unconditionally adds <c>rawGainPerPointOfInterest</c> (+2 Science for every Strategic Resource Deposit) into
    /// <c>Tile.FimsInfo</c> BEFORE that resource is revealed to the viewer empire. Computes per-(Territory, Terrain,
    /// River) minimum Science baselines across blank explored tiles so isolated unrevealed-deposit +2 Science leaks
    /// are stripped from human-facing <c>Base:[...]</c> and <c>7HexOutpostSum:[...]</c> without ever altering
    /// revealed deposits, non-deposit POIs, Natural Wonders, Districts, or territory-wide infrastructure terrain bonuses.
    /// </summary>
    internal static BlankTerrainScienceBaselines BuildBlankTerrainScienceBaselines(
        IReadOnlyDictionary<int, HexTileCompleteState> hexMap,
        IReadOnlyDictionary<int, TerritoryCompleteState> terrByIdx,
        HashSet<string> appearedSet,
        IReadOnlyDictionary<int, DistrictCompleteState>? ownBuiltDistrictByTile)
    {
        var baselines = new BlankTerrainScienceBaselines();
        foreach (var hx in hexMap.Values)
        {
            if (hx.BaseFims == null || !IsBlankTileForHumanBaseFims(hx, appearedSet, ownBuiltDistrictByTile))
                continue;
            string terrainKey = hx.TerrainType ?? string.Empty;
            bool hasRiver = NormalizeHasRiver(hx);
            if (hx.BaseFims.Science is not float sci || !float.IsFinite(sci))continue;

            var tk = (hx.TerritoryIndex, terrainKey, hasRiver);
            if (baselines.PerTerritory.TryGetValue(tk, out var curT))
                baselines.PerTerritory[tk] = (Math.Min(curT.MinScience, sci), curT.Count + 1);
            else
                baselines.PerTerritory[tk] = (sci, 1);

            bool isUnclaimed = terrByIdx.TryGetValue(hx.TerritoryIndex, out var tr) && tr.OwnerEmpireIndex < 0;
            if (isUnclaimed)
            {
                var gk = (terrainKey, hasRiver);
                if (baselines.UnclaimedGlobal.TryGetValue(gk, out var curG))
                    baselines.UnclaimedGlobal[gk] = (Math.Min(curG.MinScience, sci), curG.Count + 1);
                else
                    baselines.UnclaimedGlobal[gk] = (sci, 1);
            }
        }
        return baselines;
    }

    internal static FimsDto? SanitizeBaseFimsForHumanParity(
        HexTileCompleteState? hx,
        IReadOnlyDictionary<int, TerritoryCompleteState> terrByIdx,
        HashSet<string> appearedSet,
        IReadOnlyDictionary<int, DistrictCompleteState>? ownBuiltDistrictByTile,
        BlankTerrainScienceBaselines? baselines)
    {
        if (hx?.BaseFims == null)
            return hx?.BaseFims;
        if (hx.BaseFims.Science is not float sci || !float.IsFinite(sci))return hx.BaseFims;
        if (sci <= 0.01f || !IsBlankTileForHumanBaseFims(hx, appearedSet, ownBuiltDistrictByTile))
            return hx.BaseFims;

        string terrainKey = hx.TerrainType ?? string.Empty;
        bool hasRiver = NormalizeHasRiver(hx);
        float? sanitizedSci = null;

        if (baselines != null &&
            baselines.PerTerritory.TryGetValue((hx.TerritoryIndex, terrainKey, hasRiver), out var tBase) &&
            tBase.Count >= 2 &&
            tBase.MinScience + 0.01f < sci)
        {
            sanitizedSci = tBase.MinScience;
        }
        else if (terrByIdx.TryGetValue(hx.TerritoryIndex, out var tr) && tr.OwnerEmpireIndex < 0)
        {
            if (baselines != null &&
                baselines.UnclaimedGlobal.TryGetValue((terrainKey, hasRiver), out var gBase) &&
                gBase.Count >= 2 &&
                gBase.MinScience + 0.01f < sci)
            {
                sanitizedSci = gBase.MinScience;
            }
            else if (StandardZeroScienceLandTerrains.Contains(terrainKey) &&
                     sci >= 1.99f && sci <= 2.01f &&
                     (baselines == null ||
                      !baselines.UnclaimedGlobal.TryGetValue((terrainKey, hasRiver), out var gOnly) ||
                      gOnly.Count < 2))
            {
                sanitizedSci = 0f;
            }
        }

        if (!sanitizedSci.HasValue)
            return hx.BaseFims;

        return new FimsDto
        {
            Food = hx.BaseFims.Food,
            Industry = hx.BaseFims.Industry,
            Money = hx.BaseFims.Money,
            Science = sanitizedSci.Value,
            Influence = hx.BaseFims.Influence,
            Faith = hx.BaseFims.Faith,
            Stability = hx.BaseFims.Stability,
            Pollution = hx.BaseFims.Pollution
        };
    }

    private static string StripPrefix(string? val, string prefix)
    {
        if (string.IsNullOrEmpty(val)) return "Unknown";
        return val.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? val[prefix.Length..] : val;
    }
}
