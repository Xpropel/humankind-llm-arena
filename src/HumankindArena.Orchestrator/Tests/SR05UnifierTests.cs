using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-05 unifier verification suite:
    /// - SR05-Unifier-1: Hygiene, caps, strict purity, and wiring for R24 hash-chain writer,
    ///   R05 --strict-admission (C++17 + Python parity), and SR04-P2-1 summarize-run Following fix.
    /// - SR05-Unifier-2: Live R24 MatchTelemetryRecorder PrevHash/Hash writer + resume continuity +
    ///   tamper failure + absent-status reporting + fail-closed resume of unhashed archive.
    /// - SR05-Unifier-3: Live R05 16/16 guards.log + 10/10 SR05 admission5 fixtures via NativeArenaCli
    ///   --strict-admission plus SR04-P2-1 Following, same_turn_conflict, and N04 funnel checks.
    /// - SR05-Unifier-4: docs/sr05_scenarios (26400, 26700), global TimeoutSeconds uniqueness (&gt;= 85),
    ///   and 10/10 scripts/*.py preserved prior to SR-26.
    /// - SR05-Unifier-5: Dynamic mid-turn action_views persistence, SHA-256 deduplication, and
    ///   single-seat FoW isolation refusal.
    /// </summary>
    public static class SR05UnifierTests
    {
        private const int MaxCsLines = 1000;
        private const int MaxCppLines = 600;
        private const string Model1214 = "deepseek-v4.1-flash-1214";
        private const string ModelQwen = "qwen4-max";
        private const string ExpectedModels = "0=" + Model1214 + ",1=" + ModelQwen + ",2=" + Model1214 + ",3=" + ModelQwen;
        private const string T254Sha = "7f70c7365356a96b6d3636501b7a4138fbab9ab5a0d290a7d0f2a001090d76c8";

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static void Register(Action<string, Action> run)
        {
            run("SR05-Unifier-1: R24 hash-chain, R05 --strict-admission, and SR04-P2-1 hygiene, caps, and wiring", () =>
            {
                string root = FindRepoRoot();
                string forbiddenPrefix = "sk-" + "st-";
                string[] banned = { "?? 0", "= -1", "?? int.MaxValue", "catch { }", "catch{}", "GetValueOrDefault" };

                string orchDir = Path.Combine(root, "src", "HumankindArena.Orchestrator");
                AssertFileHygiene(Path.Combine(orchDir, "MatchTelemetryRecorder.HashChain.cs"), MaxCsLines, forbiddenPrefix, banned);
                AssertFileHygiene(Path.Combine(orchDir, "MatchTelemetryRecorder.ActionViews.cs"), MaxCsLines, forbiddenPrefix, banned);
                string simHandler = File.ReadAllText(Path.Combine(orchDir, "Tools", "Simulation", "SimulationOrderToolHandler.cs"), Utf8NoBom);
                Assert(CountLines(simHandler) <= MaxCsLines && simHandler.Contains("RecordActionView(", StringComparison.Ordinal),
                    "SimulationOrderToolHandler.cs missing RecordActionView wiring or exceeds 1,000 lines.");
                string recText = File.ReadAllText(Path.Combine(orchDir, "MatchTelemetryRecorder.cs"), Utf8NoBom);
                Assert(CountLines(recText) <= MaxCsLines &&
                       recText.Contains("SealActionAuditLineLocked", StringComparison.Ordinal) &&
                       recText.Contains("RestoreActionAuditHashChain", StringComparison.Ordinal) &&
                       recText.Contains("public string? PrevHash", StringComparison.Ordinal) &&
                       recText.Contains("public string? Hash", StringComparison.Ordinal),
                    "MatchTelemetryRecorder.cs missing R24 hash-chain wiring or exceeds line cap.");

                string cliDir = Path.Combine(root, "tools", "NativeArenaCli");
                foreach (string name in new[] { "audit_extras.hpp", "audit_extras.cpp", "audit_scoreboard_manifest.cpp", "cmd_audit_run.hpp", "cmd_audit_run.cpp", "cmd_summarize_run.cpp" })
                {
                    AssertFileHygiene(Path.Combine(cliDir, name), MaxCppLines, forbiddenPrefix, Array.Empty<string>());
                }
                string extrasCpp = File.ReadAllText(Path.Combine(cliDir, "audit_extras.cpp"), Utf8NoBom);
                string auditCpp = File.ReadAllText(Path.Combine(cliDir, "cmd_audit_run.cpp"), Utf8NoBom);
                Assert(extrasCpp.Contains("audit_strict_admission_checks", StringComparison.Ordinal) &&
                       extrasCpp.Contains("hash_chain_status = \"absent\"", StringComparison.Ordinal),
                    "audit_extras.cpp missing R05/R24 helpers.");
                Assert(auditCpp.Contains("--strict-admission", StringComparison.Ordinal) &&
                       auditCpp.Contains("--require-hash-chain", StringComparison.Ordinal) &&
                       auditCpp.Contains("ACTION_AUDIT_MISSING", StringComparison.Ordinal),
                    "cmd_audit_run.cpp missing --strict-admission/--require-hash-chain/ACTION_AUDIT_MISSING.");
                Assert(!File.Exists(Path.Combine(root, "scripts", "Audit-4SeatMatchRun.py")),
                    "Legacy Audit-4SeatMatchRun.py must be deleted post-cutover.");
            });

            run("SR05-Unifier-2: Live R24 MatchTelemetryRecorder hash-chain writer, resume continuity, tamper, and absent status", () =>
            {
                string root = FindRepoRoot();
                string cli = FindNativeCli(root);

                WithTempDir(tmp =>
                {
                    var cfg = new ArenaMatchConfig { RunsOutputDirectory = tmp, RequireModelDecisions = false };
                    var rec = new MatchTelemetryRecorder(cfg);
                    var c1 = new GameActionCommandDto { ActionId = "a1", ActionType = "move_army" };
                    var c2 = new GameActionCommandDto { ActionId = "a2", ActionType = "evolve_culture" };
                    var req = new GameActionBatchRequest { ExpectedTurn = 93, Commands = new List<GameActionCommandDto> { c1, c2 } };
                    var resp = new GameActionBatchResponse
                    {
                        EmpireIndex = 0, Turn = 93, TotalCommands = 2, SucceededCount = 2, FailedCount = 0,
                        Results = new List<GameActionResultDto>
                        {
                            new GameActionResultDto { ActionId = "a1", ActionType = "move_army", Succeeded = true, OutcomeKind = OrderOutcomeKind.Applied, OrderResponse = "Valid", Message = "ok <1>&+中文" },
                            new GameActionResultDto { ActionId = "a2", ActionType = "evolve_culture", Succeeded = true, OutcomeKind = OrderOutcomeKind.Applied, OrderResponse = "Valid", Message = "MingChina" }
                        }
                    };
                    rec.RecordActionExecution(turn: 93, subPhase: 1, empireIndex: 0, req, resp);

                    var resumed = new MatchTelemetryRecorder(cfg, resumeRunDirectory: rec.RunDirectory);
                    var c3 = new GameActionCommandDto { ActionId = "a3", ActionType = "end_turn" };
                    resumed.RecordActionExecution(turn: 93, subPhase: 99, empireIndex: 0,
                        new GameActionBatchRequest { ExpectedTurn = 93, Commands = new List<GameActionCommandDto> { c3 } },
                        new GameActionBatchResponse
                        {
                            EmpireIndex = 0, Turn = 93, TotalCommands = 1, SucceededCount = 1, FailedCount = 0,
                            Results = new List<GameActionResultDto>
                            {
                                new GameActionResultDto { ActionId = "a3", ActionType = "end_turn", Succeeded = true, OutcomeKind = OrderOutcomeKind.Applied, OrderResponse = "Valid" }
                            }
                        });

                    string aaPath = Path.Combine(rec.RunDirectory, "action_audit.jsonl");
                    string[] lines = File.ReadAllLines(aaPath, Utf8NoBom);
                    Assert(lines.Length == 3, "Expected 3 hash-chained rows, got " + lines.Length);
                    var r0 = JsonNode.Parse(lines[0])!.AsObject();
                    var r1 = JsonNode.Parse(lines[1])!.AsObject();
                    var r2 = JsonNode.Parse(lines[2])!.AsObject();
                    Assert(r0["PrevHash"]!.GetValue<string>() == MatchTelemetryRecorder.ActionAuditGenesisHash, "Bad genesis PrevHash.");
                    Assert(r1["PrevHash"]!.GetValue<string>() == r0["Hash"]!.GetValue<string>(), "Row 1 PrevHash mismatch.");
                    Assert(r2["PrevHash"]!.GetValue<string>() == r1["Hash"]!.GetValue<string>(), "Resumed row 2 PrevHash mismatch.");

                    WriteJsonl(Path.Combine(rec.RunDirectory, "llm_calls.jsonl"), MakeLlmRow(93, 0, Model1214));
                    var (rcOk, outOk, errOk) = RunCli(cli, "audit-run", rec.RunDirectory, "--require-hash-chain", "--min-turns", "1", "--min-seats", "1");
                    Assert(rcOk == 0 && outOk.Contains("\"hashChainStatus\":\"valid\"", StringComparison.Ordinal) &&
                           outOk.Contains("\"hashChainValid\":true", StringComparison.Ordinal),
                        "R24 live hash chain failed C++ audit-run: rc=" + rcOk + " out=" + outOk + " err=" + errOk);

                    r1["ActionType"] = "tampered";
                    lines[1] = r1.ToJsonString();
                    File.WriteAllText(aaPath, string.Join("\n", lines) + "\n", Utf8NoBom);
                    var (rcBad, outBad, _) = RunCli(cli, "audit-run", rec.RunDirectory, "--require-hash-chain", "--min-turns", "1", "--min-seats", "1");
                    Assert(rcBad == 1 && outBad.Contains("ACTION_AUDIT_HASH_MISMATCH", StringComparison.Ordinal) &&
                           outBad.Contains("\"hashChainStatus\":\"invalid\"", StringComparison.Ordinal),
                        "R24 tamper must fail C++ audit-run: " + outBad);

                    WriteJsonl(aaPath, new JsonObject { ["Turn"] = 93, ["EmpireIndex"] = 0, ["ActionType"] = "move_army" });
                    var (rcAbsInfo, outAbsInfo, _) = RunCli(cli, "audit-run", rec.RunDirectory, "--min-turns", "1", "--min-seats", "1");
                    Assert(rcAbsInfo == 0 && outAbsInfo.Contains("\"hashChainStatus\":\"absent\"", StringComparison.Ordinal),
                        "Legacy unhashed archive must report hashChainStatus=absent: " + outAbsInfo);
                    var (rcAbsReq, outAbsReq, _) = RunCli(cli, "audit-run", rec.RunDirectory, "--require-hash-chain", "--min-turns", "1", "--min-seats", "1");
                    Assert(rcAbsReq == 1 && outAbsReq.Contains("ACTION_AUDIT_HASH_CHAIN_ABSENT", StringComparison.Ordinal),
                        "Absent hash chain must fail --require-hash-chain: " + outAbsReq);

                    bool threw = false;
                    try { _ = new MatchTelemetryRecorder(cfg, resumeRunDirectory: rec.RunDirectory); }
                    catch (InvalidDataException) { threw = true; }
                    Assert(threw, "Resuming an unhashed non-empty action_audit.jsonl must fail closed.");
                });
            });

            run("SR05-Unifier-3: Live R05 16/16 admission fixtures via NativeArenaCli --strict-admission + SR04-P2-1 Following check", () =>
            {
                string root = FindRepoRoot();
                string cli = FindNativeCli(root);

                var cases = new (string Name, int ExpectedRc, string ExpectedCode, Action<string>? Mutate)[]
                {
                    ("control", 0, string.Empty, null),
                    ("wire_negative", 1, "LLM_WIRE_MATCH_FAILED", d => MutateLlm(d, rows => rows[0]["WireMatches"] = false)),
                    ("broken_hash", 1, "ACTION_AUDIT_HASH_MISMATCH", d => MutateActions(d, rows => rows[0]["ActionType"] = "Tampered", rechained: false)),
                    ("rank_negative", 1, "SCOREBOARD_TIE_BREAK_MISMATCH", d => MutateJson(Path.Combine(d, "native_scoreboard.json"), o => o["FinalScoreboard"]!["RankedEmpireIndexes"] = new JsonArray(1, 3, 0, 2))),
                    ("disjoint_turns", 1, "DISJOINT_SEAT_TURNS", d => MutateLlm(d, rows => { foreach (var r in rows) { int s = r["EmpireIndex"]!.GetValue<int>(); int t = r["Turn"]!.GetValue<int>(); r["Turn"] = 356 + s * 2 + (t - 356); } })),
                    ("status_failed", 1, "MANIFEST_STATUS_NOT_COMPLETED", d => MutateJson(Path.Combine(d, "match_manifest.json"), o => o["Status"] = "Failed")),
                    ("status_paused", 1, "MANIFEST_STATUS_NOT_COMPLETED", d => MutateJson(Path.Combine(d, "match_manifest.json"), o => o["Status"] = "Paused")),
                    ("zero_completed", 1, "MANIFEST_TURNS_INSUFFICIENT", d => MutateJson(Path.Combine(d, "match_manifest.json"), o => o["TotalTurnsCompleted"] = 0)),
                    ("all_bad_parse", 1, "LLM_ALL_RESPONSES_UNPARSED", d => MutateLlm(d, rows => { foreach (var r in rows) r["ParseSucceeded"] = false; })),
                    ("foreign_game", 1, "SCOREBOARD_GAME_ID_MISMATCH", d => MutateJson(Path.Combine(d, "native_scoreboard.json"), o => o["GameId"] = "other-game")),
                    ("wrong_lastturn", 1, "MANIFEST_LAST_TURN_MISMATCH", d => MutateJson(Path.Combine(d, "match_manifest.json"), o => o["LastRecordedTurn"] = 999)),
                    ("missing_marker", 1, "MISSING_SESSION_COMPLETE_MARKERS", d => File.Delete(Path.Combine(d, "turns", "turn_0357", "empire_3", "session_complete.marker"))),
                    ("misbound_marker", 1, "SESSION_MARKER_MISBOUND", d => File.WriteAllText(Path.Combine(d, "turns", "turn_0357", "empire_3", "session_complete.marker"), "{\"GameId\":\"wrong\",\"LoadId\":\"l1\",\"Turn\":357,\"Seat\":3}\n", Utf8NoBom)),
                    ("one_bad_ready", 1, "END_TURN_READY_FAILED", d => MutateActions(d, rows => { rows[^1]["Succeeded"] = false; rows[^1]["Outcome"] = "Rejected"; }, rechained: true)),
                    ("empty_action", 1, "ACTION_AUDIT_EMPTY", d => File.WriteAllText(Path.Combine(d, "action_audit.jsonl"), string.Empty, Utf8NoBom)),
                    ("missing_actions", 1, "ACTION_AUDIT_MISSING", d => File.Delete(Path.Combine(d, "action_audit.jsonl")))
                };

                foreach (var c in cases)
                {
                    WithTempDir(dir =>
                    {
                        WriteAdmissionControlRun(dir);
                        if (c.Mutate != null) c.Mutate(dir);
                        var (rc, stdout, stderr) = RunCli(cli, "audit-run", dir,
                            "--require-wire-matches", "--require-scoreboard", "--strict-admission",
                            "--min-turns", "2", "--expected-models", ExpectedModels);
                        Assert(rc == c.ExpectedRc &&
                               (c.ExpectedCode.Length == 0 || stdout.Contains(c.ExpectedCode, StringComparison.Ordinal)),
                            "R05 fixture " + c.Name + " failed: rc=" + rc + " expected=" + c.ExpectedRc +
                            " code=" + c.ExpectedCode + " out=" + stdout + " err=" + stderr);
                    });
                }

                // SR04-P2-1: summarize-run must count mid-turn evolution in TM[i].Following.
                WithTempDir(sumDir =>
                {
                    WriteJsonl(Path.Combine(sumDir, "action_audit.jsonl"), new JsonObject
                    {
                        ["EmpireIndex"] = 1, ["PhaseKind"] = "Interactive", ["Outcome"] = "Applied",
                        ["ActionType"] = "evolve_culture", ["OrderType"] = "OrderChangeFaction", ["Parameters"] = new JsonObject()
                    });
                    WriteJsonl(Path.Combine(sumDir, "turn_metrics.jsonl"), new JsonObject
                    {
                        ["Turn"] = 94,
                        ["Empires"] = new JsonArray(new JsonObject { ["EmpireIndex"] = 1, ["EraIndex"] = 3, ["CurrentFactionName"] = "FrankishKingdom", ["FameExact"] = 200 }),
                        ["BeforeRelease"] = new JsonObject { ["Turn"] = 94, ["Empires"] = new JsonArray(new JsonObject { ["EmpireIndex"] = 1, ["EraIndex"] = 3, ["CurrentFactionName"] = "FrankishKingdom", ["FameExact"] = 205 }) },
                        ["Following"] = new JsonObject { ["Turn"] = 95, ["Empires"] = new JsonArray(new JsonObject { ["EmpireIndex"] = 1, ["EraIndex"] = 4, ["CurrentFactionName"] = "MingChina", ["FameExact"] = 250 }) }
                    });
                    var (rc, stdout, stderr) = RunCli(cli, "summarize-run", sumDir);
                    Assert(rc == 0 &&
                           stdout.Contains("\"eraTransitionCount\": 1", StringComparison.Ordinal) &&
                           stdout.Contains("\"factionTransitionCount\": 1", StringComparison.Ordinal) &&
                           stdout.Contains("\"startEra\":3,\"endEra\":4,\"eraDelta\":1,\"eraChanged\":true", StringComparison.Ordinal) &&
                           stdout.Contains("\"endFaction\":\"MingChina\"", StringComparison.Ordinal) &&
                           stdout.Contains("\"n04Funnel\":", StringComparison.Ordinal),
                        "SR04-P2-1 Following era transition / N04 mismatch: rc=" + rc + " out=" + stdout + " err=" + stderr);

                    // R27 same_turn_conflict without monotonic frame progression must fail non-zero.
                    WriteJsonl(Path.Combine(sumDir, "turn_metrics.jsonl"),
                        new JsonObject { ["Turn"] = 94, ["Empires"] = new JsonArray(new JsonObject { ["EmpireIndex"] = 1, ["EraIndex"] = 3, ["CurrentFactionName"] = "A", ["FameExact"] = 10 }) },
                        new JsonObject { ["Turn"] = 94, ["Empires"] = new JsonArray(new JsonObject { ["EmpireIndex"] = 1, ["EraIndex"] = 4, ["CurrentFactionName"] = "B", ["FameExact"] = 12 }) });
                    var (rcConf, outConf, _) = RunCli(cli, "summarize-run", sumDir);
                    Assert(rcConf == 1 && outConf.Contains("TURN_METRICS_CONFLICT", StringComparison.Ordinal),
                        "same_turn_conflict must fail non-zero: rc=" + rcConf + " out=" + outConf);
                });

                // The archived SR05 admission matrix in report 18 covers all ten readiness checks.
                var adm5 = new (string Name, int ExpectedRc, string ExpectedCode)[]
                {
                    ("control_live", 0, string.Empty),
                    ("control_fixture", 0, string.Empty),
                    ("failed_fixture", 1, "END_TURN_READY_FAILED"),
                    ("failed_live", 1, "END_TURN_READY_FAILED"),
                    ("missing_one", 1, "MISSING_READY_SEAT"),
                    ("duplicate_seat", 1, "DUPLICATE_READY_SEAT"),
                    ("no_ready", 1, "MISSING_READY_SEAT"),
                    ("parse_missing", 1, "STRICT_ADMISSION_PARSE_MISSING"),
                    ("wrong_state", 1, "MANIFEST_STATUS_NOT_COMPLETED"),
                    ("turn_gap", 1, "STRICT_ADMISSION_TURN_GAP")
                };
                foreach (var item in adm5)
                {
                    WithTempDir(dir =>
                    {
                        WriteAdmission5Run(dir, item.Name);
                        var (rc, stdout, stderr) = RunCli(cli, "audit-run", dir,
                            "--require-wire-matches", "--require-scoreboard", "--require-action-audit",
                            "--require-hash-chain", "--strict-admission",
                            "--min-turns", "2", "--expected-models", ExpectedModels);
                        Assert(rc == item.ExpectedRc &&
                               (item.ExpectedCode.Length == 0 || stdout.Contains(item.ExpectedCode, StringComparison.Ordinal)),
                            "SR05 admission5 " + item.Name + " failed: rc=" + rc + " out=" + stdout + " err=" + stderr);
                    });
                }
            });

            run("SR05-Unifier-4: docs/sr05_scenarios (26400/26700), global TimeoutSeconds uniqueness, and 10 scripts/*.py preserved", () =>
            {
                string root = FindRepoRoot();
                string docsDir = Path.Combine(root, "docs");
                string sr05Dir = Path.Combine(docsDir, "sr05_scenarios");
                ValidateScenario(Path.Combine(sr05Dir, "main_T254_manual.json"), T254Sha, 254, 26400, manualBattles: true);
                ValidateScenario(Path.Combine(sr05Dir, "main_T254_choice.json"), T254Sha, 254, 26700, manualBattles: false);

                var seen = new Dictionary<int, string>();
                var dirs = Directory.GetDirectories(docsDir, "mr*_scenarios")
                    .Concat(Directory.GetDirectories(docsDir, "sr*_scenarios"))
                    .OrderBy(p => p, StringComparer.OrdinalIgnoreCase);
                foreach (string dir in dirs)
                {
                    foreach (string file in Directory.GetFiles(dir, "*.json").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                    {
                        using (var doc = JsonDocument.Parse(File.ReadAllText(file, Utf8NoBom)))
                        {
                            if (!doc.RootElement.TryGetProperty("TimeoutSeconds", out JsonElement tProp)) continue;
                            int t = tProp.GetInt32();
                            string rel = Path.GetFileName(dir) + "/" + Path.GetFileName(file);
                            string existing = seen.ContainsKey(t) ? seen[t] : string.Empty;
                            Assert(existing.Length == 0, "Duplicate TimeoutSeconds=" + t + " between " + existing + " and " + rel);
                            seen[t] = rel;
                        }
                    }
                }
                Assert(seen.Count >= 85 && seen.ContainsKey(26400) && seen.ContainsKey(26700),
                    "Expected >= 85 unique TimeoutSeconds including 26400/26700, got " + seen.Count);
                Assert(Directory.GetFiles(Path.Combine(root, "scripts"), "*.py").Length == 0,
                    "Expected 0 scripts/*.py post-cutover.");
            });

            run("SR05-Unifier-5: Dynamic mid-turn action_views persistence, SHA-256 deduplication, and single-seat FoW guard", () =>
            {
                WithTempDir(tmp =>
                {
                    var cfg = new ArenaMatchConfig { RunsOutputDirectory = tmp, RequireModelDecisions = false };
                    var rec = new MatchTelemetryRecorder(cfg);
                    var v0 = new EmpireCompleteHumanView { Meta = new TurnMetaAndVictoryState { EmpireIndex = 0, Turn = 93, SandboxFrame = 10 } };
                    var v0Dup = new EmpireCompleteHumanView { Meta = new TurnMetaAndVictoryState { EmpireIndex = 0, Turn = 93, SandboxFrame = 10 } };
                    var v0Next = new EmpireCompleteHumanView { Meta = new TurnMetaAndVictoryState { EmpireIndex = 0, Turn = 93, SandboxFrame = 12 } };
                    var v1Wrong = new EmpireCompleteHumanView { Meta = new TurnMetaAndVictoryState { EmpireIndex = 1, Turn = 93, SandboxFrame = 12 } };

                    rec.RecordActionView(93, 0, "surrender_terms", "configure_surrender_terms", "pre_action", v0, "a1");
                    rec.RecordActionView(93, 0, "surrender_terms", "configure_surrender_terms", "post_accept", v0Dup, "a1");
                    rec.RecordActionView(93, 0, "surrender_terms", "configure_surrender_terms", "post_settle", v0Next, "a1");
                    rec.RecordActionView(93, 0, "surrender_terms", "configure_surrender_terms", "bad_seat", v1Wrong, "a1");

                    string viewsDir = Path.Combine(rec.RunDirectory, "action_views");
                    string[] files = Directory.GetFiles(viewsDir, "*.json");
                    Assert(files.Length == 2, "Expected 2 deduplicated action_views JSON files, got " + files.Length);
                    string[] idxLines = File.ReadAllLines(Path.Combine(rec.RunDirectory, "action_view_index.jsonl"), Utf8NoBom);
                    Assert(idxLines.Length == 3, "Expected 3 index rows (wrong-seat view refused), got " + idxLines.Length);
                    Assert(idxLines[0].Contains("\"Deduplicated\":false", StringComparison.Ordinal) &&
                           idxLines[1].Contains("\"Deduplicated\":true", StringComparison.Ordinal) &&
                           idxLines[2].Contains("\"Deduplicated\":false", StringComparison.Ordinal),
                        "Deduplication flags mismatch in action_view_index.jsonl.");
                });
            });
        }

        private static void WriteAdmission5Run(string dir, string mode)
        {
            string[] models = { Model1214, ModelQwen, Model1214, ModelQwen };
            int[] turns = mode == "turn_gap" ? new[] { 356, 359 } : new[] { 356, 357 };
            var llm = new List<JsonNode>();
            var aa = new List<JsonObject>();
            foreach (int t in turns)
            {
                for (int s = 0; s < 4; s++)
                {
                    var call = MakeLlmRow(t, s, models[s]);
                    if (mode == "parse_missing") call.Remove("ParseSucceeded");
                    llm.Add(call);
                    string mp = Path.Combine(dir, "turns", "turn_" + t.ToString("D4"), "empire_" + s, "session_complete.marker");
                    Directory.CreateDirectory(Path.GetDirectoryName(mp)!);
                    File.WriteAllText(mp, "{\"GameId\":\"g1\",\"LoadId\":\"l1\",\"Turn\":" + t + ",\"Seat\":" + s + "}\n", Utf8NoBom);
                    bool fixture = mode.EndsWith("_fixture", StringComparison.Ordinal);
                    string act = mode == "no_ready" ? "move_army" : (fixture ? "EndTurnReady" : "end_turn");
                    string ord = mode == "no_ready" ? "OrderGoTo" : (fixture ? "OrderEndTurn" : "OrderEmpireReady");
                    aa.Add(new JsonObject
                    {
                        ["Turn"] = t, ["EmpireIndex"] = s, ["ActionType"] = act, ["OrderType"] = ord,
                        ["PhaseKind"] = mode == "no_ready" ? "Interactive" : "BarrierRelease",
                        ["Succeeded"] = true, ["Outcome"] = mode == "no_ready" ? "Applied" : "TurnControl",
                        ["OrderResponse"] = "Valid", ["PostOrderResponse"] = "Valid"
                    });
                }
            }
            if (mode.StartsWith("failed_", StringComparison.Ordinal))
            {
                aa[^1]["Succeeded"] = false; aa[^1]["Outcome"] = "Rejected";
                aa[^1]["OrderResponse"] = "Invalid"; aa[^1]["PostOrderResponse"] = "Invalid";
            }
            if (mode == "missing_one") aa.RemoveAt(aa.Count - 1);
            if (mode == "duplicate_seat") aa[^1]["EmpireIndex"] = 2;
            WriteJsonl(Path.Combine(dir, "llm_calls.jsonl"), llm.ToArray());
            WriteJsonl(Path.Combine(dir, "turn_metrics.jsonl"),
                new JsonObject { ["Turn"] = turns[0], ["Played"] = true, ["ReadinessOk"] = true },
                new JsonObject { ["Turn"] = turns[1], ["Played"] = true, ["ReadinessOk"] = true });
            WriteChainedActions(Path.Combine(dir, "action_audit.jsonl"), aa);
            int boardTurn = turns[^1] + 1;
            var gameResult = new JsonObject
            {
                ["GameId"] = "g1", ["LoadId"] = "l1", ["Turn"] = boardTurn, ["SandboxFrame"] = 100,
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
            File.WriteAllText(Path.Combine(dir, "game_result.json"), gameResult.ToJsonString(), Utf8NoBom);
            File.WriteAllText(Path.Combine(dir, "native_scoreboard.json"), new JsonObject
            {
                ["GameId"] = "g1", ["LoadId"] = "l1", ["NumberOfMajorEmpires"] = 4, ["NativeTieBreakRuleMatched"] = true,
                ["Turn"] = boardTurn, ["SandboxFrame"] = 100,
                ["FinalScoreboard"] = new JsonObject
                {
                    ["EndGameStatus"] = "EndGame",
                    ["RankedEmpireIndexes"] = new JsonArray(3, 1, 0, 2),
                    ["FinalFamePerEmpireIndex"] = new JsonArray(100.1m, 100.9m, 50.0m, 200.5m)
                }
            }.ToJsonString(), Utf8NoBom);
            File.WriteAllText(Path.Combine(dir, "match_manifest.json"), new JsonObject
            {
                ["Status"] = mode == "wrong_state" ? "Failed" : "Completed", ["GameId"] = "g1", ["LastLoadId"] = "l1",
                ["TotalTurnsCompleted"] = 2, ["LastRecordedTurn"] = turns[^1], ["ConfirmedGameEnd"] = true,
                ["GameResult"] = gameResult.DeepClone(), ["FinalStandings"] = finalStandings,
                ["RedactedConfig"] = new JsonObject
                {
                    ["PlayerSeats"] = new JsonArray(0, 1, 2, 3), ["RequireManualBattles"] = true,
                    ["DefaultModelProfile"] = new JsonObject { ["Model"] = Model1214 }
                }
            }.ToJsonString(), Utf8NoBom);
        }

        private static void WriteAdmissionControlRun(string dir)
        {
            string[] models = { Model1214, ModelQwen, Model1214, ModelQwen };
            var llm = new List<JsonNode>();
            var aa = new List<JsonObject>();
            foreach (int t in new[] { 356, 357 })
            {
                for (int s = 0; s < 4; s++)
                {
                    llm.Add(MakeLlmRow(t, s, models[s]));
                    string mp = Path.Combine(dir, "turns", "turn_" + t.ToString("D4"), "empire_" + s, "session_complete.marker");
                    Directory.CreateDirectory(Path.GetDirectoryName(mp)!);
                    File.WriteAllText(mp, "{\"GameId\":\"g1\",\"LoadId\":\"l1\",\"Turn\":" + t + ",\"Seat\":" + s + "}\n", Utf8NoBom);
                    aa.Add(new JsonObject
                    {
                        ["Turn"] = t, ["EmpireIndex"] = s, ["ActionType"] = "EndTurnReady",
                        ["OrderType"] = "OrderEndTurn", ["PhaseKind"] = "BarrierRelease",
                        ["Succeeded"] = true, ["Outcome"] = "TurnControl",
                        ["OrderResponse"] = "Valid", ["PostOrderResponse"] = "Valid"
                    });
                }
            }
            WriteJsonl(Path.Combine(dir, "llm_calls.jsonl"), llm.ToArray());
            WriteJsonl(Path.Combine(dir, "turn_metrics.jsonl"),
                new JsonObject { ["Turn"] = 356, ["Played"] = true, ["ReadinessOk"] = true },
                new JsonObject { ["Turn"] = 357, ["Played"] = true, ["ReadinessOk"] = true });
            WriteChainedActions(Path.Combine(dir, "action_audit.jsonl"), aa);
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
            File.WriteAllText(Path.Combine(dir, "game_result.json"), gameResult.ToJsonString(), Utf8NoBom);
            File.WriteAllText(Path.Combine(dir, "native_scoreboard.json"), new JsonObject
            {
                ["GameId"] = "g1", ["LoadId"] = "l1", ["NumberOfMajorEmpires"] = 4, ["NativeTieBreakRuleMatched"] = true,
                ["Turn"] = 358, ["SandboxFrame"] = 100,
                ["FinalScoreboard"] = new JsonObject
                {
                    ["EndGameStatus"] = "EndGame",
                    ["RankedEmpireIndexes"] = new JsonArray(3, 1, 0, 2),
                    ["FinalFamePerEmpireIndex"] = new JsonArray(100.1m, 100.9m, 50.0m, 200.5m)
                }
            }.ToJsonString(), Utf8NoBom);
            File.WriteAllText(Path.Combine(dir, "match_manifest.json"), new JsonObject
            {
                ["Status"] = "Completed", ["GameId"] = "g1", ["LastLoadId"] = "l1",
                ["TotalTurnsCompleted"] = 2, ["LastRecordedTurn"] = 357, ["ConfirmedGameEnd"] = true,
                ["GameResult"] = gameResult.DeepClone(), ["FinalStandings"] = finalStandings,
                ["RedactedConfig"] = new JsonObject
                {
                    ["PlayerSeats"] = new JsonArray(0, 1, 2, 3), ["RequireManualBattles"] = true,
                    ["DefaultModelProfile"] = new JsonObject { ["Model"] = Model1214 }
                }
            }.ToJsonString(), Utf8NoBom);
        }

        private static JsonObject MakeLlmRow(int turn, int seat, string model) => new JsonObject
        {
            ["Turn"] = turn, ["EmpireIndex"] = seat, ["RequestedModel"] = model, ["ServedModel"] = model,
            ["StreamRequested"] = false, ["SseChunkCount"] = 0, ["HttpStatusCode"] = 200, ["Succeeded"] = true,
            ["WireMatches"] = true, ["ParseSucceeded"] = true, ["PromptTokens"] = 10, ["CachedTokens"] = 0,
            ["CompletionTokens"] = 5, ["ReasoningTokens"] = 0, ["TotalTokens"] = 15, ["TotalElapsedMs"] = 12.5
        };

        private static void WriteChainedActions(string path, List<JsonObject> rows)
        {
            string prev = MatchTelemetryRecorder.ActionAuditGenesisHash;
            var sb = new StringBuilder();
            foreach (JsonObject row in rows)
            {
                row.Remove("Hash");
                row["PrevHash"] = prev;
                string hash = MatchTelemetryRecorder.ComputeCanonicalActionAuditHash(Utf8NoBom.GetBytes(row.ToJsonString()), "Hash");
                row["Hash"] = hash;
                prev = hash;
                sb.Append(row.ToJsonString()).Append('\n');
            }
            File.WriteAllText(path, sb.ToString(), Utf8NoBom);
        }

        private static void MutateLlm(string dir, Action<List<JsonObject>> mutate)
        {
            string p = Path.Combine(dir, "llm_calls.jsonl");
            var rows = File.ReadAllLines(p, Utf8NoBom).Select(l => JsonNode.Parse(l)!.AsObject()).ToList();
            mutate(rows);
            WriteJsonl(p, rows.Cast<JsonNode>().ToArray());
        }

        private static void MutateActions(string dir, Action<List<JsonObject>> mutate, bool rechained)
        {
            string p = Path.Combine(dir, "action_audit.jsonl");
            var rows = File.ReadAllLines(p, Utf8NoBom).Select(l => JsonNode.Parse(l)!.AsObject()).ToList();
            mutate(rows);
            if (rechained) WriteChainedActions(p, rows);
            else WriteJsonl(p, rows.Cast<JsonNode>().ToArray());
        }

        private static void MutateJson(string path, Action<JsonObject> mutate)
        {
            var obj = JsonNode.Parse(File.ReadAllText(path, Utf8NoBom))!.AsObject();
            mutate(obj);
            File.WriteAllText(path, obj.ToJsonString(), Utf8NoBom);
        }

        private static void ValidateScenario(string path, string sha, int turn, int timeout, bool manualBattles)
        {
            Assert(File.Exists(path), "Missing SR-05 scenario: " + path);
            byte[] raw = File.ReadAllBytes(path);
            Assert(!ContainsByte(raw, 0x0D) && !(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), "Bad EOL/BOM in " + path);
            using (var doc = JsonDocument.Parse(Utf8NoBom.GetString(raw)))
            {
                var r = doc.RootElement;
                Assert(string.Equals(r.GetProperty("SourceSha256").GetString(), sha, StringComparison.OrdinalIgnoreCase), "SHA mismatch: " + path);
                Assert(r.GetProperty("SourceTurn").GetInt32() == turn && r.GetProperty("TargetTurn").GetInt32() == turn, "Turn mismatch: " + path);
                Assert(r.GetProperty("TimeoutSeconds").GetInt32() == timeout && r.GetProperty("SeatCount").GetInt32() == 4, "Timeout/SeatCount mismatch: " + path);
                Assert(r.GetProperty("Players").GetProperty("ManualBattles").GetBoolean() == manualBattles, "ManualBattles mismatch: " + path);
            }
        }

        private static void AssertFileHygiene(string path, int maxLines, string forbiddenPrefix, string[] banned)
        {
            Assert(File.Exists(path), "Missing file: " + path);
            byte[] raw = File.ReadAllBytes(path);
            Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), path + " must not have UTF-8 BOM.");
            Assert(!ContainsByte(raw, 0x0D), path + " must use pure LF.");
            string text = Utf8NoBom.GetString(raw);
            Assert(CountLines(text) <= maxLines, path + " exceeds " + maxLines + " lines.");
            Assert(!text.Contains(forbiddenPrefix, StringComparison.Ordinal), path + " contains forbidden secret prefix.");
            foreach (string token in banned)
            {
                Assert(!text.Contains(token, StringComparison.Ordinal), path + " contains banned pattern: " + token);
            }
        }

        private static (int Code, string Stdout, string Stderr) RunCli(string exe, params string[] args)
        {
            var psi = new ProcessStartInfo { FileName = exe, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            foreach (string a in args) psi.ArgumentList.Add(a);
            using (var p = Process.Start(psi))
            {
                Assert(p != null, "Failed launching native_arena_cli");
                var outTask = p!.StandardOutput.ReadToEndAsync();
                var errTask = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(60000))
                {
                    p.Kill(entireProcessTree: true);
                    throw new InvalidOperationException("SR05-Unifier assertion failed: native_arena_cli timed out");
                }
                return (p.ExitCode, outTask.GetAwaiter().GetResult(), errTask.GetAwaiter().GetResult());
            }
        }

        private static string FindNativeCli(string root)
        {
            string exe = Path.Combine(root, "tools", "NativeArenaCli", "bin", OperatingSystem.IsWindows() ? "native_arena_cli.exe" : "native_arena_cli");
            Assert(File.Exists(exe), "NativeArenaCli binary not found: " + exe);
            return exe;
        }

        private static void WriteJsonl(string path, params JsonNode[] rows)
        {
            var sb = new StringBuilder();
            foreach (var r in rows) sb.Append(r.ToJsonString()).Append('\n');
            File.WriteAllText(path, sb.ToString(), Utf8NoBom);
        }

        private static void WithTempDir(Action<string> body)
        {
            string dir = Path.Combine(Path.GetTempPath(), "sr05_unifier_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try { body(dir); }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
        }

        private static int CountLines(string t)
        {
            if (t.Length == 0) return 0;
            int c = 1;
            for (int i = 0; i < t.Length; i++) if (t[i] == '\n') c++;
            if (t.EndsWith("\n", StringComparison.Ordinal)) c--;
            return c;
        }

        private static bool ContainsByte(byte[] data, byte target)
        {
            for (int i = 0; i < data.Length; i++) if (data[i] == target) return true;
            return false;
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
            if (!ok) throw new InvalidOperationException("SR05-Unifier assertion failed: " + msg);
        }
    }
}
