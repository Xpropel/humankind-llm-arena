using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void CancellationControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        int seq=0;void Test(bool ok)=>check(ok,"123.cancel."+(++seq));
        J Data(object o)=>JsonSerializer.SerializeToElement(o);
        const string cmd="cancel_army_movement",order="OrderCancelArmyMovement";
        J Frame(bool pre){
            var meta=new{WorldWidth=8,WorldHeight=7,GameId="G",LoadId="L",IsAlive=true,EmpireIndex=0,Turn=3,
                SandboxFrame=pre?20:23,SeatObservationSequence=pre?11:12,
                CapturedAtUtc=pre?"2026-12-01T12:00:00Z":"2026-12-01T12:00:01Z"};
            var conditions=new{OwnRosterVerified=true,HasGoToAction=pre,CanFurtherGoToAction=pre,IsLockedByBattle=false};
            object Unit(int id,decimal ratio)=>new{UnitGuid=id,DefinitionName="Unit_A",MovementRatioExact=ratio,MovementRatio=ratio,HealthRatio=1};
            var actor=new{ArmyGuid=32,OwnerEmpireIndex=0,TileIndex=17,Column=1,Row=2,OwnCondition=conditions,
                GoToDestinationTileIndex=pre?(int?)35:null,GoToDestinationTurn=pre?(int?)1:null,
                UnitsTotalCount=2,Units=new[]{Unit(95,0.5m),Unit(99,1)}};
            return Data(new{Meta=meta,Military=new{OwnArmies=new[]{actor}},UnavailableSections=Array.Empty<string>()});
        }
        SimulationWitness Sim(bool pre){
            var army=new{Id=32,Column=1,Row=2,Units=new[]{99,95}};
            var travel=new{Id=32,Column=1,Row=2,Viewer=0,Active=pre,Destination=pre?(int?)35:null,
                FinalNodeTurn=pre?(int?)2:null,ActionStart=pre?(int?)0:null,
                Units=new[]{new{Id=95,Movement=500,Health=1000},new{Id=99,Movement=1000,Health=1000}}};
            var s=Data(new{Seat=0,Frame=pre?21:24,TravelReadback=1,Armies=new[]{army},Travel=new[]{travel}});
            return new(3,0,pre?20:23,8,7,1000,s,Digest(s.GetRawText()));
        }
        var t=Data(new{Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
            EngineFailureFlags=Array.Empty<string>(),OrderType=order,ActionId="a",ActionType=cmd,IsTimeout=false,FailureCode="",OutcomeKind=1});
        string lead="SUCCESS: Cancelled movement for Army "+(char)96+"32"+(char)96+".";
        const string detail="Route cleared for armyId=32 F20 -> F23 | Previous destination (3,4) | Position unchanged (1,2) | Movement ratios unchanged for 2 unit(s).";
        var w=new ActionWitness(3,0,1,8,23,cmd,order,Data(new{armyGuid="32"}),Data(new{op="cancel_move",armyId="32"}),
            Frame(true),Frame(false),lead,null){Primary=t};
        var a=Sim(true);var b=Sim(false);var c=ReadCancellation(w);Test(c!=null);
        if(c==null)return;
        Test(c.Tile==17 && c.Destination==35 && c.Units.Length==2);
        Test(NativeCancellation(w,c,a,b));Test(CancellationText(w,c)==null);
        Test(CancellationText(w with{Body=lead+"\r\n"+detail},c)==true);
        foreach(var x in new[]{w with{Seat=2},w with{Frame=20},w with{T=4},w with{Order="OrderGoTo"},
            w with{Kind="move_army"},w with{Args=Data(new{armyId="32",op="cancel_move",x=1})},
            w with{Args=Data(new{armyId="32",op="other"})},w with{Parameters=Data(new{armyGuid="39"})},
            w with{Primary=edit(t,x=>x["OutcomeKind"]=2)},w with{Primary=edit(t,x=>x["PostOrderResponseValue"]=0)},
            w with{Primary=edit(t,x=>x["IsTimeout"]=true)},w with{Primary=edit(t,x=>x["EngineFailureFlags"]!.AsArray().Add("bad"))}})
            Test(ReadCancellation(x)==null);
        JsonNode Army(JsonNode x)=>x["Military"]!["OwnArmies"]![0]!;
        JsonNode Move(JsonNode x)=>x["Travel"]![0]!;
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>x["Meta"]!["EmpireIndex"]=3,x=>x["Meta"]!["WorldSeed"]=1,x=>x["Meta"]!["Turn"]=1,
            x=>x["Meta"]!["LoadId"]="other",x=>x["Meta"]!["WorldWidth"]=0,x=>x["Meta"]!["SeatObservationSequence"]=0,
            x=>x["Meta"]!["CapturedAtUtc"]=null,x=>x["UnavailableSections"]!.AsArray().Add("Military"),
            x=>Army(x)["ArmyGuid"]=31,x=>Army(x)["OwnerEmpireIndex"]=3,x=>Army(x)["TileIndex"]=18,
            x=>Army(x)["OwnCondition"]!["OwnRosterVerified"]=false,x=>Army(x)["OwnCondition"]!["IsLockedByBattle"]=true,
            x=>Army(x)["OwnCondition"]!["HasGoToAction"]=null,x=>Army(x)["UnitsTotalCount"]=1,
            x=>Army(x)["Units"]![1]!["UnitGuid"]=95,x=>Army(x)["Units"]![1]!["DefinitionName"]="Other",
            x=>Army(x)["Units"]![0]!["MovementRatioExact"]=0.6m,x=>Army(x)["Units"]![0]!["MovementRatio"]=0.1m,
            x=>x["Military"]!["OwnArmies"]!.AsArray().Add(Army(x).DeepClone())}){
            Test(ReadCancellation(w with{Before=edit(w.Before,change)})==null);
            Test(ReadCancellation(w with{After=edit(w.After,change)})==null);
        }
        foreach(int value in new[]{-1,17,56,int.MaxValue})
            Test(ReadCancellation(w with{Before=edit(w.Before,x=>Army(x)["GoToDestinationTileIndex"]=value)})==null);
        Test(ReadCancellation(w with{After=edit(w.After,x=>Army(x)["GoToDestinationTileIndex"]=35)})==null);
        Test(ReadCancellation(w with{After=edit(w.After,x=>Army(x)["GoToDestinationTurn"]=1)})==null);
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>x["Seat"]=1,x=>x["Frame"]=10,x=>x["TravelReadback"]=0,x=>x["Armies"]![0]!["Column"]=2,
            x=>Move(x)["Id"]=33,x=>Move(x)["Viewer"]=2,x=>Move(x)["Active"]=null,x=>Move(x)["Destination"]=29,
            x=>Move(x)["Units"]![0]!["Movement"]=1000,x=>Move(x)["Units"]![1]!["Health"]=350,
            x=>x["Travel"]!.AsArray().Add(Move(x).DeepClone()),x=>x["Armies"]![0]!["Units"]![0]=98}){
            Test(!NativeCancellation(w,c,a with{Actual=edit(a.Actual,change)},b));
            Test(!NativeCancellation(w,c,a,b with{Actual=edit(b.Actual,change)}));
        }
        foreach(string field in new[]{"32","F20","F23","(3,4)","(1,2)","2 unit(s)","Previous destination","Position unchanged"})
            Test(CancellationText(w with{Body=lead+"\n"+detail.Replace(field,"other")},c)==false);
        Test(CancellationText(w with{Body=lead.Replace("32","45")},c)==false);
        Test(CancellationText(w with{Body=lead+"\n"+detail+"\n"+detail},c)==false);
        int seq131=0;void Site(bool pass)=>check(pass,"131.stationary."+(++seq131));
        J SiteFrame(bool pre)=>edit(Frame(pre),x=>{
            var u=Army(x);u["MovementSpeed"]=4;u["IsAutoExplore"]=false;
            if(!pre)foreach(var id in u["Units"]!.AsArray()){id!["MovementRatioExact"]=0;id["MovementRatio"]=0;}
            x["Map"]=JsonSerializer.SerializeToNode(new{HexTilesIncluded=true,ExploredHexTiles=new[]{
                new{TileIndex=17,Column=1,Row=2,VisibilityState="LiveVisible",VisibleArmyGuid=32},
                new{TileIndex=35,Column=3,Row=4,VisibilityState="LiveVisible",VisibleArmyGuid=0}}});
            x["Settlements"]=new JsonArray();
            if(!pre)x["Settlements"]!.AsArray().Add(JsonSerializer.SerializeToNode(new{TileIndex=17,Column=1,Row=2,SettlementGuid=21,Status="Camp"}));
        });
        const string move=" Observed army 32 MP 2/4 -> 0/4 (F20 to F23). All remaining units have 0 MP (2/2).";
        const string dest=" Previous destination (3,4) active at F20. No active route at F23. Army 32 remains at (1,2).";
        var settle=w with{Before=SiteFrame(true),After=SiteFrame(false),Kind="found_outpost",Order="OrderArmySettle",
            Args=Data(new{mode="direct",armyId="32",x=1,y=2,convertIntoCity=false}),
            Parameters=Data(new{armyGuid="32",convertIntoCity="false",tileIndex="17"}),
            Primary=edit(t,x=>{x["ActionType"]="found_outpost";x["OrderType"]="OrderArmySettle";}),
            Body="OK.\r\nPlace."+move+dest};
        var stopped=b with{Actual=edit(b.Actual,x=>{foreach(var u in Move(x)["Units"]!.AsArray())u!["Movement"]=0;})};
        var site=FounderRoute(settle);Site(site!=null);
        if(site==null)return;
        Site(FounderLine(settle,site)==true);Site(FounderLine(settle with{Body=move},site)==null);
        Site(NativeCancellation(settle,site,a,stopped));Site(!NativeCancellation(settle,site,a,b));
        Site(ReadCancellation(settle)==null);Site(FounderRoute(w)==null);
        foreach(var v in new[]{settle with{Parameters=edit(settle.Parameters,x=>x["tileIndex"]="35")},
            settle with{Parameters=edit(settle.Parameters,x=>x["convertIntoCity"]="true")},
            settle with{Parameters=edit(settle.Parameters,x=>x["armyGuid"]="30")},
            settle with{Args=edit(settle.Args,x=>x["x"]=2)},settle with{Args=edit(settle.Args,x=>x["y"]=3)},
            settle with{Args=edit(settle.Args,x=>x["convertIntoCity"]=true)},
            settle with{Args=edit(settle.Args,x=>x["mode"]="march")},
            settle with{Args=edit(settle.Args,x=>x["extra"]=true)},
            settle with{Order="OrderArmyConvertToCity"},settle with{Seat=1},settle with{Frame=25},
            settle with{Primary=edit(settle.Primary,x=>x["OutcomeKind"]=2)},settle with{Primary=edit(settle.Primary,x=>x["OrderType"]="Other")},
            settle with{Before=edit(settle.Before,x=>x["Settlements"]=JsonNode.Parse(settle.After.P("Settlements").GetRawText()))},
            settle with{After=edit(settle.After,x=>x["Settlements"]![0]!["Status"]="City")},
            settle with{After=edit(settle.After,x=>x["Settlements"]![0]!["Row"]=1)},
            settle with{After=edit(settle.After,x=>x["Settlements"]![0]!["SettlementGuid"]=-1)},
            settle with{After=edit(settle.After,x=>x["Settlements"]!.AsArray().Add(x["Settlements"]![0]!.DeepClone()))},
            settle with{After=edit(settle.After,x=>Army(x)["OwnCondition"]!["HasGoToAction"]=true)},
            settle with{Before=edit(settle.Before,x=>Army(x)["OwnCondition"]!["HasGoToAction"]=false)},
            settle with{After=edit(settle.After,x=>Army(x)["GoToDestinationTileIndex"]=35)}})
            Site(FounderRoute(v)==null);
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>Army(x)["IsAutoExplore"]=true,x=>Army(x)["Units"]![1]!["UnitGuid"]=96,
            x=>Army(x)["Units"]![0]!["MovementRatioExact"]=0.25m,x=>Army(x)["Units"]![0]!["MovementRatio"]=0.25m,
            x=>Army(x)["OwnerEmpireIndex"]=3,x=>x["Map"]!["HexTilesIncluded"]=false,
            x=>x["Map"]!["ExploredHexTiles"]![0]!["VisibleArmyGuid"]=0,
            x=>x["Map"]!["ExploredHexTiles"]![1]!["VisibilityState"]="LastSeen",
            x=>x["Map"]!["ExploredHexTiles"]![1]!["Row"]=2,
            x=>x["Map"]!["ExploredHexTiles"]!.AsArray().Add(x["Map"]!["ExploredHexTiles"]![0]!.DeepClone())}){
            Site(FounderRoute(settle with{Before=edit(settle.Before,change)})==null);
            Site(FounderRoute(settle with{After=edit(settle.After,change)})==null);
        }
        foreach(string key in new[]{"2/4","0/4","F20","F23","2/2","Previous destination ","(3,4)","Army 32","(1,2)","No active route at F"})
            Site(FounderLine(settle with{Body=settle.Body.Replace(key,"changed")},site)==false);
        Site(FounderLine(settle with{Body=move+dest+dest},site)==false);
        Site(FounderLine(settle,null)==false);
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>Move(x)["Units"]![1]!["Movement"]=2,x=>Move(x)["Destination"]=32,x=>Move(x)["Viewer"]=1,
            x=>x["TravelReadback"]=0,x=>x["Armies"]![0]!["Row"]=3}){
            Site(!NativeCancellation(settle,site,a with{Actual=edit(a.Actual,change)},stopped));
            Site(!NativeCancellation(settle,site,a,stopped with{Actual=edit(stopped.Actual,change)}));
        }
    }
}