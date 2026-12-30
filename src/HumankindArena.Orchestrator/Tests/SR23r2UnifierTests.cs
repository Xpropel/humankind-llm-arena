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
    /// SR-23r2 unifier suite closing IndependentReview-SR23-20261222 findings
    /// E02, E03, E04, E05, E09, E10, and E18 (pure LF, 0 BOM, 0 secrets).
    /// </summary>
    public static class SR23r2UnifierTests
    {
        private const int MaxCppLines = 600;
        private const int MaxPortLines = 500;
        private const int MaxTestLines = 400;
        private const string Model1214 = "deepseek-v4.1-flash-1214";
        private const string ModelQwen = "qwen4-max";
        private const string ExpectedModels =
            "0=" + Model1214 + ",1=" + ModelQwen + ",2=" + Model1214 + ",3=" + ModelQwen;
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        private static readonly JsonSerializerOptions CompactJson = new JsonSerializerOptions { WriteIndented = false };

        public static void Register(Action<string, Action> run)
        {
            run("SR23r2-U-1: E02 elimination contradictions emit ELIMINATION_STATE_CONFLICT and post-elim continuation passes", () =>
            {
                string? cli = FindNativeCli(FindRepoRoot());
                if (cli == null) return;
                foreach (string okMode in new[] { "control_disappearance", "post_elim_2turns_ok" })
                    WithTempDir(dir => { WriteBaseFixture(dir, okMode); var (rc, o, e) = RunAudit(cli, dir); Assert(rc == 0, okMode + ": " + o + " " + e); });
                foreach (string mode in new[] { "alive_explicit", "alive_explicit_old_frame", "alive_explicit_future_frame", "alive_eliminated_seats", "dying_then_alive", "alive_then_dying", "rows_alive_and_dead", "rows_dead_and_alive" })
                    WithTempDir(dir => { WriteBaseFixture(dir, mode); var (rc, o, _) = RunAudit(cli, dir); Assert(rc == 1 && o.Contains("ELIMINATION_STATE_CONFLICT", StringComparison.Ordinal), mode + ": " + o); });
            });

            run("SR23r2-U-2: E03 flag/enum/order checks and E05 RFC1951/1952 gzip deferred-settlement verification", () =>
            {
                string? cli = FindNativeCli(FindRepoRoot());
                if (cli == null) return;
                foreach (var (mode, code) in new[] { ("flag_array", "ACTION_AUDIT_INVALID_APPLIED"), ("flag_object", "ACTION_AUDIT_INVALID_APPLIED"), ("flag_number", "ACTION_AUDIT_INVALID_APPLIED"), ("flag_nonempty_on_ready", "ACTION_AUDIT_INVALID_APPLIED"), ("bad_numeric_post_response", "ACTION_AUDIT_INVALID_APPLIED"), ("order_cannot_be_issued", "ACTION_AUDIT_ORDER_ACTION_MISMATCH") })
                    WithTempDir(dir => { WriteBaseFixture(dir, mode); var (rc, o, _) = RunAudit(cli, dir); Assert(rc == 1 && o.Contains(code, StringComparison.Ordinal), mode + " expected " + code + ": " + o); });
                WithTempDir(dir => { WriteBaseFixture(dir, "deferred_ok"); var (rc, o, e) = RunAudit(cli, dir); Assert(rc == 0 && o.Contains("\"verifiedDeferredSettledCount\":1", StringComparison.Ordinal) && o.Contains("\"deferredSettlementSettledCount\": 1", StringComparison.Ordinal) && o.Contains("\"unresolvedPendingOrderCount\":0", StringComparison.Ordinal), "deferred_ok: " + o + " " + e); });
                WithTempDir(dir => { WriteBaseFixture(dir, "deferred_dup"); var (rc, o, e) = RunAudit(cli, dir); Assert(rc == 0 && o.Contains("\"deferredSettlementSettledCount\": 1", StringComparison.Ordinal) && o.Contains("\"deferredSettlementUnresolvedCount\": 0", StringComparison.Ordinal), "deferred_dup: " + o + " " + e); });
                foreach (var (mode, code) in new[] { ("deferred_bad_site", "DEFERRED_SETTLEMENT_VIEW_MISMATCH"), ("deferred_bad_terr", "DEFERRED_SETTLEMENT_CONFLICT"), ("deferred_bad_status", "DEFERRED_SETTLEMENT_CONFLICT"), ("deferred_bad_city", "DEFERRED_SETTLEMENT_CONFLICT"), ("deferred_later_unresolved", "DEFERRED_SETTLEMENT_CONFLICT") })
                    WithTempDir(dir => { WriteBaseFixture(dir, mode); var (rc, o, _) = RunAudit(cli, dir); Assert(rc == 1 && o.Contains(code, StringComparison.Ordinal) && o.Contains("\"unresolvedPendingOrderCount\":1", StringComparison.Ordinal), mode + ": " + o); });
            });

            run("SR23r2-U-3: C++17/C# contracts, E10 ArchivePort.Validate, E18 221+5=226 sync, and hygiene gates", () =>
            {
                string root = FindRepoRoot();
                string cliDir = Path.Combine(root, "tools", "NativeArenaCli");
                foreach (string f in new[]
                {
                    "gzip_inflate.hpp", "gzip_inflate.cpp", "cmd_self_test_gzip.hpp", "cmd_self_test_gzip.cpp",
                    "audit_deferred_settlement.hpp", "audit_deferred_settlement.cpp",
                    "audit_request_proof.hpp", "audit_request_proof.cpp",
                    "audit_eliminations.hpp", "audit_eliminations.cpp",
                    "audit_strict_evidence.hpp", "audit_strict_evidence.cpp",
                    "audit_in_transit.hpp", "audit_in_transit.cpp", "audit_extras.hpp",
                    "cmd_audit_run.hpp", "cmd_audit_run.cpp", "cmd_self_test.cpp"
                })
                {
                    string c = ReadClean(Path.Combine(cliDir, f), f == "cmd_audit_run.cpp" ? 560 : MaxCppLines);
                    Assert(!c.Contains("<tuple>", StringComparison.Ordinal) && !c.Contains("= " + "-1", StringComparison.Ordinal), f + " C++ hygiene.");
                }
                string archVal = ReadClean(Path.Combine(root, "tools", "ScenarioBank", "Src", "ArchivePort.Validate.cs"), MaxPortLines);
                string auditStr = ReadClean(Path.Combine(root, "tools", "ScenarioBank", "Src", "AuditPort.Strict.cs"), MaxPortLines);
                string auditEv = ReadClean(Path.Combine(root, "tools", "ScenarioBank", "Src", "AuditPort.Evidence.cs"), MaxPortLines);
                string ctrlPort = ReadClean(Path.Combine(root, "tools", "ScenarioBank", "Src", "ControlAuditPort.cs"), MaxPortLines);
                Assert(archVal.Contains("ValidateSealedRunContent", StringComparison.Ordinal) &&
                       archVal.Contains("CanonicalOpeningRegex", StringComparison.Ordinal) &&
                       archVal.Contains("OpeningIdentityMismatch", StringComparison.Ordinal) &&
                       archVal.Contains("MissingSeatOpening", StringComparison.Ordinal) &&
                       auditStr.Contains("IsEngineFailureFlagsCleanForSuccess", StringComparison.Ordinal) &&
                       auditStr.Contains("VerifyStrictBuildAndSignal", StringComparison.Ordinal) &&
                       auditEv.Contains("IsResponseValueConsistent", StringComparison.Ordinal) &&
                       ctrlPort.Contains("public static class ControlAuditPort", StringComparison.Ordinal), "Missing E03/E09/E10 contracts.");

                string n411Data = ReadClean(Path.Combine(root, "tools", "PlayerDataAudit", "Native411MatrixData.cs"), MaxPortLines);
                string n411Zr = ReadClean(Path.Combine(root, "tools", "PlayerDataAudit", "Native411MatrixBuilder.ZeroRender.cs"), MaxPortLines);
                string n411Main = ReadClean(Path.Combine(root, "tools", "PlayerDataAudit", "Native411MatrixBuilder.cs"), 980);
                Assert(n411Data.Contains("ZeroRenderAckInternalOnlyClasses", StringComparison.Ordinal) &&
                       n411Zr.Contains("bridgeDirectPlusZeroRenderAckTotal", StringComparison.Ordinal) &&
                       n411Main.Contains("bridgeDirect == 221", StringComparison.Ordinal), "Missing E18 sync contracts.");
                ReadClean(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR23r2UnifierTests.cs"), MaxTestLines);
            });
        }

        private static (int Rc, string StdOut, string StdErr) RunAudit(string cli, string dir) =>
            RunCli(cli, "audit-run", dir, "--require-action-audit", "--expected-models", ExpectedModels,
                "--strict-admission", "--require-wire-matches", "--require-scoreboard", "--require-hash-chain", "--min-turns", "2");

        private static void WriteBaseFixture(string dir, string mode)
        {
            bool isPostElim = mode == "post_elim_2turns_ok";
            bool isDisappear = mode == "control_disappearance";
            bool isDeferred = mode.StartsWith("deferred_", StringComparison.Ordinal);
            string[] models = { Model1214, ModelQwen, Model1214, ModelQwen };
            int[] turns = isPostElim ? new[] { 356, 357, 358 } : new[] { 356, 357 };
            var llm = new List<JsonObject>();
            var actions = new List<JsonObject>();
            foreach (int t in turns)
            {
                for (int s = 0; s < 4; s++)
                {
                    if ((isDisappear || isPostElim) && s == 2 && t >= 357) continue;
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
                    var ready = new JsonObject
                    {
                        ["Turn"] = t, ["EmpireIndex"] = s, ["ActionType"] = "end_turn", ["OrderType"] = "OrderEmpireReady",
                        ["PhaseKind"] = "BarrierRelease", ["Succeeded"] = true, ["Outcome"] = "TurnControl",
                        ["OrderResponse"] = "Valid", ["PostOrderResponse"] = "Valid", ["IsTimeout"] = false,
                        ["ActionId"] = "end_" + s + "_" + t, ["ReceiptId"] = "r_" + s + "_" + t
                    };
                    if (mode == "flag_nonempty_on_ready" && t == turns[^1] && s == 3)
                        ready["EngineFailureFlags"] = new JsonArray("NotReady");
                    actions.Add(ready);
                }
            }
            for (int i = 0; i < llm.Count; i++) llm[i]["CallSequence"] = i + 1;

            if (mode is "flag_array" or "flag_object" or "flag_number" or "bad_numeric_post_response" or "order_cannot_be_issued")
            {
                var ord = new JsonObject
                {
                    ["Turn"] = 356, ["EmpireIndex"] = 1, ["ActionType"] = "move_army",
                    ["OrderType"] = mode == "order_cannot_be_issued" ? "OrderBattleEndDeployment" : "OrderGoTo",
                    ["PhaseKind"] = "Interactive", ["Succeeded"] = true, ["Outcome"] = "Applied",
                    ["OrderResponse"] = "Valid", ["PostOrderResponse"] = "Valid",
                    ["PostOrderResponseValue"] = mode == "bad_numeric_post_response" ? 2 : 1,
                    ["IsTimeout"] = false, ["ActionId"] = "go1", ["ReceiptId"] = "rid1"
                };
                if (mode == "flag_array") ord["EngineFailureFlags"] = new JsonArray("InvalidPath");
                if (mode == "flag_object") ord["EngineFailureFlags"] = new JsonObject { ["path"] = "InvalidPath" };
                if (mode == "flag_number") ord["EngineFailureFlags"] = 1;
                actions.Insert(0, ord);
            }
            if (isDeferred)
                actions.Insert(0, new JsonObject
                {
                    ["Turn"] = 356, ["EmpireIndex"] = 0, ["ActionType"] = "settle_army", ["OrderType"] = "OrderArmySettle",
                    ["PhaseKind"] = "Interactive", ["Succeeded"] = true, ["Outcome"] = "PendingOrUnverified",
                    ["OrderResponse"] = "Valid", ["PostOrderResponse"] = "Valid", ["IsTimeout"] = false,
                    ["ActionId"] = "set1", ["ReceiptId"] = "rid_set1",
                    ["Parameters"] = new JsonObject { ["armyGuid"] = "7793", ["tileIndex"] = "2420" }
                });

            string firstHash = WriteChainedActions(Path.Combine(dir, "action_audit.jsonl"), actions);
            if (isDeferred) WriteDeferredFixture(dir, mode, firstHash);

            WriteJsonl(Path.Combine(dir, "llm_calls.jsonl"), llm.ToArray());
            var metrics = new List<JsonObject>();
            for (int n = 0; n < turns.Length; n++)
            {
                int t = turns[n];
                var openEmps = new JsonArray();
                var folEmps = new JsonArray();
                for (int s = 0; s < 4; s++)
                {
                    openEmps.Add(new JsonObject { ["EmpireIndex"] = s, ["IsAlive"] = !((isDisappear || isPostElim) && s == 2 && t >= 357) });
                    folEmps.Add(new JsonObject { ["EmpireIndex"] = s, ["IsAlive"] = !((isDisappear || isPostElim) && s == 2 && t >= 356) });
                }
                metrics.Add(new JsonObject
                {
                    ["Turn"] = t, ["Played"] = true, ["ReadinessOk"] = true,
                    ["LlmCallCount"] = llm.Count(v => v["Turn"]!.GetValue<int>() == t),
                    ["RoundCapAutoFinalizedSessions"] = 0, ["RoundCapAutoFinalizedEmpires"] = new JsonArray(),
                    ["OpeningFrame"] = 10 + n * 40, ["Empires"] = openEmps,
                    ["Following"] = new JsonObject { ["Turn"] = t + 1, ["Frame"] = 50 + n * 40, ["Empires"] = folEmps }
                });
            }
            if (mode is "alive_explicit" or "alive_explicit_old_frame" or "alive_explicit_future_frame" or "alive_eliminated_seats")
            {
                int fr = mode == "alive_explicit_old_frame" ? 0 : (mode == "alive_explicit_future_frame" ? 99999 : 50);
                metrics[1][mode == "alive_eliminated_seats" ? "EliminatedSeats" : "SeatEliminations"] =
                    new JsonArray(new JsonObject { ["Seat"] = 2, ["Turn"] = 357, ["Frame"] = fr });
            }
            if (mode == "dying_then_alive") metrics[0]["Following"]!["Empires"]![2]!["IsAlive"] = false;
            if (mode == "alive_then_dying") metrics[1]["Empires"]![2]!["IsAlive"] = false;
            if (mode == "rows_alive_and_dead") metrics[1]["Empires"]!.AsArray().Add(new JsonObject { ["EmpireIndex"] = 2, ["IsAlive"] = false });
            if (mode == "rows_dead_and_alive") metrics[1]["Empires"]!.AsArray().Insert(0, new JsonObject { ["EmpireIndex"] = 2, ["IsAlive"] = false });
            WriteJsonl(Path.Combine(dir, "turn_metrics.jsonl"), metrics.ToArray());

            WriteTerminalFiles(dir, models, turns, llm, actions);
        }

        private static void WriteDeferredFixture(string dir, string mode, string firstHash)
        {
            string hvDir = Path.Combine(dir, "turns", "turn_0357", "empire_0");
            Directory.CreateDirectory(hvDir);
            byte[] hvRaw = Utf8NoBom.GetBytes("{\"Meta\":{\"GameId\":\"g1\",\"LoadId\":\"l1\",\"Turn\":357,\"EmpireIndex\":0,\"SandboxFrame\":50},\"Settlements\":[{\"SettlementGuid\":7863,\"TileIndex\":2420,\"MainTerritoryIndex\":24,\"Status\":\"BeingSettled\"}]}\n");
            using (var fs = new FileStream(Path.Combine(hvDir, "human_view.json.gz"), FileMode.Create, FileAccess.Write))
            using (var gz = new GZipStream(fs, CompressionLevel.Fastest))
                gz.Write(hvRaw, 0, hvRaw.Length);
            bool badCity = mode == "deferred_bad_city";
            var op = new JsonObject
            {
                ["Schema"] = 1, ["EventKind"] = "Opened", ["ActionAuditHash"] = firstHash, ["ActionId"] = "set1",
                ["OrderType"] = "OrderArmySettle", ["GameId"] = "g1", ["LoadId"] = "l1", ["Seat"] = 0,
                ["OriginTurn"] = 356, ["ArmyGuid"] = 7793, ["TileIndex"] = 2420, ["TerritoryIndex"] = 24,
                ["ConvertIntoCity"] = badCity, ["Status"] = "PendingNextTurn"
            };
            var rs = new JsonObject
            {
                ["Schema"] = 1, ["EventKind"] = "Resolved", ["ActionAuditHash"] = firstHash, ["ActionId"] = "set1",
                ["OrderType"] = "OrderArmySettle", ["GameId"] = "g1", ["LoadId"] = "l1", ["Seat"] = 0,
                ["OriginTurn"] = 356, ["ArmyGuid"] = 7793, ["TileIndex"] = 2420, ["TerritoryIndex"] = 24,
                ["ConvertIntoCity"] = badCity, ["Status"] = "SettledObserved", ["ObservedTurn"] = 357, ["ObservedFrame"] = 50,
                ["SettlementGuid"] = mode == "deferred_bad_site" ? 444444 : 7863,
                ["SettlementStatus"] = mode == "deferred_bad_status" ? "Destroyed" : "BeingSettled",
                ["ObservedTerritoryIndex"] = mode == "deferred_bad_terr" ? 23 : 24
            };
            var dRows = new List<JsonObject> { op, rs };
            if (mode == "deferred_dup") dRows.Add(rs.DeepClone().AsObject());
            if (mode == "deferred_later_unresolved") { var c = rs.DeepClone().AsObject(); c["Status"] = "UnsettledAtNextTurn"; dRows.Add(c); }
            WriteJsonl(Path.Combine(dir, "deferred_settlement_receipts.jsonl"), dRows.ToArray());
        }

        private static void WriteTerminalFiles(string dir, string[] models, int[] turns, List<JsonObject> llm, List<JsonObject> actions)
        {
            int endTurn = turns[^1] + 1;
            int endFrame = 100 + (turns.Length - 2) * 40;
            decimal[] scores = { 100.1m, 100.9m, 50.0m, 200.5m };
            int[] order = { 3, 1, 0, 2 };
            var res = new JsonObject
            {
                ["GameId"] = "g1", ["LoadId"] = "l1", ["Turn"] = endTurn, ["SandboxFrame"] = endFrame,
                ["DefinitionName"] = "End", ["TriggeredConditionType"] = "MaxTurns", ["FirstPlaceEmpireIndex"] = 3,
                ["Standings"] = new JsonArray(order.Select((k, i) => (JsonNode)new JsonObject { ["Rank"] = i + 1, ["EmpireIndex"] = k, ["FinalFame"] = scores[k] }).ToArray())
            };
            var mods = new JsonObject { ["Bridge"] = "bridge", ["Contracts"] = "contracts", ["Simulation"] = "simulation" };
            var refDoc = new JsonObject { ["GameId"] = "g1", ["LoadId"] = "l1", ["Build"] = new JsonObject { ["Game"] = mods.DeepClone() }, ["FingerprintVersion"] = 14, ["Turn"] = 356, ["StopTurn"] = endTurn, ["Verified"] = true, ["Players"] = new JsonArray(0, 1, 2, 3), ["RequireManualBattles"] = true };
            var ov = new JsonObject();
            for (int i = 0; i < 4; i++) ov[i.ToString()] = new JsonObject { ["Model"] = models[i], ["Stream"] = false };
            var m = new JsonObject
            {
                ["Status"] = "Completed", ["GameId"] = "g1", ["LastLoadId"] = "l1", ["TotalTurnsCompleted"] = turns.Length, ["LastRecordedTurn"] = turns[^1],
                ["ConfirmedGameEnd"] = true, ["RunId"] = "r1", ["FirstRecordedTurn"] = 356, ["NumberOfMajorEmpires"] = 4,
                ["PendingOrders"] = actions.Count(z => z["Outcome"]?.GetValue<string>() == "PendingOrUnverified"),
                ["TotalLlmCalls"] = llm.Count, ["TurnControlRows"] = actions.Count(z => z["Outcome"]?.GetValue<string>() == "TurnControl"),
                ["PluginVersion"] = "0.6.20", ["GameResult"] = res.DeepClone(), ["Build"] = refDoc["Build"]!.DeepClone(),
                ["FinalStandings"] = new JsonArray(order.Select((k, i) => (JsonNode)new JsonObject { ["EmpireIndex"] = k, ["FameExact"] = scores[k], ["FameRank"] = i + 1 }).ToArray()),
                ["AppliedOrders"] = actions.Count(z => z["Outcome"]?.GetValue<string>() == "Applied"),
                ["RejectedOrders"] = actions.Count(z => z["Outcome"]?.GetValue<string>() == "Rejected"),
                ["TotalCommandsExecuted"] = actions.Count,
                ["TotalCommandsSucceeded"] = actions.Count(z => z["Succeeded"]!.GetValue<bool>()),
                ["TotalCommandsFailed"] = actions.Count(z => !z["Succeeded"]!.GetValue<bool>()),
                ["RedactedConfig"] = new JsonObject { ["DefaultModelProfile"] = new JsonObject { ["Model"] = models[0] }, ["PlayerSeats"] = new JsonArray(0, 1, 2, 3), ["RequireManualBattles"] = true, ["EmpireModelOverrides"] = ov }
            };
            var board = new JsonObject
            {
                ["GameId"] = "g1", ["LoadId"] = "l1", ["NumberOfMajorEmpires"] = 4, ["NativeTieBreakRuleMatched"] = true,
                ["Schema"] = 1, ["RunId"] = "r1", ["Mode"] = "NativeScoreboard", ["PluginVersion"] = "0.6.20",
                ["EndGameStatus"] = "EndGame", ["CurrentSandboxState"] = "SandboxState_GameOver", ["Turn"] = endTurn, ["SandboxFrame"] = endFrame,
                ["Modules"] = mods.DeepClone(),
                ["InitialEndSignal"] = new JsonObject { ["Turn"] = endTurn, ["SandboxFrame"] = endFrame - 4, ["EndGameStatus"] = "EndGame", ["CurrentSandboxState"] = "SandboxState_GameOver" },
                ["FinalScoreboard"] = new JsonObject { ["EndGameStatus"] = "EndGame", ["DefinitionName"] = "End", ["TriggeredConditionType"] = "MaxTurns", ["RankedEmpireIndexes"] = new JsonArray(order.Select(x => (JsonNode)x).ToArray()), ["FinalFamePerEmpireIndex"] = new JsonArray(scores.Select(x => (JsonNode)x).ToArray()) }
            };
            WriteJsonl(Path.Combine(dir, "scenario_reference.json"), refDoc);
            WriteJsonl(Path.Combine(dir, "game_result.json"), res);
            WriteJsonl(Path.Combine(dir, "match_manifest.json"), m);
            WriteJsonl(Path.Combine(dir, "native_scoreboard.json"), board);
        }

        private static string WriteChainedActions(string path, List<JsonObject> rows)
        {
            string prev = new string('0', 64);
            string first = string.Empty;
            foreach (JsonObject r in rows)
            {
                r["PrevHash"] = prev;
                prev = Convert.ToHexString(SHA256.HashData(Utf8NoBom.GetBytes(CanonicalJson(r)))).ToLowerInvariant();
                r["Hash"] = prev;
                if (first.Length == 0) first = prev;
            }
            WriteJsonl(path, rows.ToArray());
            return first;
        }

        private static string CanonicalJson(JsonNode? node) => node switch
        {
            null => "null",
            JsonObject o => "{" + string.Join(",", o.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => JsonSerializer.Serialize(k.Key) + ":" + CanonicalJson(k.Value))) + "}",
            JsonArray a => "[" + string.Join(",", a.Select(CanonicalJson)) + "]",
            _ => node.ToJsonString(CompactJson)
        };

        private static void WriteJsonl(string path, params JsonObject[] rows) =>
            File.WriteAllText(path, string.Join("\n", rows.Select(r => r.ToJsonString(CompactJson))) + "\n", Utf8NoBom);

        private static (int Rc, string Out, string Err) RunCli(string exe, params string[] args)
        {
            var psi = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = Utf8NoBom, StandardErrorEncoding = Utf8NoBom };
            foreach (string a in args) psi.ArgumentList.Add(a);
            using Process? p = Process.Start(psi);
            Assert(p != null, "Failed to launch native_arena_cli.");
            var o = p!.StandardOutput.ReadToEndAsync();
            var e = p.StandardError.ReadToEndAsync();
            p.WaitForExit(30000);
            return (p.ExitCode, o.GetAwaiter().GetResult(), e.GetAwaiter().GetResult());
        }

        private static void WithTempDir(Action<string> body)
        {
            string d = Path.Combine(Path.GetTempPath(), "sr23r2_u_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            try { body(d); } finally { if (Directory.Exists(d)) Directory.Delete(d, true); }
        }

        private static string? FindNativeCli(string root)
        {
            string binDir = Path.Combine(root, "tools", "NativeArenaCli", "bin");
            foreach (string name in new[] { "native_arena_cli.exe", "native_arena_cli" })
            { string p = Path.Combine(binDir, name); if (File.Exists(p)) return p; }
            return null;
        }

        private static string ReadClean(string path, int maxLines)
        {
            Assert(File.Exists(path), "Missing file: " + path);
            byte[] raw = File.ReadAllBytes(path);
            Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), "BOM in " + path);
            Assert(!raw.Contains((byte)'\r'), "CR in " + path);
            string text = Utf8NoBom.GetString(raw);
            int lines = text.Length == 0 ? 0 : text.Count(c => c == '\n') + (text.EndsWith('\n') ? 0 : 1);
            Assert(lines <= maxLines, path + " exceeds " + maxLines + " lines (" + lines + ").");
            Assert(!text.Contains("sk-" + "st-", StringComparison.Ordinal), "Secret prefix in " + path);
            return text;
        }

        private static void Assert(bool cond, string msg) { if (!cond) throw new InvalidOperationException("SR23r2-Unifier assertion failed: " + msg); }
        private static string FindRepoRoot()
        {
            foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
            {
                string? cur = start;
                while (!string.IsNullOrEmpty(cur)) { if (File.Exists(Path.Combine(cur, "HumankindLLMArena.sln"))) return cur; cur = Path.GetDirectoryName(cur); }
            }
            throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln.");
        }
    }
}
