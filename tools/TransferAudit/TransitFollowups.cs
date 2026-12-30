using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    sealed record TransitObservation(int Turn,int Frame,string Observation,int Tile,int? ListedGoal,
        int? LaterSequence=null,bool? LaterDetailDelivered=null,bool? BattleLockAtOpening=null);
    sealed record TransitHistory(int Turn,int Seat,int Sequence,int InputFrame,int Frame,string? Army,int? Target,
        string AtIssue,string LastObservation,string Boundary,List<TransitObservation> Later);

    // Any ambiguity or a new direct order terminates the old route. In
    // particular, a second request to the same destination is a new order.
    static bool TransitBarrier(J command,string id,string[] roster)
    {
        if(command.S("Outcome") is "TurnControl" or "NotGameOrder")return false;
        var p=command.P("Parameters");
        if(command.S("ActionType")=="further_actions" || command.S("OrderType")=="OrderFurtherActions"){
            var group=p.S("armyIds").Split(',');
            return !UniqueKeys(p) || !UniquePositive(group) || group.Contains(id);
        }
        if(p.ValueKind!=System.Text.Json.JsonValueKind.Object || !UniqueKeys(p))return true;
        if(command.S("ActionType")=="move_army" && !PositiveId(p.S("armyGuid")))return true;
        return p.EnumerateObject().Any(f=>
            f.Name.Contains("army",StringComparison.OrdinalIgnoreCase) && f.Value.Value().Split(',').Contains(id) ||
            f.Name is "unitGuid" or "unitGuids" or "units" or "observedRoster" &&
                f.Value.Value().Split(',').Intersect(roster).Any());
    }

    TransitHistory TransitHistoryOf(Outcome x,TargetAssessment proof,List<TransitOrder>? chain=null)
    {
        var later=new List<TransitObservation>();
        string? id=null;int? target=null;string initial="Unknown";
        TransitHistory End(string boundary)=>new(x.Turn,x.Seat,x.Sequence,x.InputFrame,x.Frame,id,target,
            initial,later.LastOrDefault()?.Observation??initial,boundary,later);
        if(!transitProofs.TryGetValue(proof,out var posted) || x.Acknowledged!="Match" ||
           x.State!="InTransit" || x.Action!="move_army" || x.Tool!="move_army")return End("UnboundOrder");
        if(posted.Leg is not {} leg){
            if(posted.OffClock is {} seen && !x.NativePaired && proof.Evidence=="NoScopedSimulationPair" &&
               posted.ExplicitWarning && FullyReturned(x) && posted.Echo is {Immediate:true} echo &&
               transitProviders.Contains(echo.Issued) && transitProviders.Contains(echo.Received) &&
               echo.Issued==x.Sequence && echo.Round==x.Round+1 && x.After?.Clock==seen.EndClock){
                id=seen.Army;target=seen.Target;initial="PlayerOnlyActive";
            }
            return End("NoNativePair");
        }
        id=leg.Army;target=leg.Target;
        if(!PositiveId(id) || Enumerable.Range(0,orders.Length).Where(i=>orders[i].I("Turn")==x.Turn &&
           orders[i].I("EmpireIndex")==x.Seat && orders[i].S("ActionType")==x.Action &&
           Digest(orders[i].S("ActionId"))==posted.ActionSha).Take(2).ToArray() is not [var index] ||
           MatchTransitOrder(index,id) is not {} order || !ReferenceEquals(x,order.Result) ||
           !ReferenceEquals(proof,order.Target))return End("UnboundOrder");
        int goal=leg.Target;
        initial=leg.From==leg.To?"ActiveNoDisplacement":"ActiveAfterDisplacement";
        chain?.Add(order);
        var point=order.End;

        string? OpenNext()
        {
            int t=point.Source.Turn+1;
            if(!armyOpenings.TryGetValue((t,x.Seat),out var start))return "NoNextPlayerOpening";
            if(!signOpeningHashes.TryGetValue((t,x.Seat),out var seal) || seal!=start.ViewHash ||
               !directByView.TryGetValue(seal,out var next) || start.Width!=next.Width || start.Height!=next.Height ||
               start.Published.Where(z=>z.P("ArmyGuid").Value()==id).Take(2).ToArray() is not [var actor] ||
               ReadTransitPoint(seal,next.NativeSha256,id,x.Seat,t,start.Frame) is not {} at || !LaterPoint(point,at) ||
               CompareJourney(point.Source,next,actor,id,goal) is not {State:"Match"} read ||
               read.SimulationSha256!=next.NativeSha256 || read.Location!=at.At || read.Destination!=at.Destination ||
               read.Observation is not ("SameRouteActive" or "OnSelectedTile" or "NoActiveRoute" or "DifferentRoute"))
                return "UnboundOpening";
            var condition=actor.P("OwnCondition");
            bool? locked=IsReadyFlag(condition,"IsLockedByBattle") && IsReadyFlag(actor,"IsLocked") &&
                (!condition.B("IsLockedByBattle") || actor.B("IsLocked"))?condition.B("IsLockedByBattle"):null;
            later.Add(new(t,start.Frame,read.Observation,at.At,at.Destination,BattleLockAtOpening:locked));
            point=at;
            return read.Observation=="SameRouteActive"?null:"OpeningChanged";
        }

        for(int i=index+1;i<orders.Length;i++){
            var cmd=orders[i];
            if(cmd.I("EmpireIndex")!=x.Seat || !TransitBarrier(cmd,id,point.Roster))continue;
            int turn=cmd.I("Turn");
            while(point.Source.Turn<turn)if(OpenNext() is {} stop)return End(stop);
            if(point.Source.Turn!=turn || cmd.S("Outcome")!="Applied")return End("InterveningUnverifiedOrder");
            if(cmd.S("ActionType") is not ("move_army" or "further_actions"))return End("OtherArmyOrder");
            if(MatchTransitOrder(i,id) is not {} next || next.Result.Sequence<=order.Result.Sequence ||
               !LaterPoint(point,next.Start) || next.Start.At!=point.At || next.Start.Destination!=goal ||
               next.Target.ExistingMarch is not {} group || group.Where(r=>r.Army==id).Take(2).ToArray() is not [var row] ||
               row.Origin!=point.At || row.Previous!=goal || row.Current!=next.End.At || row.Current==row.Origin)
                return End("UnboundLaterOrder");
            var n=next.Result;
            if(n.Action=="move_army"){
                if(group.Length!=1 || row.EndState!="Active" || row.Requested!=next.End.Destination ||
                   row.Selection!=(row.Requested==goal?"Reissue":"Redirect"))return End("InterveningMove");
                chain?.Add(next);
                later.Add(new(n.Turn,n.Frame,row.Selection,next.End.At,next.End.Destination,n.Sequence));
                return End("NewMoveOrder");
            }
            string observed=next.End.Destination!=null?"Active":next.End.At==goal?"AtTargetEnded":"StoppedShort";
            if(row.Selection!="Continue" || row.Requested!=goal || row.EndState!=observed ||
               next.End.Destination!=null && (next.End.At==goal || next.End.Destination!=goal) ||
               !UniquePositive(group.Select(r=>r.Army).ToArray()) ||
               next.Parameters.S("armyIds")!=string.Join(",",group.Select(r=>r.Army)) ||
               next.Parameters.S("origins")!=string.Join(",",group.Select(r=>r.Origin)))return End("UnboundContinuation");
            chain?.Add(next);
            later.Add(new(n.Turn,n.Frame,observed,next.End.At,next.End.Destination,n.Sequence,
                next.Delivered && row.MatchedReceipt=="OwnRouteDetails"));
            if(observed!="Active")return End("LaterContinuationEnded");
            point=next.End;order=next;
        }
        // The number of signed openings is finite and every step advances one turn.
        while(true)if(OpenNext() is {} stop)return End(stop);
    }

    object TransitFollowups()
    {
        var rows=directTargets.Where(q=>q.Order.Action=="move_army" &&
             (q.Order.State=="InTransit" || q.Evidence.State=="InTransit"))
            .Select(q=>TransitHistoryOf(q.Order,q.Evidence)).ToArray();
        return new{DiagnosticOnly=true,OriginalArrivalCredit=false,CauseAttributed=false,
            Scope="Own player openings and later matched continuation orders only. Discrete positions cannot establish uninterrupted movement. New orders end the original chain.",
            Eligible=rows.Length,LaterAtTargetEnded=rows.Count(x=>x.LastObservation=="AtTargetEnded"),
            LaterStoppedShort=rows.Count(x=>x.LastObservation=="StoppedShort"),Rows=rows};
    }
}
