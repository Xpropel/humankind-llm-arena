using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    private static string FormatSharedProjectCityEligibility(
        EmpireCompleteHumanView view,
        EmpireWideConstructionDto ew)
    {
        if (ew.EmpireIndex != view.Meta.EmpireIndex ||
            string.IsNullOrWhiteSpace(ew.ParticipationDefinitionName) ||
            view.Settlements == null || view.Settlements.Count == 0)
            return string.Empty;

        string partDef = ew.ParticipationDefinitionName;
        var participating = ew.ParticipatingSettlementGuids != null
            ? new HashSet<ulong>(ew.ParticipatingSettlementGuids)
            : null;
        var eligible = new List<string>();
        var blockedByFlag = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        int totalBlocked = 0;

        foreach (var city in view.Settlements)
        {
            if (city == null || !string.Equals(city.Status, "City", StringComparison.OrdinalIgnoreCase) ||
                city.AvailableConstructions == null ||
                (participating != null && participating.Contains(city.SettlementGuid)) ||
                (city.ConstructionQueue != null && city.ConstructionQueue.Any(q => q != null &&
                    string.Equals(q.DefinitionName, partDef, StringComparison.Ordinal))))
                continue;

            var item = city.AvailableConstructions.FirstOrDefault(a =>
                a != null && a.IsSharedParticipation != false &&
                string.Equals(a.DefinitionName, partDef, StringComparison.Ordinal));
            if (item == null) continue;

            string cityLabel = MapIdentity.Name(city.Name, $"City_{city.SettlementGuid.ToString(CultureInfo.InvariantCulture)}");
            if (item.IsAvailable)
            {
                eligible.Add(cityLabel);
            }
            else
            {
                totalBlocked++;
                string flag = !string.IsNullOrWhiteSpace(item.FullFailureFlags) &&
                              !item.FullFailureFlags.Equals("None", StringComparison.OrdinalIgnoreCase)
                    ? item.FullFailureFlags.Trim()
                    : (!string.IsNullOrWhiteSpace(item.FailureFlags) &&
                       !item.FailureFlags.Equals("None", StringComparison.OrdinalIgnoreCase)
                        ? item.FailureFlags.Trim()
                        : "Unavailable");
                if (!blockedByFlag.TryGetValue(flag, out var list))
                {
                    list = new List<string>();
                    blockedByFlag[flag] = list;
                }
                list.Add(cityLabel);
            }
        }

        if (eligible.Count == 0 && totalBlocked == 0)
            return string.Empty;

        var parts = new List<string>(2);
        if (eligible.Count > 0)
            parts.Add($"Eligible: {string.Join(", ", eligible)}");
        if (totalBlocked > 0)
        {
            string noun = totalBlocked == 1 ? "city" : "cities";
            if (blockedByFlag.Count == 1)
            {
                var only = blockedByFlag.First();
                parts.Add($"Blocked: {totalBlocked} {noun} [{only.Key}] ({string.Join(", ", only.Value)})");
            }
            else
            {
                string breakdown = string.Join(", ", blockedByFlag
                    .OrderByDescending(kv => kv.Value.Count)
                    .ThenBy(kv => kv.Key, StringComparer.Ordinal)
                    .Select(kv => $"{kv.Value.Count} [{kv.Key}] ({string.Join(", ", kv.Value)})"));
                parts.Add($"Blocked: {totalBlocked} {noun} ({breakdown})");
            }
        }
        return " | " + string.Join("; ", parts);
    }
}
