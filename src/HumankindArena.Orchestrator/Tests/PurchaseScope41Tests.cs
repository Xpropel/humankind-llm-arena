using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private static void RunPurchaseScope41Tests(Action<string,Action> run)
    {
        const string tool="city_buyout";
        const string flags="IncorrectSettlementStabilityState";
        const string item="Extension_Base_Money";
        static Dictionary<string,string> Queue()=>new(){{"cityId","1350"},{"mode","pop"},{"index","0"}};
        static Dictionary<string,string> Catalog()=>new(){{"cityId","1350"},{"mode","money"},{"available","true"},
            {"item","Infrastructure_PublicOrder_Family02_03"}};
        static EmpireCompleteHumanView Sample()
        {
            var v=Batch2BaseView(2);
            v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.GameId="review";v.Meta.LoadId="test";
            v.Meta.SandboxFrame=7157;v.Meta.Turn=41;v.Meta.EmpireIndex=2;
            // F7157 queue readings. The fixture identifier and balance are test controls.
            v.Settlements=[new(){SettlementGuid=1350,Status="City",Name="Fixture",Population=10,
                ObservedConstructionQueueLength=1,ConstructionQueue=[new(){
                    ConstructionId=9007199254740993UL,QueueIndex=0,Category="ExtensionDistrict",DefinitionName=item,
                    TargetTileIndex=1233,BuyoutPopulationExact=7m,BuyoutMoneyExact=1260m,
                    CurrentUiRemainingTurns=2,FailureFlags=flags,ProductionCostExact=360m,InvestedProductionExact=0m,
                    Presentation=new(){PopulationAllowed=true,PopulationButtonVisible=true,PopulationAffordable=true,
                        MoneyAllowed=true,MoneyAffordable=false,ProductionCostExact=360m,ProductionInvestedExact=0m,
                        ProductionGainExact=313.02m,FailureFlags=flags,Started=false,Frozen=true,
                        RemainingProductionTurns=2,ProductionTurns=3}}]}];
            return v;
        }
        static ToolProcessOutcome Check(ToolSessionContext ctx,EmpireCompleteHumanView v,Dictionary<string,string> args)=>
            new SimulationOrderToolHandler().ExecuteAsync(ctx,new(){Id="sample",Name=tool},TurnToolCatalog.AllSpecs[tool],
                args,v,default).GetAwaiter().GetResult();

        run("Review41. A frozen queue quote retains the original button flags without promising a purchase",()=>
        {
            var v=Sample();var city=v.Settlements.Single();var row=city.ConstructionQueue.Single();
            var outcome=Check(new(41,2,new(),null!,null!,null!),v,Queue());
            var initial=TurnPromptAssembler.Assemble(v,new ManualRepository()).Item1;
            string buy=EnginePanelInspector.InspectPanel(v,"cities","1350:buyout");
            string queue=EnginePanelInspector.InspectPanel(v,"cities","1350:queue");
            string edits=EditableQueueToolHandler.FormatLiveCityQueueTimeline(city,v);
            Assert(outcome.ErrorCode=="FrozenConstruction" && !outcome.Succeeded &&
                outcome.AuditedActions is [var marker] && marker.Res.OrderType=="PreFlightValidation" &&
                outcome.Feedback.Contains("PopulationAllowed=True PopulationAffordable=True Price=7") &&
                new[]{outcome.Feedback,initial,buy,queue,edits}.All(s=>s.Contains("Buyout blocked.") &&
                    s.Contains("QueueFlags="+flags) && s.Contains("UIFlags="+flags) && !s.Contains("9007199254740993")),
                "One player surface lost the native lock or exposed an identifier.");
            Assert(buy.Contains("Pop 7 (blocked)") && !buy.Contains("remaining 3") && buy.Contains("313.02") &&
                BuyoutLedger.Population(row,10)=="7 (blocked)" && !BuyoutLedger.Price(row,2000).Contains("balance after"),
                "A blocked quote was displayed as spendable.");
            var ui=row.Presentation!;
            ui.FailureFlags=null;
            string noUi=BuyoutLedger.PurchaseStatus(row);
            Assert(noUi.Contains("UIFlags=?") && noUi.Contains("QueueFlags="+flags) && !noUi.Contains("Buyout blocked."),
                "The simulation flags replaced missing button flags.");
            ui.FailureFlags=flags;ui.Frozen=false;row.FailureFlags=null;
            string noQueue=BuyoutLedger.PurchaseStatus(row);
            Assert(noQueue.Contains("QueueFlags=?") && noQueue.Contains("UIFlags="+flags) && noQueue.Contains("Buyout blocked."),
                "The button flags became queue flags.");
            ui.Frozen=true;ui.PopulationButtonVisible=false;
            var hidden=Check(new(41,2,new(),null!,null!,null!),v,Queue());
            Assert(!hidden.Feedback.Contains("Price=7") && !hidden.Feedback.Contains("PopulationAllowed") &&
                !BuyoutLedger.HasPopulationPrice(row),"Hidden currency data reached the rejection.");
        });

        run("Review41. A missing menu item neither overwrites nor resolves a frozen queue purchase",()=>
        {
            var ctx=new ToolSessionContext(41,2,new(),null!,null!,null!);
            var v=Sample();
            var first=Check(ctx,v,Queue());var second=Check(ctx,v,Catalog());
            foreach(var hit in new[]{first,second})
                ctx.RecordToolOutcomeForRejectionFeedback(tool,hit.TargetKey,hit.Succeeded,hit.ErrorCode,hit.Feedback);
            var reminders=ctx.CollectTopUnrecoverableRejections();
            Assert(first.TargetKey=="1350:queue" && second.TargetKey=="1350:catalog" &&
                second.ErrorCode=="PurchaseSelection" && second.AuditedActions.Count==0 &&
                second.Feedback.Contains("No exact match observed") && second.Feedback.Contains("1350:catalog") &&
                !second.Feedback.Contains(flags) && !second.Feedback.Contains("Frozen") && reminders.Count==2 &&
                reminders.Any(x=>x.Contains("FrozenConstruction") && x.Contains(flags)) &&
                reminders.Any(x=>x.Contains("PurchaseSelection") && x.Contains("No exact match observed")),
                "Two different operations were conflated or a catalog absence was given a fabricated cause.");
            ctx.RecordToolOutcomeForRejectionFeedback(tool,second.TargetKey,true,"","");
            Assert(ctx.CollectTopUnrecoverableRejections().Single().Contains("FrozenConstruction"),
                "Catalog success erased the independent queue issue.");
            var direct=Catalog();
            v.Settlements[0].AvailableConstructions.Add(new(){DefinitionName=direct["item"],IsPositionable=true});
            var selection=SimulationOrderToolHandler.TranslateToBridgeCommand("no-site",tool,direct,v);
            Assert(selection.Cmd==null && selection.Error!=null && !selection.Error.Contains("No exact match observed"),
                "A missing site was reported as a missing menu item.");
        });
    }
}
