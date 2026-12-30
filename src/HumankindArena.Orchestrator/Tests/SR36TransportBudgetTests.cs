namespace HumankindArena.Orchestrator;

public static partial class SR36TransportTests
{
    private static (LlmStreamCallResult Result, int Sends) BudgetCall(
        int inputCap, string text = "offline", string mode = "EqualBudgetResearch",
        int window = 1_000_000, int reserve = 65_536, string? usage = Usage, string? init = Init,
        IReadOnlyList<object>? tools = null, bool strict = true)
    {
        var response = Translate(init, usage);
        var handler = new Stub(response.Body, response.Status);
        using var client = new OpenAiStreamingClient(handler);
        var profile = Profile(strict);
        var limits = new EmpireTurnToolSession.SessionBudgetResolution(
            CliHost.PromptBudgetPolicy.Legacy80K, reserve, inputCap, mode);
        var result = client.CompleteBudgetedAsync(profile, new() { new() { Content = text } }, CancellationToken.None,
            tools, "auto", limits, window).GetAwaiter().GetResult();
        return (result, handler.Sends);
    }

    private static void RegisterBudget(Action<string, Action> run)
    {
        RegisterWireFit(run);
        run("SR36-06 over-budget serialized input is rejected before any send", () =>
        {
            var (r, sends) = BudgetCall(570_784, new string('x', 2_231_096));
            Check(sends == 0 && r.Attempts == 0 && r.FinalTransportStage == "BudgetPreflight" &&
                !r.Succeeded && r.HttpStatusCode == 0 && r.WireMatches == false && !r.UsageReported &&
                r.ToolCalls.Count == 0, $"sends={sends} attempts={r.Attempts} stage={r.FinalTransportStage}");
        });
        run("SR36-06 schema, multibyte text, output reserve and mode affect preflight", () =>
        {
            var ok = BudgetCall(5000);
            var schema = BudgetCall(5000, tools: new[] { new { type = "function", function = new
                { name = "inspect", description = new string('A', 20_000) } } });
            var unicode = BudgetCall(5000, new string('城', 10_000));
            var reserve = BudgetCall(5000, window: 65_536, reserve: 1);
            var high = BudgetCall(5000, new string('A', 25_000), mode: "HighContextFullDetail");
            Check(ok.Sends == 1 && ok.Result.Succeeded && high.Sends == 1 && high.Result.Succeeded, "valid controls blocked");
            Check(schema.Sends == 0 && unicode.Sends == 0 && reserve.Sends == 0,
                $"unsafe sends schema={schema.Sends}, unicode={unicode.Sends}, reserve={reserve.Sends}");
        });
        run("SR36-07 postflight uses actual provider prompt count and the match-wide reserve", () =>
        {
            const string peak = """{"input_tokens":706500,"output_tokens":100}""";
            var (r, sends) = BudgetCall(570_784, usage: peak, reserve: 393_216);
            var high = BudgetCall(570_784, usage: peak, reserve: 393_216, mode: "HighContextFullDetail");
            Check(!r.Succeeded && r.WireMatches == false && sends == 1 && r.Attempts == 1 &&
                r.PromptTokens == 706_500 && r.ProviderUsage?.Input == "706500" && r.RawResponseJson.Length == 0 &&
                r.ErrorMessage.Contains("ActualInputCapExceeded"), $"actual cap accepted success={r.Succeeded} error={r.ErrorMessage}");
            Check(high.Result.Succeeded && high.Result.PromptTokens == 706_500 &&
                high.Result.BudgetCheck?.Mode == "HighContextFullDetail", "engineering pressure must stay measurable");
            var context = BudgetCall(700_000, usage: peak, reserve: 393_216);
            Check(!context.Result.Succeeded, "context reserve ignored");
            var reserve = BudgetCall(800_000, usage: peak, reserve: 393_216);
            Check(!reserve.Result.Succeeded && reserve.Result.ErrorMessage.Contains("ActualContextExceeded"),
                "context violation not classified separately");
        });
        run("SR36-07 equal budget requires verified identity and core counts, never invents optional details", () =>
        {
            foreach (string? u in new[] { null, "{}", """{"input_tokens":100}""", """{"output_tokens":50}""" })
            {
                var r = BudgetCall(5000, usage: u).Result;
                Check(!r.Succeeded && !r.UsageReported && r.ErrorMessage.Contains("BudgetUsageUnverified"),
                    "incomplete counts admitted " + u);
            }
            Check(!BudgetCall(5000, init: null, strict: false).Result.Succeeded,
                "relaxed identity bypassed comparison guard");
            var at = BudgetCall(5000, usage: """{"input_tokens":5000,"output_tokens":50}""").Result;
            Check(at.Succeeded && !at.CacheUsageReported && !at.ReasoningUsageReported && at.UsageReported,
                "optional detail omissions should not fabricate values or deny valid primary usage");
            Check(!BudgetCall(5000, usage: Usage.Replace(":42", ":101")).Result.Succeeded,
                "invalid usage entered comparison");
        });
        run("SR36-07 persisted postflight evidence and mode-specific denominators survive JSON round-trip", () =>
        {
            const string peak = """{"input_tokens":706500,"output_tokens":100}""";
            var equal = BudgetCall(570_784, usage: peak, reserve: 393_216).Result;
            var pressure = BudgetCall(570_784, usage: peak, reserve: 393_216, mode: "HighContextFullDetail").Result;
            var denied = BudgetCall(10).Result;
            var manifest = new MatchManifestRecord();
            foreach (var result in new[] { equal, pressure, denied })
            {
                var row = new LlmCallAuditRecord { BudgetCheck = result.BudgetCheck, Succeeded = result.Succeeded,
                    FinalTransportStage = result.FinalTransportStage };
                var persisted = System.Text.Json.JsonSerializer.Serialize(row);
                var restored = System.Text.Json.JsonSerializer.Deserialize<LlmCallAuditRecord>(persisted)!;
                Check(restored.BudgetCheck == result.BudgetCheck, "lost reported amount or reason on JSON read");
                manifest.AccumulateUsage(restored);
            }
            Check(equal.BudgetCheck is { RemainingInput: -135716, RemainingWithReserve: -99716 } &&
                manifest.BudgetOutcomes["EqualBudgetResearch"] is { Candidates: 2, Accepted: 0, BlockedBeforeSend: 1,
                    ActualInputExceeded: 1, ContextWithReserveExceeded: 1 } &&
                manifest.BudgetOutcomes["HighContextFullDetail"] is { Candidates: 1, Accepted: 1,
                    ActualInputExceeded: 1, ContextWithReserveExceeded: 1 }, "mixed budget strata or lost negative remainder");
        });
        run("SR36-07 invalid research config may not silently revert to legacy mode", () =>
        {
            foreach (var config in new[]
            {
                new PromptContextBudgetConfig { EqualBudgetResearchMode = true, ContextWindowTokens = 0 },
                new PromptContextBudgetConfig { EqualBudgetResearchMode = true, ContextWindowTokens = -1 }
            })
            {
                bool denied = false;
                try { EmpireTurnToolSession.ResolveSessionPromptPolicy(config, null, Profile()); }
                catch (InvalidDataException) { denied = true; }
                Check(denied, "equal comparison silently lost its input cap");
            }
        });
    }
}
