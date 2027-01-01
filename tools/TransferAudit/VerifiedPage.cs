using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    // Keep one contiguous payload for hashing and parsing. Unused capacity from
    // a decompression buffer is never part of the digest or the JSON document.
    static ReadOnlyMemory<byte> ViewBytes(string file, bool live, bool gz)
    {
        if (!gz) return live ? ReadPublishedBytes(file) : File.ReadAllBytes(file);
        using Stream source = live ? new MemoryStream(ReadPublishedBytes(file), false) : File.OpenRead(file);
        return InflateView(source);
    }

    static ReadOnlyMemory<byte> InflateView(Stream source)
    {
        using var buffer = new MemoryStream();
        using (var gzip = new GZipStream(source, CompressionMode.Decompress, true))
            gzip.CopyTo(buffer);
        return buffer.GetBuffer().AsMemory(0, checked((int)buffer.Length));
    }

    static JsonDocument OpenVerifiedBody(ReadOnlyMemory<byte> bytes, string hash)
    {
        Require(hash.Same(Convert.ToHexString(SHA256.HashData(bytes.Span))), "View digest mismatch");
        return JsonDocument.Parse(bytes);
    }

    static JsonElement VerifiedViewBody(ReadOnlyMemory<byte> bytes, string hash)
    {
        using var doc = OpenVerifiedBody(bytes, hash);
        return doc.RootElement.Clone();
    }

    // A fresh key set for each active object depth. Siblings share storage
    // only after the set is cleared. Names are hints, never schema checks.
    static bool UniqueViewKeys(JsonElement view, bool reuseNames = false)
    {
        var levels = new List<(HashSet<string> Keys, string?[] Names)>();
        return Check(view, 0);

        bool Check(JsonElement node, int depth)
        {
            if (node.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in node.EnumerateArray())
                    if (!Check(item, depth)) return false;
                return true;
            }
            if (node.ValueKind != JsonValueKind.Object) return true;
            if (depth == levels.Count)
                levels.Add((new(StringComparer.Ordinal), reuseNames ? new string?[64] : Array.Empty<string?>()));
            var (keys, names) = levels[depth];
            keys.Clear();
            int position = 0;
            foreach (var property in node.EnumerateObject())
            {
                // Consecutive cells usually have the same keys in the same
                // order. NameEquals still reads the actual token, including
                // escapes. Changed order, long names and wide objects work too.
                string key;
                if (position >= names.Length) key = property.Name;
                else if (names[position] is { } previous && property.NameEquals(previous)) key = previous;
                else
                {
                    key = property.Name;
                    names[position] = key.Length <= 96 ? key : null;
                }
                position++;
                if (!keys.Add(key) || !Check(property.Value, depth + 1)) return false;
            }
            return true;
        }
    }

    static void VerifiedPageControls(Action<bool, string> check)
    {
        string[] rows = [
            """{"a":1,"b":{"a":2},"A":null}""",
            """[{"a":0},{"a":1},[{"a":2}]]""",
            """{"a":[{},[{"n":1.00,"m":1e3}]],"a":2}""",
            """[{"id":5},{"id":8,"\u0069d":9}]""",
            """{"x":{"y":1,"y":1},"z":2}""",
            """{"a":{"value":0},"b":[{"value":3}],"c":true}""",
            """{"":0,"":true}""",
            """{"x\u0020":1,"x ":null}"""
        ];
        bool[] expected = [true, true, false, false, false, true, false, false];
        for (int i = 0; i < rows.Length; i++)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(rows[i]);
            string hash = Digest(bytes);
            var value = VerifiedViewBody(bytes, hash.ToLowerInvariant());
            check(UniqueViewKeys(value) == expected[i] && UniqueKeys(value) == expected[i] &&
                value.GetRawText() == rows[i], $"R307.page.keys.{i}");
        }

        byte[] exact = Encoding.UTF8.GetBytes(" \r\n" + rows[2] + "\n");
        using var memory = new MemoryStream();
        using (var zip = new GZipStream(memory, CompressionLevel.Fastest, true)) zip.Write(exact);
        memory.Position = 0;
        var inflated = InflateView(memory);
        check(inflated.Span.SequenceEqual(exact) &&
            VerifiedViewBody(inflated, Digest(exact)).GetRawText() == rows[2], "R307.page.exact-gzip");
        bool refused = false;
        try { VerifiedViewBody(inflated, Digest(rows[2])); }
        catch (InvalidDataException) { refused = true; }
        check(refused, "R307.page.whitespace-digest");
    }
}
