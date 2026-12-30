using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-31 unifier patch suite verifying F01 (audit_terminal_crosscheck 18 gaps),
    /// F18 (ArchivePort.OperatorReport full-schema Plan/Seats/FingerprintVersion/EndFrame checks),
    /// and ClassifyPort (read-only classify-admission strata JSON).
    /// </summary>
    public static class SR31UnifierPatchTests
    {
        private const int MaxCppLines = 600;
        private const int MaxCmdAuditLines = 560;
        private const int MaxPortLines = 500;
        private const int MaxTestLines = 240;
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        public static void Register(Action<string, Action> run)
        {
            run("SR31-UP-1: F01 C++17 audit_terminal_crosscheck hygiene, line caps, and build wiring", () =>
            {
                string root = FindRepoRoot();
                string cliDir = Path.Combine(root, "tools", "NativeArenaCli");
                foreach (string f in new[] { "audit_terminal_crosscheck.hpp", "audit_terminal_crosscheck.cpp", "cmd_self_test_crosscheck.hpp", "cmd_self_test_crosscheck.cpp" })
                {
                    string c = ReadClean(Path.Combine(cliDir, f), MaxCppLines);
                    Assert(!c.Contains("<tuple>", StringComparison.Ordinal) && !c.Contains("= " + "-1", StringComparison.Ordinal), f + " C++ hygiene.");
                }
                string cmdAudit = ReadClean(Path.Combine(cliDir, "cmd_audit_run.cpp"), MaxCmdAuditLines);
                string cmdSt = ReadClean(Path.Combine(cliDir, "cmd_self_test.cpp"), MaxCppLines);
                string sh = ReadClean(Path.Combine(cliDir, "build_mac.sh"), 120);
                string ps = ReadClean(Path.Combine(cliDir, "build_win.ps1"), 160);
                Assert(cmdAudit.Contains("audit_terminal_crosscheck(", StringComparison.Ordinal) &&
                       cmdSt.Contains("run_terminal_crosscheck_selftest(", StringComparison.Ordinal) &&
                       sh.Contains("audit_terminal_crosscheck.cpp", StringComparison.Ordinal) &&
                       sh.Contains("cmd_self_test_crosscheck.cpp", StringComparison.Ordinal) &&
                       ps.Contains("audit_terminal_crosscheck.cpp", StringComparison.Ordinal) &&
                       ps.Contains("cmd_self_test_crosscheck.cpp", StringComparison.Ordinal),
                    "Missing F01 crosscheck wiring.");

                string? cli = FindNativeCli(root);
                if (cli != null)
                {
                    var (rc, output, err) = RunExe(cli, "self-test");
                    Assert(rc == 0 && output.Contains("terminal-crosscheck intercepts all 18 F01 gaps", StringComparison.Ordinal),
                        "NativeArenaCli F01 self-test failed: " + output + " " + err);
                }
                ReadClean(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR31UnifierPatchTests.cs"), MaxTestLines);
            });

            run("SR31-UP-2: F18 ArchivePort.OperatorReport strict matrix and ClassifyPort classify-admission", () =>
            {
                string root = FindRepoRoot();
                string archOp = ReadClean(Path.Combine(root, "tools", "ScenarioBank", "Src", "ArchivePort.OperatorReport.cs"), MaxPortLines);
                string cls = ReadClean(Path.Combine(root, "tools", "ScenarioBank", "Src", "ClassifyPort.cs"), MaxPortLines);
                string prog = ReadClean(Path.Combine(root, "tools", "ScenarioBank", "Src", "Program.cs"), MaxPortLines);
                Assert(archOp.Contains("requireFullV2", StringComparison.Ordinal) &&
                       archOp.Contains("TargetTurn", StringComparison.Ordinal) &&
                       archOp.Contains("FingerprintVersion", StringComparison.Ordinal) &&
                       archOp.Contains("EndFrame", StringComparison.Ordinal) &&
                       cls.Contains("FullAutonomousFromT1", StringComparison.Ordinal) &&
                       cls.Contains("LateTakeoverTerminalValidated", StringComparison.Ordinal) &&
                       cls.Contains("TerminalWithUnverifiedOrders", StringComparison.Ordinal) &&
                       cls.Contains("MidGameEngineeringSegment", StringComparison.Ordinal) &&
                       cls.Contains("PausedOrInterrupted", StringComparison.Ordinal) &&
                       cls.Contains("AuditRejected", StringComparison.Ordinal) &&
                       prog.Contains("classify-admission", StringComparison.Ordinal),
                    "Missing F18 or ClassifyPort contracts.");

                string? sbDll = FindScenarioBankDll(root);
                if (sbDll == null) return;
                foreach (string mode in new[] { "exact", "reversed", "no_plan", "null_plan", "missing_players_object", "wrong_players_object", "omitted_seats", "scalar_seats", "null_seats", "empty_seats", "extra_dead", "missing_snapshot_only", "manual_conflict", "turn_count_conflict", "mismatched_plan_target", "fingerprint_version_conflict", "handoff_frame_conflict", "seat_capture_conflict" })
                    VerifyF18Case(sbDll, mode);

                WithTempDir(tmp =>
                {
                    File.WriteAllText(Path.Combine(tmp, "match_manifest.json"),
                        "{\"RunId\":\"r1\",\"Status\":\"PausedForPlayerInput\",\"ConfirmedGameEnd\":false,\"FirstRecordedTurn\":74,\"LastRecordedTurn\":74,\"RedactedConfig\":{\"PlayerSeats\":[0,1,2,3],\"DefaultModelProfile\":{\"Model\":\"deepseek-v4.1-flash-1214\"},\"EmpireModelOverrides\":{\"1\":{\"Model\":\"qwen4-max\"}}}}\n",
                        Utf8NoBom);
                    var (rc, output, err) = RunExe("dotnet", sbDll, "classify-admission", tmp, "--cli", Path.Combine(tmp, "missing_cli"));
                    Assert(rc == 1, "classify-admission paused exit expected 1, got " + rc + ": " + output + " " + err);
                    using var doc = JsonDocument.Parse(output);
                    JsonElement r = doc.RootElement;
                    Assert(r.GetProperty("Stratum").GetString() == "PausedOrInterrupted" &&
                           r.GetProperty("SeatModelPattern").GetString() == "DQDD" &&
                           r.GetProperty("NativePrePlayDetected").GetBoolean() &&
                           !r.GetProperty("StrictAuditPassed").GetBoolean() &&
                           !r.GetProperty("ConfirmedGameEnd").GetBoolean(),
                        "classify-admission payload mismatch: " + output);
                });
            });
        }

        private static void VerifyF18Case(string sbDll, string mode)
        {
            WithTempDir(tmp =>
            {
                string caseDir = Path.Combine(tmp, "source");
                string src = Path.Combine(caseDir, "run_src");
                string opDir = Path.Combine(caseDir, "operator_reports");
                string dst = Path.Combine(tmp, "published");
                string finalRun = Path.Combine(dst, "run_src");
                Directory.CreateDirectory(Path.Combine(src, "turns", "turn_0100", "empire_0"));
                Directory.CreateDirectory(Path.Combine(src, "turns", "turn_0100", "empire_1"));
                Directory.CreateDirectory(Path.Combine(src, "action_views"));
                Directory.CreateDirectory(opDir);
                Directory.CreateDirectory(dst);

                string rId = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
                string fp = new string('c', 64);
                byte[] av1 = Utf8NoBom.GetBytes("{\"Meta\":{\"GameId\":\"g\",\"LoadId\":\"l\",\"Turn\":100,\"EmpireIndex\":0,\"SandboxFrame\":311}}\n");
                string sha1 = Convert.ToHexString(SHA256.HashData(av1)).ToLowerInvariant();
                File.WriteAllBytes(Path.Combine(src, "action_views", "T0100_E0_seq0001_pre_action.json"), av1);

                var refObj = new JsonObject { ["Id"] = rId, ["Players"] = new JsonArray(0, 1), ["Turn"] = 100, ["StopTurn"] = 101, ["GameId"] = "g", ["LoadId"] = "l", ["Fingerprint"] = fp, ["FingerprintVersion"] = 14, ["SandboxFrame"] = 300, ["RequireManualBattles"] = true, ["Verified"] = true };
                var manObj = new JsonObject { ["RunId"] = "run_src", ["Status"] = "Completed", ["FirstRecordedTurn"] = 100, ["LastRecordedTurn"] = 100, ["TotalTurnsCompleted"] = 1, ["TotalCommandsExecuted"] = 1, ["TotalLlmCalls"] = 1, ["TotalToolCalls"] = 1, ["GameId"] = "g", ["LastLoadId"] = "l" };
                File.WriteAllText(Path.Combine(src, "scenario_reference.json"), refObj.ToJsonString() + "\n", Utf8NoBom);
                File.WriteAllText(Path.Combine(src, "match_manifest.json"), manObj.ToJsonString() + "\n", Utf8NoBom);
                File.WriteAllText(Path.Combine(src, "action_view_index.jsonl"), new JsonObject { ["Seq"] = 1, ["Turn"] = 100, ["Seat"] = 0, ["SandboxFrame"] = 311, ["Stage"] = "pre_action", ["Bytes"] = av1.Length, ["Sha256"] = sha1, ["RelativePath"] = "action_views/T0100_E0_seq0001_pre_action.json", ["Deduplicated"] = false }.ToJsonString() + "\n", Utf8NoBom);
                foreach (string l in new[] { "action_audit.jsonl", "tool_calls.jsonl", "llm_calls.jsonl" })
                    File.WriteAllText(Path.Combine(src, l), "{\"Turn\":100,\"EmpireIndex\":0}\n", Utf8NoBom);
                File.WriteAllText(Path.Combine(src, "turn_metrics.jsonl"), "{\"Turn\":100,\"Empires\":[{\"EmpireIndex\":0,\"IsAlive\":true},{\"EmpireIndex\":1,\"IsAlive\":true}],\"Following\":{\"Turn\":101,\"Empires\":[{\"EmpireIndex\":0,\"IsAlive\":true},{\"EmpireIndex\":1,\"IsAlive\":true}]}}\n", Utf8NoBom);
                for (int s = 0; s < 2; s++)
                {
                    using var gzOut = new FileStream(Path.Combine(src, "turns", "turn_0100", "empire_" + s, "human_view.json.gz"), FileMode.Create, FileAccess.Write);
                    using var gz = new GZipStream(gzOut, CompressionLevel.Fastest);
                    byte[] hv = Utf8NoBom.GetBytes($"{{\"Meta\":{{\"GameId\":\"g\",\"LoadId\":\"l\",\"Turn\":100,\"EmpireIndex\":{s},\"SandboxFrame\":300}}}}\n");
                    gz.Write(hv, 0, hv.Length);
                }

                var pl = new JsonObject { ["Seats"] = mode == "reversed" ? new JsonArray(1, 0) : new JsonArray(0, 1), ["Turns"] = mode == "turn_count_conflict" ? 5 : 1, ["ManualBattles"] = mode != "manual_conflict" };
                if (mode == "omitted_seats") pl.Remove("Seats");
                if (mode == "scalar_seats") pl["Seats"] = "0,1";
                if (mode == "null_seats") pl["Seats"] = null;
                if (mode == "empty_seats") pl["Seats"] = new JsonArray();
                var plan = new JsonObject { ["TargetTurn"] = mode == "mismatched_plan_target" ? 110 : 100, ["Players"] = pl };
                if (mode == "missing_players_object") plan.Remove("Players");
                if (mode == "wrong_players_object") plan["Players"] = new JsonArray(0, 1);
                var seats = new JsonArray(
                    new JsonObject { ["Seat"] = 0, ["Turn"] = 100, ["IsAlive"] = true },
                    new JsonObject { ["Seat"] = 1, ["Turn"] = mode == "seat_capture_conflict" ? 101 : 100, ["IsAlive"] = mode != "extra_dead" });
                if (mode == "missing_snapshot_only") seats.RemoveAt(1);
                var opObj = new JsonObject { ["Schema"] = 2, ["PreparationId"] = rId, ["ConditionsMet"] = true, ["Failures"] = new JsonArray(), ["GameId"] = "g", ["LoadId"] = "l", ["Fingerprint"] = fp, ["FingerprintVersion"] = mode == "fingerprint_version_conflict" ? 15 : 14, ["Turn"] = 100, ["StartFrame"] = 300, ["EndFrame"] = mode == "handoff_frame_conflict" ? 351 : 300, ["Plan"] = plan, ["Seats"] = seats };
                if (mode == "no_plan") opObj.Remove("Plan");
                if (mode == "null_plan") opObj["Plan"] = null;
                File.WriteAllText(Path.Combine(opDir, "plan." + rId + ".operator.json"), opObj.ToJsonString() + "\n", Utf8NoBom);

                var (rc, output, err) = RunExe("dotnet", sbDll, "archive-run", src, dst);
                if (mode is "exact" or "reversed")
                    Assert(rc == 0 && Directory.Exists(finalRun) && output.Contains("\"OperatorReportSha256\"", StringComparison.Ordinal), mode + " failed: " + output + " " + err);
                else
                    Assert(rc == 1 && !Directory.Exists(finalRun) && output.Contains("IdentityMismatch", StringComparison.Ordinal), mode + " must reject IdentityMismatch with no published dir: " + output);
            });
        }

        private static (int Rc, string Out, string Err) RunExe(string exe, params string[] args)
        {
            var psi = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = Utf8NoBom, StandardErrorEncoding = Utf8NoBom };
            foreach (string a in args) psi.ArgumentList.Add(a);
            using Process? p = Process.Start(psi);
            Assert(p != null, "Failed to launch " + exe);
            var o = p!.StandardOutput.ReadToEndAsync();
            var e = p.StandardError.ReadToEndAsync();
            Assert(p.WaitForExit(30000), exe + " timed out.");
            return (p.ExitCode, o.GetAwaiter().GetResult(), e.GetAwaiter().GetResult());
        }

        private static void WithTempDir(Action<string> body) { string d = Path.Combine(Path.GetTempPath(), "sr31_up_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(d); try { body(d); } finally { if (Directory.Exists(d)) Directory.Delete(d, true); } }
        private static string? FindNativeCli(string root) { string b = Path.Combine(root, "tools", "NativeArenaCli", "bin"); foreach (string n in new[] { "native_arena_cli.exe", "native_arena_cli" }) { string p = Path.Combine(b, n); if (File.Exists(p)) return p; } return null; }
        private static string? FindScenarioBankDll(string root) { foreach (string cfg in new[] { "Release", "Debug" }) { string p = Path.Combine(root, "tools", "ScenarioBank", "bin", cfg, "net8.0", "HumankindArena.ScenarioBank.dll"); if (File.Exists(p)) return p; } return null; }
        private static string ReadClean(string path, int maxLines) { Assert(File.Exists(path), "Missing: " + path); byte[] raw = File.ReadAllBytes(path); Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), "BOM in " + path); Assert(!raw.Contains((byte)'\r'), "CR in " + path); string t = Utf8NoBom.GetString(raw); int lines = t.Length == 0 ? 0 : t.Count(c => c == '\n') + (t.EndsWith('\n') ? 0 : 1); Assert(lines <= maxLines, path + " > " + maxLines + " lines (" + lines + ")."); Assert(!t.Contains("sk-" + "st-", StringComparison.Ordinal), "Secret in " + path); return t; }
        private static void Assert(bool cond, string msg) { if (!cond) throw new InvalidOperationException("SR31-UP assertion failed: " + msg); }
        private static string FindRepoRoot() { foreach (string st in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() }) { string? c = st; while (!string.IsNullOrEmpty(c)) { if (File.Exists(Path.Combine(c, "HumankindLLMArena.sln"))) return c; c = Path.GetDirectoryName(c); } } throw new DirectoryNotFoundException("No HumankindLLMArena.sln."); }
    }
}
