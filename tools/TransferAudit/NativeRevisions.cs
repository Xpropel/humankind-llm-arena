using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    readonly Dictionary<(int turn,int frame),List<J>> revisions=[];
    readonly List<object> timings=[];
    static DateTimeOffset? Stamp(J j,string name)=>j.P(name).ValueKind==JsonValueKind.String &&
        j.P(name).TryGetDateTimeOffset(out var value) && value!=default &&
        (j.S(name).EndsWith("Z",StringComparison.Ordinal) || j.S(name).EndsWith("+00:00",StringComparison.Ordinal))
            ?value:null;

    bool RegisterSample(J row)
    {
        int t=row.I("Turn"),f=row.I("Frame");
        var key=(t,f);
        if(row.I("DetailSchema")!=3)return !row.P("Revision").Known() && samples.TryAdd(key,row);
        var began=Stamp(row,"BeganUtc");var end=Stamp(row,"Utc");
        if(!began.HasValue || !end.HasValue || began>end || row.I("Revision")<0)return false;
        if(!revisions.TryGetValue(key,out var group)){
            if(row.I("Revision")!=0 || !samples.TryAdd(key,row))return false;
            revisions[key]=[row];return true;
        }
        var prior=group[^1];
        if(row.I("Revision")!=group.Count || began<=Stamp(prior,"Utc") || row.I("Tiles")!=prior.I("Tiles") ||
            row.P("Seats").GetRawText()==prior.P("Seats").GetRawText())return false;
        group.Add(row);
        return true;
    }

    // Select before inspecting any player facts. Never choose a later frame or
    // optimize the choice using the values that will be compared.
    static int RevisionFor(IReadOnlyList<J> group,DateTimeOffset? captured)
    {
        if(group.Count==0 || captured==null)return -1;
        int result=-1;
        for(int i=0;i<group.Count;i++){
            var end=Stamp(group[i],"Utc");
            var began=Stamp(group[i],"BeganUtc");
            if(end==null || began>end)return -1;
            if(end<=captured)result=i;
            else if(began==null || began<=captured)return -1;
            else break;
        }
        return result;
    }

    static string ClockBasis(IReadOnlyList<J> group,DateTimeOffset? captured,int asOf)
    {
        if(asOf>=0)return "AsOf";
        if(group.Count!=1)return "Ambiguous";
        if(captured==null)return "NoCaptureClock";
        if(Stamp(group[0],"Utc")==null)return "NoSampleClock";
        return Stamp(group[0],"BeganUtc")<=captured?"SamplingOverlap":"AfterCapture";
    }

    // Only a clocked witness can satisfy callers asking for an as-of reading.
    bool ReferenceFor(int turn,int seat,int frame,DateTimeOffset? captured,string source,out J sample)
    {
        bool eligible=ReferenceAt(turn,seat,frame,captured,source,out sample,out string basis) && basis=="AsOf";
        if(!eligible)sample=default;
        return eligible;
    }

    // Read a single same-frame sample as a diagnostic even when its capture time
    // is missing or later. Diagnostic rows never enter the as-of numerator.
    bool ReferenceAt(int turn,int seat,int frame,DateTimeOffset? captured,string source,out J sample,out string basis)
    {
        basis="NoNativeFrame";
        if(!samples.TryGetValue((turn,frame),out sample))return false;
        IReadOnlyList<J> group=revisions.TryGetValue((turn,frame),out var groupRows)?groupRows:[sample];
        int count=group.Count,idx=RevisionFor(group,captured);
        basis=ClockBasis(group,captured,idx);
        int diagnostic=idx<0 && count==1?0:-1;
        sample=idx>=0?group[idx]:diagnostic==0?group[0]:default;
        var sampled=Stamp(sample,"Utc");
        double? lag=sampled!=null&&captured!=null?Math.Round((captured.Value-sampled.Value).TotalMilliseconds,3):null;
        timings.Add(new{Turn=turn,Seat=seat,Frame=frame,Source=source,Captured=captured,Sampled=sampled,
            Count=count,Selected=idx,DiagnosticOnly=diagnostic,LagMs=lag,Disposition=basis,
            Priority=sample.I("TimingReadback")==1?(bool?)sample.B("PriorityPass"):null,Phase=sample.S("Phase")});
        CheckValue("NativeClock",turn,seat,0,frame,source,"AsOf",basis,idx<0?basis:"Match");
        if(count>1)CheckValue("NativeRevision",turn,seat,0,frame,source,"as-of",idx>=0?"as-of":"",idx<0?"Ambiguous":"Match");
        return idx>=0 || diagnostic>=0;
    }
}
