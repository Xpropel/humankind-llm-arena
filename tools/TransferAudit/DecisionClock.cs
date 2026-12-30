using System.Text.Json;
using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    // Independent comparison, never an input to order, delivery or scoring checks.
    // Keep only scalars and the already verified archive digest. No view JSON is retained.
    sealed record DecisionImage(int Turn,int Seat,int Frame,bool Opening,string Digest,ulong Owner,RetiredStamp? Clock);
    sealed record DecisionFinding(int Sequence,string State,string? Source=null);
    readonly HashSet<DecisionImage> decisionImages=[];
    bool? hasDecisionMarkers;

    static DateTimeOffset? DecisionUtc(J obj,string key)
    {
        // TryGetDateTimeOffset can discard digits beyond the seventh. Reject instead.
        if(Stamp(obj,key) is not {} instant || instant.Offset!=TimeSpan.Zero)return null;
        string s=obj.S(key);
        int n=s.Length-(s.EndsWith('Z')?1:6);
        return (n==19 || n is >=21 and <=27 && s[19]=='.') && s[10]=='T' ? instant:null;
    }

    static bool DecisionKeys(J x)
    {
        if(x.ValueKind!=K.Object)return false;
        var keys=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return x.EnumerateObject().All(p=>keys.Add(p.Name.Trim()));
    }

    // Called after DecodeVerifiedView, which checks digest, exact keys, game/load and the index tuple.
    // The archive write timestamp is NOT an observation and need not precede this provider call.
    void RememberDecisionView(J v,string hash,bool opening,int t,int e,int frame)
    {
        if(preparation)return;
        hasDecisionMarkers??=calls.Any(c=>c.P("DecisionView").ValueKind==K.Object);
        if(hasDecisionMarkers!=true)return;
        RetiredStamp? clock=null;
        ulong owner=0;
        try{
            var a=v.P("Meta");
            if(t>0 && e is >=0 and <4 && frame>=0 && DecisionKeys(v) && DecisionKeys(a) &&
               !string.IsNullOrWhiteSpace(game) && !string.IsNullOrWhiteSpace(load) &&
               a.S("GameId")==game && a.S("LoadId")==load && a.I("Turn")==t && a.I("EmpireIndex")==e &&
               a.I("SandboxFrame")==frame && a.B("IsAlive") && a.P("EmpireGuid").ValueKind==K.Number &&
               a.P("EmpireGuid").TryGetUInt64(out owner) && owner>0 && !a.P("WorldSeed").Known() &&
               v.P("UnavailableSections").ValueKind==K.Array && !v.List("UnavailableSections").Any() &&
               DecisionUtc(a,"CapturedAtUtc")!=null)clock=CivicPanelClock(a,"");
        }catch(Exception ex) when(ex is InvalidOperationException or ArgumentException or FormatException or JsonException){
            clock=null;
        }
        decisionImages.Add(new(t,e,frame,opening,hash,owner,clock));
    }

    static bool DecisionOrdered(RetiredStamp a,RetiredStamp b)=>a==b ||
        a.Frame<=b.Frame && a.Observation<b.Observation && a.Time<b.Time;

    bool DecisionRequest(J c,int seq,int turn,int seat)
    {
        int p=c.I("SubPhaseIndex"),r=c.I("Round");
        var cfg=m.P("RedactedConfig");
        int normal=cfg.I("PlayerRoundsPerTurn"),wake=cfg.I("TacticalWakeUpRounds");
        if(seq<1 || !transitProviders.Contains(seq) || !SignPassage(c) ||
           wireMeasures.GetValueOrDefault(seq) is not {Binding:"Bound",FirstUserChars:>0} ||
           calls.Count(x=>x.I("CallSequence")==seq)!=1 ||
           normal is <1 or >100 || p<1 || r<1 || p>1 && (wake is <1 or >40) ||
           r>(p==1?normal:wake) || c.S("PhaseKind")!=(p==1?"Interactive":"WakeUp") ||
           c.I("CallIndexWithinTurn")!=(p-1L)*Math.Max(20,Math.Max(normal,wake))+r)return false;
        var rows=tools.Where(x=>x.I("ProviderCallSequence")==seq).ToArray();
        return rows.All(x=>x.I("Turn")==turn && x.I("EmpireIndex")==seat && x.I("Round")==r) &&
            OneToOne(rows,c.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray());
    }

    // A previously returned view is a lower bound, not necessarily the decision page.
    // A no-refresh read can legitimately reuse the exact same observation and time.
    bool DecisionOrder(J c,int seq,int t,int e,RetiredStamp clock,DateTimeOffset done)
    {
        int phase=c.I("SubPhaseIndex"),round=c.I("Round");
        var earlier=calls.Where(x=>x.I("Turn")==t && x.I("EmpireIndex")==e &&
            x.I("CallSequence")<seq).OrderByDescending(x=>x.I("CallSequence")).ToArray();
        if(earlier.Length==0){
            if(phase!=1 || round!=1)return false;
        }else{
            var last=earlier[0];
            if(DecisionUtc(last,"TimestampUtc") is not {} prev || prev>=done ||
               last.I("CallIndexWithinTurn")>=c.I("CallIndexWithinTurn") ||
               (round==1 ? last.I("SubPhaseIndex")>=phase :
                 last.I("SubPhaseIndex")!=phase || last.I("Round")!=round-1))return false;
            var prior=last.P("DecisionView");
            if(prior.ValueKind!=K.Undefined && (prior.I("Turn")!=t || prior.I("Seat")!=e ||
               DecisionPoint(prior) is not {} bound || !DecisionOrdered(bound,clock)))return false;
        }
        foreach(var row in tools){
            if(row.I("Turn")!=t || row.I("EmpireIndex")!=e ||
               row.I("ProviderCallSequence") is not >0 || row.I("ProviderCallSequence")>seq)continue;
            var d=row.P("Delivery");
            bool current=row.I("ProviderCallSequence")==seq;
            bool Compatible(string side)
            {
                if(!d.P(side+"Observation").Known() && !d.P(side+"CapturedAtUtc").Known()){
                    // Legacy frames can rule out a clock but cannot establish the same read.
                    // Delivery uses nullable Int32. Zero is valid; I()'s -1 fallback is not a wire value.
                    var value=d.P(side+"Frame");
                    if(!value.Known())return true;
                    return value.ValueKind==K.Number && value.TryGetInt32(out int f) && f>=0 &&
                        (current?clock.Frame<=f:f<=clock.Frame);
                }
                return d.I("Schema")==1 && DecisionUtc(d,side+"CapturedAtUtc")!=null &&
                    CivicPanelClock(d,side) is {} endpoint &&
                    (current?DecisionOrdered(clock,endpoint):DecisionOrdered(endpoint,clock));
            }
            if(!Compatible("Input") || !Compatible("Returned"))return false;
        }
        return true;
    }

    static bool DecisionName(JsonProperty p)=>p.Name.Trim().Replace("_","").Replace("-","")
        .Equals("DecisionView",StringComparison.OrdinalIgnoreCase);

    static RetiredStamp? DecisionPoint(J h)=>WholeObject(h,6) && h.I("Schema")==1 &&
        h.I("Turn")>0 && h.I("Seat") is >=0 and <4 && h.I("Frame")>=0 &&
        h.P("SeatObservation").ValueKind==K.Number && h.P("SeatObservation").TryGetInt64(out long n) &&
        n>0 && DecisionUtc(h,"CapturedAtUtc") is {} utc ? new RetiredStamp(h.I("Frame"),n,utc):null;

    DecisionFinding DecisionComparison(J c)
    {
        int seq=c.I("CallSequence");
        DecisionFinding Result(string state)=>new(seq,state);
        try{
            var keys=c.EnumerateObject().Where(DecisionName).Take(2).ToArray();
            if(keys.Length==0)return Result("Unmarked");
            var h=c.P("DecisionView");
            if(keys.Length!=1 || !DecisionKeys(c) || DecisionPoint(h) is not {} clock)return Result("InvalidMarker");
            int t=c.I("Turn"),e=c.I("EmpireIndex"),f=h.I("Frame");
            if(t!=h.I("Turn") || e!=h.I("Seat"))return Result("ScopeConflict");
            if(!DecisionRequest(c,seq,t,e))return Result("UnverifiedRequest");
            var utc=clock.Time;
            if(DecisionUtc(c,"TimestampUtc") is not {} done || c.P("TotalElapsedMs").D() is not decimal ms || ms<=0 ||
               utc>=done || !DecisionOrder(c,seq,t,e,clock,done))return Result("ClockConflict");
            // As for PeaceOpeningAudit, elapsed is rounded to hundredths of a millisecond.
            // This is only a necessary upper bound, not the actual send time.
            decimal Margin(DateTimeOffset x)=>(done-x).Ticks/10000m-0.005m;
            if(Margin(utc)<ms)return Result("UnverifiedTime");

            var same=decisionImages.Where(x=>x.Seat==e && x.Turn==t).ToArray();
            if(same.Where(x=>x.Clock!=null).Select(x=>x.Owner).Distinct().Take(2).Count()>1)
                return Result("ArchiveConflict");
            foreach(var row in same){
                if(row.Clock is not {} a){
                    if(row.Opening || row.Frame==f)return Result("ArchiveIncomplete");
                    continue;
                }
                if(!DecisionOrdered(a,clock) && !DecisionOrdered(clock,a))return Result("ArchiveConflict");
                if(!DecisionOrdered(a,clock) && (row.Opening || Margin(a.Time)>=ms))return Result("ClockConflict");
            }
            var at=same.Where(x=>x.Frame==f).ToArray();
            var index=views.Where(x=>x.I("Turn")==t && x.I("Seat")==e && x.I("SandboxFrame")==f).ToArray();
            foreach(var v in index){
                if(!at.Any(x=>!x.Opening && x.Digest.Same(v.S("Sha256"))))return Result("ArchiveIncomplete");
            }
            foreach(var item in at){
                if(item.Opening){
                    if(!openings.TryGetValue((t,e),out int first) || first!=f ||
                       !item.Digest.Same(signOpeningHashes.GetValueOrDefault((t,e))??""))return Result("ArchiveIncomplete");
                }else{
                    var rows=index.Where(v=>item.Digest.Same(v.S("Sha256"))).ToArray();
                    if(rows.Length==0 || item.Clock is not {} a || rows.Any(v=>v.I("Seq")<1 ||
                       !EchoedProjectClock(v,a.Observation,a.Time) ||
                       v.P("CapturedAtUtc").Known() && DecisionUtc(v,"CapturedAtUtc")!=a.Time))return Result("ArchiveIncomplete");
                }
            }
            if(at.Length==0)return Result("NoFrame");
            var exact=at.Where(x=>x.Clock==clock).ToArray();
            if(exact.Length==0)return Result("SameFrameOtherRead");
            if(exact.Any(x=>!x.Digest.Same(exact[0].Digest)))return Result("ArchiveConflict");
            return new(seq,"SameRead",exact.All(x=>x.Opening)?"Opening":exact.All(x=>!x.Opening)?"Action":"Both");
        }catch(Exception ex) when(ex is JsonException or InvalidOperationException or ArgumentException or FormatException or OverflowException){
            return Result("Unverified");
        }
    }

    object DecisionViewReport()
    {
        var rows=calls.OrderBy(x=>x.I("CallSequence")).Select(DecisionComparison).ToArray();
        return new{Schema=1,DiagnosticOnly=true,ScoreCredit=0,DeliveryCredit=0,
            Scope="Request-side observation clock only. SameRead matches a verified opening or action view visited by this audit. No model text, receipt, execution or freshness at dispatch is established.",
            Calls=rows.Length,Counts=rows.GroupBy(x=>x.State).ToDictionary(g=>g.Key,g=>g.Count()),Rows=rows};
    }
}
