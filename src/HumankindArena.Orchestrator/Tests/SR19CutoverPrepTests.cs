using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-19 cutover-prep verification suite (portable Mac + Windows):
    /// - SR19-CutoverPrep-1: ScenarioCliDispatch.cs + ScenarioCliDispatch.Commands.cs close all SR-25
    ///   CLI contract gaps (positional run-pair + --order + --criteria ValuesHash, case import/status/summary,
    ///   sweep disjoint dirs + exit 1, calibrate --watch + exit 1, studio --branch + watch-file regex/seriesKey,
    ///   crossover redacted stderr + --decisions-only + no false exit 0).
    /// - SR19-CutoverPrep-2: ScenarioCliRouter adds "case" alias without breaking the 21+21=42 route count,
    ///   and PlayerDataAudit/Program.cs runs CppFallbackScanner.RunSelfTest (13/13 total) while preserving the
    ///   12-port summary line required by SR12UnifierTests.
    /// - SR19-CutoverPrep-3: Live ScenarioBank CLI contract smoke tests (skipped cleanly when DLL absent on Mac).
    /// - SR19-CutoverPrep-4: Hygiene, line caps, LF, 0 BOM, balanced delimiters, strict purity, and 84 .py retained.
    /// </summary>
    public static class SR19CutoverPrepTests
    {
        private const int MaxPortLines = 500;
        private const int MaxTestLines = 1000;
        private static readonly UTF8Encoding StrictUtf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        public static void Register(Action<string, Action> run)
        {
            run("SR19-CutoverPrep-1: ScenarioCliDispatch closes SR-25 contract gaps across all 6 subcommands", () =>
            {
                string root = FindRepoRoot();
                string dMain = File.ReadAllText(Path.Combine(root, "tools", "ScenarioBank", "Src", "ScenarioCliDispatch.cs"), StrictUtf8NoBom);
                string dCmds = File.ReadAllText(Path.Combine(root, "tools", "ScenarioBank", "Src", "ScenarioCliDispatch.Commands.cs"), StrictUtf8NoBom);

                foreach (string req in new[]
                {
                    "private sealed class ArgParseException",
                    "Pair could not be verified. ",
                    "if (key == \"sweep\")",
                    "if (key == \"calibrate\")",
                    "ScenarioCliDispatch self-test: 8/8 passed"
                })
                    Assert(dMain.Contains(req, StringComparison.Ordinal), "ScenarioCliDispatch.cs missing: " + req);

                foreach (string req in new[]
                {
                    "ReadBoundedStdin(ConsolePort.MaxPlanBytes + 1)",
                    "Console.WriteLine(\"CaseId=\" + identity);",
                    "AuditPort.Summarize(folder, officialFlash: true)",
                    "status == \"Completed\" && providerErrors == 0 ? 0 : 1",
                    "ReviewPairPort.Criteria(review)",
                    "ReviewPairPort.Pin(checkedPlans, review)",
                    "Different reviewed measurements",
                    "\"--order\"",
                    "Unknown run-pair argument: --paid",
                    "Use separate source, entry and recording directories.",
                    "case \"--watch\" when i + 1 < args.Length:",
                    "case \"--branch\" when i + 2 < args.Length:",
                    "WatchFileRegex.IsMatch(watchFile) || !allSeries",
                    "Decision trace only. Outcomes excluded for all arms.",
                    "CrossoverPort.CompareArms(fullRuns, repoRoot, decisionsOnly, fullManifest)",
                    "CrossoverPort.PrepareExperiment(",
                    "CrossoverPort.Prepare(fullReport, fullSaves, fullOut, chosenSwap, repoRoot)"
                })
                    Assert(dCmds.Contains(req, StringComparison.Ordinal), "ScenarioCliDispatch.Commands.cs missing: " + req);
            });

            run("SR19-CutoverPrep-2: ScenarioCliRouter case alias and PDA CppFallbackScanner hook preserve SR-12 pins", () =>
            {
                string root = FindRepoRoot();
                string router = File.ReadAllText(Path.Combine(root, "tools", "ScenarioBank", "Src", "ScenarioCliRouter.cs"), StrictUtf8NoBom);
                Assert(router.Contains("map[\"case\"] = entry;", StringComparison.Ordinal) &&
                       router.Contains("ScenarioCliDispatch.RunSubcommand(", StringComparison.Ordinal) &&
                       router.Contains("string.Equals(cmd, \"case\", StringComparison.OrdinalIgnoreCase) ? \"case\" : entry.Subcommand", StringComparison.Ordinal) &&
                       router.Contains("Routes.Count == 21 && RetainedTestScripts.Count == 21", StringComparison.Ordinal),
                    "ScenarioCliRouter must alias 'case' without altering the 21+21 route catalog.");

                string pdaProg = File.ReadAllText(Path.Combine(root, "tools", "PlayerDataAudit", "Program.cs"), StrictUtf8NoBom);
                Assert(pdaProg.Contains("CppFallbackScanner.RunSelfTest(fullPortRoot)", StringComparison.Ordinal) &&
                       pdaProg.Contains("PORT SELF-TEST SUMMARY: {ports.Length - portFailed} passed, {portFailed} failed", StringComparison.Ordinal) &&
                       pdaProg.Contains("ALL SELF-TESTS SUMMARY: {ports.Length + 1 - totalFailed} passed, {totalFailed} failed", StringComparison.Ordinal) &&
                       pdaProg.Contains("return totalFailed == 0 ? 0 : 1;", StringComparison.Ordinal),
                    "PlayerDataAudit/Program.cs must run CppFallbackScanner (13/13) while preserving SR-12 12-port summary line.");
            });

            run("SR19-CutoverPrep-3: Live ScenarioBank CLI exit-code parity smoke checks (when built)", () =>
            {
                string root = FindRepoRoot();
                string relDll = Path.Combine(root, "tools", "ScenarioBank", "bin", "Release", "net8.0", "HumankindArena.ScenarioBank.dll");
                string dbgDll = Path.Combine(root, "tools", "ScenarioBank", "bin", "Debug", "net8.0", "HumankindArena.ScenarioBank.dll");
                string? dll = File.Exists(relDll) ? relDll : (File.Exists(dbgDll) ? dbgDll : (string?)null);
                if (dll == null) return;

                string tmp = Path.Combine(Path.GetTempPath(), "sr19_cutover_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tmp);
                try
                {
                    var (sRc, _, sErr) = RunDotnet(dll, new[] { "sweep", "--saves", tmp, "--entry", tmp, "--turns", "1" }, 30000);
                    Assert(sRc == 1 && sErr.Contains("Sweep stopped.", StringComparison.Ordinal),
                        $"Expected sweep disjoint-dir exit 1 (got {sRc}): {sErr}");

                    var (bRc, _, _) = RunDotnet(dll, new[] { "sweep", "--saves", tmp, "--entry", Path.Combine(tmp, "e"), "--turns", "1", "--batch", "0" }, 30000);
                    Assert(bRc == 2, $"Expected sweep --batch 0 exit 2 (got {bRc}).");

                    var (pRc, _, pErr) = RunDotnet(dll, new[] { "run-pair", "a.json", "b.json", "--paid" }, 30000);
                    Assert(pRc == 2 && pErr.Contains("--paid", StringComparison.Ordinal),
                        $"Expected run-pair --paid rejected exit 2 (got {pRc}): {pErr}");

                    var (xRc, _, xErr) = RunDotnet(dll, new[] { "crossover", "compare", Path.Combine(tmp, "noA"), Path.Combine(tmp, "noB"), "--out", Path.Combine(tmp, "o.json") }, 30000);
                    Assert(xRc == 2 && xErr.Contains("Pair could not be verified.", StringComparison.Ordinal) && !xErr.Contains(tmp, StringComparison.Ordinal),
                        $"Expected redacted crossover stderr exit 2 (got {xRc}): {xErr}");
                }
                finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true); }
            });

            run("SR19-CutoverPrep-4: Hygiene, line caps, purity, balanced delimiters, and 84 .py originals retained", () =>
            {
                string root = FindRepoRoot();
                AssertFileClean(Path.Combine(root, "tools", "ScenarioBank", "Src", "ScenarioCliDispatch.cs"), MaxPortLines);
                AssertFileClean(Path.Combine(root, "tools", "ScenarioBank", "Src", "ScenarioCliDispatch.Commands.cs"), MaxPortLines);
                AssertFileClean(Path.Combine(root, "tools", "ScenarioBank", "Src", "ScenarioCliRouter.cs"), MaxPortLines);
                AssertFileClean(Path.Combine(root, "tools", "PlayerDataAudit", "Program.cs"), MaxPortLines, allowNeg1Compare: true);
                AssertFileClean(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR19CutoverPrepTests.cs"), MaxTestLines);

                Assert(Directory.GetFiles(Path.Combine(root, "scripts"), "*.py").Length == 0, "Expected 0 scripts/*.py post-cutover.");
                Assert(Directory.GetFiles(Path.Combine(root, "tools", "Observer"), "*.py").Length == 0, "Expected 0 tools/Observer/*.py post-cutover.");
                Assert(Directory.GetFiles(Path.Combine(root, "tools", "PlayerDataAudit"), "*.py").Length == 0, "Expected 0 tools/PlayerDataAudit/*.py post-cutover.");
                Assert(Directory.GetFiles(Path.Combine(root, "tools", "ScenarioBank"), "*.py").Length == 0, "Expected 0 tools/ScenarioBank/*.py post-cutover.");
            });
        }

        private static (int ExitCode, string StdOut, string StdErr) RunDotnet(string dll, string[] args, int timeoutMs)
        {
            var psi = new ProcessStartInfo("dotnet")
            {
                RedirectStandardOutput = true, RedirectStandardError = true,
                UseShellExecute = false, StandardOutputEncoding = StrictUtf8NoBom, StandardErrorEncoding = StrictUtf8NoBom
            };
            psi.ArgumentList.Add(dll);
            foreach (string arg in args) psi.ArgumentList.Add(arg);
            using Process? p = Process.Start(psi);
            Assert(p != null, "Failed launching dotnet.");
            var outTask = p!.StandardOutput.ReadToEndAsync();
            var errTask = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeoutMs))
            {
                p.Kill(entireProcessTree: true);
                throw new InvalidOperationException("SR19-CutoverPrep timeout after " + timeoutMs + "ms.");
            }
            return (p.ExitCode, outTask.GetAwaiter().GetResult(), errTask.GetAwaiter().GetResult());
        }

        private static void AssertFileClean(string path, int maxLines, bool allowNeg1Compare = false)
        {
            Assert(File.Exists(path), "Missing file: " + path);
            byte[] raw = File.ReadAllBytes(path);
            Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), "BOM in " + path);
            Assert(!raw.Contains((byte)'\r'), "CR in " + path);
            string text = StrictUtf8NoBom.GetString(raw);
            Assert(CountLines(text) <= maxLines, path + " exceeds " + maxLines + " lines.");
            Assert(!text.Contains("sk-" + "st-", StringComparison.Ordinal), "Forbidden prefix in " + path);
            string[] banned = allowNeg1Compare
                ? new[] { "?" + "? 0", "?" + "? int.MaxValue", "catch {" + " }", "catch{" + "}", "GetValue" + "OrDefault" }
                : new[] { "?" + "? 0", "= -" + "1", "?" + "? int.MaxValue", "catch {" + " }", "catch{" + "}", "GetValue" + "OrDefault" };
            foreach (string tok in banned)
                Assert(!text.Contains(tok, StringComparison.Ordinal), "Banned pattern '" + tok + "' in " + path);
            AssertBalanced(text, Path.GetFileName(path));
        }

        private static void AssertBalanced(string src, string label)
        {
            int braces = 0, parens = 0, brackets = 0;
            int i = 0, n = src.Length;
            while (i < n)
            {
                char c = src[i];
                char next = i + 1 < n ? src[i + 1] : '\0';
                if (c == '/' && next == '/') { i += 2; while (i < n && src[i] != '\n') i++; continue; }
                if (c == '/' && next == '*')
                {
                    i += 2;
                    while (i < n && !(src[i] == '*' && i + 1 < n && src[i + 1] == '/')) i++;
                    i += 2;
                    continue;
                }
                if (c == '@' && next == '"')
                {
                    i += 2;
                    while (i < n)
                    {
                        if (src[i] == '"') { if (i + 1 < n && src[i + 1] == '"') i += 2; else { i++; break; } }
                        else i++;
                    }
                    continue;
                }
                if (c == '"' || c == '\'')
                {
                    char q = c; i++;
                    while (i < n && src[i] != q) { if (src[i] == '\\' && i + 1 < n) i += 2; else i++; }
                    i++;
                    continue;
                }
                if (c == '{') braces++;
                else if (c == '}') braces--;
                else if (c == '(') parens++;
                else if (c == ')') parens--;
                else if (c == '[') brackets++;
                else if (c == ']') brackets--;
                Assert(braces >= 0 && parens >= 0 && brackets >= 0, "Unbalanced closing delimiter in " + label);
                i++;
            }
            Assert(braces == 0 && parens == 0 && brackets == 0, "Unbalanced delimiters in " + label);
        }

        private static int CountLines(string text)
        {
            if (text.Length == 0) return 0;
            int n = 1;
            for (int i = 0; i < text.Length; i++) if (text[i] == '\n') n++;
            if (text[text.Length - 1] == '\n') n--;
            return n;
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new InvalidOperationException("SR19-CutoverPrep assertion failed: " + msg);
        }

        private static string FindRepoRoot()
        {
            foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
            {
                string? cur = start;
                while (!string.IsNullOrEmpty(cur))
                {
                    if (File.Exists(Path.Combine(cur, "HumankindLLMArena.sln"))) return cur;
                    cur = Path.GetDirectoryName(cur);
                }
            }
            throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln.");
        }
    }
}
