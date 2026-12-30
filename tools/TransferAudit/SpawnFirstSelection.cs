using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // An explicit empty player slot is useful for the player-side transition only.
    // A missing/hidden simulation row cannot certify an empty native origin.
    static bool InitialSpawnVisible(J view,int seat,J city,string kind,int tile,bool after){
        var map=view.P("Map");var meta=view.P("Meta");
        int width=meta.I("WorldWidth"),height=meta.I("WorldHeight"),center=city.I("TileIndex"),land=city.I("MainTerritoryIndex");
        string id=city.P("SettlementGuid").Value();
        var slots=city.List("UnitSpawnSlots").ToArray();
        if(slots.Length!=4 || slots.Any(t=>!SpawnKind(t.S("UnitSpawnType"))) ||
           slots.Select(t=>t.S("UnitSpawnType")).Distinct().Count()!=4 ||
           slots.Where(t=>t.S("UnitSpawnType")==kind).ToArray() is not [var picked] ||
           !picked.B("BuildAvailabilityKnown") || !IsReadyFlag(picked,"HasAvailableUnitToBuild") ||
           !picked.B("CanSelectNow") || picked.P("FailureFlags").ValueKind!=JsonValueKind.String || picked.S("FailureFlags")!="" ||
           new[]{"HasSpawnPoint","IsSelected","IsValidForSelection"}.Any(k=>!IsReadyFlag(picked,k) || picked.B(k)!=after) ||
           !after && new[]{"Column","Row","TileIndex"}.Any(k=>picked.P(k).ValueKind!=JsonValueKind.Number ||
               !picked.P(k).TryGetInt32(out int n) || n!=-1))return false;
        if(city.List("AvailableSpawns").Any(p=>!SpawnKind(p.S("UnitSpawnType"))) ||
           city.List("AvailableSpawns").Where(p=>p.S("UnitSpawnType")==kind).ToArray() is not [var pin] ||
           pin.I("TileIndex")!=tile || pin.I("Column")!=tile%width || pin.I("Row")!=tile/width ||
           !pin.B("CanSelectNow") || pin.S("FailureFlags")!="None" ||
           !IsReadyFlag(pin,"IsSelected") || pin.B("IsSelected")!=after)return false;
        if(land<0 || center<0 || center>=(long)height*width || city.I("Column")!=center%width ||
           city.I("Row")!=center/width || !map.B("HexTilesIncluded") ||
           view.List("Settlements").Count(s=>s.I("TileIndex")==center ||
               s.I("Column")==center%width && s.I("Row")==center/width)!=1)return false;
        foreach(int at in new[]{center,tile}){
            int x=at%width,y=at/width;
            if(map.List("ExploredHexTiles").Where(h=>h.I("TileIndex")==at || h.I("Column")==x && h.I("Row")==y)
                   .ToArray() is not [var cell] || cell.I("TileIndex")!=at || cell.I("Column")!=x || cell.I("Row")!=y ||
               cell.S("VisibilityState")!="LiveVisible" || cell.I("TerritoryIndex")!=land ||
               map.List("ExploredTerritories").Where(t=>t.I("TerritoryIndex")==land).ToArray() is not [var area] ||
               area.P("SettlementGuid").Value()!=id || area.I("SettlementCenterTileIndex")!=center ||
               area.I("OwnerEmpireIndex")!=seat || area.S("SettlementStatus")!="City")return false;
        }
        return true;
    }

    // Anchor the sample in the same visible city using a separately published Land
    // slot at the centre. Verify both masks at both locations before reading the target.
    static bool InitialSpawnAnchor(J own,J town,SpawnDelta change,SpawnMark observed,int width,int height){
        var city=observed.City;int center=city.I("TileIndex");
        if(change.Kind=="Land" || city.List("UnitSpawnSlots").Where(t=>t.S("UnitSpawnType")=="Land")
               .ToArray() is not [var local] || !local.B("HasSpawnPoint") || !local.B("IsSelected") ||
           local.I("TileIndex")!=center || local.I("Column")!=city.I("Column") || local.I("Row")!=city.I("Row") ||
           !local.B("BuildAvailabilityKnown") || !IsReadyFlag(local,"HasAvailableUnitToBuild"))return false;
        foreach(string k in new[]{"VisibleMask","ExploredMask"}){
            if(own.P(k).ValueKind!=JsonValueKind.String || !own.P(k).TryGetBytesFromBase64(out var mask) ||
               mask.Length!=((long)width*height+7)/8)return false;
            foreach(int at in new[]{center,change.Last.Tile})
                if((mask[at>>3]&(1<<(at&7)))==0)return false;
        }
        var rows=town.P("SpawnPoints").List("Rows").ToArray();
        return rows.Where(t=>t.S("Kind")=="Land").ToArray() is [var land] &&
            land.I("Column")==local.I("Column") && land.I("Row")==local.I("Row") &&
            land.B("Buildable")==local.B("HasAvailableUnitToBuild") &&
            (observed.Tile>=0 || !rows.Any(t=>t.S("Kind")==change.Kind));
    }
}
