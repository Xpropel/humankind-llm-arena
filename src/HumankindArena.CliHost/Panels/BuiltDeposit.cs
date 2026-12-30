using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

// An already exploited luxury can retain the ordinary development item
// in the deposit menu after a unique district or wonder has replaced it.
internal static class BuiltDeposit
{
    internal static string Label(EmpireCompleteHumanView? v,SettlementCompleteState city,DepositDevelopmentOptionDto d,string fallback)
    {
        if(d.AlreadyExtracted!=true || d.IsStrategic!=false || d.ExtractorDefinitionName!="Extension_Base_Luxury" ||
            v?.Meta is not {Turn:>0,SeatObservationSequence:>0,EmpireIndex:>=0,SandboxFrame:>=0,WorldSeed:null} m ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,20))return fallback;
        if(city.Districts is not {} roster || !roster.Any(k=>k?.TileIndex==d.TileIndex && k.DefinitionName!=d.ExtractorDefinitionName))
            return fallback;
        const string unknown="Built type unverified | Development entry=Extension_Base_Luxury";
        if(string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            !m.IsAlive || v.UnavailableSections is not {Count:0} || city.SettlementGuid==0 || city.Status!="City" ||
            m.WorldWidth<=0 || m.WorldHeight<=0 || d.Column<0 || d.Column>=m.WorldWidth || d.Row<0 || d.Row>=m.WorldHeight ||
            d.TileIndex!=(long)m.WorldWidth*d.Row+d.Column || d.DepositIndex<0 || d.TerritoryIndex<0 ||
            d.TerritoryIndex!=city.MainTerritoryIndex && city.AttachedTerritoryIndices?.Contains(d.TerritoryIndex)!=true ||
            v.Settlements==null || v.Settlements.Any(c=>c==null) ||
            v.Settlements.Where(c=>c.SettlementGuid==city.SettlementGuid).Take(2).ToArray() is not [var one] || !ReferenceEquals(one,city) ||
            city.DepositDevelopmentOptions?.Where(o=>o==null || o.TileIndex==d.TileIndex || o.DepositIndex==d.DepositIndex)
                .Take(2).ToArray() is not [var row] || !ReferenceEquals(d,row) ||
            roster.Where(k=>k==null || k.TileIndex==d.TileIndex).Take(2).ToArray() is not
                [{ExtractResource:true,IsWondrous:true,DistrictGuid:>0,InactiveFlags:"None"} built] ||
            built.Column!=d.Column || built.Row!=d.Row || roster.Count(k=>k.DistrictGuid==built.DistrictGuid)!=1 ||
            v.Settlements.Any(c=>c!=city && (c.Districts==null || c.Districts.Any(z=>z==null ||
                z.TileIndex==d.TileIndex || z.DistrictGuid==built.DistrictGuid))) ||
            v.Map is not {HexTilesIncluded:true,ExploredHexTiles:{} cells,ExploredTerritories:{} regions} ||
            cells.Where(h=>h?.TileIndex==d.TileIndex).Take(2).ToArray() is not [{VisibilityState:"LiveVisible"} here] ||
            here.Column!=d.Column || here.Row!=d.Row || here.TerritoryIndex!=d.TerritoryIndex ||
            here.VisibleDistrictGuid!=built.DistrictGuid || here.DistrictName!=built.DefinitionName ||
            here.ResourceDepositIndex!=d.DepositIndex || here.ResourceDepositName!=d.ResourceName ||
            regions.Where(t=>t?.TerritoryIndex==d.TerritoryIndex).Take(2).ToArray() is not [var owner] ||
            owner.OwnerEmpireIndex!=m.EmpireIndex || owner.SettlementGuid!=city.SettlementGuid ||
            !Key(d.ResourceName) || !Key(d.NormalizedResourceId) || !Key(built.DefinitionName) ||
            v.Economy?.Resources?.Where(r=>r==null || r.Name==d.NormalizedResourceId || r.MapResourceName==d.ResourceName)
                .Take(2).ToArray() is not [var balance] || balance==null ||
            balance.Name!=d.NormalizedResourceId || balance.MapResourceName!=d.ResourceName)return unknown;
        bool manufactory=built.ExtractorPoiConstraint=="Authorized" && built.ExtractorResourceName==d.NormalizedResourceId &&
            built.DefinitionName=="Extension_Wondrous_"+d.ResourceName;
        bool wonder=built.ExtractorPoiConstraint=="AnyLuxuryDeposit" && built.ExtractorResourceName=="Any" &&
            built.DefinitionName.StartsWith("Extension_ArtificialWonder_",StringComparison.Ordinal);
        if(!manufactory && !wonder)return unknown;
        return $"Built={built.DefinitionName} (districtId={built.DistrictGuid}) | Development entry={d.ExtractorDefinitionName}";
    }
    private static bool Key(string? name)=>name is {Length:>0 and <=120} && char.IsAsciiLetter(name[0]) &&
        name.All(c=>char.IsAsciiLetterOrDigit(c) || c=='_');
}