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
    /// SR-09 unifier verification suite:
    /// - SR09-Unifier-1: Block II Observer C# port (5/13, record_watch.py -> RecordWatch*.cs) hygiene,
    ///   caps (&lt;= 500L per new module), strict purity, sln isolation, and Python retention (10/10, 13/13).
    /// - SR09-Unifier-2: docs/sr09_scenarios (T147 4-turn, T254 3-turn, T202 2-turn, 30000..30600)
    ///   and global TimeoutSeconds uniqueness (&gt;= 98 unique, 0 duplicates).
    /// - SR09-Unifier-3: Live standalone HumankindArena.Observer.dll --self-test verifying record_watch,
    ///   export_watch, case_recording, reconcile, and chronicle parity (when built).
    /// </summary>
    public static class SR09UnifierTests
    {
        private const int MaxModuleLines = 500;
        private const int MaxCsLines = 1000;
        private const string T147Sha = "7897bcaa2eac29e993c718df5dbf7291ffd38360d580afc6985cba083a36388c";
        private const string T254Sha = "7f70c7365356a96b6d3636501b7a4138fbab9ab5a0d290a7d0f2a001090d76c8";
        private const string T202Sha = "25875d78dc24d67608f6fee3349eaad4f1d2ffc5c198e271e7365791689024c7";

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static void Register(Action<string, Action> run)
        {
            run("SR09-Unifier-1: Observer record_watch C# port (5/13) hygiene, caps, strict purity, and retention", () =>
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
                AssertFileHygiene(Path.Combine(obsSrc, "RecordWatchCore.cs"), MaxModuleLines, forbidden, banned);
                AssertFileHygiene(Path.Combine(obsSrc, "RecordWatchHuman.cs"), MaxModuleLines, forbidden, banned);
                AssertFileHygiene(Path.Combine(obsSrc, "RecordWatchLateSections.cs"), MaxModuleLines, forbidden, banned);
                AssertFileHygiene(Path.Combine(obsSrc, "RecordWatchLibrary.cs"), MaxModuleLines, forbidden, banned);
                AssertFileHygiene(Path.Combine(obsSrc, "ObserverSelfTest.RecordWatch.cs"), MaxModuleLines, forbidden, banned);
                AssertFileHygiene(Path.Combine(obsSrc, "ObserverSelfTest.cs"), MaxCsLines, forbidden, banned);
                AssertFileHygiene(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR09UnifierTests.cs"), MaxCsLines, forbidden, banned);

                string sln = File.ReadAllText(Path.Combine(root, "HumankindLLMArena.sln"), Utf8NoBom);
                Assert(!sln.Contains("HumankindArena.Observer", StringComparison.Ordinal),
                    "HumankindArena.Observer.csproj must remain standalone.");
                Assert(Directory.GetFiles(Path.Combine(root, "scripts"), "*.py").Length == 0,
                    "Expected 0 scripts/*.py post-cutover.");
                Assert(Directory.GetFiles(Path.Combine(root, "tools", "Observer"), "*.py").Length == 0,
                    "Expected 0 tools/Observer/*.py post-cutover.");
            });

            run("SR09-Unifier-2: SR-09 continuous war/recovery & osmosis scenarios and TimeoutSeconds uniqueness", () =>
            {
                string root = FindRepoRoot();
                string sr09Dir = Path.Combine(root, "docs", "sr09_scenarios");
                var expected = new (string File, int Timeout, int SrcTurn, int Turns, string Sha, bool Manual)[]
                {
                    ("main_T147_war_recovery_4turns.json", 30000, 147, 4, T147Sha, true),
                    ("main_T254_war_recovery_3turns.json", 30300, 254, 3, T254Sha, true),
                    ("main_T202_osmosis_investor_2turns.json", 30600, 202, 2, T202Sha, true)
                };
                foreach (var item in expected)
                {
                    string path = Path.Combine(sr09Dir, item.File);
                    Assert(File.Exists(path), "Missing scenario: " + item.File);
                    byte[] raw = File.ReadAllBytes(path);
                    Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), "BOM in " + item.File);
                    Assert(!raw.Contains((byte)'\r'), "CR in " + item.File);
                    JsonObject obj = JsonNode.Parse(Utf8NoBom.GetString(raw))!.AsObject();
                    Assert(obj["TimeoutSeconds"]!.GetValue<int>() == item.Timeout &&
                           obj["SourceTurn"]!.GetValue<int>() == item.SrcTurn &&
                           obj["SourceSha256"]!.GetValue<string>() == item.Sha &&
                           obj["Players"]!["Turns"]!.GetValue<int>() == item.Turns &&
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
                Assert(seen.Count >= 98, "Expected >= 98 unique TimeoutSeconds, got " + seen.Count);
            });

            run("SR09-Unifier-3: Live Observer --self-test including record_watch R28 hardening parity", () =>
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
                       stdout.Contains("record_watch separates identity", StringComparison.Ordinal) &&
                       stdout.Contains("record_watch R28 Library.Link", StringComparison.Ordinal) &&
                       stdout.Contains("record_watch R28 Convert rejects symlinked", StringComparison.Ordinal) &&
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
