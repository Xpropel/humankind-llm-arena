using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static bool RefusedTreatyRenunciation(ActionWitness w) =>
        w.Kind=="grievance_action" && w.Order=="OrderExecuteGrievanceAction" &&
        w.Parameters.S("action")=="RenounceGrievance" && w.Args.S("action")=="renounce" &&
        w.Before.P("Diplomacy").List("Grievances").Where(g=>g.I("Index")==w.Args.I("grievanceId"))
            .Take(2).ToArray() is [var chosen] && chosen.S("GrievanceType")=="RefusedMyTreaty";

    // Renouncing a rejected treaty does not pay the expiry value. Check the
    // exact grievance and all other cards before treating a stable cash balance as evidence.
    static bool StableRefusal(ActionWitness w,int slot,int peer)
    {
        var a=w.Before.P("Meta");var b=w.After.P("Meta");
        if(!UniqueKeys(w.Args) || !UniqueKeys(w.Parameters) || !UniqueKeys(w.Primary) ||
           w.Primary.I("OutcomeKind")!=1 || w.Primary.S("VerificationMessage")=="" ||
           !PositiveId(a.P("EmpireGuid").Value()) || !SameData(a.P("EmpireGuid"),b.P("EmpireGuid")) ||
           a.I("NumberOfMajorEmpires")!=4 || a.S("BridgeVersion")!="0.6.20")return false;
        var prior=w.Before.P("Diplomacy").List("Grievances").ToArray();
        var after=w.After.P("Diplomacy").List("Grievances").ToArray();
        if(prior.Length==0 || prior.Length!=after.Length ||
           prior.Where(x=>x.I("Index")==slot).Take(2).ToArray() is not [var old] ||
           after.Where(x=>x.I("Index")==slot).Take(2).ToArray() is not [var now])return false;
        foreach(var view in new[]{w.Before,w.After}){
            var rel=Peer(view,w.Seat,peer);
            if(!rel.B("TheirWarSupportKnown") || !UniqueKeys(rel) ||
               view.At("Economy.FixedPointScale").D()!=1000 || !HasRows(view,"UnavailableSections"))return false;
        }
        if(!UniqueKeys(old) || !UniqueKeys(now) ||
           old.P("ObsoleteGainExact").ValueKind!=JsonValueKind.Number ||
           old.P("IsCurrentlyValid").ValueKind!=JsonValueKind.True ||
           old.EnumerateObject().Count()!=now.EnumerateObject().Count() ||
           old.EnumerateObject().Any(k=>!now.TryGetProperty(k.Name,out var to) ||
              k.Name is not ("Renounced" or "Status") && (k.Value.ValueKind!=to.ValueKind || !SameData(k.Value,to))))return false;
        foreach(var g in prior.Where(g=>g.I("Index")!=slot)){
            if(!UniqueKeys(g) || g.I("AggrievedEmpireIndex")!=w.Seat || g.I("OffenderEmpireIndex")!=peer ||
               g.S("Status")!="Renounced" || !g.B("Renounced") || g.P("LinkedDemandIndex").D()!=-1 ||
               g.P("OverridedByDemand").ValueKind!=JsonValueKind.False ||
               after.Where(z=>z.I("Index")==g.I("Index")).ToArray() is not [var same] ||
               !UniqueKeys(same) || !SameData(g,same))return false;
        }
        return true;
    }

    static bool RefusalDelivered(ActionWitness w,J row,J tool,RenouncedClaim r)
    {
        var d=tool.P("Delivery");
        return w.Delivery==null && r.RefusedTreaty && w.ExactReceiver>tool.I("ProviderCallSequence") &&
            tool.I("ProviderCallSequence")>0 && row.S("ActionId")==tool.S("ToolCallId") &&
            w.Primary.S("ActionId")==row.S("ActionId") && SuccessfulOrder(row) &&
            row.S("VerificationMessage")==w.Primary.S("VerificationMessage") &&
            UniqueKeys(d) && !d.P("OrderText").Known() && !d.P("MovementAlert").Known() &&
            VerifiedBody(d,w.Body)==w.Body && w.Body=="SUCCESS: "+row.S("VerificationMessage") &&
            w.Body==RenunciationReceipt(r);
    }

    void CheckRefusedRenunciation(ActionWitness w,J row,J tool,int pos,int count)
    {
        var claim=OwnSingleActionBound(w,row,tool,pos,count,"grievance") && DraftCancellationClock(tool,w.Before,w.After) &&
            row.S("ActionId")==tool.S("ToolCallId") && SuccessfulOrder(row)?ReadRenouncedClaim(w):null;
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"Grievance.RefusedTreatyUnlinked",
            "confirmed",claim==null?"":"confirmed",claim==null?"UnboundRefusedTreaty":null);
        if(claim==null)return;
        bool shown=RefusalDelivered(w,row,tool,claim);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"Grievance.RefusedTreatyAndUnpaidExpiry",
            "exact",shown?"exact":"",w.Delivery??(shown?null:"UnverifiedRefusalReceipt"));
    }

    // Earlier observers intentionally excluded RefusedMyTreaty. An empty
    // collection from those builds provides no native evidence for this type.
    static TargetAssessment RefusalReadback(ActionWitness w,SimulationWitness a,SimulationWitness b,RenouncedClaim f)
    {
        foreach(var sample in new[]{a,b}){
            var sim=sample.Actual;
            if(sample.Snapshot.I("TreatyRefusalReadback")!=1 || sim.I("TreatyRefusalReadback")!=1 ||
               !HasRows(sim,"OwnTreatyRefusals") || sim.List("OwnTreatyRefusals").Where(x=>x.I("Slot")==f.Slot)
                    .Take(2).ToArray() is not [var g])return Unread("NoOwnTreatyRefusalReadback");
            if(!UniqueKeys(g) || g.I("Viewer")!=w.Seat || g.I("Peer")!=f.Peer || g.I("Observed")!=f.Born ||
               g.I("Duration")!=f.Duration || g.S("Kind")!="RefusedMyTreaty" || g.S("Gain")!="DiplomaticAction" ||
               g.P("Demand").D()!=-1 || g.P("Superseded").ValueKind!=JsonValueKind.False ||
               g.P("Renounced").ValueKind!=(sample.Frame==f.Start?JsonValueKind.False:JsonValueKind.True))
                return Observed(false,"TreatyRefusalNotRenounced");
        }
        return Observed(true,"OwnRefusedTreatyRenouncedNoPayment");
    }
}
