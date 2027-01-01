using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    private const string RequiredXsEndpoint="https://relay.example.invalid/v1";
    const string RelayModel="deepseek-v4.1-flash-1214";
    sealed record Envelope(int Sequence,int Seat,int Turn,int Round,bool Identity,bool Request,bool Limits,bool Counters,int Input,int Completion);
    readonly List<Envelope> envelopes=new();

    // Measure the actual serialized prompt. A static config budget can be
    // different from the per-request allowance when the schema gets larger.
    static bool MeasuredAllowance(J cfg,J c,J request)
    {
        var budget=c.P("BudgetCheck");
        var policy=cfg.P("ContextBudget");
        int limit=budget.I("InputLimit"),reserve=budget.I("OutputReserve");
        bool codex=CodexExpected(c);
        int shared=policy.I("ContextWindowTokens"),window=codex?Math.Min(shared,LocalCodexWindow):shared;
        if(codex && (shared!=1000000 || budget.S("Mode")!="EqualBudgetResearch"))return false;
        if(!budget.B("Enforced") || limit<=0 || reserve<=0 || window<=0 ||
           c.I("EffectiveInputBudgetTokens")!=limit || c.I("EffectiveInputTokenCap")!=limit ||
           c.I("EffectiveOutputReserveTokens")!=reserve || budget.I("ContextWindow")!=window ||
           c.I("ConfiguredContextWindowTokens")!=window || c.S("BudgetMode")!=budget.S("Mode"))return false;
        if(budget.S("Mode")!="EqualBudgetResearch")return !policy.B("EqualBudgetResearchMode") && (long)limit+reserve<=window;
        var instructions=request.List("messages").Where(msg=>msg.S("role")=="system").ToArray();
        var tools=request.P("tools");
        if(instructions.Length!=1 || instructions[0].P("content").ValueKind!=JsonValueKind.String ||
           tools.ValueKind!=JsonValueKind.Array || !policy.B("EqualBudgetResearchMode") ||
           !policy.B("EnableHighCapacityPromptBudget") || policy.B("HighContextFullDetailMode"))return false;
        string text=instructions[0].S("content");
        int cjk=text.Count(ch=>ch>=0x4e00 && ch<=0x9fff);
        int size=tools.GetArrayLength()>0?tools.GetRawText().Length:0;
        long measured=(cjk*21L+(text.Length-cjk)*10L+29)/30+(size*2L+4)/5;
        if(text.Length!=c.I("SystemChars") || size!=c.I("ToolSchemaChars") || measured!=c.I("EstimatedSystemAndToolTokens"))return false;
        int common=policy.I("OutputReserveTokens");
        for(int e=0;e<4;e++){
            var profile=cfg.P("EmpireModelOverrides").P(e.ToString());
            if(!profile.Known())profile=cfg.P("DefaultModelProfile");
            if(profile.I("MaxOutputTokens")<=0)return false;
            common=Math.Max(common,profile.I("MaxOutputTokens"));
        }
        var ratio=policy.P("TargetContextUtilizationRatio").D();
        int minSchema=policy.I("SystemAndToolSchemaReserveTokens");
        if(reserve!=(codex?LocalCodexOutput:common) || minSchema<0 || ratio==null || c.P("ConfiguredTargetUtilizationRatio").D()!=ratio)return false;
        long Allowance(int capacity,int reserved)=>Math.Min((long)Math.Floor((double)Math.Clamp(ratio.Value,0.1m,0.9m)*capacity),
            capacity-reserved-Math.Max(measured,minSchema));
        long allowance=Allowance(shared,common);
        if(policy.P("EqualInputBudgetTokensCap").Known())allowance=Math.Min(allowance,policy.I("EqualInputBudgetTokensCap"));
        return allowance>0 && limit==allowance && (!codex || common==393216 && allowance<=Allowance(window,reserve));
    }

    static Envelope XsMax(J cfg,J profile,J c,J request,J raw)
    {
        bool match=profile.S("ProviderName")=="XS" && profile.S("BaseUrl")==RequiredXsEndpoint &&
            !c.P("AgyWrite").Known() && profile.B("RequireServedModelMatch") && profile.S("Model")==RelayModel &&
            request.S("model")==RelayModel && raw.S("model")==RelayModel && c.S("RequestedModel")==RelayModel &&
            c.S("ServedModel")==RelayModel && Valid(c);
        bool full=profile.S("ReasoningEffort")=="max" && c.S("ReasoningEffort")=="max" && request.S("reasoning_effort")=="max" &&
            request.P("thinking").S("type")=="enabled" && request.B("parallel_tool_calls") && profile.B("ParallelToolCalls") &&
            c.B("ParallelToolCallsWireSent") && request.P("stream").ValueKind==JsonValueKind.False &&
            profile.P("Stream").ValueKind==JsonValueKind.False && request.P("tools").ValueKind==JsonValueKind.Array &&
            request.P("tools").GetArrayLength()>0;
        const int maximum=393216;
        var input=c.I("PromptTokens");var completion=c.I("CompletionTokens");
        var b=c.P("BudgetCheck");
        bool limits=!b.P("CodexInputCharacters").Known() && !b.P("CodexInputBytes").Known() && profile.I("MaxOutputTokens")==maximum && c.I("MaxOutputTokens")==maximum && request.I("max_tokens")==maximum &&
            b.I("OutputReserve")==maximum && b.I("ContextWindow")==1000000 && b.I("ActualInput")==input && input>0 &&
            input<=b.I("InputLimit") && (long)input+maximum<=1000000 && !b.P("PostflightViolation").Known() &&
            !b.P("PreflightViolation").Known() && MeasuredAllowance(cfg,c,request);
        var usage=raw.P("usage");
        bool count=c.B("UsageReported") && c.P("OutputCapExceeded").ValueKind==JsonValueKind.False && completion>0 &&
            completion<=maximum && usage.I("prompt_tokens")==input && usage.I("completion_tokens")==completion &&
            usage.I("total_tokens")==c.I("TotalTokens") && input+(long)completion==c.I("TotalTokens") &&
            c.S("FinishReason")!="length" && c.S("FinishReason")!="content_filter" && RawReply(c,raw);
        return new(c.I("CallSequence"),c.I("EmpireIndex"),c.I("Turn"),c.I("Round"),match,full,limits,count,input,completion);
    }

    object RelayProof()
    {
        bool Good(Envelope a)=>a.Identity && a.Request && a.Limits && a.Counters;
        var all=envelopes.ToArray();
        var seats=Enumerable.Range(0,4).Select(seat=>{
            var e=all.Where(x=>x.Seat==seat).ToArray();
            return new {Seat=seat,Calls=calls.Count(x=>x.I("EmpireIndex")==seat),Responses=e.Length,
                Identity=e.Count(x=>x.Identity),Request=e.Count(x=>x.Request),Limits=e.Count(x=>x.Limits),
                Counters=e.Count(x=>x.Counters),Passed=e.Count(Good),LargestInput=e.Select(x=>x.Input).DefaultIfEmpty().Max(),
                LargestOutput=e.Select(x=>x.Completion).DefaultIfEmpty().Max()};
        }).ToArray();
        return new {Run=id,Scope="XS relay DeepSeek four seats, submitted request and returned model only. Provider internals are unobserved.",
            Calls=calls.Length,Verified=all.Count(Good),AllSeats=seats.All(x=>x.Calls>0 && x.Passed==x.Calls) &&
                calls.Length==all.Length && all.All(Good),Seats=seats,Unverified=all.Where(x=>!Good(x)).Select(x=>x.Sequence).ToArray()};
    }
}
