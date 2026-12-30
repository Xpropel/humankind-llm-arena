using System.Net;
using System.Text.Json;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunConnectionOnlyTests(Action<string,Action> Run)
    {
        Run("Frozen human trials require a single live seat, matching file and explicit time",()=>
        {
            string stamp=new('A',64);
            var live=new HumankindArena.Contracts.TurnMetaAndVictoryState{
                BridgeVersion=ArenaRelease.Current,GameId="a",LoadId="b",Turn=0,SandboxFrame=0,
                IsAlive=true,EmpireIndex=0,NumberOfMajorEmpires=4};
            var trial=new PlayerTrial.Trial{Turn=0,Seat=0,BridgeVersion=ArenaRelease.Current,SandboxFrame=0,
                ViewSha256=stamp,EvidenceVersion=1};
            bool Fits()=>PlayerTrial.Bound(trial,live,stamp,[0]);
            Assert(Fits() && PlayerTrial.Bound(trial,live,stamp,null) &&
                PlayerTrial.Bound(trial,live,stamp,[1,0]),"Real zeros dropped.");
            foreach(int[] p in new int[][]{[],[1],[0,0],[0,4],[-1,0]})
                Assert(!PlayerTrial.Bound(trial,live,stamp,p),"Seat set not bound.");
            Assert(!PlayerTrial.Bound(trial,live,new('B',64),[0]),"Swapped file.");
            trial.SandboxFrame=1;Assert(!Fits(),"Frame mismatch.");trial.SandboxFrame=0;
            trial.Turn=1;Assert(!Fits(),"Turn mismatch.");trial.Turn=0;
            trial.Seat=1;Assert(!Fits(),"Viewer mismatch.");trial.Seat=0;
            trial.EvidenceVersion=0;Assert(!Fits(),"Historical plan reused.");trial.EvidenceVersion=1;
            trial.BridgeVersion="0.6.19";Assert(!Fits(),"Historical reader.");trial.BridgeVersion=ArenaRelease.Current;
            live.LoadId=" ";Assert(!Fits(),"Missing load.");live.LoadId="b";
            var fields=JsonSerializer.SerializeToElement(live).EnumerateObject().ToDictionary(p=>p.Name,p=>p.Value);
            bool Explicit()=>PlayerTrial.ExplicitIdentity(JsonSerializer.SerializeToElement(new{Meta=fields}));
            Assert(Explicit(),"Explicit identity lost.");
            foreach(string k in new[]{"EmpireIndex","NumberOfMajorEmpires","Turn","SandboxFrame","WorldSeed",
                "GameId","LoadId","BridgeVersion","IsAlive"})
            {
                var value=fields[k];fields.Remove(k);
                Assert(!Explicit(),"Missing identity field inferred.");fields[k]=value;
            }
        });
        Run("Trial reads keep the exact project address and nested JSON keys unique",()=>
        {
            var trial=new PlayerTrial.Trial{RequiredTargets=new(){{"wonders","project_cost:A:42"}}};
            var seen=new HashSet<string>();
            bool Read(string? target,bool ok=true)=>PlayerTrial.ReadPanel(trial," Wonders ",target,ok,seen);
            Assert(!Read(null) && !Read("project_cost:A:42",false) && !Read("project_cost:A:7") &&
                !Read("project_cost:a:42") && seen.Count==0 && Read(" project_cost:A:42 ") &&
                seen.SetEquals(["wonders"]),"A different page completed the task.");
            Assert(PlayerTrial.JsonSummary("""{"ok":true,"readings":[{"cost":null}]}""") &&
                !PlayerTrial.JsonSummary("""{"readings":[{"cost":0,"Cost":1}]}"""),"Nested ambiguity.");
        });
        Run("Only the emitted non-streaming model, messages and available tools match the trial",()=>
        {
            var p=new LlmEndpointProfile{BaseUrl="https://example.invalid",Model="qwen4-max",Stream=false,
                ReasoningEffort="xhigh",MaxOutputTokens=262144,ThinkingBudget=262144,ParallelToolCalls=false};
            var m=new List<LlmChatMessage>{new(){Role="system",Content="public"}};
            object[] tools=[new{type="function",function=new{name="view_panel"}}];
            var r=new LlmStreamCallResult{StreamRequested=false,RequestedModel=p.Model,
                MaxOutputTokens=p.MaxOutputTokens,ReasoningEffort=p.ReasoningEffort,
                RequestPayloadJson=OpenAiStreamingClient.BuildChatCompletionsPayloadJson(p,m,false,tools,"auto",false)};
            bool Bound()=>PlayerTrial.WireMatch(p,m,tools,r);
            Assert(Bound() && !PlayerTrial.WireMatch(p,m,[],r),"Missing tool change.");
            r.StreamRequested=null;Assert(!Bound(),"Unknown transport.");r.StreamRequested=false;
            r.RequestedModel="other";Assert(!Bound(),"Mismatched model.");r.RequestedModel=p.Model;
            m[0].Content="other";Assert(!Bound(),"Mismatched prompt.");
        });
        Run("Read-only trials preserve the full JSON transport and omit missing counters",()=>
        {
            var live=new HumankindArena.Contracts.TurnMetaAndVictoryState{
                BridgeVersion=ArenaRelease.Current,IsAlive=true,EmpireIndex=2,NumberOfMajorEmpires=4};
            Assert(PlayerTrial.MaySend(live),"Bound participant denied.");
            live.BridgeVersion="0.6.19";Assert(!PlayerTrial.MaySend(live),"Old district and pool data.");
            live.BridgeVersion=ArenaRelease.Current;live.WorldSeed=0;Assert(!PlayerTrial.MaySend(live),"Seed leaked.");
            live.WorldSeed=null;live.IsAlive=false;Assert(!PlayerTrial.MaySend(live),"Inactive seat.");
            var result=new LlmStreamCallResult{StreamRequested=false,TimeToFirstTokenMs=1000,TotalElapsedMs=2900,
                Attempts=2,PriorHttpStatuses=[502],Content="private-payload",RawResponseJson="private-body"};
            JsonElement Read()=>JsonSerializer.SerializeToElement(PlayerTrial.RequestReading(3,result),ScenarioPlan.Options);
            var receipt=Read();
            Assert(receipt.GetProperty("TtftMs").ValueKind==JsonValueKind.Null &&
                receipt.GetProperty("StreamRequested").ValueKind==JsonValueKind.False &&
                receipt.GetProperty("SseChunkCount").GetInt32()==0 && receipt.GetProperty("TotalElapsedMs").GetDouble()==2900 &&
                receipt.GetProperty("PriorHttpStatuses")[0].GetInt32()==502 &&
                receipt.GetProperty("Prompt").ValueKind==JsonValueKind.Null && !receipt.GetRawText().Contains("private-"),
                "Missing timing, private transcript, or fabricated usage.");
            result.StreamRequested=null;result.UsageReported=true;result.PromptTokens=0;
            var next=Read();
            Assert(next.GetProperty("StreamRequested").ValueKind==JsonValueKind.Null &&
                next.GetProperty("Prompt").GetInt32()==0,"Unknown transport inferred or real zero lost.");
        });
        Run("Connection check never dispatches tools or accepts streaming or stale replies",()=>
        {
            static LlmStreamCallResult Good()=>new(){Succeeded=true, HttpStatusCode=200, StreamRequested=false,
                FinishReason="tool_calls", ToolCalls=[new(){Id="id",Name="confirm_connection",ArgumentsJson="""{"code":"here"}"""}]};
            Assert(TransportProbe.Verify(Good(),"here").Passed && !TransportProbe.Verify(Good(),"stale").Passed,
                "Challenge not bound.");
            foreach(Action<LlmStreamCallResult> change in new Action<LlmStreamCallResult>[]{
                r=>r.StreamRequested=null,r=>r.StreamRequested=true,r=>r.SseChunkCount=1,r=>r.HttpStatusCode=502,
                r=>r.FinishReason="length",r=>r.Succeeded=false,r=>r.ToolCalls.Clear(),
                r=>r.ToolCalls.Add(r.ToolCalls[0]),r=>r.ToolCalls[0].Name="end_turn",r=>r.ToolCalls[0].Id="",
                r=>r.ToolCalls[0].ArgumentsJson="""{"code":"stale","code":"here"}""",
                r=>r.ToolCalls[0].ArgumentsJson="""{"code":"here","city":"1"}""",
                r=>r.ToolCalls[0].ArgumentsJson="{"})
            {
                var call=Good();change(call);
                Assert(!TransportProbe.Verify(call,"here").Passed,"Invalid transport evidence.");
            }
        });
        Run("Legacy streaming profile uses a single non-game JSON challenge and writes no private transcript",()=>
        {
            ProviderFixture? h=null;
            h=new ProviderFixture(()=>
            {
                using var body=JsonDocument.Parse(h!.Payloads.Single());
                var q=body.RootElement;
                var msg=q.GetProperty("messages").EnumerateArray().Single().GetProperty("content").GetString()!;
                var id=System.Text.RegularExpressions.Regex.Match(msg,"[a-f0-9]{32}").Value;
                Assert(!q.GetProperty("stream").GetBoolean() && !q.TryGetProperty("stream_options",out _) &&
                    h.Accepted.Single()=="application/json" && !msg.Contains("empire",StringComparison.OrdinalIgnoreCase) &&
                    q.GetProperty("tools").GetArrayLength()==1 && id.Length==32,"Unexpected diagnostic request.");
                var tc=new {id="call1",type="function",function=new {name="confirm_connection",arguments=new {code=id}}};
                var result=new {model="qwen4-max",choices=new[]{new{finish_reason="tool_calls",
                    message=new {role="assistant",tool_calls=new[]{tc},content="private-response"}}}};
                return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(result))};
            });
            using var client=new OpenAiStreamingClient(h);
            var profile=new LlmEndpointProfile{BaseUrl="https://example.invalid",ApiKey="fixture",Model="qwen4-max",Stream=true};
            var report=TransportProbe.RunAsync(profile,client,CancellationToken.None).GetAwaiter().GetResult();
            var tmp=Directory.CreateTempSubdirectory();
            try
            {
                var path=report.Save(tmp.FullName);var serialized=File.ReadAllText(path);
                Assert(report.Passed && report.PromptTokens==null && report.CompletionTokens==null &&
                    Directory.GetFiles(tmp.FullName,"*",SearchOption.AllDirectories).Length==1 &&
                    !serialized.Contains("private-response") && !serialized.Contains("fixture") &&
                    !serialized.Contains("confirm_connection") && !serialized.Contains("GameId"),"Unexpected game archive or transcript.");
            }
            finally{tmp.Delete(true);}
        });
    }
}
