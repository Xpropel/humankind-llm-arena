using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.Orchestrator.Llm;
using System.Text.Json;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSR37Ordering(Action<string,Action> run)
    {
        static EmpireCompleteHumanView Read(){
            var v=TacticalView(2);v.Meta.IsAlive=true;v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Military.ActiveBattles[0].ViewerTurn.OwnContenderVerified=true;
            return v;
        }
        static LlmToolCall Pick(string id,int actor=88,int x=1,int battle=99)=>new()
        {
            Id=id,Name="battle_command",
            ArgumentsJson=JsonSerializer.Serialize(new{battleId=battle.ToString(),battleUnitId=actor.ToString(),action="move_unit",x,y=0})
        };
        static ToolProcessOutcome Result(EmpireCompleteHumanView v,bool unknown=false)=>
            new(!unknown,"tick",[(new(){ActionType="battle_tactical"},new(){Succeeded=true,OrderType="OrderBattleMove",
                OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
                OutcomeKind=unknown?OrderOutcomeKind.PendingOrUnverified:OrderOutcomeKind.Applied})],v,
                unknown?"PendingOrUnverified":"","military");
        run("SR37-12 manual battle tool tells the model about the same-response halt before selection",()=>
        {
            var palette=new DynamicToolPaletteSnapshot{ActiveToolNames=["battle_command"],
                OpenAiTools=[new{function=new{name="battle_command",description="old"}}]};
            EmpireTurnToolSession.OnlyManualBattleInput(palette);
            var text=JsonSerializer.SerializeToElement(palette.OpenAiTools[0]).GetProperty("function").GetProperty("description").GetString()!;
            Assert(text.Contains("one battle_command per battle per response") && text.Contains("HaltedForRefresh") &&
                text.Contains("Refresh after each order."),"The model lacks an actionable batch boundary.");
        });
        run("SR37-12 the exact unposted actor and requested target remain linked to the halted call",()=>
        {
            var v=Read();var first=Pick("item1");var rest=Pick("item2",88,2);
            var tracker=EmpireTurnToolSession.BattleCommandBatchTracker.Create([first,rest,Pick("other",88,2,100)]);
            var done=tracker.RecordOutcome(first,Result(v),v);
            var caught=tracker.TryHalt(rest,v)!;
            Assert(done.Feedback.Contains("requested battleUnitId=88 cell=(1,0)") &&
                !caught.Succeeded && caught.AuditedActions.Count==0 && caught.Feedback.Contains("requested battleUnitId=88 cell=(2,0)") &&
                caught.Feedback.Contains("was NOT sent") && caught.Feedback.Contains("Executed=[item1]") &&
                caught.Feedback.Contains("HaltedForRefresh=[item2]") && tracker.TryHalt(Pick("other",88,2,100),v)==null,
                "The second order lacks its own requested selection or crossed battles.");
            Assert(!tracker.TryHalt(Pick("other-seat",8,2),v)!.Feedback.Contains("requested battleUnitId=8 ") &&
                !tracker.TryHalt(Pick("outside",88,12),v)!.Feedback.Contains("cell=(12,"),"An unavailable selection was described as a current unit or cell.");
            v.Military.ActiveBattles[0].ViewerTurn.OwnContenderVerified=false;
            Assert(!tracker.TryHalt(Pick("unverified"),v)!.Feedback.Contains("requested battleUnitId"),"Unverified participant disclosed.");
        });
        run("SR37-12 unverified battle order stops subsequent orders without being called executed",()=>
        {
            var v=Read();var a=Pick("pa");var b=Pick("pb");
            var policy=EmpireTurnToolSession.BattleCommandBatchTracker.Create([a,b]);
            var why=policy.RecordOutcome(a,Result(v,true),v);
            var next=policy.TryHalt(b,v)!;
            Assert(!why.Succeeded && why.Feedback.Contains("BattleBatch: PendingOrUnverified") &&
                !why.Feedback.Contains("Executed=[pa]") && next.AuditedActions.Count==0 &&
                next.Feedback.Contains("Executed=[none]") && next.Feedback.Contains("PendingOrUnverified=[pa]") &&
                !next.Feedback.Contains("Rejected=[pa]"),"Pending is not an execution receipt.");
        });
    }
}
