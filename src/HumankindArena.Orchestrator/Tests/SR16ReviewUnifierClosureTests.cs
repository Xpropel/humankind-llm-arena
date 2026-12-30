using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-16 Step 16.1b unifier closure suite for IndependentReview-SR15-20261221:
    /// - C02 [P0]: chronological per-(Seat,Turn,PhaseKind,SubPhaseIndex) parse recovery (C++17 + Python).
    /// - C03/C04/C07 [P0/P1]: 4-way terminal verification, InitialEndSignal, turn_metrics frame monotonicity,
    ///   ordinary action validity/turn bounds/ActionId uniqueness, manifest ledger recounts, and RedactedConfig checks.
    /// - C09 [P1]: BankPort.ArchiveInfo validates both entry.Length and CRC-32.
    /// - C10 [P1]: ArchitectureUnitTests.cs registers all SR16..SR25* and SR16 closure test suites (0 unregistered).
    /// </summary>
    public static class SR16ReviewUnifierClosureTests
    {
        private const string Model1214 = "deepseek-v4.1-flash-1214";
        private const string ModelQwen = "qwen4-max";
        private const string ExpectedModels = "0=" + Model1214 + ",1=" + ModelQwen + ",2=" + Model1214 + ",3=" + ModelQwen;
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        private static readonly JsonSerializerOptions CompactJson = new JsonSerializerOptions { WriteIndented = false };

        public static void Register(Action<string, Action> run)
        {
            run("SR16-RUC-1 (C02 P0): Chronological parse recovery wired in C++17 post-cutover (0 scripts/*.py)", () =>
            {
                string root = FindRepoRoot();
                string rHpp = ReadRel(root, "tools/NativeArenaCli/audit_readiness.hpp");
                string rCpp = ReadRel(root, "tools/NativeArenaCli/audit_readiness.cpp");

                Assert(rHpp.Contains("struct ParseRecoveryRow", StringComparison.Ordinal) &&
                       rCpp.Contains("STRICT_ADMISSION_UNRECOVERED_PARSE_FAILURE", StringComparison.Ordinal) &&
                       rCpp.Contains("evaluate_chronological_recovery", StringComparison.Ordinal),
                    "audit_readiness.{hpp,cpp} missing C02 chronological recovery.");
                Assert(CountLines(rHpp) <= 600 && CountLines(rCpp) <= 600,
                    "audit_readiness.{hpp,cpp} exceeded 600L cap.");
                Assert(!File.Exists(Path.Combine(root, "scripts", "Audit-4SeatMatchRun.py")),
                    "Legacy scripts/Audit-4SeatMatchRun.py must be deleted post-cutover.");
                Assert(Directory.GetFiles(Path.Combine(root, "scripts"), "*.py").Length == 0,
                    "scripts/*.py count must be 0 post-cutover.");
            });

            run("SR16-RUC-2 (C03/C04/C07): 4-way terminal, action/ledger, and RedactedConfig guards across all 4 entry points", () =>
            {
                string root = FindRepoRoot();
                string consCpp = ReadRel(root, "tools/NativeArenaCli/audit_consistency.cpp");
                string cmdCpp = ReadRel(root, "tools/NativeArenaCli/cmd_audit_run.cpp");
                string buildMac = ReadRel(root, "tools/NativeArenaCli/build_mac.sh");
                string buildWin = ReadRel(root, "tools/NativeArenaCli/build_win.ps1");
                string auditEv = ReadRel(root, "tools/ScenarioBank/Src/AuditPort.Evidence.cs");
                string ctrlPort = ReadRel(root, "tools/ScenarioBank/Src/ControlAuditPort.cs");

                Assert(buildMac.Contains("audit_consistency.cpp", StringComparison.Ordinal) &&
                       buildWin.Contains("audit_consistency.cpp", StringComparison.Ordinal) &&
                       cmdCpp.Contains("audit_sr16_consistency(", StringComparison.Ordinal),
                    "audit_consistency.cpp must be wired into builds and cmd_audit_run.cpp.");
                foreach (string token in new[]
                {
                    "GAME_RESULT_MISSING", "GAME_RESULT_WINNER_CONFLICT", "MANIFEST_FINAL_STANDINGS_MISMATCH",
                    "SCOREBOARD_INITIAL_END_SIGNAL_INVALID", "SCOREBOARD_FRAME_INVALID", "SCOREBOARD_TURN_INVALID",
                    "TURN_METRICS_OPENING_FRAME_NON_MONOTONIC", "TURN_METRICS_FOLLOWING_INVALID",
                    "ACTION_AUDIT_TURN_OUT_OF_RANGE", "ACTION_AUDIT_INVALID_APPLIED",
                    "ACTION_AUDIT_DUPLICATE_ACTION_ID", "MANIFEST_COMMANDS_TOTAL_MISMATCH",
                    "MANIFEST_PLAYER_SEATS_INVALID", "MANIFEST_MANUAL_BATTLES_DISABLED"
                })
                {
                    Assert(consCpp.Contains(token, StringComparison.Ordinal), "audit_consistency.cpp missing " + token);
                }
                Assert(auditEv.Contains("internal static bool VerifyTerminalExtras(", StringComparison.Ordinal) &&
                       auditEv.Contains("InitialEndSignal", StringComparison.Ordinal) &&
                       auditEv.Contains("FinalStandings", StringComparison.Ordinal) &&
                       ctrlPort.Contains("AuditPort.VerifyTerminalExtrasJson(", StringComparison.Ordinal),
                    "AuditPort.Evidence.cs and ControlAuditPort.cs must share VerifyTerminalExtras.");
            });

            run("SR16-RUC-3 (C09/C10): BankPort length+CRC-32 check and 0 unregistered SR*Tests in ArchitectureUnitTests.cs", () =>
            {
                string root = FindRepoRoot();
                string bank = ReadRel(root, "tools/ScenarioBank/Src/BankPort.cs");
                Assert(bank.Contains("totalRead != entry.Length || (crc ^ 0xFFFFFFFFu) != entry.Crc32", StringComparison.Ordinal),
                    "BankPort.ArchiveInfo must verify both uncompressed length and CRC-32.");

                string testsDir = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests");
                string arch = File.ReadAllText(Path.Combine(testsDir, "ArchitectureUnitTests.cs"), Utf8NoBom);
                var registered = new HashSet<string>(
                    Regex.Matches(arch, @"(\w+Tests)\.(?:Register|Run|RunAll)\(").Select(m => m.Groups[1].Value),
                    StringComparer.Ordinal);
                foreach (string file in Directory.GetFiles(testsDir, "SR*Tests.cs"))
                {
                    string text = File.ReadAllText(file, Utf8NoBom);
                    if (!text.Contains("public static void Register(Action<string, Action> run)", StringComparison.Ordinal))
                        continue;
                    string cls = Path.GetFileNameWithoutExtension(file);
                    Assert(registered.Contains(cls), "Unregistered SR suite in ArchitectureUnitTests.cs: " + cls);
                }
            });

            run("SR16-RUC-4: Live NativeArenaCli C02/C03/C04 smoke checks plus caps/LF/BOM/no-<tuple>/strict purity", () =>
            {
                string root = FindRepoRoot();
                string secret = "sk-" + "st-";
                var cppFiles = new[]
                {
                    "tools/NativeArenaCli/audit_readiness.hpp",
                    "tools/NativeArenaCli/audit_readiness.cpp",
                    "tools/NativeArenaCli/audit_consistency.hpp",
                    "tools/NativeArenaCli/audit_consistency.cpp",
                    "tools/NativeArenaCli/cmd_audit_run.cpp"
                };
                foreach (string rel in cppFiles)
                {
                    byte[] raw = File.ReadAllBytes(Path.Combine(root, rel));
                    Assert(!HasBom(raw) && !raw.Contains((byte)'\r'), "BOM/CR in " + rel);
                    string txt = Utf8NoBom.GetString(raw);
                    Assert(CountLines(txt) <= 600 && !txt.Contains("#include <tuple>", StringComparison.Ordinal) &&
                           !txt.Contains(secret, StringComparison.Ordinal), "C++ hygiene failed: " + rel);
                }
                foreach (var (rel, cap) in new[]
                {
                    ("tools/ScenarioBank/Src/AuditPort.Evidence.cs", 500),
                    ("tools/ScenarioBank/Src/ControlAuditPort.cs", 500),
                    ("tools/ScenarioBank/Src/BankPort.cs", 500),
                    ("src/HumankindArena.Orchestrator/Tests/SR16ReviewUnifierClosureTests.cs", 1000)
                })
                {
                    byte[] raw = File.ReadAllBytes(Path.Combine(root, rel));
                    Assert(!HasBom(raw) && !raw.Contains((byte)'\r'), "BOM/CR in " + rel);
                    string txt = Utf8NoBom.GetString(raw);
                    Assert(CountLines(txt) <= cap && !txt.Contains(secret, StringComparison.Ordinal), "C# hygiene failed: " + rel);
                }

                string cli = FindNativeCli(root);
                if (string.IsNullOrEmpty(cli)) return;
                var cases = new (string Mode, int Rc, string Code)[]
                {
                    ("control_recovered_end", 0, string.Empty),
                    ("final_parse_bad", 1, "STRICT_ADMISSION_UNRECOVERED_PARSE_FAILURE"),
                    ("both_result_copies_conflict_board", 1, "GAME_RESULT_WINNER_CONFLICT"),
                    ("manifest_standings_score", 1, "MANIFEST_FINAL_STANDINGS_MISMATCH"),
                    ("failed_marked_applied", 1, "ACTION_AUDIT_INVALID_APPLIED"),
                    ("first_order_after_last_played", 1, "ACTION_AUDIT_TURN_OUT_OF_RANGE")
                };
                foreach (var c in cases)
                {
                    string dir = Path.Combine(Path.GetTempPath(), "sr16_ruc_" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(dir);
                    try
                    {
                        WriteCase(dir, c.Mode);
                        var (rc, stdout, stderr) = RunProcess(cli, new[]
                        {
                            "audit-run", dir, "--require-action-audit", "--expected-models", ExpectedModels,
                            "--strict-admission", "--require-wire-matches", "--require-scoreboard", "--require-hash-chain",
                            "--min-turns", "2"
                        });
                        Assert(rc == c.Rc && (c.Code.Length == 0 || stdout.Contains(c.Code, StringComparison.Ordinal)),
                            "Case " + c.Mode + " failed: rc=" + rc + " out=" + stdout + " err=" + stderr);
                    }
                    finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
                }
            });
        }

        private static void WriteCase(string dir, string mode)
        {
            string[] models = { Model1214, ModelQwen, Model1214, ModelQwen };
            int[] turns = { 356, 357 };
            var llm = new List<JsonObject>();
            var actions = new List<JsonObject>();
            foreach (int t in turns)
            {
                for (int s = 0; s < 4; s++)
                {
                    string mDir = Path.Combine(dir, "turns", "turn_" + t.ToString("D4"), "empire_" + s);
                    Directory.CreateDirectory(mDir);
                    File.WriteAllText(Path.Combine(mDir, "session_complete.marker"),
                        new JsonObject { ["GameId"] = "g1", ["LoadId"] = "l1", ["Turn"] = t, ["Seat"] = s }.ToJsonString(CompactJson) + "\n", Utf8NoBom);
                    llm.Add(new JsonObject
                    {
                        ["Turn"] = t, ["EmpireIndex"] = s, ["RequestedModel"] = models[s], ["ServedModel"] = models[s],
                        ["StreamRequested"] = false, ["SseChunkCount"] = 0, ["HttpStatusCode"] = 200, ["Succeeded"] = true,
                        ["WireMatches"] = true, ["ParseSucceeded"] = true, ["Round"] = 1, ["PhaseKind"] = "Interactive", ["SubPhaseIndex"] = 1,
                        ["PromptTokens"] = 10, ["CachedTokens"] = 0, ["CompletionTokens"] = 5, ["ReasoningTokens"] = 0,
                        ["TotalTokens"] = 15, ["TotalElapsedMs"] = 12.5
                    });
                    actions.Add(new JsonObject
                    {
                        ["Turn"] = t, ["EmpireIndex"] = s, ["ActionType"] = "end_turn", ["OrderType"] = "OrderEmpireReady",
                        ["PhaseKind"] = "BarrierRelease", ["Succeeded"] = true, ["Outcome"] = "TurnControl",
                        ["OrderResponse"] = "Valid", ["PostOrderResponse"] = "Valid", ["IsTimeout"] = false,
                        ["ActionId"] = "end_" + s + "_" + t, ["ReceiptId"] = "r_" + s + "_" + t
                    });
                }
            }
            var badLast = llm[llm.Count - 1].DeepClone().AsObject();
            badLast["Round"] = 2; badLast["ParseSucceeded"] = false;
            if (mode == "control_recovered_end")
            {
                var okLast = llm[llm.Count - 1].DeepClone().AsObject(); okLast["Round"] = 3;
                llm.Add(badLast); llm.Add(okLast);
            }
            if (mode == "final_parse_bad") llm.Add(badLast);
            for (int i = 0; i < llm.Count; i++) llm[i]["CallSequence"] = i + 1;

            if (mode == "failed_marked_applied" || mode == "first_order_after_last_played")
            {
                var ord = new JsonObject
                {
                    ["Turn"] = mode == "first_order_after_last_played" ? 360 : 356, ["EmpireIndex"] = 1,
                    ["ActionType"] = "move_army", ["OrderType"] = "OrderGoTo", ["PhaseKind"] = "Interactive",
                    ["Succeeded"] = mode != "failed_marked_applied", ["Outcome"] = "Applied",
                    ["OrderResponse"] = mode == "failed_marked_applied" ? "Invalid" : "Valid",
                    ["PostOrderResponse"] = mode == "failed_marked_applied" ? "Invalid" : "Valid",
                    ["IsTimeout"] = false, ["ActionId"] = "go1", ["ReceiptId"] = "receipt1"
                };
                actions.Insert(0, ord);
            }
            WriteChained(Path.Combine(dir, "action_audit.jsonl"), actions);
            WriteJsonl(Path.Combine(dir, "llm_calls.jsonl"), llm);
            var metrics = new List<JsonObject>();
            for (int n = 0; n < turns.Length; n++)
            {
                int t = turns[n];
                metrics.Add(new JsonObject
                {
                    ["Turn"] = t, ["Played"] = true, ["ReadinessOk"] = true,
                    ["LlmCallCount"] = llm.Count(x => x["Turn"] is JsonValue tv && tv.TryGetValue<int>(out int ti) && ti == t),
                    ["RoundCapAutoFinalizedSessions"] = 0, ["RoundCapAutoFinalizedEmpires"] = new JsonArray(),
                    ["OpeningFrame"] = 10 + n * 40, ["Following"] = new JsonObject { ["Turn"] = t + 1, ["Frame"] = 50 + n * 40 }
                });
            }
            WriteJsonl(Path.Combine(dir, "turn_metrics.jsonl"), metrics);

            decimal[] scores = { 100.1m, 100.9m, 50.0m, 200.5m };
            int[] order = { 3, 1, 0, 2 };
            int winner = mode == "both_result_copies_conflict_board" ? 0 : 3;
            int[] rOrder = mode == "both_result_copies_conflict_board" ? new[] { 0, 1, 3, 2 } : order;
            decimal[] rScores = mode == "both_result_copies_conflict_board" ? new[] { 300.0m, 100.9m, 50.0m, 60.0m } : scores;
            var res = new JsonObject
            {
                ["GameId"] = "g1", ["LoadId"] = "l1", ["Turn"] = 358, ["SandboxFrame"] = 100,
                ["DefinitionName"] = "End", ["TriggeredConditionType"] = "MaxTurns", ["FirstPlaceEmpireIndex"] = winner,
                ["Standings"] = new JsonArray(rOrder.Select((k, idx) => (JsonNode)new JsonObject { ["Rank"] = idx + 1, ["EmpireIndex"] = k, ["FinalFame"] = rScores[k] }).ToArray())
            };
            var finalSt = new JsonArray(rOrder.Select((k, idx) => (JsonNode)new JsonObject { ["EmpireIndex"] = k, ["FameExact"] = rScores[k], ["FameRank"] = idx + 1 }).ToArray());
            if (mode == "manifest_standings_score") finalSt[0]!["FameExact"] = 99;
            var manifest = new JsonObject
            {
                ["Status"] = "Completed", ["GameId"] = "g1", ["LastLoadId"] = "l1", ["TotalTurnsCompleted"] = 2,
                ["FirstRecordedTurn"] = 356, ["LastRecordedTurn"] = 357, ["ConfirmedGameEnd"] = true, ["RunId"] = "r1",
                ["NumberOfMajorEmpires"] = 4, ["PendingOrders"] = 0, ["TotalLlmCalls"] = llm.Count, ["TurnControlRows"] = 8,
                ["PluginVersion"] = "0.6.20", ["GameResult"] = res.DeepClone(), ["FinalStandings"] = finalSt,
                ["AppliedOrders"] = actions.Count(a => a["Outcome"]!.GetValue<string>() == "Applied"),
                ["RejectedOrders"] = actions.Count(a => a["Outcome"]!.GetValue<string>() == "Rejected"),
                ["TotalCommandsExecuted"] = actions.Count,
                ["TotalCommandsSucceeded"] = actions.Count(a => a["Succeeded"] is JsonValue sv && sv.GetValueKind() == JsonValueKind.True),
                ["TotalCommandsFailed"] = actions.Count(a => a["Succeeded"] is not JsonValue fv || fv.GetValueKind() != JsonValueKind.True),
                ["RedactedConfig"] = new JsonObject
                {
                    ["DefaultModelProfile"] = new JsonObject { ["Model"] = Model1214 },
                    ["PlayerSeats"] = new JsonArray(0, 1, 2, 3), ["RequireManualBattles"] = true
                }
            };
            var board = new JsonObject
            {
                ["GameId"] = "g1", ["LoadId"] = "l1", ["NumberOfMajorEmpires"] = 4, ["NativeTieBreakRuleMatched"] = true,
                ["Schema"] = 1, ["RunId"] = "r1", ["Mode"] = "NativeScoreboard", ["PluginVersion"] = "0.6.20",
                ["EndGameStatus"] = "EndGame", ["CurrentSandboxState"] = "SandboxState_GameOver", ["Turn"] = 358, ["SandboxFrame"] = 100,
                ["InitialEndSignal"] = new JsonObject { ["Turn"] = 358, ["SandboxFrame"] = 96, ["EndGameStatus"] = "EndGame", ["CurrentSandboxState"] = "SandboxState_GameOver" },
                ["FinalScoreboard"] = new JsonObject
                {
                    ["EndGameStatus"] = "EndGame", ["DefinitionName"] = "End", ["TriggeredConditionType"] = "MaxTurns",
                    ["RankedEmpireIndexes"] = new JsonArray(order.Select(x => (JsonNode)x).ToArray()),
                    ["FinalFamePerEmpireIndex"] = new JsonArray(scores.Select(x => (JsonNode)x).ToArray())
                }
            };
            File.WriteAllText(Path.Combine(dir, "game_result.json"), res.ToJsonString(CompactJson) + "\n", Utf8NoBom);
            File.WriteAllText(Path.Combine(dir, "match_manifest.json"), manifest.ToJsonString(CompactJson) + "\n", Utf8NoBom);
            File.WriteAllText(Path.Combine(dir, "native_scoreboard.json"), board.ToJsonString(CompactJson) + "\n", Utf8NoBom);
        }

        private static void WriteChained(string path, List<JsonObject> rows)
        {
            string prev = new string('0', 64);
            var sb = new StringBuilder();
            foreach (var r in rows)
            {
                r["PrevHash"] = prev;
                string canon = CanonicalJson(r);
                prev = Convert.ToHexString(SHA256.HashData(Utf8NoBom.GetBytes(canon))).ToLowerInvariant();
                r["Hash"] = prev;
                sb.Append(r.ToJsonString(CompactJson)).Append('\n');
            }
            File.WriteAllText(path, sb.ToString(), Utf8NoBom);
        }

        private static string CanonicalJson(JsonNode? n) => n switch
        {
            null => "null",
            JsonObject o => "{" + string.Join(",", o.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => JsonSerializer.Serialize(k.Key) + ":" + CanonicalJson(k.Value))) + "}",
            JsonArray a => "[" + string.Join(",", a.Select(CanonicalJson)) + "]",
            _ => n.ToJsonString(CompactJson)
        };

        private static void WriteJsonl(string path, List<JsonObject> rows) =>
            File.WriteAllText(path, string.Join("\n", rows.Select(r => r.ToJsonString(CompactJson))) + "\n", Utf8NoBom);

        private static (int Code, string Out, string Err) RunProcess(string exe, string[] args)
        {
            var psi = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (string a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            var o = p.StandardOutput.ReadToEndAsync();
            var e = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(30000)) { p.Kill(entireProcessTree: true); throw new TimeoutException("native_arena_cli timed out"); }
            return (p.ExitCode, o.GetAwaiter().GetResult(), e.GetAwaiter().GetResult());
        }

        private static string FindNativeCli(string root)
        {
            string win = Path.Combine(root, "tools", "NativeArenaCli", "bin", "native_arena_cli.exe");
            if (File.Exists(win)) return win;
            string mac = Path.Combine(root, "tools", "NativeArenaCli", "bin", "native_arena_cli");
            return File.Exists(mac) ? mac : string.Empty;
        }

        private static string ReadRel(string root, string rel) => File.ReadAllText(Path.Combine(root, rel), Utf8NoBom);
        private static bool HasBom(byte[] b) => b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF;
        private static int CountLines(string s) => s.Length == 0 ? 0 : s.Split('\n').Length - (s.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
        private static string FindRepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
            {
                if (File.Exists(Path.Combine(dir, "HumankindLLMArena.sln"))) return dir;
                dir = Path.GetDirectoryName(dir) ?? string.Empty;
            }
            throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln");
        }
        private static void Assert(bool ok, string msg) { if (!ok) throw new InvalidOperationException("SR16-RUC assertion failed: " + msg); }
    }
}
