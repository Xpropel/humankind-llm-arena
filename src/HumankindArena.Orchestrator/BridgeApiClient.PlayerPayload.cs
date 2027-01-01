using System.Text;
using System.Text.Json;
using System.Text.Unicode;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public sealed partial class BridgeApiClient
{
    internal static bool CanReadPlayerUtf8(HttpContent content, bool includeHexes, bool replyProbe)
    {
        if (!includeHexes || replyProbe) return false;
        var headers = content.Headers.NonValidated;
        if (headers.TryGetValues("Content-Encoding", out _) ||
            !headers.TryGetValues("Content-Type", out var values) || values.Count != 1)
            return false;

        var type = content.Headers.ContentType;
        return type != null && type.Parameters.Count == 1 &&
            string.Equals(type.MediaType, "application/json", StringComparison.OrdinalIgnoreCase) &&
            (string.Equals(type.CharSet, "utf-8", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(type.CharSet, "\"utf-8\"", StringComparison.OrdinalIgnoreCase));
    }

    internal static bool PlainPlayerUtf8(ReadOnlySpan<byte> bytes) =>
        !bytes.StartsWith(Encoding.UTF8.Preamble) && Utf8.IsValid(bytes);

    // GetAsync has already buffered and bounded the entire decoded response
    // under the client's timeout. Keep that boundary and parse its byte copy
    // directly, without a full UTF-16 string and a second UTF-8 conversion.
    private static async Task<(EmpireCompleteHumanView? View, string Raw)> ReadPlayerPayloadAsync(
        HttpContent content, bool includeHexes, bool replyProbe, CancellationToken ct)
    {
        if (CanReadPlayerUtf8(content, includeHexes, replyProbe))
        {
            byte[] bytes = await content.ReadAsByteArrayAsync(ct);
            if (PlainPlayerUtf8(bytes))
                return (JsonSerializer.Deserialize<EmpireCompleteHumanView>(bytes, ReadOpts), string.Empty);
        }

        // Preserve charset detection, BOM handling, replacement characters and
        // the raw text required for explicit metadata checks on compact probes.
        string raw = await content.ReadAsStringAsync(ct);
        return (JsonSerializer.Deserialize<EmpireCompleteHumanView>(raw, ReadOpts), raw);
    }
}
