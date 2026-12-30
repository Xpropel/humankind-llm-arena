using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static bool TrespassBinding(ActionWitness w,J action,J tool,J pre,J post,int n,int total)
    {
        var id=tool.S("ToolCallId");var witness=tool.P("Observation");var d=tool.P("Delivery");
        if(n!=0 || total!=1 || w.Phase!=1 || w.Round<=0 || !UniqueKeys(tool) || !UniqueKeys(action) ||
           tool.S("ToolName")!="grievance" || string.IsNullOrWhiteSpace(id) || tool.I("Turn")!=w.T ||
           tool.I("EmpireIndex")!=w.Seat || tool.I("Round")!=w.Round || tool.I("ProviderCallSequence")<=0 ||
           tool.I("OrderRows")!=1 || tool.I("VerifiedActions")!=1 || !tool.B("Succeeded") ||
           tool.P("PendingVerification").ValueKind!=JsonValueKind.False || tool.P("IsEndTurnGate").ValueKind!=JsonValueKind.False ||
           tool.S("ErrorCode")!="" || !Guid.TryParseExact(tool.S("ReceiptId"),"N",out var key) || key==Guid.Empty ||
           action.S("ReceiptId")!=tool.S("ReceiptId") || action.S("ToolCallId")!=id || action.S("ActionId")!=id ||
           action.S("ActionType")!=w.Kind || action.S("OrderType")!=w.Order || action.S("Outcome")!="Applied" ||
           action.I("Turn")!=w.T || action.I("EmpireIndex")!=w.Seat || action.I("Round")!=w.Round ||
           action.I("SubPhaseIndex")!=w.Phase || action.I("SubPhase")!=w.Round || action.S("PhaseKind")!="Interactive" ||
           !SuccessfulOrder(action) || !OrderedPairs(action.P("Parameters"),w.Parameters) || w.Primary.S("ActionId")!=id ||
           w.Primary.S("VerificationMessage")!=action.S("VerificationMessage") || !DraftCancellationClock(tool,w.Before,w.After) ||
           witness.S("GameId")!=w.Before.At("Meta.GameId").Value() || witness.S("LoadId")!=w.Before.At("Meta.LoadId").Value() ||
           witness.I("Turn")!=w.T || witness.I("EmpireIndex")!=w.Seat || witness.I("InputFrame")!=d.I("InputFrame") ||
           witness.I("ReturnedFrame")!=w.Frame || witness.List("ActionIds").ToArray() is not [var link] || link.Value()!=id ||
           pre.S("Stage")!="pre_action" || post.S("Stage")!="post_settle" || pre.I("Seq")<1 || (long)pre.I("Seq")+1!=post.I("Seq") ||
           pre.I("SandboxFrame")!=d.I("InputFrame") || post.I("SandboxFrame")!=w.Frame ||
           pre.S("Sha256").Same(post.S("Sha256")))return false;
        return new[]{pre,post}.All(v=>v.S("ActionId")==id && v.S("ActionType")==w.Kind && v.S("ToolName")=="grievance" &&
            v.I("Turn")==w.T && v.I("Seat")==w.Seat && v.S("Sha256").Length==64 && v.S("Sha256").All(char.IsAsciiHexDigit));
    }

    // The ordinary proof has already checked the typed assistant echo,
    // request hash, role and exact untrimmed text of this tool message.
    bool TrespassReceiver(ActionWitness w,J tool,int receiving)
    {
        int seq=tool.I("ProviderCallSequence");
        if(w.Delivery!=null || receiving<=seq || calls.Where(x=>x.I("CallSequence")==seq).ToArray() is not [var first] ||
           calls.Where(x=>x.I("CallSequence")==receiving).ToArray() is not [var next] || !SignPassage(first) ||
           !Valid(next) || !UpperDigest(next.S("RequestSha256")) || next.S("FinishReason")!="tool_calls" ||
           next.B("OutputCapExceeded") || next.S("ErrorMessage")!="" || next.S("ParseError")!="" ||
           next.I("PromptTokens")<=0 || next.I("CompletionTokens")<=0 || next.S("ServedModel")!=first.S("ServedModel") ||
           calls.Any(x=>x.I("EmpireIndex")==w.Seat && x.I("CallSequence")>seq && x.I("CallSequence")<receiving))return false;
        bool At(J x,int r)=>x.I("Turn")==w.T && x.I("EmpireIndex")==w.Seat && x.I("Round")==r &&
           x.I("SubPhaseIndex")==1 && x.I("SubPhase")==1 && x.S("PhaseKind")=="Interactive" && x.I("CallIndexWithinTurn")==r;
        return At(first,w.Round) && At(next,w.Round+1);
    }

    void CheckTrespassBatch(ActionWitness w,J action,J tool,J pre,J post,int position,int count,int receiving)
    {
        var f=TrespassBinding(w,action,tool,pre,post,position,count)?ReadTrespasses(w):null;
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,BatchRenounceKey,"confirmed",f==null?"":"confirmed",
            f==null?"UnboundRenunciationBatch":null);
        if(f==null)return;
        string actual=w.Primary.S("VerificationMessage");var d=tool.P("Delivery");
        bool old=actual==f.Summary,expanded=actual==f.Expanded;
        bool exact=UpperDigest(d.S("BodySha256")) && VerifiedBody(d,w.Body)==w.Body && !d.P("OrderText").Known() &&
            !d.P("ReadAlert").Known() && !d.P("PanelAlert").Known() && w.Body=="SUCCESS: "+actual;
        bool receiver=TrespassReceiver(w,tool,receiving);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"Grievance.BatchIdsAndRenunciation","shown",
            (old||expanded) && exact?"shown":"different",w.Delivery??(!receiver?"UnboundBatchReceiver":null));
        CheckValue("GrievanceDetail",w.T,w.Seat,w.Round,w.Frame,"TrespassDetail","observed","",
            !receiver || !exact?"NoExactReceipt":old?"ActionAndIdsOnly":expanded?"SelectedRowsAndObservedStatus":"Unverified");
    }

    static TargetAssessment TrespassTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] checks)
    {
        if(checks.Where(c=>c.Stage=="GameEffect" && c.Key==BatchRenounceKey).ToArray() is not [var row] ||
           row.Status!="Match" || row.Turn!=w.T || row.Seat!=w.Seat || row.Round!=w.Round || row.Frame!=w.Frame ||
           ReadTrespasses(w) is not {} fact || !WitnessPair(a,b,w.T,w.Seat,fact.First,w.Frame))
            return Unread("UnboundTrespassBatch");
        // Previous readers filter this category out of OwnGrievances.
        // Neither that empty array nor the generic flag supplies a history.
        if(new[]{a,b}.All(x=>x.Snapshot.P("OwnTrespassingReadback").ValueKind==JsonValueKind.Undefined &&
           x.Actual.P("OwnTrespassingReadback").ValueKind==JsonValueKind.Undefined &&
           x.Actual.P("OwnTrespassingGrievances").ValueKind==JsonValueKind.Undefined))
            return new("OutsideScope","OwnTrespassingNotSampled");
        foreach(var snapshot in new[]{a,b}){
            var outer=snapshot.Snapshot;var sim=snapshot.Actual;
            if(snapshot.Scale!=1000 || outer.I("Version")!=1 || outer.I("DetailSchema")!=3 || outer.I("One")!=snapshot.Scale ||
               outer.I("Turn")!=w.T || outer.I("Frame")!=snapshot.Frame || sim.I("Frame")!=(long)snapshot.Frame+1 ||
               snapshot.Width!=w.Before.At("Meta.WorldWidth").D() || snapshot.Height!=w.Before.At("Meta.WorldHeight").D() ||
               snapshot.Width!=w.After.At("Meta.WorldWidth").D() || snapshot.Height!=w.After.At("Meta.WorldHeight").D() ||
               outer.I("OwnTrespassingReadback")!=1 || sim.I("OwnTrespassingReadback")!=1 || !HasRows(sim,"OwnTrespassingGrievances"))
                return Unread("NoScopedTrespassingReadback");
            var entries=sim.List("OwnTrespassingGrievances").ToArray();
            if(entries.Length!=fact.Chosen.Length || entries.Any(x=>!WholeObject(x,10) || x.I("Viewer")!=w.Seat ||
              x.I("Peer")!=fact.Peer || x.I("Slot")<0 || x.S("Kind")!="Trespassing" || x.S("Gain")!="Money" ||
              x.P("Superseded").ValueKind is not (JsonValueKind.False or JsonValueKind.True) ||
              x.P("Renounced").ValueKind is not (JsonValueKind.False or JsonValueKind.True) ||
              x.P("Demand").ValueKind!=JsonValueKind.Number || !x.P("Demand").TryGetInt32(out _) ||
              x.I("Observed")<0 || x.I("Duration")<=0))return Unread("IncompleteOwnTrespassSet");
            foreach(var selected in fact.Chosen){
                if(entries.Where(k=>k.I("Slot")==selected.Slot).ToArray() is not [var g] ||
                   g.I("Observed")!=selected.Born || g.I("Duration")!=selected.Duration)
                    return Unread("NoUniqueOwnTrespassSlot");
                if(g.I("Demand")!=-1 || g.B("Superseded") || g.B("Renounced")!=(snapshot.Frame==w.Frame))
                    return Observed(false,"OwnTrespassRenunciationConflict");
            }
        }
        return Observed(true,"OwnSelectedTrespassesRenouncedNoLinkedDemand");
    }
}
