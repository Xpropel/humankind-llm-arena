using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    private static bool IsResourceExtractorConstructible(AvailableConstructionDto? d)
    {
        if (d == null || string.IsNullOrWhiteSpace(d.DefinitionName)) return false;
        if (d.ExtractResource.HasValue) return d.ExtractResource.Value;
        return d.DefinitionName.StartsWith("Extension_Base_Luxury", StringComparison.OrdinalIgnoreCase) ||
               d.DefinitionName.StartsWith("Extension_Base_Strategic", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsWondrousExtractorConstructible(AvailableConstructionDto? d)
    {
        if (d == null || string.IsNullOrWhiteSpace(d.DefinitionName)) return false;
        if (d.IsWondrous.HasValue) return d.IsWondrous.Value;
        return d.DefinitionName.StartsWith("Extension_Wondrous_", StringComparison.OrdinalIgnoreCase);
    }

    private static string ResolveExtractorDefinitionForTechLockedDeposit(
        SettlementCompleteState city,
        EmpireCompleteHumanView view,
        EmpireResourceStateDto resource,
        string normRes,
        IEnumerable<ResourceDepositDto> deposits)
    {
        const StringComparison cmp = StringComparison.OrdinalIgnoreCase;
        var tileSet = deposits.Where(d => d != null && d.TileIndex >= 0).Select(d => d.TileIndex).ToHashSet();

        // 1. Native DepositDevelopmentOptions.ExtractorDefinitionName on this city
        if (city.DepositDevelopmentOptions is { Count: > 0 })
        {
            var depMatch = city.DepositDevelopmentOptions.FirstOrDefault(o =>
                o != null && !string.IsNullOrWhiteSpace(o.ExtractorDefinitionName) &&
                (tileSet.Contains(o.TileIndex) ||
                 string.Equals(o.NormalizedResourceId, normRes, cmp) ||
                 string.Equals(o.ResourceName, resource.Name, cmp) ||
                 string.Equals(o.ResourceName, resource.MapResourceName, cmp)));
            if (depMatch != null)
                return depMatch.ExtractorDefinitionName.Trim();
        }

        // 2. Native AvailableConstructions metadata (ExtractResource + ExtractorResourceName / ExtractorPoiConstraint)
        foreach (var st in view.Settlements ?? Enumerable.Empty<SettlementCompleteState>())
        {
            if (st?.AvailableConstructions == null) continue;
            foreach (var ac in st.AvailableConstructions)
            {
                if (ac == null || ac.ExtractResource != true || ac.IsWondrous == true || string.IsNullOrWhiteSpace(ac.DefinitionName))
                    continue;
                if (!string.IsNullOrWhiteSpace(ac.ExtractorResourceName))
                {
                    string acRes = ac.ExtractorResourceName.Trim();
                    string acNorm = OfficialEnglishLocalization.NormalizeInternalResourceId(acRes);
                    if (string.Equals(acRes, resource.Name, cmp) ||
                        string.Equals(acRes, resource.MapResourceName, cmp) ||
                        string.Equals(acNorm, normRes, cmp))
                        return ac.DefinitionName.Trim();
                }
                else if (!resource.IsStrategic &&
                         !string.IsNullOrWhiteSpace(ac.ExtractorPoiConstraint) &&
                         ac.ExtractorPoiConstraint.Contains("Luxury", cmp))
                {
                    return ac.DefinitionName.Trim();
                }
            }
        }

        // 3. Legacy archive fallback when native extractor fields are absent
        return normRes.StartsWith("Strategic", cmp) ? ("Extension_Base_" + normRes) : "Extension_Base_Luxury";
    }

    /// <summary>
    /// Truncates multi-clause or single-sentence catalog effect text strictly at item/clause/sentence
    /// boundaries so SAM / infrastructure descriptions are never sliced mid-sentence or mid-word.
    /// </summary>
    private static string TruncateCatalogClausesCleanly(IReadOnlyList<string> cleanedLines, int maxChars)
    {
        if (cleanedLines == null || cleanedLines.Count == 0) return string.Empty;
        string joined = string.Join("; ", cleanedLines);
        int softSentenceLimit = Math.Max(maxChars, 320);
        if (joined.Length <= maxChars) return joined;

        // If a single mechanical line/sentence fits within the generous sentence cap, keep it intact!
        if (cleanedLines.Count == 1 && joined.Length <= softSentenceLimit)
            return joined;

        // Pack complete items first without slicing mid-item.
        var kept = new List<string>(cleanedLines.Count);
        int len = 0;
        foreach (string item in cleanedLines)
        {
            int added = kept.Count == 0 ? item.Length : item.Length + 2;
            if (kept.Count > 0 && len + added > maxChars)
                break;
            if (kept.Count == 0 && item.Length > softSentenceLimit)
                return TruncateSingleCatalogTextCleanly(item, softSentenceLimit);
            kept.Add(item);
            len += added;
        }
        if (kept.Count == cleanedLines.Count)
            return string.Join("; ", kept);
        return string.Join("; ", kept) + $" (+{cleanedLines.Count - kept.Count} more)";
    }

    private static string TruncateSingleCatalogTextCleanly(string text, int maxChars)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        int softSentenceLimit = Math.Max(maxChars, 320);
        if (text.Length <= maxChars) return text;

        // If the text is a single mechanical sentence/clause up to softSentenceLimit, preserve it whole.
        int semiIdx = text.IndexOf("; ", StringComparison.Ordinal);
        int sentIdx = text.IndexOf(". ", StringComparison.Ordinal);
        if (text.Length <= softSentenceLimit && (semiIdx < 0 || semiIdx > maxChars) && (sentIdx < 0 || sentIdx > maxChars))
            return text;

        // Prefer cutting at a complete sentence (". ") or semicolon clause ("; ") inside softSentenceLimit.
        int bestBoundary = -1;
        int searchLimit = Math.Min(text.Length - 1, Math.Max(maxChars, 260));
        for (int i = searchLimit; i >= Math.Max(24, maxChars / 2); i--)
        {
            if (text[i] == ';' && (i + 1 >= text.Length || text[i + 1] == ' '))
            {
                bestBoundary = i;
                break;
            }
            if (text[i] == '.' && (i + 1 >= text.Length || text[i + 1] == ' ') && (i == 0 || !char.IsDigit(text[i - 1])))
            {
                bestBoundary = i + 1;
                break;
            }
        }
        if (bestBoundary > 0)
        {
            string head = text[..bestBoundary].TrimEnd(' ', ',', ';');
            return bestBoundary >= text.Length ? head : head + "…";
        }
        return TruncateAtCleanBoundary(text, Math.Max(maxChars, 220));
    }
}
