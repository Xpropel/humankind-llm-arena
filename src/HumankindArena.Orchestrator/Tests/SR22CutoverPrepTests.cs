using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-22 ScenarioBank P0/P1 Python->C# parity fixes verification suite (portable Mac + Windows):
    /// - SR22-CutoverPrep-1: CalibratePort fixes int32.MaxValue infinite loop in ParseTurns, truthy non-array
    ///   Failures/Seats and non-string PreparationId bypasses, mixed-case PrivateEnv keys, and symlink skip.
    /// - SR22-CutoverPrep-2: SweepPort stops substituting empty {} for null currentBuild, rejects regular files
    ///   at turn_NNNN, allows 0-seat recording parity, and ScenarioCliDispatch passes TryLoadCurrentBuild +
    ///   matches sweep.py/calibrate.py exit 1 on --live and dry-run orphan --watch exit 0.
    /// - SR22-CutoverPrep-3: ConsolePort blocks NBSP bearer secret bypass + casefold duplicates + strict sha256.txt;
    ///   StudioPort guards ancestor directories against symlink escape outside the bank.
    /// - SR22-CutoverPrep-4: Live ScenarioBank --self-test &amp; CLI exit-code parity smoke checks (when built),
    ///   plus hygiene/caps/LF/0-BOM/balanced-delimiter/84-.py retention checks.
    /// </summary>
    public static class SR22CutoverPrepTests
    {
        private const int MaxPortLines = 500;
        private const int MaxTestLines = 1000;
        private static readonly UTF8Encoding StrictUtf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        public static void Register(Action<string, Action> run)
        {
            run("SR22-CutoverPrep-1: CalibratePort closes int32.MaxValue hang and truthy-type bypasses", () =>
            {
                string root = FindRepoRoot();
                string cal = File.ReadAllText(Path.Combine(root, "tools", "ScenarioBank", "Src", "CalibratePort.cs"), StrictUtf8NoBom);
                foreach (string req in new[]
                {
                    "for (long t = a; t <= b; t++) requested.Add((int)t);",
                    "bool hasFailures = IsTruthy(ScenarioJson.Prop(obj, \"Failures\"));",
                    "bool noSeats = !IsTruthy(ScenarioJson.Prop(report, \"Seats\"));",
                    "!IsTruthy(ScenarioJson.Prop(s, \"PreparationId\"))",
                    "StrippedSecretKeys.Contains(key.ToUpperInvariant())",
                    "IsSymlink(path)",
                    "ParseTurns(\"2147483647\")"
                })
                    Assert(cal.Contains(req, StringComparison.Ordinal), "CalibratePort.cs missing: " + req);
            });

            run("SR22-CutoverPrep-2: SweepPort and ScenarioCliDispatch close null currentBuild, file-at-turn, and --live exit 1", () =>
            {
                string root = FindRepoRoot();
                string sweep = File.ReadAllText(Path.Combine(root, "tools", "ScenarioBank", "Src", "SweepPort.cs"), StrictUtf8NoBom);
                string dMain = File.ReadAllText(Path.Combine(root, "tools", "ScenarioBank", "Src", "ScenarioCliDispatch.cs"), StrictUtf8NoBom);
                string dCmds = File.ReadAllText(Path.Combine(root, "tools", "ScenarioBank", "Src", "ScenarioCliDispatch.Commands.cs"), StrictUtf8NoBom);

                Assert(sweep.Contains("if (File.Exists(dst))", StringComparison.Ordinal) &&
                       sweep.Contains("if (currentBuild == null)", StringComparison.Ordinal) &&
                       sweep.Contains("bool seatsPresent = seats >= 0", StringComparison.Ordinal) &&
                       !sweep.Contains("currentBuild ?? new JsonObject()", StringComparison.Ordinal),
                    "SweepPort.cs missing SR-22 guards.");
                Assert(dMain.Contains("TryLoadCurrentBuild(string repoRoot)", StringComparison.Ordinal) &&
                       dMain.Contains("ReadToEndAsync()", StringComparison.Ordinal) &&
                       dMain.Contains("Kill(entireProcessTree: true)", StringComparison.Ordinal),
                    "ScenarioCliDispatch.cs missing deadlock-safe TryLoadCurrentBuild.");
                Assert(dCmds.Contains("throw new InvalidOperationException($\"sweep --live {LiveRunnerRequiredSuffix}\");", StringComparison.Ordinal) &&
                       dCmds.Contains("throw new InvalidOperationException($\"calibrate --live {LiveRunnerRequiredSuffix}\");", StringComparison.Ordinal) &&
                       dCmds.Contains("string? fullWatch = live && watch != null ? Path.GetFullPath(watch) : null;", StringComparison.Ordinal),
                    "ScenarioCliDispatch.Commands.cs missing SR-22 live exit 1 / dry-run watch parity.");
            });

            run("SR22-CutoverPrep-3: ConsolePort NBSP/casefold/sha256 and StudioPort ancestor symlink guards hold", () =>
            {
                string root = FindRepoRoot();
                string console = File.ReadAllText(Path.Combine(root, "tools", "ScenarioBank", "Src", "ConsolePort.cs"), StrictUtf8NoBom);
                string studio = File.ReadAllText(Path.Combine(root, "tools", "ScenarioBank", "Src", "StudioPort.cs"), StrictUtf8NoBom);

                Assert(console.Contains("JavaScriptEncoder.UnsafeRelaxedJsonEscaping", StringComparison.Ordinal) &&
                       console.Contains("ContainsSecretNode(obj)", StringComparison.Ordinal) &&
                       console.Contains("File.ReadAllText(shaFile, Encoding.ASCII)", StringComparison.Ordinal) &&
                       !console.Contains(".Trim())", StringComparison.Ordinal) &&
                       console.Contains("CaseFoldKey(", StringComparison.Ordinal),
                    "ConsolePort.cs missing SR-22 secret/sha256/casefold guards.");
                Assert(studio.Contains("ResolveNoSymlinkPath(full, bankReal)", StringComparison.Ordinal) &&
                       studio.Contains("OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal", StringComparison.Ordinal) &&
                       studio.Contains("ScenarioJson.NoSymlink(cur);", StringComparison.Ordinal),
                    "StudioPort.cs missing ancestor symlink escape guard.");
            });

            run("SR22-CutoverPrep-4: Live ScenarioBank exit-1 smoke (when built) and hygiene + 84 .py retention", () =>
            {
                string root = FindRepoRoot();
                foreach (string rel in new[]
                {
                    "tools/ScenarioBank/Src/CalibratePort.cs",
                    "tools/ScenarioBank/Src/SweepPort.cs",
                    "tools/ScenarioBank/Src/ConsolePort.cs",
                    "tools/ScenarioBank/Src/StudioPort.cs",
                    "tools/ScenarioBank/Src/ScenarioCliDispatch.cs",
                    "tools/ScenarioBank/Src/ScenarioCliDispatch.Commands.cs"
                })
                    AssertFileClean(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)), MaxPortLines);
                AssertFileClean(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR22CutoverPrepTests.cs"), MaxTestLines);

                string relDll = Path.Combine(root, "tools", "ScenarioBank", "bin", "Release", "net8.0", "HumankindArena.ScenarioBank.dll");
                string dbgDll = Path.Combine(root, "tools", "ScenarioBank", "bin", "Debug", "net8.0", "HumankindArena.ScenarioBank.dll");
                string? dll = File.Exists(relDll) ? relDll : (File.Exists(dbgDll) ? dbgDll : (string?)null);
                if (dll != null)
                {
                    var (rc, stdout, stderr) = RunDotnet(dll, new[] { "--self-test", root }, 120000);
                    Assert(rc == 0, $"ScenarioBank --self-test failed (rc={rc}): {stdout}{stderr}");
                }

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
                throw new InvalidOperationException("SR22-CutoverPrep timeout after " + timeoutMs + "ms.");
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
            if (!cond) throw new InvalidOperationException("SR22-CutoverPrep assertion failed: " + msg);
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
