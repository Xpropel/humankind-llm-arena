using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunGiftCarry313Tests(Action<string,Action> run)
    {
        const string prefix="Synthetic next decision";
        const string history="\n[Past incoming gift T60 E1 F204] You accepted a gift from E2. Your Money rose by 17.25 then. Check current funds before spending.\n";
        static LlmEndpointProfile Profile()=>new(){ProviderName="XS",Model="deepseek-v4.1-flash-1214",ReasoningEffort="max",
            RequireServedModelMatch=true,MaxOutputTokens=393216,Stream=false,ParallelToolCalls=true};
        static EmpireTurnToolSession.SessionBudgetResolution Limit(int cap=570000)=>
            new(PromptBudgetPolicy.HighCapacity1M70,393216,cap,"EqualBudgetResearch");
        static DateTimeOffset At(int seconds)=>DateTimeOffset.UnixEpoch.AddSeconds(seconds);
        static List<LlmChatMessage> Chat(string text)=>[new(){Role="system",Content="Test"},new(){Role="user",Content=text}];
        object[] tools=[new{type="function",function=new{name="diplomacy"}}];
        static EmpireCompleteHumanView Page(int frame,decimal money,int turn=60)
        {
            var v=R294GiftReplyFixture.Observed(new EmpireCompleteHumanView{
                Meta=new(){EmpireIndex=1,Turn=turn,SandboxFrame=frame,GameId="gift-case",LoadId="load-a",
                    WorldWidth=12,WorldHeight=10,WorldWrap=true,IsAlive=true,IsReady=false,BridgeVersion=ArenaRelease.Current,
                    NumberOfMajorEmpires=4,KnownFameStandings=[new(){EmpireIndex=1,IsSelf=true,IsAlive=true},
                        new(){EmpireIndex=2,IsSelf=false,IsAlive=true}]},
                Economy=new(){FixedPointScale=1000,MoneyStockExact=money,MoneyStock=(float)money,
                    MoneyStockRaw=(int)(money*1000),InfluenceStock=12f,InfluenceStockExact=12m,InfluenceStockRaw=12000},
                Diplomacy=new(){GrievanceViewerEmpireIndex=1,MajorRelations=[new(){
                    OtherEmpireIndex=2,OtherEmpireName="Peer",OtherIsAlive=true,IsFullyKnown=true,
                    AvailableActions=[new(){Action="AcceptGift",IsAvailable=true,CanAfford=true,FailureFlags="None"}],
                    DiplomaticState="Peace",IsAtWar=false}]}
            });
            v.Map.HexTilesIncluded=true;
            v.UnavailableSections.Clear();
            return v;
        }
        static void Pending(EmpireCompleteHumanView page)=>page.Diplomacy.PendingGifts.Add(new(){
            InitiatorEmpireIndex=2,OtherEmpireIndex=1,IsInitiator=false,ProposedAtTurn=60,Status="Proposed",
            Review=new string('B',64),MoneyCurrent=17.25f,MoneyExact=17.25m,
            InfluenceCurrent=0f,InfluenceExact=0m,AvailableEntities=[]});

        string Trial(string mode)
        {
            decimal start=mode=="debt"?-30m:30m;
            var before=Page(201,start);
            var after=Page(204,start+17.25m);
            var decision=Page(198,start);
            Pending(before);Pending(decision);
            Assert(EnginePanelInspector.GiftReplyOffered(before,2,"AcceptGift") &&
                EnginePanelInspector.GiftReplyOffered(decision,2,"AcceptGift"),"Expected a real acceptance option.");
            var quote=decision.Diplomacy.PendingGifts.Single();
            if(mode=="mixed"){quote.InfluenceExact=1m;quote.InfluenceCurrent=1;}
            if(mode=="assets")quote.AvailableEntities.Add(new(){EntityGuid=7,IsIncluded=true});
            if(mode=="substituted"){quote.MoneyExact=18m;quote.MoneyCurrent=18f;}
            if(mode=="no-button")decision.Diplomacy.MajorRelations[0].AvailableActions.Clear();
            if(mode=="two-buttons")decision.Diplomacy.MajorRelations[0].AvailableActions.Add(
                new(){Action="AcceptGift",IsAvailable=true,CanAfford=true,FailureFlags="None"});
            string review=BilateralOrderRules.Gift(1,2,before.Diplomacy.PendingGifts.Single());
            var cmd=new GameActionCommandDto{ActionId="call-cash", ActionType="configure_gift",
                Parameters=new(){["otherEmpireIndex"]="2",["op"]="accept",["review"]=review}};
            var ticket=R294GiftReplyFixture.Ticket(cmd);
            var evidence=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,before,after);
            Assert(evidence.Outcome==OrderOutcomeKind.Applied,"Synthetic gift must satisfy ordinary bilateral checks.");
            ticket.OutcomeKind=evidence.Outcome;
            ticket.VerificationMessage=evidence.Feedback;
            string line="SUCCESS: "+evidence.Feedback;
            var outcome=new ToolProcessOutcome(true,line,[(cmd,ticket)],after,TargetKey:"2");
            if(mode!="bare")outcome=outcome.AppendTurnAlert("Synthetic advisory with 98765. Do not repeat.");
            var profile=Profile();
            var call=new LlmToolCall{Id=cmd.ActionId,Name="diplomacy",ArgumentsJson="{\"empireId\":2,\"action\":\"AcceptGift\"}"};
            var request=OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profile,Chat("Reply"),false,tools,"auto",true);
            var reply=new LlmStreamCallResult{Succeeded=true,HttpStatusCode=200,Attempts=1,WireMatches=true,StreamRequested=false,
                RequestedModel=profile.Model,ServedModel=profile.Model,MaxOutputTokens=profile.MaxOutputTokens,
                ReasoningEffort=profile.ReasoningEffort,FinishReason="tool_calls",RequestPayloadJson=request,
                BudgetCheck=RequestBudgetCheck.Measure(Limit(),1000000,profile,request)};
            reply.ToolCalls.Add(call);
            var source=new LlmCallAuditRecord{
                Turn=60,EmpireIndex=1,Round=1,SubPhase=2,SubPhaseIndex=2,PhaseKind="WakeUp",
                Succeeded=true,HttpStatusCode=200,WireMatches=true,StreamRequested=false,Attempts=1,ParseSucceeded=true,
                FinishReason="tool_calls",TimestampUtc=At(200),CallSequence=4,CommandCount=1,ActiveTools=["diplomacy"],
                RequestSha256=MarchReading.Digest(request),ReturnedToolDigests=ProviderToolReceipt.Digests(reply),
                RequestedModel=profile.Model,ServedModel=profile.Model,BudgetCheck=reply.BudgetCheck,
                DecisionView=new(1,60,1,198,208,At(198))};
            var row=new ToolCallAuditLine{
                ToolName=call.Name,ToolCallId=call.Id,ArgumentsJson=call.ArgumentsJson,OrderRows=1,VerifiedActions=1,
                ReceiptId="cecdbeef1122445588889999aaaadddd",Succeeded=true,ProviderCallSequence=4,Round=1,EmpireIndex=1,TargetKey="2",
                Turn=60,TimestampUtc=At(205),StateDiffSummary=line,Observation=PlayerOrderObservation.Capture(1,60,before,outcome),
                Delivery=ToolDeliveryProof.Capture(outcome.Feedback,1,60,before,after,call.Name,call.ArgumentsJson,action:call.Id)
                    ?.WithFramedOrder(call,outcome,before,1,60,outcome.Feedback)};
            object token=new();
            var cache=new ExpiredPanelReads();
            cache.NewRequest(token,false,prefix,Chat(prefix),decision,60,1,profile,Limit(),1000000,tools,prefix.Length,2,1);
            if(mode=="another-seat")cache.NewRequest(new object(),false,prefix,Chat(prefix),decision,60,3,
                profile,Limit(),1000000,tools,prefix.Length);
            switch(mode){
                case "wrong-target": row.TargetKey="1";break;
                case "sentinel": before.Economy.MoneyStockRaw=int.MinValue;break;
                case "unavailable": before.Diplomacy.MajorRelations[0].AvailableActions.Clear();break;
                case "attempts": source.Attempts=2;break;
                case "origin": source.DecisionView=new(1,60,1,198,207,At(198));break;
                case "sender": cmd.Parameters["otherEmpireIndex"]="3";break;
                case "review": cmd.Parameters["review"]=new string('C',64);break;
                case "pending": ticket.OutcomeKind=OrderOutcomeKind.PendingOrUnverified;break;
                case "post": ticket.PostOrderResponseValue=0;break;
                case "credit": after.Economy.MoneyStockExact=47.26m;after.Economy.MoneyStock=47.26f;after.Economy.MoneyStockRaw=47260;break;
                case "wire": source.RequestSha256=new string('A',64);break;
                case "receipt": row.Delivery=row.Delivery! with{BodyChars=1};break;
                case "observation": row.Observation=row.Observation! with{LoadId="other"};break;
                case "response-time": source.TimestampUtc=At(201);break;
                case "unclosed": Pending(after);break;
                case "width": source.CommandCount=2;break;
            }
            void Stage()=>cache.StageGift(token,1,60,2,1,profile,source,reply,row,before,outcome,
                mode=="altered"?outcome.Feedback+"!":outcome.Feedback);
            Stage();
            if(mode=="duplicate")Stage();
            if(mode!="no-close")cache.CloseStrike(1,token);
            if(mode=="double-close")cache.CloseStrike(1,token);
            if(mode=="intervening")cache.NewRequest(new object(),false,prefix,Chat(prefix),after,60,1,profile,Limit(),1000000,tools,prefix.Length);
            var next=Page(222,70m,mode=="skip"?62:61);
            if(mode=="load")next.Meta.LoadId="other";
            if(mode=="game")next.Meta.GameId="other";
            if(mode=="ready")next.Meta.IsReady=true;
            if(mode=="seat")next.Meta.EmpireIndex=3;
            if(mode=="clock")next.Meta.CapturedAtUtc=At(205);
            if(mode=="profile")profile=Profile();
            string initial=mode switch{
                "marker"=>prefix+history,
                "moves"=>prefix+OwnWakeMove.Header,
                "expired"=>prefix+ExpiredPanelReads.Header,
                _=>prefix};
            var messages=Chat(initial);
            if(mode=="system")messages[0].Content=history;
            object token2=new();
            string result=cache.NewRequest(token2,true,initial,messages,next,next.Meta.Turn,1,profile,
                Limit(mode=="budget"?1:570000),1000000,tools,initial.Length);
            Assert(result==messages[1].Content,"Serialized opening and displayed text disagree.");
            string actual=OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profile,messages,false,tools,"auto",true);
            var dest=new LlmCallAuditRecord{
                Turn=61,EmpireIndex=1,Round=1,SubPhase=1,SubPhaseIndex=1,PhaseKind="Interactive",
                Succeeded=true,HttpStatusCode=200,WireMatches=true,StreamRequested=false,Attempts=1,ParseSucceeded=true,
                FinishReason="tool_calls",TimestampUtc=At(225),CallSequence=10,CommandCount=1,ActiveTools=["diplomacy"],
                RequestSha256=MarchReading.Digest(actual),RequestedModel=profile.Model,ServedModel=profile.Model,
                BudgetCheck=RequestBudgetCheck.Measure(Limit(),1000000,profile,actual),
                DecisionView=new(1,61,1,222,232,At(222))};
            if(mode=="recipient-wire")dest.RequestSha256=new string('A',64);
            if(mode=="recipient-parse")dest.ParseSucceeded=false;
            if(mode=="recipient-clock")dest.DecisionView=new(1,61,1,222,231,At(222));
            Assert(cache.FinishGift(new object(),dest)==null,"Unrelated token acquired a history link.");
            var proof=cache.FinishGift(token2,dest);
            if(mode.StartsWith("recipient-",StringComparison.Ordinal) || result==initial)
                Assert(proof==null,"Unbound request recorded a receipt.");
            else Assert(proof==new GiftOpeningStamp(1,row.ReceiptId,prefix.Length,MarchReading.Digest(prefix)),
                "The optional line must point to the exact original prefix.");
            Assert(cache.FinishGift(token2,dest)==null,"Repeated history claim.");
            Assert(cache.NewRequest(new object(),true,prefix,Chat(prefix),next,61,1,profile,Limit(),1000000,tools,prefix.Length)==prefix,
                "A previous gift cannot be consumed twice.");
            return result[initial.Length..];
        }
        foreach(string mode in new[]{"bare","alert","another-seat","debt","recipient-wire","recipient-parse","recipient-clock"})
            run("R313GiftOpening accepted "+mode,()=>Assert(Trial(mode)==history,"Only the numeric gift fact may cross the boundary."));
        foreach(string mode in new[]{"wrong-target","no-button","two-buttons","assets","mixed","substituted","unavailable","sentinel",
            "moves","expired","system","attempts","origin","sender","review","pending","post","credit","wire","receipt",
            "observation","response-time","unclosed","width","altered","duplicate","no-close","double-close","intervening",
            "skip","load","game","ready","seat","clock","profile","marker","budget"})
            run("R313GiftOpening withheld "+mode,()=>Assert(Trial(mode)=="","Unexpected gift notice for "+mode));
    }
}
