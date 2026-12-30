using System.Text;
using System.Text.Json;
using System.Text.Encodings.Web;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    const string LocalCodexModel="gpt-6.3-astra",LocalCodexProvider="codex-cli";
    const int LocalCodexWindow=828400,LocalCodexOutput=221616;
    static bool CodexProfile(J profile)=>profile.S("ProviderName")==LocalCodexProvider;
    static J AuditProfile(J cfg,int seat){
        var profile=cfg.P("EmpireModelOverrides").P(seat.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return profile.Known()?profile:cfg.P("DefaultModelProfile");
    }
    // A successful call may not contain even a null or alternate-cased
    // failure marker. Halt before filtering valid calls could skip a round.
    static bool MarkerName(JsonProperty p)=>p.Name.Trim().Equals("CodexUnclosed",StringComparison.OrdinalIgnoreCase);
    static bool NestedUnclosed(JsonProperty p)=>p.Value.ValueKind==JsonValueKind.Object &&
        (p.Name.Trim().Equals("CodexWrite",StringComparison.OrdinalIgnoreCase) ||
         p.Name.Trim().Equals("CodexNotices",StringComparison.OrdinalIgnoreCase)) && p.Value.EnumerateObject().Any(MarkerName);
    static bool UnclosedMarker(J c)=>c.ValueKind==JsonValueKind.Object &&
        c.EnumerateObject().Any(p=>MarkerName(p) || NestedUnclosed(p));
    static bool ConsistentUnclosed(J c)
    {
        if(!UnclosedMarker(c))return true;
        if(c.EnumerateObject().Any(NestedUnclosed))return false;
        var d=c.P("CodexUnclosed");
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if(!c.EnumerateObject().All(p=>seen.Add(p.Name.Trim())) || d.ValueKind!=JsonValueKind.Object ||
            d.EnumerateObject().Count()!=7 || !UniqueKeys(d) || d.I("Schema")!=1 || d.I("InputsClosed")!=1)return false;
        int a=d.I("AnswersOpened"),b=d.I("AnswersClosed"),q=d.I("ReasoningOpened"),r=d.I("ReasoningClosed"),u=d.I("UsageEvents");
        return b is 0 or 1 && a>=b && r>=0 && q>=r && u>=0 && u<=b && (a>b || q>r) && 9L+a+b+q+r+u<=262144 &&
            c.P("Succeeded").ValueKind==JsonValueKind.False && c.P("ParseSucceeded").ValueKind==JsonValueKind.False &&
            c.P("WireMatches").ValueKind==JsonValueKind.False && c.P("StreamRequested").ValueKind==JsonValueKind.False &&
            c.S("RequestedModel")==LocalCodexModel && c.S("ServedModel")=="" && c.I("HttpStatusCode")==0 &&
            c.S("FinalTransportStage")=="CodexUnclosedItem" && c.S("ErrorMessage")=="CodexUnclosedItem" &&
            c.I("Attempts")==1 && c.I("CommandCount")==0 && c.I("ResponseChars")==0 && c.I("ReasoningChars")==0 &&
            c.P("ReturnedToolDigests").ValueKind==JsonValueKind.Array && !c.List("ReturnedToolDigests").Any() &&
            !c.P("CodexWrite").Known() && !c.P("CodexNotices").Known() && !c.P("AgyWrite").Known() &&
            c.P("UsageReported").ValueKind==JsonValueKind.False && !c.P("ProviderUsage").Known() &&
            new[]{"PromptTokens","CompletionTokens","ReasoningTokens","CachedTokens","TotalTokens"}.All(k=>!c.P(k).Known());
    }
    static bool CodexExpected(J c)=>UnclosedMarker(c) || c.P("CodexNotices").ValueKind!=JsonValueKind.Undefined || c.P("CodexWrite").Known() || c.S("RequestedModel")==LocalCodexModel || c.S("ServedModel")==LocalCodexModel ||
        c.S("FinalTransportStage")=="CodexCli" || c.At("BudgetCheck.CodexInputBytes").Known() || c.At("BudgetCheck.CodexInputCharacters").Known();
    static bool UpperDigest(string value)=>value.Length==64 && value.All(char.IsAsciiHexDigitUpper);
    // A compatibility status on a local response has zero evidentiary value on its own.
    static readonly string[] CodexFields=[
        "Schema","Provider","Model","Effort","ExitCode",
        "Isolated","Ephemeral","ReadOnly","NoApprovalRequests","ModelContextWindow",
        "OutputLimit","InputTokens","OutputTokens","ReasoningTokens","CachedTokens",
        "TotalTokens","PayloadSha256","SchemaSha256","InputEchoSha256","ThreadSha256",
        "TurnSha256","CliSha256","WritesSha256","WrittenBytes","WrittenLines",
        "AnswerSha256","ReplySha256","AgentAnswers","UsageReports","Reroutes",
        "ThreadBound","TurnBound","Completed","Closed"];
    static bool CodexSealed(J r){
        if(!UpperDigest(r.S("EvidenceSha256")) || !UniqueKeys(r))return false;
        return Digest(string.Join("\n",CodexFields.Select(name=>r.P(name).Value())))==r.S("EvidenceSha256");
    }
    static bool LocalCodexReceipt(J c)
    {
        var r=c.P("CodexWrite");
        int input=r.I("InputTokens"),output=r.I("OutputTokens"),reasoning=r.I("ReasoningTokens"),
            cache=r.I("CachedTokens"),total=r.I("TotalTokens");
        if(UnclosedMarker(c) || !NoticeProof(c) || !CodexSealed(r) || !r.B("Verified") || c.S("RequestId")!="codex_"+r.S("TurnSha256") ||
            r.I("Schema")!=1 || r.S("Provider")!=LocalCodexProvider ||
            r.S("Model")!=LocalCodexModel || r.S("Effort")!="max" || r.I("ExitCode")!=0 ||
            !r.B("Isolated") || !r.B("Ephemeral") || !r.B("ReadOnly") || !r.B("NoApprovalRequests") ||
            !r.B("ThreadBound") || !r.B("TurnBound") || !r.B("Completed") || !r.B("Closed") ||
            r.I("ModelContextWindow")!=LocalCodexWindow || r.I("OutputLimit")!=LocalCodexOutput ||
            r.I("WrittenLines")!=4 || r.P("WrittenBytes").ValueKind!=JsonValueKind.Number ||
            !r.P("WrittenBytes").TryGetInt64(out long sent) || sent<=0 || r.I("AgentAnswers")!=1 ||
            r.I("UsageReports")!=1 || r.I("Reroutes")!=0 || input<=0 || output<=0 || output>LocalCodexOutput ||
            reasoning<0 || reasoning>output || cache<0 || cache>input || (long)input+output!=total || total>LocalCodexWindow ||
            r.S("ThreadSha256")==r.S("TurnSha256") || r.S("InputEchoSha256")!=r.S("PayloadSha256") ||
            !r.S("PayloadSha256").Same(c.S("RequestSha256")) || new[]{"Payload","Schema","Thread","Turn","Cli","Writes","Answer","Reply"}
                .Any(k=>!UpperDigest(r.S(k+"Sha256"))))return false;
        return c.B("Succeeded") && c.B("ParseSucceeded") && c.B("WireMatches") && c.I("HttpStatusCode")==200 &&
            c.S("RequestedModel")==LocalCodexModel && c.S("ServedModel")==LocalCodexModel && c.S("ReasoningEffort")=="max" &&
            c.I("MaxOutputTokens")==LocalCodexOutput && !c.P("AgyWrite").Known() && c.I("Attempts")==1 &&
            c.P("StreamRequested").ValueKind==JsonValueKind.False && c.I("SseChunkCount")==0 &&
            c.B("UsageReported") && c.B("CacheUsageReported") && c.B("ReasoningUsageReported") &&
            c.I("PromptTokens")==input && c.I("CompletionTokens")==output && c.I("CachedTokens")==cache &&
            c.I("ReasoningTokens")==reasoning && c.I("TotalTokens")==total &&
            (!c.P("PriorRetries").Known() || c.P("PriorRetries").ValueKind==JsonValueKind.Array && !c.List("PriorRetries").Any()) &&
            (!c.P("PriorHttpStatuses").Known() || c.P("PriorHttpStatuses").ValueKind==JsonValueKind.Array && !c.List("PriorHttpStatuses").Any()) &&
            (!c.P("PriorConnectionFailures").Known() || c.P("PriorConnectionFailures").ValueKind==JsonValueKind.Object &&
                !c.P("PriorConnectionFailures").EnumerateObject().Any()) &&
            !c.P("RetryNotBeforeUtc").Known() && c.S("FinalTransportStage")=="CodexCli";
    }

    // The CLI receives the exact serialized request. Rebuild the schema without using a claimed schema in the receipt.
    static string? LocalContract(J request)
    {
        if(request.ValueKind!=JsonValueKind.Object || !UniqueKeys(request) || request.S("model")!=LocalCodexModel ||
            request.S("reasoning_effort")!="max" || request.I("max_tokens")!=LocalCodexOutput ||
            request.P("stream").ValueKind!=JsonValueKind.False || !request.List("messages").Any() ||
            request.List("messages").Any(x=>x.S("role") is not ("system" or "developer" or "user" or "assistant" or "tool") ||
                x.P("reasoning_content").Known() && (x.P("reasoning_content").ValueKind!=JsonValueKind.String || x.S("reasoning_content")!="")) ||
            request.EnumerateObject().Any(p=>p.Name is not ("model" or "reasoning_effort" or "max_tokens" or "stream" or
                "messages" or "tools" or "tool_choice" or "parallel_tool_calls")))return null;
        bool parallel=request.B("parallel_tool_calls");
        var names=new List<string>();
        if(request.P("tools").ValueKind!=JsonValueKind.Undefined){
            if(!request.List("tools").Any() || request.S("tool_choice") is not ("required" or "auto") ||
                request.P("parallel_tool_calls").ValueKind is not (JsonValueKind.True or JsonValueKind.False))return null;
            foreach(var entry in request.List("tools")){
                var function=entry.P("function");string name=function.S("name");
                if(entry.S("type")!="function" || function.P("parameters").ValueKind!=JsonValueKind.Object ||
                    name.Length is 0 or >128 || name.Any(c=>!char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-')) || names.Contains(name))return null;
                names.Add(name);
            }
        }else if(request.P("tool_choice").Known() || request.P("parallel_tool_calls").Known())return null;
        bool has=names.Count!=0;
        bool required=request.S("tool_choice")=="required";
        var schema=new{type="object",additionalProperties=false,required=new[]{"assistant_message","tool_calls"},
            properties=new{assistant_message=required?(object)new{type="string",@enum=new[]{""}}:new{type="string"},
            tool_calls=new{type="array",minItems=required?1:0,maxItems=has?(parallel?64:1):0,
                items=new{type="object",additionalProperties=false,required=new[]{"name","arguments_json"},
                    properties=new{name=new{type="string",@enum=has?names.ToArray():new[]{"unavailable"}},arguments_json=new{type="string"}}}}}};
        return JsonSerializer.Serialize(schema,new JsonSerializerOptions{Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping});
    }
    static bool CodexInputBound(J c,J request)=>LocalCodexReceipt(c) && LocalContract(request) is string schema &&
        c.At("CodexWrite.WrittenBytes").D()>Encoding.UTF8.GetByteCount(request.GetRawText()) &&
        Digest(request.GetRawText())==c.At("CodexWrite.PayloadSha256").Value() &&
        Digest(schema)==c.At("CodexWrite.SchemaSha256").Value();
    static bool CodexReplyBound(J c,J raw){
        var r=c.P("CodexWrite");
        if(!LocalCodexReceipt(c) || raw.ValueKind!=JsonValueKind.Object || !RawReply(c,raw) ||
            Digest(raw.GetRawText())!=r.S("ReplySha256") || raw.S("id")!="codex_"+r.S("TurnSha256"))return false;
        var usage=raw.P("usage");
        var message=raw.P("choices")[0].P("message");
        return usage.I("prompt_tokens")==r.I("InputTokens") && usage.I("completion_tokens")==r.I("OutputTokens") &&
            usage.I("total_tokens")==r.I("TotalTokens") && usage.At("prompt_tokens_details.cached_tokens").D()==r.I("CachedTokens") &&
            usage.At("completion_tokens_details.reasoning_tokens").D()==r.I("ReasoningTokens") &&
            message.List("tool_calls").Select((x,i)=>x.S("id")=="call_"+r.S("TurnSha256")[..20]+"_"+i.ToString(System.Globalization.CultureInfo.InvariantCulture)).All(x=>x);
    }
    bool PermitProviderInput(J c,J request){
        var profile=AuditProfile(m.P("RedactedConfig"),c.I("EmpireIndex"));
        return CodexProfile(profile)?CodexInputBound(c,request):!CodexExpected(c);
    }

    // R180's fixed base and contract instructions occupy 826 UTF-8 bytes.
    // A compiled protocol control checks this count against CodexSeat.InputBytes on every test run.
    static long LocalProtocolBytes(J request,string schema)=>
        826L+Encoding.UTF8.GetByteCount(request.GetRawText())+Encoding.UTF8.GetByteCount(schema);
    static bool CodexWirePlan(J budget,J request){
        if(LocalContract(request) is not string schema)return false;
        long bytes=LocalProtocolBytes(request,schema);
        int characters=request.GetRawText().Length;
        if(characters>1048576 || budget.I("CodexInputCharacters")!=characters)return false;
        return budget.S("Estimator")=="CodexInputAndContractUtf8BytesDiv2.5" && !budget.P("AgyPromptAndSchemaBytes").Known() &&
            budget.I("CandidateUtf8Bytes")==Encoding.UTF8.GetByteCount(request.GetRawText()) && budget.P("CodexInputBytes").D()==bytes &&
            budget.P("EstimatedInputTokens").D()==(bytes*2+4)/5;
    }
    static Envelope CodexMax(J cfg,J profile,J c,J request,J raw){
        int n=c.I("PromptTokens"),outcome=c.I("CompletionTokens");var b=c.P("BudgetCheck");
        bool identity=CodexProfile(profile) && profile.S("BaseUrl")=="http://codex-cli.local/v1" &&
            profile.S("Model")==LocalCodexModel && profile.B("RequireServedModelMatch") && Valid(c) && LocalCodexReceipt(c);
        bool submitted=profile.S("ReasoningEffort")=="max" && profile.P("Stream").ValueKind==JsonValueKind.False &&
            profile.B("ParallelToolCalls") && profile.I("MaxRetries")==1 && profile.I("RequestTimeoutSeconds")==1200 && CodexInputBound(c,request) &&
            request.List("tools").Any() && request.B("parallel_tool_calls") && c.B("ParallelToolCallsWireSent");
        bool limits=profile.I("MaxOutputTokens")==LocalCodexOutput &&
            b.I("OutputReserve")==LocalCodexOutput && b.I("ContextWindow")==LocalCodexWindow && b.I("ActualInput")==n && CodexWirePlan(b,request) &&
            n>0 && n<=b.I("InputLimit") && n+(long)LocalCodexOutput<=LocalCodexWindow &&
            n+(long)b.I("OutputReserve")<=b.I("ContextWindow") && !b.P("PreflightViolation").Known() &&
            !b.P("PostflightViolation").Known() && MeasuredAllowance(cfg,c,request);
        bool measured=CodexReplyBound(c,raw) && c.P("OutputCapExceeded").ValueKind==JsonValueKind.False &&
            c.B("PromptUsageReported") && c.B("CompletionUsageReported") && c.S("FinishReason")=="tool_calls" &&
            raw.List("choices").Single().P("message").List("tool_calls").Any();
        return new(c.I("CallSequence"),c.I("EmpireIndex"),c.I("Turn"),c.I("Round"),identity,submitted,limits,measured,n,outcome);
    }
    sealed record ProviderResult(int Sequence,int Seat,string Channel,bool Identity,bool Request,bool Limits,bool Usage,bool Passage);
    sealed record ChannelSeat(int Seat,string Channel,string Model,int ContextWindow,int OutputLimit,int Calls,int Verified,int Attempts,long Input,long Output);
    sealed record ChannelReport(string Run,string Scope,string Lineup,int Calls,int Verified,bool AllSeats,
        int Http200,int CliExit0,int Compatibility200,ChannelSeat[] Seats,ProviderResult[] Results);
    readonly List<ProviderResult> mixedChecks=[];
    bool MixedAttempt(){
        var cfg=m.P("RedactedConfig");
        return Enumerable.Range(0,4).Any(i=>CodexProfile(AuditProfile(cfg,i))) || calls.Any(CodexExpected);
    }
    void AddProviderCheck(J cfg,J profile,J c,J request,J raw,Envelope relay,int start){
        bool codex=CodexProfile(profile);
        var metric=codex?CodexMax(cfg,profile,c,request,raw):relay;
        bool ok=metric.Identity && metric.Request && metric.Limits && metric.Counters &&
            c.P("TotalElapsedMs").D()>0 && c.I("Attempts")>=1 && c.B("PromptUsageReported") && c.B("CompletionUsageReported") &&
            checks.Skip(start).All(k=>k.Stage switch{
                "ProviderProof"=>k.Status=="Match","UsageDetail"=>k.Status is "Match" or "Unreported",_=>true});
        mixedChecks.Add(new(metric.Sequence,metric.Seat,codex?"LocalCli":"RemoteHttp",metric.Identity,metric.Request,metric.Limits,metric.Counters,ok));
    }
    ChannelReport MixedProof(){
        var cfg=m.P("RedactedConfig");
        var roster=Enumerable.Range(0,4).Select(e=>AuditProfile(cfg,e)).ToArray();
        string lineup=new(roster.Select(x=>CodexProfile(x)?'C':x.S("ProviderName")=="XS"?'D':'?').ToArray());
        bool complete=lineup.Count(x=>x=='C')==2 && lineup.Count(x=>x=='D')==2 &&
            calls.Length>0 && calls.All(c=>c.I("CallSequence")>0 && c.I("EmpireIndex") is >=0 and <4) &&
            calls.Select(x=>x.I("CallSequence")).Distinct().Count()==calls.Length && calls.Length==mixedChecks.Count;
        var local=calls.Where(x=>x.I("EmpireIndex") is >=0 and <4 && CodexProfile(roster[x.I("EmpireIndex")])).ToArray();
        bool distinct=new[]{"ThreadSha256","TurnSha256"}.All(field=>local.Select(x=>x.P("CodexWrite").S(field))
            .Distinct(StringComparer.Ordinal).Count()==local.Length);
        var records=mixedChecks.ToLookup(x=>(x.Sequence,x.Seat));
        var seats=Enumerable.Range(0,4).Select(i=>{
            var items=calls.Where(x=>x.I("EmpireIndex")==i).ToArray();
            bool cli=CodexProfile(roster[i]);
            string channel=cli?"LocalCli":"RemoteHttp";
            int good=items.Count(c=>records[(c.I("CallSequence"),i)].ToArray() is [var row] && row.Passage && row.Channel==channel);
            return new ChannelSeat(i,channel,cli?LocalCodexModel:RelayModel,cli?LocalCodexWindow:1000000,cli?LocalCodexOutput:393216,items.Length,good,
                items.Sum(x=>Math.Max(0,x.I("Attempts"))),items.Sum(x=>Math.Max(0L,x.I("PromptTokens"))),items.Sum(x=>Math.Max(0L,x.I("CompletionTokens"))));
        }).ToArray();
        int verified=seats.Sum(x=>x.Verified);
        bool passed=complete && distinct && verified==calls.Length && seats.All(x=>x.Calls>0 && x.Calls==x.Verified);
        return new(id,"Mixed four-seat audit. CLI status 200 is an adapter code. Local process and normalized reply only.",
            lineup,calls.Length,verified,passed,
            calls.Count(c=>c.I("EmpireIndex") is >=0 and <4 && roster[c.I("EmpireIndex")].S("ProviderName")=="XS" &&
                !CodexExpected(c) && c.I("HttpStatusCode")==200),
            local.Count(x=>LocalCodexReceipt(x)),calls.Count(c=>c.I("HttpStatusCode")==200),seats,
            mixedChecks.OrderBy(x=>x.Sequence).ToArray());
    }
}
