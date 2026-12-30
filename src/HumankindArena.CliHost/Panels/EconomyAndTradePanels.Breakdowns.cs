using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    private static bool IsAnonymousSettlementAddLine(PropertyBreakdownLineDto? line) =>
        line != null &&
        !line.TerritoryIndex.HasValue &&
        !line.BaseValueCode.HasValue &&
        string.Equals(line.Operation, "Add", StringComparison.OrdinalIgnoreCase) &&
        string.Equals(line.Label?.Trim(), "Settlement", StringComparison.OrdinalIgnoreCase) &&
        (string.IsNullOrEmpty(line.SourceType) || string.Equals(line.SourceType, "Settlement", StringComparison.OrdinalIgnoreCase));

    private static string? FormatNamedSettlementModifiersItem(
        PropertyBreakdownLineDto[] namedLines,
        decimal? income,
        decimal? controlledCityYieldSum,
        int? maxModifiers = null,
        bool highCapacity = false)
    {
        if (namedLines.Length == 0) return null;
        decimal namedSum = 0m;
        int knownCount = 0;
        int unknownCount = 0;
        bool overflow = false;
        var grouped = new Dictionary<string, (int Count, decimal Sum)>(StringComparer.Ordinal);
        foreach (var l in namedLines)
        {
            if (ModifierGain(l) is decimal val)
            {
                knownCount++;
                try
                {
                    namedSum += val;
                    string lbl = l.BaseValueCode.HasValue ? l.Label : FormatBreakdownModifierLabel(l.Label);
                    string opSuffix = string.IsNullOrEmpty(l.Operation) ? string.Empty : $" [{l.Operation}]";
                    string key = $"{lbl}{opSuffix}";
                    if (grouped.TryGetValue(key, out var acc))
                        grouped[key] = (acc.Count + 1, acc.Sum + val);
                    else
                        grouped[key] = (1, val);
                }
                catch (OverflowException) { overflow = true; }
            }
            else
            {
                unknownCount++;
            }
        }
        if (overflow)
            return $"NamedSettlementModifiers=unavailable (SourceType=Settlement across {namedLines.Length} modifier(s))";
        if (knownCount == 0)
            return $"NamedSettlementModifiers=unknown (SourceType=Settlement across {namedLines.Length} modifier(s))";
        var ordered = grouped
            .OrderByDescending(kv => Math.Abs(kv.Value.Sum))
            .ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .ToList();
        int? modifierCap = (maxModifiers is int mm && mm > 0) ? mm : (highCapacity ? (int?)null : DefaultEconomyModifierSampleLimit);
        var topParts = (modifierCap is int cap ? ordered.Take(cap) : ordered).Select(kv =>
        {
            string cnt = kv.Value.Count > 1 ? $" x{kv.Value.Count}" : string.Empty;
            return $"{kv.Key}{cnt}: `{kv.Value.Sum.ToString("+0.###;-0.###;0", System.Globalization.CultureInfo.InvariantCulture)}`";
        }).ToList();
        string moreSuffix = modifierCap is int shownCap && ordered.Count > shownCap ? $", +{ordered.Count - shownCap} more" : string.Empty;
        string detailList = string.Join(", ", topParts) + moreSuffix;
        if (unknownCount > 0)
            return $"NamedSettlementModifiers=unknown (SourceType=Settlement; partial sum=`{TreasuryReading.Rate(namedSum)}/t` across {knownCount} known, +{unknownCount} unknown: {detailList})";
        bool reconciles = false, reconcileOverflow = false;
        if (income.HasValue && controlledCityYieldSum.HasValue)
        {
            try { reconciles = checked(controlledCityYieldSum.Value + namedSum) == income.Value; }
            catch (OverflowException) { reconcileOverflow = true; }
        }
        string reconcileNote = reconcileOverflow ? "; reconciliation overflow" : (reconciles ? "; ControlledCityYieldSum + NamedSettlementModifiers = SettlementsIncome" : string.Empty);
        return $"NamedSettlementModifiers=`{TreasuryReading.Rate(namedSum)}/t` (SourceType=Settlement: {detailList}{reconcileNote})";
    }

    private static List<string> FormatBreakdownEntries(
        List<PropertyBreakdownLineDto> rows,
        decimal? controlledCityYieldSum,
        decimal? standingArmyUpkeep = null,
        decimal? foreignTradeUpkeep = null)
    {
        static bool IsAnonymousSettlementAdd(PropertyBreakdownLineDto line) =>
            IsAnonymousSettlementAddLine(line) && ModifierGain(line) is decimal g && g != 0m;
        string FormatRow(PropertyBreakdownLineDto line) =>
            FormatMoneyBreakdownLine(line, standingArmyUpkeep, foreignTradeUpkeep);

        var anonSettlementAdds = new List<PropertyBreakdownLineDto>();
        var others = new List<PropertyBreakdownLineDto>(rows.Count);
        foreach (var row in rows)
        {
            if (IsAnonymousSettlementAdd(row))
                anonSettlementAdds.Add(row);
            else
                others.Add(row);
        }

        if (anonSettlementAdds.Count <= 1)
            return CollapseAdditiveBreakdownRows(rows, FormatRow).Select(x => x.Text).Order(StringComparer.Ordinal).ToList();

        decimal settlementSum = 0m;
        try
        {
            foreach (var sRow in anonSettlementAdds)
                settlementSum += ModifierGain(sRow)!.Value;
        }
        catch (OverflowException)
        {
            return CollapseAdditiveBreakdownRows(rows, FormatRow).Select(x => x.Text).Order(StringComparer.Ordinal).ToList();
        }

        string sumStr = settlementSum.ToString("+0.###;-0.###;0", System.Globalization.CultureInfo.InvariantCulture);
        string crossRef = string.Empty;
        if (controlledCityYieldSum is decimal citySum)
        {
            crossRef = citySum == settlementSum
                ? ", matches ControlledCityYieldSum"
                : $"; ControlledCityYieldSum=`{citySum.ToString("+0.###;-0.###;0", System.Globalization.CultureInfo.InvariantCulture)}`";
        }
        string rolledUp = $"Settlement [Add] (x{anonSettlementAdds.Count} settlements{crossRef}): `{sumStr}`";

        var formatted = CollapseAdditiveBreakdownRows(others, FormatRow).Select(x => x.Text).ToList();
        formatted.Add(rolledUp);
        formatted.Sort(StringComparer.Ordinal);
        return formatted;
    }

    internal static void AppendCompactPanelBreakdown(StringBuilder sb, string title, List<PropertyBreakdownLineDto>? lines,
        decimal? controlledCityYieldSum = null, decimal? standingArmyUpkeep = null, decimal? foreignTradeUpkeep = null)
    {
        if (lines == null || lines.Count == 0) return;
        var valid = lines.Where(l => l != null).ToList();
        if (valid.Count == 0) return;

        var zeros = new List<PropertyBreakdownLineDto>();
        var nonZeros = new List<PropertyBreakdownLineDto>();
        foreach (var line in valid)
        {
            // Preserve null (unknown) gains verbatim alongside non-zero rows; collapse only verified 0m rows.
            if (ModifierGain(line) == 0m)
                zeros.Add(line);
            else
                nonZeros.Add(line);
        }

        if (zeros.Count < 3)
        {
            sb.AppendLine($"- **{title} (Engine Native Modifiers)**: " + string.Join(", ", FormatBreakdownEntries(valid, controlledCityYieldSum, standingArmyUpkeep, foreignTradeUpkeep)));
            return;
        }

        string zeroSummary = FormatCollapsedZeroValueModifiers(zeros, nonZeros);
        if (nonZeros.Count == 0)
        {
            sb.AppendLine($"- **{title} (Engine Native Modifiers)**: {zeroSummary}");
            return;
        }

        sb.AppendLine($"- **{title} (Engine Native Modifiers)**: " + string.Join(", ", FormatBreakdownEntries(nonZeros, controlledCityYieldSum, standingArmyUpkeep, foreignTradeUpkeep)));
        sb.AppendLine($"  - *{zeroSummary}*");
    }

    private static void AppendEconomyDepositSummary(StringBuilder sb, EmpireCompleteHumanView view)
    {
        if (view?.Settlements == null || view.Settlements.Count == 0) return;
        var rows = new List<(SettlementCompleteState City, DepositDevelopmentOptionDto Deposit)>();
        int extractedCount = 0;
        foreach (var city in view.Settlements)
        {
            if (city?.DepositDevelopmentOptions == null) continue;
            foreach (var d in city.DepositDevelopmentOptions)
            {
                if (d == null) continue;
                if (d.AlreadyExtracted == true) extractedCount++;
                else rows.Add((city, d));
            }
        }
        if (rows.Count == 0 && extractedCount == 0) return;
        string extractedSuffix = extractedCount > 0 ? $", `{extractedCount}` already extracted" : string.Empty;
        sb.AppendLine($"### Own Settlement Deposit Development Options (`{rows.Count}` unextracted{extractedSuffix})");
        foreach (var (city, d) in rows)
        {
            string cityLabel = MapIdentity.Name(city.Name, $"Settlement_{city.SettlementGuid}");
            sb.AppendLine($"- **{cityLabel}** (`cityId={city.SettlementGuid}`): {FormatRichDepositRow(city, d, view)}");
        }
    }

    public static bool IsZeroActivityResource(EmpireCompleteHumanView view, EmpireResourceStateDto? r)
    {
        if (view == null || r == null || !ResourceLedger.Visible(view, r) ||
            ResourceLedger.Access(r) is not decimal access || access > 0m ||
            r.ExtractedInOwnTerritories > 0 || r.DepositsInOwnTerritories > 0 ||
            r.ProducedAccessCount > 0m || r.BuyableAccesses > 0 ||
            r.IsWondrous == true || r.HasResourceSupremacy == true) return false;
        if (r.Receipt is { } rec && (rec.Cities > 0 || rec.Outposts > 0 || rec.Foreign > 0 || rec.Spy > 0 || rec.Leech > 0 ||
            rec.UnlockedBonusAccess > 0m || rec.GameDifficultyAccess > 0m ||
            rec.AccessesFromCities is { Count: > 0 } || rec.AccessesFromOutposts is { Count: > 0 })) return false;
        if (r.WondrousOwnerEmpireIndex is int wOwner && wOwner >= 0 && view.Meta != null && DiplomaticViewerRules.KnowsMajor(view.Meta, wOwner)) return false;
        var offers = ResourceLedger.Offers(view, r);
        if (offers.Bought > 0 || offers.Shared > 0 || offers.OpenCapacity > 0) return false;
        bool HasMatchingOffer(TradePartnerStateDto? et) =>
            et?.Offers != null && et.Offers.Any(o => o != null && o.ResourceName == r.Name &&
                (string.IsNullOrWhiteSpace(r.MapResourceName) || string.IsNullOrWhiteSpace(o.ResourceType) || o.ResourceType == r.MapResourceName) &&
                (o.AvailableCount > 0 || o.PurchasedCount > 0 || o.SharedCount > 0 || o.OtherPurchasedCount > 0));
        if (view.Meta != null && view.Diplomacy?.MajorRelations != null && view.Diplomacy.MajorRelations.Any(peer =>
            peer != null && peer.OtherEmpireIndex != view.Meta.EmpireIndex &&
            DiplomaticViewerRules.KnowsMajor(view.Meta, peer.OtherEmpireIndex) &&
            HasMatchingOffer(peer.ExternalTrade))) return false;
        if (view.Meta != null && view.Diplomacy?.KnownMinorFactions != null && view.Diplomacy.KnownMinorFactions.Any(minor =>
            minor != null && minor.MinorEmpireIndex != view.Meta.EmpireIndex &&
            DiplomaticViewerRules.KnowsMinor(view, minor.MinorEmpireIndex) &&
            HasMatchingOffer(minor.ExternalTrade))) return false;
        static bool KeyMatch(string? c, EmpireResourceStateDto row) => !string.IsNullOrWhiteSpace(c) &&
            (string.Equals(c, row.Name, StringComparison.OrdinalIgnoreCase) ||
             (!string.IsNullOrWhiteSpace(row.MapResourceName) && string.Equals(c, row.MapResourceName, StringComparison.OrdinalIgnoreCase)));
        int? me = view.Meta?.EmpireIndex;
        if (me is int meIdx && meIdx >= 0 && view.Map?.ExploredTerritories != null && view.Map.ExploredTerritories.Any(t =>
            t != null && t.OwnerEmpireIndex == meIdx && t.ExploredResourceDeposits != null &&
            t.ExploredResourceDeposits.Any(d => d != null && d.OwnerEmpireIndex == meIdx && KeyMatch(d.ResourceName, r)))) return false;
        return !(me is int meIdx2 && meIdx2 >= 0 && view.Settlements != null && view.Settlements.Any(s =>
            s?.DepositDevelopmentOptions != null && s.DepositDevelopmentOptions.Any(opt => opt != null &&
                (KeyMatch(opt.NormalizedResourceId, r) || KeyMatch(opt.ResourceName, r)))));
    }

    private static void AppendInactiveResourcesSummary(StringBuilder sb, EmpireCompleteHumanView view, List<EmpireResourceStateDto> inactive)
    {
        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19)) { CurrentInactiveResources(sb,inactive);return; }
        bool unobserved = view.Meta != null && view.Diplomacy?.MajorRelations?.Any(rel =>
            rel != null && rel.OtherEmpireIndex != view.Meta.EmpireIndex && rel.OtherIsAlive != false &&
            DiplomaticViewerRules.KnowsMajor(view.Meta, rel.OtherEmpireIndex) && rel.ExternalTrade?.Offers == null) == true;
        string offersText = unobserved ? "0 active known foreign offers" : "0 foreign offers";
        static string Label(EmpireResourceStateDto r) => OfficialEnglishLocalization.ResolveOfficialTitle(r.Name, r.LocalizedName) ?? r.Name;
        var strat = inactive.Where(r => r.IsStrategic).ToList();
        var lux = inactive.Where(r => !r.IsStrategic).ToList();
        if (strat.Count > 0) sb.AppendLine($"- **Inactive / Unaccessed Strategic ({strat.Count})**: {string.Join(", ", strat.Select(Label))} (0 access, 0 own deposits, {offersText})");
        if (lux.Count > 0) sb.AppendLine($"- **Inactive / Unaccessed Luxury ({lux.Count})**: {string.Join(", ", lux.Select(Label))} (0 access, 0 own deposits, {offersText})");
    }
}
