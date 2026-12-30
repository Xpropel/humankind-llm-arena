using J=System.Text.Json.JsonElement;
using System.Text;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    // No fallback to suffix matching or score-bearing release records. The host
    // stamp is a claim. Reconstruct it from the two requests and the order.
    private sealed record SegmentProof(J Tool,int Index,int Turn,int Seat,int Round,int Source,int Receiver,int Count,
        int Frame,long Observation,int SignedChars,int MenuChars,int ClockChars,int AdvisoryChars,
        int DeliveredBytes,int JsonValueBytes,int PriorBytes,int PriorEstimate,int NextBytes);
    private readonly Dictionary<int,SegmentProof?> segmentCandidates=[];
    private static int SegmentBytes(string s)=>Encoding.UTF8.GetByteCount(s);
    private static readonly JsonSerializerOptions SegmentWire=new(){
        Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static bool SegmentCall(J c,J doc,out HashSet<string> names)
    {
        var b=c.P("BudgetCheck");var list=doc.List("tools").Select(t=>t.At("function.name").Value()).ToArray();
        names=list.ToHashSet(StringComparer.Ordinal);
        if(!UniqueKeys(c) || !UniqueKeys(doc) || c.I("CallSequence")<1 || c.I("Round")<2 ||
            !Valid(c) || c.S("FinishReason")!="tool_calls" || c.I("SubPhase")!=1 || c.I("SubPhaseIndex")!=1 ||
            c.I("CallIndexWithinTurn")!=c.I("Round") || c.S("PhaseKind")!="Interactive" ||
            c.S("RequestedModel")!=RelayModel || c.S("ServedModel")!=RelayModel || c.S("ReasoningEffort")!="max" ||
            c.I("MaxOutputTokens")!=393216 || !c.B("ParallelToolCallsWireSent") || !c.B("UsageReported") ||
            !c.B("PromptUsageReported") || !c.B("CompletionUsageReported") || c.P("OutputCapExceeded").ValueKind!=JsonValueKind.False ||
            c.P("CompactionApplied").ValueKind!=JsonValueKind.False || c.I("CompactionTruncatedChars")!=0 ||
            c.I("EffectiveInputTokenCap")!=570784 || c.I("EffectiveInputBudgetTokens")!=570784 ||
            c.I("EffectiveOutputReserveTokens")!=393216 || c.I("ConfiguredContextWindowTokens")!=1000000 ||
            c.S("BudgetMode")!="EqualBudgetResearch" || b.S("Mode")!="EqualBudgetResearch" || !b.B("Enforced") ||
            b.I("InputLimit")!=570784 || b.I("ContextWindow")!=1000000 || b.I("OutputReserve")!=393216 ||
            b.P("AgyPromptAndSchemaBytes").ValueKind!=JsonValueKind.Null || b.P("CodexInputBytes").Known() ||
            b.P("CodexInputCharacters").Known() || b.P("WireCompaction").ValueKind!=JsonValueKind.Null ||
            b.P("PreflightViolation").ValueKind!=JsonValueKind.Null || b.P("PostflightViolation").ValueKind!=JsonValueKind.Null ||
            b.I("ActualInput") is <1 or >570784 || b.I("ActualInput")!=c.I("PromptTokens") ||
            doc.S("model")!=RelayModel || doc.S("reasoning_effort")!="max" || doc.I("max_tokens")!=393216 ||
            doc.P("stream").ValueKind!=JsonValueKind.False || !doc.B("parallel_tool_calls") ||
            doc.At("thinking.type").Value()!="enabled" || doc.S("tool_choice")!="auto" ||
            names.Count==0 || names.Count!=list.Length || list.Length!=c.I("ActiveToolCount") ||
            list.Any(string.IsNullOrWhiteSpace) || !list.SequenceEqual(c.List("ActiveTools").Select(z=>z.Value())))return false;
        string raw=doc.GetRawText();int bytes=SegmentBytes(raw);long estimate=(bytes*2L+4)/5;
        return Digest(raw)==c.S("RequestSha256") && bytes==b.I("CandidateUtf8Bytes") &&
            estimate<=570784 && estimate==b.I("EstimatedInputTokens");
    }

    // Only called inside NoteTransitRelease after every sender digest, typed
    // echo, slot and immediate same-phase recipient has matched.
    private void NoteMoveSegments(J from,J to,J sent,J next,J[] issued,J[] messages,int at,J row,string body)
    {
        int receiver=to.I("CallSequence");
        if(!segmentCandidates.TryAdd(receiver,null)){segmentCandidates[receiver]=null;return;}
        var stamp=to.P("PreviousMoveSegments");
        int t=from.I("Turn"),e=from.I("EmpireIndex"),r=from.I("Round"),seq=from.I("CallSequence");
        if(stamp.ValueKind!=JsonValueKind.Object || !UniqueKeys(stamp) || game=="" || load=="" ||
            r is <2 or >76 || m.At("RedactedConfig.PlayerRoundsPerTurn").ValueKind!=JsonValueKind.Number ||
            m.P("RedactedConfig").I("PlayerRoundsPerTurn")!=80 || !SegmentCall(from,sent,out var old) ||
            !SegmentCall(to,next,out var fresh) || from.S("RequestSha256")==to.S("RequestSha256") ||
            at+issued.Length!=messages.Length-1 || at<3 || issued.Length==0 ||
            row.S("Outcome")!="Applied" || row.S("PhaseKind")!="Interactive" || row.I("SubPhase")!=r ||
            ApproachPath(row)=="Mismatch" ||
            !Dispatched(row) || !SuccessfulOrder(row) ||
            orders.Select((x,i)=>(x,i)).Where(v=>v.x.Equals(row)).ToArray() is not [var hit])return;
        var tool=issued[^1];var d=tool.P("Delivery");var obs=tool.P("Observation");
        if(tool.S("ToolName") is not ("move_army" or "army_upkeep") ||
            tool.S("ToolName")=="move_army" && d.I("MovePairVersion")!=1 ||
            row.S("ActionId")!=tool.S("ToolCallId") || row.S("ToolCallId")!=row.S("ActionId") ||
            row.S("ReceiptId")!=tool.S("ReceiptId") || row.S("ReceiptId")=="" ||
            d.P("OrderText").Known() || d.P("MovementAlert").Known() || body.Length is <10 or >16384 ||
            body!="SUCCESS: "+row.S("VerificationMessage") || d.S("BodySha256")!=Digest(body) ||
            body.Split("SUCCESS: ",StringSplitOptions.None).Length!=2 || body.Contains(DeniedLimitNotice,StringComparison.Ordinal) ||
            body.Contains("\n\n[T",StringComparison.Ordinal) || body.Contains("[Dynamic Palette Update",StringComparison.Ordinal) ||
            obs.S("GameId")!=game || obs.S("LoadId")!=load || obs.I("Turn")!=t || obs.I("EmpireIndex")!=e ||
            obs.List("ActionIds").ToArray() is not [var action] || action.ValueKind!=JsonValueKind.String ||
            action.Value()!=row.S("ActionId") || obs.I("InputFrame")!=d.I("InputFrame") ||
            obs.I("ReturnedFrame")!=d.I("ReturnedFrame") || d.I("InputFrame")<0 || d.I("InputFrame")>=d.I("ReturnedFrame") ||
            d.P("InputObservation").ValueKind!=JsonValueKind.Number || !d.P("InputObservation").TryGetInt64(out long first) ||
            d.P("ReturnedObservation").ValueKind!=JsonValueKind.Number || !d.P("ReturnedObservation").TryGetInt64(out long last) ||
            first<=0 || last<=first || Stamp(d,"InputCapturedAtUtc") is not {} start || start==default ||
            Stamp(d,"ReturnedCapturedAtUtc") is not {} finish || finish<=start)return;

        // No earlier rewrite or hidden continuation. Siblings must carry their
        // exact signed bodies. The last result is the sole candidate for a suffix.
        var prior=sent.List("messages").ToArray();
        if(prior.Length!=at || prior[0].S("role")!="system" || prior[1].S("role")!="user" ||
            !prior.Select(z=>z.GetRawText()).SequenceEqual(messages.Take(at).Select(z=>z.GetRawText())))return;
        var callsInEcho=messages[at].List("tool_calls").ToArray();
        if(callsInEcho.Length!=issued.Length)return;
        for(int i=0;i<issued.Length;i++){
            var message=messages[at+1+i];var tc=callsInEcho[i];var sibling=issued[i];
            if(!WholeObject(message,3) || message.P("content").ValueKind!=JsonValueKind.String ||
                !WholeObject(tc,4) || tc.I("index")!=i || tc.S("type")!="function" ||
                !WholeObject(tc.P("function"),2) || !UniqueKeys(sibling) ||
                i+1<issued.Length && VerifiedBody(sibling.P("Delivery"),message.S("content"))!=message.S("content"))return;
        }

        // Do not infer an exclusion reason from a missing tool. Cover an exact
        // unchanged palette or deterministic additions only, with no free-form notices.
        if(!old.IsSubsetOf(fresh) || RetirementPalette(from,to,old,fresh) is not {} addition || addition.Length>1025)return;
        string clock=$"\n\n[T{t} E{e} turn response {r+1}/80] {80-r} response(s) left including this one.";
        var before=from.P("BudgetCheck");var after=to.P("BudgetCheck");
        string notice=before.I("EstimatedInputTokens")*10L>=570784L*7?DeniedLimitNotice:"";
        string suffix=addition+clock+notice;
        var raw=messages[^1].P("content");
        if(raw.GetString()!=body+suffix || raw.GetRawText()!=JsonSerializer.Serialize(body+suffix,SegmentWire) ||
            DeniedClockBody(from,sent,suffix) is not {} shortTail ||
            !TextRetirementClock(prior[^1],shortTail,t,e,r,d.I("ReturnedFrame"),"",addition,false))return;
        object Bytes(J call,J b)=>new{RequestSha=call.S("RequestSha256"),Bytes=b.I("CandidateUtf8Bytes"),
            Estimate=b.I("EstimatedInputTokens"),Actual=b.I("ActualInput"),Limit=b.I("InputLimit"),
            Window=b.I("ContextWindow"),Reserve=b.I("OutputReserve")};
        object? Part(string s)=>s.Length==0?null:new{Chars=s.Length,Utf8Bytes=SegmentBytes(s),Sha256=Digest(s)};
        int jsonBytes=SegmentBytes(raw.GetRawText());
        var expected=new{Schema=1,Turn=t,Seat=e,Round=r,Source=seq,Receiver=receiver,Slot=issued.Length,Count=issued.Length,
            Frame=d.I("ReturnedFrame"),Observation=last,CaptureTicks=finish.UtcDateTime.Ticks,ScopeSha=Digest(Digest(game)+Digest(load)),
            ActionSha=Digest(row.S("ActionId")),ReceiptSha=Digest(row.S("ReceiptId")),
            ToolDigest=ToolDigest(tool.S("ToolCallId"),tool.S("ToolName"),tool.S("ArgumentsJson")),
            Prior=Bytes(from,before),Next=Bytes(to,after),Body=Part(body),Menu=Part(addition),Clock=Part(clock),
            Advisory=Part(notice),Delivered=Part(body+suffix),JsonValueBytes=jsonBytes};
        // The operator writes a compact typed object. Require every field and type,
        // explicit nulls, order and canonical integer spelling, no unknown claims.
        if(JsonSerializer.Serialize(stamp)!=JsonSerializer.Serialize(expected))return;
        segmentCandidates[receiver]=new(tool,hit.i,t,e,r,seq,receiver,issued.Length,d.I("ReturnedFrame"),last,
            body.Length,addition.Length,clock.Length,notice.Length,SegmentBytes(body+suffix),jsonBytes,
            before.I("CandidateUtf8Bytes"),before.I("EstimatedInputTokens"),after.I("CandidateUtf8Bytes"));
    }
}
