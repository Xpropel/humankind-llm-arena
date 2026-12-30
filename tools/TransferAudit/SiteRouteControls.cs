using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static void SiteRouteControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        J Row(object obj)=>JsonSerializer.SerializeToElement(obj);
        const string kind="goto_and_settle",order="OrderGoToAndSettle";
        J Picture(bool second){
            int frame=second?54:37;
            var army=new{ArmyGuid=693,OwnerEmpireIndex=2,TileIndex=second?812:885,Column=second?52:49,Row=second?10:11,
                GoToDestinationTileIndex=second?357:509,IsAutoExplore=false,UnitsTotalCount=1,MovementSpeed=5,
                OwnCondition=new{HasGoToAction=true,IsLockedByBattle=false,CanFurtherGoToAction=false,OwnRosterVerified=true},
                Units=new[]{new{UnitGuid=9,MovementRatio=second?0.4:1,MovementRatioExact=second?0.4m:1}}};
            return Row(new{Meta=new{GameId="a",LoadId="b",WorldWidth=76,WorldHeight=43,IsAlive=true,Turn=17,EmpireIndex=2,
                SandboxFrame=frame,SeatObservationSequence=frame+1,CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(frame)},
                Settlements=new[]{new{TileIndex=66}},Military=new{OwnArmies=new[]{army}},UnavailableSections=Array.Empty<string>()});
        }
        var accepted=Row(new{ActionType=kind,OrderType=order,OutcomeKind=2,Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",
            PostOrderResponseValue=1,IsTimeout=false,EngineFailureFlags=Array.Empty<string>(),FailureCode=(string?)null});
        var w=new ActionWitness(17,2,1,6,54,kind,order,
            Row(new{armyGuid="693",tileIndex="357",convertIntoCity="false",maxTurns="12"}),
            Row(new{armyId=693,x=53,y=4,convertIntoCity=false,mode="move",maxTurns=12}),Picture(false),Picture(true),"",null){Primary=accepted};
        var edge=SiteRoute(w);
        const string receipt="WARNING [PendingOrUnverified] [RouteCommittedInTransit] Army 693 has a route to tile 357. "+
            "Arrival and settlement remain unconfirmed. Check progress before another order. Observed F37 (49,11) MP 5/5 -> F54 (52,10) MP 2/5. "+
            "New target (53,4) remains active. Route continuation currently unavailable.";
        check(edge is {Target:357,From:885,At:812,Previous:509,Army:"693"} && edge.Reply==receipt,"149.actual");
        if(edge==null)return;
        // Both the old complete warning and the two-panel variant are exact.
        J Mark(J v)=>edit(v,n=>{
            var army=n["Military"]!["OwnArmies"]![0]!;
            army["IsLocked"]=false;army["IsRetreating"]=false;
            var here=new JsonObject{{"TileIndex",army["TileIndex"]!.DeepClone()},{"Row",army["Row"]!.DeepClone()},
                {"Column",army["Column"]!.DeepClone()},{"VisibilityState","LiveVisible"},{"VisibleArmyGuid",693}};
            var goal=new JsonObject{{"TileIndex",357},{"Column",53},{"Row",4},{"VisibilityState","LiveVisible"},{"VisibleArmyGuid",0}};
            n["Map"]=new JsonObject{{"HexTilesIncluded",true},{"ExploredHexTiles",new JsonArray(here,goal)}};
        });
        const string extra=" No own site observed there at F54. Do not repeat found_outpost while this route is active. "+
            "Check position in view_panel(tab=\"military\",targetId=\"693\"). Look for (53,4) in view_panel(tab=\"cities\",targetId=\"outposts\"). "+
            "BeingSettled means construction is in progress. Camp marks a completed outpost.";
        var tracked=w with{Before=Mark(w.Before),After=Mark(w.After)};
        ActionWitness Actual(string body)=>tracked with{Body=body,Primary=edit(accepted,n=>{
            n["ActionId"]="chosen";n["PathResultStatus"]="Success";n["VerificationMessage"]=body["WARNING [PendingOrUnverified] ".Length..];
        })};
        J Tool(string body)=>Row(new{Turn=17,EmpireIndex=2,Round=6,ToolCallId="chosen",ToolName="found_outpost",
            PendingVerification=true,OrderRows=1,VerifiedActions=0,ErrorCode="PendingOrUnverified",Succeeded=false,
            Delivery=new{Schema=1,BodyChars=body.Length,BodySha256=Digest(body),InputFrame=37,ReturnedFrame=54,
                InputObservation=38,ReturnedObservation=55,InputCapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(37),
                ReturnedCapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(54)}});
        bool Seen(ActionWitness trial,J tool)=>SiteRoute(trial) is {} version && SiteWarningBody(trial,tool,version);
        string updated=receipt+extra;
        check(Seen(Actual(receipt),Tool(receipt)) && Seen(Actual(updated),Tool(updated)),"149.tracking-both");
        check(!Seen(Actual(updated) with{Body=receipt},Tool(receipt)),"149.tracking-stripped");
        foreach(var change in new[]{"targetId=\"693\"","targetId=\"outposts\"","BeingSettled","No own site",
            "Camp marks","while this route is active","Look for (53,4)","at F54."}){
            var bad=updated.Replace(change,"different");
            check(!Seen(Actual(bad),Tool(bad)),"149.tracking-text");
        }
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            n=>n["ToolCallId"]="other",n=>n["PendingVerification"]=false,n=>n["VerifiedActions"]=1,n=>n["EmpireIndex"]=0,
            n=>n["Delivery"]!["ReturnedObservation"]=56,n=>n["Delivery"]!["BodySha256"]=Digest(receipt),
            n=>n["Delivery"]!["InputCapturedAtUtc"]=DateTimeOffset.UnixEpoch})
            check(!Seen(Actual(updated),edit(Tool(updated),change)),"149.tracking-binding");
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            n=>n["Map"]!["ExploredHexTiles"]![1]!["VisibilityState"]="ExploredFogged",
            n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibleArmyGuid"]=0,
            n=>n["Military"]!["OwnArmies"]![0]!["IsRetreating"]=true,
            n=>n["Settlements"]![0]!["Name"]="Outposts"})
            check(!Seen(Actual(updated) with{After=edit(tracked.After,change)},Tool(updated)),"149.tracking-scope");
        check(SiteRoute(w with{Before=edit(w.Before,n=>{
            var a=n["Military"]!["OwnArmies"]![0]!;a["GoToDestinationTileIndex"]=null;a["OwnCondition"]!["HasGoToAction"]=false;
        })})?.Reply==receipt.Replace("New target","Target"),"149.new-route");
        foreach(var (label,change) in new (string,Action<JsonNode>)[]{
            ("army",n=>n["armyId"]=698),("tile",n=>n["x"]=52),("outside",n=>n["x"]=76),("column",n=>n["y"]=0),
            ("mode",n=>n["mode"]="direct"),("convert",n=>n["convertIntoCity"]=true),("turns",n=>n["maxTurns"]=10),
            ("extra",n=>n["extra"]=0),("short",n=>n.AsObject().Remove("maxTurns"))})
            check(SiteRoute(w with{Args=edit(w.Args,change)})==null,"149.ask-"+label);
        foreach(var (label,change) in new (string,Action<JsonNode>)[]{
            ("wrong",n=>n["OrderType"]="OrderArmySettle"),("pending",n=>n["OutcomeKind"]=1),("timeout",n=>n["IsTimeout"]=true),
            ("failed",n=>n["FailureCode"]="Failure"),("invalid",n=>n["PostOrderResponseValue"]=0)})
            check(SiteRoute(w with{Primary=edit(w.Primary,change)})==null,"149.ticket-"+label);
        foreach(var (label,change) in new (string,Action<JsonNode>)[]{
            ("load",n=>n["Meta"]!["LoadId"]="bad"),("turn",n=>n["Meta"]!["Turn"]=18),("seat",n=>n["Meta"]!["EmpireIndex"]=1),
            ("frame",n=>n["Meta"]!["SandboxFrame"]=37),("seq",n=>n["Meta"]!["SeatObservationSequence"]=38),
            ("clock",n=>n["Meta"]!["CapturedAtUtc"]=DateTimeOffset.UnixEpoch),("hidden",n=>n["Meta"]!["WorldSeed"]=12),
            ("height",n=>n["Meta"]!["WorldHeight"]=44),("target",n=>n["Settlements"]![0]!["TileIndex"]=357),
            ("missing",n=>n["Settlements"]=null),("unavailable",n=>n["UnavailableSections"]=new JsonArray(1)),
            ("roster",n=>n["Military"]!["OwnArmies"]=null)})
            check(SiteRoute(w with{After=edit(w.After,change)})==null,"149.scope-"+label);
        foreach(var (label,change) in new (string,Action<JsonNode>)[]{
            ("owner",n=>n["OwnerEmpireIndex"]=0),("id",n=>n["ArmyGuid"]=2),("row",n=>n["Row"]=9),
            ("tile",n=>n["TileIndex"]=357),("speed",n=>n["MovementSpeed"]=0),("auto",n=>n["IsAutoExplore"]=true),
            ("destination",n=>n["GoToDestinationTileIndex"]=509),("count",n=>n["UnitsTotalCount"]=2),
            ("active",n=>n["OwnCondition"]!["HasGoToAction"]=false),("locked",n=>n["OwnCondition"]!["IsLockedByBattle"]=true),
            ("further",n=>n["OwnCondition"]!["CanFurtherGoToAction"]=null),("unknown",n=>n["OwnCondition"]!["OwnRosterVerified"]=false),
            ("members",n=>n["Units"]![0]!["UnitGuid"]=8),("mirror",n=>n["Units"]![0]!["MovementRatio"]=1),
            ("exact",n=>n["Units"]![0]!["MovementRatioExact"]=null)})
            check(SiteRoute(w with{After=edit(w.After,n=>change(n["Military"]!["OwnArmies"]![0]!))})==null,"149.army-"+label);
        SimulationWitness Sim(bool post){
            int f=post?54:37;int x=post?52:49;int y=post?10:11;
            var s=Row(new{Seat=2,Frame=f+1,EconomicReadback=1,TravelReadback=1,
                Armies=new[]{new{Id=693,Column=x,Row=y,Units=new[]{9}}},Settlements=new[]{new{Column=66,Row=0}},
                Travel=new[]{new{Id=693,Viewer=2,Column=x,Row=y,Active=true,Destination=post?357:509,Units=new[]{new{Id=9,Movement=post?400:1000}}}}});
            return new(17,2,f,76,43,1000,s,"digest");
        }
        var a=Sim(false);var b=Sim(true);
        check(RouteToSiteReadback(w,edge,a,b),"149.direct");
        foreach(var (label,change) in new (string,Action<JsonNode>)[]{
            ("native",n=>n["Frame"]=77),("channel",n=>n["TravelReadback"]=0),("list",n=>n["Settlements"]=null),
            ("settled",n=>{n["Settlements"]![0]!["Column"]=53;n["Settlements"]![0]!["Row"]=4;}),
            ("actor",n=>n["Armies"]![0]!["Id"]=692),("column",n=>n["Armies"]![0]!["Column"]=53),
            ("orphan",n=>n["Armies"]![0]!["Units"]![0]=7),("member",n=>n["Travel"]![0]!["Units"]![0]!["Id"]=7),
            ("spent",n=>n["Travel"]![0]!["Units"]![0]!["Movement"]=399),("route",n=>n["Travel"]![0]!["Destination"]=509),
            ("inactive",n=>n["Travel"]![0]!["Active"]=false),("viewer",n=>n["Travel"]![0]!["Viewer"]=1)})
            check(!RouteToSiteReadback(w,edge,a,b with{Actual=edit(b.Actual,change)}),"149.native-"+label);
    }
}
