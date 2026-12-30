using System.Text;
using System.Text.Json;

namespace HumankindArena.Orchestrator.Tools;

/// <summary>
/// v0.6.7 (O-H2): semantically-safe compaction of HISTORICAL tool-call argument JSON, hosted next to
/// <see cref="ContinuationPromptBudget"/> (file split keeps <c>WonderPlacementEnricher.cs</c> under the 1,000-line cap).
///
/// The v0.6.6 continuation budget replaced old argument payloads with <c>{"_elided":…}</c>, which is JSON-Schema-invalid
/// (the schema's required fields vanish) and can make the next chat-completions request fail. This helper instead
/// re-serialises the argument document as VALID JSON with the SAME object keys / array shapes / scalar types and only
/// shortens over-long STRING values (with an in-string elision marker), so a schema validator still sees the original
/// argument names/types. Non-JSON payloads are never rewritten (an invalid payload cannot be made schema-valid locally).
/// </summary>
internal static class ContinuationArgumentCompaction
{
    /// <summary>Arguments shorter than this are never worth a JSON re-serialisation round-trip.</summary>
    internal const int MinCompressibleChars = 400;

    /// <summary>Compact in-string elision marker (v0.6.8 / V67-M4) so multi-field JSON payloads converge cleanly.</summary>
    private const string ElisionMarker = "…[elided]";

    /// <summary>
    /// Attempts to shrink <paramref name="argumentsJson"/> while keeping it valid JSON. Returns false (caller must leave
    /// the value untouched) when the payload is not valid JSON or cannot be made strictly shorter.
    /// </summary>
    internal static bool TryCompressArgumentsJson(string argumentsJson, out string compressed)
    {
        compressed = argumentsJson;
        if (string.IsNullOrEmpty(argumentsJson) || argumentsJson.Length <= MinCompressibleChars)
            return false;
        try
        {
            using var doc = JsonDocument.Parse(argumentsJson);
            int stringCap = Math.Clamp(argumentsJson.Length / 4, 32, 2_048);
            var sb = new StringBuilder(Math.Max(64, argumentsJson.Length / 2));
            if (!TryWriteCompressedJsonElement(doc.RootElement, sb, stringCap, 0))
                return false;
            compressed = sb.ToString();
            return compressed.Length < argumentsJson.Length;
        }
        catch (JsonException ex)
        {
            // Malformed JSON: never rewrite it locally (an invalid payload cannot be made schema-valid by guessing).
            Console.Error.WriteLine($"[ArgumentCompaction] Skipping malformed JSON: {ex.Message}");
            return false;
        }
    }

    private static bool TryWriteCompressedJsonElement(JsonElement element, StringBuilder sb, int stringCap, int depth)
    {
        if (depth > 16)
        {
            try { sb.Append(element.GetRawText()); }
            catch (InvalidOperationException ex)
            {
                Console.Error.WriteLine($"[ArgumentCompaction] Raw JSON extraction failed at depth {depth}: {ex.Message}");
                return false;
            }
            return true;
        }
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
            {
                sb.Append('{');
                bool first = true;
                foreach (var prop in element.EnumerateObject())
                {
                    if (!first) sb.Append(',');
                    first = false;
                    AppendJsonString(sb, prop.Name, 0); // keys are semantic identities: never truncated
                    sb.Append(':');
                    if (!TryWriteCompressedJsonElement(prop.Value, sb, stringCap, depth + 1))
                        return false;
                }
                sb.Append('}');
                return true;
            }
            case JsonValueKind.Array:
            {
                sb.Append('[');
                bool first = true;
                foreach (var item in element.EnumerateArray())
                {
                    if (!first) sb.Append(',');
                    first = false;
                    if (!TryWriteCompressedJsonElement(item, sb, stringCap, depth + 1))
                        return false;
                }
                sb.Append(']');
                return true;
            }
            case JsonValueKind.String:
                AppendJsonString(sb, element.GetString() ?? string.Empty, stringCap);
                return true;
            case JsonValueKind.Undefined:
                return false;
            default:
                sb.Append(element.GetRawText());
                return true;
        }
    }

    /// <summary>Appends a JSON string literal; <paramref name="cap"/> &lt;= 0 means "no value cap" (object keys).</summary>
    private static void AppendJsonString(StringBuilder sb, string value, int cap)
    {
        string text = value;
        if (cap > 0)
        {
            // v0.6.8 (V67-M4): target per-string shrinkage (half of each field, bounded by stringCap and floor 32)
            // and only elide when strictly shorter, so multi-field payloads (like save_notes) converge without stalling.
            int cut = Math.Max(32, Math.Min(cap, text.Length / 2 - ElisionMarker.Length));
            if (cut > 1 && cut < text.Length && char.IsHighSurrogate(text[cut - 1]))
                cut--; // never split a surrogate pair (invalid JSON)
            if (cut + ElisionMarker.Length < text.Length)
                text = text[..cut] + ElisionMarker;
        }
        sb.Append('"');
        foreach (char ch in text)
        {
            switch (ch)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (ch < 0x20)
                        sb.Append("\\u").Append(((int)ch).ToString("x4", System.Globalization.CultureInfo.InvariantCulture));
                    else
                        sb.Append(ch);
                    break;
            }
        }
        sb.Append('"');
    }
}
