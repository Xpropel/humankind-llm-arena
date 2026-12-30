namespace HumankindArena.Orchestrator;

public sealed partial class LlmStreamCallResult
{
    // A provider may generate past the requested limit. Classification happens before tool dispatch.
    public bool? OutputCapExceeded { get; internal set; }
    internal void CheckOutputCap()
    {
        if (MaxOutputTokens <= 0) return;
        if (HasCompletion) OutputCapExceeded = CompletionTokens > MaxOutputTokens;
        else if (ProviderUsage?.Output is string digits && digits.Length != 0 && digits.All(char.IsAsciiDigit))
            OutputCapExceeded = true; // A non-negative integer outside the Int32 range.
    }

    public RequestBudgetCheck? BudgetCheck { get; internal set; }
    public ProviderUsageEvidence? ProviderUsage { get; set; }
    public bool PromptUsageReported { get; set; }
    public bool CompletionUsageReported { get; set; }
    public bool TotalUsageReported { get; set; }

    // Older producers supplied the joint flag only.
    internal bool HasPrompt => UsageReported || PromptUsageReported;
    internal bool HasCompletion => UsageReported || CompletionUsageReported;
}
