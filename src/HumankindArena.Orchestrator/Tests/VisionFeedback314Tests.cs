using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Session314=HumankindArena.Orchestrator.EmpireTurnToolSession;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private sealed record VisionBatch314(EmpireCompleteHumanView Opening,EmpireCompleteHumanView[] Pages,
        LlmCallAuditRecord Source,ToolCallAuditLine[] Rows,ToolProcessOutcome[] Results,List<LlmChatMessage> History);

    private static void RunVisionFeedback314(Action<string,Action> run)
    {
        const string atlas="map_atlas";
        const string suffix=" Your LiveVisible tile count was 8 at turn start and 4 after diplomacy (F18).";
        static DateTimeOffset At(int t)=>DateTimeOffset.UnixEpoch.AddDays(10).AddSeconds(t);
        static EmpireCompleteHumanView Page(int frame,int observation,int visible,string state)
        {
            var v=TacticalView(1);var m=v.Meta;
            m.Turn=12;m.SandboxFrame=frame;m.SeatObservationSequence=observation;m.CapturedAtUtc=At(observation);
            m.EmpireGuid=91;m.BridgeVersion="0.6.20";m.IsAlive=true;m.IsReady=false;
            foreach(var row in m.KnownFameStandings)row.IsAlive=true;
            v.Military.ActiveBattles.Clear();
            v.Diplomacy.GrievanceViewerEmpireIndex=1;
            v.Diplomacy.MajorRelations=[new(){OtherEmpireIndex=2,IsFullyKnown=true,OtherIsAlive=true,
                DiplomaticState=state,TurnWhenStateBegun=frame>=18?12:10,IsAtWar=state=="War",
                WarStartingTurn=state=="War"?12:-1,WarInitiatorEmpireIndex=state=="War"?1:-1,
                MyWarSupport=65,Conflict=new(){ViewerEmpireIndex=1,PartnerEmpireIndex=2,
                    RelationState=state,EffectiveState=state}}];
            var map=v.Map;map.ExploredHexTiles.Clear();map.VisibleTileCount=visible;
            map.ExploredTileCount=12;map.DetectedTileCount=2;
            for(int i=0;i<12;i++)map.ExploredHexTiles.Add(new(){TileIndex=i,Column=i,Row=0,
                VisibilityState=i<visible?"LiveVisible":i==11?"Detected":"ExploredFogged",
                BattleUnitIndex=-1,BorderDistance=-1});
            // Queue observations are independent of the diplomatic order.
            var town=new SettlementCompleteState{SettlementGuid=71,Status="City",ConstructionQueue=[]};
            foreach(int model in frame<21?new[]{1,2}:frame==21?new[]{2,1}:new[]{2,1,3})
                town.ConstructionQueue.Add(new(){QueueIndex=town.ConstructionQueue.Count,
                    ConstructionId=(ulong)(50+model),DefinitionName="Fixture"+model,Category="SettlementImprovement",
                    TargetTileIndex=-1,TargetColumn=-1,TargetRow=-1});
            town.ObservedConstructionQueueLength=town.ConstructionQueue.Count;
            v.Settlements=[town];
            return v;
        }
        static VisionBatch314 Make(bool war=false,int finalCount=4,bool compact=true)
        {
            string op=war?"DeclareFormalWar":"DeclareEndOfAlliance",prior=war?"Peace":"Alliance";
            var start=Page(8,2,8,prior);
            var a=Page(15,9,war?5:9,prior);
            var b=Page(18,12,4,war?"War":"Peace");
            EmpireCompleteHumanView[] pages=war?[a,b]:[a,b,Page(21,15,4,"Peace"),Page(24,18,finalCount,"Peace")];
            var batch=new LlmStreamCallResult{Succeeded=true,ToolCalls=[
                new(){Id="act",Name="diplomacy",ArgumentsJson=JsonSerializer.Serialize(new{action=op,empireId=2})}]};
            if(!war){
                batch.ToolCalls.Add(new(){Id="edit",Name="city_queue",ArgumentsJson="""{"cityId":"71","op":"move","from":1,"to":0}"""});
                batch.ToolCalls.Add(new(){Id="add",Name="city_queue",ArgumentsJson="""{"cityId":"71","op":"add","item":"Fixture3"}"""});
            }
            int count=batch.ToolCalls.Count;
            var source=new LlmCallAuditRecord{Turn=12,EmpireIndex=1,Round=5,CallIndexWithinTurn=5,CallSequence=19,
                PhaseKind="Interactive",SubPhase=1,SubPhaseIndex=1,Succeeded=true,HttpStatusCode=200,Attempts=1,
                WireMatches=true,ParseSucceeded=true,StreamRequested=false,FinishReason="tool_calls",TimestampUtc=At(8),
                DecisionView=new(1,12,1,15,7,At(7)),RequestSha256=new string('A',64),
                CommandCount=count,ReturnedToolDigests=ProviderToolReceipt.Digests(batch),
                ActiveTools=["diplomacy","city_queue","map_atlas","end_turn"],
                BudgetCheck=new("EqualBudgetResearch",570000,393216,1000000,250,null,100,null)};
            var history=new List<LlmChatMessage>{new(){Role="system",Content="Synthetic"},
                new(){Role="user",Content=compact?TurnPromptAssembler.BuildCompactSpatialIndexForPrompt(start):
                    LiveMapDatabase.BuildCompactPromptSpatialIndex(start)},
                new(){Role="assistant",ToolCalls=Session314.SanitizeToolCallsForHistory(batch.ToolCalls)}};
            var rows=new ToolCallAuditLine[count];var results=new ToolProcessOutcome[count];
            for(int i=0;i<count;i++){
                var call=batch.ToolCalls[i];var before=pages[i];var after=pages[i+1];
                var cmd=new GameActionCommandDto{ActionId=i==0?call.Id:call.Id+"_0",
                    ActionType=i==0?"diplomatic_action":i==1?"reorder_construction":"enqueue_construction",
                    Parameters=i==0?new(){{"action",op},{"otherEmpireIndex","2"}}:
                        i==1?new(){{"settlementGuid","71"},{"fromIndex","1"},{"toIndex","0"}}:
                            new(){{"settlementGuid","71"},{"constructibleName","Fixture3"}}};
                var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                    OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
                    OrderType=i==0?"OrderDiplomaticAction":EditableQueueToolHandler.NativeQueueOrder(cmd.ActionType)!};
                if(i==0){
                    var check=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,before,after);
                    Assert(check.Outcome==OrderOutcomeKind.Applied,"A genuine bilateral transition is required.");
                    ticket.VerificationMessage=check.Feedback;
                }else ticket.VerificationMessage=$"Confirmed {cmd.ActionType} in frame {after.Meta.SandboxFrame}. Observations=1.";
                ticket.OutcomeKind=OrderOutcomeKind.Applied;
                string body=i==0?"SUCCESS: "+ticket.VerificationMessage:
                    "SUCCESS Queue edits confirmed. Attempted 1/1. Matched replies 1.\n"+ticket.VerificationMessage+"\nQueue sample.\r\n";
                var result=new ToolProcessOutcome(true,body,[(cmd,ticket)],after,TargetKey:i==0?"2":"71");
                if(war)result=result.AppendTurnAlert("- **[LIVE SIMULTANEOUS-TURN WAR ALERT]** Empire #2 is now at war with you.\n- Synthetic notice.");
                results[i]=result;
                rows[i]=new(){ToolCallId=call.Id,ToolName=call.Name,ArgumentsJson=call.ArgumentsJson,Turn=12,EmpireIndex=1,
                    Round=5,ProviderCallSequence=19,TimestampUtc=after.Meta.CapturedAtUtc.AddMilliseconds(100),
                    ReceiptId=new string((char)('a'+i),32),Succeeded=true,OrderRows=1,VerifiedActions=1,
                    StateDiffSummary=result.Feedback.Split('\n')[0],TargetKey=result.TargetKey,
                    Observation=PlayerOrderObservation.Capture(1,12,before,result),
                    Delivery=ToolDeliveryProof.Capture(result.Feedback,1,12,before,after,call.Name,call.ArgumentsJson,action:call.Id)!
                        .WithFramedOrder(call,result,before,1,12,result.Feedback)};
                history.Add(new(){Role="tool",Name=call.Name,ToolCallId=call.Id,Content=result.Feedback});
            }
            return new(start,pages,source,rows,results,history);
        }

        static DynamicToolPaletteSnapshot Menu()=>new(){ActiveToolNames=["map_atlas","end_turn"],
            OpenAiTools=[TurnToolCatalog.AllSpecs["map_atlas"].OpenAiDefinition,TurnToolCatalog.AllSpecs["end_turn"].OpenAiDefinition]};
        static NextReceiptMenu Post(VisionBatch314 x,bool mount=false,bool place=true)
        {
            var p=new NextReceiptMenu();
            for(int i=0;i<x.Rows.Length;i++)
                if(NextReceiptMenu.Tracks(x.Rows[i].ToolName,p))
                    p.Observe(x.Source,x.Rows[i],x.Pages[i],x.Results[i],x.Results[i].Feedback,i);
            string? change=mount?"Synthetic menu update":null;
            if(change!=null)x.History[^1].Content=x.History[^1].Content!.TrimEnd()+"\n"+change;
            if(place)p.Placed(x.History,change);
            Session314.ReportRemainingResponses(x.History,x.Pages[^1],1,12,6,20,false);
            return p;
        }
        static DynamicToolPaletteSnapshot? Take(VisionBatch314 x,NextReceiptMenu p,DynamicToolPaletteSnapshot? menu=null)=>
            p.Take(menu??Menu(),x.Pages[^1],x.History,1,12,6,x.Opening,20);
        static string Description(DynamicToolPaletteSnapshot menu)=>
            JsonSerializer.SerializeToNode(menu.OpenAiTools[0])!["function"]!["description"]!.GetValue<string>();
        static void Reject(Action<VisionBatch314> change,bool war=false,bool later=false)
        {
            var x=Make(war);
            if(!later)change(x);
            var p=Post(x);
            if(later)change(x);
            var menu=Menu();
            string initial=JsonSerializer.Serialize(menu),wire=JsonSerializer.Serialize(x.History);
            Assert(Take(x,p,menu)==null && JsonSerializer.Serialize(menu)==initial && JsonSerializer.Serialize(x.History)==wire,
                "An incomplete or crossed observation must leave the request alone.");
        }

        run("R314.Vision. One map description distinguishes the diplomatic result and two later queue observations",()=>{
            foreach(bool compact in new[]{false,true})foreach(int count in new[]{4,5}){
                var x=Make(false,count,compact);var p=Post(x,true);var menu=Menu();
                string unchanged=JsonSerializer.Serialize(x.History),baseMenu=JsonSerializer.Serialize(menu);
                var marked=Take(x,p,menu)??throw new InvalidOperationException("Missing distinct post-order frame.");
                string line=suffix+(count==4?" Same count at decision F24.":" Decision F24 showed 5.")+" Cause unknown.";
                Assert(Description(marked)==Description(menu)+line && line.Length<=180 &&
                    Take(x,p,menu)==null && JsonSerializer.Serialize(x.History)==unchanged &&
                    JsonSerializer.Serialize(menu)==baseMenu && ReferenceEquals(menu.OpenAiTools[1],marked.OpenAiTools[1]) &&
                    x.Rows.All(row=>row.Delivery!.HasFullBody(x.History.Single(m=>m.ToolCallId==row.ToolCallId).Content)),
                    "Modified a signed body, repeated a count or treated an earlier page as the decision.");
            }
        });
        run("R314.Vision. Formal war keeps its original alert and can share the decision frame",()=>{
            var x=Make(true);var menu=Menu();var row=x.Rows[0];var proof=row.Delivery;
            var p=Post(x);var wire=JsonSerializer.Serialize(x.History);
            var marked=Take(x,p,menu)??throw new InvalidOperationException("Missing immediate post-order frame.");
            Assert(Description(marked)==Description(menu)+suffix+" Cause unknown." &&
                row.Delivery==proof && proof is {OrderText:null} && proof.HasFullBody(x.History[^1].Content) &&
                x.History[^1].Content!.Contains("WAR ALERT") && wire==JsonSerializer.Serialize(x.History) &&
                !NextReceiptMenu.Tracks("city_queue",null) && Take(x,p,menu)==null,"Changed the signed war feedback.");
        });
        run("R314.Vision. No fabricated counts, hidden scope, delayed replay or ambiguous contact",()=>{
            foreach(var edit in new Action<VisionBatch314>[]{
                x=>x.Opening.Meta.EmpireGuid++,x=>x.Opening.Meta.SeatObservationSequence=8,
                x=>x.Opening.Meta.SeatObservationSequence=7,
                x=>x.Opening.Map.HexTilesIncluded=false,x=>x.Opening.Meta.LoadId="another",
                x=>x.Pages[0].Map.VisibleTileCount--,x=>x.Pages[1].Map.ExploredTileCount--,
                x=>x.Pages[1].Map.DetectedTileCount=0,x=>x.Pages[1].Map.DetectedTileCount=8,
                x=>x.Pages[1].Map.ExploredHexTiles[0].VisibilityState="Detected",
                x=>x.Pages[1].Map.ExploredHexTiles[1]=x.Pages[1].Map.ExploredHexTiles[0],
                x=>x.Pages[1].Map.ExploredHexTiles[10].VisibilityState="Unknown",
                x=>x.Pages[0].Map.ExploredHexTiles[9].Column++,x=>x.Pages[0].UnavailableSections.Add("Map"),
                x=>x.Pages[1].DiagnosticsWarnings.Add("Missing explored tile metadata. Map is incomplete."),
                x=>x.Pages[1].Meta.WorldWidth++,x=>x.Pages[1].Meta.IsReady=true,x=>x.Pages[1].Meta.IsAlive=false,
                x=>x.Pages[1].Meta.EmpireIndex++,x=>x.Pages[1].Meta.GameId="another",
                x=>x.Pages[1].Meta.CapturedAtUtc=x.Pages[0].Meta.CapturedAtUtc,
                x=>x.Pages[1].Meta.SeatObservationSequence=x.Pages[0].Meta.SeatObservationSequence,
                x=>x.Pages[1].Meta.SandboxFrame=x.Pages[0].Meta.SandboxFrame,
                x=>x.Pages[1].Diplomacy.MajorRelations[0].TurnWhenStateBegun--,
                x=>x.Pages[0].Diplomacy.MajorRelations[0].IsFullyKnown=false,
                x=>x.Pages[1].Diplomacy.MajorRelations[0].Conflict.PartnerEmpireIndex=0,
                x=>x.Pages[1].Diplomacy.MajorRelations.Add(x.Pages[1].Diplomacy.MajorRelations[0]),
                x=>x.Pages[1].Diplomacy.MajorRelations[0].OtherIsAlive=false,
                x=>x.Source.DecisionView=null,x=>x.Source.TimestampUtc=x.Pages[0].Meta.CapturedAtUtc,
                x=>x.Source.PhaseKind="WakeUp",x=>x.Source.CallIndexWithinTurn++,x=>x.Source.WireMatches=false,
                x=>x.Source.Attempts=2,x=>x.Rows[0].TargetKey="3",x=>x.Rows[0].StateDiffSummary+=" altered",
                x=>x.Rows[0].Observation=null,x=>x.Rows[0].PendingVerification=true,
                x=>x.Rows[0].Delivery=x.Rows[0].Delivery! with{BodySha256=new string('0',64)},
                x=>x.Rows[0].Delivery=x.Rows[0].Delivery! with{InputObservation=10},
                x=>x.Results[0].AuditedActions[0].Res.PostOrderResponseValue=2,
                x=>x.Results[0].AuditedActions[0].Res.EngineFailureFlags=["Failed"],
                x=>x.Results[0].AuditedActions[0].Res.OutcomeKind=OrderOutcomeKind.PendingOrUnverified,
                x=>x.Results[0].AuditedActions[0].Cmd.Parameters["otherEmpireIndex"]="0",
                x=>x.Results[0].AuditedActions[0].Cmd.Parameters["action"]="DeclareSurpriseWar"
            })Reject(edit);
            Reject(x=>x.Pages[1].Diplomacy.MajorRelations[0].WarInitiatorEmpireIndex=2,true);
            Reject(x=>x.Results[0]=x.Results[0].AppendTurnAlert("- Changed."),true);
            var unchanged=Make(true);unchanged.Pages[0].Map.ExploredHexTiles[4].VisibilityState="ExploredFogged";
            unchanged.Pages[0].Map.VisibleTileCount=4;
            Assert(Take(unchanged,Post(unchanged))==null,"No change across the named order.");
            var restored=Make(false,8);
            Assert(Take(restored,Post(restored))==null,"An old fluctuation is not a changed opening count.");
        });
        run("R314.Vision. All trailing tools, source claims, menu identity and the immediate receiver must agree",()=>{
            Reject(x=>x.Rows[1].ReceiptId=x.Rows[0].ReceiptId);
            Reject(x=>x.Rows[2].ProviderCallSequence++);
            Reject(x=>x.Rows[2].Delivery=x.Rows[2].Delivery! with{InputFrame=20});
            Reject(x=>x.Rows[2].ToolName="view_panel");
            Reject(x=>x.Rows[1].OrderRows=2);
            Reject(x=>x.Results[2].AuditedActions[0].Cmd.ActionId="other");
            Reject(x=>x.Source.ReturnedToolDigests![2]=x.Source.ReturnedToolDigests![1]);
            Reject(x=>x.History[1].Content=x.History[1].Content!.Replace("LiveVisible `8`","LiveVisible `9`"),later:true);
            Reject(x=>x.History[1].Content+=x.History[1].Content,later:true);
            Reject(x=>x.History[2].ToolCalls!.Reverse(),later:true);
            Reject(x=>x.History[3].Content+="edited",later:true);
            Reject(x=>x.History[4].Content="shortened",later:true);
            Reject(x=>x.History[^1].HostClock=null,later:true);
            Reject(x=>x.History[^1].Content="altered"+x.History[^1].Content,later:true);
            Reject(x=>x.Pages[^1].Meta.SeatObservationSequence++,later:true);
            Reject(x=>x.Pages[^1].Meta.LoadId="stale",later:true);
            Reject(x=>{x.Pages[^1].Map.ExploredHexTiles[4].VisibilityState="LiveVisible";
                x.Pages[^1].Map.VisibleTileCount++;},later:true);
            var sample=Make();var p=Post(sample);var copied=Menu();
            copied.OpenAiTools[0]=JsonSerializer.SerializeToNode(copied.OpenAiTools[0])!;
            Assert(Take(sample,p,copied)==null,"Never overwrite a changed menu.");
            sample=Make();Assert(Take(sample,Post(sample,place:false))==null,"A clock alone cannot certify the omitted batch.");
            sample=Make();p=Post(sample);
            Assert(p.Take(Menu(),sample.Pages[^1],sample.History,1,12,7,sample.Opening,20)==null && Take(sample,p)==null,
                "Do not carry an unoffered hint into a second round.");
        });
        run("R314.Vision. The exact request and schema budgets protect every other field and message",()=>{
            var x=Make(true);var p=Post(x);var menu=Menu();
            var marked=Take(x,p,menu)??throw new InvalidOperationException("No comparison to measure.");
            var profile=new LlmEndpointProfile{ProviderName="XS",Model="fixture",MaxOutputTokens=393216,
                Stream=false,ParallelToolCalls=true};
            string Wire(DynamicToolPaletteSnapshot m)=>OpenAiStreamingClient.BuildChatCompletionsPayloadJson(
                profile,x.History,false,m.OpenAiTools,"auto",true);
            string actual=Wire(marked),old=Wire(menu);var json=JsonNode.Parse(actual)!;
            json["tools"]![0]!["function"]!["description"]=Description(menu);
            Assert(JsonNode.DeepEquals(json,JsonNode.Parse(old)),"Only the atlas description may differ.");
            var limits=new Session314.SessionBudgetResolution(PromptBudgetPolicy.HighCapacity1M70,393216,570000,"EqualBudgetResearch");
            int cost=Session314.MeasureSystemAndToolOverhead("Synthetic",marked.OpenAiTools).EstimatedSystemAndToolTokens;
            int cap=checked((int)RequestBudgetCheck.Measure(limits,1000000,profile,actual)!.EstimatedInputTokens);
            void Probe(int reserve,int input,bool allow){
                var budget=new PromptContextBudgetConfig{EqualBudgetResearchMode=true,ContextWindowTokens=1000000,
                    SystemAndToolSchemaReserveTokens=reserve};
                var chosen=menu;int chars=10,tokens=20;
                Session314.FitProposedMenu("Synthetic",budget,profile,limits with{EffectiveInputBudgetTokens=input},
                    x.History,marked,null,ref chosen,ref chars,ref tokens);
                Assert(Wire(chosen)==(allow?actual:old) && Wire(menu)==old && (allow || chars==10 && tokens==20),
                    "The optional count must not displace other evidence.");
            }
            Probe(cost-1,cap,false);Probe(cost,cap-1,false);Probe(cost,cap,true);
        });
    }
}
