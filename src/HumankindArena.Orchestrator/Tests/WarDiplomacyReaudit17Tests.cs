using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunWarDiplomacyReaudit17Tests(Action<string,Action> Run)
    {
        static EmpireCompleteHumanView World(bool after=false, bool war=false)
        {
            var v=FieldView();
            if (after)v.Meta.SandboxFrame++;
            string state=war?"War":"Peace";
            v.Diplomacy.MajorRelations=[new(){OtherEmpireIndex=2,OtherIsAlive=true,DiplomaticState=state,
                WarScoreStatus=war?"Direct":"None",IsAtWar=war,WarInitiatorEmpireIndex=war?2:-1,
                WarStartingTurn=war?113:-1,Conflict=new(){ViewerEmpireIndex=1,PartnerEmpireIndex=2,
                    EffectiveState=state,RelationState=state,MustAnswerEnforcedDemand=false,HasStalled=false,
                    SurrenderSlotsRead=war?true:null,DemandSourcesRead=true,CrisisStatus="None"}}];
            return v;
        }
        static DemandDto Money(int sender=2)=>new(){Index=0,InitiatorEmpireIndex=sender,TargetEmpireIndex=sender==2?1:2,
            TargetGainType="Money",Status="Valid",GrievanceType="StoleMyPopulation",GrievanceCount=2,
            MoneyValue=1500,MoneyValueExact=1500,TurnCreated=126};
        static MajorDiplomaticRelationDto Pair(EmpireCompleteHumanView v)=>v.Diplomacy.MajorRelations[0];
        static GameActionCommandDto Reply(EmpireCompleteHumanView v,string action)=>new(){
            ActionType="diplomatic_action",Parameters=new(){{"action",action},{"otherEmpireIndex","2"},
            {"review",DemandBundle.IsResponse(action)?DemandBundle.Review(v.Meta,v.Diplomacy.Demands,2,action):
                BilateralOrderRules.Reply(1,Pair(v),action)}}};
        static bool Seen(EmpireCompleteHumanView before,EmpireCompleteHumanView after,GameActionCommandDto request,
            string order="OrderDiplomaticAction",bool timeout=false) =>
            SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,request,
                new(){OrderResponse="Valid",OrderType=order,Succeeded=true,IsTimeout=timeout},before,after)
                .Outcome==OrderOutcomeKind.Applied;

        Run("The game's war counter and known linked participants are independent observations",()=>
        {
            var v=World(war:true);
            var d=v.Diplomacy;
            d.NumberOfWars=1;
            d.MajorRelations.Add(new(){OtherEmpireIndex=0,IsAtWar=true,DiplomaticState="VassalToExternal",
                WarScoreStatus="Linked",MyWarSupport=43,TheirWarSupportKnown=true,TheirWarSupport=52});
            string Read()=>EnginePanelInspector.WarParticipation(v);
            Assert(!Read().Contains("E0"),"An unbound participant became known.");
            v.Meta.KnownFameStandings.Add(new(){EmpireIndex=0});
            string line=Read();
            Assert(line.Contains("NumberOfWars=1") && line.Contains("E2 (direct") && line.Contains("E0 (linked by vassalage") &&
                line.Contains("yours 43 / theirs 52"),line);
            d.MajorRelations[1].IsAtWar=null;
            Assert(!Read().Contains("E0"),"An uncertain state appeared as a known opponent.");
        });
        Run("War diplomacy 17: a linked war only names contacted members and never grants a separate settlement",()=>
        {
            var v=World(war:true);
            var peer=Pair(v);
            var c=peer.Conflict;
            peer.WarScoreStatus="Linked";peer.DiplomaticState=c.RelationState="VassalToExternal";
            c.ExternalSubState="War";c.KnownPartnerLiege=3;
            Assert(DiplomaticViewerRules.HasPrivateDiplomacyRows(v) &&
                EnginePanelInspector.ConflictLine(v,peer,true)=="","An unmet liege was named.");
            v.Meta.KnownFameStandings.Add(new(){EmpireIndex=3});
            Assert(!DiplomaticViewerRules.HasPrivateDiplomacyRows(v) &&
                EnginePanelInspector.ConflictLine(v,peer,false).Contains("liege E3") &&
                new SurrenderSelection{Other=2,Op="propose"}.Check(v)!=null,"Lost a public link or opened a private war.");
            c.KnownPartnerVassals=[0];
            Assert(DiplomaticViewerRules.HasPrivateDiplomacyRows(v),"Unmet vassal crossed viewer boundaries.");
            c.KnownPartnerVassals=[];c.CrisisStatus="InternationalCrisisVoteEnded";
            c.InternationalCrisisWinnerEmpireIndex=3;
            Assert(DiplomaticViewerRules.HasPrivateDiplomacyRows(v),"Contact alone let a third party replace a crisis principal.");
        });

        Run("War diplomacy 17: refusal and stalling require the selected claimant, actual responder and unchanged terms",()=>
        {
            var a=World();var b=World(true);
            a.Diplomacy.Demands=[Money()];b.Diplomacy.Demands=[Money()];
            Pair(a).Conflict.CrisisStatus="OnGoing";
            var action=Reply(a,"RefuseDemands");
            var c=Pair(b).Conflict;
            c.CrisisStatus="DemandRefused";c.LastRefuserEmpireIndex=2;
            Pair(b).AvailableActions=[new(){Action="RefuseDemands",FailureFlags="DemandRefused"}];
            Assert(!Seen(a,b,action),"Their refusal was attributed to us.");
            c.LastRefuserEmpireIndex=1;
            Assert(Seen(a,b,action) && !Seen(a,b,action,timeout:true),"Native refusal or timeout was misidentified.");
            b.Diplomacy.Demands[0].MoneyValueExact=1650;
            Assert(!Seen(a,b,action),"Replacement term credited.");
            c.CrisisStatus="OnGoing";c.LastRefuserEmpireIndex=null;c.HasStalled=true;
            b.Diplomacy.Demands=[Money()];
            Assert(Seen(a,b,Reply(a,"StallForTime")),"Native stall flag lost.");
            c.DemandSourcesRead=false;
            Assert(!Seen(a,b,Reply(a,"StallForTime")),"Broken registry counted as a stall.");
        });

        Run("War diplomacy 17: accepting demands is reviewed against both directions and verified after dismissal",()=>
        {
            var a=World();var b=World(true);
            Pair(a).Conflict.CrisisStatus="OnGoing";
            a.Diplomacy.Demands=[Money()];var prior=Reply(a,"AcceptDemands");
            a.Diplomacy.Demands.Add(Money(1));
            var action=Reply(a,"AcceptDemands");
            Assert(prior.Parameters["review"]!=action.Parameters["review"] && !Seen(a,b,prior),
                "Acceptance ignored a new reverse demand in an independent slot.");
            b.Diplomacy.Demands=[Money(1)];
            Assert(!Seen(a,b,action),"Reciprocal dismissal not verified.");
            b.Diplomacy.Demands.Clear();
            Assert(Seen(a,b,action) && !Seen(a,b,action,"OrderStartCrisisVote"),"Wrong ticket or rejected valid closure.");
            Pair(b).Conflict.DemandSourcesRead=false;
            Assert(!Seen(a,b,action),"Missing demand pool counted as acceptance.");
            a.Diplomacy.Demands[0].MoneyValue=null;a.Diplomacy.Demands[0].MoneyValueExact=null;
            Assert(Reply(a,"AcceptDemands").Parameters["review"]=="" && Reply(a,"RefuseDemands").Parameters["review"]!="",
                "Unpriced acceptance allowed or refusal disabled.");
        });

        Run("War diplomacy 17: expiry, refusal, insult and a signed end-of-crisis treaty have distinct receipts",()=>
        {
            var a=World();var b=World(true);
            Pair(a).PendingTreatyPropositions=[new(){TreatyType="EndCrisis",PropositionStatus="Proposed",TurnProposed=126,
                InitiatorEmpireIndex=2,SignerEmpireIndex=1}];
            Pair(a).Conflict.CrisisStatus=Pair(b).Conflict.CrisisStatus="OnGoing";
            var ignore=Reply(a,"IgnoreTreaty");var insult=Reply(a,"InsultTreaty");var sign=Reply(a,"SignTreaty");
            Assert(!Seen(a,b,ignore) && !Seen(a,b,insult) && !Seen(a,b,sign),"Expiry treated as a decision.");
            var answer=Pair(b).Conflict.Treaty=new(){Category="EndCrisis",TurnProposed=126,Status="Refused",
                InitiatorEmpireIndex=2,SignerEmpireIndex=1};
            Assert(Seen(a,b,ignore) && !Seen(a,b,insult),"Terminal response type lost.");
            answer.Status="Insulted";Assert(Seen(a,b,insult),"Insult missing.");
            answer.TurnProposed=125;Assert(!Seen(a,b,insult),"An older refusal matched.");
            Pair(b).Conflict.Treaty=null!;Pair(b).Conflict.CrisisStatus="None";
            Assert(Seen(a,b,sign),"Signing did not clear the native crisis.");
        });

        Run("War diplomacy 17: a surrender draft cannot inherit submission fields from a reused slot",()=>
        {
            var v=World(war:true);var r=Pair(v);
            r.AvailableActions=[new(){Action="ProposeEndWarTreaty",FailureFlags="WrongSurrenderToOtherState"},
                new(){Action="StartToFillSurrenderProposition",FailureFlags="WrongSurrenderToOtherState"},
                new(){Action="ProposeToSurrender",FailureFlags="None",IsAvailable=true,CanAfford=true},
                new(){Action="AcceptSurrender",FailureFlags="None",IsAvailable=true,CanAfford=true},
                new(){Action="RefuseSurrender",FailureFlags="None",IsAvailable=true,CanAfford=true}];
            var p=new SurrenderPropositionDto{WinnerEmpireIndex=2,LoserEmpireIndex=1,EmpireToFill=1,
                PoolAllocationIndex=0,EditorSlot="CurrentSurrenderToOtherProposition",Status="None",
                ReceivesEdits=true,IncludedTermsComplete=true};
            v.Diplomacy.SurrenderPropositions=[p];
            string Panel()=>EnginePanelInspector.InspectPanel(v,"diplomacy","2");
            bool Enabled(string action)=>new SurrenderSelection{Other=2,Op=action}.Check(v)==null;
            string token=SurrenderSelection.Review(p);
            Assert(p.IsForced is null && p.ProposedAtTurn is null && Enabled("propose") && !Enabled("force") &&
                !Enabled("accept") && !Enabled("refuse"),"An unsent editor took a responder turn.");
            p.IsForced=true;p.ProposedAtTurn=0;
            string text=Panel();
            Assert(text.Contains("private draft") && text.Contains("your surrender editor is already open") &&
                !text.Contains("Forced=True") && !text.Contains("Received from E2") && !text.Contains("Sent to E2") &&
                SurrenderSelection.Review(p)==token && SurrenderSelection.ReplyEmpire(p)==null,
                "A stale force flag or T0 became a submitted proposition.");
            p.EditorSlot=null!;p.ReceivesEdits=null;p.Status="Proposed";p.EmpireToFill=2;
            p.IsForced=null;p.ProposedAtTurn=null;
            Assert(!Enabled("accept") && !Enabled("refuse") && Panel().Contains("reply direction unknown") &&
                MandatoryDecisionService.EvaluateSameTurnWakeUpItems(v).All(x=>x.Category is not ("ForcedSurrender" or "SurrenderProposal")),
                "Unknown forced status selected the receiving player.");
            p.IsForced=true;p.ProposedAtTurn=0;
            Assert(Enabled("accept") && Enabled("refuse") && Panel().Contains("Received from E2 at T0"),
                "Actual submitted T0 or responder lost.");
            p.IsForced=false;
            Assert(!Enabled("accept") && !Enabled("refuse") && Panel().Contains("Sent to E2 at T0"),
                "A submitted outbound offer acquired a response.");
            var source=V065Code("src/HumankindLLMBridge/Extractors/LiveSurrender.cs").Replace(" ","");
            Assert(source.Contains("ProposedAtTurn=editing?(int?)null:sp.ProposedAtTurn") &&
                source.Contains("IsForced=editing?(bool?)null:sp.IsSurrenderForced"),
                "The bridge forwarded uninitialized submission fields.");
        });

        Run("War diplomacy 17: voluntary editing is advisory, forced drafting and incoming answers stay with their player",()=>
        {
            var v=World(war:true);
            var p=new SurrenderPropositionDto{WinnerEmpireIndex=2,LoserEmpireIndex=1,EmpireToFill=1,
                PoolAllocationIndex=0,EditorSlot="CurrentSurrenderToOtherProposition",Status="None",
                ReceivesEdits=true,IncludedTermsComplete=true};
            v.Diplomacy.SurrenderPropositions=[p];
            bool CanFinish()=>MandatoryDecisionService.EvaluateEndTurnGate(v,1,"").AllowedToEndTurn;
            bool Wake(string type)=>MandatoryDecisionService.EvaluateSameTurnWakeUpItems(v).Any(x=>x.Category==type);
            string hash=SurrenderSelection.Review(p);
            Assert(CanFinish() && !Wake("SurrenderDraft") && !MandatoryDecisionService.HasUnresolvedHardEngineLocks(v) &&
                MandatoryDecisionService.EvaluateAll(v).Any(x=>x.Category=="SurrenderDraft" && x.IsAdvisoryOnly) &&
                hash==SurrenderSelection.Review(p),"A private voluntary editor acted as a forced decision.");
            v.Meta.MandatoryTurnBlockers.Add(new(){Category="SurrenderTerms",ReferenceId="2"});
            Assert(!MandatoryDecisionService.HasUnresolvedHardEngineLocks(v),"Old duplicate marker locked a confirmed voluntary draft.");
            p.EditorSlot="ForcedOtherToSurrenderProposition";p.WinnerEmpireIndex=1;p.LoserEmpireIndex=2;
            Assert(!CanFinish() && Wake("SurrenderDraft") && MandatoryDecisionService.HasUnresolvedHardEngineLocks(v),
                "The human forced editor was treated as optional.");
            v.Meta.MandatoryTurnBlockers.Clear();
            p.EditorSlot=null!;p.Status="Proposed";p.ReceivesEdits=null;p.IsForced=true;p.ProposedAtTurn=v.Meta.Turn;
            Assert(CanFinish() && !Wake("ForcedSurrender"),"The sender was asked to answer its own demand.");
            p.IsForced=false;p.EmpireToFill=2;
            Assert(!CanFinish() && Wake("SurrenderProposal"),"Voluntary terms received by the winner were not required.");
            p.IsForced=true;p.WinnerEmpireIndex=2;p.LoserEmpireIndex=1;
            Assert(!CanFinish() && Wake("ForcedSurrender"),"Forced terms received by the losing player were not required.");
            string source=V065Source("src/HumankindLLMBridge/Orders/OrderExecutorCore.cs");
            int end=source.IndexOf("case \"end_turn\":",StringComparison.Ordinal);
            int next=source.IndexOf("return res;",end,StringComparison.Ordinal);
            string ready=source[end..next];
            Assert(ready.Contains("new OrderEmpireReady()") && ready.Split("PostAndWaitOrder(").Length==2 &&
                !ready.Contains("Surrender") && !ready.Contains("DiplomaticAction"),
                "End turn must not change, cancel or submit surrender terms.");
        });

        Run("War diplomacy 17: negotiation locks refer to the selected action and never identify a hidden editor",()=>
        {
            var v=World(war:true);var r=Pair(v);
            string Line()=>EnginePanelInspector.ConflictLine(v,r,true);
            r.AvailableActions=[new(){Action="ProposeEndWarTreaty",FailureFlags="WrongForceOtherToSurrenderState"},
                new(){Action="ProposeToSurrender",FailureFlags="WrongForceOtherToSurrenderState, WrongSurrenderToOtherState"}];
            string line=Line();
            string peace=EnginePanelInspector.NegotiationReason(v,r,"ProposeEndWarTreaty");
            Assert(peace.Contains("WrongForceOtherToSurrenderState") && !peace.Contains("WrongSurrenderToOtherState") &&
                !peace.Contains("ProposeToSurrender"),"Another action's disabled reason bled into a peace attempt.");
            Assert(line.Contains("ProposeToSurrender needs your open surrender editor") && line.Contains("no initiator or deadline") &&
                !line.Contains("already open") && !line.Contains("sender E2") && !line.Contains("EmpireToFill"),
                "Failure flags identified the opponent's editor or reversed the submit prerequisite.");
            r.Conflict.RelationState=r.DiplomaticState="VassalToExternal";
            r.Conflict.KnownPartnerLiege=3;
            r.AvailableActions=[new(){Action="ProposeEndWarTreaty",FailureFlags="WrongDiplomaticAction"}];
            Assert(Line()=="","An unmet liege appeared in linked war information.");
            v.Meta.KnownFameStandings.Add(new(){EmpireIndex=3});
            Assert(Line().Contains("cannot negotiate a separate peace") && Line().Contains("liege E3"),
                "Linked-war action failure lost its viewer-visible explanation.");
            r.Conflict.ViewerEmpireIndex=2;
            Assert(Line()=="","A second viewer's situation was reused.");
        });

        Run("War diplomacy 17: reparations preserve zero and fractional amounts, never sign an unpriced transfer",()=>
        {
            var v=World(war:true);
            var p=new SurrenderPropositionDto{WinnerEmpireIndex=2,LoserEmpireIndex=1,EmpireToFill=2,Status="Proposed",
                IncludedTermsComplete=true,MoneyRetributionIncluded=true,MoneyRetributionGainPerExact=0m};
            Assert(!SurrenderSelection.Confirmed(v,p) && SurrenderLedger.Read(p).KnownDebit==null,
                "Missing count became a zero settlement.");
            p.MoneyRetributionCount=2;
            Assert(SurrenderSelection.Confirmed(v,p) && SurrenderLedger.Read(p).KnownDebit==0,"A true zero was lost.");
            p.MoneyRetributionGainPerExact=0.00390625m;
            Assert(SurrenderLedger.Read(p).KnownDebit==0.0078125m && SurrenderBalance.Explain(p,1).Contains("0.0078125"),
                "A fractional payment was rounded.");
            p.MoneyRetributionGainPerExact=decimal.MaxValue;
            Assert(!SurrenderSelection.Confirmed(v,p),"An overflowing total was approved.");
        });

        Run("A surrender demand uses the selected pool ID in the final native row order",()=>
        {
            int? Slot(int? selected,params int[] rows)=>SurrenderBinding.DemandPosition(rows,selected,x=>x);
            Assert(Slot(7,-1,4,7)==2 && Slot(7,7,-1,4)==0 && Slot(0,4,0)==1 &&
                Slot(7,7,4,7)==null && Slot(-1,-1,0)==null && Slot(null,0)==null && Slot(7,0,4)==null,
                "The request guessed an array slot or used a stale position.");
        });
        Run("Prepared individual grievances and withdrawals are limited to a held, reviewed embassy",()=>
        {
            var v=World();
            v.Meta.BridgeVersion="0.6.19";v.Meta.Turn=356;v.Meta.IsAlive=true;
            var d=Money(1);d.Status="Invalid";
            v.Diplomacy.Demands=[d];
            var one=new PreparationOrder{Tool="grievance",Seat=1,Args=new()
                {["action"]="demand",["empireId"]="2",["grievanceId"]="8"}};
            var undo=new PreparationOrder{Tool="diplomacy",Seat=1,Args=new()
                {["action"]="WithdrawDemands",["empireId"]="2"}};
            Assert(one.IsValid(4,356) && !one.IsValid(4) && !undo.IsValid(4,356),"Missing review or unlocked step accepted.");
            one.Args["grievanceId"]="+8";
            Assert(!one.IsValid(4,356),"Ambiguous identity accepted.");
            undo.ExpectedWithdrawalIds=[0,0];
            Assert(!undo.IsValid(4,356),"Repeated withdrawal ID accepted.");
            undo.ExpectedWithdrawalIds=[0];
            Assert(undo.IsValid(4,356) && !undo.IsValid(4) && undo.ReviewWithdrawal(v,4),"Slot zero cannot be withdrawn.");
            var other=Money(1);other.Index=2;
            v.Diplomacy.Demands.Add(other);
            Assert(!undo.ReviewWithdrawal(v,4),"Unexpected second claim accepted.");
            undo.ExpectedWithdrawalIds=[2,0];
            Assert(undo.ReviewWithdrawal(v,4),"Exact full set rejected.");
            Pair(v).Conflict!.DemandSourcesRead=false;
            Assert(!undo.ReviewWithdrawal(v,4),"Unverified embassy approved.");
            undo.Args["empireId"]="1";
            Assert(!undo.IsValid(4,356),"Self withdrawal accepted.");
        });
        Run("T356 invalid outbound demand withdrawal requires the actual receipt and a full crisis read",()=>
        {
            var v=World();
            var after=World(after:true);
            foreach(var view in new[]{v,after})
            {
                view.Meta.GameId="test-game";view.Meta.LoadId="test-load";view.Meta.BridgeVersion="0.6.19";
                view.Meta.Turn=356;
            }
            var d=Money(1);d.Status="Invalid";d.TurnCreated=356;
            v.Diplomacy.Demands=[d];
            Pair(v).Conflict!.CrisisStatus="OnGoing";
            var cmd=Reply(v,"WithdrawDemands");cmd.ActionId="withdraw-one";
            var res=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                OrderType="OrderDiplomaticAction",OrderResponse="Valid",PostOrderResponse="Valid"};
            bool Applied()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,res,v,after)
                .Outcome==OrderOutcomeKind.Applied;
            Assert(!string.IsNullOrWhiteSpace(cmd.Parameters["review"]) && Applied() &&
                !EnginePanelInspector.IsLiveDemandTerm(d),"A removed invalid outgoing slot was ignored or made payable.");
            after.Diplomacy.Demands=[d];
            Assert(!Applied(),"An unchanged or reused slot was counted as withdrawn.");
            after.Diplomacy.Demands.Clear();
            res.IsTimeout=true;
            Assert(!Applied(),"A timeout cannot certify disappearance.");
            res.IsTimeout=false;res.PostOrderResponse=null;
            Assert(!Applied(),"A missing native receipt was counted.");
            res.PostOrderResponse="Valid";res.ActionId="another";
            Assert(!Applied(),"Unrelated receipt was used.");
            res.ActionId=cmd.ActionId;Pair(after).Conflict!.DemandSourcesRead=false;
            Assert(!Applied(),"Unreadable claims counted as empty.");
            Pair(after).Conflict!.DemandSourcesRead=true;Pair(after).Conflict!.CrisisStatus="OnGoing";
            Assert(!Applied(),"Unexpected ongoing crisis accepted.");
            Pair(after).Conflict!.CrisisStatus="None";d.Index++;
            Assert(!Applied(),"Stale review accepted.");
            d.Status="Unrecognized";cmd=Reply(v,"WithdrawDemands");cmd.ActionId=res.ActionId;
            Assert(!Applied(),"Unknown status counted as Invalid.");
        });
        Run("Demand switches follow the current native editor and expire with the review",()=>
        {
            var v=World(war:true);
            var p=new SurrenderPropositionDto{WinnerEmpireIndex=2,LoserEmpireIndex=1,EmpireToFill=1,
                PoolAllocationIndex=1,EditorSlot="CurrentSurrenderToOtherProposition",ReceivesEdits=true,Status="None",
                WinnerWarScoreExact=25m,OverallDemandCostExact=25m,MustIncludeDemands=true,
                DemandTerms=[new(){DemandIndex=4,GrievanceType="fixture",Included=true,CurrentValidity=true}]};
            v.Diplomacy.SurrenderPropositions=[p];
            var choice=new SurrenderSelection{Other=2,Op="propose"};
            choice.Demands.Add(4,false);
            string old=SurrenderSelection.Review(p);
            Assert(choice.Check(v)?.Contains("MustIncludeDemands")==true,
                "A compulsory demand could be removed at equality.");
            p.MustIncludeDemands=null;
            Assert(choice.Check(v)!=null && old!=SurrenderSelection.Review(p),"Unknown became editable.");
            p.MustIncludeDemands=false;
            Assert(old!=SurrenderSelection.Review(p) && choice.Check(v)==null,
                "The explicit game switch was replaced by arithmetic on copied score fields.");
        });

        Run("War diplomacy 17: draft cancellation requires a fresh readable slot in the same war",()=>
        {
            var a=World(war:true);var b=World(true,true);
            var p=new SurrenderPropositionDto{WinnerEmpireIndex=2,LoserEmpireIndex=1,EmpireToFill=1,
                PoolAllocationIndex=0,EditorSlot="CurrentSurrenderToOtherProposition",ReceivesEdits=true,Status="None",
                IncludedTermsComplete=true};
            a.Diplomacy.SurrenderPropositions=[p];
            Pair(a).AvailableActions=[new(){Action="CancelSurrenderProposition",IsAvailable=true,CanAfford=true}];
            var command=new GameActionCommandDto{ActionType="configure_surrender_terms",Parameters=new(){
                {"op","cancel"},{"otherEmpireIndex","2"},{"review",SurrenderSelection.Review(p)}}};
            Assert(Seen(a,b,command) && !Seen(a,b,command,"OrderChangeSurrenderMoneyState"),"Matching cancellation or ticket ignored.");
            Pair(b).Conflict.SurrenderSlotsRead=false;
            Assert(!Seen(a,b,command),"Failed negotiation read confirmed a cancellation.");
            Pair(b).Conflict.SurrenderSlotsRead=true;Pair(b).WarStartingTurn++;
            Assert(!Seen(a,b,command),"A new war with the same opponent confirmed an old cancellation.");
        });

        Run("War diplomacy 17: current embassy, demand draft and Congress bindings use the synchronized seat",()=>
        {
            string Code(string name)=>V065Code("src/HumankindLLMBridge/"+name+".cs");
            Assert(Code("Orders/BilateralOrders").Contains("SocietyCurrent(me,turn,") &&
                (Code("Orders/CongressOrders").Contains("SocietyCurrent(seat,turn,") ||
                 Code("Orders/CongressOrders").Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(")) &&
                Code("Orders/SurrenderOrders").Contains("SocietyCurrent(me,turn,") &&
                !Code("Extractors/CongressFacts").Contains(".TargetedInitialSwayStock") &&
                !Code("Extractors/DiplomacyRelationFacts").Contains(".ReparationCost"),
                "Unprotected actor snapshot or private price basis.");
        });

        Run("War diplomacy 17: crisis votes bind the seat, principals, original interval and own sway",()=>
        {
            var v=World();var votes=v.Diplomacy.InternationalCongress=CongressExample();
            var p=new Dictionary<string,string>{{"action","SideWithCrisisTargeted"},{"crisisVoteIndex","0"}};
            string Key()=>VoteBinding.Select(v.Meta,votes,"vote_congress",p,out var review)!=null?review:"";
            string key=Key();
            votes.ActiveCrisisVotes[0].TurnEnd++;
            Assert(key!="" && Key()!=key,"Reused or extended vote was not distinguished.");
            string revised=Key();
            votes.ActiveCivicVote.MyChoiceIndex=2;
            Assert(Key()==revised,"A simultaneous civic ballot changed a separate crisis review.");
            var row=votes.ActiveCrisisVotes[0];
            row.MySidedEmpireIndex=1;row.MySwayContributionExact=0.125m;
            Assert(CongressRules.Scoped(v.Meta,votes) && EnginePanelInspector.InspectPanel(v,"diplomacy",null).Contains("MySway=0.125"),
                "Personal contribution was not forwarded.");
            votes.ActiveCrisisVotes.Add(row);votes.ActiveCrisisVotesCount++;
            Assert(Key()=="" && !CongressRules.Scoped(v.Meta,votes),"Ambiguous ballot accepted.");
        });
    }
}
