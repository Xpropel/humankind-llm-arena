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
    }
}
