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
    /// SR-29r2 unifier patch suite verifying G01/G04 (ArchivePort pre-publish operator report
    /// validation, conflict cleanup, and identity binding), G05 (strict turn_metrics elimination
    /// consistency, full 9-key action_view_index, zero orphans), and G08 (audit_deferred_settlement
    /// + audit_deferred_views Origin/Observed binding verification and C++17 line caps).
    /// </summary>
    public static class SR29r2UnifierPatchTests
    {
        private const int MaxCppLines = 600;
        private const int MaxPortLines = 500;
        private const int MaxTestLines = 300;
        private const string Model1214 = "deepseek-v4.1-flash-1214";
        private const string ModelGlm = "glm-5.4";
        private const string ExpectedModels = "0=" + Model1214 + ",1=" + ModelGlm + ",2=" + Model1214 + ",3=" + ModelGlm;
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        public static void Register(Action<string, Action> run)
        {
            run("SR29r2-UP-1: G01/G04/G05 ArchivePort split files, hygiene, and live negative matrix", () =>
            {
                string root = FindRepoRoot();
                string archMain = ReadClean(Path.Combine(root, "tools", "ScenarioBank", "Src", "ArchivePort.cs"), MaxPortLines);
                string archOp = ReadClean(Path.Combine(root, "tools", "ScenarioBank", "Src", "ArchivePort.OperatorReport.cs"), MaxPortLines);
                string archVal = ReadClean(Path.Combine(root, "tools", "ScenarioBank", "Src", "ArchivePort.Validate.cs"), MaxPortLines);
                Assert(archMain.Contains("CommitPreparedOperatorReport", StringComparison.Ordinal) &&
                       archOp.Contains("AmbiguousOperatorReport", StringComparison.Ordinal) &&
                       archOp.Contains("MissingOperatorReport", StringComparison.Ordinal) &&
                       archOp.Contains("ValidateOperatorReportIdentity", StringComparison.Ordinal) &&
                       archVal.Contains("registeredBySeatSha", StringComparison.Ordinal) &&
                       archVal.Contains("indexedPaths", StringComparison.Ordinal) &&
                       archVal.Contains("aliveByTurnSeat", StringComparison.Ordinal),
                    "Missing G01/G04/G05 ArchivePort contracts.");

                string? sbDll = FindScenarioBankDll(root);
                if (sbDll != null)
                {
                    foreach (string mode in new[] { "ok_id", "both_conflict", "wrong_report_id", "failed_prep", "dest_conflict", "dest_sha_bad", "dup_reports", "dead_resurrect", "skipped_seq", "orphan_av", "game_mix", "missing_players" })
                        VerifyArchiveCase(sbDll, mode);
                }
                ReadClean(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR29r2UnifierPatchTests.cs"), MaxTestLines);
            });

            run("SR29r2-UP-2: G08 C++17 deferred views split hygiene and live bound-origin proof matrix", () =>
            {
                string root = FindRepoRoot();
                foreach (string f in new[] { "audit_deferred_views.hpp", "audit_deferred_views.cpp", "audit_deferred_settlement.hpp", "audit_deferred_settlement.cpp" })
                {
                    string c = ReadClean(Path.Combine(root, "tools", "NativeArenaCli", f), MaxCppLines);
                    Assert(!c.Contains("<tuple>", StringComparison.Ordinal) && !c.Contains("= " + "-1", StringComparison.Ordinal), f + " C++ hygiene.");
                }
                string sh = ReadClean(Path.Combine(root, "tools", "NativeArenaCli", "build_mac.sh"), 120);
                string ps = ReadClean(Path.Combine(root, "tools", "NativeArenaCli", "build_win.ps1"), 160);
                Assert(sh.Contains("audit_deferred_views.cpp", StringComparison.Ordinal) && ps.Contains("audit_deferred_views.cpp", StringComparison.Ordinal),
                    "audit_deferred_views.cpp must be listed in both build scripts.");

                string? cli = FindNativeCli(root);
                if (cli == null) return;
                foreach (string mode in new[] { "action_exact", "reverse_order", "gzip_positive" })
                    WithTempDir(d =>
                    {
                        WriteBoundDeferredCase(d, mode);
                        var (_, o, e) = RunAudit(cli, d);
                        using var jd = JsonDocument.Parse(o);
                        var rootObj = jd.RootElement;
                        var aa = rootObj.GetProperty("actionAudit");
                        bool hasDefFail = rootObj.GetProperty("failures").EnumerateArray().Any(f => (f.GetProperty("code").GetString() ?? "").StartsWith("DEFERRED_SETTLEMENT", StringComparison.Ordinal));
                        Assert(rootObj.GetProperty("deferredSettlementSettledCount").GetInt32() == 1 &&
                               aa.GetProperty("verifiedDeferredSettledCount").GetInt32() == 1 &&
                               aa.GetProperty("unresolvedPendingOrderCount").GetInt32() == 0 && !hasDefFail, mode + ": " + o + " " + e);
                    });
                foreach (string mode in new[] { "null_obs_seq", "omit_obs_seq", "early_seq", "seen_earlier_hash", "resolved_origin_mismatch", "wrong_opening_pre_hash", "sibling_bad_hash", "omit_action_hash", "gzip_wrong_path", "gzip_wrong_seq", "action_without_hash" })
                    WithTempDir(d =>
                    {
                        WriteBoundDeferredCase(d, mode);
                        var (rc, o, _) = RunAudit(cli, d);
                        using var jd = JsonDocument.Parse(o);
                        var rootObj = jd.RootElement;
                        var aa = rootObj.GetProperty("actionAudit");
                        bool hasDefFail = rootObj.GetProperty("failures").EnumerateArray().Any(f => (f.GetProperty("code").GetString() ?? "").StartsWith("DEFERRED_SETTLEMENT", StringComparison.Ordinal));
                        Assert(rc == 1 && rootObj.GetProperty("deferredSettlementSettledCount").GetInt32() == 0 &&
                               aa.GetProperty("verifiedDeferredSettledCount").GetInt32() == 0 && hasDefFail, mode + ": " + o);
                    });
            });
        }

        private static void VerifyArchiveCase(string sbDll, string mode)
        {
            WithTempDir(tmp =>
            {
                string caseDir = Path.Combine(tmp, "source");
                string src = Path.Combine(caseDir, "run_src");
                string opDir = Path.Combine(caseDir, "operator_reports");
                string dst = Path.Combine(tmp, "published");
                string finalRun = Path.Combine(dst, "run_src");
                Directory.CreateDirectory(Path.Combine(src, "turns", "turn_0100", "empire_0"));
                Directory.CreateDirectory(Path.Combine(src, "action_views"));
                Directory.CreateDirectory(opDir);
                Directory.CreateDirectory(dst);

                string rId = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
                string otherId = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
                string fp = new string('c', 64);

                byte[] av1 = Utf8NoBom.GetBytes($"{{\"Meta\":{{\"GameId\":\"{(mode == "game_mix" ? "other" : "g")}\",\"LoadId\":\"l\",\"Turn\":100,\"EmpireIndex\":0,\"SandboxFrame\":311}}}}\n");
                string sha1 = Sha256Lower(av1);
                File.WriteAllBytes(Path.Combine(src, "action_views", "T0100_E0_seq0001_pre_action.json"), av1);
                if (mode == "orphan_av")
                    File.WriteAllBytes(Path.Combine(src, "action_views", "T0100_E0_seq0002_pre_action.json"), av1);

                var refObj = new JsonObject { ["Id"] = rId, ["Turn"] = 100, ["StopTurn"] = 101, ["GameId"] = "g", ["LoadId"] = "l", ["Fingerprint"] = fp, ["FingerprintVersion"] = 14, ["SandboxFrame"] = 300, ["RequireManualBattles"] = true, ["Verified"] = true };
                if (mode != "missing_players") refObj["Players"] = new JsonArray(0);
                if (mode == "both_conflict") refObj["PreparationId"] = otherId;

                var manObj = new JsonObject { ["RunId"] = "run_src", ["Status"] = "Completed", ["FirstRecordedTurn"] = 100, ["LastRecordedTurn"] = 100, ["TotalTurnsCompleted"] = 1, ["TotalCommandsExecuted"] = 1, ["TotalLlmCalls"] = 1, ["TotalToolCalls"] = 1, ["GameId"] = "g", ["LastLoadId"] = "l" };
                File.WriteAllText(Path.Combine(src, "scenario_reference.json"), refObj.ToJsonString() + "\n", Utf8NoBom);
                File.WriteAllText(Path.Combine(src, "match_manifest.json"), manObj.ToJsonString() + "\n", Utf8NoBom);
                File.WriteAllText(Path.Combine(src, "action_view_index.jsonl"), new JsonObject { ["Seq"] = mode == "skipped_seq" ? 5 : 1, ["Turn"] = 100, ["Seat"] = 0, ["SandboxFrame"] = 311, ["Stage"] = "pre_action", ["Bytes"] = av1.Length, ["Sha256"] = sha1, ["RelativePath"] = "action_views/T0100_E0_seq0001_pre_action.json", ["Deduplicated"] = false }.ToJsonString() + "\n", Utf8NoBom);
                foreach (string l in new[] { "action_audit.jsonl", "tool_calls.jsonl", "llm_calls.jsonl" })
                    File.WriteAllText(Path.Combine(src, l), "{\"Turn\":100,\"EmpireIndex\":0}\n", Utf8NoBom);
                string tm = mode == "dead_resurrect"
                    ? "{\"Turn\":100,\"Empires\":[{\"EmpireIndex\":0,\"IsAlive\":false}],\"Following\":{\"Turn\":101,\"Empires\":[{\"EmpireIndex\":0,\"IsAlive\":true}]}}\n"
                    : "{\"Turn\":100,\"Empires\":[{\"EmpireIndex\":0,\"IsAlive\":true}],\"Following\":{\"Turn\":101,\"Empires\":[{\"EmpireIndex\":0,\"IsAlive\":true}]}}\n";
                File.WriteAllText(Path.Combine(src, "turn_metrics.jsonl"), tm, Utf8NoBom);
                using (var gzOut = new FileStream(Path.Combine(src, "turns", "turn_0100", "empire_0", "human_view.json.gz"), FileMode.Create, FileAccess.Write))
                using (var gz = new GZipStream(gzOut, CompressionLevel.Fastest))
                { byte[] hv = Utf8NoBom.GetBytes("{\"Meta\":{\"GameId\":\"g\",\"LoadId\":\"l\",\"Turn\":100,\"EmpireIndex\":0,\"SandboxFrame\":300}}\n"); gz.Write(hv, 0, hv.Length); }

                string opName = "plan." + rId + ".operator.json";
                var opObj = new JsonObject { ["Schema"] = 2, ["PreparationId"] = mode == "wrong_report_id" ? otherId : rId, ["ConditionsMet"] = mode != "failed_prep", ["Failures"] = new JsonArray(), ["GameId"] = "g", ["LoadId"] = "l", ["Fingerprint"] = fp, ["FingerprintVersion"] = 14, ["Turn"] = 100, ["StartFrame"] = 300, ["EndFrame"] = 300, ["Plan"] = new JsonObject { ["TargetTurn"] = 100, ["Players"] = new JsonObject { ["Seats"] = new JsonArray(0), ["Turns"] = 1, ["ManualBattles"] = true } }, ["Seats"] = new JsonArray(new JsonObject { ["Seat"] = 0, ["Turn"] = 100, ["IsAlive"] = true }) };
                File.WriteAllText(Path.Combine(opDir, opName), opObj.ToJsonString() + "\n", Utf8NoBom);
                if (mode == "dup_reports")
                    File.WriteAllText(Path.Combine(opDir, "a-" + opName), opObj.ToJsonString() + "\n", Utf8NoBom);
                if (mode == "dest_conflict" || mode == "dest_sha_bad")
                {
                    string dstOp = Path.Combine(dst, "operator_reports");
                    Directory.CreateDirectory(dstOp);
                    if (mode == "dest_conflict") File.WriteAllText(Path.Combine(dstOp, opName), "{\"PreparationId\":\"" + rId + "\",\"ConditionsMet\":true,\"Fingerprint\":\"" + new string('1', 64) + "\"}\n", Utf8NoBom);
                    else File.WriteAllText(Path.Combine(dstOp, opName + ".sha256"), "bad sidecar\n", Utf8NoBom);
                }

                var (rc, output, err) = RunExe("dotnet", sbDll, "archive-run", src, dst);
                if (mode == "ok_id")
                    Assert(rc == 0 && Directory.Exists(finalRun) && output.Contains("\"OperatorReportSha256\"", StringComparison.Ordinal), "ok_id failed: " + output + " " + err);
                else
                    Assert(rc == 1 && !Directory.Exists(finalRun) && !Directory.EnumerateDirectories(dst, "*.staging-*").Any(), mode + " must fail with no published/staging dir: " + output);
            });
        }

        private static void WriteBoundDeferredCase(string dir, string mode)
        {
            bool gzipMode = mode.StartsWith("gzip", StringComparison.Ordinal);
            var models = new[] { Model1214, ModelGlm, Model1214, ModelGlm };
            var (llm, actions) = BuildBaseRun(dir, models, new[] { 356, 357 });
            string firstHash = WriteChainedActions(Path.Combine(dir, "action_audit.jsonl"), actions);
            WriteJsonl(Path.Combine(dir, "llm_calls.jsonl"), llm.ToArray());

            string avDir = Path.Combine(dir, "action_views");
            Directory.CreateDirectory(avDir);
            string preJson = "{\"Meta\":{\"GameId\":\"g1\",\"LoadId\":\"l1\",\"Turn\":356,\"EmpireIndex\":0,\"SandboxFrame\":40,\"ObservationSequence\":10},\"Settlements\":[]}\n";
            string postJson = "{\"Meta\":{\"GameId\":\"g1\",\"LoadId\":\"l1\",\"Turn\":356,\"EmpireIndex\":0,\"SandboxFrame\":50,\"ObservationSequence\":15},\"Settlements\":[]}\n";
            string resJson = "{\"Meta\":{\"GameId\":\"g1\",\"LoadId\":\"l1\",\"Turn\":356,\"EmpireIndex\":0,\"SandboxFrame\":50,\"ObservationSequence\":16},\"Settlements\":[{\"SettlementGuid\":7863,\"TileIndex\":2420,\"MainTerritoryIndex\":24,\"Status\":\"BeingSettled\"}]}\n";
            string preSha = Sha256Lower(Utf8NoBom.GetBytes(preJson)), postSha = Sha256Lower(Utf8NoBom.GetBytes(postJson)), resSha = Sha256Lower(Utf8NoBom.GetBytes(resJson));
            string preRel = "action_views/T0356_E0_seq0001_pre_action.json", postRel = "action_views/T0356_E0_seq0002_post_accept.json", resRel = "action_views/T0356_E0_seq0003_post_verify.json";
            File.WriteAllText(Path.Combine(dir, preRel), preJson, Utf8NoBom);
            File.WriteAllText(Path.Combine(dir, postRel), postJson, Utf8NoBom);
            File.WriteAllText(Path.Combine(dir, resRel), resJson, Utf8NoBom);
            if (gzipMode)
            {
                string hvDir = Path.Combine(dir, "turns", "turn_0356", "empire_0");
                Directory.CreateDirectory(hvDir);
                byte[] rb = Utf8NoBom.GetBytes(resJson);
                using var fs = new FileStream(Path.Combine(hvDir, "human_view.json.gz"), FileMode.Create, FileAccess.Write);
                using var gz = new GZipStream(fs, CompressionLevel.Fastest);
                gz.Write(rb, 0, rb.Length);
            }

            var rPre = new JsonObject { ["Seq"] = 1, ["Turn"] = 356, ["Seat"] = 0, ["SandboxFrame"] = 40, ["Stage"] = "pre_action", ["Bytes"] = Utf8NoBom.GetByteCount(preJson), ["Sha256"] = preSha, ["RelativePath"] = preRel, ["Deduplicated"] = false };
            var rPost = new JsonObject { ["Seq"] = 2, ["Turn"] = 356, ["Seat"] = 0, ["SandboxFrame"] = 50, ["Stage"] = "post_accept", ["Bytes"] = Utf8NoBom.GetByteCount(postJson), ["Sha256"] = mode == "sibling_bad_hash" ? new string('a', 64) : postSha, ["RelativePath"] = postRel, ["Deduplicated"] = false };
            var rRes = new JsonObject { ["Seq"] = 3, ["Turn"] = 356, ["Seat"] = 0, ["SandboxFrame"] = 50, ["Stage"] = "post_verify", ["Bytes"] = Utf8NoBom.GetByteCount(resJson), ["Sha256"] = resSha, ["RelativePath"] = resRel, ["Deduplicated"] = false };
            if (mode == "omit_action_hash") rRes.Remove("Sha256");
            JsonObject[] idxRows = gzipMode ? new[] { rPre } : (mode == "reverse_order" ? new[] { rPre, rRes, rPost } : new[] { rPre, rPost, rRes });
            WriteJsonl(Path.Combine(dir, "action_view_index.jsonl"), idxRows);

            var op = new JsonObject { ["Schema"] = 1, ["EventKind"] = "Opened", ["ActionAuditHash"] = firstHash, ["ActionId"] = "a0", ["OrderType"] = "OrderArmySettle", ["GameId"] = "g1", ["LoadId"] = "l1", ["Seat"] = 0, ["OriginTurn"] = 356, ["OriginPreFrame"] = 40, ["OriginPreObsSeq"] = 10, ["OriginPreSha256"] = mode == "wrong_opening_pre_hash" ? new string('f', 64) : preSha, ["OriginPostObsSeq"] = 15, ["OriginPostSha256"] = postSha, ["ArmyGuid"] = 7793, ["TileIndex"] = 2420, ["TerritoryIndex"] = 24, ["ConvertIntoCity"] = false, ["Status"] = "PendingNextTurn" };
            var rs = (JsonObject)op.DeepClone();
            rs["EventKind"] = "Resolved"; rs["Status"] = "SettledObserved"; rs["ObservedTurn"] = 356; rs["ObservedFrame"] = 50;
            rs["ObservedTerritoryIndex"] = 24; rs["SettlementGuid"] = 7863; rs["SettlementStatus"] = "BeingSettled";
            rs["ObservedSha256"] = mode == "seen_earlier_hash" ? postSha : resSha;
            rs["ObservedBytes"] = mode == "seen_earlier_hash" ? Utf8NoBom.GetByteCount(postJson) : Utf8NoBom.GetByteCount(resJson);
            rs["ObservedRelativePath"] = gzipMode ? (mode == "gzip_wrong_path" ? "action_views/wrong.json" : null) : (mode == "seen_earlier_hash" ? postRel : resRel);
            rs["ObservedObsSeq"] = mode == "early_seq" ? 15 : (mode == "gzip_wrong_seq" ? 999 : 16);
            if (mode == "null_obs_seq") rs["ObservedObsSeq"] = null;
            if (mode == "omit_obs_seq") rs.Remove("ObservedObsSeq");
            if (mode == "resolved_origin_mismatch") rs["OriginPostObsSeq"] = 999;
            if (mode == "action_without_hash") rs.Remove("ObservedSha256");
            WriteJsonl(Path.Combine(dir, "deferred_settlement_receipts.jsonl"), op, rs);
        }

        private static (List<JsonObject> Llm, List<JsonObject> Actions) BuildBaseRun(string dir, string[] models, int[] turns)
        {
            var llm = new List<JsonObject>(); var actions = new List<JsonObject>();
            var mods = new JsonArray("HumankindArena.Contracts", "HumankindLLMBridge", "HumankindArena.CliHost", "HumankindArena.Orchestrator", "HumankindArena.PlayerScope");
            int seq = 0, endTurn = turns[^1] + 1;
            foreach (int t in turns)
                for (int s = 0; s < 4; s++)
                {
                    seq++;
                    llm.Add(new JsonObject { ["CallSequence"] = seq, ["Turn"] = t, ["EmpireIndex"] = s, ["HttpStatusCode"] = 200, ["StreamRequested"] = false, ["RequestedModel"] = models[s], ["ServedModel"] = models[s], ["WireMatches"] = true, ["ProviderBaseUrl"] = "https://relay.example.invalid/v1", ["ToolCallCount"] = 0, ["CommandCount"] = (t == turns[0] && s == 0) ? 1 : 0, ["AttemptCount"] = 1, ["FinalAttemptDurationMs"] = 12, ["TotalCallDurationMs"] = 12, ["PromptBytes"] = 64, ["ResponseBodyBytes"] = 64, ["ResponseBodySha256"] = new string('a', 64), ["RequestBodySha256"] = new string('b', 64), ["RequestModel"] = models[s], ["RequestStream"] = false, ["RequestMaxTokens"] = 256, ["RequestMessageCount"] = 2, ["RequestToolCount"] = 1, ["RequestWireCaptured"] = true, ["RequestWireMatches"] = true });
                    if (t == turns[0] && s == 0)
                        actions.Add(new JsonObject { ["Turn"] = t, ["EmpireIndex"] = s, ["ActionId"] = "a0", ["OrderType"] = "OrderArmySettle", ["OrderResponse"] = "Valid", ["PostOrderResponse"] = "Valid", ["Outcome"] = "PendingOrUnverified", ["VerificationMessage"] = "[SettleTurnPending] pending next turn.", ["Parameters"] = new JsonObject { ["armyGuid"] = "7793", ["tileIndex"] = "2420", ["territoryIndex"] = "24" } });
                }
            var refDoc = new JsonObject { ["GameId"] = "g1", ["LoadId"] = "l1", ["Turn"] = turns[0], ["Players"] = new JsonArray(0, 1, 2, 3), ["Verified"] = true };
            var order = new[] { 0, 1, 2, 3 }; var scores = new[] { 400, 300, 200, 100 };
            var res = new JsonObject { ["GameId"] = "g1", ["LoadId"] = "l1", ["NumberOfMajorEmpires"] = 4, ["NativeTieBreakRuleMatched"] = true, ["Schema"] = 1, ["RunId"] = "r1", ["ConfirmedGameEnd"] = true, ["FinalTurn"] = endTurn, ["EndGameStatus"] = "EndGame", ["CurrentSandboxState"] = "SandboxState_GameOver", ["WinnerEmpireIndex"] = 0, ["IsDraw"] = false, ["RankedEmpireIndexes"] = new JsonArray(order.Select(x => (JsonNode)x).ToArray()), ["FinalFamePerEmpireIndex"] = new JsonArray(scores.Select(x => (JsonNode)x).ToArray()) };
            var ov = new JsonObject(); for (int s = 0; s < 4; s++) ov[s.ToString()] = new JsonObject { ["Model"] = models[s] };
            var m = new JsonObject { ["GameId"] = "g1", ["LastLoadId"] = "l1", ["NumberOfMajorEmpires"] = 4, ["RunId"] = "r1", ["Status"] = "Completed", ["TotalTurnsCompleted"] = turns.Length, ["FirstRecordedTurn"] = turns[0], ["LastRecordedTurn"] = turns[^1], ["TotalLlmCalls"] = llm.Count, ["TotalCommandsExecuted"] = actions.Count, ["TotalToolCalls"] = 0, ["BattlePolicyStratum"] = "ManualAll", ["ManualBattlesCount"] = 0, ["InstantResolveBattlesCount"] = 0, ["AutoresolveOrdersCount"] = 0, ["PluginVersion"] = "0.6.20", ["Modules"] = mods.DeepClone(), ["ConfirmedGameEnd"] = true, ["WinnerEmpireIndex"] = 0, ["IsDraw"] = false, ["RedactedConfig"] = new JsonObject { ["DefaultModelProfile"] = new JsonObject { ["Model"] = models[0] }, ["PlayerSeats"] = new JsonArray(0, 1, 2, 3), ["RequireManualBattles"] = true, ["EmpireModelOverrides"] = ov } };
            var board = new JsonObject { ["GameId"] = "g1", ["LoadId"] = "l1", ["NumberOfMajorEmpires"] = 4, ["NativeTieBreakRuleMatched"] = true, ["Schema"] = 1, ["RunId"] = "r1", ["Mode"] = "NativeScoreboard", ["PluginVersion"] = "0.6.20", ["EndGameStatus"] = "EndGame", ["CurrentSandboxState"] = "SandboxState_GameOver", ["Turn"] = endTurn, ["SandboxFrame"] = 100, ["Modules"] = mods.DeepClone(), ["InitialEndSignal"] = new JsonObject { ["Turn"] = endTurn, ["SandboxFrame"] = 96, ["EndGameStatus"] = "EndGame", ["CurrentSandboxState"] = "SandboxState_GameOver" }, ["FinalScoreboard"] = new JsonObject { ["EndGameStatus"] = "EndGame", ["DefinitionName"] = "End", ["TriggeredConditionType"] = "MaxTurns", ["RankedEmpireIndexes"] = new JsonArray(order.Select(x => (JsonNode)x).ToArray()), ["FinalFamePerEmpireIndex"] = new JsonArray(scores.Select(x => (JsonNode)x).ToArray()) } };
            WriteJsonl(Path.Combine(dir, "scenario_reference.json"), refDoc); WriteJsonl(Path.Combine(dir, "game_result.json"), res); WriteJsonl(Path.Combine(dir, "match_manifest.json"), m); WriteJsonl(Path.Combine(dir, "native_scoreboard.json"), board);
            return (llm, actions);
        }

        private static string Sha256Lower(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();
        private static string WriteChainedActions(string path, List<JsonObject> rows) { string prev = new string('0', 64), first = ""; foreach (JsonObject r in rows) { r["PrevHash"] = prev; prev = Sha256Lower(Utf8NoBom.GetBytes(CanonicalJson(r))); r["Hash"] = prev; if (first.Length == 0) first = prev; } WriteJsonl(path, rows.ToArray()); return first; }
        private static string CanonicalJson(JsonNode? n) => n switch { null => "null", JsonObject o => "{" + string.Join(",", o.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => JsonSerializer.Serialize(k.Key) + ":" + CanonicalJson(k.Value))) + "}", JsonArray a => "[" + string.Join(",", a.Select(CanonicalJson)) + "]", _ => n.ToJsonString() };
        private static void WriteJsonl(string path, params JsonObject[] rows) => File.WriteAllText(path, string.Join("\n", rows.Select(r => r.ToJsonString())) + "\n", Utf8NoBom);
        private static (int Rc, string Out, string Err) RunAudit(string cli, string dir) => RunExe(cli, "audit-run", dir, "--require-action-audit", "--expected-models", ExpectedModels, "--strict-admission", "--require-wire-matches", "--require-scoreboard", "--require-hash-chain", "--min-turns", "2");
        private static (int Rc, string Out, string Err) RunExe(string exe, params string[] args) { var psi = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = Utf8NoBom, StandardErrorEncoding = Utf8NoBom }; foreach (string a in args) psi.ArgumentList.Add(a); using Process? p = Process.Start(psi); Assert(p != null, "Failed to launch " + exe); var o = p!.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync(); Assert(p.WaitForExit(30000), exe + " timed out."); return (p.ExitCode, o.GetAwaiter().GetResult(), e.GetAwaiter().GetResult()); }
        private static void WithTempDir(Action<string> body) { string d = Path.Combine(Path.GetTempPath(), "sr29r2_up_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(d); try { body(d); } finally { if (Directory.Exists(d)) Directory.Delete(d, true); } }
        private static string? FindNativeCli(string root) { string b = Path.Combine(root, "tools", "NativeArenaCli", "bin"); foreach (string n in new[] { "native_arena_cli.exe", "native_arena_cli" }) { string p = Path.Combine(b, n); if (File.Exists(p)) return p; } return null; }
        private static string? FindScenarioBankDll(string root) { foreach (string cfg in new[] { "Release", "Debug" }) { string p = Path.Combine(root, "tools", "ScenarioBank", "bin", cfg, "net8.0", "HumankindArena.ScenarioBank.dll"); if (File.Exists(p)) return p; } return null; }
        private static string ReadClean(string path, int maxLines) { Assert(File.Exists(path), "Missing: " + path); byte[] raw = File.ReadAllBytes(path); Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), "BOM in " + path); Assert(!raw.Contains((byte)'\r'), "CR in " + path); string t = Utf8NoBom.GetString(raw); int lines = t.Length == 0 ? 0 : t.Count(c => c == '\n') + (t.EndsWith('\n') ? 0 : 1); Assert(lines <= maxLines, path + " > " + maxLines + " lines (" + lines + ")."); Assert(!t.Contains("sk-" + "st-", StringComparison.Ordinal), "Secret in " + path); return t; }
        private static void Assert(bool cond, string msg) { if (!cond) throw new InvalidOperationException("SR29r2-UP assertion failed: " + msg); }
        private static string FindRepoRoot() { foreach (string st in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() }) { string? c = st; while (!string.IsNullOrEmpty(c)) { if (File.Exists(Path.Combine(c, "HumankindLLMArena.sln"))) return c; c = Path.GetDirectoryName(c); } } throw new DirectoryNotFoundException("No HumankindLLMArena.sln."); }
    }
}
