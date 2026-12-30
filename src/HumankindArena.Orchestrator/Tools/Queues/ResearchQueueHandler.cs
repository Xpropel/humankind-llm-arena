using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class EditableQueueToolHandler
{
    private static void PlanResearchAdd(QueuePlan plan, string callId, Dictionary<string,string> args, EmpireCompleteHumanView view)
    {
        var names = new List<string>();
        if (args.TryGetValue("techs", out string? data))
        {
            Only(args, "op","techs");
            if (plan.Operation != "add") throw BadInput("Use top with one tech. Only add accepts techs.");
            try
            {
                using var doc = JsonDocument.Parse(data);
                if (doc.RootElement.ValueKind != JsonValueKind.Array) throw BadInput("techs must be an array.");
                foreach (var el in doc.RootElement.EnumerateArray())
                {
                    if (el.ValueKind != JsonValueKind.String) throw BadInput("Every techs entry must be a DefinitionName.");
                    names.Add(Definition(el.GetString(),"techs[]"));
                }
            }
            catch(JsonException) { throw BadInput("techs must be a valid JSON array."); }
            if (names.Count == 0) throw BadInput("The techs array is empty.");
        }
        else
        {
            Only(args,"op","tech");
            names.Add(Definition(args.GetValueOrDefault("tech"),"tech"));
        }

        var queue = view.Technology.Queue.Select(t => t.DefinitionName).ToHashSet(StringComparer.Ordinal);
        // MakeQueuePlan validates every row before ExecutePlan can dispatch.
        // A later engine rejection is reported separately with its own receipt.
        var requested=new HashSet<string>(StringComparer.Ordinal);
        for (int idx=0;idx<names.Count;idx++)
        {
            string name=names[idx];
            QueueInputException Reject(string code,string reason) => new(code,
                $"Research selection {idx+1}/{names.Count} at T{view.Meta.Turn} F{view.Meta.SandboxFrame}. {reason} "+
                "No order sent for this request. Check view_panel(tab=\"research\") for this seat's IDs and queue.");
            if (!requested.Add(name))
                throw Reject("AlreadyQueued",$"{name} occurs twice in this request.");
            if (CheckResearchAddNode(view, queue, name) is var issue && issue.HasValue)
                throw Reject(issue.Value.Code, issue.Value.Reason);
            // OrderEnqueueTechnology accepts Available and LockedByTechnology.
            // Only the game chooses a parent chain for a locked item. An already
            // available item never needs every alternative queued first.
            AddCommand(plan,callId,"enqueue_technology",("technologyName",name),("atTop",plan.Operation=="top"?"true":"false"));
        }
    }

    private static (string Code, string Reason)? CheckResearchAddNode(
        EmpireCompleteHumanView view,
        HashSet<string> queue,
        string name)
    {
        var matches = view.Technology.AllTechnologies.Where(t => t.DefinitionName == name).Take(2).ToArray();
        if (matches.Length != 1)
            return ("UnknownTechnology", matches.Length == 0
                ? $"{name} is absent from this technology tree. IDs may have gaps."+
                  (ResearchChoices.Read(view) is { } menu ? " "+menu.Hint(6) : "")
                : $"{name} does not identify a unique technology.");
        var node = matches[0];
        if (queue.Contains(name) || node.IsInQueue == true)
            return ("AlreadyQueued", $"{name} is already in the research queue. Use move with explicit indices.");
        if (PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion) &&
            node.State is not ("Available" or "LockedByTechnology" or "Completed" or "LockedByEra"))
            return ("TechnologyUnavailable", $"Refresh the technology panel. Unknown state for {name}.");
        if (node.State is "Completed" or "LockedByEra" || node.IsEraLocked)
            return ("TechnologyUnavailable", $"{name} has state {node.State}." +
                (LiveEraReadout.Current(view) ? $" Entry era={node.EraIndex}, IsEraLocked={node.IsEraLocked}. " +
                    LiveEraReadout.Transition(view) : ""));
        return null;
    }

    internal static void ValidateResearchAddStep(EmpireCompleteHumanView current, string techName)
    {
        if (PlayerViewBoundary.SupportsLiveOrders(current.Meta.BridgeVersion) &&
            ((current.UnavailableSections != null && current.UnavailableSections.Count != 0) ||
             !ReadQueue(current, 0, true, out _)))
            throw new QueueInputException("QueueUnverified", "Refresh the current queue. Its row identities or positions are incomplete.");
        var queue = current.Technology.Queue.Select(t => t.DefinitionName).ToHashSet(StringComparer.Ordinal);
        if (CheckResearchAddNode(current, queue, techName) is var issue && issue.HasValue)
            throw new QueueInputException(issue.Value.Code, issue.Value.Reason);
    }

    /// <summary>Check the player's actual queue links, not every path through the technology tree.</summary>
    public static string? ValidateResearchQueueMove(EmpireCompleteHumanView view,int fromIdx,int toIdx)
    {
        // Current UI moves can cross a queue link. The original indices go to
        // the game. Earlier recording diagnostics are never a live veto.
        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19))return null;
        var tech=view.Technology;
        var order=tech.Queue.OrderBy(q=>q.QueueIndex).Select(q=>q.DefinitionName).ToList();
        if(fromIdx<0 || toIdx<0 || fromIdx>=order.Count || toIdx>=order.Count || fromIdx==toIdx)return null;
        var links=tech.QueueConstraints;
        // TechnologyItem_Switch submits the move even across an actual queue
        // dependency. The department moves any required rows in the same order.
        if (tech.QueueSource==ResearchVisibility.Department && tech.QueueObserved==true &&
            tech.QueueViewerEmpireIndex==view.Meta.EmpireIndex && links!=null)return null;
        if(links==null)
        {
            // Pre-constraint recordings can still explain a single, explicitly
            // locked predecessor. Never infer a dependency in a live match.
            if(PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))return null;
            links=tech.AllTechnologies.Where(n=>n.PrerequisiteSatisfied!=true &&
                    n.State is "LockedByTechnology" or "Locked" && n.Prerequisites?.Count==1)
                .Select(n=>new ResearchQueueLink{Parent=n.Prerequisites[0],Child=n.DefinitionName}).ToList();
        }
        string moved=order[fromIdx];
        order.RemoveAt(fromIdx);
        order.Insert(toIdx,moved);
        foreach(var link in links)
        {
            if(link.Parent!=moved && link.Child!=moved)continue;
            int parent=order.IndexOf(link.Parent), child=order.IndexOf(link.Child);
            if(child<0 || parent<=child)continue;
            return $"ERROR [PrerequisiteOrderBlocked]: {link.Parent} is the queued parent of {link.Child}. "+
                $"Moving {moved} to [{toIdx}] would cross that link. Inspect view_panel(tab='research').";
        }
        return null;
    }

    // Describe only positions visible in the two bound reads, generalized across
    // single-link, multi-hop chain, and multi-child dependency pulls triggered by
    // native MoveTechnologyInQueue(from, to).
    internal static string? ObservedResearchMove(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        GameActionCommandDto cmd)=>ResearchMoveReading(before,after,cmd,out _);

    private static string? ResearchMoveReading(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        GameActionCommandDto cmd,out string? result)
    {
        result=null;
        if (!ResearchMoveScope(before,after,cmd) || before.Meta.SandboxFrame>=after.Meta.SandboxFrame)return null;
        var t=before.Technology;
        bool Index(string key,out int i) => int.TryParse(cmd.Parameters.GetValueOrDefault(key),
            System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out i) &&
            i<t.Queue.Count;
        if (!Index("fromIndex",out int from) || !Index("toIndex",out int to) || from==to)return null;
        var startOrder=t.Queue.OrderBy(x=>x.QueueIndex).Select(x=>x.DefinitionName).ToList();
        string moved=startOrder[from];
        var prior=t.Queue.ToDictionary(x=>x.DefinitionName,x=>x.QueueIndex,StringComparer.Ordinal);
        var now=after.Technology.Queue.ToDictionary(x=>x.DefinitionName,x=>x.QueueIndex,StringComparer.Ordinal);
        string label=$"Requested {moved} [{from}] to [{to}]. Observed at F{before.Meta.SandboxFrame} [{from}] and F{after.Meta.SandboxFrame} [{now[moved]}].";
        var triggered=new List<ResearchQueueLink>();
        var predicted=SimulateMoveTechnologyInQueue(startOrder,t.QueueConstraints,from,to,triggered);
        if (triggered.Count==0)return label;
        if (!triggered.All(link=>SupportedQueueConstraint(before,link) && SupportedQueueConstraint(after,link)))
            return label;
        // Only the successful single-order path can display this heading.
        // Accepted and placed at the requested zero-based index are different facts.
        if(now[moved]!=to && ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) &&
            before.Meta.EmpireGuid>0 && after.Meta.EmpireGuid==before.Meta.EmpireGuid &&
            before.Meta.NumberOfMajorEmpires>before.Meta.EmpireIndex &&
            after.Meta.NumberOfMajorEmpires==before.Meta.NumberOfMajorEmpires &&
            QueueObservationClock.Ready(before,cmd) && QueueObservationClock.Ready(after,cmd) &&
            after.Meta.SeatObservationSequence>before.Meta.SeatObservationSequence &&
            after.Meta.CapturedAtUtc>before.Meta.CapturedAtUtc &&
            predicted.SequenceEqual(after.Technology.Queue.OrderBy(x=>x.QueueIndex).Select(x=>x.DefinitionName)))
        {
            string outcome=predicted.SequenceEqual(startOrder)?"Queue order unchanged.":"Queue order changed.";
            result=FormattableString.Invariant($"Research order accepted. {outcome} Requested slot [{to}], actual [{now[moved]}].");
        }
        string linked=string.Join("; ",triggered.Select(pair=>
            $"parent {pair.Parent} [{prior[pair.Parent]}] to [{now[pair.Parent]}] and child {pair.Child} [{prior[pair.Child]}] to [{now[pair.Child]}]"));
        return label+$" Both reads link {linked}. The game can move linked entries together.";
    }

    /// <summary>
    /// Formats concrete uncompleted prerequisites (name, state, queue index, and invested Science/Cost)
    /// for a technology when `research_queue(op="move")` is rejected by the engine.
    /// </summary>
    public static string FormatTechPrerequisiteDiagnostics(EmpireCompleteHumanView view, string techDefName, int targetQueueIndex = -1)
    {
        var all = view.Technology?.AllTechnologies;
        if (all == null || all.Count == 0 || string.IsNullOrWhiteSpace(techDefName))
            return string.Empty;

        var techByDef = all
            .Where(t => !string.IsNullOrWhiteSpace(t.DefinitionName))
            .GroupBy(t => t.DefinitionName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        if (!techByDef.TryGetValue(techDefName, out var node) || node.Prerequisites == null || node.Prerequisites.Count == 0)
            return string.Empty;

        if(node.PrerequisiteSatisfied==true || node.State is "Available" or "Completed" ||
            node.Prerequisites.Any(p=>techByDef.TryGetValue(p,out var known) && known.State=="Completed"))return string.Empty;
        var queueByDef = (view.Technology?.Queue ?? new List<QueuedTechnologyDto>())
            .Where(q => !string.IsNullOrWhiteSpace(q.DefinitionName))
            .GroupBy(q => q.DefinitionName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var unmet = new List<string>();
        foreach (string pr in node.Prerequisites)
        {
            if (string.IsNullOrWhiteSpace(pr)) continue;
            techByDef.TryGetValue(pr, out var pn);
            bool completed = pn != null &&
                             (pn.State.Contains("Completed", StringComparison.OrdinalIgnoreCase) ||
                              pn.State.Contains("Researched", StringComparison.OrdinalIgnoreCase));
            if (completed) continue;

            string label = OfficialEnglishLocalization.FormatDefinitionLabel(pn?.LocalizedName, pr);
            if (queueByDef.TryGetValue(pr, out var qPr))
            {
                string posNote = (targetQueueIndex >= 0 && qPr.QueueIndex < targetQueueIndex)
                    ? $"ALREADY AHEAD at `[{qPr.QueueIndex}]` < target `[{targetQueueIndex}]` — already earlier than the requested position"
                    : $"Queued at `[{qPr.QueueIndex}]`, `{ResearchQueueTiming.Progress(view, qPr)}` Sci — not yet completed";
                unmet.Add($"{label} [{posNote}]");
            }
            else
                unmet.Add($"{label} [`State={pn?.State ?? "Uncompleted"}`, Unqueued]");
        }

        if (unmet.Count == 0)
            return string.Empty;
        string alternatives=unmet.Count>1?" Choose any one path.":"";
        return $"Uncompleted prerequisite(s) of `{techDefName}` (`State={node.State}`): {string.Join("; ", unmet)}.{alternatives}";
    }
}
