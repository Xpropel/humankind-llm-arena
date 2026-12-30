using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    static TargetAssessment DecisionTarget(ActionWitness w,SimulationWitness a,SimulationWitness b)
    {
        if(a.Actual.I("BilateralReadback")!=1 || b.Actual.I("BilateralReadback")!=1)
            return Unread("NoDecisionChannel");
        var p=w.Parameters;
        if(w.Kind=="choose_narrative_event"){
            string id=p.S("eventGuid");var menus=w.Before.P("EventsAndNotifications");
            if(!int.TryParse(p.S("choiceIndex"),out int pick) ||
                !ActiveEvent(menus,w.T,w.Seat,w.Before.P("Meta").S("LoadId"),id,pick))
                return Observed(false,"EventNotOffered");
            var offered=menus.List("PendingNarrativeEvents").Single(x=>x.P("EventGuid").Value()==id);
            return SelectedChoice(a.Actual,b.Actual,id,w.Seat,offered.I("TriggerTurn"),pick,w.T);
        }
        if(!int.TryParse(p.S("otherEmpireIndex"),out int peer) || peer<0 || peer==w.Seat)
            return Observed(false,"DecisionParticipant");
        if(p.S("action")=="IntroduceYourself")return ContactTransition(w,a,b,peer);
        if(p.S("action")=="CounterAgreement")return ObservedCounterTarget(w,a,b);
        if(ClosureCase(w))return ClosureTarget(w,a,b);
        if(p.S("action")=="SignTreaty")return SignedAlliance(w,a,b,peer);
        J Known(SimulationWitness sample,J view){
            var current=sample.Actual.List("Partners").Where(x=>x.I("Peer")==peer).Take(2).ToArray();
            var published=Peer(view,w.Seat,peer);
            return current is [var row] && SameContact(row,published,w.Seat,peer) &&
                row.S("State")==published.S("DiplomaticState")?row:default;
        }
        var first=Known(a,w.Before);var last=Known(b,w.After);
        if(!first.Known() || !last.Known())return Unread("UnresolvedContact");
        if(p.S("action")=="IgnoreAgreement" &&
            (Peer(w.Before,w.Seat,peer).At("PendingAgreementProposition.InitiatorEmpireIndex").D()==w.Seat ||
             first.At("Agreement.Initiator").D()==w.Seat || last.At("Agreement.Initiator").D()==w.Seat))
            return ObservedRefusalTarget(w,a,b,first,last);
        string expected="";
        if(p.S("action")=="SignAgreement"){
            var offer=first.P("Agreement");var shown=Peer(w.Before,w.Seat,peer);
            string topic=offer.S("Category");
            if(topic is not ("Military" or "Economical" or "Cultural" or "Information") ||
                !ActiveTerms(offer,shown.At("Conflict.Agreement"),w.Seat,peer,w.T) ||
                first.P("Levels").S(topic)!=shown.P("CurrentLevels").S(topic) ||
                Peer(w.After,w.Seat,peer).At("Conflict.Agreement").ValueKind!=JsonValueKind.Null ||
                Peer(w.After,w.Seat,peer).P("PendingAgreementProposition").ValueKind!=JsonValueKind.Null ||
                last.P("Levels").S(topic)!=Peer(w.After,w.Seat,peer).P("CurrentLevels").S(topic))
                return Observed(false,"OfferOrLevelNotBound");
            expected=shown.P("NextLevels").S(topic);
        }
        var transition=DiplomaticTarget(p.S("action"),first,last,w.T,w.Seat,peer,expected);
        return p.S("action")=="StallForTime"?ConfirmStall(w,a,b,peer,transition):transition;
    }

    static TargetAssessment SelectedChoice(J first,J last,string id,int seat,int trigger,int pick,int turn)
    {
        var old=Identified(first,"Narrative",id);var applied=Identified(last,"Narrative",id);
        if(!old.Known() || !applied.Known())return Unread("NoRetainedEventPair");
        return Observed(turn>0 && seat>=0 && trigger>=0 && trigger<=turn && pick>=0 && old.I("Viewer")==seat &&
            applied.I("Viewer")==seat && old.P("Choice").D()==-1 && applied.I("Choice")==pick &&
            old.I("Trigger")==trigger && applied.I("Trigger")==trigger,"NarrativeChoiceRecorded");
    }

    static TargetAssessment ObservedRefusalTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,J old,J now){
        if(ReadReturnedRefusal(w) is not {} c ||
            !WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame))
            return Unread("NoReviewedRefusal");
        bool Side(J row,J view,SimulationWitness sample){
            var shown=Peer(view,w.Seat,c.Peer);var offer=row.P("Agreement");
            return sample.Snapshot.I("BilateralReadback")==1 && sample.Actual.I("BilateralReadback")==1 &&
                SameContact(row,shown,w.Seat,c.Peer) && row.S("State")==shown.S("DiplomaticState") &&
                row.P("Levels").S(c.Category)==c.Level && row.I("Updated")>=0 &&
                row.I("Updated")<=sample.Actual.I("Frame") &&
                ActiveTerms(offer,shown.At("Conflict.Agreement"),w.Seat,c.Peer,w.T,true) &&
                offer.P("Bribe").D() is decimal raw && raw>=0 && raw<=int.MaxValue && decimal.Truncate(raw)==raw &&
                raw==c.Price*sample.Scale;
        }
        if(!Side(old,w.Before,a) || !Side(now,w.After,b) || now.I("Updated")<=old.I("Updated") ||
            now.I("Updated")<=a.Frame || a.Scale!=w.Before.P("Economy").I("FixedPointScale"))
            return Observed(false,"RefusalOrPriceNotBound");
        return DiplomaticTarget("IgnoreAgreement",old,now,w.T,w.Seat,c.Peer);
    }
    static TargetAssessment DiplomaticTarget(string op,J old,J now,int turn,int seat,int peer,string expectedLevel="")
    {
        if(turn<=0 || seat<0 || peer<0 || seat==peer || new[]{old,now}.Any(x=>
            x.I("Peer")!=peer || x.I("Viewer")!=seat || x.S("State")==""))
            return Observed(false,"MismatchedContact");
        bool Proposal(J row,string status,int sender,int receiver,int date,string category)=>
            row.I("Initiator")==sender && row.I("Signer")==receiver && row.S("Status")==status &&
            row.S("Category")==category && category is not ("" or "None") && row.I("Turn")==date && date>=0 && date<=turn;
        if(op is "DeclareFormalWar" or "DeclareSurpriseWar")
            return Observed(old.S("State")!="War" && now.S("State")=="War" && now.At("War.Turn").D()==turn &&
                now.At("War.Initiator").D()==seat && now.I("Since")==turn,"WarAndInitiator");
        if(op=="DeclareEndOfAlliance")
            return Observed(old.S("State")=="Alliance" && now.S("State")=="Peace" && now.I("Since")==turn,"AllianceToPeace");
        if(op=="StallForTime")
            return old.P("Stalled").ValueKind==JsonValueKind.False && now.B("Stalled")
                ?new("ContextOnly","StallFlagWithoutClaimRows"):Observed(false,"StallFlag");
        bool offer=op is "ProposeAllianceTreaty" or "ProposeEndWarTreaty" or "ProposeEndCrisisTreaty" or
            "ProposeEndRebellionTreaty" or "ProposeMilitaryAgreement" or "ProposeEconomicalAgreement" or
            "ProposeInformationAgreement" or "ProposeCulturalAgreement";
        string kind=op.EndsWith("Treaty",StringComparison.Ordinal)?"Treaty":"Agreement";
        var before=old.P(kind);var after=now.P(kind);
        if(offer){
            string category=op["Propose".Length..^kind.Length];
            return Observed(before.ValueKind!=JsonValueKind.Undefined && before.S("Status") is not ("Proposed" or "Countered") &&
                Proposal(after,"Proposed",seat,peer,turn,category),"TermsProposed");
        }
        if(op is not ("SignAgreement" or "IgnoreAgreement" or "InsultAgreement" or "IgnoreTreaty" or "InsultTreaty"))
            return new("OutsideScope","NoDirectDiplomaticRule");
        string topic=before.S("Category"),status=before.S("Status");
        int date=before.I("Turn");
        bool returnedToInitiator=status=="Countered" && before.I("Initiator")==seat;
        if(status is not ("Proposed" or "Countered") || !Proposal(before,status,returnedToInitiator?seat:peer,seat,date,topic))
            return Observed(false,"NoIncomingTerms");
        if(op=="SignAgreement"){
            string was=old.P("Levels").S(topic),actual=now.P("Levels").S(topic);
            if(expectedLevel=="")return new("ContextOnly","NoOfferedNextLevel");
            return Observed(was!="" && actual==expectedLevel && was!=actual && after.ValueKind==JsonValueKind.Null,
                "TermsSignedAndLevelChanged");
        }
        int proposer=op=="IgnoreAgreement" && returnedToInitiator ? seat : peer;
        bool reply=Proposal(after,op.StartsWith("Insult",StringComparison.Ordinal)?"Insulted":"Refused",proposer,seat,date,topic);
        return Observed(reply,"TermsDeclined");
    }
}
