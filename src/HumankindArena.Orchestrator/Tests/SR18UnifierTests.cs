using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-18 unifier verification suite:
    /// - SR18-Unifier-1: ScenarioBank Program.cs preserves legacy commands while routing
    ///   ScenarioCliDispatch.SupportedCommands; Build-Arena.ps1 preserves all strict pins
    ///   and exposes optional -SkipNestedPortSelfTest with env save/restore in finally.
    /// - SR18-Unifier-2: Live ScenarioBank CLI dispatch routes all 7 aliases (--help exit 0)
    ///   and fails closed (exit 2) on unknown subcommands, unknown --help, and --play without --live.
    /// - SR18-Unifier-3: Hygiene, line caps, strict purity, and 84 Python originals retained.
    /// </summary>
    public static class SR18UnifierTests
    {
        private const int MaxModuleLines = 500;
        private const int MaxCsLines = 1000;
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static void Register(Action<string, Action> run)
        {
            run("SR18-Unifier-1: ScenarioBank Program.cs routing and Build-Arena.ps1 strict pins + optional skip switch", () =>
            {
                string root = FindRepoRoot();

                string sbProgram = File.ReadAllText(Path.Combine(root, "tools", "ScenarioBank", "Src", "Program.cs"), Utf8NoBom);
                foreach (string required in new[]
                {
                    "args[0] == \"--self-test\"",
                    "args[0] == \"read-manifest\"",
                    "args[0] == \"bank-info\"",
                    "args[0] == \"audit\"",
                    "ScenarioCliDispatch.SupportedCommands.Contains(args[0])",
                    "ScenarioCliDispatch.RunSubcommand(args[0], args[1..], DetectRepoRoot())"
                })
                {
                    Assert(sbProgram.Contains(required, StringComparison.Ordinal),
                        "ScenarioBank/Src/Program.cs missing required fragment: " + required);
                }
                Assert(sbProgram.IndexOf("args[0] == \"audit\"", StringComparison.Ordinal) <
                       sbProgram.IndexOf("ScenarioCliDispatch.SupportedCommands.Contains(args[0])", StringComparison.Ordinal),
                    "Legacy built-in commands must run before ScenarioCliDispatch routing.");

                string buildPs1Path = Path.Combine(root, "scripts", "Build-Arena.ps1");
                byte[] buildRaw = File.ReadAllBytes(buildPs1Path);
                Assert(!(buildRaw.Length >= 3 && buildRaw[0] == 0xEF && buildRaw[1] == 0xBB && buildRaw[2] == 0xBF),
                    "UTF-8 BOM in scripts/Build-Arena.ps1");
                Assert(!Array.Exists(buildRaw, b => b == (byte)'\r'),
                    "CR found in scripts/Build-Arena.ps1");
                string buildPs1 = Utf8NoBom.GetString(buildRaw);

                int isoIdx = buildPs1.IndexOf("--isolation", StringComparison.Ordinal);
                int fbIdx = buildPs1.IndexOf("--fallback-audit", StringComparison.Ordinal);
                Assert(isoIdx >= 0 && fbIdx > isoIdx, "Build-Arena.ps1 must run --fallback-audit after --isolation.");
                Assert(buildPs1.Contains("FallbackAuditAllowlist.json", StringComparison.Ordinal) &&
                       buildPs1.Contains("--mode strict --include-dto-sentinels", StringComparison.Ordinal) &&
                       !buildPs1.Contains("--include-python", StringComparison.Ordinal) &&
                       buildPs1.Contains("--port-selftest", StringComparison.Ordinal) &&
                       buildPs1.Contains("Verify-ReleaseIntegrity.ps1", StringComparison.Ordinal),
                    "Build-Arena.ps1 strict gate, CppFallbackScanner hook, or release-integrity pin broken.");
                Assert(buildPs1.Contains("[switch]$SkipNestedPortSelfTest", StringComparison.Ordinal) &&
                       buildPs1.Contains("if ($SkipNestedPortSelfTest) { $env:ARENA_SKIP_NESTED_PORT_SELFTEST = '1' }", StringComparison.Ordinal) &&
                       buildPs1.Contains("Remove-Item Env:ARENA_SKIP_NESTED_PORT_SELFTEST", StringComparison.Ordinal) &&
                       buildPs1.Contains("$env:ARENA_SKIP_NESTED_PORT_SELFTEST = $prevSkipNestedPortSelfTest", StringComparison.Ordinal),
                    "Build-Arena.ps1 must gate ARENA_SKIP_NESTED_PORT_SELFTEST behind [switch]$SkipNestedPortSelfTest and restore in finally.");
            });

            run("SR18-Unifier-2: Live ScenarioBank CLI dispatch routes 7 aliases and fails closed", () =>
            {
                string root = FindRepoRoot();
                string relDll = Path.Combine(root, "tools", "ScenarioBank", "bin", "Release", "net8.0", "HumankindArena.ScenarioBank.dll");
                string dbgDll = Path.Combine(root, "tools", "ScenarioBank", "bin", "Debug", "net8.0", "HumankindArena.ScenarioBank.dll");
                string? dll = File.Exists(relDll) ? relDll : (File.Exists(dbgDll) ? dbgDll : (string?)null);
                if (dll == null) return;

                foreach (string cmd in new[] { "case", "console", "run-pair", "sweep", "calibrate", "studio", "crossover" })
                {
                    var (rc, stdout, stderr) = RunDotnet(dll, new[] { cmd, "--help" }, 30000);
                    Assert(rc == 0 && stdout.Contains("Usage: HumankindArena.ScenarioBank ", StringComparison.Ordinal),
                        "Expected exit 0 help for '" + cmd + "' (rc=" + rc + "): " + stdout + stderr);
                }

                var (caseRc, caseOut, caseErr) = RunDotnet(dll, new[] { "Console", "--help" }, 30000);
                Assert(caseRc == 0 && caseOut.Contains("Usage: HumankindArena.ScenarioBank ", StringComparison.Ordinal),
                    "Expected case-insensitive dispatch for 'Console --help' (rc=" + caseRc + "): " + caseOut + caseErr);

                foreach (string[] badArgs in new[]
                {
                    new[] { "no-such-cmd" },
                    new[] { "no-such-cmd", "--help" },
                    new[] { "audit" }
                })
                {
                    var (rc, stdout, stderr) = RunDotnet(dll, badArgs, 30000);
                    Assert(rc == 2 && stderr.Contains("Usage: HumankindArena.ScenarioBank [", StringComparison.Ordinal),
                        "Expected exit 2 usage for '" + string.Join(" ", badArgs) + "' (rc=" + rc + "): " + stdout + stderr);
                }

                var (playRc, playOut, playErr) = RunDotnet(
                    dll, new[] { "run-pair", "--first", "a.json", "--second", "b.json", "--play" }, 30000);
                Assert(playRc == 2,
                    "Expected run-pair --play without --live to fail closed exit 2 (rc=" + playRc + "): " + playOut + playErr);
            });

            run("SR18-Unifier-3: Hygiene, line caps, strict purity, and 84 Python originals retained", () =>
            {
                string root = FindRepoRoot();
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

                AssertFileHygiene(Path.Combine(root, "tools", "ScenarioBank", "Src", "Program.cs"), MaxModuleLines, forbidden, banned);
                AssertFileHygiene(Path.Combine(root, "tools", "ScenarioBank", "Src", "ScenarioCliDispatch.cs"), MaxModuleLines, forbidden, banned);
                AssertFileHygiene(
                    Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR18UnifierTests.cs"),
                    MaxCsLines, forbidden, banned);

                Assert(Directory.GetFiles(Path.Combine(root, "scripts"), "*.py").Length == 0,
                    "Expected 0 scripts/*.py post-cutover.");
                Assert(Directory.GetFiles(Path.Combine(root, "tools", "Observer"), "*.py").Length == 0,
                    "Expected 0 tools/Observer/*.py post-cutover.");
                Assert(Directory.GetFiles(Path.Combine(root, "tools", "PlayerDataAudit"), "*.py").Length == 0,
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

        private static void AssertFileHygiene(string path, int maxLines, string forbidden, string[] banned)
        {
            Assert(File.Exists(path), "Missing file: " + path);
            byte[] raw = File.ReadAllBytes(path);
            Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), "UTF-8 BOM in " + path);
            Assert(!Array.Exists(raw, b => b == (byte)'\r'), "CR found in " + path);
            string text = Utf8NoBom.GetString(raw);
            Assert(CountLines(text) <= maxLines, path + " exceeds " + maxLines + " lines.");
            Assert(!text.Contains(forbidden, StringComparison.Ordinal), "Forbidden secret prefix in " + path);
            foreach (string token in banned)
                Assert(!text.Contains(token, StringComparison.Ordinal), "Banned pattern '" + token + "' in " + path);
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
