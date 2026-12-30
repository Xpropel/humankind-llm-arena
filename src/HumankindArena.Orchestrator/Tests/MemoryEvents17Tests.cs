using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunMemoryEvents17Tests(Action<string,Action> Run)
    {
        RunLiveDecision19Tests(Run);
        RunNarrativeScopeTests(Run);
        static EmpireCompleteHumanView Sample(int frame=10)
        {
            var v=ExplicitQueueView(frame);
            v.Meta.KnownFameStandings=[new(){EmpireIndex=0,IsSelf=true},new(){EmpireIndex=1},new(){EmpireIndex=2}];
            return v;
        }
        Run("Memory17. Distinct targets, negatives and corrections survive exact deduplication and reload",()=>
        {
            var dir=Directory.CreateTempSubdirectory("hk-notes-");
            try
            {
                var a=Sample();
                void Save(string note,bool end=false)=>EmpireStrategicMemoryStore.UpdateNotebook(
                    dir.FullName,a,12,turnNote:note,isEndTurnSummary:end);
                Save("Trade Copper with E1");Save("Trade Copper with E2");Save("Trade Copper with E1");
                Save("[T12] -3 Influence");Save("Do not trade Copper with E1");
                Save(new string('a',600));Save("Use E2 only",true);
                var n=EmpireStrategicMemoryStore.LoadOrSeed(dir.FullName,a);
                string full=n.TurnChronicle.Single();
                Assert(full.Split("Trade Copper with E1").Length==2 && full.Contains("Trade Copper with E2") &&
                    full.Contains("-3 Influence") && full.Contains("Do not trade") && full.EndsWith("Use E2 only") &&
                    StrategicNotebookPromptRenderer.RenderForPrompt(n).Contains("Use E2 only"),
                    "A distinct note was silently merged, dropped or duplicated.");
                a.Meta.EmpireIndex=1;
                Assert(EmpireStrategicMemoryStore.LoadOrSeed(dir.FullName,a).TurnChronicle.Count==0,
                    "Another seat inherited this turn's edits.");
            }
            finally {dir.Delete(true);}
        });

        Run("Memory17. Oversized letters cannot displace a short message, another seat's HUD or private notebook",()=>
        {
            var v=Sample();
            v.MemoryScratchpad=new(){EmpireIndex=0,UpdatedTurn=12,StrategicGoals="Preserve this private plan"};
            void Letter(int from,int to,string body)=>v.IncomingTelegrams.Add(new()
                {SenderEmpireIndex=from,RecipientEmpireIndex=to,Turn=12,Subject="Trade",Message=body});
            Letter(1,0,new string('q',100000)+"tail-marker");
            Letter(2,0,"Read this offer");Letter(1,2,"unrelated");
            var (prompt,_,report)=TurnPromptAssembler.AssembleWithReport(v,Batch2Manuals());
            Assert(report.GuardLevel==0 && prompt.Length<=PromptBudget.SoftBudgetChars &&
                prompt.Contains("Preserve this private plan") && prompt.Contains("Read this offer") &&
                prompt.Contains("see p1") && !prompt.Contains("unrelated") && !prompt.Contains("tail-marker"),
                "A player's private text was displaced or an unrelated letter appeared.");
            string page=EnginePanelInspector.InspectPanel(v,"messages","p1");
            Assert(page.Contains("tail-marker") && !page.Contains("unrelated"),"Full mailbox is not independently retrievable.");
        });

        Run("Memory17. Notification links require one matching player event, never a shared story definition",()=>
        {
            var v=Sample();
            var list=v.EventsAndNotifications.PendingNarrativeEvents;
            foreach(ulong id in new ulong[]{31,32})list.Add(new(){EventGuid=id,DefinitionName="NarrativeEvent_Civics_Demo",
                TriggerTurn=12,Choices=[new(){ChoiceIndex=0,IsAvailable=true}]});
            var n=new TurnNotificationDto{Category="NarrativeEvent",ViewerEmpireIndex=0,ObservedAtTurn=12,Turn=12,
                Fields=new(){{"NarrativeEventDefinitionName","NarrativeEvent_Civics_Demo"},{"SimulationEntityGUID","32"}}};
            n.FirstSeenTurn=12;n.IsNewThisTurn=true;n.NotificationId=30;
            v.EventsAndNotifications.RecentNotifications=[n];
            string Render()=>EnginePanelInspector.InspectPanel(v,"notifications",null);
            Assert(Render().Contains("eventId=\"32\"") && !Render().Contains("eventId=\"31\""),"Linked by definition.");
            n.Fields["SimulationEntityGUID"]="33";
            Assert(!Render().Contains("eventId="),"A stale notification was relabelled as another active event.");
            n.Fields.Remove("SimulationEntityGUID");
            Assert(!Render().Contains("eventId=") && !Render().Contains("Choice=0"),"Guessed an unavailable event or choice.");
            n.Fields["SimulationEntityGUID"]="32";n.Turn=11;
            Assert(!Render().Contains("eventId="),"Mismatched trigger turn accepted.");
            n.Turn=12;list.Add(list[1]);
            Assert(!Render().Contains("eventId="),"Duplicate event identity accepted.");
        });

        Run("Memory17. Disabled narrative choices stay visible and cannot be submitted",()=>
        {
            var v=Sample();
            v.Meta.BridgeVersion="0.6.17";
            v.EventsAndNotifications.HasPendingNarrativeChoice=false;
            v.EventsAndNotifications.NarrativeListComplete=true;
            v.EventsAndNotifications.PendingNarrativeEvents=[new(){EventGuid=33,DefinitionName="Story",TriggerTurn=12,
                Choices=[new(){Title="Locked",ChoiceIndex=0,IsAvailable=false,FailureFlags="Disable"},
                         new(){Title="Allowed",ChoiceIndex=2,IsAvailable=true,FailureFlags="None"}]}];
            string panel=EnginePanelInspector.InspectPanel(v,"events",null);
            bool Allowed(string index)=>SimulationOrderToolHandler.TranslateToBridgeCommand("test","resolve_event",
                new Dictionary<string,string>{{"eventId","33"},{"choice",index}},v).Cmd!=null;
            Assert(panel.Contains("Locked:Disable") && !panel.Contains("choice=\"1\"") &&
                !Allowed("0") && !Allowed("1") && Allowed("2"),"Dropped, disabled and available choices were conflated.");
        });

        Run("Memory17. An unread or absent player list cannot verify a narrative or osmosis acknowledgement",()=>
        {
            var v=Sample();var after=Sample(11);
            v.EventsAndNotifications.NarrativeListComplete=true;
            v.EventsAndNotifications.PendingNarrativeEvents=[new(){EventGuid=33,DefinitionName="Story",TriggerTurn=12,
                Choices=[new(){Title="Read",ChoiceIndex=0,IsAvailable=true}]}];
            v.CultureAndCivics.OsmosisListComplete=true;
            var offer=new CulturalOsmosisDto{OsmosisType="TechnologyForSale",PlayerEventId="osmosis:offer",
                PoolAllocationIndex=44,ItemName="Item",Receiver=0,InfluencerEmpireIndex=1,IsChoice=true,AcceptFailureFlags="None"};
            v.CultureAndCivics.ActiveOsmosisEvents=[offer];
            var nc=new GameActionCommandDto{ActionType="choose_narrative_event",
                Parameters=new(){{"eventGuid","33"},{"choiceIndex","0"}}};
            var oc=new GameActionCommandDto{ActionType="resolve_osmosis_event",
                Parameters=new(){{"playerEventId","osmosis:offer"},{"eventIndex","44"},{"decision","purchase"}}};
            OrderOutcomeKind Verify(GameActionCommandDto command)=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                0,command,new(){Succeeded=true,OrderResponse="Valid",
                    OrderType=command==nc?"OrderMakeNarrativeEventChoice":"OrderPurchaseCulturalOsmosisEvent"},v,after).Outcome;
            foreach(bool? complete in new bool?[]{null,false,true})
            {
                after.EventsAndNotifications.NarrativeListComplete=after.CultureAndCivics.OsmosisListComplete=complete;
                var expected=complete==true?OrderOutcomeKind.Applied:OrderOutcomeKind.PendingOrUnverified;
                Assert(Verify(nc)==expected && Verify(oc)==expected,"Missing list interpreted as proof of resolution.");
                Assert(!MandatoryDecisionService.EvaluateAll(after).Any(x=>x.IsHardEngineLock && x.Category.EndsWith("Read")),
                    "The absence of an event list created a mandatory choice.");
            }
            after.EventsAndNotifications.HasPendingNarrativeChoice=true;
            Assert(Verify(nc)==OrderOutcomeKind.PendingOrUnverified && Verify(oc)==OrderOutcomeKind.Applied &&
                EnginePanelInspector.InspectPanel(after,"events",null).Contains("pending choice"),
                "A contradictory pending bit was ignored or crossed into the other event type.");
            offer.IsChoice=false;
            Assert(!ActionAvailabilityEvaluator.IsActionableOsmosis(offer,0,true),"Passive cultural notice became an order.");
            var old=JsonSerializer.Deserialize<EventsAndNotificationsState>("{}")!;
            Assert(old.NarrativeListComplete==null && old.HasPendingNarrativeChoice==null,
                "Missing legacy fields were mapped to a negative reading.");
        });
    }
}
