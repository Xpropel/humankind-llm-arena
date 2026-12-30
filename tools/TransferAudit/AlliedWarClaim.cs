using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    const string SuspendedTrade="TradeLinkSuspended";
    const string WarClaimKind="NotJoiningWar";
    const string WarClaimGain="DiplomaticAction";
    sealed record WarClaim(bool Opening,int Start,int Since,int Source,int Duration,FiledTerm Term,int Scale,decimal Balance,
        string Expected,string Signature);
    static string WarKey(bool opening)=>opening?"OwnAlliedWarDemandFiled":"OwnAlliedWarDemandWithdrawn";

    // Only the variant in which the independent trade suspension is visible outside the crisis.
    static bool WarVariant(ActionWitness w){
        bool add=w.Kind=="grievance_action" && w.Parameters.S("action")=="CreateDemand";
        if(!add && !(w.Kind=="diplomatic_action" && w.Parameters.S("action")=="WithdrawDemands"))return false;
        int peer=w.Args.I("empireId");
        var r=Peer(add?w.Before:w.After,w.Seat,peer);
        return r.S("DiplomaticState")=="Alliance" && r.At("ExternalTrade.TradeFailureFlags").Value()==SuspendedTrade &&
            (add?w.Before.P("Diplomacy").List("Grievances").Any(g=>g.I("Index")==w.Args.I("grievanceId") &&
                g.I("OffenderEmpireIndex")==peer && g.S("GrievanceType")==WarClaimKind && g.S("TargetGainType")==WarClaimGain):
                w.Before.P("Diplomacy").List("Demands").Any(g=>g.I("InitiatorEmpireIndex")==w.Seat &&
                    g.I("TargetEmpireIndex")==peer && g.S("GrievanceType")==WarClaimKind && g.S("TargetGainType")==WarClaimGain));
    }

    static bool SameWarCard(J before,J now){
        if(before.ValueKind!=JsonValueKind.Object || now.ValueKind!=JsonValueKind.Object ||
            before.P("LinkedDemandIndex").D()!=-1 || now.I("LinkedDemandIndex")<0 ||
            before.EnumerateObject().Count()!=now.EnumerateObject().Count())return false;
        return before.EnumerateObject().All(p=>p.Name=="LinkedDemandIndex" ||
            now.TryGetProperty(p.Name,out var v) && p.Value.ValueKind==v.ValueKind && SameData(p.Value,v));
    }

    static string AlliedWithdrawal(ClaimFrame f,FiledTerm term,decimal gain){
        int p=f.Peer;string funds=Number(f.Treasury),mine=Number(f.Mine),other=Number(f.Theirs);
        string preview=gain.ToString("+0.###;-0.###;0",CultureInfo.InvariantCulture);
        return $"SUCCESS: Diplomatic action `WithdrawDemands` with Empire #{p}. WithdrawDemands confirmed for "+
            $"[Demand#{term.Slot}({term.Kind}, Created=T{term.Created}, PublishedStatus=Valid)]."+
            $" Observed treasury {funds} → {funds}. Native crisis OnGoing → None. Current trade flags {SuspendedTrade}."+
            $" | WarSupport(E{p}): Mine=`{mine} -> {mine}`, Theirs=`{other} -> {other}`"+
            $" [Note: preview MyWS={preview} did not apply immediately in-frame; CrisisStatus reset or over-time modifiers can defer or alter the net next-turn delta (not guaranteed 1:1 next turn — recheck WarSupport after turn roll)]";
    }

    static WarClaim? ReadWarClaim(ActionWitness w){
        bool add=w.Kind=="grievance_action";
        int me=w.Seat,p=w.Args.I("empireId");
        if(!WarVariant(w) || !ClaimCommand(w,add) || w.Phase!=1 || w.Round<=0 || w.T<=0 ||
           me is <0 or >=4 || p is <0 or >=4 || !UniqueKeys(w.Primary) ||
           w.Args.P("empireId").GetRawText()!=p.ToString(CultureInfo.InvariantCulture))return null;
        var a=w.Before.P("Meta");var b=w.After.P("Meta");
        int scale=w.Before.P("Economy").I("FixedPointScale");
        if(scale<=0 || a.I("SeatObservationSequence")<=0 || b.I("SeatObservationSequence")<=a.I("SeatObservationSequence") ||
           Stamp(a,"CapturedAtUtc") is not {} start || !(Stamp(b,"CapturedAtUtc")>start) ||
           a.P("EmpireGuid").ValueKind!=JsonValueKind.Number || !PositiveId(a.P("EmpireGuid").Value()) ||
           !SameData(a.P("EmpireGuid"),b.P("EmpireGuid")) || a.I("WorldWidth")<=0 || a.I("WorldHeight")<=0 ||
           a.I("WorldWidth")!=b.I("WorldWidth") || a.I("WorldHeight")!=b.I("WorldHeight") ||
           a.P("WorldWrap").ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
           a.P("WorldWrap").ValueKind!=b.P("WorldWrap").ValueKind)return null;
        var full=(add?w.After:w.Before).P("Diplomacy");var empty=(add?w.Before:w.After).P("Diplomacy");
        if(full.List("Demands").ToArray() is not [var term] ||
           ReadOwnTerms(full,me,w.T) is not [{Kind:WarClaimKind,Gain:WarClaimGain,Region:-1} t] ||
           t.Target!=p || t.Created!=w.T || term.P("TargetTerritoryIndex").D()!=-1 ||
           !HasRows(empty,"Demands") || empty.List("Demands").Any() ||
           full.List("Grievances").Where(g=>g.I("LinkedDemandIndex")==t.Slot).ToArray() is not [var war] ||
           war.I("Index")<0 || war.I("AggrievedEmpireIndex")!=me || war.I("OffenderEmpireIndex")!=p ||
           war.I("TurnCreated")!=w.T || war.I("MaxDuration")<=0 || war.S("Status")!="Active" ||
           !war.B("IsCurrentlyValid") || war.P("Renounced").ValueKind!=JsonValueKind.False ||
           war.P("OverridedByDemand").ValueKind!=JsonValueKind.False || war.S("GrievanceType")!=t.Kind ||
           war.S("TargetGainType")!=t.Gain || war.P("TargetEntityGuid").ValueKind!=JsonValueKind.Null ||
           war.P("TargetTerritoryIndex").D()!=-1 || !NoPayment(war))return null;
        int slot=war.I("Index");
        foreach(var v in new[]{w.Before,w.After}){
            bool active=v.Equals(add?w.After:w.Before);
            var d=v.P("Diplomacy");var m=v.P("Meta");var r=Peer(v,me,p);var e=v.P("Economy");
            var cards=d.List("Grievances").ToArray();
            if(!UniqueKeys(m) || !UniqueKeys(d) || !UniqueKeys(e) || m.P("WorldSeed").Known() ||
               m.I("NumberOfMajorEmpires")!=4 || m.S("BridgeVersion")!="0.6.20" ||
               m.List("KnownFameStandings").Count(x=>x.I("EmpireIndex")==p)!=1 ||
               !r.B("IsFullyKnown") || r.S("DiplomaticState")!="Alliance" ||
               r.At("Conflict.CrisisStatus").Value()!=(active?"OnGoing":"None") ||
               r.At("ExternalTrade.TradeFailureFlags").Value()!=(active?"OnGoingCrisis":SuspendedTrade) ||
               !HasRows(r,"AvailableActions") || !HasRows(r,"GrievanceOpportunities") ||
               r.List("AvailableActions").Where(x=>x.S("Action")=="WithdrawDemands").ToArray() is not [var op] ||
               op.P("IsAvailable").ValueKind!=(active?JsonValueKind.True:JsonValueKind.False) ||
               op.S("FailureFlags")!=(active?"None":"OwnerHasNoDemand") ||
               op.P("MyWarSupportGainExact").D() is not decimal delta || op.P("MyWarSupportGain").D()!=delta ||
               (active?delta is <=0 or >100:delta!=0) ||
               r.List("AvailableActions").Any(x=>x.S("Action").StartsWith("Propose",StringComparison.Ordinal) &&
                 x.P("IsAvailable").ValueKind==JsonValueKind.False && x.S("FailureFlags").Split(['|',',',' '],
                   StringSplitOptions.RemoveEmptyEntries).Contains("OwnerHasDemand",StringComparer.Ordinal))!=active ||
               e.I("FixedPointScale")!=scale || !Price39(e,"MoneyStock",out var amount) ||
               NativeDecimal(e.P("MoneyStockRaw"),scale)!=amount ||
               !HasRows(d,"Grievances") || cards.Any(x=>x.I("Index")<0) || cards.Select(x=>x.I("Index")).Distinct().Count()!=cards.Length ||
               cards.Count(x=>x.I("Index")==slot)!=(active||add?1:0) ||
               cards.Any(x=>x.I("Index")!=slot && (x.I("AggrievedEmpireIndex")!=me || x.I("OffenderEmpireIndex")==p ||
                    x.S("Status")!="Active" || x.P("LinkedDemandIndex").D()!=-1)))return null;
        }
        var peers=full.List("Grievances").Where(x=>x.I("Index")!=slot).ToArray();
        var rest=empty.List("Grievances").Where(x=>x.I("Index")!=slot).ToArray();
        if(peers.Length!=1 || rest.Length!=1 || !SameData(peers[0],rest[0]))return null;
        string text;int since;decimal balance;
        if(add){
            if(w.Args.I("grievanceId")!=slot || w.Args.P("grievanceId").GetRawText()!=slot.ToString(CultureInfo.InvariantCulture) ||
               !SameWarCard(empty.List("Grievances").Single(x=>x.I("Index")==slot),war) ||
               ReadFilingState(w,false,true) is not {Relation:"Alliance",Initially:"None",Locked:true,
                   Previous.Length:0,Available:1,OtherRows:0,Linked:1} f || f.Source!=slot || f.Added!=t)return null;
            text=FiledReply(f,true).Replace(" Trade flags None → OnGoingCrisis.",
                " Trade flags TradeLinkSuspended → OnGoingCrisis.",StringComparison.Ordinal);
            since=f.Since;balance=f.Balance;
        }else{
            if(OutboundBoundary(w,false,true) is not {} scope || ReviewOutgoing(term,me,p,w.T)!=w.Parameters.S("review") ||
               scope.From.List("AvailableActions").Single(x=>x.S("Action")=="WithdrawDemands").P("MyWarSupportGainExact").D() is not decimal delta)return null;
            text=AlliedWithdrawal(scope,t,delta);since=scope.Since;balance=scope.Treasury;
        }
        return new(add,a.I("SandboxFrame"),since,slot,war.I("MaxDuration"),t,scale,balance,text,
            Digest(war.GetRawText()+"\n"+term.GetRawText()));
    }

    static bool AlliedPost(ActionWitness w,J row,J tool,bool add){
        string name=add?"grievance":"diplomacy";
        return SuccessfulOrder(row) && row.S("ActionId")==tool.S("ToolCallId") &&
            row.S("VerificationMessage")==w.Primary.S("VerificationMessage") &&
            tool.S("ErrorCode")=="" && tool.P("IsEndTurnGate").ValueKind==JsonValueKind.False &&
            OwnSingleActionBound(w,row,tool,0,1,name) && DraftCancellationClock(tool,w.Before,w.After);
    }

    static string WarReceipt(ActionWitness w,WarClaim claim,J tool){
        var d=tool.P("Delivery");
        if(w.Delivery!=null || tool.I("ProviderCallSequence")<=0 || !UniqueKeys(d) ||
           d.P("OrderText").Known() || d.P("MovementAlert").Known() || d.P("ReadAlert").Known() || d.P("PanelAlert").Known() ||
           VerifiedBody(d,w.Body)!=w.Body || w.Body!=claim.Expected || w.Body!="SUCCESS: "+w.Primary.S("VerificationMessage"))
           return "UnverifiedAlliedTermReceipt";
        return w.ExactReceiver>tool.I("ProviderCallSequence")?"Match":"BoundActionCoreOnly";
    }

    void CheckAlliedTerm(ActionWitness w,bool add){
        bool Here(J x)=>x.I("Turn")==w.T && x.I("EmpireIndex")==w.Seat && x.I("Round")==w.Round &&
            x.S("ToolCallId")==w.Primary.S("ActionId");
        J chosen=default;
        var fact=orders.Where(Here).Take(2).ToArray() is [var row] &&
            tools.Where(Here).Take(2).ToArray() is [var tool] && AlliedPost(w,row,chosen=tool,add)
            ?ReadWarClaim(w):null;
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,WarKey(add),"bound",fact==null?"":"bound",
            fact==null?"UnboundAlliedWarTerm":null);
        if(fact==null)return;
        var state=WarReceipt(w,fact,chosen);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,WarKey(add),"exact",
            state=="Match"?"exact":"",w.Delivery??state);
        CheckValue("AlliedDemandBody",w.T,w.Seat,w.Round,w.Frame,WarKey(add),"exact",
            state=="Match"?"exact":state=="BoundActionCoreOnly"?"action-core":"",w.Delivery??state);
    }
}
