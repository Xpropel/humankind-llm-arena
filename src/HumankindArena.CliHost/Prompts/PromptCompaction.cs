using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

/// <summary>
/// Batch 3 (P2/P7) compact prompt renderers shared by the [L2.4] and [L2.9] section builders.
/// Every helper is a pure function of the already-extracted human view:
///  - identical input =&gt; identical text (no time/random/state; four-empire fairness),
///  - all engine counts/costs/states stay exact (nothing is estimated; missing data stays hidden),
///  - the full detail remains one tool call away in the corresponding panel (`view_panel`, `map_city`,
///    `map_atlas`, `map_hex`), so nothing is deleted from the game model.
/// </summary>
public static partial class TurnPromptAssembler
{
    /// <summary>
    /// Deterministic Top-N-per-category build menu used when the natural compact summary exceeds
    /// <see cref="PromptBudget.MaxBuildMenuCharsPerCity"/>. Keeps exact engine availability counts and exact
    /// per-item production costs/turns; the full catalog &amp; placement previews stay in the panel/map lenses.
    /// </summary>
    private static string BuildCompactSettlementBuildMenu(SettlementCompleteState city, EmpireCompleteHumanView view)
        => BuildCompactSettlementBuildMenuForPolicy(city, view, PromptBudgetPolicy.Legacy80K);

    private static string BuildCompactSettlementBuildMenuForPolicy(SettlementCompleteState city, EmpireCompleteHumanView view, PromptBudgetPolicy? policy)
    {
        decimal? indNet = ConstructionQueueTiming.ExactCityRate(city);
        var available = (city.AvailableConstructions ?? new List<AvailableConstructionDto>())
            .Where(c => c != null && c.IsAvailable)
            .ToList();

        var shared = available.Where(EnginePanelInspector.IsSharedParticipation).ToList();
        var districts = available.Where(c => !EnginePanelInspector.IsSharedParticipation(c) && EnginePanelInspector.RequiresMapHex(c)).ToList();
        var infras = available.Where(EnginePanelInspector.IsInfrastructureConstructible).ToList();
        var units = available.Where(EnginePanelInspector.IsUnitConstructible).ToList();
        var projects = available.Where(EnginePanelInspector.IsProjectOrRepeatableConstructible).ToList();

        var sb = new StringBuilder(768);
        sb.Append($"- **Selectable Build Summary** (`{districts.Count}` Districts/Wonders, `{infras.Count}` Infras, `{units.Count}` Units");
        if (projects.Count > 0)
            sb.Append($", `{projects.Count}` Projects/Ceremonies");
        if (shared.Count > 0)
            sb.Append($", `{shared.Count}` Shared Wonder/Holy Site Participation(s)");
        sb.Append($" available — full catalog & descriptions: `view_panel(tab=\"cities\", targetId=\"{city.SettlementGuid}\")`; placement `(x,y)` yields: `map_city(cityId=\"{city.SettlementGuid}\", previewItem=...)`):");
        sb.AppendLine();

        string CompactItem(AvailableConstructionDto c)
        {
            string label = OfficialEnglishLocalization.ResolveOfficialTitle(c.DefinitionName, c.LocalizedName) ?? c.DefinitionName;
            string turns = ConstructionQueueTiming.CatalogTime(c, indNet);
            return $"{label}(`{c.DefinitionName}`, `{turns}`t)";
        }

        var (maxDistricts, maxInfras, maxUnits, maxProjects) = (policy ?? PromptBudgetPolicy.Legacy80K).ResolveCompactBuildMenuLimits();
        if (districts.Count > 0)
        {
            sb.Append("  - *Districts/Extractors/Wonders*: ");
            sb.Append(string.Join(", ", districts.Take(maxDistricts).Select(CompactItem)));
            if (districts.Count > maxDistricts) sb.Append($", +{districts.Count - maxDistricts} more");
            sb.AppendLine();
        }
        if (infras.Count > 0)
        {
            sb.Append("  - *Infrastructures*: ");
            sb.Append(string.Join(", ", infras.Take(maxInfras).Select(CompactItem)));
            if (infras.Count > maxInfras) sb.Append($", +{infras.Count - maxInfras} more");
            sb.AppendLine();
        }
        if (units.Count > 0)
        {
            sb.Append("  - *Units*: ");
            sb.Append(string.Join(", ", units.Take(maxUnits).Select(CompactItem)));
            if (units.Count > maxUnits) sb.Append($", +{units.Count - maxUnits} more");
            sb.AppendLine();
        }
        if (projects.Count > 0)
        {
            sb.Append("  - *Projects/Ceremonies*: ");
            sb.Append(string.Join(", ", projects.Take(maxProjects).Select(CompactItem)));
            if (projects.Count > maxProjects) sb.Append($", +{projects.Count - maxProjects} more");
            sb.AppendLine();
        }
        if (shared.Count > 0)
        {
            sb.AppendLine($"  - *Shared Wonder/Holy Site participation*: `{shared.Count}` available via `city_queue(cityId=\"{city.SettlementGuid}\", op=\"shared\", item=...)`");
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>Deterministic word-boundary truncation used by the compact prose renderers.</summary>
    internal static string TruncateAtWordBoundary(string? text, int maxChars)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        string trimmed = text.Trim();
        if (trimmed.Length <= maxChars) return trimmed;
        int cut = Math.Max(1, maxChars);
        while (cut > 0 && !char.IsWhiteSpace(trimmed[cut - 1]))
            cut--;
        if (cut <= 0) cut = maxChars;
        return trimmed[..cut].TrimEnd(' ', ',', ';', '.', '/', '|', '-');
    }

    /// <summary>
    /// [L2.9] deduplicated spatial orientation summary: map geometry, visibility/stealth coverage, known
    /// territory counts, curiosity count, and map-lens pointers. Per-settlement coordinates live in [L2.4]
    /// and own/visible-foreign army rosters (including MP/Locked/GoTo) render immediately below in [L2.9].
    /// </summary>
    public static string BuildCompactSpatialIndexForPrompt(EmpireCompleteHumanView view, int? visibleForeignShown = null) =>
        BuildCompactSpatialIndexForPrompt(view, visibleForeignShown, defaultMaxShown: 12);

    public static string BuildCompactSpatialIndexForPrompt(EmpireCompleteHumanView view, int? visibleForeignShown, int defaultMaxShown)
    {
        var m = view.Meta;
        int total = Math.Max(1, m.WorldWidth * m.WorldHeight);
        float pct = view.Map.ExploredTileCount * 100f / total;
        var sb = new StringBuilder(512);

        string detectedHeader = view.Map.DetectedTileCount is int det && det >= 0 ? $" | StealthDetected={det} explored tiles with detection coverage (may overlap live vision)" : string.Empty;
        sb.AppendLine($"### Spatial Orientation Index (Map `{m.WorldWidth}x{m.WorldHeight}`, x:`0..{m.WorldWidth - 1}` East↔West Wrap=`{m.WorldWrap}`, y:`0..{m.WorldHeight - 1}` South..North | Explored `{view.Map.ExploredTileCount}/{total}` `{pct:F1}%`, LiveVisible `{view.Map.VisibleTileCount}`{detectedHeader})");

        var landTerrs = MapIdentity.ExploredLand(view);
        int unclaimedCnt = landTerrs.Count(MapIdentity.Unclaimed);
        int preClaimedCnt = landTerrs.Count(t => string.Equals(t.SettlementStatus, "BeingSettled", StringComparison.OrdinalIgnoreCase));
        int foreignClaimedCnt = landTerrs.Count(t => t.OwnerEmpireIndex >= 0 && t.OwnerEmpireIndex != m.EmpireIndex);
        int unknownOwnerCnt = landTerrs.Count(t => !(t.OwnerEmpireIndex >= 0) && !MapIdentity.Unclaimed(t));
        var actionableCuriosities = LiveMapDatabase.GetActionableVisibleCuriosities(view);
        bool foreignCountUnknown = view.Military.VisibleForeignArmies.Count == 0 &&
            (view.Military.VisibleForeignArmiesTotalCount < 0 || view.Military.VisibleForeignArmyCount < 0);
        int totalForeign = foreignCountUnknown
            ? 0
            : Math.Max(view.Military.VisibleForeignArmies.Count,
                V065RenderFacts.ResolveTotalCount(view.Military.VisibleForeignArmiesTotalCount, view.Military.VisibleForeignArmies.Count));
        string foreignMore;
        if (foreignCountUnknown)
        {
            foreignMore = string.Empty;
        }
        else if (visibleForeignShown.HasValue)
        {
            int shown = Math.Clamp(visibleForeignShown.Value, 0, totalForeign);
            int omitted = Math.Max(0, totalForeign - shown);
            foreignMore = omitted > 0
                ? $" (+{omitted} more in `view_panel(tab=\"military\")`)"
                : string.Empty;
        }
        else
        {
            int fallbackCap = Math.Max(0, defaultMaxShown);
            foreignMore = view.Military.VisibleForeignArmies.Count > fallbackCap
                ? $" (+{view.Military.VisibleForeignArmies.Count - fallbackCap} more in `view_panel(tab=\"military\")`)"
                : string.Empty;
        }
        string visibleForeignLabel = foreignCountUnknown ? "unknown" : totalForeign.ToString();
        sb.AppendLine($"- **Known Map Summary**: Explored Land Territories=`{landTerrs.Count}` (Unclaimed=`{unclaimedCnt}`, PreClaimed/Settling=`{preClaimedCnt}`, Foreign/Minor=`{foreignClaimedCnt}`, Owner unknown=`{unknownOwnerCnt}`) | Fog/Visible Curiosities=`{actionableCuriosities.Count}` | Settlements=`{view.Settlements.Count}` (in `[L2.4]`), OwnArmies=`{view.Military.OwnArmies.Count}`, VisibleForeign=`{visibleForeignLabel}`{foreignMore} (rosters below) — lenses: `map_atlas`, `map_city`, `map_hex`, `map_pins`, `map_route`.");

        return sb.ToString().TrimEnd();
    }

    // No failure flag does not establish that another copy is affordable.
    private static string TradeOfferTerms(EmpireCompleteHumanView view,int peer,TradePartnerStateDto link,TradedResourceOfferDto o)
    {
        bool buyFlagBlocked = o.AffordableCount > 0 &&
            !string.IsNullOrWhiteSpace(o.IncreaseTradeFailures) &&
            !string.Equals(o.IncreaseTradeFailures.Trim(), "None", StringComparison.OrdinalIgnoreCase);
        return $"BuyFlags={o.IncreaseTradeFailures ?? "unknown"}, Affordable={o.AffordableCount}" +
            (buyFlagBlocked ? " (blocked by BuyFlags)" : EnginePanelInspector.ZeroSetupNote(view,peer,link,o)) +
            (o.PurchasedCount > 0 ? $", CancelFlags={o.DecreaseTradeFailures ?? "unknown"}" : "");
    }

    private static string TradeReceiptSummary(TradedResourceOfferDto o)
    {
        if (o.SharedDelivery() is ExchangeDeliveryReading shared)
            return $", Shared={shared.Delivered}/{shared.Expected}" + EnginePanelInspector.LicenseSourceFlags(o);
        if (o.PurchasedCount <= 0) return "";
        return o.Received() is int got
            ? $", Received={got}" + EnginePanelInspector.LicenseSourceFlags(o)
            : ", Received=unknown";
    }

    // Match the partner-level field in both diplomacy panels. A disabled link may have no forecast.
    private static string OpeningTradeLegend(EmpireCompleteHumanView view, bool compact)
    {
        if (!ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 16))
            return compact
                ? " | _OneTimePrice=instant per-copy fee; CurrentUpkeep=partner link upkeep per turn. Bought and Received can differ (open `view_panel(tab=\"diplomacy\")` for exact `ForecastLinkUpkeep`)_"
                : " | _OneTimePrice=instant per-copy fee. CurrentUpkeep=partner link upkeep per turn. Bought and Received can differ. To buy one resource choose op=buy and a new TOTAL count or buyAllAffordable=true. Open `view_panel(tab=\"diplomacy\")` for `ForecastLinkUpkeep`._";
        return " | _OneTimePrice=instant per-copy fee. CurrentUpkeep=partner link upkeep per turn. Bought and Received can differ." +
            (compact ? "" : " For one resource use op=buy with a new TOTAL count or buyAllAffordable=true.") +
            " `view_panel(tab=\"diplomacy\")` has `NextNewTypeLinkUpkeep` if set._";
    }

    /// <summary>
    /// [L2.9] compact external-trade offers: purchased (active) licenses and shared-resource exchanges keep their
    /// exact per-resource row (Avail/Bought/Shared delivery + OneTimePrice are decision-critical), unbought licenses
    /// fold into Top-N compact `Name(id):Avail@Price [flag]` rows + a count. The full forecastable offer list stays
    /// in `view_panel(tab="diplomacy")`; the pricing legend is emitted only once per prompt (D4 de-duplication).
    /// </summary>
    private static string BuildCompactTradeOffersSummary(
        EmpireCompleteHumanView view,int peer,TradePartnerStateDto et,
        bool includePricingLegend,
        int maxBoughtRows,
        int maxUnboughtRows)
    {
        var activeOffers = et.Offers.Where(o => o.PurchasedCount > 0 || o.SharedDelivery().HasValue)
            .OrderByDescending(o => o.SharedDelivery() is { } s
                ? s.Delivered < s.Expected
                : (o.Received() < o.PurchasedCount || o.AvailableCount < o.PurchasedCount))
            .ToList();
        var unboughtOffers = et.Offers.Where(o => o.PurchasedCount <= 0 && !o.SharedDelivery().HasValue).ToList();
        var parts = new List<string>(activeOffers.Count + Math.Min(unboughtOffers.Count, maxUnboughtRows) + 1);

        string Label(TradedResourceOfferDto o) =>
            OfficialEnglishLocalization.ResolveOfficialTitle(o.ResourceName, o.LocalizedName) ?? o.ResourceName;

        foreach (var o in activeOffers.Take(Math.Max(1, maxBoughtRows)))
        {
            string holding = o.PurchasedCount > 0 ? $"**Bought={o.PurchasedCount}**" : "Bought=0";
            parts.Add($"{Label(o)}({o.ResourceType}): Avail={o.AvailableCount}, {holding}{TradeReceiptSummary(o)}, OneTimePrice={DiplomacyNumbers.UnitPrice(o)} [{TradeOfferTerms(view,peer,et,o)}]");
        }

        if (activeOffers.Count > parts.Count)
        {
            string kind = "other purchased types";
            if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 16))
            {
                // Shared delivery can be present even with zero purchased licenses.
                var omitted = activeOffers.Skip(parts.Count);
                if (omitted.Any(o => o.SharedDelivery().HasValue))
                    kind = omitted.Any(o => o.PurchasedCount > 0) ? "more bought/shared" : "other shared types";
            }
            parts.Add($"+{activeOffers.Count - parts.Count} {kind} (view_panel trade)");
        }
        string? unboughtSummary = null;
        if (unboughtOffers.Count > 0)
        {
            var shown = unboughtOffers.Take(Math.Max(0, maxUnboughtRows)).Select(o =>
                $"{Label(o)}({o.ResourceType}):Avail={o.AvailableCount}@Price={DiplomacyNumbers.UnitPrice(o)}[{TradeOfferTerms(view,peer,et,o)}]");
            unboughtSummary = "Unbought offers: " + string.Join("; ", shown);
            if (unboughtOffers.Count > maxUnboughtRows)
                unboughtSummary += $"; +{unboughtOffers.Count - maxUnboughtRows} more (full list: `view_panel(tab=\"diplomacy\")`)";
        }

        string joined = parts.Count > 0 ? string.Join("; ", parts) : string.Empty;
        if (!string.IsNullOrEmpty(unboughtSummary))
            joined = joined.Length > 0 ? joined + "; " + unboughtSummary : unboughtSummary;
        if (joined.Length == 0)
            joined = "None";

        if (includePricingLegend)
            joined += OpeningTradeLegend(view, compact: true);
        return joined;
    }
}
