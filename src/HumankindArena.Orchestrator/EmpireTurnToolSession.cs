using System.Diagnostics;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Llm;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>Runs ordered tool batches, enforces decisions and records feedback and budget telemetry.</summary>
public sealed partial class EmpireTurnToolSession
{
    private const int DefaultMaxToolRoundsPerTurn = 14;
    /// <summary>Only contiguous reads with no file writes may run together.
    /// Actions, notes and feedback always delimit these batches.</summary>
    internal static readonly HashSet<string> ParallelSafeReadOnlyTools = new(StringComparer.OrdinalIgnoreCase)
    {
        "view_panel", "read_manual",
        "map_atlas", "map_city", "map_hex", "map_pins", "map_route",
        "army_cursor_preview", "battle_preview", "inspect_definition"
    };
    private static readonly IReadOnlyDictionary<string, ITurnToolHandler> HandlersByTool = BuildHandlerRegistry();
    private readonly int _turn;
    private readonly int _empireIndex;
    private readonly ArenaMatchConfig _config;
    private readonly OpenAiStreamingClient _llm;
    private readonly ManualRepository _manuals;
    private readonly MatchTelemetryRecorder _recorder;
    private readonly ToolSessionContext _ctx;
    private bool _replyOnly;
    private int _spentRounds;
    private readonly PlayerReadFeedback _readFeedback = new();
    private string? _interruption;
    private readonly Dictionary<string, int> _toolCallCounts = new(StringComparer.OrdinalIgnoreCase);
    internal static PromptBudgetPolicy ResolvePromptPolicy(
        PromptContextBudgetConfig? cb, LlmEndpointProfile? profile,
        int actualSystemAndToolSchemaTokens = 0)
    {
        if (cb == null)
            return PromptBudgetPolicy.Legacy80K;
        int profileOutput = profile != null ? profile.MaxOutputTokens : 0;
        int schemaReserve = Math.Max(cb.SystemAndToolSchemaReserveTokens, Math.Max(0, actualSystemAndToolSchemaTokens));
        if (cb.UseDynamicProfileBudget)
        {
            int dynamicOutputReserve = profileOutput > 0 ? profileOutput : Math.Max(0, cb.OutputReserveTokens);
            return PromptBudgetPolicy.FromDynamicProfileBudget(
                cb.ContextWindowTokens,
                cb.TargetContextUtilizationRatio,
                cb.EnableHighCapacityPromptBudget,
                dynamicOutputReserve,
                schemaReserve);
        }
        int outputReserve = Math.Max(cb.OutputReserveTokens, profileOutput);
        return PromptBudgetPolicy.FromContextWindow(
            cb.ContextWindowTokens,
            cb.TargetContextUtilizationRatio,
            cb.EnableHighCapacityPromptBudget,
            outputReserve,
            schemaReserve);
    }
    internal static string FormatSerializedRequestBudgetTag(
        int sysChars, int toolSchemaChars, int firstTurnChars,
        int continuationChars, int outputReserveTokens, PromptBudgetPolicy policy) =>
        $"budget(sys={sysChars}c,tools={toolSchemaChars}c,turn1={firstTurnChars}c,cont={continuationChars}c,outRes={outputReserveTokens}t,cap={policy.ContinuationHardBudgetChars}c,hc={policy.IsHighCapacity})";
    private DynamicToolPaletteSnapshot AvailableTools(EmpireCompleteHumanView current) =>
        SessionQuotaMenu.Show(ClosingPalette(PlayerPalette(current, _ctx.SucceededOnceGlobal,
            _config.RequireManualBattles, _replyOnly)), _toolCallCounts);

    public EmpireTurnToolSession(
        int turn, int empireIndex, ArenaMatchConfig config, BridgeApiClient bridge,
        OpenAiStreamingClient llm, ManualRepository manuals, MatchTelemetryRecorder recorder,
        IReadOnlyDictionary<int, (int EraStarsCount, int EraStarsRequired)>? publicFameEraStars = null,
        IncomingDemandProjector? demandProjector = null)
    {
        _turn = turn;
        _empireIndex = empireIndex;
        _config = config;
        _llm = llm;
        _manuals = manuals;
        _recorder = recorder;
        _ctx = new ToolSessionContext(turn, empireIndex, config, bridge, manuals, recorder, publicFameEraStars, demandProjector);
    }

    public async Task<EmpireTurnSessionResult> ExecuteInteractiveTurnAsync(
        EmpireCompleteHumanView initialView, IReadOnlyList<string>? previousTurnRejections, CancellationToken ct,
        int maxRoundsOverride = DefaultMaxToolRoundsPerTurn, int subPhaseIndex = 1, string? urgentBanner = null,
        bool isWakeUpSubPhase = false, bool requireFinalConfirmation = false, bool afterReady = false)
    {
        if (_spentRounds > 0 && (isWakeUpSubPhase || _spentRounds >= maxRoundsOverride))
            throw new InvalidDataException("The previous player session cannot resume in this phase.");
        if (_interruption != null) urgentBanner = _interruption;
        _ctx.ReplyOnlyGuidance = _replyOnly = isWakeUpSubPhase;
        _ctx.AfterReady = afterReady && _replyOnly && !requireFinalConfirmation;
        int maxRounds = Math.Max(1, maxRoundsOverride);
        var sessionResult = new EmpireTurnSessionResult { EmpireIndex = _empireIndex };
        PlayerViewBoundary.Check(initialView, _empireIndex, null, _turn);
        using var progress = new SeatTurnProgress(_recorder.RunDirectory, initialView.Meta, subPhaseIndex, isWakeUpSubPhase);
        var currentView = initialView;
        EnginePanelInspector.PruneBridgeV063ZombieSieges(currentView);
        // Historical protocols had a pre-claim preview. Live player placement is city-scoped.
        if (!PlayerViewBoundary.SupportsLiveOrders(currentView.Meta.BridgeVersion))
            await WonderPlacementEnricher.EnrichAsync(
                currentView, _ctx.Bridge, _empireIndex, _turn, _recorder.RunDirectory, ct);
        _ctx.SyncQueuedTilesFromView(currentView);
        _ctx.SeedMidTurnAlertBaseline(currentView);
        if (_ctx.ShouldSyncMapAtTurnStart)
            LiveMapDatabase.SyncEmpirePlayerMap(_recorder.RunDirectory, currentView);
        var profile = _config.ResolveProfileForEmpire(_empireIndex);
        var cb = _config.ContextBudget;
        int visibleTurnLimit = _config.ExposeMatchMaxTurnsToLlm ? _config.MaxTurns : 0;
        string? endGameConditions = LlmResponseParser.PlayerRules(currentView);
        var initialPalette = AvailableTools(currentView);
        _ctx.EnglishEmpireName = OfficialEnglishLocalization.ToPureEnglishName(currentView.Meta.EmpireName, currentView.EraAndCulture.CurrentFactionName);
        string sysPrompt = LlmResponseParser.BuildToolCallingSystemPrompt(_empireIndex, _ctx.EnglishEmpireName, visibleTurnLimit, currentView.Meta.NumberOfMajorEmpires, endGameConditions);
        sysPrompt += "\nQueue and idle reminders are advisory. You may leave them idle. " +
            "A turn requires your explicit `end_turn` as the last call, with a non-empty string summary. " +
            "The host will hold unresolved player decisions even at the round limit. " +
            "Review failed or unverified actions before deciding whether to finish.";
        var (sysChars, initialToolSchemaChars, initialSchemaTokens) = MeasureSystemAndToolOverhead(sysPrompt, initialPalette.OpenAiTools);
        var promptPolicy = ResolvePromptPolicy(cb, profile, initialSchemaTokens);
        var roundBudget = ResolveSessionBudget(cb, profile, initialSchemaTokens, promptPolicy);
        promptPolicy = roundBudget.Policy;
        int effectiveOutputReserve = roundBudget.EffectiveOutputReserveTokens;
        RefreshHighCapacityExclusionReasons(initialPalette, currentView, promptPolicy);
        bool ordinaryOpening=!isWakeUpSubPhase && subPhaseIndex==1 && _spentRounds==0 && !requireFinalConfirmation && !afterReady && string.IsNullOrWhiteSpace(urgentBanner);
        BeginNotes(ordinaryOpening,profile,currentView);
        var wakeUpPrompt = isWakeUpSubPhase && HasDecisionFrame(currentView)
            ? TurnPromptAssembler.WakeUpReply(currentView, _manuals, requireFinalConfirmation, initialPalette.ExcludedToolsWithReason, promptPolicy) : null;
        var (assembledPrompt, tokenBreakdown, promptReport) = wakeUpPrompt ?? (promptPolicy.IsHighCapacity
            ? TurnPromptAssembler.AssembleWithNoteWindow(currentView, _manuals, promptPolicy, previousTurnRejections, _recorder.RunDirectory, visibleTurnLimit, _ctx.PublicFameEraStars, endGameConditions, initialPalette.ExcludedToolsWithReason,
                ordinaryOpening, _noteWindow?.Offer)
            : TurnPromptAssembler.AssembleWithReport(currentView, _manuals, previousTurnRejections, _recorder.RunDirectory, visibleTurnLimit, _ctx.PublicFameEraStars, endGameConditions, initialPalette.ExcludedToolsWithReason));
        string userPrompt = string.IsNullOrWhiteSpace(urgentBanner) ? assembledPrompt : $"{urgentBanner}\n\n{assembledPrompt}";
        string ownInput = ManualInputNotice(currentView, _empireIndex, _turn, _config.RequireManualBattles);
        if (ownInput.Length != 0) userPrompt += "\n" + ownInput;
        userPrompt = PlayerDecisionReadout.Append(userPrompt,_recorder,currentView,_empireIndex,_turn,isWakeUpSubPhase);
        if(!isWakeUpSubPhase && subPhaseIndex==1 && _spentRounds==0)
            userPrompt+=_recorder.PreviousMoves.Opening(currentView,_empireIndex,_turn);
        int receiptOffset=userPrompt.Length;
        using var queueNote=isWakeUpSubPhase ? _recorder.SameTurnQueues.For(currentView,_empireIndex,_turn,subPhaseIndex):null;
        if(queueNote!=null)userPrompt+="\n"+queueNote.Line+"\n";
        var receipts=new WakeToolReceipts(_recorder.SignedLevels,_recorder.PendingRoundExits,_empireIndex,_turn);
        userPrompt=receipts.Append(userPrompt,currentView,normalOpening:!isWakeUpSubPhase && subPhaseIndex==1 && _spentRounds==0);
        _recorder.ExpiredPanels.TakeSignedMoney(_empireIndex,receipts);
        var notebookClock=new MatchTelemetryRecorder.DecisionPoint.NotebookClock(ordinaryOpening);
        var messages = new List<LlmChatMessage> {
            new() { Role = "system", Content = sysPrompt }, new() { Role = "user", Content = userPrompt } };
        var moveTrail=!isWakeUpSubPhase && _spentRounds==0 && _interruption==null && cb?.EqualBudgetResearchMode==true && profile.IsXsRelay()?new MoveSegmentTrail():null;
        string latestTurnSummary = string.Empty;
        bool turnEnded = false;
        int rejectedFinalBatchSize = 0;
        var initialBattlePinIds = BattlePin.Active(currentView).Select(n => n.NotificationId).ToHashSet();
        int pinReviewRound = 0;
        DynamicToolPaletteSnapshot? cachedPalette = initialPalette;
        int cachedToolSchemaChars = initialToolSchemaChars, cachedSchemaTokens = initialSchemaTokens;
        var cachedRoundBudget = roundBudget;
        EmpireCompleteHumanView? cachedPaletteView = currentView;
        int cachedConsumedCount = _ctx.SucceededOnceGlobal.Count;
        ClosingReview? cachedClosing = _closing;
        int cachedToolCallTotal = _toolCallCounts.Values.Sum();
        NextReceiptMenu? pendingMenu=null;
        RequestBudgetCheck? previousInput=null;
        for (int round = _spentRounds + 1; round <= maxRounds && !turnEnded; round++)
        {
            bool pinReply = _replyOnly && !requireFinalConfirmation && round > 1 && MandatoryDecisionService.EvaluateSameTurnWakeUpItems(currentView).Count == 0;
            if (pinReply)
            {
                if (ShouldOfferPostResolutionBattlePinRound(currentView, initialBattlePinIds, pinReviewRound != 0, _closing != null)) pinReviewRound = round;
                else
                {
                    turnEnded = true;
                    break;
                }
            }
            if (await StopOrWaitPassiveBattleAsync(currentView, sessionResult, round, requireFinalConfirmation, messages, ct,progress) is not { } waitedView) break;
            currentView = waitedView;
            _ctx.CurrentRoundIndex = round;
            sessionResult.TotalRounds = round;
            int currentToolCallTotal = _toolCallCounts.Values.Sum();
            bool reusePalette = cachedPalette != null &&
                                ReferenceEquals(currentView, cachedPaletteView) &&
                                _ctx.SucceededOnceGlobal.Count == cachedConsumedCount &&
                                ReferenceEquals(_closing, cachedClosing) &&
                                currentToolCallTotal == cachedToolCallTotal;
            var palette = reusePalette ? cachedPalette! : AvailableTools(currentView);
            if (DynamicActionSchemaPersonalizer.MarkEarlierResearch(_ctx, ref palette) ||
                MarkPinReview(ref palette, currentView, _empireIndex, _turn, round, pinReviewRound, !_ctx.LastRefreshFailed && !_ctx.InputClosed && !_ctx.NeedsFreshViewBeforeNextMutation)) reusePalette = false;
            int roundToolSchemaChars = cachedToolSchemaChars, roundSchemaTokens = cachedSchemaTokens;
            roundBudget = cachedRoundBudget;
            if (!reusePalette)
            {
                var overhead = MeasureSystemAndToolOverhead(sysPrompt, palette.OpenAiTools);
                roundToolSchemaChars = overhead.ToolSchemaChars; roundSchemaTokens = overhead.EstimatedSystemAndToolTokens;
                roundBudget = ResolveSessionBudget(cb, profile, roundSchemaTokens);
            }
            var roundPolicy = roundBudget.Policy;
            cachedPalette = null;
            var preRet = ToolOutputContinuationCompactor.MeasureRetention(messages);
            bool toolsOnly = profile.PreserveToolHistory();
            var continuationMetrics = toolsOnly
                ? (roundPolicy.IsHighCapacity ? ToolOutputContinuationCompactor.ApplyToolOutputsOnly(messages, roundPolicy.ContinuationTriggerChars, roundPolicy.ContinuationReadOnlyTargetChars, roundPolicy.ContinuationHardBudgetChars, roundPolicy.ContinuationRecentToolOutputsKeptVerbatim, roundPolicy.ContinuationMinCompactableReadOnlyChars) : ToolOutputContinuationCompactor.ApplyToolOutputsOnly(messages))
                : (roundPolicy.IsHighCapacity ? ContinuationPromptBudget.Apply(messages, roundPolicy.ContinuationHardBudgetChars) : ContinuationPromptBudget.Apply(messages));
            var postRet = toolsOnly && continuationMetrics.CompactedEntries == 0 && continuationMetrics.RawChars == continuationMetrics.Chars
                ? preRet : ToolOutputContinuationCompactor.MeasureRetention(messages);
            var retired=ReportRemainingResponses(messages, currentView, _empireIndex, _turn, round, maxRounds, isWakeUpSubPhase, _config.RequireManualBattles,previousInput,
                !_ctx.LastRefreshFailed && !_ctx.InputClosed && !_ctx.NeedsFreshViewBeforeNextMutation && palette.ActiveToolNames.Contains("end_turn"));
            InjectRoundCapNoticeIfNeeded(messages, round, maxRounds, isWakeUpSubPhase);
            _closing?.AppendLimit(messages, round, maxRounds);
            WakeToolReceipts.KeepReceiptTail(messages,userPrompt,receiptOffset,round,maxRounds);
            userPrompt=WakeOpening(userPrompt,messages,currentView,round,subPhaseIndex,profile,roundBudget,palette,receiptOffset);
            var previousMenu=pendingMenu; pendingMenu=null; SettlementArrivalMenu.Proposal? arrival=null;
            bool cueEligible=CanShowFaith(isWakeUpSubPhase,subPhaseIndex,round,maxRounds,cb,profile);
            if(!_ctx.LastRefreshFailed && !_ctx.InputClosed && !_ctx.NeedsFreshViewBeforeNextMutation && cb?.EqualBudgetResearchMode==true && profile.IsXsRelay() &&
               (retired is {} cue ? cue.For(palette,initialView,currentView) :
                   PreviewHistoryMenu(palette,currentView,messages,round,maxRounds,subPhaseIndex) ??
                   (cueEligible?previousMenu?.Take(palette,currentView,messages,_empireIndex,_turn,round,initialView,maxRounds):null) ??
                   (pinReply?WakeRosterMenu.For(palette,initialView,currentView,_empireIndex,_turn,subPhaseIndex,round,maxRounds):null) ??
                   (ordinaryOpening && cueEligible?OpeningAdvice(palette,initialView,currentView,messages,round,maxRounds,previousInput,out arrival):null)) is {} marked)
                FitProposedMenu(sysPrompt,cb,profile,roundBudget,messages,marked,arrival,ref palette,ref roundToolSchemaChars,ref roundSchemaTokens);
            userPrompt=CashOpening(userPrompt,messages,currentView,round,subPhaseIndex,profile,roundBudget,palette,receiptOffset);
            FinishNotes(round,reusePalette,currentView,profile,roundBudget,palette,messages,ref assembledPrompt,ref userPrompt,ref receiptOffset,tokenBreakdown,ref promptReport);
            var peace=FinishOpening(ordinaryOpening,round,initialView,currentView,profile,roundBudget,palette,messages,ref userPrompt,receiptOffset,assembledPrompt,promptReport);
            if(ordinaryOpening && round==1 && peace==null) ShowSignedMoney(receipts,initialView,currentView,profile,roundBudget,palette,messages,ref userPrompt,receiptOffset,assembledPrompt,promptReport);
            var selection = (Queues: EditableQueueToolHandler.DecisionQueues.Capture(currentView), Terms: SurrenderDecision.Capture(currentView,_empireIndex,_turn));
            ReviewArmyRoutes(currentView);
            var point=notebookClock.Capture(_ctx,initialView,currentView,subPhaseIndex,isWakeUpSubPhase,messages,maxRounds);
            var tactic=OfferTactic(point,initialView,currentView,profile,roundBudget,palette,messages,receipts,receiptOffset,ref userPrompt);
            string phaseTag = isWakeUpSubPhase ? $" WakeUp(SubPhase#{subPhaseIndex})" : string.Empty;
            string budgetTag = FormatSerializedRequestBudgetTag(sysChars, roundToolSchemaChars, userPrompt.Length, continuationMetrics.Chars, effectiveOutputReserve, roundPolicy);
            Console.WriteLine($"  [LLM T{_turn} E{_empireIndex} ({currentView.EraAndCulture.CurrentFactionName}){phaseTag} Round#{round}/{maxRounds}] Calling {profile.Model} (dynamicTools={palette.ActiveToolNames.Count}, excluded={palette.ExcludedToolsWithReason.Count}, reasoning={profile.ReasoningEffort}, {budgetTag})...");
            progress.Mark(SeatTurnProgress.State.Request, round, sessionResult.VerifiedSucceededActions);
            var callRes = await _llm.CompleteBudgetedAsync(profile, messages, ct, palette.OpenAiTools, "auto", roundBudget, cb?.ContextWindowTokens, progress, HeldPost(point, initialView, currentView, round, subPhaseIndex));
            moveTrail?.Forward(callRes,messages,currentView,previousInput,maxRounds,!_ctx.InputClosed && !_ctx.LastRefreshFailed && !_ctx.NeedsFreshViewBeforeNextMutation);
            string? queueClaim=queueNote?.CloseAfterResponse(callRes);
            previousInput=callRes.BudgetCheck;
            ToolOutputContinuationCompactor.UpdateWireMetrics(messages, callRes.BudgetCheck, ref continuationMetrics, ref postRet);
            progress.Mark(SeatTurnProgress.State.Executing, round, sessionResult.VerifiedSucceededActions);
            sessionResult.PromptTokens += callRes.PromptTokens;
            sessionResult.CompletionTokens += callRes.CompletionTokens;
            sessionResult.ReasoningTokens += callRes.ReasoningTokens;
            var syntheticAuditParsed = BuildAuditParsedSummary(callRes);
            bool complete = HasCompleteCallEnvelope(callRes);
            string? inputError = ValidateOfferedCalls(callRes.ToolCalls, palette.ActiveToolNames, out var pendingEndTurnCall, out var requestedSummary);
            EnsureNonEmptyParseError(syntheticAuditParsed, callRes, complete, inputError);
            _closing?.ObserveResponse(round, callRes, syntheticAuditParsed.ParseSucceeded && pendingEndTurnCall == null);
            if (syntheticAuditParsed.ParseSucceeded) syntheticAuditParsed.TurnSummary = requestedSummary;
            string promptForAudit = BuildPromptForAudit(round, _spentRounds, userPrompt, palette, messages);
            string? originalAssistantText = callRes.Content;
            if (string.IsNullOrWhiteSpace(callRes.Content) && callRes.ToolCalls.Count > 0)
                callRes.Content = FormatToolCallsForArchive(callRes.ToolCalls);
            callRes.DecisionCandidate=complete && syntheticAuditParsed.ParseSucceeded ? point : null;
            if(callRes.DecisionCandidate!=null && inputError==null && !ct.IsCancellationRequested)BindWakeClaim(callRes,tactic);
            var audit = _recorder.RecordLlmCall(
                _turn,
                subPhase: subPhaseIndex,
                callIndexWithinTurn: ComputeCallIndexWithinTurn(subPhaseIndex, round, maxRounds, _config.PlayerRoundsPerTurn, _config.TacticalWakeUpRounds),
                _empireIndex, _ctx.EnglishEmpireName,
                currentView.EraAndCulture.CurrentFactionName, currentView.EraAndCulture.CurrentEraIndex,
                sysPrompt,
                promptForAudit,
                callRes,
                syntheticAuditParsed,
                round == 1 ? tokenBreakdown : null,
                palette,
                guardLevel: promptReport.GuardLevel,
                promptChars: assembledPrompt.Length,
                continuationChars: continuationMetrics.Chars,
                continuationRawChars: continuationMetrics.RawChars,
                continuationTokens: continuationMetrics.EstimatedTokens,
                promptSectionChars: round == 1 ? new Dictionary<string, int>(promptReport.SectionChars) : null,
                guardDemotions: round == 1 ? new List<string>(promptReport.GuardDemotions) : null,
                round: round,
                subPhaseIndex: subPhaseIndex,
                phaseKind: isWakeUpSubPhase ? "WakeUp" : "Interactive",
                previousQueueReceiptId: queueClaim!=null && complete && syntheticAuditParsed.ParseSucceeded &&
                    MatchTelemetryRecorder.ComputeAuditWireMatches(callRes,profile)==true ? queueClaim : null,
                previousRoundReceiptId: receipts.BattleId,
                previousAgreementReceiptIds: receipts.AgreementIds ?? peace?.Source(callRes,profile,complete && syntheticAuditParsed.ParseSucceeded),
                budgetTelemetry: LlmCallAuditRecord.BuildBudgetTelemetry(cb, sysChars, callRes.ToolSchemaChars, roundToolSchemaChars, roundSchemaTokens, roundBudget.EffectiveOutputReserveTokens, roundPolicy.ContinuationHardBudgetChars, preRet, postRet, roundBudget.EffectiveInputBudgetTokens, roundBudget.BudgetMode, callRes.UsageReported, callRes.PromptTokens, continuationMetrics.CompactedEntries, callRes.ParallelToolCallsWireSent, continuationMetrics.RawChars, continuationMetrics.Chars));
            LogLlmCallCompleted(round, callRes, audit);
            DeploymentBatch?.Observe(currentView,palette,audit,complete && !_ctx.InputClosed && !_ctx.LastRefreshFailed && !_ctx.NeedsFreshViewBeforeNextMutation,ct);
            _cashPass?.Bind(audit,callRes,round);
            _noteWindow?.Bind(audit,callRes);
            if (!complete)
            {
                MarkProviderPause(sessionResult,callRes);
                break;
            }
            // Only results unseen by a later successful reply may cross the turn boundary.
            receipts.Delivered();
            // The queue lease was already closed on successful provider return.
            if (callRes.ToolCalls.Count == 0)
            {
                if (round < maxRounds)
                {
                    messages.Add(new LlmChatMessage { Role = "assistant", Content = callRes.Content, ReasoningContent = callRes.ReasoningContent });
                    messages.Add(new LlmChatMessage { Role = "user", Content = "You did not invoke any tool. Use the provided function tools to inspect panels/maps or execute turn actions, then invoke `end_turn` with a concise English `summary`." });
                    continue;
                }
                break;
            }
            messages.Add(new LlmChatMessage
            {
                Role = "assistant",
                Content = profile.PreserveToolHistory() ? originalAssistantText : null,
                ReasoningContent = callRes.ReasoningContent,
                ToolCalls = SanitizeToolCallsForHistory(callRes.ToolCalls)
            });
            ToolCallAuditLine? wakeInspection=null;
            var panelErrors = new ToolDeliveryProof.FirstPanelFailure.Batch(messages[^1].ToolCalls);
            var toolFeedbackById = new Dictionary<string, string>(StringComparer.Ordinal);
            bool anyActionFailedInThisRound = false, pendingOrderInRound = false, finalRoundMixedMutation = false;
            TrialReplies.TacticalContinuationReceipt? finalTacticalReceipt = null;
            var nonTerminalCalls = callRes.ToolCalls.Take(callRes.ToolCalls.Count - (pendingEndTurnCall == null ? 0 : 1)).ToList();
            void RecordNonTerminalResult(LlmToolCall tc, ToolProcessOutcome outcome, double elapsedMs, EmpireCompleteHumanView? toolInput = null, MatchTelemetryRecorder.CheckedPreflight? checkedRefusal = null)
            {
                var committed = RecordNonTerminalResultCore(tc, outcome, elapsedMs, round, subPhaseIndex, isWakeUpSubPhase, maxRounds, audit, sessionResult, toolFeedbackById, panelErrors, ref anyActionFailedInThisRound, toolInput, inputError, checkedRefusal);
                selection.Terms.Observe(tc,outcome);
                notebookClock.Observe(_ctx,audit,callRes,committed,toolInput,outcome);
                ObserveArmyCancellation(tc,committed,toolInput,outcome,audit,callRes);
                moveTrail?.Observe(audit,committed);
                if (!isWakeUpSubPhase && tc.Name=="city_buyout") ObserveDistrict(audit,committed,toolInput,outcome,toolFeedbackById);
                if(cueEligible && round+1<maxRounds && NextReceiptMenu.Tracks(tc.Name,pendingMenu) && inputError==null &&
                   pendingEndTurnCall==null && !_ctx.InputClosed && !_ctx.LastRefreshFailed && !anyActionFailedInThisRound)
                    (pendingMenu??=new()).Observe(audit,committed,toolInput,outcome,toolFeedbackById[tc.Id],toolFeedbackById.Count-1);
                pendingOrderInRound |= committed.PendingVerification;
                if(!isWakeUpSubPhase && tc.Name=="city_queue" && outcome.Succeeded && outcome.UpdatedView is {} settled)
                    _queueSource=SameTurnQueueNote.Capture(committed.ReceiptId,audit.CallSequence,subPhaseIndex,settled,
                        _finalObservations.For(audit.CallSequence,settled),toolInput);
                if (isWakeUpSubPhase)
                    wakeInspection=ObserveWake(receipts,tc,committed,toolInput,outcome,audit,callRes,profile,round,subPhaseIndex,wakeInspection,toolFeedbackById);
                if(isWakeUpSubPhase && tc.Name=="diplomacy") RememberSignedMoney(receipts,committed,toolInput,outcome,audit,callRes,profile,round,subPhaseIndex,toolFeedbackById);
                if (!isWakeUpSubPhase && round == maxRounds && !finalRoundMixedMutation)
                {
                    if (outcome.AuditedActions.Count == 0 && ParallelSafeReadOnlyTools.Contains(tc.Name))
                        return;
                    var captured = TryCaptureTacticalReceipt(_ctx, _turn, _empireIndex, maxRounds, audit.CallSequence, tc, outcome, committed.ReceiptId);
                    if (captured == null || (finalTacticalReceipt != null && finalTacticalReceipt.BattleGuid != captured.BattleGuid))
                    {
                        finalRoundMixedMutation = true;
                        finalTacticalReceipt = null;
                    }
                    else
                    {
                        finalTacticalReceipt = captured;
                    }
                }
            }
            if (inputError != null)
            {
                foreach (var call in callRes.ToolCalls)
                {
                    RecordNonTerminalResult(call, new ToolProcessOutcome(false, inputError, new(), currentView, ToolSessionContext.InvalidBatch), 0);
                    messages.Add(new LlmChatMessage { Role = "tool", ToolCallId = call.Id, Name = call.Name, Content = toolFeedbackById[call.Id] });
                }
                continue;
            }
            _ctx.ClearBatchRejection(audit);
            var cutoff=PanelProbe(currentView,profile,round,subPhaseIndex,audit,callRes);
            var executionGroups = PartitionNonTerminalCallsIntoExecutionGroups(nonTerminalCalls);
            var battleBatch = BattleCommandBatchTracker.Create(nonTerminalCalls);
            var roundEmittedAlertText = new StringBuilder();
            bool observedThisResponse = false;
            foreach (var (isParallelReadOnly, groupCalls) in executionGroups)
            {
                string preReadSimultaneousAlert = string.Empty;
                bool readGroup = isParallelReadOnly || IsAllReadOnlyExecutionGroup(groupCalls);
                if (_ctx.InputClosed) break;
                bool liveRead = readGroup && (_ctx.AfterReady || ShouldRefreshLiveViewBeforeReadOnlyGroup(currentView, groupCalls));
                if (liveRead || (!readGroup && (!observedThisResponse || _ctx.NeedsFreshViewBeforeNextMutation)))
                {
                    bool fullMap = !readGroup || NeedsFreshHexes(groupCalls);
                    var live=await _ctx.RefreshViewAfterMutationAsync(currentView,fullMap,false,ct,0,
                        cutoff?.WhenFresh(groupCalls.Count,toolFeedbackById.Count,profile));
                    if (_ctx.InputClosed) break;
                    if (ReferenceEquals(live, currentView))
                    {
                        observedThisResponse = false;
                        foreach (var call in groupCalls)
                            RecordNonTerminalResult(call, new ToolProcessOutcome(false, ToolSessionContext.NoLiveView, new(), currentView, "SnapshotUnavailable"), 0);
                        continue;
                    }
                    observedThisResponse = fullMap;
                    preReadSimultaneousAlert = _ctx.BuildSimultaneousMidTurnAlertIfChanged(live);
                    if (!string.IsNullOrEmpty(preReadSimultaneousAlert)) roundEmittedAlertText.AppendLine(preReadSimultaneousAlert);
                    currentView = live;
                    await RefreshWonderPlacementAsync(currentView, ct);
                }
                if (isParallelReadOnly && groupCalls.Count >= 2)
                {
                    currentView = await ExecuteParallelReadOnlyGroupAsync(groupCalls, currentView, preReadSimultaneousAlert, roundEmittedAlertText,
                        (call, result, ms, input) => RecordNonTerminalResult(call, result, ms, input), round, ct);
                }
                else
                {
                    bool attachedPreReadAlert = false;
                    foreach (var tc in groupCalls)
                    {
                        if (_ctx.InputClosed) break;
                        var callSw = Stopwatch.StartNew();
                        var toolInput = currentView;
                        using var auditScope = new InterruptedTool(_ctx, tc, round, subPhaseIndex, isWakeUpSubPhase ? "WakeUp" : "Interactive", audit.CallSequence);
                        var outcome = battleBatch.TryHalt(tc, currentView) ?? await DispatchNonTerminalToolAsync(tc, currentView, selection.Queues, selection.Terms, ct);
                        callSw.Stop();
                        var checkedRefusal = !isWakeUpSubPhase && subPhaseIndex==1 && outcome.ErrorCode=="OperationUnavailable" ? _recorder.CheckPreflightRefusal(_ctx,tc,toolInput,outcome) : null;
                        if (!attachedPreReadAlert && !string.IsNullOrEmpty(preReadSimultaneousAlert))
                        {
                            outcome = outcome.PrependReadAlert(TenetNotice.Annotate(
                                preReadSimultaneousAlert,tc,outcome,toolInput,_empireIndex,_turn));
                            attachedPreReadAlert = true;
                        }
                        if (!ReferenceEquals(outcome.UpdatedView, currentView))
                        {
                            string midTurnAlert = _ctx.BuildMidTurnAlert(outcome.UpdatedView, IsSelfArmyRemovalTool(tc),
                                new TurnEconomicChanges.Completed(tc, outcome, toolInput));
                            if (!string.IsNullOrEmpty(midTurnAlert))
                            {
                                roundEmittedAlertText.AppendLine(midTurnAlert);
                                outcome = outcome.AppendTurnAlert(midTurnAlert);
                            }
                        }
                        (outcome, currentView, bool refreshWonders) = FinalizeSequentialToolView(_ctx, readGroup, toolInput, outcome, ref observedThisResponse);
                        outcome = battleBatch.RecordOutcome(tc, outcome, currentView);
                        if(tc.Name=="grievance" && callRes.ToolCalls.Count==1 && !ct.IsCancellationRequested)
                            outcome=auditScope.WithMoneyRequests(tc,audit.CallSequence,toolInput,currentView,outcome);
                        auditScope.Completed();
                        RecordNonTerminalResult(tc, outcome, callSw.Elapsed.TotalMilliseconds, toolInput, checkedRefusal);
                        if (refreshWonders) await RefreshWonderPlacementAsync(currentView, ct);
                    }
                }
            }
            if (pendingEndTurnCall != null && !_ctx.InputClosed)
            {
                var gateSw = Stopwatch.StartNew();
                var livePreEndView = await _ctx.RefreshViewAfterMutationAsync(currentView, includeHexes: true, isSpatialMutation: false, ct, settleDelayMs: 0);
                bool confirmed = !ReferenceEquals(livePreEndView, currentView) && HasDecisionFrame(livePreEndView);
                _ctx.ObserveQuietInbox(confirmed ? livePreEndView : null);
                if (confirmed)
                {
                    currentView = livePreEndView;
                    if (!PlayerViewBoundary.SupportsLiveOrders(currentView.Meta.BridgeVersion))
                        WonderPlacementEnricher.ApplyCachedResults(currentView, _empireIndex, _turn, _recorder.RunDirectory);
                }
                var gateEval = confirmed
                    ? MandatoryDecisionService.EvaluateEndTurnGate(currentView, round, requestedSummary, ignoreSoftGates: true)
                    : new EndTurnGateEvaluation { AllowedToEndTurn = false, FeedbackMessage = ToolSessionContext.NoLiveView };
                gateSw.Stop();
                (bool ended, string sum) = ApplyEndTurnGateResult(pendingEndTurnCall, currentView, confirmed, gateEval, gateSw.Elapsed.TotalMilliseconds, round, maxRounds, isWakeUpSubPhase, anyActionFailedInThisRound, pendingOrderInRound, requestedSummary, audit.CallSequence, sessionResult, toolFeedbackById);
                if (ended)
                {
                    turnEnded = true;
                    latestTurnSummary = sum;
                }
            }
            if (_ctx.InputClosed)
            {
                foreach (var stale in callRes.ToolCalls.Where(t => !toolFeedbackById.ContainsKey(t.Id)))
                    RecordNonTerminalResult(stale, new ToolProcessOutcome(false, _ctx.StopMessage, new(), currentView, _ctx.InactiveFrame.HasValue ? "SeatNoLongerActive" : "TurnAdvancedBeforeDispatch"), 0);
                sessionResult.ReplyExpired = _ctx.TurnAdvanced;
                if(sessionResult.ReplyExpired && !_ctx.InactiveFrame.HasValue)cutoff?.Keep(currentView,profile,callRes,audit,toolFeedbackById);
                break;
            }
            if(anyActionFailedInThisRound || pendingOrderInRound || _ctx.LastRefreshFailed || _ctx.NeedsFreshViewBeforeNextMutation)
                pendingMenu=null;
            foreach (var origTc in callRes.ToolCalls)
                messages.Add(new LlmChatMessage { Role = "tool", ToolCallId = origTc.Id, Name = origTc.Name, Content = toolFeedbackById[origTc.Id], FirstError = panelErrors.Find(origTc.Id) });
            ApplyEndOfRoundLimitFlags(currentView, callRes, pendingEndTurnCall, inputError, isWakeUpSubPhase, turnEnded, anyActionFailedInThisRound, round, maxRounds, sessionResult, ref rejectedFinalBatchSize, finalRoundMixedMutation ? null : finalTacticalReceipt);
            if (!turnEnded && round < maxRounds && messages.Count > 0 && messages[^1].Role == "tool")
            {
                var nextPalette = AvailableTools(currentView);
                var (_, nextToolSchemaChars, nextSchemaTokens) = MeasureSystemAndToolOverhead(sysPrompt, nextPalette.OpenAiTools);
                cachedPalette = nextPalette;
                cachedToolSchemaChars = nextToolSchemaChars; cachedSchemaTokens = nextSchemaTokens;
                cachedRoundBudget = ResolveSessionBudget(cb, profile, nextSchemaTokens);
                cachedPaletteView = currentView;
                cachedConsumedCount = _ctx.SucceededOnceGlobal.Count;
                cachedClosing = _closing;
                cachedToolCallTotal = _toolCallCounts.Values.Sum();
                string? mountNotice = FormatNewlyMountedToolsNotice(palette, nextPalette, currentView, roundEmittedAlertText.ToString());
                if (!string.IsNullOrEmpty(mountNotice)) messages[^1].Content = (messages[^1].Content ?? string.Empty).TrimEnd() + "\n" + mountNotice;
                moveTrail?.Placed(messages,mountNotice);
                pendingMenu?.Placed(messages,mountNotice);
            }
        }
        currentView = await TryScheduleClosingRejectionReviewAsync(currentView, sessionResult, rejectedFinalBatchSize, turnEnded, maxRounds, ct);
        if (!turnEnded && !sessionResult.ProviderFailed && !sessionResult.ReplyExpired && sessionResult.TotalRounds >= maxRounds)
            Console.WriteLine($"  [Session T{_turn} E{_empireIndex}] Round budget exhausted. No end_turn generated.");
        sessionResult.InactiveFrame ??= _ctx.InactiveFrame;
        if (!sessionResult.ReplyExpired && !sessionResult.InactiveFrame.HasValue && _ctx.ShouldSyncMapAtTurnEnd && (!_ctx.ShouldSyncMapOnEveryMutation || !_ctx.SpatialStateMutatedThisTurn))
            LiveMapDatabase.SyncEmpirePlayerMap(_recorder.RunDirectory, currentView);
        _closing?.Finish(sessionResult, currentView, _toolCallCounts, maxRounds, _ctx.LastRefreshFailed || _ctx.InputClosed);
        if (!sessionResult.ReplyExpired && !sessionResult.InactiveFrame.HasValue)
            FinishWake(receipts,allowMove:isWakeUpSubPhase && subPhaseIndex>1 && !sessionResult.ProviderFailed &&
                !_ctx.LastRefreshFailed && !_ctx.InputClosed);
        progress.Complete(sessionResult, turnEnded);
        sessionResult.TurnSummary = latestTurnSummary;
        sessionResult.UnrecoverableRejections.AddRange(_ctx.CollectTopUnrecoverableRejections(maxItems: 5));
        return sessionResult;
    }
}
