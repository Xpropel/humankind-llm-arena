using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    // CompareProvider runs later for the receiver. Join both provider proofs
    // and both clocked game endpoints only after CompareMessages completes.
    private bool SegmentProvider(int sequence,SegmentProof s,int round)
    {
        if(!transitProviders.Contains(sequence) ||
            calls.Where(c=>c.I("CallSequence")==sequence).Take(2).ToArray() is not [var c] ||
            !SignPassage(c) || c.I("Turn")!=s.Turn || c.I("EmpireIndex")!=s.Seat || c.I("Round")!=round ||
            envelopes.Where(a=>a.Sequence==sequence).Take(2).ToArray() is not
                [{Identity:true,Request:true,Limits:true,Counters:true} e])return false;
        return e.Turn==s.Turn && e.Seat==s.Seat && e.Round==round &&
            e.Input==c.I("PromptTokens") && e.Completion==c.I("CompletionTokens");
    }

    private bool SegmentActive(SegmentProof s)
    {
        var tool=s.Tool;var row=orders[s.Index];string name=tool.S("ToolName"),key=row.S("ReceiptId");
        if(!SegmentProvider(s.Source,s,s.Round) || !SegmentProvider(s.Receiver,s,s.Round+1) ||
            calls.Any(c=>c.I("CallSequence")>s.Source && c.I("CallSequence")<s.Receiver &&
                c.I("Turn")==s.Turn && c.I("EmpireIndex")==s.Seat) ||
            tools.Count(k=>key.Same(k.S("ReceiptId")))!=1 ||
            tools.Count(k=>k.I("ProviderCallSequence")==s.Source)!=s.Count ||
            tool.S("ArgumentsJson") is not {Length:>0 and <=8192} raw)return false;
        J args;
        try{args=Parse(raw);}catch(JsonException){return false;}
        var p=row.P("Parameters");
        bool direct=name=="move_army";
        if(!direct && (name!="army_upkeep" || !WholeObject(args,2) || !WholeObject(p,2) ||
            args.S("op")!="continue_routes" || args.S("armyIds")!=p.S("armyIds") ||
            !siteReceiptCalls.TryGetValue(tool,out int seen) || seen!=s.Receiver ||
            !deploymentReaders.TryGetValue(tool,out int delivered) || delivered!=s.Receiver))return false;
        string[] ids=direct?new[]{p.S("armyGuid")}:p.S("armyIds").Split(',');
        if(ids.Length is <1 or >6 || !UniquePositive(ids))return false;
        var origins=new List<int>();
        for(int i=0;i<ids.Length;i++){
            if(MatchTransitOrder(s.Index,ids[i]) is not {Delivered:true} order)return false;
            var x=order.Result;var a=order.Start;var b=order.End;
            if(!OfferChronology(tool,order) || x.Turn!=s.Turn || x.Seat!=s.Seat || x.Round!=s.Round || x.Sequence!=s.Source || x.Ordinal!=0 ||
                x.Frame!=s.Frame || b.Clock.Sequence!=s.Observation || x.Issues!=0 ||
                !VerifiedPair(x.Before,x.After) || !ZeroExclusions(x.Before,x.After) ||
                b.Destination is not int goal || goal==a.At || goal==b.At ||
                !PositiveId(ids[i]) || a.Roster.Length==0 || !a.Roster.SequenceEqual(b.Roster))return false;
            if(direct){
                // V2 already matched the actor, both journal selections, player flags and roster.
                // It also records the terminal slot, complete envelope length and next menu state.
                if(!PlainOfferTicket(row) || !routeMenuWindows.TryGetValue(tool,out var state) ||
                    state is not {Next:{} next} || !ReferenceEquals(state.Target,order.Target) ||
                    next.Slot!=s.Count || next.Count!=s.Count || next.SignedChars!=s.SignedChars ||
                    next.UncheckedTailChars!=s.MenuChars+s.ClockChars+s.AdvisoryChars || next.Menu=="UnverifiedMenu" ||
                    !OfferProjection(a,ids[i],state.PreviousTurn) || !OfferProjection(b,ids[i],state.DestinationTurn) ||
                    !MoveSelection(args,p,a.Source.Width,a.Source.Height) ||
                    !transitProofs.TryGetValue(order.Target,out var info) || !info.ExplicitWarning ||
                    a.Destination==goal && a.At==b.At || info.Leg is not {} leg ||
                    leg.Change!=(a.Destination==null?"Selected":a.Destination==goal?"ExistingRouteAdvanced":"Redirected") || leg.Army!=ids[i] || leg.From!=a.At || leg.To!=b.At || leg.Target!=goal ||
                    info.Echo is not {Immediate:true} proof || proof.Issued!=s.Source || proof.Received!=s.Receiver ||
                    proof.Round!=s.Round+1 || proof.Tools!=s.Count || proof.ActionSha!=Digest(row.S("ActionId")) ||
                    proof.ReceiptSha!=Digest(key))return false;
            }else{
                if(!OfferProjection(a,ids[i],null) || !OfferProjection(b,ids[i],null) ||
                    a.At==b.At || a.Destination!=goal || order.Target.ExistingMarch is not {} group || group.Length!=ids.Length ||
                    group[i] is not {Selection:"Continue",EndState:"Active",MatchedReceipt:"OwnRouteDetails"} leg ||
                    leg.Army!=ids[i] || leg.Previous!=goal || leg.Requested!=goal || leg.Origin!=a.At ||
                    leg.Current!=b.At)return false;
                origins.Add(a.At);
            }
        }
        return direct || p.S("origins")==string.Join(",",origins);
    }

    private object MoveSegmentReport()
    {
        var rows=calls.Where(c=>c.P("PreviousMoveSegments").ValueKind!=JsonValueKind.Undefined).Select(c=>{
            int receiver=c.I("CallSequence");
            var s=segmentCandidates.GetValueOrDefault(receiver);
            bool ok=s!=null && s.Receiver==receiver && SegmentActive(s);
            return new{Receiver=receiver,Status=ok?"BoundActiveOffGoal":"NotEstablished",
                Detail=!ok || s==null?null:new{s.Source,s.Turn,s.Seat,s.Round,s.Frame,s.Observation,
                    Slot=s.Count,s.Count,Operation=s.Tool.S("ToolName")=="move_army"?"Selection":"Continuation",
                    s.SignedChars,s.MenuChars,s.ClockChars,s.AdvisoryChars,ExternalChars=s.MenuChars+s.ClockChars+s.AdvisoryChars,
                    s.DeliveredBytes,s.JsonValueBytes,s.PriorBytes,s.PriorEstimate,s.NextBytes}};
        }).ToArray();
        return new{DiagnosticOnly=true,ScoreCredit=0,HistoricalChanges=0,ArrivalCredit=0,Observed=rows.Length,
            Bound=rows.Count(x=>x.Status=="BoundActiveOffGoal"),Rows=rows};
    }
}
