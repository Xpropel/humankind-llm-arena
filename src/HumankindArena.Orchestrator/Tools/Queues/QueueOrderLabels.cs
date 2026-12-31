using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class EditableQueueToolHandler
{
    private static string BatchReplayAdvice(bool skipQueued) => skipQueued
        ? "do not replay applied items. Skip IDs already queued."
        : "do not replay applied items; submit only remaining unsubmitted intents";

    // Only the pre-dispatch check can use this notice. NativeResearchPath verified each
    // extra entry before it entered this batch's list. The explicit request stays unsent.
    private static string? QueuedParentNotice(EmpireCompleteHumanView view, GameActionCommandDto cmd,
        List<string> autoPrereqs)
    {
        if (cmd.ActionType != "enqueue_technology" || cmd.Parameters.Count != 2 ||
            cmd.Parameters.GetValueOrDefault("atTop") != "false" ||
            !cmd.Parameters.TryGetValue("technologyName", out var name) || string.IsNullOrWhiteSpace(name) ||
            autoPrereqs.Count(id => id == name) != 1 || view.Technology?.QueueSource != ResearchVisibility.Department ||
            !ResearchObservation(view)) return null;

        var tech = view.Technology;
        if (tech.Queue.Count(row => row.DefinitionName == name) != 1 ||
            !tech.QueueConstraints.Any(link => link.Parent == name && tech.AllTechnologies.Any(child =>
                child.DefinitionName == link.Child && child.State == "LockedByTechnology" &&
                child.PrerequisiteSatisfied != true && child.Prerequisites?.Count(id => id == name) == 1)))
            return null;
        return $"{name} is already in the research queue as a prerequisite.";
    }

    private static string OrderItemLabel(GameActionCommandDto order, EmpireCompleteHumanView view)
    {
        var p = order.Parameters;
        if (p.TryGetValue("technologyName", out string? tech) && !string.IsNullOrEmpty(tech)) return tech;
        if (p.TryGetValue("constructibleName", out string? item) && !string.IsNullOrEmpty(item))
            return int.TryParse(p.GetValueOrDefault("tileIndex"), NumberStyles.None, CultureInfo.InvariantCulture, out int t) &&
                   view.Meta.WorldWidth is > 0 && t / view.Meta.WorldWidth < view.Meta.WorldHeight
                ? $"{item} ({t % view.Meta.WorldWidth},{t / view.Meta.WorldWidth})"
                : item;
        return order.ActionType;
    }
}
