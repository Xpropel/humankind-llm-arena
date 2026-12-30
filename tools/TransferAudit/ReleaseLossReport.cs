using System.Text;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    // Counts, seat indices and frames only. Never return a decision ID, a
    // digest, a provider message or an untrusted status string.
    sealed record ReleaseLossRow(int Turn,int Seat,int PreviousSeat,int BeforeReleaseFrame,
        int BeforeReadyBarrierFrame,int RecheckFrame,int OverviewFrame,int BarrierFrame,int FollowingFrame);
    sealed record ReleaseLossResult(string State,ReleaseLossRow[] Rows)
    {
        public bool DiagnosticOnly=>true;
        public int ScoreCredit=>0;
        public int OrderCredit=>0;
        public int ExemptionCredit=>0;
        public bool JournalIndependentlyAuthenticated=>false;
        public bool NativeEliminationVerified=>false;
        public string Scope=>"Rows correlate operator readings and no recorded attempt for a later seat with an earlier ready ticket. The original release checks stand.";
    }

    static ReleaseLossResult NoReleaseLoss(string state)=>new(state,[]);
    static J[]? ReadLossLines(byte[] bytes)
    {
        if(bytes.Length==0 || CompleteLength(bytes)!=bytes.Length)return null;
        var entries=new List<J>();
        using var reader=new StringReader(new UTF8Encoding(false,true).GetString(bytes));
        while(reader.ReadLine() is string line){
            if(line.Length==0)return null;
            entries.Add(Parse(line));
        }
        return entries.ToArray();
    }

    ReleaseLossResult ReleaseLossReport()
    {
        // A partial live ledger cannot prove absence. Failure of this optional
        // sidecar must not change the original checks or their exit status.
        if(live || preparation)return NoReleaseLoss("NotClosedPlay");
        try{
            string journal=Child("operator_release_losses.jsonl");
            if(!File.Exists(journal))return NoReleaseLoss("NoJournal");
            if(ReadLossLines(ReadPublishedBytes(journal)) is not {} entries)return NoReleaseLoss("IncompleteJournal");
            if(ReadRows("trial_continuations.jsonl").Length!=0)return NoReleaseLoss("ContinuationUnverified");
            using(var input=File.OpenRead(Child("action_audit.jsonl"))){
                if(input.Length==0 || input.Seek(-1,SeekOrigin.End)<0 || input.ReadByte()!='\n')
                    return NoReleaseLoss("IncompleteActionLedger");
            }
            return ReviewReleaseLosses(entries,ReadRows("turn_metrics.jsonl"),ReadRows("operator_eliminations.jsonl"),
                new(t=>Parse(ReadPublishedBytes(Child($"operator_control/turn_{t:D4}.json"))),
                    PostedReleaseMarker,LossDecision));
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException or
            InvalidDataException or InvalidOperationException or ArgumentException or FormatException or OverflowException){
            return NoReleaseLoss("UnreadableEvidence");
        }
    }

    static bool LossLifeFields(J entry)=>WholeObject(entry,28) && DecisionKeys(entry) &&
        entry.I("Schema")==1 && entry.S("Mode")=="EliminatedDuringRelease" &&
        entry.B("FirstAlive") && entry.B("FirstControlled") && ExplicitFalse(entry,"FirstSubmitted") &&
        ExplicitFalse(entry,"FirstEngineReady") && ExplicitFalse(entry,"RecheckAlive") &&
        entry.B("RecheckControlled") && ExplicitFalse(entry,"RecheckSubmitted") &&
        ExplicitFalse(entry,"OverviewAlive") && ExplicitFalse(entry,"ControlAlive") &&
        entry.B("Controlled") && ExplicitFalse(entry,"HasSubmittedEndTurnForCurrentTurn");

    bool LossHistory(J[] metrics,J row,int e,int count)
    {
        int t=row.I("Turn");
        bool Dead(J observation,string key="Empires")=>ReleaseLife(observation,key,count,out var set) && !set[e];
        bool Alive(J observation)=>ReleaseLife(observation,"Empires",count,out var set) && set[e];
        if(!Alive(row) || !Alive(row.P("BeforeRelease")) || !Dead(row.P("Following")) ||
           !Dead(m,"LatestStandings") || !HasRows(m,"FinalStandings") ||
           m.List("FinalStandings").Any() && !Dead(m,"FinalStandings") ||
           m.I("StandingsObservedTurn")<row.At("Following.Turn").D() ||
           m.I("StandingsObservedFrame")<row.At("Following.Frame").D())return false;
        foreach(var metric in metrics){
            int other=metric.I("Turn");
            if(metric.B("Played") && other==t)continue;
            foreach(var part in new[]{metric,metric.P("BeforeRelease"),metric.P("Following")})
                if(part.Known() && !(other<t?Alive(part):Dead(part)))return false;
        }
        return true;
    }

    bool LossSequence(J[] journal,J[] played)
    {
        var seats=new HashSet<int>();var stamps=new HashSet<Guid>();
        int prior=0,last=-1;
        DateTimeOffset priorUtc=DateTimeOffset.MinValue;
        foreach(var entry in journal){
            int t=entry.I("Turn"),e=entry.I("Seat"),p=entry.I("PreviousSeat");
            if(!LossLifeFields(entry) || entry.S("RunId")!=id || entry.S("GameId")!=game ||
               entry.S("LoadId")!=load || t<=0 || t<prior || t==prior && e<=last || p<0 || p>=e ||
               e>=m.I("NumberOfMajorEmpires") || !seats.Add(e) ||
               !Guid.TryParseExact(entry.S("DecisionId"),"D",out var stamp) || stamp==Guid.Empty || !stamps.Add(stamp) ||
               played.Count(r=>r.I("Turn")==t)!=1 || DecisionUtc(entry,"RecordedAtUtc") is not {} utc ||
               utc<=priorUtc)return false;
            prior=t;last=e;priorUtc=utc;
        }
        return journal.Length>0;
    }

    static bool ScopedLossPost(J note,J prior,J next,DateTimeOffset lastAt,int minimum,
        J metric,out DateTimeOffset recorded)
    {
        recorded=default;
        int recheck=note.I("RecheckFrame"),overview=note.I("OverviewFrame"),frame=note.I("BarrierFrame");
        if(!prior.Known() || prior.I("EmpireIndex")!=note.I("PreviousSeat") ||
           prior.S("Hash")!=note.S("PreviousActionHash") ||
           note.I("BeforeReleaseFrame")!=metric.P("BeforeRelease").I("Frame") ||
           note.I("BeforeReadyBarrierFrame")!=metric.P("BeforeReadyWait").I("BarrierFrame") ||
           recheck<=note.I("BeforeReadyBarrierFrame") || recheck<minimum || overview<recheck ||
           frame<overview || frame>metric.P("Following").I("Frame") ||
           DecisionUtc(prior,"TimestampUtc") is not {} post ||
           DecisionUtc(note,"CapturedAtUtc") is not {} seen || seen<=post || seen<=lastAt ||
           DecisionUtc(note,"RecordedAtUtc") is not {} saved || saved<seen ||
           DecisionUtc(metric,"TimestampUtc") is not {} metricAt || saved>=metricAt ||
           next.Known() && (DecisionUtc(next,"TimestampUtc") is not {} after || after<=saved))return false;
        recorded=saved;
        return true;
    }

    ReleaseLossResult ReviewReleaseLosses(J[] journal,J[] metrics,J[] early,ReleaseFiles files)
    {
        if(live || preparation || m.S("Status") is not ("Completed" or "EndedWithoutScoreboard") ||
           !UniqueKeys(m) || !DecisionKeys(m) || m.S("PluginVersion")!="0.6.20" ||
           DecisionUtc(m,"StartedAtUtc") is not {} startTime || DecisionUtc(m,"EndedAtUtc") is not {} endTime ||
           endTime<=startTime)return NoReleaseLoss("RunUnverified");
        var played=metrics.Where(x=>x.B("Played")).ToArray();
        if(metrics.Any(x=>!UniqueKeys(x) || !DecisionKeys(x) || x.I("Turn")<=0 ||
              x.P("Played").ValueKind is not (K.True or K.False)) ||
           played.Length==0 || played.Length!=m.I("TotalTurnsCompleted") ||
           played[0].I("Turn")!=m.I("FirstRecordedTurn") || m.I("LastRecordedTurn")!=metrics[^1].I("Turn") ||
           played.Where((x,i)=>x.I("Turn")!=played[0].I("Turn")+(long)i).Any() ||
           metrics.Take(played.Length).Any(x=>!x.B("Played")) || metrics.Length>played.Length+1 ||
           !EliminationJournalBound(played,early) || !LossSequence(journal,played))return NoReleaseLoss("JournalUnverified");
        if(!ReleaseChain(orders) || m.I("TotalCommandsExecuted")!=orders.Length ||
           m.I("TurnControlRows")!=orders.Count(x=>x.S("Outcome")=="TurnControl") ||
           m.I("TotalLlmCalls")!=calls.Length || m.I("TotalToolCalls")!=tools.Length ||
           checks.Any(c=>c.Stage=="Conservation" && c.Status!="Match"))return NoReleaseLoss("LedgerUnverified");
        var results=new List<ReleaseLossRow>();
        var decisions=new HashSet<Guid>();
        foreach(var group in journal.GroupBy(x=>x.I("Turn"))){
            int t=group.Key;
            var row=played.Single(x=>x.I("Turn")==t);
            var op=files.Opening(t);
            int f=row.I("OpeningFrame"),b=row.P("BeforeRelease").I("Frame");
            var active=op.List("Control").Where(z=>z.B("IsLlmControlled") && z.B("IsAlive"))
                .Select(z=>z.I("EmpireIndex")).Order().ToArray();
            if(early.Any(x=>x.I("Turn")==t) || active.Length<2 || op.S("PluginVersion")!=m.S("PluginVersion") ||
               !OpeningControllers(op,row,active,out var opened) ||
               !RosterEqual(active,expectedPlayers.Where(v=>v.Turn==t).Select(v=>v.Seat).ToArray()) ||
               active.Any(e=>!openings.TryGetValue((t,e),out var at) || at!=f) ||
               DecisionUtc(row,"TimestampUtc") is not {} metricAt || metricAt>endTime)
                return NoReleaseLoss("OpeningUnverified");

            // Project only the two recorded first-read frame names for the
            // existing timeline validator. There were no before-release losses.
            var first=group.First();
            var firstClock=JsonSerializer.SerializeToElement(new{
                OverviewFrame=first.I("BeforeReleaseFrame"),BarrierFrame=first.I("BeforeReadyBarrierFrame")});
            if(!ReleaseTimeline(row,op,firstClock,played,opened,active,[]) ||
               !HasRows(row,"RoundCapAutoFinalizedEmpires") ||
               group.Any(x=>!active.Contains(x.I("Seat")) || !LossHistory(metrics,row,x.I("Seat"),opened.Length)))
                return NoReleaseLoss("LifeHistoryUnverified");

            var entries=group.ToDictionary(x=>x.I("Seat"));
            int[] posted=active.Where(e=>!entries.ContainsKey(e)).ToArray();
            var indices=Enumerable.Range(0,orders.Length).Where(i=>orders[i].I("Turn")==t && ReadyLike(orders[i])).ToArray();
            if(indices.Length==0 || !posted.SequenceEqual(indices.Select(i=>orders[i].I("EmpireIndex"))) ||
               indices.Any(i=>!GenuineReady(orders[i])) ||
               DecisionUtc(orders[indices[0]],"TimestampUtc") is not {} firstPost || firstPost<=startTime ||
               checks.Where(c=>c.Stage=="TurnTransition" && c.Turn==t && c.Seat==-1 && c.Frame==f &&
                   c.Key=="Controllers").ToArray() is not [{Status:"Mismatch"} mismatch] ||
               mismatch.Expected!=active.Length.ToString() || mismatch.Seen!=posted.Length.ToString())
                return NoReleaseLoss("ReleaseSetUnverified");

            int next=0,previous=-1,floor=first.I("BeforeReadyBarrierFrame");
            DateTimeOffset lastAt=startTime;
            foreach(int e in active){
                bool skipped=entries.TryGetValue(e,out var note);
                if(!skipped){
                    previous=indices[next++];
                    if(DecisionUtc(orders[previous],"TimestampUtc") is not {} post || post<=lastAt || post>=metricAt)
                        return NoReleaseLoss("PostClockUnverified");
                    lastAt=post;
                }
                J ready=skipped?default:orders[previous];
                if(!LossBinding(files,t,e,f,b,firstPost,ready,note,decisions))
                    return NoReleaseLoss("DecisionUnverified");
                if(!skipped)continue;
                if(previous<0 || !ScopedLossPost(note,orders[previous],
                    previous+1<orders.Length ? orders[previous+1] : default,lastAt,floor,row,out var recorded))
                    return NoReleaseLoss("PostLinkUnverified");
                floor=note.I("BarrierFrame");lastAt=recorded;
                results.Add(new(t,e,note.I("PreviousSeat"),b,note.I("BeforeReadyBarrierFrame"),
                    note.I("RecheckFrame"),note.I("OverviewFrame"),floor,row.P("Following").I("Frame")));
            }
        }
        return new("CorroboratedUnpostedDecision",results.ToArray());
    }
}
