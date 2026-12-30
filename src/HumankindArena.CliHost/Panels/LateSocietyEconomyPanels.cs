using System.Globalization;
using System.Text;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.CliHost;

public static partial class LateSocietyEconomyPanels
{
    private static string Num(decimal? value) =>
        value.HasValue ? value.Value.ToString("0.######", CultureInfo.InvariantCulture) : "unknown";

    private static string Signed(decimal? value) =>
        value.HasValue ? value.Value.ToString("+0.######;-0.######;0", CultureInfo.InvariantCulture) : "unknown";

    private static string IntVal(int? value) =>
        value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : "unknown";

    private static string BoolVal(bool? value) =>
        value.HasValue ? (value.Value ? "true" : "false") : "unknown";

    private static string UlongVal(ulong? value) =>
        value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : "unknown";

    private static string CleanInline(string raw) =>
        raw.Replace("\r\n", " ", StringComparison.Ordinal)
           .Replace('\r', ' ')
           .Replace('\n', ' ')
           .Trim();

    private static string TextVal(string? raw) =>
        string.IsNullOrWhiteSpace(raw) ? "unknown" : CleanInline(raw);

    private static string EmpireTag(EmpireCompleteHumanView? view, int? empireIndex)
    {
        if (!empireIndex.HasValue) return "unknown";
        int idx = empireIndex.Value;
        return view?.Meta != null && idx == view.Meta.EmpireIndex
            ? $"E{idx.ToString(CultureInfo.InvariantCulture)} (YOU)"
            : $"E{idx.ToString(CultureInfo.InvariantCulture)}";
    }

    private static Dictionary<ulong, string> BuildCityNameMap(EmpireCompleteHumanView? view)
    {
        var map = new Dictionary<ulong, string>();
        if (view?.Settlements == null) return map;
        foreach (var s in view.Settlements)
            if (s != null && s.SettlementGuid > 0UL && !string.IsNullOrWhiteSpace(s.Name))
                map[s.SettlementGuid] = MapIdentity.Name(s.Name, $"Settlement_{s.SettlementGuid}");
        return map;
    }

    private static Dictionary<int, string> BuildTerritoryNameMap(EmpireCompleteHumanView? view)
    {
        var map = new Dictionary<int, string>();
        if (view?.Map?.ExploredTerritories == null) return map;
        foreach (var t in view.Map.ExploredTerritories)
            if (t != null && t.TerritoryIndex >= 0 && !string.IsNullOrWhiteSpace(t.Name))
                map[t.TerritoryIndex] = MapIdentity.Name(t.Name, $"Terr#{t.TerritoryIndex}");
        return map;
    }

    private static string CityLabel(EmpireCompleteHumanView? view, ulong? settlementGuid, Dictionary<ulong, string>? cache = null)
    {
        if (!settlementGuid.HasValue) return "unknown";
        ulong id = settlementGuid.Value;
        if (cache != null)
            return cache.TryGetValue(id, out string? name) ? $"{name} (`cityId={id}`)" : $"`cityId={id}`";
        var city = view?.Settlements?.FirstOrDefault(s => s != null && s.SettlementGuid == id);
        if (city != null && !string.IsNullOrWhiteSpace(city.Name))
            return $"{MapIdentity.Name(city.Name, $"Settlement_{id}")} (`cityId={id}`)";
        return $"`cityId={id}`";
    }

    private static string TerritoryLabel(Dictionary<int, string> names, int? territoryIndex)
    {
        if (!territoryIndex.HasValue) return "unknown";
        int idx = territoryIndex.Value;
        return names.TryGetValue(idx, out string? name) ? $"{name} (`territory={idx}`)" : $"`territory={idx}`";
    }

    private static string TerritoryShortLabel(Dictionary<int, string> names, int? territoryIndex)
    {
        if (!territoryIndex.HasValue) return "unknown";
        int idx = territoryIndex.Value;
        return names.TryGetValue(idx, out string? name) ? $"{name} (Terr#{idx})" : $"Terr#{idx}";
    }

    private static string TurnLabel(EmpireCompleteHumanView? view, int? overrideTurn = null)
    {
        int? t = overrideTurn ?? view?.Meta?.Turn;
        return t.HasValue ? t.Value.ToString(CultureInfo.InvariantCulture) : "unknown";
    }

    private static string FrameLabel(int? frame) =>
        frame.HasValue ? frame.Value.ToString(CultureInfo.InvariantCulture) : "unknown";

    private static void AppendLines(StringBuilder sb, string heading, List<string>? lines)
    {
        int count = lines != null ? lines.Count : 0;
        sb.AppendLine($"- **{heading} ({count})**:");
        if (lines == null || lines.Count == 0)
        {
            sb.AppendLine("  - None");
            return;
        }
        foreach (string line in lines)
        {
            string cleaned = LateTelemetryInlineSummaries.CleanNativeMarkup(line);
            sb.AppendLine($"  - {TextVal(cleaned)}");
        }
    }

    public static string FormatInternationalCongressPanel(EmpireCompleteHumanView? view)
    {
        string turn = TurnLabel(view);
        string seat = view?.Meta != null ? $"E{view.Meta.EmpireIndex.ToString(CultureInfo.InvariantCulture)}" : "Eunknown";
        string header = $"## International Congress | T{turn} | {seat}";
        bool? expActive = view?.Diplomacy?.ExpansionActive;
        string inactiveLine = expActive == false
            ? "- Congress of Humankind is **permanently disabled** in this match (*Together We Rule* Diplomacy expansion is not active)."
            : expActive == true
                ? "- Congress of Humankind is not yet unlocked/formed in this match (Diplomacy expansion is active; unlocks once all major empires are met / Congress conditions are satisfied)."
                : "- Congress of Humankind is not active in this match (expansion status unobserved or Congress not yet unlocked).";

        if (view?.Meta == null || view.Diplomacy == null || expActive == false)
            return $"{header}\n{inactiveLine}";

        var ic = view.Diplomacy.InternationalCongress;
        if (ic == null || !ic.SnapshotKnown)
            return $"{header}\n{inactiveLine}";

        var body = new StringBuilder(512);
        CongressPanel.Append(body, view, brief: false);
        string rendered = body.ToString().Trim();
        if (rendered.Length == 0)
            return $"{header}\n{inactiveLine}";

        return V065RenderFacts.SanitizeWithWarning($"{header}\n{rendered}");
    }

    public static string FormatLateTelemetry(
        EmpireCompleteHumanView? view, LateSocietyEconomyTelemetryDto? telemetry) =>
        FormatLateTelemetry(view, telemetry, highCapacity: false);

    public static string FormatLateTelemetry(
        EmpireCompleteHumanView? view, LateSocietyEconomyTelemetryDto? telemetry, bool highCapacity)
    {
        if (telemetry == null)
            return "Late-game society/economy telemetry unavailable.";

        var sb = new StringBuilder(2048);
        sb.AppendLine(
            $"## Late-Game Society & Economy Telemetry: {EmpireTag(view, telemetry.ViewerEmpireIndex)} " +
            $"(Turn {TurnLabel(view, telemetry.Turn)}, Frame {FrameLabel(telemetry.SandboxFrame)})");

        sb.AppendLine(FormatClimateAndTimeline(view, telemetry.ClimateAndTimeline));
        sb.AppendLine(FormatCulturalProximityAndOsmosis(
            view,
            telemetry.CulturalProximity,
            telemetry.OwnSettlementCultureAndTrade,
            telemetry.OsmosisCooldowns,
            telemetry.RevolutionDetails));
        sb.AppendLine(FormatReligionBarriersAndTerritories(view, telemetry.ReligionBarriersAndTerritories, compactBaseline: !highCapacity));
        sb.AppendLine(FormatNationalProjectBonuses(view, telemetry.NationalProjectLiveBonuses));
        sb.AppendLine(highCapacity ? FormatTransitNetwork(view, telemetry.ExploredTransitLinks, kindFilter: null, territoryFilter: null, highCapacity: true) : FormatTransitSummaryForLateSociety(view, telemetry.ExploredTransitLinks));

        return V065RenderFacts.SanitizeWithWarning(sb.ToString().TrimEnd());
    }

    public static string FormatClimateAndTimeline(
        EmpireCompleteHumanView? view, ClimateAndTimelineDto? climate)
    {
        var sb = new StringBuilder(512);
        sb.AppendLine("### Climate & Timeline");
        if (climate == null)
        {
            sb.AppendLine("- Unavailable");
            return V065RenderFacts.SanitizeWithWarning(sb.ToString().TrimEnd());
        }

        sb.AppendLine(
            $"- **Timeline**: Definition=`{TextVal(climate.TimelineDefinitionName)}` | " +
            $"Eras=`{IntVal(climate.StartingEraIndex)}..{IntVal(climate.EndingEraIndex)}` | " +
            $"GlobalEra=`{IntVal(climate.GlobalEraIndex)}`");
        sb.AppendLine(
            $"- **Atmosphere Pollution**: Disabled=`{BoolVal(climate.IsPollutionDisabled)}`, " +
            $"Started=`{BoolVal(climate.HasWorldPollutionStarted)}`, " +
            $"Level=`{FormatPollutionLevel(climate.AtmospherePollutionLevel, climate.AtmospherePollutionLevelName)}`{FormatAtmosphereLevelStatusSuffix(climate)}, " +
            $"HighestApplied=`{FormatPollutionLevel(climate.HighestAtmospherePollutionLevelApplied)}`, " +
            $"StatusCategory=`{TextVal(climate.AtmosphericPollutionStatusCategoryName)}`");
        sb.AppendLine(
            $"- **World Atmosphere Totals**: Stock=`{Num(climate.WorldAtmospherePollutionStockExact)}`, " +
            $"Net=`{Signed(climate.WorldAtmospherePollutionNetExact)}`, " +
            $"WorldSizeFactor=`{Num(climate.AtmosphereWorldSizeFactorExact)}`, " +
            $"EndGameThreshold=`{Num(climate.EndGamePollutionThresholdExact)}`{FormatAtmosphereNextAndEtaSuffix(climate)}{FormatClimateDisabledTotalsNote(climate)}");
        AppendAtmospherePollutionLadder(sb, climate);

        var readings = climate.MetEmpirePonctualPollutions?.FindAll(ev => view?.Meta != null &&
            ev != null && ev.EmpireIndex == view.Meta.EmpireIndex && ev.Turn == view.Meta.Turn &&
            ev.PollutionAmountExact.HasValue && !string.IsNullOrWhiteSpace(ev.SourceName));
        sb.AppendLine("- **Your current pollution by one-off source** (counters, including measured zeroes)");
        if (readings == null || readings.Count == 0)
        {
            sb.AppendLine("  - No current reading");
        }
        else
        {
            foreach (var ev in readings)
            {
                sb.AppendLine(
                    $"  - {EmpireTag(view, ev.EmpireIndex)} (Turn `{IntVal(ev.Turn)}`): " +
                    $"Amount=`{Signed(ev.PollutionAmountExact)}`, Source=`{TextVal(ev.SourceName)}`");
            }
        }
        return V065RenderFacts.SanitizeWithWarning(sb.ToString().TrimEnd());
    }

    public static string FormatCulturalProximityAndOsmosis(
        EmpireCompleteHumanView? view,
        List<CulturalProximityDto>? proximities,
        List<SettlementCultureTradeDto>? settlements,
        OsmosisCooldownsDto? cooldowns,
        EmpireRevolutionDetailDto? revolution)
    {
        var sb = new StringBuilder(1024);
        sb.AppendLine("### Culture Proximity, Osmosis, Trade & Revolution");

        var proxList = proximities ?? new List<CulturalProximityDto>();
        sb.AppendLine($"- **Cultural Proximity ({proxList.Count})**:");
        if (proxList.Count == 0)
        {
            sb.AppendLine("  - None");
        }
        else
        {
            foreach (var p in proxList)
            {
                if (p == null) continue;
                sb.AppendLine(
                    $"  - {EmpireTag(view, p.OtherEmpireIndex)}: " +
                    $"Definition={OfficialEnglishLocalization.FormatCulturalProximityLabel(p.ProximityDefinitionName)}, Value=`{Num(p.ProximityValueExact)}`");
            }
        }

        var settList = settlements ?? new List<SettlementCultureTradeDto>();
        sb.AppendLine($"- **Own Settlement Culture, Trade & Forest Pollution ({settList.Count})** (Note: Land/Naval road counts use non-exclusive engine tags; mixed land+sea routes count in both):");
        if (settList.Count == 0)
        {
            sb.AppendLine("  - None");
        }
        else
        {
            var cityNames = BuildCityNameMap(view);
            foreach (var s in settList)
            {
                if (s == null) continue;
                sb.AppendLine(
                    $"  - {CityLabel(view, s.SettlementGuid, cityNames)}: " +
                    $"OsmosisScore=`{Num(s.CulturalOsmosisScoreExact)}` (Mult=`{Num(s.OsmosisPerTurnMultiplierExact)}`), " +
                    $"OwnCultRatio=`{Num(s.OwnerCulturalInfluenceRatioExact)}`, ForeignCultRatio=`{Num(s.ForeignCulturalInfluenceRatioExact)}`, " +
                    $"CultConvMod=`{Signed(s.CultureConversionModifierExact)}`, RelConvMod=`{Signed(s.ReligionConversionModifierExact)}`, " +
                    $"MoneyPerTradeRoad=`{Num(s.MoneyGainPerTradeRoadExact)}`, " +
                    $"TradeRoads(Land=`{IntVal(s.LandTradeRoadsCount)}`[{Num(s.LandTradeRoadsCountExact)}], " +
                    $"Naval=`{IntVal(s.NavalTradeRoadsCount)}`[{Num(s.NavalTradeRoadsCountExact)}]), " +
                    $"ForestCutPollution=`{Num(s.PollutionFromForestCutExact)}` (PerCut=`{Num(s.PollutionPerForestCutExact)}`), " +
                    $"EmpireWideProdBoost=`{Signed(s.EmpireWideConstructionProductionBoostExact)}`");
            }
        }

        sb.AppendLine("- **Osmosis Cooldowns**:");
        if (cooldowns == null)
        {
            sb.AppendLine("  - Unavailable");
        }
        else
        {
            var techCds = cooldowns.TechnologyCooldowns ?? new List<OsmosisCooldownEntryDto>();
            var civicCds = cooldowns.CivicCooldowns ?? new List<OsmosisCooldownEntryDto>();
            sb.AppendLine(techCds.Count == 0
                ? "  - Technology: None"
                : "  - Technology: " + string.Join(", ", techCds.Where(x => x != null)
                    .Select(x => $"`{TextVal(x.ItemName)}`={IntVal(x.RemainingTurns)}t")));
            sb.AppendLine(civicCds.Count == 0
                ? "  - Civic: None"
                : "  - Civic: " + string.Join(", ", civicCds.Where(x => x != null)
                    .Select(x => $"`{TextVal(x.ItemName)}`={IntVal(x.RemainingTurns)}t")));
        }

        sb.AppendLine("- **Revolution & Reformation**:");
        if (revolution == null)
        {
            sb.AppendLine("  - Unavailable");
        }
        else
        {
            sb.AppendLine(
                $"  - Definition=`{TextVal(revolution.EmpireRevolutionDefinitionName)}`, " +
                $"InRevolution=`{BoolVal(revolution.IsInRevolution)}`, " +
                $"Points=`{Num(revolution.RevolutionPointStockExact)}` (Net=`{Signed(revolution.RevolutionPointNetExact)}`), " +
                $"Timer=`{Num(revolution.RevolutionTimer)}`, " +
                $"ReformationRemainingTurns=`{IntVal(revolution.ReformationRemainingTurns)}`, " +
                $"ReformationFollowerPercent=`{Num(revolution.ReformationFollowerPercentExact)}`");
        }

        return V065RenderFacts.SanitizeWithWarning(sb.ToString().TrimEnd());
    }

    private static bool IsBaselineTerritoryFaith(TerritoryFaithDetailDto t) =>
        t.FaithDefenceExact == 0m &&
        t.LastPollutionLevelApplied == -1 &&
        t.CultureConversionExtraTurns is null or 0 &&
        t.CultureConversionExtraTurnsExact is null or 0m &&
        t.ReligionConversionExtraTurns is null or 0 &&
        t.ReligionConversionExtraTurnsExact is null or 0m &&
        t.CultureProducedByPollutionExact is null or 0m &&
        t.FaithProducedByPollutionExact is null or 0m &&
        t.LivePollutionNetExact is null or 0m &&
        t.LivePollutionLevel is null or -1 &&
        string.IsNullOrWhiteSpace(t.LivePollutionStatus);

    public static string FormatReligionBarriersAndTerritories(
        EmpireCompleteHumanView? view, ReligionBarriersAndTerritoriesDto? religion) =>
        FormatReligionBarriersAndTerritories(view, religion, compactBaseline: false);

    public static string FormatReligionBarriersAndTerritories(
        EmpireCompleteHumanView? view, ReligionBarriersAndTerritoriesDto? religion, bool compactBaseline)
    {
        var sb = new StringBuilder(512);
        sb.AppendLine("### Religion Barriers & Territory Faith Details");
        if (religion == null)
        {
            sb.AppendLine("- Unavailable");
            return V065RenderFacts.SanitizeWithWarning(sb.ToString().TrimEnd());
        }

        var blockers = religion.KnownBlockingEmpireIndices ?? new List<int>();
        sb.AppendLine(blockers.Count == 0
            ? "- **Known Empires Blocking Beliefs Propagation**: None"
            : "- **Known Empires Blocking Beliefs Propagation**: " +
              string.Join(", ", blockers.Select(e => EmpireTag(view, e))));

        var terrs = religion.TerritoryFaithDetails ?? new List<TerritoryFaithDetailDto>();
        sb.AppendLine($"- **Observed Territory Faith & Pollution Details ({terrs.Count})**:");
        if (terrs.Count == 0)
        {
            sb.AppendLine("  - None");
            return V065RenderFacts.SanitizeWithWarning(sb.ToString().TrimEnd());
        }

        var terrNames = BuildTerritoryNameMap(view);
        var baseline = compactBaseline ? terrs.Where(t => t != null && IsBaselineTerritoryFaith(t)).ToList() : null;
        bool collapseBaseline = baseline != null && baseline.Count >= 6;
        foreach (var t in terrs)
        {
            if (t == null || (collapseBaseline && IsBaselineTerritoryFaith(t))) continue;
            sb.AppendLine(
                $"  - {TerritoryLabel(terrNames, t.TerritoryIndex)}: " +
                $"FaithDefence=`{Num(t.FaithDefenceExact)}`, " +
                $"CultConvExtraTurns=`{IntVal(t.CultureConversionExtraTurns)}`[{Num(t.CultureConversionExtraTurnsExact)}], " +
                $"RelConvExtraTurns=`{IntVal(t.ReligionConversionExtraTurns)}`[{Num(t.ReligionConversionExtraTurnsExact)}], " +
                $"LastPollLevel=`{FormatPollutionLevel(t.LastPollutionLevelApplied)}`, " +
                $"CultFromPoll=`{Signed(t.CultureProducedByPollutionExact)}`, " +
                $"FaithFromPoll=`{Signed(t.FaithProducedByPollutionExact)}`{FormatTerritoryLivePollutionTag(t)}");
        }
        if (collapseBaseline)
        {
            string ids = string.Join(", ", baseline!.Select(t => IntVal(t.TerritoryIndex)));
            sb.AppendLine($"  - {baseline!.Count} baseline territories (FaithDefence=0, LastPollLevel=None (below L0)): Terr#[{ids}] — full list via `targetId=\"religion_faith\"`");
        }
        return V065RenderFacts.SanitizeWithWarning(sb.ToString().TrimEnd());
    }

    public static string FormatNationalProjectBonuses(
        EmpireCompleteHumanView? view, List<NationalProjectBonusDto>? bonuses)
    {
        var sb = new StringBuilder(512);
        int count = bonuses != null ? bonuses.Count : 0;
        sb.AppendLine($"### National Project Live Bonuses ({count})");
        if (bonuses == null || bonuses.Count == 0)
        {
            sb.AppendLine("- None");
            return V065RenderFacts.SanitizeWithWarning(sb.ToString().TrimEnd());
        }
        foreach (var p in bonuses)
        {
            if (p == null) continue;
            sb.AppendLine(
                $"- `projectGuid={UlongVal(p.ProjectGuid)}` | Def=`{TextVal(p.DefinitionName)}` " +
                $"(Family=`{TextVal(p.NationalProjectFamily)}`) | " +
                $"SuccessfulIterations=`{IntVal(p.SuccessfulIterations)}`[{Num(p.SuccessfulIterationsExact)}] | " +
                $"BonusMoneyNet=`{Signed(p.BonusMoneyNetExact)}`, BonusScienceNet=`{Signed(p.BonusScienceNetExact)}`{FormatNationalProjectBonusNote(view, p)}");
        }
        return V065RenderFacts.SanitizeWithWarning(sb.ToString().TrimEnd());
    }

    private static bool MatchesTransitKindFilter(string? rawKind, string filter)
    {
        string k = rawKind?.Trim() ?? string.Empty;
        return filter.ToLowerInvariant() switch
        {
            "rail" => k.Contains("Train", StringComparison.OrdinalIgnoreCase) || k.Contains("Rail", StringComparison.OrdinalIgnoreCase),
            "sea" => k.Contains("Sea", StringComparison.OrdinalIgnoreCase) || k.Contains("Naval", StringComparison.OrdinalIgnoreCase) ||
                     k.Contains("Ship", StringComparison.OrdinalIgnoreCase) || k.Contains("Harbor", StringComparison.OrdinalIgnoreCase),
            "air" => k.Contains("Air", StringComparison.OrdinalIgnoreCase),
            "land" => k.Contains("Land", StringComparison.OrdinalIgnoreCase) || k.Contains("Road", StringComparison.OrdinalIgnoreCase),
            _ => string.Equals(k, filter, StringComparison.OrdinalIgnoreCase)
        };
    }

    private static bool IsFailedTransitLink(TransitLineDto l) =>
        string.Equals(l.PathResultStatus?.Trim(), "Fail", StringComparison.OrdinalIgnoreCase) &&
        !l.PathStepCount.HasValue;

    public static string FormatTransitNetwork(
        EmpireCompleteHumanView? view, List<TransitLineDto>? links) =>
        FormatTransitNetwork(view, links, kindFilter: null, territoryFilter: null);

    public static string FormatTransitNetwork(
        EmpireCompleteHumanView? view, List<TransitLineDto>? links, string? kindFilter, int? territoryFilter) =>
        FormatTransitNetwork(view, links, kindFilter, territoryFilter, highCapacity: false);

    public static string FormatTransitNetwork(
        EmpireCompleteHumanView? view, List<TransitLineDto>? links, string? kindFilter, int? territoryFilter, bool highCapacity)
    {
        var sb = new StringBuilder(512);
        if (links == null) return "### Explored Transit Links\n- Transit telemetry unavailable for this view.";
        var valid = links.Where(l => l != null).ToList();
        IEnumerable<TransitLineDto> query = valid;
        string filterTag = string.Empty;
        if (!string.IsNullOrWhiteSpace(kindFilter))
        {
            string kf = kindFilter.Trim();
            query = query.Where(l => MatchesTransitKindFilter(l.TransitKind, kf));
            filterTag = $" | filter=`{kf}`";
        }
        if (territoryFilter.HasValue)
        {
            int tid = territoryFilter.Value;
            query = query.Where(l => l.LeftTerritoryIndex == tid || l.RightTerritoryIndex == tid);
            filterTag += $" | territory=`{tid}`";
        }

        var matched = query.ToList();
        string countLabel = filterTag.Length > 0 ? $"{matched.Count} of {valid.Count}{filterTag}" : $"{matched.Count}";
        string hint = filterTag.Length == 0 && matched.Count > 1 ? " (filter via `transit:terr:<id>`)" : string.Empty;
        sb.AppendLine($"### Explored Transit Links ({countLabel}){hint}");
        sb.AppendLine("- *Note*: Static territory-adjacency transit graph; live multi-hop trade routes are in `view_panel(tab=\"trade\")`.");
        bool scoped=Version.TryParse(view?.Meta?.BridgeVersion,out var version) && version>=new Version(0,6,19);
        if (scoped)sb.AppendLine("- Links include a verified home endpoint. Use `map_hex` to see transit between currently visible tiles. No global trade counts.");
        if (matched.Any(l => l.PathResultStatus == null))
            sb.AppendLine("- Endpoint locations alone do not establish a connected route. An unknown path is not a failed path.");
        if (matched.Count == 0)
        {
            sb.AppendLine("- None");
            return V065RenderFacts.SanitizeWithWarning(sb.ToString().TrimEnd());
        }

        var terrNames = BuildTerritoryNameMap(view);
        var failed = matched.Where(IsFailedTransitLink).ToList();
        bool collapseFailed = !highCapacity && failed.Count >= 6;
        var displayed = collapseFailed ? matched.Where(l => !IsFailedTransitLink(l)).ToList() : matched;
        foreach (var grp in displayed.GroupBy(l => TextVal(l.TransitKind)).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            sb.AppendLine($"- **[{grp.Key}] ({grp.Count()})**:");
            foreach (var l in grp)
            {
                string firstT = l.TurnNumberAtFirstActivation.HasValue ? $"FirstT=`{IntVal(l.TurnNumberAtFirstActivation)}`, " : string.Empty;
                string roads = !scoped && l.NumberOfTradeRoad.HasValue ? $"Roads=`{IntVal(l.NumberOfTradeRoad)}`, " : string.Empty;
                sb.AppendLine(
                    $"  - {TerritoryShortLabel(terrNames, l.LeftTerritoryIndex)} (t=`{IntVal(l.LeftEndpointTileIndex)}`) <-> " +
                    $"{TerritoryShortLabel(terrNames, l.RightTerritoryIndex)} (t=`{IntVal(l.RightEndpointTileIndex)}`) | " +
                    $"{firstT}{roads}Flags=`{TextVal(l.TransitConnexionFlags)}`, Path=`{TextVal(l.PathResultStatus)}` (Steps=`{IntVal(l.PathStepCount)}`)");
            }
        }
        if (collapseFailed)
        {
            string samples = string.Join(", ", failed.Take(6).Select(l => $"Terr#{IntVal(l.LeftTerritoryIndex)}->Terr#{IntVal(l.RightTerritoryIndex)}"));
            string more = failed.Count > 6 ? $", ... (+{failed.Count - 6} more)" : string.Empty;
            sb.AppendLine($"- **Failed/unreachable transit pairs ({failed.Count})**: e.g. {samples}{more} (no connected path)");
        }
        return V065RenderFacts.SanitizeWithWarning(sb.ToString().TrimEnd());
    }

    public static string FormatExtraQuery(
        EmpireCompleteHumanView? view, NativeExtraQueryResponse? resp)
    {
        if (resp == null)
            return "ERROR [NativeExtraQueryUnavailable]: No native extra query response.";

        string kind = TextVal(resp.Selection?.Kind);
        if (resp.Succeeded != true)
        {
            string status = TextVal(resp.RequestStatus);
            string err = $"ERROR [NativeExtraQueryFailed]: Kind=`{kind}`, RequestStatus=`{status}`. Read-only preview failed; no order dispatched.";
            return V065RenderFacts.SanitizeWithWarning(err);
        }

        string raw = resp.Selection?.Kind switch
        {
            NativeExtrasChecks.DiplomaticAbilityKind when resp.DiplomaticAbility != null =>
                FormatDiplomaticAbility(view, resp, resp.DiplomaticAbility),
            NativeExtrasChecks.ConstructibleUnlockKind when resp.ConstructibleUnlock != null =>
                FormatConstructibleUnlock(view, resp, resp.ConstructibleUnlock),
            NativeExtrasChecks.WorldPositionKind when resp.WorldPosition != null =>
                FormatWorldPosition(view, resp, resp.WorldPosition),
            NativeExtrasChecks.BattlePositionKind when resp.BattlePosition != null =>
                FormatBattlePosition(view, resp, resp.BattlePosition),
            _ => $"ERROR [NativeExtraQueryMismatch]: Kind=`{kind}` payload missing or mismatched. Read-only preview; no order dispatched."
        };
        return V065RenderFacts.SanitizeWithWarning(raw.TrimEnd());
    }

    private static string FormatDiplomaticAbility(
        EmpireCompleteHumanView? view, NativeExtraQueryResponse resp, DiplomaticAbilityEffectPreviewDto p)
    {
        var sb = new StringBuilder(512);
        sb.AppendLine(
            $"## Diplomatic Ability Effect Preview: `{TextVal(p.AgreementCategory)}` / `{TextVal(p.AgreementLevelName)}` " +
            $"(Level=`{IntVal(p.AgreementLevel)}`, Turn {TurnLabel(view)}, Frame {FrameLabel(resp.SandboxFrame)})");
        AppendLines(sb, "Simple Effect Lines", p.SimpleEffectLines);
        AppendLines(sb, "Effect Lines", p.EffectLines);
        AppendLines(sb, "Breakdown Lines", p.BreakdownLines);
        if ((p.SimpleEffectLines == null || p.SimpleEffectLines.Count == 0) &&
            (p.EffectLines == null || p.EffectLines.Count == 0) &&
            (p.BreakdownLines == null || p.BreakdownLines.Count == 0))
        {
            sb.AppendLine("- *Note*: No per-embassy simulation descriptor is attached to this agreement level; trade-node and behavioral agreement rules are listed in `view_panel(tab=\"rules\", targetId=\"diplomacy\")`.");
        }
        sb.AppendLine("Read-only native preview. No order sent.");
        return sb.ToString();
    }

    private static string FormatConstructibleUnlock(
        EmpireCompleteHumanView? view, NativeExtraQueryResponse resp, ConstructibleUnlockPreviewDto p)
    {
        var sb = new StringBuilder(384);
        string scope = p.SettlementGuid.HasValue ? $" in {CityLabel(view, p.SettlementGuid)}" : string.Empty;
        sb.AppendLine(
            $"## Constructible Unlock Flags: `{TextVal(p.ConstructibleName)}`{scope} " +
            $"(Turn {TurnLabel(view)}, Frame {FrameLabel(resp.SandboxFrame)})");
        sb.AppendLine($"- **IsUnlocked**: `{BoolVal(p.IsUnlocked)}` | **FailureFlags**: `{TextVal(p.FailureFlags)}`");
        if (p.FailureFlagsRaw != null)
            sb.AppendLine($"- **RawMask**: `{TextVal(p.FailureFlagsRaw.EnumType)}` `{TextVal(p.FailureFlagsRaw.MaskHex)}`");
        sb.AppendLine("Read-only native preview. No order sent.");
        return sb.ToString();
    }

    private static string FormatWorldPosition(
        EmpireCompleteHumanView? view, NativeExtraQueryResponse resp, WorldPositionEvaluationPreviewDto p)
    {
        var sb = new StringBuilder(640);
        sb.AppendLine(
            $"## World Position Evaluation: tile=`{IntVal(p.TileIndex)}` ({IntVal(p.Column)},{IntVal(p.Row)}) " +
            $"(Turn {TurnLabel(view)}, Frame {FrameLabel(resp.SandboxFrame)})");
        sb.AppendLine(
            $"- **Owner**: {EmpireTag(view, p.OwnerEmpireIndex)} | " +
            $"MoveCost=`{Num(p.MovementCostExact)}`, CanGoThrough=`{BoolVal(p.CanGoThrough)}`, IsStoppable=`{BoolVal(p.IsStoppable)}` | " +
            $"Road=`{BoolVal(p.MovingOnRoad)}`, Rail=`{BoolVal(p.MovingOnRail)}`, River=`{BoolVal(p.MovingOnRiver)}` | " +
            $"FollowRiverCost=`{Num(p.FollowRiverCostExact)}`, ZoCCost=`{Num(p.ZoneOfControlCostExact)}`");
        sb.AppendLine(
            $"- **Structure & Fortification**: District=`{TextVal(p.DistrictConstructibleDefinitionName)}`, " +
            $"SettlementStatus=`{TextVal(p.SettlementStatus)}`, DistrictStatus=`{TextVal(p.DistrictStatus)}`, " +
            $"InactiveFlags=`{TextVal(p.DistrictInactiveFlags)}`, " +
            $"HasHealth=`{BoolVal(p.HasHealthRatio)}`, HealthRatio=`{Num(p.EntityHealthRatioExact)}`, HealthRegen=`{Signed(p.EntityHealthRegenExact)}`, " +
            $"IsFortified=`{BoolVal(p.IsFortified)}`, Fortification=`{Num(p.FortificationExact)}`, " +
            $"FortHealthRatio=`{Num(p.FortificationHealthRatioExact)}`, FortHealthRegen=`{Signed(p.FortificationHealthRegenExact)}`");
        sb.AppendLine(
            $"- **Tile Metadata**: NaturalWonder=`{TextVal(p.NaturalWonderDefinitionName)}`, ResourceGain=`{TextVal(p.ResourceGain)}`, " +
            $"RuinTurns=`{IntVal(p.CurrentNumberOfTurnBeforeRuin)}/{IntVal(p.MaximumNumberOfTurnBeforeRuin)}`, OutputValid=`{BoolVal(p.IsOutputValid)}`");
        AppendLines(sb, "Effect Lines", p.EffectLines);
        sb.AppendLine("Read-only native preview. No order sent.");
        return sb.ToString();
    }

    private static string FormatBattlePosition(
        EmpireCompleteHumanView? view, NativeExtraQueryResponse resp, BattleWorldPositionEvaluationPreviewDto p)
    {
        var sb = new StringBuilder(512);
        sb.AppendLine(
            $"## Battle Position Evaluation: battle=`{UlongVal(p.BattleGuid)}` tile=`{IntVal(p.TileIndex)}` ({IntVal(p.Column)},{IntVal(p.Row)}) " +
            $"(Turn {TurnLabel(view)}, Frame {FrameLabel(resp.SandboxFrame)})");
        sb.AppendLine(
            $"- **Terrain**: `{TextVal(p.TerrainTypeDefinitionName)}` | IsRiver=`{BoolVal(p.IsRiver)}` | DistrictStatus=`{TextVal(p.DistrictStatus)}`");
        sb.AppendLine(
            $"- **Health & Fortification**: HasHealth=`{BoolVal(p.HasHealthRatio)}`, HealthRatio=`{Num(p.EntityHealthRatioExact)}`, " +
            $"HealthRegen=`{Signed(p.EntityHealthRegenExact)}`, IsFortified=`{BoolVal(p.IsFortified)}`, " +
            $"FortHealthRatio=`{Num(p.FortificationHealthRatioExact)}`, FortHealthRegen=`{Signed(p.FortificationHealthRegenExact)}`");
        AppendLines(sb, "Effect Lines", p.EffectLines);
        sb.AppendLine("Read-only native preview. No order sent.");
        return sb.ToString();
    }
}
