using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunCatalogQuoteTests(Action<string,Action> Run)
    {
        RunResourcePrereqTests(Run);
        RunProjectMenu53Tests(Run);
        Run("Construction prerequisites bind to an unambiguous appeared map and ledger pair in the viewing seat",()=>
        {
            var v=new EmpireCompleteHumanView();
            var req=new ResourceRequirementDto{ResourceName="Resource77",ResourceDefinitionName="Roller",MinimalLevelAccess=4,OptimalLevelAccess=6};
            var ac=new AvailableConstructionDto{RequiredResources=[req]};
            var ledger=v.Economy.Resources;
            ledger.Add(new(){Name="Roller",MapResourceName="Resource77",IsDiscovered=true,IsStrategic=true,
                TotalAccessCount=3,LocalizedName="Stone"});
            var r=ledger.Single();
            string Read()=>CatalogQuote.Access(v,ac,true);
            Assert(Read()=="" && ConstructionResources.Visible(ledger,[req]).Count==0,"Undisclosed deposit leaked.");
            r.HasAppeared=true;
            var resolved=ConstructionResources.Visible(ledger,[req]);
            Assert(!req.IsStrategic && resolved.Single().IsStrategic && Read().Contains("3, min 4, optimal 6 · short 1"),
                "L1 defaults replaced the actual ledger or numeric prerequisites.");
            v.Settlements=[new(){AvailableConstructions=[ac]}];
            Assert(!PlayerViewBoundary.CatalogMatches(v),"Wrong resource type matched.");
            ac.RequiredResources=resolved;
            Assert(PlayerViewBoundary.CatalogMatches(v),"Visible named pair rejected.");
            ac.RequiredResources=[req];
            r.TotalAccessCount=5;
            Assert(!Read().Contains("short") && Read().Contains("access 5"),"Access is stale.");
            r.HaveGodAccess=true;Assert(Read()=="","Omniscient row leaked.");r.HaveGodAccess=false;
            req.ResourceDefinitionName="Other";Assert(Read()=="","Contradictory keys joined.");
            req.ResourceDefinitionName="";
            Assert(Read().Contains("Roller"),"Fallback code did not resolve a unique economic entry.");
            ledger.Add(new(){Name="Other",MapResourceName="Resource77",HasAppeared=true,IsDiscovered=true});
            Assert(Read()=="","Ambiguous definition guessed.");
        });
        Run("Catalog UI totals keep all three payment modes distinct from order inputs",()=>
        {
            var view=BuildBaseEra1View();
            var prices=new CatalogBuyoutPrices{MoneyCost=4,InfluenceInstantCost=0.25m,PopulationInstantCost=3,
                TotalBuyoutWithMoneyCost=13,TotalBuyoutWithInfluenceCost=5,TotalBuyoutWithPopulationCost=7};
            var row=new AvailableConstructionDto{BuyoutInputs=new(){SettlementStatus="City",Captured=false,
                DefinitionAllowsBuyout=true,DefinitionAllowsPopulation=true,MoneyOnly=false,InfluenceOnly=false,
                BuyoutWithMoney=true,BuyoutWithPopulation=true,BuyoutWithInfluence=true,BuyConstructionWithInfluence=true},
                UiBuyoutPrices=prices,BuyoutWithMoneyCost=9,MoneyInstantCost=1,InfluenceTotalCost=4.25f,
                BuyoutPopulationExact=4,IsAvailable=true};
            string Preview()=>CatalogQuote.Preview(view,row);
            Assert(CatalogQuote.Money(row)=="13" && CatalogQuote.Influence(row,false).Contains("InfTotal=`5`") &&
                Preview().Contains("Money buyout preview · Money 13, Influence 0.25, Population 3") &&
                Preview().Contains("Influence buyout preview · Money 4, Influence 5, Population 3") &&
                Preview().Contains("Population buyout preview · Money 4, Influence 0.25, Population 7"),
                "A component or unrounded validation cost replaced the displayed price.");
            prices.TotalBuyoutWithMoneyCost=null;
            prices.TotalBuyoutWithPopulationCost=0;
            Assert(CatalogQuote.Money(row)=="?" && Preview().Contains("Population 0"),"Unknown and zero were confused.");
            row.BuyoutInfluenceExact=3;
            row.CanAffordPopulationBuyout=true;
            string Extras()=>BuyoutLedger.FormatAvailableBuyoutExtras(row);
            Assert(Extras().Contains("InfBuyout=") && Extras().Contains("PopBuyout="),"Expected legal extras.");
            row.FailureFlags="CannotBeBoughtOutWithInfluence";
            Assert(!Preview().Contains("Influence buyout preview") && CatalogQuote.Influence(row,false)=="" &&
                Preview().Contains("Money eligible, Influence blocked, Population eligible") &&
                !Extras().Contains("InfBuyout=") && Extras().Contains("PopBuyout=") &&
                CatalogQuote.TryGetDirectQuote(row,"Influence")==null,"A forbidden currency was offered.");
            row.FullFailureFlags="CanOnlyBeBoughtOut|CannotBeBoughtOutWithPopulation";
            Assert(Preview().Contains("Money eligible, Influence blocked, Population blocked") &&
                Extras()=="" && CatalogQuote.Currency(row,"Money")==true,"Independent blocks were conflated.");
            row.FullFailureFlags="CanNeverBeBoughtOut";
            Assert(Preview().Contains("Money blocked, Influence blocked, Population blocked") && Extras()=="",
                "Global denial left a menu payment.");
            row.FullFailureFlags=row.FailureFlags="None";
            row.IsSharedParticipation=true;
            // R18 A-01: shared participation gates obey native BuyoutInputs (no hardcoded currency!=Population).
            // With unobserved scenario/unlock gates, all three currencies stay fail-closed unknown (no buyout offered).
            Assert(Preview().Contains("Money unknown, Influence unknown, Population unknown") && Extras()=="",
                "A participation row with unobserved gates exposed a local buyout.");
            row.BuyoutInputs.DefinitionAllowsBuyout=false;
            row.BuyoutInputs.PopulationActionEnabledByScenario=false;
            Assert(Preview().Contains("Money blocked, Influence blocked, Population blocked") && Extras()=="",
                "A participation row denied by native definition/scenario gates exposed a local buyout.");
            row.BuyoutInputs.DefinitionAllowsBuyout=true;
            row.BuyoutInputs.PopulationActionEnabledByScenario=null;
            row.IsSharedParticipation=false;
            row.BuyoutInputs.MoneyOnly=true;
            row.BuyoutInputs.InfluenceOnly=true;
            Assert(CatalogQuote.Currency(row,"Money")==true && CatalogQuote.Currency(row,"Population")==false,
                "The native MoneyOnly branch takes precedence.");
        });
        Run("Only-buyout catalog rows keep real zero prices and independent currency blocks",()=>
        {
            var v=BuildBaseEra1View();
            var row=new AvailableConstructionDto{IsAvailable=false,DefinitionName="OnlyByPurchase",
                CanBeBoughtOutWithMoney=true,CanBeBoughtOutWithInfluence=true,CanBeBoughtOutWithPopulation=true,
                BuyoutWithMoneyCost=0,InfluenceTotalCost=0,BuyoutPopulationExact=0,
                FullFailureFlags="CanOnlyBeBoughtOut"};
            string Quote()=>CatalogQuote.Preview(v,row);
            Assert(CatalogQuote.Money(row)=="0" && Quote().Contains("Catalog money buyout 0") &&
                Quote().Contains("InfTotal=`0`") && Quote().Contains("Population quote 0"),"Zero quote hidden by production block.");
            row.FailureFlags="CannotBeBoughtOutWithMoney";
            Assert(!CatalogQuote.MoneyAllowed(row) && Quote().Contains("InfTotal="),"A currency block affected other currencies.");
            row.FullFailureFlags="CanOnlyBeBoughtOut, CanNeverBeBoughtOut";
            Assert(!Quote().Contains("Population quote") && !Quote().Contains("InfTotal="),"Global buyout prohibition ignored.");
            row.FullFailureFlags="None";
            row.FailureFlags="None";
            row.CanBeBoughtOutWithMoney=null;
            Assert(!CatalogQuote.MoneyAllowed(row),"A missing permission became a free purchase.");
        });
        Run("Economy19 native zero buyout remains free in debt without promoting a blocked, partial or priced row",()=>
        {
            var v=BuildBaseEra1View();
            var city=v.Settlements[0];v.Settlements=[city];city.Status="City";city.ConstructionQueue.Clear();
            v.Economy.MoneyStock=-5;v.Economy.MoneyStockExact=-5m;
            v.Economy.FixedPointScale=1000;v.Economy.MoneyStockRaw=-5000;
            var prices=new CatalogBuyoutPrices{MoneyCost=0m,TotalBuyoutWithMoneyCost=0m};
            var item=new AvailableConstructionDto{DefinitionName="Infrastructure_Debt",Category="Infrastructure",
                IsAvailable=true,ProductionCostExact=10m,BuyoutInputs=new(){SettlementStatus="City",Captured=false,
                    DefinitionAllowsBuyout=true,BuyoutWithMoney=true,MoneyOnly=false,InfluenceOnly=false},
                UiBuyoutPrices=prices,MoneyInstantExact=0m,MoneyInstantCost=0,BuyoutMoneyExact=0m,
                BuyoutWithMoneyCost=0,CanAffordMoneyBuyout=true};
            city.AvailableConstructions=[item];
            string Ledger()=>BuyoutLedger.Render(v,[city]);
            Assert(CatalogQuote.CanPay(v.Economy,item) && Ledger().Contains("Money=0 [Affordable]") &&
                !Ledger().Contains("Short 5"),"Confirmed zero money was compared against a negative treasury.");
            item.CanAffordMoneyBuyout=false;
            Assert(!CatalogQuote.CanPay(v.Economy,item) && Ledger().Contains("Money=0 [Unaffordable]"),
                "A failed engine check was overridden by zero.");
            item.CanAffordMoneyBuyout=null;
            Assert(!CatalogQuote.CanPay(v.Economy,item) && !Ledger().Contains("Money=0 [Affordable]"),
                "Missing eligibility was presented as a confirmed free purchase.");
            item.CanAffordMoneyBuyout=true;
            prices.TotalBuyoutWithMoneyCost=0.001m;
            Assert(!CatalogQuote.CanPay(v.Economy,item) && Ledger().Contains("Short 5.001"),"A positive fraction became free.");
            item.UiBuyoutPrices=null;
            Assert(CatalogQuote.TryGetDirectQuote(item,"Money")==null && !CatalogQuote.CanPay(v.Economy,item) &&
                !Ledger().Contains("Money=0 [Affordable]"),"A partial live menu synthesized a zero total.");
            item.UiBuyoutPrices=prices;prices.TotalBuyoutWithMoneyCost=0;
            item.FullFailureFlags="CannotBeBoughtOutWithMoney";
            Assert(!CatalogQuote.CanPay(v.Economy,item) && !Ledger().Contains("Infrastructure_Debt"),
                "Forbidden zero price leaked through the menu.");
        });

        Run("Economy19 charges on completion are not initial charges, and queue eligibility remains separate",()=>
        {
            var t=new AvailableConstructionDto{CanBeBoughtOutWithMoney=true,CanAffordMoneyBuyout=true,
                UiBuyoutPrices=new(){TotalBuyoutWithMoneyCost=13,MoneyCost=4},
                BuyoutWithMoneyCost=9,MoneyInstantExact=1,MoneyInstantCost=1,MoneyCompletionExact=3};
            var e=new EconomyAndResourcesState{MoneyStock=10,MoneyStockExact=10};
            Assert(CatalogQuote.TryGetDirectQuote(t,"Money") is {StartAmount:1m,CompletionComponent:3m,TotalAmount:13m} &&
                !CatalogQuote.CanPay(e,t),"The initial price duplicated completion or omitted it from the total.");
            e.MoneyStock=13;e.MoneyStockExact=13;
            Assert(CatalogQuote.CanPay(e,t),"Native charge exactly equaling funds was blocked.");
            var q=new QueuedConstructionDto{BuyoutMoneyExact=0m,Presentation=new(){
                MoneyAllowed=true,MoneyAffordable=false,InfluenceAllowed=true,InfluenceAffordable=true,InfluenceCostExact=0m}};
            Assert(BuyoutLedger.Price(q,-2).Contains("game reports unaffordable") &&
                !BuyoutLedger.Influence(q,-2).Contains("short"),"Queue prices ignored independent engine flags.");
        });

        Run("A computed price alone never offers a prohibited construction buyout",()=>
        {
            var v=BuildBaseEra1View();
            var city=v.Settlements[0];v.Settlements=[city];
            city.Status="City";city.ConstructionQueue.Clear();
            var ac=new AvailableConstructionDto{DefinitionName="Extension_NationalProject_SpaceRace_Level1",
                IsPositionable=true,IsAvailable=true,ProductionCost=938,BuyoutWithMoneyCost=3283,InfluenceTotalCost=14054};
            city.AvailableConstructions=[ac];
            v.Economy.MoneyStock=3300;
            bool Offered()=>TurnToolCatalog.EvaluateDynamicPalette(v,new HashSet<string>()).ActiveToolNames.Contains("city_buyout");
            Assert(!Offered() && CatalogQuote.Money(ac)=="unavailable" && CatalogQuote.Influence(ac,true)=="",
                "Engine refusal replaced by speculative catalog price.");
            ac.CanBeBoughtOutWithMoney=true;
            ac.FullFailureFlags="InsufficientResources|CannotBeBoughtOutWithMoney";
            Assert(!Offered(),"Contradictory permission ignored.");
            ac.FullFailureFlags="None";ac.MoneyInstantCost=18;
            Assert(!Offered(),"Initial charge not included.");
            ac.MoneyInstantCost=17;
            Assert(Offered() && CatalogQuote.Money(ac)=="3283","Exact balance wrongly rejected.");
            ac.BuyoutWithMoneyCost=0;
            Assert(Offered() && CatalogQuote.Money(ac)=="0","A reported zero price was lost.");
            ac.BuyoutWithMoneyCost=null;
            Assert(!Offered() && CatalogQuote.Money(ac)=="unavailable","An unknown price was converted to zero.");
            ac.BuyoutWithMoneyCost=1_500_000;v.Economy.MoneyStock=1_600_000;
            Assert(Offered(),"A large native price was discarded.");
            v.Economy.MoneyStock=null;
            Assert(!CatalogQuote.CanPay(v.Economy,ac),"The player's treasury is unavailable.");
        });
    }
}
