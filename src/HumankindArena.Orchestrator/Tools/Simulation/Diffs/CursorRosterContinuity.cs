using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Validate just the formations named by the cursor. Other own armies may
    // recruit, fight or move independently during a simultaneous turn.
    private static bool CursorRosterContinuity(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        ulong source,ulong? recipient,IReadOnlyCollection<ulong> selected,int target)
    {
        if(before.Meta.Turn<=0 || !before.Meta.IsAlive || selected.Count==0 ||
            selected.Count!=selected.Distinct().Count() || before.Military?.OwnArmies==null ||
            after.Military?.OwnArmies==null || before.Map?.HexTilesIncluded!=true || after.Map?.HexTilesIncluded!=true)return false;
        var original=FieldOperationRules.Army(before,source);
        var receiving=recipient is ulong dest?FieldOperationRules.Army(before,dest):null;
        if(original==null || recipient.HasValue && (receiving==null || receiving==original || receiving.TileIndex!=target))return false;

        var units=new HashSet<ulong>();
        var actors=new HashSet<ulong>{source};
        if(recipient.HasValue)actors.Add(recipient.Value);
        bool Formation(EmpireCompleteHumanView v,ArmyCompleteState a,bool occupying)
        {
            if(a.ArmyGuid==0 || a.OwnCondition?.OwnRosterVerified!=true ||
                a.Units==null || a.UnitsTotalCount<1 || a.Units.Count!=a.UnitsTotalCount ||
                !MovementCellsMatch(v.Meta,v.Meta,a,a,a.TileIndex))return false;
            var cell=FieldOperationRules.Visible(v,a.TileIndex);
            if(cell==null || a.TerritoryIndex<0 || cell.TerritoryIndex!=a.TerritoryIndex ||
                cell.Column!=a.Column || cell.Row!=a.Row || occupying && cell.VisibleArmyGuid!=a.ArmyGuid)return false;
            foreach(var u in a.Units){
                if(u?.UnitGuid is not ulong id || id==0 || string.IsNullOrWhiteSpace(u.DefinitionName) ||
                    !ViewerUnitFacts.TryLocate(v,id,out var group,out _) || group!=a)return false;
            }
            return true;
        }
        if(!Formation(before,original,true) || receiving!=null && !Formation(before,receiving,true))return false;
        var holding=new HashSet<ulong>();
        foreach(var prior in new[]{original,receiving}){
            if(prior==null)continue;
            foreach(var u in prior.Units){
                ulong id=u.UnitGuid!.Value;
                if(!units.Add(id) || !ViewerUnitFacts.TryLocate(after,id,out var next,out var now) ||
                    !string.Equals(u.DefinitionName,now.DefinitionName,StringComparison.Ordinal))return false;
                bool selectedHere=prior==original && selected.Contains(id);
                bool travelling=selectedHere && next.TileIndex!=target;
                if(travelling && (next.OwnCondition?.HasGoToAction!=true || next.GoToDestinationTileIndex!=target))return false;
                if(!selectedHere && (next.ArmyGuid!=prior.ArmyGuid || next.TileIndex!=prior.TileIndex))return false;
                if(holding.Add(next.ArmyGuid) && !Formation(after,next,!travelling))return false;
                actors.Add(next.ArmyGuid);
            }
        }
        if(!selected.All(id=>original.Units.Any(u=>u.UnitGuid==id)))return false;
        foreach(var v in new[]{before,after}){
            var air=v.Military.OwnSquadrons;
            if(air==null || air.Any(s=>s==null || actors.Contains(s.SquadronGuid) || s.Units==null ||
                s.Units.Any(u=>u?.UnitGuid is not ulong uid || uid==0 || units.Contains(uid))))return false;
        }
        return true;
    }
}