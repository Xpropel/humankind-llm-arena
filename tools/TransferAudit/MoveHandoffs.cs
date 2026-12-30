using System.Text.Json;
using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    // One candidate per source batch, not one later order per army. Internal only:
    // none of the projected text, hashes, roster IDs or request objects are serialized.
    sealed record MoveHandoff(RouteTraceRow Trace,TransitObservation Opening,TransitClock Clock,
        int Width,int Height,string[] Roster,int Index,int SharedIndex,string Group,string Origins,
        string Before,string After,string BeforeSim,string AfterSim);
    sealed record HandoffWire(string State,int? Call=null,int? BaseChars=null,int? UserChars=null,
        int? BlockChars=null,string Menu="NotEstablished");

    MoveHandoff? ReadHandoff(Outcome x,TargetAssessment proof)
    {
        if(!transitProofs.TryGetValue(proof,out var p) || p is not
           {Phase:1,ExplicitWarning:true,Echo:{Immediate:true},Leg:{Change:"Selected"}})return null;
        List<TransitOrder> legs=[];
        var h=TransitHistoryOf(x,proof,legs);
        if(legs is not [var first,var last] || h.Army is not {} id || h.Target is not int goal ||
           h.AtIssue!="ActiveAfterDisplacement" || h.Boundary!="LaterContinuationEnded" ||
           h.Later is not [{Observation:"SameRouteActive",LaterSequence:null,BattleLockAtOpening:false} opening,
               {Observation:"AtTargetEnded",LaterDetailDelivered:true} ended] ||
           ended.LaterSequence!=last.Result.Sequence || ended.Turn!=opening.Turn || ended.Tile!=goal ||
           last.Result.Action!="further_actions" || last.Result.Tool!="army_upkeep" ||
           !armyOpenings.TryGetValue((opening.Turn,x.Seat),out var a) ||
           !UnambiguousOpeningTile(x.Seat,id,opening,first.End) ||
           !HandoffGroup(a.Published,x.Seat,last.Parameters.S("armyIds")) ||
           !transitClocks.TryGetValue(a.ViewHash,out var clock) ||
           a.Published.Where(r=>r.P("ArmyGuid").Value()==id).ToArray() is not [var own] ||
           !ActiveHandoffArmy(own,x.Seat,a.Width,a.Height,opening.Tile,goal) ||
           proof.Pre==null || proof.Post==null || proof.NativeBefore==null || proof.NativeAfter==null)return null;
        // The ledger already binds the intervening orders, every member, clocks, goal,
        // full two-sided tool echoes and the later per-army OwnRouteDetails sentences.
        return new(TransitLedgerRow(x,proof),opening,clock,a.Width,a.Height,first.End.Roster,
            first.Index,last.Index,last.Parameters.S("armyIds"),last.Parameters.S("origins"),
            proof.Pre,proof.Post,proof.NativeBefore,proof.NativeAfter);
    }

    // Only compare the printed complete group when all continuation flags needed
    // by ArmyReadinessOptions.Continuing are explicit in the same opening.
    static bool HandoffGroup(J[] own,int seat,string csv)
    {
        if(seat is <0 or >3 || own.Length==0 || !UniquePositive(own.Select(x=>x.P("ArmyGuid").Value())) || !UniquePositive(csv.Split(',')))return false;
        List<string> eligible=[];
        foreach(var army in own){
            var c=army.P("OwnCondition");
            if(army.I("OwnerEmpireIndex")!=seat || !IsReadyFlag(c,"HasGoToAction") ||
               (c.B("HasGoToAction") ? !IsReadyFlag(c,"CanFurtherGoToAction") : c.B("CanFurtherGoToAction")))return false;
            if(c.B("CanFurtherGoToAction"))eligible.Add(army.P("ArmyGuid").Value());
        }
        return csv==string.Join(",",eligible.OrderBy(x=>x.Length).ThenBy(x=>x,StringComparer.Ordinal));
    }

    static bool ActiveHandoffArmy(J a,int seat,int w,int h,int at,int goal)
    {
        var row=ArmyMark(a);
        return KnownPosition(row,w,h,seat) && row.Tile==at && at!=goal && row.Moving==true && row.To==goal &&
            a.At("OwnCondition.CanFurtherGoToAction").ValueKind==K.True &&
            a.At("OwnCondition.OwnRosterVerified").ValueKind==K.True &&
            a.At("OwnCondition.IsLockedByBattle").ValueKind==K.False && a.S("State")=="Idle" &&
            a.P("IsLocked").ValueKind==K.False && a.P("IsAutoExplore").ValueKind==K.False &&
            a.P("IsRetreating").ValueKind==K.False && a.I("GoToDestinationTurn")>=0;
    }

    // A complete group only. The initial tools must be consecutive and use exactly
    // the preceding returned view as the next input. The shared receipt must map
    // bijectively to this group's own army IDs and the published continuation origins.
    static MoveHandoff[]? JoinHandoffs(MoveHandoff[] parts)
    {
        if(parts.Length is <2 or >6 || parts.Any(z=>z.Trace is not
            {Boundary:"LaterContinuationEnded",LastObservation:"AtTargetEnded",LaterArrival:true,
             LaterReceipt:true,EveryOrderReceipt:true,UnambiguousLinks:true,Army:not null,Target:not null,
             Orders:[{Fact:"PostedStillActive",BeforeGoal:null,Exact:{Leading:0,Trailing:0,ClockChars:0}},
                     {Fact:"LaterAtGoalRouteEnded",AfterGoal:null,Exact:{Leading:0,Trailing:0}}]}) ||
           !UniquePositive(parts.Select(x=>x.Trace.Army!)) || !UniquePositive(parts.SelectMany(x=>x.Roster)))return null;
        var rows=parts.OrderBy(x=>x.Trace.Orders[0].Exact!.Slot).ToArray();
        var lead=rows[0];var src=lead.Trace;var initial=src.Orders[0].Exact!;var tail=src.Orders[1];
        var shared=tail.Exact!;
        if(src.Turn<1 || src.Turn==int.MaxValue || src.Seat is <0 or >3 || lead.Width<1 || lead.Height<1 ||
           (long)lead.Width*lead.Height>int.MaxValue || initial.Call!=src.Sequence || initial.Call<=0 ||
           initial.Receiver<=initial.Call || shared.Call<=initial.Receiver || shared.Receiver<=shared.Call ||
           shared.Slot<=0 || shared.Slot>shared.Count || shared.SignedChars<=0 || shared.ClockChars<0 ||
           shared.ClockChars>0 && shared.Slot!=shared.Count || lead.Clock.Sequence<=0 ||
           lead.Clock.Captured==default || lead.Index<0 || lead.SharedIndex<0)return null;
        var ids=new HashSet<string>(StringComparer.Ordinal);
        bool Unique(RouteRelease r)=>UpperDigest(r.ActionSha) && UpperDigest(r.ReceiptSha) &&
            ids.Add(r.ActionSha) && ids.Add(r.ReceiptSha);
        if(!Unique(shared))return null;
        for(int i=0;i<rows.Length;i++){
            var z=rows[i];var x=z.Trace;var op=z.Opening;
            var a=x.Orders[0];var b=x.Orders[1];var r=a.Exact!;
            int goal=x.Target!.Value;
            bool Tile(int n)=>n>=0 && n<lead.Width*lead.Height;
            if(x.Turn!=src.Turn || x.Seat!=src.Seat || x.Sequence!=src.Sequence || z.Width!=lead.Width || z.Height!=lead.Height ||
               r.Call!=initial.Call || r.Receiver!=initial.Receiver || r.Slot<1 || r.Slot>r.Count ||
               r.Count!=initial.Count || r.Slot!=initial.Slot+i || r.SignedChars<1 || !Unique(r) ||
               z.Index<0 || z.SharedIndex!=lead.SharedIndex || z.SharedIndex<=z.Index ||
               z.Group!=lead.Group || z.Origins!=lead.Origins || b.Exact!=shared ||
               b.InputFrame!=tail.InputFrame || b.Frame!=tail.Frame || b.InputObservation!=tail.InputObservation ||
               b.ReturnedObservation!=tail.ReturnedObservation || b.PreRevision!=tail.PreRevision || b.PostRevision!=tail.PostRevision ||
               a.Call!=x.Sequence || a.Turn!=src.Turn || b.Call!=shared.Call || b.Turn!=src.Turn+1 ||
               a.InputFrame<0 || a.Frame<=a.InputFrame || a.Frame>=op.Frame || op.Frame>=b.InputFrame || b.InputFrame>=b.Frame ||
               a.InputObservation<1 || a.InputObservation>=a.ReturnedObservation || a.ReturnedObservation>=z.Clock.Sequence ||
               z.Clock.Sequence>=b.InputObservation || b.InputObservation>=b.ReturnedObservation ||
               op.Turn!=b.Turn || op.Frame!=lead.Opening.Frame || z.Clock!=lead.Clock ||
               op.Observation!="SameRouteActive" || op.LaterSequence!=null || op.BattleLockAtOpening!=false ||
               !Tile(a.From) || !Tile(a.To) || !Tile(goal) || a.From==a.To || a.To==goal || a.From==goal ||
               a.AfterGoal!=goal || op.ListedGoal!=goal || !Tile(op.Tile) || op.Tile==goal ||
               b.From!=op.Tile || b.BeforeGoal!=goal || b.To!=goal || a.Members<=0 ||
               z.Roster.Length!=a.Members || b.Members!=a.Members)return null;
            if(i==0)continue;
            var prev=rows[i-1];var post=prev.Trace.Orders[0];
            if(z.Index<=prev.Index || post.Frame!=a.InputFrame || post.ReturnedObservation!=a.InputObservation || post.PostRevision!=a.PreRevision ||
               !prev.After.Same(z.Before) || !prev.AfterSim.Same(z.BeforeSim))return null;
        }
        var sorted=rows.OrderBy(x=>x.Trace.Army!.Length).ThenBy(x=>x.Trace.Army!,StringComparer.Ordinal).ToArray();
        if(lead.Group!=string.Join(",",sorted.Select(x=>x.Trace.Army!)) ||
           lead.Origins!=string.Join(",",sorted.Select(x=>x.Opening.Tile)))return null;
        return sorted;
    }

    static string HandoffSuffix(MoveHandoff[] sorted)
    {
        var h=sorted[0];
        string At(MoveHandoff x)=>FormattableString.Invariant(
            $"Army {x.Trace.Army} at ({x.Opening.Tile%x.Width},{x.Opening.Tile/x.Width}). GoTo active for the same destination. CanFurtherGoToAction=true.");
        return FormattableString.Invariant($"\n[Own moves T{h.Trace.Turn}, checked at T{h.Opening.Turn} E{h.Trace.Seat} F{h.Opening.Frame}]\n")+
            string.Join("\n",sorted.Select(At))+"\nDo not repeat move_army to check progress."+
            " Check the military panel for the full continue_routes group.\n";
    }

    // Only the exact, complete player-facing suffix after the measured base.
    // No search in memory or earlier tools, no tolerated leading or trailing notice.
    static HandoffWire HandoffText(MoveHandoff[] sorted,J c,J doc,WireMeasure wire)
    {
        var h=sorted[0];int n=c.I("PromptChars"),seq=c.I("CallSequence");
        if(seq<=h.Trace.Orders[0].Exact!.Receiver || seq>h.Trace.Orders[1].Call ||
           c.I("EmpireIndex")!=h.Trace.Seat || c.I("Turn")!=h.Opening.Turn || c.I("Round")!=1 ||
           c.I("SubPhaseIndex")!=1 || c.I("CallIndexWithinTurn")!=1 || c.S("PhaseKind")!="Interactive" ||
           c.I("ContinuationChars")!=0 || c.I("Attempts")!=1 || c.P("CompactionApplied").ValueKind!=K.False ||
           c.At("BudgetCheck.WireCompaction.Applied").ValueKind is not (K.Undefined or K.Null or K.False) ||
           c.At("BudgetCheck.Enforced").ValueKind!=K.True || c.At("BudgetCheck.PreflightViolation").Known() ||
           c.At("BudgetCheck.PostflightViolation").Known() || c.S("RequestedModel")!=RelayModel ||
           Stamp(c,"TimestampUtc") is not {} done || c.P("TotalElapsedMs").D() is not decimal ms || ms<=0 ||
           (done-h.Clock.Captured).Ticks/10000m-0.005m<ms || wire.Binding!="Bound" || wire.ContinuationChars!=0 ||
           !UniqueKeys(doc) || !UniqueKeys(c) || doc.S("model")!=RelayModel || doc.P("stream").ValueKind!=K.False ||
           !Digest(doc.GetRawText()).Same(c.S("RequestSha256")) ||
           doc.List("messages").ToArray() is not [var system,var user] ||
           !PlainWireMessage(system,"system") || !PlainWireMessage(user,"user") ||
           system.S("content")=="" || n<1 || user.S("content").Length!=wire.FirstUserChars)return new("UnboundEnvelope");
        string text=user.S("content"),block=HandoffSuffix(sorted);
        const string marker="[Own moves T";
        if(text.Length-n!=block.Length || !text.AsSpan(n).SequenceEqual(block.AsSpan()) ||
           system.S("content").Contains(marker,StringComparison.OrdinalIgnoreCase) ||
           text.IndexOf(marker,StringComparison.OrdinalIgnoreCase)!=n+1 ||
           text.LastIndexOf(marker,StringComparison.OrdinalIgnoreCase)!=n+1)
            return new("ProjectionNotEstablished",seq,n,text.Length);
        // The menu is separate evidence. Only an exact frame-stamped example for this full group qualifies.
        var m=doc.List("tools").Where(x=>x.P("function").S("name")=="army_upkeep").ToArray();
        bool menu=m is [var upkeep] && upkeep.At("function.parameters.properties.armyIds").List("examples").ToArray() is [var csv] &&
            csv.Value()==h.Group && sorted.All(p=>MoveMenuState(doc,p.Opening.Turn,p.Trace.Seat,p.Opening.Frame,p.Trace.Army!)=="InGroupShown");
        return new("ExactOwnMovesBlock",seq,n,text.Length,block.Length,menu?"SameCompleteExample":"NotEstablished");
    }

    HandoffWire HandoffRequest(MoveHandoff[] sorted,Func<J,J> request)
    {
        var h=sorted[0];int t=h.Trace.Turn,e=h.Trace.Seat,f=h.Opening.Frame;
        bool Check(string stage,int seat,string key)=>checks.Where(x=>x.Stage==stage && x.Turn==t &&
            x.Seat==seat && x.Round==0 && x.Key==key).ToArray() is [{Status:"Match"}];
        if(!expectedPlayers.Contains((t,e)) || !expectedPlayers.Contains((t+1,e)) ||
           !openings.TryGetValue((t+1,e),out int marked) || marked!=f || !CorePromptFacts(checks,t+1,e,f) ||
           !new[]{"SingleReadyOrder","BoundEndTurnAndWakes","Ledger","SessionMarker","Submitted","EngineReady"}.All(k=>Check("TurnRelease",e,k)) ||
           !new[]{"Controllers","NoRoundCap","Barrier","NextTurn","NextFrame"}.All(k=>Check("TurnTransition",-1,k)))
            return new("UnboundTurn");
        var own=calls.Where(x=>x.I("EmpireIndex")==e && x.I("Turn")==t+1).ToArray();
        if(own.Where(x=>x.I("CallIndexWithinTurn")==1).ToArray() is not [var c])return new("UnboundFirstRequest");
        int n=c.I("CallSequence");
        if(own.Any(x=>x.I("CallSequence")<n) || calls.Count(x=>x.I("CallSequence")==n)!=1 ||
           calls.Count(x=>x.S("RequestSha256").Same(c.S("RequestSha256")))!=1 || !SignPassage(c) ||
           !transitProviders.Contains(n) || !wireMeasures.TryGetValue(n,out var wire) || wire.Binding!="Bound" ||
           !RetriesMatch(c,AuditProfile(m.P("RedactedConfig"),e)))return new("UnboundFirstRequest");
        return HandoffText(sorted,c,request(c),wire);
    }

    static object HandoffDescription(MoveHandoff[] sorted,HandoffWire first)
    {
        var h=sorted[0];var original=h.Trace.Orders[0].Exact!;var shared=h.Trace.Orders[1];
        var receipt=shared.Exact!;
        object XY(int tile)=>new{Tile=tile,X=tile%h.Width,Y=tile/h.Width};
        return new{
            h.Trace.Turn,h.Trace.Seat,InitialCall=original.Call,InitialReceiver=original.Receiver,
            InitialBatchSlots=original.Count,InitialMoveReceipts=sorted.Length,InitialArrivalCredit=false,
            Opening=new{h.Opening.Turn,h.Opening.Frame,Observation=h.Clock.Sequence,FirstUser=first},
            Continuation=new{shared.Turn,shared.Call,receipt.Slot,receipt.Count,receipt.SignedChars,receipt.ClockChars,
                receipt.Receiver,shared.InputFrame,shared.InputObservation,shared.Frame,shared.ReturnedObservation,
                Orders=1,Receipts=1,AtTargetEndedArmies=sorted.Length,shared.CleanPair,shared.ExclusionFree},
            Armies=sorted.Select(z=>{
                var a=z.Trace.Orders[0];var b=z.Trace.Orders[1];var r=a.Exact!;
                return new{z.Trace.Army,a.Members,Selected=XY(z.Trace.Target!.Value),
                    Issue=new{r.Slot,r.SignedChars,r.ClockChars,a.InputFrame,a.InputObservation,a.Frame,a.ReturnedObservation,
                        From=XY(a.From),To=XY(a.To),a.Fact,a.CleanPair,a.ExclusionFree,a.LegacyNextDetailFlag},
                    NextOpening=new{At=XY(z.Opening.Tile),z.Opening.Observation,CanFurther=true},
                    SharedStep=new{From=XY(b.From),To=XY(b.To),b.Fact}};
            }).ToArray()};
    }

    static bool SameContinuation(MoveHandoff[] a,MoveHandoff[] b)
    {
        var p=a[0].Trace.Orders[1].Exact!;var q=b[0].Trace.Orders[1].Exact!;
        return a[0].SharedIndex==b[0].SharedIndex || p.Call==q.Call && p.Slot==q.Slot ||
            p.ActionSha==q.ActionSha || p.ReceiptSha==q.ReceiptSha;
    }

    object MoveHandoffReport(Func<J,J> request,Func<bool> resumed)
    {
        var groups=directTargets.Where(q=>q.Order.Action=="move_army").GroupBy(q=>q.Order.Sequence)
            .Where(g=>g.Count() is >=2 and <=6).ToArray();
        var rows=new List<object>();var joined=new List<MoveHandoff[]>();int wires=0,armies=0,unknown=0,conflicts=0;
        bool enabled=!live && !preparation && m.S("Status")=="Completed";
        if(enabled && groups.Length!=0)try{enabled=!resumed();}
            catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException){enabled=false;}
        if(enabled)foreach(var batch in groups){
            try{
                var parts=batch.Select(q=>ReadHandoff(q.Order,q.Evidence)).OfType<MoveHandoff>().ToArray();
                if(parts.Length!=batch.Count() || tools.Count(z=>z.I("ProviderCallSequence")==batch.Key && z.S("ToolName")=="move_army")!=parts.Length ||
                   JoinHandoffs(parts) is not {} sorted)continue;
                joined.Add(sorted);
            }catch(Exception ex) when(ex is InvalidDataException or JsonException or
                InvalidOperationException or FormatException or ArgumentException or OverflowException){unknown++;}
        }
        foreach(var sorted in joined){
            if(joined.Count(x=>SameContinuation(sorted,x))!=1){conflicts++;continue;}
            try{
                var opening=HandoffRequest(sorted,request);
                rows.Add(HandoffDescription(sorted,opening));
                if(opening.State=="ExactOwnMovesBlock")wires++;
                armies+=sorted.Length;
            }catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or
                InvalidOperationException or FormatException or ArgumentException or OverflowException){unknown++;}
        }
        return new{DiagnosticOnly=true,ScoreCredit=0,HistoricalChanges=0,OriginalArrivalCredit=false,
            Scope="Consecutive new movement selections in one batch. Each stayed in transit and had an exact individual receipt. The next turn's shared continuation has separate observations at the selected destinations, with GoTo inactive. One continuation order and receipt per group. No inferred cause or uninterrupted movement.",
            Limits="FirstUser verifies only the complete opening suffix and the menu example separately. No credit for delivery of other slots, comprehension, prior arrival or the original score. Unlisted groups remain unassessed.",
            Enabled=enabled,MultiMoveBatches=groups.Length,Errors=unknown,AmbiguousGroups=conflicts,JoinedGroups=rows.Count,
            ExactOpeningGroups=wires,InitialMoveReceipts=armies,LaterAtGoalArmies=armies,
            DistinctContinuationOrders=rows.Count,DistinctContinuationReceipts=rows.Count,Rows=rows};
    }
}
