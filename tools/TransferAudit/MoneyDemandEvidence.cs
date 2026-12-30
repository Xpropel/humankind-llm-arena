using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    sealed record ActiveMoneySlot(int Slot,int Amount,bool StoredValidity,bool EffectiveMoneyValidity);
    sealed record OwnMoneySlots(int Viewer,int Target,MoneyLink[] PlayerLinks,ActiveMoneySlot[] NativeOutgoing,
        string GrievanceLinkSource,string Feedback,bool AmountInActionCore,bool PaymentEstablished)
    {
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public ContinuingClaim[]? EarlierUnchanged {get;init;}
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public bool? AmountInPlayerDetail {get;init;}
    }

    static string MoneyBatchReceipt(ActionWitness w,MoneyBatch batch,J tool,bool receiver)
    {
        var d=tool.P("Delivery");
        if(w.Delivery!=null || tool.I("ProviderCallSequence")<1 || !UniqueKeys(d) ||
           new[]{"OrderText","MovementAlert","ReadAlert","PanelAlert"}.Any(k=>d.P(k).Known()) ||
           VerifiedBody(d,w.Body)!=w.Body ||
           w.Body!="SUCCESS: "+batch.Receipt && (d.P("TurnAlert").Known() || !PricedClaimBody(w,batch)) ||
           w.Primary.S("VerificationMessage")!=batch.Receipt)return "UnverifiedMoneyBatch";
        // VerifiedBody may have removed extra host notices. Do not grant an
        // exact receipt for an unrecognized suffix even when the core agrees.
        return receiver && w.ExactReceiver>tool.I("ProviderCallSequence")?"Match":"BoundActionCoreOnly";
    }

    void CheckMoneyBatch(ActionWitness w,J row,J tool,J pre,J post,int position,int count)
    {
        var batch=OwnSingleActionBound(w,row,tool,position,count,"grievance") &&
            TrespassBinding(w,row,tool,pre,post,position,count)?ReadMoneyBatch(w):null;
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,MoneyBatchEffect,"bound",batch==null?"":"bound",
            batch==null?"UnboundBatchMoneyClaims":null);
        if(batch==null)return;
        bool priced=w.Body.Contains('\n');
        var result=MoneyBatchReceipt(w,batch,tool,w.ExactReceiver>0 && TrespassReceiver(w,tool,w.ExactReceiver) &&
            (!priced || SignedMoneyRecipient(w.ExactReceiver)));
        bool timed=result=="BoundActionCoreOnly" && AdditionalClaimReceipt(w,batch,tool,pre,post);
        if(result=="BoundActionCoreOnly" && !timed && !priced)NoteMoneyNotice(w,tool,pre,post);
        bool pricedReceipt=priced && (timed || result=="Match");
        if(pricedReceipt){
            string key=timed?PricedClock:PricedExact;
            CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,MoneyBatchEffect,key,key);
        }else if(timed)CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,MoneyBatchEffect,AdditionalClaimKey,AdditionalClaimKey);
        else CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,MoneyBatchEffect,"exact",result=="Match"?"exact":"",
            w.Delivery??result);
        string detail=pricedReceipt?"ids-links-validity-prices-wallet":"ids-links-validity";
        CheckValue("GrievanceDetail",w.T,w.Seat,w.Round,w.Frame,"BatchIdsAndDemandSlots",detail,
            result is "BoundActionCoreOnly" or "Match"?detail:"",timed?null:w.Delivery??result);
    }

    // PublishedOwnGrievances does not cover UnprovokedAttack. Only the
    // player's published links and ticket attest which grievance led to a
    // slot. The second source proves the active outgoing terms, not payment,
    // opponent acceptance, or the original grievance-to-demand mapping.
    static TargetAssessment MoneyBatchTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] checks)
    {
        if(checks.Where(x=>x.Stage=="GameEffect").ToArray() is not [var row] ||
           row.Status!="Match" || row.Key!=MoneyBatchEffect || row.Turn!=w.T ||
           row.Seat!=w.Seat || row.Round!=w.Round || row.Frame!=w.Frame ||
           ReadMoneyBatch(w) is not {} f || !WitnessPair(a,b,w.T,w.Seat,f.Frame,w.Frame) ||
           a.Scale!=1000 || !(Stamp(b.Snapshot,"BeganUtc")>Stamp(w.Before.P("Meta"),"CapturedAtUtc")) ||
           a.Snapshot.S("Token")=="" || a.Snapshot.S("Token")!=b.Snapshot.S("Token") ||
           a.Snapshot.I("Process")<=0 || a.Snapshot.I("Process")!=b.Snapshot.I("Process"))
            return Unread("UnboundBatchMoneyEndpoints");
        int previous=-1;
        var verified=new List<ActiveMoneySlot>();
        foreach(var (s,v,post) in new[]{(a,w.Before,false),(b,w.After,true)}){
            var raw=s.Snapshot;var sim=s.Actual;var m=v.P("Meta");
            if(raw.I("Version")!=1 || raw.I("DetailSchema")!=3 || raw.I("One")!=s.Scale ||
               raw.I("Turn")!=w.T || raw.I("Frame")!=s.Frame || raw.I("Revision")<0 ||
               raw.I("Tiles")!=(long)s.Width*s.Height || s.Width!=m.I("WorldWidth") || s.Height!=m.I("WorldHeight") ||
               raw.S("Game")!=m.S("GameId") || raw.S("Load")!=m.S("LoadId") ||
               Stamp(raw,"BeganUtc") is not {} begin || Stamp(raw,"Utc") is not {} end || begin>end ||
               !(end<=Stamp(m,"CapturedAtUtc")) ||
               raw.List("Seats").Where(x=>x.I("Seat")==w.Seat).ToArray() is not [var seat] ||
               !seat.B("IsAlive") || seat.P("Simulation").ValueKind!=JsonValueKind.Object || !UniqueKeys(sim) ||
               !Digest(sim.GetRawText()).Same(s.NativeSha256) || !Digest(seat.P("Simulation").GetRawText()).Same(s.NativeSha256) ||
               new[]{"TermReadback","PersonalReadback","BilateralReadback","EconomicReadback","OwnGrievanceReadback"}
                  .Any(k=>raw.I(k)!=1 || sim.I(k)!=1) ||
               !HasRows(sim,"OwnGrievances") || sim.List("OwnGrievances").Any() || !HasRows(sim,"OutgoingDemands") ||
               NativeDecimal(sim.At("Balances.Money"),s.Scale)!=f.Funds ||
               sim.List("Partners").Where(r=>r.I("Peer")==f.Peer).ToArray() is not [var link] ||
               link.I("Viewer")!=w.Seat || link.S("State")!="Peace" || link.I("Since")!=f.Since ||
               !FieldFalse(link,"Stalled") || link.I("Updated")<=previous || link.I("Updated")>sim.I("Frame") ||
               post && link.I("Updated")<=a.Frame)return Unread("UnboundOwnBatchMoneySource");
            previous=link.I("Updated");
            var sent=sim.List("OutgoingDemands").ToArray();
            if(sent.Length!=f.Previous.Length+(post?f.Links.Length:0))return Unread("OtherOrMissingOutgoingDemands");
            if(f.Previous.Length>0 && !StableOutgoingMoney(a.Actual.List("OutgoingDemands").ToArray(),sent,f,w.Seat,w.T))
                return Unread("UnconfirmedEarlierMoneySlots");
            if(!post)continue;
            foreach(var selection in f.Links){
                if(sent.Where(d=>d.I("Slot")==selection.Slot).ToArray() is not [var term] ||
                   PublishedRetainedMoney(term,w.Seat,f.Peer,w.T) is not {} money ||
                   money.Facts.Kind!=MoneyBatchType || money.Facts.Count!=1 || money.Facts.Date!=w.T ||
                   money.Facts.Money!=selection.Amount)return Unread("NoUniqueEffectiveOutgoingMoneyTerm");
                verified.Add(new(money.Slot,(int)money.Facts.Money,money.Stored,true));
            }
        }
        var receipt=checks.Where(x=>x.Stage=="FeedbackFacts" && x.Key==MoneyBatchEffect && x.Turn==w.T &&
            x.Seat==w.Seat && x.Round==w.Round && x.Frame==w.Frame).ToArray();
        bool tagged=receipt is [{Status:"Match",Expected:PricedClock or PricedExact}];
        bool priced=tagged && receipt[0].Seen==receipt[0].Expected && PricedClaimBody(w,f) &&
            (receipt[0].Expected==PricedClock?w.ExactReceiver==0:w.ExactReceiver>0);
        string state=tagged?(priced?(receipt[0].Expected==PricedClock?"SignedAddedPricesWithMenuAndExpiry":"FullAddedPrices"):
            "Unconfirmed"):!w.Body.Contains('\n') && receipt is [{Status:"Match",Expected:AdditionalClaimKey,Seen:AdditionalClaimKey}] &&
            f.Previous.Length>0?"SignedAddedLinksWithMenuAndExpiry":
            !w.Body.Contains('\n') && receipt is [{Status:"Match"}]?"FullExact":
            receipt is [{Status:"BoundActionCoreOnly"}]?"ActionCoreOnly":"Unconfirmed";
        return Observed(true,f.Previous.Length==0?"OwnOutgoingMoneySlotsAndEffectiveValidity":
            "OwnAddedMoneySlotsWithUnchangedEarlierTerms") with{
            OwnMoneyDemandSlots=new(w.Seat,f.Peer,f.Links,verified.OrderBy(k=>k.Slot).ToArray(),
                "PlayerViewsAndActionTicketOnly",state,false,false){EarlierUnchanged=f.Previous.Length==0?null:f.Previous,
                    AmountInPlayerDetail=priced?true:null}};
    }
}
