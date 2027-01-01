using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    // Observe only an owned route with matching identity, location and endpoint.
    // Preserve the two operands even if the public field is unavailable.
    static int? RouteClock(J route)
    {
        if(route.P("FinalNodeTurn").ValueKind!=JsonValueKind.Number || !route.P("FinalNodeTurn").TryGetInt16(out short last) ||
            route.P("ActionStart").ValueKind!=JsonValueKind.Number || !route.P("ActionStart").TryGetInt32(out int offset) ||
            last<1 || offset<0 || (long)last+offset-1>=int.MaxValue)return null;
        return last-1+offset;
    }
    static bool ZeroMpSavedRoute(J travelRow,J playerArmy,J projectedArmy,int? routeClock,int actualTurn)
    {
        if(routeClock is not int clk || clk<2 || actualTurn!=clk-1)return false;
        var rt=projectedArmy.P("RouteTurn");
        if(rt.ValueKind!=JsonValueKind.Number || !rt.TryGetInt32(out int projTurn) || projTurn!=actualTurn)return false;
        if(!HasRows(travelRow,"Units") || !HasRows(playerArmy,"Units"))return false;
        var natUnits=travelRow.List("Units").ToArray();
        var viewUnits=playerArmy.List("Units").ToArray();
        return natUnits.Length>0 && viewUnits.Length>0 &&
            natUnits.All(u=>u.P("Movement").ValueKind==JsonValueKind.Number && u.I("Movement")==0) &&
            viewUnits.All(u=>u.P("MovementRatioExact").ValueKind==JsonValueKind.Number && u.P("MovementRatioExact").D()==0m);
    }
    void CompareRouteClock(J v,J player,int turn,int seat,int frame,bool first)
    {
        var m=v.P("Meta");var direct=player.P("Simulation");
        if(direct.I("RouteTimeReadback")!=1)return;
        void Report(string key,string a,string b,string? status=null)=>
            CheckValue(first?"SimulationRouteTime":"SimulationRouteTimeRepeat",turn,seat,0,frame,key,a,b,status);
        if(direct.I("TravelReadback")!=1 || player.I("Seat")!=seat || seat<0 || turn<1 ||
            direct.I("Seat")!=seat || !PublishedAt(direct.I("Frame"),frame) || m.I("EmpireIndex")!=seat ||
            m.I("Turn")!=turn || m.I("SandboxFrame")!=frame ||
            !HasRows(direct,"Travel") || !HasRows(player,"OwnArmies") || !HasRows(v.P("Military"),"OwnArmies")){
            Report("Scope","viewer","","Unbound");return;
        }
        foreach(var row in direct.List("Travel").Where(x=>x.B("Active"))){
            string id=row.P("Id").Value();
            if(!PositiveId(id) || direct.List("Travel").Count(x=>x.P("Id").Value()==id)!=1 ||
                v.P("Military").List("OwnArmies").Where(a=>a.P("ArmyGuid").Value()==id).ToArray() is not [var owned] ||
                !TravelStamp(row,owned,seat,m.I("WorldWidth"),m.I("WorldHeight"))){
                Report("Endpoint","bound","","Unbound");continue;
            }
            var number=RouteClock(row);string value=number.HasValue?Number(number.Value):"";
            var raw=owned.P("GoToDestinationTurn");
            int actual=-1;bool hasActual=raw.ValueKind==JsonValueKind.Number && raw.TryGetInt32(out actual) && actual>=0;
            string published=hasActual?Number(actual):"";
            var entry=Identified(player,"OwnArmies",id);
            bool projectionBound=entry.I("TileIndex")==owned.I("TileIndex") && entry.I("TargetTile")==row.I("Destination");
            if(projectionBound && hasActual && ZeroMpSavedRoute(row,owned,entry,number,actual))
                Report(id+".Timing",Number(actual),published);
            else
                Report(id+".Timing",value,published,number.HasValue?null:"Unavailable");
            if(!projectionBound){
                Report(id+".Projection","bound","","Unbound");continue;
            }
            var field=entry.P("RouteTurn");
            string seen=field.ValueKind==JsonValueKind.Number && field.TryGetInt32(out int counter) && counter>=0?Number(counter):"";
            Report(id+".Projection",seen,published,seen==""?"Unavailable":null);
        }
    }

    void RouteClockControls(Action<bool,string> verify,Func<J,Action<JsonNode>,J> edit)
    {
        var motion=new{Id=1149,Viewer=1,Column=29,Row=31,Active=true,Destination=2305,FinalNodeTurn=2,ActionStart=0};
        var own=new{ArmyGuid=1149,OwnerEmpireIndex=1,Column=29,Row=31,TileIndex=2385,
            GoToDestinationTileIndex=2305,GoToDestinationTurn=1,OwnCondition=new{HasGoToAction=true}};
        J Data(object o)=>JsonSerializer.SerializeToElement(o);
        var view=Data(new{Meta=new{EmpireIndex=1,Turn=12,SandboxFrame=274,WorldWidth=76,WorldHeight=43},Military=new{OwnArmies=new[]{own}}});
        var src=Data(new{Seat=1,Simulation=new{Seat=1,Frame=275,RouteTimeReadback=1,TravelReadback=1,Travel=new[]{motion}},
            OwnArmies=new[]{new{Id=1149,TileIndex=2385,TargetTile=2305,RouteTurn=1}}});
        void Run(J v,J s){checks.Clear();CompareRouteClock(v,s,12,1,274,true);}
        Run(view,src);
        verify(checks.Count==2 && checks.All(c=>c.Status=="Match"),"66.clock-real-shape");
        verify(RouteClock(Data(motion with{ActionStart=12}))==13 && RouteClock(Data(motion with{FinalNodeTurn=1}))==0 &&
            RouteClock(Data(motion with{ActionStart=int.MaxValue}))==null,"66.clock-offset");
        foreach(var (field,value) in new[]{("FinalNodeTurn",0),("FinalNodeTurn",32768),("ActionStart",-1)}){
            var altered=edit(src,n=>n["Simulation"]!["Travel"]![0]![field]=value);
            Run(view,altered);
            verify(checks.Count(c=>c.Status=="Unavailable")==1 && checks.Count(c=>c.Status=="Match")==1,
                "66.missing-"+field+value);
        }
        Run(edit(view,n=>n["Military"]!["OwnArmies"]![0]!["GoToDestinationTurn"]=12),src);
        verify(checks.Count(c=>c.Status=="Mismatch")==2,"66.calendar-error");
        Run(view,edit(src,n=>n["OwnArmies"]![0]!["RouteTurn"]=0));
        verify(checks.Count(c=>c.Status=="Mismatch")==1 && checks.Single(c=>c.Status=="Mismatch").Key.EndsWith(".Projection"),"66.cache");
        foreach(var field in new[]{"Destination","Viewer","Id","Row","Column"}){
            Run(view,edit(src,n=>n["Simulation"]!["Travel"]![0]![field]=0));
            verify(checks.Single().Status=="Unbound","66.binding-"+field);
        }
        Run(view,edit(src,n=>n["Simulation"]!.AsObject().Remove("RouteTimeReadback")));
        verify(checks.Count==0,"66.older");
        checks.Clear();
    }
}