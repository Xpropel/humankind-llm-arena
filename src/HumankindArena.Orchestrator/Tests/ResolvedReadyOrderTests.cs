using HumankindLLMBridge;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunResolvedReadyOrderTests(Action<string,Action> run)
    {
        run("Resolved ready orders preserve the exact player post and reject a second equal object",()=>
        {
            // String values let the test distinguish equality from object identity
            // without linking the offline host to a game assembly.
            object sent=new string('x',3);
            object adjacent=new string('x',3);
            Assert(sent.Equals(adjacent) && !ReferenceEquals(sent,adjacent),"Invalid reference control.");
            var scope=new MatchSnapshotLifetime("same-game");
            var controlled=new HashSet<int>{0,2};
            bool Block(object order,object? active,int seat,int? living) =>
                ReadyOrderScope.Blocks<string>(order,active,seat,living,controlled,true,true,true,scope,scope.CacheKey,scope.GameId);
            Assert(!Block(sent,sent,0,0) && Block(adjacent,sent,0,0) && Block(sent,null,0,0),
                "A distinct order inherited the bridge's in-flight authorization or a legitimate post was lost.");
            Assert(Block(adjacent,null,2,2) && !Block(adjacent,null,1,1) && !Block(adjacent,null,-1,-1) &&
                !Block(new object(),null,0,0) && !Block(adjacent,null,0,null) && !Block(adjacent,null,2,0),
                "A different native seat, unrelated order or missing live target was blocked.");
        });

        run("Resolved ready protection ends with the bound load and a held spectator session",()=>
        {
            var first=new MatchSnapshotLifetime("same-game");
            var reloaded=new MatchSnapshotLifetime("same-game");
            var controlled=new HashSet<int>{0};
            bool Block(MatchSnapshotLifetime? scope,bool enabled=true,bool hold=true,bool automated=true,
                string game="same-game")=>ReadyOrderScope.Blocks<string>("test",null,0,0,controlled,enabled,
                    hold,automated,scope,first.CacheKey,game);
            Assert(Block(first) && !Block(null) && !Block(reloaded) && !Block(first,game:"other") &&
                !Block(first,enabled:false) && !Block(first,hold:false) && !Block(first,automated:false),
                "An idle, reloaded or ordinary session inherited the turn barrier.");
            first.Close();
            Assert(!Block(first),"A closed sandbox intercepted a new order.");
        });

        run("Resolved post binding uses the original target and preserves the tracked end-turn path",()=>
        {
            const string dir="src/HumankindLLMBridge/";
            var local=V065Code(dir+"ResolvedReadyOrder.cs");
            var barrier=V065Code(dir+"LlmTurnBarrierController.cs");
            var post=V065Code(dir+"Orders/OrderExecutorCore.cs");
            Assert(local.Contains("Prefix(Order __0,int __1)") &&
                local.Contains("ReadyOrderScope.Blocks<OrderEmpireReady>(__0,inFlightPlayerOrder,__1,livingSeat") &&
                local.Contains("!empire.IsAlive") && local.Contains("!SandboxManager.IsStarted") &&
                local.Contains("!ReferenceEquals(scope,SnapshotSyncHook.ObservedBattleScope)") &&
                !local.Contains("LocalEmpire") && !local.Contains("PostAndTrackOrder("),
                "The resolved-target hook must use the real seat and leave tracked tickets alone.");
            int begin=post.IndexOf("BeginPlayerOrder(order)",StringComparison.Ordinal);
            int send=post.IndexOf("SandboxManager.PostAndTrackOrder(order, empireIndex)",StringComparison.Ordinal);
            int end=post.IndexOf("finally { LlmTurnBarrierController.EndPlayerOrder();",StringComparison.Ordinal);
            Assert(begin>=0 && begin<send && send<end && barrier.Contains("[ThreadStatic] private static Order inFlightPlayerOrder") &&
                barrier.Contains("_resolvedReadyLoad = _enabled && _holdTurnUntilLlmReady") &&
                V065Code(dir+"ScenarioPreparation.cs").Contains("_resolvedReadyLoad = scope;") &&
                V065Code("tools/BindingVerifier/DynamicBindings.cs").Contains("VerifyResolvedReadyBinding("),
                "The identity, load reservation, or independent binding verification was bypassed.");
        });

        run("Manual ready requires exactly one live observation for the submitting seat",()=>
        {
            static Tuple<int,bool?> Row(int id,bool? alive)=>Tuple.Create(id,alive);
            static string? Check(int seat,params Tuple<int,bool?>[] rows)=>
                ManualReadyCheck.Life(rows,seat,x=>x.Item1,x=>x.Item2);
            var live=Row(0,true);
            var dead=Row(0,false);
            var other=Row(1,true);
            Assert(Check(0,other,live)==null && Check(1,dead,other)==null &&
                Check(0,live,Row(1,null))==null,"A valid player was rejected due to row order or a different seat.");
            Assert(Check(0,other,dead)=="PlayerTurnUnavailable" &&
                Check(0,Row(0,null))=="SnapshotUnavailable" && Check(0,other)=="SnapshotUnavailable" &&
                Check(0)=="SnapshotUnavailable" && Check(0,null!,other)=="SnapshotUnavailable" &&
                Check(-1,Row(-1,true))=="SnapshotUnavailable" && Check(1,other)=="SnapshotUnavailable" &&
                Check(0,live,live)=="SnapshotUnavailable" && Check(0,dead,live)=="SnapshotUnavailable" &&
                Check(0,live,dead)=="SnapshotUnavailable" &&
                ManualReadyCheck.Life<Tuple<int,bool?>>(null!,0,x=>x.Item1,x=>x.Item2)=="SnapshotUnavailable",
                "A missing, ambiguous or eliminated player reached manual readiness.");
        });

        run("Manual ready binds both reservations to the current turn and cannot fall back to ordinary play",()=>
        {
            var first=new MatchSnapshotLifetime("same-game");
            var later=new MatchSnapshotLifetime("same-game");
            var key=first.CacheKey;
            ReadyLifeMode Mode(string hold,string tactical,bool reserved=true,int? turn=17,bool manual=true)=>
                ManualReadyCheck.Mode(manual,reserved,17,turn,key,hold,tactical);
            var initial=Mode(key,key);
            var ordinary=Mode("","",false,null,false);
            Assert(initial==ReadyLifeMode.Manual && ordinary==ReadyLifeMode.Ordinary &&
                ManualReadyCheck.Gate(initial,initial)==null && ManualReadyCheck.Gate(ordinary,ordinary)==null &&
                ManualReadyCheck.Gate(ReadyLifeMode.Busy,initial)=="SnapshotUnavailable" &&
                ManualReadyCheck.Gate((ReadyLifeMode)99,(ReadyLifeMode)99)=="SnapshotUnavailable" &&
                ManualReadyCheck.Gate(initial,ordinary)=="SnapshotUnavailable" &&
                ManualReadyCheck.Gate(ordinary,initial)=="SnapshotUnavailable",
                "A changed manual reservation fell through to a different dispatch path.");
            foreach (var invalid in new[]{Mode(later.CacheKey,key),Mode(key,later.CacheKey),
                Mode(key,key,false),Mode(key,key,true,null),Mode(key,key,true,18),Mode("",""),
                ManualReadyCheck.Mode(true,true,17,17,"","",""),ManualReadyCheck.Mode(true,true,-1,-1,key,key,key)})
                Assert(invalid==ReadyLifeMode.Unbound &&
                    ManualReadyCheck.Gate(initial,invalid)=="SnapshotUnavailable" &&
                    ManualReadyCheck.Gate(invalid,initial)=="SnapshotUnavailable" &&
                    ManualReadyCheck.Gate(invalid,invalid)=="SnapshotUnavailable",
                    "A stale, incomplete or changed reservation admitted an order.");
        });

        run("Manual ready checks life after contention and never revisits an admitted ticket",()=>
        {
            foreach (bool? finalLife in new bool?[]{false,null,true})
            {
                bool? alive=true;
                int checks=0,posts=0;
                var window=new DispatchWindow(5000);
                var runOnce=window.Run(()=>
                {
                    var mode=++checks==1 ? ReadyLifeMode.Busy : ReadyLifeMode.Manual;
                    string? issue=ManualReadyCheck.Gate(ReadyLifeMode.Manual,mode);
                    if (issue!=null)return issue;
                    return ManualReadyCheck.Life(new[]{new {Seat=0,Alive=alive}},0,x=>x.Seat,x=>x.Alive);
                },()=>{posts++;alive=false;});
                Assert(runOnce.MoveNext() && posts==0 && checks==1,"A busy observation dispatched a ready order.");
                alive=finalLife;
                string? expected=finalLife==true ? null : finalLife==false ? "PlayerTurnUnavailable" : "SnapshotUnavailable";
                Assert(!runOnce.MoveNext() && !runOnce.MoveNext() &&
                    !window.Run(()=>null,()=>posts++).MoveNext() && window.Wait()==DispatchWindow.Result.Finished &&
                    window.Error==null && window.Refusal==expected && checks==2 && posts==(finalLife==true ? 1 : 0),
                    "A stale life reading caused a post, a valid ticket was lost, or dispatch repeated.");
            }
        });

        run("Manual ready uses the existing main-thread review before the sole tracked post",()=>
        {
            const string dir="src/HumankindLLMBridge/Orders/";
            string core=V065Code(dir+"OrderExecutorCore.cs");
            string guard=V065Code(dir+"ManualReadyLife.cs");
            Assert(core.Contains("new OrderEmpireReady(), stillCurrent:ReadyLifeReview(empireIndex,currentTurn,scope)") &&
                core.Contains("if (stillCurrent!=null && !stillCurrent())") &&
                core.Contains("window.Run(CheckCurrent,PostOnce)") &&
                core.Contains("if (markedReady) LlmTurnBarrierController.RecordAcceptedReady(empireIndex, currentTurn, scope);"),
                "The ready life review was detached from end_turn or ticket accounting.");
            Assert(guard.Contains("_manualBattles && _enabled") && guard.Contains("ReserveBattleInputLocked(seat)") &&
                guard.Contains("Monitor.TryEnter(BarrierLock)") && guard.Contains("insideOrderCheck && Bound()") &&
                guard.Contains("CityRead.Locked(Living) && Bound()") && guard.Contains("scope.LoadId==load") &&
                guard.Contains("ReferenceEquals(scope,SnapshotSyncHook.ObservedScope)") &&
                guard.Contains("scope.Matches(SandboxAccess.GameId)") && guard.Contains("game.Turn!=turn") &&
                guard.Contains("ManualReadyCheck.Life(roster,seat,e=>e.EmpireIndex,e=>e.IsAlive)") &&
                guard.Contains("ReferenceEquals(game,AISnapshots.Game)") &&
                !guard.Contains("PostAndTrackOrder(") && !guard.Contains("BeginPlayerOrder(") &&
                !guard.Contains("RecordAcceptedReady(") && !guard.Contains("AuthorizedEndTurnEmpires"),
                "A stale, unprotected or independently submitted manual ready order was possible.");
        });
    }
}
