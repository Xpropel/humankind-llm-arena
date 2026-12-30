using System.Text.Json;
using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    // Separate from WakeReceipt and released-signing. A first prompt is not a tool response.
    sealed record PeaceHistory(int Turn,int Seat,int Source,int Frame,int? NextSeatCall,int SourceIssues,string Status);

    object PeaceHistoryReport(Func<J,J> request,Func<string,int,int,int,string,bool,J> read,Func<bool> resumed)
    {
        var rows=new List<PeaceHistory>();
        bool closed=!live && !preparation && m.S("Status")=="Completed";
        bool? interrupted=null;
        foreach(var a in orders.Where(a=>closed && a.S("PhaseKind")=="WakeUp" && a.S("ActionType")=="diplomatic_action" &&
                a.S("Outcome")=="Applied" && a.At("Parameters.action").Value()=="SignTreaty")){
            int t=a.I("Turn"),e=a.I("EmpireIndex"),r=a.I("Round"),p=a.I("SubPhaseIndex");
            // Index the existing assessment, leaving alliance signatures to their own audit.
            if(views.Where(z=>z.I("Turn")==t && z.I("Seat")==e && z.S("ActionId")==a.S("ActionId") &&
                z.S("Stage")=="post_settle").ToArray() is not [var end])continue;
            int f=end.I("SandboxFrame");
            var batch=tools.Where(k=>k.S("ReceiptId").Same(a.S("ReceiptId"))).ToArray();
            if(batch is not [var tool] || tool.S("ToolName")!="diplomacy")continue;
            int seq=tool.I("ProviderCallSequence");
            var targets=directTargets.Where(z=>z.Order.Sequence==seq && z.Order.Turn==t && z.Order.Seat==e &&
                z.Order.Round==r && z.Order.Action=="diplomatic_action" && z.Order.Frame==f).ToArray();
            if(targets is not [var link] || link.Evidence.Evidence!="IncomingEndWarSignedAndPeaceOnBothSides")continue;
            J next=calls.Where(c=>c.I("EmpireIndex")==e && c.I("CallSequence")>seq).OrderBy(c=>c.I("CallSequence")).FirstOrDefault();
            string status;
            try{
                interrupted??=resumed();
                status=interrupted.Value?"ContinuationNotAssessed":!ConfirmedTarget(link)?"UnboundSource":
                    PeaceHistoryState(a,tool,link.Order,link.Evidence,next,request,read);
            }catch(Exception ex) when(ex is IOException or InvalidDataException or JsonException or ArgumentException or
                UnauthorizedAccessException or FormatException or InvalidOperationException or OverflowException){
                status="EvidenceUnavailable";
            }
            rows.Add(new(t,e,seq,f,next.Known()?next.I("CallSequence"):null,link.Order.Issues,status));
        }
        return new{DiagnosticOnly=true,ScoreCredit=0,FeedbackCredit=0,ToolBodyCredit=0,OrderCredit=0,HistoricalChanges=0,
            Scope="Completed runs. Existing two-sided EndWar evidence only. Exact first-user suffix and claim are separate from delivery of the signing tool.",
            Limit="No assertion about process identity, missing history, historical eligibility, reading or a later turn. Unlisted orders are unassessed.",
            Rows=rows};
    }

    // Check the mode and limits in the actual call. A configured high ceiling
    // alone cannot prove that the sender used the equal-budget policy.
    static bool PeacePolicy(J c)
    {
        var b=c.P("BudgetCheck");
        int available=c.I("EffectiveInputBudgetTokens"),window=c.I("ConfiguredContextWindowTokens");
        int reserve=c.I("EffectiveOutputReserveTokens");
        return c.S("BudgetMode")=="EqualBudgetResearch" && b.S("Mode")=="EqualBudgetResearch" &&
            available>32000 && window>0 && reserve>0 && (long)available+reserve<=window &&
            c.I("EffectiveInputTokenCap")==available && b.I("ContextWindow")==window &&
            b.I("InputLimit")==available && b.I("OutputReserve")==reserve &&
            b.I("ActualInput")==c.I("PromptTokens") && b.I("ActualInput")>0 && b.I("ActualInput")<=available;
    }

    static bool PeaceStandings(J view,int seat,J[] rows)
    {
        var m=view.P("Meta");
        if(!HasRows(m,"KnownFameStandings") ||
            rows.Any(x=>x.ValueKind!=K.Object || x.I("EmpireIndex")<0 ||
                x.I("EmpireIndex")>=m.I("NumberOfMajorEmpires") ||
                x.P("IsSelf").ValueKind!=(x.I("EmpireIndex")==seat?K.True:K.False)) ||
            rows.Select(x=>x.I("EmpireIndex")).Distinct().Count()!=rows.Length ||
            !HasRows(view.P("Diplomacy"),"MajorRelations") ||
            view.P("Diplomacy").List("MajorRelations").Any(x=>x.ValueKind!=K.Object))return false;
        if(m.P("FameLeaderboardEnabled").ValueKind==K.True)return true;
        var info=m.P("EmpireInfo");
        return !m.P("OwnFameRank").Known() && !info.P("RankSinceTurn").Known() &&
            !info.P("BaselineRank").Known() && !info.P("BaselineTurn").Known() && info.S("FameTrend")=="" &&
            rows.All(x=>!x.P("Rank").Known() && (x.B("IsSelf") || !x.P("Fame").Known() && !x.P("FameExact").Known()));
    }

    bool PeaceWire(J c,J doc,out WireMeasure wire)
    {
        int seq=c.I("CallSequence");
        var profile=AuditProfile(m.P("RedactedConfig"),c.I("EmpireIndex"));
        wire=wireMeasures.GetValueOrDefault(seq)??new("Missing");
        return seq>0 && calls.Count(k=>k.I("CallSequence")==seq)==1 && transitProviders.Contains(seq) && SignPassage(c) && PeacePolicy(c) &&
            profile.S("ProviderName")=="XS" && profile.S("Model")==RelayModel && FieldFalse(profile,"Stream") &&
            profile.B("ParallelToolCalls") && profile.B("RequireServedModelMatch") && c.I("Attempts")==1 && RetriesMatch(c,profile) &&
            c.At("BudgetCheck.Enforced").ValueKind==K.True && !c.At("BudgetCheck.PreflightViolation").Known() &&
            !c.At("BudgetCheck.PostflightViolation").Known() && wire.Binding=="Bound" && UniqueKeys(doc) &&
            c.S("RequestedModel")==RelayModel && doc.S("model")==RelayModel && doc.P("stream").ValueKind==K.False &&
            Digest(doc.GetRawText())==c.S("RequestSha256") && CivicPanelMenu(c,doc,out _);
    }

    static bool PeaceSelection(ActionWitness w,J tool,int peer)
    {
        foreach(var (v,side) in new[]{(w.Before,"Input"),(w.After,"Returned")}){
            var rel=Peer(v,w.Seat,peer);var treaty=rel.At("Conflict.Treaty");
            if(tool.P("Observation").P(side).List("Selections").ToArray() is not [var pick] ||
               pick.S("ActionId")!=tool.S("ToolCallId") || pick.I("OtherEmpireIndex")!=peer ||
               pick.S("DiplomaticState")!=rel.S("DiplomaticState") || pick.P("IsAtWar").ValueKind!=rel.P("IsAtWar").ValueKind)return false;
            if(side=="Returned"){
                if(pick.P("Treaty").ValueKind!=K.Null)return false;
            }else if(treaty.P("TurnRefused").ValueKind!=K.Null || !WholeObject(pick.P("Treaty"),6) ||
                new[]{"Category","Status","InitiatorEmpireIndex","SignerEmpireIndex","TurnProposed","TurnRefused"}.Any(k=>
                    pick.P("Treaty").P(k).ValueKind==K.Undefined || !SameData(pick.P("Treaty").P(k),treaty.P(k))))return false;
        }
        return true;
    }

    // Only the two independently reproducible bodies. No read notice or unknown trailing text.
    static bool PeaceBody(ActionWitness w,J a,J tool,ClosureFacts rule)
    {
        string? line=ReviewedPeaceLine(w,rule);
        var d=tool.P("Delivery");
        if(line==null || line!="SUCCESS: "+a.S("VerificationMessage") || !UpperDigest(d.S("BodySha256")) ||
           new[]{"ReadAlert","MovementAlert","PanelAlert","OrderText"}.Any(k=>d.P(k).Known()))return false;
        string alert=$"\n- [War status changed] E{rule.Peer} is no longer at war with you. Current relationship Peace. Check city control and resource access.";
        return VerifiedBody(d,line)==line || VerifiedBody(d,line+alert)==line+alert;
    }

    bool PeaceView(J v,int turn,int seat,int peer,int frame,J initial)
    {
        var z=v.P("Meta");var standings=z.List("KnownFameStandings").ToArray();
        return PeaceStandings(v,seat,standings) && SignScope(v,turn,seat,peer,frame) && v.P("Diplomacy").I("GrievanceViewerEmpireIndex")==seat &&
            v.At("Map.HexTilesIncluded").ValueKind==K.True && (long)z.I("WorldWidth")*z.I("WorldHeight")<=int.MaxValue &&
            JoinedNumber(z.P("EmpireGuid"))!="" && z.I("WorldWidth")>0 && z.I("WorldHeight")>0 &&
            z.P("WorldWrap").ValueKind is K.True or K.False &&
            new[]{"EmpireGuid","WorldWidth","WorldHeight","WorldWrap"}.All(k=>SameData(z.P(k),initial.P(k))) &&
            standings.Where(x=>x.B("IsSelf") || x.I("EmpireIndex")==seat).ToArray() is [var own] &&
            own.I("EmpireIndex")==seat && own.B("IsAlive") && own.B("IsSelf") &&
            standings.Any(x=>x.I("EmpireIndex")==peer && x.B("IsAlive") && x.P("IsSelf").ValueKind==K.False) &&
            Peer(v,seat,peer).At("Conflict.RelationState").Value()==Peer(v,seat,peer).S("DiplomaticState");
    }

    string PeaceHistoryState(J a,J tool,Outcome x,TargetAssessment proof,J next,Func<J,J> request,Func<string,int,int,int,string,bool,J> read)
    {
        int t=x.Turn,e=x.Seat,r=x.Round,seq=x.Sequence,p=a.I("SubPhaseIndex");
        var cfg=m.P("RedactedConfig");int rounds=cfg.I("PlayerRoundsPerTurn"),limit=cfg.I("TacticalWakeUpRounds");
        string id=a.S("ReceiptId"),key=a.S("ActionId");
        if(t<1 || t==int.MaxValue || p<2 || rounds is <1 or >100 || limit is <1 or >40 || r<1 || r>limit ||
           x.Ordinal!=0 || x.Tool!="diplomacy" || x.Returned!="NoFollowingRequest" || x.Receipt!="NoFollowingRequest" ||
           !cfg.B("RequireManualBattles") || !cfg.P("ContextBudget").B("EqualBudgetResearchMode") ||
           a.I("SubPhase")!=(p-1L)*20+r || !QueueReceiptKey(id) || key!=tool.S("ToolCallId") ||
           tools.Count(y=>y.S("ToolCallId")==key)!=1 || tools.Count(y=>y.I("ProviderCallSequence")==seq)!=1 ||
           orders.Count(y=>y.S("ReceiptId").Same(id) || y.S("ActionId")==key || y.S("ToolCallId")==key)!=1 ||
           tool.S("ErrorCode")!="" || !FieldFalse(tool,"IsEndTurnGate") || !FieldFalse(tool,"DegradedSoftGatePass") ||
           calls.Where(y=>y.I("CallSequence")==seq).ToArray() is not [var src] || src.S("PhaseKind")!="WakeUp" ||
           src.I("Turn")!=t || src.I("EmpireIndex")!=e || src.I("Round")!=r || src.I("SubPhaseIndex")!=p ||
           src.I("CallIndexWithinTurn")!=(p-1L)*Math.Max(20,Math.Max(rounds,limit))+r || src.I("CommandCount")!=1 ||
           src.List("ReturnedToolDigests").ToArray() is not [var h] || h.Value()!=ToolDigest(key,"diplomacy",tool.S("ArgumentsJson")) ||
           src.List("ActiveTools").Count(v=>v.Value()=="diplomacy")!=1 || !PeaceWire(src,request(src),out _) ||
           !evidenceBySeat.TryGetValue((t,e),out var reports) || reports[id].ToArray() is not [var sidecar] ||
           !AlignExecution(a,sidecar.row,0,1,out var primary) || !SuccessfulOrder(a) ||
           primary.P("ValidationFrame").Known() || primary.S("ValidationStatus")!="" || primary.List("ValidationReadings").Any())
            return "UnboundSignature";
        var index=views.Where(v=>v.S("ActionId")==key).OrderBy(v=>v.I("Seq")).ToArray();
        if(index is not [var pre,var post] || pre.I("Seq")<1 || pre.I("Seq")>=post.I("Seq") ||
           index.Any(row=>views.Count(v=>v.I("Seq")==row.I("Seq"))!=1 || row.I("Turn")!=t || row.I("Seat")!=e ||
               row.S("ActionType")!=x.Action || row.S("ToolName")!=x.Tool) ||
           pre.S("Stage")!="pre_action" || pre.I("SandboxFrame")!=x.InputFrame || post.S("Stage")!="post_settle" ||
           pre.S("Sha256")!=proof.Pre || post.S("Sha256")!=proof.Post || pre.S("Sha256").Same(post.S("Sha256")) ||
           proof.PeerBefore is not {Length:64} || proof.PeerAfter is not {Length:64} || proof.PeerBefore==proof.PeerAfter)return "UnboundViews";
        J View(J item)=>read(item.S("RelativePath"),t,e,item.I("SandboxFrame"),item.S("Sha256"),false);
        var left=View(pre);var right=View(post);var first=left.P("Meta");var last=right.P("Meta");
        var w=new ActionWitness(t,e,p,r,x.Frame,x.Action,a.S("OrderType"),a.P("Parameters"),
            Parse(tool.S("ArgumentsJson")),left,right,"",null){Primary=primary};
        int peer=w.Args.I("empireId");
        if(!byAction.TryGetValue((t,e,key),out var hits) || hits is not [var own] || !ReferenceEquals(own,x) ||
           !OwnSingleActionBound(w,a,tool,0,1,"diplomacy") || !DraftCancellationClock(tool,left,right) ||
           !PeaceView(left,t,e,peer,x.InputFrame,first) || !PeaceView(right,t,e,peer,x.Frame,first) ||
           !PeaceSelection(w,tool,peer) || ReadClosure(w) is not {Treaty:true} rule ||
           rule.Term.I("TurnProposed")!=t || !PeaceBody(w,a,tool,rule) ||
           Stamp(src,"TimestampUtc") is not {} sent || !(sent<Stamp(first,"CapturedAtUtc")) ||
           Stamp(tool,"TimestampUtc") is not {} committed || !(Stamp(last,"CapturedAtUtc")<=committed))
            return "UnboundOrderOrBody";

        var claims=calls.SelectMany(c=>c.List("PreviousAgreementReceiptIds").Where(i=>i.Value().Same(id)).Select(_=>c)).ToArray();
        if(claims.Length>1 || calls.Any(c=>c.S("PreviousQueueReceiptId").Same(id) || c.S("PreviousRoundReceiptId").Same(id)))return "AmbiguousClaim";
        if(claims is [var claim] && claim.I("EmpireIndex")!=e)return "OtherSeatClaim";
        if(!next.Known())return claims.Length==0?"TerminalHorizon":"MisplacedClaim";
        int n=next.I("CallSequence");
        if(claims is [var one] && one.I("CallSequence")!=n)return "MisplacedClaim";
        if(next.I("Turn")!=t+1 || next.I("Round")!=1 || next.I("SubPhaseIndex")!=1 ||
           next.S("PhaseKind")!="Interactive" || next.I("CallIndexWithinTurn")!=1)return "NotNextOpening";
        var span=calls.Where(v=>v.I("CallSequence")>seq && v.I("CallSequence")<=n).ToArray();
        if(span.Length!=n-seq || span.Select(v=>v.I("CallSequence")).Distinct().Count()!=span.Length ||
           span.Any(v=>v.I("EmpireIndex") is <0 or >3) ||
           calls.Any(v=>v.I("EmpireIndex")==e && (v.I("Turn")>=t+1 && v.I("CallSequence")<n ||
               v.I("Turn")<=t && v.I("CallSequence")>seq)))return "UnboundSequence";
        bool Clean(string stage,int seat,string name)=>checks.Where(y=>y.Stage==stage && y.Turn==t && y.Seat==seat &&
            y.Round==0 && y.Key==name).ToArray() is [{Status:"Match"}];
        if(!expectedPlayers.Contains((t,e)) || !expectedPlayers.Contains((t+1,e)) ||
           !new[]{"SingleReadyOrder","BoundEndTurnAndWakes","Ledger","SessionMarker","Submitted","EngineReady"}.All(k=>Clean("TurnRelease",e,k)) ||
           !new[]{"Controllers","NoRoundCap","Barrier","NextTurn","NextFrame"}.All(k=>Clean("TurnTransition",-1,k)) ||
           !openings.TryGetValue((t+1,e),out int frame) || !signOpeningHashes.TryGetValue((t+1,e),out var hash) ||
           !CorePromptFacts(checks,t+1,e,frame))return "UnboundTurn";
        var opening=read($"turns/turn_{t+1:D4}/empire_{e}/human_view.json.gz",t+1,e,frame,hash,true);
        var z=opening.P("Meta");var rel=Peer(opening,e,peer);
        if(!PeaceView(opening,t+1,e,peer,frame,first) || !FieldFalse(z,"IsReady") || frame<=x.Frame ||
           z.I("SeatObservationSequence")<=last.I("SeatObservationSequence") || Stamp(z,"CapturedAtUtc") is not {} opened ||
           opened<=committed || Stamp(next,"TimestampUtc") is not {} done || next.P("TotalElapsedMs").D() is not decimal ms ||
           ms<=0 || (done-opened).Ticks/10000m-0.005m<ms || !PeaceStart(rel) || rel.I("TurnWhenStateBegun")!=t ||
           rel.At("Conflict.Treaty").ValueKind!=K.Null || !HasRows(rel,"PendingTreatyPropositions") ||
           rel.List("PendingTreatyPropositions").Any() || !HasRows(rel,"AvailableActions") ||
           rel.List("AvailableActions").Any(y=>!y.Known() || y.S("Action")=="SignTreaty" && y.P("IsAvailable").ValueKind!=K.False))
            return "OpeningNotEstablished";
        var doc=request(next);
        if(!PeaceWire(next,doc,out var wire) || next.I("ContinuationChars")!=0 || wire.ContinuationChars!=0 ||
           !FieldFalse(next,"CompactionApplied") || next.At("BudgetCheck.WireCompaction.Applied").ValueKind is not (K.False or K.Null or K.Undefined) ||
           doc.List("messages").ToArray() is not [var system,var user] || !PlainWireMessage(system,"system") ||
           !PlainWireMessage(user,"user") || user.S("content").Length!=wire.FirstUserChars)return "UnboundReceiver";
        // A projection conflict cannot establish receipt. Keep the number visible even
        // on legacy requests where no reminder was claimed or present.
        string state=PeaceOpeningText(next,doc,user.S("content"),id,t,e,peer,x.Frame,frame);
        return x.Issues!=0 && state=="VerifiedOpeningReminder" ? "UnboundSourceConflicts" : state;
    }

    static string PeaceOpeningText(J c,J doc,string text,string id,int t,int e,int peer,int f,int frame)
    {
        const string label="[Earlier agreement result";
        int cut=c.I("PromptChars");
        string sys=doc.List("messages").FirstOrDefault().S("content");
        bool Marked(string s)=>s.Contains(label,StringComparison.OrdinalIgnoreCase);
        if(!c.P("PreviousAgreementReceiptIds").Known() || HasRows(c,"PreviousAgreementReceiptIds") && !c.List("PreviousAgreementReceiptIds").Any())
            return Marked(text)||Marked(sys)?"UnclaimedText":"NotReported";
        if(c.List("PreviousAgreementReceiptIds").ToArray() is not [var tag] || tag.ValueKind!=K.String || tag.Value()!=id ||
           c.P("PreviousRoundReceiptId").Known() || c.P("PreviousQueueReceiptId").Known())return "UnboundClaim";
        // The skip offset may also include movement or manual controls. Do not guess their lengths.
        if(cut<=0 || text.Length<cut || string.IsNullOrWhiteSpace(sys) || string.IsNullOrWhiteSpace(text[..cut]) ||
           Marked(sys) || Marked(text[..cut]) || sys.Contains(id,StringComparison.OrdinalIgnoreCase) ||
           text.Contains(id,StringComparison.OrdinalIgnoreCase) || doc.GetRawText().Contains(id,StringComparison.OrdinalIgnoreCase))
            return "AmbiguousBoundary";
        string suffix=FormattableString.Invariant($"\n[Earlier agreement result T{t} E{e} F{f}] You signed E{peer}'s EndWar proposal (SignTreaty). War -> Peace. The offer left your pending list. T{t+1} F{frame} still shows Peace. Do not repeat this signature.\n");
        if(text.AsSpan(cut).SequenceEqual(suffix.AsSpan()) && suffix.Length<=224)return "VerifiedOpeningReminder";
        if(text.Length==cut)return "ClaimWithoutSuffix";
        return text.AsSpan(cut).StartsWith(("\n"+label).AsSpan(),StringComparison.Ordinal)?"ClaimTextConflict":"UnresolvedPrefix";
    }
}
