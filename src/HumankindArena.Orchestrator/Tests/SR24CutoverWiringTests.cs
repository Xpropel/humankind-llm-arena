using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-24 ScenarioBank CLI routing + RunPair/CoverageGate parity verification suite:
    /// - SR24-CW-1: ScenarioBank Program.cs routes all 11 remaining router verbs (kebab + snake_case),
    ///   preserves SR-18 legacy + ScenarioCliDispatch order, and catches JsonException/DecoderFallbackException/OverflowException.
    /// - SR24-CW-2: RunPairPort uses PairPort.IsEmptyOrAbsentString at all 3 non-string truthy guard sites;
    ///   CoverageGatePort uses strict UTF-8 decoding (rejecting 0xff) on both receipt JSON and CSV bytes.
    /// - SR24-CW-3: Live ScenarioBank --help smoke checks across all 11 newly routed verbs (when DLL built on Windows).
    /// - SR24-CW-4: Hygiene, 500L/1000L caps, LF, 0 BOM, balanced delimiters, strict purity, and 84 .py retention.
    /// </summary>
    public static class SR24CutoverWiringTests
    {
        private const int MaxPortLines = 500;
        private const int MaxTestLines = 1000;
        private static readonly UTF8Encoding StrictUtf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        public static void Register(Action<string, Action> run)
        {
            run("SR24-CW-1: ScenarioBank Program.cs routes all 11 remaining verbs and catches JsonException", () =>
            {
                string root = FindRepoRoot();
                string prog = File.ReadAllText(Path.Combine(root, "tools", "ScenarioBank", "Src", "Program.cs"), StrictUtf8NoBom);

                Assert(prog.IndexOf("args[0] == \"audit\"", StringComparison.Ordinal) <
                       prog.IndexOf("ScenarioCliDispatch.SupportedCommands.Contains(args[0])", StringComparison.Ordinal) &&
                       prog.IndexOf("ScenarioCliDispatch.SupportedCommands.Contains(args[0])", StringComparison.Ordinal) <
                       prog.IndexOf("TryRunExtraVerb(", StringComparison.Ordinal),
                    "Program.cs routing order must preserve legacy -> ScenarioCliDispatch -> extra router verbs.");

                foreach (string tok in new[]
                {
                    "\"compare\"", "\"control-audit\"", "\"control_audit\"", "\"map-difference\"", "\"map_difference\"",
                    "\"offer-audit\"", "\"offer_audit\"", "\"readback\"", "\"receipt-check\"", "\"receipt_check\"",
                    "\"repeats\"", "\"results\"", "\"outcomes\"", "\"pair\"", "\"review-pair\"", "\"review_pair\"",
                    "JsonException", "DecoderFallbackException", "OverflowException",
                    "Usage: HumankindArena.ScenarioBank ["
                })
                    Assert(prog.Contains(tok, StringComparison.Ordinal), "ScenarioBank/Src/Program.cs missing: " + tok);
            });

            run("SR24-CW-2: RunPairPort rejects non-string truthy guards and CoverageGatePort rejects invalid UTF-8", () =>
            {
                string root = FindRepoRoot();
                string rp = File.ReadAllText(Path.Combine(root, "tools", "ScenarioBank", "Src", "RunPairPort.cs"), StrictUtf8NoBom);
                Assert(rp.Contains("PairPort.IsEmptyOrAbsentString(spec[\"CheckpointTitle\"])", StringComparison.Ordinal) &&
                       rp.Contains("PairPort.IsEmptyOrAbsentString(origin[\"CheckpointTitle\"])", StringComparison.Ordinal) &&
                       rp.Contains("PairPort.IsEmptyOrAbsentString(p[\"ApiKey\"])", StringComparison.Ordinal),
                    "RunPairPort.cs must use PairPort.IsEmptyOrAbsentString at all 3 guard sites.");

                string cov = File.ReadAllText(Path.Combine(root, "tools", "PlayerDataAudit", "CoverageGatePort.cs"), StrictUtf8NoBom);
                Assert(cov.Contains("invalid UTF-8 in evidence receipt:", StringComparison.Ordinal) &&
                       cov.Contains("invalid UTF-8 in CSV:", StringComparison.Ordinal) &&
                       cov.Contains("throwOnInvalidBytes: true", StringComparison.Ordinal),
                    "CoverageGatePort.cs must decode receipt JSON and CSV with strict UTF-8.");
            });

            run("SR24-CW-3: Live ScenarioBank CLI --help smoke checks across 11 extra verbs (when built)", () =>
            {
                string root = FindRepoRoot();
                string relDll = Path.Combine(root, "tools", "ScenarioBank", "bin", "Release", "net8.0", "HumankindArena.ScenarioBank.dll");
                string dbgDll = Path.Combine(root, "tools", "ScenarioBank", "bin", "Debug", "net8.0", "HumankindArena.ScenarioBank.dll");
                string? dll = File.Exists(relDll) ? relDll : (File.Exists(dbgDll) ? dbgDll : (string?)null);
                if (dll == null) return;

                foreach (string verb in new[]
                {
                    "compare", "control-audit", "control_audit", "map-difference", "map_difference",
                    "offer-audit", "offer_audit", "readback", "receipt-check", "receipt_check",
                    "repeats", "results", "outcomes", "pair", "review-pair"
                })
                {
                    var (rc, stdout, stderr) = RunDotnet(dll, new[] { verb, "--help" }, 30000);
                    Assert(rc == 0 && stdout.Contains("Usage: HumankindArena.ScenarioBank ", StringComparison.Ordinal),
                        $"Expected exit 0 help for '{verb}' (rc={rc}): {stdout}{stderr}");
                }

                string tmp = Path.Combine(Path.GetTempPath(), "sr24_cw_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tmp);
                try
                {
                    string badJson = Path.Combine(tmp, "bad.json");
                    File.WriteAllBytes(badJson, Encoding.UTF8.GetBytes("{bad"));
                    var (rc, _, err) = RunDotnet(dll, new[] { "read-manifest", badJson }, 30000);
                    Assert(rc == 2 && err.Contains("ScenarioBank error:", StringComparison.Ordinal),
                        $"Expected exit 2 on malformed manifest (rc={rc}): {err}");
                }
                finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true); }
            });

            run("SR24-CW-4: Hygiene, caps, balanced delimiters, purity, and 84 .py retention", () =>
            {
                string root = FindRepoRoot();
                AssertFileClean(Path.Combine(root, "tools", "ScenarioBank", "Src", "Program.cs"), MaxPortLines);
                AssertFileClean(Path.Combine(root, "tools", "ScenarioBank", "Src", "RunPairPort.cs"), MaxPortLines);
                AssertFileClean(Path.Combine(root, "tools", "PlayerDataAudit", "CoverageGatePort.cs"), MaxPortLines);
                AssertFileClean(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR24CutoverWiringTests.cs"), MaxTestLines);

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
                throw new InvalidOperationException("SR24-CW timeout after " + timeoutMs + "ms.");
            }
            return (p.ExitCode, outTask.GetAwaiter().GetResult(), errTask.GetAwaiter().GetResult());
        }

        private static void AssertFileClean(string path, int maxLines)
        {
            Assert(File.Exists(path), "Missing file: " + path);
            byte[] raw = File.ReadAllBytes(path);
            Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), "BOM in " + path);
            Assert(!raw.Contains((byte)'\r'), "CR in " + path);
            string text = StrictUtf8NoBom.GetString(raw);
            Assert(CountLines(text) <= maxLines, path + " exceeds " + maxLines + " lines.");
            Assert(!text.Contains("sk-" + "st-", StringComparison.Ordinal), "Forbidden prefix in " + path);
            foreach (string tok in new[] { "?" + "? 0", "= -" + "1", "?" + "? int.MaxValue", "catch {" + " }", "catch{" + "}", "GetValue" + "OrDefault" })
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
            if (!cond) throw new InvalidOperationException("SR24-CW assertion failed: " + msg);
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
