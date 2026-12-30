using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    static void RunQueueRowTests(Action<string,Action> run)
    {
        RunQueueReceipts272(run);
        run("SR37 empty queue can mean exact immediate research completion, never implicit confirmation",()=>{
            EmpireCompleteHumanView Make(bool done)=>new(){
                Meta=new(){EmpireIndex=3,Turn=17,SandboxFrame=done?21:18,BridgeVersion="0.6.20",GameId="game",LoadId="load",
                  WorldSeed=null,IsAlive=true,WorldHeight=43,WorldWidth=76,SeatObservationSequence=done?30:27,
                  CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(done?2:1)},
                Technology=new(){QueueViewerEmpireIndex=3,QueueSource="Simulation.TechnologyQueue",QueueObserved=true,
                  ResearchStockSource="Simulation.TechnologyQueue.CurrentResourceStock",ResearchStockExact=done?171:258,
                  CompletedCount=done?2:1,QueueConstraints=[],Queue=[],AllTechnologies=[
                    new(){DefinitionName="Old",IsInQueue=false,State="Completed",InvestedScienceExact=11},
                    new(){DefinitionName="Chosen",IsInQueue=false,State=done?"Completed":"Available",EraIndex=2,
                        InvestedScienceExact=done?87:0,ResearchCostExact=87,CostExact=87},
                    new(){DefinitionName="Later",IsInQueue=false,State=done?"Available":"LockedByTechnology",InvestedScienceExact=0}]}
            };
            void Mirrors(EmpireCompleteHumanView f){
                f.Technology.CurrentResearchStock=(float?)f.Technology.ResearchStockExact;
                foreach(var n in f.Technology.AllTechnologies){
                    n.InvestedScience=(float?)n.InvestedScienceExact;
                    n.Cost=(float?)n.CostExact;
                    n.ResearchCost=(float?)n.ResearchCostExact;
                }
            }
            for(int i=0;i<56;i++){
                var a=Make(false);var b=Make(true);var x=a.Technology;var y=b.Technology;
                var q=new GameActionCommandDto{ActionId="a",ActionType="enqueue_technology",
                    Parameters=new(){{"technologyName","Chosen"},{"atTop","false"}}};
                var r=new GameActionResultDto{ActionId="a",ActionType=q.ActionType,Succeeded=true,OrderType="OrderEnqueueTechnology",
                   PostOrderResponse="Valid",OrderResponse="Valid",PostOrderResponseValue=1};
                var old=x.AllTechnologies[1];var now=y.AllTechnologies[1];
                switch(i){
                    case 1:q.Parameters["atTop"]="true";y.AllTechnologies.Reverse();break;
                    case 2:x.ResearchStockExact=87;y.ResearchStockExact=0;break;
                    case 3:old.InvestedScienceExact=12;x.ResearchStockExact=87;y.ResearchStockExact=12;break;
                    case 4:q.Parameters["technologyName"]="Other";break;
                    case 5:q.ActionId="wrong";break;
                    case 6:q.Parameters["clearQueue"]="true";break;
                    case 7:r.PostOrderResponseValue=0;break;
                    case 8:r.PostOrderResponse="Rejected";break;
                    case 9:r.FailureCode="Busy";break;
                    case 10:r.IsTimeout=true;break;
                    case 11:r.Succeeded=false;break;
                    case 12:r.OrderType="other";break;
                    case 13:r.ActionType="move_technology";break;
                    case 14:r.OrderResponse="Unknown";break;
                    case 15:b.Meta.EmpireIndex=1;break;
                    case 16:b.Meta.GameId="different";break;
                    case 17:b.Meta.LoadId="new";break;
                    case 18:b.Meta.Turn++;break;
                    case 19:b.Meta.SeatObservationSequence=a.Meta.SeatObservationSequence;break;
                    case 20:b.Meta.SandboxFrame=a.Meta.SandboxFrame;break;
                    case 21:b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc;break;
                    case 22:y.QueueViewerEmpireIndex=1;break;
                    case 23:y.QueueObserved=false;break;
                    case 24:y.QueueConstraints=null!;break;
                    case 25:y.QueueSource="AI";break;
                    case 26:y.ResearchStockSource="AI";break;
                    case 27:x.ResearchStockExact=null;break;
                    case 28:y.ResearchStockExact=171.001m;break;
                    case 29:now.InvestedScienceExact=86.99m;break;
                    case 30:old.InvestedScienceExact=null;break;
                    case 31:old.State="LockedByTechnology";break;
                    case 32:now.State="Available";break;
                    case 33:y.CompletedCount++;break;
                    case 34:y.AllTechnologies[0].State="Available";y.AllTechnologies[2].State="Completed";break;
                    case 35:old.ResearchCostExact=90;break;
                    case 36:now.CostExact=90;break;
                    case 37:now.EraIndex=3;break;
                    case 38:now.IsInQueue=true;break;
                    case 39:y.Queue.Add(new(){DefinitionName="Later",QueueIndex=0});break;
                    case 40:y.AllTechnologies[0].InvestedScienceExact=12;break;
                    case 41:y.AllTechnologies.Add(now);break;
                    case 42:old.CostExact=0;break;
                    case 43:y.AllTechnologies.RemoveAt(2);break;
                    case 44:x.CompletedCount++;break;
                    case 45:now.DefinitionName="chosen";break;
                    case 46:x.AllTechnologies[2].IsInQueue=null;break;
                    case 47:a.Meta.IsAlive=false;break;
                    case 48:b.Meta.BridgeVersion="0.6.19";break;
                }
                Mirrors(a);Mirrors(b);
                switch(i){
                    case 49:x.CurrentResearchStock=null;break;
                    case 50:y.CurrentResearchStock=172;break;
                    case 51:old.InvestedScience=-1;break;
                    case 52:now.Cost=90;break;
                    case 53:old.ResearchCost=86;break;
                    case 54:q.ActionId=r.ActionId="";break;
                    case 55:q.Parameters["technologyName"]=old.DefinitionName=now.DefinitionName="Bad\n";break;
                }
                string? proof=EditableQueueToolHandler.ImmediateResearch(a,b,q,r);
                Assert((proof!=null)==(i<4),"research proof case "+i);
                if(i==0)Assert(proof!.Contains("Science stock 258 -> 171, spent 87.") &&
                    proof.Contains("Completed technologies 1 -> 2.") && proof.Contains("No queue row remains."),proof);
                if(i==3)Assert(proof!.Contains("spent 75."),proof);
            }
        });
        run("SR37 settlement index and single camp each own page one",()=>{
            var v=FieldView(1);v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.Turn=15;v.Meta.SandboxFrame=97;
            v.Meta.GameId="game";v.Meta.LoadId="load";v.Meta.WorldSeed=null;v.Meta.CapturedAtUtc=DateTimeOffset.UtcNow;
            v.Meta.SeatObservationSequence=59;v.Meta.IsAlive=true;v.Settlements=[new(){Status="Camp",SettlementGuid=1244}];
            string Show(string? id,string page,bool ok=true)=>CityPageIdentity.SingleSelection(v,1,15,id,page,ok);
            string title="[Panel page 1/1]";
            string camp=title+"\n## Settlements & Full Build Catalogs (1)\r\n### Test (`cityId=1244`, Status=`Camp`, MainTerr=#33)";
            string index=title+"\n## Your settlements | T15 | E1 | 1 records\nTest";
            string error="ERROR [InvalidPage]: this selection has 1 page(s). Omit page or use page=1 with the same selection.";
            Assert(Show("1244",camp).Contains("Only page for targetId=\"1244\"."),"single full");
            Assert(Show(null,index).Contains("Settlement index only.") && Show("index",index)==Show("",index),"index");
            Assert(Show(null,error,false).Contains("For one settlement") && Show("1244",error,false)==error,"independent error");
            Assert(Show("1244",index)==index && Show("",camp)==camp && Show("001244",camp)==camp,"selection");
            v.Settlements[0].Status="City";Assert(Show("1244",camp)==camp,"status");
            v.Settlements.Add(v.Settlements[0]);Assert(Show(null,error,false)==error,"duplicate");
        });
        run("SR37 city page numbers follow the exact city filter without moving any content",()=>{
            var z=FieldView(0);z.Meta.BridgeVersion=ArenaRelease.Current;z.Meta.Turn=15;z.Meta.SandboxFrame=18;
            z.Meta.WorldSeed=null;z.Meta.GameId="game";z.Meta.LoadId="load";z.Meta.CapturedAtUtc=DateTimeOffset.UtcNow;
            z.Meta.SeatObservationSequence=17;z.Meta.IsAlive=true;z.Settlements=[new(){Status="City",SettlementGuid=757}];
            string head="[Panel page 1/3 | next page=2]";
            string original=head+"\nCity rows";
            string Show(string id,string page,bool ok=true)=>CityPageIdentity.Describe(z,0,15,id,page,ok);
            string full=Show("757",original);
            Assert(full.StartsWith(head+" Keep targetId=\"757\" for page=2.") && full.Contains("targetId=\"757:catalog\", page=1.") &&
                full.EndsWith("\nCity rows"),"full view "+full);
            string end=Show("757:catalog","[Panel page 2/2]\nCatalog rows");
            Assert(end=="[Panel page 2/2] Last page for targetId=\"757:catalog\".\nCatalog rows","last "+end);
            const string error="ERROR [InvalidPage]: this selection has 2 page(s). Keep the same selection and use page=1 through 2.";
            Assert(Show("757:catalog",error,false).Contains("Page count for targetId=\"757:catalog\" only."),"error");
            foreach(string name in new[]{"00757","757:catalog\nnote","757:catalog:p1","757:projects","757:queue","999","-1","summary"})
                Assert(Show(name,original)==original,"selector "+name);
            foreach(string page in new[]{"[Panel page 1/1]\nOnly","[Panel page 3/2]\nInvalid","[Panel page 1/2 | next page=3]\nOther","[Panel page ]\nX"})
                Assert(Show("757",page)==page,"malformed");
            z.Settlements.Add(z.Settlements[0]);Assert(Show("757",original)==original,"duplicate");
        });
        static (EmpireCompleteHumanView V,SettlementCompleteState City) Recruitment()
        {
            var view=FieldView(0);var m=view.Meta;
            m.IsAlive=true;m.WorldSeed=null;m.SandboxFrame=766;m.GameId="case";m.LoadId="load";m.Turn=147;
            m.SeatObservationSequence=123;m.CapturedAtUtc=DateTimeOffset.UtcNow;m.BridgeVersion="0.6.20";
            var city=new SettlementCompleteState{Status="City",SettlementGuid=1820,Population=2,QueuedPopulation=1,
                LiveMeasures=new(){QueuedPopulation=1,InvestedPopulation=1,ExactYields=new(){Population=2}},
                ObservedConstructionQueueLength=1,ConstructionQueue=[new(){QueueIndex=0,ConstructionId=1151}],
                AvailableConstructions=[new(){DefinitionName="LandUnit_One",Category="Unit",IsAvailable=true,
                    PopulationInstantExact=1,PopulationInstantCost=1,FailureFlags="None",FullFailureFlags="None"}]};
            view.Settlements=[city];return(view,city);
        }
        static string Summary(EmpireCompleteHumanView v,SettlementCompleteState town)
        {
            var sb=new System.Text.StringBuilder();HumankindArena.CliHost.RecruitmentPopulation.Append(sb,v,town);
            return sb.ToString();
        }
        run("SR37 new recruitment subtracts the queued population once without double charging invested citizens",()=>{
            var (v,c)=Recruitment();
            string Budget()=>Summary(v,c);
            Assert(Budget().Contains("2 current - 1 reserved by queue = 1 unreserved. Already invested 1 is separate."),"pre "+Budget());
            c.LiveMeasures.QueuedPopulation=2;c.QueuedPopulation=2;v.Meta.SandboxFrame++;
            Assert(Budget().Contains("F767 | 2 current - 2 reserved by queue = 0 unreserved."),"full "+Budget());
            c.LiveMeasures.InvestedPopulation=null;
            Assert(!Budget().Contains("Already invested") && Budget().Contains("0 unreserved."),"missing secondary");
        });
        run("SR37 new recruitment cannot borrow population from a stale city, missing field or broken queue",()=>{
            for(int i=0;i<19;i++){
                var(v,c)=Recruitment();
                switch(i){
                    case 0:v.Settlements.Clear();break;
                    case 1:v.Settlements.Add(c);break;
                    case 2:v.Meta.IsAlive=false;break;
                    case 3:v.Meta.WorldSeed=1;break;
                    case 4:v.UnavailableSections.Add("Settlements");break;
                    case 5:v.Meta.SeatObservationSequence=null;break;
                    case 6:c.Status="Camp";break;
                    case 7:c.QueuedPopulation=null;break;
                    case 8:c.LiveMeasures.QueuedPopulation=null;break;
                    case 9:c.LiveMeasures.QueuedPopulation=.5f;break;
                    case 10:c.LiveMeasures.ExactYields.Population=1;break;
                    case 11:c.Population=float.NaN;break;
                    case 12:c.ObservedConstructionQueueLength=null;break;
                    case 13:c.ConstructionQueue[0].QueueIndex++;break;
                    case 14:c.ConstructionQueue[0].ConstructionId=0;break;
                    case 15:c.ConstructionQueue.Add(new(){QueueIndex=1,ConstructionId=1151});c.ObservedConstructionQueueLength++;break;
                    case 16:c.LiveMeasures.QueuedPopulation=3;c.QueuedPopulation=3;break;
                    case 17:c.LiveMeasures=null;break;
                    case 18:v.Meta.GameId="";break;
                }
                Assert(Summary(v,c)=="","unsupported "+i);
            }
        });
        run("SR37 same-city add then move is refused with the current source, never silently retargeted",()=>{
            var spec=TurnToolCatalog.AllSpecs["city_queue"];
            Assert(spec.ShortDescription.Contains("wait for the next response") && spec.ShortDescription.Contains("in that city") &&
                spec.ShortDescription.Contains("0-based"),"queue sequencing missing");
            EmpireCompleteHumanView Sample(bool append){
                var v=FieldView(3);var m=v.Meta;
                m.WorldWidth=76;m.WorldHeight=43;m.BridgeVersion=ArenaRelease.Current;m.Turn=13;
                m.GameId="test";m.LoadId="same";m.WorldSeed=null;m.EmpireIndex=0;v.UnavailableSections.Clear();
                m.SandboxFrame=append?185:182;m.SeatObservationSequence=append?79:78;
                m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(m.SandboxFrame);
                v.Settlements=[new(){SettlementGuid=746,Status="City",ObservedConstructionQueueLength=append?2:1,
                    ConstructionQueue=[new(){QueueIndex=0,ConstructionId=87,DefinitionName="Granary",
                        TargetTileIndex=-1,TargetColumn=-1,TargetRow=-1}]}];
                if(append)v.Settlements[0].ConstructionQueue.Add(new(){QueueIndex=1,ConstructionId=125,
                    DefinitionName="Workshop",TargetTileIndex=-1,TargetColumn=-1,TargetRow=-1});
                return v;
            }
            var a=Sample(false);var b=Sample(true);var before=EditableQueueToolHandler.DecisionQueues.Capture(a);
            var after=EditableQueueToolHandler.DecisionQueues.Capture(b);
            foreach(bool move in new[]{true,false}){
                var plan=EditableQueueToolHandler.MakeQueuePlan(b,"q",move?
                    new(){{"op","move"},{"cityId","746"},{"from","1"},{"to","0"}}:
                    new(){{"op","remove"},{"cityId","746"},{"index","1"}},false);
                string Read(EmpireCompleteHumanView w)=>EditableQueueToolHandler.QueueChangedNotice(plan,w,before);
                var result=Read(b);
                Assert(!before.Matches(plan) && after.Matches(plan) && result.Contains("No order sent.") &&
                    result.Contains("F185 queue length 2. Current [1] is Workshop, read-only RowId=125.") &&
                    result.Contains("does not undo earlier orders") && result.Contains("746:queue") &&
                    !EditableQueueToolHandler.QueueChangedNotice(plan,b,after).Contains("RowId=") &&
                    b.Settlements[0].ConstructionQueue[1].ConstructionId==125 && plan.Orders.Count==1,"bound rejection "+result);
                for(int i=0;i<19;i++){
                    var v=Sample(true);var c=v.Settlements[0];var m=v.Meta;
                    switch(i){
                        case 0:m.GameId="else";break;
                        case 1:m.LoadId="else";break;
                        case 2:m.WorldSeed=4;break;
                        case 3:m.Turn++;break;
                        case 4:m.EmpireIndex=1;break;
                        case 5:m.SandboxFrame=182;break;
                        case 6:m.SeatObservationSequence=78;break;
                        case 7:m.CapturedAtUtc=a.Meta.CapturedAtUtc;break;
                        case 8:v.UnavailableSections.Add("Map");break;
                        case 9:c.Status="Camp";break;
                        case 10:c.ConstructionQueue[1].ConstructionId=87;break;
                        case 11:c.ConstructionQueue[1].DefinitionName="Changed";break;
                        case 12:v.Settlements.Add(c);break;
                        case 13:c.ObservedConstructionQueueLength++;break;
                        case 14:m.WorldWidth++;break;
                        case 15:c.ConstructionQueue[0].QueueIndex=1;break;
                        case 16:c.ConstructionQueue.Reverse();break;
                        case 17:m.SeatObservationSequence=null;break;
                        case 18:m.BridgeVersion="0.6.19";break;
                    }
                    Assert(!Read(v).Contains("RowId="),"unsafe source "+i);
                }
                plan.Orders[0].Parameters["settlementGuid"]="3";
                Assert(!Read(b).Contains("RowId="),"wrong city");
            }
        });
        run("SR37-29 same-name districts keep their actual IDs through a move, stale removal and same-price replacement",()=>
        {
            const string item="Extension_Base_Luxury";
            EmpireCompleteHumanView Sample(bool newer=false){
                var v=FieldView(3);
                v.Meta.WorldWidth=76;v.Meta.WorldHeight=43;v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.Turn=2;
                v.Meta.SandboxFrame=newer?297:296;v.Meta.SeatObservationSequence=newer?108:107;
                v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(v.Meta.SandboxFrame);
                v.Settlements=[new(){SettlementGuid=757,Status="City",ObservedConstructionQueueLength=3,
                    TileIndex=1193,Column=53,Row=15,MainTerritoryIndex=44,ConstructionQueue=[
                    new(){QueueIndex=0,ConstructionId=14,DefinitionName=item,TargetColumn=55,TargetRow=16,TargetTileIndex=1271,
                        InvestedProductionExact=0,ProductionCostExact=23},
                    new(){QueueIndex=1,ConstructionId=15,DefinitionName=item,TargetColumn=53,TargetRow=18,TargetTileIndex=1421,
                        InvestedProductionExact=0,ProductionCostExact=23},
                    new(){QueueIndex=2,ConstructionId=17,DefinitionName="Workshop",TargetColumn=-1,TargetRow=-1,TargetTileIndex=-1}
                ]}];
                return v;
            }
            RepeatedQueueRows Read(EmpireCompleteHumanView v)=>RepeatedQueueRows.From(v,v.Settlements[0]);
            var basis=Sample();var marked=Read(basis);
            Assert(marked.Tag(0)==" | RowId=14" && marked.Tag(1)==" | RowId=15" && marked.Tag(2)=="" &&
                marked.Hint.Contains("0-based") && marked.Hint.Contains("read-only"),"Unclear index or city row");
            var selected=EditableQueueToolHandler.DecisionQueues.Capture(basis);
            EditableQueueToolHandler.QueuePlan Plan(EmpireCompleteHumanView v,bool remove=false)=>
                EditableQueueToolHandler.MakeQueuePlan(v,"row-check",remove?
                    new(){{"op","remove"},{"index","0"},{"cityId","757"}}:
                    new(){{"op","move"},{"from","0"},{"to","1"},{"cityId","757"}},false);
            var move=Plan(basis);var remove=Plan(basis,true);
            Assert(selected.Matches(move) && selected.Matches(remove),"Original selection was lost");
            var changed=Sample(true);var rows=changed.Settlements[0].ConstructionQueue;
            (rows[0],rows[1])=(rows[1],rows[0]);rows[0].QueueIndex=0;rows[1].QueueIndex=1;
            Assert(Read(changed).Tag(0)==" | RowId=15" && Read(changed).Tag(1)==" | RowId=14" &&
                EditableQueueToolHandler.MatchesQueueEdit(basis,changed,move.Orders,false) &&
                !selected.Matches(Plan(changed,true)) && !selected.Matches(Plan(changed)),
                "A stale index could select the other district");
            string? Cue(EmpireCompleteHumanView current,EditableQueueToolHandler.QueuePlan action)=>
                EditableQueueToolHandler.ObservedCityEdit(basis,current,action.Orders.Single());
            Assert(Cue(changed,move)=="City queue edit | city 757 | Extension_Base_Luxury @ (55,16) | row 14 | moved [0] -> [1] | F296 -> F297",
                "Repeated district move lacked observed source and destination");
            var removed=Sample(true);var town=removed.Settlements[0];
            town.ConstructionQueue.RemoveAt(0);town.ObservedConstructionQueueLength=2;
            for(int i=0;i<2;i++)town.ConstructionQueue[i].QueueIndex=i;
            Assert(Cue(removed,remove)=="City queue edit | city 757 | Extension_Base_Luxury @ (55,16) | row 14 | removed from [0] | F296 -> F297",
                "Removed row identified by the successor");
            town.ConstructionQueue[0].ConstructionId=14;
            Assert(Cue(removed,remove)==null,"Removed alternative accepted");
            town.ConstructionQueue[0].ConstructionId=15;town.MainTerritoryIndex=45;
            Assert(Cue(removed,remove)==null,"Changed city center");
            town.MainTerritoryIndex=44;removed.Meta.CapturedAtUtc=basis.Meta.CapturedAtUtc;
            Assert(Cue(removed,remove)==null,"Non-advancing clock");
            rows[0].ConstructionId=99;
            Assert(!EditableQueueToolHandler.MatchesQueueEdit(basis,changed,move.Orders,false),"Price and tile concealed a replaced row");
            var same=Sample(true);same.Settlements[0].ConstructionQueue[0].InvestedProductionExact=3;
            Assert(selected.Matches(Plan(same)),"Progress alone changed the identity");
            foreach(Action<EmpireCompleteHumanView> alter in new Action<EmpireCompleteHumanView>[]{
                x=>x.Settlements.Add(x.Settlements[0]),x=>x.Settlements[0].ObservedConstructionQueueLength=1,
                x=>x.Meta.LoadId="",x=>x.Meta.GameId="",x=>x.Meta.SandboxFrame=-1,
                x=>x.Settlements[0].ConstructionQueue[0].ConstructionId=0,
                x=>x.Settlements[0].ConstructionQueue[0].ConstructionId=15,
                x=>x.Settlements[0].ConstructionQueue[0].TargetColumn=53,
                x=>x.Settlements[0].ConstructionQueue[1].TargetTileIndex=1271,
                x=>x.Settlements[0].ConstructionQueue[1].QueueIndex=0,
                x=>x.Settlements[0].ConstructionQueue[2].TargetRow=1,
                x=>x.Settlements[0].ConstructionQueue[1].DefinitionName="Different"}){
                var sample=Sample();alter(sample);var result=Read(sample);
                Assert(result.Hint=="" && result.Tag(0)=="" && result.Tag(1)=="","Incomplete or ambiguous row exposed");
            }
            Assert(RepeatedQueueRows.From(basis,Sample().Settlements[0]).Hint=="","Foreign list reattached");
            var conflict=Sample(true);
            conflict.Settlements[0].ConstructionQueue[0].TargetColumn=53;
            Assert(!EditableQueueToolHandler.DecisionQueues.Capture(conflict).Matches(remove),
                "A contradictory coordinate was bound to a position");
            bool refused=false;
            try{Plan(conflict,true);}catch(EditableQueueToolHandler.QueueInputException ex){refused=ex.Code=="QueueUnverified";}
            Assert(refused,"Fresh plan accepted an ambiguous site");
            int dispatches=0;
            var stopped=EditableQueueToolHandler.ExecuteSteps(conflict,remove,(_,_)=>Task.CompletedTask,
                _=>{dispatches++;return Task.FromResult(new GameActionResultDto());},
                _=>Task.FromResult<EmpireCompleteHumanView?>(null),CancellationToken.None).GetAwaiter().GetResult();
            Assert(dispatches==0 && !stopped.Succeeded && stopped.ErrorCode=="QueueChanged","An ambiguous edit was dispatched");
        });
    }
}
