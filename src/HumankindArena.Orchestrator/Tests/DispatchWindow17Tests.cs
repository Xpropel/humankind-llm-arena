using HumankindLLMBridge;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunDispatchWindow17Tests(Action<string,Action> Run)
    {
        Run("Busy snapshots yield a frame and recheck the same selection before the only post",()=>
        {
            int checks=0,posts=0;
            var w=new DispatchWindow(5000);
            var run=w.Run(()=>++checks<3 ? "SnapshotBusy" : null,()=>++posts);
            Assert(run.MoveNext() && run.Current==null && posts==0 && checks==1,"Busy selection reached the engine.");
            Assert(run.MoveNext() && posts==0 && checks==2,"A busy lock spun inside one frame.");
            Assert(!run.MoveNext() && !run.MoveNext() && !w.Run(()=>null,()=>++posts).MoveNext() &&
                posts==1 && checks==3 && w.Wait()==DispatchWindow.Result.Finished &&
                w.Error==null && w.Refusal==null,"Repeated dispatch or missing native call.");
        });
        Run("19 only an actual busy observation can extend a selection review before dispatch",()=>
        {
            int posts=0;
            foreach (string? next in new string?[]{null,"ReviewedTermsChanged"})
            {
                int checks=0;
                var window=new DispatchWindow(150,3000);
                var run=window.Run(()=>++checks==1?"SnapshotBusy":next,()=>posts++);
                Assert(run.MoveNext(),"No busy signal.");
                Thread.Sleep(170);
                Assert(!run.MoveNext() && window.Wait()==DispatchWindow.Result.Finished &&
                    window.Refusal==next && posts==1 && checks==2,"Busy wait changed selection or duplicated an order.");
            }
            var expired=new DispatchWindow(0,3000);
            Assert(!expired.Run(()=>null,()=>posts++).MoveNext() && posts==1,"An unstarted command gained time.");
        });
        Run("Changing the seat scope or the offer during contention ends dispatch without an order",()=>
        {
            foreach(string changed in new[]{"PlayerTurnUnavailable","SelectionUnconfirmed",
                "SnapshotUnavailable","TradeReviewChanged","ReviewedTermsChanged"})
            {
                int checks=0,posts=0;
                var w=new DispatchWindow(5000);
                var run=w.Run(()=>++checks==1 ? "SnapshotBusy" : changed,()=>++posts);
                Assert(run.MoveNext() && !run.MoveNext() && !run.MoveNext() &&
                    w.Wait()==DispatchWindow.Result.Finished && w.Refusal==changed && checks==2 && posts==0,
                    "Refused review escaped "+changed);
            }
        });
        Run("A cancelled dispatch cannot post when Unity later resumes its iterator",()=>
        {
            int checks=0,posts=0;
            var w=new DispatchWindow(0);
            var run=w.Run(()=>{checks++;return null;},()=>++posts);
            Assert(w.Wait()==DispatchWindow.Result.NotSent && w.Refusal=="DispatchExpired" &&
                !run.MoveNext() && posts==0 && checks==0,"Late frame submitted an expired request.");
            var busy=new DispatchWindow(150);
            run=busy.Run(()=>++checks==1 ? "SnapshotBusy" : null,()=>++posts);
            Assert(run.MoveNext() && busy.Wait()==DispatchWindow.Result.NotSent &&
                busy.Refusal=="SnapshotBusy" && !run.MoveNext() && posts==0 && checks==1,
                "A timed out snapshot could still send a late order.");
        });
        Run("A timeout while checking has a different outcome from a timeout inside the native call",()=>
        {
            foreach(bool inGame in new[]{false,true})
            {
                int posts=0;
                var w=new DispatchWindow(300);
                using var reached=new ManualResetEventSlim();
                using var proceed=new ManualResetEventSlim();
                void Pause(){reached.Set();proceed.Wait(5000);}
                var run=w.Run(()=>{if(!inGame)Pause();return null;},()=>{++posts;if(inGame)Pause();});
                var worker=new Thread(()=>run.MoveNext()){IsBackground=true};
                worker.Start();
                try
                {
                    Assert(reached.Wait(3000),"Dispatch did not reach the intended phase.");
                    Assert(w.Wait()==(inGame ? DispatchWindow.Result.InFlight : DispatchWindow.Result.NotSent),
                        "A potentially posted order was misreported.");
                }
                finally { proceed.Set();worker.Join(3000); }
                Assert(posts==(inGame ? 1:0) && !run.MoveNext(),"A late or duplicate order was sent.");
            }
        });
        Run("Exceptions in selection or native dispatch never trigger another attempt",()=>
        {
            foreach(bool inGame in new[]{false,true})
            {
                int posts=0;
                var w=new DispatchWindow(5000);
                var error=new InvalidOperationException("fixture");
                var run=w.Run(()=>inGame ? null : throw error,()=>{++posts;throw error;});
                Assert(!run.MoveNext() && !run.MoveNext() && w.Wait()==DispatchWindow.Result.Finished &&
                    ReferenceEquals(error,w.Error) && posts==(inGame?1:0),"Failure changed order cardinality.");
            }
        });
    }
}
