using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

// The empire-wide cursor can list sites without a separate district tooltip.
// Never infer order acceptance or a zero yield from the missing component.
internal sealed record SelectedWonderSite(
    string Game,string Load,int Seat,int Turn,int Input,long Observation,long? Sequence,DateTimeOffset Clock,
    ulong City,string Item,int X,int Y,int Tile,int Territory,int Provider,bool HolySite)
{
    internal static SelectedWonderSite? Observe(EmpireCompleteHumanView view,SettlementCompleteState city,
        AvailableConstructionDto item,int? x,int? y)
    {
        if(view?.Meta is not {EmpireIndex:>=0} viewer)return null;
        bool holy=PlayerProjectCostPanel.HolySiteCard(item,viewer.EmpireIndex);
        if(x is not int col || y is not int row || col<0 || row<0 ||
           view?.Meta is not {IsAlive:true,WorldSeed:null,Turn:>0,EmpireIndex:>=0,SandboxFrame:>=0,SeatObservationSequence:>0} m ||
           m.CapturedAtUtc==default || !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) ||
           string.IsNullOrEmpty(m.GameId) || string.IsNullOrEmpty(m.LoadId) || view.UnavailableSections is not {Count:0} ||
           col>=m.WorldWidth || row>=m.WorldHeight || city.SettlementGuid==0 ||
           item is not {IsAvailable:true,IsPositionable:true,IsEmpireWideConstruction:true} ||
           !holy && item is not {IsArtificialWonder:true,Category:"ArtificialWonder"} ||
           city.Status!="City" || city.AvailableConstructions==null || city.ConstructionQueue==null ||
           city.AvailableConstructions.Any(c=>c==null) || !city.AvailableConstructions.Contains(item) ||
           view.Settlements==null || view.Settlements.Any(c=>c==null) || !view.Settlements.Contains(city) ||
           view.WondersAndProjects?.ArtificialWonders==null || view.WondersAndProjects.ArtificialWonders.Any(w=>w==null) ||
           !PlayerViewBoundary.EmpirePlacementSelection(view,city.SettlementGuid,item.DefinitionName) ||
           view.Map is not {HexTilesIncluded:true,ExploredHexTiles:not null,ExploredTerritories:not null} map ||
           map.ExploredHexTiles.Where(h=>h!=null && h.Column==col && h.Row==row).Take(2).ToArray() is not [var tile] ||
           !PlayerViewBoundary.ExploredSite(tile) || tile.TileIndex!=(long)row*m.WorldWidth+col ||
           map.ExploredHexTiles.Count(h=>h!=null && h.TileIndex==tile.TileIndex)!=1 ||
           map.ExploredTerritories.Where(t=>t!=null && t.TerritoryIndex==tile.TerritoryIndex).Take(2).ToArray() is not [var land] ||
           land.SettlementGuid!=city.SettlementGuid || land.OwnerEmpireIndex!=m.EmpireIndex ||
           city.ConstructionQueue.Any(q=>q==null || q.TargetTileIndex==tile.TileIndex))return null;
        return new(m.GameId,m.LoadId,m.EmpireIndex,m.Turn,m.SandboxFrame,m.SeatObservationSequence.Value,
            m.ObservationSequence,m.CapturedAtUtc,city.SettlementGuid,item.DefinitionName,col,row,tile.TileIndex,
            tile.TerritoryIndex,item.ProviderEmpireIndex,holy);
    }

    internal sealed record Result(SelectedWonderSite Source,int EngineFrame,int Count)
    {
        internal string? Format(EmpireCompleteHumanView view,CityPlacement? live,int x,int y)
        {
            if(Source.X!=x || Source.Y!=y || EngineFrame<Source.Input || Count<1 ||
               live is not {SnapshotOnlyTiles:null,Selected:{} selected} ||
               view.Settlements.Where(c=>c!=null && c.SettlementGuid==Source.City).Take(2).ToArray() is not [var city] ||
               CityPlacement.ResolveDefinition(city,Source.Item,out _) is not {} item ||
               Source!=Observe(view,city,item,x,y) || !live.Current(view,city,item) ||
               live.Build is not {IsAvailable:true,IsPositionable:true,IsEmpireWideConstruction:true} ||
               live.Build.DefinitionName!=Source.Item || live.Build.ProviderEmpireIndex!=Source.Provider ||
               (Source.HolySite ? !PlayerProjectCostPanel.HolySiteCard(live.Build,Source.Seat) :
                   live.Build is not {IsArtificialWonder:true,Category:"ArtificialWonder"}) ||
               live.Build.ValidPlacementTiles is not {} tiles || tiles.Count!=Count ||
               tiles.Where(t=>t!=null && (t.TileIndex==Source.Tile || t.Column==x && t.Row==y)).Take(2).ToArray() is not [var match] ||
               !ReferenceEquals(match,selected) || selected.TileIndex!=Source.Tile || selected.Column!=x || selected.Row!=y ||
               selected.TerritoryIndex!=Source.Territory || selected.BreakdownRequestStatus!=null ||
               selected.BreakdownFailureFlags!=null || selected.HasExactEngineBreakdown || selected.BreakdownDistrictGain!=null ||
               selected.BreakdownEmpireGain!=null || selected.BreakdownSettlementGain!=null)return null;
            string kind=Source.HolySite?"Holy site":"Wonder";
            return FormattableString.Invariant($"{kind} placement ({x},{y}) | cityId={Source.City} | E{Source.Seat} T{Source.Turn} | Input F{Source.Input} | Engine F{EngineFrame} | Listed among {Count} sites for this city. No separate district tooltip returned. This preview does not confirm an order.");
        }
    }
}
