using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A requested slot and an observed slot are different facts. This file
    // neither changes NoDirectPair in the earlier table nor marks a move exact.
    sealed record ResearchPull(string Technology,string Parent,int From,int Requested,int Actual,int ParentFrom,
        int ParentAfter,bool WholeOrderUnchanged,string Heading);
    sealed record ResearchConstraintRow(int Turn,int Seat,int Round,int Call,int Receiver,int Before,int After,int Items,
        ResearchPull Selection,string OriginalRule,string BodySha256,string InputSha256,string OutputSha256,
        string BeforeNativeSha256,string AfterNativeSha256,bool RequestedSlotReached=false,int ScoreCredit=0);
    readonly List<ResearchConstraintRow> constrainedScience=[];

    // Only a single child moving ahead of one independently listed queue
    // parent. Additional alternatives in the technology tree are not links.
    static ResearchPull? ResearchPullReceipt(ActionWitness w,string rule)
    {
        if(w.Kind!="move_technology" || w.Order!="OrderMoveTechnologyInQueue" ||
           !WholeObject(w.Args,3) || !WholeObject(w.Parameters,3) || CheckSelection(w) is not {} edit ||
           OrderedState(w.Before,w.T,w.Seat,"") is not {} old || OrderedState(w.After,w.T,w.Seat,"") is not {} latest)return null;
        var prior=old.Rows.Select(v=>v.S("DefinitionName")).ToList();
        var final=latest.Rows.Select(v=>v.S("DefinitionName")).ToArray();
        int from=w.Args.I("from"),to=w.Args.I("to");
        if(to<0 || from<=to || from>=prior.Count || prior.Count!=final.Length)return null;
        string child=prior[from];
        if(old.Edges.Where(v=>v.Child==child).Take(2).ToArray() is not [var link])return null;
        string parent=link.Parent;int origin=prior.IndexOf(parent);
        bool Supports(J v)=>v.P("Technology").List("AllTechnologies").Where(z=>z.S("DefinitionName")==child)
            .Take(2).ToArray() is [var node] && node.S("State")=="LockedByTechnology" && FieldFalse(node,"PrerequisiteSatisfied") &&
            node.List("Prerequisites").Count(x=>x.Value()==parent)==1;
        if(origin<to || origin>=from || !Supports(w.Before) || !Supports(w.After))return null;
        var expected=prior.ToList();
        expected.RemoveAt(from);expected.RemoveAt(origin);expected.Insert(to,parent);expected.Insert(to+1,child);
        bool same=prior.SequenceEqual(final);
        if(!expected.SequenceEqual(final) || final[to]!=parent || final[to+1]!=child ||
            (to+1==from)!=same || rule!=(same?"NoEffectiveResearchMove":"ResearchPositionAdjusted"))return null;
        var lines=w.Body.Split('\n');
        if(lines.Length!=final.Length+3)return null;
        // Feedback is joined with LF. The timeline alone is built with AppendLine.
        // Validate the exact wire shape before interpreting its list entries.
        if(w.Body.Contains('\r')){
            if(lines[0].Contains('\r') || lines[1].Contains('\r') || lines[^1].Contains('\r'))return null;
            for(int i=2;i<lines.Length-1;i++){
                if(!lines[i].EndsWith('\r') || lines[i].IndexOf('\r')!=lines[i].Length-1)return null;
                lines[i]=lines[i][..^1];
            }
        }
        if(lines[1]!=w.Primary.S("VerificationMessage") ||
            !lines[2].StartsWith("- **Live Research Queue (",StringComparison.Ordinal) ||
            !PrintedResearch(w.After.P("Technology"),latest.Rows,w.Body,out var count,out _) || count!=final.Length ||
            !PrintedRowIdentities(w.Body,latest.Rows,true,1,1) || lines.Skip(3).Any(r=>!r.StartsWith("  - `[",StringComparison.Ordinal)))return null;
        string noop=same?$"OK (no-op: dependency constraint kept {parent} ahead of {child}). ":"";
        string pairs=$"Both reads link parent {parent} [{origin}] to [{to}] and child {child} [{from}] to [{to+1}]. The game can move linked entries together.";
        if(!Enumerable.Range(1,3).Any(i=>lines[1]==noop+$"Confirmed move_technology in frame {w.Frame}. Observations={i}. "+edit.Label+" "+pairs))
            return null;
        const string tail=" Attempted 1/1. Matched replies 1.";
        string observed=same?"Queue order unchanged.":"Queue order changed.";
        string explicitResult=$"SUCCESS Research order accepted. {observed} Requested slot [{to}], actual [{to+1}].";
        string status=lines[0]=="SUCCESS Queue edits confirmed."+tail?"OriginalGeneric":
            lines[0]==explicitResult+tail?"ExplicitPosition":"";
        return status==""?null:new(child,parent,from,to,to+1,origin,to,same,status);
    }

    void NoteResearchConstraint(ActionWitness w,J tool,TargetAssessment result,Check[] facts)
    {
        var id=tool.S("ToolCallId");var receipt=tool.S("ReceiptId");var d=tool.P("Delivery");
        int f=w.Before.P("Meta").I("SandboxFrame"),e=w.Seat;
        if(w.Phase!=1 || w.Delivery!=null || w.Kind!="move_technology" || result.State!="Constrained" ||
           result.Evidence is not ("NoEffectiveResearchMove" or "ResearchPositionAdjusted") ||
           !researchReceivers.TryGetValue(tool,out var echo) || !echo.Immediate || echo.Tools<=0 ||
           echo.Issued!=tool.I("ProviderCallSequence") || echo.ActionSha!=Digest(id) || echo.ReceiptSha!=Digest(receipt) ||
           echo.Round!=w.Round+1 || !transitProviders.Contains(echo.Issued) || !TrespassReceiver(w,tool,echo.Received) ||
           !QueueReceiptKey(receipt) || !FieldFalse(tool,"IsEndTurnGate") || tool.S("ErrorCode")!="" ||
           w.Primary.S("ActionId")!=id+"_0" || w.Primary.I("OutcomeKind")!=1 || !SuccessfulOrder(w.Primary) ||
           new[]{"MovementAlert","PanelAlert","OrderText","ReadAlert"}.Any(k=>d.P(k).Known()) ||
           orders.Where(x=>x.S("ReceiptId").Same(receipt)).Take(2).ToArray() is not [var row] ||
           !OwnSingleActionBound(w,row,tool,0,1,"research_queue") || !SuccessfulOrder(row) ||
           !attemptLinks.TryGetValue(row,out var links) || links is not [{Slot:0,Count:1,State:"ExactToolBody"} entry] ||
           entry.Digest!=echo.ReceiptSha || entry.Call!=echo.Issued ||
           row.S("VerificationMessage")!=w.Primary.S("VerificationMessage") ||
           result.Pre is not {Length:64} || result.Post is not {Length:64} || result.Pre.Same(result.Post) ||
           !directByView.TryGetValue(result.Pre,out var a) || !directByView.TryGetValue(result.Post,out var b) ||
           !WitnessPair(a,b,w.T,e,f,w.Frame) || a.NativeSha256!=result.NativeBefore || b.NativeSha256!=result.NativeAfter ||
           !PositiveId(w.Before.At("Meta.EmpireGuid").Value()) || !SameData(w.Before.At("Meta.EmpireGuid"),w.After.At("Meta.EmpireGuid")) ||
           !(Stamp(w.Before.P("Meta"),"CapturedAtUtc")<Stamp(b.Snapshot,"BeganUtc")))return;
        bool Bound(SimulationWitness s,J v){
            var q=v.P("Technology");var raw=s.Actual.P("Science");
            return s.Snapshot.S("Game")==game && s.Snapshot.S("Load")==load && s.Snapshot.I("Turn")==w.T &&
                s.Snapshot.I("Frame")==s.Frame && Stamp(s.Snapshot,"Utc")<=Stamp(v.P("Meta"),"CapturedAtUtc") &&
                Digest(s.Actual.GetRawText())==s.NativeSha256 && ResearchList(raw,s.Scale,out _) &&
                ReadResearchBook(v,s.Actual,w.T,e,s.Frame,s.Scale).State=="Match" &&
                SameScience(raw,q.List("Queue").ToArray(),q,e,s.Scale);
        }
        if(!Bound(a,w.Before) || !Bound(b,w.After) ||
           ScienceEditTarget(w,a.Actual.P("Science"),b.Actual.P("Science"),a.Scale).Evidence!=result.Evidence ||
           facts.Any(z=>z.Stage is ("GameEffect" or "FeedbackFacts" or "ExecutionPair" or "OrderReceipt" or "ActionFrames") &&
               (z.Status!="Match" || z.Seat!=e || z.Turn!=w.T || z.Round!=w.Round)) ||
           facts.Count(z=>z.Stage=="GameEffect" && z.Key=="move_technology.IndexAndRows" && z.Frame==w.Frame)!=1 ||
           !new[]{"OrderConfirmation","SelectedChange","RemainingSlots"}.All(k=>facts.Count(z=>z.Stage=="FeedbackFacts" &&
               z.Frame==w.Frame && z.Key=="move_technology."+k)==1) || ResearchPullReceipt(w,result.Evidence) is not {} receiptFact)return;
        constrainedScience.Add(new(w.T,e,w.Round,echo.Issued,echo.Received,f,w.Frame,w.After.P("Technology").List("Queue").Count(),
            receiptFact,result.Evidence,Digest(w.Body),result.Pre,result.Post,a.NativeSha256,b.NativeSha256));
    }

    object ConstrainedResearchReport()
    {
        bool Signed(int seq,int seat,int turn,int round)=>transitProviders.Contains(seq) &&
            calls.Where(x=>x.I("CallSequence")==seq).Take(2).ToArray() is [var call] && SignPassage(call) &&
            call.I("EmpireIndex")==seat && call.I("Turn")==turn && call.I("Round")==round;
        return new{DiagnosticOnly=true,ScoreCredit=0,Scope="Observed single-parent adjustment only. No requested-slot credit.",
            Rows=constrainedScience.Where(x=>Signed(x.Call,x.Seat,x.Turn,x.Round) && Signed(x.Receiver,x.Seat,x.Turn,x.Round+1))};
    }
}
