using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Count only exact tool names and verbatim argument strings. An identical call
    // under a new ID never restores a previous answer. Two possible origins remain
    // ambiguous. Consume multiplicities without guessing which signed ID was reused.
    sealed record ResumeMatches(int Reads,int EarlierOnly,int PackedOnly,int EitherBatch,
        int SameBody,int ChangedBody,int BodyUnassigned,int NoBoundPair){
        public int Paired=>EarlierOnly+PackedOnly+EitherBatch;
    }
    sealed record ResumeReturn(int Sender,int Receiver,int Frame,int Observation,int BoundBodies,
        int EmptyTails,int LineBreaks,int RoundClocks,ResumeMatches Requeries);
    readonly HashSet<int> earlierReadPassages=[];

    static ResumeMatches MatchReadGroups(J[] earlier,J[] packed,J[] current)
    {
        int first=0,last=0,either=0,same=0,changed=0,unknown=0;
        static (string,string) Key(J row)=>(row.S("ToolName"),row.S("ArgumentsJson"));
        static (int,string) Issued(J row)=>(row.P("Delivery").I("BodyChars"),row.P("Delivery").S("BodySha256"));
        foreach(var fresh in current.GroupBy(Key)){
            var a=earlier.Where(x=>Key(x)==fresh.Key).ToArray();
            var b=packed.Where(x=>Key(x)==fresh.Key).ToArray();
            int n=Math.Min(a.Length+b.Length,fresh.Count());
            if(n==0)continue;
            if(a.Length==0)last+=n;else if(b.Length==0)first+=n;else either+=n;
            var prior=a.Concat(b).Select(Issued).Distinct().Take(2).ToArray();
            if(prior.Length!=1 || n!=fresh.Count()){unknown+=n;continue;}
            int equal=fresh.Count(x=>Issued(x)==prior[0]);
            same+=equal;changed+=n-equal;
        }
        return new(current.Length,first,last,either,same,changed,unknown,current.Length-first-last-either);
    }

    // Called once the ordinary source request and provider were checked. Retain
    // only its sequence so we never borrow a later menu to authenticate a read.
    void RegisterEarlierReads(J call,J doc,J[] batch)
    {
        int seq=call.I("CallSequence");var cfg=m.P("RedactedConfig");
        if(!SignPassage(call) || call.I("TransportTraceVersion")!=1 ||
           !RecordedPriorAttempts(call,AuditProfile(cfg,call.I("EmpireIndex"))) ||
           !MeasuredAllowance(cfg,call,doc) || !ResumeToolBatch(call,doc,batch,true) ||
           !UpperDigest(call.S("RequestSha256")) || !UniqueKeys(doc) ||
           orders.Any(x=>x.I("ProviderCallSequence")==seq || SameRound(x,call)))return;
        earlierReadPassages.Add(seq);
    }
    static bool SameRound(J x,J call)=>x.I("EmpireIndex")==call.I("EmpireIndex") &&
        x.I("Turn")==call.I("Turn") && x.I("Round")==call.I("Round") &&
        (!x.P("SubPhaseIndex").Known() || x.I("SubPhaseIndex")==call.I("SubPhaseIndex"));

    bool NewReadIds(J sender,J[] rows)
    {
        int seq=sender.I("CallSequence");
        var ids=rows.Select(t=>t.S("ToolCallId")).ToHashSet(StringComparer.Ordinal);
        return ids.Count==rows.Length && !tools.Any(t=>t.I("EmpireIndex")==sender.I("EmpireIndex") &&
            t.I("Turn")==sender.I("Turn") && t.I("ProviderCallSequence")!=seq &&
            t.I("ProviderCallSequence")<seq && ids.Contains(t.S("ToolCallId")));
    }

    // Independent evidence for newly issued responses only. Follow consecutive
    // successful inputs and stop on a gap, an order, a new pause or a new phase.
    void NoteResumedReturns(J sender,J receiver,J previous,J next,J[] stream)
    {
        int seq=sender.I("CallSequence"),to=receiver.I("CallSequence"),round=sender.I("Round");
        int t=sender.I("Turn"),e=sender.I("EmpireIndex");
        if(resumedRelayReads.Where(d=>d.Turn==t && d.Seat==e &&
              (d.NewReturns.LastOrDefault()?.Receiver??d.Continued)==seq).Take(2).ToArray() is not [var row] ||
           row.NewReturns.Count>=100 || seq<=0 || to<=seq || round<1 ||
           !SignPassage(sender) || !SignPassage(receiver) || sender.S("ServedModel")!=RelayModel ||
           receiver.S("ServedModel")!=RelayModel || sender.S("RequestSha256")==receiver.S("RequestSha256") ||
           !new[]{sender,receiver}.All(k=>k.I("Turn")==t && k.I("EmpireIndex")==e && k.I("SubPhaseIndex")==1 &&
              k.S("PhaseKind")=="Interactive" && k.I("CallIndexWithinTurn")==k.I("Round") &&
              k.S("ReasoningEffort")=="max" && k.I("MaxOutputTokens")==393216 &&
              UpperDigest(k.S("RequestSha256")) && RecordedPriorAttempts(k,AuditProfile(m.P("RedactedConfig"),e))) ||
           receiver.I("Round")!=round+1 || !UniqueKeys(previous) || !UniqueKeys(next) ||
           stream.FirstOrDefault(k=>k.I("CallSequence")>seq).I("CallSequence")!=to ||
           calls.Any(k=>k.I("Turn")==t && k.I("EmpireIndex")==e && k.I("CallSequence")>seq && k.I("CallSequence")<to) ||
           !(Stamp(sender,"TimestampUtc")<Stamp(receiver,"TimestampUtc")) ||
           orders.Any(x=>x.I("ProviderCallSequence")==seq || SameRound(x,sender)))return;
        var cfg=m.P("RedactedConfig");
        var batch=tools.Where(k=>k.I("ProviderCallSequence")==seq).ToArray();
        if(!ResumeToolBatch(sender,previous,batch,false,true) || !NewReadIds(sender,batch) ||
           !MeasuredAllowance(cfg,sender,previous) || !MeasuredAllowance(cfg,receiver,next) ||
           !PackedRelayReads(next,sender,batch,cfg.I("PlayerRoundsPerTurn")))return;
        var d=batch[0].P("Delivery");
        int frame=d.I("InputFrame"),obs=d.I("InputObservation");
        var prev=row.NewReturns.LastOrDefault();
        if(frame<(prev?.Frame??row.ResumeFrame) || (prev==null?obs!=row.FirstReturnedObservation:obs<=prev.Observation) ||
           Stamp(d,"InputCapturedAtUtc") is not {} start || !(start<Stamp(receiver,"TimestampUtc")) ||
           prev!=null && !(Stamp(tools.First(q=>q.I("ProviderCallSequence")==prev.Sender).P("Delivery"),"InputCapturedAtUtc")<start))return;
        var earlier=row.EarlierEcho==0?Array.Empty<J>():tools.Where(k=>k.I("ProviderCallSequence")==row.EarlierSender).ToArray();
        var packed=tools.Where(k=>k.I("ProviderCallSequence")==row.Prior).ToArray();
        if(earlier.Length!=row.EarlierEcho || packed.Length!=row.PackedReads)return;
        var ms=next.List("messages").TakeLast(batch.Length).ToArray();
        int none=ms.Where((entry,i)=>entry.S("content").Length==batch[i].P("Delivery").I("BodyChars")).Count();
        row.NewReturns.Add(new(seq,to,frame,obs,batch.Length,none,batch.Length-none-1,1,MatchReadGroups(earlier,packed,batch)));
    }
}
