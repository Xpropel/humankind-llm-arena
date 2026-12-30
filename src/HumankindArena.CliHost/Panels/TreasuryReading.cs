using System.Globalization;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

// A turn-start grant or a payment can change stock without rewriting past
// deficit turns or the effects the engine already applied to individual cities.
public static class TreasuryReading
{
    public const string Effect="GameEffect_MajorEmpire_Bankrupt";
    public const string MoneyDeficitEscalationWarning =
        "At Money stock < 0 with 0 consecutive turn endings in deficit, turn-end applies GameEffect_MajorEmpire_Bankrupt (counter resets to 0 iff Stock >= 0).";
    public const string InfluenceDeficitEscalationWarning =
        "At Influence stock < 0 with 0 consecutive turn endings in deficit, turn-end applies IllegitimacyDescriptorName (counter resets to 0 iff Stock >= 0).";
    public const int DefaultTopMilitaryUpkeepLimit = 6;
    private const int TopMilitaryUpkeepLimit = DefaultTopMilitaryUpkeepLimit;

    public static string FormatMoneyDeficitEscalationWarning(decimal? moneyStock, int? consecutiveTurnEnded) =>
        moneyStock is < 0m && consecutiveTurnEnded == 0 ? MoneyDeficitEscalationWarning : string.Empty;

    public static string FormatInfluenceDeficitEscalationWarning(decimal? influenceStock, int? consecutiveTurnEnded) =>
        influenceStock is < 0m && consecutiveTurnEnded == 0 ? InfluenceDeficitEscalationWarning : string.Empty;

    public static int? TryReadConsecutiveDeficitTurns(EmpireLiveRulesDto? liveRules, EmpireCompleteHumanView? view, string propertyName)
    {
        if (liveRules == null || view?.Meta == null || liveRules.EmpireIndex != view.Meta.EmpireIndex) return null;
        if (liveRules.EvaluatedMultipliers != null &&
            liveRules.EvaluatedMultipliers.TryGetValue(propertyName, out decimal? val) &&
            val is decimal d && d >= 0m && d == decimal.Truncate(d) && d <= int.MaxValue)
            return (int)d;
        if (liveRules.ExtendedRules?.EmpireBaseProperties != null &&
            liveRules.ExtendedRules.EmpireBaseProperties.TryGetValue(propertyName, out decimal? baseVal) &&
            baseVal is decimal bd && bd >= 0m && bd == decimal.Truncate(bd) && bd <= int.MaxValue)
            return (int)bd;
        return null;
    }

    public static string Stock(decimal? balance) => balance?.ToString("0.0###########################",
        CultureInfo.InvariantCulture) ?? "unknown";

    public static decimal? Amount(float? reading, decimal? exact) => CityReadings.Value(exact,reading);
    public static string Rate(decimal? x) => x?.ToString("+0.0###########################;-0.0###########################;0.0",
        CultureInfo.InvariantCulture) ?? "unknown";
    public static string Expense(decimal? x) => x.HasValue ? "-" + Stock(Math.Abs(x.Value)) : "unknown";
    public static decimal? MoneyNet(EconomyAndResourcesState e) => Amount(e?.MoneyNet,e?.MoneyNetExact);
    public static decimal? InfluenceNet(EconomyAndResourcesState e) => Amount(e?.InfluenceNet,e?.InfluenceNetExact);
    public static decimal? Science(EconomyAndResourcesState e) => Amount(e?.ResearchNet,e?.ResearchNetExact);
    public static decimal? Upkeep(EconomyAndResourcesState e) => Amount(e?.UnitCollectionUpkeep,e?.UnitCollectionUpkeepExact);

    public static bool PlayerLedger(EmpireCompleteHumanView v) =>
        ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,19);

    public static string BalanceBadge(EmpireCompleteHumanView v)
    {
        if (!PlayerLedger(v))return Badge(v.Economy);
        var balance=BalanceReading.Money(v.Economy);
        return balance==null ? " [stock unavailable]" : balance<0m ? " [Negative stock now]" : "";
    }

    public static string UnitExpense(EmpireCompleteHumanView v) =>
        PlayerLedger(v) ? Rate(Upkeep(v.Economy)) : Expense(Upkeep(v.Economy));

    private const string Tribute="Effect_Vassal_Tribute";
    private static bool IsTribute(PropertyBreakdownLineDto? x) =>
        x?.SourceType=="MajorEmpire" && x.DescriptorName==Tribute;

    // The public modifier's Gain is a contribution to MoneyNet. Its Operation
    // is separate metadata. Neither gives a treaty percentage or an individual payment.
    public static List<PropertyBreakdownLineDto>? OtherMoneyLines(EmpireCompleteHumanView v) =>
        PlayerLedger(v) ? v.Economy.MoneyBreakdown?.Where(x=>x?.GainExact!=0m && !IsTribute(x)).ToList() : v.Economy.MoneyBreakdown;

    private static IEnumerable<string> CityEffects(EmpireCompleteHumanView v)
    {
        if (v.Meta.EmpireIndex<0 || v.Settlements==null)yield break;
        foreach (var city in v.Settlements.Where(c=>c!=null && c.Status=="City" &&
                   !OccupationReading.Captured(c) && c.SettlementGuid!=0).OrderBy(c=>c.SettlementGuid))
        {
            if (city.StabilityBreakdown==null)continue;
            foreach (var line in city.StabilityBreakdown)
                if (line?.DescriptorName==Effect)
                    yield return $"#{city.SettlementGuid} {Rate(line.GainExact)}";
        }
    }

    private static bool HasReceivedWarning(EmpireCompleteHumanView v) =>
        v.EventsAndNotifications?.RecentNotifications!=null &&
        EnginePanelInspector.PlayerNotifications(v).Any(n=>n.Category=="BankrupcyStarted" &&
            n.DataType=="BankrupcyStartedNotificationData" && n.PayloadComplete==true);

    private static string PlayerDebt(EmpireCompleteHumanView v, EmpireLiveRulesDto? liveRules = null)
    {
        var effects=CityEffects(v).ToArray();
        string penalties=effects.Length==0 ? "No city bankruptcy modifier observed." :
            "City stability from bankruptcy "+string.Join(", ",effects)+".";
        string warning=HasReceivedWarning(v)
            ? " Received BankrupcyStarted notice. Its original date and current status are not specified." : "";
        decimal? moneyStock = BalanceReading.Money(v.Economy);
        int? consecutiveMoney = TryReadConsecutiveDeficitTurns(liveRules, v, "ConsecutiveTurnEndedInMoneyDeficit")
            ?? v.Economy?.ConsecutiveTurnsInMoneyDeficit;
        string streakSuffix = consecutiveMoney is > 0 ? $" (MoneyDeficitStreak={consecutiveMoney.Value.ToString(CultureInfo.InvariantCulture)}t)" : "";
        string escalation = FormatMoneyDeficitEscalationWarning(moneyStock, consecutiveMoney);
        string escalationSuffix = escalation.Length > 0 ? " " + escalation : "";
        return $"Money now {Stock(moneyStock)}{streakSuffix}. Net={Rate(v.Economy is {} eco ? MoneyNet(eco) : null)}/t. "+
            penalties+warning+escalationSuffix+" See each city's current construction and buyout checks for eligibility.";
    }

    internal static void AppendPlayerLedger(StringBuilder sb, EmpireCompleteHumanView v, bool includeTopMilitaryUpkeep = true, EmpireLiveRulesDto? liveRules = null, bool highCapacity = false)
    {
        bool humanizeLive = ActionAvailabilityEvaluator.SupportsBridgeVersion(v, 0, 6, 20);
        if (v.Economy.MoneyBreakdown is {} rows)
            foreach (var x in rows.Where(x=>x?.GainExact!=0m && IsTribute(x)))
            {
                decimal? exact = x.GainExact;
                decimal? approx = exact.HasValue ? null : Amount(x.Gain, null);
                decimal? shown = exact ?? approx;
                if (humanizeLive)
                {
                    string dir = shown is > 0m ? "Vassal Tribute Received"
                        : shown is < 0m ? "Vassal Tribute Paid"
                        : "Vassal Tribute";
                    string amountText = exact.HasValue ? $"{Rate(exact)}/t"
                        : approx.HasValue ? $"approx {Rate(approx)}/t"
                        : "unknown/t";
                    string note = !exact.HasValue && approx.HasValue
                        ? "exact unavailable; included in MoneyNet"
                        : "included in MoneyNet";
                    sb.AppendLine($"- **{dir}**: `{amountText}` ({note}).");
                }
                else
                {
                    string op=string.IsNullOrWhiteSpace(x.Operation) ? "unknown" : x.Operation;
                    string amountText = exact.HasValue ? $"{Rate(exact)}/t"
                        : approx.HasValue ? $"approx {Rate(approx)}/t (exact unavailable)"
                        : "unknown/t";
                    sb.AppendLine($"- Vassal tribute ({Tribute}) | Operation={op} | MoneyNet contribution={amountText}. Included in net.");
                }
            }
        if (MoneyNet(v.Economy)<0 || BalanceReading.Money(v.Economy)<0 || CityEffects(v).Any() || HasReceivedWarning(v))
            sb.AppendLine("- "+PlayerDebt(v, liveRules));
        if (includeTopMilitaryUpkeep)
        {
            var top=FormatTopMilitaryUpkeepRollup(v, maxEntries: highCapacity ? (int?)null : TopMilitaryUpkeepLimit, highCapacity: highCapacity);
            if (top.Length>0)sb.AppendLine(top);
        }
    }

    internal static void AppendDeferredMoneyTail(StringBuilder sb, EmpireCompleteHumanView v)
    {
        if (!PlayerLedger(v)) return;
        var top = FormatTopMilitaryUpkeepRollup(v);
        if (top.Length > 0) sb.AppendLine(top);
        EnginePanelInspector.AppendShortSuppliedForeignLicensesSummary(sb, v);
    }

    // Compatibility with pre-0.6.19 recordings only.
    public static string Badge(EconomyAndResourcesState e)
    {
        decimal? stock = CityReadings.Value(e?.MoneyStockExact, e?.MoneyStock);
        return stock == null ? " [stock unavailable]" : stock < 0m
            ? (e!.ConsecutiveTurnsInMoneyDeficit > 0 ? " [**BANKRUPT**]" : " [Negative stock now]")
            : e!.ConsecutiveTurnsInMoneyDeficit > 0 ? " [Cash recovered, deficit history still recorded]" : "";
    }

    private static bool IsBankruptcyEffectLine(PropertyBreakdownLineDto? line) =>
        line != null &&
        (string.Equals(line.Label, Effect, StringComparison.Ordinal) ||
         string.Equals(line.DescriptorName, Effect, StringComparison.Ordinal) ||
         (!string.IsNullOrEmpty(line.Label) && line.Label.Contains(Effect, StringComparison.Ordinal)));

    private static string FormatCompactDecimal(decimal value) =>
        value.ToString("0.############################", CultureInfo.InvariantCulture);

    public static string Explain(EmpireCompleteHumanView view) => Explain(view, null);

    public static string Explain(EmpireCompleteHumanView view, EmpireLiveRulesDto? liveRules)
    {
        if (PlayerLedger(view))return PlayerDebt(view, liveRules);
        var e = view.Economy;
        decimal? moneyStock = CityReadings.Value(e?.MoneyStockExact, e?.MoneyStock);
        decimal? moneyNet = MoneyNet(e!);
        int? consecutiveDeficitTurns = TryReadConsecutiveDeficitTurns(liveRules, view, "ConsecutiveTurnEndedInMoneyDeficit")
            ?? e?.ConsecutiveTurnsInMoneyDeficit;

        string state = moneyStock == null ? "Unknown" : moneyStock < 0m
            ? (consecutiveDeficitTurns is > 0 ? "BANKRUPT" : consecutiveDeficitTurns == 0 ? "Negative stock" : "Negative stock (deficit streak unknown)")
            : consecutiveDeficitTurns is > 0 ? "Nonnegative stock with prior deficit" : "Nonnegative stock";

        string projectionPart = string.Empty;
        if (moneyStock < 0m || moneyNet < 0m || consecutiveDeficitTurns is > 0)
        {
            decimal? projectedNext = null;
            if (moneyStock.HasValue && moneyNet.HasValue)
            {
                try { projectedNext = moneyStock.Value + moneyNet.Value; }
                catch (OverflowException) { projectedNext = null; }
            }

            string netText = moneyNet.HasValue ? $"{Rate(moneyNet)}/t" : "unknown";
            string projectedText = projectedNext.HasValue ? Stock(projectedNext) : "unknown";
            string breakEvenPart = string.Empty;
            if (moneyNet is decimal netVal && netVal < 0m)
            {
                try { breakEvenPart = $", DeficitToBreakEven=+{FormatCompactDecimal(-netVal)}/t"; }
                catch (OverflowException) { breakEvenPart = ", DeficitToBreakEven=unavailable"; }
            }
            projectionPart = $" (Net={netText}, ProjectedNextTurnStock={projectedText}{breakEvenPart})";
        }

        var cities = (view.Settlements ?? new List<SettlementCompleteState>())
            .Where(x => x != null && x.Status == "City")
            .OrderBy(x => x.SettlementGuid)
            .ToArray();
        var effects = cities.SelectMany(c =>
            (c.StabilityBreakdown ?? new List<PropertyBreakdownLineDto>())
                .Where(IsBankruptcyEffectLine)
                .Select(x =>
                {
                    string cityPrefix = string.IsNullOrWhiteSpace(c.Name) ? string.Empty : MapIdentity.Name(c.Name) + " ";
                    string gainText = CityReadings.Value(x.GainExact, x.Gain) is decimal gain
                        ? gain.ToString("+0.############################;-0.############################;0", CultureInfo.InvariantCulture)
                        : "unknown";
                    return $"{cityPrefix}#{c.SettlementGuid} {gainText}";
                })).ToArray();
        string observed = cities.Length == 0 ? "No currently controlled city to inspect." :
            effects.Length == 0 ? "No separate bankruptcy entry reported in controlled city breakdowns." :
                "Stability entries from the current city breakdowns " + string.Join(", ", effects) + ".";

        string negativeStockNote = moneyStock < 0m
            ? " While MoneyStock < 0, Money buyouts and other positive-money actions require positive treasury; Influence, Population, and Production orders remain separate."
            : string.Empty;
        string escalationNote = FormatMoneyDeficitEscalationWarning(moneyStock, consecutiveDeficitTurns);
        if (escalationNote.Length > 0) negativeStockNote += " " + escalationNote;

        var units = cities.SelectMany(c =>
            (c.AvailableConstructions ?? new List<AvailableConstructionDto>())
                .Where(x => x != null && x.Category == "Unit")).ToArray();
        string choices = units.Length == 0 ? "" :
            $" Current city catalogs list {units.Count(x => x.IsAvailable)} available out of {units.Length} unit entries. Check each city's queue and spawn conditions before ordering.";

        return $"Bankruptcy Rule · State=`{state}`. Money now {Stock(moneyStock)}{projectionPart}. " +
            $"ConsecutiveBankruptTurns={(consecutiveDeficitTurns is int cdt ? cdt.ToString(CultureInfo.InvariantCulture) : "unknown")} counts previous turn endings in deficit. " +
            observed + negativeStockNote + choices;
    }

    public static string FormatTopMilitaryUpkeepRollup(EmpireCompleteHumanView? view) =>
        FormatTopMilitaryUpkeepRollup(view, maxEntries: TopMilitaryUpkeepLimit, highCapacity: false);

    public static string FormatTopMilitaryUpkeepRollup(
        EmpireCompleteHumanView? view,
        int? maxEntries,
        bool highCapacity = false)
    {
        if (view?.Meta == null || view.Meta.EmpireIndex < 0 || view.Military == null)
            return string.Empty;

        int viewerSeat = view.Meta.EmpireIndex;
        var formations = new List<(bool IsSquadron, ulong Guid, int UnitCount, int Column, int Row, decimal Upkeep)>();
        int armyCount = 0;
        int squadronCount = 0;
        decimal totalSum = 0m;
        bool sumOverflow = false;

        if (view.Military.OwnArmies != null)
        {
            foreach (var army in view.Military.OwnArmies)
            {
                if (army == null || army.OwnerEmpireIndex != viewerSeat)
                    continue;
                if (CityReadings.Value(army.UpkeepExact, army.Upkeep) is not decimal upkeep || upkeep <= 0m)
                    continue;
                int units = army.UnitsTotalCount >= 0 ? army.UnitsTotalCount : (army.Units != null ? army.Units.Count : 0);
                formations.Add((false, army.ArmyGuid, units, army.Column, army.Row, upkeep));
                armyCount++;
                if (!sumOverflow)
                {
                    try { totalSum += upkeep; }
                    catch (OverflowException) { sumOverflow = true; }
                }
            }
        }

        if (view.Military.OwnSquadrons != null)
        {
            foreach (var squadron in view.Military.OwnSquadrons)
            {
                if (squadron == null || squadron.OwnerEmpireIndex != viewerSeat)
                    continue;
                if (CityReadings.Value(squadron.UpkeepExact, squadron.Upkeep) is not decimal upkeep || upkeep <= 0m)
                    continue;
                int units = squadron.UnitCount > 0 ? squadron.UnitCount : (squadron.Units != null ? squadron.Units.Count : 0);
                formations.Add((true, squadron.SquadronGuid, units, squadron.Column, squadron.Row, upkeep));
                squadronCount++;
                if (!sumOverflow)
                {
                    try { totalSum += upkeep; }
                    catch (OverflowException) { sumOverflow = true; }
                }
            }
        }

        if (formations.Count == 0 || (!sumOverflow && totalSum <= 0m))
            return string.Empty;

        var ordered = formations
            .OrderByDescending(f => f.Upkeep)
            .ThenBy(f => f.IsSquadron ? 1 : 0)
            .ThenBy(f => f.Guid);
        int? effectiveLimit = (maxEntries is int limit && limit > 0)
            ? limit
            : (highCapacity ? (int?)null : TopMilitaryUpkeepLimit);
        var top = (effectiveLimit is int cap ? ordered.Take(cap) : ordered)
            .Select(f =>
            {
                string idLabel = f.IsSquadron ? $"squadronId={f.Guid}" : $"armyId={f.Guid}";
                string unitPart = f.UnitCount > 0 ? $"{f.UnitCount}u " : string.Empty;
                return $"{idLabel} ({unitPart}@ ({f.Column},{f.Row}): -{FormatCompactDecimal(f.Upkeep)}/t)";
            })
            .ToList();

        string morePart = effectiveLimit is int shownCap && formations.Count > shownCap
            ? $", +{formations.Count - shownCap} more"
            : string.Empty;
        string sumPart = sumOverflow ? "unavailable" : $"`-{FormatCompactDecimal(totalSum)}/t`";
        return $"- **Top Military Upkeep** (live own rosters sum={sumPart} across {armyCount} armies/{squadronCount} squadrons): {string.Join(", ", top)}{morePart}";
    }
}
