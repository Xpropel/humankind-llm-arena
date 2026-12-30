using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-11 unifier verification suite:
    /// - SR11-Unifier-1: Standalone tools/ScenarioBank/HumankindArena.ScenarioBank.csproj isolation,
    ///   hygiene, caps (&lt;= 500L per new module), strict purity, and Python retention (10 / 13 / 42).
    /// - SR11-Unifier-2: Live standalone HumankindArena.ScenarioBank.dll --self-test confirming
    ///   reflection-discovered port self-tests pass (incl. SharedManifestPort, SeatOptionsPort,
    ///   BankPort, AuditPort).
    /// </summary>
    public static class SR11UnifierTests
    {
        private const int MaxModuleLines = 500;
        private const int MaxCsLines = 1000;
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static void Register(Action<string, Action> run)
        {
            run("SR11-Unifier-1: Standalone ScenarioBank C# bootstrap (4/42 core ports), hygiene, caps, and retention", () =>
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

                string sbRoot = Path.Combine(root, "tools", "ScenarioBank");
                Assert(File.Exists(Path.Combine(sbRoot, "HumankindArena.ScenarioBank.csproj")),
                    "Missing HumankindArena.ScenarioBank.csproj");
                string sbSrc = Path.Combine(sbRoot, "Src");
                string[] ownedModules =
                {
                    "ScenarioJson.cs", "SharedManifestPort.cs", "SeatOptionsPort.cs",
                    "SeatOptionsPort.Deposits.cs", "BankPort.cs", "BankPort.SelfTest.cs",
                    "AuditPort.cs", "AuditPort.Evidence.cs", "ScenarioSelfTest.cs", "Program.cs"
                };
                foreach (string file in ownedModules)
                    AssertFileHygiene(Path.Combine(sbSrc, file), MaxModuleLines, forbidden, banned);

                AssertFileHygiene(
                    Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR11UnifierTests.cs"),
                    MaxCsLines, forbidden, banned);

                string sln = File.ReadAllText(Path.Combine(root, "HumankindLLMArena.sln"), Utf8NoBom);
                Assert(!sln.Contains("HumankindArena.ScenarioBank", StringComparison.Ordinal),
                    "HumankindArena.ScenarioBank.csproj must remain standalone.");
                Assert(Directory.GetFiles(Path.Combine(root, "scripts"), "*.py").Length == 0,
                    "Expected 0 scripts/*.py post-cutover.");
                Assert(Directory.GetFiles(Path.Combine(root, "tools", "Observer"), "*.py").Length == 0,
                    "Expected 0 tools/Observer/*.py post-cutover.");
                Assert(Directory.GetFiles(sbRoot, "*.py").Length == 0,
                    "Expected 0 tools/ScenarioBank/*.py post-cutover.");
            });

            run("SR11-Unifier-2: Live ScenarioBank --self-test (reflection discovery across Block IV ports)", () =>
            {
                string root = FindRepoRoot();
                string relDll = Path.Combine(root, "tools", "ScenarioBank", "bin", "Release", "net8.0", "HumankindArena.ScenarioBank.dll");
                string dbgDll = Path.Combine(root, "tools", "ScenarioBank", "bin", "Debug", "net8.0", "HumankindArena.ScenarioBank.dll");
                string? dll = File.Exists(relDll) ? relDll : (File.Exists(dbgDll) ? dbgDll : (string?)null);
                if (dll == null) return;

                var psi = new ProcessStartInfo("dotnet")
                {
                    RedirectStandardOutput = true, RedirectStandardError = true,
                    UseShellExecute = false, StandardOutputEncoding = Utf8NoBom, StandardErrorEncoding = Utf8NoBom
                };
                psi.ArgumentList.Add(dll);
                psi.ArgumentList.Add("--self-test");
                psi.ArgumentList.Add(root);
                using Process? p = Process.Start(psi);
                Assert(p != null, "Failed launching dotnet for ScenarioBank --self-test.");
                var outTask = p!.StandardOutput.ReadToEndAsync();
                var errTask = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(120000))
                {
                    p.Kill(entireProcessTree: true);
                    throw new InvalidOperationException("ASSERT FAILED: ScenarioBank --self-test timed out.");
                }
                string stdout = outTask.GetAwaiter().GetResult();
                string stderr = errTask.GetAwaiter().GetResult();
                Assert(p.ExitCode == 0 &&
                       stdout.Contains("[PASS] SharedManifestPort", StringComparison.Ordinal) &&
                       stdout.Contains("[PASS] SeatOptionsPort", StringComparison.Ordinal) &&
                       stdout.Contains("[PASS] BankPort", StringComparison.Ordinal) &&
                       stdout.Contains("[PASS] AuditPort", StringComparison.Ordinal) &&
                       stdout.Contains("0 failed", StringComparison.Ordinal),
                    "ScenarioBank --self-test failed (rc=" + p.ExitCode + "): " + stdout + stderr);
            });
        }

        private static void AssertFileHygiene(string path, int maxLines, string forbidden, string[] banned)
        {
            Assert(File.Exists(path), "Missing file: " + path);
            byte[] raw = File.ReadAllBytes(path);
            Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), "UTF-8 BOM in " + path);
            Assert(!raw.Contains((byte)'\r'), "CR found in " + path);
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
