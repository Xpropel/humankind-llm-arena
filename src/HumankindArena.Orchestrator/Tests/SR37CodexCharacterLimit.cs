using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Orchestrator.Llm;

namespace HumankindArena.Orchestrator;

public static partial class SR36TransportTests
{
    internal static void RegisterCodexLimit(Action<string,Action> run)
    {
        var profile=new LlmEndpointProfile{ProviderName="codex-cli",BaseUrl="http://codex-cli.local/v1",Model=CodexSeat.Model,
            ReasoningEffort="max",MaxOutputTokens=CodexSeat.LocalOutputLimit,Stream=false,ParallelToolCalls=true,
            MaxRetries=1,RequestTimeoutSeconds=1200,RequireServedModelMatch=true};
        (string Json,int ToolSchemaChars) Build(List<LlmChatMessage> h)=>
            (OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profile,h,false,WireTools,"auto",true),1);
        var plan=new EmpireTurnToolSession.SessionBudgetResolution(PromptBudgetPolicy.Legacy80K,CodexSeat.LocalOutputLimit,570784,"EqualBudgetResearch");
        List<LlmChatMessage> Boundary(int extra,int index=6)
        {
            var h=WireHistory();foreach(var m in h)m.ReasoningContent=null;
            string filler=h[index].Content!;
            int count=CodexSeat.InputCharacterLimit-Build(h).Json.Length+extra;
            h[index].Content=filler+new string('x',count);
            return h;
        }
        run("SR37 Codex auto can yield a normal answer and required still needs an explicit active action",()=>{
            var msgs=Boundary(0);msgs[6].Content="short";
            string payload=Build(msgs).Json;
            string selected=payload.Replace("\"tool_choice\":\"auto\"","\"tool_choice\":\"required\"");
            Check(CodexSeat.TryContract(payload,out var auto) && !auto!.Required,"Expected auto schema");
            Check(CodexSeat.TryContract(selected,out var must) && must!.Required,"Expected required schema");
            const string reply="""{"assistant_message":"ok","tool_calls":[]}""";
            var totals=new CodexSeat.Counts(16,8,4,0,24);
            string key=CodexWriteReceipt.Digest("turn-synthetic");
            Check(CodexSeat.Normalize(reply,auto!,key,CodexSeat.Model,totals).Contains("\"finish_reason\":\"stop\""),"Free choice");
            bool blocked=false;
            try{CodexSeat.Normalize(reply,must!,key,CodexSeat.Model,totals);}catch(CodexSeat.Rejected){blocked=true;}
            Check(blocked,"Missing proposal on required mode");
        });
        run("SR37 CLI character guard is separate from UTF-8 and measured context",()=>{
            foreach(var distance in new[]{-1,0,1,4096}){
                var msgs=Boundary(distance);var built=Build(msgs);
                var budget=RequestBudgetCheck.Measure(plan,1000000,profile,built.Json)!;
                Check(budget.PreflightViolation==(distance>0?"CodexInputTooLong":null) &&
                    budget.CodexInputCharacters==CodexSeat.InputCharacterLimit+distance &&
                    budget.CodexInputBytes>budget.CodexInputCharacters && budget.EstimatedInputTokens<budget.InputLimit &&
                    budget.ContextWindow==828400,"Wrong local character limit");
            }
        });
        run("SR37 an oversized CLI input may shrink only older replaceable inspection results",()=>{
            var m=Boundary(24000);var copy=Boundary(24000);var built=Build(m);
            var before=RequestBudgetCheck.Measure(plan,1000000,profile,built.Json)!;
            var after=before.FitOlderTools(plan,profile,m,Build,ref built);
            copy[6].Content=m[6].Content;
            Check(before.PreflightViolation=="CodexInputTooLong" && after.PreflightViolation==null &&
                after.WireCompaction is {Applied:true,Entries:1} && m[6].Content!.StartsWith("[Compacted earlier read-only") &&
                JsonSerializer.Serialize(m)==JsonSerializer.Serialize(copy) && Build(m).Json==built.Json &&
                after.CodexInputCharacters==built.Json.Length,"Recent action altered");
        });
        run("SR37 CLI limit stops before launch when protected records exceed the limit",()=>{
            var m=Boundary(140000,3);var saved=JsonSerializer.Serialize(m);var built=Build(m);
            var before=RequestBudgetCheck.Measure(plan,1000000,profile,built.Json)!;
            var after=before.FitOlderTools(plan,profile,m,Build,ref built);
            var result=new LlmStreamCallResult{RequestPayloadJson=built.Json,Attempts=1};
            Check(after.BlockBeforeSend(result) && result.WireMatches==false && result.RequestPayloadJson=="" &&
                result.Attempts==0 && result.CodexWrite==null && after.WireCompaction is {Applied:false} &&
                JsonSerializer.Serialize(m)==saved && result.ErrorMessage=="CodexInputTooLong","Unprotected overflow");
        });
    }
}
