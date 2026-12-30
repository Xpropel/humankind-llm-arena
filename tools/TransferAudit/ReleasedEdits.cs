using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A carried observation does not contain the original tool reply and cannot
    // attest the next turn's queue. No additions to the scoring sets here.
    sealed record ReleasedEdit(int Turn,int Seat,int Source,int? Receiver,int Frame,string Action,
        bool ExistingSpecific,bool ExistingAligned,string Status);

    static bool EditMemoryHeader(J request,int t,int e,string[] expected)=>
        TypedMemoryHeader(request,t,e,expected,false);

    static bool TypedMemoryHeader(J request,int t,int e,string[] expected,bool construction)
    {
        if(expected.Length is <1 or >12 || !UniqueKeys(request) ||
           request.List("messages").ToArray() is not [var first,var user] || first.S("role")!="system" ||
           user.S("role")!="user" || first.S("content")=="" || user.S("content")=="")return false;
        const string mark="<!-- LAYER 4: PERSISTENT CROSS-TURN STRATEGIC MEMORY NOTEBOOK -->";
        const string title="## [L4] Persistent Cross-Turn Strategic Memory Notebook";
        const string start="- [Final batch ";
        string heading=title+$" (\u0060save_notes\u0060 — Last Updated Turn \u0060{t}\u0060)";
        const string end="- _Soft target: \u0060~2000\u0060 chars per section (omitted fields stay intact). Same-turn \u0060save_notes.note\u0060 and "+
            "\u0060end_turn.summary\u0060 automatically merge into one deduplicated \u0060[T{turn}]\u0060 chronicle entry; full notebook incl. every pin & chronicle entry: \u0060view_panel(tab=\"notes\")\u0060._";
        string line=start+$"T{t} E{e}] "+string.Join(" | ",expected)+
            ". Prior observations only. Check the current state for arrival and completion.";
        string text=user.S("content");
        foreach(string token in new[]{mark,title,start})
            if(first.S("content").Contains(token,StringComparison.OrdinalIgnoreCase) ||
               text.IndexOf(token,StringComparison.OrdinalIgnoreCase)<0 ||
               text.IndexOf(token,StringComparison.OrdinalIgnoreCase)!=text.LastIndexOf(token,StringComparison.OrdinalIgnoreCase))return false;
        // Delimit the exact issuer's four-line header, before any saved note.
        int i=text.IndexOf(mark,StringComparison.Ordinal);
        if(i<0 || i>0 && text[i-1]!='\n')return false;
        foreach(string nl in new[]{"\r\n","\n"}){
            foreach(string notice in construction?AllowedConstructionNotices(t,nl):new[]{""}){
                string exact=mark+nl+heading+nl+notice+line+nl+end+nl+nl+"### [L4.1] ";
                if(text.AsSpan(i).StartsWith(exact,StringComparison.Ordinal))return true;
            }
        }
        return false;
    }

    static string EditRule(Outcome o)=> (o.Tool,o.Action) switch {
        ("city_queue","reorder_construction")=>"ExactConstructionPermutation",
        ("city_workers","adjust_workplace_population")=>"ExactSpecialistTransfer",
        ("research_queue","move_technology")=>"ExactResearchPosition",
        _=>""
    };

    bool EditMetaOnly(J b,int turn,int seat,int round)
    {
        if(b.I("VerifiedActions")!=0)return false;
        if(b.S("ToolName")=="send_feedback")return b.I("OrderRows")==0;
        return b.S("ToolName")=="save_notes" && b.I("OrderRows")==1 &&
            orders.Where(a=>a.I("Turn")==turn && a.I("EmpireIndex")==seat &&
                a.S("ToolCallId")==b.S("ToolCallId")).ToArray() is [var note] &&
            note.I("Round")==round && note.S("ActionId")==b.S("ToolCallId") &&
            note.S("Outcome")=="NotGameOrder" && note.S("ActionType")=="update_strategic_scratchpad" &&
            note.S("OrderType")=="EmpireMemoryScratchpad" && note.S("OrderResponse")=="NotGameOrder" &&
            note.B("Succeeded") && note.P("IsTimeout").ValueKind==JsonValueKind.False &&
            !note.P("PostOrderResponse").Known() && !note.P("PostOrderResponseValue").Known();
    }

    string EditMemoryProof(Outcome[] group,J next,Func<J,J> request,Func<string,int,int,int,string,bool,J> read)
    {
        var x=group[0];int t=x.Turn,e=x.Seat,r=x.Round,s=x.Sequence;
        if(!next.Known())return "NoNextAttempt";
        if(next.I("Turn")!=t+1 || next.I("EmpireIndex")!=e || next.I("Round")!=1 || next.I("CallIndexWithinTurn")!=1 ||
           next.I("SubPhaseIndex")!=1 || next.S("PhaseKind")!="Interactive" || next.I("CallSequence")<=s ||
           calls.Any(a=>a.I("EmpireIndex")==e && a.I("Turn")==t+1 && a.I("CallSequence")<next.I("CallSequence")))
            return "NotFirstOpeningAttempt";
        if(t<=0 || e<0 || r<=0 || s<=0 || group.Length>12 ||
           calls.Where(k=>k.I("CallSequence")==s).ToArray() is not [var src] || src.I("Turn")!=t || src.I("EmpireIndex")!=e ||
           src.I("Round")!=r || src.I("SubPhaseIndex")!=1 || src.S("PhaseKind")!="Interactive" || src.I("CallIndexWithinTurn")!=r ||
           !SignPassage(src) || !SignPassage(next) || src.S("ServedModel")!=next.S("ServedModel"))return "UnverifiedProvider";
        if(gateProofs.Where(k=>k.Turn==t && k.Seat==e).ToArray() is not
               [{State:"Linked",SuccessfulGates:1,ReadyOrders:1,Phases:[var release]}] ||
           release.ProviderCall!=s || release.Kind!="Interactive" || release.Phase!=1 || release.Round!=r ||
           release.Clock!="FrameAndObservation" || release.AdvisorySource!="GateDecision" ||
           release.Observation is not >0)return "UnverifiedRelease";
        bool Confirmed(string stage,int seat,string name)=>checks.Where(c=>c.Stage==stage && c.Turn==t && c.Seat==seat &&
            c.Round==0 && c.Key==name).ToArray() is [{Status:"Match"}];
        if(!new[]{"SingleReadyOrder","BoundEndTurnAndWakes","Ledger","SessionMarker","Submitted","EngineReady"}
               .All(k=>Confirmed("TurnRelease",e,k)) ||
           !new[]{"Controllers","NoRoundCap","Barrier","NextTurn","NextFrame"}.All(k=>Confirmed("TurnTransition",-1,k)))
            return "IncompleteTransition";
        var batch=tools.Where(b=>b.I("ProviderCallSequence")==s).ToArray();
        var hashes=src.List("ReturnedToolDigests").Select(y=>y.Value()).ToArray();
        var menu=request(src).List("tools").Select(z=>z.At("function.name").Value()).ToArray();
        if(batch.Length<=group.Length || !OneToOne(batch,hashes) ||
           !batch.Select(k=>ToolDigest(k.S("ToolCallId"),k.S("ToolName"),k.S("ArgumentsJson"))).SequenceEqual(hashes,StringComparer.OrdinalIgnoreCase) ||
           batch.Any(b=>!b.B("Succeeded") || b.S("ErrorCode")!="" || b.P("PendingVerification").ValueKind!=JsonValueKind.False ||
               b.I("Turn")!=t || b.I("EmpireIndex")!=e || b.I("Round")!=r || menu.Count(name=>name==b.S("ToolName"))!=1) ||
           batch[..^1].Any(b=>b.P("IsEndTurnGate").ValueKind!=JsonValueKind.False) ||
           batch[group.Length..^1].Any(b=>!EditMetaOnly(b,t,e,r)))return "UnsupportedBatch";
        var gate=batch[^1];var g=gate.P("Delivery");
        if(gate.S("ToolName")!="end_turn" || !gate.B("IsEndTurnGate") || release.CallIdDigest!=Digest(gate.S("ToolCallId")) ||
           release.ReplyDigest!=g.S("BodySha256") || g.I("ReturnedObservation")!=release.Observation || g.I("ReturnedFrame")!=release.Frame ||
           Stamp(g,"ReturnedCapturedAtUtc") is not {} released || !openings.TryGetValue((t+1,e),out int opening) ||
           opening<=release.Frame || !signOpeningHashes.TryGetValue((t+1,e),out string? hash))return "UnboundOpening";
        var meta=read($"turns/turn_{t+1:D4}/empire_{e}/human_view.json.gz",t+1,e,opening,hash,true).P("Meta");
        if(meta.I("Turn")!=t+1 || meta.I("EmpireIndex")!=e || meta.I("SandboxFrame")!=opening || meta.S("GameId")!=game ||
           meta.S("LoadId")!=load || !meta.B("IsAlive") || meta.P("WorldSeed").Known() || meta.I("SeatObservationSequence")<=release.Observation ||
           Stamp(meta,"CapturedAtUtc") is not {} received || received<=released)return "UnboundOpening";
        var details=new List<string>();string? previousView=null,previousNative=null;
        int previous=-1,observation=-1; DateTimeOffset at=DateTimeOffset.MinValue;
        for(int i=0;i<group.Length;i++){
            var o=group[i];var tool=batch[i];string receipt=tool.S("ReceiptId"),toolId=tool.S("ToolCallId");
            string id=o.Tool=="city_workers"?toolId:toolId+"_0";
            if(o.Turn!=t || o.Seat!=e || o.Sequence!=s || o.Round!=r || o.Ordinal!=0 || o.Returned!="LastBatch" ||
               o.Receipt!="LastBatch" || o.Tool!=tool.S("ToolName") || EditRule(o)=="" ||
               directTargets.Where(a=>ReferenceEquals(a.Order,o)).ToArray() is not [var proof] ||
               !ConfirmedTarget(proof) || proof.Evidence.Evidence!=EditRule(o) ||
               !QueueReceiptKey(receipt) || tools.Count(b=>b.S("ReceiptId").Same(receipt))!=1 ||
               tool.I("OrderRows")!=1 || tool.I("VerifiedActions")!=1 ||
               orders.Where(b=>b.S("ReceiptId").Same(receipt)).ToArray() is not [var a] || a.S("ReceiptId")!=receipt ||
               a.S("ToolCallId")!=toolId || a.S("ActionId")!=id || a.S("ActionType")!=o.Action ||
               a.I("Turn")!=t || a.I("EmpireIndex")!=e || a.I("Round")!=r || a.I("SubPhaseIndex")!=1 ||
               a.I("SubPhase")!=r || a.S("PhaseKind")!="Interactive" || !SuccessfulOrder(a) || a.S("Outcome")!="Applied" ||
               !byAction.TryGetValue((t,e,id),out var saved) || saved is not [var old] || !ReferenceEquals(old,o))
                return "UnboundOrder";
            string native=o.Tool switch{
                "city_queue"=>"OrderMoveConstructionInConstructionQueue","city_workers"=>"OrderMoveWorkplacePopulation",
                _=>"OrderMoveTechnologyInQueue"};
            var trace=proof.Evidence;
            var pair=views.Where(b=>b.I("Turn")==t && b.I("Seat")==e && b.S("ActionId")==id).OrderBy(b=>b.I("Seq")).ToArray();
            if(a.S("OrderType")!=native || pair is not [var pre,var post] || pre.S("Stage")!="pre_action" ||
               post.S("Stage")!=CompletionStage(a,o.Tool) || pre.I("SandboxFrame")!=o.InputFrame || post.I("SandboxFrame")!=o.Frame ||
               pre.I("Seq")<1 || (long)pre.I("Seq")+1!=post.I("Seq") || pair.Any(k=>k.S("ActionType")!=o.Action ||
                   k.S("ToolName")!=o.Tool || k.S("RelativePath")=="" || views.Count(p=>p.I("Seq")==k.I("Seq"))!=1) ||
               pre.S("Sha256")!=trace.Pre || post.S("Sha256")!=trace.Post || trace.Pre==trace.Post ||
               i>0 && (previousView!=trace.Pre || previousNative!=trace.NativeBefore))return "UnboundOrderViews";
            J View(J k)=>read(k.S("RelativePath"),t,e,k.I("SandboxFrame"),k.S("Sha256"),false);
            if(!DraftCancellationClock(tool,View(pre),View(post)))return "UnboundOrderClock";
            previousView=trace.Post;previousNative=trace.NativeAfter;
            var d=tool.P("Delivery");var witness=tool.P("Observation");
            if(witness.S("GameId")!=game || witness.S("LoadId")!=load || witness.I("Turn")!=t || witness.I("EmpireIndex")!=e ||
               witness.I("InputFrame")!=o.InputFrame || witness.I("ReturnedFrame")!=o.Frame ||
               witness.List("ActionIds").ToArray() is not [var link] || link.Value()!=id ||
               d.I("Schema")!=1 || d.I("InputFrame")!=o.InputFrame || d.I("ReturnedFrame")!=o.Frame ||
               o.Frame<=o.InputFrame || d.I("InputObservation")<=0 || d.I("ReturnedObservation")<=d.I("InputObservation") ||
               Stamp(d,"InputCapturedAtUtc") is not {} start || Stamp(d,"ReturnedCapturedAtUtc") is not {} end || start>=end ||
               i!=0 && (o.InputFrame!=previous || d.I("InputObservation")!=observation || start!=at) ||
               o.Frame>release.Frame || d.I("ReturnedObservation")>=release.Observation || end>=released)
                return "UnboundClock";
            previous=o.Frame;observation=d.I("ReturnedObservation");at=end;
            string detail=o.Tool=="city_workers"?LastWorkerDetail(t,e,o.Frame,tool,a,next):FinalEdits(tool,[a],o.Frame);
            if(detail=="" || !boundDetail.Contains(o) || !boundCount.Contains(o))return "NoBoundDetail";
            details.Add($"{o.Tool}{detail} verified=1 F{o.Frame}");
        }
        return previous==release.Frame && EditMemoryHeader(request(next),t,e,details.ToArray())
            ?"VerifiedHistoricalDetail":"UnboundHistoricalGroup";
    }

    ReleasedEdit[] ReleasedEdits(Func<J,J> request,Func<string,int,int,int,string,bool,J> read)
    {
        if(preparation)return [];
        var rows=new List<ReleasedEdit>();
        foreach(var group in outcomes.Where(x=>x.Returned=="LastBatch").GroupBy(x=>x.Sequence)){
            var ordered=group.ToArray();var x=ordered[0];
            if(!ordered.Any(o=>EditRule(o)!=""))continue;
            var next=calls.Where(c=>c.I("EmpireIndex")==x.Seat && c.I("CallSequence")>x.Sequence)
                .OrderBy(c=>c.I("CallSequence")).FirstOrDefault();
            string state=EditMemoryProof(ordered,next,request,read);
            foreach(var o in ordered.Where(o=>EditRule(o)!=""))
                rows.Add(new(o.Turn,o.Seat,o.Sequence,next.Known()?next.I("CallSequence"):null,o.Frame,o.Action,
                    Specific(o),AlignedReceipt(o),state));
        }
        return rows.ToArray();
    }
}
