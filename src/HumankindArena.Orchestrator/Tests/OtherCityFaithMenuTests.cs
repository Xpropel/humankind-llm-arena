using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    // All material is synthetic. Reuse the valid paid order, but not the
    // end_turn or next-turn opening from the adjacent-tick purchase fixture.
    private static void RunOtherCityFaithTests(Action<string,Action> run,Func<CashLastCase> fixture)
    {
        const string expected=" Own faith/t, city 1204 T49 F320 O142 | FaithNetFromDistricts=227, 71 district rows sum=228, city total=228. T49 F323 O143 | all 228. Cause unknown. See cities 1204:overview.";
        static void AddTown(CashLastCase f,ulong id,int center,int region)
        {
            EmpireCompleteHumanView[] views=[f.Input,f.Outcome.UpdatedView,f.Released];
            for(int i=0;i<views.Length;i++)
            {
                var v=views[i];
                int field=i==2?228:227,total=i==0?227:228;
                var c=new SettlementCompleteState{SettlementGuid=id,Name="NeverEcho",Status="City",
                    TileIndex=center,Column=center%76,Row=center/76,MainTerritoryIndex=region,
                    Yields=new(){Faith=field},LiveMeasures=new(){ExactYields=new(){Faith=field},
                        SumOfFaithInSettlement=total,SumOfFaithInSettlementExact=total}};
                v.Map.ExploredTerritories.Add(new(){TerritoryIndex=region,OwnerEmpireIndex=2,SettlementGuid=id,
                    SettlementCenterTileIndex=center,SettlementStatus="City",Claimed=true,IsOwnedByCity=true});
                v.Map.ExploredHexTiles.Add(new(){TileIndex=center,Column=center%76,Row=center/76,
                    TerritoryIndex=region,VisibilityState="LiveVisible"});
                for(int k=0;k<71;k++)
                {
                    int tile=center+1+k;
                    c.Districts.Add(new(){TileIndex=tile,Column=tile%76,Row=tile/76,DistrictGuid=(ulong)(center*10+k),
                        DefinitionName="DistrictPrivate",Yields=new(){Faith=k==0?total-59:k<60?1:0}});
                }
                v.Settlements.Add(c);
            }
        }
        CashLastCase Make()
        {
            var f=fixture();
            f=f with{Outcome=f.Outcome with{TargetKey="1893:queue"}};
            f.Purchase.TargetKey=f.Outcome.TargetKey;
            f.Input.Map.ExploredTerritories=[];f.Outcome.UpdatedView.Map.ExploredTerritories=[];f.Released.Map.ExploredTerritories=[];
            AddTown(f,1204,1999,30);
            f.Source.Attempts=1;
            var paid=f.Batch.ToolCalls[1];
            string[] names=["research_queue","city_buyout","city_queue","city_buyout","city_buyout","city_buyout","city_queue","city_queue"];
            f.Batch.ToolCalls=names.Select((name,i)=>i==5?paid:new LlmToolCall{Id="other"+i,Name=name}).ToList();
            f.Source.ActiveTools=["research_queue","city_queue","city_buyout","view_panel","end_turn"];
            f.Source.ActiveToolCount=f.Source.ActiveTools.Count;
            f.Source.ReturnedToolDigests=ProviderToolReceipt.Digests(f.Batch);
            f.Purchase.Observation=PlayerOrderObservation.Capture(2,49,f.Input,f.Outcome);
            return f;
        }
        static List<LlmChatMessage> History(CashLastCase f)
        {
            List<LlmChatMessage> rows=[new(){Role="system",Content="Synthetic"},new(){Role="user",Content="Current"},
                new(){Role="assistant",ToolCalls=EmpireTurnToolSession.SanitizeToolCallsForHistory(f.Batch.ToolCalls)}];
            foreach(var call in f.Batch.ToolCalls)
                rows.Add(new(){Role="tool",Name=call.Name,ToolCallId=call.Id,
                    Content=call.Id==f.Purchase.ToolCallId?f.Outcome.Feedback:"synthetic sibling"});
            return rows;
        }
        static DynamicToolPaletteSnapshot Menu()=>new(){ActiveToolNames=["view_panel"],
            OpenAiTools=[JsonSerializer.SerializeToNode(TurnToolCatalog.AllSpecs["view_panel"].OpenAiDefinition)!.AsObject()]};
        static OtherCityFaithMenu Observe(CashLastCase f,int slot=5)
        {
            var x=new OtherCityFaithMenu();
            x.Observe(f.Source,f.Purchase,f.Input,f.Outcome,f.Outcome.Feedback,slot);
            return x;
        }
        static JsonNode Panel(DynamicToolPaletteSnapshot m)=>((JsonObject)m.OpenAiTools[0])["function"]!;
        static SettlementCompleteState Was(CashLastCase f)=>f.Input.Settlements[1];
        static SettlementCompleteState Then(CashLastCase f)=>f.Outcome.UpdatedView.Settlements[1];
        static SettlementCompleteState Now(CashLastCase f)=>f.Released.Settlements[1];
        void Reject(Action<CashLastCase> edit,int slot=5)
        {
            var f=Make();edit(f);
            Assert(Observe(f,slot).Take(Menu(),f.Released,History(f),2,49,13)==null,"Ineligible source or current readings");
        }
        RunOtherCityFaithWire281Tests(run,Make,History);
        run("R281.OtherCity. Two successive increases leave the field unresolved and receipts unchanged",()=>{
            var f=Make();
            var samples=new[]{f.Input,f.Outcome.UpdatedView,f.Released};
            for(int i=0;i<samples.Length;i++)
            {
                var c=samples[i].Settlements.Single(s=>s.SettlementGuid==1204);
                c.LiveMeasures.ExactYields.Faith=239;c.Yields.Faith=239;
                c.LiveMeasures.SumOfFaithInSettlement=239+i;c.LiveMeasures.SumOfFaithInSettlementExact=239+i;
                c.Districts.Add(new(){TileIndex=2071,Column=2071%76,Row=2071/76,DistrictGuid=40001,
                    DefinitionName="DistrictPrivate",Yields=new(){Faith=0}});
                c.Districts[0].Yields.Faith=180+i;
                Assert(c.Districts.Count==72 && EnginePanelInspector.ListedDistrictFaith(c)==239+i,"A second city read was lost.");
            }
            var issued=f.Purchase.Delivery;var body=f.Outcome.Feedback;
            Assert(EnginePanelInspector.CurrentFaithChange(samples[0],samples[1],1204) is {} first &&
                first.Contains("field=239 | City total=240 | Sum of 72 shown district rows=240.") &&
                EnginePanelInspector.CurrentFaithChange(samples[1],samples[2],1204) is {} last &&
                last.Contains("field=239 | City total=241 | Sum of 72 shown district rows=241."),"Separate own observations.");
            Assert(!EnginePanelInspector.CurrentFaithAgreement(samples[2],Now(f),241) &&
                !EnginePanelInspector.CurrentFaithAgreement(samples[2],Now(f),240) &&
                Observe(f).Take(Menu(),samples[2],History(f),2,49,13)==null,"A repeated discrepancy is not a recovery.");
            // The latest field now catches up to the second total, not the one bound to this paid receipt.
            Now(f).LiveMeasures.ExactYields.Faith=241;Now(f).Yields.Faith=241;
            Assert(EnginePanelInspector.CurrentFaithAgreement(samples[2],Now(f),241) &&
                Observe(f).Take(Menu(),samples[2],History(f),2,49,13)==null &&
                f.Purchase.Delivery==issued && f.Outcome.Feedback==body,"A later observation cannot replace a prior one.");
            Now(f).LiveMeasures.ExactYields.Faith=240;Now(f).Yields.Faith=240;
            Now(f).LiveMeasures.SumOfFaithInSettlement=240;Now(f).LiveMeasures.SumOfFaithInSettlementExact=240;
            Now(f).Districts[0].Yields.Faith=181;
            Assert(Observe(f).Take(Menu(),samples[2],History(f),2,49,13)!=null,
                "Control with the first observation actually reconciled must still reach the existing menu.");
        });
        run("DelayedBattle281. Preserve the pre-existing own-city cue and both signed snapshots",()=>{
            var f=Make();var menu=Menu();var rows=History(f);
            var candidate=new NextReceiptMenu();
            candidate.Observe(f.Source,f.Purchase,f.Input,f.Outcome,f.Outcome.Feedback,5);
            candidate.Placed(rows,null);
            var prior=Observe(f).Take(menu,f.Released,rows,2,49,13);
            var current=candidate.Take(menu,f.Released,rows,2,49,13);
            Assert(prior!=null && current!=null && JsonSerializer.Serialize(prior)==JsonSerializer.Serialize(current) &&
                candidate.Take(menu,f.Released,rows,2,49,13)==null,"Changed compatibility of the original own-city menu");
        });
        run("OtherFaith280. One earlier conflict and one later agreement in the next panel menu only",()=>{
            var f=Make();var prior=Then(f);var menu=Menu();var rows=History(f);
            Assert(EnginePanelInspector.CurrentFaithChange(f.Input,f.Outcome.UpdatedView,1204)!=null &&
                EnginePanelInspector.ListedDistrictFaith(prior)==228 && prior.LiveMeasures.ExactYields.Faith==227,
                "Field and shown rows must stay different");
            var old=Panel(menu)["description"]!.GetValue<string>();
            string baseline=JsonSerializer.Serialize(rows),schema=JsonSerializer.Serialize(menu);
            var issued=f.Purchase.Delivery;var source=f.Outcome.Feedback;
            var x=Observe(f);Now(f).Districts.Reverse();
            var marked=x.Take(menu,f.Released,rows,2,49,13);
            Assert(marked!=null && Panel(marked)["description"]!.GetValue<string>()==old+expected &&
                expected.Length<=180 && !expected.Contains("NeverEcho") && !expected.Contains("DistrictPrivate"),"Exact two clocks and scoped numbers");
            Assert(x.Take(menu,f.Released,rows,2,49,13)==null &&
                Observe(f).Take(marked!,f.Released,rows,2,49,13)==null,"One menu only");
            Panel(marked!)["description"]=old;
            Assert(JsonSerializer.Serialize(menu)==schema && JsonSerializer.Serialize(marked)==schema &&
                baseline==JsonSerializer.Serialize(rows) && f.Purchase.Delivery==issued && f.Outcome.Feedback==source,"No receipt, schema or action changes");
        });
        run("OtherFaith280. Exact field, property total, individual district values and unique identity",()=>{
            Reject(f=>Was(f).Yields.Faith=226);
            Reject(f=>Was(f).LiveMeasures.SumOfFaithInSettlementExact=null);
            Reject(f=>Then(f).LiveMeasures.ExactYields.Faith=228);
            Reject(f=>Then(f).LiveMeasures.SumOfFaithInSettlement=227);
            Reject(f=>Then(f).Yields.Faith=227.001f);
            Reject(f=>Then(f).Districts[0].Yields.Faith=null);
            Reject(f=>Then(f).Districts[0].DefinitionName="Other");
            Reject(f=>Then(f).Districts[0].DistrictGuid++);
            Reject(f=>Then(f).Districts[0].Yields.Faith=168);
            Reject(f=>{Was(f).Districts[1].Yields.Faith=2;Was(f).Districts[2].Yields.Faith=0;});
            Reject(f=>{Now(f).Districts[1].Yields.Faith=0;Now(f).Districts[2].Yields.Faith=2;});
            Reject(f=>Now(f).LiveMeasures.ExactYields.Faith=null);
            Reject(f=>{Now(f).LiveMeasures.ExactYields.Faith=227;Now(f).Yields.Faith=227;});
            Reject(f=>Now(f).LiveMeasures.SumOfFaithInSettlementExact=227.999m);
            Reject(f=>Now(f).Districts.RemoveAt(70));
            Reject(f=>Now(f).Districts[70].DistrictGuid=Now(f).Districts[69].DistrictGuid);
            Reject(f=>f.Released.Settlements[0].Districts[0].DistrictGuid=Now(f).Districts[0].DistrictGuid);
            Reject(f=>f.Released.Settlements.Add(Now(f)));
            Reject(f=>AddTown(f,1205,2140,33));
        });
        run("OtherFaith280. Same turn, owner, view, observation, visible cell and load",()=>{
            Reject(f=>f.Input.Meta.GameId="other");
            Reject(f=>f.Outcome.UpdatedView.Meta.EmpireGuid++);
            Reject(f=>f.Released.Meta.LoadId="other");
            Reject(f=>f.Released.Meta.EmpireIndex=1);
            Reject(f=>f.Released.Meta.Turn++);
            Reject(f=>f.Input.Meta.IsAlive=false);
            Reject(f=>f.Released.Meta.IsReady=true);
            Reject(f=>f.Released.Meta.SeatObservationSequence=142);
            Reject(f=>f.Released.Meta.CapturedAtUtc=f.Purchase.TimestampUtc);
            Reject(f=>f.Released.Meta.SandboxFrame=320);
            Reject(f=>f.Released.Map.ExploredTerritories[0].Claimed=null);
            Reject(f=>f.Released.Map.ExploredTerritories[0].OwnerEmpireIndex=3);
            Reject(f=>f.Input.Map.ExploredTerritories[0].IsOwnedByCity=false);
            Reject(f=>f.Outcome.UpdatedView.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged");
            Reject(f=>f.Released.Map.HexTilesIncluded=false);
            Reject(f=>f.Released.Economy.FixedPointScale=1);
        });
        run("OtherFaith280. Committed single queued purchase and exact primary result",()=>{
            Reject(f=>f.Source.RequestSha256=null);
            Reject(f=>f.Source.Attempts=2);
            Reject(f=>f.Source.WireMatches=false);
            Reject(f=>f.Source.SubPhaseIndex=2);
            Reject(f=>f.Source.BudgetCheck=null);
            Reject(f=>f.Source.ReturnedToolDigests![5]=new string('0',64));
            Reject(f=>f.Purchase.ProviderCallSequence++);
            Reject(f=>f.Purchase.TargetKey="1893:catalog");
            Reject(f=>f.Purchase.PendingVerification=true);
            Reject(f=>f.Purchase.ReceiptId=null);
            Reject(f=>f.Purchase.Delivery=f.Purchase.Delivery! with {BodyChars=10});
            Reject(f=>f.Purchase.Delivery=f.Purchase.Delivery! with {ReturnedObservation=145});
            Reject(f=>f.Purchase.Observation=null);
            Reject(f=>f.Outcome.AuditedActions[0].Cmd.Parameters["constructionId"]="849");
            Reject(f=>f.Outcome.AuditedActions[0].Res.ObservedBuyout!.SettlementGuid=1204);
            Reject(f=>f.Outcome.AuditedActions[0].Res.ObservedBuyout!.Completed=false);
            Reject(f=>f.Outcome.AuditedActions[0].Res.VerificationMessage="substituted");
            Reject(f=>f.Outcome.AuditedActions[0].Res.PostOrderResponseValue=2);
            Reject(_=>{},4);
            foreach(string a in new[]{
                "{\"cityId\":\"1893\",\"mode\":\"money\",\"index\":1}",
                "{\"cityId\":\"1893\",\"mode\":\"money\",\"index\":0,\"available\":false}",
                "{\"cityId\":\"1893\",\"mode\":\"influence\",\"index\":0}",
                "{\"cityId\":\"1893\",\"cityId\":\"1893\",\"mode\":\"money\",\"index\":0}"}){
                Reject(x=>{
                    x.Purchase.ArgumentsJson=a;x.Batch.ToolCalls[5].ArgumentsJson=a;
                    x.Source.ReturnedToolDigests=ProviderToolReceipt.Digests(x.Batch);
                });
            }
            var edited=Make();
            var outcome=edited.Outcome with {Feedback=edited.Outcome.Feedback+" injected"};
            edited.Purchase.Delivery=ToolDeliveryProof.Capture(outcome.Feedback,2,49,edited.Input,outcome.UpdatedView,
                "city_buyout",edited.Purchase.ArgumentsJson,action:"paid");
            var rebound=edited with {Outcome=outcome};
            Assert(Observe(rebound).Take(Menu(),edited.Released,History(rebound),2,49,13)==null,"Body hash cannot replace alert boundary");
            var twin=Make();var twice=Observe(twin);
            twice.Observe(twin.Source,twin.Purchase,twin.Input,twin.Outcome,twin.Outcome.Feedback,5);
            Assert(twice.Take(Menu(),twin.Released,History(twin),2,49,13)==null,"Ambiguous observation");
        });
        run("OtherFaith280. Reject wrong batch, clipping, reused IDs, quoted or absent menu",()=>{
            var f=Make();var menu=Menu();
            void Lost(Action<List<LlmChatMessage>> edit)
            {
                var rows=History(f);edit(rows);
                Assert(Observe(f).Take(menu,f.Released,rows,2,49,13)==null,"Unbound active history");
            }
            Lost(a=>a[8].Content=a[8].Content![..^1]);
            Lost(a=>a[8].Content+=" extra");
            Lost(a=>a[2].ToolCalls![5].ArgumentsJson+=" ");
            Lost(a=>a[2].ToolCalls![1].Name="view_panel");
            Lost(a=>a[8].ToolCallId="mismatch");
            Lost(a=>a.RemoveAt(9));
            Lost(a=>a.Insert(0,a[8]));
            Lost(a=>a.Add(new(){Role="user",Content=expected}));
            Assert(Observe(f).Take(menu,f.Released,History(f),2,49,14)==null,"No delayed replay");
            Assert(Observe(f).Take(menu,f.Released,History(f),1,49,13)==null,"Wrong seat");
            Panel(menu)["parameters"]!["properties"]!["targetId"]!["enum"]=new JsonArray();
            Assert(Observe(f).Take(menu,f.Released,History(f),2,49,13)==null,"Unselectable city");
            Assert(Observe(f).Take(new(),f.Released,History(f),2,49,13)==null,"Absent view_panel");
        });
        run("OtherFaith280. Optional marker loses to schema reserve and complete wire budget",()=>{
            var f=Make();var menu=Menu();var rows=History(f);
            var marked=Observe(f).Take(menu,f.Released,rows,2,49,13)!;
            Assert(marked!=null,"Need a valid optional menu");
            var profile=new LlmEndpointProfile{ProviderName="XS",Model="deepseek-v4.1-flash-1214",ReasoningEffort="max",
                RequireServedModelMatch=true,MaxOutputTokens=393216,Stream=false,ParallelToolCalls=true};
            var limits=new EmpireTurnToolSession.SessionBudgetResolution(PromptBudgetPolicy.HighCapacity1M70,
                393216,570000,"EqualBudgetResearch");
            var cost=EmpireTurnToolSession.MeasureSystemAndToolOverhead("Synthetic",marked!.OpenAiTools);
            string raw=OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profile,rows,false,menu.OpenAiTools,"auto",true);
            int boundary=checked((int)RequestBudgetCheck.Measure(limits,1000000,profile,raw)!.EstimatedInputTokens);
            void Probe(int reserve,int cap,bool allow)
            {
                var current=menu;int chars=10,tokens=20;
                var budget=new PromptContextBudgetConfig{ContextWindowTokens=1000000,SystemAndToolSchemaReserveTokens=reserve};
                EmpireTurnToolSession.FitSeatMenu("Synthetic",budget,profile,limits with{EffectiveInputBudgetTokens=cap},
                    rows,marked!,ref current,ref chars,ref tokens);
                Assert(allow?current==marked && chars==cost.ToolSchemaChars && tokens==cost.EstimatedSystemAndToolTokens:
                    current==menu && chars==10 && tokens==20,"Do not displace the paid receipt");
            }
            Probe(cost.EstimatedSystemAndToolTokens-1,570000,false);
            Probe(cost.EstimatedSystemAndToolTokens,boundary,false);
            Probe(cost.EstimatedSystemAndToolTokens,570000,true);
        });
    }
}
