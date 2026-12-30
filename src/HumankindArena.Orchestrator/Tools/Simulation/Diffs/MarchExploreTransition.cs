using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // A reinforcement candidate is only an option. Actual participation, a lock or
    // a conflicting roster makes the additional route observation unsafe.
    private static HashSet<ulong>? FreeRouteRoster(EmpireCompleteHumanView page,ArmyCompleteState actor)
    {
        var side=page.Military;
        ulong id=actor.ArmyGuid;
        if(id==0 || actor is not {State:"Idle",IsLocked:false,IsRetreating:false,
                OwnCondition:{OwnRosterVerified:true,IsLockedByBattle:false}} ||
            actor.ViewerBattleSlot>=0 || actor.NativeBattleIndex>=0 || actor.Units is not {Count:>0} ||
            actor.Units.Count!=actor.UnitsTotalCount || side.OwnArmyCount!=side.OwnArmies.Count ||
            side.OwnArmiesTotalCount!=side.OwnArmies.Count)return null;
        var members=new HashSet<ulong>();
        foreach(var unit in actor.Units)
            if(unit?.UnitGuid is not ulong key || key==0 || !members.Add(key))return null;
        if(side.OwnArmies.Any(other=>other==null || other.ArmyGuid==0 || other.OwnerEmpireIndex!=page.Meta.EmpireIndex ||
            other.ArmyGuid!=id && (other.Column==actor.Column && other.Row==actor.Row || other.Units==null ||
                other.Units.Any(u=>u?.UnitGuid is not >0 || members.Contains(u.UnitGuid.Value)))) ||
            side.VisibleForeignArmies?.Any(other=>other==null || other.Column==actor.Column && other.Row==actor.Row)!=false ||
            side.ActiveBattles==null || side.ActiveBattles.Any(battle=>battle==null ||
                battle.AttackerMainArmyGuid==id || battle.DefenderMainArmyGuid==id ||
                battle.Report?.Attacker?.ArmyGuid==id || battle.Report?.Defender?.ArmyGuid==id ||
                battle.Report is {} report && (report.Units==null ||
                    report.Units.Any(u=>u==null || u.ArmyGuid==id || actor.Units.Any(m=>m.UnitGuid==u.UnitGuid)))))return null;
        return members;
    }

    // A queued order can disable exploration without spending a movement step.
    // Only add this observation for a new, visible destination on an unchanged cell.
    private static string QueuedExploreTransition(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,ulong id)
    {
        if(before.Meta.BridgeVersion!="0.6.20" || ticket.PathResultStatus!="Success" ||
            before.Meta.EmpireGuid==0 || before.Meta.EmpireGuid!=after.Meta.EmpireGuid ||
            before.Meta.WorldSeed.HasValue || after.Meta.WorldSeed.HasValue || !before.Meta.IsAlive || !after.Meta.IsAlive ||
            FieldIdentity.Army(before,id) is not {IsAutoExplore:true,GoToDestinationTileIndex:null,
                GoToDestinationTurn:null,OwnCondition.HasGoToAction:false} old ||
            FieldIdentity.Army(after,id) is not {IsAutoExplore:false,GoToDestinationTileIndex:int target,
                GoToDestinationTurn:>=0 and <int.MaxValue,OwnCondition.HasGoToAction:true} current ||
            old.TileIndex!=current.TileIndex || current.TileIndex==target ||
            ticket.SubmittedTargetTile is int submitted && submitted!=target ||
            FreeRouteRoster(before,old)==null || FreeRouteRoster(after,current)==null ||
            !RouteDisclosure.CurrentCell(before,target) || !RouteDisclosure.CurrentCell(after,target) ||
            !ClearTransitCell(before,old,false) || !ClearTransitCell(after,current,false))return "";
        return MarchExploreTransition(cmd,ticket,before,after);
    }

    // This is additional feedback on an already verified move. A flag
    // change alone can never prove that a route was followed.
    internal static string MarchExploreTransition(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        if(cmd.ActionType!="move_army" || !BoundNativeChange(cmd,ticket,"OrderGoTo",before,after) ||
            !ConsistentNativeResult(ticket) || !IdentifiedObservation(before) || !IdentifiedObservation(after) ||
            before.Meta.BridgeVersion!=after.Meta.BridgeVersion || !PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion) ||
            before.UnavailableSections?.Count!=0 || after.UnavailableSections?.Count!=0 ||
            before.Meta.SeatObservationSequence is not >0 || after.Meta.SeatObservationSequence is not >0 ||
            before.Meta.SeatObservationSequence>=after.Meta.SeatObservationSequence ||
            before.Meta.CapturedAtUtc==default || before.Meta.CapturedAtUtc>=after.Meta.CapturedAtUtc ||
            !ulong.TryParse(cmd.Parameters?.GetValueOrDefault("armyGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var id) ||
            id==0 || id.ToString(CultureInfo.InvariantCulture)!=cmd.Parameters["armyGuid"] ||
            !int.TryParse(cmd.Parameters.GetValueOrDefault("tileIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int target) ||
            target.ToString(CultureInfo.InvariantCulture)!=cmd.Parameters["tileIndex"] ||
            FieldIdentity.Army(before,id) is not {IsAutoExplore:bool was} old ||
            FieldIdentity.Army(after,id) is not {IsAutoExplore:bool now} current || now==was ||
            !MovementCellsMatch(before.Meta,after.Meta,old,current,target) ||
            !ExploreLocation(before,old) || !ExploreLocation(after,current) ||
            old.TileIndex==current.TileIndex && (current.GoToDestinationTileIndex!=target ||
                current.OwnCondition?.HasGoToAction!=true || old.GoToDestinationTileIndex==target) ||
            old.Units is not {Count:>0} || current.Units is not {Count:>0})return "";
        var start=old.Units.Select(x=>x?.UnitGuid).Order().ToArray();
        if(start.Any(x=>x is null or 0) || start.Distinct().Count()!=start.Length ||
            !start.SequenceEqual(current.Units.Select(x=>x?.UnitGuid).Order()))return "";
        string advice=now?"It is now on.":"It is already off. No disable order needed.";
        return $" AutoExplore changed {was} -> {now} for army {id} (F{before.Meta.SandboxFrame} -> F{after.Meta.SandboxFrame}). {advice}";
    }
}
