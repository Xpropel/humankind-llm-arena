using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-20 unifier suite covering D01, D03, D04, D05, D14, D17, D18/C11, and D15 audit sidecar fields:
    /// - SR20-B70-1: All 70 expanded.py boundary cases + intra-seat reversed CallSequence + BattlePolicyStratum
    ///   + deferredSettlement{Opened,Settled,Unresolved}Count executed live against native_arena_cli.
    /// - SR20-B70-2: D01 ArchivePort (2-pass SHA-256 atomic staging), D03 ScenarioBank/PDA parity,
    ///   D14 Observer BattlePolicyStratum, D17 3-pointer LATEST validation, D18 720s timeout + skip log,
    ///   and C11 ScenarioJson.CreatePhysicalTempDir hygiene checks.
    /// </summary>
    public static class SR20Boundary70Tests
    {
        private const int MaxCppLines = 600;
        private const int MaxPortLines = 500;
        private const int MaxTestLines = 1000;
        private const string Model1214 = "deepseek-v4.1-flash-1214";
        private const string ModelQwen = "qwen4-max";
        private const string ExpectedModels =
            "0=" + Model1214 + ",1=" + ModelQwen + ",2=" + Model1214 + ",3=" + ModelQwen;

        private static readonly UTF8Encoding Utf8NoBom =
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        private static readonly string[] Expanded70Cases =
        {
            "control_nominal", "control_swapped_order", "control_tie",
            "duplicate_sequence", "zero_sequence", "no_sequence", "gap_sequence", "reversed_sequence",
            "last_fail_duplicate_seq", "last_fail_zero_seq", "last_fail_no_seq", "prior_failure_no_seq", "last_fail_early_seq",
            "bad_while_tool_succeeded", "missing_phase_recovery", "model_override_wrong", "model_override_stream",
            "rogue_answer_receipt", "mismatched_request_digest", "sha_without_body", "invalid_stream_count",
            "action_empty_id", "action_missing_id", "action_missing_receipt", "action_missing_turn",
            "action_missing_empire", "action_empty_type", "action_wrong_outcome", "action_unknown_outcome",
            "action_missing_order", "action_missing_timeout", "action_reject_success", "action_flag_failure",
            "action_no_verified_target", "action_succeeded_invalid_post", "cross_receipt_equal", "same_receipt_equal",
            "missing_executed", "missing_applied", "missing_success", "missing_fail", "missing_pending",
            "missing_tc", "missing_final", "missing_signal", "missing_module", "wrong_module",
            "wrong_ref_module", "wrong_ref_load", "wrong_ref_game", "wrong_ref_turn", "wrong_ref_verified",
            "score_tie_wrong_order", "score_false_tie", "witness_status_in_progress", "signal_not_end",
            "signal_early_frame", "signal_unplayed_round", "missing_end_definition", "signal_sandbox_in_progress",
            "score_plugin_mismatch", "conflicting_following", "wrong_frame_order", "opening_before_previous_following",
            "missing_following", "absent_actions_wrong_count", "stale_marker_game", "stale_marker_seat",
            "bad_marker_turn", "false_end_flag"
        };

        public static void Register(Action<string, Action> run)
        {
            run("SR20-B70-1: All 70 expanded boundary cases, intra-seat order conflict, BattlePolicyStratum, and D15 counts", () =>
            {
                string root = FindRepoRoot();
                string cli = FindNativeCli(root);
                Assert(Expanded70Cases.Length == 70, "Expected exactly 70 expanded cases.");

                var failures = new List<string>();
                foreach (string mode in Expanded70Cases)
                {
                    WithTempDir(dir =>
                    {
                        WriteExpandedCase(dir, mode);
                        var (rc, stdout, stderr) = RunCli(cli, "audit-run", dir, "--require-action-audit",
                            "--expected-models", ExpectedModels, "--strict-admission", "--require-wire-matches",
                            "--require-scoreboard", "--require-hash-chain", "--min-turns", "2");
                        int want = mode.StartsWith("control_", StringComparison.Ordinal) || mode == "reversed_sequence" ? 0 : 1;
                        if (rc != want)
                            failures.Add($"{mode}: rc={rc} want={want} out={stdout} err={stderr}");
                    });
                }
                Assert(failures.Count == 0, "Expanded 70 mismatches:\n" + string.Join("\n", failures));

                WithTempDir(dir =>
                {
                    WriteExpandedCase(dir, "intra_seat_reversed");
                    var (rc, stdout, _) = RunCli(cli, "audit-run", dir, "--require-action-audit",
                        "--expected-models", ExpectedModels, "--strict-admission", "--require-wire-matches",
                        "--require-scoreboard", "--require-hash-chain", "--min-turns", "2");
                    Assert(rc == 1 && stdout.Contains("LLM_CALL_SEQUENCE_ORDER_CONFLICT", StringComparison.Ordinal),
                        "Intra-seat reversed CallSequence must fail LLM_CALL_SEQUENCE_ORDER_CONFLICT: " + stdout);
                });

                WithTempDir(dir =>
                {
                    WriteExpandedCase(dir, "control_nominal");
                    string hvDir = Path.Combine(dir, "turns", "turn_0357", "empire_0");
                    Directory.CreateDirectory(hvDir);
                    byte[] hvRaw = Utf8NoBom.GetBytes("{\"Meta\":{\"GameId\":\"g1\",\"LoadId\":\"l1\",\"Turn\":357,\"EmpireIndex\":0,\"SandboxFrame\":50},\"Settlements\":[{\"SettlementGuid\":7863,\"TileIndex\":2420,\"MainTerritoryIndex\":24,\"Status\":\"BeingSettled\"}]}\n");
                    using (var fs = new FileStream(Path.Combine(hvDir, "human_view.json.gz"), FileMode.Create, FileAccess.Write))
                    using (var gz = new GZipStream(fs, CompressionLevel.Fastest))
                        gz.Write(hvRaw, 0, hvRaw.Length);
                    string dHash = new string('a', 64);
                    File.WriteAllText(Path.Combine(dir, "deferred_settlement_receipts.jsonl"),
                        "{\"Schema\":1,\"EventKind\":\"Opened\",\"ActionAuditHash\":\"" + dHash + "\",\"ActionId\":\"set1\",\"OrderType\":\"OrderArmySettle\",\"GameId\":\"g1\",\"LoadId\":\"l1\",\"Seat\":0,\"OriginTurn\":356,\"ArmyGuid\":7793,\"TileIndex\":2420,\"TerritoryIndex\":24,\"ConvertIntoCity\":false,\"Status\":\"PendingNextTurn\"}\n" +
                        "{\"Schema\":1,\"EventKind\":\"Resolved\",\"ActionAuditHash\":\"" + dHash + "\",\"ActionId\":\"set1\",\"OrderType\":\"OrderArmySettle\",\"GameId\":\"g1\",\"LoadId\":\"l1\",\"Seat\":0,\"OriginTurn\":356,\"ArmyGuid\":7793,\"TileIndex\":2420,\"TerritoryIndex\":24,\"ConvertIntoCity\":false,\"Status\":\"SettledObserved\",\"ObservedTurn\":357,\"ObservedFrame\":50,\"SettlementGuid\":7863,\"SettlementStatus\":\"BeingSettled\",\"ObservedTerritoryIndex\":24}\n", Utf8NoBom);
                    var (rc, stdout, _) = RunCli(cli, "audit-run", dir, "--require-action-audit",
                        "--expected-models", ExpectedModels, "--strict-admission", "--require-wire-matches",
                        "--require-scoreboard", "--require-hash-chain", "--min-turns", "2");
                    Assert(rc == 0 &&
                           stdout.Contains("\"battlePolicyStratum\": \"ManualAll\"", StringComparison.Ordinal) &&
                           stdout.Contains("\"deferredSettlementOpenedCount\": 1", StringComparison.Ordinal) &&
                           stdout.Contains("\"deferredSettlementSettledCount\": 1", StringComparison.Ordinal) &&
                           stdout.Contains("\"deferredSettlementUnresolvedCount\": 0", StringComparison.Ordinal),
                        "Expected ManualAll and D15 counts (1/1/0): " + stdout);
                });

                WithTempDir(dir =>
                {
                    WriteExpandedCase(dir, "sr20r2_meta_batch_ok");
                    var (rc, stdout, stderr) = RunCli(cli, "audit-run", dir, "--require-action-audit",
                        "--expected-models", ExpectedModels, "--strict-admission", "--require-wire-matches",
                        "--require-scoreboard", "--require-hash-chain", "--min-turns", "2");
                    Assert(rc == 0, "sr20r2_meta_batch_ok must pass: out=" + stdout + " err=" + stderr);
                });
                WithTempDir(dir =>
                {
                    WriteExpandedCase(dir, "sr20r2_invalid_batch_recovered");
                    var (rc, stdout, stderr) = RunCli(cli, "audit-run", dir, "--require-action-audit",
                        "--expected-models", ExpectedModels, "--strict-admission", "--require-wire-matches",
                        "--require-scoreboard", "--require-hash-chain", "--min-turns", "2");
                    Assert(rc == 0, "sr20r2_invalid_batch_recovered must pass: out=" + stdout + " err=" + stderr);
                });
                WithTempDir(dir =>
                {
                    WriteExpandedCase(dir, "sr20r2_invalid_batch_with_success");
                    var (rc, stdout, _) = RunCli(cli, "audit-run", dir, "--require-action-audit",
                        "--expected-models", ExpectedModels, "--strict-admission", "--require-wire-matches",
                        "--require-scoreboard", "--require-hash-chain", "--min-turns", "2");
                    Assert(rc == 1 && stdout.Contains("STRICT_ADMISSION_PARSE_FAIL_WITH_TOOLS", StringComparison.Ordinal),
                        "sr20r2_invalid_batch_with_success must fail STRICT_ADMISSION_PARSE_FAIL_WITH_TOOLS: " + stdout);
                });
            });

            run("SR20-B70-2: D01 ArchivePort, D03 parity, D14 Observer, D17 3-pointer LATEST, D18/C11, and hygiene", () =>
            {
                string root = FindRepoRoot();
                string archive = ReadClean(Path.Combine(root, "tools", "ScenarioBank", "Src", "ArchivePort.cs"), MaxPortLines);
                string router = ReadClean(Path.Combine(root, "tools", "ScenarioBank", "Src", "ScenarioCliRouter.cs"), MaxPortLines);
                string dispatch = ReadClean(Path.Combine(root, "tools", "ScenarioBank", "Src", "ScenarioCliDispatch.cs"), MaxPortLines);
                string sbProg = ReadClean(Path.Combine(root, "tools", "ScenarioBank", "Src", "Program.cs"), MaxPortLines);
                string auditEv = ReadClean(Path.Combine(root, "tools", "ScenarioBank", "Src", "AuditPort.Evidence.cs"), MaxPortLines);
                string ctrl = ReadClean(Path.Combine(root, "tools", "ScenarioBank", "Src", "ControlAuditPort.cs"), MaxPortLines);
                string sJson = ReadClean(Path.Combine(root, "tools", "ScenarioBank", "Src", "ScenarioJson.cs"), MaxPortLines);
                string boundary = ReadClean(Path.Combine(root, "tools", "PlayerDataAudit", "PlayerCampaign.Boundary.cs"), MaxPortLines);
                string relInt = ReadClean(Path.Combine(root, "tools", "PlayerDataAudit", "ReleaseIntegrityPortTests.cs"), MaxPortLines);
                string rec = ReadClean(Path.Combine(root, "tools", "Observer", "Src", "ReconcilePort.cs"), MaxPortLines);
                string sr12 = ReadClean(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR12UnifierTests.cs"), MaxTestLines);

                Assert(archive.Contains("public static VerifyResult VerifyArchive(", StringComparison.Ordinal) &&
                       archive.Contains("public static ArchiveResult ArchiveRun(", StringComparison.Ordinal) &&
                       archive.Contains("DestinationExists", StringComparison.Ordinal) &&
                       router.Contains("if (cmd is \"archive-run\" or \"verify-archive\")", StringComparison.Ordinal) &&
                       router.Contains("Routes.Count == 21 && RetainedTestScripts.Count == 21", StringComparison.Ordinal) &&
                       dispatch.Contains("\"archive-run\", \"verify-archive\"", StringComparison.Ordinal) &&
                       dispatch.Contains("ArchivePort.RunCli(", StringComparison.Ordinal) &&
                       sbProg.Contains("archive-run|verify-archive", StringComparison.Ordinal),
                    "D01 ArchivePort, router, and CLI dispatch wiring missing or altered 21+21 routes pin.");
                Assert(auditEv.Contains("NativeTieBreakRuleMatched", StringComparison.Ordinal) &&
                       auditEv.Contains("CurrentSandboxState", StringComparison.Ordinal) &&
                       ctrl.Contains("public static class ControlAuditPort", StringComparison.Ordinal) &&
                       boundary.Contains("expectedTieOrder", StringComparison.Ordinal),
                    "D03 cross-entry tie-break/signal/pin checks missing.");
                Assert(rec.Contains("ClassifyBattlePolicyStratum(", StringComparison.Ordinal) &&
                       relInt.Contains("ValidateLatestPointers(", StringComparison.Ordinal) &&
                       sr12.Contains("720000", StringComparison.Ordinal) &&
                       sr12.Contains("[SKIPPED-NESTED]", StringComparison.Ordinal) &&
                       sJson.Contains("CreatePhysicalTempDir(", StringComparison.Ordinal),
                    "D14/D17/D18/C11 required helpers missing.");

                string cliDir = Path.Combine(root, "tools", "NativeArenaCli");
                foreach (string f in new[] { "audit_strict_evidence.hpp", "audit_strict_evidence.cpp", "audit_terminal.hpp", "audit_terminal.cpp", "audit_readiness.hpp", "audit_readiness.cpp", "audit_consistency.cpp", "audit_run_helpers.hpp", "audit_run_helpers.cpp", "cmd_audit_run.cpp" })
                {
                    string c = ReadClean(Path.Combine(cliDir, f), MaxCppLines);
                    Assert(!c.Contains("<tuple>", StringComparison.Ordinal) && !c.Contains("= -1", StringComparison.Ordinal), f + " violates C++17 hygiene.");
                }
                ReadClean(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR20Boundary70Tests.cs"), MaxTestLines);
                string[] pyFiles = Directory.GetFiles(root, "*.py", SearchOption.AllDirectories)
                    .Where(p => !p.Contains(Path.DirectorySeparatorChar + ".git" + Path.DirectorySeparatorChar, StringComparison.Ordinal)).ToArray();
                Assert(pyFiles.Length == 0, $"Expected 0 *.py files, found {pyFiles.Length}.");
            });
        }

        private static void WriteExpandedCase(string dir, string mode)
        {
            string[] models = { Model1214, ModelQwen, Model1214, ModelQwen };
            var llm = new List<JsonObject>();
            var actions = new List<JsonObject>();
            foreach (int t in new[] { 356, 357 })
            {
                for (int s = 0; s < 4; s++)
                {
                    WriteMarker(dir, t, s, "g1", "l1");
                    llm.Add(new JsonObject
                    {
                        ["Turn"] = t, ["EmpireIndex"] = s, ["RequestedModel"] = models[s], ["ServedModel"] = models[s],
                        ["StreamRequested"] = false, ["SseChunkCount"] = 0, ["HttpStatusCode"] = 200, ["Succeeded"] = true,
                        ["WireMatches"] = true, ["ParseSucceeded"] = true, ["PromptTokens"] = 10, ["CachedTokens"] = 0,
                        ["CompletionTokens"] = 5, ["ReasoningTokens"] = 0, ["TotalTokens"] = 15, ["TotalElapsedMs"] = 12.5,
                        ["Round"] = 1, ["PhaseKind"] = "Interactive", ["SubPhaseIndex"] = 1
                    });
                    actions.Add(new JsonObject
                    {
                        ["Turn"] = t, ["EmpireIndex"] = s, ["ActionType"] = "end_turn", ["OrderType"] = "OrderEmpireReady",
                        ["PhaseKind"] = "BarrierRelease", ["Succeeded"] = true, ["Outcome"] = "TurnControl",
                        ["OrderResponse"] = "Valid", ["PostOrderResponse"] = "Valid", ["IsTimeout"] = false,
                        ["ActionId"] = $"end_{s}_{t}", ["ReceiptId"] = $"r_{s}_{t}"
                    });
                }
            }
            for (int i = 0; i < llm.Count; i++) llm[i]["CallSequence"] = i + 1;
            if (mode == "duplicate_sequence") llm[^1]["CallSequence"] = 7;
            if (mode == "zero_sequence") llm[^1]["CallSequence"] = 0;
            if (mode == "no_sequence") llm[^1].Remove("CallSequence");
            if (mode == "gap_sequence") llm[^1]["CallSequence"] = 20;
            if (mode == "reversed_sequence") { llm[^1]["CallSequence"] = 7; llm[^2]["CallSequence"] = 8; }
            if (mode == "intra_seat_reversed")
            {
                var r2 = llm[^1].DeepClone().AsObject();
                r2["Round"] = 2; r2["CallSequence"] = 8; llm[^1]["CallSequence"] = 9;
                llm.Add(r2);
            }
            if (mode.StartsWith("last_fail_", StringComparison.Ordinal))
            {
                var last = llm[^1].DeepClone().AsObject();
                last["Round"] = 2; last["ParseSucceeded"] = false; last["CallSequence"] = 8;
                if (mode == "last_fail_zero_seq") last["CallSequence"] = 0;
                if (mode == "last_fail_early_seq") last["CallSequence"] = 1;
                if (mode == "last_fail_no_seq") last.Remove("CallSequence");
                llm.Add(last);
            }
            if (mode == "prior_failure_no_seq")
            {
                var row = llm[^1].DeepClone().AsObject(); row["ParseSucceeded"] = false; row.Remove("CallSequence");
                llm.Insert(7, row); llm[^1]["Round"] = 2;
            }
            if (mode is "bad_while_tool_succeeded" or "missing_phase_recovery" or "sr20r2_invalid_batch_recovered" or "sr20r2_invalid_batch_with_success")
            {
                var last = llm[^1].DeepClone().AsObject(); last["Round"] = 2; last["ParseSucceeded"] = false; last["CallSequence"] = 9;
                if (mode == "missing_phase_recovery") { last.Remove("PhaseKind"); llm[^1].Remove("PhaseKind"); }
                else { last["CommandCount"] = 1; last["ReturnedToolDigests"] = new JsonArray(new string('E', 64)); }
                var rec = last.DeepClone().AsObject(); rec["Round"] = 3; rec["CallSequence"] = 10; rec["ParseSucceeded"] = true;
                rec["CommandCount"] = 0; rec["ReturnedToolDigests"] = new JsonArray();
                llm.Add(last); llm.Add(rec);
                if (mode is "sr20r2_invalid_batch_recovered" or "sr20r2_invalid_batch_with_success")
                {
                    string badDig = Sha256Upper(Sha256Upper("tc_bad9") + Sha256Upper("bad_tool") + Sha256Upper("{}"));
                    string goDig = Sha256Upper(Sha256Upper("tc_go1") + Sha256Upper("move_army") + Sha256Upper("{}"));
                    if (mode == "sr20r2_invalid_batch_recovered")
                    {
                        last["ReturnedToolDigests"] = new JsonArray(badDig);
                        llm[1]["ReturnedToolDigests"] = new JsonArray(goDig);
                        foreach (JsonObject cr in llm)
                        {
                            int seq = cr["CallSequence"]!.GetValue<int>();
                            int ct = cr["Turn"]!.GetValue<int>();
                            int cs = cr["EmpireIndex"]!.GetValue<int>();
                            string cm = cr["RequestedModel"]!.GetValue<string>();
                            string stem = $"turns/turn_{ct:D4}/empire_{cs}/call_{seq:D2}";
                            string reqPath = Path.Combine(dir, stem.Replace('/', Path.DirectorySeparatorChar) + "_request.json");
                            string rawPath = Path.Combine(dir, stem.Replace('/', Path.DirectorySeparatorChar) + "_raw_response.json");
                            Directory.CreateDirectory(Path.GetDirectoryName(reqPath)!);
                            var reqObj = new JsonObject { ["model"] = cm, ["stream"] = false, ["max_tokens"] = 4096, ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = "fixture" }) };
                            File.WriteAllText(reqPath, reqObj.ToJsonString() + "\n", Utf8NoBom);
                            var rawTcs = seq == 9
                                ? new JsonArray(new JsonObject { ["id"] = "tc_bad9", ["type"] = "function", ["function"] = new JsonObject { ["name"] = "bad_tool", ["arguments"] = "{}" } })
                                : (seq == 2 ? new JsonArray(new JsonObject { ["id"] = "tc_go1", ["type"] = "function", ["function"] = new JsonObject { ["name"] = "move_army", ["arguments"] = "{}" } }) : new JsonArray());
                            var rawObj = new JsonObject { ["model"] = cm, ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["role"] = "assistant", ["tool_calls"] = rawTcs } }) };
                            File.WriteAllText(rawPath, rawObj.ToJsonString() + "\n", Utf8NoBom);
                            cr["RelativePromptPath"] = stem + "_prompt.md";
                            cr["RequestSha256"] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(reqPath)));
                            cr["MaxOutputTokens"] = 4096;
                            if (cr["ReturnedToolDigests"] == null) cr["ReturnedToolDigests"] = new JsonArray();
                        }
                        WriteJsonl(Path.Combine(dir, "tool_calls.jsonl"),
                            new JsonObject { ["Turn"] = 356, ["EmpireIndex"] = 1, ["ProviderCallSequence"] = 2, ["Round"] = 1, ["ToolCallId"] = "tc_go1", ["ToolName"] = "move_army", ["ArgumentsJson"] = "{}", ["ReceiptId"] = "receipt1", ["Succeeded"] = true, ["OrderRows"] = 1, ["VerifiedActions"] = 1 },
                            new JsonObject { ["Turn"] = 357, ["EmpireIndex"] = 3, ["ProviderCallSequence"] = 9, ["Round"] = 2, ["ToolCallId"] = "tc_bad9", ["ToolName"] = "bad_tool", ["ArgumentsJson"] = "{}", ["Succeeded"] = false, ["OrderRows"] = 0, ["VerifiedActions"] = 0, ["ErrorCode"] = "InvalidToolBatch" });
                    }
                    else
                    {
                        WriteJsonl(Path.Combine(dir, "tool_calls.jsonl"), new JsonObject
                        {
                            ["Turn"] = 357, ["EmpireIndex"] = 3, ["ProviderCallSequence"] = 9, ["Round"] = 2,
                            ["ToolCallId"] = "tc_bad9", ["ToolName"] = "bad_tool", ["ArgumentsJson"] = "{}",
                            ["Succeeded"] = mode == "sr20r2_invalid_batch_with_success", ["OrderRows"] = 0, ["VerifiedActions"] = 0, ["ErrorCode"] = "InvalidToolBatch"
                        });
                    }
                }
            }
            if (mode == "rogue_answer_receipt")
                WriteJsonl(Path.Combine(dir, "tool_calls.jsonl"), new JsonObject { ["Turn"] = 357, ["EmpireIndex"] = 1, ["ProviderCallSequence"] = 8, ["Round"] = 1, ["ToolName"] = "end_turn", ["Succeeded"] = true, ["ToolCallId"] = "z" });
            if (mode is "mismatched_request_digest" or "sha_without_body")
            {
                llm[^1]["RequestSha256"] = new string('A', 64);
                llm[^1]["RelativePromptPath"] = "turns/turn_0357/empire_3/call_01_prompt.md";
                if (mode == "mismatched_request_digest")
                    WriteJsonl(Path.Combine(dir, "turns", "turn_0357", "empire_3", "call_01_request.json"), new JsonObject { ["model"] = "bad", ["stream"] = true });
            }
            if (mode == "invalid_stream_count") llm[^1]["SseChunkCount"] = 10;
            WriteJsonl(Path.Combine(dir, "llm_calls.jsonl"), llm.ToArray());

            var x = new JsonObject
            {
                ["Turn"] = 356, ["EmpireIndex"] = 1, ["ActionType"] = "move_army", ["OrderType"] = "OrderGoTo",
                ["PhaseKind"] = "Interactive", ["Succeeded"] = true, ["Outcome"] = "Applied",
                ["OrderResponse"] = "Valid", ["PostOrderResponse"] = "Valid", ["IsTimeout"] = false,
                ["ActionId"] = "go1", ["ReceiptId"] = "receipt1"
            };
            if (mode == "sr20r2_invalid_batch_recovered") { x["ToolCallId"] = "tc_go1"; x["Round"] = 1; x["SubPhaseIndex"] = 1; }
            actions.Insert(0, x);
            if (mode == "action_empty_id") x["ActionId"] = "";
            if (mode == "action_missing_id") x.Remove("ActionId");
            if (mode == "action_missing_receipt") x.Remove("ReceiptId");
            if (mode == "action_missing_turn") x.Remove("Turn");
            if (mode == "action_missing_empire") x.Remove("EmpireIndex");
            if (mode == "action_empty_type") x["ActionType"] = "";
            if (mode == "action_wrong_outcome") { x["Outcome"] = "NotGameOrder"; x["OrderResponse"] = "Invalid"; x["PostOrderResponse"] = "Invalid"; }
            if (mode == "action_unknown_outcome") { x["Outcome"] = "Bogus"; x["OrderResponse"] = "Invalid"; x["PostOrderResponse"] = null; }
            if (mode == "action_missing_order") x.Remove("OrderType");
            if (mode == "action_missing_timeout") x.Remove("IsTimeout");
            if (mode == "action_reject_success") { x["Outcome"] = "Rejected"; x["Succeeded"] = true; x["OrderResponse"] = "Invalid"; x["PostOrderResponse"] = "Invalid"; }
            if (mode == "action_flag_failure") x["EngineFailureFlags"] = "InvalidPath";
            if (mode == "action_no_verified_target") { x["ActionType"] = "battle_tactical"; x["OrderType"] = "OrderBattleAttack"; x["VerificationMessage"] = "target outcome is unverified"; }
            if (mode == "action_succeeded_invalid_post") x["PostOrderResponse"] = "Invalid";
            if (mode == "cross_receipt_equal") x["ReceiptId"] = actions[1]["ReceiptId"]!.DeepClone();
            if (mode == "same_receipt_equal") x["ReceiptId"] = actions[2]["ReceiptId"]!.DeepClone();
            if (mode == "control_swapped_order") { (actions[1], actions[2]) = (actions[2], actions[1]); }
            if (mode == "sr20r2_meta_batch_ok")
            {
                actions.Add(new JsonObject { ["Turn"] = 356, ["EmpireIndex"] = 1, ["Round"] = 1, ["SubPhaseIndex"] = 1, ["PhaseKind"] = "Interactive", ["ActionType"] = "move_army", ["OrderType"] = "OrderGoTo", ["Succeeded"] = true, ["Outcome"] = "Applied", ["OrderResponse"] = "Valid", ["PostOrderResponse"] = "Valid", ["IsTimeout"] = false, ["ActionId"] = "b_1", ["ToolCallId"] = "tc_b1", ["ReceiptId"] = "rid_b1" });
                actions.Add(new JsonObject { ["Turn"] = 356, ["EmpireIndex"] = 1, ["Round"] = 1, ["SubPhaseIndex"] = 1, ["PhaseKind"] = "Interactive", ["ActionType"] = "move_army", ["OrderType"] = "OrderGoTo", ["Succeeded"] = true, ["Outcome"] = "Applied", ["OrderResponse"] = "Valid", ["PostOrderResponse"] = "Valid", ["IsTimeout"] = false, ["ActionId"] = "b_2", ["ToolCallId"] = "tc_b1", ["ReceiptId"] = "rid_b1" });
                actions.Add(new JsonObject { ["Turn"] = 356, ["EmpireIndex"] = 1, ["Round"] = 1, ["SubPhaseIndex"] = 1, ["PhaseKind"] = "Interactive", ["ActionType"] = "send_message", ["OrderType"] = "DiplomaticTelegram", ["Succeeded"] = true, ["Outcome"] = "NotGameOrder", ["OrderResponse"] = "NotGameOrder", ["PostOrderResponse"] = null, ["IsTimeout"] = false, ["ActionId"] = "tg_1", ["ToolCallId"] = "tc_tg1", ["ReceiptId"] = "rid_tg1" });
                actions.Add(new JsonObject { ["Turn"] = 356, ["EmpireIndex"] = 1, ["Round"] = 1, ["SubPhaseIndex"] = 1, ["PhaseKind"] = "Interactive", ["ActionType"] = "update_strategic_scratchpad", ["OrderType"] = "EmpireMemoryScratchpad", ["Succeeded"] = true, ["Outcome"] = "NotGameOrder", ["OrderResponse"] = "NotGameOrder", ["PostOrderResponse"] = null, ["IsTimeout"] = false, ["ActionId"] = "sp_1", ["ToolCallId"] = "tc_sp1", ["ReceiptId"] = "rid_sp1" });
                WriteJsonl(Path.Combine(dir, "tool_calls.jsonl"), new JsonObject
                {
                    ["Turn"] = 356, ["EmpireIndex"] = 1, ["ProviderCallSequence"] = 2, ["Round"] = 1,
                    ["ToolCallId"] = "tc_b1", ["ReceiptId"] = "rid_b1", ["ToolName"] = "move_army", ["Succeeded"] = true, ["OrderRows"] = 2
                });
            }
            WriteChainedActions(Path.Combine(dir, "action_audit.jsonl"), actions);

            var metrics = new List<JsonObject>
            {
                new() { ["Turn"] = 356, ["Played"] = true, ["ReadinessOk"] = true, ["LlmCallCount"] = llm.Count(r => r["Turn"]!.GetValue<int>() == 356), ["RoundCapAutoFinalizedSessions"] = 0, ["RoundCapAutoFinalizedEmpires"] = new JsonArray(), ["OpeningFrame"] = 10, ["Following"] = new JsonObject { ["Turn"] = 357, ["Frame"] = 50 } },
                new() { ["Turn"] = 357, ["Played"] = true, ["ReadinessOk"] = true, ["LlmCallCount"] = llm.Count(r => r["Turn"]!.GetValue<int>() == 357), ["RoundCapAutoFinalizedSessions"] = 0, ["RoundCapAutoFinalizedEmpires"] = new JsonArray(), ["OpeningFrame"] = 50, ["Following"] = new JsonObject { ["Turn"] = 358, ["Frame"] = 90 } }
            };
            decimal[] scores = { 100.1m, 100.9m, 50.0m, 200.5m };
            int[] order = { 3, 1, 0, 2 };
            if (mode is "score_tie_wrong_order" or "control_tie") { scores[1] = scores[3]; if (mode == "score_tie_wrong_order") (order[0], order[1]) = (order[1], order[0]); }
            var res = new JsonObject
            {
                ["GameId"] = "g1", ["LoadId"] = "l1", ["Turn"] = 358, ["SandboxFrame"] = 100,
                ["DefinitionName"] = "End", ["TriggeredConditionType"] = "MaxTurns", ["FirstPlaceEmpireIndex"] = order[0],
                ["Standings"] = new JsonArray(order.Select((k, i) => (JsonNode)new JsonObject { ["Rank"] = i + 1, ["EmpireIndex"] = k, ["FinalFame"] = scores[k] }).ToArray())
            };
            var modules = new JsonObject { ["Bridge"] = "bridge", ["Contracts"] = "contracts", ["Simulation"] = "simulation" };
            var refDoc = new JsonObject
            {
                ["GameId"] = "g1", ["LoadId"] = "l1", ["Build"] = new JsonObject { ["Game"] = modules.DeepClone() },
                ["FingerprintVersion"] = 14, ["Turn"] = 356, ["StopTurn"] = 358, ["Verified"] = true,
                ["Players"] = new JsonArray(0, 1, 2, 3), ["RequireManualBattles"] = true
            };
            var overrides = new JsonObject();
            for (int i = 0; i < 4; i++) overrides[i.ToString()] = new JsonObject { ["Model"] = models[i], ["Stream"] = false };
            var m = new JsonObject
            {
                ["Status"] = "Completed", ["GameId"] = "g1", ["LastLoadId"] = "l1", ["TotalTurnsCompleted"] = 2,
                ["LastRecordedTurn"] = 357, ["ConfirmedGameEnd"] = true, ["RunId"] = "r1", ["FirstRecordedTurn"] = 356,
                ["NumberOfMajorEmpires"] = 4, ["PendingOrders"] = 0, ["TotalLlmCalls"] = llm.Count, ["TurnControlRows"] = 8,
                ["PluginVersion"] = "0.6.20", ["GameResult"] = res.DeepClone(), ["Build"] = refDoc["Build"]!.DeepClone(),
                ["FinalStandings"] = new JsonArray(order.Select((k, i) => (JsonNode)new JsonObject { ["EmpireIndex"] = k, ["FameExact"] = scores[k], ["FameRank"] = i + 1 }).ToArray()),
                ["AppliedOrders"] = actions.Count(z => z["Outcome"]?.GetValue<string>() == "Applied"),
                ["RejectedOrders"] = actions.Count(z => z["Outcome"]?.GetValue<string>() == "Rejected"),
                ["TotalCommandsExecuted"] = actions.Count,
                ["TotalCommandsSucceeded"] = actions.Count(z => z["Succeeded"]?.GetValue<bool>() == true),
                ["TotalCommandsFailed"] = actions.Count(z => z["Succeeded"]?.GetValue<bool>() == false),
                ["RedactedConfig"] = new JsonObject { ["DefaultModelProfile"] = new JsonObject { ["Model"] = models[0] }, ["PlayerSeats"] = new JsonArray(0, 1, 2, 3), ["RequireManualBattles"] = true, ["EmpireModelOverrides"] = overrides }
            };
            if (mode == "sr20r2_invalid_batch_recovered") m["TotalToolCalls"] = 2;
            var board = new JsonObject
            {
                ["GameId"] = "g1", ["LoadId"] = "l1", ["NumberOfMajorEmpires"] = 4, ["NativeTieBreakRuleMatched"] = true,
                ["Schema"] = 1, ["RunId"] = "r1", ["Mode"] = "NativeScoreboard", ["PluginVersion"] = "0.6.20",
                ["EndGameStatus"] = "EndGame", ["CurrentSandboxState"] = "SandboxState_GameOver", ["Turn"] = 358, ["SandboxFrame"] = 100,
                ["Modules"] = modules.DeepClone(),
                ["InitialEndSignal"] = new JsonObject { ["Turn"] = 358, ["SandboxFrame"] = 96, ["EndGameStatus"] = "EndGame", ["CurrentSandboxState"] = "SandboxState_GameOver" },
                ["FinalScoreboard"] = new JsonObject { ["EndGameStatus"] = "EndGame", ["DefinitionName"] = "End", ["TriggeredConditionType"] = "MaxTurns", ["RankedEmpireIndexes"] = new JsonArray(order.Select(o => (JsonNode)JsonValue.Create(o)!).ToArray()), ["FinalFamePerEmpireIndex"] = new JsonArray(scores.Select(s => (JsonNode)JsonValue.Create(s)!).ToArray()) }
            };

            if (mode == "model_override_wrong") overrides["2"]!["Model"] = models[1];
            if (mode == "model_override_stream") overrides["2"]!["Stream"] = true;
            if (mode == "missing_executed") m.Remove("TotalCommandsExecuted");
            if (mode == "missing_applied") m.Remove("AppliedOrders");
            if (mode == "missing_success") m.Remove("TotalCommandsSucceeded");
            if (mode == "missing_fail") m.Remove("TotalCommandsFailed");
            if (mode == "missing_pending") m.Remove("PendingOrders");
            if (mode == "missing_tc") m.Remove("TurnControlRows");
            if (mode == "missing_final") m.Remove("FinalStandings");
            if (mode == "missing_signal") board.Remove("InitialEndSignal");
            if (mode == "missing_module") board.Remove("Modules");
            if (mode == "wrong_module") board["Modules"]!["Bridge"] = "different";
            if (mode == "wrong_ref_module") refDoc["Build"]!["Game"]!["Contracts"] = "different";
            if (mode == "wrong_ref_load") refDoc["LoadId"] = "different";
            if (mode == "wrong_ref_game") refDoc["GameId"] = "different";
            if (mode == "wrong_ref_turn") refDoc["Turn"] = 270;
            if (mode == "wrong_ref_verified") refDoc["Verified"] = false;
            if (mode == "score_false_tie") board["NativeTieBreakRuleMatched"] = false;
            if (mode == "witness_status_in_progress") board["EndGameStatus"] = "InProgress";
            if (mode == "signal_not_end") board["InitialEndSignal"]!["EndGameStatus"] = "InProgress";
            if (mode == "signal_early_frame") board["InitialEndSignal"]!["SandboxFrame"] = 1;
            if (mode == "signal_unplayed_round") board["InitialEndSignal"]!["Turn"] = 356;
            if (mode == "missing_end_definition") { res.Remove("DefinitionName"); m["GameResult"]!.AsObject().Remove("DefinitionName"); board["FinalScoreboard"]!.AsObject().Remove("DefinitionName"); }
            if (mode == "signal_sandbox_in_progress") board["InitialEndSignal"]!["CurrentSandboxState"] = "SandboxState_Playing";
            if (mode == "score_plugin_mismatch") board["PluginVersion"] = "0.5.1";
            if (mode == "conflicting_following") metrics[1]["Following"]!["Frame"] = 155;
            if (mode == "wrong_frame_order") metrics[1]["Following"]!["Frame"] = 12;
            if (mode == "opening_before_previous_following") metrics[0]["Following"]!["Frame"] = 57;
            if (mode == "missing_following") metrics[0].Remove("Following");
            if (mode == "absent_actions_wrong_count") m["NonGameRows"] = 203;
            if (mode.StartsWith("stale_marker", StringComparison.Ordinal) || mode == "bad_marker_turn")
                WriteMarker(dir, 357, 3, mode == "stale_marker_game" ? "different" : "g1", "l1",
                    markerTurn: mode == "bad_marker_turn" ? 300 : 357, markerSeat: mode == "stale_marker_seat" ? 1 : 3);
            if (mode == "false_end_flag") m["ConfirmedGameEnd"] = false;

            WriteJsonl(Path.Combine(dir, "scenario_reference.json"), refDoc);
            WriteJsonl(Path.Combine(dir, "game_result.json"), res);
            WriteJsonl(Path.Combine(dir, "turn_metrics.jsonl"), metrics.ToArray());
            WriteJsonl(Path.Combine(dir, "match_manifest.json"), m);
            WriteJsonl(Path.Combine(dir, "native_scoreboard.json"), board);
        }

        private static void WriteMarker(string dir, int dirTurn, int dirSeat, string gameId, string loadId, int? markerTurn = null, int? markerSeat = null)
        {
            string mp = Path.Combine(dir, "turns", $"turn_{dirTurn:D4}", $"empire_{dirSeat}", "session_complete.marker");
            Directory.CreateDirectory(Path.GetDirectoryName(mp)!);
            File.WriteAllText(mp, new JsonObject { ["GameId"] = gameId, ["LoadId"] = loadId, ["Turn"] = markerTurn ?? dirTurn, ["Seat"] = markerSeat ?? dirSeat }.ToJsonString() + "\n", Utf8NoBom);
        }

        private static void WriteChainedActions(string path, List<JsonObject> rows)
        {
            string prev = new string('0', 64);
            var sb = new StringBuilder();
            foreach (JsonObject row in rows)
            {
                var sorted = new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal);
                foreach (var kv in row) sorted[kv.Key] = kv.Value?.DeepClone();
                sorted["PrevHash"] = JsonValue.Create(prev);
                var canon = new JsonObject();
                foreach (var kv in sorted) canon[kv.Key] = kv.Value;
                string hash = Convert.ToHexString(SHA256.HashData(Utf8NoBom.GetBytes(canon.ToJsonString()))).ToLowerInvariant();
                canon["Hash"] = hash; prev = hash;
                sb.Append(canon.ToJsonString()).Append('\n');
            }
            File.WriteAllText(path, sb.ToString(), Utf8NoBom);
        }

        private static void WriteJsonl(string path, params JsonObject[] rows)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, string.Concat(rows.Select(r => r.ToJsonString() + "\n")), Utf8NoBom);
        }

        private static (int Code, string Stdout, string Stderr) RunCli(string exe, params string[] args)
        {
            var psi = new ProcessStartInfo { FileName = exe, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            foreach (string a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            var outTask = p.StandardOutput.ReadToEndAsync();
            var errTask = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(60000)) { p.Kill(entireProcessTree: true); throw new InvalidOperationException("native_arena_cli timed out."); }
            return (p.ExitCode, outTask.GetAwaiter().GetResult(), errTask.GetAwaiter().GetResult());
        }

        private static string ReadClean(string path, int maxLines)
        {
            byte[] raw = File.ReadAllBytes(path);
            Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF) && !raw.Contains((byte)'\r'), "BOM or CR in " + path);
            string text = Utf8NoBom.GetString(raw);
            Assert(text.TrimEnd('\n').Split('\n').Length <= maxLines, $"{path} exceeds {maxLines}L.");
            return text;
        }

        private static string FindNativeCli(string root)
        {
            string exe = Path.Combine(root, "tools", "NativeArenaCli", "bin", OperatingSystem.IsWindows() ? "native_arena_cli.exe" : "native_arena_cli");
            Assert(File.Exists(exe), "Missing native_arena_cli: " + exe);
            return exe;
        }

        private static void WithTempDir(Action<string> body)
        {
            string dir = Path.Combine(Path.GetTempPath(), "sr20_b70_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try { body(dir); }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
        }

        private static string Sha256Upper(string s) => Convert.ToHexString(SHA256.HashData(Utf8NoBom.GetBytes(s)));
        private static string FindRepoRoot()
        {
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, "HumankindLLMArena.sln"))) return d.FullName;
            throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln.");
        }

        private static void Assert(bool cond, string message)
        {
            if (!cond) throw new InvalidOperationException("SR20Boundary70Tests failed: " + message);
        }
    }
}
