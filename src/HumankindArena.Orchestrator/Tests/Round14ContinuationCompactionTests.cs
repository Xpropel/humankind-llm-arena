using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using HumankindArena.Orchestrator.Llm;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 14 Track B (OPT 3.7) behavioral regression tests for <see cref="ToolOutputContinuationCompactor"/>:
///  - 18-round Round-10-scale (~300K chars) PreserveToolHistory() thinking-model simulation verifying
///    100% byte-identical preservation of EVERY assistant message (Content, ReasoningContent, ToolCalls),
///    system/user prompts, tool_call_id pairings, and message count/order,
///  - Continuation char reduction from ~300K down to &lt;= 80,000 chars with &lt;= 320-char deterministic stubs,
///  - Verbatim retention of newest 4 tool outputs, short (&lt;= 600-char) outputs, all action receipts
///    (city_queue, battle_command, move_army), and all ERROR/REJECTED/FAILED/DEFERRED outputs,
///  - Strict no-op on short conversations (&lt;= 64,000 chars) and Golden Rule immunity when only assistant
///    reasoning exceeds threshold,
///  - Incremental multi-round KV-cache stability + Pass 2 gentle cap fallback for huge (&gt; 4,000-char)
///    older action dumps when still &gt; 80,000 chars,
///  - EmpireTurnToolSession.cs line cap (&lt;= 998), wiring, and symmetric 5-model PreserveToolHistory() routing.
/// </summary>
public static class Round14ContinuationCompactionTests
{
    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")) &&
                Directory.Exists(Path.Combine(dir.FullName, "manuals")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root from test base directory.");
    }

    public static void RunAll(Action<string, Action> Run, Action<bool, string> Assert)
    {
        Run("Round14-B1: 18-Round Thinking-Model Compaction Preserves 100% Byte-Identical Assistant History & Tool Pairing While Dropping ~300K -> <=80K", () =>
        {
            var messages = BuildRound10Scale18RoundConversation(out var metadata);
            var snapshot = SnapshotMessages(messages);
            int originalCount = messages.Count;

            var metrics = ToolOutputContinuationCompactor.ApplyToolOutputsOnly(messages);

            Assert(metrics.RawChars >= 250_000,
                $"18-round fixture must exceed 250,000 raw continuation chars (got {metrics.RawChars:N0}).");
            Assert(metrics.Chars <= 80_000,
                $"Post-compaction continuation chars must drop to <= 80,000 (got {metrics.Chars:N0} from {metrics.RawChars:N0}).");
            Assert(metrics.SavedChars >= 170_000 && metrics.CompactedEntries == metadata.ExpectedCompactedIds.Count,
                $"Expected {metadata.ExpectedCompactedIds.Count} compacted read-only entries and >=170K saved chars " +
                $"(got compacted={metrics.CompactedEntries}, saved={metrics.SavedChars:N0}).");
            Assert(metrics.EstimatedTokens > 0 && metrics.Chars == ToolOutputContinuationCompactor.MeasureContinuationChars(messages),
                "BudgetMetrics.Chars must match MeasureContinuationChars(messages) and report positive EstimatedTokens.");

            // Golden Rule: exact message count, exact order, exact Role/ToolCallId/Name on EVERY message,
            // and 100% byte-identical Content/ReasoningContent/ToolCalls on system, user, and ALL assistant messages.
            Assert(messages.Count == originalCount,
                $"Compaction must never drop, merge, or add messages (before={originalCount}, after={messages.Count}).");

            for (int i = 0; i < messages.Count; i++)
            {
                var before = snapshot[i];
                var after = messages[i];
                Assert(string.Equals(after.Role, before.Role, StringComparison.Ordinal),
                    $"Message[{i}] Role mutated ({before.Role} -> {after.Role}).");
                Assert(string.Equals(after.ToolCallId, before.ToolCallId, StringComparison.Ordinal),
                    $"Message[{i}] ToolCallId mutated ({before.ToolCallId} -> {after.ToolCallId}).");
                Assert(string.Equals(after.Name, before.Name, StringComparison.Ordinal),
                    $"Message[{i}] Name mutated ({before.Name} -> {after.Name}).");

                if (!string.Equals(before.Role, "tool", StringComparison.OrdinalIgnoreCase))
                {
                    Assert(string.Equals(after.Content, before.Content, StringComparison.Ordinal),
                        $"Golden Rule violated: {before.Role} message[{i}] Content was modified.");
                    Assert(string.Equals(after.ReasoningContent, before.ReasoningContent, StringComparison.Ordinal),
                        $"Golden Rule violated: {before.Role} message[{i}] ReasoningContent was modified.");
                    Assert((after.ToolCalls?.Count ?? 0) == before.ToolCalls.Count,
                        $"Golden Rule violated: {before.Role} message[{i}] ToolCalls count changed.");
                    for (int t = 0; t < before.ToolCalls.Count; t++)
                    {
                        var tcBefore = before.ToolCalls[t];
                        var tcAfter = after.ToolCalls![t];
                        Assert(string.Equals(tcAfter.Id, tcBefore.Id, StringComparison.Ordinal) &&
                               string.Equals(tcAfter.Name, tcBefore.Name, StringComparison.Ordinal) &&
                               string.Equals(tcAfter.ArgumentsJson, tcBefore.ArgumentsJson, StringComparison.Ordinal),
                            $"Golden Rule violated: assistant message[{i}] ToolCall[{t}] was modified.");
                    }
                }
            }

            // Every compacted read-only stub must be <= 320 chars and preserve Round, tool name, brief args, origChars, and header.
            foreach (string id in metadata.ExpectedCompactedIds)
            {
                var msg = messages.Single(m => m.Role == "tool" && m.ToolCallId == id);
                string stub = msg.Content ?? string.Empty;
                Assert(stub.Length > 0 && stub.Length <= ToolOutputContinuationCompactor.MaxReadOnlyStubChars,
                    $"Compacted stub for {id} must be 1..320 chars (got {stub.Length}): {stub}");
                Assert(stub.StartsWith("[Compacted earlier read-only output from Round ", StringComparison.Ordinal),
                    $"Compacted stub for {id} missing standard prefix: {stub}");
                Assert(stub.Contains("chars. Re-call if you need fresh details.]", StringComparison.Ordinal),
                    $"Compacted stub for {id} missing re-call guidance: {stub}");
                Assert(stub.Contains("\nHeader: ", StringComparison.Ordinal),
                    $"Compacted stub for {id} missing preserved first summary header line: {stub}");
            }

            // Verify specific stubs preserve exact args & header (including paired-by-ToolCallId call with Name=null).
            string stubC1a = messages.Single(m => m.ToolCallId == "c1_a").Content!;
            Assert(stubC1a.Contains("Round 1: view_panel(tab=cities, targetId=801:catalog)", StringComparison.Ordinal) &&
                   stubC1a.Contains("18,500 chars", StringComparison.Ordinal) &&
                   stubC1a.Contains("[Panel page 1/2] | ## Settlements & Full Build Catalogs", StringComparison.Ordinal),
                $"c1_a stub lost exact round/tool/args/count/header: {stubC1a}");

            string stubC8a = messages.Single(m => m.ToolCallId == "c8_a").Content!;
            Assert(stubC8a.Contains("Round 8: view_panel(tab=diplomacy, targetId=2)", StringComparison.Ordinal),
                $"c8_a (Name=null on tool msg) must resolve tool name & args via paired assistant tool_call_id: {stubC8a}");

            // Wire-level verification: serialized JSON for DeepSeek & Qwen keeps byte-identical assistant reasoning + 1:1 tool_call_id pairing.
            var deepSeekProfile = new LlmEndpointProfile
            {
                BaseUrl = "https://relay.example.invalid/v1",
                Model = "deepseek-v4.1-flash-1017",
                ReasoningEffort = "max",
                MaxOutputTokens = 262144
            };
            string payloadJson = OpenAiStreamingClient.BuildChatCompletionsPayloadJson(
                deepSeekProfile, messages, useStream: false, tools: new List<object> { new { } }, toolChoice: "auto", includeParallelToolCalls: true);
            using var doc = JsonDocument.Parse(payloadJson);
            var wireMsgs = doc.RootElement.GetProperty("messages");
            Assert(wireMsgs.GetArrayLength() == originalCount, "Wire payload message count must stay unchanged.");
            var wireToolCallIds = new List<string>();
            var wireToolReplyIds = new List<string>();
            for (int i = 0; i < wireMsgs.GetArrayLength(); i++)
            {
                var wm = wireMsgs[i];
                string role = wm.GetProperty("role").GetString() ?? string.Empty;
                if (role == "assistant")
                {
                    Assert(wm.GetProperty("reasoning_content").GetString() == snapshot[i].ReasoningContent,
                        $"Wire assistant[{i}] reasoning_content must stay byte-identical.");
                    if (wm.TryGetProperty("tool_calls", out var tcs))
                        foreach (var tc in tcs.EnumerateArray())
                            wireToolCallIds.Add(tc.GetProperty("id").GetString() ?? string.Empty);
                }
                else if (role == "tool")
                {
                    wireToolReplyIds.Add(wm.GetProperty("tool_call_id").GetString() ?? string.Empty);
                }
            }
            Assert(wireToolCallIds.SequenceEqual(wireToolReplyIds),
                "Wire tool_call_id sequence must remain in exact 1:1 paired order after compaction.");

            // Determinism & idempotency: identical fresh run produces byte-identical output; second pass is a strict no-op.
            var fresh = BuildRound10Scale18RoundConversation(out _);
            var freshMetrics = ToolOutputContinuationCompactor.ApplyToolOutputsOnly(fresh);
            Assert(freshMetrics == metrics, "Compaction metrics must be deterministic across identical inputs.");
            for (int i = 0; i < messages.Count; i++)
                Assert(messages[i].Content == fresh[i].Content, $"Compaction must be byte-deterministic at index {i}.");

            var secondPassSnapshot = SnapshotMessages(messages);
            var secondMetrics = ToolOutputContinuationCompactor.ApplyToolOutputsOnly(messages);
            Assert(secondMetrics.CompactedEntries == 0 && secondMetrics.RawChars == metrics.Chars && secondMetrics.Chars == metrics.Chars,
                $"Second compaction pass must be a strict no-op (got compacted={secondMetrics.CompactedEntries}, raw={secondMetrics.RawChars}, chars={secondMetrics.Chars}).");
            for (int i = 0; i < messages.Count; i++)
                Assert(messages[i].Content == secondPassSnapshot[i].Content, $"Second pass mutated message[{i}].");
        });

        Run("Round14-B2: Most Recent 4 Tool Outputs, Action Receipts, Errors (Even on Read-Only Tools), and Short <=600 Outputs Stay 100% Verbatim", () =>
        {
            var messages = BuildRound10Scale18RoundConversation(out var metadata);
            var originalByToolId = messages
                .Where(m => m.Role == "tool" && !string.IsNullOrEmpty(m.ToolCallId))
                .ToDictionary(m => m.ToolCallId!, m => m.Content ?? string.Empty, StringComparer.Ordinal);

            var metrics = ToolOutputContinuationCompactor.ApplyToolOutputsOnly(messages);
            Assert(metrics.CompactedEntries == metadata.ExpectedCompactedIds.Count,
                $"Expected {metadata.ExpectedCompactedIds.Count} compacted entries (got {metrics.CompactedEntries}).");

            // (a) Most recent 4 tool outputs stay 100% verbatim even though each is a 6,500-char read-only output.
            Assert(metadata.Recent4ToolIds.Count == 4, "Fixture must track exactly 4 recent tool IDs.");
            foreach (string id in metadata.Recent4ToolIds)
            {
                string after = messages.Single(m => m.Role == "tool" && m.ToolCallId == id).Content ?? string.Empty;
                Assert(string.Equals(after, originalByToolId[id], StringComparison.Ordinal) && after.Length == 6_500,
                    $"Most recent 4 tool output `{id}` must remain 100% verbatim (len={after.Length}).");
            }

            // (b) All older action receipts (city_queue, battle_command, move_army) stay 100% verbatim.
            foreach (string id in metadata.ActionReceiptIds)
            {
                string after = messages.Single(m => m.Role == "tool" && m.ToolCallId == id).Content ?? string.Empty;
                Assert(string.Equals(after, originalByToolId[id], StringComparison.Ordinal),
                    $"Older action receipt `{id}` must remain 100% verbatim.");
            }

            // (c) All ERROR / REJECTED / FAILED outputs stay 100% verbatim — including those returned by read-only tools.
            foreach (string id in metadata.ErrorToolIds)
            {
                string after = messages.Single(m => m.Role == "tool" && m.ToolCallId == id).Content ?? string.Empty;
                Assert(string.Equals(after, originalByToolId[id], StringComparison.Ordinal),
                    $"Error/Rejected/Failed output `{id}` must remain 100% verbatim.");
            }

            // (d) Short (<= 600 chars) older read-only tool outputs stay 100% verbatim.
            foreach (string id in metadata.ShortReadOnlyIds)
            {
                string after = messages.Single(m => m.Role == "tool" && m.ToolCallId == id).Content ?? string.Empty;
                Assert(string.Equals(after, originalByToolId[id], StringComparison.Ordinal),
                    $"Short read-only output `{id}` (<= 600 chars) must remain 100% verbatim.");
            }

            // (e) Word-boundary check: c2_b contained "REIGN OF TERROR" (not ERROR token) and WAS compacted.
            string c2bAfter = messages.Single(m => m.ToolCallId == "c2_b").Content ?? string.Empty;
            Assert(c2bAfter.StartsWith("[Compacted earlier read-only output from Round 2: view_panel(tab=military)", StringComparison.Ordinal),
                $"Substring 'TERROR' must not false-positive as ERROR token (c2_b got: {c2bAfter}).");
        });

        Run("Round14-B3: Short Conversations (<= 64,000 Chars), Edge Inputs, and Reasoning-Only Bloat Respect Strict No-Op & Golden Rule", () =>
        {
            // (a) Null / <=2 messages tolerate cleanly with zero metrics.
            Assert(ToolOutputContinuationCompactor.ApplyToolOutputsOnly(null).Chars == 0, "Null list must return 0.");
            var sysUserOnly = new List<LlmChatMessage>
            {
                new() { Role = "system", Content = new string('S', 12_000) },
                new() { Role = "user", Content = new string('U', 70_000) }
            };
            var emptyMetrics = ToolOutputContinuationCompactor.ApplyToolOutputsOnly(sysUserOnly);
            Assert(emptyMetrics.RawChars == 0 && emptyMetrics.Chars == 0 && emptyMetrics.CompactedEntries == 0,
                "System + Round-1 user prompt alone must report zero continuation metrics and stay untouched.");

            // (b) Conversation at EXACTLY 64,000 continuation chars (== TriggerChars) is a strict no-op.
            var exact64K = new List<LlmChatMessage>
            {
                new() { Role = "system", Content = "sys" },
                new() { Role = "user", Content = "round1" }
            };
            for (int r = 1; r <= 8; r++)
            {
                exact64K.Add(new LlmChatMessage
                {
                    Role = "assistant",
                    Content = "plan",
                    ReasoningContent = new string('R', 500),
                    ToolCalls = new List<LlmToolCall>
                    {
                        new() { Id = $"s_{r}", Name = "view_panel", ArgumentsJson = "{\"tab\":\"cities\"}" }
                    }
                });
                exact64K.Add(new LlmChatMessage
                {
                    Role = "tool",
                    ToolCallId = $"s_{r}",
                    Name = "view_panel",
                    Content = $"## Round {r}\n" + new string('X', 7_400)
                });
            }
            // Adjust the newest tool message so total continuation chars == exact TriggerChars (64,000).
            int diff = ToolOutputContinuationCompactor.TriggerChars - ToolOutputContinuationCompactor.MeasureContinuationChars(exact64K);
            Assert(diff != 0, "Fixture sizing sanity check.");
            if (diff > 0) exact64K[^1].Content += new string('Z', diff);
            else exact64K[^1].Content = exact64K[^1].Content![..(exact64K[^1].Content!.Length + diff)];

            Assert(ToolOutputContinuationCompactor.MeasureContinuationChars(exact64K) == ToolOutputContinuationCompactor.TriggerChars,
                "Exact-threshold fixture must measure exactly 64,000 continuation chars.");
            var exactSnap = SnapshotMessages(exact64K);
            var exactMetrics = ToolOutputContinuationCompactor.ApplyToolOutputsOnly(exact64K);
            Assert(exactMetrics.RawChars == 64_000 && exactMetrics.Chars == 64_000 && exactMetrics.CompactedEntries == 0,
                $"Exact 64,000-char conversation must be a strict no-op (got chars={exactMetrics.Chars}, compacted={exactMetrics.CompactedEntries}).");
            for (int i = 0; i < exact64K.Count; i++)
                Assert(exact64K[i].Content == exactSnap[i].Content && exact64K[i].ReasoningContent == exactSnap[i].ReasoningContent,
                    $"No-op threshold modified message[{i}].");

            // (c) Assistant-reasoning-only bloat (> 95,000 chars across assistant ReasoningContent + only 2 tool outputs):
            // Golden Rule MUST win — zero assistant mutations, zero recent-tool mutations.
            var reasoningHeavy = new List<LlmChatMessage>
            {
                new() { Role = "system", Content = "sys" },
                new() { Role = "user", Content = "u1" },
                new()
                {
                    Role = "assistant",
                    Content = "step 1",
                    ReasoningContent = new string('T', 95_000),
                    ToolCalls = new List<LlmToolCall> { new() { Id = "r1", Name = "view_panel", ArgumentsJson = "{\"tab\":\"cities\"}" } }
                },
                new() { Role = "tool", ToolCallId = "r1", Name = "view_panel", Content = "## Cities\n" + new string('C', 5_000) }
            };
            var rhMetrics = ToolOutputContinuationCompactor.ApplyToolOutputsOnly(reasoningHeavy);
            Assert(rhMetrics.CompactedEntries == 0 &&
                   reasoningHeavy[2].ReasoningContent!.Length == 95_000 &&
                   reasoningHeavy[3].Content!.Length == 5_010,
                "Golden Rule violated: assistant reasoning or recent-4 tool output was modified.");
        });

        Run("Round14-B4: Incremental Multi-Round KV-Cache Stability & Pass 2 Gentle Fallback for Pathological >4,000-Char Action Dumps", () =>
        {
            // (a) Incremental round-by-round execution (matching EmpireTurnToolSession loop):
            // once Round 1 compacts on an earlier round, its stub stays byte-identical on all subsequent rounds.
            var liveChat = new List<LlmChatMessage>
            {
                new() { Role = "system", Content = "sys" },
                new() { Role = "user", Content = "turn start" }
            };
            string? frozenRound1Stub = null;
            for (int r = 1; r <= 14; r++)
            {
                var stepMetrics = ToolOutputContinuationCompactor.ApplyToolOutputsOnly(liveChat);
                Assert(stepMetrics.Chars <= 80_000,
                    $"Incremental Round {r} exceeded 80,000 continuation chars (got {stepMetrics.Chars:N0}).");

                if (r > 6)
                {
                    string currentR1 = liveChat.Single(m => m.ToolCallId == "inc_1").Content!;
                    if (currentR1.StartsWith("[Compacted earlier read-only output from Round 1:", StringComparison.Ordinal))
                    {
                        frozenRound1Stub ??= currentR1;
                        Assert(string.Equals(currentR1, frozenRound1Stub, StringComparison.Ordinal),
                            $"Round 1 compacted stub changed on Round {r} (would bust KV-cache prefix).");
                    }
                }

                liveChat.Add(new LlmChatMessage
                {
                    Role = "assistant",
                    Content = $"Round {r} call",
                    ReasoningContent = new string('R', 900),
                    ToolCalls = new List<LlmToolCall>
                    {
                        new() { Id = $"inc_{r}", Name = "view_panel", ArgumentsJson = $"{{\"tab\":\"cities\",\"page\":{r}}}" }
                    }
                });
                liveChat.Add(new LlmChatMessage
                {
                    Role = "tool",
                    ToolCallId = $"inc_{r}",
                    Name = "view_panel",
                    Content = $"## Settlements Page {r}\n" + new string('D', 14_000)
                });
            }
            var finalInc = ToolOutputContinuationCompactor.ApplyToolOutputsOnly(liveChat);
            Assert(frozenRound1Stub != null && finalInc.Chars <= 80_000,
                $"Incremental 14-round run should have compacted Round 1 cleanly and stayed <= 80K (got {finalInc.Chars:N0}).");

            // (b) Pathological huge (> 4,000-char) older action dumps pushing continuation > 80,000 chars:
            // Pass 2 gently caps ONLY huge >4,000-char older non-error non-end_turn action dumps while preserving
            // opening status lines, closing tail lines, normal <=4,000 receipts, ERROR receipts, recent 4 tools, and assistants.
            var hugeActions = new List<LlmChatMessage>
            {
                new() { Role = "system", Content = "sys" },
                new() { Role = "user", Content = "u1" }
            };
            for (int r = 1; r <= 12; r++)
            {
                string toolName = r == 3 ? "end_turn" : "city_queue";
                hugeActions.Add(new LlmChatMessage
                {
                    Role = "assistant",
                    Content = $"act {r}",
                    ReasoningContent = new string('A', 600),
                    ToolCalls = new List<LlmToolCall>
                    {
                        new() { Id = $"act_{r}", Name = toolName, ArgumentsJson = $"{{\"cityId\":\"{800 + r}\"}}" }
                    }
                });
                string body;
                if (r == 2)
                {
                    body = "OK [Verified]: Short receipt for city 802.\n" + new string('k', 2_500);
                }
                else if (r == 3)
                {
                    body = "BLOCKED: Mandatory decisions pending before end_turn.\n" + new string('e', 5_000);
                }
                else if (r == 4)
                {
                    body = "ERROR [InvalidSlot]: Cannot queue item.\n" + new string('x', 5_500);
                }
                else
                {
                    var sb = new StringBuilder();
                    sb.AppendLine($"OK [Verified]: City {800 + r} queue updated cleanly.");
                    for (int line = 0; line < 90; line++)
                        sb.AppendLine($"  detail-row-{line:D2}: " + new string('q', 95));
                    sb.AppendLine($"TAIL-STATUS-{r}: Final queue length=4, ETA=3t.");
                    body = sb.ToString();
                }
                hugeActions.Add(new LlmChatMessage { Role = "tool", ToolCallId = $"act_{r}", Name = toolName, Content = body });
            }

            string origAct2 = hugeActions.Single(m => m.ToolCallId == "act_2").Content!;
            string origAct3 = hugeActions.Single(m => m.ToolCallId == "act_3").Content!;
            string origAct4 = hugeActions.Single(m => m.ToolCallId == "act_4").Content!;
            string origAct9 = hugeActions.Single(m => m.ToolCallId == "act_9").Content!;
            string origAct12 = hugeActions.Single(m => m.ToolCallId == "act_12").Content!;

            var actMetrics = ToolOutputContinuationCompactor.ApplyToolOutputsOnly(hugeActions);
            // Pass 2 guards on compactable (non-reasoning) chars <= HardBudgetChars (80,000); immutable ReasoningContent is excluded.
            int actCompactableAfter = ToolOutputContinuationCompactor.MeasureCompactableContinuationChars(hugeActions);
            Assert(actMetrics.RawChars > 80_000 && actCompactableAfter <= ToolOutputContinuationCompactor.HardBudgetChars && actMetrics.CompactedEntries > 0,
                $"Pass 2 fallback must bring pathological >80K action dumps' compactable chars down to <= 80K (raw={actMetrics.RawChars:N0}, compactable={actCompactableAfter:N0}, total={actMetrics.Chars:N0}).");

            string act1After = hugeActions.Single(m => m.ToolCallId == "act_1").Content!;
            Assert(act1After.Contains("OK [Verified]: City 801 queue updated cleanly.", StringComparison.Ordinal) &&
                   act1After.Contains("TAIL-STATUS-1: Final queue length=4, ETA=3t.", StringComparison.Ordinal) &&
                   act1After.Contains("compacted middle of earlier Round 1 city_queue receipt", StringComparison.Ordinal),
                $"Pass 2 capped receipt must preserve head status, tail line, and marker (got: {act1After}).");

            Assert(hugeActions.Single(m => m.ToolCallId == "act_2").Content == origAct2,
                "Action receipt <= 4,000 chars must stay 100% verbatim even under Pass 2.");
            Assert(hugeActions.Single(m => m.ToolCallId == "act_3").Content == origAct3,
                "end_turn feedback must stay 100% verbatim even under Pass 2.");
            Assert(hugeActions.Single(m => m.ToolCallId == "act_4").Content == origAct4,
                "ERROR action output must stay 100% verbatim even under Pass 2.");
            Assert(hugeActions.Single(m => m.ToolCallId == "act_9").Content == origAct9 &&
                   hugeActions.Single(m => m.ToolCallId == "act_12").Content == origAct12,
                "Most recent 4 tool outputs must stay 100% verbatim even under Pass 2.");
        });

        Run("Round14-B5: EmpireTurnToolSession Line Cap (<=998), Symmetric Wiring Across All 5 Thinking Models, and FormatBriefArgs Edge Cases", () =>
        {
            string root = FindRepoRoot();
            string sessionPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "EmpireTurnToolSession.cs");
            string compactorPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Llm", "ToolOutputContinuationCompactor.cs");
            string testPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "Round14ContinuationCompactionTests.cs");

            int sessionLines = File.ReadAllLines(sessionPath).Length;
            int compactorLines = File.ReadAllLines(compactorPath).Length;
            int testLines = File.ReadAllLines(testPath).Length;

            Assert(sessionLines <= 998,
                $"EmpireTurnToolSession.cs line count must stay <= 998 (got {sessionLines}).");
            Assert(compactorLines <= 970,
                $"ToolOutputContinuationCompactor.cs line count must stay <= 970 (got {compactorLines}).");
            Assert(testLines <= 970,
                $"Round14ContinuationCompactionTests.cs line count must stay <= 970 (got {testLines}).");

            string sessionSrc = File.ReadAllText(sessionPath);
            Assert(sessionSrc.Contains("profile.PreserveToolHistory()", StringComparison.Ordinal) &&
                   sessionSrc.Contains("ToolOutputContinuationCompactor.ApplyToolOutputsOnly(messages)", StringComparison.Ordinal) &&
                   sessionSrc.Contains("ContinuationPromptBudget.Apply(messages)", StringComparison.Ordinal),
                "EmpireTurnToolSession.cs must wire ToolOutputContinuationCompactor.ApplyToolOutputsOnly on the PreserveToolHistory() path while keeping ContinuationPromptBudget.Apply on the non-PreserveToolHistory path.");

            int preserveIdx = sessionSrc.IndexOf("profile.PreserveToolHistory()", StringComparison.Ordinal);
            int toolOnlyIdx = sessionSrc.IndexOf("ToolOutputContinuationCompactor.ApplyToolOutputsOnly(messages)", StringComparison.Ordinal);
            int legacyApplyIdx = sessionSrc.IndexOf("ContinuationPromptBudget.Apply(messages)", StringComparison.Ordinal);
            Assert(preserveIdx >= 0 && toolOnlyIdx > preserveIdx && legacyApplyIdx > toolOnlyIdx,
                "EmpireTurnToolSession.cs ternary must route PreserveToolHistory()==true to ApplyToolOutputsOnly and false to ContinuationPromptBudget.Apply.");

            // Symmetric routing check across ALL 5 XS thinking models + official DeepSeek vs non-PreserveToolHistory profile.
            string[] xsThinkingModels =
            {
                "qwen4-max",
                "deepseek-v4.1-flash-1017",
                "glm-5.3",
                "minimax-m4",
                "kimi-k3.1-pro"
            };
            foreach (string model in xsThinkingModels)
            {
                var p = new LlmEndpointProfile
                {
                    BaseUrl = "https://relay.example.invalid/v1",
                    Model = model,
                    ReasoningEffort = "max",
                    MaxOutputTokens = 262144
                };
                Assert(p.PreserveToolHistory(),
                    $"Thinking model `{model}` on XS relay must resolve PreserveToolHistory()==true and route symmetrically to ApplyToolOutputsOnly.");
            }
            var officialDeepSeek = new LlmEndpointProfile
            {
                BaseUrl = "https://api.deepseek.com",
                Model = "deepseek-reasoner",
                ReasoningEffort = "max"
            };
            Assert(officialDeepSeek.PreserveToolHistory(),
                "Official DeepSeek must also resolve PreserveToolHistory()==true.");

            var nonPreserve = new LlmEndpointProfile
            {
                BaseUrl = "https://legacy-relay.example.invalid/v1",
                Model = "deepseek-v4.1-flash-1017",
                ReasoningEffort = "max"
            };
            Assert(!nonPreserve.PreserveToolHistory(),
                "Non-PreserveToolHistory profile must remain on ContinuationPromptBudget.Apply path.");

            // FormatBriefArgs fidelity: real 0, false, null preserved; empty {} and broken JSON handled safely.
            Assert(ToolOutputContinuationCompactor.FormatBriefArgs("{\"cityId\":\"801\",\"compact\":false,\"page\":0,\"filter\":null}", 120) ==
                   "cityId=801, compact=false, page=0, filter=null",
                "FormatBriefArgs must preserve real 0, false, and null values faithfully.");
            Assert(ToolOutputContinuationCompactor.FormatBriefArgs("{}", 80) == string.Empty,
                "FormatBriefArgs must format empty JSON object as empty args.");
            Assert(ToolOutputContinuationCompactor.FormatBriefArgs("{not valid json", 80) == "{not valid json",
                "FormatBriefArgs must tolerate malformed JSON without throwing.");
        });
    }

    private sealed record FixtureMetadata(
        List<string> ExpectedCompactedIds,
        List<string> Recent4ToolIds,
        List<string> ActionReceiptIds,
        List<string> ErrorToolIds,
        List<string> ShortReadOnlyIds);

    private sealed record ToolCallSnap(string Id, string Name, string ArgumentsJson);

    private sealed record MessageSnap(
        string Role,
        string? Content,
        string? ReasoningContent,
        string? ToolCallId,
        string? Name,
        List<ToolCallSnap> ToolCalls);

    private static List<MessageSnap> SnapshotMessages(List<LlmChatMessage> messages) =>
        messages.Select(m => new MessageSnap(
            m.Role,
            m.Content,
            m.ReasoningContent,
            m.ToolCallId,
            m.Name,
            m.ToolCalls == null
                ? new List<ToolCallSnap>()
                : m.ToolCalls.Select(tc => new ToolCallSnap(tc.Id, tc.Name, tc.ArgumentsJson)).ToList()
        )).ToList();

    private static string MakePayload(string header, int exactTotalChars, string? extraMidLine = null)
    {
        var sb = new StringBuilder(exactTotalChars + 64);
        sb.Append(header);
        if (!header.EndsWith('\n')) sb.Append('\n');
        if (!string.IsNullOrEmpty(extraMidLine))
            sb.Append(extraMidLine).Append('\n');
        int lineIdx = 0;
        while (sb.Length < exactTotalChars)
        {
            sb.Append("row-").Append(lineIdx++.ToString("D3")).Append(": ");
            int rem = exactTotalChars - sb.Length;
            if (rem <= 1)
            {
                if (rem == 1) sb.Append('x');
                break;
            }
            int chunk = Math.Min(90, rem - 1);
            sb.Append('a', chunk).Append('\n');
        }
        if (sb.Length > exactTotalChars)
            sb.Length = exactTotalChars;
        return sb.ToString();
    }

    private static List<LlmChatMessage> BuildRound10Scale18RoundConversation(out FixtureMetadata meta)
    {
        var expectedCompacted = new List<string>();
        var recent4 = new List<string>();
        var actionReceipts = new List<string>();
        var errorTools = new List<string>();
        var shortReadOnly = new List<string>();

        var messages = new List<LlmChatMessage>
        {
            new() { Role = "system", Content = "SYSTEM PROMPT: HUMANKIND Arena Rules Charter (immutable)." },
            new() { Role = "user", Content = "ROUND 1 USER PROMPT: Turn 214 Empire State Briefing (immutable)." }
        };

        void AddRound(int round, params (string Id, string Tool, string Args, string Content, string? ToolMsgName, string Bucket)[] calls)
        {
            var toolCalls = new List<LlmToolCall>(calls.Length);
            foreach (var c in calls)
                toolCalls.Add(new LlmToolCall { Id = c.Id, Name = c.Tool, ArgumentsJson = c.Args });

            messages.Add(new LlmChatMessage
            {
                Role = "assistant",
                Content = $"Round {round:D2} tactical analysis summary before issuing {calls.Length} tool call(s)." + new string(' ', 40),
                ReasoningContent = $"[Thinking R{round:D2}] " + new string((char)('A' + (round % 26)), 1_384),
                ToolCalls = toolCalls
            });

            foreach (var c in calls)
            {
                messages.Add(new LlmChatMessage
                {
                    Role = "tool",
                    ToolCallId = c.Id,
                    Name = c.ToolMsgName,
                    Content = c.Content
                });
                switch (c.Bucket)
                {
                    case "compact": expectedCompacted.Add(c.Id); break;
                    case "recent": recent4.Add(c.Id); break;
                    case "action": actionReceipts.Add(c.Id); break;
                    case "error": errorTools.Add(c.Id); break;
                    case "short": shortReadOnly.Add(c.Id); break;
                }
            }
        }

        // Round 1: two large read-only calls (view_panel paged + map_city)
        AddRound(1,
            ("c1_a", "view_panel", "{\"tab\":\"cities\",\"targetId\":\"801:catalog\"}",
                MakePayload("[Panel page 1/2]\n## Settlements & Full Build Catalogs — Aššur", 18_500), "view_panel", "compact"),
            ("c1_b", "map_city", "{\"cityId\":\"801\",\"compact\":false}",
                MakePayload("## City Map — Aššur (Terr#7)", 14_500), "map_city", "compact"));

        // Round 2: action receipt + large military panel mentioning "REIGN OF TERROR" (tests word-boundary safety)
        AddRound(2,
            ("c2_a", "city_queue", "{\"cityId\":\"801\",\"action\":\"enqueue\",\"item\":\"Quarter_Market\"}",
                MakePayload("OK [Verified]: Enqueued Quarter_Market at slot [0] in Aššur.", 520), "city_queue", "action"),
            ("c2_b", "view_panel", "{\"tab\":\"military\"}",
                MakePayload("## Military Overview — Turn 214", 16_500, "Doctrine note: REIGN OF TERROR civic active (+2 CS)"), "view_panel", "compact"));

        // Round 3: large battle_preview + ERROR on battle_preview (error must stay verbatim!)
        AddRound(3,
            ("c3_a", "battle_preview", "{\"armyId\":\"9001\",\"targetArmyId\":\"500\"}",
                MakePayload("## Battle Preview: Army 9001 vs 500", 13_500), "battle_preview", "compact"),
            ("c3_b", "battle_preview", "{\"armyId\":\"9002\",\"targetArmyId\":\"999\"}",
                MakePayload("ERROR [BattlePreviewNotVisible]: Target army 999 is outside vision.", 950), "battle_preview", "error"));

        // Round 4: large map_route + short <=600-char map_hex (must stay verbatim!)
        AddRound(4,
            ("c4_a", "map_route", "{\"armyId\":\"9001\",\"x\":42,\"y\":19}",
                MakePayload("## Route Preview Army 9001 -> (42,19)", 12_500), "map_route", "compact"),
            ("c4_b", "map_hex", "{\"x\":42,\"y\":19,\"radius\":0}",
                MakePayload("## Hex (42,19) Plains — Clear, MovementCost=1", 420), "map_hex", "short"));

        // Round 5: plain-text 0-tool-call assistant reply + user nudge (must remain 100% byte-identical!)
        messages.Add(new LlmChatMessage
        {
            Role = "assistant",
            Content = "Re-evaluating northern flank movement before committing siege orders.",
            ReasoningContent = "[Thinking R05 plain-text] " + new string('E', 1_374)
        });
        messages.Add(new LlmChatMessage
        {
            Role = "user",
            Content = "You did not invoke any tool. Use the provided function tools to inspect panels/maps or execute turn actions, then invoke `end_turn`."
        });

        // Round 6: battle_command receipt + ERROR on city_queue
        AddRound(6,
            ("c6_a", "battle_command", "{\"battleId\":\"77\",\"action\":\"attack\"}",
                MakePayload("OK [Verified]: Battle 77 unit strike resolved (Enemy HP 100 -> 42).", 640), "battle_command", "action"),
            ("c6_b", "city_queue", "{\"cityId\":\"802\",\"action\":\"enqueue\"}",
                MakePayload("ERROR [QueueLocked]: Settlement 802 queue frozen by active siege.", 820), "city_queue", "error"));

        // Round 7: inspect_definition + read_manual
        AddRound(7,
            ("c7_a", "inspect_definition", "{\"definitionType\":\"unit\",\"definitionName\":\"Unit_Era3_Knight\"}",
                MakePayload("## Definition: Unit_Era3_Knight (Heavy Cavalry, CS=39)", 14_000), "inspect_definition", "compact"),
            ("c7_b", "read_manual", "{\"topic\":\"04\"}",
                MakePayload("# Chapter 04: Tactical Combat & Sieges", 15_000), "read_manual", "compact"));

        // Round 8: view_panel with Name=null on tool msg (tests ToolCallId back-lookup!) + large map_hex
        AddRound(8,
            ("c8_a", "view_panel", "{\"tab\":\"diplomacy\",\"targetId\":\"2\"}",
                MakePayload("## Diplomacy Detail — Empire #2 (WarSupport=68)", 16_000), null, "compact"),
            ("c8_b", "map_hex", "{\"x\":18,\"y\":27,\"radius\":3}",
                MakePayload("## Map Hex Window @(18,27) r=3", 13_000), "map_hex", "compact"));

        // Round 9: REJECTED on view_panel + FAILED on map_route (both must stay verbatim!)
        AddRound(9,
            ("c9_a", "view_panel", "{\"tab\":\"cities\",\"targetId\":\"802\"}",
                MakePayload("REJECTED: City 802 panel query rejected during simultaneous frame sync.", 1_100), "view_panel", "error"),
            ("c9_b", "map_route", "{\"armyId\":\"9003\",\"x\":10,\"y\":10}",
                MakePayload("FAILED: Unable to resolve embarkation route for Army 9003.", 980), "map_route", "error"));

        // Round 10: view_panel economy + map_city preview
        AddRound(10,
            ("c10_a", "view_panel", "{\"tab\":\"economy\"}",
                MakePayload("## Economy & Trade Ledger — Turn 214", 17_000), "view_panel", "compact"),
            ("c10_b", "map_city", "{\"cityId\":\"803\",\"previewItem\":\"Quarter_Science\"}",
                MakePayload("## Placement Preview Quarter_Science in Carthage", 14_000), "map_city", "compact"));

        // Round 11: move_army action receipt
        AddRound(11,
            ("c11_a", "move_army", "{\"armyId\":\"9001\",\"x\":41,\"y\":18}",
                MakePayload("OK [Verified]: Army 9001 moved to (41,18), RemainingMP=2.", 580), "move_army", "action"));

        // Round 12: view_panel society + map_atlas
        AddRound(12,
            ("c12_a", "view_panel", "{\"tab\":\"society\"}",
                MakePayload("## Civics, Religion & Ideology Overview", 15_500), "view_panel", "compact"),
            ("c12_b", "map_atlas", "{}",
                MakePayload("## Strategic World Atlas — 80x50", 16_000), "map_atlas", "compact"));

        // Rounds 13-15: older large read-only calls still outside the newest 4 tool outputs.
        // R20 fix: Pass 1 guards on compactable (non-reasoning) chars > ReadOnlyTargetChars (60,000),
        // so the 25.2K immutable assistant ReasoningContent in this fixture no longer forces over-compaction:
        // compacting the first 15 older read-only items (c1_a..c14_a) drops compactable chars below 60,000 (~53K),
        // leaving c15_a preserved verbatim while total continuation chars still drop from ~289K to <= 80K.
        AddRound(13,
            ("c13_a", "view_panel", "{\"tab\":\"cities\",\"targetId\":\"804:infra\"}",
                MakePayload("## City Infrastructure — Nineveh", 15_000), "view_panel", "compact"));
        AddRound(14,
            ("c14_a", "battle_preview", "{\"armyId\":\"9005\",\"targetArmyId\":\"601\"}",
                MakePayload("## Battle Preview: Army 9005 vs 601", 14_500), "battle_preview", "compact"));
        AddRound(15,
            ("c15_a", "view_panel", "{\"tab\":\"military\",\"targetId\":\"battle:77\"}",
                MakePayload("## Live Tactical Battle #77 — Round 2", 14_000), "view_panel", "keep_under_target"));

        // Rounds 16-18: MOST RECENT 4 tool outputs (ALL MUST STAY 100% VERBATIM!)
        AddRound(16,
            ("c16_a", "view_panel", "{\"tab\":\"cities\",\"targetId\":\"805\"}",
                MakePayload("## City Detail — Babylon (Recent #4)", 6_500), "view_panel", "recent"));
        AddRound(17,
            ("c17_a", "map_city", "{\"cityId\":\"805\"}",
                MakePayload("## City Map — Babylon (Recent #3)", 6_500), "map_city", "recent"),
            ("c17_b", "battle_preview", "{\"armyId\":\"9001\",\"targetArmyId\":\"501\"}",
                MakePayload("## Battle Preview: Army 9001 vs 501 (Recent #2)", 6_500), "battle_preview", "recent"));
        AddRound(18,
            ("c18_a", "view_panel", "{\"tab\":\"military\",\"targetId\":\"battle:77\"}",
                MakePayload("## Live Tactical Battle #77 — Round 3 (Recent #1)", 6_500), "view_panel", "recent"));

        meta = new FixtureMetadata(expectedCompacted, recent4, actionReceipts, errorTools, shortReadOnly);
        return messages;
    }
}
