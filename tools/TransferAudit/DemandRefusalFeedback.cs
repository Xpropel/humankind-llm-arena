using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    const string DatedRefusalReplyKey="diplomacy.RefusalAndRetainedDatedClaims";

    // The production order formatter sorts by the recipient's display selector.
    // Keep creation dates attached to individual selectors. No native pool keys,
    // prior acceptance prices or implied monetary consequences enter this proof.
    static string? DatedRefusalMessage(ActionWitness w)
    {
        if(ReadRefusedDemandEvidence(w) is not {} d || d.Ids.Length is <2 or >16 ||
           d.Ids.Length!=d.Terms.Length || !d.Ids.SequenceEqual(d.Ids.Distinct().OrderBy(i=>i)) ||
           d.Terms.Any(t=>t.Kind!="UnprovokedAttack" || t.Count!=1 || t.Date<0 || t.Date>=w.T) ||
           d.Terms.Select(t=>t.Date).Distinct().Count()<2)return null;
        var relation=Peer(w.After,w.Seat,d.Peer);
        var buttons=relation.List("AvailableActions").ToArray();
        // A differently cased duplicate could change the host's FirstOrDefault response list.
        foreach(string action in new[]{"AcceptDemands","RefuseDemands","StallForTime"})
            if(buttons.Where(x=>x.S("Action").Equals(action,StringComparison.OrdinalIgnoreCase)).ToArray()
               is not [var one] || one.S("Action")!=action || one.P("IsAvailable").ValueKind!=JsonValueKind.False)
                return null;
        string terms=string.Join("; ",d.Terms.Select((t,i)=>FormattableString.Invariant(
            $"Demand#D{d.Ids[i]}({t.Kind}, Created=T{t.Date}, RawStatus=Valid)")));
        string kept=string.Join(", ",d.Ids.Select(id=>FormattableString.Invariant($"Demand#D{id} `Status=Valid`")));
        return FormattableString.Invariant($"Diplomatic action `RefuseDemands` with Empire #{d.Peer}. RefuseDemands confirmed for [{terms}]. Retained rows: {kept}.")+
            FormattableString.Invariant($" Normal proposals remain locked (`OtherHasDemand`). Only Empire #{d.Peer} can use `WithdrawDemands` on its own claim.")+
            " Native crisis OnGoing → DemandRefused. Current trade flags OnGoingCrisis."+
            FormattableString.Invariant($" | WarSupport(E{d.Peer}): Mine=`{d.Mine} -> {d.Mine}`, Theirs=`{d.Theirs} -> {d.Theirs}`");
    }

    // ExactReceiver comes from ExactOrderResult, after the signed source, typed
    // assistant echo and immediate same-session request have all been verified.
    static bool DatedRefusalDelivered(ActionWitness w,J row,J tool,J pre,J post)
    {
        if(w.Delivery!=null || w.ExactReceiver<=tool.I("ProviderCallSequence") ||
           !BoundOrderScope(w,tool) || !RefusedDemandOrderBound(w,row,tool,pre,post) ||
           DatedRefusalMessage(w) is not {} expected)return false;
        var observation=tool.P("Observation");
        if(observation.List("ActionIds").ToArray() is not [var action] || action.ValueKind!=JsonValueKind.String ||
           action.GetString()!=row.S("ActionId"))return false;
        foreach(string side in new[]{"Input","Returned"})
            if(observation.P(side).List("Selections").ToArray() is not [var selection] ||
               selection.P("Terms").ValueKind!=JsonValueKind.Array || selection.List("Terms").Any())return false;
        var proof=tool.P("Delivery");
        if(proof.ValueKind!=JsonValueKind.Object || proof.EnumerateObject().Any(p=>
           p.Value.Known() && p.Name is not ("Schema" or "BodyChars" or "BodySha256" or "InputFrame" or "ReturnedFrame"
               or "InputObservation" or "ReturnedObservation" or "InputCapturedAtUtc" or "ReturnedCapturedAtUtc")))return false;
        return row.S("VerificationMessage")==expected && w.Primary.S("VerificationMessage")==expected &&
            w.Body=="SUCCESS: "+expected && VerifiedBody(proof,w.Body)==w.Body;
    }

    void CheckDemandRefusalFeedback(ActionWitness w,J row,J tool,J pre,J post)
    {
        bool exact=DatedRefusalDelivered(w,row,tool,pre,post);
        string? state=w.Delivery switch{
            null=>w.ExactReceiver<=0?"MissingExactReceiver":null,
            "LastBatch" or "WakeBoundary" or "NoFollowingRequest" or "Pending"=>w.Delivery,
            _=>"Unbound"
        };
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,DatedRefusalReplyKey,"exact",exact?"exact":"",state);
    }
}
