using System.Text.Json;
using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    const string ExpiredPanelError="TurnAdvancedBeforeDispatch";
    const string ExpiredPanelBody="The previous turn ended while this reply was in flight. No further orders were sent.";
    const string ExpiredPanelHeader="[Expired panel reads]";
    sealed record ExpiredPanelProof(int Turn,int Seat,int Phase,int Round,int Prior,int Sender,int Receiver,
        int Skipped,int LastReadFrame,int LastReadObservation,int OpeningFrame,int OpeningObservation,
        int FirstReadObservation,int PrefixChars,int NoticeChars);

    // Run only after existing provider, controller and opening checks. Count one
    // suffix on the first next-turn request, never its later history copies.
    object ExpiredPanelOpenings(Func<J,J> request,Func<string,int,int,int,string,bool,J> read,Func<bool> resumed)
    {
        var candidates=tools.Where(x=>x.S("ErrorCode")==ExpiredPanelError && x.S("ToolName")=="view_panel")
            .Select(x=>x.I("ProviderCallSequence")).Distinct().Order().ToArray();
        var proofs=new List<ExpiredPanelProof>();
        bool interrupted=preparation;
        if(!interrupted && candidates.Length>0){
            try{interrupted=resumed();}
            catch(Exception ex) when(ex is IOException or JsonException or InvalidDataException or UnauthorizedAccessException){interrupted=true;}
        }
        if(!interrupted)foreach(int seq in candidates){
            if(seq<=0 || calls.Where(x=>x.I("CallSequence")==seq).ToArray() is not [var sender])continue;
            var local=calls.Where(x=>x.I("EmpireIndex")==sender.I("EmpireIndex")).OrderBy(x=>x.I("CallSequence")).ToArray();
            int i=Array.FindIndex(local,x=>x.I("CallSequence")==seq);
            if(i<1 || i+1>=local.Length)continue;
            try{if(ExpiredPanelPair(local[i-1],sender,local[i+1],request,read) is {} proof)proofs.Add(proof);}
            catch(Exception ex) when(ex is IOException or JsonException or InvalidDataException or UnauthorizedAccessException){
                // A missing or invalid optional witness provides no evidence.
            }
        }
        return new{DiagnosticOnly=true,ScoreCredit=0,OrderCredit=0,ToolBodyCredit=0,FeedbackCredit=0,
            Scope="Exact skipped count at the verified first user-message boundary. No old panel content or action credit.",
            Limit="A request suffix cannot prove a private recorder identity, the unsaved crossing observation or player comprehension.",
            CandidateBatches=candidates.Length,Unconfirmed=candidates.Length-proofs.Count,Rows=proofs};
    }

    ExpiredPanelProof? ExpiredPanelPair(J prior,J source,J next,Func<J,J> request,Func<string,int,int,int,string,bool,J> read)
    {
        int t=source.I("Turn"),e=source.I("EmpireIndex"),p=source.I("SubPhaseIndex"),r=source.I("Round");
        int a=prior.I("CallSequence"),b=source.I("CallSequence"),c=next.I("CallSequence");
        var cfg=m.P("RedactedConfig");var profile=AuditProfile(cfg,e);
        int stride=Math.Max(20,Math.Max(Math.Clamp(cfg.I("PlayerRoundsPerTurn"),1,100),Math.Clamp(cfg.I("TacticalWakeUpRounds"),1,40)));
        bool Auth(J x){
            int seq=x.I("CallSequence");
            return calls.Count(y=>y.I("CallSequence")==seq)==1 && transitProviders.Contains(seq) && SignPassage(x) &&
                wireMeasures.TryGetValue(seq,out var wire) && wire.Binding=="Bound" && x.S("RequestedModel")==RelayModel &&
                UpperDigest(x.S("RequestSha256")) && x.I("Attempts")==1 && RetriesMatch(x,profile) &&
                x.At("BudgetCheck.Enforced").ValueKind==K.True && !x.At("BudgetCheck.PreflightViolation").Known() &&
                !x.At("BudgetCheck.PostflightViolation").Known() && x.P("CompactionApplied").ValueKind==K.False &&
                (x.At("BudgetCheck.WireCompaction.Applied").ValueKind is K.Undefined or K.Null or K.False) && x.List("ActiveTools").Count(menu=>menu.Value()=="view_panel")==1;
        }
        if(string.IsNullOrWhiteSpace(game) || string.IsNullOrWhiteSpace(load) || t<1 || t==int.MaxValue || e is <0 or >3 || p<=1 || r is <2 or >40 || a>=b || b>=c ||
           profile.S("ProviderName")!="XS" || profile.S("Model")!=RelayModel || !profile.B("RequireServedModelMatch") ||
           !profile.B("ParallelToolCalls") || profile.P("Stream").ValueKind!=K.False ||
           cfg.I("PlayerRoundsPerTurn") is <1 or >100 || source.I("CallIndexWithinTurn")!=(p-1L)*stride+r ||
           source.S("PhaseKind")!="WakeUp" || source.I("CommandCount")!=0 ||
           prior.I("Turn")!=t || prior.I("SubPhaseIndex")!=p || prior.S("PhaseKind")!="WakeUp" ||
           prior.I("Round")!=r-1 || prior.I("CallIndexWithinTurn")!=source.I("CallIndexWithinTurn")-1 ||
           next.I("Turn")!=t+1 || next.S("PhaseKind")!="Interactive" || next.I("SubPhaseIndex")!=1 ||
           next.I("Round")!=1 || next.I("CallIndexWithinTurn")!=1 || next.I("ContinuationChars")!=0 ||
           next.P("PreviousRoundReceiptId").Known() || next.P("PreviousQueueReceiptId").Known() ||
           next.P("PreviousAgreementReceiptIds").Known() && !HasRows(next,"PreviousAgreementReceiptIds") ||
           next.List("PreviousAgreementReceiptIds").Any() || !Auth(prior) || !Auth(source) || !Auth(next) ||
           Stamp(prior,"TimestampUtc") is not {} earlier || Stamp(source,"TimestampUtc") is not {} sent ||
           Stamp(next,"TimestampUtc") is not {} received || !(earlier<sent && sent<received))return null;
        J Opening(int turn){
            if(!expectedPlayers.Contains((turn,e)) || !openings.TryGetValue((turn,e),out int frame) ||
               !signOpeningHashes.TryGetValue((turn,e),out var digest) || (digest.Length!=64 || !digest.All(char.IsAsciiHexDigit)) ||
               checks.Where(x=>x.Stage=="SeatCoverage" && x.Turn==turn && x.Key=="Declared").ToArray() is not [{Status:"Match"}] ||
               !CorePromptFacts(checks,turn,e,frame))return default;
            var v=read($"turns/turn_{turn:D4}/empire_{e}/human_view.json.gz",turn,e,frame,digest,true);
            var z=v.P("Meta");
            return z.S("GameId")==game && z.S("LoadId")==load && z.I("Turn")==turn && z.I("EmpireIndex")==e &&
                z.I("SandboxFrame")==frame && frame>=0 && z.I("SeatObservationSequence")>0 &&
                z.S("BridgeVersion")=="0.6.20" && !z.P("WorldSeed").Known() && z.B("IsAlive") && z.P("IsReady").ValueKind==K.False &&
                z.I("WorldWidth")>0 && z.I("WorldHeight")>0 && z.I("NumberOfMajorEmpires")==4 &&
                (z.P("WorldWrap").ValueKind is K.True or K.False) && v.At("Map.HexTilesIncluded").ValueKind==K.True &&
                HasRows(v,"UnavailableSections") && !v.List("UnavailableSections").Any()?z:default;
        }
        var old=Opening(t);var now=Opening(t+1);
        if(JoinedNumber(old.P("EmpireGuid"))=="" || JoinedNumber(old.P("EmpireGuid"))!=JoinedNumber(now.P("EmpireGuid")) ||
           old.I("WorldWidth")!=now.I("WorldWidth") || old.I("WorldHeight")!=now.I("WorldHeight") ||
           old.B("WorldWrap")!=now.B("WorldWrap") || Stamp(old,"CapturedAtUtc") is not {} start ||
           Stamp(now,"CapturedAtUtc") is not {} opened || !(start<earlier && sent<opened && opened<received))return null;

        J[] Batch(int seq)=>tools.Where(y=>y.I("ProviderCallSequence")==seq).ToArray();
        J[] previous=Batch(a),expired=Batch(b),fresh=Batch(c);
        var doc=request(source);var incoming=request(next);string rawNext=incoming.GetRawText();
        // The prior tool block only anchors the old clock. Do not count any suffix
        // or text in it as a response to the subsequent skipped queries.
        if(!ResumeToolBatch(prior,request(prior),previous,true) || previous.Any(y=>y.S("ToolName")!="view_panel") ||
           !ContiguousToolResults(doc,previous,1) || !NewReadIds(source,expired) || !NewReadIds(prior,previous) ||
           expired.Length is <1 or >64 || fresh.Length==0 || !UniqueKeys(doc) || !UniqueKeys(incoming) ||
           Digest(doc.GetRawText())!=source.S("RequestSha256") || Digest(rawNext)!=next.S("RequestSha256"))return null;
        var ms=doc.List("messages").ToArray();int at=ms.Length-previous.Length-1;
        if(at<2 || ms[at].S("role")!="assistant")return null;
        var echoes=ms[at].List("tool_calls").ToArray();
        if(echoes.Length!=previous.Length)return null;
        var anchor=previous[0].P("Delivery");
        int f=anchor.I("ReturnedFrame"),o=anchor.I("ReturnedObservation");
        int frame=now.I("SandboxFrame"),obs=now.I("SeatObservationSequence");
        if(f<old.I("SandboxFrame") || f>=frame || o<=old.I("SeatObservationSequence") || (long)o+1>=obs ||
           Stamp(anchor,"ReturnedCapturedAtUtc") is not {} clock || !(earlier<clock && clock<sent))return null;
        for(int i=0;i<previous.Length;i++){
            J y=previous[i],reply=ms[at+1+i];
            if(!TypedEcho(echoes[i],y) || reply.S("tool_call_id")!=y.S("ToolCallId") ||
               reply.P("name").Known() && reply.S("name")!="view_panel" ||
               VerifiedBody(y.P("Delivery"),reply.S("content"))==null ||
               Stamp(y,"TimestampUtc") is not {} stamp || stamp<clock || stamp>=sent)return null;
        }
        bool Ordered(J x,J[] batch,J envelope){
            var hashes=x.List("ReturnedToolDigests").Select(y=>y.Value()).ToArray();
            var names=envelope.List("tools").Select(y=>y.At("function.name").Value()).ToArray();
            var menu=names.ToHashSet(StringComparer.Ordinal);
            return menu.Count==names.Length && menu.Contains("view_panel") && OneToOne(batch,hashes) &&
                batch.All(y=>UniqueKeys(y) && Binds(y,x.I("Turn"),e,x.I("Round"),hashes,menu)) &&
                batch.Select(y=>ToolDigest(y.S("ToolCallId"),y.S("ToolName"),y.S("ArgumentsJson"))).SequenceEqual(hashes);
        }
        if(!Ordered(source,expired,doc) || !Ordered(next,fresh,incoming) ||
           orders.Any(y=>y.I("Turn")==t && y.I("EmpireIndex")==e && y.I("Round")==r &&
               (!y.P("SubPhaseIndex").Known() || y.I("SubPhaseIndex")==p)))return null;
        DateTimeOffset last=sent;
        foreach(var x in expired){
            var d=x.P("Delivery");
            if(x.S("ToolName")!="view_panel" || x.S("ErrorCode")!=ExpiredPanelError || x.P("Succeeded").ValueKind!=K.False ||
               x.P("IsEndTurnGate").ValueKind!=K.False || x.P("PendingVerification").ValueKind!=K.False ||
               x.I("OrderRows")!=0 || x.I("VerifiedActions")!=0 || x.P("ReceiptId").Known() || x.P("Observation").Known() ||
               x.P("GateDecision").Known() || x.B("DegradedSoftGatePass") || x.P("DurationMs").D()!=0 || x.S("StateDiffSummary")!=ExpiredPanelBody ||
               d.I("Schema")!=1 || d.I("BodyChars")!=ExpiredPanelBody.Length || d.S("BodySha256")!=Digest(ExpiredPanelBody) ||
               d.I("ReturnedFrame")!=f || d.I("ReturnedObservation")!=o || Stamp(d,"ReturnedCapturedAtUtc")!=clock ||
               d.EnumerateObject().Any(y=>y.Value.Known() && y.Name is not
                   ("Schema" or "BodyChars" or "BodySha256" or "ReturnedFrame" or "ReturnedObservation" or "ReturnedCapturedAtUtc")) ||
               Stamp(x,"TimestampUtc") is not {} stamp || stamp<=last || stamp>=opened)return null;
            last=stamp;
        }

        var current=fresh[0];var d0=current.P("Delivery");
        if(current.S("ToolName")!="view_panel" || !current.B("Succeeded") || current.I("OrderRows")!=0 ||
           current.P("ReceiptId").Known() || current.P("Observation").Known() ||
           current.I("VerifiedActions")!=0 || current.P("PendingVerification").ValueKind!=K.False ||
           d0.I("Schema")!=1 || d0.I("InputFrame")!=frame || d0.I("InputObservation")<=obs ||
           Stamp(d0,"InputCapturedAtUtc") is not {} readAt || readAt<=received ||
           d0.I("ReturnedFrame")!=frame || d0.I("ReturnedObservation")!=d0.I("InputObservation") ||
           Stamp(d0,"ReturnedCapturedAtUtc")!=readAt || !(Stamp(current,"TimestampUtc")>=readAt) ||
           incoming.List("messages").ToArray() is not [var sys,var user] ||
           !PlainWireMessage(sys,"system") || !PlainWireMessage(user,"user") ||
           new[]{sys,user}.Any(msg=>msg.P("function_call").Known() || msg.P("name").Known()))return null;
        string suffix=FormattableString.Invariant($"\n{ExpiredPanelHeader} T{t} ended before your last panel batch could run ({expired.Length} skipped). This opening is T{t+1} E{e} F{frame} O{obs}. Check current data only if needed.\n");
        int n=next.I("PromptChars");string text=user.S("content");
        if(n<=0 || suffix.Length>224 || text.Length!=(long)n+suffix.Length || text[n..]!=suffix ||
           string.IsNullOrWhiteSpace(text[..n]) || text.IndexOf(ExpiredPanelHeader,StringComparison.OrdinalIgnoreCase)!=n+1 ||
           sys.S("content").Contains(ExpiredPanelHeader,StringComparison.OrdinalIgnoreCase) ||
           new[]{"[Own moves T","[Past own attack T","[Prior buyout T","[Earlier agreement result","[Earlier battle result",
               "[Earlier queue result",ExpiredPanelBody}.Any(mark=>text.Contains(mark,StringComparison.OrdinalIgnoreCase)) ||
           expired.Any(y=>fresh.Any(z=>z.S("ToolCallId")==y.S("ToolCallId")) ||
               rawNext.Contains(y.S("ToolCallId"),StringComparison.Ordinal) || text.Contains(y.S("ToolCallId"),StringComparison.Ordinal)))return null;
        return new(t,e,p,r,a,b,c,expired.Length,f,o,frame,obs,d0.I("InputObservation"),n,suffix.Length);
    }
}
