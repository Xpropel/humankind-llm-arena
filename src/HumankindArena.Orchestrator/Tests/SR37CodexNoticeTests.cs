using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Orchestrator.Llm;
using static HumankindArena.Orchestrator.Llm.CodexSeat;
using Fixture=HumankindArena.Orchestrator.SR37CodexExchangeNegativeTests;

namespace HumankindArena.Orchestrator;

internal static class SR37CodexNoticeTests
{
    const string Owner="thread-1",Turn="turn-2";
    static Fixture.Event Event(string method,object body)=>new("notice",JsonSerializer.SerializeToNode(new{method,@params=body})!.AsObject());
    static Fixture.Event Status(string id=Owner,string type="idle")=>Event("thread/status/changed",new{threadId=id,status=new{type}});
    static Fixture.Event Warning(string id=Owner)=>Event("warning",new{threadId=id,message="fixture"});
    static Fixture.Event Retry(object info,bool retry=true,string id=Owner,string turn=Turn)=>Event("error",new{
        threadId=id,turnId=turn,willRetry=retry,error=new{message="fixture",codexErrorInfo=info,additionalDetails=(string?)null}});
    static void Add(List<Fixture.Event> list,string tag,params Fixture.Event[] events)=>
        list.InsertRange(list.FindIndex(e=>e.Tag==tag),events);
    static bool RejectedBy(Action attempt){
        try{attempt();return false;}catch(Rejected){return true;}
    }
    static void Test(bool pass){if(!pass)throw new InvalidDataException("invalid CLI notice decision");}
    internal static void Register(Action<string,Action> run)
    {
        void Yes(string name,string sequence,Action<List<Fixture.Event>> edit)=>run("cli_notice_accept_"+name,()=>{
            var list=Fixture.Events();edit(list);var reply=Fixture.Replay(list);
            var same=Fixture.Replay(Fixture.Events());
            var call=Fixture.Matched(reply);call.CodexNotices=reply.Notices;
            Test(reply.Json==same.Json && reply.Receipt==same.Receipt && reply.Notices?.Events==sequence &&
                 reply.Notices.Matches(reply.Receipt) && reply.Receipt.Matches(call) && call.Attempts==1 && reply.Receipt.WrittenLines==4);
        });
        void No(string name,Action<List<Fixture.Event>> edit)=>run("cli_notice_reject_"+name,()=>{
            var list=Fixture.Events();edit(list);Test(RejectedBy(()=>Fixture.Replay(list)));
        });
        void Before(string name,Fixture.Event f)=>No(name,es=>Add(es,"r2",f));
        void Error(string name,Fixture.Event f)=>No(name,es=>Add(es,"q1",f));
        Yes("idle","S",es=>Add(es,"r2",Status()));
        Yes("warning","W",es=>Add(es,"r2",Warning()));
        Yes("early-multiple","WSWS",es=>Add(es,"r2",Warning(),Status(),Warning(),Status(Owner,"notLoaded")));
        Yes("empty-active","S",es=>Add(es,"r2",Event("thread/status/changed",new{threadId=Owner,status=new{type="active",activeFlags=Array.Empty<string>()}})));
        Yes("overload","O",es=>Add(es,"q1",Retry("serverOverloaded")));
        Yes("connection","H",es=>Add(es,"q1",Retry(new{httpConnectionFailed=new{httpStatusCode=503}})));
        Yes("early-and-reconnect","SWICDO",es=>{
            Add(es,"r2",Status(),Warning());
            Add(es,"q1",Retry("internalServerError"),Retry(new{responseStreamConnectionFailed=new{}}),
                Retry(new{responseStreamDisconnected=new{httpStatusCode=(int?)null}}),Retry("serverOverloaded"));
        });
        No("before-initialization",es=>Add(es,"r1",Warning()));
        No("binding-conflict",es=>Add(es,"r2",Warning(),Status("wrong")));
        Before("different-owner",Status("other"));
        Before("warning-owner",Warning("other"));
        Before("empty-owner",Warning(""));
        Before("oversized-owner",Status(new string('a',129)));
        Before("invalid-owner",Status("a/b"));
        Before("system",Status(Owner,"systemError"));
        Before("no-state",Event("thread/status/changed",new{threadId=Owner}));
        Before("turn-injected",Event("warning",new{threadId=Owner,turnId=Turn,message="x"}));
        Before("null-turn",Event("warning",new{threadId=Owner,turnId=(string?)null,message="x"}));
        Before("no-text",Event("warning",new{threadId=Owner}));
        Before("bad-type",Event("warning",new{threadId=Owner,message=12}));
        Before("empty-text",Event("warning",new{threadId=Owner,message=""}));
        Before("overlong",Event("warning",new{threadId=Owner,message=new string('x',16385)}));
        Before("active-tool",Event("thread/status/changed",new{threadId=Owner,status=new{type="active",activeFlags=new[]{"tool"}}}));
        Before("extra-field",Event("thread/status/changed",new{threadId=Owner,status=new{type="idle",item=new{}}}));
        foreach(string method in new[]{"thread/settings/updated","thread/started","configWarning","account/updated","turn/started",
            "turn/moderationMetadata","item/started","item/completed","thread/tokenUsage/updated","turn/completed","model/rerouted","error","other"})
            Before("premature-"+method.Replace('/','-'),Event(method,new{threadId=Owner}));
        No("status-flood",es=>Add(es,"r2",Enumerable.Range(0,9).Select(_=>Status()).ToArray()));
        No("warning-flood",es=>Add(es,"r2",Enumerable.Range(0,9).Select(_=>Warning()).ToArray()));
        No("retry-flood",es=>Add(es,"q1",Enumerable.Range(0,5).Select(_=>Retry("serverOverloaded")).ToArray()));
        foreach(string tag in new[]{"r1","r2","thread","r3","open","u1","u2","q2","a1","delta","a2","usage","done"})
            No("retry-order-"+tag,es=>Add(es,tag,Retry("serverOverloaded")));
        No("retry-late",es=>es.Add(Retry("serverOverloaded")));
        Error("wrong-thread",Retry("serverOverloaded",id:"other"));
        Error("wrong-turn",Retry("serverOverloaded",turn:"other"));
        Error("terminal",Retry("serverOverloaded",false));
        Error("absent-decision",Event("error",new{threadId=Owner,turnId=Turn,error=new{message="x",codexErrorInfo="serverOverloaded"}}));
        Error("policy-present",Event("error",new{threadId=Owner,turnId=Turn,willRetry=true,error=new{message="x",codexErrorInfo="serverOverloaded",misalignment=new{}}}));
        Error("no-message",Event("error",new{threadId=Owner,turnId=Turn,willRetry=true,error=new{codexErrorInfo="serverOverloaded"}}));
        Error("other-status",Retry(new{responseStreamConnectionFailed=new{httpStatusCode=400}}));
        Error("invented",Retry(new{unknownConnectionFailed=new{}}));
        Error("extra",Retry(new{httpConnectionFailed=new{httpStatusCode=502,detail="x"}}));
        foreach(string error in new[]{"rateLimitExceeded","usageLimitExceeded","modelNotFound","badRequest","sessionBudgetExceeded",
            "internalservererror","contextWindowExceeded","misalignmentPolicyViolation","inferenceHookDenied","unauthorized","invalid"})
            Error("category-"+error,Retry(error));
        void Terminal(string title,string expected,Action<List<Fixture.Event>,JsonObject> change)=>
            run("cli_notice_terminal_"+title,()=>{
                var es=Fixture.Events();var t=es.Single(e=>e.Tag=="done").Body["params"]!["turn"]!.AsObject();
                change(es,t);
                Test(TryContract(Fixture.Input,out var contract));
                var x=new Exchange(Fixture.Input,contract!);
                string category="";
                try{foreach(var e in es)x.Receive(e.Body.ToJsonString(),1);}
                catch(Rejected r){category=r.Message;}
                Test(category==expected);
                Test(RejectedBy(()=>x.Receive(es[^1].Body.ToJsonString(),1)) &&
                    RejectedBy(()=>x.Finish(0,CodexWriteReceipt.Digest("binary"),CodexWriteReceipt.Digest("writes"),4096,4)));
            });
        void Fail(List<Fixture.Event> es,JsonObject t,object code){
            es.RemoveAll(e=>e.Tag is "a1" or "delta" or "a2" or "usage");
            t["status"]="failed";t["items"]=new JsonArray();
            t["error"]=JsonSerializer.SerializeToNode(new{message="internal sample never recorded",codexErrorInfo=code,additionalDetails="private"});
        }
        foreach(var pair in new[]{
            ("serverOverloaded","CodexServerOverloaded"),("internalServerError","CodexInternalServerError"),
            ("rateLimitExceeded","CodexRateLimit"),("contextWindowExceeded","CodexWindowExceeded"),
            ("usageLimitExceeded","CodexBudgetOrUsageLimit"),("badRequest","CodexRequestInvalid"),
            ("unauthorized","CodexUnauthorized"),("modelNotFound","CodexModelUnavailable"),("other","CodexTurnFailed")})
            Terminal(pair.Item1,pair.Item2,(es,t)=>Fail(es,t,pair.Item1));
        Terminal("disconnected","CodexStreamDisconnected",(es,t)=>Fail(es,t,new{responseStreamDisconnected=new{httpStatusCode=502}}));
        Terminal("untyped","CodexTurnFailed",(es,t)=>{Fail(es,t,"rateLimitExceeded");t["error"]=null;});
        Terminal("opaque","CodexTurnFailed",(es,t)=>{Fail(es,t,"rateLimitExceeded");t["error"]!["other"]=true;});
        Terminal("policy","CodexTurnFailed",(es,t)=>{Fail(es,t,"rateLimitExceeded");t["error"]!["misalignment"]=new JsonObject();});
        Terminal("root","CodexIncompleteTurn",(es,t)=>{Fail(es,t,"rateLimitExceeded");t["rootTurnId"]="other";});
        Terminal("turn","CodexIncompleteTurn",(es,t)=>{Fail(es,t,"rateLimitExceeded");t["id"]="other";});
        Terminal("parent","CodexIncompleteTurn",(es,t)=>{Fail(es,t,"rateLimitExceeded");t["parentTurnId"]="other";});
        Terminal("interrupted","CodexTurnInterrupted",(es,t)=>t["status"]="interrupted");
        Terminal("unknown","CodexIncompleteTurn",(es,t)=>t["status"]="other");
        Terminal("error_after_completion","CodexIncompleteTurn",(es,t)=>t["error"]=new JsonObject());
        Terminal("usage","CodexMissingUsage",(es,t)=>es.RemoveAll(e=>e.Tag=="usage"));
        Terminal("open","CodexUnclosedItem",(es,t)=>es.RemoveAll(e=>e.Tag is "a2" or "usage"));
        void CountsOnly(string key,CodexUnclosedCounts expected,params string[] missing)=>
            run("cli_notice_unclosed_"+key,()=>{
                var events=Fixture.Events();
                events.RemoveAll(e=>missing.Contains(e.Tag));
                Test(TryContract(Fixture.Input,out var contract));
                var x=new Exchange(Fixture.Input,contract!);
                Rejected? failure=null;
                try {foreach(var e in events)x.Receive(e.Body.ToJsonString(),1);}
                catch(Rejected ex){failure=ex;}
                Test(failure?.Message=="CodexUnclosedItem" && failure.Unclosed==expected &&
                    JsonSerializer.SerializeToElement(expected).EnumerateObject().All(p=>p.Value.ValueKind==JsonValueKind.Number));
                Test(RejectedBy(()=>x.Finish(0,"","",0,0)));
            });
        CountsOnly("answer",new(1,1,1,1,1,0,0),"a2","usage");
        CountsOnly("reasoning_with_usage",new(1,1,1,0,1,1,1),"q2");
        CountsOnly("both",new(1,1,1,0,1,0,0),"q2","a2","usage");
        CountsOnly("no_answer",new(1,1,1,0,0,0,0),"q2","a1","a2","delta","usage");
        run("cli_notice_unclosed_does_not_resume",()=>{
            var local=new LlmEndpointProfile{Model=Model,ProviderName="codex-cli",BaseUrl="http://codex-cli.local/v1",
                ReasoningEffort="max",MaxOutputTokens=LocalOutputLimit,RequestTimeoutSeconds=1200,MaxRetries=1,
                Stream=false,ParallelToolCalls=true,RequireServedModelMatch=true};
            Test(local.IsCodexCli());
            var row=new LlmCallAuditRecord{RequestedModel=Model,ReasoningEffort="max",MaxOutputTokens=LocalOutputLimit,
                PhaseKind="Interactive",SubPhaseIndex=1,Round=2,Attempts=1,StreamRequested=false,WireMatches=false,
                PriorRetries=[],ReturnedToolDigests=[],TransportTraceVersion=1,FinalTransportStage="CodexUnclosedItem",
                ErrorMessage="CodexUnclosedItem",CodexUnclosed=new(1,1,1,0,1,1,1)};
            var status=TrialReplies.InspectPauseRecoverability(row,80,local);
            Test(!status.Recoverable && status.Stage=="CodexUnclosedItem");
            var tally=new AttemptAccounting();tally.Observe(row);
            Test(tally.FinalUncertain==1 && tally.RecoveredCalls==0);
            row.CodexUnclosed=null;
            Test(TrialReplies.InspectPauseRecoverability(row,80,local).Stage=="AmbiguousPostSend");
            row.HttpStatusCode=503;row.FinalTransportStage="HttpStatus";row.ErrorMessage="";
            Test(!TrialReplies.Recoverable(row,80,local));
        });
        Terminal("no_answer","CodexMissingAnswer",(es,t)=>es.RemoveAll(e=>e.Tag is "a1" or "delta" or "a2" or "usage"));
        static JsonObject Envelope(List<Fixture.Event> es)=>es.Single(e=>e.Tag=="done").Body["params"]!.AsObject();
        foreach(string key in new[]{"threadId","turnId","Error","ThreadId"})
            Terminal((char.IsUpper(key[0])?"alias_":"conflicting_")+key,"CodexIncompleteTurn",(es,t)=>t[key]="other");
        foreach(string key in new[]{"rootTurnId","parentTurnId","status","error"})
            Terminal("envelope_"+key,"CodexIncompleteTurn",(es,t)=>Envelope(es)[key]="other");
        Terminal("exhausted","CodexRetryExhausted",(es,t)=>Fail(es,t,new{responseTooManyFailedAttempts=new{httpStatusCode=502}}));
        Terminal("scalar","CodexTurnFailed",(es,t)=>Fail(es,t,new{responseTooManyFailedAttempts=2}));
        Terminal("extra_detail","CodexTurnFailed",(es,t)=>Fail(es,t,new{responseTooManyFailedAttempts=new{other=true}}));
        Terminal("bad_code","CodexTurnFailed",(es,t)=>Fail(es,t,new{httpConnectionFailed=new{httpStatusCode="502"}}));
        Terminal("unrecognized","CodexTurnFailed",(es,t)=>Fail(es,t,new{other=new{httpStatusCode=401}}));
        Terminal("notice_bound","CodexRateLimit",(es,t)=>Add(es,"q1",Retry("rateLimitExceeded",false)));
        foreach(string key in new[]{"threadId","turnId","willRetry"})
            Terminal("notice_unbound_"+key,"CodexUnsafeRetryNotice",(es,t)=>{
                var err=Retry("rateLimitExceeded",false);
                err.Body["params"]!.AsObject().Remove(key);
                Add(es,"q1",err);
            });
        Terminal("notice_late","CodexUnsafeRetryNotice",(es,t)=>es.Add(Retry("rateLimitExceeded",false)));
        run("cli_notice_terminal_consistent_echo",()=>{
            var es=Fixture.Events();var p=Envelope(es);var t=p["turn"]!.AsObject();
            p["turnId"]=Turn;p["rootTurnId"]=Turn;p["status"]="completed";p["error"]=null;
            t["threadId"]=Owner;t["turnId"]=Turn;t["extra"]=true;
            Test(Fixture.Replay(es).Receipt.Verified);
        });
        run("cli_notice_no_output_after_reject_or_finish",()=>{
            Test(TryContract(Fixture.Input,out var contract));var a=new Exchange(Fixture.Input,contract!);
            var b=new Exchange(Fixture.Input,contract!);
            foreach(var e in Fixture.Events()){a.Receive(e.Body.ToJsonString(),1);b.Receive(e.Body.ToJsonString(),1);}
            void Finish(Exchange e)=>e.Finish(0,CodexWriteReceipt.Digest("bin"),CodexWriteReceipt.Digest("writes"),4096,4);
            Test(RejectedBy(()=>a.Receive(Retry("serverOverloaded").Body.ToJsonString(),2)) && RejectedBy(()=>Finish(a)));
            Finish(b);Test(RejectedBy(()=>Finish(b)) && RejectedBy(()=>b.Receive(Warning().Body.ToJsonString(),2)));
        });
        run("cli_notice_bound_parent_and_counts",()=>{
            var es=Fixture.Events();Add(es,"r2",Status(),Warning());Add(es,"q1",Retry("internalServerError"));
            var r=Fixture.Replay(es);var n=r.Notices!;
            Test(n.Matches(r.Receipt) && !n.Matches(null) && n.EarlyStatus==1 && n.EarlyWarning==1 && n.RetryNotices==1);
            var call=Fixture.Matched(r);
            foreach(var altered in new[]{n with{ParentSha256=CodexWriteReceipt.Digest("x")},n with{EarlyWarning=0},n with{EarlyStatus=2},
                n with{Digest=""},n with{Schema=2},n with{RetryNotices=-1},n with{Events="WSI"},n with{Events="SIW"},n with{Events="SWZ"}}){
                call.CodexNotices=altered;
                Test(!altered.Matches(r.Receipt) && !r.Receipt.Matches(call));
            }
            Test(Fixture.Replay(Fixture.Events()).Notices==null);
        });
    }
}
