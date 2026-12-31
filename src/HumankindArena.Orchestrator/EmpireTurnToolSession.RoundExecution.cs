using System.Diagnostics;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public sealed partial class EmpireTurnToolSession
{
    private readonly FinalBatchObservations _finalObservations=new();
    internal EarlierMoveGoal EarlierGoals {get;}=new();
    private SameTurnQueueNote? _queueSource;

    internal static bool IsManualTacticalActionType(string? actionType) =>
        actionType is "battle_tactical" or "confirm_battle" or "retreat_battle"
            or "acknowledge_battle_result" or "battle_surrender" or "manage_siege";

    private static TrialReplies.TacticalContinuationReceipt? TryCaptureTacticalReceipt(
        ToolSessionContext ctx,
        int turn,
        int empireIndex,
        int totalRounds,
        long callSequence,
        LlmToolCall tc,
        ToolProcessOutcome outcome,
        string? receiptId)
    {
        if (ctx.InputClosed || !outcome.Succeeded || string.IsNullOrEmpty(receiptId) ||
            outcome.AuditedActions.Count == 0 ||
            tc.Name is not ("battle_command" or "siege_command"))
            return null;
        TrialReplies.TacticalContinuationReceipt? captured = null;
        foreach (var (cmd, res) in outcome.AuditedActions)
        {
            if (!IsManualTacticalActionType(cmd.ActionType) ||
                !res.Succeeded || res.IsTimeout ||
                res.OrderResponse != "Valid" || res.PostOrderResponse != "Valid" ||
                OrderAudit.Kind(res) != OrderAudit.Applied ||
                !cmd.Parameters.TryGetValue("battleGuid", out string? rawGuid) ||
                !ulong.TryParse(rawGuid, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out ulong battleGuid) ||
                battleGuid == 0UL ||
                string.IsNullOrWhiteSpace(cmd.ActionId))
                return null;
            if (captured != null && captured.BattleGuid != battleGuid)
                return null;
            captured = new TrialReplies.TacticalContinuationReceipt(
                Schema: 1,
                GameId: outcome.UpdatedView.Meta.GameId ?? string.Empty,
                LoadId: outcome.UpdatedView.Meta.LoadId ?? string.Empty,
                Turn: turn,
                Seat: empireIndex,
                BattleGuid: battleGuid,
                SandboxFrame: outcome.UpdatedView.Meta.SandboxFrame,
                TotalRounds: totalRounds,
                CallSequence: callSequence,
                ToolCallId: tc.Id,
                ReceiptId: receiptId,
                ActionType: cmd.ActionType,
                ActionId: cmd.ActionId,
                OrderResponse: res.OrderResponse,
                PostOrderResponse: res.PostOrderResponse,
                Outcome: OrderAudit.Applied,
                MandatoryBlockerSignature: string.Empty);
        }
        return captured;
    }

    private ToolCallAuditLine RecordNonTerminalResultCore(
        LlmToolCall tc,
        ToolProcessOutcome outcome,
        double elapsedMs,
        int round,
        int subPhaseIndex,
        bool isWakeUpSubPhase,
        int maxRounds,
        long callSequence,
        EmpireTurnSessionResult sessionResult,
        Dictionary<string, string> toolFeedbackById,
        ToolDeliveryProof.FirstPanelFailure.Batch panelErrors,
        ref bool anyActionFailedInThisRound,
        EmpireCompleteHumanView? toolInput, string? inputError)
    {
        _closing?.ObserveTool(tc, outcome);
        _finalObservations.Observe(callSequence,_empireIndex,_turn,tc.Name,toolInput,outcome);
        if (!isWakeUpSubPhase && round == maxRounds)
            sessionResult.FinalFacts.Observe(_empireIndex, tc.Name, toolInput, outcome);
        bool expiredAfterReady=isWakeUpSubPhase && _ctx.AfterReady && _ctx.TurnAdvanced && !_ctx.InactiveFrame.HasValue;
        string? localError=elapsedMs==0 ? inputError : null;
        toolFeedbackById[tc.Id] = FramePlayerPanel(tc, toolInput, outcome.Feedback)
            + _readFeedback.ObserveCommitted(tc, outcome, toolInput,expiredAfterReady,localError)
            + _readFeedback.Recheck(tc,outcome.Succeeded,outcome.Feedback,round,_empireIndex,_turn,toolInput,outcome.UpdatedView);
        bool pending = outcome.AuditedActions.Any(x => OrderAudit.Kind(x.Res) == OrderAudit.Pending);
        int verified = OrderAudit.VerifiedActions(outcome.AuditedActions.Select(x => x.Res));
        string errCode = outcome.Succeeded
            ? (pending ? "PendingOrUnverified" : outcome.ErrorCode)
            : (!string.IsNullOrEmpty(outcome.ErrorCode) ? outcome.ErrorCode : ToolSessionContext.ExtractErrorCode(outcome.Feedback));
        string brief=pending && !isWakeUpSubPhase && subPhaseIndex==1 && inputError==null && outcome.ReadAlert!=null
            ? SimulationOrderToolHandler.PendingMoveBrief(tc,toolInput,outcome,_empireIndex,_turn) : outcome.Feedback;
        if (!pending && !isWakeUpSubPhase && subPhaseIndex==1 && inputError==null && tc.Name=="found_outpost" &&
            errCode=="SettlementCursorUnconfirmed")
            brief=SimulationOrderToolHandler.SiteRejectionBrief(tc,toolInput,outcome,_empireIndex,_turn);
        string? routeHistory=null;
        if (!isWakeUpSubPhase && subPhaseIndex==1 && inputError==null && !outcome.Succeeded &&
            tc.Name is ("found_outpost" or "army_transfer"))
            brief=SimulationOrderToolHandler.ArmyOrderSummaries(tc,toolInput,outcome,_ctx,round,toolFeedbackById[tc.Id],out routeHistory) ?? brief;
        bool trackPreview=outcome.PreviewIssue!=null && !isWakeUpSubPhase && subPhaseIndex==1 && !_ctx.InputClosed && !_ctx.LastRefreshFailed;
        if ((!trackPreview || outcome.Succeeded) && !_ctx.RecordBatchRejection(callSequence,subPhaseIndex,round,toolInput,outcome,expiredAfterReady,localError))
        {
            // Only the carry-over reminder changes. Preserve the signed body and the audit excerpt.
            string history = EarlierGoals.Record(tc,toolInput,outcome,_ctx,brief,
                !pending && !isWakeUpSubPhase && subPhaseIndex==1 && inputError==null);
            if(routeHistory!=null && pending && history==outcome.Feedback)
                history=routeHistory;
            _ctx.RecordToolOutcomeForRejectionFeedback(tc.Name ?? "", outcome.TargetKey, outcome.Succeeded && !pending, errCode, history);
        }
        var toolLine = new ToolCallAuditLine
        {
            Turn = _turn,
            Round = round,
            EmpireIndex = _empireIndex,
            ProviderCallSequence = callSequence,
            Delivery = ToolDeliveryProof.Capture(toolFeedbackById[tc.Id],_empireIndex,_turn,toolInput,outcome.UpdatedView,tc.Name,tc.ArgumentsJson,outcome.Route,outcome.Range,outcome.March,tc.Id)
                ?.WithAlertPage(tc.Name,outcome,toolInput,_empireIndex,_turn,toolFeedbackById[tc.Id])
                .WithMovementAlert(tc,outcome,toolInput,_empireIndex,_turn,toolFeedbackById[tc.Id])
                .WithRouteAlert(tc,outcome,toolInput,_empireIndex,_turn,toolFeedbackById[tc.Id])
                .WithSeaForecast(outcome.SeaForecast,outcome.UpdatedView,toolFeedbackById[tc.Id])
                .WithFramedOrder(tc,outcome,toolInput,_empireIndex,_turn,toolFeedbackById[tc.Id])
                .WithPanelAlert(tc,outcome,toolInput,_empireIndex,_turn,toolFeedbackById[tc.Id]),
            ToolCallId = tc.Id,
            ToolName = tc.Name ?? string.Empty,
            ArgumentsJson = tc.ArgumentsJson ?? string.Empty,
            Succeeded = outcome.Succeeded,
            PendingVerification = pending,
            VerifiedActions = verified,
            Observation = PlayerOrderObservation.Capture(_empireIndex, _turn, toolInput, outcome),
            ErrorCode = errCode,
            TargetKey = outcome.TargetKey,
            IsEndTurnGate = false,
            DurationMs = Math.Round(elapsedMs, 2),
            StateDiffSummary = FirstLineSummary(brief, 220)
        };
        _recorder.CommitTool(toolLine, outcome.AuditedActions, subPhaseIndex, isWakeUpSubPhase ? "WakeUp" : "Interactive");
        if (trackPreview && !_recorder.PreviewIssues.Record(toolLine,toolInput,outcome,toolFeedbackById[tc.Id],toolFeedbackById.Count) && !outcome.Succeeded)
            _ctx.RecordToolOutcomeForRejectionFeedback(toolLine.ToolName, outcome.TargetKey, false, errCode, outcome.Feedback);
        _previewReads.Observe(toolLine,toolInput,outcome,toolFeedbackById.Count,
            !isWakeUpSubPhase && subPhaseIndex==1 && inputError==null && !_ctx.InputClosed && !_ctx.LastRefreshFailed);
        if (!outcome.Succeeded && tc.Name=="view_panel")
            panelErrors.Capture(_empireIndex,_turn,round,callSequence,toolFeedbackById.Count-1,
                tc,outcome,toolInput,toolLine,toolFeedbackById[tc.Id]);
        _noteWindow?.Save(toolLine,toolInput,outcome);
        _cashPass?.Observe(toolLine,toolInput,outcome);
        _recorder.PreviousMoves.Observe(toolLine,toolInput,outcome,
            !isWakeUpSubPhase && subPhaseIndex==1 && !_ctx.InputClosed && !_ctx.LastRefreshFailed);
        sessionResult.VerifiedSucceededActions += verified;
        if (!outcome.Succeeded || pending || outcome.AuditedActions.Any(a => !a.Res.Succeeded))
        {
            anyActionFailedInThisRound = true;
            sessionResult.FailedToolAttempts++;
        }
        return toolLine;
    }
    private async Task<EmpireCompleteHumanView> ExecuteParallelReadOnlyGroupAsync(
        List<LlmToolCall> groupCalls,
        EmpireCompleteHumanView currentView,
        string preReadSimultaneousAlert,
        StringBuilder roundEmittedAlertText,
        Action<LlmToolCall, ToolProcessOutcome, double, EmpireCompleteHumanView?> recordResult,
        int round,
        CancellationToken ct)
    {
        var groupSw = Stopwatch.StartNew();
        var snapshotView = currentView;
        var pendingTasks = new Task<(LlmToolCall Tc, ToolProcessOutcome Outcome, double ElapsedMs)>[groupCalls.Count];
        for (int gi = 0; gi < groupCalls.Count; gi++)
        {
            var tc = groupCalls[gi];
            if (!TryReserveNonTerminalToolDispatch(tc, snapshotView, out var spec, out var args, out var handler, out var immediateReject))
            {
                pendingTasks[gi] = Task.FromResult((tc, immediateReject!, 0.0));
            }
            else
            {
                var capturedSpec = spec!;
                var capturedArgs = args;
                var capturedHandler = handler!;
                pendingTasks[gi] = Task.Run(async () =>
                {
                    var sw = Stopwatch.StartNew();
                    var outc = await ExecuteQueryAsync(tc,capturedSpec,snapshotView,
                        ()=>capturedHandler.ExecuteAsync(_ctx, tc, capturedSpec, capturedArgs, snapshotView, ct),ct);
                    sw.Stop();
                    return (tc, outc, sw.Elapsed.TotalMilliseconds);
                }, ct);
            }
        }

        var completed = await Task.WhenAll(pendingTasks);
        groupSw.Stop();
        Console.WriteLine($"  [Tools T{_turn} E{_empireIndex} Round#{round}] ParallelReadOnlyBatch({groupCalls.Count}): completed in {groupSw.Elapsed.TotalMilliseconds:F0}ms.");

        bool attachedPreReadAlert = false;
        foreach (var (tc, rawOutcome, elapsedMs) in completed)
        {
            var outcome = rawOutcome;
            if (!attachedPreReadAlert && !string.IsNullOrEmpty(preReadSimultaneousAlert))
            {
                outcome = outcome.PrependReadAlert(preReadSimultaneousAlert);
                attachedPreReadAlert = true;
            }
            if (!ReferenceEquals(outcome.UpdatedView, snapshotView))
            {
                string midTurnAlert = _ctx.BuildSimultaneousMidTurnAlertIfChanged(outcome.UpdatedView);
                if (!string.IsNullOrEmpty(midTurnAlert))
                {
                    roundEmittedAlertText.AppendLine(midTurnAlert);
                    outcome = outcome.AppendTurnAlert(midTurnAlert);
                }
                currentView = outcome.UpdatedView;
                await RefreshWonderPlacementAsync(currentView, ct);
            }
            recordResult(tc, outcome, elapsedMs, snapshotView);
        }
        return currentView;
    }

    internal static string DeferredActionNotice(bool pending) => pending
        ? "DEFERRED [ActionErrorInSameRound]: Order verification is pending. Review the current state. Do not resubmit pending orders. Call `end_turn` again when ready."
        : "DEFERRED [ActionErrorInSameRound]: A tool failed or its effect is unverified. Review the current state before deciding whether to retry. Call `end_turn` again when ready.";

    private (bool TurnEnded, string TurnSummary) ApplyEndTurnGateResult(
        LlmToolCall pendingEndTurnCall,
        EmpireCompleteHumanView currentView,
        bool confirmed,
        EndTurnGateEvaluation gateEval,
        double gateElapsedMs,
        int round,
        int maxRounds,
        bool isWakeUpSubPhase,
        bool anyActionFailedInThisRound, bool pendingOrderInRound,
        string requestedSummary,
        long callSequence,
        EmpireTurnSessionResult sessionResult,
        Dictionary<string, string> toolFeedbackById)
    {
        if (_ctx.InputClosed) return (false, string.Empty);
        if (!gateEval.AllowedToEndTurn)
        {
            // A blocked final request permits only another explicit model decision.
            // It cannot authorize release, even if the blocker disappears meanwhile.
            sessionResult.FinalEndBlockedByLiveDecision = !isWakeUpSubPhase &&
                round == maxRounds && confirmed && gateEval.BlockingItems.Count > 0 &&
                gateEval.BlockingItems.All(x => x.IsHardEngineLock);
            toolFeedbackById[pendingEndTurnCall.Id] = gateEval.FeedbackMessage;
            _recorder.RecordToolCall(new ToolCallAuditLine
            {
                Turn = _turn,
                Round = round,
                EmpireIndex = _empireIndex,
                ProviderCallSequence = callSequence,
                Delivery = ToolDeliveryProof.Capture(toolFeedbackById[pendingEndTurnCall.Id],_empireIndex,_turn,currentView,currentView),
                ToolCallId = pendingEndTurnCall.Id,
                ToolName = "end_turn",
                ArgumentsJson = pendingEndTurnCall.ArgumentsJson ?? string.Empty,
                Succeeded = false,
                ErrorCode = confirmed ? "MandatoryDecisionsPending" : "SnapshotUnavailable",
                IsEndTurnGate = true,
                GateBlockingCategories = gateEval.BlockingItems.Select(b => $"{b.Category}:{b.ReferenceId}").ToList(),
                DurationMs = Math.Round(gateElapsedMs, 2),
                StateDiffSummary = FirstLineSummary(gateEval.FeedbackMessage, 220)
            });
            return (false, string.Empty);
        }

        if (anyActionFailedInThisRound)
        {
            string deferMsg = DeferredActionNotice(pendingOrderInRound);
            toolFeedbackById[pendingEndTurnCall.Id] = deferMsg;
            _recorder.RecordToolCall(new ToolCallAuditLine
            {
                Turn = _turn,
                Round = round,
                EmpireIndex = _empireIndex,
                ProviderCallSequence = callSequence,
                Delivery = ToolDeliveryProof.Capture(toolFeedbackById[pendingEndTurnCall.Id],_empireIndex,_turn,currentView,currentView),
                ToolCallId = pendingEndTurnCall.Id,
                ToolName = "end_turn",
                ArgumentsJson = pendingEndTurnCall.ArgumentsJson ?? string.Empty,
                Succeeded = false,
                ErrorCode = "ActionErrorInSameRound",
                IsEndTurnGate = true,
                DurationMs = Math.Round(gateElapsedMs, 2),
                StateDiffSummary = deferMsg
            });
            return (false, string.Empty);
        }

        sessionResult.CalledEndTurnCleanly = true;
        sessionResult.EndTurnCallId = pendingEndTurnCall.Id;
        sessionResult.UsedSoftGateDegradation = gateEval.DegradedSoftGatePass;
        if (!string.IsNullOrWhiteSpace(requestedSummary))
        {
            EmpireStrategicMemoryStore.UpdateNotebookWithDiagnostics(
                _recorder.RunDirectory,
                currentView,
                _turn,
                turnNote: requestedSummary,
                isEndTurnSummary: true,
                finalBatch: _finalObservations.For(callSequence,currentView));
        }

        toolFeedbackById[pendingEndTurnCall.Id] = gateEval.FeedbackMessage;
        var closingGate = new ToolCallAuditLine
        {
            Turn = _turn,
            Round = round,
            EmpireIndex = _empireIndex,
            ProviderCallSequence = callSequence,
            Delivery = ToolDeliveryProof.Capture(toolFeedbackById[pendingEndTurnCall.Id],_empireIndex,_turn,currentView,currentView),
            ToolCallId = pendingEndTurnCall.Id,
            ToolName = "end_turn",
            ArgumentsJson = pendingEndTurnCall.ArgumentsJson ?? string.Empty,
            Succeeded = true,
            IsEndTurnGate = true,
            DegradedSoftGatePass = gateEval.DegradedSoftGatePass,
            GateBlockingCategories = gateEval.BlockingItems.Select(x => $"{x.Category}:{x.ReferenceId}").ToList(),
            GateDecision = EndTurnGateRecord.Capture(gateEval,isWakeUpSubPhase),
            DurationMs = Math.Round(gateElapsedMs, 2),
            StateDiffSummary = FirstLineSummary(gateEval.FeedbackMessage, 220)
        };
        _recorder.RecordToolCall(closingGate);
        if(!isWakeUpSubPhase && confirmed && !anyActionFailedInThisRound && !pendingOrderInRound)
            _noteWindow?.Close(closingGate,currentView,requestedSummary);
        if(!isWakeUpSubPhase && confirmed && !anyActionFailedInThisRound && !string.IsNullOrWhiteSpace(requestedSummary))
            _cashPass?.Release(closingGate,currentView,_finalObservations.For(callSequence,currentView));
        if(!isWakeUpSubPhase && confirmed && !string.IsNullOrWhiteSpace(requestedSummary) && _queueSource!=null)
            _recorder.SameTurnQueues.Keep(_queueSource,callSequence,currentView,_finalObservations.For(callSequence,currentView));
        return (true, requestedSummary);
    }
    private void ApplyEndOfRoundLimitFlags(
        EmpireCompleteHumanView currentView,
        LlmStreamCallResult callRes,
        LlmToolCall? pendingEndTurnCall,
        string? inputError,
        bool isWakeUpSubPhase,
        bool turnEnded,
        bool anyActionFailedInThisRound,
        int round,
        int maxRounds,
        EmpireTurnSessionResult sessionResult,
        ref int rejectedFinalBatchSize,
        TrialReplies.TacticalContinuationReceipt? finalTacticalReceipt = null)
    {
        if (!isWakeUpSubPhase && !turnEnded && round == maxRounds && pendingEndTurnCall == null &&
            !anyActionFailedInThisRound && inputError == null && callRes.ToolCalls.Count > 0 &&
            callRes.ToolCalls.All(t => ParallelSafeReadOnlyTools.Contains(t.Name)) &&
            ArenaMatchRunner.OwnBattleAtLimit(_config, currentView, _empireIndex, _turn))
            sessionResult.ManualBattleAtLimit = true;
        else if (!isWakeUpSubPhase && !turnEnded && round == maxRounds && pendingEndTurnCall == null &&
                 !anyActionFailedInThisRound && inputError == null && _config.AllowTacticalContinuationAtLimit &&
                 finalTacticalReceipt != null &&
                 ArenaMatchRunner.TryBindHeldActiveBattleForContinuation(
                     _config, currentView, _empireIndex, _turn,
                     out ulong boundBattle, out string blockerSig,
                     preferredBattleGuid: finalTacticalReceipt.BattleGuid) &&
                 finalTacticalReceipt.BattleGuid == boundBattle &&
                 finalTacticalReceipt.GameId == currentView.Meta.GameId &&
                 finalTacticalReceipt.LoadId == currentView.Meta.LoadId)
        {
            sessionResult.ManualBattleAtLimit = true;
            sessionResult.TacticalContinuationAtLimit = true;
            sessionResult.TacticalReceipt = finalTacticalReceipt with
            {
                SandboxFrame = currentView.Meta.SandboxFrame,
                MandatoryBlockerSignature = blockerSig
            };
        }

        if (!isWakeUpSubPhase && !turnEnded && round == maxRounds && anyActionFailedInThisRound &&
            inputError == null && !sessionResult.FinalEndBlockedByLiveDecision)
            rejectedFinalBatchSize = callRes.ToolCalls.Count;

        if (!isWakeUpSubPhase && !turnEnded && pendingEndTurnCall == null &&
            CanRequestClosingReply(_config, currentView, _empireIndex, _turn, round, maxRounds,
                callRes.ToolCalls.Count, inputError != null || anyActionFailedInThisRound || _ctx.LastRefreshFailed))
            sessionResult.ClosingReplyAtLimit = true;

        // A saved note is not consent. A verified outstanding draft may
        // consume an existing restricted reply wave, never a strategic turn.
        if (!isWakeUpSubPhase && !turnEnded && round == maxRounds && pendingEndTurnCall == null &&
            inputError == null && !anyActionFailedInThisRound && callRes.ToolCalls.Count == 1 &&
            callRes.ToolCalls[0].Name == "save_notes" &&
            ArenaMatchRunner.OwnDraftAtLimit(_config, currentView, _empireIndex, _turn))
            sessionResult.OpenDraftAtLimit = true;
        RecordPassiveBattleWaitState(currentView, callRes, pendingEndTurnCall, inputError, turnEnded, anyActionFailedInThisRound, round);
    }

    private async Task<EmpireCompleteHumanView> TryScheduleClosingRejectionReviewAsync(
        EmpireCompleteHumanView currentView,
        EmpireTurnSessionResult sessionResult,
        int rejectedFinalBatchSize,
        bool turnEnded,
        int maxRounds,
        CancellationToken ct)
    {
        if (turnEnded || rejectedFinalBatchSize <= 0 || sessionResult.ProviderFailed || sessionResult.ReplyExpired ||
            _ctx.InputClosed || !_config.AllowClosingReviewAfterRejection || !_config.AllowClosingReplyAtLimit)
            return currentView;

        var review = await _ctx.RefreshViewAfterMutationAsync(currentView, includeHexes: true, isSpatialMutation: false, ct, settleDelayMs: 0);
        if (!_ctx.InputClosed && !_ctx.LastRefreshFailed &&
            CanReviewRejectedResponse(_config, currentView, review, _empireIndex, _turn, sessionResult.TotalRounds, maxRounds, rejectedFinalBatchSize))
        {
            sessionResult.ClosingReviewRequired = true;
            sessionResult.ClosingReplyAtLimit = true;
            return review;
        }
        return currentView;
    }
}
