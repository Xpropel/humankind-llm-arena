using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunR290ReserveTests(Action<string,Action> run)
    {
        static EmpireCompleteHumanView Page()
        {
            var v=TacticalView(1);var b=v.Military.ActiveBattles.Single();
            b.ViewerTurn.OwnReserves=[new(){Units=[101,102,103],Reorderable=[101,102,103],EntryAvailable=true},
                new(){Units=[111],Reorderable=[111],EntryAvailable=true}];
            foreach(ulong id in new ulong[]{101,102,103,111})
                b.Report.Units.Add(new(){BattleUnitGuid=id,UnitGuid=id+50,EmpireIndex=1,IsVisibleToViewer=true,
                    IsUndeployed=true,BattleUnitState="Reserve",ViewerTurn=new()});
            return v;
        }
        RunReserveArguments297Tests(run, Page);
        static ReserveQueue Queue(EmpireCompleteHumanView v)=>v.Military.ActiveBattles.Single().ViewerTurn.OwnReserves[0];
        static Dictionary<string,string> Select(EmpireCompleteHumanView v,string op,int pos=0,ulong actor=103)
        {
            var q=TacticalRules.Select(v,99,actor,-1,op,pos);
            Assert(q!=null,"Missing original reserve selection.");
            return TacticalRules.Bind(q!,op);
        }
        run("R290 reserve loses entry permission even when the order of units is unchanged",()=>
        {
            var v=Page();var p=Select(v,TacticalRules.Deploy);
            foreach(bool? next in new bool?[]{false,null}){
                Queue(v).EntryAvailable=next;
                Assert(Queue(v).ReceiptKey()==p["target"] && TacticalRules.Resolve(v,p)==null &&
                    TacticalGuard.Resolve(v,p)==null,"The Bridge retained an unavailable deployment.");
            }
            Queue(v).EntryAvailable=true;
            Assert(TacticalGuard.Resolve(v,p)?.Unit==103,"Restored personal entry was blocked.");
        });
        run("R290 reserve rejects an actor removed from the reorderable subset",()=>
        {
            var v=Page();var p=Select(v,TacticalRules.Reorder,1);Queue(v).Reorderable.Remove(103);
            Assert(Queue(v).ReceiptKey()==p["target"] && TacticalRules.Resolve(v,p)==null &&
                TacticalGuard.Resolve(v,p)==null,"A stale reorder still bound.");
            Queue(v).Reorderable.Add(103);
            foreach(string bad in new[]{"0","3","4"}){
                p["reservePosition"]=bad;
                Assert(TacticalGuard.Resolve(v,p)==null,"Invalid or unchanged position was accepted.");
            }
        });
        run("R290 reserve permissions are independent within and across the viewer's queues",()=>
        {
            var v=Page();var enter=Select(v,TacticalRules.Deploy);
            var reorder=Select(v,TacticalRules.Reorder,1);var ally=Select(v,TacticalRules.Deploy,actor:111);
            var q=Queue(v);q.EntryAvailable=null;
            Assert(TacticalGuard.Resolve(v,reorder) is {Unit:103,ReservePosition:1} &&
                TacticalGuard.Resolve(v,ally)?.Unit==111,"A separate reserve choice was disabled.");
            q.Reorderable.Clear();q.EntryAvailable=true;
            Assert(TacticalGuard.Resolve(v,enter)?.Unit==103 && TacticalGuard.Resolve(v,reorder)==null,
                "Deploy and reorder permissions were conflated.");
        });
        run("R290 reserve keeps deployment, current turn and seat checks separate",()=>
        {
            var v=Page();var b=v.Military.ActiveBattles.Single();
            var p=Select(v,TacticalRules.Deploy);
            b.ViewerTurn.EmpireIndex=2;Assert(TacticalGuard.Resolve(v,p)==null,"Foreign seat.");
            b.ViewerTurn.EmpireIndex=1;b.ViewerTurn.CurrentTurn++;
            Assert(TacticalGuard.Resolve(v,p)==null,"Different battle turn.");
            b.ViewerTurn.CurrentTurn--;b.BattleState=b.ViewerTurn.BattleState="Deployment";
            b.ViewerTurn.DeploymentReady=false;b.Report.SimulationBattleState="Deployment";
            Assert(TacticalGuard.Select(v,99,103,-1,TacticalRules.Deploy)==null,
                "Reserve entry was authorized during initial placement.");
            Queue(v).EntryAvailable=null;
            Assert(TacticalGuard.Resolve(v,Select(v,TacticalRules.Reorder,2))?.ReservePosition==2,
                "Initial placement lost an authorized reorder.");
        });
        run("R290 reserve rejects changed order, duplicated membership and missing queues",()=>
        {
            var v=Page();var p=Select(v,TacticalRules.Reorder,1);
            Queue(v).Units=[102,101,103];
            Assert(TacticalGuard.Resolve(v,p)==null,"The ordered list changed.");
            v=Page();v.Military.ActiveBattles[0].ViewerTurn.OwnReserves[1].Units.Add(103);
            Assert(TacticalGuard.Resolve(v,p)==null,"Ambiguous participant.");
            v=Page();Queue(v).Reorderable=null!;
            Assert(TacticalGuard.Resolve(v,p)==null,"Unverified eligibility.");
            v=Page();v.Military.ActiveBattles[0].ViewerTurn.OwnReserves.Clear();
            Assert(TacticalGuard.Resolve(v,p)==null,"Missing queue.");
        });
        run("R290 reserve rechecks the same permission at final Bridge dispatch",()=>
        {
            // Resolve the new shared gate by name so the tests also compile on the old source.
            var gate=typeof(ReserveQueueChecks).GetMethod("Current");
            var v=Page();var t=v.Military.ActiveBattles.Single().ViewerTurn;
            var a=TacticalGuard.Resolve(v,Select(v,TacticalRules.Deploy));
            var b=TacticalGuard.Resolve(v,Select(v,TacticalRules.Reorder,1));
            bool Allowed(BattleCellRequest q)=>gate?.Invoke(null,[t,q]) is true;
            Assert(Allowed(a) && Allowed(b),"Missing final gate or eligible selection rejected.");
            Queue(v).EntryAvailable=false;
            Assert(!Allowed(a) && Allowed(b),"A revoked entry changed reorder permission.");
            Queue(v).EntryAvailable=true;Queue(v).Reorderable.Remove(103);
            Assert(Allowed(a) && !Allowed(b),"A revoked reorder changed entry permission.");
            t.EmpireIndex=2;
            Assert(!Allowed(a),"A live reserve from a different viewer crossed the final gate.");
            string source=V065Code("src/HumankindLLMBridge/Orders/TacticalOrders.cs");
            int start=source.IndexOf("private static bool BattleSelectionCurrent(",StringComparison.Ordinal);
            int end=source.IndexOf("internal static BattleCellResult InspectBattleCell(",StringComparison.Ordinal);
            Assert(start>=0 && end>start && source[start..end].Contains("return ReserveQueueChecks.Current(live.ViewerTurn,q);") &&
                source.Contains("stillCurrent: () =>") && source.Contains("BattleSelectionCurrent(q, out var idNow, dispatchTiles, selected)"),
                "Final reserve permission is disconnected from the pre-post check.");
        });
    }
}
