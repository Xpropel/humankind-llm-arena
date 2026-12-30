using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private static void RunProjectMenu53Tests(Action<string,Action> run)
    {
        run("Project53: the population card uses its own native gates, total and initial funding state",()=>
        {
            const string part="Participation";
            var v=FieldView(2);v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.WorldSeed=null;
            var f=new CatalogBuyoutInputs{SettlementStatus="City",Captured=false,BuyoutWithMoney=true,
                BuyoutWithInfluence=true,BuyoutWithPopulation=true,MoneyOnly=false,InfluenceOnly=false,
                BuyConstructionWithInfluence=false,DefinitionAllowsBuyout=false,DefinitionAllowsPopulation=true,
                PopulationActionEnabledByScenario=true,PopulationActionRequiresUnlock=false};
            var ui=new CatalogBuyoutPrices{PopulationInstantCost=0m,TotalBuyoutWithPopulationCost=12m};
            var item=new AvailableConstructionDto{IsSharedParticipation=true,IsEmpireWideConstruction=false,
                IsAvailable=true,IsPositionable=false,DefinitionName=part,Category="EmpireWideConstructionParticipation",
                BuyoutInputs=f,UiBuyoutPrices=ui,CanAffordPopulationBuyout=true,BuyoutPopulationExact=12,
                PopulationInstantExact=0,FailureFlags="None",FullFailureFlags="None"};
            var city=new SettlementCompleteState{Status="City",SettlementGuid=1350,Population=25,AvailableConstructions=[item]};
            v.Settlements=[city];
            var p=new EmpireWideConstructionDto{EmpireIndex=2,IsAllocated=true,VisibleSiteOnly=false,Status="InConstruction",
                DefinitionName="Parent",ParticipationDefinitionName=part,ParticipantsObserved=true,ParticipatingSettlementGuids=[732]};
            v.WondersAndProjects.EmpireWideConstructions=[p];
            string Menu(bool compact=false)=>EnginePanelInspector.FormatCitySelectableBuildMenu(city,v,categoryFilter:"projects",compactMode:compact);
            bool Hint()=>Menu().Contains("available=true and mode=pop");
            Assert(CatalogQuote.Currency(item,"Money")==false && CatalogQuote.Currency(item,"Influence")==false &&
                CatalogQuote.Currency(item,"Population")==true && Menu().Contains("Direct population quote 12") &&
                Menu(true).Contains("Direct population quote 12") && Hint(),
                "The non-funding city lost the direct card or enabled another currency.");
            ui.PopulationInstantCost=2;ui.TotalBuyoutWithPopulationCost=14;
            Assert(Menu().Contains("Direct population quote 14"),"The buyout component replaced the total.");
            ui.TotalBuyoutWithPopulationCost=0;Assert(Menu().Contains("Direct population quote 0"),"Real zero missing.");
            ui.TotalBuyoutWithPopulationCost=null;Assert(!Hint(),"Missing total was reconstructed.");
            ui.TotalBuyoutWithPopulationCost=12;
            item.CanAffordPopulationBuyout=false;
            Assert(!Hint() && Menu().Contains("catalog unaffordable"),"Currency eligibility overwrote affordability.");
            item.CanAffordPopulationBuyout=null;Assert(!Hint(),"Unknown budget became permission.");
            item.CanAffordPopulationBuyout=true;
            f.PopulationActionEnabledByScenario=null;Assert(!Hint(),"Missing scenario gate.");
            f.PopulationActionEnabledByScenario=false;Assert(!Hint(),"Scenario denial.");
            f.PopulationActionEnabledByScenario=true;f.PopulationActionRequiresUnlock=true;
            Assert(!Hint() && CatalogQuote.Currency(item,"Population")==null,"Undocumented unlock path advertised.");
            f.PopulationActionRequiresUnlock=null;Assert(!Hint(),"Unknown unlock state.");
            f.PopulationActionRequiresUnlock=false;f.MoneyOnly=true;Assert(!Hint(),"Money-only row.");
            f.MoneyOnly=false;f.Captured=true;Assert(!Hint(),"Captured city.");
            f.Captured=false;f.DefinitionAllowsPopulation=false;Assert(!Hint(),"Disallowed population purchase.");
            f.DefinitionAllowsPopulation=true;item.FullFailureFlags="CannotBeBoughtOutWithPopulation";
            Assert(!Hint(),"Active native refusal ignored.");
            item.FullFailureFlags="None";p.ParticipatingSettlementGuids.Add(1350);Assert(!Hint(),"Already funding.");
            p.ParticipatingSettlementGuids.Clear();p.ParticipantsObserved=false;Assert(!Hint(),"Missing participation data.");
            p.ParticipantsObserved=true;p.EmpireIndex=1;Assert(!Hint(),"Foreign parent.");
            p.EmpireIndex=2;p.VisibleSiteOnly=true;Assert(!Hint(),"Site-only observation.");
        });
    }
}
