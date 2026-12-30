using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static void SiteStopControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        J Make(object data)=>JsonSerializer.SerializeToElement(data);
        var cursor=Make(new{ActionType="goto_and_settle",ActionId="a",Succeeded=false,IsTimeout=false,OrderType="",
            OrderResponse=CursorDenied,Message=CursorReceipt,PostOrderResponse=(string?)null,PostOrderResponseValue=(int?)null,
            ValidationReadings=(string?)null,ValidationFrame=(string?)null,ValidationStatus=(string?)null,
            PathResultStatus=(string?)null,FailureCode=(string?)null,EngineFailureFlags=(string?)null});
        check(SiteNoPost(cursor) && !SiteNoPost(edit(cursor,n=>n["OrderType"]="OrderGoToAndSettle")) &&
            !SiteNoPost(edit(cursor,n=>n["IsTimeout"]=true)) && !SiteNoPost(edit(cursor,n=>n["PostOrderResponseValue"]=0)) &&
            !SiteNoPost(edit(cursor,n=>n["PathResultStatus"]="Fail")) && !SiteNoPost(edit(cursor,n=>n["Message"]="No order sent.")) &&
            !SiteNoPost(edit(cursor,n=>n.AsObject().Remove("ValidationStatus"))),"12.no-post-requires-an-exact-cursor-rejection");
        var unit=Make(new{ArmyGuid=5036,OwnerEmpireIndex=2,TileIndex=1903,Column=3,Row=25,UnitsTotalCount=2,
            OwnCondition=new{OwnRosterVerified=true},Units=new[]{new{UnitGuid=5035},new{UnitGuid=5213}}});
        var selected=Make(new{armyGuid="5036",expectedOrigin="1903",observedRoster="5035,5213"});
        check(SiteActor(unit,selected,2,76,39) && !SiteActor(unit,selected,1,76,39) &&
            !SiteActor(edit(unit,n=>n["Units"]![1]!["UnitGuid"]=5035),selected,2,76,39) &&
            !SiteActor(unit,edit(selected,n=>n["expectedOrigin"]="1902"),2,76,39) &&
            !SiteActor(unit,edit(selected,n=>n["observedRoster"]="5213,5035"),2,76,39) &&
            !SiteActor(edit(unit,n=>n["OwnCondition"]!["OwnRosterVerified"]=false),selected,2,76,39),"12.settlement-actor-scope");
        object Convoy(int at=1824)=>new{Id=5036,Viewer=2,Active=true,Destination=at,Column=2,Row=25,Units=new[]{new{Id=5035},new{Id=5213}}};
        var before=new SimulationWitness(94,2,422,76,39,1000,Make(new{Travel=new[]{Convoy()}}),"");
        var native=Make(new{Turn=95,Frame=464,Revision=0,Tiles=76*39,One=1000,Seats=new[]{new{Seat=2,Simulation=new{
            Seat=2,Frame=465,TravelReadback=1,Travel=new[]{Convoy()},Armies=new[]{new{Id=5036,Column=2,Row=25,Units=new[]{5035,5213}}}}}}});
        string Observation(J value)=>RouteObservation(value,before,"5036",1824).Observation;
        check(Observation(native)=="SameRouteActive" && Observation(edit(native,n=>n["Turn"]=96))=="Unbound" &&
            Observation(edit(native,n=>n["Seats"]![0]!["Simulation"]!["Frame"]=466))=="OffClock" &&
            Observation(edit(native,n=>n["Seats"]![0]!["Simulation"]!["Travel"]![0]!["Viewer"]=0))=="Unbound",
            "12.separate-operator-sample-needs-next-turn-and-clock");
        check(Observation(edit(native,n=>n["Seats"]![0]!["Simulation"]!["Travel"]![0]!["Destination"]=1825))=="DifferentRoute" &&
            Observation(edit(native,n=>n["Seats"]![0]!["Simulation"]!["Armies"]![0]!["Units"]![1]=999))=="Unbound" &&
            Observation(edit(native,n=>n["Seats"]![0]!["Simulation"]!["Travel"]![0]!["Column"]=3))=="Unbound",
            "12.actor-route-members-and-identity");
        SimulationWitness JourneySample(bool next){
            var row=edit(native,n=>{
                n["DetailSchema"]=3;n["Game"]="g";n["Load"]="l";n["Utc"]=next?"2026-12-26T09:00:01Z":"2026-12-26T09:00:00Z";
                if(!next){n["Frame"]=422;n["Turn"]=94;n["Seats"]![0]!["Simulation"]!["Frame"]=423;}
            });
            var sim=row.List("Seats").Single().P("Simulation");
            return new(row.I("Turn"),2,row.I("Frame"),76,39,1000,sim,Digest(sim.GetRawText()),row);
        }
        var first=JourneySample(false);var last=JourneySample(true);
        var army=edit(unit,n=>{
            n["Column"]=2;n["TileIndex"]=1902;n["OwnCondition"]!["HasGoToAction"]=true;n["GoToDestinationTileIndex"]=1824;
        });
        string State(SimulationWitness next,J shown)=>CompareJourney(first,next,shown,"5036",1824).State;
        check(CompareJourney(first,last,army,"5036",1824) is {State:"Match",Observation:"SameRouteActive",Location:1902,
            Destination:1824,Members:2,Revision:0,SimulationSha256:{Length:64}},"85.exact-opening");
        check(State(last,edit(army,n=>n["GoToDestinationTileIndex"]=1825))=="Mismatch" &&
            State(last,edit(army,n=>n["OwnCondition"]!["HasGoToAction"]=false))=="Mismatch" &&
            State(last,edit(army,n=>{n["TileIndex"]=1903;n["Column"]=3;}))=="Mismatch","85.detect-endpoint-motion-and-place");
        foreach(var key in new[]{"DetailSchema","Turn","Frame","Revision","Game","Load","Utc","One","Tiles","Seats"})
            check(State(last with{Snapshot=edit(last.Snapshot,n=>n.AsObject().Remove(key))},army)!="Match" &&
                CompareJourney(first with{Snapshot=edit(first.Snapshot,n=>n.AsObject().Remove(key))},last,army,"5036",1824).State!="Match",
                "85.both-"+key);
        foreach(var key in new[]{"ArmyGuid","OwnerEmpireIndex","TileIndex","Column","Row","UnitsTotalCount","Units","OwnCondition","GoToDestinationTileIndex"})
            check(State(last,edit(army,n=>n.AsObject().Remove(key)))!="Match","85.player-"+key);
        check(State(last with{Snapshot=edit(last.Snapshot,n=>n["Game"]="g2")},army)=="UnboundClock" &&
            State(last with{Snapshot=edit(last.Snapshot,n=>n["Load"]="l2")},army)=="UnboundClock" &&
            State(last with{Snapshot=edit(last.Snapshot,n=>n["Utc"]=first.Snapshot.S("Utc"))},army)=="UnboundClock","85.mixed-scope");
        check(State(last with{NativeSha256=first.NativeSha256},army)=="UnboundClock" &&
            State(last with{Actual=first.Actual},army)=="UnboundClock" &&
            State(last with{Snapshot=edit(last.Snapshot,n=>n["Seats"]![0]!["Simulation"]!["Travel"]![0]!["Active"]=false)},army)=="UnboundClock",
            "85.exact-revision");
        check(State(last,edit(army,n=>n["Units"]![0]!["UnitGuid"]=5213))=="UnboundRoster" &&
            State(last,edit(army,n=>n["Units"]![0]!["UnitGuid"]=5214))=="UnboundRoster" &&
            State(last,edit(army,n=>n["OwnCondition"]!["OwnRosterVerified"]=false))=="PlayerUnavailable","85.members");
        SimulationWitness OffRoute(bool moving){
            var s=edit(last.Snapshot,n=>{
                var leg=n["Seats"]![0]!["Simulation"]!["Travel"]![0]!;
                leg["Active"]=moving;leg["Destination"]=moving?1825:null;
            });
            var sim=s.List("Seats").Single().P("Simulation");
            return last with{Snapshot=s,Actual=sim,NativeSha256=Digest(sim.GetRawText())};
        }
        check(CompareJourney(first,OffRoute(true),edit(army,n=>n["GoToDestinationTileIndex"]=1825),"5036",1824)
            is {State:"Match",Observation:"DifferentRoute",Destination:1825},"85.changed-target-is-not-continued");
        check(CompareJourney(first,OffRoute(false),edit(army,n=>{
            n["OwnCondition"]!["HasGoToAction"]=false;n["GoToDestinationTileIndex"]=null;
        }),"5036",1824) is {State:"Match",Observation:"NoActiveRoute",Destination:null},"85.inactive-not-arrived");
    }
}
