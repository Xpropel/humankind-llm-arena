using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-32 F14: Viewer-scoped <see cref="ComputeVisibleWakeDigest"/> and zero-waste passive battle-wait
/// polling so a seat waiting solely on another contender's manual tactical sub-turn does not burn
/// redundant LLM calls or <c>PlayerRoundsPerTurn</c> while visible state is unchanged.
/// </summary>
public sealed partial class EmpireTurnToolSession
{
    private string? _lastPassiveWaitDigest;

    internal int PassiveBattleWaitPollIntervalMs { get; set; } = 1000;
    internal Func<EmpireCompleteHumanView, CancellationToken, Task<EmpireCompleteHumanView>>? PassiveBattlePollOverride { get; set; }

    internal static bool CanWaitOnOpponentBattle(EmpireCompleteHumanView? view, int seat, bool requireManualBattles)
    {
        if (!requireManualBattles || view?.Meta == null || view.Meta.EmpireIndex != seat || !view.Meta.IsAlive ||
            view.UnavailableSections?.Count != 0)
            return false;
        if (view.EventsAndNotifications?.HasPendingNarrativeChoice == true ||
            view.EventsAndNotifications?.PendingNarrativeEvents?.Count > 0)
            return false;
        if (view.Meta.MandatoryTurnBlockers != null &&
            view.Meta.MandatoryTurnBlockers.Any(b => b != null && !string.Equals(b.Category, "ActiveBattle", StringComparison.OrdinalIgnoreCase)))
            return false;
        // A raw ActiveBattle marker can mean waiting on an opponent. A viewer
        // decision still takes priority, even on a second battle with AI tactics.
        if (MandatoryDecisionService.EvaluateSameTurnWakeUpItems(view).Count != 0)
            return false;
        var battles = view.Military?.ActiveBattles;
        if (battles == null || battles.Count == 0)
            return false;
        if (battles.Any(b => b != null && b.BattleGuid != 0UL && !b.IsFinished &&
                !MandatoryDecisionService.IsMultiTurnNonBlockingBattleState(b.BattleState) &&
                TacticalGuard.Participant(b, seat) && b.ViewerTurn == null))
            return false;
        var manualBattles = battles.Where(b =>
            b != null && b.BattleGuid != 0UL && !b.IsFinished &&
            !MandatoryDecisionService.IsMultiTurnNonBlockingBattleState(b.BattleState) &&
            TacticalGuard.Participant(b, seat) &&
            b.ViewerTurn is { } bvt && bvt.EmpireIndex == seat &&
            bvt.RequireManualBattles &&
            bvt.ForceAIControl == false &&
            bvt.PlayerControlEnabled).ToList();
        return manualBattles.Count > 0 &&
               manualBattles.All(b => !TacticalRules.IsOurPhase(b, seat) && IsPassiveOpponentBattleWait(b, seat));
    }

    // Allow-list strictly non-actionable waiting states (fail-closed on null/unknown/actionable phases).
    private static bool IsPassiveOpponentBattleWait(BattleCompleteState b, int seat)
    {
        var vt = b.ViewerTurn;
        if (vt == null || vt.EmpireIndex != seat || vt.BattleState != b.BattleState)
            return false;
        if (vt.CanAcknowledgeResultNow == true || vt.CanContinueSiegeNow == true || BattlePhase.OutstandingResult(b.BattleState, vt))
            return false;
        return b.BattleState switch
        {
            BattlePhase.StateDeployment => b.CurrentRound >= -1 && vt.DeploymentReady == true,
            BattlePhase.StateContenderRound => b.CurrentRound >= 0 && b.EmpirePlayingIndex >= 0 && b.EmpirePlayingIndex != seat,
            BattlePhase.StateConfirmation => vt.OwnConfirmationReady == true && vt.CanConfirmNow == false,
            _ => false
        };
    }

    internal static bool RoundWasPassiveWait(LlmStreamCallResult callRes, LlmToolCall? pendingEndTurnCall,
        string? inputError, bool turnEnded, bool anyActionFailedInThisRound)
    {
        if (turnEnded || inputError != null || anyActionFailedInThisRound || pendingEndTurnCall != null) return false;
        if (callRes.ToolCalls == null || callRes.ToolCalls.Count == 0) return true;
        foreach (var tc in callRes.ToolCalls)
        {
            if (!PassiveStatusRead(tc,out _)) return false;
        }
        return true;
    }

    internal static bool ShouldSkipPassiveBattleWait(EmpireCompleteHumanView? view, int seat, int completedRoundsInTurn,
        string? lastPassiveWaitDigest, bool requireManualBattles, bool requireFinalConfirmation) =>
        completedRoundsInTurn >= 1 && !requireFinalConfirmation && !string.IsNullOrEmpty(lastPassiveWaitDigest) &&
        CanWaitOnOpponentBattle(view, seat, requireManualBattles) &&
        string.Equals(ComputeVisibleWakeDigest(view!, seat), lastPassiveWaitDigest, StringComparison.Ordinal);

    /// <summary>
    /// Computes a strictly viewer-scoped SHA-256 hex digest over actionable turn/battle/diplomacy/
    /// notification/city/research state. Hidden foreign units, fogged hexes, private contender fields,
    /// <c>SandboxFrame</c>, and extraction timings are excluded so hidden state can never alter it.
    /// </summary>
    internal static string ComputeVisibleWakeDigest(EmpireCompleteHumanView view, int seat)
    {
        var sb = new StringBuilder(1024);
        var inv = CultureInfo.InvariantCulture;
        static string B(bool? v) => v.HasValue ? (v.Value ? "1" : "0") : "?";
        static string I(int? v) => v.HasValue ? v.Value.ToString(CultureInfo.InvariantCulture) : "?";
        static string F(float? v) => v.HasValue && float.IsFinite(v.Value) ? v.Value.ToString("G9", CultureInfo.InvariantCulture) : "?";

        sb.Append("S=").Append(seat.ToString(inv)).Append("|T=").Append(view.Meta.Turn.ToString(inv))
          .Append("|A=").Append(B(view.Meta.IsAlive)).Append("|R=").Append(B(view.Meta.IsReady)).Append('\n');
        foreach (var blk in (view.Meta.MandatoryTurnBlockers ?? new List<MandatoryBlockerDto>()).Where(b => b != null)
            .OrderBy(b => b.Category, StringComparer.Ordinal).ThenBy(b => b.ReferenceId, StringComparer.Ordinal).ThenBy(b => b.Description, StringComparer.Ordinal))
            sb.Append("BLK|").Append(blk.Category).Append('|').Append(blk.ReferenceId).Append('|').Append(blk.Description).Append('\n');

        foreach (var b in (view.Military?.ActiveBattles ?? new List<BattleCompleteState>()).Where(x => x != null && x.BattleGuid != 0UL).OrderBy(x => x.BattleGuid))
        {
            var vt = b.ViewerTurn;
            sb.Append("BAT|").Append(b.BattleGuid.ToString(inv)).Append('|').Append(b.BattleState)
              .Append('|').Append(B(b.IsFinished)).Append('|').Append(I(b.CurrentRound)).Append('|').Append(I(b.EmpirePlayingIndex));
            if (vt != null && vt.EmpireIndex == seat)
                sb.Append("|VT=").Append(vt.BattleState).Append(',').Append(vt.CurrentTurn.ToString(inv))
                  .Append(',').Append(B(vt.DeploymentReady)).Append(',').Append(B(vt.ForceAIControl)).Append(',').Append(B(vt.PlayerControlEnabled))
                  .Append(',').Append(B(vt.HasAcknowledgedPhase)).Append(',').Append(B(vt.CanAcknowledgeResultNow))
                  .Append(',').Append(B(vt.CanContinueSiegeNow)).Append(',').Append(B(vt.WantsToContinueSiege))
                  .Append(',').Append(B(vt.CanRetreatNow)).Append(',').Append(B(vt.OwnRetreatInProgress))
                  .Append(',').Append(B(vt.NativeResultPresentationActive)).Append(',').Append(B(vt.WantsInstantResolve))
                  .Append(',').Append(B(vt.OwnConfirmationReady)).Append(',').Append(B(vt.CanConfirmNow))
                  .Append(',').Append(B(vt.CanRequestInstantResolveNow)).Append(',').Append(B(vt.CanSurrenderNow))
                  .Append(',').Append(B(vt.CanAbandonSiegeNow));
            sb.Append('\n');
            if (b.Report?.Units != null)
            {
                foreach (var u in b.Report.Units.Where(u => u != null && (u.EmpireIndex == seat || u.IsVisibleToViewer))
                    .OrderBy(u => u.EmpireIndex).ThenBy(u => u.BattleUnitGuid).ThenBy(u => u.TileIndex))
                {
                    sb.Append("U|").Append(u.EmpireIndex.ToString(inv)).Append('|').Append(u.BattleUnitGuid.ToString(inv))
                      .Append('|').Append(u.TileIndex.ToString(inv)).Append('|').Append(B(u.IsDead)).Append('|').Append(B(u.IsUndeployed))
                      .Append('|').Append(u.BattleUnitState).Append('|').Append(F(u.HealthRatio));
                    if (u.EmpireIndex == seat)
                        sb.Append("|O=").Append(B(u.CanMove)).Append(',').Append(B(u.CanAttack))
                          .Append(',').Append(B(u.ViewerTurn?.IsTurnFinished)).Append(',').Append(F(u.ViewerTurn?.MovementRatio));
                    sb.Append('\n');
                }
            }
        }

        if (view.Diplomacy != null)
        {
            foreach (var d in (view.Diplomacy.Demands ?? new List<DemandDto>())
                .Where(d => d != null && (d.TargetEmpireIndex == seat || d.InitiatorEmpireIndex == seat))
                .OrderBy(d => d.InitiatorEmpireIndex).ThenBy(d => d.TargetEmpireIndex).ThenBy(d => d.Index).ThenBy(d => d.IncomingReference, StringComparer.Ordinal))
            {
                sb.Append("DM|").Append(d.InitiatorEmpireIndex.ToString(inv)).Append('|').Append(d.TargetEmpireIndex.ToString(inv))
                  .Append('|').Append(d.Status).Append('|').Append(d.GrievanceType).Append('|').Append(d.IncomingReference)
                  .Append('|').Append(d.Index.ToString(inv)).Append('|').Append(d.TurnCreated.ToString(inv)).Append('\n');
            }
            foreach (var g in (view.Diplomacy.PendingGifts ?? new List<GiftPropositionDto>())
                .Where(g => g != null)
                .OrderBy(g => g.InitiatorEmpireIndex).ThenBy(g => g.OtherEmpireIndex).ThenBy(g => g.ProposedAtTurn).ThenBy(g => g.Review, StringComparer.Ordinal))
            {
                sb.Append("GF|").Append(g.InitiatorEmpireIndex.ToString(inv)).Append('|').Append(g.OtherEmpireIndex.ToString(inv))
                  .Append('|').Append(g.Status).Append('|').Append(g.ProposedAtTurn.ToString(inv)).Append('|').Append(g.Review).Append('\n');
            }
            foreach (var sr in (view.Diplomacy.SurrenderPropositions ?? new List<SurrenderPropositionDto>())
                .Where(s => s != null)
                .OrderBy(s => s.WinnerEmpireIndex).ThenBy(s => s.LoserEmpireIndex).ThenBy(s => s.OfferReference, StringComparer.Ordinal))
            {
                sb.Append("SR|").Append(sr.WinnerEmpireIndex.ToString(inv)).Append('|').Append(sr.LoserEmpireIndex.ToString(inv))
                  .Append('|').Append(sr.EmpireToFill.ToString(inv)).Append('|').Append(sr.Status).Append('|').Append(I(sr.ProposedAtTurn))
                  .Append('|').Append(sr.OfferReference).Append('|').Append(B(sr.IsForced)).Append('\n');
            }
            foreach (var r in (view.Diplomacy.MajorRelations ?? new List<MajorDiplomaticRelationDto>())
                .Where(r => r != null).OrderBy(r => r.OtherEmpireIndex))
            {
                sb.Append("REL|").Append(r.OtherEmpireIndex.ToString(inv)).Append('|').Append(r.DiplomaticState).Append('|').Append(B(r.IsAtWar)).Append('\n');
                foreach (var tp in (r.PendingTreatyPropositions ?? new List<PendingTreatyPropositionDto>())
                    .Where(t => t != null).OrderBy(t => t.TreatyType, StringComparer.Ordinal).ThenBy(t => t.TurnProposed).ThenBy(t => t.InitiatorEmpireIndex))
                    sb.Append("TP|").Append(r.OtherEmpireIndex.ToString(inv)).Append('|').Append(tp.TreatyType).Append('|').Append(tp.PropositionStatus)
                      .Append('|').Append(tp.InitiatorEmpireIndex.ToString(inv)).Append('|').Append(tp.SignerEmpireIndex.ToString(inv)).Append('|').Append(tp.TurnProposed.ToString(inv)).Append('\n');
                if (r.PendingAgreementProposition is { } ap)
                    sb.Append("AP|").Append(r.OtherEmpireIndex.ToString(inv)).Append('|').Append(ap.Category).Append('|').Append(ap.Status)
                      .Append('|').Append(ap.InitiatorEmpireIndex.ToString(inv)).Append('|').Append(ap.SignerEmpireIndex.ToString(inv)).Append('\n');
                if (r.PendingConsulateProposition is { } cp)
                    sb.Append("CP|").Append(r.OtherEmpireIndex.ToString(inv)).Append('|').Append(cp.AgreementType).Append('|').Append(cp.Status)
                      .Append('|').Append(cp.InitiatorEmpireIndex.ToString(inv)).Append('|').Append(cp.SignerEmpireIndex.ToString(inv)).Append('\n');
            }
        }

        if (view.EventsAndNotifications is { } ev)
        {
            sb.Append("EV|").Append(B(ev.HasPendingNarrativeChoice)).Append('|').Append(I(ev.NotificationCount)).Append('\n');
            foreach (var ne in (ev.PendingNarrativeEvents ?? new List<NarrativeEventDto>())
                .Where(x => x != null).OrderBy(x => x.EventGuid))
                sb.Append("NE|").Append(ne.EventGuid.ToString(inv)).Append('|').Append(ne.DefinitionName).Append('|').Append(I(ne.TriggerTurn)).Append('\n');
            foreach (var n in (ev.RecentNotifications ?? new List<TurnNotificationDto>())
                .Where(x => x != null).OrderBy(x => x.NotificationId))
                sb.Append("NF|").Append(n.NotificationId.ToString(inv)).Append('|').Append(n.Category).Append('|').Append(n.Status)
                  .Append('|').Append(B(n.IsNewThisTurn)).Append('|').Append(I(n.Turn)).Append('\n');
        }

        foreach (var s in (view.Settlements ?? new List<SettlementCompleteState>())
            .Where(x => x != null).OrderBy(x => x.SettlementGuid))
        {
            string head = s.ConstructionQueue != null && s.ConstructionQueue.Count > 0 ? s.ConstructionQueue[0]?.DefinitionName ?? string.Empty : string.Empty;
            sb.Append("ST|").Append(s.SettlementGuid.ToString(inv)).Append('|').Append(s.Status).Append('|').Append(B(s.IsAbleToProduce))
              .Append('|').Append(I(s.ConstructionQueue?.Count)).Append('|').Append(head).Append('\n');
        }

        if (view.Technology is { } tech)
        {
            sb.Append("TC|").Append(tech.CompletedCount.ToString(inv)).Append('|').Append(B(tech.AllTechnologiesResearched)).Append('|').Append(B(tech.QueueObserved));
            foreach (var qt in (tech.Queue ?? new List<QueuedTechnologyDto>()).Where(x => x != null).OrderBy(x => x.QueueIndex))
                sb.Append('|').Append(qt.QueueIndex.ToString(inv)).Append(':').Append(qt.DefinitionName);
            sb.Append('\n');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    internal void RecordPassiveBattleWaitState(EmpireCompleteHumanView currentView, LlmStreamCallResult callRes,
        LlmToolCall? pendingEndTurnCall, string? inputError, bool turnEnded, bool anyActionFailedInThisRound, int round)
    {
        bool eligible=round>=1 && RoundWasPassiveWait(callRes,pendingEndTurnCall,inputError,turnEnded,anyActionFailedInThisRound) &&
            CanWaitOnOpponentBattle(currentView,_empireIndex,_config.RequireManualBattles) &&
            OnlyWaitingBattles(callRes,currentView,_empireIndex);
        RememberStatus(currentView,callRes,round,eligible);
    }

    internal async Task<EmpireCompleteHumanView?> StopOrWaitPassiveBattleAsync(EmpireCompleteHumanView currentView,
        EmpireTurnSessionResult sessionResult, int round, bool requireFinalConfirmation, List<LlmChatMessage> messages, CancellationToken ct,SeatTurnProgress? progress=null)
    {
        if (await StopBeforeCallAsync(currentView, sessionResult, ct))
            return null;
        ct.ThrowIfCancellationRequested();
        if (_priorStatus==null || _priorStatusRound!=round-1 || _ctx.LastRefreshFailed ||
            currentView.Meta.GameId!=_priorStatus.Game || currentView.Meta.LoadId!=_priorStatus.Load ||
            currentView.Meta.Turn!=_priorStatus.Turn || currentView.Meta.EmpireIndex!=_priorStatus.Seat ||
            !ShouldSkipPassiveBattleWait(currentView, _empireIndex, round - 1, _lastPassiveWaitDigest,
                _config.RequireManualBattles, requireFinalConfirmation))
            return currentView;

        // No new response or submitted action yet. Preserve the previous round number.
        progress?.Mark(SeatTurnProgress.State.WaitingForOpponent,round-1,sessionResult.VerifiedSucceededActions);
        int maxWaitMs = Math.Min(MaxStatusWaitMs,Math.Clamp(_config.BattleInactivityTimeoutSeconds,1,600)*1000);
        using var window=CancellationTokenSource.CreateLinkedTokenSource(ct);
        window.CancelAfter(maxWaitMs);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int pollsThisWait = 0;
        while (pollsThisWait < MaxStatusPolls && sw.ElapsedMilliseconds < maxWaitMs && !window.IsCancellationRequested)
        {
            sessionResult.SkippedPassiveBattleWaitPolls++;
            pollsThisWait++;
            if (pollsThisWait == 1 || pollsThisWait % 10 == 0)
                Console.WriteLine($"  [WaitDigest T{_turn} E{_empireIndex}] Skipped passive opponent-battle poll #{pollsThisWait} (total={sessionResult.SkippedPassiveBattleWaitPolls}, Round#{round} budget preserved).");

            EmpireCompleteHumanView polled;
            bool started=false;
            try
            {
                if (PassiveBattleWaitPollIntervalMs > 0)
                    await Task.Delay(PassiveBattleWaitPollIntervalMs, window.Token);
                window.Token.ThrowIfCancellationRequested();
                started=true;
                polled = PassiveBattlePollOverride != null
                    ? await PassiveBattlePollOverride(currentView, window.Token)
                    : await _ctx.RefreshViewAfterMutationAsync(currentView, true, false, window.Token, settleDelayMs: 0);
            }
            catch(OperationCanceledException) when(!ct.IsCancellationRequested && window.IsCancellationRequested)
            {
                if(started)InvalidatePassiveRead(messages);
                break;
            }
            ct.ThrowIfCancellationRequested();
            if (_ctx.InputClosed)return null;
            if(window.IsCancellationRequested){InvalidatePassiveRead(messages);break;}
            if (!ValidStatusRefresh(currentView,polled,messages))return currentView;
            _ctx.ObserveQuietInbox(polled);
            currentView = polled;
            if (!ShouldSkipPassiveBattleWait(currentView, _empireIndex, round - 1, _lastPassiveWaitDigest,
                    _config.RequireManualBattles, requireFinalConfirmation))
            {
                _lastPassiveWaitDigest = null;
                _priorStatus=null;
                if (messages.Count > 0 && messages[^1].Role == "tool")
                    messages[^1].Content = (messages[^1].Content ?? string.Empty).TrimEnd() +
                        $"\n[PassiveBattleWaitEnded: skipped {pollsThisWait} unchanged poll(s) without spending PlayerRoundsPerTurn; visible state changed or control returned.]";
                return currentView;
            }
        }
        _lastPassiveWaitDigest = null;
        ct.ThrowIfCancellationRequested();
        return currentView;
    }
}
