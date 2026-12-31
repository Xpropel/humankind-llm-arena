using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private sealed record WalletCase299(R283Signing Pair,LlmEndpointProfile Profile,LlmCallAuditRecord Call,
        LlmStreamCallResult Batch,ToolCallAuditLine Row,ToolProcessOutcome Result)
    {
        internal ToolProcessOutcome Outcome=Result;
        internal void Record()
        {
            var call=Batch.ToolCalls[0];
            Row.Delivery=ToolDeliveryProof.Capture(Outcome.Feedback,1,5,Pair.Before,Pair.After,
                call.Name,call.ArgumentsJson,action:call.Id)?.WithFramedOrder(call,Outcome,Pair.Before,1,5,Outcome.Feedback);
            Row.Observation=PlayerOrderObservation.Capture(1,5,Pair.Before,Outcome);
        }
    }

    private static void RunSignedMoney299Tests(Action<string,Action> run)
    {
        const string start="Synthetic turn opening",id="bcccdddd000041eea111222233334444";
        const string signature="\n[Earlier agreement result T5 E1 F62] SignAgreement with E2 confirmed. "+
            "Military level Skirmish -> NonAggression. Historical only. Check the current agreement before acting.\n";
        const string notice="\n[Past own balance T5 E1 F59-F62] Military counteroffer with E2 quoted 4.945 Money. "+
            "Your Money then changed from 18.347 to 13.402. Cause unverified.";
        static DateTimeOffset At(int second)=>DateTimeOffset.UnixEpoch.AddSeconds(second);
        static LlmEndpointProfile Profile()=>new(){ReasoningEffort="max",
            RequireServedModelMatch=true,MaxOutputTokens=393216,Stream=false,ParallelToolCalls=true};
        static EmpireTurnToolSession.SessionBudgetResolution Budget(int limit=570000)=>
            new(PromptBudgetPolicy.HighCapacity1M70,393216,limit,"EqualBudgetResearch");
        static List<LlmChatMessage> Chat(string text)=>[new(){Role="system",Content="Synthetic"},new(){Role="user",Content=text}];
        object[] tools=[new{type="function",function=new{name="diplomacy"}}];

        static void Balance(EmpireCompleteHumanView v,int raw)
        {
            v.Economy.FixedPointScale=1000;v.Economy.MoneyStockRaw=raw;
            v.Economy.MoneyStockExact=raw/1000m;v.Economy.MoneyStock=(float)(raw/1000m);
        }
        static R283Signing Pair(bool counter)
        {
            var x=new R283Signing(counter);
            foreach(var view in new[]{x.Before,x.After}){
                view.Meta.WorldWidth=10;view.Meta.WorldHeight=9;view.Meta.IsReady=false;view.Meta.FameLeaderboardEnabled=true;
                view.Map.HexTilesIncluded=true;view.Diplomacy.GrievanceViewerEmpireIndex=1;
                foreach(var standing in view.Meta.KnownFameStandings)standing.IsAlive=true;
                var peer=view.Diplomacy.MajorRelations.Single();
                peer.CurrentLevels.Economical="LuxuryTrade";
                string level=view==x.Before?"Skirmish":"NonAggression";
                peer.CurrentLevels.Military=level;
                peer.ActiveAgreements=$"'{level}, LuxuryTrade, ClosedBorder, ShareCapitalPosition'";
                peer.NextLevels.Military=peer.MaximumLevels.Military="NonAggression";
                Balance(view,view==x.Before?18347:13402);
            }
            x.Left.PendingAgreementProposition.Category=x.Left.Conflict.Agreement.Category="Military";
            var button=x.Left.AvailableActions[0];
            button.DestinationAgreements=x.Right.ActiveAgreements;
            button.MoneyCost=counter?4.945f:0;button.MoneyCostExact=counter?4.945m:0;
            button.InfluenceCost=0;button.InfluenceCostExact=0;
            x.Bind();return x;
        }
        WalletCase299 Fixture(bool counter=true,bool alert=true)
        {
            var pair=Pair(counter);var p=Profile();var result=pair.Check();
            Assert(result.Outcome==OrderOutcomeKind.Applied && result.Feedback==
                "Confirmed SignAgreement with E2. State Peace -> Peace. Military agreement Skirmish -> NonAggression.",
                "Synthetic military signing did not reach the existing confirmation.");
            pair.Ticket.OutcomeKind=result.Outcome;pair.Ticket.VerificationMessage=result.Feedback;
            var outcome=new ToolProcessOutcome(true,"SUCCESS: "+result.Feedback,[(pair.Cmd,pair.Ticket)],pair.After);
            if(alert)outcome=outcome.AppendTurnAlert("- Synthetic stock 777. "+new string('x',272));
            var call=new LlmToolCall{Id=pair.Cmd.ActionId,Name="diplomacy",ArgumentsJson="{\"empireId\":2,\"action\":\"SignAgreement\"}"};
            string wire=OpenAiStreamingClient.BuildChatCompletionsPayloadJson(p,Chat("Synthetic reply"),false,tools,"auto",true);
            var batch=new LlmStreamCallResult{Succeeded=true,HttpStatusCode=200,Attempts=1,WireMatches=true,
                StreamRequested=false,RequestedModel=p.Model,ServedModel=p.Model,MaxOutputTokens=p.MaxOutputTokens,
                ReasoningEffort=p.ReasoningEffort,FinishReason="tool_calls",RequestPayloadJson=wire,
                BudgetCheck=RequestBudgetCheck.Measure(Budget(),1000000,p,wire)};
            batch.ToolCalls.Add(call);
            var source=new LlmCallAuditRecord{Turn=5,EmpireIndex=1,Round=1,SubPhase=3,SubPhaseIndex=3,PhaseKind="WakeUp",
                Succeeded=true,HttpStatusCode=200,WireMatches=true,StreamRequested=false,Attempts=1,ParseSucceeded=true,
                FinishReason="tool_calls",TimestampUtc=At(58),CallSequence=14,CommandCount=1,ActiveTools=["diplomacy"],
                RequestSha256=MarchReading.Digest(wire),ReturnedToolDigests=ProviderToolReceipt.Digests(batch),
                RequestedModel=p.Model,ServedModel=p.Model,BudgetCheck=batch.BudgetCheck};
            var row=new ToolCallAuditLine{ToolName=call.Name,ToolCallId=call.Id,ArgumentsJson=call.ArgumentsJson,
                ReceiptId=id,Succeeded=true,OrderRows=1,VerifiedActions=1,ProviderCallSequence=14,Round=1,
                EmpireIndex=1,Turn=5,TimestampUtc=At(63),StateDiffSummary="SUCCESS: "+result.Feedback};
            var f=new WalletCase299(pair,p,source,batch,row,outcome);f.Record();
            Assert(!alert || row.Delivery?.OrderText is {Leading:null,Trailing:not null} parts &&
                parts.Reply==ReadAlertBoundary.From(row.StateDiffSummary),"Expected the original framed alert.");
            return f;
        }

        // Follow the real receipt store across the request boundary. Never inject a balance into the history.
        bool Opening(WalletCase299 f,Action<WalletCase299>? disturb=null,Action<EmpireCompleteHumanView>? change=null,
            bool close=true,bool duplicate=false,bool twin=false,bool delivered=false,bool extra=false,
            int interruption=-1,int seat=1,int cap=570000,int guard=0,int? soft=null,string prefix=start,
            bool otherProfile=false,bool staleToken=false,bool replaced=false)
        {
            var db=new ExpiredPanelReads();var levels=new SignedLevelHistory();var exits=new RoundExitHistory();
            var pending=new WakeToolReceipts(levels,exits,1,5);object request=new();
            db.NewRequest(request,false,start,Chat(start),f.Pair.Before,5,1,f.Profile,Budget(),1000000,tools,start.Length);
            pending.Observe("diplomacy",id,f.Pair.Before,f.Outcome,true,f.Row.ToolCallId,f.Call.CallSequence);
            var signed=pending.OnlyWakeSignature ?? throw new InvalidOperationException("Missing original signature.");
            disturb?.Invoke(f);
            void Record()=>db.StageSignedMoney(request,signed,f.Profile,f.Call,f.Batch,f.Row,
                f.Pair.Before,f.Outcome,f.Outcome.Feedback);
            Record();if(duplicate)Record();
            if(delivered)pending.Delivered();
            if(replaced)levels.Keep([signed with{}]);
            pending.KeepUndelivered(true);
            if(twin)levels.Keep([signed with{Id="22226666444444448888555566665555",Frame=63,Sequence=22,RecordedAt=At(63)}]);
            if(close)db.CloseStrike(1,request);
            if(interruption>=0)db.NewRequest(new(),false,start,Chat(start),f.Pair.After,5,interruption,
                f.Profile,Budget(),1000000,tools,start.Length);
            var next=Pair(true).After;
            next.Meta.Turn=6;next.Meta.SandboxFrame=90;next.Meta.SeatObservationSequence=30;next.Meta.CapturedAtUtc=At(90);
            Balance(next,98082);
            change?.Invoke(next);
            var receiving=new WakeToolReceipts(levels,exits,seat,next.Meta.Turn);
            string text=receiving.Append(prefix,next,true);
            if(extra)text+="\n[Other history]\n";
            var keys=receiving.AgreementIds;
            if(change==null && seat==1 && !twin && !delivered)
                Assert(keys is [id] && text==prefix+signature+(extra?"\n[Other history]\n":""),
                    "The original signing line or id was lost.");
            db.TakeSignedMoney(seat,receiving);
            var p=otherProfile?Profile():f.Profile;object opening=new();
            var chat=Chat(text);
            db.NewRequest(opening,true,text,chat,next,next.Meta.Turn,seat,p,Budget(cap),1000000,tools,prefix.Length);
            var report=new PromptSectionReport{TotalChars=prefix.Length,GuardLevel=guard,SoftBudgetCharsOverride=soft};
            string original=text;
            bool Add(object owner)=>db.AddSignedMoney(receiving,owner,next,seat,next.Meta.Turn,p,Budget(cap),1000000,
                tools,chat,ref text,prefix.Length,prefix,report);
            bool shown=Add(staleToken?new object():opening);
            Assert(!Add(opening) && text==(shown?prefix+notice+signature:original) && chat[1].Content==text &&
                (keys??[]).SequenceEqual(receiving.AgreementIds??[]) && report.TotalChars==prefix.Length,
                "Balance replaced the signing suffix, changed credit or survived the first opportunity.");
            return shown;
        }
        void Block(Action<WalletCase299> disturb)=>Assert(!Opening(Fixture(),disturb),"Unbound signing balance.");
        run("R299 signer money. Sole counter signature with or without a framed notice keeps the exact receipt",()=>{
            foreach(bool alert in new[]{false,true}){
                var f=Fixture(alert:alert);var proof=f.Row.Delivery;
                Assert(Opening(f) && f.Row.Delivery==proof && proof!.HasFullBody(f.Outcome.Feedback),
                    "Missing prior signer balance or a changed notice.");
            }
            Assert(Opening(Fixture(),interruption:2),"Another seat consumed a private observation.");
            Assert(!Opening(Fixture(counter:false)),"An ordinary signature borrowed the price of a possible counter.");
        });
        run("R299 signer money. Price, payer, scales and all wallet readings must agree",()=>{
            Block(f=>f.Pair.Before.Economy.MoneyStockRaw=null);
            Block(f=>f.Pair.Before.Economy.FixedPointScale=100);
            Block(f=>f.Pair.After.Economy.MoneyStockExact=null);
            Block(f=>f.Pair.After.Economy.MoneyStockRaw++);
            Block(f=>f.Pair.Before.Economy.MoneyStock=18);
            Block(f=>Balance(f.Pair.After,13403));
            Block(f=>Balance(f.Pair.After,23292));
            Block(f=>f.Pair.Left.PendingAgreementProposition.BribeExact=null);
            Block(f=>f.Pair.Left.Conflict.Agreement.Bribe=5);
            Block(f=>f.Pair.Left.PendingAgreementProposition.InitiatorEmpireIndex=2);
            Block(f=>f.Pair.Left.PendingAgreementProposition.TurnRefused=5);
            Block(f=>f.Pair.Left.AvailableActions[0].CanAfford=false);
            Block(f=>f.Pair.Left.AvailableActions[0].MoneyCostExact=null);
            Block(f=>f.Pair.Left.AvailableActions[0].MoneyCost=5);
            Block(f=>f.Pair.Left.AvailableActions[0].InfluenceCostExact=1);
            Block(f=>f.Pair.Left.AvailableActions.Add(f.Pair.Left.AvailableActions[0]));
        });
        run("R299 signer money. Bind the tool, both clocks, reading and exact notification envelope",()=>{
            Block(f=>f.Row.StateDiffSummary+=" altered");
            Block(f=>f.Row.Delivery=f.Row.Delivery! with{OrderText=null});
            Block(f=>f.Row.Delivery=f.Row.Delivery! with{OrderText=f.Row.Delivery!.OrderText! with{Trailing=null}});
            Block(f=>f.Row.Delivery=f.Row.Delivery! with{OrderText=f.Row.Delivery!.OrderText! with{Reply=ReadAlertBoundary.From("x")}});
            Block(f=>f.Row.Delivery=f.Row.Delivery! with{BodySha256=MarchReading.Digest(f.Row.StateDiffSummary)});
            Block(f=>{f.Outcome=f.Outcome with{Feedback=f.Outcome.Feedback.Replace("777","666")};f.Record();});
            Block(f=>{f.Outcome=f.Outcome.PrependReadAlert("- Other notice");f.Record();});
            Block(f=>f.Pair.Ticket.PostOrderResponseValue=2);
            Block(f=>f.Pair.Ticket.ValidationFrame=58);
            Block(f=>f.Row.ReceiptId="11116666444444448888555566665555");
            Block(f=>f.Row.Observation=f.Row.Observation! with{ActionIds=["other"]});
            Block(f=>f.Row.ProviderCallSequence++);
            Block(f=>f.Row.TimestampUtc=At(61));
            Block(f=>f.Call.TimestampUtc=At(59));
            Block(f=>f.Call.RequestSha256=null);
            Block(f=>f.Call.OutputCapExceeded=true);
            Block(f=>f.Batch.BudgetCheck=null);
            Block(f=>f.Call.Attempts=2);
            Block(f=>f.Call.PhaseKind="Interactive");
            Block(f=>f.Batch.ToolCalls.Add(f.Batch.ToolCalls[0]));
            Block(f=>f.Pair.After.Meta.EmpireGuid++);
            Block(f=>f.Pair.Before.Diplomacy.GrievanceViewerEmpireIndex=2);
            Block(f=>f.Pair.After.Meta.SeatObservationSequence=20);
            Block(f=>f.Pair.After.Meta.BridgeVersion="0.6.19");
        });
        run("R299 signer money. Only the next same-session opening and one unsent signing object qualify",()=>{
            void Reject(Action<EmpireCompleteHumanView> change)=>Assert(!Opening(Fixture(),change:change),"Wrong opening.");
            Reject(v=>v.Meta.LoadId="other");Reject(v=>v.Meta.GameId="new");
            Reject(v=>v.Meta.EmpireGuid++);Reject(v=>v.Meta.EmpireIndex=2);
            Reject(v=>v.Meta.Turn=7);Reject(v=>v.Meta.IsReady=true);
            Reject(v=>v.Diplomacy.GrievanceViewerEmpireIndex=2);
            Reject(v=>v.Meta.CapturedAtUtc=At(63));Reject(v=>v.Meta.SeatObservationSequence=21);
            Reject(v=>v.Diplomacy.MajorRelations[0].CurrentLevels.Military="Skirmish");
            Reject(v=>v.Diplomacy.MajorRelations[0].PendingAgreementProposition=new());
            Assert(!Opening(Fixture(),seat:2) && !Opening(Fixture(),delivered:true) && !Opening(Fixture(),close:false) &&
                !Opening(Fixture(),duplicate:true) && !Opening(Fixture(),replaced:true) && !Opening(Fixture(),twin:true) &&
                !Opening(Fixture(),interruption:1) && !Opening(Fixture(),otherProfile:true) && !Opening(Fixture(),staleToken:true),
                "A stale, repeated, transferred or unrelated observation escaped.");
        });
        run("R299 signer money. Preserve the exact signature under pressure and give earlier notices priority",()=>{
            int exact=start.Length+notice.Length+signature.Length;
            Assert(Opening(Fixture(),soft:exact) && !Opening(Fixture(),soft:exact-1) && !Opening(Fixture(),cap:1) &&
                !Opening(Fixture(),guard:1) && !Opening(Fixture(),extra:true) &&
                !Opening(Fixture(),prefix:start+notice) && !Opening(Fixture(),prefix:start+id) &&
                !Opening(Fixture(),prefix:start+"\n[Earlier queue result T5]"),
                "An optional balance displaced a message or escaped budget checks.");
        });
    }
}
