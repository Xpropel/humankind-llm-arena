using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    internal const int LegacyResearchCompactAvailLimit = 8;
    internal const int LegacyResearchSelectableLockedLimit = 12;
    internal const int LegacyUpcomingLockedTechLimit = 24;
    internal const int LegacySharedCooldownSampleLimit = 8;

    public static string FormatResearchCompactSummaryForPolicy(EmpireCompleteHumanView view, PromptBudgetPolicy? policy) =>
        FormatResearchCompactSummaryWithLimit(
            view,
            policy?.IsHighCapacity == true ? int.MaxValue : LegacyResearchCompactAvailLimit);

    internal static string FormatResearchCompactSummaryWithLimit(EmpireCompleteHumanView view, int maxShown)
    {
        if (maxShown == LegacyResearchCompactAvailLimit)
            return FormatResearchCompactSummary(view);

        var avail = view.Technology.AllTechnologies
            .Where(t => string.Equals(t.State, "Available", StringComparison.OrdinalIgnoreCase) && ResearchQueueTiming.Listed(view, t) == false)
            .OrderBy(t => t.EraIndex).ThenBy(t => ResearchQueueTiming.Cost(t))
            .ToList();
        if (avail.Count == 0 && view.Technology.AllTechnologies.Any(t => t.State == "Available" && ResearchQueueTiming.Listed(view, t) == null))
            return "- Available technologies have unverified queue membership. Inspect the research panel.";
        if (avail.Count == 0 && IsAllTechnologiesResearched(view, out int allDoneCompleted, out int allDoneTotal))
            return ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20)
                ? $"- **Technology Research**: All technologies researched ({allDoneCompleted}/{allDoneTotal} listed)."
                : $"- **Technology Research**: All technologies researched ({allDoneCompleted}/{allDoneTotal} — end of technology tree; Science has no further tech sink).";
        if (avail.Count == 0 && ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20))
            return "- No unqueued, available technologies were confirmed. Native tree completion=" +
                (NativeTreeCompletion(view)?.ToString() ?? "unknown") + ".";
        if (avail.Count == 0)
            return "- **Other Available Unqueued Technologies**: `0` (all currently unlocked technologies are already queued or completed; call `view_panel(tab=\"research\")` to inspect future branches).";

        bool unbounded = maxShown == int.MaxValue;
        int limit = maxShown < 0 ? 0 : maxShown;
        IEnumerable<TechnologyNodeDto> chosen = unbounded ? avail : avail.Take(limit);
        string items = string.Join(", ", chosen.Select(t =>
        {
            var cost = ResearchQueueTiming.Cost(t);
            string turns = ResearchQueueTiming.NodeEta(view, t) ?? ResearchQueueTiming.Preview(view, cost, ResearchQueueTiming.Invested(t));
            string title = OfficialEnglishLocalization.ResolveOfficialTitle(t.DefinitionName, t.LocalizedName) ?? t.DefinitionName;
            return $"{title}(`{t.DefinitionName}`, `{ResearchQueueTiming.Value(cost)}` Sci, `{turns}`)";
        }));
        string tail = !unbounded && avail.Count > limit ? $", +{avail.Count - limit} more" : string.Empty;
        return $"- **Other Available Unqueued Technologies (`{avail.Count}` — call `view_panel(tab=\"research\")` for full tree & unlocks)**: {items}{tail}";
    }

    public static string FormatResearchSelectableMenuForPolicy(EmpireCompleteHumanView view, PromptBudgetPolicy? policy) =>
        FormatResearchSelectableMenuWithLimit(
            view,
            policy?.IsHighCapacity == true ? int.MaxValue : LegacyResearchSelectableLockedLimit);

    internal static string FormatResearchSelectableMenuWithLimit(EmpireCompleteHumanView view, int maxLockedShown)
    {
        if (maxLockedShown == LegacyResearchSelectableLockedLimit)
            return FormatResearchSelectableMenu(view);

        var allTechs = view.Technology.AllTechnologies.Where(t => t != null && !string.IsNullOrWhiteSpace(t.DefinitionName)).ToList();
        var avail = allTechs
            .Where(t => string.Equals(t.State, "Available", StringComparison.OrdinalIgnoreCase) && ResearchQueueTiming.Listed(view, t) != true)
            .OrderBy(t => t.EraIndex).ThenBy(t => ResearchQueueTiming.Cost(t))
            .ToList();
        if (avail.Count > 0 || allTechs.Count == 0)
            return FormatResearchSelectableMenu(view);

        var sb = new StringBuilder(2048);
        string availCountTag = view.Technology.AvailableCount.HasValue ? $", EngineAvailable=`{view.Technology.AvailableCount.Value}`" : string.Empty;
        sb.AppendLine($"#### Available Technologies (`{CityReadings.SignedRate(ResearchQueueTiming.Rate(view))}` Sci/turn, Stock=`{ResearchQueueTiming.Stock(view.Technology)}`{availCountTag}{ResearchQueueTiming.Source(view.Technology)})");
        var lookup = allTechs.GroupBy(n => n.DefinitionName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        int completedCount = allTechs.Count(IsTechNodeCompleted);
        var queuedAvail = allTechs.Where(t => string.Equals(t.State, "Available", StringComparison.OrdinalIgnoreCase) && ResearchQueueTiming.Listed(view, t) == true).ToList();
        var locked = allTechs.Where(t => !IsTechNodeCompleted(t) && !string.Equals(t.State, "Available", StringComparison.OrdinalIgnoreCase))
            .OrderBy(t => t.EraIndex).ThenBy(t => t.DefinitionName, StringComparer.OrdinalIgnoreCase).ToList();
        if (queuedAvail.Count == 0 && locked.Count == 0 && completedCount > 0)
            return FormatResearchSelectableMenu(view);

        if (queuedAvail.Count > 0)
            sb.AppendLine($"- All {queuedAvail.Count} currently available technology(ies) are in the active Research Queue.");
        if (locked.Count > 0)
        {
            bool unbounded = maxLockedShown == int.MaxValue;
            int limit = maxLockedShown < 0 ? 0 : maxLockedShown;
            IEnumerable<TechnologyNodeDto> chosen = unbounded ? locked : locked.Take(limit);
            string lockedList = string.Join("; ", chosen.Select(t => FormatLockedTechDiagnostic(t, lookup)));
            string tail = !unbounded && locked.Count > limit ? $"; +{locked.Count - limit} more" : string.Empty;
            sb.AppendLine($"- Locked technologies remaining ({locked.Count}): {lockedList}{tail}");
        }
        return sb.ToString().TrimEnd();
    }

    internal static List<TechnologyNodeDto> SelectUpcomingLockedTechnologiesForPolicy(
        List<TechnologyNodeDto> allLocked,
        int currentEraIndex,
        PromptBudgetPolicy? policy)
    {
        if (allLocked == null || allLocked.Count == 0)
            return new List<TechnologyNodeDto>();
        var currentAndNext = allLocked.Where(t => t != null && t.EraIndex <= currentEraIndex + 1).ToList();
        var pool = currentAndNext.Count > 0 ? currentAndNext : allLocked.Where(t => t != null).ToList();
        return policy?.IsHighCapacity == true ? pool : pool.Take(LegacyUpcomingLockedTechLimit).ToList();
    }

    public static string FormatCulturesAffinitySummaryForPolicy(EmpireCompleteHumanView view, PromptBudgetPolicy? policy) =>
        FormatCulturesAffinitySummaryWithLimit(
            view,
            policy?.IsHighCapacity == true ? int.MaxValue : LegacySharedCooldownSampleLimit);

    internal static string FormatCulturesAffinitySummaryWithLimit(EmpireCompleteHumanView view, int maxSampleIds)
    {
        if (!AffinityChoices.Scoped(view) ||
            view.EraAndCulture.AffinityTargets is not { Targets: { Count: > 1 } targets } set)
            return FormatIndividualAffinityTargets(view);
        var first = targets[0];
        // A common timer does not make the selected cities' native tooltip values interchangeable.
        if (first.CooldownTurns is not > 0 || first.FailureFlags != "ActionNotReady" ||
            targets.Any(q => q.ToggledOn == true || q.Annexing == true || q.CooldownTurns != first.CooldownTurns ||
                q.FailureFlags != first.FailureFlags || q.InfluenceCost != first.InfluenceCost ||
                q.MoneyCost != first.MoneyCost || q.PopulationCost != first.PopulationCost))
            return FormatIndividualAffinityTargets(view);

        bool individual = set.Ability is AffinityChoices.Builder or AffinityChoices.Scientist or
            AffinityChoices.Militarist or AffinityChoices.Expansionist || targets.Any(q => q.PopulationGain.HasValue);
        int limit = Math.Max(0, maxSampleIds);
        string selected = string.Join(individual ? " · " : ", ", targets.Take(limit)
            .Select(q => individual ? AffinityChoicePanel.Describe(view, q) : q.TargetId.ToString()));
        if (targets.Count > limit) selected += $", +{targets.Count - limit} more";
        string cost = individual ? string.Empty
            : first.InfluenceCost is decimal inf ? $", cost={inf:G29} Inf"
            : first.MoneyCost is decimal money ? $", cost={money:G29} Money"
            : first.PopulationCost is decimal pop ? $", cost={pop:G29} Pop" : string.Empty;
        long end = (long)view.Meta.Turn + first.CooldownTurns.Value;
        string timer = ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20)
            ? $"cooldown ends at `T{end}` if unchanged" : $"next ready Turn `T{end}`";
        return $"{set.Ability} | ready 0/{targets.Count} | Cooldown active (`{first.FailureFlags}`) | " +
            $"RemainingCooldownTurns=`{first.CooldownTurns}t` ({timer}{cost}) across all {targets.Count} " +
            $"`{AffinityChoices.Param(set.Ability)}` targets [{selected}]";
    }

    private static string RenderResearchPanelForHighCap(EmpireCompleteHumanView view, string? targetId)
    {
        string selection = targetId?.Trim() ?? "";
        if (selection.Equals("completed", StringComparison.OrdinalIgnoreCase))
            return RenderCompletedTechnologiesPanel(view);
        bool expandCompleted = selection.Equals("all", StringComparison.OrdinalIgnoreCase);
        if (selection.Length > 0 && !expandCompleted && !selection.Equals("overview", StringComparison.OrdinalIgnoreCase))
            return ResearchSelection(view, selection, reportPages: null, explicitPageSize: null, highCapacity: true);

        string panel = RenderResearchPanel(view, targetId);
        string legacyMenu = FormatResearchSelectableMenu(view);
        string fullMenu = FormatResearchSelectableMenuForPolicy(view, PromptBudgetPolicy.HighCapacity1M70);
        if (!string.Equals(legacyMenu, fullMenu, StringComparison.Ordinal) &&
            panel.IndexOf(legacyMenu, StringComparison.Ordinal) is int menuIdx && menuIdx >= 0)
            panel = panel[..menuIdx] + fullMenu + panel[(menuIdx + legacyMenu.Length)..];

        const string legacyHdr = "### Upcoming Locked Technologies (Current & Next Era, up to 24; use era:N for all)";
        if (!LiveEraReadout.Current(view) && panel.IndexOf(legacyHdr, StringComparison.Ordinal) is int upStart && upStart >= 0)
        {
            var allLocked = view.Technology.AllTechnologies
                .Where(t => t != null && !string.Equals(t.State, "Available", StringComparison.OrdinalIgnoreCase) && !IsTechNodeCompleted(t))
                .OrderBy(t => t.EraIndex).ThenBy(t => ResearchQueueTiming.Cost(t)).ToList();
            var upcoming = SelectUpcomingLockedTechnologiesForPolicy(
                allLocked, view.EraAndCulture.CurrentEraIndex, PromptBudgetPolicy.HighCapacity1M70);
            int upEnd = panel.IndexOf("### Completed Technologies", upStart, StringComparison.Ordinal);
            if (upEnd < 0) upEnd = panel.IndexOf("- *Native Previews*:", upStart, StringComparison.Ordinal);
            if (upcoming.Count > LegacyUpcomingLockedTechLimit && upEnd > upStart)
            {
                var sb = new StringBuilder(upcoming.Count * 160);
                sb.AppendLine($"### Upcoming Locked Technologies (Current & Next Era, all {upcoming.Count}; use era:N for all)");
                foreach (var t in upcoming)
                {
                    var upcomingCost = ResearchQueueTiming.Cost(t);
                    string turnsPart = ResearchQueueTiming.NodeEta(view, t) ?? ResearchQueueTiming.Preview(view, upcomingCost, ResearchQueueTiming.Invested(t));
                    string prereqs = string.Join(" OR ", t.Prerequisites.Select(p => OfficialEnglishLocalization.FormatDefinitionLabel(null, p)));
                    var missing = TurnPromptAssembler.ResolveUnsatisfiedPrerequisites(t, null);
                    string missingPart = missing.Count > 0 ? $" | Missing: [{string.Join(" OR ", missing)}]" : string.Empty;
                    string unlocks = FormatTechUnlocksWithSpecialActions(t);
                    sb.AppendLine($"- {OfficialEnglishLocalization.FormatDefinitionLabel(t.LocalizedName, t.DefinitionName)} (Era {t.EraIndex}, {t.State}, Cost=`{ResearchQueueTiming.Value(upcomingCost)}`, {turnsPart}) | Requires: [{prereqs}]{missingPart} | Unlocks: [{unlocks}]");
                }
                if (allLocked.Count > upcoming.Count)
                    sb.AppendLine($"- +{allLocked.Count - upcoming.Count} additional locked technology(ies) in later eras (use era:N to inspect).");
                if (panel.AsSpan(upEnd).StartsWith("### ", StringComparison.Ordinal))
                    sb.AppendLine();
                panel = panel[..upStart] + sb.ToString() + panel[upEnd..];
            }
        }
        return panel;
    }

    private static string RenderCulturesPanelForHighCap(EmpireCompleteHumanView view, string? targetId)
    {
        string panel = RenderCulturesPanel(view, targetId);
        string legacy = FormatCulturesAffinitySummary(view);
        if (legacy.Length == 0) return panel;
        string full = FormatCulturesAffinitySummaryForPolicy(view, PromptBudgetPolicy.HighCapacity1M70);
        if (string.Equals(legacy, full, StringComparison.Ordinal)) return panel;
        int idx = panel.IndexOf(legacy, StringComparison.Ordinal);
        return idx >= 0 ? panel[..idx] + full + panel[(idx + legacy.Length)..] : panel;
    }
}
