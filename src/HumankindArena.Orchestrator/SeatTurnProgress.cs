using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

// One writer per player session. A small independent file lets the operator
// see a long model wait without parsing transcripts. Never used by any player.
internal sealed class SeatTurnProgress : IDisposable
{
    internal enum State { Request, Executing, Submitted, Responded, Budget, ProviderFailed, Expired, Interrupted, Inactive, WaitingForOpponent, InputLimit }
    private readonly string game,load,folder;
    private readonly int seat,turn,phase;
    private readonly bool reply;
    private bool done;
    private bool requesting;
    private DateTimeOffset requested;
    private int attempt,maximum,timeoutSeconds;
    private DateTimeOffset started;
    private ProviderRetryObservation? retry;
    private int uncertain;
    private int? status;
    private string? activity;
    private int round,verified;

    internal SeatTurnProgress(string root,TurnMetaAndVictoryState m,int phase,bool reply)
    {
        this.phase=phase;
        this.reply=reply;
        game=m.GameId;load=m.LoadId;seat=m.EmpireIndex;turn=m.Turn;
        folder=Path.Combine(root,"turns",$"turn_{turn:D4}",$"empire_{seat}");
    }

    internal void Mark(State state,int currentRound,int applied)
    {
        if(done || string.IsNullOrWhiteSpace(game) || string.IsNullOrWhiteSpace(load) || seat is <0 or >9 ||
            turn<0 || phase<1 || currentRound<1 || currentRound<round || applied<verified)return;
        round=currentRound;verified=applied;
        done=state is not (State.Request or State.Executing or State.WaitingForOpponent);
        requesting=state==State.Request;
        if(requesting){
            requested=DateTimeOffset.UtcNow;
            attempt=maximum=timeoutSeconds=uncertain=0;started=default;
            retry=null;status=null;activity=null;
        }
        Write(state);
    }

    // Keep the operator informed during long waits. All callbacks are
    // synchronous on this seat's request path, never a background timer.
    internal void Attempting(int index,int limit,int seconds)
    {
        if(!requesting || done || index!=attempt+1 || limit<index || seconds<1 ||
            attempt>0 && activity!="RetryPlanned")return;
        attempt=index;maximum=limit;timeoutSeconds=seconds;status=null;
        started=DateTimeOffset.UtcNow;activity="AwaitingHeaders";Write(State.Request);
    }
    internal void Headers(int index,int code)
    {
        if(!requesting || done || index!=attempt || activity!="AwaitingHeaders" || code is <100 or >599)return;
        status=code;activity="HeadersReceived";Write(State.Request);
    }
    internal void Backoff(ProviderRetryObservation item)
    {
        if(!requesting || done || item.Attempt!=attempt || activity is not ("AwaitingHeaders" or "HeadersReceived") ||
            (item.Reason is RetryReason.HttpStatus or RetryReason.ParallelParameterRejected
                ? !status.HasValue || item.HttpStatus!=status.Value
                : status.HasValue || item.HttpStatus!=0) ||
            !double.IsFinite(item.AttemptMs) || !double.IsFinite(item.PlannedDelayMs) ||
            item.AttemptMs<0 || item.PlannedDelayMs<0)return;
        retry=item;activity="RetryPlanned";
        if(item.UpstreamUsageUnknown)uncertain++;
        Write(State.Request);
    }

    private void Write(State state)
    {
        string target=Path.Combine(folder,"seat_progress.json");
        string draft=target+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            // The match recorder creates the archive. Do not recreate folders
            // of a deleted or archived run to publish an optional update.
            if(!Directory.Exists(folder))return;
            File.WriteAllBytes(draft,JsonSerializer.SerializeToUtf8Bytes(new{
                GameId=game,LoadId=load,Seat=seat,Turn=turn,Stage=state.ToString(),Phase=phase,Reply=reply,
                Round=round,Verified=verified,At=DateTimeOffset.UtcNow,
                Transport=!requesting || attempt==0?null:new{RequestedAt=requested,Attempt=attempt,MaxAttempts=maximum,
                    StartedAt=started,TimeoutSeconds=timeoutSeconds,Activity=activity,HttpStatus=status,LastRetry=retry,
                    PriorUsageUnknown=uncertain}
            }));
            File.Move(draft,target,true);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(draft); }
            catch (IOException delEx) { Console.Error.WriteLine($"[SeatTurnProgress] Draft cleanup failed for '{draft}': {delEx.Message}"); }
            catch (UnauthorizedAccessException delEx) { Console.Error.WriteLine($"[SeatTurnProgress] Draft cleanup denied for '{draft}': {delEx.Message}"); }
        }
    }

    internal void Complete(EmpireTurnSessionResult result,bool closed)
    {
        bool local=result is {ProviderFailed:true,ProviderFailureStage:"BudgetPreflight",ProviderFailureAttempts:0,ProviderFailureHttpStatus:0};
        var state=result.ReplyExpired?State.Expired:local?State.InputLimit:result.ProviderFailed?State.ProviderFailed:
            result.InactiveFrame.HasValue?State.Inactive:result.CalledEndTurnCleanly?State.Submitted:closed?State.Responded:State.Budget;
        Mark(state,result.TotalRounds,result.VerifiedSucceededActions);
    }

    public void Dispose()=>Mark(State.Interrupted,round,verified);
}
