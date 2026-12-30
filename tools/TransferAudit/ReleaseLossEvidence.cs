using System.Text.Json;
using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    sealed record ReleaseFiles(Func<int,J> Opening,Func<int,int,J> Sent,Func<int,int,UnsentDecision> Unsent);

    // The normal TurnRelease checks already verify the submitted execution and
    // the exact bytes of the corresponding attempt. Require one such attempt.
    J PostedReleaseMarker(int t,int seat)
    {
        string dir=$"turns/turn_{t:D4}/empire_{seat}";
        var marker=Parse(ReadPublishedBytes(Child(dir+"/session_complete.marker")));
        if(!Guid.TryParseExact(marker.S("Id"),"D",out var stamp) ||
           Directory.EnumerateFileSystemEntries(Child(dir),"session_complete.marker.*.attempt")
               .Select(Path.GetFileName).ToArray() is not [var file] ||
           file!=$"session_complete.marker.{stamp:N}.attempt")return default;
        return marker;
    }

    // A proper phase 99 can also be an ordinary interactive round. Inspect the
    // request and result of any other execution instead of inferring a post
    // from its file name. Never emit parameters, command IDs or response text.
    UnsentDecision LossDecision(int t,int seat)
    {
        var unsent=ReadUnsentDecision(t,seat);
        if(unsent.Attempted)return unsent;
        string dir=$"turns/turn_{t:D4}/empire_{seat}";
        foreach(var pathName in Directory.EnumerateFileSystemEntries(Child(dir),"execution_subphase_*.json")){
            var doc=Parse(ReadPublishedBytes(Child(dir+"/"+Path.GetFileName(pathName))));
            if(!NoReadyExecution(doc,t,seat))return new(true,default);
        }
        return unsent;
    }

    static bool NoReadyExecution(J doc,int t,int seat)
    {
        var req=doc.P("Request");var res=doc.P("Response");
        bool Other(J item)=>DecisionKeys(item) && !string.IsNullOrWhiteSpace(item.S("ActionType")) &&
            !item.S("ActionType").Trim().Same("end_turn") && !item.S("OrderType").Trim().Same("OrderEmpireReady");
        return UniqueKeys(doc) && DecisionKeys(doc) && DecisionKeys(req) && DecisionKeys(res) &&
            doc.I("Turn")==t && doc.I("EmpireIndex")==seat && doc.S("PhaseKind") is "Interactive" or "WakeUp" &&
            doc.I("SubPhaseIndex")>0 && doc.I("Round")>0 && req.I("ExpectedTurn")==t &&
            res.I("Turn")==t && res.I("EmpireIndex")==seat && ExplicitFalse(res,"EmpireMarkedReady") &&
            req.List("Commands").Any() && res.List("Results").Any() &&
            req.List("Commands").All(Other) && res.List("Results").All(Other);
    }

    static bool ReadyLike(J action)=>action.S("Outcome").Trim().Same("TurnControl") ||
        action.S("ActionType").Trim().Same("end_turn") || action.S("OrderType").Trim().Same("OrderEmpireReady") ||
        action.S("PhaseKind").Trim().Same("BarrierRelease") || action.I("SubPhase")==99 &&
        action.S("PhaseKind") is not ("Interactive" or "WakeUp");

    static bool GenuineReady(J action)=>action.S("Outcome")=="TurnControl" && SuccessfulOrder(action) &&
        action.S("ActionType")=="end_turn" && action.S("OrderType")=="OrderEmpireReady" &&
        action.S("PhaseKind")=="BarrierRelease" && action.I("SubPhase")==99 &&
        action.P("Round").ValueKind==K.Number && action.P("Round").TryGetInt32(out int round) && round==-1 &&
        action.P("SubPhaseIndex").ValueKind==K.Number && action.P("SubPhaseIndex").TryGetInt32(out int phase) && phase==-1 &&
        action.P("ToolCallId").ValueKind==K.Null && action.P("ReceiptId").ValueKind==K.Null &&
        WholeObject(action.P("Parameters"),0) && !string.IsNullOrWhiteSpace(action.S("ActionId"));

    bool OriginalReleaseResult(int t,int seat,int frame,bool sent)
    {
        bool Result(string name)=>checks.Where(x=>x.Turn==t && x.Seat==seat && x.Stage=="TurnRelease" &&
            x.Round==0 && x.Frame==frame && x.Key==name).ToArray() is [var row] &&
            row.Expected=="verified" && row.Status==(sent?"Match":"Mismatch") && row.Seen==(sent?"verified":"invalid");
        return Result("SingleReadyOrder") && Result("BoundEndTurnAndWakes") &&
            (!sent || Result("Ledger") && Result("SessionMarker") && Result("Submitted") && Result("EngineReady"));
    }

    // Use only the initial interactive decision. A later WakeUp gate cannot
    // substitute for the marker or authorize a skipped player's release.
    bool ReleaseGate(int t,int e,int start,int end,GateRef link,string decision,
        DateTimeOffset firstPost,bool sent)
    {
        int seq=link.ProviderCall,r=link.Round;
        if(link is not {Phase:1,Kind:"Interactive",Clock:"FrameAndObservation",AdvisorySource:"GateDecision"} ||
           link.Frame<start || link.Frame>end || link.CallIdDigest!=Digest(decision) ||
           calls.Where(x=>x.I("CallSequence")==seq).ToArray() is not [var source] ||
           source.I("Turn")!=t || source.I("EmpireIndex")!=e || source.I("Round")!=r ||
           source.I("SubPhaseIndex")!=1 || !DecisionRequest(source,seq,t,e) ||
           !UpperDigest(source.S("RequestSha256")) || !DecisionKeys(source) ||
           source.List("ActiveTools").Count(x=>x.Value()=="end_turn")!=1 ||
           source.EnumerateObject().Count(DecisionName)!=1 ||
           !DecisionKeys(source.P("DecisionView")) || DecisionPoint(source.P("DecisionView")) is not {} point ||
           source.At("DecisionView.Turn").D()!=t || source.At("DecisionView.Seat").D()!=e || point.Frame<start ||
           DecisionUtc(source,"TimestampUtc") is not {} reply || point.Time>=reply ||
           source.P("TotalElapsedMs").D() is not decimal elapsed || elapsed<=0 ||
           (reply-point.Time).Ticks/10000m-0.005m<elapsed || !DecisionOrder(source,seq,t,e,point,reply))return false;

        if(tools.Where(x=>x.I("Turn")==t && x.S("ToolCallId")==decision).ToArray() is not [var gate] ||
           gate.I("EmpireIndex")!=e || gate.I("ProviderCallSequence")!=seq || !DecisionKeys(gate) ||
           gate.S("ToolName")!="end_turn" || !gate.B("IsEndTurnGate") || !gate.B("Succeeded") ||
           gate.P("ReceiptId").ValueKind!=K.Null || gate.P("OrderRows").ValueKind!=K.Null ||
           gate.P("Observation").ValueKind!=K.Null || gate.I("VerifiedActions")!=0 ||
           !ExplicitFalse(gate,"PendingVerification") || !DecisionKeys(gate.P("GateDecision")) ||
           DecisionUtc(gate,"TimestampUtc") is not {} logged || logged<reply || logged>=firstPost)return false;
        var d=gate.P("Delivery");
        if(!DecisionKeys(d) || d.S("BodySha256")!=link.ReplyDigest ||
           DecisionUtc(d,"InputCapturedAtUtc")==null || DecisionUtc(d,"ReturnedCapturedAtUtc")==null ||
           CivicPanelClock(d,"Input") is not {} read || read!=CivicPanelClock(d,"Returned") ||
           read.Frame!=link.Frame || read.Observation!=link.Observation || read.Time>logged ||
           !DecisionOrdered(point,read))return false;
        bool Matched(string stage,int frame)=>checks.Where(x=>x.Stage==stage && x.Turn==t &&
            x.Seat==e && x.Round==r && x.Key=="end_turn" && x.Frame==frame).ToArray() is [{Status:"Match"}];
        if(!Matched("ChosenTool",-1) || !Matched("ArgumentSchema",read.Frame))return false;
        if(!sent && (calls.Any(x=>x.I("Turn")==t && x.I("EmpireIndex")==e &&
           (x.I("CallSequence")>seq || x.I("SubPhaseIndex")!=1 || DecisionUtc(x,"TimestampUtc") is not {} called ||
            called>reply)) || tools.Any(x=>x.I("Turn")==t && x.I("EmpireIndex")==e &&
            (x.I("ProviderCallSequence")>seq || DecisionUtc(x,"TimestampUtc") is not {} used || used>logged)) ||
            orders.Any(x=>x.I("Turn")==t && x.I("EmpireIndex")==e &&
                (x.S("ActionId")==decision || x.S("ToolCallId")==decision ||
                 DecisionUtc(x,"TimestampUtc") is not {} issued || issued>logged))))return false;
        return true;
    }

    bool LossBinding(ReleaseFiles files,int t,int seat,int start,int end,DateTimeOffset firstPost,
        J action,J note,HashSet<Guid> ids)
    {
        bool sent=action.Known();
        if(!OriginalReleaseResult(t,seat,start,sent) ||
           gateProofs.Where(x=>x.Turn==t && x.Seat==seat).ToArray() is not [var original] ||
           original.OpeningFrame!=start || original.SuccessfulGates<1)return false;
        J marker;
        GateRef link;
        if(sent){
            if(original is not {State:"Linked",ReadyOrders:1} ||
               original.Phases.Length!=original.SuccessfulGates)return false;
            var stream=calls.Where(x=>x.I("Turn")==t && x.I("EmpireIndex")==seat).ToArray();
            var batch=tools.Where(x=>x.I("Turn")==t && x.I("EmpireIndex")==seat).ToArray();
            var gates=EndOfTurnPhases(t,seat,start,stream,batch,[action],false,true);
            if(gates==null || !gates.SequenceEqual(original.Phases))return false;
            marker=files.Sent(t,seat);link=gates[0];
            if(marker.S("CallId")!=action.S("ActionId"))return false;
        }else{
            if(original is not {State:"Unbound",ReadyOrders:0,SuccessfulGates:1} || original.Phases.Length!=0)return false;
            var pending=files.Unsent(t,seat);
            if(UnpostedGates(t,seat,start,end,pending) is not [var initial])return false;
            marker=pending.Marker;link=initial;
            if(marker.S("Id")!=note.S("DecisionId"))return false;
        }
        return WholeObject(marker,6) && DecisionKeys(marker) && marker.I("Turn")==t && marker.I("Seat")==seat &&
            marker.S("GameId")==game && marker.S("LoadId")==load &&
            Guid.TryParseExact(marker.S("Id"),"D",out var stamp) && stamp!=Guid.Empty && ids.Add(stamp) &&
            ReleaseGate(t,seat,start,end,link,marker.S("CallId"),firstPost,sent);
    }
}
