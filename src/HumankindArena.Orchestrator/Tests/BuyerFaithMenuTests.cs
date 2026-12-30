using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private sealed record BuyerSample(EmpireCompleteHumanView Before,EmpireCompleteHumanView End,
        ToolProcessOutcome Outcome,LlmCallAuditRecord Call,ToolCallAuditLine Tool,List<LlmChatMessage> History);

    // Reuse the two quoted rows and the valid payment from the same-name controls.
    private static void RunBuyerFaithTests(Action<string,Action> run,Func<(GameActionCommandDto Cmd,
        GameActionResultDto Result,EmpireCompleteHumanView A,EmpireCompleteHumanView B)> source)
    {
        const string ids="Paid for constructionId=81. The new head has the same name. Its quote is for constructionId=82.";
        const string cue=" Own faith/t, city 17 T9 F7 O11 | field FaithNetFromDistricts=46, 36 shown district rows sum=44, city total=44. Readings differ. Cause unknown. Recheck cities 17:overview.";
        static JsonNode Panel(DynamicToolPaletteSnapshot m)=>((JsonObject)m.OpenAiTools[0])["function"]!;
        static DynamicToolPaletteSnapshot Menu()=>new(){ActiveToolNames=["view_panel"],
            OpenAiTools=[JsonSerializer.SerializeToNode(TurnToolCatalog.AllSpecs["view_panel"].OpenAiDefinition)!.AsObject()]};

        BuyerSample Make(bool oldText=false)
        {
            var (cmd,r,a,b)=source();
            foreach(var v in new[]{a,b})
            {
                bool settled=ReferenceEquals(v,b);
                var town=v.Settlements[0];town.Name="NeverDisplayThis";
                town.MainTerritoryIndex=3;town.AttachedTerritoryIndices=[3];
                v.Meta.IsReady=false;
                int total=settled?44:46;
                town.Yields=new(){Faith=46};
                town.LiveMeasures=new(){ExactYields=new(){Faith=46},SumOfFaithInSettlement=total,SumOfFaithInSettlementExact=total};
                var region=v.Map.ExploredTerritories[0];region.Claimed=true;region.IsOwnedByCity=true;region.SettlementStatus="City";
                town.Districts[0].Yields=new(){Faith=0};
                void Site(int tile,int faith,string def,bool visible)
                {
                    ulong id=(ulong)(tile+101);
                    town.Districts.Add(new(){DistrictGuid=id,TileIndex=tile,Column=tile%10,Row=tile/10,
                        DefinitionName=def,DistrictType="Extension",InactiveFlags="None",ExtractResource=false,Yields=new(){Faith=faith}});
                    if(visible)v.Map.ExploredHexTiles.Add(new(){VisibilityState="LiveVisible",TerritoryIndex=3,
                        TileIndex=tile,Column=tile%10,Row=tile/10,DistrictName=def,VisibleDistrictGuid=id});
                }
                Site(11,6,"Extension_Base_CityCenter",true);
                Site(14,settled?21:23,"Extension_ArtificialWonder_Fixture",true);
                for(int j=0;j<33;j++)Site(15+j,j<17?1:0,"OtherDistrict",false);
                v.Settlements.Add(new(){Status="City",SettlementGuid=18,TileIndex=49,Column=9,Row=4,
                    MainTerritoryIndex=4,ObservedConstructionQueueLength=0,ConstructionQueue=[],Districts=[]});
            }
            var (kind,text)=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,r,a,b);
            Assert(kind==OrderOutcomeKind.Applied && text.Contains(ids) && !text.Contains("Faith/t") &&
                EnginePanelInspector.ListedDistrictFaith(b.Settlements[0])==44 &&
                EnginePanelInspector.CurrentFaithChange(a,b,17)==null &&
                EnginePanelInspector.CurrentBuyoutFaith(a,b,a.Settlements[0],b.Settlements[0],12)=="",
                "The original signed buyout must retain its separate payment and next quote.");
            r.OutcomeKind=kind;r.VerificationMessage=oldText?text.Replace("\n"+ids,"",StringComparison.Ordinal):text;
            var outcome=new ToolProcessOutcome(true,"SUCCESS: "+r.VerificationMessage,[(cmd,r)],b,TargetKey:"17:queue")
                .AppendTurnAlert("- **Updated this turn** Money=80");
            var paid=new LlmToolCall{Name="city_buyout",Id=cmd.ActionId,ArgumentsJson="""{"cityId":"17","index":0,"mode":"money"}"""};
            var batch=new LlmStreamCallResult{Succeeded=true,ToolCalls=[new(){Name="city_queue",Id="first"},paid]};
            var record=new LlmCallAuditRecord{Turn=9,EmpireIndex=0,Round=3,CallIndexWithinTurn=3,SubPhase=1,SubPhaseIndex=1,
                PhaseKind="Interactive",CallSequence=33,TimestampUtc=DateTimeOffset.UnixEpoch.AddSeconds(1),
                Attempts=1,Succeeded=true,ParseSucceeded=true,WireMatches=true,FinishReason="tool_calls",HttpStatusCode=200,
                RequestSha256=new string('B',64),ReturnedToolDigests=ProviderToolReceipt.Digests(batch),
                ActiveTools=["city_queue","city_buyout","view_panel"],ActiveToolCount=3,
                BudgetCheck=new("EqualBudgetResearch",570000,393216,1000000,250,null,100,null)};
            var t=new ToolCallAuditLine{ToolName=paid.Name,ToolCallId=paid.Id,ArgumentsJson=paid.ArgumentsJson,
                Turn=9,EmpireIndex=0,Round=3,ProviderCallSequence=33,TimestampUtc=DateTimeOffset.UnixEpoch.AddSeconds(6),
                OrderRows=1,ReceiptId="11111111111111111111111111111112",VerifiedActions=1,Succeeded=true,
                TargetKey=outcome.TargetKey,Observation=PlayerOrderObservation.Capture(0,9,a,outcome),
                Delivery=ToolDeliveryProof.Capture(outcome.Feedback,0,9,a,b,paid.Name,paid.ArgumentsJson,action:paid.Id)!
                    .WithFramedOrder(paid,outcome,a,0,9,outcome.Feedback)};
            var history=new List<LlmChatMessage>{new(){Role="system"},new(){Role="user"},
                new(){Role="assistant",ToolCalls=EmpireTurnToolSession.SanitizeToolCallsForHistory(batch.ToolCalls)},
                new(){Role="tool",ToolCallId="first",Name="city_queue",Content="fixture"},
                new(){Role="tool",ToolCallId=paid.Id,Name=paid.Name,Content=outcome.Feedback}};
            EmpireTurnToolSession.ReportRemainingResponses(history,b,0,9,4,80,false);
            Assert(history[^1].HostClock is {} tick && history[^1].Content==outcome.Feedback+"\n\n"+tick.Line,
                "The terminal tool must be followed only by the actual host clock.");
            return new(a,b,outcome,record,t,history);
        }
        static NextReceiptMenu Capture(BuyerSample x)
        {
            var m=new NextReceiptMenu();
            m.Observe(x.Call,x.Tool,x.Before,x.Outcome,x.Outcome.Feedback,1);
            return m;
        }
        static DynamicToolPaletteSnapshot? Offer(BuyerSample x,NextReceiptMenu pending,DynamicToolPaletteSnapshot? menu=null)=>
            pending.Take(menu??Menu(),x.End,x.History,0,9,4);

        run("R281.BuyerFaith. Distinct clocks, signed replacement and exact own-city menu",()=>{
            var x=Make();var menu=Menu();var signed=x.Tool.Delivery;var body=x.Outcome.Feedback;
            var prior=JsonSerializer.Serialize(x.History);var template=JsonSerializer.Serialize(menu);
            var old=Panel(menu)["description"]!.GetValue<string>();
            var pending=Capture(x);x.End.Settlements[0].Districts.Reverse();
            var updated=Offer(x,pending,menu);
            Assert(updated!=null && Panel(updated)["description"]!.GetValue<string>()==old+cue && cue.Length<=180 &&
                !cue.Contains("NeverDisplay") && !cue.Contains("Fixture") && !cue.Contains("Paid"),"Unequal values at one time");
            Assert(Offer(x,pending)==null && Offer(x,Capture(x),updated)==null && x.Tool.Delivery==signed &&
                signed!.HasFullBody(body) && body.Contains(ids) && !body.Contains(cue) &&
                JsonSerializer.Serialize(x.History)==prior && JsonSerializer.Serialize(menu)==template,
                "The original tool and schema must remain unchanged.");
            var legacy=Make(true);
            Assert(Offer(legacy,Capture(legacy))==null,"Never retroactively append to an earlier replacement receipt.");
        });

        run("R281.BuyerFaith. Original payload and both budget boundaries have priority",()=>{
            var x=Make();var plain=Menu();var marked=Offer(x,Capture(x),plain)??
                throw new InvalidOperationException("Expected independent menu candidate.");
            var profile=new LlmEndpointProfile{ProviderName="XS",Model="deepseek-v4.1-flash-1214",ReasoningEffort="max",
                RequireServedModelMatch=true,MaxOutputTokens=393216,Stream=false,ParallelToolCalls=true};
            var cost=EmpireTurnToolSession.MeasureSystemAndToolOverhead("Synthetic",marked!.OpenAiTools);
            var limits=new EmpireTurnToolSession.SessionBudgetResolution(PromptBudgetPolicy.HighCapacity1M70,
                393216,570000,"EqualBudgetResearch");
            string Wire(DynamicToolPaletteSnapshot m)=>OpenAiStreamingClient.BuildChatCompletionsPayloadJson(
                profile,x.History,false,m.OpenAiTools,"auto",true);
            string raw=Wire(plain),full=Wire(marked);
            int cap=checked((int)RequestBudgetCheck.Measure(limits,1000000,profile,full)!.EstimatedInputTokens);
            Assert(!raw.Contains(cue) && JsonNode.Parse(full)!["tools"]![0]!["function"]!["description"]!
                .GetValue<string>().EndsWith(cue,StringComparison.Ordinal),"Actual menu description.");
            void Check(int reserve,int input,bool expected)
            {
                int size=11,count=12;var menu=plain;
                var budget=new PromptContextBudgetConfig{EqualBudgetResearchMode=true,ContextWindowTokens=1000000,
                    SystemAndToolSchemaReserveTokens=reserve};
                EmpireTurnToolSession.FitSeatMenu("Synthetic",budget,profile,limits with {EffectiveInputBudgetTokens=input},
                    x.History,marked,ref menu,ref size,ref count);
                Assert(ReferenceEquals(menu,expected?marked:plain) && Wire(menu)==(expected?full:raw) &&
                    (expected || size==11 && count==12),"Reserve and complete wire budget.");
            }
            Check(cost.EstimatedSystemAndToolTokens-1,cap,false);
            Check(cost.EstimatedSystemAndToolTokens,cap-1,false);
            Check(cost.EstimatedSystemAndToolTokens,cap,true);
        });

        run("R281.BuyerFaith. Identity, visibility, field and single changed row controls",()=>{
            void Reject(Action<BuyerSample> edit)
            {
                var sample=Make();edit(sample);
                Assert(Offer(sample,Capture(sample))==null,"Unbound or inconsistent city reading");
            }
            Reject(x=>x.Before.Meta.GameId="foreign");
            Reject(x=>x.End.Meta.EmpireGuid++);
            Reject(x=>x.Before.Meta.EmpireIndex=2);
            Reject(x=>x.End.Meta.Turn++);
            Reject(x=>x.End.Meta.LoadId="other");
            Reject(x=>x.Before.UnavailableSections.Add("Map"));
            Reject(x=>x.Before.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged");
            Reject(x=>x.End.Map.ExploredHexTiles[2].VisibleDistrictGuid=null);
            Reject(x=>x.End.Map.ExploredTerritories[0].Claimed=false);
            Reject(x=>x.End.Settlements[0].LiveMeasures.SumOfFaithInSettlementExact=null);
            Reject(x=>x.End.Settlements[0].LiveMeasures.SumOfFaithInSettlement=46);
            Reject(x=>x.End.Settlements[0].Yields.Faith=44);
            Reject(x=>x.End.Settlements[0].Districts[3].DistrictGuid=0);
            Reject(x=>x.End.Settlements[0].Districts[3].DefinitionName="Other");
            Reject(x=>x.End.Settlements[0].Districts[3].Yields.Faith=null);
            Reject(x=>x.End.Settlements[0].Districts.RemoveAt(35));
            Reject(x=>{var d=x.End.Settlements[0].Districts;d[0].Yields.Faith=1;d[2].Yields.Faith=20;});
            Reject(x=>{var d=x.End.Settlements[0].Districts;d[3].Yields.Faith=2;d[4].Yields.Faith=0;});
            Reject(x=>x.End.Settlements[0].ConstructionQueue[0].ConstructionId++);
            Reject(x=>x.Outcome.AuditedActions[0].Res.ObservedBuyout!.MoneyPaidExact=90);
            Reject(x=>x.Tool.PendingVerification=true);
            Reject(x=>x.Call.Attempts=2);
            Reject(x=>x.Tool.Delivery=x.Tool.Delivery! with{BodyChars=1});
            Reject(x=>x.Call.ReturnedToolDigests![1]=new string('0',64));
        });

        run("R281.BuyerFaith. Ambiguous history and later equal readings cannot supply this window",()=>{
            void Lost(Action<BuyerSample> change)
            {
                var sample=Make();var pending=Capture(sample);change(sample);
                Assert(Offer(sample,pending)==null && Offer(sample,pending)==null,"Missing exact historical body or simultaneous menu");
            }
            Lost(x=>x.End.Meta.CapturedAtUtc=x.End.Meta.CapturedAtUtc.AddTicks(1));
            Lost(x=>x.End.Meta.SeatObservationSequence++);
            Lost(x=>x.End.Meta.SandboxFrame++);
            Lost(x=>{x.End.Meta.SandboxFrame=102;x.End.Meta.SeatObservationSequence=53;
                var c=x.End.Settlements[0];c.Yields.Faith=44;c.LiveMeasures.ExactYields.Faith=44;});
            Lost(x=>x.End.Map.ExploredHexTiles[2].VisibilityState="Unknown");
            Lost(x=>x.History[^1].HostClock=null);
            Lost(x=>x.History[^1].Content+="\nextra");
            Lost(x=>x.History[^1].Content="X"+x.History[^1].Content![1..]);
            Lost(x=>x.History[^3].ToolCalls![0].Name="view_panel");
            Lost(x=>x.History[^3].ToolCalls![1].ArgumentsJson+=" ");
            Lost(x=>x.History[^2].ToolCallId="swapped");
            Lost(x=>x.History.Insert(0,x.History[^1]));
            var control=Make();var m=Menu();
            Panel(m)["parameters"]!["properties"]!["targetId"]!["enum"]=new JsonArray();
            Assert(Offer(control,Capture(control),m)==null &&
                Capture(control).Take(Menu(),control.End,control.History,0,9,5)==null &&
                Capture(control).Take(Menu(),control.End,control.History,1,9,4)==null,"Selector, round or seat changed");
        });
    }
}
