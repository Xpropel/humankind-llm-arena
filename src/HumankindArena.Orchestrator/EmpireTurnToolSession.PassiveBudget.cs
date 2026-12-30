using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public sealed partial class EmpireTurnToolSession
{
    // One short observation window for a repeated, identical visible status.
    // Never depend on another seat's private state, timer, or end intent.
    private sealed record StatusKey(string Game,string Load,int Turn,int Seat,ulong Battle,string Visible);
    private StatusKey? _priorStatus;
    private int _priorStatusRound;
    private readonly HashSet<StatusKey> _waitedFor=[];
    internal const int MaxStatusPolls=4;
    internal const int MaxStatusWaitMs=6000;

    private void RememberStatus(EmpireCompleteHumanView view,LlmStreamCallResult result,int round,bool eligible)
    {
        _lastPassiveWaitDigest=null;
        var previous=_priorStatus;
        _priorStatus=null;
        if(!eligible || _ctx.LastRefreshFailed || _ctx.InputClosed || _replyOnly ||
            result.ToolCalls is not [var call] || call?.Name!="view_panel" || !PassiveStatusRead(call,out ulong battle) ||
            view.Meta.Turn!=_turn || view.Meta.EmpireIndex!=_empireIndex || view.Meta.IsReady!=false ||
            string.IsNullOrWhiteSpace(view.Meta.GameId) || string.IsNullOrWhiteSpace(view.Meta.LoadId))return;
        string digest=ComputeVisibleWakeDigest(view,_empireIndex);
        var key=new StatusKey(view.Meta.GameId,view.Meta.LoadId,_turn,_empireIndex,battle,digest);
        // A legacy empty refresh has no new selector or panel to deliver. A
        // specific battle read must return to the player once before polling.
        bool repeated=previous==key && _priorStatusRound==round-1;
        _priorStatus=key;
        _priorStatusRound=round;
        if((battle==0 || repeated) && _waitedFor.Add(key))_lastPassiveWaitDigest=digest;
    }

    private void InvalidatePassiveRead(List<LlmChatMessage> messages)
    {
        _priorStatus=null;
        _lastPassiveWaitDigest=null;
        _ctx.MarkRefreshFailed();
        if(messages.Count>0 && messages[^1].Role=="tool")
            messages[^1].Content=(messages[^1].Content ?? string.Empty)+
                "\n[Current player view unavailable during the optional battle check. The preceding observation may be stale. Refresh before issuing orders.]";
    }

    private bool ValidStatusRefresh(EmpireCompleteHumanView previous,EmpireCompleteHumanView? fresh,List<LlmChatMessage> messages)
    {
        if(!ReferenceEquals(previous,fresh) && fresh?.Meta!=null && !_ctx.LastRefreshFailed &&
            fresh.Meta.EmpireIndex==_empireIndex && fresh.Meta.Turn==_turn &&
            PlayerViewBoundary.SameFrameScope(previous,fresh) && previous.Meta.BridgeVersion==fresh.Meta.BridgeVersion &&
            fresh.Meta.SandboxFrame>=previous.Meta.SandboxFrame && fresh.UnavailableSections is {Count:0} &&
            HasDecisionFrame(fresh))return true;
        InvalidatePassiveRead(messages);
        return false;
    }

    internal static string OpponentPhaseNotice(EmpireCompleteHumanView view,int seat,int turn,bool endOffered,bool trusted)
    {
        if(!endOffered || !trusted || view?.Meta is not {} m || !m.IsAlive || m.IsReady!=false ||
            m.EmpireIndex!=seat || m.Turn!=turn || m.SandboxFrame<0 ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            !HasDecisionFrame(view) || view.UnavailableSections is not {Count:0} ||
            !CanWaitOnOpponentBattle(view,seat,true) ||
            MandatoryDecisionService.EvaluateSameTurnWakeUpItems(view).Count!=0)return "";
        var active=view.Military.ActiveBattles.Where(b=>b is {IsFinished:false} && TacticalGuard.Participant(b,seat) &&
            !MandatoryDecisionService.IsMultiTurnNonBlockingBattleState(b.BattleState)).ToList();
        if(active.Count==0 || active.Select(b=>b.BattleGuid).Distinct().Count()!=active.Count ||
            active.Any(b=>b.BattleGuid==0 || b.ViewerTurn is not {OwnContenderVerified:true,ForceAIControl:false,
                PlayerControlEnabled:true,RequireManualBattles:true} || !IsPassiveOpponentBattleWait(b,seat)))return "";
        return $"At T{turn} E{seat} F{m.SandboxFrame}, no tactical input is due from you. Continue other actions if needed. "+
            "If finished, use end_turn(summary=\"...\") last with your own nonempty summary. This records your intent. "+
            "The game can ask you for further decisions this turn.";
    }
}
