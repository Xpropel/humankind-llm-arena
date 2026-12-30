using System.Globalization;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class CurrentRulesPanel
{
    private const string BankruptcyStreakPropertyName = "ConsecutiveTurnEndedInMoneyDeficit";

    private static void AppendBankruptcyRuleSection(
        StringBuilder sb,
        EmpireCompleteHumanView? view,
        MatchRulesSnapshotDto? rules,
        EmpireLiveRulesDto? liveRules)
    {
        sb.AppendLine();
        sb.AppendLine("### Money Deficit & Bankruptcy Predicate");
        sb.AppendLine(
            "- Engine predicate (`DepartmentOfTheTreasury.TurnEndPass_CollectMoney`): applies `GainMoney(MoneyNet)` first, then checks `MoneyStock < 0` (post-income treasury balance in the red; NOT `MoneyNet < 0`).");
        sb.AppendLine(
            $"- Effect & reset: while post-income `MoneyStock < 0`, turn-end adds `{TreasuryReading.Effect}` when `{BankruptcyStreakPropertyName} == 0` (firing `BankrupcyStartedNotificationData`) and increments `{BankruptcyStreakPropertyName}` by `+1` even when `MoneyNet > 0`. Only ending a turn with `MoneyStock >= 0` removes `{TreasuryReading.Effect}` and resets `{BankruptcyStreakPropertyName}` to `0`.");

        bool economyUnavailable = view?.UnavailableSections != null &&
            view.UnavailableSections.Contains("Economy", StringComparer.OrdinalIgnoreCase);
        bool validViewer = view?.Meta != null && view.Meta.EmpireIndex >= 0;

        decimal? moneyStock = validViewer && !economyUnavailable && view!.Economy != null
            ? CityReadings.Value(view.Economy.MoneyStockExact, view.Economy.MoneyStock)
            : null;
        decimal? moneyNet = validViewer && !economyUnavailable && view!.Economy != null
            ? TreasuryReading.MoneyNet(view.Economy)
            : null;
        int? streak = validViewer && !economyUnavailable
            ? (TreasuryReading.TryReadConsecutiveDeficitTurns(liveRules, view, BankruptcyStreakPropertyName)
               ?? view!.Economy?.ConsecutiveTurnsInMoneyDeficit)
            : null;
        decimal? projectedPostIncome = moneyStock.HasValue && moneyNet.HasValue
            ? TryAddDecimals(moneyStock.Value, moneyNet.Value)
            : null;

        string streakText = streak.HasValue
            ? streak.Value.ToString(CultureInfo.InvariantCulture) + "t"
            : "unknown";
        string projectedText = projectedPostIncome.HasValue
            ? TreasuryReading.Stock(projectedPostIncome) + " (current stock + net; next turn-end check)"
            : "unknown";
        string statusText = DescribeMoneyDeficitStatus(moneyStock, streak);
        sb.AppendLine(
            $"- Live state: MoneyStock={TreasuryReading.Stock(moneyStock)} | MoneyNet={TreasuryReading.Rate(moneyNet)}/t | ProjectedPostIncome={projectedText} | {BankruptcyStreakPropertyName}={streakText} | Status={statusText}");

        var descriptorEntries = rules?.StabilityAndRevolution?.BaseDescriptors?
            .Where(kv => kv.Key != null && kv.Key.IndexOf("Bankrupt", StringComparison.OrdinalIgnoreCase) >= 0)
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => $"{kv.Key}: {JoinOrNone(kv.Value, "; ")}")
            .ToArray();
        sb.AppendLine(
            descriptorEntries is { Length: > 0 }
                ? $"- Live descriptor rule: {string.Join(" | ", descriptorEntries)}"
                : "- Live descriptor rule: not reported in BaseDescriptors.");

        sb.AppendLine($"- Observed city stability effect (`{TreasuryReading.Effect}`): {FormatObservedBankruptcyCityEffects(view)}");
    }

    private static string DescribeMoneyDeficitStatus(decimal? moneyStock, int? streak)
    {
        if (!moneyStock.HasValue) return "unknown";
        if (moneyStock.Value < 0m)
        {
            if (streak is > 0) return "negative stock (streak active; keeps accruing while post-income MoneyStock < 0)";
            if (streak == 0) return $"negative stock (next turn-end with MoneyStock < 0 starts {TreasuryReading.Effect})";
            return "negative stock (deficit streak unknown)";
        }
        return streak is > 0
            ? "non-negative stock (prior deficit streak still recorded until turn-end with MoneyStock >= 0)"
            : "non-negative stock (not in money deficit)";
    }

    private static string FormatObservedBankruptcyCityEffects(EmpireCompleteHumanView? view)
    {
        if (view?.Meta == null || view.Meta.EmpireIndex < 0 || view.Settlements == null)
            return "unavailable";

        var cities = view.Settlements
            .Where(c => c != null && c.Status == "City" && c.SettlementGuid != 0)
            .OrderBy(c => c.SettlementGuid)
            .ToArray();
        if (cities.Length == 0)
            return "no controlled cities to inspect";

        var entries = new List<string>();
        foreach (var city in cities)
        {
            if (city.StabilityBreakdown == null) continue;
            string cityPrefix = string.IsNullOrWhiteSpace(city.Name) ? string.Empty : MapIdentity.Name(city.Name) + " ";
            string capturedTag = OccupationReading.Captured(city) ? " [captured]" : string.Empty;
            foreach (var line in city.StabilityBreakdown)
            {
                if (!IsBankruptcyBreakdownLine(line)) continue;
                decimal? gain = CityReadings.Value(line!.GainExact, line.Gain);
                string gainText = gain.HasValue
                    ? gain.Value.ToString("+0.############################;-0.############################;0", CultureInfo.InvariantCulture)
                    : "unknown";
                entries.Add($"{cityPrefix}#{city.SettlementGuid}{capturedTag} {gainText}");
            }
        }
        return entries.Count > 0 ? string.Join(", ", entries) : "none reported in controlled city stability breakdowns";
    }

    private static bool IsBankruptcyBreakdownLine(PropertyBreakdownLineDto? line) =>
        line != null &&
        (string.Equals(line.DescriptorName, TreasuryReading.Effect, StringComparison.Ordinal) ||
         string.Equals(line.Label, TreasuryReading.Effect, StringComparison.Ordinal) ||
         (!string.IsNullOrEmpty(line.Label) && line.Label.Contains(TreasuryReading.Effect, StringComparison.Ordinal)));

    private static decimal? TryAddDecimals(decimal a, decimal b)
    {
        if (b > 0m && a > decimal.MaxValue - b) return null;
        if (b < 0m && a < decimal.MinValue - b) return null;
        return a + b;
    }
}
