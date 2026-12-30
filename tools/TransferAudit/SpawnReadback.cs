using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Old observers do not expose the simulation slot at all. Null or a missing
    // kind in the new observer still means no evidence for this selection.
    static int SpawnSchema(J sample){
        bool absent=sample.P("SpawnReadback").ValueKind==JsonValueKind.Undefined;
        if(!absent && (sample.I("SpawnReadback")!=1 || sample.I("DetailSchema")!=3 ||
           sample.I("EconomicReadback")!=1 || sample.I("CommandReadback")!=1))return -1;
        foreach(var seat in sample.List("Seats")){
            var s=seat.P("Simulation");
            if(!s.Known())continue;
            if(absent?s.P("SpawnReadback").ValueKind!=JsonValueKind.Undefined:s.I("SpawnReadback")!=1)return -1;
            foreach(var city in s.List("Settlements")){
                var slots=city.P("SpawnPoints");
                if(absent){
                    if(slots.ValueKind!=JsonValueKind.Undefined)return -1;
                    continue;
                }
                if(slots.ValueKind==JsonValueKind.Null)continue;
                if(city.S("Status")!="City" || !UniqueKeys(slots) || slots.ValueKind!=JsonValueKind.Object ||
                    slots.EnumerateObject().Count()!=1 || !HasRows(slots,"Rows"))return -1;
                var rows=slots.List("Rows").ToArray();
                if(rows.Length is <1 or >4 || rows.Select(t=>t.S("Kind")).Distinct().Count()!=rows.Length ||
                   rows.Any(t=>!UniqueKeys(t) || t.ValueKind!=JsonValueKind.Object || t.EnumerateObject().Count()!=4 ||
                       !SpawnKind(t.S("Kind")) || !IsReadyFlag(t,"Buildable") ||
                       t.P("Column").ValueKind!=JsonValueKind.Number || !t.P("Column").TryGetInt32(out int x) || x<0 ||
                       t.P("Row").ValueKind!=JsonValueKind.Number || !t.P("Row").TryGetInt32(out int y) || y<0))return -1;
            }
        }
        return absent?0:1;
    }

    static TargetAssessment SpawnTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] log){
        if(log.Count(c=>c.Stage=="GameEffect" && c.Key=="Spawn.PersistentSlotAndSelectedPin" && c.Status=="Match" &&
           c.Seat==w.Seat && c.Turn==w.T && c.Round==w.Round && c.Frame==w.Frame)!=1 ||
           SpawnChange(w) is not {} change)return Unread("UnboundPlayerSpawn");
        if(change.First.Tile<0 && log.Count(c=>c.Stage=="GameEffect" && c.Key=="Spawn.PersistentSlotAndSelectedPin")!=1)
            return Unread("UnboundPlayerSpawn");
        if(!WitnessPair(a,b,w.T,w.Seat,w.Before.At("Meta.SandboxFrame").GetInt32(),w.Frame) ||
           a.Snapshot.I("SpawnReadback")!=1 || b.Snapshot.I("SpawnReadback")!=1)return Unread("NoSpawnReadback");
        if(!(Stamp(b.Snapshot,"BeganUtc")>Stamp(w.Before.P("Meta"),"CapturedAtUtc")))
            return Unread("SpawnSamplingOverlap");
        bool? Read(SimulationWitness s,J view,SpawnMark observed,out bool anchorOnly){
            anchorOnly=false;
            var row=s.Snapshot;var m=view.P("Meta");var direct=s.Actual;
            if(row.I("DetailSchema")!=3 || row.I("Frame")!=s.Frame || row.I("Revision")<0 ||
               s.Width!=m.I("WorldWidth") || s.Height!=m.I("WorldHeight") || row.I("Tiles")!=(long)s.Width*s.Height ||
               row.I("One")!=s.Scale || row.I("Turn")!=w.T || row.S("Game")!=m.S("GameId") || row.S("Load")!=m.S("LoadId") ||
               row.I("EconomicReadback")!=1 || row.I("CommandReadback")!=1 || direct.I("SpawnReadback")!=1 ||
               direct.I("EconomicReadback")!=1 || SpawnSchema(row)!=1 ||
               Stamp(row,"BeganUtc") is not {} begin || Stamp(row,"Utc") is not {} end || begin>end ||
               !(end<=Stamp(m,"CapturedAtUtc")) ||
               row.List("Seats").Where(x=>x.I("Seat")==w.Seat).ToArray() is not [var own] ||
               own.P("Simulation").ValueKind!=JsonValueKind.Object || Digest(own.P("Simulation").GetRawText())!=s.NativeSha256 ||
               Digest(direct.GetRawText())!=s.NativeSha256 ||
               direct.List("Settlements").Where(x=>x.P("Id").Value()==change.Id).ToArray() is not [var city] ||
               city.S("Status")!="City" || !ExactSite(city,observed.City,s.Width,s.Height))return null;
            if(change.First.Tile<0){
                if(!UniqueKeys(own) || direct.List("Settlements").Count(t=>
                       t.I("Column")==city.I("Column") && t.I("Row")==city.I("Row"))!=1 ||
                   !InitialSpawnAnchor(own,city,change,observed,s.Width,s.Height))return null;
                if(observed.Tile<0){anchorOnly=true;return null;} // No native reading of the prior slot.
            }
            if(city.P("SpawnPoints").List("Rows").Where(t=>t.S("Kind")==change.Kind).ToArray() is not [var pos])return null;
            int x=pos.I("Column"),y=pos.I("Row");
            if(x<0 || y<0 || x>=s.Width || y>=s.Height)return null;
            int at=y*s.Width+x;
            foreach(string key in new[]{"ExploredMask","VisibleMask"})
                if(own.P(key).ValueKind!=JsonValueKind.String || !own.P(key).TryGetBytesFromBase64(out var mask) ||
                   mask.Length!=((long)s.Width*s.Height+7)/8 || (mask[at>>3]&(1<<(at&7)))==0 ||
                   (mask[observed.Tile>>3]&(1<<(observed.Tile&7)))==0)return null;
            // Buildable is a consistency guard. The independent source of the
            // position is Simulation.Settlement.UnitSpawnPositions.
            return x==observed.X && y==observed.Y && pos.B("Buildable")==observed.Buildable;
        }
        var first=Read(a,w.Before,change.First,out bool anchorOnly);
        var last=Read(b,w.After,change.Last,out _);
        if(change.First.Tile<0){
            if(!anchorOnly || first!=null || last==null)return Unread("NoVisibleSpawnPair");
            return last==true?new("ContextOnly","OwnSpawnTargetObservedNoNativeOrigin"):Observed(false,"SpawnOrBuildFlagDiffers");
        }
        if(first==false || last==false)return Observed(false,"SpawnOrBuildFlagDiffers");
        return first==true && last==true?Observed(true,"OwnSimulationSpawnPosition"):Unread("NoVisibleSpawnPair");
    }
}
