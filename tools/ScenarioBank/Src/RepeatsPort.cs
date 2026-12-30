using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HumankindArena.ScenarioBank;

public static class RepeatsPort
{
    public const int FingerprintVersion = 14;
    public static readonly string[] Rejected = { "Starting state fingerprint differs." };
    public static readonly HashSet<string> SetupFields = new(StringComparer.Ordinal)
    {
        "NewGame", "Stocks", "BeforeHandoff", "AtHandoff", "Players", "Require", "CheckpointTitle"
    };

    internal const string OtherArea = "Other recorded fields";
    public static readonly IReadOnlyDictionary<string, string> Labels = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["MapDigest"] = "Map", ["Discovered"] = "Exploration", ["Visible"] = "Visible tiles",
        ["Armies"] = "Own armies", ["Squadrons"] = "Own squadrons", ["Battles"] = "Battles", ["Sieges"] = "Sieges",
        ["Wars"] = "Wars", ["Grievances"] = "Grievances", ["Demands"] = "Demands", ["PeaceOffers"] = "Peace offers", ["Relations"] = "Diplomatic relations",
        ["Decisions.OtherArmies"] = "Visible foreign armies", ["Decisions.ActionClocks"] = "Action timing",
        ["Decisions.Borders"] = "Borders", ["Decisions.Peoples"] = "Independent peoples", ["Decisions.Organized"] = "Territory ownership",
        ["Decisions.Events"] = "Events", ["Decisions.Osmosis"] = "Osmosis events", ["Decisions.Proposals"] = "Proposals",
        ["Decisions.Gifts"] = "Gifts", ["Decisions.Congress"] = "Congress", ["Decisions.Contracts"] = "Contracts",
        ["Access"] = "Resource access", ["MoneyStock"] = "Treasury", ["InfluenceStock"] = "Influence balance", ["MoneyNet"] = "Net Money",
        ["InfluenceNet"] = "Net Influence", ["ResearchNet"] = "Science output", ["Cities"] = "Settlements", ["Science"] = "Research",
        ["Stars"] = "Era stars", ["Civics"] = "Civics", ["Faith"] = "Religion", ["OwnFame"] = "Fame", ["IsAlive"] = "Alive",
        ["GlobalPollutionStock"] = "Global pollution", ["EmpirePollutionStock"] = "Empire pollution", ["CurrentEraIndex"] = "Era",
        ["CurrentFactionName"] = "Culture", ["CityCounts"] = "City count", ["CityCountingTowardCap"] = "Cities counted toward cap"
    };

    public sealed class RepeatRow
    {
        public int Turn { get; set; }
        public string SourceSha256 { get; set; } = string.Empty;
        public string Fingerprint { get; set; } = string.Empty;
        public int Loads { get; set; }
        public int Equal { get; set; }
        public int Variants { get; set; }
        public int Blocked { get; set; }
        public List<string> ChangeAreas { get; set; } = new();
    }

    public sealed class RepeatReport
    {
        public string Scope { get; set; } = "operator";
        public int FingerprintVersion { get; set; } = RepeatsPort.FingerprintVersion;
        public List<RepeatRow> Rows { get; set; } = new();
    }

    private static readonly Regex Hex64 = new(@"\A[a-fA-F0-9]{64}\z", RegexOptions.CultureInvariant);
    private static readonly Regex Nonce32 = new(@"\A[a-fA-F0-9]{32}\z", RegexOptions.CultureInvariant);

    private static bool TryExactInt(JsonNode? node, out int val)
    {
        if (ScenarioJson.IsExactInt(node, out long l) && l >= int.MinValue && l <= int.MaxValue) { val = (int)l; return true; }
        val = 0; return false;
    }

    private static bool TryExactBool(JsonNode? node, out bool val)
    {
        if (node is JsonValue v && v.GetValueKind() is JsonValueKind.True or JsonValueKind.False) { val = v.GetValueKind() == JsonValueKind.True; return true; }
        val = false; return false;
    }

    private static bool TryExactStr(JsonNode? node, out string val)
    {
        if (node is JsonValue v && v.GetValueKind() == JsonValueKind.String) { val = v.GetValue<string>(); return true; }
        val = string.Empty; return false;
    }

    private static int ReqExactInt(JsonNode? node, string label) =>
        TryExactInt(node, out int v) ? v : throw new InvalidDataException("Invalid integer: " + label);

    private static string ReqExactStr(JsonNode? node, string label) =>
        TryExactStr(node, out string v) ? v : throw new InvalidDataException("Invalid string: " + label);

    private static string CsvCell(string value) =>
        value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0
            ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
            : value;

    private static void Require(bool ok, string reason)
    {
        if (!ok) throw new InvalidDataException(reason);
    }

    private static bool IsTruthy(JsonNode? node)
    {
        if (node == null) return false;
        if (node is JsonValue v)
        {
            var k = v.GetValueKind();
            if (k == JsonValueKind.True) return true;
            if (k == JsonValueKind.False || k == JsonValueKind.Null) return false;
            if (k == JsonValueKind.String) return v.GetValue<string>().Length > 0;
            if (k == JsonValueKind.Number) return ScenarioJson.IsNumber(v, out double dv) && dv != 0;
        }
        if (node is JsonArray arr) return arr.Count > 0;
        if (node is JsonObject obj) return obj.Count > 0;
        return false;
    }

    public static JsonObject ReadJson(string path) =>
        ScenarioJson.ReadStrictObject(path, rejectDuplicateKeys: true);

    public static bool Eligible(JsonObject r)
    {
        if (!TryExactInt(r["Schema"], out int schema) || schema != 2 ||
            !TryExactInt(r["FingerprintVersion"], out int fpv) || fpv != FingerprintVersion)
            return false;
        var p = r["Plan"] as JsonObject ?? new JsonObject();
        if (SetupFields.Any(k => IsTruthy(p[k]))) return false;
        if (!TryExactInt(p["SourceTurn"], out int srcTurn) ||
            !TryExactInt(p["TargetTurn"], out int tgtTurn) ||
            !TryExactInt(r["Turn"], out int turn) ||
            srcTurn != tgtTurn || turn != srcTurn)
            return false;
        if (!TryExactStr(r["Fingerprint"], out string fp)) return false;
        string? expFp = null;
        if (p.TryGetPropertyValue("ExpectedFingerprint", out var expNode) && expNode != null)
        {
            if (!TryExactStr(expNode, out string ev)) return false;
            expFp = ev;
        }
        var failures = new List<string>();
        if (r.TryGetPropertyValue("Failures", out var fNode) && fNode != null)
        {
            if (fNode is not JsonArray fArr) return false;
            foreach (var item in fArr)
            {
                if (!TryExactStr(item, out string fs)) return false;
                failures.Add(fs);
            }
        }
        if (!TryExactBool(r["ConditionsMet"], out bool condMet)) return false;
        if (!condMet)
        {
            if (failures.Count != 1 || failures[0] != Rejected[0]) return false;
            if (string.IsNullOrEmpty(expFp) || string.Equals(expFp, fp, StringComparison.OrdinalIgnoreCase)) return false;
        }
        else if (failures.Count != 0 || (!string.IsNullOrEmpty(expFp) && !string.Equals(expFp, fp, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }
        if (!TryExactStr(r["GameId"], out string gameId) || gameId.Length == 0 ||
            !TryExactStr(r["PreparationId"], out string prepId) || !Nonce32.IsMatch(prepId) ||
            !TryExactStr(r["LoadId"], out string loadId) || !Nonce32.IsMatch(loadId) ||
            !TryExactStr(p["SourceSha256"], out string srcSha) || !Hex64.IsMatch(srcSha) ||
            !Hex64.IsMatch(fp))
            return false;
        if (!TryExactInt(p["SeatCount"], out int n) || n < 2 || n > 10) return false;
        var seats = r["Seats"] as JsonArray;
        if (seats == null || seats.Count != n) return false;
        for (int i = 0; i < n; i++)
        {
            if (seats[i] is not JsonObject s ||
                !TryExactInt(s["Turn"], out int st) || st != turn ||
                !TryExactInt(s["Seat"], out int si) || si != i) return false;
        }
        var samples = r["Captures"] as JsonArray;
        if (samples == null || samples.Count < 3) return false;
        for (int i = samples.Count - 3; i < samples.Count; i++)
        {
            if (samples[i] is not JsonObject c ||
                !TryExactStr(c["Fingerprint"], out string cfp) || cfp != fp ||
                !TryExactBool(c["Automatic"], out bool auto) || auto)
                return false;
        }
        if (!TryExactInt(r["StartFrame"], out int startFrame) ||
            !TryExactInt(r["EndFrame"], out int endFrame) ||
            !TryExactInt(samples[samples.Count - 1]?["SandboxFrame"], out int lastFrame))
            return false;
        return lastFrame == endFrame && startFrame >= 0 && startFrame <= endFrame;
    }

    public static (string GameId, int Turn, int SeatCount, string Title, string Sha) SourceKey(JsonObject r)
    {
        var p = r["Plan"] as JsonObject ?? throw new InvalidDataException("Missing Plan");
        return (ReqExactStr(r["GameId"], "GameId"), ReqExactInt(r["Turn"], "Turn"), ReqExactInt(p["SeatCount"], "SeatCount"),
            ReqExactStr(p["SourceTitle"], "SourceTitle"), ReqExactStr(p["SourceSha256"], "SourceSha256").ToLowerInvariant());
    }

    public static bool SameSample(JsonObject doc, JsonObject receipt)
    {
        if (doc["Plan"] is not JsonObject p) return false;
        return TryExactStr(doc["GameId"], out string dg) && TryExactStr(receipt["GameId"], out string rg) && dg == rg &&
               TryExactStr(doc["LoadId"], out string dl) && TryExactStr(receipt["LoadId"], out string rl) && dl == rl &&
               TryExactInt(doc["Turn"], out int dt) && TryExactInt(receipt["Turn"], out int rt) && dt == rt &&
               TryExactInt(doc["EndFrame"], out int def) && TryExactInt(receipt["SandboxFrame"], out int rsf) && def <= rsf &&
               TryExactInt(doc["FingerprintVersion"], out int dfv) && TryExactInt(receipt["FingerprintVersion"], out int rfv) && dfv == rfv &&
               TryExactStr(doc["Fingerprint"], out string dfp) && TryExactStr(receipt["Fingerprint"], out string rfp) && dfp == rfp &&
               TryExactInt(p["SeatCount"], out int dsc) && TryExactInt(receipt["NumberOfMajorEmpires"], out int rsc) && dsc == rsc &&
               TryExactStr(p["SourceSha256"], out string ds) && TryExactStr(receipt["SourceSha256"], out string rs) &&
               string.Equals(ds, rs, StringComparison.OrdinalIgnoreCase);
    }

    public static HashSet<string> DiffLabels(JsonObject a, JsonObject b)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        var sa = a["Seats"]!.AsArray();
        var sb = b["Seats"]!.AsArray();
        void Diff(JsonObject o, JsonObject p, int seat, string prefix)
        {
            var keys = o.Select(k => k.Key).Union(p.Select(k => k.Key), StringComparer.Ordinal);
            foreach (string key in keys)
            {
                bool inO = o.ContainsKey(key), inP = p.ContainsKey(key);
                if (inO && inP && !ComparePort.Differences(o[key], p[key], key).Any()) continue;
                if (key == "Decisions" && o[key] is JsonObject doj && p[key] is JsonObject dpj)
                    Diff(doj, dpj, seat, "Decisions.");
                else
                    result.Add($"E{seat} " + (Labels.TryGetValue(prefix + key, out string? lbl) ? lbl : OtherArea));
            }
        }
        for (int j = 0; j < Math.Min(sa.Count, sb.Count); j++)
            Diff(sa[j]!.AsObject(), sb[j]!.AsObject(), j, string.Empty);
        bool fpDiff = !string.Equals(ReqExactStr(a["Fingerprint"], "Fingerprint"), ReqExactStr(b["Fingerprint"], "Fingerprint"), StringComparison.OrdinalIgnoreCase);
        Require((result.Count > 0) == fpDiff, "Seat summaries and fingerprint disagree");
        return result;
    }

    public static RepeatRow Summarize(JsonObject reference, IReadOnlyList<JsonObject> others)
    {
        bool refMet = TryExactBool(reference["ConditionsMet"], out bool rcm) && rcm;
        Require(Eligible(reference) && refMet, "Invalid reference");
        var loads = new HashSet<string>(StringComparer.Ordinal);
        var attempts = new HashSet<string>(StringComparer.Ordinal);
        var categories = new HashSet<string>(StringComparer.Ordinal);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var refKey = SourceKey(reference);
        int blocked = 0;
        var all = new List<JsonObject>(1 + others.Count) { reference };
        all.AddRange(others);
        foreach (var r in all)
        {
            Require(Eligible(r) && SourceKey(r) == refKey, "Repeat did not use the same source");
            string lid = ReqExactStr(r["LoadId"], "LoadId"), pid = ReqExactStr(r["PreparationId"], "PreparationId");
            Require(loads.Add(lid) && attempts.Add(pid), "Repeated load or preparation id");
            string fp = ReqExactStr(r["Fingerprint"], "Fingerprint");
            counts[fp] = counts.TryGetValue(fp, out int cur) ? cur + 1 : 1;
            foreach (string lbl in DiffLabels(reference, r)) categories.Add(lbl);
            if (!TryExactBool(r["ConditionsMet"], out bool cm) || !cm) blocked++;
        }
        string refFp = ReqExactStr(reference["Fingerprint"], "Fingerprint");
        return new RepeatRow
        {
            Turn = ReqExactInt(reference["Turn"], "Turn"),
            SourceSha256 = ReqExactStr(reference["Plan"]?["SourceSha256"], "SourceSha256").ToLowerInvariant(),
            Fingerprint = refFp, Loads = loads.Count, Equal = counts[refFp], Variants = counts.Count,
            Blocked = blocked, ChangeAreas = categories.OrderBy(s => s, StringComparer.Ordinal).ToList()
        };
    }

    private static bool IsReparse(string path) =>
        (File.Exists(path) || Directory.Exists(path)) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    public static void CopyGroup(string folder, string destination, JsonObject rec)
    {
        Require(!Directory.Exists(destination), "Destination already exists");
        Directory.CreateDirectory(destination);
        var names = new List<string> { "operator.json" };
        int seatCount = rec["Seats"]!.AsArray().Count;
        for (int i = 0; i < seatCount; i++) names.Add($"empire_{i}/human_view.json.gz");
        foreach (string rel in names)
        {
            string src = Path.Combine(folder, rel.Replace('/', Path.DirectorySeparatorChar));
            string parent = Path.GetDirectoryName(src)!;
            Require(File.Exists(src) && !IsReparse(src) && !IsReparse(parent), "Missing independent player file");
            string dst = Path.Combine(destination, rel.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            File.Copy(src, dst, overwrite: false);
            byte[] aHash = SHA256.HashData(File.ReadAllBytes(src)), bHash = SHA256.HashData(File.ReadAllBytes(dst));
            Require(aHash.SequenceEqual(bHash), "Archive copy mismatch");
        }
    }

    public static RepeatReport Analyze(string referenceDir, IReadOnlyList<string> repeatDirs, IReadOnlyList<string> reportDirs, int first, int last, string? samplesDir = null, string? outputDir = null, bool requireRepeat = false)
    {
        Require(first > 0 && first <= last && last - first < 10000, "Check the selected turn range");
        var extra = new Dictionary<int, List<string>>();
        foreach (string root in reportDirs)
        {
            foreach (string path in Directory.EnumerateFiles(root, "*.operator.json").OrderBy(p => p, StringComparer.Ordinal))
            {
                var r = ReadJson(path);
                if (!TryExactInt(r["Turn"], out int t) || !TryExactStr(r["PreparationId"], out string pid)) continue;
                if (Eligible(r) && t >= first && t <= last && Path.GetFileName(path).EndsWith("." + pid + ".operator.json", StringComparison.Ordinal))
                {
                    if (!extra.TryGetValue(t, out var list)) extra[t] = list = new List<string>();
                    list.Add(path);
                }
            }
        }
        var rows = new List<RepeatRow>();
        for (int t = first; t <= last; t++)
        {
            string name = $"turn_{t:D4}";
            string basePath = Path.Combine(referenceDir, "turns", name, "operator.json");
            var baseDoc = ReadJson(basePath);
            bool baseTurnOk = TryExactInt(baseDoc["Turn"], out int bt) && bt == t;
            bool baseMet = TryExactBool(baseDoc["ConditionsMet"], out bool bcm) && bcm;
            Require(Eligible(baseDoc) && baseTurnOk && baseMet, $"Invalid baseline at T{t}");
            var group = new List<(JsonObject Doc, string Path)> { (baseDoc, basePath) };
            foreach (string repRoot in repeatDirs)
            {
                string path = Path.Combine(repRoot, "turns", name, "operator.json");
                if (!File.Exists(path)) continue;
                var r = ReadJson(path);
                bool repMet = TryExactBool(r["ConditionsMet"], out bool rcm) && rcm;
                Require(Eligible(r) && repMet && SourceKey(baseDoc) == SourceKey(r), $"Invalid replicate at T{t}");
                group.Add((r, path));
            }
            if (requireRepeat) Require(group.Count >= 2, $"Missing systematic replicate at T{t}");
            var chosen = group[0];
            if (samplesDir != null)
            {
                var receipt = ReadJson(Path.Combine(samplesDir, name, "opening.json"));
                var candidates = group.Where(pair => SameSample(pair.Doc, receipt)).ToList();
                Require(candidates.Count == 1, $"No unique archive matching replay T{t}");
                chosen = candidates[0];
            }
            if (extra.TryGetValue(t, out var extraPaths))
            {
                foreach (string ep in extraPaths)
                {
                    var o = ReadJson(ep);
                    if (SourceKey(o) != SourceKey(baseDoc)) continue;
                    string opid = ReqExactStr(o["PreparationId"], "PreparationId"), olid = ReqExactStr(o["LoadId"], "LoadId");
                    var matches = group.Where(g => ReqExactStr(g.Doc["PreparationId"], "PreparationId") == opid || ReqExactStr(g.Doc["LoadId"], "LoadId") == olid).ToList();
                    if (matches.Count > 0) Require(matches.Count == 1 && !ComparePort.Differences(matches[0].Doc, o, "R").Any(), "Conflicting copy of a report");
                    else group.Add((o, ep));
                }
            }
            rows.Add(Summarize(chosen.Doc, group.Where(g => !ReferenceEquals(g.Doc, chosen.Doc)).Select(g => g.Doc).ToList()));
            if (outputDir != null) CopyGroup(Path.GetDirectoryName(chosen.Path)!, Path.Combine(outputDir, "turns", name), chosen.Doc);
        }
        return new RepeatReport { Scope = "operator", FingerprintVersion = FingerprintVersion, Rows = rows };
    }

    public static void WriteOutputs(RepeatReport data, string folder)
    {
        using (var fs = new FileStream(Path.Combine(folder, "repeats.json"), FileMode.CreateNew, FileAccess.Write, FileShare.None))
        using (var sw = new StreamWriter(fs, new UTF8Encoding(false)) { NewLine = "\n" })
            sw.Write(JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        using (var fs = new FileStream(Path.Combine(folder, "repeats.csv"), FileMode.CreateNew, FileAccess.Write, FileShare.None))
        using (var sw = new StreamWriter(fs, new UTF8Encoding(true)) { NewLine = "\n" })
        {
            sw.WriteLine("Turn,Independent loads,Matching openings,Distinct fingerprints,Fingerprint checks failed,Fields that differed");
            foreach (var x in data.Rows)
                sw.WriteLine($"{x.Turn},{x.Loads},{x.Equal},{x.Variants},{x.Blocked},{CsvCell(string.Join(" | ", x.ChangeAreas))}");
        }
    }

    public static int RunSelfTest(string repoRoot)
    {
        static void Check(bool ok, string msg) { if (!ok) throw new InvalidOperationException("RepeatsPort self-test failed: " + msg); }
        static JsonObject Fixture(string key, bool army = false, bool rejected = false)
        {
            string digest = new string(army ? 'A' : 'B', 64);
            var spec = new JsonObject { ["SourceTitle"] = "isolated", ["SourceSha256"] = new string('a', 64), ["SeatCount"] = 2, ["SourceTurn"] = 237, ["TargetTurn"] = 237 };
            if (rejected) spec["ExpectedFingerprint"] = new string('F', 64);
            var seats = new JsonArray();
            for (int i = 0; i < 2; i++) seats.Add(new JsonObject { ["Seat"] = i, ["Turn"] = 237, ["Decisions"] = new JsonObject { ["OtherArmies"] = army ? new JsonArray(55) : new JsonArray() }, ["MapDigest"] = digest });
            string id = new string(key[0], 32);
            return new JsonObject
            {
                ["Schema"] = 2, ["FingerprintVersion"] = FingerprintVersion, ["PreparationId"] = id, ["LoadId"] = id,
                ["GameId"] = "one", ["Turn"] = 237, ["Plan"] = spec, ["ConditionsMet"] = !rejected,
                ["Failures"] = rejected ? new JsonArray(Rejected[0]) : new JsonArray(), ["StartFrame"] = 300, ["EndFrame"] = 300,
                ["Fingerprint"] = digest, ["Seats"] = seats,
                ["Captures"] = new JsonArray(
                    new JsonObject { ["SandboxFrame"] = 300, ["Fingerprint"] = digest, ["Automatic"] = false },
                    new JsonObject { ["SandboxFrame"] = 300, ["Fingerprint"] = digest, ["Automatic"] = false },
                    new JsonObject { ["SandboxFrame"] = 300, ["Fingerprint"] = digest, ["Automatic"] = false })
            };
        }
        var row = Summarize(Fixture("a"), new[] { Fixture("b", true, true), Fixture("c") });
        Check(row.Loads == 3 && row.Equal == 2 && row.Blocked == 1 && row.Variants == 2 && row.ChangeAreas.Contains("E1 Map") && row.ChangeAreas.Contains("E0 Visible foreign armies"), "refusal counted per load");
        foreach (string sf in SetupFields) { var bad = Fixture("b"); bad["Plan"]!.AsObject()[sf] = true; Check(!Eligible(bad), "setup rejected: " + sf); }
        string tmp = ScenarioJson.CreatePhysicalTempDir("repeats_port_selftest_");
        try
        {
            var srcs = new[] { "r0", "r1", "r2" }.Select(x => Path.Combine(tmp, x)).ToArray();
            var sample = Fixture("b", true);
            var docs = new[] { Fixture("a"), sample, Fixture("c") };
            for (int i = 0; i < 3; i++)
            {
                string sub = Path.Combine(srcs[i], "turns", "turn_0237"); Directory.CreateDirectory(sub);
                File.WriteAllText(Path.Combine(sub, "operator.json"), docs[i].ToJsonString());
            }
            var receipt = sample.DeepClone().AsObject();
            receipt["SourceSha256"] = sample["Plan"]!["SourceSha256"]!.DeepClone();
            receipt["NumberOfMajorEmpires"] = 2; receipt["SandboxFrame"] = 301;
            string cam = Path.Combine(tmp, "camera", "turn_0237"); Directory.CreateDirectory(cam);
            File.WriteAllText(Path.Combine(cam, "opening.json"), receipt.ToJsonString());
            var analyzed = Analyze(srcs[0], new[] { srcs[1], srcs[2] }, Array.Empty<string>(), 237, 237, Path.Combine(tmp, "camera"), requireRepeat: true);
            Check(analyzed.Rows.Count == 1 && analyzed.Rows[0].Equal == 1 && analyzed.Rows[0].Fingerprint == ReqExactStr(sample["Fingerprint"], "Fingerprint"), "camera selects reference");
            bool threw = false;
            try { Analyze(srcs[0], Array.Empty<string>(), Array.Empty<string>(), 237, 237, Path.Combine(tmp, "camera")); } catch (InvalidDataException) { threw = true; }
            Check(threw, "missing camera match throws");
            Console.WriteLine("[PASS] RepeatsPort self-test: 3 groups passed");
            return 0;
        }
        finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); }
    }
}
