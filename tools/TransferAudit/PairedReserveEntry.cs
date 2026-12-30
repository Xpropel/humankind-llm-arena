using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Only the single tool and its own before/after views. Never join consecutive
    // commands by a shared sandbox frame or by the visual order of the queues.
    bool PairedReserveOrder(ActionWitness w)
    {
        string action=w.Primary.S("ActionId");
        if(w.Phase!=1 || orders.Where(x=>x.I("Turn")==w.T && x.I("EmpireIndex")==w.Seat &&
            x.S("ActionId")==action).Take(2).ToArray() is not [var row] || !SuccessfulOrder(row) ||
            row.S("PhaseKind")!="Interactive" || row.P("ObservedBattleMove").Known() ||
            orders.Count(x=>x.S("ReceiptId")==row.S("ReceiptId"))!=1 ||
            tools.Where(x=>x.S("ReceiptId")==row.S("ReceiptId")).Take(2).ToArray() is not [var tool] ||
            tool.S("ToolCallId")!=action || !OwnSingleActionBound(w,row,tool,0,1,"battle_command") ||
            !DraftCancellationClock(tool,w.Before,w.After) ||
            tool.P("Observation").List("ActionIds").ToArray() is not [{ValueKind:JsonValueKind.String}] ||
            tool.P("ErrorCode").Known() && (tool.P("ErrorCode").ValueKind!=JsonValueKind.String ||
                tool.S("ErrorCode")!=""))return false;
        return true;
    }

    // One own multi-unit formation and one independent singleton at different
    // visible entries. The queue order is player evidence. The simulation
    // independently supplies member identity, state, position and health.
    static bool PairedReserveEntry(SimulationWitness sample,J view,J seat,J fight,J native,J[] initial,
        string actor,string target,bool after,HashSet<string> queued,out string[] identity)
    {
        identity=[];
        var turn=fight.P("ViewerTurn");var m=view.P("Meta");
        var sim=sample.Actual;int e=sample.Viewer;
        string[] Ids(J row)=>row.List("Units").Select(JoinedNumber).ToArray();
        if(initial.Length!=2 || initial.Where(q=>Ids(q).Length>=2).ToArray() is not [var team] ||
            initial.Where(q=>Ids(q).Length==1).ToArray() is not [var single] ||
            !UniquePositive(initial.SelectMany(Ids)) || !UniqueKeys(fight) || !UniqueKeys(native) ||
            !turn.B("RequireManualBattles") || !seat.B("IsAlive") || !UniqueKeys(m) ||
            m.S("BridgeVersion")!="0.6.20" || !UniqueKeys(sim.P("Armies")) ||
            !HasRows(fight.P("Report"),"Units") || !HasRows(native,"Units"))return false;
        var many=Ids(team);string solo=Ids(single)[0];
        bool chooseTeam=many[0]==actor;
        if((!chooseTeam && solo!=actor) || target!="reserve:"+(chooseTeam?string.Join(",",many):solo))return false;
        bool occupied=!chooseTeam || after;
        bool singleIn=after && !chooseTeam;
        var waiting=many.Skip(after && chooseTeam?1:0).ToArray();
        var queues=turn.List("OwnReserves").ToArray();
        bool Has(string[] ids,bool ready)=>queues.Count(q=>Ids(q).SequenceEqual(ids) &&
            q.List("Reorderable").Select(JoinedNumber).SequenceEqual(ids) &&
            q.P("EntryAvailable").ValueKind==(ready?JsonValueKind.True:JsonValueKind.False))==1;
        if(queues.Length!=(singleIn?1:2) || !Has(waiting,!occupied) || !singleIn && !Has([solo],true) ||
            queues.SelectMany(Ids).Any(id=>!queued.Add(id)))return false;

        var reports=fight.P("Report").List("Units").ToArray();
        var badges=fight.List("BattleUnits").ToArray();
        var keys=new List<string>();
        bool Read(string[] line,bool inPlace,bool priorHead,out int tile,out string force)
        {
            tile=-1;force="";
            if(reports.Where(r=>r.P("BattleUnitGuid").Value()==line[0]).Take(2).ToArray() is not [var front])
                return false;
            string army=JoinedNumber(front.P("ArmyGuid"));var roster=Identified(sim,"Armies",army);
            int pos=front.I("TileIndex");
            if(army=="" || JoinedNumber(roster.P("Id"))!=army || pos<0 || pos>=(long)sample.Width*sample.Height ||
                turn.List("VisibleArenaTiles").Count(x=>x.D()==pos)!=1 ||
                turn.List("BattleSightOnly").Any(x=>x.D()==pos) ||
                view.P("Map").List("ExploredHexTiles").Where(h=>h.I("TileIndex")==pos ||
                    h.I("Column")==pos%sample.Width && h.I("Row")==pos/sample.Width).Take(2).ToArray() is not [var hex] ||
                !UniqueKeys(hex) || hex.S("VisibilityState")!="LiveVisible" || hex.I("TileIndex")!=pos ||
                !ExactSite(hex,front,sample.Width,sample.Height) ||
                badges.Count(b=>b.I("TileIndex")==pos)!=(inPlace?1:0))return false;
            // For a blocked supporting queue, bind the deployed member on that
            // same entry independently at each endpoint. Never infer it from
            // the preceding order, which may have used a different observation.
            if(priorHead){
                if(reports.Where(r=>r.I("TileIndex")==pos && r.S("BattleUnitState")=="Deployed")
                    .Take(2).ToArray() is not [var resident])return false;
                line=[JoinedNumber(resident.P("BattleUnitGuid")),..line];
            }
            if(!UniquePositive(line) ||
                !reports.Where(r=>r.I("EmpireIndex")==e && r.P("ArmyGuid").Value()==army)
                    .Select(r=>JoinedNumber(r.P("BattleUnitGuid"))).Order().SequenceEqual(line.Order()) ||
                !native.List("Units").Where(r=>TileOf(r,sample)==pos)
                    .Select(r=>JoinedNumber(r.P("Id"))).Order().SequenceEqual(line.Order()))return false;
            var people=new HashSet<string>();
            foreach(string id in line){
                bool placed=inPlace && id==line[0];
                string state=placed?"Deployed":id==line[0]?"Deploying":"Reserve";
                var actual=Identified(native,"Units",id);
                if(reports.Where(r=>r.P("BattleUnitGuid").Value()==id).Take(2).ToArray() is not [var row] ||
                    JoinedNumber(row.P("BattleUnitGuid"))!=id || JoinedNumber(row.P("ArmyGuid"))!=army ||
                    row.I("EmpireIndex")!=e || !row.B("IsVisibleToViewer") || !FieldFalse(row,"IsDead") ||
                    row.P("ViewerTurn").ValueKind!=JsonValueKind.Object || !MemoryName(row.S("DefinitionName")) ||
                    row.P("IsUndeployed").ValueKind!=(placed?JsonValueKind.False:JsonValueKind.True) ||
                    row.S("BattleUnitState")!=state || row.I("TileIndex")!=pos ||
                    JoinedNumber(actual.P("Id"))!=id || actual.S("State")!=state ||
                    !ExactSite(actual,row,sample.Width,sample.Height) || actual.I("UnitHealth")<=0 ||
                    actual.I("UnitHealth")>sample.Scale || row.P("HealthRatio").D()!=actual.I("UnitHealth")/(decimal)sample.Scale ||
                    sim.List("Battles").SelectMany(x=>x.List("Units")).Count(r=>r.P("Id").Value()==id)!=1 ||
                    view.P("Military").List("ActiveBattles").SelectMany(x=>x.P("Report").List("Units"))
                        .Count(r=>r.P("BattleUnitGuid").Value()==id)!=1)return false;
                string member=JoinedNumber(row.P("UnitGuid"));
                if(member=="" || !people.Add(member) ||
                    reports.Count(r=>r.I("EmpireIndex")==e && r.P("UnitGuid").Value()==member)!=1 ||
                    sim.List("Armies").SelectMany(r=>r.List("Units")).Count(p=>p.Value()==member)!=1)return false;
                if(placed){
                    if(BattleActionPair(view,sim,native,actual,sample.Turn,e,sample.Frame)
                        is not {R:0,B:0,SeenR:0,SeenB:0} ||
                        badges.Where(r=>r.I("TileIndex")==pos).ToArray() is not [var badge] ||
                        JoinedNumber(badge.P("OwnBattleUnitGuid"))!=id || !FieldFalse(badge,"IsDead") ||
                        !FieldFalse(badge,"BattleSightOnly") || badge.P("CombatHealthRatio").D()!=row.P("HealthRatio").D())return false;
                }else if(actual.P("Actions").ValueKind!=JsonValueKind.Null ||
                    badges.Any(r=>r.P("OwnBattleUnitGuid").Value()==id))return false;
                keys.Add(id+"/"+army+"/"+member+"/"+pos+"/"+actual.I("UnitHealth")+"/"+row.S("DefinitionName"));
            }
            tile=pos;force=army;
            return roster.List("Units").Select(JoinedNumber).Order().SequenceEqual(people.Order());
        }
        if(!Read(many,occupied,!chooseTeam,out int x,out var left) ||
            !Read([solo],singleIn,false,out int y,out var right) || left==right ||
            !ApproachSight(seat,new(sample.Turn,e,m.S("GameId"),m.S("LoadId"),m.P("EmpireGuid").Value(),
                m.S("BridgeVersion"),sample.Width,sample.Height,sample.Scale,m.B("WorldWrap")),x,y))return false;
        identity=keys.ToArray();
        return true;
    }
}
