using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static int TravelVersion(J row)=>row.P("TravelReadback").ValueKind==JsonValueKind.Undefined?0:
        row.I("TravelReadback")==1 && CommandVersion(row)==1?1:-1;
    static bool TravelStamp(J raw,J player,int viewer,int width,int height)
    {
        string id=raw.P("Id").Value();int tile=player.I("TileIndex");
        if(!PositiveId(id) || raw.I("Viewer")!=viewer || viewer<0 || player.I("OwnerEmpireIndex")!=viewer ||
            player.P("ArmyGuid").Value()!=id || !ExactSite(raw,player,width,height) || tile<0 ||
            !IsReadyFlag(raw,"Active") || !IsReadyFlag(player.P("OwnCondition"),"HasGoToAction") ||
            raw.B("Active")!=player.P("OwnCondition").B("HasGoToAction"))return false;
        if(!raw.B("Active"))return raw.P("Destination").ValueKind==JsonValueKind.Null &&
            player.P("GoToDestinationTileIndex").ValueKind==JsonValueKind.Null;
        return raw.I("Destination")>=0 && raw.I("Destination")<(long)width*height &&
            raw.I("Destination")==player.I("GoToDestinationTileIndex");
    }
    static bool MissingTravelEndpoint(J actor)=>actor.B("Active") && actor.P("Destination").ValueKind==JsonValueKind.Null;
    void CompareTravel(J v,J direct,int t,int e,int frame,int scale,bool first)
    {
        void Compare(string key,string a,string b,string? reason=null)=>CheckValue(first?"SimulationTravel":"SimulationTravelRepeat",
            t,e,0,frame,key,a,b,reason);
        if(direct.I("TravelReadback")!=1 || direct.I("Seat")!=e || !PublishedAt(direct.I("Frame"),frame) ||
            v.At("Meta.EmpireIndex").D()!=e || v.At("Meta.Turn").D()!=t || v.At("Meta.SandboxFrame").D()!=frame ||
            !HasRows(direct,"Travel") || !HasRows(v.P("Military"),"OwnArmies")){
            Compare("Travel","bound","","Unavailable");return;
        }
        int width=v.P("Meta").I("WorldWidth"),height=v.P("Meta").I("WorldHeight");
        var data=direct.List("Travel").ToArray();var shown=v.P("Military").List("OwnArmies").ToArray();
        var ids=data.Select(x=>x.P("Id").Value()).Order().ToArray();
        bool exact=UniquePositive(ids) && ids.SequenceEqual(shown.Select(x=>x.P("ArmyGuid").Value()).Order());
        Compare("IDs","bound",exact?"bound":"different");
        if(!exact)return;
        foreach(var item in data){
            string id=item.P("Id").Value();
            var copy=shown.Single(x=>x.P("ArmyGuid").Value()==id);
            if(item.I("Viewer")!=e || copy.I("OwnerEmpireIndex")!=e){
                Compare(id+".Viewer","bound","different");continue;
            }
            Compare(id+".Active",item.P("Active").Value(),copy.At("OwnCondition.HasGoToAction").Value());
            bool bound=TravelStamp(item,copy,e,width,height);
            Compare(id+".Endpoint","bound",bound?"bound":"different",MissingTravelEndpoint(item)?"Unavailable":null);
            var members=item.List("Units").ToArray();var roster=copy.List("Units").ToArray();
            var keys=members.Select(x=>x.P("Id").Value()).Order().ToArray();
            if(!HasRows(item,"Units") || !HasRows(copy,"Units") || !UniquePositive(keys) ||
                !keys.SequenceEqual(roster.Select(u=>u.P("UnitGuid").Value()).Order())){
                Compare(id+".Units","bound","different");continue;
            }
            foreach(var unit in members){
                string key=unit.P("Id").Value();
                var own=roster.Single(x=>x.P("UnitGuid").Value()==key);
                string prefix=id+"."+key+".";
                var movement=NativeDecimal(unit.P("Movement"),scale);
                var hp=NativeDecimal(unit.P("Health"),scale);
                Compare(prefix+"MP",movement.HasValue?Number(movement.Value):"",own.P("MovementRatioExact").Value(),
                    movement is not (>=0 and <=1)?"Unavailable":null);
                float published=0;
                bool ok=own.P("HealthRatio").ValueKind==JsonValueKind.Number && own.P("HealthRatio").TryGetSingle(out published);
                Compare(prefix+"HP",hp.HasValue?Number(hp.Value):"",own.P("HealthRatio").Value(),
                    hp is not (>=0 and <=1)?"Unavailable":!ok?"Missing":(float)hp.Value==published?"Match":"Mismatch");
            }
        }
    }
    static string IndependentRoute(J a,J b,J first,J last,string army,int seat,int width,int height,int target)
    {
        if(a.I("TravelReadback")!=1 || b.I("TravelReadback")!=1)return "NotSampled";
        var left=Identified(a,"Travel",army);var right=Identified(b,"Travel",army);
        if(!left.Known() || !right.Known() || MissingTravelEndpoint(left) || MissingTravelEndpoint(right))return "Unavailable";
        if(!TravelStamp(left,first,seat,width,height) || !TravelStamp(right,last,seat,width,height) ||
            !RouteRecorded(first,last,target,seat,width,height) || right.I("Destination")!=target)return "Mismatch";
        return "ConfirmedRouteOnly";
    }
}
