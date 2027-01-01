using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public sealed partial class EmpireTurnToolSession
{
    // The first round starts after StopBeforeCallAsync. This is a scheduler
    // boundary only and says nothing about network delivery or provider usage.
    internal bool BeganWakeRound => _ctx.CurrentRoundIndex>0;
    internal DeploymentWake.Batch? DeploymentBatch {get;set;}
}

public sealed partial class ArenaMatchRunner
{
    // The compact scan only selects seats to inspect. The same rules run again
    // on the full page, after admission to the existing concurrency window.
    private sealed record WakeDispatch(int Seat,WakeUpWaveKind Kind,int SeatRegularWave,
        bool Confirm,string Signature,bool ConsumeRetry,ClosingReview? Review,int Rounds)
    {
        internal DeploymentWake.Batch Deployment {get;}=new();
    }

    private WakeDispatch? SelectWake(ReplyFrame scan,ReplyFrame.Signal signal,int seat,int turn,
        SameTurnInputState inputs,bool afterReady,int regularLimit,int tacticalLimit)
    {
        bool confirm=inputs.PendingEnd.Contains(seat);
        // The local counter gains an entry on the first regular wave for this seat.
        int spent=inputs.SeatRegularWaves.TryGetValue(seat,out int count)?count:0;
        var kind=ClassifySeatWakeUp(signal,confirm,spent,regularLimit,inputs.TacticalWaves,tacticalLimit);
        if(kind==WakeUpWaveKind.None)return null;
        int regularWave=spent+1;
        // A repeated closing review is an exception only for an unchanged,
        // clear request to finish. A new mandatory item gets its own gate.
        ClosingReview? review=null;
        if(confirm && !afterReady && kind==WakeUpWaveKind.Regular &&
            signal is {Categories.Length:0,Signature:"",HardLock:false,OwnTacticalPhase:false,HasActionableBattlePhase:false} &&
            inputs.Closing.TryGetValue(seat,out var closing))
        {
            if(closing.Permits(_config,scan,seat,turn,regularWave))review=closing;
            else if(closing.Repeated)return null;
        }
        string signature=(confirm?"waiting-end|":"")+signal.Signature;
        if(ShouldSkipRepeatedWakeSignature(inputs.Last.GetValueOrDefault(seat),signature,
            review?.Repeated==true,signal.HasActionableBattlePhase || signal.OwnTacticalPhase,
            inputs.TacticalRetrySignature.GetValueOrDefault(seat),out bool retry) &&
            !inputs.Deployment.Changed(seat,signal,kind))return null;
        int rounds=signal.HasActionableBattlePhase ? Math.Clamp(_config.TacticalWakeUpRounds,1,40) : 4;
        return new(seat,kind,regularWave,confirm,signature,retry,review,rounds);
    }

    private WakeDispatch? LiveWake(ReplyFrame scan,EmpireCompleteHumanView view,int seat,int turn,
        SameTurnInputState inputs,bool afterReady,int regularLimit,int tacticalLimit)
    {
        var m=view.Meta;
        if(scan.Advanced || !scan.Seats.TryGetValue(seat,out var prior) || prior==null ||
            m.EmpireIndex!=seat || m.Turn!=turn || m.GameId!=scan.GameId || m.LoadId!=scan.LoadId ||
            m.SandboxFrame<scan.Frame || m.CapturedAtUtc<scan.Captured || view.Map?.HexTilesIncluded!=true ||
            !EmpireTurnToolSession.HasDecisionFrame(view) || ReplyFrame.Describe(view) is not {} current)
            throw new InvalidDataException("Fresh reply selection lost its scope, clock or decision data.");
        // A ready reading cannot authorize another end_turn or replace a missing vote.
        if(current.Categories.Length==0 && inputs.PendingEnd.Contains(seat) && m.IsReady==true)return null;
        // Only the extra deployment opportunity uses this evidence. A new signature
        // and the original bounded retry keep their own admission rules.
        var probes=prior.Deployments;
        bool FollowsScan(DeploymentWake.Area area) =>
            area.Key.Seat==seat && probes.Where(x=>x.Key==area.Key).Take(2).ToArray() is [var probe] &&
            probe.Frame==scan.Frame && probe.Time==scan.Captured &&
            (area.Observation>probe.Observation ||
             area.Observation==probe.Observation && area.Frame==probe.Frame && area.Time==probe.Time);
        if(current.Deployments.Length!=0)
            current=current with {Deployments=current.Deployments.Where(FollowsScan).ToArray()};
        return SelectWake(scan,current,seat,turn,inputs,afterReady,regularLimit,tacticalLimit);
    }
}
