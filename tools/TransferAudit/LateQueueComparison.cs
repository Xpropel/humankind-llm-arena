using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static int PriorityVersion(J row)
    {
        if(row.P("TimingReadback").ValueKind==JsonValueKind.Undefined &&
            row.P("PriorityPass").ValueKind==JsonValueKind.Undefined)return 0;
        return row.I("DetailSchema")==3 && row.I("TimingReadback")==1 &&
            row.S("Phase") is "Update" or "LateUpdate" && row.I("Revision")>=0 &&
            IsReadyFlag(row,"PriorityPass") && (!row.B("PriorityPass") || row.I("Revision")==0) &&
            Stamp(row,"BeganUtc") is {} start && Stamp(row,"Utc") is {} end && start<=end?1:-1;
    }
    sealed record LaterSample(SimulationWitness Observation,DateTimeOffset Captured,DateTimeOffset Began,DateTimeOffset Sampled);
    readonly Dictionary<string,LaterSample> laterByView=new(StringComparer.OrdinalIgnoreCase);
    readonly List<object> delayedQueue=[];
    // Keep only a single later sample for this same published frame. It cannot
    // serve as direct evidence, even when every construction ID agrees.
    static LaterSample? AfterView(J sample,J meta,SimulationWitness witness,string basis)
    {
        if(basis!="AfterCapture" || sample.I("DetailSchema")!=3 || sample.I("Revision")!=0 ||
            sample.I("Turn")!=witness.Turn || sample.I("Frame")!=witness.Frame ||
            meta.I("Turn")!=witness.Turn || meta.I("EmpireIndex")!=witness.Viewer ||
            meta.I("SandboxFrame")!=witness.Frame || meta.S("GameId")=="" || meta.S("LoadId")=="" ||
            meta.S("GameId")!=sample.S("Game") || meta.S("LoadId")!=sample.S("Load") ||
            witness.Actual.I("Seat")!=witness.Viewer || !PublishedAt(witness.Actual.I("Frame"),witness.Frame) ||
            Stamp(meta,"CapturedAtUtc") is not {} captured || Stamp(sample,"BeganUtc") is not {} start ||
            Stamp(sample,"Utc") is not {} end || captured>=start || start>end ||
            end-captured>TimeSpan.FromMilliseconds(100))return null;
        return new(witness,captured,start,end);
    }
    void ReviewDelayedQueue(ActionWitness w,J pre,J post,Check[] rows)
    {
        string p=pre.S("Sha256"),q=post.S("Sha256");
        if(w.Kind!="reorder_construction" || p.Same(q) || directByView.ContainsKey(q) ||
            !directByView.TryGetValue(p,out var a) || !laterByView.TryGetValue(q,out var late) ||
            !WitnessPair(a,late.Observation,w.T,w.Seat,pre.I("SandboxFrame"),w.Frame) ||
            w.After.P("Meta").I("SandboxFrame")!=w.Frame ||
            Stamp(w.After.P("Meta"),"CapturedAtUtc")!=late.Captured ||
            Stamp(w.Before.P("Meta"),"CapturedAtUtc") is not {} at || at>=late.Captured ||
            rows.Count(c=>c.Stage=="GameEffect" && c.Key==w.Kind+".IndexAndRows" && c.Status=="Match" &&
                c.Seat==w.Seat && c.Turn==w.T && c.Round==w.Round && c.Frame==w.Frame)!=1)return;
        var recheck=EconomicTarget(w,a,late.Observation);
        delayedQueue.Add(new{Turn=w.T,w.Seat,w.Round,Input=a.Frame,w.Frame,Action=w.Kind,Before=p,After=q,
            Earlier=a.NativeSha256,Later=late.Observation.NativeSha256,late.Captured,late.Began,late.Sampled,
            StartDelayMs=(late.Began-late.Captured).TotalMilliseconds,
            FinishDelayMs=(late.Sampled-late.Captured).TotalMilliseconds,
            Disposition="AfterCapture",DirectCredit=false,Comparison=recheck.State,recheck.Evidence});
    }
}