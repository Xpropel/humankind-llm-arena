using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static class ExtractorPlacementCheck
{
    // A generic district evaluation can list an owned deposit even while
    // ConstructibleIsValid returns false for that extractor, city and tile.
    // Absence of a deposit reading is not evidence for either verdict.
    public static string? Unconfirmed(SettlementCompleteState city,string definition,int tile,int width)
    {
        if(city is not {Status:"City",SettlementGuid:>0,DepositDevelopmentOptions:{Count:>0} sites} ||
            string.IsNullOrEmpty(definition) || width<=0 || tile<0)return null;
        bool Found(DepositDevelopmentOptionDto d)=>d!=null && d.TileIndex==tile && d.ExtractorDefinitionName==definition;
        var hits=sites.Where(Found).ToArray();
        if(!hits.Any(d=>d.IsPlacementValid==false))return null;
        if(hits is not [var site] || site.SimulationCatalogMatchCount!=1 || site.CatalogMatchCount!=1 ||
            site.IsInSettlementCatalog!=true || string.IsNullOrWhiteSpace(site.ResourceName) ||
            site.Column!=tile%width || site.Row!=tile/width || site.TerritoryIndex<0 ||
            site.TerritoryIndex!=city.MainTerritoryIndex && city.AttachedTerritoryIndices?.Contains(site.TerritoryIndex)!=true)
            return "The extractor placement records disagree. No site is confirmed for this selection.";
        return "The extractor check returned IsPlacementValid=false for this site. A district candidate is not sufficient.";
    }

    internal static bool AppendNotice(System.Text.StringBuilder text,SettlementCompleteState city,AvailableConstructionDto row,int width)
    {
        string warning=Notice(city,row,width);
        if(warning.Length==0)return false;
        text.AppendLine($"  - {row.DefinitionName} | {warning}");
        return true;
    }

    public static string Notice(SettlementCompleteState city,AvailableConstructionDto item,int width)
    {
        if(item?.ValidPlacementTiles is not {Count:>0} rows || city?.DepositDevelopmentOptions is not {Count:>0})return "";
        int omitted=rows.Where(t=>t!=null && Unconfirmed(city,item.DefinitionName,t.TileIndex,width)!=null)
            .Select(t=>t.TileIndex).Distinct().Count();
        if(omitted==0)return "";
        return $"Extractor placement unconfirmed for {omitted} listed site(s). Excluded from queue choices. Refresh the city panel before retrying.";
    }
}
