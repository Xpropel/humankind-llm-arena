using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The order and the current army roster are visible to the player. No later
    // read is registered as an as-of witness, a travel path or an arrival.
    const string TransitMapNote=" Map marker unconfirmed at the reported position. Check the military panel and map_hex there before targeting. Do not repeat move_army to check progress.";
    sealed record OffClockMove(string Army,int From,int To,int Target,int Members,string Change,
        int InputObservation,int ReturnedObservation,string EndClock,int Revision,int SimulationFrame,
        double BeganMs,double CompletedMs,bool MapCautionInReceipt)
    {
        public string PlayerStatus=>"OwnRosterActiveUnarrived";
        public string Marker=>"VisibleZeroWithOwnRoster";
        public string OperatorOnly=>"SameFrameRosterAndActiveGoalOutsideAsOf";
        public bool DirectCredit=>false;
    }

    // Called only on a validated MovePair with visible endpoints, complete own
    // membership, active selected target and a strictly newer view.
    static bool TransitMapGap(ActionWitness w,J first,J last)
    {
        string id=w.Parameters.S("armyGuid");
        if(first.I("TileIndex")==last.I("TileIndex") || !PositiveId(id) ||
           !IsReadyFlag(first.P("OwnCondition"),"CanFurtherGoToAction") ||
           last.At("OwnCondition.CanFurtherGoToAction").ValueKind!=JsonValueKind.False ||
           last.At("OwnCondition.HasGoToAction").ValueKind!=JsonValueKind.True ||
           last.P("IsRetreating").ValueKind!=JsonValueKind.False || last.P("IsLocked").ValueKind!=JsonValueKind.False ||
           last.S("State")!="Idle" || last.List("Units").Any(u=>u.P("MovementRatioExact").D()!=0))return false;
        bool Endpoint(J v,J actor,bool end){
            int tile=actor.I("TileIndex");var side=v.P("Military");var map=v.P("Map");
            if(!HasRows(side,"VisibleForeignArmies") || !HasRows(side,"OwnSquadrons") ||
               side.List("VisibleForeignArmies").Any(x=>!x.Known() || x.P("ArmyGuid").Value()==id || x.I("TileIndex")==tile) ||
               side.List("OwnArmies").Count(x=>x.I("TileIndex")==tile || x.P("ArmyGuid").Value()==id)!=1 ||
               map.List("ExploredHexTiles").Where(x=>x.I("TileIndex")==tile).Take(2).ToArray() is not [var cell] ||
               cell.S("VisibilityState")!="LiveVisible" || cell.P("VisibleArmyGuid").ValueKind!=JsonValueKind.Number ||
               !cell.P("VisibleArmyGuid").TryGetUInt64(out ulong marker) ||
               (end?marker!=0:cell.P("VisibleArmyGuid").Value()!=id) ||
               map.List("ExploredHexTiles").Count(x=>x.S("VisibilityState")=="LiveVisible" &&
                   x.P("VisibleArmyGuid").Value()==id)!=(end?0:1))return false;
            var units=actor.List("Units").Select(x=>x.P("UnitGuid").Value()).ToHashSet();
            return !side.List("OwnSquadrons").Any(s=>!HasRows(s,"Units") ||
                s.List("Units").Any(u=>!PositiveId(u.P("UnitGuid").Value()) || units.Contains(u.P("UnitGuid").Value())));
        }
        return Endpoint(w.Before,first,false) && Endpoint(w.After,last,true);
    }

    OffClockMove? ObservedTransitOutsideClock(ActionWitness w,J tool,TargetAssessment proof,Check[] facts){
        var input=w.Before.P("Meta");var end=w.After.P("Meta");
        if(proof is not {State:"Unavailable",Evidence:"NoScopedSimulationPair",Pre:{Length:64},Post:{Length:64},
                NativeBefore:null,NativeAfter:null} || proof.Pre.Same(proof.Post) ||
           !directByView.TryGetValue(proof.Pre,out var a) || directByView.ContainsKey(proof.Post) ||
           !revisions.TryGetValue((w.T,a.Frame),out var left) || !revisions.TryGetValue((w.T,w.Frame),out var right) ||
           right is not [var tail] || tail.I("Revision")!=0 || Stamp(input,"CapturedAtUtc") is not {} t0 ||
           Stamp(end,"CapturedAtUtc") is not {} t1 || Stamp(tail,"BeganUtc") is not {} begin ||
           Stamp(tail,"Utc") is not {} finish || begin<=t0 || begin>finish || finish<=t1 ||
           t1-begin>TimeSpan.FromMilliseconds(100) || finish-t1>TimeSpan.FromMilliseconds(100) ||
           ClockBasis(right,t1,RevisionFor(right,t1)) is not ("SamplingOverlap" or "AfterCapture") ||
           ReadMovePair(w) is not {Active:true} pair ||
           !int.TryParse(w.Parameters.S("tileIndex"),out int target))return null;
        string clock=begin<=t1?"SamplingOverlap":"AfterCapture";
        int index=RevisionFor(left,t0);
        if(index<0 || index!=a.Snapshot.I("Revision") || !left[index].Equals(a.Snapshot) ||
           a.Frame!=input.I("SandboxFrame") || a.Turn!=w.T || a.Viewer!=w.Seat ||
           a.Width!=input.I("WorldWidth") || a.Height!=input.I("WorldHeight") || a.Scale<=0 ||
           a.Frame>=w.Frame || a.NativeSha256!=Digest(a.Actual.GetRawText()))return null;
        bool Fact(string k,string status)=>facts.Where(r=>r.Stage=="GameEffect" && r.Key=="move_army."+k &&
            r.Turn==w.T && r.Seat==w.Seat && r.Frame==w.Frame && r.Round==w.Round).Take(2).ToArray() is [var c] && c.Status==status;
        if(!Fact("Intent","Match") || !Fact("Position","InTransit") ||
           facts.Any(r=>r.Stage=="GameEffect" && r.Status is not ("Match" or "InTransit")))return null;
        var march=tool.At("Delivery.March");
        if(march.Known() || w.Body.Contains("Observed army ",StringComparison.Ordinal)){
            if(!MarchBody(w,tool,march) || march.P("MarkerPendingAt").Known() ||
               facts.Count(c=>c.Stage=="FeedbackFacts" && c.Key=="move_army.PositionReadings" &&
                 c.Status=="Match" && c.Turn==w.T && c.Round==w.Round && c.Seat==w.Seat && c.Frame==w.Frame)!=1)return null;
        }
        string id=pair.Id;
        J CheckEndpoint(J view,J snap,bool post){
            var m=view.P("Meta");int f=m.I("SandboxFrame");
            if(TravelVersion(snap)!=1 || snap.I("Turn")!=w.T || snap.I("Frame")!=f ||
               snap.S("Game")!=m.S("GameId") || snap.S("Load")!=m.S("LoadId") || snap.I("One")!=a.Scale ||
               view.At("Economy.FixedPointScale").D()!=a.Scale || snap.I("Tiles")!=(long)a.Width*a.Height ||
               Stamp(snap,"BeganUtc") is not {} start || !(Stamp(snap,"Utc")>=start) ||
               snap.List("Seats").Where(z=>z.I("Seat")==w.Seat).Take(2).ToArray() is not [var mine] ||
               !mine.B("IsAlive") || view.P("Military").List("OwnArmies").Where(z=>z.P("ArmyGuid").Value()==id)
                   .Take(2).ToArray() is not [var own])return default;
            var sim=mine.P("Simulation");var army=Identified(sim,"Armies",id);var leg=Identified(sim,"Travel",id);
            var ids=own.List("Units").Select(u=>u.P("UnitGuid").Value()).Order().ToArray();
            if(!sim.Known() || !post && Digest(sim.GetRawText())!=a.NativeSha256 || sim.I("TravelReadback")!=1 || sim.I("Seat")!=w.Seat ||
               !PublishedAt(sim.I("Frame"),f) || !ExactSite(army,own,a.Width,a.Height) ||
               !TravelStamp(leg,own,w.Seat,a.Width,a.Height) ||
               !ids.SequenceEqual(army.List("Units").Select(u=>u.Value()).Order()) ||
               !ids.SequenceEqual(leg.List("Units").Select(u=>u.P("Id").Value()).Order()) ||
               sim.List("Armies").Any(z=>z.P("Id").Value()!=id && z.List("Units").Any(u=>ids.Contains(u.Value()))) ||
               sim.List("Travel").Any(z=>z.P("Id").Value()!=id && z.List("Units").Any(u=>ids.Contains(u.P("Id").Value()))))return default;
            foreach(var unit in leg.List("Units")){
                var shown=own.List("Units").Single(u=>u.P("UnitGuid").Value()==unit.P("Id").Value());
                if(NativeDecimal(unit.P("Movement"),a.Scale)!=shown.P("MovementRatioExact").D())return default;
            }
            return own;
        }
        var first=CheckEndpoint(w.Before,a.Snapshot,false);var last=CheckEndpoint(w.After,tail,true);
        if(!first.Known() || !last.Known() || !TransitMapGap(w,first,last) ||
           !RouteRecorded(first,last,target,w.Seat,a.Width,a.Height))return null;
        int old=first.I("GoToDestinationTileIndex");
        return new(id,first.I("TileIndex"),last.I("TileIndex"),target,last.I("UnitsTotalCount"),
            old<0?"Selected":old==target?"ExistingRouteAdvanced":"Redirected",
            input.I("SeatObservationSequence"),end.I("SeatObservationSequence"),clock,tail.I("Revision"),
            w.Frame+1,(begin-t1).TotalMilliseconds,(finish-t1).TotalMilliseconds,
            pair.Text.EndsWith(TransitMapNote,StringComparison.Ordinal));
    }
}
