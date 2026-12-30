using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static string WithMovePair(string feedback,GameActionCommandDto cmd,GameActionResultDto primary,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        if(!BoundNativeChange(cmd,primary,"OrderGoTo",before,after) || !ConsistentNativeResult(primary) ||
            !ulong.TryParse(cmd.Parameters.GetValueOrDefault("armyGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out ulong actor) ||
            !int.TryParse(cmd.Parameters.GetValueOrDefault("tileIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int target) ||
            cmd.Parameters["armyGuid"]!=actor.ToString(CultureInfo.InvariantCulture) ||
            cmd.Parameters["tileIndex"]!=target.ToString(CultureInfo.InvariantCulture))return feedback;
        var summary=FoundingMovement.MoveOrderLine(before,after,actor,target);
        bool warn;
        if(summary.Length==0)summary=ManualTransitPair(feedback,cmd,primary,before,after,actor,target,out warn);
        else warn=QualifyTransitPosition(before,after,actor,target,feedback);
        if(warn)
            summary+=" Map marker unconfirmed at the reported position. Check the military panel and map_hex there before targeting. Do not repeat move_army to check progress.";
        return summary.Length==0?feedback:feedback+"\n"+summary;
    }

    // MoveOrderLine has verified seat, view clocks, visible own positions, active
    // destination, exact MP and the same own roster. A missing marker establishes
    // neither occupancy nor a reason for the route still being active.
    private static bool QualifyTransitPosition(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        ulong actor,int target,string feedback)
    {
        if(FieldIdentity.Army(before,actor) is not {OwnCondition.CanFurtherGoToAction:bool} first ||
           FieldIdentity.Army(after,actor) is not {State:"Idle",IsRetreating:false,IsLocked:false,
             OwnCondition:{HasGoToAction:true,CanFurtherGoToAction:false}} last ||
           first.TileIndex==last.TileIndex || last.TileIndex==target || last.GoToDestinationTileIndex!=target ||
           last.Units.Any(u=>u.MovementRatioExact!=0m))return false;
        int width=before.Meta.WorldWidth;
        var lead=feedback.Split('\n')[0];
        string start=FormattableString.Invariant($"Army `{actor}` now at `({last.Column},{last.Row})` in Terr#");
        string goal=FormattableString.Invariant($"({target%width},{target/width})");
        if(!lead.StartsWith(start,StringComparison.Ordinal) ||
           lead.Split("MultiTurnGoTo=`"+goal+"`",StringSplitOptions.None).Length!=2 ||
           lead.Split("Destination "+goal+" remains active. Arrival is unconfirmed.",StringSplitOptions.None).Length!=2 ||
           feedback.Contains("Map marker unconfirmed at the reported position.",StringComparison.Ordinal))return false;
        return ClearTransitCell(before,first,false) && ClearTransitCell(after,last,true);
    }

    private static bool ClearTransitCell(EmpireCompleteHumanView v,ArmyCompleteState own,bool end)
    {
        var actor=own.ArmyGuid;
        var side=v.Military;var cells=v.Map.ExploredHexTiles;
        var ids=own.Units.Select(u=>u.UnitGuid).ToHashSet();
        return side.VisibleForeignArmies!=null && side.OwnSquadrons!=null &&
          !side.VisibleForeignArmies.Any(x=>x==null || x.TileIndex==own.TileIndex || x.ArmyGuid==actor) &&
          side.OwnArmies.Count(x=>x?.TileIndex==own.TileIndex || x?.ArmyGuid==actor)==1 &&
          !side.OwnSquadrons.Any(s=>s?.Units==null || s.Units.Any(u=>u?.UnitGuid is not >0 || ids.Contains(u.UnitGuid))) &&
          cells!=null && cells.All(h=>h!=null) &&
          cells.Count(h=>h.TileIndex==own.TileIndex)==1 &&
          FieldIdentity.Visible(v,own.TileIndex)?.VisibleArmyGuid==(end?0UL:actor) &&
          cells.Count(h=>h.VisibilityState=="LiveVisible" && h.VisibleArmyGuid==actor)==(end?0:1);
    }
}
