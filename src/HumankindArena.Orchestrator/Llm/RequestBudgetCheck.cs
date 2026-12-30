using System.Text;
using HumankindArena.Orchestrator.Llm;

namespace HumankindArena.Orchestrator;

// This is a local estimate on the final candidate payload, never a provider token count.
// Include the AGY wrapper and schema since these are added AFTER OpenAI serialization.
public sealed record RequestBudgetCheck(string Mode, int? InputLimit, int OutputReserve, int? ContextWindow,
    int CandidateUtf8Bytes, long? AgyPromptAndSchemaBytes, long EstimatedInputTokens, string? PreflightViolation)
{
    // UTF-8 application/json exclusively. Escaping every quote as six ASCII bytes
    // multiplies structured tool results and reasoning in a long continuation.
    // Never reuse these options for HTML, script, Markdown or log rendering.
    internal static readonly System.Text.Json.JsonSerializerOptions Utf8Wire = new() {
        WriteIndented=false, Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    public bool Enforced => Mode == "EqualBudgetResearch";
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? CodexInputBytes {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? CodexInputCharacters {get;init;}
    public string Estimator => CodexInputBytes.HasValue?"CodexInputAndContractUtf8BytesDiv2.5":"MaxWireOrAgyUtf8BytesDiv2.5";

    internal static RequestBudgetCheck? Measure(
        EmpireTurnToolSession.SessionBudgetResolution? policy, int? window,
        LlmEndpointProfile profile, string json)
    {
        if (policy is not { } limits || limits.BudgetMode is not ("EqualBudgetResearch" or "HighContextFullDetail"))
            return null;
        int wireBytes = Encoding.UTF8.GetByteCount(json);
        long? agyBytes = null;
        if (profile.IsAgyCli())
        {
            if (!AgyCliProtocol.TryParseOpenAiRequest(json, out var parsed, out _))
                return new(limits.BudgetMode, limits.EffectiveInputBudgetTokens, limits.EffectiveOutputReserveTokens,
                    window, wireBytes, null, 0, "AgyRequestInvalid");
            var prompt = AgyCliProtocol.RenderPrompt(parsed);
            var schema = AgyCliProtocol.BuildJsonSchemaJson(parsed.ActiveToolNames, parsed.ParallelToolCalls);
            agyBytes = (long)Encoding.UTF8.GetByteCount(prompt) + Encoding.UTF8.GetByteCount(schema);
        }
        long? codexBytes=null;
        if(profile.IsCodexCli()){
            if(window is int requested)window=Math.Min(requested,CodexSeat.EffectiveWindow);
            if(!CodexSeat.TryContract(json,out var request))
                return new(limits.BudgetMode,limits.EffectiveInputBudgetTokens,limits.EffectiveOutputReserveTokens,
                    window,wireBytes,null,0,"CodexRequestInvalid");
            codexBytes=CodexSeat.InputBytes(json,request!);
        }
        long chargeBytes = agyBytes > wireBytes ? agyBytes.Value : wireBytes;
        if(codexBytes is long localBytes)chargeBytes=Math.Max(chargeBytes,localBytes);
        long estimate = (long)Math.Ceiling(chargeBytes / PromptContextBudgetConfig.ConservativeCharsPerToken);
        int reserve = Math.Max(limits.EffectiveOutputReserveTokens, profile.MaxOutputTokens);
        int? cap = limits.EffectiveInputBudgetTokens;
        string? reason = cap is null or <= 0 || window is null or <= 0 || reserve <= 0 || profile.MaxOutputTokens <= 0
            ? "InvalidBudget"
            : codexBytes.HasValue && json.Length>CodexSeat.InputCharacterLimit ? "CodexInputTooLong"
            : estimate > cap.Value ? "EstimatedInputCapExceeded"
            : estimate + reserve > window.Value ? "EstimatedContextExceeded"
            : null;
        return new(limits.BudgetMode, cap, reserve, window, wireBytes, agyBytes, estimate, reason){CodexInputBytes=codexBytes,CodexInputCharacters=codexBytes.HasValue?json.Length:null};
    }

    public WireCompactionAudit? WireCompaction { get; init; }

    // Select only the oldest prefix needed to cover the deficit. The local byte
    // deltas are a planning aid. Only a complete second serialization can pass.
    internal RequestBudgetCheck FitOlderTools(
        EmpireTurnToolSession.SessionBudgetResolution limits, LlmEndpointProfile profile,
        List<LlmChatMessage> messages, Func<List<LlmChatMessage>, (string Json, int ToolSchemaChars)> build,
        ref (string Json, int ToolSchemaChars) payload)
    {
        if (!Enforced || PreflightViolation is not ("EstimatedInputCapExceeded" or "EstimatedContextExceeded" or "CodexInputTooLong")
            || InputLimit is not int cap || ContextWindow is not int window || window <= OutputReserve) return this;

        static int JsonBytes(string value) =>
            System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(value, OpenAiStreamingClient.CompactJsonOptions).Length;
        long maxBytes = (long)Math.Floor(Math.Min(cap, window - OutputReserve) * PromptContextBudgetConfig.ConservativeCharsPerToken);
        long wire = CodexInputBytes ?? CandidateUtf8Bytes;
        long? chars=CodexInputCharacters;
        long? agy = AgyPromptAndSchemaBytes;
        int entries = 0, saved = 0;
        var copy = new List<LlmChatMessage>(messages);
        foreach (var (index, stub) in ToolOutputContinuationCompactor.OlderReadOnlyCandidates(messages, limits.Policy))
        {
            var msg = messages[index];
            string original = msg.Content!;
            int wireDelta = JsonBytes(original) - JsonBytes(stub);
            int agyDelta = Encoding.UTF8.GetByteCount(original) - Encoding.UTF8.GetByteCount(stub);
            if (wireDelta <= 0 || (AgyPromptAndSchemaBytes.HasValue && agyDelta <= 0)) continue;
            copy[index] = new LlmChatMessage
            {
                Role = msg.Role, Name = msg.Name, Content = stub, ToolCallId = msg.ToolCallId,
                ToolCalls = msg.ToolCalls, ReasoningContent = msg.ReasoningContent
            };
            entries++;
            saved += original.Length - stub.Length;
            wire -= wireDelta;
            if(CodexInputCharacters.HasValue){
                chars-=System.Text.Json.JsonSerializer.Serialize(original,Utf8Wire).Length-
                    System.Text.Json.JsonSerializer.Serialize(stub,Utf8Wire).Length;
            }
            if (agy.HasValue) agy -= agyDelta;
            if ((chars is null or <=CodexSeat.InputCharacterLimit) && wire <= maxBytes && (!agy.HasValue || agy.Value <= maxBytes)) break;
        }
        if (entries == 0) return this;

        var rebuilt = build(copy);
        var retest = Measure(limits, window, profile, rebuilt.Json)!;
        bool fits = retest.PreflightViolation == null && rebuilt.ToolSchemaChars == payload.ToolSchemaChars;
        var audit = new WireCompactionAudit(CandidateUtf8Bytes, AgyPromptAndSchemaBytes, EstimatedInputTokens,
            PreflightViolation, entries, saved, retest.CandidateUtf8Bytes, retest.AgyPromptAndSchemaBytes,
            retest.EstimatedInputTokens, retest.PreflightViolation, fits);
        if (!fits) return this with { WireCompaction = audit };

        // Commit only the qualified candidate. The same message list is used to
        // verify the actual wire, including a parallel-tool field retry.
        for (int i = 2; i < copy.Count; i++) messages[i] = copy[i];
        payload = rebuilt;
        return retest with { WireCompaction = audit };
    }

    public int? ActualInput { get; init; }
    public long? RemainingInput => (long?)InputLimit - ActualInput;
    public long? RemainingWithReserve => (long?)ContextWindow - OutputReserve - ActualInput;
    public long? InputEstimateError => ActualInput - EstimatedInputTokens;
    public string? PostflightViolation { get; init; }

    public RequestBudgetCheck WithReportedUsage(int? actualInput, bool complete, bool invalid)
    {
        string? violation = actualInput > InputLimit ? "ActualInputCapExceeded"
            : actualInput + (long)OutputReserve > ContextWindow ? "ActualContextExceeded"
            : !complete || actualInput == null ? "BudgetUsageUnverified"
            : invalid ? "BudgetUsageInconsistent" : null;
        return this with { ActualInput = actualInput, PostflightViolation = violation };
    }

    internal string? CheckResponse(LlmStreamCallResult result)
    {
        var checkedBudget = WithReportedUsage(result.HasPrompt ? result.PromptTokens : null,
            result.UsageReported, result.ProviderUsage?.Issues.Length > 0);
        result.BudgetCheck = checkedBudget;
        return Enforced ? checkedBudget.PostflightViolation : null;
    }

    internal bool BlockBeforeSend(LlmStreamCallResult result)
    {
        result.BudgetCheck = this;
        if (!Enforced || PreflightViolation == null) return false;
        result.FinalTransportStage = "BudgetPreflight";
        result.ErrorMessage = PreflightViolation;
        result.Attempts--;
        result.RequestPayloadJson = string.Empty;
        result.WireMatches = false;
        result.ParallelToolCallsWireSent = null;
        return true;
    }
}

// Nested in BudgetCheck. Only counters and reason codes, never message content.
// Entries and SavedChars describe the trial, which is committed only if Applied.
public sealed record WireCompactionAudit(
    int BeforeWireBytes, long? BeforeAgyBytes, long BeforeEstimate, string BeforeViolation,
    int Entries, int SavedChars, int RetestedWireBytes, long? RetestedAgyBytes, long RetestedEstimate,
    string? RetestedViolation, bool Applied);
