using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // This channel exists only in later observers. Each seat separately samples
    // the notices it received and its own sent demands for confirmed contacts.
    // The player has no access to this operator-side comparison.
    static int PersonalVersion(J row)
    {
        if(row.P("PersonalReadback").ValueKind==JsonValueKind.Undefined &&
            row.P("NaturalSiteReadback").ValueKind==JsonValueKind.Undefined)return 0;
        if(row.I("DetailSchema")!=3 || row.I("PersonalReadback")!=1 || row.I("NaturalSiteReadback")!=1 ||
            row.S("Phase") is not ("Update" or "LateUpdate"))return -1;
        foreach(var s in row.List("Seats")){
            if(s.I("NaturalSiteReadback")!=1 || s.P("NaturalSites").ValueKind is not (JsonValueKind.Array or JsonValueKind.Null))return -1;
            var sim=s.P("Simulation");
            if(!sim.Known())continue;
            if(sim.I("Seat")!=s.I("Seat") || sim.I("PersonalReadback")!=1 ||
                sim.P("Aftermath").ValueKind is not (JsonValueKind.Array or JsonValueKind.Null) ||
                sim.P("OutgoingDemands").ValueKind is not (JsonValueKind.Array or JsonValueKind.Null))return -1;
        }
        return 1;
    }

    // Only match fully specified monetary terms. A territorial grant requires
    // separate evidence for the selected territory. Keep it outside this metric.
    sealed record ClaimFacts(int Date,string Kind,int Count,decimal Money);
    static ClaimFacts? PricedTerm(J item,int sender,int viewer,int turn,bool engine)
    {
        if(sender<0 || viewer<0 || sender==viewer || turn<=0 ||
            item.I(engine?"Viewer":"InitiatorEmpireIndex")!=sender ||
            item.I(engine?"Target":"TargetEmpireIndex")!=viewer ||
            item.S(engine?"Gain":"TargetGainType")!="Money")return null;
        if(engine?!item.B("Active") || !item.B("Valid"):item.S("Status")!="Valid" ||
            item.I("TargetTerritoryIndex")!=-1 || item.P("MoneyValue").D()!=item.P("MoneyValueExact").D() ||
            item.P("ConversionGain").Known() || item.P("ConversionGainExact").Known() ||
            !string.IsNullOrEmpty(item.S("TargetGainParamName")))return null;
        int date=item.I(engine?"Created":"TurnCreated"),count=item.I(engine?"Count":"GrievanceCount");
        string kind=item.S(engine?"Kind":"GrievanceType");
        var amount=item.P(engine?"Money":"MoneyValueExact").D();
        if(date<0 || date>turn || count<0 || string.IsNullOrWhiteSpace(kind) || amount is null or <0 or >int.MaxValue ||
            decimal.Truncate(amount.Value)!=amount.Value)return null;
        return new(date,kind,count,amount.Value);
    }

    static string VerifyRetainedTerms(J[] incoming,J[] outgoing,int peer,int seat,int turn)
    {
        if(incoming.Length==0)return "Unavailable";
        var observed=incoming.Select(x=>PricedTerm(x,peer,seat,turn,false)).ToArray();
        if(observed.Any(x=>x==null) || observed.Distinct().Count()!=observed.Length)return "ContextOnly";
        var native=outgoing.Select(x=>PricedTerm(x,peer,seat,turn,true)).ToArray();
        return native.Length==observed.Length && !native.Any(x=>x==null) && native.Distinct().Count()==native.Length &&
            observed.All(native.Contains)?"Match":"Mismatch";
    }

    // TermReadback=1 includes the native validator's decision for money.
    // The pool's stored Validity bit is also retained. It can be false on
    // an active allocated slot that the game explicitly validates as payable.
    sealed record RetainedMoney(ClaimFacts Facts,int Slot,bool Stored);
    static RetainedMoney? PublishedRetainedMoney(J item,int sender,int viewer,int turn)
    {
        if(item.ValueKind!=JsonValueKind.Object || !UniqueKeys(item) || sender<0 || viewer<0 || sender==viewer || turn<=0 ||
           item.P("Viewer").D()!=sender || item.P("Target").D()!=viewer || item.S("Gain")!="Money" ||
           item.P("Active").ValueKind!=JsonValueKind.True || item.I("Slot")<0 ||
           item.P("StoredValidity").ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
           item.P("Valid").ValueKind!=item.P("StoredValidity").ValueKind ||
           item.P("EffectiveMoneyValidity").ValueKind!=JsonValueKind.True ||
           item.I("Created")<0 || item.I("Created")>turn || item.I("Count")<1 ||
           string.IsNullOrWhiteSpace(item.S("Kind")) || item.P("Money").D() is not decimal money ||
           money<=0 || money>int.MaxValue || money!=decimal.Truncate(money))return null;
        return new(new(item.I("Created"),item.S("Kind"),item.I("Count"),money),item.I("Slot"),item.B("Valid"));
    }

    static TargetAssessment ConfirmStall(ActionWitness w,SimulationWitness a,SimulationWitness b,int peer,TargetAssessment transition)
    {
        if(transition.State!="ContextOnly" || transition.Evidence!="StallFlagWithoutClaimRows" ||
           a.Snapshot.I("PersonalReadback")!=1 || b.Snapshot.I("PersonalReadback")!=1)return transition;
        if(w.Order!="OrderDiplomaticAction" || w.Parameters.S("review").Length!=64)return Unread("UnboundStall");
        RetainedMoney? publication=null;int publishedReads=0;
        (string Status,string? Hash) Read(J player,SimulationWitness stamp)
        {
            var conflict=Peer(player,w.Seat,peer).P("Conflict");
            if(!conflict.B("DemandSourcesRead") || !HasRows(player.P("Diplomacy"),"Demands"))return ("Unavailable",null);
            var shown=player.P("Diplomacy").List("Demands").Where(x=>x.I("InitiatorEmpireIndex")==peer &&
                x.I("TargetEmpireIndex")==w.Seat).ToArray();
            if(ResponseReview(shown,w.Seat,peer,w.T,"StallForTime")!=w.Parameters.S("review"))return ("Mismatch",null);
            var others=stamp.Snapshot.List("Seats").Where(x=>x.I("Seat")==peer).ToArray();
            if(others is not [var owner])return ("Unavailable",null);
            var sim=owner.P("Simulation");
            if(sim.I("PersonalReadback")!=1 || sim.I("Seat")!=peer || !PublishedAt(sim.I("Frame"),stamp.Frame) ||
                !HasRows(sim,"OutgoingDemands") || !HasRows(sim,"Partners") ||
                sim.List("Partners").Count(z=>z.I("Viewer")==peer && z.I("Peer")==w.Seat)!=1)return ("Unavailable",null);
            var sent=sim.List("OutgoingDemands").Where(x=>x.I("Target")==w.Seat).ToArray();
            bool versioned=stamp.Snapshot.P("TermReadback").ValueKind!=JsonValueKind.Undefined ||
                sim.P("TermReadback").ValueKind!=JsonValueKind.Undefined ||
                sent.Any(x=>new[]{"Slot","StoredValidity","EffectiveMoneyValidity"}.Any(k=>x.P(k).ValueKind!=JsonValueKind.Undefined));
            if(versioned && shown.Length>0 && shown.All(x=>x.S("TargetGainType")=="Money")){
                if(stamp.Snapshot.I("TermReadback")!=1 || sim.I("TermReadback")!=1 ||
                   stamp.Actual.I("TermReadback")!=1)return ("Unavailable",null);
                if(shown.Length!=1)return ("ContextOnly",null);
                if(sent.Length!=1)return ("Mismatch",null);
                var native=PublishedRetainedMoney(sent[0],peer,w.Seat,w.T);
                if(native==null)return (sent[0].P("EffectiveMoneyValidity").Known()?"Mismatch":"Unavailable",null);
                if(PricedTerm(shown[0],peer,w.Seat,w.T,false) is not {} expected)return ("ContextOnly",null);
                if(expected!=native.Facts || sim.List("OutgoingDemands").Count(z=>z.I("Slot")==native.Slot)!=1)
                    return ("Mismatch",null);
                if(publication==null)publication=native;
                else if(publication!=native)return ("Mismatch",null);
                publishedReads++;
                return ("Published",Digest(JsonSerializer.Serialize(sent)));
            }

            string status=VerifyRetainedTerms(shown,sent,peer,w.Seat,w.T);
            return (status,status=="Match"?Digest(JsonSerializer.Serialize(sent)):null);
        }
        var old=Read(w.Before,a);var now=Read(w.After,b);
        if(old.Status=="Mismatch" || now.Status=="Mismatch")return Observed(false,"StallDemandDifference");
        if(old.Status=="Published" && now.Status=="Published" && publishedReads==2 && publication!=null)
            return new("Match",publication.Stored?"SameActiveMoneyTermsAndPublishedValidity":"SameActiveMoneyTermsDespiteStoredFlag",
                PeerBefore:old.Hash,PeerAfter:now.Hash);
        if(old.Status=="ContextOnly" && now.Status=="ContextOnly" && CompleteStallInbox(w,a,b,peer) is {} sameInbox)
            return sameInbox;
        if(old.Status=="ContextOnly" && now.Status=="ContextOnly" && ConversionTransition(w,a,b,true) is {} retained)
            return retained;
        if(old.Status=="ContextOnly" && now.Status=="ContextOnly" && RetainedLandKind(w,a,b,peer))
            return new("ContextOnly","StallAndSamePublicLandClaimNoNativeRegion");
        if(old.Status!="Match" || now.Status!="Match")return new("ContextOnly","StallTermsUnconfirmed");
        return new("Match","StallWithSameMoneyTerms",PeerBefore:old.Hash,PeerAfter:now.Hash);
    }
}
