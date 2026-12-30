using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/test_lab.py (Part 1: core tests + fixtures).
/// Uses existing BankPort, CalibratePort, ComparePort, MapDifferencePort, OutcomesPort,
/// PairPort, ReviewPairPort, RunPairPort, SeatOptionsPort, and StudioPort APIs directly.
/// </summary>
public static partial class SbTestLabPort
{
    private static void ExpectFail<TEx>(Action act, string label) where TEx : Exception
    {
        bool threw = false;
        try { act(); }
        catch (TEx) { threw = true; }
        ScenarioJson.Check(threw, $"expected {typeof(TEx).Name}: {label}");
    }

    private static string StubSave(string root, int turn, string title)
    {
        string path = Path.Combine(root, title + ".ctr");
        using var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        foreach (string k in new[] { "AI.bin", "Sandbox.bin", "SaveDescriptor.bin" })
            using (Stream s = zip.CreateEntry(k).Open()) { }
        using var meta = new StreamWriter(zip.CreateEntry("Meta.xml").Open(), ScenarioJson.Utf8NoBom);
        meta.Write($"<Meta><Key>Turn</Key><Value>{turn}</Value><Key>Title</Key><Value>{title}</Value><Key>IsSoloSave</Key><Value>True</Value></Meta>");
        return path;
    }

    private static string Capture(string root, string release, string sha, string name, int amount = 15)
    {
        var plan = new JsonObject
        {
            ["SeatCount"] = 2, ["SourceTitle"] = "solo", ["SourceFile"] = "solo.ctr",
            ["SourceTurn"] = 300, ["SourceSha256"] = sha, ["TargetTurn"] = 300,
            ["CheckpointTitle"] = "Must be removed",
            ["Players"] = new JsonObject
            {
                ["Seats"] = new JsonArray(1), ["Turns"] = 2, ["ManualBattles"] = true
            }
        };
        if (amount != 15)
            plan["Stocks"] = new JsonArray(new JsonObject { ["Seat"] = 1, ["Money"] = amount });
        var mods = new JsonObject
        {
            ["Bridge"] = new string('b', 32),
            ["Contracts"] = new string('c', 32),
            ["Simulation"] = new string('d', 32)
        };
        var doc = new JsonObject
        {
            ["Schema"] = 2, ["FingerprintVersion"] = BankPort.FingerprintVersion,
            ["GameId"] = "game", ["LoadId"] = name, ["PreparationId"] = new string(name[0], 32),
            ["PluginVersion"] = release, ["Turn"] = 300, ["StartFrame"] = 20, ["EndFrame"] = 23,
            ["ConditionsMet"] = true, ["Failures"] = new JsonArray(),
            ["Fingerprint"] = new string(amount == 15 ? 'A' : 'B', 64),
            ["Plan"] = plan,
            ["Seats"] = new JsonArray(
                new JsonObject { ["Turn"] = 300, ["Seat"] = 0, ["IsAlive"] = true, ["MoneyStock"] = 10 },
                new JsonObject { ["Turn"] = 300, ["Seat"] = 1, ["IsAlive"] = true, ["MoneyStock"] = amount }),
            ["Modules"] = mods,
            ["Build"] = new JsonObject
            {
                ["Game"] = mods.DeepClone(), ["Contracts"] = new string('c', 32),
                ["Host"] = new string('e', 32), ["Client"] = new string('f', 32),
                ["ManualsSha256"] = new string('0', 64)
            }
        };
        string path = Path.Combine(root, name + ".json");
        File.WriteAllText(path, doc.ToJsonString(ScenarioJson.CompactJson), ScenarioJson.Utf8NoBom);
        return path;
    }

    private static void TestExplicitHiddenSeedOnly()
    {
        ScenarioJson.Check(BankPort.SeedHidden(new JsonObject { ["WorldSeed"] = null }), "null seed");
        ScenarioJson.Check(BankPort.SeedHidden(new JsonObject { ["WorldSeed"] = 0 }), "legacy 0 seed");
        ScenarioJson.Check(BankPort.SeedHidden(new JsonObject { ["WorldSeed"] = 0, ["BridgeVersion"] = "0.6.16" }), "0.6.16 0 seed");
        foreach (string v in new[] { "0.6.17", "0.7.0", "unknown" })
            ScenarioJson.Check(!BankPort.SeedHidden(new JsonObject { ["WorldSeed"] = 0, ["BridgeVersion"] = v }), "rejected version " + v);
        JsonObject[] bad =
        {
            new(),
            new() { ["WorldSeed"] = false },
            new() { ["WorldSeed"] = "0" },
            new() { ["WorldSeed"] = 1 },
            new() { ["WorldSeed"] = 0.0 }
        };
        foreach (JsonObject obj in bad)
            ScenarioJson.Check(!BankPort.SeedHidden(obj), "bad seed shape rejected");
    }

    private static void TestOldOpeningReadableButCannotMix(string root, string release, string sha, string repoRoot)
    {
        JsonObject old = ComparePort.Load(Capture(root, release, sha, "a"));
        old["FingerprintVersion"] = 13;
        JsonObject current = ComparePort.Load(Capture(root, release, sha, "b"));
        ScenarioJson.Check(ScenarioJson.IsExactInt(current["FingerprintVersion"], out long cfv) && cfv > 13, "current > 13");
        ExpectFail<InvalidDataException>(() => ComparePort.Compare(old, current), "mixed fpv compare");

        string opPath = Path.Combine(root, "operator.json");
        File.WriteAllText(opPath, old.ToJsonString(ScenarioJson.CompactJson), ScenarioJson.Utf8NoBom);
        ScenarioJson.Check(MapDifferencePort.Scope(root, old) == root, "MapDifferencePort.Scope returns archive dir");
        ExpectFail<InvalidDataException>(() => MapDifferencePort.CellChanges(old, current, root, root), "mixed map diff");
        ExpectFail<InvalidDataException>(() => PairPort.CheckedCapture(opPath, repoRoot), "old fpv CheckedCapture");
        ScenarioJson.Check(BankPort.ReadableFingerprint(JsonValue.Create(13)), "readable 13");
        JsonNode?[] malformed = { null, JsonValue.Create(true), JsonValue.Create(13.0), JsonValue.Create("13"), JsonValue.Create(BankPort.FingerprintVersion + 1) };
        foreach (JsonNode? m in malformed)
            ScenarioJson.Check(!BankPort.ReadableFingerprint(m), "malformed fpv rejected");
    }

    private static void TestMixedBuildsDoNotFormControlPair(string root, string release, string sha)
    {
        JsonObject a = ComparePort.Load(Capture(root, release, sha, "a"));
        (string Where, string Field)[] mutations =
        {
            ("Build", "Host"), ("Build", "Client"), ("Build", "ManualsSha256"),
            ("Modules", "Bridge"), ("Modules", "Simulation"), ("Modules", "Contracts")
        };
        foreach (var (where, field) in mutations)
        {
            JsonObject b = ComparePort.Load(Capture(root, release, sha, "b"));
            string existing = ScenarioJson.GetStrOrNull(ScenarioJson.GetObj(b, where), field)!;
            string flipped = new string('1', existing.Length);
            b[where]![field] = flipped;
            if (where == "Modules")
            {
                b["Build"]!["Game"]![field] = flipped;
                if (field == "Contracts") b["Build"]![field] = flipped;
            }
            ExpectFail<InvalidDataException>(() => ComparePort.Compare(a, b, Array.Empty<string>(), sameSource: true),
                $"build mismatch {where}.{field}");
        }
        a.Remove("Build");
        ExpectFail<InvalidDataException>(() => ComparePort.Compare(a, a, Array.Empty<string>(), sameSource: true), "missing Build");
    }

    private static void TestBothArmsMustBePinnedPairForPaidTrials(string root, string release, string save, string sha, string repoRoot)
    {
        string dest = Path.Combine(root, "pinned");
        string[] diff = { "E1.MoneyStock" };
        JsonObject design = PairPort.CreatePair(Capture(root, release, sha, "a"), Capture(root, release, sha, "b", 22), dest, diff, repoRoot);
        JsonArray plans = ScenarioJson.GetArr(design, "Plans")!;
        string a = Path.Combine(dest, ScenarioJson.GetStrOrNull(design, "Plans") == null ? plans[0]!.GetValue<string>() : string.Empty);
        string b = Path.Combine(dest, plans[1]!.GetValue<string>());
        var ok = RunPairPort.Inputs(a, b, diff, paid: true);
        ScenarioJson.Check(ScenarioJson.GetStrOrNull(ok["A"], "SourceFile") == Path.GetFullPath(save), "pinned pair source path");
        ExpectFail<InvalidDataException>(() => RunPairPort.Inputs(b, a, diff, paid: true), "reversed arms");
        ExpectFail<InvalidDataException>(() => RunPairPort.Inputs(b, b, diff, paid: true), "duplicate arm");
        ExpectFail<InvalidDataException>(() => RunPairPort.Inputs(a, b, Array.Empty<string>(), paid: true), "empty diff");
        ExpectFail<InvalidDataException>(() => RunPairPort.Inputs(a, b, new[] { "E1.MoneyStock", "E1.MoneyStock" }, paid: true), "dup diff");

        JsonObject changed = ScenarioJson.ReadStrictObject(a);
        changed["ExpectedFingerprint"] = new string('A', 63) + "B";
        File.WriteAllText(a, changed.ToJsonString(ScenarioJson.CompactJson), ScenarioJson.Utf8NoBom);
        ExpectFail<InvalidDataException>(() => RunPairPort.Inputs(a, b, diff, paid: true), "fp mismatch paid");
        ScenarioJson.Check(RunPairPort.Inputs(a, b, diff, paid: false).Count == 2, "unpaid accepts modified fp");
        (string Key, JsonNode? Val)[] badKeys =
        {
            ("ApiKey", JsonValue.Create("EXAMPLE")),
            ("CheckpointTitle", JsonValue.Create("custom")),
            ("SeatCount", JsonValue.Create(3)),
            ("Players", null)
        };
        foreach (var (k, v) in badKeys)
        {
            var copy = (JsonObject)changed.DeepClone();
            copy[k] = v?.DeepClone();
            File.WriteAllText(a, copy.ToJsonString(ScenarioJson.CompactJson), ScenarioJson.Utf8NoBom);
            ExpectFail<InvalidDataException>(() => RunPairPort.Inputs(a, b, diff, paid: true), "bad plan key " + k);
        }
        File.WriteAllText(a, "{\"Players\":{},\"players\":{}}", ScenarioJson.Utf8NoBom);
        ExpectFail<InvalidDataException>(() => RunPairPort.PlanAt(a), "case-insensitive dup key rejected");
    }

    private static void TestPresetCleanupAndPairCreation(string root, string release, string save, string sha, string repoRoot)
    {
        var presetDoc = new JsonObject
        {
            ["Fingerprint"] = new string('a', 64),
            ["Plan"] = new JsonObject
            {
                ["Stocks"] = new JsonArray(new JsonObject { ["Seat"] = 0, ["Money"] = 0, ["Influence"] = null }),
                ["AtHandoff"] = new JsonArray(new JsonObject
                {
                    ["Turn"] = unchecked(-1), ["Seat"] = 0, ["Tool"] = "trade_buy",
                    ["ExpectedPurchased"] = 1, ["ExpectedReceived"] = 0,
                    ["Args"] = new JsonObject { ["empireId"] = "1", ["op"] = "cancel", ["resource"] = "Strategic02" }
                }),
                ["Require"] = new JsonArray(new JsonObject
                {
                    ["Seat"] = 0, ["ExactMoney"] = 0, ["MaxControlledCities"] = 0,
                    ["InBattle"] = false, ["MinAircraft"] = null, ["AtWarWith"] = new JsonArray()
                })
            }
        };
        JsonObject p = PairPort.MakePlan(presetDoc, save, root);
        JsonObject req0 = (JsonObject)p["Require"]![0]!;
        ScenarioJson.Check(req0.Count == 4 &&
            ScenarioJson.IsExactInt(req0["ExactMoney"], out long em) && em == 0 &&
            ScenarioJson.IsExactInt(req0["MaxControlledCities"], out long mc) && mc == 0 &&
            ScenarioJson.IsBool(req0["InBattle"], out bool ib) && !ib,
            "MakePlan keeps false/zero and strips null/empty");
        JsonObject st0 = (JsonObject)p["Stocks"]![0]!;
        ScenarioJson.Check(st0.Count == 2 && ScenarioJson.IsExactInt(st0["Money"], out long sm) && sm == 0, "Stocks keeps zero");
        JsonObject ah0 = (JsonObject)p["AtHandoff"]![0]!;
        ScenarioJson.Check(!ah0.ContainsKey("Turn") && ScenarioJson.IsExactInt(ah0["ExpectedReceived"], out long er) && er == 0,
            "AtHandoff strips sentinel Turn and keeps ExpectedReceived=0");
        ScenarioJson.Check(ScenarioJson.IsExactInt(presetDoc["Plan"]!["AtHandoff"]![0]!["Turn"], out long origT) && origT == unchecked(-1),
            "original doc not mutated");

        string a = Capture(root, release, sha, "a");
        string b = Capture(root, release, sha, "b", 22);
        string folder = Path.Combine(root, "pair");
        byte[] baseline = File.ReadAllBytes(save);
        JsonObject match = PairPort.CreatePair(a, b, folder, new[] { "E1.MoneyStock" }, repoRoot);
        ScenarioJson.Check(ScenarioJson.GetBoolOrFalse(match, "WithinDesign"), "WithinDesign true");
        ScenarioJson.Check(File.ReadAllBytes(save).SequenceEqual(baseline), "save untouched");
        JsonArray pairPlans = ScenarioJson.GetArr(match, "Plans")!;
        for (int idx = 0; idx < 2; idx++)
        {
            JsonObject plan = ScenarioJson.ReadStrictObject(Path.Combine(folder, pairPlans[idx]!.GetValue<string>()));
            ScenarioJson.Check(!plan.ContainsKey("CheckpointTitle") && !plan.ContainsKey("Seats") && !plan.ContainsKey("PreparationId"),
                "plan cleaned");
            ScenarioJson.Check(Path.GetFullPath(Path.Combine(folder, ScenarioJson.GetStrOrNull(plan, "SourceFile")!)) == Path.GetFullPath(save),
                "relative save path resolves");
            ScenarioJson.Check(ScenarioJson.GetStrOrNull(plan, "ExpectedFingerprint") == new string(idx == 0 ? 'A' : 'B', 64),
                "ExpectedFingerprint pinned");
        }
        ExpectFail<IOException>(() => PairPort.CreatePair(a, b, folder, new[] { "E1.MoneyStock" }, repoRoot), "existing folder refused");
    }

    public static int RunSelfTest(string repoRoot)
    {
        string release = BankPort.ReadReleaseVersion(repoRoot);
        string root = ScenarioJson.CreatePhysicalTempDir("sb_lab_suite_");
        Directory.CreateDirectory(root);
        try
        {
            string save = StubSave(root, 300, "solo");
            string sha = BankPort.ArchiveInfo(save).Sha256Lower;
            TestExplicitHiddenSeedOnly();
            TestOldOpeningReadableButCannotMix(root, release, sha, repoRoot);
            TestMixedBuildsDoNotFormControlPair(root, release, sha);
            TestBothArmsMustBePinnedPairForPaidTrials(Path.Combine(root, "s4") is string s4 && Directory.CreateDirectory(s4).Exists ? s4 : root, release, StubSave(Path.Combine(root, "s4"), 300, "solo"), BankPort.ArchiveInfo(Path.Combine(root, "s4", "solo.ctr")).Sha256Lower, repoRoot);
            TestPresetCleanupAndPairCreation(Path.Combine(root, "s5") is string s5 && Directory.CreateDirectory(s5).Exists ? s5 : root, release, StubSave(Path.Combine(root, "s5"), 300, "solo"), BankPort.ArchiveInfo(Path.Combine(root, "s5", "solo.ctr")).Sha256Lower, repoRoot);
            RunPart2Suites(root, release, save, sha, repoRoot);
            Console.WriteLine("SbTestLabPort self-test: 18/18 suites passed");
            return 0;
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
