using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    // Two separate orders. This optional note never upgrades the first outcome or the score.
    sealed record LaterReissue(int InitialCall,int LaterCall,int Turn,int InputFrame,int Frame,
        bool SpecificReceipt,bool AlignedReceipt,string Observation="ReissuedTargetReachedOnLaterOrder");

    LaterReissue? ReissuedTarget(Outcome first,J source,string army,int goal,ArmyOpening start,OpeningJourney? opening)
    {
        bool Bound(J command,Outcome outcome){
            string call=command.S("ToolCallId"),receipt=command.S("ReceiptId");
            bool Same(J row)=>row.I("Turn")==outcome.Turn && row.I("EmpireIndex")==outcome.Seat &&
                (row.S("ReceiptId")==receipt || row.S("ToolCallId")==call);
            return call!="" && receipt!="" && outcome.Ordinal==0 && command.S("ActionId")==call &&
                orders.Count(Same)==1 && tools.Where(Same).Take(2).ToArray() is [var tool] &&
                tool.S("ReceiptId")==receipt && tool.S("ToolCallId")==call && tool.S("ToolName")=="move_army" &&
                tool.I("ProviderCallSequence")==outcome.Sequence && tool.I("Round")==outcome.Round &&
                tool.B("Succeeded") && tool.I("OrderRows")==1 && tool.I("VerifiedActions")==1;
        }
        int index=Array.IndexOf(orders,source);
        if(opening is not {State:"Match",Observation:"SameRouteActive",Location:{} origin,Destination:{} old} ||
            old!=goal || origin==goal || opening.Members is not >0 || first is not {Action:"move_army",Tool:"move_army",State:"InTransit",
                NativePaired:true,Acknowledged:"Match"} || !FullyReturned(first) || !PositiveId(army) ||
            index<0 || !Bound(source,first) || source.S("Outcome")!="Applied" || first.Frame>=start.Frame ||
            source.S("ActionType")!="move_army" || source.S("OrderType")!="OrderGoTo" || !SuccessfulOrder(source) ||
            source.I("EmpireIndex")!=first.Seat || source.I("Turn")!=first.Turn || source.I("Round")!=first.Round ||
            source.P("Parameters").S("armyGuid")!=army || source.P("Parameters").S("tileIndex")!=goal.ToString() ||
            !byAction.TryGetValue((first.Turn,first.Seat,source.S("ActionId")),out var original) ||
            original is not [var one] || !ReferenceEquals(first,one))return null;
        // Do not skip a cancellation, redirect, founding order, split, or pending command.
        var next=orders.Skip(index+1).FirstOrDefault(x=>x.I("EmpireIndex")==first.Seat &&
            x.S("Outcome") is "Applied" or "PendingOrUnverified" &&
            (x.S("ActionType")=="further_actions" || new[]{"armyGuid","attackerArmyGuid","targetArmyGuid","sourceArmyGuid"}
                .Any(k=>x.P("Parameters").P(k).Value()==army)));
        int turn=first.Turn+1;
        if(next.I("Turn")!=turn || next.S("Outcome")!="Applied" || next.S("ActionType")!="move_army" ||
            next.S("OrderType")!="OrderGoTo" || !SuccessfulOrder(next) ||
            next.P("Parameters").S("armyGuid")!=army || next.P("Parameters").S("tileIndex")!=goal.ToString() ||
            !byAction.TryGetValue((turn,first.Seat,next.S("ActionId")),out var results) || results is not [var later] ||
            later.Action!="move_army" || later.Tool!="move_army" || later.Turn!=turn || later.Seat!=first.Seat ||
            later.Round!=next.I("Round") || later.InputFrame<=start.Frame || later.Sequence<=first.Sequence ||
            !Bound(next,later) || !Specific(later) || !FullyReturned(later))return null;
        if(directTargets.Where(x=>ReferenceEquals(x.Order,first)).Select(x=>x.Evidence).ToArray() is not
                [{State:"InTransit",Evidence:"ConfirmedRouteOnly",Post:{} initialPost,NativeAfter:{} initialSeal}] ||
            directTargets.Where(x=>ReferenceEquals(x.Order,later)).ToArray() is not [var pair] ||
            !ConfirmedTarget(pair) || pair.Evidence is not {Evidence:"ArmyArrival",Pre:{} left,Post:{} right,
                ExistingMarch:[{Selection:"Reissue",EndState:"AtTargetEnded"} prior]} ||
            prior.Army!=army || prior.Previous!=goal || prior.Requested!=goal || prior.Current!=goal || prior.Origin!=origin ||
            !directByView.TryGetValue(initialPost,out var initial) || initial.NativeSha256!=initialSeal ||
            !directByView.TryGetValue(start.ViewHash,out var begin) || opening.SimulationSha256!=begin.NativeSha256 ||
            !directByView.TryGetValue(left,out var pre) || !directByView.TryGetValue(right,out var post) ||
            pre.NativeSha256!=pair.Evidence.NativeBefore || post.NativeSha256!=pair.Evidence.NativeAfter ||
            !WitnessPair(pre,post,turn,first.Seat,later.InputFrame,later.Frame) ||
            begin.Frame!=start.Frame || begin.Turn!=turn || begin.Viewer!=first.Seat || opening.Revision!=begin.Snapshot.I("Revision") ||
            begin.Width!=pre.Width || begin.Height!=pre.Height || begin.Scale!=pre.Scale ||
            initial.Frame!=first.Frame || initial.Turn!=first.Turn || initial.Viewer!=first.Seat ||
            new[]{initial,begin,pre,post}.Any(s=>s.Snapshot.S("Game")!=game || s.Snapshot.S("Load")!=load ||
                s.Snapshot.I("Frame")!=s.Frame || s.Snapshot.I("Turn")!=s.Turn || s.Snapshot.I("Revision")<0 ||
                s.Actual.I("Seat")!=first.Seat || !PublishedAt(s.Actual.I("Frame"),s.Frame) ||
                Digest(s.Actual.GetRawText())!=s.NativeSha256) ||
            !(Stamp(begin.Snapshot,"Utc")<Stamp(pre.Snapshot,"BeganUtc")) ||
            !(Stamp(pre.Snapshot,"Utc")<Stamp(post.Snapshot,"BeganUtc")))return null;
        var a=RouteObservation(pre.Snapshot,initial,army,goal);
        var b=RouteObservation(post.Snapshot,initial,army,goal);
        if(a.Observation!="SameRouteActive" || a.Tile!=origin || a.End!=goal || a.Digest!=pre.NativeSha256 ||
            b.Observation!="OnSelectedTile" || b.Tile!=goal || b.End!=null || b.Digest!=post.NativeSha256)return null;
        return new(first.Sequence,later.Sequence,turn,later.InputFrame,later.Frame,true,AlignedReceipt(later));
    }
}
