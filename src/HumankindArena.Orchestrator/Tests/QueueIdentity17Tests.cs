using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Editor=HumankindArena.Orchestrator.Tools.EditableQueueToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunQueueIdentity17Tests(Action<string,Action> Run)
    {
        RunDecisionBuyout19Tests(Run);
        static EmpireCompleteHumanView Frame(int tick=67)
        {
            var v=ExplicitQueueView(tick);
            v.Meta.Turn=252;
            v.Meta.NumberOfMajorEmpires=4;
            v.Settlements[0].ConstructionQueue=[
                new(){QueueIndex=0,ConstructionId=9007199254740993UL,TargetTileIndex=77,DefinitionName="Quarter"},
                new(){QueueIndex=1,ConstructionId=123UL,TargetTileIndex=78,DefinitionName="Quarter"}];
            v.Technology.Queue=[new(){QueueIndex=0,DefinitionName="Tech_A"},new(){QueueIndex=1,DefinitionName="Tech_B"}];
            return v;
        }
        static Dictionary<string,string> Args(bool science,string op)
        {
            var args=new Dictionary<string,string>{{"op",op}};
            if(!science)args.Add("cityId","791");
            if(op=="remove")args["index"]="0";
            if(op=="move"){args["from"]="1";args["to"]="0";}
            return args;
        }
        static Editor.QueuePlan Plan(EmpireCompleteHumanView v,bool science,string op)=>
            Editor.MakeQueuePlan(v,"pick",Args(science,op),science);

        Run("QueueIdentity17. All four positional paths submit the exact original selection",()=>
        {
            foreach(bool science in new[]{false,true})foreach(string op in new[]{"move","remove"})
            {
                var v=Frame();
                var plan=Plan(v,science,op);
                var cmd=plan.Orders.Single();
                var text=cmd.Parameters["expectedQueue"];
                var wire=JsonSerializer.Deserialize<GameActionCommandDto>(JsonSerializer.Serialize(cmd))!;
                Assert(text==QueueIdentity.For(v,science?null:791) && wire.Parameters["expectedQueue"]==text &&
                    text.Contains(science?"Tech_A":"9007199254740993") && text.Contains(science?"Tech_B":"78|") &&
                    cmd.Parameters.Count==(science?1:2)+(op=="remove"?1:2),
                    "Missing or rounded queue row.");
                var supplied=Args(science,op);supplied["expectedQueue"]=text;
                RejectQueueInput(v,science,supplied);
            }
        });
        Run("QueueIdentity17. Identity follows queue indices, seat and load without blocking unrelated frames or stock",()=>
        {
            var a=Frame();var b=Frame(398);
            b.Settlements[0].ConstructionQueue.Reverse();
            b.Settlements[0].ConstructionQueue[0].InvestedProduction=140;
            b.Technology.Queue.Reverse();
            b.Technology.Queue[0].InvestedScience=9;
            foreach(ulong? city in new ulong?[]{null,791})
            {
                var key=QueueIdentity.For(a,city);
                Assert(!string.IsNullOrEmpty(key) && QueueIdentity.For(b,city)==key,"Unrelated frame invalidated the selection.");
                foreach(Action<EmpireCompleteHumanView> change in new Action<EmpireCompleteHumanView>[]{
                    f=>f.Meta.EmpireIndex++,f=>f.Meta.GameId+="b",f=>f.Meta.LoadId+="x",f=>f.Meta.Turn++})
                {
                    var copied=Frame();change(copied);
                    Assert(QueueIdentity.For(copied,city)!=key,"Queue review crossed actor, game, reload or turn.");
                }
            }
            a.Settlements[0].SettlementGuid=792;
            Assert(QueueIdentity.For(a,791)==null && QueueIdentity.For(a,792)!=QueueIdentity.For(b,791),"Switched city.");
            a.Technology.Queue[0].DefinitionName="a|b";a.Technology.Queue[1].DefinitionName="c";
            b.Technology.Queue[1].DefinitionName="a";b.Technology.Queue[0].DefinitionName="b|c";
            Assert(QueueIdentity.For(a,null)!=QueueIdentity.For(b,null),"Definitions collided at a delimiter.");
        });
        Run("QueueIdentity17. The turn preflight cannot rebind a model decision to refreshed indices",()=>
        {
            var v=Frame();
            var original=Editor.DecisionQueues.Capture(v);
            // Change the same object too. A reference to the initial view would not be sufficient.
            v.Technology.Queue.Reverse();
            v.Technology.Queue[0].QueueIndex=0;v.Technology.Queue[1].QueueIndex=1;
            v.Settlements[0].ConstructionQueue[0].ConstructionId=909UL;
            v.Meta.SandboxFrame=398;
            foreach(bool science in new[]{false,true})foreach(string op in new[]{"move","remove"})
            {
                string tool=science?"research_queue":"city_queue";
                var ctx=new ToolSessionContext(252,0,new(),null!,null!,null!);
                var result=new Editor().ExecuteSelectionAsync(ctx,new(){Id="old",Name=tool},TurnToolCatalog.AllSpecs[tool],
                    Args(science,op),v,original,default).GetAwaiter().GetResult();
                Assert(result.ErrorCode=="QueueChanged" && result.AuditedActions.Count==0,"Rebound a prior decision.");
                Assert(original.Matches(Plan(Frame(398),science,op)),"Unrelated simulation frame invalidated the queue.");
            }
        });
        Run("CityOrders11: T24 four moves use one original sequence until a new decision",()=>
        {
            var v=Frame();
            v.Meta.BridgeVersion="0.6.19";v.Meta.Turn=24;v.Meta.EmpireIndex=3;
            var city=v.Settlements[0];city.SettlementGuid=827;
            city.ConstructionQueue=Enumerable.Range(0,12).Select(i=>new QueuedConstructionDto{
                ConstructionId=(ulong)(400+i),QueueIndex=i,TargetTileIndex=-1,DefinitionName=$"Entry_{i}"}).ToList();
            city.ObservedConstructionQueueLength=city.ConstructionQueue.Count;
            var initial=Editor.DecisionQueues.Capture(v);
            Dictionary<string,string> Move(int from,int to)=>new(){["cityId"]="827",["op"]="move",
                ["from"]=from.ToString(),["to"]=to.ToString()};
            Assert(initial.Matches(Editor.MakeQueuePlan(v,"first",Move(8,1),false)),"First move failed.");
            var working=city.ConstructionQueue;
            var moved=working[8];working.RemoveAt(8);working.Insert(1,moved);
            for(int i=0;i<working.Count;i++)working[i].QueueIndex=i;
            v.Meta.SandboxFrame++;
            var updated=Editor.DecisionQueues.Capture(v);
            foreach(var indices in new[]{(9,2),(10,3),(11,4)})
            {
                var args=Move(indices.Item1,indices.Item2);
                var result=new Editor().ExecuteSelectionAsync(new ToolSessionContext(24,3,new(),null!,null!,null!),
                    new(){Id="next",Name="city_queue"},TurnToolCatalog.AllSpecs["city_queue"],args,v,initial,default)
                    .GetAwaiter().GetResult();
                Assert(!result.Succeeded && result.ErrorCode=="QueueChanged" && result.AuditedActions.Count==0 &&
                    result.Feedback.Contains("same original positions") && result.Feedback.Contains("827:queue") &&
                    result.Feedback.Contains("No order sent") && updated.Matches(Editor.MakeQueuePlan(v,"again",args,false)),
                    "A stale positional request mutated the queue or could not be reviewed.");
            }
        });
        Run("QueueIdentity17. A same-turn change to an unselected row stops remove and move before dispatch",()=>
        {
            foreach(bool science in new[]{false,true})foreach(string op in new[]{"move","remove"})
            {
                var v=Frame();var plan=Plan(v,science,op);
                Task Check(EmpireCompleteHumanView current,GameActionCommandDto _)
                {
                    if(science)current.Technology.Queue[1].DefinitionName="Other";
                    else current.Settlements[0].ConstructionQueue[1].TargetTileIndex++;
                    return Task.CompletedTask;
                }
                int submitted=0;
                var outcome=Editor.ExecuteSteps(v,plan,Check,
                    _=>{submitted++;throw new Exception("Stale dispatch.");},
                    _=>throw new Exception("Unexpected refresh."),default).GetAwaiter().GetResult();
                Assert(!outcome.Succeeded && outcome.ErrorCode=="QueueChanged" && submitted==0 &&
                    outcome.AuditedActions.Count==0,"Stale edit entered the order endpoint.");
            }
        });
        Run("QueueIdentity17. A ticket cannot validate a coincidental edit or a missing original queue",()=>
        {
            foreach(bool science in new[]{false,true})
            {
                var before=Frame();var after=Frame(68);
                var cmd=Plan(before,science,"remove").Orders.Single();
                if(science){after.Technology.Queue.RemoveAt(0);after.Technology.Queue[0].QueueIndex=0;}
                else {var q=after.Settlements[0].ConstructionQueue;q.RemoveAt(0);q[0].QueueIndex=0;}
                bool Matches()=>Editor.MatchesQueueEdit(before,after,[cmd],science);
                Assert(Matches(),"Exact native removal lost.");
                if(science)
                {
                    cmd.ActionType="remove_technology";
                    cmd.Parameters.Remove("queueIndex");cmd.Parameters.Add("technologyName","Tech_A");
                    Assert(Matches(),"By-name removal lost.");
                    before.Technology.Queue[0].DefinitionName="Different";
                }
                else before.Settlements[0].ConstructionQueue[0].ConstructionId=9007199254740992UL;
                Assert(!Matches(),"A different starting row authenticated the same result.");
                cmd.Parameters.Remove("expectedQueue");
                Assert(!Matches(),"Missing queue binding accepted.");
            }
        });
        Run("QueueIdentity17. Stale dispatch rejection sends one command and no replacement or retry",()=>
        {
            foreach(bool science in new[]{false,true})foreach(string op in new[]{"move","remove"})
            {
                var v=Frame();var cmd=Plan(v,science,op).Orders.Single();
                var script=new ScriptedObservations();
                script.Add(new GameActionBatchResponse { EmpireIndex=0,Turn=252,TotalCommands=1,FailedCount=1,
                    Results=[new(){ActionType=cmd.ActionType,ActionId=cmd.ActionId,OrderResponse="Rejected",
                        Message="The selected game state changed."}]});
                using var http=new HttpClient(script){BaseAddress=new Uri("http://test.invalid")};
                using var bridge=new BridgeApiClient(http);
                var ctx=new ToolSessionContext(252,0,new(),bridge,null!,null!);
                string tool=science?"research_queue":"city_queue";
                var result=new Editor().ExecuteAsync(ctx,new(){Name=tool,Id="pick"},TurnToolCatalog.AllSpecs[tool],
                    Args(science,op),v,default).GetAwaiter().GetResult();
                Assert(!result.Succeeded && result.ErrorCode=="Rejected" && result.AuditedActions.Count==1 &&
                    result.AuditedActions[0].Cmd.Parameters[QueueIdentity.Field]==cmd.Parameters[QueueIdentity.Field] &&
                    script.Requests.Count==1,"An index was rebound after failure: "+result.Feedback);
            }
        });
        Run("QueueIdentity17. Ambiguous sequences are unavailable, while batched additions retain independent checks",()=>
        {
            var v=Frame();
            var add=Editor.MakeQueuePlan(v,"add",new(){["op"]="add",["cityId"]="791",
                ["items"]="[{\"item\":\"Workshop\"},{\"item\":\"Market\"}]"},false);
            Assert(add.Orders.Count==2 && add.Orders.All(row=>!row.Parameters.ContainsKey("expectedQueue")),
                "An append batch was frozen to its first snapshot.");
            v.Technology.Queue[1].DefinitionName=v.Technology.Queue[0].DefinitionName;
            v.Settlements[0].ConstructionQueue[1].ConstructionId=v.Settlements[0].ConstructionQueue[0].ConstructionId;
            Assert(QueueIdentity.For(v,null)==null && QueueIdentity.For(v,791)==null,"Duplicate identities accepted.");
            RejectQueueInput(v,false,Args(false,"remove"),"QueueUnverified");
            RejectQueueInput(v,true,Args(true,"remove"),"QueueUnverified");
            foreach(bool science in new[]{false,true}) RejectQueueInput(Frame(),science,Args(science,"clear"));
        });
    }
}
