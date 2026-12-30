using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Only extend a verified join. A reserve queue entry is a current state,
    // not a deployment receipt or a guarantee the next request will succeed.
    internal static string JoinedReserveAtEdge(GameActionCommandDto command,GameActionResultDto ticket,
        int me,EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        var p=command.Parameters;
        if(command.ActionType!="goto_and_join_battle" || p is not {Count:5} ||
           p.GetValueOrDefault("maxTurns")!="1" || p.GetValueOrDefault("acceptDirectTransition")!="true" ||
           !ulong.TryParse(p.GetValueOrDefault("armyGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var actor) ||
           !ulong.TryParse(p.GetValueOrDefault("battleGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var battle) ||
           !int.TryParse(p.GetValueOrDefault("tileIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out var tile) ||
           actor==0 || battle==0 || actor==battle || tile<0 || !ticket.Succeeded || ticket.IsTimeout ||
           string.IsNullOrWhiteSpace(command.ActionId) || ticket.ActionId!=command.ActionId || ticket.ActionType!=command.ActionType ||
           ticket.OrderType!="OrderGoToAndJoinBattle" || !HasConsistentValidDispatch(ticket) || ticket.PostOrderResponseValue!=1 || ticket.PathResultStatus!="Success" ||
           ticket.EngagementReceipt!=null || ticket.EngineFailureFlags?.Count>0 || !string.IsNullOrEmpty(ticket.FailureCode))return "";
        var m=before.Meta;var n=after.Meta;
        if(!PlayerViewBoundary.SameFrameScope(before,after) || !IdentifiedObservation(before) ||
           !ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) ||
           m.Turn<1 || m.EmpireIndex!=me || me<0 || !m.IsAlive || !n.IsAlive || m.WorldSeed!=null || n.WorldSeed!=null ||
           m.EmpireGuid==0 || m.EmpireGuid!=n.EmpireGuid || m.BridgeVersion!=n.BridgeVersion ||
           m.WorldWidth<1 || m.WorldHeight<1 || (long)m.WorldWidth*m.WorldHeight>int.MaxValue ||
           m.WorldWidth!=n.WorldWidth || m.WorldHeight!=n.WorldHeight || m.WorldWrap!=n.WorldWrap ||
           tile>=m.WorldWidth*m.WorldHeight || m.SandboxFrame>=n.SandboxFrame || m.CapturedAtUtc==default ||
           m.CapturedAtUtc>=n.CapturedAtUtc || m.SeatObservationSequence is not >0 ||
           !(m.SeatObservationSequence<n.SeatObservationSequence) || m.ObservationSequence is not >0 ||
           !(m.ObservationSequence<n.ObservationSequence))return "";
        int turn=-1,round=-1,defender=-1;ulong unit=0;
        BattleCompleteState? Record(EmpireCompleteHumanView v,bool joined){
            if(v.UnavailableSections is not {Count:0} ||
               v.Military?.OwnArmies?.Where(a=>a?.ArmyGuid==actor).Take(2).ToArray() is not [var a] ||
               a.OwnerEmpireIndex!=me || a.UnitsTotalCount!=1 || a.Units is not [{UnitGuid:>0} one] ||
               a.IsLocked!=joined || a.OwnCondition?.IsLockedByBattle!=joined || a.State!=(joined?"Attacking":"Idle") ||
               a.TileIndex<0 || a.TileIndex>=m.WorldWidth*m.WorldHeight || a.Column!=a.TileIndex%m.WorldWidth ||
               a.Row!=a.TileIndex/m.WorldWidth || (a.TileIndex==tile)!=joined ||
               v.Military.ActiveBattles?.Where(t=>t?.BattleGuid==battle).Take(2).ToArray() is not [var b] ||
               b.IsFinished || b.BattleState!="ContenderRound" || b.EmpirePlayingIndex!=me ||
               b.AttackerEmpireIndex!=me || b.DefenderEmpireIndex<0 || b.DefenderEmpireIndex==me ||
               b.CurrentRound is not int stage || stage<0 || !(b.MaximumRoundCount>stage) ||
               b.ViewerTurn is not {OwnContenderVerified:true,ViewerRole:"Attacker",OwnGroupRole:"Attacker",
                 BattleState:"ContenderRound",PlayerControlEnabled:true,ForceAIControl:false,AutoDeploy:false,
                 OwnReserveQueuesComplete:true,CurrentTurn:>=0} t || t.EmpireIndex!=me ||
               t.VisibleReinforcementEdges?.Count(i=>i==tile)!=1 ||
               b.Report is not {Available:true,SimulationBattleState:"ContenderRound",Units:not null} report ||
               report.RoundCount!=stage || report.Units.Any(u=>u==null) || !ReserveQueueChecks.Valid(b,me))return null;
            if(!joined){turn=t.CurrentTurn;round=stage;unit=one.UnitGuid.Value;defender=b.DefenderEmpireIndex;}
            if(turn!=t.CurrentTurn || round!=stage || defender!=b.DefenderEmpireIndex || unit!=one.UnitGuid ||
               v.Military.OwnArmies.Count(x=>x?.Units?.Any(y=>y?.UnitGuid==one.UnitGuid)==true)!=1)return null;
            return b;
        }
        if(Record(before,false) is not {} first || Record(after,true) is not {} last ||
           first.Report.Units.Any(u=>u.ArmyGuid==actor || u.UnitGuid==unit) ||
           last.Report.Units.Where(u=>u.ArmyGuid==actor || u.UnitGuid==unit).Take(2).ToArray() is not [var fresh] ||
           fresh.ArmyGuid!=actor || fresh.UnitGuid!=unit || fresh.EmpireIndex!=me || fresh.BattleUnitGuid==0 ||
           fresh.ViewerTurn==null || !fresh.IsVisibleToViewer || fresh.IsDead || !fresh.IsUndeployed ||
           fresh.BattleUnitState!="Deploying" || fresh.HealthRatio!=1 || fresh.TileIndex!=tile ||
           fresh.Column!=tile%m.WorldWidth || fresh.Row!=tile/m.WorldWidth)return "";
        ulong member=fresh.BattleUnitGuid;
        var prior=first.Report.Units.Where(x=>x.EmpireIndex==me).Select(x=>x.BattleUnitGuid).ToArray();
        if(member==actor || member==battle || member==unit || prior.Length==0 || prior.Contains(0UL) ||
           prior.Distinct().Count()!=prior.Length || first.Report.Units.Any(x=>x.BattleUnitGuid==member) ||
           last.Report.Units.Count(x=>x.BattleUnitGuid==member)!=1 ||
           !prior.Append(member).Order().SequenceEqual(last.Report.Units.Where(x=>x.EmpireIndex==me).Select(x=>x.BattleUnitGuid).Order()) ||
           ReserveQueueChecks.Find(last,me,member) is not {EntryAvailable:true,Units:[var single]} || single!=member)return "";
        return FormattableString.Invariant($" F{n.SandboxFrame} reserve battleUnitId={member} at ({fresh.Column},{fresh.Row}) is awaiting deployment. Recheck the current queue before deploy_reserve.");
    }
}
