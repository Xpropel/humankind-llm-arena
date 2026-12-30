using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Diagnostic sidecar only, after LoadSamples and RunChecks. Keep the whole-root
    // cutoff and the separate Ambiguous multi-revision report unchanged.
    static ClockEdge SingleSamplingWindow(IReadOnlyList<J> group,int turn,int seat,int frame,
        DateTimeOffset capture,DateTimeOffset sampled,int queries)
    {
        var invalid=new ClockEdge(turn,seat,frame,queries,group.Count,"Inconclusive");
        if(group.Count!=1 || turn<1 || seat is <0 or >3 || frame<0 || queries<1 ||
           capture==default || sampled==default)return invalid;
        var row=group[0];
        // The registered group already passed the trial's scope and unique-key
        // checks. Rejoin the timing hit to its exact root stamp before using it.
        if(row.I("Version")!=1 || PriorityVersion(row)!=1 || row.I("Revision")!=0 ||
           row.I("Turn")!=turn || row.I("Frame")!=frame || row.I("One")<1 ||
           row.I("Tiles") is <1 or >1000000 || row.I("Process")<1 ||
           row.S("Token")=="" || row.S("Game")=="" || row.S("Load")=="" ||
           Stamp(row,"BeganUtc") is not {} began || Stamp(row,"Utc") is not {} ended ||
           ended!=sampled || began>capture || ended<=capture ||
           RevisionFor(group,capture)!=-1)return invalid;
        long t=capture.UtcDateTime.Ticks,begin=began.UtcDateTime.Ticks,end=ended.UtcDateTime.Ticks;
        var root=invalid with{Root="FirstBatchOverlap",Revision=0,
            BeginMs=(begin-t)/10000m,EndMs=(end-t)/10000m};
        return DescribeSeatTiming(root,row,seat,frame,t,begin,end);
    }

    object SingleSamplingOverlaps()
    {
        var pending=new Dictionary<(int Turn,int Seat,int Frame,DateTimeOffset Capture,DateTimeOffset End),int>();
        foreach(var item in timings){
            J hit=JsonSerializer.SerializeToElement(item);
            if(hit.S("Disposition")!="SamplingOverlap" || hit.I("Count")!=1 ||
               hit.P("Selected").D()!=-1 || hit.P("DiagnosticOnly").D()!=0 ||
               Stamp(hit,"Captured") is not {} capture || Stamp(hit,"Sampled") is not {} end)continue;
            var key=(hit.I("Turn"),hit.I("Seat"),hit.I("Frame"),capture,end);
            pending[key]=pending.GetValueOrDefault(key)+1;
        }
        var rows=new List<ClockEdge>();
        foreach(var x in pending.OrderBy(p=>p.Key.Turn).ThenBy(p=>p.Key.Seat).ThenBy(p=>p.Key.Frame)
            .ThenBy(p=>p.Key.Capture).ThenBy(p=>p.Key.End)){
            var k=x.Key;
            if(revisions.TryGetValue((k.Turn,k.Frame),out var group))
                rows.Add(SingleSamplingWindow(group,k.Turn,k.Seat,k.Frame,k.Capture,k.End,x.Value));
            else rows.Add(new(k.Turn,k.Seat,k.Frame,x.Value,0,"Inconclusive"));
        }
        return new{DiagnosticOnly=true,NewDirectCredit=0,NewReceiptCredit=0,
            Scope="Single-revision SamplingOverlap only. Milliseconds relative to the player view. AfterSeat means the seat marker preceded the view. The whole sample still crossed it. Calls count clock lookups.",
            Rows=rows};
    }
}
