using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;
internal sealed partial class Trial
{
    static string FiledReply(FiledClaim f,bool rich)
    {
        var d=f.Added;int p=d.Target;
        int n=f.Previous.Count(t=>t.Target==p);
        string exhausted=f.Available==0?" The `grievance` tool unmounts dynamically until a new active grievance arises.":"";
        string extra=!rich?"":d.Gain=="Territory"
            ?$" Requested territory {d.Region}. No transfer or acceptance is confirmed."
            :d.Kind=="RefusedMyAgreement"?" Your embassy lists this DiplomaticAction demand as Valid. Acceptance and any agreement change remain unconfirmed."
            :" Requested diplomatic action for NotJoiningWar. Acceptance and participation remain unconfirmed.";
        string flags=f.Initially=="None"?"None":"OnGoingCrisis";
        string funds=Number(f.Balance),mine=Number(f.Support),other=Number(f.Other);
        string blocked=f.Locked?" The viewer's embassy reports an `OwnerHasDemand` proposal lock.":"";
        return $"SUCCESS: Grievance `{f.Source}` (`CreateDemand`, Type=`{d.Kind}`, Created=T{f.Born}, Gain=`{d.Gain}`) against Empire #{p}."+
            $" current status `Active`, linked demand `-1 -> {d.Slot}`. ActiveOwnGrievances=`{f.Available}`"+
            $" ({f.Linked} linked, {f.OtherRows} renounced/inactive or non-own records)."+exhausted+
            $" Linked outgoing Demand#{d.Slot} created, validity=Valid."+extra+$" Native crisis {f.Initially} → OnGoing."+
            $" Trade flags {flags} → OnGoingCrisis. Observed treasury {funds} → {funds}."+
            $" Outbound demand rows vs E{p}=`{n} -> {n+1}`."+blocked+
            $" | WarSupport(E{p}): Mine=`{mine} -> {mine}`, Theirs=`{other} -> {other}`";
    }

    void AuditFiled(ActionWitness w)
    {
        var f=ReadFiledClaim(w);
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"GrievanceAndNewDemand","created",f!=null?"created":"",
            f==null?"UnboundNoncashFiling":null);
        if(f==null)return;
        var body=ActionBody(w.Body,w.Before,w.After,w.Seat);
        bool detail=body==FiledReply(f,true),shortForm=body==FiledReply(f,false);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"ClaimantSlotPeerCrisis","exact",
            detail || shortForm?"exact":"different",w.Delivery);
        CheckValue("FilingDetail",w.T,w.Seat,w.Round,w.Frame,f.Added.Gain,"explicit",detail?"explicit":"",
            w.Delivery??(shortForm?(f.Added.Gain=="Territory"?"NoRegionInMessage":"NoAcceptanceCaveat"):null));
    }

    static TargetAssessment FiledTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,bool refused=false)
    {
        if((refused?ReadRefusedFiling(w):ReadFiledClaim(w)) is not {} f || !WitnessPair(a,b,w.T,w.Seat,f.Frame,w.Frame) || a.Scale!=f.Scale)
            return Unread("UnboundNoncashFiling");
        bool? Read(SimulationWitness s,bool final)
        {
            var v=s.Actual;
            if(v.I("TermReadback")!=1 || v.I("PersonalReadback")!=1 || v.I("EconomicReadback")!=1 ||
               v.I("BilateralReadback")!=1 || NativeDecimal(v.At("Balances.Money"),s.Scale) is not decimal cash ||
               !HasRows(v,"OutgoingDemands") ||
               s.Snapshot.List("Seats").Where(j=>j.I("Seat")==f.Added.Target).ToArray() is not [var recipient])return null;
            var peer=recipient.P("Simulation");
            if(peer.I("Seat")!=f.Added.Target || peer.I("Frame")!=v.I("Frame") || peer.I("BilateralReadback")!=1)return null;
            if(cash!=f.Balance)return false;
            int? revision=null;
            foreach(var (view,person) in new[]{(v,f.Added.Target),(peer,w.Seat)}){
                if(view.List("Partners").Where(q=>q.I("Peer")==person).ToArray() is not [var rel] ||
                   rel.I("Viewer")!=view.I("Seat") || rel.I("Updated")<0 || rel.I("Updated")>view.I("Frame") ||
                   rel.P("Stalled").ValueKind is not (JsonValueKind.True or JsonValueKind.False))return null;
                // The state and update frame belong to the shared relation.
                // HasStalled belongs to each side's own embassy. Only the sender's
                // value is present in this player's pre/post claim record.
                if(revision.HasValue && revision!=rel.I("Updated"))return null;
                revision=rel.I("Updated");
                if(rel.S("State")!=f.Relation || rel.I("Since")!=f.Since ||
                   view.I("Seat")==w.Seat && rel.B("Stalled"))return false;
            }
            var expected=final?f.Previous.Append(f.Added).ToArray():f.Previous;
            var rows=v.List("OutgoingDemands").ToArray();
            if(rows.Length!=expected.Length)return false;
            foreach(var need in expected){
                if(rows.Where(x=>x.I("Slot")==need.Slot).ToArray() is not [var term])return false;
                if(term.P("StoredValidity").ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
                   term.P("Valid").ValueKind!=term.P("StoredValidity").ValueKind ||
                   term.P("EffectiveMoneyValidity").ValueKind!=JsonValueKind.Null ||
                   term.P("Active").ValueKind is not (JsonValueKind.True or JsonValueKind.False))return null;
                if(!term.B("Active") || term.I("Viewer")!=w.Seat || term.I("Target")!=need.Target ||
                   term.I("Created")!=need.Created || term.I("Count")!=1 || term.S("Kind")!=need.Kind ||
                   term.S("Gain")!=need.Gain || term.P("Money").ValueKind!=JsonValueKind.Null)return false;
            }
            return true;
        }
        bool? pre=Read(a,false),post=Read(b,true);
        if(pre==false || post==false)return Observed(false,"ChangedFilingSlotPartnerOrFunds");
        if(pre==null || post==null)return Unread("IncompleteBilateralFiling");
        // The reference reads the slot, purpose and counterparty. It does not
        // expose a territory number or name a belligerent. Do not certify either.
        if(refused)return Observed(true,"OwnOutgoingDemandFiledNotValidityOrAcceptance");
        return Observed(true,f.Added.Gain=="Territory"?"LandDemandSlotOnlyNotRegionOrTransfer":"ActionDemandFiledNotAccepted");
    }
}
