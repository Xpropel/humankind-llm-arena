using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    // Diagnostic on DirectResult only. The caller has already bound both AsOf revisions,
    // execution, selected arguments and view hashes. Never changes State or any denominator.
    sealed record PriorMarch(string Army,string Selection,int Origin,int Previous,int Requested,
        int Current,string EndState,string? MatchedReceipt);

    static PriorMarch[]? ExplainPriorMarch(ActionWitness w,SimulationWitness a,SimulationWitness b,TargetAssessment result)
    {
        bool more=w.Kind=="further_actions" && w.Order=="OrderFurtherActions";
        if(!more && (w.Kind!="move_army" || w.Order!="OrderGoTo"))return null;
        var t=w.Primary;var x=w.Before.P("Meta");var y=w.After.P("Meta");
        if(!SuccessfulOrder(t) || t.S("ActionType")!=w.Kind || t.S("OrderType")!=w.Order || t.S("ActionId")=="" ||
            !WitnessPair(a,b,w.T,w.Seat,x.I("SandboxFrame"),w.Frame) || (long)a.Width*a.Height>int.MaxValue ||
            new[]{"GameId","LoadId","BridgeVersion"}.Any(k=>string.IsNullOrWhiteSpace(x.S(k)) || x.S(k)!=y.S(k)) ||
            x.P("SeatObservationSequence").D() is not decimal i || i<1 || !(y.P("SeatObservationSequence").D()>i) ||
            Stamp(x,"CapturedAtUtc") is not {} start || !(Stamp(y,"CapturedAtUtc")>start))return null;
        J? Side(J view,SimulationWitness s){
            var m=view.P("Meta");var raw=s.Snapshot;
            if(m.I("Turn")!=w.T || m.I("SandboxFrame")!=s.Frame || m.I("EmpireIndex")!=w.Seat || !m.B("IsAlive") ||
                m.I("WorldWidth")!=s.Width || m.I("WorldHeight")!=s.Height || !HasRows(view,"UnavailableSections") ||
                view.List("UnavailableSections").Any() || !HasRows(view.P("Military"),"OwnArmies") ||
                raw.I("Turn")!=s.Turn || raw.I("Frame")!=s.Frame || raw.I("Revision")<0 || raw.I("DetailSchema")!=3 ||
                raw.S("Game")!=m.S("GameId") || raw.S("Load")!=m.S("LoadId") || raw.I("One")!=s.Scale ||
                raw.I("Tiles")!=s.Width*s.Height || raw.I("TravelReadback")!=1 || s.Actual.I("TravelReadback")!=1 ||
                Stamp(raw,"BeganUtc") is not {} begin || Stamp(raw,"Utc") is not {} end || begin>end ||
                !(end<=Stamp(m,"CapturedAtUtc")) || raw.List("Seats").Where(q=>q.I("Seat")==w.Seat).ToArray() is not [var own] ||
                own.P("Simulation").ValueKind!=JsonValueKind.Object || Digest(own.P("Simulation").GetRawText())!=s.NativeSha256 ||
                Digest(s.Actual.GetRawText())!=s.NativeSha256)return null;
            return own;
        }
        if(Side(w.Before,a) is not {} early || Side(w.After,b) is not {} late ||
            !(Stamp(a.Snapshot,"Utc")<Stamp(b.Snapshot,"BeganUtc")))return null;
        bool Tied(J player,SimulationWitness s,J side,string id,out string[] ids){
            ids=player.List("Units").Select(u=>u.P("UnitGuid").Value()).Order().ToArray();
            var native=Identified(s.Actual,"Armies",id);var leg=Identified(s.Actual,"Travel",id);
            var own=Identified(side,"OwnArmies",id);
            var members=ids;
            var viewer=s.Frame==a.Frame?w.Before:w.After;
            if(viewer.P("Military").List("OwnArmies").Any(x=>
                 x.P("ArmyGuid").Value()!=id && x.List("Units").Any(u=>members.Contains(u.P("UnitGuid").Value()))) ||
               s.Actual.List("Armies").Any(x=>x.P("Id").Value()!=id && x.List("Units").Any(u=>members.Contains(u.Value()))) ||
               s.Actual.List("Travel").Any(x=>x.P("Id").Value()!=id && x.List("Units").Any(u=>members.Contains(u.P("Id").Value()))) ||
               side.List("OwnArmies").Any(x=>x.P("Id").Value()!=id && x.List("Members").Any(u=>members.Contains(u.P("Id").Value()))))
                return false;
            if(!KnownPosition(ArmyMark(player),s.Width,s.Height,w.Seat) || !player.P("OwnCondition").B("OwnRosterVerified") ||
                ids.Length==0 || !UniquePositive(ids) || player.I("UnitsTotalCount")!=ids.Length ||
                !TravelStamp(leg,player,w.Seat,s.Width,s.Height) || TileOf(native,s)!=player.I("TileIndex") ||
                own.I("TileIndex")!=player.I("TileIndex") || !ids.SequenceEqual(native.List("Units").Select(q=>q.Value()).Order()) ||
                !ids.SequenceEqual(own.List("Members").Select(q=>q.P("Id").Value()).Order()) ||
                !ids.SequenceEqual(leg.List("Units").Select(q=>q.P("Id").Value()).Order()))return false;
            return player.List("Units").All(q=>q.P("MovementRatioExact").D() is decimal mp && mp>=0 && mp<=1 &&
                NativeDecimal(Identified(leg,"Units",q.P("UnitGuid").Value()).P("Movement"),s.Scale)==mp);
        }
        var selected=new List<(J From,J To,int Goal)>();string? message=null;
        if(more){
            if(result is not {State:"Match",Evidence:"OwnRouteContinuationAndMovement"} || Continuations(w) is not {} group)return null;
            selected.AddRange(group.Select(r=>(r.Previous,r.Current,r.X+r.Y*a.Width)));
            if(w.Delivery==null && group.Length<=6 && ContinuationText(w.Body,a.Frame,b.Frame,group,w)==true)
                message="OwnRouteDetails";
        }else{
            if(!MoveSelection(w.Args,w.Parameters,a.Width,a.Height))return null;
            string id=w.Parameters.S("armyGuid");
            J[] Find(J q)=>q.P("Military").List("OwnArmies").Where(z=>z.P("ArmyGuid").Value()==id).ToArray();
            if(Find(w.Before) is not [var first] || Find(w.After) is not [var last])return null;
            selected.Add((first,last,int.Parse(w.Parameters.S("tileIndex"))));
        }
        var facts=new List<PriorMarch>();
        foreach(var (from,to,goal) in selected){
            var l=ArmyMark(from);var r=ArmyMark(to);
            if(l.Moving!=true || l.To<0 || l.To>=a.Width*a.Height || l.Tile==l.To || l.Tile==r.Tile || l.Tile==goal ||
                r.Moving==null || l.Id!=r.Id || !Tied(from,a,early,l.Id,out var left) || !Tied(to,b,late,r.Id,out var right) ||
                !left.SequenceEqual(right))return null;
            string status;
            if(r.Moving==true){
                if(!RouteRecorded(from,to,goal,w.Seat,a.Width,a.Height) ||
                    !more && result is not {State:"InTransit",Evidence:"ConfirmedRouteOnly"})return null;
                status="Active";
                bool SameDetails(){
                    var lines=w.Body.Replace("\r\n","\n").Split('\n');
                    int i=1;
                    if(i<lines.Length && lines[i].StartsWith("Observed army ",StringComparison.Ordinal)){
                        if(!lines[i].StartsWith($"Observed army {l.Id} positions in T{w.T} (sampled, steps between frames may be missing) F{a.Frame} ({l.X},{l.Y}) -> ",StringComparison.Ordinal) ||
                           !lines[i].EndsWith($" F{b.Frame} ({r.X},{r.Y}).",StringComparison.Ordinal))return false;
                        i++;
                    }
                    if(i<lines.Length && (lines[i].StartsWith(SeaHeader,StringComparison.Ordinal) ||
                        lines[i].StartsWith("*[GoTo Note: ",StringComparison.Ordinal)))i++;
                    if(w.Body.Contains("Own order ",StringComparison.Ordinal) && (i>=lines.Length ||
                        w.Body.Split("Own order ").Length!=2 || ReadMovePair(w) is not {} pair || lines[i++]!=pair.Text))return false;
                    return RouteNoticeTail(lines,i);
                }
                if(!more && w.Delivery==null && DeferredMessage(w.Body,from,to,a.Width,a.Height,w.Seat,goal) && SameDetails())
                    message="CurrentPositionAndActiveGoal";
            }else{
                if(to.P("GoToDestinationTileIndex").ValueKind!=JsonValueKind.Null)return null;
                status=r.Tile==goal?"AtTargetEnded":"StoppedShort";
                if(!more && (r.Tile==goal ? result is not {State:"Match",Evidence:"ArmyArrival"} :
                    result is not {State:"NotArrived",Evidence:"DisplacedAndRouteStopped"}))return null;
                if(!more && r.Tile!=goal && w.Delivery==null && ShortTrip(w.Before,w.After,w.Seat,l.Id,goal) is {} trip &&
                    StoppedText(trip,w.Body) is "Complete" or "PositionOnly")message="ReportedStop";
            }
            facts.Add(new(l.Id,more?"Continue":l.To==goal?"Reissue":"Redirect",l.Tile,l.To,goal,r.Tile,status,message));
        }
        return facts.Count>0?facts.ToArray():null;
    }
}
