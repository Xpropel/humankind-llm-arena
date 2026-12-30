using HumankindLLMBridge;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunR288RouteDispatchTests(Action<string,Action> run)
    {
        static RouteDispatchSelection? Cancel(int at=0,int goal=8,int frame=15,int turn=3,
            ulong empire=77,int seat=1,int size=10,ulong[]? units=null,ulong id=41) =>
            RouteDispatchSelection.Capture(seat,turn,empire,frame,size,new[]{id},null,
                new[]{(seat,id,at,goal,units??new ulong[]{11,12})});

        static RouteDispatchSelection? Group(int secondGoal=0,ulong secondUnit=13,
            bool reversed=false,int secondAt=7) =>
            RouteDispatchSelection.Capture(1,3,77,15,10,new ulong[]{41,42},new[]{0,7},
                reversed
                    ? new[]{(1,42UL,secondAt,secondGoal,new[]{secondUnit}),(1,41UL,0,8,new ulong[]{12,11})}
                    : new[]{(1,41UL,0,8,new ulong[]{11,12}),(1,42UL,secondAt,secondGoal,new[]{secondUnit})});

        run("R288 route dispatch freezes an owned formation including origin zero and a valid zero destination",()=>
        {
            var members=new ulong[]{11,12};
            var initial=Cancel(units:members)!;
            members[0]=19;
            Assert(initial.Matches(Cancel(frame:16,units:new ulong[]{12,11})) &&
                !initial.Matches(Cancel(units:members)) && !initial.Matches(Cancel(goal:7)) &&
                !initial.Matches(Cancel(at:1)) && !initial.Matches(Cancel(id:42)),
                "A position, order target or roster changed under the first reading.");
            var zero=Cancel(at:6,goal:0)!;
            Assert(zero.Matches(Cancel(at:6,goal:0)) && !zero.Matches(Cancel(at:6,goal:1)) &&
                Group()!.Matches(Group(reversed:true)), "Zero is a real tile and order within a roster is irrelevant.");
        });

        run("R288 route dispatch rejects unavailable, ambiguous, stale and cross-seat route snapshots",()=>
        {
            var initial=Cancel()!;
            foreach(var invalid in new[]{Cancel(at:-1),Cancel(goal:-1),Cancel(at:10),Cancel(goal:10),
                Cancel(frame:-1),Cancel(turn:-1),Cancel(empire:0),Cancel(seat:-1),Cancel(size:0),
                Cancel(id:0),Cancel(units:Array.Empty<ulong>()),Cancel(units:new ulong[]{11,0}),
                Cancel(units:new ulong[]{11,11}),Group(secondUnit:11),Group(secondAt:8)})
                Assert(invalid==null,"An unknown, duplicate or out-of-range value was admitted.");
            foreach(var changed in new[]{Cancel(frame:14),Cancel(turn:4),Cancel(empire:78),Cancel(seat:2),
                Cancel(size:11),Group(),null})
                Assert(!initial.Matches(changed),"A different reading was accepted under the original scope.");
        });

        run("R288 route dispatch requires unique selection and exact per-army bindings",()=>
        {
            var a=(1,41UL,0,8,new ulong[]{11,12});
            var b=(1,42UL,7,0,new ulong[]{13});
            var ids=new ulong[]{41,42};
            static RouteDispatchSelection? Read(ulong[]? keys,int[]? origins,
                params (int,ulong,int,int,ulong[])[] rows) =>
                RouteDispatchSelection.Capture(1,3,77,15,10,keys,origins,rows);
            var from=new[]{0,7};
            Assert(Read(ids,from,a,b)!=null && Read(ids,null,a,b)==null &&
                Read(null,null,a)==null && Read(Array.Empty<ulong>(),Array.Empty<int>())==null &&
                Read(ids,new[]{0},a,b)==null && Read(ids,new[]{7,0},a,b)==null &&
                Read(new ulong[]{41,41},from,a,b)==null && Read(ids,from,a)==null &&
                Read(ids,from,a,a,b)==null && Read(ids,from,a,(2,42UL,7,0,new ulong[]{13}))==null &&
                Read(ids,from,a,(1,43UL,7,0,new ulong[]{13}))==null &&
                Read(ids,from,a,(1,42UL,7,0,null!))==null,
                "Invalid member, origin, seat or selected actor set.");
            var singleton=Read(new ulong[]{41},new[]{0},a)!;
            Assert(!Cancel()!.Matches(singleton) && !singleton.Matches(Cancel()) &&
                !singleton.Observe(new(),41,0,2,true,false),"Single-army continuation was confused with cancellation.");
        });

        run("R288 route dispatch permits cancellation when only another army can continue",()=>
        {
            var selected=Cancel()!;
            var seen=new HashSet<ulong>();
            Assert(selected.Observe(seen,42,7,1,true,true) && !selected.Complete(seen) &&
                selected.Observe(seen,41,0,2,true,false) && selected.Complete(seen) &&
                !selected.Observe(seen,41,0,2,true,false),
                "An eligible neighbor blocked cancellation, or a repeated selected UI entry passed.");
            Assert(!selected.Observe(new(),41,0,2,false,true) &&
                !selected.Observe(new(),41,1,2,true,true) &&
                !selected.Observe(new(),41,0,1,true,false) &&
                selected.Observe(new(),41,0,2,true,true),
                "Cancellation must bind the active actor, tile and count without requiring continuation.");
        });

        run("R288 route dispatch covers all and only the current furtherable armies",()=>
        {
            var group=Group()!;
            var seen=new HashSet<ulong>();
            Assert(group.Observe(seen,42,7,1,true,true) && !group.Complete(seen) &&
                group.Observe(seen,41,0,2,true,true) && group.Complete(seen) &&
                group.Observe(seen,43,5,1,true,false) && !group.Observe(seen,43,5,1,true,true) &&
                !group.Observe(seen,42,7,1,true,true),"Lost, extra or repeated furtherable row.");
            Assert(!group.Observe(new(),41,0,2,false,true) && !group.Observe(new(),41,0,2,true,false) &&
                !group.Observe(new(),42,0,1,true,true) &&
                !group.Matches(Group(secondGoal:9)) && !group.Matches(Group(secondUnit:14)),
                "One changed route must veto the entire native group.");
        });

        run("R288 route dispatch compares live rosters by identity and position, not count alone",()=>
        {
            var s=Group()!;
            Assert(s.HasRoster(41,0,new ulong[]{12,11}) && s.HasRoster(42,7,new ulong[]{13}) &&
                !s.HasRoster(41,0,new ulong[]{12,13}) && !s.HasRoster(41,0,new ulong[]{11,11}) &&
                !s.HasRoster(41,0,new ulong[]{11,12,12}) && !s.HasRoster(41,0,new ulong[]{11}) &&
                !s.HasRoster(41,0,new ulong[]{11,0}) && !s.HasRoster(41,0,null) &&
                !s.HasRoster(41,7,new ulong[]{11,12}) && !s.HasRoster(43,7,new ulong[]{13}),
                "A changed or unknown live roster passed.");
        });

        run("R288 route dispatch never rebases after contention or posts an order twice",()=>
        {
            foreach(bool group in new[]{false,true})
            foreach(string change in new[]{"stable","destination","roster","missing"})
            {
                int checks=0,posts=0;
                var first=(group ? Group() : Cancel())!;
                var last=change switch
                {
                    "stable"=>group ? Group(reversed:true) : Cancel(frame:16),
                    "destination"=>group ? Group(secondGoal:9) : Cancel(goal:9),
                    "roster"=>group ? Group(secondUnit:14) : Cancel(units:new ulong[]{11,14}),
                    _=>null
                };
                string? Review()
                {
                    if(++checks==1)return "SnapshotBusy";
                    if(last==null)return "SnapshotUnavailable";
                    return first.Matches(last) ? null : "SelectionUnconfirmed";
                }
                var w=new DispatchWindow(5000,6000);
                var it=w.Run(Review,()=>posts++);
                string? expected=change=="stable" ? null :
                    change=="missing" ? "SnapshotUnavailable" : "SelectionUnconfirmed";
                Assert(it.MoveNext() && it.Current==null && checks==1 && posts==0 &&
                    !it.MoveNext() && !it.MoveNext() && !w.Run(Review,()=>posts++).MoveNext() &&
                    checks==2 && posts==(expected==null ? 1 : 0) && w.Refusal==expected &&
                    w.Wait()==DispatchWindow.Result.Finished && w.Error==null,
                    "The dispatch window changed its initial reading or replayed the order.");
            }
        });

        run("R288 route dispatch cannot post a valid reading after the original deadline",()=>
        {
            int posts=0,reviews=0;
            var selected=Cancel()!;
            var w=new DispatchWindow(0,5000);
            var it=w.Run(()=>{reviews++;return selected.Matches(Cancel()) ? null : "SelectionUnconfirmed";},
                ()=>posts++);
            Assert(w.Wait()==DispatchWindow.Result.NotSent && !it.MoveNext() && w.Refusal=="DispatchExpired" &&
                posts==0 && reviews==0,"Late Unity resume sent an expired route order.");
        });
    }
}
