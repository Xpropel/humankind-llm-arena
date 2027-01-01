using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static (string? Error,string? BridgeAction) TranslateDevelopDepositCommand(
        Dictionary<string,string> args,EmpireCompleteHumanView view,Dictionary<string,string> p,int worldW)
    {
        if (!TryResolveCoordTileStatic(args,view,worldW,out var tile,out var error))
            return (error ?? "ERROR [MissingCoordinates] Choose the revealed deposit at x,y.",null);
        switch (args.GetValueOrDefault("op")?.Trim().ToLowerInvariant())
        {
            case "invest":
                if (args.ContainsKey("currency") || args.ContainsKey("cityId") || args.ContainsKey("item"))
                    return ("ERROR [InvestmentParameters] Only a location is used for Power Investor.",null);
                return PopulateDepositInvestmentParams(view,tile,p)
                    ? (null,"invest_resource_deposit")
                    : (InvestmentPanel.Unavailable(view,tile),null);
            case "buyout":
                string? currency=args.GetValueOrDefault("currency");
                if (currency is not ("Influence" or "Money" or "Population"))
                    return ("ERROR [BuyoutMode] Choose the currency shown on the site.",null);
                return DirectPurchase(view,p,args.GetValueOrDefault("cityId"),args.GetValueOrDefault("item"),tile,currency,true);
            default:return ("ERROR [DepositOperation] Select invest or buyout.",null);
        }
    }

    private static bool PurchaseSite(EmpireCompleteHumanView view,ulong city,int tile)
    {
        var cells=view.Map.ExploredHexTiles.Where(h=>h.TileIndex==tile).Take(2).ToArray();
        if (tile<0 || view.Meta.WorldWidth<=0 || cells.Length!=1 || !PlayerViewBoundary.ExploredSite(cells[0]) ||
            cells[0].Column!=tile%view.Meta.WorldWidth || cells[0].Row!=tile/view.Meta.WorldWidth)return false;
        var owners=view.Map.ExploredTerritories.Where(t=>t.TerritoryIndex==cells[0].TerritoryIndex).Take(2).ToArray();
        return owners.Length==1 && owners[0].OwnerEmpireIndex==view.Meta.EmpireIndex && owners[0].SettlementGuid==city;
    }

    private static (string? Error,string? BridgeAction) DirectPurchase(EmpireCompleteHumanView view,
        Dictionary<string,string> p,string? selected,string? item,int? tile,string currency,bool deposit)
    {
        if (!ulong.TryParse(selected,NumberStyles.None,CultureInfo.InvariantCulture,out var id) || id==0 ||
            view.Settlements.FindAll(c=>c.SettlementGuid==id) is not { Count:1 } own)
            return ("ERROR [InvalidSettlement] Choose an exact own settlement ID.",null);
        var city=own[0];
        if (tile<0 || string.IsNullOrWhiteSpace(item) || (deposit && !tile.HasValue))
            return ("ERROR [PurchaseSite] Select an exact item ID. Deposits require x and y.",null);
        if (tile.HasValue && view.Map.HexTilesIncluded && !PurchaseSite(view,id,tile.Value))
            return ("ERROR [PurchaseSite] Choose an explored hex currently controlled by this settlement.",null);
        var rows=city.DepositDevelopmentOptions?.FindAll(t=>t.TileIndex==tile && t.ExtractorDefinitionName==item);
        if (rows is { Count:1 })
        {
            string review=OutpostPurchase.Review(view.Meta.EmpireIndex,view.Meta.Turn,id,rows[0],currency);
            if (review=="")return ("ERROR [DepositIdentity] Refresh the deposit list.",null);
            p["review"]=review;
        }
        else if (!deposit && rows is not {Count:>1} && city.AvailableConstructions is {} menu &&
            !menu.Any(a=>a.DefinitionName==item))
        {
            string statusNote = city.Status == "BeingSettled"
                ? " Settlement status is BeingSettled (outpost creation in progress has no buyable direct-purchase catalog; wait until Camp creation completes)."
                : string.Empty;
            return ($"ERROR [PurchaseSelection] cityId={id}. No exact match observed in the current direct purchase catalog.{statusNote} "+
                $"view_panel(tab=\"cities\",targetId=\"{id}:catalog\").",null);
        }
        else if (deposit || rows is { Count:>1 } || city.AvailableConstructions?.Count(a=>a.DefinitionName==item)!=1 ||
            city.AvailableConstructions.Single(a=>a.DefinitionName==item).IsPositionable!=tile.HasValue)
            return ("ERROR [PurchaseSelection] Check the exact item and site in your settlement panel.",null);
        p["settlementGuid"]=id.ToString(CultureInfo.InvariantCulture);
        p["constructibleName"]=item;
        if(tile.HasValue)p["tileIndex"]=tile.Value.ToString(CultureInfo.InvariantCulture);
        p["currency"]=currency;
        return (null,"buyout_available_construction");
    }
}
