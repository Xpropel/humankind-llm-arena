using System.Text.Json;

namespace HumankindArena.Orchestrator;

public sealed class LlmCallAuditRecord
{
    // Ledger JSON must be checked before an explicit null, a duplicate key or an
    // alias can disappear in typed deserialization. Never use this field as proof.
    internal static LlmCallAuditRecord ReadChecked(JsonElement root,JsonSerializerOptions? options=null)
    {
        var row=root.Deserialize<LlmCallAuditRecord>(options)??throw new InvalidDataException();
        static bool Marker(JsonProperty p)=>p.Name.Trim().Equals(nameof(CodexUnclosed),StringComparison.OrdinalIgnoreCase);
        static bool Misplaced(JsonProperty p)=>p.Value.ValueKind==JsonValueKind.Object &&
            (p.Name.Trim().Equals(nameof(CodexWrite),StringComparison.OrdinalIgnoreCase) ||
             p.Name.Trim().Equals(nameof(CodexNotices),StringComparison.OrdinalIgnoreCase)) && p.Value.EnumerateObject().Any(Marker);
        if(root.EnumerateObject().Any(Misplaced))throw new InvalidDataException("Nested CLI diagnostic.");
        if(root.EnumerateObject().Any(Marker)){
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if(!root.EnumerateObject().All(p=>seen.Add(p.Name.Trim())) ||
                !root.TryGetProperty(nameof(CodexUnclosed),out var d) || d.ValueKind!=JsonValueKind.Object ||
                d.EnumerateObject().Count()!=7 || !root.TryGetProperty(nameof(Succeeded),out var s) ||
                s.ValueKind!=JsonValueKind.False || row.CodexUnclosed?.MatchesFailure(row)!=true)
                throw new InvalidDataException("Inconsistent incomplete CLI item diagnostic.");
        }
        return row;
    }

    public long CallSequence { get; set; }
    // Operator-side receipt only. Never add this digest to a player observation.
    public string? RequestSha256 {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DecisionViewStamp? DecisionView {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public MoveSegmentStamp? PreviousMoveSegments {get;set;}
    public string? PreviousRoundReceiptId {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? PreviousTacticalReceiptId {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public GiftOpeningStamp? PreviousGiftReceipt {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? PreviousQueueReceiptId {get;set;}
    public string[]? PreviousAgreementReceiptIds {get;set;}
    public Llm.AgyWriteReceipt? AgyWrite {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Llm.CodexWriteReceipt? CodexWrite {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Llm.CodexNoticeReceipt? CodexNotices {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Llm.CodexUnclosedCounts? CodexUnclosed {get;set;}
    public string[]? ReturnedToolDigests { get; set; }
    public DateTimeOffset TimestampUtc { get; set; }
    public int Turn { get; set; }
    public int SubPhase { get; set; }
    public int CallIndexWithinTurn { get; set; }
    public int EmpireIndex { get; set; }
    public string EmpireName { get; set; } = string.Empty;
    public string FactionName { get; set; } = string.Empty;
    public int EraIndex { get; set; }

    public bool Succeeded { get; set; }
    public int HttpStatusCode { get; set; }
    public string ErrorMessage { get; set; } = string.Empty;
    public string RequestId { get; set; } = string.Empty;
    public string RequestedModel { get; set; } = string.Empty;
    public string ServedModel { get; set; } = string.Empty;
    public string ReasoningEffort { get; set; } = string.Empty;
    public int MaxOutputTokens { get; set; }
    public string FinishReason { get; set; } = string.Empty;

    public int? PromptTokens { get; set; }
    public int? CompletionTokens { get; set; }
    public int? ReasoningTokens { get; set; }
    public int? CachedTokens { get; set; }
    public int? TotalTokens { get; set; }
    public double? TtftMs { get; set; }
    public bool? StreamRequested {get;set;}
    public bool? WireMatches { get; set; }
    public bool? ParallelToolCallsWireSent { get; set; }
    public double TotalElapsedMs { get; set; }
    public int Attempts { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? TransportTraceVersion {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? RetryNotBeforeUtc {get;set;}
    public IReadOnlyList<ProviderRetryObservation>? PriorRetries { get; set; }
    public int[] PriorHttpStatuses { get; set; } = Array.Empty<int>();
    public Dictionary<int,string> PriorConnectionFailures { get; set; } = new();
    public string FinalTransportStage { get; set; } = string.Empty;
    public bool? OutputCapExceeded { get; set; }
    public RequestBudgetCheck? BudgetCheck { get; set; }
    public ProviderUsageEvidence? ProviderUsage { get; set; }
    public bool PromptUsageReported { get; set; }
    public bool CompletionUsageReported { get; set; }
    public bool UsageReported {get;set;}
    public bool ReasoningUsageReported {get;set;}
    public bool CacheUsageReported {get;set;}
    public int SseChunkCount { get; set; }
    public int ReasoningChars { get; set; }
    public int ResponseChars { get; set; }

    public bool ParseSucceeded { get; set; }
    public string ParseError { get; set; } = string.Empty;
    public string TurnSummary { get; set; } = string.Empty;
    public List<string> ConsultedTopics { get; set; } = new();
    public int CommandCount { get; set; }

    public int Layer1CharterTokens { get; set; }
    public int Layer2StateAndFeedTokens { get; set; }
    public int Layer3DiplomacyAndNotesTokens { get; set; }
    public int Layer4MemoryAndActionsTokens { get; set; }
    public int EstimatedBasePromptTokens { get; set; }

    public int ActiveToolCount { get; set; }
    public List<string> ActiveTools { get; set; } = new();
    public Dictionary<string, string> ExcludedTools { get; set; } = new();

    // ---- v0.6.5 (TEL-016/TEL-017): explicit call/phase semantics + prompt/continuation observability ----
    /// <summary>Tool round inside the turn session (1-based); 0 = unknown/legacy. See also <see cref="SubPhaseIndex"/>.</summary>
    public int Round { get; set; }

    /// <summary>Sub-phase index (1 = main interactive session, 2+ = same-turn mandatory wake-up waves).</summary>
    public int SubPhaseIndex { get; set; }

    /// <summary>Unambiguous phase kind (<see cref="ActionAuditPhaseKind"/>): Interactive/WakeUp.</summary>
    public string PhaseKind { get; set; } = string.Empty;

    /// <summary>Guard level 0..3 used to render the base [L1..L4] user prompt for this turn.</summary>
    public int GuardLevel { get; set; }

    /// <summary>Rendered base [L1..L4] user-prompt chars (Round-1 prompt, ≤80,000 by PromptBudget; same every round).</summary>
    public int PromptChars { get; set; }

    /// <summary>Continuation-only context chars for THIS call (everything after system + Round-1 user prompt; ≤80,000).</summary>
    public int ContinuationChars { get; set; }

    /// <summary>Continuation context chars measured before this call's budget pass (proves the 80K compaction ran).</summary>
    public int ContinuationRawChars { get; set; }

    /// <summary>Estimated continuation-context tokens (same estimator as the base-prompt breakdown).</summary>
    public int ContinuationTokens { get; set; }

    /// <summary>Per-section rendered char counts of the base prompt (Round-1 call only; empty on continuation calls).</summary>
    public Dictionary<string, int> PromptSectionChars { get; set; } = new();

    /// <summary>Guard-demotion narration when the base prompt had to be compacted (Round-1 call only).</summary>
    public List<string> GuardDemotions { get; set; } = new();

    // ---- SR-27 (E15): per-call wire schema, budget cap, and compaction retention telemetry ----
    public int? SystemChars { get; set; }
    public int? ToolSchemaChars { get; set; }
    public int? EstimatedSystemAndToolTokens { get; set; }
    public int? EffectiveOutputReserveTokens { get; set; }
    public int? EffectiveInputTokenCap { get; set; }
    public int? ContinuationHardBudgetChars { get; set; }
    public int? PreCompactVisibleObjectCount { get; set; }
    public int? PostCompactVisibleObjectCount { get; set; }
    public int? PreCompactToolOutputCount { get; set; }
    public int? PostCompactVerbatimToolOutputCount { get; set; }
    // ---- SR-29 (F16/G16): approximate text-tag-based separator-normalized (EntityType, EntityId) retention counts (excludes suffix keys such as armyId/cityId) ----
    public int? PreCompactSemanticEntityCount { get; set; }
    public int? PostCompactSemanticEntityCount { get; set; }
    // ---- SR-34 (F16): per-call budget fairness, compaction, and tool-mode telemetry (legacy rows remain null) ----
    public int? ConfiguredContextWindowTokens { get; set; }
    public double? ConfiguredTargetUtilizationRatio { get; set; }
    public int? EffectiveInputBudgetTokens { get; set; }
    public int? EffectiveCompactionHardBudgetChars { get; set; }
    public string? BudgetMode { get; set; }
    public int? RemainingInputBudgetTokens { get; set; }
    public bool? CompactionApplied { get; set; }
    public int? CompactionTruncatedChars { get; set; }
    public string? ToolMode { get; set; }
    // Comparisons require explicit reports for both detail counters.
    public string UsageDetailBucket => UsageDetailSummary.Classify(this);
    public bool? UpstreamBothZeroAnomaly { get; set; }

    internal static string ResolveToolMode(int toolSchemaChars, bool? parallelToolCallsWireSent) =>
        toolSchemaChars <= 0 ? "NoTools"
        : (parallelToolCallsWireSent == false ? "ParallelFalseWire"
            : (parallelToolCallsWireSent == true ? "ParallelTrueWire" : "ParallelOmittedFallback"));

    internal static void ApplyBudgetTelemetry(LlmCallAuditRecord rec, LlmCallBudgetTelemetry? telemetry)
    {
        if (telemetry == null) return;
        rec.SystemChars = telemetry.SystemChars;
        rec.ToolSchemaChars = telemetry.ToolSchemaChars;
        rec.EstimatedSystemAndToolTokens = telemetry.EstimatedSystemAndToolTokens;
        rec.EffectiveOutputReserveTokens = telemetry.EffectiveOutputReserveTokens;
        rec.EffectiveInputTokenCap = telemetry.EffectiveInputTokenCap;
        rec.ContinuationHardBudgetChars = telemetry.ContinuationHardBudgetChars;
        rec.PreCompactVisibleObjectCount = telemetry.PreCompactVisibleObjectCount;
        rec.PostCompactVisibleObjectCount = telemetry.PostCompactVisibleObjectCount;
        rec.PreCompactToolOutputCount = telemetry.PreCompactToolOutputCount;
        rec.PostCompactVerbatimToolOutputCount = telemetry.PostCompactVerbatimToolOutputCount;
        rec.PreCompactSemanticEntityCount = telemetry.PreCompactSemanticEntityCount;
        rec.PostCompactSemanticEntityCount = telemetry.PostCompactSemanticEntityCount;
        rec.ConfiguredContextWindowTokens = rec.BudgetCheck?.CodexInputBytes!=null ? rec.BudgetCheck.ContextWindow : telemetry.ConfiguredContextWindowTokens;
        rec.ConfiguredTargetUtilizationRatio = telemetry.ConfiguredTargetUtilizationRatio;
        rec.EffectiveInputBudgetTokens = telemetry.EffectiveInputBudgetTokens;
        rec.EffectiveCompactionHardBudgetChars = telemetry.EffectiveCompactionHardBudgetChars;
        rec.BudgetMode = telemetry.BudgetMode;
        rec.RemainingInputBudgetTokens = telemetry.EffectiveInputBudgetTokens.HasValue && (rec.UsageReported || rec.PromptUsageReported)
            ? telemetry.EffectiveInputBudgetTokens.Value - rec.PromptTokens
            : (telemetry.EffectiveInputBudgetTokens.HasValue ? null : telemetry.RemainingInputBudgetTokens);
        rec.CompactionApplied = telemetry.CompactionApplied;
        rec.CompactionTruncatedChars = telemetry.CompactionTruncatedChars;
        rec.ToolMode = telemetry.ToolMode;
        rec.UpstreamBothZeroAnomaly = UsageDetailSummary.Evaluate(rec);
    }

    internal static LlmCallBudgetTelemetry BuildBudgetTelemetry(
        PromptContextBudgetConfig? cb,
        int sysChars,
        int? wireToolSchemaChars,
        int fallbackToolSchemaChars,
        int roundSchemaTokens,
        int effectiveOutputReserve,
        int continuationHardBudgetChars,
        Llm.ToolOutputContinuationCompactor.CompactionRetentionMetrics preRet,
        Llm.ToolOutputContinuationCompactor.CompactionRetentionMetrics postRet,
        int? effectiveInputBudgetOverride = null,
        string? budgetMode = null,
        bool? usageReported = null,
        int? promptTokens = null,
        int? compactedEntries = null,
        bool? parallelToolCallsWireSent = null,
        int? continuationRawChars = null,
        int? continuationChars = null)
    {
        int toolChars = wireToolSchemaChars.HasValue ? wireToolSchemaChars.Value : fallbackToolSchemaChars;
        int schemaReserve = cb == null ? 0 : Math.Max(cb.SystemAndToolSchemaReserveTokens, Math.Max(0, roundSchemaTokens));
        int? inputCap = effectiveInputBudgetOverride ?? (cb == null ? (int?)null : (cb.UseDynamicProfileBudget
            ? cb.ResolveDynamicInputTokenBudget(effectiveOutputReserve, schemaReserve)
            : CliHost.PromptBudgetPolicy.ComputeEffectiveInputTokens(cb.ContextWindowTokens, cb.TargetContextUtilizationRatio, cb.EnableHighCapacityPromptBudget, effectiveOutputReserve, schemaReserve)));
        int? effCompactionCap = cb == null ? (int?)null : Math.Min(continuationHardBudgetChars, Llm.ToolOutputContinuationCompactor.MaxSafeHighCapacityHardBudgetChars);
        int? remaining = inputCap.HasValue && usageReported == true && promptTokens.HasValue ? inputCap.Value - promptTokens.Value : (int?)null;
        int? truncated = continuationRawChars.HasValue && continuationChars.HasValue ? Math.Max(0, continuationRawChars.Value - continuationChars.Value) : (int?)null;
        bool? compactionApplied = compactedEntries.HasValue || truncated.HasValue
            ? ((compactedEntries.HasValue && compactedEntries.Value > 0) || (truncated.HasValue && truncated.Value > 0))
            : (bool?)null;
        string? toolMode = budgetMode != null ? ResolveToolMode(toolChars, parallelToolCallsWireSent) : null;
        return new LlmCallBudgetTelemetry(
            sysChars, toolChars, roundSchemaTokens, effectiveOutputReserve, inputCap, continuationHardBudgetChars,
            preRet.PreVisibleObjectCount, postRet.PreVisibleObjectCount, preRet.PreToolOutputCount, postRet.PostVerbatimToolOutputCount,
            preRet.PreSemanticEntityCount, postRet.PostSemanticEntityCount,
            cb?.ContextWindowTokens, cb?.TargetContextUtilizationRatio, inputCap, effCompactionCap,
            budgetMode, remaining, compactionApplied, truncated, toolMode);
    }

    public string RelativePromptPath { get; set; } = string.Empty;
    public string RelativeReasoningPath { get; set; } = string.Empty;
    public string RelativeResponsePath { get; set; } = string.Empty;
}

public sealed record LlmCallBudgetTelemetry(
    int SystemChars,
    int ToolSchemaChars,
    int EstimatedSystemAndToolTokens,
    int EffectiveOutputReserveTokens,
    int? EffectiveInputTokenCap,
    int ContinuationHardBudgetChars,
    int? PreCompactVisibleObjectCount,
    int? PostCompactVisibleObjectCount,
    int? PreCompactToolOutputCount,
    int? PostCompactVerbatimToolOutputCount,
    int? PreCompactSemanticEntityCount = null,
    int? PostCompactSemanticEntityCount = null,
    int? ConfiguredContextWindowTokens = null,
    double? ConfiguredTargetUtilizationRatio = null,
    int? EffectiveInputBudgetTokens = null,
    int? EffectiveCompactionHardBudgetChars = null,
    string? BudgetMode = null,
    int? RemainingInputBudgetTokens = null,
    bool? CompactionApplied = null,
    int? CompactionTruncatedChars = null,
    string? ToolMode = null);
