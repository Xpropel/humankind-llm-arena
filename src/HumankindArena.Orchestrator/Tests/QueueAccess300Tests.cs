using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Editor = HumankindArena.Orchestrator.Tools.EditableQueueToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunQueueAccess300Tests(Action<string,Action> run)
    {
        const string first="Study_First",second="Study_Second",last="Study_Last";
        const string noList="Research queue unconfirmed. Recheck view_panel(tab=\"research\") before editing.";

        // AI snapshots have no department links. A lost source cannot turn
        // a previously observed list into a legacy empty queue.
        static EmpireCompleteHumanView At(int frame,params string[] items)=>new()
        {
            Meta=new(){GameId="sample",LoadId="load",Turn=5,EmpireIndex=1,NumberOfMajorEmpires=3,
                BridgeVersion="0.6.20",EmpireGuid=44,IsAlive=true,WorldWidth=10,WorldHeight=8,
                SandboxFrame=frame,SeatObservationSequence=frame,CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(frame)},
            Technology=new()
            {
                QueueObserved=true,QueueSource=ResearchVisibility.Ai,QueueViewerEmpireIndex=1,
                Queue=items.Select((id,index)=>new QueuedTechnologyDto{QueueIndex=index,DefinitionName=id}).ToList(),
                AllTechnologies=new[]{first,second,last}.Select(id=>new TechnologyNodeDto
                    {DefinitionName=id,State="Available"}).ToList()
            }
        };

        // Exercise the actual deserializer for fields present with a null value.
        static EmpireCompleteHumanView Damage(EmpireCompleteHumanView view,string fault)
        {
            var page=JsonSerializer.SerializeToNode(view) ?? throw new InvalidOperationException("Missing page.");
            var tech=page["Technology"] ?? throw new InvalidOperationException("Missing fixture.");
            switch(fault)
            {
                case "section":page["Technology"]=null;break;
                case "queue":tech["Queue"]=null;break;
                case "catalog":tech["AllTechnologies"]=null;break;
                case "row":tech["Queue"]=new JsonArray { null };break;
                case "node":tech["AllTechnologies"]=new JsonArray { null };break;
                case "link":tech["QueueConstraints"]=new JsonArray { null };break;
                case "unread":tech["QueueObserved"]=false;break;
                case "unknown":tech["QueueObserved"]=null;break;
                case "foreign":tech["QueueViewerEmpireIndex"]=2;break;
                case "viewer":tech["QueueViewerEmpireIndex"]=null;break;
                case "source":tech["QueueSource"]=null;break;
                case "other":tech["QueueSource"]="Unconfirmed";break;
                case "unmarked":
                    tech["QueueObserved"]=null;
                    tech["QueueViewerEmpireIndex"]=null;
                    tech["QueueSource"]=null;
                    break;
                default:throw new ArgumentException("Unknown fixture.");
            }
            return page.Deserialize<EmpireCompleteHumanView>() ?? throw new InvalidOperationException("Invalid fixture.");
        }

        static GameActionResultDto Valid(GameActionCommandDto cmd)=>new()
        {
            ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
            OrderType=Editor.NativeQueueOrder(cmd.ActionType) ?? throw new InvalidOperationException("Wrong fixture order."),
            OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1
        };
        static Editor.QueuePlan Plan(EmpireCompleteHumanView view,string op)=>Editor.MakeQueuePlan(view,"sample",
            op switch
            {
                "remove"=>new(){{"op","remove"},{"index","0"}},
                "move"=>new(){{"op","move"},{"from","0"},{"to","1"}},
                "batch"=>new(){{"op","add"},{"techs",JsonSerializer.Serialize(new[]{first,second,last})}},
                _=>new(){{"op","add"},{"tech",first}}
            },true);
        string[] missing=["section","queue","catalog","row","node","link","unread","unknown","foreign","viewer","source","other"];

        run("QueueAccess300 missing or unbound input is withheld before dispatch without a guessed timeline",()=>
        {
            foreach(string op in new[]{"add","remove","move"})foreach(string fault in missing)
            {
                var valid=At(10,second,last);
                var plan=Plan(valid,op);
                var page=Damage(valid,fault);
                bool rejected=false;
                try{Plan(page,op);}
                catch(Editor.QueueInputException ex){rejected=ex.Code=="QueueUnverified";}
                int sends=0,reads=0;
                var outcome=Editor.ExecuteSteps(page,plan,(_,_)=>Task.CompletedTask,
                    cmd=>{sends++;return Task.FromResult(Valid(cmd));},
                    _=>{reads++;return Task.FromResult<EmpireCompleteHumanView?>(null);},default).GetAwaiter().GetResult();
                Assert(rejected && !outcome.Succeeded && outcome.ErrorCode=="QueueUnverified" &&
                    sends==0 && reads==0 && outcome.AuditedActions.Count==0 &&
                    outcome.Feedback.Contains("No order was posted") && outcome.Feedback.EndsWith(noList,StringComparison.Ordinal) &&
                    !outcome.Feedback.Contains("Live Research Queue") && !outcome.Feedback.Contains("[EMPTY]"),
                    $"An unread {fault} authorized {op} or exposed a queue.");
            }
        });

        run("QueueAccess300 a matching shape on an unread refresh cannot prove an edit",()=>
        {
            foreach(string op in new[]{"add","remove","move"})foreach(string fault in missing.Append("unmarked"))
            {
                var before=At(10,second,last);
                var plan=Plan(before,op);
                var after=Damage(op switch
                {
                    "remove"=>At(11,last),
                    "move"=>At(11,last,second),
                    _=>At(11,second,last,first)
                },fault);
                int sends=0,reads=0;
                var stages=new List<string>();
                var result=Editor.ExecuteSteps(before,plan,(_,_)=>Task.CompletedTask,
                    cmd=>{sends++;return Task.FromResult(Valid(cmd));},
                    (_,_)=>{reads++;return Task.FromResult<EmpireCompleteHumanView?>(after);},default,
                    recordView:(stage,_,_,_)=>stages.Add(stage)).GetAwaiter().GetResult();
                var item=result.AuditedActions.Single();
                Assert(!Editor.MatchesQueueEdit(before,after,[item.Cmd],true) &&
                    !result.Succeeded && result.ErrorCode==OrderAudit.Pending && sends==1 && reads==1 &&
                    ReferenceEquals(result.UpdatedView,before) && stages.SequenceEqual(["pre_action","post_pending"]) &&
                    item.Res.Succeeded && item.Res.PostOrderResponseValue==1 && OrderAudit.Kind(item.Res)==OrderAudit.Pending &&
                    !result.Feedback.Contains("Live Research Queue") && !result.Feedback.Contains("Removed from the observed queue") &&
                    !result.Feedback.Contains("Queue edits confirmed."),$"An invalid {fault} refresh confirmed {op}.");
            }
        });

        run("QueueAccess300 a partial research batch retains the accepted prefix and unsent suffix",()=>
        {
            var start=At(10);
            var accepted=At(11,first);
            int sends=0,reads=0;
            var result=Editor.ExecuteSteps(start,Plan(start,"batch"),(v,c)=>{
                Editor.ValidateResearchAddStep(v,c.Parameters["technologyName"]);
                return Task.CompletedTask;
            },cmd=>{sends++;return Task.FromResult(Valid(cmd));},
                _=>Task.FromResult<EmpireCompleteHumanView?>(++reads==1?accepted:Damage(At(12,first,second),"unmarked")),
                default).GetAwaiter().GetResult();
            Assert(sends==2 && reads==2 && !result.Succeeded && result.ErrorCode==OrderAudit.Pending &&
                result.AuditedActions.Select(x=>OrderAudit.Kind(x.Res)).SequenceEqual([OrderAudit.Applied,OrderAudit.Pending]) &&
                ReferenceEquals(result.UpdatedView,accepted) && result.Feedback.Contains("Attempted 2/3. Matched replies 2.") &&
                result.Feedback.Contains("[Applied]=[Study_First]") &&
                result.Feedback.Contains("[Pending/unverified]=[Study_Second]") &&
                result.Feedback.Contains("[Unsubmitted remaining]=[Study_Last]") &&
                !result.Feedback.Contains("Skip IDs already queued.") && !result.Feedback.Contains("Live Research Queue"),
                "A lost publication changed the ticket count, forwarded an item, or became a prerequisite hint.");
        });

        run("QueueAccess300 a missing uncertain refresh cannot replace the player's last research input",()=>
        {
            foreach(string mode in new[]{"timeout","mismatch","missing"})foreach(string fault in new[]{"section","unmarked","foreign"})
            {
                var start=At(10);
                var blind=Damage(At(11,first),fault);
                int sends=0,reads=0;
                var result=Editor.ExecuteSteps(start,Plan(start,"add"),(_,_)=>Task.CompletedTask,
                    cmd=>{
                        sends++;
                        if(mode=="missing")return Task.FromException<GameActionResultDto>(new IOException("Synthetic loss."));
                        var t=Valid(cmd);
                        if(mode=="timeout")t.IsTimeout=true;
                        else t.ActionId="unrelated";
                        return Task.FromResult(t);
                    },_=>{reads++;return Task.FromResult<EmpireCompleteHumanView?>(blind);},default).GetAwaiter().GetResult();
                Assert(!result.Succeeded && result.ErrorCode==OrderAudit.Pending && sends==1 && reads==1 &&
                    ReferenceEquals(result.UpdatedView,start) && result.AuditedActions.Count==1 &&
                    !result.Feedback.Contains("Live Research Queue"),"An uncertain refresh replaced the last bound view.");
            }
        });

        run("QueueAccess300 confirmed edits distinguish an observed empty list from a missing publication",()=>
        {
            foreach(string kind in new[]{"ai","department","legacy","unmarked"})
            {
                EmpireCompleteHumanView Source(EmpireCompleteHumanView v)
                {
                    if(kind=="legacy")v.Meta.BridgeVersion="0.6.17";
                    if(kind is "legacy" or "unmarked")return Damage(v,"unmarked");
                    if(kind=="department")
                    {
                        var t=v.Technology;
                        t.QueueSource=ResearchVisibility.Department;
                        t.QueueConstraints=[];
                        foreach(var n in t.AllTechnologies)n.IsInQueue=t.Queue.Any(q=>q.DefinitionName==n.DefinitionName);
                    }
                    return v;
                }
                var before=Source(At(10,first));
                var after=Source(At(11));
                var result=Editor.ExecuteSteps(before,Plan(before,"remove"),(_,_)=>Task.CompletedTask,
                    cmd=>Task.FromResult(Valid(cmd)),_=>Task.FromResult<EmpireCompleteHumanView?>(after),default)
                    .GetAwaiter().GetResult();
                Assert(result.Succeeded && OrderAudit.Kind(result.AuditedActions.Single().Res)==OrderAudit.Applied &&
                    result.Feedback.Contains("Removed from the observed queue: Study_First.") &&
                    result.Feedback.EndsWith(Editor.FormatLiveResearchQueueTimeline(after),StringComparison.Ordinal) &&
                    result.Feedback.Contains("[EMPTY]")==(kind!="unmarked"),"A verified removal changed for "+kind);
            }
        });

        run("QueueAccess300 a legacy rejection keeps its original receipt if the queue disappears",()=>
        {
            var before=Damage(At(10,first,second),"unmarked");
            before.Meta.BridgeVersion="0.6.17";
            var plan=Plan(before,"move");
            int sends=0,reads=0;
            var result=Editor.ExecuteSteps(before,plan,(_,_)=>Task.CompletedTask,cmd=>{
                sends++;
                before.Technology=Damage(before,"section").Technology;
                return Task.FromResult(new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,
                    OrderType="OrderMoveTechnologyInQueue",OrderResponse="Invalid",Succeeded=false,
                    PostOrderResponse="Invalid",PostOrderResponseValue=2});
            },_=>{reads++;return Task.FromResult<EmpireCompleteHumanView?>(null);},default).GetAwaiter().GetResult();
            var rejected=result.AuditedActions.Single().Res;
            Assert(!result.Succeeded && result.ErrorCode=="Invalid" && sends==1 && reads==0 &&
                rejected.OutcomeKind==OrderOutcomeKind.Failed && rejected.PostOrderResponseValue==2 &&
                result.Feedback.EndsWith(noList,StringComparison.Ordinal) && !result.Feedback.Contains("Live Research Queue"),
                "A legacy selection threw, leaked stale labels, or rewrote a rejection.");
        });

        run("QueueAccess300 city batches use their own queue when technology is absent",()=>
        {
            static EmpireCompleteHumanView City(int added)
            {
                var v=Damage(At(10+added),"section");
                var c=new SettlementCompleteState{SettlementGuid=16,Status="City",CityFlags="None",IsAbleToProduce=true,
                    MainTerritoryIndex=4,TileIndex=12,Column=2,Row=1,ObservedConstructionQueueLength=added,
                    AvailableConstructions=[new(){DefinitionName="Workshop",IsAvailable=true,IsPositionable=false},
                        new(){DefinitionName="Market",IsAvailable=true,IsPositionable=false}]};
                for(int i=0;i<added;i++)c.ConstructionQueue.Add(new(){QueueIndex=i,ConstructionId=(ulong)(41+i),
                    DefinitionName=i==0?"Workshop":"Market",TargetTileIndex=-1,TargetColumn=-1,TargetRow=-1});
                v.Settlements.Add(c);
                return v;
            }
            var start=City(0);
            var plan=Editor.MakeQueuePlan(start,"city",new(){{"op","add"},{"cityId","16"},
                {"items","[{\"item\":\"Workshop\"},{\"item\":\"Market\"}]"}},false);
            int sends=0,reads=0;
            var done=Editor.ExecuteSteps(start,plan,(_,_)=>Task.CompletedTask,cmd=>{
                sends++;return Task.FromResult(Valid(cmd));
            },_=>Task.FromResult<EmpireCompleteHumanView?>(City(++reads)),default).GetAwaiter().GetResult();
            Assert(done.Succeeded && sends==2 && reads==2 && done.AuditedActions.All(x=>OrderAudit.Kind(x.Res)==OrderAudit.Applied) &&
                done.Feedback.Contains("Live Construction Queue (2 item(s)") && !done.Feedback.Contains("Research queue"),
                "Missing science data changed a city batch.");
        });
    }
}
