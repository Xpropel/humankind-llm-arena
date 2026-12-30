using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // One entire own formation at a single reserve entry. The queue belongs
    // to the player projection. The simulation supplies the independent
    // deployed state and membership, not a second copy of the queue order.
    static bool ObservedReserveHead(SimulationWitness s,J battle,J group,J army,string[] lineup,
        bool returned,int tile,out string[] tail)
    {
        tail=[];
        var v=battle.P("ViewerTurn");string force=JoinedNumber(army.P("Id"));
        if(lineup.Length<2 || !UniquePositive(lineup) || force=="" ||
           !v.B("OwnReserveQueuesComplete") || v.List("OwnReserves").ToArray() is not [var queue] ||
           !UniqueKeys(queue) || queue.P("EntryAvailable").ValueKind!=(returned?JsonValueKind.False:JsonValueKind.True) ||
           !queue.List("Units").Select(JoinedNumber).SequenceEqual(lineup.Skip(returned?1:0)) ||
           !queue.List("Reorderable").Select(JoinedNumber).SequenceEqual(lineup.Skip(returned?1:0)) ||
           !UniqueKeys(army) || !UniqueKeys(group) || !UniqueKeys(battle) ||
           !HasRows(battle,"BattleUnits") || !HasRows(group,"Units"))return false;
        var identity=new List<string>();var roster=new HashSet<string>();
        var reports=battle.P("Report").List("Units").ToArray();
        var cells=battle.List("BattleUnits").ToArray();
        foreach(string id in lineup){
            bool head=id==lineup[0],placed=returned && head;
            string state=placed?"Deployed":head?"Deploying":"Reserve";
            if(reports.Where(r=>r.P("BattleUnitGuid").Value()==id).Take(2).ToArray() is not [var own] ||
               JoinedNumber(own.P("BattleUnitGuid"))!=id || JoinedNumber(own.P("ArmyGuid"))!=force ||
               own.I("EmpireIndex")!=s.Viewer || !own.B("IsVisibleToViewer") || !FieldFalse(own,"IsDead") ||
               !own.P("ViewerTurn").Known() || own.P("IsUndeployed").ValueKind!=(placed?JsonValueKind.False:JsonValueKind.True) ||
               !MemoryName(own.S("DefinitionName")) || own.I("TileIndex")!=tile || own.S("BattleUnitState")!=state ||
               group.List("Units").Where(r=>r.P("Id").Value()==id).Take(2).ToArray() is not [var native] ||
               JoinedNumber(native.P("Id"))!=id || native.S("State")!=state || !ExactSite(native,own,s.Width,s.Height) ||
               native.I("UnitHealth")<=0 || native.I("UnitHealth")>s.Scale ||
               own.P("HealthRatio").D()!=native.I("UnitHealth")/(decimal)s.Scale ||
               cells.Count(c=>c.P("OwnBattleUnitGuid").Value()==id)!=(placed?1:0))return false;
            string member=JoinedNumber(own.P("UnitGuid"));
            if(member=="" || !roster.Add(member) ||
               reports.Count(r=>r.I("EmpireIndex")==s.Viewer && r.P("UnitGuid").Value()==member)!=1 ||
               s.Actual.List("Armies").SelectMany(g=>g.List("Units")).Count(x=>x.Value()==member)!=1)return false;
            if(!head)identity.Add(id+"/"+member+"/"+force+"/"+native.I("UnitHealth")+"/"+own.S("DefinitionName"));
        }
        if(!army.List("Units").Select(JoinedNumber).Order().SequenceEqual(roster.Order()))return false;
        tail=identity.ToArray();
        return true;
    }
}
