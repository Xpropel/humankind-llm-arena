using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    public static string RenderCitiesPanelForPolicy(EmpireCompleteHumanView view, string? targetId, string sectionFilter = "", bool compactMode = false, int pageNumber = 0, MatchRulesSnapshotDto? matchRules = null, PromptBudgetPolicy? policy = null) =>
        RenderCitiesPanel(view, targetId, sectionFilter, compactMode, pageNumber, matchRules, highCapacity: policy?.IsHighCapacity == true);

    private static string RenderCitiesPanel(EmpireCompleteHumanView view, string? targetId, string sectionFilter = "", bool compactMode = false, int pageNumber = 0, MatchRulesSnapshotDto? matchRules = null) =>
        RenderCitiesPanel(view, targetId, sectionFilter, compactMode, pageNumber, matchRules, highCapacity: false);

    private static string RenderCitiesPanel(EmpireCompleteHumanView view, string? targetId, string sectionFilter, bool compactMode, int pageNumber, MatchRulesSnapshotDto? matchRules, bool highCapacity)
    {
        EmpireCompleteHumanView view2 = view;
        string sec = (sectionFilter ?? string.Empty).Trim().ToLowerInvariant();
        bool isCatalogFocused = sec is "catalog" or "infra" or "districts" or "units" or "projects" || compactMode;
        bool isQueueOnly = sec == "queue";
        bool isOverviewOnly = sec == "overview";
        bool showFullDetails = !isCatalogFocused && !isQueueOnly;
        bool showBuildCatalog = !isQueueOnly && !isOverviewOnly;

        string rawTarget = (targetId ?? string.Empty).Trim();
        bool unquotedTarget = !rawTarget.StartsWith('"');
        bool isSummaryRequest = unquotedTarget &&
            ((rawTarget.Equals("summary", StringComparison.OrdinalIgnoreCase) && (string.IsNullOrEmpty(sec) || sec == "overview")) ||
             (rawTarget.Equals("full", StringComparison.OrdinalIgnoreCase) && sec == "overview"));
        if (isSummaryRequest && MapIdentity.OwnCity(view2, rawTarget, out _) == null)
            return RenderCitiesSummaryPanel(view2);
        if (unquotedTarget && rawTarget.Equals("outposts", StringComparison.OrdinalIgnoreCase) &&
            (string.IsNullOrEmpty(sec) || sec == "overview") && MapIdentity.OwnCity(view2, rawTarget, out _) == null)
            return RenderOwnedOutpostsPanel(view2);

        StringBuilder stringBuilder = new StringBuilder(showFullDetails ? 6144 : 2048);
        List<SettlementCompleteState> list = view2.Settlements;
        if (!string.IsNullOrWhiteSpace(targetId))
        {
            var selected = MapIdentity.OwnCity(view2, targetId, out bool ambiguous);
            if (ambiguous) return MapIdentity.Ambiguous;
            if (selected == null) return MapIdentity.Missing;
            list = [selected];
        }
        if (sec is "sites" or "damage" or "actions") return SettlementOperations.Read(view,list,sec,matchRules);
        if (sec == "workforce") return view.UnavailableSections == null || view.UnavailableSections.Contains("Domain4.Settlements") ||
            view.Settlements.Select(c => c.SettlementGuid).Distinct().Count() != view.Settlements.Count
            ? RenderWorkforce(list) : RenderWorkforceWithStarvationNotes(list);
        if (sec == "buyout") return BuyoutLedger.Render(view, list);
        string badgeParts = string.Join(":", new[] { sec, compactMode ? "compact" : "", pageNumber > 0 ? $"p{pageNumber}" : "" }.Where(x => !string.IsNullOrEmpty(x)));
        string filterBadge = string.IsNullOrEmpty(badgeParts) ? string.Empty : $" [Filter={badgeParts}]";
        stringBuilder.AppendLine($"## Settlements & Full Build Catalogs ({list.Count}){filterBadge}");
        if (showFullDetails && WonderRelease(view) is string release)stringBuilder.AppendLine(release);
        if (list.Count==0 || showFullDetails) OccupationReading.AppendPanel(stringBuilder,view);
        else
        {
            // Keep the single-city catalog/queue filter focused. Empire-wide
            // counts and visible centers remain available on the index.
            var warning=OccupationReading.Alert(view);
            if (!string.IsNullOrEmpty(warning))stringBuilder.AppendLine(warning);
        }
        foreach (var captured in list.Where(OccupationReading.Captured))
            stringBuilder.AppendLine($"- cityId={captured.SettlementGuid} "+OccupationReading.City(view,captured));
        if (!isCatalogFocused && list.Any(city => city.ConstructionQueue.Count > 0))
            stringBuilder.AppendLine("- **Queue ETA**. " + ConstructionQueueTiming.Legend);
        AppendCurrentEraChoice(stringBuilder,view2);
        if (list.Count==0 && string.IsNullOrWhiteSpace(targetId))
            stringBuilder.AppendLine($"- CityCountingTowardCap={view2.Economy.CityCountingTowardCap}/{view2.Economy.CityCap}.");
        StringBuilder stringBuilder2 = stringBuilder;
        StringBuilder.AppendInterpolatedStringHandler handler;
        int? num = FoodUnitCount(view2);
        bool hasAnyCity = list.Any(c => string.Equals(c.Status, "City", StringComparison.OrdinalIgnoreCase));
        if (num > 0 && showFullDetails && hasAnyCity)
        {
            stringBuilder2 = stringBuilder;
            StringBuilder stringBuilder4 = stringBuilder2;
            handler = new StringBuilder.AppendInterpolatedStringHandler(232, 1, stringBuilder2);
            handler.AppendLiteral("- **Empire Army Food Upkeep Note**: Standing military units (`EmpireArmiesPop=");
            handler.AppendFormatted(num);
            handler.AppendLiteral("`) consume Food distributed across your Cities (`ArmyFoodUpkeepAndMods`, regardless of where armies stand on the map) in addition to civilian `PopUpkeep`.");
            stringBuilder4.AppendLine(ref handler);
        }
        bool multiCity = list.Count > 1;
        bool hasAnyLockedCityActions = false;
        bool pollutionDisabled = IsPollutionDisabledInMatch(view2);
        if (multiCity && string.IsNullOrEmpty(sec) && list.Any(c => string.Equals(c.Status, "City", StringComparison.OrdinalIgnoreCase)))
        {
            stringBuilder.AppendLine("- *Narrow Section Filters*: Pass `targetId=\"<cityId>:catalog\"` (queue + full catalog), `\"<cityId>:compact\"` (1-line/item no-lore catalog), `\"<cityId>:infra:compact\"` / `\"<cityId>:districts:compact\"` (optional paging `\":p1\"`/`\":p2\"`), `\"<cityId>:infra\"` | `\":districts\"` | `\":built_districts\"` (`\":district_ids\"`) | `\":units\"` | `\":projects\"` | `\":queue\"` | `\":overview\"`, or `targetId=\"summary\"` / `\"full:overview\"` for a compact multi-city summary.");
        }
        SettlementCompleteState s2;
        List<string> availCityActions;
        List<string> lockedCityActions;
        foreach (SettlementCompleteState item5 in list)
        {
            s2 = item5;
            string value = MapIdentity.Name(s2.Name, $"Settlement_{s2.SettlementGuid}");
            bool flag = s2.ScienceModeActive || (!string.IsNullOrWhiteSpace(s2.CityFlags) && s2.CityFlags.Contains("ScienceMode", StringComparison.OrdinalIgnoreCase));
            bool flag2 = s2.IndustryModeActive || (!string.IsNullOrWhiteSpace(s2.CityFlags) && s2.CityFlags.Contains("IndustryMode", StringComparison.OrdinalIgnoreCase));
            string value2 = (flag ? " | **ActiveMode=`ScienceMode`** (Industry and Money redirected to Science)" : (flag2 ? " | **ActiveMode=`IndustryMode`** (Science and Money redirected to Industry)" : ""));
            string value3 = CityReadings.Upkeep(s2);
            string value4 = FormatMeasuredFoodSuffix(s2, num);
            stringBuilder2 = stringBuilder;
            StringBuilder stringBuilder5 = stringBuilder2;
            handler = new StringBuilder.AppendInterpolatedStringHandler(52, 8, stringBuilder2);
            handler.AppendLiteral("### ");
            handler.AppendFormatted(value);
            handler.AppendLiteral(" (`cityId=");
            handler.AppendFormatted(s2.SettlementGuid);
            handler.AppendLiteral("`, Status=`");
            handler.AppendFormatted(s2.Status);
            handler.AppendLiteral("`");
            handler.AppendFormatted(s2.IsCapital ? ", CAPITAL" : "");
            handler.AppendLiteral(", MainTerr=#");
            handler.AppendFormatted(s2.MainTerritoryIndex);
            handler.AppendLiteral(", Attached=[");
            handler.AppendFormatted(string.Join(",", s2.AttachedTerritoryIndices ?? new List<int>()));
            handler.AppendLiteral("])");
            handler.AppendFormatted(value2);
            handler.AppendFormatted(FormatBeingStolenAlert(s2,view.Meta?.Turn));
            stringBuilder5.AppendLine(ref handler);
            // Keep the head of the active queue alongside the city ID, even when
            // this view includes long localized yield and siege explanations.
            if (s2.ConstructionQueue.Count > 0)
            {
                string value17 = (s2.Status.Equals("City", StringComparison.OrdinalIgnoreCase) ? FormatCityPopBuyoutPolicyTag(view2) : string.Empty);
                var repeated=RepeatedQueueRows.From(view2,s2);
                string sites=s2.IsAbleToProduce && s2.ConstructionQueue.Any(q=>
                    q.TargetTileIndex>=0 && repeated.Tag(q.QueueIndex).Length>0)
                    ? $" @ (x,y) marks a queued site ({s2.SettlementGuid}:queue). Built or queued districts may be absent from this city's menu. "+
                      "For new sites, use map_city with a current catalog item as previewItem and omit x,y." : "";
                stringBuilder.AppendLine($"- **Active Construction Queue ({s2.ConstructionQueue.Count} item(s){value17})**:{repeated.Hint}{sites}");
                bool flag3 = ConstructionQueueTiming.IsParticipation(s2.ConstructionQueue[0], view2);
                long? cumulative = 0;
                foreach (QueuedConstructionDto item6 in s2.ConstructionQueue)
                {
                    var timing = ConstructionQueueTiming.For(item6, s2, view2);
                    int num12 = timing.ActiveCities;
                    bool flag4 = timing.IsShared;
                    cumulative += timing.Turns;
                    string value19 = ((item6.TargetTileIndex >= 0) ? $" @ ({item6.TargetColumn},{item6.TargetRow})" : " [City-Wide / Non-Map]");
                    string value20 = ((!flag4) ? ((flag3 && item6.QueueIndex > 0) ? " [Queued behind shared `[0]` — 0 Ind/t until `[0]` finishes]" : string.Empty) : ((item6.QueueIndex == 0) ? $" [**ACTIVE SHARED — funding {ConstructionQueueTiming.RateText(s2)} Ind/t**]" : ((num12 == 0) ? " [**PAUSED SHARED — EMPIRE-WIDE STALLED: 0 Cities funding at `[0]`, `+0.0 Ind/t`!**]" : " [**PAUSED SHARED — behind `[0]`, 0 Ind/t until moved to `[0]`**]")));
                    string value21 = LiveMapDatabase.QueueSiteStatus(view2,item6) is string reported ? $" [{reported}]" :
                        ((!string.IsNullOrWhiteSpace(item6.FailureFlags) && !item6.FailureFlags.Equals("None", StringComparison.OrdinalIgnoreCase)) ? (" [**QueuedBlocked:`" + item6.FailureFlags + "`**]") : ((item6.TargetTileIndex >= 0) ? " [QueuedValid]" : string.Empty));
                    // Queue flags describe this placement. Match the preview resolver before advising on new sites.
                    if (isQueueOnly && rawTarget.Length>0 && repeated.DistinctItemsVerified && s2.IsAbleToProduce &&
                        item6 is { TargetTileIndex:>=0, Category:"ExtensionDistrict", Unicity:"OnePerTerritory", FailureFlags:"None" } &&
                        s2.AvailableConstructions is {Count:>0} menu && menu.All(x=>!string.IsNullOrWhiteSpace(x?.DefinitionName)) &&
                        CityPlacement.ResolveDefinition(s2,item6.DefinitionName,out bool ambiguousItem)==null && !ambiguousItem)
                        value21+=$" [Off current build menu. See {s2.SettlementGuid}:catalog.]";
                    string value22 = FormatQueuedOverbuildTag(s2, item6);
                    bool rowBlockedByBattleOrSiege = !string.IsNullOrWhiteSpace(item6.FailureFlags) &&
                        (item6.FailureFlags.Contains("ConstructionInsideBattle", StringComparison.OrdinalIgnoreCase) ||
                         item6.FailureFlags.Contains("SettlementBesieged", StringComparison.OrdinalIgnoreCase));
                    string pausedEtaSuffix = rowBlockedByBattleOrSiege ? " [paused while blocked]" : string.Empty;
                    string text2 = ((s2.Status.Equals("City", StringComparison.OrdinalIgnoreCase) && item6.QueueIndex==0 && BuyoutLedger.HasMoneyPrice(item6, view2)) ? $", MoneyBuyout=`{(rowBlockedByBattleOrSiege ? CityReadings.Text(BuyoutLedger.MoneyAmount(item6)) : BuyoutLedger.Price(item6, BalanceReading.Money(view2.Economy)))}`{(rowBlockedByBattleOrSiege ? " [blocked]" : "")}" : string.Empty);
                    if (s2.Status.Equals("City", StringComparison.OrdinalIgnoreCase) && item6.QueueIndex==0 && BuyoutLedger.HasPopulationPrice(item6))
                    {
                        text2 += $", PopBuyout=`{BuyoutLedger.PopulationAmount(item6):0.###}`{(rowBlockedByBattleOrSiege ? " [blocked]" : "")}";
                    }
                    text2+=(item6.QueueIndex==0 ? BuyoutLedger.Influence(item6,BalanceReading.Influence(view2.Economy))+BuyoutAsOf.Stamp(view2,s2,item6) : "")+BuyoutLedger.PanelProgress(view2,s2,item6,timing,out bool linked);
                    if(!linked)value20="";
                    else if(flag4 && item6 is {QueueIndex:0,Category:"EmpireWideConstructionParticipation"} &&
                        !s2.IsAbleToProduce && ActionAvailabilityEvaluator.SupportsBridgeVersion(view2,0,6,20))
                        value20=" [SHARED · city production unavailable]";
                    string value23 = FormatQueuedNonMapEffectTag(item6, s2, pollutionDisabled, allowLegacyDb: !ActionAvailabilityEvaluator.SupportsBridgeVersion(view2, 0, 6, 20));
                    if (item6.QueueIndex == 0)
                    {
                        string battleBanner = FormatQueueConstructionInsideBattleBanner(s2, view2);
                        if (!string.IsNullOrEmpty(battleBanner))
                            stringBuilder.AppendLine("  " + battleBanner);
                    }
                    stringBuilder.AppendLine($"  - `[{item6.QueueIndex}]` {OfficialEnglishLocalization.FormatDefinitionLabel(ResolveQueueLocalizedName(s2, item6), item6.DefinitionName)}{value19}{value22}{value21}{timing.SharedStatus(value20)} | `{timing.Progress}` Ind (`~{timing.Duration}`t{timing.PooledTag(verbose: true)}, Cumul `~{ConstructionQueueTiming.Label(cumulative)}`t{pausedEtaSuffix}{text2}){value23}{repeated.Tag(item6.QueueIndex)}");
                }
            }
            else if (s2.Status.Equals("City", StringComparison.OrdinalIgnoreCase))
            {
                stringBuilder.AppendLine(ConstructionQueueTiming.Empty(s2,view2) ? "- **Active Construction Queue**: `EMPTY`" : "- **Active Construction Queue** unavailable");
            }
            var industry = CityReadings.Industry(s2);
            var money = CityReadings.Money(s2);
            var science = CityReadings.Science(s2);
            bool archived = s2.LiveMeasures?.ExactYields == null;
            string value5 = !industry.HasValue ? "Ind=`?`" : (archived && flag
                ? (industry > 0m
                    ? $"Ind=`0.0/t` to Queue (`+{industry:0.0##}` diverted->Sci)"
                    : "Ind=`0.0/t` to Queue (100% diverted->Sci; engine zeroes live `IndustryNet` while `ScienceMode` active)")
                : $"Ind=`{CityReadings.SignedRate(industry)}/t`");
            string value6 = !money.HasValue ? "Money=`?`" : (archived && flag2 ? $"Money=`0.0/t` to Empire (`{money:+0.0##;-0.0##;0.0}` diverted->Ind)" : (archived && flag ? $"Money=`0.0/t` to Empire (`{money:+0.0##;-0.0##;0.0}` diverted->Sci)" : $"Money=`{money:+0.0##;-0.0##;0.0}/t`"));
            string value7 = !science.HasValue ? "Sci=`?`" : (archived && flag2
                ? (science > 0m
                    ? $"Sci=`0.0/t` to Empire (`+{science:0.0##}` diverted->Ind)"
                    : "Sci=`0.0/t` to Empire (100% diverted->Ind; engine zeroes live `ScienceNet` while `IndustryMode` active)")
                : $"Sci=`{CityReadings.SignedRate(science)}/t`");
            if (ConstructionQueueTiming.ReadingScienceMode(s2))
            {
                value5=ConstructionQueueTiming.ExactCityRate(s2)==0 ? "Ind=`0.0/t` to Queue (ScienceMode)" : "Ind=`?` to Queue (inconsistent mode readings)";
                value6+=" (city reading, see empire net for budget)";
            }
            else if (CityReadings.IndustryAfter(s2) is decimal actualIndustry)
                value5 = $"Ind=`{actualIndustry:+0.0##;-0.0##;0.0}/t` to Queue";
            if (CityReadings.ScienceAfter(s2) is decimal actualScience)
                value7 = $"Sci=`{actualScience:+0.0##;-0.0##;0.0}/t` after affinity";
            var (gainTurns, num2, stockLabel) = GrowthForecast(s2);
            string value8 = stockLabel + (gainTurns > 0 ? $", ~`{gainTurns}`t to +1 Pop" :
                num2 > 0 ? $", ~`{num2}`t to `-1` Pop loss [when `< 0`, loses `-1` Pop & wraps GrowthStock `+{GrowthWrap(s2)}`]" : string.Empty);
            stringBuilder2 = stringBuilder;
            StringBuilder stringBuilder6 = stringBuilder2;
            handler = new StringBuilder.AppendInterpolatedStringHandler(106, 10, stringBuilder2);
            handler.AppendLiteral("- **Yields**: EngineNetFoodGrowth=`");
            handler.AppendFormatted(FoodNet(s2));
            handler.AppendLiteral("/t` [TileAndJobFood=`");
            handler.AppendFormatted(CityReadings.SignedRate(CityReadings.Food(s2)));
            handler.AppendLiteral("`, PopUpkeep=`");
            handler.AppendFormatted(value3);
            handler.AppendLiteral("`");
            handler.AppendFormatted(value4);
            handler.AppendLiteral("] (Box `");
            handler.AppendFormatted(GrowthBox(s2));
            handler.AppendLiteral("`");
            handler.AppendFormatted(value8);
            handler.AppendLiteral(") | ");
            handler.AppendFormatted(value5);
            handler.AppendLiteral(" | ");
            handler.AppendFormatted(value6);
            handler.AppendLiteral(" | ");
            handler.AppendFormatted(value7);
            handler.AppendLiteral(" | ");
            handler.AppendFormatted(FormatSettlementFaith(s2));
            if (InfluenceReading(s2) is string influenceReading)
            {
                handler.AppendLiteral(" | Inf=`");
                handler.AppendFormatted(influenceReading);
                handler.AppendLiteral("/t`");
            }
            stringBuilder6.AppendLine(ref handler);
            if (s2.InfluenceBreakdownAvailable == false) stringBuilder.AppendLine("- Influence breakdown unavailable.");
            if (!pollutionDisabled)
            {
                if (s2.PollutionBreakdownAvailable == false)
                    stringBuilder.AppendLine($"- Pollution breakdown incomplete. Received {s2.PollutionBreakdownTerritories.Count} territory reports.");
                if (s2.Yields?.Pollution.HasValue == true)
                    stringBuilder.AppendLine($"- **City Pollution**: Net=`{s2.Yields.Pollution:+0.0##;-0.0##;0.0}/t`");
            }
            if (showFullDetails && view2.Map?.ExploredHexTiles != null && view2.Map.ExploredHexTiles.Count > 0)
            {
                HashSet<int> cTerrSet = new HashSet<int>(s2.AttachedTerritoryIndices ?? new List<int>());
                if (s2.MainTerritoryIndex >= 0)
                {
                    cTerrSet.Add(s2.MainTerritoryIndex);
                }
                List<HexTileCompleteState> settlementExploredHexes = view2.Map.ExploredHexTiles.Where((HexTileCompleteState h) => cTerrSet.Contains(h.TerritoryIndex)).ToList();
                string value9 = LiveMapDatabase.FormatCityTerrainFeatureSummary(s2, settlementExploredHexes);
                if (!string.IsNullOrEmpty(value9))
                {
                    stringBuilder2 = stringBuilder;
                    StringBuilder stringBuilder7 = stringBuilder2;
                    handler = new StringBuilder.AppendInterpolatedStringHandler(69, 1, stringBuilder2);
                    handler.AppendLiteral("- **Explored Terrain Features in Jurisdiction (Visual Map Parity)**: ");
                    handler.AppendFormatted(value9);
                    stringBuilder7.AppendLine(ref handler);
                }
            }
            int? num3 = CityReadings.OverCap(s2);
            string value11 = ((num3 > 0) ? $" [**OVERPOP +{num3}**]" : string.Empty) + FormatGrowthAlertBadge(s2, num2);
            stringBuilder.AppendLine($"- **Pop & Stability**: Pop=`{CityReadings.Text(CityReadings.Population(s2))}/{CityReadings.Text(CityReadings.Capacity(s2))}`{value11} | {FormatSettlementStabilityHeader(s2, view2)} | Fort=`{CityReadings.Text(CityReadings.Fortification(s2))}`, Militia=`{s2.MilitiaCount}`");
            RecruitmentPopulation.Append(stringBuilder,view2,s2);
            if (showFullDetails)
            {
                AppendSettlementInputs(stringBuilder, s2);
                if (s2.Workplaces.Count > 0)
                    stringBuilder.AppendLine($"- Workforce details and vacancies: `view_panel(tab=\"cities\", targetId=\"{s2.SettlementGuid}:workforce\")`.");
            }
            // Batch 1 (P0-A) T5/T7: live District status alerts (own City => human-visible). Only emitted when a
            // District is ransacked-inactive, damaged, or fortified so a healthy City keeps its historical output.
            if (showFullDetails)
            {
                string districtStatusAlerts = FormatDistrictStatusAlertLine(s2);
                if (!string.IsNullOrEmpty(districtStatusAlerts))
                    stringBuilder.AppendLine(districtStatusAlerts);
                string lateCityAlert = LateTelemetryInlineSummaries.FormatSettlementLateAlert(view2, s2.SettlementGuid);
                if (lateCityAlert.Length > 0)
                    stringBuilder.AppendLine(lateCityAlert);
            }
            // Batch 2 (P0-B): full own-settlement siege fields (Cities panel convenience; the military panel
            // has the viewer-filtered full list including foreign/third-party-visible sieges).
            string settlementSiegeLine = FormatSettlementSiegeTag(s2.ActiveSiege, view2, view2.Meta?.WorldWidth is int w2 && w2 > 0 ? w2 : 0);
            if (!string.IsNullOrEmpty(settlementSiegeLine))
                stringBuilder.AppendLine(settlementSiegeLine);
            string value12 = FormatActiveStatusesLine(s2);
            if (!string.IsNullOrEmpty(value12))
            {
                stringBuilder.AppendLine(value12);
            }
            // The compact tool history keeps the first queue row. Supplementary
            // reserve readings must not push its definition ID past that boundary.
            if (string.IsNullOrEmpty(sec) || sec is "queue" or "overview")
                stringBuilder.AppendLine("- " + ConstructionQueueTiming.ProductionStocks(s2,view2));
            if (!multiCity && s2.Status.Equals("City", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(sec))
            {
                stringBuilder.AppendLine($"- *Narrow Section Filters*: Pass `targetId=\"{s2.SettlementGuid}:catalog\"` (queue + full catalog), `\"{s2.SettlementGuid}:compact\"` (1-line/item no-lore catalog), `\"{s2.SettlementGuid}:infra:compact\"` / `\"{s2.SettlementGuid}:districts:compact\"` (optional paging `\":p1\"`/`\":p2\"`), or `\"{s2.SettlementGuid}:infra\"` | `\":districts\"` | `\":built_districts\"` (`\":district_ids\"`) | `\":units\"` | `\":projects\"` | `\":queue\"` | `\":overview\"`.");
            }
            if (showFullDetails)
            {
            var (value13, value14) = FormatStabilityBreakdownWithUncapped(s2);
            if (!string.IsNullOrEmpty(value14))
            {
                string stationedNote = value14.Contains("Stationed Units", StringComparison.OrdinalIgnoreCase)
                    ? " *(note: 'Stationed Units' counts own units inside this settlement's territories, not only the city tile" + (s2.LiveMeasures?.StabilityPerStationedUnit is float spu && float.IsFinite(spu) ? $"; live StabilityPerStationedUnit={CityReadings.Text((decimal)spu)}" : "") + ")*"
                    : string.Empty;
                stringBuilder.AppendLine($"- **Stability Breakdown (Target; {value13}; Current drifts toward Target each turn)**: {value14}{stationedNote}");
            }
            AppendCompactCityBreakdown(stringBuilder, "Net Food Growth Breakdown (sums to EngineNetFoodGrowth — already included above; GameEffect_Settlement bundles Tile/Job Food minus PopUpkeep & ArmyFoodUpkeep)", s2.FoodBreakdown);
            AppendCompactCityBreakdown(stringBuilder, "Industry Breakdown", s2.IndustryBreakdown);
            AppendCompactCityBreakdown(stringBuilder, "Money Breakdown", s2.MoneyBreakdown);
            AppendCompactCityBreakdown(stringBuilder, "Science Breakdown", s2.ScienceBreakdown);
            AppendCompactCityBreakdown(stringBuilder, "Influence Breakdown", s2.InfluenceBreakdown);
            if (!pollutionDisabled)
                AppendCompactCityBreakdown(stringBuilder, "Pollution Breakdown", s2.PollutionBreakdown);
            availCityActions = new List<string>();
            lockedCityActions = new List<string>();
            ClassifyCityAction("procession", s2.ProcessionAction);
            ClassifyCityAction("inquisition", s2.InquisitionAction);
            ClassifyCityAction("banish", s2.BanishAction);
            ClassifyCityAction("sacrifice", s2.SacrificeAction);
            if (availCityActions.Count > 0)
            {
                stringBuilder2 = stringBuilder;
                StringBuilder stringBuilder10 = stringBuilder2;
                handler = new StringBuilder.AppendInterpolatedStringHandler(51, 1, stringBuilder2);
                handler.AppendLiteral("- **Available City Admin Actions (`city_admin`)**: ");
                handler.AppendFormatted(string.Join("; ", availCityActions));
                stringBuilder10.AppendLine(ref handler);
            }
            if (lockedCityActions.Count > 0)
            {
                if (multiCity)
                {
                    hasAnyLockedCityActions = true;
                    stringBuilder.AppendLine("- **Unavailable City Admin Actions (`city_admin`)**: " + string.Join(", ", lockedCityActions));
                }
                else
                {
                    stringBuilder2 = stringBuilder;
                    StringBuilder stringBuilder11 = stringBuilder2;
                    handler = new StringBuilder.AppendInterpolatedStringHandler(222, 1, stringBuilder2);
                    handler.AppendLiteral("- **Unavailable City Admin Actions (`city_admin`)**: ");
                    handler.AppendFormatted(string.Join(", ", lockedCityActions));
                    handler.AppendLiteral(" (`ActionNotReady` = already active/on cooldown; `ActionLocked` = Civic/Empire unlock required; `CannotBuildRequiredDistrict` = required District not built in this City)");
                    stringBuilder11.AppendLine(ref handler);
                }
            }
            // Batch 2 (P0-B): unified 13-op city_admin availability summary (engine FailureFlags / costs /
            // cooldown / unlock) + per-deposit develop_deposit READY/LOCKED/ALREADY diagnostics.
            // Both lines are conditional on the new Bridge fields, so legacy views keep their old output.
            string cityAdminSummaryLine = FormatCityAdminActionSummaryLine(s2, view2);
            if (!string.IsNullOrEmpty(cityAdminSummaryLine))
                stringBuilder.AppendLine(cityAdminSummaryLine);
            string depositOptionsLines = FormatSettlementDepositOptionsSection(s2, view2);
            if (!string.IsNullOrEmpty(depositOptionsLines))
                stringBuilder.AppendLine(depositOptionsLines);
            if (s2.AbsorbableCities.Count>0)
            {
                string? mergeCurrency = matchRules != null
                    ? SettlementAdminProjection.Read(view2, s2)
                        .FirstOrDefault(x => string.Equals(x?.OperationName, "merge_city", StringComparison.OrdinalIgnoreCase))
                        ?.CurrencyType
                    : null;
                stringBuilder.AppendLine(ExpansionQuote.Merge(s2, mergeCurrency, matchRules));
            }
            if (s2.DetachOptions.Count>0)stringBuilder.AppendLine(ExpansionQuote.Detach(s2, view2));
            if (s2.Status=="Camp" && s2.EvolveCityAction is {} evolve)
                stringBuilder.AppendLine($"- Upgrade outpost `{s2.SettlementGuid}` to a city. Available=`{ExpansionQuote.CanEvolve(view2,s2)}`, cost={ExpansionQuote.Price(evolve.CostExact, evolve.Cost)} Inf, stock={BalanceReading.Influence(view2.Economy)?.ToString("0.###") ?? "unknown"}, flags={evolve.FailureFlags}.{CampUpgradeQuote.Advice(view2,s2)}");
            if (s2.AttachableTerritories != null && s2.AttachableTerritories.Count > 0)
            {
                stringBuilder.AppendLine("- **Adjacent Attachable Outposts (`attach_outpost`)**: " + string.Join("; ", s2.AttachableTerritories.Select(at =>
                {
                    var camp = view2.Settlements.FirstOrDefault(x => x.MainTerritoryIndex == at.TerritoryIndex && !x.Status.Equals("City", StringComparison.OrdinalIgnoreCase));
                    string campLbl = camp != null ? $"{MapIdentity.Name(camp.Name)}(outpostId={camp.SettlementGuid})" : $"Terr#{at.TerritoryIndex}";
                    return $"{campLbl}[Terr#{at.TerritoryIndex}]: {ExpansionQuote.Format(view2,at)}";
                })));
            }
            if (!s2.Status.Equals("City", StringComparison.OrdinalIgnoreCase) && s2.MainTerritoryIndex >= 0)
            {
                var attachCities = view2.Settlements
                    .Where(c => c.Status.Equals("City", StringComparison.OrdinalIgnoreCase) && c.AttachableTerritories != null)
                    .SelectMany(c => c.AttachableTerritories
                        .Where(at => at.TerritoryIndex == s2.MainTerritoryIndex)
                        .Select(at => (City: c, Attach: at)))
                    .ToList();
                if (attachCities.Count > 0)
                {
                    stringBuilder.AppendLine("- **Attach to Adjacent City (`attach_outpost`)**: " + string.Join("; ", attachCities.Select(x =>
                        $"{MapIdentity.Name(x.City.Name)}(cityId={x.City.SettlementGuid}): {ExpansionQuote.Format(view2,x.Attach)}")));
                }
            }
            if (s2.PurchasableTerritories.Count > 0)
            {
                if (s2.PurchasableTerritories.All((BuyTerritoryOptionDto pt) => !pt.CanBuyNow && (pt.FailureFlags?.Contains("ActionLocked", StringComparison.OrdinalIgnoreCase) ?? false)))
                {
                    string value15 = string.Join(", ", s2.PurchasableTerritories.Select((BuyTerritoryOptionDto pt) => $"Terr#{pt.TerritoryIndex}"));
                    stringBuilder2 = stringBuilder;
                    StringBuilder stringBuilder12 = stringBuilder2;
                    handler = new StringBuilder.AppendInterpolatedStringHandler(250, 1, stringBuilder2);
                    handler.AppendLiteral("- **Foreign Territory Buyout (`city_admin(op='buy_territory', cityId, territoryId)`)**: **LOCKED** (`ActionLocked` — `BuyNeighbourSettlementWithMoney` empire action is not unlocked for your empire; inspect active unlocks via `view_panel(tab=\"research\"|\"civics\"|\"rules\")`; not a Money/Influence price shortfall, and price is unevaluated while locked). Adjacent foreign territories: ");
                    handler.AppendFormatted(value15);
                    stringBuilder12.AppendLine(ref handler);
                }
                else
                {
                    stringBuilder.AppendLine("- **Adjacent Foreign Territories Eligible to Buy (`city_admin(op='buy_territory', cityId, territoryId)`)**: " + string.Join("; ", s2.PurchasableTerritories.Select(delegate(BuyTerritoryOptionDto pt)
                    {
                        bool ptActionLocked = !pt.CanBuyNow && (pt.FailureFlags?.Contains("ActionLocked", StringComparison.OrdinalIgnoreCase) ?? false);
                        string value28 = ptActionLocked ? "price unevaluated while ActionLocked, " : $"Cost={ExpansionQuote.Price(pt.CostExact,pt.Cost)} Money, ";
                        string owner = pt.TargetEmpireIndex >= 0 ? $"Owner=E{pt.TargetEmpireIndex}, " : string.Empty;
                        return $"Terr#{pt.TerritoryIndex}({owner}{value28}CanBuy={pt.CanBuyNow}{(pt.CanBuyNow ? "" : (", Flags=" + pt.FailureFlags))})";
                    })) + " | " + ExpansionQuote.BuyTerritoryGrievanceNotice);
                }
            }
            // Batch 3 (P1): candidate spawn pins (legacy line + [SELECTED]/[READY] markers when the
            // Bridge v0.6.3 flags are present) followed by the CURRENT per-type spawn slots and the
            // change_unit_spawn_position call shape (own City only; old Bridge/foreign data is fail-closed).
            string spawnCandidatesLine = FormatUnitSpawnCandidatePanelLine(s2);
            if (!string.IsNullOrEmpty(spawnCandidatesLine))
                stringBuilder.AppendLine(spawnCandidatesLine);
            foreach (string spawnSlotLine in (showFullDetails && !compactMode) || highCapacity
                ? FormatUnitSpawnSlotPanelLinesWithLimit(view2, s2, int.MaxValue)
                : FormatUnitSpawnSlotPanelLines(view2, s2))
                stringBuilder.AppendLine(spawnSlotLine);
            if (CityReadings.Workforce(s2.Workplaces) is {} totals)
            {
                int? num4 = CityReadings.Residents(s2);
                var (num5,value16,num6)=totals;
                int? num7 = num4.HasValue ? Math.Max(0, num4.Value - num5) : null;
                string text = !num7.HasValue ? $"; SlotsFilled=`{num5}/{value16}`, AssignableIdle=`?`" : ((num6 != 0) ? $"; SlotsFilled=`{num5}/{value16}`, AssignableIdle=`{Math.Min(num7.Value, num6)}`{((num7 > num6) ? $", OverCap=`+{num7 - num6}`" : "")}" : ((num7 > 0) ? $"; **SlotsFilled=`{num5}/{value16}` [ALL FULL], `{num7}` over-cap Idle pop — ALL slots `[FULL]` (0 assignable; NO legal `city_workers` assign or `job->toJob` transfer; destination `MaxSlots` cannot be exceeded; over-cap citizens produce `0` specialist yields, can incur `GameEffect_City_Overpopulated` (see current Food breakdown), and still count toward `Agrarian`/`Farmer` Pop)**" : $"; **SlotsFilled=`{num5}/{value16}` [ALL FULL] (NO legal `city_workers` assign or `job->toJob` transfer; destination `MaxSlots` cannot be exceeded)**"));
                string rawPolicy=WorkforcePolicy.Name(s2);
                string policyLabel=string.IsNullOrWhiteSpace(rawPolicy)?"unknown":
                    OfficialEnglishLocalization.ResolveOfficialTitle(rawPolicy)??rawPolicy;
                string policyTag=WorkforcePolicy.Order(s2) is {Count:>0} priorities
                    ? $"; AssignmentPolicy=`{policyLabel} ({string.Join(" > ", priorities)})`"
                    : (rawPolicy.Length>0?$"; AssignmentPolicy=`{policyLabel}`":string.Empty);
                stringBuilder.AppendLine("- **Workplaces (base yields before City `%` modifiers; `[FULL]` = slot at `MaxSlots` cap" + text + policyTag + ")**: " + string.Join(" | ", s2.Workplaces.Select(delegate(WorkplaceSlotDto w)
                {
                    string value27 = ((w.MaxSlots > 0 && w.AssignedPopulation >= w.MaxSlots) ? " [FULL]" : "");
                    return $"`{w.WorkplaceType}`: `{w.AssignedPopulation:F0}/{w.MaxSlots:F0}`{value27} (base `{CityReadings.WorkplaceValue(w.GainPerPopulation,"+0.0;-0.0;+0.0")}`/worker)";
                })));
            }
            // Batch 2 (P0-B): real engine population-assignment policy (fixes the Batch 1 dead field).
            // Rendered standalone only when no workplace rows consumed it above (never duplicated).
            if ((s2.Workplaces == null || s2.Workplaces.Count == 0)
                && !string.IsNullOrWhiteSpace(s2.PopulationAssignmentPolicyName))
            {
                string priorityOrder = (s2.WorkplacePriorityOrder != null && s2.WorkplacePriorityOrder.Count > 0)
                    ? $" | PriorityOrder=`{string.Join(" > ", s2.WorkplacePriorityOrder)}`"
                    : string.Empty;
                stringBuilder.AppendLine($"- **Population Assignment Policy (L1 `PopulationAssignmentPolicyDefinitionName`)**: `{s2.PopulationAssignmentPolicyName}`{priorityOrder} — change via `city_admin(op=\"policy\", cityId, priorityOrder)`");
            }
            if (s2.BuiltInfrastructures.Count > 0)
            {
                stringBuilder.AppendLine("- **Built Infrastructures**: " + string.Join(", ", s2.BuiltInfrastructures.Select((BuiltInfrastructureDto b) => OfficialEnglishLocalization.FormatDefinitionLabel(b.LocalizedName, b.DefinitionName))));
                if (InfrastructureSelection.Find(view,s2.SettlementGuid) == s2)
                {
                    var removable = s2.BuiltInfrastructures.Where(b=>b.IsLastOfFamily == true).Select(b=>b.DefinitionName);
                    string listed = string.Join(", ",removable);
                    if (listed.Length > 0)
                        stringBuilder.AppendLine($"- Current improvements eligible for removal via city_admin(op=remove_improvement, cityId={s2.SettlementGuid}, item=DefinitionName, confirm=true) — {listed}");
                }
            }
            }
            if (showBuildCatalog && s2.IsAbleToProduce)
            {
                int? maxCand = highCapacity ? (int?)null : (compactMode ? 2 : (sec == "districts" ? 10 : 6));
                stringBuilder.AppendLine(FormatCitySelectableBuildMenu(s2, view2, maxCand, isCatalogFocused ? sec : null, compactMode, pageNumber, highCapacity, pageSize: null));
            }
            else if (showBuildCatalog && !s2.Status.Equals("City", StringComparison.OrdinalIgnoreCase))
            {
                if (s2.Status.Equals("BeingSettled", StringComparison.OrdinalIgnoreCase))
                {
                    stringBuilder.AppendLine("- **Outpost Settling (`Status=BeingSettled`)**: Still settling — no City Construction Queue or Extractor buyout until `Outpost Creation` finishes (`Status=Camp`).");
                    continue;
                }
                bool flag5 = ActionAvailabilityEvaluator.SupportsOutpostBuyout(view2);
                bool flag6 = string.Equals(view2.EraAndCulture.AffinityOrientation, "Merchant", StringComparison.OrdinalIgnoreCase);
                string value24 = (flag5 ? "purchase a listed extractor with `develop_deposit(op=\"buyout\", cityId, item, currency, x, y)` using an offered currency" : (flag6 ? "develop deposits via Merchant `Power Investor` (`develop_deposit(op=\"invest\", x, y)` / `use_affinity`) or after upgrading/attaching via `city_queue`" : "upgrade/attach to develop deposits via `city_queue` (direct non-Merchant Outpost buyout is unavailable in this snapshot; `develop_deposit` is Merchant `Power Investor` only here)"));
                stringBuilder2 = stringBuilder;
                StringBuilder stringBuilder15 = stringBuilder2;
                handler = new StringBuilder.AppendInterpolatedStringHandler(193, 4, stringBuilder2);
                handler.AppendLiteral("- **Outpost Camp (`Status=");
                handler.AppendFormatted(s2.Status);
                handler.AppendLiteral("`)**: Outpost Camps have **no City Construction Queue** in Era 1+ — upgrade via `upgrade_outpost(outpostId=\"");
                handler.AppendFormatted(s2.SettlementGuid);
                handler.AppendLiteral("\")` or attach via `attach_outpost(cityId, outpostId=\"");
                handler.AppendFormatted(s2.SettlementGuid);
                handler.AppendLiteral("\")`; ");
                handler.AppendFormatted(value24);
                handler.AppendLiteral(".");
                stringBuilder15.AppendLine(ref handler);
            }
            else if (showBuildCatalog)
            {
                stringBuilder.AppendLine(OccupationReading.FormatProductionUnavailableLine(view2, s2));
            }
        }
        if (multiCity && hasAnyLockedCityActions)
            stringBuilder.AppendLine("- *City Admin Failure Flag Legend*: `ActionNotReady` = already active/on cooldown; `ActionLocked` = Civic/Empire unlock required; `CannotBuildRequiredDistrict` = required District not built in this City.");
        if (showFullDetails)
            stringBuilder.AppendLine(EmpireNativeBreakdownPanels.FormatCitiesNativePreviewPointer(view2, list.Count == 1 ? list[0] : null));
        return stringBuilder.ToString().TrimEnd();
        void ClassifyCityAction(string opName, SettlementActionDto? act)
        {
            if (act != null)
            {
                var quote=CityActionQuote.Read(view2,s2,opName);
                if (quote==null)return;
                string effects=quote.TimedEffect.Length==0?"":" · "+quote.TimedEffect;
                string warning=quote.Warning.Length==0?"":" · Warning="+quote.Warning;
                if (act.IsAvailable && quote.Failure.Length==0)
                {
                    string hint=opName=="procession"?FormatProcessionZeroFollowerWarning(view2,s2,false):"";
                    availCityActions.Add($"{opName}(Cost={quote.Costs} — {FormatCityAdminActionTooltip(opName)}{effects}{warning}{hint})");
                }
                else if (s2.Status.Equals("City",StringComparison.OrdinalIgnoreCase))
                {
                    var reasons=new List<string>();
                    if (HasEngineFlagText(act.FailureFlags))reasons.Add(act.FailureFlags);
                    if (quote.Failure.Length>0)reasons.Add(quote.Failure+" · "+quote.Detail);
                    if (reasons.Count==0)reasons.Add("unavailable");
                    string prerequisite=FormatCityAdminUnlockPrerequisite(act);
                    string extra=string.IsNullOrEmpty(prerequisite)?"":" · "+prerequisite;
                    bool actLocked = !string.IsNullOrWhiteSpace(act.FailureFlags) && act.FailureFlags.Contains("ActionLocked", StringComparison.OrdinalIgnoreCase);
                    string costPart = actLocked ? "price unevaluated while ActionLocked" : $"Cost={quote.Costs}";
                    lockedCityActions.Add($"{opName}[`{string.Join(", ",reasons)}`, {costPart}{extra}{effects}{warning}]");
                }
            }
        }
    }

    private static string RenderCitiesSummaryPanel(EmpireCompleteHumanView view)
    {
        var list = view.Settlements ?? new List<SettlementCompleteState>();
        var sb = new StringBuilder(Math.Max(1024, list.Count * 320));
        sb.AppendLine($"## Settlements Summary ({list.Count}) [Filter=summary]");
        OccupationReading.AppendPanel(sb, view);
        if (list.Count == 0)
        {
            sb.AppendLine($"- No controlled settlements. CityCountingTowardCap={view.Economy.CityCountingTowardCap}/{view.Economy.CityCap}.");
            return sb.ToString().TrimEnd();
        }
        sb.AppendLine($"- **Empire City Cap**: `{view.Economy.CityCountingTowardCap}/{view.Economy.CityCap}` | **Summary Scope**: Yields, Growth, Pop/Overpopulation, Stability & Queue Head per settlement (no 6-yield modifier trees or build catalogs).");
        bool pollutionDisabled = IsPollutionDisabledInMatch(view);
        foreach (var s in list)
        {
            string name = MapIdentity.Name(s.Name, $"Settlement_{s.SettlementGuid}");
            bool sciMode = s.ScienceModeActive || (!string.IsNullOrWhiteSpace(s.CityFlags) && s.CityFlags.Contains("ScienceMode", StringComparison.OrdinalIgnoreCase));
            bool indMode = s.IndustryModeActive || (!string.IsNullOrWhiteSpace(s.CityFlags) && s.CityFlags.Contains("IndustryMode", StringComparison.OrdinalIgnoreCase));
            string modeTag = sciMode ? " | Mode=`ScienceMode`" : (indMode ? " | Mode=`IndustryMode`" : string.Empty);
            string attachedText = s.AttachedTerritoryIndices != null ? s.AttachedTerritoryIndices.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) : "unknown";
            sb.AppendLine($"### {name} (`cityId={s.SettlementGuid}`, Status=`{s.Status}`{(s.IsCapital ? ", CAPITAL" : string.Empty)}, Terrs=`{attachedText}`, MainTerr=#{s.MainTerritoryIndex}){modeTag}{FormatBeingStolenAlert(s,view.Meta?.Turn)}");
            if (OccupationReading.Captured(s))
                sb.AppendLine($"- {OccupationReading.City(view, s)}");

            var (gainTurns, lossTurns, stockLabel) = GrowthForecast(s);
            string growthEta = gainTurns > 0
                ? $", ~`{gainTurns}`t to +1 Pop"
                : (lossTurns > 0 ? $", ~`{lossTurns}`t to `-1` Pop" : string.Empty);
            int? overCap = CityReadings.OverCap(s);
            string alerts = (overCap > 0 ? $" [**OVERPOP +{overCap}**]" : string.Empty) + FormatGrowthAlertBadge(s, lossTurns);
            sb.AppendLine($"- **Pop & Stability**: Pop=`{CityReadings.Text(CityReadings.Population(s))}/{CityReadings.Text(CityReadings.Capacity(s))}`{alerts} | {FormatSettlementStabilityHeader(s, view)} | Fort=`{CityReadings.Text(CityReadings.Fortification(s))}`, Militia=`{s.MilitiaCount}`");
            RecruitmentPopulation.Append(sb,view,s);

            decimal? ind = ConstructionQueueTiming.ReadingScienceMode(s) ? ConstructionQueueTiming.ExactCityRate(s) :
                CityReadings.IndustryAfter(s) ?? CityReadings.Industry(s);
            decimal? mon = CityReadings.Money(s);
            decimal? sci = CityReadings.ScienceAfter(s) ?? CityReadings.Science(s);
            string indStr = ind.HasValue ? $"Ind=`{CityReadings.SignedRate(ind)}/t`" : "Ind=`?`";
            string monStr = mon.HasValue ? $"Money=`{CityReadings.Signed(mon)}/t`" : "Money=`?`";
            if(ConstructionQueueTiming.ReadingScienceMode(s)){
                indStr+=" to Queue (ScienceMode)";
                monStr+=" (city reading, see empire net for budget)";
            }
            string sciStr = sci.HasValue ? $"Sci=`{CityReadings.Signed(sci)}/t`" : "Sci=`?`";
            string infPart = InfluenceReading(s) is string infVal ? $" | Inf=`{infVal}/t`" : string.Empty;
            string pollPart = !pollutionDisabled && s.Yields?.Pollution.HasValue == true ? $" | Poll=`{CityReadings.Signed(CityReadings.Value(null, s.Yields.Pollution))}/t`" : string.Empty;
            string milFoodPart = FormatSummaryMilitaryFoodTag(s);
            sb.AppendLine($"- **Yields & Growth**: FoodNet=`{FoodNet(s)}/t`{milFoodPart} (Box `{GrowthBox(s)}`{stockLabel}{growthEta}) | {indStr} | {monStr} | {sciStr} | {FormatSettlementFaith(s)}{infPart}{pollPart}");

            string stocks = ConstructionQueueTiming.ProductionStocks(s,view);
            if (s.ConstructionQueue != null && s.ConstructionQueue.Count > 0)
            {
                var head = s.ConstructionQueue[0];
                var timing = ConstructionQueueTiming.For(head, s, view);
                string headName = OfficialEnglishLocalization.FormatDefinitionLabel(ResolveQueueLocalizedName(s, head), head.DefinitionName);
                string blocked = !string.IsNullOrWhiteSpace(head.FailureFlags) && !head.FailureFlags.Equals("None", StringComparison.OrdinalIgnoreCase)
                    ? $" [**Blocked:`{head.FailureFlags}`**]" : string.Empty;
                string more = s.ConstructionQueue.Count > 1 ? $" (+{s.ConstructionQueue.Count - 1} more)" : string.Empty;
                sb.AppendLine($"- **Queue ({s.ConstructionQueue.Count})**: `[0]` {headName} `{timing.Progress}` Ind (`~{timing.Duration}`t{timing.PooledTag()}){blocked}{more}{timing.ParticipationNote(view,s,head)} | {stocks}");
            }
            else if (string.Equals(s.Status, "City", StringComparison.OrdinalIgnoreCase))
            {
                sb.AppendLine(ConstructionQueueTiming.Empty(s,view) ? $"- **Queue**: `EMPTY` | {stocks}" : $"- **Queue** unavailable | {stocks}");
            }
            else
            {
                sb.AppendLine($"- **Queue**: None (`Status={s.Status}`) | {stocks}");
            }

            string siegeLine = FormatSettlementSiegeTag(s.ActiveSiege, view, view.Meta?.WorldWidth is int wSum && wSum > 0 ? wSum : 0);
            if (!string.IsNullOrEmpty(siegeLine))
                sb.AppendLine(siegeLine);
        }
        sb.AppendLine("- *Drill-Down Filters*: Pass `targetId=\"<cityId>:catalog\"` | `\"<cityId>:overview\"` | `\"<cityId>:queue\"` | `\"<cityId>:built_districts\"` | `\"<cityId>:workforce\"` | `\"<cityId>:buyout\"` | `\"outposts\"` | `\"full\"`.");
        return sb.ToString().TrimEnd();
    }

    private static string RenderOwnedOutpostsPanel(EmpireCompleteHumanView view)
    {
        var settlements = view.Settlements ?? new List<SettlementCompleteState>();
        var outposts = settlements.Where(s => s != null && !string.Equals(s.Status, "City", StringComparison.OrdinalIgnoreCase)).OrderBy(s => s.SettlementGuid).ToList();
        if (outposts.Count == 0) return "## Owned Outposts (0) [Filter=outposts]\n- No owned Outposts.";
        var sb = new StringBuilder(Math.Max(256, outposts.Count * 220));
        sb.AppendLine($"## Owned Outposts ({outposts.Count}) [Filter=outposts]");
        foreach (var o in outposts)
        {
            string name = MapIdentity.Name(o.Name, $"Settlement_{o.SettlementGuid}");
            string evolve = string.Equals(o.Status, "Camp", StringComparison.OrdinalIgnoreCase) && o.EvolveCityAction is { } ev
                ? $" | EvolveToCity=`{ExpansionQuote.CanEvolve(view, o)}` (Cost=`{ExpansionQuote.Price(ev.CostExact, ev.Cost)}` Inf, Flags=`{ev.FailureFlags}`){CampUpgradeQuote.Advice(view,o)}" : string.Empty;
            var attach = o.MainTerritoryIndex < 0 ? new List<string>() : settlements
                .Where(c => c != null && string.Equals(c.Status, "City", StringComparison.OrdinalIgnoreCase) && c.AttachableTerritories != null)
                .SelectMany(c => c.AttachableTerritories.Where(a => a.TerritoryIndex == o.MainTerritoryIndex)
                    .Select(a => $"{MapIdentity.Name(c.Name)}(cityId={c.SettlementGuid}): {ExpansionQuote.Format(view, a)}")).ToList();
            string attachPart = attach.Count > 0 ? $" | Attach=[{string.Join("; ", attach)}]" : string.Empty;
            sb.AppendLine($"- **{name}** (`outpostId={o.SettlementGuid}`, Status=`{o.Status}`, MainTerr=#{o.MainTerritoryIndex} @ ({o.Column},{o.Row})) | Pop=`{CityReadings.Text(CityReadings.Population(o))}` | FoodNet=`{FoodNet(o)}/t`{evolve}{attachPart}{FormatBeingStolenAlert(o,view.Meta?.Turn)}");
        }
        return sb.ToString().TrimEnd();
    }

    internal static bool IsLiveSettlement(SettlementCompleteState? city) =>
        city != null && (city.BuiltInfrastructuresObserved.HasValue
            || city.OwnDistrictsTotalCount.HasValue
            || city.CurrentProductionInvested.HasValue
            || (city.Districts != null && city.Districts.Any(d => d.AllowsBoroughExtension.HasValue)));

    private static bool TryReadNativeWorkplaceSlots(
        SettlementCompleteState? city,
        string definitionName,
        out string note,
        out List<string> slotTypes)
    {
        note = string.Empty;
        var collectedSlotTypes = new List<string>();
        slotTypes = collectedSlotTypes;
        var offer = city?.AvailableConstructions?.FirstOrDefault(c =>
            c != null && string.Equals(c.DefinitionName, definitionName, StringComparison.OrdinalIgnoreCase));
        if (offer == null) return false;

        var parts = new List<string>();
        void AddSlot(string label, string type, float? rawAmount)
        {
            if (!rawAmount.HasValue) return;
            float amount = rawAmount.Value;
            if (Math.Abs(amount) < 0.001f) return;
            parts.Add($"{amount:+0.###;-0.###} {label}");
            if (type == "All")
            {
                foreach (var t in new[] { "Food", "Industry", "Money", "Science" })
                    if (!collectedSlotTypes.Contains(t)) collectedSlotTypes.Add(t);
            }
            else if (!collectedSlotTypes.Contains(type)) collectedSlotTypes.Add(type);
        }

        if (offer.ImmediateCityGainLines != null)
        {
            foreach (var g in offer.ImmediateCityGainLines)
            {
                if (string.IsNullOrWhiteSpace(g?.Label)) continue;
                switch (g.Label.Trim())
                {
                    case "FoodWorkplaceNumberOfSlots": AddSlot("Food", "Food", g.Gain); break;
                    case "IndustryWorkplaceNumberOfSlots": AddSlot("Ind", "Industry", g.Gain); break;
                    case "MoneyWorkplaceNumberOfSlots": AddSlot("Money", "Money", g.Gain); break;
                    case "ScienceWorkplaceNumberOfSlots": AddSlot("Sci", "Science", g.Gain); break;
                    case "WorkplaceNumberOfSlots": AddSlot("F/I/M/S each", "All", g.Gain); break;
                }
            }
        }
        if (parts.Count == 0 && offer.EffectLines != null)
        {
            foreach (string raw in offer.EffectLines)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                if (raw.Contains("WorkplaceNumberOfSlots", StringComparison.OrdinalIgnoreCase)
                    || raw.Contains("Worker Slot", StringComparison.OrdinalIgnoreCase)
                    || raw.Contains("Farmer Slot", StringComparison.OrdinalIgnoreCase)
                    || raw.Contains("Trader Slot", StringComparison.OrdinalIgnoreCase)
                    || raw.Contains("Researcher Slot", StringComparison.OrdinalIgnoreCase)
                    || raw.Contains("Specialist Slot", StringComparison.OrdinalIgnoreCase))
                {
                    parts.Add(raw.Trim());
                    if (raw.Contains("Food", StringComparison.OrdinalIgnoreCase) || raw.Contains("Farmer", StringComparison.OrdinalIgnoreCase))
                        if (!slotTypes.Contains("Food")) slotTypes.Add("Food");
                    if (raw.Contains("Industry", StringComparison.OrdinalIgnoreCase) || raw.Contains("Worker", StringComparison.OrdinalIgnoreCase))
                        if (!slotTypes.Contains("Industry")) slotTypes.Add("Industry");
                    if (raw.Contains("Money", StringComparison.OrdinalIgnoreCase) || raw.Contains("Trader", StringComparison.OrdinalIgnoreCase))
                        if (!slotTypes.Contains("Money")) slotTypes.Add("Money");
                    if (raw.Contains("Science", StringComparison.OrdinalIgnoreCase) || raw.Contains("Researcher", StringComparison.OrdinalIgnoreCase))
                        if (!slotTypes.Contains("Science")) slotTypes.Add("Science");
                }
            }
        }
        if (parts.Count == 0) return false;
        note = "Slots:" + string.Join(", ", parts);
        return true;
    }

    public static string FormatDistrictWorkplaceSlotsNote(string? definitionName) =>
        FormatDistrictWorkplaceSlotsNote(definitionName, null);

    public static string FormatDistrictWorkplaceSlotsNote(string? definitionName, SettlementCompleteState? city)
    {
        if (string.IsNullOrWhiteSpace(definitionName))
            return string.Empty;
        string text = definitionName.Trim();
        if (TryReadNativeWorkplaceSlots(city, text, out string nativeNote, out _))
            return nativeNote;
        // On live Bridge >= 0.6.17 settlements never fabricate a 5-district hardcoded slot table
        // (which silently misses Emblematic Quarters, Manufactories, and modded districts).
        if (IsLiveSettlement(city))
            return string.Empty;
        if (text.Equals("Extension_Base_VillageCenter", StringComparison.OrdinalIgnoreCase))
            return "Slots:+4 (+1 F/I/M/S + Exploitation halo)";
        if (text.Equals("Extension_Base_Food", StringComparison.OrdinalIgnoreCase))
            return "Slots:+1 Food";
        if (text.Equals("Extension_Base_Industry", StringComparison.OrdinalIgnoreCase))
            return "Slots:+1 Ind";
        if (text.Equals("Extension_Base_Money", StringComparison.OrdinalIgnoreCase))
            return "Slots:+1 Money";
        if (text.Equals("Extension_Base_Science", StringComparison.OrdinalIgnoreCase))
            return "Slots:+1 Sci";
        return string.Empty;
    }

    public static string FormatQueuedOverbuildTag(SettlementCompleteState city, QueuedConstructionDto q)
    {
        QueuedConstructionDto q2 = q;
        if (city?.Districts == null || q2 == null || q2.TargetTileIndex < 0)
        {
            return string.Empty;
        }
        DistrictCompleteState? districtCompleteState = city.Districts.FirstOrDefault((DistrictCompleteState d) => d.TileIndex == q2.TargetTileIndex && string.Equals(d.DistrictType, "Extension", StringComparison.OrdinalIgnoreCase));
        if (districtCompleteState == null)
        {
            return string.Empty;
        }
        string value = OfficialEnglishLocalization.ResolveOfficialTitle(districtCompleteState.DefinitionName, districtCompleteState.LocalizedName) ?? districtCompleteState.DefinitionName;
        string value2 = LiveMapDatabase.FormatFimsCompact(districtCompleteState.Yields);
        string text = FormatDistrictWorkplaceSlotsNote(districtCompleteState.DefinitionName, city);
        string value3 = !string.IsNullOrEmpty(text)
            ? (" [Loses" + text + "]")
            : (IsLiveSettlement(city) && city.Workplaces != null && city.Workplaces.Any(w => w.MaxSlots > 0)
                ? $" [Check slots via `inspect_definition` / `view_panel(tab=\"cities\", targetId=\"{city.SettlementGuid}:outputs:...\")`]"
                : string.Empty);
        string displaced = FormatFullSlotDisplacementWarning(city, districtCompleteState.DefinitionName);
        string displacedPart = string.IsNullOrEmpty(displaced) ? string.Empty : (" " + displaced);
        return $" [ReplacesBuilt: {value} (LiveOut:{value2})]{value3}{displacedPart}";
    }

    public static string FormatFullSlotDisplacementWarning(SettlementCompleteState city, string? replacedDefName)
    {
        if (city?.Workplaces == null || city.Workplaces.Count == 0 || string.IsNullOrWhiteSpace(replacedDefName))
            return string.Empty;

        string trimmed = replacedDefName.Trim();
        if (TryReadNativeWorkplaceSlots(city, trimmed, out _, out var nativeTypes) && nativeTypes.Count > 0)
        {
            var hitFull = city.Workplaces
                .Where(w => w.MaxSlots > 0 && w.AssignedPopulation >= w.MaxSlots
                    && nativeTypes.Any(t => string.Equals(t, w.WorkplaceType, StringComparison.OrdinalIgnoreCase)))
                .Select(w => $"{w.WorkplaceType} {w.AssignedPopulation}/{w.MaxSlots} FULL")
                .ToList();
            return hitFull.Count > 0
                ? $"[DisplacesFullSlotWorker: {string.Join(", ", hitFull)} — replacing removes employed specialist slot(s) (not in EngineNetDelta)]"
                : string.Empty;
        }

        if (IsLiveSettlement(city))
        {
            var fullSlots = city.Workplaces
                .Where(w => w.MaxSlots > 0 && w.AssignedPopulation >= w.MaxSlots)
                .Select(w => $"{w.WorkplaceType} {w.AssignedPopulation}/{w.MaxSlots}")
                .ToList();
            return fullSlots.Count > 0
                ? $"[FullWorkplaces: {string.Join("/", fullSlots)} — verify slot impact of replacing `{trimmed}` via `inspect_definition` / `view_panel(tab=\"cities\", targetId=\"{city.SettlementGuid}:outputs:...\")`]"
                : string.Empty;
        }

        string? slotType = trimmed.Equals("Extension_Base_Food", StringComparison.OrdinalIgnoreCase) ? "Food"
            : (trimmed.Equals("Extension_Base_Industry", StringComparison.OrdinalIgnoreCase) ? "Industry"
            : (trimmed.Equals("Extension_Base_Money", StringComparison.OrdinalIgnoreCase) ? "Money"
            : (trimmed.Equals("Extension_Base_Science", StringComparison.OrdinalIgnoreCase) ? "Science"
            : null)));

        if (slotType != null)
        {
            var wp = city.Workplaces.FirstOrDefault(w => string.Equals(w.WorkplaceType, slotType, StringComparison.OrdinalIgnoreCase));
            if (wp != null && wp.MaxSlots > 0 && wp.AssignedPopulation >= wp.MaxSlots)
                return $"[DisplacesFullSlotWorker: {slotType} {wp.AssignedPopulation}/{wp.MaxSlots} FULL — replacing removes 1 employed {slotType} worker (not in EngineNetDelta)]";
            return string.Empty;
        }

        if (trimmed.Equals("Extension_Base_VillageCenter", StringComparison.OrdinalIgnoreCase))
        {
            var fullSlots = city.Workplaces
                .Where(w => w.MaxSlots > 0 && w.AssignedPopulation >= w.MaxSlots)
                .Select(w => w.WorkplaceType)
                .ToList();
            if (fullSlots.Count > 0)
                return $"[DisplacesFullSlotWorker: {string.Join("/", fullSlots)} FULL — replacing Hamlet displaces employed specialist(s) (not in EngineNetDelta)]";
        }
        return string.Empty;
    }

    public static string FormatCityPopBuyoutPolicyTag(EmpireCompleteHumanView? view)
    {
        if (view==null)return "";
        string flags=BuyoutLedger.PopulationFlags(view);
        string code=BuyoutLedger.PopulationBlockCode(view);
        if (code=="")return "";
        string reason=code=="PopulationBuyoutProhibited"?"DISABLED":"Locked";
        var tech=code=="PopulationBuyoutLocked"?view.Technology?.AllTechnologies?.Where(t=>
            t.UnlockedActions.Contains("BuyoutWithPopulation")).Select(t=>
                OfficialEnglishLocalization.FormatDefinitionLabel(t.LocalizedName,t.DefinitionName)).Distinct().ToList():null;
        string hint=tech?.Count>0?" · unlocks: "+string.Join(", ",tech):"";
        return $" | PopBuyout={reason} ({flags}{hint})";
    }

    public static string FormatQueuedNonMapEffectTag(QueuedConstructionDto? q, SettlementCompleteState? city = null, bool pollutionDisabled = false, bool allowLegacyDb = true)
    {
        if (q == null || q.TargetTileIndex >= 0 || string.IsNullOrWhiteSpace(q.DefinitionName))
        {
            return string.Empty;
        }
        if (!q.DefinitionName.StartsWith("Infrastructure_", StringComparison.OrdinalIgnoreCase) && !q.DefinitionName.StartsWith("Repeatable_", StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }
        string gainTag = string.Empty;
        AvailableConstructionDto? match = null;
        if (city?.AvailableConstructions != null)
        {
            match = city.AvailableConstructions.FirstOrDefault(c =>
                string.Equals(c.DefinitionName, q.DefinitionName, StringComparison.OrdinalIgnoreCase));
            if (match != null && match.ImmediateCityGainLines != null && match.ImmediateCityGainLines.Count > 0)
            {
                gainTag = FormatImmediateCityGainsTag(match.ImmediateCityGainLines, showNoGainWhenEmpty: false, pollutionDisabled: pollutionDisabled);
            }
        }
        string? text = (pollutionDisabled || !allowLegacyDb || match?.EffectLines is { Count: > 0 })
            ? FormatCatalogItemDescription(q.DefinitionName, 140, match?.EffectLines, pollutionDisabled: pollutionDisabled, allowLegacyDb: allowLegacyDb)
            : OfficialEnglishLocalization.ResolveOfficialDescription(q.DefinitionName, 140);
        string effectPart = string.IsNullOrWhiteSpace(text) ? string.Empty : (" | Effect: " + text);
        return gainTag + effectPart;
    }

    public static string FormatCityAdminUnlockPrerequisite(SettlementActionDto act)
    {
        // Expose only links supplied by the current game's action/unlock record.
        var fields=(act.UnlockSource??"").Split('|');
        var ids=new[]{act.UnlockRequirement,fields.ElementAtOrDefault(1),fields.ElementAtOrDefault(2)}
            .Where(id=>!string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal)
            .Select(id=>OfficialEnglishLocalization.FormatDefinitionLabel(null,id)).ToList();
        if (ids.Count>0)return "requires "+string.Join(" → ",ids);
        return (act.FailureFlags??"").Contains("ActionLocked",StringComparison.OrdinalIgnoreCase)
            ? "unlock requirement unknown" : "";
    }

    public static string FormatProcessionZeroFollowerWarning(EmpireCompleteHumanView view, SettlementCompleteState settlement, bool forPostExecution)
    {
        var rel = view?.Religion;
        if (rel == null || rel.StateReligionIndex < 0 || settlement.LiveMeasures?.FollowerCount != 0f)
            return string.Empty;
        var summary = rel.KnownReligions?.FirstOrDefault(r => r.ReligionIndex == rel.StateReligionIndex);
        var rawName = !string.IsNullOrWhiteSpace(rel.StateReligionName) ? rel.StateReligionName :
            summary?.Name ?? $"Religion {rel.StateReligionIndex}";
        var name = EntityNameDisplay.ReligionName(rawName, rel.StateReligionIndex);
        string detail = $"0 State Religion Followers here (`{name}`) -> `+0` Stability / `+0` Faith";
        return forPostExecution ? $" [Procession: {detail}]" : $" | [{detail}]";
    }

    internal static string FormatWorkforceStarvationCrisisNote(SettlementCompleteState? s)
    {
        if (s?.Workplaces == null || s.Workplaces.Count == 0) return string.Empty;
        decimal? growthNet = CityReadings.Growth(s);
        if (IsFoodDeficitDeadband(s))
            return $"- **Food Deficit (GrowthLoss=0: no pop loss)**: NetFood=`{growthNet!.Value.ToString("+0.###;-0.###;0", System.Globalization.CultureInfo.InvariantCulture)}/t` with `StockDelta=0/t` (`GrowthLoss=0: mild deficit below starvation curve — stock flat, no pop loss`).";
        if (!IsActivelyLosingGrowth(s)) return string.Empty;
        if (s.Status != "City" || s.SettlementGuid == 0) return string.Empty;
        if (KnownWorkforce(s.Workplaces) is not {} jobs)
            return "- **Starvation Crisis Note**. Recheck this city's incomplete or inconsistent workplace rows.";
        var food = s.Workplaces.Single(w => w.WorkplaceType == "Food");
        int foodAssigned = (int)food.AssignedPopulation!.Value, foodMax = (int)food.MaxSlots!.Value;
        int foodOpen = foodMax - foodAssigned;
        int nonFoodAssigned = jobs.Assigned - foodAssigned, nonFoodVacancies = jobs.Vacancies - foodOpen;
        var nonFoodOpenTags = s.Workplaces.Where(w => w.WorkplaceType != "Food" && w.MaxSlots > w.AssignedPopulation)
            .Select(w => $"{w.WorkplaceType} Open={(int)w.MaxSlots!.Value - (int)w.AssignedPopulation!.Value}");
        string rawPolicy=WorkforcePolicy.Name(s);
        bool isFoodFocused=WorkplaceRanks.Expert(s) && s.WorkplacePriorityOrder[0]=="Food" ||
            rawPolicy.Contains("Food", StringComparison.OrdinalIgnoreCase) || rawPolicy.Contains("Growth", StringComparison.OrdinalIgnoreCase);
        decimal? displayGrowthNet = growthNet is < 0m ? growthNet.Value : (GrowthDelta(s) ?? growthNet);
        string netStr = displayGrowthNet.HasValue ? displayGrowthNet.Value.ToString("+0.###;-0.###;0", System.Globalization.CultureInfo.InvariantCulture) : "unknown";
        string policyStr = rawPolicy.Length > 0 ? rawPolicy : "unknown";
        string vacPart = nonFoodVacancies > 0 ? $"; non-Food vacancies=`{nonFoodVacancies}` ({string.Join(", ", nonFoodOpenTags)})" : string.Empty;
        string policyHint = nonFoodAssigned == 0 || isFoodFocused || rawPolicy.Length == 0 ? string.Empty :
            $" If offered for this city, `city_admin(op=\"policy\", cityId=\"{s.SettlementGuid}\", priorityOrder=\"Food,Industry,Science,Money\")` reassigns the whole workforce.";
        if (foodOpen > 0)
        {
            string note = $"- **Starvation Crisis Note**. Net food `{netStr}/t` with `Food` Open=`{foodOpen}` (Policy=`{policyStr}`{vacPart}).";
            if (WorkforceIdle(s, jobs.Assigned) == null)
                return note + " Recheck this city's workforce before changing jobs.";
            if (nonFoodAssigned == 0)
                return note + " No staffed non-Food job here. Idle residents cannot be a transfer source. Check Food output and consumption.";
            string sources = string.Join(", ", s.Workplaces.Where(w => w.WorkplaceType != "Food" && w.AssignedPopulation > 0)
                .Select(w => w.WorkplaceType.ToLowerInvariant()));
            return note + $" Check this city's current menu for `city_workers` with cityId=\"{s.SettlementGuid}\", one job from [{sources}], toJob=\"food\", delta=1." + policyHint;
        }
        string fullTag = $"Food slots FULL ({foodAssigned}/{foodMax}; `Food` Open=`0`)";
        if (!isFoodFocused)
            return $"- **Starvation Crisis Note**: NetFood=`{netStr}/t` with {fullTag} (Policy=`{policyStr}`, not Food-focused; {nonFoodAssigned} non-Food workers assigned{vacPart}) — worker reallocation cannot add Farmers. Raise Food via Farmers Quarters/Food Infra/Trade or relieve overpopulation/army upkeep." + policyHint;
        return $"- **Starvation Crisis (Food Slots FULL)**: NetFood=`{netStr}/t` with {fullTag} (Policy=`{policyStr}`{vacPart}) — worker reallocation cannot add Farmers; raise Food via Farmers Quarters/Food Infra/Trade or relieve overpopulation/army upkeep.";
    }

    private static string RenderWorkforceWithStarvationNotes(List<SettlementCompleteState> cities)
    {
        string rendered = RenderWorkforce(cities);
        if (cities.Count == 0) return rendered;
        if (cities.Count == 1)
        {
            string note = FormatWorkforceStarvationCrisisNote(cities[0]);
            return note.Length > 0 ? rendered + "\n" + note : rendered;
        }
        var sb = new StringBuilder(rendered.Length + 256);
        int? cityIdx = null;
        foreach (string rawLine in rendered.Split('\n'))
        {
            string line = rawLine.TrimEnd('\r');
            if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                if (cityIdx is int prevIdx && prevIdx < cities.Count && FormatWorkforceStarvationCrisisNote(cities[prevIdx]) is { Length: > 0 } prevNote)
                    sb.AppendLine(prevNote);
                cityIdx = cityIdx.HasValue ? cityIdx.Value + 1 : 0;
            }
            sb.AppendLine(line);
        }
        if (cityIdx is int lastIdx && lastIdx < cities.Count && FormatWorkforceStarvationCrisisNote(cities[lastIdx]) is { Length: > 0 } lastNote)
            sb.AppendLine(lastNote);
        return sb.ToString().TrimEnd();
    }

    private static string FormatCityAdminActionTooltip(string opName) => opName switch
    {
        "procession"=>OfficialEnglishLocalization.TryResolveExactEnKey("%ActionTypeSettlementProcessionDescription",
            "%ActionTypeProcessionDescription","%SettlementProcessionDescription")??"Stability and Faith depend on local followers.",
        "inquisition"=>OfficialEnglishLocalization.TryResolveExactEnKey("%ActionTypeInquisitionOnSettlementDescription",
            "%ActionTypeInquisitionDescription")??"Affects Faith and Faith Defense.",
        "banish"=>OfficialEnglishLocalization.TryResolveExactEnKey("%ActionTypeBanishPopulationFromSettlementDescription",
            "%SettlementActionTypeBanishPopulationDescription")??"Affects Money and Faith Defense.",
        "sacrifice"=>OfficialEnglishLocalization.TryResolveExactEnKey("%SettlementActionTypeSacrificePopulationDescription")??
            "Starts a celebration.",
        _=>opName
    };
}
