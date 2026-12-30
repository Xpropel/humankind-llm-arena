using System.Text.Json;
using System.Text;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Rebuild a bilateral command's public review from the command owner's
    // actual pre-action view. No access to another seat's proposal history.
    static string PriceTag(J n)=>n.D() is decimal d?Number(d):"?";
    static string FloatTag(J n)=>n.D() is not decimal d?"?":d==0?"00000000":BitConverter.SingleToInt32Bits((float)d).ToString("X8");
    static string TermReview(J offer,bool agreement,int owner,int peer)
    {
        string category=offer.S(agreement?"Category":"TreatyType"),state=offer.S(agreement?"Status":"PropositionStatus");
        int from=offer.I("InitiatorEmpireIndex"),signer=offer.I("SignerEmpireIndex"),turn=offer.I("TurnProposed");
        if(state is not ("Proposed" or "Countered") || string.IsNullOrWhiteSpace(category) || category=="None" ||
            owner<0 || peer<0 || owner==peer || signer!=owner || turn<0 ||
            (from!=peer && !(state=="Countered" && from==owner)))return "";
        return Digest(string.Join("|",owner,peer,category,state,from,signer,turn,FloatTag(offer.P("Bribe")),PriceTag(offer.P("BribeExact"))));
    }

    static string ResponseReview(J[] rows,int owner,int peer,int turn,string action)
    {
        if(rows.Length==0 || rows.Select(r=>r.I("Index")).Distinct().Count()!=rows.Length)return "";
        var id=new StringBuilder($"{owner}|{peer}|{action}|{turn}");
        foreach(var claim in rows.OrderBy(x=>x.I("Index"))){
            if(claim.I("TargetEmpireIndex")!=owner || claim.I("InitiatorEmpireIndex")!=peer ||
                claim.I("TurnCreated")<0 || claim.I("TurnCreated")>turn || claim.I("Index")<0 || claim.S("IncomingReference").Length!=64)return "";
            string row=string.Join("/",peer,owner,claim.I("Index"),claim.I("TurnCreated"),claim.S("Status"),
                PriceTag(claim.P("ConversionGainExact")),FloatTag(claim.P("ConversionGain")),claim.S("GrievanceType"),claim.I("GrievanceCount"),
                claim.S("TargetGainType"),claim.I("TargetTerritoryIndex"),FloatTag(claim.P("MoneyValue")),
                PriceTag(claim.P("MoneyValueExact")),claim.S("TargetGainParamName"));
            id.Append('|').Append(row.Length).Append('|').Append(row).Append('|').Append(claim.S("IncomingReference"));
        }
        return Digest(id.ToString());
    }

    static J Peer(J view,int owner,int peer)
    {
        var r=view.P("Diplomacy").List("MajorRelations").Where(x=>x.I("OtherEmpireIndex")==peer).ToArray();
        if(owner==peer || owner<0 || peer<0 || view.P("Meta").I("EmpireIndex")!=owner || r.Length!=1)return default;
        var conf=r[0].P("Conflict");
        if(conf.I("ViewerEmpireIndex")!=owner || conf.I("PartnerEmpireIndex")!=peer || r[0].S("DiplomaticState")=="")return default;
        return r[0];
    }

    static bool SentProposal(J x,bool agreement,string category,int sender,int receiver,int turn,string status="Proposed")=>
        x.S(agreement?"Category":"TreatyType")==category && x.S(agreement?"Status":"PropositionStatus")==status &&
        x.I("InitiatorEmpireIndex")==sender && x.I("SignerEmpireIndex")==receiver && x.I("TurnProposed")==turn;

    static string RefusalDetail(ReviewedCounter c){
        string category=c.Category,level=c.Level;
        return $" Your embassy shows the returned {category} counteroffer as Refused. The current agreement remains {level}. This record does not confirm a payment.";
    }

    static ReviewedCounter? ReadReturnedRefusal(ActionWitness w){
        int peer=w.Args.I("empireId"),me=w.Seat;
        if(!TermsInputs(w,peer,out var x,out var y) || w.Kind!="diplomatic_action" ||
            !PositiveId(w.Before.At("Meta.EmpireGuid").Value()) || w.Before.At("Meta.EmpireGuid").Value()!=w.After.At("Meta.EmpireGuid").Value() ||
            Stamp(w.Before.P("Meta"),"CapturedAtUtc") is not {} firstStamp ||
            Stamp(w.After.P("Meta"),"CapturedAtUtc") is not {} lastStamp || lastStamp<=firstStamp ||
            w.Parameters.S("action")!="IgnoreAgreement" || w.Args.S("action")!="IgnoreAgreement" ||
            w.Parameters.EnumerateObject().Count()!=3 || w.Args.EnumerateObject().Count()!=2 ||
            x.S("DiplomaticState") is not ("Peace" or "Alliance") || x.S("DiplomaticState")!=y.S("DiplomaticState") ||
            x.List("AvailableActions").Where(o=>o.S("Action")=="IgnoreAgreement").ToArray() is not [var can] ||
            !can.B("IsAvailable") || !can.B("CanAfford") || can.S("FailureFlags") is not ("" or "None") ||
            y.P("PendingAgreementProposition").ValueKind!=JsonValueKind.Null)return null;
        var old=x.P("PendingAgreementProposition");string topic=old.S("Category");
        int date=old.I("TurnProposed");string level=x.P("CurrentLevels").S(topic);
        string review=w.Parameters.S("review");
        if(topic is not ("Economical" or "Cultural" or "Information" or "Military") ||
            date<0 || date>w.T || old.P("BribeExact").D() is not decimal price || price<0 || price>int.MaxValue ||
            price*w.Before.P("Economy").I("FixedPointScale")>=int.MaxValue ||
            decimal.Truncate(price*w.Before.P("Economy").I("FixedPointScale"))!=price*w.Before.P("Economy").I("FixedPointScale") ||
            level is "" or "Unknown" || level!=y.P("CurrentLevels").S(topic) || review.Length!=64 ||
            review!=TermReview(old,true,me,peer) || review!=TermReview(x.At("Conflict.Agreement"),true,me,peer))return null;
        bool Bound(J item,string status)=>SentProposal(item,true,topic,me,me,date,status) &&
            item.P("BribeExact").D()==price && item.P("Bribe").D() is decimal rounded &&
            (float)rounded==(float)price && item.P("TurnRefused").ValueKind==JsonValueKind.Null;
        return Bound(old,"Countered") && Bound(x.At("Conflict.Agreement"),"Countered") &&
            Bound(y.At("Conflict.Agreement"),"Refused")?new(peer,topic,level,date,price):null;
    }
    void CheckDiplomatic(ActionWitness w,J tool,J pre,J post,J orderRow=default,int receiver=0)
    {
        var(t,e,phase,r,frame,kind,order,p,arg,b,f,body,delivery)=w;
        void Proof(string what,bool okay)=>CheckValue("GameEffect",t,e,r,frame,"diplomacy."+what,"true",okay?"true":"false");
        void Reply(string what,bool okay)=>CheckValue("FeedbackFacts",t,e,r,frame,"diplomacy."+what,"shown",okay?"shown":"",delivery);
        int peer=arg.I("empireId");
        string op=p.S("action");
        if(delivery=="LastBatch" && op=="ProposeInformationAgreement" && pre.S("Stage")=="pre_action" &&
            post.S("Stage")=="post_settle" && pre.S("ActionId")==w.Primary.S("ActionId") &&
            post.S("ActionId")==w.Primary.S("ActionId"))NoteClosingInformation(w,tool,orderRow);
        Proof("Intent",peer>=0 && peer!=e && p.S("otherEmpireIndex")==peer.ToString() && op==arg.S("action") && op!="");
        var old=Peer(b,e,peer);var now=Peer(f,e,peer);
        Proof("Participants",old.Known() && now.Known());
        if(!old.Known() || !now.Known())return;
        J before=old.P("Conflict"),after=now.P("Conflict");
        string was=old.S("DiplomaticState"),state=now.S("DiplomaticState");
        string head=$"SUCCESS: Confirmed {op} with E{peer}. State {was} -> {state}.";
        string content=ActionBody(body,b,f,e);
        if(content!=body && body.StartsWith(Notice,StringComparison.Ordinal))
            CheckValue("AlertSeparation",t,e,r,frame,"Diplomacy","isolated",content.Length>0?"isolated":"",delivery??(content.Length==0?"UnboundAlert":null));
        string line=content.Split('\n',2)[0].TrimEnd('\r');
        if(BoundDiplomaticInbox(w,orderRow,tool,pre,post,receiver) is {} reply)line=reply;
        if(ClosureCase(w)){CheckClosure(w);return;}
        if(IsAgreementReduction(w)){CheckReduction(w,orderRow,tool);return;}
        var treaties=old.List("PendingTreatyPropositions").ToArray();
        var pending=now.List("PendingTreatyPropositions").ToArray();
        bool hasLists=old.P("PendingTreatyPropositions").ValueKind==JsonValueKind.Array &&
            now.P("PendingTreatyPropositions").ValueKind==JsonValueKind.Array;
        var previous=old.P("PendingAgreementProposition");var current=now.P("PendingAgreementProposition");
        switch(op){
            case "IntroduceYourself":
                bool introduction=MeetingTransition(w,peer);
                CheckValue("GameEffect",t,e,r,frame,"diplomacy.Meeting","bound",introduction?"bound":"",
                    introduction?null:"IncompleteContactTransition");
                if(!introduction)return;
                string names=MeetingSuffix(now,peer);
                CheckValue("MeetingFeedback",t,e,r,frame,"Terms","present",line==head+names?"present":"",
                    delivery??(line==head?"TransitionOnly":null));
                if(line!=head)head+=names;
                break;
            case "DeclareEndOfAlliance":
                Proof("EndAlliance",was=="Alliance" && state=="Peace" && now.I("TurnWhenStateBegun")==t);
                break;
            case "DeclareFormalWar":case "DeclareSurpriseWar":
                Proof("War",was!="War" && state=="War" && old.P("IsAtWar").ValueKind==JsonValueKind.False &&
                    now.B("IsAtWar") && now.I("WarStartingTurn")==t && now.I("WarInitiatorEmpireIndex")==e);
                head+=$" War began on T{t}. Your support {old.P("MyWarSupport").Value()} -> {now.P("MyWarSupport").Value()}.";
                break;
            case "ProposeAllianceTreaty":case "ProposeEndWarTreaty":case "ProposeEndCrisisTreaty":case "ProposeEndRebellionTreaty":
                string treaty=op["Propose".Length..^"Treaty".Length];
                Proof("ProposedTreaty",hasLists && treaties.Length==0 && pending.Length==1 &&
                    SentProposal(pending[0],false,treaty,e,peer,t) && SentProposal(after.P("Treaty"),true,treaty,e,peer,t) &&
                    before.At("Treaty.Status").Value() is not ("Proposed" or "Countered"));
                head+=" Your proposal is awaiting their reply.";break;
            case "ProposeMilitaryAgreement":case "ProposeEconomicalAgreement":case "ProposeInformationAgreement":case "ProposeCulturalAgreement":
                string category=op["Propose".Length..^"Agreement".Length];
                Proof("ProposedAgreement",previous.ValueKind==JsonValueKind.Null && SentProposal(current,true,category,e,peer,t) &&
                    SentProposal(after.P("Agreement"),true,category,e,peer,t) &&
                    before.At("Agreement.Status").Value() is not ("Proposed" or "Countered"));
                head+=" Your proposal is awaiting their reply.";
                var level=ProposedTerms(old,now,op,e,peer,t);
                if(level!=""){
                    CheckValue("AgreementFeedback",t,e,r,frame,"CurrentAndProposed","terms",line==head+level?"terms":"",
                        delivery??(line==head?"ReceiptOnly":null));
                    if(line!=head)head+=level;
                }
                break;
            case "SignTreaty" when treaties is [var terms] && terms.S("TreatyType")=="Alliance":
                bool bound=AllianceOffer(w,peer);
                Proof("SignedAlliance",bound);
                string report=AllianceText(w,peer);
                CheckValue("AllianceFeedback",t,e,r,frame,"SimultaneousChanges","terms",
                    bound && line==head+report?"terms":"",delivery??(line==head?"TransitionOnly":null));
                if(line!=head)head+=report;
                break;
            case "IgnoreTreaty":case "InsultTreaty":
                string last=op=="IgnoreTreaty"?"Refused":"Insulted";
                bool rejected=hasLists && treaties.Length==1 && pending.Length==0 && treaties[0].I("TurnProposed")<=t &&
                    p.S("review").Length==64 && p.S("review")==TermReview(treaties[0],false,e,peer) &&
                    TermReview(before.P("Treaty"),true,e,peer)==p.S("review") &&
                    SentProposal(after.P("Treaty"),true,treaties[0].S("TreatyType"),peer,e,treaties[0].I("TurnProposed"),last);
                Proof("ClosedTreaty",rejected);break;
            case "CounterAgreement":CheckObservedCounter(w);return;
            case "SignAgreement":case "IgnoreAgreement":case "InsultAgreement":
                string kindA=previous.S("Category");
                Proof("ReviewAgreement",previous.I("TurnProposed")<=t && p.S("review").Length==64 &&
                    p.S("review")==TermReview(previous,true,e,peer) && p.S("review")==TermReview(before.P("Agreement"),true,e,peer) &&
                    current.ValueKind==JsonValueKind.Null);
                if(op=="SignAgreement"){
                    string start=old.P("CurrentLevels").S(kindA),end=now.P("CurrentLevels").S(kindA);
                    Proof("Agreement",start!="" && end!="" && start!=end && end==old.P("NextLevels").S(kindA) &&
                        after.P("Agreement").ValueKind==JsonValueKind.Null);
                    head+=$" {kindA} agreement {start} -> {end}.";
                }else if(op=="IgnoreAgreement" && previous.I("InitiatorEmpireIndex")==e){
                    var refused=ReadReturnedRefusal(w);
                    Proof("DeclinedAgreement",refused!=null);
                    if(refused!=null){
                        string complete=head+RefusalDetail(refused);
                        CheckValue("FeedbackFacts",t,e,r,frame,"diplomacy.ReturnedRefusal","shown",
                            line==complete?"shown":"",delivery??(line==head?"ReceiptOnly":null));
                        if(line==complete)head=complete;
                    }
                }else Proof("DeclinedAgreement",SentProposal(after.P("Agreement"),true,kindA,peer,e,
                    previous.I("TurnProposed"),op=="IgnoreAgreement"?"Refused":"Insulted"));
                break;
            case "WithdrawDemands":CheckOutbound(w,false);return;
            case "RefuseDemands":CheckRefusedMoneyBundle(w,orderRow,tool,pre,post);return;
            case "StallForTime":
                J[] Claims(J v)=>v.P("Diplomacy").List("Demands").Where(x=>x.I("InitiatorEmpireIndex")==peer &&
                    x.I("TargetEmpireIndex")==e).ToArray();
                var claims=Claims(b);var remaining=Claims(f);
                Proof("Stall",before.P("HasStalled").ValueKind==JsonValueKind.False && after.B("HasStalled") &&
                    before.B("DemandSourcesRead") && after.B("DemandSourcesRead"));
                Proof("DemandsRetained",p.S("review").Length==64 && p.S("review")==ResponseReview(claims,e,peer,t,op) &&
                    p.S("review")==ResponseReview(remaining,e,peer,t,op));
                Reply("Stall",line.StartsWith($"SUCCESS: Diplomatic action `{op}` with Empire #{peer}. StallForTime confirmed for [",StringComparison.Ordinal));
                foreach(var claim in claims)
                    Reply("Demand"+claim.I("Index"),LandOrHistoricalStatus(w,claim,peer,line));
                return;
            default:CheckValue("GameEffect",t,e,r,frame,"diplomacy."+op,"","","Unhandled");return;
        }
        bool signedNotice=op=="SignAgreement" && (tool.At("Delivery.OrderText").ValueKind!=JsonValueKind.Undefined ||
            body.StartsWith(PlayerInboxBanner,StringComparison.Ordinal));
        Reply("Transition",signedNotice?SignedWithNotice(w,tool,pre,post,head):line==head);
    }
}
