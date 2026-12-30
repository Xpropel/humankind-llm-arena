using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    internal static void RunClosingProcessionTests(Action<string,Action> run)
    {
        const string action="city_admin",effect="Status_Settlement_Procession";
        const string expected="[Prior procession T12 E0 F7 O8] City 17 showed a running procession (2/2t). Quote 60 Money. Treasury then 100 -> 40. T13 F13 O10: T12 status still listed (1/2t). Do not resubmit.\n";
        static DateTimeOffset At(int n)=>DateTimeOffset.UnixEpoch.AddSeconds(n);
        static LlmEndpointProfile Profile()=>new(){ProviderName="XS",Model="deepseek-v4.1-flash-1214",ReasoningEffort="max",
            MaxOutputTokens=393216,RequireServedModelMatch=true,ParallelToolCalls=true,Stream=false};

        static EmpireCompleteHumanView Home(int i)
        {
            var v=FieldView(0);var m=v.Meta;
            v.UnavailableSections.Clear();m.GameId="trial";m.LoadId="same";m.BridgeVersion="0.6.20";m.WorldSeed=null;
            m.EmpireIndex=0;m.IsAlive=true;m.IsReady=false;m.Turn=i==3?13:12;m.EmpireGuid=11;m.NumberOfMajorEmpires=4;
            m.WorldWidth=10;m.WorldHeight=8;m.SandboxFrame=4+3*i;m.SeatObservationSequence=7+i;
            m.CapturedAtUtc=At(new[]{2,3,6,8}[i]);
            int cash=i==0?100:i==3?71:40;
            v.Economy.FixedPointScale=1000;v.Economy.MoneyStock=cash;v.Economy.MoneyStockExact=cash;v.Economy.MoneyStockRaw=cash*1000;
            v.Map.HexTilesIncluded=true;
            v.Map.ExploredHexTiles=[new(){TileIndex=11,Column=1,Row=1,TerritoryIndex=3,VisibilityState="LiveVisible"}];
            v.Map.ExploredTerritories=[new(){TerritoryIndex=3,OwnerEmpireIndex=0,SettlementGuid=17,
                SettlementStatus="City",SettlementCenterTileIndex=11,Claimed=true,IsOwnedByCity=true}];
            v.Settlements=[new(){SettlementGuid=17,Name="Centre",Status="City",MainTerritoryIndex=3,
                AttachedTerritoryIndices=[3],TileIndex=11,Column=1,Row=1,StabilityTarget=80,
                LiveMeasures=new(){FollowerCount=0,ExactYields=new(){Faith=8,StabilityTarget=80},
                    SumOfFaithInSettlement=8,SumOfFaithInSettlementExact=8},
                ProcessionAction=new(){ActionName="Procession",StatusDefinitionName=effect,EffectDurationTurns=2,
                    IsAvailable=i==0,FailureFlags=i==0?"None":"ActionNotReady",CooldownDuration=2,EffectIsPermanent=false,
                    RemainingCooldown=i==0?null:i==3?1:2,MoneyCost=60,MoneyCostExact=60,PopulationCostExact=0,InfluenceCostExact=0}}];
            v.Settlements[0].Yields.Faith=8;
            if(i>0)v.Settlements[0].ActiveStatuses=[new(){DefinitionName=effect,
                TurnWhenApplied=12,InitialDuration=2,RemainingTurns=i==3?1:2,State="Running"}];
            return v;
        }

        static string Open(ClosingCash owner,LlmEndpointProfile profile,EmpireCompleteHumanView v,string prompt,
            out ClosingCash.Pass pass,int round,string variant="")
        {
            int limit=variant=="limit"?prompt.Length:420000;
            var messages=new List<LlmChatMessage>{new(){Role="system",Content=variant=="sys"?ClosingProcession.Header:"fixture"},
                new(){Role="user",Content=prompt}};
            if(variant=="reply")messages.Add(new(){Role="tool",Content="synthetic"});
            var budget=new EmpireTurnToolSession.SessionBudgetResolution(PromptBudgetPolicy.HighCapacity1M70 with{
                TargetUserPromptChars=limit},profile.MaxOutputTokens,variant=="tokens"?1:570000,"EqualBudgetResearch");
            var value=owner.Begin(out var p,variant!="wake",profile,v.Meta.Turn,v.Meta.EmpireIndex,round,v,prompt,
                messages,budget,1000000,[new{type="function",function=new{name="view_panel"}}],prompt.Length);
            pass=p!;
            Assert(messages[1].Content==value,"Mismatched opening");
            return value;
        }
        static void Try(string variant)
        {
            var p=Profile();var holder=new ClosingCash();
            var a=Home(0);var b=Home(1);var g=Home(2);var next=Home(3);
            Open(holder,p,a,"Earlier",out var pass,3);
            Assert(pass!=null,"Synthetic profile not accepted");
            var cmd=new GameActionCommandDto{ActionId="applied",ActionType="settlement_procession",
                Parameters=new(){["settlementGuid"]="17"}};
            var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,OrderType="OrderSettlementStartProcession",
                Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
            var verified=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,ticket,a,b);
            Assert(verified.Outcome==OrderOutcomeKind.Applied,"Synthetic status not running");
            ticket.OutcomeKind=verified.Outcome;ticket.VerificationMessage=verified.Feedback;
            var result=new ToolProcessOutcome(true,"SUCCESS: "+verified.Feedback,[(cmd,ticket)],b)
                .AppendTurnAlert("- **Updated this turn** Money=40");
            var item=new LlmToolCall{Name=action,Id=cmd.ActionId,
                ArgumentsJson=variant=="wrong-city"?"{\"op\":\"procession\",\"cityId\":\"19\"}":"{\"op\":\"procession\",\"cityId\":\"17\"}"};
            var note=new LlmToolCall{Name="save_notes",Id="save",ArgumentsJson="{}"};
            var end=new LlmToolCall{Name="end_turn",Id="end",ArgumentsJson="{}"};
            var batch=new LlmStreamCallResult{Succeeded=true,ToolCalls=[item,note,end]};
            var source=new LlmCallAuditRecord{EmpireIndex=0,Turn=12,Round=3,SubPhase=1,SubPhaseIndex=1,PhaseKind="Interactive",
                Succeeded=true,ParseSucceeded=true,HttpStatusCode=200,WireMatches=true,StreamRequested=false,
                FinishReason="tool_calls",CallSequence=15,TimestampUtc=At(1),RequestSha256=new string('A',64),
                RequestedModel=p.Model,ServedModel=p.Model,ReturnedToolDigests=ProviderToolReceipt.Digests(batch),
                ActiveTools=[action,note.Name,end.Name],BudgetCheck=new("EqualBudgetResearch",570000,393216,1000000,250,null,100,null)};
            var row=new ToolCallAuditLine{ToolName=action,ToolCallId=item.Id,ArgumentsJson=item.ArgumentsJson,TimestampUtc=At(4),
                Turn=12,Round=3,EmpireIndex=0,ProviderCallSequence=15,OrderRows=1,ReceiptId="12345678123456781234567812345678",
                VerifiedActions=1,Succeeded=true,Observation=PlayerOrderObservation.Capture(0,12,a,result),
                Delivery=ToolDeliveryProof.Capture(result.Feedback,0,12,a,b,action,item.ArgumentsJson,action:item.Id)};
            var saved=new ToolCallAuditLine{ToolName=note.Name,ToolCallId=note.Id,ArgumentsJson=note.ArgumentsJson,TimestampUtc=At(5),
                Turn=12,Round=3,EmpireIndex=0,ProviderCallSequence=15,OrderRows=1,Succeeded=true,
                Delivery=ToolDeliveryProof.Capture("Saved",0,12,b,b)};
            var gate=new ToolCallAuditLine{ToolName=end.Name,ToolCallId=end.Id,ArgumentsJson=end.ArgumentsJson,TimestampUtc=At(7),
                Turn=12,Round=3,EmpireIndex=0,ProviderCallSequence=15,Succeeded=true,IsEndTurnGate=true,
                GateDecision=new(1,"Interactive",true,0,[]),Delivery=ToolDeliveryProof.Capture("Gate",0,12,g,g)};
            var observed=new FinalBatchObservations();observed.Observe(15,0,12,action,a,result);
            var rows=observed.For(15,g);
            Assert(rows.Length==1 && rows[0]==new FinalToolObservation(12,0,7,action,1),"Existing count must not change");
            string text=StrategicNotebookPromptRenderer.RenderForPrompt(
                new(){EmpireIndex=0,GameId="trial",LoadId="same",LastUpdatedTurn=12,FinalBatch=rows.ToList()});
            if(variant=="label")text+="\n"+ClosingProcession.Header;
            if(variant=="changed")text=text.Replace("verified=1 F7","verified=1 F6");
            if(variant=="unsigned")source.WireMatches=false;
            if(variant=="altered")row.Delivery=ToolDeliveryProof.Capture(result.Feedback+"extra",0,12,a,b,action,item.ArgumentsJson,action:item.Id);
            if(variant=="clock")b.Meta.CapturedAtUtc=At(1);
            if(variant=="wrong-note")saved.ToolCallId="other";
            if(variant=="status")b.Settlements[0].ActiveStatuses[0].State="TimedOut";
            if(variant=="quote")a.Settlements[0].ProcessionAction.MoneyCostExact=59;
            if(variant=="gate")gate.DegradedSoftGatePass=true;
            if(variant=="gate-view")g.Settlements[0].ActiveStatuses.Clear();
            if(variant=="order")ticket.PostOrderResponseValue=2;
            pass!.Bind(source,batch,3);
            pass.Observe(row,a,result);
            if(variant=="repeat")pass.Observe(row,a,result);
            if(variant!="skipped-note")pass.Observe(saved,b,new ToolProcessOutcome(true,"Saved",[],b));
            pass.Release(gate,g,rows);
            if(variant=="game")next.Meta.GameId="other";
            if(variant=="load")next.Meta.LoadId="other";
            if(variant=="empire")next.Meta.EmpireGuid++;
            if(variant=="seat")next.Meta.EmpireIndex=1;
            if(variant=="later")next.Meta.Turn++;
            if(variant=="incomplete")next.UnavailableSections.Add("Map");
            if(variant=="fog")next.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged";
            if(variant=="removed")next.Settlements[0].ActiveStatuses.Clear();
            if(variant=="refreshed")next.Settlements[0].ActiveStatuses[0].TurnWhenApplied++;
            if(variant=="unchanged")next.Settlements[0].ActiveStatuses[0].RemainingTurns=2;
            if(variant=="duplicate")next.Settlements.Add(next.Settlements[0]);
            if(variant=="foreign")next.Map.ExploredTerritories[0].OwnerEmpireIndex=1;
            if(variant=="stale")next.Meta.SeatObservationSequence=g.Meta.SeatObservationSequence;
            var answer=Open(holder,variant=="profile"?Profile():p,next,text,out _,variant=="round"?2:1,variant);
            Assert(answer==(variant==""?expected+text:text),"Unexpected procession history "+variant);
            Assert(Open(new ClosingCash(),p,next,text,out _,1)==text,"L4 alone cannot mint a notice");
            if(variant!="seat")Assert(Open(holder,p,Home(3),text,out _,1)==text,"A skipped or spent opportunity must not repeat");
        }
        run("Closing procession. Dated own status before unchanged count-only L4",()=>Try(""));
        run("Closing procession. Exact issue and nondegraded release",()=>{
            foreach(string part in new[]{"wrong-city","clock","quote","order","unsigned","altered","wrong-note","skipped-note",
                "status","gate","gate-view","repeat","changed"})Try(part);
        });
        run("Closing procession. No stale, copied or unsupported claims",()=>{
            foreach(string part in new[]{"game","load","empire","seat","profile","later","incomplete","duplicate","refreshed",
                "removed","unchanged","foreign","fog","stale","label","sys","reply","tokens","wake","round","limit"})Try(part);
        });
    }
}
