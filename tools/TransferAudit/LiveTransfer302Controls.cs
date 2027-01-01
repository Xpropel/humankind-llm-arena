using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void LiveTransfer302Controls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        static J Data(object value)=>JsonSerializer.SerializeToElement(value);
        void C(bool pass,string id)=>check(pass,"LiveTransfer302."+id);

        // 1. Luxury repeat TradeAnnexReceipt allows EmpireWideConstructionParticipation skip while keeping sharedRequired=true strict.
        {
            decimal price=40m,initial=2227.026m,final=2147.026m;
            decimal prevNet=1709.098m,currNet=1728.818m;
            string code="Resource24",name="Luxury24";
            DateTimeOffset Time(bool post)=>DateTimeOffset.UnixEpoch.AddMinutes(post?12:11);
            J View(bool post,bool corruptShared=false){
                int qty=post?3:1;
                decimal funds=post?final:initial,rate=post?currNet:prevNet;
                object Offer()=>new{
                    ResourceName=name,ResourceType=code,IsStrategic=false,PurchasedCount=qty,
                    NativeDeliveredAccessCount=qty,AvailableCount=3,AffordableCount=Math.Max(0,3-qty),
                    MoneyCost=price,MoneyCostExact=price,ReceivedCount=(int?)null,SharedCount=0,IsSharedExchange=false,
                    IncreaseTradeFailures=qty<3?"None":"NoMoreResourcesToBuy",DecreaseTradeFailures="None",
                    ExchangeRoadStatus="Active",ValidAccesses=new object[]{new{Value=qty,ShortSupply=0,LeechedResources=0}},FrozenAccesses=Array.Empty<int>()};
                var peer=new{OtherEmpireIndex=2,DiplomaticState="Alliance",IsFullyKnown=true,OtherIsAlive=true,
                    ViewerAccess=new{ViewerEmpireIndex=3,PartnerEmpireIndex=2},Conflict=new{ViewerEmpireIndex=3,PartnerEmpireIndex=2},
                    ExternalTrade=new{IsStrategicTradeAllowed=true,IsLuxuryTradeAllowed=true,StrategicCatalogVisible=true,LuxuryCatalogVisible=true,
                        TradeFailureFlags="None",HasSharedResourcesDescriptor=false,CurrentUpkeep=98.56m,CurrentUpkeepExact=98.56m,
                        BaseUpkeepExact=40,UpkeepPreviewExact=40,RoadStatus="Active",Offers=new[]{Offer()}}};
                var route=new{OriginEmpireIndex=2,DestinationEmpireIndex=3,ResourceType=code,ResourceName=name,
                    IsSharedResource=false,IsPathIntercepted=false,IsShortSupplied=false,IsLeeched=false,TradeRoadStatus="Active",
                    SetupCostExact=price,TradedAccessCount=qty,DeliveredAccessCount=qty,PartnerLinkUpkeepExact=98.56m};
                object City(int id,string label,int tile,bool shared){
                    int? cost=shared?(corruptShared?0:(int?)null):642;
                    return new{SettlementGuid=id,OwnerEmpireIndex=3,Status="City",Name=label,IsAbleToProduce=true,TileIndex=tile,
                        ObservedConstructionQueueLength=1,ConstructionQueue=new[]{new{
                            DefinitionName=shared?"Shared_Wonder":"Extension_Test",ConstructionId=1000+id,QueueIndex=0,
                            Category=shared?"EmpireWideConstructionParticipation":"ExtensionDistrict",FailureFlags="None",
                            TargetColumn=shared?-1:5,TargetRow=shared?-1:6,TargetTileIndex=shared?-1:461,
                            BuyoutMoneyExact=cost,BuyoutMoneyCost=cost,
                            Presentation=new{MoneyAllowed=!shared,MoneyAffordable=!shared && cost<=funds,InfluenceAllowed=false,PopulationAllowed=false,Frozen=false,FailureFlags="None"}}},
                        LiveMeasures=new{ExactYields=new{Industry=50,Population=10,StabilityTarget=85},Growth=new{Net=5}}};
                }
                return Data(new{Meta=new{Turn=63,EmpireIndex=3,EmpireGuid=501,NumberOfMajorEmpires=4,IsAlive=true,GameId="g302",LoadId="l302",
                    WorldWidth=76,WorldHeight=43,WorldWrap=true,SeatObservationSequence=post?220:218,SandboxFrame=post?860:857,
                    CapturedAtUtc=Time(post).ToString("O"),BridgeVersion="0.6.20",KnownFameStandings=new[]{new{EmpireIndex=2}}},
                    Settlements=new[]{City(2398,"Alpha",120,false),City(2878,"Bravo",121,true)},UnavailableSections=Array.Empty<int>(),
                    Economy=new{MoneyStockExact=funds,MoneyStock=funds,FixedPointScale=1000,MoneyStockRaw=(int)(funds*1000),MoneyNet=rate,MoneyNetExact=rate,
                        TradeUpkeep=98.56m,TradeUpkeepExact=98.56m,ResearchNet=4100m,ResearchNetExact=4100m,
                        Resources=new[]{new{MapResourceName=code,Name=name,IsStrategic=false,IsDiscovered=true,IsResourceUnlocked=true,
                            HaveGodAccess=false,HasAppeared=true,ProducedAccessCount=0,TotalAccessCount=qty,TotalAccessCountExact=qty,
                            Receipt=new{Spy=0,Leech=0,Cities=0,Outposts=0,Foreign=qty,UnlockedBonusAccess=0,GameDifficultyAccess=0}}},
                        MoneyBreakdown=new[]{new{Label="Settlement",GainExact=rate}}},
                    Diplomacy=new{MajorRelations=new[]{peer},KnownMinorFactions=Array.Empty<int>(),
                        TradeNetwork=new{ViewerEmpireIndex=3,ActiveTradeRoutes=new[]{route}}}});
            }
            var a=View(false);var b=View(true);
            var peer=Peer(a,3,2).P("ExternalTrade");
            var parms=Data(new{otherEmpireIndex="2",resourceType=code,count="3",quote=ImportAnnouncement(2,peer,peer.List("Offers").First(),3)});
            var args=Data(new{op="buy",resource=code,count=3,empireId=2});
            J Ticket(string msg)=>Data(new{ActionId="tb_302",ActionType="trade_resource",OrderType="OrderSetTradeResourceAccessCount",
                Succeeded=true,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,OutcomeKind=1,
                Outcome="Applied",EngineFailureFlags=Array.Empty<string>(),FailureCode=(string?)null,VerificationMessage=msg});
            var stub=new ActionWitness(63,3,1,43,860,"trade_resource","OrderSetTradeResourceAccessCount",parms,args,a,b,"",null){Primary=Ticket(""),ExactReceiver=142};
            var inc=ReadIncrease(stub);
            string? shift=BatchMoneyShifts(a,b);
            string? prices=TradeAnnexPrices(stub,final,false);
            C(inc!=null && shift is {Length:>0} && prices!=null && prices.Contains("cityId=2398",StringComparison.Ordinal) &&
                !prices.Contains("cityId=2878",StringComparison.Ordinal),"LuxurySharedSkip.Positive");
            C(TradeAnnexPrices(stub with{After=View(true,corruptShared:true)},final,false)==null,"LuxurySharedSkip.CorruptCostRejected");
            C(TradeAnnexPrices(stub with{Before=edit(a,n=>n["Settlements"]![1]!["ConstructionQueue"]![0]!["Category"]="ExtensionDistrict"),
                After=edit(b,n=>n["Settlements"]![1]!["ConstructionQueue"]![0]!["Category"]="ExtensionDistrict")},final,false)==null,
                "LuxurySharedSkip.NonSharedZeroMoneyAllowedRejected");
            if(inc!=null && shift!=null && prices!=null){
                string head=IncreaseLine(inc,true)+shift;
                string? body=EconomicUpdateLines(stub,[head,"- **Updated this turn** Money="+Number(final),prices],prevNet,currNet,true);
                C(body!=null,"LuxurySharedSkip.EconomicLines");
                if(body!=null){
                    var primary=Ticket(head["SUCCESS: ".Length..]);
                    var delivery=new{Schema=1,InputFrame=857,ReturnedFrame=860,InputObservation=218,ReturnedObservation=220,
                        InputCapturedAtUtc=Time(false).ToString("O"),ReturnedCapturedAtUtc=Time(true).ToString("O"),
                        BodySha256=Digest(body),BodyChars=body.Length};
                    var tool=Data(new{Turn=63,EmpireIndex=3,Round=43,ProviderCallSequence=141,ToolName="trade_buy",ToolCallId="tb_302",
                        ReceiptId="r_tb_302",ArgumentsJson=args.GetRawText(),Succeeded=true,PendingVerification=false,IsEndTurnGate=false,
                        ErrorCode="",OrderRows=1,VerifiedActions=1,Delivery=delivery,
                        Observation=new{GameId="g302",LoadId="l302",Turn=63,EmpireIndex=3,InputFrame=857,ReturnedFrame=860,ActionIds=new[]{"tb_302"}}});
                    C(TradeAnnexReceipt(stub with{Primary=primary,Body=body},tool,inc),"LuxurySharedSkip.FullReceipt");

                    // 2. ClockedTradeResult accepts final trade_buy with turn-response clock and optional tactical expiry, rejects tampering.
                    string stem="\n\n[T63 E3 turn response ";
                    string priorMsg="prior body"+stem+"43/80] 38 response(s) left including this one. Tactical instructions from frames before T63 E3 F854 have expired. Check current controls before acting.";
                    string clockTick=stem+"44/80] 37 response(s) left including this one.";
                    string clockExpired=clockTick+" Tactical instructions from frames before T63 E3 F860 have expired. Check current controls before acting.";
                    var src=Data(new{Turn=63,EmpireIndex=3,Round=43,SubPhaseIndex=1,PhaseKind="Interactive",CallIndexWithinTurn=43,
                        CallSequence=141,ServedModel="m302",RequestedModel="m302",Succeeded=true,ParseSucceeded=true,WireMatches=true,HttpStatusCode=200,
                        StreamRequested=false,SseChunkCount=0,FinishReason="tool_calls",TimestampUtc=Time(false).AddSeconds(-1).ToString("O"),
                        TotalElapsedMs=50,PromptTokens=100,CompletionTokens=10,
                        ReturnedToolDigests=new[]{ToolDigest("tb_302","trade_buy",args.GetRawText())}});
                    var dst=Data(new{Turn=63,EmpireIndex=3,Round=44,SubPhaseIndex=1,PhaseKind="Interactive",CallIndexWithinTurn=44,
                        CallSequence=142,ServedModel="m302",RequestedModel="m302",Succeeded=true,ParseSucceeded=true,WireMatches=true,HttpStatusCode=200,
                        StreamRequested=false,SseChunkCount=0,FinishReason="tool_calls",TimestampUtc=Time(true).AddSeconds(2).ToString("O"),
                        TotalElapsedMs=50,PromptTokens=100,CompletionTokens=10,ReturnedToolDigests=new[]{Digest("next")}});
                    J SentDoc(string p)=>Data(new{messages=new object[]{new{role="user",content="start"},new{role="tool",tool_call_id="prev",content=p}}});
                    J NextDoc(string wire)=>Data(new{messages=new object[]{new{role="user",content="start"},
                        new{role="assistant",tool_calls=new[]{new{id="tb_302",type="function",function=new{name="trade_buy",arguments=args.GetRawText()}}}},
                        new{role="tool",tool_call_id="tb_302",content=wire}}});
                    var rowPlain=Data(new{role="tool",tool_call_id="tb_302",content=body+clockTick});
                    var rowExpired=Data(new{role="tool",tool_call_id="tb_302",content=body+clockExpired});
                    var rowBadTick=Data(new{role="tool",tool_call_id="tb_302",content=body+stem+"45/80] 36 response(s) left including this one."});
                    var rowBadFrame=Data(new{role="tool",tool_call_id="tb_302",content=body+clockTick+" Tactical instructions from frames before T63 E3 F859 have expired. Check current controls before acting."});
                    C(ClockedTradeResult(src,dst,[src,dst],SentDoc(priorMsg),NextDoc(body+clockTick),[tool],tool,[rowPlain],body,80),"ClockedTrade.PlainTick");
                    C(ClockedTradeResult(src,dst,[src,dst],SentDoc(priorMsg),NextDoc(body+clockExpired),[tool],tool,[rowExpired],body,80),"ClockedTrade.ExpiredTick");
                    C(!ClockedTradeResult(src,dst,[src,dst],SentDoc(priorMsg),NextDoc(rowBadTick.S("content")),[tool],tool,[rowBadTick],body,80),"ClockedTrade.WrongTickRejected");
                    C(!ClockedTradeResult(src,dst,[src,dst],SentDoc(priorMsg),NextDoc(rowBadFrame.S("content")),[tool],tool,[rowBadFrame],body,80),"ClockedTrade.WrongExpiryFrameRejected");
                }
            }
        }

        // 3. CatalogBuyoutNotice verifies leading pre-read simultaneous cash notice (including 4+ cities with N/N estimates shown) and trailing-only framed buyouts.
        {
            decimal preCash=3995.468m,paid=994m,postCash=3001.468m;
            decimal preNet=1090.136m;
            DateTimeOffset T(bool post)=>DateTimeOffset.UnixEpoch.AddMinutes(post?21:20);
            J View(bool post){
                decimal funds=post?postCash:preCash;
                var built=post?new object[]{new{DefinitionName="Infrastructure_PublicOrder_Family04_01"}}:Array.Empty<object>();
                object MakeCity(int id,string nm,int tile,int qid,decimal qcost,bool primary){
                    return new{SettlementGuid=id,OwnerEmpireIndex=2,Status="City",Name=nm,IsAbleToProduce=true,TileIndex=tile,
                        Column=tile%76,Row=tile/76,BuiltInfrastructuresObserved=true,BuiltInfrastructures=primary?built:Array.Empty<object>(),
                        ObservedConstructionQueueLength=1,
                        ConstructionQueue=new[]{new{DefinitionName="Extension_Base_PublicOrder",ConstructionId=qid,QueueIndex=0,
                            Category="ExtensionDistrict",FailureFlags="None",TargetColumn=10,TargetRow=6,TargetTileIndex=466,
                            BuyoutMoneyExact=qcost,BuyoutMoneyCost=qcost,
                            Presentation=new{MoneyAllowed=true,MoneyAffordable=funds>=qcost,InfluenceAllowed=false,PopulationAllowed=false,Frozen=false,FailureFlags="None"}}},
                        AvailableConstructions=primary && !post
                            ?new object[]{new{DefinitionName="Infrastructure_PublicOrder_Family04_01",Category="SettlementImprovement",
                                IsAvailable=true,IsPositionable=false,OrderMoneyBuyoutExact=994m}}
                            :Array.Empty<object>(),
                        LiveMeasures=new{ExactYields=new{Population=14,Industry=50,StabilityTarget=80},Growth=new{Net=5}}};
                }
                return Data(new{Meta=new{Turn=64,EmpireIndex=2,EmpireGuid=602,NumberOfMajorEmpires=4,IsAlive=true,GameId="g302",LoadId="l302",
                    WorldWidth=76,WorldHeight=43,WorldWrap=true,SeatObservationSequence=post?151:150,SandboxFrame=post?1132:1129,
                    CapturedAtUtc=T(post).ToString("O"),BridgeVersion="0.6.20"},
                    UnavailableSections=Array.Empty<int>(),
                    Economy=new{MoneyStockExact=funds,MoneyStock=(float)funds,FixedPointScale=1000,MoneyStockRaw=(int)(funds*1000),
                        MoneyNetExact=preNet,MoneyNet=(float)preNet,ResearchNetExact=4100m,ResearchNet=4100f},
                    Settlements=new[]{
                        MakeCity(2309,"Memphis",490,1510,3026m,false),
                        MakeCity(2942,"Thebes",500,1474,1557m,true),
                        MakeCity(3521,"Alpha",510,1478,1169m,false),
                        MakeCity(5625,"Beta",520,1092,62m,false)}});
            }
            var a=View(false);var b=View(true);
            string preForecast="- Buyout estimates F1129, each from 3995.468 Money | cityId=2309 constructionId=1510 cost 3026, 969.468 left | cityId=2942 constructionId=1474 cost 1557, 2438.468 left | cityId=3521 constructionId=1478 cost 1169, 2826.468 left | cityId=5625 constructionId=1092 cost 62, 3933.468 left | 4/4 estimates shown.";
            string postForecast="- Buyout estimates F1132, each from 3001.468 Money | cityId=2309 constructionId=1510 cost 3026, short 24.532 | cityId=2942 constructionId=1474 cost 1557, 1444.468 left | cityId=3521 constructionId=1478 cost 1169, 1832.468 left | cityId=5625 constructionId=1092 cost 62, 2939.468 left | 4/4 estimates shown.";
            string lead="- **Updated this turn** Money="+Number(preCash)+"\n"+preForecast+"\n  - *Empire Macro Shift vs previous observation `[L2.3]`*: MoneyNet `+1077.756->+1090.136/t`\n\n";
            string vm="Native completion confirmed for Infrastructure_PublicOrder_Family04_01 in settlement 2942 using Money. Native payment 994 Money, 0 Influence. Later cityId=2942 F1132 | Head [0] Extension_Base_PublicOrder Flags=None Frozen=False MoneyPrice=1557 MoneyAffordable=True Treasury=3001.468.\nOwn cityId=2942 F1129 -> F1132 | Added infrastructure Infrastructure_PublicOrder_Family04_01 | Treasury 3995.468 -> 3001.468 Money. Other changes may be included.";
            string tail="\n- **Updated this turn** Money="+Number(postCash)+"\n"+postForecast;
            string full=lead+"SUCCESS: "+vm+tail;
            string trailingOnly="SUCCESS: "+vm+tail;
            var args=Data(new{cityId="2942",item="Infrastructure_PublicOrder_Family04_01",available=true,mode="money"});
            var parms=Data(new{settlementGuid="2942",constructibleName="Infrastructure_PublicOrder_Family04_01",currency="Money"});
            var ob=new{ActionId="cat_1",OrderType="OrderBuyoutAvailableConstruction",ViewerEmpireIndex=2,Turn=64,GameId="g302",LoadId="l302",
                SettlementGuid=2942,ConstructionId=9911,DefinitionName="Infrastructure_PublicOrder_Family04_01",Completed=true,HasBeenBoughtOut=true,
                OrderCurrencyType="Money",HasBeenBuyWith="Money",FailureFlags="None",TileIndex=(int?)null,Project=(string?)null,
                MoneyPaidExact=paid,InfluencePaidExact=0m,PopulationInvested=(int?)null,CompletionMoneyPaidExact=(decimal?)null,CompletionPopulationInvestedExact=(decimal?)null};
            var row=Data(new{ActionId="cat_1",ToolCallId="cat_1",ActionType="buyout_available_construction",OrderType="OrderBuyoutAvailableConstruction",
                Turn=64,EmpireIndex=2,Round=12,SubPhaseIndex=1,ReceiptId="rc_cat_1",Parameters=parms,Succeeded=true,IsTimeout=false,
                OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,OutcomeKind=1,Outcome="Applied",
                EngineFailureFlags=Array.Empty<string>(),FailureCode=(string?)null,VerificationMessage=vm,ObservedBuyout=ob});
            J MakeTool(string text,bool withOrderText,bool withLead=true)=>Data(new{Turn=64,EmpireIndex=2,Round=12,ProviderCallSequence=184,ToolName="city_buyout",
                ToolCallId="cat_1",ReceiptId="rc_cat_1",ArgumentsJson=args.GetRawText(),Succeeded=true,PendingVerification=false,IsEndTurnGate=false,
                ErrorCode="",OrderRows=1,VerifiedActions=1,
                Observation=new{GameId="g302",LoadId="l302",Turn=64,EmpireIndex=2,InputFrame=1129,ReturnedFrame=1132,
                    Input=new{UnavailableSections=Array.Empty<int>()},Returned=new{UnavailableSections=Array.Empty<int>()},ActionIds=new[]{"cat_1"}},
                Delivery=withOrderText
                    ?(withLead
                        ?(object)new{Schema=1,InputFrame=1129,ReturnedFrame=1132,InputObservation=150,ReturnedObservation=151,
                            InputCapturedAtUtc=T(false).ToString("O"),ReturnedCapturedAtUtc=T(true).ToString("O"),
                            BodySha256=Digest(text),BodyChars=text.Length,
                            OrderText=new{Schema=1,Action="buyout_available_construction",
                                Leading=new{Chars=lead.Length,Sha256=Digest(lead)},
                                Reply=new{Chars=("SUCCESS: "+vm).Length,Sha256=Digest("SUCCESS: "+vm)},
                                Trailing=new{Chars=tail.Length,Sha256=Digest(tail)}}}
                        :(object)new{Schema=1,InputFrame=1129,ReturnedFrame=1132,InputObservation=150,ReturnedObservation=151,
                            InputCapturedAtUtc=T(false).ToString("O"),ReturnedCapturedAtUtc=T(true).ToString("O"),
                            BodySha256=Digest(text),BodyChars=text.Length,
                            OrderText=new{Schema=1,Action="buyout_available_construction",
                                Reply=new{Chars=("SUCCESS: "+vm).Length,Sha256=Digest("SUCCESS: "+vm)},
                                Trailing=new{Chars=tail.Length,Sha256=Digest(tail)}}})
                    :new{Schema=1,InputFrame=1129,ReturnedFrame=1132,InputObservation=150,ReturnedObservation=151,
                        InputCapturedAtUtc=T(false).ToString("O"),ReturnedCapturedAtUtc=T(true).ToString("O"),
                        BodySha256=Digest(text),BodyChars=text.Length}});
            var w=new ActionWitness(64,2,1,12,1132,"buyout_available_construction","OrderBuyoutAvailableConstruction",parms,args,a,b,full,null){Primary=row,ExactReceiver=185};
            var cash=CashEvidence(w,row);
            C(cash!=null,"CatalogBuyout.CashEvidenceBound");
            if(cash!=null){
                C(CatalogBuyoutNotice(w,row,MakeTool(full,false),0,1,cash,1129,out var c1)=="SUCCESS: "+vm+tail && !c1,"CatalogBuyout.LegacyUnframedPositive");
                C(CatalogBuyoutNotice(w,row,MakeTool(full,true,true),0,1,cash,1129,out var c2)=="SUCCESS: "+vm+tail && !c2,"CatalogBuyout.FramedPositive");
                C(CatalogBuyoutNotice(w with{Body=trailingOnly},row,MakeTool(trailingOnly,true,false),0,1,cash,1129,out var c3)==trailingOnly && !c3,"CatalogBuyout.FramedTrailingOnlyPositive");
                string badLead=lead.Replace(Number(preCash),"3990.000");
                string badFull=badLead+"SUCCESS: "+vm+tail;
                C(CatalogBuyoutNotice(w with{Body=badFull},row,MakeTool(badFull,false),0,1,cash,1129,out _)==null,"CatalogBuyout.WrongPreCashRejected");
                string badPostFrame=lead.Replace("F1129","F1132")+"SUCCESS: "+vm+tail;
                C(CatalogBuyoutNotice(w with{Body=badPostFrame},row,MakeTool(badPostFrame,false),0,1,cash,1129,out _)==null,"CatalogBuyout.PostFrameInLeadingRejected");
            }
        }
    }
}
