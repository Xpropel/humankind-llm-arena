using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSignedLevelChecks(Action<string,Action> run)
    {
        RunSignedMoney299Tests(run);
        RunGiftCarry313Tests(run);
        EmpireCompleteHumanView V(bool done=false)
        {
            var v=FieldView(2);var m=v.Meta;
            m.GameId="g";m.LoadId="l";m.EmpireIndex=2;m.Turn=5;m.SandboxFrame=915;
            m.NumberOfMajorEmpires=4;m.KnownFameStandings=[new(){EmpireIndex=2},new(){EmpireIndex=3}];
            m.BridgeVersion=ArenaRelease.Current;
            v.UnavailableSections.Clear();
            v.Diplomacy.MajorRelations=[new(){OtherEmpireIndex=3,IsFullyKnown=true,OtherIsAlive=true,
                DiplomaticState="Peace",ActiveAgreements="'Skirmish, ForbidNewTrade, ClosedBorder, ShareCapitalPosition'",
                CurrentLevels=new(){Military="Skirmish",Cultural="ClosedBorder",Economical="ForbidNewTrade",Information="ShareCapitalPosition"},
                NextLevels=new(){Military="NonAggression"},MaximumLevels=new(){Military="NonAggression"},
                PendingAgreementProposition=new(){InitiatorEmpireIndex=3,SignerEmpireIndex=2,Category="Military",
                    Status="Proposed",TurnProposed=5,Bribe=4.945f,BribeExact=4.945m},
                AvailableActions=[new(){Action="SignAgreement",CanAfford=true,IsAvailable=true,DestinationState="Peace",
                    FailureFlags="None",DestinationAgreements="'NonAggression, ForbidNewTrade, ClosedBorder, ShareCapitalPosition'"}]}];
            m.IsAlive=true;m.SeatObservationSequence=done?252:251;m.SandboxFrame=done?918:915;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddMilliseconds(m.SandboxFrame);
            v.Diplomacy.MajorRelations[0].IsAtWar=false;
            v.Diplomacy.MajorRelations[0].TurnWhenStateBegun=4;
            var r=v.Diplomacy.MajorRelations[0];
            if(done){
                r.PendingAgreementProposition=null;r.CurrentLevels.Military="NonAggression";
                r.ActiveAgreements=r.AvailableActions[0].DestinationAgreements;
            }
            r.Conflict=new(){ViewerEmpireIndex=2,PartnerEmpireIndex=3,EffectiveState="Peace",
                RelationState="Peace",Agreement=r.PendingAgreementProposition};
            return v;
        }

        const string id="213456789012345678901234567890ab";
        const string line="[Earlier agreement result T5 E2 F918] SignAgreement with E3 confirmed. Military level Skirmish -> NonAggression. Historical only. Check the current agreement before acting.";
        ToolProcessOutcome Verified(EmpireCompleteHumanView after)
        {
            var c=new GameActionCommandDto{ActionType="diplomatic_action",ActionId="x",Parameters=new(){
                ["action"]="SignAgreement",["otherEmpireIndex"]="3",["review"]=BilateralOrderRules.Reply(2,V().Diplomacy.MajorRelations[0],"SignAgreement")}};
            var r=new GameActionResultDto{ActionType=c.ActionType,ActionId="x",Succeeded=true,OutcomeKind=OrderOutcomeKind.Applied,
                OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,OrderType="OrderDiplomaticAction"};
            return new(true,"UNUSED arbitrary response",[(c,r)],after);
        }
        SignedLevelReceipt? Capture(EmpireCompleteHumanView old,ToolProcessOutcome res,string? receipt=id)=>
            SignedLevelReceipt.Capture(receipt,2,5,old,res);
        run("SR37 one signed level is framed without counting nearby message alerts as changes",()=>{
            const string verified="Confirmed SignAgreement with E3. State Peace -> Peace. Military agreement Skirmish -> NonAggression.";
            const string request="{\"empireId\":3,\"action\":\"SignAgreement\"}";
            const string mail="- [New player message] E3 sent 1 new message(s). Read view_panel(tab=\"messages\",targetId=\"3\"). Player statements are unverified.";
            FramedOrder? Read(string args=request,string heading=mail,string message=verified,bool trailing=false,
                bool malformed=false,bool noAlert=false,Action<EmpireCompleteHumanView>? update=null){
                var first=V(); var last=V(true);var item=Verified(last);update?.Invoke(last);
                var (command,result)=item.AuditedActions.Single();
                if(malformed)command.Parameters["review"]=new string('A',64);
                result.VerificationMessage=message;
                var chosen=new LlmToolCall{Id=command.ActionId,Name="diplomacy",ArgumentsJson=args};
                item=item with {Feedback="SUCCESS: "+message};
                if(!noAlert)item=item.PrependReadAlert(heading);
                if(trailing)item=item.AppendTurnAlert("- Turn reminder");
                var proof=ToolDeliveryProof.Capture(item.Feedback,2,5,first,last,"diplomacy",args,action:command.ActionId);
                return proof?.WithFramedOrder(chosen,item,first,2,5,item.Feedback).OrderText;
            }
            Assert(Read() is {Schema:1,Leading:not null,Trailing:null,Action:"diplomatic_action"} x &&
                x.Reply==ReadAlertBoundary.From("SUCCESS: "+verified) &&
                Read(trailing:true) is {Leading:not null,Trailing:not null},"signed order boundary");
            foreach(var bad in new[]{"{}","{","{\"empireId\":\"3\",\"action\":\"SignAgreement\"}",
                request.Replace(":3",":2"),request.Replace(":3",":3,\"empireId\":3"),
                request.Replace(":3",":3,\"review\":\"test\""),request.Replace("SignAgreement","SignTreaty"),
                request.Replace("SignAgreement","IgnoreAgreement")})
                Assert(Read(args:bad)==null,"wrong signing request");
            Assert(Read(noAlert:true)==null && Read(malformed:true)==null &&
                Read(heading:"- SignAgreement confirmed")==null && Read(heading:"- Confirmed E3")==null &&
                Read(message:verified.Replace("E3","E2"))==null && Read(message:verified+" Extra.")==null &&
                Read(update:v=>v.Meta.LoadId="other")==null &&
                Read(update:v=>v.Meta.SeatObservationSequence=251)==null &&
                Read(update:v=>v.Diplomacy.MajorRelations.Add(v.Diplomacy.MajorRelations[0]))==null &&
                Read(update:v=>v.Diplomacy.MajorRelations[0].CurrentLevels.Military="Skirmish")==null,
                "unverified signing or conflicting alert");
        });
        run("SR37 wake treaty carries only confirmed own alliance to one in-scope request",()=>{
            EmpireCompleteHumanView Treaty(bool signed){
                var v=V(signed);var r=v.Diplomacy.MajorRelations.Single();
                r.Conflict.Agreement=r.PendingAgreementProposition=null;
                r.AvailableActions=[new(){Action="SignTreaty",IsAvailable=!signed,CanAfford=true,
                    DestinationState="Alliance",FailureFlags="None",DestinationAgreements="'JoinBattle, CheapTrade, EnterCity, ShareVision'"}];
                if(signed){
                    r.DiplomaticState=r.Conflict.EffectiveState=r.Conflict.RelationState="Alliance";
                    r.TurnWhenStateBegun=5;r.ActiveAgreements=r.AvailableActions[0].DestinationAgreements;
                    r.CurrentLevels=new(){Military="JoinBattle",Economical="CheapTrade",Cultural="EnterCity",Information="ShareVision"};
                }else{
                    r.PendingTreatyPropositions=[new(){TreatyType="Alliance",PropositionStatus="Proposed",SignerEmpireIndex=2,
                        InitiatorEmpireIndex=3,TurnProposed=5,Bribe=5,BribeExact=5}];
                    r.Conflict.Treaty=new(){Category="Alliance",Status="Proposed",SignerEmpireIndex=2,InitiatorEmpireIndex=3,
                        TurnProposed=5,Bribe=5,BribeExact=5};
                }
                return v;
            }
            var first=Treaty(false);var after=Treaty(true);
            var cmd=new GameActionCommandDto{ActionType="diplomatic_action",ActionId="z",Parameters=new(){
                ["action"]="SignTreaty",["otherEmpireIndex"]="3",
                ["review"]=BilateralOrderRules.Reply(2,first.Diplomacy.MajorRelations[0],"SignTreaty")}};
            var ticket=new GameActionResultDto{ActionType=cmd.ActionType,ActionId="z",Succeeded=true,OutcomeKind=OrderOutcomeKind.Applied,
                OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,OrderType="OrderDiplomaticAction"};
            var output=new ToolProcessOutcome(true,"ignored",[(cmd,ticket)],after);
            var history=new SignedLevelHistory();
            var w=new WakeToolReceipts(history,new RoundExitHistory(),2,5);
            w.Observe("diplomacy",id,first,output,false);w.KeepUndelivered();
            string treatyLine="[Earlier agreement result T5 E2 F918] SignTreaty with E3 confirmed. State Peace -> Alliance. Historical only. Check the current relationship before acting.";
            Assert(w.Append("start",after)=="start\n"+treatyLine+"\n" && w.AgreementIds is [id],"signed alliance not queued");
            var other=Treaty(true);other.Meta.LoadId="changed";
            Assert(history.For(other,2,5).Length==0 && history.For(after,1,5).Length==0,"scope");
            var next=Treaty(true);next.Meta.Turn=6;next.Meta.SandboxFrame++;next.Meta.SeatObservationSequence++;
            next.Meta.CapturedAtUtc=next.Meta.CapturedAtUtc.AddMilliseconds(1);
            Assert(history.For(next,2,6).Length==1,"next turn");
            w.Delivered();Assert(w.Append("start",after)=="start" && w.AgreementIds==null,"repeat");
            first.Diplomacy.MajorRelations[0].PendingTreatyPropositions[0].SignerEmpireIndex=3;
            Assert(Capture(first,output)==null,"self signature");
            ticket.PostOrderResponseValue=0;Assert(Capture(Treaty(false),output)==null,"failed order");
        });
        run("SR37 alliance lookup separates an unsuccessful definition from a current embassy and a conditional proposal",()=>{
            for(int k=-2;k<19;k++){
                var v=V();var rel=v.Diplomacy.MajorRelations.Single();var m=v.Meta;
                bool active=k==-2;
                rel.DiplomaticState=rel.Conflict.EffectiveState=rel.Conflict.RelationState=active?"Alliance":"Peace";
                rel.TurnWhenStateBegun=2;rel.IsAtWar=false;
                rel.PendingAgreementProposition=null;rel.Conflict.Agreement=null;
                rel.CurrentLevels=active?new(){Military="JoinBattle",Economical="CheapTrade",Cultural="EnterCity",Information="ShareVision"}:
                    new(){Military="NonAggression",Economical="LuxuryTrade",Cultural="OpenBorder",Information="ShareCapitalPosition"};
                const string levels="'JoinBattle, CheapTrade, EnterCity, ShareVision'";
                rel.ActiveAgreements=active?levels:"'NonAggression, LuxuryTrade, OpenBorder, ShareCapitalPosition'";
                rel.MaximumLevels=active?new(){Military="ShareStealthOperation",Economical="FreeTrade",Cultural="CulturalAgreement",Information="ScientificAgreement"}:
                    new(){Military="NonAggression",Economical="AllResourceTrade",Cultural="OpenBorder",Information="ShareMaps"};
                rel.AvailableActions=[new(){Action="ProposeAllianceTreaty",CanAfford=true,IsAvailable=!active,
                    DestinationState="Alliance",FailureFlags="None",DestinationAgreements=levels}];
                var offer=rel.AvailableActions.Single();
                var request=new DefinitionInspectionRequestDto{DefinitionType="diplomacy",DefinitionName="Alliance"};
                var error=new DefinitionInspectionDto{ViewerEmpireIndex=2,GameId="g",LoadId="l",Turn=5,SandboxFrame=915,
                    Succeeded=false,DefinitionType="diplomacy",DefinitionName="Alliance",FailureReason="DefinitionNotFound"};
                switch(k){
                    case 0:error.ViewerEmpireIndex=3;break;
                    case 1:error.CacheHit=true;break;
                    case 2:error.SandboxFrame--;break;
                    case 3:error.Message="AmbiguousDefinition";break;
                    case 4:request.ContextArmyId="901";break;
                    case 5:request.ChoiceName="ScientificAgreement";break;
                    case 6:offer.IsAvailable=false;break;
                    case 7:offer.CanAfford=false;break;
                    case 8:offer.DestinationState="War";break;
                    case 9:offer.DestinationAgreements="JoinBattle, CheapTrade, EnterCity, EnterCity";break;
                    case 10:offer.DestinationAgreements="JoinBattle, CheapTrade, EnterCity, ShareVision\nBAD";break;
                    case 11:offer.FailureFlags="WrongDiplomaticAction";break;
                    case 12:rel.IsAtWar=true;break;
                    case 13:rel.IsFullyKnown=false;break;
                    case 14:rel.Conflict.PartnerEmpireIndex=2;break;
                    case 15:v.Diplomacy.MajorRelations.Add(rel);break;
                    case 16:rel.AvailableActions.Add(offer);break;
                    case 17:m.SeatObservationSequence=null;break;
                    case 18:v.UnavailableSections.Add("Diplomacy");break;
                }
                var line=PlayerLookupRecovery.Hint(request,error,v,"DefinitionNotFound");
                Assert(k<0?line.Contains("T5 F915") && line.Contains("E3 ") && !line.Contains("SUCCESS") &&
                    line.Contains("JoinBattle, CheapTrade, EnterCity, ShareVision") &&
                    line.Contains("Only if signed")==!active && line.Contains("Alliance active")==active : line=="","alliances "+k);
            }
        });
        run("SR37 signing only an exact applied diplomatic transition yields a historical response",()=>
        {
            var ok=Capture(V(),Verified(V(true)))!;
            Assert(ok!=null && ok.HistoricalLine==line && ok.Id==id && !line.Contains(id),"Wrong signed result.");
            foreach(var invalid in new Action<GameActionCommandDto,GameActionResultDto>[] {
                (c,r)=>r.OutcomeKind=OrderOutcomeKind.PendingOrUnverified,(c,r)=>r.Succeeded=false,(c,r)=>r.IsTimeout=true,
                (c,r)=>r.PostOrderResponseValue=2,(c,r)=>r.PostOrderResponse="Invalid",(c,r)=>r.OrderResponse="Invalid",
                (c,r)=>r.FailureCode="FAILED",(c,r)=>r.OrderType="OrderGoTo",(c,r)=>r.ActionType="other",(c,r)=>r.ActionId="y",
                (c,r)=>r.EngineFailureFlags=["Invalid"],(c,r)=>c.Parameters["action"]="IgnoreAgreement",
                (c,r)=>c.Parameters["review"]="wrong",(c,r)=>c.Parameters["otherEmpireIndex"]="03",(c,r)=>c.Parameters["extra"]="x"})
            {
                var reply=Verified(V(true));var (cmd,res)=reply.AuditedActions.Single();invalid(cmd,res);
                Assert(Capture(V(),reply)==null,"Unverified signing result was delivered.");
            }
            var outcome=Verified(V(true));
            Assert(Capture(V(),outcome,"bad")==null && Capture(V(),outcome,null)==null &&
                Capture(V(),outcome with{Succeeded=false})==null,"Wrong receipt.");
            outcome.AuditedActions.Add(outcome.AuditedActions[0]);
            Assert(Capture(V(),outcome)==null,"Duplicate actions were collapsed.");
        });
        run("SR37 signing never accepts unresolved contacts, other terms or a stale observation",()=>
        {
            foreach(var corrupt in new Action<EmpireCompleteHumanView>[]{
                x=>x.Meta.GameId="new",x=>x.Meta.LoadId="new",x=>x.Meta.SandboxFrame=915,x=>x.Meta.Turn=6,
                x=>x.Meta.SeatObservationSequence=251,x=>x.Meta.SeatObservationSequence=null,x=>x.Meta.EmpireIndex=1,
                x=>x.Meta.KnownFameStandings.Clear(),x=>x.Diplomacy.MajorRelations[0].Conflict.PartnerEmpireIndex=1,
                x=>x.Diplomacy.MajorRelations[0].IsFullyKnown=false,x=>x.Diplomacy.MajorRelations.Add(x.Diplomacy.MajorRelations[0]),
                x=>x.Diplomacy.MajorRelations[0].Conflict.Agreement=V().Diplomacy.MajorRelations[0].PendingAgreementProposition,
                x=>x.Diplomacy.MajorRelations[0].PendingAgreementProposition=V().Diplomacy.MajorRelations[0].PendingAgreementProposition,
                x=>x.Diplomacy.MajorRelations[0].ActiveAgreements="NonAggression",
                x=>x.Diplomacy.MajorRelations[0].CurrentLevels.Military="Skirmish",
                x=>x.Diplomacy.MajorRelations[0].CurrentLevels.Information="ShareMaps"})
            {var after=V(true);corrupt(after);Assert(Capture(V(),Verified(after))==null,"Incorrect state confirmed.");}
            var old=V();old.Diplomacy.MajorRelations[0].Conflict.Agreement=null;
            Assert(Capture(old,Verified(V(true)))==null,"Absent offer was accepted.");
            old=V();old.Diplomacy.MajorRelations[0].Conflict.Agreement=V().Diplomacy.MajorRelations[0].PendingAgreementProposition;
            old.Diplomacy.MajorRelations[0].Conflict.Agreement.TurnProposed=4;
            Assert(Capture(old,Verified(V(true)))==null,"Outdated projection was accepted.");
        });
        run("SR37 signing captures only a later observation of the same peaceful relationship",()=>{
            for(int i=0;i<11;i++){
                var a=V();var b=V(true);var old=a.Diplomacy.MajorRelations.Single();var active=b.Diplomacy.MajorRelations.Single();
                switch(i){
                    case 0:a.Meta.CapturedAtUtc=default;break;
                    case 1:b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc;break;
                    case 2:b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc.AddTicks(-1);break;
                    case 3:old.IsAtWar=true;break;
                    case 4:active.IsAtWar=true;break;
                    case 5:old.TurnWhenStateBegun=-1;break;
                    case 6:active.TurnWhenStateBegun=1;break;
                    case 7:old.TurnWhenStateBegun=active.TurnWhenStateBegun=6;break;
                    case 8:a.Meta.WorldSeed=1;break;
                    case 9:b.Meta.WorldSeed=1;break;
                    case 10:b.Meta.CapturedAtUtc=default;break;
                }
                Assert(Capture(a,Verified(b))==null,"unsafe receipt "+i);
            }
            var v=V();var end=V(true);end.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc.AddTicks(1);
            Assert(Capture(v,Verified(end))?.HistoricalLine==line,"lost native clock precision");
        });
        run("SR37 signing checks frame, capture time and seat sequence at the next wake",()=>{
            var end=V(true);var fact=Capture(V(),Verified(end))!;
            Assert(fact.Applies(end,2,5),"same continuation");
            for(int i=0;i<9;i++){
                var v=V(true);var m=v.Meta;
                m.Turn=6;m.SeatObservationSequence++;m.SandboxFrame++;m.CapturedAtUtc=m.CapturedAtUtc.AddTicks(1);
                switch(i){
                    case 0:m.CapturedAtUtc=end.Meta.CapturedAtUtc;break;
                    case 1:m.CapturedAtUtc=end.Meta.CapturedAtUtc.AddTicks(-1);break;
                    case 2:m.SeatObservationSequence=end.Meta.SeatObservationSequence;break;
                    case 3:m.SandboxFrame=end.Meta.SandboxFrame;break;
                    case 4:m.WorldSeed=1;break;
                    case 5:m.Turn=5;m.SeatObservationSequence=end.Meta.SeatObservationSequence;break;
                    case 6:m.Turn=5;m.CapturedAtUtc=end.Meta.CapturedAtUtc;break;
                    case 7:m.Turn=5;m.SandboxFrame=end.Meta.SandboxFrame;break;
                }
                Assert(fact.Applies(v,2,m.Turn)==(i>=7),"recipient "+i);
            }
        });
        run("SR37 signing at wake exit reaches the next prompt once and stays local if a continuation runs",()=>
        {
            var ledger=new SignedLevelHistory();var battles=new RoundExitHistory();
            var send=new WakeToolReceipts(ledger,battles,2,5);
            send.Observe("diplomacy",id,V(),Verified(V(true)),false);
            send.Delivered();send.KeepUndelivered();
            Assert(ledger.For(V(true),2,5).Length==0,"Already delivered response queued.");
            send.Observe("diplomacy",id,V(),Verified(V(true)),false);
            send.KeepUndelivered();
            var next=V(true);next.Meta.Turn=6;next.Meta.SandboxFrame=965;next.Meta.SeatObservationSequence=275;
            next.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddMilliseconds(965);
            var receiving=new WakeToolReceipts(ledger,battles,2,6);
            Assert(receiving.Append("view",next)=="view\n"+line+"\n" && receiving.AgreementIds is [id] &&
                receiving.BattleId==null,"No exact next-seat delivery.");
            receiving.Delivered();
            Assert(receiving.AgreementIds==null && receiving.Append("view",next)=="view","Historical line delivered twice.");
        });
        run("SR37 signing history stays on the same game and viewer until a successful next response",()=>
        {
            var pending=new SignedLevelHistory();
            var one=Capture(V(),Verified(V(true)))!;
            pending.Keep([one,one]);
            var read=pending.For(V(true),2,5);
            Assert(read.Length==1 && read.Single().HistoricalLine==line && SignedLevelHistory.SourceIds(read) is [id] &&
                SignedLevelHistory.SourceIds([one,one])==null,"Duplicate or missing receipt.");
            var next=V(true);next.Meta.Turn=6;next.Meta.SandboxFrame=965;next.Meta.SeatObservationSequence=275;
            next.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddMilliseconds(965);
            Assert(pending.For(next,2,6).Single().HistoricalLine==line && pending.For(next,3,6).Length==0,"Different player.");
            foreach(var corrupt in new Action<EmpireCompleteHumanView>[]{
                x=>x.Meta.LoadId="reloaded",x=>x.Meta.GameId="other",x=>x.Meta.IsAlive=false,
                x=>x.Meta.EmpireIndex=1,x=>x.Meta.Turn=7,x=>x.Meta.SandboxFrame=917,x=>x.Meta.SeatObservationSequence=null,
                x=>x.Meta.SeatObservationSequence=251,x=>x.Diplomacy.MajorRelations.Clear(),
                x=>x.Diplomacy.MajorRelations[0].IsFullyKnown=false})
            {var v=V(true);corrupt(v);Assert(pending.For(v,v.Meta.EmpireIndex,v.Meta.Turn).Length==0,"Unscoped delivery.");}
            pending.Delivered([one with{}]);
            Assert(pending.For(next,2,6).Length==1,"Unrelated acknowledgement consumed a result.");
            pending.Delivered(read);
            Assert(pending.For(next,2,6).Length==0,"Duplicate delivery.");
        });
    }
}
