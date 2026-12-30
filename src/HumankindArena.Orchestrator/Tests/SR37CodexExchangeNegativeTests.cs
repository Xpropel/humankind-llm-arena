using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Orchestrator.Llm;
using static HumankindArena.Orchestrator.Llm.CodexSeat;

namespace HumankindArena.Orchestrator;

// No process, credentials or network. All inputs are synthetic and non-sensitive.
// The normal sequence follows the recorded protocol event shapes.
public static class SR37CodexExchangeNegativeTests
{
    const string Th="thread-1",Tu="turn-2";
    static readonly string Cwd=OperatingSystem.IsWindows()?@"C:\arena-offline-fixture":"/arena-offline-fixture";
    internal static readonly string Input=JsonSerializer.Serialize(new
    {
        model=Model,reasoning_effort="max",max_tokens=LocalOutputLimit,stream=false,
        messages=new[]{new{role="user",content="fixture"}},
        tools=new[]{new{type="function",function=new{name="fixture_inspection",parameters=new{type="object"}}}},
        parallel_tool_calls=true,tool_choice="auto"
    });
    static readonly string Answer=JsonSerializer.Serialize(new
    {
        assistant_message="",tool_calls=new[]{new{name="fixture_inspection",arguments_json="{}"}}
    });
    internal sealed record Event(string Tag,JsonObject Body);
    static JsonObject Obj(object data)=>JsonSerializer.SerializeToNode(data)!.AsObject();
    static Event Result(int n,object data)=>new("r"+n,Obj(new{id=n,result=data}));
    static Event Notify(string tag,string method,object data)=>new(tag,Obj(new{method,@params=data}));
    static Event Item(string label,string method,object item)=>Notify(label,method,new{threadId=Th,turnId=Tu,item});
    static object Thread()=>new{id=Th,ephemeral=true,model=Model,modelProvider="openai",reasoningEffort="max",environments=Array.Empty<object>(),turns=Array.Empty<object>(),cwd=Cwd};
    static object Turn(string status)=>new{id=Tu,rootTurnId=Tu,status,
        items=status=="completed"?new object[]{new{type="agentMessage",id="a1",phase="final_answer",text=Answer,
            questions=Array.Empty<object>()}}:Array.Empty<object>()};
    static object Counters()=>new{inputTokens=20,outputTokens=4,reasoningOutputTokens=2,cachedInputTokens=3,totalTokens=24};
    static object User()=>new{type="userMessage",id="u1",content=new[]{new{type="text",text=Input}}};
    internal static List<Event> Events()=>[
        Result(1,new{userAgent="fixture"}),
        Result(2,new{thread=Thread(),model=Model,modelProvider="openai",reasoningEffort="max",cwd=Cwd,
            approvalPolicy="never",sandbox=new{type="readOnly",networkAccess=false},isolatedDynamicTools=true,instructionSources=Array.Empty<string>()}),
        Notify("thread","thread/started",new{thread=Thread()}),
        Notify("settings","thread/settings/updated",new{threadId=Th,threadSettings=new{model=Model,modelProvider="openai",
            effort="max",approvalPolicy="never",sandboxPolicy=new{type="readOnly",networkAccess=false},cwd=Cwd,environments=Array.Empty<object>()}}),
        Result(3,new{turn=Turn("inProgress")}),
        Notify("open","turn/started",new{threadId=Th,turn=Turn("inProgress")}),
        Item("u1","item/started",User()),Item("u2","item/completed",User()),
        Item("q1","item/started",new{type="reasoning",id="q1"}),Item("q2","item/completed",new{type="reasoning",id="q1"}),
        Item("a1","item/started",new{type="agentMessage",id="a1",phase="final_answer",text=""}),
        Notify("delta","item/agentMessage/delta",new{threadId=Th,turnId=Tu,itemId="a1",delta=Answer}),
        Item("a2","item/completed",new{type="agentMessage",id="a1",phase="final_answer",text=Answer,questions=Array.Empty<object>()}),
        Notify("usage","thread/tokenUsage/updated",new{threadId=Th,turnId=Tu,tokenUsage=new{modelContextWindow=EffectiveWindow,last=Counters(),total=Counters()}}),
        Notify("done","turn/completed",new{threadId=Th,turn=Turn("completed")})];
    static JsonObject Root(List<Event> events,string tag)=>events.Single(e=>e.Tag==tag).Body;
    static JsonObject Param(List<Event> events,string tag)=>Root(events,tag)["params"]!.AsObject();
    static JsonObject Res(List<Event> events,int n)=>Root(events,"r"+n)["result"]!.AsObject();
    static void MoveBefore(List<Event> events,string tag,string other)
    {
        var ev=events.Single(e=>e.Tag==tag);events.Remove(ev);events.Insert(events.FindIndex(e=>e.Tag==other),ev);
    }
    static void Duplicate(List<Event> events,string tag)
    {
        var ev=events.Single(e=>e.Tag==tag);
        events.Insert(events.IndexOf(ev)+1,new(tag+"_again",ev.Body.DeepClone().AsObject()));
    }
    internal static Reply Replay(List<Event> events,int exit=0,long sent=4096,int lines=4)
    {
        if(!TryContract(Input,out var contract))throw new InvalidOperationException("Fixture contract.");
        var ex=new Exchange(Input,contract!,Cwd);
        int step=0;
        foreach(var ev in events) ex.Receive(ev.Body.ToJsonString(),++step);
        return ex.Finish(exit,CodexWriteReceipt.Digest("binary"),CodexWriteReceipt.Digest("writes"),sent,lines);
    }
    internal static LlmStreamCallResult Matched(Reply reply)=>new()
    {
        RequestedModel=Model,ServedModel=Model,ReasoningEffort="max",MaxOutputTokens=LocalOutputLimit,
        HttpStatusCode=200,Attempts=1,UsageReported=true,ReasoningUsageReported=true,CacheUsageReported=true,
        Succeeded=true,PromptTokens=20,CompletionTokens=4,CachedTokens=reply.Receipt.CachedTokens,ReasoningTokens=2,TotalTokens=24,
        RawResponseJson=reply.Json,RequestPayloadJson=Input,WireMatches=true,StreamRequested=false,SseChunkCount=0,
        RequestId="codex_"+reply.Receipt.TurnSha256,PromptUsageReported=true,CompletionUsageReported=true,TotalUsageReported=true
    };
    static void Assert(bool ok)
    {
        if(!ok)throw new InvalidOperationException("Expected protocol validation.");
    }
    private static bool Fails(Action read)
    {
        try {read();}
        catch(Rejected){return true;}
        catch(JsonException){return true;}
        return false;
    }
    // F: settings after the third RPC result. G: settings before it.
    // Packet text is generated here. Only event order and field shapes are retained.
    static void Observed(List<Event> es,bool lateSettings)
    {
        if(lateSettings) MoveBefore(es,"settings","open");
        void Before(string tag, params Event[] rows)=>es.InsertRange(es.FindIndex(e=>e.Tag==tag),rows);
        Before("r2",Notify("cfg","configWarning",new{}),Notify("control","remoteControl/status/changed",new{}));
        Before(lateSettings?"r3":"settings",Notify("notice","warning",new{threadId=Th}));
        Before("open",Notify("status","thread/status/changed",new{threadId=Th}));
        Before("u1",Notify("account","account/updated",new{}));
        Before("a2",Notify("moderation","turn/moderationMetadata",new{threadId=Th,turnId=Tu}));
        Before("done",Notify("limits","account/rateLimits/updated",new{}),Notify("closed","thread/status/changed",new{threadId=Th}));
        for(int k=0;k<20;k++)
            Before("delta",Notify("chunk"+k,"item/agentMessage/delta",new{threadId=Th,turnId=Tu,itemId="a1",
                delta=Answer[(k*Answer.Length/20)..((k+1)*Answer.Length/20)]}));
        es.RemoveAll(e=>e.Tag=="delta");
    }
    static void ReceiptCases(Action<string,Action> run)
    {
        var reply=Replay(Events());
        var original=reply.Receipt;
        string other=CodexWriteReceipt.Digest("other");
        var changes=new (string Key,CodexWriteReceipt Receipt)[]
        {
            ("version",original with{Schema=2}),("provider",original with{Provider="other"}),
            ("model",original with{Model="other"}),("effort",original with{Effort="other"}),
            ("exit",original with{ExitCode=1}),("scope",original with{Isolated=false}),
            ("persist",original with{Ephemeral=false}),("write",original with{ReadOnly=false}),
            ("approval",original with{NoApprovalRequests=false}),("window",original with{ModelContextWindow=Window}),
            ("cap",original with{OutputLimit=1}),("input",original with{InputTokens=21}),
            ("output",original with{OutputTokens=5}),("reasoning",original with{ReasoningTokens=0}),
            ("cache",original with{CachedTokens=0}),("total",original with{TotalTokens=25}),
            ("payload",original with{PayloadSha256=other}),("schema",original with{SchemaSha256=other}),
            ("echo",original with{InputEchoSha256=other}),("thread",original with{ThreadSha256=other}),
            ("turn",original with{TurnSha256=other}),("cli",original with{CliSha256=other}),
            ("writes",original with{WritesSha256=other}),("bytes",original with{WrittenBytes=original.WrittenBytes+1}),
            ("lines",original with{WrittenLines=5}),("answer",original with{AnswerSha256=other}),
            ("reply",original with{ReplySha256=other}),("answers",original with{AgentAnswers=2}),
            ("usage",original with{UsageReports=2}),("rerouted",original with{Reroutes=1}),
            ("thread_bound",original with{ThreadBound=false}),("turn_bound",original with{TurnBound=false}),
            ("completed",original with{Completed=false}),("closed",original with{Closed=false}),
            ("unsealed",original with{EvidenceSha256=""}),("seal",original with{EvidenceSha256=other}),
            ("payload_and_echo",original with{PayloadSha256=other,InputEchoSha256=other})
        };
        foreach(var (k,r) in changes)
            run("negative_receipt_"+k,()=>Assert(!r.Verified && !r.Matches(Matched(reply))));
        run("positive_receipt_roundtrip",()=>
        {
            var copy=JsonSerializer.Deserialize<CodexWriteReceipt>(JsonSerializer.Serialize(original));
            Assert(copy!=null && copy.Verified && copy.Matches(Matched(reply)) && copy.Seal()==original);
        });
        foreach(var (field,edit) in new (string,Action<LlmStreamCallResult>)[]{
            ("failed",r=>r.Succeeded=false),("response_model",r=>r.ServedModel="other"),("effort",r=>r.ReasoningEffort="high"),
            ("cap",r=>r.MaxOutputTokens--),("status",r=>r.HttpStatusCode=500),("retry",r=>r.Attempts=2),
            ("usage",r=>r.UsageReported=false),("thinking_missing",r=>r.ReasoningUsageReported=false),
            ("cache_missing",r=>r.CacheUsageReported=false),("input",r=>r.PromptTokens++),("output",r=>r.CompletionTokens--),
            ("reasoning",r=>r.ReasoningTokens--),("cache",r=>r.CachedTokens--),("total",r=>r.TotalTokens++),
            ("request",r=>r.RequestPayloadJson+=" "),("response",r=>r.RawResponseJson+=" ")})
        {
            run("negative_call_"+field,()=>{var call=Matched(reply);edit(call);Assert(!original.Matches(call));});
        }
    }
    public static void Register(Action<string,Action> run)
    {
        void Good(string tag, Action<List<Event>> mutate)=>run("positive_"+tag,()=>
        {
            var es=Events();mutate(es);var reply=Replay(es);Assert(reply.Receipt.Verified && reply.Receipt.Matches(Matched(reply)));
        });
        void Bad(string tag,Action<List<Event>> mutate)=>run("negative_"+tag,()=>
        {
            var es=Events();mutate(es);Assert(Fails(()=>Replay(es)));
        });
        Good("observed_F",es=>Observed(es,true));
        Good("observed_G",es=>Observed(es,false));
        Good("turn_announcement_first",es=>MoveBefore(es,"open","r3"));
        Bad("result_folder",es=>Res(es,2)["cwd"]=Cwd+"-other");
        Bad("result_folder_absent",es=>Res(es,2).Remove("cwd"));
        Bad("thread_location",es=>Res(es,2)["thread"]!["path"]="unexpected");
        Bad("thread_active_environment",es=>Res(es,2)["thread"]!["environments"]=new JsonArray("fixture"));
        Bad("thread_not_ephemeral",es=>Res(es,2)["thread"]!["ephemeral"]=false);
        Bad("thread_fork",es=>Res(es,2)["thread"]!["forkedFromId"]="prior");
        Bad("settings_approval",es=>Param(es,"settings")["threadSettings"]!["approvalPolicy"]="on-request");
        Bad("weak_isolation",es=>Res(es,2)["sandbox"]!.AsObject().Remove("networkAccess"));
        Bad("input_overlay",es=>Param(es,"u1")["item"]!["content"]![0]!["text_elements"]=new JsonArray("fixture"));
        Bad("input_overlay_final",es=>Param(es,"u2")["item"]!["content"]![0]!["textElements"]=new JsonArray("fixture"));
        Bad("initial_text",es=>Param(es,"a1")["item"]!["text"]="unexpected");
        Bad("terminal_empty",es=>Param(es,"done")["turn"]!["items"]=new JsonArray());
        Bad("terminal_parent",es=>Param(es,"done")["turn"]!["parentTurnId"]="prior");
        Bad("terminal_root",es=>Param(es,"done")["turn"]!["rootTurnId"]="other");
        Bad("root_changed_start",es=>Param(es,"open")["turn"]!["rootTurnId"]="other");
        Bad("root_changed_result",es=>Res(es,3)["turn"]!["rootTurnId"]="other");
        Bad("double_terminal",es=>Param(es,"done")["turn"]!["items"]!.AsArray().Add(Obj(new{type="reasoning",id="extra"})));
        foreach(var key in new[]{"id","type","phase","text"})
            Bad("terminal_"+key,es=>Param(es,"done")["turn"]!["items"]![0]![key]="mismatch");
        Bad("terminal_memory",es=>Param(es,"done")["turn"]!["items"]![0]!["memoryCitation"]=new JsonObject());
        Bad("terminal_questions",es=>Param(es,"done")["turn"]!["items"]![0]!["questions"]=new JsonArray("extra"));
        Bad("cached_as_string",es=>{foreach(string k in new[]{"total","last"})Param(es,"usage")["tokenUsage"]![k]!["cachedInputTokens"]="3";});
        Bad("reasoning_exceeds_output",es=>{foreach(string k in new[]{"total","last"})Param(es,"usage")["tokenUsage"]![k]!["reasoningOutputTokens"]=5;});
        ReceiptCases(run);
        Good("canonical",_=>{});
        Good("no_delta",es=>es.RemoveAll(e=>e.Tag=="delta"));
        Good("no_reasoning_items",es=>es.RemoveAll(e=>e.Tag is "q1" or "q2"));
        Good("cached_zero",es=>{foreach(string k in new[]{"total","last"})Param(es,"usage")["tokenUsage"]![k]!["cachedInputTokens"]=0;});
        Good("cached_full",es=>{foreach(string k in new[]{"total","last"})Param(es,"usage")["tokenUsage"]![k]!["cachedInputTokens"]=20;});
        for(int n=0;n<Events().Count;n++)
        {
            int length=n;
            Bad("cut_"+n,es=>es.RemoveRange(length,es.Count-length));
        }
        foreach(string tag in new[]{"r1","r2","r3","thread","settings","u1","u2","a1","a2","open","usage","done"})
            Bad("missing_"+tag,es=>es.RemoveAll(e=>e.Tag==tag));
        foreach(string tag in new[]{"r1","r2","r3","thread","open","u1","u2","a1","a2","usage","done"})
            Bad("duplicate_"+tag,es=>Duplicate(es,tag));
        foreach(string tag in new[]{"open","settings","u1","u2","a1","a2","usage","delta","done"})
            Bad("thread_"+tag,es=>Param(es,tag)["threadId"]="other");
        foreach(string tag in new[]{"u1","u2","a1","a2","delta","usage"})
            Bad("turn_"+tag,es=>Param(es,tag)["turnId"]="other");
        Bad("rerouted",es=>es.Insert(7,Notify("bad","model/rerouted",new{threadId=Th,turnId=Tu})));
        Bad("post_close_rerouted",es=>es.Add(Notify("bad","model/rerouted",new{threadId=Th,turnId=Tu})));
        Bad("rpc_tool_request",es=>es.Insert(7,Notify("bad","item/tool/call",new{threadId=Th,turnId=Tu})));
        Bad("shell_step",es=>es.Insert(7,Item("bad","item/started",new{type="commandExecution",id="cmd"})));
        Bad("endpoint_model",es=>Res(es,2)["model"]="other");
        Bad("provider",es=>Res(es,2)["modelProvider"]="other");
        Bad("thread_model",es=>Res(es,2)["thread"]!["model"]="other");
        Bad("thread_effort",es=>Param(es,"thread")["thread"]!["reasoningEffort"]="low");
        Bad("settings_model",es=>Param(es,"settings")["threadSettings"]!["model"]="other");
        Bad("settings_policy",es=>Param(es,"settings")["threadSettings"]!["approvalPolicy"]="ask");
        Bad("settings_sandbox",es=>Param(es,"settings")["threadSettings"]!["sandboxPolicy"]!["type"]="fullAccess");
        Bad("parent_thread",es=>Param(es,"thread")["thread"]!["parentThreadId"]="prior");
        Bad("resumed_thread",es=>Res(es,2)["thread"]!["turns"]=new JsonArray("prior"));
        Bad("instruction_sources",es=>Res(es,2)["instructionSources"]=new JsonArray("unexpected"));
        Bad("dynamic_tools",es=>Res(es,2)["isolatedDynamicTools"]=false);
        Bad("wrong_echo",es=>Param(es,"u2")["item"]!["content"]![0]!["text"]="x");
        Bad("wrong_phase",es=>Param(es,"a2")["item"]!["phase"]="commentary");
        Bad("with_memory",es=>Param(es,"a2")["item"]!["memoryCitation"]=new JsonObject());
        Bad("with_questions",es=>Param(es,"a2")["item"]!["questions"]=new JsonArray("fixture"));
        Bad("wrong_completed_id",es=>Param(es,"done")["turn"]!["id"]="other");
        Bad("turn_cancelled",es=>Param(es,"done")["turn"]!["status"]="interrupted");
        Bad("turn_error",es=>Param(es,"done")["turn"]!["error"]=new JsonObject());
        Bad("usage_wrong_last",es=>Param(es,"usage")["tokenUsage"]!["last"]!["inputTokens"]=3);
        Bad("wrong_context",es=>Param(es,"usage")["tokenUsage"]!["modelContextWindow"]=Window);
        foreach(string key in new[]{"cachedInputTokens","reasoningOutputTokens","totalTokens","inputTokens","outputTokens"})
            Bad("missing_usage_"+key,es=>{
                foreach(string k in new[]{"total","last"})Param(es,"usage")["tokenUsage"]![k]!.AsObject().Remove(key);
            });
        Bad("cache_out_of_range",es=>{foreach(string k in new[]{"total","last"})Param(es,"usage")["tokenUsage"]![k]!["cachedInputTokens"]=21;});
        Bad("cache_negative",es=>{foreach(string k in new[]{"total","last"})Param(es,"usage")["tokenUsage"]![k]!["cachedInputTokens"]=-1;});
        Bad("wrong_total",es=>{foreach(string k in new[]{"total","last"})Param(es,"usage")["tokenUsage"]![k]!["totalTokens"]=25;});
        Bad("truncated_answer",es=>Param(es,"a2")["item"]!["text"]=Answer[..^1]);
        Bad("unknown_action",es=>Param(es,"a2")["item"]!["text"]=Answer.Replace("fixture_inspection","unoffered"));
        run("negative_wrong_exit",()=>Assert(Fails(()=>Replay(Events(),exit:1))));
        run("negative_unsent",()=>Assert(Fails(()=>Replay(Events(),sent:0))));
        run("negative_missing_line",()=>Assert(Fails(()=>Replay(Events(),lines:3))));

        // Mutations that should never be accepted on a new private thread.
        Bad("pre_initial_thread",es=>MoveBefore(es,"thread","r1"));
        Bad("late_settings",es=>MoveBefore(es,"settings","done"));
        Bad("early_usage",es=>MoveBefore(es,"usage","u1"));
        Bad("attached_result",es=>Res(es,2)["thread"]!["attachedToThreadId"]="prior");
        Bad("attached_notice",es=>Param(es,"thread")["thread"]!["attachedToThreadId"]="prior");
        Bad("thread_cwd_conflict",es=>Param(es,"thread")["thread"]!["cwd"]=@"C:\other");
        Bad("settings_cwd_conflict",es=>Param(es,"settings")["threadSettings"]!["cwd"]=@"C:\other");
        Bad("turn_open_error",es=>Param(es,"open")["turn"]!["error"]=new JsonObject());
        Bad("turn_with_command",es=>Param(es,"done")["turn"]!["items"]=new JsonArray(Obj(new{type="commandExecution",id="cmd"})));
        Bad("turn_start_with_history",es=>Res(es,3)["turn"]!["items"]=new JsonArray(Obj(new{type="agentMessage",id="prior"})));
        Bad("wrong_first_echo",es=>Param(es,"u1")["item"]!["content"]![0]!["text"]="x");
        Bad("cross_kind_id_reuse",es=>{foreach(string k in new[]{"q1","q2"})Param(es,k)["item"]!["id"]="u1";});
        Bad("wrong_started_phase",es=>Param(es,"a1")["item"]!["phase"]="commentary");
        Bad("unverified_sandbox",es=>Res(es,2)["sandbox"]!["networkAccess"]=true);
        Bad("unverified_settings_sandbox",es=>Param(es,"settings")["threadSettings"]!["sandboxPolicy"]!["networkAccess"]=true);
        run("negative_impossibly_small_write",()=>
        {
            try {var r=Replay(Events(),sent:1);Assert(!r.Receipt.Matches(Matched(r)));}
            catch(Rejected){ }
        });
        run("negative_changed_turn_digest",()=>
        {
            var reply=Replay(Events());
            var changed=reply.Receipt with {TurnSha256=CodexWriteReceipt.Digest("other-turn")};
            Assert(!changed.Matches(Matched(reply)));
        });
        run("negative_changed_request_model",()=>
        {
            var reply=Replay(Events());var r=Matched(reply);r.RequestedModel="other";
            Assert(!reply.Receipt.Matches(r));
        });
        run("negative_changed_request_id",()=>
        {
            var reply=Replay(Events());var r=Matched(reply);r.RequestId="other";
            Assert(!reply.Receipt.Matches(r));
        });
        run("negative_changed_payload",()=>
        {
            var reply=Replay(Events());var r=Matched(reply);r.RequestPayloadJson+=" ";
            Assert(!reply.Receipt.Matches(r));
        });
        run("negative_changed_response",()=>
        {
            var reply=Replay(Events());var r=Matched(reply);r.RawResponseJson+=" ";
            Assert(!reply.Receipt.Matches(r));
        });
    }
}
