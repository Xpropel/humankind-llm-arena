using HumankindLLMBridge;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunCityOwnershipWait311Tests(Action<string,Action> run)
    {
        // Synthetic time and a private monitor only. Tests do not sleep or run a game thread.
        const string purchase="buyout_available_construction",enqueue="enqueue_construction";
        static Dictionary<string,string> Args(bool buy,bool tile)
        {
            var p=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase)
            {
                ["settlementGuid"]="61",["constructibleName"]="Example",
                [buy?"currency":"atTop"]=buy?"Money":"false"
            };
            if (tile)p.Add("tileIndex","0");
            return p;
        }

        run("R311 ownership wait is restricted to the two ordinary city request shapes",()=>{
            foreach (bool buy in new[]{true,false})
            foreach (bool tile in new[]{true,false})
            {
                string type=buy?purchase:enqueue;
                var p=Args(buy,tile);
                Assert(CityOwnershipWait.Candidate(type,p),"Ordinary selection lost its budget.");
                foreach (var other in new[]{"buyout_construction","remove_construction","reorder_construction",
                    "start_empire_wide_construction","participate_shared_project","battle_tactical","move_army",
                    "fly_squadron","end_turn",type.ToUpperInvariant(),buy?enqueue:purchase})
                    Assert(!CityOwnershipWait.Candidate(other,p),"Unrelated dispatch received another wait: "+other);
                foreach(var edit in new Action<Dictionary<string,string>>[]{
                    a=>a["settlementGuid"]="0",a=>a["settlementGuid"]="061",a=>a["settlementGuid"]="-1",
                    a=>a.Remove("settlementGuid"),a=>a["constructibleName"]=" ",a=>a["tileIndex"]="-1",
                    a=>a["review"]="fixture",a=>a["other"]="1",a=>a["cityGuid"]="61",
                    a=>a[buy?"currency":"atTop"]="unknown",a=>{a.Remove("settlementGuid");a["SettlementGuid"]="61";}})
                {
                    var invalid=Args(buy,tile);edit(invalid);
                    Assert(!CityOwnershipWait.Candidate(type,invalid),"An alias, extra key or invalid selector gained time.");
                }
            }
        });

        run("R311 ownership wait resumes the original read once and does not repeat any post",()=>{
            foreach(bool changed in new[]{false,true})
            {
                var mutex=new object();
                long now=1200;
                int waits=0,checks=0,posts=0;
                bool taken=false;
                void Enter(object target,int ms,ref bool held)
                {
                    Assert(ReferenceEquals(target,mutex) && !Monitor.IsEntered(target) && !held &&
                        ms is >0 and <=CityOwnershipWait.SliceMs,"Wait switched mutex or retained an outer lock.");
                    waits++;
                    now+=ms;
                    if(now>=3500)Monitor.TryEnter(target,0,ref held);
                }
                try
                {
                    Assert(CityOwnershipWait.Extend(mutex,()=>mutex,()=>true,()=>now,Enter,ref taken) &&
                        taken && Monitor.IsEntered(mutex) && waits==23 && now==3500,
                        "A temporarily busy roster was skipped or timing restarted.");
                }
                finally { if(taken)Monitor.Exit(mutex); }
                var window=new DispatchWindow(5000);
                string? Check()
                {
                    Assert(!Monitor.IsEntered(mutex),"The read lock crossed into dispatch.");
                    checks++;
                    return checks==1 ? "SnapshotBusy" : changed ? "SelectionUnconfirmed" : null;
                }
                var dispatch=window.Run(Check,()=>posts++);
                Assert(dispatch.MoveNext() && posts==0 && !dispatch.MoveNext() && !dispatch.MoveNext() &&
                    !window.Run(Check,()=>posts++).MoveNext() && window.Wait()==DispatchWindow.Result.Finished &&
                    window.Refusal==(changed?"SelectionUnconfirmed":null) && checks==2 && posts==(changed?0:1),
                    "A successful ownership read became permission to bypass the final review or repeat an order.");
            }
        });

        run("R311 ownership wait charges queue time and refuses expiry even when acquisition completes",()=>{
            foreach(long start in new long[]{1200,3500,4999,5000,6000,long.MaxValue})
            foreach(bool acquireAtDeadline in new[]{true,false})
            {
                var mutex=new object();bool taken=false;
                long now=start;int waited=0;
                void Enter(object target,int ms,ref bool held)
                {
                    Assert(ms>0 && ms<=100 && ms<=5000-now,"A wait exceeded the remaining budget.");
                    now+=ms;waited+=ms;
                    if(acquireAtDeadline && now==5000)Monitor.TryEnter(target,0,ref held);
                }
                try
                {
                    Assert(!CityOwnershipWait.Extend(mutex,()=>mutex,()=>true,()=>now,Enter,ref taken) &&
                        waited==(start<5000?5000-start:0) && taken==(acquireAtDeadline && start<5000),
                        "A late lock authorized a read or a queued request received a new allowance.");
                }
                finally { if(taken)Monitor.Exit(mutex); }
                Assert(!Monitor.IsEntered(mutex),"A cancelled read leaked its monitor.");
            }
        });

        run("R311 ownership wait rejects changed command scope or replaced mutex on either side of acquisition",()=>{
            foreach(bool changedMutex in new[]{false,true})
            foreach(int stage in new[]{0,1,2})
            {
                var original=new object();var current=original;
                bool valid=true,taken=false;
                int waits=0;
                void Invalidate(){ if(changedMutex)current=new object();else valid=false; }
                if(stage==0)Invalidate();
                void Enter(object target,int ms,ref bool held)
                {
                    waits++;
                    if(stage==2)Monitor.TryEnter(target,0,ref held);
                    Invalidate();
                }
                try
                {
                    Assert(!CityOwnershipWait.Extend(original,()=>current,()=>valid,()=>1200+waits*100,Enter,ref taken) &&
                        waits==(stage==0?0:1) && taken==(stage==2),
                        "Changed scope survived acquisition or waited again.");
                }
                finally { if(taken)Monitor.Exit(original); }
                Assert(!Monitor.IsEntered(original),"The old mutex was left locked.");
            }
        });

        run("R311 ownership wait has a finite bound under clock faults and refuses reentrant or unowned acquisition",()=>{
            foreach(string mode in new[]{"frozen","backward","negative","late-backward","unowned","reentrant","already"})
            {
                var mutex=new object();bool taken=mode=="already";
                int waits=0;
                long Clock()=>mode=="negative" ? -1 : mode is "backward" or "late-backward" ? 1200-waits : 1200;
                void Enter(object target,int ms,ref bool held)
                {
                    waits++;
                    if(mode=="late-backward")Monitor.TryEnter(target,0,ref held);
                    if(mode=="unowned")held=true;
                }
                if(mode is "reentrant" or "already")Monitor.Enter(mutex);
                try
                {
                    Assert(!CityOwnershipWait.Extend(mutex,()=>mutex,()=>true,Clock,Enter,ref taken) &&
                        waits==(mode=="frozen"?38:mode is "negative" or "reentrant" or "already"?0:1),
                        "The wait trusted a broken clock, an outer lock or a false success: "+mode);
                }
                finally { if(Monitor.IsEntered(mutex))Monitor.Exit(mutex); }
            }
        });

        run("R311 ownership wait keeps independent clients and releases on a failed final scope check",()=>{
            var mutex=new object();
            foreach(int client in new[]{1,2})
            {
                int waits=0;
                bool taken=false,fault=false,read=false;
                void Enter(object target,int ms,ref bool held)
                {
                    waits++;
                    Monitor.TryEnter(target,0,ref held);
                }
                bool Current()
                {
                    if(client==1 && Monitor.IsEntered(mutex))throw new InvalidOperationException("fixture");
                    return true;
                }
                try
                {
                    read=CityOwnershipWait.Extend(mutex,()=>mutex,Current,()=>client==1?4500:1200,Enter,ref taken);
                }
                catch(InvalidOperationException e) when(e.Message=="fixture"){fault=true;}
                finally { if(taken)Monitor.Exit(mutex); }
                Assert(waits==1 && fault==(client==1) && read==(client==2) && !Monitor.IsEntered(mutex),
                    "A failed check leaked an acquisition or contaminated the next request.");
            }
        });

        run("R311 ownership wait rechecks the current life row after a busy dispatch yields",()=>{
            // The game assemblies are not loaded by this suite. Exercise the real
            // dispatch iterator and life gate here, then check both call sites below.
            foreach (string mode in new[]{"live","eliminated","unknown","missing","duplicate","unbound","changed selection"})
            {
                static Tuple<int,bool?> Row(int seat,bool? alive)=>new(seat,alive);
                var initial=new[]{Row(0,true),Row(1,true)};
                var current=initial;
                const int seat=1;
                static string? Life(Tuple<int,bool?>[] rows,int viewer)=>
                    ManualReadyCheck.Life(rows,viewer,x=>x.Item1,x=>x.Item2);
                Assert(Life(initial,seat)==null,"Initial admission must have one living seat.");
                var gate=new DispatchWindow(5000);
                var mutex=new object();
                int checks=0,posts=0;
                string? Review()
                {
                    if (++checks==1)return "SnapshotBusy";
                    lock (mutex)
                    {
                        if (mode=="changed selection")return "SelectionUnconfirmed";
                        if (mode=="unbound")return "SnapshotUnavailable";
                        return Life(current,seat);
                    }
                }
                var work=gate.Run(Review,()=>{
                    Assert(!Monitor.IsEntered(mutex),"The review lock crossed into a native post.");
                    posts++;
                });
                Assert(work.MoveNext() && posts==0,"The busy frame authorized a city order.");
                // Replace the entire roster and change its order. The other seat's
                // condition must neither rescue a dead viewer nor block a live one.
                current=mode switch
                {
                    "eliminated"=>[Row(1,false),Row(0,true)],
                    "unknown"=>[Row(1,null),Row(0,true)],
                    "missing"=>[Row(0,true),Row(2,true)],
                    "duplicate"=>[Row(1,true),Row(1,true)],
                    _=>[Row(1,true),Row(0,false)]
                };
                string? expected=mode switch
                {
                    "live"=>null,
                    "eliminated"=>"PlayerTurnUnavailable",
                    "changed selection"=>"SelectionUnconfirmed",
                    _=>"SnapshotUnavailable"
                };
                Assert(!work.MoveNext() && !gate.Run(Review,()=>posts++).MoveNext() &&
                    gate.Wait()==DispatchWindow.Result.Finished && gate.Refusal==expected &&
                    checks==2 && posts==(expected==null?1:0) && !Monitor.IsEntered(mutex),
                    "The late review used the initial roster, changed the refusal, or posted twice: "+mode);
            }
        });

        run("R311 ownership wait forwards only the extended admission to both locked final city checks",()=>{
            static string Source(string file)=>string.Concat(V065Code("src/HumankindLLMBridge/Orders/"+file)
                .Where(c=>!char.IsWhiteSpace(c)));
            string owner=Source("OrderExecutor.CityOwnership.cs"),core=Source("OrderExecutorCore.cs");
            int bind=owner.IndexOf("command.ExtendedCityLife=FinalCityLifeReview(scope,empireIndex,command.Turn);",StringComparison.Ordinal);
            int method=owner.IndexOf("privatestaticFunc<bool>FinalCityLifeReview(MatchSnapshotLifetimescope,intseat,intturn)",StringComparison.Ordinal);
            int wait=owner.IndexOf("if(!CityOwnershipWait.Extend(",StringComparison.Ordinal);
            Assert(wait>0 && bind>wait && method>bind && owner.Contains("reftaken))returnfalse;") &&
                core.Contains("internalFunc<bool>ExtendedCityLife;") && !core.Contains("ExtendedCityLife="),
                "The first or unbound attempt could acquire the follow-up life gate.");
            var final=owner[method..];
            Assert(!final.Contains("activeCommand") && !final.Contains("SingleOrderClock") && !final.Contains("TryEnter(") &&
                !final.Contains("CityRead.Locked(") && !final.Contains("MatchesLoad(") && !final.Contains("Monitor.Exit(") &&
                final.Contains("ReferenceEquals(scope,SnapshotSyncHook.ObservedScope)") &&
                final.Contains("scope.Matches(SandboxAccess.GameId)") && final.Contains("!Monitor.IsEntered(mutex)") &&
                final.Contains("game.Turn!=turn") && final.Contains("game.SandboxFrame!=frame") &&
                final.Contains("!ReferenceEquals(game,AISnapshots.Game)") && final.Contains("!ReferenceEquals(roster,game.MajorEmpires)") &&
                final.Contains("!ReferenceEquals(mutex,SandboxAccess.GetAiApiMutex())") &&
                final.Contains("ManualReadyCheck.Life(roster,seat,e=>e.EmpireIndex,e=>e.IsAlive)") &&
                final.Contains("checkIssue=reason;returnfalse;") && final.Contains("returnissue==null||Refuse(issue);"),
                "The review reused a worker object, gained a lock or accepted a stale life observation.");
            string queue=Source("SettlementAndEconomyOrders.cs"),buy=Source("DepositOrders.cs");
            const string capture="varlifeAtDispatch=activeCommand?.ExtendedCityLife;";
            // V065Code keeps literal contents and removes the surrounding quotes.
            const string opening="caseenqueue_construction:{";
            int enqueue=queue.IndexOf(opening,StringComparison.Ordinal);
            int stop=queue.IndexOf("}casechange_unit_spawn_position:",StringComparison.Ordinal);
            Assert(enqueue>=0 && enqueue==queue.LastIndexOf(opening,StringComparison.Ordinal) && stop>enqueue,
                "The enqueue branch was missing, duplicated or not delimited.");
            string branch=queue[enqueue..stop];
            int read=branch.IndexOf(capture,StringComparison.Ordinal);
            int send=branch.IndexOf("returnEnrichEnqueueInvalidDiagnostics(",StringComparison.Ordinal);
            Assert(read>0 && send>read && branch.Contains(
                "order,stillCurrent:()=>CityRead.Locked(()=>AISnapshots.Game?.Turn==currentTurn&&"+
                "(tile.HasValue?OwnSite(empireIndex,settlementGuid,tile.Value):IsOwnSettlementGuid(empireIndex,settlementGuid))&&"+
                "(lifeAtDispatch==null||lifeAtDispatch()))));"),
                "The enqueue life check no longer shares its original selection lock.");
            Assert(buy.Contains("boolRunBuyoutCheck(outstringfailureReason,Func<bool>life=null)") &&
                buy.Contains("boolupfrontOk=RunBuyoutCheck(outupfrontChannelError);") &&
                buy.Contains(capture+"boolCurrent(){if(RunBuyoutCheck(outstringreason,lifeAtDispatch))returntrue;") &&
                buy.Contains("boolallowed=CityRead.Locked(()=>CheckBuyoutAllowed(outlocalReason)&&(life==null||life()));") &&
                buy.Contains("varresult=PostBuyout(seat,turn,id,type,purchase,Current);"),
                "The direct purchase skipped its final gate or applied it to the initial quote.");
        });

        run("R311 ownership wait stays on a dedicated worker before the unchanged ownership and native gates",()=>{
            static string Code(string file)=>string.Concat(V065Code("src/HumankindLLMBridge/"+file)
                .Where(c=>!char.IsWhiteSpace(c)));
            var workers=Code("BridgeHttpServer.Workers.cs");
            var core=Code("Orders/OrderExecutorCore.cs");
            var guard=Code("Orders/OrderExecutor.Ownership.cs");
            var scope=Code("Orders/OrderExecutor.CityOwnership.cs");
            Assert(workers.Contains("[ThreadStatic]privatestaticStopwatchcurrentOrderClock;") &&
                workers.Contains("Volatile.Read(refcurrentServer._disposed)==0") &&
                workers.Contains("currentOrderClock=item.OrderClock;varresult=RouteRequest(item.Request);") &&
                workers.Contains("finally{currentOrderClock=null;currentServer=null;}") &&
                workers.Contains("Stopwatch.StartNew():null;_heavyQueue.Enqueue(") &&
                core.Contains("if(request.Commands.Count==1&&!string.IsNullOrWhiteSpace(cmd.ActionId))currentCommand.SingleOrderClock=BridgeHttpServer.ActiveOrderClock;"),
                "The clock was detached from queue admission, reused or assigned to a command batch.");
            int first=guard.IndexOf("Monitor.TryEnter(mutex,1200,reftaken);",StringComparison.Ordinal);
            int wait=guard.IndexOf("if(!taken&&city&&!TryExtendCityRead(mutex,scope,empireIndex,actionId,actionType,p,",StringComparison.Ordinal);
            int check=guard.IndexOf("varf=ValidateOwnedGuids(empireIndex,actionId,actionType,key,p,SettlementOwnKeys",StringComparison.Ordinal);
            int finish=guard.IndexOf("if(finish!=null&&!finish())returnRosterUnavailable(actionId,actionType);",StringComparison.Ordinal);
            int release=guard.IndexOf("finally{if(taken)Monitor.Exit(mutex);}",StringComparison.Ordinal);
            Assert(first>=0 && first<wait && wait<check && check<finish && finish<release &&
                guard.Contains("if(city&&ProtectedCityThread())Monitor.TryEnter(mutex,0,reftaken);") &&
                scope.Contains("!CityOwnershipWait.Candidate(actionType,p)") &&
                scope.Contains("CityOwnershipWait.Extend(mutex,SandboxAccess.GetAiApiMutex,Current,") &&
                scope.Contains("MainThreadWork.IsOnMainThread||SnapshotSyncHook.IsOnSandboxSyncThread") &&
                scope.Contains("insideOrderCheck||MainThreadWork.IsInsideDispatchedWork") &&
                scope.Contains("ReferenceEquals(command,activeCommand)") &&
                scope.Contains("ReferenceEquals(command.SingleOrderClock,BridgeHttpServer.ActiveOrderClock)") &&
                scope.Contains("!ProtectedCityThread()&&!command.Posted&&!command.EnteredPost") &&
                scope.Contains("command.Viewer==empireIndex&&command.Id==actionId&&command.Type==actionType") &&
                scope.Contains("scope.LoadId==command.Load&&scope.Matches(SandboxAccess.GameId)&&AISnapshots.Game?.Turn==command.Turn") &&
                scope.Contains("ReferenceEquals(scope,SnapshotSyncHook.ObservedScope)") &&
                scope.Contains("ManualReadyCheck.Life(roster,empireIndex,e=>e.EmpireIndex,e=>e.IsAlive)") &&
                scope.Contains("ReferenceEquals(roster,game.MajorEmpires)&&game.SandboxFrame==frame&&command.SingleOrderClock.ElapsedMilliseconds<CityOwnershipWait.BudgetMs") &&
                scope.Contains("finish=()=>Current()&&ReferenceEquals(game,AISnapshots.Game)&&ReferenceEquals(mutex,SandboxAccess.GetAiApiMutex())") &&
                !scope.Contains("Thread.Sleep(") && !scope.Contains("PostAndTrackOrder(") &&
                !scope.Contains("SnapshotSyncHook.MatchesLoad(") && core.Contains("window.Run(CheckCurrent,PostOnce)"),
                "A retry entered after dispatch, changed the pinned identity, or took another session lock.");
        });
    }
}
