using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    public static string UnitCarePrice(UnitCompleteState unit, bool upgrade)
    {
        decimal? exact = upgrade ? unit.UpgradeCostExact : unit.HealCostExact;
        if (exact.HasValue)
            return exact >= 0 ? exact.Value.ToString("0.###", CultureInfo.InvariantCulture) : "Unknown";
        float? amount = upgrade ? unit.UpgradeCost : unit.HealCost;
        if (!upgrade && unit.HealCostKnown == false) return "Unknown";
        return amount is >= 0 && float.IsFinite(amount.Value)
            ? amount.Value.ToString("0.###", CultureInfo.InvariantCulture) : "Unknown";
    }

    public static string UnitCareStatus(UnitCompleteState unit, bool upgrade)
    {
        bool? ready = upgrade ? unit.CanUpgradeNow : unit.CanHealNow;
        bool? resources = upgrade ? unit.UpgradeResourcesMet : unit.HealResourcesMet;
        string? flags = upgrade ? unit.UpgradeFailureFlags : unit.HealFailureFlags;
        bool hasFlags = !string.IsNullOrWhiteSpace(flags) && !string.Equals(flags.Trim(), "None", StringComparison.OrdinalIgnoreCase);
        if (resources == false)
        {
            return hasFlags
                ? $"Blocked: Missing required resources (strategic resource prereq); {flags!.Trim().Replace("|", ", ")}"
                : "Missing required resources (strategic resource prereq)";
        }
        if (ready == true) return "Ready";
        string status = ready == false ? "Unavailable" : "Unknown";
        return !hasFlags ? status : $"{status} ({flags})";
    }

    // Each row is the native result for this member alone. An army-wide check may
    // fail on price or silently skip a unit that lacks a strategic resource.
    internal static string CareRows(ArmyCompleteState army, EmpireCompleteHumanView view, bool upgrade)
    {
        if (army.OwnerEmpireIndex != view.Meta.EmpireIndex || army.Units == null) return "";
        var rows = new List<string>();
        foreach (var unit in army.Units)
        {
            if (unit?.UnitGuid is not ulong id || id == 0 ||
                !ViewerUnitFacts.TryLocate(view, id, out var owner, out _) || owner != army) continue;
            if (upgrade ? unit.HasUpgrade != true : unit.HealthRatio is not (> 0 and < 1)) continue;
            string target = !upgrade ? "" : string.IsNullOrWhiteSpace(unit.UpgradeDefinitionName)
                ? " → Unknown" : " → " + unit.UpgradeDefinitionName;
            rows.Add($"{id}{target} {UnitCareStatus(unit, upgrade)} (Cost={UnitCarePrice(unit, upgrade)} Money)");
        }
        if (rows.Count == 0) return "";
        string label = upgrade ? "Upgrade" : "InstantHeal";
        var quote=VerifiedCareQuote(army,view,upgrade);
        return $", {label}=`Per unit · {string.Join(" / ",rows)}"+(quote.Length>0?" · "+quote:"")+"`";
    }

    internal static string FormatCareMasks(List<EngineFlags> masks)
    {
        var parts = new List<string>(masks.Count);
        bool allEmptyZero = true;
        foreach (var m in masks)
        {
            if (m == null) continue;
            var names = (m.Names ?? Array.Empty<string>()).Where(n => !string.IsNullOrWhiteSpace(n)).ToArray();
            string hex = string.IsNullOrWhiteSpace(m.MaskHex) ? "0x0" : m.MaskHex.Trim();
            if (names.Length > 0)
            {
                allEmptyZero = false;
                parts.Add($"{hex} {string.Join("|", names)}");
            }
            else
            {
                if (!string.Equals(hex, "0x0", StringComparison.OrdinalIgnoreCase))
                    allEmptyZero = false;
                parts.Add(string.Equals(hex, "0x0", StringComparison.OrdinalIgnoreCase) ? "none (0x0)" : hex);
            }
        }
        if (parts.Count == 0) return "none (0x0)";
        return allEmptyZero ? "none (0x0)" : string.Join(" / ", parts);
    }

    private static string CareDetails(UnitCompleteState unit, bool upgrade)
    {
        bool? resources = upgrade ? unit.UpgradeResourcesMet : unit.HealResourcesMet;
        string label = upgrade ? "Upgrade" : "Heal";
        string tags = $", {label}Cost={UnitCarePrice(unit,upgrade)} Money, {label}Selection={UnitCareStatus(unit,upgrade)}" +
            $", {label}ResourcesMet(Strategic)={resources?.ToString() ?? "Unknown"}";
        if (upgrade)
            tags += $", UpgradeRightHere={unit.HasUpgradeRightHere?.ToString() ?? "Unknown"}";
        var masks = upgrade ? unit.UpgradeMasks : unit.HealMasks;
        if (masks?.Count > 0)
            tags += $", {label}Masks=" + FormatCareMasks(masks);
        return tags;
    }
}
