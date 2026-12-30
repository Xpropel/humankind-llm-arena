using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Llm;

namespace HumankindArena.Orchestrator;

public static class R46ModelWireAndHighCapacityBudgetTests
{
    public static void Register(Action<string, Action> run)
    {
        static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        run("R46-1: deepseek-v4.1-flash-1214 unlocks DeepSeekTools with reasoning_content and thinking enabled", () =>
        {
            var profile = new LlmEndpointProfile
            {
                BaseUrl = "https://relay.example.invalid/v1",
                Model = "deepseek-v4.1-flash-1214",
                ReasoningEffort = "max",
                MaxOutputTokens = 393216,
                Stream = false
            };
            Assert(profile.IsXsRelay() && !profile.IsOfficialDeepSeek(), "1214 must route via XS relay, not official DeepSeek.");
            Assert(profile.DeepSeekTools() && !profile.QwenTools() && profile.PreserveToolHistory(),
                "1214 must enable DeepSeekTools and PreserveToolHistory without enabling QwenTools.");

            var messages = new List<LlmChatMessage>
            {
                new()
                {
                    Role = "assistant",
                    Content = "planning",
                    ReasoningContent = "deep trace",
                    ToolCalls = new List<LlmToolCall>
                    {
                        new() { Id = "c1", Name = "view_panel", ArgumentsJson = "{\"tab\":\"economy\"}" }
                    }
                }
            };
            string json = OpenAiStreamingClient.BuildChatCompletionsPayloadJson(
                profile, messages, false, new object[] { new { type = "function" } }, "auto", false);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            Assert(root.GetProperty("model").GetString() == "deepseek-v4.1-flash-1214", "Model mismatch.");
            Assert(!root.GetProperty("stream").GetBoolean(), "stream must be false.");
            Assert(root.GetProperty("max_tokens").GetInt32() == 393216, "max_tokens mismatch.");
            Assert(root.GetProperty("reasoning_effort").GetString() == "max", "reasoning_effort mismatch.");
            Assert(root.GetProperty("thinking").GetProperty("type").GetString() == "enabled", "thinking.type must be enabled.");
            Assert(!root.TryGetProperty("enable_thinking", out _), "DeepSeek payload must not emit enable_thinking.");
            Assert(root.GetProperty("messages")[0].GetProperty("reasoning_content").GetString() == "deep trace",
                "assistant reasoning_content must be preserved.");
        });

        run("R46-2: qwen4-max unlocks QwenTools with enable_thinking and thinking_budget", () =>
        {
            var profile = new LlmEndpointProfile
            {
                BaseUrl = "https://relay.example.invalid/v1",
                Model = "qwen4-max",
                ReasoningEffort = "xhigh",
                MaxOutputTokens = 262144,
                ThinkingBudget = 262144,
                Stream = false
            };
            Assert(profile.QwenTools() && !profile.DeepSeekTools() && profile.PreserveToolHistory(),
                "qwen4-max must enable QwenTools and PreserveToolHistory without DeepSeekTools.");

            var futureQwen = new LlmEndpointProfile
            {
                BaseUrl = "https://relay.example.invalid/v1",
                Model = "qwen4.5-max",
                ReasoningEffort = "xhigh"
            };
            Assert(futureQwen.QwenTools() && !futureQwen.DeepSeekTools(),
                "Qwen prefix must unlock QwenTools on XS relay.");

            string json = OpenAiStreamingClient.BuildChatCompletionsPayloadJson(
                profile,
                new List<LlmChatMessage> { new() { Role = "user", Content = "hi" } },
                false,
                new object[] { new { type = "function" } },
                "auto",
                false);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            Assert(root.GetProperty("enable_thinking").GetBoolean(), "enable_thinking must be true.");
            Assert(root.GetProperty("thinking_budget").GetInt32() == 262144, "thinking_budget mismatch.");
            Assert(!root.TryGetProperty("thinking", out _), "Qwen payload must not emit DeepSeek thinking object.");
        });

        run("R46-3: PromptContextBudgetConfig and PromptBudgetPolicy scale symmetrically inside 1M window after output/schema reserves and respect legacy disable", () =>
        {
            var cfg = new PromptContextBudgetConfig();
            Assert(cfg.ContextWindowTokens == 1_000_000 && Math.Abs(cfg.TargetContextUtilizationRatio - 0.70) < 1e-9 &&
                   cfg.OutputReserveTokens == PromptContextBudgetConfig.DefaultOutputReserveTokens &&
                   cfg.SystemAndToolSchemaReserveTokens == PromptContextBudgetConfig.DefaultSystemAndToolSchemaReserveTokens &&
                   cfg.EnableHighCapacityPromptBudget,
                "Default ContextBudget must be 1M / 0.70 / enabled with explicit output and schema reserves.");
            Assert(cfg.EffectiveInputTokenBudget == 570_000 &&
                   cfg.EffectiveInputTokenBudget + cfg.OutputReserveTokens + cfg.SystemAndToolSchemaReserveTokens <= cfg.ContextWindowTokens,
                $"Expected <= 570,000 effective tokens inside 1M window, got {cfg.EffectiveInputTokenBudget}.");
            Assert(cfg.EffectiveInputCharBudget <= 1_250_000 && cfg.EffectiveInputCharBudget >= 1_000_000,
                $"Expected conservative char budget in [1.0M, 1.25M], got {cfg.EffectiveInputCharBudget}.");

            cfg.ContextWindowTokens = 5_000_000;
            Assert(cfg.EffectiveInputTokenBudget == 570_000, "EffectiveInputTokenBudget must cap at 570,000 tokens.");
            Assert(cfg.EffectiveInputCharBudget <= 1_250_000, "EffectiveInputCharBudget must cap at 1,250,000 chars.");

            var high = PromptBudgetPolicy.FromContextWindow(1_000_000, 0.70, true);
            var highCopy = PromptBudgetPolicy.FromContextWindow(1_000_000, 0.70, true);
            Assert(high == highCopy && high == PromptBudgetPolicy.HighCapacity1M70 && high.IsHighCapacity,
                "1M/70% policy must be deterministic and equal HighCapacity1M70 across all seats.");
            Assert(high.TargetUserPromptChars == 420_000 && high.MaxL24CharsNatural == 220_000 &&
                   high.ContinuationTriggerChars == 900_000 && high.ContinuationHardBudgetChars == 980_000 &&
                   high.ContinuationHardBudgetChars <= 1_250_000 &&
                   high.ContinuationRecentToolOutputsKeptVerbatim == 24,
                "HighCapacity1M70 constants mismatch.");

            var mid = PromptBudgetPolicy.FromContextWindow(500_000, 0.70, true);
            Assert(mid.IsHighCapacity && mid.TargetUserPromptChars > PromptBudgetPolicy.Legacy80K.TargetUserPromptChars &&
                   mid.TargetUserPromptChars < high.TargetUserPromptChars,
                "500K/70% policy must scale strictly between Legacy80K and HighCapacity1M70.");

            var disabled = PromptBudgetPolicy.FromContextWindow(1_000_000, 0.70, false);
            Assert(disabled == PromptBudgetPolicy.Legacy80K && !disabled.IsHighCapacity,
                "Disabled high-capacity budget must return exact Legacy80K.");
        });

        run("R46-4: ToolOutputContinuationCompactor preserves 200K+ tool history under HighCapacity1M70 while legacy call still compacts above 64K", () =>
        {
            static List<LlmChatMessage> BuildLargeToolHistory()
            {
                var msgs = new List<LlmChatMessage>
                {
                    new() { Role = "system", Content = "sys" },
                    new() { Role = "user", Content = "turn prompt" }
                };
                string payload = "Panel header\n" + new string('x', 30_000);
                for (int i = 0; i < 8; i++)
                {
                    string id = $"call_{i}";
                    msgs.Add(new LlmChatMessage
                    {
                        Role = "assistant",
                        Content = null,
                        ReasoningContent = $"thought {i}",
                        ToolCalls = new List<LlmToolCall>
                        {
                            new() { Id = id, Name = "view_panel", ArgumentsJson = "{\"tab\":\"cities\"}" }
                        }
                    });
                    msgs.Add(new LlmChatMessage
                    {
                        Role = "tool",
                        ToolCallId = id,
                        Name = "view_panel",
                        Content = payload
                    });
                }
                return msgs;
            }

            var hiMsgs = BuildLargeToolHistory();
            var hiPolicy = PromptBudgetPolicy.HighCapacity1M70;
            var hiMetrics = ToolOutputContinuationCompactor.ApplyToolOutputsOnly(
                hiMsgs,
                hiPolicy.ContinuationTriggerChars,
                hiPolicy.ContinuationReadOnlyTargetChars,
                hiPolicy.ContinuationHardBudgetChars,
                hiPolicy.ContinuationRecentToolOutputsKeptVerbatim,
                hiPolicy.ContinuationMinCompactableReadOnlyChars);
            Assert(hiMetrics.RawChars > 200_000 && hiMetrics.CompactedEntries == 0 && hiMetrics.Chars == hiMetrics.RawChars,
                $"HighCapacity1M70 must leave 200K+ tool history untouched (raw={hiMetrics.RawChars}, compacted={hiMetrics.CompactedEntries}).");

            var legacyMsgs = BuildLargeToolHistory();
            var legacyMetrics = ToolOutputContinuationCompactor.ApplyToolOutputsOnly(legacyMsgs);
            Assert(legacyMetrics.RawChars > 200_000 && legacyMetrics.CompactedEntries > 0 && legacyMetrics.Chars < legacyMetrics.RawChars,
                $"Legacy parameterless call must compact above 64K (raw={legacyMetrics.RawChars}, final={legacyMetrics.Chars}, compacted={legacyMetrics.CompactedEntries}).");
        });

        run("R46-5: Example 1214 and dual profiles deserialize cleanly with 1M/0.70 ContextBudget and zero API keys", () =>
        {
            string root = FindRepoRoot();
            string[] relPaths =
            {
                "scripts/profiles/xs-deepseek-1214.example.json",
                "scripts/profiles/xs-dual-1214-qwen4.example.json"
            };
            foreach (string rel in relPaths)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing profile file: {rel}");
                string raw = File.ReadAllText(full);
                Assert(!raw.Contains("ApiKey", StringComparison.OrdinalIgnoreCase) &&
                       !raw.Contains("sk-", StringComparison.OrdinalIgnoreCase),
                    $"Example profile {rel} must not contain API keys or secrets.");
                var cfg = JsonSerializer.Deserialize<ArenaMatchConfig>(raw, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                })!;
                Assert(cfg.ContextBudget.ContextWindowTokens == 1_000_000 &&
                       Math.Abs(cfg.ContextBudget.TargetContextUtilizationRatio - 0.70) < 1e-9 &&
                       cfg.ContextBudget.EnableHighCapacityPromptBudget,
                    $"Profile {rel} must enable 1M/0.70 ContextBudget.");
                Assert(!cfg.DefaultModelProfile.Stream && cfg.DefaultModelProfile.Model == "deepseek-v4.1-flash-1214" &&
                       cfg.DefaultModelProfile.MaxOutputTokens == 393216 && cfg.DefaultModelProfile.ReasoningEffort == "max",
                    $"Profile {rel} default DeepSeek 1214 settings mismatch.");
            }
        });
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln above AppContext.BaseDirectory.");
    }
}
