using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public sealed partial class ArenaMatchRunner
{
    // Keep the original test/legacy entry point. Production supplies the controller IDs
    // established before the match, including controlled empires that have since died.
    internal async Task<GameOverviewDto> SubmitPlayerEndsAsync(GameOverviewDto frame,int[] seats,
        MatchTelemetryRecorder recorder,CancellationToken ct,IReadOnlySet<int>? withdrawn=null) =>
        (await ReleaseWithChecksAsync(frame,seats,recorder,ct,withdrawn,null)).Before;

    internal async Task<(GameOverviewDto Before,GameOverviewDto? Boundary)> ReleaseWithChecksAsync(
        GameOverviewDto frame,int[] seats,MatchTelemetryRecorder recorder,CancellationToken ct,
        IReadOnlySet<int>? withdrawn,IReadOnlyCollection<int>? controllers)
    {
        int turn=frame.ReadTurn();
        if (!frame.IsInGame || seats.Length==0 || seats.Distinct().Count()!=seats.Length)
            throw RegisterError("ReleaseSeats");
        if (!IsMatchOngoing(frame.EndGameStatus,frame.CurrentSandboxState))return (frame,frame);

        bool scoped=controllers!=null || frame.SandboxFrame.HasValue || _config.RequireModelDecisions;
        int floor=scoped ? frame.ReadFrame() : 0;
        if (scoped)RequireCompleteRoster(frame,frame.ReadSeatCount());
        var lost=new HashSet<int>();
        var seenClosed=new HashSet<int>();
        int? previousSeat=null;
        GameOverviewDto? terminal=null;

        async Task<TurnBarrierStatusDto> Register()
        {
            for(int read=1;;read++)
            {
                var state=await _bridge.GetTurnBarrierStatusAsync(ct);
                if (!scoped)return state;
                controllers??=state.Config?.LlmControlledEmpireIndices?.ToArray() ?? throw RegisterError("ControllerIds");
                if (BusyRegister(frame,state,controllers))
                {
                    if (read==3)throw RegisterError("SnapshotReadable/AiApiMutexBusy during release");
                    await Task.Delay(100,ct);
                    continue;
                }
                if (state.Turn==turn+1L && state.GameId==frame.GameId && state.LoadId==frame.LoadId)
                {
                    CheckRegisterPolicy(state,controllers,frame.ReadSeatCount());
                    // A turn change never waives another player's decision. A real
                    // terminal signal is handled by the normal scoreboard path.
                    var next=await _bridge.ReadControllerOverviewAsync(ct);
                    CheckRosterClock(frame,next,floor,true);
                    if (next.Turn==state.Turn && !IsMatchOngoing(next.EndGameStatus,next.CurrentSandboxState))
                    {
                        terminal=next;
                        return state;
                    }
                    throw RegisterError("Turn");
                }
                CheckSeatRegister(frame,state,controllers,floor);
                if (state.Empires.Any(e=>e.IsAlive && lost.Contains(e.EmpireIndex)))
                    throw RegisterError("Empires.IsAlive");
                lost.UnionWith(state.Empires.Where(e=>!e.IsAlive).Select(e=>e.EmpireIndex));
                foreach (var row in state.Empires.Where(e=>e.IsAlive && e.IsLlmControlled))
                {
                    if (row.HasSubmittedEndTurnForCurrentTurn || row.IsEngineReady==true)
                        seenClosed.Add(row.EmpireIndex);
                }
                floor=state.SandboxFrame!.Value;
                return state;
            }
        }

        async Task<GameOverviewDto> Refresh(int minimum)
        {
            var current=await _bridge.ReadControllerOverviewAsync(ct);
            CheckRosterClock(frame,current,minimum,true);
            if (!IsMatchOngoing(current.EndGameStatus,current.CurrentSandboxState))terminal=current;
            else
            {
                if (current.Turn!=turn)throw RegisterError("Turn");
                RequireCompleteRoster(current,frame.ReadSeatCount());
                floor=Math.Max(floor,current.ReadFrame());
            }
            return current;
        }

        var register=await Register();
        if (terminal!=null)return (frame,terminal);
        if (seats.Any(i=>LifeChangedAtRelease(frame,register,i)))
        {
            frame=await Refresh(frame.ReadFrame());
            if (terminal!=null)return (frame,terminal);
            register=await Register();
            if (terminal!=null)return (frame,terminal);
        }
        var eliminated=CheckReleaseRoster(frame,register,seats,withdrawn,_config);
        var closed=ObserveClosedSeats(register,turn,seats,_config);
        var pending=new List<EndTurnDecision>();
        foreach (int seat in seats)
        {
            if (closed.Contains(seat))continue;
            var item=EndTurnDecision.Read(recorder.RunDirectory,frame,seat);
            if (item==null || item.Attempted(recorder.RunDirectory))
                throw new PlayerInputRequiredException(turn,seat);
            pending.Add(item);
        }
        if (pending.Select(d=>d.Id).Distinct().Count()!=pending.Count)throw RegisterError("DuplicateDecision");

        // Freeze the original release observation once. A later elimination cannot
        // retroactively excuse a missing order at this clock.
        void SealBeforeRelease()
        {
            recorder.ObserveReadyWait(frame,register);
            if (eliminated.Length>0)recorder.RecordEliminations(frame,register,eliminated);
        }

        foreach (var decision in pending)
        {
            ct.ThrowIfCancellationRequested();
            var latest=await Register();
            if (terminal!=null)return (frame,terminal);
            int seat=decision.Seat;
            var nowClosed=ObserveClosedSeats(latest,turn,[seat],_config);
            if (previousSeat==null && seats.Any(i=>LifeChangedAtRelease(frame,latest,i)))
            {
                frame=await Refresh(frame.ReadFrame());
                if (terminal!=null)return (frame,terminal);
                register=await Register();
                if (terminal!=null)return (frame,terminal);
                eliminated=CheckReleaseRoster(frame,register,seats,withdrawn,_config);
                nowClosed=ObserveClosedSeats(register,turn,seats,_config);
            }
            else if (previousSeat is int posted && LifeChangedAtRelease(frame,latest,seat))
            {
                var proof=await Refresh(floor);
                if (terminal!=null)return (frame,terminal);
                var confirmed=await Register();
                if (terminal!=null)return (frame,terminal);
                if (!ConfirmedElimination(proof,confirmed,turn,seat) ||
                    latest.Empires.Single(e=>e.EmpireIndex==seat).HasSubmittedEndTurnForCurrentTurn ||
                    confirmed.Empires.Single(e=>e.EmpireIndex==seat).HasSubmittedEndTurnForCurrentTurn ||
                    EndTurnDecision.Read(recorder.RunDirectory,frame,seat)!=decision || decision.Attempted(recorder.RunDirectory))
                    throw RegisterError("DuringReleaseElimination");
                recorder.RecordReleaseLoss(frame,register,latest,proof,confirmed,decision,posted);
                continue;
            }
            if (nowClosed.Contains(seat))continue;
            if (seenClosed.Contains(seat))throw RegisterError("EarlierReady");
            if (EndTurnDecision.Read(recorder.RunDirectory,frame,seat)!=decision ||
                decision.Attempted(recorder.RunDirectory))throw new PlayerInputRequiredException(turn,seat);
            if (previousSeat==null)SealBeforeRelease();
            ct.ThrowIfCancellationRequested();
            var request = decision.Claim(recorder.RunDirectory);
            GameActionBatchResponse response;
            try
            {
                response = await _bridge.ExecuteActionsAsync(decision.Seat, request, ct);
            }
            catch (Exception) when (ct.IsCancellationRequested)
            {
                RecordInterruptedEndTurn(recorder, turn, decision.Seat, request);
                throw;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested &&
                ex is HttpRequestException or OperationCanceledException or JsonException or InvalidDataException)
            {
                throw new InvalidDataException($"T{turn} E{decision.Seat} readiness is unverified after transport failure. The request was consumed and will not be replayed.",ex);
            }
            recorder.RecordActionExecution(turn, subPhase: 99, decision.Seat, request, response);
            previousSeat=seat;
            var result = response.Results.Single();
            if (UnverifiedEndTurn(result))
            {
                Console.WriteLine(FormatEndTurnWaitMessage(turn, decision.Seat, result, response.EmpireMarkedReady));
                continue;
            }
            if (result.Succeeded && response.EmpireMarkedReady) continue;
            // A race can leave a genuine rejection alongside an already ready
            // engine seat. Keep the ticket unchanged and observe separately.
            var live = await _bridge.GetOverviewAsync(fresh:true,ct);
            if (scoped)CheckRosterClock(frame,live,floor,true);
            if (!IsMatchOngoing(live.EndGameStatus,live.CurrentSandboxState))return (frame,live);
            if (live.IsInGame && live.Turn==turn+1L && decision==pending[^1])return (frame,live);
            if (!live.IsInGame || live.Turn!=turn)throw new PlayerInputRequiredException(turn,seat);
            if (scoped)floor=Math.Max(floor,live.ReadFrame());
            var final=await Register();
            if (terminal!=null)return (frame,terminal);
            if (!ObserveClosedSeats(final,turn,seats,_config).Contains(seat))
                throw new PlayerInputRequiredException(turn,seat);
        }
        if (previousSeat==null)SealBeforeRelease();
        return (frame,null);
    }
}

public sealed partial class MatchTelemetryRecorder
{
    // This operator-only record does not modify the original release statuses,
    // action chain, admission markers or model input.
    internal void RecordReleaseLoss(GameOverviewDto before,TurnBarrierStatusDto first,TurnBarrierStatusDto recheck,
        GameOverviewDto live,TurnBarrierStatusDto final,ArenaMatchRunner.EndTurnDecision decision,int previousSeat)
    {
        int seat=decision.Seat;
        lock (_fileLock)
        {
            RequireActionLedgerLocked();
            var opening=first.Empires.Single(e=>e.EmpireIndex==seat);
            var checkedSeat=recheck.Empires.Single(e=>e.EmpireIndex==seat);
            if (_manifest.GameId!=live.GameId || _manifest.LastLoadId!=live.LoadId ||
                previousSeat==seat || _lastActionAuditHash==ActionAuditGenesisHash ||
                opening is not {IsAlive:true,IsLlmControlled:true,HasSubmittedEndTurnForCurrentTurn:false,IsEngineReady:false} ||
                checkedSeat is not {IsAlive:false,IsLlmControlled:true,HasSubmittedEndTurnForCurrentTurn:false})
                throw new InvalidDataException("Unbound withdrawal during release.");
            var control=final.Empires.Single(e=>e.EmpireIndex==seat);
            var evidence=new
            {
                Schema=1,Mode="EliminatedDuringRelease",RunId,live.GameId,live.LoadId,live.Turn,Seat=seat,
                DecisionId=decision.Id,PreviousSeat=previousSeat,PreviousActionHash=_lastActionAuditHash,
                BeforeReleaseFrame=before.SandboxFrame,BeforeReadyBarrierFrame=first.SandboxFrame,
                RecheckFrame=recheck.SandboxFrame,OverviewFrame=live.SandboxFrame,BarrierFrame=final.SandboxFrame,
                FirstAlive=opening.IsAlive,FirstControlled=opening.IsLlmControlled,
                FirstSubmitted=opening.HasSubmittedEndTurnForCurrentTurn,FirstEngineReady=opening.IsEngineReady,
                RecheckAlive=checkedSeat.IsAlive,RecheckControlled=checkedSeat.IsLlmControlled,
                RecheckSubmitted=checkedSeat.HasSubmittedEndTurnForCurrentTurn,
                OverviewAlive=live.MajorEmpires.Single(e=>e.EmpireIndex==seat).IsAlive,
                ControlAlive=control.IsAlive,Controlled=control.IsLlmControlled,control.HasSubmittedEndTurnForCurrentTurn,
                live.CapturedAtUtc,RecordedAtUtc=DateTimeOffset.UtcNow
            };
            AppendJsonLineLocked(Path.Combine(RunDirectory,"operator_release_losses.jsonl"),evidence);
        }
    }
}
