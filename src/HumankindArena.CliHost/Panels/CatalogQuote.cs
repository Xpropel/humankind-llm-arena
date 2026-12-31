using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.CliHost;

// A cost can still be populated for a forbidden currency, e.g. national projects.
// The amount that can actually be paid comes from the refreshed queue entry.
public static class CatalogQuote
{
    private static bool Flag(AvailableConstructionDto row,string flag) =>
        CatalogBuyoutInputs.HasFailureFlag(row,flag);

    public static bool BuyoutOnly(AvailableConstructionDto row) => Flag(row,"CanOnlyBeBoughtOut");
    private static bool Denied(AvailableConstructionDto row,string currency) =>
        CatalogBuyoutInputs.IsCurrencyDenied(row,currency);

    // SettlementCursorSnapshot.Synchronize gates the three actions separately.
    // Keep partial readings unknown. A missing unlock is different from a denied one.
    public static bool? Currency(AvailableConstructionDto row,string currency) =>
        CatalogBuyoutRules.EvaluateChannelEligible(row,currency);

    // The menu quotes the total on the selected card. The direct order adds
    // a new participation. An existing queue head has its own purchase button.
    internal static string ProjectPopulationQuote(EmpireCompleteHumanView view,SettlementCompleteState city,
        AvailableConstructionDto row)
    {
        if(view?.Meta==null || view.Meta.WorldSeed.HasValue || view.UnavailableSections?.Count!=0 ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) ||
            city.Status!="City" || city.SettlementGuid==0 ||
            view.Settlements?.Count(s=>s?.SettlementGuid==city.SettlementGuid)!=1 ||
            row.IsSharedParticipation!=true || row.IsPositionable!=false || !row.IsAvailable ||
            row.FailureFlags!="None" || row.FullFailureFlags!="None" ||
            string.IsNullOrWhiteSpace(row.DefinitionName) ||
            city.AvailableConstructions?.Count(c=>c?.DefinitionName==row.DefinitionName)!=1 ||
            TryGetDirectQuote(row,"Population") is not {FromUiTotal:true} price)return "";
        var parents=view.WondersAndProjects?.EmpireWideConstructions?.Where(p=>p!=null && p.IsAllocated &&
            p.EmpireIndex==view.Meta.EmpireIndex && p.VisibleSiteOnly==false &&
            p.ParticipationDefinitionName==row.DefinitionName).Take(2).ToArray();
        if(parents is not [{Status:"InConstruction",ParticipantsObserved:true,ParticipatingSettlementGuids:{} members}] ||
            members.Contains(0UL) || members.Contains(city.SettlementGuid) || members.Distinct().Count()!=members.Count)return "";
        string budget=price.EngineAffordable switch
        {
            true=>"catalog affordable · city_buyout with this item, available=true and mode=pop",
            false=>"catalog unaffordable",
            _=>"catalog affordability unknown"
        };
        return FormattableString.Invariant($" | Direct population quote {price.TotalAmount:G29} · {budget}");
    }

    public static bool MoneyAllowed(AvailableConstructionDto row) =>
        Currency(row,"Money")==true && BuyoutLedger.ValidPrice(row.BuyoutWithMoneyCost);

    public static bool CanPay(EconomyAndResourcesState economy,AvailableConstructionDto row)
    {
        if (economy==null || row.CanAffordMoneyBuyout==false ||
            !BalanceReading.Consistent(economy.MoneyStock,economy.MoneyStockExact,
                economy.MoneyStockRaw,economy.FixedPointScale))return false;
        if (row.UiBuyoutPrices!=null || row.BuyoutInputs!=null)
        {
            if (TryGetDirectQuote(row,"Money") is not { } quote)return false;
            return quote.TotalAmount==0m ? quote.EngineAffordable==true :
                BalanceReading.Money(economy)>=quote.TotalAmount;
        }
        // Historical component-only recordings still require a measured instant charge.
        if (!MoneyAllowed(row) || !BuyoutLedger.ValidPrice(row.MoneyInstantCost))return false;
        return BalanceReading.Money(economy)>=BalanceReading.Value(row.BuyoutWithMoneyCost!.Value,row.BuyoutMoneyExact)+BalanceReading.Value(row.MoneyInstantCost!.Value,row.MoneyInstantExact);
    }

    private static string UiAmount(decimal? value) => value is >=0 ? value.Value.ToString("0.###") : "?";

    public static string Money(AvailableConstructionDto row)
    {
        if (Currency(row,"Money")!=true)return "unavailable";
        if (row.UiBuyoutPrices is {} ui)return UiAmount(ui.TotalBuyoutWithMoneyCost);
        if (row.BuyoutInputs!=null)return "?";
        return MoneyAllowed(row)?BalanceReading.Value(row.BuyoutWithMoneyCost!.Value,row.BuyoutMoneyExact).ToString("0.###"):"unavailable";
    }

    public static string Influence(AvailableConstructionDto row,bool full)
    {
        if (Currency(row,"Influence")!=true)return "";
        if (row.UiBuyoutPrices is {} ui)
            return $"InfTotal=`{UiAmount(ui.TotalBuyoutWithInfluenceCost)}`(InfBuyout)"+
                (full ? row.CanAffordInfluenceBuyout switch { true=>" · funds confirmed",false=>" · unaffordable",_=>" · payment unconfirmed" } : "");
        if (!BuyoutLedger.ValidPrice(row.InfluenceTotalCost))return "";
        decimal? total = ConstructionDuration.ObservedAmount(row.InfluenceTotalExact, row.InfluenceTotalCost);
        if (total == null) return "";
        string extra="";
        if (full)
        {
            var start = ConstructionDuration.ObservedAmount(row.InfluenceInstantExact, row.InfluenceInstantCost);
            var buyout = ConstructionDuration.ObservedAmount(row.InfluenceBuyoutExact, row.InfluenceBuyoutCost);
            if (start > 0m && buyout != null && total - start == buyout)
                extra=$" (start {start:0.###} + buyout {buyout:0.###})";
            extra+=row.CanAffordInfluenceBuyout switch { true=>" · funds confirmed",false=>" · unaffordable",_=>" · payment unconfirmed" };
        }
        return $"InfTotal=`{total:0.###}`(InfBuyout)"+extra;
    }

    // ResourcePrerequisiteTooltipBrick compares pooled access to the card.
    // ConstructibleHelper checks supremacy against own production instead.
    // Keep the two readings separate even if the displayed minimum is identical.
    internal static string Supremacy(EmpireCompleteHumanView view,string parent,string map,string key)
    {
        if (string.IsNullOrWhiteSpace(parent) || string.IsNullOrWhiteSpace(map) || string.IsNullOrWhiteSpace(key) ||
            view?.Economy?.Resources==null || view.UnavailableSections?.Contains("Domain3.Economy")!=false)return "";
        var matches=view.Economy.Resources.Where(x=>x is {IsStrategic:false,IsDiscovered:true,HaveGodAccess:false} &&
            ResourceLedger.Visible(view,x) && x.WondrousDefinitionName==parent).Take(2).ToArray();
        if(matches is not [var owner] || owner.MapResourceName!=map || owner.Name!=key)return "";
        string required=ResourceLedger.NativeRequirement(view,owner) is int count ? $", required={count}" : "";
        return " · Supremacy produced="+ResourceLedger.Text(owner.ProducedAccessCount)+required+
            ", met="+(owner.HasResourceSupremacy?.ToString()??"unknown");
    }

    // Only for system-supplied catalog labels. Player names have their own literal and alias rules.
    // Use an observed definition's English title, never a reverse lookup by an ambiguous translated name.
    internal static string? SystemTitle(string? localized, string? key, bool resource = false)
    {
        static bool NeedsTranslation(string value) => OfficialEnglishLocalization.ContainsCjk(value) ||
            value.Any(c => char.IsSurrogate(c) || char.IsLetter(c) && c > '\u024F' && c is not (>= '\u1E00' and <= '\u1EFF'));
        if (string.IsNullOrWhiteSpace(localized) || localized.Any(char.IsControl)) return null;
        if (!NeedsTranslation(localized)) return localized;
        if (string.IsNullOrWhiteSpace(key) || key.Any(char.IsControl)) return null;
        string? title = resource
            ? OfficialEnglishLocalization.TryResolveExactEnKey($"%{key}Title", $"%Resource_{key}Title")
            : OfficialEnglishLocalization.TryResolveExactEnKey($"%{key}Title", $"%Constructible{key}Title", $"%Constructible_{key}Title");
        return string.IsNullOrWhiteSpace(title) || title.Any(char.IsControl) || NeedsTranslation(title) ? null : title;
    }

    internal static string DepositTitle(DepositDevelopmentOptionDto row) =>
        SystemTitle(row.LocalizedResourceName, string.IsNullOrWhiteSpace(row.NormalizedResourceId)
            ? row.ResourceName : row.NormalizedResourceId, resource: true)?.Trim() ??
        (string.IsNullOrWhiteSpace(row.ResourceName) ? "UnknownResource" : row.ResourceName.Trim());

    public static string Access(EmpireCompleteHumanView view,AvailableConstructionDto row,bool full=false)
    {
        if (row.RequiredResources is not {Count:>0})return "";
        var text=new List<string>();
        foreach(var req in row.RequiredResources)
        {
            var r=ConstructionResources.Match(view.Economy.Resources,req);
            if(r==null)continue;
            string name=SystemTitle(r.LocalizedName,r.Name,resource:true)??r.Name;
            string val(float? x)=>x is float n && n>=0 && float.IsFinite(n)?n.ToString("R"):"?";
            decimal? access=ResourceLedger.Access(r);
            string have=access.HasValue ? ResourceLedger.Text(access) : "?";
            string minimum=val(req.MinimalLevelAccess),best=val(req.OptimalLevelAccess);
            string separate=Supremacy(view,row.DefinitionName,r.MapResourceName,r.Name);
            if(full)
            {
                // Preserve the original comparison. Subtract the amounts shown
                // on this card to avoid subtracting two rounded binary values.
                string gap=separate.Length==0 && access is decimal own && req.MinimalLevelAccess>r.TotalAccessCount &&
                    ConstructionDuration.ObservedAmount(null,req.MinimalLevelAccess) is decimal threshold && threshold>own
                    ?$" · short {ResourceLedger.Text(threshold-own)}":"";
                text.Add($"{name} ({r.Name}) · access {have}, min {minimum}, optimal {best}{gap}{separate}");
            }
            else text.Add($"{name} {have}/{minimum}/{best}{separate}");
        }
        return text.Count==0?"":(full?"Prerequisites · ":"Req (have/min/optimal) ")+string.Join(", ",text);
    }

    public static string Preview(EmpireCompleteHumanView view,AvailableConstructionDto row)
    {
        var parts=new List<string>();
        string access=Access(view,row,true);
        if(access!="")parts.Add(access);
        if(row.MoneyInstantCost>0 && BuyoutLedger.ValidPrice(row.MoneyInstantCost))
            parts.Add($"Money on start {ConstructionDuration.ObservedAmount(row.MoneyInstantExact, row.MoneyInstantCost):0.###}");
        if (BuyoutOnly(row))parts.Add("Buyout only");
        if (row.BuyoutInputs!=null)
        {
            string Display(string currency)=>Currency(row,currency) switch {true=>"eligible",false=>"blocked",_=>"unknown"};
            parts.Add($"Catalog eligibility · Money {Display("Money")}, Influence {Display("Influence")}, Population {Display("Population")}"+
                " (currency only, check funds and site separately)");
            if (row.BuyoutInputs.DefinitionAllowsBuyout==false)
                parts.Add("CanBeBoughtOut=false blocks Money and Influence. Population has a separate rule.");
        }
        if (row.UiBuyoutPrices is {} ui)
        {
            // Each action pays its displayed total plus the other two currency charges.
            void Payment(string currency,decimal? money,decimal? influence,decimal? population)
            {
                if (Currency(row,currency)!=true)return;
                string budget=CatalogFunding.Read(view,row,currency);
                parts.Add($"{currency} buyout preview · Money {UiAmount(money)}, Influence {UiAmount(influence)}, Population {UiAmount(population)}"+
                    (budget.Length>0?" · "+budget:""));
            }
            Payment("Money",ui.TotalBuyoutWithMoneyCost,ui.InfluenceInstantCost,ui.PopulationInstantCost);
            Payment("Influence",ui.MoneyCost,ui.TotalBuyoutWithInfluenceCost,ui.PopulationInstantCost);
            Payment("Population",ui.MoneyCost,ui.InfluenceInstantCost,ui.TotalBuyoutWithPopulationCost);
        }
        else
        {
            if (Currency(row,"Population")==true)
                parts.Add(row.BuyoutPopulationExact is >=0 ? $"Population quote {row.BuyoutPopulationExact}" :
                    "Population buyout type allowed · check the queued price and policy");
            string influence=Influence(row,true);
            if(influence!="")parts.Add(influence);
            if (MoneyAllowed(row) || (row.IsPositionable==true && row.IsAvailable && Currency(row,"Money")!=false))
                parts.Add("Catalog money buyout "+Money(row));
        }
        if (!row.IsAvailable && parts.Count>0)parts.Add("Catalog only · check live restrictions before purchase");
        if(row.AdditionalExploitationTiles>0)parts.Add($"Additional exploitation tiles {row.AdditionalExploitationTiles}");
        return parts.Count==0?"":"- "+string.Join(" | ",parts);
    }

    public readonly record struct DirectCurrencyQuote(
        string Currency,
        decimal TotalAmount,
        decimal? StartAmount,
        decimal? BuyoutComponent,
        decimal? CompletionComponent,
        bool FromUiTotal,
        bool? EngineAffordable);

    public static bool IsCurrencyDenied(AvailableConstructionDto row, string currency) => Denied(row, currency);

    public static decimal? StartMoney(AvailableConstructionDto row) =>
        ConstructionDuration.ObservedAmount(row.MoneyInstantExact, row.MoneyInstantCost);

    public static decimal? StartInfluence(AvailableConstructionDto row) =>
        row.UiBuyoutPrices?.InfluenceInstantCost is >= 0m ? row.UiBuyoutPrices.InfluenceInstantCost :
        ConstructionDuration.ObservedAmount(row.InfluenceInstantExact, row.InfluenceInstantCost);

    public static decimal? StartPopulation(AvailableConstructionDto row) =>
        row.UiBuyoutPrices?.PopulationInstantCost is >= 0m ? row.UiBuyoutPrices.PopulationInstantCost :
        ConstructionDuration.ObservedAmount(row.PopulationInstantExact, row.PopulationInstantCost);

    /// <summary>
    /// Reads a live direct-buyout price quote for one currency strictly from native
    /// <see cref="AvailableConstructionDto"/> fields (<c>UiBuyoutPrices</c>, exact/legacy buyout &amp;
    /// instant costs, and <c>BuyoutInputs</c>/<c>FailureFlags</c> legality). Never synthesizes costs
    /// or promotes an unknown (<c>null</c>) UI total to zero.
    /// </summary>
    public static DirectCurrencyQuote? TryGetDirectQuote(AvailableConstructionDto? row, string currency)
    {
        if (row == null || Currency(row, currency) != true)
            return null;
        // Current menus use the native UI total. A missing UI record cannot
        // certify a total equal to just the buyout component.
        if (row.BuyoutInputs!=null && row.UiBuyoutPrices==null)return null;

        if (currency == "Money")
        {
            decimal? comp = row.MoneyCompletionExact is >= 0m ? row.MoneyCompletionExact : null;
            if (row.UiBuyoutPrices is { } ui)
            {
                if (ui.TotalBuyoutWithMoneyCost is not >= 0m) return null;
                return new DirectCurrencyQuote(
                    "Money",
                    ui.TotalBuyoutWithMoneyCost.Value,
                    StartMoney(row),
                    null,
                    comp,
                    FromUiTotal: true,
                    row.CanAffordMoneyBuyout);
            }
            decimal? buyout = ConstructionDuration.ObservedAmount(row.BuyoutMoneyExact, row.BuyoutWithMoneyCost);
            if (!buyout.HasValue) return null;
            decimal? start = ConstructionDuration.ObservedAmount(row.MoneyInstantExact, row.MoneyInstantCost);
            decimal total = buyout.Value + (start is > 0m ? start.Value : 0m);
            return new DirectCurrencyQuote("Money", total, start, buyout, comp, FromUiTotal: false, row.CanAffordMoneyBuyout);
        }

        if (currency == "Influence")
        {
            if (row.UiBuyoutPrices is { } ui)
            {
                if (ui.TotalBuyoutWithInfluenceCost is not >= 0m) return null;
                return new DirectCurrencyQuote(
                    "Influence",
                    ui.TotalBuyoutWithInfluenceCost.Value,
                    ui.InfluenceInstantCost is >= 0m ? ui.InfluenceInstantCost : null,
                    null,
                    null,
                    FromUiTotal: true,
                    row.CanAffordInfluenceBuyout);
            }
            decimal? start = ConstructionDuration.ObservedAmount(row.InfluenceInstantExact, row.InfluenceInstantCost);
            decimal? buyout = ConstructionDuration.ObservedAmount(row.InfluenceBuyoutExact, row.InfluenceBuyoutCost)
                ?? ConstructionDuration.ObservedAmount(row.BuyoutInfluenceExact, row.BuyoutWithInfluenceCost);
            decimal? total = ConstructionDuration.ObservedAmount(row.InfluenceTotalExact, row.InfluenceTotalCost);
            if (total.HasValue)
                return new DirectCurrencyQuote("Influence", total.Value, start, buyout, null, FromUiTotal: false, row.CanAffordInfluenceBuyout);
            if (buyout.HasValue)
                return new DirectCurrencyQuote("Influence", buyout.Value + (start is > 0m ? start.Value : 0m), start, buyout, null, FromUiTotal: false, row.CanAffordInfluenceBuyout);
            return null;
        }

        if (currency == "Population")
        {
            if (row.UiBuyoutPrices is { } ui)
            {
                if (ui.TotalBuyoutWithPopulationCost is not >= 0m) return null;
                return new DirectCurrencyQuote(
                    "Population",
                    ui.TotalBuyoutWithPopulationCost.Value,
                    ui.PopulationInstantCost is >= 0m ? ui.PopulationInstantCost : null,
                    null,
                    null,
                    FromUiTotal: true,
                    row.CanAffordPopulationBuyout);
            }
            decimal? buyout = row.BuyoutPopulationExact is >= 0m ? row.BuyoutPopulationExact : null;
            if (!buyout.HasValue) return null;
            decimal? start = ConstructionDuration.ObservedAmount(row.PopulationInstantExact, row.PopulationInstantCost);
            decimal total = buyout.Value + (start is > 0m ? start.Value : 0m);
            return new DirectCurrencyQuote("Population", total, start, buyout, null, FromUiTotal: false, row.CanAffordPopulationBuyout);
        }

        return null;
    }
}
