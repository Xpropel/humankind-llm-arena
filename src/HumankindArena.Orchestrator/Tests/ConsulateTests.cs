using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunConsulateTests(Action<string,Action> Run)
    {
        const string agreement="ShareDiplomatVision";
        static EmpireCompleteHumanView Desk()
        {
            var v=FieldView();var d=v.Diplomacy;
            d.ExpansionActive=true;
            d.HasConsulate=true;
            d.MajorRelations=[new(){OtherEmpireIndex=2,OtherIsAlive=true,MyLeverageStock=12,
                ConsulateOptions=[new(){Viewer=1,Peer=2,Turn=127,Agreement=agreement,Action="Propose",Flags="None"}]}];
            return v;
        }
        static GameActionCommandDto? Map(EmpireCompleteHumanView view,Dictionary<string,string> args)=>
            SimulationOrderToolHandler.TranslateToBridgeCommand("try","consulate_action",args,view).Cmd;
        static OrderOutcomeKind Receipt(EmpireCompleteHumanView v,EmpireCompleteHumanView now,GameActionCommandDto cmd,string order)
        {
            return SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,
                new(){Succeeded=true,OrderType=order},v,now).Outcome;
        }
        Run("A T356 wartime agreement rejection reads its actual levels instead of the peacetime ladder",()=>
        {
            var v=Desk();var r=v.Diplomacy.MajorRelations[0];
            r.CurrentLevels=new(){Military="Attack",Economical="DestroyTrade"};
            r.MaximumLevels=new(){Military="Attack"};
            r.IsAtWar=true;r.DiplomaticState="War";
            var a=new DiplomaticActionOptionDto{Action="ProposeMilitaryAgreement",IsAvailable=false,CanAfford=true,FailureFlags="WrongEscalationStatus"};
            r.AvailableActions=[a];
            string hint=EnginePanelInspector.AgreementLimit(v,r,a.Action);
            Assert(hint.Contains("at war") && hint.Contains("Attack") && !hint.Contains("NonAggression") && !hint.Contains("Next="),
                "Misleading agreement hint.");
            r.IsAtWar=false;r.DiplomaticState="Peace";r.CurrentLevels.Military="Skirmish";
            r.MaximumLevels.Military="NewLimit";r.NextLevels=new(){Military="NewStep"};
            a.IsAvailable=true;a.FailureFlags="None";
            hint=EnginePanelInspector.CurrentAgreementHint(v,r,a.Action);
            Assert(hint.Contains("NewLimit") && hint.Contains("NewStep") && !hint.Contains("0 upkeep"),"Static price or level.");
        });
        Run("A consulate order requires its own enabled action and cannot invent a proposal or a recipient",()=>
        {
            var v=Desk();
            var args=new Dictionary<string,string>{{"empireId","2"},{"op","agreement"},{"agreement",agreement}};
            Assert(Map(v,args)==null,"Missing action implicitly proposed.");
            args["action"]="Propose";
            Assert(Map(v,args)?.ActionType=="consulate_agreement" && ConsulateChoice.Available(v),"Valid proposal missing.");
            args["empireId"]="3";
            Assert(Map(v,args)==null,"Guessed partner.");
            args["empireId"]="2";
            v.Diplomacy.ExpansionActive=false;
            Assert(!ConsulateChoice.Available(v) && Map(v,args)==null,"Expansion disabled.");
            v.Diplomacy.ExpansionActive=true;
            var option=v.Diplomacy.MajorRelations[0].ConsulateOptions.Single();
            option.Viewer=2;
            Assert(!ConsulateChoice.Scoped(v) && Map(v,args)==null,"Wrong side.");
            option.Viewer=1;option.Turn++;
            Assert(!ConsulateChoice.Scoped(v),"Different turn.");
            option.Turn--;option.Flags="ActionLocked";
            Assert(!ConsulateChoice.Available(v) && Map(v,args)==null,"Locked.");
        });
        Run("An incoming consulate offer binds the raw amount, partner, signer and agreement",()=>
        {
            var v=Desk();var r=v.Diplomacy.MajorRelations[0];
            r.PendingConsulateProposition=new(){AgreementType=agreement,Status="Proposed",InitiatorEmpireIndex=2,
                SignerEmpireIndex=1,TurnProposed=126,Bribe=0};
            r.ConsulateOptions[0].Action="Accept";
            var args=new Dictionary<string,string>{{"op","agreement"},{"action","accept"},{"empireId","2"},{"agreement",agreement}};
            var cmd=Map(v,args)!;
            var next=Desk();next.Meta.SandboxFrame++;
            next.Diplomacy.MajorRelations[0].ConsulateAgreements.Add(new(){AgreementType=agreement,State="Accepted",InitiatorEmpireIndex=2,TurnActivated=127});
            const string order="OrderMakeConsulatAgreementAction";
            Assert(Receipt(v,next,cmd,order)==OrderOutcomeKind.Applied,"No acceptance evidence.");
            r.PendingConsulateProposition.Bribe=126;
            Assert(Receipt(v,next,cmd,order)!=OrderOutcomeKind.Applied &&
                SimulationOrderToolHandler.ValidateAgainstLiveState(cmd,v)?.Contains("ConsulateUnavailable")==true,"Changed price.");
            r.PendingConsulateProposition.SignerEmpireIndex=2;
            Assert(Map(v,args)==null,"Offered self-acceptance.");
            r.PendingConsulateProposition.SignerEmpireIndex=1;
            r.PendingConsulateProposition.AgreementType="ParticipateInOtherWonder";
            Assert(Map(v,args)==null,"Wrong contract.");
        });
        Run("Partner leverage budget and action timestamp are independent of effect duration",()=>
        {
            var a=Desk();var b=Desk();
            const string op="LeverageReduceWarScore";
            var x=a.Diplomacy.MajorRelations[0];var y=b.Diplomacy.MajorRelations[0];
            x.LeverageActions=[new(){Name=op,FailureFlags="None",IsAvailable=true,LeveragePointCost=5,Value=-10,
                DurationTurns=7,CooldownRemainingTurns=0,LastUsedTurn=50}];
            b.Meta.SandboxFrame++;
            y.MyLeverageStock=7;
            y.LeverageActions=[new(){Name=op,FailureFlags="ActionNotReady",LeveragePointCost=5,CooldownRemainingTurns=1,
                DurationTurns=7,LastUsedTurn=50}];
            Dictionary<string,string> args=new(){{"op","leverage"},{"action",op},{"empireId","2"}};
            var cmd=Map(a,args)!;
            Assert(Receipt(a,b,cmd,"OrderUseLeverageAction")!=OrderOutcomeKind.Applied,"Point change alone proved leverage.");
            y.LeverageActions[0].LastUsedTurn=127;
            Assert(Receipt(a,b,cmd,"OrderUseLeverageAction")==OrderOutcomeKind.Applied,"Exact use missing.");
            x.MyLeverageStock=4;
            Assert(Map(a,args)==null,"Unaffordable action.");
        });
        Run("Diplomat territory eligibility requires an observed target and the correct seat's affinity",()=>
        {
            var v=Desk();
            v.Diplomacy.HasConsulate=false;
            v.Diplomacy.MajorRelations[0].ConsulateOptions.Clear();
            v.Map.ExploredHexTiles[2].TerritoryIndex=9;
            v.Map.ExploredTerritories=[new(){TerritoryIndex=9,OwnerEmpireIndex=2,AdminCenterTileIndex=2}];
            v.Diplomacy.Demilitarization=new(){Viewer=1,Turn=127,Duration=6,Cooldown=0,Flags="None",Eligible=[9]};
            Dictionary<string,string> args=new(){{"op","demilitarize"},{"territoryId","9"}};
            Assert(Map(v,args)!=null && ActionAvailabilityEvaluator.EvaluateToolAvailability("consulate_action",v).IsAvailable,
                "A real affinity choice incorrectly required a consulate.");
            v.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged";
            Assert(!ConsulateChoice.Scoped(v) && Map(v,args)==null,"Lost vision.");
            v.Map.ExploredHexTiles[2].VisibilityState="LiveVisible";v.Diplomacy.Demilitarization.Cooldown=1;
            Assert(Map(v,args)==null,"On cooldown.");
        });
    }
}
