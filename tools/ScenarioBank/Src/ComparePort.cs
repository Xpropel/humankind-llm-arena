using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HumankindArena.ScenarioBank;

public static class ComparePort
{
    public sealed class FieldDifference
    {
        public string Path { get; set; } = string.Empty;
        public JsonNode? Before { get; set; }
        public JsonNode? After { get; set; }
        public bool? PresenceChanged { get; set; }
    }

    public sealed class CompareResult
    {
        public int Turn { get; set; }
        public bool SameSource { get; set; }
        public bool FingerprintMatched { get; set; }
        public bool WithinDesign { get; set; }
        public List<string> MissingChanges { get; set; } = new();
        public List<string> UnexpectedChanges { get; set; } = new();
        public List<FieldDifference> Changes { get; set; } = new();
    }

    private static readonly Regex Hex64 = new(@"^[0-9A-Fa-f]{64}\z", RegexOptions.CultureInvariant);
    private static readonly Regex Hex32Lower = new(@"^[0-9a-f]{32}\z", RegexOptions.CultureInvariant);

    private static bool ValidId32(string? value) =>
        value != null && Hex32Lower.IsMatch(value) && value.Any(c => c != '0');

    private static bool IsTruthy(JsonNode? node)
    {
        if (node == null) return false;
        if (ScenarioJson.IsBool(node, out bool b)) return b;
        if (ScenarioJson.IsNumber(node, out double d)) return d != 0d;
        if (ScenarioJson.IsStr(node, out string s)) return s.Length > 0;
        if (node is JsonArray arr) return arr.Count > 0;
        if (node is JsonObject obj) return obj.Count > 0;
        return true;
    }

    internal static bool AreJsonEqual(JsonNode? a, JsonNode? b)
    {
        if (a == null && b == null) return true;
        if (a == null || b == null) return false;
        if (a is JsonObject ao && b is JsonObject bo)
        {
            if (ao.Count != bo.Count) return false;
            foreach (var kv in ao)
                if (!bo.ContainsKey(kv.Key) || !AreJsonEqual(kv.Value, bo[kv.Key])) return false;
            return true;
        }
        if (a is JsonArray aa && b is JsonArray ba)
        {
            if (aa.Count != ba.Count) return false;
            for (int i = 0; i < aa.Count; i++)
                if (!AreJsonEqual(aa[i], ba[i])) return false;
            return true;
        }
        if (a is JsonValue av && b is JsonValue bv)
        {
            bool ab = ScenarioJson.IsBool(av, out bool abVal);
            bool bb = ScenarioJson.IsBool(bv, out bool bbVal);
            if (ab || bb) return ab && bb && abVal == bbVal;
            if (ScenarioJson.IsExactInt(av, out long al) && ScenarioJson.IsExactInt(bv, out long bl))
                return al == bl;
            if (ScenarioJson.IsNumber(av, out double ad) && ScenarioJson.IsNumber(bv, out double bd))
                return ad == bd;
            if (ScenarioJson.IsStr(av, out string aStr) && ScenarioJson.IsStr(bv, out string bStr))
                return aStr == bStr;
            return av.ToJsonString() == bv.ToJsonString();
        }
        return false;
    }

    public static JsonObject Load(string path)
    {
        const string err = "require two successful schema-2 operator reports";
        JsonObject doc = ScenarioJson.ReadStrictObject(path, rejectDuplicateKeys: false);
        var seats = ScenarioJson.GetArr(doc, "Seats") ?? throw new InvalidDataException(err);
        var plan = ScenarioJson.GetObj(doc, "Plan") ?? throw new InvalidDataException(err);
        if (!ScenarioJson.IsExactInt(doc["Schema"], out long schema) || schema != 2)
            throw new InvalidDataException(err);
        if (!IsTruthy(ScenarioJson.Prop(doc, "ConditionsMet")))
            throw new InvalidDataException(err);
        if (doc.ContainsKey("Failures") && IsTruthy(doc["Failures"]))
            throw new InvalidDataException(err);
        string? fp = ScenarioJson.GetStrOrNull(doc, "Fingerprint");
        if (!ScenarioJson.IsExactInt(doc["Turn"], out long turn) ||
            !ScenarioJson.IsExactInt(plan["TargetTurn"], out long targetTurn) ||
            !ScenarioJson.IsExactInt(plan["SeatCount"], out long seatCount))
            throw new InvalidDataException(err);
        bool seatsOk = seats.Count == seatCount;
        for (int i = 0; seatsOk && i < seats.Count; i++)
        {
            if (seats[i] is not JsonObject s ||
                !ScenarioJson.IsExactInt(s["Seat"], out long seatIdx) || seatIdx != i ||
                !ScenarioJson.IsExactInt(s["Turn"], out long seatTurn) || seatTurn != turn)
                seatsOk = false;
        }
        if (fp == null || !Hex64.IsMatch(fp) || turn != targetTurn || !seatsOk)
            throw new InvalidDataException(err);
        return doc;
    }

    public static IEnumerable<FieldDifference> Differences(JsonNode? a, JsonNode? b, string path)
    {
        if (a is JsonObject ao && b is JsonObject bo)
        {
            var keys = ao.Select(k => k.Key).Union(bo.Select(k => k.Key), StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal);
            foreach (string k in keys)
            {
                bool inA = ao.ContainsKey(k);
                bool inB = bo.ContainsKey(k);
                if (!inA || !inB)
                    yield return new FieldDifference { Path = path + "." + k, Before = inA ? ao[k]?.DeepClone() : null, After = inB ? bo[k]?.DeepClone() : null, PresenceChanged = true };
                else
                    foreach (var d in Differences(ao[k], bo[k], path + "." + k)) yield return d;
            }
        }
        else if (a is JsonArray aa && b is JsonArray ba)
        {
            if (aa.Count != ba.Count)
                yield return new FieldDifference { Path = path + ".length", Before = JsonValue.Create(aa.Count), After = JsonValue.Create(ba.Count) };
            int min = Math.Min(aa.Count, ba.Count);
            int max = Math.Max(aa.Count, ba.Count);
            for (int i = 0; i < min; i++)
                foreach (var d in Differences(aa[i], ba[i], $"{path}[{i}]")) yield return d;
            for (int i = min; i < max; i++)
                yield return new FieldDifference { Path = $"{path}[{i}]", Before = i < aa.Count ? aa[i]?.DeepClone() : null, After = i < ba.Count ? ba[i]?.DeepClone() : null, PresenceChanged = true };
        }
        else if (!AreJsonEqual(a, b))
        {
            yield return new FieldDifference { Path = path, Before = a?.DeepClone(), After = b?.DeepClone() };
        }
    }

    public static Dictionary<string, string> BuildIdentity(JsonObject doc)
    {
        const string err = "Missing or inconsistent capture build. Reopen the source with the current binaries.";
        if (doc["Modules"] is not JsonObject modules || doc["Build"] is not JsonObject build ||
            build["Game"] is not JsonObject game || !AreJsonEqual(game, modules))
            throw new InvalidDataException(err);
        string[] modKeys = { "Bridge", "Contracts", "Simulation" };
        string[] buildKeys = { "Contracts", "Host", "Client" };
        foreach (string k in modKeys) if (!ValidId32(ScenarioJson.GetStrOrNull(modules, k))) throw new InvalidDataException(err);
        foreach (string k in buildKeys) if (!ValidId32(ScenarioJson.GetStrOrNull(build, k))) throw new InvalidDataException(err);
        string? manuals = ScenarioJson.GetStrOrNull(build, "ManualsSha256");
        string? bContracts = ScenarioJson.GetStrOrNull(build, "Contracts");
        string? mContracts = ScenarioJson.GetStrOrNull(modules, "Contracts");
        if (bContracts != mContracts || manuals == null || !Hex64.IsMatch(manuals))
            throw new InvalidDataException(err);
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Bridge"] = ScenarioJson.GetStrOrNull(modules, "Bridge")!,
            ["Contracts"] = mContracts!,
            ["Simulation"] = ScenarioJson.GetStrOrNull(modules, "Simulation")!,
            ["Host"] = ScenarioJson.GetStrOrNull(build, "Host")!,
            ["Client"] = ScenarioJson.GetStrOrNull(build, "Client")!,
            ["ManualsSha256"] = manuals
        };
    }

    public static CompareResult Compare(JsonObject a, JsonObject b, IEnumerable<string>? expected = null, bool sameSource = false)
    {
        var idA = BuildIdentity(a);
        var idB = BuildIdentity(b);
        if (ScenarioJson.GetStrOrNull(a, "PluginVersion") != ScenarioJson.GetStrOrNull(b, "PluginVersion") ||
            idA.Any(kv => idB[kv.Key] != kv.Value))
            throw new InvalidDataException("Different capture builds. Reopen both arms using one build.");
        var seatsA = a["Seats"]!.AsArray();
        var seatsB = b["Seats"]!.AsArray();
        int turnA = ScenarioJson.IsExactInt(a["Turn"], out long ta) && ta >= int.MinValue && ta <= int.MaxValue
            ? (int)ta : throw new InvalidDataException("different turn or seat count");
        if (!ScenarioJson.IsExactInt(b["Turn"], out long tb) || ta != tb || seatsA.Count != seatsB.Count)
            throw new InvalidDataException("different turn or seat count");
        if (!AreJsonEqual(ScenarioJson.Prop(a, "FingerprintVersion"), ScenarioJson.Prop(b, "FingerprintVersion")))
            throw new InvalidDataException("different fingerprint versions, capture both arms with the same version");

        string? shaA = ScenarioJson.GetStrOrNull(ScenarioJson.GetObj(a, "Plan"), "SourceSha256");
        string? shaB = ScenarioJson.GetStrOrNull(ScenarioJson.GetObj(b, "Plan"), "SourceSha256");
        bool sourceEqual = !string.IsNullOrEmpty(shaA) && !string.IsNullOrEmpty(shaB) &&
            string.Equals(shaA, shaB, StringComparison.OrdinalIgnoreCase);

        var changes = new List<FieldDifference>();
        for (int i = 0; i < seatsA.Count; i++)
            changes.AddRange(Differences(seatsA[i], seatsB[i], $"E{i}"));
        var paths = new HashSet<string>(changes.Select(c => c.Path), StringComparer.Ordinal);
        bool exact = string.Equals(a["Fingerprint"]!.GetValue<string>(), b["Fingerprint"]!.GetValue<string>(), StringComparison.OrdinalIgnoreCase);
        if (exact != (changes.Count == 0))
            throw new InvalidDataException("fingerprint and reported fields disagree");

        var expSet = new HashSet<string>(expected ?? Array.Empty<string>(), StringComparer.Ordinal);
        bool consistent = paths.SetEquals(expSet) && (sourceEqual || !sameSource);
        return new CompareResult
        {
            Turn = turnA,
            SameSource = sourceEqual,
            FingerprintMatched = exact,
            WithinDesign = consistent,
            MissingChanges = expSet.Except(paths, StringComparer.Ordinal).OrderBy(s => s, StringComparer.Ordinal).ToList(),
            UnexpectedChanges = paths.Except(expSet, StringComparer.Ordinal).OrderBy(s => s, StringComparer.Ordinal).ToList(),
            Changes = changes
        };
    }

    public static int RunSelfTest(string repoRoot)
    {
        static void Check(bool ok, string msg)
        {
            if (!ok) throw new InvalidOperationException("ComparePort self-test failed: " + msg);
        }
        static JsonObject Fixture(string fp, string sha, decimal money, bool flag = true)
        {
            string id = new string('a', 32);
            var mods = new JsonObject { ["Bridge"] = id, ["Contracts"] = id, ["Simulation"] = id };
            return new JsonObject
            {
                ["Schema"] = 2, ["PluginVersion"] = "0.6.20", ["FingerprintVersion"] = 14,
                ["Turn"] = 10, ["ConditionsMet"] = true, ["Failures"] = new JsonArray(), ["Fingerprint"] = fp,
                ["Modules"] = mods.DeepClone(),
                ["Build"] = new JsonObject { ["Game"] = mods.DeepClone(), ["Contracts"] = id, ["Host"] = id, ["Client"] = id, ["ManualsSha256"] = new string('b', 64) },
                ["Plan"] = new JsonObject { ["TargetTurn"] = 10, ["SeatCount"] = 2, ["SourceSha256"] = sha },
                ["Seats"] = new JsonArray(
                    new JsonObject { ["Seat"] = 0, ["Turn"] = 10, ["MoneyStock"] = 100, ["Flag"] = flag },
                    new JsonObject { ["Seat"] = 1, ["Turn"] = 10, ["MoneyStock"] = money })
            };
        }

        string fpA = new string('A', 64), fpB = new string('B', 64), sha = new string('1', 64);
        var eq = Compare(Fixture(fpA, sha, 50), Fixture(fpA, sha, 50));
        Check(eq.FingerprintMatched && eq.WithinDesign && eq.SameSource && eq.Changes.Count == 0, "equal reports");
        var diff = Compare(Fixture(fpA, sha, 50), Fixture(fpB, sha, 75), new[] { "E1.MoneyStock" }, sameSource: true);
        Check(!diff.FingerprintMatched && diff.WithinDesign && diff.MissingChanges.Count == 0 && diff.UnexpectedChanges.Count == 0, "expected diff");
        var boolNum = Differences(JsonValue.Create(true), JsonValue.Create(1), "X").ToList();
        Check(boolNum.Count == 1 && boolNum[0].Path == "X", "bool vs int distinct");
        bool threw = false;
        try { Compare(Fixture(fpA, sha, 50), Fixture(fpA, sha, 75)); } catch (InvalidDataException) { threw = true; }
        Check(threw, "fingerprint mismatch rejected");
        Check(AreJsonEqual(JsonValue.Create(50), JsonValue.Create(50.0d)) &&
              !AreJsonEqual(JsonValue.Create(true), JsonValue.Create(1)), "int vs float equal and bool distinct");
        string badFailTmp = Path.Combine(Path.GetTempPath(), "sb_cmp_sr23_" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            JsonObject badDoc = Fixture(fpA, sha, 50);
            badDoc["Failures"] = "boom";
            File.WriteAllText(badFailTmp, badDoc.ToJsonString(), ScenarioJson.Utf8NoBom);
            bool badFailRejected = false;
            try { Load(badFailTmp); } catch (InvalidDataException) { badFailRejected = true; }
            Check(badFailRejected, "non-array truthy Failures rejected");
        }
        finally { if (File.Exists(badFailTmp)) File.Delete(badFailTmp); }
        Console.WriteLine("[PASS] ComparePort self-test: 6 checks passed");
        return 0;
    }
}
