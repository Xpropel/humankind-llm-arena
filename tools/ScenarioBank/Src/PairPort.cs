using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of <c>tools/ScenarioBank/pair.py</c> (plus its <c>compare.py</c>/<c>bank.py</c> helpers)
/// for offline export of reproducible, pinned operator plans from two verified handoffs.
/// </summary>
public static partial class PairPort
{
    public const int FingerprintVersion = 14;
    private const long MaxMetaXmlBytes = 4_194_304L;
    private static readonly Regex Hex32 = new("\\A[0-9a-f]{32}\\z", RegexOptions.Compiled);
    private static readonly Regex Hex64 = new("\\A[0-9a-fA-F]{64}\\z", RegexOptions.Compiled);
    private static readonly Regex ReleaseRegex = new("\\A[0-9]+\\.[0-9]+\\.[0-9]+\\z", RegexOptions.Compiled);
    private static readonly HashSet<string> RequiredSaveEntries = new(StringComparer.Ordinal) { "AI.bin", "Meta.xml", "Sandbox.bin", "SaveDescriptor.bin" };
    private static readonly string[] CompactPlanKeys = { "Require", "Stocks", "AtHandoff", "BeforeHandoff" };
    public static readonly HashSet<string> PlanKeys = new(StringComparer.Ordinal)
    {
        "SourceTitle", "SourceTurn", "SourceFile", "SourceSha256",
        "TargetTurn", "SeatCount", "CheckpointTitle", "TimeoutSeconds",
        "BeforeHandoff", "AtHandoff", "Require", "ExpectedFingerprint", "Stocks", "Players"
    };
    private static readonly JsonSerializerOptions IndentedOpts = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    internal static void Require(bool ok, string reason)
    {
        if (!ok) throw new InvalidDataException(reason);
    }

    internal static string ReadReleaseVersion(string repoRoot)
    {
        string propsPath = Path.Combine(repoRoot, "Directory.Build.props");
        Require(File.Exists(propsPath), $"Directory.Build.props missing at {propsPath}");
        XDocument doc = XDocument.Load(propsPath);
        string? ver = doc.Root?.Elements("PropertyGroup").Elements("ArenaReleaseVersion")
            .Select(e => e.Value.Trim()).FirstOrDefault(v => v.Length > 0);
        Require(!string.IsNullOrEmpty(ver) && ReleaseRegex.IsMatch(ver!), "ArenaReleaseVersion unavailable");
        return ver!;
    }

    internal static bool IsSymlink(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) return false;
        FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
        return info.LinkTarget != null || (info.Attributes & FileAttributes.ReparsePoint) != 0;
    }

    internal static JsonObject ReadStrictJsonFile(string path)
    {
        byte[] raw = File.ReadAllBytes(path);
        int offset = raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF ? 3 : 0;
        return ParseStrictJsonObject(new UTF8Encoding(false, true).GetString(raw, offset, raw.Length - offset));
    }

    internal static JsonObject ParseStrictJsonObject(string json)
    {
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json), new JsonReaderOptions { CommentHandling = JsonCommentHandling.Disallow });
        CheckUniqueKeys(ref reader);
        JsonNode? parsed = JsonNode.Parse(json);
        Require(parsed is JsonObject, "Expected JSON object");
        return (JsonObject)parsed!;
    }

    private static void CheckUniqueKeys(ref Utf8JsonReader reader)
    {
        var objects = new Stack<HashSet<string>>();
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.StartObject) objects.Push(new HashSet<string>(StringComparer.Ordinal));
            else if (reader.TokenType == JsonTokenType.EndObject) objects.Pop();
            else if (reader.TokenType == JsonTokenType.PropertyName)
            {
                string key = reader.GetString() ?? string.Empty;
                Require(objects.Count > 0 && objects.Peek().Add(CasefoldKey(key)), $"duplicate JSON property: {key}");
            }
        }
    }

    internal static string Sha256Hex(string text) => Sha256HexBytes(Encoding.UTF8.GetBytes(text));

    internal static string Sha256HexBytes(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    internal static void WriteFreshJson(string path, JsonNode node)
    {
        byte[] bytes = new UTF8Encoding(false).GetBytes(node.ToJsonString(IndentedOpts));
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(bytes, 0, bytes.Length);
    }

    internal static bool IsJsonInt(JsonNode? node, out int value)
    {
        value = 0;
        if (node is not JsonValue v || v.GetValueKind() != JsonValueKind.Number) return false;
        if (v.TryGetValue<int>(out value)) return true;
        if (v.TryGetValue<long>(out long lv) && lv >= int.MinValue && lv <= int.MaxValue) { value = (int)lv; return true; }
        return v.TryGetValue<JsonElement>(out JsonElement el) && el.TryGetInt32(out value);
    }

    internal static bool IsJsonNumber(JsonNode? node) =>
        node is JsonValue v && v.GetValueKind() == JsonValueKind.Number;

    internal static bool IsJsonBool(JsonNode? node, out bool value)
    {
        value = false;
        if (node is not JsonValue v) return false;
        JsonValueKind kind = v.GetValueKind();
        if (kind == JsonValueKind.True) { value = true; return true; }
        if (kind == JsonValueKind.False) { value = false; return true; }
        return false;
    }

    internal static string? AsString(JsonNode? node) =>
        node is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;

    internal static bool IsEmptyOrAbsentString(JsonNode? node) =>
        node == null || (node is JsonValue v && v.GetValueKind() == JsonValueKind.String && v.GetValue<string>().Length == 0);

    internal static bool JsonEqual(JsonNode? a, JsonNode? b) => CanonicalJson(a) == CanonicalJson(b);

    internal static (int Turn, string Title, string Sha256Lower) ArchiveInfo(string path)
    {
        byte[] raw = File.ReadAllBytes(path);
        var props = new Dictionary<string, string>(StringComparer.Ordinal);
        using (var ms = new MemoryStream(raw, writable: false))
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Read))
        {
            var names = new HashSet<string>(zip.Entries.Select(e => e.FullName), StringComparer.Ordinal);
            Require(RequiredSaveEntries.IsSubsetOf(names), "missing save data");
            ZipArchiveEntry metaEntry = zip.GetEntry("Meta.xml")!;
            Require(metaEntry.Length <= MaxMetaXmlBytes, "invalid archive");
            byte[] buf = new byte[8192];
            foreach (ZipArchiveEntry entry in zip.Entries)
                using (Stream es = entry.Open()) while (es.Read(buf, 0, buf.Length) > 0) { }
            using Stream metaStream = metaEntry.Open();
            XDocument doc = XDocument.Load(metaStream);
            XElement[] keys = doc.Descendants("Key").ToArray();
            XElement[] vals = doc.Descendants("Value").ToArray();
            for (int i = 0; i < Math.Min(keys.Length, vals.Length); i++)
            {
                string rawKey = keys[i].Value;
                int sep = rawKey.LastIndexOf("::", StringComparison.Ordinal);
                props[sep >= 0 ? rawKey[(sep + 2)..] : rawKey] = vals[i].Value;
            }
        }
        string stem = Path.GetFileNameWithoutExtension(path);
        if (!props.TryGetValue("Title", out string? title) || title != stem ||
            !props.TryGetValue("IsSoloSave", out string? solo) || solo != "True" ||
            stem.Equals("quick-save", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("title or mode");
        if (!props.TryGetValue("Turn", out string? turnStr) ||
            !int.TryParse(turnStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int turn))
            throw new InvalidDataException("invalid save turn");
        return (turn, title, Sha256HexBytes(raw));
    }

    internal static JsonObject LoadCapture(string path)
    {
        JsonObject doc = ReadStrictJsonFile(path);
        JsonObject? plan = doc["Plan"] as JsonObject;
        JsonArray? seats = doc["Seats"] as JsonArray;
        JsonArray? failures = doc["Failures"] as JsonArray;
        string? fp = AsString(doc["Fingerprint"]);
        if (plan == null || seats == null || failures == null ||
            !IsJsonInt(doc["Schema"], out int schema) || schema != 2 ||
            !IsJsonBool(doc["ConditionsMet"], out bool met) || !met ||
            failures.Count != 0 || fp == null || !Hex64.IsMatch(fp) ||
            !IsJsonInt(doc["Turn"], out int turn) ||
            !IsJsonInt(plan["TargetTurn"], out int targetTurn) || turn != targetTurn ||
            !IsJsonInt(plan["SeatCount"], out int seatCount) || seats.Count != seatCount)
            throw new InvalidDataException("require two successful schema-2 operator reports");
        for (int i = 0; i < seats.Count; i++)
        {
            if (seats[i] is not JsonObject s ||
                !IsJsonInt(s["Seat"], out int seatIdx) || seatIdx != i ||
                !IsJsonInt(s["Turn"], out int seatTurn) || seatTurn != turn)
                throw new InvalidDataException("require two successful schema-2 operator reports");
        }
        return doc;
    }

    private static bool IsNonZeroHex32(JsonNode? node)
    {
        string? s = AsString(node);
        return s != null && Hex32.IsMatch(s) && s.Any(c => c != '0');
    }

    internal static JsonObject BuildIdentity(JsonObject doc)
    {
        JsonObject? modules = doc["Modules"] as JsonObject;
        JsonObject? build = doc["Build"] as JsonObject;
        string? manuals = AsString(build?["ManualsSha256"]);
        Require(modules != null && build != null && JsonEqual(build!["Game"], modules) &&
            IsNonZeroHex32(modules!["Bridge"]) && IsNonZeroHex32(modules["Contracts"]) && IsNonZeroHex32(modules["Simulation"]) &&
            IsNonZeroHex32(build["Contracts"]) && IsNonZeroHex32(build["Host"]) && IsNonZeroHex32(build["Client"]) &&
            JsonEqual(build["Contracts"], modules["Contracts"]) && manuals != null && Hex64.IsMatch(manuals),
            "Missing or inconsistent capture build. Reopen the source with the current binaries.");
        var id = new JsonObject();
        foreach (var kv in modules!) id[kv.Key] = kv.Value?.DeepClone();
        id["Host"] = build!["Host"]?.DeepClone();
        id["Client"] = build["Client"]?.DeepClone();
        id["ManualsSha256"] = build["ManualsSha256"]?.DeepClone();
        return id;
    }

    private static void Differences(JsonNode? a, JsonNode? b, string path, List<JsonObject> output)
    {
        if (a is JsonObject ao && b is JsonObject bo)
        {
            foreach (string k in ao.Select(x => x.Key).Union(bo.Select(x => x.Key), StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal))
            {
                bool inA = ao.ContainsKey(k), inB = bo.ContainsKey(k);
                if (!inA || !inB)
                    output.Add(new JsonObject { ["Path"] = $"{path}.{k}", ["Before"] = inA ? ao[k]?.DeepClone() : null, ["After"] = inB ? bo[k]?.DeepClone() : null, ["PresenceChanged"] = true });
                else
                    Differences(ao[k], bo[k], $"{path}.{k}", output);
            }
            return;
        }
        if (a is JsonArray aa && b is JsonArray ba)
        {
            if (aa.Count != ba.Count)
                output.Add(new JsonObject { ["Path"] = $"{path}.length", ["Before"] = aa.Count, ["After"] = ba.Count });
            int min = Math.Min(aa.Count, ba.Count), max = Math.Max(aa.Count, ba.Count);
            for (int i = 0; i < min; i++) Differences(aa[i], ba[i], $"{path}[{i}]", output);
            for (int i = min; i < max; i++)
                output.Add(new JsonObject { ["Path"] = $"{path}[{i}]", ["Before"] = i < aa.Count ? aa[i]?.DeepClone() : null, ["After"] = i < ba.Count ? ba[i]?.DeepClone() : null, ["PresenceChanged"] = true });
            return;
        }
        if (!JsonEqual(a, b))
            output.Add(new JsonObject { ["Path"] = path, ["Before"] = a?.DeepClone(), ["After"] = b?.DeepClone() });
    }

    internal static JsonObject CompareCaptures(JsonObject a, JsonObject b, IReadOnlyCollection<string>? expected, bool sameSource)
    {
        Require(AsString(a["PluginVersion"]) == AsString(b["PluginVersion"]) && JsonEqual(BuildIdentity(a), BuildIdentity(b)),
            "Different capture builds. Reopen both arms using one build.");
        JsonArray sa = (JsonArray)a["Seats"]!, sb = (JsonArray)b["Seats"]!;
        if (!IsJsonInt(a["Turn"], out int ta) || !IsJsonInt(b["Turn"], out int tb) || ta != tb || sa.Count != sb.Count)
            throw new InvalidDataException("different turn or seat count");
        Require(JsonEqual(a["FingerprintVersion"], b["FingerprintVersion"]),
            "different fingerprint versions, capture both arms with the same version");
        string? sha = AsString(a["Plan"]?["SourceSha256"]), other = AsString(b["Plan"]?["SourceSha256"]);
        bool sourceEqual = !string.IsNullOrEmpty(sha) && !string.IsNullOrEmpty(other) && string.Equals(sha, other, StringComparison.OrdinalIgnoreCase);
        var changes = new List<JsonObject>();
        for (int i = 0; i < sa.Count; i++) Differences(sa[i], sb[i], $"E{i}", changes);
        var paths = new HashSet<string>(changes.Select(c => c["Path"]!.GetValue<string>()), StringComparer.Ordinal);
        bool exact = string.Equals(AsString(a["Fingerprint"]), AsString(b["Fingerprint"]), StringComparison.OrdinalIgnoreCase);
        Require(exact == (changes.Count == 0), "fingerprint and reported fields disagree");
        var exp = new HashSet<string>(expected ?? Array.Empty<string>(), StringComparer.Ordinal);
        return new JsonObject
        {
            ["Turn"] = ta, ["SameSource"] = sourceEqual, ["FingerprintMatched"] = exact,
            ["WithinDesign"] = paths.SetEquals(exp) && (sourceEqual || !sameSource),
            ["MissingChanges"] = new JsonArray(exp.Except(paths).OrderBy(s => s, StringComparer.Ordinal).Select(s => (JsonNode)s).ToArray()),
            ["UnexpectedChanges"] = new JsonArray(paths.Except(exp).OrderBy(s => s, StringComparer.Ordinal).Select(s => (JsonNode)s).ToArray()),
            ["Changes"] = new JsonArray(changes.Select(c => (JsonNode)c).ToArray())
        };
    }

    public static (JsonObject Doc, string SourcePath) CheckedCapture(string reportPath, string repoRoot, string? savesFolder = null)
    {
        string release = ReadReleaseVersion(repoRoot);
        JsonObject doc = LoadCapture(reportPath);
        BuildIdentity(doc);
        JsonObject p = (JsonObject)doc["Plan"]!;
        string? prepId = AsString(doc["PreparationId"]), srcSha = AsString(p["SourceSha256"]);
        string? srcFile = AsString(p["SourceFile"]), srcTitle = AsString(p["SourceTitle"]);
        JsonNode? expFpNode = p["ExpectedFingerprint"];
        bool expFpBad = expFpNode != null && AsString(expFpNode) == null;
        string? expFp = AsString(expFpNode);
        string fp = AsString(doc["Fingerprint"])!;
        bool newGame = p["NewGame"] != null && (!IsJsonBool(p["NewGame"], out bool ng) || ng);
        if (!IsJsonInt(doc["FingerprintVersion"], out int fpv) || fpv != FingerprintVersion ||
            AsString(doc["PluginVersion"]) != release || prepId == null || !Hex32.IsMatch(prepId) ||
            string.IsNullOrEmpty(AsString(doc["GameId"])) || string.IsNullOrEmpty(AsString(doc["LoadId"])) ||
            !IsJsonInt(doc["StartFrame"], out int sf) || !IsJsonInt(doc["EndFrame"], out int ef) || sf < 0 || sf > ef ||
            newGame || expFpBad || string.IsNullOrEmpty(srcFile) || string.IsNullOrEmpty(srcTitle) ||
            srcSha == null || !Hex64.IsMatch(srcSha) ||
            (!string.IsNullOrEmpty(expFp) && !string.Equals(expFp, fp, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("select a verified current handoff from a named solo save with a matching hash");
        string source;
        if (!string.IsNullOrEmpty(savesFolder))
        {
            Require(Path.GetFileName(srcTitle) == srcTitle && srcTitle.IndexOfAny(new[] { '\\', '/', ':' }) < 0, "invalid source title");
            source = Path.Combine(savesFolder, srcTitle + ".ctr");
        }
        else source = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(reportPath))!, srcFile);
        Require(File.Exists(source) && !IsSymlink(source), "the selected save no longer matches the report");
        if (!IsJsonInt(p["SourceTurn"], out int srcTurn) || ArchiveInfo(source) != (srcTurn, srcTitle, srcSha.ToLowerInvariant()))
            throw new InvalidDataException("the selected save no longer matches the report");
        return (doc, Path.GetFullPath(source));
    }

    public static JsonObject MakePlan(JsonObject doc, string sourceFullPath, string outDir)
    {
        JsonObject old = (JsonObject)doc["Plan"]!;
        var clean = new JsonObject();
        foreach (var kv in old)
        {
            if (!PlanKeys.Contains(kv.Key) || kv.Key == "CheckpointTitle" || kv.Value == null) continue;
            if (kv.Value is JsonArray arr && arr.Count == 0) continue;
            clean[kv.Key] = kv.Value.DeepClone();
        }
        foreach (string key in CompactPlanKeys)
        {
            if (clean[key] is not JsonArray rows) continue;
            var compacted = new JsonArray();
            foreach (JsonNode? item in rows)
            {
                if (item is not JsonObject row) { compacted.Add(item?.DeepClone()); continue; }
                var next = new JsonObject();
                foreach (var kv in row)
                {
                    if (kv.Value == null || (kv.Value is JsonArray a && a.Count == 0) || (kv.Value is JsonObject o && o.Count == 0)) continue;
                    if (key == "AtHandoff" && kv.Key == "Turn" && ScenarioJson.IsNumber(kv.Value, out double td) && td == (0d - 1d)) continue;
                    next[kv.Key] = kv.Value.DeepClone();
                }
                compacted.Add(next);
            }
            clean[key] = compacted;
        }
        clean["ExpectedFingerprint"] = doc["Fingerprint"]!.DeepClone();
        try { clean["SourceFile"] = Path.GetRelativePath(outDir, sourceFullPath); }
        catch (ArgumentException) { clean["SourceFile"] = sourceFullPath; }
        return clean;
    }

    public static JsonObject CreatePair(string leftReport, string rightReport, string outDir, IReadOnlyList<string> changes, string repoRoot, string? savesFolder = null)
    {
        var (a, src) = CheckedCapture(leftReport, repoRoot, savesFolder);
        var (b, src2) = CheckedCapture(rightReport, repoRoot, savesFolder);
        Require(AsString(a["PreparationId"]) != AsString(b["PreparationId"]) && AsString(a["LoadId"]) != AsString(b["LoadId"]), "use two independent loads");
        Require(JsonEqual(a["Plan"]?["Players"], b["Plan"]?["Players"]) && JsonEqual(a["Plan"]?["SourceTurn"], b["Plan"]?["SourceTurn"]),
            "the players, manual battle setting, model horizon and source turn must match");
        JsonObject result = CompareCaptures(a, b, changes, sameSource: true);
        if (!IsJsonBool(result["WithinDesign"], out bool within) || !within)
        {
            var bad = ((JsonArray)result["MissingChanges"]!).Concat((JsonArray)result["UnexpectedChanges"]!).Select(n => n!.GetValue<string>()).ToList();
            throw new InvalidDataException("not a matched opening. Review both sources and fields " + string.Join(" ", bad.GetRange(0, Math.Min(10, bad.Count))));
        }
        JsonArray seatsA = (JsonArray)a["Seats"]!, seatsB = (JsonArray)b["Seats"]!;
        foreach (JsonObject spec in new[] { (JsonObject)a["Plan"]!, (JsonObject)b["Plan"]! })
        {
            if (spec["Players"]?["Seats"] is not JsonArray sel) continue;
            foreach (JsonNode? idxNode in sel)
                if (!IsJsonInt(idxNode, out int idx) || idx < 0 || idx >= seatsA.Count ||
                    !IsJsonBool(seatsA[idx]?["IsAlive"], out bool aa) || !aa ||
                    !IsJsonBool(seatsB[idx]?["IsAlive"], out bool bb) || !bb)
                    throw new InvalidDataException("a selected player is not alive in both arms");
        }
        string output = Path.GetFullPath(outDir);
        if (Directory.Exists(output) || File.Exists(output)) throw new IOException("choose a new output directory");
        string parent = Path.GetDirectoryName(output)!;
        Directory.CreateDirectory(parent);
        if (!IsJsonInt(a["Turn"], out int turnA)) throw new InvalidDataException("invalid Turn");
        if (!IsJsonInt(b["Turn"], out int turnB)) throw new InvalidDataException("invalid Turn");
        string nameA = $"T{turnA:D3}-A.json", nameB = $"T{turnB:D3}-B.json";
        var comparison = new JsonObject
        {
            ["Schema"] = 1, ["Scope"] = "operator", ["Build"] = BuildIdentity(a), ["FingerprintVersion"] = FingerprintVersion,
            ["ExpectedChanges"] = new JsonArray(changes.Distinct(StringComparer.Ordinal).OrderBy(s => s, StringComparer.Ordinal).Select(s => (JsonNode)s).ToArray()),
            ["SourceHash"] = AsString(a["Plan"]?["SourceSha256"])!.ToLowerInvariant(), ["Plans"] = new JsonArray(nameA, nameB),
            ["First"] = a["Fingerprint"]!.DeepClone(), ["Second"] = b["Fingerprint"]!.DeepClone(), ["Players"] = a["Plan"]?["Players"]?.DeepClone()
        };
        foreach (var kv in result) comparison[kv.Key] = kv.Value?.DeepClone();
        string tmp = Path.Combine(parent, $".pair_tmp_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmp);
        try
        {
            WriteFreshJson(Path.Combine(tmp, nameA), MakePlan(a, src, output));
            WriteFreshJson(Path.Combine(tmp, nameB), MakePlan(b, src2, output));
            WriteFreshJson(Path.Combine(tmp, "comparison.json"), comparison);
            Directory.Move(tmp, output);
        }
        catch (Exception) { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); throw; }
        return comparison;
    }

    internal static void WriteSyntheticSave(string path, int turn, string title)
    {
        using var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        foreach (string name in new[] { "AI.bin", "Sandbox.bin", "SaveDescriptor.bin" })
            using (var s = zip.CreateEntry(name).Open()) s.WriteByte(1);
        using var ms = zip.CreateEntry("Meta.xml").Open();
        new XDocument(new XElement("Meta",
            new XElement("Entry", new XElement("Key", "NS::Title"), new XElement("Value", title)),
            new XElement("Entry", new XElement("Key", "NS::IsSoloSave"), new XElement("Value", "True")),
            new XElement("Entry", new XElement("Key", "NS::Turn"), new XElement("Value", turn.ToString(CultureInfo.InvariantCulture))))).Save(ms);
    }

    internal static JsonObject BuildSyntheticCapture(string release, string saveFile, string saveTitle, int saveTurn, string sha, string prepId, string loadId, int money, string fp)
    {
        var mod = new JsonObject { ["Bridge"] = "11111111111111111111111111111111", ["Contracts"] = "22222222222222222222222222222222", ["Simulation"] = "33333333333333333333333333333333" };
        var build = new JsonObject { ["Game"] = mod.DeepClone(), ["Contracts"] = mod["Contracts"]!.DeepClone(), ["Host"] = "44444444444444444444444444444444", ["Client"] = "55555555555555555555555555555555", ["ManualsSha256"] = new string('a', 64) };
        var seats = new JsonArray(
            new JsonObject { ["Seat"] = 0, ["Turn"] = saveTurn, ["IsAlive"] = true, ["MoneyStock"] = 10 },
            new JsonObject { ["Seat"] = 1, ["Turn"] = saveTurn, ["IsAlive"] = true, ["MoneyStock"] = money });
        return new JsonObject
        {
            ["Schema"] = 2, ["ConditionsMet"] = true, ["Failures"] = new JsonArray(), ["FingerprintVersion"] = FingerprintVersion,
            ["PluginVersion"] = release, ["Fingerprint"] = fp, ["PreparationId"] = prepId, ["GameId"] = "g1", ["LoadId"] = loadId,
            ["StartFrame"] = 1, ["EndFrame"] = 2, ["Turn"] = saveTurn, ["Modules"] = mod, ["Build"] = build, ["Seats"] = seats,
            ["Plan"] = new JsonObject
            {
                ["SourceFile"] = saveFile, ["SourceTitle"] = saveTitle, ["SourceTurn"] = saveTurn, ["TargetTurn"] = saveTurn,
                ["SourceSha256"] = sha, ["SeatCount"] = 2, ["CheckpointTitle"] = "discard-me",
                ["AtHandoff"] = new JsonArray(new JsonObject { ["Turn"] = unchecked(-1), ["Flag"] = false, ["Zero"] = 0 }),
                ["Players"] = new JsonObject { ["Seats"] = new JsonArray(0, 1), ["Turns"] = 2 }
            }
        };
    }

    public static int RunSelfTest(string repoRoot)
    {
        string release = ReadReleaseVersion(repoRoot);
        string tmp = ScenarioJson.CreatePhysicalTempDir("sr11_pair_");
        Directory.CreateDirectory(tmp);
        try
        {
            string save = Path.Combine(tmp, "OpeningSave.ctr");
            WriteSyntheticSave(save, 12, "OpeningSave");
            string sha = ArchiveInfo(save).Sha256Lower, fpA = new string('b', 64), fpB = new string('c', 64);
            string left = Path.Combine(tmp, "left.json"), right = Path.Combine(tmp, "right.json");
            WriteFreshJson(left, BuildSyntheticCapture(release, "OpeningSave.ctr", "OpeningSave", 12, sha, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "load-a", 10, fpA));
            WriteFreshJson(right, BuildSyntheticCapture(release, "OpeningSave.ctr", "OpeningSave", 12, sha, "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", "load-b", 25, fpB));
            string outDir = Path.Combine(tmp, "pinned");
            JsonObject comp = CreatePair(left, right, outDir, new[] { "E1.MoneyStock" }, repoRoot);
            Require(IsJsonBool(comp["WithinDesign"], out bool cWithin) && cWithin &&
                IsJsonBool(comp["SameSource"], out bool cSame) && cSame, "matched pair failed");
            JsonObject planA = ReadStrictJsonFile(Path.Combine(outDir, "T012-A.json"));
            Require(!planA.ContainsKey("CheckpointTitle") && planA["AtHandoff"]![0]!["Turn"] == null &&
                IsJsonBool(planA["AtHandoff"]![0]!["Flag"], out bool hFlag) && !hFlag &&
                IsJsonInt(planA["AtHandoff"]![0]!["Zero"], out int hZero) && hZero == 0,
                "MakePlan compaction lost zero/false or kept sentinel turn");
            bool rejectedMismatch = false, rejectedExisting = false, rejectedSameLoad = false;
            try { CreatePair(left, right, Path.Combine(tmp, "bad1"), Array.Empty<string>(), repoRoot); } catch (InvalidDataException) { rejectedMismatch = true; }
            try { CreatePair(left, right, outDir, new[] { "E1.MoneyStock" }, repoRoot); } catch (IOException) { rejectedExisting = true; }
            string sameLoad = Path.Combine(tmp, "sameload.json");
            WriteFreshJson(sameLoad, BuildSyntheticCapture(release, "OpeningSave.ctr", "OpeningSave", 12, sha, "cccccccccccccccccccccccccccccccc", "load-a", 25, fpB));
            try { CreatePair(left, sameLoad, Path.Combine(tmp, "bad2"), new[] { "E1.MoneyStock" }, repoRoot); } catch (InvalidDataException) { rejectedSameLoad = true; }
            Require(rejectedMismatch && rejectedExisting && rejectedSameLoad, "negative guard failed");
            bool rejNewGame1 = false, rejExpFp = false, rejCasefold = false;
            JsonObject ngDoc = BuildSyntheticCapture(release, "OpeningSave.ctr", "OpeningSave", 12, sha, "dddddddddddddddddddddddddddddddd", "load-ng", 10, fpA);
            ngDoc["Plan"]!["NewGame"] = 1; string ngPath = Path.Combine(tmp, "ng.json"); WriteFreshJson(ngPath, ngDoc);
            try { CheckedCapture(ngPath, repoRoot); } catch (InvalidDataException) { rejNewGame1 = true; }
            JsonObject efDoc = BuildSyntheticCapture(release, "OpeningSave.ctr", "OpeningSave", 12, sha, "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee", "load-ef", 10, fpA);
            efDoc["Plan"]!["ExpectedFingerprint"] = 123; string efPath = Path.Combine(tmp, "ef.json"); WriteFreshJson(efPath, efDoc);
            try { CheckedCapture(efPath, repoRoot); } catch (InvalidDataException) { rejExpFp = true; }
            try { ParseStrictJsonObject("{\"ß\":1,\"ss\":2}"); } catch (InvalidDataException) { rejCasefold = true; }
            JsonObject turnFloat = BuildSyntheticCapture(release, "OpeningSave.ctr", "OpeningSave", 12, sha, "ffffffffffffffffffffffffffffffff", "load-tf", 10, fpA);
            turnFloat["Plan"]!["AtHandoff"]![0]!["Turn"] = JsonNode.Parse("-1.0");
            Require(MakePlan(turnFloat, save, outDir)["AtHandoff"]![0]!["Turn"] == null && rejNewGame1 && rejExpFp && rejCasefold &&
                IsEmptyOrAbsentString(null) && IsEmptyOrAbsentString("") && !IsEmptyOrAbsentString(123) && !IsEmptyOrAbsentString(true), "SR-22 PairPort parity checks failed");
            Console.WriteLine("PairPort self-test OK");
            return 0;
        }
        finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); }
    }
}
