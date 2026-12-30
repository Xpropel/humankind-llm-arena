using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Aggregate only. Both envelopes are produced in this trial after CompareMessages
    // has checked the receiving provider. Never promote a notice to ExactReceiver.
    sealed record NoticeTotals(int Candidates,int Verified,int Unverified,long SignedChars,long HostSuffixChars,long LinkCount);
    sealed record NoticeBindingReport(bool Closed,NoticeTotals AgreementReduction,NoticeTotals MoneyDemandLinks)
    {
        public bool DiagnosticOnly=>true;
        public int FeedbackCredit=>0;
        public int TargetCredit=>0;
        public int ScoreCredit=>0;
        public string Scope=>"Only previously uncredited signed cores with an exact host suffix in the immediate same-seat request. "+
            "UTC completion and elapsed times bound tool placement with a 0.005 ms rounding margin. Send time is not observed. "+
            "Agreement levels use both parties' native readings. Demand links use player views and ticket only. "+
            "Native outgoing terms attest effective validity. No quoted amount in the action core, payment, acceptance or tactical result is inferred.";
    }

    NoticeBindingReport DiplomaticNoticeBindings(ReductionNotice[] reductions,ClaimNotice[] claims)
    {
        bool closed=!live && !preparation && m.S("Status")=="Completed";
        NoticeTotals Count(bool money)
        {
            int total=0,verified=0;
            long signed=0,added=0,links=0;
            foreach(var (o,p) in directTargets){
                if(money ? o is not {Action:"grievance_action_batch",Tool:"grievance",Returned:"BoundActionCoreOnly"} ||
                           p.Evidence!="OwnOutgoingMoneySlotsAndEffectiveValidity"
                         : o is not {Action:"diplomatic_action",Tool:"diplomacy",Returned:"MissingExactReceiver"} ||
                           p.Evidence!="BothPartiesReportOneAgreementLevelReduced")continue;
                total++;
                if(!closed || o is not {Ordinal:0,Receipt:"FullBody",FeedbackChecks:1,Issues:0} ||
                   o.EffectChecks!=(money?1:3) || !ConfirmedTarget((o,p)) || Specific(o) ||
                   !Timed(o.Before,o.After) || o.Sequence<1 || o.Round<1 ||
                   directTargets.Count(t=>t.Order.Sequence==o.Sequence)!=1 ||
                   outcomes.Where(x=>x.Sequence==o.Sequence).Take(2).ToArray() is not [var original] ||
                   !ReferenceEquals(o,original))continue;

                int receiver,chars,extra,count;
                if(money){
                    if(claims.Where(row=>row.Call==o.Sequence).Take(2).ToArray() is not [var c] ||
                       c.Diagnostic!="SignedLinksWithGrievanceRemovalClockAndPassiveNotice" || c.Original!=o.Returned ||
                       c.Turn!=o.Turn || c.Seat!=o.Seat || c.Round!=o.Round || c.Input!=o.InputFrame || c.Frame!=o.Frame ||
                       c.Links is <2 or >8 || p.OwnMoneyDemandSlots is not {Feedback:"ActionCoreOnly",
                           GrievanceLinkSource:"PlayerViewsAndActionTicketOnly",AmountInActionCore:false,
                           PaymentEstablished:false,EarlierUnchanged:null,AmountInPlayerDetail:null} slots ||
                       slots.Viewer!=o.Seat || slots.Target==o.Seat || slots.Target<0 ||
                       slots.PlayerLinks.Length!=c.Links || slots.NativeOutgoing.Length!=c.Links ||
                       slots.PlayerLinks.Select(x=>x.Grievance).Distinct().Count()!=c.Links ||
                       slots.PlayerLinks.Select(x=>x.Slot).Distinct().Count()!=c.Links ||
                       slots.PlayerLinks.Any(x=>x.Amount<=0 || slots.NativeOutgoing.Count(n=>n.Slot==x.Slot &&
                           n.EffectiveMoneyValidity && n.Amount==x.Amount)!=1))continue;
                    (receiver,chars,extra,count)=(c.Receiver,c.SignedChars,c.AddedChars,c.Links);
                }else{
                    if(reductions.Where(row=>row.Call==o.Sequence).Take(2).ToArray() is not [var r] ||
                       r is not {Diagnostic:"SignedReductionAndMenuClock",FeedbackCredit:0,Receiver:int to,
                           SignedChars:int core,SuffixChars:int suffix} || r.Original!=o.Returned ||
                       r.Turn!=o.Turn || r.Seat!=o.Seat || r.Round!=o.Round || r.InputFrame!=o.InputFrame ||
                       r.Frame!=o.Frame || p.OwnMoneyDemandSlots!=null)continue;
                    (receiver,chars,extra,count)=(to,core,suffix,0);
                }
                if(receiver<=o.Sequence || chars<1 || extra<1 ||
                   reductions.Count(r=>r.Call==o.Sequence || r.Receiver==receiver)+
                   claims.Count(c=>c.Call==o.Sequence || c.Receiver==receiver)!=1 ||
                   !DiplomaticNoticePair(o,p,receiver,chars,extra,money))continue;
                verified++;
                signed+=chars;added+=extra;links+=count;
            }
            return new(total,verified,total-verified,signed,added,links);
        }
        return new(closed,Count(false),Count(true));
    }

    // The telemetry clock records a completion and an elapsed value rounded to
    // 0.01 ms. Compare integer ticks with the full half-step margin. This gives
    // a necessary upper bound on submission, never a measured send timestamp.
    static (DateTimeOffset Done,decimal Ms)? NoticePeriod(J call)
    {
        if(!DecisionKeys(call) || DecisionUtc(call,"TimestampUtc") is not {} done ||
           call.P("TotalElapsedMs").D() is not decimal ms || ms<=0 || ms!=decimal.Round(ms,2) ||
           done.Ticks/10000m-0.005m<ms)return null;
        return (done,ms);
    }

    bool DiplomaticNoticeClock(Outcome o,int receiver,J issued,J received,J tool)
    {
        static bool Before(DateTimeOffset t,(DateTimeOffset Done,decimal Ms) call)=>
            (call.Done-t).Ticks/10000m-0.005m>=call.Ms;
        if(NoticePeriod(issued) is not {} a || NoticePeriod(received) is not {} b ||
           !DecisionKeys(tool) || DecisionUtc(tool,"TimestampUtc") is not {} written ||
           a.Done>written || !Before(written,b))return false;
        foreach(var c in calls){
            if(c.I("EmpireIndex")!=o.Seat)continue;
            int n=c.I("CallSequence");
            if(n==o.Sequence || n==receiver)continue;
            if(n>o.Sequence && n<receiver)return false;
            if(c.I("Turn")!=o.Turn)continue;
            if(NoticePeriod(c) is not {} other ||
               !(n<o.Sequence ? Before(other.Done,a) : Before(b.Done,other)))return false;
        }
        return true;
    }

    bool DiplomaticNoticePair(Outcome o,TargetAssessment p,int receiver,int chars,int extra,bool money)
    {
        J Provider(int seq,int round)=>transitProviders.Contains(seq) &&
            calls.Where(c=>c.I("CallSequence")==seq).Take(2).ToArray() is [var call] && SignPassage(call) &&
            call.I("Turn")==o.Turn && call.I("EmpireIndex")==o.Seat && call.I("Round")==round &&
            call.I("CallIndexWithinTurn")==round && call.I("SubPhaseIndex")==1 && call.S("PhaseKind")=="Interactive"
                ?call:default;
        if(tools.Where(t=>t.I("ProviderCallSequence")==o.Sequence).Take(2).ToArray() is not [var tool] ||
           !DiplomaticNoticeClock(o,receiver,Provider(o.Sequence,o.Round),Provider(receiver,o.Round+1),tool) ||
           tool.S("ToolName")!=o.Tool || tool.I("Turn")!=o.Turn || tool.I("EmpireIndex")!=o.Seat ||
           tool.I("Round")!=o.Round || tool.At("Delivery.Schema").D()!=1 || tool.At("Delivery.BodyChars").D()!=chars ||
           tool.At("Delivery.InputFrame").D()!=o.InputFrame || tool.At("Delivery.ReturnedFrame").D()!=o.Frame ||
           tool.S("ToolCallId")=="" || !byAction.TryGetValue((o.Turn,o.Seat,tool.S("ToolCallId")),out var entries) ||
           entries is not [var entry] || !ReferenceEquals(o,entry))return false;
        if(money){
            if(!moneyNoticeWindows.TryGetValue(tool,out var w) || w.Signed!=chars || w.Added!=extra ||
               !w.Echo.Immediate || w.Echo.Issued!=o.Sequence || w.Echo.Received!=receiver ||
               w.Echo.ActionSha!=Digest(tool.S("ToolCallId")) || w.Echo.ReceiptSha!=Digest(tool.S("ReceiptId")))return false;
        }else if(!reductionSuffixes.TryGetValue(o.Sequence,out var r) || r!=(receiver,extra))return false;

        // Tie the direct evidence back to exactly the two indexed reads used for
        // this action. No lookup by matching price, partner name or frame alone.
        var pair=views.Where(v=>v.I("Turn")==o.Turn && v.I("Seat")==o.Seat &&
            v.S("ActionId")==tool.S("ToolCallId")).Take(3).ToArray();
        bool At(string stage,int frame,string sha,Observation? point)=>
            point!=null && point.Turn==o.Turn && point.Seat==o.Seat && point.Frame==frame &&
            pair.Count(v=>v.S("Stage")==stage && v.I("SandboxFrame")==frame && v.S("Sha256").Same(sha) &&
                v.S("ToolName")==o.Tool && v.S("ActionType")==o.Action)==1;
        return pair.Length==2 && p.Pre is {} pre && p.Post is {} post && !pre.Same(post) &&
            At("pre_action",o.InputFrame,pre,o.Before) && At("post_settle",o.Frame,post,o.After) &&
            directByView.TryGetValue(pre,out var a) && directByView.TryGetValue(post,out var b) &&
            WitnessPair(a,b,o.Turn,o.Seat,o.InputFrame,o.Frame) &&
            a.NativeSha256==p.NativeBefore && b.NativeSha256==p.NativeAfter &&
            game!="" && load!="" && new[]{a,b}.All(s=>s.Snapshot.S("Game")==game && s.Snapshot.S("Load")==load);
    }
}
