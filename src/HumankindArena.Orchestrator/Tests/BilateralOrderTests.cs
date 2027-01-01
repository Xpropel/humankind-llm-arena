using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunBilateralOrderTests(Action<string,Action> Run)
    {
        RunAgreementEvidence283(Run);
        RunAgreementReplyMenu285(Run);
        RunVisionFeedback314(Run);
        static EmpireCompleteHumanView View(bool later=false)
        {
            var v=FieldView(1);v.Meta.IsAlive=true;
            if (later)v.Meta.SandboxFrame++;
            v.Diplomacy.MajorRelations=[new(){OtherEmpireIndex=2,DiplomaticState="Peace",OtherIsAlive=true,IsAtWar=false,
                ActiveAgreements="Skirmish, LuxuryTrade, NoBorder, ShareCapitalPosition",
                CurrentLevels=new(){Economical="LuxuryTrade",Military="Skirmish"}}];
            return v;
        }
        static GameActionCommandDto Command(string op,string review="")=>new(){ActionType="diplomatic_action",
            Parameters=new(){{"action",op},{"review",review},{"otherEmpireIndex","2"}}};
        static bool Verified(EmpireCompleteHumanView a,EmpireCompleteHumanView z,GameActionCommandDto cmd,bool success=true)=>
            SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,
                new(){OrderResponse=success?"Valid":"Invalid",OrderType="OrderDiplomaticAction",Succeeded=success},a,z)
                .Outcome==OrderOutcomeKind.Applied;
        Run("War requires the selected opponent, starting turn and initiator in the actual embassy",()=>
        {
            var b=View();var a=View(true);var cmd=Command("DeclareFormalWar");
            a.Diplomacy.NumberOfWars++;a.Economy.MoneyStock-=40;
            Assert(!Verified(b,a,cmd),"A ticket, another war or a payment was sufficient.");
            var r=a.Diplomacy.MajorRelations[0];r.IsAtWar=true;r.DiplomaticState="War";r.WarStartingTurn=a.Meta.Turn;
            r.WarInitiatorEmpireIndex=2;
            Assert(!Verified(b,a,cmd),"An opposing declaration was counted.");
            r.WarInitiatorEmpireIndex=1;
            Assert(Verified(b,a,cmd) && !Verified(b,a,cmd,false),"Wrong ticket.");
            r.WarStartingTurn--;
            Assert(!Verified(b,a,cmd),"A previous war was counted.");
            Assert(BilateralOrderRules.Internal("DeclareForcedWar") && BilateralOrderRules.Internal("ForceSignEndWar") &&
                !BilateralOrderRules.Internal("DeclareFormalWar") && !BilateralOrderRules.Internal("AllowToForceOtherToSurrender"),
                "The direct action boundary also removed a player negotiation.");
        });
        Run("An agreement requires the reviewed signer, the current amount and a change in the intended category",()=>
        {
            var b=View();var a=View(true);var r=b.Diplomacy.MajorRelations[0];
            r.PendingAgreementProposition=new(){Category="Economical",TurnProposed=126,Bribe=75,
                Status="Countered",SignerEmpireIndex=1,InitiatorEmpireIndex=1};
            string Key()=>BilateralOrderRules.Reply(1,r,"SignAgreement");
            var cmd=Command("SignAgreement",Key());
            Assert(Key().Length==64,"Could not bind counteroffer.");
            a.Diplomacy.MajorRelations[0].CurrentLevels.Military="Attack";
            Assert(!Verified(b,a,cmd),"Wrong category.");
            a.Diplomacy.MajorRelations[0].CurrentLevels.Economical="AllResourceTrade";
            Assert(Verified(b,a,cmd),"Matching category did not register.");
            r.PendingAgreementProposition.Bribe=90;
            Assert(!Verified(b,a,cmd),"Old offer accepted.");
            r.PendingAgreementProposition.SignerEmpireIndex=2;
            Assert(Key()=="","Recipient is not the required signer.");
        });
        EmpireCompleteHumanView Alliance(bool signed){
            var v=View(signed);var m=v.Meta;
            m.BridgeVersion=ArenaRelease.Current;m.SandboxFrame=signed?336:333;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(m.SandboxFrame);
            m.SeatObservationSequence=m.SandboxFrame;m.IsAlive=true;
            m.KnownFameStandings=[new(){EmpireIndex=1,IsSelf=true},new(){EmpireIndex=2}];
            var r=v.Diplomacy.MajorRelations.Single();
            r.DiplomaticState=signed?"Alliance":"Peace";r.TurnWhenStateBegun=signed?m.Turn:m.Turn-4;
            r.IsFullyKnown=true;r.OtherIsAlive=true;r.IsAtWar=false;r.Conflict=new(){ViewerEmpireIndex=1,PartnerEmpireIndex=2};
            r.CurrentLevels=new(){Military=signed?"JoinBattle":"NonAggression",Cultural=signed?"EnterCity":"OpenBorder",
                Information=signed?"ShareVision":"ShareCapitalPosition",Economical=signed?"CheapTrade":"LuxuryTrade"};
            v.Diplomacy.GrievanceViewerEmpireIndex=1;
            if(!signed){
                r.PendingTreatyPropositions.Add(new(){TreatyType="Alliance",PropositionStatus="Proposed",TurnProposed=m.Turn,
                    InitiatorEmpireIndex=2,SignerEmpireIndex=1,Bribe=26.876f,BribeExact=26.876m});
                r.Conflict.Treaty=new(){Category="Alliance",Status="Proposed",TurnProposed=m.Turn,
                    InitiatorEmpireIndex=2,SignerEmpireIndex=1,Bribe=26.876f,BribeExact=26.876m};
                v.Diplomacy.Grievances.Add(new(){AggrievedEmpireIndex=1,OffenderEmpireIndex=2,Status="Active",Index=0,TurnCreated=m.Turn-3});
            }
            return v;
        }
        (OrderOutcomeKind Kind,string Text) Observe(EmpireCompleteHumanView a,EmpireCompleteHumanView b,int post=1){
            var cmd=Command("SignTreaty",BilateralOrderRules.Reply(1,a.Diplomacy.MajorRelations.Single(),"SignTreaty"));cmd.ActionId="sign";
            var r=new GameActionResultDto{ActionType=cmd.ActionType,ActionId=cmd.ActionId,OrderType="OrderDiplomaticAction",
                Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=(byte)post};
            return SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,r,a,b);
        }
        Run("SR37 alliance panel distinguishes an empty viewer grievance list from historical dismissal",()=>{
            var v=Alliance(true);var rel=v.Diplomacy.MajorRelations.Single();
            rel.Conflict.EffectiveState="Alliance";rel.GrievanceOpportunities=[];
            string? Read()=>HumankindArena.CliHost.EnginePanelInspector.AllianceGrievanceNote(v,rel);
            var detail=Read();
            Assert(detail!=null && detail.Contains("Grievances against E2") && detail.Contains("none listed for you") &&
                detail.Contains("Signing an alliance clears prior grievances") && !detail.Contains("went from"),"absence explained");
            v.Diplomacy.Grievances.Add(new(){Index=1,AggrievedEmpireIndex=1,OffenderEmpireIndex=3,Status="Active",TurnCreated=12});
            Assert(Read()==detail,"unrelated partner");
            v.Diplomacy.Grievances[0].OffenderEmpireIndex=2;
            Assert(Read()==null,"live grievance");
            v.Diplomacy.Grievances[0].Status="Renounced";
            Assert(Read()==null,"do not hide an existing row");
        });
        Run("SR37 alliance panel suppresses the empty hint on uncertain contacts and mismatched metadata",()=>{
            for(int i=0;i<12;i++){
                var v=Alliance(true);var rel=v.Diplomacy.MajorRelations.Single();
                rel.Conflict.EffectiveState="Alliance";rel.GrievanceOpportunities=[];
                switch(i){
                    case 0:v.Diplomacy.GrievanceViewerEmpireIndex=2;break;
                    case 1:rel.Conflict.EffectiveState="Peace";break;
                    case 2:rel.TurnWhenStateBegun++;break;
                    case 3:rel.IsFullyKnown=false;break;
                    case 4:v.Meta.IsAlive=false;break;
                    case 5:v.Meta.KnownFameStandings.Clear();break;
                    case 6:v.Meta.GameId="";break;
                    case 7:rel.DiplomaticState="Peace";break;
                    case 8:rel.IsAtWar=true;break;
                    case 9:rel.Conflict.PartnerEmpireIndex=3;break;
                    case 10:v.Diplomacy.MajorRelations.Add(rel);break;
                    case 11:v.UnavailableSections.Add("Diplomacy");break;
                }
                Assert(HumankindArena.CliHost.EnginePanelInspector.AllianceGrievanceNote(v,rel)==null,"scope "+i);
            }
        });
        Run("SR37 expired territory withdrawal keeps slot, original grievance and region separate from cash",()=>{
            var a=View();var b=View(true);
            a.Meta.Turn=b.Meta.Turn=147;a.Meta.WorldSeed=b.Meta.WorldSeed=null;
            a.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddHours(2);b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc.AddSeconds(1);
            var d=new DemandDto{Index=0,InitiatorEmpireIndex=1,TargetEmpireIndex=2,GrievanceType="OppressingTheFaithful",
                TargetTerritoryIndex=24,Status="Invalid",TargetGainType="Territory",GrievanceCount=1,TurnCreated=144,
                ConversionGain=1600,ConversionGainExact=1600};
            var g=new GrievanceDto{Index=3,AggrievedEmpireIndex=1,OffenderEmpireIndex=2,LinkedDemandIndex=0,
                TargetTerritoryIndex=24,TargetGainType="Territory",GrievanceType=d.GrievanceType,TurnCreated=142,
                IsCurrentlyValid=false,Renounced=false,OverridedByDemand=false,MaxDuration=10,Status="Active"};
            a.Diplomacy.Demands=[d];a.Diplomacy.Grievances=[g];b.Diplomacy.Demands=[];b.Diplomacy.Grievances=[];
            string CheckTerm()=>SimulationOrderToolHandler.RemovedTerritoryTerm(a,b,d);
            Assert(CheckTerm()==" Withdrew the claim to territory 24 (grievance #3, T142). This does not establish a land transfer.",
                "Territory identity: "+CheckTerm());
            g.OffenderEmpireIndex=0;Assert(CheckTerm()=="","Wrong peer");g.OffenderEmpireIndex=2;
            b.Diplomacy.Demands.Add(d);Assert(CheckTerm()=="","Retained term");b.Diplomacy.Demands.Clear();
            g.LinkedDemandIndex=-1;Assert(CheckTerm()=="","Unlinked claim");g.LinkedDemandIndex=0;
            g.TargetTerritoryIndex=25;Assert(CheckTerm()=="","Crossed claim");g.TargetTerritoryIndex=24;
            d.ConversionGainExact=100;Assert(CheckTerm()=="","Quote disagreement");d.ConversionGainExact=1600;
            d.MoneyValueExact=0;Assert(CheckTerm()=="","Mixed money and land");
        });
        Run("SR37 alliance reports newly active terms and removed claims without inferring a transfer",()=>{
            var a=Alliance(false);var b=Alliance(true);
            var result=Observe(a,b);
            Assert(result.Kind==OrderOutcomeKind.Applied && result.Text.Contains("Alliance active") &&
                result.Text.Contains("Information ShareCapitalPosition -> ShareVision") && result.Text.Contains("F333 -> F336") &&
                result.Text.Contains("active grievances against E2 went from 1 to 0") && !result.Text.Contains("26.876"),"terms");
            b.Diplomacy.GrievanceViewerEmpireIndex=3;
            b.Diplomacy.MajorRelations.Single().CurrentLevels.Information="Unknown";
            result=Observe(a,b);
            Assert(result.Kind==OrderOutcomeKind.Applied && !result.Text.Contains("active grievances") &&
                !result.Text.Contains("Information") && result.Text.Contains("Cultural OpenBorder -> EnterCity"),"independent terms");
        });
        Run("SR37 alliance checks signer and counterpart together with order and source evidence",()=>{
            for(int i=0;i<11;i++){
                var a=Alliance(false);var b=Alliance(true);
                var old=a.Diplomacy.MajorRelations.Single();var now=b.Diplomacy.MajorRelations.Single();
                switch(i){
                    case 0:old.Conflict.Treaty.BribeExact++;break;
                    case 1:old.Conflict.Treaty.Category="EndWar";break;
                    case 2:now.TurnWhenStateBegun--;break;
                    case 3:b.Meta.SeatObservationSequence=a.Meta.SeatObservationSequence;break;
                    case 4:b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc;break;
                    case 5:old.IsFullyKnown=false;break;
                    case 6:now.IsAtWar=true;break;
                    case 7:now.Conflict.Treaty=old.Conflict.Treaty;break;
                    case 8:old.Conflict.Treaty.SignerEmpireIndex=2;break;
                    case 9:now.DiplomaticState="Peace";break;
                }
                Assert(Observe(a,b,i==10?0:1).Kind!=OrderOutcomeKind.Applied,"case "+i);
            }
        });
        Run("Alliance proposal and acceptance refer to distinct stage changes",()=>
        {
            var b=View();var a=View(true);var r=a.Diplomacy.MajorRelations[0];
            r.PendingTreatyPropositions.Add(new(){TreatyType="EndWar",PropositionStatus="Proposed",
                InitiatorEmpireIndex=1,SignerEmpireIndex=2,TurnProposed=b.Meta.Turn});
            var cmd=Command("ProposeAllianceTreaty");
            Assert(!Verified(b,a,cmd),"Other type counted.");
            r.PendingTreatyPropositions[0].TreatyType="Alliance";
            Assert(Verified(b,a,cmd),"Verified sent offer missed.");
            r.PendingTreatyPropositions[0].InitiatorEmpireIndex=2;r.PendingTreatyPropositions[0].SignerEmpireIndex=1;
            cmd=Command("SignTreaty",BilateralOrderRules.Reply(1,r,"SignTreaty"));
            var z=View(true);z.Meta.SandboxFrame++;
            Assert(!Verified(a,z,cmd),"Offer disappeared without an alliance.");
            z.Diplomacy.MajorRelations[0].DiplomaticState="Alliance";
            Assert(Verified(a,z,cmd),"Signed alliance was not verified.");
        });
        Run("ProposeEndRebellionTreaty is recorded as EndCrisis in both the receipt and the viewer ledger",()=>
        {
            var before=View();var after=View(true);var r=after.Diplomacy.MajorRelations.Single();
            var cmd=Command("ProposeEndRebellionTreaty");
            var ledger=new IncomingDemandProjector();
            ledger.RecordOutgoingProposal(1,2,cmd.Parameters["action"],before.Meta.Turn,before);
            var row=new PendingTreatyPropositionDto{TreatyType="EndWar",PropositionStatus="Proposed",
                InitiatorEmpireIndex=1,SignerEmpireIndex=2,TurnProposed=before.Meta.Turn};
            r.PendingTreatyPropositions=[row];
            Assert(!Verified(before,after,cmd) && !ledger.FormatViewerOutgoingProposalsSection(1,after).Contains("PENDING"),
                "EndWar incorrectly matched the rebellion proposal.");
            row.TreatyType="EndCrisis";
            Assert(Verified(before,after,cmd) && Verified(before,after,Command("ProposeEndCrisisTreaty")) &&
                ledger.FormatViewerOutgoingProposalsSection(1,after).Contains("PENDING"),
                "An EndCrisis treaty record was lost.");
        });
        Run("Only a fresh reply to this exact outgoing treaty verifies the send",()=>
        {
            var before=View();var after=View(true);var source=before.Diplomacy.MajorRelations.Single();
            var r=after.Diplomacy.MajorRelations.Single();int turn=before.Meta.Turn;
            var cmd=Command("ProposeAllianceTreaty");
            var ledger=new IncomingDemandProjector();
            ledger.RecordOutgoingProposal(1,2,cmd.Parameters["action"],turn,before);
            string Read()=>ledger.FormatViewerOutgoingProposalsSection(1,after);
            source.Conflict=new(){ViewerEmpireIndex=1,PartnerEmpireIndex=2};
            var current=r.Conflict=new(){ViewerEmpireIndex=1,PartnerEmpireIndex=2,TurnWhenLastTreatyProposed=turn};
            var reply=current.Treaty=new(){Category="Alliance",Status="Refused",InitiatorEmpireIndex=1,
                SignerEmpireIndex=2,TurnProposed=turn};
            bool Sent()=>Verified(before,after,cmd);
            Assert(Sent() && Read().Contains("REFUSED"),"The first observation was already a refusal.");
            reply.Status="Insulted";
            Assert(Sent() && Read().Contains("INSULTED"),"An immediate insult was missed.");
            reply.Category="EndWar";Assert(!Sent(),"Another treaty matched.");
            reply.Category="Alliance";reply.SignerEmpireIndex=1;Assert(!Sent(),"Wrong rejecting signer.");
            reply.SignerEmpireIndex=2;reply.InitiatorEmpireIndex=2;Assert(!Sent(),"Another initiator matched.");
            reply.InitiatorEmpireIndex=1;reply.TurnProposed--;Assert(!Sent(),"Stale turn.");
            reply.TurnProposed=turn;source.Conflict.Treaty=reply;
            Assert(!Sent(),"A pre-existing record was recycled.");
            source.Conflict.Treaty=null!;current.TurnWhenLastTreatyProposed--;
            Assert(!Sent(),"An inconsistent native timestamp was overlooked.");
            current.TurnWhenLastTreatyProposed=turn;
            var row=new PendingTreatyPropositionDto{TreatyType="Alliance",PropositionStatus="Countered",
                InitiatorEmpireIndex=1,SignerEmpireIndex=1,TurnProposed=turn};
            r.PendingTreatyPropositions=[row];
            Assert(!Sent(),"A pending and a terminal record disagreed.");
            reply.Status="Countered";reply.SignerEmpireIndex=1;
            Assert(Sent() && Read().Contains("awaiting YOUR response"),"A reversed counteroffer was missed.");
            row.SignerEmpireIndex=reply.SignerEmpireIndex=2;
            Assert(!Sent(),"Counteroffer without signer reversal.");
            row.SignerEmpireIndex=reply.SignerEmpireIndex=1;
            r.PendingTreatyPropositions.Add(row);
            Assert(!Sent(),"Duplicate records proved one send.");
            r.PendingTreatyPropositions.Clear();current.Treaty=null!;
            r.DiplomaticState="Alliance";
            Assert(!Sent() && Read().Contains("UNKNOWN"),"A relation change alone was mistaken for treaty acceptance.");
        });
        Run("Audit19 A counter or refusal can already be the first receipt of the exact outgoing agreement",()=>
        {
            var b=View();var a=View(true);var source=b.Diplomacy.MajorRelations.Single();
            var r=a.Diplomacy.MajorRelations.Single();int turn=b.Meta.Turn;
            var cmd=Command("ProposeEconomicalAgreement");
            source.Conflict=new(){ViewerEmpireIndex=1,PartnerEmpireIndex=2};
            source.AvailableActions=[new(){Action=cmd.Parameters["action"],InfluenceCost=32768,InfluenceCostExact=32768.001m}];
            var history=new IncomingDemandProjector();
            history.RecordOutgoingProposal(1,2,cmd.Parameters["action"],turn,b);
            string Ledger()=>history.FormatViewerOutgoingProposalsSection(1,a);
            bool Sent()=>Verified(b,a,cmd);
            var actual=r.Conflict=new(){ViewerEmpireIndex=1,PartnerEmpireIndex=2};
            DiplomaticPropositionDto Incoming()=>new(){InitiatorEmpireIndex=1,SignerEmpireIndex=1,
                Category="Economical",Status="Countered",TurnProposed=turn,Bribe=32768,BribeExact=32768.001m};
            var row=r.PendingAgreementProposition=Incoming();var native=actual.Agreement=Incoming();
            Assert(Sent() && Ledger().Contains("awaiting YOUR response") && Ledger().Contains("32768.001 Inf"),
                "Immediate counteroffer or unrounded original quote lost.");
            native.BribeExact=32768;Assert(!Sent(),"Two different exact prices matched.");
            native.BribeExact=row.BribeExact;row.SignerEmpireIndex=native.SignerEmpireIndex=2;
            Assert(!Sent(),"An unreversed counteroffer was confirmed.");
            native.Status=row.Status="Proposed";Assert(Sent(),"New proposed agreement missed.");
            a.Meta.Turn=turn+17;Assert(Ledger().Contains("PENDING"),"A still open agreement was silently dropped.");
            a.Meta.Turn=turn;row.Status=native.Status="Refused";Assert(!Sent(),"Refused and pending at once.");
            r.PendingAgreementProposition=null!;Assert(Sent() && Ledger().Contains("REFUSED"),"Refused lost.");
            native.Status="Insulted";Assert(Sent() && Ledger().Contains("INSULTED"),"Insult lost.");
            native.TurnRefused=turn-1;Assert(!Sent(),"Unrelated earlier reply.");
            native.TurnRefused=turn;native.Category="Cultural";Assert(!Sent(),"Another agreement matched.");
            native.Category="Economical";source.Conflict.Agreement=native;Assert(!Sent(),"Existing refusal recycled.");
            source.Conflict.Agreement=actual.Agreement=null!;
            r.CurrentLevels.Economical="AllResourceTrade";Assert(!Sent(),"An unrelated upgrade was counted.");
            a.Meta.Turn++;Assert(Ledger()=="","Unattributed change became a carried-forward result.");
        });
        Run("Audit19 Counter receipts preserve native quotes and a signature follows this agreement's upgrade",()=>
        {
            var b=View();var a=View(true);var source=b.Diplomacy.MajorRelations.Single();
            var r=a.Diplomacy.MajorRelations.Single();int turn=b.Meta.Turn;
            bool Done(string action)=>Verified(b,a,Command(action,BilateralOrderRules.Reply(1,source,action)));
            source.PendingAgreementProposition=new(){InitiatorEmpireIndex=2,SignerEmpireIndex=1,Status="Proposed",
                Category="Economical",TurnProposed=turn,BribeExact=32768.001m};
            var agreement=r.PendingAgreementProposition=new(){InitiatorEmpireIndex=2,SignerEmpireIndex=2,Status="Countered",
                Category="Economical",TurnProposed=turn,BribeExact=32768m};
            Assert(!Done("CounterAgreement"),"Altered agreement price accepted.");
            agreement.BribeExact=32768.001m;Assert(Done("CounterAgreement"),"Exact counter rejected.");
            source.NextLevels=new(){Economical="AllResourceTrade"};r.PendingAgreementProposition=null!;
            r.CurrentLevels.Economical="NoTrade";Assert(!Done("SignAgreement"),"Downgrade counted as a signature.");
            r.CurrentLevels.Economical="AllResourceTrade";Assert(Done("SignAgreement"),"Expected upgrade missed.");
            source.PendingTreatyPropositions=[new(){TreatyType="Alliance",PropositionStatus="Proposed",
                InitiatorEmpireIndex=2,SignerEmpireIndex=1,TurnProposed=turn,BribeExact=0m}];
            var counter=new PendingTreatyPropositionDto{TreatyType="Alliance",PropositionStatus="Countered",
                InitiatorEmpireIndex=2,SignerEmpireIndex=2,TurnProposed=turn,BribeExact=1m};
            r.PendingTreatyPropositions=[counter];Assert(!Done("CounterTreaty"),"Altered treaty price accepted.");
            counter.BribeExact=0;Assert(Done("CounterTreaty"),"Zero quote lost.");
            r.PendingTreatyPropositions.Add(counter);Assert(!Done("CounterTreaty"),"Duplicate counter accepted.");
        });
        Run("Gift receipts need the exact bilateral offer, contents, review and transfer",()=>
        {
            var b=View();var a=View(true);
            GameActionCommandDto Gift(string op)=>new(){ActionType="configure_gift",
                Parameters=new(){{"op",op},{"otherEmpireIndex","2"}}};
            var gift=Gift("propose");gift.Parameters["review"]="gift-draft";
            b.Diplomacy.MajorRelations[0].GiftDraft=new() {Sender=1,Recipient=2,Money=100.125m,Influence=0,Review="gift-draft",Entities=[]};
            a.Economy.MoneyStock-=100.125f;
            Assert(!Verified(b,a,gift),"Spending verified a gift.");
            var row=new GiftPropositionDto{GiftPropositionIndex=0,ProposedAtTurn=b.Meta.Turn,
                InitiatorEmpireIndex=1,OtherEmpireIndex=2,IsInitiator=true,Status="Proposed",MoneyCurrent=100.125f,MoneyExact=100.125m,InfluenceExact=0};
            a.Diplomacy.PendingGifts.Add(row);
            Assert(Verified(b,a,gift),"Exact outgoing payment missed.");
            row.InfluenceCurrent=3;row.InfluenceExact=3;
            Assert(!Verified(b,a,gift),"Unrequested amount.");
            a=View(true);b.Diplomacy.MajorRelations[0].GiftDraft=null;row.OtherEmpireIndex=1;row.InitiatorEmpireIndex=2;row.IsInitiator=false;
            b.Diplomacy.PendingGifts.Add(row);b.Economy.MoneyStock=0;b.Economy.InfluenceStock=0;
            gift=Gift("accept");gift.Parameters["review"]=BilateralOrderRules.Gift(1,2,row);
            a.Economy.MoneyStock=100.125f;a.Economy.InfluenceStock=0;
            Assert(!Verified(b,a,gift),"Incomplete transfer.");
            a.Economy.InfluenceStock=3;
            Assert(Verified(b,a,gift),"Receipt missed.");
            row.GiftPropositionIndex++;
            Assert(!Verified(b,a,gift),"Different offer reused.");
        });
    }
}
