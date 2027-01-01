using System.IO.Compression;
using System.Text;
using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Append-only order and tool logs with replace-on-write JSON checkpoints.
/// </summary>
public sealed partial class MatchTelemetryRecorder
{
    internal SameTurnQueueHistory SameTurnQueues {get;}=new();
    public string RunDirectory { get; }
    public string RunId { get; }

    private readonly object _fileLock = new();
    private long _callSequence;
    private long _feedbackSequence;
    private long _manifestFlushCount;
    internal long ManifestFlushCount => Interlocked.Read(ref _manifestFlushCount);
    private readonly string _manifestPath;
    private readonly string _turnMetricsPath;
    private readonly string _llmCallsPath;
    private readonly string _toolCallsPath;
    private readonly string _actionAuditPath;
    private readonly string _deferredSettlementsPath;
    private readonly string _telegramsPath;
    private readonly string _bridgeFeedbackPath;
    private readonly string _summaryReportPath;

    private readonly MatchManifestRecord _manifest;

    private static readonly JsonSerializerOptions PrettyJson = new() { WriteIndented = true };
    private static readonly JsonSerializerOptions CompactJson = new() { WriteIndented = false };
    private static readonly JsonSerializerOptions ReadJson = new() { PropertyNameCaseInsensitive = true };

    /// <summary>
    /// v0.6.5 (TEL-015): every JSONL append must be UTF-8 WITHOUT BOM. The previous
    /// <c>File.AppendAllText(path, line, Encoding.UTF8)</c> emitted a BOM on the first write, which made strict JSONL
    /// consumers (jq / pandas / json.loads-per-line) silently drop the first record of all six telemetry files.
    /// This cached encoder is shared by the atomic text writer and the append-only JSONL writer.
    /// </summary>
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly Dictionary<int, TurnCallAggregate> _turnCallAggregates = new();
    private readonly Dictionary<int, List<(int EmpireIndex, int Rounds)>> _roundCapFinalizedByTurn = new();

    // Do this BEFORE opening a recorder. The constructor updates the run's manifest on disk.
    internal static void ValidateResume(string directory, GameOverviewDto game, ArenaMatchConfig? config = null)
    {
        string path = Path.Combine(directory, "match_manifest.json");
        if (!File.Exists(path))
            throw new InvalidDataException("Cannot resume without the original match manifest.");
        RequireNoPendingActionView(directory);
        var saved = ReadRecorderManifest(path);
        // Loading a copy of a save can preserve game id, seed, map and turn.
        // A run still belongs to its original load and its own player notebooks.
        bool pinned=PlayerViewBoundary.SupportsLiveOrders(game.PluginVersion) ||
            !string.IsNullOrWhiteSpace(game.LoadId) || !string.IsNullOrWhiteSpace(saved?.LastLoadId);
        if (saved == null || string.IsNullOrWhiteSpace(game.GameId) || saved.GameId != game.GameId ||
            pinned && (string.IsNullOrWhiteSpace(game.LoadId) || saved.LastLoadId!=game.LoadId) ||
            game.Turn==null || saved.LastRecordedTurn > game.Turn || saved.WorldWidth != game.WorldWidth ||
            saved.WorldHeight != game.WorldHeight || saved.WorldSeed != game.WorldSeed ||
            saved.NumberOfMajorEmpires != game.NumberOfMajorEmpires)
            throw new InvalidDataException("Resume requires the same live load, game, and map at or after the recorded turn. Attach reloaded saves with a new run directory.");
        if (config != null) ValidateResumeConfig(saved, game, config);
    }

    public MatchTelemetryRecorder(ArenaMatchConfig config, string runSuffix = "", string? resumeRunDirectory = null)
        : this(config,runSuffix,resumeRunDirectory,null,default) { }

    private MatchTelemetryRecorder(ArenaMatchConfig config, string runSuffix, string? resumeRunDirectory,
        TrialBoundaryPause? boundary, CancellationToken token, Action<MatchTelemetryRecorder>? publishOfficial = null, bool inspectOnly = false)
    {
        bool resuming = !string.IsNullOrWhiteSpace(resumeRunDirectory);
        if (resuming)
        {
            RunDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(resumeRunDirectory!));
            RunId = Path.GetFileName(RunDirectory);
        }
        else
        {
            var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            string safeName = SanitizeFileName(string.IsNullOrWhiteSpace(runSuffix) ? config.RunName : $"{config.RunName}_{runSuffix}");
            RunId = $"{stamp}_{safeName}";
            RunDirectory = Path.Combine(config.RunsOutputDirectory, RunId);
            if (Directory.Exists(RunDirectory))
            {
                RunId += "_" + Guid.NewGuid().ToString("N")[..8];
                RunDirectory = Path.Combine(config.RunsOutputDirectory, RunId);
            }
        }

        _manifestPath = Path.Combine(RunDirectory, "match_manifest.json");
        _turnMetricsPath = Path.Combine(RunDirectory, "turn_metrics.jsonl");
        _llmCallsPath = Path.Combine(RunDirectory, "llm_calls.jsonl");
        _toolCallsPath = Path.Combine(RunDirectory, "tool_calls.jsonl");
        _actionAuditPath = Path.Combine(RunDirectory, "action_audit.jsonl");
        _deferredSettlementsPath = Path.Combine(RunDirectory, "deferred_settlement_receipts.jsonl");
        _telegramsPath = Path.Combine(RunDirectory, "diplomacy_telegrams.jsonl");
        _bridgeFeedbackPath = Path.Combine(RunDirectory, "bridge_feedback.jsonl");
        _summaryReportPath = Path.Combine(RunDirectory, "match_summary_report.md");

        MatchManifestRecord? loaded = null;
        if (resuming)
        {
            // A lost, unreadable or malformed checkpoint is never a fresh run.
            loaded = ReadRecorderManifest(_manifestPath);
            if (loaded==null || string.IsNullOrWhiteSpace(loaded.RunId) || loaded.RunId!=RunId)
                throw new InvalidDataException("Missing or mismatched resume manifest. No checkpoint replaced.");
        }

        if (loaded != null)
        {
            if (loaded.GameResult!=null || loaded.ConfirmedGameEnd)
                throw new InvalidDataException("The game already ended. A finished run cannot resume.");
            if (loaded.FinalStandings.Count>0 && loaded.LatestStandings.Count==0)
                loaded.LatestStandings=loaded.FinalStandings;
            loaded.FinalStandings=new();
            if (boundary != null) RequireBoundary(loaded,boundary,config);
            _manifest = loaded;
            _callSequence = _manifest.TotalLlmCalls;
            _feedbackSequence = _manifest.TotalBridgeFeedbackItems;
            token.ThrowIfCancellationRequested();
            RestoreTelegramArchive();
            RestoreActionAuditHashChain();
            RestoreJournals(token,boundary != null || inspectOnly);
            FinishManifestRecovery();
        }
        else
        {
            _manifest = new MatchManifestRecord
            {
                RunId = RunId,
                StartedAtUtc = DateTimeOffset.UtcNow,
                Status = "Running",
                RedactedConfig = config.CreateRedactedClone()
            };
            PopulateStartupProvenance(_manifest, config);
        }

        if (inspectOnly) RequireHeldInspection(resuming, loaded, boundary, publishOfficial);
        else if (boundary == null) PublishRecorder(resuming, publishOfficial);
    }

    public void UpdateGameMetadata(GameOverviewDto overview)
    {
        lock (_fileLock)
        {
            if (string.IsNullOrEmpty(_manifest.GameId)) CaptureCountedSeats(_manifest, overview);
            _manifest.GameId = overview.GameId ?? string.Empty;
            _manifest.LastLoadId = overview.LoadId ?? string.Empty;
            _manifest.WorldSeed = overview.WorldSeed;
            _manifest.WorldWidth = overview.WorldWidth;
            _manifest.WorldHeight = overview.WorldHeight;
            _manifest.WorldWrap = overview.WorldWrap;
            _manifest.NumberOfMajorEmpires = overview.NumberOfMajorEmpires;
            _manifest.LastRecordedTurn = overview.Turn;
            if (!_manifest.FirstRecordedTurn.HasValue && overview.Turn>=0)
                _manifest.FirstRecordedTurn = overview.Turn;
            UpdateOverviewProvenance(_manifest, overview);
            FlushManifestLocked();
        }
    }

    public string EnsureTurnEmpireDirectory(int turn, int empireIndex)
    {
        string dir = Path.Combine(RunDirectory, "turns", $"turn_{turn:D4}", $"empire_{empireIndex}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    public string EnsureTurnDirectory(int turn)
    {
        string dir = Path.Combine(RunDirectory, "turns", $"turn_{turn:D4}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    public void RecordTurnStartSnapshots(int turn, GameOverviewDto overview, SpectatorGodViewDto? godViewSummary, SpectatorGodViewDto? godViewFullHexes)
    {
        string turnDir = EnsureTurnDirectory(turn);
        WriteOpeningHeader(turnDir, overview);

        if (godViewSummary != null)
            WriteSpectatorSnapshot(turnDir, "god_view_summary.json.gz", godViewSummary);

        if (godViewFullHexes != null)
            WriteSpectatorSnapshot(turnDir, "god_view_full_hexes.json.gz", godViewFullHexes);
    }

    public void RecordEmpireHumanView(int turn, int empireIndex, EmpireCompleteHumanView view)
    {
        string empDir = EnsureTurnEmpireDirectory(turn, empireIndex);
        WriteGzipJson(Path.Combine(empDir, "human_view.json.gz"), view);
        lock (_fileLock)
            TryResolveDeferredSettlementsLocked(turn, empireIndex, view);
    }

    public LlmCallAuditRecord RecordLlmCall(
        int turn,
        int subPhase,
        int callIndexWithinTurn,
        int empireIndex,
        string empireName,
        string factionName,
        int eraIndex,
        string systemPrompt,
        string userPromptMarkdown,
        LlmStreamCallResult callResult,
        ParsedTurnDecision parsed,
        PromptTokenBreakdownDto? tokenBreakdown = null,
        DynamicToolPaletteSnapshot? palette = null,
        int guardLevel = 0,
        int promptChars = 0,
        int continuationChars = 0,
        int continuationRawChars = 0,
        int continuationTokens = 0,
        Dictionary<string, int>? promptSectionChars = null,
        List<string>? guardDemotions = null,
        int round = 0,
        int subPhaseIndex = 0,
        string phaseKind = "", LlmCallBudgetTelemetry? budgetTelemetry = null, string? previousRoundReceiptId=null,
        string[]? previousAgreementReceiptIds=null, string? previousQueueReceiptId=null)
    {
        if(callResult.CodexUnclosed!=null && (callResult.Succeeded || callResult.CodexWrite!=null))
            throw new InvalidDataException("Successful reply conflicts with incomplete CLI items.");
        long seq = Interlocked.Increment(ref _callSequence);
        string empDir = EnsureTurnEmpireDirectory(turn, empireIndex);
        string prefix = $"call_{callIndexWithinTurn:D2}";
        if (File.Exists(Path.Combine(empDir,prefix+"_meta.json")) || File.Exists(Path.Combine(empDir,prefix+"_request.json")))
            prefix += "_seq" + seq.ToString("D6");

        string promptFile = Path.Combine(empDir, $"{prefix}_prompt.md");
        string requestFile = Path.Combine(empDir, $"{prefix}_request.json");
        string reasoningFile = Path.Combine(empDir, $"{prefix}_reasoning.md");
        string responseFile = Path.Combine(empDir, $"{prefix}_response.txt");
        string metaFile = Path.Combine(empDir, $"{prefix}_meta.json");

        var combinedPrompt = new StringBuilder(systemPrompt.Length + userPromptMarkdown.Length + 128);
        combinedPrompt.AppendLine("# [SYSTEM PROMPT]");
        combinedPrompt.AppendLine(systemPrompt);
        combinedPrompt.AppendLine();
        combinedPrompt.AppendLine("---");
        combinedPrompt.AppendLine();
        combinedPrompt.AppendLine("# [USER TURN PROMPT]");
        combinedPrompt.AppendLine(userPromptMarkdown);

        WriteUtf8Atomic(promptFile, combinedPrompt.ToString());
        WriteUtf8Atomic(requestFile, callResult.RequestPayloadJson);
        WriteUtf8Atomic(reasoningFile, callResult.ReasoningContent ?? string.Empty);
        WriteUtf8Atomic(responseFile, callResult.Content ?? string.Empty);
        if (!string.IsNullOrEmpty(callResult.RawResponseJson))
        {
            WriteUtf8Atomic(Path.Combine(empDir, $"{prefix}_raw_response.json"), callResult.RawResponseJson);
        }

        var rec = new LlmCallAuditRecord
        {
            CallSequence = seq,
            PreviousAgreementReceiptIds=SignedLevelHistory.ValidateIds(previousAgreementReceiptIds),
            PreviousQueueReceiptId=phaseKind=="WakeUp" && round==1 && subPhaseIndex>1 &&
                Guid.TryParseExact(previousQueueReceiptId,"N",out var queueId) && queueId!=Guid.Empty?previousQueueReceiptId:null,
            PreviousRoundReceiptId=Guid.TryParseExact(previousRoundReceiptId,"N",out Guid proof) && proof!=Guid.Empty?
                previousRoundReceiptId:null,
            RequestSha256 = string.IsNullOrWhiteSpace(callResult.RequestPayloadJson) ? null :
                Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Utf8NoBom.GetBytes(callResult.RequestPayloadJson))),
            AgyWrite = callResult.AgyWrite,
            CodexWrite = callResult.CodexWrite,
            CodexNotices = callResult.CodexNotices,
            ReturnedToolDigests = ProviderToolReceipt.Digests(callResult),
            TimestampUtc = DateTimeOffset.UtcNow,
            Turn = turn,
            SubPhase = subPhase,
            CallIndexWithinTurn = callIndexWithinTurn,
            EmpireIndex = empireIndex,
            EmpireName = empireName,
            FactionName = factionName,
            EraIndex = eraIndex,
            Succeeded = callResult.Succeeded,
            HttpStatusCode = callResult.HttpStatusCode,
            ErrorMessage = callResult.ErrorMessage,
            RequestId = callResult.RequestId,
            RequestedModel = callResult.RequestedModel,
            ServedModel = callResult.ServedModel,
            ReasoningEffort = callResult.ReasoningEffort,
            MaxOutputTokens = callResult.MaxOutputTokens,
            FinishReason = callResult.FinishReason,
            PromptTokens = callResult.HasPrompt || callResult.PromptTokens > 0 ? callResult.PromptTokens : null, PromptUsageReported = callResult.HasPrompt,
            CompletionTokens = callResult.HasCompletion || callResult.CompletionTokens > 0 ? callResult.CompletionTokens : null, CompletionUsageReported = callResult.HasCompletion,
            ReasoningTokens = callResult.ReasoningUsageReported || callResult.ReasoningTokens > 0 ? callResult.ReasoningTokens : null,
            CachedTokens = callResult.CacheUsageReported || callResult.CachedTokens > 0 ? callResult.CachedTokens : null,
            TotalTokens = callResult.TotalUsageReported || callResult.ProviderUsage?.TotalDerived == true ? callResult.TotalTokens : null,
            BudgetCheck = callResult.BudgetCheck, ProviderUsage = callResult.ProviderUsage, OutputCapExceeded = callResult.OutputCapExceeded,
            TtftMs = callResult.StreamRequested==true && callResult.TimeToFirstTokenMs>0
                ? Math.Round(callResult.TimeToFirstTokenMs,2) : null,
            StreamRequested = callResult.StreamRequested,
            WireMatches = ComputeAuditWireMatches(callResult, _manifest.RedactedConfig?.ResolveProfileForEmpire(empireIndex)), ParallelToolCallsWireSent = callResult.ParallelToolCallsWireSent,
            TotalElapsedMs = Math.Round(callResult.TotalElapsedMs, 2),
            Attempts = callResult.Attempts,TransportTraceVersion=1,RetryNotBeforeUtc=callResult.RetryNotBeforeUtc,
            PriorRetries = callResult.PriorRetries,
            PriorHttpStatuses = callResult.PriorHttpStatuses,
            PriorConnectionFailures = callResult.PriorConnectionFailures,
            FinalTransportStage = callResult.FinalTransportStage,
            UsageReported = callResult.UsageReported,
            ReasoningUsageReported = callResult.ReasoningUsageReported,
            CacheUsageReported = callResult.CacheUsageReported,
            SseChunkCount = callResult.SseChunkCount,
            ReasoningChars = callResult.ReasoningContent?.Length ?? 0,
            ResponseChars = callResult.Content?.Length ?? 0,
            ParseSucceeded = parsed.ParseSucceeded,
            ParseError = !parsed.ParseSucceeded && string.IsNullOrWhiteSpace(parsed.ParseError) ? (!string.IsNullOrWhiteSpace(callResult.ErrorMessage) ? callResult.ErrorMessage : "Model call failed or returned an unparseable response.") : parsed.ParseError,
            TurnSummary = parsed.TurnSummary,
            ConsultedTopics = new List<string>(parsed.ConsultManualTopics),
            CommandCount = parsed.Commands.Count,
            Layer1CharterTokens = tokenBreakdown != null ? tokenBreakdown.Layer1CharterTokens : 0,
            Layer2StateAndFeedTokens = tokenBreakdown != null ? tokenBreakdown.Layer2StateAndFeedTokens : 0,
            Layer3DiplomacyAndNotesTokens = tokenBreakdown != null ? tokenBreakdown.Layer3DiplomacyAndNotesTokens : 0,
            Layer4MemoryAndActionsTokens = tokenBreakdown != null ? tokenBreakdown.Layer4MemoryAndActionsTokens : 0,
            EstimatedBasePromptTokens = tokenBreakdown != null ? tokenBreakdown.TotalEstimatedTokens : 0,
            ActiveToolCount = palette != null ? palette.ActiveToolNames.Count : 0,
            ActiveTools = palette != null ? new List<string>(palette.ActiveToolNames) : new List<string>(),
            ExcludedTools = palette != null ? new Dictionary<string, string>(palette.ExcludedToolsWithReason) : new Dictionary<string, string>(),
            GuardLevel = guardLevel,
            PromptChars = promptChars,
            ContinuationChars = continuationChars,
            ContinuationRawChars = continuationRawChars,
            ContinuationTokens = continuationTokens,
            Round = round,
            SubPhaseIndex = subPhaseIndex > 0 ? subPhaseIndex : subPhase,
            PhaseKind = string.IsNullOrWhiteSpace(phaseKind) ? InferPhaseKindFromLegacySubPhase(subPhase) : phaseKind,
            PromptSectionChars = promptSectionChars != null ? new Dictionary<string, int>(promptSectionChars) : new Dictionary<string, int>(),
            GuardDemotions = guardDemotions != null ? new List<string>(guardDemotions) : new List<string>(),
            RelativePromptPath = Path.GetRelativePath(RunDirectory, promptFile),
            RelativeReasoningPath = Path.GetRelativePath(RunDirectory, reasoningFile),
            RelativeResponsePath = Path.GetRelativePath(RunDirectory, responseFile)
        };
        if(callResult.CodexUnclosed is {} counts && counts.MatchesFailure(rec))rec.CodexUnclosed=counts;
        LlmCallAuditRecord.ApplyBudgetTelemetry(rec, budgetTelemetry);
        rec.PreviousMoveSegments=callResult.MoveTailCandidate?.Finish(rec);
        rec.DecisionView=Interlocked.Exchange(ref callResult.DecisionCandidate,null)?.Finish(this,rec,callResult);
        BindWakeClaims(callResult,rec);
        WriteUtf8Atomic(metaFile, JsonSerializer.Serialize(rec, PrettyJson));

        lock (_fileLock)
        {
            AppendJsonLineLocked(_llmCallsPath, rec);
            _manifest.TotalLlmCalls++;
            _manifest.AccumulateUsage(rec);
            AccumulateTurnCall(turn, rec);
            FlushManifestLocked();
        }

        if(!callResult.Succeeded && callResult.DeadlineDiagnostic is {} deadline)
            _=Llm.CodexDeadlineWriter.TryCommit(RunDirectory,empDir,prefix,rec,deadline);
        return rec;
    }

    public void RecordActionExecution(
        int turn,
        int subPhase,
        int empireIndex,
        GameActionBatchRequest request,
        GameActionBatchResponse response,
        int round = -1,
        int subPhaseIndex = -1,
        string phaseKind = "", string? toolCallId = null, string? receiptId = null)
    {
        lock (_fileLock)
        {
            if (RecordActionExecutionLocked(turn, subPhase, empireIndex, request, response,
                round, subPhaseIndex, phaseKind, toolCallId, receiptId) > 0)
            {
                FlushManifestLocked();
            }
        }
    }

    /// <summary>Caller must hold <see cref="_fileLock"/>.</summary>
    private int RecordActionExecutionLocked(
        int turn,
        int subPhase,
        int empireIndex,
        GameActionBatchRequest request,
        GameActionBatchResponse response,
        int round = -1,
        int subPhaseIndex = -1,
        string phaseKind = "", string? toolCallId = null, string? receiptId = null)
    {
        RequireActionLedgerLocked();
        string empDir = EnsureTurnEmpireDirectory(turn, empireIndex);
        string execFile = Path.Combine(empDir, $"execution_subphase_{subPhase:D2}.json");
        if (File.Exists(execFile))
            execFile = Path.Combine(empDir,$"execution_subphase_{subPhase:D2}_p{subPhaseIndex:D2}_r{round:D2}_{Guid.NewGuid():N}.json");
        WriteUtf8Atomic(execFile, JsonSerializer.Serialize(new
        {
            Turn = turn,
            SubPhase = subPhase,
            PhaseKind = string.IsNullOrWhiteSpace(phaseKind) ? InferPhaseKindFromLegacySubPhase(subPhase) : phaseKind,
            Round = round,
            SubPhaseIndex = subPhaseIndex,
            EmpireIndex = empireIndex,
            ToolCallId = toolCallId, ReceiptId = receiptId,
            Request = request,
            Response = response
        }, PrettyJson));

        int resolvedSubPhaseIndex = subPhaseIndex;
        int resolvedRound = round;
        if (resolvedSubPhaseIndex <= 0 || resolvedRound <= 0)
            InferLegacyInteractiveSubPhase(subPhase, ref resolvedSubPhaseIndex, ref resolvedRound);

        var cmdMap = new Dictionary<string, GameActionCommandDto>(StringComparer.OrdinalIgnoreCase);
        if (request.Commands != null)
        {
            foreach (var c in request.Commands)
            {
                if (!string.IsNullOrEmpty(c.ActionId))
                    cmdMap[c.ActionId] = c;
            }
        }

        int recorded = 0;
        if (response.Results != null)
        {
            foreach (var r in response.Results)
            {
                cmdMap.TryGetValue(r.ActionId ?? string.Empty, out var origCmd);
                var audit = new ActionAuditLine
                {
                    TimestampUtc = DateTimeOffset.UtcNow,
                    Turn = turn,
                    // TEL-016 preserves the legacy value. Use ActionAuditLine.Round and SubPhaseIndex for new readers.
                    SubPhase = subPhase,
                    Round = resolvedRound,
                    SubPhaseIndex = resolvedSubPhaseIndex,
                    PhaseKind = string.IsNullOrWhiteSpace(phaseKind) ? InferPhaseKindFromLegacySubPhase(subPhase) : phaseKind,
                    EmpireIndex = empireIndex,
                    ToolCallId = toolCallId, ReceiptId = receiptId,
                    ActionId = r.ActionId ?? string.Empty,
                    ActionType = r.ActionType ?? string.Empty,
                    Parameters = origCmd?.Parameters ?? new Dictionary<string, string>(),
                    Succeeded = r.Succeeded,
                    Outcome = OrderAudit.Kind(r),
                    IsTimeout = r.IsTimeout,
                    OrderType = r.OrderType ?? string.Empty,
                    OrderResponse = r.OrderResponse ?? string.Empty,
                    PostOrderResponse=r.PostOrderResponse,
                    PostOrderResponseValue=r.PostOrderResponseValue,
                    EngineFailureFlags=r.EngineFailureFlags,
                    FailureCode=r.FailureCode,
                    ValidationStatus=r.ValidationStatus,
                    ValidationFrame=r.ValidationFrame,
                    ValidationReadings=r.ValidationReadings,
                    ObservedLicenseChange=r.ObservedLicenseChange,
                    ObservedBuyout=r.ObservedBuyout, ObservedDisband=r.ObservedDisband, ObservedAirReport=r.ObservedAirReport,
                    ObservedEndDeployment=r.ObservedEndDeployment,
                    ObservedEndRound=r.ObservedEndRound, ObservedTargetDeath=r.ObservedTargetDeath, ObservedTargetImpact=r.ObservedTargetImpact,
                    ObservedBattleMove=r.ObservedBattleMove, ObservedWallBreach=r.ObservedWallBreach,
                    ObservedPingAcknowledgement=r.ObservedPingAcknowledgement,
                    EngagementReceipt=r.EngagementReceipt, VerificationMessage=r.VerificationMessage,
                    SubmittedTargetTile=r.SubmittedTargetTile, SubmittedTargetKind=r.SubmittedTargetKind,
                    PathResultStatus=r.PathResultStatus,
                    DurationMs = Math.Round(r.DurationMs, 2),
                    Message = r.Message ?? string.Empty
                };
                SealActionAuditLineLocked(audit);
                recorded++;
                _manifest.TotalCommandsExecuted++;
                switch (audit.Outcome)
                {
                    case OrderAudit.Applied:_manifest.AppliedOrders++;break;
                    case OrderAudit.Batch:_manifest.VerifiedQueueMembers++;break;
                    case OrderAudit.Pending:_manifest.PendingOrders++;break;
                    case OrderAudit.Rejected:_manifest.RejectedOrders++;break;
                    case OrderAudit.Ready:_manifest.TurnControlRows++;break;
                    case OrderAudit.Meta:_manifest.NonGameRows++;break;
                }
                if (r.Succeeded) _manifest.TotalCommandsSucceeded++;
                else _manifest.TotalCommandsFailed++;
                OpenDeferredSettlementLocked(audit, origCmd);
            }
        }
        return recorded;
    }

    public BridgeFeedbackRecordDto RecordBridgeFeedback(BridgeFeedbackRecordDto record)
    {
        record.FeedbackId = Interlocked.Increment(ref _feedbackSequence);
        if (record.TimestampUtc == default)
            record.TimestampUtc = DateTimeOffset.UtcNow;

        lock (_fileLock)
        {
            AppendJsonLineLocked(_bridgeFeedbackPath, record);
            _manifest.TotalBridgeFeedbackItems++;
            FlushManifestLocked();
        }
        return record;
    }

    public void RecordToolCall(ToolCallAuditLine line)
    {
        lock (_fileLock)
        {
            RecordToolCallLocked(line);
            FlushManifestLocked();
        }
    }

    /// <summary>
    /// TEL-010 records interactive sessions that hit the round cap before end_turn.
    /// The next <see cref="RecordTurnMetrics"/> includes the count.
    /// </summary>
    public void RecordTurnAutoFinalized(int turn, int empireIndex, int rounds)
    {
        lock (_fileLock)
        {
            if (!_roundCapFinalizedByTurn.TryGetValue(turn, out var list))
            {
                list = new List<(int EmpireIndex, int Rounds)>();
                _roundCapFinalizedByTurn[turn] = list;
            }
            if (!list.Exists(x => x.EmpireIndex == empireIndex))
                list.Add((empireIndex, rounds));
        }
    }

    public void RecordTurnMetrics(int turn, double turnElapsedMs, GameOverviewDto overview, int turnPromptTokens, int turnCompletionTokens, int turnReasoningTokens,
        GameOverviewDto? beforeRelease=null,GameOverviewDto? next=null,bool played=true)
    {
        // Empires is the historical turn-opening snapshot. Preserve that meaning in older readers.
        // Late mandatory replies may still occur after BeforeRelease, so label each clock explicitly.
        var before=TurnObservation.Capture(overview,beforeRelease,false);
        var following=TurnObservation.Capture(overview,next,true);
        if (before!=null && following!=null && before.Frame>following.Frame)
            throw new InvalidDataException("Turn snapshots were captured out of order.");
        var rec = new TurnMetricLine
        {
            TimestampUtc = DateTimeOffset.UtcNow,
            Turn = turn,
            Played=played,OpeningFrame=overview.SandboxFrame,BeforeRelease=before,Following=following,
            BeforeReadyWait=TakeReadyWait(overview,before,following),
            TurnElapsedMs = Math.Round(turnElapsedMs, 2),
            TurnPromptTokens = turnPromptTokens,
            TurnCompletionTokens = turnCompletionTokens,
            TurnReasoningTokens = turnReasoningTokens,
            EndGameStatus = overview.EndGameStatus ?? string.Empty,
            Empires = overview.MajorEmpires
        };

        // TEL-017 records the peak prompt length, continuation length, and guard level
        // plus the sum of continuation tokens across calls. Budgets depend on the profile.
        lock (_fileLock)
        {
            if (_turnCallAggregates.TryGetValue(turn, out var agg))
            {
                rec.LlmCallCount = agg.CallCount;
                rec.GuardLevel = agg.MaxGuardLevel;
                rec.PromptChars = agg.MaxPromptChars;
                rec.ContinuationChars = agg.MaxContinuationChars;
                rec.ContinuationRawChars = agg.MaxContinuationRawChars;
                rec.ContinuationTokens = agg.SumContinuationTokens;
            }
            if (_roundCapFinalizedByTurn.TryGetValue(turn, out var capped))
            {
                rec.RoundCapAutoFinalizedSessions = capped.Count;
                rec.RoundCapAutoFinalizedEmpires = capped.Select(x => x.EmpireIndex).ToList();
            }

            AppendJsonLineLocked(_turnMetricsPath, rec);
            _manifest.LastRecordedTurn = turn;
            if (played)_manifest.TotalTurnsCompleted++;
            var last=next??beforeRelease??overview;
            _manifest.StandingsObservedTurn=last.Turn;
            _manifest.StandingsObservedFrame=last.SandboxFrame;
            _manifest.LatestStandings=last.MajorEmpires.OrderBy(e=>e.EmpireIndex).ToList();
            FlushManifestLocked();
            _turnCallAggregates.Remove(turn);
            _roundCapFinalizedByTurn.Remove(turn);
        }
    }

    public void RecordCheckpointMetadata(int turn, SessionActionResponseDto saveResp)
    {
        string path = Path.Combine(RunDirectory, "checkpoints", $"quicksave_turn_{turn:D4}.json");
        WriteUtf8Atomic(path, JsonSerializer.Serialize(new
        {
            Turn = turn,
            TriggeredAtUtc = DateTimeOffset.UtcNow,
            Response = saveResp
        }, PrettyJson));
    }

    public void FinalizeRun(string status, string completionReason)
    {
        lock (_fileLock)
        {
            _manifest.Status = _actionViewWriteBlocked ? "Failed" : status;
            _manifest.CompletionReason = _actionViewWriteBlocked && status != "Failed" ? PendingViewWarning : completionReason;
            _manifest.EndedAtUtc = DateTimeOffset.UtcNow;
            BindSameTurnIndexLocked();
            FlushManifestLocked();
        }
        WriteSummaryReport();
    }

    private sealed class TurnCallAggregate
    {
        public int CallCount;
        public int MaxGuardLevel;
        public int MaxPromptChars;
        public int MaxContinuationChars;
        public int MaxContinuationRawChars;
        public int SumContinuationTokens;
    }
    /// <summary>Caller must hold <see cref="_fileLock"/> (it also protects the aggregate dictionaries).</summary>
    private void AccumulateTurnCall(int turn, LlmCallAuditRecord rec)
    {
        if (!_turnCallAggregates.TryGetValue(turn, out var agg))
        {
            agg = new TurnCallAggregate();
            _turnCallAggregates[turn] = agg;
        }
        KeepWakeCall(rec);
        agg.CallCount++;
        agg.MaxGuardLevel = Math.Max(agg.MaxGuardLevel, rec.GuardLevel);
        agg.MaxPromptChars = Math.Max(agg.MaxPromptChars, rec.PromptChars);
        agg.MaxContinuationChars = Math.Max(agg.MaxContinuationChars, rec.ContinuationChars);
        agg.MaxContinuationRawChars = Math.Max(agg.MaxContinuationRawChars, rec.ContinuationRawChars);
        agg.SumContinuationTokens += rec.ContinuationTokens;
    }

    /// <summary>
    /// v0.6.5 (TEL-016): maps the legacy <c>ActionAuditLine.SubPhase</c> magic values written by
    /// <c>ArenaMatchRunner</c> (90 deterministic-lock fallback / 95 wait-turn barrier retry / 99 barrier release)
    /// to an explicit phase kind. Interactive rounds are written with explicit <c>PhaseKind</c> by the turn session.
    /// </summary>
    internal static string InferPhaseKindFromLegacySubPhase(int subPhase)
    {
        return subPhase switch
        {
            99 => ActionAuditPhaseKind.BarrierRelease,
            95 => ActionAuditPhaseKind.BarrierRetry,
            90 => ActionAuditPhaseKind.LockFallback,
            _ => subPhase >= 1 ? ActionAuditPhaseKind.TurnSession : ActionAuditPhaseKind.Unknown
        };
    }

    /// <summary>
    /// v0.6.5 (TEL-016): backward-compatible decoding of the legacy interactive composite
    /// <c>SubPhase = (subPhaseIndex - 1) * 20 + round</c> into its two unambiguous components.
    /// </summary>
    internal static void InferLegacyInteractiveSubPhase(int legacySubPhase, ref int subPhaseIndex, ref int round)
    {
        if (legacySubPhase < 1 || legacySubPhase >= 90)
            return;
        int zeroBased = legacySubPhase - 1;
        if (subPhaseIndex <= 0) subPhaseIndex = zeroBased / 20 + 1;
        if (round <= 0) round = zeroBased % 20 + 1;
    }

    private void FlushManifest()
    {
        lock (_fileLock)
            FlushManifestLocked();
    }

    /// <summary>Caller must hold <see cref="_fileLock"/>.</summary>
    private void FlushManifestLocked()
    {
        WriteUtf8Atomic(_manifestPath, JsonSerializer.Serialize(_manifest, PrettyJson));
        Interlocked.Increment(ref _manifestFlushCount);
    }

    private void WriteSummaryReport()
    {
        var sb = new StringBuilder();
        lock (_fileLock)
        {
            sb.AppendLine($"# Humankind LLM Arena Match Report — `{_manifest.RunId}`");
            sb.AppendLine();
            sb.AppendLine($"- **Status**: `{_manifest.Status}` ({_manifest.CompletionReason})");
            sb.AppendLine($"- **Started (UTC)**: `{_manifest.StartedAtUtc:O}`");
            sb.AppendLine($"- **Ended (UTC)**: `{_manifest.EndedAtUtc:O}`");
            sb.AppendLine($"- **Turns Recorded**: `{_manifest.FirstRecordedTurn}` → `{_manifest.LastRecordedTurn}` ({_manifest.TotalTurnsCompleted} completed)");
            AppendProviderSummary(sb);
            sb.AppendLine($"- **Order audit** `{_manifest.TotalCommandsExecuted}` rows. Direct effects `{_manifest.AppliedOrders}`, members of verified queue edits `{_manifest.VerifiedQueueMembers}`, pending `{_manifest.PendingOrders}`, rejected `{_manifest.RejectedOrders}`, turn control `{_manifest.TurnControlRows}`, other `{_manifest.NonGameRows}` | **Diplomatic Telegrams**: `{_manifest.TotalDiplomaticTelegrams}` | **Bridge Feedback Items**: `{_manifest.TotalBridgeFeedbackItems}`");
            sb.AppendLine();

            AppendStandings(sb);
        }
        WriteUtf8Atomic(_summaryReportPath, sb.ToString());
    }

    private void AppendJsonLine<T>(string path, T obj)
    {
        lock (_fileLock)
            AppendJsonLineLocked(path, obj);
    }

    /// <summary>Caller must hold <see cref="_fileLock"/>.</summary>
    private void AppendJsonLineLocked<T>(string path, T obj, Action? beforeWrite = null)
    {
        string line = JsonSerializer.Serialize(obj, CompactJson) + Environment.NewLine;
        if(beforeWrite==null)LedgerWriter.AppendAllText(path, line, Utf8NoBom);
        else LedgerWriter.AppendAllText(path, line, Utf8NoBom, beforeWrite);
    }

    internal static void WriteGzipJson<T>(string path, T obj) =>
        PublishGzip(path, gz => JsonSerializer.Serialize(gz, obj, PlayerArchiveJson.Write));
    internal static void WriteGzipBytes(string path, byte[] raw) => PublishGzip(path, gz => gz.Write(raw, 0, raw.Length));
    private static void PublishGzip(string path, Action<GZipStream> write)
    {
        string dir = Path.GetDirectoryName(path) ?? ".";
        string temp = Path.Combine(dir, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var fs = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var gz = new GZipStream(fs, CompressionLevel.Fastest))
                write(gz);
            ManifestFile.Publish(temp, path, OperatingSystem.IsWindows(),
                () => File.Move(temp, path, overwrite: true), Thread.Sleep);
        }
        catch
        {
            try { File.Delete(temp); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"[MatchTelemetryRecorder] Gzip temp cleanup failed for '{temp}': {e.GetType().Name}: {e.Message}");
            }
            throw;
        }
    }

    private static string SanitizeFileName(string raw)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(raw.Length);
        foreach (char c in raw)
            sb.Append(invalid.Contains(c) || char.IsWhiteSpace(c) ? '_' : c);
        return sb.ToString().Trim('_');
    }
}

public sealed partial class MatchManifestRecord
{
    public string LastLoadId { get; set; } = string.Empty;
    public string RunId { get; set; } = string.Empty;
    public DateTimeOffset StartedAtUtc { get; set; }
    public DateTimeOffset? EndedAtUtc { get; set; }
    public string Status { get; set; } = string.Empty;
    public string CompletionReason { get; set; } = string.Empty;

    public string GameId { get; set; } = string.Empty;
    public string PluginVersion { get; set; } = string.Empty;
    public MatchBuildProvenance? Build { get; set; }
    public string? SystemPromptSha256 { get; set; }
    public string? ToolCatalogSha256 { get; set; }
    public int? WorldSeed { get; set; }
    public int? WorldWidth { get; set; }
    public int? WorldHeight { get; set; }
    public bool? WorldWrap { get; set; }
    public int? NumberOfMajorEmpires { get; set; }
    public int? FirstRecordedTurn { get; set; }
    public int? LastRecordedTurn { get; set; }
    public int TotalTurnsCompleted { get; set; }

    public long TotalLlmCalls { get; set; }
    public long TotalPromptTokens { get; set; }
    public long TotalCompletionTokens { get; set; }
    public long TotalReasoningTokens { get; set; }
    public long TotalCachedTokens { get; set; }
    public long AppliedOrders { get; set; }
    public long VerifiedQueueMembers { get; set; }
    public long PendingOrders { get; set; }
    public long RejectedOrders { get; set; }
    public long TurnControlRows { get; set; }
    public long NonGameRows { get; set; }
    public long TotalCommandsExecuted { get; set; }
    public long TotalCommandsSucceeded { get; set; }
    public long TotalCommandsFailed { get; set; }
    public long TotalToolCalls { get; set; }
    public long TotalGateRejections { get; set; }
    public long TotalDiplomaticTelegrams { get; set; }
    public long TotalBridgeFeedbackItems { get; set; }

    public ArenaMatchConfig? RedactedConfig { get; set; }
    public List<EmpireSummaryDto> LatestStandings { get; set; } = new();
    public List<EmpireSummaryDto> FinalStandings { get; set; } = new();
    public string? BoundaryPauseSha256 {get;set;}
    public NativeMatchOutcome? GameResult { get; set; }
    public bool ConfirmedGameEnd { get; set; }
    public int? StandingsObservedTurn {get;set;}
    public int? StandingsObservedFrame {get;set;}
}

/// <summary>
/// v0.6.5 (TEL-016): explicit action-audit phase kinds, replacing the ambiguous magic <c>SubPhase</c> numbers.
/// Kept as constants (not an enum) so JSONL stays string-stable and old numeric <c>SubPhase</c> consumers keep working.
/// </summary>
public static class ActionAuditPhaseKind
{
    /// <summary>Interactive turn-session rounds (the normal LLM tool-calling loop).</summary>
    public const string Interactive = "Interactive";
    /// <summary>Same-turn mandatory wake-up sub-phase session (subPhaseIndex ≥ 2).</summary>
    public const string WakeUp = "WakeUp";
    /// <summary>Legacy magic SubPhase=99: Step-D turn-barrier release confirmation.</summary>
    public const string BarrierRelease = "BarrierRelease";
    /// <summary>Legacy magic SubPhase=95: wait-for-turn-advance barrier retry.</summary>
    public const string BarrierRetry = "BarrierRetry";
    /// <summary>Legacy magic SubPhase=90: deterministic engine-lock fallback command batch.</summary>
    public const string LockFallback = "LockFallback";
    /// <summary>Interactive composite written by older callers; decoded via <see cref="MatchTelemetryRecorder.InferLegacyInteractiveSubPhase"/>.</summary>
    public const string TurnSession = "TurnSession";
    /// <summary>Unknown/legacy caller.</summary>
    public const string Unknown = "Unknown";
}

public sealed class ActionAuditLine
{
    public string? ToolCallId { get; set; }
    public string? ReceiptId { get; set; }
    public DateTimeOffset TimestampUtc { get; set; }
    public int Turn { get; set; }
    /// <summary>
    /// DEPRECATED legacy composite: interactive calls wrote <c>(subPhaseIndex-1)*20+round</c>, while the arena
    /// runner wrote magic 90 (deterministic-lock fallback) / 95 (barrier retry) / 99 (barrier release).
    /// New consumers must use <see cref="Round"/>, <see cref="SubPhaseIndex"/> and <see cref="PhaseKind"/>.
    /// </summary>
    public int SubPhase { get; set; }
    /// <summary>1-based tool-calling round inside the session; -1 = not applicable (barrier/fallback rows).</summary>
    public int Round { get; set; } = -1;
    /// <summary>1-based sub-phase index (1 = main interactive session, 2+ = wake-up waves); -1 = not applicable.</summary>
    public int SubPhaseIndex { get; set; } = -1;

    /// <summary>Explicit phase kind (<see cref="ActionAuditPhaseKind"/>): Interactive/WakeUp/BarrierRelease/…</summary>
    public string PhaseKind { get; set; } = string.Empty;

    public int EmpireIndex { get; set; }
    public string ActionId { get; set; } = string.Empty;
    public string ActionType { get; set; } = string.Empty;
    public Dictionary<string, string> Parameters { get; set; } = new();
    public bool Succeeded { get; set; }
    public string Outcome { get; set; } = string.Empty;
    public bool IsTimeout { get; set; }
    public string OrderType { get; set; } = string.Empty;
    public string OrderResponse { get; set; } = string.Empty;
    public string? PostOrderResponse { get; set; }
    public byte? PostOrderResponseValue { get; set; }
    public List<string>? EngineFailureFlags {get;set;}
    public string? FailureCode {get;set;}
    public int? ValidationFrame {get;set;}
    public string? ValidationStatus {get;set;}
    public List<OrderValidationReading>? ValidationReadings {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public OwnLicenseChangeDto? ObservedLicenseChange {get;set;}
    public OwnBuyoutCompletionDto? ObservedBuyout {get;set;}
    public OwnDisbandReceiptDto? ObservedDisband {get;set;}
    public BattleCellRequest? ObservedEndRound {get;set;}
    public ObservedDeploymentEnd? ObservedEndDeployment {get;set;}
    public ObservedBattleDeath? ObservedTargetDeath {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ObservedBattleImpact? ObservedTargetImpact {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ObservedBattleMove? ObservedBattleMove {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ObservedWallBreach? ObservedWallBreach {get;set;}
    public string? ObservedPingAcknowledgement {get;set;}
    public ObservedAirMission? ObservedAirReport {get;set;}
    public string? EngagementReceipt {get;set;}
    /// <summary>Additive mirror of the execution ticket target identity for offline replay.
    /// <c>turns/execution_*.json</c> remains the primary authoritative ticket source.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? SubmittedTargetTile {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? SubmittedTargetKind {get;set;}
    public string? VerificationMessage {get;set;}
    public string? PathResultStatus {get;set;}
    public double DurationMs { get; set; }
    public string Message { get; set; } = string.Empty;
    public string? PrevHash { get; set; }
    public string? Hash { get; set; }
}

public sealed partial class ToolCallAuditLine
{
    public long? ProviderCallSequence { get; set; }
    public string? ReceiptId { get; set; }
    public int? OrderRows { get; set; }
    public DateTimeOffset TimestampUtc { get; set; }
    public int Turn { get; set; }
    public int Round { get; set; }
    public int EmpireIndex { get; set; }
    public int VerifiedActions {get;set;}
    public bool PendingVerification {get;set;}
    public PlayerOrderObservation? Observation {get;set;}
    public ToolDeliveryProof? Delivery {get;set;}
    public string ToolCallId { get; set; } = string.Empty;
    public string ToolName { get; set; } = string.Empty;
    public string ArgumentsJson { get; set; } = string.Empty;
    public bool Succeeded { get; set; }
    public string ErrorCode { get; set; } = string.Empty;
    public string TargetKey { get; set; } = string.Empty;
    public bool IsEndTurnGate { get; set; }
    public bool DegradedSoftGatePass { get; set; }
    public List<string> GateBlockingCategories { get; set; } = new();
    public double DurationMs { get; set; }
    public string StateDiffSummary { get; set; } = string.Empty;
}

public sealed record TurnObservation(int Turn,int Frame,string Status,List<EmpireSummaryDto> Empires)
{
    internal static TurnObservation? Capture(GameOverviewDto start,GameOverviewDto? now,bool following)
    {
        if (now==null)return null;
        bool terminal=!ArenaMatchRunner.IsMatchOngoing(now.EndGameStatus,now.CurrentSandboxState);
        if (string.IsNullOrEmpty(start.LoadId) || now.LoadId!=start.LoadId || now.GameId!=start.GameId ||
            !now.IsInGame || now.SandboxFrame<start.SandboxFrame ||
            (following ? now.Turn!=start.Turn+1 && !(terminal && now.Turn==start.Turn) : now.Turn!=start.Turn) ||
            !now.MajorEmpires.Select(e=>e.EmpireIndex).Order().SequenceEqual(start.MajorEmpires.Select(e=>e.EmpireIndex).Order()))
            throw new InvalidDataException("Turn observation does not match the opening session, seat set or clock.");
        return new(now.ReadTurn(),now.ReadFrame(),now.EndGameStatus??"",now.MajorEmpires);
    }
}

public sealed class TurnMetricLine
{
    public bool? Played {get;set;}
    public int? OpeningFrame {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CombatWaitEvidence? BeforeReadyWait {get;set;}
    public TurnObservation? BeforeRelease {get;set;}
    public TurnObservation? Following {get;set;}
    public DateTimeOffset TimestampUtc { get; set; }
    public int Turn { get; set; }
    public double TurnElapsedMs { get; set; }
    public int TurnPromptTokens { get; set; }
    public int TurnCompletionTokens { get; set; }
    public int TurnReasoningTokens { get; set; }
    public string EndGameStatus { get; set; } = string.Empty;
    public List<EmpireSummaryDto> Empires { get; set; } = new();

    // v0.6.5 (TEL-010/TEL-017): per-turn aggregates of llm_calls.jsonl observability fields.
    public int LlmCallCount { get; set; }
    public int GuardLevel { get; set; }
    public int PromptChars { get; set; }
    public int ContinuationChars { get; set; }
    public int ContinuationRawChars { get; set; }
    public int ContinuationTokens { get; set; }
    public int RoundCapAutoFinalizedSessions { get; set; }
    public List<int> RoundCapAutoFinalizedEmpires { get; set; } = new();
}
