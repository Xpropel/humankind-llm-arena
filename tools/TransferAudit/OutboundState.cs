using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Only a single fully priced bilateral request. A roll-up, conversion,
    // hidden term, cross-demand or territorial bundle needs another rule.
    sealed record OutboundFact(int Frame,int Peer,int Since,int Created,int Slot,int Grievance,int Observed,string Kind,
        decimal Price,decimal Funds,decimal Mine,decimal Theirs,bool CreatedNow,int Remaining,decimal Preview);
    static bool WholeObject(J x,int n)=>x.ValueKind==JsonValueKind.Object && UniqueKeys(x) && x.EnumerateObject().Count()==n;
    static bool ClaimCommand(ActionWitness w,bool add)
    {
        var t=w.Primary;var p=w.Parameters;var a=w.Args;
        int peer=a.I("empireId");
        if(!SuccessfulOrder(t) || t.S("ActionId")=="" || t.S("ActionType")!=w.Kind || t.S("OrderType")!=w.Order ||
            !WholeObject(p,3) || !WholeObject(a,add?3:2) || peer<0 || peer==w.Seat ||
            p.S("otherEmpireIndex")!=peer.ToString())return false;
        return add ? w.Kind=="grievance_action" && w.Order=="OrderExecuteGrievanceAction" &&
            a.S("action")=="demand" && p.S("action")=="CreateDemand" && a.I("grievanceId")>=0 &&
            p.S("grievanceIndex")==a.I("grievanceId").ToString() :
            w.Kind=="diplomatic_action" && w.Order=="OrderDiplomaticAction" && p.S("action")=="WithdrawDemands" &&
            a.S("action")==p.S("action") && p.S("review").Length==64;
    }
    static string ReviewOutgoing(J x,int seat,int peer,int turn)
    {
        if(x.I("InitiatorEmpireIndex")!=seat || x.I("TargetEmpireIndex")!=peer || x.I("Index")<0 ||
            x.P("IncomingReference").ValueKind!=JsonValueKind.Null)return "";
        string term=string.Join("/",seat,peer,x.I("Index"),x.I("TurnCreated"),x.S("Status"),
            PriceTag(x.P("ConversionGainExact")),FloatTag(x.P("ConversionGain")),x.S("GrievanceType"),x.I("GrievanceCount"),
            x.S("TargetGainType"),x.I("TargetTerritoryIndex"),FloatTag(x.P("MoneyValue")),
            PriceTag(x.P("MoneyValueExact")),x.S("TargetGainParamName"));
        return Digest($"{seat}|{peer}|WithdrawDemands|{turn}|{term.Length}|{term}");
    }

    sealed record ClaimFrame(int Peer,int Since,J Start,J End,J From,J To,J Full,J Empty,decimal Mine,decimal Theirs,decimal Treasury);
    static ClaimFrame? ClaimBoundary(ActionWitness w,bool add)=>OutboundBoundary(w,add,false);
    static ClaimFrame? OutboundBoundary(ActionWitness w,bool add,bool suspended)
    {
        if(suspended && (add || !WarVariant(w)))return null;
        if(!ClaimCommand(w,add))return null;
        int peer=w.Args.I("empireId");
        J a=w.Before.P("Meta"),b=w.After.P("Meta");
        if(w.Seat<0 || w.T<=0 || a.I("SandboxFrame")<0 || a.I("SandboxFrame")>=w.Frame || b.I("SandboxFrame")!=w.Frame ||
            a.P("SeatObservationSequence").D() is not decimal seq || seq<=0 || !(b.P("SeatObservationSequence").D()>seq) ||
            new[]{"GameId","LoadId","BridgeVersion"}.Any(k=>string.IsNullOrWhiteSpace(a.S(k)) || a.S(k)!=b.S(k)) ||
            new[]{a,b}.Any(m=>m.I("EmpireIndex")!=w.Seat || m.I("Turn")!=w.T || !m.B("IsAlive")))return null;
        var x=Peer(w.Before,w.Seat,peer);var y=Peer(w.After,w.Seat,peer);
        int since=x.I("TurnWhenStateBegun");
        if(since<0 || since>w.T || x.P("MyWarSupport").D() is not decimal mine || x.P("TheirWarSupport").D() is not decimal theirs ||
            mine is <0 or >100 || theirs is <0 or >100 ||
            w.Before.P("Economy").P("MoneyStockExact").D() is not decimal treasury ||
            w.After.P("Economy").P("MoneyStockExact").D()!=treasury)return null;
        foreach(bool post in new[]{false,true}){
            var rel=post?y:x;var v=post?w.After:w.Before;var dip=v.P("Diplomacy");var conf=rel.P("Conflict");
            if(!HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
                dip.I("GrievanceViewerEmpireIndex")!=w.Seat || !HasRows(dip,"Grievances") || !HasRows(dip,"Demands") ||
                rel.P("IsAtWar").ValueKind!=JsonValueKind.False || !rel.B("OtherIsAlive") || rel.S("DiplomaticState")!=(suspended?"Alliance":"Peace") ||
                rel.I("TurnWhenStateBegun")!=since || !conf.B("DemandSourcesRead") || conf.P("HasStalled").ValueKind!=JsonValueKind.False ||
                conf.P("MustAnswerEnforcedDemand").ValueKind!=JsonValueKind.False || conf.P("LastRefuserEmpireIndex").ValueKind!=JsonValueKind.Null ||
                conf.S("CrisisStatus")!=(post==add?"OnGoing":"None") ||
                rel.P("ExternalTrade").S("TradeFailureFlags")!=(post==add?"OnGoingCrisis":suspended?SuspendedTrade:"None") ||
                rel.P("MyWarSupport").D()!=mine || rel.P("TheirWarSupport").D()!=theirs)return null;
        }
        var full=(add?w.After:w.Before).P("Diplomacy");var empty=(add?w.Before:w.After).P("Diplomacy");
        return new(peer,since,a,b,x,y,full,empty,mine,theirs,treasury);
    }
    static OutboundFact? OutgoingState(ActionWitness w,bool add)
    {
        if(ClaimBoundary(w,add) is not {} scope)return null;
        var (peer,since,a,b,x,y,full,empty,mine,theirs,treasury)=scope;
        if(full.List("Demands").ToArray() is not [var term] || empty.List("Demands").Any() || term.I("Index")<0 ||
            term.P("IncomingReference").ValueKind!=JsonValueKind.Null || PricedTerm(term,w.Seat,peer,w.T,false) is not {Count:1} fact ||
            fact.Date<since || (add?fact.Date!=w.T:ReviewOutgoing(term,w.Seat,peer,w.T)!=w.Parameters.S("review")) ||
            full.List("Grievances").Where(z=>z.I("LinkedDemandIndex")==term.I("Index")).ToArray() is not [var source])return null;
        int index=source.I("Index"),birth=source.I("TurnCreated");
        bool Grievance(J z)=>index>=0 && z.I("Index")==index && birth>=0 && birth<=fact.Date &&
            z.I("TurnCreated")==birth && z.I("AggrievedEmpireIndex")==w.Seat && z.I("OffenderEmpireIndex")==peer &&
            z.S("GrievanceType")==fact.Kind && z.S("TargetGainType")=="Money" && z.I("TargetTerritoryIndex")==-1 &&
            z.S("TargetGainParamName")=="" && z.P("MoneyValueExact").D()==fact.Money && z.P("MoneyValue").D()==fact.Money &&
            z.P("OverridedByDemand").ValueKind==JsonValueKind.False && z.P("Renounced").ValueKind==JsonValueKind.False &&
            z.B("IsCurrentlyValid") && z.S("Status")=="Active" && z.I("MaxDuration")>0;
        if(!Grievance(source) || full.List("Grievances").Count(z=>z.I("Index")==index)!=1)return null;
        var prior=empty.List("Grievances").Where(z=>z.I("Index")==index).ToArray();
        var rows=full.List("Grievances").ToArray();
        int left=rows.Length-1;decimal delta=0;
        if(add){
            if(index!=w.Args.I("grievanceId") || prior is not [var row] || !Grievance(row) || row.I("LinkedDemandIndex")!=-1 ||
                row.I("MaxDuration")!=source.I("MaxDuration") || row.P("TargetEntityGuid").Value()!=source.P("TargetEntityGuid").Value() ||
                x.List("GrievanceOpportunities").Where(z=>z.I("GrievanceIndex")==index && z.S("Action")=="CreateDemand").ToArray() is not [var offer] ||
                !offer.B("IsAvailable") || offer.S("FailureFlags")!="None" || offer.I("TurnObserved")!=birth || offer.S("GrievanceType")!=fact.Kind ||
                !y.List("AvailableActions").Any(o=>o.S("Action").StartsWith("Propose") && !o.B("IsAvailable") && o.S("FailureFlags").Contains("OwnerHasDemand")) ||
                left<=0 || rows.Count(z=>z.I("AggrievedEmpireIndex")==w.Seat &&
                    z.S("Status")=="Active" && z.I("LinkedDemandIndex")==-1)!=left)return null;
        }else if(prior.Length!=0 || x.List("AvailableActions").Where(z=>z.S("Action")=="WithdrawDemands").ToArray() is not [var cancel] ||
            !cancel.B("IsAvailable") || cancel.S("FailureFlags")!="None" || cancel.P("MyWarSupportGainExact").D() is not decimal gain ||
            gain is <=0 or >100 || cancel.P("MyWarSupportGain").D()!=gain)return null;
        else delta=gain;
        return new(a.I("SandboxFrame"),peer,since,fact.Date,term.I("Index"),index,birth,fact.Kind,fact.Money,treasury,mine,theirs,add,left,delta);
    }
}