using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    private sealed record Observation(int Turn,int Seat,int Frame,string Clock,bool SimulationAligned,
        int ProjectionDifferences,int SimulationDifferences,int Missing,int Excluded);
    private readonly Dictionary<string,Observation> observationProof=new(StringComparer.OrdinalIgnoreCase);
    static Observation SampleQuality(int t,int e,int frame,string clock,IEnumerable<Check> list)
    {
        var items=list.Where(c=>c.Turn==t&&c.Seat==e&&c.Frame==frame).ToArray();
        bool Has(string key)=>items.Count(c=>c.Stage is "SimulationClock" or "SimulationClockRepeat" &&
            c.Key==key && c.Status=="Match")==1;
        bool aligned=Has("Viewer") && Has("Frame");
        var ai=items.Where(c=>c.Stage.StartsWith("Native",StringComparison.Ordinal) &&
            c.Stage is not ("NativeClock" or "NativeRevision")).ToArray();
        var sim=items.Where(c=>c.Stage.StartsWith("Simulation",StringComparison.Ordinal)).ToArray();
        var both=ai.Concat(sim).ToArray();
        return new(t,e,frame,clock,aligned,ai.Count(c=>c.Status=="Mismatch"),sim.Count(c=>c.Status=="Mismatch"),
            both.Count(c=>c.Status is "Missing" or "Ambiguous" or "OffClock" or "Unavailable" or "DifferentQueueItem" or "InvalidSource"),
            both.Count(c=>c.Status is not ("Missing" or "Ambiguous" or "OffClock" or "Unavailable" or "DifferentQueueItem" or "InvalidSource" or "Match" or "Mismatch" or "NativeSentinel")));
    }

    Observation? AtObservation(J[] source,int turn,int seat,int frame)
    {
        if(source.Length!=1 || source[0].I("SandboxFrame")!=frame ||
            !observationProof.TryGetValue(source[0].S("Sha256"),out var item) ||
            item.Turn!=turn || item.Frame!=frame || item.Seat!=seat)return null;
        return item;
    }

    static bool Timed(Observation? a,Observation? b)=>a is {Clock:"AsOf"} && b is {Clock:"AsOf"} &&
        a.Seat==b.Seat && a.Turn==b.Turn && a.Frame<b.Frame;
    static bool NoDifference(Observation? a) => a is {Clock:"AsOf",ProjectionDifferences:0,
        SimulationDifferences:0,SimulationAligned:true,Missing:0};
    static bool VerifiedPair(Observation? a,Observation? b)=>Timed(a,b) && NoDifference(a) && NoDifference(b);
    bool Specific(Outcome x)=>x.Acknowledged=="Match" && x.State=="Match" && (FullyReturned(x) || DetailedNext(x));
    bool AlignedReceipt(Outcome x)=>Specific(x) && x.Issues==0 && x.NativePaired && VerifiedPair(x.Before,x.After);
    static int AllDifferences(Observation? a)=>a==null?0:a.SimulationDifferences+a.ProjectionDifferences;

    object Consistency()
    {
        var sent=orders.Where(x=>x.S("Outcome") is not ("TurnControl" or "NotGameOrder") && Dispatched(x)).ToArray();
        var probes=checks.Where(c=>c.Stage=="NativeClock").ToArray();
        var response=checks.Where(c=>c.Stage=="FeedbackInRequest").ToArray();
        var eligible=response.Where(ComparableReply).ToArray();
        return new{
            Rule="Scoped effects and action-specific feedback. Counts alone are excluded. As-of uses the latest completed sample at or before each exact view hash. Single untimed or later samples remain diagnostic only.",
            Boundaries="As-of covers paired observations and observed conflicts. Untested fields, different sources and native sentinels do not become measured facts.",
            Clock=Ratio(probes.Count(c=>c.Status=="Match"),probes.Length),
            ClockStatus=probes.GroupBy(x=>x.Status).ToDictionary(g=>g.Key,g=>g.Count()),
            SimulationMatchesByClock=ReadbackMatchSummary(),
            ToolResponses=Ratio(eligible.Count(x=>x.Status=="Match"),eligible.Length),
            ToolResponseStatus=response.GroupBy(x=>x.Status).ToDictionary(g=>g.Key,g=>g.Count()),
            Posted=sent.Length,PostedWithSpecificFeedback=Ratio(outcomes.Count(Specific),sent.Length),
            WithBothAsOf=Ratio(outcomes.Count(x=>x.NativePaired),sent.Length),
            WithAsOfAndNoObservedDifference=Ratio(outcomes.Count(o=>Specific(o) && o.NativePaired &&
                AllDifferences(o.Before)==0 && AllDifferences(o.After)==0),sent.Length),
            SimulationScope="The frame has a direct simulation witness for that viewer. This does not certify the specific action target or result.",
            WithAlignedSimulationFrames=Ratio(outcomes.Count(o=>o.NativePaired && o.Before is {SimulationAligned:true} &&
                o.After is {SimulationAligned:true}),sent.Length),
            WithAlignedClocksAndNoObservedIssue=Ratio(outcomes.Count(AlignedReceipt),sent.Length),
            WithAlignedClocksAndNoObservedIssueOrExclusion=Ratio(outcomes.Count(x=>AlignedReceipt(x) &&
                ZeroExclusions(x.Before,x.After)),sent.Length),
            MissingAppliedOutcomes=sent.Count(x=>x.S("Outcome")=="Applied")-outcomes.Count,
            Detailed=outcomes.Select(o=>new{o.Turn,o.Seat,o.Round,o.Sequence,o.Ordinal,o.Action,o.Tool,o.InputFrame,o.Frame,
                o.Acknowledged,o.State,o.Returned,o.Receipt,Full=FullyReturned(o),DetailedCarry=DetailedNext(o),
                CountOnly=NextReceipt(o)&&!DetailedNext(o),Specific=Specific(o),o.Before,o.After,
                BothAsOf=o.NativePaired,RecordedIssues=o.Issues,ObservedDifferences=AllDifferences(o.Before)+AllDifferences(o.After),
                CleanPair=AlignedReceipt(o)})
        };
    }
}
