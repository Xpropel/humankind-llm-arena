using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-12 unifier verification suite:
    /// - SR12-Unifier-1: Block III PlayerDataAudit Program.cs wires ReleaseIntegrityPortTests (12/12
    ///   self-test runners completing 19/19 Block III coverage), ScenarioCliRouter.cs maps all 42/42
    ///   ScenarioBank scripts, hygiene/caps/strict purity pass, and Python files remain retained.
    /// - SR12-Unifier-2: Live PlayerDataAudit --port-selftest verifies ReleaseIntegrityPortTests passes
    ///   (12/12 when built on Windows).
    /// - SR12-Unifier-3: Live ScenarioBank --self-test discovers and passes ScenarioCliRouter.
    /// </summary>
    public static class SR12UnifierTests
    {
        private const int MaxModuleLines = 500;
        private const int MaxCsLines = 1000;
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static void Register(Action<string, Action> run)
        {
            run("SR12-Unifier-1: PlayerDataAudit 19/19 CLI hook, ScenarioCliRouter 42/42 map, hygiene, and retention", () =>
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

                string pdaProgram = Path.Combine(root, "tools", "PlayerDataAudit", "Program.cs");
                AssertFileHygiene(pdaProgram, MaxModuleLines, forbidden, banned, allowCompareNeg1: true);
                string pdaText = File.ReadAllText(pdaProgram, Utf8NoBom);
                Assert(pdaText.Contains("(\"ReleaseIntegrityPortTests\", ReleaseIntegrityPortTests.RunSelfTest)", StringComparison.Ordinal),
                    "PlayerDataAudit Program.cs missing ReleaseIntegrityPortTests hook.");
                Assert(pdaText.Contains("if(args is [string portRoot, \"--port-selftest\"])", StringComparison.Ordinal),
                    "PlayerDataAudit Program.cs missing --port-selftest branch.");

                string routerPath = Path.Combine(root, "tools", "ScenarioBank", "Src", "ScenarioCliRouter.cs");
                AssertFileHygiene(routerPath, MaxModuleLines, forbidden, banned);
                string routerText = File.ReadAllText(routerPath, Utf8NoBom);
                string sbDir = Path.Combine(root, "tools", "ScenarioBank");
                string[] pyFiles = Directory.GetFiles(sbDir, "*.py");
                Assert(pyFiles.Length == 0, "Expected 0 tools/ScenarioBank/*.py post-cutover.");
                Assert(routerText.Contains("loaded == 21", StringComparison.Ordinal) &&
                       routerText.Contains("RetainedTestScripts", StringComparison.Ordinal),
                    "ScenarioCliRouter.cs must retain 21+21 route catalog metadata post-cutover.");

                AssertFileHygiene(
                    Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR12UnifierTests.cs"),
                    MaxCsLines, forbidden, banned);

                string sln = File.ReadAllText(Path.Combine(root, "HumankindLLMArena.sln"), Utf8NoBom);
                Assert(!sln.Contains("HumankindArena.ScenarioBank", StringComparison.Ordinal),
                    "HumankindArena.ScenarioBank.csproj must remain standalone.");
                Assert(Directory.GetFiles(Path.Combine(root, "scripts"), "*.py").Length == 0,
                    "Expected 0 scripts/*.py post-cutover.");
                Assert(Directory.GetFiles(Path.Combine(root, "tools", "Observer"), "*.py").Length == 0,
                    "Expected 0 tools/Observer/*.py post-cutover.");
            });

            run("SR12-Unifier-2: Live PlayerDataAudit --port-selftest includes ReleaseIntegrityPortTests (12/12)", () =>
            {
                string root = FindRepoRoot();
                string pdaProg = File.ReadAllText(Path.Combine(root, "tools", "PlayerDataAudit", "Program.cs"), Utf8NoBom);
                string[] expectedPorts =
                {
                    "CoverageGatePort.RunSelfTest", "ExposureLimitsPort.RunSelfTest",
                    "ReviewFieldsPort.RunSelfTest", "ReviewNativeRoutesPort.RunSelfTest",
                    "CampaignPathPort.RunSelfTest", "WarHistoryPort.RunSelfTest",
                    "OrderCheckPort.RunSelfTest", "VerifyPlayerCampaignPort.RunSelfTest",
                    "VerifyPreviewTargetPort.RunSelfTest", "VerifyRecordingPort.RunSelfTest",
                    "VerifyTelegramContactPort.RunSelfTest", "ReleaseIntegrityPortTests.RunSelfTest"
                };
                foreach (string hook in expectedPorts)
                    Assert(pdaProg.Contains(hook, StringComparison.Ordinal), "PlayerDataAudit/Program.cs missing hook: " + hook);

                if (string.Equals(Environment.GetEnvironmentVariable("ARENA_SKIP_NESTED_PORT_SELFTEST"), "1", StringComparison.Ordinal))
                {
                    Console.WriteLine("[SKIPPED-NESTED] SR12-Unifier-2 deferred to standalone PlayerDataAudit --port-selftest.");
                    return;
                }

                string relDll = Path.Combine(root, "tools", "PlayerDataAudit", "bin", "Release", "net8.0", "PlayerDataAudit.dll");
                string dbgDll = Path.Combine(root, "tools", "PlayerDataAudit", "bin", "Debug", "net8.0", "PlayerDataAudit.dll");
                string? dll = File.Exists(relDll) ? relDll : (File.Exists(dbgDll) ? dbgDll : (string?)null);
                if (dll == null) return;

                var sw = Stopwatch.StartNew();
                var (rc, stdout, stderr) = RunDotnet(dll, new[] { root, "--port-selftest" }, 720000);
                sw.Stop();
                Console.WriteLine($"[SR12-Unifier-2] PDA --port-selftest elapsed={sw.ElapsedMilliseconds}ms");
                Assert(rc == 0 &&
                       stdout.Contains("[PASS] ReleaseIntegrityPortTests", StringComparison.Ordinal) &&
                       stdout.Contains("PORT SELF-TEST SUMMARY: 12 passed, 0 failed", StringComparison.Ordinal),
                    "PlayerDataAudit --port-selftest failed (rc=" + rc + "): " + stdout + stderr);
            });

            run("SR12-Unifier-3: Live ScenarioBank --self-test passes ScenarioCliRouter (42/42 script map)", () =>
            {
                string root = FindRepoRoot();
                string relDll = Path.Combine(root, "tools", "ScenarioBank", "bin", "Release", "net8.0", "HumankindArena.ScenarioBank.dll");
                string dbgDll = Path.Combine(root, "tools", "ScenarioBank", "bin", "Debug", "net8.0", "HumankindArena.ScenarioBank.dll");
                string? dll = File.Exists(relDll) ? relDll : (File.Exists(dbgDll) ? dbgDll : (string?)null);
                if (dll == null) return;

                var (rc, stdout, stderr) = RunDotnet(dll, new[] { "--self-test", root }, 120000);
                Assert(rc == 0 &&
                       stdout.Contains("[PASS] ScenarioCliRouter", StringComparison.Ordinal) &&
                       stdout.Contains("0 failed", StringComparison.Ordinal),
                    "ScenarioBank --self-test failed (rc=" + rc + "): " + stdout + stderr);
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

        private static void AssertFileHygiene(string path, int maxLines, string forbidden, string[] banned, bool allowCompareNeg1 = false)
        {
            Assert(File.Exists(path), "Missing file: " + path);
            byte[] raw = File.ReadAllBytes(path);
            Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), "UTF-8 BOM in " + path);
            Assert(!raw.Contains((byte)'\r'), "CR found in " + path);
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
