using HumankindArena.Contracts;
using System.Globalization;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Do not turn a previously missing, unnamed or duplicated row into a new completion.
    private static IEnumerable<TechnologyNodeDto> MovementCompletions(EmpireCompleteHumanView before,
        EmpireCompleteHumanView after,List<string>? ordered)
    {
        if(before.Technology?.AllTechnologies is not {Count:>0} a ||
            after.Technology?.AllTechnologies is not {Count:>0} b)return [];
        static bool Clean(List<TechnologyNodeDto> list)=>
            list.All(t=>t!=null && !string.IsNullOrWhiteSpace(t.DefinitionName)) &&
            list.Select(t=>t.DefinitionName).Distinct(StringComparer.OrdinalIgnoreCase).Count()==list.Count;
        if(!Clean(a) || !Clean(b))return [];
        var open=a.Where(t=>!string.IsNullOrWhiteSpace(t.State) &&
                !string.Equals(t.State,"Completed",StringComparison.OrdinalIgnoreCase))
            .Select(t=>t.DefinitionName).ToHashSet(StringComparer.Ordinal);
        var newRows=b.Where(t=>open.Contains(t.DefinitionName) &&
            string.Equals(t.State,"Completed",StringComparison.OrdinalIgnoreCase));
        return ordered==null?newRows:newRows.OrderBy(t=>ordered.IndexOf(t.DefinitionName));
    }

    // A research stock is not a ledger of invested Science. A single displacement
    // can coincide with several technologies finishing and a new queue head.
    // State the net change for an observed queue, never the cause of the change.
    internal static string? MovementInvestment(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        out List<string>? completedInQueueOrder) =>
        BoundInvestment(before,after,false,out completedInQueueOrder);

    internal static string ContinuingScience(EmpireCompleteHumanView before,EmpireCompleteHumanView after) =>
        BoundInvestment(before,after,true,out _) ?? "";

    private static string? BoundInvestment(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        bool continuation,out List<string>? completedInQueueOrder)
    {
        completedInQueueOrder=null;
        if(!PlayerViewBoundary.SameFrameScope(before,after) || !IdentifiedObservation(before) ||
            !PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion) ||
            before.Meta.BridgeVersion!=after.Meta.BridgeVersion || before.Meta.Turn<1 ||
            before.Meta.SandboxFrame>=after.Meta.SandboxFrame || before.Meta.CapturedAtUtc==default ||
            before.Meta.CapturedAtUtc>=after.Meta.CapturedAtUtc ||
            before.Meta.SeatObservationSequence is not >0 || after.Meta.SeatObservationSequence is not >0 ||
            before.Meta.SeatObservationSequence>=after.Meta.SeatObservationSequence ||
            !Bound(before,out var old) || !Bound(after,out var latest) ||
            old.Count!=latest.Count || old.Keys.Any(k=>!latest.ContainsKey(k)))return null;
        var prior=before.Technology;var now=after.Technology;
        var queue=prior.Queue;
        // No inferred reward, cause, completion, destination or reordering.
        if(continuation){
            var a=before.Meta;var b=after.Meta;
            if(!a.IsAlive || !b.IsAlive || a.WorldSeed!=null || b.WorldSeed!=null || queue.Count==0 || queue.Count!=now.Queue.Count ||
                a.WorldWidth<=0 || a.WorldHeight<=0 || a.EmpireIndex>=a.NumberOfMajorEmpires ||
                a.NumberOfMajorEmpires!=b.NumberOfMajorEmpires || prior.QueueConstraints==null || now.QueueConstraints==null ||
                prior.CompletedCount!=now.CompletedCount || prior.ResearchStockExact!=now.ResearchStockExact ||
                old.Any(p=>(p.Value.State=="Completed")!=(latest[p.Key].State=="Completed")))return null;
            for(int i=0;i<queue.Count;i++){
                var l=queue[i];var r=now.Queue[i];
                if(l.DefinitionName!=r.DefinitionName || l.EraIndex<0 || l.EraIndex!=r.EraIndex ||
                    l.CostExact!=r.CostExact || i!=0 && l.InvestedScienceExact!=r.InvestedScienceExact)return null;
            }
            var first=queue[0];string name=first.DefinitionName;
            if(name.Length>100 || !char.IsAsciiLetter(name[0]) || name.Any(c=>!char.IsAsciiLetterOrDigit(c) && c!='_') ||
                first.InvestedScienceExact is not decimal x || now.Queue[0].InvestedScienceExact is not decimal y ||
                y<=x || first.CostExact is not decimal price)return null;
            return FormattableString.Invariant($"\nOwn research F{a.SandboxFrame} -> F{b.SandboxFrame} | [0] {name} {x:G29}/{price:G29} -> {y:G29}/{price:G29} Science (+{y-x:G29}). Cause unknown.");
        }
        int done=queue.Count-now.Queue.Count;
        if(done<=0 || now.CompletedCount-prior.CompletedCount!=done ||
            !queue.Skip(done).Select(q=>q.DefinitionName).SequenceEqual(now.Queue.Select(q=>q.DefinitionName)))return null;
        var finished=queue.Take(done).Select(x=>x.DefinitionName).ToHashSet(StringComparer.Ordinal);
        if(old.Any(kv=>(kv.Value.State=="Completed" || finished.Contains(kv.Key))!=(latest[kv.Key].State=="Completed")))return null;
        decimal total=0;
        for(int i=0;i<queue.Count;i++){
            var row=queue[i];
            var final=latest[row.DefinitionName];
            if(row.CostExact is not decimal cost || row.InvestedScienceExact is not decimal start ||
                final.CostExact!=cost || final.InvestedScienceExact is not decimal end || final.EraIndex!=row.EraIndex ||
                end<start || end>cost || (i<done && (final.IsInQueue!=false || final.State!="Completed" || end!=cost)) ||
                (i>=done && (end>=cost || i>done && end!=start)))return null;
            total+=end-start;
        }
        if(total<=0)return null;
        completedInQueueOrder=queue.Take(done).Select(x=>x.DefinitionName).ToList();
        static string Pretty(decimal? d)=>d!.Value.ToString("G29",CultureInfo.InvariantCulture);
        return $"Queue investment +{Pretty(total)} Science (prior queue order, Science stock {Pretty(prior.ResearchStockExact)} -> {Pretty(now.ResearchStockExact)})";

        static bool Bound(EmpireCompleteHumanView view,out Dictionary<string,TechnologyNodeDto> map)
        {
            map=new(StringComparer.Ordinal);
            if(view.UnavailableSections is not {Count:0} || view.Technology is not {} t ||
                t.QueueObserved!=true || t.QueueViewerEmpireIndex!=view.Meta.EmpireIndex ||
                t.QueueSource!="Simulation.TechnologyQueue" ||
                t.ResearchStockSource!="Simulation.TechnologyQueue.CurrentResourceStock" ||
                t.ResearchStockExact is not (>=0 and <int.MaxValue) || t.Queue==null || t.Queue.Count>256 ||
                t.AllTechnologies is not {Count:>0 and <=8192})return false;
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var row in t.AllTechnologies){
                if(row==null || string.IsNullOrWhiteSpace(row.DefinitionName) || !names.Add(row.DefinitionName) ||
                    string.IsNullOrWhiteSpace(row.State) || !map.TryAdd(row.DefinitionName,row))return false;
            }
            if(map.Values.Count(r=>r.State=="Completed")!=t.CompletedCount ||
                map.Values.Count(r=>r.IsInQueue==true)!=t.Queue.Count)return false;
            names.Clear();
            for(int i=0;i<t.Queue.Count;i++){
                var row=t.Queue[i];
                if(row==null || row.QueueIndex!=i || string.IsNullOrWhiteSpace(row.DefinitionName) ||
                    !names.Add(row.DefinitionName) || !map.TryGetValue(row.DefinitionName,out var tech) ||
                    tech.State=="Completed" || tech.IsInQueue!=true || tech.EraIndex!=row.EraIndex ||
                    row.CostExact is not (>0 and <int.MaxValue) || row.InvestedScienceExact is not >=0 ||
                    row.InvestedScienceExact>=row.CostExact || tech.CostExact!=row.CostExact ||
                    tech.InvestedScienceExact!=row.InvestedScienceExact)return false;
            }
            return true;
        }
    }
}
