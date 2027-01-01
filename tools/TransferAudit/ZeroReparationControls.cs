using System.Globalization;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void ZeroReparationControls(Action<bool,string> check)
    {
        const int winner=1,loser=3,turn=16,war=14,first=80,last=84,stepCost=3,unitGain=7;
        const string count="MoneyRetributionCount";
        static J Document(int viewer,bool sent,bool chosen,int fee,int score,int coins)
        {
            object Option(int id,bool included,int price)=>new{TerritoryIndex=id,Included=included,WarCost=price,
                WarCostExact=price,FailureFlags="None",Connectivity="NearBorder",TargetedByDemandCount=0};
            var options=new List<object>{Option(6,chosen,fee)};
            if(!sent)options.Add(Option(9,false,4));
            int land=chosen?fee:0;
            return PJ(new{WinnerEmpireIndex=winner,LoserEmpireIndex=loser,EmpireToFill=winner,
                PoolAllocationIndex=(int?)null,OfferReference=new string(viewer==winner?'A':'B',64),
                Status=sent?"Proposed":"None",ProposedAtTurn=sent?turn:(int?)null,IsForced=sent?true:(bool?)null,
                EditorSlot=sent?null:"ForcedOtherToSurrenderProposition",ReceivesEdits=sent?(bool?)null:true,
                MustIncludeDemands=sent?(bool?)null:true,IncludedTermsComplete=true,
                MoneyRetributionIncluded=true,MoneyRetributionCount=coins,
                MoneyRetributionGainPer=unitGain,MoneyRetributionGainPerExact=unitGain,
                MoneyRetributionWarCostPer=stepCost,MoneyRetributionWarCostPerExact=stepCost,
                WinnerWarScore=score,WinnerWarScoreExact=score,SubmissionIncluded=false,
                SubmissionWarCost=5,SubmissionWarCostExact=5,SubmissionFailureFlags="None",
                OverallDemandCost=0,OverallDemandCostExact=0,IncludedDemandCost=0,IncludedDemandCostExact=0,
                IncludedTerritoriesCost=land,IncludedTerritoriesCostExact=land,
                TotalIncludedWarCostExact=(decimal?)null,RemainingWarScoreExact=(decimal?)null,
                IncludedTerritoryIndices=chosen?new[]{6}:Array.Empty<int>(),TerritoryTerms=options,DemandTerms=Array.Empty<int>()});
        }

        static ActionWitness Witness(WinStep step,int fee=10,int score=12)
        {
            bool accept=step==WinStep.Accept;
            int owner=accept?loser:winner,peer=accept?winner:loser;
            J Page(bool after)
            {
                bool peace=after && accept;
                bool selected=step is WinStep.Send or WinStep.Accept || after && step==WinStep.Add;
                bool sent=accept || after && step==WinStep.Send;
                int coins=(score-(selected?fee:0))/stepCost;
                int money=peace?40-coins*unitGain:40;
                var rows=peace || !after && step==WinStep.Open ? Array.Empty<J>() :
                    new[]{Document(owner,sent,selected,fee,score,coins)};
                var actions=(peace || sent && !accept?Array.Empty<string>():accept?new[]{"AcceptSurrender"}:
                    rows.Length==0?new[]{"AllowToForceOtherToSurrender"}:new[]{"CancelSurrenderProposition","DeclareSurrender"})
                    .Select(name=>new{Action=name,IsAvailable=true,CanAfford=true,FailureFlags="None",InfluenceCostExact=0});
                string state=peace?"Peace":"War";
                var link=new{OtherEmpireIndex=peer,OtherIsAlive=true,IsFullyKnown=true,DiplomaticState=state,
                    IsAtWar=!peace,TurnWhenStateBegun=peace?turn:war,WarStartingTurn=peace?-1:war,
                    WarInitiatorEmpireIndex=peace?-1:winner,AvailableActions=actions,
                    Conflict=new{ViewerEmpireIndex=owner,PartnerEmpireIndex=peer,RelationState=state,
                        EffectiveState=state,DemandSourcesRead=true,SurrenderSlotsRead=peace?(bool?)null:true}};
                return PJ(new{Meta=new{Turn=turn,EmpireIndex=owner,EmpireGuid=75+owner,GameId="sample",LoadId="session",
                    SandboxFrame=after?last:first,SeatObservationSequence=after?31:27,
                    CapturedAtUtc=after?"2026-05-01T08:03:05Z":"2026-05-01T08:03:02Z",
                    IsAlive=true,WorldWidth=12,WorldHeight=8,WorldWrap=false,BridgeVersion="0.6.20",
                    NumberOfMajorEmpires=4,KnownFameStandings=new[]{new{EmpireIndex=owner},new{EmpireIndex=peer}}},
                    Diplomacy=new{SurrenderPropositions=rows,MajorRelations=new[]{link}},
                    Map=new{ExploredTerritories=new[]{new{TerritoryIndex=6},new{TerritoryIndex=9}}},
                    Economy=new{MoneyStock=money,MoneyStockExact=money,MoneyStockRaw=money*1000,FixedPointScale=1000},
                    UnavailableSections=Array.Empty<string>()});
            }
            var before=Page(false);
            var old=before.P("Diplomacy").List("SurrenderPropositions").FirstOrDefault();
            string review=accept?WinSealedReview(old):step==WinStep.Open?"":CanceledDraftReview(old);
            const string kind="configure_surrender_terms";
            string native=step==WinStep.Add?"OrderChangeSurrenderTerritoryState":"OrderDiplomaticAction";
            string other=peer.ToString(CultureInfo.InvariantCulture);
            var args=step switch{
                WinStep.Open=>PJ(new{op="force",empireId=peer,submit=false}),
                WinStep.Add=>PJ(new{op="force",empireId=peer,submit=false,territories="6"}),
                WinStep.Send=>PJ(new{op="force",empireId=peer,submit=true}),
                _=>PJ(new{op="accept",empireId=peer})};
            var parameters=step switch{
                WinStep.Open=>PJ(new{op="force",otherEmpireIndex=other,submit="false"}),
                WinStep.Add=>PJ(new{op="force",otherEmpireIndex=other,submit="false",territoryIndices="6",review}),
                WinStep.Send=>PJ(new{op="force",otherEmpireIndex=other,submit="true",review}),
                _=>PJ(new{op="accept",otherEmpireIndex=other,review})};
            return new ActionWitness(turn,owner,1,8,last,kind,native,parameters,args,before,Page(true),"",null){
                Primary=PJ(new{ActionId="selection",ActionType=kind,OrderType=native,Succeeded=true,IsTimeout=false,
                    OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
                    EngineFailureFlags=Array.Empty<string>(),FailureCode="",OutcomeKind=1})};
        }

        static SimulationWitness Sample(J page)
        {
            var m=page.P("Meta");
            int frame=m.I("SandboxFrame");
            DateTimeOffset at=Stamp(m,"CapturedAtUtc")!.Value;
            object Seat(int viewer,int other,int raw)=>new{Seat=viewer,IsAlive=true,Simulation=new{
                Seat=viewer,Frame=frame+1,BilateralReadback=1,EconomicReadback=1,Balances=new{Money=raw},
                Partners=new[]{new{Viewer=viewer,Peer=other,Updated=frame,Since=war,State="War",
                    War=new{Turn=war,Initiator=winner}}}}};
            var snapshot=PJ(new{Version=1,DetailSchema=3,One=1000,Game=m.S("GameId"),Load=m.S("LoadId"),Frame=frame,
                Turn=turn,Tiles=96,Revision=0,BeganUtc=at.AddSeconds(-1),Utc=at.AddMilliseconds(-200),
                Token="synthetic",Process=4,BilateralReadback=1,EconomicReadback=1,
                Seats=new[]{Seat(winner,loser,40000),Seat(loser,winner,15000)}});
            var actual=snapshot.List("Seats").First().P("Simulation");
            return new(turn,winner,frame,12,8,1000,actual,Digest(actual.GetRawText()),snapshot);
        }

        var edit=Witness(WinStep.Add);
        var send=Witness(WinStep.Send);
        void Verify(bool ok,string label)=>check(ok,"reparations."+label);
        foreach(var step in new[]{WinStep.Open,WinStep.Add,WinStep.Send,WinStep.Accept})
        {
            var positive=ReadWinTerms(Witness(step,7));
            Verify(positive!=null && positive.Step==step && positive.Terms.Coins==(step==WinStep.Open?4:1),
                "positive-"+step);
        }
        foreach(var (w,step) in new[]{(edit,WinStep.Add),(send,WinStep.Send)})
        {
            var proof=ReadWinTerms(w);
            Verify(proof!=null && proof.Step==step && proof.Terms.Coins==0 && proof.Terms.Quote==0 &&
                proof.Terms.Estimate==10 && proof.Terms.Chosen is [{Id:6}] && proof.Start==proof.End,"land-only-"+step);
            Check[] facts=[new("GameEffect",turn,winner,w.Round,last,WinStepKey(step),"Match","verified","verified")];
            var target=WinTarget(w,Sample(w.Before),Sample(w.After),facts);
            Verify(target.State=="ContextOnly" && target.Evidence==(step==WinStep.Send?
                "WarPairWithoutSubmissionReadback":"WarPairWithoutSurrenderEditor"),"no-independent-credit-"+step);
            Verify(ReadWinTerms(w with{Parameters=PE(w.Parameters,n=>n["review"]="stale")})==null,"review-"+step);
            Verify(ReadWinTerms(w with{Primary=PE(w.Primary,n=>n["IsTimeout"]=true)})==null,"timeout-"+step);
            Verify(ReadWinTerms(w with{Primary=PE(w.Primary,n=>n["PostOrderResponseValue"]=2)})==null,"ticket-"+step);
        }
        Verify(ReadWinTerms(Witness(WinStep.Add,12)) is {Terms:{Coins:0,Estimate:12}},"no-slack");
        Verify(ReadWinTerms(Witness(WinStep.Open,1,2))==null,"no-free-opening");
        Verify(ReadWinTerms(Witness(WinStep.Accept))==null,"unchanged-balance-is-not-a-debit");

        static J Terms(J page,Action<JsonNode> change)=>PE(page,n=>change(n["Diplomacy"]!["SurrenderPropositions"]![0]!));
        static ActionWitness ChangePost(ActionWitness w,Action<JsonNode> change)=>w with{After=Terms(w.After,change)};
        void Deny(ActionWitness w,string label)=>Verify(ReadWinTerms(w)==null,label);
        Deny(ChangePost(edit,n=>n.AsObject().Remove(count)),"absent");
        Deny(ChangePost(edit,n=>n[count]=null),"null");
        Deny(ChangePost(edit,n=>n[count]="0"),"string");
        Deny(ChangePost(edit,n=>n[count]=false),"boolean");
        Deny(ChangePost(edit,n=>n[count]=-1),"negative");
        Deny(ChangePost(edit,n=>n["moneyRetributionCount"]=1),"case-alias");
        foreach(string token in new[]{"-0","0.0","0e0","0,\"MoneyRetributionCount\":0"})
        {
            var altered=Parse(edit.After.GetRawText().Replace("\"MoneyRetributionCount\":0",
                "\"MoneyRetributionCount\":"+token,StringComparison.Ordinal));
            Deny(edit with{After=altered},"raw-"+token);
        }
        Deny(ChangePost(edit,n=>n["IncludedTermsComplete"]=false),"partial");
        Deny(ChangePost(edit,n=>n["MoneyRetributionIncluded"]=false),"not-included");
        Deny(ChangePost(edit,n=>n["MoneyRetributionGainPerExact"]=null),"unit-gain-unknown");
        Deny(ChangePost(edit,n=>n["MoneyRetributionWarCostPerExact"]=null),"unit-cost-unknown");
        Deny(ChangePost(edit,n=>n["MoneyRetributionWarCostPer"]=2),"unit-cost-conflict");
        Deny(ChangePost(edit,n=>n["MoneyRetributionGainPer"]=8),"unit-gain-conflict");
        Deny(ChangePost(edit,n=>{n["MoneyRetributionGainPer"]=0;n["MoneyRetributionGainPerExact"]=0;}),"zero-unit");
        Deny(ChangePost(edit,n=>n["SubmissionIncluded"]=true),"other-term");
        Deny(ChangePost(edit,n=>n["DemandTerms"]=new JsonArray(1)),"unexpected-demand");
        Deny(ChangePost(edit,n=>n["OfferReference"]=new string('C',64)),"other-offer");
        Deny(ChangePost(edit,n=>n["ReceivesEdits"]=false),"other-editor");
        Deny(ChangePost(edit,n=>n["TerritoryTerms"]![0]!["WarCost"]=8),"cost-mismatch");
        Deny(ChangePost(edit,n=>n["IncludedTerritoryIndices"]=new JsonArray(9)),"other-land");
        Deny(ChangePost(edit,n=>n["TerritoryTerms"]![1]!["FailureFlags"]="Unknown"),"other-change");
        Deny(ChangePost(Witness(WinStep.Add,9),n=>n[count]=0),"enough-slack-for-one");
        Deny(Witness(WinStep.Add,13),"negative-slack");
        Deny(ChangePost(send,n=>n[count]=1),"changed-count");
        Deny(ChangePost(send,n=>n["IsForced"]=false),"wrong-sender");
        Deny(send with{Before=Terms(send.Before,n=>n[count]=null)},"missing-reviewed-zero");
        Deny(send with{After=PE(send.After,n=>n["Meta"]!["EmpireGuid"]=19)},"empire-changed");
        Deny(send with{After=PE(send.After,n=>n["Meta"]!["LoadId"]="second")},"load-changed");
        Deny(edit with{After=PE(edit.After,n=>n["Meta"]!["SeatObservationSequence"]=27)},"stale-observation");
        Deny(edit with{After=PE(edit.After,n=>n["Diplomacy"]!["MajorRelations"]![0]!["Conflict"]!["DemandSourcesRead"]=false)},
            "incomplete-source");
        Deny(send with{After=PE(send.After,n=>n["Economy"]!["MoneyStockRaw"]=41000)},"wallet-mirror");
        Deny(edit with{Parameters=PE(edit.Parameters,n=>n["territoryIndices"]="9")},"target-binding");

        // Two genuine, billed selections would also consume nearly all points.
        // Keep this extension restricted to a single selected territory.
        var multi=Witness(WinStep.Add,6);
        static J WithEarlierLand(J view,bool after)=>Terms(view,n=>{
            n["TerritoryTerms"]![1]!["Included"]=true;
            n["IncludedTerritoryIndices"]=after?new JsonArray(6,9):new JsonArray(9);
            n["IncludedTerritoriesCost"]=after?10:4;
            n["IncludedTerritoriesCostExact"]=after?10:4;
            n["MoneyRetributionCount"]=after?0:2;
        });
        var multiPre=WithEarlierLand(multi.Before,false);
        string multiReview=CanceledDraftReview(multiPre.P("Diplomacy").List("SurrenderPropositions").Single());
        Deny(multi with{Before=multiPre,After=WithEarlierLand(multi.After,true),
            Parameters=PE(multi.Parameters,n=>n["review"]=multiReview)},"second-selected-land");

        // Use a real three-way binding: the selected input, its returned view and
        // the original signed body. A later prompt cannot supply a missing amount.
        var proofEdit=ReadWinTerms(edit) ?? throw new InvalidDataException("Missing synthetic edit.");
        const string detail="Draft only with E3. Winner E1, loser E3. Score=12, territories cost=10, demands cost=0, "+
            "reparations=True (read-only), vassalize=False. Territory 6 changed from excluded to included in this draft. "+
            "No transfer confirmed. WarScoreBalance=10/12 (unused=2) [ClientEstimate]. "+
            "Submit available=True, cancel available=True. Submit Influence cost=0 (\u0060DeclareSurrender\u0060). "+
            "WarScore balance 10/12 (unused 2) [ClientEstimate]. To send the reviewed draft use op=force, submit=true with no edits. "+
            "Money claims 0 + separate reparations 0. Listed loser payment 0. Review view_panel(tab=\"diplomacy\",targetId=\"3\").";
        const string alert="\n- [Surrender changed with E3] Your force draft is open. Review your terms before editing or submitting. "+
            "Refresh view_panel(tab=\"diplomacy\",targetId=\"3\").";
        static ActionWitness WithText(ActionWitness w,string line)=>w with{
            Primary=PE(w.Primary,n=>n["VerificationMessage"]=line),Body="SUCCESS: "+line+alert};
        static J Signed(string body)=>PJ(new{Delivery=new{Schema=1,BodyChars=body.Length,BodySha256=Digest(body)}});
        var full=WithText(edit,detail);
        Verify(WinBodyResult(full,proofEdit,Signed(full.Body))=="Match","exact-zero-body");
        var fake=WithText(edit,detail.Replace("reparations 0","reparations 7",StringComparison.Ordinal));
        Verify(WinBodyResult(fake,proofEdit,Signed(fake.Body))=="Unverified","different-signed-amount");
        Verify(WinBodyResult(full,proofEdit,Signed(full.Body+"more"))=="Unverified","wrong-receipt");
        Verify(WinBodyResult(full with{Delivery="NoFollowingRequest"},proofEdit,Signed(full.Body))=="Unverified","not-returned");
        Verify(WinReply(send,ReadWinTerms(send)!,true)==
            "Your winner-side surrender proposal was sent to E3. Await their decision. War continues until settlement.",
            "submitted-only");

        const string call="selection",toolName="surrender_terms";
        string receipt=new string('3',32);
        var action=PJ(new{ActionId=call,ActionType=full.Kind,OrderType=full.Order,Outcome="Applied",Succeeded=true,
            OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,IsTimeout=false,
            FailureCode="",EngineFailureFlags=Array.Empty<string>(),Parameters=full.Parameters,VerificationMessage=detail,
            Turn=turn,EmpireIndex=winner,Round=full.Round,SubPhase=full.Round,SubPhaseIndex=1,PhaseKind="Interactive",
            ToolCallId=call,ReceiptId=receipt});
        var side=new{UnavailableSections=Array.Empty<string>()};
        var tool=PJ(new{Turn=turn,EmpireIndex=winner,Round=full.Round,SubPhaseIndex=1,ProviderCallSequence=19,
            ToolName=toolName,ToolCallId=call,ReceiptId=receipt,ArgumentsJson=full.Args.GetRawText(),
            Succeeded=true,OrderRows=1,VerifiedActions=1,PendingVerification=false,IsEndTurnGate=false,ErrorCode="",
            Delivery=new{Schema=1,BodyChars=full.Body.Length,BodySha256=Digest(full.Body),InputFrame=first,ReturnedFrame=last,
                InputObservation=27,ReturnedObservation=31,InputCapturedAtUtc=full.Before.At("Meta.CapturedAtUtc"),
                ReturnedCapturedAtUtc=full.After.At("Meta.CapturedAtUtc")},
            Observation=new{GameId="sample",LoadId="session",Turn=turn,EmpireIndex=winner,ActionIds=new[]{call},
                InputFrame=first,ReturnedFrame=last,Input=side,Returned=side}});
        J Index(J view,int sequence,string stage)=>PJ(new{Seat=winner,Turn=turn,ToolName=toolName,ActionId=call,
            ActionType=full.Kind,Seq=sequence,Stage=stage,SandboxFrame=view.P("Meta").I("SandboxFrame"),
            Sha256=Digest(view.GetRawText())});
        var from=Index(full.Before,11,"pre_action");var to=Index(full.After,12,"post_settle");
        bool Bound(J a,J t,J post)=>WinActionBound(full,a,t,from,post,0,1);
        ForcedClockControls(Verify,full,send,action,tool);
        LandPublicationControls(Verify,send,Witness(WinStep.Accept));
        WinContextControls(Verify,full,send,Witness(WinStep.Add,7),Witness(WinStep.Send,7),Sample);
        Verify(Bound(action,tool,to),"action-bound");
        Verify(!Bound(PE(action,n=>n["IsTimeout"]=true),tool,to),"late-ticket");
        Verify(!Bound(action,PE(tool,n=>n["Delivery"]!["ReturnedObservation"]=32),to),"later-read");
        Verify(!Bound(action,PE(tool,n=>n["ReceiptId"]=new string('4',32)),to),"crossed-receipt");
        Verify(!Bound(action,tool,PE(to,n=>n["Stage"]="post_verify")),"pending-page");
    }
}
