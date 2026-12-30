using System.Text.Json;
using System.Text.Json.Nodes;

namespace HumankindArena.WebDashboard;

// Live JSON, replay frames and analytics share the same missing-value semantics.
// A real zero survives. Truncated, invalid and absent readings never become chart data.
internal static class ObservedValue
{
    public static double? Number(JsonNode row, string key)
    {
        var value = row[key] ?? row[char.ToLowerInvariant(key[0]) + key[1..]];
        return value is JsonValue json && json.TryGetValue<double>(out var n) && double.IsFinite(n) ? n : null;
    }

    public static double? Number(ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetDouble(out double n) && double.IsFinite(n))
            return n;
        reader.Skip();
        return null;
    }

    private static int? Whole(double? n) =>
        n is >= 0 and <= int.MaxValue && n == Math.Truncate(n.Value) ? (int)n.Value : null;
    public static int? Count(JsonNode row, string key) => Whole(Number(row, key));
    public static int? Count(ref Utf8JsonReader reader) => Whole(Number(ref reader));
    public static double? Rounded(double? n, int decimals = 0) => n is double d ? Math.Round(d, decimals) : null;
}
