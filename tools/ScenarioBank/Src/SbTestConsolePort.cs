using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/test_console.py.
/// Retargeted directly onto production ConsolePort (ReadPlan, Lookup, ValidateTrialManifest,
/// CheckOperationArgs) plus BankPort.ArchiveInfo so zero stale validation clones remain.
/// </summary>
public static class SbTestConsolePort
{
    private static string ImportCase(string bankRoot, byte[] raw, bool keep, List<(string Script, string[] Args)> calls)
    {
        _ = ConsolePort.ReadPlan(raw, bankRoot);
        ConsolePort.CheckOperationArgs("import", null, false, null);
        string store = Path.Combine(bankRoot, "experiments");
        Directory.CreateDirectory(store);
        string tmp = Path.Combine(store, ".in-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            string file = Path.Combine(tmp, "plan.json");
            File.WriteAllBytes(file, raw);
            calls.Add(("Scenario.ps1", new[] { "-Spec", file, "-Validate" }));
            if (!keep) return string.Empty;
            string id = Guid.NewGuid().ToString("N").Substring(0, 16);
            File.WriteAllText(Path.Combine(tmp, "sha256.txt"), ScenarioJson.Sha256HexLower(raw), Encoding.ASCII);
            Directory.Move(tmp, Path.Combine(store, id));
            return id;
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }
    }

    private static void RunCommand(string bankRoot, string op, string caseId,
        Func<JsonObject, (string? Folder, string State)> trialLookup,
        List<(string Script, string[] Args)> calls)
    {
        ConsolePort.CheckOperationArgs(op, caseId, false, null);
        var (file, _, reportPath, doc) = ConsolePort.Lookup(bankRoot, caseId);
        if (op == "prepare")
        {
            ScenarioJson.Require(reportPath == null, "There is already a preparation report");
            calls.Add(("Scenario.ps1", new[] { "-Spec", file, "-Launch", "-RecordOpening", Path.Combine(Path.GetDirectoryName(file)!, "opening") }));
            return;
        }
        ScenarioJson.Require(doc != null && reportPath != null, "Prepare this case before selecting that action");
        if (op is "menu" or "close")
        {
            string nonce = ScenarioJson.GetStrOrNull(doc, "PreparationId") ?? string.Empty;
            calls.Add(("Stop-Arena.ps1", new[] { "-LeaveScenario", "-PreparationId", nonce, op == "menu" ? "-MenuOnly" : "-ForUpdate" }));
            return;
        }
        if (op is "play" or "resume")
        {
            JsonArray? failures = ScenarioJson.GetArr(doc, "Failures");
            ScenarioJson.Require(ScenarioJson.GetBoolOrFalse(doc, "ConditionsMet") &&
                ScenarioJson.IsExactInt(doc!["FingerprintVersion"], out long fpv) && fpv == BankPort.FingerprintVersion &&
                failures != null && failures.Count == 0,
                "Opening did not pass the current checks");
            var (folder, state) = trialLookup(doc!);
            if (op == "resume")
            {
                ScenarioJson.Require(folder != null && state == "PausedForPlayerInput",
                    "Only a matching trial paused for player input can continue");
                calls.Add(("Scenario.ps1", new[] { "-Handoff", reportPath!, "-Play", "-ResumeTrial", folder! }));
            }
            else
            {
                ScenarioJson.Require(folder == null, "This case already has a model run");
                calls.Add(("Scenario.ps1", new[] { "-Handoff", reportPath!, "-Play" }));
            }
            return;
        }
        throw new InvalidDataException("Unknown case operation");
    }

    private static void ExpectInvalid(Action act, string label)
    {
        bool threw = false;
        try { act(); }
        catch (InvalidDataException) { threw = true; }
        ScenarioJson.Check(threw, "expected InvalidDataException: " + label);
    }

    private static JsonObject BuildPlan(string sourcePath, string sha) => new()
    {
        ["SourceTitle"] = "demo",
        ["SourceFile"] = sourcePath,
        ["SourceTurn"] = 300,
        ["SourceSha256"] = sha,
        ["SeatCount"] = 4,
        ["TargetTurn"] = 300,
        ["Players"] = new JsonObject
        {
            ["Seats"] = new JsonArray(0, 2),
            ["Turns"] = 2,
            ["ManualBattles"] = true
        }
    };

    private static byte[] ToBytes(JsonObject obj) =>
        ScenarioJson.Utf8NoBom.GetBytes(obj.ToJsonString(ScenarioJson.CompactJson));

    public static int RunSelfTest(string repoRoot)
    {
        _ = repoRoot;
        string root = ScenarioJson.CreatePhysicalTempDir("sb_console_suite_");
        Directory.CreateDirectory(root);
        try
        {
            string saves = Path.Combine(root, "saves");
            Directory.CreateDirectory(saves);
            string source = Path.Combine(saves, "demo.ctr");
            using (var fs = new FileStream(source, FileMode.CreateNew, FileAccess.Write))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                foreach (string entry in new[] { "AI.bin", "Sandbox.bin", "SaveDescriptor.bin" })
                    using (Stream s = zip.CreateEntry(entry).Open()) s.Write(Encoding.ASCII.GetBytes("test"));
                using var meta = new StreamWriter(zip.CreateEntry("Meta.xml").Open(), ScenarioJson.Utf8NoBom);
                meta.Write("<Meta><Key>Turn</Key><Value>300</Value><Key>Title</Key><Value>demo</Value><Key>IsSoloSave</Key><Value>True</Value></Meta>");
            }
            string sha = BankPort.ArchiveInfo(source).Sha256Lower;
            JsonObject plan = BuildPlan(source, sha);
            byte[] validRaw = ToBytes(plan);

            // 1. Wrong bank edit, secrets (incl. NBSP bearer), and casefold dupes rejected by ConsolePort.ReadPlan.
            ScenarioJson.Check(ScenarioJson.SameJson(ConsolePort.ReadPlan(validRaw, root), plan), "valid plan accepted");
            Action<JsonObject>[] badMutations =
            {
                p => p["SourceSha256"] = new string('7', 64),
                p => p["SourceTurn"] = 301,
                p => p["Endpoint"] = "external",
                p => p["SourceFile"] = Path.Combine(root, "demo.ctr"),
                p => p["AtHandoff"] = new JsonArray(new JsonObject { ["Args"] = new JsonObject { ["password"] = "dummy" } }),
                p => p["AtHandoff"] = new JsonArray(new JsonObject { ["Args"] = new JsonObject { ["note"] = "bearer\u00a0secret" } }),
                p => p["SourceTitle"] = "../demo"
            };
            foreach (var mut in badMutations)
            {
                var copy = (JsonObject)plan.DeepClone();
                mut(copy);
                ExpectInvalid(() => ConsolePort.ReadPlan(ToBytes(copy), root), "invalid plan rejected");
            }
            ExpectInvalid(() => ConsolePort.ReadPlan(ScenarioJson.Utf8NoBom.GetBytes("{\"Players\":1,\"PLAYERS\":2}"), root), "case-insensitive duplicate key");
            ExpectInvalid(() => ConsolePort.ReadPlan(ScenarioJson.Utf8NoBom.GetBytes("{\"Players\":{},\"ß\":1,\"ss\":2}"), root), "casefold eszett duplicate key");
            ExpectInvalid(() => ConsolePort.CheckOperationArgs("prepare", "0123456789abcdef", true, null), "no-replay rejected on prepare");
            ExpectInvalid(() => ConsolePort.CheckOperationArgs("play", "0123456789abcdef", false, 86401), "seconds > 86400 rejected");
            ExpectInvalid(() => ConsolePort.CheckOperationArgs("import", "0123456789abcdef", false, null), "import with case id rejected");
            ExpectInvalid(() => ConsolePort.CheckOperationArgs("play", null, false, null), "play without case id rejected");

            // 2. Unique imports and prepare never pass -Play; tampering plan.json or sha256.txt fails ConsolePort.Lookup.
            var calls = new List<(string Script, string[] Args)>();
            string a = ImportCase(root, validRaw, keep: true, calls);
            string b = ImportCase(root, validRaw, keep: true, calls);
            ScenarioJson.Check(a != b && calls.Count == 2 && calls.All(c => c.Args[c.Args.Length - 1] == "-Validate" && !c.Args.Contains("-Play")),
                "unique validate-only imports");
            calls.Clear();
            RunCommand(root, "prepare", a, _ => (null, ""), calls);
            ScenarioJson.Check(calls.Count == 1 && calls[0].Args.Contains("-Launch") && !calls[0].Args.Contains("-Play"),
                "prepare launches without -Play");
            ExpectInvalid(() => RunCommand(root, "play", a, _ => (null, ""), calls), "play before prepare rejected");
            ScenarioJson.Check(calls.Count == 1, "rejected play did not invoke script");

            File.WriteAllText(Path.Combine(root, "experiments", a, "sha256.txt"), ScenarioJson.Sha256HexLower(validRaw) + "\n", Encoding.ASCII);
            ExpectInvalid(() => ConsolePort.Lookup(root, a), "trailing newline in sha256.txt rejected");

            var tampered = (JsonObject)plan.DeepClone();
            tampered["TargetTurn"] = 312;
            File.WriteAllBytes(Path.Combine(root, "experiments", a, "plan.json"), ToBytes(tampered));
            File.WriteAllText(Path.Combine(root, "experiments", a, "sha256.txt"), ScenarioJson.Sha256HexLower(validRaw), Encoding.ASCII);
            ExpectInvalid(() => ConsolePort.Lookup(root, a), "tampered plan rejected");

            // 3. Paid resume only for matching PausedForPlayerInput + ValidateTrialManifest checks.
            string c = ImportCase(root, validRaw, keep: true, calls);
            string nonceB = new string('b', 32);
            string reportB = Path.Combine(root, "experiments", c, $"plan.{nonceB}.operator.json");
            var docB = new JsonObject
            {
                ["Schema"] = 2, ["Plan"] = plan.DeepClone(), ["PreparationId"] = nonceB,
                ["GameId"] = "g-c", ["LoadId"] = "l-c",
                ["ConditionsMet"] = true, ["FingerprintVersion"] = BankPort.FingerprintVersion,
                ["Failures"] = new JsonArray()
            };
            File.WriteAllBytes(reportB, ToBytes(docB));
            string matching = Path.Combine(root, "matching");
            ScenarioJson.Check(ConsolePort.ValidateTrialManifest(
                new JsonObject { ["GameId"] = "g-c", ["LastLoadId"] = "l-c", ["RunId"] = "r-c", ["Status"] = "Completed" }, docB, "r-c") == "Completed",
                "ValidateTrialManifest Completed");
            ScenarioJson.Check(ConsolePort.ValidateTrialManifest(
                new JsonObject { ["GameId"] = "g-c", ["LastLoadId"] = "l-c", ["RunId"] = "r-c", ["Status"] = "Novel" }, docB, "r-c") == "Unconfirmed",
                "ValidateTrialManifest unknown status");
            ExpectInvalid(() => ConsolePort.ValidateTrialManifest(
                new JsonObject { ["GameId"] = "wrong", ["LastLoadId"] = "l-c", ["RunId"] = "r-c", ["Status"] = "Completed" }, docB, "r-c"),
                "ValidateTrialManifest mismatched GameId");
            calls.Clear();
            foreach (string state in new[] { "Paused", "Failed", "Completed", "Running", "PausedProviderOutage", "Unconfirmed" })
                ExpectInvalid(() => RunCommand(root, "resume", c, _ => (matching, state), calls), "resume rejected for " + state);
            ExpectInvalid(() => RunCommand(root, "play", c, _ => (matching, "PausedForPlayerInput"), calls), "play rejected with existing run");
            ScenarioJson.Check(calls.Count == 0, "no script invoked on rejected resume/play");
            RunCommand(root, "resume", c, _ => (matching, "PausedForPlayerInput"), calls);
            ScenarioJson.Check(calls.Count == 1 && calls[0].Script == "Scenario.ps1" &&
                calls[0].Args.SequenceEqual(new[] { "-Handoff", reportB, "-Play", "-ResumeTrial", matching }),
                "resume exact script args");

            // 4. Held rejection can only close its own branch.
            string d = ImportCase(root, validRaw, keep: true, calls);
            string nonceA = new string('a', 32);
            string reportA = Path.Combine(root, "experiments", d, $"plan.{nonceA}.operator.json");
            File.WriteAllBytes(reportA, ToBytes(new JsonObject
            {
                ["Schema"] = 2, ["Plan"] = plan.DeepClone(), ["PreparationId"] = nonceA,
                ["ConditionsMet"] = false
            }));
            calls.Clear();
            ExpectInvalid(() => RunCommand(root, "play", d, _ => (null, ""), calls), "play rejected when ConditionsMet=false");
            ExpectInvalid(() => RunCommand(root, "prepare", d, _ => (null, ""), calls), "prepare rejected when report exists");
            ScenarioJson.Check(calls.Count == 0, "no script invoked on rejected play/prepare");
            RunCommand(root, "menu", d, _ => (null, ""), calls);
            ScenarioJson.Check(calls.Count == 1 && calls[0].Script == "Stop-Arena.ps1" &&
                calls[0].Args.SequenceEqual(new[] { "-LeaveScenario", "-PreparationId", nonceA, "-MenuOnly" }),
                "menu closes only its own nonce branch");

            Console.WriteLine("SbTestConsolePort self-test: 4/4 suites passed");
            return 0;
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
