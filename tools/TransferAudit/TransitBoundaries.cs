using static Source;

internal sealed partial class Trial
{
    // Side table only. No change to the ledger, the opening rows, or any verdict.
    sealed record TransitionSource(TransitHistory History,RouteTraceRow Trace,TransitOrder[] Chain);
    sealed record SelectionBoundary(int Turn,int Seat,string Army,int Target,int Call,int Frame,
        int Position,string Observation,bool SourceCleanPair,int? ObservedCall,int? ObservedReceiver,
        int? EarlierCall=null,int? EarlierReceiver=null,bool? ObservedOrderCleanPair=null);

    // The new order is already matched on its own merits. Attach an earlier selection
    // only if its complete verified history actually stopped at this exact barrier.
    bool PriorSelection(TransitionSource earlier,TransitOrder current,string army,int old)
    {
        var h=earlier.History;
        if(h.Boundary!="UnboundLaterOrder" || h.Army!=army || h.Seat!=current.Result.Seat ||
           h.Target!=old || earlier.Trace.Orders.Length!=earlier.Chain.Length ||
           earlier.Trace.Orders.Any(r=>r.AssociationConflict!=null || r.Exact==null))return false;
        var last=earlier.Chain[^1];
        if(last.Index>=current.Index || last.Result.Sequence>=current.Result.Sequence ||
           last.End.Destination!=old || last.Result.Turn>current.Result.Turn ||
           earlier.Trace.Orders[^1].Exact!.Receiver>current.Result.Sequence ||
           RouteEdgeConflict(last,current,army)!=null)return false;
        // The legacy history stops at each army/member action, including a cancellation,
        // further_actions or reissue. Do not hop over one to find a more convenient order.
        for(int i=last.Index+1;i<current.Index;i++)
            if(orders[i].I("EmpireIndex")==h.Seat && TransitBarrier(orders[i],army,last.End.Roster))return false;
        var point=last.End;
        foreach(var entry in h.Later.Where(z=>z.Turn>last.Result.Turn)){
            if(entry.LaterSequence!=null || entry.Observation!="SameRouteActive" ||
               entry.ListedGoal!=old || entry.Turn!=point.Source.Turn+1 ||
               !signOpeningHashes.TryGetValue((entry.Turn,h.Seat),out var hash) ||
               !directByView.TryGetValue(hash,out var sim) ||
               ReadTransitPoint(hash,sim.NativeSha256,army,h.Seat,entry.Turn,entry.Frame) is not {} step ||
               !LaterPoint(point,step) || step.At!=entry.Tile || step.Destination!=old ||
               !UnambiguousOpeningTile(h.Seat,army,entry,point))return false;
            point=step;
        }
        return point.Source.Turn==current.Result.Turn && point.At==current.Start.At &&
            current.Start.Destination==old && LaterPoint(point,current.Start);
    }

    bool UnambiguousOpeningTile(int seat,string id,TransitObservation at,TransitPoint previous)
    {
        if(!armyOpenings.TryGetValue((at.Turn,seat),out var opening) ||
           !UniquePositive(opening.Published.Select(q=>q.P("ArmyGuid").Value())) ||
           opening.Published.Count(q=>q.I("TileIndex")==at.Tile)!=1)return false;
        foreach(var q in opening.Published){
            string[] ids=q.List("Units").Select(u=>u.P("UnitGuid").Value()).Order().ToArray();
            if(q.I("OwnerEmpireIndex")!=seat || ids.Length==0 || q.I("UnitsTotalCount")!=ids.Length ||
               !UniquePositive(ids))return false;
            if(q.P("ArmyGuid").Value()==id){
                if(q.I("TileIndex")!=at.Tile || !ids.SequenceEqual(previous.Roster))return false;
            }else if(ids.Intersect(previous.Roster).Any())return false;
        }
        return opening.Published.Count(q=>q.P("ArmyGuid").Value()==id)==1;
    }

    SelectionBoundary[] SelectionBoundaries()
    {
        var sources=new List<TransitionSource>();
        foreach(var (entry,proof) in directTargets){
            if(entry.Action!="move_army" || entry.State!="InTransit" ||
               !transitProofs.TryGetValue(proof,out var p) || p.Leg==null)continue;
            List<TransitOrder> chain=[];
            var h=TransitHistoryOf(entry,proof,chain);
            if(chain.Count==0 || h.Army==null || h.Target==null)continue;
            var ledger=TransitLedgerRow(entry,proof);
            if(ledger.Orders.Length==0)continue;
            sources.Add(new(h,ledger,chain.ToArray()));
        }
        List<SelectionBoundary> notes=[];
        foreach(var source in sources){
            var h=source.History;var rows=source.Trace.Orders;var first=rows[0];var current=source.Chain[0];
            if(h.Army is not {} id || h.Target is not int goal)continue;
            if(first.From==first.To && first.BeforeGoal is int old && old!=first.From && old!=goal &&
               first.AfterGoal==goal && first.To!=goal && transitProofs[current.Target].Leg is {Change:"Redirected"}){
                TransitionSource[] prior=first.Exact==null ? [] : sources.Where(s=>PriorSelection(s,current,id,old)).Take(2).ToArray();
                var linked=prior.Length==1?prior[0].Trace.Orders[^1]:null;
                notes.Add(new(h.Turn,h.Seat,id,goal,h.Sequence,first.Frame,first.To,
                    "StationaryActiveGoalChanged",first.CleanPair,first.Call,first.Exact?.Receiver,linked?.Call,linked?.Exact?.Receiver,first.CleanPair));
            }
            // A same-turn group advance is invisible to the old scalar-only
            // Intervening field. Reuse the full ledger, including per-army goal and origin.
            foreach(var row in rows.Skip(1)){
                if(row.Turn!=h.Turn || row.AssociationConflict!=null)break;
                if(row.Fact is not ("MovedStillActive" or "StoppedOffGoal" or "LaterAtGoalRouteEnded"))break;
                notes.Add(new(h.Turn,h.Seat,id,goal,h.Sequence,row.Frame,row.To,
                    "SameTurnContinuation:"+row.Fact,first.CleanPair,row.Call,row.Exact?.Receiver,
                    first.Call,first.Exact?.Receiver,row.CleanPair));
            }
            // This is a hash-bound opening reading only. Even an inactive goal does not
            // establish which command moved this formation or that a model saw the opening.
            if(h.Boundary=="OpeningChanged" && h.Later.LastOrDefault() is
               {Observation:"OnSelectedTile",LaterSequence:null} at && at.Tile==goal &&
               rows.Length==source.Chain.Length && rows.All(x=>x.AssociationConflict==null) &&
               UnambiguousOpeningTile(h.Seat,id,at,source.Chain[^1].End)){
                string fact=at.ListedGoal==null?"OpeningOnTileInactive":at.ListedGoal==goal?
                    "OpeningOnTileSameGoalActive":"OpeningOnTileOtherGoalActive";
                notes.Add(new(at.Turn,h.Seat,id,goal,h.Sequence,at.Frame,at.Tile,fact,first.CleanPair,null,null));
            }
        }
        return notes.ToArray();
    }

    object TransitBoundaryNotes()=>new{DiagnosticOnly=true,NewScoreCredit=0,OriginalArrivalCredit=false,
        Scope="One load. Call identifies the source selection. A receiver refers only to its matched tool. Opening rows describe positions only. No cause or uninterrupted path is inferred.",
        Rows=SelectionBoundaries()};
}
