using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    // A next-turn army position is independent from a destination. Validate
    // the exact opening sample paired to the player's view, not a later frame.
    sealed record OpeningJourney(string State,string? Observation=null,int? Location=null,int? Destination=null,
        int? Revision=null,string? SimulationSha256=null,int? Members=null);

    static OpeningJourney CompareJourney(SimulationWitness before,SimulationWitness next,J actor,string id,int wanted)
    {
        if(before.Turn<=0 || next.Turn!=before.Turn+1 || next.Viewer!=before.Viewer || before.Viewer<0 ||
            before.Frame<0 || next.Frame<=before.Frame || next.Width!=before.Width || next.Height!=before.Height ||
            before.Width<=0 || before.Height<=0 || before.Scale<=0 || next.Scale!=before.Scale ||
            wanted<0 || wanted>=(long)next.Width*next.Height || !PositiveId(id))return new("ScopeUnavailable");
        bool Bound(SimulationWitness p){
            var s=p.Snapshot;
            return s.I("DetailSchema")==3 && s.I("Turn")==p.Turn && s.I("Frame")==p.Frame && s.I("Revision")>=0 &&
                s.I("One")==p.Scale && s.I("Tiles")==p.Width*p.Height && s.S("Game")!="" && s.S("Load")!="" &&
                s.List("Seats").Where(x=>x.I("Seat")==p.Viewer).ToArray() is [var own] &&
                p.Actual.I("TravelReadback")==1 && p.Actual.I("Seat")==p.Viewer && PublishedAt(p.Actual.I("Frame"),p.Frame) &&
                own.P("Simulation").ValueKind==JsonValueKind.Object && Digest(own.P("Simulation").GetRawText())==p.NativeSha256 &&
                Digest(p.Actual.GetRawText())==p.NativeSha256;
        }
        if(!Bound(before) || !Bound(next) || before.Snapshot.S("Game")!=next.Snapshot.S("Game") ||
            before.Snapshot.S("Load")!=next.Snapshot.S("Load") ||
            before.Snapshot.P("Utc").ValueKind!=JsonValueKind.String || next.Snapshot.P("Utc").ValueKind!=JsonValueKind.String ||
            !before.Snapshot.P("Utc").TryGetDateTimeOffset(out var t0) || !next.Snapshot.P("Utc").TryGetDateTimeOffset(out var t1) ||
            t0==default || t1<=t0)return new("UnboundClock");
        var obs=RouteObservation(next.Snapshot,before,id,wanted);
        if(obs.Observation is "OffClock" or "Unbound" || obs.Digest!=next.NativeSha256)return new("UnboundRoute");
        var leg=Identified(next.Actual,"Travel",id);
        if(!actor.P("OwnCondition").B("OwnRosterVerified") || !HasRows(actor,"Units") || !HasRows(leg,"Units") ||
            actor.P("ArmyGuid").Value()!=id || actor.I("OwnerEmpireIndex")!=next.Viewer ||
            !KnownPosition(ArmyMark(actor),next.Width,next.Height,next.Viewer))return new("PlayerUnavailable");
        var selected=actor.List("Units").Select(x=>x.P("UnitGuid").Value()).Order().ToArray();
        if(selected.Length==0 || actor.I("UnitsTotalCount")!=selected.Length || !UniquePositive(selected) ||
            !selected.SequenceEqual(leg.List("Units").Select(x=>x.P("Id").Value()).Order()))return new("UnboundRoster");
        bool same=TravelStamp(leg,actor,next.Viewer,next.Width,next.Height) && actor.I("TileIndex")==obs.Tile;
        return new(same?"Match":"Mismatch",obs.Observation,obs.Tile,obs.End,obs.Revision,obs.Digest,selected.Length);
    }

    OpeningJourney? AtNextOpening(Outcome x,string id,int wanted,ArmyOpening opening,SimulationWitness next)
    {
        if(!x.NativePaired || x.Acknowledged!="Match" || x.Turn+1!=next.Turn || x.Seat!=next.Viewer ||
            directTargets.Where(d=>ReferenceEquals(x,d.Order)).Select(d=>d.Evidence).ToArray() is not
                [{State:"InTransit",Evidence:"ConfirmedRouteOnly",Post:{} post,NativeAfter:{} stamp}] ||
            !directByView.TryGetValue(post,out var first) || first.Turn!=x.Turn || first.Frame!=x.Frame || first.NativeSha256!=stamp ||
            opening.Published.Where(a=>a.P("ArmyGuid").Value()==id).ToArray() is not [var actor])return null;
        return CompareJourney(first,next,actor,id,wanted);
    }
}