using System.Net;
using System.Text;
using System.Text.Json;
using HumankindArena.Orchestrator.Llm;

namespace HumankindArena.Orchestrator;

// Every response is synthesized in-process. No executable, API key or network is involved.
public static partial class SR36TransportTests
{
    // Positive local stubs exercise the real stdin writer against a private memory stream.
    private static void WriteFixtureInput(HttpRequestMessage request,CancellationToken ct)
    {
        var raw=request.Content!.ReadAsStringAsync(ct).GetAwaiter().GetResult();
        if(!AgyCliProtocol.TryParseOpenAiRequest(raw,out var parsed,out _))
            throw new InvalidDataException("Offline AGY request could not be parsed.");
        var prompt=AgyCliProtocol.RenderPrompt(parsed);
        var schema=AgyCliProtocol.BuildJsonSchemaJson(parsed.ActiveToolNames,parsed.ParallelToolCalls);
        using var sink=new MemoryStream();
        var writer=new StreamWriter(sink,new UTF8Encoding(false,true));
        var line=AgyCliProtocol.BuildStdinNdjsonLine(prompt);
        if(!AgyCliChatHandler.WriteAndCloseStdinAsync(writer,line,ct).GetAwaiter().GetResult())
            throw new IOException("Offline input writer did not finish.");
        var delivered=Encoding.UTF8.GetString(sink.ToArray());
        if(delivered!=line)throw new IOException("Offline input differed from the source.");
        request.Options.Set(AgyWriteReceipt.Option,AgyWriteReceipt.Capture(raw,prompt,delivered,schema));
    }

    internal const string Model = "gemini-helium-xhigh";
    private const string Init = """{"event":"init","init":{"model":"gemini-helium-xhigh"}}""";
    private const string Usage = """{"input_tokens":100,"output_tokens":50,"cache_read_tokens":42,"thinking_tokens":10}""";

    private sealed class Stub(string body, int status) : HttpMessageHandler
    {
        public int Sends { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Sends++;
            if(status>=200 && status<300)WriteFixtureInput(request,ct);
            return Task.FromResult(new HttpResponseMessage((HttpStatusCode)status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
        }
    }

    private static LlmEndpointProfile Profile(bool strict = true) => new()
    {
        ProviderName = "agy-cli", BaseUrl = "https://agy-cli.local/v1", Model = Model,
        RequireServedModelMatch = strict, MaxRetries = 1, MaxOutputTokens = 65_536, Stream = false
    };

    private static string Result(string? usage = Usage) =>
        """{"event":"result","result":{"status":"SUCCESS","structured_output":{"assistant_message":"ok","tool_calls":[]}"""
        + (usage == null ? "" : ",\"usage\":" + usage) + "}}";

    private static (int Status, string Body) Translate(string? init = Init, string? usage = Usage, bool tool = false)
    {
        var state = new AgyStreamOutcome();
        if (init != null) AgyCliProtocol.ApplyStreamJsonLine(init, state, 1);
        if (tool) AgyCliProtocol.ApplyStreamJsonLine("""{"event":"step_update","step_update":{"step_type":"tool"}}""", state, 2);
        AgyCliProtocol.ApplyStreamJsonLine(Result(usage), state, 3);
        var req = new ParsedAgyRequest { Model = Model, MaxTokens = 65_536 };
        AgyCliProtocol.ValidateAndBuildOpenAiResponse(req, state, out int status, out string body);
        return (status, body);
    }

    private static LlmStreamCallResult Call(string? init = Init, string? usage = Usage, bool strict = true, bool tool = false)
    {
        var wire = Translate(init, usage, tool);
        using var client = new OpenAiStreamingClient(new Stub(wire.Body, wire.Status));
        return client.CompleteAsync(Profile(strict), new() { new() { Content = "offline" } }, CancellationToken.None)
            .GetAwaiter().GetResult();
    }

    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    public static void Register(Action<string, Action> run)
    {
        RegisterBudget(run);
        run("SR36-01 normal, wrong_model, unexpected_tool", () =>
        {
            var ok = Call();
            Check(ok.Succeeded && ok.WireMatches == true && ok.ServedModel == Model && ok.StreamRequested == false &&
                ok.SseChunkCount == 0 && ok.CachedTokens == 42, "normal strict control");
            var wrong = Call(Init.Replace(Model, "different-model"));
            Check(!wrong.Succeeded && wrong.WireMatches == false && wrong.ServedModel == "different-model", "wrong model accepted");
            var tool = Call(tool: true);
            Check(!tool.Succeeded && tool.HttpStatusCode == 502 && tool.ToolCalls.Count == 0, "unexpected tool accepted");
        });
        foreach (var (label, init) in new[] { ("missing_init", (string?)null), ("missing_model", """{"event":"init","init":{}}"""),
            ("blank_model", Init.Replace(Model, "  ")), ("bad_type", """{"event":"init","init":{"model":1}}""") })
            run("SR36-01 " + label, () =>
            {
                var r = Call(init);
                Check(!r.Succeeded && r.ServedModel == "" && r.WireMatches == false &&
                    r.ErrorMessage.Contains("ServedModelMismatch") && r.RawResponseJson == "" && r.Content == "",
                    $"unexpected strict result succeeded={r.Succeeded}, served={r.ServedModel}, wire={r.WireMatches}");
                var loose = Call(init, strict: false);
                Check(loose.Succeeded && loose.ServedModel == "" && loose.WireMatches == false &&
                    MatchTelemetryRecorder.ComputeAuditWireMatches(loose, Profile(false)) == false,
                    "relaxed diagnostics must not attest missing identity");
            });
        run("SR36-02 missing_usage remains absent on wire and null in audit", () =>
        {
            using var doc = JsonDocument.Parse(Translate(usage: null).Body);
            Check(!doc.RootElement.TryGetProperty("usage", out _), "absent provider usage synthesized on wire");
            var r = Call(usage: null);
            Check(!r.UsageReported && !r.ReasoningUsageReported && !r.CacheUsageReported, "invented report flags");
            var path = Path.Combine(Path.GetTempPath(), "sr36-usage-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            try
            {
                var recorder = new MatchTelemetryRecorder(new ArenaMatchConfig { RunsOutputDirectory = path }, "sr36");
                recorder.RecordLlmCall(1, 1, 1, 0, "E0", "F", 1, "sys", "usr", r, new ParsedTurnDecision());
                using var row = JsonDocument.Parse(File.ReadAllText(Path.Combine(recorder.RunDirectory, "llm_calls.jsonl")));
                foreach (string name in new[] { "PromptTokens", "CompletionTokens", "TotalTokens", "CachedTokens", "ReasoningTokens" })
                    Check(row.RootElement.GetProperty(name).ValueKind == JsonValueKind.Null, name + " was stored as zero");
            }
            finally { Directory.Delete(path, true); }
        });
        run("SR36-02 all 16 provider usage field subsets including explicit zeros", () =>
        {
            for (int mask = 0; mask < 16; mask++)
            {
                string[] names = { "input_tokens", "output_tokens", "cache_read_tokens", "thinking_tokens" };
                var data = names.Where((_, i) => (mask & (1 << i)) != 0).ToDictionary(k => k, k => 0);
                string usage = JsonSerializer.Serialize(data);
                var r = Call(usage: usage);
                Check(r.UsageReported == ((mask & 3) == 3) && r.CacheUsageReported == ((mask & 4) != 0) &&
                    r.ReasoningUsageReported == ((mask & 8) != 0), "bad report flags for subset " + mask);
                using var doc = JsonDocument.Parse(Translate(usage: usage).Body);
                if (mask == 0) continue;
                var wire = doc.RootElement.GetProperty("usage");
                Check(wire.TryGetProperty("prompt_tokens", out _) == ((mask & 1) != 0) &&
                    wire.TryGetProperty("completion_tokens", out _) == ((mask & 2) != 0) &&
                    wire.TryGetProperty("total_tokens", out _) == ((mask & 3) == 3), "bad core fields for subset " + mask);
            }
        });
        run("SR36-03 bad_cache and thinking over output retain raw counts without clamping", () =>
        {
            var r = Call(usage: Usage.Replace(":42", ":101").Replace("thinking_tokens\":10", "thinking_tokens\":51"));
            Check(!r.CacheUsageReported && !r.ReasoningUsageReported && r.UsageReported,
                $"inconsistent detail accepted cache={r.CachedTokens} thinking={r.ReasoningTokens}");
            var evidence = JsonSerializer.SerializeToElement(r).GetProperty("ProviderUsage");
            Check(evidence.GetProperty("Cache").GetString() == "101" && evidence.GetProperty("Thinking").GetString() == "51" &&
                evidence.GetProperty("Issues").GetArrayLength() == 2, "lost raw count or anomaly flag");
            var boundary = Call(usage: Usage.Replace(":42", ":100"));
            Check(boundary.CacheUsageReported && boundary.CachedTokens == 100, "cache equality is legal");
        });
        run("SR36-03 malformed counts cannot leak text or become valid detail", () =>
        {
            var r = Call(usage: """{"input_tokens":-2,"output_tokens":2147483648,"cache_read_tokens":1.25,"thinking_tokens":"never-copy","ignored":"never-copy"}""");
            string safe = JsonSerializer.Serialize(r);
            Check(!r.UsageReported && !r.CacheUsageReported && !r.ReasoningUsageReported &&
                !safe.Contains("never-copy") && safe.Contains("2147483648") && safe.Contains("1.25") &&
                safe.Contains("InvalidThinking"), "lost numeric evidence or copied unsafe field");
        });
        run("SR36-03 contradictory duplicate events and count keys fail closed", () =>
        {
            foreach (var ev in new[] { Init, Result(), Result("""{"input_tokens":1,"input_tokens":2}""") })
            {
                var state = new AgyStreamOutcome();
                AgyCliProtocol.ApplyStreamJsonLine(Init, state, 1);
                if (ev == Result()) AgyCliProtocol.ApplyStreamJsonLine(Result(), state, 2);
                bool rejected = false;
                try { AgyCliProtocol.ApplyStreamJsonLine(ev, state, 3); }
                catch (JsonException) { rejected = true; }
                Check(rejected, "duplicate event or key accepted");
            }
        });
        run("SR36-04 excess rejects after generation while retaining provider numbers", () =>
        {
            foreach (string n in new[] { "65537", "70000", "2147483648" })
            {
                var r = Call(usage: Usage.Replace(":50", ":" + n));
                Check(!r.Succeeded && r.ErrorMessage.Contains("OutputCapExceeded") && r.WireMatches == false &&
                    r.Content.Length == 0 && r.RawResponseJson.Length == 0 && r.ToolCalls.Count == 0 && r.Attempts == 1 &&
                    r.ProviderUsage?.Output == n && JsonSerializer.SerializeToElement(r).GetProperty("OutputCapExceeded").GetBoolean(),
                    $"output={n} success={r.Succeeded} wire={r.WireMatches} error={r.ErrorMessage}");
            }
        });
        run("SR36-04 output at limit and no reported output remain distinguishable", () =>
        {
            var boundary = Call(usage: Usage.Replace(":50", ":65536"));
            var absent = Call(usage: """{"input_tokens":100}""");
            Check(boundary.Succeeded && boundary.CompletionTokens == 65_536 &&
                !JsonSerializer.SerializeToElement(boundary).GetProperty("OutputCapExceeded").GetBoolean() &&
                JsonSerializer.SerializeToElement(absent).GetProperty("OutputCapExceeded").ValueKind == JsonValueKind.Null,
                "boundary and absent output cannot be treated as identical");
        });
        run("SR36-04 direct relay response over cap drops executable tool calls and is never replayed", () =>
        {
            var profile = Profile();
            profile.ProviderName = "mock";
            profile.BaseUrl = "https://offline.invalid/v1";
            profile.MaxRetries = 3;
            var stub = new Stub("""{"model":"gemini-helium-xhigh","usage":{"completion_tokens":70000},"choices":[{"finish_reason":"tool_calls","message":{"tool_calls":[{"id":"a","function":{"name":"end_turn","arguments":"{}"}}]}}]}""", 200);
            using var client = new OpenAiStreamingClient(stub);
            var r = client.CompleteAsync(profile, new(), CancellationToken.None).GetAwaiter().GetResult();
            Check(!r.Succeeded && r.CompletionTokens == 70_000 && r.ToolCalls.Count == 0 && stub.Sends == 1,
                "over-cap tool result authorized or replayed");
        });
        run("SR36-05 double-zero needs both details, complete usage and a valid denominator", () =>
        {
            var t = new LlmCallBudgetTelemetry(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, BudgetMode: "EqualBudgetResearch");
            foreach (int mask in Enumerable.Range(0, 8))
            {
                var rec = new LlmCallAuditRecord
                {
                    Round = 2, Succeeded = true, UsageReported = (mask & 1) != 0,
                    CacheUsageReported = (mask & 2) != 0, ReasoningUsageReported = (mask & 4) != 0,
                    CachedTokens = 0, ReasoningTokens = 0, PromptTokens = 10, CompletionTokens = 2
                };
                LlmCallAuditRecord.ApplyBudgetTelemetry(rec, t);
                Check(rec.UpstreamBothZeroAnomaly == (mask == 7 ? true : (bool?)null), "unreported detail counted mask=" + mask);
            }
        });
        run("SR36-05 manifest separates missing, partial, invalid and explicitly reported usage", () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "sr36-stats-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var rec = new MatchTelemetryRecorder(new ArenaMatchConfig { RunsOutputDirectory = root }, "sr36");
                var t = new LlmCallBudgetTelemetry(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, BudgetMode: "EqualBudgetResearch");
                string[] details = { "", ",\"cache_read_tokens\":0", ",\"thinking_tokens\":0",
                    ",\"cache_read_tokens\":0,\"thinking_tokens\":0", ",\"cache_read_tokens\":5,\"thinking_tokens\":0",
                    ",\"cache_read_tokens\":101" };
                int i = 0;
                foreach (string detail in details)
                    rec.RecordLlmCall(1, 1, ++i, 0, "E0", "F", 1, "sys", "usr",
                        Call(usage: "{\"input_tokens\":100,\"output_tokens\":10" + detail + "}"), new ParsedTurnDecision(),
                        round: 2, budgetTelemetry: t);
                using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(rec.RunDirectory, "match_manifest.json")));
                var stats = doc.RootElement.GetProperty("UsageDetails");
                foreach (var name in new[] { "NoDetails", "CacheOnly", "ReasoningOnly", "Invalid", "BothZero" })
                    Check(stats.GetProperty(name).GetInt32() == 1, "wrong group count " + name);
                Check(stats.GetProperty("Eligible").GetInt32() == 2, "missing details entered denominator");
            }
            finally { Directory.Delete(root, true); }
        });
    }
}
