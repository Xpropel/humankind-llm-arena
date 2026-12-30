using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunTradeCategory19Tests(Action<string,Action> run)
    {
        static EmpireCompleteHumanView Market(bool updated=false)
        {
            var v=FieldView(1);
            v.Meta.BridgeVersion="0.6.19";
            if (updated)v.Meta.SandboxFrame++;
            v.Economy.MoneyStockExact=updated?615.994m:703.994m;
            v.Economy.Resources=[
                new(){Name="Strategic02",MapResourceName="Resource02",IsStrategic=true,IsDiscovered=true,
                    HasAppeared=true,HaveGodAccess=false,TotalAccessCount=updated?52:51,TotalAccessCountExact=updated?52:51},
                new(){Name="Strategic03",MapResourceName="Resource03",IsStrategic=true,IsDiscovered=true,
                    HasAppeared=true,HaveGodAccess=false,TotalAccessCount=146,TotalAccessCountExact=146}];
            var trade=new TradePartnerStateDto{TradeFailureFlags="None",IsStrategicTradeAllowed=true,StrategicCatalogVisible=true};
            v.Diplomacy.MajorRelations=[new(){OtherEmpireIndex=2,OtherIsAlive=true,ExternalTrade=trade,DiplomaticState="Peace"}];
            int purchased=updated?6:5;
            trade.Offers=[new(){ResourceName="Strategic02",ResourceType="Resource02",IsStrategic=true,PurchasedCount=purchased,
                AffordableCount=1,AvailableCount=6,IncreaseTradeFailures="None",DecreaseTradeFailures="None",MoneyCostExact=88,
                ValidAccesses=[new(){Value=purchased}],FrozenAccesses=[]},
                new(){ResourceName="Strategic03",ResourceType="Resource03",IsStrategic=true,PurchasedCount=0,
                AffordableCount=1,AvailableCount=2,IncreaseTradeFailures="None",DecreaseTradeFailures="None",MoneyCostExact=514}];
            return v;
        }
        static TradePartnerStateDto Trade(EmpireCompleteHumanView v)=>v.Diplomacy.MajorRelations.Single().ExternalTrade;
        static GameActionCommandDto? Choose(EmpireCompleteHumanView v,bool all)
        {
            var args=new Dictionary<string,string>{{"empireId","2"},{"op","buy"}};
            if (all)args["category"]="Strategic";
            else {args["resource"]="Resource02";args["count"]="6";}
            return SimulationOrderToolHandler.TranslateToBridgeCommand("choice","trade_buy",args,v).Cmd;
        }
        static GameActionResultDto Ticket(bool all)=>new(){Succeeded=true,ActionType="trade_resource",ActionId="choice",
            OrderResponse="Valid",PostOrderResponse="Valid",
            OrderType=all?"OrderBuyAllTradeResourceAccesses":"OrderSetTradeResourceAccessCount"};
        run("Audit19 Buy all checks each visible price, the full stock and seat discovery without assuming a single affordable row is enough",()=>{
            var v=Market();var link=Trade(v);
            TradeSelection.Basket Preview()=>TradeSelection.Preview(v,link,"Strategic");
            Assert(Preview().Estimate==1116 && !Preview().CanRequest && Choose(v,true)==null &&
                Choose(v,false)!=null,"A 703.994 treasury could purchase the 1116 category or a valid single purchase was blocked.");
            v.Economy.MoneyStockExact=1116;link.Offers[1].AffordableCount=2;
            var group=Choose(v,true);
            Assert(Preview().CanRequest && group!=null &&
                SimulationOrderToolHandler.ValidateAgainstLiveState(group,v)==null,"Exact balance could not pay for the basket.");
            v.Economy.MoneyStockExact=1116.001m;
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(group!,v)!=null,"A stale category authorization remained active.");
            link.Offers[1].IncreaseTradeFailures="NoTradeRoad";Assert(Choose(v,true)==null,"One blocked line ignored.");
            link.Offers[1].IncreaseTradeFailures="None";link.Offers[1].MoneyCostExact=null;
            Assert(Preview().Estimate==null && Choose(v,true)==null,"Unknown price became zero.");
            link.Offers[1].MoneyCostExact=0;Assert(Preview().Estimate==88 && Choose(v,true)!=null,"Free lines omitted.");
            link.StrategicCatalogVisible=false;link.BuyAllStrategicsUpkeepExact=0;
            Assert(Choose(v,true)==null && Preview().Estimate==null && !PlayerViewBoundary.OwnNegotiations(v),
                "Unknown catalog exposed a group quote or a correlated maintenance amount.");
            link.BuyAllStrategicsUpkeepExact=null;Assert(PlayerViewBoundary.OwnNegotiations(v),"Unreadable category hidden incorrectly.");
            link.StrategicCatalogVisible=true;v.Economy.Resources[1].IsDiscovered=false;
            Assert(Choose(v,true)==null,"The category covered an undiscovered resource.");
            v.Economy.Resources[1].IsDiscovered=true;link.Offers[1].MoneyCostExact=decimal.MaxValue;
            Assert(Preview().Estimate==null,"Price overflow accepted.");
        });
        run("Economic11: category purchase shows simultaneous reductions only for a fully visible market",()=>{
            var v=Market();var link=Trade(v);
            link.Offers[1].PurchasedCount=3;
            link.Offers[1].AvailableCount=0;
            string Panel()=>EnginePanelInspector.InspectPanel(v,"trade","2");
            string Alert="also reduces license totals";
            var before=Choose(v,true);
            var p=Panel();
            Assert(before!=null && p.Contains(Alert+" | Resource03 3->0") &&
                p.Split(Alert).Length==2 && TradeSelection.Preview(v,link,"Strategic").Estimate==88,
                "Category fee included a decrease, or license reduction was silent.");
            var after=Choose(v,true);
            Assert(after!=null && before!.Parameters["quote"]==after.Parameters["quote"] &&
                link.Offers[1].PurchasedCount==3,"Viewing the summary changed an order or a holding.");
            link.Offers[1].AvailableCount=1;
            Assert(Panel().Contains(Alert+" | Resource03 3->1"),"Partial reduction lost.");
            link.StrategicCatalogVisible=false;
            Assert(!Panel().Contains(Alert),"Hidden category leaked a change.");
            link.StrategicCatalogVisible=true;
            v.Economy.Resources[1].IsDiscovered=false;
            Assert(!Panel().Contains(Alert),"Unrevealed resource in reduction list.");
            v.Economy.Resources[1].IsDiscovered=true;
            link.Offers[0].AvailableCount=link.Offers[0].PurchasedCount;
            Assert(!Panel().Contains(Alert),"No positive purchase in this category.");
            link.Offers[0].AvailableCount++;
            link.Offers[1].AvailableCount=3;
            Assert(!Panel().Contains(Alert),"Equal supply was reported as a decrease.");
        });
        run("Audit19 A license receipt reports only the selected resource, seller entitlement and precise treasury",()=>{
            var first=Market();var last=Market(true);var cmd=Choose(first,false)!;
            var ticket=Ticket(false);
            (OrderOutcomeKind Outcome,string Feedback) Read()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,first,last);
            var result=Read();
            Assert(result.Outcome==OrderOutcomeKind.Applied && result.Feedback.Contains("Bought=5->6") &&
                result.Feedback.Contains("Received from this seller=5 -> 6") &&
                result.Feedback.Contains("Own total access for Strategic02=51 -> 52") &&
                result.Feedback.Contains("703.994 -> 615.994") && !result.Feedback.Contains("197"),
                "Selected access was replaced with an empire aggregate or rounded treasury: "+result.Feedback);
            Trade(last).Offers[0].SharedCount=1;
            Assert(Read().Feedback.Contains("5 -> unknown"),"A shared delivery was assigned to this purchase.");
            ticket=Ticket(true);Assert(Read().Outcome!=OrderOutcomeKind.Applied,"Wrong native ticket.");
            ticket=Ticket(false);ticket.ActionId="replacement";Assert(Read().Outcome!=OrderOutcomeKind.Applied,"Another action's ticket.");
            ticket=Ticket(false);last.Meta.SandboxFrame--;Assert(Read().Outcome!=OrderOutcomeKind.Applied,"Stale frame.");
            last.Meta.SandboxFrame++;last.Diplomacy.MajorRelations.Add(last.Diplomacy.MajorRelations[0]);
            Assert(Read().Outcome!=OrderOutcomeKind.Applied,"Ambiguous seller.");
            last.Diplomacy.MajorRelations.RemoveAt(1);Trade(first).Offers[0].MoneyCostExact=88.001m;
            Assert(Read().Outcome!=OrderOutcomeKind.Applied,"Repriced trade matched.");
        });
        run("A removed license row needs its own completed native exchange, buyer, quote and fresh view",()=>{
            var first=Market();var last=Market(true);
            var row=Trade(first).Offers[0];
            row.AvailableCount=0;row.AffordableCount=-5;row.ValidAccesses=[];
            Trade(last).Offers.RemoveAt(0);
            last.Economy.Resources[0].TotalAccessCount=51;
            last.Economy.Resources[0].TotalAccessCountExact=51;
            var cmd=SimulationOrderToolHandler.TranslateToBridgeCommand("choice","trade_buy",
                new(){{"empireId","2"},{"op","reduce"},{"resource","Resource02"},{"count","0"}},first).Cmd!;
            var ticket=Ticket(false);
            (OrderOutcomeKind Outcome,string Feedback) Read()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,first,last);
            void Unknown(string reason)=>Assert(Read().Outcome!=OrderOutcomeKind.Applied,reason);
            Unknown("An absent offer was counted as zero.");
            OwnLicenseChangeDto Proof()=>new(){ViewerEmpireIndex=1,OtherEmpireIndex=2,GameId=first.Meta.GameId,
                LoadId=first.Meta.LoadId,ActionId=cmd.ActionId,Turn=first.Meta.Turn,ResourceType=row.ResourceType,
                ResourceName=row.ResourceName,ReviewedQuote=cmd.Parameters["quote"],PreviousPurchasedCount=5,PurchasedCount=0};
            ticket.ObservedLicenseChange=Proof();
            var ok=Read();
            Assert(ok.Outcome==OrderOutcomeKind.Applied && ok.Feedback.Contains("5 -> 0") &&
                ok.Feedback.Contains("unreported"),"Missing same-order buyer receipt or fabricated delivery delta. "+ok.Feedback);
            foreach(var mutate in new Action<OwnLicenseChangeDto>[] {
                r=>r.ViewerEmpireIndex=2,r=>r.OtherEmpireIndex=0,r=>r.OtherEmpireIndex=null,r=>r.ActionId="x",
                r=>r.Turn++,r=>r.LoadId+="x",r=>r.GameId+="x",r=>r.PurchasedCount=null,r=>r.PurchasedCount=2,
                r=>r.PreviousPurchasedCount=6,r=>r.ResourceName="Strategic03",r=>r.ResourceType="Resource03",
                r=>r.ReviewedQuote=new string('X',64)
            })
            {
                ticket.ObservedLicenseChange=Proof();
                mutate(ticket.ObservedLicenseChange);
                Unknown("A mismatched buyer receipt confirmed the removal.");
            }
            ticket.ObservedLicenseChange=Proof();
            ticket.IsTimeout=true;Unknown("Timeout.");ticket.IsTimeout=false;
            last.Meta.SandboxFrame--;Unknown("Stale.");last.Meta.SandboxFrame++;
            Trade(last).Offers.Add(row);Unknown("Conflicting market.");Trade(last).Offers.Remove(row);
            last.Economy.Resources[0].IsDiscovered=false;Unknown("Hidden resource.");
            last.Economy.Resources[0].IsDiscovered=true;
            last.Diplomacy.MajorRelations.Clear();Unknown("No current market.");
        });
        run("Audit19 Buy-all receipts reject partial category changes and preserve each exact line",()=>{
            var first=Market();var last=Market(true);
            first.Economy.MoneyStockExact=1300;Trade(first).Offers[1].AffordableCount=2;
            var cmd=Choose(first,true)!;var ticket=Ticket(true);
            bool Confirmed()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,first,last).Outcome==OrderOutcomeKind.Applied;
            Assert(!Confirmed(),"One updated line proved a whole category.");
            Trade(last).Offers[1].PurchasedCount=2;Assert(Confirmed(),"Full eligible basket missed.");
            Trade(last).Offers[0].ResourceName="Strategic03";Assert(!Confirmed(),"Swapped definition.");
            var text=File.ReadAllText(Path.Combine(TestProjectRoot,"docs","cases","trade19-luxury.example.json"));
            JsonSerializer.Deserialize<ScenarioPlan>(text,ScenarioPlan.Options)!.Validate();
        });
    }
}
