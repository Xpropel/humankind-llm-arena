using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    sealed record SpawnMark(J City,int X,int Y,int Tile,bool Buildable);
    sealed record SpawnDelta(string Kind,string Id,SpawnMark First,SpawnMark Last);
    static bool SpawnKind(string name)=>name is "Land" or "Air" or "Maritime" or "Missile";

    static SpawnMark? ChosenSpawn(J view,int seat,int turn,string id,string kind,int target,bool after){
        var m=view.P("Meta");
        int width=m.I("WorldWidth"),height=m.I("WorldHeight");
        if(!UniqueKeys(view) || seat<0 || m.I("EmpireIndex")!=seat || m.I("Turn")!=turn || !m.B("IsAlive") ||
           m.I("NumberOfMajorEmpires")<=seat || m.P("WorldSeed").Known() || !PositiveId(m.P("EmpireGuid").Value()) ||
           width<=0 || height<=0 || (long)width*height>int.MaxValue || !HasRows(view,"UnavailableSections") ||
           view.List("UnavailableSections").Any() || !HasRows(view,"Settlements") ||
           view.List("Settlements").Where(s=>s.P("SettlementGuid").Value()==id).ToArray() is not [var c] ||
           c.S("Status")!="City" || !HasRows(c,"UnitSpawnSlots") || !HasRows(c,"AvailableSpawns"))return null;
        bool Same(J p)=>p.S("UnitSpawnType").Equals(kind,StringComparison.OrdinalIgnoreCase);
        bool Location(J row)=>row.P("Column").D() is {} x && row.P("Row").D() is {} y &&
            x>=0 && y>=0 && x<width && y<height && x==row.I("Column") && y==row.I("Row") &&
            row.P("TileIndex").D()==y*width+x;
        if(!after && c.List("UnitSpawnSlots").Where(Same).ToArray() is [var unselected] &&
           unselected.P("HasSpawnPoint").ValueKind==JsonValueKind.False)
            return InitialSpawnVisible(view,seat,c,kind,target,false)
                ?new(c,-1,-1,-1,unselected.B("HasAvailableUnitToBuild")):null;
        if(c.List("UnitSpawnSlots").Where(Same).ToArray() is not [var selected] ||
           selected.S("UnitSpawnType")!=kind || !selected.B("HasSpawnPoint") || !selected.B("IsSelected") ||
           !selected.B("BuildAvailabilityKnown") || !IsReadyFlag(selected,"HasAvailableUnitToBuild") || !Location(selected) ||
           (selected.I("TileIndex")==target)!=after)return null;
        int tile=selected.I("TileIndex"),col=selected.I("Column"),row=selected.I("Row");
        var candidates=c.List("AvailableSpawns").Where(Same).ToArray();
        if(candidates.Any(pin=>pin.S("UnitSpawnType")!=kind || !Location(pin) || !IsReadyFlag(pin,"IsSelected") ||
            pin.B("IsSelected")!=(pin.I("TileIndex")==tile)) ||
           candidates.Select(pin=>pin.I("TileIndex")).Distinct().Count()!=candidates.Length ||
           candidates.Where(pin=>pin.I("TileIndex")==target).ToArray() is not [var dest] ||
           !after && (!dest.B("CanSelectNow") || dest.S("FailureFlags")!="None") ||
           candidates.Count(pin=>pin.B("IsSelected"))!=1)return null;
        var map=view.P("Map");
        if(!map.B("HexTilesIncluded") || !HasRows(map,"ExploredHexTiles") || !HasRows(map,"ExploredTerritories") ||
           map.List("ExploredHexTiles").Where(h=>h.I("TileIndex")==tile || h.I("Column")==col && h.I("Row")==row)
               .ToArray() is not [var cell] || !Location(cell) || cell.I("TileIndex")!=tile ||
           cell.S("VisibilityState")!="LiveVisible" || cell.I("TerritoryIndex")<0 ||
           map.List("ExploredTerritories").Where(t=>t.I("TerritoryIndex")==cell.I("TerritoryIndex")).ToArray() is not [var area] ||
           area.P("SettlementGuid").Value()!=id || area.I("OwnerEmpireIndex")!=seat)return null;
        return new(c,col,row,tile,selected.B("HasAvailableUnitToBuild"));
    }

    static SpawnDelta? SpawnChange(ActionWitness w){
        var a=w.Before.P("Meta");var b=w.After.P("Meta");var t=w.Primary;var p=w.Parameters;var x=w.Args;
        string id=p.S("settlementGuid"),kind=p.S("spawnType");
        if(w.Kind!="change_unit_spawn_position" || w.Order!="OrderChangeUnitSpawnPosition" || w.T<=0 ||
           !UniqueKeys(p) || !UniqueKeys(x) || !UniqueKeys(t) || x.ValueKind!=JsonValueKind.Object ||
           p.ValueKind!=JsonValueKind.Object || p.EnumerateObject().Count()!=3 || x.EnumerateObject().Count()!=4 ||
           !SuccessfulOrder(t) || t.S("OrderType")!=w.Order || t.S("ActionType")!=w.Kind ||
           t.S("ActionId")=="" || t.I("OutcomeKind")!=1 ||
           a.S("BridgeVersion")!="0.6.20" || a.S("LoadId")=="" || a.S("GameId")=="" ||
           new[]{"EmpireGuid","LoadId","GameId","BridgeVersion","WorldWidth","WorldHeight","WorldWrap","NumberOfMajorEmpires"}
               .Any(k=>!a.P(k).Known() || !SameData(a.P(k),b.P(k))) ||
           a.I("SandboxFrame")<0 || a.I("SandboxFrame")>=b.I("SandboxFrame") || b.I("SandboxFrame")!=w.Frame ||
           a.I("SeatObservationSequence")<=0 || a.I("SeatObservationSequence")>=b.I("SeatObservationSequence") ||
           Stamp(a,"CapturedAtUtc") is not {} left || Stamp(b,"CapturedAtUtc") is not {} right || left>=right ||
           !PositiveId(id) || x.S("cityId")!=id || !SpawnKind(kind) || x.S("spawnType")!=kind ||
           x.P("x").ValueKind!=JsonValueKind.Number || !x.P("x").TryGetInt32(out int column) ||
           x.P("y").ValueKind!=JsonValueKind.Number || !x.P("y").TryGetInt32(out int row) ||
           column<0 || row<0 || column>=a.I("WorldWidth") || row>=a.I("WorldHeight") ||
           !int.TryParse(p.S("tileIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int tile) ||
           p.S("tileIndex")!=tile.ToString(CultureInfo.InvariantCulture) || tile!=(long)row*a.I("WorldWidth")+column ||
           ChosenSpawn(w.Before,w.Seat,w.T,id,kind,tile,false) is not {} first ||
           ChosenSpawn(w.After,w.Seat,w.T,id,kind,tile,true) is not {} last ||
           new[]{"TileIndex","Column","Row"}.Any(k=>!first.City.P(k).Known() || !SameData(first.City.P(k),last.City.P(k))))return null;
        if(first.Tile<0 && (first.City.I("MainTerritoryIndex")!=last.City.I("MainTerritoryIndex") ||
           first.Buildable!=last.Buildable || !InitialSpawnVisible(w.After,w.Seat,last.City,kind,tile,true)))return null;
        return new(kind,id,first,last);
    }

    static string SpawnText(ActionWitness w,SpawnDelta c,bool current){
        if(c.First.Tile<0){
            string verb=current?"set":"moved",old=current?"no selected point was shown":"no point";
            return $"Spawn point for `{c.Kind}` on City `{c.Id}` {verb} to ({c.Last.X},{c.Last.Y}) (persistent for future units). "+
                $"Earlier {old} at F{w.Before.P("Meta").I("SandboxFrame")}. Confirmed tile #{c.Last.Tile} at F{w.Frame}."+
                (c.Last.Buildable?" A unit of this spawn type is still buildable.":"");
        }
        string lead=$"Spawn point for `{c.Kind}` on City `{c.Id}` moved to ({c.Last.X},{c.Last.Y}) (persistent for future units";
        string source=current?$"). Earlier ({c.First.X},{c.First.Y}) at F{w.Before.P("Meta").I("SandboxFrame")}. Confirmed tile #{c.Last.Tile} at F{w.Frame}.":
            "; the engine revalidated the construction queue).";
        return lead+source+(c.Last.Buildable?" A unit of this spawn type is still buildable.":"");
    }
    static string SpawnFeedback(ActionWitness w,J tool,SpawnDelta c){
        if(w.Delivery!=null)return w.Delivery;
        string original=w.Primary.S("VerificationMessage");
        if(VerifiedBody(tool.P("Delivery"),w.Body)!=w.Body || w.Body!="SUCCESS: "+original)return "UnboundBody";
        if(original==SpawnText(w,c,true) || c.First.Tile<0 && original==SpawnText(w,c,false))return "Match";
        // The previous host reports queue revalidation without showing queue
        // evidence. Its identity/position can be checked separately.
        return original==SpawnText(w,c,false)?"LocationOnly":"Mismatch";
    }

    void CheckSpawn(ActionWitness w,J row,J tool,int slot,int count){
        var c=OwnSingleActionBound(w,row,tool,slot,count,"change_unit_spawn_position") &&
            tool.S("TargetKey")==w.Parameters.S("settlementGuid")?SpawnChange(w):null;
        if(c?.First.Tile<0 && row.S("ActionId")!=tool.S("ToolCallId"))c=null;
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"Spawn.PersistentSlotAndSelectedPin","bound",c!=null?"bound":"",
            c!=null?null:"UnboundSpawn");
        if(c==null)return;
        string result=SpawnFeedback(w,tool,c);
        bool location=result is "LocationOnly" or "Match";
        CheckValue("SpawnDetails",w.T,w.Seat,w.Round,w.Frame,"CityKindAndDestination","exact",location?"exact":"",location?null:result);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"Spawn.OriginTargetAndClocks","exact",result=="Match"?"exact":"",result);
    }
}
