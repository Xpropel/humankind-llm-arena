using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void LiveTransfer303Controls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        static J Data(object value)=>JsonSerializer.SerializeToElement(value);
        void C(bool pass,string id)=>check(pass,"LiveTransfer303."+id);

        // 1. Repeatable_Food 5-city receipt accepts 5/5 DetailedTradeForecast while FoodForecast stays <=3 strict.
        {
            decimal pre=4926.889m,paid=310m,post=4616.889m;
            DateTimeOffset T(bool p)=>DateTimeOffset.UnixEpoch.AddMinutes(p?5:4);
            J View(bool p){
                decimal cash=p?post:pre;
                object MakeCity(int id,string nm,int tile,bool target,int qid,decimal qcost){
                    var q=target && !p
                        ?new object[]{
                            new{DefinitionName="Repeatable_Food",ConstructionId=1830,QueueIndex=0,Category="Repeatable",
                                FailureFlags="None",TargetColumn=-1,TargetRow=-1,TargetTileIndex=-1,
                                BuyoutMoneyExact=paid,BuyoutMoneyCost=paid,
                                Presentation=new{MoneyAllowed=true,MoneyAffordable=true,InfluenceAllowed=false,PopulationAllowed=false,Frozen=false,FailureFlags="None"}},
                            new{DefinitionName="Infrastructure_Science_Family01_02",ConstructionId=1759,QueueIndex=1,Category="SettlementImprovement",
                                FailureFlags="None",TargetColumn=-1,TargetRow=-1,TargetTileIndex=-1,
                                BuyoutMoneyExact=2254m,BuyoutMoneyCost=2254m,
                                Presentation=new{MoneyAllowed=true,MoneyAffordable=true,InfluenceAllowed=false,PopulationAllowed=false,Frozen=false,FailureFlags="None"}}}
                        :new object[]{
                            new{DefinitionName="Infrastructure_Science_Family01_02",ConstructionId=qid,QueueIndex=0,Category="SettlementImprovement",
                                FailureFlags="None",TargetColumn=-1,TargetRow=-1,TargetTileIndex=-1,
                                BuyoutMoneyExact=qcost,BuyoutMoneyCost=qcost,
                                Presentation=new{MoneyAllowed=true,MoneyAffordable=cash>=qcost,InfluenceAllowed=false,PopulationAllowed=false,Frozen=false,FailureFlags="None"}}};
                    var statuses=target && p
                        ?new object[]{new{DefinitionName="Status_City_RepeatableFood",CategoryName="StatusCategory_City_RepeatableFood",
                            State="Running",TurnWhenApplied=71,InitialDuration=2,RemainingTurns=2}}
                        :Array.Empty<object>();
                    return new{SettlementGuid=id,OwnerEmpireIndex=2,Status="City",Name=nm,IsAbleToProduce=true,TileIndex=tile,
                        Column=tile%76,Row=tile/76,ObservedConstructionQueueLength=q.Length,ConstructionQueue=q,ActiveStatuses=statuses,
                        Workplaces=new[]{
                            new{WorkplaceType="Food",AssignedPopulation=14,MaxSlots=14},
                            new{WorkplaceType="Industry",AssignedPopulation=10,MaxSlots=10},
                            new{WorkplaceType="Money",AssignedPopulation=9,MaxSlots=9},
                            new{WorkplaceType="Science",AssignedPopulation=15,MaxSlots=15}},
                        UiInputs=new{AssignedPopulation=48},
                        LiveMeasures=new{ExactYields=new{Population=48m,FoodProduced=target?(p?538.56m:459.36m):120m,Industry=100m,StabilityTarget=90m},
                            Growth=new{Net=target?(p?25.553m:-51.384m):10m,Stock=15.2m}}};
                }
                return Data(new{Meta=new{Turn=71,EmpireIndex=2,EmpireGuid=602,NumberOfMajorEmpires=4,IsAlive=true,GameId="g303",LoadId="l303",
                    WorldWidth=76,WorldHeight=43,WorldWrap=true,SeatObservationSequence=p?288:287,SandboxFrame=p?1282:1279,
                    CapturedAtUtc=T(p).ToString("O"),BridgeVersion="0.6.20"},
                    UnavailableSections=Array.Empty<int>(),
                    Economy=new{MoneyStockExact=cash,MoneyStock=cash,FixedPointScale=1000,MoneyStockRaw=(int)(cash*1000),
                        InfluenceStockExact=422.428m,InfluenceStockRaw=422428,MoneyNetExact=1400m,ResearchNetExact=5000m},
                    Settlements=new[]{
                        MakeCity(2309,"Memphis",100,false,1569,1642m),
                        MakeCity(2942,"Thebes",101,false,1643,504m),
                        MakeCity(3521,"Alpha",102,false,1757,1499m),
                        MakeCity(5625,"Parisius",103,true,1759,2254m),
                        MakeCity(8265,"Hanseong",104,false,1741,1354m)}});
            }
            var a=View(false);var b=View(true);
            var ob=new{ActionId="f303",OrderType="OrderBuyoutConstructionAt",ViewerEmpireIndex=2,Turn=71,GameId="g303",LoadId="l303",
                SettlementGuid=5625,ConstructionId=1830,DefinitionName="Repeatable_Food",Completed=true,HasBeenBoughtOut=true,
                OrderCurrencyType="Money",HasBeenBuyWith="Money",FailureFlags="None",TileIndex=(int?)null,Project=(string?)null,
                MoneyPaidExact=paid,InfluencePaidExact=(decimal?)null,PopulationInvested=(int?)null,CompletionMoneyPaidExact=(decimal?)null,CompletionPopulationInvestedExact=(decimal?)null};
            string l0="SUCCESS: Native completion confirmed for Repeatable_Food in settlement 5625 using Money. Native payment 310 Money. Later cityId=5625 F1282 | Jobs assigned/slots Food 14/14, Industry 10/10, Money 9/9, Science 15/15 | Head [0] Infrastructure_Science_Family01_02 Flags=None Frozen=False MoneyPrice=2254 MoneyAffordable=True Treasury=4616.889.";
            string l1="Own cityId=5625 F1279 -> F1282 | Treasury 4926.889 -> 4616.889 Money. Other changes may be included.";
            string l2="City 5625 F1279 -> F1282 | Bought [0] Repeatable_Food (constructionId=1830) | Current [0] constructionId=1759 | Food output 459.36 -> 538.56 | Net growth -51.384 -> 25.553/t | Growth stock 15.2 -> 15.2. At F1282 Status_City_RepeatableFood is running (applied T71, 2 of 2 turns left). Other events may affect these readings.";
            string l3="- **Updated this turn** Money=4616.889";
            string l4="- Buyout estimates F1282, each from 4616.889 Money | cityId=2309 constructionId=1569 cost 1642, 2974.889 left | cityId=2942 constructionId=1643 cost 504, 4112.889 left | cityId=3521 constructionId=1757 cost 1499, 3117.889 left | cityId=5625 constructionId=1759 cost 2254, 2362.889 left | cityId=8265 constructionId=1741 cost 1354, 3262.889 left | 5/5 estimates shown.";
            string l5="  - *Affected City Shifts vs previous observation `[L2.4]`*: Parisius: FoodNet `-51.384->+25.553/t`";
            string body=string.Join("\n",l0,l1,l2,l3,l4,l5);
            var primary=Data(new{ActionId="f303",ActionType="buyout_construction",OrderType="OrderBuyoutConstructionAt",
                Succeeded=true,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,OutcomeKind=1,
                Outcome="Applied",EngineFailureFlags=Array.Empty<string>(),FailureCode=(string?)null,VerificationMessage=body[9..],ObservedBuyout=ob});
            var parms=Data(new{settlementGuid="5625",constructionIndex="0",constructionId="1830",currency="Money"});
            var args=Data(new{cityId="5625",mode="money",index=0});
            var w=new ActionWitness(71,2,1,4,1282,"buyout_construction","OrderBuyoutConstructionAt",parms,args,a,b,body,null){Primary=primary,ExactReceiver=239};
            var cp=CashEvidence(w,primary);
            C(cp!=null && FoodForecast(w,post)==null,"Food5City.ForecastRemainsStrict");
            if(cp!=null){
                C(CompleteFoodReceipt(w,cp),"Food5City.CompleteReceiptPositive");
                C(!CompleteFoodReceipt(w with{Body=body.Replace("5/5 estimates shown.","4/5 estimates shown.")},cp),"Food5City.BadCountRejected");
                C(!CompleteFoodReceipt(w with{Body=body.Replace("cost 1354, 3262.889 left","cost 1355, 3261.889 left")},cp),"Food5City.WrongPriceRejected");
            }
        }

        // 2. Framed buyout_construction with pre-read simultaneous cash notice.
        {
            decimal pre=3123.451m,paid=1161m,post=1962.451m;
            decimal preNet=1232.711m,postNet=1238.711m;
            DateTimeOffset T(bool p)=>DateTimeOffset.UnixEpoch.AddMinutes(p?16:15);
            J View(bool p){
                decimal cash=p?post:pre,net=p?postNet:preNet;
                object City(int id,string nm,int tile,bool target,int qid,decimal qcost){
                    var q=target && !p
                        ?new object[]{
                            new{DefinitionName="Extension_Base_VillageCenter",ConstructionId=1584,QueueIndex=0,Category="ExtensionDistrict",
                                FailureFlags="None",TargetColumn=21,TargetRow=1,TargetTileIndex=97,BuyoutMoneyExact=paid,BuyoutMoneyCost=paid,
                                Presentation=new{MoneyAllowed=true,MoneyAffordable=true,InfluenceAllowed=false,PopulationAllowed=false,Frozen=false,FailureFlags="None"}},
                            new{DefinitionName="Extension_Era4_MughalEmpire",ConstructionId=1585,QueueIndex=1,Category="ExtensionDistrict",
                                FailureFlags="None",TargetColumn=22,TargetRow=1,TargetTileIndex=98,BuyoutMoneyExact=2671m,BuyoutMoneyCost=2671m,
                                Presentation=new{MoneyAllowed=true,MoneyAffordable=true,InfluenceAllowed=false,PopulationAllowed=false,Frozen=false,FailureFlags="None"}}}
                        :new object[]{
                            new{DefinitionName="Extension_Era4_MughalEmpire",ConstructionId=qid,QueueIndex=0,Category="ExtensionDistrict",
                                FailureFlags="None",TargetColumn=22,TargetRow=1,TargetTileIndex=98,BuyoutMoneyExact=qcost,BuyoutMoneyCost=qcost,
                                Presentation=new{MoneyAllowed=true,MoneyAffordable=cash>=qcost,InfluenceAllowed=false,PopulationAllowed=false,Frozen=false,FailureFlags="None"}}};
                    var dist=target && p
                        ?new object[]{new{DistrictGuid=8559,DefinitionName="Extension_Base_VillageCenter",TileIndex=97,Column=21,Row=1}}
                        :Array.Empty<object>();
                    return new{SettlementGuid=id,OwnerEmpireIndex=1,Status="City",Name=nm,IsAbleToProduce=true,TileIndex=tile,
                        Column=tile%76,Row=tile/76,ObservedConstructionQueueLength=q.Length,ConstructionQueue=q,Districts=dist,
                        Workplaces=new[]{
                            new{WorkplaceType="Food",AssignedPopulation=11,MaxSlots=12},
                            new{WorkplaceType="Industry",AssignedPopulation=10,MaxSlots=10},
                            new{WorkplaceType="Money",AssignedPopulation=8,MaxSlots=8},
                            new{WorkplaceType="Science",AssignedPopulation=10,MaxSlots=11}},
                        UiInputs=new{AssignedPopulation=39},
                        LiveMeasures=new{ExactYields=new{Population=39m,Industry=target?(p?331.58m:319.78m):100m,StabilityTarget=90m},
                            Growth=new{Net=target?(p?39.262m:-4.789m):10m}}};
                }
                return Data(new{Meta=new{Turn=72,EmpireIndex=1,EmpireGuid=501,NumberOfMajorEmpires=4,IsAlive=true,GameId="g303",LoadId="l303",
                    WorldWidth=76,WorldHeight=43,WorldWrap=true,SeatObservationSequence=p?357:356,SandboxFrame=p?1820:1817,
                    CapturedAtUtc=T(p).ToString("O"),BridgeVersion="0.6.20"},
                    UnavailableSections=Array.Empty<int>(),
                    Economy=new{MoneyStockExact=cash,MoneyStock=cash,FixedPointScale=1000,MoneyStockRaw=(int)(cash*1000),
                        MoneyNetExact=net,MoneyNet=net,ResearchNetExact=2900m,ResearchNet=2900m},
                    Map=new{ExploredHexTiles=new object[]{new{TileIndex=97,Column=21,Row=1,VisibilityState="LiveVisible",
                        VisibleDistrictGuid=p?(int?)8559:null,StrategicResource=(string?)null,LuxuryResource=(string?)null}}},
                    Settlements=new[]{
                        City(2318,"Harappa",100,false,1343,1921m),
                        City(3011,"Mohenjo",101,false,1272,1201m),
                        City(4258,"Athenai",102,false,1572,270m),
                        City(6806,"Sparta",103,true,1585,2671m)}});
            }
            var a=View(false);var b=View(true);
            string lead="- **Updated this turn** Money=3123.451\n"+
                "- Buyout estimates F1817, each from 3123.451 Money | cityId=2318 constructionId=1343 cost 1921, 1202.451 left | cityId=3011 constructionId=1272 cost 1201, 1922.451 left | cityId=4258 constructionId=1572 cost 270, 2853.451 left | cityId=6806 constructionId=1584 cost 1161, 1962.451 left | 4/4 estimates shown.\n"+
                "  - *Empire Macro Shift vs previous observation `[L2.3]`*: MoneyNet `+1227.511->+1232.711/t`\n\n";
            string vm="Native completion confirmed for Extension_Base_VillageCenter in settlement 6806 using Money. Native payment 1161 Money. Later cityId=6806 F1820 | Jobs assigned/slots Food 11/12, Industry 10/10, Money 8/8, Science 10/11 | Head [0] Extension_Era4_MughalEmpire Flags=None Frozen=False MoneyPrice=2671 MoneyAffordable=False Treasury=1962.451.\n"+
                "Own cityId=6806 F1817 -> F1820 | District (21,1) now Extension_Base_VillageCenter | Purchased constructionId=1584 districtId=8559 | Treasury 3123.451 -> 1962.451 Money. Other changes may be included.";
            string tail="\n- **Updated this turn** Money=1962.451\n"+
                "- Buyout estimates F1820, each from 1962.451 Money | cityId=2318 constructionId=1343 cost 1921, 41.451 left | cityId=3011 constructionId=1272 cost 1201, 761.451 left | cityId=4258 constructionId=1572 cost 270, 1692.451 left | cityId=6806 constructionId=1585 cost 2671, short 708.549 | 4/4 estimates shown.\n"+
                "  - *Affected City Shifts vs previous observation `[L2.4]`*: Sparta: FoodNet `-4.789->+39.262/t`, Ind `319.78->331.58/t`\n"+
                "  - *Empire Macro Shift vs previous observation `[L2.3]`*: MoneyNet `+1232.711->+1238.711/t`";
            string body=lead+"SUCCESS: "+vm+tail;
            var ob=new{ActionId="b303",OrderType="OrderBuyoutConstructionAt",ViewerEmpireIndex=1,Turn=72,GameId="g303",LoadId="l303",
                SettlementGuid=6806,ConstructionId=1584,DefinitionName="Extension_Base_VillageCenter",Completed=true,HasBeenBoughtOut=true,
                OrderCurrencyType="Money",HasBeenBuyWith="Money",FailureFlags="None",TileIndex=97,Project=(string?)null,
                MoneyPaidExact=paid,InfluencePaidExact=(decimal?)null,PopulationInvested=(int?)null,CompletionMoneyPaidExact=(decimal?)null,CompletionPopulationInvestedExact=(decimal?)null};
            var primary=Data(new{ActionId="b303",ActionType="buyout_construction",OrderType="OrderBuyoutConstructionAt",
                Succeeded=true,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,OutcomeKind=1,
                Outcome="Applied",EngineFailureFlags=Array.Empty<string>(),FailureCode=(string?)null,VerificationMessage=vm,ObservedBuyout=ob});
            var parms=Data(new{settlementGuid="6806",constructionIndex="0",constructionId="1584",currency="Money"});
            var args=Data(new{cityId="6806",mode="money",index=0});
            J MakeTool(string text,string leadText,bool withOrderText)=>Data(new{Turn=72,EmpireIndex=1,Round=5,ProviderCallSequence=303,ToolName="city_buyout",
                ToolCallId="b303",ReceiptId="rc_b303",ArgumentsJson=args.GetRawText(),Succeeded=true,PendingVerification=false,IsEndTurnGate=false,
                ErrorCode="",OrderRows=1,VerifiedActions=1,
                Observation=new{GameId="g303",LoadId="l303",Turn=72,EmpireIndex=1,InputFrame=1817,ReturnedFrame=1820,
                    Input=new{UnavailableSections=Array.Empty<int>()},Returned=new{UnavailableSections=Array.Empty<int>()},ActionIds=new[]{"b303"}},
                Delivery=withOrderText
                    ?(object)new{Schema=1,InputFrame=1817,ReturnedFrame=1820,InputObservation=356,ReturnedObservation=357,
                        InputCapturedAtUtc=T(false).ToString("O"),ReturnedCapturedAtUtc=T(true).ToString("O"),
                        BodySha256=Digest(text),BodyChars=text.Length,
                        OrderText=new{Schema=1,Action="buyout_construction",
                            Leading=new{Chars=leadText.Length,Sha256=Digest(leadText)},
                            Reply=new{Chars=("SUCCESS: "+vm).Length,Sha256=Digest("SUCCESS: "+vm)},
                            Trailing=new{Chars=tail.Length,Sha256=Digest(tail)}}}
                    :new{Schema=1,InputFrame=1817,ReturnedFrame=1820,InputObservation=356,ReturnedObservation=357,
                        InputCapturedAtUtc=T(false).ToString("O"),ReturnedCapturedAtUtc=T(true).ToString("O"),
                        BodySha256=Digest(text),BodyChars=text.Length}});
            var w=new ActionWitness(72,1,1,5,1820,"buyout_construction","OrderBuyoutConstructionAt",parms,args,a,b,body,null){Primary=primary,ExactReceiver=304};
            var cp=CashEvidence(w,primary);
            C(cp!=null,"FramedPreReadCash.CashBound");
            if(cp!=null){
                string suffix=" | Purchased constructionId=1584 districtId=8559";
                C(BoundBuyoutNotice(w,MakeTool(body,lead,true),cp,1817,suffix)=="SUCCESS: "+vm+tail,"FramedPreReadCash.Positive");
                C(BoundBuyoutNotice(w with{ExactReceiver=0},MakeTool(body,lead,true),cp,1817,suffix)==null,"FramedPreReadCash.NoReceiverRejected");
                C(BoundBuyoutNotice(w,MakeTool(body,lead,false),cp,1817,suffix)==null,"FramedPreReadCash.UnframedRejected");
                string badCashLead=lead.Replace("3123.451","3100.000");
                string badCashBody=badCashLead+"SUCCESS: "+vm+tail;
                C(BoundBuyoutNotice(w with{Body=badCashBody},MakeTool(badCashBody,badCashLead,true),cp,1817,suffix)==null,"FramedPreReadCash.WrongPreCashRejected");
                string postFrameLead=lead.Replace("F1817","F1820");
                string postFrameBody=postFrameLead+"SUCCESS: "+vm+tail;
                C(BoundBuyoutNotice(w with{Body=postFrameBody},MakeTool(postFrameBody,postFrameLead,true),cp,1817,suffix)==null,"FramedPreReadCash.PostFrameRejected");
            }
        }

        // 3. AttachmentWithUpdates: 5 cities + TenetMacro + Era Star Earned, and Era 6 shared-project skip + no threshold listed.
        {
            DateTimeOffset T(bool p)=>DateTimeOffset.UnixEpoch.AddMinutes(p?26:25);
            J MakeAttachView(bool p,bool era6Shared){
                int era=era6Shared?6:5;
                int req=era6Shared?0:7;
                int earned=era6Shared?6:(p?8:7);
                int tier=era6Shared?0:(p?1:0);
                decimal score=era6Shared?(p?26m:25m):(p?37m:36m);
                decimal next=era6Shared?33m:(p?44m:37m);
                decimal fame=era6Shared?18000m:(p?13505m:13395m);
                decimal inf=p?422.428m:1178.428m;
                decimal cash=4102.844m;
                decimal mNet=p?1444.998m:1430.104m;
                decimal sNet=p?5441.986m:5385.138m;
                object QCity(int id,string nm,int tile,int qid,decimal? cost,bool shared,bool target){
                    return new{SettlementGuid=id,OwnerEmpireIndex=2,Status="City",Name=nm,IsAbleToProduce=true,TileIndex=tile,
                        Column=tile%76,Row=tile/76,StabilityTarget=100m,
                        Workplaces=new[]{
                            new{WorkplaceType="Food",AssignedPopulation=15,MaxSlots=16},
                            new{WorkplaceType="Industry",AssignedPopulation=18,MaxSlots=19},
                            new{WorkplaceType="Money",AssignedPopulation=5,MaxSlots=11},
                            new{WorkplaceType="Science",AssignedPopulation=16,MaxSlots=18}},
                        UiInputs=new{AssignedPopulation=54},
                        ObservedConstructionQueueLength=1,
                        ConstructionQueue=new[]{new{
                            DefinitionName=shared?"Extension_ArtificialWonderParticipation_Era6_ChristTheRedeemer":"Infrastructure_PublicOrder_Family06_01",
                            ConstructionId=qid,QueueIndex=0,
                            Category=shared?"EmpireWideConstructionParticipation":"SettlementImprovement",
                            FailureFlags="None",TargetColumn=-1,TargetRow=-1,TargetTileIndex=-1,
                            BuyoutMoneyExact=cost,BuyoutMoneyCost=cost,
                            Presentation=new{MoneyAllowed=!shared,MoneyAffordable=!shared && cost<=cash,InfluenceAllowed=false,PopulationAllowed=false,Frozen=false,FailureFlags="None"}}},
                        LiveMeasures=new{ExactYields=new{Population=20m,Industry=target?(p?821.94m:804.84m):200m,StabilityTarget=100m},
                            Growth=new{Net=target?(p?106.058m:76.426m):20m}}};
                }
                var list=new List<object>{
                    QCity(2309,"Memphis",100,1567,era6Shared?(decimal?)null:2254m,era6Shared,false),
                    QCity(2942,"Thebes",101,1642,717m,false,true),
                    QCity(3521,"Alpha",102,1757,2254m,false,false),
                    QCity(5625,"Parisius",103,1646,917m,false,false),
                    QCity(8265,"Hanseong",104,1741,2543m,false,false)};
                if(!p)list.Add(new{SettlementGuid=8849,OwnerEmpireIndex=2,Status="Camp",Name="OutpostX",IsAbleToProduce=true,TileIndex=105,
                    Column=105%76,Row=105/76,ObservedConstructionQueueLength=0,ConstructionQueue=Array.Empty<object>()});
                return Data(new{Meta=new{Turn=70,EmpireIndex=2,EmpireGuid=602,NumberOfMajorEmpires=4,IsAlive=true,GameId="g303",LoadId="l303",
                    WorldWidth=76,WorldHeight=43,WorldWrap=true,SeatObservationSequence=p?235:232,SandboxFrame=p?1107:1104,
                    CapturedAtUtc=T(p).ToString("O"),BridgeVersion="0.6.20",OwnFame=fame,OwnFameExact=fame},
                    UnavailableSections=Array.Empty<int>(),
                    EraAndCulture=new{CurrentEraIndex=era,EraStarsEarned=earned,EraStarsRequired=req,
                        EraStars=new[]{new{DefinitionName="Fame_EraStar_Expansionist",LocalizedName="Expansionist Stars",
                            Orientation="Expansionist",UnlockedLevel=tier,MaxLevel=3,CurrentScoreExact=score,NextThresholdExact=next}}},
                    Economy=new{MoneyStockExact=cash,MoneyStock=cash,FixedPointScale=1000,MoneyStockRaw=(int)(cash*1000),
                        InfluenceStockExact=inf,InfluenceStock=inf,InfluenceStockRaw=(int)(inf*1000),
                        MoneyNetExact=mNet,MoneyNet=mNet,ResearchNetExact=sNet,ResearchNet=sNet,
                        MoneyBreakdown=new[]{new{Label="Settlement",GainExact=mNet}}},
                    Settlements=list});
            }
            var link=new AttachmentLink("2942","8849",134,101,105,76,"Influence",756m,[10],[10,134]);
            // Case A: 5 cities + TenetMacro + Era Star Earned
            {
                var a=MakeAttachView(false,false);var b=MakeAttachView(true,false);
                string header="- **Updated this turn** Money=4102.844\n"+
                    "- Buyout estimates F1104, each from 4102.844 Money | cityId=2309 constructionId=1567 cost 2254, 1848.844 left | cityId=2942 constructionId=1642 cost 717, 3385.844 left | cityId=3521 constructionId=1757 cost 2254, 1848.844 left | cityId=5625 constructionId=1646 cost 917, 3185.844 left | cityId=8265 constructionId=1741 cost 2543, 1559.844 left | 5/5 estimates shown.\n"+
                    "  - *Empire Macro Shift vs previous observation `[L2.3]`*: MoneyNet `+1419.016->+1430.104/t`\n\n";
                string vm="Outpost 8849 in territory 134 joined city 2942. Stability target 100 -> 100. Influence 1178.428 -> 422.428, Money 4102.844 -> 4102.844 (all balance changes). Attachment quote F1104 was 756 Influence. At F1107 the administrative center is (29,1), city center (25,1). Later cityId=2942 F1107 | Jobs assigned/slots Food 15/16, Industry 18/19, Money 5/11, Science 16/18 | Head [0] Infrastructure_PublicOrder_Family06_01 Flags=None Frozen=False MoneyPrice=717 MoneyAffordable=True Treasury=4102.844.\n"+
                    "- **[ERA STAR PROGRESS]**: Expansionist Stars `36 -> 37/44` (need `+7` L0->L1/3) | EraStars=`8/7` (live anytime via `view_panel(tab=\"cultures\")`).\n"+
                    "- **[ERA STAR EARNED]**: Era Stars `7 -> 8/7`, Fame `13395 -> 13505`.";
                string tail="\n- **Updated this turn** Influence=422.428, Fame=13505, Era=5, Stars=8/7\n"+
                    "  - *Affected City Shifts vs previous observation `[L2.4]`*: Thebes: FoodNet `+76.426->+106.058/t`, Ind `804.84->821.94/t`\n"+
                    "  - *Empire Macro Shift vs previous observation `[L2.3]`*: MoneyNet `+1430.104->+1444.998/t`, SciNet `+5385.138->+5441.986/t`";
                string body=header+"SUCCESS: "+vm+tail;
                var pRow=Data(new{ActionId="att_a",ActionType="attach_territory_to_city",OrderType="OrderAttachTerritoryToCity",
                    Succeeded=true,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,OutcomeKind=1,
                    Outcome="Applied",EngineFailureFlags=Array.Empty<string>(),FailureCode=(string?)null,VerificationMessage=vm});
                var args=Data(new{cityId="2942",outpostId="8849"});
                J ToolFor(string txt)=>Data(new{Turn=70,EmpireIndex=2,Round=12,ProviderCallSequence=189,ToolName="attach_outpost",
                    ToolCallId="att_a",ReceiptId="rc_att_a",ArgumentsJson=args.GetRawText(),Succeeded=true,PendingVerification=false,IsEndTurnGate=false,
                    ErrorCode="",OrderRows=1,VerifiedActions=1,
                    Delivery=new{Schema=1,InputFrame=1104,ReturnedFrame=1107,InputObservation=232,ReturnedObservation=235,
                        InputCapturedAtUtc=T(false).ToString("O"),ReturnedCapturedAtUtc=T(true).ToString("O"),
                        BodySha256=Digest(txt),BodyChars=txt.Length}});
                var w=new ActionWitness(70,2,1,12,1107,"attach_territory_to_city","OrderAttachTerritoryToCity",Data(new{}),args,a,b,body,null){Primary=pRow,ExactReceiver=190};
                C(AttachmentWithUpdates(w,ToolFor(body),link),"Attach303.StarEarnedPositive");
                string badFame=body.Replace("Fame=13505","Fame=13506");
                C(!AttachmentWithUpdates(w with{Body=badFame},ToolFor(badFame),link),"Attach303.WrongUpdateFameRejected");
                string badMacro=body.Replace("+1419.016->+1430.104/t","+1419.016->+1430.105/t");
                C(!AttachmentWithUpdates(w with{Body=badMacro},ToolFor(badMacro),link),"Attach303.WrongTenetMacroRejected");

                // ClockedAttachResult: final attach_outpost with deterministic unmounted-tool palette + turn-response clock.
                string stem="\n\n[T70 E2 turn response ";
                string priorMsg="prior body"+stem+"12/80] 69 response(s) left including this one.";
                string palette="\n[Dynamic Palette Update \u2014 Unmounted Action Tool(s) After Mid-Turn State Change: `upgrade_outpost` (`NoAffordableEvolvableOutpost`), `attach_outpost` (`RequiresBothCityAndCompletedOutpost`) (live palette tracks current Influence/Money/MP/targets rather than turn-start HUD labels)]";
                string tick13=stem+"13/80] 68 response(s) left including this one.";
                string[] oldTools=["view_panel","upgrade_outpost","attach_outpost","end_turn"];
                string[] newTools=["view_panel","end_turn"];
                object[] Menu(string[] names)=>names.Select(n=>(object)new{type="function",function=new{name=n}}).ToArray();
                var srcCall=Data(new{Turn=70,EmpireIndex=2,Round=12,SubPhaseIndex=1,PhaseKind="Interactive",CallIndexWithinTurn=12,
                    CallSequence=189,ServedModel="m303",RequestedModel="m303",Succeeded=true,ParseSucceeded=true,WireMatches=true,HttpStatusCode=200,
                    StreamRequested=false,SseChunkCount=0,FinishReason="tool_calls",TimestampUtc=T(false).AddSeconds(-1).ToString("O"),
                    TotalElapsedMs=50,PromptTokens=100,CompletionTokens=10,ActiveTools=oldTools,
                    ReturnedToolDigests=new[]{ToolDigest("att_a","attach_outpost",args.GetRawText())}});
                J DstCall(string reason)=>Data(new{Turn=70,EmpireIndex=2,Round=13,SubPhaseIndex=1,PhaseKind="Interactive",CallIndexWithinTurn=13,
                    CallSequence=193,ServedModel="m303",RequestedModel="m303",Succeeded=true,ParseSucceeded=true,WireMatches=true,HttpStatusCode=200,
                    StreamRequested=false,SseChunkCount=0,FinishReason="tool_calls",TimestampUtc=T(true).AddSeconds(2).ToString("O"),
                    TotalElapsedMs=50,PromptTokens=100,CompletionTokens=10,ActiveTools=newTools,
                    ExcludedTools=new{upgrade_outpost="NoAffordableEvolvableOutpost",attach_outpost=reason},
                    ReturnedToolDigests=new[]{Digest("next")}});
                var dstOk=DstCall("RequiresBothCityAndCompletedOutpost");
                var dstBadReason=DstCall("OtherReason");
                var sentDoc=Data(new{tools=Menu(oldTools),messages=new object[]{new{role="user",content="start"},new{role="tool",tool_call_id="prev",content=priorMsg}}});
                J NextDoc(string wire,string[] menu)=>Data(new{tools=Menu(menu),messages=new object[]{new{role="user",content="start"},
                    new{role="assistant",tool_calls=new[]{new{id="att_a",type="function",function=new{name="attach_outpost",arguments=args.GetRawText()}}}},
                    new{role="tool",tool_call_id="att_a",content=wire}}});
                var okWire=body+palette+tick13;
                var rowOk=Data(new{role="tool",tool_call_id="att_a",content=okWire});
                var badTickWire=body+palette+stem+"14/80] 67 response(s) left including this one.";
                var rowBadTick=Data(new{role="tool",tool_call_id="att_a",content=badTickWire});
                var attTool=ToolFor(body);
                C(ClockedAttachResult(srcCall,dstOk,[srcCall,dstOk],sentDoc,NextDoc(okWire,newTools),[attTool],attTool,[rowOk],body,80),"ClockedAttach.PaletteAndTickPositive");
                C(!ClockedAttachResult(srcCall,dstBadReason,[srcCall,dstBadReason],sentDoc,NextDoc(okWire,newTools),[attTool],attTool,[rowOk],body,80),"ClockedAttach.BadReasonRejected");
                C(!ClockedAttachResult(srcCall,dstOk,[srcCall,dstOk],sentDoc,NextDoc(okWire,oldTools),[attTool],attTool,[rowOk],body,80),"ClockedAttach.MenuMismatchRejected");
                C(!ClockedAttachResult(srcCall,dstOk,[srcCall,dstOk],sentDoc,NextDoc(badTickWire,newTools),[attTool],attTool,[rowBadTick],body,80),"ClockedAttach.BadTickRejected");
            }
            // Case B: Era 6 with EmpireWideConstructionParticipation skip + no threshold listed
            {
                var a=MakeAttachView(false,true);var b=MakeAttachView(true,true);
                string header="- **Updated this turn** Money=4102.844\n"+
                    "- Buyout estimates F1104, each from 4102.844 Money | cityId=2942 constructionId=1642 cost 717, 3385.844 left | cityId=3521 constructionId=1757 cost 2254, 1848.844 left | cityId=5625 constructionId=1646 cost 917, 3185.844 left | cityId=8265 constructionId=1741 cost 2543, 1559.844 left | 4/4 estimates shown.\n"+
                    "  - *Empire Macro Shift vs previous observation `[L2.3]`*: MoneyNet `+1419.016->+1430.104/t`\n\n";
                string vm="Outpost 8849 in territory 134 joined city 2942. Stability target 100 -> 100. Influence 1178.428 -> 422.428, Money 4102.844 -> 4102.844 (all balance changes). Attachment quote F1104 was 756 Influence. At F1107 the administrative center is (29,1), city center (25,1). Later cityId=2942 F1107 | Jobs assigned/slots Food 15/16, Industry 18/19, Money 5/11, Science 16/18 | Head [0] Infrastructure_PublicOrder_Family06_01 Flags=None Frozen=False MoneyPrice=717 MoneyAffordable=True Treasury=4102.844.\n"+
                    "- **[ERA STAR PROGRESS]**: Expansionist Stars `25 -> 26/33` (need `+7` L0/3) | EraStars=`6 earned (no threshold listed)` (live anytime via `view_panel(tab=\"cultures\")`).";
                string tail="\n- **Updated this turn** Influence=422.428\n"+
                    "  - *Affected City Shifts vs previous observation `[L2.4]`*: Thebes: FoodNet `+76.426->+106.058/t`, Ind `804.84->821.94/t`\n"+
                    "  - *Empire Macro Shift vs previous observation `[L2.3]`*: MoneyNet `+1430.104->+1444.998/t`, SciNet `+5385.138->+5441.986/t`";
                string body=header+"SUCCESS: "+vm+tail;
                var pRow=Data(new{ActionId="att_b",ActionType="attach_territory_to_city",OrderType="OrderAttachTerritoryToCity",
                    Succeeded=true,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,OutcomeKind=1,
                    Outcome="Applied",EngineFailureFlags=Array.Empty<string>(),FailureCode=(string?)null,VerificationMessage=vm});
                var args=Data(new{cityId="2942",outpostId="8849"});
                J ToolFor(string txt)=>Data(new{Turn=70,EmpireIndex=2,Round=12,ProviderCallSequence=189,ToolName="attach_outpost",
                    ToolCallId="att_b",ReceiptId="rc_att_b",ArgumentsJson=args.GetRawText(),Succeeded=true,PendingVerification=false,IsEndTurnGate=false,
                    ErrorCode="",OrderRows=1,VerifiedActions=1,
                    Delivery=new{Schema=1,InputFrame=1104,ReturnedFrame=1107,InputObservation=232,ReturnedObservation=235,
                        InputCapturedAtUtc=T(false).ToString("O"),ReturnedCapturedAtUtc=T(true).ToString("O"),
                        BodySha256=Digest(txt),BodyChars=txt.Length}});
                var w=new ActionWitness(70,2,1,12,1107,"attach_territory_to_city","OrderAttachTerritoryToCity",Data(new{}),args,a,b,body,null){Primary=pRow,ExactReceiver=190};
                C(AttachmentWithUpdates(w,ToolFor(body),link),"Attach303.Era6SharedSkipPositive");
                C(!AttachmentWithUpdates(w with{Before=edit(a,n=>n["Settlements"]![0]!["ConstructionQueue"]![0]!["BuyoutMoneyExact"]=0)},ToolFor(body),link),"Attach303.CorruptSharedRejected");
            }
        }

        // 4. First strategic 0->1 with 6 cities (FullStrategicReport).
        {
            decimal quote=110m,pre=2422.646m,post=2312.646m,netA=2256.661m,netB=2264.978m;
            decimal sciA=14180.036m,sciB=14263.262m;
            DateTimeOffset T(bool p)=>DateTimeOffset.UnixEpoch.AddMinutes(p?36:35);
            J View(bool p){
                int qty=p?1:0;decimal cash=p?post:pre,net=p?netB:netA,sci=p?sciB:sciA;
                decimal linkUp=p?105.84m:87.449m,allUp=p?289.985m:271.594m;
                object Offer()=>new{ResourceName="Strategic06",ResourceType="Resource06",IsStrategic=true,PurchasedCount=qty,
                    NativeDeliveredAccessCount=qty,AvailableCount=3,AffordableCount=Math.Max(0,3-qty),
                    MoneyCost=quote,MoneyCostExact=quote,ReceivedCount=(int?)null,SharedCount=0,IsSharedExchange=false,
                    IncreaseTradeFailures="None",DecreaseTradeFailures=p?"None":"NoResourcesToCancel",
                    ExchangeRoadStatus="Active",ValidAccesses=p?new object[]{new{Value=1,ShortSupply=0,LeechedResources=0}}:Array.Empty<object>(),FrozenAccesses=Array.Empty<int>()};
                object PriorLuxOffer()=>new{ResourceName="Luxury01",ResourceType="Resource10",IsStrategic=false,PurchasedCount=1,
                    NativeDeliveredAccessCount=1,AvailableCount=2,AffordableCount=1,
                    MoneyCost=50m,MoneyCostExact=50m,ReceivedCount=(int?)null,SharedCount=0,IsSharedExchange=false,
                    IncreaseTradeFailures="None",DecreaseTradeFailures="None",
                    ExchangeRoadStatus="Active",ValidAccesses=new object[]{new{Value=1,ShortSupply=0,LeechedResources=0}},FrozenAccesses=Array.Empty<int>()};
                var peer=new{OtherEmpireIndex=0,DiplomaticState="Alliance",IsFullyKnown=true,OtherIsAlive=true,
                    ViewerAccess=new{ViewerEmpireIndex=3,PartnerEmpireIndex=0},Conflict=new{ViewerEmpireIndex=3,PartnerEmpireIndex=0},
                    ExternalTrade=new{IsStrategicTradeAllowed=true,IsLuxuryTradeAllowed=true,StrategicCatalogVisible=true,LuxuryCatalogVisible=true,
                        TradeFailureFlags="None",HasSharedResourcesDescriptor=false,CurrentUpkeep=linkUp,CurrentUpkeepExact=linkUp,
                        BaseUpkeepExact=18.391m,UpkeepPreviewExact=18.391m,RoadStatus="Active",Offers=new[]{PriorLuxOffer(),Offer()}}};
                var routes=new List<object>{new{OriginEmpireIndex=0,DestinationEmpireIndex=3,ResourceType="Resource10",ResourceName="Luxury01",
                    IsSharedResource=false,IsPathIntercepted=false,IsShortSupplied=false,IsLeeched=false,TradeRoadStatus="Active",
                    SetupCostExact=50m,TradedAccessCount=1,DeliveredAccessCount=1,PartnerLinkUpkeepExact=linkUp}};
                if(p)routes.Add(new{OriginEmpireIndex=0,DestinationEmpireIndex=3,ResourceType="Resource06",ResourceName="Strategic06",
                    IsSharedResource=false,IsPathIntercepted=false,IsShortSupplied=false,IsLeeched=false,TradeRoadStatus="Active",
                    SetupCostExact=quote,TradedAccessCount=1,DeliveredAccessCount=1,PartnerLinkUpkeepExact=linkUp});
                object City(int id,string nm,int tile,int qid,decimal qcost)=>new{SettlementGuid=id,OwnerEmpireIndex=3,Status="City",Name=nm,
                    IsAbleToProduce=true,TileIndex=tile,Column=tile%76,Row=tile/76,ObservedConstructionQueueLength=1,
                    ConstructionQueue=new[]{new{DefinitionName="Extension_Base_Science",ConstructionId=qid,QueueIndex=0,Category="ExtensionDistrict",
                        FailureFlags="None",TargetColumn=1,TargetRow=1,TargetTileIndex=77,BuyoutMoneyExact=qcost,BuyoutMoneyCost=qcost,
                        Presentation=new{MoneyAllowed=true,MoneyAffordable=cash>=qcost,InfluenceAllowed=false,PopulationAllowed=false,Frozen=false,FailureFlags="None"}}},
                    LiveMeasures=new{ExactYields=new{Population=20m,Industry=100m,StabilityTarget=90m},Growth=new{Net=10m}}};
                return Data(new{Meta=new{Turn=76,EmpireIndex=3,EmpireGuid=703,NumberOfMajorEmpires=4,IsAlive=true,GameId="g303",LoadId="l303",
                    WorldWidth=76,WorldHeight=43,WorldWrap=true,SeatObservationSequence=p?591:589,SandboxFrame=p?3119:3116,
                    CapturedAtUtc=T(p).ToString("O"),BridgeVersion="0.6.20",KnownFameStandings=new[]{new{EmpireIndex=0}}},
                    UnavailableSections=Array.Empty<int>(),
                    Economy=new{MoneyStockExact=cash,MoneyStock=cash,FixedPointScale=1000,MoneyStockRaw=(int)(cash*1000),
                        MoneyNetExact=net,MoneyNet=net,TradeUpkeepExact=allUp,TradeUpkeep=allUp,ResearchNetExact=sci,ResearchNet=sci,
                        Resources=new[]{new{MapResourceName="Resource06",Name="Strategic06",IsStrategic=true,IsDiscovered=true,IsResourceUnlocked=true,
                            HaveGodAccess=false,HasAppeared=true,ProducedAccessCount=0,TotalAccessCount=qty,TotalAccessCountExact=qty,
                            Receipt=new{Spy=0,Leech=0,Cities=0,Outposts=0,Foreign=qty,UnlockedBonusAccess=0,GameDifficultyAccess=0}}},
                        MoneyBreakdown=new[]{new{Label="Settlement",GainExact=net}}},
                    Diplomacy=new{MajorRelations=new[]{peer},KnownMinorFactions=Array.Empty<int>(),
                        TradeNetwork=new{ViewerEmpireIndex=3,ActiveTradeRoutes=routes}},
                    Settlements=new[]{
                        City(2398,"C1",100,1809,3307m),City(2878,"C2",101,1792,727m),City(3212,"C3",102,1308,462m),
                        City(4687,"C4",103,1811,2950m),City(7264,"C5",104,1167,252m),City(8884,"C6",105,1884,169m)}});
            }
            var a=View(false);var b=View(true);
            var peerExt=Peer(a,3,0).P("ExternalTrade");
            var parms=Data(new{otherEmpireIndex="0",resourceType="Resource06",count="1",quote=ImportAnnouncement(0,peerExt,peerExt.List("Offers").Single(x=>x.S("ResourceType")=="Resource06"),1)});
            var args=Data(new{op="buy",resource="Resource06",count=1,empireId=0});
            J Ticket(string msg)=>Data(new{ActionId="s01",ActionType="trade_resource",OrderType="OrderSetTradeResourceAccessCount",
                Succeeded=true,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,OutcomeKind=1,
                Outcome="Applied",EngineFailureFlags=Array.Empty<string>(),FailureCode=(string?)null,VerificationMessage=msg});
            var stub=new ActionWitness(76,3,1,3,3119,"trade_resource","OrderSetTradeResourceAccessCount",parms,args,a,b,"",null){Primary=Ticket(""),ExactReceiver=555};
            var single=FirstImport(stub);
            C(single!=null && single.Strategic,"FirstStrategic6City.SingleImportBound");
            if(single!=null){
                var inc=new IncreasedPurchase(single,0,1);
                string baseLine=ImportFeedback(single,true);
                string shift=BatchMoneyShifts(a,b)!;
                string forecast="- Buyout estimates F3119, each from 2312.646 Money | cityId=2398 constructionId=1809 cost 3307, short 994.354 | cityId=2878 constructionId=1792 cost 727, 1585.646 left | cityId=3212 constructionId=1308 cost 462, 1850.646 left | cityId=4687 constructionId=1811 cost 2950, short 637.354 | cityId=7264 constructionId=1167 cost 252, 2060.646 left | cityId=8884 constructionId=1884 cost 169, 2143.646 left | 6/6 estimates shown.";
                string body=EconomicUpdateLines(stub,[baseLine+shift,"- **Updated this turn** Money=2312.646",forecast],netA,netB,true)!;
                var primary=Ticket((baseLine+shift)["SUCCESS: ".Length..]);
                J ToolFor(string txt)=>Data(new{Turn=76,EmpireIndex=3,Round=3,ProviderCallSequence=554,ToolName="trade_buy",ToolCallId="s01",
                    ReceiptId="r_s01",ArgumentsJson=args.GetRawText(),Succeeded=true,PendingVerification=false,IsEndTurnGate=false,
                    ErrorCode="",OrderRows=1,VerifiedActions=1,
                    Delivery=new{Schema=1,InputFrame=3116,ReturnedFrame=3119,InputObservation=589,ReturnedObservation=591,
                        InputCapturedAtUtc=T(false).ToString("O"),ReturnedCapturedAtUtc=T(true).ToString("O"),
                        BodySha256=Digest(txt),BodyChars=txt.Length}});
                var w=stub with{Primary=primary,Body=body};
                C(FullStrategicReport(w,ToolFor(body),inc,baseLine),"FirstStrategic6City.Positive");
                string badPrice=body.Replace("cost 169, 2143.646 left","cost 170, 2142.646 left");
                C(!FullStrategicReport(w with{Body=badPrice},ToolFor(badPrice),inc,baseLine),"FirstStrategic6City.WrongForecastRejected");
                string badLead="Lead\n\n"+body;
                C(!FullStrategicReport(w with{Body=badLead},ToolFor(badLead),inc,baseLine),"FirstStrategic6City.LeadingNoticeRejected");
            }
        }

        // 5. TradeSettlementMix: BeingSettled luxury repeat & MultiOutpost+EmptyCity strategic batch.
        {
            DateTimeOffset T(bool p)=>DateTimeOffset.UnixEpoch.AddMinutes(p?46:45);
            // 5A. BeingSettled luxury repeat (4 Cities + 1 BeingSettled)
            {
                decimal quote=42m,pre=1180.345m,post=1096.345m,netA=1269.138m,netB=1299.138m,sciA=2897.582m,sciB=2900.863m;
                J View(bool p,bool withBeingSettled=true,bool corruptBs=false){
                    int qty=p?3:1;decimal cash=p?post:pre,net=p?netB:netA,sci=p?sciB:sciA;
                    object Offer()=>new{ResourceName="Luxury24",ResourceType="Resource24",IsStrategic=false,PurchasedCount=qty,
                        NativeDeliveredAccessCount=qty,AvailableCount=3,AffordableCount=Math.Max(0,3-qty),
                        MoneyCost=quote,MoneyCostExact=quote,ReceivedCount=(int?)null,SharedCount=0,IsSharedExchange=false,
                        IncreaseTradeFailures=p?"NoMoreResourcesToBuy":"None",DecreaseTradeFailures="None",
                        ExchangeRoadStatus="Active",ValidAccesses=new object[]{new{Value=qty,ShortSupply=0,LeechedResources=0}},FrozenAccesses=Array.Empty<int>()};
                    var peer=new{OtherEmpireIndex=2,DiplomaticState="Alliance",IsFullyKnown=true,OtherIsAlive=true,
                        ViewerAccess=new{ViewerEmpireIndex=1,PartnerEmpireIndex=2},Conflict=new{ViewerEmpireIndex=1,PartnerEmpireIndex=2},
                        ExternalTrade=new{IsStrategicTradeAllowed=true,IsLuxuryTradeAllowed=true,StrategicCatalogVisible=true,LuxuryCatalogVisible=true,
                            TradeFailureFlags="None",HasSharedResourcesDescriptor=false,CurrentUpkeep=179.2m,CurrentUpkeepExact=179.2m,
                            BaseUpkeepExact=42m,UpkeepPreviewExact=42m,RoadStatus="Active",Offers=new[]{Offer()}}};
                    var route=new{OriginEmpireIndex=2,DestinationEmpireIndex=1,ResourceType="Resource24",ResourceName="Luxury24",
                        IsSharedResource=false,IsPathIntercepted=false,IsShortSupplied=false,IsLeeched=false,TradeRoadStatus="Active",
                        SetupCostExact=quote,TradedAccessCount=qty,DeliveredAccessCount=qty,PartnerLinkUpkeepExact=179.2m};
                    object City(int id,string nm,int tile,int qid,decimal qcost)=>new{SettlementGuid=id,OwnerEmpireIndex=1,Status="City",Name=nm,
                        IsAbleToProduce=true,TileIndex=tile,Column=tile%76,Row=tile/76,ObservedConstructionQueueLength=1,
                        ConstructionQueue=new[]{new{DefinitionName="Extension_Base_Money",ConstructionId=qid,QueueIndex=0,Category="ExtensionDistrict",
                            FailureFlags="None",TargetColumn=1,TargetRow=1,TargetTileIndex=77,BuyoutMoneyExact=qcost,BuyoutMoneyCost=qcost,
                            Presentation=new{MoneyAllowed=true,MoneyAffordable=cash>=qcost,InfluenceAllowed=false,PopulationAllowed=false,Frozen=false,FailureFlags="None"}}},
                        LiveMeasures=new{ExactYields=new{Population=20m,Industry=100m,StabilityTarget=90m},Growth=new{Net=10m}}};
                    var list=new List<object>{
                        City(2318,"C1",100,1715,7518m),City(3011,"C2",101,1721,3982m),
                        City(4258,"C3",102,1574,1540m),City(6806,"C4",103,1586,2769m)};
                    if(withBeingSettled)list.Add(new{SettlementGuid=9076,OwnerEmpireIndex=1,Status="BeingSettled",Name="NewCamp",
                        IsAbleToProduce=true,TileIndex=104,Column=104%76,Row=104/76,ObservedConstructionQueueLength=1,
                        ConstructionQueue=new[]{new{DefinitionName="Instantiate_Extension_Camp_CampCenter",ConstructionId=1901,QueueIndex=0,
                            Category="SettlementEvolution",FailureFlags="None",TargetColumn=-1,TargetRow=-1,TargetTileIndex=-1,
                            BuyoutMoneyExact=corruptBs?10m:(decimal?)null,BuyoutMoneyCost=corruptBs?10m:(decimal?)null,
                            Presentation=new{MoneyAllowed=false,MoneyAffordable=false,InfluenceAllowed=false,PopulationAllowed=false,Frozen=false,FailureFlags="None"}}}});
                    return Data(new{Meta=new{Turn=74,EmpireIndex=1,EmpireGuid=501,NumberOfMajorEmpires=4,IsAlive=true,GameId="g303",LoadId="l303",
                        WorldWidth=76,WorldHeight=43,WorldWrap=true,SeatObservationSequence=p?528:526,SandboxFrame=p?2617:2614,
                        CapturedAtUtc=T(p).ToString("O"),BridgeVersion="0.6.20",KnownFameStandings=new[]{new{EmpireIndex=2}}},
                        UnavailableSections=Array.Empty<int>(),
                        Economy=new{MoneyStockExact=cash,MoneyStock=cash,FixedPointScale=1000,MoneyStockRaw=(int)(cash*1000),
                            MoneyNetExact=net,MoneyNet=net,TradeUpkeepExact=432.262m,TradeUpkeep=432.262m,ResearchNetExact=sci,ResearchNet=sci,
                            Resources=new[]{new{MapResourceName="Resource24",Name="Luxury24",IsStrategic=false,IsDiscovered=true,IsResourceUnlocked=true,
                                HaveGodAccess=false,HasAppeared=true,ProducedAccessCount=0,TotalAccessCount=qty,TotalAccessCountExact=qty,
                                Receipt=new{Spy=0,Leech=0,Cities=0,Outposts=0,Foreign=qty,UnlockedBonusAccess=0,GameDifficultyAccess=0}}},
                            MoneyBreakdown=new[]{new{Label="Settlement",GainExact=net}}},
                        Diplomacy=new{MajorRelations=new[]{peer},KnownMinorFactions=Array.Empty<int>(),
                            TradeNetwork=new{ViewerEmpireIndex=1,ActiveTradeRoutes=new[]{route}}},
                        Settlements=list});
                }
                var a=View(false);var b=View(true);
                var peerExt=Peer(a,1,2).P("ExternalTrade");
                var parms=Data(new{otherEmpireIndex="2",resourceType="Resource24",count="3",quote=ImportAnnouncement(2,peerExt,peerExt.List("Offers").First(),3)});
                var args=Data(new{op="buy",resource="Resource24",count=3,empireId=2});
                J Ticket(string msg)=>Data(new{ActionId="bs303",ActionType="trade_resource",OrderType="OrderSetTradeResourceAccessCount",
                    Succeeded=true,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,OutcomeKind=1,
                    Outcome="Applied",EngineFailureFlags=Array.Empty<string>(),FailureCode=(string?)null,VerificationMessage=msg});
                var stub=new ActionWitness(74,1,1,6,2617,"trade_resource","OrderSetTradeResourceAccessCount",parms,args,a,b,"",null){Primary=Ticket(""),ExactReceiver=454};
                var inc=ReadIncrease(stub);
                C(inc!=null && TradeAnnexPrices(stub,post,false)==null,"BeingSettledLux.DisjointFromTradeAnnex");
                if(inc!=null){
                    string head=IncreaseLine(inc,true)+BatchMoneyShifts(a,b)!;
                    string prices=TradeMixPrices(stub,post,true)!;
                    string body=EconomicUpdateLines(stub,[head,"- **Updated this turn** Money="+Number(post),prices],netA,netB,true)!;
                    var primary=Ticket(head["SUCCESS: ".Length..]);
                    var tool=Data(new{Turn=74,EmpireIndex=1,Round=6,ProviderCallSequence=453,ToolName="trade_buy",ToolCallId="bs303",
                        ReceiptId="r_bs303",ArgumentsJson=args.GetRawText(),Succeeded=true,PendingVerification=false,IsEndTurnGate=false,
                        ErrorCode="",OrderRows=1,VerifiedActions=1,
                        Delivery=new{Schema=1,InputFrame=2614,ReturnedFrame=2617,InputObservation=526,ReturnedObservation=528,
                            InputCapturedAtUtc=T(false).ToString("O"),ReturnedCapturedAtUtc=T(true).ToString("O"),
                            BodySha256=Digest(body),BodyChars=body.Length}});
                    var w=stub with{Primary=primary,Body=body};
                    C(BeingSettledLuxuryTradeReceipt(w,tool,inc),"BeingSettledLux.Positive");
                    C(!BeingSettledLuxuryTradeReceipt(w with{Before=View(false,corruptBs:true),After=View(true,corruptBs:true)},tool,inc),"BeingSettledLux.CorruptCostRejected");
                    C(!BeingSettledLuxuryTradeReceipt(w with{Before=View(false,withBeingSettled:false),After=View(true,withBeingSettled:false)},tool,inc),"BeingSettledLux.RequiresBeingSettled");
                }
            }

            // 5B. MultiOutpost + EmptyCity Strategic Batch (5 queued Cities + 1 empty City + 2 empty Camps)
            {
                decimal quote=172.8m,pre=7844.042m,post=7498.442m,netA=1702.776m,netB=1681.133m,sciA=8474.258m,sciB=8478.214m;
                J View(bool p,bool withEmptyCity=true,int camps=2,bool queuedCamp=false){
                    int qty=p?2:0;decimal cash=p?post:pre,net=p?netB:netA,sci=p?sciB:sciA;
                    decimal linkUp=p?166.32m:137.42m,allUp=p?309.825m:280.925m;
                    object Offer(int seller,int bought)=>new{ResourceName="Strategic06",ResourceType="Resource06",IsStrategic=true,PurchasedCount=bought,
                        NativeDeliveredAccessCount=bought,AvailableCount=6,AffordableCount=Math.Max(0,6-bought),
                        MoneyCost=quote,MoneyCostExact=quote,ReceivedCount=(int?)null,SharedCount=0,IsSharedExchange=false,
                        IncreaseTradeFailures="None",DecreaseTradeFailures=bought>0?"None":"NoResourcesToCancel",
                        ExchangeRoadStatus="Active",ValidAccesses=bought>0?new object[]{new{Value=bought,ShortSupply=0,LeechedResources=0}}:Array.Empty<object>(),FrozenAccesses=Array.Empty<int>()};
                    object PriorLuxOffer()=>new{ResourceName="Luxury01",ResourceType="Resource10",IsStrategic=false,PurchasedCount=1,
                        NativeDeliveredAccessCount=1,AvailableCount=2,AffordableCount=1,
                        MoneyCost=50m,MoneyCostExact=50m,ReceivedCount=(int?)null,SharedCount=0,IsSharedExchange=false,
                        IncreaseTradeFailures="None",DecreaseTradeFailures="None",
                        ExchangeRoadStatus="Active",ValidAccesses=new object[]{new{Value=1,ShortSupply=0,LeechedResources=0}},FrozenAccesses=Array.Empty<int>()};
                    var peer0=new{OtherEmpireIndex=0,DiplomaticState="Alliance",IsFullyKnown=true,OtherIsAlive=true,
                        ViewerAccess=new{ViewerEmpireIndex=2,PartnerEmpireIndex=0},Conflict=new{ViewerEmpireIndex=2,PartnerEmpireIndex=0},
                        ExternalTrade=new{IsStrategicTradeAllowed=true,IsLuxuryTradeAllowed=true,StrategicCatalogVisible=true,LuxuryCatalogVisible=true,
                            TradeFailureFlags="None",HasSharedResourcesDescriptor=false,CurrentUpkeep=linkUp,CurrentUpkeepExact=linkUp,
                            BaseUpkeepExact=28.9m,UpkeepPreviewExact=28.9m,RoadStatus="Active",Offers=new[]{PriorLuxOffer(),Offer(0,qty)}}};
                    var peer3=new{OtherEmpireIndex=3,DiplomaticState="Alliance",IsFullyKnown=true,OtherIsAlive=true,
                        ViewerAccess=new{ViewerEmpireIndex=2,PartnerEmpireIndex=3},Conflict=new{ViewerEmpireIndex=2,PartnerEmpireIndex=3},
                        ExternalTrade=new{IsStrategicTradeAllowed=true,IsLuxuryTradeAllowed=true,StrategicCatalogVisible=true,LuxuryCatalogVisible=true,
                            TradeFailureFlags="None",HasSharedResourcesDescriptor=false,CurrentUpkeep=143.505m,CurrentUpkeepExact=143.505m,
                            BaseUpkeepExact=20m,UpkeepPreviewExact=20m,RoadStatus="Active",Offers=new[]{Offer(3,6)}}};
                    var routes=new List<object>{
                        new{OriginEmpireIndex=0,DestinationEmpireIndex=2,ResourceType="Resource10",ResourceName="Luxury01",
                            IsSharedResource=false,IsPathIntercepted=false,IsShortSupplied=false,IsLeeched=false,TradeRoadStatus="Active",
                            SetupCostExact=50m,TradedAccessCount=1,DeliveredAccessCount=1,PartnerLinkUpkeepExact=linkUp},
                        new{OriginEmpireIndex=3,DestinationEmpireIndex=2,ResourceType="Resource06",ResourceName="Strategic06",
                            IsSharedResource=false,IsPathIntercepted=false,IsShortSupplied=false,IsLeeched=false,TradeRoadStatus="Active",
                            SetupCostExact=quote,TradedAccessCount=6,DeliveredAccessCount=6,PartnerLinkUpkeepExact=143.505m}};
                    if(p)routes.Add(new{OriginEmpireIndex=0,DestinationEmpireIndex=2,ResourceType="Resource06",ResourceName="Strategic06",
                        IsSharedResource=false,IsPathIntercepted=false,IsShortSupplied=false,IsLeeched=false,TradeRoadStatus="Active",
                        SetupCostExact=quote,TradedAccessCount=2,DeliveredAccessCount=2,PartnerLinkUpkeepExact=linkUp});
                    object City(int id,string nm,int tile,int qid,decimal qcost)=>new{SettlementGuid=id,OwnerEmpireIndex=2,Status="City",Name=nm,
                        IsAbleToProduce=true,TileIndex=tile,Column=tile%76,Row=tile/76,ObservedConstructionQueueLength=1,
                        ConstructionQueue=new[]{new{DefinitionName="Extension_Base_Industry",ConstructionId=qid,QueueIndex=0,Category="ExtensionDistrict",
                            FailureFlags="None",TargetColumn=1,TargetRow=1,TargetTileIndex=77,BuyoutMoneyExact=qcost,BuyoutMoneyCost=qcost,
                            Presentation=new{MoneyAllowed=true,MoneyAffordable=cash>=qcost,InfluenceAllowed=false,PopulationAllowed=false,Frozen=false,FailureFlags="None"}}},
                        LiveMeasures=new{ExactYields=new{Population=20m,Industry=100m,StabilityTarget=90m},Growth=new{Net=10m}}};
                    var list=new List<object>{
                        City(2309,"C1",100,1568,2770m),City(2942,"C2",101,1763,2338m),City(3521,"C3",102,1846,1159m),
                        City(5625,"C4",103,1727,1782m),City(8265,"C5",104,1840,590m)};
                    if(withEmptyCity)list.Add(new{SettlementGuid=8975,OwnerEmpireIndex=2,Status="City",Name="FreshCity",
                        IsAbleToProduce=true,TileIndex=105,Column=105%76,Row=105/76,ObservedConstructionQueueLength=0,
                        ConstructionQueue=Array.Empty<object>(),
                        LiveMeasures=new{ExactYields=new{Population=2m,Industry=10m,StabilityTarget=90m},Growth=new{Net=2m}}});
                    for(int i=0;i<camps;i++){
                        int cid=8968+i*101;int ctile=106+i;
                        list.Add(new{SettlementGuid=cid,OwnerEmpireIndex=2,Status="Camp",Name="Outpost"+i,
                            IsAbleToProduce=true,TileIndex=ctile,Column=ctile%76,Row=ctile/76,
                            ObservedConstructionQueueLength=queuedCamp && i==0?1:0,
                            ConstructionQueue=queuedCamp && i==0?new object[]{new{DefinitionName="X"}}:Array.Empty<object>()});
                    }
                    return Data(new{Meta=new{Turn=74,EmpireIndex=2,EmpireGuid=602,NumberOfMajorEmpires=4,IsAlive=true,GameId="g303",LoadId="l303",
                        WorldWidth=76,WorldHeight=43,WorldWrap=true,SeatObservationSequence=p?562:560,SandboxFrame=p?2602:2596,
                        CapturedAtUtc=T(p).ToString("O"),BridgeVersion="0.6.20",KnownFameStandings=new[]{new{EmpireIndex=0},new{EmpireIndex=3}}},
                        UnavailableSections=Array.Empty<int>(),
                        Economy=new{MoneyStockExact=cash,MoneyStock=cash,FixedPointScale=1000,MoneyStockRaw=(int)(cash*1000),
                            MoneyNetExact=net,MoneyNet=net,TradeUpkeepExact=allUp,TradeUpkeep=allUp,ResearchNetExact=sci,ResearchNet=sci,
                            Resources=new[]{new{MapResourceName="Resource06",Name="Strategic06",IsStrategic=true,IsDiscovered=true,IsResourceUnlocked=true,
                                HaveGodAccess=false,HasAppeared=true,ProducedAccessCount=0,TotalAccessCount=6+qty,TotalAccessCountExact=6+qty,
                                Receipt=new{Spy=0,Leech=0,Cities=0,Outposts=0,Foreign=6+qty,UnlockedBonusAccess=0,GameDifficultyAccess=0}}},
                            MoneyBreakdown=new[]{new{Label="Settlement",GainExact=net}}},
                        Diplomacy=new{MajorRelations=new[]{peer0,peer3},KnownMinorFactions=Array.Empty<int>(),
                            TradeNetwork=new{ViewerEmpireIndex=2,ActiveTradeRoutes=routes}},
                        Settlements=list});
                }
                var a=View(false);var b=View(true);
                var peerExt=Peer(a,2,0).P("ExternalTrade");
                var parms=Data(new{otherEmpireIndex="0",resourceType="Resource06",count="2",quote=ImportAnnouncement(0,peerExt,peerExt.List("Offers").Single(x=>x.S("ResourceType")=="Resource06"),2)});
                var args=Data(new{op="buy",resource="Resource06",count=2,empireId=0});
                J Ticket(string msg)=>Data(new{ActionId="mo303",ActionType="trade_resource",OrderType="OrderSetTradeResourceAccessCount",
                    Succeeded=true,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,OutcomeKind=1,
                    Outcome="Applied",EngineFailureFlags=Array.Empty<string>(),FailureCode=(string?)null,VerificationMessage=msg});
                var stub=new ActionWitness(74,2,1,10,2602,"trade_resource","OrderSetTradeResourceAccessCount",parms,args,a,b,"",null){Primary=Ticket(""),ExactReceiver=450};
                var inc=ReadIncrease(stub);
                C(inc!=null && TradeAnnexPrices(stub,post,true)==null,"MultiOutpostStrat.DisjointFromTradeAnnex");
                if(inc!=null){
                    string baseLine=IncreaseLine(inc,false);
                    string extra=FormattableString.Invariant($" | First purchase from this seller 2 @ {quote:G29} Money each. Total quote {2*quote:G29} Money. Treasury decrease {pre-post:G29} Money (all changes)");
                    string complete=baseLine.Replace(". Treasury=",extra+". Treasury=",StringComparison.Ordinal);
                    string head=complete+BatchMoneyShifts(a,b)!;
                    string prices=TradeMixPrices(stub,post,false)!;
                    string body=EconomicUpdateLines(stub,[head,"- **Updated this turn** Money="+Number(post),prices],netA,netB,true)!;
                    var primary=Ticket(head["SUCCESS: ".Length..]);
                    var tool=Data(new{Turn=74,EmpireIndex=2,Round=10,ProviderCallSequence=449,ToolName="trade_buy",ToolCallId="mo303",
                        ReceiptId="r_mo303",ArgumentsJson=args.GetRawText(),Succeeded=true,PendingVerification=false,IsEndTurnGate=false,
                        ErrorCode="",OrderRows=1,VerifiedActions=1,
                        Delivery=new{Schema=1,InputFrame=2596,ReturnedFrame=2602,InputObservation=560,ReturnedObservation=562,
                            InputCapturedAtUtc=T(false).ToString("O"),ReturnedCapturedAtUtc=T(true).ToString("O"),
                            BodySha256=Digest(body),BodyChars=body.Length}});
                    var w=stub with{Primary=primary,Body=body};
                    C(BatchReceipt(w,tool,inc)=="Match","MultiOutpostStrat.Positive");
                    C(!MultiOutpostStrategicBatchReceipt(w with{Before=View(false,queuedCamp:true),After=View(true,queuedCamp:true)},tool,inc,complete),"MultiOutpostStrat.QueuedCampRejected");
                    C(!MultiOutpostStrategicBatchReceipt(w with{Before=View(false,withEmptyCity:false,camps:1),After=View(true,withEmptyCity:false,camps:1)},tool,inc,complete),"MultiOutpostStrat.DisjointSingleCampRejected");

                    // 5C. Zero prior foreign incoming (6 own-city ProducedAccessCount, Foreign=0 -> 2; T74 E2 R10 shape)
                    J OwnView(bool p)=>edit(View(p),n=>{
                        var res=n["Economy"]!["Resources"]![0]!;
                        res["ProducedAccessCount"]=6;
                        var rec=res["Receipt"]!;
                        rec["Cities"]=6;
                        rec["Foreign"]=p?2:0;
                        var routesArr=n["Diplomacy"]!["TradeNetwork"]!["ActiveTradeRoutes"]!.AsArray();
                        routesArr.RemoveAt(1);
                        var peersArr=n["Diplomacy"]!["MajorRelations"]!.AsArray();
                        peersArr.RemoveAt(1);
                    });
                    var oa=OwnView(false);var ob=OwnView(true);
                    var oStub=new ActionWitness(74,2,1,10,2602,"trade_resource","OrderSetTradeResourceAccessCount",parms,args,oa,ob,"",null){Primary=Ticket(""),ExactReceiver=450};
                    var oInc=ReadIncrease(oStub);
                    C(oInc!=null && oInc.Terms.Incoming==0,"MultiOutpostStrat.ZeroForeignBound");
                    if(oInc!=null){
                        string oBase=IncreaseLine(oInc,false);
                        string oComplete=oBase.Replace(". Treasury=",extra+". Treasury=",StringComparison.Ordinal);
                        string oHead=oComplete+BatchMoneyShifts(oa,ob)!;
                        string oBody=EconomicUpdateLines(oStub,[oHead,"- **Updated this turn** Money="+Number(post),TradeMixPrices(oStub,post,false)!],netA,netB,true)!;
                        var oTool=Data(new{Turn=74,EmpireIndex=2,Round=10,ProviderCallSequence=449,ToolName="trade_buy",ToolCallId="mo303",
                            ReceiptId="r_mo303",ArgumentsJson=args.GetRawText(),Succeeded=true,PendingVerification=false,IsEndTurnGate=false,
                            ErrorCode="",OrderRows=1,VerifiedActions=1,
                            Delivery=new{Schema=1,InputFrame=2596,ReturnedFrame=2602,InputObservation=560,ReturnedObservation=562,
                                InputCapturedAtUtc=T(false).ToString("O"),ReturnedCapturedAtUtc=T(true).ToString("O"),
                                BodySha256=Digest(oBody),BodyChars=oBody.Length}});
                        var ow=oStub with{Primary=Ticket(oHead["SUCCESS: ".Length..]),Body=oBody};
                        C(BatchReceipt(ow,oTool,oInc)=="Match","MultiOutpostStrat.ZeroForeignOwnProducedPositive");
                    }
                }
            }
        }
    }
}
