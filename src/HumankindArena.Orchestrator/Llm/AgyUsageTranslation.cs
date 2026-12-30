using System.Text.Json;

namespace HumankindArena.Orchestrator.Llm;

internal static class AgyUsageTranslation
{
    // Transport the exact numeric value even when it cannot be used for aggregation.
    // An invalid non-number is represented by null. Never forward arbitrary text.
    internal static Dictionary<string, object> Convert(JsonElement source)
    {
        var usage = new Dictionary<string, object>();
        static JsonElement Safe(JsonElement value) => value.ValueKind == JsonValueKind.Number &&
            value.GetRawText().Length <= 64 ? value.Clone() : JsonSerializer.SerializeToElement<object?>(null);
        bool hasInput = source.TryGetProperty("input_tokens", out var input);
        bool hasOutput = source.TryGetProperty("output_tokens", out var output);
        if (hasInput) usage["prompt_tokens"] = Safe(input);
        if (hasOutput) usage["completion_tokens"] = Safe(output);
        if (source.TryGetProperty("cache_read_tokens", out var cache))
            usage["prompt_tokens_details"] = new { cached_tokens = Safe(cache) };
        if (source.TryGetProperty("thinking_tokens", out var thinking))
            usage["completion_tokens_details"] = new { reasoning_tokens = Safe(thinking) };
        if (source.TryGetProperty("total_tokens", out var total)) usage["total_tokens"] = Safe(total);
        else if (hasInput && hasOutput && input.ValueKind == JsonValueKind.Number && output.ValueKind == JsonValueKind.Number &&
            input.TryGetInt32(out int i) && output.TryGetInt32(out int o) && i >= 0 && o >= 0 && (long)i + o <= int.MaxValue)
        {
            usage["total_tokens"] = i + o;
            usage["total_tokens_derived"] = true;
        }
        return usage;
    }
}
