using System.Diagnostics;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Same-turn mandatory wake-up loop, turn-advance polling, reply-phase eligibility guards,
/// and match-end publishing helpers extracted from <see cref="ArenaMatchRunner"/> (MR02 P1-5).
/// </summary>
public sealed partial class ArenaMatchRunner
{
    // A simultaneous battle can start exactly as a model tries to end its final
    // strategic round. Allow the *same* player to answer only mandatory items and
    // submit end_turn again, inside the existing wave budget. No extra free turn.
    internal static bool CanFinishInReplyPhase(ArenaMatchConfig config,EmpireTurnSessionResult result) =>
        ComputeEffectiveWakeUpWaveCap(config)>0 &&
        (result.FinalEndBlockedByLiveDecision ||
            result.ClosingReplyAtLimit && config.AllowClosingReplyAtLimit &&
            config.RequireModelDecisions && config.MaxSameTurnWakeUpWaves>0 ||
            result.OpenDraftAtLimit && config.RequireModelDecisions &&
            config.MaxSameTurnWakeUpWaves>0 ||
            result.ManualBattleAtLimit && (!result.TacticalContinuationAtLimit || config.AllowTacticalContinuationAtLimit) &&
            config.RequireManualBattles && config.EnableTacticalBattles && config.MaxTacticalWakeUpWaves>0) &&
        !result.CalledEndTurnCleanly && !result.ProviderFailed && !result.ReplyExpired && !result.InactiveFrame.HasValue &&
        result.PromptTokens>0 && result.TotalRounds==Math.Clamp(config.PlayerRoundsPerTurn,1,100);

    internal static bool OwnDraftAtLimit(ArenaMatchConfig config,EmpireCompleteHumanView? v,int seat,int turn)
    {
        if(!config.RequireModelDecisions || config.MaxSameTurnWakeUpWaves<=0 ||
            ComputeEffectiveWakeUpWaveCap(config)<=0 || v?.Meta?.EmpireIndex!=seat || v.Meta.Turn!=turn ||
            v.Meta.IsReady!=false || !v.Meta.IsAlive || string.IsNullOrEmpty(v.Meta.LoadId) ||
            !EmpireTurnToolSession.HasDecisionFrame(v) || v.UnavailableSections.Count!=0 ||
            !PlayerViewBoundary.SupportsLiveOrders(v.Meta.BridgeVersion))return false;
        foreach(var s in v.Diplomacy.SurrenderPropositions)
        {
            if(!SurrenderSelection.IsDraft(s) || s.EmpireToFill!=seat || s.ReceivesEdits!=true ||
                s.WinnerEmpireIndex!=seat && s.LoserEmpireIndex!=seat)continue;
            int other=s.WinnerEmpireIndex==seat ? s.LoserEmpireIndex : s.WinnerEmpireIndex;
            if(other==seat || !DiplomaticViewerRules.KnowsMajor(v.Meta,other) ||
                !v.Meta.MandatoryTurnBlockers.Any(x=>x.Category=="SurrenderTerms" &&
                    x.ReferenceId==other.ToString(System.Globalization.CultureInfo.InvariantCulture)))continue;
            string op=SurrenderSelection.ForceSlot(s)?"force":"propose";
            if(MandatoryDecisionService.EvaluateSameTurnWakeUpItems(v).Any(x=>x.Category=="SurrenderDraft" &&
                x.ReferenceId==$"{other}:Draft:{op}"))return true;
        }
        return false;
    }

    internal static bool TryBindActiveBattleAtLimit(
        ArenaMatchConfig cfg, EmpireCompleteHumanView? v, int seat, int turn,
        out ulong battleGuid, out string blockerSig, ulong preferredBattleGuid = 0UL)
    {
        battleGuid = 0UL;
        blockerSig = string.Empty;
        if (!(cfg.RequireModelDecisions && cfg.RequireManualBattles && cfg.EnableTacticalBattles &&
              cfg.MaxTacticalWakeUpWaves > 0 && ComputeEffectiveWakeUpWaveCap(cfg) > 0 &&
              v?.Meta?.EmpireIndex == seat && v.Meta.Turn == turn && v.Meta.IsReady == false &&
              EmpireTurnToolSession.HasDecisionFrame(v) && v.UnavailableSections?.Count == 0))
            return false;
        var matches = v.Military.ActiveBattles.Where(b =>
            b != null && b.BattleGuid != 0UL &&
            (preferredBattleGuid == 0UL || b.BattleGuid == preferredBattleGuid) &&
            b.ViewerTurn?.EmpireIndex == seat && b.ViewerTurn.RequireManualBattles &&
            b.ViewerTurn.PlayerControlEnabled && TacticalRules.IsOurPhase(b, seat) &&
            v.Meta.MandatoryTurnBlockers.Any(x => x.Category == "ActiveBattle" &&
                x.ReferenceId == b.BattleGuid.ToString(System.Globalization.CultureInfo.InvariantCulture))).ToList();
        if (preferredBattleGuid != 0UL ? matches.Count != 1 : matches.Count == 0) return false;
        battleGuid = matches[0].BattleGuid;
        blockerSig = $"ActiveBattle:{battleGuid.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
        return true;
    }

    internal static bool OwnBattleAtLimit(ArenaMatchConfig cfg, EmpireCompleteHumanView? v, int seat, int turn) =>
        TryBindActiveBattleAtLimit(cfg, v, seat, turn, out _, out _);

    // Held-battle continuation binds a seat waiting on an active manual battle blocker
    // even when IsOurPhase is false (ContenderRoundAcknowledge, opponent-turn ContenderRound,
    // waiting Deployment, ResultAcknowledge). Immediate tactical tool permission stays
    // strictly gated by TacticalRules.IsOurPhase / TacticalGuard.InputBound / CurrentCombatInput.
    internal static bool TryBindHeldActiveBattleForContinuation(
        ArenaMatchConfig cfg, EmpireCompleteHumanView? v, int seat, int turn,
        out ulong battleGuid, out string blockerSig, ulong preferredBattleGuid = 0UL)
    {
        battleGuid = 0UL;
        blockerSig = string.Empty;
        if (!(cfg.RequireModelDecisions && cfg.RequireManualBattles && cfg.EnableTacticalBattles &&
              cfg.MaxTacticalWakeUpWaves > 0 && ComputeEffectiveWakeUpWaveCap(cfg) > 0 &&
              v?.Meta?.EmpireIndex == seat && v.Meta.Turn == turn && v.Meta.IsReady == false &&
              v.Meta.IsAlive && !string.IsNullOrEmpty(v.Meta.GameId) && !string.IsNullOrEmpty(v.Meta.LoadId) &&
              EmpireTurnToolSession.HasDecisionFrame(v) && v.UnavailableSections?.Count == 0))
            return false;
        var matches = v.Military.ActiveBattles.Where(b =>
            b != null && b.BattleGuid != 0UL && !b.IsFinished &&
            (preferredBattleGuid == 0UL || b.BattleGuid == preferredBattleGuid) &&
            TacticalGuard.Participant(b, seat) &&
            b.ViewerTurn != null && b.ViewerTurn.EmpireIndex == seat &&
            b.ViewerTurn.BattleState == b.BattleState &&
            b.ViewerTurn.OwnContenderVerified == true &&
            b.ViewerTurn.RequireManualBattles &&
            b.ViewerTurn.PlayerControlEnabled &&
            b.ViewerTurn.ForceAIControl == false &&
            !MandatoryDecisionService.IsMultiTurnNonBlockingBattleState(b.BattleState) &&
            v.Meta.MandatoryTurnBlockers.Any(x => x.Category == "ActiveBattle" &&
                x.ReferenceId == b.BattleGuid.ToString(System.Globalization.CultureInfo.InvariantCulture))).ToList();
        if (preferredBattleGuid != 0UL ? matches.Count != 1 : matches.Count == 0) return false;
        battleGuid = matches[0].BattleGuid;
        blockerSig = $"ActiveBattle:{battleGuid.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
        return true;
    }

    internal static bool MayRecheckLateInput(int spent,int limit,bool permitted,string signature,string? tried,int prior)
        => permitted && spent<limit && spent!=prior && !string.IsNullOrWhiteSpace(signature) &&
            !string.Equals(signature,tried,StringComparison.OrdinalIgnoreCase);

    private const string ProviderPauseDetail =
        "Automatic same-player resume blocked on ambiguous post-send HTTP=0 pauses; resume only after verifying recoverable pre-connect/retryable failure.";

    internal static string FormatProviderPauseDetail(EmpireTurnSessionResult result)
    {
        string stage = string.IsNullOrWhiteSpace(result.ProviderFailureStage) ? "unknown" : result.ProviderFailureStage;
        if (result.ProviderFailureHttpStatus==0 && stage=="BudgetPreflight" && result.ProviderFailureAttempts==0)
            return "Local request budget stopped the call before sending (attempts=0, stage=BudgetPreflight). A same-build continuation requires verified input-limit evidence and a remaining round.";
        if(result.ProviderFailureHttpStatus==409)
            return $"Provider request failed (HTTP=409, attempts={result.ProviderFailureAttempts}, stage={stage}). This status does not allow trial resume or establish earlier service usage.";
        if(result.RetryHold is {} held && held.Status==result.ProviderFailureHttpStatus && held.Attempt==result.ProviderFailureAttempts)
            return held.Note+" No game commands dispatched for this response."+
                (held.Status==0?" This ambiguous attempt does not allow trial resume.":
                    " Explicit --resume-trial remains subject to all existing checks and cooldowns.");
        if (result.ProviderFailureHttpStatus is int code && code > 0)
            return $"Provider request failed (HTTP={code}, attempts={result.ProviderFailureAttempts}, stage={stage}). Automatic same-player resume requires verifying a recoverable pre-connect or retryable status failure.";
        if (result.ProviderFailureHttpStatus == 0 && string.Equals(stage, "RequestTimeout", StringComparison.Ordinal))
            return $"Provider request failed (HTTP=0, attempts={result.ProviderFailureAttempts}, stage=RequestTimeout). Request timed out before any response headers arrived; resume once zero tool calls/orders are verified for that call.";
        if (result.ProviderFailureHttpStatus == 0)
            return $"Provider request failed (HTTP=0, attempts={result.ProviderFailureAttempts}, stage={stage}). {ProviderPauseDetail}";
        return $"Provider request failed (HTTP=unknown, attempts={result.ProviderFailureAttempts}, stage={stage}). Automatic same-player resume requires verifying a recoverable pre-connect or retryable status failure.";
    }

    internal static string FormatPlayerPauseMessage(int turn, int seat, string? pauseDetail = null) =>
        pauseDetail != null
            ? $"Unresolved player decision at T{turn} E{seat}. {pauseDetail} Turn barrier retained without a substitute choice."
            : $"Unresolved player decision at T{turn} E{seat}. Turn barrier retained without a substitute choice.";

    private sealed class PlayerInputRequiredException(int turn, int seat, string? pauseDetail = null)
        : Exception(FormatPlayerPauseMessage(turn, seat, pauseDetail));

    /// <summary>
    /// Coordinated Multi-Wave Same-Turn Mandatory Wake-Up loop:
    /// After Step A+B main turn sessions finish (while LlmTurnBarrierController still holds Turn T open),
    /// inspects every alive LLM empire for strictly Category A (vanilla HUMANKIND same-turn engine-mandatory) items
    /// triggered mid-turn by other empires (e.g. incoming/countered Agreements, Treaties, Consulate offers, Gifts,
    /// Surrender terms, Leverage-Enforced Demands, active non-Siege battles, Narrative Events, Osmosis).
    /// Multi-turn deferrable items (normal Demands, Grievances, Congress votes, Passive Sieges, Paused battles)
    /// are NEVER woken up here and surface cleanly on the next turn instead.
    /// Supports chained counter-proposal waves (e.g. Wave 1: E0 counters E1 -> Wave 2: E1 wakes up to respond)
    /// with per-empire signature deduplication to prevent infinite retry loops. A blocked seat pauses the run.
    /// </summary>
    private async Task<bool> RunSameTurnMandatoryWakeUpWavesAsync(
        int turn,
        List<EmpireSummaryDto> aliveLlmEmpires,
        MatchTelemetryRecorder recorder,
        SameTurnInputState inputs,
        Action<int, int, int> addTokens,
        CancellationToken ct,bool afterReady=false)
    {
        int maxWaves = ReplyAllowance(_config);
        int regularWaves = ComputeEffectiveWakeUpWaveCap(_config);
        int tacticalWaves = ComputeTacticalWakeUpWaveCap(_config);
        var lastWakeSignatureByEmpire = inputs.Last;

        int[] replySeats=aliveLlmEmpires.Select(e=>e.EmpireIndex).ToArray();
        ReplyFrame? previous=null;
        int lastRecheck=-1;
        var inactive=new HashSet<int>();
        // Acknowledge can finish between the initial per-seat pass and the
        // final barrier check. Revisit only a newly actionable signature. A
        // repeated pass must spend a real wave before it can loop again.
    CheckReplies:
        for (int wave = inputs.Waves+1; wave <= maxWaves && !ct.IsCancellationRequested; wave++)
        {
            var curOv=previous=await ReplyFrame.CaptureAsync(_bridge,turn,replySeats,previous,
                afterReady && inputs.PendingEnd.Count==0,ct);
            if (curOv.Advanced)return true;

            var wakeTargets = new List<(EmpireSummaryDto Emp, string[] Categories)>();
            foreach (var emp in aliveLlmEmpires)
            {
                if (inactive.Contains(emp.EmpireIndex) || curOv.Seats[emp.EmpireIndex] is not {} probe ||
                    SelectWake(curOv,probe,emp.EmpireIndex,turn,inputs,afterReady,regularWaves,tacticalWaves)==null)continue;
                wakeTargets.Add((emp,probe.Categories));
            }

            if (wakeTargets.Count == 0)
                break;

            string summaryTags = string.Join(", ", wakeTargets.Select(w =>
                $"E{w.Emp.EmpireIndex}=[{string.Join(",", w.Categories)}]"));
            Console.WriteLine($"  [WakeUp T{turn} Wave#{wave}/{maxWaves}] Checking {wakeTargets.Count} candidate seat(s) for same-turn replies: {summaryTags}");

            ct.ThrowIfCancellationRequested();
            int subPhaseIndex = 1 + wave;
            int maxParallel = Math.Clamp(_config.MaxParallelLlmCalls, 1, Math.Max(1, wakeTargets.Count));
            var confirmed=new System.Collections.Concurrent.ConcurrentBag<int>();
            var expired=new System.Collections.Concurrent.ConcurrentBag<int>();
            var attempted=new System.Collections.Concurrent.ConcurrentDictionary<int,WakeDispatch>();
            var skipped=new System.Collections.Concurrent.ConcurrentBag<int>();
            var observedDead=new System.Collections.Concurrent.ConcurrentBag<int>();
            using (var sem = new SemaphoreSlim(maxParallel, maxParallel))
            {
                var waveTasks = wakeTargets.Select(async target =>
                {
                    await sem.WaitAsync(ct);
                    try
                    {
                        var liveView = await _bridge.GetEmpireHumanViewAsync(target.Emp.EmpireIndex, includeHexes: true, fresh: true, ct);
                        if (liveView == null)
                            return;
                        if (liveView.Meta.Turn != turn)
                        {
                            if (afterReady && turn < int.MaxValue && liveView.Meta.Turn == turn + 1)
                            {
                                expired.Add(target.Emp.EmpireIndex);
                                return;
                            }
                            throw new InvalidDataException("Unexpected turn in fresh reply selection.");
                        }
                        if (!liveView.Meta.IsAlive)
                        {
                            observedDead.Add(target.Emp.EmpireIndex);
                            return;
                        }

                        ct.ThrowIfCancellationRequested();
                        var admission=LiveWake(curOv,liveView,target.Emp.EmpireIndex,turn,inputs,afterReady,regularWaves,tacticalWaves);
                        if(admission==null){skipped.Add(target.Emp.EmpireIndex);return;}
                        var liveItems = MandatoryDecisionService.EvaluateSameTurnWakeUpItems(liveView);
                        bool confirm=admission.Confirm;

                        string urgentBanner = confirm
                            ? (inputs.Review.Contains(target.Emp.EmpireIndex)
                                ? $"Your T{turn} final batch included failed or unverified actions. No end_turn was accepted. Review the current readings. Do not assume success or repeat unresolved orders. "
                                : inputs.NoEnd.Contains(target.Emp.EmpireIndex)
                                ? $"Your T{turn} strategic response budget has ended. You have not submitted end_turn. "
                                : inputs.Reconfirm.Contains(target.Emp.EmpireIndex)
                                ? $"Your previous end_turn for T{turn} did not produce a confirmed ready state. Check your current status. "
                                : $"Your last end_turn for T{turn} was blocked by a mandatory decision. ")+
                              "Strategic actions are closed. "+
                              "Respond only to outstanding items below. When clear, call end_turn to confirm.\n"+
                              string.Join("\n",liveItems.Select(x=>x.ShortPromptLine))
                            : MandatoryDecisionService.BuildSameTurnWakeUpBanner(turn, wave, liveItems);
                        var wakeSession = new EmpireTurnToolSession(
                            turn, target.Emp.EmpireIndex, _config, _bridge, _llm, _manuals, recorder, null, _proposalHistory[target.Emp.EmpireIndex]);
                        wakeSession.InspectInput=CheckSeatBeforeCallAsync;
                        wakeSession.DeploymentBatch=admission.Deployment;
                        if (admission.Review is {} review)
                        {
                            if (wakeSession.BeginClosingReview(review,curOv,admission.SeatRegularWave,liveView))urgentBanner=review.Banner()+urgentBanner;
                            else {skipped.Add(admission.Seat);return;}
                        }
                        ct.ThrowIfCancellationRequested();
                        if(!attempted.TryAdd(admission.Seat,admission))
                            throw new InvalidDataException("Duplicate wake dispatch.");
                        EmpireTurnSessionResult wakeRes;
                        try
                        {
                            wakeRes = await wakeSession.ExecuteInteractiveTurnAsync(
                                liveView,
                                previousTurnRejections: null,
                                ct,
                                maxRoundsOverride: admission.Rounds,
                                subPhaseIndex: subPhaseIndex,
                                urgentBanner: urgentBanner,
                                isWakeUpSubPhase: true,
                                requireFinalConfirmation:confirm,afterReady:afterReady);
                        }
                        finally
                        {
                            if(!wakeSession.BeganWakeRound)attempted.TryRemove(admission.Seat,out _);
                        }
                        if(wakeRes.InactiveFrame.HasValue)observedDead.Add(admission.Seat);
                        addTokens(wakeRes.PromptTokens, wakeRes.CompletionTokens, wakeRes.ReasoningTokens);
                        if (wakeRes.ReplyExpired)
                        {
                            expired.Add(target.Emp.EmpireIndex);
                            return;
                        }
                        if (wakeRes.ProviderFailed)
                            throw new PlayerInputRequiredException(turn, target.Emp.EmpireIndex, FormatProviderPauseDetail(wakeRes));
                        if (confirm && wakeRes.CalledEndTurnCleanly)
                        {
                            EndTurnDecision.Save(recorder.RunDirectory,liveView.Meta,wakeRes);
                            confirmed.Add(target.Emp.EmpireIndex);
                        }
                        Console.WriteLine($"  [WakeUp T{turn} Wave#{wave} E{target.Emp.EmpireIndex}] Rounds={wakeRes.TotalRounds}, VerifiedActions={wakeRes.VerifiedSucceededActions}, EndTurnClean={wakeRes.CalledEndTurnCleanly}");
                    }
                    finally
                    {
                        sem.Release();
                    }
                }).ToList();

                bool completed=false;
                try
                {
                    await Task.WhenAll(waveTasks);
                    completed=true;
                }
                finally
                {
                    // All workers have joined. Charge only the selections actually
                    // admitted, once per class, even if a peer failed or expired.
                    // Busy reads and eliminated seats still advance the bounded scan.
                    if(!attempted.IsEmpty || (completed && expired.IsEmpty && skipped.Count!=wakeTargets.Count))
                        inputs.Waves=wave;
                    var charged=attempted.Values.Select(a=>(a.Seat,a.Kind,a.SeatRegularWave)).ToArray();
                    ChargeAttemptedWakeUpWave(inputs,wave,charged,attempted.Keys.ToHashSet());
                    // In-memory probes have no journal. Their quota still advances, and
                    // a missing recorder must not replace an exception from a worker.
                    if (inputs.Waves==wave && recorder!=null) recorder.KeepWakeScan(turn,wave,charged);
                }
            }

            if (!expired.IsEmpty)
            {
                var now=await _bridge.GetOverviewAsync(fresh:true,ct);
                if (!afterReady || inputs.PendingEnd.Count!=0 || !now.IsInGame || now.Turn!=turn+1 ||
                    now.GameId!=curOv.GameId || now.LoadId!=curOv.LoadId || string.IsNullOrEmpty(now.LoadId))
                    throw new InvalidDataException("Late reply did not match the confirmed turn transition.");
                Console.WriteLine($"  [WakeUp T{turn}] Expired replies after confirmed transition to T{now.Turn}: {string.Join(",",expired.Order())}.");
                return true;
            }
            foreach (int seat in confirmed)inputs.PendingEnd.Remove(seat);
            inactive.UnionWith(observedDead);
            foreach (var t in attempted.Values)
            {
                inputs.Deployment.Commit(t.Seat,t.Deployment);
                if (t.ConsumeRetry) inputs.TacticalRetrySignature[t.Seat] = t.Signature;
                else if (!string.Equals(lastWakeSignatureByEmpire.GetValueOrDefault(t.Seat), t.Signature, StringComparison.OrdinalIgnoreCase))
                    inputs.TacticalRetrySignature.Remove(t.Seat);
                lastWakeSignatureByEmpire[t.Seat] = t.Signature;
            }
            if(skipped.Count==wakeTargets.Count)
            {
                // Every fresh view expressly declined. No call consumed this
                // subphase. Null/busy reads still use the established retry path.
                break;
            }
        }
        if (inputs.PendingEnd.Count!=0)
        {
            // Death is neither a player's vote nor an order. Require independent
            // engine and barrier agreement and never synthesize a ready marker.
            var game=await _bridge.GetOverviewAsync(fresh:true,ct);
            var authority=await ReadSeatRegisterAsync(game.GameId,game.LoadId,game.ReadFrame(),ct)
                ?? throw new PlayerInputRequiredException(turn,inputs.PendingEnd.Min(),"Seat register unavailable while checking pending end_turn confirmation.");
            foreach (int seat in inputs.PendingEnd.ToArray())
                if (ConfirmedElimination(game,authority,turn,seat))
                {
                    inputs.PendingEnd.Remove(seat);
                    inputs.Withdrawn.Add(seat);
                }
            if (inputs.PendingEnd.Count!=0)
                throw new PlayerInputRequiredException(turn,inputs.PendingEnd.Min(),"Pending end_turn confirmation remained unresolved after wake-up budget.");
        }

        // Final read before release. Re-open a changed mandatory choice only within the same player budget.
        var final=previous=await ReplyFrame.CaptureAsync(_bridge,turn,replySeats,previous,afterReady,ct);
        if (final.Advanced)return true;
        foreach (var emp in aliveLlmEmpires)
        {
            if (final.Seats[emp.EmpireIndex] is not {HardLock:true} status)continue;
            string signature=status.Signature;
            if (string.IsNullOrEmpty(signature))
                throw new InvalidDataException($"T{turn} E{emp.EmpireIndex} reports an unresolved blocker without a visible decision. No replacement order sent.");
            int seatFinalSpent=inputs.SeatRegularWaves.TryGetValue(emp.EmpireIndex,out int finalSpent)?finalSpent:0;
            var kind=ClassifySeatWakeUp(status,false,seatFinalSpent,regularWaves,inputs.TacticalWaves,tacticalWaves);
            bool allowed=!inactive.Contains(emp.EmpireIndex) && kind!=WakeUpWaveKind.None;
            if (MayRecheckLateInput(inputs.Waves,maxWaves,allowed,signature,
                inputs.Deployment.Changed(emp.EmpireIndex,status,kind) ? null :
                    lastWakeSignatureByEmpire.GetValueOrDefault(emp.EmpireIndex),lastRecheck))
            {
                lastRecheck=inputs.Waves;
                goto CheckReplies;
            }
            string cats = status.Categories.Length > 0 ? $" ({string.Join(",", status.Categories)})" : string.Empty;
            throw new PlayerInputRequiredException(turn,emp.EmpireIndex,$"Mandatory decision remained unresolved after wake-up budget{cats}.");
        }

        return false;
    }

    internal int TurnAdvancePollIntervalMs { get; set; } = 1000;

    private async Task<GameOverviewDto?> WaitForTurnAdvanceAsync(int currentTurn, List<EmpireSummaryDto> aliveLlmEmpires,
        MatchTelemetryRecorder recorder, SameTurnInputState inputs, Action<int,int,int> addTokens, CancellationToken ct)
    {
        var elapsed = Stopwatch.StartNew();
        var watch = new BattleProgressWatch(_config.TurnAdvanceTimeoutSeconds, _config.BattleInactivityTimeoutSeconds, _config.MaxBattleWaitSeconds);
        int retryCycle = 0;
        string? previousState = null;
        string lastPhaseSig = string.Empty;
        bool hadActiveBattles = false, phaseChanged = false, sawTurnFinish = false;
        while (watch.CanWait(elapsed.Elapsed.TotalSeconds) && !ct.IsCancellationRequested)
        {
            await Task.Delay(TurnAdvancePollIntervalMs, ct);
            var ov = await TryPollTurnAdvanceOverviewAsync(currentTurn, ct);
            if (ov == null) continue;
            if (!ov.IsInGame || !IsMatchOngoing(ov.EndGameStatus, ov.CurrentSandboxState) || ov.Turn == currentTurn + 1) return ov;
            if (ov.Turn != currentTurn) throw new InvalidDataException("Unexpected turn jump while awaiting the next player turn.");

            if (ov.CurrentSandboxState == "SandboxState_TurnFinish") sawTurnFinish = true;
            bool requestFresh = ShouldRequestFreshTurnAdvancePoll(
                sawTurnFinish ? "SandboxState_TurnFinish" : previousState, ov.CurrentSandboxState, hadActiveBattles, phaseChanged);
            previousState = ov.CurrentSandboxState;
            retryCycle++;
            // One side may already be ready when the other player confirms or starts a new
            // engagement. Preserve the original turn budget across both early and late replies.
            if (ShouldPollTurnAdvanceViews(ov.CurrentSandboxState, hadActiveBattles, retryCycle))
            {
                sawTurnFinish = ov.CurrentSandboxState == "SandboxState_TurnFinish";
                var group = await TryPollTurnAdvanceViewsAsync(currentTurn, aliveLlmEmpires, requestFresh, sequential: false, ct);
                if (group == null) continue;
                string sig = ActiveBattlePhaseSignature(group, currentTurn, out bool activeNow);
                phaseChanged = sig != lastPhaseSig;
                lastPhaseSig = sig;
                hadActiveBattles = activeNow;
                bool reply = false;
                foreach (var v in group)
                {
                    if (v == null || v.Meta.Turn!=currentTurn || !v.Meta.IsAlive) continue;
                    watch.ObserveLiving(elapsed.Elapsed.TotalSeconds,v,currentTurn);
                    if (MandatoryDecisionService.EvaluateSameTurnWakeUpItems(v).Count>0) reply=true;
                }
                if (reply)
                {
                    phaseChanged = true;
                    elapsed.Stop();
                    try { await RunSameTurnMandatoryWakeUpWavesAsync(currentTurn,aliveLlmEmpires,recorder,inputs,addTokens,ct,afterReady:true); }
                    finally { elapsed.Start(); }
                    continue;
                }
            }
            if (retryCycle % 15 == 0)
            {
                Console.WriteLine($"  [WaitTurn T{currentTurn}] Still waiting for Turn {currentTurn + 1} ({elapsed.Elapsed.TotalSeconds:F0}s elapsed); checking for active battles/blockers...");
                if (!requestFresh)
                {
                    var refreshed = await TryPollTurnAdvanceViewsAsync(currentTurn, aliveLlmEmpires, requestFresh: true, sequential: true, ct);
                    if (refreshed == null) continue;
                    foreach (var v in refreshed)
                        watch.ObserveLiving(elapsed.Elapsed.TotalSeconds,v,currentTurn);
                    string sig = ActiveBattlePhaseSignature(refreshed, currentTurn, out bool activeNow);
                    if (sig != lastPhaseSig) phaseChanged = true;
                    lastPhaseSig = sig;
                    hadActiveBattles = activeNow;
                }
            }
        }

        ct.ThrowIfCancellationRequested();
        throw new TimeoutException($"Turn {currentTurn} did not advance after {elapsed.Elapsed.TotalSeconds:F0}s. Turn barrier retained. No strategic AI takeover.");
    }

    private async Task<GameOverviewDto> PublishedEndAsync(GameOverviewDto signal,CancellationToken ct)
    {
        if (signal.EndGameStatus!="EndGame" && signal.CurrentSandboxState!="SandboxState_GameOver")
            throw new InvalidDataException("Unknown engine status. Match stopped without a verified game result.");
        var latest=signal;
        // The UI podium and the sandbox GameOver flag can arrive in either order.
        // Request only the operator's overview. Never resend ready or poll a player for a decision.
        for (int attempt=0;attempt<10 && NativeMatchOutcome.Published(latest)==null;attempt++)
        {
            await Task.Delay(250,ct);
            GameOverviewDto next;
            try { next=await _bridge.GetOverviewAsync(true,ct); }
            catch (HttpRequestException ex)
            {
                Console.Error.WriteLine($"[Arena] Transient end-of-game overview poll error: {ex.Message}");
                continue;
            }
            if (!next.IsInGame)break;
            if (next.GameId!=signal.GameId || next.LoadId!=signal.LoadId || next.Turn!=signal.Turn ||
                next.NumberOfMajorEmpires!=signal.NumberOfMajorEmpires || next.SandboxFrame is not >=0 ||
                next.SandboxFrame<latest.SandboxFrame || next.PluginVersion!=signal.PluginVersion ||
                next.EndGameStatus!="EndGame" && next.CurrentSandboxState!="SandboxState_GameOver") break;
            latest=next;
        }
        return latest;
    }

    private static (string Status,string Reason) RecordEnd(MatchTelemetryRecorder recorder,
        GameOverviewDto latest,GameOverviewDto first)
    {
        var official=recorder.RecordGameEnd(latest,first);
        return official==null ? ("EndedWithoutScoreboard","End signal received. No complete scoreboard was confirmed in the GameOver state.") :
            ("Completed",$"Game ended on T{official.Turn}. The engine ranked E{official.FirstPlaceEmpireIndex} first.");
    }
}
