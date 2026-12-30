using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private sealed class R283Signing
    {
        internal readonly EmpireCompleteHumanView Before=FieldView(1),After=FieldView(1);
        internal MajorDiplomaticRelationDto Left=>Before.Diplomacy.MajorRelations[0];
        internal MajorDiplomaticRelationDto Right=>After.Diplomacy.MajorRelations[0];
        internal readonly GameActionCommandDto Cmd=new(){ActionType="diplomatic_action",ActionId="sign",
            Parameters=new(){{"action","SignAgreement"},{"otherEmpireIndex","2"}}};
        internal readonly GameActionResultDto Ticket=new(){ActionType="diplomatic_action",ActionId="sign",
            OrderType="OrderDiplomaticAction",Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",
            PostOrderResponseValue=1,OutcomeKind=OrderOutcomeKind.PendingOrUnverified};

        internal R283Signing(bool counter=false)
        {
            DiplomaticPropositionDto Offer()=>new(){Category="Economical",Status=counter?"Countered":"Proposed",
                InitiatorEmpireIndex=counter?1:2,SignerEmpireIndex=1,TurnProposed=5,Bribe=4.945f,BribeExact=4.945m};
            foreach(var v in new[]{Before,After}){
                bool done=v==After;var m=v.Meta;
                m.GameId="game";m.LoadId="load";m.EmpireIndex=1;m.EmpireGuid=11;m.Turn=5;
                m.SandboxFrame=done?62:59;m.SeatObservationSequence=done?21:20;
                m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(m.SandboxFrame);
                m.BridgeVersion="0.6.20";m.IsAlive=true;m.WorldSeed=null;m.NumberOfMajorEmpires=4;
                m.KnownFameStandings=[new(){EmpireIndex=1,IsSelf=true},new(){EmpireIndex=2}];
                v.UnavailableSections.Clear();
                var level=done?"AllResourceTrade":"LuxuryTrade";
                v.Diplomacy.MajorRelations=[new(){OtherEmpireIndex=2,IsFullyKnown=true,OtherIsAlive=true,
                    IsAtWar=false,DiplomaticState="Peace",TurnWhenStateBegun=3,
                    ActiveAgreements=$"'Skirmish, {level}, ClosedBorder, ShareCapitalPosition'",
                    CurrentLevels=new(){Military="Skirmish",Cultural="ClosedBorder",Economical=level,Information="ShareCapitalPosition"},
                    NextLevels=new(){Economical=done?"":"AllResourceTrade"},MaximumLevels=new(){Economical="AllResourceTrade"},
                    Conflict=new(){ViewerEmpireIndex=1,PartnerEmpireIndex=2,EffectiveState="Peace",RelationState="Peace"}}];
            }
            Left.PendingAgreementProposition=Offer();Left.Conflict.Agreement=Offer();
            Left.AvailableActions=[new(){Action="SignAgreement",IsAvailable=true,CanAfford=true,FailureFlags="None",
                DestinationState="Peace",DestinationAgreements=Right.ActiveAgreements}];
            Bind();
        }
        internal void Bind()=>Cmd.Parameters["review"]=BilateralOrderRules.Reply(1,Left,"SignAgreement");
        internal (OrderOutcomeKind Outcome,string Feedback) Check()=>
            SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,Cmd,Ticket,Before,After);
        internal void MissingPreview(){
            Left.NextLevels=null!;
            Left.AvailableActions[0].DestinationState=null!;
            Left.AvailableActions[0].DestinationAgreements=null!;
        }
        internal void Downgrade(){
            Right.CurrentLevels.Economical="ForbidNewTrade";
            Right.ActiveAgreements="'Skirmish, ForbidNewTrade, ClosedBorder, ShareCapitalPosition'";
        }
        internal void Legacy(){
            Before.Meta.BridgeVersion=After.Meta.BridgeVersion="0.6.17";
            Left.MaximumLevels=Right.MaximumLevels=null!;
            Left.Conflict=Right.Conflict=null!;
            MissingPreview();
        }
        internal void Pending(){
            var r=Check();
            Assert(r.Outcome==OrderOutcomeKind.PendingOrUnverified && !r.Feedback.Contains("Confirmed SignAgreement") &&
                !r.Feedback.Contains("HiddenFixture"),"Unproved level transition produced confirmation or exposed a hidden term.");
        }
    }

    private static void RunAgreementQuote285(Action<string,Action> run)
    {
        const string disabled="0 Money transfer on Sign. Counter unavailable now. E2 would pay you `4.945` Money only by signing a counter.";
        const string signed="Confirmed SignAgreement with E2. State Peace -> Peace. Military agreement Skirmish -> NonAggression.";
        R283Signing Case(bool returned=false)
        {
            var x=new R283Signing(returned);
            foreach(var v in new[]{x.Before,x.After})
            {
                v.Diplomacy.GrievanceViewerEmpireIndex=1;
                foreach(var s in v.Meta.KnownFameStandings)s.IsAlive=true;
                var r=v.Diplomacy.MajorRelations.Single();
                r.CurrentLevels.Economical="LuxuryTrade";
                string level=v==x.Before?"Skirmish":"NonAggression";
                r.CurrentLevels.Military=level;
                r.ActiveAgreements=$"'{level}, LuxuryTrade, ClosedBorder, ShareCapitalPosition'";
                r.NextLevels.Military="NonAggression";
                r.MaximumLevels.Military="NonAggression";
            }
            x.Left.PendingAgreementProposition.Category=x.Left.Conflict.Agreement.Category="Military";
            var sign=x.Left.AvailableActions[0];
            sign.DestinationAgreements=x.Right.ActiveAgreements;
            if(returned){sign.MoneyCost=4.945f;sign.MoneyCostExact=4.945m;}
            x.Left.AvailableActions.Add(new(){Action="IgnoreAgreement",IsAvailable=true,CanAfford=true,FailureFlags="None"});
            x.Left.AvailableActions.Add(new(){Action="CounterAgreement",IsAvailable=false,CanAfford=true,FailureFlags="WrongDiplomaticAction"});
            x.Bind();
            return x;
        }
        string Panel(R283Signing x)=>EnginePanelInspector.InspectPanel(x.Before,"diplomacy","2")
            .Split('\n').Single(s=>s.Contains("**Pending Agreement Proposal**"));
        string Gate(R283Signing x)=>MandatoryDecisionService.EvaluateSameTurnWakeUpItems(x.Before)
            .Single(i=>i.IsHardEngineLock && i.ReferenceId.StartsWith("2:Agreement:",StringComparison.Ordinal)).ShortPromptLine;
        string Wake(R283Signing x)=>(string)typeof(TurnPromptAssembler).GetMethod("BuildWakeUpPeerDiplomacyDossier",
            System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static)!.Invoke(null,new object[]{x.Before,2})!;
        run("R285 positive counter quote with disabled button retains sign and ignore without a payment claim",()=>{
            var x=Case();
            string review=x.Cmd.Parameters["review"];
            string original=EnginePanelInspector.FormatPropositionMoneyClause("Proposed",4.945f,true,true,4.945m);
            foreach(string text in new[]{Panel(x),Gate(x),Wake(x)})
                Assert(text.Contains(disabled) && !text.Contains("optional Counter fee") &&
                    text.Contains("\"SignAgreement\" | \"IgnoreAgreement\"") && !text.Contains("\"CounterAgreement\"") &&
                    text.Contains("Current Military:Skirmish. If signed Military:NonAggression."),
                    "A quote suggested an unavailable reply or replaced a real level preview.");
            Assert(disabled.Length<=original.Length && System.Text.Encoding.UTF8.GetByteCount(disabled)<=System.Text.Encoding.UTF8.GetByteCount(original)
                && review.Length==64 && BilateralOrderRules.Reply(1,x.Left,"SignAgreement")==review &&
                DiplomaticViewerRules.SigningMoneyExact(1,x.Left,"SignAgreement")==0m &&
                EmbassyBinding.SigningTransfer(x.Before.Meta,x.Left,"SignAgreement")==null &&
                x.Check()==(OrderOutcomeKind.Applied,signed),"The disabled counter changed signing, price or receipt.");
            var blocked=x.Left.AvailableActions[2];
            blocked.IsAvailable=true;blocked.CanAfford=false;blocked.FailureFlags="None";
            Assert(Panel(x).Contains(disabled),"An unaffordable counter was advertised.");
            blocked.CanAfford=true;
            Assert(Panel(x).Contains(original) && Gate(x).Contains("\"CounterAgreement\"") &&
                !Wake(x).Contains(disabled) && x.Check()==(OrderOutcomeKind.Applied,signed),
                "An enabled counter was hidden or a normal signature changed.");
            var other=Case();
            var contact=other.Left;
            contact.OtherEmpireIndex=contact.Conflict.PartnerEmpireIndex=3;
            contact.PendingAgreementProposition.InitiatorEmpireIndex=contact.Conflict.Agreement.InitiatorEmpireIndex=3;
            x.Before.Meta.KnownFameStandings.Add(new(){EmpireIndex=3,IsAlive=true});
            x.Before.Diplomacy.MajorRelations.Add(contact);
            string third=EnginePanelInspector.InspectPanel(x.Before,"diplomacy","3");
            Assert(Panel(x).Contains(original) && !Panel(x).Contains(disabled) &&
                third.Contains("Counter unavailable now. E3 would pay you") && !third.Contains("E2 would pay you"),
                "A second contact borrowed the first contact's button or transfer direction.");
        });
        run("R285 ordinary and countered agreements distinguish signer, changed terms and unbound buttons",()=>{
            var returned=Case(true);
            Assert(Panel(returned).Contains("ActiveCounterFee=`4.945`") && !Gate(returned).Contains(disabled) &&
                EmbassyBinding.SigningTransfer(returned.Before.Meta,returned.Left,"SignAgreement")==4.945m &&
                returned.Check()==(OrderOutcomeKind.Applied,signed),"A signed counter lost its actual price or wording.");
            returned.Left.PendingAgreementProposition.BribeExact=returned.Left.Conflict.Agreement.BribeExact=null;
            returned.Left.PendingAgreementProposition.Bribe=returned.Left.Conflict.Agreement.Bribe=null;
            returned.Bind();
            Assert(Panel(returned).Contains("Money transfer unknown") && !Gate(returned).Contains("\"SignAgreement\""),
                "The missing price of a returned counter was interpreted as zero.");
            returned.Pending();
            foreach(var mutate in new Action<R283Signing>[]{
                x=>x.Left.AvailableActions.RemoveAt(2),
                x=>x.Left.AvailableActions.Add(x.Left.AvailableActions[2]),
                x=>x.Left.AvailableActions[2].FailureFlags="None",
                x=>x.Left.AvailableActions[0].CanAfford=false,
                x=>x.Left.AvailableActions[0].MoneyCostExact=8m,
                x=>x.Left.PendingAgreementProposition.SignerEmpireIndex=2,
                x=>x.Left.Conflict.Agreement.BribeExact=8m,
                x=>x.Left.Conflict.ViewerEmpireIndex=0,
                x=>x.Left.NextLevels.Military="Skirmish",
                x=>x.Before.Meta.BridgeVersion="0.6.17",
                x=>{x.Left.PendingAgreementProposition.BribeExact=x.Left.Conflict.Agreement.BribeExact=0m;
                    x.Left.PendingAgreementProposition.Bribe=x.Left.Conflict.Agreement.Bribe=0f;}})
            {
                var x=Case();mutate(x);
                var p=x.Left.PendingAgreementProposition;
                string old=EnginePanelInspector.FormatPropositionMoneyClause(p.Status,p.Bribe,p.SignerEmpireIndex==1,true,p.BribeExact);
                Assert(Panel(x).Contains(old) && !Panel(x).Contains(disabled),"Unbound data changed the original price clause.");
            }
        });
    }

    private static void RunAgreementEvidence283(Action<string,Action> run)
    {
        RunAgreementQuote285(run);
        const string expected="Confirmed SignAgreement with E2. State Peace -> Peace. Economical agreement LuxuryTrade -> AllResourceTrade.";
        run("R283 cleared proposal with no upgrade preview cannot prove a downgrade was a signature",()=>{
            var x=new R283Signing();x.MissingPreview();x.Downgrade();
            Assert(x.Cmd.Parameters["review"].Length==64 && ActionAvailabilityEvaluator.IsHumanActionableDiplomaticOption(
                x.Before,x.Left,x.Left.AvailableActions.Single()),"The original offer was unavailable before the readback.");
            x.Pending();
            Assert(x.Check().Feedback.Contains("Do not resubmit automatically."),"No repeat-order warning.");
            var old=new R283Signing(true);old.Legacy();
            Assert(old.Check()==(OrderOutcomeKind.Applied,expected),"Lost a legacy adjacent upgrade without a next-level preview.");
            old.Downgrade();old.Pending();
        });
        run("R283 signed level matches the preview and all four current terms for both proposal directions",()=>{
            foreach(bool counter in new[]{false,true}){
                var x=new R283Signing(counter);
                Assert(x.Check()==(OrderOutcomeKind.Applied,expected),"Lost a real one-level change or altered its wording.");
                Assert(x.Ticket.OutcomeKind==OrderOutcomeKind.PendingOrUnverified,"A pure comparison rewrote the ticket.");
            }
            var stale=new R283Signing(true);
            stale.Left.PendingAgreementProposition.InitiatorEmpireIndex=stale.Left.Conflict.Agreement.InitiatorEmpireIndex=2;
            stale.Bind();stale.Pending();
            var refused=new R283Signing();refused.Ticket.Succeeded=false;refused.Ticket.OrderResponse="Invalid";
            Assert(refused.Check().Outcome==OrderOutcomeKind.Failed,"An engine refusal changed disposition.");
        });
        run("R283 no stale or contradictory agreement evidence and no authority from visibility loss",()=>{
            foreach(var change in new Action<R283Signing>[]{
                x=>x.MissingPreview(),x=>x.Downgrade(),x=>x.Left.NextLevels.Economical="ForbidNewTrade",
                x=>{x.Downgrade();x.Left.NextLevels.Economical="ForbidNewTrade";x.Left.AvailableActions[0].DestinationAgreements=x.Right.ActiveAgreements;},
                x=>x.Left.MaximumLevels.Economical="LuxuryTrade",x=>x.Left.AvailableActions[0].DestinationAgreements=x.Left.ActiveAgreements,
                x=>x.Left.AvailableActions[0].DestinationState="Alliance",x=>x.Left.AvailableActions[0].IsAvailable=false,
                x=>x.Right.ActiveAgreements=x.Left.ActiveAgreements,
                x=>{x.Right.CurrentLevels.Military="NonAggression";x.Right.ActiveAgreements=x.Right.ActiveAgreements.Replace("Skirmish","NonAggression");},
                x=>x.Right.PendingAgreementProposition=x.Left.PendingAgreementProposition,
                x=>x.Right.Conflict.Agreement=x.Left.Conflict.Agreement,x=>x.Left.Conflict.Agreement.BribeExact++,
                x=>x.Left.PendingAgreementProposition.SignerEmpireIndex=2,x=>x.Left.PendingAgreementProposition.TurnRefused=5,
                x=>x.Right.TurnWhenStateBegun++,x=>x.Right.IsAtWar=true,x=>x.Right.Conflict.ViewerEmpireIndex=0,
                x=>{x.Right.IsFullyKnown=false;x.Right.CurrentLevels.Economical="HiddenFixture";},
                x=>x.After.Meta.KnownFameStandings.Clear(),x=>x.After.Diplomacy.MajorRelations.Add(x.Right),
                x=>x.After.UnavailableSections.Add("Diplomacy"),x=>x.After.Meta.EmpireGuid=0,
                x=>x.After.Meta.SeatObservationSequence=x.Before.Meta.SeatObservationSequence,
                x=>x.After.Meta.CapturedAtUtc=x.Before.Meta.CapturedAtUtc,x=>x.After.Meta.SandboxFrame=x.Before.Meta.SandboxFrame,
                x=>x.After.Meta.LoadId="other",x=>x.After.Meta.BridgeVersion="0.6.17",
                x=>x.Cmd.Parameters["review"]="stale",x=>x.Cmd.Parameters["otherEmpireIndex"]="02",
                x=>x.Ticket.ActionId="other",x=>x.Ticket.PostOrderResponseValue=null,x=>x.Ticket.PostOrderResponse="Invalid",
                x=>x.Ticket.EngineFailureFlags=["Refused"],x=>x.Ticket.FailureCode="Failed"}){
                var x=new R283Signing();change(x);x.Pending();
            }
        });
        run("R283 proposing and refusing white peace remain separate observations from signing",()=>{
            foreach(bool sender in new[]{true,false}){
                int me=sender?1:2,peer=sender?2:1;
                var b=FieldView(me);var z=FieldView(me);
                foreach(var v in new[]{b,z}){
                    var m=v.Meta;m.EmpireIndex=me;m.EmpireGuid=(ulong)(10+me);m.IsAlive=true;m.Turn=66;
                    m.BridgeVersion="0.6.20";m.SandboxFrame=v==b?51:54;m.SeatObservationSequence=v==b?15:16;
                    m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(m.SandboxFrame);
                    m.KnownFameStandings=[new(){EmpireIndex=me,IsSelf=true},new(){EmpireIndex=peer}];
                    v.Diplomacy.MajorRelations=[new(){OtherEmpireIndex=peer,IsFullyKnown=true,OtherIsAlive=true,
                        DiplomaticState="War",IsAtWar=true,Conflict=new(){ViewerEmpireIndex=me,PartnerEmpireIndex=peer,
                            EffectiveState="War",RelationState="War"}}];
                }
                var a=b.Diplomacy.MajorRelations.Single();var c=z.Diplomacy.MajorRelations.Single();
                var open=sender?c:a;
                open.PendingTreatyPropositions=[new(){TreatyType="EndWar",PropositionStatus="Proposed",
                    InitiatorEmpireIndex=1,SignerEmpireIndex=2,TurnProposed=66}];
                open.Conflict.Treaty=new(){Category="EndWar",Status="Proposed",InitiatorEmpireIndex=1,SignerEmpireIndex=2,TurnProposed=66};
                if(!sender)c.Conflict.Treaty=new(){Category="EndWar",Status="Refused",InitiatorEmpireIndex=1,SignerEmpireIndex=2,TurnProposed=66};
                string act=sender?"ProposeEndWarTreaty":"IgnoreTreaty";
                var command=new GameActionCommandDto{ActionId="t",ActionType="diplomatic_action",
                    Parameters=new(){{"action",act},{"otherEmpireIndex",sender?"2":"1"}}};
                if(!sender)command.Parameters["review"]=BilateralOrderRules.Reply(me,a,act);
                var res=new GameActionResultDto{ActionId="t",ActionType="diplomatic_action",OrderType="OrderDiplomaticAction",
                    Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
                var seen=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me,command,res,b,z);
                string phrase=sender?"Confirmed ProposeEndWarTreaty with E2. State War -> War. Your proposal is awaiting their reply.":
                    "Confirmed IgnoreTreaty with E1. State War -> War.";
                Assert(seen==(OrderOutcomeKind.Applied,phrase),"Proposal or refusal was confused with an accepted peace.");
                c.Conflict.Treaty=null!;c.PendingTreatyPropositions.Clear();c.IsAtWar=false;c.DiplomaticState="Peace";
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me,command,res,b,z).Outcome==
                    OrderOutcomeKind.PendingOrUnverified,"A state change alone proved this offer.");
            }
        });
    }
}
