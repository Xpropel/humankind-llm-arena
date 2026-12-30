using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

// A deposit's nominal count, its built district, and the empire's current
// resource accounts are separate player observations. This is display-only.
internal static class InactiveExtraction
{
    internal static string? Map(EmpireCompleteHumanView view,ResourceDepositDto deposit)
    {
        if(deposit is not {HasExtractor:true,ExtractorStateKnown:true} || view.Settlements==null ||
            view.Settlements.Where(c=>c?.Districts?.Any(z=>z?.TileIndex==deposit.TileIndex &&
                z.Status=="Inactive" && z.ExtractResource==true)==true).Take(2).ToArray() is not [var city] ||
            city.DepositDevelopmentOptions?.Where(d=>d?.TileIndex==deposit.TileIndex).Take(2).ToArray() is not [var option])
            return null;
        return Label(view,city,option,deposit);
    }

    internal static string? Label(EmpireCompleteHumanView? v,SettlementCompleteState city,DepositDevelopmentOptionDto d,
        ResourceDepositDto? selected=null)
    {
        if(v?.Meta is not {Turn:>0,SeatObservationSequence:>0,EmpireIndex:>=0,SandboxFrame:>=0,WorldSeed:null,IsAlive:true} m ||
            m.BridgeVersion!="0.6.20" || m.CapturedAtUtc==default || m.EmpireGuid==0 || v.UnavailableSections is not {Count:0} ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) || city is not {Status:"City",SettlementGuid:>0} ||
            d is not {AlreadyExtracted:true,ExtractionUnlocked:true,DepositIndex:>=0,TerritoryIndex:>=0,TileIndex:>=0} ||
            m.WorldWidth<=0 || m.WorldHeight<=0 || d.Column<0 || d.Row<0 || d.Column>=m.WorldWidth || d.Row>=m.WorldHeight ||
            d.TileIndex!=(long)m.WorldWidth*d.Row+d.Column || d.TerritoryIndex!=city.MainTerritoryIndex &&
                city.AttachedTerritoryIndices?.Contains(d.TerritoryIndex)!=true ||
            v.Settlements==null || v.Settlements.Any(c=>c==null) ||
            v.Settlements.Where(c=>c.SettlementGuid==city.SettlementGuid).Take(2).ToArray() is not [var item] ||
            !ReferenceEquals(item,city) || city.Districts is not {} roster ||
            roster.Where(z=>z==null || z.TileIndex==d.TileIndex).Take(2).ToArray() is not
                [{Status:"Inactive",InactiveFlags:"CityBesieged" or "BeingRansacked",DistrictGuid:>0,ExtractResource:true} built] ||
            (built.InactiveFlags=="CityBesieged" ? city.CityFlags!="Besieged" : city.CityFlags!="None") ||
            built.Column!=d.Column || built.Row!=d.Row || built.DefinitionName!=d.ExtractorDefinitionName ||
            roster.Count(x=>x.DistrictGuid==built.DistrictGuid)!=1 ||
            v.Settlements.Any(c=>c!=city && (c.Districts==null || c.Districts.Any(x=>x==null || x.DistrictGuid==built.DistrictGuid || x.TileIndex==d.TileIndex))) ||
            city.DepositDevelopmentOptions?.Where(x=>x==null || x.TileIndex==d.TileIndex || x.DepositIndex==d.DepositIndex)
                .Take(2).ToArray() is not [var found] || !ReferenceEquals(d,found) ||
            v.Map is not {HexTilesIncluded:true,ExploredHexTiles:{} cells,ExploredTerritories:{} regions} ||
            cells.Where(h=>h?.TileIndex==d.TileIndex || h?.VisibleDistrictGuid==built.DistrictGuid).Take(2).ToArray() is not
                [{VisibilityState:"LiveVisible"} here] || here.TileIndex!=d.TileIndex || here.VisibleDistrictGuid!=built.DistrictGuid ||
            here.Column!=d.Column || here.Row!=d.Row || here.TerritoryIndex!=d.TerritoryIndex || here.DistrictName!=built.DefinitionName ||
            here.ResourceDepositIndex!=d.DepositIndex || here.ResourceDepositName!=d.ResourceName ||
            regions.Where(t=>t?.TerritoryIndex==d.TerritoryIndex).Take(2).ToArray() is not [var region] ||
            region.OwnerEmpireIndex!=m.EmpireIndex || region.SettlementGuid!=city.SettlementGuid ||
            region.ExploredResourceDeposits?.Where(x=>x==null || x.TileIndex==d.TileIndex || x.DepositIndex==d.DepositIndex)
                .Take(2).ToArray() is not [{ExtractorStateKnown:true,HasExtractor:true} deposit] ||
            (built.InactiveFlags=="CityBesieged"
                ? deposit.DepositState!="None" || deposit.IsRansacked==true
                : deposit.DepositState!="BeingRansacked" || deposit.IsRansacked!=true ||
                  d.IsStrategic!=false || deposit.IsStrategic || region.SettlementCenterTileIndex!=city.TileIndex ||
                  built.DistrictType!="Extension" || built.DefinitionName!="Extension_Base_Luxury") ||
            selected!=null && !ReferenceEquals(selected,deposit) ||
            deposit.OwnerEmpireIndex!=m.EmpireIndex || deposit.TileIndex!=d.TileIndex || deposit.Column!=d.Column ||
            deposit.Row!=d.Row || deposit.DepositIndex!=d.DepositIndex || deposit.TerritoryIndex!=d.TerritoryIndex ||
            deposit.ResourceName!=d.ResourceName || !Safe(d.ResourceName) || !Safe(d.NormalizedResourceId) ||
            v.Economy?.Resources?.Where(r=>r==null || r.Name==d.NormalizedResourceId || r.MapResourceName==d.ResourceName)
                .Take(2).ToArray() is not [{IsDiscovered:true,HasAppeared:true} balance] ||
            balance.Name!=d.NormalizedResourceId || balance.MapResourceName!=d.ResourceName ||
            built.InactiveFlags=="BeingRansacked" && (balance.IsStrategic || balance.IsExtractionUnlocked!=true ||
                !d.NormalizedResourceId.StartsWith("Luxury",StringComparison.Ordinal)))return null;
        string prompt=FormattableString.Invariant($"Built district {built.DistrictGuid} inactive ({built.InactiveFlags}).");
        if(balance.ProducedAccessCount is decimal own && own>=0 && own<=int.MaxValue &&
            balance.TotalAccessCountExact is decimal total && total>=0 && total<=int.MaxValue &&
            (float)total==balance.TotalAccessCount)
            prompt+=FormattableString.Invariant($" Empire {balance.Name} produced {own:G29}, total access {total:G29}.");
        if(deposit.ProvidedAccessCount is >=0 and <=100000)
            prompt+=FormattableString.Invariant($" Deposit value {deposit.ProvidedAccessCount} is not a current output reading.");
        return prompt;
    }
    static bool Safe(string? value)=>value is {Length:>0 and <96} && value.All(c=>char.IsAsciiLetterOrDigit(c) || c=='_');
}
