using System.Text.Json;

namespace HumankindArena.Orchestrator;

// Only numeric lexemes from the five supported counters and the relay alias are retained.
// In particular, malformed strings, arbitrary provider fields and error bodies are never copied here.
public sealed record ProviderUsageEvidence(
    string? Input, string? Output, string? Cache, string? Thinking, string? Total,
    string? RelayCache, bool TotalDerived, string[] Issues)
{
    private static JsonElement Field(JsonElement obj, string key) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var field) ? field : default;

    internal static void Read(JsonElement root, LlmStreamCallResult result, bool agyAdapter)
    {
        JsonElement usage = Field(root, "usage");
        if (usage.ValueKind == JsonValueKind.Undefined) return;
        var issues = new List<string>();
        if (usage.ValueKind != JsonValueKind.Object) issues.Add("InvalidUsage");

        int? Count(JsonElement field, string name, out string? raw)
        {
            raw = null;
            if (field.ValueKind == JsonValueKind.Undefined) return null;
            if (field.ValueKind == JsonValueKind.Number)
            {
                string text = field.GetRawText();
                if (text.Length <= 64) raw = text;
                else issues.Add(name + "TooLong");
                if (field.TryGetInt32(out int value) && value >= 0) return value;
            }
            issues.Add("Invalid" + name);
            return null;
        }

        int? input = Count(Field(usage, "prompt_tokens"), "Input", out var rawInput);
        int? output = Count(Field(usage, "completion_tokens"), "Output", out var rawOutput);
        int? total = Count(Field(usage, "total_tokens"), "Total", out var rawTotal);
        var cacheDetails = Field(usage, "prompt_tokens_details");
        var reasoningDetails = Field(usage, "completion_tokens_details");
        int? cache = Count(Field(cacheDetails, "cached_tokens"), "Cache", out var rawCache);
        int? relay = Count(Field(usage, "prompt_cache_hit_tokens"), "RelayCache", out var rawRelay);
        int? thinking = Count(Field(reasoningDetails, "reasoning_tokens"), "Thinking", out var rawThinking);
        if (cache.HasValue && relay.HasValue && cache != relay)
        {
            issues.Add("ConflictingCacheCounts");
            cache = null;
        }
        else if (Field(cacheDetails, "cached_tokens").ValueKind == JsonValueKind.Undefined)
            cache = relay;
        if (cache > input) { issues.Add("CacheExceedsInput"); cache = null; }
        if (thinking > output) { issues.Add("ThinkingExceedsOutput"); thinking = null; }
        if (input.HasValue && output.HasValue && total.HasValue && (long)input.Value + output.Value != total.Value)
        {
            issues.Add("TotalMismatch");
            total = null;
        }
        bool derived = agyAdapter && Field(usage, "total_tokens_derived").ValueKind == JsonValueKind.True;
        result.ProviderUsage = new(rawInput, rawOutput, rawCache, rawThinking, derived ? null : rawTotal,
            rawRelay, derived, issues.ToArray());
        result.PromptUsageReported = input.HasValue;
        result.CompletionUsageReported = output.HasValue;
        result.UsageReported = input.HasValue && output.HasValue;
        result.TotalUsageReported = total.HasValue && !derived;
        result.CacheUsageReported = cache.HasValue;
        result.ReasoningUsageReported = thinking.HasValue;
        if (input.HasValue) result.PromptTokens = input.Value;
        if (output.HasValue) result.CompletionTokens = output.Value;
        if (total.HasValue) result.TotalTokens = total.Value;
        if (cache.HasValue) result.CachedTokens = cache.Value;
        if (thinking.HasValue) result.ReasoningTokens = thinking.Value;
    }
}
