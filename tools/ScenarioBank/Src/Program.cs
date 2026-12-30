using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

internal static class Program
{
    private static readonly UTF8Encoding StrictUtf8NoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static int Main(string[] args)
    {
        try
        {
            if (args.Length == 1 && args[0] == "--self-test")
                return ScenarioSelfTest.RunAll(DetectRepoRoot());
            if (args.Length == 2 && args[0] == "--self-test")
                return ScenarioSelfTest.RunAll(args[1]);
            if (args.Length == 2 && args[1] == "--self-test")
                return ScenarioSelfTest.RunAll(args[0]);
            if (args.Length == 2 && args[0] == "read-manifest")
            {
                JsonObject doc = SharedManifestPort.ReadManifest(Path.GetFullPath(args[1]));
                Console.WriteLine(doc.ToJsonString(ScenarioJson.CompactJson));
                return 0;
            }
            if (args.Length == 2 && args[0] == "bank-info")
            {
                var (turn, title, sha) = BankPort.ArchiveInfo(Path.GetFullPath(args[1]));
                var outObj = new JsonObject { ["Turn"] = turn, ["Title"] = title, ["Sha256"] = sha };
                Console.WriteLine(outObj.ToJsonString(ScenarioJson.CompactJson));
                return 0;
            }
            if (args.Length == 2 && args[0] == "audit")
            {
                JsonObject summary = AuditPort.Summarize(Path.GetFullPath(args[1]));
                Console.WriteLine(summary.ToJsonString(ScenarioJson.IndentedJson));
                string? status = ScenarioJson.GetStrOrNull(summary, "Status");
                long providerErrors = ScenarioJson.IsExactInt(ScenarioJson.GetObj(summary, "Totals")?["ProviderErrors"], out long pe) ? pe : 1L;
                return status == "Completed" && providerErrors == 0 ? 0 : 1;
            }

            if (args.Length >= 1 && ScenarioCliDispatch.SupportedCommands.Contains(args[0]))
                return ScenarioCliDispatch.RunSubcommand(args[0], args[1..], DetectRepoRoot());

            if (args.Length >= 1 && TryRunExtraVerb(args[0], args[1..], DetectRepoRoot(), out int rc))
                return rc;

            Console.Error.WriteLine("Usage: HumankindArena.ScenarioBank [--self-test [repoRoot] | <repoRoot> --self-test | read-manifest <path> | bank-info <save.ctr> | audit <runDir> | archive-run|verify-archive|classify-admission|trial-lineage|case|console|run-pair|sweep|calibrate|studio|crossover|compare|control-audit|map-difference|offer-audit|readback|receipt-check|repeats|results|outcomes|pair|review-pair <args...>]");
            return 2;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or FormatException or KeyNotFoundException or JsonException or DecoderFallbackException or OverflowException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("ScenarioBank error: " + ex.Message);
            return 2;
        }
    }

    private static bool TryRunExtraVerb(string verb, string[] rest, string repoRoot, out int exitCode)
    {
        string key = verb.ToLowerInvariant();
        if (key is not ("compare" or "control-audit" or "control_audit" or "map-difference" or "map_difference"
            or "offer-audit" or "offer_audit" or "readback" or "receipt-check" or "receipt_check"
            or "repeats" or "results" or "outcomes" or "pair" or "review-pair" or "review_pair"
            or "classify-admission" or "classify_admission" or "trial-lineage" or "trial_lineage"))
        {
            exitCode = 2;
            return false;
        }

        if (rest.Length == 1 && rest[0] is "--help" or "-h")
        {
            Console.WriteLine($"Usage: HumankindArena.ScenarioBank {key} [--self-test | <args...>]");
            exitCode = 0;
            return true;
        }
        if (rest.Length == 1 && rest[0] == "--self-test")
        {
            exitCode = key switch
            {
                "compare" => ComparePort.RunSelfTest(repoRoot),
                "control-audit" or "control_audit" => ControlAuditPort.RunSelfTest(repoRoot),
                "map-difference" or "map_difference" => MapDifferencePort.RunSelfTest(repoRoot),
                "offer-audit" or "offer_audit" => OfferAuditPort.RunSelfTest(repoRoot),
                "readback" => ReadbackPort.RunSelfTest(repoRoot),
                "receipt-check" or "receipt_check" => ReceiptCheckPort.RunSelfTest(repoRoot),
                "repeats" => RepeatsPort.RunSelfTest(repoRoot),
                "results" => ResultsPort.RunSelfTest(repoRoot),
                "outcomes" => OutcomesPort.RunSelfTest(repoRoot),
                "pair" => PairPort.RunSelfTest(repoRoot),
                "review-pair" or "review_pair" => ReviewPairPort.RunSelfTest(repoRoot),
                "classify-admission" or "classify_admission" => ClassifyPort.RunSelfTest(repoRoot),
                "trial-lineage" or "trial_lineage" => TrialLineagePort.RunSelfTest(repoRoot),
                _ => 2
            };
            return true;
        }

        exitCode = key switch
        {
            "compare" => RunCompare(rest),
            "control-audit" or "control_audit" => RunControlAudit(rest),
            "map-difference" or "map_difference" => RunMapDifference(rest),
            "offer-audit" or "offer_audit" => RunOfferAudit(rest),
            "readback" => RunReadback(rest),
            "receipt-check" or "receipt_check" => RunReceiptCheck(rest),
            "repeats" => RunRepeats(rest),
            "results" => RunResults(rest),
            "outcomes" => RunOutcomes(rest),
            "pair" => RunPairCreate(rest, repoRoot),
            "review-pair" or "review_pair" => RunReviewPair(rest, repoRoot),
            "classify-admission" or "classify_admission" => ClassifyPort.RunCli(rest, repoRoot),
            "trial-lineage" or "trial_lineage" => TrialLineagePort.RunCli(rest),
            _ => 2
        };
        return true;
    }

    private static int RunCompare(string[] args)
    {
        var pos = new List<string>();
        var expects = new List<string>();
        bool sameSource = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--expect" && i + 1 < args.Length) expects.Add(args[++i]);
            else if (args[i] == "--same-source") sameSource = true;
            else if (args[i].StartsWith("--", StringComparison.Ordinal)) throw new InvalidDataException("Unknown compare option: " + args[i]);
            else pos.Add(args[i]);
        }
        if (pos.Count != 2) throw new InvalidDataException("Supply <reportA> <reportB>.");
        var result = ComparePort.Compare(ComparePort.Load(Path.GetFullPath(pos[0])), ComparePort.Load(Path.GetFullPath(pos[1])), expects, sameSource);
        Console.WriteLine(JsonSerializer.Serialize(result, ScenarioJson.IndentedJson));
        return result.WithinDesign ? 0 : 1;
    }

    private static int RunControlAudit(string[] args)
    {
        if (args.Length != 1) throw new InvalidDataException("Supply <runDir>.");
        string runDir = Path.GetFullPath(args[0]);
        using JsonDocument manifest = ControlAuditPort.ReadManifestShared(Path.Combine(runDir, "match_manifest.json"));
        using JsonDocument reference = ControlAuditPort.ReadJson(Path.Combine(runDir, "scenario_reference.json"));
        var metrics = ReadJsonlElements(Path.Combine(runDir, "turn_metrics.jsonl"));
        var calls = ReadJsonlElements(Path.Combine(runDir, "llm_calls.jsonl"));
        var tools = ReadJsonlElements(Path.Combine(runDir, "tool_calls.jsonl"));
        var orders = ReadJsonlElements(Path.Combine(runDir, "action_audit.jsonl"));
        var rep = ControlAuditPort.Evidence(runDir, manifest.RootElement, reference.RootElement, metrics, calls, tools, orders);
        Console.WriteLine(JsonSerializer.Serialize(rep, ScenarioJson.IndentedJson));
        return rep.ControlEvidenceComplete && rep.Discrepancies.Count == 0 ? 0 : 1;
    }

    private static int RunMapDifference(string[] args)
    {
        if (args.Length != 2) throw new InvalidDataException("Supply <leftReport.json> <rightReport.json>.");
        JsonObject a = ScenarioJson.ReadStrictObject(Path.GetFullPath(args[0]), rejectDuplicateKeys: true);
        JsonObject b = ScenarioJson.ReadStrictObject(Path.GetFullPath(args[1]), rejectDuplicateKeys: true);
        var diffs = MapDifferencePort.CellChanges(a, b, Path.GetFullPath(args[0]), Path.GetFullPath(args[1]));
        Console.WriteLine(JsonSerializer.Serialize(diffs, ScenarioJson.IndentedJson));
        return 0;
    }

    private static int RunOfferAudit(string[] args)
    {
        string? runDir = null;
        int? legacyThrough = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--legacy-through" && i + 1 < args.Length)
                legacyThrough = int.TryParse(args[++i], out int lt) ? lt : throw new InvalidDataException("Invalid --legacy-through.");
            else if (args[i].StartsWith("--", StringComparison.Ordinal)) throw new InvalidDataException("Unknown offer-audit option: " + args[i]);
            else if (runDir == null) runDir = args[i];
            else throw new InvalidDataException("Unexpected extra argument: " + args[i]);
        }
        if (string.IsNullOrEmpty(runDir)) throw new InvalidDataException("Supply <runDir>.");
        var rep = OfferAuditPort.Inspect(Path.GetFullPath(runDir), legacyThrough);
        Console.WriteLine(JsonSerializer.Serialize(rep, ScenarioJson.IndentedJson));
        return rep.AllReceipted && rep.UnmatchedResponses.Count == 0 && rep.OutsideMenu.Count == 0 ? 0 : 1;
    }

    private static int RunReadback(string[] args)
    {
        if (args.Length == 0 || args[0] != "question")
            throw new InvalidDataException("Usage: readback question --topic <topic> [--resource <r>] [--other N] [--tech <t>] [--protocol N] [--project <p>] [--city N]");
        string? topic = null, resource = null, tech = null, project = null;
        int? other = null, city = null;
        int protocol = 5;
        for (int i = 1; i < args.Length; i++)
        {
            if (args[i] == "--topic" && i + 1 < args.Length) topic = args[++i];
            else if (args[i] == "--resource" && i + 1 < args.Length) resource = args[++i];
            else if (args[i] == "--tech" && i + 1 < args.Length) tech = args[++i];
            else if (args[i] == "--project" && i + 1 < args.Length) project = args[++i];
            else if (args[i] == "--other" && i + 1 < args.Length) other = int.Parse(args[++i]);
            else if (args[i] == "--city" && i + 1 < args.Length) city = int.Parse(args[++i]);
            else if (args[i] == "--protocol" && i + 1 < args.Length) protocol = int.Parse(args[++i]);
            else throw new InvalidDataException("Unknown readback option: " + args[i]);
        }
        if (string.IsNullOrEmpty(topic)) throw new InvalidDataException("Supply --topic.");
        var (task, panels) = ReadbackPort.Question(topic, resource, other, tech, protocol, project, city);
        Console.WriteLine(new JsonObject { ["Task"] = task, ["Panels"] = new JsonArray(panels.Select(p => (JsonNode)p).ToArray()) }.ToJsonString(ScenarioJson.IndentedJson));
        return 0;
    }

    private static int RunReceiptCheck(string[] args)
    {
        if (args.Length != 1) throw new InvalidDataException("Supply <runDir>.");
        var rep = ReceiptCheckPort.Inspect(Path.GetFullPath(args[0]));
        Console.WriteLine(JsonSerializer.Serialize(rep, ScenarioJson.IndentedJson));
        return rep.Balanced ? 0 : 1;
    }

    private static int RunRepeats(string[] args)
    {
        string? refDir = null, samplesDir = null, outDir = null;
        int? first = null, last = null;
        bool requireRepeat = false;
        var repeatDirs = new List<string>();
        var reportDirs = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--ref" && i + 1 < args.Length) refDir = args[++i];
            else if (args[i] == "--repeat" && i + 1 < args.Length) repeatDirs.Add(Path.GetFullPath(args[++i]));
            else if (args[i] == "--report" && i + 1 < args.Length) reportDirs.Add(Path.GetFullPath(args[++i]));
            else if (args[i] == "--samples" && i + 1 < args.Length) samplesDir = Path.GetFullPath(args[++i]);
            else if (args[i] == "--out" && i + 1 < args.Length) outDir = Path.GetFullPath(args[++i]);
            else if (args[i] == "--first" && i + 1 < args.Length) first = int.Parse(args[++i]);
            else if (args[i] == "--last" && i + 1 < args.Length) last = int.Parse(args[++i]);
            else if (args[i] == "--require-repeat") requireRepeat = true;
            else throw new InvalidDataException("Unknown repeats option: " + args[i]);
        }
        if (string.IsNullOrEmpty(refDir) || !first.HasValue || !last.HasValue)
            throw new InvalidDataException("Supply --ref, --first, and --last.");
        var rep = RepeatsPort.Analyze(Path.GetFullPath(refDir), repeatDirs, reportDirs, first.Value, last.Value, samplesDir, outDir, requireRepeat);
        if (!string.IsNullOrEmpty(outDir)) RepeatsPort.WriteOutputs(rep, outDir);
        Console.WriteLine(JsonSerializer.Serialize(rep, ScenarioJson.IndentedJson));
        return 0;
    }

    private static int RunResults(string[] args)
    {
        if (args.Length == 3 && args[0] == "select")
        {
            JsonObject doc = ScenarioJson.ReadStrictObject(Path.GetFullPath(args[2]), rejectDuplicateKeys: true);
            Console.WriteLine(ResultsPort.Select(args[1], doc).ToJsonString(ScenarioJson.IndentedJson));
            return 0;
        }
        if (args.Length == 2 && args[0] == "contrast-multi")
        {
            JsonNode? node = ScenarioJson.ParseStrict(ScenarioJson.ReadAllBytesNoSymlink(Path.GetFullPath(args[1])), rejectDuplicateKeys: true);
            if (node is not JsonArray arr) throw new InvalidDataException("Expected JSON array.");
            Console.WriteLine(ResultsPort.ContrastMulti(arr.OfType<JsonObject>().ToList()).ToJsonString(ScenarioJson.IndentedJson));
            return 0;
        }
        throw new InvalidDataException("Usage: results select <title> <outcomes.json> | results contrast-multi <items.json>");
    }

    private static int RunOutcomes(string[] args)
    {
        string? first = null, second = null, design = null, outDir = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--first" && i + 1 < args.Length) first = args[++i];
            else if (args[i] == "--second" && i + 1 < args.Length) second = args[++i];
            else if (args[i] == "--design" && i + 1 < args.Length) design = args[++i];
            else if (args[i] == "--out" && i + 1 < args.Length) outDir = args[++i];
            else throw new InvalidDataException("Unknown outcomes option: " + args[i]);
        }
        if (string.IsNullOrEmpty(first)) throw new InvalidDataException("Supply --first <outcomes.json>.");
        JsonObject f = ScenarioJson.ReadStrictObject(Path.GetFullPath(first), rejectDuplicateKeys: true);
        JsonObject? s = !string.IsNullOrEmpty(second) ? ScenarioJson.ReadStrictObject(Path.GetFullPath(second), rejectDuplicateKeys: true) : null;
        JsonObject? d = !string.IsNullOrEmpty(design) ? ScenarioJson.ReadStrictObject(Path.GetFullPath(design), rejectDuplicateKeys: true) : null;
        JsonObject res = OutcomesPort.Contrast(f, s, d);
        if (!string.IsNullOrEmpty(outDir))
        {
            string fullOut = Path.GetFullPath(outDir);
            Directory.CreateDirectory(fullOut);
            OutcomesPort.WriteJsonNew(Path.Combine(fullOut, "outcomes.json"), res);
            if (ScenarioJson.GetArr(res, "Rows") is JsonArray rows) OutcomesPort.WriteCsvNew(Path.Combine(fullOut, "outcomes.csv"), rows);
        }
        Console.WriteLine(res.ToJsonString(ScenarioJson.IndentedJson));
        return 0;
    }

    private static int RunPairCreate(string[] args, string repoRoot)
    {
        string? left = null, right = null, outDir = null;
        var expects = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--out" && i + 1 < args.Length) outDir = args[++i];
            else if (args[i] == "--expect" && i + 1 < args.Length) expects.Add(args[++i]);
            else if (args[i].StartsWith("--", StringComparison.Ordinal)) throw new InvalidDataException("Unknown pair option: " + args[i]);
            else if (left == null) left = args[i];
            else if (right == null) right = args[i];
            else throw new InvalidDataException("Unexpected extra pair argument: " + args[i]);
        }
        if (string.IsNullOrEmpty(left) || string.IsNullOrEmpty(right) || string.IsNullOrEmpty(outDir))
            throw new InvalidDataException("Supply <leftReport.json> <rightReport.json> --out <dir>.");
        JsonObject created = PairPort.CreatePair(Path.GetFullPath(left), Path.GetFullPath(right), Path.GetFullPath(outDir), expects, repoRoot);
        Console.WriteLine(created.ToJsonString(ScenarioJson.IndentedJson));
        return 0;
    }

    private static int RunReviewPair(string[] args, string repoRoot)
    {
        string? left = null, right = null, outPath = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--out" && i + 1 < args.Length) outPath = args[++i];
            else if (args[i].StartsWith("--", StringComparison.Ordinal)) throw new InvalidDataException("Unknown review-pair option: " + args[i]);
            else if (left == null) left = args[i];
            else if (right == null) right = args[i];
            else throw new InvalidDataException("Unexpected extra review-pair argument: " + args[i]);
        }
        if (string.IsNullOrEmpty(left) || string.IsNullOrEmpty(right) || string.IsNullOrEmpty(outPath))
            throw new InvalidDataException("Supply <leftReport.json> <rightReport.json> --out <review.html>.");
        string html = ReviewPairPort.Render(Path.GetFullPath(left), Path.GetFullPath(right), repoRoot);
        using var fs = new FileStream(Path.GetFullPath(outPath), FileMode.CreateNew, FileAccess.Write, FileShare.None);
        byte[] bytes = StrictUtf8NoBom.GetBytes(html);
        fs.Write(bytes, 0, bytes.Length);
        Console.WriteLine("Wrote " + outPath);
        return 0;
    }

    private static List<JsonElement> ReadJsonlElements(string path)
    {
        var list = new List<JsonElement>();
        if (!File.Exists(path)) return list;
        byte[] raw = ControlAuditPort.ReadSharedBytes(path);
        var span = ScenarioJson.StripUtf8Bom(raw);
        string text = StrictUtf8NoBom.GetString(span).Replace("\r\n", "\n").Replace('\r', '\n');
        foreach (string line in text.Split('\n'))
        {
            if (line.Length == 0) continue;
            using var doc = ControlAuditPort.ParseStrict(StrictUtf8NoBom.GetBytes(line));
            list.Add(doc.RootElement.Clone());
        }
        return list;
    }

    private static string DetectRepoRoot()
    {
        var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (dir != null) { if (File.Exists(Path.Combine(dir.FullName, "Directory.Build.props"))) return dir.FullName; dir = dir.Parent; }
        var appDir = new DirectoryInfo(AppContext.BaseDirectory);
        while (appDir != null) { if (File.Exists(Path.Combine(appDir.FullName, "Directory.Build.props"))) return appDir.FullName; appDir = appDir.Parent; }
        return Directory.GetCurrentDirectory();
    }
}
