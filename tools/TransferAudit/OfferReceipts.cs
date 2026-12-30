using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // One reviewed treaty result followed by one exact menu + clock update.
    // Do not generalize this exception to ExactOrderResult or other recipients.
    static int TreatyOfferWindow(J source,J receiver,J[] stream,J sent,J received,J[] batch,J tool,J[] messages,string body)
    {
        if(batch is not [var issued] || !issued.Equals(tool) || messages is not [var msg] || msg.S("role")!="tool" ||
           msg.P("name").Known() && msg.S("name")!="diplomacy" || msg.S("tool_call_id")!=tool.S("ToolCallId") ||
           tool.S("ToolName")!="diplomacy" || Parse(tool.S("ArgumentsJson")).S("action")!="IgnoreTreaty" ||
           tool.I("OrderRows")!=1 || !ContiguousToolResults(received,batch,1) ||
           TransitRecipient(source,receiver,tool,stream,1,body) is not {Immediate:true} target ||
           !CivicPanelMenu(source,sent,out var previous) || !CivicPanelMenu(receiver,received,out var current) ||
           !previous.Contains("diplomacy") || previous.Contains("grievance") || current.Count!=previous.Count+1 ||
           !current.Contains("grievance") || !previous.IsSubsetOf(current) ||
           RetirementPalette(source,receiver,previous,current) is not {Length:>0} delta)return 0;
        string full=msg.S("content");
        return full.StartsWith(body,StringComparison.Ordinal) &&
            TextRetirementClock(sent.List("messages").LastOrDefault(),full[body.Length..],source.I("Turn"),source.I("EmpireIndex"),
                source.I("Round"),tool.P("Delivery").I("ReturnedFrame"),"",delta,false)?target.Received:0;
    }

    sealed record ReviewedWindow(int Sent,int Received,int Index,int Detail,int Reply,int Extra,int Envelope,bool Proposal,bool Limited);
    readonly List<ReviewedWindow> offeredWindows=[];

    void ReviewOfferEnvelope(ActionWitness w,J action,J tool,J pre,J post,int at,int footer,
        Func<string,int,int,int,string,bool,J> read)
    {
        bool plain=w.Parameters.S("action")=="ProposeMilitaryAgreement" && w.Body.StartsWith("SUCCESS: ",StringComparison.Ordinal);
        if(w.Delivery!=null || w.Phase!=1 || w.Frame<=0 || w.Body.Length is <1 or >4096 ||
           w.Parameters.S("action") is not ("IgnoreTreaty" or "IgnoreAgreement" or "ProposeMilitaryAgreement") ||
           !(plain || w.Body.StartsWith("- **Updated this turn** Money=",StringComparison.Ordinal) ||
             w.Body.StartsWith(PlayerInboxBanner,StringComparison.Ordinal)) ||
           !BoundOrderScope(w,tool) || !OwnSingleActionBound(w,action,tool,0,1,"diplomacy") ||
           !DraftCancellationClock(tool,w.Before,w.After) || !SuccessfulOrder(action) ||
           tool.P("IsEndTurnGate").ValueKind!=System.Text.Json.JsonValueKind.False || tool.S("ErrorCode")!="" ||
           !QueueReceiptKey(tool.S("ReceiptId")) || action.S("ActionId")!=tool.S("ToolCallId") ||
           action.S("PhaseKind")!="Interactive" || action.I("SubPhase")!=w.Round ||
           w.Primary.S("VerificationMessage")!=action.S("VerificationMessage") ||
           pre.S("Stage")!="pre_action" || post.S("Stage")!="post_settle" || pre.I("Seq")<1 ||
           (long)pre.I("Seq")+1!=post.I("Seq") || pre.I("SandboxFrame")!=w.Before.P("Meta").I("SandboxFrame") ||
           post.I("SandboxFrame")!=w.Frame || pre.S("Sha256").Same(post.S("Sha256")) ||
           views.Count(x=>x.S("ActionId")==action.S("ActionId"))!=2 ||
           orders.Count(x=>x.S("ActionId")==action.S("ActionId") || x.S("ReceiptId").Same(action.S("ReceiptId")) ||
                x.I("Turn")==w.T && x.I("EmpireIndex")==w.Seat && x.S("ToolCallId")==tool.S("ToolCallId"))!=1 ||
           tools.Count(x=>x.S("ReceiptId").Same(tool.S("ReceiptId")) ||
                x.I("Turn")==w.T && x.I("EmpireIndex")==w.Seat && x.S("ToolCallId")==tool.S("ToolCallId"))!=1 ||
           !new[]{pre,post}.All(z=>z.S("ActionId")==action.S("ActionId") &&
             z.S("ActionType")==w.Kind && z.S("ToolName")=="diplomacy" && z.I("Turn")==w.T && z.I("Seat")==w.Seat &&
             z.S("Sha256").Length==64 && z.S("Sha256").All(char.IsAsciiHexDigit) &&
             views.Count(x=>x.I("Seq")==z.I("Seq"))==1) || ReadReviewedOffer(w) is not {} f)return;
        int receiver=footer==0?w.ExactReceiver:footer;
        if(footer!=0 && (!f.Treaty || w.ExactReceiver!=0) || !TrespassReceiver(w,tool,receiver) ||
           !directByView.TryGetValue(pre.S("Sha256"),out var first) || !directByView.TryGetValue(post.S("Sha256"),out var last) ||
           !OfferNative(w,f,first,last))return;
        var prior=views.Where(v=>v.I("Seat")==w.Seat && v.I("Turn")==w.T && v.I("Seq")<pre.I("Seq"))
            .OrderByDescending(x=>x.I("Seq")).FirstOrDefault();
        bool detailed;
        if(plain){
            // pre already passed DecodeVerifiedView for this exact path and digest.
            if(footer!=0 || views.Count(v=>v.I("Seq")==prior.I("Seq"))!=1 ||
               !SameQueueObservation(prior,pre) || !PlainMilitaryOffer(w,tool,f,last))return;
            detailed=true;
        }else if(prior.I("Seq")<1 || views.Count(v=>v.I("Seq")==prior.I("Seq"))!=1 ||
           prior.I("SandboxFrame")<0 || prior.I("SandboxFrame")>=pre.I("SandboxFrame") ||
           prior.S("Sha256").Length!=64 || !prior.S("Sha256").All(char.IsAsciiHexDigit) ||
           prior.S("RelativePath")=="" || !OfferEvidence(w,tool,
              read(prior.S("RelativePath"),w.T,w.Seat,prior.I("SandboxFrame"),prior.S("Sha256"),false),f,out detailed))return;
        int reply=checks.Count-1,child=f.Sent?reply-1:-1;
        string[] effect=f.Sent?["Intent","Participants","ProposedAgreement"]:f.Treaty?
            ["Intent","Participants","ClosedTreaty"]:["Intent","Participants","ReviewAgreement","DeclinedAgreement"];
        var lines=checks.Skip(at).ToArray();
        if(at<0 || lines.Length!=effect.Length+(f.Sent?2:1) ||
           lines.Any(x=>x.Seat!=w.Seat || x.Turn!=w.T || x.Round!=w.Round || x.Frame!=w.Frame) ||
           !lines.Take(effect.Length).Select(z=>z.Key).SequenceEqual(effect.Select(k=>"diplomacy."+k)) ||
           lines.Take(effect.Length).Any(c=>c.Stage!="GameEffect" || c.Status!="Match") ||
           checks[reply] is not {Stage:"FeedbackFacts",Key:"diplomacy.Transition",Expected:"shown",Seen:"",Status:"Missing"} ||
           f.Sent && checks[child] is not {Stage:"AgreementFeedback",Key:"CurrentAndProposed",Expected:"terms",Seen:"",Status:"Missing"})return;
        offeredWindows.Add(new(tool.I("ProviderCallSequence"),receiver,outcomes.Count,diplomaticDetailRows.Count,
            reply,child,checks.Count,f.Sent,!detailed && !f.Sent));
        CheckValue("AgreementEnvelope",w.T,w.Seat,w.Round,w.Frame,f.Action,"reviewed","", "UnboundOfferRecipient");
    }

    // After both providers' usual checks. No text or identifying material
    // is retained while waiting. Old declines never replace a Missing row.
    void FinishOfferEnvelopes()
    {
        foreach(var p in offeredWindows){
            if(p.Index<0 || p.Index>=outcomes.Count || p.Index>=directTargets.Count || p.Detail<0 ||
               p.Detail>=diplomaticDetailRows.Count || p.Reply<1 || p.Envelope!=p.Reply+1 || p.Envelope>=checks.Count ||
               p.Proposal && p.Extra!=p.Reply-1 || offeredWindows.Count(x=>x.Index==p.Index || x.Detail==p.Detail || x.Reply==p.Reply)!=1 ||
               calls.Where(c=>c.I("CallSequence")==p.Sent).ToArray() is not [var from] ||
               calls.Where(c=>c.I("CallSequence")==p.Received).ToArray() is not [var to] || !SignPassage(from) || !SignPassage(to))continue;
            var o=outcomes[p.Index];var target=directTargets[p.Index];var detail=diplomaticDetailRows[p.Detail];
            var tag=checks[p.Envelope];var reply=checks[p.Reply];
            bool Here(Check z)=>z.Turn==o.Turn && z.Seat==o.Seat && z.Round==o.Round && z.Frame==o.Frame;
            if(o is not {Action:"diplomatic_action",Tool:"diplomacy",Ordinal:0,Acknowledged:"Match",State:"Match",
                Returned:"Missing",Receipt:"FullBody",FeedbackChecks:1} || o.Sequence!=p.Sent ||
               o.EffectChecks!=(tag.Key=="IgnoreAgreement"?4:3) || target.Evidence.State!="Match" ||
               target.Evidence.Evidence!=(p.Proposal?"TermsProposed":"TermsDeclined") || !ReferenceEquals(o,target.Order) ||
               detail.State!="PrimaryReceiptIncomplete" || detail.Call!=o.Sequence || detail.Turn!=o.Turn ||
               detail.Seat!=o.Seat || detail.Round!=o.Round || detail.Frame!=o.Frame || detail.Ordinal!=0 || detail.Details.Length!=0 ||
               from.I("Turn")!=o.Turn || from.I("EmpireIndex")!=o.Seat || from.I("Round")!=o.Round ||
               to.I("Turn")!=o.Turn || to.I("EmpireIndex")!=o.Seat || to.I("Round")!=o.Round+1 ||
               tag.Stage!="AgreementEnvelope" || tag.Status!="UnboundOfferRecipient" || !Here(tag) || !Here(reply) ||
               reply is not {Stage:"FeedbackFacts",Key:"diplomacy.Transition",Status:"Missing",Expected:"shown",Seen:""} ||
               p.Proposal && (!Here(checks[p.Extra]) || checks[p.Extra] is not
                 {Stage:"AgreementFeedback",Key:"CurrentAndProposed",Status:"Missing",Expected:"terms",Seen:""}))continue;
            var links=byAction.Where(x=>x.Key.Turn==o.Turn && x.Key.Seat==o.Seat &&
                x.Value.Any(v=>ReferenceEquals(v,o))).Take(2).ToArray();
            if(links is not [var link] || link.Value.Count!=1)continue;
            if(p.Limited){checks[p.Envelope]=tag with{Status="OldTransitionOnly",Seen="transition"};continue;}
            var updated=o with{Returned="Match"};
            checks[p.Envelope]=tag with{Status="Match",Seen="reviewed"};
            checks[p.Reply]=reply with{Status="Match",Seen="shown"};
            if(p.Proposal)checks[p.Extra]=checks[p.Extra] with{Status="Match",Seen="terms"};
            outcomes[p.Index]=link.Value[0]=updated;
            directTargets[p.Index]=(updated,target.Evidence);
            diplomaticDetailRows[p.Detail]=p.Proposal?detail with{State="CompanionChecksMatched",Details=[new("AgreementLevels","Match")]}:
                detail with{State="NoCompanionRule"};
        }
        offeredWindows.Clear();
    }
}
