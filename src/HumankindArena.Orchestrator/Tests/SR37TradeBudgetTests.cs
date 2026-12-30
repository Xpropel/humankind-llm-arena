using HumankindArena.CliHost;
using HumankindArena.Contracts;
namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private static void RunTradeBudgetTests(Action<string,Action> run)
    {
        string Render(List<TradedResourceOfferDto> rows)=>
            EnginePanelInspector.FormatCompactEmbeddedMinorSummary(new MinorFactionRelationDto{
                TerritoryIndices=[3],ExternalTrade=new TradePartnerStateDto{Offers=rows}});
        TradedResourceOfferDto Sale(int bought,int supply,int extra,decimal? price=15m,string flags="None")=>
            new(){PurchasedCount=bought,AvailableCount=supply,AffordableCount=extra,
                MoneyCostExact=price,MoneyCost=(float)(price??0),IncreaseTradeFailures=flags};
        run("SR37 buyer choices count higher supply separately from each additional affordable license",()=>{
            List<TradedResourceOfferDto> rows=[Sale(0,1,0,30),Sale(0,1,0,90),Sale(1,3,0),Sale(1,3,0)];
            Assert(Render(rows).Contains("TypesWithExtraSupply=`4`, TypesYouCanBuyNow=`0`") &&
                !Render(rows).Contains("AvailToBuy"),"four available supplies, zero choices");
            rows[2].AffordableCount=1;rows[3].AffordableCount=2;
            Assert(Render(rows).Contains("TypesYouCanBuyNow=`2` (one more copy, separately)"),"choices vs copies");
            rows[3].IncreaseTradeFailures="NoTrade";
            Assert(Render(rows).Contains("TypesYouCanBuyNow=`1`"),"increase failure");
        });
        run("SR37 buyer choices distinguish free exact prices, unknown amounts, deficits and saturated rows",()=>{
            List<TradedResourceOfferDto> rows=[Sale(0,1,0,0),Sale(1,2,0,null),Sale(0,2,0,0,"Unavailable"),
                Sale(3,1,-2),Sale(int.MaxValue,int.MaxValue,1),Sale(1,1,1),Sale(-1,2,1)];
            Assert(Render(rows).Contains("TypesWithExtraSupply=`3`, TypesYouCanBuyNow=`1`"),"zero, missing and invalid");
            Assert(!Render([]).Contains("MinorTrade"),"no supply");
        });
    }
}