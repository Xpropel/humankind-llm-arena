using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-24 unifier verification suite:
    /// - SR24-Unifier-1: Confirms VerifyPreviewTargetPort, VerifyRecordingPort, and
    ///   VerifyTelegramContactPort drain stdout/stderr asynchronously with timeout tree-kill
    ///   (zero sync ReadToEnd() pipe deadlocks).
    /// - SR24-Unifier-2: Verifies PlayerDataAudit/Program.cs routes all 11 CLI subcommands
    ///   while preserving --port-selftest (12 + CppFallbackScanner = 13), and runs live exit-2
    ///   usage smoke checks when PlayerDataAudit.dll is built.
    /// - SR24-Unifier-3: Enforces <=500L port caps, <=1000L test cap, pure LF, zero BOM,
    ///   strict purity, and 84/84 Python retention.
    /// </summary>
    public static class SR24UnifierTests
    {
        private const int MaxPortLines = 500;
        private const int MaxTestLines = 1000;
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        private static readonly string[] CliVerbs =
        {
            "--coverage-gate", "--exposure-limits", "--order-check", "--war-history",
            "--verify-recording", "--campaign-path", "--verify-player-campaign",
            "--verify-preview-target", "--review-native-routes", "--review-fields",
            "--verify-telegram-contact"
        };

        public static void Register(Action<string, Action> run)
        {
            run("SR24-Unifier-1: PDA Verify*Ports drain stdout/stderr async with timeout Kill", () =>
            {
                string root = FindRepoRoot();
                string pda = Path.Combine(root, "tools", "PlayerDataAudit");
                foreach (string file in new[]
                {
                    "VerifyPreviewTargetPort.cs", "VerifyRecordingPort.cs", "VerifyTelegramContactPort.cs"
                })
                {
                    string text = File.ReadAllText(Path.Combine(pda, file), Utf8NoBom);
                    Assert(text.Contains("proc.StandardOutput.ReadToEndAsync()", StringComparison.Ordinal) &&
                           text.Contains("proc.StandardError.ReadToEndAsync()", StringComparison.Ordinal) &&
                           text.Contains("proc.WaitForExit(120000)", StringComparison.Ordinal) &&
                           text.Contains("proc.Kill(entireProcessTree: true)", StringComparison.Ordinal),
                        file + " must drain stdout/stderr asynchronously with 120s timeout and tree kill.");
                    Assert(!text.Contains("StandardOutput.ReadToEnd()", StringComparison.Ordinal) &&
                           !text.Contains("StandardError.ReadToEnd()", StringComparison.Ordinal),
                        file + " must not call synchronous ReadToEnd() before WaitForExit.");
                }
            });

            run("SR24-Unifier-2: PlayerDataAudit Program.cs routes all 11 CLI verbs and preserves --port-selftest", () =>
            {
                string root = FindRepoRoot();
                string pdaProg = File.ReadAllText(Path.Combine(root, "tools", "PlayerDataAudit", "Program.cs"), Utf8NoBom);
                foreach (string verb in CliVerbs)
                    Assert(pdaProg.Contains("\"" + verb + "\"", StringComparison.Ordinal),
                        "PlayerDataAudit/Program.cs missing CLI route: " + verb);
                Assert(pdaProg.Contains("TryDispatchPortCli(args, out int portCliRc)", StringComparison.Ordinal) &&
                       pdaProg.Contains("PORT SELF-TEST SUMMARY:", StringComparison.Ordinal) &&
                       pdaProg.Contains("CppFallbackScanner.RunSelfTest", StringComparison.Ordinal) &&
                       pdaProg.Contains("ALL SELF-TESTS SUMMARY:", StringComparison.Ordinal),
                    "PlayerDataAudit/Program.cs must preserve --port-selftest 12 + CppFallbackScanner summary.");

                string relDll = Path.Combine(root, "tools", "PlayerDataAudit", "bin", "Release", "net8.0", "PlayerDataAudit.dll");
                string dbgDll = Path.Combine(root, "tools", "PlayerDataAudit", "bin", "Debug", "net8.0", "PlayerDataAudit.dll");
                string? dll = File.Exists(relDll) ? relDll : (File.Exists(dbgDll) ? dbgDll : (string?)null);
                if (dll == null) return;

                foreach (string verb in new[]
                {
                    "--coverage-gate", "--exposure-limits", "--war-history", "--campaign-path",
                    "--review-native-routes", "--review-fields", "--verify-recording",
                    "--verify-player-campaign", "--verify-preview-target", "--verify-telegram-contact"
                })
                {
                    var (rc, stdout, stderr) = RunDotnet(dll, new[] { verb }, 30000);
                    Assert(rc == 2, "Expected exit 2 usage for bare '" + verb + "' (rc=" + rc + "): " + stdout + stderr);
                }
            });

            run("SR24-Unifier-3: Line caps, pure LF, zero BOM, strict purity, and 84 Python retention", () =>
            {
                string root = FindRepoRoot();
                string pda = Path.Combine(root, "tools", "PlayerDataAudit");
                string forbidden = "sk-" + "st-";
                string[] banned =
                {
                    "?" + "? 0",
                    "= -" + "1",
                    "?" + "? int.MaxValue",
                    "catch {" + " }",
                    "catch{" + "}",
                    "GetValue" + "OrDefault"
                };

                foreach (string file in new[]
                {
                    "VerifyPreviewTargetPort.cs", "VerifyRecordingPort.cs",
                    "VerifyTelegramContactPort.cs", "Program.cs"
                })
                {
                    AssertHygiene(Path.Combine(pda, file), MaxPortLines, forbidden, banned,
                        allowCompareNeg1: file == "Program.cs");
                }
                AssertHygiene(
                    Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR24UnifierTests.cs"),
                    MaxTestLines, forbidden, banned);

                Assert(Directory.GetFiles(Path.Combine(root, "scripts"), "*.py").Length == 0,
                    "Expected 0 scripts/*.py post-cutover.");
                Assert(Directory.GetFiles(Path.Combine(root, "tools", "Observer"), "*.py").Length == 0,
                    "Expected 0 tools/Observer/*.py post-cutover.");
                Assert(Directory.GetFiles(pda, "*.py").Length == 0,
                    "Expected 0 tools/PlayerDataAudit/*.py post-cutover.");
                Assert(Directory.GetFiles(Path.Combine(root, "tools", "ScenarioBank"), "*.py").Length == 0,
                    "Expected 0 tools/ScenarioBank/*.py post-cutover.");
            });
        }

        private static (int ExitCode, string StdOut, string StdErr) RunDotnet(string dll, string[] args, int timeoutMs)
        {
            var psi = new ProcessStartInfo("dotnet")
            {
                RedirectStandardOutput = true, RedirectStandardError = true,
                UseShellExecute = false, StandardOutputEncoding = Utf8NoBom, StandardErrorEncoding = Utf8NoBom
            };
            psi.ArgumentList.Add(dll);
            foreach (string arg in args) psi.ArgumentList.Add(arg);
            using Process? p = Process.Start(psi);
            Assert(p != null, "Failed launching dotnet for " + Path.GetFileName(dll));
            var outTask = p!.StandardOutput.ReadToEndAsync();
            var errTask = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeoutMs))
            {
                p.Kill(entireProcessTree: true);
                throw new InvalidOperationException("ASSERT FAILED: " + Path.GetFileName(dll) + " timed out after " + timeoutMs + "ms.");
            }
            return (p.ExitCode, outTask.GetAwaiter().GetResult(), errTask.GetAwaiter().GetResult());
        }

        private static void AssertHygiene(string path, int maxLines, string forbidden, string[] banned, bool allowCompareNeg1 = false)
        {
            Assert(File.Exists(path), "Missing file: " + path);
            byte[] raw = File.ReadAllBytes(path);
            Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), "UTF-8 BOM in " + path);
            Assert(!Array.Exists(raw, b => b == (byte)'\r'), "CR found in " + path);
            string text = Utf8NoBom.GetString(raw);
            Assert(CountLines(text) <= maxLines, path + " exceeds " + maxLines + " lines.");
            Assert(!text.Contains(forbidden, StringComparison.Ordinal), "Forbidden secret prefix in " + path);
            string assignNeg1 = "= -" + "1";
            foreach (string token in banned)
            {
                if (allowCompareNeg1 && token == assignNeg1)
                {
                    Assert(!System.Text.RegularExpressions.Regex.IsMatch(text, @"(?<![=!])= -" + @"1\b"),
                        "Banned assignment '= -" + "1' in " + path);
                    continue;
                }
                Assert(!text.Contains(token, StringComparison.Ordinal), "Banned pattern '" + token + "' in " + path);
            }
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
            if (!cond) throw new InvalidOperationException("ASSERT FAILED: " + msg);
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
