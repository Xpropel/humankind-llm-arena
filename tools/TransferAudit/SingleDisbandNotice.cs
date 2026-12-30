using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The first line is a pre-order live counter. Neither its prior value nor
    // the cause of the update is established by these two action views.
    const string DisbandFame="- **Updated this turn** Fame=";
    // CompareMessages accepts a signed prefix plus a possible host suffix. For
    // this non-final first issue compare the unsliced tool result as well.
    readonly HashSet<J> exactDisbandNotices=[];
    void RememberDisbandLength(J tool,J envelope)
    {
        if(tool.S("ToolName")!="army_upkeep" || !tool.S("StateDiffSummary").StartsWith(DisbandFame,StringComparison.Ordinal))return;
        string id=tool.S("ToolCallId");
        if(envelope.List("messages").Where(m=>m.S("role")=="tool" && m.S("tool_call_id")==id).Take(2).ToArray()
           is not [var single])return;
        string received=single.S("content");
        if(received.Length>0 && VerifiedBody(tool.P("Delivery"),received)==received)exactDisbandNotices.Add(tool);
    }

    bool DisbandNoticeReply(ActionWitness w,J tool,SingleRemoval selected)
    {
        var d=tool.P("Delivery");var obs=tool.P("Observation");var result=w.Primary;
        var a=w.Before.P("Meta");var b=w.After.P("Meta");var tag=d.P("OrderText");
        string id=tool.S("ToolCallId");int sender=tool.I("ProviderCallSequence");
        if(w.Delivery!=null || w.Phase!=1 || !UniqueKeys(tool) || !UniqueKeys(result) || !UniqueKeys(obs) ||
           id=="" || result.S("ActionId")!=id || string.IsNullOrWhiteSpace(tool.S("ReceiptId")) ||
           tool.S("ErrorCode")!="" || tool.P("IsEndTurnGate").ValueKind!=JsonValueKind.False ||
           result.I("PostOrderResponseValue")!=1 || result.S("FailureCode")!="" || result.List("EngineFailureFlags").Any() ||
           tool.S("ArgumentsJson").Trim()!=w.Args.GetRawText() || tool.S("ToolName")!="army_upkeep" ||
           d.P("MovementAlert").Known() || d.P("ReadAlert").Known() || d.P("PanelAlert").Known() ||
           d.P("Leading").Known() || d.P("Trailing").Known() || VerifiedBody(d,w.Body)!=w.Body ||
           a.S("BridgeVersion")!="0.6.20" || a.S("GameId")!=game || a.S("LoadId")!=load ||
           obs.S("GameId")!=game || obs.S("LoadId")!=load || obs.I("Turn")!=w.T || obs.I("EmpireIndex")!=w.Seat ||
           obs.I("InputFrame")!=a.I("SandboxFrame") || obs.I("ReturnedFrame")!=w.Frame ||
           obs.List("ActionIds").ToArray() is not [var one] || one.ValueKind!=JsonValueKind.String || one.GetString()!=id ||
           !(Stamp(a,"CapturedAtUtc")<Stamp(b,"CapturedAtUtc")))return false;

        // JoinReader has already matched the immediately following successful interactive
        // request, the assistant echo and a contiguous block containing all results.
        if(!exactDisbandNotices.Contains(tool) || !deploymentReaders.TryGetValue(tool,out int receiver) || receiver<=sender ||
           calls.Where(c=>c.I("CallSequence")==sender).ToArray() is not [var source] || !SignPassage(source) ||
           calls.Where(c=>c.I("CallSequence")==receiver).ToArray() is not [var target] ||
           target.S("ServedModel")!=source.S("ServedModel") || target.S("FinishReason")!="tool_calls" ||
           target.I("CompletionTokens")<=0 || target.I("PromptTokens")<=0 || target.B("OutputCapExceeded") ||
           !target.List("ReturnedToolDigests").Any() || target.I("SubPhase")!=w.Phase ||
           !source.List("ReturnedToolDigests").FirstOrDefault().Value().Same(ToolDigest(id,"army_upkeep",tool.S("ArgumentsJson"))) ||
           !tools.FirstOrDefault(x=>x.I("ProviderCallSequence")==sender).Equals(tool))return false;

        if(a.P("OwnFameExact").D() is not decimal fame || fame<0 || b.P("OwnFameExact").D()!=fame ||
           a.P("OwnFame").D()!=fame || b.P("OwnFame").D()!=fame)return false;
        string line=DisbandFame+Number(fame),lead=line+"\n\n",detail=ObservedDisbandDetail(w,selected);
        string verified=$"Verified removal of 1 unit(s). Army {selected.Army} was disbanded."+detail;
        string reply="SUCCESS: "+verified;
        if(detail.Length==0 || result.S("VerificationMessage")!=verified || w.Body!=lead+reply ||
           tool.S("StateDiffSummary")!=line)return false;
        bool Tagged(J piece,string exact)=>WholeObject(piece,2) && piece.I("Chars")==exact.Length &&
            piece.S("Sha256")==Digest(exact);
        bool legacy=tag.ValueKind==JsonValueKind.Undefined;
        if(!legacy && (tag.I("Schema")!=1 || tag.S("Action")!=w.Kind || tag.P("Trailing").Known() ||
            tag.EnumerateObject().Any(x=>x.Name is not ("Schema" or "Action" or "Leading" or "Reply" or "Trailing")) ||
            !Tagged(tag.P("Leading"),lead) || !Tagged(tag.P("Reply"),reply)))return false;

        var index=views.Where(v=>v.I("Turn")==w.T && v.I("Seat")==w.Seat && v.S("ActionId")==id &&
            v.S("ToolName")=="army_upkeep" && v.S("ActionType")==w.Kind).OrderBy(v=>v.I("Seq")).ToArray();
        if(index is not [var pre,var post] || pre.S("Stage")!="pre_action" || post.S("Stage")!="post_settle" ||
           pre.I("Seq")<=0 || pre.I("Seq")>=post.I("Seq") || pre.I("SandboxFrame")!=a.I("SandboxFrame") ||
           post.I("SandboxFrame")!=w.Frame || !directByView.TryGetValue(pre.S("Sha256"),out var left) ||
           !directByView.TryGetValue(post.S("Sha256"),out var right) ||
           !Timed(AtObservation([pre],w.T,w.Seat,left.Frame),AtObservation([post],w.T,w.Seat,right.Frame)) ||
           !WitnessPair(left,right,w.T,w.Seat,a.I("SandboxFrame"),w.Frame))return false;
        bool At(SimulationWitness s,J v){
            var sample=s.Snapshot;
            return sample.I("DetailSchema")==3 && sample.S("Game")==game && sample.S("Load")==load &&
                sample.I("One")==s.Scale && s.Scale==v.At("Economy.FixedPointScale").D() &&
                sample.I("Turn")==w.T && sample.I("Frame")==s.Frame &&
                Stamp(sample,"Utc") is {} taken && Stamp(v.P("Meta"),"CapturedAtUtc") is {} read && taken<=read &&
                sample.List("Seats").Where(x=>x.I("Seat")==w.Seat).ToArray() is [var slot] &&
                slot.P("Simulation").Known() && slot.P("Simulation").GetRawText()==s.Actual.GetRawText() &&
                Digest(s.Actual.GetRawText()).Same(s.NativeSha256) && NativeDecimal(slot.P("Fame"),s.Scale)==fame;
        }
        if(!At(left,w.Before) || !At(right,w.After))return false;
        CheckValue("DisbandNotice",w.T,w.Seat,w.Round,w.Frame,"SameOwnFameAtBothEndpoints","","",
            legacy?"LegacyPreOrderFame":"FramedPreOrderFame");
        return true;
    }
}
