using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private sealed record CashLastCase(EmpireCompleteHumanView Input,ToolProcessOutcome Outcome,
        ToolCallAuditLine Purchase,ToolCallAuditLine Gate,EmpireCompleteHumanView Released,EmpireCompleteHumanView Opening,
        LlmCallAuditRecord Source,LlmStreamCallResult Batch,FinalToolObservation[] Rows);

    // Static DTOs only. Do not use the persistent notebook store or any endpoint.
    internal static void RunClosingCashTests(Action<string,Action> run)
    {
        const string item="Extension_Base_PublicOrder";
        const string receipt="101112131415161718191a1b1c1d1e1f";
        const string note="[Prior buyout T49 E2 F320] City 1893 completed Extension_Base_PublicOrder (queue ID 848). Paid 144 Money. Treasury then 1670.343 -> 1526.343. T50 F375: district still visible, queue empty, treasury 1760.76.\n";
        static LlmEndpointProfile Profile()=>new(){ProviderName="XS",Model="deepseek-v4.1-flash-1214",ReasoningEffort="max",
            RequireServedModelMatch=true,MaxOutputTokens=393216,Stream=false,ParallelToolCalls=true};
        static DateTimeOffset At(int n)=>DateTimeOffset.UnixEpoch.AddSeconds(n);
        static EmpireCompleteHumanView State(int i)
        {
            var v=FieldView(2);var m=v.Meta;
            v.UnavailableSections.Clear();m.GameId="synthetic";m.LoadId="same";m.BridgeVersion="0.6.20";m.WorldSeed=null;
            m.WorldWidth=76;m.WorldHeight=43;m.EmpireIndex=2;m.NumberOfMajorEmpires=4;m.EmpireGuid=20;
            m.Turn=i==3?50:49;m.IsAlive=true;m.IsReady=false;m.SandboxFrame=new[]{317,320,323,375}[i];
            m.SeatObservationSequence=new[]{141,142,143,155}[i];m.CapturedAtUtc=At(new[]{2,3,5,7}[i]);
            int raw=i==0?1670343:i==3?1760760:1526343;
            v.Economy.FixedPointScale=1000;v.Economy.MoneyStockRaw=raw;
            v.Economy.MoneyStockExact=raw/1000m;v.Economy.MoneyStock=(float)(raw/1000m);
            string def=i==0?"Extension_Old":item;
            v.Map.HexTilesIncluded=true;v.Map.ExploredHexTiles=[
                new(){TileIndex=354,Column=50,Row=4,TerritoryIndex=9,VisibilityState="LiveVisible",VisibleDistrictGuid=1957,DistrictName=def}];
            v.Settlements=[new(){SettlementGuid=1893,Column=53,Row=4,TileIndex=357,MainTerritoryIndex=9,Status="City",
                ConstructionQueue=[],ObservedConstructionQueueLength=i==0?1:0,Districts=[
                    new(){TileIndex=354,Column=50,Row=4,DistrictType="Extension",DistrictGuid=1957,DefinitionName=def,
                        InactiveFlags="None",ExtractResource=false}]}];
            if(i==0)v.Settlements[0].ConstructionQueue.Add(new(){QueueIndex=0,ConstructionId=848,DefinitionName=item,
                TargetTileIndex=354,TargetColumn=50,TargetRow=4});
            return v;
        }

        static CashLastCase Fixture()
        {
            var a=State(0);var b=State(1);var g=State(2);
            var cmd=new GameActionCommandDto{ActionId="paid",ActionType="buyout_construction",
                Parameters=new(){["constructionId"]="848",["constructionIndex"]="0",["settlementGuid"]="1893",["currency"]="Money"}};
            const string order="OrderBuyoutConstructionAt";
            var proof=new OwnBuyoutCompletionDto{GameId="synthetic",LoadId="same",ViewerEmpireIndex=2,Turn=49,
                ActionId=cmd.ActionId,SettlementGuid=1893,ConstructionId=848,TileIndex=354,DefinitionName=item,OrderType=order,
                Completed=true,HasBeenBoughtOut=true,OrderCurrencyType="Money",HasBeenBuyWith="Money",FailureFlags="None",MoneyPaidExact=144m};
            var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,OrderType=order,Succeeded=true,
                OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,ObservedBuyout=proof};
            var original=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2,cmd,ticket,a,b);
            Assert(original.Outcome==OrderOutcomeKind.Applied,"Synthetic purchase");
            ticket.OutcomeKind=original.Outcome;ticket.VerificationMessage=original.Feedback;
            var result=new ToolProcessOutcome(true,"SUCCESS: "+original.Feedback,[(cmd,ticket)],b)
                .AppendTurnAlert("- **Updated this turn** Money=1526.343");
            var sale=new LlmToolCall{Name="city_buyout",Id=cmd.ActionId,
                ArgumentsJson="{\"cityId\":\"1893\",\"index\":0,\"mode\":\"money\"}"};
            var end=new LlmToolCall{Name="end_turn",Id="terminal",ArgumentsJson="{\"summary\":\"synthetic\"}"};
            var batch=new LlmStreamCallResult{Succeeded=true,ToolCalls=[
                new(){Name="move_army",Id="move"},sale,new(){Name="save_notes",Id="note"},end]};
            var audit=new LlmCallAuditRecord{EmpireIndex=2,Turn=49,Round=12,SubPhase=1,SubPhaseIndex=1,PhaseKind="Interactive",
                Succeeded=true,ParseSucceeded=true,HttpStatusCode=200,WireMatches=true,StreamRequested=false,
                FinishReason="tool_calls",CallSequence=12,TimestampUtc=At(1),RequestSha256=new string('A',64),
                RequestedModel=Profile().Model,ServedModel=Profile().Model,ReturnedToolDigests=ProviderToolReceipt.Digests(batch),
                ActiveTools=["move_army","city_buyout","end_turn","save_notes"],
                BudgetCheck=new("EqualBudgetResearch",570000,393216,1000000,250,null,100,null)};
            var row=new ToolCallAuditLine{ToolName=sale.Name,ToolCallId=sale.Id,ArgumentsJson=sale.ArgumentsJson,TimestampUtc=At(4),
                Turn=49,Round=12,EmpireIndex=2,ProviderCallSequence=12,OrderRows=1,ReceiptId=receipt,VerifiedActions=1,Succeeded=true,
                Delivery=ToolDeliveryProof.Capture(result.Feedback,2,49,a,b,sale.Name,sale.ArgumentsJson,action:sale.Id),
                Observation=PlayerOrderObservation.Capture(2,49,a,result)};
            var gate=new ToolCallAuditLine{ToolName=end.Name,ToolCallId=end.Id,ArgumentsJson=end.ArgumentsJson,TimestampUtc=At(6),
                Turn=49,Round=12,EmpireIndex=2,ProviderCallSequence=12,Succeeded=true,IsEndTurnGate=true,
                GateDecision=new(1,"Interactive",true,0,[]),Delivery=ToolDeliveryProof.Capture("Done",2,49,g,g)};
            var facts=new FinalBatchObservations();
            facts.Observe(12,2,49,"city_buyout",a,result);
            FinalToolObservation move=new(49,2,317,"move_army",1)
                {ArmyId=75,ObservedX=31,ObservedY=28,TargetX=29,TargetY=28};
            return new(a,result,row,gate,g,State(3),audit,batch,[move,facts.For(12,g).Single()]);
        }

        static string Render(FinalToolObservation[] rows)=>StrategicNotebookPromptRenderer.RenderForPrompt(
            new(){EmpireIndex=2,GameId="synthetic",LoadId="same",LastUpdatedTurn=49,FinalBatch=rows.ToList()});
        static string Open(ClosingCash history,LlmEndpointProfile profile,EmpireCompleteHumanView view,
            out ClosingCash.Pass pass,string text,int round=1,bool ordinary=true,int limit=420000,int tokens=570000,int? offset=null)
        {
            var messages=new List<LlmChatMessage>{new(){Role="system",Content="Synthetic"},new(){Role="user",Content=text}};
            var budget=new EmpireTurnToolSession.SessionBudgetResolution(
                PromptBudgetPolicy.HighCapacity1M70 with{TargetUserPromptChars=limit},profile.MaxOutputTokens,tokens,"EqualBudgetResearch");
            string result=history.Begin(out var candidate,ordinary,profile,view.Meta.Turn,view.Meta.EmpireIndex,round,view,
                text,messages,budget,1000000,[new{type="function",function=new{name="view_panel"}}],offset??text.Length);
            pass=candidate!;
            Assert(messages.Count==2 && messages[0].Content=="Synthetic" && messages[1].Content==result,"Request structure");
            return result;
        }
        static void Stage(ClosingCash history,LlmEndpointProfile profile,CashLastCase f,bool repeat=false,bool late=false)
        {
            Open(history,profile,f.Input,out var pass,"Earlier",12);
            if(pass==null)return;
            pass.Bind(f.Source,f.Batch,12);
            pass.Observe(f.Purchase,f.Input,f.Outcome);
            if(repeat)pass.Observe(f.Purchase,f.Input,f.Outcome);
            if(late)Open(history,profile,f.Released,out _,"Intervening",13);
            pass.Release(f.Gate,f.Released,f.Rows);
        }
        static void Reject(Action<CashLastCase> edit)
        {
            var f=Fixture();string text=Render(f.Rows);
            var history=new ClosingCash();var profile=Profile();edit(f);Stage(history,profile,f);
            Assert(Open(history,profile,f.Opening,out _,text)==text,"Unexpected historical claim");
        }

        RunOtherCityFaithTests(run,Fixture);
        run("ChronicleGuard277. Preserve one verified prior buyout without accepting a quoted header",()=>{
            foreach(string marker in new[]{"[Prior buyout T","- [Final batch T"}){
                var f=Fixture();
                string source=new string('n',330)+marker+new string('n',400);
                f.Batch.ToolCalls[2].ArgumentsJson=System.Text.Json.JsonSerializer.Serialize(new{note=source});
                f.Source.ReturnedToolDigests=ProviderToolReceipt.Digests(f.Batch);
                var r=ChronicleReceipt277(f.Opening,source,"synthetic",f.Rows);
                var p=Profile();var old=new ClosingCash();Stage(old,p,f);
                Assert(Open(old,p,f.Opening,out _,r.Full)==r.Full &&
                    Open(old,p,f.Opening,out _,r.Ordinary)==r.Ordinary,"Old conflict veto or consumption changed.");
                var db=new ClosingCash();Stage(db,p,f);
                Assert(r.Next==r.Ordinary && Open(db,p,f.Opening,out _,r.Next)==note+r.Next &&
                    Open(db,p,f.Opening,out _,r.Next)==r.Next,"Lost or repeated a verified receipt.");
                Assert(Open(new ClosingCash(),p,f.Opening,out _,r.Next)==r.Next,"Authored note created a receipt.");
            }
        });
        run("Closing queue buyout. One scoped history line and unchanged prior summary",()=>{
            var f=Fixture();string text=Render(f.Rows);
            Assert(text.Contains("observed=(31,28) target=(29,28) in-transit verified=1 F317 | city_buyout verified=1 F320.") &&
                   !text.Contains("144 Money"),"Count-only baseline");
            var history=new ClosingCash();var profile=Profile();Stage(history,profile,f);
            Assert(Open(history,profile,f.Opening,out _,text)==note+text,"Exact dated payment and opening queue");
            Assert(Open(history,profile,f.Opening,out _,text)==text,"One use");
        });
        run("Closing queue buyout. Wrong source, receipt, charge, item, settlement or gate",()=>{
            Reject(f=>f.Source.WireMatches=false);Reject(f=>f.Source.Round++);
            Reject(f=>f.Source.ReturnedToolDigests![1]="bad");Reject(f=>f.Source.SubPhase=2);
            Reject(f=>f.Source.RequestSha256=null);Reject(f=>f.Batch.ToolCalls[1].Id="other");
            Reject(f=>f.Purchase.ReceiptId=null);Reject(f=>f.Purchase.VerifiedActions=0);
            Reject(f=>f.Purchase.Delivery=f.Purchase.Delivery! with{InputObservation=99});
            Reject(f=>f.Purchase.Delivery=f.Purchase.Delivery! with{BodySha256=new string('B',64)});
            Reject(f=>f.Purchase.Observation=f.Purchase.Observation! with{ActionIds=["other"]});
            Reject(f=>f.Outcome.AuditedActions[0].Res.ObservedBuyout!.MoneyPaidExact=145);
            Reject(f=>f.Outcome.AuditedActions[0].Res.ObservedBuyout!.InfluencePaidExact=1);
            Reject(f=>f.Outcome.AuditedActions[0].Res.ObservedBuyout!.CompletionMoneyPaidExact=1);
            Reject(f=>f.Outcome.AuditedActions[0].Res.ObservedBuyout!.PopulationInvested=1);
            Reject(f=>f.Outcome.AuditedActions[0].Res.ObservedBuyout!.Completed=false);
            Reject(f=>f.Outcome.AuditedActions[0].Res.ObservedBuyout!.ConstructionId=912);
            Reject(f=>f.Outcome.AuditedActions[0].Res.ObservedBuyout!.ViewerEmpireIndex=3);
            Reject(f=>f.Outcome.AuditedActions[0].Res.VerificationMessage+=" altered");
            Reject(f=>f.Outcome.AuditedActions[0].Cmd.Parameters["constructionIndex"]="1");
            Reject(f=>f.Outcome.AuditedActions[0].Cmd.Parameters["settlementGuid"]="1");
            Reject(f=>f.Input.Settlements[0].ConstructionQueue[0].DefinitionName="Extension_Other");
            Reject(f=>f.Input.Settlements[0].ObservedConstructionQueueLength=null);
            Reject(f=>f.Input.Economy.MoneyStockRaw++);Reject(f=>f.Input.Economy.FixedPointScale=1);
            Reject(f=>f.Input.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged");
            Reject(f=>f.Outcome.UpdatedView.Settlements[0].Districts[0].DistrictGuid++);
            Reject(f=>f.Outcome.UpdatedView.Settlements[0].Districts[0].InactiveFlags="CityBesieged");
            Reject(f=>f.Gate.Succeeded=false);Reject(f=>f.Gate.GateDecision=f.Gate.GateDecision! with{Allowed=false});
            Reject(f=>f.Gate.ProviderCallSequence++);Reject(f=>f.Gate.DegradedSoftGatePass=true);
            Reject(f=>f.Gate.Delivery=f.Gate.Delivery! with{ReturnedFrame=999});
            Reject(f=>f.Released.Meta.CapturedAtUtc=At(4));Reject(f=>f.Gate.ToolCallId="wrong");
            Reject(f=>f.Rows[1]=f.Rows[1] with{Verified=2});Reject(f=>f.Rows[0]=f.Rows[0] with{Frame=333});
        });
        run("Closing queue buyout. Missing serials and damaged final observations cannot be carried",()=>{
            Reject(f=>f.Input.Meta.SeatObservationSequence=null);
            Reject(f=>f.Outcome.UpdatedView.Meta.SeatObservationSequence=null);
            Reject(f=>f.Released.Meta.SeatObservationSequence=null);
            Reject(f=>f.Opening.Meta.SeatObservationSequence=null);
            Reject(f=>f.Rows[1]=null!);
        });
        run("Closing queue buyout. No replay or substitution on another opening",()=>{
            Reject(f=>f.Opening.Meta.EmpireGuid++);Reject(f=>f.Opening.Meta.LoadId="different");
            Reject(f=>f.Opening.Meta.GameId="different");Reject(f=>f.Opening.Meta.EmpireIndex=3);
            Reject(f=>f.Opening.Meta.Turn++);Reject(f=>f.Opening.Meta.SeatObservationSequence=143);
            Reject(f=>f.Opening.Meta.CapturedAtUtc=At(6));Reject(f=>f.Opening.Meta.SandboxFrame=323);
            Reject(f=>f.Opening.Settlements[0].ObservedConstructionQueueLength=null);
            Reject(f=>f.Opening.Settlements[0].ConstructionQueue.Add(f.Input.Settlements[0].ConstructionQueue[0]));
            Reject(f=>f.Opening.Settlements[0].Districts[0].DefinitionName="Extension_Rebuilt");
            Reject(f=>f.Opening.Map.ExploredHexTiles[0].VisibleDistrictGuid=null);
            Reject(f=>f.Opening.Map.ExploredHexTiles.Add(f.Opening.Map.ExploredHexTiles[0]));
            Reject(f=>f.Opening.Economy.MoneyStockRaw=null);Reject(f=>f.Opening.Meta.IsReady=true);
            Reject(f=>f.Opening.Map.ExploredHexTiles[0].VisibilityState="Detected");
            for(int i=0;i<11;i++){
                var f=Fixture();var profile=Profile();var history=new ClosingCash();
                Stage(history,profile,f,repeat:i==0,late:i==1);
                string initial=Render(f.Rows);
                string supplied=i switch{
                    2=>initial.Replace("F320","F322"),3=>initial+"\n"+initial,
                    4=>note+initial,5=>"No notebook",_=>initial};
                string actual=Open(history,i==6?Profile():profile,f.Opening,out _,supplied,
                    round:i==7?2:1,ordinary:i!=8,limit:i==9?supplied.Length:420000,tokens:i==10?1:570000);
                Assert(actual==supplied && Open(history,profile,f.Opening,out _,initial)==initial,"Invalid opening "+i);
            }
        });
    }
}
