using HumankindArena.CliHost;
using HumankindArena.Contracts;
using QueueTool=HumankindArena.Orchestrator.Tools.EditableQueueToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunResearchPaths17Tests(Action<string,Action> Run)
    {
        const string complete="Technology_Era6_06",other="Technology_Era6_11",item="Technology_Era6_19";
        static EmpireCompleteHumanView Opening(bool unlocked)
        {
            var v=TacticalView(1);
            v.Meta.Turn=252;
            v.EraAndCulture.CurrentEraIndex=6;
            v.Technology.QueueConstraints=new();
            v.Technology.AllTechnologies=new()
            {
                new(){DefinitionName=complete,State=unlocked?"Completed":"Available",EraIndex=6},
                new(){DefinitionName=other,State="Available",EraIndex=6},
                new(){DefinitionName=item,State=unlocked?"Available":"LockedByTechnology",Prerequisites=[complete,other],
                    UnsatisfiedPrerequisites=[other],PrerequisiteSatisfied=unlocked,EraIndex=6},
                new(){DefinitionName="Technology_Era6_23",State="Available",EraIndex=6},
                new(){DefinitionName="Technology_Era6_15",State="Available",EraIndex=6}
            };
            foreach(var row in v.Technology.AllTechnologies)row.IsInQueue=false;
            return v;
        }
        static void Enqueued(EmpireCompleteHumanView v,params string[] names)
        {
            foreach(string name in names)
            {
                v.Technology.Queue.Add(new(){DefinitionName=name,QueueIndex=v.Technology.Queue.Count});
                v.Technology.AllTechnologies.Single(t=>t.DefinitionName==name).IsInQueue=true;
            }
            v.Meta.SandboxFrame++;
        }
        Run("The technology screen uses this seat's native unlocks, not a global family or a formatted legacy string",()=>
        {
            var v=Opening(true);
            var n=v.Technology.AllTechnologies[2];
            n.ExactUnlocks.Add("OtherCivilizationOnly");
            n.AnonymousResearchContributors=ResearchVisibility.Project(v.Meta,v.Meta.EmpireIndex,n.DefinitionName,
                (1<<2)|(1<<0),out var visibleMask);
            n.OtherEmpireContributingFlag=visibleMask;
            n.NativeUnlocks=[
                new(){UnlockType="Constructible",UnlockElementName="AirUnit_Own",UnlockCategory="Military",Amount=0},
                new(){UnlockType="FameGain",UnlockElementName="",UnlockCategory="Fame",Amount=0m},
                new(){UnlockType="Resource",UnlockElementName="Strategic08",UnlockCategory="Resource"},
                new(){UnlockType="Action",UnlockElementName="OwnAction",UnlockCategory="None"}];
            var panel=EnginePanelInspector.InspectPanel(v,"research",item);
            Assert(panel.Contains("AirUnit_Own") && panel.Contains("Strategic08") && panel.Contains("OwnAction") &&
                panel.Contains("FameGain amount=0") && !panel.Contains("OtherCivilizationOnly") &&
                !panel.Contains("contributors E0") && panel.Contains("contributors E2") && panel.Contains("unidentified contributions"),panel);
            Assert(EnginePanelInspector.InspectPanel(v,"research","unlock:AirUnit_Own").Contains(item),
                "A native constructible was not searchable.");
            n.NativeUnlocks.Clear();
            string empty=EnginePanelInspector.InspectPanel(v,"research",item);
            Assert(!empty.Contains("OtherCivilizationOnly") && empty.Contains("No unlocks listed"),empty);
            var src=V065Source("src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.cs");
            Assert(!src.Contains("dataSnap.Constructibles") && !src.Contains("exactUnlocksByTechDef"),
                "The global constructible catalog was joined into this player's unlocks.");
        });
        Run("Current research effects remain structured. A model cannot receive a second legacy text source",()=>{
            var v=FieldView(1);v.Meta.BridgeVersion="0.6.20";
            v.Technology=new(){AllTechnologies=[new(){DefinitionName="Study",State="Available"}]};
            var node=v.Technology.AllTechnologies.Single();
            Assert(node.DefinitionEffects==null && ResearchVisibility.Scoped(v) &&
                !NarrativeEffects.Technology(node).Any(),"Empty card synthesized effects.");
            node.PublicEffects=[new(){Kind="SimulationEventEffect_AddResearch",Amount=0}];
            Assert(ResearchVisibility.Scoped(v) && NarrativeEffects.Technology(node).Single().Contains("0"),
                "Lost an observed zero amount.");
            node.DefinitionEffects=["not authorized"];
            Assert(!ResearchVisibility.Scoped(v) && !string.Join("",NarrativeEffects.Technology(node)).Contains("not authorized"),
                "Untrusted text crossed the current technology boundary.");
            v.Meta.BridgeVersion="0.6.19";node.NativeUnlocks=null;node.PublicEffects=[];
            Assert(ResearchVisibility.Scoped(v) && NarrativeEffects.Technology(node).Single()=="not authorized","Lost a legacy replay.");
        });
        Run("Research 19: the Assyrian technology card cannot acquire Nubian archers from a family list",()=>
        {
            var v=Opening(true);
            var node=v.Technology.AllTechnologies[2];
            const string own="LandUnit_Era1_Common_Archers",foreign="LandUnit_Era1_Nubia_NubianArchers";
            node.NativeUnlocks=[new(){UnlockType="Constructible",UnlockElementName=own}];
            node.PublicEffects=[new(){Kind="SimulationEventEffect_UnlockConstructible",DefinitionNames=[own,foreign]},
                new(){Kind="SimulationEventEffect_ProhibitAction",DefinitionNames=["BuyoutWithPopulation"]}];
            node.DefinitionEffects=["UnlockConstructible:"+foreign];
            var panel=EnginePanelInspector.InspectPanel(v,"research",item);
            Assert(panel.Contains(own) && !panel.Contains(foreign) && panel.Contains("ProhibitAction:BuyoutWithPopulation") &&
                !EnginePanelInspector.InspectPanel(v,"research","unlock:"+foreign).Contains(item),
                "A different faction's unit re-entered the technology card or search index.");
            node.PublicEffects.Clear();
            Assert(!NarrativeEffects.Technology(node).Any(),"Legacy text bypassed the observed technology card.");
            string extract=V065Code("src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.cs");
            string science=V065Code("src/HumankindLLMBridge/Extractors/SciencePrerequisites.cs");
            string empire=V065Code("src/HumankindLLMBridge/Extractors/EmpireInfoFacts.cs");
            Assert(extract.Contains("if (effect is SimulationEventEffect_UnlockConstructible) continue") &&
                !science.Contains("n.UnlockedActions.Add(row.UnlockElementName)") &&
                !empire.Contains("node.UnlockedActions.Add(actionName)") &&
                empire.Contains("ReferenceEquals(ResearchFields.Owner?.GetValue(dept),simEmpire)"),
                "A presentation override or an unbound science agency was treated as a positive action grant.");
        });

        Run("An unverified technology row never means the player has an empty queue",()=>
        {
            var v=Opening(true);
            foreach(var row in v.Technology.AllTechnologies)row.IsInQueue=null;
            string panel=EnginePanelInspector.InspectPanel(v,"research",item);
            Assert(panel.Contains("queue status unavailable") && !panel.Contains("Research now:") &&
                !EnginePanelInspector.FormatResearchSelectableMenu(v).Contains("already in your Research Queue"),
                "A missing department flag became a negative reading.");
        });
        Run("Opening signatures preserve unknown queue readings, queue links and actual trade losses",()=>
        {
            var v=Opening(true);
            var input=new Dictionary<int,EmpireCompleteHumanView>{{1,v}};
            string Hash()=>ScenarioPlan.Fingerprint(input);
            string baseline=Hash();
            var node=v.Technology.AllTechnologies[0];
            node.IsInQueue=null;
            Assert(Hash()!=baseline,"Unknown native queue state was conflated with false.");
            node.IsInQueue=false;
            v.Technology.AllTechnologies.Reverse();
            Assert(Hash()==baseline,"A change in display order changed the experiment.");
            v.Technology.QueueConstraints=null;
            Assert(Hash()!=baseline,"An unknown link list was conflated with zero links.");
            var offer=new TradedResourceOfferDto {ResourceName="Resource01",PurchasedCount=4,
                ValidAccesses=[new(){Value=4,ShortSupply=0}],FrozenAccesses=[]};
            v.Diplomacy.MajorRelations=[new(){OtherEmpireIndex=0,ExternalTrade=new(){Offers=[offer]}}];
            string receipt=Hash();
            offer.ValidAccesses[0].ShortSupply=1;
            Assert(Hash()!=receipt,"A missed delivery disappeared behind a constant license count.");
        });
        Run("Opening text is invariant to source order and tied per-city modifiers without reordering raw rows",()=>
        {
            var v=BuildBaseEra1View();
            var c=v.Settlements[0];
            c.IndustryBreakdown=[new(){Label="Beta",GainExact=11,Operation="Percent"},
                new(){Label="Delta",GainExact=11,Operation="Add"},new(){Label="Alpha",GainExact=11,Operation="Percent"},
                new(){Label="Gamma",GainExact=11,Operation="Add"},new(){Label="Zeta",GainExact=-11,Operation="Percent"}];
            c.FoodBreakdown=[new(){Label="P",Gain=5,Operation="Add"},new(){Label="F",Gain=3,Operation="Add"}];
            var manuals=new ManualRepository(Path.Combine(TestProjectRoot,"manuals"));
            string Text()=>TurnPromptAssembler.Assemble(v,manuals).Item1;
            string initial=Text();
            c.IndustryBreakdown.Reverse();c.FoodBreakdown.Reverse();
            var next=Text();
            Assert(next==initial && initial.Contains("Beta") && initial.Contains("Delta") &&
                c.IndustryBreakdown[0].Label=="Zeta" && c.FoodBreakdown[0].Label=="F","A tied display row or its source changed.");
        });
        Run("T252 E1 can request available Fighter Jets with only one predecessor completed",()=>
        {
            var v=Opening(true);
            string batch="""["Technology_Era6_23","Technology_Era6_15","Technology_Era6_19"]""";
            var commands=QueueTool.MakeQueuePlan(v,"x",new(){["op"]="add",["techs"]=batch},true).Orders;
            Assert(commands.Select(x=>x.Parameters["technologyName"]).SequenceEqual(
                new[]{"Technology_Era6_23","Technology_Era6_15",item}) &&
                commands.All(x=>x.ActionType=="enqueue_technology" && x.Parameters.Count==2),"Changed a requested entry.");
            string panel=EnginePanelInspector.InspectPanel(v,"research",item);
            Assert(panel.Contains(" OR ") && panel.Contains("Game prerequisite check=True") &&
                !panel.Contains("Incomplete prerequisite chain"),panel);
            v.Technology.AllTechnologies[2].PrerequisiteSatisfied=null;
            Assert(QueueTool.MakeQueuePlan(v,"x",new(){["op"]="top",["tech"]=item},true)
                .Orders.Single().Parameters["atTop"]=="true","A missing predicate overruled state Available.");
            Enqueued(v,other,item);
            Assert(QueueTool.ValidateResearchQueueMove(v,1,0)==null &&
                QueueTool.FormatTechPrerequisiteDiagnostics(v,item).Length==0 &&
                !QueueTool.FormatLiveResearchQueueTimeline(v).Contains("[Req:"),"An optional parent was made mandatory.");
        });
        Run("Research queue links belong to this observed queue, not the entire technology tree",()=>
        {
            var v=Opening(false);
            Enqueued(v,complete,other,item);
            v.Technology.QueueConstraints.Add(new(){Parent=complete,Child=item});
            Assert(QueueTool.ValidateResearchQueueMove(v,2,1)==null &&
                QueueTool.ValidateResearchQueueMove(v,1,2)==null,"An alternative was bound without a game link.");
            Assert(QueueTool.ValidateResearchQueueMove(v,0,2)?.Contains(complete)==true &&
                QueueTool.ValidateResearchQueueMove(v,2,0)?.Contains(item)==true,"An actual queued link was lost.");
            v.Technology.QueueConstraints=null;
            Assert(QueueTool.ValidateResearchQueueMove(v,2,1)==null,"Absent live constraints were filled from guessed links.");
        });
        Run("Research 19: T2 E3 locked child, linked move and cascading removal retain unrelated queue rows",()=>
        {
            // P03 T2 E3 offers 01 and 03. 12 requires 07, which requires 03.
            // Later frames model a native reply, never sample-coverage evidence.
            const string free="Technology_Era1_01",root="Technology_Era1_03",middle="Technology_Era1_07",last="Technology_Era1_12";
            static EmpireCompleteHumanView Observe(int frame,params string[] queued)
            {
                var v=ExplicitQueueView(frame);
                v.Meta.BridgeVersion="0.6.19";v.Meta.EmpireIndex=3;v.Meta.Turn=2;
                v.Technology=new(){QueueObserved=true,QueueSource=ResearchVisibility.Department,
                    QueueViewerEmpireIndex=3,QueueConstraints=[]};
                foreach(string id in new[]{free,root,middle,last})
                {
                    string? parent=id==middle?root:id==last?middle:null;
                    v.Technology.AllTechnologies.Add(new(){DefinitionName=id,EraIndex=1,IsInQueue=queued.Contains(id),
                        State=parent==null?"Available":"LockedByTechnology",Prerequisites=parent==null?[]:[parent]});
                }
                v.Technology.Queue=queued.Select((id,i)=>new QueuedTechnologyDto{QueueIndex=i,DefinitionName=id}).ToList();
                if (queued.Contains(last))v.Technology.QueueConstraints.Add(new(){Parent=middle,Child=last});
                if (queued.Contains(middle))v.Technology.QueueConstraints.Add(new(){Parent=root,Child=middle});
                return v;
            }
            static QueueTool.QueuePlan Edit(EmpireCompleteHumanView v,string op,params (string k,string val)[] parameters)
            {
                var input=parameters.ToDictionary(p=>p.k,p=>p.val);
                input.Add("op",op);
                return QueueTool.MakeQueuePlan(v,"research",input,true);
            }
            static bool Proof(EmpireCompleteHumanView a,EmpireCompleteHumanView b,QueueTool.QueuePlan p)=>
                p.Orders.Count==1 && QueueTool.MatchesQueueEdit(a,b,p.Orders,true);
            var independent=Observe(33,free);
            var chained=Observe(34,free,root,middle,last);
            var add=Edit(independent,"add",("tech",last));
            Assert(Proof(independent,chained,add) && add.Orders.Single().Parameters["technologyName"]==last,
                "The native chain was split into additional orders or dropped.");
            var withRoot=Observe(33,root);
            var direct=Edit(withRoot,"add",("tech",middle));
            var single=Observe(34,root,middle);
            Assert(Proof(withRoot,single,direct),"An already queued native parent was ignored.");
            single.Technology.QueueConstraints.Clear();
            Assert(!Proof(withRoot,single,direct),"A one-row change bypassed the required link.");
            var move=Edit(chained,"move",("from","3"),("to","0"));
            var shifted=Observe(35,root,middle,last,free);
            Assert(Proof(chained,shifted,move) && !Proof(chained,Observe(35,root,free,middle,last),move),
                "An unrelated order confirmed a linked move or the real move was blocked.");
            var back=Edit(shifted,"move",("from","0"),("to","3"));
            Assert(Proof(shifted,Observe(36,free,root,middle,last),back),"Parent move lost its descendants.");
            var erased=Observe(36,free);
            var remove=Edit(shifted,"remove",("index","0"));
            Assert(Proof(shifted,erased,remove) && !Proof(shifted,Observe(36),remove) &&
                !Proof(shifted,Observe(36,middle,last,free),remove),"Removal ignored surviving or extra rows.");
            var missing=Observe(36,free);missing.Technology.QueueConstraints=null;
            Assert(!Proof(shifted,missing,remove),"Unobserved links authenticated a cascading removal.");
            var changed=Observe(35,root,middle,last,free);
            changed.Technology.QueueConstraints.RemoveAt(0);
            Assert(QueueIdentity.For(shifted,null)!=QueueIdentity.For(changed,null) &&
                !Proof(changed,erased,remove),"The same order of names with a different link path authorized removal.");
            var panel=EnginePanelInspector.InspectPanel(shifted,"research",null);
            Assert(panel.Contains("queued parent "+root) && panel.Contains("removes linked children "+last),panel);
            int sent=0,reads=0;
            var run=QueueTool.ExecuteSteps(shifted,remove,(_,_)=>Task.CompletedTask,cmd=>
            {
                sent++;
                return Task.FromResult(new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,
                    Succeeded=true,OrderType="OrderRemoveTechnologyAt",OrderResponse="Valid",PostOrderResponse="Valid"});
            },_=>Task.FromResult<EmpireCompleteHumanView?>(++reads==1?Observe(35,free):erased),default).GetAwaiter().GetResult();
            Assert(sent==1 && reads==2 && run.Succeeded && run.AuditedActions.Count==1 &&
                run.Feedback.Contains(middle) && run.Feedback.Contains(last),"A linked removal was retried or not confirmed.");
        });

        Run("Native prerequisite path is one request and requires a complete later chain for its receipt",()=>
        {
            foreach(string op in new[]{"top","add"})
            {
                var before=Opening(false);
                var after=Opening(false);
                Enqueued(before,"Technology_Era6_23");
                if(op=="top")Enqueued(after,other,item,"Technology_Era6_23");
                else Enqueued(after,"Technology_Era6_23",other,item);
                after.Meta.SandboxFrame++;
                var plan=QueueTool.MakeQueuePlan(before,"path",new(){["op"]=op,["tech"]=item},true);
                var order=plan.Orders.Single();
                bool Proven()=>QueueTool.MatchesQueueEdit(before,after,[order],true);
                Assert(order.Parameters["technologyName"]==item && !Proven(),"Injected a parent or accepted an unbound edit.");
                after.Technology.QueueConstraints.Add(new(){Parent=other,Child=item});
                Assert(Proven(),"Lost an engine-bound path.");
                var target=after.Technology.AllTechnologies.Single(n=>n.DefinitionName==item);
                target.IsInQueue=null;
                Assert(!Proven(),"A missing native membership flag confirmed a parent path.");
                target.IsInQueue=true;
                after.Technology.QueueConstraints.Add(new(){Parent=item,Child=other});
                Assert(!Proven(),"Cyclic links confirmed a receipt.");
                after.Technology.QueueConstraints.RemoveAt(1);
                Enqueued(after,"Technology_Era6_15");
                Assert(!Proven(),"An unrelated row was accepted.");
            }
        });
    }
}
