using HumankindArena.Contracts;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // The target-death ticket does not attribute any loss on our side. Only add
    // a state from this participant's own report at the returned frame.
    private static string OwnDeathAtAcknowledgement(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        BattleCompleteState previous,BattleCompleteState? current,BattleCellRequest q,GameActionResultDto ticket)
    {
        var m=before.Meta;var n=after.Meta;
        if(current==null || ticket.ObservedTargetDeath is not {} proof || q.From!=proof.AttackOrigin ||
            ticket.OrderType!="OrderBattleAttack" ||
            !ConsistentNativeResult(ticket) || !ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) ||
            m.WorldSeed.HasValue || n.WorldSeed.HasValue || !m.IsAlive || !n.IsAlive || m.EmpireGuid==0 ||
            m.EmpireGuid!=n.EmpireGuid || m.WorldWrap!=n.WorldWrap || m.WorldWidth<=0 || m.WorldHeight<=0 ||
            m.WorldWidth!=n.WorldWidth || m.WorldHeight!=n.WorldHeight || m.SeatObservationSequence is not >0 ||
            n.SeatObservationSequence is not >0 || n.SeatObservationSequence<=m.SeatObservationSequence ||
            m.CapturedAtUtc==default || n.CapturedAtUtc<=m.CapturedAtUtc || previous.BattleState!="ContenderRound" ||
            previous.ViewerTurn.OwnRetreatInProgress!=false || current.BattleState!="ContenderRoundAcknowledge" ||
            current.ViewerTurn==null || current.ViewerTurn.OwnRetreatInProgress==true ||
            previous.AttackerEmpireIndex!=current.AttackerEmpireIndex || previous.DefenderEmpireIndex!=current.DefenderEmpireIndex ||
            previous.ViewerTurn.OwnGroupRole!=current.ViewerTurn.OwnGroupRole)return "";
        BattleReportUnitDto? Actor(EmpireCompleteHumanView v,BattleCompleteState b)
        {
            var t=b.ViewerTurn;
            if(!BattleCellVisibility.Current(b,q.Viewer) || !t.PlayerControlEnabled || t.ForceAIControl!=false ||
                t.AutoDeploy!=false || t.CurrentTurn!=q.BattleTurn || b.CurrentRound!=q.Round || t.ViewerRole!=t.OwnGroupRole ||
                v.Military.ActiveBattles.Count(x=>x?.BattleGuid==q.BattleGuid)!=1 ||
                v.Map is not {HexTilesIncluded:true,ExploredHexTiles:{} cells} || t.VisibleArenaTiles==null ||
                t.VisibleArenaTiles.Count(i=>i==q.From)!=1 || t.BattleSightOnly?.Contains(q.From)==true ||
                cells.Where(x=>x?.TileIndex==q.From).Take(2).ToArray() is not [var tile] || tile.VisibilityState!="LiveVisible" ||
                tile.Column!=q.From%m.WorldWidth || tile.Row!=q.From/m.WorldWidth ||
                b.Report.Units?.Where(u=>u!=null && (u.BattleUnitGuid==q.Unit ||
                    u.UnitGuid==proof.OwnUnitGuid)).Take(2).ToArray() is not [var self] ||
                self.EmpireIndex!=q.Viewer || self.BattleUnitGuid!=q.Unit || self.UnitGuid!=proof.OwnUnitGuid ||
                self.ArmyGuid==0 || self.IsUndeployed || !self.IsVisibleToViewer || self.TileIndex!=q.From ||
                self.Column!=tile.Column || self.Row!=tile.Row || self.ViewerTurn==null)return null;
            return self;
        }
        if(Actor(before,previous) is not {IsDead:false,BattleUnitState:"Deployed",HealthRatio:>0 and <=1} first ||
            Actor(after,current) is not {IsDead:true,BattleUnitState:"Dead",HealthRatio:0} last ||
            previous.BattleUnits?.Where(x=>x?.TileIndex==q.From).Take(2).ToArray() is not [var start] ||
            start.EmpireIndex!=q.Viewer || !start.IsVisibleToViewer || start.IsDead ||
            start.Column!=first.Column || start.Row!=first.Row ||
            first.ArmyGuid!=last.ArmyGuid || string.IsNullOrWhiteSpace(first.DefinitionName) || first.DefinitionName!=last.DefinitionName ||
            first.ViewerTurn.AttackCount is not >=0 || (long)first.ViewerTurn.AttackCount+1!=last.ViewerTurn.AttackCount ||
            first.ViewerTurn.MoveAttackCount is not >=0 || first.ViewerTurn.MoveAttackCount!=last.ViewerTurn.MoveAttackCount ||
            current.BattleUnits?.Any(x=>x==null || x.TileIndex==q.From && !x.IsDead)!=false ||
            current.Report.Units.Any(x=>x==null || x.TileIndex==q.From && !x.IsDead))return "";
        return FormattableString.Invariant($" Your report marks battleUnitId={q.Unit} Dead at F{n.SandboxFrame}.");
    }
}
