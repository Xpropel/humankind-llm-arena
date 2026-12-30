using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    static int CommandVersion(J row)=>row.P("CommandReadback").ValueKind==JsonValueKind.Undefined?0:
        row.I("CommandReadback")==1 && BilateralVersion(row)==1?1:-1;
    static bool IsReadyFlag(J row,string key)=>row.P(key).ValueKind is JsonValueKind.True or JsonValueKind.False;
    static bool CultureStatus(J engine,J projection)
    {
        return engine.I("Era")>=0 && engine.S("Current")!="" && engine.P("Next").ValueKind==JsonValueKind.String &&
            IsReadyFlag(engine,"Confirmed") && (engine.S("Next")!="" || !engine.B("Confirmed")) &&
            projection.I("CurrentEraIndex")==engine.I("Era") && projection.S("CurrentFactionName")==engine.S("Current") &&
            projection.P("NextFactionName").ValueKind==JsonValueKind.String && projection.S("NextFactionName")==engine.S("Next") &&
            IsReadyFlag(projection,"HasChosenNextFaction") && projection.B("HasChosenNextFaction")== (engine.S("Next")!="") &&
            projection.P("IsNextFactionConfirmed").ValueKind==engine.P("Confirmed").ValueKind;
    }
    static string[] JobOrder(J town,string key)
    {
        if(!HasRows(town,key))return [];
        var list=town.List(key).Select(x=>x.Value()).ToArray();
        return list.Order().SequenceEqual(new[]{"Food","Industry","Money","Science"})?list:[];
    }
    static bool OwnCommandState(J native,J decision,int viewer)
    {
        return PositiveId(native.P("Id").Value()) && native.S("State")!="" && decision.I("Turn")>=0 &&
            native.S("Role") is "Attacker" or "Defender" && native.S("Role")==decision.S("Role") &&
            viewer>=0 && decision.I("Seat")==viewer && IsReadyFlag(decision,"Automatic");
    }
    void CompareCommandState(J v,J direct,int t,int e,int frame,bool first)
    {
        const string combat="SimulationControl",culture="SimulationCulture",work="SimulationPriority";
        void Value(string stage,string key,string expected,string actual,string? reason=null)=>
            CheckValue(first?stage:stage+"Repeat",t,e,0,frame,key,expected,actual,reason);
        if(direct.I("CommandReadback")!=1 || direct.I("Seat")!=e || !PublishedAt(direct.I("Frame"),frame) ||
            v.At("Meta.EmpireIndex").D()!=e || v.At("Meta.Turn").D()!=t || v.At("Meta.SandboxFrame").D()!=frame){
            Value(combat,"Clock","bound","","Unavailable");return;
        }
        var progress=direct.P("Progression");var shown=v.P("EraAndCulture");
        if(!progress.Known())Value(culture,"Progression","present","","Unavailable");
        else{
            Value(culture,"Era",progress.P("Era").Value(),shown.P("CurrentEraIndex").Value());
            Value(culture,"Faction",progress.S("Current"),shown.S("CurrentFactionName"));
            Value(culture,"ReservationAndConfirmation","bound",CultureStatus(progress,shown)?"bound":"different");
        }
        foreach(var town in direct.List("Settlements").Where(x=>x.S("Status")=="City")){
            string key=town.P("Id").Value();
            var seen=v.List("Settlements").Where(x=>x.P("SettlementGuid").Value()==key).Take(2).ToArray();
            var order=JobOrder(town,"Priority");
            string? reason=seen.Length!=1?"Missing":order.Length==0?"Unavailable":null;
            Value(work,key+".Order",string.Join(",",order),seen.Length==1?string.Join(",",JobOrder(seen[0],"WorkplacePriorityOrder")):"",reason);
        }
        foreach(var battle in direct.List("Battles")){
            var raw=battle.P("Controls");string id=battle.P("Id").Value();
            var hits=v.P("Military").List("ActiveBattles").Where(x=>x.P("BattleGuid").Value()==id).Take(2).ToArray();
            if(!OwnCommandState(battle,raw,e)||hits is not [var current]){
                Value(combat,id+".Contender","bound","","Unavailable");continue;
            }
            var player=current.P("ViewerTurn");
            bool identified=player.I("EmpireIndex")==e && player.B("OwnContenderVerified") && player.S("OwnGroupRole")==raw.S("Role");
            Value(combat,id+".Contender","bound",identified?"bound":"different");
            if(!identified)continue;
            foreach(var (name,published) in new[]{
                ("Turn","CurrentTurn"),("Automatic","ForceAIControl"),("WantsSiege","WantsToContinueSiege"),
                ("Confirmation","OwnConfirmationReady"),("Deployment","DeploymentReady"),("EndRoundCount","OwnEndRoundCount")}){
                var source=raw.P(name);var result=(name=="EndRoundCount"?current.P("Report"):player).P(published);
                string? reason=null;
                if(!source.Known())reason=source.ValueKind==JsonValueKind.Null && result.ValueKind==JsonValueKind.Null &&
                    name is "Confirmation" or "Deployment"?"NativeSentinel":"Unavailable";
                Value(combat,id+"."+name,source.Value(),result.Value(),reason);
            }
            if(battle.S("State")=="ContenderRound"){
                int playing=current.I("EmpirePlayingIndex");
                Value(combat,id+".Acting",raw.P("Acting").Value(),playing>=0?(playing==e).ToString():"",
                    IsReadyFlag(raw,"Acting")?null:"Unavailable");
            }
        }
    }
}
