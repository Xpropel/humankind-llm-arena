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
    /// SR-21 unifier suite covering SR20r2-P1-1 (BarrierRelease ReceiptId=null, OrderBattleRetreat prose),
    /// SR20r2-P1-3 (D15 SettledObserved cross-verification preserving raw pendingOrderCount), and the
    /// SR-21 6-turn ManualAll T93 scenario spec (TimeoutSeconds=37800, globally unique).
    /// </summary>
    public static class SR21UnifierPatchTests
    {
        private const int MaxCppLines = 600;
        private const int MaxTestLines = 1000;
        private const string Model1214 = "deepseek-v4.1-flash-1214";
        private const string ModelQwen = "qwen4-max";
        private const string ExpectedModels =
            "0=" + Model1214 + ",1=" + ModelQwen + ",2=" + Model1214 + ",3=" + ModelQwen;

        private static readonly UTF8Encoding Utf8NoBom =
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        public static void Register(Action<string, Action> run)
        {
            run("SR21-UP-1: BarrierRelease null ReceiptId, OrderBattleRetreat prose, and D15 SettledObserved cross-check", () =>
            {
                string root = FindRepoRoot();
                string cli = FindNativeCli(root);

                WithTempDir(dir =>
                {
                    WriteCase(dir, "barrier_null_rid");
                    var (rc, stdout, stderr) = RunAudit(cli, dir);
                    Assert(rc == 0, "BarrierRelease ReceiptId=null must pass: out=" + stdout + " err=" + stderr);
                });
                WithTempDir(dir =>
                {
                    WriteCase(dir, "missing_receipt_ordinary");
                    var (rc, stdout, _) = RunAudit(cli, dir);
                    Assert(rc == 1 && stdout.Contains("ACTION_AUDIT_REQUIRED_FIELD_MISSING", StringComparison.Ordinal),
                        "Ordinary action missing ReceiptId must fail: " + stdout);
                });
                WithTempDir(dir =>
                {
                    WriteCase(dir, "retreat_applied_ok");
                    var (rc, stdout, stderr) = RunAudit(cli, dir);
                    Assert(rc == 0, "OrderBattleRetreat prose must pass: out=" + stdout + " err=" + stderr);
                });
                WithTempDir(dir =>
                {
                    WriteCase(dir, "attack_unverified_bad");
                    var (rc, stdout, _) = RunAudit(cli, dir);
                    Assert(rc == 1 && stdout.Contains("ACTION_AUDIT_INVALID_APPLIED", StringComparison.Ordinal),
                        "OrderBattleAttack unverified target must fail: " + stdout);
                });
                WithTempDir(dir =>
                {
                    WriteCase(dir, "deferred_settled_ok");
                    var (rc, stdout, stderr) = RunAudit(cli, dir);
                    Assert(rc == 0 &&
                           stdout.Contains("\"pendingOrderCount\":1", StringComparison.Ordinal) &&
                           stdout.Contains("\"verifiedDeferredSettledCount\":1", StringComparison.Ordinal) &&
                           stdout.Contains("\"unresolvedPendingOrderCount\":0", StringComparison.Ordinal),
                        "D15 SettledObserved must verify without altering pendingOrderCount: out=" + stdout + " err=" + stderr);
                });
                foreach (string bad in new[] { "deferred_wrong_hash", "deferred_unsettled", "deferred_zero_guid", "deferred_wrong_tile" })
                {
                    WithTempDir(dir =>
                    {
                        WriteCase(dir, bad);
                        var (rc, stdout, _) = RunAudit(cli, dir);
                        Assert(rc == 1 &&
                               stdout.Contains("ACTION_AUDIT_PENDING_ORDER", StringComparison.Ordinal) &&
                               stdout.Contains("\"pendingOrderCount\":1", StringComparison.Ordinal) &&
                               stdout.Contains("\"verifiedDeferredSettledCount\":0", StringComparison.Ordinal) &&
                               stdout.Contains("\"unresolvedPendingOrderCount\":1", StringComparison.Ordinal),
                            bad + " must remain unresolved ACTION_AUDIT_PENDING_ORDER: " + stdout);
                    });
                }
            });

            run("SR21-UP-2: T93 6-turn ManualAll scenario uniqueness, C++ hygiene, and zero-Python check", () =>
            {
                string root = FindRepoRoot();
                string specPath = Path.Combine(root, "docs", "sr21_scenarios", "sr21_T93_war_capture_peace_6turns.json");
                Assert(File.Exists(specPath), "Missing SR-21 T93 6-turn scenario spec.");
                JsonObject spec = JsonNode.Parse(ReadClean(specPath, 200))!.AsObject();
                Assert(spec["SourceTurn"]!.GetValue<int>() == 93 &&
                       spec["TargetTurn"]!.GetValue<int>() == 93 &&
                       spec["SeatCount"]!.GetValue<int>() == 4 &&
                       spec["TimeoutSeconds"]!.GetValue<int>() == 37800 &&
                       spec["SourceSha256"]!.GetValue<string>() == "ae77b3afa3848b172ea7e7a26e8c9c20e6dce2012e4726fbb3ce7719fe783fbf" &&
                       spec["Players"]!["Turns"]!.GetValue<int>() == 6 &&
                       spec["Players"]!["ManualBattles"]!.GetValue<bool>(),
                    "Invalid sr21_T93_war_capture_peace_6turns.json fields.");

                int hits = 0;
                foreach (string f in Directory.GetFiles(Path.Combine(root, "docs"), "*.json", SearchOption.AllDirectories))
                {
                    if (JsonNode.Parse(File.ReadAllText(f, Utf8NoBom)) is JsonObject obj &&
                        obj["TimeoutSeconds"] is JsonValue tv &&
                        tv.TryGetValue<int>(out int timeout) &&
                        timeout == 37800)
                        hits++;
                }
                Assert(hits == 1, $"Expected TimeoutSeconds=37800 to be globally unique, found {hits}.");

                string cliDir = Path.Combine(root, "tools", "NativeArenaCli");
                foreach (string f in new[] { "audit_extras.hpp", "audit_in_transit.cpp", "audit_scoreboard_manifest.cpp", "audit_strict_evidence.cpp", "audit_terminal.cpp" })
                {
                    string c = ReadClean(Path.Combine(cliDir, f), MaxCppLines);
                    Assert(!c.Contains("<tuple>", StringComparison.Ordinal) && !c.Contains("= " + "-1", StringComparison.Ordinal),
                        f + " violates C++17 hygiene.");
                }
                ReadClean(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR21UnifierPatchTests.cs"), MaxTestLines);
                string[] pyFiles = Directory.GetFiles(root, "*.py", SearchOption.AllDirectories)
                    .Where(p => !p.Contains(Path.DirectorySeparatorChar + ".git" + Path.DirectorySeparatorChar, StringComparison.Ordinal)).ToArray();
                Assert(pyFiles.Length == 0, $"Expected 0 *.py files, found {pyFiles.Length}.");
            });
        }

        private static (int Rc, string StdOut, string StdErr) RunAudit(string cli, string dir) =>
            RunCli(cli, "audit-run", dir, "--require-action-audit", "--expected-models", ExpectedModels,
                "--strict-admission", "--require-wire-matches", "--require-scoreboard", "--require-hash-chain", "--min-turns", "2");

        private static void WriteCase(string dir, string mode)
        {
            string[] models = { Model1214, ModelQwen, Model1214, ModelQwen };
            var llm = new List<JsonObject>();
            var actions = new List<JsonObject>();
            foreach (int t in new[] { 356, 357 })
            {
                for (int s = 0; s < 4; s++)
                {
                    string mp = Path.Combine(dir, "turns", $"turn_{t:D4}", $"empire_{s}", "session_complete.marker");
                    Directory.CreateDirectory(Path.GetDirectoryName(mp)!);
                    File.WriteAllText(mp, new JsonObject { ["GameId"] = "g1", ["LoadId"] = "l1", ["Turn"] = t, ["Seat"] = s }.ToJsonString() + "\n", Utf8NoBom);
                    llm.Add(new JsonObject
                    {
                        ["Turn"] = t, ["EmpireIndex"] = s, ["RequestedModel"] = models[s], ["ServedModel"] = models[s],
                        ["StreamRequested"] = false, ["SseChunkCount"] = 0, ["HttpStatusCode"] = 200, ["Succeeded"] = true,
                        ["WireMatches"] = true, ["ParseSucceeded"] = true, ["PromptTokens"] = 10, ["CachedTokens"] = 0,
                        ["CompletionTokens"] = 5, ["ReasoningTokens"] = 0, ["TotalTokens"] = 15, ["TotalElapsedMs"] = 12.5,
                        ["Round"] = 1, ["PhaseKind"] = "Interactive", ["SubPhaseIndex"] = 1, ["CallSequence"] = llm.Count + 1
                    });
                    var ready = new JsonObject
                    {
                        ["Turn"] = t, ["EmpireIndex"] = s, ["ActionType"] = "end_turn", ["OrderType"] = "OrderEmpireReady",
                        ["PhaseKind"] = "BarrierRelease", ["Succeeded"] = true, ["Outcome"] = "TurnControl",
                        ["OrderResponse"] = "Valid", ["PostOrderResponse"] = "Valid", ["IsTimeout"] = false,
                        ["ActionId"] = $"end_{s}_{t}", ["ReceiptId"] = mode == "barrier_null_rid" ? null : $"r_{s}_{t}"
                    };
                    actions.Add(ready);
                }
            }
            if (mode == "missing_receipt_ordinary")
                actions.Insert(0, new JsonObject
                {
                    ["Turn"] = 356, ["EmpireIndex"] = 1, ["ActionType"] = "move_army", ["OrderType"] = "OrderGoTo",
                    ["PhaseKind"] = "Interactive", ["Succeeded"] = true, ["Outcome"] = "Applied",
                    ["OrderResponse"] = "Valid", ["PostOrderResponse"] = "Valid", ["IsTimeout"] = false, ["ActionId"] = "go1"
                });
            if (mode == "retreat_applied_ok")
                actions.Insert(0, new JsonObject
                {
                    ["Turn"] = 356, ["EmpireIndex"] = 1, ["ActionType"] = "retreat_battle", ["OrderType"] = "OrderBattleRetreat",
                    ["PhaseKind"] = "Interactive", ["Succeeded"] = true, ["Outcome"] = "Applied",
                    ["OrderResponse"] = "Valid", ["PostOrderResponse"] = "Valid", ["IsTimeout"] = false,
                    ["ActionId"] = "ret1", ["ReceiptId"] = "rid_ret1",
                    ["VerificationMessage"] = "Your side started withdrawing from battle 5225. The final outcome and army destination are unverified."
                });
            if (mode == "attack_unverified_bad")
                actions.Insert(0, new JsonObject
                {
                    ["Turn"] = 356, ["EmpireIndex"] = 1, ["ActionType"] = "battle_tactical", ["OrderType"] = "OrderBattleAttack",
                    ["PhaseKind"] = "Interactive", ["Succeeded"] = true, ["Outcome"] = "Applied",
                    ["OrderResponse"] = "Valid", ["PostOrderResponse"] = "Valid", ["IsTimeout"] = false,
                    ["ActionId"] = "atk1", ["ReceiptId"] = "rid_atk1", ["VerificationMessage"] = "target outcome is unverified"
                });
            bool isDeferred = mode.StartsWith("deferred_", StringComparison.Ordinal);
            if (isDeferred)
                actions.Insert(0, new JsonObject
                {
                    ["Turn"] = 356, ["EmpireIndex"] = 0, ["ActionType"] = "settle_army", ["OrderType"] = "OrderArmySettle",
                    ["PhaseKind"] = "Interactive", ["Succeeded"] = true, ["Outcome"] = "PendingOrUnverified",
                    ["OrderResponse"] = "Valid", ["PostOrderResponse"] = "Valid", ["IsTimeout"] = false,
                    ["ActionId"] = "set1", ["ReceiptId"] = "rid_set1",
                    ["Parameters"] = new JsonObject { ["armyGuid"] = "7793", ["tileIndex"] = "2420" }
                });

            List<string> hashes = WriteChainedActions(Path.Combine(dir, "action_audit.jsonl"), actions);
            if (isDeferred)
            {
                string aaHash = mode == "deferred_wrong_hash" ? new string('f', 64) : hashes[0];
                string status = mode == "deferred_unsettled" ? "UnsettledAtNextTurn" : "SettledObserved";
                ulong sGuid = mode == "deferred_zero_guid" ? 0UL : 7863UL;
                int tile = mode == "deferred_wrong_tile" ? 9999 : 2420;
                string hvDir = Path.Combine(dir, "turns", "turn_0357", "empire_0");
                Directory.CreateDirectory(hvDir);
                byte[] hvRaw = Utf8NoBom.GetBytes("{\"Meta\":{\"GameId\":\"g1\",\"LoadId\":\"l1\",\"Turn\":357,\"EmpireIndex\":0,\"SandboxFrame\":50},\"Settlements\":[{\"SettlementGuid\":7863,\"TileIndex\":2420,\"MainTerritoryIndex\":24,\"Status\":\"BeingSettled\"}]}\n");
                using (var fs = new FileStream(Path.Combine(hvDir, "human_view.json.gz"), FileMode.Create, FileAccess.Write))
                using (var gz = new GZipStream(fs, CompressionLevel.Fastest))
                    gz.Write(hvRaw, 0, hvRaw.Length);
                WriteJsonl(Path.Combine(dir, "deferred_settlement_receipts.jsonl"),
                    new JsonObject { ["Schema"] = 1, ["EventKind"] = "Opened", ["ActionAuditHash"] = aaHash, ["ActionId"] = "set1", ["OrderType"] = "OrderArmySettle", ["GameId"] = "g1", ["LoadId"] = "l1", ["Seat"] = 0, ["OriginTurn"] = 356, ["ArmyGuid"] = 7793, ["TileIndex"] = 2420, ["TerritoryIndex"] = 24, ["ConvertIntoCity"] = false, ["Status"] = "PendingNextTurn" },
                    new JsonObject { ["Schema"] = 1, ["EventKind"] = "Resolved", ["ActionAuditHash"] = aaHash, ["ActionId"] = "set1", ["OrderType"] = "OrderArmySettle", ["GameId"] = "g1", ["LoadId"] = "l1", ["Seat"] = 0, ["OriginTurn"] = 356, ["ArmyGuid"] = 7793, ["TileIndex"] = tile, ["TerritoryIndex"] = 24, ["ConvertIntoCity"] = false, ["Status"] = status, ["ObservedTurn"] = 357, ["ObservedFrame"] = 50, ["SettlementGuid"] = sGuid, ["SettlementStatus"] = "BeingSettled", ["ObservedTerritoryIndex"] = 24 });
            }

            WriteJsonl(Path.Combine(dir, "llm_calls.jsonl"), llm.ToArray());
            WriteJsonl(Path.Combine(dir, "turn_metrics.jsonl"),
                new JsonObject { ["Turn"] = 356, ["Played"] = true, ["ReadinessOk"] = true, ["LlmCallCount"] = 4, ["RoundCapAutoFinalizedSessions"] = 0, ["RoundCapAutoFinalizedEmpires"] = new JsonArray(), ["OpeningFrame"] = 10, ["Following"] = new JsonObject { ["Turn"] = 357, ["Frame"] = 50 } },
                new JsonObject { ["Turn"] = 357, ["Played"] = true, ["ReadinessOk"] = true, ["LlmCallCount"] = 4, ["RoundCapAutoFinalizedSessions"] = 0, ["RoundCapAutoFinalizedEmpires"] = new JsonArray(), ["OpeningFrame"] = 50, ["Following"] = new JsonObject { ["Turn"] = 358, ["Frame"] = 90 } });
            decimal[] scores = { 100.1m, 100.9m, 50.0m, 200.5m };
            int[] order = { 3, 1, 0, 2 };
            var res = new JsonObject
            {
                ["GameId"] = "g1", ["LoadId"] = "l1", ["Turn"] = 358, ["SandboxFrame"] = 100,
                ["DefinitionName"] = "End", ["TriggeredConditionType"] = "MaxTurns", ["FirstPlaceEmpireIndex"] = 3,
                ["Standings"] = new JsonArray(order.Select((k, i) => (JsonNode)new JsonObject { ["Rank"] = i + 1, ["EmpireIndex"] = k, ["FinalFame"] = scores[k] }).ToArray())
            };
            var mods = new JsonObject { ["Bridge"] = "bridge", ["Contracts"] = "contracts", ["Simulation"] = "simulation" };
            var refDoc = new JsonObject { ["GameId"] = "g1", ["LoadId"] = "l1", ["Build"] = new JsonObject { ["Game"] = mods.DeepClone() }, ["FingerprintVersion"] = 14, ["Turn"] = 356, ["StopTurn"] = 358, ["Verified"] = true, ["Players"] = new JsonArray(0, 1, 2, 3), ["RequireManualBattles"] = true };
            var ov = new JsonObject();
            for (int i = 0; i < 4; i++) ov[i.ToString()] = new JsonObject { ["Model"] = models[i], ["Stream"] = false };
            var m = new JsonObject
            {
                ["Status"] = "Completed", ["GameId"] = "g1", ["LastLoadId"] = "l1", ["TotalTurnsCompleted"] = 2, ["LastRecordedTurn"] = 357,
                ["ConfirmedGameEnd"] = true, ["RunId"] = "r1", ["FirstRecordedTurn"] = 356, ["NumberOfMajorEmpires"] = 4,
                ["PendingOrders"] = actions.Count(z => z["Outcome"]?.GetValue<string>() == "PendingOrUnverified"),
                ["TotalLlmCalls"] = llm.Count, ["TurnControlRows"] = 8, ["PluginVersion"] = "0.6.20", ["GameResult"] = res.DeepClone(),
                ["Build"] = refDoc["Build"]!.DeepClone(),
                ["FinalStandings"] = new JsonArray(order.Select((k, i) => (JsonNode)new JsonObject { ["EmpireIndex"] = k, ["FameExact"] = scores[k], ["FameRank"] = i + 1 }).ToArray()),
                ["AppliedOrders"] = actions.Count(z => z["Outcome"]?.GetValue<string>() == "Applied"),
                ["RejectedOrders"] = actions.Count(z => z["Outcome"]?.GetValue<string>() == "Rejected"),
                ["TotalCommandsExecuted"] = actions.Count,
                ["TotalCommandsSucceeded"] = actions.Count(z => z["Succeeded"]?.GetValue<bool>() == true),
                ["TotalCommandsFailed"] = actions.Count(z => z["Succeeded"]?.GetValue<bool>() == false),
                ["RedactedConfig"] = new JsonObject { ["DefaultModelProfile"] = new JsonObject { ["Model"] = models[0] }, ["PlayerSeats"] = new JsonArray(0, 1, 2, 3), ["RequireManualBattles"] = true, ["EmpireModelOverrides"] = ov }
            };
            var board = new JsonObject
            {
                ["GameId"] = "g1", ["LoadId"] = "l1", ["NumberOfMajorEmpires"] = 4, ["NativeTieBreakRuleMatched"] = true,
                ["Schema"] = 1, ["RunId"] = "r1", ["Mode"] = "NativeScoreboard", ["PluginVersion"] = "0.6.20",
                ["EndGameStatus"] = "EndGame", ["CurrentSandboxState"] = "SandboxState_GameOver", ["Turn"] = 358, ["SandboxFrame"] = 100,
                ["Modules"] = mods.DeepClone(),
                ["InitialEndSignal"] = new JsonObject { ["Turn"] = 358, ["SandboxFrame"] = 96, ["EndGameStatus"] = "EndGame", ["CurrentSandboxState"] = "SandboxState_GameOver" },
                ["FinalScoreboard"] = new JsonObject { ["EndGameStatus"] = "EndGame", ["DefinitionName"] = "End", ["TriggeredConditionType"] = "MaxTurns", ["RankedEmpireIndexes"] = new JsonArray(order.Select(o => (JsonNode)JsonValue.Create(o)!).ToArray()), ["FinalFamePerEmpireIndex"] = new JsonArray(scores.Select(s => (JsonNode)JsonValue.Create(s)!).ToArray()) }
            };
            WriteJsonl(Path.Combine(dir, "scenario_reference.json"), refDoc);
            WriteJsonl(Path.Combine(dir, "game_result.json"), res);
            WriteJsonl(Path.Combine(dir, "match_manifest.json"), m);
            WriteJsonl(Path.Combine(dir, "native_scoreboard.json"), board);
        }

        private static List<string> WriteChainedActions(string path, List<JsonObject> rows)
        {
            string prev = new string('0', 64);
            var hashes = new List<string>(rows.Count);
            var sb = new StringBuilder();
            foreach (JsonObject row in rows)
            {
                var sorted = new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal);
                foreach (var kv in row) sorted[kv.Key] = kv.Value?.DeepClone();
                sorted["PrevHash"] = JsonValue.Create(prev);
                var canon = new JsonObject();
                foreach (var kv in sorted) canon[kv.Key] = kv.Value;
                string hash = Convert.ToHexString(SHA256.HashData(Utf8NoBom.GetBytes(canon.ToJsonString()))).ToLowerInvariant();
                canon["Hash"] = hash; prev = hash; hashes.Add(hash);
                sb.Append(canon.ToJsonString()).Append('\n');
            }
            File.WriteAllText(path, sb.ToString(), Utf8NoBom);
            return hashes;
        }

        private static void WriteJsonl(string path, params JsonObject[] rows)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, string.Join("\n", rows.Select(r => r.ToJsonString())) + "\n", Utf8NoBom);
        }

        private static string ReadClean(string path, int maxLines)
        {
            byte[] raw = File.ReadAllBytes(path);
            Assert(raw.Length < 3 || !(raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), "Unexpected BOM: " + path);
            Assert(!raw.Contains((byte)'\r'), "Unexpected CR: " + path);
            string text = Utf8NoBom.GetString(raw);
            Assert(text.Split('\n').Length <= maxLines + 1, "Line cap exceeded: " + path);
            Assert(!text.Contains("sk-" + "st-", StringComparison.Ordinal), "Secret prefix in: " + path);
            return text;
        }

        private static string FindRepoRoot()
        {
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, "HumankindLLMArena.sln"))) return d.FullName;
            throw new InvalidOperationException("Repository root not found.");
        }

        private static string FindNativeCli(string root)
        {
            string exe = Path.Combine(root, "tools", "NativeArenaCli", "bin", OperatingSystem.IsWindows() ? "native_arena_cli.exe" : "native_arena_cli");
            Assert(File.Exists(exe), "Missing native_arena_cli binary: " + exe);
            return exe;
        }

        private static (int Rc, string StdOut, string StdErr) RunCli(string exe, params string[] args)
        {
            var psi = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = Utf8NoBom, StandardErrorEncoding = Utf8NoBom };
            foreach (string a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            var so = p.StandardOutput.ReadToEndAsync(); var se = p.StandardError.ReadToEndAsync();
            Assert(p.WaitForExit(15000), "native_arena_cli timed out.");
            return (p.ExitCode, so.Result, se.Result);
        }

        private static void WithTempDir(Action<string> action)
        {
            string dir = Path.Combine(Path.GetTempPath(), "sr21up_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try { action(dir); }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }

        private static void Assert(bool ok, string msg)
        {
            if (!ok) throw new InvalidOperationException("SR21UnifierPatchTests FAILED: " + msg);
        }
    }
}
