using System.Globalization;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

/// <summary>
/// Read-only panels derived from this player's snapshot. The tool handler performs
/// optional text paging after filtering. Calculated durations are labeled as estimates.
/// </summary>
public static partial class EnginePanelInspector
{
    public static readonly string[] ViewPanelTabs =
    {
        "rules", "territories", "empire", "events", "notifications", "deeds", "trade",
        "religion", "civics", "research", "cultures", "economy", "cities", "wonders",
        "diplomacy", "minors", "messages", "military", "notes"
    };

    public static string SanitizePlayerText(string? text) => V065RenderFacts.SanitizeWithWarning(text);

    public static string InspectPanel(
        EmpireCompleteHumanView view,
        string? tabRaw,
        string? targetId,
        IReadOnlyDictionary<int, (int EraStarsCount, int EraStarsRequired)>? publicFameEraStars = null,
        string? runDirectory = null) =>
        InspectPanel(view, tabRaw, targetId, publicFameEraStars, runDirectory, matchRules: null, liveRules: null);

    public static string InspectPanel(
        EmpireCompleteHumanView view,
        string? tabRaw,
        string? targetId,
        IReadOnlyDictionary<int, (int EraStarsCount, int EraStarsRequired)>? publicFameEraStars,
        string? runDirectory,
        MatchRulesSnapshotDto? matchRules,
        EmpireLiveRulesDto? liveRules = null) =>
        InspectPanel(view, tabRaw, targetId, publicFameEraStars, runDirectory, matchRules, liveRules, highCapacity: false);

    public static string InspectPanel(
        EmpireCompleteHumanView view,
        string? tabRaw,
        string? targetId,
        IReadOnlyDictionary<int, (int EraStarsCount, int EraStarsRequired)>? publicFameEraStars,
        string? runDirectory,
        MatchRulesSnapshotDto? matchRules,
        EmpireLiveRulesDto? liveRules,
        bool highCapacity)
    {
        string tab = (tabRaw ?? "economy").Trim().ToLowerInvariant();
        string panel = tab switch
        {
            "religion" or "faith" or "tenets" => RenderReligionPanel(view, highCapacity),
            "civics" or "society" or "ideology" or "laws" => RenderCivicsPanel(view, targetId),
            "research" or "tech" or "technologies" or "science" when IsResearchTreeSelector(targetId) => RenderResearchTreeOffline(view, runDirectory),
            "research" or "tech" or "technologies" or "science" => highCapacity ? RenderResearchPanelForHighCap(view, targetId) : RenderResearchPanel(view, targetId),
            "cultures" or "era" or "evolution" => highCapacity ? RenderCulturesPanelForHighCap(view, targetId) : RenderCulturesPanel(view, targetId),
            "economy" or "resources" or "treasury" when IsResourceSelector(targetId) => ResourceDetail(view,targetId!).Detail,
            "economy" or "resources" or "treasury" => RenderEconomyPanel(view, liveRules, highCapacity: highCapacity),
            "cities" or "settlements" => RenderCitiesPanelWithHudLegend(view, targetId, matchRules, highCapacity),
            "wonders" or "projects" => RenderWondersPanel(view),
            "deeds" => RenderDeedsPanel(view),
            "territories" => RenderOwnedTerritories(view, targetId),
            "trade" when TradeResourceSelector(targetId) is string resource => ResourceDetail(view,resource).Detail,
            "trade" => RenderTradePanel(view, targetId),
            "events" => RenderEventChoices(view),
            "rules" => RenderCurrentRules(view, targetId, runDirectory),
            "notifications" => RenderNotificationsPanel(view, targetId),
            "empire" => RenderEmpirePanel(view),
            "diplomacy" => RenderDiplomacyPanel(view, targetId, publicFameEraStars),
            "minors" => FormatMinorsOnlyPanel(view),
            "messages" => DiplomaticMailbox.Render(view, targetId, prompt: false, reportPages: null, promptChars: null, pageSize: null, highCapacity: highCapacity),
            "military" or "armies" or "battles" => RenderMilitaryPanel(view, targetId, highCapacity: highCapacity),
            // Batch 3 (P4): full on-demand [L4] strategic notebook (all pinned milestones + chronicle entries).
            "notes" or "notebook" or "memory" => RenderStrategicNotebookPanel(view, runDirectory),
            _ => $"Unknown tab `{tabRaw}`. Valid tabs: {string.Join(", ", ViewPanelTabs.Select(t => $"`{t}`"))}." +
                 (tab == "battle" ? " Use tab='military' with targetId='battle:<battleGuid>'." : string.Empty)
        };
        return FinishPanel(view,panel);
    }

    private static string FinishPanel(EmpireCompleteHumanView view, string panel)
    {
        // v0.6.5 (P2 render guard): panel outputs get the same last-line l10n/sentinel fallback as [L2].
        if (view.UnavailableSections is { Count: > 0 })
            panel = $"**Unavailable this frame** {string.Join(", ", view.UnavailableSections)}. Affected values are unknown.\n" + panel;
        return V065RenderFacts.SanitizeWithWarning(panel);
    }

    /// <summary>
    /// Batch 3 (P3): the former static 2.5K Settlement HUD Legend that was embedded in every [L2.4] block now
    /// lives here (view_panel(cities) footer) and in `read_manual("02")` §7. The full untruncated legend body is
    /// the panel-side canonical text; the prompt keeps only a compact pointer.
    /// </summary>
    public static string FormatSettlementHudLegendPanelHeader()
    {
        return "- **Settlement HUD Legend (full human-UI parity — `read_manual(\"02\")` §7)**: " +
               "`PopCap` (`cap = total Workplace slots` across FIMS `MaxSlots`; over-cap if `Pop > PopCap`). " +
               "`GrowthStock` wraps at `GrowthLimit` (`+1` Pop) or `< 0` (`-1` Pop, over-cap first); `StockDelta = GrowthGain + GrowthLoss`. " +
               "`Workplaces`: per-worker yields are base before City `%`; over-cap citizens yield `0` specialist output; transfers require positive `delta` and explicit source/dest (both `job` and `toJob` are required). " +
               "`Queue ETAs` use rates or timers; `MoneyBuyout` is live remaining Money; `PopBuyout` permanently consumes citizens (over-cap first, overflow Ind refunded to Reserve).";
    }

    public static (string CityQuery, string SectionFilter, bool CompactMode, int PageNumber) ParseCitiesPanelTargetFilter(string? targetId)
    {
        if (string.IsNullOrWhiteSpace(targetId)) return (string.Empty, string.Empty, false, 0);
        string raw = targetId.Trim();
        // A JSON-quoted local name may itself contain ':' or be called "queue".
        // Treat the quoted part as data before parsing any panel suffix.
        string cityQuery = string.Empty;
        if (raw.StartsWith('"'))
        {
            int end=1;
            for (; end<raw.Length; end++)
            {
                if (raw[end]=='\\') { end++; continue; }
                if (raw[end]=='"') break;
            }
            if (end>=raw.Length) return (raw, string.Empty, false, 0);
            cityQuery=raw[..(end+1)];
            raw=raw[(end+1)..].Trim();
            if (raw.Length>0 && !raw.StartsWith(':')) return (targetId.Trim(), string.Empty, false, 0);
        }
        string[] tokens = raw.Split(':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string sectionFilter = string.Empty;
        bool compactMode = false;
        int pageNumber = 0;

        for (int i = 0; i < tokens.Length; i++)
        {
            string tok = tokens[i];
            string low = tok.ToLowerInvariant();
            if (low is "compact" or "brief" or "short")
            {
                compactMode = true;
                continue;
            }
            if (TryParsePageToken(low, out int parsedPage))
            {
                pageNumber = parsedPage;
                continue;
            }
            string asSec = NormalizeCitiesSectionFilter(low);
            if (!string.IsNullOrEmpty(asSec))
            {
                sectionFilter = asSec;
                continue;
            }
            if (string.IsNullOrEmpty(cityQuery))
                cityQuery = tok;
        }

        if ((compactMode || pageNumber > 0) && string.IsNullOrEmpty(sectionFilter))
            sectionFilter = "catalog";

        return (cityQuery, sectionFilter, compactMode, pageNumber);
    }

    private static bool TryParsePageToken(string lowerToken, out int page)
    {
        page = 0;
        if (lowerToken.Length >= 2 && lowerToken[0] == 'p' && int.TryParse(lowerToken[1..], out int p1) && p1 >= 1)
        {
            page = p1;
            return true;
        }
        if (lowerToken.StartsWith("page", StringComparison.Ordinal) &&
            lowerToken.Length > 4 &&
            int.TryParse(lowerToken[4..], out int p2) && p2 >= 1)
        {
            page = p2;
            return true;
        }
        return false;
    }

    private static string NormalizeCitiesSectionFilter(string? raw) =>
        (raw ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "catalog" or "build" or "menu" or "options" => "catalog",
            "queue" or "q" => "queue",
            "sites" => "sites",
            "actions" => "actions",
            "damage" => "damage",
            "buyout" or "buyouts" => "buyout",
            "workforce" or "workers" => "workforce",
            "infra" or "infrastructure" or "infrastructures" => "infra",
            "districts" or "district" or "quarters" or "extensions" => "districts",
            "units" or "unit" or "military" => "units",
            "projects" or "project" or "shared" or "ceremonies" => "projects",
            "overview" or "breakdowns" or "admin" or "yields" => "overview",
            _ => string.Empty
        };

    private static string RenderCitiesPanelWithHudLegend(EmpireCompleteHumanView view, string? targetId, MatchRulesSnapshotDto? matchRules = null, bool highCapacity = false)
    {
        if (BuyoutLedger.Selected(view,targetId) is string price)return price;
        var (cityQuery, sectionFilter, compactMode, pageNumber) = ParseCitiesPanelTargetFilter(targetId);
        bool isOutpostsOnly = string.Equals(cityQuery, "outposts", StringComparison.OrdinalIgnoreCase);
        var sb = new StringBuilder(string.IsNullOrEmpty(sectionFilter) && !isOutpostsOnly ? 16384 : 4096);
        string panel = RenderCitiesPanel(view, cityQuery, sectionFilter, compactMode, pageNumber, matchRules, highCapacity);
        if (panel.StartsWith("ERROR:", StringComparison.Ordinal)) return panel;
        sb.Append(panel);
        // Match 6 Patrol #25 (FB#28): Place the 2.5K Settlement HUD Legend AFTER city content (and omit on
        // narrow section filters like "815:catalog" / "815:infra" / "815:queue" / "815:compact", outposts-only
        // filters, or empty/missing-settlement responses) so the Legend never crowds out relevant settlement data.
        if (string.IsNullOrEmpty(sectionFilter) &&
            !compactMode &&
            !isOutpostsOnly &&
            view.Settlements.Any(s => string.Equals(s.Status, "City", StringComparison.OrdinalIgnoreCase)) &&
            !panel.Contains("No matching controlled settlement", StringComparison.OrdinalIgnoreCase))
        {
            sb.AppendLine();
            sb.AppendLine();
            sb.Append(FormatSettlementHudLegendPanelHeader());
        }
        return sb.ToString();
    }

    /// <summary>
    /// Batch 3 (P4): full [L4] strategic notebook for `view_panel(tab="notes")`. Loads the persisted notebook from
    /// the run memory directory when available (all 40 FIFO pins + all stored chronicle entries), else falls back
    /// to the Bridge scratchpad seed for the current turn. Read-only: never mutates the notebook.
    /// </summary>
    private static string RenderStrategicNotebookPanel(EmpireCompleteHumanView view, string? runDirectory) =>
        RenderBoundNotes(view,runDirectory);


    public static bool IsSharedParticipation(AvailableConstructionDto c)
    {
        return c.IsSharedParticipation ?? string.Equals(c.Category, "EmpireWideConstructionParticipation", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsConstructibleAction(AvailableConstructionDto c)
    {
        if (!string.IsNullOrWhiteSpace(c.Category))
            return string.Equals(c.Category, "ConstructibleAction", StringComparison.OrdinalIgnoreCase);
        return (c.DefinitionName ?? string.Empty).StartsWith("ConstructibleAction", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsInfrastructureConstructible(AvailableConstructionDto c)
    {
        if (!string.IsNullOrWhiteSpace(c.Category))
            return string.Equals(c.Category, "SettlementImprovement", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(c.Category, "Infrastructure", StringComparison.OrdinalIgnoreCase);
        return (c.DefinitionName ?? string.Empty).StartsWith("Infrastructure_", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsUnitConstructible(AvailableConstructionDto c)
    {
        if (!string.IsNullOrWhiteSpace(c.Category))
            return string.Equals(c.Category, "Unit", StringComparison.OrdinalIgnoreCase) ||
                   c.Category.Contains("Unit", StringComparison.OrdinalIgnoreCase);
        return (c.DefinitionName ?? string.Empty).Contains("Unit_", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsProjectOrRepeatableConstructible(AvailableConstructionDto c) =>
        !IsSharedParticipation(c) &&
        !RequiresMapHex(c) &&
        !IsInfrastructureConstructible(c) &&
        !IsUnitConstructible(c) &&
        !IsConstructibleAction(c);

    internal static EmpireWideConstructionDto? FindOwnActiveSharedProject(EmpireCompleteHumanView? view, string? defName)
    {
        if (view?.Meta == null || view.WondersAndProjects?.EmpireWideConstructions == null || string.IsNullOrWhiteSpace(defName))
            return null;
        var matches = view.WondersAndProjects.EmpireWideConstructions.Where(ew =>
            ew != null && ew.EmpireIndex == view.Meta.EmpireIndex && ew.Status is "InConstruction" or "Freezed" &&
            (ew.DefinitionName == defName || ew.ParticipationDefinitionName == defName))
            .Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    internal static void ReadNativeSharedProjectTiming(EmpireWideConstructionDto? ew, out bool isFrozen, out int? nativeRemainingTurns)
    {
        isFrozen = false;
        nativeRemainingTurns = null;
        if (ew == null) return;
        isFrozen = ew.IsFrozen == true ||
                   ew.RemainingTurns == -2 ||
                   string.Equals(ew.Status, "Freezed", StringComparison.OrdinalIgnoreCase) ||
                   ew.TimerState() is "Frozen";
        if (isFrozen) return;
        if (ew.RemainingTurns is >= 0 and < int.MaxValue)
            nativeRemainingTurns = ew.RemainingTurns;
        else if (ew.NumberOfRemainingProductionTurns is >= 0 and < int.MaxValue)
            nativeRemainingTurns = ew.NumberOfRemainingProductionTurns;
    }

    public static (decimal? RealCost, decimal? RealInvested, string SiteCoordTag) ResolveRealSharedProjectProgress(
        EmpireCompleteHumanView view,
        string defName)
    {
        var (rc, ri, coord, _, _) = ResolveSharedProjectPooledProgress(view, defName);
        return (rc, ri, coord);
    }

    /// <summary>
    /// Resolves project totals and the reported or verified active production rate.
    /// </summary>
    public static (decimal? RealCost, decimal? RealInvested, string SiteCoordTag, decimal? PooledActiveInd, int ActiveCityCount) ResolveSharedProjectPooledProgress(
        EmpireCompleteHumanView view,
        string defName)
    {
        var match = FindOwnActiveSharedProject(view, defName);
        if (match == null)
            return (null, null, string.Empty, null, -1);
        int wW = view.Meta.WorldWidth;
        string coord = wW > 0 && match.TileIndex >= 0 ? $" @ ({match.TileIndex % wW},{match.TileIndex / wW})" : string.Empty;
        string partDef = match.ParticipationDefinitionName;

        // A rounded progress ratio cannot recover invested production.
        var cost = ConstructionDuration.ProjectCost(match);
        var invested = ConstructionDuration.ProjectInvestment(match);

        if(SharedProjectFunding.HasMembership(view,match)){
            var source=SharedProjectFunding.Read(view,match);
            return (cost,invested,coord,source.Rate,source.Count);
        }
        decimal? pooledInd = null; int activeCount = 0; // Legacy queue projection.
        if (view.Settlements != null)
        {
            foreach (var c in view.Settlements)
            {
                if (!c.Status.Equals("City", StringComparison.OrdinalIgnoreCase) || c.ConstructionQueue == null || c.ConstructionQueue.Count == 0)
                    continue;
                var head = c.ConstructionQueue.FirstOrDefault(q => q.QueueIndex == 0);
                if (head != null && !string.IsNullOrWhiteSpace(partDef) && head.DefinitionName == partDef)
                {
                    if (ConstructionQueueTiming.ExactCityRate(c) is decimal cityRate)
                        pooledInd = pooledInd is decimal acc ? acc + cityRate : cityRate;
                    activeCount++;
                }
            }
        }
        if (ConstructionDuration.ObservedAmount(match.ProductionGainPerTurnExact, match.ProductionGainPerTurn) is decimal rate)
            pooledInd = rate;
        else if (activeCount == 0) pooledInd = null;
        // A city can remain listed even after the project moves behind another row.
        return (cost, invested, coord, pooledInd, activeCount);
    }

    public static bool RequiresMapHex(AvailableConstructionDto c)
    {
        if (c.IsPositionable.HasValue) return c.IsPositionable.Value;
        if (IsSharedParticipation(c)) return false;
        if (c.IsArtificialWonder == true) return true;

        if (!string.IsNullOrWhiteSpace(c.Category))
        {
            string cat = c.Category.Trim();
            if (cat.Equals("SettlementImprovement", StringComparison.OrdinalIgnoreCase) ||
                cat.Equals("Infrastructure", StringComparison.OrdinalIgnoreCase) ||
                cat.Equals("Repeatable", StringComparison.OrdinalIgnoreCase) ||
                cat.Equals("ConstructibleAction", StringComparison.OrdinalIgnoreCase) ||
                cat.Equals("EmpireWideConstructionParticipation", StringComparison.OrdinalIgnoreCase) ||
                cat.Equals("SettlementEvolution", StringComparison.OrdinalIgnoreCase) ||
                cat.Equals("RaiseArmy", StringComparison.OrdinalIgnoreCase) ||
                cat.Contains("Unit", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            if (cat.Equals("ExtensionDistrict", StringComparison.OrdinalIgnoreCase) ||
                cat.Equals("ExploitationDistrict", StringComparison.OrdinalIgnoreCase) ||
                cat.Equals("Extension", StringComparison.OrdinalIgnoreCase) ||
                cat.Equals("ArtificialWonder", StringComparison.OrdinalIgnoreCase) ||
                cat.Equals("HolySite", StringComparison.OrdinalIgnoreCase) ||
                cat.Equals("Consulate", StringComparison.OrdinalIgnoreCase) ||
                cat.Equals("RuinDistrict", StringComparison.OrdinalIgnoreCase) ||
                cat.Equals("Terraformation", StringComparison.OrdinalIgnoreCase) ||
                cat.Contains("District", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            return c.ValidPlacementTiles != null && c.ValidPlacementTiles.Count > 0;
        }

        // Legacy (<0.6.17) fallback ONLY when native Category and IsPositionable are absent.
        string def = c.DefinitionName ?? string.Empty;
        if (def.StartsWith("Infrastructure_", StringComparison.OrdinalIgnoreCase) ||
            def.Contains("Unit_", StringComparison.OrdinalIgnoreCase) ||
            def.StartsWith("Repeatable_", StringComparison.OrdinalIgnoreCase) ||
            def.StartsWith("ConstructibleAction", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return (c.ValidPlacementTiles != null && c.ValidPlacementTiles.Count > 0) ||
               def.StartsWith("Extension_", StringComparison.OrdinalIgnoreCase) ||
               def.StartsWith("SharedProject_", StringComparison.OrdinalIgnoreCase);
    }


    public static string FormatGrowthStock(float stock, float limit)
    {
        string limitStr = limit > 0f ? $"{limit:0.####}" : "?";
        return $"{stock:0.####}/{limitStr}";
    }

    // Thresholds are for explanations and legacy snapshots. The current status
    // and crisis flag are separate engine readings and can change independently.
    internal static bool HasPublicOrderThresholds(EmpireCompleteHumanView? view) =>
        view?.Economy is { } e && e.PublicOrderCrisisThreshold >= 0 &&
        e.PublicOrderEcstaticThreshold > e.PublicOrderCrisisThreshold && float.IsFinite(e.PublicOrderEcstaticThreshold.Value);

    internal static float? CrisisThreshold(EmpireCompleteHumanView? view) =>
        HasPublicOrderThresholds(view) ? view!.Economy.PublicOrderCrisisThreshold : null;

    internal static string OrderThresholdText(EmpireCompleteHumanView view)
        => HasPublicOrderThresholds(view)
            ? $"Unrest <= {view.Economy.PublicOrderCrisisThreshold:0.###}%, Jubilation > {view.Economy.PublicOrderEcstaticThreshold:0.###}%"
            : "Public order thresholds unknown";

    public static string ResolvePublicOrderBand(float stabilityValue, EmpireCompleteHumanView? view)
    {
        if (!float.IsFinite(stabilityValue) || CrisisThreshold(view) is not float crisis) return "Unknown";
        if (view!.Economy.PublicOrderEcstaticThreshold is not float ecstatic)return "Unknown";
        if (stabilityValue <= crisis) return "Unrest";
        if (stabilityValue > ecstatic) return "Jubilation";
        return "Contentment";
    }

    public static string ResolveCurrentPublicOrderState(SettlementCompleteState s, EmpireCompleteHumanView? view)
        => !string.IsNullOrWhiteSpace(s.CurrentPublicOrderState) ? s.CurrentPublicOrderState :
           !string.IsNullOrWhiteSpace(s.PublicOrderEffectDefinitionName) ? s.PublicOrderEffectDefinitionName :
           string.IsNullOrEmpty(view?.Meta?.BridgeVersion) && s.StabilityCurrent is float now ? ResolvePublicOrderBand(now, view) : "Unknown";

    public static string ResolveTargetPublicOrderState(SettlementCompleteState s, EmpireCompleteHumanView? view)
        => !string.IsNullOrWhiteSpace(s.TargetPublicOrderState) ? s.TargetPublicOrderState :
           string.IsNullOrEmpty(view?.Meta?.BridgeVersion) && s.StabilityTarget is float target ? ResolvePublicOrderBand(target, view) : "Unknown";

    public static bool IsSettlementInUnrest(SettlementCompleteState s, EmpireCompleteHumanView? view)
        => s.IsInCrisis ?? string.Equals(ResolveCurrentPublicOrderState(s, view), "Unrest", StringComparison.OrdinalIgnoreCase);

    public static bool IsStatusCurrentlyActive(ActiveStatusDto? st)
    {
        if (st == null || string.IsNullOrWhiteSpace(st.DefinitionName))
            return false;
        if (!string.IsNullOrWhiteSpace(st.State) &&
            (st.State.Equals("TimedOut", StringComparison.OrdinalIgnoreCase) ||
             st.State.Equals("Expired", StringComparison.OrdinalIgnoreCase) ||
             st.State.Equals("Ended", StringComparison.OrdinalIgnoreCase) ||
             st.State.Equals("Inactive", StringComparison.OrdinalIgnoreCase) ||
             st.State.Equals("Finished", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }
        if (st.InitialDuration > 0 && st.RemainingTurns <= 0)
            return false;
        return true;
    }

    public static string FormatActiveStatusesLine(SettlementCompleteState s)
    {
        if (s.ActiveStatuses == null || s.ActiveStatuses.Count == 0)
            return string.Empty;

        var active = s.ActiveStatuses.Where(IsStatusCurrentlyActive).ToList();
        if (active.Count == 0)
            return string.Empty;

        var parts = active.Select(st =>
        {
            string label = OfficialEnglishLocalization.FormatDefinitionLabel(st.LocalizedName, st.DefinitionName);
            bool sentinelOrOverflow = st.RemainingTurns == int.MaxValue || st.InitialDuration == int.MaxValue ||
                st.RemainingTurns < 0 || st.InitialDuration < 0 ||
                (st.TurnWhenApplied > 0 && st.InitialDuration > 0 && (long)st.TurnWhenApplied + st.InitialDuration > int.MaxValue);
            string applied = st.TurnWhenApplied > 0 ? $", applied T{st.TurnWhenApplied}" : string.Empty;
            string dur = sentinelOrOverflow
                ? $" (`{LateTelemetryInlineSummaries.FormatActiveStatusDuration(st)}`{applied})"
                : (st.RemainingTurns > 0
                    ? (st.InitialDuration > 0
                        ? (st.TurnWhenApplied > 0
                            ? $" (`{st.RemainingTurns}/{st.InitialDuration}`t left{applied}, expires T{(long)st.TurnWhenApplied + st.InitialDuration})"
                            : $" (`{st.RemainingTurns}/{st.InitialDuration}`t left)")
                        : $" (`{st.RemainingTurns}`t left{applied})")
                    : (applied.Length > 0 ? $" ({applied[2..]})" : string.Empty));
            string category=string.IsNullOrEmpty(st.CategoryName)?"":$" [{st.CategoryName}]";
            return $"{label}{dur}{category}";
        });
        return $"- **Active Settlement Statuses**: {string.Join("; ", parts)}";
    }

    /// <summary>
    /// Resolves the authoritative empire total population used by HUMANKIND's native ReligionManager
    /// (<c>MajorEmpire.SumOfPopulationAndUnits</c>). On Bridge &gt;= 0.6.20, fails closed to <c>null</c>
    /// (<c>unknown</c>) when the native field is absent rather than counting military list rows.
    /// Pre-0.6.20 recordings preserve legacy <c>TotalCitiesPopulation + TotalArmiesPopulation</c>.
    /// </summary>
    public static decimal? ResolveNativeTotalPopulation(EmpireCompleteHumanView? view)
    {
        if (view?.Economy == null || view.UnavailableSections?.Contains("Domain3.Economy") == true)
            return null;
        if (view.Economy.TotalPopulationAndUnitsExact is decimal nativePop && nativePop >= 0m)
            return nativePop;
        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20))
            return null;
        return (decimal)view.Economy.TotalCitiesPopulation + view.Economy.TotalArmiesPopulation;
    }

    public static decimal? ResolveNativeUnitsCount(EmpireCompleteHumanView? view)
    {
        if (view?.Economy == null || view.UnavailableSections?.Contains("Domain3.Economy") == true)
            return null;
        if (view.Economy.TotalUnitsCountExact is decimal nativeUnits && nativeUnits >= 0m)
            return nativeUnits;
        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20))
            return null;
        return ResolveLiveArmiesPopulation(view);
    }

    public static string FormatPopulationReading(decimal? value) =>
        value.HasValue ? value.Value.ToString("0.##########", CultureInfo.InvariantCulture) : "unknown";

    /// <summary>
    /// Returns native standing unit count (<c>MajorEmpire.SumOfUnits</c>) when present.
    /// On Bridge &gt;= 0.6.20, never counts OwnArmies/OwnSquadrons list rows; pre-0.6.20 live views
    /// retain OwnArmies/OwnSquadrons counting and synthetic views preserve Economy.TotalArmiesPopulation.
    /// </summary>
    public static int ResolveLiveArmiesPopulation(EmpireCompleteHumanView? view) =>
        ResolveLiveArmiesPopulationOrUnknown(view) is int count ? count : 0;

    public static int? ResolveLiveArmiesPopulationOrUnknown(EmpireCompleteHumanView? view)
    {
        if (view == null || view.UnavailableSections?.Contains("Domain3.Economy") == true)
            return null;
        if (view.Economy?.TotalUnitsCountExact is decimal nativeUnits)
            return nativeUnits >= 0m && nativeUnits <= int.MaxValue ? (int)decimal.Truncate(nativeUnits) : (int?)null;
        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20))
            return view.Economy != null && view.Economy.TotalArmiesPopulation > 0 ? view.Economy.TotalArmiesPopulation : (int?)null;
        if (!string.IsNullOrWhiteSpace(view.Meta?.BridgeVersion))
        {
            if (view.Military == null) return null;
            int armyUnits = 0, sqUnits = 0;
            if (view.Military.OwnArmies != null)
                foreach (var a in view.Military.OwnArmies)
                {
                    if (a == null) continue;
                    if (a.Units == null) return null;
                    armyUnits += a.Units.Count;
                }
            if (view.Military.OwnSquadrons != null)
                foreach (var sq in view.Military.OwnSquadrons)
                {
                    if (sq == null) continue;
                    if (sq.Units == null) return null;
                    sqUnits += sq.Units.Count;
                }
            return armyUnits + sqUnits;
        }
        return view.Economy != null && view.Economy.TotalArmiesPopulation >= 0 ? view.Economy.TotalArmiesPopulation : (int?)null;
    }

    internal static int? FoodUnitCount(EmpireCompleteHumanView view) =>
        !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) ? ResolveLiveArmiesPopulationOrUnknown(view) :
        ResolveNativeUnitsCount(view) is decimal n && n<int.MaxValue && n==decimal.Truncate(n) ? (int)n : null;
    public static string FormatFoodReconciliationSuffix(SettlementCompleteState s, int totalArmiesPopulation) =>
        FormatMeasuredFoodSuffix(s,totalArmiesPopulation);
    internal static string FormatMeasuredFoodSuffix(SettlementCompleteState s, int? totalArmiesPopulation)
    {
        if (s == null) return string.Empty;
        var net = CityReadings.Growth(s);
        if (!net.HasValue || CityReadings.Food(s) is not decimal produced ||
            CityReadings.Consumption(s) is not decimal consumed) return string.Empty;
        decimal residual;
        try { residual = net.Value - (produced - Math.Abs(consumed)); }
        catch (OverflowException) { return string.Empty; }
        decimal? militaryVal = CityReadings.Value(s.LiveMeasures?.MilitaryConsumptionExact, s.LiveMeasures?.MilitaryConsumption);
        if (residual == 0m && !militaryVal.HasValue) return string.Empty;

        bool isCity = string.Equals(s.Status, "City", StringComparison.OrdinalIgnoreCase);

        if (militaryVal is decimal military)
        {
            decimal armyShare = -Math.Abs(military);
            decimal otherMods;
            try { otherMods = residual - armyShare; }
            catch (OverflowException) { return string.Empty; }
            var parts = new List<string>();
            if (armyShare < 0m)
                parts.Add($"ArmyFoodUpkeep=`{CityReadings.Signed(armyShare)}` (EmpireArmiesPop=`{totalArmiesPopulation?.ToString(CultureInfo.InvariantCulture) ?? "?"}`)");
            if (otherMods != 0m)
                parts.Add($"OtherFoodMods=`{CityReadings.Signed(otherMods)}`");
            if (parts.Count > 0) return ", " + string.Join(", ", parts);
            if (residual == 0m) return string.Empty;
        }

        if (isCity && residual < 0m && totalArmiesPopulation > 0)
        {
            return $", ArmyFoodUpkeepAndMods=`{CityReadings.Signed(residual)}` (EmpireArmiesPop=`{totalArmiesPopulation}`)";
        }

        return $", UnallocatedFoodMods=`{CityReadings.Signed(residual)}`";
    }

    private static void AppendPanelBreakdown(StringBuilder sb, string title, List<PropertyBreakdownLineDto>? lines)
    {
        if (lines == null || lines.Count == 0) return;
        sb.AppendLine($"- **{title} (Engine Native Modifiers)**: " + string.Join(", ", lines.Select(FormatNativeLine).Order(StringComparer.Ordinal)));
    }

    private static decimal? ModifierGain(PropertyBreakdownLineDto row) => CityReadings.Value(row.GainExact,row.Gain);

    // Display only. A real world reload can enumerate identical additive modifiers in
    // a different order. Keep every row and the engine's raw list untouched.
    private static string StableModifiers(IEnumerable<string> values) =>
        string.Join(", ",values.Order(StringComparer.Ordinal));

    private readonly struct CompactBreakdownItem
    {
        public readonly string Location;
        public readonly string Label;
        public readonly string OperationKey;
        public readonly string DisplayOperation;
        public readonly decimal? Gain;
        public readonly string Verbatim;
        public readonly bool AllowCollapse;

        public CompactBreakdownItem(
            string location,
            string label,
            string operationKey,
            string displayOperation,
            decimal? gain,
            string verbatim,
            bool allowCollapse)
        {
            Location = location;
            Label = label;
            OperationKey = operationKey;
            DisplayOperation = displayOperation;
            Gain = gain;
            Verbatim = verbatim;
            AllowCollapse = allowCollapse;
        }
    }

    public static string FormatCompactCityBreakdown(IReadOnlyList<PropertyBreakdownLineDto>? lines)
    {
        if (lines == null || lines.Count == 0) return string.Empty;
        var items = new List<CompactBreakdownItem>(lines.Count);
        foreach (var row in lines)
        {
            if (row == null) continue;
            string loc = row.TerritoryIndex is int t ? $"Terr#{t.ToString(CultureInfo.InvariantCulture)} " : string.Empty;
            string label = row.BaseValueCode.HasValue
                ? LateTelemetryInlineSummaries.CleanNativeMarkup(row.Label)
                : FormatBreakdownModifierLabel(row.Label);
            string opKey = row.Operation ?? string.Empty;
            string dispOp = string.IsNullOrEmpty(opKey) ? string.Empty : " [" + opKey + "]";
            items.Add(new CompactBreakdownItem(loc, label, opKey, dispOp, ModifierGain(row), FormatNativeLine(row), allowCollapse: true));
        }
        return FormatCompactBreakdownItems(items);
    }

    internal static void AppendCompactCityBreakdown(StringBuilder sb, string title, List<PropertyBreakdownLineDto>? lines)
    {
        string formatted = FormatCompactCityBreakdown(lines);
        if (formatted.Length == 0) return;
        sb.AppendLine($"- **{title} (Engine Native Modifiers)**: {formatted}");
    }

    private static string FormatCompactBreakdownItems(IReadOnlyList<CompactBreakdownItem> items)
    {
        if (items.Count == 0) return string.Empty;
        var entries = new List<string>(items.Count);
        var zeroItems = new List<CompactBreakdownItem>();
        var nonZeroGroups = new Dictionary<(string Loc, string Label, string OpKey, decimal Gain), List<CompactBreakdownItem>>();

        foreach (var item in items)
        {
            if (!item.AllowCollapse || !item.Gain.HasValue)
            {
                entries.Add(item.Verbatim);
                continue;
            }
            if (item.Gain.Value == 0m)
            {
                zeroItems.Add(item);
                continue;
            }
            var key = (item.Location, item.Label, item.OperationKey, item.Gain.Value);
            if (!nonZeroGroups.TryGetValue(key, out var bucket))
            {
                bucket = new List<CompactBreakdownItem>();
                nonZeroGroups[key] = bucket;
            }
            bucket.Add(item);
        }

        foreach (var kv in nonZeroGroups)
        {
            var group = kv.Value;
            if (group.Count < 3)
            {
                foreach (var it in group) entries.Add(it.Verbatim);
                continue;
            }
            decimal unit = kv.Key.Gain;
            decimal total;
            try { total = checked(unit * group.Count); }
            catch (OverflowException)
            {
                foreach (var it in group) entries.Add(it.Verbatim);
                continue;
            }
            var first = group[0];
            string prefix = $"{first.Location}{first.Label}{first.DisplayOperation}";
            string unitText = CityReadings.Text(unit, "+0.###;-0.###;0");
            string totalText = CityReadings.Text(total, "+0.###;-0.###;0");
            entries.Add($"{prefix} (x{group.Count.ToString(CultureInfo.InvariantCulture)} @ {unitText} = {totalText})");
        }

        if (zeroItems.Count < 3)
        {
            foreach (var z in zeroItems) entries.Add(z.Verbatim);
            return StableModifiers(entries);
        }

        var groupedZeros = zeroItems
            .GroupBy(z => $"{z.Location}{z.Label}{z.DisplayOperation}", StringComparer.Ordinal)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => g.Count() > 1 ? $"{g.Key} (x{g.Count().ToString(CultureInfo.InvariantCulture)})" : g.Key)
            .ToList();
        string zeroSummary = $"Zero-value modifiers ({zeroItems.Count.ToString(CultureInfo.InvariantCulture)}): {string.Join(", ", groupedZeros)}";
        if (entries.Count == 0) return zeroSummary;
        return StableModifiers(entries) + "; " + zeroSummary;
    }

    internal static string? ResolveQueueLocalizedName(SettlementCompleteState? city, QueuedConstructionDto? item)
    {
        if (item == null) return null;
        string def = item.DefinitionName?.Trim() ?? string.Empty;
        static bool IsUsable(string? loc, string defName)
        {
            if (string.IsNullOrWhiteSpace(loc)) return false;
            string trimmed = loc.Trim();
            if (trimmed.StartsWith("%", StringComparison.Ordinal)) return false;
            return string.IsNullOrEmpty(defName) || !string.Equals(trimmed, defName, StringComparison.OrdinalIgnoreCase);
        }
        if (IsUsable(item.LocalizedName, def)) return item.LocalizedName!.Trim();
        if (!string.IsNullOrEmpty(def) && city?.AvailableConstructions != null)
        {
            var match = city.AvailableConstructions.FirstOrDefault(c =>
                c != null && string.Equals(c.DefinitionName, def, StringComparison.OrdinalIgnoreCase) &&
                IsUsable(c.LocalizedName, def));
            if (match != null) return match.LocalizedName!.Trim();
        }
        return item.LocalizedName;
    }

    private static readonly string[] NonPollutionEffectMarkers =
    {
        "Food", "Industry", "Money", "Science", "Influence", "Faith", "Stability", "Combat", "Strength",
        "Movement", "Population", "Slot", "Specialist", "Fame", "Fortification", "Vision", "Range",
        "Stealth", "Veterancy", "XP", "War Support", "Resource", "Access", "Upkeep", "Cost", "Production", "Growth"
    };

    private static List<string> SplitTopLevel(string text, char separator)
    {
        var parts = new List<string>();
        int depth = 0, start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (ch == '(') depth++;
            else if (ch == ')' && depth > 0) depth--;
            else if (ch == separator && depth == 0)
            {
                parts.Add(text[start..i]);
                start = i + 1;
            }
        }
        parts.Add(text[start..]);
        return parts;
    }

    private static bool IsStandalonePollutionClause(string? clause)
    {
        if (string.IsNullOrWhiteSpace(clause) || !clause.Contains("Pollution", StringComparison.OrdinalIgnoreCase))
            return false;
        var noParens = new StringBuilder(clause.Length);
        int depth = 0;
        foreach (char ch in clause)
        {
            if (ch == '(') { depth++; continue; }
            if (ch == ')') { if (depth > 0) depth--; continue; }
            if (depth == 0) noParens.Append(ch);
        }
        string head = noParens.ToString();
        foreach (string prep in new[] { " on ", " per ", " for ", " from ", " in " })
        {
            int idx = head.IndexOf(prep, StringComparison.OrdinalIgnoreCase);
            if (idx > 0) head = head[..idx];
        }
        foreach (string marker in NonPollutionEffectMarkers)
            if (head.Contains(marker, StringComparison.OrdinalIgnoreCase))
                return false;
        return true;
    }

    internal static string? StripStandalonePollutionClauses(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || !text.Contains("Pollution", StringComparison.OrdinalIgnoreCase))
            return text;
        var keptSemi = new List<string>();
        foreach (string rawSemi in SplitTopLevel(text, ';'))
        {
            string semi = rawSemi.Trim();
            if (semi.Length == 0) continue;
            if (!semi.Contains("Pollution", StringComparison.OrdinalIgnoreCase))
            {
                keptSemi.Add(semi);
                continue;
            }
            var commaParts = SplitTopLevel(semi, ',');
            if (commaParts.Count > 1)
            {
                var keptComma = new List<string>(commaParts.Count);
                foreach (string rawComma in commaParts)
                {
                    string c = rawComma.Trim();
                    if (c.Length > 0 && !IsStandalonePollutionClause(c))
                        keptComma.Add(c);
                }
                if (keptComma.Count > 0)
                    keptSemi.Add(string.Join(", ", keptComma));
                continue;
            }
            if (!IsStandalonePollutionClause(semi))
                keptSemi.Add(semi);
        }
        return keptSemi.Count > 0 ? string.Join("; ", keptSemi) : null;
    }

    /// <summary>
    /// Enriches raw engine modifier keys in city/empire breakdowns with their official English title
    /// (e.g. `Public Fountain (Effect_Infrastructure_PublicOrder_Family02_01)`,
    /// `Incense Bonus (Effect_EmpireBonus_Exploitation_Resource21)`,
    /// `Ideology: Economy [Left Extreme] (Effect_EmpireBonus_Ideology_Economic_Left02)`) while keeping the raw key intact.
    /// </summary>
    public static string FormatBreakdownModifierLabel(string? rawLabel) =>
        OfficialEnglishLocalization.HumanizeBreakdownModifierLabel(rawLabel);

    /// <summary>
    /// Formats Empire Faith consistently across [L2.3], [L2.7], view_panel(economy), and view_panel(religion)
    /// using unmodified engine SumOfFaithInEmpire (matching FaithBreakdown). Sums LiveMeasures.SumOfFaithInSettlement
    /// when present (falling back to CityReadings.Faith only when LiveMeasures is absent) so territory belief strength
    /// never causes a false SettlementsSum contradiction, while the city fields are labeled separately from a sum of individual districts.
    /// </summary>
    public static string FormatEmpireFaithSummary(EmpireCompleteHumanView view)
    {
        var total = TreasuryReading.Amount(view?.Economy?.FaithTotal, view?.Economy?.FaithTotalExact);
        var cities = view?.Settlements;
        static decimal? SettlementFaith(SettlementCompleteState? c) =>
            c == null ? null :
            c.LiveMeasures != null
                ? CityReadings.Value(c.LiveMeasures.SumOfFaithInSettlementExact, c.LiveMeasures.SumOfFaithInSettlement)
                : CityReadings.Faith(c);
        bool hasLiveMeasures = cities is { Count: > 0 } && cities.Any(c => c?.LiveMeasures != null);
        decimal? subtotal = cities is { Count: > 0 } && cities.All(c => SettlementFaith(c).HasValue)
            ? cities.Sum(c => SettlementFaith(c)!.Value) : null;
        decimal? rawDistrictSum = hasLiveMeasures && cities is { Count: > 0 } && cities.All(c => c != null && CityReadings.Faith(c).HasValue)
            ? cities.Sum(c => CityReadings.Faith(c)!.Value) : null;
        string reported = total.HasValue ? $"`{TreasuryReading.Rate(total)}/t`" : "unknown";
        if (subtotal.HasValue && total.HasValue && subtotal.Value != total.Value)
        {
            string rawPart = rawDistrictSum.HasValue && rawDistrictSum.Value != total.Value && rawDistrictSum.Value != subtotal.Value
                ? $"; `SumOfCityFaithNetFromDistricts={TreasuryReading.Rate(rawDistrictSum)}/t` (city fields)"
                : string.Empty;
            return reported + $" (Engine `SumOfFaithInEmpire`; `SettlementsSum={TreasuryReading.Rate(subtotal)}/t`{rawPart})";
        }
        if (rawDistrictSum.HasValue && total.HasValue && rawDistrictSum.Value != total.Value)
            return reported + $" (`SumOfCityFaithNetFromDistricts={TreasuryReading.Rate(rawDistrictSum)}/t` from city fields)";
        return reported;
    }
}
