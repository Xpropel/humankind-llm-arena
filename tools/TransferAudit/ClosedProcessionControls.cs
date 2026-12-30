using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Synthetic, never a replay. The test passage stands in for the ordinary provider check.
    static void ClosedProcessionControls(Action<bool,string> check)
    {
        const string key="settlement_procession",order="OrderSettlementStartProcession",effect="Status_Settlement_Procession";
        const string receipt="202122232425262728292a2b2c2d2e2f";
        const string message="procession executed in **Centre** (\u0060cityId=17\u0060) at T12. GainedStatus=[\u0060Status_Settlement_Procession\u0060 (2/2t)], "+
            "Money=\u0060100.0 -> 40.0\u0060, Stability target=\u006080% -> 80%\u0060. "+
            "[Procession: 0 State Religion Followers here (\u0060\"North River\"\u0060) -> \u0060+0\u0060 Stability / \u0060+0\u0060 Faith]";
        const string body="SUCCESS: "+message+"\n- **Updated this turn** Money=40\n- Buyout estimates F7, each from 40 Money | "+
            "cityId=17 constructionId=27 cost 10, 30 left | cityId=18 constructionId=28 cost 10, 30 left | "+
            "cityId=19 constructionId=29 cost 10, 30 left | cityId=20 constructionId=30 cost 10, 30 left | 4/4 estimates shown.";
        const string done="End request recorded for T12 E0. Engine readiness is checked separately.";
        string At(int n)=>DateTimeOffset.UnixEpoch.AddSeconds(n).ToString("O");
        J Data(object value)=>FlagJson(value);
        void Test(bool x,string name)=>check(x,"ProcessionUnsent."+name);
        J View(bool after)
        {
            int cash=after?40:100;
            var status=new{DefinitionName=effect,State="Running",TurnWhenApplied=12,InitialDuration=2,RemainingTurns=2};
            var offer=new{ActionName="Procession",StatusDefinitionName=effect,EffectIsPermanent=false,EffectDurationTurns=2,
                IsAvailable=!after,FailureFlags=after?"ActionNotReady":"None",CooldownDuration=2,RemainingCooldown=after?2:(int?)null,
                MoneyCost=60,MoneyCostExact=60,PopulationCost=0,PopulationCostExact=0,InfluenceCost=0,InfluenceCostExact=0};
            object City(int j)=>new{SettlementGuid=17+j,Status="City",Name=new[]{"Centre","Delta","Lake","Stone"}[j],
                Column=j+1,Row=1,TileIndex=11+j,MainTerritoryIndex=j+3,AttachedTerritoryIndices=new[]{j+3},
                IsAbleToProduce=true,ObservedConstructionQueueLength=1,Population=4,StabilityTarget=80,Yields=new{Faith=8},
                ProcessionAction=offer,ActiveStatuses=j==0 && after?new[]{status}:Array.Empty<object>(),
                LiveMeasures=new{FollowerCount=0,ExactYields=new{Population=4,StabilityTarget=80,Faith=8,Money=9,Industry=3},
                    SumOfFaithInSettlement=8,SumOfFaithInSettlementExact=8,Growth=new{Net=2}},
                Districts=new[]{new{DistrictGuid=31+j,DefinitionName="District",TileIndex=11+j,Column=j+1,Row=1,Yields=new{Faith=8}}},
                ConstructionQueue=new[]{new{ConstructionId=27+j,QueueIndex=0,Category="SettlementImprovement",DefinitionName="Building",
                    TargetColumn=-1,TargetRow=-1,TargetTileIndex=-1,FailureFlags="None",BuyoutMoneyCost=10,BuyoutMoneyExact=10,
                    Presentation=new{MoneyAllowed=true,MoneyAffordable=true,Frozen=false,FailureFlags="None"}}}};
            return Data(new{Meta=new{GameId="g",LoadId="l",Turn=12,EmpireIndex=0,EmpireGuid=5,IsAlive=true,WorldWidth=10,
                WorldHeight=8,NumberOfMajorEmpires=4,WorldWrap=false,SandboxFrame=after?7:4,BridgeVersion="0.6.20",SeatObservationSequence=after?8:7,CapturedAtUtc=At(after?7:4)},
                Economy=new{MoneyStock=cash,MoneyStockExact=cash,MoneyStockRaw=cash*1000,FixedPointScale=1000,
                    InfluenceStock=12,InfluenceStockExact=12,InfluenceStockRaw=12000,MoneyNetExact=17,ResearchNetExact=3},
                Religion=new{StateReligionIndex=1,StateReligionName="North River",KnownReligions=new[]{new{ReligionIndex=1,Name="North River"}}},
                Map=new{HexTilesIncluded=true,ExploredHexTiles=new[]{new{TileIndex=11,Column=1,Row=1,VisibilityState="LiveVisible",TerritoryIndex=3}},
                    ExploredTerritories=new[]{new{TerritoryIndex=3,OwnerEmpireIndex=0,SettlementGuid=17,SettlementCenterTileIndex=11,
                        SettlementStatus="City",Claimed=true,IsOwnedByCity=true}}},
                Settlements=Enumerable.Range(0,4).Select(City),UnavailableSections=Array.Empty<string>()});
        }
        J Native(bool after)
        {
            int f=after?7:4;
            var city=new{Id=17,Status="City",Column=1,Row=1,Updated=f,
                Output=new{StabilityTarget=80000,Money=9000,Population=4000},
                Belief=new{Rows=new[]{new[]{1,1,8000}},Total=8000,DistrictSum=8000}};
            var sim=new{Seat=0,Frame=f+1,CityFaithReadback=1,EconomicReadback=1,Settlements=new[]{city},
                Balances=new{Money=after?40000:100000,Influence=12000}};
            var projected=new{Id=17,Column=1,Row=1,TileIndex=11,Status="City",Measures=new{Faith=8000}};
            return Data(new{Turn=12,Frame=f,Game="g",Load="l",Token="fixture",Process=1,Revision=0,One=1000,Tiles=80,
                CityFaithReadback=1,EconomicReadback=1,DetailSchema=3,BeganUtc=At(f-2),Utc=At(f-1),
                Seats=new[]{new{Seat=0,IsAlive=true,OwnSites=new[]{projected},Simulation=sim}}});
        }
        J a=View(false),b=View(true),before=Native(false),after=Native(true);
        J cmd=Data(new{settlementGuid="17"}),args=Data(new{cityId="17",op="procession"});
        object? empty=null;
        J ticket=Data(new{ActionId="march",ActionType=key,OrderType=order,Succeeded=true,IsTimeout=false,OrderResponse="Valid",
            PostOrderResponse="Valid",PostOrderResponseValue=1,OutcomeKind=1,FailureCode=empty,EngineFailureFlags=empty,VerificationMessage=message});
        var row=FlagEdit(ticket,n=>{n["Turn"]=12;n["EmpireIndex"]=0;n["Round"]=3;n["SubPhaseIndex"]=1;n["Outcome"]="Applied";
            n["ToolCallId"]="march";n["ReceiptId"]=receipt;n["Parameters"]=JsonNode.Parse(cmd.GetRawText());});
        var item=Data(new{Turn=12,EmpireIndex=0,Round=3,ProviderCallSequence=11,ToolName="city_admin",ToolCallId="march",
            TimestampUtc=At(8),ArgumentsJson=args.GetRawText(),Succeeded=true,OrderRows=1,VerifiedActions=1,PendingVerification=false,
            IsEndTurnGate=false,ReceiptId=receipt,Delivery=new{Schema=1,InputFrame=4,ReturnedFrame=7,InputObservation=7,ReturnedObservation=8,
                InputCapturedAtUtc=At(4),ReturnedCapturedAtUtc=At(7),BodyChars=body.Length,BodySha256=Digest(body)},
            Observation=new{GameId="g",LoadId="l",EmpireIndex=0,Turn=12,ActionIds=new[]{"march"},InputFrame=4,ReturnedFrame=7,
                Input=new{UnavailableSections=Array.Empty<string>()},Returned=new{UnavailableSections=Array.Empty<string>()}}});
        object D(int o,int time,string text)=>new{Schema=1,InputFrame=7,ReturnedFrame=7,InputObservation=o,ReturnedObservation=o,
            InputCapturedAtUtc=At(time),ReturnedCapturedAtUtc=At(time),BodyChars=text.Length,BodySha256=Digest(text)};
        var note=Data(new{Turn=12,EmpireIndex=0,Round=3,ProviderCallSequence=11,ToolName="save_notes",ToolCallId="note",
            ArgumentsJson="{}",TimestampUtc=At(9),Succeeded=true,OrderRows=1,VerifiedActions=0,PendingVerification=false,
            IsEndTurnGate=false,Delivery=D(8,7,"synthetic")});
        var book=Data(new{Turn=12,EmpireIndex=0,Round=3,ToolCallId="note",ActionId="note",ActionType="update_strategic_scratchpad",
            OrderType="EmpireMemoryScratchpad",OrderResponse="NotGameOrder",Outcome="NotGameOrder",Succeeded=true,IsTimeout=false});
        var gate=Data(new{Turn=12,EmpireIndex=0,Round=3,ProviderCallSequence=11,ToolName="end_turn",ToolCallId="end",
            ArgumentsJson="{}",TimestampUtc=At(11),Succeeded=true,VerifiedActions=0,PendingVerification=false,IsEndTurnGate=true,
            GateBlockingCategories=Array.Empty<string>(),DegradedSoftGatePass=false,StateDiffSummary=done,Delivery=D(9,10,done),
            GateDecision=new{Schema=1,Blockers=0,Session="Interactive",Allowed=true,AdvisoryCategories=Array.Empty<string>()}});
        var ready=FlagEdit(ticket,n=>{n["ActionId"]="end";n["Turn"]=12;n["EmpireIndex"]=0;n["SubPhase"]=99;
            n["ActionType"]="end_turn";n["OrderType"]="OrderEmpireReady";n["Outcome"]="TurnControl";});
        var source=Data(new{Turn=12,EmpireIndex=0,Round=3,CallIndexWithinTurn=3,SubPhase=1,SubPhaseIndex=1,PhaseKind="Interactive",
            CallSequence=11,TimestampUtc=At(1),Succeeded=true,ParseSucceeded=true,HttpStatusCode=200,WireMatches=true,StreamRequested=false,
            SseChunkCount=0,RequestedModel="fixture",ServedModel="fixture",RequestSha256=Digest("fixture"),FinishReason="tool_calls",
            PromptTokens=100,CompletionTokens=10,ReturnedToolDigests=new[]{item,note,gate}.Select(x=>
                ToolDigest(x.S("ToolCallId"),x.S("ToolName"),x.S("ArgumentsJson")))});

        Trial Run(string test="",J? prior=null,J? now=null,J? firstNative=null,J? lastNative=null,J? action=null,J? issued=null,
            J? release=null,J? sent=null,J? command=null,J? firstTicket=null,string? delivery="LastBatch")
        {
            var va=prior??a;var vb=now??b;var orderRow=action??row;var tool=issued??item;
            string left=Digest(va.GetRawText()),right=Digest(vb.GetRawText());
            J Which(bool last)=>Data(new{Turn=12,Seat=0,ToolName="city_admin",ActionId="march",ActionType=key,
                SandboxFrame=last?7:4,Sha256=last?right:left,Seq=last?(test=="gap"?4:3):2,
                Stage=last?"post_settle":"pre_action"});
            J pre=Which(false),post=Which(true);
            var tr=new Trial(new TransitControl([orderRow,book,ready],[tool,note,release??gate]),
                test=="future"?[source,FlagEdit(source,n=>{n["Turn"]=13;n["CallSequence"]=12;})]:[sent??source],[pre,post]);
            tr.transitProviders.Add(11);tr.openings[(12,0)]=1;
            tr.mixedChecks.Add(new(11,0,"Fixture",true,true,true,true,test!="unsigned"));
            void Bind(string h,int frame,J snapshot)
            {
                J sim=snapshot.P("Seats")[0].P("Simulation");
                tr.directByView[h]=new(12,0,frame,10,8,1000,sim,Digest(sim.GetRawText()),snapshot);
                tr.revisions[(12,frame)]=[snapshot];
                tr.observationProof[h]=new(12,0,frame,"AsOf",true,0,0,0,0);
            }
            Bind(left,4,firstNative??before);Bind(right,7,lastNative??after);
            if(test=="overlap")tr.revisions[(12,7)].Add(FlagEdit(after,n=>{
                n["Revision"]=1;n["BeganUtc"]=At(7);n["Utc"]=At(8);}));
            tr.CheckValue("OrderReceipt",12,0,3,-1,key,"1","1");
            tr.CheckValue("ActionFrames",12,0,3,7,key,"pair","pair");
            tr.CheckValue("ExecutionPair",12,0,3,7,key,"1","1",test=="pair"?"Missing":null);
            tr.CheckValue("OrderReceipt",12,0,3,7,key+".Execution","1","1");
            var w=new ActionWitness(12,0,1,3,7,key,order,command??cmd,args,va,vb,test=="forged"?body:"",delivery){
                Primary=firstTicket??ticket,ExactReceiver=test=="receiver"?14:0};
            var result=tr.DirectResult(w,pre,post,tr.checks.ToArray(),orderRow,tool);
            result=tr.WithProcessionReading(w,orderRow,tool,pre,0,result);
            tr.RecordOutcome(orderRow,tool,0,0,w.Delivery,w.Body,result);
            return tr;
        }
        ProcessionOpeningControls(check);
        var future=Run("future");
        Test(future.processionOrigins.Count==1 && future.outcomes.Single().State!="Match" &&
            future.outcomes.Single().Returned=="LastBatch","separate-opening-no-retroactive-credit");
        var hit=Run();var one=hit.directTargets.Single();
        Test(one.Evidence is {State:"OutsideScope",Evidence:"NoDirectRule",ProcessionReadback:{
            Receiver:0,DiagnosticOnly:true,NativeStatusObserved:false,ViewerDuration:2,
            Closing:{Delivered:false,NativePaymentObserved:false,Quote:60,Quotes:4,LocalFollowers:0,TargetCredit:0,FeedbackCredit:0}}},"observations");
        Test(one.Order is {State:"Match",Returned:"LastBatch",Receipt:"LastBatch"} &&
            !ConfirmedTarget(one) && !hit.Specific(one.Order) && !hit.DetailedNext(one.Order) &&
            !hit.checks.Any(x=>x.Stage=="FeedbackFacts" && x.Status=="Match"),"never-received");
        void Deny(Trial trial,string label){
            var pair=trial.directTargets.Single();
            Test(pair.Evidence.ProcessionReadback==null && pair.Order.State!="Match" &&
                !ConfirmedTarget(pair) && !trial.Specific(pair.Order),label);
        }
        foreach(string label in new[]{"future","gap","pair","unsigned","receiver","forged"})Deny(Run(label),label);
        foreach(string? label in new string?[]{null,"NoFollowingRequest","Pending","WakeBoundary"})
            Deny(Run(delivery:label),"not-final."+(label??"inline"));
        Deny(Run(command:FlagEdit(cmd,n=>n["settlementGuid"]="18")),"selection");
        Deny(Run(firstTicket:FlagEdit(ticket,n=>n["PostOrderResponseValue"]=2)),"not-valid");
        Deny(Run(action:FlagEdit(row,n=>n["ReceiptId"]="different")),"receipt");
        Deny(Run(release:FlagEdit(gate,n=>n["GateDecision"]!["Allowed"]=false)),"denied");
        Deny(Run(release:FlagEdit(gate,n=>n["DegradedSoftGatePass"]=true)),"soft");
        Deny(Run(sent:FlagEdit(source,n=>n["ReturnedToolDigests"]![1]=Digest("other"))),"digests");
        Deny(Run(issued:FlagEdit(item,n=>n["Delivery"]!["InputObservation"]=6)),"observation");
        Deny(Run(issued:FlagEdit(item,n=>n["Delivery"]!["BodyChars"]=body.Length-1)),"truncated");
        foreach(string variant in new[]{body.Replace("40.0","41.0"),body.Replace("North River","South River"),
            body.Replace("GainedStatus","RenewedStatus"),body.Replace("cost 10","cost 11"),body+"\nextra",
            body.Replace("4/4 estimates shown.","3/4 estimates shown."),body.Replace("cityId=17","cityId=18")}){
            J changed=FlagEdit(item,n=>{n["Delivery"]!["BodySha256"]=Digest(variant);n["Delivery"]!["BodyChars"]=variant.Length;});
            Deny(Run(issued:changed),"changed-"+Digest(variant)[..6]);
        }
        Deny(Run(firstNative:FlagEdit(before,n=>n["Utc"]=At(5))),"late");
        Deny(Run(lastNative:FlagEdit(after,n=>n["BeganUtc"]=At(4))),"new-read-started-before-input");
        Deny(Run(lastNative:FlagEdit(after,n=>n["Load"]="new")),"load");
        Deny(Run(lastNative:FlagEdit(after,n=>n["Seats"]![0]!["Simulation"]!["Balances"]!["Money"]=40001)),"money");
        Deny(Run(lastNative:FlagEdit(after,n=>n["Seats"]![0]!["Simulation"]!["Settlements"]![0]!["Belief"]!["Total"]=8100)),"total");
        Deny(Run(now:FlagEdit(b,n=>n["Meta"]!["EmpireGuid"]=9)),"empire");
        Deny(Run(now:FlagEdit(b,n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibilityState"]="ExploredFogged")),"hidden");
        Deny(Run(now:FlagEdit(b,n=>n["Map"]!["ExploredTerritories"]![0]!["OwnerEmpireIndex"]=1)),"owner");
        Deny(Run(now:FlagEdit(b,n=>n["Economy"]!["MoneyStockRaw"]=41000)),"balance");
        Deny(Run(now:FlagEdit(b,n=>n["Religion"]!["StateReligionIndex"]=2)),"faith");
        static JsonNode Town(JsonNode n)=>n["Settlements"]![0]!;
        Deny(Run(prior:FlagEdit(a,n=>Town(n)["ActiveStatuses"]=new JsonArray(new JsonObject()))),"prior-entry");
        Deny(Run(now:FlagEdit(b,n=>Town(n)["ActiveStatuses"]![0]!["TurnWhenApplied"]=11)),"earlier");
        Deny(Run(now:FlagEdit(b,n=>Town(n)["ActiveStatuses"]![0]!["RemainingTurns"]=1)),"partial");
        Deny(Run(now:FlagEdit(b,n=>Town(n)["ActiveStatuses"]!.AsArray().Add(Town(n)["ActiveStatuses"]![0]!.DeepClone()))),"duplicated");
        Deny(Run(now:FlagEdit(b,n=>Town(n)["ProcessionAction"]!["RemainingCooldown"]=1)),"cooldown");
        Deny(Run(now:FlagEdit(b,n=>Town(n)["ProcessionAction"]!["MoneyCostExact"]=61)),"quote");
        Deny(Run(now:FlagEdit(b,n=>Town(n)["LiveMeasures"]!["FollowerCount"]=1)),"followers");
        Deny(Run(prior:FlagEdit(a,n=>Town(n)["LiveMeasures"]!.AsObject().Remove("FollowerCount"))),"missing-followers");
        Deny(Run(now:FlagEdit(b,n=>Town(n)["Districts"]![0]!["DefinitionName"]="Moved")),"district-change");
    }
}
