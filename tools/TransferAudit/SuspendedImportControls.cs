using System.Text.Json;
using System.Text.Json.Nodes;
using System.Globalization;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void SuspendedImportControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit){
        static J Data(object o)=>JsonSerializer.SerializeToElement(o);
        const string action="trade_resource",native="OrderSetTradeResourceAccessCount";
        foreach(bool alternate in new[]{false,true}){
            int buyer=alternate?2:1,seller=alternate?1:0,prior=alternate?0:3,turn=alternate?18:35;
            int frame=alternate?604:994,units=alternate?2:1,amount=alternate?7:5,call=alternate?61:142;
            string code=alternate?"Resource16":"Resource14",name=alternate?"Luxury16":"Luxury14";
            int price=alternate?11:16;decimal stock=alternate?175.1m:161.54m,spent=price*amount,final=stock-spent;
            string tag=alternate?"Alternative.":"Frozen.";
            void C(bool ok,string key)=>check(ok,"SuspendedImport."+tag+key);
            DateTimeOffset Clock(bool post)=>DateTimeOffset.UnixEpoch.AddMinutes(post?3:2);
            decimal Net(bool post)=>post?282.57m:315.48m;
            decimal Fee(bool post)=>post?146.16m:108m;
            J View(bool post){
                int f=post?frame:frame-3,n=post?amount:0;
                decimal funds=post?final:stock;
                object Quantity(int q)=>new{Value=q,ShortSupply=0,LeechedResources=0};
                object Offer(bool held,int q,string key,string display,int rate)=>new{ResourceType=key,ResourceName=display,
                    IsStrategic=false,AvailableCount=amount,AffordableCount=held?0:amount-q,PurchasedCount=q,SharedCount=0,IsSharedExchange=false,
                    ReceivedCount=(int?)null,NativeDeliveredAccessCount=held?0:q,ExchangeRoadStatus=held?"Suspended":"Active",
                    MoneyCostExact=rate,MoneyCost=rate,IncreaseTradeFailures=held?"OnGoingCrisis":q==0?"None":"NoMoreResourcesToBuy",
                    DecreaseTradeFailures=held?"OnGoingCrisis":q==0?"InvalidAmountSelected":"None",FrozenAccesses=held?new[]{Quantity(q)}:[],
                    ValidAccesses=!held && q>0?new[]{Quantity(q)}:[]};
                object Route(bool held,int q,string key,string display,int rate)=>new{OriginEmpireIndex=held?prior:seller,
                    DestinationEmpireIndex=buyer,ResourceType=key,ResourceName=display,TradedAccessCount=q,DeliveredAccessCount=held?0:q,
                    TradeRoadStatus=held?"Suspended":"Active",IsPathIntercepted=held,IsShortSupplied=false,IsSharedResource=false,
                    IsLeeched=false,PartnerLinkUpkeepExact=held?0:Fee(post),LinkUpkeepExact=held?0:Fee(post),SetupCostExact=rate};
                object PeerRow(bool held){
                    int partner=held?prior:seller;
                    var access=new{ViewerEmpireIndex=buyer,PartnerEmpireIndex=partner};
                    var items=new List<object>{Offer(held,held?units:n,code,name,price)};
                    if(!held)items.Add(Offer(false,1,"Resource12","Luxury12",10));
                    return new{OtherEmpireIndex=partner,IsFullyKnown=true,OtherIsAlive=true,DiplomaticState="Peace",
                        ViewerAccess=access,Conflict=access,ExternalTrade=new{IsLuxuryTradeAllowed=!held,LuxuryCatalogVisible=true,
                        IsStrategicTradeAllowed=false,HasSharedResourcesDescriptor=false,TradeFailureFlags=held?"OnGoingCrisis":"None",
                        RoadStatus=held?"Suspended":"Active",CurrentUpkeepExact=held?0:Fee(post),BaseUpkeepExact=held?32:60,
                        UpkeepPreviewExact=held?32:60,CurrentUpkeep=held?0:Fee(post),Offers=items}};
                }
                var paths=new List<object>{Route(true,units,code,name,price),Route(false,1,"Resource12","Luxury12",10)};
                if(post)paths.Add(Route(false,n,code,name,price));
                object Site(int i){
                    int cost=58+i*18;
                    var ui=new{MoneyAllowed=true,MoneyAffordable=funds>=cost,Frozen=false,FailureFlags="None"};
                    var q=new{Category="SettlementImprovement",ConstructionId=501+i,QueueIndex=0,DefinitionName="Infrastructure_Test"+i,
                        TargetColumn=-1,TargetRow=-1,TargetTileIndex=-1,Presentation=ui,FailureFlags="None",BuyoutMoneyExact=cost,BuyoutMoneyCost=cost};
                    return new{SettlementGuid=718+i,TileIndex=80+i,OwnerEmpireIndex=buyer,Name=new[]{"North","South","East","West","City"}[i],
                        IsAbleToProduce=true,Status="City",ConstructionQueue=new[]{q},ObservedConstructionQueueLength=1,
                        LiveMeasures=new{Growth=new{Net=post?11.2m:10m},ExactYields=new{Population=7,Industry=15,StabilityTarget=post?83:80}}};
                }
                var receipt=new{Cities=0,Outposts=0,Spy=0,Leech=0,Foreign=n,UnlockedBonusAccess=0,GameDifficultyAccess=0,
                    AccessesFromCities=Array.Empty<object>(),AccessesFromOutposts=Array.Empty<object>()};
                var item=new{MapResourceName=code,Name=name,HasAppeared=true,IsDiscovered=true,IsStrategic=false,HaveGodAccess=false,
                    TotalAccessCount=n,TotalAccessCountExact=n,ExtractedInOwnTerritories=0,ProducedAccessCount=0,Receipt=receipt};
                return Data(new{Meta=new{GameId="g",LoadId="l",IsAlive=true,Turn=turn,EmpireIndex=buyer,EmpireGuid=33,NumberOfMajorEmpires=4,
                    WorldWidth=76,WorldHeight=43,WorldWrap=true,BridgeVersion="0.6.20",CapturedAtUtc=Clock(post),SandboxFrame=f,
                    SeatObservationSequence=post?45:44,KnownFameStandings=new[]{new{EmpireIndex=prior},new{EmpireIndex=seller}}},
                    UnavailableSections=Array.Empty<string>(),Settlements=Enumerable.Range(0,5).Select(Site).ToArray(),
                    Diplomacy=new{MajorRelations=new[]{PeerRow(false),PeerRow(true)},KnownMinorFactions=Array.Empty<object>(),
                        TradeNetwork=new{ViewerEmpireIndex=buyer,ActiveTradeRoutes=paths}},
                    Economy=new{FixedPointScale=1000,MoneyStockRaw=(int)(funds*1000),MoneyStockExact=funds,MoneyStock=funds,
                        TradeUpkeep=Fee(post)+23.52m,TradeUpkeepExact=Fee(post)+23.52m,ResearchNet=500,ResearchNetExact=500,
                        MoneyNet=Net(post),MoneyNetExact=Net(post),Resources=new[]{item},
                        MoneyBreakdown=new[]{new{Label="Maintenance",GainExact=-Fee(post)},new{Label="Income",GainExact=Net(post)+Fee(post)}}}});
            }
            SimulationWitness Sample(bool post){
                int n=post?amount:0,f=post?frame:frame-3;
                int money=(int)((post?final:stock)*1000);
                object Ledger(bool frozen){
                    var item=new{Code=code,Name=name,Licensed=1000*(frozen?units:n),Delivered=frozen?0:n*1000,Own=n*1000};
                    return new{Buyer=buyer,Seller=frozen?prior:seller,Items=new[]{item},BaseMaintenance=frozen?32000:60000,
                        Maintenance=frozen?32000:60000,DiversifiedMaintenance=frozen?0:(int)(Fee(post)*1000)};
                }
                J sim=Data(new{Seat=buyer,Frame=f+1,BuyerReadback=1,MaintenanceReadback=1,EconomicReadback=1,
                    Balances=new{Money=money,EconomyRate=(int)(Net(post)*1000),ResearchRate=500000},BuyerLedger=new[]{Ledger(false),Ledger(true)}});
                var raw=Data(new{Version=1,DetailSchema=3,Turn=turn,Frame=f,Game="g",Load="l",Tiles=76*43,One=1000,BuyerReadback=1,
                    MaintenanceReadback=1,EconomicReadback=1,BeganUtc=Clock(post).AddMilliseconds(-3),Utc=Clock(post).AddMilliseconds(-1),
                    Seats=new[]{new{Seat=buyer,Simulation=sim}}});
                return new(turn,buyer,f,76,43,1000,sim,Digest(sim.GetRawText()),raw);
            }
            var a=View(false);var b=View(true);var x=Sample(false);var y=Sample(true);
            var old=Peer(a,buyer,seller).P("ExternalTrade");
            string quote=ImportAnnouncement(seller,old,old.List("Offers").First(),amount);
            var arg=Data(new{op="buy",count=amount,empireId=seller,resource=code});
            var p=Data(new{otherEmpireIndex=seller.ToString(CultureInfo.InvariantCulture),resourceType=code,
                count=amount.ToString(CultureInfo.InvariantCulture),quote});
            J Ticket(string text)=>Data(new{ActionId="test",ActionType=action,OrderType=native,OutcomeKind=1,Succeeded=true,IsTimeout=false,
                FailureCode="",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
                EngineFailureFlags=Array.Empty<object>(),VerificationMessage=text[9..]});
            var cmd=new ActionWitness(turn,buyer,1,7,frame,action,native,p,arg,a,b,"",null){Primary=Ticket("SUCCESS: "),ExactReceiver=call+4};
            var data=ReadIncrease(cmd);
            C(data is {Previous:0,Terms.Strategic:false} && data.Target==amount,"Bound");
            C(OtherSuspended(cmd,seller,code,name) && ReadSuspendedSource(cmd,amount,code,name)?.Units==units,"FrozenUnits");
            C(data!.Terms.Cash-data.Terms.CashAfter==spent && data.Terms.OwnAfter==amount && data.Terms.Incoming==0,"Pricing");
            string full=IncreaseLine(data,false).Replace(". Treasury=",
                $" | First purchase from this seller {amount} @ {price} Money each. Total quote {spent} Money. Treasury decrease {spent} Money (all changes). Treasury=",
                StringComparison.Ordinal)+BatchMoneyShifts(a,b);
            string Estimate(int i){
                int cost=58+i*18;
                string change=cost<=final?Number(final-cost)+" left":"short "+Number(cost-final);
                return $"cityId={718+i} constructionId={501+i} cost {cost}, {change}";
            }
            string forecast=$"- Buyout estimates F{frame}, each from {Number(final)} Money | "+
                string.Join(" | ",Enumerable.Range(0,5).Select(Estimate))+" | 5/5 estimates shown.";
            string body=EconomicUpdateLines(cmd,[full,"- **Updated this turn** Money="+Number(final),forecast],Net(false),Net(true),true)!;
            var w=cmd with{Body=body,Primary=Ticket(full)};
            J Tool(string actual)=>Data(new{ToolName="trade_buy",Turn=turn,EmpireIndex=buyer,SubPhaseIndex=1,Round=7,
                ProviderCallSequence=call,ReceiptId="id",ToolCallId="test",ArgumentsJson=arg.GetRawText(),
                ErrorCode="",IsEndTurnGate=false,Succeeded=true,PendingVerification=false,VerifiedActions=1,OrderRows=1,
                Delivery=new{Schema=1,InputFrame=frame-3,InputObservation=44,InputCapturedAtUtc=Clock(false),
                    ReturnedFrame=frame,ReturnedObservation=45,ReturnedCapturedAtUtc=Clock(true),
                    BodyChars=actual.Length,BodySha256=Digest(actual)}});
            var tool=Tool(body);
            C(BatchReceipt(w,tool,data)=="Match","ExactBill");
            var direct=IncreaseTarget(w,x,y);
            C(direct is {State:"Match",Evidence:"InitialLuxuryBatchSeparateSuspendedLicense"},"Native");
            C(IncreaseTarget(w with{Body="",Delivery="Pending",ExactReceiver=0},x,y)==direct,"NoBackfill");
            var trial=new Trial(new TransitControl([],[tool]));
            trial.CheckIncrease(w,tool);
            C(trial.checks.Any(q=>q.Stage=="GameEffect" && q.Status=="Match") &&
                trial.checks.Any(q=>q.Stage=="FeedbackFacts" && q.Status=="Match"),"Integration");
            static JsonNode Link(JsonNode n,int side)=>n["Diplomacy"]!["MajorRelations"]![side]!["ExternalTrade"]!;
            static JsonNode Held(JsonNode n)=>Link(n,1)["Offers"]![0]!;
            static JsonNode Chosen(JsonNode n)=>Link(n,0)["Offers"]![0]!;
            static JsonNode Routes(JsonNode n)=>n["Diplomacy"]!["TradeNetwork"]!["ActiveTradeRoutes"]!;
            static JsonNode Route(JsonNode n)=>Routes(n)[0]!;
            static JsonNode Item(JsonNode n)=>n["Economy"]!["Resources"]![0]!;
            static JsonNode Receipt(JsonNode n)=>Item(n)["Receipt"]!;
            int changed=0;
            void Drop(string key,ActionWitness example){
                C(ReadIncrease(example)==null && IncreaseTarget(example,x,y).State!="Match",key);
            }
            foreach(var mutate in new Action<JsonNode>[]{
                n=>n["Meta"]!["LoadId"]="new",n=>n["Meta"]!["EmpireIndex"]=seller,
                n=>n["Meta"]!["WorldSeed"]=1,n=>n["Meta"]!["Turn"]=0,
                n=>n["Meta"]!["KnownFameStandings"]!.AsArray().RemoveAt(0),
                n=>n["Diplomacy"]!["MajorRelations"]![1]!["IsFullyKnown"]=false,
                n=>n["Diplomacy"]!["MajorRelations"]![1]!["OtherIsAlive"]=false,
                n=>n["Diplomacy"]!["MajorRelations"]![1]!["Conflict"]!["ViewerEmpireIndex"]=seller,
                n=>n["Diplomacy"]!["MajorRelations"]![1]!["ViewerAccess"]!["PartnerEmpireIndex"]=buyer,
                n=>n["UnavailableSections"]!.AsArray().Add("Economy"),
                n=>Route(n)["IsPathIntercepted"]=false,n=>Route(n)["IsSharedResource"]=true,
                n=>Route(n)["IsLeeched"]=true,n=>Route(n)["IsShortSupplied"]=true,
                n=>Route(n)["TradedAccessCount"]=0,n=>Route(n)["DeliveredAccessCount"]=units,
                n=>Route(n)["TradeRoadStatus"]="Destroyed",n=>Route(n)["TradeRoadStatus"]="Active",
                n=>Route(n)["OriginEmpireIndex"]=buyer,n=>Route(n)["DestinationEmpireIndex"]=seller,
                n=>Route(n)["ResourceType"]="Resource00",n=>Route(n)["ResourceName"]="Luxury99",
                n=>Route(n)["SetupCostExact"]=price+1,n=>Route(n)["LinkUpkeepExact"]=1,
                n=>Route(n)["PartnerLinkUpkeepExact"]=1,n=>Routes(n).AsArray().RemoveAt(0),
                n=>Routes(n).AsArray().Add(Route(n).DeepClone()),
                n=>Link(n,1)["RoadStatus"]="Active",n=>Link(n,1)["TradeFailureFlags"]="None",
                n=>Link(n,1)["CurrentUpkeepExact"]=1,n=>Link(n,1)["BaseUpkeepExact"]=34,
                n=>Link(n,1)["HasSharedResourcesDescriptor"]=true,
                n=>Link(n,1)["Offers"]!.AsArray().Add(Held(n).DeepClone()),
                n=>Held(n)["MoneyCostExact"]=price+1,n=>Held(n)["MoneyCost"]=price+1,
                n=>Held(n)["PurchasedCount"]=0,n=>Held(n)["ReceivedCount"]=0,
                n=>Held(n)["NativeDeliveredAccessCount"]=units,n=>Held(n)["IsSharedExchange"]=true,
                n=>Held(n)["SharedCount"]=1,n=>Held(n)["ResourceName"]=code,n=>Held(n)["ResourceType"]=name,
                n=>Held(n)["ExchangeRoadStatus"]="Active",n=>Held(n)["IncreaseTradeFailures"]="None",
                n=>Held(n)["DecreaseTradeFailures"]="None",n=>Held(n)["IsStrategic"]=true,
                n=>Held(n)["ValidAccesses"]!.AsArray().Add(Held(n)["FrozenAccesses"]![0]!.DeepClone()),
                n=>Held(n)["FrozenAccesses"]![0]!["Value"]=units+1,
                n=>Held(n)["FrozenAccesses"]![0]!["ShortSupply"]=1,n=>Held(n)["FrozenAccesses"]![0]!["LeechedResources"]=1,
                n=>Held(n)["FrozenAccesses"]!.AsArray().Clear(),
                n=>Held(n)["FrozenAccesses"]!.AsArray().Add(Held(n)["FrozenAccesses"]![0]!.DeepClone()),
                n=>Chosen(n)["MoneyCostExact"]=77,n=>Chosen(n)["SharedCount"]=1,
                n=>Chosen(n)["FrozenAccesses"]!.AsArray().Add(Held(n)["FrozenAccesses"]![0]!.DeepClone()),
                n=>Item(n)["HaveGodAccess"]=true,n=>Item(n)["ProducedAccessCount"]=1,
                n=>Item(n)["ExtractedInOwnTerritories"]=1,n=>Item(n)["IsDiscovered"]=false,
                n=>n["Economy"]!["MoneyStockRaw"]=1,
                n=>n["Economy"]!["TradeUpkeep"]=1,n=>n["Economy"]!["MoneyNet"]=1,
                n=>n["Economy"]!["ResearchNet"]=1,n=>n["Meta"]!["SeatObservationSequence"]=0,
                n=>Receipt(n)["Foreign"]=68,n=>Receipt(n)["AccessesFromOutposts"]!.AsArray().Add(1),
                n=>Receipt(n)["AccessesFromCities"]!.AsArray().Add(1)}){
                Drop("Before"+ ++changed,w with{Before=edit(a,mutate)});
                Drop("After"+changed,w with{After=edit(b,mutate)});
            }
            foreach(string field in new[]{"Cities","Outposts","Spy","Leech","UnlockedBonusAccess","GameDifficultyAccess"}){
                Drop("Unspecified"+field,w with{After=edit(b,n=>Receipt(n).AsObject().Remove(field))});
                Drop("Contradictory"+field,w with{Before=edit(a,n=>Receipt(n)[field]=1)});
            }
            foreach(string field in new[]{"IsPathIntercepted","IsSharedResource","IsLeeched","IsShortSupplied",
                "LinkUpkeepExact","PartnerLinkUpkeepExact","TradedAccessCount","DeliveredAccessCount","SetupCostExact"})
                Drop("MissingRoute"+field,w with{After=edit(b,n=>Route(n).AsObject().Remove(field))});
            foreach(string field in new[]{"ValidAccesses","FrozenAccesses","ReceivedCount","NativeDeliveredAccessCount",
                "SharedCount","IsSharedExchange","MoneyCost","MoneyCostExact","IncreaseTradeFailures","DecreaseTradeFailures"})
                Drop("MissingOffer"+field,w with{Before=edit(a,n=>Held(n).AsObject().Remove(field))});
            Drop("TargetNotDelivered",w with{After=edit(b,n=>Chosen(n)["NativeDeliveredAccessCount"]=0)});
            Drop("NoPriorDelivery",w with{Before=edit(a,n=>Chosen(n).AsObject().Remove("NativeDeliveredAccessCount"))});
            Drop("UnrelatedSeller",w with{Args=edit(arg,n=>n["empireId"]=prior)});
            Drop("WrongTarget",w with{Parameters=edit(p,n=>n["count"]="1")});
            Drop("WrongQuote",w with{Parameters=edit(p,n=>n["quote"]=Digest("other"))});
            Drop("Gateway",w with{Primary=edit(w.Primary,n=>n["PostOrderResponseValue"]=0)});
            Drop("Ambiguous",w with{After=edit(b,n=>Routes(n).AsArray().Add(Routes(n)[2]!.DeepClone()))});
            Drop("Consumed",w with{After=edit(b,n=>Routes(n)[2]!["DeliveredAccessCount"]=amount-1)});
            Drop("WrongOldSupply",w with{Before=edit(a,n=>n["Meta"]!["CapturedAtUtc"]=Clock(true))});
            SimulationWitness Raw(SimulationWitness s,Action<JsonNode> alter){
                var sim=edit(s.Actual,alter);
                return s with{Actual=sim,NativeSha256=Digest(sim.GetRawText()),
                    Snapshot=edit(s.Snapshot,n=>n["Seats"]![0]!["Simulation"]=JsonNode.Parse(sim.GetRawText()))};
            }
            void Decline(string key,SimulationWitness first,SimulationWitness last)=>
                C(IncreaseTarget(w,first,last).State!="Match",key);
            static JsonNode Line(JsonNode n,int idx)=>n["BuyerLedger"]![idx]!;
            static JsonNode Cell(JsonNode n,int idx)=>Line(n,idx)["Items"]![0]!;
            foreach(int idx in new[]{0,1}){
                foreach(var mutate in new Action<JsonNode>[]{
                    n=>Cell(n,idx)["Own"]=1337,n=>Cell(n,idx)["Delivered"]=1337,n=>Cell(n,idx)["Licensed"]=1337,
                    n=>Cell(n,idx)["Code"]="Resource11",n=>Cell(n,idx)["Name"]="Luxury11",
                    n=>Line(n,idx)["Buyer"]=prior,n=>Line(n,idx)["Seller"]=buyer,
                    n=>Line(n,idx)["Items"]!.AsArray().Add(Cell(n,idx).DeepClone()),
                    n=>n["BuyerLedger"]!.AsArray().RemoveAt(idx),n=>n["BuyerLedger"]!.AsArray().Add(Line(n,idx).DeepClone()),
                    n=>Line(n,idx)["BaseMaintenance"]=123,n=>Line(n,idx)["Maintenance"]=123,
                    n=>Line(n,idx)["DiversifiedMaintenance"]=123}){
                    Decline("RawBefore"+ ++changed,Raw(x,mutate),y);
                    Decline("RawAfter"+changed,x,Raw(y,mutate));
                }
                foreach(string field in new[]{"Code","Name","Licensed","Delivered","Own"})
                    Decline("MissingRaw"+idx+field,x,Raw(y,n=>Cell(n,idx).AsObject().Remove(field)));
            }
            foreach(string key in new[]{"BuyerReadback","MaintenanceReadback","EconomicReadback"}){
                Decline("Version"+key,x,y with{Snapshot=edit(y.Snapshot,n=>n[key]=0)});
                Decline("Unsupported"+key,x,Raw(y,n=>n[key]=0));
            }
            Decline("NativeHash",x,y with{NativeSha256=Digest("other")});
            Decline("NativeRole",x,y with{Viewer=seller});
            Decline("NativeLoad",x,y with{Snapshot=edit(y.Snapshot,n=>n["Load"]="other")});
            Decline("NativeScope",x,y with{Snapshot=edit(y.Snapshot,n=>n["Seats"]![0]!["Seat"]=prior)});
            Decline("AfterCapture",x,y with{Snapshot=edit(y.Snapshot,n=>n["Utc"]=Clock(true).AddTicks(1))});
            Decline("SameMoment",x,y with{Snapshot=edit(y.Snapshot,n=>n["BeganUtc"]=Clock(false))});
            Decline("Scale",x,y with{Scale=100});
            Decline("PriorClock",x with{Frame=frame-4},y);
            Decline("RawMoney",x,Raw(y,n=>n["Balances"]!["Money"]=0));
            Decline("RawRate",x,Raw(y,n=>n["Balances"]!["EconomyRate"]=0));
            Decline("Research",x,Raw(y,n=>n["Balances"]!["ResearchRate"]=0));
            foreach(var bad in new[]{body+" ",body+"\nExtra",body.Replace("cost 58","cost 57"),body.Replace("58,","58.0,"),
                body.Replace("cityId=718","cityId=716"),body.Replace("FoodNet","MoneyNet"),body.Replace("315.48","316.48"),
                body.Replace("5/5","3/5"),body.Replace("5/5 estimates shown.","More cities omitted."),
                body.Replace("Current","x")+"\n",body.Replace("North","South"),body.Replace("Money=","Money=0")}){
                C(BatchReceipt(w with{Body=bad},Tool(bad),data)==null,"ForgedTail"+ ++changed);
            }
            foreach(var bogus in new[]{full.Replace("seller=0","seller=unknown"),full.Replace("0->","1->"),
                full.Replace("Total quote ","Total quote 1"),full.Replace("Treasury decrease ","Treasury decrease 0"),
                full.Replace("First purchase","Added"),full.Replace("MoneyBreakdownShifts=","Other=")}){
                string misleading=body.Replace(full,bogus);
                C(BatchReceipt(w with{Body=misleading,Primary=Ticket(bogus)},Tool(misleading),data)==null,"Rebound"+ ++changed);
            }
            C(BatchReceipt(w with{ExactReceiver=0},tool,data)==null,"UnboundReceiver");
            C(BatchReceipt(w with{Delivery="Pending"},tool,data)==null,"NoReceipt");
            C(BatchReceipt(w,edit(tool,n=>n["Delivery"]!["ReturnedObservation"]=444),data)==null,"WrongObservation");
            C(BatchReceipt(w,edit(tool,n=>n["Delivery"]!["BodySha256"]=Digest("changed")),data)==null,"WrongReceipt");
        }
    }
}
