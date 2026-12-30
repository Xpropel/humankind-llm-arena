namespace HumankindArena.Orchestrator;

public sealed class UsageDetailSummary
{
    public long NoUsage { get; set; }
    public long PartialUsage { get; set; }
    public long NoDetails { get; set; }
    public long CacheOnly { get; set; }
    public long ReasoningOnly { get; set; }
    public long Invalid { get; set; }
    public long BothReported { get; set; }
    public long Eligible { get; set; }
    public long BothZero { get; set; }

    // Never count old integer defaults as evidence. Both the flags and values must be present.
    public static string Classify(LlmCallAuditRecord row)
    {
        if (row.ProviderUsage?.Issues?.Length > 0 || row.CacheUsageReported &&
            (row.CachedTokens is null or < 0 || row.CachedTokens > row.PromptTokens) ||
            row.ReasoningUsageReported && (row.ReasoningTokens is null or < 0 || row.ReasoningTokens > row.CompletionTokens))
            return nameof(Invalid);
        if (!row.UsageReported)
            return row.PromptUsageReported || row.CompletionUsageReported || row.CacheUsageReported || row.ReasoningUsageReported
                ? nameof(PartialUsage) : nameof(NoUsage);
        if (row.CacheUsageReported && row.ReasoningUsageReported) return nameof(BothReported);
        if (row.CacheUsageReported) return nameof(CacheOnly);
        if (row.ReasoningUsageReported) return nameof(ReasoningOnly);
        return nameof(NoDetails);
    }

    public static bool? Evaluate(LlmCallAuditRecord row) =>
        row.BudgetMode != null && Classify(row) == nameof(BothReported)
            ? row.Round > 1 && row.Succeeded && row.CachedTokens == 0 && row.ReasoningTokens == 0
            : null;

    public void Add(LlmCallAuditRecord row)
    {
        switch (Classify(row))
        {
            case nameof(NoUsage): NoUsage++; break;
            case nameof(PartialUsage): PartialUsage++; break;
            case nameof(NoDetails): NoDetails++; break;
            case nameof(CacheOnly): CacheOnly++; break;
            case nameof(ReasoningOnly): ReasoningOnly++; break;
            case nameof(Invalid): Invalid++; break;
            case nameof(BothReported):
                BothReported++;
                if (row.BudgetMode != null && row.Succeeded && row.Round > 1)
                {
                    Eligible++;
                    if (Evaluate(row) == true) BothZero++;
                }
                break;
        }
    }
}

public sealed partial class MatchManifestRecord
{
    public UsageDetailSummary UsageDetails { get; set; } = new();
    public Dictionary<string, BudgetOutcomeCounts> BudgetOutcomes { get; set; } = new();
    internal void AccumulateUsage(LlmCallAuditRecord row)
    {
        TransportAccounting.Observe(row);
        UsageDetails.Add(row);
        if (row.PromptTokens is int prompt) TotalPromptTokens += prompt;
        if (row.CompletionTokens is int completion) TotalCompletionTokens += completion;
        if (row.ReasoningTokens is int reasoning) TotalReasoningTokens += reasoning;
        if (row.CachedTokens is int cache) TotalCachedTokens += cache;
        if (row.BudgetCheck is not { } check) return;
        if (!BudgetOutcomes.TryGetValue(check.Mode, out var counts)) BudgetOutcomes[check.Mode] = counts = new();
        counts.Candidates++;
        if (row.FinalTransportStage == "BudgetPreflight") counts.BlockedBeforeSend++;
        if (check.RemainingInput < 0) counts.ActualInputExceeded++;
        if (check.RemainingWithReserve < 0) counts.ContextWithReserveExceeded++;
        if (row.Succeeded) counts.Accepted++;
        if (check.PostflightViolation == "BudgetUsageUnverified") counts.IncompleteUsage++;
    }
}

public sealed class BudgetOutcomeCounts
{
    public long Candidates { get; set; }
    public long BlockedBeforeSend { get; set; }
    public long ActualInputExceeded { get; set; }
    public long ContextWithReserveExceeded { get; set; }
    public long Accepted { get; set; }
    public long IncompleteUsage { get; set; }
}
