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
    /// SR-25 unifier patch suite verifying SR24-P1-1 (partial pre-submit batch stopping in
    /// audit_request_proof.cpp), SR24-P2-2 (audit-run / summarize-run recoveredParseFailureSeats
    /// parity), AllowOpenGiftDraft opt-in, and docs/sr25_scenarios/*.json contracts.
    /// </summary>
    public static class SR25UnifierPatchTests
    {
        private const int MaxCppLines = 600;
        private const int MaxTestLines = 400;
        private const string Model1214 = "deepseek-v4.1-flash-1214";
        private const string ModelQwen = "qwen4-max";
        private const string ExpectedModels = "0=" + Model1214 + ",1=" + ModelQwen + ",2=" + Model1214 + ",3=" + ModelQwen;
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        public static void Register(Action<string, Action> run)
        {
            run("SR25-UP-1: audit_request_proof accepts partial pre-submit queue batches and rejects tampered controls", () =>
            {
                string? cli = FindNativeCli(FindRepoRoot());
                if (cli == null) return;
                foreach (string okMode in new[] { "partial_research_ok", "partial_city_ok" })
                {
                    WithTempDir(dir =>
                    {
                        WriteProofFixture(dir, okMode);
                        var (rc, o, e) = RunAudit(cli, dir);
                        Assert(rc == 0 && !o.Contains("TOOL_CALL_OUTCOME_MISMATCH", StringComparison.Ordinal), okMode + ": " + o + " " + e);
                    });
                }
                foreach (string badMode in new[] { "neg_pending_true", "neg_empty_err", "neg_full_batch", "neg_non_batch", "neg_pending_err" })
                {
                    WithTempDir(dir =>
                    {
                        WriteProofFixture(dir, badMode);
                        var (rc, o, _) = RunAudit(cli, dir);
                        Assert(rc == 1 && o.Contains("TOOL_CALL_OUTCOME_MISMATCH", StringComparison.Ordinal), badMode + ": " + o);
                    });
                }
            });

            run("SR25-UP-2: audit-run and summarize-run agree on recoveredParseFailureSeats for InvalidToolBatch", () =>
            {
                string? cli = FindNativeCli(FindRepoRoot());
                if (cli == null) return;
                WithTempDir(dir =>
                {
                    WriteProofFixture(dir, "invalid_batch_recovery");
                    var (rcA, outA, errA) = RunAudit(cli, dir);
                    var (rcS, outS, errS) = RunCli(cli, "summarize-run", dir);
                    Assert(rcA == 0 && outA.Contains("\"recoveredParseFailureSeats\": [2]", StringComparison.Ordinal), "audit-run: " + outA + " " + errA);
                    Assert(rcS == 0 && outS.Contains("\"recoveredParseFailureSeats\":[2]", StringComparison.Ordinal), "summarize-run: " + outS + " " + errS);
                });
            });

            run("SR25-UP-3: AllowOpenGiftDraft allows opt-in open draft at handoff while keeping default plans strict", () =>
            {
                PreparationOrder Open() => new() { Seat = 1, Tool = "diplomacy", Args = new() { ["empireId"] = "0", ["action"] = "OpenGift" } };
                PreparationOrder Amt(bool allow) => new() { Seat = 1, Tool = "diplomacy", AllowOpenGiftDraft = allow, Args = new() { ["empireId"] = "0", ["action"] = "SetGiftAmount", ["currency"] = "Money", ["amount"] = "100" } };
                ScenarioPlan MakePlan(params PreparationOrder[] steps) => new() { SourceTitle = "Sample", SourceTurn = 147, TargetTurn = 147, SeatCount = 4, AtHandoff = steps.ToList() };
                MakePlan(Open(), Amt(true)).Validate();
                Reject(() => MakePlan(Open(), Amt(false)).Validate(), "Default unproposed gift draft must fail.");
                Reject(() => new ScenarioPlan { SourceTitle = "Sample", SourceTurn = 146, TargetTurn = 147, SeatCount = 4, BeforeHandoff = new() { new PreparationOrder { Turn = 146, Seat = 1, Tool = "diplomacy", AllowOpenGiftDraft = true, Args = new() { ["empireId"] = "0", ["action"] = "OpenGift" } } } }.Validate(), "BeforeHandoff AllowOpenGiftDraft must fail.");
                Reject(() => MakePlan(new PreparationOrder { Seat = 1, Tool = "enact_civic", AllowOpenGiftDraft = true, Args = new() { ["civic"] = "Civics_Army05", ["choice"] = "1" } }).Validate(), "Non-gift AllowOpenGiftDraft must fail.");
                Reject(() => MakePlan(Open(), Amt(false), new PreparationOrder { Seat = 1, Tool = "diplomacy", AllowOpenGiftDraft = true, Args = new() { ["empireId"] = "0", ["action"] = "ProposeGift" } }).Validate(), "ProposeGift AllowOpenGiftDraft must fail.");
            });

            run("SR25-UP-4: docs/sr25_scenarios/*.json validate, unique TimeoutSeconds, and C++17 line-cap hygiene", () =>
            {
                string root = FindRepoRoot();
                string cliDir = Path.Combine(root, "tools", "NativeArenaCli");
                foreach (string f in new[] { "audit_request_proof.cpp", "audit_readiness.hpp", "audit_readiness.cpp", "cmd_summarize_run.cpp", "cmd_audit_run.cpp" })
                {
                    string c = ReadClean(Path.Combine(cliDir, f), f == "cmd_audit_run.cpp" ? 560 : MaxCppLines);
                    Assert(!c.Contains("<tuple>", StringComparison.Ordinal) && !c.Contains("= " + "-1", StringComparison.Ordinal), f + " C++ hygiene.");
                }
                ReadClean(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR25UnifierPatchTests.cs"), MaxTestLines);

                string sr25Dir = Path.Combine(root, "docs", "sr25_scenarios");
                string[] expected = { "verif_T147_giftdraft_2turns.json", "verif_T356_nuclear_haojing_4turns.json" };
                string[] actual = Directory.GetFiles(sr25Dir, "*.json").Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal).ToArray()!;
                Assert(expected.SequenceEqual(actual, StringComparer.Ordinal), "Unexpected docs/sr25_scenarios files: " + string.Join(", ", actual));

                var timeouts = new HashSet<int>();
                foreach (string jf in Directory.GetFiles(Path.Combine(root, "docs"), "*.json", SearchOption.AllDirectories))
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(jf, Utf8NoBom));
                    if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("TimeoutSeconds", out var tv) && tv.ValueKind == JsonValueKind.Number)
                        Assert(timeouts.Add(tv.GetInt32()), "Duplicate TimeoutSeconds in " + jf);
                }
                foreach (string file in expected)
                {
                    string full = Path.Combine(sr25Dir, file);
                    string raw = ReadClean(full, 200);
                    Assert(!raw.Contains("FormalResearchGate", StringComparison.Ordinal), file + " must omit unmapped FormalResearchGate.");
                    using var doc = ScenarioPlan.Read(full);
                    var plan = doc.RootElement.Deserialize<ScenarioPlan>(ScenarioPlan.Options) ?? throw new InvalidOperationException("Null plan " + file);
                    plan.Validate();
                    Assert(plan.Players?.ManualBattles == false, file + " must set ManualBattles=false.");
                }
            });
        }

        private static void WriteProofFixture(string dir, string mode)
        {
            bool isInvalidBatch = mode == "invalid_batch_recovery";
            string[] models = { Model1214, ModelQwen, Model1214, ModelQwen };
            int[] turns = { 356, 357 };
            var llm = new List<JsonObject>();
            var tc = new List<JsonObject>();
            var actions = new List<JsonObject>();

            foreach (int t in turns)
            {
                for (int s = 0; s < 4; s++)
                {
                    string mDir = Path.Combine(dir, "turns", "turn_" + t.ToString("D4"), "empire_" + s);
                    Directory.CreateDirectory(mDir);
                    File.WriteAllText(Path.Combine(mDir, "session_complete.marker"),
                        new JsonObject { ["GameId"] = "g1", ["LoadId"] = "l1", ["Turn"] = t, ["Seat"] = s }.ToJsonString() + "\n", Utf8NoBom);
                    int seq = llm.Count + 1;
                    string? toolId = null, toolName = null, toolArgs = null;
                    bool parseOk = true;
                    if (isInvalidBatch && t == 356 && s == 2)
                    {
                        parseOk = false; toolId = "tc_inv"; toolName = "bad_tool"; toolArgs = "{}";
                        tc.Add(new JsonObject { ["Turn"] = t, ["EmpireIndex"] = s, ["Round"] = 1, ["ProviderCallSequence"] = seq, ["ToolCallId"] = toolId, ["ToolName"] = toolName, ["ArgumentsJson"] = toolArgs, ["Succeeded"] = false, ["OrderRows"] = 0, ["VerifiedActions"] = 0, ["ErrorCode"] = "InvalidToolBatch" });
                    }
                    else if (!isInvalidBatch && t == 356 && s == 0)
                    {
                        bool isCity = mode == "partial_city_ok";
                        bool isMove = mode == "neg_non_batch";
                        bool isFull = mode == "neg_full_batch";
                        toolId = "tc_b1";
                        toolName = isCity ? "city_queue" : (isMove ? "move_army" : "research_queue");
                        int orCount = isCity || isMove ? 1 : 3;
                        toolArgs = isCity
                            ? "{\"cityId\":\"1550\",\"op\":\"add\",\"items\":[{\"item\":\"A\"},{\"item\":\"B\"},{\"item\":\"C\"},{\"item\":\"D\"},{\"item\":\"E\"}]}"
                            : isMove
                                ? "{\"armyId\":\"10\",\"x\":1,\"y\":1}"
                                : isFull
                                    ? "{\"op\":\"add\",\"techs\":[\"T1\",\"T2\",\"T3\"]}"
                                    : "{\"op\":\"add\",\"techs\":[\"T1\",\"T2\",\"T3\",\"T4\",\"T5\"]}";
                        string errCode = mode == "neg_empty_err" ? "" : (mode == "neg_pending_err" ? "PendingOrUnverified" : (isCity ? "PlacementUnverified" : "AlreadyQueued"));
                        tc.Add(new JsonObject
                        {
                            ["Turn"] = t, ["EmpireIndex"] = s, ["Round"] = 1, ["ProviderCallSequence"] = seq,
                            ["ToolCallId"] = toolId, ["ToolName"] = toolName, ["ArgumentsJson"] = toolArgs,
                            ["ReceiptId"] = "rid_b1", ["Succeeded"] = false, ["OrderRows"] = orCount,
                            ["VerifiedActions"] = orCount, ["PendingVerification"] = mode == "neg_pending_true", ["ErrorCode"] = errCode
                        });
                        for (int k = 0; k < orCount; k++)
                            actions.Add(new JsonObject
                            {
                                ["Turn"] = t, ["EmpireIndex"] = s, ["Round"] = 1, ["ActionType"] = toolName,
                                ["OrderType"] = isCity ? "OrderEnqueueConstructible" : (isMove ? "OrderGoTo" : "OrderEnqueueTechnology"),
                                ["PhaseKind"] = "Interactive", ["Succeeded"] = true, ["Outcome"] = "Applied",
                                ["OrderResponse"] = "Valid", ["PostOrderResponse"] = "Valid", ["IsTimeout"] = false,
                                ["ActionId"] = "act_" + k, ["ToolCallId"] = toolId, ["ReceiptId"] = "rid_b1"
                            });
                    }
                    AddLlmCallWithProof(dir, llm, seq, t, s, parseOk ? (s == 2 && isInvalidBatch && t == 356 ? 2 : 1) : 1, models[s], parseOk, toolId, toolName, toolArgs);
                    if (isInvalidBatch && t == 356 && s == 2)
                        AddLlmCallWithProof(dir, llm, llm.Count + 1, t, s, 2, models[s], true, null, null, null);
                    actions.Add(new JsonObject
                    {
                        ["Turn"] = t, ["EmpireIndex"] = s, ["ActionType"] = "end_turn", ["OrderType"] = "OrderEmpireReady",
                        ["PhaseKind"] = "BarrierRelease", ["Succeeded"] = true, ["Outcome"] = "TurnControl",
                        ["OrderResponse"] = "Valid", ["PostOrderResponse"] = "Valid", ["IsTimeout"] = false,
                        ["ActionId"] = "end_" + s + "_" + t, ["ReceiptId"] = "r_" + s + "_" + t
                    });
                }
            }
            WriteChainedActions(Path.Combine(dir, "action_audit.jsonl"), actions);
            WriteJsonl(Path.Combine(dir, "llm_calls.jsonl"), llm.ToArray());
            WriteJsonl(Path.Combine(dir, "tool_calls.jsonl"), tc.ToArray());
            WriteTurnMetricsAndTerminal(dir, models, turns, llm, actions, tc.Count);
        }

        private static void AddLlmCallWithProof(string dir, List<JsonObject> llm, int seq, int t, int s, int round, string model, bool parseOk, string? toolId, string? toolName, string? toolArgs)
        {
            string relDir = "turns/turn_" + t.ToString("D4") + "/empire_" + s;
            Directory.CreateDirectory(Path.Combine(dir, relDir));
            string reqRel = relDir + "/call_" + seq + "_request.json";
            string rawRel = relDir + "/call_" + seq + "_raw_response.json";
            string reqBody = new JsonObject { ["model"] = model, ["stream"] = false, ["max_tokens"] = 1024, ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = "u" }) }.ToJsonString();
            byte[] reqBytes = Utf8NoBom.GetBytes(reqBody);
            File.WriteAllBytes(Path.Combine(dir, reqRel), reqBytes);
            string reqSha = Convert.ToHexString(SHA256.HashData(reqBytes));
            var tcs = new JsonArray();
            var digests = new JsonArray();
            if (toolId != null && toolName != null && toolArgs != null)
            {
                tcs.Add(new JsonObject { ["id"] = toolId, ["type"] = "function", ["function"] = new JsonObject { ["name"] = toolName, ["arguments"] = toolArgs } });
                digests.Add(Sha256Upper(Sha256Upper(toolId) + Sha256Upper(toolName) + Sha256Upper(toolArgs)));
            }
            string rawBody = new JsonObject { ["model"] = model, ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["role"] = "assistant", ["tool_calls"] = tcs } }) }.ToJsonString();
            File.WriteAllText(Path.Combine(dir, rawRel), rawBody, Utf8NoBom);
            llm.Add(new JsonObject
            {
                ["CallSequence"] = seq, ["Turn"] = t, ["EmpireIndex"] = s, ["Round"] = round,
                ["PhaseKind"] = "Interactive", ["SubPhaseIndex"] = 1,
                ["RequestedModel"] = model, ["ServedModel"] = model, ["StreamRequested"] = false, ["SseChunkCount"] = 0,
                ["HttpStatusCode"] = 200, ["Succeeded"] = true, ["WireMatches"] = true, ["ParseSucceeded"] = parseOk,
                ["PromptTokens"] = 10, ["CachedTokens"] = 0, ["CompletionTokens"] = 5, ["ReasoningTokens"] = 0,
                ["TotalTokens"] = 15, ["MaxOutputTokens"] = 1024, ["TotalElapsedMs"] = 10.0,
                ["CommandCount"] = parseOk ? digests.Count : 0, ["ReturnedToolDigests"] = digests,
                ["RelativeRequestPath"] = reqRel, ["RequestSha256"] = reqSha
            });
        }

        private static void WriteTurnMetricsAndTerminal(string dir, string[] models, int[] turns, List<JsonObject> llm, List<JsonObject> actions, int totalTools)
        {
            var metrics = turns.Select((t, n) =>
            {
                var emps = new JsonArray(Enumerable.Range(0, 4).Select(s => (JsonNode)new JsonObject { ["EmpireIndex"] = s, ["IsAlive"] = true }).ToArray());
                return new JsonObject { ["Turn"] = t, ["Played"] = true, ["ReadinessOk"] = true, ["LlmCallCount"] = llm.Count(v => v["Turn"]!.GetValue<int>() == t), ["RoundCapAutoFinalizedSessions"] = 0, ["RoundCapAutoFinalizedEmpires"] = new JsonArray(), ["OpeningFrame"] = 10 + n * 40, ["Empires"] = emps.DeepClone(), ["Following"] = new JsonObject { ["Turn"] = t + 1, ["Frame"] = 50 + n * 40, ["Empires"] = emps.DeepClone() } };
            }).ToArray();
            WriteJsonl(Path.Combine(dir, "turn_metrics.jsonl"), metrics);
            int endTurn = turns[^1] + 1;
            decimal[] scores = { 100.1m, 100.9m, 50.0m, 200.5m };
            int[] order = { 3, 1, 0, 2 };
            var mods = new JsonObject { ["Bridge"] = "b", ["Contracts"] = "c", ["Simulation"] = "s" };
            var res = new JsonObject { ["GameId"] = "g1", ["LoadId"] = "l1", ["Turn"] = endTurn, ["SandboxFrame"] = 100, ["DefinitionName"] = "End", ["TriggeredConditionType"] = "MaxTurns", ["FirstPlaceEmpireIndex"] = 3, ["Standings"] = new JsonArray(order.Select((k, i) => (JsonNode)new JsonObject { ["Rank"] = i + 1, ["EmpireIndex"] = k, ["FinalFame"] = scores[k] }).ToArray()) };
            var refDoc = new JsonObject { ["GameId"] = "g1", ["LoadId"] = "l1", ["Build"] = new JsonObject { ["Game"] = mods.DeepClone() }, ["FingerprintVersion"] = 14, ["Turn"] = 356, ["StopTurn"] = endTurn, ["Verified"] = true, ["Players"] = new JsonArray(0, 1, 2, 3), ["RequireManualBattles"] = true };
            var ov = new JsonObject();
            for (int i = 0; i < 4; i++) ov[i.ToString()] = new JsonObject { ["Model"] = models[i], ["Stream"] = false };
            var m = new JsonObject
            {
                ["Status"] = "Completed", ["GameId"] = "g1", ["LastLoadId"] = "l1", ["TotalTurnsCompleted"] = turns.Length, ["LastRecordedTurn"] = turns[^1],
                ["ConfirmedGameEnd"] = true, ["RunId"] = "r1", ["FirstRecordedTurn"] = 356, ["NumberOfMajorEmpires"] = 4,
                ["PendingOrders"] = 0, ["TotalLlmCalls"] = llm.Count, ["TotalToolCalls"] = totalTools,
                ["TurnControlRows"] = actions.Count(z => z["Outcome"]?.GetValue<string>() == "TurnControl"),
                ["PluginVersion"] = "0.6.20", ["GameResult"] = res.DeepClone(), ["Build"] = refDoc["Build"]!.DeepClone(),
                ["FinalStandings"] = new JsonArray(order.Select((k, i) => (JsonNode)new JsonObject { ["EmpireIndex"] = k, ["FameExact"] = scores[k], ["FameRank"] = i + 1 }).ToArray()),
                ["AppliedOrders"] = actions.Count(z => z["Outcome"]?.GetValue<string>() == "Applied"), ["RejectedOrders"] = 0,
                ["TotalCommandsExecuted"] = actions.Count, ["TotalCommandsSucceeded"] = actions.Count, ["TotalCommandsFailed"] = 0,
                ["RedactedConfig"] = new JsonObject { ["DefaultModelProfile"] = new JsonObject { ["Model"] = models[0] }, ["PlayerSeats"] = new JsonArray(0, 1, 2, 3), ["RequireManualBattles"] = true, ["EmpireModelOverrides"] = ov }
            };
            var board = new JsonObject { ["GameId"] = "g1", ["LoadId"] = "l1", ["NumberOfMajorEmpires"] = 4, ["NativeTieBreakRuleMatched"] = true, ["Schema"] = 1, ["RunId"] = "r1", ["Mode"] = "NativeScoreboard", ["PluginVersion"] = "0.6.20", ["EndGameStatus"] = "EndGame", ["CurrentSandboxState"] = "SandboxState_GameOver", ["Turn"] = endTurn, ["SandboxFrame"] = 100, ["Modules"] = mods.DeepClone(), ["InitialEndSignal"] = new JsonObject { ["Turn"] = endTurn, ["SandboxFrame"] = 96, ["EndGameStatus"] = "EndGame", ["CurrentSandboxState"] = "SandboxState_GameOver" }, ["FinalScoreboard"] = new JsonObject { ["EndGameStatus"] = "EndGame", ["DefinitionName"] = "End", ["TriggeredConditionType"] = "MaxTurns", ["RankedEmpireIndexes"] = new JsonArray(order.Select(x => (JsonNode)x).ToArray()), ["FinalFamePerEmpireIndex"] = new JsonArray(scores.Select(x => (JsonNode)x).ToArray()) } };
            WriteJsonl(Path.Combine(dir, "scenario_reference.json"), refDoc); WriteJsonl(Path.Combine(dir, "game_result.json"), res); WriteJsonl(Path.Combine(dir, "match_manifest.json"), m); WriteJsonl(Path.Combine(dir, "native_scoreboard.json"), board);
        }

        private static string Sha256Upper(string s) => Convert.ToHexString(SHA256.HashData(Utf8NoBom.GetBytes(s)));
        private static void WriteChainedActions(string path, List<JsonObject> rows)
        {
            string prev = new string('0', 64);
            foreach (JsonObject r in rows) { r["PrevHash"] = prev; prev = Convert.ToHexString(SHA256.HashData(Utf8NoBom.GetBytes(CanonicalJson(r)))).ToLowerInvariant(); r["Hash"] = prev; }
            WriteJsonl(path, rows.ToArray());
        }
        private static string CanonicalJson(JsonNode? node) => node switch
        {
            null => "null",
            JsonObject o => "{" + string.Join(",", o.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => JsonSerializer.Serialize(k.Key) + ":" + CanonicalJson(k.Value))) + "}",
            JsonArray a => "[" + string.Join(",", a.Select(CanonicalJson)) + "]",
            _ => node.ToJsonString()
        };
        private static void WriteJsonl(string path, params JsonObject[] rows) => File.WriteAllText(path, string.Join("\n", rows.Select(r => r.ToJsonString())) + (rows.Length > 0 ? "\n" : ""), Utf8NoBom);
        private static (int Rc, string Out, string Err) RunAudit(string cli, string dir) =>
            RunCli(cli, "audit-run", dir, "--require-action-audit", "--expected-models", ExpectedModels, "--strict-admission", "--require-wire-matches", "--require-scoreboard", "--require-hash-chain", "--require-request-proof", "--min-turns", "2");
        private static (int Rc, string Out, string Err) RunCli(string exe, params string[] args)
        {
            var psi = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = Utf8NoBom, StandardErrorEncoding = Utf8NoBom };
            foreach (string a in args) psi.ArgumentList.Add(a);
            using Process? p = Process.Start(psi);
            Assert(p != null, "Failed to launch native_arena_cli.");
            var o = p!.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync(); p.WaitForExit(30000);
            return (p.ExitCode, o.GetAwaiter().GetResult(), e.GetAwaiter().GetResult());
        }
        private static void WithTempDir(Action<string> body) { string d = Path.Combine(Path.GetTempPath(), "sr25_up_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(d); try { body(d); } finally { if (Directory.Exists(d)) Directory.Delete(d, true); } }
        private static string? FindNativeCli(string root) { string b = Path.Combine(root, "tools", "NativeArenaCli", "bin"); foreach (string n in new[] { "native_arena_cli.exe", "native_arena_cli" }) { string p = Path.Combine(b, n); if (File.Exists(p)) return p; } return null; }
        private static string ReadClean(string path, int maxLines) { Assert(File.Exists(path), "Missing: " + path); byte[] raw = File.ReadAllBytes(path); Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), "BOM in " + path); Assert(!raw.Contains((byte)'\r'), "CR in " + path); string t = Utf8NoBom.GetString(raw); int lines = t.Length == 0 ? 0 : t.Count(c => c == '\n') + (t.EndsWith('\n') ? 0 : 1); Assert(lines <= maxLines, path + " > " + maxLines + " lines (" + lines + ")."); Assert(!t.Contains("sk-" + "st-", StringComparison.Ordinal), "Secret in " + path); return t; }
        private static void Reject(Action a, string msg) { try { a(); } catch (InvalidDataException) { return; } throw new InvalidOperationException("SR25-UP expected reject: " + msg); }
        private static void Assert(bool cond, string msg) { if (!cond) throw new InvalidOperationException("SR25-UP assertion failed: " + msg); }
        private static string FindRepoRoot() { foreach (string st in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() }) { string? c = st; while (!string.IsNullOrEmpty(c)) { if (File.Exists(Path.Combine(c, "HumankindLLMArena.sln"))) return c; c = Path.GetDirectoryName(c); } } throw new DirectoryNotFoundException("No HumankindLLMArena.sln."); }
    }
}
