using System.Text.Json;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunTrialPauseBindings(Action<string,Action> run)
    {
        static LlmCallAuditRecord Call(long seq,int seat,int round,bool ok,string name="inspect")=>new()
        {
            Turn=43,EmpireIndex=seat,Round=round,SubPhase=1,SubPhaseIndex=1,PhaseKind="Interactive",
            CallIndexWithinTurn=round,CallSequence=seq,ParseSucceeded=ok,Succeeded=ok,HttpStatusCode=ok?200:502,
            ReturnedToolDigests=ok?ProviderToolReceipt.Digests(new LlmStreamCallResult
                {ToolCalls=[new(){Name=name,Id="same",ArgumentsJson="{}"}]}):[]
        };
        static TrialPauseBindings Bind(params LlmCallAuditRecord[] calls)
        {
            var b=new TrialPauseBindings(43,"g","l");
            foreach(var c in calls)b.Observe(JsonSerializer.SerializeToElement(c));
            b.Bind(calls.Length,calls.Where(c=>c.Turn==43).ToArray());
            return b;
        }
        static void Reject(Action action)
        {
            bool rejected=false;
            try{action();}catch(InvalidDataException){rejected=true;}
            Assert(rejected,"Contradictory provider pause proof was accepted.");
        }
        static string Tool(long seq=1,int seat=1,int round=1,bool end=false,string? id=null,string args="{}")=>
            JsonSerializer.Serialize(new{Turn=43,EmpireIndex=seat,Round=round,ProviderCallSequence=seq,
                ToolCallId="same",ToolName=end?"end_turn":"inspect",ArgumentsJson=args,Succeeded=true,
                IsEndTurnGate=end,ReceiptId=id,OrderRows=id==null?0:1});
        static string Order(string receipt,long seq=1,int seat=1)=>JsonSerializer.Serialize(new{
            Turn=43,EmpireIndex=seat,Round=1,SubPhase=1,PhaseKind="Interactive",SubPhaseIndex=1,
            ReceiptId=receipt,ToolCallId="same",ProviderCallSequence=seq,ActionId="same_0",ActionType="synthetic"});
        static ArenaMatchRunner.EndTurnDecision Marker(string call="same")=>
            new("g","l",43,0,call,Guid.Parse("11111111-1111-1111-1111-111111111111"));
        run("SR37 provider pause keeps distinct failures and interleaved, reusable tool IDs",()=>{
            var b=Bind(Call(2,0,1,true,"end_turn"),Call(1,1,1,true),Call(3,1,2,false),Call(4,1,3,true),Call(5,1,4,false));
            b.Tool(Tool());b.Tool(Tool(2,0,1,true));b.Tool(Tool(4,1,3));
            b.Decision(0,Marker());b.Decision(1,null);b.Finish([]);
            Assert(true,"Valid interleaved pause.");
            Reject(()=>Bind(Call(1,0,1,true),Call(1,1,1,false)));
            Reject(()=>Bind(Call(1,1,1,true),Call(3,1,2,false)));
            Reject(()=>Bind(Call(2,1,1,true),Call(1,1,2,false)));
            var wrong=Call(1,1,1,false);wrong.CallIndexWithinTurn=2;
            Reject(()=>Bind(wrong));
            var prior=Call(1,1,1,true);prior.Turn=42;
            Reject(()=>Bind(prior,Call(1,1,1,false)));
        });
        run("SR37 provider pause ties live marker to the final local end tool",()=>{
            static TrialPauseBindings Two()=>Bind(Call(1,0,1,true,"end_turn"),Call(2,1,1,false));
            var b=Two();b.Tool(Tool(1,0,1,true));
            Reject(()=>b.Decision(0,Marker("different")));
            Reject(()=>Two().Decision(0,Marker()));
            Reject(()=>Two().Tool(Tool(2,0,1,true)));
            Reject(()=>Two().Tool(Tool(1,0,1,true,args:"changed")));
            Reject(()=>Two().Tool(Tool(2,1,1,true)));
        });
        run("SR37 provider pause pairs each order with its completed provider tool",()=>{
            const string id="11111111111111111111111111111111";
            static TrialPauseBindings Active()
            {
                var b=Bind(Call(1,1,1,true),Call(2,1,2,false));
                b.Tool(Tool(id:id));
                return b;
            }
            var good=Active();good.Order(Order(id));good.Finish([]);
            Assert(true,"Bound multi-step order ID.");
            Reject(()=>Active().Order(Order(id,2)));
            Reject(()=>Active().Order(Order(id,seat:2)));
            Reject(()=>Active().Order(Order("22222222222222222222222222222222")));
            Reject(()=>Active().Finish([]));
            Reject(()=>good.Order(Order(id)));
        });
    }
}
