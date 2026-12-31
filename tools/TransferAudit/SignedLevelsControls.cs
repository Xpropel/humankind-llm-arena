using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void SigningChecks(Action<bool,string> check)
    {
        const string id="00112233445566778899aabbccddeeff";
        const string other="11112233445566778899aabbccddeeff";
        const string label="[Earlier agreement result T5 E2 F918] SignAgreement with E3 confirmed. Military level Skirmish -> NonAggression. "+
            "Historical only. Check the current agreement before acting.";
        J Item(object obj)=>JsonSerializer.SerializeToElement(obj);
        var tool=Item(new{EmpireIndex=2,Turn=5,ProviderCallSequence=326,ReceiptId=id});
        J At(int seat=2,int turn=6,int seq=328,string[]? ids=null,string? battle=null)=>
            Item(new{EmpireIndex=seat,Turn=turn,CallSequence=seq,PreviousAgreementReceiptIds=ids??[id],PreviousRoundReceiptId=battle});
        bool Good(J v,string text=label)=>VerifySignedLevel(tool,v,label,text)=="Match";
        check(Good(At()),"30.receive");
        check(Good(At(turn:5),"view\n"+label+"\n"),"30.same-turn");
        check(!Good(At(seat:3)),"30.peer");
        check(!Good(At(turn:4)) && !Good(At(turn:7)),"30.expires");
        check(!Good(At(seq:326)) && !Good(At(seq:230)),"30.sequence");
        check(!Good(At(ids:[other])) && !Good(At(ids:[id,id])) && !Good(At(ids:[])),"30.bound-id");
        check(!Good(At(),label.Replace("918","915")) && !Good(At(),label+"!"),"30.frame");
        check(!Good(At(),label+"\n"+label) && !Good(At(),label+"\nother") && !Good(At(),id+"\n"+label),"30.unique");
        check(VerifySignedLevel(tool,At(ids:[]),label,"NonAggression")=="NotReported","30.level-only");
        string earlier=label.Replace("918","912");
        bool Both(string[] ids)=>VerifySigningBlock(tool,At(ids:ids),earlier+"\n"+label,
            [(other,earlier),(id,label)],null,null)=="Match";
        check(Both([other,id]) && !Both([id,other]) && !Good(At(ids:[other,id]),earlier+"\n"+label),"30.ordered");
        const string sampleBattle="[Earlier battle result T5 E2 F919] battle";
        check(VerifySigningBlock(tool,At(battle:other),label+"\n\n"+sampleBattle,[(id,label)],null,sampleBattle)=="Match" &&
            !Good(At(),label+"\n\n"+sampleBattle),"30.both-kinds");
        var offer=new{Status="Proposed",InitiatorEmpireIndex=3,SignerEmpireIndex=2,TurnProposed=5,Category="Military"};
        string hash=TermReview(Item(offer),true,2,3);
        string Active(string level)=>$"'{level}, ForbidNewTrade, ClosedBorder, ShareCapitalPosition'";
        J Params(string review)=>Item(new{otherEmpireIndex="3",action="SignAgreement",review});
        J View(bool before,string level,bool shown=true,bool present=false,string? active=null,bool blocked=false,bool replay=false)=>
            Item(new{Meta=new{EmpireIndex=2},Diplomacy=new{MajorRelations=new[]{new{OtherEmpireIndex=3,
                IsFullyKnown=shown,OtherIsAlive=true,ActiveAgreements=active??Active(level),DiplomaticState="Peace",
                PendingAgreementProposition=before||present?offer:null,
                Conflict=new{ViewerEmpireIndex=2,PartnerEmpireIndex=3,EffectiveState="Peace",Agreement=before||replay?offer:null},
                CurrentLevels=new{Military=level,Economical="ForbidNewTrade",Cultural="ClosedBorder",Information="ShareCapitalPosition"},
                NextLevels=new{Military="NonAggression"},AvailableActions=new[]{new{Action="SignAgreement",IsAvailable=true,
                    CanAfford=!blocked,FailureFlags="None",DestinationState="Peace",DestinationAgreements=Active("NonAggression")}}}}}});
        var left=View(true,"Skirmish");var right=View(false,"NonAggression");
        string? Line(J a,J b,string? key=null)=>SignedLevelText(a,b,Params(key??hash),5,2,3,918);
        check(Line(left,right)==label,"30.before-after");
        check(Line(left,right,"wrong")==null,"30.foreign-offer");
        check(Line(View(true,"Skirmish",shown:false),right)==null,"30.not-known");
        check(Line(View(true,"Skirmish",blocked:true),right)==null,"30.not-payable");
        check(Line(left,View(false,"NonAggression",present:true))==null,"30.still-pending");
        check(Line(left,View(false,"NonAggression",replay:true))==null,"30.still-offered");
        check(Line(left,View(false,"Skirmish"))==null && Line(left,View(false,"OpenBorder"))==null,"30.changed-level");
        check(Line(left,View(false,"NonAggression",active:Active("Skirmish")))==null,"30.wrong-set");
        check(Line(View(true,"Skirmish",active:"Skirmish"),right)==null,"30.only-one-level");
        SigningGroupChecks(check);
    }

    static void SigningGroupChecks(Action<bool,string> check)
    {
        // The first peer and the first receipt deliberately sort after the second.
        // Each single-order tool has ordinal zero, including the second signature.
        const string high="eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee",low="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        const string battleId="bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
        const string spare="cccccccccccccccccccccccccccccccc";
        const string tail=". Historical only. Check the current agreement before acting.";
        const string first="[Earlier agreement result T12 E1 F101] SignAgreement with E3 confirmed. "+
            "Military level Skirmish -> NonAggression"+tail;
        const string second="[Earlier agreement result T12 E1 F102] SignAgreement with E0 confirmed. ";
        const string alliance="[Earlier agreement result T12 E1 F102] SignTreaty with E0 confirmed. "+
            "State Peace -> Alliance. Historical only. Check the current relationship before acting.";
        const string round="[Earlier battle result T12 E1 F103] battleId=78 end_round confirmed for battleTurn=1 round=2. "+
            "Observed phase=ContenderRound battleTurn=1 round=2. Historical only. Check the current controls before acting.";
        J D(object obj)=>JsonSerializer.SerializeToElement(obj);
        J Edit(J obj,Action<JsonNode> change){
            var node=JsonNode.Parse(obj.GetRawText())!;
            change(node);
            return D(node);
        }
        var q=QueueWakeExample();
        var good=new[]{"ordinary","same-turn","one","single-legacy","fresh","mixed","alliance","read","other-seat",
            "battle","queue","both","crlf","different-receipt","peace-independent"};
        var bad=new[]{"swap-pair","swap-lines","swap-ids","omit","extra","imitate","duplicate","case-alias","leak",
            "queue-as-level","battle-as-level","embedded","forged-battle","fake-tag","wrong-round-line","wrong-queue-line",
            "wrong-order","no-battle-text","wrong-battle-source","untyped","cross-claim","replay","skipped-attempt",
            "late","same-phase","old","peer","provider","untrusted-receiver","tool-order","tool-and-message",
            "digest-order","tool-collision","receipt-collision","two-orders","case-order","wrong-load","wrong-clock",
            "rollback","equal-observation","cross-action","different-round","review","unbound-second","bad-treaty",
            "alliance-reversed","unbound-ally","duplicate-view","bad-level","duplicate-owner","terminal","no-history",
            "second-user","system-copy","quoted-only","mutated-arg","two-claims","split-payload"};
        foreach(string test in good)Run(test,true);
        foreach(string test in bad)Run(test,false);

        void Run(string test,bool expect)
        {
            bool single=test is "one" or "single-legacy";
            bool ally=test is "alliance" or "bad-treaty" or "alliance-reversed" or "unbound-ally";
            bool mixed=test=="mixed",peace=test=="peace-independent";
            bool queue=test is "queue" or "both" or "wrong-queue-line" or "wrong-order" or "queue-as-level";
            bool battle=test is "battle" or "both" or "wrong-round-line" or "no-battle-text" or "battle-as-level" or "wrong-battle-source";
            bool same=queue || test is "same-turn" or "same-phase";
            int count=single?1:2;
            string Clock(long k)=>DateTimeOffset.UnixEpoch.AddSeconds(30+k).ToString("O");
            long Sequence(int k)=>4_500_000_000L+k*4;
            J Offer(int peer,bool ledger=true){
                if(ally && peer==0){
                    if(!ledger)return D(new{TreatyType="Alliance",PropositionStatus="Proposed",TurnProposed=12,
                        InitiatorEmpireIndex=0,SignerEmpireIndex=1,Bribe=2,BribeExact=2});
                    return D(new{Category="Alliance",Status="Proposed",TurnProposed=12,
                        InitiatorEmpireIndex=0,SignerEmpireIndex=1,Bribe=2,BribeExact=2});
                }
                return D(new{Category=mixed && peer==0?"Cultural":"Military",Status="Proposed",
                    TurnProposed=12,InitiatorEmpireIndex=peer,SignerEmpireIndex=1});
            }
            J Partner(int peer,bool done)
            {
                bool treaty=ally && peer==0;
                string state=treaty && done?"Alliance":"Peace";
                J? pending=done?null:Offer(peer);
                string military=done && !(peer==0 && mixed)?"NonAggression":"Skirmish";
                string culture=done && peer==0 && mixed?"OpenBorder":"ClosedBorder";
                string topic=mixed && peer==0?"Cultural":"Military";
                string destination=topic=="Military"?"NonAggression":"Skirmish";
                string borders=topic=="Cultural"?"OpenBorder":"ClosedBorder";
                return D(new{OtherEmpireIndex=peer,OtherIsAlive=true,IsFullyKnown=true,DiplomaticState=state,
                    TurnWhenStateBegun=state=="Alliance"?12:4,IsAtWar=false,
                    Conflict=new{ViewerEmpireIndex=1,PartnerEmpireIndex=peer,EffectiveState=state,
                        Agreement=treaty?null:pending,Treaty=treaty?pending:null},
                    CurrentLevels=new{Military=military,Economical="ForbidNewTrade",Cultural=culture,Information="ShareCapitalPosition"},
                    NextLevels=new{Military="NonAggression",Cultural="OpenBorder"},
                    ActiveAgreements=$"'{military}, ForbidNewTrade, {culture}, ShareCapitalPosition'",
                    PendingAgreementProposition=treaty?null:pending,
                    PendingTreatyPropositions=treaty && !done?new[]{Offer(peer,false)}:Array.Empty<J>(),
                    AvailableActions=new[]{new{Action=treaty?"SignTreaty":"SignAgreement",IsAvailable=!done,
                        CanAfford=true,FailureFlags="None",DestinationState=treaty?"Alliance":"Peace",
                        DestinationAgreements=$"'{destination}, ForbidNewTrade, {borders}, ShareCapitalPosition'"}}});
            }
            J Page(int k,long observation,string stamp){
                bool sent=k>=3;
                return D(new{Meta=new{Turn=12,EmpireIndex=1,SandboxFrame=100+k,GameId="g",LoadId="l",
                        BridgeVersion="0.6.20",IsAlive=true,SeatObservationSequence=observation,CapturedAtUtc=stamp},
                    Diplomacy=new{MajorRelations=new[]{Partner(3,k>=1),Partner(0,k>=2)}},
                    Military=new{ActiveBattles=new[]{new{BattleGuid=78,EmpirePlayingIndex=sent?2:1,BattleState="ContenderRound",
                        CurrentRound=2,Report=new{OwnEndRoundCount=sent?1:0},ViewerTurn=new{EmpireIndex=1,OwnContenderVerified=true,
                            RequireManualBattles=true,BattleState="ContenderRound",CurrentTurn=1}}}}});
            }

            var tools=new List<J>();var actions=new List<J>();var stages=new List<J>();
            var actual=new Dictionary<string,J>();var facts=new List<(string Key,Outcome Value)>();
            void Add(int k,string key,string receipt)
            {
                bool isRound=k==2,treaty=k==1 && ally;
                int peer=k==0?3:0;
                long start=Sequence(k),end=Sequence(k+1);
                string left=Clock(k*2),right=Clock(k*2+2);
                if(k==1){
                    if(test=="fresh"){start++;left=Clock(3);}
                    if(test=="rollback"){start--;left=Clock(1);}
                    if(test=="equal-observation")left=Clock(3);
                }
                var a=Page(k,start,left);var b=Page(k+1,end,right);
                if(k==1 && test=="split-payload")a=Edit(a,n=>n["Diplomacy"]!["MajorRelations"]![0]!["CurrentLevels"]!["Military"]="Skirmish");
                if(k==1 && test=="bad-level")b=Edit(b,n=>n["Diplomacy"]!["MajorRelations"]![1]!["CurrentLevels"]!["Military"]="Other");
                string name=isRound?"battle_command":"diplomacy";
                string kind=isRound?"battle_tactical":"diplomatic_action";
                string op=isRound?"end_round":treaty?"SignTreaty":"SignAgreement";
                var intent=isRound?D(new{action=op,battleId="78"}):D(new{action=op,empireId=peer});
                string review=TermReview(Offer(peer,!treaty),!treaty,1,peer);
                if(k==1 && test is ("review" or "bad-treaty"))review=new string('0',64);
                var p=isRound?D(new{battleGuid="78"}):D(new{action=op,otherEmpireIndex=peer.ToString(),review});
                string state=treaty?"NoFollowingRequest":"WakeBoundary";
                var proof=D(new{Schema=1,InputFrame=100+k,ReturnedFrame=101+k,InputObservation=start,ReturnedObservation=end,
                    InputCapturedAtUtc=k==1 && test=="wrong-clock"?Clock(0):left,ReturnedCapturedAtUtc=right});
                if(test=="single-legacy")proof=Edit(proof,n=>{
                    n.AsObject().Remove("InputCapturedAtUtc");n.AsObject().Remove("ReturnedCapturedAtUtc");});
                string linked=k==1 && test=="cross-action"?"action-a":key;
                tools.Add(D(new{ToolName=name,ToolCallId=key,ReceiptId=receipt,ArgumentsJson=intent.GetRawText(),Turn=12,
                    EmpireIndex=1,Round=2,ProviderCallSequence=40,Succeeded=true,OrderRows=1,VerifiedActions=1,
                    PendingVerification=false,ErrorCode="",Delivery=proof,Observation=new{GameId="g",LoadId=k==1 && test=="wrong-load"?"foreign":"l",
                    Turn=12,EmpireIndex=1,InputFrame=100+k,ReturnedFrame=101+k,ActionIds=new[]{linked}}}));
                actions.Add(D(new{Turn=12,EmpireIndex=1,Round=2,SubPhaseIndex=2,ToolCallId=key,ReceiptId=receipt,ActionId=key,
                    ActionType=kind,Parameters=p,OrderType=isRound?"OrderBattleEndRound":"OrderDiplomaticAction",Outcome="Applied",
                    Succeeded=true,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
                    FailureCode="",EngineFailureFlags=Array.Empty<string>()}));
                void Index(J view,string stage,int frame){
                    string path=key+"-"+stage;
                    stages.Add(D(new{Seat=1,Turn=12,SandboxFrame=frame,Stage=stage,ActionId=key,ToolName=name,
                        ActionType=kind,RelativePath=path,Sha256=Digest(view.GetRawText())}));
                    actual[path]=view;
                }
                Index(a,"pre_action",100+k);Index(b,"post_settle",101+k);
                facts.Add((key,new Outcome(12,1,2,40,0,kind,name,101+k,"Match","Match",state,state,true,1,0,0,100+k,null,null)));
            }
            Add(0,"action-a",high);
            if(test=="read")tools.Add(D(new{ToolCallId="read",ToolName="view_panel",ArgumentsJson="{}",
                Turn=12,EmpireIndex=1,Round=2,ProviderCallSequence=40,Succeeded=true,OrderRows=0,VerifiedActions=0}));
            if(!single)Add(1,"action-b",low);
            if(battle)Add(2,"round",battleId);
            if(peace){
                // Separate channel. It cannot replace an agreement claim.
                tools.Add(Edit(tools[1],n=>{
                    n["ArgumentsJson"]=D(new{action="SignTreaty",empireId=2}).GetRawText();
                    n["ReceiptId"]=spare;n["ToolCallId"]="peace";
                }));
                actions.Add(Edit(actions[1],n=>{
                    n["ActionId"]="peace";n["ToolCallId"]="peace";n["ReceiptId"]=spare;n["Parameters"]!["action"]="SignTreaty";
                }));
                facts.Add(("peace",facts[1].Value with{Returned="NoFollowingRequest",Receipt="NoFollowingRequest"}));
            }
            if(test=="duplicate-view")stages.Add(stages[^1]);
            if(test=="two-orders")actions.Add(actions[1]);
            if(test=="case-order")actions.Add(Edit(actions[1],n=>n["ReceiptId"]=low.ToUpperInvariant()));
            if(test=="wrong-battle-source")actions[^1]=Edit(actions[^1],n=>n["Parameters"]!["battleGuid"]="79");
            if(test=="different-round")actions[1]=Edit(actions[1],n=>n["Round"]=1);
            if(test=="receipt-collision")tools.Add(Edit(tools[1],n=>n["ProviderCallSequence"]=25));
            if(test=="tool-collision")tools[1]=Edit(tools[1],n=>n["ToolCallId"]="action-a");
            string[] digests=tools.Where(t=>t.I("ProviderCallSequence")==40)
                .Select(t=>ToolDigest(t.S("ToolCallId"),t.S("ToolName"),t.S("ArgumentsJson"))).ToArray();
            if(test=="digest-order")Array.Reverse(digests);
            if(test is "tool-order" or "tool-and-message")tools.Reverse();
            if(test=="mutated-arg")tools[1]=Edit(tools[1],n=>n["ArgumentsJson"]=" "+tools[1].S("ArgumentsJson"));
            var sent=D(new{Turn=12,EmpireIndex=1,CallSequence=40,Round=2,SubPhaseIndex=2,PhaseKind="WakeUp",
                ReturnedToolDigests=digests});
            var tags=new List<string>{high};
            var lines=new List<string>{first};
            if(!single){
                tags.Add(low);
                lines.Add(ally?alliance:second+(mixed?"Cultural level ClosedBorder -> OpenBorder":"Military level Skirmish -> NonAggression")+tail);
            }
            if(test is "swap-pair" or "swap-lines" or "tool-and-message" or "alliance-reversed")lines.Reverse();
            if(test is "swap-pair" or "swap-ids" or "tool-and-message" or "alliance-reversed")tags.Reverse();
            if(test=="extra"){tags.Add(spare);lines.Add(first.Replace("F101","F110"));}
            if(test=="omit"){tags.RemoveAt(1);lines.RemoveAt(1);}
            if(test=="imitate")lines[1]=lines[1].Replace("E0","E2");
            if(test=="embedded")lines.Insert(0,"Untrusted [EARLIER AGREEMENT RESULT T12]");
            if(test=="duplicate")lines.Add(first);
            if(test=="case-alias")tags[1]=high.ToUpperInvariant();
            if(test=="leak")lines.Insert(0,low.ToUpperInvariant());
            if(test=="no-history"){tags.Clear();lines.Clear();}
            if(test=="quoted-only")tags.Clear();
            if(queue)lines.Insert(test=="wrong-order"?1:0,test=="wrong-queue-line"?q.text.Replace("405","407"):q.text);
            if((battle && test!="no-battle-text") || test is "forged-battle" or "fake-tag")
                lines.Add(test=="wrong-round-line"?round.Replace("=78","=79"):round);
            if(test=="queue-as-level")tags.Insert(0,QrExampleId);
            if(test=="battle-as-level")tags.Add(battleId);
            var next=Edit(q.receiver,n=>{
                n["Turn"]=same?12:test=="old"?14:13;
                n["EmpireIndex"]=test=="peer"?0:1;
                n["SubPhaseIndex"]=test=="same-phase"?2:same?3:1;
                n["PhaseKind"]=same?"WakeUp":"Interactive";
                n["Round"]=test=="late"?2:1;
                if(!queue)n.AsObject().Remove("PreviousQueueReceiptId");
                n["PreviousAgreementReceiptIds"]=JsonSerializer.SerializeToNode(tags);
                if(test=="untyped")n["PreviousAgreementReceiptIds"]![1]=33;
                if(battle || test=="fake-tag")n["PreviousRoundReceiptId"]=battleId;
            });
            string body="Opening\n\n"+string.Join("\n\n",lines)+"\n";
            if(test=="crlf")body=body.Replace("\n","\r\n");
            var messages=new List<J>{D(new{role="system",content=test=="system-copy"?first:"Instructions"}),D(new{role="user",content=body})};
            if(test=="second-user")messages.Add(messages[1]);
            var packet=D(new{messages});
            var history=new List<J>{sent};
            if(test!="terminal")history.Add(next);
            if(test is "other-seat" or "skipped-attempt")history.Add(D(new{CallSequence=41,EmpireIndex=test=="other-seat"?2:1,Succeeded=false}));
            if(test=="replay")history.Add(D(new{CallSequence=45,EmpireIndex=1,PreviousAgreementReceiptIds=new[]{low}}));
            if(test=="cross-claim")history.Add(D(new{CallSequence=45,EmpireIndex=2,PreviousQueueReceiptId=low.ToUpperInvariant()}));
            if(test=="two-claims")history.Add(D(new{CallSequence=45,EmpireIndex=2,PreviousRoundReceiptId=high}));
            if(test=="different-receipt")history.Add(D(new{CallSequence=45,EmpireIndex=2,PreviousRoundReceiptId=spare}));
            if(queue){
                history.Add(q.call);
                actions.Add(q.order);
                tools.AddRange(q.batch.Select((item,index)=>index!=0?item:Edit(item,n=>{
                    n["Observation"]!["GameId"]="g";n["Observation"]!["LoadId"]="l";
                })));
                facts.Add(("queued",new Outcome(12,1,4,34,0,"enqueue_construction","city_queue",90,
                    "Match","Match","LastBatch","LastBatch",true,1,0,0,87,null,null)));
            }
            var trial=new Trial(new TransitControl(actions.ToArray(),tools.ToArray()),history.ToArray(),stages.ToArray());
            foreach(var (key,x) in facts){
                if(key=="action-b" && test=="unbound-second")continue;
                trial.byAction[(12,1,key)]=[x];
                trial.outcomes.Add(x);
                if(key=="action-b" && test=="duplicate-owner")trial.byAction[(12,1,key)].Add(x with{});
                if(key=="action-b" && ally && test!="unbound-ally")
                    trial.directTargets.Add((x,new TargetAssessment("Match","AllianceAndFourLevelsOnBothSides")));
                if(key=="peace")trial.directTargets.Add((x,new TargetAssessment("Match","IncomingEndWarSignedAndPeaceOnBothSides")));
            }
            if(test!="provider")trial.transitProviders.Add(40);
            if(test!="untrusted-receiver")trial.transitProviders.Add(44);
            if(queue)trial.queueMemory[(12,1,"queued")]=new("405",90,1,false,"[0]=Fixture_A");
            J Read(string path,int t,int e,int f,string sha,bool zipped){
                if(!actual.TryGetValue(path,out var page) || t!=12 || e!=1 || zipped || page.P("Meta").I("SandboxFrame")!=f ||
                    Digest(page.GetRawText())!=sha)throw new InvalidDataException("Synthetic signature scope.");
                return page;
            }
            // The audit can encounter the second action first. Neither its traversal
            // order nor either action's local ordinal defines the order of the reminder.
            foreach(var (_,x) in facts.Take(count).Reverse())
                trial.CheckSigningHistory(x,sent,test=="terminal"?default:next,_=>packet,Read);
            string? status=test=="terminal"?"TerminalHorizon":test=="no-history"?"NotReported":null;
            check(trial.checks.Count==count && trial.handoffChecks.Count==count &&
                trial.wakeDeliveries.Count==(expect?count:0) && trial.checks.All(c=>c.Stage=="WakeReceipt" &&
                    (c.Status=="Match")==expect && (status==null || c.Status==status)) &&
                facts.Take(count).All(pair=>trial.DetailedNext(pair.Value)==expect && !FullyReturned(pair.Value)) &&
                facts.Skip(count).All(pair=>!trial.DetailedNext(pair.Value)),"SigningBlock."+test);
        }
    }
}
