using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static (ActionWitness W,J Row,J Tool,SimulationWitness Pre,SimulationWitness Post) DirectDistrictExample()
    {
        const string item="Extension_Base_Industry",kind="buyout_available_construction";
        const string order="OrderBuyoutAvailableConstructionWithPopulation";
        object? nil=null;
        J Data(object obj)=>JsonSerializer.SerializeToElement(obj);
        var args=Data(new{cityId="736",mode="pop",available=true,item,x=49,y=25});
        var cmd=Data(new{settlementGuid="736",currency="Population",constructibleName=item,tileIndex="1949"});
        var tag=new{ActionId="test",OrderType=order,GameId="test-game",LoadId="test-load",Turn=19,ViewerEmpireIndex=2,
            SettlementGuid=736,ConstructionId=187,DefinitionName=item,TileIndex=1949,PopulationInvested=1,Completed=true,
            HasBeenBoughtOut=true,HasBeenBuyWith="Population",FailureFlags="None",MoneyPaidExact=nil,InfluencePaidExact=nil,
            OrderCurrencyType=nil,CompletionPopulationInvestedExact=nil,CompletionMoneyPaidExact=nil,Project=nil};
        const string lead="Native completion confirmed for Extension_Base_Industry in settlement 736 using Population. "+
            "Native payment 1 Population. Later cityId=736 F245 | Jobs assigned/slots Food 3/8, Industry 4/8, Money 3/8, Science 1/8 | "+
            "Head [0] Infrastructure_0 Flags=None Frozen=False PopulationPrice=1 PopulationAffordable=True.";
        const string detail="Own cityId=736 F242 -> F245 | Direct purchase #187 Extension_Base_Industry at (49,25) | "+
            "District 1344 Exploitation -> Extension_Base_Industry | Observed population 12 -> 11 | Queue order unchanged (8 items).";
        const string tail="- **[ERA STAR PROGRESS]**: Crops (Farmer) `22 -> 21/32` (need `+11` L0/3); "+
            "Works (Builder) `19 -> 20/26` (need `+6` L1/3) | EraStars=`3/7` (live anytime via `view_panel(tab=\"cultures\")`).";
        string note=lead+"\n"+detail+"\n"+tail;
        var primary=Data(new{ActionId="test",ActionType=kind,Succeeded=true,IsTimeout=false,OrderType=order,OrderResponse="Valid",
            PostOrderResponse="Valid",PostOrderResponseValue=1,FailureCode=nil,EngineFailureFlags=nil,OutcomeKind=1,
            ObservedBuyout=tag,VerificationMessage=note});
        var source=Data(new{Turn=19,EmpireIndex=2,Round=17,ActionId="test",ActionType=kind,OrderType=order,SubPhaseIndex=0,
            ToolCallId="test",ReceiptId="bound",Outcome="Applied",Parameters=cmd});
        string Seen(bool pre)=>pre?"2026-12-01T00:00:02Z":"2026-12-01T00:00:05Z";
        string body="SUCCESS: "+note;
        var tool=Data(new{ToolName="city_buyout",ToolCallId="test",ReceiptId="bound",ArgumentsJson=args.GetRawText(),Turn=19,EmpireIndex=2,
            Round=17,OrderRows=1,VerifiedActions=1,ProviderCallSequence=35,Succeeded=true,
            Delivery=new{Schema=1,InputFrame=242,ReturnedFrame=245,InputObservation=52,ReturnedObservation=53,
                InputCapturedAtUtc=Seen(true),ReturnedCapturedAtUtc=Seen(false),BodyChars=body.Length,BodySha256=Digest(body)}});
        J Read(bool initial){
            var m=new{GameId="test-game",LoadId="test-load",EmpireGuid=15,EmpireIndex=2,Turn=19,WorldWidth=76,WorldHeight=48,
                SandboxFrame=initial?242:245,CapturedAtUtc=Seen(initial),SeatObservationSequence=initial?52:53,WorldWrap=true,
                WorldSeed=nil,BridgeVersion="0.6.20",IsAlive=true};
            var button=new{FailureFlags="None",Frozen=false,PopulationAllowed=true,PopulationButtonVisible=true,PopulationAffordable=true,
                MoneyAllowed=false,InfluenceAllowed=false};
            var queue=Enumerable.Range(0,8).Select(i=>new{DefinitionName="Infrastructure_"+i,ConstructionId=200+i,QueueIndex=i,
                TargetTileIndex=-1,TargetColumn=-1,TargetRow=-1,BuyoutPopulationExact=1,Presentation=button}).ToArray();
            var place=new{Column=49,Row=25,TileIndex=1949,TerritoryIndex=41,Showable=nil,OverbuiltDistrictDefinitionName=nil};
            var offer=new{DefinitionName=item,IsPositionable=true,IsSharedParticipation=false,ProviderEmpireIndex=-1,PopulationInstantCost=0,Category="ExtensionDistrict",
                IsAvailable=true,FailureFlags="None",FullFailureFlags="None",PopulationInstantExact=0,CanBeBoughtOutWithPopulation=nil,
                BuyoutPopulationExact=initial?1:2,CanAffordPopulationBuyout=true,CanAffordOrderPopulationBuyout=true,
                ValidPlacementTilesTruncated=false,ValidPlacementTilesTotalCount=initial?1:0,
                ValidPlacementTiles=initial?new[]{place}:[]};
            var d=new{TileIndex=1949,Column=49,Row=25,DistrictGuid=1344,Status="None",DefinitionName=initial?"Exploitation":item,
                DistrictType=initial?"Exploitation":"Extension",ConstructibleType=initial?"ExploitationDistrict":"ExtensionDistrict",
                InactiveFlags="None",IsMainBorough=!initial,ExtractResource=initial?nil:false};
            var hex=new{TileIndex=1949,Column=49,Row=25,TerritoryIndex=41,VisibilityState="LiveVisible",
                DistrictName=initial?"":item,VisibleDistrictGuid=initial?nil:1344};
            var land=new{TerritoryIndex=41,IsOwnedByCity=true,SettlementStatus="City",SettlementGuid=736,SettlementCenterTileIndex=2023,OwnerEmpireIndex=2};
            var jobs=new[]{"Food","Industry","Money","Science"}.Select((n,i)=>new{WorkplaceType=n,AssignedPopulation=new[]{3,4,3,1}[i],MaxSlots=8}).ToArray();
            int count=initial?12:11;
            var city=new{SettlementGuid=736,Status="City",CityFlags="None",Column=47,Row=26,TileIndex=2023,Population=count,QueuedPopulation=0,
                Workplaces=jobs,UiInputs=new{AssignedPopulation=11},Districts=new[]{d},ConstructionQueue=queue,
                AvailableConstructions=new[]{offer},ObservedConstructionQueueLength=8,
                LiveMeasures=new{QueuedPopulation=0,InvestedPopulation=0,ExactYields=new{Population=count}}};
            var econ=new{MoneyStockRaw=19232,MoneyStockExact=19.232m,InfluenceStockRaw=84450,InfluenceStockExact=84.45m,FixedPointScale=1000};
            var era=new{CurrentEraIndex=2,EraStarsEarned=3,EraStarsRequired=7,EraStars=new[]{
                new{DefinitionName="Fame_EraStar_Farmer",Orientation="Farmer",LocalizedName="Crops",CurrentScoreExact=initial?22:21,
                    MaxLevel=3,UnlockedLevel=0,NextThresholdExact=32},
                new{DefinitionName="Fame_EraStar_Builder",Orientation="Builder",LocalizedName="Works",CurrentScoreExact=initial?19:20,
                    MaxLevel=3,UnlockedLevel=1,NextThresholdExact=26}}};
            return Data(new{Meta=m,Economy=econ,Settlements=new[]{city},UnavailableSections=Array.Empty<string>(),EraAndCulture=era,
                Map=new{HexTilesIncluded=true,ExploredHexTiles=new[]{hex},ExploredTerritories=new[]{land}}});
        }
        SimulationWitness Sample(bool pre){
            var items=Enumerable.Range(0,8).Select(i=>new{Definition="Infrastructure_"+i,Id=200+i,Placed=false,Column=-1,Row=-1});
            int count=pre?12000:11000,frame=pre?242:245;
            var ledger=new{Viewer=2,City=736,Population=count,Queued=0,Invested=0};
            var city=new{Id=736,Column=47,Row=26,Status="City",Output=new{Population=count},PopulationLedger=ledger,
                Construction=new{Count=8,Items=items}};
            var sim=Data(new{Seat=2,Frame=frame+1,EconomicReadback=1,PopulationReadback=1,
                Settlements=new[]{city},Balances=new{Money=19232,Influence=84450}});
            var sample=Data(new{Game="test-game",Load="test-load",Turn=19,Frame=frame,DetailSchema=3,One=1000,Tiles=76*48,
                Revision=pre?0:1,BeganUtc=pre?"2026-12-01T00:00:00Z":"2026-12-01T00:00:03Z",
                Utc=pre?"2026-12-01T00:00:01Z":"2026-12-01T00:00:04Z",Seats=new[]{new{Seat=2,Simulation=sim}}});
            return new(19,2,frame,76,48,1000,sim,Digest(sim.GetRawText()),sample);
        }
        return (new ActionWitness(19,2,0,17,245,kind,order,cmd,args,Read(true),Read(false),body,null){Primary=primary},
            source,tool,Sample(true),Sample(false));
    }
    internal static void AvailablePopulationDistrictControls(Action<bool,string> check, Func<J,Action<JsonNode>,J> edit)
    {
        var (w,row,tool,a,b)=DirectDistrictExample();
        var p=ReadAvailablePopulationDistrict(w);
        void Verify(string name,bool ok)=>check(ok,"DirectDistrict."+name);
        Verify("retained",p!=null);
        if(p==null)return;
        var fx=new Check("GameEffect",19,2,17,245,w.Kind+".DirectPopulationDistrict","Match","bound","bound");
        TargetAssessment Target(SimulationWitness pre,SimulationWitness post)=>PurchaseResult(w,pre,post,[fx]);
        Verify("ticketAndQueue",DistrictActionBound(w,row,tool,0,1)&&p is {Converted:true,Paid:1,Before:12,After:11,Key:"187",District:"1344",Tile:1949});
        Verify("bound",Target(a,b) is {State:"Match",Evidence:"NativeCensusQueueBalancesWithDirectExtensionReceipt"});
        Verify("full",AvailableDistrictDelivery(w,p,tool)=="Match");
        string Delivered(string text,bool mirror=true){
            var message=w with{Body=text,Primary=mirror?edit(w.Primary,x=>x["VerificationMessage"]=text.StartsWith("SUCCESS: ")?text[9..]:text):w.Primary};
            var current=edit(tool,x=>{x["Delivery"]!["BodyChars"]=text.Length;x["Delivery"]!["BodySha256"]=Digest(text);});
            return AvailableDistrictDelivery(message,p,current);
        }
        var lines=w.Body.Split('\n');string old=lines[0]+"\n"+lines[2];
        Verify("legacyPartial",Delivered(old)=="Partial");
        Verify("legacyCannotBorrow",Delivered(old,false)=="Mismatch");
        Verify("missingTail",Delivered(lines[0])=="Mismatch");
        Verify("bareDetail",Delivered(lines[1])=="Mismatch");
        Verify("missingSecondLine",Delivered(lines[0]+"\n\n"+lines[2])=="Mismatch");
        Verify("swappedSuffix",Delivered(old+"\n"+lines[1])=="Mismatch");
        Verify("crlf",Delivered(w.Body.Replace("\n","\r\n"))=="Match");
        Verify("unknownSuffix",Delivered(w.Body+"\nother")!="Match");
        Verify("noBlankTail",Delivered(w.Body+"\n")!="Match");
        Verify("noDuplicate",Delivered(w.Body+"\n"+lines[1])=="Mismatch");
        Verify("unbound",AvailableDistrictDelivery(w with{Body=w.Body+"Z"},p,tool)=="UnboundBody");
        Verify("pending",AvailableDistrictDelivery(w with{Delivery="Pending"},p,tool)=="Pending");
        Verify("noTargetBorrow",AvailableDistrictDelivery(w with{Delivery="UnboundAssistant"},p,tool)=="UnboundAssistant");
        int ni=0;
        foreach(var fragment in new[]{"Native payment 1","Native completion confirmed","using Population","Later cityId=736",
            "Food 3/8","Head [0]","PopulationPrice=1","PopulationAffordable=True","F242","F245","Direct purchase #187",
            "Extension_Base_Industry","(49,25)","District 1344","Exploitation ->","12 -> 11","Queue order unchanged",
            "8 items","ERA STAR PROGRESS","Builder","22 -> 21","19 -> 20","/26","L0/3","EraStars="}){
            Verify("Text"+ ++ni,Delivered(w.Body.Replace(fragment,"different"))=="Mismatch");
        }
        foreach(var field in new[]{"InputFrame","ReturnedFrame","InputObservation","ReturnedObservation","InputCapturedAtUtc","ReturnedCapturedAtUtc",
            "BodyChars","BodySha256","Schema"})Verify("Proof"+field,AvailableDistrictDelivery(w,p,
            edit(tool,q=>q["Delivery"]![field]=null))=="UnboundBody");
        foreach(var field in new[]{"ActionId","Turn","EmpireIndex","OrderType","ActionType","Outcome","ToolCallId","ReceiptId","SubPhaseIndex","Parameters"}){
            Verify("Binding"+field,!DistrictActionBound(w,edit(row,q=>q[field]=null),tool,0,1));
        }
        foreach(var field in new[]{"ArgumentsJson","VerifiedActions","ToolName","Succeeded","ProviderCallSequence","EmpireIndex","OrderRows"})
            Verify("Tool"+field,!DistrictActionBound(w,row,edit(tool,q=>q[field]=null),0,1));
        Verify("batch",!DistrictActionBound(w,row,tool,0,2));
        Verify("missingEffect",AvailablePopulationDistrictTarget(w,a,b,[]).State=="Unavailable");
        Verify("ambiguousEffect",AvailablePopulationDistrictTarget(w,a,b,[fx,fx]).State=="Unavailable");
        Verify("foreignEffect",AvailablePopulationDistrictTarget(w,a,b,[fx with{Seat=1}]).State=="Unavailable");
        Verify("otherAction",AvailablePopulationDistrictTarget(w,a,b,[fx with{Frame=246}]).State=="Unavailable");
        Verify("noCashProof",CashEvidence(w,w.Primary)==null);
        Verify("notQueued",ReadPeopleExtension(w)==null&&!PaidWithPeople(w));
        Verify("otherKind",!IsAvailablePopulationDistrict(w with{Kind="buyout_construction"}));
        Verify("otherOrder",!IsAvailablePopulationDistrict(w with{Order="OrderBuyoutConstructionWithPopulationAt"}));
        Verify("otherSeat",ReadAvailablePopulationDistrict(w with{Seat=1})==null);
        Verify("wrongClock",ReadAvailablePopulationDistrict(w with{Frame=246})==null);
        void Reject(string tag,ActionWitness wrong)=>Verify(tag,ReadAvailablePopulationDistrict(wrong)==null);
        foreach(var field in new[]{"GameId","LoadId","ActionId","OrderType","SettlementGuid","DefinitionName","ConstructionId","ViewerEmpireIndex",
            "TileIndex","Turn","PopulationInvested","FailureFlags","Completed","HasBeenBoughtOut","HasBeenBuyWith"})
            Reject("Receipt"+field,w with{Primary=edit(w.Primary,q=>q["ObservedBuyout"]![field]=null)});
        foreach(var field in new[]{"MoneyPaidExact","InfluencePaidExact","CompletionMoneyPaidExact","CompletionPopulationInvestedExact","OrderCurrencyType","Project"})
            Reject("NoMixed"+field,w with{Primary=edit(w.Primary,q=>q["ObservedBuyout"]![field]=0)});
        foreach(var field in new[]{"ActionType","OrderType","Succeeded","PostOrderResponseValue","OrderResponse","PostOrderResponse","OutcomeKind","IsTimeout"})
            Reject("Order"+field,w with{Primary=edit(w.Primary,q=>q[field]=null)});
        foreach(var field in new[]{"available","item","mode","x","y","cityId"})Reject("Argument"+field,
            w with{Args=edit(w.Args,q=>q[field]=null)});
        foreach(var field in new[]{"tileIndex","constructibleName","currency","settlementGuid"})Reject("Parameter"+field,
            w with{Parameters=edit(w.Parameters,q=>q[field]=null)});
        Reject("indexInAvailable",w with{Args=edit(w.Args,q=>q["index"]=0)});
        Reject("mixedPayment",w with{Parameters=edit(w.Parameters,q=>q["currency"]="Influence")});
        Reject("swappedCoords",w with{Args=edit(w.Args,q=>{q["x"]=25;q["y"]=49;})});
        Reject("otherSettlement",w with{Args=edit(w.Args,q=>q["cityId"]="737")});
        Reject("wrongBuyId",w with{Primary=edit(w.Primary,q=>q["ObservedBuyout"]!["ConstructionId"]=201)});
        Reject("otherCharge",w with{Primary=edit(w.Primary,q=>q["ObservedBuyout"]!["PopulationInvested"]=2)});
        Reject("timeout",w with{Primary=edit(w.Primary,q=>q["IsTimeout"]=true)});
        Reject("postError",w with{Primary=edit(w.Primary,q=>q["EngineFailureFlags"]=new JsonArray("Invalid"))});
        JsonNode Town(JsonNode q)=>q["Settlements"]![0]!;
        JsonNode District(JsonNode q)=>Town(q)["Districts"]![0]!;
        JsonNode Hex(JsonNode q)=>q["Map"]!["ExploredHexTiles"]![0]!;
        JsonNode Region(JsonNode q)=>q["Map"]!["ExploredTerritories"]![0]!;
        JsonNode Offer(JsonNode q)=>Town(q)["AvailableConstructions"]![0]!;
        JsonNode Place(JsonNode q)=>Offer(q)["ValidPlacementTiles"]![0]!;
        void Earlier(string name,Action<JsonNode> change)=>Reject(name,w with{Before=edit(w.Before,change)});
        void Later(string name,Action<JsonNode> change)=>Reject(name,w with{After=edit(w.After,change)});
        Earlier("capturedName",q=>Town(q)["CityFlags"]="Captured");
        Later("capturedBits",q=>Town(q)["CityFlags"]="2");
        Earlier("districtPermission",q=>Region(q)["IsOwnedByCity"]=false);
        Later("settlementControl",q=>Region(q)["SettlementStatus"]="Camp");
        Earlier("missingControl",q=>Region(q)["IsOwnedByCity"]=null);
        Later("townCoordinate",q=>Town(q)["Column"]=51);
        Later("sameCell",q=>q["Settlements"]!.AsArray().Add(new JsonObject{
            ["SettlementGuid"]=737,["Column"]=49,["Row"]=25,["TileIndex"]=1949,["Districts"]=new JsonArray()}));
        Later("centerConflict",q=>q["Settlements"]!.AsArray().Add(new JsonObject{
            ["SettlementGuid"]=737,["Column"]=47,["Row"]=26,["TileIndex"]=2023,["Districts"]=new JsonArray()}));
        Earlier("oldAlias",q=>Town(q)["Districts"]!.AsArray().Add(new JsonObject{
            ["DistrictGuid"]=1477,["Column"]=49,["Row"]=25,["TileIndex"]=2022}));
        Later("currentAlias",q=>Town(q)["Districts"]!.AsArray().Add(new JsonObject{
            ["DistrictGuid"]=1334,["Column"]=49,["Row"]=25,["TileIndex"]=2025}));
        Earlier("initialStatus",q=>District(q)["Status"]="Disabled");
        Later("districtStatus",q=>District(q)["Status"]="Disabled");
        Earlier("otherCenter",q=>District(q)["IsMainBorough"]=true);
        Earlier("paymentProjection",q=>Offer(q)["PopulationInstantCost"]=1);
        Earlier("missingPayment",q=>Offer(q)["PopulationInstantCost"]=null);
        Earlier("paymentAdditional",q=>Offer(q)["PopulationInstantExact"]=1);
        Earlier("sharedOffer",q=>Offer(q)["IsSharedParticipation"]=true);
        Earlier("foreignProvider",q=>Offer(q)["ProviderEmpireIndex"]=3);
        Earlier("hiddenChoice",q=>Place(q)["Showable"]=false);
        Earlier("caseAmbiguity",q=>{var alt=Offer(q).DeepClone();alt["DefinitionName"]="extension_base_industry";Town(q)["AvailableConstructions"]!.AsArray().Add(alt);});
        Later("badQueueGeometry",q=>Town(q)["ConstructionQueue"]![3]!["TargetColumn"]=0);
        Later("nonMatchingQueueCategory",q=>Town(q)["ConstructionQueue"]![3]!["Category"]="ExtensionDistrict");
        Verify("priorOwnerNotController",ReadAvailablePopulationDistrict(w with{
            Before=edit(w.Before,q=>Town(q)["OriginalEmpireIndex"]=1),After=edit(w.After,q=>Town(q)["OriginalEmpireIndex"]=1)})!=null);
        Earlier("visibleZero",q=>Hex(q)["VisibleDistrictGuid"]=0);
        Earlier("missingVisible",q=>Hex(q).AsObject().Remove("VisibleDistrictGuid"));
        Earlier("missingName",q=>Hex(q).AsObject().Remove("DistrictName"));
        Earlier("otherExploitation",q=>District(q)["DefinitionName"]="Extension_Else");
        Earlier("noOldRow",q=>Town(q)["Districts"]=new JsonArray());
        Earlier("pendingOrder",q=>Town(q)["ConstructionQueue"]![0]!["ConstructionId"]=187);
        Earlier("newQueue",q=>Town(q)["ConstructionQueue"]![7]!["ConstructionId"]=218);
        Earlier("incompletePlacement",q=>Offer(q)["ValidPlacementTilesTruncated"]=true);
        Earlier("wrongCost",q=>Offer(q)["BuyoutPopulationExact"]=2);
        Earlier("wrongKind",q=>Offer(q)["Category"]="SettlementImprovement");
        Earlier("genericPlacement",q=>Offer(q)["IsPositionable"]=false);
        Earlier("noAfford",q=>Offer(q)["CanAffordPopulationBuyout"]=false);
        Earlier("wrongArea",q=>Place(q)["TerritoryIndex"]=42);
        Earlier("otherSite",q=>Place(q)["Column"]=50);
        Earlier("overbuild",q=>Place(q)["OverbuiltDistrictDefinitionName"]="Other");
        Earlier("duplicateSite",q=>{Offer(q)["ValidPlacementTilesTotalCount"]=2;Offer(q)["ValidPlacementTiles"]!.AsArray().Add(Place(q).DeepClone());});
        Earlier("duplicateItem",q=>Town(q)["AvailableConstructions"]!.AsArray().Add(Offer(q).DeepClone()));
        Later("extraction",q=>District(q)["ExtractResource"]=true);
        Later("changedGuid",q=>{District(q)["DistrictGuid"]=1345;Hex(q)["VisibleDistrictGuid"]=1345;});
        Later("staleGuid",q=>Hex(q)["VisibleDistrictGuid"]=1345);
        Later("postNull",q=>Hex(q)["VisibleDistrictGuid"]=null);
        Later("crossLoad",q=>q["Meta"]!["LoadId"]="other");
        Later("wrongObservation",q=>q["Meta"]!["SeatObservationSequence"]=52);
        Later("missingDistrict",q=>Town(q)["Districts"]=new JsonArray());
        Later("unrelatedGrowth",q=>Town(q)["LiveMeasures"]!["ExactYields"]!["Population"]=12);
        Later("extraPayment",q=>{q["Economy"]!["MoneyStockRaw"]=19231;q["Economy"]!["MoneyStockExact"]=19.231m;});
        foreach(bool pre in new[]{true,false}){
            void Both(string key,Action<JsonNode> change){if(pre)Earlier("Before"+key,change);else Later("After"+key,change);}
            Both("Fog",q=>Hex(q)["VisibilityState"]="ExploredFogged");
            Both("Detected",q=>Hex(q)["VisibilityState"]="Detected");
            Both("coords",q=>Hex(q)["Row"]=49);
            Both("owner",q=>Region(q)["OwnerEmpireIndex"]=3);
            Both("town",q=>Region(q)["SettlementGuid"]=737);
            Both("center",q=>Region(q)["SettlementCenterTileIndex"]=2024);
            Both("duplicateHex",q=>q["Map"]!["ExploredHexTiles"]!.AsArray().Add(Hex(q).DeepClone()));
            Both("duplicateDistrict",q=>Town(q)["Districts"]!.AsArray().Add(District(q).DeepClone()));
            Both("queued",q=>Town(q)["LiveMeasures"]!["QueuedPopulation"]=1);
            Both("invested",q=>Town(q)["LiveMeasures"]!["InvestedPopulation"]=1);
            Both("scope",q=>q["Meta"]!["EmpireIndex"]=1);
            Both("shape",q=>q["Meta"]!["WorldWidth"]=75);
            Both("noMap",q=>q["Map"]!["HexTilesIncluded"]=false);
            Both("extraCity",q=>q["Settlements"]!.AsArray().Add(Town(q).DeepClone()));
        }
        Verify("nonTargetDistrict",ReadAvailablePopulationDistrict(w with{After=edit(w.After,q=>Town(q)["Districts"]!.AsArray().Add(
            new JsonObject{["DistrictGuid"]=999,["TileIndex"]=1800,["Column"]=52,["Row"]=23}))})!=null);
        Verify("postQuoteNotCharge",ReadAvailablePopulationDistrict(w with{After=edit(w.After,q=>Offer(q)["BuyoutPopulationExact"]=3)})!=null);
        SimulationWitness Changed(SimulationWitness s,Action<JsonNode> mut){
            var sim=edit(s.Actual,mut);
            var snap=edit(s.Snapshot,x=>x["Seats"]![0]!["Simulation"]=JsonNode.Parse(sim.GetRawText()));
            return s with{Actual=sim,Snapshot=snap,NativeSha256=Digest(sim.GetRawText())};
        }
        Verify("nativeCrossSeat",Target(a,b with{Viewer=1}).State=="Unavailable");
        Verify("nativeBackwards",Target(a,b with{Frame=a.Frame}).State=="Unavailable");
        Verify("wrongNativeHash",Target(a,b with{NativeSha256=Digest("wrong")}).State=="Unavailable");
        Verify("wrongRevisionHash",Target(a,b with{Actual=a.Actual}).State=="Unavailable");
        Verify("oldReused",Target(a,a).State=="Unavailable");
        Verify("scopeMismatch",Target(a,b with{Snapshot=edit(b.Snapshot,q=>q["Load"]="other")}).State=="Unavailable");
        Verify("clockSkew",Target(a,b with{Snapshot=edit(b.Snapshot,q=>q["Utc"]="2026-12-01T00:00:06Z")}).State=="Unavailable");
        Verify("preSample",Target(a,b with{Snapshot=edit(b.Snapshot,q=>q["BeganUtc"]="2026-12-01T00:00:01Z")}).State=="Unavailable");
        Verify("queueId",Target(a,Changed(b,q=>Town(q)["Construction"]!["Items"]![1]!["Id"]=6)).State!="Match");
        Verify("queueSite",Target(a,Changed(b,q=>Town(q)["Construction"]!["Items"]![1]!["Placed"]=true)).State!="Match");
        Verify("queueCount",Target(a,Changed(b,q=>Town(q)["Construction"]!["Count"]=7)).State!="Match");
        Verify("inputCash",Target(Changed(a,q=>q["Balances"]!["Money"]=12000),b).State!="Match");
        Verify("missingChannel",Target(a,Changed(b,q=>q["PopulationReadback"]=0)).State=="Unavailable");
        Verify("missingEconomy",Target(a,Changed(b,q=>q["EconomicReadback"]=0)).State=="Unavailable");
        Verify("nativeReserve",Target(a,Changed(b,q=>Town(q)["PopulationLedger"]!["Queued"]=1000)).State!="Match");
        Verify("nativeOccupied",Target(a,Changed(b,q=>Town(q)["PopulationLedger"]!["Invested"]=1000)).State!="Match");
        Verify("nativeCensus",Target(a,Changed(b,q=>{Town(q)["PopulationLedger"]!["Population"]=12000;Town(q)["Output"]!["Population"]=12000;})).State!="Match");
        Verify("nativeSentinel",Target(a,Changed(b,q=>Town(q)["PopulationLedger"]!["Population"]=int.MinValue)).State!="Match");
        Verify("scale",Target(a,b with{Scale=1}).State!="Match");
        Verify("corruptStar",AvailableDistrictDelivery(w with{After=edit(w.After,q=>q["EraAndCulture"]!["EraStars"]![0]!["NextThresholdExact"]=33)},p,tool)!="Match");
        Verify("duplicateStar",AvailableDistrictDelivery(w with{After=edit(w.After,q=>q["EraAndCulture"]!["EraStars"]![1]!["DefinitionName"]="Fame_EraStar_Farmer")},p,tool)!="Match");
        Verify("unknownThreshold",AvailableDistrictDelivery(w with{After=edit(w.After,q=>q["EraAndCulture"]!["EraStars"]![1]!["CurrentScoreExact"]=null)},p,tool)!="Match");
    }
}
