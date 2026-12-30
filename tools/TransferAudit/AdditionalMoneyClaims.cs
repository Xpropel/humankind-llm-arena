using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Only an unchanged, already active one-to-one set of same-party money terms
    // may coexist with a newly reviewed batch. Never pair demands by price.
    sealed record ContinuingClaim(int Grievance,int Made,int Slot,int Created,int Amount);
    static ContinuingClaim[]? ExistingMoneyClaims(ActionWitness w,int peer,int prior,int total,int[] reviewed)
    {
        var before=w.Before.P("Diplomacy");var after=w.After.P("Diplomacy");
        var old=before.List("Grievances").ToArray();var now=after.List("Grievances").ToArray();
        bool Indexed(J[] rows,int size)=>rows.Length==size && rows.All(x=>x.I("Index")>=0) &&
            rows.Select(x=>x.I("Index")).Distinct().Count()==size;
        if(prior<=0 || total-prior!=reviewed.Length ||
           !Indexed(old,total) || !Indexed(now,total) ||
           !Indexed(before.List("Demands").ToArray(),prior) || !Indexed(after.List("Demands").ToArray(),total) ||
           !old.Select(x=>x.I("Index")).Order().SequenceEqual(now.Select(x=>x.I("Index")).Order()) ||
           !old.Where(x=>x.P("LinkedDemandIndex").D()==-1).Select(x=>x.I("Index")).Order()
               .SequenceEqual(reviewed.Order()))return null;
        var keep=new List<ContinuingClaim>();
        var covered=new HashSet<int>();
        foreach(var card in old.Where(x=>!reviewed.Contains(x.I("Index")))){
            int id=card.I("Index"),slot=card.I("LinkedDemandIndex");
            int born=card.I("TurnCreated"),life=card.I("MaxDuration");
            var entity=card.P("TargetEntityGuid");
            if(slot<0 || !covered.Add(slot) || born<0 || born>=w.T || life<=0 || (long)w.T-born>=life ||
               card.I("AggrievedEmpireIndex")!=w.Seat || card.I("OffenderEmpireIndex")!=peer ||
               !card.B("IsCurrentlyValid") || card.S("Status")!="Active" || !FieldFalse(card,"Renounced") ||
               !FieldFalse(card,"OverridedByDemand") || card.S("GrievanceType")!=MoneyBatchType ||
               card.S("TargetGainType")!="Money" || card.P("TargetTerritoryIndex").D()!=-1 ||
               card.P("TargetGainParamName").ValueKind!=JsonValueKind.String || card.S("TargetGainParamName")!="" ||
               entity.ValueKind!=JsonValueKind.Null && JoinedNumber(entity)=="" ||
               !Price39(card,"MoneyValue",out var amount) || card.P("MoneyValue").D()!=amount ||
               amount is <=0 or >int.MaxValue || decimal.Truncate(amount)!=amount ||
               now.Where(x=>x.I("Index")==id).ToArray() is not [var current] || !SameData(card,current) ||
               before.List("Demands").Where(x=>x.I("Index")==slot).ToArray() is not [var first] ||
               after.List("Demands").Where(x=>x.I("Index")==slot).ToArray() is not [var last] ||
               !SameData(first,last) || PricedTerm(first,w.Seat,peer,w.T,false) is not {Count:1,Kind:MoneyBatchType} term ||
               term.Date<born || term.Date>=w.T || term.Money!=amount ||
               first.P("TargetTerritoryIndex").D()!=-1 || first.P("TargetGainParamName").ValueKind!=JsonValueKind.String ||
               new[]{"IncomingReference","ConversionGain","ConversionGainExact","WarScoreCost","WarScoreCostExact"}
                   .Any(k=>first.P(k).ValueKind!=JsonValueKind.Null))return null;
            keep.Add(new(id,born,slot,term.Date,(int)amount));
        }
        return keep.Count==prior?keep.OrderBy(k=>k.Slot).ToArray():null;
    }

    static bool StableOutgoingMoney(J[] start,J[] current,MoneyBatch batch,int viewer,int turn)
    {
        foreach(var retained in batch.Previous){
            if(start.Where(x=>x.I("Slot")==retained.Slot).ToArray() is not [var old] ||
               current.Where(x=>x.I("Slot")==retained.Slot).ToArray() is not [var term] ||
               !SameData(old,term) || PublishedRetainedMoney(term,viewer,batch.Peer,turn) is not {} price ||
               price.Facts.Kind!=MoneyBatchType || price.Facts.Count!=1 ||
               price.Facts.Date!=retained.Created || price.Facts.Money!=retained.Amount)return false;
        }
        return true;
    }

    const string AdditionalClaimKey="new-ids-links-validity-and-clock";
    readonly Dictionary<J,MoneyNoticeWindow> extraClaimWindows=[];

    // The menu and clock are outside the signed payload. Neither can supply
    // a missing id, link, validity or any material condition of the order.
    bool AdditionalClaimReceipt(ActionWitness w,MoneyBatch batch,J tool,J pre,J post)
    {
        if(batch.Previous.Length==0 || w.ExactReceiver!=0 ||
           !extraClaimWindows.TryGetValue(tool,out var notice) || notice.Signed!=w.Body.Length ||
           w.Body!="SUCCESS: "+batch.Receipt && (!PricedClaimBody(w,batch) || !SignedMoneyRecipient(notice.Echo.Received)) ||
           !notice.Echo.Immediate || notice.Echo.Issued!=tool.I("ProviderCallSequence") ||
           !TrespassReceiver(w,tool,notice.Echo.Received) || tool.At("Delivery.TurnAlert").Known() ||
           tools.Count(x=>x.S("ReceiptId").Same(tool.S("ReceiptId")))!=1 ||
           orders.Count(x=>x.S("ReceiptId").Same(tool.S("ReceiptId")))!=1 ||
           views.Count(x=>x.I("Seq")==pre.I("Seq") || x.I("Seq")==post.I("Seq"))!=2)return false;
        foreach(var v in new[]{w.Before,w.After}){
            var m=v.P("Meta");var f=v.P("Military");var n=v.P("EventsAndNotifications");
            if(!HasRows(m,"MandatoryTurnBlockers") || m.List("MandatoryTurnBlockers").Any() ||
               !HasRows(f,"ActiveBattles") || f.List("ActiveBattles").Any() ||
               !HasRows(n,"PendingNarrativeEvents") || n.List("PendingNarrativeEvents").Any() ||
               n.B("HasPendingNarrativeChoice"))return false;
        }
        return true;
    }
}
