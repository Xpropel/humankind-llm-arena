using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Orchestrator.Llm;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-25 Gamma verification suite (1M / 70% high-capacity compaction hardening):
/// - ToolOutputContinuationCompactor triggers read-only tool compaction when compactableChars &lt;= 900K
///   but totalChars (including immutable ReasoningContent) breaches the safety ceiling, keeping EVERY
///   ReasoningContent 100% byte-identical, emitting warning telemetry if still over ceiling, and using
///   dynamic FormatBudgetLabel ("980K" vs "80K").
/// - ContinuationPromptBudget.Apply(messages, 980_000) never silently returns over budget when
///   availableForCurrent &lt; currentToolIndices.Count * 400 or oversized newest non-reasoning payload remains,
///   while preserving ReasoningContent and leaving default 80K behavior intact.
/// - Pass 2 ActionDumpCappedChars scales proportionally under 980K (9,800, capped &lt;= 12,000) vs 80K (1,600),
///   and PlayerTrial.cs enforces ContinuationPromptBudget.Apply(messages) parity with EmpireTurnToolSession.cs.
/// - docs/mr25_scenarios/*.json are 4 strict unique ScenarioPlan specs (unique TimeoutSeconds &amp; SHA-256 vs mr08..mr24).
/// </summary>
public static class MR25HighCapacityCompactionAndReasoningTests
{
    public static void Register(Action<string, Action> run)
    {
        run("MR25-Gamma-1: ToolOutputContinuationCompactor enforces 1M/70% total-chars safety ceiling with byte-identical ReasoningContent and dynamic 980K labels", () =>
        {
            var hiPolicy = PromptBudgetPolicy.HighCapacity1M70;
            Assert(ToolOutputContinuationCompactor.FormatBudgetLabel(80_000) == "80K", "80,000 must format as 80K.");
            Assert(ToolOutputContinuationCompactor.FormatBudgetLabel(980_000) == "980K", "980,000 must format as 980K.");
            Assert(ToolOutputContinuationCompactor.FormatBudgetLabel(1_250_000) == "1250K", "1,250,000 must format as 1250K.");
            Assert(ToolOutputContinuationCompactor.FormatBudgetLabel(12_500) == "12.5K", "12,500 must format as 12.5K.");
            Assert(ToolOutputContinuationCompactor.FormatBudgetLabel(900) == "900", "900 must format as 900.");

            // (a) compactableChars (~649K) <= 900K, immutable ReasoningContent (660K) pushes totalChars (~1.31M) > 1.25M safety ceiling.
            var msgs = new List<LlmChatMessage>
            {
                new() { Role = "system", Content = "sys" },
                new() { Role = "user", Content = "turn 1" }
            };
            var originalReasoning = new List<string>();
            for (int r = 0; r < 12; r++)
            {
                string reasoning = $"[R{r:D2}] " + new string((char)('A' + (r % 26)), 54_994);
                originalReasoning.Add(reasoning);
                msgs.Add(new LlmChatMessage
                {
                    Role = "assistant",
                    Content = "plan",
                    ReasoningContent = reasoning,
                    ToolCalls = new List<LlmToolCall>
                    {
                        new() { Id = $"ro_{r}", Name = "view_panel", ArgumentsJson = "{\"tab\":\"cities\"}" }
                    }
                });
                msgs.Add(new LlmChatMessage
                {
                    Role = "tool",
                    ToolCallId = $"ro_{r}",
                    Name = "view_panel",
                    Content = $"## Panel R{r}\n" + new string('P', 54_000)
                });
            }

            int compactableBefore = ToolOutputContinuationCompactor.MeasureCompactableContinuationChars(msgs);
            int totalBefore = ToolOutputContinuationCompactor.MeasureContinuationChars(msgs);
            Assert(compactableBefore <= hiPolicy.ContinuationTriggerChars,
                $"Fixture compactable chars must be <= 900K (got {compactableBefore:N0}).");
            Assert(totalBefore > ToolOutputContinuationCompactor.MaxSafeHighCapacityHardBudgetChars,
                $"Fixture total chars must exceed 1.25M safety ceiling (got {totalBefore:N0}).");

            var metrics = ToolOutputContinuationCompactor.ApplyToolOutputsOnly(
                msgs,
                hiPolicy.ContinuationTriggerChars,
                hiPolicy.ContinuationReadOnlyTargetChars,
                hiPolicy.ContinuationHardBudgetChars,
                hiPolicy.ContinuationRecentToolOutputsKeptVerbatim,
                hiPolicy.ContinuationMinCompactableReadOnlyChars);

            Assert(metrics.CompactedEntries > 0, "Safety ceiling must trigger read-only tool compaction.");
            Assert(metrics.Chars <= ToolOutputContinuationCompactor.MaxSafeHighCapacityHardBudgetChars,
                $"Safety ceiling compaction must bring total chars <= 1.25M (got {metrics.Chars:N0}).");
            Assert(metrics.Chars == ToolOutputContinuationCompactor.MeasureContinuationChars(msgs),
                "Reported Chars must match MeasureContinuationChars.");
            VerifyAllReasoningIdentical(msgs, originalReasoning);

            // (b) Reasoning alone exceeds 1.25M -> compacts eligible read-only outputs, keeps newest 1 floor & ALL reasoning byte-identical, emits warning.
            var overMsgs = new List<LlmChatMessage>
            {
                new() { Role = "system", Content = "sys" },
                new() { Role = "user", Content = "turn 1" }
            };
            var overReasoning = new List<string>();
            for (int r = 0; r < 10; r++)
            {
                string reasoning = $"[OVER-{r}] " + new string('T', 131_991);
                overReasoning.Add(reasoning);
                overMsgs.Add(new LlmChatMessage
                {
                    Role = "assistant",
                    Content = "plan",
                    ReasoningContent = reasoning,
                    ToolCalls = new List<LlmToolCall>
                    {
                        new() { Id = $"ov_{r}", Name = "view_panel", ArgumentsJson = "{\"tab\":\"economy\"}" }
                    }
                });
                overMsgs.Add(new LlmChatMessage
                {
                    Role = "tool",
                    ToolCallId = $"ov_{r}",
                    Name = "view_panel",
                    Content = $"## Economy R{r}\n" + new string('Q', 50_000)
                });
            }

            string stderrText;
            var origErr = Console.Error;
            using (var sw = new StringWriter())
            {
                Console.SetError(sw);
                try
                {
                    var overMetrics = ToolOutputContinuationCompactor.ApplyToolOutputsOnly(
                        overMsgs,
                        hiPolicy.ContinuationTriggerChars,
                        hiPolicy.ContinuationReadOnlyTargetChars,
                        hiPolicy.ContinuationHardBudgetChars,
                        hiPolicy.ContinuationRecentToolOutputsKeptVerbatim,
                        hiPolicy.ContinuationMinCompactableReadOnlyChars);
                    Assert(overMetrics.CompactedEntries >= 1,
                        "Over-ceiling reasoning-heavy fixture must compact eligible read-only outputs.");
                    Assert(overMetrics.Chars > ToolOutputContinuationCompactor.MaxSafeHighCapacityHardBudgetChars,
                        "When immutable reasoning alone exceeds 1.25M, total chars must remain above ceiling without mutating reasoning.");
                }
                finally
                {
                    Console.SetError(origErr);
                }
                stderrText = sw.ToString();
            }
            VerifyAllReasoningIdentical(overMsgs, overReasoning);
            Assert(stderrText.Contains("WARNING:", StringComparison.Ordinal) &&
                   stderrText.Contains("1,250,000", StringComparison.Ordinal) &&
                   stderrText.Contains("980K continuation budget", StringComparison.Ordinal) &&
                   !Regex.IsMatch(stderrText, @"\b80K continuation budget\b"),
                $"Expected safety-ceiling warning with 980K label on stderr, got: {stderrText}");

            // (c) Dynamic budget labels in BuildCappedActionReceipt and BuildToolSummary (980K vs 80K).
            string bigPayload = "## Cities\n" + string.Join('\n', Enumerable.Range(0, 300).Select(i => $"row-{i:D3}: " + new string('x', 80)));
            string action980 = ToolOutputContinuationCompactor.BuildCappedActionReceipt(1, "city_queue", bigPayload, 9_800, 980_000);
            string action80 = ToolOutputContinuationCompactor.BuildCappedActionReceipt(1, "city_queue", bigPayload, 1_600);
            Assert(action980.Contains("980K continuation budget", StringComparison.Ordinal) &&
                   !Regex.IsMatch(action980, @"\b80K continuation budget\b"),
                $"Expected 980K label in high-capacity action receipt, got: {action980}");
            Assert(action80.Contains("80K continuation budget", StringComparison.Ordinal),
                "Default BuildCappedActionReceipt must preserve 80K label.");

            string summary980 = ContinuationPromptBudget.BuildToolSummary(bigPayload, 6_000, "view_panel", 980_000);
            string summary80 = ContinuationPromptBudget.BuildToolSummary(bigPayload, 6_000, "view_panel");
            Assert(summary980.Contains("980K in-turn continuation budget", StringComparison.Ordinal) &&
                   !Regex.IsMatch(summary980, @"\b80K in-turn continuation budget\b"),
                $"Expected 980K label in high-capacity BuildToolSummary, got: {summary980}");
            Assert(summary80.Contains("80K in-turn continuation budget", StringComparison.Ordinal),
                "Default BuildToolSummary must preserve 80K label.");
        });

        run("MR25-Gamma-2: ContinuationPromptBudget.Apply(messages, 980_000) converges <= 980_000 without silent overflow and leaves 80K intact", () =>
        {
            // (a) availableForCurrent < currentToolIndices.Count * 400 (30 tools * 400 = 12,000 > ~6,872 available).
            const int budget980K = 980_000;
            string immutableReasoning = "[NEWEST-REASONING] " + new string('N', 971_981);
            var toolCalls = new List<LlmToolCall>();
            var messages = new List<LlmChatMessage>
            {
                new() { Role = "system", Content = "sys" },
                new() { Role = "user", Content = "turn 1" }
            };
            for (int i = 0; i < 30; i++)
                toolCalls.Add(new LlmToolCall { Id = $"c_{i}", Name = "view_panel", ArgumentsJson = "{\"tab\":\"cities\"}" });
            messages.Add(new LlmChatMessage
            {
                Role = "assistant",
                Content = "batch",
                ReasoningContent = immutableReasoning,
                ToolCalls = toolCalls
            });
            for (int i = 0; i < 30; i++)
            {
                messages.Add(new LlmChatMessage
                {
                    Role = "tool",
                    ToolCallId = $"c_{i}",
                    Name = "view_panel",
                    Content = $"## Panel {i}\n" + new string('D', 10_000)
                });
            }

            var metrics = ContinuationPromptBudget.Apply(messages, budget980K);
            Assert(metrics.RawChars > budget980K, $"Expected raw > 980K, got {metrics.RawChars:N0}.");
            Assert(metrics.Chars <= budget980K && metrics.CompactedEntries > 0,
                $"Apply(messages, 980_000) must converge <= 980,000 (got {metrics.Chars:N0}, compacted={metrics.CompactedEntries}).");
            Assert(string.Equals(messages[2].ReasoningContent, immutableReasoning, StringComparison.Ordinal),
                "High-capacity convergence fallback must leave ReasoningContent byte-identical.");

            // (b) Even when assistant Content alone pushes total > 980K after tool compaction, TrimLargestContinuationPayloads converges <= 980K.
            string shortReasoning = "[KEEP-REASONING] " + new string('K', 500);
            var contentHeavy = new List<LlmChatMessage>
            {
                new() { Role = "system", Content = "sys" },
                new() { Role = "user", Content = "turn 1" },
                new()
                {
                    Role = "assistant",
                    Content = new string('A', 976_000),
                    ReasoningContent = shortReasoning,
                    ToolCalls = Enumerable.Range(0, 30)
                        .Select(i => new LlmToolCall { Id = $"h_{i}", Name = "view_panel", ArgumentsJson = "{\"tab\":\"cities\"}" })
                        .ToList()
                }
            };
            for (int i = 0; i < 30; i++)
            {
                contentHeavy.Add(new LlmChatMessage
                {
                    Role = "tool",
                    ToolCallId = $"h_{i}",
                    Name = "view_panel",
                    Content = $"## Heavy {i}\n" + new string('H', 10_000)
                });
            }
            var heavyMetrics = ContinuationPromptBudget.Apply(contentHeavy, budget980K);
            Assert(heavyMetrics.Chars <= budget980K && heavyMetrics.CompactedEntries > 0,
                $"Oversized newest assistant content must converge <= 980,000 (got {heavyMetrics.Chars:N0}).");
            Assert(string.Equals(contentHeavy[2].ReasoningContent, shortReasoning, StringComparison.Ordinal),
                "TrimLargestContinuationPayloads fallback on high-capacity path must leave ReasoningContent byte-identical.");

            // (c) Default 80K path stays <= 80,000 and keeps the 80K label.
            var legacyMsgs = new List<LlmChatMessage>
            {
                new() { Role = "system", Content = "sys" },
                new() { Role = "user", Content = "turn 1" },
                new()
                {
                    Role = "assistant",
                    Content = "plan",
                    ReasoningContent = "old reasoning",
                    ToolCalls = new List<LlmToolCall>
                    {
                        new() { Id = "leg_1", Name = "view_panel", ArgumentsJson = "{\"tab\":\"cities\"}" }
                    }
                },
                new()
                {
                    Role = "tool",
                    ToolCallId = "leg_1",
                    Name = "view_panel",
                    Content = "## Cities\n" + new string('L', 120_000)
                }
            };
            var legMetrics = ContinuationPromptBudget.Apply(legacyMsgs);
            Assert(legMetrics.Chars <= ContinuationPromptBudget.BudgetChars &&
                   legacyMsgs[3].Content!.Contains("80K in-turn continuation budget", StringComparison.Ordinal),
                $"Default Apply(messages) must stay <= 80K with 80K label (got {legMetrics.Chars:N0}).");
        });

        run("MR25-Gamma-3: Pass 2 ActionDumpCappedChars scales under 980K (9,800, capped <= 12,000) vs 80K (1,600) and PlayerTrial.cs keeps Apply(messages) parity", () =>
        {
            Assert(ToolOutputContinuationCompactor.ResolveActionDumpCapChars(80_000) == ToolOutputContinuationCompactor.ActionDumpCappedChars &&
                   ToolOutputContinuationCompactor.ActionDumpCappedChars == 1_600,
                "80K Pass 2 action dump cap must remain 1,600.");
            Assert(ToolOutputContinuationCompactor.ResolveActionDumpCapChars(980_000) == 9_800,
                "980K Pass 2 action dump cap must scale to 9,800.");
            Assert(ToolOutputContinuationCompactor.ResolveActionDumpCapChars(1_250_000) == 12_000,
                "1.25M Pass 2 action dump cap must clamp at 12,000.");
            Assert(ToolOutputContinuationCompactor.ResolveActionDumpCapChars(120_000) == 1_600,
                "120K Pass 2 action dump cap must floor at 1,600.");

            static List<LlmChatMessage> BuildActionDumpChat(int rounds, int bodyLines)
            {
                var chat = new List<LlmChatMessage>
                {
                    new() { Role = "system", Content = "sys" },
                    new() { Role = "user", Content = "turn 1" }
                };
                for (int r = 1; r <= rounds; r++)
                {
                    chat.Add(new LlmChatMessage
                    {
                        Role = "assistant",
                        Content = $"act {r}",
                        ReasoningContent = $"thought {r}",
                        ToolCalls = new List<LlmToolCall>
                        {
                            new() { Id = $"act_{r}", Name = "city_queue", ArgumentsJson = $"{{\"cityId\":\"{800 + r}\"}}" }
                        }
                    });
                    var sb = new StringBuilder();
                    sb.AppendLine($"OK [Verified]: City {800 + r} queue updated cleanly.");
                    for (int line = 0; line < bodyLines; line++)
                        sb.AppendLine($"  detail-row-{line:D3}: " + new string('q', 95));
                    sb.AppendLine($"TAIL-STATUS-{r}: Final queue length=4, ETA=3t.");
                    chat.Add(new LlmChatMessage
                    {
                        Role = "tool",
                        ToolCallId = $"act_{r}",
                        Name = "city_queue",
                        Content = sb.ToString()
                    });
                }
                return chat;
            }

            var hiChat = BuildActionDumpChat(rounds: 35, bodyLines: 290); // ~32K each -> ~1.12M > 980K
            var hiPolicy = PromptBudgetPolicy.HighCapacity1M70;
            var hiMetrics = ToolOutputContinuationCompactor.ApplyToolOutputsOnly(
                hiChat,
                hiPolicy.ContinuationTriggerChars,
                hiPolicy.ContinuationReadOnlyTargetChars,
                hiPolicy.ContinuationHardBudgetChars,
                hiPolicy.ContinuationRecentToolOutputsKeptVerbatim,
                hiPolicy.ContinuationMinCompactableReadOnlyChars);
            string hiAct1 = hiChat.Single(m => m.ToolCallId == "act_1").Content!;
            Assert(hiMetrics.CompactedEntries > 0 &&
                   ToolOutputContinuationCompactor.MeasureCompactableContinuationChars(hiChat) <= hiPolicy.ContinuationHardBudgetChars,
                $"High-capacity Pass 2 must bring compactable chars <= 980K (compacted={hiMetrics.CompactedEntries}).");
            Assert(hiAct1.Length > 5_000 && hiAct1.Length <= 9_800 &&
                   hiAct1.Contains("OK [Verified]: City 801 queue updated cleanly.", StringComparison.Ordinal) &&
                   hiAct1.Contains("TAIL-STATUS-1: Final queue length=4, ETA=3t.", StringComparison.Ordinal) &&
                   hiAct1.Contains("980K continuation budget", StringComparison.Ordinal) &&
                   !Regex.IsMatch(hiAct1, @"\b80K continuation budget\b"),
                $"High-capacity Pass 2 receipt must cap near 9,800 with head/tail/980K label (len={hiAct1.Length}).");

            var legChat = BuildActionDumpChat(rounds: 10, bodyLines: 105); // ~12K each -> ~120K > 80K
            var legMetrics = ToolOutputContinuationCompactor.ApplyToolOutputsOnly(legChat);
            string legAct1 = legChat.Single(m => m.ToolCallId == "act_1").Content!;
            Assert(legMetrics.CompactedEntries > 0 && legAct1.Length <= 1_600 &&
                   legAct1.Contains("80K continuation budget", StringComparison.Ordinal),
                $"Legacy 80K Pass 2 receipt must cap <= 1,600 with 80K label (len={legAct1.Length}).");

            string root = FindRepoRoot();
            string trialSrc = File.ReadAllText(
                Path.Combine(root, "src", "HumankindArena.Orchestrator", "Scenarios", "PlayerTrial.cs"),
                Encoding.UTF8);
            int hiIdx = trialSrc.IndexOf("else if (promptPolicy.IsHighCapacity)", StringComparison.Ordinal);
            int hiApplyIdx = trialSrc.IndexOf("ContinuationPromptBudget.Apply(messages, promptPolicy.ContinuationHardBudgetChars);", StringComparison.Ordinal);
            int legacyElseIdx = hiApplyIdx >= 0 ? trialSrc.IndexOf("else\n", hiApplyIdx, StringComparison.Ordinal) : -1;
            int legacyApplyIdx = legacyElseIdx >= 0 ? trialSrc.IndexOf("ContinuationPromptBudget.Apply(messages);", legacyElseIdx, StringComparison.Ordinal) : -1;
            Assert(hiIdx >= 0 && hiApplyIdx > hiIdx && legacyElseIdx > hiApplyIdx && legacyApplyIdx > legacyElseIdx,
                "PlayerTrial.cs must call ContinuationPromptBudget.Apply(messages) in the non-high-capacity else branch.");
        });

        run("MR25-Gamma-4: 4 strict unique docs/mr25_scenarios/*.json specs & file line-count caps (<= 1,000L)", () =>
        {
            string root = FindRepoRoot();
            foreach (string rel in new[]
                     {
                         "src/HumankindArena.Orchestrator/Llm/ToolOutputContinuationCompactor.cs",
                         "src/HumankindArena.Orchestrator/Tools/ContinuationPromptBudget.WaterFill.cs",
                         "src/HumankindArena.Orchestrator/Tools/WonderPlacementEnricher.cs",
                         "src/HumankindArena.Orchestrator/Scenarios/PlayerTrial.cs",
                         "src/HumankindArena.Orchestrator/Tests/MR25HighCapacityCompactionAndReasoningTests.cs"
                     })
            {
                int lines = File.ReadAllLines(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)), Encoding.UTF8).Length;
                Assert(lines <= 1_000, $"{rel} has {lines} lines, exceeding the 1,000-line invariant.");
            }

            string mr25Dir = Path.Combine(root, "docs", "mr25_scenarios");
            string[] expected =
            {
                "mr25_high_capacity_multi_wave_t420.json",
                "mr25_reasoning_heavy_compaction_t296.json",
                "mr25_strict_dto_sentinel_gate_audit.json",
                "mr25_waterfill_convergence_and_q1_rules.json"
            };
            Assert(Directory.Exists(mr25Dir), "docs/mr25_scenarios directory must exist.");
            string[] actual = Directory.GetFiles(mr25Dir, "*.json")
                .Select(p => Path.GetFileName(p)!)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            Assert(actual.SequenceEqual(expected, StringComparer.Ordinal),
                $"Unexpected files in docs/mr25_scenarios: {string.Join(", ", actual)}");

            var seenSha = new Dictionary<string, string>(StringComparer.Ordinal);
            var seenTimeouts = new HashSet<int>();
            var plans = new Dictionary<string, ScenarioPlan>(StringComparer.Ordinal);

            foreach (string file in expected)
            {
                string path = Path.Combine(mr25Dir, file);
                string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                Assert(!seenSha.ContainsKey(sha), $"Duplicate SHA-256 in docs/mr25_scenarios for {file} ({sha}).");
                seenSha[sha] = file;

                using var doc = ScenarioPlan.Read(path);
                var plan = JsonSerializer.Deserialize<ScenarioPlan>(doc.RootElement.GetRawText(), ScenarioPlan.Options);
                Assert(plan != null, $"{file} deserialized to null.");
                plan!.Validate();
                Assert(plan.Require.Count == 4, $"{file} must specify verification criteria for all 4 seats.");
                Assert(seenTimeouts.Add(plan.TimeoutSeconds),
                    $"{file} shares duplicate TimeoutSeconds={plan.TimeoutSeconds} within MR-25.");
                plans[file] = plan;
            }

            int[] expectedTimeouts = { 17100, 17400, 17700, 18000 };
            Assert(seenTimeouts.OrderBy(t => t).SequenceEqual(expectedTimeouts),
                $"MR-25 TimeoutSeconds must be [17100, 17400, 17700, 18000], got [{string.Join(", ", seenTimeouts.OrderBy(t => t))}].");

            foreach (string siblingDir in new[]
                     {
                         "mr08_scenarios", "mr09_scenarios", "mr10_scenarios", "mr11_scenarios", "mr12_scenarios",
                         "mr13_scenarios", "mr14_scenarios", "mr15_scenarios", "mr16_scenarios", "mr17_scenarios",
                         "mr18_scenarios", "mr19_scenarios", "mr20_scenarios", "mr21_scenarios", "mr22_scenarios",
                         "mr23_scenarios", "mr24_scenarios"
                     })
            {
                string fullDir = Path.Combine(root, "docs", siblingDir);
                if (!Directory.Exists(fullDir)) continue;
                foreach (string path in Directory.GetFiles(fullDir, "*.json"))
                {
                    string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                    Assert(!seenSha.ContainsKey(sha),
                        $"MR-25 scenario collides with {siblingDir}/{Path.GetFileName(path)} ({sha}).");
                    using var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
                    if (doc.RootElement.TryGetProperty("TimeoutSeconds", out var ts) && ts.TryGetInt32(out int tVal))
                        Assert(!seenTimeouts.Contains(tVal),
                            $"MR-25 scenario shares TimeoutSeconds={tVal} with {siblingDir}/{Path.GetFileName(path)}.");
                }
            }

            const string t420Sha = "8b85d0f687608ddb1b2713b9521d72c074f883ad6602c01f03986d92a6dbb6d4";
            const string t356Sha = "e4fceba8a6d6df81fbea5b68bbc77b88705c8fc0bf7d1f8cefa8597d8b53804c";
            const string t296Sha = "b6f0cab1a15af162bc9b8a87208fffc459729a7249c6a3de9087dad352b366a1";
            const string t202Sha = "25875d78dc24d67608f6fee3349eaad4f1d2ffc5c198e271e7365791689024c7";

            AssertPin(plans["mr25_high_capacity_multi_wave_t420.json"], "auto-save 1819", t420Sha, 420, "mr25_high_capacity_multi_wave_t420.json");
            AssertPin(plans["mr25_reasoning_heavy_compaction_t296.json"], "auto-save 1655", t296Sha, 296, "mr25_reasoning_heavy_compaction_t296.json");
            AssertPin(plans["mr25_strict_dto_sentinel_gate_audit.json"], "auto-save 1829", t356Sha, 356, "mr25_strict_dto_sentinel_gate_audit.json");
            AssertPin(plans["mr25_waterfill_convergence_and_q1_rules.json"], "auto-save 1561", t202Sha, 202, "mr25_waterfill_convergence_and_q1_rules.json");
        });
    }

    private static void VerifyAllReasoningIdentical(List<LlmChatMessage> messages, List<string> expected)
    {
        var assistants = messages.Where(m => string.Equals(m.Role, "assistant", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert(assistants.Count == expected.Count,
            $"Assistant message count changed ({expected.Count} -> {assistants.Count}).");
        for (int i = 0; i < assistants.Count; i++)
        {
            Assert(string.Equals(assistants[i].ReasoningContent, expected[i], StringComparison.Ordinal),
                $"Golden Rule violated: assistant[{i}] ReasoningContent was modified.");
        }
    }

    private static void AssertPin(ScenarioPlan plan, string title, string sha, int turn, string name)
    {
        Assert(plan.SourceTitle == title &&
               plan.SourceFile != null &&
               plan.SourceFile.EndsWith("/" + title + ".ctr", StringComparison.Ordinal) &&
               string.Equals(plan.SourceSha256, sha, StringComparison.OrdinalIgnoreCase) &&
               plan.SourceTurn == turn && plan.TargetTurn == turn && plan.SeatCount == 4,
            $"{name} must pin exact {title} (T{turn}) hash and 4-seat contract.");
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from " + AppContext.BaseDirectory);
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("MR25-Gamma assertion failed: " + message);
    }
}
