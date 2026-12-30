using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Orchestrator.Llm;

namespace HumankindArena.Orchestrator;

public static partial class SR36TransportTests
{
    private static readonly object[] WireTools = { new { type = "function", function = new
        { name = "view_panel", description = "read only", parameters = new { type = "object" } } } };

    private static List<LlmChatMessage> WireHistory()
    {
        List<LlmChatMessage> messages = new()
        {
            new() { Role = "system", Content = "synthetic system" },
            new() { Role = "user", Content = "synthetic initial prompt" }
        };
        void Frame(params (string Name, string Text)[] outputs)
        {
            var calls = outputs.Select((o, i) => new LlmToolCall
                { Name = o.Name, Id = $"id_{messages.Count}_{i}", ArgumentsJson = """{"panel":"cities"}""" }).ToList();
            messages.Add(new() { Role = "assistant", Content = "keep", ReasoningContent = "keep intact", ToolCalls = calls });
            for (int i = 0; i < outputs.Length; ++i)
                messages.Add(new() { Role = "tool", Name = calls[i].Name, ToolCallId = calls[i].Id, Content = outputs[i].Text });
        }
        Frame(("queue_build", new string('r', 20_000)), ("view_panel", "ERROR [BadPanel] " + new string('e', 12_000)));
        // Match the earlier 72,000 serialized bytes under actual three-byte UTF-8.
        // The 12,000-character case now fits intact and has its own regression below.
        Frame(("view_panel", "Header\n" + new string('城', 24_000)), ("map_city", new string('m', 10_000)));
        Frame(("view_panel", new string('v', 12_000)), ("view_panel", "short"), ("view_panel", "short"),
            ("view_panel", "short"), ("view_panel", "latest [RoundCapNotice: final]"));
        messages.Add(new() { Role = "user", Content = "latest round instructions" });
        return messages;
    }

    private static (LlmStreamCallResult Result, int Sends) FitWire(List<LlmChatMessage> messages,
        int cap = 40_000, int window = 1_000_000, string mode = "EqualBudgetResearch",
        string? usage = Usage, PromptBudgetPolicy? policy = null)
    {
        var response = Translate(Init, usage);
        var handler = new Stub(response.Body, response.Status);
        using var client = new OpenAiStreamingClient(handler);
        var limits = new EmpireTurnToolSession.SessionBudgetResolution(
            policy ?? PromptBudgetPolicy.Legacy80K, 65_536, cap, mode);
        var result = client.CompleteBudgetedAsync(Profile(), messages, CancellationToken.None,
            WireTools, "auto", limits, window).GetAwaiter().GetResult();
        return (result, handler.Sends);
    }

    private sealed class ParallelRefusal : HttpMessageHandler
    {
        internal int Sends;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            bool first = ++Sends == 1;
            if(!first)WriteFixtureInput(request,token);
            return Task.FromResult(new HttpResponseMessage(first ? System.Net.HttpStatusCode.BadRequest : System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(first ? "parallel_tool_calls unsupported" :
                    """{"model":"gemini-helium-xhigh","choices":[{"finish_reason":"stop","message":{"role":"assistant","content":"ok"}}],"usage":{"prompt_tokens":100,"completion_tokens":20,"total_tokens":120}}""",
                    System.Text.Encoding.UTF8, "application/json")
            });
        }
    }

    private static void RegisterWireFit(Action<string, Action> run)
    {
        run("SR37-19 short Unicode history must fit intact without compacting an earlier panel", () =>
        {
            var m=WireHistory();m[6].Content="Header\n"+new string('城',12_000);
            string before=JsonSerializer.Serialize(m);
            var (r,sends)=FitWire(m);
            Check(sends==1 && r.Succeeded && r.WireMatches==true &&
                r.BudgetCheck is {WireCompaction:null,EstimatedInputTokens:<=40000,CandidateUtf8Bytes:<=100000} &&
                before==JsonSerializer.Serialize(m),"A fitting UTF-8 history lost information.");
        });
        run("SR36-wire only the first eligible read-only output changes, actual payload and AGY schema rechecked", () =>
        {
            var m = WireHistory();
            var expected = WireHistory();
            var (r, sends) = FitWire(m);
            Check(sends == 1 && r.Succeeded && r.WireMatches == true && r.StreamRequested == false,
                $"fit failed stage={r.FinalTransportStage} sends={sends}");
            Check(m[6].Content!.StartsWith("[Compacted earlier read-only output from Round 2: view_panel("), "missing re-call marker");
            expected[6].Content = m[6].Content;
            Check(JsonSerializer.Serialize(m) == JsonSerializer.Serialize(expected), "protected message or extra panel changed");
            string exact = OpenAiStreamingClient.BuildChatCompletionsPayloadJson(Profile(), expected, false, WireTools, "auto", true);
            var projected = RequestBudgetCheck.Measure(new(PromptBudgetPolicy.Legacy80K, 65_536, 40_000, "EqualBudgetResearch"),
                1_000_000, Profile(), exact);
            Check(r.RequestPayloadJson == exact && r.BudgetCheck?.CandidateUtf8Bytes == projected!.CandidateUtf8Bytes &&
                r.BudgetCheck?.AgyPromptAndSchemaBytes == projected!.AgyPromptAndSchemaBytes &&
                r.BudgetCheck?.EstimatedInputTokens == projected!.EstimatedInputTokens &&
                r.BudgetCheck is { PreflightViolation: null, InputLimit: 40000, OutputReserve: 65536, ActualInput: 100 },
                "candidate charges or tool schema drifted");
        });
        run("SR36-wire reserve-only overflow recovers but missing and over-limit usage still fail", () =>
        {
            var good = FitWire(WireHistory(), cap: 90_000, window: 65_536 + 40_000);
            var over = FitWire(WireHistory(), usage: """{"input_tokens":40001,"output_tokens":20}""");
            var missing = FitWire(WireHistory(), usage: null);
            Check(good is { Sends: 1, Result.Succeeded: true } && good.Result.BudgetCheck!.EstimatedInputTokens <= 40_000,
                "context pressure ignored");
            Check(over.Sends == 1 && !over.Result.Succeeded && over.Result.BudgetCheck?.PostflightViolation == "ActualInputCapExceeded" &&
                missing.Sends == 1 && !missing.Result.Succeeded && missing.Result.BudgetCheck?.PostflightViolation == "BudgetUsageUnverified",
                "lost postflight gate");
        });
        run("SR36-wire failed fit preserves full history, ambiguous pairs, receipts, latest batch and policy tail", () =>
        {
            foreach (string kind in new[] { "too-small", "duplicate", "mismatch", "newest-frame", "high-capacity-tail", "invalid-cap" })
            {
                var m = WireHistory();
                if (kind == "duplicate") m[2].ToolCalls![0].Id = m[6].ToolCallId!;
                if (kind == "mismatch") m[6].Name = "queue_build";
                if (kind == "newest-frame") { m[6].Content = "short"; m[7].Content = "short"; }
                int limit = kind switch { "too-small" => 100, "invalid-cap" => 0, "newest-frame" => 15_000, _ => 40_000 };
                var before = JsonSerializer.Serialize(m);
                var (r, sends) = FitWire(m, limit, policy: kind == "high-capacity-tail" ? PromptBudgetPolicy.HighCapacity1M70 : null);
                Check(sends == 0 && r.Attempts == 0 && !r.Succeeded && r.FinalTransportStage == "BudgetPreflight" &&
                    r.RequestPayloadJson == "" && r.WireMatches == false && JsonSerializer.Serialize(m) == before, "unsafe fit " + kind);
            }
        });
        run("SR36-wire separate raw, retention and discarded-proposal counters survive round trip", () =>
        {
            var m = WireHistory();
            var prior = Tools.ContinuationPromptBudget.MeasureIntact(m);
            prior = prior with { RawChars = prior.RawChars + 229, CompactedEntries = 2 };
            var retention = ToolOutputContinuationCompactor.MeasureRetention(m);
            var before = retention;
            m[^1].Content += " closing reminder";
            int raw = ToolOutputContinuationCompactor.MeasureContinuationChars(m) + 229;
            var (fit, _) = FitWire(m);
            var check = JsonSerializer.Deserialize<RequestBudgetCheck>(JsonSerializer.Serialize(fit.BudgetCheck));
            Check(check == fit.BudgetCheck && check?.WireCompaction is
                { Applied: true, Entries: 1, BeforeEstimate: > 40_000, RetestedEstimate: <= 40_000, RetestedViolation: null },
                "lost before and final trial evidence");
            ToolOutputContinuationCompactor.UpdateWireMetrics(m, check, ref prior, ref retention);
            Check(prior.RawChars == raw && prior.SavedChars == 229 + check!.WireCompaction!.SavedChars &&
                prior.Chars == ToolOutputContinuationCompactor.MeasureContinuationChars(m) && prior.CompactedEntries == 3 &&
                retention.PostVerbatimToolOutputCount == before.PostVerbatimToolOutputCount - 1 &&
                retention.PreToolOutputCount == before.PreToolOutputCount, "double count or wrong final retention");
            var denied = FitWire(WireHistory(), 100).Result;
            Check(denied.BudgetCheck?.WireCompaction is { Applied: false, RetestedViolation: "EstimatedInputCapExceeded" } &&
                denied.BudgetCheck.CandidateUtf8Bytes == denied.BudgetCheck.WireCompaction.BeforeWireBytes, "discarded trial counted as sent");
            var intact = prior;
            ToolOutputContinuationCompactor.UpdateWireMetrics(m, denied.BudgetCheck, ref prior, ref retention);
            Check(prior == intact, "failed trial counted in committed savings");
        });
        run("SR36-wire AGY wrapper alone can veto an apparently fitting payload", () =>
        {
            List<LlmChatMessage> Minimal()
            {
                var list = WireHistory();
                list.RemoveRange(2, 3);
                list[2].ToolCalls!.RemoveAt(1);
                list.RemoveAt(4);
                list[4].ToolCalls!.RemoveAt(0);
                list.RemoveAt(5);
                list[3].Content = "Panel\n" + new string('a', 12_000);
                return list;
            }
            var m = Minimal();
            var expected = Minimal();
            expected[3].Content = ToolOutputContinuationCompactor.BuildReadOnlyCompactedStub(1, "view_panel",
                m[2].ToolCalls![0].ArgumentsJson, m[3].Content!);
            string json = OpenAiStreamingClient.BuildChatCompletionsPayloadJson(Profile(), expected, false, WireTools, "auto", true);
            int cap = (int)Math.Ceiling(System.Text.Encoding.UTF8.GetByteCount(json) / 2.5);
            var before = JsonSerializer.Serialize(m);
            var (r, sends) = FitWire(m, cap);
            Check(sends == 0 && !r.Succeeded && r.BudgetCheck?.WireCompaction is { Applied: false } audit &&
                audit.RetestedWireBytes <= cap * 2.5 && audit.RetestedAgyBytes > cap * 2.5 &&
                JsonSerializer.Serialize(m) == before, $"wrapper sends={sends}, wire={r.BudgetCheck?.WireCompaction?.RetestedWireBytes}, agy={r.BudgetCheck?.WireCompaction?.RetestedAgyBytes}, cap={cap*2.5}");
        });
        run("SR36-wire actual 320K policy, 800K byte fence and parallel field retry preserve audit", () =>
        {
            var m = WireHistory();
            m[5].ReasoningContent = new string('r', 705_000);
            for (int i = 0; i < 25; i++)
            {
                var call = new LlmToolCall { Name = "view_panel", Id = $"more_{i}" };
                m.Add(new() { Role = "assistant", ToolCalls = new() { call } });
                m.Add(new() { Role = "tool", Name = call.Name, ToolCallId = call.Id, Content = "short" });
            }
            m[^1].Content += " Manual input for E0 at T147 F150.";
            var original = m.ToArray();
            var profile = new LlmEndpointProfile { BaseUrl = $"https://wire-{Guid.NewGuid():N}.invalid/v1", Model = Model,
                RequireServedModelMatch = true, MaxRetries = 1, MaxOutputTokens = 65_536 };
            var limits = new EmpireTurnToolSession.SessionBudgetResolution(
                PromptBudgetPolicy.FromExplicitEffectiveInputTokens(320_000), 65_536, 320_000, "EqualBudgetResearch");
            var handler = new ParallelRefusal();
            using var client = new OpenAiStreamingClient(handler);
            var r = client.CompleteBudgetedAsync(profile, m, CancellationToken.None, WireTools, "auto", limits, 1_000_000)
                .GetAwaiter().GetResult();
            Check(handler.Sends == 2 && r.Succeeded && r.Attempts == 2 && r.WireMatches == true &&
                r.ParallelToolCallsWireSent == null && r.BudgetCheck is
                { CandidateUtf8Bytes: <= 800_000, AgyPromptAndSchemaBytes: null, InputLimit: 320_000,
                    WireCompaction: { BeforeWireBytes: > 800_000, Applied: true, Entries: 1 } },
                "wire retry lost fit, budget or proof: " + r.FinalTransportStage);
            Check(m.Where((msg,i) => i != 6 && msg != original[i]).Count() == 0 &&
                m[5].ReasoningContent!.Length == 705_000 && m[^1].Content!.EndsWith("F150."), "assistant or frame changed");
        });
        run("SR36-wire no changes within budget or outside enforced mode", () =>
        {
            foreach (string mode in new[] { "HighContextFullDetail", "Legacy80K", "EqualBudgetResearch" })
            {
                var m = WireHistory();
                var before = JsonSerializer.Serialize(m);
                var (r, sends) = FitWire(m, mode == "EqualBudgetResearch" ? 120_000 : 10, mode: mode);
                Check(r.Succeeded && sends == 1 && before == JsonSerializer.Serialize(m), "unnecessary change " + mode);
            }
        });
    }
}
