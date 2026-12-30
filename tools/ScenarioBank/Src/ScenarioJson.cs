using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// Shared strict JSON, symlink, hashing, and typed-node helpers for ScenarioBank C# ports.
/// Rejects duplicate JSON object keys (matching Python control_audit.unique) and avoids
/// Newtonsoft/System.Text.Json silent numeric coercion bugs.
/// </summary>
internal static class ScenarioJson
{
    internal static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    internal static readonly JsonSerializerOptions CompactJson = new()
    {
        WriteIndented = false,
        TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver()
    };
    internal static readonly JsonSerializerOptions IndentedJson = new()
    {
        WriteIndented = true,
        TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver()
    };

    internal static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidDataException(message);
    }

    internal static void NoSymlink(string path)
    {
        if (File.Exists(path))
        {
            var fi = new FileInfo(path);
            Require(!fi.Attributes.HasFlag(FileAttributes.ReparsePoint) && fi.LinkTarget == null,
                "indirect audit file: " + fi.Name);
        }
        else if (Directory.Exists(path))
        {
            var di = new DirectoryInfo(path);
            Require(!di.Attributes.HasFlag(FileAttributes.ReparsePoint) && di.LinkTarget == null,
                "indirect directory: " + di.Name);
        }
    }

    internal static byte[] ReadAllBytesNoSymlink(string path)
    {
        NoSymlink(path);
        return File.ReadAllBytes(path);
    }

    internal static byte[] DecompressGzipNoSymlink(string path)
    {
        byte[] raw = ReadAllBytesNoSymlink(path);
        using var ms = new MemoryStream(raw);
        using var gz = new GZipStream(ms, CompressionMode.Decompress);
        using var outMs = new MemoryStream();
        gz.CopyTo(outMs);
        return outMs.ToArray();
    }

    internal static ReadOnlySpan<byte> StripUtf8Bom(ReadOnlySpan<byte> raw) =>
        raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF
            ? raw.Slice(3)
            : raw;

    internal static JsonNode? ParseStrict(ReadOnlySpan<byte> raw, bool rejectDuplicateKeys = true, bool exactDecimals = false)
    {
        ReadOnlySpan<byte> clean = StripUtf8Bom(raw);
        var reader = new Utf8JsonReader(clean, new JsonReaderOptions
        {
            AllowTrailingCommas = false,
            CommentHandling = JsonCommentHandling.Disallow
        });
        Require(reader.Read(), "Empty JSON input");
        JsonNode? root = ReadValue(ref reader, rejectDuplicateKeys, exactDecimals);
        Require(!reader.Read(), "Trailing data after JSON document");
        return root;
    }

    internal static JsonObject ReadStrictObject(string path, bool rejectDuplicateKeys = true, bool exactDecimals = false)
    {
        byte[] raw = ReadAllBytesNoSymlink(path);
        JsonNode? node = ParseStrict(raw, rejectDuplicateKeys, exactDecimals);
        if (node is not JsonObject obj)
            throw new InvalidDataException("Expected JSON object in " + Path.GetFileName(path));
        return obj;
    }

    internal static JsonObject ReadStrictObjectFromBytes(ReadOnlySpan<byte> raw, bool rejectDuplicateKeys = true, bool exactDecimals = false)
    {
        JsonNode? node = ParseStrict(raw, rejectDuplicateKeys, exactDecimals);
        if (node is not JsonObject obj)
            throw new InvalidDataException("Expected JSON object");
        return obj;
    }

    internal static List<JsonObject> ReadJsonLines(string path, bool rejectDuplicateKeys = true, bool optional = false)
    {
        if (optional && !File.Exists(path))
            return new List<JsonObject>();
        NoSymlink(path);
        string text = Utf8NoBom.GetString(StripUtf8Bom(File.ReadAllBytes(path)));
        var rows = new List<JsonObject>();
        foreach (string line in text.Split('\n'))
        {
            string trimmed = line.Trim();
            if (trimmed.Length == 0) continue;
            byte[] lineBytes = Utf8NoBom.GetBytes(trimmed);
            rows.Add(ReadStrictObjectFromBytes(lineBytes, rejectDuplicateKeys));
        }
        return rows;
    }

    private static JsonNode? ReadValue(ref Utf8JsonReader reader, bool rejectDuplicateKeys, bool exactDecimals)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.StartObject:
            {
                var obj = new JsonObject();
                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    Require(reader.TokenType == JsonTokenType.PropertyName, "Expected property name");
                    string key = reader.GetString() ?? throw new InvalidDataException("Null property name");
                    if (rejectDuplicateKeys && obj.ContainsKey(key))
                        throw new InvalidDataException("duplicate property in player evidence");
                    Require(reader.Read(), "Unexpected end of JSON object");
                    obj[key] = ReadValue(ref reader, rejectDuplicateKeys, exactDecimals);
                }
                Require(reader.TokenType == JsonTokenType.EndObject, "Unterminated JSON object");
                return obj;
            }
            case JsonTokenType.StartArray:
            {
                var arr = new JsonArray();
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                    arr.Add(ReadValue(ref reader, rejectDuplicateKeys, exactDecimals));
                Require(reader.TokenType == JsonTokenType.EndArray, "Unterminated JSON array");
                return arr;
            }
            case JsonTokenType.String:
                return JsonValue.Create(reader.GetString());
            case JsonTokenType.True:
                return JsonValue.Create(true);
            case JsonTokenType.False:
                return JsonValue.Create(false);
            case JsonTokenType.Null:
                return null;
            case JsonTokenType.Number:
                return ReadNumber(ref reader, exactDecimals);
            default:
                throw new InvalidDataException("Unexpected JSON token: " + reader.TokenType);
        }
    }

    private static JsonValue ReadNumber(ref Utf8JsonReader reader, bool exactDecimals)
    {
        string raw = Encoding.UTF8.GetString(reader.ValueSpan);
        bool isIntLexeme = raw.IndexOfAny(new[] { '.', 'e', 'E' }) < 0;
        if (isIntLexeme)
        {
            if (reader.TryGetInt64(out long lv)) return JsonValue.Create(lv);
            if (reader.TryGetUInt64(out ulong ulv)) return JsonValue.Create(ulv);
        }
        if (exactDecimals && decimal.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal dm))
            return JsonValue.Create(dm);
        if (reader.TryGetDouble(out double dv) && double.IsFinite(dv))
            return JsonValue.Create(dv);
        throw new InvalidDataException("Non-finite or unsupported JSON number: " + raw);
    }

    internal static bool IsExactInt(JsonNode? node, out long value)
    {
        value = 0L;
        if (node is not JsonValue jv) return false;
        if (jv.TryGetValue<bool>(out _)) return false;
        if (jv.TryGetValue<long>(out long lv)) { value = lv; return true; }
        if (jv.TryGetValue<int>(out int iv)) { value = iv; return true; }
        if (jv.TryGetValue<ulong>(out ulong ulv) && ulv <= long.MaxValue) { value = (long)ulv; return true; }
        if (jv.TryGetValue<uint>(out uint uiv)) { value = uiv; return true; }
        return false;
    }

    internal static bool IsBool(JsonNode? node, out bool value)
    {
        value = false;
        if (node is JsonValue jv && jv.TryGetValue<bool>(out bool bv)) { value = bv; return true; }
        return false;
    }

    internal static bool IsStr(JsonNode? node, out string value)
    {
        value = string.Empty;
        if (node is JsonValue jv && jv.TryGetValue<string>(out string? sv) && sv != null) { value = sv; return true; }
        return false;
    }

    internal static bool IsNumber(JsonNode? node, out double dblVal)
    {
        dblVal = 0d;
        if (node is not JsonValue jv) return false;
        if (jv.TryGetValue<bool>(out _)) return false;
        if (jv.TryGetValue<double>(out double db) && double.IsFinite(db)) { dblVal = db; return true; }
        if (jv.TryGetValue<float>(out float fl) && float.IsFinite(fl)) { dblVal = fl; return true; }
        if (jv.TryGetValue<decimal>(out decimal dm)) { dblVal = (double)dm; return double.IsFinite(dblVal); }
        if (jv.TryGetValue<long>(out long lm)) { dblVal = lm; return true; }
        if (jv.TryGetValue<int>(out int im)) { dblVal = im; return true; }
        if (jv.TryGetValue<ulong>(out ulong ulm)) { dblVal = ulm; return true; }
        if (jv.TryGetValue<uint>(out uint uim)) { dblVal = uim; return true; }
        return false;
    }

    internal static bool IsHex64(string? s, bool upperOnly = false)
    {
        if (s == null || s.Length != 64) return false;
        foreach (char c in s)
        {
            bool digit = c >= '0' && c <= '9';
            bool upper = c >= 'A' && c <= 'F';
            bool lower = c >= 'a' && c <= 'f';
            if (upperOnly ? !(digit || upper) : !(digit || upper || lower)) return false;
        }
        return true;
    }

    internal static bool IsHexLower(string? s, int length)
    {
        if (s == null || s.Length != length) return false;
        foreach (char c in s)
        {
            bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f');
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

    internal static JsonNode? Prop(JsonObject? parent, string key) =>
        parent != null && parent.TryGetPropertyValue(key, out JsonNode? n) ? n : null;

    internal static JsonNode? CloneOrNull(JsonNode? node) => node == null ? null : node.DeepClone();

    internal static bool SameJson(JsonNode? a, JsonNode? b)
    {
        if (a == null && b == null) return true;
        if (a == null || b == null) return false;
        if (a is JsonObject ao && b is JsonObject bo)
        {
            if (ao.Count != bo.Count) return false;
            foreach (var kv in ao)
            {
                if (!bo.TryGetPropertyValue(kv.Key, out JsonNode? bv) || !SameJson(kv.Value, bv))
                    return false;
            }
            return true;
        }
        if (a is JsonArray aa && b is JsonArray ba)
        {
            if (aa.Count != ba.Count) return false;
            for (int i = 0; i < aa.Count; i++)
                if (!SameJson(aa[i], ba[i])) return false;
            return true;
        }
        if (a is JsonValue && b is JsonValue)
            return a.ToJsonString(CompactJson) == b.ToJsonString(CompactJson);
        return false;
    }

    internal static string Sha256HexLower(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    internal static string Sha256HexUpper(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    internal static string Sha256Utf8Upper(string text) => Sha256HexUpper(Utf8NoBom.GetBytes(text));

    internal static void WriteJsonNew(string path, JsonNode node, bool indented = true)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        byte[] bytes = Utf8NoBom.GetBytes(node.ToJsonString(indented ? IndentedJson : CompactJson));
        using var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        fs.Write(bytes, 0, bytes.Length);
    }

    internal static string CanonicalJson(JsonNode? node)
    {
        if (node == null) return "null";
        if (node is JsonObject obj)
        {
            var keys = obj.Select(kv => kv.Key).OrderBy(k => k, StringComparer.Ordinal);
            return "{" + string.Join(",", keys.Select(k => JsonSerializer.Serialize(k) + ":" + CanonicalJson(obj[k]))) + "}";
        }
        if (node is JsonArray arr)
            return "[" + string.Join(",", arr.Select(CanonicalJson)) + "]";
        return node.ToJsonString(CompactJson);
    }

    internal static void Check(bool cond, string message)
    {
        if (!cond)
            throw new InvalidOperationException("ScenarioBank self-test failed: " + message);
    }

    internal static string CreatePhysicalTempDir(string prefix)
    {
        string raw = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var segments = new Stack<string>();
        var cur = new DirectoryInfo(raw);
        while (cur != null)
        {
            if (cur.LinkTarget != null)
            {
                FileSystemInfo? target = cur.ResolveLinkTarget(returnFinalTarget: true);
                if (target != null)
                {
                    string resolved = Path.GetFullPath(target.FullName);
                    while (segments.Count > 0) resolved = Path.Combine(resolved, segments.Pop());
                    raw = resolved;
                    break;
                }
            }
            if (cur.Parent == null) break;
            segments.Push(cur.Name);
            cur = cur.Parent;
        }
        string dir = Path.Combine(raw, prefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        NoSymlink(dir);
        return dir;
    }
}
