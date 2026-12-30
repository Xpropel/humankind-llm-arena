using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Sim=HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunWorkerSlotHints275(Action<string,Action> run)
    {
        static EmpireCompleteHumanView Sample(int industry=0,int idle=0)
        {
            var v=BuildBaseEra1View();
            v.Meta.BridgeVersion="0.6.20";v.Meta.EmpireGuid=77;v.Meta.NumberOfMajorEmpires=4;
            v.UnavailableSections=[];
            var c=v.Settlements.Single();
            c.TileIndex=1160;c.CityFlags="None";c.Population=2+industry+idle;c.GrowthNet=-5;
            c.PopulationAssignmentPolicyName="Balanced";
            c.UiInputs=new(){AssignedPopulation=2+industry};
            c.LiveMeasures=new(){UnemployedPopulation=idle,ExactYields=new(){Population=2+industry+idle},
                Growth=new(){Net=-5,Gain=0,Loss=-1,GainOrLoss=-1}};
            c.Workplaces=[
                new(){WorkplaceType="Food",AssignedPopulation=2,MaxSlots=3},
                new(){WorkplaceType="Industry",AssignedPopulation=industry,MaxSlots=industry},
                new(){WorkplaceType="Money",AssignedPopulation=0,MaxSlots=0},
                new(){WorkplaceType="Science",AssignedPopulation=0,MaxSlots=0}];
            return v;
        }
        static string Page(EmpireCompleteHumanView v,string target="791:workforce") =>
            EnginePanelInspector.InspectPanel(v,"cities",target);
        static (string? Error,GameActionCommandDto? Cmd) Pick(EmpireCompleteHumanView v,string job,
            string? to="food",string id="791")
        {
            var args=new Dictionary<string,string>{{"cityId",id},{"job",job},{"delta","1"}};
            if(to!=null)args["toJob"]=to;
            return Sim.TranslateToBridgeCommand("one","city_workers",args,v);
        }
        static bool NoMove(string text) => !text.Contains("city_workers") && !text.Contains("city_admin(") &&
            !text.Contains("assign idle workers") && !text.Contains("toJob=");
        run("R275 a Food opening creates no idle transfer with or without idle population",()=>{
            foreach(int idle in new[]{0,1}){
                var v=Sample(idle:idle);string page=Page(v);
                Assert(!ActionAvailabilityEvaluator.EvaluateToolAvailability("city_workers",v).IsAvailable &&
                    page.Contains($"Idle={idle} | Vacancies=1 | Idle fitting open slots={idle}") &&
                    page.Contains("`Food` Open=`1`") && page.Contains("No staffed non-Food job here") &&
                    page.Contains("Idle residents cannot be a transfer source") && NoMove(page),
                    "A vacancy invented a source or advertised a missing worker menu.");
                foreach(var denied in new[]{Pick(v,"food",null),Pick(v,"idle"),Pick(v,"food")})
                    Assert(denied.Cmd==null && denied.Error?.Contains("InvalidWorkplace")==true,
                        "Missing destination, idle or same-job transfer reached a command.");
                Assert(Sim.ValidateAgainstLiveState(Pick(v,"industry").Cmd!,v)?.Contains("SourceWorkplaceEmpty")==true,
                    "The unstaffed source passed validation.");
            }
        });
        run("R275 per-city occupations override other cities and the global tool menu",()=>{
            var v=Sample(idle:1);var other=Sample(1).Settlements.Single();
            other.SettlementGuid=792;other.Name="Northport";other.Column++;other.TileIndex++;other.IsCapital=false;
            v.Settlements.Add(other);
            var schema=JsonSerializer.SerializeToNode(TurnToolCatalog.AllSpecs["city_workers"].OpenAiDefinition)!
                ["function"]!["parameters"]!.AsObject();
            DynamicActionSchemaPersonalizer.Enrich("city_workers",schema,v);
            string jobs=schema["properties"]!["job"]!["description"]!.GetValue<string>();
            string both=EnginePanelInspector.RenderCitiesPanelForPolicy(v,null,"workforce");
            int second=both.IndexOf("cityId=792",StringComparison.Ordinal);
            Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability("city_workers",v).IsAvailable &&
                jobs.Contains("791(occ=2/3, vac=1, maxMov=0)") && jobs.Contains("industry>food<=1") &&
                NoMove(Page(v)) && second>0 && NoMove(both[..second]) &&
                both[second..].Contains("cityId=\"792\", one job from [industry], toJob=\"food\", delta=1") &&
                Sim.ValidateAgainstLiveState(Pick(v,"industry","food","792").Cmd!,v)==null,
                "A valid pair from another city was missing or shown under the wrong heading.");
            var otherSeat=Sample();otherSeat.Meta.EmpireIndex=1;otherSeat.Meta.EmpireGuid=78;
            Assert(NoMove(Page(otherSeat,"792:workers")) && !Page(otherSeat,"792:workers").Contains("Northport") &&
                Pick(otherSeat,"industry","food","792").Cmd==null && NoMove(Page(otherSeat)),
                "Another view supplied the source city.");
            other.SettlementGuid=791;
            Assert(NoMove(Page(v)) && NoMove(Page(v,"Northport:workforce")) &&
                NoMove(EnginePanelInspector.RenderCitiesPanelForPolicy(v,null,"workforce")) &&
                Pick(v,"industry").Cmd==null,"An ambiguous ID supplied a worker.");
        });
        run("R275 capture restricts the destination and preserves valid transfers to Food",()=>{
            foreach(string flags in new[]{"None","Besieged","Captured","2"}){
                var v=Sample(1);var c=v.Settlements.Single();c.CityFlags=flags;
                c.Workplaces[3].MaxSlots=1;
                string page=Page(v,"791:workers");
                Assert(page.Contains("cityId=\"791\", one job from [industry], toJob=\"food\", delta=1") &&
                    !page.Contains("Food>...") && page.Contains("reassigns the whole workforce") &&
                    Sim.ValidateAgainstLiveState(Pick(v,"industry").Cmd!,v)==null,
                    "A real source disappeared or an empty destination became a source.");
                string? science=Sim.ValidateAgainstLiveState(Pick(v,"industry","science").Cmd!,v);
                Assert(flags is "Captured" or "2" ? science?.Contains("CapturedCityWorkplaceBlocked")==true : science==null,
                    "A capture restriction was ignored or generalized to all cities.");
            }
        });
        run("R275 missing rows, fractional counts and conflicting population cannot produce transfer advice",()=>{
            foreach(var edit in new Action<SettlementCompleteState>[]{
                c=>c.Workplaces.RemoveAt(3),c=>c.Workplaces[2]=null!,c=>c.Workplaces[2].WorkplaceType="Food",
                c=>c.Workplaces[1].WorkplaceType="idle",c=>c.Workplaces[1].AssignedPopulation=null,
                c=>c.Workplaces[0].MaxSlots=float.NaN,c=>c.Workplaces[0].MaxSlots=2.5f,
                c=>c.Workplaces[1].AssignedPopulation=-1,c=>c.Workplaces[1].MaxSlots=0,
                c=>c.UiInputs.AssignedPopulation=2,c=>c.LiveMeasures.UnemployedPopulation=1,
                c=>c.LiveMeasures.ExactYields.Population=2}){
                var v=Sample(1);edit(v.Settlements.Single());var text=Page(v);
                Assert(NoMove(text) && text.Contains("Idle and assignable counts unknown") &&
                    text.Contains("Starvation Crisis Note") && !text.Contains("No staffed non-Food job here") &&
                    !text.Contains("Food slots FULL"),"A missing or contradictory reading became a vacancy or a zero.");
            }
            var withheld=Sample(1);withheld.UnavailableSections.Add("Domain4.Settlements");
            Assert(NoMove(Page(withheld)) && Page(withheld).Contains("Unavailable this frame"),"A partial city offered a job.");
            var camp=Sample(1);camp.Settlements[0].Status="Camp";
            Assert(NoMove(Page(camp)) && Pick(camp,"industry").Cmd==null,"An outpost acquired city jobs.");
            var empty=Sample(1);empty.Settlements[0].Workplaces.Clear();
            Assert(NoMove(Page(empty)) && Page(empty).Contains("Workplace rows unavailable"),"Missing rows became zero.");
        });
        run("R275 full Food retains the policy warning and zero growth loss keeps the mild deficit",()=>{
            var v=Sample(1);var c=v.Settlements.Single();c.Workplaces[0].MaxSlots=2;
            var full=Page(v);
            Assert(!full.Contains("city_workers") && full.Contains("Food slots FULL (2/2") &&
                full.Contains("priorityOrder=\"Food,Industry,Science,Money\"") && !full.Contains("Food>...") &&
                Sim.ValidateAgainstLiveState(Pick(v,"industry").Cmd!,v)?.Contains("DestinationWorkplaceFull")==true,
                "Full Food advertised a transfer or an incomplete policy.");
            Assert(Sim.NormalizeWorkplacePriorityOrder("Food>...").Error!=null &&
                Sim.NormalizeWorkplacePriorityOrder("Food,Industry,Science,Money").Error==null,
                "The example did not match the policy grammar.");
            c.PopulationAssignmentPolicyName="FoodPriority";
            Assert(NoMove(Page(v)) && Page(v).Contains("Starvation Crisis (Food Slots FULL)"),"Redundant policy.");
            c.Workplaces[0].MaxSlots=3;c.LiveMeasures.Growth.Loss=0;c.LiveMeasures.Growth.GainOrLoss=0;
            Assert(Page(v).Contains("Food Deficit (GrowthLoss=0: no pop loss)") && NoMove(Page(v)),
                "A mild deficit became an active loss.");
        });
    }
}
