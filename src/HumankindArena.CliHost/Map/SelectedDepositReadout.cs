using System.Globalization;
using System.Text;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.CliHost;

public static partial class LiveMapDatabase
{
    // map_hex(x,y) uses the refreshed frame for the whole read group. Do not attach
    // the initial camp's quote to a city which now controls the same deposit.
    private static void AppendSelectedDeposit(StringBuilder sb,EmpireCompleteHumanView v,HexTileCompleteState h)
    {
        var m=v.Meta;
        if (!ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,20) || m.EmpireIndex<0 || m.Turn<0 ||
            m.WorldSeed.HasValue || m.SandboxFrame<0 || string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            v.UnavailableSections?.Count!=0 || !v.Map.HexTilesIncluded ||
            h.VisibilityState is not ("LiveVisible" or "ExploredFogged" or "Detected") ||
            h.ResourceDepositIndex<0 || v.Map.ExploredHexTiles.Count(t=>t?.TileIndex==h.TileIndex)!=1 ||
            InvestorGuard.Deposit(v,h.TileIndex) is not { HasExtractor:false } seen ||
            seen.DepositIndex!=h.ResourceDepositIndex || seen.ResourceName!=h.ResourceDepositName ||
            seen.Column!=h.Column || seen.Row!=h.Row || seen.OwnerEmpireIndex!=m.EmpireIndex ||
            seen.TerritoryIndex!=h.TerritoryIndex || h.TerritoryIndex<0 ||
            v.Map.ExploredTerritories.Where(t=>t?.TerritoryIndex==h.TerritoryIndex).Take(2).ToArray() is not [var t] ||
            t.OwnerEmpireIndex!=m.EmpireIndex || t.SettlementGuid==0 ||
            v.Settlements.Where(c=>c?.SettlementGuid==t.SettlementGuid).Take(2).ToArray() is not [var city] ||
            city.MainTerritoryIndex!=h.TerritoryIndex && city.AttachedTerritoryIndices?.Contains(h.TerritoryIndex)!=true ||
            city.DepositDevelopmentOptions?.Where(r=>r?.TileIndex==h.TileIndex).Take(2).ToArray() is not [var d] ||
            d.DepositIndex!=seen.DepositIndex || d.ResourceName!=seen.ResourceName || d.TerritoryIndex!=h.TerritoryIndex ||
            d.Column!=h.Column || d.Row!=h.Row || d.AlreadyExtracted!=false ||
            string.IsNullOrWhiteSpace(d.ExtractorDefinitionName) || string.IsNullOrWhiteSpace(city.Status))return;

        string Number(decimal? n)=>n?.ToString("G29",CultureInfo.InvariantCulture)??"?";
        string Mark(bool? x)=>x?.ToString()??"?";
        var e=v.Economy;
        var money=BalanceReading.Consistent(e.MoneyStock,e.MoneyStockExact,e.MoneyStockRaw,e.FixedPointScale)
            ? BalanceReading.Money(e):null;
        var influence=BalanceReading.Consistent(e.InfluenceStock,e.InfluenceStockExact,e.InfluenceStockRaw,e.FixedPointScale)
            ? BalanceReading.Influence(e):null;

        sb.AppendLine($"### Controlled deposit ({d.Column},{d.Row}) T{m.Turn} F{m.SandboxFrame} {city.Status} "+
            $"cityId={city.SettlementGuid} item={d.ExtractorDefinitionName}");
        sb.AppendLine($"- Treasury={Number(money)} InfluenceStock={Number(influence)} "+
            $"Population={Number(CityReadings.Population(city))}. Placement={Mark(d.IsPlacementValid)}.");
        // The validators precede the price join. An ambiguous catalog does not void an
        // observed verdict, and cannot certify any one provider's cost.
        var menu=city.AvailableConstructions?.Where(x=>x?.DefinitionName==d.ExtractorDefinitionName).Take(2).ToArray();
        var item=d.CatalogMatchCount==1 && d.SimulationCatalogMatchCount==1 &&
            menu is [{IsPositionable:true,ProviderEmpireIndex:-1}] ? menu[0] : null;
        bool matched=item!=null;
        string Menu(string currency) => item?.BuyoutInputs?.SettlementStatus==city.Status &&
            CatalogQuote.TryGetDirectQuote(item,currency) is {FromUiTotal:true} price
                ? $" CatalogTotal={Number(price.TotalAmount)} CatalogAffordable={Mark(price.EngineAffordable)}" : "";
        string Price(decimal? n)=>matched?Number(n):"?";
        string Affordable(bool? check)=>matched?Mark(check):"?";
        string Component(float? value)=>matched && value is >=0 && float.IsFinite(value.Value)
            ? value.Value.ToString("R",CultureInfo.InvariantCulture):"?";
        string ChannelNote(string currency)
        {
            if (item==null || CatalogBuyoutRules.EvaluateChannelEligible(item,currency)!=false)return "";
            // Only attribute the denial to the empire option if all other
            // observed channel gates are open on this exact menu and site.
            if (currency=="Influence" && city.Status is ("City" or "Relocating") &&
                !OccupationReading.Captured(city) && item.BuyoutInputs is
                {Captured:false,BuyConstructionWithInfluence:false,DefinitionAllowsBuyout:true,
                 MoneyOnly:false,BuyoutWithInfluence:true,InfluenceActionEnabledByScenario:true} b &&
                b.SettlementStatus==city.Status && (b.InfluenceActionRequiresUnlock==false ||
                    b.InfluenceActionRequiresUnlock==true && b.InfluenceActionUnlockVisible==true) &&
                d.PurchaseChecks is {Captured:false,InfluenceChannel:false} site &&
                site.SettlementStatus==city.Status &&
                !CatalogBuyoutInputs.IsCurrencyDenied(item,currency) && !CatalogBuyoutInputs.IsSharedParticipation(item) &&
                v.Settlements.All(c=>c?.AvailableConstructions?.All(row=>
                    row!=null && row.BuyoutInputs?.BuyConstructionWithInfluence!=true)==true))
                return " [blocked: your empire has city Influence buyout disabled. More Influence alone cannot enable it.]";
            string why=city.Status is "Camp" or "BeingSettled" or "Evolving"
                ? $"Status={city.Status}"
                : item.BuyoutInputs?.Captured==true ? "Captured" : "ChannelDenied";
            return $" [blocked: channel denied ({why})]";
        }
        var permission=DepositPermission.Read(city,d);
        bool? Site(bool? observed,bool? legacy)=>d.PurchaseChecks!=null?observed:legacy;
        sb.AppendLine($"- Money check={Mark(Site(d.PurchaseChecks?.MoneyOrder,d.CanBuyWithMoney))} affordable={Affordable(d.CanAffordMoney)} "+
            $"SiteTotal={Price(d.MoneyTotalExact)}{Menu("Money")}{ChannelNote("Money")} allowed={Mark(permission.Money)}");
        sb.AppendLine($"- Influence check={Mark(Site(d.PurchaseChecks?.InfluenceOrder,d.CanBuyWithInfluence))} affordable={Affordable(d.CanAffordInfluence)} "+
            $"SiteTotal={Price(d.InfluenceTotalExact)}{Menu("Influence")}{ChannelNote("Influence")} allowed={Mark(permission.Influence)}");
        sb.AppendLine($"- Population check={Mark(Site(d.PurchaseChecks?.PopulationOrder,d.CanBuyWithPopulation))} affordable={Affordable(d.CanAffordPopulation)} "+
            $"SiteBuyout={Component(d.PopulationCost)}{Menu("Population")}{ChannelNote("Population")} allowed={Mark(permission.Population)}");
        sb.AppendLine($"- Instant components Money={Component(d.MoneyInstantCost)} MoneyAffordable={Affordable(d.CanAffordMoneyInstant)} "+
            $"Influence={Component(d.InfluenceInstantCost)} Population={Component(d.PopulationInstantCost)}.");
        sb.AppendLine("- Check is the site validation. Use allowed for the combined site and settlement rules. Figures are independent readings. A quote alone does not confirm purchase.");
    }
}
