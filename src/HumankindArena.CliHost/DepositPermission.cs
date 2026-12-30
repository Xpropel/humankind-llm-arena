using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

// A site validator can pass even when the settlement's human buyout button
// is hidden. Keep site, channel and affordability separate in old and new views.
public readonly record struct DepositPermission(bool? Money, bool? Influence, bool? Population)
{
    public bool? Currency(string name) => name switch
    {
        "Money"=>Money,"Influence"=>Influence,"Population"=>Population,_=>null
    };

    public static DepositPermission Read(SettlementCompleteState? city,DepositDevelopmentOptionDto d)
    {
        if (d==null) return default;
        if (d.AlreadyExtracted==true) return new(false,false,false);
        var checks=d.PurchaseChecks;
        bool? money=d.CanBuyWithMoney, influence=d.CanBuyWithInfluence, population=d.CanBuyWithPopulation;
        if (checks!=null)
        {
            money &= checks.MoneyOrder & checks.MoneyChannel;
            influence &= checks.InfluenceOrder & checks.InfluenceChannel;
            population &= checks.PopulationOrder & checks.PopulationChannel;
            if (checks.Captured==true) money=population=false;
        }
        if (city==null) return new(money,influence,population);
        bool captured=OccupationReading.Captured(city);
        if (captured || city.Status is "BeingSettled" or "Camp" or "Evolving")
            money=population=false;
        var rows=city.AvailableConstructions?.Where(r=>r!=null &&
            r.DefinitionName==d.ExtractorDefinitionName).Take(2).ToArray();
        if (rows is {Length:>1} || d.CatalogMatchCount>1 || d.SimulationCatalogMatchCount>1 ||
            checks?.SettlementStatus is {Length:>0} status && status!=city.Status)
            return new(money & (bool?)null,influence & (bool?)null,population & (bool?)null);
        if (rows is [var entry])
        {
            var ui=entry.BuyoutInputs;
            if (ui?.SettlementStatus is {Length:>0} observed && observed!=city.Status)
                return new(money & (bool?)null,influence & (bool?)null,population & (bool?)null);
            bool? WithMenu(bool? check,string currency)
            {
                var channel=CatalogBuyoutInputs.EvaluateCurrency(entry,currency);
                // A missing pre-channel menu in a historical view has no power to grant
                // a site check. Preserve its recorded verdict unless there is a denial.
                if (ui==null || checks!=null && channel==null) return channel==false ? false : check;
                return check & channel;
            }
            money=WithMenu(money,"Money");
            influence=WithMenu(influence,"Influence");
            population=WithMenu(population,"Population");
        }
        return new(money,influence,population);
    }

    public bool Usable(DepositDevelopmentOptionDto site,string currency,bool requireFunds=false)
    {
        if (Currency(currency)!=true || site.IsPlacementValid==false || site.ExtractionUnlocked==false ||
            site.AlreadyExtracted==true) return false;
        bool? funds=currency switch
        {
            "Money"=>site.CanAffordMoney,
            "Influence"=>site.CanAffordMoneyInstant==false ? false : site.CanAffordInfluence,
            "Population"=>site.CanAffordPopulation,
            _=>null
        };
        return requireFunds ? funds==true : funds!=false;
    }

    public bool Any(DepositDevelopmentOptionDto site) =>
        Usable(site,"Money") || Usable(site,"Influence") || Usable(site,"Population");
}
