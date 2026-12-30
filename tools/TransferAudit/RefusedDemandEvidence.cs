using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    const string RefusedDemandEvidenceKey="diplomacy.RetainedHistoricalMoneyDemandsRefused";

    bool CheckRefusedDemandEvidence(ActionWitness w,J row,J tool,J pre,J post)
    {
        if(ReadRefusedDemandEvidence(w)==null || !RefusedDemandOrderBound(w,row,tool,pre,post))return false;
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,RefusedDemandEvidenceKey,"observed","observed");
        // Refusal feedback stays separate from the observed state.
        CheckDemandRefusalFeedback(w,row,tool,pre,post);
        return true;
    }

    sealed record RefusedDemandEvidence(int Peer,int First,int Since,int[] Ids,ClaimFacts[] Terms,
        int Mine,int Theirs,decimal Stock)
    {
        public bool OfferAvailable {get;init;}
    }

    // Historical money only. Dates stay attached to their own reviewed aliases.
    // Never infer a payment, a settlement or a direct native refusal from these rows.
    static RefusedDemandEvidence? ReadRefusedDemandEvidence(ActionWitness w)
    {
        if(ReadRefusedMoneyTerms(w,true) is not {} d || d.OfferAvailable ||
           d.Terms.Length!=d.Ids.Length || d.Terms.Select(f=>f.Date).Distinct().Count()<2)return null;
        var first=w.Before.P("Meta");
        foreach(var v in new[]{w.Before,w.After}){
            var m=v.P("Meta");var relation=Peer(v,w.Seat,d.Peer);
            if(m.I("WorldWidth")<=0 || m.I("WorldWidth")!=first.I("WorldWidth") ||
               m.I("WorldHeight")<=0 || m.I("WorldHeight")!=first.I("WorldHeight") ||
               m.P("WorldWrap").ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
               m.P("WorldWrap").ValueKind!=first.P("WorldWrap").ValueKind ||
               m.List("KnownFameStandings").Where(x=>x.I("EmpireIndex")==d.Peer).Take(2).ToArray() is not [var contact] ||
               !contact.B("IsAlive"))return null;
            var menu=relation.List("AvailableActions").ToArray();
            if(menu.Any(x=>x.ValueKind!=JsonValueKind.Object) ||
               menu.Where(x=>x.S("Action") is "AcceptDemands" or "RefuseDemands" or "StallForTime")
                   .Any(x=>!x.B("CanAfford")) ||
               v.P("Diplomacy").List("Demands").Any(x=>x.P("WarScoreCost").ValueKind!=JsonValueKind.Null ||
                   x.P("WarScoreCostExact").ValueKind!=JsonValueKind.Null))return null;
        }
        return d;
    }

    static bool RefusedDemandOrderBound(ActionWitness w,J row,J tool,J pre,J post)
    {
        if(!UniqueKeys(pre) || !UniqueKeys(post) || !SuccessfulOrder(row) ||
           !RefusedBundleBound(w,row,tool,pre,post) || !FieldFalse(tool,"IsEndTurnGate") ||
           !Guid.TryParseExact(tool.S("ReceiptId"),"N",out var receipt) || receipt==Guid.Empty)return false;

        // Preserve each endpoint's own array order. The signed review is sorted separately.
        foreach(var (v,side) in new[]{(w.Before,"Input"),(w.After,"Returned")}){
            var relation=Peer(v,w.Seat,w.Args.I("empireId"));var conflict=relation.P("Conflict");
            if(tool.P("Observation").P(side).List("Selections").Take(2).ToArray() is not [var pick] ||
               pick.S("ActionId")!=row.S("ActionId") || pick.P("Treaty").ValueKind!=JsonValueKind.Null ||
               pick.P("SurrenderSlotsRead").ValueKind!=JsonValueKind.Null ||
               !HasRows(pick,"Terms") || pick.List("Terms").Any() ||
               new[]{"OtherEmpireIndex","DiplomaticState","IsAtWar"}.Any(k=>!SameData(pick.P(k),relation.P(k))) ||
               new[]{"CrisisStatus","LastRefuserEmpireIndex","HasStalled","DemandSourcesRead","MustAnswerEnforcedDemand"}
                   .Any(k=>pick.P(k).ValueKind==JsonValueKind.Undefined || !SameData(pick.P(k),conflict.P(k))))return false;
            var projected=pick.List("Demands").ToArray();
            var visible=v.P("Diplomacy").List("Demands").ToArray();
            if(projected.Length!=visible.Length || projected.Zip(visible).Any(x=>
               !WholeObject(x.First,5) || new[]{"Index","TurnCreated","InitiatorEmpireIndex","TargetEmpireIndex","Status"}
                   .Any(k=>!SameData(x.First.P(k),x.Second.P(k)))))return false;
        }
        return true;
    }
}
