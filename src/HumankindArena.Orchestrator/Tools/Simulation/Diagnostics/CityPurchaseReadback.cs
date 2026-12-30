using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static string PurchaseNumber(decimal? amount) =>
        amount?.ToString("G29",CultureInfo.InvariantCulture) ?? "unknown";

    private static bool? DepositPermit(DepositDevelopmentOptionDto d,string currency) => currency switch
    {
        "Money"=>d.CanBuyWithMoney, "Influence"=>d.CanBuyWithInfluence, "Population"=>d.CanBuyWithPopulation, _=>null
    };

    private static string DepositCurrencyReadout(EmpireCompleteHumanView v,DepositDevelopmentOptionDto d,
        ulong city,string? currency)
    {
        if (currency is not ("Money" or "Influence" or "Population"))return "";
        string Mark(bool? value)=>value?.ToString() ?? "unknown";
        bool? current=v.Settlements?.Where(s=>s?.SettlementGuid==city).Take(2).ToArray() is [var selected]
            ? DepositPermission.Read(selected,d).Currency(currency) : null;
        string details=currency switch
        {
            "Money"=>$"MoneyTotal={PurchaseNumber(d.MoneyTotalExact)} Treasury={PurchaseNumber(v.Economy.MoneyStockExact)} "+
                $"MoneyAffordable={Mark(d.CanAffordMoney)} InfluenceInstant={PurchaseNumber(CityReadings.Value(null,d.InfluenceInstantCost))}",
            "Influence"=>$"InfluenceTotal={PurchaseNumber(d.InfluenceTotalExact)} Stock={PurchaseNumber(v.Economy.InfluenceStockExact)} "+
                $"InfluenceAffordable={Mark(d.CanAffordInfluence)} MoneyInstant={PurchaseNumber(CityReadings.Value(null,d.MoneyInstantCost))} "+
                $"MoneyInstantAffordable={Mark(d.CanAffordMoneyInstant)}",
            _=>$"PopulationBuyout={PurchaseNumber(CityReadings.Value(null,d.PopulationCost))} "+
                $"PopulationInstant={PurchaseNumber(CityReadings.Value(null,d.PopulationInstantCost))} "+
                $"PopulationAffordable={Mark(d.CanAffordPopulation)}"
        };
        string inspect=ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,20) &&
            v.Map.HexTilesIncluded && PurchaseSite(v,city,d.TileIndex) &&
            d.Column==d.TileIndex%v.Meta.WorldWidth && d.Row==d.TileIndex/v.Meta.WorldWidth
            ? $" Inspect map_hex(x={d.Column},y={d.Row})." : "";
        return $"F{v.Meta.SandboxFrame} cityId={city} tile={d.TileIndex} {d.ExtractorDefinitionName} "+
            $"CanBuyWith{currency}={Mark(current)} {details}."+inspect;
    }

    private static string QueuePurchaseQuote(EmpireCompleteHumanView v,QueuedConstructionDto item,ulong city,string currency)
    {
        if (!ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,19) || item.Presentation is not {} ui)return "";
        if (currency=="Population" && ui.PopulationButtonVisible!=true)return "";
        string detail=currency switch
        {
            "Money"=>$"MoneyAllowed={ui.MoneyAllowed} MoneyAffordable={ui.MoneyAffordable} "+
                $"Price={PurchaseNumber(BuyoutLedger.MoneyAmount(item))} Treasury={PurchaseNumber(v.Economy.MoneyStockExact)}",
            "Influence"=>$"InfluenceAllowed={ui.InfluenceAllowed} InfluenceAffordable={ui.InfluenceAffordable} "+
                $"Price={PurchaseNumber(BuyoutLedger.InfluenceAmount(item))} Stock={PurchaseNumber(v.Economy.InfluenceStockExact)}",
            "Population"=>$"PopulationAllowed={ui.PopulationAllowed} PopulationAffordable={ui.PopulationAffordable} "+
                $"Price={PurchaseNumber(BuyoutLedger.PopulationAmount(item))}",
            _=>""
        };
        return detail.Length==0 ? "" :
            $" F{v.Meta.SandboxFrame} cityId={city} [{item.QueueIndex}] {item.DefinitionName}{BuyoutLedger.PurchaseStatus(item)} {detail}.";
    }

    internal static string PurchaseReadback(GameActionCommandDto command,GameActionResultDto result,
        EmpireCompleteHumanView before,EmpireCompleteHumanView? next,bool failed)
    {
        if (!ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,19) ||
            command.ActionType is not ("buyout_construction" or "buyout_available_construction") ||
            result.ActionId!=command.ActionId || result.ActionType!=command.ActionType || result.Succeeded ||
            result.IsTimeout || string.IsNullOrWhiteSpace(result.PostOrderResponse))return "";
        var args=command.Parameters;
        string? currency=args.GetValueOrDefault("currency");
        if (currency is not ("Money" or "Influence" or "Population"))return "";
        bool direct=command.ActionType=="buyout_available_construction";
        string order=direct ? (currency=="Population" ? "OrderBuyoutAvailableConstructionWithPopulation" : "OrderBuyoutAvailableConstruction") :
            (currency=="Population" ? "OrderBuyoutConstructionWithPopulationAt" : "OrderBuyoutConstructionAt");
        if (result.OrderType!=order || !ulong.TryParse(args.GetValueOrDefault("settlementGuid"),
                NumberStyles.None,CultureInfo.InvariantCulture,out var id) || id==0)return "";
        string stamp="";
        if (result.ValidationStatus=="Rechecked" && result.ValidationFrame is int frame && frame>=before.Meta.SandboxFrame &&
            result.ValidationReadings?.Where(r=>r.Source=="DepartmentOfIndustry.Validate"+order)
                .Take(2).ToArray() is [{Accepted:bool accepted}])
            stamp=$" Separate {currency} check at F{frame} returned {accepted}. It does not identify the original rejection cause.";
        if (direct && !failed && next!=null && SameFramePurchase(command,result,before,next,id,currency) is {} same)
            return same;
        if (failed || next==null || !PlayerViewBoundary.SameFrameScope(before,next) ||
            string.IsNullOrWhiteSpace(next.Meta.GameId) || string.IsNullOrWhiteSpace(next.Meta.LoadId) ||
            next.Meta.BridgeVersion!=before.Meta.BridgeVersion || next.Meta.SandboxFrame<=before.Meta.SandboxFrame ||
            next.UnavailableSections?.Count!=0 || next.Settlements.FindAll(c=>c.SettlementGuid==id) is not {Count:1} own)
            return stamp+" No verified new quote. Refresh this city before selecting another purchase.";
        if (direct)
        {
            if (!args.ContainsKey("review"))
                return stamp+CatalogPurchaseReadback(command,before,next,id,currency);
            if (OutpostPurchase.Match(before,args,out _) is not {} selected ||
                !PurchaseSite(before,id,selected.TileIndex) || !PurchaseSite(next,id,selected.TileIndex) ||
                own[0].DepositDevelopmentOptions?.Where(d=>d.TileIndex==selected.TileIndex).Take(2).ToArray() is not [var latest] ||
                latest.DepositIndex!=selected.DepositIndex || latest.ExtractorDefinitionName!=selected.ExtractorDefinitionName ||
                latest.TerritoryIndex!=selected.TerritoryIndex || latest.ResourceName!=selected.ResourceName)return stamp;
            return stamp+" Later observation "+DepositCurrencyReadout(next,latest,id,currency);
        }
        if (args.GetValueOrDefault("constructionIndex")!="0" ||
            !ulong.TryParse(args.GetValueOrDefault("constructionId"),NumberStyles.None,CultureInfo.InvariantCulture,out var key) ||
            key==0 || before.Settlements.FindAll(c=>c.SettlementGuid==id) is not {Count:1} prior)return stamp;
        QueuedConstructionDto? Head(SettlementCompleteState city) =>
            city.ConstructionQueue is [{QueueIndex:0} q,..] && q.ConstructionId==key &&
            city.ConstructionQueue.Count(x=>x.QueueIndex==0 || x.ConstructionId==key)==1 ? q : null;
        var old=Head(prior[0]);var current=Head(own[0]);
        if (old==null || current==null || old.DefinitionName!=current.DefinitionName ||
            old.TargetTileIndex!=current.TargetTileIndex || current.Presentation==null)
            return stamp+" Recheck the current queue head before selecting another purchase.";
        return stamp+" Later observation"+QueuePurchaseQuote(next,current,id,currency);
    }
}
