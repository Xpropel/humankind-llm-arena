using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Diagnostic only. A historical line cannot change the original delivery,
    // a generic next-turn summary, or the score for an ordinary tool response.
    sealed record ReleasedSignature(int Turn,int Seat,int Call,int Frame,int? Receiver,string Status);
    readonly Dictionary<(int,int),string> signOpeningHashes=[];

    bool SignPassage(J call){
        int seq=call.I("CallSequence"),e=call.I("EmpireIndex");
        return seq>0 && UniqueKeys(call) && Valid(call) && call.S("FinishReason")=="tool_calls" &&
            call.List("ReturnedToolDigests").Any() && !call.B("OutputCapExceeded") &&
            call.I("PromptTokens")>0 && call.I("CompletionTokens")>0 && call.S("ErrorMessage")=="" &&
            call.S("ParseError")=="" && call.I("SubPhase")==call.I("SubPhaseIndex") &&
            calls.Count(v=>v.I("Turn")==call.I("Turn") && v.I("EmpireIndex")==e &&
                (v.I("CallIndexWithinTurn")==call.I("CallIndexWithinTurn") ||
                v.I("SubPhaseIndex")==call.I("SubPhaseIndex") && v.I("Round")==call.I("Round")))==1 &&
            mixedChecks.Where(v=>v.Sequence==seq).ToArray() is [{Identity:true,Request:true,Limits:true,Usage:true,Passage:true} p] &&
            p.Seat==e;
    }
    bool SignScope(J view,int turn,int e,int peer,int frame){
        var meta=view.P("Meta");var row=Peer(view,e,peer);
        return UniqueKeys(view) && !string.IsNullOrWhiteSpace(game) && !string.IsNullOrWhiteSpace(load) &&
            meta.S("GameId")==game && meta.S("LoadId")==load && meta.I("Turn")==turn && meta.I("EmpireIndex")==e &&
            meta.I("SandboxFrame")==frame && meta.B("IsAlive") && !meta.P("WorldSeed").Known() &&
            meta.S("BridgeVersion")=="0.6.20" && meta.I("NumberOfMajorEmpires")==4 && e is >=0 and <4 && peer is >=0 and <4 &&
            HasRows(view,"UnavailableSections") && !view.List("UnavailableSections").Any() &&
            meta.List("KnownFameStandings").Count(s=>s.I("EmpireIndex")==peer)==1 &&
            row.B("IsFullyKnown") && row.B("OtherIsAlive") && row.S("DiplomaticState")!="PartialyKnown" &&
            row.At("Conflict.EffectiveState").Value()==row.S("DiplomaticState") && row.At("Conflict.ExternalSubState").Value()!="PartialyKnown";
    }
    static bool SignedTail(J source,J next,J doc,string expected){
        string id=source.S("ReceiptId");
        const string marker="[Earlier agreement result";
        if(!QueueReceiptKey(id) || next.List("PreviousAgreementReceiptIds").ToArray() is not [var claim] ||
            claim.ValueKind!=JsonValueKind.String || claim.Value()!=id || next.P("PreviousRoundReceiptId").Known() ||
            next.P("PreviousQueueReceiptId").Known() || !UniqueKeys(doc) ||
            doc.List("messages").ToArray() is not [var root,var user] || root.S("role")!="system" || user.S("role")!="user" ||
            root.S("content")=="" || user.P("content").ValueKind!=JsonValueKind.String ||
            root.S("content").Contains(marker,StringComparison.OrdinalIgnoreCase) ||
            root.S("content").Contains(id,StringComparison.OrdinalIgnoreCase) ||
            doc.GetRawText().Contains(id,StringComparison.OrdinalIgnoreCase))return false;
        string text=user.S("content");
        if(text.EndsWith('\n'))text=text[..^1];
        int at=text.IndexOf(marker,StringComparison.OrdinalIgnoreCase);
        return at>1 && text[at-1]=='\n' && text[at..]==expected && text[..at].Trim().Length>0 &&
            !text.Contains("[Earlier battle result",StringComparison.OrdinalIgnoreCase) &&
            !text.Contains("[Earlier queue result",StringComparison.OrdinalIgnoreCase) &&
            !text.Contains(id,StringComparison.OrdinalIgnoreCase) && VerifySignedLevel(source,next,expected,text)=="Match";
    }
    // Called only on a confirmed SignAgreement outcome. Explicit release does
    // not imply that a further call exists. Never skip over a failed first call.
    string SignAfterRelease(Outcome x,J next,Func<J,J> request,Func<string,int,int,int,string,bool,J> read){
        int t=x.Turn,e=x.Seat,seq=x.Sequence,r=x.Round,f=x.Frame;
        if(t<=0 || e<0 || r<=0 || x.InputFrame<0 || f<=x.InputFrame || x.Ordinal!=0 || x.Issues!=0 ||
            !x.NativePaired || x.Acknowledged!="Match" || x.State!="Match" || x.Receipt!="LastBatch" ||
            calls.Where(v=>v.I("CallSequence")==seq).ToArray() is not [var src] || !SignPassage(src) ||
            src.I("Turn")!=t || src.I("EmpireIndex")!=e || src.I("Round")!=r ||
            src.S("PhaseKind")!="WakeUp" || src.I("SubPhaseIndex")<=1 || src.I("CallIndexWithinTurn")<=r ||
            (src.I("CallIndexWithinTurn")-r)%(src.I("SubPhaseIndex")-1)!=0 ||
            (src.I("CallIndexWithinTurn")-r)/(src.I("SubPhaseIndex")-1) is <20 or >100 ||
            gateProofs.Where(v=>v.Turn==t && v.Seat==e).ToArray() is not [{State:"Linked",ReadyOrders:1} proof] ||
            proof.Phases is not [_,..] || proof.Phases.Length!=proof.SuccessfulGates || proof.Phases[0].Kind!="Interactive" ||
            proof.Phases[^1] is not {Kind:"WakeUp",Clock:"FrameAndObservation",AdvisorySource:"GateDecision"} link ||
            link.ProviderCall!=seq || link.Phase!=src.I("SubPhaseIndex") || link.Round!=r || link.Frame!=f)return "UnboundRelease";
        var batch=tools.Where(v=>v.I("ProviderCallSequence")==seq).ToArray();
        var menu=request(src).List("tools").Select(k=>k.At("function.name").Value()).ToArray();
        var digests=src.List("ReturnedToolDigests").Select(d=>d.Value()).ToArray();
        if(batch.Length is <2 or >4 || !OneToOne(batch,digests) ||
            !batch.Select(y=>ToolDigest(y.S("ToolCallId"),y.S("ToolName"),y.S("ArgumentsJson"))).SequenceEqual(digests,StringComparer.OrdinalIgnoreCase) ||
            batch.Any(b=>!UniqueKeys(b) || !b.B("Succeeded") || b.S("ErrorCode")!="" || b.P("PendingVerification").ValueKind!=JsonValueKind.False ||
              b.I("Turn")!=t || b.I("EmpireIndex")!=e || b.I("Round")!=r || menu.Count(n=>n==b.S("ToolName"))!=1) ||
            batch[..^1].Any(v=>v.P("IsEndTurnGate").ValueKind!=JsonValueKind.False) ||
            batch[1..^1].Any(v=>v.S("ToolName") is not ("save_notes" or "send_feedback") || v.I("VerifiedActions")!=0 ||
                v.P("OrderRows").Known() && v.I("OrderRows")!=0))return "UnboundBatch";
        var tool=batch[0];var last=batch[^1];var d=tool.P("Delivery");var g=last.P("Delivery");var obs=tool.P("Observation");
        string receipt=tool.S("ReceiptId");
        if(tool.S("ToolName")!="diplomacy" || tool.I("VerifiedActions")!=1 || tool.I("OrderRows")!=1 ||
            !QueueReceiptKey(receipt) || tools.Count(v=>v.S("ReceiptId").Same(receipt))!=1 ||
            last.S("ToolName")!="end_turn" || !last.B("IsEndTurnGate") || link.CallIdDigest!=Digest(last.S("ToolCallId")) ||
            link.ReplyDigest!=g.S("BodySha256") || g.I("InputObservation")!=link.Observation || g.I("ReturnedObservation")!=link.Observation ||
            g.I("InputFrame")!=f || g.I("ReturnedFrame")!=f || g.I("InputObservation")<=d.I("ReturnedObservation") ||
            Stamp(g,"InputCapturedAtUtc") is not {} release || Stamp(d,"ReturnedCapturedAtUtc") is not {} finish || release<=finish ||
            orders.Where(y=>y.S("ReceiptId").Same(receipt)).ToArray() is not [var order] || order.S("ReceiptId")!=receipt ||
            !UniqueKeys(order) || order.S("ActionType")!=x.Action || order.S("OrderType")!="OrderDiplomaticAction" ||
            order.I("Turn")!=t || order.I("EmpireIndex")!=e || order.S("PhaseKind")!="WakeUp" || order.I("SubPhaseIndex")!=link.Phase ||
            order.I("Round")!=r || order.I("SubPhase")!=(link.Phase-1L)*20+r ||
            order.S("ToolCallId")!=tool.S("ToolCallId") || order.S("Outcome")!="Applied" || !SuccessfulOrder(order) ||
            !evidenceBySeat.TryGetValue((t,e),out var actual) || actual[receipt].ToArray() is not [var item] ||
            !AlignExecution(order,item.row,0,1,out _) ||
            obs.S("GameId")!=game || obs.S("LoadId")!=load || obs.I("Turn")!=t || obs.I("EmpireIndex")!=e ||
            obs.I("InputFrame")!=x.InputFrame || obs.I("ReturnedFrame")!=f ||
            obs.List("ActionIds").ToArray() is not [var action] || action.Value()!=order.S("ActionId") ||
            !byAction.TryGetValue((t,e,action.Value()),out var indexes) || indexes is not [var single] ||
            !ReferenceEquals(single,x))return "UnboundOrder";
        J arg;
        try{arg=Parse(tool.S("ArgumentsJson"));}catch(JsonException){return "UnboundIntent";}
        var p=order.P("Parameters");int peer=arg.I("empireId");
        if(!WholeObject(arg,2) || !WholeObject(p,3) || arg.S("action")!="SignAgreement" || p.S("action")!=arg.S("action") ||
            p.S("otherEmpireIndex")!=peer.ToString() || peer==e)return "UnboundIntent";
        var bound=views.Where(v=>v.S("ActionId")==action.Value() && v.I("Turn")==t && v.I("Seat")==e).ToArray();
        if(bound.Length!=2 || bound.Any(v=>v.S("ActionType")!=x.Action || v.S("ToolName")!=x.Tool) ||
            bound.Where(v=>v.S("Stage")=="pre_action" && v.I("SandboxFrame")==x.InputFrame).ToArray() is not [var a] ||
            bound.Where(v=>v.S("Stage")=="post_settle" && v.I("SandboxFrame")==f).ToArray() is not [var b])return "UnboundViews";
        var target=directTargets.Single(y=>ReferenceEquals(y.Order,x)).Evidence;
        if(target.Pre!=a.S("Sha256") || target.Post!=b.S("Sha256") || target.Pre==target.Post ||
            target.NativeBefore==target.NativeAfter)return "UnboundViews";
        var before=read(a.S("RelativePath"),t,e,x.InputFrame,a.S("Sha256"),false);
        var after=read(b.S("RelativePath"),t,e,f,b.S("Sha256"),false);
        var old=Peer(before,e,peer);var now=Peer(after,e,peer);
        if(!SignScope(before,t,e,peer,x.InputFrame) || !SignScope(after,t,e,peer,f) || !DraftCancellationClock(tool,before,after) ||
            old.P("IsAtWar").ValueKind!=JsonValueKind.False || now.P("IsAtWar").ValueKind!=JsonValueKind.False ||
            old.I("TurnWhenStateBegun")<0 || old.I("TurnWhenStateBegun")>t || old.I("TurnWhenStateBegun")!=now.I("TurnWhenStateBegun") ||
            !SameData(old.At("Conflict.Agreement.TurnRefused"),old.At("PendingAgreementProposition.TurnRefused")) ||
            SignedLevelText(before,after,p,t,e,peer,f) is not {} text)return "UnboundTransition";
        string state=old.S("DiplomaticState"),cat=old.At("PendingAgreementProposition.Category").Value();
        string hint=$"SUCCESS: Confirmed SignAgreement with E{peer}. State {state} -> {state}. "+
            $"{cat} agreement {old.P("CurrentLevels").S(cat)} -> {now.P("CurrentLevels").S(cat)}.";
        if(order.S("VerificationMessage")!=hint["SUCCESS: ".Length..] || tool.S("StateDiffSummary")!=hint ||
            d.I("BodyChars")!=hint.Length || d.S("BodySha256")!=Digest(hint))return "UnboundHint";
        if(!next.Known())return "TerminalHorizon";
        if(next.I("Turn")!=t+1 || next.I("EmpireIndex")!=e || next.I("Round")!=1 || next.I("SubPhaseIndex")!=1 ||
            next.I("CallIndexWithinTurn")!=1 || next.S("PhaseKind")!="Interactive" || next.I("CallSequence")<=seq ||
            !openings.TryGetValue((t+1,e),out int frame) || frame<=f ||
            !signOpeningHashes.TryGetValue((t+1,e),out string? hash))return "WrongReceiver";
        if(!SignPassage(next))return "UnverifiedProvider";
        var opening=read($"turns/turn_{t+1:D4}/empire_{e}/human_view.json.gz",t+1,e,frame,hash,true);
        if(!SignScope(opening,t+1,e,peer,frame) || opening.P("Meta").I("SeatObservationSequence")<=g.I("ReturnedObservation") ||
            Stamp(opening.P("Meta"),"CapturedAtUtc") is not {} opened || opened<=release)return "UnboundOpening";
        if(calls.SelectMany(k=>k.List("PreviousAgreementReceiptIds")).Count(v=>v.Value().Same(receipt))!=1 ||
            calls.Any(k=>k.S("PreviousQueueReceiptId").Same(receipt) || k.S("PreviousRoundReceiptId").Same(receipt)))return "NoUniqueClaim";
        return SignedTail(tool,next,request(next),text)?"VerifiedHistoricalLine":"UnboundHistoricalLine";
    }
    ReleasedSignature[] ReleasedSignatures(Func<J,J> request,Func<string,int,int,int,string,bool,J> read){
        if(live || preparation || m.S("Status")!="Completed")return [];
        var list=new List<ReleasedSignature>();
        foreach(var x in outcomes.Where(x=>x is {Returned:"LastBatch",Action:"diplomatic_action",Tool:"diplomacy"} &&
            directTargets.Where(v=>ReferenceEquals(v.Order,x)).ToArray() is [var native] && ConfirmedTarget(native) &&
            native.Evidence.Evidence=="TermsSignedAndLevelChanged")){
            var next=calls.Where(k=>k.I("EmpireIndex")==x.Seat && k.I("CallSequence")>x.Sequence).OrderBy(k=>k.I("CallSequence")).FirstOrDefault();
            list.Add(new(x.Turn,x.Seat,x.Sequence,x.Frame,next.Known()?next.I("CallSequence"):null,SignAfterRelease(x,next,request,read)));
        }
        return list.ToArray();
    }
}
