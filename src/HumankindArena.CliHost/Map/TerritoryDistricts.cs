using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

// An unavailable catalog entry is not proof that placement failed. Show only
// what the owner can verify about completed districts and reserved locations.
internal static class TerritoryDistricts
{
    internal static string Read(EmpireCompleteHumanView v,SettlementCompleteState city,string item)
    {
        if(v?.Meta is not {EmpireIndex:>=0,Turn:>0,SandboxFrame:>=0,WorldWidth:>0,WorldHeight:>0} m ||
            m.WorldSeed.HasValue || string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,20) || v.UnavailableSections is not {Count:0} ||
            city is not {Status:"City",IsAbleToProduce:true,SettlementGuid:>0,MainTerritoryIndex:>=0} ||
            v.Settlements?.Where(s=>s?.SettlementGuid==city.SettlementGuid).Take(2).ToArray() is not [var owned] ||
            !ReferenceEquals(city,owned) || item is not {Length:>0 and <=128} ||
            item.Any(c=>!char.IsAsciiLetterOrDigit(c) && c!='_') ||
            city.AvailableConstructions==null || city.AvailableConstructions.Any(x=>x==null ||
                string.Equals(x.DefinitionName,item,StringComparison.OrdinalIgnoreCase)) ||
            city.Districts==null || city.ConstructionQueue==null || city.Districts.Any(d=>d==null) ||
            city.ConstructionQueue.Any(q=>q==null) ||
            v.Map is not {HexTilesIncluded:true,ExploredHexTiles:not null,ExploredTerritories:not null} ||
            city.AttachedTerritoryIndices is not {Count:>0 and <=128} areas ||
            areas.Any(t=>t<0) || areas.Distinct().Count()!=areas.Count || !areas.Contains(city.MainTerritoryIndex))return "";
        var links=v.Map.ExploredTerritories.Where(t=>t!=null && (areas.Contains(t.TerritoryIndex) ||
            t.SettlementGuid==city.SettlementGuid)).ToArray();
        if(links.Length!=areas.Count || !links.Select(t=>t.TerritoryIndex).Order().SequenceEqual(areas.Order()) ||
            links.Any(t=>t.OwnerEmpireIndex!=m.EmpireIndex || t.SettlementGuid!=city.SettlementGuid ||
                t.SettlementCenterTileIndex!=city.TileIndex || t.SettlementStatus!=city.Status))return "";

        HexTileCompleteState? Visible(int tile,int x,int y)
        {
            if(x<0 || y<0 || x>=m.WorldWidth || y>=m.WorldHeight || tile!=x+(long)y*m.WorldWidth ||
                v.Map.ExploredHexTiles.Where(h=>h?.TileIndex==tile).Take(2).ToArray() is not [var hex] ||
                hex.VisibilityState!="LiveVisible" || hex.Column!=x || hex.Row!=y || !areas.Contains(hex.TerritoryIndex))return null;
            return hex;
        }

        var listed=new SortedDictionary<int,string>();
        bool Same(string? name)=>string.Equals(name,item,StringComparison.OrdinalIgnoreCase);
        foreach(var d in city.Districts.Where(d=>Same(d.DefinitionName)))
        {
            if(d.DefinitionName!=item || d.Unicity!="OnePerTerritory" || d.ConstructibleType!="ExtensionDistrict" ||
                d.DistrictGuid==0 || city.Districts.Count(x=>x.DistrictGuid==d.DistrictGuid)!=1 ||
                Visible(d.TileIndex,d.Column,d.Row) is not {} hex || hex.VisibleDistrictGuid!=d.DistrictGuid ||
                hex.DistrictName!=item || !listed.TryAdd(hex.TerritoryIndex,
                    $"territory {hex.TerritoryIndex} built at ({d.Column},{d.Row}), districtId={d.DistrictGuid}"))return "";
        }
        for(int n=0;n<city.ConstructionQueue.Count;n++)
        {
            var q=city.ConstructionQueue[n];
            if(!Same(q.DefinitionName))continue;
            if(q.DefinitionName!=item || q.Unicity!="OnePerTerritory" || q.Category!="ExtensionDistrict" ||
                q.ConstructionId==0 || q.QueueIndex!=n || q.FailureFlags!="None" ||
                city.ConstructionQueue.Count(x=>x.ConstructionId==q.ConstructionId || x.QueueIndex==q.QueueIndex ||
                    x.TargetTileIndex==q.TargetTileIndex)!=1 ||
                Visible(q.TargetTileIndex,q.TargetColumn,q.TargetRow) is not {} hex || hex.DistrictName==item ||
                !listed.TryAdd(hex.TerritoryIndex,
                    $"territory {hex.TerritoryIndex} queued at ({q.TargetColumn},{q.TargetRow}), queueIndex={n}, constructionId={q.ConstructionId}"))return "";
        }
        if(listed.Count==0)return "";
        string tail=listed.Count==areas.Count
            ? "Every linked territory has a built or queued entry. A queued entry is still pending."
            : "Other territories have no matching entry in this list. This does not confirm a valid location.";
        if(listed.Count==areas.Count && !city.ConstructionQueue.Any(q=>Same(q.DefinitionName)))
            tail="Every linked territory has a built entry.";
        string more=listed.Count>8?$" Showing 8 of {listed.Count} entries.":"";
        return $"\nF{m.SandboxFrame} cityId={city.SettlementGuid} {item} OnePerTerritory ({listed.Count}/{areas.Count}). "+
            string.Join(". ",listed.Values.Take(8))+". "+tail+more;
    }
}
