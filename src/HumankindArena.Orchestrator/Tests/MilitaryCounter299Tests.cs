using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunMilitaryCounter299(Action<string,Action> run)
    {
        const string key="bbbbbbbb11114222a333444444444444",start="Synthetic opening";
        const string body="SUCCESS: Confirmed CounterAgreement with E2. State Peace -> Peace. Military offer Countered. Awaiting E2. Counter price 82.625. Current agreement remains Skirmish.";
        const string line="\n[Past counter T31 E1 F51-F54] You countered E2's Military offer. Quote 82.625 Money. Your balance matched at both readings. These readings do not confirm acceptance or payment.\n";
        static DateTimeOffset At(int n)=>DateTimeOffset.UnixEpoch.AddSeconds(n);
        static LlmEndpointProfile Profile()=>new(){ReasoningEffort="max",
            RequireServedModelMatch=true,MaxOutputTokens=393216,Stream=false,ParallelToolCalls=true};
        static EmpireTurnToolSession.SessionBudgetResolution Limit(int max=570000)=>
            new(PromptBudgetPolicy.HighCapacity1M70,393216,max,"EqualBudgetResearch");
        static List<LlmChatMessage> Chat(string text)=>[new(){Role="system",Content="Synthetic"},new(){Role="user",Content=text}];
        object[] tools=[new{type="function",function=new{name="diplomacy"}}];
        static MajorDiplomaticRelationDto Peer(EmpireCompleteHumanView v)=>v.Diplomacy.MajorRelations.Single();
        static EmpireCompleteHumanView View(int step)
        {
            // Decision, action input, returned view and the next ordinary opening.
            var v=new EmpireCompleteHumanView();
            var m=v.Meta;
            m.GameId="example";m.LoadId="same";m.BridgeVersion="0.6.20";m.IsAlive=true;m.IsReady=false;
            m.EmpireIndex=1;m.EmpireGuid=101;m.NumberOfMajorEmpires=4;m.WorldWidth=10;m.WorldHeight=9;
            m.FameLeaderboardEnabled=true;m.Turn=step==3?32:31;
            m.SandboxFrame=step switch {0=>49,1=>51,2=>54,_=>103};
            m.CapturedAtUtc=At(step switch {0=>0,1=>2,2=>3,_=>6});m.SeatObservationSequence=35+step;
            m.KnownFameStandings=[new(){EmpireIndex=1,IsSelf=true,IsAlive=true},new(){EmpireIndex=2,IsAlive=true}];
            v.Map.HexTilesIncluded=true;v.UnavailableSections.Clear();v.Diplomacy.GrievanceViewerEmpireIndex=1;
            bool countered=step==2;
            var r=new MajorDiplomaticRelationDto{OtherEmpireIndex=2,IsFullyKnown=true,OtherIsAlive=true,
                DiplomaticState="Peace",IsAtWar=false,TurnWhenStateBegun=23,WarInitiatorEmpireIndex=-1,WarStartingTurn=-1,
                CurrentLevels=new(){Military=step==3?"NonAggression":"Skirmish"},
                NextLevels=new(){Military="NonAggression"},MaximumLevels=new(){Military="NonAggression"},
                Conflict=new(){ViewerEmpireIndex=1,PartnerEmpireIndex=2,EffectiveState="Peace",RelationState="Peace"}};
            if(step!=3){
                DiplomaticPropositionDto Term()=>new(){Category="Military",Status=countered?"Countered":"Proposed",
                    TurnProposed=31,InitiatorEmpireIndex=2,SignerEmpireIndex=countered?2:1,Bribe=82.625f,BribeExact=82.625m};
                r.PendingAgreementProposition=Term();r.Conflict.Agreement=Term();
                r.AvailableActions.Add(new(){Action="CounterAgreement",IsAvailable=!countered,CanAfford=true,
                    FailureFlags=countered?"WrongEmpire, AlreadyCountered":"None",InfluenceCost=0,InfluenceCostExact=0});
            }
            v.Diplomacy.MajorRelations=[r];v.Diplomacy.NumberOfWars=0;
            v.Economy.FixedPointScale=1000;v.Economy.MoneyStockRaw=step==3?600000:411375;
            v.Economy.MoneyStockExact=step==3?600m:411.375m;v.Economy.MoneyStock=step==3?600f:411.375f;
            return v;
        }
        PeaceCase Example()
        {
            var profile=Profile();var before=View(1);var after=View(2);
            var cmd=new GameActionCommandDto{ActionType="diplomatic_action",ActionId="counter",
                Parameters={{"action","CounterAgreement"},{"otherEmpireIndex","2"},
                    {"review",BilateralOrderRules.Reply(1,Peer(before),"CounterAgreement")}}};
            var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                OrderType="OrderDiplomaticAction",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
            var verdict=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,before,after);
            Assert(verdict.Outcome==OrderOutcomeKind.Applied && "SUCCESS: "+verdict.Feedback==body,
                "Synthetic military counter did not produce the expected host result");
            ticket.OutcomeKind=verdict.Outcome;ticket.VerificationMessage=verdict.Feedback;
            var outcome=new ToolProcessOutcome(true,body,[(cmd,ticket)],after,TargetKey:"2");
            var call=new LlmToolCall{Id=cmd.ActionId,Name="diplomacy",ArgumentsJson="{\"action\":\"CounterAgreement\",\"empireId\":2}"};
            string payload=OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profile,Chat("Wake"),false,tools,"auto",true);
            var batch=new LlmStreamCallResult{Succeeded=true,HttpStatusCode=200,Attempts=1,WireMatches=true,StreamRequested=false,
                RequestedModel=profile.Model,ServedModel=profile.Model,MaxOutputTokens=profile.MaxOutputTokens,
                ReasoningEffort=profile.ReasoningEffort,FinishReason="tool_calls",RequestPayloadJson=payload,
                BudgetCheck=RequestBudgetCheck.Measure(Limit(),1000000,profile,payload)};
            batch.ToolCalls.Add(call);
            var source=new LlmCallAuditRecord{Turn=31,EmpireIndex=1,Round=2,SubPhase=2,SubPhaseIndex=2,PhaseKind="WakeUp",
                Succeeded=true,HttpStatusCode=200,WireMatches=true,StreamRequested=false,Attempts=1,ParseSucceeded=true,
                FinishReason="tool_calls",TimestampUtc=At(1),CallSequence=14,CommandCount=1,ActiveTools=["diplomacy"],
                DecisionView=new(1,31,1,49,35,At(0)),ActiveToolCount=1,RequestSha256=MarchReading.Digest(payload),
                ReturnedToolDigests=ProviderToolReceipt.Digests(batch),RequestedModel=profile.Model,ServedModel=profile.Model,
                BudgetCheck=batch.BudgetCheck};
            var row=new ToolCallAuditLine{ToolName=call.Name,ToolCallId=call.Id,ArgumentsJson=call.ArgumentsJson,
                ReceiptId=key,Succeeded=true,OrderRows=1,VerifiedActions=1,ProviderCallSequence=14,Round=2,
                EmpireIndex=1,Turn=31,TimestampUtc=At(4),TargetKey="2",StateDiffSummary=body};
            // Reuse the synthetic row recorder only. No signing or cultural receipt is eligible.
            var f=new PeaceCase(profile,before,outcome,source,batch,row);
            f.Record();return f;
        }
        ExpiredPanelReads Stage(PeaceCase f,EmpireCompleteHumanView? decision=null,string mode="")
        {
            var db=new ExpiredPanelReads();var token=new object();
            db.NewRequest(token,false,start,Chat(start),decision??View(0),31,1,f.Profile,Limit(),1000000,tools,
                start.Length,mode=="ordinary"?0:2,2);
            void Send()=>db.StageMilitaryCounter(token,1,f.Profile,f.Call,f.Batch,f.Row,f.Before,f.Outcome,f.Outcome.Feedback);
            if(mode=="premature")db.CloseStrike(1,token);
            Send();
            if(mode=="duplicate")Send();
            if(mode!="unclosed")db.CloseStrike(1,token);
            if(mode=="double-close")db.CloseStrike(1,token);
            if(mode=="late")Send();
            if(mode is "later" or "foreign")
                db.NewRequest(new object(),false,start,Chat(start),f.After,31,mode=="foreign"?2:1,
                    f.Profile,Limit(),1000000,tools,start.Length);
            return db;
        }
        string Open(ExpiredPanelReads state,LlmEndpointProfile profile,EmpireCompleteHumanView? opening=null,
            int seat=1,int max=570000,int? offset=null,string text=start,bool ordinary=true,bool extra=false,
            int guard=0,int? soft=null,string? system=null)
        {
            var view=opening??View(3);var chat=Chat(text);var token=new object();string source=text;
            if(extra)chat.Add(new(){Role="tool",Content="Synthetic"});
            if(system!=null)chat[0].Content=system;
            var report=new PromptSectionReport{TotalChars=text.Length,GuardLevel=guard,SoftBudgetCharsOverride=soft};
            state.NewRequest(token,ordinary,text,chat,view,view.Meta.Turn,seat,profile,Limit(max),1000000,tools,offset??text.Length);
            Assert(state.AddPeace(token,view,seat,view.Meta.Turn,profile,Limit(max),1000000,tools,chat,ref text,offset??text.Length)==null,
                "Counter produced a treaty link");
            state.AppendMilitaryCounter(token,view,seat,view.Meta.Turn,profile,Limit(max),1000000,tools,chat,
                ref text,offset??text.Length,source,report);
            Assert(chat[1].Content==text && report.TotalChars==source.Length,"Prompt and chat diverged");
            var second=Chat(start);string probe=start;
            state.AppendMilitaryCounter(token,View(3),seat,32,profile,Limit(),1000000,tools,second,ref probe,start.Length,
                start,new(){TotalChars=start.Length});
            Assert(probe==start,"The opening token was reusable");
            return text;
        }
        void No(Action<PeaceCase> mutate,bool record=true)
        {
            var f=Example();mutate(f);if(record)f.Record();
            Assert(Open(Stage(f),f.Profile)==start,"A mismatched counter survived");
        }

        run("R299 Military counter. A single wake can leave a historical quote without a signature or cash claim",()=>{
            var f=Example();
            Assert(SignedLevelReceipt.Capture(key,1,31,f.Before,f.Outcome)==null &&
                OwnWakeCounter.Capture(key,"counter",14,1,31,f.Before,f.Outcome)==null,"Overlapping receipt categories");
            var db=Stage(f);
            Assert(Open(db,f.Profile,seat:2)==start,"Other player received this counter");
            Assert(Open(db,f.Profile)==start+line && Open(db,f.Profile)==start,"Missing or repeated historical line");
            var next=View(3);
            Peer(next).CurrentLevels.Military="Skirmish";
            next.Economy.MoneyStockRaw=null;next.Economy.MoneyStockExact=null;next.Economy.MoneyStock=null;
            Assert(Open(Stage(f,mode:"foreign"),f.Profile,next)==start+line,
                "A different seat or later balance affected the historical quote");
            f.Call.DecisionView=null;
            Assert(Open(Stage(f),f.Profile)==start+line,"A live selection lacks the optional ledger marker");
        });
        run("R299 Military counter. Bind the live offer, both mirrors, terms, roles, price and own balance",()=>{
            No(f=>Peer(f.Before).PendingAgreementProposition.SignerEmpireIndex=2);
            No(f=>Peer(f.After).Conflict.Agreement.SignerEmpireIndex=1);
            No(f=>Peer(f.After).Conflict.Agreement.TurnRefused=31);
            No(f=>Peer(f.After).PendingAgreementProposition.InitiatorEmpireIndex=1);
            No(f=>Peer(f.After).Conflict.Agreement.Category="Cultural");
            No(f=>Peer(f.After).Conflict.Agreement=null);
            No(f=>Peer(f.After).PendingAgreementProposition.BribeExact=82.626m);
            No(f=>Peer(f.After).Conflict.Agreement.Bribe=82.5f);
            No(f=>Peer(f.Before).CurrentLevels.Military="NonAggression");
            No(f=>Peer(f.After).NextLevels.Military="Unknown");
            No(f=>Peer(f.After).MaximumLevels.Military="Unknown");
            No(f=>Peer(f.After).AvailableActions.Single().IsAvailable=true);
            No(f=>Peer(f.After).AvailableActions.Single().FailureFlags="None");
            No(f=>Peer(f.Before).AvailableActions.Single().MoneyCostExact=0);
            No(f=>Peer(f.Before).AvailableActions.Single().CanAfford=false);
            No(f=>Peer(f.After).AvailableActions.Add(Peer(f.After).AvailableActions.Single()));
            No(f=>f.After.Economy.MoneyStockExact=null);
            No(f=>f.Before.Economy.MoneyStockRaw=null);
            No(f=>f.After.Economy.MoneyStock=411f);
            No(f=>f.After.Economy.FixedPointScale=100);
            No(f=>{f.After.Economy.MoneyStock=412;f.After.Economy.MoneyStockExact=412;f.After.Economy.MoneyStockRaw=412000;});
        });
        run("R299 Military counter. Bind the order, request, receipt, exact host body and verified outcome",()=>{
            No(f=>f.Call.WireMatches=false);No(f=>f.Call.Attempts=2);No(f=>f.Call.CommandCount=2);
            No(f=>f.Call.RequestSha256=new string('A',64));No(f=>f.Call.ReturnedToolDigests=[]);
            No(f=>f.Call.SubPhase=3);No(f=>f.Call.PhaseKind="Interactive");No(f=>f.Call.Round=3);
            No(f=>f.Batch.ToolCalls.Add(new(){Id="extra",Name="view_panel",ArgumentsJson="{}"}));
            No(f=>f.Row.ProviderCallSequence=13);No(f=>f.Row.ToolCallId="crossed");No(f=>f.Row.ReceiptId=new string('0',32));
            No(f=>f.Row.TargetKey="1");No(f=>f.Row.OrderRows=2);No(f=>f.Row.VerifiedActions=0);
            No(f=>f.Row.StateDiffSummary="SUCCESS: synthetic");
            No(f=>f.Ticket.PostOrderResponseValue=2);No(f=>f.Ticket.OrderResponse="Invalid");
            No(f=>f.Ticket.IsTimeout=true);No(f=>f.Ticket.OutcomeKind=OrderOutcomeKind.PendingOrUnverified);
            No(f=>f.Cmd.Parameters["review"]=new string('B',64));No(f=>f.Cmd.Parameters["otherEmpireIndex"]="02");
            No(f=>f.Ticket.VerificationMessage+=".");
            No(f=>f.Row.Delivery=f.Row.Delivery! with{ReturnedObservation=38},false);
            No(f=>f.Row.Delivery=f.Row.Delivery! with{InputCapturedAtUtc=At(2).ToOffset(TimeSpan.FromHours(1))},false);
            No(f=>f.Row.Delivery=f.Row.Delivery! with{BodySha256=new string('D',64)},false);
            No(f=>f.Row.Observation=f.Row.Observation! with{ActionIds=["another"]},false);
            No(f=>{
                string fake=body.Replace("82.625","83.625",StringComparison.Ordinal);
                f.Ticket.VerificationMessage=fake["SUCCESS: ".Length..];
                f.Row.StateDiffSummary=fake;
                f.Outcome=f.Outcome with{Feedback=fake};
            });
            No(f=>{
                f.Outcome=f.Outcome.AppendTurnAlert("- Synthetic update");
                f.Row.StateDiffSummary=f.Outcome.Feedback;
            });
            No(f=>{
                f.Row.ArgumentsJson=f.Batch.ToolCalls.Single().ArgumentsJson="{\"action\":\"CounterAgreement\",\"empireId\":2,\"empireId\":2}";
                f.Call.ReturnedToolDigests=ProviderToolReceipt.Digests(f.Batch);
            });
        });
        run("R299 Military counter. Reject crossed decision clocks, recycled phases and mutable evidence",()=>{
            No(f=>f.Call.DecisionView=f.Call.DecisionView! with{SeatObservation=36});
            No(f=>f.Call.TimestampUtc=At(0));No(f=>f.Call.TimestampUtc=At(2));
            No(f=>f.Before.Meta.SeatObservationSequence=35);No(f=>f.After.Meta.SeatObservationSequence=36);
            No(f=>f.After.Meta.SandboxFrame=51);No(f=>f.Row.TimestampUtc=At(2));
            No(f=>f.After.Meta.CapturedAtUtc=At(2));No(f=>f.After.Meta.LoadId="changed");
            No(f=>f.Before.Meta.EmpireGuid=102);No(f=>f.After.Meta.EmpireIndex=2);
            No(f=>Peer(f.After).Conflict.ViewerEmpireIndex=2);
            var valid=Example();
            foreach(string mode in new[]{"ordinary","unclosed","premature","duplicate","double-close","late","later"})
                Assert(Open(Stage(valid,mode:mode),valid.Profile)==start,"Invalid source lifetime: "+mode);
            var decision=View(0);
            Peer(decision).PendingAgreementProposition.Bribe=Peer(decision).Conflict.Agreement.Bribe=81f;
            Peer(decision).PendingAgreementProposition.BribeExact=Peer(decision).Conflict.Agreement.BribeExact=81m;
            Assert(Open(Stage(valid,decision),valid.Profile)==start,"Changed the reviewed offer before dispatch");
            decision=View(0);decision.Diplomacy.MajorRelations.Add(Peer(decision));
            Assert(Open(Stage(valid,decision),valid.Profile)==start,"Ambiguous decision");
        });
        run("R299 Military counter. Require the immediate clean opening in this seat, game, load and profile",()=>{
            var f=Example();
            void Miss(Action<EmpireCompleteHumanView> change){
                var next=View(3);change(next);
                Assert(Open(Stage(f),f.Profile,next)==start,"Unbound counter on the following turn");
            }
            Miss(v=>v.Meta.Turn++);Miss(v=>v.Meta.EmpireGuid++);Miss(v=>v.Meta.EmpireIndex=2);
            Miss(v=>v.Meta.GameId="other");Miss(v=>v.Meta.LoadId="new");
            Miss(v=>v.Meta.IsReady=true);Miss(v=>v.Meta.IsAlive=false);Miss(v=>v.Meta.WorldWidth++);
            Miss(v=>v.Meta.SandboxFrame=54);Miss(v=>v.Meta.SeatObservationSequence=37);
            Miss(v=>v.Meta.CapturedAtUtc=At(4));Miss(v=>v.Diplomacy.GrievanceViewerEmpireIndex=2);
            Miss(v=>Peer(v).OtherIsAlive=false);Miss(v=>Peer(v).OtherEmpireIndex=3);
            Miss(v=>Peer(v).TurnWhenStateBegun++);Miss(v=>Peer(v).Conflict.Agreement=Peer(f.After).Conflict.Agreement);
            Miss(v=>Peer(v).PendingAgreementProposition=Peer(f.Before).PendingAgreementProposition);
            Miss(v=>v.Diplomacy.MajorRelations.Add(Peer(v)));
            Assert(Open(Stage(f),Profile())==start,"New endpoint instance inherited a previous session");
            var db=Stage(f);
            Assert(Open(db,f.Profile,ordinary:false)==start && Open(db,f.Profile)==start,"Deferred opening notice");
        });
        run("R299 Military counter. Preserve every higher priority ending and all input budgets",()=>{
            var f=Example();
            foreach(string marker in new[]{"[Earlier agreement result","[Earlier queue result","[Earlier battle result",
                "[Prior buyout T","[Own moves T",ExpiredPanelReads.Header,ExpiredPanelReads.StrikeHeader,
                OwnWakeMove.Header,OwnWakeCounter.Header,"[pAsT cOuNtEr T"}){
                string prior=start+"\n"+marker+" fixture";
                Assert(Open(Stage(f),f.Profile,text:prior)==prior,"Displaced historical text");
            }
            Assert(Open(Stage(f),f.Profile,text:start+"\nkept",offset:start.Length)==start+"\nkept","Moved a protected ending");
            Assert(Open(Stage(f),f.Profile,system:"[PAST COUNTER T")==start,"System marker collision");
            Assert(Open(Stage(f),f.Profile,guard:1)==start && Open(Stage(f),f.Profile,extra:true)==start,
                "Compacted or continued the wrong opening");
            int chars=start.Length+line.Length;
            Assert(Open(Stage(f),f.Profile,soft:chars)==start+line &&
                Open(Stage(f),f.Profile,soft:chars-1)==start,"Unexpected character budget boundary");
            string wire=OpenAiStreamingClient.BuildChatCompletionsPayloadJson(f.Profile,Chat(start+line),false,tools,"auto",true);
            int cap=checked((int)RequestBudgetCheck.Measure(Limit(),1000000,f.Profile,wire)!.EstimatedInputTokens);
            Assert(Open(Stage(f),f.Profile,max:cap)==start+line,"Exact wire cap did not fit");
            var db=Stage(f);
            Assert(Open(db,f.Profile,max:cap-1)==start && Open(db,f.Profile)==start,"Over-budget reminder escaped or retried");
        });
    }
}
