using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class EditableQueueToolHandler
{
    // Planning only. Compare sight on the submitted city and item without running
    // placement checks on the rest of the batch or proposing a replacement order.
    private static string FogPlacementHint(EmpireCompleteHumanView view, SettlementCompleteState city,
        AvailableConstructionDto source, List<RequestedBuildItem>? requests)
    {
        var m=view.Meta;
        var name=source.DefinitionName;
        if (m is not {EmpireIndex:>=0, EmpireGuid:>0, IsAlive:true, WorldSeed:null,
                Turn:>0, SandboxFrame:>0, SeatObservationSequence:>0} ||
            m.CapturedAtUtc==default || m.EmpireIndex>=m.NumberOfMajorEmpires ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            view.UnavailableSections is not {Count:0} || !view.Map.HexTilesIncluded ||
            city is not {Status:"City", IsAbleToProduce:true} ||
            name is not {Length:>0 and <=128} || name.Any(c=>!char.IsAsciiLetterOrDigit(c) && c!='_') ||
            !ReferenceEquals(CityPlacement.ResolveDefinition(city,name,out _),source) ||
            !source.AllowsBoroughExtension.HasValue || source.IsSharedParticipation!=false ||
            source.IsEmpireWideConstruction!=false || source.IsArtificialWonder!=false ||
            view.Map.ExploredHexTiles?.Any(h=>h==null)!=false || view.Map.ExploredTerritories?.Any(t=>t==null)!=false ||
            city.Districts?.Any(d=>d==null)!=false ||
            source.ProviderEmpireIndex!=-1 && source.ProviderEmpireIndex!=m.EmpireIndex)
            return "";

        string read=" "+PlacementRefresh(city.SettlementGuid,name)+
            " Check each site for replacements. Placement remains unconfirmed.";
        if (requests is not {Count:>0 and <=32} || requests.Any(r=>r.ItemName!=name))return read;
        int fog=0;
        var selected=new HashSet<int>();
        foreach (var row in requests)
        {
            if (row.X is not int x || row.Y is not int y)return read;
            int at=y*m.WorldWidth+x; // checked for bounds and overflow by TileIndex before planning
            if (!CurrentSite(view,city,at,out _) || !selected.Add(at))return "";
            if (view.Map.ExploredHexTiles.Any(h=>h.TileIndex==at && h.VisibilityState is "ExploredFogged" or "Detected"))fog++;
        }
        string count=selected.Count>1 && fog>0
            ? $" F{m.SandboxFrame} O{m.SeatObservationSequence} sight check only. {fog}/{selected.Count} sites lack LiveVisible." : "";
        if (source.ValidPlacementTileOrder!="EngineTerritoryOrder" || source.ValidPlacementTilesTruncated!=false ||
            source.ValidPlacementTiles is not {Count:>0} rows || rows.Count!=source.ValidPlacementTilesTotalCount ||
            rows.Any(t=>t==null) || rows.DistinctBy(t=>t.TileIndex).Count()!=rows.Count ||
            city.ObservedConstructionQueueLength!=city.ConstructionQueue.Count || source.Unicity!="Any" ||
            source.ExtractResource==true)
            return count+read;
        var skip=city.ConstructionQueue.Select(q=>q.TargetTileIndex).Concat(selected).ToHashSet();
        skip.UnionWith(city.Districts.Where(d=>d.DistrictType=="Extension" || d.DefinitionName==name).Select(d=>d.TileIndex));
        var sample=rows.Where(t=>!skip.Contains(t.TileIndex) && string.IsNullOrEmpty(t.OverbuiltDistrictDefinitionName) &&
            CurrentSite(view,city,t.TileIndex,out int area) && t.TerritoryIndex==area &&
            t.Column==t.TileIndex%m.WorldWidth && t.Row==t.TileIndex/m.WorldWidth &&
            view.Map.ExploredHexTiles.Any(h=>h.TileIndex==t.TileIndex && h.VisibilityState=="LiveVisible"))
            .Take(6).Select(t=>$"({t.Column},{t.Row})[Terr#{t.TerritoryIndex}]").ToArray();
        return count+read+(sample.Length==0?"":" Other LiveVisible menu examples, unverified. "+string.Join(", ",sample)+".");
    }
}
