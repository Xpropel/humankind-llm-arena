using System.Globalization;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    private static (HashSet<string> Facilities, HashSet<string> Units) CollectLiveAirDefinitions(EmpireCompleteHumanView view)
    {
        var facilities = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var units = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int seat = view.Meta.EmpireIndex;

        foreach (var city in view.Settlements ?? new List<SettlementCompleteState>())
        {
            if (city == null) continue;
            var airSpawnTiles = new HashSet<int>();
            foreach (var slot in city.UnitSpawnSlots ?? new List<UnitSpawnSlotDto>())
            {
                if (slot == null || slot.UnitSpawnType is not ("Air" or "Missile")) continue;
                if (slot.HasSpawnPoint && slot.TileIndex >= 0) airSpawnTiles.Add(slot.TileIndex);
                if (!string.IsNullOrWhiteSpace(slot.UnlockSource))
                {
                    foreach (var part in slot.UnlockSource.Split('|'))
                        if (!string.IsNullOrWhiteSpace(part)) facilities.Add(part.Trim());
                }
            }
            foreach (var sp in city.AvailableSpawns ?? new List<AvailableSpawnDto>())
            {
                if (sp != null && sp.UnitSpawnType is ("Air" or "Missile") && sp.TileIndex >= 0)
                    airSpawnTiles.Add(sp.TileIndex);
            }
            if (airSpawnTiles.Count > 0 && city.Districts != null)
            {
                foreach (var d in city.Districts)
                    if (d != null && airSpawnTiles.Contains(d.TileIndex) && !string.IsNullOrWhiteSpace(d.DefinitionName))
                        facilities.Add(d.DefinitionName.Trim());
            }
            foreach (var c in city.AvailableConstructions ?? new List<AvailableConstructionDto>())
            {
                if (c == null || string.IsNullOrWhiteSpace(c.DefinitionName) || string.IsNullOrWhiteSpace(c.Category)) continue;
                if (!c.Category.Contains("Air", StringComparison.OrdinalIgnoreCase) &&
                    !c.Category.Contains("Missile", StringComparison.OrdinalIgnoreCase)) continue;
                if (c.IsPositionable == true) facilities.Add(c.DefinitionName.Trim());
                else if (c.IsPositionable == false) units.Add(c.DefinitionName.Trim());
            }
        }

        foreach (var sq in view.Military?.OwnSquadrons ?? new List<SquadronCompleteState>())
        {
            if (sq == null || (seat >= 0 && sq.OwnerEmpireIndex != seat)) continue;
            foreach (var u in sq.Units ?? new List<UnitCompleteState>())
                if (u != null && !string.IsNullOrWhiteSpace(u.DefinitionName))
                    units.Add(u.DefinitionName.Trim());
        }

        return (facilities, units);
    }

    private static bool AirFacility(string? name, HashSet<string>? nativeDefs = null)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        if (nativeDefs != null && nativeDefs.Count > 0)
            return nativeDefs.Contains(name);
        // Legacy fallback only when the snapshot carries no native UnitSpawnSlots/AvailableSpawns/Category facility definitions.
        return name == "Extension_Base_Airfield" || name == "Extension_Base_Airport" || name == "Extension_Base_MissileSilo";
    }

    private static bool AirBuild(string? name, HashSet<string>? nativeFacilities = null, HashSet<string>? nativeUnits = null) =>
        !string.IsNullOrWhiteSpace(name) &&
        (AirFacility(name, nativeFacilities) ||
         (nativeUnits != null && nativeUnits.Contains(name)) ||
         name.StartsWith("AirUnit_", StringComparison.Ordinal));

    private static bool AirBuildOffer(AvailableConstructionDto c, HashSet<string> nativeFacilities, HashSet<string> nativeUnits) =>
        AirFacility(c.DefinitionName, nativeFacilities)
        || (c.Category != null && (c.Category.Contains("Air", StringComparison.OrdinalIgnoreCase) || c.Category.Contains("Missile", StringComparison.OrdinalIgnoreCase)))
        || AirBuild(c.DefinitionName, nativeFacilities, nativeUnits);

    private static void AppendOwnAirInfrastructureTelemetry(StringBuilder text, EmpireCompleteHumanView view, Func<int, string> xy)
    {
        var late = view.LateWarTelemetry;
        if (late?.OwnAirInfrastructure == null) return;
        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19) &&
            (late.Turn!=view.Meta.Turn || late.SandboxFrame!=view.Meta.SandboxFrame ||
             late.ViewerEmpireIndex!=view.Meta.EmpireIndex))return;
        if (late.ViewerEmpireIndex.HasValue && view.Meta.EmpireIndex >= 0 && late.ViewerEmpireIndex.Value != view.Meta.EmpireIndex)
            return;

        var infra = late.OwnAirInfrastructure;
        if (infra.UseAirportResourceAccess != null)
        {
            string resSummary = ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19)
                ? AirportUseDetails(view,late) : infra.UseAirportResourceAccess.Count == 0
                ? "None"
                : string.Join(", ", infra.UseAirportResourceAccess
                    .Where(r => r != null)
                    .Select(r =>
                    {
                        string label = !string.IsNullOrWhiteSpace(r.Resource) ? r.Resource :
                            !string.IsNullOrWhiteSpace(r.ResourceDefinitionName) ? r.ResourceDefinitionName : "Unknown";
                        string minTxt = r.MinimalLevelAccessExact.HasValue ? r.MinimalLevelAccessExact.Value.ToString("0.###", CultureInfo.InvariantCulture) : "Unknown";
                        string optTxt = r.OptimalLevelAccessExact.HasValue ? r.OptimalLevelAccessExact.Value.ToString("0.###", CultureInfo.InvariantCulture) : "Unknown";
                        return $"{label} (min={minTxt}, opt={optTxt})";
                    }));
            text.AppendLine($"Live airport resource requirements: {resSummary}");
        }
        if (infra.AirFieldsInProgressCount is int afCount)
        {
            string afText = afCount >= 0 ? afCount.ToString(CultureInfo.InvariantCulture) : "unknown";
            string sites = infra.AirFieldsInProgressTileIndices is { Count: > 0 }
                ? " @ " + string.Join(", ", infra.AirFieldsInProgressTileIndices.Distinct().Select(xy))
                : string.Empty;
            text.AppendLine($"Airfields in progress: {afText}{sites}");
        }
    }

    private const string ReqAccessPrefix = "Req (have/min/optimal) ";

    private sealed class AirSpawnSiteIndex
    {
        public Dictionary<int, List<SquadronCompleteState>> OwnSquadronsByTile { get; } = new();
        public Dictionary<int, string> CityNameByTile { get; } = new();
        public Dictionary<int, ulong> CityGuidByTile { get; } = new();
        public Dictionary<int, string> DistrictStatusByTile { get; } = new();
        public Dictionary<int, string> DefinitionNameByTile { get; } = new();
        public Dictionary<int, ulong> DistrictGuidByTile { get; } = new();
        public List<int> ValidSiloTiles { get; } = new();
        public List<int> ValidAirportTiles { get; } = new();
        public List<int> ExtraBuiltAerodromeTiles { get; } = new();
        public List<int> ExtraBuiltAirportTiles { get; } = new();
    }

    private static AirSpawnSiteIndex BuildAirSpawnSiteIndex(EmpireCompleteHumanView view)
    {
        var index = new AirSpawnSiteIndex();
        if (view?.Military == null) return index;

        int seat = view.Meta.EmpireIndex;
        int width = view.Meta.WorldWidth;
        int height = view.Meta.WorldHeight;
        long worldSize = width > 0 && height > 0 ? (long)width * height : 0L;

        // Strictly viewer-owned squadrons indexed by tile (never leak foreign squadrons).
        foreach (var sq in view.Military.OwnSquadrons ?? new List<SquadronCompleteState>())
        {
            if (sq == null || (seat >= 0 && sq.OwnerEmpireIndex != seat) || sq.TileIndex < 0)
                continue;
            if (!index.OwnSquadronsByTile.TryGetValue(sq.TileIndex, out var list))
            {
                list = new List<SquadronCompleteState>(1);
                index.OwnSquadronsByTile[sq.TileIndex] = list;
            }
            list.Add(sq);
        }

        var settlements = view.Settlements ?? new List<SettlementCompleteState>();
        void MapTileOwner(int tile, SettlementCompleteState settlement, string cityName)
        {
            if (tile < 0) return;
            if (!index.CityNameByTile.ContainsKey(tile))
                index.CityNameByTile[tile] = cityName;
            if (settlement.SettlementGuid != 0UL && !index.CityGuidByTile.ContainsKey(tile))
                index.CityGuidByTile[tile] = settlement.SettlementGuid;
        }
        foreach (var s in settlements)
        {
            if (s == null) continue;
            string cityName = MapIdentity.Name(s.Name);
            foreach (var d in s.Districts ?? new List<DistrictCompleteState>())
            {
                if (d == null || d.TileIndex < 0) continue;
                MapTileOwner(d.TileIndex, s, cityName);
                if (!string.IsNullOrWhiteSpace(d.Status) && !index.DistrictStatusByTile.ContainsKey(d.TileIndex))
                    index.DistrictStatusByTile[d.TileIndex] = d.Status.Trim();
                if (!string.IsNullOrWhiteSpace(d.DefinitionName) && !index.DefinitionNameByTile.ContainsKey(d.TileIndex))
                    index.DefinitionNameByTile[d.TileIndex] = d.DefinitionName.Trim();
                if (d.DistrictGuid > 0UL && !index.DistrictGuidByTile.ContainsKey(d.TileIndex))
                    index.DistrictGuidByTile[d.TileIndex] = d.DistrictGuid;
            }
        }
        foreach (var s in settlements)
        {
            if (s == null) continue;
            string cityName = MapIdentity.Name(s.Name);
            foreach (var slot in s.UnitSpawnSlots ?? new List<UnitSpawnSlotDto>())
                if (slot != null) MapTileOwner(slot.TileIndex, s, cityName);
        }
        foreach (var s in settlements)
        {
            if (s == null) continue;
            string cityName = MapIdentity.Name(s.Name);
            foreach (var sp in s.AvailableSpawns ?? new List<AvailableSpawnDto>())
                if (sp != null) MapTileOwner(sp.TileIndex, s, cityName);
        }

        void CollectValid(List<int>? raw, List<int> dest)
        {
            var seen = new HashSet<int>();
            foreach (int t in raw ?? new List<int>())
                if (t >= 0 && (worldSize == 0L || t < worldSize) && seen.Add(t))
                    dest.Add(t);
        }

        CollectValid(view.Military.MissileSiloTileIndices, index.ValidSiloTiles);
        CollectValid(view.Military.AirportTileIndices, index.ValidAirportTiles);

        var knownAirSet = new HashSet<int>(index.ValidAirportTiles);
        var seenExtraAero = new HashSet<int>();
        var seenExtraPort = new HashSet<int>();
        foreach (var s in view.Settlements ?? new List<SettlementCompleteState>())
        {
            if (s == null) continue;
            foreach (var d in s.Districts ?? new List<DistrictCompleteState>())
            {
                if (d == null || d.TileIndex < 0 || (worldSize > 0L && d.TileIndex >= worldSize)) continue;
                if (string.Equals(d.Status?.Trim(), "Ruined", StringComparison.OrdinalIgnoreCase)) continue;
                if (knownAirSet.Contains(d.TileIndex)) continue;
                if (string.Equals(d.DefinitionName?.Trim(), "Extension_Base_Airfield", StringComparison.OrdinalIgnoreCase) && seenExtraAero.Add(d.TileIndex))
                    index.ExtraBuiltAerodromeTiles.Add(d.TileIndex);
                else if (string.Equals(d.DefinitionName?.Trim(), "Extension_Base_Airport", StringComparison.OrdinalIgnoreCase) && seenExtraPort.Add(d.TileIndex))
                    index.ExtraBuiltAirportTiles.Add(d.TileIndex);
            }
        }
        return index;
    }

    private static string FormatSquadronOccupancyUnits(SquadronCompleteState s)
    {
        int obs = s.Units != null ? s.Units.Count(u => u != null) : 0;
        bool incomplete = s.OwnRosterVerified == false || (obs > 0 && s.UnitCount > obs);
        int shown = s.UnitCount > 0 ? s.UnitCount : obs;
        if (!incomplete) return $"{shown}u";
        return shown > 0 ? $"{shown}u, {obs}/{shown} obs, unverified" : "unverified";
    }

    private static string FormatEmpireSpawnSiteEntry(AirSpawnSiteIndex index, int tile, Func<int, string> xy)
    {
        var notes = new List<string>(3);
        if (index.OwnSquadronsByTile.TryGetValue(tile, out var occ) && occ.Count > 0)
            notes.Add("occ " + string.Join(",", occ.Select(s => $"sq={s.SquadronGuid}({FormatSquadronOccupancyUnits(s)})")));
        if (index.CityNameByTile.TryGetValue(tile, out string? cityName))
            notes.Add(cityName);
        if (index.DistrictStatusByTile.TryGetValue(tile, out string? status) &&
            !string.Equals(status, "Normal", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(status, "None", StringComparison.OrdinalIgnoreCase))
            notes.Add($"status={status}");
        return notes.Count > 0 ? $"{xy(tile)}[{string.Join("; ", notes)}]" : xy(tile);
    }

    private static void AppendEmpireSpawnSitesSummary(StringBuilder text, AirSpawnSiteIndex index, Func<int, string> xy)
    {
        text.AppendLine("### Empire Air & Missile Spawn Sites");
        AppendEmpireAirfieldHeaderLines(text, index, xy);
        text.AppendLine(index.ValidSiloTiles.Count == 0
            ? "- Missile Silos (0): none built"
            : $"- Missile Silos ({index.ValidSiloTiles.Count}): " +
              string.Join(", ", index.ValidSiloTiles.Select(t => FormatEmpireSpawnSiteEntry(index, t, xy))));
    }

    private static void AppendPatrolCoverageSummary(StringBuilder text, EmpireCompleteHumanView view, AirSpawnSiteIndex spawnIndex)
    {
        AirPatrolCoverageHelper.AppendAirPanelPatrolCoverageSummary(text, view);
    }

    private const int LegacyMaxShownOutsideSites = 3;
    private const int LegacyMaxShownPlacementCandidates = 3;

    private static string FormatSpawnPointBlockerHint(
        EmpireCompleteHumanView view,
        SettlementCompleteState city,
        string failureFlags,
        Func<int, string> xy,
        AirSpawnSiteIndex? prebuiltIndex = null,
        bool hoistEmpireSites = false,
        bool compactAirHint = false,
        bool compactMissileHint = false,
        PromptBudgetPolicy? policy = null)
    {
        if (string.IsNullOrWhiteSpace(failureFlags) || view?.Military == null)
            return string.Empty;

        bool missingMissile = failureFlags.Contains("NoMissileSpawnPointAvailable", StringComparison.OrdinalIgnoreCase);
        bool missingAir = failureFlags.Contains("NoAirSpawnPointAvailable", StringComparison.OrdinalIgnoreCase);
        bool spawnFull = failureFlags.Contains("SettlementSpawnLocationIsFull", StringComparison.OrdinalIgnoreCase);
        if (!missingMissile && !missingAir && !spawnFull)
            return string.Empty;

        var index = prebuiltIndex ?? BuildAirSpawnSiteIndex(view);

        // Map known own-city district tiles so we can tell whether each empire silo/airport
        // sits inside THIS city's territory, inside another own city, or is occupied by a squadron.
        var thisCityTiles = new HashSet<int>();
        var thisCityDistrictStatus = new Dictionary<int, string>();
        foreach (var d in city.Districts ?? new List<DistrictCompleteState>())
        {
            if (d == null || d.TileIndex < 0) continue;
            thisCityTiles.Add(d.TileIndex);
            if (!string.IsNullOrWhiteSpace(d.Status))
                thisCityDistrictStatus[d.TileIndex] = d.Status.Trim();
        }
        foreach (var slot in city.UnitSpawnSlots ?? new List<UnitSpawnSlotDto>())
            if (slot != null && slot.TileIndex >= 0) thisCityTiles.Add(slot.TileIndex);
        foreach (var sp in city.AvailableSpawns ?? new List<AvailableSpawnDto>())
            if (sp != null && sp.TileIndex >= 0) thisCityTiles.Add(sp.TileIndex);

        var otherCityByTile = new Dictionary<int, string>();
        if (!hoistEmpireSites)
        {
            foreach (var other in view.Settlements ?? new List<SettlementCompleteState>())
            {
                if (other == null || other.SettlementGuid == city.SettlementGuid) continue;
                string otherName = MapIdentity.Name(other.Name);
                foreach (var d in other.Districts ?? new List<DistrictCompleteState>())
                    if (d != null && d.TileIndex >= 0 && !otherCityByTile.ContainsKey(d.TileIndex))
                        otherCityByTile[d.TileIndex] = otherName;
                foreach (var slot in other.UnitSpawnSlots ?? new List<UnitSpawnSlotDto>())
                    if (slot != null && slot.TileIndex >= 0 && !otherCityByTile.ContainsKey(slot.TileIndex))
                        otherCityByTile[slot.TileIndex] = otherName;
            }
        }

        string DescribeSites(List<int> validTiles, string singular, string plural, string shortPlural, string builtPlural, bool useCompactHoistHint)
        {
            if (validTiles.Count == 0)
                return $"0 empire {plural} built";

            var inCityEntries = new List<string>();
            var outsideEntries = new List<string>();
            int occupiedInCity = 0;
            foreach (int tile in validTiles)
            {
                bool inCity = thisCityTiles.Contains(tile);
                var occ = index.OwnSquadronsByTile.TryGetValue(tile, out var sqs) ? sqs : null;
                if (inCity)
                {
                    var notes = new List<string>(2);
                    if (occ is { Count: > 0 })
                    {
                        occupiedInCity++;
                        notes.Add("occupied by " + string.Join(",", occ.Select(s => $"squadronId={s.SquadronGuid}({FormatSquadronOccupancyUnits(s)})")));
                    }
                    if (thisCityDistrictStatus.TryGetValue(tile, out string? status) &&
                        !string.Equals(status, "Normal", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(status, "None", StringComparison.OrdinalIgnoreCase))
                    {
                        notes.Add($"status={status}");
                    }
                    inCityEntries.Add(notes.Count > 0 ? $"{xy(tile)}[{string.Join("; ", notes)}]" : xy(tile));
                }
                else
                {
                    if (hoistEmpireSites)
                    {
                        outsideEntries.Add(string.Empty);
                    }
                    else
                    {
                        var notes = new List<string>(2);
                        if (occ is { Count: > 0 })
                            notes.Add("occ " + string.Join(",", occ.Select(s => $"sq={s.SquadronGuid}({FormatSquadronOccupancyUnits(s)})")));
                        if (otherCityByTile.TryGetValue(tile, out string? otherCityName))
                            notes.Add(otherCityName);
                        outsideEntries.Add(notes.Count > 0 ? $"{xy(tile)}[{string.Join("; ", notes)}]" : xy(tile));
                    }
                }
            }

            string noun = validTiles.Count == 1 ? singular : plural;
            if (inCityEntries.Count == 0)
            {
                if (hoistEmpireSites)
                    return useCompactHoistHint
                        ? $"0 built {builtPlural} in this city"
                        : $"0 {shortPlural} in city";
                int maxShown = policy?.IsHighCapacity == true ? int.MaxValue : LegacyMaxShownOutsideSites;
                string shown = string.Join(", ", outsideEntries.Take(maxShown));
                string more = outsideEntries.Count > maxShown ? $", +{outsideEntries.Count - maxShown} more" : string.Empty;
                return $"{validTiles.Count} empire {noun} at {shown}{more} — none in this city's territory";
            }

            string inCityText = string.Join(", ", inCityEntries);
            string otherNote = outsideEntries.Count > 0 ? $"; +{outsideEntries.Count} outside city" : string.Empty;
            string reason = occupiedInCity == inCityEntries.Count
                ? "in-city spawn occupied"
                : "no free active spawn slot in this city";
            return $"{inCityEntries.Count}/{validTiles.Count} empire {noun} in city: {inCityText}{otherNote} — {reason}";
        }

        var parts = new List<string>(3);
        if (missingMissile)
            parts.Add(DescribeSites(index.ValidSiloTiles, "missile silo", "missile silos", "silos", "silos", compactMissileHint));
        if (missingAir)
            parts.Add(DescribeSites(index.ValidAirportTiles, "airfield/airport", "airfields/airports", "airfields/airports", "airfields", compactAirHint));
        if (spawnFull)
        {
            var fullSites = index.ValidAirportTiles.Concat(index.ValidSiloTiles)
                .Where(t => thisCityTiles.Contains(t) && index.OwnSquadronsByTile.TryGetValue(t, out var sqs) && sqs.Count > 0)
                .Distinct()
                .Select(t => $"{xy(t)}[{string.Join(",", index.OwnSquadronsByTile[t].Select(s => $"squadronId={s.SquadronGuid}({FormatSquadronOccupancyUnits(s)})"))}]")
                .ToList();
            string siteNote = fullSites.Count > 0 ? $" at {string.Join(", ", fullSites)}" : string.Empty;
            parts.Add($"in-city spawn slot full{siteNote} — relocate/launch/disband an occupying squadron/army, switch spawn via `change_unit_spawn_position`, or build another airfield/silo");
        }
        return string.Join("; ", parts);
    }

    private static string ExtractAccessBody(EmpireCompleteHumanView view, AvailableConstructionDto c)
    {
        string access = CatalogQuote.Access(view, c);
        if (access.Length == 0) return string.Empty;
        return access.StartsWith(ReqAccessPrefix, StringComparison.Ordinal)
            ? access.Substring(ReqAccessPrefix.Length)
            : access;
    }

    private static HashSet<string> AppendCommonResourceAccessLegend(
        StringBuilder text,
        EmpireCompleteHumanView view,
        List<(SettlementCompleteState City, List<UnitSpawnSlotDto> Slots, List<AvailableConstructionDto> Builds, List<string> Queued)> cityEntries)
    {
        var hoistedDefs = new HashSet<string>(StringComparer.Ordinal);
        var bodyOfferCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var defBodies = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var defOrder = new List<string>();

        foreach (var entry in cityEntries)
        {
            foreach (var c in entry.Builds)
            {
                if (c == null || string.IsNullOrWhiteSpace(c.DefinitionName)) continue;
                string def = c.DefinitionName.Trim();
                string body = ExtractAccessBody(view, c);
                if (!defBodies.TryGetValue(def, out var set))
                {
                    set = new HashSet<string>(StringComparer.Ordinal);
                    defBodies[def] = set;
                    defOrder.Add(def);
                }
                set.Add(body);
                if (body.Length > 0)
                    bodyOfferCounts[body] = bodyOfferCounts.TryGetValue(body, out int cnt) ? cnt + 1 : 1;
            }
        }

        var groupsByBody = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (string def in defOrder)
        {
            var set = defBodies[def];
            if (set.Count != 1) continue;
            string body = set.First();
            if (body.Length == 0 || !bodyOfferCounts.TryGetValue(body, out int totalOffers) || totalOffers < 2)
                continue;
            hoistedDefs.Add(def);
            if (!groupsByBody.TryGetValue(body, out var defs))
            {
                defs = new List<string>();
                groupsByBody[body] = defs;
            }
            defs.Add(def);
        }

        if (groupsByBody.Count == 0)
            return hoistedDefs;

        var ordered = groupsByBody
            .OrderByDescending(kv => bodyOfferCounts[kv.Key])
            .ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .ToList();
        if (ordered.Count == 1)
        {
            text.AppendLine($"- **Common Resource Access (have/min/optimal)**: `{ordered[0].Key}` ({string.Join(", ", ordered[0].Value)})");
        }
        else
        {
            text.AppendLine("- **Common Resource Access (have/min/optimal)** (omitted per-city below):");
            foreach (var kv in ordered)
                text.AppendLine($"  - `{kv.Key}`: {string.Join(", ", kv.Value)}");
        }
        return hoistedDefs;
    }

    private static string FormatAirBuildCostCompact(
        EmpireCompleteHumanView view,
        AvailableConstructionDto c,
        HashSet<string>? hoistedAccessDefs = null,
        bool hasCommonAccessLegend = false)
    {
        var costParts = new List<string>(5)
        {
            $"Ind={ConstructionQueueTiming.CatalogCost(c)}"
        };
        if (c.ExactTurnsToBuild is >= 0 and < int.MaxValue)
            costParts.Add($"{c.ExactTurnsToBuild}t");
        decimal? popInstant = ConstructionDuration.ObservedAmount(c.UiBuyoutPrices?.PopulationInstantCost, c.PopulationInstantCost);
        if (popInstant > 0m)
            costParts.Add("pop=" + CityReadings.Text(popInstant));
        bool accessHoisted = hoistedAccessDefs != null &&
            !string.IsNullOrWhiteSpace(c.DefinitionName) &&
            hoistedAccessDefs.Contains(c.DefinitionName.Trim());
        if (!accessHoisted)
        {
            string access = CatalogQuote.Access(view, c);
            if (access.Length > 0)
            {
                costParts.Add(hasCommonAccessLegend && access.StartsWith(ReqAccessPrefix, StringComparison.Ordinal)
                    ? "Req " + access.Substring(ReqAccessPrefix.Length)
                    : access);
            }
        }
        if (CatalogQuote.MoneyAllowed(c))
            costParts.Add($"$={CatalogQuote.Money(c)}");
        return string.Join(", ", costParts);
    }

    public static string RenderAirSiteSummaryAndProductionForPolicy(EmpireCompleteHumanView view, PromptBudgetPolicy? policy)
    {
        var sb = new StringBuilder();
        AppendAirSiteSummaryAndProduction(sb, view, policy);
        return sb.ToString();
    }

    public static string RenderAirSiteSummaryAndProduction(EmpireCompleteHumanView view, bool highCapacity) =>
        RenderAirSiteSummaryAndProductionForPolicy(view, highCapacity ? PromptBudgetPolicy.HighCapacity1M70 : null);

    private static void AppendAirSiteSummaryAndProduction(StringBuilder text, EmpireCompleteHumanView view, PromptBudgetPolicy? policy = null)
    {
        var mil = view.Military;
        int width = view.Meta.WorldWidth;
        string Sites(List<int> tiles) => width <= 0 || tiles.Count == 0 ? "None listed" :
            string.Join(", ", tiles.Where(t => t >= 0 && t < (long)width * view.Meta.WorldHeight).Distinct()
                .Select(t => $"({t % width},{t / width})"));

        if (width <= 0)
        {
            text.AppendLine($"Airfields and airports {Sites(mil.AirportTileIndices)} | {AirportUseLabel(view)}");
            text.AppendLine($"Silos {Sites(mil.MissileSiloTileIndices)} | Train stations {Sites(mil.TrainStationTileIndices)}");
            return;
        }

        var (nativeFacilities, nativeUnits) = CollectLiveAirDefinitions(view);
        var cities = view.Settlements.Where(c => c.Status == "City").ToList();
        var spawnIndex = BuildAirSpawnSiteIndex(view);
        long worldSize = width > 0 && view.Meta.WorldHeight > 0 ? (long)width * view.Meta.WorldHeight : 0L;
        bool compactMultiCity = cities.Count >= 4;
        var cityEntries = new List<(SettlementCompleteState City, List<UnitSpawnSlotDto> Slots, List<AvailableConstructionDto> Builds, List<string> Queued)>(cities.Count);
        bool anySpawnBlocked = false;
        foreach (var city in cities)
        {
            var slots = city.UnitSpawnSlots.Where(s => s.UnitSpawnType is "Air" or "Missile" && s.HasSpawnPoint).ToList();
            var builds = city.AvailableConstructions.Where(c => AirBuildOffer(c, nativeFacilities, nativeUnits)).ToList();
            var queued = city.ConstructionQueue.Where(q => AirBuild(q.DefinitionName, nativeFacilities, nativeUnits)).Select(q => q.DefinitionName).ToList();
            bool hasOwnedSite = slots.Count > 0 || CityOwnsAnyAirOrMissileSite(city, spawnIndex, worldSize);
            if (!hasOwnedSite && builds.Count == 0 && queued.Count == 0) continue;
            if (!anySpawnBlocked)
            {
                foreach (var b in builds)
                {
                    if (b.IsAvailable) continue;
                    string fl = !string.IsNullOrWhiteSpace(b.FullFailureFlags) && b.FullFailureFlags != "None" ? b.FullFailureFlags : (b.FailureFlags ?? string.Empty);
                    if (fl.Contains("NoMissileSpawnPointAvailable", StringComparison.OrdinalIgnoreCase) ||
                        fl.Contains("NoAirSpawnPointAvailable", StringComparison.OrdinalIgnoreCase))
                    {
                        anySpawnBlocked = true;
                        break;
                    }
                }
            }
            cityEntries.Add((city, slots, builds, queued));
        }

        bool hoistEmpireSites = compactMultiCity && cityEntries.Count > 0 &&
            (spawnIndex.ValidAirportTiles.Count > 0 || spawnIndex.ValidSiloTiles.Count > 0 || anySpawnBlocked);

        bool separateRailTransit = ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 19);
        string XY(int i) => i < 0 || i >= (long)width * view.Meta.WorldHeight ? "Unknown" : $"({i % width},{i / width})";
        if (hoistEmpireSites)
        {
            text.AppendLine(separateRailTransit
                ? AirportUseLabel(view)
                : $"{AirportUseLabel(view)} | Train stations: {Sites(mil.TrainStationTileIndices)}");
        }
        else
        {
            text.AppendLine($"{FormatInlineAirfieldHeader(spawnIndex, XY)} | {AirportUseLabel(view)}");
            text.AppendLine(separateRailTransit
                ? $"Silos {Sites(mil.MissileSiloTileIndices)}"
                : $"Silos {Sites(mil.MissileSiloTileIndices)} | Train stations {Sites(mil.TrainStationTileIndices)}");
        }
        AppendOwnAirInfrastructureTelemetry(text, view, XY);
        AppendPatrolCoverageSummary(text, view, spawnIndex);
        var research = view.Technology.AllTechnologies.Where(t => t.UnlockedConstructibles?.Any(u => AirBuild(u, nativeFacilities, nativeUnits)) == true)
            .OrderBy(t => t.EraIndex).ThenBy(t => t.DefinitionName, StringComparer.Ordinal).ToList();
        if (research.Count > 0)
        {
            text.AppendLine("### Air & facility research");
            var completedTechs = research.Where(t => string.Equals(t.State, "Completed", StringComparison.OrdinalIgnoreCase)).ToList();
            bool collapseCompleted = policy?.IsHighCapacity != true && completedTechs.Count >= 3;
            if (collapseCompleted)
            {
                text.AppendLine($"- Completed ({completedTechs.Count}): " +
                    string.Join(", ", completedTechs.Select(t => string.IsNullOrWhiteSpace(t.LocalizedName) ? t.DefinitionName : $"{t.DefinitionName} ({t.LocalizedName})")));
            }
            foreach (var t in research)
            {
                if (collapseCompleted && string.Equals(t.State, "Completed", StringComparison.OrdinalIgnoreCase))
                    continue;
                string progress = t.IsInQueue == true
                    ? $" | Queued {ResearchQueueTiming.Value(ResearchQueueTiming.Invested(t))}/{ResearchQueueTiming.Value(ResearchQueueTiming.Cost(t))} science" : t.IsInQueue == null ? " | Queue status unavailable" : "";
                var missing = TurnPromptAssembler.ResolveUnsatisfiedPrerequisites(t,null);
                string unmet = missing.Count > 0 ? " | Missing " + string.Join(" OR ", missing) : "";
                string unlocks = string.Join(", ", t.UnlockedConstructibles.Where(u => AirBuild(u, nativeFacilities, nativeUnits)));
                text.AppendLine($"- {t.DefinitionName} {t.LocalizedName} | {t.State}{progress}{unmet} | Unlocks {unlocks}");
            }
        }
        if (cities.Count == 0)
        {
            if (separateRailTransit)
                text.AppendLine($"## Rail / Ground Transit\n- Train stations: {Sites(mil.TrainStationTileIndices)}");
            return;
        }

        if (hoistEmpireSites)
            AppendEmpireSpawnSitesSummary(text, spawnIndex, XY);
        if (cityEntries.Count > 0 || spawnIndex.ValidAirportTiles.Count > 0)
            text.AppendLine("- Notes: Aerodrome(Extension_Base_Airfield)/Airport(Extension_Base_Airport)=Air; 'Unlocked facilities — 0 valid placement tiles for new/additional build in this city (checked per city)' = 0 new tiles.");

        HashSet<string>? hoistedAccessDefs = null;
        bool hasCommonAccessLegend = false;
        if (compactMultiCity && cityEntries.Count > 0)
        {
            hoistedAccessDefs = AppendCommonResourceAccessLegend(text, view, cityEntries);
            hasCommonAccessLegend = hoistedAccessDefs.Count > 0;
        }

        text.AppendLine($"### City air production (MoneyStock={OperationNumber(view.Economy.MoneyStock)})");
        int lines = 0;
        var seenSpawnBlockedLists = new Dictionary<string, string>(StringComparer.Ordinal);
        var seenZeroSiteLists = new Dictionary<string, string>(StringComparer.Ordinal);
        var seenUnverifiedNoSites = new Dictionary<string, string>(StringComparer.Ordinal);
        var seenAvailableUnits = new Dictionary<string, string>(StringComparer.Ordinal);
        bool IsOccupiedSilo(int t) => spawnIndex.OwnSquadronsByTile.TryGetValue(t, out var o) && o.Count > 0 &&
            (spawnIndex.ValidSiloTiles.Contains(t) || (spawnIndex.DefinitionNameByTile.TryGetValue(t, out string? dn) &&
             string.Equals(dn, "Extension_Base_MissileSilo", StringComparison.OrdinalIgnoreCase)));
        string ExampleSite(List<DistrictPlacementOptionDto> sites) =>
            sites.FirstOrDefault(p => !IsOccupiedSilo(p.TileIndex)) is { } free ? XY(free.TileIndex) : $"{XY(sites[0].TileIndex)} [occupied silo]";
        foreach (var (city, slots, builds, queued) in cityEntries)
        {
            ++lines;
            string pins = FormatCityAirAndMissileSpawnSummary(city, slots, spawnIndex, XY, worldSize, compactMultiCity);
            text.AppendLine($"- cityId={city.SettlementGuid} {MapIdentity.Name(city.Name)} | {pins}" + (queued.Count > 0 ? " | Queued " + string.Join(", ", queued) : ""));

            var availableFacilities = new List<AvailableConstructionDto>();
            var availableUnits = new List<AvailableConstructionDto>();
            var blockedGroups = new Dictionary<string, List<AvailableConstructionDto>>(StringComparer.Ordinal);
            var blockedOrder = new List<string>();

            foreach (var c in builds)
            {
                bool district = c.IsPositionable ?? AirFacility(c.DefinitionName, nativeFacilities);
                if (!c.IsAvailable)
                {
                    string failure = !string.IsNullOrWhiteSpace(c.FullFailureFlags) && c.FullFailureFlags != "None"
                        ? c.FullFailureFlags
                        : c.FailureFlags ?? string.Empty;
                    string key = string.IsNullOrWhiteSpace(failure) || failure == "None" ? string.Empty : failure.Trim();
                    if (!blockedGroups.TryGetValue(key, out var grp)) { grp = new List<AvailableConstructionDto>(); blockedGroups[key] = grp; blockedOrder.Add(key); }
                    grp.Add(c);
                }
                else if (district) availableFacilities.Add(c);
                else availableUnits.Add(c);
            }

            if (compactMultiCity)
            {
                var withSites = new List<(AvailableConstructionDto C, List<DistrictPlacementOptionDto> Sites, string Total)>();
                var confirmedZeroSites = new List<AvailableConstructionDto>();
                var unverifiedNoSites = new List<AvailableConstructionDto>();
                foreach (var c in availableFacilities)
                {
                    var sites = (c.ValidPlacementTiles ?? new List<DistrictPlacementOptionDto>()).Where(p => p != null && p.TileIndex >= 0 && p.TileIndex < (long)width * view.Meta.WorldHeight &&
                        p.Column == p.TileIndex % width && p.Row == p.TileIndex / width).ToList();
                    if (sites.Count == 0)
                    {
                        if (c.ValidPlacementTilesTotalCount == 0 && c.ValidPlacementTilesTruncated != true) confirmedZeroSites.Add(c);
                        else unverifiedNoSites.Add(c);
                    }
                    else withSites.Add((c, sites, c.ValidPlacementTilesTotalCount >= 0 ? c.ValidPlacementTilesTotalCount.Value.ToString(CultureInfo.InvariantCulture) : "Unknown"));
                }
                if (withSites.Count == 1)
                    text.AppendLine($"  {withSites[0].C.DefinitionName} | BuildableSites={withSites[0].Total} (e.g. {ExampleSite(withSites[0].Sites)}) | {FormatAirBuildCostCompact(view, withSites[0].C, hoistedAccessDefs, hasCommonAccessLegend)}");
                else if (withSites.Count >= 2)
                    text.AppendLine("  Buildable facilities: " + string.Join("; ", withSites.Select(f =>
                        $"{f.C.DefinitionName} (BuildableSites={f.Total}, e.g. {ExampleSite(f.Sites)}; {FormatAirBuildCostCompact(view, f.C, hoistedAccessDefs, hasCommonAccessLegend)})")));
                if (confirmedZeroSites.Count > 0)
                {
                    string zeroList = string.Join("; ", confirmedZeroSites.Select(c =>
                    {
                        var builtCoords = FindBuiltFacilityCoords(city, c.DefinitionName, XY);
                        string ind = ConstructionQueueTiming.CatalogCost(c);
                        return builtCoords.Count > 0
                            ? $"{c.DefinitionName} ({builtCoords.Count} already built @ {string.Join(", ", builtCoords)}, 0 tiles for an additional copy, Ind={ind})"
                            : $"{c.DefinitionName} (Ind={ind})";
                    }));
                    if (seenZeroSiteLists.TryGetValue(zeroList, out string? firstZeroCity))
                        text.AppendLine($"  0 new tiles: same as {firstZeroCity}");
                    else { string p = seenZeroSiteLists.Count == 0 ? "  Unlocked facilities — 0 valid placement tiles for new/additional build in this city: " : "  0 new tiles: "; seenZeroSiteLists[zeroList] = MapIdentity.Name(city.Name); text.AppendLine(p + zeroList); }
                }
                if (unverifiedNoSites.Count > 0)
                {
                    string unvList = string.Join("; ", unverifiedNoSites.Select(c => $"{c.DefinitionName} ({FormatAirBuildCostCompact(view, c, hoistedAccessDefs, hasCommonAccessLegend)})"));
                    if (seenUnverifiedNoSites.TryGetValue(unvList, out string? firstUnvCity)) text.AppendLine($"  No buildable site in snapshot: same as {firstUnvCity}");
                    else { seenUnverifiedNoSites[unvList] = MapIdentity.Name(city.Name); text.AppendLine("  No buildable site in snapshot: " + unvList); }
                }
            }
            else
            {
                foreach (var c in availableFacilities)
                {
                    var sites = (c.ValidPlacementTiles ?? new List<DistrictPlacementOptionDto>()).Where(p => p != null && p.TileIndex >= 0 && p.TileIndex < (long)width * view.Meta.WorldHeight &&
                        p.Column == p.TileIndex % width && p.Row == p.TileIndex / width).ToList();
                    string total = c.ValidPlacementTilesTotalCount >= 0 ? c.ValidPlacementTilesTotalCount.Value.ToString(CultureInfo.InvariantCulture) : "Unknown";
                    string state;
                    if (sites.Count == 0)
                    {
                        if (c.ValidPlacementTilesTotalCount == 0 && c.ValidPlacementTilesTruncated != true)
                        {
                            var builtCoords = FindBuiltFacilityCoords(city, c.DefinitionName, XY);
                            state = builtCoords.Count > 0
                                ? $"Unlocked facility (not tech-locked), {builtCoords.Count} already built @ {string.Join(", ", builtCoords)}, 0 tiles for an additional copy in this city right now"
                                : "Unlocked facility (not tech-locked), no confirmed build site (0 buildable placement tiles in this city right now)";
                        }
                        else
                        {
                            state = "Unlocked facility (not tech-locked), no confirmed build site in snapshot (placement sites unverified/truncated)";
                        }
                    }
                    else
                    {
                        int maxCandidates = policy?.IsHighCapacity == true ? int.MaxValue : LegacyMaxShownPlacementCandidates;
                        var eligibleSites = sites.Where(p => !IsOccupiedSilo(p.TileIndex)).ToList();
                        if (eligibleSites.Count == 0) eligibleSites = sites;
                        var shownSites = eligibleSites.Take(maxCandidates).ToList();
                        string moreSites = eligibleSites.Count > shownSites.Count ? $", +{eligibleSites.Count - shownSites.Count} more" : string.Empty;
                        state = $"Placement candidates={total} including " + string.Join(", ", shownSites.Select(p => IsOccupiedSilo(p.TileIndex) ? $"{XY(p.TileIndex)} [occupied silo]" : XY(p.TileIndex))) + moreSites;
                    }
                    text.AppendLine($"  {c.DefinitionName} | {state} | {FormatAirBuildCostCompact(view, c, hoistedAccessDefs, hasCommonAccessLegend)}");
                }
            }

            if (availableUnits.Count >= 2)
            {
                string unitBuildList = string.Join("; ", availableUnits.Select(c => $"{c.DefinitionName} ({FormatAirBuildCostCompact(view, c, hoistedAccessDefs, hasCommonAccessLegend)})"));
                if (compactMultiCity && seenAvailableUnits.TryGetValue(unitBuildList, out string? firstUnitCity)) text.AppendLine($"  Buildable air units: same {availableUnits.Count} as {firstUnitCity}");
                else { seenAvailableUnits[unitBuildList] = MapIdentity.Name(city.Name); text.AppendLine("  Buildable air units: " + unitBuildList); }
            }
            else foreach (var c in availableUnits)
                text.AppendLine($"  Buildable air unit (ready to queue here): {c.DefinitionName} ({FormatAirBuildCostCompact(view, c, hoistedAccessDefs, hasCommonAccessLegend)})");

            foreach (string key in blockedOrder)
            {
                var grp = blockedGroups[key];
                string baseState = key.Length == 0 ? "Unavailable" : "Blocked " + key;
                string spawnHint = key.Length == 0
                    ? string.Empty
                    : FormatSpawnPointBlockerHint(view, city, key, XY, spawnIndex, hoistEmpireSites,
                        compactAirHint: hoistEmpireSites,
                        compactMissileHint: false,
                        policy: policy);
                bool isZeroSiloHoist = hoistEmpireSites &&
                    ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 17) &&
                    string.Equals(key, "NoMissileSpawnPointAvailable", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(spawnHint, "0 silos in city", StringComparison.Ordinal);
                string stateWithHint = isZeroSiloHoist
                    ? "0 silos in city (NoMissileSpawnPointAvailable)"
                    : (spawnHint.Length > 0 ? $"{baseState} ({spawnHint})" : baseState);
                bool isSpawnBlocked =
                    key.Contains("NoAirSpawnPointAvailable", StringComparison.OrdinalIgnoreCase) ||
                    key.Contains("NoMissileSpawnPointAvailable", StringComparison.OrdinalIgnoreCase) ||
                    key.Contains("SettlementSpawnLocationIsFull", StringComparison.OrdinalIgnoreCase);
                if (grp.Count == 1)
                {
                    var c = grp[0];
                    if (isSpawnBlocked)
                    {
                        bool accessHoisted = hoistedAccessDefs != null && hoistedAccessDefs.Contains(c.DefinitionName?.Trim() ?? string.Empty);
                        string access = accessHoisted ? string.Empty : CatalogQuote.Access(view, c);
                        string reqPart = access.Length > 0
                            ? " | " + (hasCommonAccessLegend && access.StartsWith(ReqAccessPrefix, StringComparison.Ordinal)
                                ? "Req " + access.Substring(ReqAccessPrefix.Length)
                                : access)
                            : string.Empty;
                        text.AppendLine($"  {c.DefinitionName} | {stateWithHint}{reqPart}");
                    }
                    else
                    {
                        text.AppendLine($"  {c.DefinitionName} | {stateWithHint} | {FormatAirBuildCostCompact(view, c, hoistedAccessDefs, hasCommonAccessLegend)}");
                    }
                }
                else if (compactMultiCity && isSpawnBlocked)
                {
                    string unitList = string.Join(", ", grp.Select(c =>
                    {
                        bool accessHoisted = hoistedAccessDefs != null && hoistedAccessDefs.Contains(c.DefinitionName?.Trim() ?? string.Empty);
                        if (accessHoisted) return c.DefinitionName;
                        string access = CatalogQuote.Access(view, c);
                        if (access.Length == 0) return c.DefinitionName;
                        string req = hasCommonAccessLegend && access.StartsWith(ReqAccessPrefix, StringComparison.Ordinal)
                            ? "Req " + access.Substring(ReqAccessPrefix.Length)
                            : access;
                        return $"{c.DefinitionName} ({req})";
                    }));
                    string blockSig = $"{key}\u001F{unitList}";
                    if (seenSpawnBlockedLists.TryGetValue(blockSig, out string? firstCity))
                        text.AppendLine($"  {stateWithHint}: same {grp.Count} as {firstCity}");
                    else
                    {
                        seenSpawnBlockedLists[blockSig] = MapIdentity.Name(city.Name);
                        text.AppendLine($"  {stateWithHint}: {unitList}");
                    }
                }
                else
                {
                    text.AppendLine($"  {stateWithHint}: " + string.Join("; ", grp.Select(c =>
                        $"{c.DefinitionName} ({FormatAirBuildCostCompact(view, c, hoistedAccessDefs, hasCommonAccessLegend)})")));
                }
            }
        }
        if (lines==0) text.AppendLine("No city lists an aircraft, related facility, queued project or active aircraft spawn.");
        else text.AppendLine("Use map_city(cityId, previewItem) for sites.");
        if (separateRailTransit)
            text.AppendLine($"## Rail / Ground Transit\n- Train stations: {Sites(mil.TrainStationTileIndices)}");
    }

    private static bool CityOwnsAnyAirOrMissileSite(SettlementCompleteState city, AirSpawnSiteIndex spawnIndex, long worldSize)
    {
        if (city.SettlementGuid == 0UL) return false;
        bool OwnsAny(List<int> tiles) => tiles.Any(t =>
            t >= 0 && (worldSize == 0L || t < worldSize) &&
            spawnIndex.CityGuidByTile.TryGetValue(t, out ulong owner) && owner == city.SettlementGuid);
        return OwnsAny(spawnIndex.ValidAirportTiles) || OwnsAny(spawnIndex.ValidSiloTiles) ||
               OwnsAny(spawnIndex.ExtraBuiltAerodromeTiles) || OwnsAny(spawnIndex.ExtraBuiltAirportTiles);
    }

    private static string FormatCityAirAndMissileSpawnSummary(
        SettlementCompleteState city,
        List<UnitSpawnSlotDto> slots,
        AirSpawnSiteIndex spawnIndex,
        Func<int, string> xy,
        long worldSize,
        bool compactMultiCity)
    {
        bool IsValidTile(int t) => t >= 0 && (worldSize == 0L || t < worldSize);
        string FormatTileWithStatus(int t, int? activeTile, bool isMissile = false)
        {
            string coord = xy(t);
            var tags = new List<string>(3);
            if (isMissile && spawnIndex.OwnSquadronsByTile.TryGetValue(t, out var occ) && occ.Count > 0)
                tags.Add("occupied");
            if (activeTile.HasValue)
                tags.Add(t == activeTile.Value ? "active" : "inactive");
            if (spawnIndex.DistrictStatusByTile.TryGetValue(t, out string? status) &&
                !string.Equals(status, "Normal", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(status, "None", StringComparison.OrdinalIgnoreCase))
            {
                tags.Add($"status={status}");
            }
            return tags.Count > 0 ? $"{coord} [{string.Join("; ", tags)}]" : coord;
        }

        List<int> CollectSites(string spawnType, List<int> empireNativeTiles, out int? activeSlotTile)
        {
            activeSlotTile = null;
            var ordered = new List<int>();
            var seen = new HashSet<int>();
            foreach (var s in slots)
            {
                if (!string.Equals(s.UnitSpawnType, spawnType, StringComparison.OrdinalIgnoreCase) || !IsValidTile(s.TileIndex))
                    continue;
                if (!activeSlotTile.HasValue) activeSlotTile = s.TileIndex;
                if (seen.Add(s.TileIndex)) ordered.Add(s.TileIndex);
            }
            if (city.SettlementGuid != 0UL)
            {
                foreach (int t in empireNativeTiles)
                {
                    if (IsValidTile(t) &&
                        spawnIndex.CityGuidByTile.TryGetValue(t, out ulong owner) &&
                        owner == city.SettlementGuid && seen.Add(t))
                    {
                        ordered.Add(t);
                    }
                }
            }
            return ordered;
        }

        List<int> CollectExtras(List<int> extraTiles, HashSet<int> alreadyListed)
        {
            var result = new List<int>();
            if (city.SettlementGuid == 0UL) return result;
            foreach (int t in extraTiles)
            {
                if (IsValidTile(t) && !alreadyListed.Contains(t) &&
                    spawnIndex.CityGuidByTile.TryGetValue(t, out ulong owner) &&
                    owner == city.SettlementGuid && alreadyListed.Add(t))
                {
                    result.Add(t);
                }
            }
            return result;
        }

        var airTiles = CollectSites("Air", spawnIndex.ValidAirportTiles, out int? activeAirTile);
        var missileTiles = CollectSites("Missile", spawnIndex.ValidSiloTiles, out int? activeMissileTile);
        var listedAir = new HashSet<int>(airTiles);
        var extraAeroTiles = CollectExtras(spawnIndex.ExtraBuiltAerodromeTiles, listedAir);
        var extraAirportTiles = CollectExtras(spawnIndex.ExtraBuiltAirportTiles, listedAir);

        var parts = new List<string>(4);
        if (airTiles.Count > 0)
            parts.Add("Air " + string.Join(", ", airTiles.Select(t => FormatTileWithStatus(t, airTiles.Count > 1 ? activeAirTile : null))));
        if (missileTiles.Count > 0)
            parts.Add("Missile " + string.Join(", ", missileTiles.Select(t => FormatTileWithStatus(t, missileTiles.Count > 1 ? activeMissileTile : null, isMissile: true))));
        if (extraAeroTiles.Count > 0)
            parts.Add("ExtraAerodrome " + string.Join(", ", extraAeroTiles.Select(t => FormatTileWithStatus(t, null))));
        if (extraAirportTiles.Count > 0)
            parts.Add("ExtraAirport " + string.Join(", ", extraAirportTiles.Select(t => FormatTileWithStatus(t, null))));

        return parts.Count == 0
            ? (compactMultiCity ? "No built air/missile spawn" : "No confirmed air or missile spawn")
            : string.Join(", ", parts);
    }

    private static List<string> FindBuiltFacilityCoords(SettlementCompleteState city, string? defName, Func<int, string> xy)
    {
        var coords = new List<string>();
        if (string.IsNullOrWhiteSpace(defName) || city?.Districts is not { Count: > 0 })
            return coords;
        string needle = defName.Trim();
        foreach (var d in city.Districts)
        {
            if (d == null || string.IsNullOrWhiteSpace(d.DefinitionName)) continue;
            if (!string.Equals(d.DefinitionName.Trim(), needle, StringComparison.OrdinalIgnoreCase)) continue;
            if (string.Equals(d.Status?.Trim(), "Ruined", StringComparison.OrdinalIgnoreCase)) continue;
            string pos = d.TileIndex > 0
                ? xy(d.TileIndex)
                : (d.Column >= 0 && d.Row >= 0 && (d.Column > 0 || d.Row > 0)
                    ? $"({d.Column},{d.Row})"
                    : (d.TileIndex == 0 ? xy(0) : "Unknown"));
            coords.Add(pos);
        }
        return coords;
    }
}
