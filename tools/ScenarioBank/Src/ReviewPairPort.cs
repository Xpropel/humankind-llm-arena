using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of <c>tools/ScenarioBank/review_pair.py</c> for local review of measured openings.
/// No game, model, external data, or automatic consent.
/// </summary>
public static class ReviewPairPort
{
    private static readonly Regex Hex64 = new(@"\A[0-9a-fA-F]{64}\z", RegexOptions.Compiled);
    private static readonly Regex PathRegex = new(@"\AE[0-9]\.[A-Za-z][A-Za-z0-9_.\[\]-]*\z", RegexOptions.Compiled);
    private static readonly Regex NameRegex = new("\\A[\\w.'\u2019() -]{1,60}\\z", RegexOptions.Compiled);
    private static readonly Regex SecretRegex = new("sk-|token|api.?key|authorization|password", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex VersionRegex = new(@"\A[0-9]+[.][0-9]+[.][0-9]+\z", RegexOptions.Compiled);
    private static readonly Regex ElemPrefix = new(@"\AE\d\.(Cities|Access|Relations)\[(\d+)\]", RegexOptions.Compiled);
    private static readonly Regex LicenseSlot = new("\\.Licenses\\[(\\d+)\\]", RegexOptions.Compiled);
    private static readonly Regex YieldPath = new(@"\AE(\d)\.Cities\[([0-9]+)\]\.Yields\.([A-Za-z]+)\z", RegexOptions.Compiled);

    private static readonly HashSet<string> CriteriaKeys = new(StringComparer.Ordinal)
    {
        "Schema", "Scope", "Mode", "FingerprintVersion", "SourceHash", "Turn", "SeatCount",
        "Players", "First", "Second", "ExpectedChanges", "ValuesHash", "Reviewed"
    };

    public static readonly Dictionary<string, string> Names = new(StringComparer.Ordinal)
    {
        ["MoneyStock"] = "Treasury",
        ["InfluenceStock"] = "Influence balance",
        ["CurrentEraIndex"] = "Current era",
        ["OwnFame"] = "Fame",
        ["MoneyNet"] = "Net Money per turn",
        ["InfluenceNet"] = "Influence per turn",
        ["ResearchNet"] = "Science per turn",
        ["CityCountingTowardCap"] = "Cities counted toward cap",
        ["Research"] = "Research",
        ["Industry"] = "Industry",
        ["Money"] = "Money",
        ["Science"] = "Science",
        ["Food"] = "Food",
        ["Faith"] = "Faith",
        ["Influence"] = "Influence",
        ["TotalAccessCount"] = "Copies available",
        ["PurchasedCount"] = "Licenses purchased",
        ["Population"] = "Population",
        ["StabilityCurrent"] = "Current stability",
        ["StabilityTarget"] = "Target stability",
        ["Visible"] = "Visible tiles",
        ["MapDigest"] = "Map digest",
        ["CurrentProductionStock"] = "Production stock",
        ["Discovered"] = "Explored tiles"
    };

    private static readonly JsonSerializerOptions HtmlSafeOpts = new()
    {
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string Signature(JsonNode? obj) => PairPort.Sha256Hex(PairPort.CanonicalJson(obj));

    public static string SafeJson(JsonNode value) =>
        value.ToJsonString(HtmlSafeOpts)
            .Replace("&", "\\u0026", StringComparison.Ordinal)
            .Replace("<", "\\u003c", StringComparison.Ordinal)
            .Replace(">", "\\u003e", StringComparison.Ordinal)
            .Replace("\u2028", "\\u2028", StringComparison.Ordinal)
            .Replace("\u2029", "\\u2029", StringComparison.Ordinal);

    internal static bool SeedHidden(JsonObject meta)
    {
        if (!meta.ContainsKey("WorldSeed"))
            return false;
        JsonNode? seed = meta["WorldSeed"];
        if (seed == null)
            return true;
        string? ver = PairPort.AsString(meta["BridgeVersion"]);
        if (meta["BridgeVersion"] != null)
        {
            if (ver == null || !VersionRegex.IsMatch(ver))
                return false;
            int[] parts = ver.Split('.').Select(s => int.Parse(s, CultureInfo.InvariantCulture)).ToArray();
            if (parts[0] > 0 || (parts[0] == 0 && (parts[1] > 6 || (parts[1] == 6 && parts[2] >= 17))))
                return false;
        }
        return PairPort.IsJsonInt(seed, out int iv) && iv == 0;
    }

    public static JsonObject Reference(JsonObject left, JsonObject right, JsonArray changes)
    {
        JsonObject a = (JsonObject)left["Plan"]!;
        JsonObject b = (JsonObject)right["Plan"]!;
        string? shaA = PairPort.AsString(a["SourceSha256"]);
        string? shaB = PairPort.AsString(b["SourceSha256"]);
        PairPort.Require(
            PairPort.IsJsonInt(left["FingerprintVersion"], out int fpL) && fpL == PairPort.FingerprintVersion &&
            PairPort.IsJsonInt(right["FingerprintVersion"], out int fpR) && fpR == PairPort.FingerprintVersion &&
            PairPort.JsonEqual(left["Turn"], right["Turn"]) &&
            PairPort.JsonEqual(a["Players"], b["Players"]) &&
            shaA != null && shaB != null && string.Equals(shaA, shaB, StringComparison.OrdinalIgnoreCase),
            "Expected a verified comparison from this source, turn and group");
        string[] expected = changes.Select(c => PairPort.AsString(c?["Path"]) ?? string.Empty)
            .OrderBy(s => s, StringComparer.Ordinal).ToArray();
        return new JsonObject
        {
            ["Schema"] = 1,
            ["Scope"] = "operator",
            ["Mode"] = "ReviewedOpening",
            ["FingerprintVersion"] = PairPort.FingerprintVersion,
            ["SourceHash"] = shaA!.ToLowerInvariant(),
            ["Turn"] = left["Turn"]!.DeepClone(),
            ["SeatCount"] = a["SeatCount"]!.DeepClone(),
            ["Players"] = a["Players"]?.DeepClone(),
            ["First"] = left["Fingerprint"]!.DeepClone(),
            ["Second"] = right["Fingerprint"]!.DeepClone(),
            ["ExpectedChanges"] = new JsonArray(expected.Select(s => (JsonNode)s).ToArray()),
            ["ValuesHash"] = Signature(changes)
        };
    }

    public static string[] Criteria(JsonObject document)
    {
        var keys = new HashSet<string>(document.Select(kv => kv.Key), StringComparer.Ordinal);
        PairPort.Require(keys.SetEquals(CriteriaKeys) &&
            PairPort.IsJsonBool(document["Reviewed"], out bool rev) && rev &&
            PairPort.IsJsonInt(document["Schema"], out int schema) && schema == 1 &&
            PairPort.AsString(document["Scope"]) == "operator" &&
            PairPort.AsString(document["Mode"]) == "ReviewedOpening" &&
            PairPort.IsJsonInt(document["FingerprintVersion"], out int fpv) && fpv == PairPort.FingerprintVersion,
            "Select the JSON exported after reviewing every row");
        foreach (string k in new[] { "SourceHash", "First", "Second", "ValuesHash" })
        {
            string? val = PairPort.AsString(document[k]);
            PairPort.Require(val != null && Hex64.IsMatch(val), "Expected a verified comparison from this source, turn and group");
        }
        PairPort.Require(document["ExpectedChanges"] is JsonArray arr, "Expected a verified comparison from this source, turn and group");
        string[] fields = ((JsonArray)document["ExpectedChanges"]!).Select(n => PairPort.AsString(n) ?? string.Empty).ToArray();
        string[] sortedUnique = fields.Distinct(StringComparer.Ordinal).OrderBy(s => s, StringComparer.Ordinal).ToArray();
        bool fpDiff = !string.Equals(PairPort.AsString(document["First"]), PairPort.AsString(document["Second"]), StringComparison.OrdinalIgnoreCase);
        PairPort.Require(fields.SequenceEqual(sortedUnique, StringComparer.Ordinal) &&
            fields.All(f => PathRegex.IsMatch(f)) && (fields.Length > 0) == fpDiff,
            "Expected a verified comparison from this source, turn and group");
        return fields;
    }

    public static Dictionary<string, JsonObject> Pin(Dictionary<string, JsonObject> plans, JsonObject review)
    {
        Criteria(review);
        var output = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var (arm, key) in new[] { ("A", "First"), ("B", "Second") })
        {
            JsonObject row = plans[arm];
            string? rowSha = PairPort.AsString(row["SourceSha256"]);
            JsonNode? rowFpNode = row["ExpectedFingerprint"];
            string? rowFp = PairPort.AsString(rowFpNode);
            string revFp = PairPort.AsString(review[key])!;
            PairPort.Require(
                rowSha != null && (rowFpNode == null || rowFp != null) &&
                string.Equals(rowSha.ToLowerInvariant(), PairPort.AsString(review["SourceHash"]), StringComparison.Ordinal) &&
                PairPort.JsonEqual(row["TargetTurn"], review["Turn"]) &&
                PairPort.JsonEqual(row["SeatCount"], review["SeatCount"]) &&
                Signature(row["Players"]) == Signature(review["Players"]) &&
                (string.IsNullOrEmpty(rowFp) || string.Equals(rowFp, revFp, StringComparison.OrdinalIgnoreCase)),
                "The plan conflicts with the reviewed source or fingerprint");
            var clone = (JsonObject)row.DeepClone();
            clone["ExpectedFingerprint"] = revFp;
            output[arm] = clone;
        }
        return output;
    }

    public static (JsonObject A, JsonObject B, JsonArray Changes) Observations(string leftPath, string rightPath, string repoRoot)
    {
        var (a, _) = PairPort.CheckedCapture(leftPath, repoRoot);
        var (b, _) = PairPort.CheckedCapture(rightPath, repoRoot);
        PairPort.Require(PairPort.AsString(a["LoadId"]) != PairPort.AsString(b["LoadId"]) &&
                         PairPort.AsString(a["PreparationId"]) != PairPort.AsString(b["PreparationId"]),
                         "Expected a verified comparison from this source, turn and group");
        JsonObject facts = PairPort.CompareCaptures(a, b, Array.Empty<string>(), sameSource: true);
        PairPort.Require(PairPort.IsJsonBool(facts["SameSource"], out bool sameSrc) && sameSrc, "Expected a verified comparison from this source, turn and group");
        return (a, b, (JsonArray)facts["Changes"]!.DeepClone());
    }

    public static void Verify(string leftPath, string rightPath, JsonObject review, string repoRoot)
    {
        var (a, b, diff) = Observations(leftPath, rightPath, repoRoot);
        JsonObject candidate = Reference(a, b, diff);
        candidate["Reviewed"] = true;
        PairPort.Require(Signature(candidate) == Signature(review),
            "The reloaded opening differs from the operator's reviewed measurements");
    }

    public static string SafeName(JsonNode? node)
    {
        string? s = PairPort.AsString(node);
        return s != null && NameRegex.IsMatch(s) && !SecretRegex.IsMatch(s) ? s : string.Empty;
    }

    private static Dictionary<(int, string, string), string> Labels(string reportPath, JsonObject rec)
    {
        var result = new Dictionary<(int, string, string), string>();
        string dir = Path.GetDirectoryName(Path.GetFullPath(reportPath))!;
        foreach (JsonNode? seatNode in (JsonArray)rec["Seats"]!)
        {
            PairPort.Require(PairPort.IsJsonInt(seatNode?["Seat"], out int seatIdx), "Invalid seat index");
            string archive = Path.Combine(dir, $"empire_{seatIdx}", "human_view.json.gz");
            if (!File.Exists(archive)) continue;
            string json;
            using (var fs = File.OpenRead(archive))
            using (var gz = new GZipStream(fs, CompressionMode.Decompress))
            using (var sr = new StreamReader(gz, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
                json = sr.ReadToEnd();
            JsonObject view = PairPort.ParseStrictJsonObject(json);
            JsonObject meta = (JsonObject)view["Meta"]!;
            PairPort.Require(PairPort.IsJsonInt(meta["EmpireIndex"], out int ei) && ei == seatIdx &&
                PairPort.JsonEqual(meta["SandboxFrame"], rec["EndFrame"]) && SeedHidden(meta) &&
                PairPort.JsonEqual(meta["GameId"], rec["GameId"]) &&
                PairPort.JsonEqual(meta["LoadId"], rec["LoadId"]) &&
                PairPort.JsonEqual(meta["Turn"], rec["Turn"]),
                "Mixed or invalid human_view archive");
            if (view["Settlements"] is JsonArray cities)
                foreach (JsonNode? c in cities)
                    if (c is JsonObject co && co["SettlementGuid"] != null)
                        result[(seatIdx, "city", co["SettlementGuid"]!.ToString())] = SafeName(co["Name"]);
            if (view["Economy"]?["Resources"] is JsonArray resources)
                foreach (JsonNode? r in resources)
                    if (r is JsonObject ro &&
                        PairPort.IsJsonBool(ro["IsDiscovered"], out bool disc) && disc &&
                        PairPort.IsJsonBool(ro["HasAppeared"], out bool app) && app &&
                        !(PairPort.IsJsonBool(ro["HaveGodAccess"], out bool god) && god))
                    {
                        string loc = SafeName(ro["LocalizedName"]);
                        foreach (string k in new[] { "Name", "MapResourceName" })
                        {
                            string? rn = PairPort.AsString(ro[k]);
                            if (!string.IsNullOrEmpty(rn))
                                result[(seatIdx, "resource", rn!)] = loc;
                        }
                    }
        }
        return result;
    }

    private static string ElementLabel(JsonObject rec, Dictionary<(int, string, string), string> lookup, string path)
    {
        Match m = ElemPrefix.Match(path);
        if (!m.Success) return string.Empty;
        int seatIdx = path[1] - '0';
        JsonObject seat = (JsonObject)rec["Seats"]![seatIdx]!;
        string section = m.Groups[1].Value;
        int idx = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        if (seat[section] is not JsonArray rows || idx >= rows.Count || rows[idx] is not JsonObject row)
            return string.Empty;
        if (section == "Cities")
        {
            string guid = row["SettlementGuid"]?.ToString() ?? string.Empty;
            string label = lookup.TryGetValue((seatIdx, "city", guid), out string? found) && found.Length > 0 ? found : "City";
            return PairPort.IsJsonInt(row["TileIndex"], out int tile) ? $"{label} · Tile {tile}" : label;
        }
        if (section == "Access")
        {
            string key = SafeName(row["Name"]);
            return lookup.TryGetValue((seatIdx, "resource", key), out string? found) && found.Length > 0 ? found : key;
        }
        string place = PairPort.IsJsonInt(row["OtherEmpireIndex"], out int other) ? $"With E{other}" : string.Empty;
        Match slot = LicenseSlot.Match(path);
        if (slot.Success && row["Licenses"] is JsonArray lic && int.Parse(slot.Groups[1].Value, CultureInfo.InvariantCulture) is int li && li < lic.Count)
        {
            string key = SafeName(lic[li]?["ResourceType"]);
            string res = lookup.TryGetValue((seatIdx, "resource", key), out string? found) && found.Length > 0 ? found : key;
            return string.Join(" · ", new[] { place, res }.Where(s => s.Length > 0));
        }
        return place;
    }

    public static string Display(JsonNode? v)
    {
        if (v == null) return "Unrecorded";
        if (PairPort.IsJsonBool(v, out bool bv)) return bv ? "Yes" : "No";
        if (PairPort.IsJsonNumber(v)) return v.ToJsonString();
        string? sv = PairPort.AsString(v);
        if (sv != null && Hex64.IsMatch(sv)) return sv[..12] + "…";
        string cleaned = SafeName(v);
        return cleaned.Length > 0 ? cleaned : "See observed.json";
    }

    private static bool IsTruthyGuid(JsonNode? node)
    {
        if (node == null) return false;
        if (PairPort.IsJsonBool(node, out bool b)) return b;
        if (PairPort.IsJsonNumber(node)) return double.Parse(node.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture) != 0.0;
        if (PairPort.AsString(node) is string s) return s.Length > 0;
        return true;
    }

    private static string TrimFracZeros(string s) => s.Contains('.', StringComparison.Ordinal) ? s.TrimEnd('0').TrimEnd('.') : s;

    private static string FormatSignedDecimal(decimal dv)
    {
        string text = TrimFracZeros(dv.ToString(CultureInfo.InvariantCulture));
        return (dv >= 0m ? "+" : string.Empty) + text;
    }

    private static string FormatSignedDouble(double dv)
    {
        PairPort.Require(double.IsFinite(dv), "Non-finite numeric delta");
        string text = TrimFracZeros(dv.ToString("0.############################", CultureInfo.InvariantCulture));
        if (text == "-0") text = "0";
        return (dv >= 0.0 ? "+" : string.Empty) + text;
    }

    private static (bool IsDouble, decimal Dec, double Dbl) DiffNumbers(JsonNode beforeNode, JsonNode afterNode)
    {
        string bs = beforeNode.ToJsonString(), asStr = afterNode.ToJsonString();
        const decimal SafeDecLimit = 30000000000000000000000000000m;
        if (decimal.TryParse(bs, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal bd) &&
            decimal.TryParse(asStr, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal ad) &&
            Math.Abs(bd) <= SafeDecLimit && Math.Abs(ad) <= SafeDecLimit)
            return (false, ad - bd, 0.0);
        return (true, 0m, double.Parse(asStr, NumberStyles.Float, CultureInfo.InvariantCulture) - double.Parse(bs, NumberStyles.Float, CultureInfo.InvariantCulture));
    }

    private static (int Count, bool IsDouble, decimal Dec, double Dbl) AddSum(
        (int Count, bool IsDouble, decimal Dec, double Dbl) cur,
        (bool IsDouble, decimal Dec, double Dbl) delta)
    {
        const decimal SafeDecLimit = 30000000000000000000000000000m;
        if (!cur.IsDouble && !delta.IsDouble && Math.Abs(cur.Dec) <= SafeDecLimit && Math.Abs(delta.Dec) <= SafeDecLimit)
            return (cur.Count + 1, false, cur.Dec + delta.Dec, 0.0);
        double left = cur.IsDouble ? cur.Dbl : (double)cur.Dec;
        double right = delta.IsDouble ? delta.Dbl : (double)delta.Dec;
        return (cur.Count + 1, true, 0m, left + right);
    }

    public static string Render(string leftPath, string rightPath, string repoRoot)
    {
        var (a, b, diff) = Observations(leftPath, rightPath, repoRoot);
        var sums = new Dictionary<string, (int Count, bool IsDouble, decimal Dec, double Dbl)>(StringComparer.Ordinal);
        foreach (JsonNode? node in diff)
        {
            JsonObject change = (JsonObject)node!;
            string path = PairPort.AsString(change["Path"])!;
            Match m = YieldPath.Match(path);
            if (!m.Success || !Names.TryGetValue(m.Groups[3].Value, out string? cn) ||
                !PairPort.IsJsonNumber(change["Before"]) || !PairPort.IsJsonNumber(change["After"])) continue;
            int seatIdx = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            int ci = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            JsonObject? x = a["Seats"]?[seatIdx]?["Cities"]?[ci] as JsonObject;
            JsonObject? y = b["Seats"]?[seatIdx]?["Cities"]?[ci] as JsonObject;
            if (x == null || y == null || PairPort.AsString(x["Status"]) != "City" || PairPort.AsString(y["Status"]) != "City" ||
                !IsTruthyGuid(x["SettlementGuid"]) || !PairPort.JsonEqual(x["SettlementGuid"], y["SettlementGuid"])) continue;
            var dval = DiffNumbers(change["Before"]!, change["After"]!);
            string label = $"E{seatIdx} · {cn}";
            sums[label] = sums.TryGetValue(label, out var cur) ? AddSum(cur, dval) : (1, dval.IsDouble, dval.Dec, dval.Dbl);
        }
        JsonObject review = Reference(a, b, diff);
        var reviewedCheck = (JsonObject)review.DeepClone();
        reviewedCheck["Reviewed"] = true;
        Criteria(reviewedCheck);
        var fa = Labels(leftPath, a);
        var fb = Labels(rightPath, b);
        var rows = new JsonArray();
        foreach (JsonNode? node in diff)
        {
            JsonObject d = (JsonObject)node!;
            string key = PairPort.AsString(d["Path"])!;
            string u = ElementLabel(a, fa, key), v = ElementLabel(b, fb, key);
            string last = key.Split('.').Last();
            string title = u != v ? "Object changed" : (Names.TryGetValue(last, out string? found) ? found : string.Empty);
            string? delta = null;
            if (PairPort.IsJsonNumber(d["Before"]) && PairPort.IsJsonNumber(d["After"]))
            {
                var dval = DiffNumbers(d["Before"]!, d["After"]!);
                delta = dval.IsDouble ? FormatSignedDouble(dval.Dbl) : FormatSignedDecimal(dval.Dec);
            }
            rows.Add(new JsonObject
            {
                ["path"] = key, ["field"] = title,
                ["object"] = u == v ? u : $"{(u.Length > 0 ? u : "None")} → {(v.Length > 0 ? v : "None")}",
                ["before"] = Display(d["Before"]), ["after"] = Display(d["After"]), ["delta"] = delta
            });
        }
        var totals = new JsonArray(sums.Select(kv => (JsonNode)new JsonObject
        {
            ["label"] = kv.Key, ["n"] = kv.Value.Count,
            ["net"] = kv.Value.IsDouble ? FormatSignedDouble(kv.Value.Dbl) : FormatSignedDecimal(kv.Value.Dec)
        }).ToArray());
        string payload = SafeJson(new JsonObject { ["design"] = review, ["rows"] = rows, ["totals"] = totals });
        string sbDir = Path.Combine(repoRoot, "tools", "ScenarioBank");
        string html = File.ReadAllText(Path.Combine(sbDir, "review_pair.html"), Encoding.UTF8);
        string goods = File.ReadAllText(Path.Combine(sbDir, "resource_labels.js"), Encoding.UTF8);
        return html.Replace("/* LAB_GOODS */", goods, StringComparison.Ordinal).Replace("<!-- DATA -->", payload, StringComparison.Ordinal);
    }

    public static int RunSelfTest(string repoRoot)
    {
        string release = PairPort.ReadReleaseVersion(repoRoot);
        string tmp = ScenarioJson.CreatePhysicalTempDir("sr11_review_");
        Directory.CreateDirectory(tmp);
        try
        {
            PairPort.Require(SafeName("Paris") == "Paris" && SafeName("bad_token_val") == string.Empty && SafeName("x<script>") == string.Empty, "SafeName redaction failed");
            PairPort.Require(SafeJson(new JsonObject { ["x"] = "<&>" }).Contains("\\u003c\\u0026\\u003e", StringComparison.Ordinal), "SafeJson escaping failed");
            PairPort.Require(SeedHidden(new JsonObject { ["WorldSeed"] = null, ["BridgeVersion"] = "0.6.20" }), "SeedHidden null failed");
            PairPort.Require(!SeedHidden(new JsonObject { ["WorldSeed"] = 0, ["BridgeVersion"] = "0.6.17" }), "SeedHidden 0.6.17 zero must fail");
            PairPort.Require(SeedHidden(new JsonObject { ["WorldSeed"] = 0, ["BridgeVersion"] = "0.6.16" }), "SeedHidden legacy zero failed");
            PairPort.Require(!SeedHidden(new JsonObject()), "SeedHidden missing must fail");
            string save = Path.Combine(tmp, "RevSave.ctr");
            PairPort.WriteSyntheticSave(save, 15, "RevSave");
            string sha = PairPort.ArchiveInfo(save).Sha256Lower;
            string left = Path.Combine(tmp, "left.json"), right = Path.Combine(tmp, "right.json");
            JsonObject docA = PairPort.BuildSyntheticCapture(release, "RevSave.ctr", "RevSave", 15, sha, "11111111111111111111111111111111", "la", 10, new string('d', 64));
            JsonObject docB = PairPort.BuildSyntheticCapture(release, "RevSave.ctr", "RevSave", 15, sha, "22222222222222222222222222222222", "lb", 18, new string('e', 64));
            PairPort.WriteFreshJson(left, docA);
            PairPort.WriteFreshJson(right, docB);
            var (a, b, diff) = Observations(left, right, repoRoot);
            JsonObject review = Reference(a, b, diff);
            review["Reviewed"] = true;
            PairPort.Require(Criteria(review).SequenceEqual(new[] { "E1.MoneyStock" }), "Criteria valid failed");
            Verify(left, right, review, repoRoot);
            var bad = (JsonObject)review.DeepClone();
            bad["Reviewed"] = false;
            bool rejected = false;
            try { Criteria(bad); } catch (InvalidDataException) { rejected = true; }
            PairPort.Require(rejected, "unreviewed criteria must reject");
            string rendered = Render(left, right, repoRoot);
            PairPort.Require(rendered.Contains("E1.MoneyStock", StringComparison.Ordinal) && !rendered.Contains("<!-- DATA -->", StringComparison.Ordinal), "Render failed");
            PairPort.Require(rendered.Contains("<html lang=\"en\">", StringComparison.Ordinal) &&
                rendered.Contains("Review starting conditions", StringComparison.Ordinal) &&
                rendered.Contains("Treasury", StringComparison.Ordinal) &&
                Display(null) == "Unrecorded" && Display(JsonValue.Create(false)) == "No", "English comparison labels");
            PairPort.Require(Signature(JsonNode.Parse("{\"\\ue000\":1,\"\\uD800\\uDC00\":2}")) == "8706b5798a29d65739b3d1bbb1d009f87d005c71c8130c5353c4990c15ddfec8" &&
                Signature(JsonNode.Parse("{\"x\":1.00}")) == "bf32f56236899e13ef54db875d136c6cbcc65244464829c54911aa9069b0ae25" &&
                Signature(new JsonObject { ["x"] = "\u0085\u009f" }) == "f7bf9231f88f0ed72a3e79c10f0c27cc1769f8d09f9b7169df9cf51b750d4b5c" &&
                Signature(JsonNode.Parse("{\"a\":0,\"b\":-0.0,\"c\":10.50,\"d\":1e30,\"e\":1e-5,\"f\":1e-4,\"g\":1e15,\"h\":1e16,\"i\":123456789012345678901234567890}")) == "e3d2928207709a941b09283524faa25705d986ac4db1a22a2b828cd4f401e54a", "Signature parity mismatch");
            var planMap = new Dictionary<string, JsonObject> { ["A"] = (JsonObject)docA["Plan"]!.DeepClone(), ["B"] = (JsonObject)docB["Plan"]!.DeepClone() };
            var upRev = (JsonObject)review.DeepClone(); upRev["SourceHash"] = sha.ToUpperInvariant();
            bool rejUpSha = false, rejBadFp = false;
            try { Pin(planMap, upRev); } catch (InvalidDataException) { rejUpSha = true; }
            planMap["A"]["ExpectedFingerprint"] = 123;
            try { Pin(planMap, review); } catch (InvalidDataException) { rejBadFp = true; }
            var bigDiff = DiffNumbers(JsonNode.Parse("1e30")!, JsonNode.Parse("2e30")!);
            var decDiff = DiffNumbers(JsonNode.Parse("10")!, JsonNode.Parse("10.50")!);
            PairPort.Require(rejUpSha && rejBadFp && !IsTruthyGuid(JsonNode.Parse("0")) && IsTruthyGuid(JsonNode.Parse("7")) &&
                FormatSignedDouble(bigDiff.Dbl) == "+1000000000000000000000000000000" && FormatSignedDecimal(decDiff.Dec) == "+0.5", "SR-22 ReviewPairPort parity failed");
            Console.WriteLine("ReviewPairPort self-test OK");
            return 0;
        }
        finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); }
    }
}
