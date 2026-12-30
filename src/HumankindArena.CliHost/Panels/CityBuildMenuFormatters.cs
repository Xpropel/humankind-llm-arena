using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    public const int DefaultCatalogPageSize = 15;
    private const int CatalogPageSize = DefaultCatalogPageSize;
    public const int DefaultCompactDistrictSummaryLimit = 8;
    public const int DefaultCompactInfraSummaryLimit = 7;
    public const int DefaultCompactUnitSummaryLimit = 6;

    public static int ResolveCatalogPageSize(int totalItems, int? explicitPageSize = null, bool highCapacity = false) =>
        explicitPageSize is int ps && ps > 0 ? ps : (highCapacity ? Math.Max(DefaultCatalogPageSize, Math.Max(1, totalItems)) : CatalogPageSize);

    private static string FormatTerraformationTag(AvailableConstructionDto? c) =>
        c != null && string.Equals(c.Category, "Terraformation", StringComparison.OrdinalIgnoreCase)
            ? " [Terraformation — non-district]"
            : string.Empty;

    public static string FormatCitySelectableBuildMenu(SettlementCompleteState city, EmpireCompleteHumanView view,
        int maxCandidatesPerDistrict = 6, string? categoryFilter = null, bool compactMode = false, int pageNumber = 0) =>
        FormatCitySelectableBuildMenu(city, view, maxCandidatesPerDistrict, categoryFilter, compactMode, pageNumber, highCapacity: false, pageSize: null);

    public static string FormatCitySelectableBuildMenu(SettlementCompleteState city, EmpireCompleteHumanView view,
        int? maxCandidatesPerDistrict, string? categoryFilter, bool compactMode, int pageNumber, bool highCapacity, int? pageSize = null)
    {
        int? effectiveCandidateLimit = maxCandidatesPerDistrict is int requested
            ? (compactMode && !highCapacity ? Math.Min(requested, 2) : requested)
            : (highCapacity ? (int?)null : (compactMode ? 2 : 6));
        if (compactMode)
            return FormatCompactSelectableBuildMenu(city, view, effectiveCandidateLimit, categoryFilter, pageNumber, highCapacity, pageSize);

        SettlementCompleteState city2 = city;
        string cat = (categoryFilter ?? string.Empty).Trim().ToLowerInvariant();
        bool allCategories = string.IsNullOrEmpty(cat) || cat == "catalog";
        bool showShared = allCategories || cat == "projects";
        bool showDistricts = allCategories || cat == "districts";
        bool showInfra = allCategories || cat == "infra";
        bool showUnits = allCategories || cat == "units";
        bool showProjects = allCategories || cat == "projects";
        string value = MapIdentity.Name(city2.Name, $"City_{city2.SettlementGuid}");
        StringBuilder stringBuilder = new StringBuilder(4096);
        decimal? indNet = ConstructionQueueTiming.ExactCityRate(city2);
        Dictionary<int, HexTileCompleteState> hexMap = LiveMapDatabase.BuildHexLookup(view);
        HashSet<int> terrSet = new HashSet<int>(city2.AttachedTerritoryIndices);
        if (city2.MainTerritoryIndex >= 0)
        {
            terrSet.Add(city2.MainTerritoryIndex);
        }
        List<TerritoryCompleteState> ownedTerritories = view.Map.ExploredTerritories.Where((TerritoryCompleteState t) => terrSet.Contains(t.TerritoryIndex)).ToList();
        var revealedForPlacement = LiveMapDatabase.BuildAppearedResourceSet(view);
        bool pollutionDisabled = IsPollutionDisabledInMatch(view);
        bool allowLegacyDb = !ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20);
        StringBuilder stringBuilder2 = stringBuilder;
        StringBuilder stringBuilder3 = stringBuilder2;
        StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(83, 6, stringBuilder2);
        handler.AppendLiteral("#### Selectable Build Catalog for ");
        handler.AppendFormatted(value);
        handler.AppendLiteral(" (`cityId=");
        handler.AppendFormatted(city2.SettlementGuid);
        handler.AppendLiteral("`, Industry=`");
        handler.AppendFormatted(ConstructionQueueTiming.RateText(city2));
        handler.AppendLiteral("/t`, Stability=`");
        handler.AppendFormatted(CityReadings.Text(CityReadings.Stability(city2)));
        handler.AppendLiteral("%->");
        handler.AppendFormatted(CityReadings.Text(CityReadings.Target(city2)));
        handler.AppendLiteral("%` [");
        handler.AppendFormatted(ResolveCurrentPublicOrderState(city2, view));
        handler.AppendLiteral("])");
        stringBuilder3.AppendLine(ref handler);
        List<AvailableConstructionDto> list = city2.AvailableConstructions.Where((AvailableConstructionDto c) => c.IsAvailable).ToList();
        List<AvailableConstructionDto> list2 = city2.AvailableConstructions.Where((AvailableConstructionDto c) => !c.IsAvailable).ToList();
        List<AvailableConstructionDto> list4 = list.Where(IsSharedParticipation).ToList();
        List<AvailableConstructionDto> list5 = list.Where(RequiresMapHex).ToList();
        List<AvailableConstructionDto> list6 = list.Where(IsInfrastructureConstructible).ToList();
        List<AvailableConstructionDto> list7 = list.Where(IsUnitConstructible).ToList();
        List<AvailableConstructionDto> list8 = list.Where(IsProjectOrRepeatableConstructible).ToList();
        if (list.Count == 0 && list2.Count == 0 && !city2.Status.Equals("City", StringComparison.OrdinalIgnoreCase))
        {
            stringBuilder2 = stringBuilder;
            StringBuilder stringBuilder4 = stringBuilder2;
            handler = new StringBuilder.AppendInterpolatedStringHandler(305, 3, stringBuilder2);
            handler.AppendLiteral("- **Outpost Camp (`Status=");
            handler.AppendFormatted(city2.Status);
            handler.AppendLiteral("`)**: Outpost Camps have **no City Construction Queue** in Era 1+ —Camp tile Industry is only used once upgraded via `upgrade_outpost(outpostId=\"");
            handler.AppendFormatted(city2.SettlementGuid);
            handler.AppendLiteral("\")` or merged into a City via `attach_outpost(cityId, outpostId=\"");
            handler.AppendFormatted(city2.SettlementGuid);
            handler.AppendLiteral("\")`. Check extractor quotes before `develop_deposit(op=\"buyout\", cityId, item, currency, x, y)`.");
            stringBuilder4.AppendLine(ref handler);
            return stringBuilder.ToString().TrimEnd();
        }
        if (showShared && list4.Count > 0)
        {
            stringBuilder.AppendLine("- **Active Shared Wonder / Holy Site Participation (Contribute Industry via `city_queue(cityId, op=\"shared\", item=\"<ParticipationDefinitionName>\")` —omit `x`,`y`; if inserted at `[0]`, it pauses the current head at `0 Ind/t` until moved/finished)**:");
            foreach (AvailableConstructionDto item4 in list4)
            {
                (decimal? RealCost, decimal? RealInvested, string SiteCoordTag) tuple = ResolveRealSharedProjectProgress(view, item4.DefinitionName);
                decimal? item = tuple.RealCost;
                decimal? item2 = tuple.RealInvested;
                string item3 = tuple.SiteCoordTag;
                string etaSuffix = FormatSharedCatalogEtaTag(view, item4.DefinitionName, item, item2, indNet, verbose: true);
                string? text = FormatCatalogItemDescription(item4.DefinitionName, 220, item4.EffectLines, pollutionDisabled, allowLegacyDb);
                stringBuilder.AppendLine(
                    $"  - {OfficialEnglishLocalization.FormatDefinitionLabel(item4.LocalizedName, item4.DefinitionName)}{item3} | Shared Progress=`{ConstructionQueueTiming.Amount(item2)}/{ConstructionQueueTiming.Amount(item)}` Ind ({etaSuffix}){CatalogQuote.ProjectPopulationQuote(view, city2, item4)}{(string.IsNullOrWhiteSpace(text) ? "" : (" —" + text))}");
            }
        }
        if (showDistricts && list5.Count > 0)
        {
            var existingByTile = (city2.Districts ?? new List<DistrictCompleteState>())
                .Where(q => q != null && q.TileIndex >= 0 && string.Equals(q.DistrictType, "Extension", StringComparison.OrdinalIgnoreCase))
                .GroupBy(q => q.TileIndex)
                .ToDictionary(g => g.Key, g => g.First());

            var resolvedDistricts = new List<(AvailableConstructionDto Item, List<DistrictPlacementOptionDto> Options, bool Live, bool CanShowZeroRow, bool CanOverbuildMore, int ReplaceCount)>(list5.Count);
            var snapshotOverbuildDefs = new List<string>();
            int zeroSnapshotCount = 0;
            bool hasLiveOverbuildOnly = false;

            foreach (AvailableConstructionDto d in list5)
            {
                List<DistrictPlacementOptionDto> opts = LiveMapDatabase.ResolvePureEngineValidPlacementOptions(city2, d, ownedTerritories, hexMap, view.Meta.WorldWidth, revealedForPlacement);
                bool live = d.ValidPlacementTileOrder is "EngineEvaluation" or "EngineFimsSorted";
                bool canShowZeroRow = false;
                if (opts.Count == 0 && !live)
                {
                    bool onePerTerrFull = false;
                    if (HumanTooltipCalculator.OnePerTerritory(d, view) && terrSet.Count > 0)
                    {
                        HashSet<int> occupiedTerrs = (from bd in city2.Districts
                            where bd.DefinitionName.Equals(d.DefinitionName, StringComparison.OrdinalIgnoreCase) && bd.TileIndex >= 0 && hexMap.TryGetValue(bd.TileIndex, out _)
                            select hexMap[bd.TileIndex].TerritoryIndex).Concat(from q in city2.ConstructionQueue
                            where q.DefinitionName.Equals(d.DefinitionName, StringComparison.OrdinalIgnoreCase) && q.TargetTileIndex >= 0 && hexMap.TryGetValue(q.TargetTileIndex, out _)
                            select hexMap[q.TargetTileIndex].TerritoryIndex).ToHashSet();
                        onePerTerrFull = terrSet.All(occupiedTerrs.Contains);
                    }
                    bool hasSnapshotOrOverbuild = (d.ValidPlacementTiles != null && d.ValidPlacementTiles.Count > 0) || CanOverbuildDistrictInMapCity(d);
                    canShowZeroRow = !onePerTerrFull && hasSnapshotOrOverbuild && !IsResourceExtractorConstructible(d);
                    if (canShowZeroRow) zeroSnapshotCount++;
                }
                bool canOverbuildMore = !live && opts.Count > 0 && CanOverbuildDistrictInMapCity(d) && !IsWondrousExtractorConstructible(d);
                if (canOverbuildMore) snapshotOverbuildDefs.Add(d.DefinitionName);
                int replaceCount = opts.Count(t => existingByTile.ContainsKey(t.TileIndex) || !string.IsNullOrWhiteSpace(t.OverbuiltDistrictDefinitionName));
                if (live && opts.Count > 0 && opts.Count - replaceCount == 0 && replaceCount > 0)
                    hasLiveOverbuildOnly = true;
                resolvedDistricts.Add((d, opts, live, canShowZeroRow, canOverbuildMore, replaceCount));
            }

            var legendParts = new List<string>(4)
            {
                "Pass `cityId`, `item`, `x`, `y` in `city_queue` (`op=start_shared` for empire projects, `op=add`/`top` for ordinary builds); queued hexes are excluded only from *additional* placements; `RawTile:` = center-hex base yield ONLY — call `map_city(cityId=\"" + city2.SettlementGuid + "\", previewItem=\"<Def>\", compact=true)` to inspect candidates (`EngineNetDelta`/`NativeNetDelta` is shown only when exposed by Bridge; otherwise overlapping component yields only)"
            };
            AppendPlacementLegend(legendParts, city2.SettlementGuid,
                resolvedDistricts.Any(row => !row.Live && row.ReplaceCount > 0),
                snapshotOverbuildDefs, zeroSnapshotCount, hasLiveOverbuildOnly);
            stringBuilder.AppendLine($"- **Map-Placed Districts / Extractors / Wonders ({string.Join(" | ", legendParts)})**:");

            foreach (var (d, list9, live, canShowZeroRow, canOverbuildMore, replace) in resolvedDistricts)
            {
                if(ExtractorPlacementCheck.AppendNotice(stringBuilder,city2,d,view.Meta.WorldWidth) && list9.Count==0)continue;
                if (list9.Count == 0 && live)
                {
                    stringBuilder.AppendLine($"  - {OfficialEnglishLocalization.FormatDefinitionLabel(d.LocalizedName, d.DefinitionName)}{FormatCatalogConstraintBadges(d)}{FormatTerraformationTag(d)} | No additional visible sites in this evaluation.");
                    continue;
                }
                if (list9.Count == 0)
                {
                    if (canShowZeroRow)
                    {
                        string value3 = ConstructionQueueTiming.CatalogTime(d, indNet);
                        string? text2 = FormatCatalogItemDescription(d.DefinitionName, 260, d.EffectLines, pollutionDisabled, allowLegacyDb);
                        stringBuilder.AppendLine($"  - {OfficialEnglishLocalization.FormatDefinitionLabel(d.LocalizedName, d.DefinitionName)}{FormatCatalogConstraintBadges(d, text2)}{FormatTerraformationTag(d)} | Cost=`{ConstructionQueueTiming.CatalogCost(d)}` Ind (**`{value3}` turns**), Buyout=`{CatalogQuote.Money(d)}` Money{(string.IsNullOrWhiteSpace(text2) ? "" : (" | " + text2))}");
                        stringBuilder.AppendLine($"    - Valid `(x,y)` hexes: `0` unqueued in snapshot — inspect via `map_city(cityId=\"{city2.SettlementGuid}\", previewItem=\"{d.DefinitionName}\", compact=true)`.");
                    }
                    continue;
                }
                string value4 = ConstructionQueueTiming.CatalogTime(d, indNet);
                int num2 = effectiveCandidateLimit is int candCap
                    ? Math.Min(Math.Max(0, candCap), list9.Count)
                    : list9.Count;
                bool filteredFromSnapshot = d.ValidPlacementTiles != null && list9.Count < d.ValidPlacementTiles.Count;
                string countNoun = live || (filteredFromSnapshot && replace > 0) ? "unqueued" : (filteredFromSnapshot ? "free unqueued" : "total");
                string value5 = ((num2 < list9.Count) ? $"showing {num2} of {list9.Count} {countNoun}" : $"{list9.Count} {countNoun}");
                string enginePlacementCounts = FormatDistrictRowPlacementCounts(d, list9.Count, num2);
                int freeCount = list9.Count - replace;
                string overbuildHint = live
                    ? (freeCount == 0 && replace > 0
                        ? $" | live visible · free 0, ReplacesBuilt {replace} (overbuild-only)"
                        : $" | live visible · free {freeCount}, ReplacesBuilt {replace}")
                    : replace > 0
                        ? $" | snapshot · marked ReplacesBuilt {replace}/{list9.Count}, confirm via map_city"
                        : (canOverbuildMore ? " | snapshot free only" : string.Empty);
                IEnumerable<DistrictPlacementOptionDto> shownCandidates = effectiveCandidateLimit is int shownCap
                    ? list9.Take(Math.Max(0, shownCap))
                    : list9;
                var candidateLabels = shownCandidates.Select(delegate(DistrictPlacementOptionDto o)
                {
                    bool flag3 = LiveMapDatabase.HasUsableEngineBreakdown(o);
                    bool hasComponents = !flag3 && LiveMapDatabase.HasSeatSafeComponentBreakdown(o);
                    string text8 = flag3
                        ? LiveMapDatabase.FormatFimsWithStability(o.SettlementGain)
                        : (hasComponents ? LiveMapDatabase.FormatSeatSafeComponentBreakdown(o, compact: true) : LiveMapDatabase.FormatFimsCompact(o.RawTileFims));
                    string text9 = flag3 ? "NetDelta:" : (hasComponents ? "" : "RawTile:");
                    string buildTime = o.BuildTime >= 0 ? $", EngineBuildTime:{o.BuildTime:0.###}" : "";
                    bool hasExisting = existingByTile.TryGetValue(o.TileIndex, out var exBuilt);
                    bool isReplace = hasExisting || !string.IsNullOrWhiteSpace(o.OverbuiltDistrictDefinitionName);
                    string replaceNote = isReplace ? ", " + LiveMapDatabase.FormatOverbuildLossTag(o, exBuilt, pollutionDisabled) : string.Empty;
                    return $"({o.Column},{o.Row})[Terr#{o.TerritoryIndex}{replaceNote}{((text8 == "0" && !flag3 && !hasComponents) ? "" : (", " + text9 + text8))}{buildTime}]";
                });
                string? text3 = FormatCatalogItemDescription(d.DefinitionName, 320, d.EffectLines, pollutionDisabled, allowLegacyDb);
                // Batch 2: Fame comes from the extracted wonder DTO (engine FirstOwner AddFame); never hardcoded.
                string fameBuildTag = FormatDistrictBuildFameTag(view, d.DefinitionName, d.IsProvidingFameOnBuild);
                stringBuilder.AppendLine($"  - {OfficialEnglishLocalization.FormatDefinitionLabel(d.LocalizedName, d.DefinitionName)}{FormatCatalogConstraintBadges(d, text3)}{FormatTerraformationTag(d)} | Cost=`{ConstructionQueueTiming.CatalogCost(d)}` Ind (**`{value4}` turns**){fameBuildTag}, Buyout=`{CatalogQuote.Money(d)}` Money{(string.IsNullOrWhiteSpace(text3) ? "" : (" | " + text3))}{FormatAvailableConstructionLegalityTag(d,view)}{BuyoutLedger.FormatAvailableBuyoutExtras(d)}");
                AppendCatalogSites(stringBuilder, city2.SettlementGuid, d.DefinitionName,
                    $"    - Valid `(x,y)` hexes ({value5}{enginePlacementCounts}{overbuildHint})", candidateLabels, StartsProject(d));
            }
        }
        if (showInfra && list6.Count > 0)
        {
            bool bridgePopulatedInfraGains = list6.Any(x => x.ImmediateCityGainLines != null && x.ImmediateCityGainLines.Count > 0);
            stringBuilder.AppendLine("- **City Infrastructures (Omit `x`,`y` in `city_queue`)**:");
            foreach (AvailableConstructionDto item5 in list6)
            {
                string value7 = ConstructionQueueTiming.CatalogTime(item5, indNet);
                string? text4 = FormatCatalogItemDescription(item5.DefinitionName, 340, item5.EffectLines, pollutionDisabled, allowLegacyDb);
                string gainTag = FormatImmediateCityGainsTag(item5.ImmediateCityGainLines, showNoGainWhenEmpty: item5.ImmediateCityGainsAvailable ?? bridgePopulatedInfraGains, pollutionDisabled: pollutionDisabled);
                stringBuilder.AppendLine($"  - {OfficialEnglishLocalization.FormatDefinitionLabel(item5.LocalizedName, item5.DefinitionName)}{FormatCatalogConstraintBadges(item5, text4)} | Cost=`{ConstructionQueueTiming.CatalogCost(item5)}` Ind (**`{value7}` turns**), Buyout=`{CatalogQuote.Money(item5)}` Money{gainTag}{(string.IsNullOrWhiteSpace(text4) ? "" : (" —" + text4))}{FormatAvailableConstructionLegalityTag(item5,view)}{BuyoutLedger.FormatAvailableBuyoutExtras(item5)}");
            }
        }
        if (showUnits && list7.Count > 0)
        {
            AirSpawnSiteIndex? unitSpawnIdx = null;
            stringBuilder.AppendLine("- **Units (Omit `x`,`y` in `city_queue`)**:");
            foreach (AvailableConstructionDto item6 in list7)
            {
                string value8 = ConstructionQueueTiming.CatalogTime(item6, indNet);
                stringBuilder.AppendLine($"  - {OfficialEnglishLocalization.FormatDefinitionLabel(item6.LocalizedName, item6.DefinitionName)}{FormatCatalogConstraintBadges(item6)}{RecruitmentPopulation.Unit(view, city2, item6)} | Cost=`{ConstructionQueueTiming.CatalogCost(item6)}` Ind (**`{value8}` turns**), PopCost=`{ConstructionQueueTiming.PopulationCost(item6)}`, Buyout=`{CatalogQuote.Money(item6)}` Money{FormatCatalogSpawnReadinessTag(view, city2, item6, ref unitSpawnIdx)}{FormatAvailableConstructionLegalityTag(item6, view)}{BuyoutLedger.FormatAvailableBuyoutExtras(item6)}");
            }
        }
        if (showProjects && list8.Count > 0) {
            string? bullet = pageNumber >= 1 ? "\n  - " : null; // Paging counts item lines under headings.
            var rows = list8.Select(c => {
                string value12 = ConstructionQueueTiming.CatalogTime(c, indNet);
                string? text7 = FormatCatalogItemDescription(c.DefinitionName, 240, c.EffectLines, pollutionDisabled, allowLegacyDb);
                return $"{OfficialEnglishLocalization.FormatDefinitionLabel(c.LocalizedName, c.DefinitionName)}{FormatCatalogConstraintBadges(c, text7)} (Cost=`{ConstructionQueueTiming.CatalogCost(c)}` Ind, **`{value12}` turns**{(string.IsNullOrWhiteSpace(text7) ? "" : ("; " + text7))})";
            });
            stringBuilder.AppendLine("- **Public Ceremonies / Projects** (*repeatable City timed-status projects —`+0` Builder Era Star; not Era 5— National Projects*):" + (bullet ?? " ") + string.Join(bullet ?? "; ", rows));
        }
        var filteredLocked = allCategories
            ? list2
            : list2.Where(l =>
                (showInfra && IsInfrastructureConstructible(l)) ||
                (showDistricts && RequiresMapHex(l)) ||
                (showUnits && IsUnitConstructible(l)) ||
                (showProjects && (IsSharedParticipation(l) || IsProjectOrRepeatableConstructible(l)))).ToList();
        if (filteredLocked.Count > 0)
        {
            AirSpawnSiteIndex? lockedSpawnIdx = null;
            stringBuilder.AppendLine("- **Currently Locked in Menu**"+BattleLockNote(city2,filteredLocked));
            foreach (var lockedRow in filteredLocked)
            {
                stringBuilder.AppendLine("  - "+LockedLine(lockedRow));
                if (CatalogQuote.BuyoutOnly(lockedRow))
                    stringBuilder.AppendLine("    "+CatalogQuote.Preview(view,lockedRow));
            }
            string LockedLine(AvailableConstructionDto l)
            {
                string? text5 = FormatCatalogItemDescription(l.DefinitionName, 260, l.EffectLines, pollutionDisabled, allowLegacyDb);
                if (city2.BuiltInfrastructures == null || !city2.BuiltInfrastructures.Any((BuiltInfrastructureDto b) => b.DefinitionName.Equals(l.DefinitionName, StringComparison.OrdinalIgnoreCase)))
                {
                    var queuedMatches = city2.ConstructionQueue
                        .Where(q => !string.IsNullOrWhiteSpace(l.DefinitionName) && q.DefinitionName==l.DefinitionName)
                        .ToList();
                    if (queuedMatches.Count>0 && LiveMapDatabase.QueueMenuRestriction(l.FailureFlags))
                    {
                        string qList = string.Join(",", queuedMatches.Select(q => $"#{q.QueueIndex}{(q.TargetTileIndex >= 0 ? $"@({q.TargetColumn},{q.TargetRow})" : "")}"));
                        string flagExplain = $"CatalogFlags={l.FailureFlags}";
                        return $"{OfficialEnglishLocalization.FormatDefinitionLabel(l.LocalizedName, l.DefinitionName)} [`AlreadyQueued{qList} ({flagExplain})`{(string.IsNullOrWhiteSpace(text5) ? "" : (": " + text5))}]";
                    }
                    string text6 = queuedMatches.Count>0 && string.IsNullOrWhiteSpace(l.FailureFlags) ? "unknown" : l.FailureFlags??string.Empty;
                    string value11 = text6.Contains("DescriptorNotUseful",StringComparison.OrdinalIgnoreCase)
                        ? text6+" (review matching Built/Exploited tiles and districts in this city)"
                        : text6.Contains("NotEnoughLuxuryResources", StringComparison.OrdinalIgnoreCase)
                            ? text6 + FormatWondrousSupremacyLockNote(l.DefinitionName, view) : text6;
                    return $"{OfficialEnglishLocalization.FormatDefinitionLabel(l.LocalizedName, l.DefinitionName)}{FormatCatalogConstraintBadges(l, text5)} [`{value11}`{(string.IsNullOrWhiteSpace(text5) ? "" : (": " + text5))}]{FormatCatalogSpawnReadinessTag(view, city2, l, ref lockedSpawnIdx)}{FormatAvailableConstructionLegalityTag(l,view)}{BuyoutLedger.FormatAvailableBuyoutExtras(l)}";
                }
                return OfficialEnglishLocalization.FormatDefinitionLabel(l.LocalizedName, l.DefinitionName) + " [`AlreadyBuiltInCity`" + (string.IsNullOrWhiteSpace(text5) ? "" : (": " + text5)) + "]";
            }
        }
        if (showDistricts)
        {
            string value9 = FormatTechLockedCityExtractorsLine(city2, view);
            if (!string.IsNullOrEmpty(value9))
            {
                stringBuilder.AppendLine(value9);
            }
        }
        if (!allCategories &&
            (!showShared || list4.Count == 0) &&
            (!showDistricts || list5.Count == 0) &&
            (!showInfra || list6.Count == 0) &&
            (!showUnits || list7.Count == 0) &&
            (!showProjects || list8.Count == 0) &&
            filteredLocked.Count == 0)
        {
            stringBuilder.AppendLine($"- No selectable items in category `{cat}` right now (pass `targetId=\"{city2.SettlementGuid}:catalog\"` to inspect all buildable categories).");
        }
        string rendered = stringBuilder.ToString().TrimEnd();
        if (pageNumber >= 1)
            return PaginateCatalogText(rendered, city2.SettlementGuid, string.IsNullOrEmpty(cat) ? "catalog" : cat, compactMode: false, pageNumber, pageSize, highCapacity);
        return rendered;
    }

    /// <summary>
    /// Match 6 Patrol #27 (FB#33): Ultra-concise 1-line-per-item city build catalog (<c>targetId="&lt;cityId&gt;:compact"</c>
    /// or <c>"&lt;cityId&gt;:infra:compact"</c>) omitting historical flavor lore and verbose multi-line boilerplate while
    /// keeping 100% of human-UI mechanical numbers (name, DefinitionName, Ind cost, turns, Money buyout, EngineGain,
    /// concise mechanical effect, and valid hex count/top coords). Supports optional <c>:p1</c>/<c>:p2</c> paging.
    /// </summary>
    private static string FormatCompactSelectableBuildMenu(
        SettlementCompleteState city,
        EmpireCompleteHumanView view,
        int? maxSampleCoords,
        string? categoryFilter,
        int pageNumber,
        bool highCapacity,
        int? pageSize)
    {
        string cat = (categoryFilter ?? string.Empty).Trim().ToLowerInvariant();
        bool allCategories = string.IsNullOrEmpty(cat) || cat == "catalog";
        bool showShared = allCategories || cat == "projects";
        bool showDistricts = allCategories || cat == "districts";
        bool showInfra = allCategories || cat == "infra";
        bool showUnits = allCategories || cat == "units";
        bool showProjects = allCategories || cat == "projects";

        string cName = MapIdentity.Name(city.Name, $"City_{city.SettlementGuid}");
        decimal? indNet = ConstructionQueueTiming.ExactCityRate(city);
        var hexMap = LiveMapDatabase.BuildHexLookup(view);
        var terrSet = new HashSet<int>(city.AttachedTerritoryIndices ?? new List<int>());
        if (city.MainTerritoryIndex >= 0) terrSet.Add(city.MainTerritoryIndex);
        var ownedTerritories = view.Map.ExploredTerritories.Where(t => terrSet.Contains(t.TerritoryIndex)).ToList();
        var revealedForPlacement = LiveMapDatabase.BuildAppearedResourceSet(view);
        bool pollutionDisabled = IsPollutionDisabledInMatch(view);
        bool allowLegacyDb = !ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20);

        var avail = city.AvailableConstructions.Where(c => c.IsAvailable).ToList();
        var locked = city.AvailableConstructions.Where(c => !c.IsAvailable).ToList();
        var shared = avail.Where(IsSharedParticipation).ToList();
        var districts = avail.Where(RequiresMapHex).ToList();
        var infras = avail.Where(IsInfrastructureConstructible).ToList();
        var units = avail.Where(IsUnitConstructible).ToList();
        var projects = avail.Where(IsProjectOrRepeatableConstructible).ToList();

        var sb = new StringBuilder(2048);
        sb.AppendLine($"#### Compact Build Catalog for {cName} (`cityId={city.SettlementGuid}`, Ind=`{ConstructionQueueTiming.RateText(city)}/t`, Stab=`{CityReadings.Text(CityReadings.Stability(city))}%->{CityReadings.Text(CityReadings.Target(city))}%` [{ResolveCurrentPublicOrderState(city, view)}])");

        if (showShared && shared.Count > 0)
        {
            sb.AppendLine("- **Shared Projects** (`city_queue(cityId,op=\"shared\",item=ParticipationDefinitionName)`):");
            foreach (var s in shared)
            {
                var (realCost, realInv, siteTag) = ResolveRealSharedProjectProgress(view, s.DefinitionName);
                string etaTag = FormatSharedCatalogEtaTag(view, s.DefinitionName, realCost, realInv, indNet, verbose: false);
                sb.AppendLine($"  - {OfficialEnglishLocalization.FormatDefinitionLabel(s.LocalizedName, s.DefinitionName)}{siteTag} | `{ConstructionQueueTiming.Amount(realInv)}/{ConstructionQueueTiming.Amount(realCost)}` Ind ({etaTag}){CatalogQuote.ProjectPopulationQuote(view,city,s)}");
            }
        }
        if (showDistricts && districts.Count > 0)
        {
            var compactExistingByTile = (city.Districts ?? new List<DistrictCompleteState>())
                .Where(b => b != null && b.TileIndex >= 0 && string.Equals(b.DistrictType, "Extension", StringComparison.OrdinalIgnoreCase))
                .GroupBy(b => b.TileIndex)
                .ToDictionary(g => g.Key, g => g.First());
            sb.AppendLine($"- **Districts / Extractors / Wonders** (pass `x`,`y`; call `map_city(cityId=\"{city.SettlementGuid}\", previewItem=\"...\", compact=true)` for full Free + `ReplacesBuilt` hexes):");
            foreach (var d in districts)
            {
                var opts = LiveMapDatabase.ResolvePureEngineValidPlacementOptions(city, d, ownedTerritories, hexMap, view.Meta.WorldWidth, revealedForPlacement);
                bool live = d.ValidPlacementTileOrder is "EngineEvaluation" or "EngineFimsSorted";
                if(ExtractorPlacementCheck.AppendNotice(sb,city,d,view.Meta.WorldWidth) && opts.Count==0)continue;
                if (!live && opts.Count == 0 && !(d.ValidPlacementTiles != null && d.ValidPlacementTiles.Count > 0) && !CanOverbuildDistrictInMapCity(d))
                    continue;
                string t = ConstructionQueueTiming.CatalogTime(d, indNet);
                string? fx = FormatCatalogItemDescription(d.DefinitionName, 180, d.EffectLines, pollutionDisabled, allowLegacyDb);
                string fameTag = FormatDistrictBuildFameTag(view, d.DefinitionName, d.IsProvidingFameOnBuild);
                int? sampleCap = maxSampleCoords is int rawSample ? Math.Max(1, rawSample) : (int?)null;
                string moreCoords = sampleCap is int sc && opts.Count > sc
                    ? $", +{opts.Count - sc} more; use map_city(cityId=\"{city.SettlementGuid}\", previewItem=\"{d.DefinitionName}\")"
                    : string.Empty;
                IEnumerable<DistrictPlacementOptionDto> shownOpts = sampleCap is int optCap ? opts.Take(optCap) : opts;
                string coords = opts.Count > 0
                    ? string.Join(", ", shownOpts.Select(o =>
                    {
                        bool exact = LiveMapDatabase.HasUsableEngineBreakdown(o);
                        bool hasComp = !exact && LiveMapDatabase.HasSeatSafeComponentBreakdown(o);
                        string fims = exact
                            ? LiveMapDatabase.FormatFimsWithStability(o.SettlementGain)
                            : (hasComp ? LiveMapDatabase.FormatSeatSafeComponentBreakdown(o, compact: true) : LiveMapDatabase.FormatFimsCompact(o.RawTileFims));
                        bool hasExisting = compactExistingByTile.TryGetValue(o.TileIndex, out var exBuilt);
                        bool isReplace = hasExisting || !string.IsNullOrWhiteSpace(o.OverbuiltDistrictDefinitionName);
                        string replace = isReplace ? $"[{LiveMapDatabase.FormatOverbuildLossTag(o, exBuilt, pollutionDisabled)}]" : string.Empty;
                        return $"({o.Column},{o.Row}){replace}{(fims == "0" ? string.Empty : $"[{fims}]")}";
                    })) + moreCoords
                    : (live ? "no additional visible sites" : "use map_city");
                if (live && d.ValidPlacementTilesTruncated != true)
                {
                    int n = CountCatalogReplacesBuiltPlacements(opts, compactExistingByTile);
                    int freeN = opts.Count - n;
                    string overbuildSuffix = freeN == 0 && n > 0 ? " (overbuild-only)" : string.Empty;
                    coords = $"live visible · free {freeN}, ReplacesBuilt {n}{overbuildSuffix} | " + coords;
                }
                string hexSummary = FormatCompactCatalogHexCountSummary(d, opts, compactExistingByTile, live);
                string fxPart = string.IsNullOrWhiteSpace(fx) ? string.Empty : $" | {fx}";
                sb.AppendLine($"  - {OfficialEnglishLocalization.FormatDefinitionLabel(d.LocalizedName, d.DefinitionName)}{FormatCatalogConstraintBadges(d, fx)}{FormatTerraformationTag(d)} | `{ConstructionQueueTiming.CatalogCost(d)}` Ind (`{t}`t){fameTag}, Buy `{CatalogQuote.Money(d)}` | {hexSummary} [{coords}]{fxPart}{FormatAvailableConstructionLegalityTag(d,view)}{BuyoutLedger.FormatAvailableBuyoutExtras(d)}");
            }
        }
        if (showInfra && infras.Count > 0)
        {
            bool hasGains = infras.Any(x => x.ImmediateCityGainLines != null && x.ImmediateCityGainLines.Count > 0);
            sb.AppendLine("- **Infrastructures** (omit `x`,`y`):");
            foreach (var inf in infras)
            {
                string t = ConstructionQueueTiming.CatalogTime(inf, indNet);
                string gainTag = FormatImmediateCityGainsTag(inf.ImmediateCityGainLines, showNoGainWhenEmpty: inf.ImmediateCityGainsAvailable ?? hasGains, pollutionDisabled: pollutionDisabled);
                string? fx = FormatCatalogItemDescription(inf.DefinitionName, 240, inf.EffectLines, pollutionDisabled, allowLegacyDb);
                string fxPart = string.IsNullOrWhiteSpace(fx) ? string.Empty : $" — {fx}";
                sb.AppendLine($"  - {OfficialEnglishLocalization.FormatDefinitionLabel(inf.LocalizedName, inf.DefinitionName)}{FormatCatalogConstraintBadges(inf, fx)} | `{ConstructionQueueTiming.CatalogCost(inf)}` Ind (`{t}`t), Buy `{CatalogQuote.Money(inf)}`{gainTag}{fxPart}{FormatAvailableConstructionLegalityTag(inf,view)}{BuyoutLedger.FormatAvailableBuyoutExtras(inf)}");
            }
        }
        if (showUnits && units.Count > 0)
        {
            AirSpawnSiteIndex? unitSpawnIdx = null;
            sb.AppendLine("- **Units** (omit `x`,`y`):");
            foreach (var u in units)
            {
                string t = ConstructionQueueTiming.CatalogTime(u, indNet);
                sb.AppendLine($"  - {OfficialEnglishLocalization.FormatDefinitionLabel(u.LocalizedName, u.DefinitionName)}{FormatCatalogConstraintBadges(u)}{RecruitmentPopulation.Unit(view, city, u)} | `{ConstructionQueueTiming.CatalogCost(u)}` Ind (`{t}`t), Pop=`{ConstructionQueueTiming.PopulationCost(u)}`, Buy `{CatalogQuote.Money(u)}`{FormatCatalogSpawnReadinessTag(view, city, u, ref unitSpawnIdx)}{FormatAvailableConstructionLegalityTag(u,view)}{BuyoutLedger.FormatAvailableBuyoutExtras(u)}");
            }
        }
        if (showProjects && projects.Count > 0)
        {
            sb.AppendLine("- **Public Ceremonies / Projects** (`+0` Builder Star):");
            foreach (var p in projects)
            {
                string t = ConstructionQueueTiming.CatalogTime(p, indNet);
                string? fx = FormatCatalogItemDescription(p.DefinitionName, 180, p.EffectLines, pollutionDisabled, allowLegacyDb);
                string fxPart = string.IsNullOrWhiteSpace(fx) ? string.Empty : $" — {fx}";
                sb.AppendLine($"  - {OfficialEnglishLocalization.FormatDefinitionLabel(p.LocalizedName, p.DefinitionName)}{FormatCatalogConstraintBadges(p, fx)} | `{ConstructionQueueTiming.CatalogCost(p)}` Ind (`{t}`t){fxPart}");
            }
        }
        var filteredLocked = allCategories
            ? locked
            : locked.Where(l =>
                (showInfra && l.DefinitionName.StartsWith("Infrastructure_", StringComparison.OrdinalIgnoreCase)) ||
                (showDistricts && RequiresMapHex(l)) ||
                (showUnits && l.DefinitionName.Contains("Unit_", StringComparison.OrdinalIgnoreCase)) ||
                (showProjects && (IsSharedParticipation(l) || (!RequiresMapHex(l) && !l.DefinitionName.StartsWith("Infrastructure_", StringComparison.OrdinalIgnoreCase) && !l.DefinitionName.Contains("Unit_", StringComparison.OrdinalIgnoreCase))))).ToList();
        if (filteredLocked.Count > 0)
        {
            AirSpawnSiteIndex? lockedSpawnIdx = null;
            sb.AppendLine("- **Locked**"+BattleLockNote(city,filteredLocked));
            foreach (var l in filteredLocked)
            {
                sb.AppendLine($"  - {OfficialEnglishLocalization.FormatDefinitionLabel(l.LocalizedName, l.DefinitionName)}{FormatCatalogConstraintBadges(l)} [`{(string.IsNullOrWhiteSpace(l.FailureFlags) ? "Locked" : l.FailureFlags)}`]{FormatCatalogSpawnReadinessTag(view, city, l, ref lockedSpawnIdx)}");
                if (CatalogQuote.BuyoutOnly(l))sb.AppendLine("    "+CatalogQuote.Preview(view,l));
            }
        }

        string compactText = sb.ToString().TrimEnd();
        if (pageNumber >= 1)
            return PaginateCatalogText(compactText, city.SettlementGuid, string.IsNullOrEmpty(cat) ? "catalog" : cat, compactMode: true, pageNumber, pageSize, highCapacity);
        return compactText;
    }

    private static string BattleLockNote(SettlementCompleteState city, List<AvailableConstructionDto> locked) =>
        city.IsAbleToProduce && locked.Any(r=>r is {Category:"SettlementImprovement", IsPositionable:false,
            ProviderEmpireIndex:-1, IsSharedParticipation:false, FailureFlags:"ConstructionInsideBattle", FullFailureFlags:"ConstructionInsideBattle"})
            ? " — IsAbleToProduce=true does not override a battle lock on infrastructure." : "";

    private static string FormatCatalogSpawnReadinessTag(EmpireCompleteHumanView view, SettlementCompleteState city, AvailableConstructionDto row, ref AirSpawnSiteIndex? spawnIndex)
    {
        if (row == null || view?.Military == null) return string.Empty;
        string flags = !string.IsNullOrWhiteSpace(row.FullFailureFlags) && row.FullFailureFlags != "None" ? row.FullFailureFlags : (row.FailureFlags ?? string.Empty);
        bool isMissileRow = string.Equals(row.Category, "Missile", StringComparison.OrdinalIgnoreCase) ||
            (row.DefinitionName?.Contains("Missile", StringComparison.OrdinalIgnoreCase) == true) ||
            (row.DefinitionName?.Contains("NuclearWarhead", StringComparison.OrdinalIgnoreCase) == true);
        bool hasSpawnBlocker = !row.IsAvailable && (
            flags.Contains("NoMissileSpawnPointAvailable", StringComparison.OrdinalIgnoreCase) ||
            flags.Contains("SettlementSpawnLocationIsFull", StringComparison.OrdinalIgnoreCase) ||
            flags.Contains("NoAirSpawnPointAvailable", StringComparison.OrdinalIgnoreCase));
        if (!hasSpawnBlocker && !(row.IsAvailable && isMissileRow)) return string.Empty;
        var idx = spawnIndex ??= BuildAirSpawnSiteIndex(view);
        int width = view.Meta != null ? view.Meta.WorldWidth : 0;
        string Xy(int tile) => width > 0 && tile >= 0 ? $"({tile % width},{tile / width})" : $"tile={tile}";
        if (hasSpawnBlocker)
        {
            string hint = FormatSpawnPointBlockerHint(view, city, flags, Xy, idx, false, false, false);
            bool miss = flags.Contains("NoMissileSpawnPointAvailable", StringComparison.OrdinalIgnoreCase);
            bool hasSilo = miss && (city.Districts ?? new()).Any(d => d != null && d.TileIndex >= 0 && idx.ValidSiloTiles.Contains(d.TileIndex));
            string body = (miss && !hasSilo && !hint.Contains("0 silos in city", StringComparison.OrdinalIgnoreCase) ? "0 silos in city; " : string.Empty) + hint;
            return string.IsNullOrWhiteSpace(body) ? string.Empty : $" | Spawn: {body}";
        }
        var tiles = (city.Districts ?? new()).Where(d => d != null && d.TileIndex >= 0).Select(d => d.TileIndex)
            .Concat((city.UnitSpawnSlots ?? new()).Where(s => s != null && s.TileIndex >= 0).Select(s => s.TileIndex))
            .Concat((city.AvailableSpawns ?? new()).Where(sp => sp != null && sp.TileIndex >= 0).Select(sp => sp.TileIndex)).ToHashSet();
        int inCity = idx.ValidSiloTiles.Count(tiles.Contains);
        if (inCity <= 0) return string.Empty;
        int empty = idx.ValidSiloTiles.Count(t => tiles.Contains(t) && (!idx.OwnSquadronsByTile.TryGetValue(t, out var sqs) || sqs.Count == 0));
        return $" [silo-ready: {inCity} silo(s) in city, {empty} empty]";
    }

    private static string PaginateCatalogText(
        string catalogText,
        ulong cityGuid,
        string catToken,
        bool compactMode,
        int pageNumber,
        int? pageSize = null,
        bool highCapacity = false)
    {
        var lines = catalogText.Split('\n');
        string headerLine = lines.Length > 0 ? lines[0].TrimEnd('\r') : string.Empty;
        var itemLines = new List<(string SectionHeader, string RowLine)>();
        string currentSection = string.Empty;
        for (int i = 1; i < lines.Length; i++)
        {
            string ln = lines[i].TrimEnd('\r');
            if (string.IsNullOrWhiteSpace(ln)) continue;
            if (ln.StartsWith("- **", StringComparison.Ordinal))
            {
                currentSection = ln;
                continue;
            }
            if (ln.StartsWith("    - ", StringComparison.Ordinal) && itemLines.Count > 0)
            {
                var prev = itemLines[^1];
                itemLines[^1] = (prev.SectionHeader, prev.RowLine + "\n" + ln);
            }
            else
            {
                itemLines.Add((currentSection, ln));
            }
        }

        int totalItems = itemLines.Count;
        int effectivePageSize = ResolveCatalogPageSize(totalItems, pageSize, highCapacity);
        int totalPages = Math.Max(1, (int)Math.Ceiling(totalItems / (double)effectivePageSize));
        int clampedPage = Math.Clamp(pageNumber, 1, totalPages);
        int start = (clampedPage - 1) * effectivePageSize;
        int count = Math.Min(effectivePageSize, Math.Max(0, totalItems - start));
        string modeSuffix = compactMode ? ":compact" : string.Empty;
        string nextHint = clampedPage < totalPages
            ? $" — pass `targetId=\"{cityGuid}:{catToken}{modeSuffix}:p{clampedPage + 1}\"` for next page"
            : " (last page)";

        var sb = new StringBuilder(1024);
        if (!string.IsNullOrEmpty(headerLine)) sb.AppendLine(headerLine);
        sb.AppendLine($"- **Page {clampedPage}/{totalPages}** (showing items `{start + 1}..{start + count}` of `{totalItems}`{nextHint})");
        string emittedSection = string.Empty;
        for (int i = start; i < start + count; i++)
        {
            if (!string.IsNullOrEmpty(itemLines[i].SectionHeader) &&
                !string.Equals(itemLines[i].SectionHeader, emittedSection, StringComparison.Ordinal))
            {
                emittedSection = itemLines[i].SectionHeader;
                sb.AppendLine(emittedSection);
            }
            sb.AppendLine(itemLines[i].RowLine);
        }
        return sb.ToString().TrimEnd();
    }

    public static string FormatTechLockedCityExtractorsLine(SettlementCompleteState city, EmpireCompleteHumanView view)
    {
        if (city == null || view?.Map?.ExploredTerritories == null || view.Economy?.Resources == null)
        {
            return string.Empty;
        }
        HashSet<string> appeared = LiveMapDatabase.BuildAppearedResourceSet(view);
        HashSet<int> terrSet = new HashSet<int>(city.AttachedTerritoryIndices ?? new List<int>());
        if (city.MainTerritoryIndex >= 0)
        {
            terrSet.Add(city.MainTerritoryIndex);
        }
        if (terrSet.Count == 0)
        {
            return string.Empty;
        }
        HashSet<int> builtExtTiles = (from d in city.Districts ?? new List<DistrictCompleteState>()
            where string.Equals(d.DistrictType, "Extension", StringComparison.OrdinalIgnoreCase)
            select d.TileIndex).ToHashSet();
        Dictionary<string, EmpireResourceStateDto> dictionary = view.Economy.Resources.GroupBy<EmpireResourceStateDto, string>((EmpireResourceStateDto r) => OfficialEnglishLocalization.NormalizeInternalResourceId(r.Name), StringComparer.OrdinalIgnoreCase).ToDictionary<IGrouping<string, EmpireResourceStateDto>, string, EmpireResourceStateDto>((IGrouping<string, EmpireResourceStateDto> g) => g.Key, (IGrouping<string, EmpireResourceStateDto> g) => g.First(), StringComparer.OrdinalIgnoreCase);
        HashSet<string> hashSet = (city.AvailableConstructions ?? new List<AvailableConstructionDto>()).Select((AvailableConstructionDto c) => c.DefinitionName).ToHashSet<string>(StringComparer.OrdinalIgnoreCase);
        List<IGrouping<string, ResourceDepositDto>> list = (from d in view.Map.ExploredTerritories.Where((TerritoryCompleteState t) => terrSet.Contains(t.TerritoryIndex)).SelectMany((TerritoryCompleteState t) => LiveMapDatabase.CollectRevealedTerritoryDeposits(view, t, appeared))
            where LiveMapDatabase.UnextractedDeposit(view, d, builtExtTiles.Contains(d.TileIndex))
            select d).GroupBy<ResourceDepositDto, string>((ResourceDepositDto d) => OfficialEnglishLocalization.NormalizeInternalResourceId(d.ResourceName), StringComparer.OrdinalIgnoreCase).ToList();
        List<string> list2 = new List<string>();
        foreach (IGrouping<string, ResourceDepositDto> item in list)
        {
            string normRes = item.Key;
            if (!dictionary.TryGetValue(normRes, out var value) || value.IsExtractionUnlocked!=false || value.HaveGodAccess==true)
            {
                continue;
            }
            string text = ResolveExtractorDefinitionForTechLockedDeposit(city, view, value, normRes, item);
            if (hashSet.Contains(text))
            {
                continue;
            }
            string resTitle = OfficialEnglishLocalization.ResolveOfficialTitle(value.Name, value.LocalizedName) ?? normRes;
            string value2 = OfficialEnglishLocalization.ResolveOfficialTitle(text) ?? (normRes.StartsWith("Strategic", StringComparison.OrdinalIgnoreCase) ? (resTitle + " Extractor") : "Artisans Quarter");
            string value3 = "an unconfirmed extraction prerequisite";
            if (view.Technology?.AllTechnologies != null)
            {
                TechnologyNodeDto? technologyNodeDto = PlayerUnlockFacts.Extractor(view,text,value);
                if (technologyNodeDto != null)
                {
                    string value4 = OfficialEnglishLocalization.ResolveOfficialTitle(technologyNodeDto.DefinitionName, technologyNodeDto.LocalizedName) ?? technologyNodeDto.DefinitionName;
                    value3 = $"{value4} (`{technologyNodeDto.DefinitionName}`, Era {technologyNodeDto.EraIndex}, State=`{technologyNodeDto.State}`)";
                }
            }
            string value5 = string.Join(", ", item.Select((ResourceDepositDto d) => $"({d.Column},{d.Row})"));
            list2.Add($"{value2} (`{text}`) for {resTitle} x{item.Count()} @ {value5} [TechLocked —requires {value3}; check the city again after unlocking]");
        }
        if (list2.Count == 0)
        {
            return string.Empty;
        }
        return "- **Tech-Locked Resource Extractors (Revealed Deposits in This City)**: " + string.Join("; ", list2);
    }

    private static EmpireResourceStateDto? WondrousResource(string definition, EmpireCompleteHumanView? view)
    {
        if (string.IsNullOrWhiteSpace(definition) || view?.Economy?.Resources == null) return null;
        var rows = view.Economy.Resources.Where(r => ResourceLedger.Visible(view,r) && !r.IsStrategic &&
            !string.IsNullOrWhiteSpace(r.MapResourceName) && r.WondrousDefinitionName == definition).Take(2).ToList();
        return rows.Count == 1 ? rows[0] : null;
    }

    public static string FormatWondrousSupremacyLockNote(string wondrousDefName, EmpireCompleteHumanView? view)
    {
        var res = WondrousResource(wondrousDefName, view);
        if (res == null) return string.Empty;
        string threshold = ResourceLedger.Ratio(res) is decimal ratio ? $">={ratio*100m:G29}%" : "unknown share";
        string amount=ResourceLedger.Text(res.ProducedAccessCount);
        string required=ResourceLedger.Text(ResourceLedger.Required(view,res));
        string origin=ResourceLedger.WorldAccess(view,res) is int world
            ? $" ({threshold} of `{world}` world access units"+
                (ResourceLedger.NativeRequirement(view,res).HasValue?", native supremacy requirement":
                    res.SupremacyRequiredCount.HasValue?", archived":res.SupremacyConstructionMinimum.HasValue?", construction minimum":"")+")"
            : $" ({threshold}, world total unavailable)";
        return $" (Wondrous Luxury Manufactory requires Resource Supremacy: {threshold} of world access units of this Luxury via **OWN EXTRACTED / PRODUCED accesses ONLY** "+
            $"[`GetProducedResourceAccessCount` —foreign `trade_buy` licenses do **NOT** count toward Resource Supremacy]"+
            $" [OwnProduced=`{amount}` / Required=`{required}`{origin}, Your OwnExtracted=`{ResourceLedger.Text(res.ExtractedInOwnTerritories)}` vs TotalAccess=`{ResourceLedger.Total(res)}`, cancelling imports never unlocks Supremacy])"+TerritoryResourceNotice.Compare(view,res);
    }

    public static string FormatCityCompactBuildSummary(SettlementCompleteState city, EmpireCompleteHumanView view) =>
        FormatCityCompactBuildSummary(city, view, highCapacity: false, maxDistricts: null, maxInfras: null, maxUnits: null);

    public static string FormatCityCompactBuildSummary(
        SettlementCompleteState city,
        EmpireCompleteHumanView view,
        bool highCapacity,
        int? maxDistricts = null,
        int? maxInfras = null,
        int? maxUnits = null)
    {
        EmpireCompleteHumanView view2 = view;
        decimal? indNet = ConstructionQueueTiming.ExactCityRate(city);
        List<AvailableConstructionDto> source = city.AvailableConstructions.Where((AvailableConstructionDto c) => c.IsAvailable).ToList();
        Dictionary<int, HexTileCompleteState> hexMap = LiveMapDatabase.BuildHexLookup(view2);
        HashSet<int> terrSet = new HashSet<int>(city.AttachedTerritoryIndices);
        if (city.MainTerritoryIndex >= 0)
        {
            terrSet.Add(city.MainTerritoryIndex);
        }
        List<TerritoryCompleteState> ownedTerritories = view2.Map.ExploredTerritories.Where((TerritoryCompleteState t) => terrSet.Contains(t.TerritoryIndex)).ToList();
        var revealedForPlacement = LiveMapDatabase.BuildAppearedResourceSet(view2);
        bool pollutionDisabled = IsPollutionDisabledInMatch(view2);
        List<AvailableConstructionDto> list = source.Where(IsSharedParticipation).ToList();
        List<AvailableConstructionDto> list2 = new List<AvailableConstructionDto>();
        List<AvailableConstructionDto> districtsOverbuildOnly = new List<AvailableConstructionDto>();
        foreach (AvailableConstructionDto d in source.Where(RequiresMapHex))
        {
            if (LiveMapDatabase.ResolvePureEngineValidPlacementOptions(city, d, ownedTerritories, hexMap, view2.Meta.WorldWidth, revealedForPlacement).Count > 0)
            {
                list2.Add(d);
                continue;
            }
            bool flag = false;
            if (HumanTooltipCalculator.OnePerTerritory(d, view2) && terrSet.Count > 0)
            {
                HexTileCompleteState? value7;
                HexTileCompleteState? value6;
                HashSet<int> hashSet = (from bd in city.Districts
                    where bd.DefinitionName.Equals(d.DefinitionName, StringComparison.OrdinalIgnoreCase) && bd.TileIndex >= 0 && hexMap.TryGetValue(bd.TileIndex, out value7)
                    select hexMap[bd.TileIndex].TerritoryIndex).Concat(from q in city.ConstructionQueue
                    where q.DefinitionName.Equals(d.DefinitionName, StringComparison.OrdinalIgnoreCase) && q.TargetTileIndex >= 0 && hexMap.TryGetValue(q.TargetTileIndex, out value6)
                    select hexMap[q.TargetTileIndex].TerritoryIndex).ToHashSet();
                flag = terrSet.All(hashSet.Contains);
            }
            bool flag2 = (d.ValidPlacementTiles != null && d.ValidPlacementTiles.Count > 0) || CanOverbuildDistrictInMapCity(d);
            if (!flag && flag2 && !IsResourceExtractorConstructible(d))
            {
                districtsOverbuildOnly.Add(d);
            }
        }
        List<AvailableConstructionDto> list3 = list2.Concat(districtsOverbuildOnly).ToList();
        List<AvailableConstructionDto> list4 = source.Where(IsInfrastructureConstructible).ToList();
        List<AvailableConstructionDto> list5 = source.Where(IsUnitConstructible).ToList();
        string value = ((districtsOverbuildOnly.Count > 0) ? $"`{list3.Count}` Districts/Wonders (`{list2.Count}` w/ snapshot hexes, `{districtsOverbuildOnly.Count}` via `ReplacesBuilt` overbuild in `map_city`)" : $"`{list3.Count}` Districts/Wonders");
        StringBuilder stringBuilder = new StringBuilder(768);
        StringBuilder stringBuilder2 = stringBuilder;
        StringBuilder stringBuilder3 = stringBuilder2;
        StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(216, 6, stringBuilder2);
        handler.AppendLiteral("- **Selectable Build Summary** (");
        handler.AppendFormatted(value);
        handler.AppendLiteral(", `");
        handler.AppendFormatted(list4.Count);
        handler.AppendLiteral("` Infras, `");
        handler.AppendFormatted(list5.Count);
        handler.AppendLiteral("` Units");
        handler.AppendFormatted((list.Count > 0) ? $", `{list.Count}` Shared Wonder/Holy Site Participation(s)" : "");
        handler.AppendLiteral(" in catalog. Check unit restrictions before queueing. Call `view_panel(tab=\"cities\", targetId=\"");
        handler.AppendFormatted(city.SettlementGuid);
        handler.AppendLiteral("\")` for full catalog & descriptions, or `map_city(cityId=\"");
        handler.AppendFormatted(city.SettlementGuid);
        handler.AppendLiteral("\", previewItem=...)` for `(x,y)` placement yields):");
        stringBuilder3.AppendLine(ref handler);
        if (list.Count > 0)
        {
            stringBuilder.AppendLine("  - *Shared Wonder/Holy Site (`city_queue(cityId,op='shared',item=ParticipationDefinitionName)`)*: " + string.Join(", ", list.Select(delegate(AvailableConstructionDto sp)
            {
                (decimal? RealCost, decimal? RealInvested, string SiteCoordTag) tuple = ResolveRealSharedProjectProgress(view2, sp.DefinitionName);
                decimal? item = tuple.RealCost;
                decimal? item2 = tuple.RealInvested;
                string etaInline = FormatSharedCatalogEtaInline(view2, sp.DefinitionName, item, item2, indNet);
                string value5 = OfficialEnglishLocalization.ResolveOfficialTitle(sp.DefinitionName, sp.LocalizedName) ?? sp.DefinitionName;
                return $"{value5}(`{sp.DefinitionName}`, `{ConstructionQueueTiming.Amount(item2)}/{ConstructionQueueTiming.Amount(item)}` Ind, {etaInline})";
            })));
        }
        if (list3.Count > 0)
        {
            var prioritizedDistricts = list3.OrderByDescending(IsWondrousExtractorConstructible).ToList();
            int? dLimit = (maxDistricts is int md && md > 0) ? md : (highCapacity ? (int?)null : DefaultCompactDistrictSummaryLimit);
            var shownD = dLimit is int dCap ? prioritizedDistricts.Take(dCap) : prioritizedDistricts;
            stringBuilder.AppendLine($"  - *Districts/Extractors/Wonders*: {string.Join(", ", shownD.Select(FormatDistrictShort))}{(dLimit is int dShown && prioritizedDistricts.Count > dShown ? $", +{prioritizedDistricts.Count - dShown} more" : "")}");
        }
        if (list4.Count > 0)
        {
            int? iLimit = (maxInfras is int mi && mi > 0) ? mi : (highCapacity ? (int?)null : DefaultCompactInfraSummaryLimit);
            var shownI = iLimit is int iCap ? list4.Take(iCap) : list4;
            stringBuilder.AppendLine($"  - *Infrastructures*: {string.Join(", ", shownI.Select(FormatInfraShort))}{(iLimit is int iShown && list4.Count > iShown ? $", +{list4.Count - iShown} more" : "")}");
        }
        if (list5.Count > 0)
        {
            int? uLimit = (maxUnits is int mu && mu > 0) ? mu : (highCapacity ? (int?)null : DefaultCompactUnitSummaryLimit);
            var shownU = uLimit is int uCap ? list5.Take(uCap) : list5;
            stringBuilder.AppendLine($"  - *Units*: {string.Join(", ", shownU.Select(c=>FormatShort(c)+RecruitmentPopulation.Unit(view,city,c)))}{(uLimit is int uShown && list5.Count > uShown ? $", +{list5.Count - uShown} more" : "")}");
        }
        return stringBuilder.ToString().TrimEnd();
        string FormatInfraShort(AvailableConstructionDto c)
        {
            string value2 = ConstructionQueueTiming.CatalogTime(c, indNet);
            string value3 = OfficialEnglishLocalization.ResolveOfficialTitle(c.DefinitionName, c.LocalizedName) ?? c.DefinitionName;
            string compactGain = FormatCompactImmediateGains(c.ImmediateCityGainLines, pollutionDisabled);
            return string.IsNullOrEmpty(compactGain)
                ? $"{value3}(`{c.DefinitionName}`, `{value2}`t)"
                : $"{value3}(`{c.DefinitionName}`, `{value2}`t, {compactGain})";
        }
        string FormatDistrictShort(AvailableConstructionDto c)
        {
            string text = FormatShort(c);
            text += FormatDistrictBuildFameTag(view2, c.DefinitionName, c.IsProvidingFameOnBuild, compact: true);
            text += FormatCatalogConstraintBadges(c);
            text += FormatTerraformationTag(c);
            return districtsOverbuildOnly.Contains(c) ? (text + "[ReplacesBuilt via map_city]") : text;
        }
        string FormatShort(AvailableConstructionDto c)
        {
            string value2 = ConstructionQueueTiming.CatalogTime(c, indNet);
            string value3 = OfficialEnglishLocalization.ResolveOfficialTitle(c.DefinitionName, c.LocalizedName) ?? c.DefinitionName;
            return $"{value3}(`{c.DefinitionName}`, `{value2}`t)";
        }
    }

    public static bool CanOverbuildDistrictInMapCity(AvailableConstructionDto? d)
    {
        if (d == null || string.IsNullOrWhiteSpace(d.DefinitionName)) return false;
        if (d.ValidPlacementTileOrder is "EngineEvaluation" or "EngineFimsSorted")
            return d.ValidPlacementTiles != null && d.ValidPlacementTiles.Count > 0;
        if (d.IsPositionable == false) return false;
        // R18 A-11: prefer native CheckTilePrerequisite overbuild evaluation emitted as Overbuildable;
        // retain legacy name heuristics ONLY when Overbuildable == null (pre-R18 recordings).
        if (d.Overbuildable.HasValue) return d.Overbuildable.Value;
        if (d.ExtractResource == true && d.IsWondrous != true) return false;
        if (d.AllowsBoroughExtension == true)
            return !d.DefinitionName.Equals("Extension_Base_Reforestation", StringComparison.OrdinalIgnoreCase)
                && !IsResourceExtractorConstructible(d);
        return CanOverbuildDistrictInMapCity(d.DefinitionName);
    }

    public static bool CanOverbuildDistrictInMapCity(string? defName)
    {
        if (string.IsNullOrWhiteSpace(defName))
            return false;
        if (defName.Equals("Extension_Base_Reforestation", StringComparison.OrdinalIgnoreCase) || defName.StartsWith("Extension_Base_Luxury", StringComparison.OrdinalIgnoreCase) || defName.StartsWith("Extension_Base_Strategic", StringComparison.OrdinalIgnoreCase) || defName.Equals("Extension_Base_Harbour", StringComparison.OrdinalIgnoreCase) || defName.Equals("Extension_Base_Airport", StringComparison.OrdinalIgnoreCase) || defName.Equals("Extension_Base_TrainStation", StringComparison.OrdinalIgnoreCase) || defName.Equals("Extension_Base_MissileSilo", StringComparison.OrdinalIgnoreCase))
            return false;
        return defName.Equals("Extension_Base_Food", StringComparison.OrdinalIgnoreCase) || defName.Equals("Extension_Base_Industry", StringComparison.OrdinalIgnoreCase) || defName.Equals("Extension_Base_Money", StringComparison.OrdinalIgnoreCase) || defName.Equals("Extension_Base_Science", StringComparison.OrdinalIgnoreCase) || defName.Equals("Extension_Base_PublicOrder", StringComparison.OrdinalIgnoreCase) || defName.Equals("Extension_Base_Military", StringComparison.OrdinalIgnoreCase) || defName.Equals("Extension_Base_VillageCenter", StringComparison.OrdinalIgnoreCase) || defName.Equals("Extension_Base_NaturalReserve", StringComparison.OrdinalIgnoreCase) || defName.StartsWith("Extension_Era", StringComparison.OrdinalIgnoreCase) || defName.StartsWith("Extension_Wondrous_", StringComparison.OrdinalIgnoreCase);
    }

    private static readonly string[] CatalogMechanicalMarkers =
    {
        "Food", "Industry", "Money", "Science", "Influence", "Faith", "Stability", "Combat", "Strength",
        "Movement", "Population", "District", "Territory", "City", "Unit", "War Support", "Pollution",
        "Fame", "Specialist", "Slot", "Holy Site", "Luxury", "Strategic", "Wondrous", "Quarter",
        "Fortification", "Vision", "Range", "Stealth", "Veterancy", "XP", "Status_", "Grants ", "Unlocks ", "Allows ", "Creates "
    };

    private static bool IsMechanicalCatalogText(string text)
    {
        if (text.Any(char.IsDigit) || text.IndexOfAny(new[] { '+', '%' }) >= 0) return true;
        foreach (string marker in CatalogMechanicalMarkers)
            if (text.Contains(marker, StringComparison.Ordinal)) return true;
        return false;
    }

    public static string? FormatCatalogItemDescription(string? definitionName, int maxChars, IReadOnlyList<string>? liveEffectLines = null, bool pollutionDisabled = false, bool allowLegacyDb = true)
    {
        if (liveEffectLines != null && liveEffectLines.Count > 0)
        {
            var cleanedLines = new List<string>(liveEffectLines.Count);
            foreach (string rawLine in liveEffectLines)
            {
                if (OfficialEnglishLocalization.IsInternalBookkeepingFormulaLine(rawLine)) continue;
                string? stripped = StripFlavorLoreParenthetical(rawLine);
                if (pollutionDisabled) stripped = StripStandalonePollutionClauses(stripped);
                if (!string.IsNullOrWhiteSpace(stripped)) stripped = OfficialEnglishLocalization.CleanRedundantDistrictYieldEcho(stripped);
                if (!string.IsNullOrWhiteSpace(stripped) && IsMechanicalCatalogText(stripped) &&
                    !cleanedLines.Any(x => x.Equals(stripped, StringComparison.OrdinalIgnoreCase)))
                    cleanedLines.Add(stripped);
            }
            return cleanedLines.Count > 0 ? TruncateCatalogClausesCleanly(cleanedLines, maxChars) : null;
        }
        if (string.IsNullOrWhiteSpace(definitionName)) return null;
        string? raw = allowLegacyDb
            ? OfficialEnglishLocalization.ResolveOfficialDescription(definitionName, Math.Max(maxChars, 1000), includeFlavorLore: false)
            : OfficialEnglishLocalization.ResolveOfficialLocalizationText(definitionName, Math.Max(maxChars, 1000));
        string? cleaned = StripFlavorLoreParenthetical(raw);
        if (pollutionDisabled) cleaned = StripStandalonePollutionClauses(cleaned);
        if (string.IsNullOrWhiteSpace(cleaned) || !IsMechanicalCatalogText(cleaned)) return null;
        string cleanResult = TruncateSingleCatalogTextCleanly(cleaned, maxChars);
        return cleanResult.Length > 0 ? cleanResult : TruncateAtCleanBoundary(cleaned, maxChars);
    }

}
