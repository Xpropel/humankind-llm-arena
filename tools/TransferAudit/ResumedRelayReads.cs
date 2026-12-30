using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Separate evidence of local packing, an explicit continuation, and the shape
    // of the next authenticated request. Never supplies an assistant or a tool.
    sealed record ResumeReads(int Turn,int Seat,int Prior,int Failed,int Continued,int EarlierEcho,
        int PackedReads,int ReadFrame,int ReadObservation,int ResumeFrame,int FirstReturnedObservation,
        int FreshIdSameReads,string Header,bool AcknowledgementProven=false,int RestoredToolBodies=0,int DeliveryCredit=0)
    {
        public int? EarlierSender {get;init;}
        public ResumeMatches? Requeries {get;init;}
        public List<ResumeReturn> NewReturns {get;}=[];
    }
    readonly List<ResumeReads> resumedRelayReads=[];

    // Keep the original pre-checks and provider order. The caller has already
    // compared the two successful calls and verified their request bytes.
    void NoteResumedReads(J prior,J current,J prev,J doc,J[] session)
    {
        int r=prior.I("Round"),t=prior.I("Turn"),e=prior.I("EmpireIndex");
        if(current.I("Round")!=r+2 || !SignPassage(prior) || !SignPassage(current) ||
           session.Where(x=>x.I("CallSequence")>prior.I("CallSequence") &&
               x.I("CallSequence")<current.I("CallSequence")).Take(2).ToArray() is not [var failed] ||
           failed.I("HttpStatusCode")!=502 || !EmptyRelayReply(prior,failed))return;
        try{
            var file=Child(FormattableString.Invariant($"turns/turn_{t:D4}/empire_{e}/call_{r+1:D2}_request.json"));
            if(!File.Exists(file))return;
            var bytes=ReadPublishedBytes(file);
            if(Digest(bytes)!=failed.S("RequestSha256"))return;
            if(ReviewResumedReads(prior,failed,current,prev,doc,bytes,ReadRows("trial_continuations.jsonl")) is {} proof)
                resumedRelayReads.Add(proof);
        }catch(Exception ex) when(ex is IOException or JsonException or UnauthorizedAccessException or InvalidDataException){
            // Missing or partial optional evidence grants no diagnostic.
        }
    }

    ResumeReads? ReviewResumedReads(J prior,J failed,J current,J previous,J doc,byte[] bytes,J[] history)
    {
        var cfg=m.P("RedactedConfig");int limit=cfg.I("PlayerRoundsPerTurn");
        int t=prior.I("Turn"),e=prior.I("EmpireIndex"),r=prior.I("Round");
        int p=prior.I("CallSequence"),f=failed.I("CallSequence"),c=current.I("CallSequence");
        var profile=AuditProfile(cfg,e);
        bool Ours(J x)=>x.I("Turn")==t && x.I("EmpireIndex")==e;
        bool Call(J x,int i)=>Ours(x) && x.S("PhaseKind")=="Interactive" &&
            x.I("SubPhaseIndex")==1 && x.I("SubPhase")==1 && x.I("Round")==i && x.I("CallIndexWithinTurn")==i &&
            calls.Count(k=>k.I("CallSequence")==x.I("CallSequence"))==1 &&
            calls.Where(k=>Ours(k) && (k.I("CallIndexWithinTurn")==i ||
                k.I("SubPhaseIndex")==1 && k.I("Round")==i)).Take(2).ToArray() is [var only] &&
            only.GetRawText()==x.GetRawText();
        if(string.IsNullOrWhiteSpace(game) || string.IsNullOrWhiteSpace(load) || e is <0 or >3 ||
           !Call(prior,r) || !Call(failed,r+1) || !Call(current,r+2) || r<1 || r+2>limit ||
           !EmptyRelayReply(prior,failed) || failed.I("HttpStatusCode")!=502 ||
           !SignPassage(prior) || !SignPassage(current) || !Valid(current) || c<=f ||
           !new[]{prior,failed,current}.All(x=>x.S("RequestedModel")==RelayModel &&
               x.S("ReasoningEffort")=="max" && x.I("MaxOutputTokens")==393216 && UpperDigest(x.S("RequestSha256")) &&
               RecordedPriorAttempts(x,profile)) ||
           prior.S("RequestSha256")==current.S("RequestSha256") || failed.S("RequestSha256")==current.S("RequestSha256") ||
           Digest(bytes)!=failed.S("RequestSha256") || failed.I("Attempts")!=1 ||
           failed.P("CodexWrite").Known() || failed.P("CodexUnclosed").Known() || failed.P("CodexNotices").Known() ||
           failed.P("CachedTokens").Known() || failed.B("ReasoningUsageReported") || failed.B("CacheUsageReported") ||
           failed.P("ReasoningChars").Known() && failed.P("ReasoningChars").D()!=0 ||
           profile.S("ProviderName")!="XS" || profile.S("Model")!=RelayModel || !profile.B("RequireServedModelMatch") ||
           !profile.B("ParallelToolCalls") || profile.P("Stream").ValueKind!=JsonValueKind.False ||
           profile.S("ReasoningEffort")!="max" || profile.I("MaxOutputTokens")!=393216 ||
           calls.Any(x=>Ours(x) && x.I("CallSequence")>p && x.I("CallSequence")<c && x.I("CallSequence")!=f) ||
           tools.Any(x=>x.I("ProviderCallSequence")==f || Ours(x) && x.I("Round")==r+1 &&
                (!x.P("SubPhaseIndex").Known() || x.I("SubPhaseIndex")==1)) ||
           orders.Any(x=>x.I("ProviderCallSequence")==f || Ours(x) && x.I("SubPhaseIndex")==1 &&
                x.I("Round")>=r && x.I("Round")<=r+2))return null;

        var retry=Parse(bytes);var budget=failed.P("BudgetCheck");
        if(!MeasuredAllowance(cfg,failed,retry) || budget.I("CandidateUtf8Bytes")!=bytes.Length ||
           budget.I("EstimatedInputTokens")!=(bytes.LongLength*2+4)/5 ||
           budget.I("EstimatedInputTokens")>budget.I("InputLimit") || budget.P("PreflightViolation").Known() ||
           budget.P("PostflightViolation").Known() || !MeasuredAllowance(cfg,prior,previous) || !MeasuredAllowance(cfg,current,doc) ||
           Stamp(prior,"TimestampUtc") is not {} before || Stamp(failed,"TimestampUtc") is not {} outage || before>=outage ||
           Stamp(current,"TimestampUtc") is not {} after || outage>=after ||
           history.Where(h=>h.I("Turn")==t && Stamp(h,"Time")>outage && Stamp(h,"Time")<after).Take(2).ToArray() is not [var mark] ||
           !UniqueKeys(mark) || mark.S("GameId")!=game || mark.S("LoadId")!=load ||
           mark.I("Waves")!=0 || !HasRows(mark,"Pending") || mark.List("Pending").Any(k=>k.D()==e) ||
           mark.I("ResumeFrame")<0 || !UniqueKeys(doc) || !UniqueKeys(previous) ||
           doc.List("messages").ToArray() is not [var sys,var user] || sys.S("role")!="system" || user.S("role")!="user" ||
           new[]{sys,user}.Any(x=>x.P("content").ValueKind!=JsonValueKind.String || string.IsNullOrWhiteSpace(x.S("content")) ||
               x.P("tool_calls").Known() || x.P("tool_call_id").Known() || x.P("function_call").Known()))return null;
        var last=tools.Where(x=>x.I("ProviderCallSequence")==p).ToArray();
        var resumed=tools.Where(x=>x.I("ProviderCallSequence")==c).ToArray();
        if(!PackedRelayReads(retry,prior,last,limit) || !ResumeToolBatch(prior,previous,last,true) ||
           !ResumeToolBatch(current,doc,resumed,false))return null;
        var ld=last[0].P("Delivery");var first=resumed[0].P("Delivery");
        int frame=ld.I("InputFrame"),seen=ld.I("InputObservation"),at=mark.I("ResumeFrame");
        if(frame>at || first.I("InputFrame")<at || first.I("InputObservation")<=seen ||
           !(Stamp(ld,"InputCapturedAtUtc")<outage) || !(Stamp(first,"InputCapturedAtUtc")>Stamp(mark,"Time")))return null;

        var text=user.S("content");
        string head=FormattableString.Invariant($"Your T{t} E{e} session paused during provider call {r+1}. ")+
            "That request returned no orders. Earlier actions remain in effect. Check the refreshed player state and your own notes. "+
            "Do not repeat earlier changes or unconfirmed orders. Continue with the remaining calls and finish explicitly.";
        if(!text.StartsWith(head+"\n",StringComparison.Ordinal) || text.IndexOf(head,StringComparison.Ordinal)!=text.LastIndexOf(head,StringComparison.Ordinal))return null;
        string kind="CounterOnly";
        if(!text.StartsWith(head+"\n\n",StringComparison.Ordinal)){
            int n=text.IndexOf("\n\n",head.Length+1,StringComparison.Ordinal);
            if(n<0 || n-head.Length>384)return null;
            string summary=text[(head.Length+1)..n];
            var names=new List<string>();
            foreach(string name in new[]{"read_manual","inspect_definition","view_panel"}){
                int count=last.Count(x=>x.S("ToolName")==name);
                if(count>0)names.Add(FormattableString.Invariant($"{name} x{count}"));
            }
            const string revised="Previous tool messages were not restored. Upstream receipt of the failed request is unknown.";
            bool clarified=summary.StartsWith(revised+" ",StringComparison.Ordinal);
            string start=(clarified?revised:"Earlier tool replies are absent here.")+FormattableString.Invariant($" R{r} read only at F{frame} O{seen} ({string.Join(", ",names)}). Resume snapshot F{at} O");
            const string end=". Recheck only what you still need with current read-only tools. Never resubmit orders to recover replies.";
            if(summary.Length<=start.Length+end.Length || !summary.StartsWith(start,StringComparison.Ordinal) || !summary.EndsWith(end,StringComparison.Ordinal) ||
               !int.TryParse(summary[start.Length..^end.Length],NumberStyles.None,CultureInfo.InvariantCulture,out int opening) ||
               opening<=seen || opening>first.I("InputObservation") ||
               summary!=start+opening.ToString(CultureInfo.InvariantCulture)+end)return null;
            if(clarified && summary.Length>=320)return null;
            kind=clarified?"ReadCountsUnknownUpstream":"ReadCountsOnly";
        }
        // A matching query under a new id is a new call. Keep repetitions multiplicity, never infer a motive.
        J[] earlier=[];int? predecessor=null;
        if(r>1 && calls.Where(x=>Ours(x) && x.I("SubPhaseIndex")==1 && x.I("Round")==r-1).ToArray() is [var early] &&
           Call(early,r-1) && early.I("CallSequence")<p && SignPassage(early) &&
           earlierReadPassages.Contains(early.I("CallSequence")) && Stamp(early,"TimestampUtc")<before &&
           calls.All(x=>!Ours(x) || x.I("CallSequence")<=early.I("CallSequence") || x.I("CallSequence")>=p)){
            var extra=tools.Where(x=>x.I("ProviderCallSequence")==early.I("CallSequence")).ToArray();
            if(extra.Length is >0 and <=64 && extra.All(x=>x.S("ToolName") is "view_panel" or "read_manual" or "inspect_definition") &&
                OneToOne(extra,early.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray()) &&
                PackedRelayReads(previous,early,extra,limit)){
                var d=extra[0].P("Delivery");
                if(d.I("InputFrame")<=frame && d.I("InputObservation")<seen &&
                   Stamp(d,"InputCapturedAtUtc")<Stamp(ld,"InputCapturedAtUtc")){
                    earlier=extra;predecessor=early.I("CallSequence");
                }
            }
        }
        if(!NewReadIds(prior,last) || !NewReadIds(current,resumed))return null;
        var counts=MatchReadGroups(earlier,last,resumed);
        return new(t,e,p,f,c,earlier.Length,last.Length,frame,seen,at,first.I("InputObservation"),counts.Paired,kind)
            {EarlierSender=predecessor,Requeries=counts};
    }

    static bool ResumeToolBatch(J sender,J doc,J[] rows,bool strictReads,bool followup=false)
    {
        int seq=sender.I("CallSequence");int r=sender.I("Round");
        var menu=doc.List("tools").Select(x=>x.At("function.name").Value()).ToHashSet(StringComparer.Ordinal);
        var hashes=sender.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
        if(rows.Length is 0 or >64 || sender.I("CommandCount")!=rows.Count(x=>x.S("ToolName")=="inspect_definition") ||
           !OneToOne(rows,hashes) || !UniqueKeys(sender) || !UniqueKeys(doc))return false;
        var first=rows[0].P("Delivery");
        for(int k=0;k<rows.Length;k++){
            var row=rows[k];var d=row.P("Delivery");
            if(!UniqueKeys(row) || !Binds(row,sender.I("Turn"),sender.I("EmpireIndex"),r,hashes,menu) ||
               hashes[k]!=ToolDigest(row.S("ToolCallId"),row.S("ToolName"),row.S("ArgumentsJson")) ||
               row.I("ProviderCallSequence")!=seq || !row.B("Succeeded") ||
               row.I("VerifiedActions")!=0 || row.I("OrderRows")!=0 || row.P("Observation").Known() ||
               row.P("ReceiptId").Known() || row.P("PendingVerification").ValueKind!=JsonValueKind.False ||
               row.P("IsEndTurnGate").ValueKind!=JsonValueKind.False || !string.IsNullOrEmpty(row.S("ErrorCode")) ||
               row.S("ToolName") is not ("read_manual" or "inspect_definition" or "view_panel") &&
                   (strictReads || row.S("ToolName")!="map_pins" && !(followup && row.S("ToolName")=="map_city")) ||
               d.I("Schema")!=1 || d.I("BodyChars")<=0 || !UpperDigest(d.S("BodySha256")) ||
               d.I("InputFrame")<0 || d.I("InputObservation")<=0 || d.I("InputFrame")!=first.I("InputFrame") ||
               d.I("InputObservation")!=first.I("InputObservation") || d.I("ReturnedFrame")!=d.I("InputFrame") ||
               d.I("ReturnedObservation")!=d.I("InputObservation") || Stamp(d,"InputCapturedAtUtc") is not {} clock ||
               clock!=Stamp(first,"InputCapturedAtUtc") || clock!=Stamp(d,"ReturnedCapturedAtUtc"))return false;
        }
        return true;
    }
}
