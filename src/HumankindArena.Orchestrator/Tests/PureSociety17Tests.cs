using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPureSociety17Tests(Action<string,Action> Run)
    {
        static EmpireCompleteHumanView View()
        {
            var v=NegotiationView();
            v.Meta.BridgeVersion="0.6.17";
            // This fixture is a negotiation between two living players. A newly
            // constructed standing otherwise marks both human players eliminated.
            v.Meta.IsAlive=true;
            foreach(var standing in v.Meta.KnownFameStandings)standing.IsAlive=true;
            var peer=v.Diplomacy.MajorRelations.Single(x=>x.OtherEmpireIndex==2);
            peer.OtherIsAlive=true;
            return v;
        }
        static GameActionCommandDto? Gift(EmpireCompleteHumanView view,string action,params (string Key,string Value)[] parameters)
        {
            var args=new Dictionary<string,string>{{"action",action},{"empireId","2"}};
            foreach (var p in parameters)args[p.Key]=p.Value;
            return SimulationOrderToolHandler.TranslateToBridgeCommand("gift","diplomacy",args,view).Cmd;
        }
        RunSocietyVisibilityTests(Run,View);
        RunSocietyConsumerTests(Run,View);
        RunSocietyNativeFieldTests(Run,View);
        RunPreciseDiplomacy17Tests(Run,View);
        RunHandoffGifts19Tests(Run);
        RunPreparedOffers19Tests(Run);
        RunIncomingClaims19Tests(Run);
        RunSocietyMeasurements17Tests(Run,View);
        RunExplicitTrade17Tests(Run,View);
        Run("Progression10. Narrative status uses the native effective duration without treating the raw default as turns",()=>
        {
            var row=new NarrativeEffectDto{Kind="SimulationEventEffect_ApplyStatus",DefinitionNames=["status"],Duration=-1};
            string Label()=>NarrativeEffects.Lines(new NarrativeChoiceDto{Effects=[row]},true).Single();
            Assert(Label().Contains("effective turns unknown") && !Label().Contains("-1 turns"),Label());
            row.DurationIsPermanent=false;
            row.EffectiveDurationTurns=0;
            Assert(Label().Contains("duration=0 turns") && !Label().Contains("duration=-1"),Label());
            row.EffectiveDurationTurns=7;
            Assert(Label().Contains("duration=7 turns") && row.Duration==-1,Label());
            row.DurationIsPermanent=true;
            Assert(Label().Contains("effective turns unknown"),"Ambiguous effective duration accepted.");
            row.EffectiveDurationTurns=null;
            Assert(Label().Contains("duration=permanent"),Label());
            row.Kind="SimulationEventEffect_AddSettlementEventStatus";
            Assert(Label().Contains("on settlement event") && Label().Contains("permanent"),Label());
            row.Kind="SimulationEventEffect_ApplyDescriptor";
            Assert(!Label().Contains("permanent"),"A different effect inherited a status duration.");
        });

        Run("Audit19 Private gift editor uses the directed embassy and never the public submitted index",()=>
        {
            var source=V065Source("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorL1Access.cs");
            Assert(source.Contains("AccessTools.Field(SimAmbassyType, \"CurrentGiftToOtherProposition\")") &&
                source.Contains("FiDraftGiftIndex.GetValue(senderEmbassy)") && source.Contains("GiftBinding.OwnDraftSlot("),
                "The private editor must follow the sender's active embassy slot.");
            Assert(GiftBinding.OwnDraftSlot(0,2,0,0,0,2,"None") &&
                !GiftBinding.OwnDraftSlot(2,0,0,0,0,2,"None") && !GiftBinding.OwnDraftSlot(0,1,0,0,0,2,"None") &&
                !GiftBinding.OwnDraftSlot(0,2,0,0,0,2,"Proposed") && !GiftBinding.OwnDraftSlot(0,2,1,0,0,2,"None") &&
                !GiftBinding.OwnDraftSlot(0,2,-2,-2,0,2,"None"),"A recycled, posted or different sender's gift was accepted.");
        });
        Run("Audit19 Gift buttons recheck the directed native relation after an edit, even if the AI cache did not change",()=>{
            var flags=V065Source("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorL1Access.cs");
            var use=V065Code("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.cs");
            Assert(flags.Contains("CheckPrerequisitesFor") && flags.Contains("GiftPrerequisites.Invoke(state, new object[] { action, viewer })") &&
                flags.Contains("GiftLeft?.GetValue(relation)") && flags.Contains("GiftRight?.GetValue(relation)") &&
                use.Contains("RefreshGiftButton(simRelation, me.EmpireIndex, i, da.Action, ref failures)") &&
                use.Contains("IsAvailable = failures == DiplomaticActionFailureFlags.None") && use.Contains("FailureFlags = failures.ToString()"),
                "A submitted or empty draft could receive a stale cached gift button.");
        });
        Run("17 gift controls edit exactly one reviewed field and permit safe cancellation",()=>
        {
            var v=View();
            var rel=v.Diplomacy.MajorRelations.Single(x=>x.OtherEmpireIndex==2);
            rel.AvailableActions.Add(new(){Action="StartToFillGiftProposition",IsAvailable=true,CanAfford=true,FailureFlags="None"});
            Assert(Gift(v,"OpenGift")?.Parameters["op"]=="open" &&
                Gift(v,"ProposeGift",("giftMoney","1"))==null,"An edit was silently combined with opening.");
            v.Settlements=[new(){SettlementGuid=45,Status="City"},new(){SettlementGuid=46,Status="Camp"}];
            rel.GiftDraft=new(){Sender=1,Recipient=2,Money=0,Influence=0,Entities=[45],Review="own-1"};
            rel.GiftCandidates=[new(){EntityGuid=46,GiftType="Camp",FailureFlags="None"}];
            var entity=Gift(v,"SetGiftEntity",("giftEntityId","46"),("include","true"));
            Assert(entity?.Parameters["op"]=="entity" && entity.Parameters["review"]=="own-1" &&
                entity.Parameters["entityGuid"]=="46" && Gift(v,"OpenGift")==null,"Unbound gift item.");
            Assert(Gift(v,"SetGiftEntity",("giftEntityId","45"),("include","false"))?.Parameters["include"]=="False" &&
                Gift(v,"SetGiftEntity",("giftEntityId","46"),("include","false"))==null &&
                Gift(v,"SetGiftEntity",("giftEntityId","46"),("include","true"),("amount","1"))==null,"Wrong edit.");
            Assert(Gift(v,"SetGiftAmount",("currency","Money"),("amount","18765.451"))?.Parameters["amount"]=="18765.451",
                "Literal price lost precision.");
            var after=View();
            after.Meta.SandboxFrame=v.Meta.SandboxFrame+1;
            after.Settlements=v.Settlements;
            var changed=new OwnGiftDraftDto {Sender=1,Recipient=2,Money=0,Influence=0,Entities=[46,45],Review="own-2"};
            after.Diplomacy.MajorRelations.Single(r=>r.OtherEmpireIndex==2).GiftDraft=changed;
            bool Applied(string order)=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,entity!,
                new(){OrderResponse="Valid",OrderType=order,Succeeded=true},v,after).Outcome==OrderOutcomeKind.Applied;
            Assert(Applied("OrderUpdateGiftInfo") && !Applied("OrderDiplomaticAction"),"Exact editor ticket mismatch.");
            changed.Influence=0.001m;
            Assert(!Applied("OrderUpdateGiftInfo"),"A second simultaneous change confirmed the wrong draft.");
            changed.Influence=0;
            changed.Entities.Remove(45);
            Assert(!Applied("OrderUpdateGiftInfo"),"Missing old item was ignored.");
            rel.GiftCandidates[0].FailureFlags="Blocked";
            Assert(Gift(v,"SetGiftEntity",("giftEntityId","46"),("include","true"))==null,"Blocked asset dispatched.");
            Assert(EnginePanelInspector.InspectPanel(v,"diplomacy","2").Contains("flags=Blocked"),
                "A disabled own candidate lost its native reason.");
            rel.AvailableActions.Add(new(){Action="ProposeGift",IsAvailable=true,CanAfford=true,FailureFlags="None"});
            Assert(Gift(v,"ProposeGift")?.Parameters["review"]=="own-1","Gift submit missed.");
            rel.GiftDraft.Entities.Clear();
            rel.GiftDraft.CancelOnly=true;
            Assert(Gift(v,"CancelGift")?.Parameters["review"]=="own-1" && Gift(v,"ProposeGift")==null,
                "Damaged draft became uncancellable or editable.");
            rel.GiftDraft.Sender=2;
            Assert(Gift(v,"CancelGift")==null,"Foreign editor crossed seats.");
        });

        Run("17 surrender draft slots keep raw status and forced bit and respect the active editor",()=>
        {
            var v=View();
            var rel=v.Diplomacy.MajorRelations.Single(x=>x.OtherEmpireIndex==2);
            var allow=new SurrenderSelection{Other=2,Op="allow_ally"};
            Assert(allow.Check(v)!=null,"Ally button inferred.");
            rel.AvailableActions.Add(new(){Action="AllowToForceOtherToSurrenderToAlly",IsAvailable=true,CanAfford=true});
            Assert(allow.Check(v)==null,"Ally control missing.");
            var delegated=SimulationOrderToolHandler.TranslateToBridgeCommand("ally","surrender_terms",new()
                {["op"]="allow_ally",["empireId"]="2"},v).Cmd;
            Assert(delegated?.ActionType=="configure_surrender_terms" && delegated.Parameters["op"]=="allow_ally" &&
                delegated.Parameters.Count==2,"Delegation acquired unauthorized editor parameters.");
            var voluntary=new SurrenderPropositionDto{Status="None",PoolAllocationIndex=8,WinnerEmpireIndex=2,
                LoserEmpireIndex=1,EmpireToFill=1,EditorSlot="CurrentSurrenderToOtherProposition",ReceivesEdits=true};
            var forced=new SurrenderPropositionDto{Status="None",PoolAllocationIndex=9,WinnerEmpireIndex=1,
                LoserEmpireIndex=2,EmpireToFill=1,EditorSlot="ForcedOtherToSurrenderProposition",ReceivesEdits=false,IsForced=false};
            v.Diplomacy.SurrenderPropositions=[voluntary,forced];
            var a=new SurrenderSelection{Other=2,Op="propose",Submission=false};
            var b=new SurrenderSelection{Other=2,Op="force",Submission=false};
            Assert(a.Current(v)==voluntary && b.Current(v)==forced && a.Check(v)==null && b.Check(v)!=null &&
                forced.IsForced==false && SurrenderSelection.ForceSlot(forced) &&
                !DiplomaticViewerRules.CanReadSurrender(2,1,2,1,"None"),"Wrong draft, side, or raw value.");
            a.Demands.Add(13,true);
            Assert(a.EditCount==2 && a.Check(v)!=null,"Multiple orders in one request.");
            var d=new SurrenderDemandTermDto{DemandIndex=13,GrievanceType="Trespassing"};
            voluntary.DemandTerms.Add(d);
            string hash=SurrenderSelection.Review(voluntary);
            d.GrievanceType="TradeLeechStarted";
            Assert(hash!=SurrenderSelection.Review(voluntary),"Consent survived grievance type change.");
        });
        Run("17 notifications preserve full history, array precision, actor and source time",()=>
        {
            var v=View();
            int turn=v.Meta.Turn;
            var events=v.EventsAndNotifications;
            events.NotificationCount=231;events.NotificationsTruncated=false;
            events.RecentNotifications=Enumerable.Range(0,231).Select(i=>new TurnNotificationDto{
                ViewerEmpireIndex=1,ObservedAtTurn=turn,FirstSeenTurn=turn-2,NotificationId=i,
                Category="WarningRewardOperation",Fields={{"Level",i.ToString()}}
            }).ToList();
            var first=events.RecentNotifications[0];
            first.Category="TechnologyCompleted";
            first.Payload["UnlockInfo"]=Enumerable.Range(0,11).Select(i=>new {
                UnlockElementName=$"Source_{i}",Amount=16777.217m+i,HiddenTarget=9182781
            }).ToArray();
            var back=System.Text.Json.JsonSerializer.Deserialize<TurnNotificationDto>(
                System.Text.Json.JsonSerializer.Serialize(first))!;
            events.RecentNotifications[0]=back;
            Assert(back.Turn==null && back.ObservedAtTurn==turn && back.FirstSeenTurn==turn-2,
                "The trigger time was replaced by capture time.");
            string panel=EnginePanelInspector.InspectPanel(v,"notifications",null);
            Assert(panel.Contains("231/231") && panel.Contains("Source_10") && panel.Contains("16787.217") &&
                panel.Contains("Other / WarningRewardOperation") && !panel.Contains("9182781") &&
                panel.Contains("event turn unknown"),"Dropped a row, leaked a private field or used substring classification.");
            back.Turn=turn-4;
            Assert(EnginePanelInspector.InspectPanel(v,"notifications",$"T{turn-2}").Contains($"event turn {turn-4}"),
                "An older trigger date lost its first-seen index.");
            back.ViewerEmpireIndex=2;
            Assert(!EnginePanelInspector.InspectPanel(v,"notifications",null).Contains("Source_10"),"Mixed two players' notices.");
        });
        Run("17 cultural popup remains usable without exposing an unknown source",()=>
        {
            var v=View();
            var popup=new CulturalOsmosisDto{Receiver=1,InfluencerEmpireIndex=-1,PoolAllocationIndex=0,
                PlayerEventId="osmosis:offer",OsmosisType="TechnologyForSale",ItemName="Technology_A",
                AcceptMoneyCost=16777.217f,AcceptMoneyCostExact=16777.217m,AcceptFailureFlags="None",
                DiscardInfluenceCost=0,DiscardInfluenceCostExact=0,DiscardFailureFlags="None"};
            v.CultureAndCivics.ActiveOsmosisEvents=[popup];
            var text=EnginePanelInspector.InspectPanel(v,"events",null);
            Assert(text.Contains("Technology_A") && text.Contains("16777.217") && text.Contains("cost 0 Influence") &&
                !text.Contains("From=E-1") && !ActionAvailabilityEvaluator.IsActionableOsmosis(popup,2),
                "An undisclosed actor or a real zero corrupted the receiving player's choice.");
            Assert(LiveSocietyReadout.Shift(new(){ShiftAxis="Axis",ShiftDelta=0})=="Axis 0",
                "A measured neutral change was hidden.");
        });
        Run("17 religion indices and war indicators survive a filtered list and a rising support trend",()=>
        {
            var v=View();
            v.Religion=new ReligionCompleteState { StateReligionIndex=9,CurrentTierIndex=2,StateReligionName="MyFaith",
                KnownReligions=[new(){ReligionIndex=2,Tier=1,Name="Second",FollowersCount=2},
                    new(){ReligionIndex=9,Tier=2,Name="MyFaith",LeaderEmpireIndex=1,FollowersCount=18}],
                Tenets=[new(){TierIndex=4,OwnerReligionIndex=9,DefinitionName="OlderLock"}] };
            Assert(ActionAvailabilityEvaluator.ResolveCurrentTenetTier(v.Religion)==2,
                "A stale lock or list position superseded the current native tier.");
            string religion=EnginePanelInspector.InspectPanel(v,"religion",null);
            Assert(religion.Contains("religionId=9") && religion.Contains("MyFaith") && religion.Contains("religionId=2"),
                "Filtered religions lost their native identifiers.");
            var r=v.Diplomacy.MajorRelations.Single(x=>x.OtherEmpireIndex==2);
            r.WarScoreStatus="Direct";r.WarSupportMaximum=100;r.WarSupportDeltaOverTime=0.001f;
            r.MyCurrentWarScoreExact=16777.217m;r.TheirCurrentWarScoreExact=0m;
            r.WarSupportThresholdToDeclareFormalWar=0;r.DeclareSurpriseWarMoralThreshold=null;
            string detail=EnginePanelInspector.FormatWarSupportPanelDetail(r);
            Assert(!detail.Contains("TurnsBeforeOutOfWarSupport") && detail.Contains("16777.217/0") &&
                detail.Contains("+0.001/t") && !detail.Contains("ThresholdToDeclareSurpriseWar"),
                "The panel fabricated a countdown or lost a measured value.");
            r.TurnsBeforeOutOfWarSupport=0;
            Assert(EnginePanelInspector.FormatWarSupportPanelDetail(r).Contains("TurnsBeforeOutOfWarSupport=`0`"),
                "An actual zero indicator was dropped.");
        });
        Run("17 aid, duration and wonder constraints preserve unknowns, zeroes and forbidden names",()=>
        {
            var row=new ArtificialWonderDto{ExtractResource=true,Prerequisites=new(){
                Terrain="Forbidden",TerrainTypes=["Ocean","Lake"],PointOfInterest="Forbidden",PointOfInterestNames=["Obsidian"]}};
            string constraints=ActionAvailabilityEvaluator.FormatWonderEngineRequirements(row);
            var v=View();
            row.CanClaimNow=true;row.ValidPlacementSitesKnown=true;row.ValidPlacementSiteCount=0;
            v.WondersAndProjects.ArtificialWonders=[row];
            Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability("claim_wonder",v).IsAvailable,
                "Zero current placement sites hid an independently enabled claim.");
            Assert(constraints.Contains("Forbidden [Ocean, Lake]") && constraints.Contains("Obsidian") &&
                !constraints.Contains("Luxury") && !constraints.Contains("Coastal"),"Misread forbidden set.");
            var choice=new NarrativeChoiceDto{Effects=[new(){Kind="SimulationEventEffect_ApplyStatus",DefinitionNames=["X"],Duration=0},
                new(){Kind="SimulationEventEffect_FutureRule",Amount=-1}]};
            var lines=NarrativeEffects.Lines(choice);
            Assert(lines.Count==2 && lines[0].Contains("duration=0") && lines[1].Contains("FutureRule -1"),
                "Unsupported or permanent effect disappeared.");
            var leverage=new LeverageActionDto{Name="Leverage_Test",FailureFlags="None",IsAvailable=true,LeveragePointCost=0,Value=-1};
            Assert(leverage.CooldownRemainingTurns==null && ConsulateChoice.CanUse(leverage) &&
                new GrievanceOpportunityDto().Cost==null && new MajorDiplomaticRelationDto().TurnsBeforeOutOfWarSupport==null &&
                new RentableMercenaryArmyDto().RentCost==null,"Unknown was turned into zero or a cooldown.");
            var religion=new ReligionCompleteState{Tenets=[new(){DefinitionName="Origin",TierIndex=0,IsAvailable=true,
                OwnerReligionIndex=-1,ChooseFailureFlags="InvalidTier"}]};
            Assert(ActionAvailabilityEvaluator.IsTenetCandidate(religion.Tenets[0],0),"Next-tenet gate disabled founding.");
            Assert(!ActionAvailabilityEvaluator.IsTenetCandidate(new(){TierIndex=2,IsAvailable=true,
                OwnerReligionIndex=-1,DefinitionName="Missing",NextTenetCheckKnown=false},2),"Unreadable tier became available.");
        });
    }
}
