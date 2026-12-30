using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    // An omitted row remains unknown. Exclusively the optional new reader may
    // attest an explicit Invalid value in the owner's buildable Maritime slot.
    bool FreshMaritimeSlot(ActionWitness w,J pre,J post,Check[] rows,J order,J tool)
    {
        bool Bound(J e,string stage,int frame)=>UniqueKeys(e) && e.S("Stage")==stage &&
            e.I("Seat")==w.Seat && e.I("Turn")==w.T && e.I("SandboxFrame")==frame &&
            e.S("ToolName")==w.Kind && e.S("ActionType")==w.Kind && e.S("ActionId")==order.S("ActionId") &&
            e.S("Sha256").Length==64 && e.S("Sha256").All(char.IsAsciiHexDigit);
        bool Uniform(string key,string area,int frame,string value)=>rows.Where(r=>r.Stage==area && r.Key==key)
            .Take(2).ToArray() is [var test] && test==new Check(area,w.T,w.Seat,w.Round,frame,key,"Match",value,value);
        int initial=w.Before.P("Meta").I("SandboxFrame");
        if(w.Kind!="change_unit_spawn_position" || !SuccessfulOrder(order) ||
            !OwnSingleActionBound(w,order,tool,0,1,w.Kind) || order.S("ActionId")!=tool.S("ToolCallId") ||
            !DraftCancellationClock(tool,w.Before,w.After) || tool.S("TargetKey")!=w.Parameters.S("settlementGuid") ||
            !Bound(pre,"pre_action",initial) || !Bound(post,"post_settle",w.Frame) ||
            pre.I("Seq")<0 || pre.I("Seq")>=post.I("Seq") || pre.S("Sha256").Same(post.S("Sha256")) ||
            !Uniform(w.Kind,"OrderReceipt",-1,"1") || !Uniform(w.Kind+".Execution","OrderReceipt",w.Frame,"1") ||
            !Uniform(w.Kind,"ExecutionPair",w.Frame,"1") || !Uniform(w.Kind,"ActionFrames",w.Frame,"pair") ||
            rows.Count(x=>x.Stage=="GameEffect")!=1 ||
            !Uniform("Spawn.PersistentSlotAndSelectedPin","GameEffect",w.Frame,"bound") ||
            SpawnChange(w) is not {Kind:"Maritime",First:{Tile:-1,Buildable:true},Last:{Buildable:true}} change ||
            change.Last.Tile==change.Last.City.I("TileIndex") ||
            !directByView.TryGetValue(pre.S("Sha256"),out var first) || !directByView.TryGetValue(post.S("Sha256"),out var last) ||
            !WitnessPair(first,last,w.T,w.Seat,initial,w.Frame) || first.Scale!=1000 ||
            !Guid.TryParseExact(referenceToken,"N",out _) || first.Snapshot.I("Process")<=0 ||
            !revisions.Values.SelectMany(g=>g).All(x=>x.I("SpawnVacancyReadback")==1) ||
            Stamp(w.Before.P("Meta"),"CapturedAtUtc") is not {} captured)return false;

        int updated=-1;
        bool Read(SimulationWitness s,J view,SpawnMark mark,bool before){
            var meta=view.P("Meta");
            int r=s.Snapshot.I("Revision"),area=mark.City.I("MainTerritoryIndex");
            if(mark.City.P("SettlementGuid").ValueKind!=JsonValueKind.Number ||
                mark.City.P("OwnerEmpireIndex").Known() && mark.City.I("OwnerEmpireIndex")!=w.Seat ||
                !revisions.TryGetValue((w.T,s.Frame),out var group) || r<0 || r>=group.Count ||
                Stamp(meta,"CapturedAtUtc") is not {} capture || RevisionFor(group,capture)!=r ||
                !group[r].Equals(s.Snapshot) || Digest(s.Actual.GetRawText())!=s.NativeSha256 ||
                meta.I("WorldWidth")!=s.Width || meta.I("WorldHeight")!=s.Height ||
                meta.S("GameId")!=game || meta.S("LoadId")!=load || area<0)return false;
            DateTimeOffset? previous=before?null:captured;
            for(int i=0;i<=r;i++){
                var q=group[i];
                if(q.I("Version")!=1 || q.I("DetailSchema")!=3 || q.I("Revision")!=i || q.I("Frame")!=s.Frame ||
                   q.I("One")!=s.Scale || q.I("Tiles")!=(long)s.Width*s.Height || q.I("Turn")!=w.T ||
                   q.S("Token")!=referenceToken || q.I("Process")!=first.Snapshot.I("Process") ||
                   q.S("Game")!=game || q.S("Load")!=load || q.I("CommandReadback")!=1 ||
                   q.I("EconomicReadback")!=1 || q.I("SpawnReadback")!=1 || q.I("SpawnVacancyReadback")!=1 ||
                   Stamp(q,"BeganUtc") is not {} began || Stamp(q,"Utc") is not {} end || began>end || end>capture ||
                   previous.HasValue && began<=previous.Value ||
                   q.List("Seats").Where(t=>t.I("Seat")==w.Seat).Take(2).ToArray() is not [var own] ||
                   !UniqueKeys(own) || !own.B("IsAlive"))return false;
                var sim=own.P("Simulation");
                if(sim.I("SpawnVacancyReadback")!=1 || sim.I("SpawnReadback")!=1 || sim.I("EconomicReadback")!=1 ||
                    sim.I("CommandReadback")!=1 || sim.I("Seat")!=w.Seat || !PublishedAt(sim.I("Frame"),s.Frame) ||
                    i==r && Digest(sim.GetRawText())!=s.NativeSha256 ||
                    sim.List("Settlements").Where(x=>x.P("Id").Value()==change.Id ||
                        x.I("Column")==mark.City.I("Column") && x.I("Row")==mark.City.I("Row"))
                        .Take(2).ToArray() is not [var city] || city.P("Id").Value()!=change.Id ||
                    city.P("Id").ValueKind!=JsonValueKind.Number || city.S("Status")!="City" || !ExactSite(city,mark.City,s.Width,s.Height) ||
                    city.I("Updated")<0 || city.I("Updated")<updated || city.I("Updated")>sim.I("Frame") ||
                    !city.P("Land").B("ReverseLinks") ||
                    city.P("Land").List("Territories").Count(x=>x.D()==area)!=1 ||
                    !InitialSpawnAnchor(own,city,change,mark,s.Width,s.Height))return false;
                var regions=city.P("Land").List("Territories").ToArray();
                if(regions.Any(x=>x.ValueKind!=JsonValueKind.Number || !x.TryGetInt32(out var n) || n<0) ||
                    regions.Select(x=>x.GetInt32()).Distinct().Count()!=regions.Length)return false;
                var positions=city.P("SpawnPoints").List("Rows").ToArray();
                var sea=positions.Where(t=>t.S("Kind")=="Maritime").ToArray();
                if(positions.Length is <1 or >4 || positions.Any(t=>!SpawnKind(t.S("Kind")) ||
                    t.I("Column")<0 || t.I("Column")>=s.Width || t.I("Row")<0 || t.I("Row")>=s.Height ||
                    !IsReadyFlag(t,"Buildable")) || positions.Select(t=>t.S("Kind")).Distinct().Count()!=positions.Length ||
                    positions.Where(t=>t.S("Kind")=="Land").ToArray() is not [var ground] || !ground.B("Buildable") ||
                    city.P("MaritimeSlotInvalid").ValueKind!=(before?JsonValueKind.True:JsonValueKind.Null))return false;
                if(before){if(sea.Length!=0)return false;}
                else if(sea is not [var dest] || dest.I("Column")!=mark.X || dest.I("Row")!=mark.Y ||
                    !dest.B("Buildable"))return false;
                updated=city.I("Updated");previous=end;
            }
            return true;
        }
        return Read(first,w.Before,change.First,true) && Read(last,w.After,change.Last,false);
    }
}
