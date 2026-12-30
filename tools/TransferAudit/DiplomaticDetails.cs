internal sealed partial class Trial
{
    // Companion checks live outside FeedbackFacts. Report their limitations separately.
    // Only fixed category/status labels are exported. Never copy user-visible text or negotiated amounts.
    private sealed record DiplomaticChild(string Topic,string Status);
    private sealed record DiplomaticDetail(int Call,int Turn,int Seat,int Round,int Ordinal,int InputFrame,int Frame,
        string Kind,string State,DiplomaticChild[] Details);
    private readonly List<DiplomaticDetail> diplomaticDetailRows=[];

    private void NoteDiplomaticDetails(Outcome item,Check[] rows)
    {
        if(item.Action is not ("diplomatic_action" or "configure_surrender_terms"))return;
        var facts=rows.Where(x=>x.Stage is "GameEffect" or "FeedbackFacts").ToArray();
        var extra=rows.Where(x=>x.Stage is "AgreementFeedback" or "AllianceFeedback" or "RequestedPrice" or
            "WithdrawalDetails" or "DiplomaticReceiptDetail" or "DiplomaticWarAlert").ToArray();
        bool scoped=item.Sequence>0 && item.Turn>0 && item.Seat>=0 && item.Round>0 && item.Ordinal>=0 &&
            item.InputFrame>=0 && item.Frame>item.InputFrame &&
            item.Tool==(item.Action=="diplomatic_action"?"diplomacy":"surrender_terms") &&
            facts.Concat(extra).All(c=>c.Turn==item.Turn && c.Seat==item.Seat && c.Round==item.Round && c.Frame==item.Frame);
        var expected=new List<(string Stage,string Key,string Topic)>();
        bool Has(string key)=>facts.Any(c=>c.Stage=="GameEffect" && c.Key==key);
        if(Has("diplomacy.ProposedAgreement"))expected.Add(("AgreementFeedback","CurrentAndProposed","AgreementLevels"));
        if(Has("diplomacy.SignedAlliance"))expected.Add(("AllianceFeedback","SimultaneousChanges","AllianceLevels"));
        if(Has("WithdrawnMoneyClaim"))expected.Add(("RequestedPrice","WithdrawnMoneyClaim","WithdrawalPrice"));
        if(Has("WithdrawnTerritoryClaim"))expected.Add(("WithdrawalDetails","RegionAndGrievance","WithdrawalRegion"));
        if(Has("EndWarSignature"))expected.Add(("DiplomaticReceiptDetail","EndWarSignature","PeaceTerms"));
        if(Has("IncomingWarDemand")){
            expected.Add(("DiplomaticReceiptDetail","IncomingWarDemand","IncomingTerms"));
            expected.Add(("DiplomaticWarAlert","NewOpponent","NewOpponent"));
        }
        bool ambiguous=expected.Count>(Has("IncomingWarDemand")?2:1) ||
            (expected.Count>0 && item.Action!="diplomatic_action") ||
            facts.Where(c=>c.Stage=="GameEffect").GroupBy(c=>c.Key).Any(g=>g.Count()!=1) ||
            extra.Any(c=>!expected.Any(k=>k.Stage==c.Stage && k.Key==c.Key));
        if(expected.Count>0){
            string feedback=Has("diplomacy.ProposedAgreement") || Has("diplomacy.SignedAlliance") ?
                "diplomacy.Transition":expected[0].Topic=="WithdrawalRegion"?"WithdrawnTerritoryClaim":expected[0].Key;
            ambiguous|=item.EffectChecks!=3 || item.FeedbackChecks!=1 || !Has("diplomacy.Intent") ||
                !Has("diplomacy.Participants") || !facts.Any(c=>c.Stage=="FeedbackFacts" && c.Key==feedback);
        }
        string Report(string stage,string key){
            var list=extra.Where(c=>c.Stage==stage && c.Key==key).ToArray();
            if(list.Length!=1)return list.Length==0?"NotChecked":"Ambiguous";
            return list[0].Status switch{
                "Match"=>"Match","ReceiptOnly"=>"ReceiptOnly","TransitionOnly"=>"TransitionOnly",
                "HistoricalPriceOmitted"=>"HistoricalPriceOmitted","TerritoryOmitted"=>"TerritoryOmitted",
                "DemandAndCrisisFirstLine"=>"DemandAndCrisisFirstLine","Mismatch"=>"Mismatch",
                "NoFollowingRequest" or "WakeBoundary" or "LastBatch" or "Pending"=>"NoImmediateReceipt",
                _=>"Unverified"};
        }
        var limited=expected.Select(k=>new DiplomaticChild(k.Topic,Report(k.Stage,k.Key))).ToArray();
        bool receipt=item.Returned=="Match" && item.Receipt=="FullBody";
        string state=!scoped || ambiguous?"Unbound":
            item.Acknowledged!="Match" || item.State!="Match" ||
            item.EffectChecks<1 || facts.Count(c=>c.Stage=="GameEffect" && c.Status=="Match")!=item.EffectChecks ||
            facts.Count(c=>c.Stage=="GameEffect")!=item.EffectChecks?"UnverifiedEffect":
            item.Receipt!="FullBody"?"NoImmediateBody":
            !receipt || item.FeedbackChecks<1 || facts.Count(c=>c.Stage=="FeedbackFacts")!=item.FeedbackChecks ||
            facts.Count(c=>c.Stage=="FeedbackFacts" && c.Status=="Match")!=item.FeedbackChecks?"PrimaryReceiptIncomplete":
            limited.Length==0?"NoCompanionRule":limited.Any(d=>d.Status!="Match")?"CompanionIncomplete":"CompanionChecksMatched";
        if(state is "Unbound" or "UnverifiedEffect" or "NoImmediateBody" or "PrimaryReceiptIncomplete")limited=[];
        diplomaticDetailRows.Add(new(item.Sequence,item.Turn,item.Seat,item.Round,item.Ordinal,item.InputFrame,
            item.Frame,item.Action,state,limited));
    }
}
