using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Synthetic player, tool and native projections. No archive or runtime dependencies.
    sealed record ForestCase(ActionWitness Order,J Tool,SimulationWitness Pre,SimulationWitness Post,Check[] Facts);
    static J ForestEdit(J source,Action<JsonNode> edit){
        var node=JsonNode.Parse(source.GetRawText())!;edit(node);return Parse(node.ToJsonString());
    }
    static SimulationWitness ForestSample(J row){
        var sim=row.List("Seats").First().P("Simulation");
        return new(row.I("Turn"),sim.I("Seat"),row.I("Frame"),76,43,row.I("One"),sim,Digest(sim.GetRawText()),row);
    }
    static ForestCase ForestFixture(int variant)
    {
        static J E(object value)=>JsonSerializer.SerializeToElement(value);
        bool walk=variant%2==1,missing=variant==3;
        const int region=11,tile=1234,army=4000,city=3010,seat=1;
        int start=walk?tile+75:tile,main=variant==0?12:region;
        int size=new[]{1,5,1,2}[variant],amount=new[]{23,117,23,55}[variant];
        int reserve=variant==2?5005:0;
        int[] members=Enumerable.Range(5000,size).ToArray();
        int[] regions=main==region?[region]:[region,main];
        string terrain=variant>=2?"TerrainType_WoodLand":"TerrainType_Forest";
        string action=walk?"goto_and_cut_forest":"cut_forest",order=walk?"OrderGoToAndCutForest":"OrderCutForest";
        const string left="2025-01-01T00:00:03Z",right="2025-01-01T00:00:06Z";
        decimal Mp(bool after)=>variant==2?.5m:after && walk?(missing?.25m:.5m):1m;
        J View(bool after){
            int at=after?tile:start;
            object Cell(int pos)=>new {TileIndex=pos,Column=pos%76,Row=pos/76,TerritoryIndex=region,Elevation=1,
                VisibilityState="LiveVisible",TerrainType=terrain,VisibleArmyGuid=pos==at && !(after && missing)?army:0};
            var a=new{ArmyGuid=army,OwnerEmpireIndex=seat,State=after?"CuttingForest":"Idle",
                TileIndex=at,Column=at%76,Row=at/76,IsRetreating=false,IsAutoExplore=false,IsLocked=false,
                GoToDestinationTileIndex=(int?)null,GoToDestinationTurn=(int?)null,UnitsTotalCount=size,
                Units=members.Select(u=>new{UnitGuid=u,MovementRatioExact=Mp(after)}),
                OwnCondition=new{OwnRosterVerified=true,HasGoToAction=false,CanFurtherGoToAction=false,IsLockedByBattle=false,
                    CutForest=after?new {Stock=0,GaugeSize=amount,RemainingTurns=1,ProductionGain=40,SiegePointNet=0,PollutionGain=0}:null}};
            return E(new{Meta=new{GameId="g",LoadId="l",BridgeVersion="0.6.20",WorldWidth=76,WorldHeight=43,WorldWrap=true,
                WorldSeed=(int?)null,Turn=30,EmpireGuid=88,EmpireIndex=seat,NumberOfMajorEmpires=4,IsAlive=true,
                SeatObservationSequence=after?21:20,CapturedAtUtc=after?right:left,SandboxFrame=after?15:10},
                Economy=new{FixedPointScale=1000},UnavailableSections=Array.Empty<string>(),Map=new{HexTilesIncluded=true,
                    ExploredHexTiles=walk?new[]{Cell(tile),Cell(start)}:new[]{Cell(tile)},
                    ExploredTerritories=new[]{new{TerritoryIndex=region,OwnerEmpireIndex=seat,IsOwnedByCity=true,
                      SettlementStatus="City",SettlementGuid=city,SettlementCenterTileIndex=5}}},
                Military=new{OwnArmies=new[]{a},VisibleForeignArmies=Array.Empty<object>()},
                Settlements=new[]{new{SettlementGuid=city,Status="City",MainTerritoryIndex=main,AttachedTerritoryIndices=regions,
                    TileIndex=5,Column=5,Row=0,CurrentProductionStock=reserve/1000m}}});
        }
        SimulationWitness Raw(bool after){
            int at=after?tile:start;var mask=new byte[(76*43+7)/8];
            foreach(int n in new[]{start,tile})mask[n>>3]|=(byte)(1<<(n&7));
            string state=after?"CuttingForest":"Idle";
            var sim=new{Seat=seat,Frame=after?16:11,TravelReadback=1,EconomicReadback=1,RegionReadback=1,
                Armies=new[]{new{Id=army,OwnerEmpireIndex=seat,Column=at%76,Row=at/76,State=state,Units=members}},
                Travel=new[]{new{Id=army,Column=at%76,Row=at/76,Viewer=seat,Active=false,Destination=(int?)null,
                    Units=members.Select(u=>new{Id=u,Movement=(int)(Mp(after)*1000)})}},
                Settlements=new[]{new{Id=city,Column=5,Row=0,Status="City",Land=new{ReverseLinks=true,Territories=regions},
                   Construction=new{Reserve=reserve}}}};
            return ForestSample(E(new{DetailSchema=3,Tiles=76*43,Revision=0,Turn=30,Frame=after?15:10,One=1000,
                Game="g",Load="l",TravelReadback=1,
                BeganUtc=after?"2025-01-01T00:00:04Z":"2025-01-01T00:00:01Z",
                Utc=after?"2025-01-01T00:00:05Z":"2025-01-01T00:00:02Z",
                Seats=new[]{new{Seat=seat,Simulation=sim,ExploredMask=mask,VisibleMask=mask,
                    Terrain=new[]{new object[]{tile,region,1,terrain}},
                    OwnArmies=new[]{new{Id=army,TileIndex=at,State=state,
                       Members=members.Select(u=>new{Id=u,MovementRaw=(int)(Mp(after)*1000)})}}}}}));
        }
        var args=walk?E(new{op="move_cut_forest",armyId="4000",x=tile%76,y=tile/76,maxTurns=1}):
                      E(new{op="cut_forest",armyId="4000",x=tile%76,y=tile/76,stop=false});
        var p=walk?E(new{armyGuid="4000",tileIndex="1234",maxTurns="1"}):E(new{armyGuid="4000",tileIndex="1234",stop="false"});
        const string message="Army `4000` started cutting forest at tile `1234`. Completion is not yet observed.";
        const string body="SUCCESS: "+message;
        var primary=E(new{Succeeded=true,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
            FailureCode=(string?)null,EngineFailureFlags=(string?)null,ActionType=action,ActionId="a",OrderType=order,
            OutcomeKind=1,PathResultStatus=walk?"Success":null,VerificationMessage=message});
        var audit=new ActionWitness(30,seat,1,10,15,action,order,p,args,View(false),View(true),body,null){Primary=primary};
        var tool=E(new{ToolName="army_upkeep",ToolCallId="a",ProviderCallSequence=20,ReceiptId="r",Turn=30,EmpireIndex=seat,Round=10,
            Succeeded=true,VerifiedActions=1,OrderRows=1,PendingVerification=false,ArgumentsJson=args.GetRawText(),
            Delivery=new{Schema=1,InputFrame=10,ReturnedFrame=15,InputObservation=20,ReturnedObservation=21,
                InputCapturedAtUtc=left,ReturnedCapturedAtUtc=right,BodyChars=body.Length,BodySha256=Digest(body)},
            Observation=new{Turn=30,EmpireIndex=seat,InputFrame=10,ReturnedFrame=15,GameId="g",LoadId="l",ActionIds=new[]{"a"},
                Input=new{UnavailableSections=Array.Empty<string>()},Returned=new{UnavailableSections=Array.Empty<string>()}}});
        return new(audit,tool,Raw(false),Raw(true),[new("GameEffect",30,seat,10,15,"StartCuttingForest","Match","bound","bound"),
            new("FeedbackFacts",30,seat,10,15,"ForestStartCompletionUnconfirmed","Match","observed","observed")]);
    }

    static void ForestStartControls(Action<bool,string> check)
    {
        foreach(int k in Enumerable.Range(0,4)){
            var f=ForestFixture(k);var w=f.Order;var tool=f.Tool;var a=f.Pre;var b=f.Post;
            void Test(bool ok,string key)=>check(ok,"Forest."+k+"."+key);
            var step=ForestChange(w);
            Test(step!=null && step.Walked==(k%2==1) && step.Actor.LocatedByOwnRoster==(k==3),"Start");
            Test(ForestLink(w,tool) && ForestDelivery(w,tool,step!) && w.Body.Length==91,"OldDelivery");
            string line=ForestDetails(w,step!);
            bool Extended(string suffix){
                string message=ForestText(step!)+suffix,body="SUCCESS: "+message;
                var edit=w with{Body=body,Primary=ForestEdit(w.Primary,n=>n["VerificationMessage"]=message)};
                var linked=ForestEdit(tool,n=>{n["Delivery"]!["BodyChars"]=body.Length;n["Delivery"]!["BodySha256"]=Digest(body);});
                return ForestDelivery(edit,linked,step!) &&
                    ForestTarget(edit,a,b,f.Facts).ForestStartReadback?.ReceiptDetail=="ObservedWorkAndForecast";
            }
            Test(Extended(line),"Forecast");
            Test(!Extended(line.Replace("F15","F14")),"WrongForecastFrame");
            Test(!Extended(line.Replace("gain 40","gain 41")),"WrongForecast");
            Test(!Extended(line.Replace("left 1","left 2")),"WrongTime");
            Test(!Extended(line.Replace("0/","1/")),"WrongProgress");
            Test(!Extended(line.Replace("4000","4010")),"WrongLink");
            Test(!Extended(line+" Production credited."),"ExtraClaim");
            if(k==3)Test(!Extended(line.Replace("Map flag absent. ","")),"MissingCaution");
            var result=ForestTarget(w,a,b,f.Facts);
            Test(result.State=="Match" && result.ForestStartReadback is { WorkStock:0,EstimatedTurns:1,
                ListedProductionGain:40,ReceiptDetail:"StartOnly",CompletionAndPayout:"NotEstablished",
                RegionReserve:{City:"3010"} } info && info.RegionReserve.Before==info.RegionReserve.After &&
                info.RegionReserve.Before==(k==2?5.005m:0m) &&
                info.MapMarker==(k==3?"ExplicitZeroWithOwnRoster":"Matched"),"Observation");
            Test(ForestTarget(w,a,b,[f.Facts[0]]).ForestStartReadback?.ReceiptDetail=="Unverified","NoFeedback");
            Test(ForestTarget(w,a,b,[]).State=="Unavailable" && ForestTarget(w,a,b,[f.Facts[0],f.Facts[0]]).State=="Unavailable","NoGameOrRepeat");
            Test(ForestTarget(w,a,b,[f.Facts[0] with{Seat=2}]).State=="Unavailable","WrongProofSeat");
            Test(ForestTarget(w,a,b with{NativeSha256="X"},f.Facts).State=="Unavailable","Digest");
            Test(ForestTarget(w,a,b with{Viewer=2},f.Facts).State=="Unavailable","Viewer");
            Test(ForestTarget(w,a,b with{Scale=1},f.Facts).State=="Unavailable","Scale");
            Test(ForestTarget(w,a,b with{Width=1},f.Facts).State=="Unavailable","Bounds");
            Test(!ForestDelivery(w with{Delivery="LastBatch"},tool,step!),"NoCreditLastBatch");
            Test(!ForestDelivery(w with{Body=w.Body+" completed"},tool,step!),"Extra");
            Test(!ForestDelivery(w with{Body=w.Body.Replace("1234","1235")},tool,step!),"WrongBody");
            Test(!ForestDelivery(w with{Primary=ForestEdit(w.Primary,n=>n["VerificationMessage"]="")},tool,step!),"TicketText");
            Test(!ForestDelivery(w,ForestEdit(tool,n=>n["Delivery"]!["BodySha256"]=""),step!),"ReceiptSHA");
            Test(!ForestDelivery(w,ForestEdit(tool,n=>n["Delivery"]!["BodyChars"]=90),step!),"ReceiptLength");
            Test(!ForestLink(w,ForestEdit(tool,n=>n["Observation"]!["ActionIds"]![0]="b")),"ActionId");
            Test(!ForestLink(w,ForestEdit(tool,n=>n["ToolCallId"]="b")),"ToolId");
            Test(!ForestLink(w,ForestEdit(tool,n=>n["ArgumentsJson"]="{}")),"Echo");
            Test(!ForestLink(w,ForestEdit(tool,n=>n["ErrorCode"]="error")),"ToolFailure");
            Test(!ForestLink(w,ForestEdit(tool,n=>n["PendingVerification"]=true)),"Pending");
            Test(!ForestLink(w,ForestEdit(tool,n=>n["Delivery"]!["InputObservation"]=19)),"Observation");
            Test(!ForestLink(w,ForestEdit(tool,n=>n["Delivery"]!["ReturnedCapturedAtUtc"]="2025-01-01T00:00:06.001Z")),"Stamp");
            Test(!ForestLink(w,ForestEdit(tool,n=>n["OrderRows"]=2)),"Multi");
            void Deny(ActionWitness v,string reason)=>Test(ForestChange(v)==null,reason);
            void Before(Action<JsonNode> change,string reason)=>Deny(w with{Before=ForestEdit(w.Before,change)},reason);
            void After(Action<JsonNode> change,string reason)=>Deny(w with{After=ForestEdit(w.After,change)},reason);
            JsonNode Army(JsonNode n)=>n["Military"]!["OwnArmies"]![0]!;
            JsonNode Own(JsonNode n)=>Army(n)["OwnCondition"]!;
            JsonNode Work(JsonNode n)=>Own(n)["CutForest"]!;
            JsonNode Cell(JsonNode n)=>n["Map"]!["ExploredHexTiles"]![0]!;
            Deny(w with{Phase=2},"Subphase");
            Deny(w with{Order="OrderGoTo"},"OnlyMove");
            Deny(w with{Args=ForestEdit(w.Args,n=>n["armyId"]=4000)},"Numeric");
            Deny(w with{Args=ForestEdit(w.Args,n=>n["armyId"]="04000")},"LeadingZeros");
            Deny(w with{Args=ForestEdit(w.Args,n=>n["x"]=2)},"OtherX");
            Deny(w with{Args=ForestEdit(w.Args,n=>n["y"]=-1)},"Negative");
            Deny(w with{Args=ForestEdit(w.Args,n=>n["unknown"]=1)},"ExtraKey");
            Deny(w with{Args=ForestEdit(w.Args,n=>{if(k%2==1)n["maxTurns"]=2;else n["stop"]=true;})},"StopOrHorizon");
            Deny(w with{Parameters=ForestEdit(w.Parameters,n=>n["tileIndex"]="1235")},"WrongTile");
            Deny(w with{Parameters=ForestEdit(w.Parameters,n=>n["armyGuid"]="4001")},"WrongArmy");
            Deny(w with{Primary=ForestEdit(w.Primary,n=>n["PathResultStatus"]="Fail")},"NoPath");
            Deny(w with{Primary=ForestEdit(w.Primary,n=>n["PostOrderResponse"]="Invalid")},"NoPost");
            Deny(w with{Primary=ForestEdit(w.Primary,n=>n["OutcomeKind"]=2)},"Unverified");
            Deny(w with{Primary=ForestEdit(w.Primary,n=>n["IsTimeout"]=true)},"Timeout");
            Before(n=>n["Meta"]!["GameId"]="other","CrossGame");
            After(n=>n["Meta"]!["LoadId"]="other","CrossLoad");
            After(n=>n["Meta"]!["Turn"]=31,"OtherTurn");
            After(n=>n["Meta"]!["EmpireIndex"]=3,"OtherSeat");
            After(n=>n["Meta"]!["SandboxFrame"]=10,"Clock");
            After(n=>n["Meta"]!["SeatObservationSequence"]=20,"ReverseSequence");
            After(n=>n["UnavailableSections"]!.AsArray().Add("Map"),"Section");
            Before(n=>Army(n)["State"]="CuttingForest","Existing");
            Before(n=>Own(n)["CutForest"]=new JsonObject(),"BeforeWork");
            Before(n=>Own(n)["OwnRosterVerified"]=false,"UnverifiedBefore");
            After(n=>Army(n)["State"]="Idle","ArrivedOnly");
            After(n=>Army(n)["OwnerEmpireIndex"]=0,"Owner");
            After(n=>Army(n)["UnitsTotalCount"]=0,"Count");
            After(n=>Army(n)["Units"]![0]!["UnitGuid"]=6789,"Member");
            After(n=>Army(n)["Units"]![0]!["MovementRatioExact"]=2,"BadMP");
            After(n=>Army(n)["TileIndex"]=1233,"WrongPlace");
            After(n=>Army(n)["IsLocked"]=true,"Lock");
            After(n=>Army(n)["IsAutoExplore"]=true,"Auto");
            After(n=>Army(n)["IsRetreating"]=true,"Retreat");
            After(n=>Own(n)["HasGoToAction"]=true,"Travel");
            After(n=>Own(n)["CanFurtherGoToAction"]=true,"Continue");
            After(n=>Own(n)["IsLockedByBattle"]=true,"Battle");
            After(n=>Own(n)["OwnRosterVerified"]=null,"UnverifiedAfter");
            After(n=>Army(n)["GoToDestinationTileIndex"]=1234,"Destination");
            After(n=>Own(n)["CutForest"]=null,"NoProgress");
            After(n=>Work(n)["GaugeSize"]=0,"Gauge");
            After(n=>Work(n)["GaugeSize"]=123.0001m,"ExcessPrecision");
            After(n=>Work(n)["ProductionGain"]=int.MaxValue/1000m,"FixedSentinel");
            After(n=>Work(n)["SiegePointNet"]=decimal.MinValue,"Extreme");
            After(n=>n["Economy"]!["FixedPointScale"]=1,"WrongScale");
            After(n=>n["Map"]!["ExploredHexTiles"]!.AsArray().Add(new JsonObject{["TileIndex"]=61,["Column"]=18,["Row"]=16}),"AmbiguousCoordinates");
            After(n=>Work(n)["Stock"]=1,"PriorWork");
            After(n=>Work(n)["RemainingTurns"]=0,"Finish");
            After(n=>Work(n)["ProductionGain"]=-1,"Yield");
            After(n=>Work(n)["SiegePointNet"]=null,"Siege");
            After(n=>Work(n)["PollutionGain"]=-1,"Pollution");
            After(n=>n["Military"]!["OwnArmies"]!.AsArray().Add(Army(n).DeepClone()),"Duplicate");
            After(n=>n["Military"]!["VisibleForeignArmies"]!.AsArray().Add(new JsonObject{["TileIndex"]=1234}),"Foreign");
            Before(n=>Cell(n)["VisibilityState"]="ExploredFogged","Fog");
            After(n=>Cell(n)["VisibilityState"]="Detected","Detected");
            After(n=>Cell(n)["TerrainType"]="Plains","TerrainChanged");
            After(n=>Cell(n)["TerritoryIndex"]=44,"AreaChanged");
            Before(n=>Cell(n)["VisibleArmyGuid"]=3000,"OriginFlag");
            After(n=>Cell(n)["VisibleArmyGuid"]=3000,"ConflictFlag");
            After(n=>Cell(n)["VisibleArmyGuid"]=null,"MissingMarker");
            After(n=>n["Map"]!["ExploredHexTiles"]!.AsArray().Add(Cell(n).DeepClone()),"SecondTile");
            if(k%2==0)After(n=>Cell(n)["VisibleArmyGuid"]=0,"StationaryFlag");
            else{
                After(n=>n["Map"]!["ExploredHexTiles"]![1]!["VisibleArmyGuid"]=4000,"StaleFlag");
                Before(n=>n["Map"]!["ExploredHexTiles"]![1]!["VisibleArmyGuid"]=0,"BeforeNoFlag");
            }
            JsonNode Seat(JsonNode n)=>n["Seats"]![0]!;
            JsonNode Sim(JsonNode n)=>Seat(n)["Simulation"]!;
            JsonNode Town(JsonNode n)=>Sim(n)["Settlements"]![0]!;
            SimulationWitness End(Action<JsonNode> edit)=>ForestSample(ForestEdit(b.Snapshot,edit));
            void BadRaw(Action<JsonNode> edit,string key)=>Test(ForestTarget(w,a,End(edit),f.Facts).State!="Match",key);
            BadRaw(n=>n["Game"]="x","NativeGame");
            BadRaw(n=>n["Load"]="x","NativeLoad");
            BadRaw(n=>n["Utc"]="2025-01-01T00:00:07Z","AfterCapture");
            BadRaw(n=>n["BeganUtc"]="2025-01-01T00:00:03Z","NotAfterInput");
            BadRaw(n=>Sim(n)["Frame"]=15,"SimulationFrame");
            BadRaw(n=>Sim(n)["Armies"]![0]!["State"]="Idle","NativeNoWork");
            Test(ForestTarget(w,a,End(n=>Sim(n)["Armies"]![0]!["OwnerEmpireIndex"]=2),f.Facts) is
                {State:"Mismatch",Evidence:"ForestArmyOwnerConflict",ForestStartReadback:null},"NativeOtherOwner");
            Test(ForestTarget(w,a,End(n=>Sim(n)["Armies"]![0]!.AsObject().Remove("OwnerEmpireIndex")),f.Facts) is
                {State:"Unavailable",Evidence:"MissingForestArmyOwner",ForestStartReadback:null},"UnknownNativeOwner");
            Test(ForestTarget(w,ForestSample(ForestEdit(a.Snapshot,n=>Sim(n)["Armies"]![0]!["OwnerEmpireIndex"]=2)),b,f.Facts) is
                {State:"Mismatch",Evidence:"ForestArmyOwnerConflict",ForestStartReadback:null},"OtherOwnerBefore");
            BadRaw(n=>Sim(n)["Armies"]![0]!["Row"]=1,"NativeTile");
            BadRaw(n=>Sim(n)["Armies"]![0]!["Units"]![0]=7777,"NativeMember");
            BadRaw(n=>Sim(n)["Travel"]![0]!["Units"]![0]!["Movement"]=2,"TravelMP");
            BadRaw(n=>Sim(n)["Travel"]![0]!["Active"]=true,"ActiveTravel");
            BadRaw(n=>Sim(n)["Travel"]![0]!["Destination"]=1234,"TravelGoal");
            BadRaw(n=>Seat(n)["OwnArmies"]![0]!["Members"]![0]!["MovementRaw"]=2,"OuterMP");
            BadRaw(n=>Seat(n)["OwnArmies"]![0]!["State"]="Idle","OuterState");
            BadRaw(n=>Seat(n)["Terrain"]![0]![3]="Other","Ground");
            BadRaw(n=>Seat(n)["Terrain"]![0]![1]=12,"Region");
            BadRaw(n=>Seat(n)["Terrain"]![0]![2]=2,"Height");
            BadRaw(n=>Seat(n)["Terrain"]!.AsArray().Clear(),"NoTerrain");
            BadRaw(n=>Seat(n)["VisibleMask"]="AA==","Mask");
            BadRaw(n=>Seat(n)["ExploredMask"]=null,"Explored");
            BadRaw(n=>Sim(n)["TravelReadback"]=0,"TravelSchema");
            void NoReserve(SimulationWitness end,string key)=>Test(ForestTarget(w,a,end,f.Facts) is
                {State:"Match",ForestStartReadback.RegionReserve:null},key);
            NoReserve(End(n=>Town(n)["Land"]!["ReverseLinks"]=false),"ReverseLinks");
            NoReserve(End(n=>Town(n)["Land"]!["Territories"]!.AsArray().Clear()),"NoLand");
            NoReserve(End(n=>Town(n)["Construction"]!["Reserve"]=int.MaxValue),"Sentinel");
            NoReserve(End(n=>Town(n)["Construction"]!["Reserve"]=40000),"NoCredit40");
            NoReserve(End(n=>Town(n)["Id"]=4444),"DifferentCity");
            var townChanged=w with{After=ForestEdit(w.After,n=>n["Settlements"]![0]!["CurrentProductionStock"]=40)};
            var observed=ForestTarget(townChanged,a,End(n=>Town(n)["Construction"]!["Reserve"]=40000),f.Facts);
            Test(observed.ForestStartReadback is {RegionReserve.After:40,CompletionAndPayout:"NotEstablished"},"EvenSameAmountIsNotCredit");
        }
    }
}
