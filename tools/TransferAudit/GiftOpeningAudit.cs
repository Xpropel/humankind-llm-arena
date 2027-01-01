using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    // Only explicit claims in the local ledger. A matching phrase in an older
    // conversation cannot create a claim or upgrade the original tool receipt.
    const string GiftClaimKey="PreviousGiftReceipt";
    const string GiftMarker="[Past incoming gift T";
    sealed record GiftOpeningRow(int Turn,int Seat,int Receiver,string History,string OriginalBody,string DecisionQuote);

    static bool GiftKey(JsonProperty p)=>p.Name.Trim().Replace("_","").Replace("-","")
        .Equals(GiftClaimKey,StringComparison.OrdinalIgnoreCase);

    static bool OtherGiftClaim(JsonProperty field)
    {
        if(!field.Value.Known() || field.Name==GiftClaimKey)return false;
        string name=field.Name.Trim().Replace("_","").Replace("-","");
        return name.StartsWith("Previous",StringComparison.OrdinalIgnoreCase) &&
            (name.Contains("Receipt",StringComparison.OrdinalIgnoreCase) ||
             name.Equals("PreviousMoveSegments",StringComparison.OrdinalIgnoreCase));
    }

    object GiftOpeningReport(Func<J,J> request,Func<string,int,int,int,string,bool,J> read,Func<bool> resumed)
    {
        var rows=new List<GiftOpeningRow>();
        var claims=calls.Where(c=>c.ValueKind==K.Object && c.EnumerateObject().Any(GiftKey)).ToArray();
        bool? continuation=null;
        foreach(var next in claims){
            string body="Unverified",quote="Unverified",state;
            try{
                if(live || preparation || m.S("Status")!="Completed")state="OutsideScope";
                else{
                    continuation??=resumed();
                    state=continuation.Value?"ContinuationNotAssessed":GiftOpening(next,claims,request,read,out body,out quote);
                }
            }catch(Exception ex) when(ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException or
                ArgumentException or FormatException or InvalidOperationException or OverflowException or CryptographicException){
                state="EvidenceUnavailable";
            }
            rows.Add(new(next.I("Turn"),next.I("EmpireIndex"),next.I("CallSequence"),state,body,quote));
        }
        return new{Schema=1,DiagnosticOnly=true,ScoreCredit=0,OrderCredit=0,FeedbackCredit=0,DeliveryCredit=0,NativeCredit=0,
            Scope="Explicit incoming Money gift claims on completed, uninterrupted trials. Player evidence and exact opening history only.",
            Limit="No current balance, independent simulation, process identity or original delivery. InputOnly lacks a decision page. An unknown alert cannot verify an issued body.",
            Rows=rows};
    }

    // GiftBinding.Receipt for an empty asset list, with ReviewNumber.Price
    // and the exact Single bits. The review material never leaves this method.
    static string GiftReview(J gift,int seat,int peer,decimal amount)
    {
        string text=FormattableString.Invariant($"{seat}|{peer}|{gift.S("Status")}|{gift.I("ProposedAtTurn")}|{amount:G29}|0|{BitConverter.SingleToInt32Bits((float)amount):X8}|00000000|");
        return Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(gift.S("Review")),Encoding.UTF8.GetBytes(text)));
    }

    static bool GiftWallet(J v,out decimal money,out decimal influence)
    {
        static decimal? Read(J wallet,string key)
        {
            var f=wallet.P(key);
            if(NativeDecimal(wallet.P(key+"Raw"),1000) is not decimal a || wallet.P(key+"Exact").D()!=a ||
               f.ValueKind!=K.Number || !f.TryGetSingle(out float n) || n!=(float)a)return null;
            return a;
        }
        money=influence=0m;
        var e=v.P("Economy");
        if(!DecisionKeys(e) || e.I("FixedPointScale")!=1000 || Read(e,"MoneyStock") is not decimal cash ||
           Read(e,"InfluenceStock") is not decimal inf)return false;
        money=cash;influence=inf;
        return true;
    }

    static bool GiftList(J d)=>DecisionKeys(d) && HasRows(d,"PendingGifts") && d.List("PendingGifts").All(g=>
        DecisionKeys(g) && g.I("InitiatorEmpireIndex")>=0 && g.I("OtherEmpireIndex")>=0);

    static decimal? GiftQuote(J page,int t,int e,int peer,string review)
    {
        var d=page.P("Diplomacy");
        if(!GiftList(d) || d.List("MajorRelations").Where(x=>x.I("OtherEmpireIndex")==peer).ToArray() is not [var rel] ||
           rel.List("AvailableActions").Any(x=>!DecisionKeys(x)) ||
           rel.List("AvailableActions").Where(x=>x.S("Action")=="AcceptGift").ToArray() is not [var button] ||
           !button.B("IsAvailable") || !button.B("CanAfford") ||
           button.P("FailureFlags").ValueKind is not (K.Null or K.String) || button.S("FailureFlags") is not ("" or "None") ||
           d.List("PendingGifts").Where(x=>x.I("InitiatorEmpireIndex")==peer && x.I("OtherEmpireIndex")==e).ToArray() is not [var g] ||
           !FieldFalse(g,"IsInitiator") || g.S("Status") is not ("Proposed" or "Countered") ||
           g.I("ProposedAtTurn")<1 || g.I("ProposedAtTurn")>t || g.S("Review").Length!=64 || !g.S("Review").All(char.IsAsciiHexDigit) ||
           d.List("PendingGifts").Count(x=>x.S("Review").Same(g.S("Review")))!=1 ||
           !HasRows(g,"AvailableEntities") || g.List("AvailableEntities").Any() ||
           new[]{"GiftPropositionIndex","MoneyMax","MoneyMaxExact","InfluenceMax","InfluenceMaxExact"}.Any(k=>g.P(k).Known()) ||
           g.P("MoneyExact").D() is not decimal amount || amount<=0 || decimal.Round(amount,3)!=amount ||
           g.P("InfluenceExact").D()!=0m || g.P("MoneyCurrent").ValueKind!=K.Number ||
           !g.P("MoneyCurrent").TryGetSingle(out float cash) || cash!=(float)amount ||
           g.P("InfluenceCurrent").ValueKind!=K.Number || !g.P("InfluenceCurrent").TryGetSingle(out float influence) ||
           influence!=0f || review!=GiftReview(g,e,peer,amount))return null;
        return amount;
    }

    static decimal? GiftCredit(ActionWitness w,int peer)
    {
        int e=w.Seat;
        var d=w.After.P("Diplomacy");
        if(GiftQuote(w.Before,w.T,e,peer,w.Parameters.S("review")) is not decimal amount || !GiftList(d) ||
           d.List("PendingGifts").Any(g=>g.I("InitiatorEmpireIndex")==peer && g.I("OtherEmpireIndex")==e) ||
           !GiftWallet(w.Before,out decimal old,out decimal earlier) || !GiftWallet(w.After,out decimal now,out decimal later) ||
           now-old!=amount || earlier!=later)return null;
        var pending=w.Before.P("Diplomacy").List("PendingGifts").Single(g=>g.I("InitiatorEmpireIndex")==peer && g.I("OtherEmpireIndex")==e);
        return d.List("PendingGifts").Any(g=>g.S("Review").Same(pending.S("Review")))?null:amount;
    }

    bool GiftPage(J v,int t,int e,int frame,J initial)
    {
        var a=v.P("Meta");
        return DecisionKeys(v) && DecisionKeys(a) && a.S("GameId")==game && a.S("LoadId")==load &&
            !string.IsNullOrWhiteSpace(game) && !string.IsNullOrWhiteSpace(load) && a.I("Turn")==t &&
            a.I("EmpireIndex")==e && a.I("SandboxFrame")==frame && a.S("BridgeVersion")=="0.6.20" &&
            a.I("NumberOfMajorEmpires")==4 && a.B("IsAlive") && !a.P("WorldSeed").Known() &&
            a.P("EmpireGuid").ValueKind==K.Number && a.P("EmpireGuid").TryGetUInt64(out ulong owner) && owner>0 &&
            a.I("WorldWidth")>0 && a.I("WorldHeight")>0 && (long)a.I("WorldWidth")*a.I("WorldHeight")<=int.MaxValue &&
            (a.P("WorldWrap").ValueKind is K.False or K.True) && v.At("Map.HexTilesIncluded").ValueKind==K.True &&
            HasRows(v,"UnavailableSections") && !v.List("UnavailableSections").Any() &&
            new[]{"EmpireGuid","WorldWidth","WorldHeight","WorldWrap"}.All(k=>SameData(initial.P(k),a.P(k)));
    }

    // Both public relations must still be readable. A disappearance caused by
    // loss of contact is not acceptance. No current peer data supplies the amount.
    static bool GiftContact(J v,int seat,int peer,bool conflict)
    {
        var rows=v.P("Meta").List("KnownFameStandings").ToArray();
        var d=v.P("Diplomacy");
        if(!PeaceStandings(v,seat,rows) || d.I("GrievanceViewerEmpireIndex")!=seat ||
           !rows.Any(x=>x.I("EmpireIndex")==seat && x.B("IsAlive")) ||
           !rows.Any(x=>x.I("EmpireIndex")==peer && x.B("IsAlive")) ||
           d.List("MajorRelations").Where(x=>x.I("OtherEmpireIndex")==peer).ToArray() is not [var rel] ||
           !DecisionKeys(rel) || !rel.B("IsFullyKnown") || !rel.B("OtherIsAlive"))return false;
        static bool Removed(string s)=>s is "PartialyKnown" or "PartialyEliminated" or "Eliminated" or "BothEliminated";
        string state=rel.S("DiplomaticState");
        var c=rel.P("Conflict");
        return !string.IsNullOrWhiteSpace(state) && state!="Unknown" && !Removed(state) && c.Known()==conflict &&
            (!conflict || DecisionKeys(c) && Peer(v,seat,peer).Known() && c.S("RelationState")==state &&
             c.S("EffectiveState")==state && !Removed(c.S("ExternalSubState")));
    }

    // The action index writes lowercase hex. Keep opening, request, delivery
    // and prefix signatures in their writer's exact form.
    static bool SameGiftPageDigest(string left,string right)=>left.Length==64 && right.Length==64 &&
        left.All(char.IsAsciiHexDigit) && right.All(char.IsAsciiHexDigit) && left.Same(right);

    // The request clock need not have a saved page. If it does, verify the
    // original button and review separately. Never substitute a later refresh.
    bool GiftDecisionQuote(RetiredStamp clock,ActionWitness w,int peer,decimal amount,Func<string,int,int,int,string,bool,J> read)
    {
        int t=w.T,e=w.Seat,f=clock.Frame;
        var exact=decisionImages.Where(x=>x.Turn==t && x.Seat==e && x.Clock==clock).ToArray();
        if(exact.Length==0 || exact.Any(x=>(x.Opening && !UpperDigest(x.Digest)) ||
            !SameGiftPageDigest(x.Digest,exact[0].Digest)))return false;
        bool opening=exact.Any(x=>x.Opening);
        string hash=opening?exact.First(x=>x.Opening).Digest:exact[0].Digest,path;
        if(opening)path=$"turns/turn_{t:D4}/empire_{e}/human_view.json.gz";
        else{
            var entry=views.FirstOrDefault(v=>v.I("Turn")==t && v.I("Seat")==e &&
                v.I("SandboxFrame")==f && SameGiftPageDigest(v.S("Sha256"),hash) && v.I("Seq")>0);
            path=entry.S("RelativePath");
            if(path.Length==0)return false;
        }
        var page=read(path,t,e,f,hash,opening);
        var d=page.P("Diplomacy");
        bool conflict=d.List("MajorRelations").Any(y=>y.I("OtherEmpireIndex")==peer && y.P("Conflict").Known());
        return ExploreReading(page.P("Meta"),"")==clock && GiftPage(page,t,e,f,w.Before.P("Meta")) &&
            GiftContact(page,e,peer,conflict) && GiftQuote(page,t,e,peer,w.Parameters.S("review"))==amount;
    }

    bool GiftOpeningBoundary(int t,int e,int seq,int phase)
    {
        bool Passed(string stage,int seat,string k)=>checks.Where(x=>x.Stage==stage && x.Turn==t &&
            x.Seat==seat && x.Round==0 && x.Key==k).ToArray() is [{Status:"Match"}];
        return expectedPlayers.Contains((t,e)) && expectedPlayers.Contains((t+1,e)) &&
            gateProofs.Where(x=>x.Turn==t && x.Seat==e).ToArray() is [{State:"Linked",ReadyOrders:1} gate] &&
            gate.Phases is [{Phase:1,Kind:"Interactive"},..] &&
            gate.Phases.All(x=>x.ProviderCall>0 && x.ProviderCall<seq && x.Phase<phase && x.Clock=="FrameAndObservation") &&
            new[]{"SingleReadyOrder","BoundEndTurnAndWakes","Ledger","SessionMarker","Submitted","EngineReady"}
                .All(k=>Passed("TurnRelease",e,k)) &&
            new[]{"Controllers","NoRoundCap","Barrier","NextTurn","NextFrame"}.All(k=>Passed("TurnTransition",-1,k));
    }

    // A full, bare body can be recomputed. TurnAlert bytes are not recoverable
    // from the ledger's summary. Never substitute the later history line for them.
    static bool GiftIssued(J tool,J ticket,int peer,decimal amount,out string body)
    {
        body="Unverified";
        var d=tool.P("Delivery");
        string expected=FormattableString.Invariant($"SUCCESS: Accepted gift from E{peer}. Received {amount:G29} Money, 0 Influence and 0 assets.");
        if(!DecisionKeys(d) || d.I("Schema")!=1 || tool.S("StateDiffSummary")!=expected ||
           ticket.S("VerificationMessage")!=expected[9..] || !UpperDigest(d.S("BodySha256")) ||
           d.EnumerateObject().Any(k=>k.Value.Known() && k.Name is not
             ("Schema" or "InputFrame" or "ReturnedFrame" or "InputObservation" or "ReturnedObservation" or
              "InputCapturedAtUtc" or "ReturnedCapturedAtUtc" or "BodyChars" or "BodySha256")))return false;
        if(d.I("BodyChars")>expected.Length+1)return !d.S("BodySha256").Same(Digest(expected));
        if(VerifiedBody(d,expected)!=expected)return false;
        body="ReconstructedBareBody";
        return true;
    }

    string GiftOpening(J next,J[] claims,Func<J,J> request,Func<string,int,int,int,string,bool,J> read,out string body,out string quote)
    {
        body=quote="Unverified";
        int n=next.I("CallSequence"),e=next.I("EmpireIndex"),t=next.I("Turn")-1;
        var claim=next.P(GiftClaimKey);
        string id=claim.S("ReceiptId");
        if(e is <0 or >3 || t<1 || t==int.MaxValue || n<2 || !DecisionKeys(next) ||
           next.EnumerateObject().Count(GiftKey)!=1 || !WholeObject(claim,4) || claim.I("Schema")!=1 ||
           !QueueReceiptKey(id) || !id.All(char.IsAsciiHexDigitLower) || !UpperDigest(claim.S("PrefixSha256")) ||
           claims.Sum(c=>c.EnumerateObject().Count(p=>GiftKey(p) && p.Value.S("ReceiptId").Same(id)))!=1 ||
           calls.Any(c=>SigningClaims(c).Any(x=>x.Same(id)) || c.S("PreviousTacticalReceiptId").Same(id)) ||
           next.EnumerateObject().Any(OtherGiftClaim))return "UnboundClaim";
        if(tools.Where(k=>k.S("ReceiptId").Same(id)).Take(2).ToArray() is not [var tool] ||
           tool.S("ReceiptId")!=id || tool.S("ToolName")!="diplomacy" || !DecisionKeys(tool) ||
           tool.S("ErrorCode")!="" || !FieldFalse(tool,"DegradedSoftGatePass") || !FieldFalse(tool,"IsEndTurnGate"))
            return "UnboundTool";
        int seq=tool.I("ProviderCallSequence");
        string key=tool.S("ToolCallId");
        var span=calls.Where(c=>c.I("CallSequence")>seq && c.I("CallSequence")<=n).ToArray();
        if(seq<1 || seq>=n || span.Length!=n-seq || span.Select(c=>c.I("CallSequence")).Distinct().Count()!=span.Length ||
           span.Any(c=>c.I("EmpireIndex") is <0 or >3 || c.I("Turn")<t || c.I("Turn")>t+1) ||
           calls.Any(c=>c.I("EmpireIndex")==e && (c.I("CallSequence")>seq && c.I("CallSequence")<n ||
               c.I("CallSequence")<n && c.I("Turn")>t || c.I("CallSequence")>seq && c.I("Turn")<=t)) ||
           calls.Where(c=>c.I("CallSequence")==seq).ToArray() is not [var src] ||
           src.I("Turn")!=t || src.I("EmpireIndex")!=e || src.S("PhaseKind")!="WakeUp" ||
           next.I("SubPhaseIndex")!=1 || next.I("Round")!=1 || next.I("CallIndexWithinTurn")!=1)return "UnboundSequence";
        int phase=src.I("SubPhaseIndex"),r=src.I("Round");
        var cfg=m.P("RedactedConfig");
        if(phase<=1 || !cfg.B("RequireManualBattles") || !cfg.P("ContextBudget").B("EqualBudgetResearchMode") ||
           !GiftOpeningBoundary(t,e,seq,phase) || !openings.TryGetValue((t+1,e),out int f) ||
           !signOpeningHashes.TryGetValue((t+1,e),out var hash) || !UpperDigest(hash) || !CorePromptFacts(checks,t+1,e,f))
            return "UnboundTurn";
        string sourceRead=DecisionComparison(src).State;
        if(src.I("CommandCount")!=1 || src.List("ReturnedToolDigests").ToArray() is not [var digest] ||
           digest.Value()!=ToolDigest(key,"diplomacy",tool.S("ArgumentsJson")) || src.List("ActiveTools").Count(k=>k.Value()=="diplomacy")!=1 ||
           tools.Count(x=>x.I("ProviderCallSequence")==seq)!=1 || !PeaceWire(src,request(src),out _) ||
           sourceRead is not ("SameRead" or "NoFrame" or "SameFrameOtherRead") ||
           DecisionComparison(next) is not {State:"SameRead",Source:"Opening" or "Both"} ||
           DecisionPoint(src.P("DecisionView")) is not {} decision || DecisionPoint(next.P("DecisionView")) is not {} start ||
           DecisionUtc(src,"TimestampUtc") is not {} sent || DecisionUtc(tool,"TimestampUtc") is not {} logged)
            return "UnboundClock";
        if(string.IsNullOrWhiteSpace(key) || tools.Count(x=>x.S("ToolCallId")==key ||
           x.P("Observation").List("ActionIds").Any(k=>k.Value()==key))!=1 ||
           orders.Where(x=>x.S("ReceiptId").Same(id) || x.S("ToolCallId")==key || x.S("ActionId")==key)
               .Take(2).ToArray() is not [var order] || order.S("ActionId")!=key || order.S("PhaseKind")!="WakeUp" ||
           order.I("SubPhase")!=(phase-1L)*20+r || order.S("OrderType")!="OrderDiplomaticAction" || !SuccessfulOrder(order) ||
           !attemptLinks.TryGetValue(order,out var links) || links is not [{Slot:0,Count:1,State:"NoFollowingRequest"} link] ||
           link.Call!=seq || link.Digest!=Digest(id) || !byAction.TryGetValue((t,e,key),out var rows) ||
           rows is not [{Ordinal:0,Action:"configure_gift",Tool:"diplomacy",Acknowledged:"Match",Issues:0,
                Returned:"NoFollowingRequest",Receipt:"NoFollowingRequest"} outcome] ||
           outcome.Sequence!=seq || outcome.Turn!=t || outcome.Seat!=e || outcome.Round!=r || outcome.State is "Mismatch" or "MissingFrames" ||
           !evidenceBySeat.TryGetValue((t,e),out var reports) || reports[id].ToArray() is not [var sidecar] ||
           sidecar.row.At("Response.SucceededCount").D()!=1 || sidecar.row.At("Response.FailedCount").D()!=0 ||
           !AlignExecution(order,sidecar.row,0,1,out var ticket) || ticket.P("ValidationFrame").Known() ||
           ticket.P("ValidationStatus").Value()!="" || ticket.P("ValidationReadings").Known() &&
           (!HasRows(ticket,"ValidationReadings") || ticket.List("ValidationReadings").Any()))return "UnboundOrder";
        var args=Parse(tool.S("ArgumentsJson"));var p=order.P("Parameters");
        int peer=args.I("empireId");string target=peer.ToString(CultureInfo.InvariantCulture);
        if(!WholeObject(args,2) || args.S("action")!="AcceptGift" || peer is <0 or >3 || peer==e ||
           args.P("empireId").GetRawText()!=target || tool.S("TargetKey")!=target || !WholeObject(p,3) ||
           p.S("op")!="accept" || p.S("otherEmpireIndex")!=target)return "UnboundSelection";
        var d=tool.P("Delivery");
        if(views.Where(v=>v.S("ActionId")==key).Take(3).ToArray() is not [var pre,var post] ||
           pre.I("Seq")<1 || post.I("Seq")<=pre.I("Seq") || pre.S("Sha256").Same(post.S("Sha256")) ||
           ExploreReading(d,"Input") is not {} a || ExploreReading(d,"Returned") is not {} b ||
           decision.Frame>a.Frame || decision.Observation>=a.Observation || sent>=a.Time ||
           a.Frame>=b.Frame || a.Observation>=b.Observation || a.Time>=b.Time ||
           DecisionUtc(order,"TimestampUtc") is not {} saved || saved<b.Time || saved>logged ||
           start.Frame!=f || f<=b.Frame || start.Observation<=b.Observation || start.Time<=logged)return "UnboundFrames";
        bool BoundImage(J row,RetiredStamp at){
            bool found=false;
            string digest=row.S("Sha256");
            foreach(var image in decisionImages){
                if(image.Opening || image.Turn!=t || image.Seat!=e || image.Clock!=at)continue;
                if(!SameGiftPageDigest(image.Digest,digest))return false;
                found=true;
            }
            return found;
        }
        bool Page(J row,RetiredStamp at)=>DecisionKeys(row) && views.Count(v=>v.I("Seq")==row.I("Seq"))==1 &&
            !new[]{"BatchId","ItemIndex","BatchTotal","NativeOrder","Disposition","AutoQueuedPrerequisites"}.Any(k=>row.P(k).Known()) &&
            EchoedProjectClock(row,at.Observation,at.Time) &&
            (!row.P("CapturedAtUtc").Known() || DecisionUtc(row,"CapturedAtUtc")==at.Time) &&
            (!row.P("SubPhaseIndex").Known() || row.I("SubPhaseIndex")==phase) &&
            (!row.P("PhaseKind").Known() || row.S("PhaseKind")=="WakeUp") && (!row.P("Round").Known() || row.I("Round")==r) &&
            BoundImage(row,at);
        if(!Page(pre,a) || !Page(post,b) || DecisionUtc(pre,"TimestampUtc") is not {} leftAt ||
           DecisionUtc(post,"TimestampUtc") is not {} rightAt || leftAt<a.Time || rightAt<b.Time ||
           leftAt>rightAt || rightAt>saved || views.Any(v=>v.I("Turn")==t && v.I("Seat")==e &&
           v.I("Seq")>pre.I("Seq") && v.I("Seq")<post.I("Seq")))return "UnboundIndex";
        var before=SigningView(outcome,key,"pre_action",outcome.InputFrame,read,out var first);
        var after=SigningView(outcome,key,"post_settle",outcome.Frame,read,out var last);
        var initial=before.P("Meta");
        var witness=new ActionWitness(t,e,phase,r,outcome.Frame,outcome.Action,order.S("OrderType"),p,args,before,after,"",null){Primary=ticket};
        var contact=before.P("Diplomacy").List("MajorRelations").Any(y=>y.I("OtherEmpireIndex")==peer && y.P("Conflict").Known());
        if(first!=pre.S("Sha256") || last!=post.S("Sha256") || !OwnSingleActionBound(witness,order,tool,0,1,"diplomacy") ||
           !DraftCancellationClock(tool,before,after) || !GiftPage(before,t,e,outcome.InputFrame,initial) || !GiftPage(after,t,e,outcome.Frame,initial) ||
           !GiftContact(before,e,peer,contact) || !GiftContact(after,e,peer,contact) ||
           !DecisionKeys(tool.P("Observation")) || !new[]{"Input","Returned"}.All(side=>
               WholeObject(tool.P("Observation").P(side),2) &&
               tool.P("Observation").P(side).List("Selections").ToArray() is [{ValueKind:K.Null}]) ||
           GiftCredit(witness,peer) is not decimal amount || !GiftIssued(tool,ticket,peer,amount,out body))return "UnboundGift";
        if(sourceRead=="SameRead" && !GiftDecisionQuote(decision,witness,peer,amount,read))return "DecisionConflict";
        quote=sourceRead=="SameRead"?"DecisionAndInput":"InputOnly";
        var opened=read($"turns/turn_{t+1:D4}/empire_{e}/human_view.json.gz",t+1,e,f,hash,true);
        if(!GiftPage(opened,t+1,e,f,initial) || !FieldFalse(opened.P("Meta"),"IsReady") ||
           ExploreReading(opened.P("Meta"),"")!=start)return "UnboundOpening";
        var doc=request(next);
        if(!PeaceWire(next,doc,out var wire) || next.I("ContinuationChars")!=0 || wire.ContinuationChars!=0 ||
           !FieldFalse(next,"CompactionApplied") || next.At("BudgetCheck.WireCompaction.Applied").ValueKind is not (K.False or K.Null or K.Undefined) ||
           doc.List("messages").ToArray() is not [var system,var user] || !PlainWireMessage(system,"system") ||
           !PlainWireMessage(user,"user") || !WholeObject(system,2) || !WholeObject(user,2) ||
           user.S("content").Length!=wire.FirstUserChars)return "UnboundReceiver";
        int offset=claim.I("PrefixChars");
        string text=user.S("content"),root=system.S("content");
        bool Marked(string s)=>s.Contains(GiftMarker,StringComparison.OrdinalIgnoreCase);
        if(next.I("PromptChars")<=0 || offset<next.I("PromptChars") || offset>=text.Length ||
           string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(text[..offset]) ||
           Marked(root) || Marked(text[..offset]) || new[]{"[Earlier ","[Own moves T","[Expired panel reads]","[Past own attack T"}
               .Any(k=>text.AsSpan(0,offset).Contains(k,StringComparison.OrdinalIgnoreCase)) ||
           Digest(text[..offset])!=claim.S("PrefixSha256") || doc.GetRawText().Contains(id,StringComparison.OrdinalIgnoreCase) ||
           text.Contains(id,StringComparison.OrdinalIgnoreCase) || root.Contains(id,StringComparison.OrdinalIgnoreCase))return "UnboundPrefix";
        string suffix=FormattableString.Invariant($"\n{GiftMarker}{t} E{e} F{outcome.Frame}] You accepted a gift from E{peer}. Your Money rose by {amount:G29} then. Check current funds before spending.\n");
        return suffix.Length<=190 && text.AsSpan(offset).SequenceEqual(suffix.AsSpan())?"VerifiedOpeningHistory":"UnboundSuffix";
    }
}
