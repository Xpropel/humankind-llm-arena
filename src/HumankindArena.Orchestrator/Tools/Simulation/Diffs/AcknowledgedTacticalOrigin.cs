using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Acknowledgement has no actionable tactical cursor. Check a past own position
    // against the selected native impact without granting a cell or reading terrain.
    private static bool AcknowledgedTacticalOrigin(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,BattleCompleteState old,BattleCompleteState next,
        BattleCellRequest q,BattleReportUnitDto prior,BattleReportUnitDto actor)
    {
        var a=before.Meta;
        var z=after.Meta;
        if(q.PenultimateTileIndex is not int via || old.BattleState!="ContenderRound" ||
           next.BattleState!="ContenderRoundAcknowledge" || a.BridgeVersion!="0.6.20" ||
           !BoundNativeChange(cmd,ticket,"OrderBattleMoveAndAttack",before,after) || !ConsistentNativeResult(ticket) ||
           ticket.OutcomeKind is not (OrderOutcomeKind.PendingOrUnverified or OrderOutcomeKind.Applied) ||
           ticket.ObservedEndDeployment!=null || ticket.ObservedLicenseChange!=null || ticket.ObservedPingAcknowledgement!=null ||
           ticket.SubmittedTargetTile!=null || ticket.SubmittedTargetKind!=null || ticket.SubmittedVisibleSettlement!=null ||
           ticket.PathResultStatus!=null || a.WorldSeed!=null || z.WorldSeed!=null || a.Turn<1 ||
           !a.IsAlive || !z.IsAlive || a.EmpireGuid==0 || a.EmpireGuid!=z.EmpireGuid ||
           a.NumberOfMajorEmpires!=z.NumberOfMajorEmpires || q.Viewer>=a.NumberOfMajorEmpires ||
           a.SeatObservationSequence is not >0 || z.SeatObservationSequence is not >0 ||
           z.SeatObservationSequence<=a.SeatObservationSequence || a.CapturedAtUtc==default ||
           a.CapturedAtUtc.Offset!=TimeSpan.Zero || z.CapturedAtUtc.Offset!=TimeSpan.Zero || z.CapturedAtUtc<=a.CapturedAtUtc ||
           a.WorldWidth<=0 || a.WorldHeight<=0 || !SameBattleParticipant(old,next,q.Viewer) ||
           old.Report?.OwnEndRoundCount is not >=0 || next.Report?.OwnEndRoundCount!=old.Report.OwnEndRoundCount ||
           ticket.ObservedTargetImpact is not {OwnIsDead:false,PrimaryAttackDamage:>0m and <1m} hit ||
           hit.AttackOrigin!=via || hit.SelectionFrame!=a.SandboxFrame || hit.ObservedAtFrame is not int observed ||
           observed<=a.SandboxFrame || observed>z.SandboxFrame || !OwnAttackEvent(prior,actor,true) ||
           !BattleImpactChecks.MatchesActor(before,cmd,ticket,q,actor,z.SandboxFrame))return false;

        // The public tag alone does not identify an opponent. Require both
        // authorized contact readings to agree with the independently bound hit.
        return Read(before,old,prior,false) is decimal first && Read(after,next,actor,true) is decimal last &&
               first-last==hit.PrimaryAttackDamage;

        decimal? Read(EmpireCompleteHumanView view,BattleCompleteState battle,BattleReportUnitDto own,bool returned)
        {
            var t=battle.ViewerTurn;
            int width=a.WorldWidth;
            long size=(long)width*a.WorldHeight;
            int tile=returned?via:q.From;
            if(!BattleCellVisibility.Current(battle,q.Viewer) || battle.BattleGuid!=q.BattleGuid ||
               battle.CurrentRound!=q.Round || t.CurrentTurn!=q.BattleTurn || battle.EmpirePlayingIndex!=q.Viewer ||
               !t.RequireManualBattles || !t.PlayerControlEnabled || t.ForceAIControl!=false || t.AutoDeploy!=false ||
               battle.Report.Warnings?.Count!=0 || battle.Report.Units==null || battle.Report.Units.Any(u=>u==null) ||
               battle.BattleUnits==null || battle.BattleUnits.Any(u=>u==null) ||
               view.Map?.HexTilesIncluded!=true || view.Map.ExploredHexTiles==null || view.Map.ExploredHexTiles.Any(h=>h==null) ||
               tile<0 || tile>=size || via<0 || via>=size || q.To<0 || q.To>=size ||
               t.BattleSightOnly?.Count(i=>i==via)!=1 || t.BattleSightOnly.Contains(q.To) ||
               t.VisibleArenaTiles?.Count(i=>i==q.To)!=1 || t.VisibleArenaTiles.Contains(via) ||
               view.Map.ExploredHexTiles.Where(h=>h.TileIndex==via).Take(2).ToArray() is not [var cell] ||
               cell.Column!=via%width || cell.Row!=via/width || cell.VisibilityState is not ("Detected" or "ExploredFogged") ||
               view.Map.ExploredHexTiles.Count(h=>h.TileIndex==q.To)!=1 || !TacticalGuard.LiveCell(view,battle,q.To))
                return null;

            var rows=battle.Report.Units;
            var cards=battle.BattleUnits;
            if(own.ArmyGuid==0 || own.UnitGuid==0 || own.BattleUnitGuid!=q.Unit || own.EmpireIndex!=q.Viewer ||
               own.BattleUnitState!="Deployed" || string.IsNullOrWhiteSpace(own.DefinitionName) ||
               own.HealthRatio is not (>0 and <=1) || own.Column!=tile%width || own.Row!=tile/width ||
               TacticalGuard.UnitAt(battle,tile)!=own || rows.Count(u=>u.BattleUnitGuid==q.Unit || u.UnitGuid==own.UnitGuid)!=1 ||
               rows.Count(u=>u.TileIndex==via)!=(returned?1:0) ||
               (!returned && cards.Any(u=>u.TileIndex==via)))return null;
            if(returned && (cards.Where(u=>u.TileIndex==via || u.OwnBattleUnitGuid==q.Unit).Take(2).ToArray() is not [var marker] ||
               marker.OwnBattleUnitGuid!=q.Unit || !marker.BattleSightOnly || !Agrees(marker,own)))return null;

            if(TacticalGuard.UnitAt(battle,q.To) is not {BattleUnitGuid:0,UnitGuid:0,ArmyGuid:0,ViewerTurn:null,
                   HealthRatio:>0 and <=1} target || rows.Count(u=>u.TileIndex==q.To)!=1 ||
               target.Column!=q.To%width || target.Row!=q.To/width || target.EmpireIndex==q.Viewer ||
               string.IsNullOrWhiteSpace(target.DefinitionName) ||
               TacticalGuard.ContactTag(target.EmpireIndex,target.DefinitionName)!=q.Target ||
               target.VisibleGroupRole!=TacticalGuard.UnitAt(old,q.To)?.VisibleGroupRole ||
               cards.Where(u=>u.TileIndex==q.To).Take(2).ToArray() is not [var card] || card.OwnBattleUnitGuid!=null ||
               card.BattleSightOnly || !Agrees(card,target) ||
               CityReadings.Value(null,target.HealthRatio) is not decimal ratio || ratio is <=0 or >1 ||
               (float)ratio!=target.HealthRatio)return null;
            return ratio;
        }

        static bool Agrees(BattleUnitDto card,BattleReportUnitDto row) =>
            card.IsVisibleToViewer && !card.IsDead && card.State=="Deployed" && row.BattleUnitState=="Deployed" &&
            card.EmpireIndex==row.EmpireIndex && card.TileIndex==row.TileIndex && card.Row==row.Row &&
            card.Column==row.Column && card.DefinitionName==row.DefinitionName && card.CombatHealthRatio==row.HealthRatio;
    }
}
