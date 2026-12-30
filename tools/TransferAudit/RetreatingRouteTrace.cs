using J = System.Text.Json.JsonElement;
using System.Text.Json;
using System.Globalization;
using static Source;

internal sealed partial class Trial
{
    // A retreat flag belongs to the player's roster. Only the motion readings
    // below come from the independent recorder. No historical credit changes.
    sealed record RetreatSample(int Frame,long Observation,int Revision,int Tile,int MinMovementRaw,int MaxMovementRaw);
    sealed record RetreatRead(int Call,int Seat,int Turn,int Round,int OrderIndex,string Army,
        int Goal,int Members,int Horizon,int FinalNodeTurn,int ActionStart,int DestinationTurn,
        bool HasCaution,RetreatSample[] Points,int Scale);
    readonly Dictionary<TargetAssessment,RetreatRead?> retreatReads = new(ReferenceEqualityComparer.Instance);

    static bool RetreatCell(J v, J a, int goal, bool pre)
    {
        var side=v.P("Military"); var cells=v.P("Map").List("ExploredHexTiles");
        string id=a.P("ArmyGuid").Value(); int here=a.I("TileIndex"), width=v.P("Meta").I("WorldWidth");
        if(width<=0 || here<0)return false;
        bool No(J row,string key)=>row.P(key).ValueKind==JsonValueKind.False;
        if (!a.B("IsRetreating") || a.S("State")!="Idle" || !No(a,"IsLocked") || !No(a,"IsAutoExplore") ||
            a.P("NativeBattleIndex").Known() || a.P("ViewerBattleSlot").Known() ||
            !No(a.P("OwnCondition"),"CanFurtherGoToAction") ||
            a.At("OwnCondition.HasGoToAction").ValueKind!=(pre?JsonValueKind.False:JsonValueKind.True) ||
            (pre ? a.P("GoToDestinationTurn").ValueKind!=JsonValueKind.Null || a.P("GoToDestinationTileIndex").ValueKind!=JsonValueKind.Null
                 : a.I("GoToDestinationTileIndex")!=goal || a.I("GoToDestinationTurn") is <0 or int.MaxValue) ||
            !HasRows(side,"VisibleForeignArmies") || !HasRows(side,"OwnSquadrons") ||
            side.I("OwnArmiesTotalCount")!=side.List("OwnArmies").Count() ||
            side.List("OwnArmies").Count(x=>x.I("TileIndex")==here)!=1 ||
            side.List("VisibleForeignArmies").Any(x=>!x.Known() || x.I("TileIndex")==here || x.P("ArmyGuid").Value()==id) ||
            cells.Where(x=>x.I("TileIndex")==here || x.I("Column")==here%width && x.I("Row")==here/width).Take(2).ToArray() is not [var cell] ||
            cell.I("TileIndex")!=here || cell.S("VisibilityState")!="LiveVisible" ||
            cell.P("VisibleArmyGuid").ValueKind!=JsonValueKind.Number || cell.P("VisibleArmyGuid").Value()!=(pre?id:"0") ||
            cells.Count(x=>x.S("VisibilityState")=="LiveVisible" && x.P("VisibleArmyGuid").Value()==id)!=(pre?1:0) ||
            cells.Where(x=>x.I("TileIndex")==goal).Take(2).ToArray() is not [var dest] ||
            dest.S("VisibilityState")!="LiveVisible" || dest.I("Column")!=goal%width || dest.I("Row")!=goal/width ||
            a.List("Units").Any(u=>u.P("MovementRatioExact").D()!=(pre?1m:0m)))return false;
        var members=a.List("Units").Select(x=>x.P("UnitGuid").Value()).ToHashSet();
        return !side.List("OwnSquadrons").Any(s=>!HasRows(s,"Units") ||
            s.List("Units").Any(u=>!PositiveId(u.P("UnitGuid").Value()) || members.Contains(u.P("UnitGuid").Value())));
    }

    // The count of curiosity pins is syntax only. It does not prove any collectible.
    static bool? RetreatCaution(ActionWitness w,MovePairFact pair,J a,J b)
    {
        if (a.P("MovementSpeed").D() is not decimal n || n<=0 || n>int.MaxValue ||
            n!=decimal.Truncate(n) || b.P("MovementSpeed").D()!=n || b.I("TerritoryIndex")<0 ||
            w.Before.At("Map.ExploredTileCount").D() is not decimal first || first<0 ||
            w.After.At("Map.ExploredTileCount").D() is not decimal last || last<first ||
            last>int.MaxValue || first!=decimal.Truncate(first) || last!=decimal.Truncate(last))return null;
        int speed=(int)n;
        string prefix=FormattableString.Invariant($"Army `{pair.Id}` now at `{pair.At}` in Terr#{b.I("TerritoryIndex")} (MP=`0.0/{speed}.0` (`0%`) [Observed MP {speed} -> 0. Base terrain costs alone may differ from the actual path. Check map_route before movement.], MultiTurnGoTo=`{pair.Goal}`, NewlyRevealedHexes=`+{(int)(last-first)}`, LiveCuriosityPins=`");
        string stop="`) Destination "+pair.Goal+" remains active. Arrival is unconfirmed. Read your army again before issuing another order.";
        string caution=FormattableString.Invariant($" At F{w.Frame} your roster shows IsRetreating=true and GoTo active. No army flag on the reported tile. Recheck map_hex(x={b.I("Column")},y={b.I("Row")}) before targeting.") +
            " Next turn check position and continue_routes in view_panel(tab=\"military\"). DestinationTurn alone cannot confirm progress.";
        string vm=w.Primary.S("VerificationMessage");
        if (w.Body!="SUCCESS: "+vm || vm.Contains('\r') || vm.Split('\n') is not [var head,var march,var lastLine] ||
            !march.StartsWith("Observed army "+pair.Id+" positions in ",StringComparison.Ordinal) || lastLine!=pair.Text ||
            !head.StartsWith(prefix,StringComparison.Ordinal))return null;
        int at=head.IndexOf(stop,StringComparison.Ordinal);
        if (at<=prefix.Length || !int.TryParse(head.AsSpan(prefix.Length,at-prefix.Length),NumberStyles.None,
                CultureInfo.InvariantCulture,out int pins))return null;
        string baseline=prefix+pins.ToString(CultureInfo.InvariantCulture)+stop;
        return head==baseline ? false : head==baseline+caution ? true : null;
    }

    RetreatRead? ReadRetreatingMove(ActionWitness w,J order,J tool,TargetAssessment target,TransitLeg leg,Check[] facts)
    {
        var req=w.Args;var d=tool.P("Delivery");var march=d.P("March");
        if (leg.Change!="Selected" || leg.From==leg.To || leg.To==leg.Target || w.Phase!=1 ||
            w.Delivery!=null || w.Primary.S("PathResultStatus")!="Success" || order.S("PathResultStatus")!="Success" ||
            order.S("VerificationMessage")!=w.Primary.S("VerificationMessage") ||
            d.P("MovementAlert").Known() || d.P("OrderText").Known() || d.P("SeaForecast").Known() ||
            req.ValueKind!=JsonValueKind.Object || w.Parameters.ValueKind!=JsonValueKind.Object || !UniqueKeys(req) || req.EnumerateObject().Count()!=4 || w.Parameters.EnumerateObject().Count()!=3 ||
            req.P("armyId").ValueKind!=JsonValueKind.String || req.S("armyId")!=leg.Army ||
            new[]{"x","y","maxTurns"}.Any(k=>req.P(k).ValueKind!=JsonValueKind.Number || !req.P(k).TryGetInt32(out _)) ||
            req.I("maxTurns")<=1 || target.Pre==null || target.Post==null ||
            !directByView.TryGetValue(target.Pre,out var first) || !directByView.TryGetValue(target.Post,out var last) ||
            ReadMovePair(w) is not {Active:true} pair || !MarchBody(w,tool,march) || march.P("MarkerPendingAt").Known() ||
            facts.Count(x=>x.Stage=="FeedbackFacts" && x.Key=="move_army.PositionReadings" && x.Status=="Match" &&
                x.Turn==w.T && x.Seat==w.Seat && x.Round==w.Round && x.Frame==w.Frame)!=1)return null;
        J Army(J view)=>view.P("Military").List("OwnArmies").FirstOrDefault(x=>x.P("ArmyGuid").Value()==leg.Army);
        var a=Army(w.Before);var b=Army(w.After);
        if(!RetreatCell(w.Before,a,leg.Target,true) || !RetreatCell(w.After,b,leg.Target,false) ||
            RetreatCaution(w,pair,a,b) is not bool notice)return null;
        var points=march.List("Positions").ToArray();
        var rows=new List<RetreatSample>();
        int? turns=null,start=null;
        DateTimeOffset? prior=null;
        string[] units=a.List("Units").Select(x=>x.P("UnitGuid").Value()).Order().ToArray();
        if(first.Width<=0 || first.Scale<=0 || !UniquePositive(units) || units.Length!=leg.Members || first.Scale!=last.Scale)return null;
        foreach(var p in points){
            int frame=p.I("Frame"),tile=p.I("Tile");
            if(Stamp(p,"CapturedAtUtc") is not {} captured || !revisions.TryGetValue((w.T,frame),out var samples))return null;
            int rev=RevisionFor(samples,captured);
            if(rev<0)return null;
            var sample=samples[rev];
            if(sample.S("Game")!=game || sample.S("Load")!=load || sample.I("Revision")!=rev ||
                sample.I("One")!=first.Scale || sample.I("RouteTimeReadback")!=1 ||
                Stamp(sample,"BeganUtc") is not {} began || Stamp(sample,"Utc") is not {} end ||
                began>end || end>captured || prior.HasValue && began<=prior.Value ||
                ValidateMarchPoint(sample,march,p)!="Match" ||
                sample.List("Seats").Where(s=>s.I("Seat")==w.Seat).Take(2).ToArray() is not [var seat] ||
                !seat.B("IsAlive"))return null;
            var sim=seat.P("Simulation");
            var route=Identified(sim,"Travel",leg.Army); var raw=Identified(seat,"OwnArmies",leg.Army);
            var stack=Identified(sim,"Armies",leg.Army);
            if(sim.I("RouteTimeReadback")!=1 || stack.I("Column")!=tile%first.Width || stack.I("Row")!=tile/first.Width ||
                !units.SequenceEqual(stack.List("Units").Select(x=>x.Value()).Order()) ||
                !units.SequenceEqual(raw.List("Members").Select(x=>x.P("Id").Value()).Order()) ||
                !units.SequenceEqual(route.List("Units").Select(x=>x.P("Id").Value()).Order()))return null;
            int min=first.Scale,max=0;
            foreach(string uid in units){
                var member=Identified(raw,"Members",uid);var mobile=Identified(route,"Units",uid);
                if(member.P("MovementRaw").ValueKind!=JsonValueKind.Number || !member.P("MovementRaw").TryGetInt32(out var mp) ||
                    mobile.P("Movement").ValueKind!=JsonValueKind.Number || !mobile.P("Movement").TryGetInt32(out var path) ||
                    mp!=path || mp<0 || mp>first.Scale)return null;
                min=Math.Min(min,mp);max=Math.Max(max,mp);
            }
            if(frame==first.Frame && (tile!=leg.From || min!=first.Scale || Digest(sim.GetRawText())!=first.NativeSha256 ||
                raw.P("TargetTile").D()!=-1 || raw.P("RouteTurn").D()!=-1 || route.P("Active").ValueKind!=JsonValueKind.False ||
                route.P("Destination").ValueKind!=JsonValueKind.Null))return null;
            if(frame==last.Frame){
                if(tile!=leg.To || max!=0 || Digest(sim.GetRawText())!=last.NativeSha256 ||
                    !route.B("Active") || route.I("Destination")!=leg.Target || raw.I("TargetTile")!=leg.Target ||
                    RouteClock(route) is not int clock || clock!=raw.I("RouteTurn") || clock!=b.I("GoToDestinationTurn"))return null;
                turns=route.I("FinalNodeTurn");start=route.I("ActionStart");
            }
            rows.Add(new(frame,p.P("Observation").GetInt64(),rev,tile,min,max));
            prior=captured;
        }
        int ix=Array.IndexOf(orders,order);
        if(ix<0 || turns==null || start==null)return null;
        return new(tool.I("ProviderCallSequence"),w.Seat,w.T,w.Round,ix,leg.Army,leg.Target,leg.Members,
            req.I("maxTurns"),turns.Value,start.Value,b.I("GoToDestinationTurn"),notice,rows.ToArray(),first.Scale);
    }

    object RetreatingMoveReport()
    {
        var rows=new List<object>();
        foreach(var (t,c) in retreatReads){
            if(c==null || MatchTransitOrder(c.OrderIndex,c.Army) is not {} leg || !ReferenceEquals(leg.Target,t) ||
                leg.Result.Sequence!=c.Call || leg.Result.Seat!=c.Seat || leg.Result.Turn!=c.Turn || leg.Result.Round!=c.Round ||
                leg.Result.Issues!=0 || !VerifiedPair(leg.Result.Before,leg.Result.After) || !ZeroExclusions(leg.Result.Before,leg.Result.After) ||
                LinkedRouteReceipt(leg) is not {Leading:0,Trailing:0,ClockChars:0} r ||
                r.SignedChars!=9+orders[c.OrderIndex].S("VerificationMessage").Length)continue;
            rows.Add(new{c.Turn,c.Seat,c.Round,c.Call,r.Receiver,r.Slot,r.Count,r.SignedChars,c.Army,c.Members,c.Goal,
                c.Horizon,c.DestinationTurn,c.FinalNodeTurn,c.ActionStart,c.Scale,c.Points,
                PlayerRetreatFlag="TrueAtBothEndpoints",NativeRetreatVerified=false,
                Marker="OwnThenVisibleZero",ContinuationAtEnd=false,ActiveAtEnd=true,
                Caution=c.HasCaution?"ExactScopedCaution":"AbsentInSignedBody",FullBodyReceived=true,
                OriginalSpecificFeedback=Specific(leg.Result),ArrivalVerified=false});
        }
        return new{DiagnosticOnly=true,ScoreCredit=0,HistoricalChanges=0,
            Scope="Viewer flag and endpoint map markers only. Independent sampled positions and destination counter. No pin verification, cause, future ETA, follow-up, occupancy or arrival inferred.",Rows=rows};
    }
}
