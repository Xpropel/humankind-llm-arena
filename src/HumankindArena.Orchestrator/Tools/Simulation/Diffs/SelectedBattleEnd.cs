using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Describe only the selected member's UnitEndTurn. A retained round must
    // still show its finished state. Acknowledgement has reset the round flags.
    private static string SelectedEndUnitNote(GameActionCommandDto cmd,GameActionResultDto ticket,BattleCellRequest q,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,BattleCompleteState old,BattleCompleteState next)
    {
        var a=before.Meta;
        var z=after.Meta;
        int me=q.Viewer,w=a.WorldWidth,from=q.From;
        bool sameRound=next.BattleState=="ContenderRound" && next.CurrentRound==q.Round &&
            TacticalRules.IsOurPhase(old,me) && TacticalRules.IsOurPhase(next,me);
        if (!MatchingAcknowledgement(cmd,ticket,"OrderBattleEndUnitRound") || !ConsistentNativeResult(ticket) ||
            ticket.ObservedEndRound!=null || ticket.ObservedEndDeployment!=null || ticket.ObservedTargetDeath!=null ||
            ticket.ObservedTargetImpact!=null || ticket.ObservedBattleMove!=null || ticket.ObservedWallBreach!=null ||
            ticket.ObservedBuyout!=null || ticket.ObservedDisband!=null || ticket.ObservedLicenseChange!=null ||
            ticket.ObservedPingAcknowledgement!=null || ticket.ObservedAirReport!=null || ticket.EngagementReceipt!=null ||
            !PlayerViewBoundary.SameFrameScope(before,after) || !IdentifiedObservation(before) ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) || !a.IsAlive || !z.IsAlive ||
            a.EmpireGuid==0 || a.EmpireGuid!=z.EmpireGuid || a.WorldSeed!=null || z.WorldSeed!=null || a.Turn<1 ||
            a.SeatObservationSequence is not >0 || !(z.SeatObservationSequence>a.SeatObservationSequence) ||
            a.CapturedAtUtc==default || a.CapturedAtUtc>=z.CapturedAtUtc || a.EmpireIndex!=me ||
            w<=0 || from<0 || from>=(long)w*a.WorldHeight || q.Unit==q.BattleGuid || q.Round==int.MaxValue ||
            old.BattleState!="ContenderRound" || next.ViewerTurn.CurrentTurn!=q.BattleTurn ||
            !sameRound && (next.BattleState!="ContenderRoundAcknowledge" || next.CurrentRound!=q.Round+1) ||
            old.Report?.OwnEndRoundCount is not int ends || ends<0 || next.Report?.OwnEndRoundCount!=ends)return "";

        BattleReportUnitDto? Member(EmpireCompleteHumanView view,BattleCompleteState b,bool ended)
        {
            var turn=b.ViewerTurn;
            if (b.IsFinished || b.ArenaSize<1 || b.AttackerEmpireIndex<0 || b.DefenderEmpireIndex<0 ||
                b.AttackerEmpireIndex==b.DefenderEmpireIndex || turn.OwnContenderVerified!=true ||
                turn.OwnGroupRole!=(b.AttackerEmpireIndex==me?"Attacker":"Defender") || turn.ViewerRole!=turn.OwnGroupRole ||
                !turn.PlayerControlEnabled || !turn.RequireManualBattles || turn.ForceAIControl!=false || turn.AutoDeploy!=false ||
                b.Report?.Available!=true || b.Report.RoundCount!=b.CurrentRound || b.Report.SimulationBattleState!=b.BattleState ||
                b.BattleUnits?.Where(u=>u!=null && (u.OwnBattleUnitGuid==q.Unit ||
                    u.TileIndex==from && u.IsVisibleToViewer && !u.IsDead)).Take(2).ToArray() is not [var live] ||
                live.OwnBattleUnitGuid!=q.Unit || live.EmpireIndex!=me || !live.IsVisibleToViewer || live.IsDead ||
                live.State!="Deployed" || live.TileIndex!=from || live.Column!=from%w || live.Row!=from/w ||
                live.OwnActionDoneInBattleFlags!=(ended?"HasEndedRound":"HasNotPlayed") ||
                TacticalGuard.UnitAt(b,from) is not {} unit || unit.BattleUnitGuid!=q.Unit || unit.EmpireIndex!=me ||
                unit.UnitGuid==0 || unit.ArmyGuid==0 || string.IsNullOrWhiteSpace(unit.DefinitionName) ||
                unit.BattleUnitState!="Deployed" || unit.Column!=from%w || unit.Row!=from/w ||
                unit.HealthRatio is not (>0 and <=1) || unit.ViewerTurn is not {AttackCount:0,MoveAttackCount:0} actor ||
                sameRound && (live.CombatHealthRatio!=unit.HealthRatio || live.DefinitionName!=unit.DefinitionName) ||
                (sameRound && ended
                    ? actor is not {IsTurnFinished:true,IsDeployedAndIdle:false,
                        OwnRoundActions:{EnumType:"BattleUnitAction",MaskHex:"0x10000",Names:["HasEndedRound"]}}
                    : actor is not {IsTurnFinished:false,IsDeployedAndIdle:true,
                        OwnRoundActions:{EnumType:"BattleUnitAction",MaskHex:"0x0",Names:{Length:0}}}) ||
                actor.EndUnitOrderCount!=(ended?1:0) || b.Report.Units==null ||
                b.Report.Units.Count(u=>u?.BattleUnitGuid==q.Unit)!=1 ||
                view.Military?.ActiveBattles is not {Count:>0} all ||
                all.Any(g=>g?.Report is not {Available:true,Units:not null} || g.Report.Units.Any(u=>u==null)) ||
                all.SelectMany(g=>g.Report.Units).Count(u=>u.EmpireIndex==me &&
                    (u.UnitGuid==unit.UnitGuid || u.BattleUnitGuid==q.Unit))!=1)return null;
            return unit;
        }
        if (Member(before,old,false) is not {} prior || Member(after,next,true) is not {} current ||
            prior.UnitGuid!=current.UnitGuid || prior.ArmyGuid!=current.ArmyGuid || prior.DefinitionName!=current.DefinitionName ||
            (sameRound ? prior.HealthRatio!=current.HealthRatio : !(prior.HealthRatio>current.HealthRatio)))return "";
        return FormattableString.Invariant($" Own battleUnitId={q.Unit} recorded end_unit in round {q.Round}. Your side's end_round count stayed at {ends}.");
    }
}
