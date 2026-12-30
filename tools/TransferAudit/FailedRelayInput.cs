using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    // This is an archived input, never an acknowledgement or a resumption token.
    sealed record RelayInput(int Turn,int Seat,int Previous,int Attempt,int HttpStatus,int Attempts,
        int BatchSize,string LocalStatus,int BoundBodies,bool Acknowledged,int DeliveryCredit);
    readonly List<RelayInput> relayInputs=[];

    static bool EmptyRelayReply(J previous,J failed)
    {
        static bool False(J row,string field)=>row.P(field).ValueKind==JsonValueKind.False;
        int r=previous.I("Round");
        return UniqueKeys(previous) && UniqueKeys(failed) && Valid(previous) && !CodexExpected(failed) &&
            previous.S("ServedModel")==RelayModel && previous.S("ReasoningEffort")=="max" &&
            previous.I("MaxOutputTokens")==393216 && previous.S("FinishReason")=="tool_calls" &&
            previous.I("CallSequence")>0 && failed.I("CallSequence")>previous.I("CallSequence") &&
            previous.I("Turn")>0 && previous.I("EmpireIndex")>=0 && previous.I("SubPhaseIndex")==1 &&
            r is >=1 and <100 && previous.I("CallIndexWithinTurn")==r &&
            previous.S("PhaseKind")=="Interactive" && failed.S("PhaseKind")=="Interactive" &&
            new[]{"Turn","EmpireIndex","SubPhaseIndex"}.All(k=>previous.I(k)==failed.I(k)) &&
            failed.I("Round")==r+1 && failed.I("CallIndexWithinTurn")==r+1 &&
            failed.S("RequestedModel")==RelayModel && failed.S("ReasoningEffort")=="max" &&
            failed.I("MaxOutputTokens")==393216 && failed.B("ParallelToolCallsWireSent") &&
            failed.S("ServedModel")=="" && failed.S("FinishReason")=="" && !failed.P("AgyWrite").Known() &&
            failed.I("HttpStatusCode") is >=400 and <=599 && failed.S("FinalTransportStage")=="HttpStatus" &&
            failed.I("Attempts")>0 && failed.I("TransportTraceVersion")==1 &&
            failed.I("ResponseChars")==0 && failed.I("CommandCount")==0 && failed.I("SseChunkCount")==0 &&
            HasRows(failed,"ReturnedToolDigests") && !failed.List("ReturnedToolDigests").Any() &&
            new[]{"Succeeded","ParseSucceeded","UsageReported","StreamRequested","WireMatches",
                "PromptUsageReported","CompletionUsageReported"}.All(k=>False(failed,k)) &&
            new[]{"PromptTokens","CompletionTokens","ReasoningTokens","TotalTokens"}.All(k=>!failed.P(k).Known()) &&
            UpperDigest(failed.S("RequestSha256")) && failed.S("RequestSha256")!=previous.S("RequestSha256");
    }

    // Accept only the terminal, ordered assistant/tool block. Nothing appended to a
    // signed prefix contributes to a fact. The renderer can leave a single newline
    // or append the independently reconstructed round clock to the very last item.
    static bool PackedRelayReads(J doc,J prior,J[] batch,int limit)
    {
        int t=prior.I("Turn"),e=prior.I("EmpireIndex"),r=prior.I("Round");
        if(t<=0 || e<0 || r<1 || limit>100 || limit-r<3 || batch.Length is <1 or >64 ||
           !UniqueKeys(doc) || doc.S("model")!=RelayModel || doc.I("max_tokens")!=393216 ||
           doc.S("reasoning_effort")!="max" || doc.At("thinking.type").Value()!="enabled" ||
           !doc.B("parallel_tool_calls") || doc.P("stream").ValueKind!=JsonValueKind.False ||
           doc.S("tool_choice")!="auto" || !doc.List("tools").Any() ||
           !ContiguousToolResults(doc,batch,1))return false;
        var ms=doc.List("messages").ToArray();
        int at=ms.Length-batch.Length-1;
        if(at<0 || ms[at].S("role")!="assistant")return false;
        var echo=ms[at].List("tool_calls").ToArray();
        if(echo.Length!=batch.Length)return false;
        var replies=ms.Where(m=>m.S("role")=="tool").ToLookup(m=>m.S("tool_call_id"));
        var calls=ms.Where(m=>m.S("role")=="assistant").SelectMany(m=>m.List("tool_calls")).ToLookup(m=>m.S("id"));
        string suffix=FormattableString.Invariant($"\n\n[T{t} E{e} turn response {r+1}/{limit}] {limit-r} response(s) left including this one.");
        for(int i=0;i<batch.Length;i++){
            var tool=batch[i];var result=ms[at+1+i];
            string id=tool.S("ToolCallId"),name=tool.S("ToolName");
            if(!UniqueKeys(tool) || !tool.B("Succeeded") || tool.I("OrderRows")!=0 ||
                tool.P("IsEndTurnGate").ValueKind!=JsonValueKind.False ||
                tool.I("Turn")!=t || tool.I("EmpireIndex")!=e || tool.I("Round")!=r ||
                tool.I("ProviderCallSequence")!=prior.I("CallSequence") ||
                !TypedEcho(echo[i],tool) || replies[id].Count()!=1 || calls[id].Count()!=1 ||
                result.S("role")!="tool" || result.S("tool_call_id")!=id ||
                result.P("name").Known() && result.S("name")!=name)return false;
            string content=result.S("content");
            if(VerifiedBody(tool.P("Delivery"),content) is not {Length:>0} body ||
                string.IsNullOrWhiteSpace(body))return false;
            string tail=content[body.Length..];
            if(i==batch.Length-1 ? tail!=suffix : tail is not ("" or "\n" or "\r\n"))return false;
        }
        return true;
    }

    void NoteInterruptedRelay(J prior,J failed,J[] batch)
    {
        if(!EmptyRelayReply(prior,failed) || !SignPassage(prior))return;
        int t=prior.I("Turn"),e=prior.I("EmpireIndex"),i=failed.I("CallIndexWithinTurn"),seq=failed.I("CallSequence");
        var cfg=m.P("RedactedConfig");var profile=AuditProfile(cfg,e);
        if(profile.S("ProviderName")!="XS" || profile.S("Model")!=RelayModel || !profile.B("RequireServedModelMatch") ||
           !profile.B("ParallelToolCalls") || profile.P("Stream").ValueKind!=JsonValueKind.False ||
           profile.S("ReasoningEffort")!="max" || profile.I("MaxOutputTokens")!=393216 ||
           !RecordedPriorAttempts(failed,profile) ||
           tools.Any(x=>x.I("ProviderCallSequence")==seq || x.I("Turn")==t && x.I("EmpireIndex")==e &&
              x.I("Round")==i && x.I("SubPhaseIndex")==1) ||
           orders.Any(x=>x.I("Turn")==t && x.I("EmpireIndex")==e && x.I("SubPhaseIndex")==1 && x.I("Round")==i) ||
           calls.Count(c=>c.I("Turn")==t && c.I("EmpireIndex")==e && c.I("CallIndexWithinTurn")==i)!=1)return;
        void Record(string status,int n=0)=>relayInputs.Add(new(t,e,prior.I("CallSequence"),seq,failed.I("HttpStatusCode"),
            failed.I("Attempts"),batch.Length,status,n,false,0));
        var file=Child(FormattableString.Invariant($"turns/turn_{t:D4}/empire_{e}/call_{i:D2}_request.json"));
        try{
            if(!File.Exists(file)){Record("NotArchived");return;}
            var bytes=ReadPublishedBytes(file);
            if(!Digest(bytes).Same(failed.S("RequestSha256"))){Record("HashMismatch");return;}
            var doc=Parse(bytes);
            if(PackedRelayReads(doc,prior,batch,cfg.I("PlayerRoundsPerTurn")) &&
                MeasuredAllowance(cfg,failed,doc))Record("BodiesInSavedInput",batch.Length);
            else Record("UnverifiedBatch");
        }catch(Exception ex) when(ex is IOException or JsonException or UnauthorizedAccessException or InvalidDataException){
            Record("Unreadable");
        }
    }
}
