using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    // These facts live in this audit only. The wire suffix is deliberately NOT qualified.
    sealed record NextMoveOffer(int Slot,int Count,int SignedChars,int UncheckedTailChars,string Menu);
    sealed record MovePostWindow(TargetAssessment Target,bool CanFurther,int? PreviousTurn,int? DestinationTurn,NextMoveOffer? Next=null);
    readonly Dictionary<J,MovePostWindow?> routeMenuWindows=[];

    // A hidden path status is not a failure. A disclosed negative status, or a target
    // field reserved for engagement orders, contradicts this plain OrderGoTo.
    static bool PlainOfferTicket(J order)=>ApproachPath(order)!="Mismatch" &&
        !order.P("SubmittedTargetTile").Known() && !order.P("SubmittedTargetKind").Known() &&
        !order.P("SubmittedVisibleSettlement").Known() && !order.P("EngagementReceipt").Known();

    // Rebuild the two single-command PlayerOrderObservation selections from the
    // exact player views used in TransitMotion. Never select a peer by destination.
    static J OfferArmy(J tool,TransitLeg leg,J view,bool last)
    {
        var edge=tool.P("Observation").P(last?"Returned":"Input");
        if(!PositiveId(leg.Army) || tool.S("TargetKey")!=leg.Army ||
           edge.List("Selections").Take(2).ToArray() is not [var selection] ||
           selection.S("ActionId")!=tool.S("ToolCallId") || selection.List("Armies").Take(2).ToArray() is not [var mark] ||
           view.P("Military").List("OwnArmies").Where(a=>a.P("ArmyGuid").Value()==leg.Army).Take(2).ToArray() is not [var actor] ||
           actor.I("OwnerEmpireIndex")!=tool.I("EmpireIndex") || actor.I("TileIndex")!=(last?leg.To:leg.From) ||
           actor.P("ArmyGuid").ValueKind!=JsonValueKind.Number || actor.S("State")=="" || !IsReadyFlag(actor,"IsLocked") ||
           new[]{"ArmyGuid","TileIndex","State","IsLocked","GoToDestinationTileIndex","GoToDestinationTurn"}.Any(k=>
               actor.P(k).ValueKind==JsonValueKind.Undefined || mark.P(k).ValueKind!=actor.P(k).ValueKind ||
               !SameData(actor.P(k),mark.P(k))))return default;
        var crew=actor.List("Units").Select(x=>x.P("UnitGuid")).ToArray();
        var ids=mark.List("Members").ToArray();
        if(leg.Members<=0 || crew.Length!=leg.Members || ids.Length!=leg.Members ||
           !UniquePositive(crew.Select(x=>x.Value())) || crew.Any(x=>x.ValueKind!=JsonValueKind.Number) ||
           ids.Any(x=>x.ValueKind!=JsonValueKind.Number) || !crew.Select(x=>x.Value()).SequenceEqual(ids.Select(x=>x.Value())))return default;
        var c=actor.P("OwnCondition");int goal=actor.I("GoToDestinationTileIndex");
        if(!IsReadyFlag(c,"HasGoToAction") || !IsReadyFlag(c,"CanFurtherGoToAction") ||
           actor.P("GoToDestinationTurn").ValueKind!=JsonValueKind.Null && actor.I("GoToDestinationTurn") is (<0 or int.MaxValue))return default;
        bool active=c.B("HasGoToAction");
        if(active ? goal<0 || goal==actor.I("TileIndex") : c.B("CanFurtherGoToAction") ||
           actor.P("GoToDestinationTileIndex").ValueKind!=JsonValueKind.Null ||
           actor.P("GoToDestinationTurn").ValueKind!=JsonValueKind.Null)return default;
        if(last ? !active || goal!=leg.Target : leg.Change!=(!active?"Selected":goal==leg.Target?"ExistingRouteAdvanced":"Redirected"))return default;
        return actor;
    }

    // The root own-army projection is a consistency veto, not an extra independent sample.
    static bool OfferProjection(TransitPoint point,string id,int? playerCounter)
    {
        var s=point.Source;
        if(s.Snapshot.I("RouteTimeReadback")!=1 || s.Actual.I("RouteTimeReadback")!=1 ||
           s.Snapshot.List("Seats").Where(x=>x.I("Seat")==s.Viewer).Take(2).ToArray() is not [var seat] ||
           !seat.B("IsAlive"))return false;
        var raw=Identified(seat,"OwnArmies",id);var route=Identified(s.Actual,"Travel",id);
        if(raw.I("TileIndex")!=point.At || !point.Roster.SequenceEqual(raw.List("Members").Select(x=>x.P("Id").Value()).Order()) ||
           seat.List("OwnArmies").Any(a=>a.P("Id").Value()!=id && a.List("Members").Any(u=>point.Roster.Contains(u.P("Id").Value()))) ||
           point.Roster.Any(unit=>Identified(raw,"Members",unit).P("MovementRaw").ValueKind!=JsonValueKind.Number ||
              !SameData(Identified(raw,"Members",unit).P("MovementRaw"),Identified(route,"Units",unit).P("Movement"))))return false;
        if(point.Destination==null)return raw.P("TargetTile").D()==-1 && raw.P("RouteTurn").D()==-1 &&
            !route.P("FinalNodeTurn").Known() && !route.P("ActionStart").Known() && playerCounter==null;
        return raw.I("TargetTile")==point.Destination && RouteClock(route) is int time && raw.I("RouteTurn")==time &&
            (playerCounter==null || time==playerCounter);
    }

    // A real post can be reused as the next input. Reusing both endpoints of an
    // earlier successful move, however, cannot establish a new movement window.
    static bool OfferBeforeStart(J previous,TransitPoint input)
    {
        int f=previous.I("ReturnedFrame");
        return previous.I("Schema")==1 && f>=0 && f<=input.Source.Frame && previous.P("ReturnedObservation").ValueKind==JsonValueKind.Number &&
            previous.P("ReturnedObservation").TryGetInt64(out long o) && o>0 &&
            Stamp(previous,"ReturnedCapturedAtUtc") is {} utc && utc!=default &&
            (o<input.Clock.Sequence && utc<input.Clock.Captured ||
             o==input.Clock.Sequence && utc==input.Clock.Captured && f==input.Source.Frame);
    }

    bool OfferChronology(J tool,TransitOrder match)
    {
        var x=match.Result;
        if(orders.Skip(match.Index+1).Any(a=>a.I("Turn")==x.Turn && a.I("EmpireIndex")==x.Seat &&
           a.I("Round")==x.Round && a.I("SubPhaseIndex")==1 && a.S("Outcome")=="Applied"))return false;
        return tools.Where(p=>!p.Equals(tool) && p.S("ToolName")=="move_army" && p.I("Turn")==x.Turn &&
            p.I("EmpireIndex")==x.Seat && p.B("Succeeded") && p.I("ProviderCallSequence")<=x.Sequence)
            .All(p=>p.I("ProviderCallSequence")>0 && OfferBeforeStart(p.P("Delivery"),match.Start));
    }

    void NoteMovePost(J tool,TargetAssessment target,TransitLeg leg,J before,J after)
    {
        var first=OfferArmy(tool,leg,before,false);var last=OfferArmy(tool,leg,after,true);
        if(!first.Known() || !last.Known())return;
        static int? Counter(J actor)=>actor.P("GoToDestinationTurn").Known()?actor.I("GoToDestinationTurn"):null;
        var state=new MovePostWindow(target,last.P("OwnCondition").B("CanFurtherGoToAction"),Counter(first),Counter(last));
        if(!routeMenuWindows.TryAdd(tool,state))routeMenuWindows[tool]=null;
    }

    // Classify literal examples, never availability at a new observation. Even the stamped
    // schema lacks the observation sequence and capture time of the originating view.
    static string MoveMenuState(J next,int t,int e,int frame,string id)
    {
        const string unknown="UnverifiedMenu";
        if(!PositiveId(id) || t<=0 || e is <0 or >3 || frame<0 || !HasRows(next,"tools") || !UniqueKeys(next.P("tools")))return unknown;
        var tools=next.List("tools").ToArray();
        var names=tools.Select(x=>x.P("function").S("name")).ToArray();
        if(tools.Length==0 || tools.Any(x=>x.S("type")!="function") ||
           names.Any(string.IsNullOrWhiteSpace) || names.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=names.Length)return unknown;
        int i=Array.IndexOf(names,"army_upkeep");
        if(i<0)return names.Contains("army_upkeep",StringComparer.OrdinalIgnoreCase)?unknown:"UpkeepNotShown";
        var props=tools[i].At("function.parameters.properties");var op=props.P("op");var ids=props.P("armyIds");
        if(ids.S("type")!="string" || op.S("type")!="string" || op.P("enum").ValueKind!=JsonValueKind.Undefined ||
           ids.P("enum").ValueKind!=JsonValueKind.Undefined || !HasRows(op,"examples"))return unknown;
        var ops=op.List("examples").ToArray();
        if(ops.Length==0 || ops.Any(s=>s.ValueKind!=JsonValueKind.String || string.IsNullOrWhiteSpace(s.GetString())) ||
           ops.Select(s=>s.Value()).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=ops.Length ||
           ops.Any(x=>x.Value()!="continue_routes" && x.Value().Equals("continue_routes",StringComparison.OrdinalIgnoreCase)))return unknown;
        bool example=ops.Any(x=>x.Value()=="continue_routes");
        string stamp="For continue_routes only. Use the latest complete CanFurtherGoToAction CSV. Live now: "+
            FormattableString.Invariant($"T{t} E{e} F{frame} ");
        string shown=ids.S("description");
        if(!example)return ids.P("examples").ValueKind==JsonValueKind.Undefined &&
            shown==stamp+"no eligible armies. Check again after movement."?"EmptyGroupShown":unknown;
        if(ids.List("examples").Take(2).ToArray() is not [var sample] || sample.ValueKind!=JsonValueKind.String)return unknown;
        string csv=sample.Value();var group=csv.Split(',');
        if(shown!=stamp+"complete armyIds=\""+csv+"\". Check again after movement." ||
           !UniquePositive(group) || !group.SequenceEqual(group.OrderBy(x=>x.Length).ThenBy(x=>x,StringComparer.Ordinal)))return unknown;
        return group.Contains(id)?"InGroupShown":"OtherGroupShown";
    }

    void NoteNextMoveOffer(J tool,J next,TransitEcho echo,int slot,int count,int chars,int tail)
    {
        if(!routeMenuWindows.TryGetValue(tool,out var stamp) || stamp==null)return;
        if(stamp.Next!=null || !transitProofs.TryGetValue(stamp.Target,out var proof) ||
           proof is not {ExplicitWarning:true,Leg:{} leg,Echo:{Immediate:true}} || proof.Echo!=echo ||
           slot<1 || slot!=count || count!=echo.Tools || chars<1 || tail<0){
            routeMenuWindows[tool]=null;return;
        }
        string menu=MoveMenuState(next,tool.I("Turn"),tool.I("EmpireIndex"),tool.P("Delivery").I("ReturnedFrame"),leg.Army);
        routeMenuWindows[tool]=stamp with{Next=new(slot,count,chars,tail,menu)};
    }

    object RouteOfferCards()
    {
        bool Signed(int n)=>transitProviders.Contains(n) &&
            calls.Where(c=>c.I("CallSequence")==n).Take(2).ToArray() is [var call] && SignPassage(call);
        var rows=new List<object>();
        foreach(var (tool,state) in routeMenuWindows){
            if(state is not {Next:{} next} || !transitProofs.TryGetValue(state.Target,out var fact) ||
               fact is not {Leg:{} leg,Echo:{Immediate:true} echo,ExplicitWarning:true} ||
               !Signed(echo.Issued) || !Signed(echo.Received) ||
               orders.Where(a=>a.S("ReceiptId")==tool.S("ReceiptId")).Take(2).ToArray() is not [var order] ||
               MatchTransitOrder(Array.IndexOf(orders,order),leg.Army) is not {Delivered:true} match ||
               !ReferenceEquals(match.Target,state.Target) || match.Result.Sequence!=echo.Issued ||
               !PlainOfferTicket(order) || !OfferProjection(match.Start,leg.Army,state.PreviousTurn) ||
               !OfferProjection(match.End,leg.Army,state.DestinationTurn) || !OfferChronology(tool,match))continue;
            var x=match.Result;
            rows.Add(new{x.Turn,x.Seat,x.Round,x.Sequence,x.InputFrame,x.Frame,PostObservation=match.End.Clock.Sequence,
                fact.ActionSha,fact.ReceiptSha,leg.Army,leg.From,leg.To,leg.Target,leg.Change,
                PlayerCanFurther=state.CanFurther,PlayerRawDestinationTurn=state.DestinationTurn,
                Receiver=echo.Received,MenuObservation=(long?)null,next.Slot,next.Count,next.SignedChars,next.UncheckedTailChars,next.Menu});
        }
        return new{DiagnosticOnly=true,NewScoreCredit=0,HistoricalChanges=0,Scope=
            "Final tool only. Active off-goal post, signed body and next request examples. No new observation, ETA promise, suffix validation, attribution of intervening movement, continuity or arrival.",Rows=rows};
    }
}
