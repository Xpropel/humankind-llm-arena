using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static bool RenouncedEnemyAlliance(ActionWitness w)=>
        w.Kind=="grievance_action" && w.Order=="OrderExecuteGrievanceAction" &&
        w.Args.S("action")=="renounce" && w.Parameters.S("action")=="RenounceGrievance" &&
        w.Args.I("grievanceId")>=0 && w.Before.P("Diplomacy").List("Grievances")
        .Where(x=>x.I("Index")==w.Args.I("grievanceId")).Take(2).ToArray() is [var g] &&
        g.S("GrievanceType")=="AlliedWithMyEnemy";

    static bool SingleEnemyAlliance(ActionWitness w,int slot,int peer){
        foreach(var view in new[]{w.Before,w.After}){
            var dip=view.P("Diplomacy");var rel=Peer(view,w.Seat,peer);
            if(!UniqueKeys(view) || rel.P("IsAtWar").ValueKind!=JsonValueKind.False ||
               dip.List("Grievances").ToArray() is not [var g] ||
               g.I("Index")!=slot || g.I("TurnCreated")!=w.T ||
               g.S("GrievanceType")!="AlliedWithMyEnemy" || g.S("TargetGainType")!="DiplomaticAction" ||
               g.P("ObsoleteGainExact").D() is not >0 ||
               rel.List("GrievanceOpportunities").Any(o=>o.I("GrievanceIndex")!=slot))return false;
        }
        return true;
    }

    // No identity is inferred for the third party. Stable balances are not an independent
    // verification of this specific grievance. The expiry field is not a payment.
    void CheckEnemyAlliance(ActionWitness w,J row,J tool,int pos,int count){
        var claim=OwnSingleActionBound(w,row,tool,pos,count,"grievance") &&
            DraftCancellationClock(tool,w.Before,w.After) &&
            row.S("ActionId")==tool.S("ToolCallId") && SuccessfulOrder(row) ? ReadRenouncedClaim(w):null;
        bool found=claim is {EnemyAlliance:true,RefusedTreaty:false,Remaining:0,OtherRows:1};
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"Grievance.EnemyAllianceRenounced",
            "confirmed",found?"confirmed":"",found?null:"UnboundEnemyAllianceGrievance");
        if(!found)return;
        var d=tool.P("Delivery");
        bool delivered=w.Delivery==null && w.ExactReceiver>tool.I("ProviderCallSequence") &&
            tool.I("ProviderCallSequence")>0 && tool.S("ErrorCode")=="" && !tool.B("IsEndTurnGate") &&
            row.S("VerificationMessage")==w.Primary.S("VerificationMessage") &&
            UniqueKeys(d) && !d.P("OrderText").Known() && !d.P("MovementAlert").Known() &&
            VerifiedBody(d,w.Body)==w.Body && w.Body=="SUCCESS: "+row.S("VerificationMessage") &&
            w.Body==RenunciationReceipt(claim!);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"Grievance.EnemyAllianceAndUnpaidExpiry",
            "exact",delivered?"exact":"",w.Delivery??(delivered?null:"UnverifiedEnemyAllianceReceipt"));
    }
}
