using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

internal static class CampAffordability
{
    // The disabled button has its own tooltip. It does not certify the occupied
    // tile. In particular a legal balance cannot resolve a direct site restriction.
    internal static string ButtonMinimum(FormationButton? button,decimal? stock,float? observedStock,
        int viewFrame,int menuFrame,bool influence)
    {
        if(button?.Name!="CreateCamp" || button.Ready!=false || viewFrame<0 || viewFrame!=menuFrame ||
            !SettlementSiteScope.Disclosable(button.FailureFlags,false) || button.FailureFlags[0].Names.Length!=0 ||
            button.FailureFlags[1].Names is not [var flag] ||
            flag!=(influence?"NotEnoughMinimumInfluence":"NotEnoughMinimumMoney") ||
            !ulong.TryParse(button.FailureFlags[1].MaskHex.AsSpan(2),System.Globalization.NumberStyles.AllowHexSpecifier,
                System.Globalization.CultureInfo.InvariantCulture,out var bit) || bit!=(influence?16UL:8UL))return "";
        var exact=influence?button.InfluenceExact:button.MoneyExact;
        var displayed=influence?button.Influence:button.Money;
        if(exact is not (>0 and <int.MaxValue) || displayed.HasValue && displayed.Value!=(float)exact.Value ||
            stock is not (>int.MinValue and <int.MaxValue) || stock.Value>=exact.Value ||
            observedStock.HasValue && observedStock.Value!=(float)stock.Value)return "";
        string resource=influence?"Influence":"Money";
        return FormattableString.Invariant($" | General minimum {resource}={exact:G29} across adjacent territories. Button shortfall={exact-stock:G29}. The selected tile needs a separate quote.");
    }

    // The no-tile overload of ArmyActionHelper.FillCreateCampFailures returns
    // a minimum over adjacent territories. Its amount cannot certify this tile.
    // The direct branch charges units only to a nomadic army past era zero.
    internal static string Explain(bool nomadic,decimal? balance,FormationButton? button,int frame,int? siteFrame,
        bool oneCampFailure,bool oneMinimumFailure)
    {
        if(!oneCampFailure || button?.Name!="CreateCamp" || button.Ready!=false || !oneMinimumFailure ||
            frame<0 || siteFrame!=frame)return "";
        var details=new List<string>();
        if(button.InfluenceExact is decimal price && balance is decimal stock && price>0 && price>stock &&
            (button.Influence==null || button.Influence==(float)price))
        {
            details.Add(FormattableString.Invariant($"general minimum Influence={price:G29} over adjacent territories"));
            details.Add(FormattableString.Invariant($"minimum shortfall={price-stock:G29}"));
            details.Add("This tile can cost more.");
        }
        else details.Add("The general minimum amount was not verified.");
        if(!nomadic)details.Add("This is a non-nomadic army. The nomadic camp unit cost does not apply to it.");
        return string.Join(" ",details);
    }
}
