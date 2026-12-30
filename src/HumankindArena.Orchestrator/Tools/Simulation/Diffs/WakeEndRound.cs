using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // A reply-only session may finish as soon as end_round releases control.
    // Preserve only the visible event proven by the exact posted selection.
    internal static RoundExitReceipt? WakeEndRound(string? receiptId,int viewer,int turn,
        EmpireCompleteHumanView? before,ToolProcessOutcome result)
    {
        var after=result.UpdatedView;
        if(!Guid.TryParseExact(receiptId,"N",out Guid id) || id==Guid.Empty ||
            before?.Meta is not {IsAlive:true} a || after?.Meta is not {IsAlive:true} z ||
            a.EmpireIndex!=viewer || a.Turn!=turn || turn<1 || string.IsNullOrWhiteSpace(a.GameId) ||
            string.IsNullOrWhiteSpace(a.LoadId) || a.SandboxFrame<0 || z.SandboxFrame<=a.SandboxFrame ||
            a.BridgeVersion!=z.BridgeVersion || !ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) ||
            !PlayerViewBoundary.SameFrameScope(before,after) || before.UnavailableSections?.Count!=0 ||
            after.UnavailableSections?.Count!=0 || before.Military?.ActiveBattles==null || after.Military?.ActiveBattles==null ||
            before.Military.ActiveBattles.Any(b=>b==null) || after.Military.ActiveBattles.Any(b=>b==null) ||
            !result.Succeeded || !string.IsNullOrEmpty(result.ErrorCode) || result.AuditedActions is not [var record])return null;
        var cmd=record.Cmd;var ticket=record.Res;
        if(cmd?.ActionType!="battle_tactical" || cmd.Parameters?.GetValueOrDefault("operation")!=TacticalRules.EndRound ||
            ticket?.PostOrderResponseValue!=1 || ticket.IsTimeout || !string.IsNullOrEmpty(ticket.FailureCode) ||
            OrderAudit.Kind(ticket)!=OrderAudit.Applied || TacticalRules.Resolve(before,cmd.Parameters) is not {} q ||
            q.Viewer!=viewer || q.Turn!=turn || q.GameId!=a.GameId || q.LoadId!=a.LoadId ||
            q.BattleGuid==0 || q.BattleTurn<0 || q.Round<0 || !NativeEndRound(cmd,ticket,q))return null;
        if(before.Military.ActiveBattles.Where(b=>b.BattleGuid==q.BattleGuid).Take(2).ToArray() is not [var first] ||
           after.Military.ActiveBattles.Where(b=>b.BattleGuid==q.BattleGuid).Take(2).ToArray() is not [var last])return null;
        if(first.IsFinished || last.IsFinished || first.ViewerTurn is not {OwnContenderVerified:true,RequireManualBattles:true} ||
            last.ViewerTurn is not {OwnContenderVerified:true,RequireManualBattles:true} ||
            !TacticalRules.IsOurPhase(first,viewer) || !SameBattleParticipant(first,last,viewer) ||
            !ObservedPhaseExit(before,after,first,last,viewer) || first.CurrentRound!=q.Round ||
            first.ViewerTurn.CurrentTurn!=q.BattleTurn || first.BattleState!=q.Phase ||
            first.Report?.OwnEndRoundCount is not int n || n<0 || (long)n+1!=last.Report?.OwnEndRoundCount ||
            last.CurrentRound is not int final || last.ViewerTurn.CurrentTurn<q.BattleTurn ||
            last.BattleState is not ("ContenderRound" or "ContenderRoundAcknowledge" or "WaitingSandboxTurnBegin" or "Result" or "ResultAcknowledge"))
            return null;
        return new(a.GameId,a.LoadId,viewer,turn,z.SandboxFrame,q.BattleGuid,q.BattleTurn,q.Round,
            last.ViewerTurn.CurrentTurn,final,last.BattleState){SourceReceipt=receiptId};
    }
}
