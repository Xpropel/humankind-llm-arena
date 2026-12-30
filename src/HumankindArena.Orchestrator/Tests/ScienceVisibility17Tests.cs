using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunScienceVisibility17Tests(Action<string,Action> Run)
    {
        RunScienceCensus20Tests(Run);
        const string head="Technology_Era3_05";
        const string tail="Technology_Era3_06";
        static EmpireCompleteHumanView Opening()
        {
            var v=TacticalView(1);
            v.Military.ActiveBattles.Clear();
            v.Technology=new TechnologyCompleteState{QueueObserved=false,AllTechnologies=[
                new(){DefinitionName=head,State="Available",CostExact=777m},
                new(){DefinitionName=tail,State="Available"}]};
            return v;
        }
        static TechnologyCompleteState Sample(bool native=true)
        {
            string source=native ? ResearchVisibility.Department : ResearchVisibility.Ai;
            var s=new TechnologyCompleteState
            {
                QueueSource=source,QueueViewerEmpireIndex=1,ResearchStockSource=source+".CurrentResourceStock",
                ResearchStockExact=native ? 21.001m : null,CurrentResearchStock=native ? 21.001f : 0f,
                ResearchNetExact=25.001m,ResearchNet=25.001f,
                Queue=[new(){QueueIndex=0,DefinitionName=head,EraIndex=3,CostExact=99.001m,Cost=99.001f,
                    InvestedScienceExact=78m,InvestedScience=78,ExactTurnsRemaining=native ? 0 : null},
                    new(){QueueIndex=1,DefinitionName=tail,EraIndex=3,CostExact=450m,Cost=450,
                    InvestedScienceExact=0,InvestedScience=0}]
            };
            if(native)s.QueueConstraints=[new(){Parent=head,Child=tail}];
            return s;
        }
        static Dictionary<string,bool> Enqueued()=>new(){{head,true},{tail,true}};
        static bool Rejected(EmpireCompleteHumanView v)
        {
            try {PlayerViewBoundary.Check(v,1,"unit-test");return false;}
            catch(InvalidDataException){return true;}
        }

        Run("Progression10. Research head index and alternatives require a bound queue, matching public node and viewer",()=>
        {
            var v=Opening();
            var t=v.Technology;
            var n=t.AllTechnologies[0];
            n.Prerequisites=[tail];
            ResearchVisibility.RecordPrerequisite(n,true);
            CurrentTechnologyInfoDto Header()=>new(){TechnologyDefinitionName=head,TechnologyEraIndex=3,
                TechnologyState="Available",ResearchCostExact=99.001m};
            var ui=Header();
            ResearchVisibility.PublishHead(v,1,ui);
            Assert(v.Meta.EmpireInfo.CurrentTechnologyInfo==null && ui.IndexInQueue==null,"Unobserved queue became index zero.");
            Assert(ResearchVisibility.TryPublish(v,Sample(),Enqueued()),"Native queue missing.");
            ResearchVisibility.PublishHead(v,0,ui);
            Assert(v.Meta.EmpireInfo.CurrentTechnologyInfo==null,"Wrong viewer bound queue.");
            ResearchVisibility.PublishHead(v,1,ui);
            Assert(ui.IndexInQueue==0 && ui.PrerequisiteTechnologyNames.SequenceEqual(new[]{tail}) &&
                !ReferenceEquals(ui.PrerequisiteTechnologyNames,n.Prerequisites) && !Rejected(v),"Missing public card.");
            ui.PrerequisiteTechnologyNames.Add("unseen");
            Assert(Rejected(v) && n.Prerequisites.Count==1,"Injected predecessor escaped the guard.");
            foreach(int problem in Enumerable.Range(0,4))
            {
                var old=Header();
                if(problem==0)old.TechnologyDefinitionName=tail;
                if(problem==1)old.TechnologyEraIndex=4;
                if(problem==2)old.TechnologyState="Completed";
                if(problem==3)old.ResearchCostExact=0;
                ResearchVisibility.PublishHead(v,1,old);
                Assert(v.Meta.EmpireInfo.CurrentTechnologyInfo==null && old.IndexInQueue==null,
                    "A stale presentation header was combined with another queue.");
            }
            var noParents=Header();
            n.Prerequisites=["unseen"];
            ResearchVisibility.PublishHead(v,1,noParents);
            Assert(noParents.IndexInQueue==0 && noParents.PrerequisiteTechnologyNames==null,"A hidden parent was published.");
            n.Prerequisites=[];
            ResearchVisibility.PublishHead(v,1,noParents);
            Assert(noParents.PrerequisiteTechnologyNames is { Count:0 },"Known empty parent list disappeared.");
            n.PrerequisiteSatisfied=null;
            ResearchVisibility.PublishHead(v,1,noParents);
            Assert(noParents.PrerequisiteTechnologyNames==null,"Unknown predecessor list became empty.");
            var source=V065Code("src/HumankindLLMBridge/Extractors/EmpireInfoFacts.cs");
            Assert(!source.Contains("uiTech.IndexInQueue") && !source.Contains("uiTech.IsInQueue") &&
                source.Contains("ResearchVisibility.PublishHead("),"Uninitialized EmpireInfo fields still certify queue membership.");
        });
        Run("Progression10. The native prerequisite verdict overrides incomplete alternatives on every research panel",()=>
        {
            var v=Opening();
            var n=v.Technology.AllTechnologies[0];
            n.EraIndex=3;n.State="LockedByEra";n.Prerequisites=[tail,"other"];
            ResearchVisibility.RecordPrerequisite(n,false);
            Assert(n.UnsatisfiedPrerequisites.SequenceEqual(n.Prerequisites),"An unmet alternative was dropped.");
            ResearchVisibility.RecordPrerequisite(n,true);
            Assert(n.UnsatisfiedPrerequisites.Count==0 && n.Prerequisites.Count==2,"A satisfied alternative is still labelled missing.");
            n.UnsatisfiedPrerequisites=[tail];
            v.Technology.AllTechnologies[1].State="Completed";
            v.Technology.AllTechnologies.Add(new(){DefinitionName="other",EraIndex=2,State="Completed"});
            v.EraAndCulture.CurrentEraIndex=2;
            foreach(string? selection in new string?[]{null,"era:3",head})
            {
                string panel=EnginePanelInspector.InspectPanel(v,"research",selection);
                Assert(panel.Contains(head) && !panel.Contains("missing prereqs:") && !panel.Contains("Missing: [") &&
                    !panel.Contains("Unsatisfied prerequisites") && panel.Contains("LockedByEra"),panel);
            }
            Assert(!V065Code("src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.cs")
                .Contains("node.UnsatisfiedPrerequisites.Add"),"An AI row bypassed the native test.");
        });

        Run("Science17. Contact masks preserve real zero and known identities but hide every anonymous position and count",()=>
        {
            var m=Opening().Meta;
            const int known=1<<2;
            foreach(int value in new[]{0,known})
                Assert(ResearchVisibility.Project(m,1,head,value,out int? raw)==null && raw==value,
                    "A real native reading was suppressed.");
            foreach(int value in new[]{1<<1,1<<4,-1})
                Assert(ResearchVisibility.Project(m,1,head,value,out int? raw)==null && raw==null,
                    "A self bit or out-of-range mask was published.");
            Assert(ResearchVisibility.Project(m,2,head,known,out int? wrong)==null && wrong==null,"Swapped viewer.");
            m.KnownFameStandings.RemoveAll(s=>s.IsSelf);
            Assert(ResearchVisibility.Project(m,1,head,known,out int? unbound)==null && unbound==null,
                "Contributor data escaped without a matching self observation.");
            m.KnownFameStandings.Add(new(){IsSelf=true,EmpireIndex=1});
            string? previous=null;
            foreach(int hidden in new[]{1,8,9})
            {
                var anon=ResearchVisibility.Project(m,1,head,known|hidden,out int? raw);
                Assert(raw==null && anon?.HasUnidentifiedContributor==true && anon.KnownEmpireIndices.SequenceEqual([2]) &&
                    ResearchVisibility.Safe(m,head,null,anon),"Unknown contributor identity escaped.");
                string wire=JsonSerializer.Serialize(anon);
                Assert(previous==null || previous==wire,"Unknown position or cardinality changed the player DTO.");
                previous=wire;
            }
            var only=ResearchVisibility.Project(m,1,head,9,out int? any);
            Assert(any==null && only.KnownEmpireIndices.Count==0 && only.HasUnidentifiedContributor==true,
                "An anonymous contribution was lost or disclosed.");
        });
        Run("Science17. The player boundary rejects masked identities from both sources and swapped contribution records",()=>
        {
            var v=Opening();
            var n=v.Technology.AllTechnologies[0];
            Assert(!Rejected(v),"Valid viewer rejected.");
            n.OtherEmpireContributingFlag=1;
            Assert(Rejected(v),"Unknown technology-tree identity forwarded.");
            n.OtherEmpireContributingFlag=null;
            var current=new CurrentTechnologyInfoDto{TechnologyDefinitionName=head,IndexInQueue=0,OtherEmpireContributingFlag=8};
            v.Meta.EmpireInfo.CurrentTechnologyInfo=current;
            Assert(Rejected(v),"Unknown current research identity forwarded.");
            current.AnonymousResearchContributors=ResearchVisibility.Project(v.Meta,1,head,5,out var raw);
            current.OtherEmpireContributingFlag=raw;
            Assert(!Rejected(v),"Anonymous collaboration hidden.");
            var record=current.AnonymousResearchContributors;
            record.ViewerEmpireIndex=3;
            Assert(Rejected(v),"Wrong owner accepted.");
            record.ViewerEmpireIndex=1;
            record.TechnologyDefinitionName=tail;
            Assert(Rejected(v),"Wrong definition accepted.");
            record.TechnologyDefinitionName=head;
            record.KnownEmpireIndices.Add(3);
            Assert(Rejected(v),"A contact not known by this player was disclosed.");
        });
        Run("P11 science uses native integer timers and never fills a missing viewer clock",()=>
        {
            var v=Opening();v.Meta.BridgeVersion=ArenaRelease.Current;
            var x=Sample();
            x.Queue[1].ExactTurnsRemaining=16777217;
            Assert(ResearchVisibility.TryPublish(v,x,Enqueued()),"Native timer sample did not bind.");
            var node=v.Technology.AllTechnologies[1];
            var row=v.Technology.Queue[1];
            Assert(ResearchVisibility.DurationMirror(0)==0 && ResearchVisibility.DurationMirror(-1)==null &&
                ResearchVisibility.DurationMirror(int.MaxValue)==null && node.ExactTurnsRemaining==16777217 &&
                !node.TurnsRemainingEstimate.HasValue && ResearchQueueTiming.NodeEta(v,node)!.Contains("16777217t"),
                "The float alias replaced an integer timer or published a sentinel.");
            Assert(ResearchQueueTiming.Turns(v,v.Technology.Queue[0])==0 &&
                ResearchQueueTiming.Turns(v,row)==16777217 && ResearchQueueTiming.Turns(v,new(){
                    DefinitionName=tail,QueueIndex=1,ExactTurnsRemaining=44})==null,
                "A native zero was dropped or a stale queue row survived.");
            v.Technology.QueueViewerEmpireIndex=2;
            Assert(ResearchQueueTiming.Turns(v,row)==null,"A timer crossed to another seat.");
            v.Technology.QueueViewerEmpireIndex=1;
            var alone=new TechnologyNodeDto{DefinitionName="Research_Standalone",State="Available",
                ExactTurnsRemaining=0,CostExact=123,InvestedScienceExact=0,IsInQueue=false};
            Assert(ResearchQueueTiming.NodeEta(v,alone)!.Contains("0t"),"An unqueued native zero was lost.");
            alone.ExactTurnsRemaining=null;alone.TurnsRemainingEstimate=55;
            Assert(ResearchQueueTiming.NodeEta(v,alone)==null && ResearchQueueTiming.Preview(v,123,0)=="ETA unavailable",
                "A missing item timer was reconstructed from a float or rate.");
            var ai=Opening();ai.Meta.BridgeVersion=ArenaRelease.Current;
            Assert(ResearchVisibility.TryPublish(ai,Sample(false),null) &&
                ResearchQueueTiming.Turns(ai,ai.Technology.Queue[0])==null &&
                ResearchQueueTiming.Label(ai,ai.Technology.Queue[1])=="ETA unavailable",
                "AI queue fallback published a synthetic timer.");
        });
        Run("ScienceRead. A locked item in the queue cannot be added again, even at zero investment",()=>
        {
            var v=Opening();v.Meta.BridgeVersion="0.6.20";
            var n=v.Technology.AllTechnologies[1];
            n.State="LockedByTechnology";n.IsPrerequisiteLocked=true;n.Prerequisites=[head];
            ResearchVisibility.RecordPrerequisite(n,false);
            Assert(ResearchVisibility.TryPublish(v,Sample(),Enqueued()) && ResearchVisibility.Scoped(v),"Invalid sample.");
            string receipt=EditableQueueToolHandler.FormatLiveResearchQueueTimeline(v);
            foreach(bool high in new[]{false,true})
            {
                string Page(string? id)=>EnginePanelInspector.InspectPanel(v,"research",id,null,null,null,null,high);
                foreach(string id in new[]{tail,"era:3"})
                {
                    string p=Page(id);
                    Assert(p.Contains("LockedByTechnology (queued)") && p.Contains("Queue [1]") &&
                        p.Contains("Game queue link from "+head) && p.Contains("Already queued. Skip add/top.") &&
                        p.Contains("Check the returned slot.") && !p.Contains("on enqueue."),p);
                }
                string overview=Page(null);
                Assert(overview.Contains("Use add/top only for unqueued entries.") &&
                    overview.Contains("zero-investment entry") && !overview.Contains("LockedByTechnology can be submitted") &&
                    !Page("completed").Contains(tail),overview);
            }
            foreach(string op in new[]{"add","top"})
            {
                try
                {
                    EditableQueueToolHandler.MakeQueuePlan(v,"test",new(){["op"]=op,["tech"]=tail},true);
                    Assert(false,"A queued item could be added twice.");
                }
                catch(EditableQueueToolHandler.QueueInputException e){Assert(e.Code=="AlreadyQueued",e.Code);}
            }
            Assert(receipt==EditableQueueToolHandler.FormatLiveResearchQueueTimeline(v) && n.IsInQueue==true &&
                n.InvestedScienceExact==0 && v.Technology.Queue.Count==2,"Rendering changed the order or progress.");
            v.Meta.BridgeVersion="0.6.19";
            Assert(EnginePanelInspector.InspectPanel(v,"research",tail).Contains("on enqueue."),"Archive text changed.");
        });
        Run("ScienceRead. Keep unqueued advice, separate a pending Available entry from completion",()=>
        {
            var v=Opening();v.Meta.BridgeVersion="0.6.20";
            var s=Sample();s.Queue.RemoveAt(1);s.QueueConstraints.Clear();
            var n=v.Technology.AllTechnologies[1];n.State="LockedByTechnology";n.Prerequisites=[head];
            ResearchVisibility.RecordPrerequisite(n,false);
            Assert(ResearchVisibility.TryPublish(v,s,new Dictionary<string,bool>{{head,true},{tail,false}}),"Missing queue.");
            string detail=EnginePanelInspector.InspectPanel(v,"research",tail);
            Assert(detail.Contains("on enqueue.") && !detail.Contains("Skip add/top.") &&
                EditableQueueToolHandler.MakeQueuePlan(v,"test",new(){["op"]="add",["tech"]=tail},true)
                    .Orders.Single().Parameters["technologyName"]==tail,detail);
            Assert(!EnginePanelInspector.InspectPanel(v,"research",null).Contains("zero-investment entry"),
                "A zero ETA became zero investment.");
            v=Opening();v.Meta.BridgeVersion="0.6.20";
            Assert(ResearchVisibility.TryPublish(v,Sample(),Enqueued()),"Missing Available rows.");
            Assert(EnginePanelInspector.InspectPanel(v,"research",null).Contains("zero-investment entry") &&
                EnginePanelInspector.InspectPanel(v,"research",tail).Contains("Available (queued)") &&
                !EnginePanelInspector.InspectPanel(v,"research","completed").Contains(tail),"Membership promoted to completion.");
            v.Technology.AllTechnologies[1].InvestedScienceExact=v.Technology.Queue[1].InvestedScienceExact=null;
            v.Technology.AllTechnologies[1].InvestedScience=v.Technology.Queue[1].InvestedScience=null;
            Assert(!EnginePanelInspector.InspectPanel(v,"research",null).Contains("zero-investment entry"),
                "Missing investment became zero.");
        });
        Run("ScienceRead. No department advice from fallback, conflicting, incomplete or foreign observations",()=>
        {
            foreach(int fault in Enumerable.Range(0,7))
            {
                var v=Opening();v.Meta.BridgeVersion="0.6.20";
                var t=v.Technology;var n=t.AllTechnologies[1];n.State="LockedByTechnology";n.Prerequisites=[head];
                ResearchVisibility.RecordPrerequisite(n,false);
                Assert(ResearchVisibility.TryPublish(v,Sample(fault!=0),fault==0 ? null! : Enqueued()),"Missing fixture.");
                if(fault==1)t.QueueViewerEmpireIndex=2;
                if(fault==2)t.QueueObserved=false;
                if(fault==3)n.IsInQueue=null;
                if(fault==4)v.UnavailableSections.Add("Domain5.Technology");
                if(fault==5)t.Queue[1].QueueIndex=0;
                if(fault==6)n.InvestedScienceExact=40;
                string p=EnginePanelInspector.InspectPanel(v,"research",tail);
                Assert(p.Contains("Verify queue membership") && !p.Contains("on enqueue.") && !p.Contains("Skip add/top.") &&
                    !EnginePanelInspector.InspectPanel(v,"research",null).Contains("zero-investment entry"),p);
            }
        });
        Run("P11 science preflight locates the requested row without implying partial dispatch",()=>
        {
            var v=Opening();v.Meta.BridgeVersion=ArenaRelease.Current;
            var t=v.Technology;t.QueueObserved=true;t.QueueSource=ResearchVisibility.Department;
            t.QueueViewerEmpireIndex=1;t.QueueConstraints=[];t.AllTechnologies.ForEach(n=>n.IsInQueue=false);
            var request=new Dictionary<string,string>{{"op","add"}};
            void Check(string second,string code,string reason)
            {
                request["techs"]=JsonSerializer.Serialize(new[]{head,second});
                try
                {
                    EditableQueueToolHandler.MakeQueuePlan(v,"test",request,true);
                    Assert(false,"An invalid batch produced an executable plan.");
                }
                catch(EditableQueueToolHandler.QueueInputException ex)
                {
                    Assert(ex.Code==code && ex.Message.Contains("2/2") && ex.Message.Contains(reason) &&
                        ex.Message.Contains("No order sent") && t.Queue.Count==0,ex.Message);
                }
            }
            Check("Technology_Era3_99","UnknownTechnology","absent");
            Check(head,"AlreadyQueued","twice");
            t.AllTechnologies[1].State="LockedByEra";Check(tail,"TechnologyUnavailable","LockedByEra");
            t.AllTechnologies[1].State="Completed";Check(tail,"TechnologyUnavailable","Completed");
            t.AllTechnologies[1].State="LockedByTechnology";
            var plan=EditableQueueToolHandler.MakeQueuePlan(v,"test",request,true);
            Assert(plan.Orders.Select(x=>x.Parameters["technologyName"]).SequenceEqual(new[]{head,tail}),
                "A valid parent chain was guessed, reordered or pruned.");
        });
        Run("Science17. Native queue binds ordered rows, stock and timers without a stale price or cumulative estimate",()=>
        {
            var v=Opening();
            v.Meta.EmpireInfo.CurrentTechnologyInfo=new(){TechnologyDefinitionName=head,IndexInQueue=0,ResearchCostExact=777m,
                NumberOfRemainingResearchTurn=77,OtherEmpireContributingFlag=4};
            Assert(ResearchVisibility.TryPublish(v,Sample(),Enqueued()) && !Rejected(v),"Bound native sample rejected.");
            var t=v.Technology;
            Assert(t.QueueObserved==true && t.Queue.Count==2 && t.QueueConstraints.Single().Child==tail &&
                t.AllTechnologies.All(n=>n.IsInQueue==true) && ResearchQueueTiming.ObservedStock(t)==21.001m &&
                ResearchQueueTiming.Cost(v,t.Queue[0])==99.001m && ResearchQueueTiming.Turns(v,t.Queue[0])==0 &&
                ResearchQueueTiming.Turns(v,t.Queue[1])==null,"The UI mirror or an estimate overrode a queue reading.");
            string queue=EditableQueueToolHandler.FormatLiveResearchQueueTimeline(v);
            Assert(queue.Contains("Science department") && queue.Contains("Game ETA 0t") &&
                queue.Contains("ETA unavailable") && !queue.Contains("Cumul"),queue);
            var panel=EnginePanelInspector.InspectPanel(v,"research",head);
            Assert(panel.Contains("contributors E2"),panel);
            t.Queue[0].CostExact=777m;
            Assert(Rejected(v),"Mixed item sources accepted.");
            t.Queue[0].CostExact=99.001m;
            t.QueueViewerEmpireIndex=2;
            Assert(Rejected(v),"Foreign research queue accepted.");
        });
        Run("Science17. Rejecting an incomplete department queue leaves a standalone AI group and no L1 links or timers",()=>
        {
            foreach(var mutate in new Action<TechnologyCompleteState>[]{
                s=>s.Queue[1].DefinitionName="Invisible",s=>s.Queue[1].QueueIndex=0,s=>s.QueueViewerEmpireIndex=2,
                s=>s.QueueConstraints[0].Parent="Unknown",s=>s.ResearchStockSource="EmpireInfo.ResearchStock",
                s=>s.Queue[1].DefinitionName=head,s=>s.Queue[1].ExactTurnsRemaining=int.MaxValue})
            {
                var v=Opening();
                var sample=Sample();
                mutate(sample);
                Assert(!ResearchVisibility.TryPublish(v,sample,Enqueued()) && v.Technology.Queue.Count==0 &&
                    v.Technology.AllTechnologies[0].CostExact==777m && v.Technology.ResearchStockExact==null,
                    "An incomplete queue wrote partial data.");
                Assert(ResearchVisibility.TryPublish(v,Sample(false),null!) && !Rejected(v),"Independent AI group lost.");
                var t=v.Technology;
                Assert(t.QueueSource==ResearchVisibility.Ai && t.QueueConstraints==null && t.ResearchStockExact==null &&
                    t.CurrentResearchStock==0f && t.Queue.All(r=>r.ExactTurnsRemaining==null) &&
                    t.AllTechnologies.All(n=>n.IsInQueue==null),"Mixed snapshot data in the AI fallback.");
                string panel=EnginePanelInspector.InspectPanel(v,"research",head);
                Assert(panel.Contains("AI snapshot") && panel.Contains("Queue [0]") &&
                    !EnginePanelInspector.FormatResearchSelectableMenu(v).Contains(head),panel);
                Assert(!ResearchVisibility.TryPublish(v,Sample(),Enqueued()),"A second source replaced a bound group.");
            }
        });
        Run("Science17. Empty and unread research queues differ and an unread group cannot prove a removal",()=>
        {
            var v=Opening();
            var empty=Sample();
            empty.Queue.Clear();empty.QueueConstraints.Clear();
            Assert(!ResearchVisibility.TryPublish(v,empty,Enqueued()),"Mismatched queue flags accepted.");
            Assert(EditableQueueToolHandler.FormatLiveResearchQueueTimeline(v).Contains("unavailable"),"False empty queue.");
            Assert(ResearchVisibility.TryPublish(v,empty,new Dictionary<string,bool>{{head,false},{tail,false}}) &&
                EditableQueueToolHandler.FormatLiveResearchQueueTimeline(v).Contains("EMPTY"),"Observed empty queue lost.");
            string read=V065Source("src/HumankindArena.Orchestrator/Tools/Queues/QueueEvidence.cs");
            Assert(read.Contains("view.Technology.QueueObserved == false) return false;", StringComparison.Ordinal) ||
                   read.Contains("if(view.Technology.QueueObserved==false)return false;", StringComparison.Ordinal),
                "Unobserved queues can prove clear.");
            string bridge=V065Source("src/HumankindLLMBridge/Extractors/ScienceQueueFacts.cs");
            Assert(bridge.Contains("GetNumberOfRemainingResearchTurn") && bridge.Contains("ReferenceEquals(owner,ResearchFields.Entity") &&
                bridge.Contains("order.SequenceEqual(indices)") && bridge.Contains("ReferenceEquals(owner?.GetValue(q),me)"),
                "The native queue and AI queue must independently bind the acting viewer.");
        });
    }
}
