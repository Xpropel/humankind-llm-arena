using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Called only after an accepted join. Battle-level options do not apply to every new member.
    internal static string JoinedDuringDeployment(GameActionCommandDto command,GameActionResultDto ticket,
        int me,EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        var p=command.Parameters;
        if(command.ActionType!="goto_and_join_battle" || p is not {Count:5} ||
           p.GetValueOrDefault("maxTurns")!="1" || p.GetValueOrDefault("acceptDirectTransition")!="true" ||
           !ulong.TryParse(p.GetValueOrDefault("armyGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var actor) ||
           !ulong.TryParse(p.GetValueOrDefault("battleGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var battle) ||
           !int.TryParse(p.GetValueOrDefault("tileIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out var edge) ||
           actor==0 || battle==0 || actor==battle || edge<0 || me<0 || string.IsNullOrWhiteSpace(command.ActionId) ||
           !ticket.Succeeded || ticket.IsTimeout || ticket.ActionId!=command.ActionId || ticket.ActionType!=command.ActionType ||
           ticket.OrderType!="OrderGoToAndJoinBattle" || !HasConsistentValidDispatch(ticket) || ticket.PostOrderResponseValue!=1 ||
           ticket.PathResultStatus!="Success" || ticket.EngagementReceipt!=null || ticket.EngineFailureFlags?.Count>0 ||
           !string.IsNullOrEmpty(ticket.FailureCode) || !PlayerViewBoundary.SameFrameScope(before,after) ||
           !IdentifiedObservation(before) || before.Meta.EmpireIndex!=me)return "";
        var m=before.Meta;var n=after.Meta;
        int width=m.WorldWidth,height=m.WorldHeight;
        if(m.Turn<=0 || !m.IsAlive || !n.IsAlive || m.EmpireGuid==0 || m.EmpireGuid!=n.EmpireGuid ||
           m.WorldSeed!=null || n.WorldSeed!=null || string.IsNullOrEmpty(m.BridgeVersion) || m.BridgeVersion!=n.BridgeVersion ||
           width<=0 || height<=0 || (long)width*height>int.MaxValue || edge>=width*height ||
           m.SandboxFrame>=n.SandboxFrame || m.CapturedAtUtc==default || m.CapturedAtUtc>=n.CapturedAtUtc ||
           m.SeatObservationSequence is not >0 || !(n.SeatObservationSequence>m.SeatObservationSequence))return "";
        ulong[] members=[];int opponent=-1,limit=-1;
        BattleCompleteState? Side(EmpireCompleteHumanView v,bool added)
        {
            if(v.UnavailableSections is not {Count:0} ||
               v.Military?.OwnArmies?.Where(x=>x?.ArmyGuid==actor).Take(2).ToArray() is not [var a] ||
               a.OwnerEmpireIndex!=me || a.UnitsTotalCount!=2 || a.Units is not [{UnitGuid:>0},{UnitGuid:>0}] ||
               a.TileIndex<0 || a.TileIndex>=width*height || (a.TileIndex==edge)!=added ||
               a.Column!=a.TileIndex%width || a.Row!=a.TileIndex/width || a.State!=(added?"Defending":"Idle") ||
               a.IsLocked!=added || a.OwnCondition?.IsLockedByBattle!=added || a.OwnCondition.OwnRosterVerified!=true ||
               v.Military.ActiveBattles?.Where(z=>z?.BattleGuid==battle).Take(2).ToArray() is not [var b] ||
               (a.ViewerBattleSlot.HasValue && (!added || a.ViewerBattleSlot<0 || a.ViewerBattleSlot!=b.ViewerBattleSlot)) ||
               b.IsFinished || b.BattleState!="Deployment" || b.CurrentRound!=-1 || b.EmpirePlayingIndex!=-1 ||
               b.AttackerEmpireIndex<0 || b.AttackerEmpireIndex==me || b.DefenderEmpireIndex!=me || b.MaximumRoundCount is not >0 ||
               b.ViewerTurn is not {ViewerRole:"Defender",OwnGroupRole:"Defender",CurrentTurn:0,OwnContenderVerified:true,
                  RequireManualBattles:true,PlayerControlEnabled:true,ForceAIControl:false,DeploymentReady:false,AutoDeploy:false,
                  OwnReserveQueuesComplete:true,OwnReserves:{Count:0},VisibleArenaTiles:not null} t ||
               t.VisibleReinforcementEdges?.Count(x=>x==edge)!=1 || !TacticalRules.IsOurPhase(b,me) ||
               b.Reinforcements?.Where(x=>x?.ArmyGuid==actor).Take(2).ToArray() is not
                 [{OwnCandidate:true,IsThirdParty:false,IsVisibleToViewer:true,Role:"Defender"} candidate] ||
               candidate.EmpireIndex!=me || candidate.TileIndex!=a.TileIndex ||
               b.Report is not {Available:true,SimulationBattleState:"Deployment",RoundCount:-1,Units:not null} report ||
               report.Units.Any(x=>x==null) || !ReserveQueueChecks.Valid(b,me))return null;
            var ids=a.Units.Select(x=>x.UnitGuid!.Value).Order().ToArray();
            if(ids[0]==ids[1] || ids.Contains(actor) || ids.Contains(battle) ||
               v.Military.OwnArmies.Any(x=>x?.Units==null || x.Units.Any(u=>u?.UnitGuid is not >0)) ||
               ids.Any(id=>v.Military.OwnArmies.Sum(x=>x.Units.Count(u=>u.UnitGuid==id))!=1))return null;
            if(!added){members=ids;opponent=b.AttackerEmpireIndex;limit=b.MaximumRoundCount.Value;}
            return members.SequenceEqual(ids) && b.AttackerEmpireIndex==opponent && b.MaximumRoundCount==limit?b:null;
        }
        if(Side(before,false) is not {} prior || Side(after,true) is not {} arrived)return "";
        var first=prior.Report.Units;var last=arrived.Report.Units;
        bool Related(BattleReportUnitDto u)=>u.ArmyGuid==actor || members.Contains(u.UnitGuid);
        var added=last.Where(Related).ToArray();
        if(first.Any(Related) || added.Length!=members.Length || !added.Select(x=>x.UnitGuid).Order().SequenceEqual(members) ||
           added.Select(x=>x.BattleUnitGuid).Distinct().Count()!=added.Length ||
           added.Any(x=>x.ArmyGuid!=actor || x.EmpireIndex!=me || x.BattleUnitGuid==0 || x.ViewerTurn==null ||
             members.Contains(x.BattleUnitGuid) || x.BattleUnitGuid==battle || x.BattleUnitGuid==actor ||
             !x.IsVisibleToViewer || x.IsDead || !x.IsUndeployed || x.BattleUnitState!="BeforeBattle" ||
             x.TileIndex!=-1 || x.Column!=-1 || x.Row!=-1 || x.HealthRatio!=1 ||
             first.Any(old=>old.BattleUnitGuid==x.BattleUnitGuid) || last.Count(u=>u.BattleUnitGuid==x.BattleUnitGuid)!=1 ||
             TacticalRules.CanSelect(arrived,x,me,TacticalRules.Move) || TacticalRules.CanSelect(arrived,x,me,TacticalRules.Swap) ||
             TacticalRules.CanSelect(arrived,x,me,TacticalRules.Deploy)))return "";
        if(first.Where(x=>x.EmpireIndex==me).ToArray() is not [var old] ||
           last.Where(x=>x.EmpireIndex==me && !Related(x)).ToArray() is not [var kept] ||
           old.BattleUnitGuid==0 || old.BattleUnitGuid!=kept.BattleUnitGuid || old.UnitGuid==0 || old.UnitGuid!=kept.UnitGuid ||
           first.Count(u=>u.BattleUnitGuid==old.BattleUnitGuid || u.UnitGuid==old.UnitGuid)!=1 ||
           last.Count(u=>u.BattleUnitGuid==old.BattleUnitGuid || u.UnitGuid==old.UnitGuid)!=1 ||
           old.ArmyGuid==0 || old.ArmyGuid!=kept.ArmyGuid || old.TileIndex!=kept.TileIndex ||
           new[]{old,kept}.Any(x=>x.BattleUnitState!="Deployed" || x.HealthRatio!=1 || x.IsDead || x.IsUndeployed ||
             !x.IsVisibleToViewer || x.ViewerTurn==null || x.TileIndex<0 || x.TileIndex>=width*height ||
             x.Column!=x.TileIndex%width || x.Row!=x.TileIndex/width) ||
           !TacticalRules.Options(arrived,me).SequenceEqual(new[]{TacticalRules.Move,TacticalRules.Swap,TacticalRules.EndPlacement}))return "";
        return FormattableString.Invariant($" At F{n.SandboxFrame}, both new units are BeforeBattle and undeployed. Neither is listed for move_unit, swap_units or deploy_reserve. Recheck view_panel(tab=\"military\",targetId=\"battle:{battle}:roster\").");
    }
}
