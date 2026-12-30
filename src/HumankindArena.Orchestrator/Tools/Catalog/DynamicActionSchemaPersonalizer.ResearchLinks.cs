using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

internal static partial class DynamicActionSchemaPersonalizer
{
    private const string ResearchEditUsage = "Exact IDs. add(tech|techs),top(tech). move(from,to)/remove(index) 1/reply " +
        "(QueueChanged). No reorder op. Stop on error. ";
    private const string ResearchRisk = "Links may move both or undo a swap. Removal can cascade. Recheck.";
    private const string ResearchSlots = "Parent:child slots now ";

    // Shorten only redundant syntax here. The typed arguments, all parent/child pairs,
    // removal warning and per-reply edit limit are unchanged.
    private const string SwapUsage = "Exact IDs. add/top. 1 move/remove per reply (QueueChanged). No reorder. Stop on error. ";
    private const string SwapPrediction = ". Likely no-op swaps ";
    private static bool HasSwapCue(string line) =>
        line.StartsWith(SwapUsage + ResearchSlots, StringComparison.Ordinal) &&
        line.Contains(SwapPrediction, StringComparison.Ordinal) &&
        line.EndsWith(". " + ResearchRisk, StringComparison.Ordinal);

    private const string ResearchEarlier = ResearchEditUsage +
        "Last read. Check view_panel(tab=research). Swaps may revert. Removal can cascade.";

    // A failed poll can leave a valid older DTO in place, including on the cache hit path.
    // Do not invent current links or change the schema, selection identity or any tool result.
    internal static bool MarkEarlierResearch(ToolSessionContext ctx, ref DynamicToolPaletteSnapshot menu)
    {
        if (!ctx.LastRefreshFailed && !ctx.NeedsFreshViewBeforeNextMutation) return false;
        const string key = "research_queue";
        int i = menu.ActiveToolNames.IndexOf(key);
        if (i < 0 || menu.ActiveToolNames.LastIndexOf(key) != i || menu.ActiveToolNames.Count != menu.OpenAiTools.Count ||
            menu.OpenAiTools[i] is not JsonObject tool || tool["function"] is not JsonObject fn ||
            fn["name"]?.ToString() != key || fn["description"] is not JsonValue line ||
            !line.TryGetValue<string>(out var old) || string.IsNullOrEmpty(old) ||
            (!old.StartsWith(ResearchEditUsage + ResearchSlots, StringComparison.Ordinal) && !HasSwapCue(old)) ||
            !old.EndsWith(". " + ResearchRisk, StringComparison.Ordinal)) return false;

        if (ResearchEarlier.Length > old.Length) return false;
        var copy = tool.DeepClone().AsObject();
        var f = copy["function"]!.AsObject();
        f["description"] = ResearchEarlier;
        if (f["parameters"] is JsonObject args && args["properties"] is JsonObject p)
        {
            const string live = "Live research ops: ";
            const string add = "Use techs for add. Supply an ordered list of research IDs. ";
            if (p["op"] is JsonObject op && op["description"]?.ToString() is string operations &&
                operations.StartsWith(live, StringComparison.Ordinal)) op["description"] = "Offered ops: " + operations[live.Length..];
            if (p["techs"] is JsonObject list && list["description"]?.ToString() is string ids &&
                ids.StartsWith(add, StringComparison.Ordinal)) list["description"] = "Use techs for add in order. At last read: " + ids[add.Length..];
        }
        var picked = new DynamicToolPaletteSnapshot {
            ActiveToolNames = [..menu.ActiveToolNames], OpenAiTools = [..menu.OpenAiTools],
            ExcludedToolsWithReason = new(menu.ExcludedToolsWithReason, menu.ExcludedToolsWithReason.Comparer)
        };
        picked.OpenAiTools[i] = copy;
        menu = picked;
        return true;
    }
    // Hints live only on this menu. Do not infer queued links from alternative
    // prerequisites or persist them in replies, queue identity or order arguments.
    private static void ResearchLinkCue(JsonObject parameters, EmpireCompleteHumanView view, bool replyOnly)
    {
        const string usage = ResearchEditUsage;
        const string caution = ResearchRisk;
        if (parameters.Parent is not JsonObject fn || fn["name"]?.ToString() != "research_queue" ||
            fn["description"] is not JsonValue line || !line.TryGetValue<string>(out var current) ||
            string.IsNullOrEmpty(current)) return;
        var original = TurnToolCatalog.AllSpecs["research_queue"].ShortDescription;
        // A previously personalised clone may be used again with no new read.
        if (current == ResearchEarlier || HasSwapCue(current) ||
            current.StartsWith(usage, StringComparison.Ordinal) && current.EndsWith(caution, StringComparison.Ordinal))
            fn["description"] = original;
        else if (current != original) return;
        if (replyOnly || view.Meta is not { EmpireGuid: > 0, SeatObservationSequence: > 0 } m ||
            m.CapturedAtUtc == default || m.EmpireIndex >= m.NumberOfMajorEmpires ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20) ||
            view.Technology is not { QueueSource: ResearchVisibility.Department, QueueConstraints: { Count: > 0 } links } t ||
            !EditableQueueToolHandler.ResearchObservation(view) || !ResearchVisibility.Scoped(view) ||
            !links.All(link => EditableQueueToolHandler.SupportedQueueConstraint(view, link)) ||
            parameters["properties"]?["op"] is not JsonObject op || op["enum"] is not JsonArray ops ||
            !ops.Any(x => x?.ToString() == "move") || !ops.Any(x => x?.ToString() == "remove")) return;

        // QueueIdentity and Scoped checked unique names, indices, order and child edges.
        // Never truncate a list to fit. Fall back to a general live warning instead.
        const string prefix = ResearchSlots;
        string text = usage + "Queue links can change. " + caution;
        int room = original.Length - usage.Length - prefix.Length - 2 - caution.Length;
        if (links.Count <= (room + 1) / 4) // even a single-digit pair takes three characters and a separator
        {
            var slots = t.Queue.ToDictionary(q => q.DefinitionName, q => q.QueueIndex, StringComparer.Ordinal);
            string pairs = string.Join(",", links.OrderBy(link => slots[link.Child])
                .Select(link => FormattableString.Invariant($"{slots[link.Parent]}:{slots[link.Child]}")));
            if (pairs.Length <= room)
            {
                text = usage + prefix + pairs + ". " + caution;
                // Simulate one edit at a time on this exact department order. A
                // general prerequisite or a nonadjacent link is not a swap.
                var order = t.Queue.Select(q => q.DefinitionName).ToArray();
                bool Unchanged(int from, int to, ResearchQueueLink edge)
                {
                    List<ResearchQueueLink> pulled = [];
                    var predicted = EditableQueueToolHandler.SimulateMoveTechnologyInQueue(order, links, from, to, pulled);
                    return predicted.SequenceEqual(order) && pulled is [var one] && ReferenceEquals(one, edge);
                }
                List<string> swaps = [];
                foreach (var edge in links.OrderBy(link => slots[link.Child]))
                {
                    int parent = slots[edge.Parent], child = slots[edge.Child];
                    if (child != parent + 1) continue;
                    if (!Unchanged(parent, child, edge) || !Unchanged(child, parent, edge)) { swaps.Clear(); break; }
                    swaps.Add(FormattableString.Invariant($"{parent}:{child}"));
                }
                if (swaps.Count > 0)
                {
                    string preview = SwapUsage + prefix + pairs + SwapPrediction + string.Join(",", swaps) + ". " + caution;
                    if (preview.Length <= text.Length && preview.Length >= ResearchEarlier.Length)
                        text = preview;
                }
            }
        }
        if (text.Length <= original.Length) fn["description"] = text;
    }
}
