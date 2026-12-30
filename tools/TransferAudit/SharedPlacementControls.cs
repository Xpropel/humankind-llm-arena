using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static void FoggedPlacementControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> change)
    {
        int n=0;void Test(bool ok)=>check(ok,"128.fogged.wonder."+(++n));
        J D(object item)=>JsonSerializer.SerializeToElement(item);
        const string name="Extension_ArtificialWonder_Test",part="Extension_ArtificialWonderParticipation_Test";
        J Frame(bool before){
            var selected=new{TileIndex=11,Column=1,Row=1};
            var offer=new{DefinitionName=name,IsAvailable=true,IsPositionable=true,IsEmpireWideConstruction=true,
                IsSharedParticipation=false,ValidPlacementTiles=new object[]{selected,new{TileIndex=12,Column=2,Row=1}},
                ValidPlacementTilesTotalCount=2,ValidPlacementTilesTruncated=false,ValidPlacementTileOrder="EngineTerritoryOrder"};
            var card=new{DefinitionName=name,ParticipationDefinitionName=part,Status=before?"Claimed":"InConstruction",
                ClaimedByEmpireIndex=2,ClaimerEmpireIndex=2,CurrentEmpireIndex=2,BuiltTileIndex=before?-1:11,Column=before?-1:1,Row=before?-1:1};
            var proj=new{DefinitionName=name,ParticipationDefinitionName=part,EmpireIndex=2,IsAllocated=true,VisibleSiteOnly=false,
                TileIndex=11,Status="InConstruction",IsFrozen=false,ProjectReference=new string('B',64),CostExact=100,
                InvestedExact=0,ProductionGainPerTurnExact=0,ParticipantsObserved=true,ParticipatingSettlementGuids=Array.Empty<int>()};
            var city=new{SettlementGuid=42,Status="City",TileIndex=21,Column=1,Row=2,ObservedConstructionQueueLength=1,
                ConstructionQueue=new[]{new{ConstructionId=2,DefinitionName="Farm",TargetTileIndex=-1,QueueIndex=0}},
                AvailableConstructions=before?new object[]{offer}:Array.Empty<object>()};
            var map=new{HexTilesIncluded=true,
                ExploredHexTiles=new[]{new{TileIndex=11,Column=1,Row=1,TerritoryIndex=4,VisibilityState=before?"ExploredFogged":"LiveVisible"}},
                ExploredTerritories=new[]{new{TerritoryIndex=4,OwnerEmpireIndex=2,SettlementGuid=42,SettlementCenterTileIndex=21}}};
            var m=new{EmpireIndex=2,Turn=19,GameId="G",LoadId="L",IsAlive=true,WorldWidth=10,WorldHeight=6,
                SandboxFrame=before?25:28,SeatObservationSequence=before?32:33,
                CapturedAtUtc=before?"2026-12-01T12:00:02Z":"2026-12-01T12:00:06Z"};
            return D(new{Meta=m,UnavailableSections=Array.Empty<string>(),Map=map,Settlements=new[]{city},
                WondersAndProjects=new{ArtificialWonders=new[]{card},EmpireWideConstructions=before?Array.Empty<object>():new object[]{proj}}});
        }
        var ticket=D(new{ActionType=PlaceShared,OrderType=PlaceNative,ActionId="x",OrderResponse="Valid",PostOrderResponse="Valid",
            Succeeded=true,PostOrderResponseValue=1,IsTimeout=false,OutcomeKind=1,FailureCode="",EngineFailureFlags=Array.Empty<string>()});
        var arg=D(new{op="start_shared",cityId="42",item=name,x=1,y=1});
        var cmd=D(new{settlementGuid="42",constructibleName=name,tileIndex="11"});
        var w=new ActionWitness(19,2,1,3,28,PlaceShared,PlaceNative,cmd,arg,Frame(true),Frame(false),"",null){Primary=ticket};
        bool Match(ActionWitness trial)=>EmptyPlacement(trial).Known();
        Test(Match(w));Test(!Match(w with{Primary=default}));
        JsonNode City(JsonNode x)=>x["Settlements"]![0]!;
        JsonNode Offer(JsonNode x)=>City(x)["AvailableConstructions"]![0]!;
        JsonNode Card(JsonNode x)=>x["WondersAndProjects"]!["ArtificialWonders"]![0]!;
        JsonNode Map(JsonNode x)=>x["Map"]!;
        JsonNode Hex(JsonNode x)=>Map(x)["ExploredHexTiles"]![0]!;
        JsonNode Area(JsonNode x)=>Map(x)["ExploredTerritories"]![0]!;
        foreach(Action<JsonNode> edit in new Action<JsonNode>[]{
            x=>x["Meta"]!["EmpireIndex"]=3,x=>x["Meta"]!["SeatObservationSequence"]=0,
            x=>x["Meta"]!["SandboxFrame"]=-1,x=>x["Meta"]!["GameId"]="X",x=>x["Meta"]!["WorldSeed"]=3,
            x=>x["Meta"]!["CapturedAtUtc"]=null,x=>x["UnavailableSections"]!.AsArray().Add("Map"),
            x=>Card(x)["ClaimedByEmpireIndex"]=1,x=>Card(x)["CurrentEmpireIndex"]=1,x=>Card(x)["ClaimerEmpireIndex"]=1,
            x=>Card(x)["DefinitionName"]="another",x=>Card(x)["Status"]="Finished",x=>Card(x)["BuiltTileIndex"]=8,
            x=>Card(x)["Column"]=5,x=>Card(x)["ParticipationDefinitionName"]="another",
            x=>x["WondersAndProjects"]!["ArtificialWonders"]!.AsArray().Add(Card(x).DeepClone()),
            x=>Map(x)["HexTilesIncluded"]=false,x=>Hex(x)["TerritoryIndex"]=6,x=>Hex(x)["VisibilityState"]="Unknown",
            x=>Area(x)["SettlementGuid"]=41,x=>Area(x)["SettlementCenterTileIndex"]=10,x=>Area(x)["OwnerEmpireIndex"]=1,
            x=>Map(x)["ExploredHexTiles"]!.AsArray().Add(Hex(x).DeepClone()),x=>City(x)["TileIndex"]=15}){
            Test(!Match(w with{Before=change(w.Before,edit)}));
            Test(!Match(w with{After=change(w.After,edit)}));
        }
        foreach(Action<JsonNode> edit in new Action<JsonNode>[]{
            x=>Offer(x)["IsAvailable"]=false,x=>Offer(x)["ValidPlacementTilesTotalCount"]=1,
            x=>Offer(x)["ValidPlacementTilesTruncated"]=true,x=>Offer(x)["ValidPlacementTileOrder"]="Unknown",
            x=>Offer(x)["ValidPlacementTilesLimit"]=10,x=>Offer(x)["ValidPlacementTiles"]![0]!["Showable"]=false,
            x=>Offer(x)["ValidPlacementTiles"]![0]!["TileIndex"]=21,x=>Offer(x)["ValidPlacementTiles"]![0]!["Column"]=0,
            x=>Offer(x)["ValidPlacementTiles"]![1]=Offer(x)["ValidPlacementTiles"]![0]!.DeepClone(),
            x=>Offer(x)["ValidPlacementTiles"]=null,x=>City(x)["AvailableConstructions"]!.AsArray().Add(Offer(x).DeepClone())})
            Test(!Match(w with{Before=change(w.Before,edit)}));
        Test(!Match(w with{After=change(w.After,x=>Hex(x)["VisibilityState"]="ExploredFogged")}));
        Test(!Match(w with{After=change(w.After,x=>x["Meta"]!["SeatObservationSequence"]=32)}));
        foreach(Action<JsonNode> edit in new Action<JsonNode>[]{
            x=>x["ActionId"]="",x=>x["OrderType"]="Other",x=>x["PostOrderResponse"]="Invalid",x=>x["OutcomeKind"]=0,x=>x["IsTimeout"]=true})
            Test(!Match(w with{Primary=change(ticket,edit)}));
        // Pre-action evidence does not rely on a visible district or army.
        Test(Match(w with{Before=change(w.Before,x=>Hex(x)["VisibleArmyGuid"]=null)}));
    }

    static void PlaceSiteControls(Action<bool,string> check)
    {
        SharedPauseControls(check);
        J D(object x)=>JsonSerializer.SerializeToElement(x);
        J Edit(J seed,Action<JsonNode> f){var n=JsonNode.Parse(seed.GetRawText())!;f(n);return D(n);}
        var arg=D(new{cityId="736",op="start_shared",item="Site",x=47,y=25});
        var cmd=D(new{settlementGuid="736",constructibleName="Site",tileIndex="1947"});
        var site=new{DefinitionName="Site",ParticipationDefinitionName="Join",EmpireIndex=2,IsAllocated=true,IsFrozen=false,VisibleSiteOnly=false,
            Status="InConstruction",ParticipantsObserved=true,ParticipatingSettlementGuids=Array.Empty<int>(),TileIndex=1947,
            ProjectReference=new string('A',64),CostExact=200,InvestedExact=0,ProductionGainPerTurnExact=0};
        J State(bool start)=>D(new{Meta=new{EmpireIndex=2,SandboxFrame=start?283:286,Turn=12,WorldWidth=76,WorldHeight=43},
            Settlements=new[]{new{SettlementGuid=736,Status="City",ObservedConstructionQueueLength=1,
                ConstructionQueue=new[]{new{ConstructionId=35,QueueIndex=0,DefinitionName="Farm",TargetTileIndex=-1}},
                AvailableConstructions=new object[]{new{DefinitionName="Site",IsAvailable=true,IsPositionable=true,
                    IsEmpireWideConstruction=true,IsSharedParticipation=false},new{DefinitionName="Join",IsAvailable=true,IsSharedParticipation=true}}}},
            Map=new{ExploredHexTiles=new[]{new{TileIndex=1947,Column=47,Row=25,TerritoryIndex=41,VisibilityState="LiveVisible"}},
                ExploredTerritories=new[]{new{TerritoryIndex=41,SettlementGuid=736,OwnerEmpireIndex=2}}},
            WondersAndProjects=new{EmpireWideConstructions=start?Array.Empty<object>():new object[]{site}}});
        var seen=new{Observed=new{VerifiedSlot=true,Seat=2,Tile=1947,Project="Site",Participation="Join",Cost=200000,Invested=0,
            Status="InConstruction"},Contributors=Array.Empty<int>()};
        var no=D(new{Seat=2,ProjectReadback=1,Projects=Array.Empty<object>()});
        var yes=D(new{Seat=2,ProjectReadback=1,Projects=new[]{seen}});
        var line="Shared site | F283 -> F286 | E2 | city 736 | Site at (47,25) | InConstruction | invested 0/200 | "+
            "participants 0 | rate 0/t | timer unavailable | Queue unchanged. Placement confirmed. This city has no participation row."+
            " To contribute here use city_queue(cityId=\"736\",op=\"shared\",item=\"Join\").";
        var w=new ActionWitness(12,2,1,4,286,PlaceShared,PlaceNative,cmd,arg,State(true),State(false),line,null);
        int i=0;
        void C(bool ok)=>check(ok,"67.placement."+(++i));
        C(EmptyPlacement(w).Known());C(DirectPlacement(no,yes,D(site),2,1000));C(SitePrinted(w,D(site)));
        foreach(var change in new Action<JsonNode>[]{n=>n["x"]=48,n=>n["x"]=76,n=>n["y"]=-1,n=>n["op"]="shared",
            n=>n["item"]="Join",n=>n["cityId"]="735",n=>n["items"]=new JsonArray()})
            C(!EmptyPlacement(w with{Args=Edit(arg,change)}).Known());
        foreach(var change in new Action<JsonNode>[]{n=>n["Meta"]!["SandboxFrame"]=283,n=>n["Meta"]!["EmpireIndex"]=0,
            n=>n["Settlements"]![0]!["ConstructionQueue"]![0]!["ConstructionId"]=36,
            n=>n["Settlements"]![0]!["ObservedConstructionQueueLength"]=0,
            n=>n["WondersAndProjects"]!["EmpireWideConstructions"]![0]!["TileIndex"]=1948,
            n=>n["WondersAndProjects"]!["EmpireWideConstructions"]![0]!["ParticipantsObserved"]=false,
            n=>n["WondersAndProjects"]!["EmpireWideConstructions"]![0]!["ParticipatingSettlementGuids"]=new JsonArray(736),
            n=>n["WondersAndProjects"]!["EmpireWideConstructions"]![0]!["VisibleSiteOnly"]=true,
            n=>n["WondersAndProjects"]!["EmpireWideConstructions"]![0]!["ProductionGainPerTurnExact"]=7})
            C(!EmptyPlacement(w with{After=Edit(w.After,change)}).Known());
        foreach(var change in new Action<JsonNode>[]{n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibilityState"]="Fog",
            n=>n["Map"]!["ExploredTerritories"]![0]!["OwnerEmpireIndex"]=1,n=>n["Settlements"]![0]!["AvailableConstructions"]![0]!["IsAvailable"]=false,
            n=>n["WondersAndProjects"]!["EmpireWideConstructions"]=JsonNode.Parse(D(new[]{site}).GetRawText())})
            C(!EmptyPlacement(w with{Before=Edit(w.Before,change)}).Known());
        foreach(var change in new Action<JsonNode>[]{n=>n["ProjectReadback"]=0,n=>n["Seat"]=1,n=>n["Projects"]![0]!["Contributors"]=new JsonArray(736),
            n=>n["Projects"]![0]!["Observed"]!["VerifiedSlot"]=false,n=>n["Projects"]![0]!["Observed"]!["Cost"]=201000,
            n=>n["Projects"]![0]!["Observed"]!["Seat"]=1,n=>n["Projects"]![0]!["Observed"]!["Tile"]=1946,
            n=>n["Projects"]![0]!["Observed"]!["Project"]="Other",n=>n["Projects"]![0]!["Observed"]!["Participation"]="Else",
            n=>n["Projects"]![0]!["Observed"]!["Status"]="Freezed",n=>n["Projects"]![0]!["Observed"]!["Invested"]=1})
            C(!DirectPlacement(no,Edit(yes,change),D(site),2,1000));
        C(!DirectPlacement(yes,yes,D(site),2,1000));C(!DirectPlacement(no,yes,D(site),2,100));
        foreach(string key in new[]{"F283","F286","city 736","(47,25)","0/200","participants 0","0/t","op=\"shared\"","Join"})
            C(!SitePrinted(w with{Body=line.Replace(key,"?")},D(site)));
        C(!SitePrinted(w with{Body=line+"\n"+line},D(site)));
    }
}
