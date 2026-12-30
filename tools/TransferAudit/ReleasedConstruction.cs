using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    // A whole opening may show the earlier slots. This is not a tool reply,
    // nor does it demonstrate the current queue or completed construction.
    sealed record ConstructionCarry(int Turn,int Seat,int Source,int? FirstAttempt,int Count,int OldReceipts,
        int OldDetails,int NativeTargets,string Status,int OpeningDetails);
    // Only exact notices emitted by NotebookStorageNotice.For in the same turn.
    static IEnumerable<string> AllowedConstructionNotices(int turn,string nl){
        yield return "";
        const string pin="pinMilestone (280 UTF-16 units)",chronicle="chronicle (2400 UTF-16 units)";
        foreach(string what in new[]{pin,chronicle,pin+", "+chronicle})
            yield return $"- [Storage notice T{turn}] Shortened on write: {what}. "+
                "Only the stored portion is available in the notebook. Keep essential information first."+nl;
    }

    readonly List<ConstructionCarry> constructionCarry=[];

    void CheckConstructionCarry(Func<J,J> request,Func<string,int,int,int,string,bool,J> read)
    {
        if(preparation)return;
        foreach(var batch in outcomes.GroupBy(x=>x.Sequence)){
            var group=batch.ToArray();var x=group[0];
            // Single-action add tools only. Do not substitute for mixed, partial,
            // multi-action, wake-up, research, move or removal checks.
            if(!group.All(o=>o.Returned=="LastBatch" && o.Tool=="city_queue" &&
                o.Action=="enqueue_construction" && o.Ordinal==0))continue;
            var next=calls.Where(c=>c.I("EmpireIndex")==x.Seat && c.I("CallSequence")>x.Sequence)
                .OrderBy(c=>c.I("CallSequence")).FirstOrDefault();
            int targetCount=group.Count(o=>directTargets.Where(a=>ReferenceEquals(a.Order,o)).ToArray() is [var h] &&
                ConfirmedTarget(h) && h.Evidence.Evidence=="ConstructionInsertedAtTarget");
            string state=CheckConstructionOpening(group,next,request,read,out int detail);
            constructionCarry.Add(new(x.Turn,x.Seat,x.Sequence,next.Known()?next.I("CallSequence"):null,group.Length,
                group.Count(boundCount.Contains),group.Count(boundDetail.Contains),targetCount,state,detail));
        }
    }

    string CheckConstructionOpening(Outcome[] group,J next,Func<J,J> request,Func<string,int,int,int,string,bool,J> read,out int detail)=>
        ReleasedQueueScope(group,next,request,read,out detail,null);

    string ReleasedQueueScope(Outcome[] group,J next,Func<J,J> request,Func<string,int,int,int,string,bool,J> read,out int detail,CarryChain? chain)
    {
        detail=0;
        var x=group[0];int s=x.Sequence,t=x.Turn,e=x.Seat,r=x.Round;
        if(!next.Known())return "NoSameSeatSuccessor";
        if(group.Any(o=>o.Turn!=t || o.Seat!=e || o.Round!=r || o.Sequence!=s ||
           o.Receipt!="LastBatch" || o.Acknowledged!="Match" || o.State!="Match"))return "OutsideSerialScope";
        int n=next.I("CallSequence");
        if(next.I("Turn")!=t+1 || next.I("EmpireIndex")!=e || next.I("Round")!=1 ||
           next.I("CallIndexWithinTurn")!=1 || next.I("SubPhaseIndex")!=1 || next.S("PhaseKind")!="Interactive" ||
           n<=s || calls.Count(c=>c.I("CallSequence")==n)!=1 ||
           calls.Any(c=>c.I("EmpireIndex")==e && c.I("Turn")==t+1 && c.I("CallSequence")<n))return "NotFirstOpening";
        if(s<1 || t<1 || e<0 || r<1 || string.IsNullOrWhiteSpace(game) || string.IsNullOrWhiteSpace(load) ||
           calls.Where(c=>c.I("CallSequence")==s).ToArray() is not [var src] || src.I("Turn")!=t ||
           src.I("EmpireIndex")!=e || src.I("Round")!=r || src.I("SubPhaseIndex")!=1 ||
           src.S("PhaseKind")!="Interactive" || src.I("CallIndexWithinTurn")!=r ||
           !SignPassage(src) || !SignPassage(next) || src.S("ServedModel")!=next.S("ServedModel"))return "UnverifiedPassage";
        if(gateProofs.Where(a=>a.Turn==t && a.Seat==e).ToArray() is not
           [{State:"Linked",SuccessfulGates:1,ReadyOrders:1,Phases:[var release]}] ||
           release.ProviderCall!=s || release.Kind!="Interactive" || release.Phase!=1 || release.Round!=r ||
           release.Clock!="FrameAndObservation" || release.AdvisorySource!="GateDecision" ||
           release.Observation is not >0)return "UnboundRelease";
        bool Bound(string stage,int seat,string key)=>checks.Where(c=>c.Stage==stage && c.Turn==t && c.Seat==seat &&
           c.Round==0 && c.Key==key).ToArray() is [{Status:"Match"}];
        if(!new[]{"SingleReadyOrder","BoundEndTurnAndWakes","Ledger","SessionMarker","Submitted","EngineReady"}
            .All(k=>Bound("TurnRelease",e,k)) ||
           !new[]{"Controllers","NoRoundCap","Barrier","NextTurn","NextFrame"}.All(k=>Bound("TurnTransition",-1,k)))
            return "UnboundTransition";
        var batch=tools.Where(b=>b.I("ProviderCallSequence")==s).ToArray();
        var hashes=src.List("ReturnedToolDigests").Select(v=>v.Value()).ToArray();
        var menu=request(src).List("tools").Select(z=>z.At("function.name").Value()).ToArray();
        int orderedTools=chain?.Tools??group.Length;
        if(orderedTools<=0 || batch.Length<=orderedTools || !OneToOne(batch,hashes) ||
           !batch.Select(k=>ToolDigest(k.S("ToolCallId"),k.S("ToolName"),k.S("ArgumentsJson"))).SequenceEqual(hashes,StringComparer.OrdinalIgnoreCase) ||
           batch.Any(b=>!UniqueKeys(b) || !b.B("Succeeded") || b.S("ErrorCode")!="" || b.I("Turn")!=t ||
               b.I("EmpireIndex")!=e || b.I("Round")!=r || b.P("PendingVerification").ValueKind!=JsonValueKind.False ||
               menu.Count(k=>k==b.S("ToolName"))!=1) ||
           batch[..^1].Any(b=>b.P("IsEndTurnGate").ValueKind!=JsonValueKind.False) ||
           batch[orderedTools..^1].Any(b=>!EditMetaOnly(b,t,e,r)))return "UnboundBatch";
        var gate=batch[^1];var g=gate.P("Delivery");
        if(gate.S("ToolName")!="end_turn" || !gate.B("IsEndTurnGate") || !gate.P("GateDecision").B("Allowed") ||
           gate.P("DegradedSoftGatePass").ValueKind!=JsonValueKind.False || gate.I("VerifiedActions")!=0 ||
           gate.P("OrderRows").Known() && gate.I("OrderRows")!=0 ||
           Digest(gate.S("ToolCallId"))!=release.CallIdDigest || release.ReplyDigest!=g.S("BodySha256") ||
           g.I("ReturnedObservation")!=release.Observation || g.I("ReturnedFrame")!=release.Frame ||
           Stamp(g,"ReturnedCapturedAtUtc") is not {} released)return "UnboundGate";
        if(!openings.TryGetValue((t+1,e),out int opening) || opening<=release.Frame ||
           !signOpeningHashes.TryGetValue((t+1,e),out string? h) || h.Length!=64 || !h.All(char.IsAsciiHexDigit))
            return "NoOpeningClock";
        bool Scope(J m,int turn,int frame)=>m.S("GameId")==game && m.S("LoadId")==load && m.I("EmpireIndex")==e &&
            m.I("Turn")==turn && m.I("SandboxFrame")==frame && m.B("IsAlive") && !m.P("WorldSeed").Known();
        var initial=read($"turns/turn_{t+1:D4}/empire_{e}/human_view.json.gz",t+1,e,opening,h,true);
        var meta=initial.P("Meta");
        if(!Scope(meta,t+1,opening) || meta.I("SeatObservationSequence")<=release.Observation ||
           Stamp(meta,"CapturedAtUtc") is not {} received || received<=released)return "OpeningScope";
        if(chain!=null)return CheckQueueChain(chain,group,batch,request(next),initial,release,read);
        int budget=1200,shown=0;var expected=new List<string>();var generic=new List<string>();
        string? previous=null;int previousSeq=0;
        for(int i=0;i<group.Length;i++){
            var row=group[i];var b=batch[i];var d=b.P("Delivery");var w=b.P("Observation");
            string receipt=b.S("ReceiptId"),tool=b.S("ToolCallId"),id=tool+"_0";
            if(b.S("ToolName")!="city_queue" || b.I("OrderRows")!=1 || b.I("VerifiedActions")!=1 ||
               !QueueReceiptKey(receipt) || tools.Count(k=>k.S("ReceiptId").Same(receipt))!=1 ||
               orders.Where(k=>k.S("ReceiptId").Same(receipt)).ToArray() is not [var a] || !UniqueKeys(a) ||
               a.S("ReceiptId")!=receipt || a.S("ToolCallId")!=tool || a.S("ActionId")!=id ||
               a.I("Turn")!=t || a.I("EmpireIndex")!=e || a.I("Round")!=r || a.I("SubPhase")!=r ||
               a.I("SubPhaseIndex")!=1 || a.S("PhaseKind")!="Interactive" || a.S("Outcome")!="Applied" ||
               !SuccessfulOrder(a) || a.S("ActionType")!=row.Action || a.S("OrderType")!="OrderEnqueueConstructible" ||
               !byAction.TryGetValue((t,e,id),out var candidates) || candidates is not [var earlier] ||
               !ReferenceEquals(earlier,row) || w.S("GameId")!=game || w.S("LoadId")!=load ||
               w.I("Turn")!=t || w.I("EmpireIndex")!=e || w.I("InputFrame")!=row.InputFrame ||
               w.I("ReturnedFrame")!=row.Frame || w.List("ActionIds").ToArray() is not [var single] || single.Value()!=id)
                return "UnboundOrder";
            var pair=views.Where(k=>k.I("Turn")==t && k.I("Seat")==e && k.S("ActionId")==id).OrderBy(k=>k.I("Seq")).ToArray();
            if(pair is not [var start,var end] || pair.Any(k=>k.S("ActionType")!=row.Action || k.S("ToolName")!=row.Tool ||
               k.I("Seq")<=0 || views.Count(z=>z.I("Seq")==k.I("Seq"))!=1 || k.S("Sha256").Length!=64 ||
               !k.S("Sha256").All(char.IsAsciiHexDigit) || k.S("RelativePath")=="") ||
               start.I("Seq")<=previousSeq || start.I("Seq")>=end.I("Seq") || start.S("Stage")!="pre_action" || end.S("Stage")!="post_accept" ||
               start.I("SandboxFrame")!=row.InputFrame || end.I("SandboxFrame")!=row.Frame ||
               start.S("Sha256").Same(end.S("Sha256")) || previous!=null && !start.S("Sha256").Same(previous))return "UnboundViews";
            J View(J k)=>read(k.S("RelativePath"),t,e,k.I("SandboxFrame"),k.S("Sha256"),false);
            var left=View(start);var right=View(end);
            if(!Scope(left.P("Meta"),t,row.InputFrame) || !Scope(right.P("Meta"),t,row.Frame) ||
               !DraftCancellationClock(b,left,right) || d.I("ReturnedObservation")>=release.Observation ||
               Stamp(d,"ReturnedCapturedAtUtc") is not {} at || at>=released)return "UnboundClocks";
            previous=end.S("Sha256");previousSeq=end.I("Seq");
            // Visible historical facts only. Omitted entries never earn matching credit.
            if(i>=12)continue;
            if(!queueMemory.TryGetValue((t,e,id),out var edit) || edit.Removed || edit.Move!=null ||
               edit.City!=a.P("Parameters").P("settlementGuid").Value() || FinalEdits(b,[a],row.Frame) is not {Length:>0} choice)
                return "UnknownHistoricalDetail";
            if(choice.Length>budget)choice="";
            else{budget-=choice.Length;shown++;}
            generic.Add($"city_queue verified=1 F{row.Frame}");
            expected.Add($"city_queue{choice} verified=1 F{row.Frame}");
        }
        if(group[^1].Frame!=release.Frame)return "UnboundGateFrame";
        if(group.Length>12){
            string extra=$" (+{group.Length-12} more tools)";
            expected[^1]+=extra;generic[^1]+=extra;
        }
        var doc=request(next);
        if(!TypedMemoryHeader(doc,t,e,expected.ToArray(),construction:true)){
            // A complete, precisely dated count-only line is never specific.
            return !group.Any(boundDetail.Contains) && TypedMemoryHeader(doc,t,e,generic.ToArray(),construction:true)
                ?"WholeHistoricalCount":"UnboundHeader";
        }
        detail=shown;
        return shown==group.Length?"WholeHistoricalDetail":"BudgetLimitedHistory";
    }
}
