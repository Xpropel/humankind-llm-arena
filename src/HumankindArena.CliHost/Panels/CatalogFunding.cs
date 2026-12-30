using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

// SettlementCursorSnapshot exposes price, currency permissions and the card's
// own budget check separately. ValidateOrderBuyoutAvailableConstruction uses a
// different overload. No combination of these observations certifies a purchase.
public static class CatalogFunding
{
    private static string Number(decimal? value)=>value?.ToString("G29",CultureInfo.InvariantCulture)??"unknown";

    public static string Read(EmpireCompleteHumanView v,AvailableConstructionDto item,string currency,bool compact=false)
    {
        if (item?.BuyoutInputs==null || item.UiBuyoutPrices==null || v?.Meta==null || v.Meta.EmpireIndex<0 ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,19) ||
            CatalogQuote.TryGetDirectQuote(item,currency) is not {FromUiTotal:true} quote)return "";
        var afford=quote.EngineAffordable?.ToString()??"unknown";
        string condition="Catalog"+currency+"Affordable="+afford;
        if(compact)return condition;
        string amount=currency+"Quote="+Number(quote.TotalAmount);
        var e=v.Economy;
        bool visible=e!=null && v.UnavailableSections?.Contains("Domain3.Economy")==false;
        string stock=currency switch
        {
            "Money"=>" Treasury="+Number(visible && BalanceReading.Consistent(e!.MoneyStock,e.MoneyStockExact,
                e.MoneyStockRaw,e.FixedPointScale) ? BalanceReading.Money(e):null),
            "Influence"=>" InfluenceStock="+Number(visible && BalanceReading.Consistent(e!.InfluenceStock,
                e.InfluenceStockExact,e.InfluenceStockRaw,e.FixedPointScale) ? BalanceReading.Influence(e):null),
            _=>""
        };
        return amount+stock+" "+condition;
    }
}
