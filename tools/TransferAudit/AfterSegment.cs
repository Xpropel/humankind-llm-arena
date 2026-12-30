using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    sealed record Followup(int Frame,int Revision,int? Tile,int? End,string Observation,string? Digest);
    static Followup RouteObservation(J sample,SimulationWitness baseline,string id,int wanted)
    {
        int frame=sample.I("Frame"),rev=sample.I("Revision");
        Followup Unbound()=>new(frame,rev,null,null,"Unbound",null);
        if(sample.I("Turn")!=baseline.Turn+1 || frame<=baseline.Frame || rev<0 || sample.I("One")!=baseline.Scale ||
            baseline.Width<=0 || baseline.Height<=0 || (long)baseline.Width*baseline.Height!=sample.I("Tiles") ||
            wanted<0 || wanted>=sample.I("Tiles") || !PositiveId(id) || baseline.Viewer<0 ||
            sample.List("Seats").Where(s=>s.I("Seat")==baseline.Viewer).ToArray() is not [var side])return Unbound();
        var sim=side.P("Simulation");
        if(sim.I("Seat")!=baseline.Viewer || sim.I("TravelReadback")!=1 || sim.I("Frame")<0)return Unbound();
        if(!PublishedAt(sim.I("Frame"),frame))return new(frame,rev,null,null,"OffClock",null);
        var own=Identified(sim,"Armies",id);
        var travel=Identified(sim,"Travel",id);
        var original=Identified(baseline.Actual,"Travel",id);
        int x=own.I("Column"),y=own.I("Row");
        if(!original.B("Active") || original.I("Destination")!=wanted || original.I("Viewer")!=baseline.Viewer ||
            x<0 || x>=baseline.Width || y<0 || y>=baseline.Height || x!=travel.I("Column") || y!=travel.I("Row") ||
            travel.I("Viewer")!=baseline.Viewer || !IsReadyFlag(travel,"Active"))return Unbound();
        string[] Members(J army)=>army.List("Units").Select(unit=>unit.P("Id").Value()).Order().ToArray();
        var group=Members(original);
        if(group.Length==0 || !UniquePositive(group) || !Members(travel).SequenceEqual(group) ||
            !own.List("Units").Select(k=>k.Value()).Order().SequenceEqual(group))return Unbound();
        bool active=travel.B("Active");
        int? endpoint=active?travel.I("Destination"):null;
        if(active?(endpoint<0 || endpoint>=sample.I("Tiles")):travel.P("Destination").ValueKind!=JsonValueKind.Null)
            return Unbound();
        int cell=y*baseline.Width+x;
        string state=cell==wanted?"OnSelectedTile":endpoint==wanted?"SameRouteActive":active?"DifferentRoute":"NoActiveRoute";
        return new(frame,rev,cell,endpoint,state,Digest(sim.GetRawText()));
    }
    object? AfterSegment(Outcome x,string id,int wanted)
    {
        if(live || preparation || referenceToken==null || m.S("Status")!="Completed" || m.I("LastRecordedTurn")!=x.Turn ||
            m.S("LastLoadId")!=load || x.Frame<0 || !x.NativePaired ||
            directTargets.Where(d=>ReferenceEquals(x,d.Order)).Select(d=>d.Evidence).ToArray() is not
                [{Evidence:"ConfirmedRouteOnly",State:"InTransit",Post:{} post}] ||
            !directByView.TryGetValue(post,out var proof) || proof.Frame!=x.Frame || proof.Viewer!=x.Seat || proof.Turn!=x.Turn)return null;
        // Preserve every revision. An early off-clock sample must not be silently
        // replaced by a later successful one, even if only the last frame is reported.
        var reading=revisions.Where(pair=>pair.Key.turn==x.Turn+1).OrderBy(pair=>pair.Key.frame)
            .SelectMany(pair=>pair.Value).Select(s=>RouteObservation(s,proof,id,wanted)).ToArray();
        if(reading.Length==0)return null;
        return new{Turn=x.Turn+1,Scope="Operator observations only, not proof of a later model request.",
            Reference=referenceDigest,Frames=reading.Select(s=>s.Frame).Distinct().Count(),Samples=reading.Length,
            Last=reading[^1],SameRoute=reading.Count(s=>s.Observation=="SameRouteActive"),OffClock=reading.Count(s=>s.Observation=="OffClock"),
            AllMatch=reading.All(s=>s.Observation=="SameRouteActive"),Readings=reading};
    }
}
