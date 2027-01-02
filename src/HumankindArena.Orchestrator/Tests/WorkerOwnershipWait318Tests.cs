using System.Globalization;
using HumankindArena.Orchestrator.Tools;
using HumankindLLMBridge;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunWorkerOwnershipWait318Tests(Action<string,Action> run)
    {
        const string action="adjust_workplace_population";
        static Dictionary<string,string> Input()=>new(StringComparer.OrdinalIgnoreCase)
        {
            ["settlementGuid"]="61",["workplace"]="Food",["toWorkplace"]="Science",["delta"]="2"
        };

        run("R318 the worker wait accepts the translated fields for all distinct workplace pairs",()=>{
            var view=Batch2BaseView();
            var city=view.Settlements[0].SettlementGuid.ToString(CultureInfo.InvariantCulture);
            var jobs=new[]{"Food","Industry","Money","Science"};
            foreach(string from in jobs)
            foreach(string to in jobs)
            foreach(string amount in new[]{"1","3"})
            {
                if (from==to)continue;
                var (error,cmd)=SimulationOrderToolHandler.TranslateToBridgeCommand("sample","city_workers",
                    new(){["cityId"]=city,["job"]=from,["toJob"]=to,["delta"]=amount},view);
                Assert(error==null && cmd!=null && cmd.ActionType==action && cmd.Parameters.Count==4 &&
                    CityOwnershipWait.Candidate(cmd.ActionType,cmd.Parameters) &&
                    cmd.Parameters["settlementGuid"]==city && cmd.Parameters["delta"]==amount &&
                    cmd.Parameters["workplace"]==from && cmd.Parameters["toWorkplace"]==to,
                    "A normal transfer lost its admission or the transfer was rewritten.");
            }
        });

        run("R318 the worker wait declines aliases, extra fields, ambiguous jobs and noncanonical numbers",()=>{
            static bool Eligible(Dictionary<string,string> p)=>CityOwnershipWait.Candidate("adjust_workplace_population",p);
            Assert(!Eligible(null!),"Missing transfer parameters.");
            foreach(string key in Input().Keys)
            {
                var p=Input();
                string value=p[key];
                p.Remove(key);
                Assert(!Eligible(p),"Missing field gained extra time.");
                p.Add(key.ToUpperInvariant(),value);
                Assert(!Eligible(p),"Case-insensitive lookup hid a noncanonical key.");
            }
            foreach(string key in new[]{"cityId","tileIndex","review","enabled"})
            {
                var p=Input();p.Add(key,"1");
                Assert(!Eligible(p),"An extra field gained extra time.");
            }
            foreach(string key in new[]{"settlementGuid","delta"})
            foreach(string value in new[]{"","0","00","01","+1","-1","1 "," 1","1.0","1\0","18446744073709551616"})
            {
                var p=Input();p[key]=value;
                Assert(!Eligible(p),"An invalid number gained extra time.");
            }
            var huge=Input();huge["delta"]="2147483648";
            Assert(!Eligible(huge),"An oversized worker count gained extra time.");
            foreach(string key in new[]{"workplace","toWorkplace"})
            foreach(string value in new[]{"","food","Farmers","Count","0","Food ","Unknown"})
            {
                var p=Input();p[key]=value;
                Assert(!Eligible(p),"A noncanonical job gained extra time.");
            }
            var same=Input();same["toWorkplace"]=same["workplace"];
            Assert(!Eligible(same),"The two jobs were identical.");
            foreach(string type in new[]{"city_workers",action.ToUpperInvariant(),action+" ","set_assignment_policy",
                "enqueue_construction","buyout_available_construction","move_army"})
                Assert(!CityOwnershipWait.Candidate(type,Input()),"A different action received this wait.");
        });

        run("R318 a worker admission charges the original queue and rejects expired or superseded reads",()=>{
            foreach(string mode in new[]{"live","late","expired","lost scope","new mutex"})
            {
                var mutex=new object();
                object current=mutex;
                long now=mode=="expired"?5000:4950;
                bool valid=true,taken=false;
                int attempts=0;
                void Acquire(object target,int ms,ref bool locked)
                {
                    Assert(ms==50 && ++attempts==1 && ReferenceEquals(mutex,target) && !locked,
                        "The read received a new deadline or another mutex.");
                    now+=mode=="late"?50:49;
                    Monitor.TryEnter(target,0,ref locked);
                    if (mode=="lost scope")valid=false;
                    if (mode=="new mutex")current=new object();
                }
                try
                {
                    bool admitted=CityOwnershipWait.Candidate(action,Input()) &&
                        CityOwnershipWait.Extend(mutex,()=>current,()=>valid,()=>now,Acquire,ref taken);
                    Assert(admitted==(mode=="live") && attempts==(mode=="expired"?0:1) &&
                        taken==(mode!="expired") && taken==Monitor.IsEntered(mutex),
                        "A late or foreign observation gained admission.");
                }
                finally { if (taken) Monitor.Exit(mutex); }
                Assert(!Monitor.IsEntered(mutex),"The original owner did not release its read lock.");
            }
        });

        static Tuple<ulong,int?,bool> City(ulong guid,int? owner,bool city=true)=>new(guid,owner,city);
        static bool Selected(Tuple<ulong,int?,bool>[] rows)=>
            CityOwnershipWait.UniqueWorkerCity(rows,1,61,c=>c.Item1,c=>c.Item2,c=>c.Item3);

        run("R318 an extended worker read requires a unique city with a known matching owner",()=>{
            var own=City(61,1);
            Assert(Selected([null!,City(72,0,false),own]) && !Selected(null!) && !Selected([]) &&
                !Selected([City(72,1)]) && !Selected([City(61,null)]) && !Selected([City(61,0)]) &&
                !Selected([City(61,1,false)]) && !Selected([own,City(61,1)]) &&
                !Selected([City(61,0),own]) && !Selected([own,City(61,1,false)]),
                "The extended transfer matched a stale, missing, duplicate or foreign city.");
        });

        run("R318 after contention a changed worker selection or life row cannot reach the post",()=>{
            foreach(string mode in new[]{"live","transferred","changed status","duplicate city","next turn",
                "dead","unknown","duplicate","missing"})
            {
                var gate=new DispatchWindow(2500,14000);
                var mutex=new object();
                int reviews=0,posts=0,lifeReads=0;
                static Tuple<int,bool?> Row(int seat,bool? alive)=>new(seat,alive);
                var rows=new[]{Row(0,true),Row(1,true)};
                var cities=new[]{City(61,1)};
                string? Review()
                {
                    if (++reviews==1)return "SnapshotBusy";
                    lock(mutex)
                    {
                        if (mode=="next turn" || !Selected(cities))return "SelectionUnconfirmed";
                        lifeReads++;
                        return ManualReadyCheck.Life(rows,1,r=>r.Item1,r=>r.Item2);
                    }
                }
                void Post()
                {
                    Assert(!Monitor.IsEntered(mutex),"The worker review lock crossed into the native post.");
                    posts++;
                }
                var runOrder=gate.Run(Review,Post);
                Assert(runOrder.MoveNext() && posts==0,"A busy frame submitted an order.");
                cities=mode switch
                {
                    "transferred"=>[City(61,0)],
                    "changed status"=>[City(61,1,false)],
                    "duplicate city"=>[City(61,1),City(61,1)],
                    _=>[City(61,1)]
                };
                rows=mode switch
                {
                    "dead"=>[Row(1,false),Row(0,true)],
                    "unknown"=>[Row(1,null),Row(0,true)],
                    "missing"=>[Row(2,true),Row(0,true)],
                    "duplicate"=>[Row(1,true),Row(1,true)],
                    _=>[Row(1,true),Row(0,false)]
                };
                string? reason=mode switch
                {
                    "live"=>null,
                    "dead"=>"PlayerTurnUnavailable",
                    "transferred" or "changed status" or "duplicate city" or "next turn"=>"SelectionUnconfirmed",
                    _=>"SnapshotUnavailable"
                };
                Assert(!runOrder.MoveNext() && !gate.Run(Review,Post).MoveNext() &&
                    gate.Wait()==DispatchWindow.Result.Finished && gate.Error==null && gate.Refusal==reason &&
                    lifeReads==(reason=="SelectionUnconfirmed"?0:1) &&
                    reviews==2 && posts==(mode=="live"?1:0),"Changed selection, missing life recheck or double post.");
            }
        });

        // The offline suite cannot load the game's order classes. Bind the tested
        // monitor and dispatch helpers to the worker branch in the shipped source.
        run("R318 only a single worker command can extend ownership and both final checks share its read lock",()=>{
            static string Source(string file)=>string.Concat(V065Code("src/HumankindLLMBridge/Orders/"+file)
                .Where(c=>!char.IsWhiteSpace(c)));
            string guard=Source("OrderExecutor.Ownership.cs"),core=Source("OrderExecutorCore.cs");
            int match=guard.IndexOf("(key==adjust_workplace_population&&activeCommand?.SingleOrderClock!=null&&"+
                "CityOwnershipWait.Candidate(actionType,p))",StringComparison.Ordinal);
            int first=guard.IndexOf("Monitor.TryEnter(mutex,1200,reftaken);",StringComparison.Ordinal);
            int extend=guard.IndexOf("if(!taken&&city&&!TryExtendCityRead(",StringComparison.Ordinal);
            Assert(match>=0 && first>match && extend>first &&
                core.Contains("if(request.Commands.Count==1&&!string.IsNullOrWhiteSpace(cmd.ActionId))"+
                    "currentCommand.SingleOrderClock=BridgeHttpServer.ActiveOrderClock;") &&
                core.Contains("window.Run(CheckCurrent,PostOnce)"),
                "A batch or an already acquired read could take the extended path.");
            string source=Source("SettlementAndEconomyOrders.cs");
            const string start="caseadjust_workplace_population:{";
            int begin=source.IndexOf(start,StringComparison.Ordinal);
            int end=source.IndexOf("}caseinvest_resource_deposit:",StringComparison.Ordinal);
            Assert(begin>=0 && end>begin && begin==source.LastIndexOf(start,StringComparison.Ordinal),
                "No unique worker order branch.");
            string branch=source[begin..end];
            int capture=branch.IndexOf("varlifeAtDispatch=activeCommand?.ExtendedCityLife;",StringComparison.Ordinal);
            const string post="PostAndWaitOrder(";
            int send=branch.IndexOf(post,StringComparison.Ordinal);
            Assert(capture>=0 && send>capture && send==branch.LastIndexOf(post,StringComparison.Ordinal) &&
                !branch[send..].Contains("activeCommand") && branch.Contains("newOrderMoveWorkplacePopulation{") &&
                branch.Contains("PopulationDiff=checked((uint)delta)},stillCurrent:()=>CityRead.Locked(()=>"+
                    "AISnapshots.Game?.Turn==currentTurn&&(lifeAtDispatch==null?IsOwnSettlementGuid(empireIndex,settlementGuid):"+
                    "CityOwnershipWait.UniqueWorkerCity(FindMajorEmpire(empireIndex)?.Settlements,"+
                    "empireIndex,settlementGuid,c=>(ulong)c.SimulationEntityGUID,"+
                    "c=>c.Empire?.EmpireIndex,c=>c.SettlementStatus==SettlementStatuses.City)&&lifeAtDispatch())));"),
                "The worker post was repeated or its final checks no longer share the original lock.");
        });
    }
}
