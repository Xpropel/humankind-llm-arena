using System.Text.RegularExpressions;

namespace HumankindArena.CliHost;

public static partial class OfficialEnglishLocalization
{
    private static readonly Regex InternalBookkeepingFormulaRegex = new(
        @"(?:^|\s)(?:[+\-]?\d+(?:\.\d+)?%?\s+)?(?:ExtensionDistrictsCount|MaxLifeTimeBeforeDecay|VisionHeight)\b" +
        @"|^\s*(?:TotalOutput|ResourceAccessProduced)\s*[+\-*/=]" +
        @"|\bSource\.[A-Za-z_][A-Za-z0-9_]*\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex RedundantStatEchoRegex = new(
        @"\bFortification\s+(District\s+Fortification)\b" +
        @"|\bMovement\s+Speed\s+(Naval\s+Movement\s+Speed)\b" +
        @"|\bWorkplace\s+slot\s+((?:Farmers|Workers|Traders|Researchers)\s+Slots?)\b" +
        @"|\bCombat\s+Strength\s+((?:Naval|Land|Anti-Air)\s+Combat\s+Strength)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// Defensively detects raw internal engine-bookkeeping simulation formula lines
    /// (such as <c>ExtensionDistrictsCount +1</c>, <c>MaxLifeTimeBeforeDecay +20</c>,
    /// <c>VisionHeight +1</c>, <c>TotalOutput +Source...</c>, <c>ResourceAccessProduced +Source...</c>,
    /// or raw <c>Source.*</c> references) so constructible, wonder, and manufactory panels never leak them.
    /// </summary>
    public static bool IsInternalBookkeepingFormulaLine(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return false;
        return InternalBookkeepingFormulaRegex.IsMatch(line);
    }

    /// <summary>
    /// Cleans redundant district/stat yield prefixes (e.g. <c>Food Farmers Quarter</c> -&gt; <c>Farmers Quarter</c>,
    /// <c>Fortification District Fortification</c> -&gt; <c>District Fortification</c>,
    /// <c>Movement Speed Naval Movement Speed</c> -&gt; <c>Naval Movement Speed</c>,
    /// <c>Workplace slot Farmers Slot</c> -&gt; <c>Farmers Slot</c>).
    /// </summary>
    internal static string CleanRedundantStatEchoes(string text)
    {
        if (string.IsNullOrEmpty(text))
            return text;
        return RedundantStatEchoRegex.Replace(text, m =>
        {
            for (int i = 1; i < m.Groups.Count; i++)
                if (m.Groups[i].Success) return m.Groups[i].Value;
            return m.Value;
        });
    }

    /// <summary>
    /// Filters out internal bookkeeping formula lines and cleans redundant plain district/stat echoes
    /// on a single live effect line. Returns null when the line is empty or pure internal bookkeeping.
    /// </summary>
    public static string? SanitizeLiveEffectLine(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        string trimmed = raw.Trim();
        if (IsInternalBookkeepingFormulaLine(trimmed))
            return null;
        string cleaned = CleanRedundantDistrictYieldEcho(trimmed);
        return string.IsNullOrWhiteSpace(cleaned) ? null : cleaned;
    }

    private static string? ResolveReligionBonusTitle(string clean, IReadOnlyDictionary<string, string>? lookup)
    {
        if (!clean.StartsWith("Effect_ReligionBonus_", StringComparison.OrdinalIgnoreCase))
            return null;
        string tail = clean["Effect_ReligionBonus_".Length..];
        var m = Regex.Match(tail, @"^(Tier\d+_Tenet\d+)(?:_(.*))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (m.Success)
        {
            string tenetKey = "ReligionTenet_" + m.Groups[1].Value;
            string? title = TryResolveShortLocTitle(lookup, $"%{tenetKey}Title", $"%{tenetKey}") ?? ResolveOfficialTitle(tenetKey);
            string suffix = m.Groups[2].Success ? SplitPascalCase(m.Groups[2].Value) : string.Empty;
            if (!string.IsNullOrWhiteSpace(title) &&
                !title.Equals(tenetKey, StringComparison.OrdinalIgnoreCase) &&
                !title.StartsWith("ReligionTenet_", StringComparison.OrdinalIgnoreCase))
            {
                return suffix.Length > 0 ? $"{title} — {suffix}" : title;
            }
            string prettyTier = SplitPascalCase(m.Groups[1].Value);
            return suffix.Length > 0 ? $"Religion Tenet ({prettyTier}, {suffix})" : $"Religion Tenet ({prettyTier})";
        }
        return $"Religion Bonus: {SplitPascalCase(tail)}";
    }
}
