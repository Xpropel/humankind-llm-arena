using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Sim=HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunWorkerCapacity275(Action<string,Action> run)
    {
        const string filled=" Food is full at F96 (8/8, Open=0).";
        const string stop=" No order sent. F96 Food Open=0. See view_panel(tab=\"cities\",targetId=\"1025:workforce\").";
        static EmpireCompleteHumanView View(bool after=true)
        {
            var v=BuildBaseEra1View();var m=v.Meta;
            m.BridgeVersion="0.6.20";m.GameId="test";m.LoadId="one";m.EmpireIndex=0;m.EmpireGuid=77;
            m.NumberOfMajorEmpires=4;m.Turn=54;m.SandboxFrame=after?96:93;m.SeatObservationSequence=after?45:44;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(m.SandboxFrame);m.WorldSeed=null;
            v.UnavailableSections=[];
            var city=v.Settlements.Single();
            city.Name="Gardenvale";city.SettlementGuid=1025;city.TileIndex=1160;city.CityFlags="None";
            city.Population=23;city.PopulationLimit=29;city.UiInputs=new(){AssignedPopulation=23};
            city.LiveMeasures=new(){UnemployedPopulation=0,ExactYields=new(){Population=23,PopulationLimit=29}};
            city.Workplaces=[
                new(){WorkplaceType="Food",AssignedPopulation=after?8:7,MaxSlots=8},
                new(){WorkplaceType="Industry",AssignedPopulation=6,MaxSlots=7},
                new(){WorkplaceType="Money",AssignedPopulation=4,MaxSlots=5},
                new(){WorkplaceType="Science",AssignedPopulation=after?5:6,MaxSlots=9}];
            return v;
        }
        static Dictionary<string,string> Args(string source)=>new(){
            ["cityId"]="1025",["job"]=source,["toJob"]="food",["delta"]="1"};
        static GameActionCommandDto Command(EmpireCompleteHumanView v,string source)=>
            Sim.TranslateToBridgeCommand("one","city_workers",Args(source),v).Cmd!;
        static GameActionResultDto Ticket()=>new(){ActionId="one",ActionType="adjust_workplace_population",
            Succeeded=true,OrderType="OrderMoveWorkplacePopulation",OrderResponse="Valid",
            PostOrderResponse="Valid",PostOrderResponseValue=1};
        static ToolProcessOutcome Deny(EmpireCompleteHumanView v,int seat=0,int turn=54)
        {
            // Null transport is deliberate. A posted order must not satisfy this fixture.
            var ctx=new ToolSessionContext(turn,seat,new(),null!,null!,null!);
            var args=Args("industry");
            var call=new LlmToolCall{Id="one",Name="city_workers",
                ArgumentsJson="""{"cityId":"1025","job":"industry","toJob":"food","delta":1}"""};
            return new Sim().ExecuteAsync(ctx,call,TurnToolCatalog.AllSpecs[call.Name],args,v,default)
                .GetAwaiter().GetResult();
        }
        run("R275 a verified final vacancy gets one early cue with unchanged job and policy details",()=>{
            var a=View(false);var b=View();var cmd=Command(a,"science");var ticket=Ticket();
            Assert(Sim.ValidateAgainstLiveState(cmd,a)==null,"A real vacancy was blocked.");
            var result=Sim.VerifySimulationStateDiffOutcome(0,cmd,ticket,a,b);
            b.Meta.SeatObservationSequence=null;
            var old=Sim.VerifySimulationStateDiffOutcome(0,cmd,ticket,a,b);
            Assert(old.Outcome==OrderOutcomeKind.Applied && result.Outcome==old.Outcome &&
                result.Feedback.Split(filled).Length==2 && result.Feedback.Replace(filled,"")==old.Feedback &&
                result.Feedback.IndexOf(filled,StringComparison.Ordinal)+filled.Length+9<=220 &&
                result.Feedback.Contains("Workplaces=[Food `8/8`, Industry `6/7`, Money `4/5`, Science `5/9`]") &&
                result.Feedback.Contains("Changes=[Food: `7->8`, Science: `6->5`]") &&
                !result.Feedback.Contains("No order sent."),"The cue changed the receipt or hid its original fields.");
        });
        run("R275 full destination is a local refusal and the named city opens with zero vacancies there",()=>{
            var v=View();v.Meta.SeatObservationSequence=46;var cmd=Command(v,"industry");
            string raw=Sim.ValidateAgainstLiveState(cmd,v)!;
            var result=Deny(v);var row=result.AuditedActions.Single().Res;
            var obs=PlayerOrderObservation.Capture(0,54,v,result);
            Assert(raw.StartsWith("ERROR [DestinationWorkplaceFull]",StringComparison.Ordinal) &&
                !raw.Contains("No order sent.") && !result.Succeeded && result.ErrorCode=="DestinationWorkplaceFull" &&
                result.Feedback==raw+stop && result.Feedback.Length<=220 && result.UpdatedView==v &&
                !row.Succeeded && row.OrderType=="PreFlightValidation" && row.OrderResponse=="DestinationWorkplaceFull" &&
                row.PostOrderResponse==null && row.PostOrderResponseValue==null && row.Message==raw &&
                obs is {InputFrame:96,ReturnedFrame:null,Returned:null} &&
                obs.Input.GetProperty("Selections")[0].GetProperty("Workplaces").GetArrayLength()==4,
                "The preflight became a dispatch, extra reading or unbound note.");
            var page=EnginePanelInspector.InspectPanel(v,"cities","1025:workforce");
            Assert(page.Contains("cityId=1025") && page.Contains("Food 8/8 | Open=0") &&
                page.Contains("Science 5/9 | Open=4"),"The advertised selector did not reveal the per-job numbers.");
        });
        run("R275 the cross-city enum cannot make a full destination available in this city",()=>{
            var v=View();var other=View(false).Settlements.Single();other.SettlementGuid=1400;
            other.IsCapital=false;other.TileIndex++;other.Column++;v.Settlements.Add(other);
            var spec=JsonSerializer.SerializeToNode(TurnToolCatalog.AllSpecs["city_workers"].OpenAiDefinition)!;
            var schema=spec["function"]!["parameters"]!.AsObject();
            DynamicActionSchemaPersonalizer.Enrich("city_workers",schema,v);
            var dest=schema["properties"]!["toJob"]!;
            string desc=schema["properties"]!["job"]!["description"]!.GetValue<string>();
            string hint=dest["description"]!.GetValue<string>();
            Assert(dest["enum"]!.AsArray().Any(p=>p!.GetValue<string>()=="food") &&
                   hint.EndsWith("See job for transfers and limits by city.",StringComparison.Ordinal) &&
                   !hint.Contains("1025(") && !hint.Contains("1400(") &&
                desc.Contains("1025(Food 8/8") && desc.Contains("1400(Food 7/8") &&
                !desc.Split("1400(occ=")[0].Contains("industry>food<=") &&
                desc.Contains("industry>food<=1") && Deny(v).Feedback.EndsWith(stop,StringComparison.Ordinal),
                "A city with an open slot supplied another city's available destinations.");
            var args=Args("industry");args["cityId"]="1400";
            Assert(Sim.ValidateAgainstLiveState(Sim.TranslateToBridgeCommand("two","city_workers",args,v).Cmd!,v)==null,
                "The other city's legal order was blocked.");
        });
        run("R275 stale, partial or conflicting views never acquire a filled-job observation",()=>{
            var a=View(false);var cmd=Command(a,"science");
            foreach(var mutate in new Action<EmpireCompleteHumanView>[]{
                v=>v.Meta.GameId="elsewhere",v=>v.Meta.LoadId="other",v=>v.Meta.EmpireGuid++,
                v=>v.Meta.EmpireIndex=1,v=>v.Meta.Turn++,v=>v.Meta.SandboxFrame=93,
                v=>v.Meta.SeatObservationSequence=44,v=>v.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc,
                v=>v.UnavailableSections.Add("Settlements"),v=>v.Settlements[0].TileIndex++,
                v=>v.Settlements[0].LiveMeasures.UnemployedPopulation=1,
                v=>v.Settlements[0].UiInputs.AssignedPopulation=22,
                v=>v.Settlements[0].Workplaces[0].MaxSlots=9,
                v=>v.Settlements[0].Workplaces[0].AssignedPopulation=7,
                v=>v.Settlements[0].Workplaces[2].MaxSlots=null,
                v=>v.Settlements[0].Workplaces[1].MaxSlots=8,
                v=>{v.Settlements[0].Workplaces[1].AssignedPopulation=5;v.Settlements[0].Workplaces[2].AssignedPopulation=5;}
            }){
                var b=View();mutate(b);
                Assert(!Sim.VerifySimulationStateDiffOutcome(0,cmd,Ticket(),a,b).Feedback.Contains("is full at F"),
                    "Unbound, open or changed workforce received the extra cue.");
            }
            foreach(var mutate in new Action<GameActionResultDto>[]{
                r=>r.ActionId="other",r=>r.PostOrderResponseValue=null,r=>r.PostOrderResponseValue=2,
                r=>r.FailureCode="Rejected",r=>r.OrderType="OrderSetAssignmentPolicy",r=>r.IsTimeout=true}){
                var ticket=Ticket();mutate(ticket);
                Assert(!Sim.VerifySimulationStateDiffOutcome(0,cmd,ticket,a,View()).Feedback.Contains("is full at F"),
                    "Inconclusive ticket acquired an observation.");
            }
        });
        run("R275 rejection guidance stays local to this preflight and leaves other limits alone",()=>{
            var v=View();
            Assert(!Deny(v,1).Feedback.Contains(":workforce") && !Deny(v,0,55).Feedback.Contains(":workforce"),
                "Advice crossed seat or turn.");
            v.UnavailableSections.Add("Settlements");
            Assert(!Deny(v).Feedback.Contains(":workforce"),"Incomplete view acquired a new reading.");
            var prior=View(false);var cmd=Command(prior,"industry");cmd.Parameters["delta"]="2";
            Assert(Sim.ValidateAgainstLiveState(cmd,prior)?.Contains("DestinationWorkplaceShort")==true,
                "One open slot became a full workplace.");
            cmd.Parameters["delta"]="1";
            Assert(Sim.ValidateAgainstLiveState(cmd,prior)==null,"A slot with space was no longer valid.");
        });
    }
}
