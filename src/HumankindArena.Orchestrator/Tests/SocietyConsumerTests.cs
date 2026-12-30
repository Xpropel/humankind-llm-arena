using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSocietyConsumerTests(Action<string,Action> Run,Func<EmpireCompleteHumanView> View)
    {
        Run("17 society consumers preserve exact civic quotes and three affordability states",()=>
        {
            var v=View();
            var cc=v.CultureAndCivics;
            cc.Civics=[new(){DefinitionName="CustomLaw",Status="Available",IsReversible=true,CanEnactNow=true,
                Choices=[new(){ChoiceIndex=7,Name="CustomDecision"}]}];
            cc.EnactCivicInfluenceCost=32768f;cc.EnactCivicInfluenceCostExact=32768.001m;
            cc.CanAffordEnactCivic=null;cc.CanAffordCancelCivic=null;
            v.Economy.InfluenceStock=0;v.Economy.InfluenceStockExact=0;
            var order=new GameActionCommandDto{ActionType="activate_civic",Parameters=new(){{"civicName","CustomLaw"},{"choiceIndex","7"}}};
            bool Eligible()=>ActionAvailabilityEvaluator.EvaluateToolAvailability("enact_civic",v).IsAvailable &&
                SimulationOrderToolHandler.ValidateAgainstLiveState(order,v)==null;
            string Panel()=>EnginePanelInspector.InspectPanel(v,"civics",null);
            Assert(Eligible() && Panel().Contains("32768.001") && Panel().Contains("affordability unknown") &&
                EnginePanelInspector.InspectPanel(v,"rules",null).Contains("32768.001, affordable unknown"),
                "Missing per-seat affordability vetoed an eligible request or rounded the price.");
            cc.CanAffordEnactCivic=false;
            Assert(!Eligible() && !Panel().Contains("READY TO ENACT"),"Explicit budget veto ignored.");
            cc.CanAffordEnactCivic=true;
            Assert(Eligible() && Panel().Contains("READY TO ENACT"),"UI veto guessed from stock.");
            order.Parameters["choiceIndex"]="0";
            Assert(!Eligible(),"Unlisted index passed a custom law.");
            cc.EnactCivicInfluenceCost=null;cc.EnactCivicInfluenceCostExact=null;
            Assert(Panel().Contains("Cost**: `unknown`"),"Missing quote became free.");
        });

        Run("17 society consumers check actual repeal facts and avoid synthetic axis limits",()=>
        {
            var v=View();
            var cc=v.CultureAndCivics;
            cc.Civics=[new(){DefinitionName="Custom",IsReversible=true,ActiveChoiceName="LiveChoice"},
                new(){DefinitionName="Other",IsReversible=false,ActiveChoiceName="Y",RequiredCivic="Custom",RequiredChoices=["LiveChoice"]}];
            cc.AxesUnlocked=null;
            cc.IdeologicalAxes=[new(){AxisName="Freedom",Value=22,IsActive=true,OrientationName="Special",SectionIndex=5}];
            cc.CanAffordCancelCivic=null;cc.CancelCivicInfluenceCostExact=0;
            string panel=EnginePanelInspector.InspectPanel(v,"civics",null);
            var order=new GameActionCommandDto{ActionType="cancel_civic",Parameters=new(){{"civicName","Custom"}}};
            bool Eligible()=>ActionAvailabilityEvaluator.EvaluateToolAvailability("repeal_civic",v).IsAvailable &&
                SimulationOrderToolHandler.ValidateAgainstLiveState(order,v)==null;
            Assert(Eligible() && panel.Contains("thresholds unavailable") && !panel.Contains("-10..+10") &&
                !panel.Contains("RepealBlocked") && !panel.Contains("zero cooldown"),"Inferred scale or dependency veto.");
            cc.CanAffordCancelCivic=true;
            cc.Civics[0].CancelFailureFlags="OtherCivicDependant";
            Assert(!Eligible() && EnginePanelInspector.InspectPanel(v,"civics",null).Contains("OtherCivicDependant"),
                "The native cancellation veto was omitted.");
            cc.Civics.Add(new(){DefinitionName="Separate",ActiveChoiceName="Z",IsReversible=true,CancelFailureFlags="None"});
            Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability("repeal_civic",v).IsAvailable &&
                SimulationOrderToolHandler.ValidateAgainstLiveState(order,v)!=null,"A different eligible law overrode a veto.");
            cc.Civics.RemoveAt(2);
            cc.Civics[0].CancelFailureFlags="None";
            Assert(Eligible(),"The native affirmative result was replaced by a static dependency guess.");
            cc.CanAffordCancelCivic=false;Assert(!Eligible(),"Cancel affordability veto lost.");
            cc.CanAffordCancelCivic=true;cc.Civics[0].IsReversible=false;Assert(!Eligible(),"Irreversibility lost.");
        });

        Run("17 society consumers list every contacted faith and require the actual conversion decision",()=>
        {
            var v=View();v.EraAndCulture.CurrentEraIndex=0;
            v.Economy.TotalCitiesPopulation=50;
            var rel=v.Religion=new ReligionCompleteState{StateReligionIndex=-1,
                KnownReligions=[new(){ReligionIndex=37,LeaderEmpireIndex=-1,Tier=-1,Name="",ConversionKnown=true,CanConvertTo=true}],
                Tenets=[new(){TierIndex=0,IsAvailable=true,DefinitionName="Origin",OwnerReligionIndex=-1}]};
            string Panel()=>EnginePanelInspector.InspectPanel(v,"religion",null);
            bool Adopt()=>SimulationOrderToolHandler.TranslateToBridgeCommand("adopt","adopt_religion",
                new(){{"religionId","37"}},v).Cmd!=null;
            Assert(Panel().Contains("religionId=37") && Panel().Contains("CanAdopt=`True`") && Adopt() &&
                !ActionAvailabilityEvaluator.EvaluateToolAvailability("pick_tenet",v).IsAvailable &&
                !Panel().Contains("/10"),"An unnamed faith vanished or population implied founding.");
            rel.KnownReligions[0].ConversionKnown=null;
            Assert(!Adopt() && Panel().Contains("CanAdopt=`Unknown`"),"Unknown conversion was treated as enabled.");
            rel.CanCreateFirstReligion=true;
            Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability("pick_tenet",v).IsAvailable,
                "An era assumption defeated explicit founding eligibility.");
        });

        Run("The religion-wide total can change before a tenet request, independently of local followers",()=>
        {
            var v=View();
            v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.SandboxFrame=5884;
            var r=v.Religion=new ReligionCompleteState{StateReligionIndex=3,CurrentTierIndex=1,FollowersCount=20,
                KnownReligions=[new(){ReligionIndex=3,Tier=1,LeaderEmpireIndex=v.Meta.EmpireIndex,
                    FollowersCount=45,ViewerFollowers=20}],
                TenetTiers=[new(){TierIndex=2,CanChoose=true,FailureFlags="None",FollowersThreshold=45}],
                Tenets=[new(){TierIndex=2,DefinitionName="Tenet_Choice",IsAvailable=true,ChooseFailureFlags="None",NextTenetCheckKnown=true}]};
            var initial=LiveSocietyReadout.TenetReadings(v);
            Assert(initial.Contains("Religion-wide followers=45, threshold=45") && initial.Contains("your empire=20") &&
                initial.Contains("CanChoose=True"),"Local followers replaced the worldwide counter.");
            v.Meta.SandboxFrame=5964;
            var summary=r.KnownReligions[0];summary.ViewerFollowers=r.FollowersCount=16;summary.FollowersCount=37;
            r.TenetTiers[0].CanChoose=false;r.TenetTiers[0].FailureFlags="NotEnoughFollowers";
            var no=SimulationOrderToolHandler.TranslateToBridgeCommand("test","pick_tenet",new(){{"tenet","Tenet_Choice"}},v);
            Assert(no.Cmd==null && no.Error!=null && no.Error.Contains("NotEnoughFollowers") &&
                no.Error.Contains("F5964") && no.Error.Contains("Religion-wide followers=37, threshold=45") &&
                no.Error.Contains("your empire=16"),"The later decision lost the verified follower counts.");
            summary.FollowersCount=null;summary.ViewerFollowers=0;
            Assert(LiveSocietyReadout.TenetReadings(v).Contains("Religion-wide followers=unknown") &&
                LiveSocietyReadout.TenetReadings(v).Contains("your empire=unknown"),"Inconsistent totals became known.");
            r.FollowersCount=0;
            Assert(LiveSocietyReadout.TenetReadings(v).Contains("your empire=0"),"True local zero lost.");
            summary.LeaderEmpireIndex=null;
            Assert(LiveSocietyReadout.TenetReadings(v)=="","Ambiguous leadership leaked a state action.");
        });
        Run("Current religion changes reject aliases, malformed indices and duplicate choices",()=>
        {
            var v=View();v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Religion=new(){StateReligionIndex=8,KnownReligions=[new(){ReligionIndex=0,ConversionKnown=true,CanConvertTo=true}]};
            bool Ok(Dictionary<string,string> a)=>SimulationOrderToolHandler.TranslateToBridgeCommand("id","adopt_religion",a,v).Cmd!=null;
            Assert(Ok(new(){{"religionId","0"}}) && !Ok(new(){{"religionId","+0"}}) &&
                !Ok(new(){{"religionId","0"},{"religion","8"}}) && !Ok(new(){{"religionIndex","0"}}),"A hidden selector or coerced number reached conversion.");
            v.Religion.KnownReligions.Add(v.Religion.KnownReligions[0]);
            Assert(!Ok(new(){{"religionId","0"}}),"Duplicate conversion should require an unambiguous selection.");
        });

        Run("17 society consumers respect scoped affinity choices without fixed era or city caps",()=>
        {
            var v=View();var ec=v.EraAndCulture;ec.CurrentEraIndex=0;ec.AffinityOrientation="Builder";
            v.Settlements=[new(){SettlementGuid=41,Status="City",IndustryModeActive=true},
                new(){SettlementGuid=42,Status="City"}];
            ec.AffinityTargets=new(){ViewerEmpireIndex=v.Meta.EmpireIndex,SandboxFrame=v.Meta.SandboxFrame,
                Turn=v.Meta.Turn,Ability=AffinityChoices.Builder,
                Targets=[new(){TargetId=42,FailureFlags="None",CooldownTurns=0,ToggledOn=false}]};
            var order=new GameActionCommandDto{ActionType="use_affinity_ability",
                Parameters=new(){{"ability",AffinityChoices.Builder},{"settlementGuid","42"}}};
            Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability("use_affinity",v).IsAvailable &&
                SimulationOrderToolHandler.ValidateAgainstLiveState(order,v)==null &&
                AffinityChoicePanel.Overview(v,8).Contains("cityId=42"),"A legacy city cap or era check hid the active choice.");
            ec.AffinityTargets.ViewerEmpireIndex=2;
            Assert(!ActionAvailabilityEvaluator.EvaluateToolAvailability("use_affinity",v).IsAvailable &&
                SimulationOrderToolHandler.ValidateAgainstLiveState(order,v)!=null &&
                !AffinityChoicePanel.Overview(v,8).Contains("42"),"Cross-seat menu reached the model.");
        });

        Run("17 society consumers use current target clocks in live prompts",()=>
        {
            var manuals=new ManualRepository(Path.Combine(TestProjectRoot,"manuals"));
            foreach(var (orientation,ability) in new[]{("Builder",AffinityChoices.Builder),("Scientist",AffinityChoices.Scientist)})
            {
                var v=BuildBaseEra1View();
                v.Meta.BridgeVersion="0.6.17";
                v.EraAndCulture.AffinityOrientation=orientation;
                v.EraAndCulture.AffinityTargets=new(){ViewerEmpireIndex=v.Meta.EmpireIndex,
                    Turn=v.Meta.Turn,SandboxFrame=v.Meta.SandboxFrame,Ability=ability,
                    Targets=[new(){TargetId=v.Settlements[0].SettlementGuid,ToggledOn=false,CooldownTurns=0,
                        FailureFlags="None",ActiveDurationMaximum=9,CooldownDuration=7}]};
                var (text,_)=TurnPromptAssembler.Assemble(v,manuals,matchMaxTurns:600);
                Assert(text.Contains(ability) && text.Contains("cityId=") && text.Contains("maximum 9t") &&
                    text.Contains("after switch-off 7t cooldown") && !text.Contains("100% [1:1]") &&
                    !text.Contains("max 1 City at a time"),"The target list was hidden or replaced by generic mode rules.");
            }
        });

        Run("17 society consumers show only enabled gift and consulate replies",()=>
        {
            var v=View();
            var peer=v.Diplomacy.MajorRelations.Single(r=>r.OtherEmpireIndex==2);
            peer.AvailableActions=[new(){Action="AcceptGift",FailureFlags="NotReady"},
                new(){Action="RefuseGift",IsAvailable=true,CanAfford=true,FailureFlags="None"}];
            v.Diplomacy.PendingGifts=[new(){GiftPropositionIndex=2,InitiatorEmpireIndex=2,OtherEmpireIndex=1,
                ProposedAtTurn=v.Meta.Turn,Status="Proposed",MoneyExact=11.001m,MoneyCurrent=11.001f,InfluenceCurrent=0,InfluenceExact=0}];
            bool Reply(string action)=>SimulationOrderToolHandler.TranslateToBridgeCommand("gift","diplomacy",
                new(){{"action",action},{"empireId","2"}},v).Cmd!=null;
            Assert(Reply("RefuseGift") && !Reply("AcceptGift"),"Unavailable gift reply routed.");
            v.Diplomacy.ExpansionActive=true;
            v.Diplomacy.HasConsulate=true;
            peer.PendingConsulateProposition=new(){InitiatorEmpireIndex=2,SignerEmpireIndex=1,TurnProposed=v.Meta.Turn,
                AgreementType="ShareDiplomatVision",Status="Proposed"};
            peer.ConsulateOptions=[new(){Peer=2,Viewer=1,Turn=v.Meta.Turn,Flags="None",Agreement="ShareDiplomatVision",Action="Refuse"}];
            var items=MandatoryDecisionService.EvaluateSameTurnWakeUpItems(v);
            var gift=items.Single(x=>x.Category=="DiplomaticGift").ShortPromptLine;
            var offer=items.Single(x=>x.Category=="ConsulateProposal").ShortPromptLine;
            Assert(gift.Contains("RefuseGift") && !gift.Contains("AcceptGift") &&
                offer.Contains("\"Refuse\"") && !offer.Contains("\"Accept\"") && !offer.Contains("\"Counter\""),
                "A generic response set overrode enabled native controls.");
        });

        Run("17 society consumers do not infer treaties or a winner action from raw labels",()=>
        {
            var v=View();var peer=v.Diplomacy.MajorRelations.First(r=>r.OtherEmpireIndex==2);
            peer.AvailableActions=[new(){Action="AllowToForceOtherToSurrender",IsAvailable=true,CanAfford=false},
                new(){Action="SignTreaty",IsAvailable=true,CanAfford=true}];
            var panel=EnginePanelInspector.InspectPanel(v,"diplomacy","2");
            Assert(!panel.Contains("FORCE SURRENDER READY") && !panel.Contains("Pending Incoming Treaty Proposal") &&
                MandatoryDecisionService.EvaluateSameTurnWakeUpItems(v).All(x=>!x.ShortPromptLine.Contains("End-War Peace Treaty")),
                "Fabricated an agreement or an unaffordable surrender.");
            for(int i=0;i<24;i++)
            {
                peer.LeverageActions.Add(new(){Name=$"Leverage_Test_{i}",IsAvailable=false,FailureFlags="ActionNotReady",LeveragePointCost=3});
                peer.BribeCosts.Add(new(){Name=$"Receipt_{i}",Cost=1,CostExact=1.001m});
            }
            var full=EnginePanelInspector.InspectPanel(v,"diplomacy","2");
            Assert(full.Contains("Leverage_Test_23") && full.Contains("Receipt_23=1.001"),"Complete embassy panel truncated its last quote.");
        });
    }
}
