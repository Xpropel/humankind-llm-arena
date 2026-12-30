using System;
using System.Collections.Generic;
using System.Linq;

// Additive consistency report only. Retain diagnostic comparisons and all original classifications.
internal sealed partial class Trial
{
    readonly Dictionary<(string Basis,bool Published,string Kind,string Stage),int> simulationMatchScope=[];
    void RecordReadbackMatches(Observation observation,IEnumerable<Check> rows)
    {
        foreach(var q in rows){
            if(q.Turn!=observation.Turn || q.Seat!=observation.Seat || q.Frame!=observation.Frame ||
                q.Status!="Match" || !q.Stage.StartsWith("Simulation",StringComparison.Ordinal))continue;
            string kind=q.Stage is "SimulationClock" or "SimulationClockRepeat" ? "Clock":
                (q.Stage is "SimulationProject" or "SimulationProjectRepeat") && q.Key=="Readback" ? "Channel":"Comparison";
            var key=(observation.Clock,observation.SimulationAligned,kind,q.Stage);
            simulationMatchScope[key]=simulationMatchScope.GetValueOrDefault(key)+1;
        }
    }
    object[] ReadbackMatchSummary()=>simulationMatchScope.OrderBy(x=>x.Key.Basis,StringComparer.Ordinal)
        .ThenBy(x=>x.Key.Published).ThenBy(x=>x.Key.Kind,StringComparer.Ordinal).ThenBy(x=>x.Key.Stage,StringComparer.Ordinal)
        .Select(x=>(object)new{x.Key.Basis,x.Key.Published,x.Key.Kind,x.Key.Stage,Matches=x.Value,
            AsOfAndPublished=x.Key.Basis=="AsOf" && x.Key.Published}).ToArray();
}
