using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static bool ReligionRenunciation(ActionWitness w)=>
        w.Kind=="grievance_action" && w.Order=="OrderExecuteGrievanceAction" &&
        w.Parameters.S("action")=="RenounceGrievance" && w.Args.S("action")=="renounce" &&
        w.Args.I("grievanceId")>=0 &&
        w.Before.P("Diplomacy").List("Grievances").Where(g=>g.I("Index")==w.Args.I("grievanceId"))
            .Take(2).ToArray() is [var row] &&
        row.S("GrievanceType")=="FollowingADifferentReligion" && row.S("TargetGainType")=="ForceReligion";

    // Preserve exactly one other, already linked noncash claim. Inbound slots do not
    // belong to the sender's namespace and are not used to identify that claim.
    static FiledTerm? KeptWarDemand(ActionWitness w){
        int peer=w.Args.I("empireId"),renounced=w.Args.I("grievanceId");
        if(!ReligionRenunciation(w) || !WholeObject(w.Args,3) || !WholeObject(w.Parameters,3))return null;
        FiledTerm? chosen=null;
        int linked=-1,born=-1,duration=-1;
        foreach(var view in new[]{w.Before,w.After}){
            var d=view.P("Diplomacy");var r=Peer(view,w.Seat,peer);
            if(ReadOwnTerms(d,w.Seat,w.T) is not [var own] || own.Target!=peer ||
                own.Kind!="NotJoiningWar" || own.Gain!="DiplomaticAction" || own.Region!=-1 ||
                own.Created!=w.T || own.Slot<0 || (chosen!=null && chosen!=own) ||
                r.At("Conflict.CrisisStatus").Value()!="OnGoing" ||
                r.At("Conflict.HasStalled").ValueKind!=JsonValueKind.False ||
                r.At("ExternalTrade.TradeFailureFlags").Value()!="OnGoingCrisis")return null;
            var all=d.List("Grievances").ToArray();
            if(all.Length!=2 || all.Any(g=>g.I("AggrievedEmpireIndex")!=w.Seat || g.I("OffenderEmpireIndex")!=peer) ||
               all.Where(g=>g.I("LinkedDemandIndex")>=0).ToArray() is not [var card] ||
               card.I("Index")<0 || card.I("Index")==renounced || card.I("LinkedDemandIndex")!=own.Slot ||
               card.S("Status")!="Active" || card.S("GrievanceType")!=own.Kind || card.S("TargetGainType")!=own.Gain ||
               card.I("TurnCreated")<0 || card.I("TurnCreated")>own.Created || card.I("MaxDuration")<=0 ||
               card.P("Renounced").ValueKind!=JsonValueKind.False || card.P("OverridedByDemand").ValueKind!=JsonValueKind.False ||
               card.P("TargetTerritoryIndex").D()!=-1 || card.P("TargetEntityGuid").ValueKind!=JsonValueKind.Null ||
               !NoPayment(card) || (chosen!=null && (card.I("Index")!=linked || card.I("TurnCreated")!=born ||
               card.I("MaxDuration")!=duration)))return null;
            chosen=own;linked=card.I("Index");born=card.I("TurnCreated");duration=card.I("MaxDuration");
        }
        return chosen;
    }

    // Corroborates this seat's own slot only. The stored validity bit precedes
    // synchronization. It does not indicate acceptance or effective validity.
    static bool SenderDemandReading(SimulationWitness sample,int viewer,int peer,int since,decimal money,
        FiledTerm? expected,out int updated){
        updated=-1;
        var sim=sample.Actual;
        if(expected!=null && (expected.Target!=peer || expected.Kind!="NotJoiningWar" ||
            expected.Gain!="DiplomaticAction" || expected.Region!=-1 || expected.Slot<0))return false;
        if(viewer<0 || peer<0 || peer==viewer || since<0 || since>sample.Turn ||
            sample.Viewer!=viewer || sim.I("Seat")!=viewer || !PublishedAt(sim.I("Frame"),sample.Frame) ||
            sample.Snapshot.I("TermReadback")!=1 || sim.I("TermReadback")!=1 ||
            sample.Snapshot.I("EconomicReadback")!=1 || sim.I("EconomicReadback")!=1 ||
            sample.Snapshot.I("BilateralReadback")!=1 || sim.I("BilateralReadback")!=1 ||
            NativeDecimal(sim.At("Balances.Money"),sample.Scale)!=money ||
            sim.List("Partners").Where(x=>x.I("Peer")==peer).ToArray() is not [var rel] ||
            rel.I("Viewer")!=viewer || rel.I("Since")!=since || rel.S("State")!="Alliance" ||
            rel.I("Updated")<0 || rel.I("Updated")>sim.I("Frame") || rel.P("Stalled").ValueKind!=JsonValueKind.False ||
            !HasRows(sim,"OutgoingDemands"))return false;
        updated=rel.I("Updated");
        var sent=sim.List("OutgoingDemands").ToArray();
        if(expected==null)return sent.Length==0;
        return sent is [var row] && row.I("Viewer")==viewer && row.I("Target")==peer &&
            row.I("Slot")==expected.Slot && row.I("Created")==expected.Created && row.I("Count")==1 &&
            row.S("Kind")==expected.Kind && row.S("Gain")==expected.Gain && row.B("Active") &&
            row.P("Money").ValueKind==JsonValueKind.Null &&
            row.P("StoredValidity").ValueKind is JsonValueKind.True or JsonValueKind.False &&
            row.P("Valid").ValueKind==row.P("StoredValidity").ValueKind &&
            row.P("EffectiveMoneyValidity").ValueKind==JsonValueKind.Null;
    }

    // This optional annotation never changes State, Evidence or any bilateral rule.
    static TargetAssessment WithSenderFiling(ActionWitness w,SimulationWitness a,SimulationWitness b,TargetAssessment prior){
        if(prior.State!="Unavailable" || prior.Evidence!="IncompleteBilateralFiling" ||
            w.Kind!="grievance_action" || w.Parameters.S("action")!="CreateDemand" ||
            ReadFiledClaim(w) is not {} f || f.Relation!="Alliance" || f.Previous.Length!=0 ||
            f.Added.Kind!="NotJoiningWar" || f.Added.Gain!="DiplomaticAction" || f.Added.Created!=w.T ||
            !WitnessPair(a,b,w.T,w.Seat,f.Frame,w.Frame) || a.Scale!=f.Scale ||
            !SenderDemandReading(a,w.Seat,f.Added.Target,f.Since,f.Balance,null,out int first) ||
            !SenderDemandReading(b,w.Seat,f.Added.Target,f.Since,f.Balance,f.Added,out int last) ||
            last<=first || last<=a.Frame)return prior;
        return prior with{SenderObservation="OwnDemandSlotAppearedOnly"};
    }

    static TargetAssessment KeptDemandContext(ActionWitness w,SimulationWitness a,SimulationWitness b,RenouncedClaim fact){
        int since=Peer(w.Before,w.Seat,fact.Peer).I("TurnWhenStateBegun");
        if(fact.Kept==null || !WitnessPair(a,b,w.T,w.Seat,fact.Start,w.Frame) || a.Scale!=fact.Scale ||
            !SenderDemandReading(a,w.Seat,fact.Peer,since,fact.Money,fact.Kept,out int first) ||
            !SenderDemandReading(b,w.Seat,fact.Peer,since,fact.Money,fact.Kept,out int last) ||
            last<first)return Unread("NoSameSeatKeptDemand");
        return new("ContextOnly","UnchangedOwnDemandAndMoneyNoReligionGrievance");
    }
}

