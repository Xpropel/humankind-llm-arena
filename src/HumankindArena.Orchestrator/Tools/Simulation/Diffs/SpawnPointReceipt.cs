using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // IsSelected on a pin is projected from the persistent slot. Their agreement
    // catches a torn player observation but is not an independent engine receipt.
    private static bool SpawnSlot(SpawnSlotContext data, out UnitSpawnSlotDto? slot)
    {
        slot=null;
        var city=data.City;
        if(data.Width<1 || data.Height<1 || (long)data.Width*data.Height>int.MaxValue ||
           data.Tile<0 || data.Tile>=(long)data.Width*data.Height ||
           city.UnitSpawnSlots==null || city.UnitSpawnSlots.Any(s=>s==null) ||
           city.UnitSpawnSlots.Where(s=>string.Equals(s.UnitSpawnType,data.Kind,StringComparison.OrdinalIgnoreCase))
               .Take(2).ToArray() is not [var current] || current.UnitSpawnType!=data.Kind ||
           city.AvailableSpawns==null || city.AvailableSpawns.Any(p=>p==null))return false;
        bool Valid(int column,int row,int id)=>column>=0 && column<data.Width && row>=0 && row<data.Height &&
            id==(long)row*data.Width+column;
        if(current.HasSpawnPoint && !Valid(current.Column,current.Row,current.TileIndex) ||
           !current.HasSpawnPoint && (current.TileIndex!=-1 || current.IsSelected) ||
           (current.HasSpawnPoint && current.TileIndex==data.Tile)!=data.After)return false;

        var pins=city.AvailableSpawns.Where(p=>string.Equals(p.UnitSpawnType,data.Kind,StringComparison.OrdinalIgnoreCase)).ToArray();
        if(data.CheckPins)
        {
            if(current.IsSelected!=current.HasSpawnPoint || pins.Length==0 ||
               pins.Any(p=>p.UnitSpawnType!=data.Kind || !Valid(p.Column,p.Row,p.TileIndex) ||
                   p.IsSelected!=(current.HasSpawnPoint && current.TileIndex==p.TileIndex)) ||
               pins.Select(p=>p.TileIndex).Distinct().Count()!=pins.Length ||
               pins.Where(p=>p.TileIndex==data.Tile).Take(2).ToArray() is not [var target] ||
               !data.After && (!target.CanSelectNow || target.FailureFlags!="None"))return false;
        }
        slot=current;
        return true;
    }

    // A missing point on the player slot is an observation, not an engine
    // assertion that this type has never had a spawn position.
    private static bool OwnInitialSpawn(EmpireCompleteHumanView view,SettlementCompleteState city,int tile)
    {
        var m=view.Meta;var map=view.Map;
        if(map?.HexTilesIncluded!=true || map.ExploredHexTiles==null || map.ExploredTerritories==null ||
           city.Column<0 || city.Column>=m.WorldWidth || city.Row<0 || city.Row>=m.WorldHeight ||
           city.TileIndex!=(long)city.Row*m.WorldWidth+city.Column || city.MainTerritoryIndex<0)return false;
        foreach(int target in new[]{tile,city.TileIndex})
        {
            int x=target%m.WorldWidth,y=target/m.WorldWidth;
            if(map.ExploredHexTiles.Where(h=>h!=null && (h.TileIndex==target || h.Column==x && h.Row==y))
                   .Take(2).ToArray() is not [var cell] || cell.TileIndex!=target || cell.Column!=x || cell.Row!=y ||
               cell.VisibilityState!="LiveVisible" || cell.TerritoryIndex<0 ||
               (target==city.TileIndex ? cell.TerritoryIndex!=city.MainTerritoryIndex :
                   cell.TerritoryIndex!=city.MainTerritoryIndex && city.AttachedTerritoryIndices?.Contains(cell.TerritoryIndex)!=true) ||
               map.ExploredTerritories.Where(t=>t!=null && t.TerritoryIndex==cell.TerritoryIndex)
                   .Take(2).ToArray() is not [var area] || area.OwnerEmpireIndex!=m.EmpireIndex ||
               area.SettlementGuid!=city.SettlementGuid || area.SettlementCenterTileIndex!=city.TileIndex ||
               area.SettlementStatus!="City")return false;
        }
        return true;
    }

    private sealed record SpawnSlotContext(SettlementCompleteState City,int Width,int Height,string Kind,int Tile,bool After,bool CheckPins);

    private static bool SpawnTransition(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        SettlementCompleteState prior,SettlementCompleteState later,string kind,int target,out string result)
    {
        result=string.Empty;
        var m=before.Meta;var n=after.Meta;
        if(!UnitSpawnTypeNames.All.Contains(kind,StringComparer.Ordinal) || m.WorldWidth!=n.WorldWidth ||
           m.WorldHeight!=n.WorldHeight || prior.SettlementGuid==0 || prior.SettlementGuid!=later.SettlementGuid ||
           prior.Status!="City" || later.Status!="City")return false;
        // Older observations can carry only the native slot. If either side reports
        // candidates, both observations must identify the requested pin.
        bool Pins(SettlementCompleteState city)=>city.AvailableSpawns?.Any(p=>
            p!=null && string.Equals(p.UnitSpawnType,kind,StringComparison.OrdinalIgnoreCase))==true;
        bool stamped=m.SeatObservationSequence.HasValue || n.SeatObservationSequence.HasValue;
        if(stamped && (m.SeatObservationSequence is not >0 || n.SeatObservationSequence is not >0 ||
           m.SeatObservationSequence>=n.SeatObservationSequence || m.CapturedAtUtc==default ||
           n.CapturedAtUtc<=m.CapturedAtUtc || m.EmpireGuid==0 || m.EmpireGuid!=n.EmpireGuid ||
           string.IsNullOrEmpty(m.GameId) || string.IsNullOrEmpty(m.LoadId) || !m.IsAlive || !n.IsAlive))return false;
        bool candidates=Pins(prior) || Pins(later) || stamped;
        if(!SpawnSlot(new(prior,m.WorldWidth,m.WorldHeight,kind,target,false,candidates),out var first) ||
           !SpawnSlot(new(later,n.WorldWidth,n.WorldHeight,kind,target,true,candidates),out var last))return false;
        if(!first!.HasSpawnPoint && (first.Column!=-1 || first.Row!=-1 || first.IsValidForSelection ||
           stamped && (!first.CanSelectNow || prior.TileIndex!=later.TileIndex ||
           !OwnInitialSpawn(before,prior,target) || !OwnInitialSpawn(after,later,target))))return false;
        string action=first.HasSpawnPoint?"moved":"set";
        string old=first.HasSpawnPoint?FormattableString.Invariant($"({first.Column},{first.Row})"):"no selected point was shown";
        string build=last!.BuildAvailabilityKnown && last.HasAvailableUnitToBuild &&
            (first.HasSpawnPoint || first.BuildAvailabilityKnown && first.HasAvailableUnitToBuild)
            ?" A unit of this spawn type is still buildable.":string.Empty;
        result=FormattableString.Invariant($"Spawn point for `{kind}` on City `{later.SettlementGuid}` {action} to ({last.Column},{last.Row}) (persistent for future units). Earlier {old} at F{m.SandboxFrame}. Confirmed tile #{target} at F{n.SandboxFrame}.{build}");
        return true;
    }
}
