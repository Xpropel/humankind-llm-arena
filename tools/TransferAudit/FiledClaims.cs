using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;
internal sealed partial class Trial
{
    // Slot identity is local to the sender. Incoming terms use a different ID
    // space. A new outgoing claim says nothing about acceptance or payment.
    sealed record FiledTerm(int Slot,int Target,int Created,string Kind,string Gain,int Region);
    sealed record FiledClaim(int Frame,int Source,int Born,int Scale,string Relation,int Since,decimal Balance,
        decimal Support,decimal Other,int Available,int Linked,int OtherRows,bool Locked,string Initially,
        FiledTerm Added,FiledTerm[] Previous);

    static bool PublicDemand(ActionWitness w)=>w.Kind=="grievance_action" && w.Parameters.S("action")=="CreateDemand" &&
        w.Before.P("Diplomacy").List("Grievances").Any(g=>g.I("Index")==w.Args.I("grievanceId") &&
            g.S("TargetGainType") is "Territory" or "DiplomaticAction");

    static bool SimpleGain(string kind,string gain,int area)=>gain switch{
        "Territory"=>kind=="UnderMyInfluence" && area>=0,
        "DiplomaticAction"=>kind=="NotJoiningWar" && area==-1,
        _=>false
    };

    static bool NoPayment(J x)=>x.P("TargetGainParamName").ValueKind==JsonValueKind.String && x.S("TargetGainParamName")=="" &&
        x.P("MoneyValue").ValueKind==JsonValueKind.Null && x.P("MoneyValueExact").ValueKind==JsonValueKind.Null;

    static FiledTerm[]? ReadOwnTerms(J diplomacy,int owner,int turn,bool refused=false)
    {
        if(!HasRows(diplomacy,"Demands"))return null;
        var found=new Dictionary<int,FiledTerm>();
        foreach(var x in diplomacy.List("Demands")){
            var source=x.I("InitiatorEmpireIndex");int peer=x.I("TargetEmpireIndex");
            if(source<0 || peer<0 || source==peer || source!=owner && peer!=owner)return null;
            if(source!=owner)continue;
            var item=new FiledTerm(x.I("Index"),peer,x.I("TurnCreated"),x.S("GrievanceType"),
                x.S("TargetGainType"),x.I("TargetTerritoryIndex"));
            if(item.Slot<0 || item.Created<0 || item.Created>turn || x.I("GrievanceCount")!=1 ||
               x.P("TargetTerritoryIndex").ValueKind!=JsonValueKind.Number || !NoPayment(x) ||
               x.P("ConversionGain").ValueKind!=JsonValueKind.Null || x.P("ConversionGainExact").ValueKind!=JsonValueKind.Null ||
               x.P("IncomingReference").ValueKind!=JsonValueKind.Null || x.S("Status")!="Valid" ||
               !(refused?item is {Kind:"RefusedMyAgreement",Gain:"DiplomaticAction",Region:-1}:SimpleGain(item.Kind,item.Gain,item.Region)) ||
               !found.TryAdd(item.Slot,item))return null;
        }
        return found.Values.OrderBy(x=>x.Slot).ToArray();
    }

    static FiledClaim? ReadFiledClaim(ActionWitness w,bool refused=false)=>ReadFilingState(w,refused,false);
    static FiledClaim? ReadFilingState(ActionWitness w,bool refused,bool suspended)
    {
        if(suspended && (refused || !WarVariant(w)))return null;
        if(!ClaimCommand(w,true) || w.T<1 || w.Seat<0)return null;
        var pre=w.Before;var post=w.After;
        var a=pre.P("Meta");var b=post.P("Meta");
        int partner=w.Args.I("empireId"),id=w.Args.I("grievanceId"),frame=a.I("SandboxFrame");
        if(frame<0 || frame>=w.Frame || b.I("SandboxFrame")!=w.Frame ||
           new[]{"GameId","LoadId"}.Any(k=>string.IsNullOrWhiteSpace(a.S(k)) || a.S(k)!=b.S(k)) ||
           new[]{a,b}.Any(m=>m.I("Turn")!=w.T || m.I("EmpireIndex")!=w.Seat || m.S("BridgeVersion")!="0.6.20" ||
              m.P("WorldSeed").Known() || !m.B("IsAlive")) ||
           a.P("SeatObservationSequence").ValueKind!=JsonValueKind.Number || !a.P("SeatObservationSequence").TryGetInt64(out long first) || first<1 ||
           b.P("SeatObservationSequence").ValueKind!=JsonValueKind.Number || !b.P("SeatObservationSequence").TryGetInt64(out long last) || last<=first ||
           Stamp(a,"CapturedAtUtc") is not {} low || !(Stamp(b,"CapturedAtUtc")>low))return null;
        J before=pre.P("Diplomacy"),after=post.P("Diplomacy");
        J x=Peer(pre,w.Seat,partner),y=Peer(post,w.Seat,partner);
        int since=x.I("TurnWhenStateBegun"),scale=pre.P("Economy").I("FixedPointScale");
        if(scale<=0 || since<0 || since>w.T || x.S("DiplomaticState") is not ("Peace" or "Alliance") ||
            x.P("MyWarSupport").D() is not decimal mine || x.P("TheirWarSupport").D() is not decimal other ||
            mine is <0 or >100 || other is <0 or >100 ||
            !Price39(pre.P("Economy"),"MoneyStock",out var money))return null;
        foreach(var v in new[]{pre,post}){
            var link=Peer(v,w.Seat,partner);var conflict=link.P("Conflict");
            var local=v.P("Diplomacy");var e=v.P("Economy");
            string status=conflict.S("CrisisStatus");
            if(!HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() || !HasRows(local,"Grievances") ||
               local.I("GrievanceViewerEmpireIndex")!=w.Seat || !link.B("OtherIsAlive") || link.S("DiplomaticState")!=x.S("DiplomaticState") ||
               link.I("TurnWhenStateBegun")!=since || link.P("IsAtWar").ValueKind!=JsonValueKind.False ||
               link.P("MyWarSupport").D()!=mine || link.P("TheirWarSupport").D()!=other ||
               status is not ("None" or "OnGoing") || !conflict.B("DemandSourcesRead") ||
               conflict.P("HasStalled").ValueKind!=JsonValueKind.False || conflict.P("MustAnswerEnforcedDemand").ValueKind!=JsonValueKind.False ||
               conflict.P("LastRefuserEmpireIndex").ValueKind!=JsonValueKind.Null ||
               link.P("ExternalTrade").S("TradeFailureFlags")!=(status=="None"?(suspended?SuspendedTrade:"None"):"OnGoingCrisis") ||
               e.I("FixedPointScale")!=scale || !Price39(e,"MoneyStock",out var amount) || amount!=money ||
               NativeDecimal(e.P("MoneyStockRaw"),scale)!=money)return null;
        }
        if(y.P("Conflict").S("CrisisStatus")!="OnGoing" ||
           ReadOwnTerms(before,w.Seat,w.T) is not {} prior || ReadOwnTerms(after,w.Seat,w.T,refused) is not {} now ||
           now.Length!=prior.Length+1 || !prior.All(p=>now.Contains(p)) || now.Except(prior).ToArray() is not [var added] ||
           added.Created!=w.T || added.Target!=partner ||
           prior.Any(t=>t.Target==partner && (t.Created<since || t.Gain==added.Gain && t.Region==added.Region)) ||
           before.List("Grievances").Where(g=>g.I("Index")==id).ToArray() is not [var old] ||
           after.List("Grievances").Where(g=>g.I("Index")==id).ToArray() is not [var changed])return null;
        int born=old.I("TurnCreated");
        bool Matches(J g)=>g.S("Status")=="Active" && g.I("AggrievedEmpireIndex")==w.Seat && g.I("OffenderEmpireIndex")==partner &&
           born>=0 && born<=w.T && g.I("TurnCreated")==born && g.I("MaxDuration")>0 && g.I("MaxDuration")==old.I("MaxDuration") &&
           g.P("Renounced").ValueKind==JsonValueKind.False && g.P("OverridedByDemand").ValueKind==JsonValueKind.False &&
           g.B("IsCurrentlyValid") && g.S("GrievanceType")==added.Kind && g.S("TargetGainType")==added.Gain &&
           g.P("TargetEntityGuid").ValueKind==JsonValueKind.Null && g.P("TargetTerritoryIndex").ValueKind==JsonValueKind.Number &&
           g.I("TargetTerritoryIndex")==added.Region && NoPayment(g);
        if(!Matches(old) || !Matches(changed) || old.P("LinkedDemandIndex").D()!=-1 || changed.I("LinkedDemandIndex")!=added.Slot ||
           after.List("Grievances").Count(g=>g.I("AggrievedEmpireIndex")==w.Seat && g.I("LinkedDemandIndex")==added.Slot)!=1 ||
           x.List("GrievanceOpportunities").Where(o=>o.I("GrievanceIndex")==id && o.S("Action")=="CreateDemand").ToArray() is not [var chance] ||
           !chance.B("IsAvailable") || chance.S("FailureFlags")!="None" || chance.I("TurnObserved")!=born ||
           chance.S("GrievanceType")!=added.Kind)return null;
        var rows=after.List("Grievances").ToArray();
        if(rows.Any(g=>g.I("AggrievedEmpireIndex")<0 || g.P("LinkedDemandIndex").ValueKind!=JsonValueKind.Number ||
           g.I("Index")<0 || string.IsNullOrWhiteSpace(g.S("Status"))))return null;
        int linked=rows.Count(g=>g.I("AggrievedEmpireIndex")==w.Seat && g.I("LinkedDemandIndex")>=0);
        int open=rows.Count(g=>g.I("AggrievedEmpireIndex")==w.Seat && g.I("LinkedDemandIndex")==-1 && g.S("Status")=="Active");
        bool locked=y.List("AvailableActions").Any(o=>o.S("Action").StartsWith("Propose",StringComparison.Ordinal) &&
            o.P("IsAvailable").ValueKind==JsonValueKind.False && o.S("FailureFlags").Contains("OwnerHasDemand",StringComparison.Ordinal));
        return new(frame,id,born,scale,x.S("DiplomaticState"),since,money,mine,other,open,linked,rows.Length-open-linked,locked,
            x.P("Conflict").S("CrisisStatus"),added,prior);
    }
}
