using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunWorkplaceRankTests(Action<string,Action> run)
    {
        const string preset="PopulationAssignmentPolicy_Balanced";
        string[] order=["Food","Industry","Science","Money"];
        int[] ranks=[3,2,0,1]; // Native enum order is Food, Industry, Money, Science.
        EmpireCompleteHumanView Sample(bool expert=true,int frame=391){
            var v=FieldView(2);
            v.Meta.Turn=3;v.Meta.SandboxFrame=frame;v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(frame);
            v.Meta.SeatObservationSequence=frame;v.Meta.BridgeVersion=ArenaRelease.Current;
            var town=new SettlementCompleteState{Status="City",Name="Harappa",SettlementGuid=736,TileIndex=26,Column=2,Row=2,
                MainTerritoryIndex=5,PopulationAssignmentPolicyName=expert?"":preset,AssignmentPolicyName=expert?"":preset,
                WorkplacePriorityOrder=[..order],UiInputs=new(){AssignedPopulation=1},
                LiveMeasures=new(){ExactYields=new(){Population=1,PopulationLimit=8}},
                Workplaces=order.Select(x=>new WorkplaceSlotDto{WorkplaceType=x,AssignedPopulation=x=="Industry"?1:0,MaxSlots=2}).ToList()};
            v.Settlements=[town];
            Assert(WorkplaceRanks.Attach(town,expert?ranks:[0,0,0,0]),"Fixture weights rejected");return v;
        }
        run("SR37-18 expert is verified by the named policy field and numerical priorities in native index order",()=>
        {
            var v=Sample();var town=v.Settlements[0];
            Assert(WorkplaceRanks.Complete(town) && WorkplaceRanks.Expert(town) && town.Workplaces[2].AssignmentPriority==1 &&
                town.Workplaces[3].AssignmentPriority==0 && WorkforcePolicy.Name(town)=="Expert","Reordered roles or missed zero");
            string text=EnginePanelInspector.InspectPanel(v,"cities","736:workforce");
            Assert(text.Contains("Policy Expert | Priority Food > Industry > Science > Money") &&
                text.Contains("next new resident goes to Food") && text.Contains("Changing policy reassigns") &&
                !text.Contains("Policy unknown"),"Incomplete active workforce card");
            var named=Sample(false);var city=named.Settlements[0];
            var body=EnginePanelInspector.InspectPanel(named,"cities","736:workforce");
            Assert(WorkplaceRanks.Complete(city) && !WorkplaceRanks.Expert(city) && WorkforcePolicy.Order(city)==null &&
                body.Contains("Policy "+preset) && body.Contains("Preset weights") && !body.Contains("Food > Industry > Science") &&
                WorkforcePolicy.NextOpening(city)==null,"Named preset incorrectly inherited the stored expert order");
            Assert(!WorkplaceRanks.Values(false,"",order,ranks) && !WorkplaceRanks.Values(true,"",order,[3,2,1,0]) &&
                !WorkplaceRanks.Values(true,"",order,[3,2,0,0]) && !WorkplaceRanks.Values(true,"",["Food","Food","Money","Science"],ranks) &&
                !WorkplaceRanks.Values(true,preset,order,ranks) && !WorkplaceRanks.Values(true," ",order,ranks) &&
                !WorkplaceRanks.Values(true,"",order,[3,2,1]) && !WorkplaceRanks.Values(true,"",order,null!),
                "A partial read was enough to establish the mode");
            town.Workplaces[0].AssignmentPriority=null;
            Assert(!WorkplaceRanks.Expert(town) && WorkforcePolicy.Name(town)=="" &&
                !WorkforcePolicy.PolicyLine(town).Contains("Policy Expert") && WorkforcePolicy.Receipt(town)=="",
                "A list by itself established an active policy");
        });
        run("R278 policy: live and static descriptions separate the Expert label from the preset field",()=>
        {
            var v=Sample();
            var spec=TurnToolCatalog.AllSpecs["city_admin"];
            var palette=new DynamicToolPaletteSnapshot{ActiveToolNames=["city_admin"],OpenAiTools=[spec.OpenAiDefinition]};
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(palette,v);
            Assert(!ReferenceEquals(palette.OpenAiTools[0],spec.OpenAiDefinition),"Expected a live schema clone.");
            foreach(var definition in new[]{spec.OpenAiDefinition,palette.OpenAiTools[0]})
            {
                var fn=System.Text.Json.JsonSerializer.SerializeToElement(definition).GetProperty("function");
                var fields=fn.GetProperty("parameters").GetProperty("properties");
                var desc=fn.GetProperty("description").GetString()!;
                var item=fields.GetProperty("item").GetProperty("description").GetString()!;
                var priority=fields.GetProperty("priorityOrder").GetProperty("description").GetString()!;
                Assert(fields.GetProperty("op").GetProperty("enum").EnumerateArray().Count(x=>x.GetString()=="policy")==1 &&
                    desc.Length<=574 && item.Length<=110 && priority.Length<=126 &&
                    desc.Contains("item OR priorityOrder, never both") && desc.Contains("No engine dry-run") &&
                    desc.Contains("Reassigns all specialists now") && desc.Contains("city_workers") &&
                    item.Contains("policy preset DefinitionName") && item.Contains("For Expert omit item and use priorityOrder") &&
                    priority.Contains("Expert policy. Omit item.") && priority.Contains("Food,Industry,Science,Money once each"),
                    "The live contract lost the exclusive choice, warnings or description budget.");
            }
        });

        run("R278 policy: reject both selectors before translation and give a bounded correction without replay",()=>
        {
            const string csv="Food,Industry,Science,Money";
            var v=Sample();
            Dictionary<string,string> Both(string item="Expert",string priority=csv)=>
                new(){{"op","policy"},{"cityId","736"},{"item",item},{"priorityOrder",priority}};
            (string? Error,GameActionCommandDto? Cmd) Select(Dictionary<string,string> args)=>
                SimulationOrderToolHandler.TranslateToBridgeCommand("policy-1","city_admin",args,v);
            string Reject(Dictionary<string,string> args,string code)
            {
                var (error,cmd)=Select(args);
                Assert(cmd==null && error!=null && ToolSessionContext.ExtractErrorCode(error)==code,
                    "Wrong policy guard or command escaped.");
                return error!;
            }
            var pair=Both();
            Assert(WorkforcePolicy.Name(v.Settlements[0])=="Expert" &&
                Reject(pair,"InvalidPolicyTarget")=="ERROR [InvalidPolicyTarget] No order sent. For Expert use priorityOrder only. Omit item." &&
                pair.Count==4 && pair["item"]=="Expert" && pair["priorityOrder"]==csv,
                "An Expert display label changed the submission.");
            v=Sample(false);
            Assert(Reject(pair,"InvalidPolicyTarget").Contains("For Expert use priorityOrder only."),
                "The conflict depends on the previous policy.");
            foreach(var other in new[]{Both(preset),Both(""),Both("untrusted-user-input",""),Both("expert-label")})
                Assert(Reject(other,"InvalidPolicyTarget")=="ERROR [InvalidPolicyTarget] No order sent. Choose item OR priorityOrder. Omit the other key.",
                    "A dual selector was echoed or silently prioritized.");
            var wrong=Both();wrong["badField"]="x";Reject(wrong,"UnexpectedSettlementParameter");
            var none=Both();none.Remove("item");none.Remove("priorityOrder");
            Assert(Reject(none,"InvalidPolicyTarget").Contains("without empty slots"),"Missing selector guard changed.");
            foreach(var (raw,code) in new[]{("Food,,Industry,Money,Science","InvalidPolicyTarget"),
                ("Food,Industry,Science","IncompletePriorityOrder"),("Food,Industry,Money,Food","DuplicatePriorityOrderToken"),
                ("Food,Industry,Money,Energy","InvalidPriorityOrderToken")})
            {
                var bad=Both(priority:raw);bad.Remove("item");Reject(bad,code);
            }
            var explicitOrder=Both();explicitOrder.Remove("item");
            var byName=Both(preset);byName.Remove("priorityOrder");
            var labelOnly=Both();labelOnly.Remove("priorityOrder");
            Assert(Select(labelOnly).Cmd?.Parameters.ContainsKey("priorityOrder")!=true,
                "The display label invented an Expert order.");
            var chosen=Select(explicitOrder).Cmd!;
            var named=Select(byName).Cmd!;
            Assert(chosen.ActionType=="set_assignment_policy" && chosen.Parameters.Count==2 &&
                chosen.Parameters["settlementGuid"]=="736" && chosen.Parameters["priorityOrder"]==csv &&
                named.ActionType==chosen.ActionType && named.Parameters.Count==2 &&
                named.Parameters["settlementGuid"]=="736" && named.Parameters["policyName"]==preset,
                "Valid selectors crossed branches.");
            string? Preflight(GameActionCommandDto c)=>
                SimulationOrderToolHandler.ValidateCityAdminOpPreflight(c,v,c.Parameters,c.ActionType);
            Assert(Preflight(chosen)==null && Preflight(named)?.Contains("PolicyAlreadyActive")==true,
                "A stored list altered the active preset.");
            v.Settlements[0].Status="Camp";
            Assert(Preflight(chosen)?.Contains("NotACity")==true,"The new correction authorized a camp.");
            v=Sample();v.Settlements.Add(v.Settlements[0]);Reject(pair,"InvalidCityId");
            v.Settlements.Clear();Reject(pair,"InvalidCityId");
        });

        run("SR37-18 next worker advice requires capacity, all four jobs, one consistent population total and no idle residents",()=>
        {
            var city=Sample().Settlements[0];city.Workplaces[0].MaxSlots=0;
            Assert(WorkforcePolicy.NextOpening(city)=="Industry","Zero slots selected");
            city.Workplaces[1].MaxSlots=1;
            Assert(WorkforcePolicy.NextOpening(city)=="Science","Native dictionary order won over expert priorities");
            foreach(Action<SettlementCompleteState> edit in new Action<SettlementCompleteState>[]{
                x=>x.Status="Camp",x=>x.Workplaces.Add(x.Workplaces[0]),x=>x.Workplaces[0].WorkplaceType="Money",
                x=>x.WorkplacePriorityOrder.Reverse(),x=>x.Workplaces[2].AssignmentPriority=0,
                x=>x.AssignmentPolicyName="Balanced",x=>x.UiInputs.AssignedPopulation=0,x=>x.UiInputs=null!,
                x=>x.LiveMeasures.ExactYields.Population=2,x=>x.LiveMeasures.ExactYields.PopulationLimit=1,
                x=>x.LiveMeasures.ExactYields.Population=null,x=>x.Workplaces[1].MaxSlots=0,
                x=>x.Workplaces[0].MaxSlots=float.NaN,x=>x.Workplaces[0].AssignedPopulation=null}){
                var c=Sample().Settlements[0];edit(c);Assert(WorkforcePolicy.NextOpening(c)==null,"Unsupported growth prediction");
            }
        });
        run("SR37-18 changing named preset to the stored order requires active weights and a consistent target",()=>
        {
            var b=Sample(false);var a=Sample(true,394);
            var command=new GameActionCommandDto{ActionType="set_assignment_policy",ActionId="policy",
                Parameters=new(){{"settlementGuid","736"},{"priorityOrder",string.Join(",",order)}}};
            var ticket=new GameActionResultDto{ActionType=command.ActionType,ActionId="policy",OrderType="OrderSetAssignmentPolicyExpert",
                Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
            (OrderOutcomeKind Outcome,string Feedback) Verify(EmpireCompleteHumanView after)=>
                SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2,command,ticket,b,after);
            var ok=Verify(a);
            Assert(ok.Outcome==OrderOutcomeKind.Applied && ok.Feedback.Contains("Assignment after order | Policy Expert") &&
                ok.Feedback.Contains("one new resident would take Food"),"No verified advanced expert state");
            ticket.PostOrderResponseValue=0;
            Assert(Verify(a).Outcome!=OrderOutcomeKind.Applied,"A failed native code certified the active policy");
            ticket.PostOrderResponseValue=1;
            foreach(Action<EmpireCompleteHumanView> edit in new Action<EmpireCompleteHumanView>[]{
                x=>x.Meta.SeatObservationSequence=391,x=>x.Meta.CapturedAtUtc=b.Meta.CapturedAtUtc,
                x=>x.Settlements[0].MainTerritoryIndex++,x=>x.Settlements[0].TileIndex++,
                x=>x.Settlements[0].WorkplacePriorityOrder.Reverse(),x=>x.Settlements[0].Workplaces[1].AssignmentPriority=1}){
                var changed=Sample(true,394);edit(changed);
                Assert(Verify(changed).Outcome!=OrderOutcomeKind.Applied,"Unbound assignment change");
            }
            var stale=Sample(false,395);stale.Settlements[0].Workplaces[0].AssignedPopulation=1;
            Assert(Verify(stale).Outcome!=OrderOutcomeKind.Applied,"Workplace movement certified an inactive expert list");
            a.Settlements[0].Workplaces[0].AssignmentPriority=null;
            Assert(Verify(a).Outcome!=OrderOutcomeKind.Applied,"An incomplete priority vector was accepted");
        });
    }
}
