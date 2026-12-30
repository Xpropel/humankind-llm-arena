using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunCityOrderObservationTests(Action<string,Action> Run)
    {
        RunSelectedPaymentObservationTests(Run);
        Run("City19 queue stamp distinguishes native frame zero from an unwritten legacy field",()=>
        {
            var row=new QueuedConstructionDto { QueueIndex=0, ConstructionId=31, ProductionCostExact=50m,
                InvestedProductionExact=7m, Presentation=new() { RemainingProductionTurns=0, ConstructionFrame=0 } };
            Assert(ConstructionQueueTiming.DisplayedTurns(row)==null,"Default row frame certified a zero timer.");
            row.Presentation.ConstructionFrame=null;
            row.Presentation.ConstructionQueueFrame=0;
            var wire=JsonSerializer.Deserialize<QueuedConstructionDto>(JsonSerializer.Serialize(row))!;
            Assert(wire.Presentation?.ConstructionQueueFrame==0 && wire.Presentation.ConstructionFrame==null &&
                ConstructionQueueTiming.DisplayedTurns(wire)==0,"Measured native queue frame zero disappeared.");
            row.Presentation.ConstructionQueueFrame=94;
            Assert(ConstructionQueueTiming.DisplayedTurns(row)==0,"Native queue stamp was ignored.");
            row.Presentation.ConstructionQueueFrame=-1;
            row.Presentation.ConstructionFrame=12;
            Assert(ConstructionQueueTiming.DisplayedTurns(row)==null,"Invalid queue stamp fell back to the legacy field.");
            row.Presentation.ConstructionQueueFrame=null;
            row.Presentation.ConstructionFrame=0;
            row.InvestedProductionExact=50m;
            Assert(ConstructionQueueTiming.DisplayedTurns(row)==0,"Independent investment evidence was lost.");
            row.Presentation.RemainingProductionTurns=6;
            Assert(ConstructionQueueTiming.DisplayedTurns(row)==6,"A real nonzero estimate was dropped.");
        });

        Run("CityOrders11: operator can distinguish a new price, a hidden button, and a changed worker roster",()=>
        {
            var before=Selected(90);var after=Selected(91);
            var city=after.Settlements[0];var row=city.ConstructionQueue[0];
            row.BuyoutMoneyExact=39.125m;row.Presentation!.MoneyAffordable=false;
            row.Presentation.PopulationAffordable=true;row.Presentation.PopulationAllowed=true;
            city.Workplaces=[new(){WorkplaceType="Food",AssignedPopulation=7,MaxSlots=8},
                new(){WorkplaceType="Science",AssignedPopulation=2,MaxSlots=4}];
            city.UiInputs=null!;
            var cmd=new GameActionCommandDto{ActionId="example",ActionType="attach_territory_to_city",Parameters=new(){
                ["citySettlementGuid"]="791",["territoryIndex"]="3",["review"]="HIDDEN_BINDING"}};
            JsonElement Read()=>JsonSerializer.SerializeToElement(CityOrderObservation.Select(after,cmd,before));
            var saved=Read();var head=saved.GetProperty("CurrentPurchase");
            Assert(head.GetProperty("Money").GetDecimal()==39.125m &&
                head.GetProperty("MoneyAffordable").ValueKind==JsonValueKind.False &&
                head.GetProperty("Population").ValueKind==JsonValueKind.Null &&
                head.GetProperty("PopulationAffordable").ValueKind==JsonValueKind.Null &&
                !saved.GetRawText().Contains("789123") && !saved.GetRawText().Contains("HIDDEN_BINDING"),
                "Selected quote or hidden purchase controls mishandled.");
            city.ObservedConstructionQueueLength=null;
            Assert(Read().GetProperty("CurrentPurchase").ValueKind==JsonValueKind.Null,
                "Unknown queue length reported a current price.");
            cmd.ActionType="adjust_workplace_population";cmd.Parameters=new(){["settlementGuid"]="791"};
            Assert(Read().GetProperty("Workplaces")[0].GetProperty("AssignedPopulation").GetInt32()==7,
                "Workforce omitted.");
            city.Workplaces[0].MaxSlots=null;
            Assert(Read().GetProperty("Workplaces").ValueKind==JsonValueKind.Null,
                "Incomplete roster treated as a count.");
            after.Settlements.Add(city);
            Assert(Read().ValueKind==JsonValueKind.Null,"Ambiguous city binding.");
        });
        static EmpireCompleteHumanView Selected(int frame)
        {
            var v=ExplicitQueueView(frame);
            v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.EmpireIndex=0;v.Meta.IsAlive=true;v.Meta.WorldSeed=null;
            v.Meta.WorldWidth=76;v.Meta.WorldHeight=64;v.Meta.Turn=50;
            var city=v.Settlements[0];
            city.SettlementGuid=791;city.Name="PRIVATE_CITY_NAME";city.Status="City";city.MainTerritoryIndex=3;
            city.AttachedTerritoryIndices=[3];city.ObservedConstructionQueueLength=1;
            city.ConstructionQueue=[new(){QueueIndex=0,ConstructionId=267,DefinitionName="Quarter",
                TargetTileIndex=77,ProductionCostExact=185m,InvestedProductionExact=165.125m,
                BuyoutMoneyExact=59,BuyoutPopulationExact=789123m,
                Presentation=new(){MoneyAllowed=true,PopulationButtonVisible=false}}];
            v.Settlements=[city,new(){SettlementGuid=50117,Name="UNRELATED",Status="City",
                ConstructionQueue=[new(){DefinitionName="NEVER_INCLUDE"}]}];
            v.Economy.MoneyStockExact=219.253m;
            return v;
        }

        Run("A city purchase receipt survives the operator journal and binds only the selected queue, site and balance",()=>
        {
            var before=Selected(10);var after=Selected(11);
            var city=after.Settlements[0];
            city.ConstructionQueue.Clear();city.ObservedConstructionQueueLength=0;
            city.Districts=[new(){TileIndex=77,DistrictGuid=809,DefinitionName="Quarter"}];
            after.Economy.MoneyStockExact=160.253m;
            var cmd=new GameActionCommandDto{ActionId="one",ActionType="buyout_construction",
                Parameters=new(){{"settlementGuid","791"},{"constructionId","267"},{"constructionIndex","0"},
                    {"currency","Money"},{"review","NEVER_COPY_INPUT"}}};
            var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                OutcomeKind=OrderOutcomeKind.Applied,OrderResponse="Valid",PostOrderResponse="Valid",OrderType="OrderBuyoutConstructionAt",
                ObservedBuyout=new(){ActionId=cmd.ActionId,GameId=before.Meta.GameId,LoadId=before.Meta.LoadId,
                    ViewerEmpireIndex=0,Turn=50,SettlementGuid=791,ConstructionId=267,DefinitionName="Quarter",TileIndex=77,
                    OrderType="OrderBuyoutConstructionAt",OrderCurrencyType="Money",HasBeenBuyWith="Money",
                    HasBeenBoughtOut=true,FailureFlags="None",Completed=true,MoneyPaidExact=59m}};
            PlayerOrderObservation? Read()=>PlayerOrderObservation.Capture(0,50,before,new(true,"",[(cmd,ticket)],after));
            var dir=Directory.CreateTempSubdirectory("city-observation-");
            try
            {
                var recorder=new MatchTelemetryRecorder(new ArenaMatchConfig{RunsOutputDirectory=dir.FullName,RequireModelDecisions=false});
                recorder.CommitTool(new ToolCallAuditLine{Turn=50,Round=1,ToolName="city_buyout",ToolCallId="one",
                    EmpireIndex=0,VerifiedActions=1,Succeeded=true,Observation=Read()},[(cmd,ticket)],1,"Operator");
                var line=JsonSerializer.Deserialize<ToolCallAuditLine>(
                    File.ReadLines(Path.Combine(recorder.RunDirectory,"tool_calls.jsonl")).Single())!;
                var action=JsonSerializer.Deserialize<ActionAuditLine>(
                    File.ReadLines(Path.Combine(recorder.RunDirectory,"action_audit.jsonl")).Single())!;
                var saved=line.Observation!;
                var input=saved.Input.GetProperty("Selections")[0];
                var output=saved.Returned!.Value.GetProperty("Selections")[0];
                Assert(line.ReceiptId!=null && line.ReceiptId==action.ReceiptId && line.OrderRows==1 && line.VerifiedActions==1 &&
                    action.ObservedBuyout is {MoneyPaidExact:59m,InfluencePaidExact:null,PopulationInvested:null} &&
                    saved.ActionIds.SequenceEqual(["one"]) && saved.InputFrame==10 && saved.ReturnedFrame==11 &&
                    input.GetProperty("Balances").GetProperty("MoneyStockExact").GetDecimal()==219.253m &&
                    output.GetProperty("Balances").GetProperty("MoneyStockExact").GetDecimal()==160.253m &&
                    input.GetProperty("Queue")[0].GetProperty("Money").GetDecimal()==59m &&
                    output.GetProperty("Queue").GetArrayLength()==0 &&
                    output.GetProperty("Site").GetProperty("District").GetProperty("DistrictGuid").GetUInt64()==809,
                    "The journal lost an exact amount, linked action, real empty queue or completed district.");
                string text=JsonSerializer.Serialize(saved);
                foreach (var secret in new[]{"PRIVATE_CITY_NAME","UNRELATED","NEVER_INCLUDE","50117","789123","NEVER_COPY_INPUT"})
                    Assert(!text.Contains(secret),"Unselected, prohibited or caller-authored data reached the observation.");
                city.ObservedConstructionQueueLength=null;
                Assert(Read()!.Returned!.Value.GetProperty("Selections")[0].GetProperty("Queue").ValueKind==JsonValueKind.Null,
                    "An unobserved empty queue was certified.");
                after.Map.ExploredTerritories[0].OwnerEmpireIndex=1;
                Assert(!Read()!.Returned!.Value.GetRawText().Contains("809"),"Lost site exposed the new owner's district.");
                cmd.Parameters["constructionId"]="99";
                Assert(Read()!.Input.GetProperty("Selections")[0].ValueKind==JsonValueKind.Null,"An unknown selection rebound to the queue head.");
            }
            finally {dir.Delete(true);}
        });

        Run("Controlled records omit foreign territory IDs, project handles and other players' wonder claims",()=>
        {
            var view=Selected(10);
            var cmd=new GameActionCommandDto{ActionId="one",ActionType="attach_territory_to_city",
                Parameters=new(){{"citySettlementGuid","791"},{"campSettlementGuid","4631"},{"territoryIndex","2"}}};
            string Read()=>JsonSerializer.Serialize(CityOrderObservation.Select(view,cmd,view));
            view.Map.ExploredTerritories.Add(new(){TerritoryIndex=2,OwnerEmpireIndex=0,SettlementGuid=4631});
            view.Settlements.Add(new(){SettlementGuid=4631,MainTerritoryIndex=2,Status="Camp"});
            view.Settlements[0].AttachableTerritories=[new(){CampSettlementGuid=4631,TerritoryIndex=2,AttachCurrency="Money",
                AttachCostExact=15.875m,CanAttachNow=true}];
            Assert(Read().Contains("15.875") && Read().Contains("Money"),"Exact current attachment terms lost.");
            view.Map.ExploredTerritories[1].OwnerEmpireIndex=1;
            Assert(!Read().Contains("4631") && !Read().Contains("15.875"),"Foreign city or offer reached a receipt.");
            cmd.ActionType="participate_shared_project";cmd.Parameters=new(){{"settlementGuid","791"},{"constructibleName","Fund"}};
            view.WondersAndProjects.EmpireWideConstructions=[new(){EmpireIndex=0,IsAllocated=true,VisibleSiteOnly=false,
                DefinitionName="Tower",ParticipationDefinitionName="Fund",ProjectReference="NEVER_COPY_BINDING",ParticipantsObserved=true,
                ParticipatingSettlementGuids=[791,50117]}];
            Assert(Read().Contains("\"SelectedCityFunding\":true") && !Read().Contains("50117") && !Read().Contains("NEVER_COPY_BINDING"),
                "A project record copied unrelated contributors or a load-specific seal.");
            cmd.ActionType="claim_wonder";cmd.Parameters=new(){{"wonderName","Tower"}};
            view.WondersAndProjects.ArtificialWonders=[new(){DefinitionName="Tower",ClaimCheckKnown=true,Status="Claimed",ClaimerEmpireIndex=2}];
            Assert(Read()=="null","Another empire's claim leaked through the observation.");
        });
    }
}
