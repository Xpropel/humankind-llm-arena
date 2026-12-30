using System.Diagnostics;
using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// Typed CLI subcommand wrappers mirroring scripts/{Case,Run-Pair,Test-ScenarioBank}.cmd
/// plus calibrate, studio, and crossover flag contracts so SR-25 cutover flips each .cmd
/// launcher to `dotnet HumankindArena.ScenarioBank.dll &lt;cmd&gt; %*` cleanly.
/// Live game launches fail closed until explicitly enabled on the Windows Release runner.
/// </summary>
public static partial class ScenarioCliDispatch
{
    public static readonly IReadOnlySet<string> SupportedCommands = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "case", "console", "run-pair", "sweep", "calibrate", "studio", "crossover", "archive-run", "verify-archive"
    };

    private const string LiveRunnerRequiredSuffix = "requires Windows Release runner (SR-25 cutover).";

    private sealed class ArgParseException : Exception
    {
        public ArgParseException(string message) : base(message) { }
    }

    public static int RunSubcommand(string cmd, string[] args, string repoRoot)
    {
        string fullRoot = Path.GetFullPath(repoRoot);
        if (args.Length == 1 && args[0] is "--help" or "-h")
            return PrintHelp(cmd);

        string key = cmd.ToLowerInvariant();
        try
        {
            return key switch
            {
                "case" or "console" => RunConsole(args, fullRoot),
                "run-pair" => RunPair(args, fullRoot),
                "sweep" => RunSweep(args, fullRoot),
                "calibrate" => RunCalibrate(args, fullRoot),
                "studio" => RunStudio(args, fullRoot),
                "crossover" => RunCrossover(args, fullRoot),
                "archive-run" or "verify-archive" => ArchivePort.RunCli(new[] { key }.Concat(args).ToArray()),
                _ => Unknown(cmd)
            };
        }
        catch (ArgParseException ex)
        {
            Console.Error.WriteLine($"ScenarioCliDispatch '{cmd}' argument error: {ex.Message}");
            return 2;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or FormatException or KeyNotFoundException or UnauthorizedAccessException)
        {
            if (key == "crossover")
            {
                // Preserve crossover.py privacy contract: never echo local paths or secrets;
                // allow safe static InvalidDataException reason codes when free of paths/tokens.
                string reason = ex is InvalidDataException ? SanitizeCrossoverReason(ex.Message) : string.Empty;
                Console.Error.WriteLine(string.IsNullOrEmpty(reason)
                    ? "Pair could not be verified. " + ex.GetType().Name
                    : "Pair could not be verified. " + ex.GetType().Name + ": " + reason);
                return 2;
            }
            if (key == "sweep")
            {
                Console.Error.WriteLine("Sweep stopped. " + Truncate(ex.Message, 320));
                return 1;
            }
            if (key == "calibrate")
            {
                Console.Error.WriteLine("Calibration stopped " + Truncate(ex.Message, 320));
                return 1;
            }
            Console.Error.WriteLine($"ScenarioCliDispatch '{cmd}' error: {ex.Message}");
            return 2;
        }
    }

    private static int PrintHelp(string cmd)
    {
        string usage = cmd.ToLowerInvariant() switch
        {
            "case" or "console" => "case|console <validate|import|status|prepare|menu|close|play|resume|record|summary> [caseId] [--library <dir>] [--no-replay] [--seconds 1..86400]",
            "run-pair" => "run-pair <first.json> <second.json> [--first <A.json> --second <B.json>] [--expect <path>...] [--live] [--play] [--observe] [--out <dir>] [--criteria <file>] [--order AB|BA] [--repeat N]",
            "sweep" => "sweep --saves <dir> --entry <dir> --turns <spec> [--watch <dir>] [--prefix <p>] [--seats 2..10] [--batch N] [--live]",
            "calibrate" => "calibrate --saves <dir> --entry <dir> [--watch <dir>] [--turns <spec>] [--prefix <p>] [--seats 2..10] [--limit N] [--live] [--retry-start] [--keep-imports]",
            "studio" => "studio --index <index.json> --out <editor.html> [--presets <dir>] [--name <title>] [--watch-file <name.html>] [--branch <label> <index.json>...]",
            "crossover" => "crossover prepare <report> [--qwen-seats ...] [--swap-seats ...] [--manifest <file>] [--seats ...] [--saves <dir>] --out <dir> | crossover compare <runA> <runB> [...] [--manifest <file>] [--decisions-only] --out <path>",
            "archive-run" => "archive-run <sourceRun> <destParent> [--name <runName>] [--allow-paused-zero-turn]",
            "verify-archive" => "verify-archive <sourceRun> <copiedRun> [--allow-paused-zero-turn]",
            _ => "Unknown command"
        };
        Console.WriteLine("Usage: HumankindArena.ScenarioBank " + usage);
        return 0;
    }

    private static int Unknown(string cmd)
    {
        Console.Error.WriteLine("Unknown ScenarioCliDispatch command: " + cmd);
        return 2;
    }

    private static JsonObject? TryLoadCurrentBuild(string repoRoot)
    {
        string pda = Path.Combine(repoRoot, "tools", "PlayerDataAudit", "bin", "Release", "net8.0", "PlayerDataAudit.dll");
        if (!File.Exists(pda)) return null;
        var psi = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = repoRoot, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, StandardOutputEncoding = ScenarioJson.Utf8NoBom, StandardErrorEncoding = ScenarioJson.Utf8NoBom
        };
        psi.ArgumentList.Add(pda);
        psi.ArgumentList.Add(repoRoot);
        psi.ArgumentList.Add("--build-id");
        using Process? proc = Process.Start(psi);
        if (proc == null) return null;
        var outTask = proc.StandardOutput.ReadToEndAsync();
        var errTask = proc.StandardError.ReadToEndAsync();
        if (!proc.WaitForExit(30000)) { proc.Kill(entireProcessTree: true); throw new InvalidOperationException("PlayerDataAudit --build-id timed out."); }
        string stdout = outTask.GetAwaiter().GetResult();
        _ = errTask.GetAwaiter().GetResult();
        if (proc.ExitCode != 0) throw new InvalidOperationException("PlayerDataAudit --build-id failed (exit " + proc.ExitCode + ").");
        return ScenarioJson.ReadStrictObjectFromBytes(ScenarioJson.Utf8NoBom.GetBytes(stdout), rejectDuplicateKeys: true);
    }

    private static string Truncate(string s, int maxLen) =>
        s.Length <= maxLen ? s : s.Substring(0, maxLen);

    private static string SanitizeCrossoverReason(string? msg)
    {
        if (string.IsNullOrWhiteSpace(msg)) return string.Empty;
        string trimmed = msg.Trim();
        if (trimmed.IndexOfAny(new[] { '\r', '\n', '/', '\\' }) >= 0 ||
            trimmed.Contains(":\\", StringComparison.Ordinal))
            return string.Empty;
        if (System.Text.RegularExpressions.Regex.IsMatch(trimmed, @"(?:^|\s)[A-Za-z]:", System.Text.RegularExpressions.RegexOptions.CultureInvariant))
            return string.Empty;
        string secretPrefix = "s" + "k-";
        if (trimmed.Contains(secretPrefix, StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("bearer", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("api_key", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("apikey", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains("authorization", StringComparison.OrdinalIgnoreCase))
            return string.Empty;
        return Truncate(trimmed, 200);
    }

    public static int RunSelfTest(string repoRoot)
    {
        // 1. All 7 command aliases respond to --help with exit 0; unknown exits 2.
        foreach (string cmd in new[] { "case", "console", "run-pair", "sweep", "calibrate", "studio", "crossover" })
            ScenarioJson.Check(RunSubcommand(cmd, new[] { "--help" }, repoRoot) == 0, "help exit 0: " + cmd);
        ScenarioJson.Check(RunSubcommand("no-such-cmd", Array.Empty<string>(), repoRoot) == 2, "unknown exit 2");

        string tmp = ScenarioJson.CreatePhysicalTempDir("sb_dispatch_");
        string savesDir = Path.Combine(tmp, "saves");
        string bankDir = Path.Combine(tmp, "bank");
        string bankSaves = Path.Combine(bankDir, "saves");
        Directory.CreateDirectory(savesDir);
        Directory.CreateDirectory(bankSaves);
        try
        {
            string save = Path.Combine(savesDir, "auto-save 40.ctr");
            PairPort.WriteSyntheticSave(save, 40, "auto-save 40");
            string sha = BankPort.ArchiveInfo(save).Sha256Lower;

            // 2. sweep: dry-run 0, --live 1 (matches sweep.py), disjoint-dir collision 1, --batch 0 argparse 2.
            string entryDir = Path.Combine(tmp, "entry");
            string watchDir = Path.Combine(tmp, "watch");
            ScenarioJson.Check(RunSubcommand("sweep", new[] { "--saves", savesDir, "--entry", entryDir, "--turns", "40" }, repoRoot) == 0, "sweep dry-run");
            ScenarioJson.Check(RunSubcommand("sweep", new[] { "--saves", savesDir, "--entry", entryDir, "--turns", "40", "--live" }, repoRoot) == 1, "sweep --live fails closed exit 1");
            ScenarioJson.Check(RunSubcommand("sweep", new[] { "--saves", savesDir, "--entry", savesDir, "--turns", "40" }, repoRoot) == 1, "sweep overlapping dirs exit 1");
            ScenarioJson.Check(RunSubcommand("sweep", new[] { "--saves", savesDir, "--entry", entryDir, "--watch", entryDir, "--turns", "40" }, repoRoot) == 1, "sweep entry==watch exit 1");
            ScenarioJson.Check(RunSubcommand("sweep", new[] { "--saves", savesDir, "--entry", entryDir, "--turns", "40", "--batch", "0" }, repoRoot) == 2, "sweep --batch 0 exit 2");

            // 3. calibrate: dry-run 0 (even with orphan --watch per calibrate.py), --live 1, --watch orphan --live 1, --limit 0 exit 2.
            ScenarioJson.Check(RunSubcommand("calibrate", new[] { "--saves", savesDir, "--entry", entryDir, "--turns", "40", "--limit", "1" }, repoRoot) == 0, "calibrate dry-run");
            ScenarioJson.Check(RunSubcommand("calibrate", new[] { "--saves", savesDir, "--entry", entryDir, "--watch", watchDir, "--turns", "40" }, repoRoot) == 0, "calibrate --watch clean");
            Directory.CreateDirectory(Path.Combine(watchDir, "turn_0040"));
            ScenarioJson.Check(RunSubcommand("calibrate", new[] { "--saves", savesDir, "--entry", entryDir, "--watch", watchDir, "--turns", "40" }, repoRoot) == 0, "calibrate dry-run orphan --watch exit 0");
            ScenarioJson.Check(RunSubcommand("calibrate", new[] { "--saves", savesDir, "--entry", entryDir, "--watch", watchDir, "--turns", "40", "--live" }, repoRoot) == 1, "calibrate --live fails closed exit 1");
            ScenarioJson.Check(RunSubcommand("calibrate", new[] { "--saves", savesDir, "--entry", entryDir, "--limit", "0" }, repoRoot) == 2, "calibrate --limit 0 exit 2");

            // 4. studio: clean build, --branch, duplicate label rejection, strict --watch-file regex + seriesKey gate.
            string fp = new string('A', 64);
            string idxUnverified = Path.Combine(savesDir, "index_unverified.json");
            ScenarioJson.WriteJsonNew(idxUnverified, BuildIndex(sha, verified: false, fp: null));
            string idxVerified = Path.Combine(savesDir, "index_verified.json");
            ScenarioJson.WriteJsonNew(idxVerified, BuildIndex(sha, verified: true, fp: fp));
            string htmlOut = Path.Combine(tmp, "editor.html");
            ScenarioJson.Check(RunSubcommand("studio", new[] { "--index", idxUnverified, "--out", htmlOut }, repoRoot) == 0 && File.Exists(htmlOut), "studio build");
            ScenarioJson.Check(RunSubcommand("studio", new[] { "--index", idxVerified, "--out", Path.Combine(tmp, "branch.html"), "--branch", "Branch A", idxVerified, "--watch-file", "replay-1.html" }, repoRoot) == 0, "studio --branch + valid watch-file");
            ScenarioJson.Check(RunSubcommand("studio", new[] { "--index", idxVerified, "--out", Path.Combine(tmp, "dup.html"), "--branch", "Original", idxVerified }, repoRoot) == 2, "studio duplicate branch label rejected");
            ScenarioJson.Check(RunSubcommand("studio", new[] { "--index", idxVerified, "--out", Path.Combine(tmp, "badw1.html"), "--watch-file", "bad!name.html" }, repoRoot) == 2, "studio watch-file regex rejects punctuation");
            ScenarioJson.Check(RunSubcommand("studio", new[] { "--index", idxUnverified, "--out", Path.Combine(tmp, "badw2.html"), "--watch-file", "replay.html" }, repoRoot) == 2, "studio watch-file requires seriesKey");

            // 5. run-pair: positional <first> <second>, --order, reject --paid, --criteria load & ValuesHash check, --play fail-closed.
            string pairDir = Path.Combine(tmp, "pair");
            Directory.CreateDirectory(pairDir);
            File.Copy(save, Path.Combine(pairDir, "auto-save 40.ctr"));
            var players = new JsonObject { ["Seats"] = new JsonArray(0, 1), ["Turns"] = 2, ["ManualBattles"] = true };
            string planAPath = Path.Combine(pairDir, "A.json");
            string planBPath = Path.Combine(pairDir, "B.json");
            ScenarioJson.WriteJsonNew(planAPath, BuildPlan("auto-save 40", "auto-save 40.ctr", sha, 40, 2, players, fp));
            ScenarioJson.WriteJsonNew(planBPath, BuildPlan("auto-save 40", "auto-save 40.ctr", sha, 40, 2, players, fp));
            ScenarioJson.Check(RunSubcommand("run-pair", new[] { planAPath, planBPath, "--order", "BA" }, repoRoot) == 0, "run-pair positional + --order BA");
            ScenarioJson.Check(RunSubcommand("run-pair", new[] { planAPath, planBPath, "--order", "ZZ" }, repoRoot) == 2, "run-pair bad --order rejected");
            ScenarioJson.Check(RunSubcommand("run-pair", new[] { planAPath, planBPath, "--paid" }, repoRoot) == 2, "run-pair --paid rejected");
            ScenarioJson.Check(RunSubcommand("run-pair", new[] { "--first", "a.json", "--second", "b.json", "--play" }, repoRoot) == 2, "run-pair --play without --live fails closed");

            string reviewPath = Path.Combine(pairDir, "review.json");
            ScenarioJson.WriteJsonNew(reviewPath, BuildReview(sha, 40, 2, players, fp, fp, Array.Empty<string>()));
            ScenarioJson.Check(RunSubcommand("run-pair", new[] { planAPath, planBPath, "--criteria", reviewPath }, repoRoot) == 0, "run-pair --criteria valid offline");
            string badReviewPath = Path.Combine(pairDir, "bad_review.json");
            var badRev = BuildReview(sha, 40, 2, players, fp, new string('B', 64), Array.Empty<string>());
            ScenarioJson.WriteJsonNew(badReviewPath, badRev);
            ScenarioJson.Check(RunSubcommand("run-pair", new[] { planAPath, planBPath, "--criteria", badReviewPath }, repoRoot) == 2, "run-pair --criteria mismatch rejected");

            // 6. case/console: validate + import persistence + lookup status + fail-closed live op.
            string bSave = Path.Combine(bankSaves, "auto-save 40.ctr");
            File.Copy(save, bSave);
            var cPlan = BuildPlan("auto-save 40", bSave, sha, 40, 2, players, fp);
            byte[] cBytes = ScenarioJson.Utf8NoBom.GetBytes(cPlan.ToJsonString(ScenarioJson.CompactJson));
            var savedIn = Console.In;
            var savedOut = Console.Out;
            string importedCaseId;
            try
            {
                Console.SetIn(new StreamReader(new MemoryStream(cBytes), ScenarioJson.Utf8NoBom));
                var sw = new StringWriter();
                Console.SetOut(sw);
                ScenarioJson.Check(RunConsole(new[] { "validate", "--library", bankDir }, repoRoot, cBytes) == 0, "console validate");
                ScenarioJson.Check(RunConsole(new[] { "import", "--library", bankDir }, repoRoot, cBytes) == 0, "console import");
                string txt = sw.ToString();
                int idx = txt.IndexOf("CaseId=", StringComparison.Ordinal);
                ScenarioJson.Check(idx >= 0 && txt.Length >= idx + 23, "console import emits CaseId=");
                importedCaseId = txt.Substring(idx + 7, 16);
            }
            finally
            {
                Console.SetIn(savedIn);
                Console.SetOut(savedOut);
            }
            ScenarioJson.Check(RunSubcommand("case", new[] { "status", importedCaseId, "--library", bankDir }, repoRoot) == 0, "case status");
            ScenarioJson.Check(RunSubcommand("case", new[] { "summary", importedCaseId, "--library", bankDir }, repoRoot) == 2, "case summary without report fails closed");
            ScenarioJson.Check(RunSubcommand("case", new[] { "play", importedCaseId, "--library", bankDir }, repoRoot) == 2, "case play without report fails closed");

            // 7. crossover: redacted error path (stderr omits tmp path), prepare fails closed exit 2.
            var savedErr = Console.Error;
            try
            {
                var ew = new StringWriter();
                Console.SetError(ew);
                int rc = RunSubcommand("crossover", new[] { "compare", Path.Combine(tmp, "missingA"), Path.Combine(tmp, "missingB"), "--out", Path.Combine(tmp, "x.json") }, repoRoot);
                ScenarioJson.Check(rc == 2, "crossover missing dirs exit 2");
                string errText = ew.ToString();
                ScenarioJson.Check(errText.Contains("Pair could not be verified.", StringComparison.Ordinal) && !errText.Contains(tmp, StringComparison.Ordinal),
                    "crossover stderr redacts raw paths/messages");
            }
            finally { Console.SetError(savedErr); }
            ScenarioJson.Check(RunSubcommand("crossover", new[] { "prepare", Path.Combine(tmp, "missing_report.json"), "--swap-seats", "1", "--out", Path.Combine(tmp, "xout") }, repoRoot) == 2, "crossover prepare missing report exit 2");
            ScenarioJson.Check(RunSubcommand("crossover", new[] { "prepare", reviewPath, "--out", Path.Combine(tmp, "xout") }, repoRoot) == 2, "crossover prepare missing seats/manifest exit 2");
            ScenarioJson.Check(RunSubcommand("archive-run", new[] { "--help" }, repoRoot) == 0 &&
                               RunSubcommand("verify-archive", new[] { "--help" }, repoRoot) == 0, "archive verbs wired in dispatcher");

            Console.WriteLine("ScenarioCliDispatch self-test: 8/8 passed");
            return 0;
        }
        finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true); }
    }

    private static JsonObject BuildIndex(string sha, bool verified, string? fp)
    {
        var row = new JsonObject
        {
            ["SourceTitle"] = "auto-save 40", ["SourceTurn"] = 40, ["SourceFile"] = "auto-save 40.ctr",
            ["SourceSha256"] = sha, ["Verified"] = verified,
            ["Seats"] = new JsonArray(new JsonObject { ["Seat"] = 0, ["Era"] = 1 })
        };
        if (fp != null) row["Fingerprint"] = fp;
        return new JsonObject { ["Schema"] = 1, ["Scope"] = "operator", ["Rows"] = new JsonArray(row) };
    }

    private static JsonObject BuildPlan(string title, string sourceFile, string sha, int turn, int seats, JsonObject players, string fp) => new()
    {
        ["SourceTitle"] = title, ["SourceFile"] = sourceFile, ["SourceSha256"] = sha,
        ["SourceTurn"] = turn, ["TargetTurn"] = turn, ["SeatCount"] = seats,
        ["Players"] = players.DeepClone(), ["ExpectedFingerprint"] = fp
    };

    private static JsonObject BuildReview(string sha, int turn, int seats, JsonObject players, string fpA, string fpB, string[] changes) => new()
    {
        ["Schema"] = 1, ["Scope"] = "operator", ["Mode"] = "ReviewedOpening",
        ["FingerprintVersion"] = BankPort.FingerprintVersion,
        ["SourceHash"] = sha, ["Turn"] = turn, ["SeatCount"] = seats,
        ["Players"] = players.DeepClone(), ["First"] = fpA, ["Second"] = fpB,
        ["ExpectedChanges"] = new JsonArray(changes.Select(s => (JsonNode)s).ToArray()),
        ["ValuesHash"] = ReviewPairPort.Signature(new JsonArray()),
        ["Reviewed"] = true
    };
}
