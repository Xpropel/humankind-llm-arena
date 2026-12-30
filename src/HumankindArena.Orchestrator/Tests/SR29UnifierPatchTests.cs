using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-29 unifier patch suite verifying F05 ArchivePort PreparationId->Id operator report
    /// auto-discovery and SR-29 4-seat ManualAll NewGame TimeLimit ExclusiveTenets scenario integrity.
    /// </summary>
    public static class SR29UnifierPatchTests
    {
        private const int MaxPortLines = 500;
        private const int MaxTestLines = 220;
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        public static void Register(Action<string, Action> run)
        {
            run("SR29-UP-1: F05 ArchivePort falls back to Id for operator report auto-discovery", () =>
            {
                string root = FindRepoRoot();
                string archMain = ReadClean(Path.Combine(root, "tools", "ScenarioBank", "Src", "ArchivePort.cs"), MaxPortLines);
                Assert(archMain.Contains("ScenarioJson.GetStrOrNull(refDoc, \"PreparationId\")", StringComparison.Ordinal) &&
                       archMain.Contains("ScenarioJson.GetStrOrNull(refDoc, \"Id\")", StringComparison.Ordinal) &&
                       archMain.Contains("ScenarioJson.GetStrOrNull(manDoc, \"PreparationId\")", StringComparison.Ordinal) &&
                       archMain.Contains("ScenarioJson.GetStrOrNull(manDoc, \"Id\")", StringComparison.Ordinal) &&
                       archMain.Contains("F05 operator report auto-discovered via scenario_reference.json Id", StringComparison.Ordinal),
                    "ArchivePort.cs missing F05 PreparationId->Id fallback or self-test.");

                string? sbDll = FindScenarioBankDll(root);
                if (sbDll != null)
                {
                    VerifyLiveIdFallback(sbDll, useManifestIdOnly: false);
                    VerifyLiveIdFallback(sbDll, useManifestIdOnly: true);
                }
                ReadClean(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR29UnifierPatchTests.cs"), MaxTestLines);
            });

            run("SR29-UP-2: SR-29 TimeLimit ManualAll ExclusiveTenets scenario and TimeoutSeconds uniqueness", () =>
            {
                string root = FindRepoRoot();
                string sr29Path = Path.Combine(root, "docs", "sr29_scenarios", "sr29_newgame_timelimit_manual.json");
                string raw = ReadClean(sr29Path, 200);
                Assert(!raw.Contains("FormalResearchGate", StringComparison.Ordinal), "SR-29 scenario must omit FormalResearchGate.");
                using var doc = ScenarioPlan.Read(sr29Path);
                var plan = doc.RootElement.Deserialize<ScenarioPlan>(ScenarioPlan.Options) ?? throw new InvalidOperationException("Null SR-29 plan.");
                plan.Validate();

                Assert(plan.SourceTurn < 0 && plan.TargetTurn == 72 && plan.SeatCount == 4 && plan.TimeoutSeconds == 41100,
                    "SR-29 top-level contract mismatch.");
                Assert(plan.NewGame != null && plan.NewGame.RequireIdleMenu == true && plan.NewGame.EnableAllAi == true &&
                       plan.NewGame.SlotCount == 4 && plan.NewGame.WorldSize == "Small" && plan.NewGame.GameSpeed == "Blitz" &&
                       plan.NewGame.Difficulty == "Easy" && plan.NewGame.EndGameConditions == "EndGameDefinition_TimeLimit" &&
                       plan.NewGame.ExtraGameOptions.GetValueOrDefault("GameOption_ExclusiveTenets") == "True" &&
                       plan.NewGame.ExtraGameOptions.GetValueOrDefault("GameOption_PeacefulMode") == "True" &&
                       plan.NewGame.ExtraGameOptions.GetValueOrDefault("GameOption_NumberOfContinents") == "4" &&
                       plan.NewGame.ExtraGameOptions.GetValueOrDefault("GameOption_NewWorld") == "No" &&
                       !plan.NewGame.ExtraGameOptions.ContainsKey("GameOption_BattleTimerEnabled"),
                    "SR-29 NewGame / ExclusiveTenets / PeacefulMode contract mismatch.");
                Assert(plan.Players != null && plan.Players.Turns == 6 && plan.Players.ManualBattles == true &&
                       plan.Players.Seats.SequenceEqual(new[] { 0, 1, 2, 3 }), "SR-29 Players contract mismatch.");
                Assert(plan.AtHandoff.Count == 0 && plan.Require.Count == 4 &&
                       plan.Require.Select(r => r.Seat).OrderBy(s => s).SequenceEqual(new[] { 0, 1, 2, 3 }) &&
                       plan.Require.All(r => r.Alive == true),
                    "SR-29 must keep AtHandoff empty and require Alive=true for all 4 seats.");

                var timeouts = new HashSet<int>();
                foreach (string jf in Directory.GetFiles(Path.Combine(root, "docs"), "*.json", SearchOption.AllDirectories))
                {
                    using var d = JsonDocument.Parse(File.ReadAllText(jf, Utf8NoBom));
                    if (d.RootElement.ValueKind == JsonValueKind.Object &&
                        d.RootElement.TryGetProperty("TimeoutSeconds", out JsonElement tv) &&
                        tv.ValueKind == JsonValueKind.Number)
                    {
                        Assert(timeouts.Add(tv.GetInt32()), "Duplicate TimeoutSeconds in " + jf);
                    }
                }
            });
        }

        private static void VerifyLiveIdFallback(string sbDll, bool useManifestIdOnly)
        {
            WithTempDir(tmp =>
            {
                string caseDir = Path.Combine(tmp, "case");
                string src = Path.Combine(caseDir, "run_src");
                string opDir = Path.Combine(caseDir, "operator_reports");
                string dstParent = Path.Combine(tmp, "archive");
                Directory.CreateDirectory(Path.Combine(src, "turns", "turn_0001", "empire_0"));
                Directory.CreateDirectory(Path.Combine(src, "action_views"));
                Directory.CreateDirectory(opDir);
                Directory.CreateDirectory(dstParent);

                string hexId = useManifestIdOnly ? "fedcba9876543210fedcba9876543210" : "0123456789abcdef0123456789abcdef";
                byte[] avRaw = Utf8NoBom.GetBytes("{\"Meta\":{\"GameId\":\"g1\",\"LoadId\":\"l1\",\"Turn\":1,\"EmpireIndex\":0,\"SandboxFrame\":10}}\n");
                string avSha = Convert.ToHexString(SHA256.HashData(avRaw)).ToLowerInvariant();
                File.WriteAllBytes(Path.Combine(src, "action_views", "T0001_E0_seq0001_pre_action.json"), avRaw);

                string manifestJson = useManifestIdOnly
                    ? $"{{\"RunId\":\"run_src\",\"Id\":\"{hexId}\",\"Status\":\"Completed\",\"TotalTurnsCompleted\":1,\"TotalCommandsExecuted\":1,\"TotalLlmCalls\":1,\"TotalToolCalls\":1,\"FirstRecordedTurn\":1,\"LastRecordedTurn\":1,\"GameId\":\"g1\",\"LastLoadId\":\"l1\"}}\n"
                    : "{\"RunId\":\"run_src\",\"Status\":\"Completed\",\"TotalTurnsCompleted\":1,\"TotalCommandsExecuted\":1,\"TotalLlmCalls\":1,\"TotalToolCalls\":1,\"FirstRecordedTurn\":1,\"LastRecordedTurn\":1,\"GameId\":\"g1\",\"LastLoadId\":\"l1\"}\n";
                string refJson = useManifestIdOnly
                    ? "{\"Players\":[0],\"Turn\":1,\"StopTurn\":2,\"GameId\":\"g1\",\"LoadId\":\"l1\",\"RequireManualBattles\":true,\"FingerprintVersion\":14,\"SandboxFrame\":10,\"Verified\":true}\n"
                    : $"{{\"Id\":\"{hexId}\",\"Players\":[0],\"Turn\":1,\"StopTurn\":2,\"GameId\":\"g1\",\"LoadId\":\"l1\",\"RequireManualBattles\":true,\"FingerprintVersion\":14,\"SandboxFrame\":10,\"Verified\":true}}\n";

                File.WriteAllText(Path.Combine(src, "match_manifest.json"), manifestJson, Utf8NoBom);
                File.WriteAllText(Path.Combine(src, "scenario_reference.json"), refJson, Utf8NoBom);
                File.WriteAllText(Path.Combine(src, "action_view_index.jsonl"), $"{{\"Seq\":1,\"Turn\":1,\"Seat\":0,\"SandboxFrame\":10,\"Stage\":\"pre_action\",\"Bytes\":{avRaw.Length},\"Sha256\":\"{avSha}\",\"RelativePath\":\"action_views/T0001_E0_seq0001_pre_action.json\",\"Deduplicated\":false}}\n", Utf8NoBom);
                foreach (string ledger in new[] { "action_audit.jsonl", "tool_calls.jsonl", "llm_calls.jsonl", "turn_metrics.jsonl" })
                    File.WriteAllText(Path.Combine(src, ledger), "{\"Turn\":1,\"EmpireIndex\":0}\n", Utf8NoBom);

                byte[] viewRaw = Utf8NoBom.GetBytes("{\"Meta\":{\"GameId\":\"g1\",\"LoadId\":\"l1\",\"Turn\":1,\"EmpireIndex\":0,\"SandboxFrame\":10}}\n");
                using (var gzOut = new FileStream(Path.Combine(src, "turns", "turn_0001", "empire_0", "human_view.json.gz"), FileMode.Create, FileAccess.Write))
                using (var gz = new GZipStream(gzOut, CompressionLevel.Fastest))
                    gz.Write(viewRaw, 0, viewRaw.Length);

                byte[] opRaw = Utf8NoBom.GetBytes($"{{\"Schema\":2,\"PreparationId\":\"{hexId}\",\"ConditionsMet\":true,\"Failures\":[],\"GameId\":\"g1\",\"LoadId\":\"l1\",\"Turn\":1,\"FingerprintVersion\":14,\"StartFrame\":10,\"EndFrame\":10,\"Plan\":{{\"TargetTurn\":1,\"Players\":{{\"Seats\":[0],\"Turns\":1,\"ManualBattles\":true}}}},\"Seats\":[{{\"Seat\":0,\"Turn\":1,\"IsAlive\":true}}]}}\n");
                string opSha = Convert.ToHexString(SHA256.HashData(opRaw));
                File.WriteAllBytes(Path.Combine(opDir, "plan." + hexId + ".operator.json"), opRaw);

                var (rc, output, err) = RunDotnet(sbDll, "archive-run", src, dstParent, "--name", "run_ok");
                Assert(rc == 0, "archive-run failed: " + output + " " + err);
                using var res = JsonDocument.Parse(output);
                JsonElement r = res.RootElement;
                string opDst = r.GetProperty("OperatorReportPath").GetString() ?? string.Empty;
                string gotSha = r.GetProperty("OperatorReportSha256").GetString() ?? string.Empty;
                Assert(r.GetProperty("Ok").GetBoolean() &&
                       r.GetProperty("Files").GetInt32() == 9 &&
                       !string.IsNullOrEmpty(opDst) && File.Exists(opDst) &&
                       string.Equals(gotSha, opSha, StringComparison.Ordinal) &&
                       File.Exists(opDst + ".sha256") &&
                       File.ReadAllText(opDst + ".sha256", Utf8NoBom).StartsWith(opSha + "  ", StringComparison.Ordinal),
                    "F05 live auto-discovery mismatch (manifestOnly=" + useManifestIdOnly + "): " + output);

                var (vrc, vout, verr) = RunDotnet(sbDll, "verify-archive", src, r.GetProperty("FinalPath").GetString() ?? string.Empty);
                Assert(vrc == 0 && vout.Contains("\"Equal\":true", StringComparison.Ordinal),
                    "verify-archive must stay 1:1 after F05 copy: " + vout + " " + verr);
            });
        }

        private static (int Rc, string Out, string Err) RunDotnet(string dll, params string[] args)
        {
            var psi = new ProcessStartInfo("dotnet")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                StandardOutputEncoding = Utf8NoBom,
                StandardErrorEncoding = Utf8NoBom
            };
            psi.ArgumentList.Add(dll);
            foreach (string a in args) psi.ArgumentList.Add(a);
            using Process? p = Process.Start(psi);
            Assert(p != null, "Failed to launch dotnet.");
            var o = p!.StandardOutput.ReadToEndAsync();
            var e = p.StandardError.ReadToEndAsync();
            Assert(p.WaitForExit(30000), "ScenarioBank timed out.");
            return (p.ExitCode, o.GetAwaiter().GetResult(), e.GetAwaiter().GetResult());
        }

        private static string? FindScenarioBankDll(string root)
        {
            foreach (string cfg in new[] { "Release", "Debug" })
            {
                string p = Path.Combine(root, "tools", "ScenarioBank", "bin", cfg, "net8.0", "HumankindArena.ScenarioBank.dll");
                if (File.Exists(p)) return p;
            }
            return null;
        }

        private static void WithTempDir(Action<string> body)
        {
            string d = Path.Combine(Path.GetTempPath(), "sr29_up_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            try { body(d); }
            finally { if (Directory.Exists(d)) Directory.Delete(d, true); }
        }

        private static string ReadClean(string path, int maxLines)
        {
            Assert(File.Exists(path), "Missing: " + path);
            byte[] raw = File.ReadAllBytes(path);
            Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), "BOM in " + path);
            Assert(!raw.Contains((byte)'\r'), "CR in " + path);
            string t = Utf8NoBom.GetString(raw);
            int lines = t.Length == 0 ? 0 : t.Count(c => c == '\n') + (t.EndsWith('\n') ? 0 : 1);
            Assert(lines <= maxLines, path + " > " + maxLines + " lines (" + lines + ").");
            Assert(!t.Contains("sk-" + "st-", StringComparison.Ordinal), "Secret in " + path);
            return t;
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new InvalidOperationException("SR29-UP assertion failed: " + msg);
        }

        private static string FindRepoRoot()
        {
            foreach (string st in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
            {
                string? c = st;
                while (!string.IsNullOrEmpty(c))
                {
                    if (File.Exists(Path.Combine(c, "HumankindLLMArena.sln"))) return c;
                    c = Path.GetDirectoryName(c);
                }
            }
            throw new DirectoryNotFoundException("No HumankindLLMArena.sln.");
        }
    }
}
