using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

internal static partial class DynamicActionSchemaPersonalizer
{
    private static readonly (string Key, string Label)[] CanonicalWorkerLabels =
    {
        ("food", "Food"),
        ("industry", "Industry"),
        ("money", "Money"),
        ("science", "Science")
    };

    private static void EnrichChangeUnitSpawnPosition(JsonObject props, EmpireCompleteHumanView view)
    {
        var cities = view.Settlements?
            .Where(s => s != null && string.Equals(s.Status, "City", StringComparison.OrdinalIgnoreCase))
            .OrderBy(s => s.SettlementGuid)
            .ToList();
        if (cities == null || cities.Count == 0)
            return;

        var readyTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var perCity = new List<string>();
        var perCityExec = new List<string>();
        bool allCitiesKnown = true;

        foreach (var city in cities)
        {
            if (city.UnitSpawnSlots == null || city.AvailableSpawns == null)
            {
                allCitiesKnown = false;
                perCityExec.Add($"[{city.SettlementGuid.ToString(CultureInfo.InvariantCulture)}: unknown]");
                continue;
            }

            var slotReady = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var slot in city.UnitSpawnSlots)
            {
                if (slot == null || !slot.CanSelectNow)
                    continue;
                if (!UnitSpawnTypeNames.IsValid(slot.UnitSpawnType))
                {
                    allCitiesKnown = false;
                    slotReady.Clear();
                    break;
                }
                slotReady.Add(slot.UnitSpawnType.Trim());
            }

            var altReady = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var altCoords = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var sp in city.AvailableSpawns)
            {
                if (sp == null || !sp.CanSelectNow || sp.IsSelected)
                    continue;
                if (!UnitSpawnTypeNames.IsValid(sp.UnitSpawnType))
                {
                    allCitiesKnown = false;
                    altReady.Clear();
                    break;
                }
                string spType = sp.UnitSpawnType.Trim();
                altReady.Add(spType);
                if (sp.Column >= 0 && sp.Row >= 0)
                {
                    if (!altCoords.TryGetValue(spType, out var coords))
                    {
                        coords = new List<string>();
                        altCoords[spType] = coords;
                    }
                    coords.Add($"({sp.Column.ToString(CultureInfo.InvariantCulture)},{sp.Row.ToString(CultureInfo.InvariantCulture)})");
                }
            }

            slotReady.IntersectWith(altReady);
            if (slotReady.Count > 0)
            {
                string[] cityOrdered = UnitSpawnTypeNames.All.Where(t => slotReady.Contains(t)).ToArray();
                foreach (string t in cityOrdered)
                    readyTypes.Add(t);
                perCity.Add($"[{city.SettlementGuid.ToString(CultureInfo.InvariantCulture)}: {string.Join(", ", cityOrdered)}]");
                var combos = cityOrdered.Select(t =>
                    altCoords.TryGetValue(t, out var cs) && cs.Count > 0
                        ? $"{t}@{string.Join("/", cs)}"
                        : t);
                perCityExec.Add($"[{city.SettlementGuid.ToString(CultureInfo.InvariantCulture)}: {string.Join("; ", combos)}]");
            }
            else
            {
                perCityExec.Add($"[{city.SettlementGuid.ToString(CultureInfo.InvariantCulture)}: none]");
            }
        }

        string[] orderedTypes = UnitSpawnTypeNames.All
            .Where(t => readyTypes.Contains(t))
            .ToArray();
        if (!allCitiesKnown || orderedTypes.Length == 0)
            return;

        string perCityText = string.Join("; ", perCity);
        string execText = string.Join("; ", perCityExec);
        if (props["spawnType"] is JsonObject spawnProp)
        {
            spawnProp["enum"] = JsonSerializer.SerializeToNode(orderedTypes);
            string baseDesc = StripLiveNote(spawnProp["description"]?.GetValue<string>() ?? string.Empty);
            spawnProp["description"] = $"{baseDesc}{BattlePreviewLiveNoteMarker} Global enum describes parameter type across cities only. Ready spawn types with unselected alternatives: {string.Join(", ", orderedTypes)}. Per-city: {perCityText}. Executable (cityId, spawnType@x,y): {execText}.";
        }

        if (props["cityId"] is JsonObject cityProp)
        {
            string baseDesc = StripLiveNote(cityProp["description"]?.GetValue<string>() ?? string.Empty);
            cityProp["description"] = $"{baseDesc}{BattlePreviewLiveNoteMarker} Cities with ready alternative spawn pins: {perCityText}. Executable (cityId, spawnType@x,y): {execText}.";
        }
    }

    private static bool IsCapturedCityFlags(string? cityFlags) =>
        !string.IsNullOrWhiteSpace(cityFlags) &&
        (int.TryParse(cityFlags.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int raw)
            ? raw >= 0 && (raw & 2) != 0
            : cityFlags.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Contains("Captured", StringComparer.OrdinalIgnoreCase));

    private static void EnrichCityWorkers(JsonObject props, EmpireCompleteHumanView view)
    {
        var cities = view.Settlements?
            .Where(s => s != null && string.Equals(s.Status, "City", StringComparison.OrdinalIgnoreCase))
            .OrderBy(s => s.SettlementGuid)
            .ToList();
        if (cities == null || cities.Count == 0)
            return;

        bool allSourcesKnown = true;
        bool allTargetsKnown = true;
        var rawSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pairSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pairDests = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var perCityNotes = new List<string>(cities.Count);
        var perCityCounts = new List<string>(cities.Count);

        foreach (var city in cities)
        {
            if (city.Workplaces == null || city.Workplaces.Count != CanonicalWorkerJobs.Length)
            {
                allSourcesKnown = false;
                allTargetsKnown = false;
                perCityNotes.Add($"{city.SettlementGuid.ToString(CultureInfo.InvariantCulture)}(incomplete: unknown)");
                perCityCounts.Add($"{city.SettlementGuid.ToString(CultureInfo.InvariantCulture)}(occ=?, vac=?, maxMov=?)");
                continue;
            }

            var byJob = new Dictionary<string, WorkplaceSlotDto>(StringComparer.Ordinal);
            bool cityValid = true;
            foreach (var wp in city.Workplaces)
            {
                if (wp == null || string.IsNullOrWhiteSpace(wp.WorkplaceType))
                {
                    cityValid = false;
                    break;
                }
                string key = wp.WorkplaceType.Trim().ToLowerInvariant();
                if (!CanonicalWorkerJobs.Contains(key, StringComparer.Ordinal) || !byJob.TryAdd(key, wp))
                {
                    cityValid = false;
                    break;
                }
            }
            if (!cityValid)
            {
                allSourcesKnown = false;
                allTargetsKnown = false;
                perCityNotes.Add($"{city.SettlementGuid.ToString(CultureInfo.InvariantCulture)}(invalid_slots: unknown)");
                perCityCounts.Add($"{city.SettlementGuid.ToString(CultureInfo.InvariantCulture)}(occ=?, vac=?, maxMov=?)");
                continue;
            }

            bool isCaptured = IsCapturedCityFlags(city.CityFlags);
            bool citySourcesKnown = true;
            bool cityTargetsKnown = true;
            float occTotal = 0f;
            float capTotal = 0f;
            float vacTotal = 0f;
            var citySrcs = new List<string>(CanonicalWorkerJobs.Length);
            var cityDsts = new List<string>(CanonicalWorkerJobs.Length);
            var assignedByJob = new Dictionary<string, float>(StringComparer.Ordinal);
            var vacantByJob = new Dictionary<string, float>(StringComparer.Ordinal);
            var slotParts = new List<string>(CanonicalWorkerJobs.Length);

            foreach (var (key, label) in CanonicalWorkerLabels)
            {
                var wp = byJob[key];
                bool assignedKnown = IsKnownNonNegativeFloat(wp.AssignedPopulation);
                bool maxKnown = IsKnownNonNegativeFloat(wp.MaxSlots);
                string aText = assignedKnown ? wp.AssignedPopulation!.Value.ToString("0.##", CultureInfo.InvariantCulture) : "?";
                string mText = maxKnown ? wp.MaxSlots!.Value.ToString("0.##", CultureInfo.InvariantCulture) : "?";
                slotParts.Add($"{label} {aText}/{mText}");

                if (!assignedKnown)
                {
                    citySourcesKnown = false;
                    cityTargetsKnown = false;
                    allSourcesKnown = false;
                    allTargetsKnown = false;
                    continue;
                }

                if (wp.AssignedPopulation!.Value >= 1f)
                {
                    rawSources.Add(key);
                    citySrcs.Add(key);
                }
                occTotal += wp.AssignedPopulation.Value;
                assignedByJob[key] = wp.AssignedPopulation.Value;

                if (!maxKnown)
                {
                    cityTargetsKnown = false;
                    allTargetsKnown = false;
                }
                else
                {
                    capTotal += wp.MaxSlots!.Value;
                    float open = Math.Max(0f, wp.MaxSlots.Value - wp.AssignedPopulation.Value);
                    vacTotal += open;
                    vacantByJob[key] = open;
                    bool capturedBlockedDest = isCaptured && (key == "industry" || key == "science");
                    if (!capturedBlockedDest && wp.MaxSlots.Value > 0f && open >= 1f)
                        cityDsts.Add(key);
                }
            }

            string moveSummary;
            string countSummary;
            if (!citySourcesKnown || !cityTargetsKnown)
            {
                moveSummary = "unknown";
                countSummary = $"{city.SettlementGuid.ToString(CultureInfo.InvariantCulture)}(occ=?, vac=?, maxMov=?)";
            }
            else
            {
                var moves = new List<string>(citySrcs.Count);
                var moveCaps = new List<string>(citySrcs.Count);
                float maxSingleMove = 0f;
                foreach (string src in citySrcs)
                {
                    string[] validDsts = cityDsts.Where(dst => !string.Equals(dst, src, StringComparison.Ordinal)).ToArray();
                    if (validDsts.Length == 0)
                        continue;
                    pairSources.Add(src);
                    foreach (string dst in validDsts)
                    {
                        pairDests.Add(dst);
                        float movable = MathF.Floor(MathF.Min(assignedByJob[src], vacantByJob[dst]));
                        if (movable > maxSingleMove) maxSingleMove = movable;
                        moveCaps.Add($"{src}>{dst}<={movable.ToString("0", CultureInfo.InvariantCulture)}");
                    }
                    moves.Add($"{src}>{string.Join("/", validDsts)}");
                }
                moveSummary = moves.Count > 0 ? string.Join("; ", moves) : "none";
                string capTag = isCaptured ? ", captured:toJob=food|money_only" : string.Empty;
                string capMoves = moveCaps.Count > 0 ? $", {string.Join("; ", moveCaps)}" : string.Empty;
                countSummary = $"{city.SettlementGuid.ToString(CultureInfo.InvariantCulture)}(occ={occTotal.ToString("0.##", CultureInfo.InvariantCulture)}/{capTotal.ToString("0.##", CultureInfo.InvariantCulture)}, vac={vacTotal.ToString("0.##", CultureInfo.InvariantCulture)}, maxMov={maxSingleMove.ToString("0", CultureInfo.InvariantCulture)}{capTag}{capMoves})";
            }

            perCityNotes.Add($"{city.SettlementGuid.ToString(CultureInfo.InvariantCulture)}({string.Join(", ", slotParts)}: {moveSummary})");
            perCityCounts.Add(countSummary);
        }

        string cityBreakdown = string.Join("; ", perCityNotes);
        string countsBreakdown = string.Join("; ", perCityCounts);
        bool bothKnown = allSourcesKnown && allTargetsKnown;
        if (bothKnown && pairSources.Count > 0 && pairDests.Count > 0)
        {
            string[] orderedSrc = CanonicalWorkerJobs.Where(j => pairSources.Contains(j)).ToArray();
            string[] orderedDst = CanonicalWorkerJobs.Where(j => pairDests.Contains(j)).ToArray();
            if (props["job"] is JsonObject jobProp)
            {
                jobProp["enum"] = JsonSerializer.SerializeToNode(orderedSrc);
                string baseDesc = StripLiveNote(jobProp["description"]?.GetValue<string>() ?? string.Empty);
                jobProp["description"] = $"{baseDesc}{BattlePreviewLiveNoteMarker} Global enum describes parameter type across cities; per-city valid moves: {cityBreakdown}. Per-city occupied/vacant/movable: {countsBreakdown}.";
            }
            if (props["toJob"] is JsonObject toJobProp)
            {
                toJobProp["enum"] = JsonSerializer.SerializeToNode(orderedDst);
                string baseDesc = StripLiveNote(toJobProp["description"]?.GetValue<string>() ?? string.Empty);
                toJobProp["description"] = $"{baseDesc}{BattlePreviewLiveNoteMarker} Global enum describes parameter type across cities; per-city valid moves: {cityBreakdown}. Per-city occupied/vacant/movable: {countsBreakdown}.";
            }
            return;
        }

        if (allSourcesKnown && !allTargetsKnown && rawSources.Count > 0 && props["job"] is JsonObject partialJobProp)
        {
            string[] orderedSrc = CanonicalWorkerJobs.Where(j => rawSources.Contains(j)).ToArray();
            partialJobProp["enum"] = JsonSerializer.SerializeToNode(orderedSrc);
            string baseDesc = StripLiveNote(partialJobProp["description"]?.GetValue<string>() ?? string.Empty);
            partialJobProp["description"] = $"{baseDesc}{BattlePreviewLiveNoteMarker} Global enum describes parameter type across cities (capacity unknown for one or more cities); per-city status: {cityBreakdown}. Per-city occupied/vacant/movable: {countsBreakdown}.";
            return;
        }

        if (bothKnown && pairSources.Count == 0)
        {
            string note = $"{BattlePreviewLiveNoteMarker} Global enum describes parameter type across cities; 0 valid same-city transfer pairs across listed cities: {cityBreakdown}. Per-city occupied/vacant/movable: {countsBreakdown}.";
            if (props["job"] is JsonObject emptyJobProp)
                emptyJobProp["description"] = StripLiveNote(emptyJobProp["description"]?.GetValue<string>() ?? string.Empty) + note;
            if (props["toJob"] is JsonObject emptyToJobProp)
                emptyToJobProp["description"] = StripLiveNote(emptyToJobProp["description"]?.GetValue<string>() ?? string.Empty) + note;
            return;
        }

        if (perCityCounts.Count > 0)
        {
            string note = $"{BattlePreviewLiveNoteMarker} Global enum describes parameter type across cities (incomplete workplace data for one or more cities); per-city status: {cityBreakdown}. Per-city occupied/vacant/movable: {countsBreakdown}.";
            if (props["job"] is JsonObject partialDescJob)
                partialDescJob["description"] = StripLiveNote(partialDescJob["description"]?.GetValue<string>() ?? string.Empty) + note;
            if (props["toJob"] is JsonObject partialDescToJob)
                partialDescToJob["description"] = StripLiveNote(partialDescToJob["description"]?.GetValue<string>() ?? string.Empty) + note;
        }
    }
}
