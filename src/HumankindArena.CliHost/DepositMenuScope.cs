using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class ActionAvailabilityEvaluator
{
    // Recomputed on each fresh view. This filters direct purchases only. Merchant
    // investment and ordinary city production are independent operations.
    public static bool? DirectDepositAvailable(EmpireCompleteHumanView? view,SettlementCompleteState? city)
    {
        if (view==null || city==null || view.UnavailableSections?.Count!=0 ||
            !SupportsBridgeVersion(view,0,6,20) || city.SettlementGuid==0 ||
            city.DepositDevelopmentOptions==null || city.DepositDevelopmentOptions.Any(d=>d==null) ||
            view.Settlements?.Count(s=>s?.SettlementGuid==city.SettlementGuid)!=1)return null;
        bool incomplete=false;
        foreach(var row in city.DepositDevelopmentOptions)
        {
            if(row.AlreadyExtracted==true)continue;
            if(row.TileIndex<0 || row.DepositIndex<0 || string.IsNullOrWhiteSpace(row.ExtractorDefinitionName))continue;
            if(row.PurchaseChecks==null){incomplete=true;continue;}
            if(!DepositPermission.Read(city,row).Any(row))continue;
            if(view.Map?.HexTilesIncluded!=true || view.Map.ExploredHexTiles==null ||
                view.Map.ExploredTerritories==null){incomplete=true;continue;}
            if(DepositChoices(view,city,row).Any(c=>c.StartsWith("develop_deposit(",StringComparison.Ordinal)))return true;
        }
        return incomplete?null:false;
    }

    internal static string DepositPromptHeading(EmpireCompleteHumanView? view,SettlementCompleteState city)
    {
        const string legacy="- **Deposit Development** (develop_deposit op=buyout or invest) ";
        if(view==null || city.DepositDevelopmentOptions is not {Count:>0} rows ||
            !rows.Any(d=>d?.PurchaseChecks!=null) || DirectDepositAvailable(view,city) is not bool buy)return legacy;
        string location=$"- **Deposit Development** cityId={city.SettlementGuid} ({city.Status})";
        string direct=buy ? "develop_deposit op=buyout only for a READY site with a permitted currency" :
            "No direct buyout confirmed here";
        return $"{location} | {direct} | ";
    }
}
