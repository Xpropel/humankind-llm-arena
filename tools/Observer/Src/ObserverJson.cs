using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HumankindArena.Observer;

internal static class ObserverJson
{
    internal static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions CompactOpts = new() { WriteIndented = false };

    internal static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidDataException(message);
    }

    internal static JsonObject ReadObject(string path)
    {
        Require(File.Exists(path), "Missing JSON file: " + Path.GetFileName(path));
        byte[] raw = File.ReadAllBytes(path);
        if (path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase))
        {
            using var ms = new MemoryStream(raw);
            using var gz = new GZipStream(ms, CompressionMode.Decompress);
            using var outMs = new MemoryStream();
            gz.CopyTo(outMs);
            raw = outMs.ToArray();
        }
        int off = (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF) ? 3 : 0;
        string text = Utf8NoBom.GetString(raw, off, raw.Length - off);
        JsonNode? node = JsonNode.Parse(text);
        Require(node is JsonObject, "Expected JSON object in " + Path.GetFileName(path));
        return (JsonObject)node!;
    }

    internal static byte[] EncodeBytes(JsonNode node) =>
        Utf8NoBom.GetBytes(node.ToJsonString(CompactOpts));

    internal static void WriteGzip(string path, JsonNode node)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        byte[] payload = EncodeBytes(node);
        using var fs = File.Create(path);
        using var gz = new GZipStream(fs, CompressionLevel.Fastest);
        gz.Write(payload, 0, payload.Length);
    }

    internal static JsonObject Pick(JsonObject source, params string[] keys)
    {
        var dst = new JsonObject();
        foreach (string key in keys)
        {
            if (source.TryGetPropertyValue(key, out JsonNode? val))
            {
                dst[key] = val == null ? (JsonNode?)null : val.DeepClone();
            }
        }
        return dst;
    }

    internal static bool IsExactInt(JsonNode? node, out long value)
    {
        value = 0;
        if (node is not JsonValue jv) return false;
        if (jv.TryGetValue<bool>(out _)) return false;
        if (jv.TryGetValue<long>(out long lv))
        {
            value = lv;
            return true;
        }
        if (jv.TryGetValue<int>(out int iv))
        {
            value = iv;
            return true;
        }
        return false;
    }

    internal static bool IsBool(JsonNode? node, out bool value)
    {
        value = false;
        if (node is JsonValue jv && jv.TryGetValue<bool>(out bool bv))
        {
            value = bv;
            return true;
        }
        return false;
    }

    internal static bool IsStr(JsonNode? node, out string value)
    {
        value = string.Empty;
        if (node is JsonValue jv && jv.TryGetValue<string>(out string? sv) && sv != null)
        {
            value = sv;
            return true;
        }
        return false;
    }

    internal static bool IsNumberExact(JsonNode? node, out decimal? decVal, out double dblVal)
    {
        decVal = null;
        dblVal = 0d;
        if (node is not JsonValue jv) return false;
        if (jv.TryGetValue<bool>(out _)) return false;
        if (jv.TryGetValue<long>(out long lm))
        {
            decVal = lm;
            dblVal = lm;
            return true;
        }
        if (jv.TryGetValue<int>(out int im))
        {
            decVal = im;
            dblVal = im;
            return true;
        }
        if (jv.TryGetValue<double>(out double db))
        {
            if (!double.IsFinite(db)) return false;
            dblVal = db;
            if (jv.TryGetValue<decimal>(out decimal dm))
                decVal = dm;
            else
            {
                try { decVal = Convert.ToDecimal(db, CultureInfo.InvariantCulture); }
                catch (OverflowException) { decVal = null; }
            }
            return true;
        }
        if (jv.TryGetValue<decimal>(out decimal dm2))
        {
            double asDouble = (double)dm2;
            if (!double.IsFinite(asDouble)) return false;
            decVal = dm2;
            dblVal = asDouble;
            return true;
        }
        if (jv.TryGetValue<float>(out float fm))
        {
            if (!float.IsFinite(fm)) return false;
            dblVal = fm;
            try { decVal = Convert.ToDecimal(fm, CultureInfo.InvariantCulture); }
            catch (OverflowException) { decVal = null; }
            return true;
        }
        return false;
    }

    internal static bool IsFiniteDouble(JsonNode? node, out double dblVal) =>
        IsNumberExact(node, out _, out dblVal);

    // Retained solely for callers reading out decimal (pinned by ObserverSelfTest.Projection.cs:124: hugeDec != 0m).
    // New callers should use IsNumberExact or IsFiniteDouble instead of a saturated decimal sentinel.
    internal static bool IsNumber(JsonNode? node, out decimal decVal, out double dblVal)
    {
        decVal = 0m;
        if (!IsNumberExact(node, out decimal? exact, out dblVal)) return false;
        if (exact.HasValue)
        {
            decVal = exact.Value;
            return true;
        }
        // Preserve non-zero sign when a finite float64 overflows decimal; never treat as magnitude.
        decVal = dblVal > 0d ? decimal.MaxValue : (dblVal < 0d ? decimal.MinValue : 0m);
        return true;
    }

    internal static bool IsHex64(string? s)
    {
        if (s == null || s.Length != 64) return false;
        foreach (char c in s)
        {
            bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
            if (!ok) return false;
        }
        return true;
    }

    internal static JsonObject? GetObj(JsonObject? parent, string key) =>
        parent != null && parent.TryGetPropertyValue(key, out JsonNode? n) && n is JsonObject o ? o : null;

    internal static JsonArray? GetArr(JsonObject? parent, string key) =>
        parent != null && parent.TryGetPropertyValue(key, out JsonNode? n) && n is JsonArray a ? a : null;

    internal static string? GetStrOrNull(JsonObject? parent, string key) =>
        parent != null && parent.TryGetPropertyValue(key, out JsonNode? n) && IsStr(n, out string s) ? s : null;

    internal static bool GetBoolOrFalse(JsonObject? parent, string key) =>
        parent != null && parent.TryGetPropertyValue(key, out JsonNode? n) && IsBool(n, out bool b) && b;
}
