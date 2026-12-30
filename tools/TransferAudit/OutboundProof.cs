using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static string ClaimReply(OutboundFact f,bool expanded)
    {
        int p=f.Peer;
        string amount=Number(f.Price),funds=Number(f.Funds),mine=Number(f.Mine),theirs=Number(f.Theirs);
        string cost=$" Demand#{f.Slot} Money requested={amount} (1 x {amount}).";
        string support=$" | WarSupport(E{p}): Mine=`{mine} -> {mine}`, Theirs=`{theirs} -> {theirs}`";
        if(f.CreatedNow){
            string details=expanded?cost+" A request does not confirm payment. Native crisis None → OnGoing."+
                $" Trade flags None → OnGoingCrisis. Observed treasury {funds} → {funds}.":"";
            return $"SUCCESS: Grievance `{f.Grievance}` (`CreateDemand`, Type=`{f.Kind}`, Created=T{f.Observed}, Gain=`Money`) against Empire #{p}."+
                $" current status `Active`, linked demand `-1 -> {f.Slot}`. ActiveOwnGrievances=`{f.Remaining}` (1 linked, 0 renounced/inactive or non-own records)."+
                $" Linked outgoing Demand#{f.Slot} created, validity=Valid."+details+$" Outbound demand rows vs E{p}=`0 -> 1`."+
                " The viewer's embassy reports an `OwnerHasDemand` proposal lock."+support;
        }
        string status=expanded?"PublishedStatus":"RawStatus";
        string note=expanded?cost+$" Withdrawn. No payment is implied. Observed treasury {funds} → {funds}.":"";
        return $"SUCCESS: Diplomatic action `WithdrawDemands` with Empire #{p}. WithdrawDemands confirmed for [Demand#{f.Slot}({f.Kind}, Created=T{f.Created}, {status}=Valid)]."+
            note+" Native crisis OnGoing → None. Current trade flags None."+support+
            $" [Note: preview MyWS=+{Number(f.Preview)} did not apply immediately in-frame; CrisisStatus reset or over-time modifiers can defer or alter the net next-turn delta (not guaranteed 1:1 next turn — recheck WarSupport after turn roll)]";
    }

    void CheckOutbound(ActionWitness w,bool add)
    {
        if(WarVariant(w)){CheckAlliedTerm(w,add);return;}
        if(add && PublicDemand(w)){AuditFiled(w);return;}
        if(!add && TerritoryClaim(w)){CheckLandWithdrawal(w);return;}
        string key=add?"CreatedMoneyClaim":"WithdrawnMoneyClaim";
        var term=VerifiedOutgoing(w,add);
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,key,"observed",term!=null?"observed":"",
            term==null?"UnboundSingleMoneyClaim":null);
        if(term==null)return;
        var text=ActionBody(w.Body,w.Before,w.After,w.Seat);
        bool richer=ClaimReply(term,true)==text,prior=ClaimReply(term,false)==text;
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,key,"exact",richer || prior?"exact":"",w.Delivery);
        CheckValue("RequestedPrice",w.T,w.Seat,w.Round,w.Frame,key,"included",richer?"included":"",
            w.Delivery??(prior?"HistoricalPriceOmitted":null));
    }

    static TargetAssessment OutboundTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,bool add)
    {
        if(add && PublicDemand(w))return FiledTarget(w,a,b);
        if(VerifiedOutgoing(w,add) is not {} r || !WitnessPair(a,b,w.T,w.Seat,r.Frame,w.Frame))return Unread("UnboundOutgoingClaim");
        if(r.Grievance<0 && new[]{a,b}.Any(s=>s.Snapshot.I("TermReadback")!=1 || s.Actual.I("TermReadback")!=1 ||
            s.Snapshot.I("EconomicReadback")!=1 || s.Actual.I("EconomicReadback")!=1 ||
            s.Snapshot.I("BilateralReadback")!=1 || s.Actual.I("BilateralReadback")!=1 ||
            s.Scale!=w.Before.At("Economy.FixedPointScale").GetInt32()))return Unread("NoIndependentMoneyReadings");
        bool current=a.Actual.P("TermReadback").ValueKind!=JsonValueKind.Undefined ||
            b.Actual.P("TermReadback").ValueKind!=JsonValueKind.Undefined;
        if(current && (a.Actual.I("TermReadback")!=1 || b.Actual.I("TermReadback")!=1))
            return Unread("IncompleteClaimVersion");
        bool? Read(SimulationWitness view,bool post){
            var s=view.Actual;
            if(s.I("PersonalReadback")!=1 || !HasRows(s,"OutgoingDemands") || !HasRows(s,"Partners") ||
                s.List("Partners").Where(x=>x.I("Peer")==r.Peer).ToArray() is not [var link] ||
                NativeDecimal(s.P("Balances").P("Money"),view.Scale) is not decimal money)return null;
            if(money!=r.Funds || link.I("Viewer")!=w.Seat || link.S("State")!="Peace" || link.I("Since")!=r.Since ||
                link.P("Stalled").ValueKind!=JsonValueKind.False)return false;
            var list=s.List("OutgoingDemands").ToArray();
            if(post!=add)return list.Length==0;
            if(list.Length!=1)return false;
            var term=list[0];
            // This test verifies the active embassy slot and its contractual
            // amount. Valid is the allocator's uncomputed storage field, not a
            // cross-source test of UI validity. Do not infer any payment.
            if(term.P("Valid").ValueKind is not (JsonValueKind.True or JsonValueKind.False))return null;
            if(current && (term.P("Slot").ValueKind!=JsonValueKind.Number || !term.P("Slot").TryGetInt32(out _) ||
                term.P("StoredValidity").ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
                term.P("EffectiveMoneyValidity").ValueKind is not (JsonValueKind.True or JsonValueKind.False)))return null;
            if(term.P("Slot").Known() && term.I("Slot")!=r.Slot)return false;
            if(term.P("StoredValidity").Known() && term.B("StoredValidity")!=term.B("Valid"))return false;
            if(term.P("EffectiveMoneyValidity").Known() && !term.B("EffectiveMoneyValidity"))return false;
            return term.I("Viewer")==w.Seat && term.I("Target")==r.Peer && term.B("Active") &&
                term.I("Created")==r.Created && term.S("Kind")==r.Kind && term.I("Count")==1 &&
                term.S("Gain")=="Money" && term.P("Money").D()==r.Price;
        }
        var start=Read(a,false);var end=Read(b,true);
        if(start==false || end==false)return Observed(false,"ClaimOrTreasuryDiffers");
        if(start==null || end==null)return Unread("MissingPersonalClaim");
        if(!add && r.Grievance<0)return Observed(true,"WithdrawnActiveMoneyDemandWithoutSourceCard");
        return Observed(true,add?"ActiveOutgoingMoneyClaim":"WithdrawnOutgoingMoneyClaim");
    }
}