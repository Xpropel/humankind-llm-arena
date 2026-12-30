using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

internal static class DepositRecovery
{
    public static string FromQueue(EmpireCompleteHumanView v, SettlementCompleteState city,
        Dictionary<string,string> args)
    {
        if (args.GetValueOrDefault("op") is not ("add" or "top") || args.ContainsKey("items") ||
            !int.TryParse(args.GetValueOrDefault("x"),NumberStyles.None,CultureInfo.InvariantCulture,out int x) ||
            !int.TryParse(args.GetValueOrDefault("y"),NumberStyles.None,CultureInfo.InvariantCulture,out int y) ||
            city.DepositDevelopmentOptions?.Where(d=>d!=null && d.Column==x && d.Row==y &&
                d.ExtractorDefinitionName==args.GetValueOrDefault("item")).Take(2).ToArray() is not [var site])return "";
        return ForTile(v,city,site);
    }

    public static string ForTile(EmpireCompleteHumanView v,SettlementCompleteState city,DepositDevelopmentOptionDto d)
    {
        if (!ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,20) || v.Meta.EmpireIndex<0 ||
            v.Meta.WorldSeed.HasValue || v.UnavailableSections?.Count!=0 || v.Map?.HexTilesIncluded!=true ||
            v.Map.ExploredHexTiles==null || v.Map.ExploredTerritories==null ||
            city.Status is not ("Camp" or "BeingSettled" or "Evolving") ||
            d.AlreadyExtracted!=false || d.IsPlacementValid!=true || d.ExtractionUnlocked!=true ||
            d.CatalogMatchCount!=1 || d.SimulationCatalogMatchCount!=1 ||
            d.ExtractorDefinitionName is not {Length:>0 and <=160} item || item.Any(c=>!char.IsAsciiLetterOrDigit(c) && c!='_') ||
            city.AvailableConstructions?.Where(r=>r?.DefinitionName==item).Take(2).ToArray() is not [var menu] ||
            menu.IsPositionable!=true || menu.BuyoutInputs?.SettlementStatus!=city.Status ||
            CatalogBuyoutInputs.EvaluateCurrency(menu,"Influence")!=true ||
            !DepositPermission.Read(city,d).Usable(d,"Influence",true) ||
            d.InfluenceTotalExact is not decimal quote || quote<0 || d.MoneyInstantCost!=0 ||
            d.PopulationInstantCost!=0 || v.Economy?.InfluenceStockExact is not decimal balance || balance<quote ||
            !BalanceReading.Consistent(v.Economy.InfluenceStock,balance,v.Economy.InfluenceStockRaw,v.Economy.FixedPointScale) ||
            ActionAvailabilityEvaluator.DepositChoices(v,city,d).Take(2).ToArray() is not [var choice])return "";
        return FormattableString.Invariant($" F{v.Meta.SandboxFrame} {city.Status} has no city production queue. This site allows Influence, cost={quote:G29}, stock={balance:G29}. Available action: {choice}.");
    }
}
