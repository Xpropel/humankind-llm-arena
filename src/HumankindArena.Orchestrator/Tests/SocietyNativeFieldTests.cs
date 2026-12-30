using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSocietyNativeFieldTests(Action<string,Action> Run,Func<EmpireCompleteHumanView> View)
    {
        Run("17 native fields preserve zero and exact local faith and culture production without foreign strength",()=>
        {
            var v=View();
            v.Settlements=[new(){SettlementGuid=55,MainTerritoryIndex=31,Status="City",Name="Local"}];
            v.Map.ExploredTerritories=[new(){TerritoryIndex=31,SettlementGuid=55,OwnerEmpireIndex=1,
                DominantCultureEmpireIndex=1,DominantCultureBeliefIndex=35,DominantReligionIndex=87}];
            v.Religion.StateReligionIndex=87;
            v.Religion.KnownReligions=[new(){ReligionIndex=87},new(){ReligionIndex=88}];
            var faith=new TerritoryBeliefDto{TerritoryIndex=31,DominantIndex=87,
                DominantStrength=0,DominantStrengthExact=0,OwnerStrengthExact=0};
            var culture=new TerritoryBeliefDto{TerritoryIndex=31,DominantIndex=35,
                DominantStrength=32768f,DominantStrengthExact=32768.001m,OwnerStrengthExact=32768.001m};
            v.Religion.TerritoryReligiousSpheres=[faith];
            v.CultureAndCivics.TerritoryCulturalSpheres=[culture];
            string Panel()=>EnginePanelInspector.InspectPanel(v,"territories","31");
            Assert(SocietyVisibility.Matches(v) && Panel().Contains("Faith produced=0") &&
                Panel().Contains("Culture produced=32768.001"),"A real zero or exact local production was lost.");
            faith.DominantIndex=v.Map.ExploredTerritories[0].DominantReligionIndex=88;
            Assert(!SocietyVisibility.Matches(v) && !Panel().Contains("Faith produced=0"),
                "An owner reading was relabelled as another religion's strength.");
            faith.DominantStrength=null;faith.DominantStrengthExact=null;
            Assert(SocietyVisibility.Matches(v) && Panel().Contains("Faith produced=0"),
                "Foreign dominance erased the owner's own production.");
            v.Map.ExploredTerritories[0].OwnerEmpireIndex=2;
            Assert(!SocietyVisibility.Matches(v) && !Panel().Contains("32768.001"),"Strength exposed after ownership changed.");
        });

        Run("17 native fields preserve structured narrative choices in prompts and receipts",()=>
        {
            var a=View();var z=View();z.Meta.SandboxFrame=a.Meta.SandboxFrame+1;
            var row=new NarrativeChoiceDto{ChoiceIndex=7,Title="Current choice",IsAvailable=true,EffectLines=["Old effect"],
                IdeologyEffectSummary="Old axis",Effects=[
                    new(){Kind="SimulationEventEffect_ModifyIdeologicalAxis",DefinitionNames=["AxisAlpha"],Amount=-2},
                    new(){Kind="SimulationEventEffect_AddInfluence",Amount=0.0001m},
                    new(){Kind="SimulationEventEffect_AddEmpirePermanentFactionTrait",DefinitionNames=["OriginalTrait"]}]};
            a.EventsAndNotifications.NarrativeListComplete=z.EventsAndNotifications.NarrativeListComplete=true;
            a.EventsAndNotifications.PendingNarrativeEvents=[new(){EventGuid=30,DefinitionName="Event_Test",Title="Choice",
                TriggerTurn=a.Meta.Turn,Choices=[row]}];
            var cmd=new GameActionCommandDto{ActionType="choose_narrative_event",Parameters=new(){{"eventGuid","30"},{"choiceIndex","7"}}};
            var receipt=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,
                new(){OrderType="OrderMakeNarrativeEventChoice",OrderResponse="Valid",Succeeded=true},a,z);
            var panel=EnginePanelInspector.InspectPanel(a,"events",null);
            foreach(var line in new[]{panel,receipt.Feedback})
                Assert(line.Contains("AxisAlpha -2") && line.Contains("+0.0001") && !line.Contains("Old effect") &&
                    !line.Contains("Old axis"),"Structured axis, exact amount or effect order lost. "+line);
            Assert(NarrativeEffects.LegacyTraits(row,true).Count==1,"Native trait kind not recognised.");
            row.Effects.Clear();row.EffectLines=["LegacyTrait:Fake"];
            Assert(NarrativeEffects.LegacyTraits(row,true).Count==0 && NarrativeEffects.LegacyTraits(row,false).Count==1,
                "Archived text created a live legacy trait.");
        });

        Run("17 native fields keep historical osmosis notices separate from current answers",()=>
        {
            var v=View();var turn=v.Meta.Turn;
            var popup=new CulturalOsmosisDto{PoolAllocationIndex=7,Receiver=1,ItemName="CurrentItem",CivicChoiceName="ChoiceA",
                PlayerEventId=PlayerEventIdentity.Offer(1,turn,7,2,12,"CivicsShakedown","CurrentItem","ChoiceA"),
                Details="Untrusted details",InfluencerEmpireIndex=2,OsmosisType="CivicsShakedown",
                AcceptFailureFlags="Undefined",DiscardFailureFlags="None",DiscardInfluenceCostExact=0,CivicsPublicOrderPenaltyExact=-2.125m};
            v.CultureAndCivics.ActiveOsmosisEvents=[popup];
            var n=new TurnNotificationDto{ViewerEmpireIndex=1,NotificationId=40,ObservedAtTurn=turn,FirstSeenTurn=turn-1,
                Category="CulturalOsmosisEventTriggered",Summary="Untrusted summary",Channel="Untrusted channel"};
            v.EventsAndNotifications.RecentNotifications=[n];
            var history=EnginePanelInspector.InspectPanel(v,"notifications",null);
            var active=EnginePanelInspector.InspectPanel(v,"events",null);
            Assert(!history.Contains(popup.PlayerEventId) && !history.Contains("Untrusted") &&
                active.Contains("CurrentItem") && active.Contains("cost 0 Influence") && active.Contains("-2.125") &&
                active.Contains("choice=\"discard\"") && !active.Contains("Untrusted") && !active.Contains("choice=\"purchase\""),
                "Retained notices or legacy strings overrode the current decision.");
        });

        Run("17 native fields never treat grievance gains as debits or effect duration as cooldown",()=>
        {
            var v=View();var r=v.Diplomacy.MajorRelations.Single(x=>x.OtherEmpireIndex==2);
            r.IsAtWar=false;r.DiplomaticState="Peace";
            v.Diplomacy.ExpansionActive=true;v.Diplomacy.HasConsulate=true;
            v.Diplomacy.GrievanceViewerEmpireIndex=1;
            r.TradeResourcesSummary=["Untrusted trade"];
            r.LeverageUsedThisTurn=true;
            r.LeverageActions=[new(){Name="LeverageReduceWarScore",FailureFlags="ActionNotReady",DurationTurns=8,CooldownRemainingTurns=77}];
            v.Diplomacy.Grievances=[new(){Index=5,Status="Active",AggrievedEmpireIndex=1,OffenderEmpireIndex=2,
                TurnCreated=v.Meta.Turn,GrievanceType="Conflict"}];
            r.GrievanceOpportunities=[new(){Action="RenounceGrievance",GrievanceIndex=5,GrievanceType="Conflict",IsAvailable=true,
                TurnObserved=v.Meta.Turn,HasMoralPreview=true,MoralGain=-1,OtherMoralGain=0,OtherMoralGainExact=0,MoralGainExact=-1,
                Cost=99,LeveragePointGain=32768f,LeveragePointGainExact=32768.001m}];
            var text=EnginePanelInspector.InspectPanel(v,"diplomacy","2");
            Assert(text.Contains("LP gain=32768.001") && text.Contains("mine=-1 theirs=0") &&
                text.Contains("Cost=0 (free)") && !text.Contains("Cost=99") && !text.Contains("Cost=unknown") &&
                text.Contains("Leverage used at this embassy") && !text.Contains("Cd=77") && !text.Contains("Untrusted trade"),
                "Legacy commercial claims or inferred amounts reached a live seat. "+text);
            Assert(new NarrativeChoiceDto().EffectLines==null && new MajorDiplomaticRelationDto().TradeResourcesSummary==null,
                "Absent compatibility fields became empty lists.");
        });
    }
}
