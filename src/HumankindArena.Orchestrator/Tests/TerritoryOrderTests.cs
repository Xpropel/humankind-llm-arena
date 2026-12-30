using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private static void RunTerritoryOrderTests(Action<string,Action> Run)
    {
        RunUpgradeReadings276(Run);
        static EmpireCompleteHumanView Region()
        {
            var v=FieldView(2);v.Meta.IsAlive=true;v.Economy.CanAttachCamps=true;
            v.Settlements=[new(){SettlementGuid=903,Status="City",MainTerritoryIndex=37,AttachedTerritoryIndices=[37,34],
                AttachableTerritories=[new(){TerritoryIndex=33,CampSettlementGuid=1550,CanAttachNow=true,AttachCost=30,AttachCurrency="Influence",FailureFlags="None"}],
                DetachOptions=[new(){TerritoryIndex=34,CanDetachNow=true,FailureFlags="None"}]},
                new(){SettlementGuid=1550,Status="Camp",MainTerritoryIndex=33,TileIndex=1}];
            v.Economy.InfluenceStock=29.999f;v.Economy.MoneyStock=100;
            return v;
        }
        Run("Attachment pricing follows the empire's actual currency and never rounds a deficit into eligibility",()=>
        {
            var v=Region();var quote=v.Settlements[0].AttachableTerritories.Single();
            var a=SimulationOrderToolHandler.TranslateToBridgeCommand("join","attach_outpost",new(){{"cityId","903"},{"outpostId","1550"}},v).Cmd!;
            Assert(!ExpansionQuote.CanAttach(v,quote) && a.Parameters["territoryIndex"]=="33" &&
                SimulationOrderToolHandler.ValidateAgainstLiveState(a,v)?.Contains("CannotAttachOutpost")==true,"Fractional deficit ignored.");
            v.Economy.InfluenceStock=30;
            Assert(ExpansionQuote.CanAttach(v,quote),"Exact price was blocked.");
            quote.AttachCurrency="Money";v.Economy.InfluenceStock=0;
            Assert(ExpansionQuote.CanAttach(v,quote) && ExpansionQuote.Format(v,quote).Contains("Money"),"Wrong stock.");
            quote.AttachCost = 1000000f;
            quote.AttachCostExact = 1000000.002m;
            v.Economy.MoneyStock = 1000000f;
            v.Economy.MoneyStockExact = 1000000.001m;
            var precise = SimulationOrderToolHandler.TranslateToBridgeCommand("join","attach_outpost",
                new(){{"cityId","903"},{"outpostId","1550"}},v).Cmd!;
            Assert(!ExpansionQuote.CanAttach(v,quote) && precise.Parameters["cost"] == "1000000.002" &&
                ExpansionQuote.Format(v,quote).Contains("need `+0.001` Money"), "Float precision changed the attachment quote.");
            v.Economy.MoneyStockExact = quote.AttachCostExact;
            Assert(ExpansionQuote.CanAttach(v,quote), "The true fractional balance was enough.");
            quote.AttachCurrency="";
            Assert(!ExpansionQuote.CanAttach(v,quote),"Guessed currency.");
        });
        Run("CityOrders11: attachment receipts bind the original ticket and disclose only the verified city reading",()=>
        {
            var v=Region();var z=Region();
            v.Meta.BridgeVersion=z.Meta.BridgeVersion="0.6.19";
            z.Meta.SandboxFrame++;
            var c=z.Settlements[0];
            z.Settlements.RemoveAt(1);c.AttachedTerritoryIndices.Add(33);
            z.Economy.MoneyStockExact=25.75m;
            c.ObservedConstructionQueueLength=1;
            c.ConstructionQueue=[new(){ConstructionId=96,QueueIndex=0,DefinitionName="Extension_Base_Industry",
                BuyoutMoneyExact=9.125m,BuyoutPopulationExact=100m,
                Presentation=new(){FailureFlags="None",MoneyAllowed=true,MoneyAffordable=false,
                    PopulationAllowed=true,PopulationButtonVisible=false}}];
            c.Workplaces=[new(){WorkplaceType="Food",AssignedPopulation=7,MaxSlots=8},
                new(){WorkplaceType="Science",AssignedPopulation=2,MaxSlots=4}];
            var cmd=new GameActionCommandDto{ActionType="attach_territory_to_city",ActionId="bind",Parameters=new(){
                ["citySettlementGuid"]="903",["territoryIndex"]="33",["campSettlementGuid"]="1550"}};
            var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                OrderType="OrderAttachTerritoryToCity",OrderResponse="Valid",PostOrderResponse="Valid"};
            (OrderOutcomeKind Outcome,string Feedback) Check()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2,cmd,ticket,v,z);
            var good=Check();
            Assert(good.Outcome==OrderOutcomeKind.Applied && good.Feedback.Contains("Food 7/8") &&
                good.Feedback.Contains("MoneyPrice=9.125 MoneyAffordable=False Treasury=25.75") &&
                !good.Feedback.Contains("PopulationPrice="),"Lost the current queue reading or exposed a hidden button.");
            c.ObservedConstructionQueueLength=null;
            Assert(!Check().Feedback.Contains("MoneyPrice"),"Missing queue provenance.");
            ticket.ActionId="other";
            Assert(Check().Outcome==OrderOutcomeKind.PendingOrUnverified && !Check().Feedback.Contains("Food 7/8"),
                "An unrelated order acquired a receipt.");
            ticket.ActionId=cmd.ActionId;ticket.PostOrderResponse=null;
            Assert(Check().Outcome==OrderOutcomeKind.PendingOrUnverified,"Missing native ticket.");
            ticket.PostOrderResponse="Valid";c.AttachedTerritoryIndices.Add(33);
            Assert(Check().Outcome==OrderOutcomeKind.PendingOrUnverified,"Duplicate territory matched.");
            c.AttachedTerritoryIndices.Remove(33);
            z.Settlements.Add(c);
            Assert(Check().Outcome==OrderOutcomeKind.PendingOrUnverified,"Ambiguous destination.");
        });
        Run("CityOrders11: automatic job changes or an unmatched order cannot certify a worker transfer",()=>
        {
            var v=Region();var z=Region();
            v.Meta.BridgeVersion=z.Meta.BridgeVersion="0.6.19"; z.Meta.SandboxFrame++;
            v.Settlements[0].Workplaces=[new(){WorkplaceType="Food",AssignedPopulation=7,MaxSlots=8},
                new(){WorkplaceType="Science",AssignedPopulation=2,MaxSlots=4}];
            z.Settlements[0].Workplaces=[new(){WorkplaceType="Food",AssignedPopulation=8,MaxSlots=8},
                new(){WorkplaceType="Science",AssignedPopulation=1,MaxSlots=4}];
            var cmd=new GameActionCommandDto{ActionType="adjust_workplace_population",ActionId="w",Parameters=new(){
                ["settlementGuid"]="903",["workplace"]="Science",["toWorkplace"]="Food",["delta"]="1"}};
            var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                OrderType="OrderMoveWorkplacePopulation",OrderResponse="Valid",PostOrderResponse="Valid"};
            OrderOutcomeKind Check()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2,cmd,ticket,v,z).Outcome;
            Assert(Check()==OrderOutcomeKind.Applied,"Paired specialist movement missed.");
            z.Settlements[0].Workplaces[1].AssignedPopulation=2;
            Assert(Check()==OrderOutcomeKind.PendingOrUnverified,"One-sided assignment confirmed the command.");
            z.Settlements[0].Workplaces[1].AssignedPopulation=1;
            ticket.ActionId="other";Assert(Check()==OrderOutcomeKind.PendingOrUnverified,"Mismatched worker ticket.");
            ticket.ActionId=cmd.ActionId;ticket.OrderType="OrderSetAssignmentPolicy";
            Assert(Check()==OrderOutcomeKind.PendingOrUnverified,"Another order certified a worker move.");
            ticket.OrderType="OrderMoveWorkplacePopulation";z.Meta.SandboxFrame--;
            Assert(Check()==OrderOutcomeKind.PendingOrUnverified,"Stale workforce.");
        });
        Run("CityOrders11: detachment and outpost upgrade require their own native receipt",()=>
        {
            var v=Region();var z=Region();
            v.Meta.BridgeVersion=z.Meta.BridgeVersion="0.6.19"; z.Meta.SandboxFrame++;
            z.Settlements[0].AttachedTerritoryIndices.Remove(34);
            z.Settlements.Add(new(){Status="Camp",MainTerritoryIndex=34,SettlementGuid=4001,TileIndex=2});
            var cmd=new GameActionCommandDto{ActionType="detach_territory_from_city",ActionId="detach",Parameters=new(){
                ["citySettlementGuid"]="903",["territoryIndex"]="34"}};
            var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                OrderType="OrderDetachTerritoryFromCity",OrderResponse="Valid",PostOrderResponse="Valid"};
            OrderOutcomeKind Check()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2,cmd,ticket,v,z).Outcome;
            Assert(Check()==OrderOutcomeKind.Applied,"Matching detached camp missed.");
            ticket.ActionId="another";
            Assert(Check()==OrderOutcomeKind.PendingOrUnverified,"Detached by another command.");
            cmd.ActionType=ticket.ActionType="evolve_outpost_to_city";cmd.Parameters=new(){["settlementGuid"]="1550"};
            ticket.OrderType="OrderSettlementEvolveToCity";z.Settlements[1].Status="Evolving";
            Assert(Check()==OrderOutcomeKind.PendingOrUnverified,"Evolution by another command.");
            cmd.ActionId=ticket.ActionId="upgrade";
            Assert(Check()==OrderOutcomeKind.Applied,"Started evolution was missed.");
        });
        Run("Territory receipts require the requested pair, land transfer and exact new settlement",()=>
        {
            var v=Region();var z=Region();z.Meta.SandboxFrame++;
            v.Economy.InfluenceStock=50;z.Economy.InfluenceStock=20;
            var p=new Dictionary<string,string>{{"citySettlementGuid","903"},{"territoryIndex","33"},{"campSettlementGuid","1550"}};
            bool Applied(string action,string order)=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2,
                new(){ActionType=action,Parameters=p},new(){Succeeded=true,OrderType=order,OrderResponse="Valid"},v,z)
                    .Outcome==OrderOutcomeKind.Applied;
            bool Joined()=>Applied("attach_territory_to_city","OrderAttachTerritoryToCity");
            z.Settlements.RemoveAt(1);z.Settlements[0].AttachedTerritoryIndices.Add(31);
            Assert(!Joined(),"Missing outpost and a payment verified a different territory.");
            z.Settlements[0].AttachedTerritoryIndices.Add(33);
            Assert(Joined(),"Matching territory not recognized.");
            z=Region();z.Meta.SandboxFrame++;
            p["territoryIndex"]="34";z.Settlements[0].AttachedTerritoryIndices.Remove(34);
            bool Detached()=>Applied("detach_territory_from_city","OrderDetachTerritoryFromCity");
            Assert(!Detached(),"A missing territory was sufficient.");
            z.Settlements.Add(new(){Status="Camp",MainTerritoryIndex=34,SettlementGuid=4001,TileIndex=2});
            Assert(Detached(),"Matching detached camp not recognized.");
            p["tileIndex"]="0";p["armyGuid"]="33";
            Assert(!Applied("found_outpost","OrderArmySettle"),"A new camp elsewhere confirmed settlement.");
        });
    }
}
