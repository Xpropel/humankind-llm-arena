using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    public static string VerifiedCareQuote(ArmyCompleteState army,EmpireCompleteHumanView view,bool upgrade)
    {
        if (view?.Meta==null || !FormationQuoteScope.Matches(army,view.Meta.EmpireIndex,upgrade,out bool full) ||
            !FormationQuoteScope.Safe(view,army) || !view.Military.OwnArmies.Contains(army) ||
            army.Units.Any(u=>u.UnitGuid is not ulong id || !ViewerUnitFacts.TryLocate(view,id,out var owner,out _) ||
                owner!=army))return "";
        var q=upgrade?army.OwnCondition.UpgradeQuote:army.OwnCondition.HealQuote;
        var ids=q.ResourceEligibleUnitIds;
        string group=full?"all listed candidates":$"resource-qualified units [{string.Join(",",ids)}] only";
        string amount=q.MoneyExact!.Value.ToString(CultureInfo.InvariantCulture);
        if (q.EnoughStrategicForOne==false && q.EnoughMoney==true)
            return $"Money quote={amount} (treasury sufficient, but blocked: no candidate meets strategic-resource check)";
        string resources=q.EnoughStrategicForOne==false?" · No candidate meets the game's strategic-resource check":"";
        string budget=q.EnoughMoney switch
        {
            true when q.EnoughStrategicForOne!=false=>" · Treasury covers this quote",
            false=>" · Treasury below this quote",
            _=>""
        };
        return $"Game quote for {group}={amount} Money{resources}{budget}";
    }

    private static decimal? TryReadUnitCareCost(UnitCompleteState unit, bool upgrade)
    {
        decimal? exact = upgrade ? unit.UpgradeCostExact : unit.HealCostExact;
        if (exact.HasValue) return exact.Value >= 0m ? exact.Value : null;
        float? amount = upgrade ? unit.UpgradeCost : unit.HealCost;
        if (!upgrade && unit.HealCostKnown == false) return null;
        return amount is float f && f >= 0f && float.IsFinite(f) ? (decimal)f : null;
    }

    internal static string FormatCompactOverviewCareTag(ArmyCompleteState army, EmpireCompleteHumanView view, bool upgrade)
    {
        if (army.OwnerEmpireIndex != view.Meta.EmpireIndex || army.Units == null) return string.Empty;
        var candidates = new List<(UnitCompleteState Unit, string Status)>();
        foreach (var unit in army.Units)
        {
            if (unit?.UnitGuid is not ulong id || id == 0 ||
                !ViewerUnitFacts.TryLocate(view, id, out var owner, out _) || owner != army) continue;
            if (upgrade ? unit.HasUpgrade != true : unit.HealthRatio is not (> 0 and < 1)) continue;
            candidates.Add((unit, FormatUnitCareStatusWithReason(army, unit, upgrade)));
        }
        if (candidates.Count == 0) return string.Empty;

        string label = upgrade ? "Upgrade" : "InstantHeal";
        string unitWord = candidates.Count == 1 ? "unit" : "units";
        bool allNonReady = candidates.All(c => !string.Equals(c.Status, "Ready", StringComparison.Ordinal));
        if (allNonReady && (army.OwnCondition?.IsLockedByBattle == true ||
            candidates.All(c => c.Status.IndexOf("LockedByBattle", StringComparison.OrdinalIgnoreCase) >= 0)))
            return $", {label}=LockedByBattle ({candidates.Count} {unitWord})";

        bool liveQuotes=ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19);
        bool allCostsKnown = !liveQuotes;
        decimal totalCost = 0m;
        int readyCount = 0;
        var statusCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var statusOrder = new List<string>();
        foreach (var (unit, status) in candidates)
        {
            if (string.Equals(status, "Ready", StringComparison.Ordinal)) readyCount++;
            if (!statusCounts.TryGetValue(status, out int cnt)) { statusCounts[status] = 1; statusOrder.Add(status); }
            else statusCounts[status] = cnt + 1;
            if (allCostsKnown)
            {
                decimal? c = TryReadUnitCareCost(unit, upgrade);
                if (c.HasValue) totalCost += c.Value;
                else allCostsKnown = false;
            }
        }

        string costPart = allCostsKnown ? $", Cost={totalCost.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)} Money" : string.Empty;
        string quote=VerifiedCareQuote(army,view,upgrade);
        if (quote.Length>0)costPart=", "+quote;
        if (readyCount == candidates.Count) return $", {label}={(liveQuotes?"Individually ready":"Ready")} ({candidates.Count} {unitWord}{costPart})";
        if (statusOrder.Count == 1) return $", {label}={statusOrder[0]} ({candidates.Count} {unitWord}{costPart})";
        string breakdown = string.Join(", ", statusOrder.Select(s => $"{statusCounts[s]}x {s}"));
        return $", {label}={candidates.Count} {unitWord} ({breakdown}{costPart})";
    }

    private static string FormatCompactOverviewUpgradeTag(ArmyCompleteState army, EmpireCompleteHumanView view, bool supportsLiveCare)
    {
        if (supportsLiveCare) return FormatCompactOverviewCareTag(army, view, upgrade: true);
        if (army.OwnerEmpireIndex == view.Meta.EmpireIndex && army.OwnCondition?.IsLockedByBattle == true && army.Units != null)
        {
            int candCount = army.Units.Count(u => u != null && u.HasUpgrade == true && u.CanUpgradeNow != true);
            if (candCount > 0 && !army.Units.Any(u => u != null && u.CanUpgradeNow == true))
                return $", Upgrade=LockedByBattle ({candCount} {(candCount == 1 ? "unit" : "units")})";
        }
        return FormatArmyUpgradeStatusTag(army);
    }

}
