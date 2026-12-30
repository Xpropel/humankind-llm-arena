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
    /// SR-28r2 unifier patch suite verifying F02 (order-invariant deferred settlement proof +
    /// Bytes/Sha256 checks), F04/F05 (ArchivePort strict validation &amp; operator report preservation),
    /// SR28-A OrderCreatePingAt honest caveat, PreparationOrder.AgentAction, T247 +10f scenario,
    /// and SR-29 GameOption_ExclusiveTenets.
    /// </summary>
    public static class SR28r2UnifierPatchTests
    {
        private const int MaxCppLines = 600;
        private const int MaxPortLines = 500;
        private const int MaxTestLines = 360;
        private const string Model1214 = "deepseek-v4.1-flash-1214";
        private const string ModelGlm = "glm-5.4";
        private const string ExpectedModels = "0=" + Model1214 + ",1=" + ModelGlm + ",2=" + Model1214 + ",3=" + ModelGlm;
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        public static void Register(Action<string, Action> run)
        {
            run("SR28r2-UP-1: F02 order-invariant deferred settlement verification and Bytes/Sha256 enforcement", () =>
            {
                string? cli = FindNativeCli(FindRepoRoot());
                if (cli == null) return;
                foreach (string mode in new[] { "earlier_first", "later_first", "mismatched_hash", "mismatched_length", "same_frame_with_origin", "bound_sha_bad" })
                    WithTempDir(d => { WriteDeferredCase(d, mode); var (rc, o, _) = RunAudit(cli, d); Assert(rc == 1 && o.Contains("\"deferredSettlementSettledCount\": 0", StringComparison.Ordinal), mode + ": " + o); });
                foreach (string mode in new[] { "next_distinct_frame", "bound_sha_ok" })
                    WithTempDir(d => { WriteDeferredCase(d, mode); var (rc, o, e) = RunAudit(cli, d); Assert(rc == 0 && o.Contains("\"deferredSettlementSettledCount\": 1", StringComparison.Ordinal), mode + ": " + o + " " + e); });
            });

            run("SR28r2-UP-2: OrderCreatePingAt recipient-delivery caveat passes while real unverified Applied fails", () =>
            {
                string? cli = FindNativeCli(FindRepoRoot());
                if (cli == null) return;
                WithTempDir(d => { WritePingCase(d, "ping_ok"); var (rc, o, e) = RunAudit(cli, d); Assert(rc == 0 && !o.Contains("ACTION_AUDIT_INVALID_APPLIED", StringComparison.Ordinal), "ping_ok: " + o + " " + e); });
                foreach (string mode in new[] { "ping_bad_msg", "other_bad_msg" })
                    WithTempDir(d => { WritePingCase(d, mode); var (rc, o, _) = RunAudit(cli, d); Assert(rc == 1 && o.Contains("ACTION_AUDIT_INVALID_APPLIED", StringComparison.Ordinal), mode + ": " + o); });
            });

            run("SR28r2-UP-3: F04/F05 ArchivePort contracts, DeferredSettlements bindings, and C++17 caps", () =>
            {
                string root = FindRepoRoot();
                foreach (string f in new[] { "audit_deferred_settlement.hpp", "audit_deferred_settlement.cpp", "audit_strict_evidence.cpp" })
                {
                    string c = ReadClean(Path.Combine(root, "tools", "NativeArenaCli", f), MaxCppLines);
                    Assert(!c.Contains("<tuple>", StringComparison.Ordinal) && !c.Contains("= " + "-1", StringComparison.Ordinal), f + " C++ hygiene.");
                }
                string archVal = ReadClean(Path.Combine(root, "tools", "ScenarioBank", "Src", "ArchivePort.Validate.cs"), MaxPortLines);
                string archMain = ReadClean(Path.Combine(root, "tools", "ScenarioBank", "Src", "ArchivePort.cs"), MaxPortLines);
                string defCs = ReadClean(Path.Combine(root, "src", "HumankindArena.Orchestrator", "MatchTelemetryRecorder.DeferredSettlements.cs"), MaxPortLines);
                Assert(archVal.Contains("CollectEliminatedSeatTurns", StringComparison.Ordinal) &&
                       archVal.Contains("seq <= prevSeq", StringComparison.Ordinal) &&
                       archVal.Contains("claimedSlots.Add", StringComparison.Ordinal) &&
                       archMain.Contains("--operator-report", StringComparison.Ordinal) &&
                       archMain.Contains("PreserveOperatorReportIfPresent", StringComparison.Ordinal) &&
                       defCs.Contains("ObservedSha256", StringComparison.Ordinal) &&
                       defCs.Contains("ObservedBytes", StringComparison.Ordinal) &&
                       defCs.Contains("ObservedRelativePath", StringComparison.Ordinal), "Missing F02/F04/F05 contracts.");
                ReadClean(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR28r2UnifierPatchTests.cs"), MaxTestLines);
            });

            run("SR28r2-UP-4: PreparationOrder.AgentAction, T247 +10f scenario, SR-29 ExclusiveTenets, TimeoutSeconds", () =>
            {
                string root = FindRepoRoot();
                var okAgent = new PreparationOrder { Seat = 2, Tool = "agent_action", Args = new() { ["op"] = "steal_trade", ["armyId"] = "19145", ["x"] = "7", ["y"] = "7", ["stop"] = "false" } };
                Assert(okAgent.IsValid(4, heldTurn: 247) && !okAgent.IsValid(4), "steal_trade must be AtHandoff-only.");
                var noStop = new PreparationOrder { Seat = 2, Tool = "agent_action", Args = new() { ["op"] = "steal_trade", ["armyId"] = "19145", ["x"] = "7", ["y"] = "7" } };
                var badOp = new PreparationOrder { Seat = 2, Tool = "agent_action", Args = new() { ["op"] = "track_army", ["armyId"] = "19145", ["x"] = "7", ["y"] = "7", ["stop"] = "false" } };
                Assert(!noStop.IsValid(4, heldTurn: 247) && !badOp.IsValid(4, heldTurn: 247), "Invalid agent_action args must fail.");

                var timeouts = new HashSet<int>();
                foreach (string jf in Directory.GetFiles(Path.Combine(root, "docs"), "*.json", SearchOption.AllDirectories))
                {
                    using var d = JsonDocument.Parse(File.ReadAllText(jf, Utf8NoBom));
                    if (d.RootElement.ValueKind == JsonValueKind.Object && d.RootElement.TryGetProperty("TimeoutSeconds", out var tv) && tv.ValueKind == JsonValueKind.Number)
                        Assert(timeouts.Add(tv.GetInt32()), "Duplicate TimeoutSeconds in " + jf);
                }

                string t247Path = Path.Combine(root, "docs", "sr28r2_scenarios", "verif_T247_tradetheft_incense_2turns.json");
                string t247Raw = ReadClean(t247Path, 200);
                Assert(!t247Raw.Contains("FormalResearchGate", StringComparison.Ordinal), "T247 must omit FormalResearchGate.");
                using var t247Doc = ScenarioPlan.Read(t247Path);
                var t247 = t247Doc.RootElement.Deserialize<ScenarioPlan>(ScenarioPlan.Options) ?? throw new InvalidOperationException("Null T247.");
                t247.Validate();
                Assert(t247.TimeoutSeconds == 41400 && t247.AtHandoff.Count == 5 && t247.Players?.ManualBattles == false, "T247 contract mismatch.");

                string sr29Path = Path.Combine(root, "docs", "sr29_scenarios", "sr29_newgame_timelimit_manual.json");
                using var sr29Doc = ScenarioPlan.Read(sr29Path);
                var sr29 = sr29Doc.RootElement.Deserialize<ScenarioPlan>(ScenarioPlan.Options) ?? throw new InvalidOperationException("Null SR29.");
                sr29.Validate();
                Assert(sr29.NewGame?.ExtraGameOptions.GetValueOrDefault("GameOption_ExclusiveTenets") == "True" &&
                       !sr29.NewGame.ExtraGameOptions.ContainsKey("GameOption_BattleTimerEnabled"), "SR29 ExclusiveTenets contract mismatch.");
            });
        }

        private static void WriteDeferredCase(string dir, string mode)
        {
            var models = new[] { Model1214, ModelGlm, Model1214, ModelGlm };
            var turns = new[] { 356, 357 };
            var (llm, actions) = BuildBaseRun(dir, models, turns, includeDeferredOrder: true);
            string firstHash = WriteChainedActions(Path.Combine(dir, "action_audit.jsonl"), actions);
            WriteJsonl(Path.Combine(dir, "llm_calls.jsonl"), llm.ToArray());

            string avDir = Path.Combine(dir, "action_views");
            Directory.CreateDirectory(avDir);
            byte[] preBytes = Utf8NoBom.GetBytes("{\"Meta\":{\"GameId\":\"g1\",\"LoadId\":\"l1\",\"Turn\":357,\"EmpireIndex\":0,\"SandboxFrame\":50},\"Settlements\":[]}\n");
            byte[] postBytes = Utf8NoBom.GetBytes("{\"Meta\":{\"GameId\":\"g1\",\"LoadId\":\"l1\",\"Turn\":357,\"EmpireIndex\":0,\"SandboxFrame\":50},\"Settlements\":[{\"SettlementGuid\":7863,\"TileIndex\":2420,\"MainTerritoryIndex\":24,\"Status\":\"BeingSettled\"}]}\n");
            byte[] laterBytes = Utf8NoBom.GetBytes("{\"Meta\":{\"GameId\":\"g1\",\"LoadId\":\"l1\",\"Turn\":357,\"EmpireIndex\":0,\"SandboxFrame\":55},\"Settlements\":[{\"SettlementGuid\":7863,\"TileIndex\":2420,\"MainTerritoryIndex\":24,\"Status\":\"BeingSettled\"}]}\n");
            File.WriteAllBytes(Path.Combine(avDir, "T0357_E0_seq0001_pre_action.json"), preBytes);
            File.WriteAllBytes(Path.Combine(avDir, "T0357_E0_seq0002_post_accept.json"), postBytes);
            File.WriteAllBytes(Path.Combine(avDir, "T0357_E0_seq0003_post_settle.json"), laterBytes);
            string preSha = Sha256Lower(preBytes), postSha = Sha256Lower(postBytes), laterSha = Sha256Lower(laterBytes);

            var rPre = new JsonObject { ["Seq"] = 1, ["Turn"] = 357, ["Seat"] = 0, ["SandboxFrame"] = 50, ["Stage"] = "pre_action", ["Bytes"] = preBytes.Length, ["Sha256"] = preSha, ["RelativePath"] = "action_views/T0357_E0_seq0001_pre_action.json", ["Deduplicated"] = false };
            var rPost = new JsonObject { ["Seq"] = 2, ["Turn"] = 357, ["Seat"] = 0, ["SandboxFrame"] = 50, ["Stage"] = "post_accept", ["Bytes"] = postBytes.Length, ["Sha256"] = postSha, ["RelativePath"] = "action_views/T0357_E0_seq0002_post_accept.json", ["Deduplicated"] = false };
            var rLater = new JsonObject { ["Seq"] = 3, ["Turn"] = 357, ["Seat"] = 0, ["SandboxFrame"] = 55, ["Stage"] = "post_settle", ["Bytes"] = laterBytes.Length, ["Sha256"] = laterSha, ["RelativePath"] = "action_views/T0357_E0_seq0003_post_settle.json", ["Deduplicated"] = false };

            if (mode == "mismatched_hash") rPost["Sha256"] = new string('1', 64);
            if (mode == "mismatched_length") rPost["Bytes"] = 1;
            var idxRows = mode == "later_first" ? new[] { rPost, rPre } :
                          mode is "mismatched_hash" or "mismatched_length" or "same_frame_with_origin" or "bound_sha_ok" or "bound_sha_bad" ? new[] { rPre, rPost } :
                          mode == "next_distinct_frame" ? new[] { rLater } : new[] { rPre, rPost };
            WriteJsonl(Path.Combine(dir, "action_view_index.jsonl"), idxRows);

            var op = new JsonObject { ["Schema"] = 1, ["EventKind"] = "Opened", ["ActionAuditHash"] = firstHash, ["ActionId"] = "set1", ["OrderType"] = "OrderArmySettle", ["GameId"] = "g1", ["LoadId"] = "l1", ["Seat"] = 0, ["OriginTurn"] = mode == "same_frame_with_origin" ? 357 : 356, ["ArmyGuid"] = 7793, ["TileIndex"] = 2420, ["TerritoryIndex"] = 24, ["ConvertIntoCity"] = false, ["Status"] = "PendingNextTurn" };
            if (mode == "same_frame_with_origin") op["OriginPostFrame"] = 50;
            var rs = new JsonObject { ["Schema"] = 1, ["EventKind"] = "Resolved", ["ActionAuditHash"] = firstHash, ["ActionId"] = "set1", ["OrderType"] = "OrderArmySettle", ["GameId"] = "g1", ["LoadId"] = "l1", ["Seat"] = 0, ["OriginTurn"] = mode == "same_frame_with_origin" ? 357 : 356, ["ArmyGuid"] = 7793, ["TileIndex"] = 2420, ["TerritoryIndex"] = 24, ["ConvertIntoCity"] = false, ["Status"] = "SettledObserved", ["ObservedTurn"] = 357, ["ObservedFrame"] = mode == "next_distinct_frame" ? 55 : 50, ["SettlementGuid"] = 7863, ["SettlementStatus"] = "BeingSettled", ["ObservedTerritoryIndex"] = 24 };
            if (mode == "bound_sha_ok") { rs["ObservedSha256"] = postSha; rs["ObservedBytes"] = postBytes.Length; rs["ObservedRelativePath"] = "action_views/T0357_E0_seq0002_post_accept.json"; }
            if (mode == "bound_sha_bad") rs["ObservedSha256"] = new string('a', 64);
            WriteJsonl(Path.Combine(dir, "deferred_settlement_receipts.jsonl"), op, rs);
            WriteTerminalFiles(dir, models, turns, llm, actions);
        }

        private static void WritePingCase(string dir, string mode)
        {
            var models = new[] { Model1214, ModelGlm, Model1214, ModelGlm };
            var turns = new[] { 356, 357 };
            var (llm, actions) = BuildBaseRun(dir, models, turns, includeDeferredOrder: false);
            actions.Insert(0, new JsonObject
            {
                ["Turn"] = 356, ["EmpireIndex"] = 1, ["ActionType"] = mode == "other_bad_msg" ? "move_army" : "create_map_ping",
                ["OrderType"] = mode == "other_bad_msg" ? "OrderGoTo" : "OrderCreatePingAt",
                ["PhaseKind"] = "Interactive", ["Succeeded"] = true, ["Outcome"] = "Applied",
                ["OrderResponse"] = "Valid", ["PostOrderResponse"] = "Valid", ["IsTimeout"] = false,
                ["ActionId"] = "ping1", ["ReceiptId"] = "rid_p1",
                ["VerificationMessage"] = mode == "ping_ok" ? "Your new Desire marker is present. Recipient delivery is unverified." : "Target state is unverified."
            });
            WriteChainedActions(Path.Combine(dir, "action_audit.jsonl"), actions);
            WriteJsonl(Path.Combine(dir, "llm_calls.jsonl"), llm.ToArray());
            WriteTerminalFiles(dir, models, turns, llm, actions);
        }

        private static (List<JsonObject> Llm, List<JsonObject> Actions) BuildBaseRun(string dir, string[] models, int[] turns, bool includeDeferredOrder)
        {
            var llm = new List<JsonObject>(); var actions = new List<JsonObject>();
            foreach (int t in turns)
            {
                for (int s = 0; s < 4; s++)
                {
                    string mDir = Path.Combine(dir, "turns", "turn_" + t.ToString("D4"), "empire_" + s);
                    Directory.CreateDirectory(mDir);
                    File.WriteAllText(Path.Combine(mDir, "session_complete.marker"), new JsonObject { ["GameId"] = "g1", ["LoadId"] = "l1", ["Turn"] = t, ["Seat"] = s }.ToJsonString() + "\n", Utf8NoBom);
                    llm.Add(new JsonObject { ["CallSequence"] = llm.Count + 1, ["Turn"] = t, ["EmpireIndex"] = s, ["RequestedModel"] = models[s], ["ServedModel"] = models[s], ["StreamRequested"] = false, ["SseChunkCount"] = 0, ["HttpStatusCode"] = 200, ["Succeeded"] = true, ["WireMatches"] = true, ["ParseSucceeded"] = true, ["Round"] = 1, ["PhaseKind"] = "Interactive", ["SubPhaseIndex"] = 1, ["PromptTokens"] = 10, ["CachedTokens"] = 0, ["CompletionTokens"] = 5, ["ReasoningTokens"] = 0, ["TotalTokens"] = 15, ["TotalElapsedMs"] = 10.0 });
                    actions.Add(new JsonObject { ["Turn"] = t, ["EmpireIndex"] = s, ["ActionType"] = "end_turn", ["OrderType"] = "OrderEmpireReady", ["PhaseKind"] = "BarrierRelease", ["Succeeded"] = true, ["Outcome"] = "TurnControl", ["OrderResponse"] = "Valid", ["PostOrderResponse"] = "Valid", ["IsTimeout"] = false, ["ActionId"] = "end_" + s + "_" + t, ["ReceiptId"] = "r_" + s + "_" + t });
                }
            }
            if (includeDeferredOrder)
                actions.Insert(0, new JsonObject { ["Turn"] = 356, ["EmpireIndex"] = 0, ["ActionType"] = "settle_army", ["OrderType"] = "OrderArmySettle", ["PhaseKind"] = "Interactive", ["Succeeded"] = true, ["Outcome"] = "PendingOrUnverified", ["OrderResponse"] = "Valid", ["PostOrderResponse"] = "Valid", ["IsTimeout"] = false, ["ActionId"] = "set1", ["ReceiptId"] = "rid_set1", ["Parameters"] = new JsonObject { ["armyGuid"] = "7793", ["tileIndex"] = "2420" } });
            return (llm, actions);
        }

        private static void WriteTerminalFiles(string dir, string[] models, int[] turns, List<JsonObject> llm, List<JsonObject> actions)
        {
            var metrics = turns.Select((t, n) => { var emps = new JsonArray(Enumerable.Range(0, 4).Select(s => (JsonNode)new JsonObject { ["EmpireIndex"] = s, ["IsAlive"] = true }).ToArray()); return new JsonObject { ["Turn"] = t, ["Played"] = true, ["ReadinessOk"] = true, ["LlmCallCount"] = 4, ["RoundCapAutoFinalizedSessions"] = 0, ["RoundCapAutoFinalizedEmpires"] = new JsonArray(), ["OpeningFrame"] = 10 + n * 40, ["Empires"] = emps.DeepClone(), ["Following"] = new JsonObject { ["Turn"] = t + 1, ["Frame"] = 50 + n * 40, ["Empires"] = emps.DeepClone() } }; }).ToArray();
            WriteJsonl(Path.Combine(dir, "turn_metrics.jsonl"), metrics);
            int endTurn = turns[^1] + 1; decimal[] scores = { 100.1m, 100.9m, 50.0m, 200.5m }; int[] order = { 3, 1, 0, 2 };
            var mods = new JsonObject { ["Bridge"] = "b", ["Contracts"] = "c", ["Simulation"] = "s" };
            var res = new JsonObject { ["GameId"] = "g1", ["LoadId"] = "l1", ["Turn"] = endTurn, ["SandboxFrame"] = 100, ["DefinitionName"] = "End", ["TriggeredConditionType"] = "MaxTurns", ["FirstPlaceEmpireIndex"] = 3, ["Standings"] = new JsonArray(order.Select((k, i) => (JsonNode)new JsonObject { ["Rank"] = i + 1, ["EmpireIndex"] = k, ["FinalFame"] = scores[k] }).ToArray()) };
            var refDoc = new JsonObject { ["GameId"] = "g1", ["LoadId"] = "l1", ["Build"] = new JsonObject { ["Game"] = mods.DeepClone() }, ["FingerprintVersion"] = 14, ["Turn"] = 356, ["StopTurn"] = endTurn, ["Verified"] = true, ["Players"] = new JsonArray(0, 1, 2, 3), ["RequireManualBattles"] = true };
            var ov = new JsonObject(); for (int i = 0; i < 4; i++) ov[i.ToString()] = new JsonObject { ["Model"] = models[i], ["Stream"] = false };
            var m = new JsonObject { ["Status"] = "Completed", ["GameId"] = "g1", ["LastLoadId"] = "l1", ["TotalTurnsCompleted"] = turns.Length, ["LastRecordedTurn"] = turns[^1], ["ConfirmedGameEnd"] = true, ["RunId"] = "r1", ["FirstRecordedTurn"] = 356, ["NumberOfMajorEmpires"] = 4, ["PendingOrders"] = actions.Count(z => z["Outcome"]?.GetValue<string>() == "PendingOrUnverified"), ["TotalLlmCalls"] = llm.Count, ["TurnControlRows"] = actions.Count(z => z["Outcome"]?.GetValue<string>() == "TurnControl"), ["PluginVersion"] = "0.6.20", ["GameResult"] = res.DeepClone(), ["Build"] = refDoc["Build"]!.DeepClone(), ["FinalStandings"] = new JsonArray(order.Select((k, i) => (JsonNode)new JsonObject { ["EmpireIndex"] = k, ["FameExact"] = scores[k], ["FameRank"] = i + 1 }).ToArray()), ["AppliedOrders"] = actions.Count(z => z["Outcome"]?.GetValue<string>() == "Applied"), ["RejectedOrders"] = 0, ["TotalCommandsExecuted"] = actions.Count, ["TotalCommandsSucceeded"] = actions.Count, ["TotalCommandsFailed"] = 0, ["RedactedConfig"] = new JsonObject { ["DefaultModelProfile"] = new JsonObject { ["Model"] = models[0] }, ["PlayerSeats"] = new JsonArray(0, 1, 2, 3), ["RequireManualBattles"] = true, ["EmpireModelOverrides"] = ov } };
            var board = new JsonObject { ["GameId"] = "g1", ["LoadId"] = "l1", ["NumberOfMajorEmpires"] = 4, ["NativeTieBreakRuleMatched"] = true, ["Schema"] = 1, ["RunId"] = "r1", ["Mode"] = "NativeScoreboard", ["PluginVersion"] = "0.6.20", ["EndGameStatus"] = "EndGame", ["CurrentSandboxState"] = "SandboxState_GameOver", ["Turn"] = endTurn, ["SandboxFrame"] = 100, ["Modules"] = mods.DeepClone(), ["InitialEndSignal"] = new JsonObject { ["Turn"] = endTurn, ["SandboxFrame"] = 96, ["EndGameStatus"] = "EndGame", ["CurrentSandboxState"] = "SandboxState_GameOver" }, ["FinalScoreboard"] = new JsonObject { ["EndGameStatus"] = "EndGame", ["DefinitionName"] = "End", ["TriggeredConditionType"] = "MaxTurns", ["RankedEmpireIndexes"] = new JsonArray(order.Select(x => (JsonNode)x).ToArray()), ["FinalFamePerEmpireIndex"] = new JsonArray(scores.Select(x => (JsonNode)x).ToArray()) } };
            WriteJsonl(Path.Combine(dir, "scenario_reference.json"), refDoc); WriteJsonl(Path.Combine(dir, "game_result.json"), res); WriteJsonl(Path.Combine(dir, "match_manifest.json"), m); WriteJsonl(Path.Combine(dir, "native_scoreboard.json"), board);
        }

        private static string Sha256Lower(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();
        private static string WriteChainedActions(string path, List<JsonObject> rows) { string prev = new string('0', 64), first = ""; foreach (JsonObject r in rows) { r["PrevHash"] = prev; prev = Sha256Lower(Utf8NoBom.GetBytes(CanonicalJson(r))); r["Hash"] = prev; if (first.Length == 0) first = prev; } WriteJsonl(path, rows.ToArray()); return first; }
        private static string CanonicalJson(JsonNode? n) => n switch { null => "null", JsonObject o => "{" + string.Join(",", o.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => JsonSerializer.Serialize(k.Key) + ":" + CanonicalJson(k.Value))) + "}", JsonArray a => "[" + string.Join(",", a.Select(CanonicalJson)) + "]", _ => n.ToJsonString() };
        private static void WriteJsonl(string path, params JsonObject[] rows) => File.WriteAllText(path, string.Join("\n", rows.Select(r => r.ToJsonString())) + "\n", Utf8NoBom);
        private static (int Rc, string Out, string Err) RunAudit(string cli, string dir) => RunCli(cli, "audit-run", dir, "--require-action-audit", "--expected-models", ExpectedModels, "--strict-admission", "--require-wire-matches", "--require-scoreboard", "--require-hash-chain", "--min-turns", "2");
        private static (int Rc, string Out, string Err) RunCli(string exe, params string[] args) { var psi = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = Utf8NoBom, StandardErrorEncoding = Utf8NoBom }; foreach (string a in args) psi.ArgumentList.Add(a); using Process? p = Process.Start(psi); Assert(p != null, "Failed to launch cli."); var o = p!.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync(); p.WaitForExit(30000); return (p.ExitCode, o.GetAwaiter().GetResult(), e.GetAwaiter().GetResult()); }
        private static void WithTempDir(Action<string> body) { string d = Path.Combine(Path.GetTempPath(), "sr28r2_up_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(d); try { body(d); } finally { if (Directory.Exists(d)) Directory.Delete(d, true); } }
        private static string? FindNativeCli(string root) { string b = Path.Combine(root, "tools", "NativeArenaCli", "bin"); foreach (string n in new[] { "native_arena_cli.exe", "native_arena_cli" }) { string p = Path.Combine(b, n); if (File.Exists(p)) return p; } return null; }
        private static string ReadClean(string path, int maxLines) { Assert(File.Exists(path), "Missing: " + path); byte[] raw = File.ReadAllBytes(path); Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), "BOM in " + path); Assert(!raw.Contains((byte)'\r'), "CR in " + path); string t = Utf8NoBom.GetString(raw); int lines = t.Length == 0 ? 0 : t.Count(c => c == '\n') + (t.EndsWith('\n') ? 0 : 1); Assert(lines <= maxLines, path + " > " + maxLines + " lines (" + lines + ")."); Assert(!t.Contains("sk-" + "st-", StringComparison.Ordinal), "Secret in " + path); return t; }
        private static void Assert(bool cond, string msg) { if (!cond) throw new InvalidOperationException("SR28r2-UP assertion failed: " + msg); }
        private static string FindRepoRoot() { foreach (string st in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() }) { string? c = st; while (!string.IsNullOrEmpty(c)) { if (File.Exists(Path.Combine(c, "HumankindLLMArena.sln"))) return c; c = Path.GetDirectoryName(c); } } throw new DirectoryNotFoundException("No HumankindLLMArena.sln."); }
    }
}
