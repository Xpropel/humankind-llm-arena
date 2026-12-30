using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using System.Text.Json;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSR37QueueReceipts(Action<string,Action> run)
    {
        static EmpireCompleteHumanView Read(int frame,params string[] tech)
        {
            var v=FieldView(1);
            v.Meta.SandboxFrame=frame;v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.IsAlive=true;
            v.Technology.QueueSource=ResearchVisibility.Department;v.Technology.QueueViewerEmpireIndex=1;
            v.Technology.QueueObserved=true;v.Technology.Queue.Clear();
            foreach(string name in tech)v.Technology.Queue.Add(new(){DefinitionName=name,QueueIndex=v.Technology.Queue.Count});
            v.Settlements.Clear();
            v.Settlements.Add(new(){SettlementGuid=903,TileIndex=14,Column=2,Row=1,ObservedConstructionQueueLength=0});
            return v;
        }
        static void Building(EmpireCompleteHumanView v,string item,ulong id,int tile=-1)
        {
            var site=v.Settlements.Single();
            site.ConstructionQueue.Add(new(){ConstructionId=id,QueueIndex=site.ConstructionQueue.Count,
                DefinitionName=item,TargetTileIndex=tile,TargetColumn=tile<0?-1:tile%12,TargetRow=tile<0?-1:tile/12});
            site.ObservedConstructionQueueLength=site.ConstructionQueue.Count;
        }
        static GameActionCommandDto Build(string name,int tile)=>new(){ActionId="private-"+tile,ActionType="enqueue_construction",
            Parameters=new(){{"settlementGuid","903"},{"constructibleName",name},{"tileIndex",tile.ToString()},{"atTop","false"}}};
        static GameActionCommandDto Study(string name)=>new(){ActionId="private-"+name,ActionType="enqueue_technology",
            Parameters=new(){{"technologyName",name},{"atTop","false"}}};
        static ToolProcessOutcome Success(EmpireCompleteHumanView v,params GameActionCommandDto[] commands)=>
            new(true,"private-note",commands.Select(cmd=>(cmd,new GameActionResultDto{ActionId=cmd.ActionId,
                ActionType=cmd.ActionType,OrderType=EditableQueueToolHandler.NativeQueueOrder(cmd.ActionType),Succeeded=true,
                OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,OutcomeKind=OrderOutcomeKind.Applied})).ToList(),v);
        static FinalToolObservation[] Snapshot(EmpireCompleteHumanView b,ToolProcessOutcome result,string name="city_queue")
        {
            var observed=new FinalBatchObservations();
            observed.Observe(45,1,127,name,b,result);
            return observed.For(45,result.UpdatedView);
        }
        static string Print(EmpireCompleteHumanView end,params FinalToolObservation[] records)
        {
            var (nb,_)=EmpireStrategicMemoryStore.UpdateNotebookWithDiagnostics(null,end,127,turnNote:"done",
                isEndTurnSummary:true,finalBatch:records);
            return StrategicNotebookPromptRenderer.RenderForPrompt(JsonSerializer.Deserialize<EmpireStrategicNotebookDto>(
                JsonSerializer.Serialize(nb))!);
        }
        run("SR37-27 repeated non-unique unit types retain both original append slots even before a stop",()=>
        {
            var b=Read(20);var e=Read(22);
            Building(b,"Archer",50);Building(e,"Archer",50);
            Building(e,"Archer",51);Building(e,"Archer",52);
            var first=Build("Archer",11);var second=Build("Archer",12);
            first.Parameters.Remove("tileIndex");second.Parameters.Remove("tileIndex");
            var accepted=Success(e,first,second);
            Assert(Print(e,Snapshot(b,accepted)).Contains("queued=[1]=Archer,[2]=Archer queueSize=3 verified=2"),
                "Two newly assigned construction IDs with the same name alias.");
            var stop=accepted with{Succeeded=false,ErrorCode="PlacementUnverified",
                UnsubmittedSites=[new(3,"Farm",4,1)]};
            Assert(Print(e,Snapshot(b,stop)).Contains("[1]=Archer,[2]=Archer queueSize=3 partial stop=PlacementUnverified notSubmitted=#3=Farm@(4,1)"),
                "A site failure lost earlier identical accepted orders.");
            var slots=e.Settlements.Single().ConstructionQueue;
            slots[2].ConstructionId=51;
            Assert(Snapshot(b,accepted).Single().QueueChanges==null,"Same identity counted twice.");
            slots[2].ConstructionId=52;first.Parameters["atTop"]="true";
            Assert(Snapshot(b,accepted).Single().QueueChanges==null,"A mixed top and append batch was inferred.");
            first.Parameters["atTop"]="false";slots[1].DefinitionName="Scout";second.Parameters["constructibleName"]="Scout";
            Assert(Snapshot(b,accepted).Single().QueueChanges==null,"A reversed append order was accepted.");
        });
        run("SR37-27 one research removal can also clear its linked child",()=>
        {
            var b=Read(22,"Parent","Child","Other");var e=Read(25,"Other");
            foreach(var v in new[]{b,e}){
                v.Technology.QueueConstraints=[];v.Technology.AllTechnologies.Clear();
                foreach(string n in new[]{"Parent","Child","Other"}){
                    bool present=v==b || n=="Other";
                    v.Technology.AllTechnologies.Add(new(){DefinitionName=n,IsInQueue=present,
                        State=present?"Queued":n=="Parent"?"Available":"LockedByTechnology"});
                }
            }
            b.Technology.QueueConstraints.Add(new(){Parent="Parent",Child="Child"});
            var cmd=new GameActionCommandDto{ActionType="remove_technology_at",ActionId="private-science",
                Parameters=new(){{"queueIndex","0"},{QueueIdentity.Field,QueueIdentity.For(b,null)}}};
            var accepted=Success(e,cmd);
            var r=Snapshot(b,accepted,"research_queue").Single();
            string rendered=Print(e,r);
            Assert(rendered.Contains("research_queue removed=[0]=Parent,[1]=Child queueSize=1 verified=1 F25") &&
                !rendered.Contains("private-"),"The order count is different from the number of rows removed.");
            Assert(!Print(e,r with{QueueChanges=[new(0,"Parent"),new(3,"Child")]}).Contains("removed="),
                "An out-of-range cascade position was printed.");
            b.Technology.QueueConstraints.Clear();
            Assert(Snapshot(b,accepted,"research_queue").Single().QueueChanges==null,"Stale or unlinked cascade credited.");
        });
        run("SR37-27 research reports the actual slot when a dependency moves with a selected item",()=>
        {
            var b=Read(22,"Parent","Child","Other");var e=Read(25,"Other","Parent","Child");
            foreach(var v in new[]{b,e}){
                v.Technology.QueueConstraints=[new(){Parent="Parent",Child="Child"}];v.Technology.AllTechnologies.Clear();
                foreach(string name in new[]{"Parent","Child","Other"})
                    v.Technology.AllTechnologies.Add(new(){DefinitionName=name,IsInQueue=true,State="Queued"});
            }
            var cmd=new GameActionCommandDto{ActionType="move_technology",ActionId="private-move",
                Parameters=new(){{"fromIndex","0"},{"toIndex","2"},{QueueIdentity.Field,QueueIdentity.For(b,null)}}};
            var r=Snapshot(b,Success(e,cmd),"research_queue").Single();
            Assert(Print(e,r).Contains("requested from=[0] to=[2] observed=[1]=Parent queueSize=3 verified=1 F25"),
                "Requested destination was treated as the resulting position.");
        });
        run("SR37-27 prior science queue identifies requested rows separately from auto-added entries",()=>
        {
            var b=Read(193,"Old");var e=Read(210,"Old","Parent","One","Two");
            var accepted=Success(e,Study("One"),Study("Two"));
            FinalToolObservation One()=>Snapshot(b,accepted,"research_queue").Single();
            var line=Print(e,One());
            Assert(line.Contains("research_queue queued=[2]=One,[3]=Two queueSize=4 verified=2 F210") &&
                line.Contains("Prior observations only") && !line.Contains("private-") && !line.Contains("Parent"),
                "The last batch must only claim observed explicit research requests.");
            e.Technology.QueueViewerEmpireIndex=2;
            Assert(One().QueueChanges==null,"Foreign queue in receipt.");
            e.Technology.QueueViewerEmpireIndex=1;e.Technology.QueueSource=ResearchVisibility.Ai;
            Assert(One().QueueChanges==null,"AI lag accepted as a native sequence.");
            e.Technology.QueueSource=ResearchVisibility.Department;e.Technology.Queue[0].DefinitionName="Lost";
            Assert(One().QueueChanges==null,"Prior item silently erased.");
            e.Technology.Queue[0].DefinitionName="Old";e.Technology.Queue[1].DefinitionName="Two";
            Assert(One().QueueChanges==null,"Duplicate names made an edit ambiguous.");
        });
        run("SR37-27 final build details require a new identity, original site and matching tile",()=>
        {
            var b=Read(20);var e=Read(22);Building(b,"Old",8);Building(e,"Old",8);Building(e,"Mine",9,13);
            var cmd=Build("Mine",13);var accepted=Success(e,cmd);
            FinalToolObservation Got()=>Snapshot(b,accepted).Single();
            var fact=Got();
            Assert(Print(e,fact).Contains("city_queue cityId=903 queued=[1]=Mine@(1,1) queueSize=2 verified=1 F22"),
                "Missing new queue position.");
            var site=e.Settlements.Single();site.ObservedConstructionQueueLength=null;
            Assert(Got().QueueChanges==null,"Missing native length interpreted as a measurement.");
            site.ObservedConstructionQueueLength=2;site.ConstructionQueue[1].ConstructionId=8;
            Assert(Got().QueueChanges==null,"Duplicate construction in summary.");
            site.ConstructionQueue[1].ConstructionId=9;site.ConstructionQueue[1].TargetRow=0;
            Assert(Got().QueueChanges==null,"Contradictory location accepted.");
            site.ConstructionQueue[1].TargetRow=1;cmd.Parameters["tileIndex"]="17";
            Assert(Got().QueueChanges==null,"Different tile accepted.");
            cmd.Parameters["tileIndex"]="13";e.Meta.LoadId="other";
            Assert(Snapshot(b,accepted).Length==0,"Wrong saved game.");e.Meta.LoadId=b.Meta.LoadId;
            accepted.AuditedActions[0].Res.ActionId="other";
            Assert(Snapshot(b,accepted).Length==0,"Mismatched order response accepted.");
        });
        run("SR37-27 removal and moves bind original indices to their queue and retain empty state",()=>
        {
            var b=Read(20);var e=Read(22);Building(b,"Pikemen",73);
            var cmd=new GameActionCommandDto{ActionId="private-key",ActionType="remove_construction",
                Parameters=new(){{"settlementGuid","903"},{"constructionIndex","0"},{QueueIdentity.Field,QueueIdentity.For(b,903)}}};
            var accepted=Success(e,cmd);
            var removed=Snapshot(b,accepted).Single();
            string line=Print(e,removed);
            Assert(line.Contains("cityId=903 removed=[0]=Pikemen queueSize=0 verified=1 F22") &&
                !line.Contains("private-") && !line.Contains(cmd.Parameters[QueueIdentity.Field]),"Lost empty queue or exposed selection token.");
            cmd.Parameters[QueueIdentity.Field]="wrong";
            Assert(Snapshot(b,accepted).Single().QueueChanges==null,"Stale expectedQueue.");
            Building(b,"Horse",74,20);Building(e,"Horse",74,20);Building(e,"Pikemen",73);
            cmd.ActionType="reorder_construction";
            cmd.Parameters=new(){{"settlementGuid","903"},{"fromIndex","1"},{"toIndex","0"},{QueueIdentity.Field,QueueIdentity.For(b,903)}};
            var moved=Snapshot(b,Success(e,cmd)).Single();
            Assert(Print(e,moved).Contains("moved from=[1] to=[0]=Horse@(8,1) queueSize=2"),"Missing moved row.");
            Assert(!Print(e,moved with{OriginalSlot=0}).Contains("removed="),"Move became a deletion.");
        });
        run("SR37-27 a placement stop retains exactly the confirmed prefix and two unposted intents",()=>
        {
            var b=Read(206);var e=Read(209);Building(e,"Science",10,19);Building(e,"Industry",11,20);Building(e,"Market",12,21);
            var commands=new List<GameActionCommandDto>{Build("Science",19),Build("Industry",20),Build("Market",21),
                Build("Food",22),Build("PublicOrder",23)};
            var plan=new EditableQueueToolHandler.QueuePlan(false,903,"add",commands);
            var left=EditableQueueToolHandler.MissingSites(plan,e,"PlacementUnverified",4,3,3)!;
            var result=Success(e,commands.Take(3).ToArray()) with{Succeeded=false,ErrorCode="PlacementUnverified",UnsubmittedSites=left};
            var item=Snapshot(b,result).Single();
            string text=Print(e,item);
            Assert(text.Contains("queued=[0]=Science@(7,1),[1]=Industry@(8,1),[2]=Market@(9,1)") &&
                text.Contains("partial stop=PlacementUnverified notSubmitted=#4=Food@(10,1),#5=PublicOrder@(11,1)") &&
                text.Contains("verified=3 F209") && !text.Contains("verified=5"),"Partial request concealed or overstated.");
            Assert(Snapshot(b,result with{ErrorCode="PendingOrUnverified"}).Length==0 &&
                Snapshot(b,result with{UnsubmittedSites=null}).Length==0,"Unbound unsent claims inferred from the error.");
            Assert(EditableQueueToolHandler.MissingSites(plan,e,"PlacementUnverified",4,4,3)==null &&
                EditableQueueToolHandler.MissingSites(plan,e,"PlacementUnverified",4,3,2)==null &&
                EditableQueueToolHandler.MissingSites(plan,e,"PendingOrUnverified",4,3,3)==null,"Attempted step classified as unsubmitted.");
            commands[4].Parameters["tileIndex"]="120";
            Assert(EditableQueueToolHandler.MissingSites(plan,e,"PlacementUnverified",4,3,3)==null,"Out-of-map claim.");
            Assert(!Print(e,item with{NotSubmitted=[new(4,"Food\nmalformed")]}).Contains("malformed") &&
                !Print(e,item with{NotSubmitted=[new(3,"Food")]}).Contains("notSubmitted="),"Untrusted summary text.");
        });
        run("SR37-27 prior queue notes are bounded and never use opaque IDs, unsafe names or foreign receipts",()=>
        {
            var e=Read(12);
            var row=new FinalToolObservation(127,1,12,"research_queue",1){QueueChanges=[new(0,"Test")],QueueLength=1};
            foreach(var bad in new[]{row with{QueueChanges=[new(0,"Bad\nInjected")]},row with{Seat=0},row with{Verified=2},
               row with{QueueChanges=[new(1,"Test")]},row with{QueueChanges=[new(0,"Test",1,2)]},row with{CityId=123},
               row with{QueueChanges=[new(0,new string('A',101))]},row with{RemovedFromQueue=true}})
                Assert(!Print(e,bad).Contains("queued="),"Unsafe queue text.");
            var many=Enumerable.Range(0,16).Select(i=>row with{QueueChanges=[new(0,"Note"+i+new string('a',90))]}).ToArray();
            var rendered=Print(e,many);
            Assert(rendered.Contains("Note0") && !rendered.Contains("Note11") && rendered.Contains("(+4 more tools)"),
                "Queue history exceeded the prompt budget.");
        });
    }
}
