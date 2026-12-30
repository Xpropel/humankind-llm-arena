using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-31 F15 tests: explicit wire "parallel_tool_calls":false + 400/422 omission fallback,
/// ParallelToolCallsWireSent persistence, WireMatches strictness, and guaranteed non-empty ParseError.
/// </summary>
public static class SR31FowPurityPatchTests
{
    private const string OkReply = """{"id":"f15","model":"deepseek-v4.1-flash-1214","choices":[{"index":0,"message":{"role":"assistant","content":"ok"},"finish_reason":"stop"}],"usage":{"prompt_tokens":10,"completion_tokens":2}}""";

    public static void Register(Action<string, Action> run)
    {
        run("SR31-F15-1: Explicit parallel_tool_calls:false is emitted on wire and recorded as ParallelToolCallsWireSent=false", () =>
        {
            var profOff = new LlmEndpointProfile { BaseUrl = "https://f15-off-" + Guid.NewGuid().ToString("N") + ".invalid/v1", ProviderName = "XS", Model = "deepseek-v4.1-flash-1214", ApiKey = "test-only", MaxOutputTokens = 8192, Stream = false, ParallelToolCalls = false, MaxRetries = 3, RequestTimeoutSeconds = 60, RequireServedModelMatch = true };
            var profOn = new LlmEndpointProfile { BaseUrl = profOff.BaseUrl, ProviderName = "XS", Model = profOff.Model, ApiKey = "test-only", MaxOutputTokens = 8192, Stream = false, ParallelToolCalls = true, MaxRetries = 3, RequestTimeoutSeconds = 60, RequireServedModelMatch = true };
            var msgs = new List<LlmChatMessage> { new() { Role = "user", Content = "ping" } };
            var tools = new List<object> { new { type = "function", function = new { name = "view_panel", parameters = new { type = "object" } } } };

            string pOffExplicit = OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profOff, msgs, false, tools, "auto", includeParallelToolCalls: true);
            string pOffOmitted = OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profOff, msgs, false, tools, "auto", includeParallelToolCalls: false);
            string pOnExplicit = OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profOn, msgs, false, tools, "auto", includeParallelToolCalls: true);
            string pNoTools = OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profOff, msgs, false, null, "auto", includeParallelToolCalls: true);
            Assert(pOffExplicit.Contains("\"parallel_tool_calls\":false", StringComparison.Ordinal) &&
                   !pOffOmitted.Contains("parallel_tool_calls", StringComparison.Ordinal) &&
                   pOnExplicit.Contains("\"parallel_tool_calls\":true", StringComparison.Ordinal) &&
                   !pNoTools.Contains("parallel_tool_calls", StringComparison.Ordinal),
                "BuildChatCompletionsPayloadJson parallel_tool_calls contract mismatch.");

            using var h = new ScriptedHandler(_ => OkResp());
            using var client = new OpenAiStreamingClient(h);
            var res = client.CompleteAsync(profOff, msgs, CancellationToken.None, tools, "auto").GetAwaiter().GetResult();
            Assert(res.Succeeded && res.ParallelToolCallsWireSent == false && res.WireMatches == true &&
                   h.Payloads.Count == 1 && h.Payloads[0].Contains("\"parallel_tool_calls\":false", StringComparison.Ordinal),
                $"Expected explicit false wire payload: {res.ParallelToolCallsWireSent}/{res.WireMatches}");

            var noToolRes = client.CompleteAsync(profOff, msgs, CancellationToken.None, null, "auto").GetAwaiter().GetResult();
            Assert(noToolRes.Succeeded && noToolRes.ParallelToolCallsWireSent == null && noToolRes.WireMatches == true &&
                   !h.Payloads[1].Contains("parallel_tool_calls", StringComparison.Ordinal),
                "Empty tools must omit parallel_tool_calls and record ParallelToolCallsWireSent=null.");
        });

        run("SR31-F15-2: 400/422 rejection of parallel_tool_calls:false falls back to omission and rejects spoofed true", () =>
        {
            var profOff = new LlmEndpointProfile { BaseUrl = "https://f15-fb-" + Guid.NewGuid().ToString("N") + ".invalid/v1", ProviderName = "XS", Model = "deepseek-v4.1-flash-1214", ApiKey = "test-only", MaxOutputTokens = 8192, Stream = false, ParallelToolCalls = false, MaxRetries = 3, RequestTimeoutSeconds = 60, RequireServedModelMatch = true };
            var msgs = new List<LlmChatMessage> { new() { Role = "user", Content = "ping" } };
            var tools = new List<object> { new { type = "function", function = new { name = "view_panel", parameters = new { type = "object" } } } };

            using var h = new ScriptedHandler(n => n == 1
                ? new HttpResponseMessage(HttpStatusCode.UnprocessableEntity) { Content = new StringContent("{\"error\":\"parallel_tool_calls unsupported\"}", Encoding.UTF8, "application/json") }
                : OkResp());
            using var client = new OpenAiStreamingClient(h);
            var res = client.CompleteAsync(profOff, msgs, CancellationToken.None, tools, "auto").GetAwaiter().GetResult();
            Assert(res.Succeeded && res.Attempts == 2 && res.PriorHttpStatuses.SequenceEqual(new[] { 422 }) &&
                   res.ParallelToolCallsWireSent == null && res.WireMatches == true &&
                   h.Payloads[0].Contains("\"parallel_tool_calls\":false", StringComparison.Ordinal) &&
                   !h.Payloads[1].Contains("parallel_tool_calls", StringComparison.Ordinal),
                "Expected 422 rejection of explicit false to retry omitting parallel_tool_calls with WireMatches=true.");

            // Cached disable persists on next call for the same endpoint.
            var res2 = client.CompleteAsync(profOff, msgs, CancellationToken.None, tools, "auto").GetAwaiter().GetResult();
            Assert(res2.Succeeded && res2.Attempts == 1 && res2.ParallelToolCallsWireSent == null &&
                   !h.Payloads[2].Contains("parallel_tool_calls", StringComparison.Ordinal),
                "Endpoint disable cache must omit parallel_tool_calls on subsequent calls.");

            // Spoofed parallel_tool_calls:true must NEVER match a ParallelToolCalls=false profile.
            var profOn = new LlmEndpointProfile { BaseUrl = profOff.BaseUrl, Model = profOff.Model, MaxOutputTokens = profOff.MaxOutputTokens, ReasoningEffort = profOff.ReasoningEffort, Stream = false, ParallelToolCalls = true, RequireServedModelMatch = true };
            var spoof = new LlmStreamCallResult
            {
                StreamRequested = false, SseChunkCount = 0, RequestedModel = profOff.Model, ServedModel = profOff.Model,
                MaxOutputTokens = profOff.MaxOutputTokens, ReasoningEffort = profOff.ReasoningEffort,
                RequestPayloadJson = OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profOn, msgs, false, tools, "auto", true)
            };
            Assert(!OpenAiStreamingClient.ComputeWireMatches(profOff, msgs, tools, "auto", spoof) &&
                   !PlayerTrial.WireMatch(profOff, msgs, tools, spoof),
                "Spoofed parallel_tool_calls:true must fail ComputeWireMatches and PlayerTrial.WireMatch when profile is false.");
        });

        run("SR31-F15-3: ParseSucceeded=false always emits non-empty ParseError and persists ParallelToolCallsWireSent", () =>
        {
            var d1 = new ParsedTurnDecision { ParseSucceeded = false, ParseError = string.Empty };
            EmpireTurnToolSession.EnsureNonEmptyParseError(d1, new LlmStreamCallResult { ErrorMessage = "Provider HTTP 502" }, complete: true, inputError: null);
            Assert(!d1.ParseSucceeded && d1.ParseError == "Provider HTTP 502", "Must keep ParseSucceeded=false and fill ParseError from ErrorMessage.");

            var d2 = new ParsedTurnDecision { ParseSucceeded = true };
            EmpireTurnToolSession.EnsureNonEmptyParseError(d2, new LlmStreamCallResult(), complete: true, inputError: "Invalid tool call");
            Assert(!d2.ParseSucceeded && d2.ParseError == "Invalid tool call", "Must populate ParseError from inputError.");

            var d3 = new ParsedTurnDecision { ParseSucceeded = true };
            EmpireTurnToolSession.EnsureNonEmptyParseError(d3, new LlmStreamCallResult { FinalTransportStage = "RequestTimeout", HttpStatusCode = 0 }, complete: false, inputError: null);
            Assert(!d3.ParseSucceeded && d3.ParseError.Contains("RequestTimeout", StringComparison.Ordinal), "Must populate ParseError from FinalTransportStage.");

            string tmp = Path.Combine(Path.GetTempPath(), "sr31_f15_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                var rec = new MatchTelemetryRecorder(new ArenaMatchConfig { RunsOutputDirectory = tmp, EmpireCount = 2, PlayerSeats = new[] { 0, 1 } }, "f15");
                var failRes = new LlmStreamCallResult { Succeeded = false, HttpStatusCode = 0, RequestedModel = "m", ParallelToolCallsWireSent = false };
                var audit = rec.RecordLlmCall(1, 1, 1, 0, "E0", "F", 1, "sys", "usr", failRes, new ParsedTurnDecision { ParseSucceeded = false, ParseError = "" }, round: 1, subPhaseIndex: 1, phaseKind: ActionAuditPhaseKind.Interactive);
                Assert(!audit.ParseSucceeded && !string.IsNullOrWhiteSpace(audit.ParseError) && audit.ParallelToolCallsWireSent == false,
                    "MatchTelemetryRecorder must guarantee non-empty ParseError and persist ParallelToolCallsWireSent.");
                using var doc = JsonDocument.Parse(File.ReadLines(Path.Combine(rec.RunDirectory, "llm_calls.jsonl")).First());
                Assert(!doc.RootElement.GetProperty("ParseError").GetString()!.Equals("", StringComparison.Ordinal) &&
                       doc.RootElement.GetProperty("ParallelToolCallsWireSent").GetBoolean() == false,
                    "llm_calls.jsonl did not serialize expected F15 fields.");
            }
            finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true); }
        });

        run("SR31-F15-Hygiene: Touched/new files obey pure LF, zero BOM, zero secrets, and line caps", () =>
        {
            string root = FindRepoRoot(), secret = "sk-" + "st-";
            foreach (var (rel, cap) in new[]
            {
                ("src/HumankindArena.Orchestrator/OpenAiStreamingClient.cs", 960),
                ("src/HumankindArena.Orchestrator/Scenarios/PlayerTrial.cs", 500),
                ("src/HumankindArena.Orchestrator/LlmCallAuditRecord.cs", 960),
                ("src/HumankindArena.Orchestrator/MatchTelemetryRecorder.cs", 955),
                ("src/HumankindArena.Orchestrator/EmpireTurnToolSession.cs", 500),
                ("src/HumankindArena.Orchestrator/EmpireTurnToolSession.Dispatch.cs", 300),
                ("src/HumankindArena.Orchestrator/Tests/SR31FowPurityPatchTests.cs", 250)
            })
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), $"{rel} has UTF-8 BOM.");
                string raw = Encoding.UTF8.GetString(bytes);
                Assert(!raw.Contains('\r') && !raw.Contains(secret, StringComparison.Ordinal), $"{rel} violated LF/secret hygiene.");
                int lines = raw.Split('\n').Length - (raw.EndsWith('\n') ? 1 : 0);
                Assert(lines <= cap, $"{rel} has {lines}L (cap {cap}L).");
            }
        });
    }

    private static HttpResponseMessage OkResp() =>
        new(HttpStatusCode.OK) { Content = new StringContent(OkReply, Encoding.UTF8, "application/json") };

    private sealed class ScriptedHandler(Func<int, HttpResponseMessage> fn) : HttpMessageHandler
    {
        private int _calls;
        internal readonly List<string> Payloads = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Payloads.Add(await request.Content!.ReadAsStringAsync(ct));
            return fn(Interlocked.Increment(ref _calls));
        }
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln"))) return dir.FullName;
        throw new InvalidOperationException($"Could not locate HumankindLLMArena.sln above {AppContext.BaseDirectory}.");
    }

    private static void Assert(bool condition, string message) { if (!condition) throw new InvalidOperationException("ASSERTION FAILED: " + message); }
}
