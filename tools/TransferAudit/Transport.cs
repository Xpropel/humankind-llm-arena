using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Remote success only. ParseNonStreamingResponse records request_id first,
    // then id. These opaque strings are case-sensitive and are never reported.
    // Older ledgers may predate the field. An empty current value means neither
    // key supplied a nonempty string. CLI adapters retain their own proofs.
    static bool RemoteReplyIdMatches(J c,J raw)
    {
        if(!c.B("Succeeded") || !c.B("ParseSucceeded") || c.I("HttpStatusCode")!=200 ||
            c.P("StreamRequested").ValueKind!=JsonValueKind.False || c.I("SseChunkCount")!=0 ||
            CodexExpected(c) || c.P("AgyWrite").Known())return true;
        var saved=c.P("RequestId");
        string id=raw.S("request_id");
        if(id.Length==0)id=raw.S("id");
        if(saved.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            return !c.P("TransportTraceVersion").Known() || id.Length==0;
        return saved.ValueKind==JsonValueKind.String && saved.GetString()==id;
    }

    // Use the persisted HTTP envelope (the local CLI adapter's output for AGY).
    // Never print a reply, tool argument, message, provider ID or hidden reasoning.
    static bool RawReply(J c,J raw)
    {
        var choices=raw.List("choices").ToArray();
        if(UnclosedMarker(c) || choices.Length!=1 || !UniqueKeys(raw) || raw.S("model")!=c.S("ServedModel") ||
            choices[0].S("finish_reason")!=c.S("FinishReason") || !RemoteReplyIdMatches(c,raw))return false;
        var reply=choices[0].P("message");
        if(reply.S("role")!="assistant" || reply.P("tool_calls").Known() &&
            reply.P("tool_calls").ValueKind!=JsonValueKind.Array)return false;
        var calls=reply.List("tool_calls").ToArray();
        var expected=c.List("ReturnedToolDigests").Select(h=>h.Value()).ToArray();
        return c.P("ReturnedToolDigests").ValueKind==JsonValueKind.Array &&
            // Some read-only invocations are filed as consulted topics, not orders.
            c.I("CommandCount")>=0 && calls.Length==c.I("CommandCount")+c.List("ConsultedTopics").Count() &&
            calls.All(v=>v.S("id").Length>0 && v.S("type")=="function" &&
                v.At("function.name").ValueKind==JsonValueKind.String && v.At("function.arguments").ValueKind==JsonValueKind.String) &&
            expected.SequenceEqual(calls.Select(v=>ToolDigest(v.S("id"),v.P("function").S("name"),v.P("function").S("arguments"))),StringComparer.OrdinalIgnoreCase);
    }

    static bool InputWritten(J c,J request)
    {
        var p=c.P("AgyWrite");
        return p.S("SourceSha256").Same(c.S("RequestSha256")) && VerifyLocalWrite(p,request);
    }
    // Only called for a delivered response. Failure-side reconnect eligibility
    // is a separate decision and must never grant credit for an order.
    static bool RetriesMatch(J c,J profile)=>
        !c.P("RetryNotBeforeUtc").Known() && c.S("FinalTransportStage")=="" && RecordedPriorAttempts(c,profile);

    // Validate only already recorded attempts. Eligibility and delivery require
    // their own, independent checks on the terminal response.
    static bool RecordedPriorAttempts(J c,J profile)
    {
        int attempts=c.I("Attempts"),seconds=Math.Max(60,profile.I("RequestTimeoutSeconds"));
        int cap=Math.Max(1,profile.I("MaxRetries"));
        bool current=c.P("TransportTraceVersion").Known();
        if(current && c.I("TransportTraceVersion")!=1 ||
            c.P("PriorRetries").ValueKind!=JsonValueKind.Array || c.P("PriorHttpStatuses").ValueKind!=JsonValueKind.Array ||
            c.P("PriorConnectionFailures").ValueKind!=JsonValueKind.Object || attempts<1 || !UniqueKeys(c) ||
            c.P("TotalElapsedMs").D() is not decimal elapsed || elapsed<0)return false;
        var rows=c.List("PriorRetries").ToArray();
        if(rows.Length!=attempts-1)return false;
        var links=c.P("PriorConnectionFailures");
        var statuses=c.List("PriorHttpStatuses").ToArray();
        int h=0,known=0;
        bool fallback=false;
        decimal spent=0;
        int[] backoff=[2,5,12,25,45,60,60];
        for(int i=0;i<rows.Length;i++){
            var x=rows[i];int code=x.I("HttpStatus");
            string reason=x.S("Reason"),link=links.S((i+1).ToString(System.Globalization.CultureInfo.InvariantCulture));
            bool unknown=reason is "ResetAfterSend" or "TimeoutBeforeHeaders" ||
                current && reason=="HttpStatus" && code is 408 or 499 or >=500 and <=599;
            if(x.I("Attempt")!=i+1 || x.P("PlannedDelayMs").D() is not decimal delay || delay<0 || delay>1000m*seconds ||
                x.P("AttemptMs").D() is not decimal duration || duration<0 || duration>elapsed ||
                x.P("UpstreamUsageUnknown").ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
                x.B("UpstreamUsageUnknown")!=unknown ||
                reason!="ParallelParameterRejected" && delay<1000m*backoff[Math.Min(i,backoff.Length-1)])return false;
            spent+=duration+delay;
            if(spent>elapsed+50)return false;
            if(reason is "ParallelParameterRejected" or "HttpStatus"){
                if(link!="" || h>=statuses.Length || statuses[h].ValueKind!=JsonValueKind.Number ||
                    !statuses[h++].TryGetInt32(out int status) || status!=code)return false;
                if(reason=="HttpStatus"){
                    if(code is not (408 or 429 or 499 or 500 or 502 or 503 or 504))return false;
                }else {
                    if(fallback || delay!=0 || code is not (400 or 422))return false;
                    fallback=true;
                    if(i+1==cap && cap<int.MaxValue)cap++;
                }
            }else {
                if(code!=0)return false;
                if(reason=="TimeoutBeforeHeaders"){
                    if(link!="" || duration+50<seconds*1000m)return false;
                }else if(reason=="ResetAfterSend"){
                    if(!link.StartsWith("PostSendTransportReset",StringComparison.Ordinal))return false;
                    known++;
                }else if(reason=="PreConnect"){
                    if(link is not ("NameResolutionError" or "ConnectionRefused"))return false;
                    known++;
                }else return false;
            }
        }
        return attempts<=cap && statuses.Length==h && links.EnumerateObject().Count()==known;
    }

    bool CompareProvider(J c,J request)
    {
        int e=c.I("EmpireIndex"),t=c.I("Turn"),r=c.I("Round"),providerStart=checks.Count;
        void Fact(string key,bool ok,string? status=null)=>CheckValue("ProviderProof",t,e,r,-1,key,"1",ok?"1":"0",status);
        J raw=FilesForCall(c).RawResponse(ReadCallFile);
        var cfg=m.P("RedactedConfig");J profile=cfg.P("EmpireModelOverrides").P(e.ToString());
        if(!profile.Known())profile=cfg.P("DefaultModelProfile");
        Fact("ModelAndLimits",profile.S("Model")==c.S("RequestedModel") && profile.S("ReasoningEffort")==c.S("ReasoningEffort") &&
            profile.I("MaxOutputTokens")==c.I("MaxOutputTokens") && request.I("max_tokens")==c.I("MaxOutputTokens"));
        bool codex=CodexProfile(profile);
        bool rawMatches=RawReply(c,raw) && (!codex || CodexInputBound(c,request) && CodexReplyBound(c,raw));
        Fact("ReplyTools",rawMatches);
        var relay=XsMax(cfg,profile,c,request,raw);
        envelopes.Add(relay);
        var u=raw.P("usage");
        foreach(var (from,to) in new[]{("prompt_tokens","PromptTokens"),("completion_tokens","CompletionTokens"),("total_tokens","TotalTokens")})
            Fact(to,u.I(from)>=0 && u.I(from)==c.I(to));
        bool local=profile.S("ProviderName")=="agy-cli";
        if(codex)Fact("CodexInput",CodexInputBound(c,request));
        else if(local)Fact("AgyInput",InputWritten(c,request),c.P("AgyWrite").Known()?null:"MissingWriteReceipt");
        else if(c.P("AgyWrite").Known())Fact("UnexpectedLocalReceipt",false);
        if(codex)Fact("CodexProcess",LocalCodexReceipt(c) && CodexReplyBound(c,raw));
        else if(c.P("PriorRetries").Known() || c.I("Attempts")!=1 || c.P("TransportTraceVersion").Known())
            Fact("RetryEvidence",RetriesMatch(c,profile),c.P("PriorRetries").Known() || c.P("TransportTraceVersion").Known()?null:"NoRetryTrace");
        void Detail(string key,string field,string flag,string parent,J observed){
            bool given=observed.Known();
            bool good=given==c.B(flag) && given==c.P(field).Known() &&
                (!given || (observed.D() is >=0 && observed.D()<=c.I(parent) && observed.D()==c.I(field)));
            CheckValue("UsageDetail",t,e,r,-1,key,observed.Value(),c.P(field).Value(),!good?"Mismatch":given?"Match":"Unreported");
        }
        var cache=u.At("prompt_tokens_details.cached_tokens");
        if(!cache.Known())cache=u.P("prompt_cache_hit_tokens");
        Detail("Cache","CachedTokens","CacheUsageReported","PromptTokens",cache);
        Detail("Reasoning","ReasoningTokens","ReasoningUsageReported","CompletionTokens",u.At("completion_tokens_details.reasoning_tokens"));
        var budget=c.P("BudgetCheck");
        if(budget.B("Enforced")){
            var limit=cfg.P("ContextBudget");
            var input=c.I("PromptTokens");
            Fact("WithinInputBudget",budget.I("ActualInput")==input && MeasuredAllowance(cfg,c,request) &&
                 input>0 && input<=budget.I("InputLimit") && budget.I("OutputReserve")>=c.I("MaxOutputTokens") &&
                 budget.I("ContextWindow")== (codex?LocalCodexWindow:limit.I("ContextWindowTokens")) && (long)input+budget.I("OutputReserve")<=budget.I("ContextWindow") &&
                 !budget.P("PreflightViolation").Known() && !budget.P("PostflightViolation").Known());
            var bytes=System.Text.Encoding.UTF8.GetByteCount(request.GetRawText());
            long billed=Math.Max((long)bytes,budget.I("AgyPromptAndSchemaBytes"));
            if(codex)billed=Math.Max(billed,budget.I("CodexInputBytes"));
            long estimate=(billed*2+4)/5;
            Fact("WirePlan",(!codex || CodexWirePlan(budget,request)) && budget.I("CandidateUtf8Bytes")==bytes && budget.I("EstimatedInputTokens")==estimate &&
                estimate<=budget.I("InputLimit") && estimate+budget.I("OutputReserve")<=budget.I("ContextWindow") &&
                (local?budget.I("AgyPromptAndSchemaBytes")>0:!budget.P("AgyPromptAndSchemaBytes").Known()));
        }
        AddProviderCheck(cfg,profile,c,request,raw,relay,providerStart);
        NoteWireSize(c,request);
        return rawMatches;
    }
}
