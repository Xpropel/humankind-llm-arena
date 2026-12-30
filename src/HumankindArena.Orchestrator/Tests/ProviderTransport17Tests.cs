using System.Net;
using System.Net.Http.Headers;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private sealed class ProviderFixture(params Func<HttpResponseMessage>[] replies) : HttpMessageHandler
    {
        private readonly Queue<Func<HttpResponseMessage>> _replies=new(replies);
        internal readonly List<string> Payloads=new();
        internal readonly List<string> Accepted=new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Accepted.Add(request.Headers.Accept.ToString());
            Payloads.Add(await request.Content!.ReadAsStringAsync(ct));
            return _replies.Dequeue()();
        }
    }

    private static void RunProviderTransport17Tests(Action<string,Action> Run)
    {
        const string start = """data: {"id":"r","model":"qwen4-max","choices":[{"index":0,"delta":{"tool_calls":[{"index":0,"id":"a","function":{"name":"end_turn","arguments":"{\"summary\":\"done\"}"}}]}}]}""";
        const string finish = """data: {"choices":[{"index":0,"delta":{},"finish_reason":"tool_calls"}]}""";
        const string usage = """data: {"choices":[],"usage":{"prompt_tokens":20,"completion_tokens":3,"prompt_tokens_details":{"cached_tokens":0}}}""";
        const string complete="""{"id":"r","model":"qwen4-max","choices":[{"index":0,"message":{"role":"assistant","tool_calls":[{"id":"a","type":"function","function":{"name":"end_turn","arguments":"{\"summary\":\"done\"}"}}]},"finish_reason":"tool_calls"}],"usage":{"prompt_tokens":20,"completion_tokens":3,"prompt_tokens_details":{"cached_tokens":0}}}""";
        static string Frames(params string[] frames)=>string.Join("\n\n",frames.Append("data: [DONE]"))+"\n";
        static HttpResponseMessage Response(int code,string body)=>new((HttpStatusCode)code){Content=new StringContent(body)};
        static LlmStreamCallResult Complete(ProviderFixture handler,bool stream=true,List<TimeSpan>? waits=null,bool exact=false)
        {
            using var client=new OpenAiStreamingClient(handler,(pause,_)=>{waits?.Add(pause);return Task.CompletedTask;});
            var profile=new LlmEndpointProfile {Model="qwen4-max",ProviderName="XS",BaseUrl="https://relay.example.invalid/v1",
                ApiKey="test-only",ReasoningEffort="xhigh",MaxOutputTokens=262144,ThinkingBudget=262144,Stream=stream,
                ParallelToolCalls=false,MaxRetries=3,RequireServedModelMatch=exact};
            return client.CompleteStreamingAsync(profile,[new(){Role="user",Content="fixture"}],
                CancellationToken.None,[new{}],"auto").GetAwaiter().GetResult();
        }

        Run("Legacy and absent launch transport settings use JSON on every seat without rewriting the file",()=>
        {
            string file=Path.GetTempFileName();
            try
            {
                foreach (string legacy in new[]{"{}", """{"DefaultModelProfile":{"Stream":true},"EmpireModelOverrides":{"1":{"Stream":true},"3":{"Stream":false}}}"""})
                {
                    File.WriteAllText(file,legacy);
                    var cfg=ArenaMatchConfig.LoadFromFile(file);
                    Assert(!cfg.DefaultModelProfile.Stream && !cfg.ResolveProfileForEmpire(1).Stream &&
                        !cfg.ResolveProfileForEmpire(3).Stream && cfg.EmpireModelOverrides.Values.All(p=>!p.Stream) &&
                        File.ReadAllText(file)==legacy,"A stale stream switch survived or history was edited.");
                }
            }
            finally {File.Delete(file);}
        });
        Run("Relay retries explicit errors before generation, honors backoff and retains all attempts",()=>
        {
            var h=new ProviderFixture(()=>
            {
                var first=Response(429,"test-only");
                first.Headers.RetryAfter=new RetryConditionHeaderValue(TimeSpan.FromSeconds(22));
                return first;
            },()=>Response(503,"test-only"),()=>Response(200,complete));
            var waits=new List<TimeSpan>();
            var r=Complete(h,true,waits);
            Assert(r.Succeeded && r.Attempts==3 && r.PriorHttpStatuses.SequenceEqual([429,503]) &&
                !r.StreamRequested.GetValueOrDefault(true) && h.Accepted.All(x=>x=="application/json") &&
                h.Payloads.Count==3 && h.Payloads.Distinct().Count()==1 && r.ToolCalls.Single().Id=="a" &&
                waits.SequenceEqual([TimeSpan.FromSeconds(22),TimeSpan.FromSeconds(5)]) &&
                r.UsageReported && r.CacheUsageReported && r.CachedTokens==0 && !r.ReasoningUsageReported &&
                r.ErrorMessage.Length==0 && !r.RawResponseJson.Contains("test-only"),"Retry mixed requests or fabricated usage.");
        });
        Run("Do not retry early on a long provider cooldown or an authentication error",()=>
        {
            var now=DateTimeOffset.UtcNow;
            Assert(OpenAiStreamingClient.RetryDelay(1,new RetryConditionHeaderValue(now.AddSeconds(100)),now,45)==null,
                "Retry would precede Retry-After.");
            foreach(bool stream in new[]{true,false})
            foreach(int status in new[]{301,400,401,403,429})
            {
                var h=new ProviderFixture(()=>
                {
                    var reply=Response(status,"test-only");
                    reply.Headers.RetryAfter=new RetryConditionHeaderValue(TimeSpan.FromMinutes(20));
                    return reply;
                });
                var r=Complete(h,stream);
                Assert(!r.Succeeded && r.HttpStatusCode==status && r.Attempts==1 && h.Payloads.Count==1 &&
                    r.RawResponseJson.Length==0 && !r.ErrorMessage.Contains("test-only"),"Rejected credential material or retries leaked.");
            }
        });
        Run("SSE with an incomplete suffix cannot dispatch a valid tool prefix or retry a paid completion",()=>
        {
            foreach(var body in new[]{Frames(start),Frames(start,"data: {",finish),
                Frames(start,"data: {\"error\":{\"message\":\"test-only\"}}",finish),
                Frames(start.Replace("\"index\":0,\"id\"","\"index\":1,\"id\""),finish),
                Frames(start.Replace("\"id\":\"a\",",""),finish),
                Frames(start,finish.Replace("tool_calls","length")),Frames(usage),Frames()})
            {
                var h=new ProviderFixture(()=>Response(200,body));
                var r=Complete(h);
                Assert(!r.Succeeded && r.ToolCalls.Count==0 && h.Payloads.Count==1 && r.Attempts==1 &&
                    r.HttpStatusCode==200 && !r.ErrorMessage.Contains("test-only"),"Partial answer became an executable tool.");
            }
        });
        Run("JSON transport keeps the full tool message on retry and never requests event chunks",()=>
        {
            const string body="""{"id":"nonstream","model":"qwen4-max","choices":[{"finish_reason":"tool_calls","message":{"tool_calls":[{"id":"c1","function":{"name":"view_panel","arguments":{"tab":"cities"}}}]}}],"usage":{"prompt_tokens":13,"completion_tokens":8}}""";
            var h=new ProviderFixture(()=>Response(502,"retry"),()=>Response(200,body));
            var r=Complete(h,false,exact:true);
            Assert(r.Succeeded && r.StreamRequested==false && r.SseChunkCount==0 && r.UsageReported &&
                r.PromptTokens==13 && r.CompletionTokens==8 && r.ToolCalls.Single().Name=="view_panel" &&
                r.ToolCalls.Single().ArgumentsJson.Contains("cities") && h.Accepted.SequenceEqual(["application/json","application/json"]),
                "JSON tool calls or media type changed after retry.");
            foreach(var payload in h.Payloads)
            {
                using var doc=System.Text.Json.JsonDocument.Parse(payload);
                var p=doc.RootElement;
                Assert(!p.GetProperty("stream").GetBoolean() && !p.TryGetProperty("stream_options",out _) &&
                    p.GetProperty("model").GetString()=="qwen4-max" && p.GetProperty("max_tokens").GetInt32()==262144 &&
                    p.GetProperty("reasoning_effort").GetString()=="xhigh","Payload changed beyond transport.");
            }
        });
        Run("Direct and legacy model clients enforce JSON for every profile and optional parameter retry",()=>
        {
            foreach(bool legacy in new[]{true,false})
            {
                var h=new ProviderFixture(()=>Response(422,"parallel_tool_calls not supported"),()=>Response(200,complete));
                using var client=new OpenAiStreamingClient(h);
                var profile=new LlmEndpointProfile{Model="qwen4-max",BaseUrl="https://fixture.invalid/"+Guid.NewGuid(),
                    Stream=true,ApiKey="test-only",ParallelToolCalls=true,RequireServedModelMatch=true};
                List<LlmChatMessage> messages=[new(){Role="user",Content="fixture"}];
                var r=(legacy ? client.CompleteStreamingAsync(profile,messages,CancellationToken.None,[new{}],"auto")
                    : client.CompleteAsync(profile,messages,CancellationToken.None,[new{}],"auto")).GetAwaiter().GetResult();
                Assert(r.Succeeded && r.StreamRequested==false && r.SseChunkCount==0 && r.PriorHttpStatuses.SequenceEqual([422]) &&
                    h.Payloads.Count==2 && h.Accepted.All(a=>a=="application/json") && profile.Stream,
                    "Profile override or endpoint retry changed the envelope.");
                for(int i=0;i<2;i++)
                {
                    using var doc=System.Text.Json.JsonDocument.Parse(h.Payloads[i]); var payload=doc.RootElement;
                    Assert(payload.GetProperty("stream").ValueKind==System.Text.Json.JsonValueKind.False &&
                        !payload.TryGetProperty("stream_options",out _) &&
                        payload.TryGetProperty("parallel_tool_calls",out _)==(i==0),"Retry transport changed.");
                }
            }
        });
        Run("An ambiguous whole reply cannot issue even one order or cause another request",()=>
        {
            foreach(var body in new[]{complete.Replace("\"model\":","\"model\":\"other\",\"model\":"),
                complete.Replace("\"role\":\"assistant\"","\"role\":\"user\""),
                complete.Replace("\"type\":\"function\"","\"type\":\"other\""),
                complete.Replace("\"message\":","\"delta\":{},\"message\":"),
                complete.Replace("\"tool_calls\":[","\"tool_calls\":[{\"id\":\"a\",\"function\":{\"name\":\"x\",\"arguments\":{}}},"),
                Frames(start,finish,usage)})
            {
                var h=new ProviderFixture(()=>Response(200,body));
                var r=Complete(h,true,exact:true);
                Assert(!r.Succeeded && r.StreamRequested==false && !r.ToolCalls.Any() && r.RawResponseJson.Length==0 &&
                    h.Payloads.Count==1 && h.Accepted.Single()=="application/json","Malformed envelope was accepted.");
            }
        });
        Run("JSON calls cannot accept a partial or mislabeled event stream",()=>
        {
            var h=new ProviderFixture(()=>
            {
                var f=Response(200,Frames(start,finish,usage));
                f.Content.Headers.ContentType=new MediaTypeHeaderValue("text/event-stream");
                return f;
            });
            var r=Complete(h,false);
            Assert(!r.Succeeded && r.StreamRequested==false && r.ToolCalls.Count==0 && h.Payloads.Count==1 &&
                r.SseChunkCount==0 && r.RawResponseJson.Length==0,"Silently substituted a stream for a single JSON response.");
        });
        Run("Non-streaming replies use the same attempt policy and preserve native usage presence",()=>
        {
            const string json="""{"model":"example","choices":[{"finish_reason":"stop","message":{"content":"complete"}}],"usage":{"prompt_tokens":18,"completion_tokens":9,"prompt_cache_hit_tokens":14,"completion_tokens_details":{"reasoning_tokens":0}}}""";
            var h=new ProviderFixture(()=>Response(502,"test-only"),()=>Response(200,json));
            var r=Complete(h,false);
            Assert(r.Succeeded && r.PriorHttpStatuses.SequenceEqual([502]) && r.Attempts==2 && r.UsageReported &&
                r.CacheUsageReported && r.ReasoningUsageReported && r.CachedTokens==14 && r.ReasoningTokens==0 &&
                r.RawResponseJson==json && r.Content=="complete","Non-stream result or reported zero lost.");
            foreach(string malformed in new[]{"{","{}","{\"error\":{\"message\":\"test-only\"}}",json.Replace("\"stop\"","\"length\"")})
            {
                r=Complete(new ProviderFixture(()=>Response(200,malformed)),false);
                Assert(!r.Succeeded && r.RawResponseJson.Length==0 && r.Content.Length==0 &&
                    r.Attempts==1 && !r.ErrorMessage.Contains("test-only"),"Invalid response was archived as a valid answer.");
            }
        });
        Run("Research trials require an object for structured responses and isolate operator metadata",()=>
        {
            Assert(PlayerTrial.JsonSummary("""{"seat":3,"support":0,"value":null}""") &&
                !PlayerTrial.JsonSummary("unknown") && !PlayerTrial.JsonSummary("{}") &&
                !PlayerTrial.JsonSummary("""{"seat":3,"Seat":2}"""),"Invalid structured submission accepted.");
            var modules=new HumankindArena.Contracts.BridgeModulesDto{Bridge="private-id"};
            var build=TrialBuild.Current(modules,new HumankindArena.CliHost.ManualRepository());
            Assert(build.Game==modules && build.Contracts.Length==32 && build.Client.Length==32 && build.Host.Length==32 &&
                build.ManualsSha256?.Length==64 &&
                typeof(HumankindArena.Contracts.EmpireCompleteHumanView).GetProperty("Modules")==null &&
                typeof(HumankindArena.Contracts.TurnMetaAndVictoryState).GetProperty("Modules")==null,
                "Missing build provenance or operator metadata escaped.");
        });
        Run("Verified pre-connect failure may reconnect without replaying a partial generation",()=>
        {
            var h=new ProviderFixture(
                ()=>throw new HttpRequestException(HttpRequestError.NameResolutionError),
                ()=>throw new HttpRequestException(HttpRequestError.ConnectionError,"test-only",
                    new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.ConnectionRefused)),
                ()=>Response(200,complete));
            var r=Complete(h,exact:true);
            Assert(r.Succeeded && r.Attempts==3 && r.PriorHttpStatuses.Length==0 &&
                r.PriorConnectionFailures[1]=="NameResolutionError" && r.PriorConnectionFailures[2]=="ConnectionRefused" &&
                h.Payloads.Distinct().Count()==1 && r.ToolCalls.Count==1,"Connection failure hidden or request changed.");
            Func<HttpResponseMessage> reset=()=>throw new HttpRequestException(HttpRequestError.ConnectionError,"test-only",
                new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.ConnectionReset));
            h=new ProviderFixture(reset,reset,reset);
            r=Complete(h,exact:true);
            Assert(!r.Succeeded && r.Attempts==3 && r.FinalTransportStage=="AmbiguousPostSend" && r.PriorConnectionFailures.Count==3,"Reset retry accounting mismatch.");
        });
        Run("A missing, inconsistent or unexpected model cannot issue orders in a pinned match",()=>
        {
            foreach(string body in new[]{complete.Replace("qwen4-max","another"),complete.Replace("qwen4-max",""),
                complete.Replace("\"model\":","\"model\":\"changed\",\"model\":"),Frames(start.Replace("qwen4-max","another"),finish),
                Frames(start.Replace("qwen4-max",""),finish),Frames(start,"""data: {"model":"changed"}""",finish)})
            {
                var r=Complete(new ProviderFixture(()=>Response(200,body)),exact:true);
                Assert(!r.Succeeded && r.Attempts==1 && !r.ToolCalls.Any() && r.RawResponseJson.Length==0,
                    "Unexpected provider identity dispatched an action.");
            }
        });
        Run("Indeterminate transport failures stop before any reissue",()=>
        {
            Func<HttpResponseMessage> ioDrop=()=>throw new IOException("test-only");
            var h=new ProviderFixture(ioDrop,ioDrop,ioDrop);
            var r=Complete(h);
            Assert(!r.Succeeded && r.Attempts==3 && h.Payloads.Count==3 && r.HttpStatusCode==0 && r.FinalTransportStage=="AmbiguousPostSend" &&
                !r.ErrorMessage.Contains("test-only"),"An indeterminate IO drop leaked or bypassed retry exhaustion.");
        });
    }
}
