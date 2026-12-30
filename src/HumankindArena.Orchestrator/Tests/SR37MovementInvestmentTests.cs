using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    static void RunMovementInvestmentTests(Action<string,Action> run)
    {
        run("SR37-18 movement retains a verified original queue order and counts invested science independently of stock",()=>
        {
            EmpireCompleteHumanView Point(bool end){
                var p=FieldView(3);
                p.Meta.BridgeVersion=ArenaRelease.Current;
                p.Meta.Turn=2;p.Meta.SandboxFrame=end?284:279;p.Meta.SeatObservationSequence=end?98:97;
                p.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddMilliseconds(p.Meta.SandboxFrame);
                var tech=p.Technology;
                tech.QueueSource="Simulation.TechnologyQueue";tech.QueueObserved=true;tech.QueueViewerEmpireIndex=3;
                tech.ResearchStockSource=tech.QueueSource+".CurrentResourceStock";tech.ResearchStockExact=0;
                tech.CompletedCount=end?3:0;tech.AllTechnologies.Clear();tech.Queue.Clear();
                foreach(int number in new[]{1,4,2,3}){
                    bool paid=end && number!=3;
                    decimal amount=end?(number==3?5:9):number==1?2:0;
                    string id="Technology_Era1_0"+number;
                    tech.AllTechnologies.Add(new(){DefinitionName=id,EraIndex=1,CostExact=9,InvestedScienceExact=amount,
                        IsInQueue=!paid,State=paid?"Completed":"Available"});
                    if(!paid)tech.Queue.Add(new(){DefinitionName=id,QueueIndex=tech.Queue.Count,EraIndex=1,
                        CostExact=9,InvestedScienceExact=amount});
                }
                tech.AllTechnologies=tech.AllTechnologies.OrderBy(t=>t.DefinitionName).ToList();
                return p;
            }
            string? Read(EmpireCompleteHumanView a,EmpireCompleteHumanView b)=>
                SimulationOrderToolHandler.MovementInvestment(a,b,out _);
            var first=Point(false);var final=Point(true);
            string? label=SimulationOrderToolHandler.MovementInvestment(first,final,out var ids);
            Assert(label?.Contains("Queue investment +30 Science")==true && label.Contains("Science stock 0 -> 0") &&
                ids?.SequenceEqual(first.Technology.Queue.Take(3).Select(x=>x.DefinitionName))==true,
                "Exact investment lost or catalogue order substituted");
            final.Technology.ResearchStockExact=0.125m;
            Assert(Read(first,final)?.Contains("Science stock 0 -> 0.125")==true,"Stock added to investment");
            foreach(Action<EmpireCompleteHumanView> change in new Action<EmpireCompleteHumanView>[]{
                p=>p.Meta.LoadId="foreign",p=>p.Meta.Turn=3,p=>p.Meta.EmpireIndex=1,p=>p.Meta.SandboxFrame=279,
                p=>p.Meta.CapturedAtUtc=first.Meta.CapturedAtUtc,p=>p.Meta.SeatObservationSequence=97,
                p=>p.Technology.QueueSource="AI",p=>p.Technology.QueueViewerEmpireIndex=0,p=>p.Technology.QueueObserved=false,
                p=>p.Technology.ResearchStockExact=null,p=>p.Technology.ResearchStockSource="AI",
                p=>p.Technology.Queue[0].InvestedScienceExact=null,p=>p.Technology.Queue[0].CostExact=8,
                p=>p.Technology.AllTechnologies.RemoveAt(1),p=>p.Technology.AllTechnologies[0].CostExact=8,
                p=>p.Technology.AllTechnologies[0].InvestedScienceExact=8.9m,p=>p.Technology.CompletedCount=1,
                p=>p.Technology.Queue.Add(p.Technology.Queue[0]),p=>p.Technology.AllTechnologies[3].State="Available"}){
                var v=Point(true);change(v);
                Assert(Read(first,v)==null,"Unbound queue read generated an investment total");
            }
        });
    }
}
