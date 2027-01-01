using System.Security.Cryptography;
using System.Text.Json;
using HumankindArena.Recording;

namespace HumankindArena.Orchestrator;

internal static class ActionPageCodec309Tests
{
    internal static void Register(Action<string, Action> test)
    {
        const string title = "R309 action page codec ";
        static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
        static void Require(bool pass)
        {
            if (!pass) throw new InvalidOperationException("Unexpected action page result.");
        }
        void Reject(string name, Action attempt) => test(title + name, () =>
        {
            try { attempt(); }
            catch (InvalidDataException) { return; }
            throw new InvalidOperationException("An invalid view was accepted.");
        });
        static JsonElement Element(string json)
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.Clone();
        }

        var page = System.Text.Encoding.UTF8.GetBytes("{ \"price\": 1.00, \"unit\": \"\\u00e9\" }\r\n");
        string hash = Hash(page);
        var (data, storage) = ActionPageCodec.Encode(page);
        string row = JsonSerializer.Serialize(new { RelativePath = "action_views/sample.json.gz",
            Bytes = page.Length, Sha256 = hash, storage.StoredBytes, storage.StoredSha256 });
        static ActionPageStorage Storage(byte[] bytes) => new(bytes.Length, Hash(bytes));

        const string good = """{"Meta":{"Turn":3,"EmpireIndex":1,"SandboxFrame":27,"GameId":"g","LoadId":"l"}}""";
        static void ExpectIdentity(string json) => ActionPageCodec.CheckIdentity(Element(json), 1, 3, 27, "g", "l");
        test(title + "canonical seat identity", () => ExpectIdentity(good));
        foreach (string field in new[] { "Meta", "Turn", "EmpireIndex", "SandboxFrame", "GameId", "LoadId" })
        {
            string name = "\"" + field + "\":";
            Reject(field + " casing", () => ExpectIdentity(good.Replace(name, "\"" + field.ToLowerInvariant() + "\":null," + name)));
            Reject(field + " whitespace", () => ExpectIdentity(good.Replace(name, "\"" + field + " \":null," + name)));
            Reject(field + " duplicate", () => ExpectIdentity(good.Replace(name, name + "null," + name)));
            Reject(field + " missing", () => ExpectIdentity(good.Replace(name, "\"Other\":")));
        }
        Reject("escaped duplicate", () => ExpectIdentity(good.Replace("\"Turn\":3", "\"Turn\":3,\"\\u0054urn\":3")));
        foreach (string invalid in new[] { "-1", "2147483648", "1e0", "1.0", "\"1\"", "true", "null", "2" })
            Reject("invalid seat " + invalid, () => ExpectIdentity(good.Replace("Index\":1", "Index\":" + invalid)));
        const string packedManifest = """{"GameId":"g","LastLoadId":"l","RedactedConfig":{"CompactActionViews":true},"ActionViewEncoding":"gzip1"}""";
        const string prepared = """{"GameId":"g","LoadId":"l"}""";
        test(title + "prepared recording", () =>
        {
            Require(ActionPageCodec.CheckedEncoding(Element(packedManifest), true));
            ActionPageCodec.CheckReference(Element(packedManifest), Element(prepared));
            Require(!ActionPageCodec.CheckedEncoding(Element("""{"RedactedConfig":{"CompactActionViews":true}}"""), false));
            Require(!ActionPageCodec.CheckedEncoding(Element("""{"RedactedConfig":null}"""), true));
        });
        Reject("no scenario", () => ActionPageCodec.CheckedEncoding(Element(packedManifest), false));
        Reject("unbound reference", () => ActionPageCodec.CheckReference(Element(packedManifest), Element("{}")));
        Reject("ambiguous load", () => ActionPageCodec.CheckReference(Element(packedManifest),
            Element("""{"GameId":"g","LoadId":"l","loadId":"l"}""")));
        foreach (int position in new[]{ 1, 16382, 16383, 16384, 32767 })
            test(title + "index block " + position, () =>
            {
                string item = new string('x', position);
                var bytes = System.Text.Encoding.UTF8.GetBytes(item + "\r\n" + item + "\n");
                using var stream = new MemoryStream(bytes);
                Require(ActionPageCodec.IndexRows(stream).SequenceEqual(new[] { item, item }));
            });

        test(title + "plain rows and old manifests", () =>
        {
            Require(!ActionPageCodec.Packed(Element("{}")));
            Require(!ActionPageCodec.Packed(Element("""{"ActionViewEncoding":null}""")));
            Require(ActionPageCodec.Parse(Element("""{"RelativePath":"action_views/sample.json"}""")) == null);
        });
        test(title + "encoded rows and exact text", () =>
        {
            Require(ActionPageCodec.Packed(Element("""{"ActionViewEncoding":"gzip1"}""")));
            Require(ActionPageCodec.Parse(Element(row)) == storage);
            Require(ActionPageCodec.Decode(data, storage, page.Length, hash).SequenceEqual(page));
        });
        foreach (int n in new[] { 1, 31, 65535, 65536, 65537, 1000000 })
        {
            test(title + "incompressible payload " + n, () =>
            {
                byte[] input = new byte[n];
                new Random(n).NextBytes(input);
                var (encoded, descriptor) = ActionPageCodec.Encode(input);
                Require(ActionPageCodec.Decode(encoded, descriptor, n, Hash(input)).SequenceEqual(input));
            });
        }
        test(title + "the original digest is over bytes", () =>
        {
            var s = ActionPageCodec.Parse(Element(row.Replace(storage.StoredSha256, storage.StoredSha256.ToUpperInvariant())));
            Require(s == storage);
            Require(ActionPageCodec.Decode(data, storage, page.Length, hash.ToLowerInvariant()).SequenceEqual(page));
        });

        foreach (var (name, value) in new (string, string)[] {
            ("wrong case", """{"ActionViewEncoding":"GZIP1"}"""),
            ("unknown mode", """{"ActionViewEncoding":"gzip2"}"""),
            ("invalid type", """{"ActionViewEncoding":1}"""),
            ("empty mode", """{"ActionViewEncoding":""}"""),
            ("alternate key", """{"actionViewEncoding":"gzip1"}"""),
            ("duplicate", """{"ActionViewEncoding":"gzip1","ActionViewEncoding":null}"""),
            ("escaped duplicate", """{"ActionViewEncoding":"gzip1","ActionViewEncod\u0069ng":"gzip1"}""")
        }) Reject("manifest " + name, () => ActionPageCodec.Packed(Element(value)));

        foreach (var (name, value) in new (string, string)[] {
            ("plain storage", row.Replace(".json.gz", ".json")),
            ("unsupported suffix", row.Replace(".json.gz", ".json.zst")),
            ("mixed case suffix", row.Replace(".json.gz", ".json.GZ")),
            ("absent path", row.Replace("RelativePath", "OtherPath")),
            ("absent bytes", row.Replace("StoredBytes", "OtherSize")),
            ("absent digest", row.Replace("StoredSha256", "OtherDigest")),
            ("alternate key", row.Replace("StoredBytes", "storedBytes")),
            ("two keys", row.Insert(1, "\"StoredBytes\":10,")),
            ("ambiguous bytes", row.Insert(1, "\"bytes\":40,")),
            ("null on plain", """{"RelativePath":"file.json","StoredBytes":null}"""),
            ("unknown digest", row.Replace(storage.StoredSha256, new string('z', 64))),
            ("unknown identity", row.Replace(hash, "?")),
            ("zero size", row.Replace("\"Bytes\":" + page.Length, "\"Bytes\":0")),
            ("invalid size", row.Replace("\"Bytes\":" + page.Length, "\"Bytes\":\"12\"")),
            ("overflow", row.Replace("\"Bytes\":" + page.Length, "\"Bytes\":2147483648"))
        }) Reject("row " + name, () => ActionPageCodec.Parse(Element(value)));

        Reject("zero input", () => ActionPageCodec.Encode([]));
        Reject("wrong raw digest", () => ActionPageCodec.Decode(data, storage, page.Length, Hash([1])));
        Reject("wrong stream digest", () => ActionPageCodec.Decode(data, storage with {StoredSha256=Hash([1])}, page.Length, hash));
        Reject("wrong stream length", () => ActionPageCodec.Decode(data, storage with {StoredBytes=data.Length-1}, page.Length, hash));
        Reject("oversized allocation", () => ActionPageCodec.Decode(data, storage, ActionPageCodec.MaxBytes+1, hash));
        Reject("oversized stream", () => ActionPageCodec.Decode(data, storage with {StoredBytes=int.MaxValue}, page.Length, hash));
        Reject("decoded overflow", () => ActionPageCodec.Decode(data, storage, page.Length-1, Hash(page[..^1])));
        Reject("decoded shortfall", () => ActionPageCodec.Decode(data, storage, page.Length+1, hash));
        byte[] trailing = [..data, 0];
        byte[] shortPage = data[..^1];
        Reject("trailing byte with a valid physical digest", () =>
            ActionPageCodec.Decode(trailing, Storage(trailing), page.Length, hash));
        Reject("short stream with a valid physical digest", () =>
            ActionPageCodec.Decode(shortPage, Storage(shortPage), page.Length, hash));
        byte[] raw = new byte[65536];
        var tiny = ActionPageCodec.Encode(raw).Data;
        byte[] joined = [..tiny, ..tiny];
        Reject("two valid streams", () => ActionPageCodec.Decode(joined, Storage(joined), raw.Length, Hash(raw)));
        byte[] beforeTrailer = [..data.AsSpan(0,data.Length-8), 0, ..data.AsSpan(data.Length-8)];
        byte[] header = [..data];
        header[3] = 4;
        byte[] crc = [..data];
        crc[^8] ^= 1;
        byte[] missingEnd = [..data.AsSpan(0,data.Length-9), ..data.AsSpan(data.Length-8)];
        Reject("trailing deflate byte", () => ActionPageCodec.Decode(beforeTrailer, Storage(beforeTrailer), page.Length, hash));
        Reject("truncated deflate body", () => ActionPageCodec.Decode(missingEnd, Storage(missingEnd), page.Length, hash));
        Reject("unexpected header flags", () => ActionPageCodec.Decode(header, Storage(header), page.Length, hash));
        Reject("wrong checksum", () => ActionPageCodec.Decode(crc, Storage(crc), page.Length, hash));
    }
}
