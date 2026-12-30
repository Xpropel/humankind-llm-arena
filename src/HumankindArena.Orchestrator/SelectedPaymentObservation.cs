using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

internal static partial class CityOrderObservation
{
    // Private operator receipt. Keep the selected menu total and the same tile's native
    // figures separate, even on a denial. Do not export the review, pool slot, other
    // providers or unrelated sites. A returned observation never borrows the input price.
    private static object? SelectedPayment(EmpireCompleteHumanView v,EmpireCompleteHumanView input,
        SettlementCompleteState city,Dictionary<string,string> args,int? tile,string? name)
    {
        var currency=args.GetValueOrDefault("currency");
        if (currency is not ("Money" or "Influence" or "Population") || string.IsNullOrWhiteSpace(name) ||
            !PlayerViewBoundary.SameFrameScope(input,v) || v.Meta.WorldSeed.HasValue || input.Meta.WorldSeed.HasValue ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,20) ||
            v.Meta.BridgeVersion!=input.Meta.BridgeVersion || v.UnavailableSections?.Count!=0 ||
            input.UnavailableSections?.Count!=0 || input.Meta.SandboxFrame<0 || v.Meta.SandboxFrame<input.Meta.SandboxFrame ||
            string.IsNullOrWhiteSpace(v.Meta.GameId) || string.IsNullOrWhiteSpace(v.Meta.LoadId) ||
            One(input.Settlements,s=>s.SettlementGuid==city.SettlementGuid) is not {} original ||
            string.IsNullOrWhiteSpace(city.Status) || original.Status!=city.Status ||
            One(original.AvailableConstructions,a=>a.DefinitionName==name) is not {} previous ||
            One(city.AvailableConstructions,a=>a.DefinitionName==name) is not {} item ||
            previous.ProviderEmpireIndex!=item.ProviderEmpireIndex ||
            item.ProviderEmpireIndex!= -1 && item.ProviderEmpireIndex!=v.Meta.EmpireIndex ||
            item.Category!=previous.Category || item.IsPositionable!=tile.HasValue ||
            previous.IsPositionable!=item.IsPositionable || tile.HasValue!=args.ContainsKey("tileIndex"))return null;
        object? site=null,deposit=null;
        if(tile is int pos)
        {
            if(original.AttachedTerritoryIndices==null || city.AttachedTerritoryIndices==null ||
                !EditableQueueToolHandler.CurrentSite(input,original,pos,out int before) ||
                !EditableQueueToolHandler.CurrentSite(v,city,pos,out int area) || area!=before ||
                One(v.Map.ExploredHexTiles,h=>h.TileIndex==pos) is not {} hex)return null;
            site=new {hex.TileIndex,hex.TerritoryIndex,hex.Column,hex.Row,hex.VisibilityState};
            if(args.ContainsKey("review"))
            {
                if(OutpostPurchase.Match(input,args,out ulong id) is not {} prior || id!=city.SettlementGuid ||
                    prior.TileIndex!=pos || prior.TerritoryIndex!=area ||
                    One(city.DepositDevelopmentOptions,d=>d.TileIndex==pos) is not {} row ||
                    prior.DepositIndex!=row.DepositIndex || row.TerritoryIndex!=area || row.ExtractorDefinitionName!=name ||
                    row.ResourceName!=prior.ResourceName || prior.Column!=hex.Column || prior.Row!=hex.Row ||
                    row.Column!=hex.Column || row.Row!=hex.Row ||
                    !ObservedSelection(input,prior) || !ObservedSelection(v,row))return null;
                deposit=new {row.CatalogMatchCount,row.SimulationCatalogMatchCount,row.IsPlacementValid,
                    row.IsAvailable,row.AlreadyExtracted,row.PlacementFailureFlags,
                    Check=DepositPermission.Read(city,row).Currency(currency),
                    row.PurchaseChecks,
                    Affordable=currency=="Money"?row.CanAffordMoney:currency=="Influence"?row.CanAffordInfluence:row.CanAffordPopulation,
                    MoneyTotalExact=currency=="Money"?row.MoneyTotalExact:null,
                    InfluenceTotalExact=currency=="Influence"?row.InfluenceTotalExact:null,
                    PopulationBuyout=currency=="Population"?row.PopulationCost:null,
                    row.MoneyInstantCost,row.CanAffordMoneyInstant,row.InfluenceInstantCost,row.PopulationInstantCost};
            }
            else if(original.DepositDevelopmentOptions?.Any(d=>d?.TileIndex==pos && d.ExtractorDefinitionName==name)!=false)
                return null;
        }
        else if(args.ContainsKey("review"))return null;

        var ui=item.UiBuyoutPrices;
        var controls=item.BuyoutInputs;
        return new {Frame=v.Meta.SandboxFrame,Currency=currency,Site=site,
            Menu=new {item.DefinitionName,item.ProviderEmpireIndex,item.IsPositionable,item.Category,item.FullFailureFlags,
                CurrencyEnabled=CatalogQuote.Currency(item,currency),
                BuyoutInputs=controls==null?null:new {controls.SettlementStatus,controls.Captured,controls.MoneyOnly,
                    controls.InfluenceOnly,controls.DefinitionAllowsBuyout,controls.DefinitionAllowsPopulation,
                    controls.BuyoutWithMoney,controls.BuyoutWithInfluence,controls.BuyoutWithPopulation,
                    controls.BuyConstructionWithInfluence},
                UiTotal=currency=="Money"?ui?.TotalBuyoutWithMoneyCost:currency=="Influence"?
                    ui?.TotalBuyoutWithInfluenceCost:ui?.TotalBuyoutWithPopulationCost,
                Affordable=currency=="Money"?item.CanAffordMoneyBuyout:currency=="Influence"?
                    item.CanAffordInfluenceBuyout:item.CanAffordPopulationBuyout,
                MoneyCost=ui?.MoneyCost,InfluenceInstantCost=ui?.InfluenceInstantCost,PopulationInstantCost=ui?.PopulationInstantCost},
            Deposit=deposit};

        static bool ObservedSelection(EmpireCompleteHumanView state,DepositDevelopmentOptionDto d) =>
            InvestorGuard.Deposit(state,d.TileIndex) is {} seen && seen.OwnerEmpireIndex==state.Meta.EmpireIndex &&
            seen.DepositIndex==d.DepositIndex && seen.ResourceName==d.ResourceName &&
            seen.TerritoryIndex==d.TerritoryIndex && seen.HasExtractor==d.AlreadyExtracted &&
            One(state.Map.ExploredHexTiles,t=>t.TileIndex==d.TileIndex) is {} h &&
            h.ResourceDepositIndex==d.DepositIndex && h.ResourceDepositName==d.ResourceName;
    }
}
