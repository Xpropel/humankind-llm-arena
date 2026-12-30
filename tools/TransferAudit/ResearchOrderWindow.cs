using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Diagnostic only. Each endpoint keeps its original as-of revision. The
    // next command's input can never repair the preceding command's result.
    sealed record OrderPoint(SimulationWitness Source,ScienceRead Read,RetiredStamp Clock,
        ulong Empire,bool Wrap,string TechnologyDigest);
    sealed record OrderEdit(int Turn,int Seat,int Round,int From,int To,ScienceChild Child,
        TransitEcho Echo,TargetAssessment Proof,OrderPoint Before,OrderPoint After);
    readonly List<OrderEdit> researchEdits=[];

    OrderPoint? ReadOrderPoint(J view,string hash,string native,int t,int e)
    {
        var m=view.P("Meta");var tech=view.P("Technology");
        if(!directByView.TryGetValue(hash,out var s) || !projectionByView.TryGetValue(hash,out var own) ||
           !observationProof.TryGetValue(hash,out var o) || o is not {Clock:"AsOf",SimulationAligned:true} ||
           o.Turn!=t || o.Seat!=e || o.Frame!=s.Frame || s.Turn!=t || s.Viewer!=e || s.Scale!=1000 ||
           s.NativeSha256!=native || !s.Actual.Equals(own.P("Simulation")) || native!=Digest(s.Actual.GetRawText()) ||
           !m.B("IsAlive") || m.S("BridgeVersion")!="0.6.20" || m.P("WorldSeed").Known() ||
           m.P("EmpireGuid").ValueKind!=JsonValueKind.Number || !m.P("EmpireGuid").TryGetUInt64(out var empire) ||
           empire==0 || m.P("WorldWrap").ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
           m.I("WorldWidth")!=s.Width || m.I("WorldHeight")!=s.Height || m.S("GameId")!=game || m.S("LoadId")!=load ||
           CivicPanelClock(m,"") is not {} at || at.Frame!=s.Frame || DecisionUtc(m,"CapturedAtUtc")!=at.Time ||
           !revisions.TryGetValue((t,s.Frame),out var group) ||
           view.At("Economy.FixedPointScale").D()!=s.Scale || !UniqueKeys(tech))return null;
        var sample=s.Snapshot;int r=RevisionFor(group,at.Time);
        if(r<0 || !group[r].Equals(sample) || sample.I("Revision")!=r || sample.I("Turn")!=t ||
           sample.I("Frame")!=s.Frame || sample.I("Process")<=0 || sample.S("Token")=="" ||
           sample.I("One")!=s.Scale || sample.S("Game")!=game || sample.S("Load")!=load ||
           (long)s.Width*s.Height!=sample.I("Tiles") ||
           sample.List("Seats").Where(x=>x.I("Seat")==e).Take(2).ToArray() is not [var actor] || !actor.Equals(own) ||
           QueuePublication(sample,sample,e) is not {} p || p.End>at.Time || p.Projected.Length!=p.Native.Length ||
           !UniqueKeys(own.P("Research")) || !UniqueKeys(p.Book) ||
           OrderedState(view,t,e,"") is not {} queue || !SameScience(p.Science,queue.Rows,tech,e,s.Scale) ||
           ReadResearchBook(view,s.Actual,t,e,s.Frame,s.Scale).State!="Match" ||
           tech.S("ResearchStockSource")!="Simulation.TechnologyQueue.CurrentResourceStock" ||
           tech.P("CurrentResearchStock").ValueKind!=JsonValueKind.Number ||
           !tech.P("CurrentResearchStock").TryGetSingle(out var stock) || stock!=(float)(p.Stock/(decimal)s.Scale) ||
           !Price39(tech,"ResearchNet",out var net) || !Price39(view.P("Economy"),"ResearchNet",out var income) ||
           net!=income || queue.Rows.Where((x,i)=>x.I("EraIndex")!=p.Native[i].Era ||
               !Price39(x,"Cost",out _) || !Price39(x,"InvestedScience",out _)).Any())return null;
        return new(s,p,at,empire,m.B("WorldWrap"),Digest(tech.GetRawText()));
    }

    // Called at the start of NoteQueueRecipient. A clean second move has no
    // mismatch page, so capture its input before that method filters by page.
    void RememberResearchOrder(ActionWitness w,J tool,TargetAssessment proof,ScienceChild child)
    {
        if(live || preparation || w.Phase!=1 || w.Kind!="move_technology" || w.Delivery!=null ||
           proof is not {State:"Match",Evidence:"ExactResearchPosition",Pre:{Length:64},Post:{Length:64},
                         NativeBefore:{Length:64},NativeAfter:{Length:64}} ||
           !QueueRecipientId(w,tool,proof,1,child) || !QueueReceiptKey(tool.S("ReceiptId")) ||
           !researchReceivers.TryGetValue(tool,out var echo) || !echo.Immediate || echo.Round!=w.Round+1 ||
           echo.Issued<1 || echo.Received<=echo.Issued || echo.Tools<1 || echo.Issued!=tool.I("ProviderCallSequence") ||
           echo.ActionSha!=Digest(tool.S("ToolCallId")) || echo.ReceiptSha!=Digest(tool.S("ReceiptId")) ||
           !DraftCancellationClock(tool,w.Before,w.After) || VerifiedBody(tool.P("Delivery"),w.Body)!=w.Body ||
           !UniqueKeys(w.Args) || !UniqueKeys(w.Parameters) || CheckSelection(w)==null ||
           ReadOrderPoint(w.Before,proof.Pre,proof.NativeBefore,w.T,w.Seat) is not {} a ||
           ReadOrderPoint(w.After,proof.Post,proof.NativeAfter,w.T,w.Seat) is not {} b ||
           !WitnessPair(a.Source,b.Source,w.T,w.Seat,a.Read.F,b.Read.F) || b.Read.F!=w.Frame ||
           a.Clock.Observation>=b.Clock.Observation || a.Clock.Time>=b.Read.Start || b.Clock!=child.End ||
           DecisionUtc(tool.P("Delivery"),"InputCapturedAtUtc")!=a.Clock.Time ||
           DecisionUtc(tool.P("Delivery"),"ReturnedCapturedAtUtc")!=b.Clock.Time ||
           b.Read.Updated<=a.Read.Updated || b.Read.Updated<=a.Read.F)return;
        int from=w.Args.I("from"),to=w.Args.I("to");
        // CheckSelection already applies all ordered links. Also require an
        // ordinary one-row permutation, without a second linked displacement.
        var moved=a.Read.Native.ToList();
        if(from<0 || from>=moved.Count || to<0 || to>=moved.Count || from==to)return;
        var chosen=moved[from];moved.RemoveAt(from);moved.Insert(to,chosen);
        if(!moved.SequenceEqual(b.Read.Native))return;
        researchEdits.Add(new(w.T,w.Seat,w.Round,from,to,child,echo,proof,a,b));
    }

    // The verified order and the printed list must belong to this exact
    // child. A successful provider or a same-round tool alone is insufficient.
    bool OrderEditBound(OrderEdit x)
    {
        var c=x.Child;var echo=x.Echo;var view=x.After.Read;
        if(!transitProviders.Contains(echo.Issued) || !transitProviders.Contains(echo.Received) ||
           !byAction.TryGetValue((x.Turn,x.Seat,c.Id),out var seen) || seen is not [var o] ||
           o.Action!="move_technology" || o.Tool!="research_queue" || o.Round!=x.Round || o.Sequence!=echo.Issued ||
           o.Turn!=x.Turn || o.Seat!=x.Seat || o.Ordinal!=0 || o.InputFrame!=x.Before.Read.F || o.Frame!=view.F ||
           !FullyReturned(o) || !Specific(o) || !ReferenceEquals(o.Before,observationProof.GetValueOrDefault(c.Pre)) ||
           !ReferenceEquals(o.After,observationProof.GetValueOrDefault(c.Post)) ||
           directTargets.Where(y=>ReferenceEquals(y.Order,o)).Take(2).ToArray() is not [var assessed] ||
           !ConfirmedTarget(assessed) || !ReferenceEquals(assessed.Evidence,x.Proof) ||
           scienceObservations.Where(y=>y.Turn==o.Turn && y.Seat==o.Seat && y.Round==o.Round &&
               y.Frame==o.Frame && y.Channel==o.Action).Take(2).ToArray() is not [var printed] ||
           printed.Status!="Match" || printed.Items!=view.Native.Length ||
           printed.SimulationSha256!=x.Proof.NativeAfter || printed.PriorSimulationSha256!=x.Proof.NativeBefore ||
           printed.BodySha256==null || !printed.BodySha256.Same(c.Tool.At("Delivery.BodySha256").Value()))return false;
        foreach(var p in new[]{x.Before,x.After})
            if(ambiguousQueueKeys.Contains((x.Turn,x.Seat,p.Clock.Observation)))return false;
        return true;
    }

    // TimestampUtc is the index write time. Only the optional observation
    // pair can echo the independently decoded view's capture clock.
    bool OrderPageClock(J row,OrderEdit edit,bool post,DateTimeOffset done,DateTimeOffset recorded,
        out DateTimeOffset write)
    {
        write=default;
        var point=post?edit.After:edit.Before;var at=point.Clock;
        int seq=row.I("Seq");
        if(!DecisionKeys(row) || seq<=0 || views.Count(v=>v.P("Seq").D()==seq)!=1 ||
           row.I("SandboxFrame")!=at.Frame || row.S("Stage")!=(post?"post_accept":"pre_action") ||
           row.S("Disposition")!=(post?"confirmed":"pre_action") ||
           row.P("Round").ValueKind!=JsonValueKind.Undefined && row.I("Round")!=edit.Round ||
           row.P("SubPhaseIndex").ValueKind!=JsonValueKind.Undefined && row.I("SubPhaseIndex")!=1 ||
           row.P("PhaseKind").ValueKind!=JsonValueKind.Undefined && row.S("PhaseKind")!="Interactive" ||
           !EchoedProjectClock(row,at.Observation,at.Time) ||
           row.P("CapturedAtUtc").Known() && DecisionUtc(row,"CapturedAtUtc")!=at.Time ||
           DecisionUtc(row,"TimestampUtc") is not {} saved || saved<at.Time || saved<done || saved>recorded ||
           decisionImages.Where(x=>x.Turn==edit.Turn && x.Seat==edit.Seat && !x.Opening &&
               x.Clock?.Observation==at.Observation).Take(2).ToArray() is not [var image] ||
           image.Clock!=at || image.Frame!=at.Frame || image.Owner!=point.Empire ||
           !image.Digest.Same(row.S("Sha256")))return false;
        write=saved;
        return true;
    }

    // Use the provider and request bindings after all three calls have been
    // inspected. A first input captured for a tool is not a decision marker.
    bool OrderPeriods(J[] stream,OrderEdit first,OrderEdit next)
    {
        for(int i=0;i<3;i++){
            var call=stream[i];int seq=call.I("CallSequence");
            if(call.S("PhaseKind")!="Interactive" || call.I("SubPhaseIndex")!=1 || call.I("SubPhase")!=1 ||
               call.I("Round")!=first.Round+i || !DecisionRequest(call,seq,first.Turn,first.Seat) ||
               !UpperDigest(call.S("RequestSha256")) || calls.Count(x=>x.S("RequestSha256").Same(call.S("RequestSha256")))!=1 ||
               NoticePeriod(call) is not {} period)return false;
            var marker=DecisionComparison(call);
            if(i==0){
                if(marker.State!="Unmarked" && (marker.State!="SameRead" ||
                   DecisionPoint(call.P("DecisionView")) is not {} point || !DecisionOrdered(point,first.Before.Clock)))
                    return false;
                continue;
            }
            var edit=i==1?first:next;
            if(marker is not {State:"SameRead",Source:"Action"} ||
               DecisionPoint(call.P("DecisionView"))!=edit.After.Clock ||
               NoticePeriod(stream[i-1]) is not {} issued || period.Done<=issued.Done ||
               edit.After.Clock.Time<=issued.Done)return false;
            // The published duration is rounded to 0.01 ms. Reserve its full
            // half step. This is a consistency bound, never a measured send.
            var batch=tools.Where(x=>x.I("ProviderCallSequence")==edit.Echo.Issued).ToArray();
            if(batch.Length!=edit.Echo.Tools || batch.Count(x=>x.Equals(edit.Child.Tool))!=1)return false;
            foreach(var tool in batch){
                if(!DecisionKeys(tool) || DecisionUtc(tool,"TimestampUtc") is not {} written || written<issued.Done ||
                   (period.Done-written).Ticks/10000m-0.005m<period.Ms)return false;
            }
        }
        return true;
    }

    bool OrderLedgerPair(OrderEdit first,OrderEdit next)
    {
        int t=first.Turn,e=first.Seat;
        bool Own(J row)=>row.I("Turn")==t && row.I("EmpireIndex")==e;
        int a=first.Echo.Issued,b=next.Echo.Issued,c=next.Echo.Received;
        if(first.Echo.Received!=b || first.Round+1!=next.Round || next.Turn!=t || next.Seat!=e ||
           first.Child.Id==next.Child.Id || first.Echo.ReceiptSha==next.Echo.ReceiptSha ||
           !OrderEditBound(first) || !OrderEditBound(next))return false;
        var stream=calls.Where(x=>x.I("EmpireIndex")==e && x.I("CallSequence")>=a && x.I("CallSequence")<=c).ToArray();
        if(!stream.Select(x=>x.I("CallSequence")).SequenceEqual([a,b,c]) || !stream.All(Own) ||
           !OrderPeriods(stream,first,next))return false;
        var own=orders.Where(Own).ToArray();
        int pos=Array.FindIndex(own,x=>x.S("ActionId")==first.Child.Id);
        if(pos<0 || pos+1>=own.Length || own[pos+1].S("ActionId")!=next.Child.Id)return false;
        var pages=views.Where(x=>x.I("Turn")==t && x.I("Seat")==e).ToArray();
        int start=Array.FindIndex(pages,x=>x.S("ActionId")==first.Child.Id);
        if(start<0 || start+3>=pages.Length)return false;
        for(int i=0;i<2;i++){
            var edit=i==0?first:next;var step=edit.Child;var cmd=own[pos+i];
            var pre=pages[start+2*i];var post=pages[start+2*i+1];
            if(own.Count(x=>x.S("ActionId")==step.Id || x.S("ReceiptId")==step.Tool.S("ReceiptId"))!=1 ||
               pages.Count(x=>x.S("ActionId")==step.Id)!=2 || !AttemptIds(cmd,step.Tool,1,0,1) ||
               cmd.S("ActionType")!="move_technology" || cmd.S("OrderType")!="OrderMoveTechnologyInQueue" ||
               !DecisionKeys(cmd) || cmd.S("PhaseKind")!="Interactive" || cmd.I("SubPhase")!=edit.Round ||
               DecisionUtc(cmd,"TimestampUtc") is not {} recorded ||
               DecisionUtc(step.Tool,"TimestampUtc") is not {} logged || logged<recorded ||
               DecisionUtc(stream[i],"TimestampUtc") is not {} done ||
               !OrderPageClock(pre,edit,false,done,recorded,out var opened) ||
               !OrderPageClock(post,edit,true,done,recorded,out var closed) || closed<opened ||
               cmd.S("Outcome")!="Applied" || !SuccessfulOrder(cmd) ||
               !attemptLinks.TryGetValue(cmd,out var links) || links is not [var link] ||
               link.Call!=edit.Echo.Issued || link.Digest!=edit.Echo.ReceiptSha || link.State!="ExactToolBody" ||
               link.Slot!=0 || link.Count!=1 || pre.S("ActionId")!=step.Id || post.S("ActionId")!=step.Id ||
               pre.S("Stage")!="pre_action" || post.S("Stage")!="post_accept" ||
               !pre.S("Sha256").Same(step.Pre) || !post.S("Sha256").Same(step.Post) ||
               post.I("Seq")!=step.Seq || pre.I("Seq")<=0 || pre.I("Seq")>=post.I("Seq") ||
               i==1 && pre.I("Seq")<=first.Child.Seq)return false;
        }
        return true;
    }

    // Index the original checks by their own observation span. Equal prices in
    // different slots remain non-comparable. No additional Check is generated.
    bool BoundOrderDifferences(OrderEdit first,OrderEdit next,int[] slots)
    {
        var read=first.After.Read;var other=next.Before.Read;
        string hash=first.Child.Post;
        if(!observationProof.TryGetValue(hash,out var o) || !queueSampleRanges.TryGetValue(o,out var span) ||
           span.Start<0 || span.End<=span.Start || span.End>checks.Count ||
           queueCrosschecks.Where(x=>x.View.Same(hash)).Take(2).ToArray() is not [var note] ||
           note.Turn!=first.Turn || note.Seat!=first.Seat || note.Frame!=read.F || note.Revision!=read.R ||
           note.Observation!=first.After.Clock.Observation || note.Native!=first.Proof.NativeAfter ||
           note.Relation!="OrderOnly" || note.ProjectedCount!=read.Native.Length || note.DepartmentCount!=read.Native.Length ||
           note.Moved!=slots.Length || note.Findings!=slots.Length || note.Updated!=read.Updated ||
           note.BookUpdated!=read.CatalogStamp || note.Later is not {Basis:"SameFrameLater",CheckedSamples:1} later ||
           later.Frame!=other.F || later.Revision!=other.R || later.DepartmentCount!=other.Native.Length ||
           !queueReadings.TryGetValue(hash,out var receipts) || receipts is not [var receipt] ||
           receipt.Channel!="ReorderedQueue" || receipt.Issued!=first.Echo.Issued ||
           receipt.Received!=next.Echo.Issued || receipt.Items!=read.Native.Length)return false;
        var raw=checks.GetRange(span.Start,span.End-span.Start)
            .Where(z=>z.Stage=="NativeQueue" && z.Key.StartsWith("Tech",StringComparison.Ordinal) && z.Status!="Match").ToArray();
        var diffs=discrepancies.Where(d=>d.PlayerViewSha256.Same(hash) && d.Stage=="NativeQueue" &&
            d.Field.StartsWith("Tech",StringComparison.Ordinal)).ToArray();
        if(raw.Length!=slots.Length*4 || diffs.Length!=slots.Length ||
           raw.Any(y=>y.Turn!=first.Turn || y.Seat!=first.Seat || y.Round!=0 || y.Frame!=read.F))return false;
        foreach(int i in slots){
            string label="TechQ"+i+".";
            var ai=read.Projected[i];var dep=read.Native[i];
            bool Field(string field,string status,string left,string right)=>
                raw.Where(y=>y.Key==label+field).ToArray() is [var row] && row.Status==status &&
                    row.Expected==left && row.Seen==right;
            if(ai.Era!=dep.Era || ai.Cost!=dep.Cost || ai.Invested!=dep.Invested ||
               !Field("Definition","Mismatch",ai.Key,dep.Key) ||
               !Field("Era","DifferentQueueItem",Number(ai.Era),Number(dep.Era)) ||
               !Field("Cost","DifferentQueueItem",Number(ai.Cost/1000m),Number(dep.Cost/1000m)) ||
               !Field("Invested","DifferentQueueItem",Number(ai.Invested/1000m),Number(dep.Invested/1000m)) ||
               diffs.Where(x=>x.Field==label+"Definition").ToArray() is not [var d] ||
               d.Clock!="AsOf" || d.Turn!=first.Turn || d.Seat!=first.Seat || d.Frame!=read.F || d.Revision!=read.R ||
               d.Projection!=ai.Key || d.Simulation!=dep.Key || d.Shown!=dep.Key || d.Result!="SimulationAgreesWithPlayer" ||
               d.QueueReading is not {Basis:"OrderOnly",LaterDiagnostic:"ProjectionConverged"} q ||
               q.LaterRevision!=other.R)return false;
        }
        return true;
    }

    object? ResearchOrderPair(OrderEdit first,OrderEdit next)
    {
        var a=first.Before;var b=first.After;var c=next.Before;var d=next.After;
        if(!OrderLedgerPair(first,next) || b.Read.F!=c.Read.F || b.Read.R+1!=c.Read.R ||
           b.Clock.Observation>=c.Clock.Observation || b.Clock.Time>=c.Read.Start ||
           b.TechnologyDigest!=c.TechnologyDigest || b.Read.Science.GetRawText()!=c.Read.Science.GetRawText() ||
           !a.Read.Projected.SequenceEqual(a.Read.Native) || !b.Read.Projected.SequenceEqual(a.Read.Native) ||
           QueueRelation(b.Read)!="OrderOnly" || !c.Read.Native.SequenceEqual(c.Read.Projected) ||
           !d.Read.Native.SequenceEqual(d.Read.Projected))return null;
        foreach(var p in new[]{b,c,d}){
            if(p.Empire!=a.Empire || p.Wrap!=a.Wrap || a.Source.Width!=p.Source.Width || a.Source.Height!=p.Source.Height ||
               p.Source.Snapshot.I("Process")!=a.Source.Snapshot.I("Process") ||
               p.Source.Snapshot.S("Token")!=a.Source.Snapshot.S("Token") ||
               p.Read.Stock!=a.Read.Stock || p.Read.Science.I("Rate")!=a.Read.Science.I("Rate") ||
               p.Read.Book.GetRawText()!=a.Read.Book.GetRawText())return null;
        }
        var slots=Enumerable.Range(0,b.Read.Native.Length).Where(i=>b.Read.Projected[i]!=b.Read.Native[i]).ToArray();
        if(slots.Length<2 || !BoundOrderDifferences(first,next,slots))return null;
        static object StampOf(OrderPoint p)=>new{Frame=p.Read.F,p.Clock.Observation,Revision=p.Read.R,
            SimulationFrame=p.Source.Actual.I("Frame"),QueueUpdated=p.Read.Updated,BookUpdated=p.Read.CatalogStamp};
        static object Edit(OrderEdit x)=>new{x.Round,x.Echo.Issued,x.Echo.Received,x.From,x.To,
            Pre=StampOf(x.Before),Post=StampOf(x.After)};
        var issued=calls.Single(x=>x.I("CallSequence")==first.Echo.Issued);
        var origin=DecisionPoint(issued.P("DecisionView"));
        return new{first.Turn,first.Seat,Items=b.Read.Native.Length,DefinitionMismatchSlots=slots,
            FirstDecision=origin.HasValue?"SameRead":"Unmarked",DecisionFrame=origin?.Frame,
            DecisionObservation=origin?.Observation,BothReceiverDecisions="SameReturnedActionRead",
            First=Edit(first),Next=Edit(next),Reading="PreviousOrderThenAlignedAtNextInput",
            AfterFirstCaptureTicks=(c.Read.Start-b.Clock.Time).Ticks};
    }

    object ResearchOrderWindows()
    {
        var rows=new List<object>();
        var byIssuer=researchEdits.ToLookup(x=>x.Echo.Issued);
        foreach(var first in researchEdits.OrderBy(x=>x.Echo.Issued))
            if(byIssuer[first.Echo.Issued].Count()==1 && byIssuer[first.Echo.Received].Take(2).ToArray() is [var next] &&
               ResearchOrderPair(first,next) is {} row)rows.Add(row);
        return new{DiagnosticOnly=true,ScoreCredit=0,HistoricalChanges=0,
            Scope="Two consecutive confirmed same-seat edits. The AI projection matched the earlier order at the first result. " +
                "It agreed with the unchanged department and player queue at the next input. Times describe observations only. " +
                "No cause, exact refresh time or absence of other seats' activity is inferred.",
            Windows=rows.Count,Rows=rows};
    }
}
