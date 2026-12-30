using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static class DiplomacyNumbers
{
    // The exact amount is the price. A legacy Single is for old recordings only.
    public static decimal? Read(decimal? exact,float? approximate,bool signed=false)
    {
        if (exact.HasValue)return signed || exact>=0 ? exact : null;
        if (approximate is not float value || !float.IsFinite(value) || (!signed && value<0))return null;
        return decimal.TryParse(value.ToString("R",CultureInfo.InvariantCulture),NumberStyles.Float,
            CultureInfo.InvariantCulture,out decimal parsed) && (parsed!=0 || value==0) ? parsed : null;
    }

    public static string Amount(decimal? exact,float? approximate,bool signed=false) =>
        Read(exact,approximate,signed)?.ToString("G29",CultureInfo.InvariantCulture) ?? "unknown";

    public static string Signed(decimal? n) => n?.ToString("+0.0###########################;-0.0###########################;0.0",
        CultureInfo.InvariantCulture) ?? "unknown";

    public static decimal? Science(EmpireCompleteHumanView v) => Read(v.Economy.ResearchNetExact,v.Economy.ResearchNet,true);
    public static decimal? Money(EmpireCompleteHumanView v) => Read(v.Economy.MoneyNetExact,v.Economy.MoneyNet,true);
    public static decimal? Influence(EmpireCompleteHumanView v) => Read(v.Economy.InfluenceNetExact,v.Economy.InfluenceNet,true);

    public static decimal? Patronage(MinorFactionRelationDto row) => Read(row.MyPatronageStockExact,row.MyPatronageStock,true);
    public static string Share(MinorFactionRelationDto row)
    {
        decimal? share=Read(row.MyPatronageShareExact,row.MyPatronageShare,true);
        return share is decimal n && n>=decimal.MinValue/100m && n<=decimal.MaxValue/100m ?
            (100m*n).ToString("G29",CultureInfo.InvariantCulture)+"%" : "unknown";
    }

    public static string Support(float? value) => value is float n && float.IsFinite(n) ?
        n.ToString("R",CultureInfo.InvariantCulture) : "Unknown";

    public static string UnitPrice(TradedResourceOfferDto row) => Amount(row.MoneyCostExact,row.MoneyCost);

    public static decimal? Upkeep(decimal? exact,float? legacy) =>
        exact.HasValue ? (exact>=0?exact:null) :
            legacy is float value && EnginePanelInspector.IsSaneTradeUpkeep(value)?Read(null,value):null;

    public static string Forecast(decimal? q) =>
        q.HasValue ? (q>0?"-":"")+q.Value.ToString("G29",CultureInfo.InvariantCulture)+"/t" : "unknown";

    public static string UpkeepChange(decimal? old,decimal? now,bool legacy=false)
    {
        string Cost(decimal? n) => legacy && n==0?"-0.0":n is decimal x ?
            (-x).ToString("0.0###########################",CultureInfo.InvariantCulture) : "unknown";
        return $"{Cost(old)} -> {Cost(now)}/t";
    }

    public static decimal? Link(EmpireCompleteHumanView view,int peer)
    {
        if (view?.Diplomacy == null) return null;
        if (LiveSocietyReadout.Current(view))
        {
            if (!TradeBinding.TryGetKnownTradePartner(view, peer, out var liveTrade, out _)) return null;
            return Upkeep(liveTrade.CurrentUpkeepExact, liveTrade.CurrentUpkeep);
        }
        var trade = view.Diplomacy.MajorRelations?.Find(r => r != null && r.OtherEmpireIndex == peer)?.ExternalTrade
            ?? view.Diplomacy.KnownMinorFactions?.Find(m => m != null && m.MinorEmpireIndex == peer)?.ExternalTrade;
        if (trade == null) return null;
        return Upkeep(trade.CurrentUpkeepExact, trade.CurrentUpkeep);
    }
}
