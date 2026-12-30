using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.Orchestrator.Llm;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-27 E15 dynamic per-call wire tool-schema and compaction retention telemetry tests:
/// - SR27-E15-1: BuildChatCompletionsPayload and CompleteAsync report exact serialized wire ToolSchemaChars and preserve WireMatches
/// - SR27-E15-2: ApplyToolOutputsOnlyWithRetention tracks pre/post visible-object and verbatim tool-output retention without touching assistant turns
/// - SR27-E15-3: LlmCallAuditRecord + MatchTelemetryRecorder persist all 10 nullable fields, leaving legacy calls null and 36k/3/5 pins intact
/// - SR27-E15-4: Pure LF, zero BOM, zero secrets, and file-length caps (incl. MatchTelemetryRecorder &lt;= 955L)
/// </summary>
public static class SR27FowPurityPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR27-E15-1: Wire ToolSchemaChars matches exact serialized tools array in payload and CompleteAsync", () =>
        {
            var prof = new LlmEndpointProfile
            {
                BaseUrl = "https://fixture.invalid/v1", ProviderName = "XS", Model = "deepseek-v4.1-flash-1214",
                ApiKey = "test-only", ReasoningEffort = "max", MaxOutputTokens = 393216,
                Stream = false, MaxRetries = 3, RequestTimeoutSeconds = 720, RequireServedModelMatch = true
            };
            var msgs = new List<LlmChatMessage> { new() { Role = "user", Content = "ping" } };
            var tools = new List<object>
            {
                new Dictionary<string, object>
                {
                    ["type"] = "function",
                    ["function"] = new Dictionary<string, object>
                    {
                        ["name"] = "view_panel",
                        ["description"] = "Inspect \"public\" state & tabs",
                        ["parameters"] = new Dictionary<string, object> { ["type"] = "object", ["properties"] = new Dictionary<string, object>() }
                    }
                }
            };

            var built = OpenAiStreamingClient.BuildChatCompletionsPayload(prof, msgs, false, tools, "auto", false);
            using (var doc = JsonDocument.Parse(built.Json))
            {
                string wireToolsRaw = doc.RootElement.GetProperty("tools").GetRawText();
                Assert(built.ToolSchemaChars == wireToolsRaw.Length && built.ToolSchemaChars > 0,
                    $"ToolSchemaChars mismatch: got {built.ToolSchemaChars}, wire={wireToolsRaw.Length}.");
            }
            Assert(built.Json == OpenAiStreamingClient.BuildChatCompletionsPayloadJson(prof, msgs, false, tools, "auto", false),
                "BuildChatCompletionsPayloadJson must stay byte-identical to BuildChatCompletionsPayload.Json.");

            var emptyBuilt = OpenAiStreamingClient.BuildChatCompletionsPayload(prof, msgs, false, null, "auto", false);
            Assert(emptyBuilt.ToolSchemaChars == 0, "Empty tools must report ToolSchemaChars == 0.");

            const string okBody = """{"id":"e15","model":"deepseek-v4.1-flash-1214","choices":[{"index":0,"message":{"role":"assistant","content":"ok"},"finish_reason":"stop"}],"usage":{"prompt_tokens":10,"completion_tokens":2}}""";
            using var client = new OpenAiStreamingClient(new StubHandler(okBody));
            var res = client.CompleteAsync(prof, msgs, CancellationToken.None, tools, "auto").GetAwaiter().GetResult();
            Assert(res.Succeeded && res.ToolSchemaChars == built.ToolSchemaChars && res.WireMatches == true,
                $"CompleteAsync must record exact wire ToolSchemaChars ({built.ToolSchemaChars}) and WireMatches=true, got {res.ToolSchemaChars}/{res.WireMatches}.");
        });

        run("SR27-E15-2: Compaction retention counts stay exact when idle and drop truthfully when older views compact", () =>
        {
            var idle = new List<LlmChatMessage>
            {
                new() { Role = "system", Content = "sys" },
                new() { Role = "user", Content = "turn1" },
                new() { Role = "assistant", Content = "ok", ToolCalls = new List<LlmToolCall> { new() { Id = "c1", Name = "view_panel", ArgumentsJson = "{\"tab\":\"military\"}" } } },
                new() { Role = "tool", ToolCallId = "c1", Name = "view_panel", Content = "battle:8002 army:7783 city:949 tile:1287" }
            };
            var idleRes = ToolOutputContinuationCompactor.ApplyToolOutputsOnlyWithRetention(idle);
            Assert(idleRes.Metrics.CompactedEntries == 0 &&
                   idleRes.Retention.PreVisibleObjectCount == 4 &&
                   idleRes.Retention.PostVisibleObjectCount == 4 &&
                   idleRes.Retention.PreToolOutputCount == 1 &&
                   idleRes.Retention.PostVerbatimToolOutputCount == 1,
                $"Uncompacted retention mismatch: {idleRes.Retention}");

            var bigIds = new StringBuilder();
            for (int k = 0; k < 200; k++) bigIds.Append($"army:{1000 + k} city:{2000 + k} ");
            string oldDump = "panel header\n" + bigIds + new string('x', 70_000);
            var msgs = new List<LlmChatMessage>
            {
                new() { Role = "system", Content = "sys" },
                new() { Role = "user", Content = "turn1" },
                new() { Role = "assistant", Content = "keep-me", ReasoningContent = "think", ToolCalls = new List<LlmToolCall> { new() { Id = "t0", Name = "view_panel", ArgumentsJson = "{\"tab\":\"military\"}" } } },
                new() { Role = "tool", ToolCallId = "t0", Name = "view_panel", Content = oldDump }
            };
            for (int r = 1; r <= 5; r++)
            {
                msgs.Add(new LlmChatMessage { Role = "assistant", Content = $"r{r}", ToolCalls = new List<LlmToolCall> { new() { Id = $"t{r}", Name = "view_panel", ArgumentsJson = "{}" } } });
                msgs.Add(new LlmChatMessage { Role = "tool", ToolCallId = $"t{r}", Name = "view_panel", Content = $"unit:{r} ok" });
            }
            var compacted = ToolOutputContinuationCompactor.ApplyToolOutputsOnlyWithRetention(msgs);
            Assert(compacted.Metrics.CompactedEntries >= 1 &&
                   msgs[2].Content == "keep-me" && msgs[2].ReasoningContent == "think" &&
                   compacted.Retention.PreVisibleObjectCount > compacted.Retention.PostVisibleObjectCount &&
                   compacted.Retention.PreToolOutputCount == 6 &&
                   compacted.Retention.PostVerbatimToolOutputCount < 6,
                $"Expected retention drop after compaction while keeping assistant intact: {compacted.Retention}, compacted={compacted.Metrics.CompactedEntries}");
        });

        run("SR27-E15-3: MatchTelemetryRecorder persists nullable E15 telemetry and keeps 36k/3/5 pins intact", () =>
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "sr27_e15_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            try
            {
                var cfg = new ArenaMatchConfig { RunsOutputDirectory = tempRoot, EmpireCount = 2, PlayerSeats = new[] { 0, 1 } };
                var rec = new MatchTelemetryRecorder(cfg, "e15");
                var ok = new LlmStreamCallResult { Succeeded = true, HttpStatusCode = 200, PromptTokens = 50, CompletionTokens = 5, RequestedModel = "m", MaxOutputTokens = 393216, ToolSchemaChars = 12345 };
                var tel = new LlmCallBudgetTelemetry(4000, 12345, 6538, 393216, 570784, 981348, 20, 12, 8, 6);
                var r1 = rec.RecordLlmCall(1, 1, 1, 0, "E0", "F", 1, "sys", "usr", ok, new ParsedTurnDecision { ParseSucceeded = true }, round: 1, subPhaseIndex: 1, phaseKind: ActionAuditPhaseKind.Interactive, budgetTelemetry: tel);
                var r2 = rec.RecordLlmCall(1, 1, 2, 0, "E0", "F", 1, "sys", "usr", ok, new ParsedTurnDecision { ParseSucceeded = true }, round: 2, subPhaseIndex: 1, phaseKind: ActionAuditPhaseKind.Interactive);

                Assert(r1.SystemChars == 4000 && r1.ToolSchemaChars == 12345 && r1.EstimatedSystemAndToolTokens == 6538 &&
                       r1.EffectiveOutputReserveTokens == 393216 && r1.EffectiveInputTokenCap == 570784 && r1.ContinuationHardBudgetChars == 981348 &&
                       r1.PreCompactVisibleObjectCount == 20 && r1.PostCompactVisibleObjectCount == 12 &&
                       r1.PreCompactToolOutputCount == 8 && r1.PostCompactVerbatimToolOutputCount == 6,
                    "Recorded LlmCallAuditRecord missing E15 telemetry fields.");
                Assert(r2.ToolSchemaChars == null && r2.EffectiveInputTokenCap == null && r2.PreCompactVisibleObjectCount == null,
                    "Legacy RecordLlmCall without budgetTelemetry must leave E15 fields null.");

                string[] lines = File.ReadAllLines(Path.Combine(rec.RunDirectory, "llm_calls.jsonl"));
                var parsed = JsonSerializer.Deserialize<LlmCallAuditRecord>(lines[0])!;
                Assert(parsed.ToolSchemaChars == 12345 && parsed.PostCompactVisibleObjectCount == 12, "llm_calls.jsonl round-trip lost E15 telemetry.");
            }
            finally { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true); }

            Assert(new LlmEndpointProfile().MaxRetries == 3, "OrchestratorConfig LlmEndpointProfile.MaxRetries default must remain 3.");
            Assert(new PromptContextBudgetConfig().SystemAndToolSchemaReserveTokens == 36_000, "36,000 minimum schema reserve floor must remain intact.");
            var exCfg = ArenaMatchConfig.LoadFromFile(Path.Combine(FindRepoRoot(), "scripts", "profiles", "xs-dual-1214-qwen4.example.json"));
            for (int seat = 0; seat < 4; seat++)
                Assert(exCfg.ResolveProfileForEmpire(seat).MaxRetries == 5, $"Example profile seat {seat} MaxRetries must stay 5.");
        });

        run("SR27-E15-4: Touched files satisfy pure LF, zero BOM, zero secrets, and line caps", () =>
        {
            string root = FindRepoRoot();
            string secretPrefix = "sk-" + "st-";
            foreach (var (rel, cap) in new[]
            {
                ("src/HumankindArena.Orchestrator/LlmCallAuditRecord.cs", 960),
                ("src/HumankindArena.Orchestrator/OpenAiStreamingClient.cs", 960),
                ("src/HumankindArena.Orchestrator/MatchTelemetryRecorder.cs", 955),
                ("src/HumankindArena.Orchestrator/EmpireTurnToolSession.cs", 980),
                ("src/HumankindArena.Orchestrator/Llm/ToolOutputContinuationCompactor.cs", 980),
                ("src/HumankindArena.Orchestrator/Tests/SR27FowPurityPatchTests.cs", 250)
            })
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), $"{rel} has UTF-8 BOM.");
                string raw = Encoding.UTF8.GetString(bytes);
                Assert(!raw.Contains('\r') && !raw.Contains(secretPrefix, StringComparison.Ordinal), $"{rel} violated LF/secret hygiene.");
                int lines = raw.Split('\n').Length - (raw.EndsWith('\n') ? 1 : 0);
                Assert(lines <= cap, $"{rel} has {lines}L (cap {cap}L).");
            }
        });
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly string _body;
        internal StubHandler(string body) => _body = body;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(_body, Encoding.UTF8, "application/json") });
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln"))) return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException($"Could not locate HumankindLLMArena.sln above {AppContext.BaseDirectory}.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("ASSERTION FAILED: " + message);
    }
}
