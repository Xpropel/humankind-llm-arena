using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
namespace HumankindArena.Orchestrator;

// A deterministic deadline for the transport tests. Trigger cancellation of
// the same token the request uses rather than relying on an exception name.
internal sealed class TestProviderDeadline
{
    CancellationTokenSource? current;
    public TimeSpan Interval {get;private set;}
    public CancellationTokenSource Start(TimeSpan interval)
    {
        Interval=interval;
        return current=new CancellationTokenSource();
    }
    public TaskCanceledException Expire(string message)
    {
        var c=current??throw new InvalidOperationException("No active test deadline.");
        c.Cancel();
        return new TaskCanceledException(message,null,c.Token);
    }
}

public static partial class ArchitectureUnitTests
{
    private sealed class InterruptedBody(Func<Exception> problem) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream,TransportContext? context)=>Task.FromException(problem());
        protected override bool TryComputeLength(out long length){length=-1;return false;}
    }

    private static void RunProviderAttemptTests(Action<string,Action> run)
    {
        const string sample="""{"id":"ok","model":"qwen4-max","choices":[{"index":0,"message":{"role":"assistant","content":"ok"},"finish_reason":"stop"}],"usage":{"prompt_tokens":7,"completion_tokens":3,"total_tokens":10}}""";
        static HttpResponseMessage Reply(int code=200)=>new((HttpStatusCode)code){Content=new StringContent(code==200?sample:"do-not-record-this")};
        var profile=new LlmEndpointProfile{Model="qwen4-max",ReasoningEffort="xhigh",MaxOutputTokens=262144,MaxRetries=2,
            Stream=false,ProviderName="offline",BaseUrl="https://fixture.invalid/v1",RequestTimeoutSeconds=60};
        LlmStreamCallResult Send(ProviderFixture h,TestProviderDeadline clock,CancellationToken token=default)
        {
            using var client=new OpenAiStreamingClient(h,(_,_)=>Task.CompletedTask,clock.Start);
            return client.CompleteAsync(profile,[new(){Role="user",Content="ping"}],token).GetAwaiter().GetResult();
        }
        LlmCallAuditRecord Receipt(LlmStreamCallResult r)
        {
            var h=r.PriorRetries.Select(x=>x with {AttemptMs=x.Reason==RetryReason.TimeoutBeforeHeaders?60000:30}).ToArray();
            return new(){
                PhaseKind="Interactive",Round=3,SubPhaseIndex=1,Turn=1,Attempts=r.Attempts,TransportTraceVersion=1,PriorRetries=h,
                PriorConnectionFailures=new(r.PriorConnectionFailures),PriorHttpStatuses=r.PriorHttpStatuses.ToArray(),
                RetryNotBeforeUtc=r.RetryNotBeforeUtc,TotalElapsedMs=h.Sum(x=>x.AttemptMs+x.PlannedDelayMs)+
                    (r.FinalTransportStage=="RequestTimeout"?60000:27),
                StreamRequested=r.StreamRequested,RequestedModel=r.RequestedModel,ReasoningEffort=r.ReasoningEffort,
                MaxOutputTokens=r.MaxOutputTokens,HttpStatusCode=r.HttpStatusCode,ErrorMessage=r.ErrorMessage,
                FinalTransportStage=r.FinalTransportStage,Succeeded=r.Succeeded,UsageReported=r.UsageReported,
                PromptUsageReported=r.HasPrompt,CompletionUsageReported=r.HasCompletion,
                PromptTokens=r.PromptTokens,CompletionTokens=r.CompletionTokens,FinishReason=r.FinishReason};
        }
        bool Safe(LlmCallAuditRecord row)=>TrialReplies.Recoverable(row,55,profile);
        static LlmCallAuditRecord Roundtrip(LlmCallAuditRecord row)=>JsonSerializer.Deserialize<LlmCallAuditRecord>(JsonSerializer.Serialize(row))!;
        static HttpResponseMessage Dns()=>throw new HttpRequestException(HttpRequestError.NameResolutionError);
        static HttpResponseMessage Reset()=>throw new IOException("transport-message-omitted");

        run("SR37 elapsed-time gate for long uncertain transport retries",()=>{
            static RelayRetryHold? Gate(int code,RetryReason reason,TimeSpan age,bool xs=true,int timeout=1200)=>
                RetryLog.SelectHold(xs,1,code,timeout,reason,age);
            TimeSpan t=TimeSpan.FromSeconds(600), tick=TimeSpan.FromTicks(1);
            foreach(int code in new[]{408,499,500,502,503,504})
            {
                Assert(Gate(code,RetryReason.HttpStatus,t-tick)==null &&
                    Gate(code,RetryReason.HttpStatus,t,false)==null &&
                    Gate(code,RetryReason.HttpStatus,t) is {Cause:RetryReason.HttpStatus} r &&
                    r.Note.Contains("[XS_LONG_GATEWAY]",StringComparison.Ordinal),
                    "Strict HTTP retry boundary shifted.");
            }
            foreach(int code in new[]{0,400,409,422,429,501,599})
                Assert(Gate(code,RetryReason.HttpStatus,t)==null,"Unexpected retry-class override.");
            foreach(var reason in new[]{RetryReason.TimeoutBeforeHeaders,RetryReason.ResetAfterSend})
            {
                Assert(Gate(0,reason,t-tick)==null && Gate(0,reason,t,false)==null &&
                    Gate(200,reason,t)==null && Gate(502,reason,t)==null &&
                    Gate(0,reason,t) is {Status:0} r && r.Cause==reason &&
                    r.Note.Contains("[XS_LONG_TRANSPORT]",StringComparison.Ordinal) &&
                    Gate(0,reason,TimeSpan.FromMilliseconds(60500),true,121)!=null &&
                    Gate(0,reason,TimeSpan.FromMilliseconds(60500)-tick,true,121)==null,
                    "A short, non-relay, or already answered call entered the no-headers gate.");
            }
            foreach(var reason in new[]{RetryReason.PreConnect,RetryReason.ParallelParameterRejected})
                Assert(Gate(0,reason,t)==null,"A different retry path was captured.");
        });
        run("SR37 ambiguous relay holds and final 409 remain ineligible",()=>{
            var halted=new LlmCallAuditRecord
            {
                PhaseKind="Interactive",Round=3,SubPhaseIndex=1,Turn=1,Attempts=1,TransportTraceVersion=1,
                StreamRequested=false,RequestedModel=profile.Model,ReasoningEffort=profile.ReasoningEffort,
                MaxOutputTokens=profile.MaxOutputTokens,TotalElapsedMs=60000,PriorRetries=[],
                FinalTransportStage="AmbiguousPostSend"
            };
            foreach(var reason in new[]{RetryReason.TimeoutBeforeHeaders,RetryReason.ResetAfterSend})
            {
                var hold=RetryLog.SelectHold(true,1,0,60,reason,TimeSpan.FromSeconds(60))!;
                halted.ErrorMessage=hold.Note;
                if(reason==RetryReason.ResetAfterSend)halted.PriorConnectionFailures[1]="PostSendTransportReset";
                var stats=new AttemptAccounting();stats.Observe(Roundtrip(halted));
                Assert(!Safe(Roundtrip(halted)) && stats is {Attempts:1,FinalUncertain:1,MissingHistory:0,RetriedCalls:0},
                    "An ambiguous hold was made recoverable, retried, or accounted as unused.");
                var detail=ArenaMatchRunner.FormatProviderPauseDetail(new EmpireTurnSessionResult{
                    ProviderFailed=true,ProviderFailureHttpStatus=0,ProviderFailureAttempts=1,
                    ProviderFailureStage="AmbiguousPostSend",RetryHold=hold});
                Assert(detail.Contains(hold.Note,StringComparison.Ordinal) &&
                    !detail.Contains("--resume-trial",StringComparison.Ordinal),
                    "A no-status pause offered an unsupported resume path.");
            }
            halted.PriorConnectionFailures.Clear();halted.HttpStatusCode=409;
            halted.FinalTransportStage="HttpStatus";
            Assert(!Safe(Roundtrip(halted)),"A stale pause note authorized 409.");
        });
        run("SR37 non-retryable exception status cannot trigger a blind XS resend",()=>{
            static LlmStreamCallResult Tagged(int? code,bool xs=true,int header=0)
            {
                var r=new LlmStreamCallResult{HttpStatusCode=header,Attempts=1};
                var retries=new RetryLog();
                retries.StartAttempt();
                var ex=new HttpRequestException(HttpRequestError.ConnectionError,"do-not-record-this",
                    null,code is int c?(HttpStatusCode)c:null);
                retries.HoldUnconfirmed(r,xs,1,1200,RetryReason.ResetAfterSend,ex);
                return r;
            }
            foreach(int code in new[]{400,401,403,407,409,422,501,599})
            {
                var r=Tagged(code);
                Assert(r.HttpStatusCode==0 && r.FinalTransportStage=="AmbiguousPostSend" &&
                    r.RetryHold is {Status:0} held && held.ExceptionStatus==code &&
                    r.ErrorMessage.Contains("[XS_EXCEPTION_STATUS]",StringComparison.Ordinal) &&
                    !r.ErrorMessage.Contains("do-not-record-this",StringComparison.Ordinal),
                    "A non-retryable exception was replayed, reported as a response, or copied from untrusted text.");
            }
            foreach(int? code in new int?[]{null,200,302,399,408,429,499,500,502,503,504,600})
                Assert(Tagged(code).RetryHold is {UnknownDelivery:true,ExceptionStatus:null,Status:0},
                    "An exception tag was mistaken for a received response or allowed blind replay.");
            Assert(Tagged(409,false).RetryHold==null && Tagged(409,true,200).RetryHold==null,
                "A response with headers or another profile entered the exception gate.");
        });
        run("SR37 strict XS never repeats a POST after ambiguous loss without headers",()=>{
            var xs=new LlmEndpointProfile{ProviderName="XS",MaxOutputTokens=PromptContextBudgetConfig.DefaultOutputReserveTokens,
                MaxRetries=2,RequestTimeoutSeconds=1200,RequireServedModelMatch=true,Stream=false,ParallelToolCalls=true};
            foreach(Func<HttpResponseMessage> failure in new Func<HttpResponseMessage>[]{
                ()=>throw new HttpRequestException(HttpRequestError.ResponseEnded,"private-marker"),Reset}){
                using var fake=new ProviderFixture(failure,()=>Reply(409));
                using var client=new OpenAiStreamingClient(fake,(_,_)=>throw new InvalidOperationException("Unexpected retry"));
                var r=client.CompleteAsync(xs,[new(){Role="user",Content="fixture"}],CancellationToken.None).GetAwaiter().GetResult();
                var row=Roundtrip(Receipt(r));var tally=new AttemptAccounting();tally.Observe(row);
                Assert(!r.Succeeded && r.HttpStatusCode==0 && fake.Payloads.Count==1 && r.Attempts==1 &&
                    r.PriorRetries.Count==0 && r.PriorHttpStatuses.Length==0 && r.FinalTransportStage=="AmbiguousPostSend" &&
                    r.RetryHold is {UnknownDelivery:true,Cause:RetryReason.ResetAfterSend} &&
                    r.ErrorMessage.Contains("[XS_UNCONFIRMED_SEND]",StringComparison.Ordinal) &&
                    !r.ErrorMessage.Contains("private-marker",StringComparison.Ordinal) && r.ToolCalls.Count==0 &&
                    !r.UsageReported && r.RawResponseJson=="" && tally is {FinalUncertain:1,MissingHistory:0,RetriedCalls:0} &&
                    !TrialReplies.Recoverable(row,55,xs),"A missing response triggered a repeat or became a recoverable result.");
            }
        });
        run("SR37 provider distinguishes adapter cancellation, deadline and caller cancellation",()=>{
            var timer=new TestProviderDeadline();
            var h=new ProviderFixture(()=>throw new TaskCanceledException("Request timeout after 60s (attempt 2/2)."),()=>Reply());
            var r=Send(h,timer);
            Assert(!r.Succeeded && h.Payloads.Count==1 && r.Attempts==1 && r.FinalTransportStage=="AmbiguousPostSend" &&
                !Safe(Receipt(r)) && !r.ErrorMessage.Contains("Request timeout"),"Adapter cancellation triggered a deadline retry.");
            foreach(bool before in new[]{true,false}){
                using var user=new CancellationTokenSource();
                var race=new ProviderFixture(()=>{user.Cancel();throw timer.Expire("race");},()=>Reply());
                if(before)user.Cancel();
                bool stopped=false;
                try{Send(race,timer,user.Token);}catch(OperationCanceledException){stopped=true;}
                Assert(stopped && race.Payloads.Count==(before?0:1),"Caller cancellation lost priority.");
            }
            var recover=new ProviderFixture(()=>throw timer.Expire("do-not-record-this"),()=>Reply());
            var ok=Send(recover,timer);
            Assert(ok.Succeeded && timer.Interval.TotalSeconds==60 && ok.Attempts==2 && recover.Payloads.Distinct().Count()==1 &&
                ok.PriorRetries.Single() is {Reason:RetryReason.TimeoutBeforeHeaders,UpstreamUsageUnknown:true} &&
                !JsonSerializer.Serialize(ok.PriorRetries).Contains("do-not-record-this"),"Deadline recovery lost the interrupted attempt.");
        });
        run("SR37 provider cannot replay an interrupted HTTP 200 body even after the real deadline",()=>{
            foreach(int type in new[]{0,1,2}){
                var timer=new TestProviderDeadline();
                var h=new ProviderFixture(()=>new(HttpStatusCode.OK){Content=new InterruptedBody(()=>type switch{
                    0=>timer.Expire("partial"),1=>new OperationCanceledException("partial"),_=>new IOException("partial")})},()=>Reply());
                var r=Send(h,timer);var row=Receipt(r);
                var tally=new AttemptAccounting();tally.Observe(row);
                Assert(!r.Succeeded && r.HttpStatusCode==200 && h.Payloads.Count==1 && r.ToolCalls.Count==0 &&
                    r.RawResponseJson=="" && !Safe(row) && tally.FinalUncertain==1 && tally.Attempts==1 &&
                    r.FinalTransportStage==(type==0?"ResponseReadTimeout":type==1?"ResponseCanceled":"AmbiguousPostSend"),
                    "An interrupted body was retried, became actionable or was interpreted as a free response.");
            }
        });
        run("SR37 provider requires an unbroken attempt history before resuming a seat",()=>{
            var timer=new TestProviderDeadline();
            HttpResponseMessage Timeout()=>throw timer.Expire("fixture");
            foreach(Func<HttpResponseMessage> last in new Func<HttpResponseMessage>[]{()=>Reply(503),Timeout,Dns}){
                var problem=Roundtrip(Receipt(Send(new ProviderFixture(Reset,last),timer)));
                Assert(!Safe(problem) && problem.PriorRetries!.Single().Reason==RetryReason.ResetAfterSend,"Later status erased a reset.");
                problem.PriorRetries=null;problem.TransportTraceVersion=null;
                Assert(!Safe(problem),"A legacy connection reset was hidden by the last result.");
            }
            foreach(Func<HttpResponseMessage> first in new Func<HttpResponseMessage>[]{Dns,Timeout,()=>Reply(504)}){
                var valid=Roundtrip(Receipt(Send(new ProviderFixture(first,Timeout),timer)));
                Assert(Safe(valid),"Verified timeout lost its matching earlier receipt.");
                foreach(Action<LlmCallAuditRecord> mutate in new Action<LlmCallAuditRecord>[]{
                    x=>x.PriorRetries=null,x=>x.PriorRetries=[],x=>x.TransportTraceVersion=7,
                    x=>x.PriorRetries=[x.PriorRetries![0] with {Attempt=2}],x=>x.PriorConnectionFailures.Add(2,"ConnectionRefused"),
                    x=>x.PriorHttpStatuses=[503],x=>x.PriorRetries=[x.PriorRetries![0] with {PlannedDelayMs=-0.1}],
                    x=>x.TotalElapsedMs-=500,x=>x.ReasoningChars=1,x=>x.TotalTokens=1,x=>x.CachedTokens=9,
                    x=>x.ParseSucceeded=true,x=>x.ErrorMessage+="altered",x=>x.StreamRequested=null,x=>x.Attempts=1}){
                    var altered=Roundtrip(valid);mutate(altered);Assert(!Safe(altered),"Incomplete receipt granted continuation.");
                }
            }
            var dns=Receipt(Send(new ProviderFixture(Dns,Dns),timer));
            Assert(Safe(dns),"Consecutive DNS failures are pre-connect.");
            dns.TransportTraceVersion=null;dns.PriorRetries=null;
            Assert(Safe(dns),"Legacy indexed DNS failures were lost.");
            dns.PriorConnectionFailures.Remove(1);
            Assert(!Safe(dns),"A DNS history with a gap reopened the seat.");
        });
        run("SR37 provider keeps an outstanding cooldown and separates uncertain gateway usage from rejects",()=>{
            var timer=new TestProviderDeadline();
            var r=Send(new ProviderFixture(()=>{
                var response=Reply(429);response.Headers.RetryAfter=new RetryConditionHeaderValue(TimeSpan.FromSeconds(120));return response;
            },()=>Reply()),timer);
            var row=Roundtrip(Receipt(r));
            Assert(r.Attempts==1 && row.RetryNotBeforeUtc>DateTimeOffset.UtcNow && !Safe(row) &&
                TrialReplies.InspectPauseRecoverability(row,55,profile).Stage=="RetryAfter","Seat reopened before the provider deadline.");
            row.RetryNotBeforeUtc=DateTimeOffset.UtcNow.AddMinutes(-1);
            Assert(Safe(row),"Completed cooldown blocked a verified interruption.");
            var unproven=Roundtrip(row);
            unproven.RetryNotBeforeUtc=null;unproven.Attempts=0;unproven.StreamRequested=null;
            unproven.HttpStatusCode=503;unproven.FinalTransportStage="";
            Assert(!Safe(unproven),"An unstamped modern 503 with zero sends allowed resuming.");
            var summary=new AttemptAccounting();
            foreach(int code in new[]{408,429,499,500,502,503,504}){
                var retry=Roundtrip(Receipt(Send(new ProviderFixture(()=>Reply(code),()=>Reply()),timer)));
                Assert(retry.PriorRetries!.Single().UpstreamUsageUnknown==(code!=429),"Gateway uncertainty was not recorded.");
                summary.Observe(retry);
            }
            foreach(Func<HttpResponseMessage> first in new Func<HttpResponseMessage>[]{Reset,Dns})summary.Observe(Receipt(Send(new ProviderFixture(first,()=>Reply()),timer)));
            summary.Observe(Receipt(Send(new ProviderFixture(()=>Reply(504),()=>Reply(504)),timer)));
            summary.Observe(Receipt(Send(new ProviderFixture(()=>Reply(401)),timer)));
            summary.Observe(new(){FinalTransportStage="BudgetPreflight",Attempts=0,PriorRetries=[]});
            summary.Observe(new(){Attempts=2,PriorRetries=[],TransportTraceVersion=1});
            Assert(summary is {Calls:13,Attempts:23,RetriedCalls:11,RecoveredCalls:9,PreConnectFailures:1,PriorUncertain:8,
                FinalUncertain:1,WithUncertainUsage:8,UnreportedHttpRejected:2,LocalLimits:1,MissingHistory:1},"Attempt accounting changed token provenance.");
        });
        run("SR37 provider accounting survives two resumes without multiplying token totals",()=>{
            string root=Directory.CreateTempSubdirectory("attempts_").FullName;
            try{
                var cfg=new ArenaMatchConfig{RunName="recovery",RunsOutputDirectory=root};
                var timer=new TestProviderDeadline();
                var session=new MatchTelemetryRecorder(cfg);
                string dir=session.RunDirectory;
                string manifest=Path.Combine(dir,"match_manifest.json");
                var interrupted=Send(new ProviderFixture(()=>throw timer.Expire("ignored"),()=>Reply()),timer);
                var ok=Send(new ProviderFixture(()=>Reply()),timer);
                void Log(int i,LlmStreamCallResult response){
                    var rec=session.RecordLlmCall(1,1,i,0,"A","A",0,"system","request",response,new(),round:i,subPhaseIndex:1,phaseKind:"Interactive");
                    Assert(rec.CallSequence==i && rec.TransportTraceVersion==1,"Resumed sequence or trace version was not persisted.");
                }
                MatchManifestRecord Read()=>JsonSerializer.Deserialize<MatchManifestRecord>(File.ReadAllText(manifest))!;
                Log(1,interrupted);
                for(int i=2;i<=3;i++){
                    var changed=Read();changed.TransportAccounting=new(){Calls=500,PriorUncertain=99};
                    File.WriteAllText(manifest,JsonSerializer.Serialize(changed));
                    session=new MatchTelemetryRecorder(cfg,resumeRunDirectory:dir);
                    Log(i,ok);
                    var m=Read();var s=m.TransportAccounting;
                    Assert(s.Calls==i && s.Attempts==i+1 && s.RetriedCalls==1 && s.RecoveredCalls==1 &&
                        s.PriorUncertain==1 && s.FinalUncertain==0 && s.MissingHistory==0 &&
                        m.TotalPromptTokens==i*7 && m.TotalCompletionTokens==i*3 && m.TotalLlmCalls==i,
                        "Restored totals duplicated the reported usage or missed an earlier attempt.");
                }
                var invalid=Read();invalid.TotalLlmCalls++;
                File.WriteAllText(manifest,JsonSerializer.Serialize(invalid));
                string before=File.ReadAllText(manifest);
                bool denied=false;
                try{_ = new MatchTelemetryRecorder(cfg,resumeRunDirectory:dir);}catch(InvalidDataException){denied=true;}
                Assert(denied && File.ReadAllText(manifest)==before,"An inconsistent checkpoint was replaced on load.");
            }finally{Directory.Delete(root,true);}
        });
    }
}
