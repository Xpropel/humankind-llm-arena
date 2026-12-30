using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-25 Observer cutover and CaseRecordingPort parity guards:
/// - <c>CaseRecordingPort.cs</c>: closes <c>#568</c> parity gaps (<c>BuildObserverHeaders</c> with
///   <c>X-Arena-Observer</c>, <c>skipped_markers</c>/<c>last_skip_error</c>, HTTP <c>409/503</c> retry,
///   <c>Observation unavailable (...)</c>, and <c>Recorded without an action list (...)</c>).
/// - <c>MR24/MR26/MR27</c>: zero Python subprocess or <c>.py</c> file references; routed to
///   <c>HumankindArena.Observer.dll</c> with async stdout/stderr draining.
/// </summary>
public static class SR25MinorNavalTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR25-MN-1: CaseRecordingPort closes #568 parity gaps (headers, skipped_markers, 409/503 retry, diagnostics)", () =>
        {
            string root = FindRepoRoot();
            string src = ReadRepo(root, "tools/Observer/Src/CaseRecordingPort.cs");
            string[] required =
            {
                "BuildObserverHeaders",
                "[\"X-Arena-Observer\"] = \"1\"",
                "stats[\"skipped_markers\"]",
                "stats[\"last_skip_error\"]",
                "Observer skipped {skipped.Count} malformed scenario_reference.json",
                "when (ex.StatusCode is 409 or 503)",
                "_seenFrames.Remove((turn, frame));",
                "Observation unavailable ({exc.GetType().Name})",
                "Recorded without an action list ({exc.GetType().Name})",
                "public bool TryFinalizeLink(Action linkAction)"
            };
            foreach (string token in required)
            {
                Assert(src.Contains(token, StringComparison.Ordinal),
                    $"CaseRecordingPort.cs missing required SR-25 parity token '{token}'.");
            }
            int retryCount = Regex.Matches(src, @"when \(ex\.StatusCode is 409 or 503\)").Count;
            Assert(retryCount == 2,
                $"CaseRecordingPort.SessionSampler.Step must retry 409/503 on both overview and god-view fetches (found {retryCount}).");
        });

        run("SR25-MN-2: MR24, MR26, and MR27 have zero Python invocations or .py script dependencies", () =>
        {
            string root = FindRepoRoot();
            string[] migrated =
            {
                "src/HumankindArena.Orchestrator/Tests/MR24ObserverMinorFlagsAndScenariosTests.cs",
                "src/HumankindArena.Orchestrator/Tests/MR26ObserverContractAndTokenPerfTests.cs",
                "src/HumankindArena.Orchestrator/Tests/MR27LateGameValidationAndScenariosTests.cs"
            };
            string[] forbidden =
            {
                "RunPython",
                "python3",
                "\"python\"",
                "export_watch.py",
                "reconcile.py",
                "test_r29_export_watch.py",
                "check_tiebreak.py"
            };
            foreach (string rel in migrated)
            {
                string src = ReadRepo(root, rel);
                foreach (string tok in forbidden)
                {
                    Assert(!src.Contains(tok, StringComparison.Ordinal),
                        $"{rel} still contains forbidden Python reference '{tok}'.");
                }
                Assert(src.Contains("HumankindArena.Observer.dll", StringComparison.Ordinal) &&
                       src.Contains("ReadToEndAsync()", StringComparison.Ordinal),
                    $"{rel} must invoke HumankindArena.Observer.dll with async pipe draining.");
            }
        });

        run("SR25-MN-3: MR24 verifies scoreboard rules and MR26/MR27 pin ExportWatchValidators C# guards", () =>
        {
            string root = FindRepoRoot();
            string mr24 = ReadRepo(root, "src/HumankindArena.Orchestrator/Tests/MR24ObserverMinorFlagsAndScenariosTests.cs");
            Assert(mr24.Contains("\"--verify-scoreboard\"", StringComparison.Ordinal) &&
                   mr24.Contains("1000.999999999999999999999999", StringComparison.Ordinal) &&
                   mr24.Contains("scoreboardRuleMatched", StringComparison.Ordinal),
                "MR24 must exercise --verify-scoreboard including 24-digit decimal precision.");

            string mr26 = ReadRepo(root, "src/HumankindArena.Orchestrator/Tests/MR26ObserverContractAndTokenPerfTests.cs");
            Assert(mr26.Contains("\"--self-test\"", StringComparison.Ordinal) &&
                   mr26.Contains("tools/Observer/Src/ExportWatchValidators.cs", StringComparison.Ordinal) &&
                   mr26.Contains("TieBreakAuditBadges", StringComparison.Ordinal),
                "MR26 must invoke --self-test and inspect ExportWatchValidators.cs.");

            string mr27 = ReadRepo(root, "src/HumankindArena.Orchestrator/Tests/MR27LateGameValidationAndScenariosTests.cs");
            Assert(mr27.Contains("\"--self-test\"", StringComparison.Ordinal) &&
                   mr27.Contains("tools/Observer/Src/ExportWatchValidators.LateGame.cs", StringComparison.Ordinal) &&
                   mr27.Contains("ValidateLateGame(", StringComparison.Ordinal),
                "MR27 must invoke --self-test and inspect ExportWatchValidators.LateGame.cs.");
        });

        run("SR25-MN-4: SR-25 minor-naval files obey caps, pure LF, zero BOM, balanced delimiters, and strict purity", () =>
        {
            string root = FindRepoRoot();
            var files = new (string Rel, int MaxLines)[]
            {
                ("tools/Observer/Src/CaseRecordingPort.cs", 500),
                ("src/HumankindArena.Orchestrator/Tests/MR24ObserverMinorFlagsAndScenariosTests.cs", 1000),
                ("src/HumankindArena.Orchestrator/Tests/MR26ObserverContractAndTokenPerfTests.cs", 1000),
                ("src/HumankindArena.Orchestrator/Tests/MR27LateGameValidationAndScenariosTests.cs", 1000),
                ("src/HumankindArena.Orchestrator/Tests/SR25MinorNavalTests.cs", 1000)
            };
            var emptyCatchRx = new Regex(@"catch\s*(?:\([^)]*\))?\s*\{\s*\}", RegexOptions.CultureInvariant);
            var unsafeGetValRx = new Regex(@"\.GetValue<\s*(?:int|long|double|decimal|bool|JsonElement)\s*>\s*\(", RegexOptions.CultureInvariant);
            string secretPrefix = "sk-" + "st-";
            foreach (var f in files)
            {
                string full = Path.Combine(root, f.Rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), f.Rel + " has UTF-8 BOM.");
                Assert(!bytes.Contains((byte)'\r'), f.Rel + " contains CR.");
                string text = Encoding.UTF8.GetString(bytes);
                int lines = text.Length == 0 ? 0 : text.Count(c => c == '\n') + (text.EndsWith('\n') ? 0 : 1);
                Assert(lines > 0 && lines <= f.MaxLines, $"{f.Rel} has {lines} lines (cap {f.MaxLines}).");
                Assert(!text.Contains(secretPrefix, StringComparison.Ordinal), f.Rel + " contains relay secret prefix.");
                string code = StripCommentsAndStrings(text);
                Assert(CountBraces(code) == 0, f.Rel + " has unbalanced braces.");
                Assert(!code.Contains(".GetValueOrDefault(", StringComparison.Ordinal), f.Rel + " uses .GetValueOrDefault().");
                Assert(!emptyCatchRx.IsMatch(code), f.Rel + " contains an empty catch block.");
                Assert(!unsafeGetValRx.IsMatch(code), f.Rel + " contains an unsafe GetValue<T>() call.");
            }
        });
    }

    private static string StripCommentsAndStrings(string s)
    {
        var sb = new StringBuilder(s.Length);
        int i = 0;
        while (i < s.Length)
        {
            char c = s[i];
            char n = i + 1 < s.Length ? s[i + 1] : '\0';
            if (c == '/' && n == '/') { while (i < s.Length && s[i] != '\n') i++; continue; }
            if (c == '/' && n == '*') { i += 2; while (i + 1 < s.Length && !(s[i] == '*' && s[i + 1] == '/')) i++; i += 2; continue; }
            if (c == '@' && n == '"') { i += 2; while (i < s.Length) { if (s[i] == '"' && i + 1 < s.Length && s[i + 1] == '"') { i += 2; continue; } if (s[i] == '"') { i++; break; } i++; } continue; }
            if (c == '"') { i++; while (i < s.Length) { if (s[i] == '\\') { i += 2; continue; } if (s[i] == '"') { i++; break; } i++; } continue; }
            if (c == '\'') { i++; while (i < s.Length) { if (s[i] == '\\') { i += 2; continue; } if (s[i] == '\'') { i++; break; } i++; } continue; }
            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }

    private static int CountBraces(string code)
    {
        int d = 0;
        foreach (char c in code)
        {
            if (c == '{') d++;
            else if (c == '}') d--;
        }
        return d;
    }

    private static string ReadRepo(string root, string rel) =>
        File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)), Encoding.UTF8);

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from " + AppContext.BaseDirectory);
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("SR25-MN assertion failed: " + message);
    }
}
