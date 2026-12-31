using System.Text.Json;
using System.Text.Json.Nodes;
using System.Globalization;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void TradeAnnexControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        static J Data(object value)=>JsonSerializer.SerializeToElement(value);
        const string action="trade_resource",order="OrderSetTradeResourceAccessCount";
        foreach(bool first in new[]{false,true})foreach(bool alternate in new[]{false,true}){
            string mode=(first?"First":"Repeat")+(alternate?"Other.":"Case.");
            void C(bool pass,string id)=>check(pass,"TradeAnnex."+mode+id);
            int seat=first?1:0,seller=first?2:1,other=first?0:2;
            int frame=first?387:139,turn=36,rnd=first?9:5,call=first?70:24,reply=first?73:29;
            int previous=first?0:1,target=first?(alternate?5:8):(alternate?3:4),held=first?(alternate?9:21):0;
            int displayed=first?(alternate?5:4):(alternate?2:3),all=displayed+(first?1:0);
            int sharedSlot=first?(alternate?all-1:1):-1;
            decimal price=first?28:15,initial=first?248.116m:696.681m,paid=(target-previous)*price,final=initial-paid;
            decimal previousNet=first?281.999m:469m,currentNet=first?257.337m:475m;
            string code=first?"Resource02":"Resource27",name=first?"Strategic02":"Luxury27";
            string num(int n)=>n.ToString(CultureInfo.InvariantCulture);
            int Cost(int i)=>first?40+20*i:630+16*i;
            DateTimeOffset Time(bool post)=>DateTimeOffset.UnixEpoch.AddMinutes(post?6:5);
            string CityName(int i)=>new[]{"Alpha","Bravo","Charlie","Delta","Echo","Foxtrot"}[i];
            J View(bool post,bool camp=false){
                int qty=post?target:previous;
                decimal funds=post?final:initial,rate=post?currentNet:previousNet;
                decimal science=first?894.786m:post?464.244m:396m;
                decimal fee=first?(post?72.853m:45.041m):21.6m,total=first?fee+146.16m:fee;
                object Offer(string id,string label,int count,decimal unit)=>new{
                    ResourceName=label,ResourceType=id,IsStrategic=first,PurchasedCount=count,
                    NativeDeliveredAccessCount=count,AvailableCount=Math.Max(count,target),AffordableCount=Math.Max(0,target-count),
                    MoneyCost=unit,MoneyCostExact=unit,ReceivedCount=(int?)null,SharedCount=0,IsSharedExchange=false,
                    IncreaseTradeFailures=count==0 || count<target?"None":"NoMoreResourcesToBuy",
                    DecreaseTradeFailures=count==0?"InvalidAmountSelected":"None",ExchangeRoadStatus="Active",
                    ValidAccesses=count==0?Array.Empty<object>():new object[]{new{Value=count,ShortSupply=0,LeechedResources=0}},FrozenAccesses=Array.Empty<int>()};
                object Link(int who,bool prior){
                    var access=new{ViewerEmpireIndex=seat,PartnerEmpireIndex=who};
                    var offered=new List<object>{Offer(code,name,prior?held:qty,price)};
                    if(first && !prior)offered.Add(Offer("Resource01","Strategic01",3,10));
                    decimal current=prior?146.16m:fee;
                    return new{OtherEmpireIndex=who,DiplomaticState="Peace",IsFullyKnown=true,OtherIsAlive=true,
                       ViewerAccess=access,Conflict=access,ExternalTrade=new{IsStrategicTradeAllowed=first,IsLuxuryTradeAllowed=true,
                       StrategicCatalogVisible=true,LuxuryCatalogVisible=true,TradeFailureFlags="None",
                       HasSharedResourcesDescriptor=false,CurrentUpkeep=current,CurrentUpkeepExact=current,
                       BaseUpkeepExact=40,UpkeepPreviewExact=40,RoadStatus="Active",Offers=offered}};
                }
                object Route(int from,string id,string label,int units,decimal unit)=>new{
                    OriginEmpireIndex=from,DestinationEmpireIndex=seat,ResourceType=id,ResourceName=label,
                    IsSharedResource=false,IsPathIntercepted=false,IsShortSupplied=false,IsLeeched=false,TradeRoadStatus="Active",
                    SetupCostExact=unit,TradedAccessCount=units,DeliveredAccessCount=units,PartnerLinkUpkeepExact=from==other?146.16m:fee};
                var paths=new List<object>();var peers=new List<object>{Link(seller,false)};
                if(qty>0)paths.Add(Route(seller,code,name,qty,price));
                if(first){
                    paths.Add(Route(other,code,name,held,price));paths.Add(Route(seller,"Resource01","Strategic01",3,10));
                    peers.Add(Link(other,true));
                }
                object Town(int i){
                    bool shared=i==sharedSlot;int? cost=shared?null:Cost(i);
                    int tail=shared?-1:i+3;var presentation=new{MoneyAllowed=!shared,MoneyAffordable=!shared && cost<=funds,Frozen=false,FailureFlags="None"};
                    var item=new{DefinitionName=shared?"Shared_Project":"Extension_Test"+i,ConstructionId=530+i,QueueIndex=0,
                        Category=shared?"EmpireWideConstructionParticipation":"ExtensionDistrict",FailureFlags="None",
                        TargetColumn=tail,TargetRow=shared?-1:6,TargetTileIndex=shared?-1:456+tail,
                        BuyoutMoneyExact=cost,BuyoutMoneyCost=cost,Presentation=presentation};
                    return new{SettlementGuid=1092+i,OwnerEmpireIndex=seat,Status="City",Name=CityName(i),IsAbleToProduce=true,TileIndex=115+i,
                        ObservedConstructionQueueLength=1,ConstructionQueue=new[]{item},
                        LiveMeasures=new{ExactYields=new{Industry=first&&post?45:44,Population=9,StabilityTarget=80},Growth=new{Net=4}}};
                }
                var resource=new{MapResourceName=code,Name=name,IsStrategic=first,IsDiscovered=true,IsResourceUnlocked=true,
                    HaveGodAccess=false,HasAppeared=true,ProducedAccessCount=0,TotalAccessCount=qty+held,TotalAccessCountExact=qty+held,
                    Receipt=new{Spy=0,Leech=0,Cities=0,Outposts=0,Foreign=qty+held,UnlockedBonusAccess=0,GameDifficultyAccess=0}};
                return Data(new{Meta=new{Turn=turn,EmpireIndex=seat,EmpireGuid=357,NumberOfMajorEmpires=4,IsAlive=true,GameId="g",LoadId="load",
                    WorldWidth=76,WorldHeight=43,WorldWrap=true,SeatObservationSequence=post?88:87,SandboxFrame=post?frame:frame-3,
                    CapturedAtUtc=Time(post),BridgeVersion="0.6.20",KnownFameStandings=new[]{new{EmpireIndex=seller},new{EmpireIndex=other}}},
                    Settlements=Enumerable.Range(0,all+(camp && !first?1:0)).Select(Town).ToArray(),UnavailableSections=Array.Empty<int>(),
                    Economy=new{MoneyStockExact=funds,MoneyStock=funds,FixedPointScale=1000,MoneyStockRaw=(int)(funds*1000),MoneyNet=rate,MoneyNetExact=rate,
                          TradeUpkeep=total,TradeUpkeepExact=total,ResearchNet=science,ResearchNetExact=science,Resources=new[]{resource},
                          MoneyBreakdown=new[]{new{Label="Economy",GainExact=rate}}},
                    Diplomacy=new{MajorRelations=peers,KnownMinorFactions=Array.Empty<int>(),TradeNetwork=new{ViewerEmpireIndex=seat,ActiveTradeRoutes=paths}}});
            }
            var a=View(false);var b=View(true);var peer=Peer(a,seat,seller).P("ExternalTrade");
            var parms=Data(new{otherEmpireIndex=num(seller),resourceType=code,count=num(target),quote=ImportAnnouncement(seller,peer,peer.List("Offers").First(),target)});
            var args=Data(new{op="buy",resource=code,count=target,empireId=seller});
            J Ticket(string s)=>Data(new{OrderType=order,ActionType=action,ActionId="purchase",Succeeded=true,OutcomeKind=1,IsTimeout=false,
                VerificationMessage=s[9..],OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,EngineFailureFlags=Array.Empty<string>(),FailureCode=(string?)null});
            var test=new ActionWitness(turn,seat,1,rnd,frame,action,order,parms,args,a,b,"",null){Primary=Ticket("SUCCESS: "),ExactReceiver=reply};
            var inc=ReadIncrease(test);
            C(inc!=null && inc.Previous==previous && inc.Target==target && inc.Terms.Cash-inc.Terms.CashAfter==paid,"Bound");
            var change=inc!;
            var baseLine=IncreaseLine(change,!first);
            if(first)baseLine=baseLine.Replace(". Treasury=",FormattableString.Invariant(
                $" | First purchase from this seller {target} @ {price:G29} Money each. Total quote {paid:G29} Money. Treasury decrease {paid:G29} Money (all changes). Treasury="),StringComparison.Ordinal);
            string shift=BatchMoneyShifts(a,b)!;
            string primary=baseLine+shift;
            var prices=new List<string>();
            for(int i=0;i<all;i++)if(i!=sharedSlot){
                var funds=Cost(i)>final?"short "+Number(Cost(i)-final):Number(final-Cost(i))+" left";
                prices.Add($"cityId={1092+i} constructionId={530+i} cost {Cost(i)}, {funds}");
            }
            string priceRow=$"- Buyout estimates F{frame}, each from {Number(final)} Money | "+string.Join(" | ",prices)+
                (displayed<=3?"":$" | {displayed}/{displayed} estimates shown.");
            var rows=new List<string>{primary,"- **Updated this turn** Money="+Number(final),priceRow};
            var body=EconomicUpdateLines(test,rows,previousNet,currentNet,true)!;
            C(body.Split('\n').Length==(first?5:4) && shift.Length>0,"ExpectedLines");
            var w=test with{Body=body,Primary=Ticket(primary)};
            J Tool(string full)=>Data(new{ToolName="trade_buy",ToolCallId="purchase",ArgumentsJson=args.GetRawText(),IsEndTurnGate=false,
                Succeeded=true,VerifiedActions=1,OrderRows=1,PendingVerification=false,SubPhaseIndex=1,Round=rnd,Turn=turn,
                EmpireIndex=seat,ProviderCallSequence=call,ErrorCode="",ReceiptId="receipt",Delivery=new{
                Schema=1,InputFrame=frame-3,ReturnedFrame=frame,InputObservation=87,ReturnedObservation=88,
                InputCapturedAtUtc=Time(false),ReturnedCapturedAtUtc=Time(true),BodyChars=full.Length,BodySha256=Digest(full)}});
            var tool=Tool(body);
            if(first){
                C(!FullStrategicReport(w,tool,change,baseLine) && StrategicLines(w,change,true,baseLine)==null,"OldSharedMismatch");
                C(ExistingStrategicSupply(w,change.Terms,target)?.Units==held,"OtherSupply");
            }else C(!ShowsIncrease(body,change),"OldComponentMismatch");
            C(TradeAnnexPrices(w,final,first)==priceRow,"ExactPrices");
            bool Match(ActionWitness context,J item){
                var audit=new Trial(new TransitControl([],[item]));
                audit.CheckIncrease(context,item);
                return audit.checks.Any(c=>c.Stage=="FeedbackFacts" && c.Status=="Match");
            }
            C(Match(w,tool),"Signed");
            // The projected tool is keyed by provider sequence, receipt and tool ID.
            // Phase belongs to the action row and to both calls, not to the tool line.
            var published=edit(tool,j=>{
                j.AsObject().Remove("SubPhaseIndex");
                j["Observation"]=JsonNode.Parse(Data(new{Turn=turn,EmpireIndex=seat,GameId="g",LoadId="load",
                    ActionIds=new[]{"purchase"},InputFrame=frame-3,ReturnedFrame=frame,
                    Input=new{UnavailableSections=Array.Empty<int>()},Returned=new{UnavailableSections=Array.Empty<int>()}}).GetRawText());
            });
            C(published.P("SubPhaseIndex").ValueKind==JsonValueKind.Undefined,"ActualToolShape");
            C(Match(w,published),"AbsentOptionalToolPhase");
            if(!alternate){
                J CampView(bool post)=>edit(View(post,true),x=>{
                    var sites=x["Settlements"]!.AsArray();
                    foreach(var site in sites)site!.AsObject().Remove("OwnerEmpireIndex");
                    if(!first)foreach(int i in new[]{1,2}){
                        var head=sites[i]!["ConstructionQueue"]![0]!;
                        head["DefinitionName"]="Improvement_Test"+i;head["Category"]="SettlementImprovement";
                        head["TargetTileIndex"]=-1;head["TargetColumn"]=-1;head["TargetRow"]=-1;
                    }
                    sites.Insert(post?1:0,new JsonObject{["SettlementGuid"]=805,["Status"]="Camp",["Name"]="Harbor",
                        ["IsAbleToProduce"]=true,["TileIndex"]=161,["Column"]=9,["Row"]=2,
                        ["ObservedConstructionQueueLength"]=0,["ConstructionQueue"]=new JsonArray()});
                });
                var before=CampView(false);var after=CampView(true);
                var window=w with{Before=before,After=after};
                if(first)C(TradeAnnexPrices(window,final,true)==null,"CampNotStrategic");
                else{
                    // The camp moves in the list. Four priced cities keep their order.
                    string delta=Cost(all)>final?"short "+Number(Cost(all)-final):Number(final-Cost(all))+" left";
                    string fourth=$"cityId={1092+all} constructionId={530+all} cost {Cost(all)}, {delta}";
                    string expected=priceRow+" | "+fourth+" | 4/4 estimates shown.";
                    string full=body.Replace(priceRow,expected,StringComparison.Ordinal);
                    var packetWithCamp=window with{Body=full};
                    J Signed(string s)=>edit(published,x=>{
                        x["Delivery"]!["BodyChars"]=s.Length;x["Delivery"]!["BodySha256"]=Digest(s);
                    });
                    var delivered=Signed(full);
                    C(TradeAnnexPrices(window,final,false)==expected,"FourCityPrices");
                    C(Match(packetWithCamp,delivered),"EmptyCampDelivery");
                    C(!Match(packetWithCamp with{ExactReceiver=0},delivered),"CampNoReceiver");
                    C(!Match(packetWithCamp,published),"CampStaleSignature");
                    int n=0;
                    foreach(string altered in new[]{body,full.Replace("4/4","4/5"),full.Replace(fourth,prices[0]),
                          full.Replace(fourth,fourth.Replace("cost ","cost 1")),full.Replace(prices[0]+" | "+prices[1],prices[1]+" | "+prices[0]),
                          full.Replace(" | "+fourth,""),full.Replace(fourth,fourth+" | cityId=805 constructionId=100 cost 1")})
                        C(!Match(packetWithCamp with{Body=altered},Signed(altered)),"CampPrice"+(++n));
                    JsonNode Camp(JsonNode x)=>x["Settlements"]!.AsArray().Single(q=>q!["Status"]!.GetValue<string>()=="Camp")!;
                    J ChangeCamp(J view,Action<JsonNode> mutate)=>edit(view,x=>mutate(Camp(x)));
                    foreach(var bad in new Action<JsonNode>[]{
                        x=>x["SettlementGuid"]=1092,x=>x["SettlementGuid"]="805",x=>x["SettlementGuid"]=806,
                        x=>x["OwnerEmpireIndex"]=other,x=>x["Name"]="Alpha",x=>x["Name"]="Harbour",
                        x=>x["TileIndex"]=115,x=>x["Column"]=8,x=>x["IsAbleToProduce"]=false,
                        x=>x["Status"]="City",x=>x["Status"]="Evolving",x=>x.AsObject().Remove("Status"),
                        x=>x["ObservedConstructionQueueLength"]=1,x=>x["ObservedConstructionQueueLength"]="0",
                        x=>x.AsObject().Remove("ObservedConstructionQueueLength"),x=>x["ConstructionQueue"]=null,
                        x=>x.AsObject().Remove("ConstructionQueue"),x=>x["ConstructionQueue"]!.AsArray().Add(new JsonObject())}){
                        C(!Match(packetWithCamp with{Before=ChangeCamp(before,bad)},delivered),"CampBefore"+(++n));
                        C(!Match(packetWithCamp with{After=ChangeCamp(after,bad)},delivered),"CampAfter"+n);
                    }
                    void Neither(string key,Action<JsonNode> bad)=>C(!Match(packetWithCamp with{
                        Before=edit(before,bad),After=edit(after,bad)},delivered),key);
                    Neither("NoEmptyCity",x=>Camp(x)["Status"]="City");
                    Neither("NoDuplicateCamp",x=>x["Settlements"]!.AsArray().Add(Camp(x).DeepClone()));
                    Neither("NoQueuedCamp",x=>{
                        Camp(x)["ObservedConstructionQueueLength"]=1;
                        Camp(x)["ConstructionQueue"]=x["Settlements"]![2]!["ConstructionQueue"]!.DeepClone();
                    });
                    Neither("NoSecondCamp",x=>x["Settlements"]!.AsArray().Add(new JsonObject{
                        ["SettlementGuid"]=806,["Name"]="Inlet",["Status"]="Camp",["Column"]=10,["Row"]=2,["TileIndex"]=162,
                        ["ObservedConstructionQueueLength"]=0,["ConstructionQueue"]=new JsonArray(),["IsAbleToProduce"]=true}));
                    Neither("NoMissingViewer",x=>x["Meta"]!.AsObject().Remove("EmpireGuid"));
                    C(!Match(packetWithCamp with{After=edit(after,x=>x["Meta"]!["EmpireGuid"]=358)},delivered),"CampChangedViewer");
                    C(!Match(packetWithCamp with{After=edit(after,x=>x["Settlements"]![0]!["ConstructionQueue"]![0]!["BuyoutMoneyExact"]=1)},
                        delivered),"CampDoesNotMaskCity");
                }
            }
            foreach(var bad in new Action<JsonNode>[]{
                x=>x["SubPhaseIndex"]=null,x=>x["SubPhaseIndex"]="1",x=>x["SubPhaseIndex"]=true,x=>x["SubPhaseIndex"]=0,
                x=>x["SubPhaseIndex"]=2,x=>x["subPhaseIndex"]=1,x=>x[" SubPhaseIndex "]=1})
                C(!Match(w,edit(published,bad)),"ConflictingOptionalPhase");
            C(!Match(w with{Phase=0},published) && !Match(w with{Phase=2},published),"InteractiveOnly");
            C(!Match(w with{ExactReceiver=0},published),"NoReceiverNoPhase");
            var second=edit(published,j=>{
                j["ToolCallId"]="different";j["ReceiptId"]="r2";
                j["ArgumentsJson"]=Data(new{op="buy",resource="Resource03",count=3,empireId=seller}).GetRawText();
                j["Observation"]!["ActionIds"]![0]="different";
            });
            var orderRow=Data(new{Turn=turn,EmpireIndex=seat,Round=rnd,SubPhaseIndex=1,Outcome="Applied",
                OrderType=order,ActionType=action,ActionId="purchase",ToolCallId="purchase",ReceiptId="receipt",Parameters=parms});
            var secondOrder=edit(orderRow,j=>{
                j["ActionId"]="different";j["ToolCallId"]="different";j["ReceiptId"]="r2";
                j["Parameters"]!["resourceType"]="Resource03";
            });
            var originCall=Data(new{Turn=turn,EmpireIndex=seat,SubPhaseIndex=1,PhaseKind="Interactive",
                Round=rnd,CallSequence=call,ServedModel="synthetic"});
            var receiver=edit(originCall,j=>{j["CallSequence"]=reply;j["Round"]=rnd+1;});
            var failed=edit(originCall,j=>{j["CallSequence"]=call+1;j["Round"]=rnd+1;});
            J Echo(J t)=>Data(new{id=t.S("ToolCallId"),type="function",
                function=new{name=t.S("ToolName"),arguments=t.S("ArgumentsJson")}});
            J Result(J t)=>Data(new{role="tool",name=t.S("ToolName"),tool_call_id=t.S("ToolCallId"),content=body});
            J EchoBlock(J[] batch)=>Data(new{messages=new[]{Data(new{role="assistant",tool_calls=batch.Select(Echo).ToArray()})}
                .Concat(batch.Select(Result)).ToArray()});
            bool MatchesThroughBatch(J[] batch,J[] orders,J end,J[] stream,J copy){
                var hashes=batch.Select(z=>ToolDigest(z.S("ToolCallId"),z.S("ToolName"),z.S("ArgumentsJson"))).ToArray();
                var rows=orders.Where(a=>a.I("EmpireIndex")==seat && a.I("Turn")==turn && a.I("SubPhaseIndex")==w.Phase &&
                    a.I("Round")==rnd && a.S("ToolCallId")==published.S("ToolCallId") && a.S("ReceiptId")==published.S("ReceiptId")).ToArray();
                var messages=copy.List("messages").Where(j=>j.S("role")=="tool" && j.S("tool_call_id")=="purchase").ToArray();
                var assistant=copy.List("messages").SelectMany(j=>j.List("tool_calls")).Where(j=>j.S("id")=="purchase").ToArray();
                bool bound=OneToOne(batch,hashes) && Binds(published,turn,seat,rnd,hashes,new(){"trade_buy"}) &&
                    assistant is [var echo] && TypedEcho(echo,published) && rows is [var only] &&
                    ExactOrderResult(originCall,end,stream,copy,batch,published,messages,body) &&
                    OwnSingleActionBound(w,only,published,0,rows.Length,"trade_buy") && DraftCancellationClock(published,a,b);
                return Match(w with{ExactReceiver=bound?end.I("CallSequence"):0},published);
            }
            J[] pair=first?[second,published]:[published,second],orders=[orderRow,secondOrder],stream=[originCall,receiver];
            var packet=EchoBlock(pair);
            C(MatchesThroughBatch(pair,orders,receiver,stream,packet),"TwoTradeIds");
            C(!MatchesThroughBatch(pair,[orderRow,orderRow],receiver,stream,packet),"DuplicateOrder");
            C(!MatchesThroughBatch(pair,[secondOrder],receiver,stream,packet),"OtherOrderOnly");
            C(!MatchesThroughBatch([published,published],orders,receiver,stream,packet),"DuplicateTool");
            C(!MatchesThroughBatch(pair,orders,receiver,[originCall,failed,receiver],packet),"SkippedEarlierReceiver");
            C(!MatchesThroughBatch(pair,orders,receiver,stream,EchoBlock([published])),"IncompleteBlock");
            C(!MatchesThroughBatch(pair,orders,receiver,stream,edit(packet,z=>z["messages"]![1]!["tool_call_id"]="different-id")),"WrongReplyId");
            foreach(var changeRow in new Action<JsonNode>[]{
                 x=>x["ReceiptId"]="r2",x=>x["ToolCallId"]="different",x=>x["SubPhaseIndex"]=2,
                 x=>x.AsObject().Remove("SubPhaseIndex"),x=>x["ActionId"]="different",x=>x["Round"]=rnd+1,
                 x=>x["Turn"]=turn+1,x=>x["EmpireIndex"]=3,x=>x["Parameters"]!["resourceType"]="Resource77"})
                 C(!MatchesThroughBatch(pair,[edit(orderRow,changeRow),secondOrder],receiver,stream,packet),"ChangedActionScope");
            foreach(var changeCall in new Action<JsonNode>[]{
                 x=>x["SubPhaseIndex"]=2,x=>x.AsObject().Remove("SubPhaseIndex"),x=>x["PhaseKind"]="WakeUp",
                 x=>x["ServedModel"]="another",x=>x["Turn"]=turn+1,x=>x["EmpireIndex"]=3,x=>x["Round"]=rnd+2}){
                var end=edit(receiver,changeCall);
                C(!MatchesThroughBatch(pair,orders,end,[originCall,end],packet),"ChangedReceiverScope");
            }
            void Reject(string id,ActionWitness? action=null,J? observed=null){
                C(!Match(action??w,observed??tool),id);
            }
            Reject("Missed",w with{ExactReceiver=0});
            Reject("Same",w with{ExactReceiver=call});
            Reject("Error",w with{Delivery="LastBatch"});
            Reject("OtherTarget",w with{Parameters=edit(parms,x=>x["resourceType"]="Resource77")});
            Reject("DifferentCount",w with{Args=edit(args,x=>x["count"]=target+1)});
            Reject("OtherReceipt",w with{Primary=edit(w.Primary,x=>x["ActionId"]="another")});
            Reject("Unrelated",w with{Primary=edit(w.Primary,x=>x["VerificationMessage"]="changed")});
            int testNo=0;
            foreach(var bad in new Action<JsonNode>[]{
                x=>x["ToolCallId"]="wrong",x=>x["ProviderCallSequence"]=0,x=>x["ProviderCallSequence"]=reply,
                x=>x["PendingVerification"]=true,x=>x["VerifiedActions"]=0,x=>x["OrderRows"]=2,
                x=>x["IsEndTurnGate"]=true,x=>x["ErrorCode"]="Invalid",x=>x["Succeeded"]=false,
                x=>x["EmpireIndex"]=3,x=>x["Turn"]=turn+1,x=>x["Round"]=rnd+1,x=>x["SubPhaseIndex"]=2,
                x=>x["Delivery"]!["BodyChars"]=1,x=>x["Delivery"]!["BodySha256"]=Digest("wrong"),
                x=>x["Delivery"]!["InputFrame"]=frame,x=>x["Delivery"]!["ReturnedObservation"]=87,
                x=>x["Delivery"]!["InputCapturedAtUtc"]=Time(true),x=>x["Delivery"]!["ReturnedCapturedAtUtc"]=Time(false),
                x=>x["Delivery"]!["March"]=new JsonObject(),x=>x["Delivery"]!["MovementAlert"]=new JsonObject(),
                x=>x["Delivery"]!["ReadAlert"]=new JsonObject(),x=>x["Delivery"]!["OrderText"]=new JsonObject(),x=>x["Delivery"]!["PanelAlert"]=new JsonObject()})
                Reject("Tool"+(++testNo),observed:edit(tool,bad));

            foreach(string bad in new[]{body+" ",body+"\n",body+"\nERROR",body+"\n"+primary,"-\n"+body,
                body.Replace(shift,shift+" changed"),body.Replace("Total quote","Total quote 2x"),
                body.Replace("Received from this seller","Received from OTHER"),body.Replace("Bought=","Bought=9"),
                body.Replace("Updated this turn","Updated then"),body.Replace("Empire Macro Shift","Empire Macro Shift 2"),
                body.Replace("MoneyNet","OtherNet"),body.Replace(priceRow,priceRow+" | More cities omitted."),
                body.Replace(prices[0],prices[^1]),body.Replace(prices[0]+" | ",""),body.Replace(priceRow,""),
                body.Replace("constructionId=","constructionId=1"),body.Replace("cityId=","cityId=1"),body.Replace("SUCCESS: ","SUCCESS: \r")}){
                var candidate=w with{Body=bad};
                C(bad!=body,"Changed"+(++testNo));
                Reject("Body"+testNo,candidate,Tool(bad));
            }
            JsonNode First(JsonNode x)=>x["Settlements"]![0]!;
            JsonNode Head(JsonNode x)=>First(x)["ConstructionQueue"]![0]!;
            foreach(var alter in new Action<JsonNode>[]{
                x=>x["Meta"]!["SandboxFrame"]=0,x=>x["Meta"]!["LoadId"]="new",x=>x["Meta"]!["WorldSeed"]="x",
                x=>x["Economy"]!["MoneyStockRaw"]=1,x=>x["Economy"]!["ResearchNet"]=1,x=>x["Economy"]!["MoneyNetExact"]=0,
                x=>x["Economy"]!["MoneyBreakdown"]![0]!["GainExact"]=1,
                x=>First(x)["ObservedConstructionQueueLength"]=0,x=>First(x)["IsAbleToProduce"]=false,x=>First(x)["Status"]="Camp",
                x=>First(x)["OwnerEmpireIndex"]=3,x=>First(x)["TileIndex"]=1,x=>First(x)["Name"]="other",
                x=>First(x)["LiveMeasures"]!["Growth"]!["Net"]=null,
                x=>Head(x)["QueueIndex"]=1,x=>Head(x)["ConstructionId"]=221,x=>Head(x)["DefinitionName"]="Old",
                x=>Head(x)["FailureFlags"]="ConstructionInsideBattle",x=>Head(x)["BuyoutMoneyExact"]=-1,
                x=>Head(x)["Presentation"]!["MoneyAllowed"]=false,x=>Head(x)["Presentation"]!["FailureFlags"]="Invalid",
                x=>Head(x)["Presentation"]!["Frozen"]=true,x=>Head(x)["Presentation"]!.AsObject().Remove("MoneyAffordable"),
                x=>Head(x)["BuyoutMoneyCost"]=1,x=>x["Settlements"]!.AsArray().RemoveAt(1)}){
                Reject("Before"+(++testNo),w with{Before=edit(a,alter)});
                Reject("After"+testNo,w with{After=edit(b,alter)});
            }
            if(first){
                JsonNode Shared(JsonNode x)=>x["Settlements"]![sharedSlot]!["ConstructionQueue"]![0]!;
                foreach(var alter in new Action<JsonNode>[]{
                    x=>Shared(x)["Category"]="SettlementImprovement",x=>Shared(x)["ConstructionId"]=9999,
                    x=>Shared(x)["DefinitionName"]="OtherProject",x=>Shared(x).AsObject().Remove("BuyoutMoneyExact"),
                    x=>Shared(x).AsObject().Remove("BuyoutMoneyCost"),x=>Shared(x)["BuyoutMoneyExact"]=0,x=>Shared(x)["BuyoutMoneyCost"]=0,
                    x=>Shared(x)["Presentation"]!["MoneyAllowed"]=true,x=>Shared(x)["Presentation"]!["Frozen"]=true,
                    x=>Shared(x)["FailureFlags"]="Invalid",x=>x["Diplomacy"]!["MajorRelations"]![1]!["ExternalTrade"]!["Offers"]![0]!["PurchasedCount"]=0}){
                    Reject("PriorShared"+(++testNo),w with{Before=edit(a,alter)});
                    Reject("FinalShared"+testNo,w with{After=edit(b,alter)});
                }
            }
        }
    }
}
