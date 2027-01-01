using System;
using System.Collections.Generic;
using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static class CivicUnlockedActionHint
{
    private static readonly string[] TimedOps = { "procession", "inquisition", "banish", "sacrifice" };

    public static string FormatUnlockedCityActionHint(
        EmpireCompleteHumanView? view,
        string? civicDefName,
        string? choiceDefName)
    {
        if (string.IsNullOrWhiteSpace(civicDefName) || string.IsNullOrWhiteSpace(choiceDefName))
            return string.Empty;
        var entries = CollectMatches(view, civicDefName.Trim(), choiceDefName.Trim(), includeChoiceLabel: false);
        return entries.Count == 0 ? string.Empty : " [Unlocked " + string.Join("; ", entries) + "]";
    }

    public static string FormatUnlockedCityActionsForDefinition(
        EmpireCompleteHumanView? view,
        string? civicDefName,
        string? choiceDefName)
    {
        if (string.IsNullOrWhiteSpace(civicDefName))
            return string.Empty;
        string? trimmedChoice = string.IsNullOrWhiteSpace(choiceDefName) ? null : choiceDefName.Trim();
        var entries = CollectMatches(view, civicDefName.Trim(), trimmedChoice, includeChoiceLabel: trimmedChoice == null);
        return entries.Count == 0
            ? string.Empty
            : "Own City Unlocked Action(s): " + string.Join("; ", entries);
    }

    private static List<string> CollectMatches(
        EmpireCompleteHumanView? view,
        string civicDefName,
        string? choiceDefName,
        bool includeChoiceLabel)
    {
        var results = new List<string>();
        if (view?.Settlements is not { Count: > 0 } settlements)
            return results;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var settlement in settlements)
        {
            if (settlement == null ||
                !string.Equals(settlement.Status, "City", StringComparison.OrdinalIgnoreCase))
                continue;

            foreach (string op in TimedOps)
            {
                var action = CityActionQuote.For(settlement, op);
                if (!TryParseCivicUnlockSource(action?.UnlockSource, out string unlockCivic, out string unlockChoice))
                    continue;
                if (!string.Equals(unlockCivic, civicDefName, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (choiceDefName != null &&
                    !string.Equals(unlockChoice, choiceDefName, StringComparison.OrdinalIgnoreCase))
                    continue;

                string dedupeKey = unlockChoice + "|" + op;
                if (!seen.Add(dedupeKey))
                    continue;

                var quote = CityActionQuote.Read(view, settlement, op);
                if (quote == null || string.IsNullOrWhiteSpace(quote.TimedEffect))
                    continue;

                string cooldownPart = action!.CooldownDuration is int cd && cd > 0
                    ? $", Cooldown={cd.ToString(CultureInfo.InvariantCulture)}t"
                    : string.Empty;
                string prefix = includeChoiceLabel ? $"`{unlockChoice}` -> " : string.Empty;
                results.Add($"{prefix}`city_admin(op=\"{op}\")`: {quote.TimedEffect}{cooldownPart}");
            }
        }
        return results;
    }

    private static bool TryParseCivicUnlockSource(
        string? unlockSource,
        out string civicName,
        out string choiceName)
    {
        civicName = string.Empty;
        choiceName = string.Empty;
        if (string.IsNullOrWhiteSpace(unlockSource))
            return false;

        string[] parts = unlockSource.Split('|', StringSplitOptions.TrimEntries);
        if (parts.Length < 3 ||
            !string.Equals(parts[0], "CivicDefinition", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(parts[1]) ||
            string.IsNullOrWhiteSpace(parts[2]))
            return false;

        civicName = parts[1];
        choiceName = parts[2];
        return true;
    }
}
