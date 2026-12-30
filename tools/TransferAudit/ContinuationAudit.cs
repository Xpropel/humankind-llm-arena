using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    // A continuation order advances all selected routes. It issues no end
    // turn and must never count as arrival at the original destination.
    sealed record Continuation(string Id,J Previous,J Current,int X,int Y,bool Active,bool AtSite,bool Spent);
    // Only a single continuing own formation, originally marked on the live
    // map. An absent final marker cannot establish occupancy or route closure.
    static bool AtListedCell(ActionWitness w,J from,J to,bool flagAtEnd=false)
    {
        var a=w.Before.P("Meta");var b=w.After.P("Meta");string id=from.P("ArmyGuid").Value();
        bool Live(J v,J army,bool first){
            var map=v.P("Map");var own=v.P("Military").List("OwnArmies");
            var cells=map.List("ExploredHexTiles").ToArray();
            int tile=army.I("TileIndex");
            return map.B("HexTilesIncluded") && !v.At("Meta.WorldSeed").Known() &&
                own.Count(x=>x.I("TileIndex")==tile)==1 &&
                cells.Where(c=>c.I("TileIndex")==tile).Take(2).ToArray() is [var here] &&
                here.S("VisibilityState")=="LiveVisible" && UniqueKeys(here) &&
                here.I("Column")==army.I("Column") && here.I("Row")==army.I("Row") &&
                here.P("VisibleArmyGuid").ValueKind==JsonValueKind.Number &&
                here.P("VisibleArmyGuid").Value()==(first?id:"0") &&
                cells.Count(c=>c.S("VisibilityState")=="LiveVisible" && c.P("VisibleArmyGuid").Value()==id)==(first?1:0);
        }
        return w.Primary.I("OutcomeKind")==1 && IsReadyFlag(a,"WorldWrap") &&
            a.P("WorldWrap").ValueKind==b.P("WorldWrap").ValueKind &&
            Stamp(a,"CapturedAtUtc") is {} initial && initial!=default && Stamp(b,"CapturedAtUtc")>initial &&
            Live(w.Before,from,true) && Live(w.After,to,flagAtEnd);
    }
    static Continuation[]? Continuations(ActionWitness w)
    {
        var p=w.Parameters;var arg=w.Args;J t=w.Primary;var a=w.Before.P("Meta");var b=w.After.P("Meta");
        int width=a.I("WorldWidth"),height=a.I("WorldHeight");
        if(w.Kind!="further_actions" || w.Order!="OrderFurtherActions" || !SuccessfulOrder(t) ||
            t.S("ActionType")!=w.Kind || t.S("OrderType")!=w.Order || t.S("ActionId")=="" ||
            !UniqueKeys(arg) || !UniqueKeys(p) || arg.ValueKind!=JsonValueKind.Object || p.ValueKind!=JsonValueKind.Object ||
            arg.EnumerateObject().Count()!=2 || p.EnumerateObject().Count()!=2 || arg.S("op")!="continue_routes" ||
            width<1 || height<1 || w.T<=0 || w.Seat<0 || a.I("SandboxFrame")<0 || b.I("SandboxFrame")!=w.Frame ||
            a.I("SandboxFrame")>=w.Frame || a.P("SeatObservationSequence").D() is not decimal sequence ||
            sequence<1 || !(b.P("SeatObservationSequence").D()>sequence) ||
            new[]{"GameId","LoadId","BridgeVersion"}.Any(k=>string.IsNullOrWhiteSpace(a.S(k)) || a.S(k)!=b.S(k)) ||
            new[]{a,b}.Any(m=>m.I("WorldWidth")!=width || m.I("WorldHeight")!=height || m.I("Turn")!=w.T ||
                m.I("EmpireIndex")!=w.Seat || !m.B("IsAlive")) ||
            new[]{w.Before,w.After}.Any(v=>!HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
                !HasRows(v.P("Military"),"OwnArmies")))return null;
        var early=w.Before.P("Military").List("OwnArmies").ToArray();var later=w.After.P("Military").List("OwnArmies").ToArray();
        if(new[]{early,later}.Any(items=>!UniquePositive(items.Select(x=>x.P("ArmyGuid").Value()).ToArray()) ||
            items.Any(x=>x.I("OwnerEmpireIndex")!=w.Seat)) || early.Any(x=>!IsReadyFlag(x.P("OwnCondition"),"HasGoToAction") ||
                x.P("OwnCondition").B("HasGoToAction") && !IsReadyFlag(x.P("OwnCondition"),"CanFurtherGoToAction")))return null;
        var selected=early.Where(x=>x.P("OwnCondition").B("HasGoToAction") && x.P("OwnCondition").B("CanFurtherGoToAction"))
            .OrderBy(x=>x.P("ArmyGuid").Value().Length).ThenBy(x=>x.P("ArmyGuid").Value(),StringComparer.Ordinal).ToArray();
        if(selected.Length==0 || p.S("armyIds")!=string.Join(",",selected.Select(x=>x.P("ArmyGuid").Value())) ||
            arg.S("armyIds")!=p.S("armyIds") || p.S("origins")!=string.Join(",",selected.Select(x=>x.P("TileIndex").Value())))return null;
        string[] Roster(J formation)=>formation.List("Units").Select(u=>u.P("UnitGuid").Value()).Order().ToArray();
        var results=new List<Continuation>();
        foreach(var from in selected){
            var left=ArmyMark(from);
            if(!KnownPosition(left,width,height,w.Seat) || left.To<0 || left.To>=(long)width*height || left.Tile==left.To ||
                later.Where(x=>x.P("ArmyGuid").Value()==left.Id).ToArray() is not [var to] ||
                new[]{from,to}.Any(x=>!HasRows(x,"Units") || !x.P("OwnCondition").B("OwnRosterVerified") ||
                    x.I("UnitsTotalCount")<1 || x.I("UnitsTotalCount")!=x.List("Units").Count()) ||
                !UniquePositive(Roster(from)) || !Roster(from).SequenceEqual(Roster(to)) ||
                early.Any(x=>x.P("ArmyGuid").Value()!=left.Id && Roster(x).Intersect(Roster(from)).Any()) ||
                later.Any(x=>x.P("ArmyGuid").Value()!=left.Id && Roster(x).Intersect(Roster(to)).Any()) ||
                to.At("OwnCondition.CanFurtherGoToAction").ValueKind!=JsonValueKind.False)return null;
            var right=ArmyMark(to);
            if(!KnownPosition(right,width,height,w.Seat) || right.Moving==null)return null;
            if(right.Moving==true && right.Tile==left.To){
                if(selected.Length!=1 || right.To!=left.To || !AtListedCell(w,from,to))return null;
            }else if(right.Moving==true ? !RouteRecorded(from,to,left.To,w.Seat,width,height) || left.Tile==right.Tile :
                    to.P("GoToDestinationTileIndex").ValueKind!=JsonValueKind.Null)return null;
            bool spent=to.List("Units").All(x=>x.P("MovementRatioExact").D()==0 && x.P("MovementRatio").D()==0);
            results.Add(new(left.Id,from,to,left.To%width,left.To/width,right.Moving.Value,right.Tile==left.To,spent));
        }
        return results.ToArray();
    }
    // A different army or an extra movement assertion cannot be an innocuous panel alert.
    static bool RouteNoticeTail(string[] lines,int start){
        if(start>=lines.Length)return true;
        string rest="\n"+string.Join("\n",lines.Skip(start));
        return rest.StartsWith("\n- **",StringComparison.Ordinal) && EnvelopeNotice(rest,false) &&
            !new[]{"armyId=","army ","Own routes F","route ended","active route","still active","arrived","arrival",
                   "moved","movement left","stayed","reached","Own research F"}
             .Any(k=>rest.Contains(k,StringComparison.OrdinalIgnoreCase));
    }
    static string? StoppedRouteRecheck(ActionWitness w,Continuation[] rows)
    {
        var m=w.Before.P("Meta");var n=w.After.P("Meta");
        if(rows.Length is <2 or >6 || !rows.Any(r=>r.Active && !r.AtSite) ||
           rows.Where(r=>!r.Active && !r.AtSite).ToArray() is not [var shortStop] ||
           !PositiveId(m.P("EmpireGuid").Value()) || !SameData(m.P("EmpireGuid"),n.P("EmpireGuid")) ||
           !Version.TryParse(m.S("BridgeVersion"),out var v) || v<new Version(0,6,20) ||
           shortStop.Previous.I("TileIndex")==shortStop.Current.I("TileIndex") ||
           shortStop.Current.P("GoToDestinationTurn").ValueKind!=JsonValueKind.Null ||
           new[]{shortStop.Previous,shortStop.Current}.Any(x=>x.P("IsLocked").ValueKind!=JsonValueKind.False ||
               x.P("IsRetreating").ValueKind!=JsonValueKind.False || x.P("IsAutoExplore").ValueKind!=JsonValueKind.False ||
               x.At("OwnCondition.IsLockedByBattle").ValueKind!=JsonValueKind.False) ||
           !AtListedCell(w,shortStop.Previous,shortStop.Current,true))return null;
        return shortStop.Id;
    }
    static bool? ContinuationText(string body,int start,int end,Continuation[] rows,ActionWitness? w=null)
    {
        string head="SUCCESS: The selected routes advanced or ended for "+string.Join(",",rows.Select(x=>x.Id))+". No end-turn order was submitted.";
        var lines=body.Replace("\r\n","\n").Split('\n');
        if(lines[0]!=head || body.Split("No end-turn order was submitted.").Length!=2 || start<0 || start>=end)return false;
        if(!body.Contains("Own routes F") && !body.Contains("destination not reached") && !body.Contains("route ended.") &&
            !body.Contains("Route ended away"))return null;
        string? actor=null;
        if(body.Contains("continue_routes cannot resume",StringComparison.Ordinal)){
            if(w==null || (actor=StoppedRouteRecheck(w,rows))==null ||
               body.Split("continue_routes cannot resume").Length!=2 || body.Split("actions:army:").Length!=2)return false;
        }
        string Detail(Continuation r){
            var a=ArmyMark(r.Previous);var b=ArmyMark(r.Current);
            string result=r.Active && r.AtSite?
                "Own roster at the listed tile. No matching map flag. GoTo remains active. No further step available now. "+
                $"Recheck view_panel(tab=\"military\") and map_hex(x={b.X},y={b.Y}) before reissuing. No follow-up action confirmed.":
                r.Active?"Route still active, destination not reached.":r.AtSite?"At destination, route ended.":
                "Route ended away from its destination.";
            return $"armyId={r.Id} ({a.X},{a.Y}) -> ({b.X},{b.Y}), destination ({r.X},{r.Y}). {result}"+
                (r.Spent?" All units have 0 movement left.":"")+
                (r.Id==actor?$" continue_routes cannot resume this army. Recheck view_panel(tab=\"military\",targetId=\"actions:army:{r.Id}\").":"");
        }
        string expected=$"Own routes F{start} -> F{end} | "+string.Join(" | ",rows.Take(6).Select(Detail))+
            (rows.Length>6?" Check the military panel for the other armies.":"");
        // Only the optional same-frame research line and a distinct host alert may follow.
        // Investment amounts still require ScienceReceipts' independent evidence.
        int tail=2;
        if(lines.Length>2 && lines[2].StartsWith("Own research F",StringComparison.Ordinal)){
            const string n=@"[0-9]+(?:\.[0-9]+)?(?:E[+-][0-9]+)?";
            string prefix=$"Own research F{start} -> F{end} | [0] ";
            if(!lines[2].StartsWith(prefix,StringComparison.Ordinal) || lines[2].Length>512 ||
               !System.Text.RegularExpressions.Regex.IsMatch(lines[2][prefix.Length..],
                 @"\A[A-Za-z][A-Za-z0-9_]{0,99} "+n+"/"+n+" -> "+n+"/"+n+@" Science \(\+"+n+@"\)\. Cause unknown\.\z",
                 System.Text.RegularExpressions.RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1)))return false;
            tail++;
        }
        if(!RouteNoticeTail(lines,tail))return false;
        return lines.Length>1 && lines[1]==expected && body.Split("Own routes F").Length==2 &&
            new[]{"destination (","0 movement left.","destination not reached.","route ended.","Route ended away"}
                .All(k=>body.Split(k).Length==expected.Split(k).Length);
    }
    void CheckContinuation(ActionWitness w,J tool)
    {
        var rows=Continuations(w);
        bool retained=rows is [{Active:true,AtSite:true}];
        if(retained && (!UniqueKeys(tool) || tool.S("ToolName")!="army_upkeep" || !tool.B("Succeeded") ||
            tool.S("ToolCallId")!=w.Primary.S("ActionId") || tool.S("ReceiptId")=="" || tool.I("Turn")!=w.T ||
            tool.I("EmpireIndex")!=w.Seat || tool.I("Round")!=w.Round || tool.I("OrderRows")!=1 || tool.I("VerifiedActions")!=1 ||
            tool.P("PendingVerification").ValueKind!=JsonValueKind.False || tool.S("ArgumentsJson").Trim()!=w.Args.GetRawText() ||
            !DraftCancellationClock(tool,w.Before,w.After)))rows=null;
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,retained?"OwnRosterAtListedTileGoToActive":"SelectedRoutesAndStatus","yes",rows==null?"no":"yes",
            rows==null?"UnboundContinuation":null);
        if(rows==null)return;
        var sent=ContinuationText(w.Body,w.Before.P("Meta").I("SandboxFrame"),w.Frame,rows,w);
        bool recheck=w.Body.Contains("continue_routes cannot resume",StringComparison.Ordinal);
        if((retained || recheck) && sent==true){
            string ticket="SUCCESS: "+w.Primary.S("VerificationMessage");
            if(recheck && (!DraftCancellationClock(tool,w.Before,w.After) || !UniqueKeys(tool) ||
                tool.S("ToolCallId")!=w.Primary.S("ActionId") || tool.S("ReceiptId")=="" || tool.S("ToolName")!="army_upkeep" ||
                tool.I("OrderRows")!=1 || tool.I("VerifiedActions")!=1 || !tool.B("Succeeded") ||
                tool.P("PendingVerification").ValueKind!=JsonValueKind.False || tool.S("ArgumentsJson").Trim()!=w.Args.GetRawText() ||
                tool.I("Turn")!=w.T || tool.I("EmpireIndex")!=w.Seat || tool.I("Round")!=w.Round) ||
                VerifiedBody(tool.P("Delivery"),w.Body)!=w.Body || !siteReceiptCalls.TryGetValue(tool,out int recipient) ||
                recipient<=tool.I("ProviderCallSequence") || ContinuationText(ticket,w.Before.P("Meta").I("SandboxFrame"),w.Frame,rows,w)!=true ||
                w.Body!=ticket && !w.Body.StartsWith(ticket+"\n",StringComparison.Ordinal)){
                CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"RoutePositionsDestinationAndStatus","exact","no",w.Delivery??"Unverified");
                return;
            }
        }
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"RoutePositionsDestinationAndStatus","exact",sent==true?"exact":"no",
            w.Delivery??(sent==null?"RouteSummaryOnly":rows.Length>6?"LimitedGroup":null));
    }
    // The original goal and both positions are known. The post-sample
    // does not publish its active endpoint. Never synthesize a destination.
    static bool ActiveWithoutGoal(ActionWitness w,Continuation leg,SimulationWitness a,SimulationWitness b)
    {
        if(!(Stamp(w.Before.P("Meta"),"CapturedAtUtc")<Stamp(b.Snapshot,"BeganUtc")))return false;
        foreach(bool last in new[]{false,true}){
            var s=last?b:a;var v=last?w.After:w.Before;var actor=last?leg.Current:leg.Previous;
            var m=v.P("Meta");var raw=s.Snapshot;var sim=s.Actual;string id=leg.Id;
            if(raw.S("Game")!=m.S("GameId") || raw.S("Load")!=m.S("LoadId") ||
                raw.I("Frame")!=s.Frame || raw.I("Turn")!=s.Turn || raw.I("One")!=s.Scale ||
                raw.I("Tiles")!=(long)s.Width*s.Height || raw.I("DetailSchema")!=3 || raw.I("Revision")<0 ||
                raw.I("TravelReadback")!=1 || sim.I("TravelReadback")!=1 || sim.I("RouteTimeReadback")!=1 ||
                !(Stamp(raw,"BeganUtc")<=Stamp(raw,"Utc") && Stamp(raw,"Utc")<=Stamp(m,"CapturedAtUtc")) ||
                raw.List("Seats").Where(x=>x.I("Seat")==s.Viewer).ToArray() is not [var side] ||
                !side.P("Simulation").Known() || Digest(side.P("Simulation").GetRawText())!=s.NativeSha256 ||
                Digest(sim.GetRawText())!=s.NativeSha256)return false;
            var unit=Identified(sim,"Armies",id);var route=Identified(sim,"Travel",id);var own=Identified(side,"OwnArmies",id);
            var ids=Travellers149(actor);
            if(!ExactSite(unit,actor,s.Width,s.Height) || !ExactSite(route,actor,s.Width,s.Height) ||
                own.I("TileIndex")!=actor.I("TileIndex") || unit.S("State")=="" || unit.S("State")!=actor.S("State") ||
                route.I("Viewer")!=w.Seat || !route.B("Active") || !ids.SequenceEqual(unit.List("Units").Select(u=>u.Value()).Order()) ||
                !ids.SequenceEqual(own.List("Members").Select(u=>u.P("Id").Value()).Order()) ||
                !ids.SequenceEqual(route.List("Units").Select(u=>u.P("Id").Value()).Order()) ||
                sim.List("Armies").Any(x=>x.P("Id").Value()!=id && x.List("Units").Any(u=>ids.Contains(u.Value()))) ||
                side.List("OwnArmies").Any(x=>x.P("Id").Value()!=id && x.List("Members").Any(u=>ids.Contains(u.P("Id").Value()))) ||
                sim.List("Travel").Any(x=>x.P("Id").Value()!=id && x.List("Units").Any(u=>ids.Contains(u.P("Id").Value()))))return false;
            if(last ? !MissingTravelEndpoint(route) || route.P("FinalNodeTurn").ValueKind!=JsonValueKind.Null ||
                route.P("ActionStart").ValueKind!=JsonValueKind.Null :
                !TravelStamp(route,actor,w.Seat,s.Width,s.Height) || RouteClock(route)==null)return false;
            foreach(var member in actor.List("Units")){
                var reading=Identified(route,"Units",member.P("UnitGuid").Value());
                if(member.P("MovementRatioExact").D() is not decimal mp || mp<0 || mp>1 ||
                    NativeDecimal(reading.P("Movement"),s.Scale)!=mp)return false;
            }
        }
        return true;
    }
    static TargetAssessment ContinuationTarget(ActionWitness w,SimulationWitness a,SimulationWitness b)
    {
        if(Continuations(w) is not {} rows || !WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) ||
            a.Width!=w.Before.P("Meta").I("WorldWidth") || a.Height!=w.Before.P("Meta").I("WorldHeight"))
            return Unread("UnboundContinuation");
        if(new[]{a,b}.Any(x=>x.Actual.I("TravelReadback")!=1 || !HasRows(x.Actual,"Travel")))return Unread("NoTravelChannel");
        if(rows is [{Active:true,AtSite:true} retained]){
            return ActiveWithoutGoal(w,retained,a,b)?new("ContextOnly","ListedTileActiveWithoutNativeDestination"):
                Unread("NoBoundActiveAtTarget");
        }
        bool Align(SimulationWitness s,J army,string id){
            var route=Identified(s.Actual,"Travel",id);var roster=army.List("Units").ToArray();
            if(!route.Known() || !TravelStamp(route,army,w.Seat,s.Width,s.Height) || !HasRows(route,"Units") ||
               roster.Length!=route.List("Units").Count() ||
               s.Actual.List("Travel").Any(leg=>leg.P("Id").Value()!=id && leg.List("Units")
                 .Any(u=>roster.Any(member=>member.P("UnitGuid").Value()==u.P("Id").Value()))))return false;
            return roster.All(x=>x.P("MovementRatioExact").D() is decimal mp && mp>=0 && mp<=1 &&
                route.List("Units").Where(u=>u.P("Id").Value()==x.P("UnitGuid").Value()).ToArray() is [var native] &&
                NativeDecimal(native.P("Movement"),s.Scale)==mp);
        }
        return Observed(rows.All(r=>Align(a,r.Previous,r.Id) && Align(b,r.Current,r.Id)),"OwnRouteContinuationAndMovement");
    }
}
