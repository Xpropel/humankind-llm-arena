using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.CliHost;

// An upgrade quote applies to exactly one camp, at one instant. Accept a
// reported zero, never infer a free upgrade when a currency field is absent.
public sealed record CampUpgradeQuote(ulong Id,int Frame,decimal Price,decimal? Stock,bool Available,string Flags)
{
    private static string Number(decimal value)=>value.ToString("G29",CultureInfo.InvariantCulture);
    private static bool ZeroOrAbsent(float? shown,decimal? exact)=>
        shown is null or 0 && exact is null or 0;

    public static CampUpgradeQuote? Read(EmpireCompleteHumanView v,SettlementCompleteState camp)
    {
        if(v?.Meta is not {Turn:>0,EmpireIndex:>=0,SandboxFrame:>=0} m ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            v.UnavailableSections is not {Count:0} || !ExpansionQuote.Current(v) ||
            camp is not {Status:"Camp",SettlementGuid:>0,EvolveCityAction:{} a} ||
            v.Settlements==null || v.Settlements.Count(s=>s?.SettlementGuid==camp.SettlementGuid)!=1 ||
            !v.Settlements.Contains(camp) || a.ActionName!="EvolveToCity" || a.CurrencyType!="Influence" ||
            a.CostExact is not decimal price || price<0 || price>int.MaxValue || a.InfluenceCostExact!=price ||
            !BalanceReading.Consistent(a.Cost,price) || !BalanceReading.Consistent(a.InfluenceCost,price) ||
            !ZeroOrAbsent(a.PopulationCost,a.PopulationCostExact) || !ZeroOrAbsent(a.MoneyCost,a.MoneyCostExact) ||
            string.IsNullOrWhiteSpace(a.FailureFlags) || a.FailureFlags.Length>240 ||
            a.FailureFlags.Any(c=>!char.IsAsciiLetterOrDigit(c) && c is not ('_' or ' ' or ',')) ||
            a.IsAvailable!=(a.FailureFlags=="None") || v.Economy is not {} economy ||
            !BalanceReading.Consistent(economy.InfluenceStock,economy.InfluenceStockExact,
                economy.InfluenceStockRaw,economy.FixedPointScale))return null;
        var stock=BalanceReading.Influence(economy);
        if(stock is <int.MinValue or >int.MaxValue ||
            a.IsAvailable && price>0 && !(stock>=price) ||
            a.FailureFlags.Split(',').Any(s=>s.Trim()=="NotEnoughInfluence") && stock>=price)return null;
        return new(camp.SettlementGuid,m.SandboxFrame,price,stock,a.IsAvailable,a.FailureFlags);
    }

    public string StockAndFlags()
    {
        string balance=Stock is decimal stock?Number(stock):"unknown";
        string shortfall=Price>0 && Stock is decimal n && n<Price?$" | Short by {Number(Price-n)} Influence":"";
        return $"Stock {balance} | Available {Available} | Flags {Flags}"+shortfall;
    }

    public string Line()=>$"upgrade_outpost {Id} at F{Frame} | Cost {Number(Price)} Influence | {StockAndFlags()}";

    public const string Warning="These are separate current quotes. One upgrade can change the others, even at zero cost. Send one upgrade_outpost and check cities before the next.";
    // The currently allowed camp currency is not a promise about a new
    // city. Report only confirmed camp prices and keep the upgrade separate.
    public static string DepositExpiry(EmpireCompleteHumanView? v,SettlementCompleteState camp)
    {
        if(v?.Meta is not {WorldWidth:>0,WorldHeight:>0,WorldSeed:null,SeatObservationSequence:>0,IsAlive:true} m ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,20) || Read(v,camp) is not {Available:true} quote ||
            camp.DepositDevelopmentOptions is not {Count:>0} rows || rows.Any(d=>d==null) ||
            v.Map is not {HexTilesIncluded:true,ExploredHexTiles:{} cells,ExploredTerritories:{} lands} ||
            lands.Where(x=>x?.TerritoryIndex==camp.MainTerritoryIndex).Take(2).ToArray() is not [var owned] ||
            owned.OwnerEmpireIndex!=m.EmpireIndex || owned.SettlementGuid!=camp.SettlementGuid ||
            OccupationReading.Captured(camp))return "";
        var options=new List<string>();
        foreach(var d in rows){
            if(d is not {AlreadyExtracted:false,ExtractionUnlocked:true,IsAvailable:true,IsInSettlementCatalog:true,
                IsPlacementValid:true,DepositIndex:>=0,Column:>=0,Row:>=0,TileIndex:>=0,TerritoryIndex:>=0,
                CanBuyWithInfluence:true,CanAffordInfluence:true,CatalogMatchCount:1,SimulationCatalogMatchCount:1,
                PurchaseChecks:{SettlementStatus:"Camp",Captured:false,InfluenceOrder:true,InfluenceChannel:true},
                InfluenceTotalExact:decimal price,InfluenceTotalCost:float display} ||
                d.Column>=m.WorldWidth || d.Row>=m.WorldHeight || d.TileIndex!=(long)d.Row*m.WorldWidth+d.Column ||
                d.TerritoryIndex!=camp.MainTerritoryIndex || !float.IsFinite(display) || display!=(float)price ||
                price<0 || price>=int.MaxValue || quote.Stock is not decimal stock || stock<price ||
                d.NormalizedResourceId is not {Length:>0 and <=100} id || id.Any(c=>!char.IsAsciiLetterOrDigit(c) && c!='_') ||
                string.IsNullOrWhiteSpace(d.ResourceName) || string.IsNullOrWhiteSpace(d.ExtractorDefinitionName) ||
                rows.Count(o=>o.DepositIndex==d.DepositIndex || o.TileIndex==d.TileIndex)!=1 ||
                DepositPermission.Read(camp,d).Influence!=true ||
                cells.Where(h=>h?.TileIndex==d.TileIndex).Take(2).ToArray() is not [{VisibilityState:"LiveVisible"} cell] ||
                cell.TerritoryIndex!=d.TerritoryIndex || cell.Column!=d.Column || cell.Row!=d.Row ||
                cell.ResourceDepositName!=d.ResourceName || cell.ResourceDepositIndex!=d.DepositIndex)continue;
            options.Add($"{id} ({d.Column},{d.Row}) {Number(price)}");
        }
        if(options.Count==0)return "";
        return $" Before upgrading camp {quote.Id} at F{quote.Frame}, compare current Influence offers: "+
            string.Join(", ",options.Take(4))+(options.Count>4?$" and {options.Count-4} more":"")+
            ". Separate quotes. Upgrading expires them and can remove the Influence option. Recheck city prices after any purchase.";
    }

    public static string Advice(EmpireCompleteHumanView v,SettlementCompleteState camp)=>
        SharedPriceAdvice(v,camp)+DepositExpiry(v,camp);

    private static string SharedPriceAdvice(EmpireCompleteHumanView v,SettlementCompleteState camp)
    {
        if(Read(v,camp) is not {Available:true} current)return "";
        var others=v.Settlements.Where(s=>s!=null && s.SettlementGuid!=camp.SettlementGuid)
            .Select(s=>Read(v,s)).Where(q=>q is {Available:true}).ToArray();
        if(others.Length==0)return "";
        var counts=v.Economy.CityCounts;
        bool initial=current.Price==0 && others.Any(q=>q!.Price==0) && CityControlVisibility.Bound(v) &&
            counts is {CityCount:0,CityInConstructionCount:0} && counts.Turn==v.Meta.Turn &&
            counts.ViewerEmpireIndex==v.Meta.EmpireIndex && counts.SandboxFrame==v.Meta.SandboxFrame &&
            counts.SettlementCount==v.Settlements.Count && v.Settlements.All(s=>s?.Status is "Camp" or "BeingSettled");
        return initial?" These zero prices reflect the same state with no cities built or in construction. "+Warning:" "+Warning;
    }

    public static string MenuAdvice(EmpireCompleteHumanView v)
    {
        foreach(var s in v.Settlements){
            var note=SharedPriceAdvice(v,s);
            if(note.Length>0)return note.TrimStart();
        }
        return "";
    }

    public static string Declined(EmpireCompleteHumanView v,SettlementCompleteState camp)
    {
        string reason=Read(v,camp)?.Line()??
            $"Camp {camp.SettlementGuid} has no verified current upgrade quote. Check its status and costs in cities.";
        return "ERROR [OutpostNotReadyToUpgrade]: "+reason+". No order sent. Recheck the camp before trying again.";
    }

    public static string? Change(CampUpgradeQuote a,CampUpgradeQuote b)
    {
        if(a.Id!=b.Id || a.Frame>=b.Frame || a.Price==b.Price && a.Available==b.Available && a.Flags==b.Flags)return null;
        return $"Other camp {b.Id} upgrade quote F{a.Frame} -> F{b.Frame} | "+
            $"Cost {Number(a.Price)} -> {Number(b.Price)} Influence | {b.StockAndFlags()}";
    }
}
