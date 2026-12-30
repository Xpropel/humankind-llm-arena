using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Narrow confirmation edge. The two endpoints are local to the attacking
    // player. Another seat's command cannot create or repair this witness.
    sealed record ApproachEntry(int Deployed,int Reserve);

    static ApproachEntry? EnteredOwnDeployment(J before,J after,SimulationWitness left,
        SimulationWitness right,ApproachScope scope,string id)
    {
        if(!PositiveId(id) || !WitnessPair(left,right,scope.Turn,scope.Seat,left.Frame,right.Frame) ||
           left.Width!=scope.Width || left.Height!=scope.Height || left.Scale!=scope.Scale ||
           scope.Scale<1 || (long)scope.Width*scope.Height>int.MaxValue)return null;
        int limit=0,placed=0,waiting=0;
        var members=new Dictionary<string,(string Army,string Unit,int Health)>();
        foreach(bool returned in new[]{false,true}){
            var view=returned?after:before;
            var sample=returned?right:left;
            if(view.P("Meta").I("SandboxFrame")!=sample.Frame ||
               view.P("Military").List("ActiveBattles").ToArray() is not [var b] ||
               sample.Actual.List("Battles").ToArray() is not [var g] ||
               JoinedNumber(b.P("BattleGuid"))!=id || JoinedNumber(g.P("Id"))!=id)return null;
            var t=b.P("ViewerTurn");var ctl=g.P("Controls");var report=b.P("Report");
            string phase=returned?"Deployment":"Confirmation";
            if(b.S("BattleState")!=phase || g.S("State")!=phase || report.S("SimulationBattleState")!=phase ||
               t.S("BattleState")!=phase || b.I("MaximumRoundCount")<1 || b.I("MaximumRoundCount")!=g.I("MaxRound") ||
               !FieldFalse(ctl,"Deployment") || !FieldFalse(t,"DeploymentReady") || ctl.I("EndRoundCount")!=0 ||
               !HasRows(g,"Units") || !HasRows(b,"BattleUnits"))return null;
            if(!returned)limit=g.I("MaxRound");else if(g.I("MaxRound")!=limit)return null;
            var own=report.List("Units").Where(u=>u.I("EmpireIndex")==scope.Seat).ToArray();
            var pieces=b.List("BattleUnits").Where(u=>u.I("EmpireIndex")==scope.Seat).ToArray();
            var occupied=new HashSet<int>();
            if(own.Length<1 || !UniquePositive(own.Select(u=>JoinedNumber(u.P("BattleUnitGuid")))) ||
               g.List("Units").Count()!=own.Length || !returned && pieces.Length!=0 ||
               returned && own.Length!=members.Count)return null;
            foreach(var row in own){
                string unit=JoinedNumber(row.P("BattleUnitGuid")),army=JoinedNumber(row.P("ArmyGuid"));
                string member=JoinedNumber(row.P("UnitGuid"));
                var actual=JoinedOne(g,"Units","Id",unit);
                int hp=actual.I("UnitHealth");
                string state=row.S("BattleUnitState");
                if(army=="" || member=="" || hp<=0 || hp>scope.Scale || row.P("HealthRatio").D()!=hp/(decimal)scope.Scale ||
                   !row.B("IsVisibleToViewer") || !FieldFalse(row,"IsDead") || actual.S("State")!=state)return null;
                if(!returned){
                    if(state!="BeforeBattle" || !row.B("IsUndeployed") || row.P("TileIndex").D()!=-1 ||
                       row.P("Column").D()!=-1 || row.P("Row").D()!=-1 ||
                       actual.P("Column").D()!=-1 || actual.P("Row").D()!=-1 ||
                       !members.TryAdd(unit,(army,member,hp)))return null;
                    continue;
                }
                if(!members.TryGetValue(unit,out var prior) || prior!=(army,member,hp) ||
                   !ExactSite(actual,row,scope.Width,scope.Height))return null;
                var marks=pieces.Where(x=>JoinedNumber(x.P("OwnBattleUnitGuid"))==unit).Take(2).ToArray();
                if(state=="Reserve"){
                    // The entry coordinate is real. It does not put this member on the field.
                    if(!row.B("IsUndeployed") || marks.Length!=0)return null;
                    waiting++;
                }else if(state=="Deployed"){
                    if(!FieldFalse(row,"IsUndeployed") || marks is not [var cell] ||
                       cell.S("State")!="Deployed" || !ExactSite(actual,cell,scope.Width,scope.Height) ||
                       cell.P("CombatHealthRatio").D()!=hp/(decimal)scope.Scale ||
                       !occupied.Add(row.I("TileIndex")))return null;
                    placed++;
                }else return null;
            }
            if(returned && (pieces.Length!=placed || waiting+placed!=own.Length))return null;
        }
        return placed>0 && waiting>0?new(placed,waiting):null;
    }
}
