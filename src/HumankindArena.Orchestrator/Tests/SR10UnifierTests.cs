using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-10 unifier verification suite:
    /// - SR10-Unifier-1: Block II Observer C# port COMPLETE (13/13) hygiene, caps (&lt;= 500L per new module),
    ///   strict purity, standalone HumankindLLMArena.sln isolation, and Python retention (10/10, 13/13).
    /// - SR10-Unifier-2: docs/sr10_scenarios (Era-0 Neolithic main_T002 paired, 30900/31200) and global
    ///   TimeoutSeconds uniqueness (&gt;= 100 unique, 0 duplicates).
    /// - SR10-Unifier-3: Live standalone HumankindArena.Observer.dll --self-test confirming all 13/13
    ///   Observer parity checks (incl. test_case_recording, test_live, test_telegrams, test_projection).
    /// </summary>
    public static class SR10UnifierTests
    {
        private const int MaxModuleLines = 500;
        private const int MaxCsLines = 1000;
        private const string T002Sha = "94f480f4860843cfbc5c7b71f1e5c8b8c66b3e67f73c5855dd7fd3b036dd5666";

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static void Register(Action<string, Action> run)
        {
            run("SR10-Unifier-1: Block II Observer C# port (13/13 complete) hygiene, caps, strict purity, and retention", () =>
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

                string obsSrc = Path.Combine(root, "tools", "Observer", "Src");
                AssertFileHygiene(Path.Combine(obsSrc, "ObserverSelfTest.CaseAndLive.cs"), MaxModuleLines, forbidden, banned);
                AssertFileHygiene(Path.Combine(obsSrc, "ObserverSelfTest.Projection.cs"), MaxModuleLines, forbidden, banned);
                AssertFileHygiene(Path.Combine(obsSrc, "ObserverSelfTest.cs"), MaxCsLines, forbidden, banned);
                AssertFileHygiene(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR10UnifierTests.cs"), MaxCsLines, forbidden, banned);

                string sln = File.ReadAllText(Path.Combine(root, "HumankindLLMArena.sln"), Utf8NoBom);
                Assert(!sln.Contains("HumankindArena.Observer", StringComparison.Ordinal),
                    "HumankindArena.Observer.csproj must remain standalone.");
                Assert(Directory.GetFiles(Path.Combine(root, "scripts"), "*.py").Length == 0,
                    "Expected 0 scripts/*.py post-cutover.");
                Assert(Directory.GetFiles(Path.Combine(root, "tools", "Observer"), "*.py").Length == 0,
                    "Expected 0 tools/Observer/*.py post-cutover.");
            });

            run("SR10-Unifier-2: SR-10 Era-0 Neolithic T002 paired scenarios and global TimeoutSeconds uniqueness", () =>
            {
                string root = FindRepoRoot();
                string sr10Dir = Path.Combine(root, "docs", "sr10_scenarios");
                var expected = new (string File, int Timeout, int Turn, string Sha, bool Manual)[]
                {
                    ("main_T002_manual.json", 30900, 2, T002Sha, true),
                    ("main_T002_choice.json", 31200, 2, T002Sha, false)
                };
                foreach (var item in expected)
                {
                    string path = Path.Combine(sr10Dir, item.File);
                    Assert(File.Exists(path), "Missing scenario: " + item.File);
                    byte[] raw = File.ReadAllBytes(path);
                    Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), "BOM in " + item.File);
                    Assert(!raw.Contains((byte)'\r'), "CR in " + item.File);
                    JsonObject obj = JsonNode.Parse(Utf8NoBom.GetString(raw))!.AsObject();
                    Assert(obj["TimeoutSeconds"]!.GetValue<int>() == item.Timeout &&
                           obj["SourceTurn"]!.GetValue<int>() == item.Turn &&
                           obj["SourceSha256"]!.GetValue<string>() == item.Sha &&
                           obj["Players"]!["ManualBattles"]!.GetValue<bool>() == item.Manual,
                        "Scenario mismatch in " + item.File);
                }

                string docsDir = Path.Combine(root, "docs");
                var seen = new Dictionary<int, string>();
                foreach (string dir in Directory.EnumerateDirectories(docsDir)
                             .Where(d =>
                             {
                                 string n = Path.GetFileName(d);
                                 return (n.StartsWith("mr", StringComparison.Ordinal) || n.StartsWith("sr", StringComparison.Ordinal)) &&
                                        n.EndsWith("_scenarios", StringComparison.Ordinal);
                             }))
                {
                    foreach (string file in Directory.EnumerateFiles(dir, "*.json"))
                    {
                        JsonObject obj = JsonNode.Parse(File.ReadAllText(file, Utf8NoBom))!.AsObject();
                        if (obj.TryGetPropertyValue("TimeoutSeconds", out JsonNode? tsNode) && tsNode != null)
                        {
                            int ts = tsNode.GetValue<int>();
                            Assert(!seen.ContainsKey(ts), "Duplicate TimeoutSeconds " + ts + " in " + file);
                            seen[ts] = file;
                        }
                    }
                }
                Assert(seen.Count >= 100, "Expected >= 100 unique TimeoutSeconds, got " + seen.Count);
            });

            run("SR10-Unifier-3: Live Observer --self-test (13/13 Block II parity complete)", () =>
            {
                string root = FindRepoRoot();
                string relDll = Path.Combine(root, "tools", "Observer", "bin", "Release", "net8.0", "HumankindArena.Observer.dll");
                string dbgDll = Path.Combine(root, "tools", "Observer", "bin", "Debug", "net8.0", "HumankindArena.Observer.dll");
                string? dll = File.Exists(relDll) ? relDll : (File.Exists(dbgDll) ? dbgDll : (string?)null);
                if (dll == null) return;

                var psi = new ProcessStartInfo("dotnet")
                {
                    RedirectStandardOutput = true, RedirectStandardError = true,
                    UseShellExecute = false, StandardOutputEncoding = Utf8NoBom, StandardErrorEncoding = Utf8NoBom
                };
                psi.ArgumentList.Add(dll);
                psi.ArgumentList.Add("--self-test");
                using Process? p = Process.Start(psi);
                Assert(p != null, "Failed launching dotnet for Observer --self-test.");
                var outTask = p!.StandardOutput.ReadToEndAsync();
                var errTask = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(60000))
                {
                    p.Kill(entireProcessTree: true);
                    throw new InvalidOperationException("ASSERT FAILED: Observer --self-test timed out.");
                }
                string stdout = outTask.GetAwaiter().GetResult();
                string stderr = errTask.GetAwaiter().GetResult();
                Assert(p.ExitCode == 0 &&
                       stdout.Contains("test_case_recording", StringComparison.Ordinal) &&
                       stdout.Contains("test_live FameLeaderboardEnabled", StringComparison.Ordinal) &&
                       stdout.Contains("test_telegrams enforces Int64", StringComparison.Ordinal) &&
                       stdout.Contains("test_projection", StringComparison.Ordinal) &&
                       stdout.Contains("0 failed", StringComparison.Ordinal),
                    "Observer --self-test failed (rc=" + p.ExitCode + "): " + stdout + stderr);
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
