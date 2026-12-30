using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

internal sealed record RoundExitReceipt(string Game,string Load,int Seat,int Turn,int Frame,ulong Battle,
    int StartTurn,int StartRound,int SeenTurn,int SeenRound,string Phase)
{
    internal string? SourceReceipt {get;init;}
    internal string HistoricalLine=>
        $"[Earlier battle result T{Turn} E{Seat} F{Frame}] battleId={Battle} end_round confirmed "+
        $"for battleTurn={StartTurn} round={StartRound}. Observed phase={Phase} battleTurn={SeenTurn} round={SeenRound}. "+
        "Historical only. Check the current controls before acting.";
}

internal sealed class RoundExitHistory
{
    // One pending item per player, local to a running recorder. A file or
    // free-form player note cannot create a battle confirmation.
    private readonly Dictionary<int,RoundExitReceipt> pending=[];
    internal OwnWakeMoveHistory OwnMoves {get;}=new();
    internal void Keep(RoundExitReceipt? item)
    {
        if(item==null)return;
        lock(pending){
            if(pending.TryGetValue(item.Seat,out var prior) && prior.Game==item.Game && prior.Load==item.Load &&
                (item.Turn<prior.Turn || item.Turn==prior.Turn && item.Frame<=prior.Frame))return;
            pending[item.Seat]=item;
        }
    }
    internal RoundExitReceipt? For(EmpireCompleteHumanView view,int seat,int turn)
    {
        if(view?.Meta is not {IsAlive:true} m || seat<0 || seat!=m.EmpireIndex || turn!=m.Turn ||
            view.UnavailableSections?.Count!=0 || m.SandboxFrame<0)return null;
        lock(pending){
            return pending.TryGetValue(seat,out var row) && row.Game==m.GameId && row.Load==m.LoadId &&
                turn>=row.Turn && turn-(long)row.Turn<=1 && m.SandboxFrame>=row.Frame ? row:null;
        }
    }
    internal void Delivered(RoundExitReceipt? prior)
    {
        if(prior==null)return;
        lock(pending){
            if(pending.TryGetValue(prior.Seat,out var current) && ReferenceEquals(current,prior))pending.Remove(prior.Seat);
        }
    }
}

public sealed partial class MatchTelemetryRecorder
{
    internal RoundExitHistory PendingRoundExits {get;}=new();
}
