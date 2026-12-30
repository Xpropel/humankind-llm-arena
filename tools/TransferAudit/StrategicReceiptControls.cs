using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void StrategicReceiptControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit){
        static J Data(object o)=>JsonSerializer.SerializeToElement(o);
        void C(bool test,string id)=>check(test,"StrategicReceipt."+id);
        const int seat=2,seller=0,turn=35;
        const string action="trade_resource",order="OrderSetTradeResourceAccessCount";
        foreach(bool second in new[]{false,true}){
            string label=second?"High.":"Low.";
            int old=second?17:14,delta=4,other=second?0:1;
            int target=old+delta,call=second?185:121,rnd=second?22:2,frame=second?1337:840;
            string code=second?"Resource02":"Resource01",name=second?"Strategic02":"Strategic01";
            decimal price=second?17.5m:12.5m,initial=second?86.042m:171.548m,paid=delta*price,final=initial-paid;
            decimal total=second?75.331m:131.548m,net=second?40.602m:66.145m,upkeep=53.224m;
            DateTimeOffset Clock(bool post)=>DateTimeOffset.UnixEpoch.AddHours(post?2:1);
            J View(bool post){
                int purchased=post?target:old,f=post?frame:frame-3;
                decimal money=post?final:initial,science=second?(post?775.32m:770.532m):(post?842.336m:837.32m);
                int from=purchased+other,own=from+6;
                var offer=new{ResourceType=code,ResourceName=name,IsStrategic=true,AvailableCount=target,
                    PurchasedCount=purchased,AffordableCount=target-purchased,SharedCount=0,IsSharedExchange=false,ReceivedCount=(int?)null,
                    NativeDeliveredAccessCount=purchased,ExchangeRoadStatus="Active",MoneyCost=price,MoneyCostExact=price,
                    IncreaseTradeFailures=post?"InvalidAmountSelected":"None",DecreaseTradeFailures="None",FrozenAccesses=Array.Empty<int>(),
                    ValidAccesses=new[]{new{Value=purchased,ShortSupply=0,LeechedResources=0}}};
                var external=new{IsLuxuryTradeAllowed=true,IsStrategicTradeAllowed=true,TradeFailureFlags="None",StrategicCatalogVisible=true,
                    LuxuryCatalogVisible=true,HasSharedResourcesDescriptor=false,CurrentUpkeep=upkeep,CurrentUpkeepExact=upkeep,
                    BaseUpkeepExact=54,UpkeepPreviewExact=54,RoadStatus="Active",Offers=new[]{offer}};
                object Route(int source,int n)=>new{OriginEmpireIndex=source,DestinationEmpireIndex=seat,ResourceType=code,ResourceName=name,
                    IsSharedResource=false,IsPathIntercepted=false,IsLeeched=false,IsShortSupplied=false,TradeRoadStatus="Active",
                    SetupCostExact=price,TradedAccessCount=n,DeliveredAccessCount=n,PartnerLinkUpkeepExact=upkeep};
                var access=new{ViewerEmpireIndex=seat,PartnerEmpireIndex=seller};
                object City(int index){
                    int cost=65+20*index;
                    var row=new{QueueIndex=0,ConstructionId=410+index,DefinitionName="Infrastructure_A"+index,
                        Category="SettlementImprovement",TargetColumn=-1,TargetRow=-1,TargetTileIndex=-1,
                        FailureFlags="None",BuyoutMoneyExact=cost,BuyoutMoneyCost=cost,
                        Presentation=new{Frozen=false,MoneyAllowed=true,FailureFlags="None",MoneyAffordable=money>=cost}};
                    object Frozen(int i)=>new{QueueIndex=i,ConstructionId=461+i,DefinitionName="Extension_Synthetic"+i,
                        Category="ExtensionDistrict",TargetColumn=2+i,TargetRow=2,TargetTileIndex=154+i,
                        FailureFlags="ConstructionInsideBattle",BuyoutMoneyExact=30,BuyoutMoneyCost=30,
                        Presentation=new{Frozen=true,MoneyAllowed=true,FailureFlags="ConstructionInsideBattle",MoneyAffordable=money>=30}};
                    var queue=index==3&&!second?Array.Empty<object>():second&&index==1?
                        Enumerable.Range(0,5).Select(Frozen).ToArray():new object[]{row};
                    return new{SettlementGuid=1200+index,Name=new[]{"Alpha","Beta","Gamma","Delta"}[index],
                        Status="City",TileIndex=220+index,OwnerEmpireIndex=seat,IsAbleToProduce=true,
                        LiveMeasures=new{ExactYields=new{Population=6,Industry=post?31.5m:30.25m,StabilityTarget=80},
                            Growth=new{Net=22.4m}},ObservedConstructionQueueLength=queue.Length,ConstructionQueue=queue};
                }
                return Data(new{Meta=new{GameId="world",LoadId="session",EmpireIndex=seat,EmpireGuid=123,Turn=turn,IsAlive=true,
                    NumberOfMajorEmpires=4,SeatObservationSequence=post?41:40,SandboxFrame=f,WorldWidth=76,WorldHeight=43,WorldWrap=true,
                    CapturedAtUtc=Clock(post),BridgeVersion="0.6.20",KnownFameStandings=new[]{new{EmpireIndex=seller}}},
                    UnavailableSections=Array.Empty<string>(),Settlements=Enumerable.Range(0,4).Select(City).ToArray(),
                    Diplomacy=new{MajorRelations=new[]{new{OtherEmpireIndex=seller,DiplomaticState="Peace",OtherIsAlive=true,IsFullyKnown=true,
                        ViewerAccess=access,Conflict=access,ExternalTrade=external}},
                        TradeNetwork=new{ViewerEmpireIndex=seat,ActiveTradeRoutes=other>0?new[]{Route(seller,purchased),Route(1,other)}:[Route(seller,purchased)]}},
                    Economy=new{FixedPointScale=1000,MoneyStockExact=money,MoneyStock=money,MoneyStockRaw=(int)(money*1000),
                        MoneyNet=net,MoneyNetExact=net,TradeUpkeep=total,TradeUpkeepExact=total,ResearchNet=science,ResearchNetExact=science,
                        MoneyBreakdown=new[]{new{Label="Economy",GainExact=net}},
                        Resources=new[]{new{MapResourceName=code,Name=name,IsStrategic=true,IsDiscovered=true,HasAppeared=true,IsResourceUnlocked=true,
                            HaveGodAccess=false,TotalAccessCount=own,TotalAccessCountExact=own,Receipt=new{Foreign=from}}}}});
            }
            var a=View(false);var b=View(true);var link=Peer(a,seat,seller).P("ExternalTrade");
            string stamp=ImportAnnouncement(seller,link,link.List("Offers").Single(),target);
            var p=Data(new{otherEmpireIndex="0",resourceType=code,count=target.ToString(CultureInfo.InvariantCulture),quote=stamp});
            var arg=Data(new{empireId=seller,count=target,op="buy",resource=code});
            J Ticket(string body)=>Data(new{ActionType=action,ActionId="order",OrderType=order,Succeeded=true,
                OutcomeKind=1,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
                FailureCode=(string?)null,EngineFailureFlags=Array.Empty<string>(),VerificationMessage=body[9..]});
            var cmd=new ActionWitness(turn,seat,1,rnd,frame,action,order,p,arg,a,b,"",null){Primary=Ticket("SUCCESS: "),ExactReceiver=call+4};
            var inc=ReadIncrease(cmd);
            C(inc!=null,label+"Bound");
            string head=IncreaseLine(inc!,true);
            C(head.Contains("Added 4 @ "+Number(price)+" Money each. Total quote "+Number(paid)+" Money."),label+"PriceDelta");
            var body=EconomicUpdateLines(cmd,[head,"- **Updated this turn** Money="+Number(final),FoodForecast(cmd,final)!],net,net,true)!;
            var w=cmd with{Body=body,Primary=Ticket(head)};
            J Tool(string text)=>Data(new{ToolCallId="order",ToolName="trade_buy",ArgumentsJson=arg.GetRawText(),VerifiedActions=1,PendingVerification=false,
                IsEndTurnGate=false,Succeeded=true,OrderRows=1,ReceiptId="receipt",ErrorCode="",ProviderCallSequence=call,SubPhaseIndex=1,Round=rnd,
                Turn=turn,EmpireIndex=seat,Delivery=new{Schema=1,InputFrame=frame-3,InputObservation=40,InputCapturedAtUtc=Clock(false),
                    ReturnedFrame=frame,ReturnedObservation=41,ReturnedCapturedAtUtc=Clock(true),BodyChars=text.Length,BodySha256=Digest(text)}});
            var tool=Tool(body);
            C(StrategicLines(w,inc!,true)==null && !FullStrategicReport(w,tool,inc!,head),label+"LegacyMismatch");
            C(StableTradeCities(w) && body.Split('\n').Length==5,label+"EconomicLines");
            void Expect(string key,ActionWitness row,J sent,bool valid){
                var trial=new Trial(new TransitControl([],[sent]));
                trial.CheckIncrease(row,sent);
                C(trial.checks.Any(c=>c.Stage=="FeedbackFacts" && c.Key=="StrategicQuantitiesCashAndQuote" && c.Status=="Match")==valid,
                    label+key);
            }
            Expect("Exact",w,tool,true);
            C(ShortStrategicNotice(w,tool,inc!),label+"Standalone");
            Expect("Unbound",w with{ExactReceiver=0},tool,false);
            Expect("Old",w with{ExactReceiver=call},tool,false);
            Expect("NoMessage",w with{Delivery="LastBatch"},tool,false);
            Expect("MissingTicket",w with{Primary=Ticket("SUCCESS: other")},tool,false);
            Expect("OtherTarget",w with{Args=edit(arg,n=>n["count"]=old+1)},tool,false);
            Expect("OtherQuote",w with{Parameters=edit(p,n=>n["quote"]=Digest("other"))},tool,false);
            Expect("OtherMessage",w,edit(tool,n=>n["Delivery"]!["BodySha256"]=Digest("other")),false);
            Expect("OtherClock",w,edit(tool,n=>n["Delivery"]!["InputObservation"]=39),false);
            Expect("OtherTool",w,edit(tool,n=>n["ToolCallId"]="another"),false);
            Expect("OtherSeat",w,edit(tool,n=>n["EmpireIndex"]=1),false);
            Expect("OtherPhase",w,edit(tool,n=>n["SubPhaseIndex"]=3),false);
            Expect("AnotherOrder",w,edit(tool,n=>n["OrderRows"]=2),false);
            Expect("Pending",w,edit(tool,n=>n["PendingVerification"]=true),false);
            Expect("Panel",w,edit(tool,n=>n["Delivery"]!["OrderText"]=new JsonObject()),false);
            int j=0;
            foreach(string line in new[]{head.Replace("Empire #0","Empire #1"),head.Replace(code,"Resource00"),
                head.Replace("Added 4","Added 5"),head.Replace("each.","per turn."),head.Replace("Total quote ","Total quote 1"),
                head.Replace("Treasury=","Treasury=1"),head.Replace("MoneyNet=","MoneyNet=-"),
                head.Replace("PartnerLinkUpkeep(E0)","PartnerLinkUpkeep(E1)"),head.Replace("Received from this seller=","Received from this seller=0"),
                head.Replace("Bought=","Bought=2"),head.Replace("Own total access","Foreign access"),
                head.Replace("Target count includes prior licenses","Target count excludes prior licenses")}){
                string rebound=body.Replace(head,line);
                Expect("Rebound"+ ++j,w with{Body=rebound,Primary=Ticket(line)},Tool(rebound),false);
            }
            foreach(string changed in new[]{body+"\n",body+"\nSUCCESS: another",body.Replace("SciNet","MoneyNet"),
                body.Replace("Ind ","Other "),body.Replace("Money=","Money=1"),body.Replace("F"+frame,"F999"),
                body.Replace("cityId=1200","cityId=1201"),body.Replace("constructionId=410","constructionId=411"),
                body.Replace("cost 65","cost 64"),body.Replace("Alpha","Omega"),body.Replace(second?"770.532":"837.32","301.77"),
                string.Join("\n",body.Split('\n').Take(4)),string.Join("\n",body.Split('\n').Where((_,k)=>k!=2))})
                Expect("Appendix"+ ++j,w with{Body=changed},Tool(changed),false);
            static JsonNode EndRow(JsonNode v)=>v["Settlements"]![0]!["ConstructionQueue"]![0]!;
            static JsonNode Offer(JsonNode v)=>v["Diplomacy"]!["MajorRelations"]![0]!["ExternalTrade"]!["Offers"]![0]!;
            foreach(var alter in new Action<JsonNode>[]{
                n=>n["Meta"]!["LoadId"]="changed",n=>n["Meta"]!["EmpireIndex"]=1,
                n=>n["Meta"]!["SeatObservationSequence"]=40,n=>n["Meta"]!["CapturedAtUtc"]=Clock(false),
                n=>n["UnavailableSections"]!.AsArray().Add("Economy"),
                n=>n["Economy"]!["ResearchNet"]=1,n=>n["Economy"]!.AsObject().Remove("ResearchNetExact"),
                n=>n["Economy"]!["MoneyStockRaw"]=0,n=>n["Economy"]!["MoneyStockExact"]=0,
                n=>n["Economy"]!["Resources"]![0]!["Receipt"]!["Foreign"]=0,n=>n["Economy"]!["Resources"]![0]!["TotalAccessCountExact"]=0,
                n=>n["Settlements"]![0]!["SettlementGuid"]=1201,n=>n["Settlements"]![0]!["OwnerEmpireIndex"]=1,
                n=>n["Settlements"]![0]!["TileIndex"]=33,n=>n["Settlements"]![0]!["Name"]="Other",
                n=>n["Settlements"]![0]!["LiveMeasures"]!["Growth"]!.AsObject().Remove("Net"),
                n=>n["Settlements"]![3]!.AsObject().Remove("ConstructionQueue"),
                n=>n["Settlements"]![3]!["ObservedConstructionQueueLength"]=second?2:1,
                n=>EndRow(n)["ConstructionId"]=3,n=>EndRow(n)["QueueIndex"]=1,
                n=>EndRow(n)["BuyoutMoneyExact"]=99,n=>EndRow(n)["BuyoutMoneyCost"]=33,
                n=>EndRow(n)["Presentation"]!["MoneyAffordable"]=final<65,
                n=>EndRow(n)["Presentation"]!["Frozen"]=true,
                n=>Offer(n)["NativeDeliveredAccessCount"]=3,n=>Offer(n)["MoneyCostExact"]=42,
                n=>Offer(n)["ValidAccesses"]![0]!["ShortSupply"]=1,
                n=>n["Diplomacy"]!["TradeNetwork"]!["ActiveTradeRoutes"]![0]!["OriginEmpireIndex"]=1})
                Expect("View"+ ++j,w with{After=edit(b,alter)},tool,false);
            if(second){
                static JsonNode Blocked(JsonNode v)=>v["Settlements"]![1]!["ConstructionQueue"]![0]!;
                foreach(var mutate in new Action<JsonNode>[]{
                    n=>Blocked(n)["Presentation"]!["Frozen"]=false,n=>Blocked(n)["Presentation"]!["MoneyAllowed"]=false,
                    n=>Blocked(n)["Presentation"]!["FailureFlags"]="Other",n=>Blocked(n)["FailureFlags"]="None",
                    n=>Blocked(n)["Presentation"]!.AsObject().Remove("MoneyAffordable"),
                    n=>Blocked(n)["BuyoutMoneyExact"]=31,n=>Blocked(n)["BuyoutMoneyCost"]=31,
                    n=>Blocked(n)["ConstructionId"]=630,n=>Blocked(n)["DefinitionName"]="Extension_Other",
                    n=>Blocked(n)["Category"]="SettlementImprovement",
                    n=>n["Settlements"]![1]!["ObservedConstructionQueueLength"]=3}){
                    Expect("FrozenStart"+ ++j,w with{Before=edit(a,mutate)},tool,false);
                    Expect("FrozenEnd"+ ++j,w with{After=edit(b,mutate)},tool,false);
                }
                Expect("CachedAffordability",w with{After=edit(b,n=>Blocked(n)["Presentation"]!["MoneyAffordable"]=true)},tool,false);
            }
            SimulationWitness Native(bool post){
                int f=post?frame:frame-3,n=post?target:old;
                var data=Data(new{Seat=seat,Frame=f+1,BuyerReadback=1,MaintenanceReadback=1,EconomicReadback=1,
                    Balances=new{Money=(int)((post?final:initial)*1000),EconomyRate=(int)(net*1000),ResearchRate=second?(post?775320:770532):(post?842336:837320)},
                    BuyerLedger=new[]{new{Seller=seller,Buyer=seat,BaseMaintenance=54000,Maintenance=54000,
                        DiversifiedMaintenance=(int)(upkeep*1000),Items=new[]{
                            new{Code=code,Name=name,Licensed=n*1000,Delivered=n*1000,Own=(n+6+other)*1000}}}}});
                var sample=Data(new{Game="world",Load="session",Turn=turn,Frame=f,One=1000,Tiles=76*43,DetailSchema=3,
                    BeganUtc=Clock(post).AddMilliseconds(-2),Utc=Clock(post).AddMilliseconds(-1),
                    Seats=new[]{new{Seat=seat,Simulation=data}}});
                return new(turn,seat,f,76,43,1000,data,Digest(data.GetRawText()),sample);
            }
            var first=Native(false);var last=Native(true);
            var independent=IncreaseTarget(w,first,last);
            C(independent is {State:"Match",Evidence:"MoreStrategicLicensesDeliveryAndCash"},label+"NativeIndependent");
            C(IncreaseTarget(w with{Body="",Delivery="NoFollowingRequest"},first,last)==independent,label+"NoBackfill");
            C(IncreaseTarget(w,first,last with{Frame=frame+1}).State!="Match",label+"OtherFrame");
            C(IncreaseTarget(w,first,last with{Snapshot=edit(last.Snapshot,n=>n["BeganUtc"]=Clock(false))}).State!="Match",label+"Overlapping");
            C(IncreaseTarget(w,first,last with{Snapshot=edit(last.Snapshot,n=>n["Utc"]=Clock(true).AddTicks(1))}).State!="Match",label+"Late");
            C(IncreaseTarget(w,first,last with{NativeSha256=Digest("other")}).State!="Match",label+"Unbound");
            C(IncreaseTarget(w,first,last with{Snapshot=edit(last.Snapshot,n=>n["Seats"]![0]!["Seat"]=1)}).State!="Match",label+"AnotherSeat");
            SimulationWitness ChangeNative(Action<JsonNode> change){
                var data=edit(last.Actual,change);
                return last with{Actual=data,NativeSha256=Digest(data.GetRawText()),
                    Snapshot=edit(last.Snapshot,n=>n["Seats"]![0]!["Simulation"]=JsonNode.Parse(data.GetRawText()))};
            }
            foreach(var alter in new Action<JsonNode>[]{
                n=>n["BuyerLedger"]![0]!["Items"]![0]!["Licensed"]=0,
                n=>n["BuyerLedger"]![0]!["Items"]![0]!["Own"]=0,
                n=>n["BuyerLedger"]![0]!["Items"]![0]!["Delivered"]=0,
                n=>n["BuyerLedger"]![0]!["Items"]![0]!["Code"]="Other",
                n=>n["BuyerLedger"]![0]!["Seller"]=1,
                n=>n["BuyerLedger"]![0]!["Buyer"]=1,
                n=>n["BuyerLedger"]![0]!["BaseMaintenance"]=0,
                n=>n["BuyerLedger"]![0]!["DiversifiedMaintenance"]=0,
                n=>n["BuyerReadback"]=0,n=>n["MaintenanceReadback"]=0,
                n=>n["Balances"]!["Money"]=0,n=>n["Balances"]!["EconomyRate"]=0})
                C(IncreaseTarget(w,first,ChangeNative(alter)).State!="Match",label+"Independent"+ ++j);

            // The host emits the full price list without a count marker up to
            // three eligible heads. Every other city still needs an explicit
            // empty queue or the independently bound frozen placement.
            foreach(int count in new[]{4,5,6,7,8})foreach(int quotes in new[]{1,2,3}){
                J Group(J original)=>edit(original,n=>{
                    var towns=n["Settlements"]!.AsArray();
                    for(int i=4;i<count;i++){
                        var town=towns[0]!.DeepClone();
                        town["SettlementGuid"]=1200+i;town["TileIndex"]=220+i;
                        town["Name"]="Extension"+(char)('A'+i);
                        towns.Add(town);
                    }
                    int left=quotes;
                    for(int i=0;i<towns.Count;i++){
                        if(second && i==1)continue;
                        var town=towns[i]!;
                        if(left>0 && town["ConstructionQueue"]!.AsArray().Count>0){left--;continue;}
                        town["ConstructionQueue"]!.AsArray().Clear();
                        town["ObservedConstructionQueueLength"]=0;
                    }
                });
                var group=w with{Before=Group(w.Before),After=Group(w.After)};
                string estimate=FoodForecast(group,final)!;
                string withCities=EconomicUpdateLines(group,[head,"- **Updated this turn** Money="+Number(final),estimate],net,net,true)!;
                string key=count+"."+quotes;
                var candidate=group with{Body=withCities};
                Expect("Complete."+key,candidate,Tool(withCities),true);
                var dishonest=withCities.Replace(estimate,estimate+" | More cities omitted.");
                Expect("UnexpectedOmission."+key,group with{Body=dishonest},Tool(dishonest),false);
                Expect("AmbiguousCount."+key,candidate with{After=edit(candidate.After,v=>{
                    v["Settlements"]![3]!.AsObject().Remove("ObservedConstructionQueueLength");
                })},Tool(withCities),false);
                Expect("UnknownEligibility."+key,candidate with{After=edit(candidate.After,v=>{
                    v["Settlements"]![3]!.AsObject().Remove("IsAbleToProduce");
                })},Tool(withCities),false);
                Expect("Understate."+key,group with{Body=withCities.Replace(estimate+"\n","")},
                    Tool(withCities.Replace(estimate+"\n","")),false);
            }
        }
    }
}
