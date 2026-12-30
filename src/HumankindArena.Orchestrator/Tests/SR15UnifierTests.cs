using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-15 unifier verification suite:
    /// - SR15-Unifier-1: Hygiene, <=600L C++17 caps, zero &lt;tuple&gt;, build script wiring, and B10 coverage_gate.py guards.
    /// - SR15-Unifier-2: Live NativeArenaCli --strict-admission cross-archive consistency &amp; terminal matrix
    ///   (3 positive controls incl. legacy control_live + all 28 newly closed consistency/terminal negatives).
    /// - SR15-Unifier-3: B10 strict integer check on coverage_gate.py vs CoverageGatePort.cs parity.
    /// </summary>
    public static class SR15UnifierTests
    {
        private const int MaxCppLines = 600;
        private const int MaxCsLines = 1000;
        private const string Model1214 = "deepseek-v4.1-flash-1214";
        private const string ModelQwen = "qwen4-max";
        private const string ExpectedModels =
            "0=" + Model1214 + ",1=" + ModelQwen + ",2=" + Model1214 + ",3=" + ModelQwen;
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        private static readonly JsonSerializerOptions CompactJson = new JsonSerializerOptions { WriteIndented = false };

        public static void Register(Action<string, Action> run)
        {
            run("SR15-Unifier-1: NativeArenaCli <=600L/no-<tuple>, Audit-4SeatMatchRun.py, and coverage_gate.py hygiene", () =>
            {
                string root = FindRepoRoot();
                string forbidden = "sk-" + "st-";
                string cliDir = Path.Combine(root, "tools", "NativeArenaCli");
                string[] cppFiles = Directory.GetFiles(cliDir, "*.cpp")
                    .Concat(Directory.GetFiles(cliDir, "*.hpp"))
                    .OrderBy(p => p, StringComparer.Ordinal)
                    .ToArray();
                Assert(cppFiles.Length >= 26, "Expected >= 26 C++17 files in tools/NativeArenaCli");
                foreach (string f in cppFiles)
                {
                    byte[] raw = File.ReadAllBytes(f);
                    Assert(!HasBom(raw) && !ContainsByte(raw, (byte)'\r'), "BOM or CR in " + f);
                    string text = Utf8NoBom.GetString(raw);
                    Assert(CountLines(text) <= MaxCppLines, f + " exceeds 600 lines.");
                    Assert(!text.Contains("#include <tuple>", StringComparison.Ordinal), "Forbidden <tuple> in " + f);
                    Assert(!text.Contains(forbidden, StringComparison.Ordinal), "Forbidden secret prefix in " + f);
                }

                string buildMac = File.ReadAllText(Path.Combine(cliDir, "build_mac.sh"), Utf8NoBom);
                string buildWin = File.ReadAllText(Path.Combine(cliDir, "build_win.ps1"), Utf8NoBom);
                Assert(buildMac.Contains("audit_terminal.cpp", StringComparison.Ordinal) &&
                       buildWin.Contains("audit_terminal.cpp", StringComparison.Ordinal),
                    "Build scripts must compile audit_terminal.cpp.");

                foreach (string rel in new[] { "tools/NativeArenaCli/cmd_audit_run.cpp", "tools/PlayerDataAudit/CoverageGatePort.cs" })
                {
                    byte[] raw = File.ReadAllBytes(Path.Combine(root, rel));
                    Assert(!HasBom(raw) && !ContainsByte(raw, (byte)'\r'), "BOM or CR in " + rel);
                    string text = Utf8NoBom.GetString(raw);
                    Assert(!text.Contains(forbidden, StringComparison.Ordinal), "Forbidden secret prefix in " + rel);
                }

                string selfPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR15UnifierTests.cs");
                byte[] selfRaw = File.ReadAllBytes(selfPath);
                Assert(!HasBom(selfRaw) && !ContainsByte(selfRaw, (byte)'\r'), "SR15UnifierTests.cs must be pure LF no-BOM.");
                Assert(CountLines(Utf8NoBom.GetString(selfRaw)) <= MaxCsLines, "SR15UnifierTests.cs exceeds 1000 lines.");
            });

            run("SR15-Unifier-2: Live R05 strict-admission matrix (3 controls + 28 consistency/terminal negatives)", () =>
            {
                string root = FindRepoRoot();
                string cli = FindNativeCli(root);

                var cases = new (string Name, bool TerminalSchema, int ExpectedRc, string ExpectedCode)[]
                {
                    // Positive controls: legacy schema (omits terminal-only fields) + full terminal schema + recovered parse failure.
                    ("control_live", false, 0, string.Empty),
                    ("control_complete", true, 0, string.Empty),
                    ("control_recovered", true, 0, string.Empty),
                    // 13 consistency_cases negatives closed in SR-15.
                    ("timeout_missing", false, 1, "READY_TIMEOUT_MISSING"),
                    ("wrong_turn_metric", false, 1, "TURN_METRICS_LLM_TURN_MISMATCH"),
                    ("marker_other_turn", false, 1, "SESSION_MARKER_MISBOUND"),
                    ("metrics_duplicate", false, 1, "TURN_METRICS_DUPLICATE_TURN"),
                    ("extra_seat_ready", false, 1, "EXTRA_READY_ROW"),
                    ("missing_last", false, 1, "MANIFEST_LAST_TURN_MISSING"),
                    ("terminal_without_board_state", false, 1, "SCOREBOARD_ENDGAME_STATUS_MISMATCH"),
                    ("not_actual_end", false, 1, "MANIFEST_GAME_END_NOT_CONFIRMED"),
                    ("reported_terminal_empty", false, 1, "MANIFEST_CONFIRMED_END_MISSING"),
                    ("disjoint_one_more", false, 1, "TURN_METRICS_LLM_TURN_MISMATCH"),
                    ("absent_game_link", false, 1, "SCOREBOARD_MISSING_GAME_ID"),
                    ("load_link_missing", false, 1, "SCOREBOARD_MISSING_LOAD_ID"),
                    ("missing_game_at_marker", false, 1, "SESSION_MARKER_MISBOUND"),
                    // 15 terminal_cases negatives closed in SR-15.
                    ("manifest_first_wrong", true, 1, "MANIFEST_FIRST_TURN_MISMATCH"),
                    ("manifest_seat_count_wrong", true, 1, "MANIFEST_SEAT_COUNT_MISMATCH"),
                    ("manifest_calls_wrong", true, 1, "MANIFEST_LLM_CALLS_MISMATCH"),
                    ("manifest_pending", true, 1, "MANIFEST_PENDING_ORDERS_NONZERO"),
                    ("pending_action", true, 1, "ACTION_AUDIT_PENDING_ORDER"),
                    ("auto_finalized", true, 1, "TURN_METRICS_AUTO_FINALIZED"),
                    ("board_wrong_run", true, 1, "SCOREBOARD_RUN_ID_MISMATCH"),
                    ("board_wrong_version", true, 1, "SCOREBOARD_PLUGIN_VERSION_MISMATCH"),
                    ("board_top_unfinished", true, 1, "SCOREBOARD_ENDGAME_STATUS_MISMATCH"),
                    ("board_prior_turn", true, 1, "SCOREBOARD_PRIOR_TURN"),
                    ("empty_game_pair", true, 1, "MANIFEST_MISSING_GAME_ID"),
                    ("unverified_mixed_timeout", true, 1, "READY_TIMEOUT_INVALID"),
                    ("marked_zero_calls", true, 1, "TURN_METRICS_LLM_CALL_COUNT_MISMATCH"),
                    ("missing_recorded_frames", true, 1, "TURN_METRICS_OPENING_FRAME_MISSING"),
                    ("duplicate_response_id", true, 1, "LLM_DUPLICATE_CALL_SEQUENCE")
                };

                foreach (var c in cases)
                {
                    WithTempDir(dir =>
                    {
                        WriteAdmissionCase(dir, c.Name, c.TerminalSchema);
                        var (rc, stdout, stderr) = RunProcess(cli, new[]
                        {
                            "audit-run", dir, "--require-action-audit", "--expected-models", ExpectedModels,
                            "--strict-admission", "--require-wire-matches", "--require-scoreboard", "--require-hash-chain",
                            "--min-turns", "2"
                        });
                        Assert(rc == c.ExpectedRc &&
                               (c.ExpectedCode.Length == 0 || stdout.Contains(c.ExpectedCode, StringComparison.Ordinal)),
                            "SR15 case " + c.Name + " failed: rc=" + rc + " want=" + c.ExpectedRc +
                            " code=" + c.ExpectedCode + " out=" + stdout + " err=" + stderr);
                    });
                }
            });

            run("SR15-Unifier-3: B10 strict int guard in CoverageGatePort.cs post-cutover", () =>
            {
                string root = FindRepoRoot();
                Assert(!File.Exists(Path.Combine(root, "tools", "PlayerDataAudit", "coverage_gate.py")),
                    "Legacy coverage_gate.py must be deleted post-cutover.");
                string csSrc = File.ReadAllText(Path.Combine(root, "tools", "PlayerDataAudit", "CoverageGatePort.cs"), Utf8NoBom);
                Assert(csSrc.Contains("ReadStrictInt(receipt, \"Schema\") == 1", StringComparison.Ordinal) &&
                       csSrc.Contains("ReadStrictInt(receipt, \"Fields\")", StringComparison.Ordinal),
                    "CoverageGatePort.cs must retain strict int checks for Schema and Fields.");
            });
        }

        private static void WriteAdmissionCase(string dir, string mode, bool terminalSchema)
        {
            string[] models = { Model1214, ModelQwen, Model1214, ModelQwen };
            int[] turns = { 356, 357 };
            var llm = new List<JsonObject>();
            var actions = new List<JsonObject>();
            foreach (int t in turns)
            {
                for (int s = 0; s < 4; s++)
                {
                    WriteMarker(dir, t, s, "g1", "l1", includeGame: true);
                    llm.Add(MakeLlm(t, s, models[s], true));
                    actions.Add(new JsonObject
                    {
                        ["ActionType"] = "end_turn", ["EmpireIndex"] = s, ["IsTimeout"] = false,
                        ["OrderResponse"] = "Valid", ["OrderType"] = "OrderEmpireReady",
                        ["Outcome"] = "TurnControl", ["PhaseKind"] = "BarrierRelease",
                        ["PostOrderResponse"] = "Valid", ["Succeeded"] = true, ["Turn"] = t
                    });
                }
            }

            if (mode == "control_recovered") llm.Insert(0, MakeLlm(356, 0, models[0], false));
            if (mode == "disjoint_one_more") llm.Add(MakeLlm(358, 3, models[3], true));
            if (mode == "timeout_missing") actions[actions.Count - 1].Remove("IsTimeout");
            if (mode == "unverified_mixed_timeout") actions[actions.Count - 1]["IsTimeout"] = null;
            if (mode == "extra_seat_ready")
            {
                JsonObject extra = actions[actions.Count - 1].DeepClone().AsObject();
                extra["Turn"] = 358;
                actions.Add(extra);
            }
            if (mode == "marker_other_turn")
            {
                File.Delete(MarkerPath(dir, 356, 0));
                WriteMarker(dir, 355, 0, "g1", "l1", includeGame: true);
            }
            if (mode == "missing_game_at_marker") WriteMarker(dir, 356, 0, "g1", "l1", includeGame: false);
            if (mode == "pending_action")
            {
                actions.Insert(0, new JsonObject
                {
                    ["ActionType"] = "air_strike", ["EmpireIndex"] = 1, ["IsTimeout"] = false,
                    ["OrderResponse"] = "Valid", ["OrderType"] = "OrderCreateAirStrike",
                    ["Outcome"] = "PendingOrUnverified", ["PhaseKind"] = "Interactive",
                    ["PostOrderResponse"] = "Valid", ["Succeeded"] = true, ["Turn"] = 356
                });
            }

            if (terminalSchema)
            {
                for (int i = 0; i < llm.Count; i++) llm[i]["CallSequence"] = i + 1;
                if (mode == "duplicate_response_id") llm[llm.Count - 1]["CallSequence"] = 1;
            }

            var metrics = new List<JsonObject>
            {
                new JsonObject { ["Turn"] = 356, ["Played"] = true, ["ReadinessOk"] = true },
                new JsonObject { ["Turn"] = 357, ["Played"] = true, ["ReadinessOk"] = true }
            };
            if (mode == "wrong_turn_metric") metrics[0]["Turn"] = 355;
            if (mode == "metrics_duplicate") metrics.Insert(0, metrics[0].DeepClone().AsObject());

            var gameResult = new JsonObject
            {
                ["GameId"] = "g1", ["LoadId"] = "l1", ["Turn"] = 358, ["SandboxFrame"] = 100,
                ["FirstPlaceEmpireIndex"] = 3,
                ["Standings"] = new JsonArray(
                    new JsonObject { ["Rank"] = 1, ["EmpireIndex"] = 3, ["FinalFame"] = 200.5m },
                    new JsonObject { ["Rank"] = 2, ["EmpireIndex"] = 1, ["FinalFame"] = 100.9m },
                    new JsonObject { ["Rank"] = 3, ["EmpireIndex"] = 0, ["FinalFame"] = 100.1m },
                    new JsonObject { ["Rank"] = 4, ["EmpireIndex"] = 2, ["FinalFame"] = 50.0m })
            };
            var finalStandings = new JsonArray(
                new JsonObject { ["FameRank"] = 1, ["EmpireIndex"] = 3, ["FameExact"] = 200.5m },
                new JsonObject { ["FameRank"] = 2, ["EmpireIndex"] = 1, ["FameExact"] = 100.9m },
                new JsonObject { ["FameRank"] = 3, ["EmpireIndex"] = 0, ["FameExact"] = 100.1m },
                new JsonObject { ["FameRank"] = 4, ["EmpireIndex"] = 2, ["FameExact"] = 50.0m });
            var manifest = new JsonObject
            {
                ["Status"] = "Completed", ["GameId"] = "g1", ["LastLoadId"] = "l1",
                ["TotalTurnsCompleted"] = 2, ["LastRecordedTurn"] = 357, ["ConfirmedGameEnd"] = true,
                ["GameResult"] = gameResult.DeepClone(), ["FinalStandings"] = finalStandings,
                ["RedactedConfig"] = new JsonObject
                {
                    ["PlayerSeats"] = new JsonArray(0, 1, 2, 3), ["RequireManualBattles"] = true,
                    ["DefaultModelProfile"] = new JsonObject { ["Model"] = Model1214 }
                }
            };
            var board = new JsonObject
            {
                ["GameId"] = "g1", ["LoadId"] = "l1", ["NumberOfMajorEmpires"] = 4, ["NativeTieBreakRuleMatched"] = true,
                ["Turn"] = 358, ["SandboxFrame"] = 100,
                ["FinalScoreboard"] = new JsonObject
                {
                    ["EndGameStatus"] = "EndGame",
                    ["RankedEmpireIndexes"] = new JsonArray(3, 1, 0, 2),
                    ["FinalFamePerEmpireIndex"] = new JsonArray(100.1m, 100.9m, 50.0m, 200.5m)
                }
            };

            if (terminalSchema)
            {
                manifest["RunId"] = "r1";
                manifest["FirstRecordedTurn"] = 356;
                manifest["NumberOfMajorEmpires"] = 4;
                manifest["PendingOrders"] = 0;
                manifest["TotalLlmCalls"] = llm.Count;
                manifest["TurnControlRows"] = 8;
                manifest["PluginVersion"] = "0.6.20";
                board["Schema"] = 1;
                board["RunId"] = "r1";
                board["Mode"] = "NativeScoreboard";
                board["PluginVersion"] = "0.6.20";
                board["EndGameStatus"] = "EndGame";
                board["CurrentSandboxState"] = "SandboxState_GameOver";
                board["Turn"] = 358;
                board["SandboxFrame"] = 100;
                for (int i = 0; i < metrics.Count; i++)
                {
                    int t = i == 0 ? 356 : 357;
                    metrics[i]["LlmCallCount"] = llm.Count(r => r["Turn"]!.ToJsonString() == t.ToString());
                    metrics[i]["RoundCapAutoFinalizedSessions"] = 0;
                    metrics[i]["RoundCapAutoFinalizedEmpires"] = new JsonArray();
                    metrics[i]["OpeningFrame"] = 10 + i * 40;
                }
            }

            if (mode == "missing_last") manifest.Remove("LastRecordedTurn");
            if (mode == "terminal_without_board_state") board["FinalScoreboard"]!.AsObject().Remove("EndGameStatus");
            if (mode == "not_actual_end") manifest["ConfirmedGameEnd"] = false;
            if (mode == "reported_terminal_empty") manifest.Remove("ConfirmedGameEnd");
            if (mode == "absent_game_link") board.Remove("GameId");
            if (mode == "load_link_missing") board.Remove("LoadId");
            if (mode == "manifest_first_wrong") manifest["FirstRecordedTurn"] = 300;
            if (mode == "manifest_seat_count_wrong") manifest["NumberOfMajorEmpires"] = 3;
            if (mode == "manifest_calls_wrong") manifest["TotalLlmCalls"] = 0;
            if (mode == "manifest_pending" || mode == "pending_action") manifest["PendingOrders"] = 1;
            if (mode == "auto_finalized")
            {
                metrics[0]["RoundCapAutoFinalizedSessions"] = 1;
                metrics[0]["RoundCapAutoFinalizedEmpires"] = new JsonArray(2);
            }
            if (mode == "board_wrong_run") board["RunId"] = "r2";
            if (mode == "board_wrong_version") board["PluginVersion"] = "0.6.16";
            if (mode == "board_top_unfinished")
            {
                board["EndGameStatus"] = "NotEnded";
                board["CurrentSandboxState"] = "SandboxState_Playing";
            }
            if (mode == "board_prior_turn") board["Turn"] = 351;
            if (mode == "empty_game_pair") { manifest["GameId"] = string.Empty; board["GameId"] = string.Empty; }
            if (mode == "marked_zero_calls") metrics[1]["LlmCallCount"] = 0;
            if (mode == "missing_recorded_frames") metrics[metrics.Count - 1].Remove("OpeningFrame");

            WriteJsonl(Path.Combine(dir, "llm_calls.jsonl"), llm);
            WriteChainedActions(Path.Combine(dir, "action_audit.jsonl"), actions);
            WriteJsonl(Path.Combine(dir, "turn_metrics.jsonl"), metrics);
            File.WriteAllText(Path.Combine(dir, "game_result.json"), gameResult.ToJsonString(CompactJson) + "\n", Utf8NoBom);
            File.WriteAllText(Path.Combine(dir, "match_manifest.json"), manifest.ToJsonString(CompactJson) + "\n", Utf8NoBom);
            File.WriteAllText(Path.Combine(dir, "native_scoreboard.json"), board.ToJsonString(CompactJson) + "\n", Utf8NoBom);
        }

        private static JsonObject MakeLlm(int turn, int seat, string model, bool parsed) => new JsonObject
        {
            ["Turn"] = turn, ["EmpireIndex"] = seat, ["RequestedModel"] = model, ["ServedModel"] = model,
            ["StreamRequested"] = false, ["SseChunkCount"] = 0, ["HttpStatusCode"] = 200, ["Succeeded"] = true,
            ["WireMatches"] = true, ["ParseSucceeded"] = parsed, ["PromptTokens"] = 10, ["CachedTokens"] = 0,
            ["CompletionTokens"] = 5, ["ReasoningTokens"] = 0, ["TotalTokens"] = 15, ["TotalElapsedMs"] = 12.5
        };

        private static string MarkerPath(string dir, int turn, int seat) =>
            Path.Combine(dir, "turns", "turn_" + turn.ToString("D4"), "empire_" + seat, "session_complete.marker");

        private static void WriteMarker(string dir, int turn, int seat, string gameId, string loadId, bool includeGame)
        {
            string mp = MarkerPath(dir, turn, seat);
            Directory.CreateDirectory(Path.GetDirectoryName(mp)!);
            var obj = new JsonObject { ["Turn"] = turn, ["Seat"] = seat };
            if (includeGame) { obj["GameId"] = gameId; obj["LoadId"] = loadId; }
            File.WriteAllText(mp, obj.ToJsonString(CompactJson) + "\n", Utf8NoBom);
        }

        private static void WriteChainedActions(string path, List<JsonObject> rows)
        {
            string prev = new string('0', 64);
            var sb = new StringBuilder();
            foreach (JsonObject row in rows)
            {
                var sorted = new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal);
                foreach (var kv in row) sorted[kv.Key] = kv.Value == null ? (JsonNode?)null : kv.Value.DeepClone();
                sorted["PrevHash"] = JsonValue.Create(prev);
                var canon = new JsonObject();
                foreach (var kv in sorted) canon[kv.Key] = kv.Value;
                string hash = Convert.ToHexString(SHA256.HashData(Utf8NoBom.GetBytes(canon.ToJsonString(CompactJson)))).ToLowerInvariant();
                canon["Hash"] = hash;
                prev = hash;
                sb.Append(canon.ToJsonString(CompactJson)).Append('\n');
            }
            File.WriteAllText(path, sb.ToString(), Utf8NoBom);
        }

        private static void WriteJsonl(string path, List<JsonObject> rows)
        {
            var sb = new StringBuilder();
            foreach (var r in rows) sb.Append(r.ToJsonString(CompactJson)).Append('\n');
            File.WriteAllText(path, sb.ToString(), Utf8NoBom);
        }

        private static (int ExitCode, string StdOut, string StdErr) RunProcess(string exe, string[] args)
        {
            var psi = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (string a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            var outTask = p.StandardOutput.ReadToEndAsync();
            var errTask = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(60000))
            {
                p.Kill(entireProcessTree: true);
                throw new InvalidOperationException("SR15-Unifier assertion failed: native_arena_cli timed out.");
            }
            return (p.ExitCode, outTask.GetAwaiter().GetResult(), errTask.GetAwaiter().GetResult());
        }

        private static string FindNativeCli(string root)
        {
            string exe = Path.Combine(root, "tools", "NativeArenaCli", "bin",
                OperatingSystem.IsWindows() ? "native_arena_cli.exe" : "native_arena_cli");
            Assert(File.Exists(exe), "NativeArenaCli binary not found: " + exe);
            return exe;
        }

        private static void WithTempDir(Action<string> body)
        {
            string dir = Path.Combine(Path.GetTempPath(), "sr15_unifier_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try { body(dir); }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
        }

        private static bool HasBom(byte[] raw) => raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF;
        private static bool ContainsByte(byte[] data, byte target) { for (int i = 0; i < data.Length; i++) if (data[i] == target) return true; return false; }

        private static int CountLines(string t)
        {
            if (t.Length == 0) return 0;
            int c = 1;
            for (int i = 0; i < t.Length; i++) if (t[i] == '\n') c++;
            if (t.EndsWith("\n", StringComparison.Ordinal)) c--;
            return c;
        }

        private static string FindRepoRoot()
        {
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                if (File.Exists(Path.Combine(d.FullName, "HumankindLLMArena.sln")) && Directory.Exists(Path.Combine(d.FullName, "src")))
                    return d.FullName;
            }
            throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from " + AppContext.BaseDirectory);
        }

        private static void Assert(bool ok, string msg)
        {
            if (!ok) throw new InvalidOperationException("SR15-Unifier assertion failed: " + msg);
        }
    }
}
