using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Only a retained participation at the head of the purchasing city's queue.
    // The project price is known. The two local price sentinels do not prove a local price.
    sealed record RetainedPool(string Reference,string Part,string Project,int Tile,decimal Cost,decimal Invested,
        (string City,int Slot,string Id)[] Members);

    bool RetainedProjectPair(ActionWitness w,CashPurchase c,SimulationWitness a,SimulationWitness b,J pre,J post)
    {
        if(a.Snapshot.I("Version")!=1 || b.Snapshot.I("Version")!=1 || a.Snapshot.I("Process")<=0 ||
           a.Snapshot.I("Process")!=b.Snapshot.I("Process") || c.Queued || c.Tile==null || a.Scale!=1000 || b.Scale!=1000 ||
           pre.S("Stage")!="pre_action" || post.S("Stage")!="post_settle" ||
           pre.S("Sha256").Same(post.S("Sha256")) || w.Primary.S("ActionId")=="" ||
           !FaithSeatWindow(views,pre,post,w.T,w.Seat,w.Before.P("Meta").I("NumberOfMajorEmpires")) ||
           w.Before.P("Meta").I("NumberOfMajorEmpires")!=w.After.P("Meta").I("NumberOfMajorEmpires") ||
           RetainedProjectEnd(w,c,a,pre,w.Before,c.First) is not {} first ||
           RetainedProjectEnd(w,c,b,post,w.After,c.Last) is not {} last)return false;
        if(c.First.List("ConstructionQueue").Zip(c.Last.List("ConstructionQueue")).Any(x=>
            x.First.P("ProductionCostExact").D()!=x.Second.P("ProductionCostExact").D() ||
            x.First.P("InvestedProductionExact").D()!=x.Second.P("InvestedProductionExact").D()))return false;
        // The opaque current-load reference distinguishes allocations with the same public site and amounts.
        return first.Reference==last.Reference && first.Part==last.Part && first.Project==last.Project && first.Tile==last.Tile &&
            first.Cost==last.Cost && first.Invested==last.Invested && first.Members.SequenceEqual(last.Members);
    }

    RetainedPool? RetainedProjectEnd(ActionWitness w,CashPurchase c,SimulationWitness s,J index,J v,J town)
    {
        var meta=v.P("Meta");string hash=index.S("Sha256"),city=c.City;
        var snap=s.Snapshot;var sim=s.Actual;
        if(!UniqueKeys(index) || index.I("Seat")!=w.Seat || index.I("Turn")!=w.T ||
           index.S("ActionId")!=w.Primary.S("ActionId") || index.S("ActionType")!=w.Kind ||
           index.S("ToolName")!="city_buyout" || index.I("SandboxFrame")!=s.Frame ||
           hash.Length!=64 || !hash.All(char.IsAsciiHexDigit) || !Digest(v.GetRawText()).Same(hash) ||
           index.P("Bytes").ValueKind!=JsonValueKind.Number || !index.P("Bytes").TryGetInt32(out int bytes) ||
           bytes!=System.Text.Encoding.UTF8.GetByteCount(v.GetRawText()) ||
           meta.P("SeatObservationSequence").ValueKind!=JsonValueKind.Number ||
           !meta.P("SeatObservationSequence").TryGetInt64(out long observation) || observation<=0 ||
           Stamp(meta,"CapturedAtUtc") is not {} captured || Stamp(index,"TimestampUtc") is not {} recorded ||
           recorded<captured || !EchoedProjectClock(index,observation,captured) ||
           !projectionByView.TryGetValue(hash,out var owner) || !owner.B("IsAlive") ||
           !observationProof.TryGetValue(hash,out var note) || note.Clock!="AsOf" || !note.SimulationAligned ||
           note.Turn!=w.T || note.Seat!=w.Seat || note.Frame!=s.Frame ||
           !UniqueKeys(owner.P("OwnSites")) || !UniqueKeys(sim.P("Projects")) || !UniqueKeys(sim.P("Settlements")) ||
           !HasRows(sim,"Projects") || !HasRows(sim,"Settlements") || !HasRows(owner,"OwnSites"))return null;

        // The index is built by ProjectRows from the exact view, never by searching for a nearby frame.
        var cells=projectViewCells.Where(x=>x.View.ViewSha256.Same(hash) && x.City==city).Take(3).ToArray();
        if(cells.Length!=2 || cells.Where(x=>x.Field=="Cost" && x.Slot==0).ToArray() is not [var price] ||
           cells.Where(x=>x.Field=="Invested" && x.Slot==0).ToArray() is not [var paid] ||
           price.View!=paid.View || paid.Head is not {} stamped || price.Head!=null)return null;
        var k=paid.View;var point=(w.T,w.Seat,k.Observation);
        if(ambiguousQueueKeys.Contains(point) || !queueSourceKeys.TryGetValue(point,out var bound) || !bound.Same(hash) ||
           k!=ProjectViewSource(snap,owner,v,w.T,w.Seat,s.Frame,s.Scale,"AsOf",hash,k.FirstComparedAtFrame) ||
           k.SimulationSha256!=s.NativeSha256 || k.SimulationFrame!=sim.I("Frame") ||
           price.Reading!=PooledAmount(owner,v,w.Seat,s.Frame,s.Scale,city,0,"Cost","AsOf") ||
           paid.Reading!=PooledAmount(owner,v,w.Seat,s.Frame,s.Scale,city,0,"Invested","AsOf") ||
           price.Reading.Sources is not {Projection:"MaxSentinel",City:"MaxSentinel",Presentation:"Null"} ||
           paid.Reading.Sources is not {Projection:"Zero",City:"Zero",Presentation:"Zero"} ||
           price.Reading.Parent!=paid.Reading.Parent || price.Reading.Status!="ProjectTotalMatches" ||
           AmountScope(price.Reading)!="ProjectOnlyNoLocalReading" || AmountScope(paid.Reading)!="DistinctLevelsVerified" ||
           stamped!=ReadStampedHead(k,owner,v,s.Scale,city,0,"Invested",paid.Reading) ||
           CitySource(v,owner,k,city,0,s.Scale,"Cost").Item1!="ProjectPricePresentLocalPriceUnavailable" ||
           CitySource(v,owner,k,city,0,s.Scale,"Invested").Item1!="DistinctLevelsVerified")return null;

        var lines=town.List("ConstructionQueue").ToArray();
        if(lines.Length==0 || lines[0].P("ConstructionId").Value()!=stamped.ConstructionId ||
           lines[0].P("TargetTileIndex").D()!=-1 || stamped.LocalParticipation!="0" ||
           !Price39(lines[0],"ProductionCost",out var cost) || !Price39(lines[0],"InvestedProduction",out var total) ||
           total<=0 || total>=cost || !RetainedOrdinaryRows(s,owner,city,lines))return null;
        string part=lines[0].S("DefinitionName"),project=price.Reading.Parent;
        if(v.P("WondersAndProjects").List("EmpireWideConstructions").Where(x=>x.I("EmpireIndex")==w.Seat &&
             (x.S("ParticipationDefinitionName")==part || x.S("DefinitionName")==project)).Take(2).ToArray() is not [var pool] ||
           pool.S("Status")!="InConstruction" || !FieldFalse(pool,"IsFrozen") || pool.I("TileIndex")==c.Tile ||
           pool.P("ProjectReference").ValueKind!=JsonValueKind.String || !UpperDigest(pool.S("ProjectReference")) ||
           sim.List("Projects").Where(x=>x.At("Observed.Project").Value()==project ||
             x.P("Observed").I("Tile")==pool.I("TileIndex")).Take(2).ToArray() is not [var native])return null;

        // CitySource has checked the complete contributor set against every city queue.
        // Also bind the same per-city participation construction and slot on both sides.
        var members=new List<(string City,int Slot,string Id)>();
        foreach(var contributor in native.List("Contributors")){
            string id=contributor.Value();
            if(contributor.ValueKind!=JsonValueKind.Number || !contributor.TryGetUInt64(out _) ||
               v.List("Settlements").Where(x=>x.P("SettlementGuid").Value()==id).Take(2).ToArray() is not [var place] ||
               place.P("SettlementGuid").ValueKind!=JsonValueKind.Number ||
               place.List("ConstructionQueue").Where(x=>x.S("DefinitionName")==part).Take(2).ToArray() is not [var item] ||
               item.P("ConstructionId").ValueKind!=JsonValueKind.Number || !item.P("ConstructionId").TryGetUInt64(out _) ||
               item.P("ConstructionId").Value()==c.Construction || item.P("ProductionCostExact").D()!=cost ||
               item.P("InvestedProductionExact").D()!=total)return null;
            var rows=Identified(sim,"Settlements",id).P("Construction").List("Items").ToArray();
            int slot=item.I("QueueIndex");
            if(slot==0 && !FieldFalse(item.P("Presentation"),"Frozen"))return null;
            if(slot<0 || slot>=rows.Length || rows[slot].P("Id").ValueKind!=JsonValueKind.Number ||
               !rows[slot].P("Id").TryGetUInt64(out _) || rows[slot].P("Id").Value()!=item.P("ConstructionId").Value())return null;
            members.Add((id,slot,item.P("ConstructionId").Value()));
        }
        if(!UniquePositive(members.Select(x=>x.Id)) ||
           !members.Contains((city,0,stamped.ConstructionId)))return null;
        return new(pool.S("ProjectReference"),part,project,pool.I("TileIndex"),cost,total,
            members.OrderBy(x=>x.City,StringComparer.Ordinal).ToArray());
    }

    // The writer records TimestampUtc when the index entry is saved. The capture
    // time and observation sequence belong to the exact byte-bound player view.
    // Never substitute the write time or global Seq for the observation clock.
    static bool EchoedProjectClock(J index,long observation,DateTimeOffset captured)
    {
        bool hasObservation=index.TryGetProperty("SeatObservationSequence",out var seq);
        bool hasTime=index.TryGetProperty("CapturedAtUtc",out _);
        if(!hasObservation && !hasTime)return true;
        return hasObservation && hasTime && seq.ValueKind==JsonValueKind.Number &&
            seq.TryGetInt64(out long value) && value==observation && Stamp(index,"CapturedAtUtc")==captured;
    }

    static bool RetainedOrdinaryRows(SimulationWitness s,J owner,string city,J[] lines)
    {
        // The old native site, ID, category and amount checks still run for every ordinary item.
        // Require the projection and presentation ledgers too, without using a project amount.
        var source=Identified(owner,"OwnSites",city).List("Constructions").ToArray();
        if(source.Length!=lines.Length || source.Any(x=>new[]{"TileIndex","Row","Column"}.Any(k=>
            x.P(k).ValueKind!=JsonValueKind.Number || !x.P(k).TryGetInt32(out _))))return false;
        for(int i=1;i<lines.Length;i++){
            var row=lines[i];var ui=row.P("Presentation");
            if(row.S("Category")=="EmpireWideConstructionParticipation" ||
               !Price39(row,"ProductionCost",out var cost) || !Price39(row,"InvestedProduction",out var invested) ||
               NativeDecimal(source[i].P("Cost"),s.Scale)!=cost || NativeDecimal(source[i].P("Invested"),s.Scale)!=invested ||
               ui.P("ProductionCostExact").D()!=cost || ui.P("ProductionInvestedExact").D()!=invested)return false;
        }
        return true;
    }
}
