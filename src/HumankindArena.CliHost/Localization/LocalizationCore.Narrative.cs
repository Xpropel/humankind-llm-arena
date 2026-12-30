namespace HumankindArena.CliHost;

public static partial class OfficialEnglishLocalization
{
    public static (string Title, string Description) ResolveNarrativeEvent(
        string? eventDefName, string? rawTitle, string? rawDesc, IReadOnlyList<string>? localizationArgs = null)
    {
        var t = TextTables.Value;
        string def = eventDefName?.Trim() ?? string.Empty;
        string? title = null, desc = null;
        if (!string.IsNullOrEmpty(def))
        {
            if (t.EnByKey.TryGetValue($"%{def}Title", out var tVal)) title = CleanMarkup(tVal);
            if (t.EnByKey.TryGetValue($"%{def}Description", out var dVal)) desc = CleanMarkup(dVal);
        }
        title = FallbackUnresolvedPlaceholder(ApplyNarrativeLocalizationArgs(title ?? TranslateRawText(rawTitle, def), localizationArgs), rawTitle);
        desc = FallbackUnresolvedPlaceholder(ApplyNarrativeLocalizationArgs(desc ?? TranslateRawText(rawDesc, null), localizationArgs), rawDesc);
        return (title, desc);
    }

    public static (string Title, string Description) ResolveNarrativeChoice(
        string? eventDefName, int choiceIndex, string? rawTitle, string? rawDesc, IReadOnlyList<string>? localizationArgs = null)
    {
        var t = TextTables.Value;
        string def = eventDefName?.Trim() ?? string.Empty;
        string? title = null, desc = null;
        if (!string.IsNullOrEmpty(def))
        {
            foreach (var sfx in new[] { $"Choice{choiceIndex + 1:00}", $"Choice{choiceIndex + 1}", $"Choice{choiceIndex:00}", $"Choice{choiceIndex}" })
            {
                if (title == null && t.EnByKey.TryGetValue($"%{def}_{sfx}Title", out var tv)) title = CleanMarkup(tv);
                if (desc == null && t.EnByKey.TryGetValue($"%{def}_{sfx}Description", out var dv)) desc = CleanMarkup(dv);
            }
        }
        title = FallbackUnresolvedPlaceholder(ApplyNarrativeLocalizationArgs(title ?? TranslateRawText(rawTitle, $"Choice {choiceIndex}"), localizationArgs), rawTitle);
        desc = FallbackUnresolvedPlaceholder(ApplyNarrativeLocalizationArgs(desc ?? TranslateRawText(rawDesc, null), localizationArgs), rawDesc);
        return (title, desc);
    }

    private static string ApplyNarrativeLocalizationArgs(string text, IReadOnlyList<string>? localizationArgs)
    {
        if (string.IsNullOrEmpty(text) || localizationArgs == null || localizationArgs.Count == 0 || text.IndexOf('{') < 0)
            return text;
        var t = TextTables.Value;
        string result = text;
        for (int i = 0; i < localizationArgs.Count; i++)
        {
            string rawArg = localizationArgs[i]?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(rawArg)) continue;
            string resolved = rawArg.StartsWith("%", StringComparison.Ordinal)
                ? (t.EnByKey.TryGetValue(rawArg, out string? enVal) && !string.IsNullOrWhiteSpace(enVal)
                    ? CleanMarkup(enVal) : HumanizeIdentifier(rawArg.TrimStart('%')))
                : (ContainsCjk(rawArg) ? ToPureEnglishName(rawArg, null) : CleanMarkup(rawArg));
            if (!string.IsNullOrEmpty(resolved))
                result = result.Replace("{" + i + "}", resolved, StringComparison.Ordinal);
        }
        return result;
    }

    private static string TranslateRawText(string? raw, string? fallback)
    {
        string trimmed = raw?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmed))
            return fallback ?? string.Empty;

        if (!ContainsCjk(trimmed))
            return CleanMarkup(trimmed);

        var t = TextTables.Value;
        if (t.ZhToEn.TryGetValue(trimmed, out string? mapped) && !string.IsNullOrWhiteSpace(mapped))
            return CleanMarkup(mapped);

        return fallback ?? string.Empty;
    }

    private static IEnumerable<string> EnumerateTitleKeys(string def)
    {
        // Map internal Resource01..Resource34 deposit IDs to Strategic01..08 / Luxury11..34
        string mappedRes = NormalizeInternalResourceId(def);
        if (!string.Equals(mappedRes, def, StringComparison.OrdinalIgnoreCase))
        {
            yield return $"%{mappedRes}Title";
            yield return $"%Resource_{mappedRes}Title";
        }

        if (def.StartsWith("Extension_Wondrous_Resource", StringComparison.OrdinalIgnoreCase) &&
            def.Length >= "Extension_Wondrous_Resource".Length + 2)
        {
            string wDigits = def["Extension_Wondrous_Resource".Length..];
            yield return $"%ConstructibleExtension_WondrousLuxury{wDigits}Title";
        }

        yield return $"%{def}Title";
        yield return $"%Constructible{def}Title";
        yield return $"%Constructible_{def}Title";
        yield return $"%ConstructibleInfrastructure_{def}Title";
        yield return $"%National{def}Title";
        yield return $"%Fame_{def}Title";
        yield return $"%Effect_{def}Title";
        yield return $"%{def}";

        if (def.StartsWith("Faction_", StringComparison.OrdinalIgnoreCase))
        {
            string core = def["Faction_".Length..];
            yield return $"%Civilization_{core}Title";
        }
        if (def.StartsWith("Unit_", StringComparison.OrdinalIgnoreCase))
        {
            yield return $"%Land{def}Title";
            yield return $"%Naval{def}Title";
            yield return $"%Air{def}Title";
        }
    }

    public static string FormatRepeatableStatusDurationTag(
        IReadOnlyDictionary<string, (int DefaultDuration, bool IgnoreGameSpeed)>? durations,
        string statusKey)
    {
        if (durations != null && durations.TryGetValue(statusKey, out var info) &&
            info.DefaultDuration > 0 && info.DefaultDuration != int.MaxValue)
            return info.IgnoreGameSpeed
                ? $" ({info.DefaultDuration}t) [fixed duration]"
                : $" ({info.DefaultDuration}t) [Normal-speed base; scaled by GameSpeed]";
        return " [duration unknown; scaled by GameSpeed]";
    }
}
