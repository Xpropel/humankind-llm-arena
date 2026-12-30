using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunDecisionBuyout19Tests(Action<string,Action> Run)
    {
        static EmpireCompleteHumanView Sample()
        {
            var v=FieldView(0);
            v.Meta.BridgeVersion="0.6.19";v.Meta.Turn=37;v.Meta.SandboxFrame=6263;
            v.Settlements=[new(){SettlementGuid=776,Status="City",ObservedConstructionQueueLength=2,
                ConstructionQueue=[
                    new(){QueueIndex=0,ConstructionId=295,TargetTileIndex=-1,
                        DefinitionName="Extension_ArtificialWonderParticipation_Era2_ColossusOfRhodes"},
                    new(){QueueIndex=1,ConstructionId=250,TargetTileIndex=54,DefinitionName="Extension_Base_Industry"}]}];
            return v;
        }

        static Dictionary<string,string> Request(string mode="pop")=>
            new(){{"cityId","776"},{"mode",mode},{"index","0"}};
        var spec=TurnToolCatalog.AllSpecs["city_buyout"];

        Run("Queue37. A buyout cannot bind to a replacement head in the same response",()=>
        {
            var v=Sample();
            var decision=EditableQueueToolHandler.DecisionQueues.Capture(v);
            var c=v.Settlements[0];c.ConstructionQueue.RemoveAt(0);
            c.ConstructionQueue[0].QueueIndex=0;c.ObservedConstructionQueueLength=1;v.Meta.SandboxFrame=6391;
            foreach(var mode in new[]{"pop","money","influence"})
            {
                var input=Request(mode);
                // The normal translator sees only this execution frame.
                Assert(SimulationOrderToolHandler.TranslateToBridgeCommand("q",spec.Name,input,v).Cmd?.Parameters["constructionId"]=="250",
                    "The fixture is not a rebindable live selection.");
                var blocked=decision.CheckBuyout("q",spec,input,v);
                Assert(blocked is {Succeeded:false,ErrorCode:"BuyoutRowChanged"} &&
                    blocked.AuditedActions.Count==0 && blocked.Feedback.Contains("776:queue") &&
                    blocked.Feedback.Contains("No order sent") && !input.ContainsKey("constructionId"),
                    "A previous [0] was silently rebound to the new head.");
                input["available"]="false";
                Assert(decision.CheckBuyout("q",spec,input,v)!=null,"available=false bypassed the head check.");
                input.Remove("index");input["item"]="Extension_Base_Industry";
                Assert(decision.CheckBuyout("q",spec,input,v)!=null,"The replacement was not in front at decision time.");
                input["available"]="true";
                Assert(decision.CheckBuyout("q",spec,input,v)==null,"A catalog request was mistaken for a queued order.");
            }
            Assert(EditableQueueToolHandler.DecisionQueues.Capture(v).CheckBuyout("new",spec,Request(),v)==null,
                "A new review of the replacement was blocked.");
        });

        Run("Queue37. Head identity ignores tail and progress but not duplicate names, site or scope",()=>
        {
            var v=Sample();var c=v.Settlements[0];var decision=EditableQueueToolHandler.DecisionQueues.Capture(v);
            v.Meta.SandboxFrame++;c.ConstructionQueue[0].InvestedProductionExact=600m;
            c.ConstructionQueue[1].ConstructionId=258;c.ConstructionQueue[1].TargetTileIndex=82;
            Assert(decision.CheckBuyout("q",spec,Request(),v)==null,"Unrelated queue changes blocked the head.");
            foreach(var change in new Action<EmpireCompleteHumanView>[]{
                f=>f.Meta.SandboxFrame--,f=>f.Meta.LoadId="reloaded",f=>f.Meta.EmpireIndex++,f=>f.Meta.Turn++,
                f=>f.Settlements[0].ObservedConstructionQueueLength=null,
                f=>f.Settlements[0].ConstructionQueue[0].ConstructionId=9007199254740993UL,
                f=>f.Settlements[0].ConstructionQueue[0].DefinitionName="Replacement",
                f=>f.Settlements[0].ConstructionQueue[0].TargetTileIndex=40})
            {
                var z=Sample();change(z);
                Assert(decision.CheckBuyout("q",spec,Request(),z)?.ErrorCode=="BuyoutRowChanged",
                    "An unreviewed selection or scope passed.");
            }
            var incomplete=Sample();incomplete.Settlements[0].ObservedConstructionQueueLength=null;
            Assert(EditableQueueToolHandler.DecisionQueues.Capture(incomplete).CheckBuyout("q",spec,Request(),Sample())!=null,
                "The original head was never verified.");
        });
    }
}
