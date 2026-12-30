using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class EditableQueueToolHandler
{
    private static bool BoundResearch(EmpireCompleteHumanView view)
    {
        var t=view.Technology;
        if (t.QueueSource!=ResearchVisibility.Department || t.QueueViewerEmpireIndex!=view.Meta.EmpireIndex ||
            t.QueueObserved!=true || t.QueueConstraints==null)return false;
        if (t.Queue.Count==0)return t.QueueConstraints.Count==0 && !t.AllTechnologies.Any(x=>x.IsInQueue==true);
        return QueueIdentity.For(view,null)!=null && t.Queue.All(row=>
            t.AllTechnologies.Where(x=>x.DefinitionName==row.DefinitionName).Take(2).ToList() is [{IsInQueue:true}]);
    }

    // An operator may record the ordered read and its native constraints, never
    // the opaque selection binding. An AI queue has no department constraint data.
    internal static bool ResearchObservation(EmpireCompleteHumanView view)
    {
        if (view?.Meta is not {IsAlive:true,WorldSeed:null,EmpireIndex:>=0,Turn:>=0,SandboxFrame:>=0} m ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            view.UnavailableSections is not {Count:0} ||
            view.Technology is not {QueueObserved:true,Queue:not null} t || t.QueueViewerEmpireIndex!=m.EmpireIndex ||
            t.Queue.Any(r=>r==null || string.IsNullOrWhiteSpace(r.DefinitionName))) return false;
        if (t.QueueSource==ResearchVisibility.Ai)
            return t.QueueConstraints==null && ReadQueue(view,0,true,out _);
        if (t.AllTechnologies==null || t.AllTechnologies.Any(n=>n==null) || !BoundResearch(view)) return false;
        var names=t.Queue.Select(r=>r.DefinitionName).ToHashSet(StringComparer.Ordinal);
        return !t.AllTechnologies.Any(n=>n.IsInQueue==true && (!names.Contains(n.DefinitionName) || n.State=="Completed"));
    }

    // Check the ticket's original selection even when the returned row is
    // elsewhere. Ignore stock progress when comparing the identities.
    private static bool ResearchMoveScope(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        GameActionCommandDto cmd)
    {
        if (cmd.ActionType!="move_technology" || cmd.Parameters is not {Count:3} p ||
            !PlayerViewBoundary.SameFrameScope(before,after) ||
            before.Meta.BridgeVersion!=after.Meta.BridgeVersion ||
            before.Meta.SandboxFrame>after.Meta.SandboxFrame ||
            !ResearchObservation(before) || !ResearchObservation(after) ||
            before.Technology.QueueSource!=ResearchVisibility.Department ||
            after.Technology.QueueSource!=ResearchVisibility.Department ||
            string.IsNullOrEmpty(p.GetValueOrDefault(QueueIdentity.Field)) ||
            p[QueueIdentity.Field]!=QueueIdentity.For(before,null) ||
            !Links(before).SequenceEqual(Links(after))) return false;
        var rows=before.Technology.Queue;
        var ids=rows.Select(x=>x.DefinitionName).ToHashSet(StringComparer.Ordinal);
        return ids.SetEquals(after.Technology.Queue.Select(x=>x.DefinitionName));
    }

    // A matching shape on the ticket's original frame only allows a further
    // read. MatchesQueueEdit still requires a newer frame for every success.
    private static bool ProvisionalResearch(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        List<Slot> start,List<Slot> finish,GameActionCommandDto cmd)
    {
        var p=cmd.Parameters;
        if (cmd.ActionType=="enqueue_technology")
            return !p.ContainsKey("clearQueue") && !p.ContainsKey("tileIndex") &&
                p.TryGetValue("technologyName",out var name) && bool.TryParse(p.GetValueOrDefault("atTop"),out bool top) &&
                ResearchAdded(before,after,start,finish,name,top);
        if (!BoundResearch(before) || !BoundResearch(after) ||
            p.GetValueOrDefault(QueueIdentity.Field)!=QueueIdentity.For(before,null))return false;
        bool Index(string key,out int i)=>int.TryParse(p.GetValueOrDefault(key),out i) && i>=0 && i<start.Count;
        return cmd.ActionType switch
        {
            "remove_technology_at"=>Index("queueIndex",out int remove) && ResearchRemoved(before,after,start,finish,remove),
            "move_technology"=>Index("fromIndex",out int from) && Index("toIndex",out int to) &&
                ResearchMoved(before,after,start,finish,from,to),
            _=>false
        };
    }

    private static bool ResearchAdded(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        List<Slot> start,List<Slot> finish,string name,bool top)
    {
        // A single new row is also the expected shape when the parent was
        // already queued. In this case the native link is still mandatory.
        if (before.Technology.AllTechnologies.Any(n=>n.DefinitionName==name && n.State=="LockedByTechnology"))
            return NativeResearchPath(before,after,start,finish,name,top);
        if (before.Technology.QueueSource==ResearchVisibility.Department &&
            (!BoundResearch(before) || !BoundResearch(after) || !Links(before).SequenceEqual(Links(after))))return false;
        return AddedRow(start,finish,name,null,top);
    }

    private static IEnumerable<(string Parent,string Child)> Links(EmpireCompleteHumanView v) =>
        v.Technology.QueueConstraints.Select(x=>(x.Parent,x.Child));

    // RemoveTechnologyAndChildrenFromQueueAt follows *queued links*, never
    // every technology that names the removed definition as an alternative.
    private static bool ResearchRemoved(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        List<Slot> start,List<Slot> finish,int index)
    {
        if (index<0 || index>=start.Count)return false;
        if (before.Technology.QueueSource!=ResearchVisibility.Department)
            return start.Where((x,i)=>i!=index).SequenceEqual(finish);
        if (!BoundResearch(before) || !BoundResearch(after))return false;
        var gone=new HashSet<string>(StringComparer.Ordinal){start[index].Definition};
        var children=Links(before).ToLookup(x=>x.Parent,x=>x.Child,StringComparer.Ordinal);
        foreach (var item in start)
            if (gone.Contains(item.Definition))gone.UnionWith(children[item.Definition]);
        return start.Where(x=>!gone.Contains(x.Definition)).SequenceEqual(finish) &&
            Links(before).Where(x=>!gone.Contains(x.Parent) && !gone.Contains(x.Child)).SequenceEqual(Links(after)) &&
            gone.All(id=>after.Technology.AllTechnologies.Where(n=>n.DefinitionName==id).Take(2).ToList() is
                [{IsInQueue:false,State:"Available" or "LockedByTechnology" or "LockedByEra"}]);
    }

    // Pure deterministic mirror of native DepartmentOfScience.MoveTechnologyInQueue(fromIndex, toIndex)
    // over the observed queue order and observed QueuedTechnologyConstraints.
    internal static List<string> SimulateMoveTechnologyInQueue(
        IReadOnlyList<string> queue,
        IReadOnlyList<ResearchQueueLink>? constraints,
        int fromIndex,
        int toIndex,
        List<ResearchQueueLink>? triggeredLinks = null)
    {
        var order = new List<string>(queue);
        if (fromIndex < 0 || fromIndex >= order.Count || toIndex < 0 || toIndex >= order.Count || fromIndex == toIndex)
            return order;
        var links = constraints ?? Array.Empty<ResearchQueueLink>();
        int budget = Math.Max(64, order.Count * Math.Max(1, links.Count + 1) * 4);
        MoveTechnologyRecursive(order, links, fromIndex, toIndex, triggeredLinks, ref budget);
        return order;
    }

    private static void MoveTechnologyRecursive(
        List<string> queue,
        IReadOnlyList<ResearchQueueLink> constraints,
        int fromIndex,
        int toIndex,
        List<ResearchQueueLink>? triggeredLinks,
        ref int budget)
    {
        if (fromIndex == toIndex || fromIndex < 0 || fromIndex >= queue.Count || budget-- <= 0)
            return;
        string moved = queue[fromIndex];
        queue.RemoveAt(fromIndex);
        if (toIndex >= queue.Count) queue.Add(moved);
        else queue.Insert(toIndex, moved);
        for (int i = constraints.Count - 1; i >= 0; i--)
        {
            var c = constraints[i];
            if (c == null) continue;
            if (string.Equals(c.Parent, moved, StringComparison.Ordinal))
            {
                int childIdx = queue.IndexOf(c.Child);
                if (childIdx >= 0 && toIndex > childIdx)
                {
                    RecordTriggeredLink(triggeredLinks, c);
                    MoveTechnologyRecursive(queue, constraints, childIdx, toIndex, triggeredLinks, ref budget);
                    toIndex--;
                }
            }
            else if (string.Equals(c.Child, moved, StringComparison.Ordinal))
            {
                int parentIdx = queue.IndexOf(c.Parent);
                if (parentIdx >= 0 && toIndex < parentIdx)
                {
                    RecordTriggeredLink(triggeredLinks, c);
                    MoveTechnologyRecursive(queue, constraints, parentIdx, toIndex, triggeredLinks, ref budget);
                    toIndex++;
                }
            }
        }
    }

    private static void RecordTriggeredLink(List<ResearchQueueLink>? triggeredLinks, ResearchQueueLink link)
    {
        if (triggeredLinks == null) return;
        if (!triggeredLinks.Any(x => string.Equals(x.Parent, link.Parent, StringComparison.Ordinal) &&
                                     string.Equals(x.Child, link.Child, StringComparison.Ordinal)))
            triggeredLinks.Add(link);
    }

    internal static bool SupportedQueueConstraint(EmpireCompleteHumanView view, ResearchQueueLink link)
    {
        if (view?.Technology?.AllTechnologies == null || link == null ||
            string.IsNullOrWhiteSpace(link.Parent) || string.IsNullOrWhiteSpace(link.Child))
            return false;
        var matches = view.Technology.AllTechnologies.Where(n => n != null && n.DefinitionName == link.Child).Take(2).ToArray();
        if (matches.Length != 1) return false;
        var child = matches[0];
        return child.State == "LockedByTechnology" && child.PrerequisiteSatisfied == false &&
            child.Prerequisites?.Count(p => p == link.Parent) == 1;
    }

    private static bool IsVerifiedResearchMoveNoOp(
        EmpireCompleteHumanView before,
        EmpireCompleteHumanView after,
        List<Slot> start,
        List<Slot> finish,
        GameActionCommandDto cmd,
        out string explanation)
    {
        explanation = string.Empty;
        if (!ResearchMoveScope(before, after, cmd) || before.Meta.SandboxFrame >= after.Meta.SandboxFrame)
            return false;
        var p = cmd.Parameters;
        bool Index(string key, out int i) => int.TryParse(p.GetValueOrDefault(key),
            System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out i) &&
            i >= 0 && i < start.Count;
        if (!Index("fromIndex", out int from) || !Index("toIndex", out int to) || from == to)
            return false;
        var startNames = start.Select(x => x.Definition).ToList();
        var finishNames = finish.Select(x => x.Definition).ToList();
        if (!startNames.SequenceEqual(finishNames))
            return false;
        var triggered = new List<ResearchQueueLink>();
        var predicted = SimulateMoveTechnologyInQueue(startNames, before.Technology.QueueConstraints, from, to, triggered);
        if (!predicted.SequenceEqual(startNames) || triggered.Count == 0)
            return false;
        if (!triggered.All(link => SupportedQueueConstraint(before, link) && SupportedQueueConstraint(after, link)))
            return false;
        explanation = triggered.Count == 1
            ? $"OK (no-op: dependency constraint kept {triggered[0].Parent} ahead of {triggered[0].Child})."
            : $"OK (no-op: dependency constraints kept {string.Join("; ", triggered.Select(l => $"{l.Parent} ahead of {l.Child}"))}).";
        return true;
    }

    // Exact mirror of native MoveTechnologyInQueue(from, to) over the observed queue and constraints.
    private static bool ResearchMoved(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        List<Slot> start,List<Slot> finish,int from,int to)
    {
        if (!BoundResearch(before) || !BoundResearch(after) || start.Count!=finish.Count ||
            !Links(before).SequenceEqual(Links(after)))return false;
        var startNames=start.Select(x=>x.Definition).ToList();
        var finishNames=finish.Select(x=>x.Definition).ToList();
        var predicted=SimulateMoveTechnologyInQueue(startNames,before.Technology.QueueConstraints,from,to);
        return finishNames.SequenceEqual(predicted);
    }
}
