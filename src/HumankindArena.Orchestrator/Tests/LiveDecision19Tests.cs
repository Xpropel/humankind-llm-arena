using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunLiveDecision19Tests(Action<string,Action> Run)
    {
        static EmpireCompleteHumanView View(int seat=2,int turn=201)
        {
            var v=FieldView(seat);
            v.Meta.BridgeVersion="0.6.19"; v.Meta.Turn=turn;
            v.EventsAndNotifications.NarrativeListComplete=v.CultureAndCivics.OsmosisListComplete=true;
            v.Meta.KnownFameStandings=[new(){EmpireIndex=seat,IsSelf=true},new(){EmpireIndex=0}];
            return v;
        }
        static CulturalOsmosisDto Add(EmpireCompleteHumanView v,bool civic)
        {
            string kind=civic?"CivicsShakedown":"TechnologyForSale";
            ulong city=civic?1820UL:818UL;
            string name=civic?"Civics_Army01":"Technology_Era3_08";
            string choice=civic?"Civics_Army01_Choice02":"";
            int seat=v.Meta.EmpireIndex;
            v.Settlements.Add(new(){SettlementGuid=city,Status="City"});
            var x=new CulturalOsmosisDto{ItemName=name,OsmosisType=kind,CivicChoiceName=choice,IsChoice=true,
                PlayerEventId=PlayerEventIdentity.Offer(seat,v.Meta.Turn,civic?1:2,0,city,kind,name,choice),
                Receiver=seat,InfluencerEmpireIndex=0,SettlementGuid=city,AcceptFailureFlags=civic?"Undefined":"None",
                AcceptMoneyCostExact=civic?0m:272.08m,DiscardScienceBoostExact=civic?0m:436.83m,
                PurchaseOrderValid=true,DiscardOrderValid=true};
            v.CultureAndCivics.ActiveOsmosisEvents.Add(x);
            return x;
        }
        static void Story(EmpireCompleteHumanView v)
        {
            v.EventsAndNotifications.PendingNarrativeEvents=[new(){EventGuid=1108,DefinitionName="NarrativeEvent_Regular80",
                TriggerTurn=6,Choices=[new(){ChoiceIndex=0,IsAvailable=true,FailureFlags="None"},
                    new(){ChoiceIndex=1,IsAvailable=true,FailureFlags="None"}]}];
        }
        static bool Reply(EmpireCompleteHumanView v,string id,string choice)=>PlayerReplyScope.Allows(
            TurnToolCatalog.AllSpecs["resolve_event"],new(){{"eventId",id},{"choice",choice}},v);
        static bool Mounted(EmpireCompleteHumanView v)=>
            ActionAvailabilityEvaluator.EvaluateToolAvailability("resolve_event",v).IsAvailable;
        static string Wake(EmpireCompleteHumanView v)=>MandatoryDecisionService.BuildSameTurnWakeUpSignature(v);
        static bool MayEnd(EmpireCompleteHumanView v)=>MandatoryDecisionService.EvaluateEndTurnGate(v,1,"").AllowedToEndTurn;

        Run("Decision19 all player manuals distinguish a required civic response from a technology offer",()=>
        {
            var manuals=new ManualRepository(Path.Combine(TestProjectRoot,"manuals"));
            string Chapter(string n)=>manuals.ReadChapter(n)?.MarkdownContent??"";
            foreach (string n in new[]{"04","05","06"})
            {
                string text=Chapter(n);
                Assert(text.Contains("`CivicsShakedown`") && text.Contains("`TechnologyForSale` is optional this turn") &&
                    !text.Contains("TerritoryDemand") && !text.Contains("Pending Narrative Events / Cultural Osmosis") &&
                    !text.Contains("Narrative Events, and Cultural Osmosis events"),"Stale event instructions in "+n);
            }
            Assert(Chapter("06").Contains("resolve_event(eventId, choice)") &&
                Chapter("05").Contains("entire current `eventId`"),"Incomplete event selection instructions.");
        });
        Run("Decision19 T120 E3 technology sale is visible with an explicit reply but has no mandatory wake",()=>
        {
            var v=View(3,120);
            var x=Add(v,false);
            string panel=EnginePanelInspector.InspectPanel(v,"events",null);
            Assert(Mounted(v) && MayEnd(v) && Wake(v)=="" && !Reply(v,x.PlayerEventId,"purchase") &&
                panel.Contains("Optional this turn") && panel.Contains("272.08") && panel.Contains("436.83") &&
                panel.Contains("resolve_event") && !panel.Contains("HARD LOCK"),"Sale blocked the seat or lost its terms. "+panel);
            var p=new Dictionary<string,string>{{"eventId",x.PlayerEventId},{"choice","discard"}};
            GameActionCommandDto? Pick()=>SimulationOrderToolHandler.TranslateToBridgeCommand("sell","resolve_event",p,v).Cmd;
            Assert(Pick()?.ActionType=="resolve_osmosis_event","Voluntary offer disappeared.");
            p["eventIndex"]="2";
            Assert(Pick()==null,"A supplied native slot was ignored.");
            p.Remove("eventIndex");
            x.PurchaseOrderValid=false; x.DiscardOrderValid=null;
            Assert(!Mounted(v) && Pick()==null && MayEnd(v) &&
                !EnginePanelInspector.InspectPanel(v,"events",null).Contains("resolve_event"),"Unverified buttons were mounted.");
        });
        Run("Decision19 T201 E2 civic intervention binds only the displayed button throughout simultaneous play",()=>
        {
            var v=View();
            var civic=Add(v,true);
            var optional=Add(v,false);
            string wake=Wake(v);
            Assert(!MayEnd(v) && wake.Contains(civic.PlayerEventId) && !wake.Contains(optional.PlayerEventId) &&
                Reply(v,civic.PlayerEventId,"discard") && Reply(v,civic.PlayerEventId,"purchase") &&
                !Reply(v,optional.PlayerEventId,"purchase"),"Optional and mandatory access merged.");
            v.Meta.SandboxFrame++; optional.PurchaseOrderValid=false;
            Assert(wake==Wake(v),"A frame tick or unrelated offer changed a pending decision.");
            civic.PurchaseOrderValid=false;
            Assert(Wake(v)!=wake && Reply(v,civic.PlayerEventId,"discard") &&
                !Reply(v,civic.PlayerEventId,"purchase"),"A revoked button could still be answered.");
            v.CultureAndCivics.ActiveOsmosisEvents.Remove(civic);
            Assert(MayEnd(v) && Wake(v)=="" && Mounted(v),"An optional sale kept the barrier closed.");
        });
        Run("Decision19 T6 E2 narrative reply needs a unique enabled native index and a matching later receipt",()=>
        {
            var v=View(2,6);Story(v);
            var after=View(2,6);after.Meta.SandboxFrame++;
            var cmd=SimulationOrderToolHandler.TranslateToBridgeCommand("evt","resolve_event",
                new(){{"eventId","1108"},{"choice","1"}},v).Cmd!;
            var ticket=new GameActionResultDto{ActionId="evt",ActionType="choose_narrative_event",Succeeded=true,
                OrderType="OrderMakeNarrativeEventChoice",OrderResponse="Valid",PostOrderResponse="Valid"};
            bool Proven()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2,cmd,ticket,v,after).Outcome==OrderOutcomeKind.Applied;
            Assert(Mounted(v) && !MayEnd(v) && Reply(v,"1108","1") && Proven(),"A valid narrative resolution was lost.");
            ticket.ActionId="unrelated";Assert(!Proven(),"Another ticket proved the event.");
            ticket.ActionId="evt";ticket.PostOrderResponse=null;Assert(!Proven(),"No post result proved the event.");
            ticket.PostOrderResponse="Valid";after.EventsAndNotifications.NarrativeListComplete=false;
            Assert(!Proven(),"An incomplete reread proved the event.");
            after.EventsAndNotifications.NarrativeListComplete=true;
            var rows=v.EventsAndNotifications.PendingNarrativeEvents.Single().Choices;
            string wake=Wake(v);rows[1].FailureFlags="Disable";
            Assert(!Proven() && !Reply(v,"1108","1") && Reply(v,"1108","0") && wake!=Wake(v),
                "A contradictory native mask remained usable.");
            rows.Add(rows[0]);
            Assert(!Mounted(v) && !Reply(v,"1108","0") && !MayEnd(v) &&
                !EnginePanelInspector.InspectPanel(v,"events",null).Contains("resolve_event"),"Duplicate indices authorized a reply.");
        });
        Run("Decision19 a rejected reply discloses only a distinct later frame of this seat and load",()=>
        {
            var v=View(2,6);Story(v);
            var next=View(2,6);Story(next);next.Meta.SandboxFrame++;
            next.EventsAndNotifications.PendingNarrativeEvents[0].Choices[0].IsAvailable=false;
            string Hint()=>SimulationOrderToolHandler.DecisionReadback("resolve_event",v,next);
            Assert(Hint().Contains("eventId=\"1108\" choices=1.") && !Hint().Contains("choices=0"),
                "A rejected choice retained stale controls.");
            next.Meta.EmpireIndex=3;Assert(!Hint().Contains("1108"),"Another player was read.");
            next.Meta.EmpireIndex=2;next.Meta.LoadId="new";Assert(!Hint().Contains("1108"),"Another save was read.");
            next.Meta.LoadId=v.Meta.LoadId;next.Meta.SandboxFrame=v.Meta.SandboxFrame;
            Assert(!Hint().Contains("1108"),"A stale frame was called fresh.");
        });
        Run("Decision19 a reservation wake authorizes only its named culture and its current buttons",()=>
        {
            var v=Batch3PendingCultureView(false);
            v.Meta.BridgeVersion="0.6.19";
            bool Act(string op,string target)=>PlayerReplyScope.Allows(TurnToolCatalog.AllSpecs["culture_transition"],
                new(){{"op",op},{"target",target}},v);
            const string id="Culture_Era3_A";
            string key=Wake(v);
            Assert(!MayEnd(v) && Act("confirm",id) && Act("cancel",id) && !Act("confirm","different"),
                "The reserved culture was not bound.");
            v.EraAndCulture.NextFactionChoice.CanConfirm=null;
            Assert(Wake(v)!=key && Act("cancel",id) && !Act("confirm",id),"Stale culture permission survived a change.");
        });
        Run("Decision19 palette removal is not a resolution receipt and a newly mounted event includes its selector",()=>
        {
            var v=View(2,6);Story(v);
            var a=new DynamicToolPaletteSnapshot{ActiveToolNames=["end_turn"]};
            var b=new DynamicToolPaletteSnapshot{ActiveToolNames=["end_turn","resolve_event"]};
            string Added(string? prior=null)=>EmpireTurnToolSession.FormatNewlyMountedToolsNotice(a,b,v,prior)??"";
            string removed=EmpireTurnToolSession.FormatNewlyMountedToolsNotice(b,a,v)??"";
            Assert(Added().Contains("eventId=\"1108\" choices=0,1") && !Added("eventId=\"1108\"").Contains("1108") &&
                !removed.Contains("no hard lock remains") && removed.Contains("does not confirm resolution"),
                "Palette change implied resolution or hid a new choice.");
        });
        Run("Decision19 only observed zero queues are idle, including seat and source matching for science",()=>
        {
            var v=ExplicitQueueView();v.Meta.BridgeVersion="0.6.19";
            var city=v.Settlements[0];city.ConstructionQueue.Clear();city.CurrentProductionInvested=null;
            var t=v.Technology;t.Queue.Clear();t.AllTechnologies=[new(){DefinitionName="Study",State="Available"}];
            t.QueueSource=ResearchVisibility.Department;t.QueueObserved=true;t.QueueViewerEmpireIndex=1;
            bool Idle(string category)=>MandatoryDecisionService.EvaluateAll(v).Any(x=>x.Category==category);
            Assert(!Idle("IdleResearchQueue") && !Idle("IdleCityQueue") &&
                EditableQueueToolHandler.FormatLiveResearchQueueTimeline(v).Contains("unavailable") &&
                EditableQueueToolHandler.FormatLiveCityQueueTimeline(city,v).Contains("unavailable") &&
                !ConstructionQueueTiming.ProductionStocks(city,v).Contains("queue empty"),"An unknown queue appeared empty.");
            city.ObservedConstructionQueueLength=0; t.QueueViewerEmpireIndex=v.Meta.EmpireIndex;
            Assert(Idle("IdleResearchQueue") && Idle("IdleCityQueue") &&
                ConstructionQueueTiming.ProductionStocks(city,v).Contains("queue empty"),"A witnessed zero was hidden.");
            t.QueueObserved=null;city.ObservedConstructionQueueLength=1;
            Assert(!Idle("IdleResearchQueue") && !Idle("IdleCityQueue"),"Partial queues were presented as idle.");
        });
    }
}
