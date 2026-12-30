using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPendingQueue19Tests(Action<string,Action> Run)
    {
        const string parent="Extension_ArtificialWonder_Era2_ColossusOfRhodes";
        const string child="Extension_ArtificialWonderParticipation_Era2_ColossusOfRhodes";
        const string order="OrderBuyoutConstructionWithPopulationAt";
        // Reproduce the T37 E0 queue transition. This is a fixture, not an order-time frame.
        static EmpireCompleteHumanView Sample(bool before)
        {
            var v=FieldView(0);v.Meta.BridgeVersion="0.6.19";v.Meta.Turn=37;v.Meta.SandboxFrame=before?6263:6391;
            var c=new SettlementCompleteState{SettlementGuid=776,Status="City",Population=before?21:17};
            v.Settlements=[c];
            if (before)
            {
                c.ConstructionQueue.Add(new(){ConstructionId=295,TargetTileIndex=-1,DefinitionName=child,
                    Category="EmpireWideConstructionParticipation",BuyoutPopulationExact=4m});
                v.WondersAndProjects.EmpireWideConstructions=[new(){DefinitionName=parent,ParticipationDefinitionName=child,
                    ParticipantsObserved=true,ParticipatingSettlementGuids=[776],EmpireIndex=0,VisibleSiteOnly=false,
                    IsAllocated=true,Status="InConstruction",InvestedExact=538.2m,CostExact=700m,TileIndex=2832}];
            }
            foreach(var (key,kind,site) in new[]{(250,"Industry",1624),(251,"Food",1623),(257,"Industry",1851),(258,"Money",1924)})
                c.ConstructionQueue.Add(new(){QueueIndex=c.ConstructionQueue.Count,ConstructionId=(ulong)key,
                    DefinitionName="Extension_Base_"+kind,Category="ExtensionDistrict",TargetTileIndex=site});
            c.ObservedConstructionQueueLength=c.ConstructionQueue.Count;
            return v;
        }
        static GameActionCommandDto Buy(EmpireCompleteHumanView v)=>
            SimulationOrderToolHandler.TranslateToBridgeCommand("buy","city_buyout",new(){
                ["cityId"]="776",["mode"]="pop",["index"]="0"},v).Cmd!;
        static GameActionResultDto Ticket()=>new(){ActionId="buy",ActionType="buyout_construction",
            OrderType=order,Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid"};

        Run("Queue37. Show subsequent own readings without inventing a project payment or completion",()=>
        {
            var v=Sample(true);var z=Sample(false);var cmd=Buy(v);var live=Ticket();
            (OrderOutcomeKind Outcome,string Feedback) Read()=>
                SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,live,v,z);
            var observed=Read();
            Assert(observed.Outcome==OrderOutcomeKind.PendingOrUnverified &&
                observed.Feedback.Contains($"cityId=776 purchase unconfirmed. F6263 [0] {child}") &&
                observed.Feedback.Contains("F6391 different [0] Extension_Base_Industry") &&
                observed.Feedback.Contains("21 to 17") && observed.Feedback.Contains("776:queue") &&
                !observed.Feedback.Contains("Native payment") && !observed.Feedback.Contains("constructionId=") &&
                live.ObservedBuyout==null,"Missing event was hidden, inferred, or supplied as a payment.");
            // Simulate a complete callback separately. No such event was recorded in the archived T37 sample.
            live.ObservedBuyout=new(){ActionId="buy",OrderType=order,ViewerEmpireIndex=0,Turn=37,
                SettlementGuid=776,ConstructionId=295,DefinitionName=child,GameId=v.Meta.GameId,LoadId=v.Meta.LoadId,
                PopulationInvested=4,Project=new(){DefinitionName=parent,BuyOutType="Population",Status="Finished",
                    FailureFlags="None",PopulationBoughtOutPaidExact=4m}};
            Assert(Read().Outcome==OrderOutcomeKind.Applied && Read().Feedback.Contains("Native payment 4 Population"),
                "A matching callback was ignored.");
            v.WondersAndProjects.EmpireWideConstructions.Single().ParticipatingSettlementGuids.Clear();
            Assert(Read().Outcome==OrderOutcomeKind.PendingOrUnverified,"A missing participating city passed.");
        });

        Run("Queue37. A pending purchase never borrows a stale or ambiguous later head",()=>
        {
            foreach(var change in new Action<EmpireCompleteHumanView,GameActionCommandDto,GameActionResultDto>[]{
                (z,_,_)=>z.Meta.LoadId="other",(z,_,_)=>z.Meta.EmpireIndex++,(z,_,_)=>z.Meta.SandboxFrame=6263,
                (z,_,_)=>z.Meta.Turn++,(z,_,_)=>z.Settlements.Add(z.Settlements[0]),
                (z,_,_)=>z.Settlements[0].ObservedConstructionQueueLength=null,
                (z,_,_)=>z.Settlements[0].ConstructionQueue[1].ConstructionId=250,
                (_,c,_)=>c.Parameters["constructionId"]="250",(_,c,_)=>c.Parameters["constructionIndex"]="1",
                (_,_,t)=>t.OrderType="OrderBuyoutConstructionAt",(_,_,t)=>t.ActionId="other"})
            {
                var v=Sample(true);var z=Sample(false);var cmd=Buy(v);var live=Ticket();change(z,cmd,live);
                var result=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,live,v,z);
                Assert(result.Outcome!=OrderOutcomeKind.Applied && !result.Feedback.Contains("Extension_Base_Industry") &&
                    !result.Feedback.Contains("21 to 17"),"A mismatched or incomplete transition leaked into a receipt.");
            }
        });
    }
}
