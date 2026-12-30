using HumankindArena.CliHost;
using System.Globalization;
using System.Text;
using HumankindArena.Contracts;
using static HumankindArena.Orchestrator.Tools.DefinitionInspectFormatter;

namespace HumankindArena.Orchestrator.Tools;

/// <summary>
/// Evaluate a single visible menu row on demand. Never enqueue mapper work in the frame extractor
/// or write into a view shared with parallel read tools. All other rows retain their original state.
/// </summary>
internal static partial class LiveEffectPanel
{
    private sealed record Selection(DefinitionInspectionRequestDto Request, object Row);

    internal static async Task<ToolProcessOutcome> ReadAsync(
        EmpireCompleteHumanView view, int viewer, string? tab, string selector, string? page,
        Func<int, DefinitionInspectionRequestDto, CancellationToken, Task<DefinitionInspectionDto?>>? inspect,
        CancellationToken ct)
    {
        string key = (tab ?? "").Trim().ToLowerInvariant();
        ToolProcessOutcome Reject(string code, string reason) =>
            new(false, $"ERROR [{code}]: {reason}", new(), view, code, key);
        if (view.Meta == null || viewer < 0 || viewer != view.Meta.EmpireIndex ||
            view.Meta.Turn < 0 || string.IsNullOrWhiteSpace(view.Meta.GameId) || inspect == null)
            return Reject("DefinitionInspectUnavailable", "A current player view and bridge are required.");

        if (key=="cultures" && page!=null && (!int.TryParse(page.Trim(),NumberStyles.None,
            CultureInfo.InvariantCulture,out int pageNumber) || pageNumber<=0))
            return Reject("InvalidPage","Use a positive integer page starting at 1.");
        var target = Resolve(view, key, selector);
        if (target==null && key=="cultures")
            return Reject("EffectTargetUnavailable","Copy a visible culture, legacy trait, emblematic quarter or unit ID from your cultures panel. For a shared item use effects:<FactionName>:<memberId> with both IDs from the same card.");
        if (target == null)
            return Reject("EffectTargetUnavailable", "Use effects:<choiceName> for civics, effects:<definitionName> for cultures, religion or wonders, or effects:<cityId>:<definitionName> for cities. Copy the ID from your panel.");
        ct.ThrowIfCancellationRequested();
        var query = target.Request;
        var dto = await inspect(viewer, query, ct);
        ct.ThrowIfCancellationRequested();
        if (dto == null || !DefinitionInspectionSession.MatchesRequest(query, dto, view) ||
            (dto.Succeeded && dto.SandboxFrame < 0))
            return Reject("DefinitionInspectUnavailable", "No matching engine result for this selection. Refresh the panel.");
        if (target.Row is CultureCard scope &&
            (Resolve(view,key,selector) is not { Row: CultureCard current } || current!=scope ||
             dto.DefinitionName!=scope.Name || dto.DefinitionType!=scope.NativeType ||
             !string.IsNullOrEmpty(dto.ResolvedFromParticipationName)))
            return Reject("EffectTargetUnavailable","The culture selection changed. Refresh your culture panel.");
        if (!dto.Succeeded)
        {
            var failure = FormatFailure(dto, view);
            return new(false, failure.Text, new(), view, failure.ErrorCode, key);
        }

        string card = Render(target, dto, view);
        if (!PanelPages.ReadSelection(card, page, out string text, key == "cities")) return new(false, text, new(), view, "InvalidPage", key);
        return new(true, text, new(), view, TargetKey: key);
    }

    private static bool Same(string? x, string? y) => string.Equals(x, y, StringComparison.OrdinalIgnoreCase);

    private static T? Unique<T>(IEnumerable<T> matches) where T : class
    {
        var candidates = matches.Take(2).ToArray();
        return candidates.Length == 1 ? candidates[0] : null;
    }

    private static Selection? Resolve(EmpireCompleteHumanView view, string tab, string selector)
    {
        string[] parts = selector.Trim().Split(':', StringSplitOptions.TrimEntries);
        if (tab=="cultures")
            return Same(parts[0],"effects")?Culture(view,parts):null;
        if (parts.Length != (tab == "cities" ? 3 : 2) || !Same(parts[0], "effects") || parts[^1].Length == 0)
            return null;
        string id = parts[^1];
        switch (tab)
        {
            case "civics":
                var selected = Unique(from civic in view.CultureAndCivics.Civics
                                      from option in civic.Choices
                                      where Same(option.Name, id)
                                      select new { civic.DefinitionName, Choice = option });
                if (selected != null && !string.IsNullOrWhiteSpace(selected.DefinitionName))
                    return new(new() { DefinitionType = "civic", DefinitionName = selected.DefinitionName,
                        ChoiceName = selected.Choice.Name }, selected.Choice);
                break;
            case "religion":
                var tenet = Unique(view.Religion.Tenets.Where(t => t.TierIndex >= 0 && Same(t.DefinitionName, id)));
                if (tenet != null) return new(new() { DefinitionType = "tenet", DefinitionName = tenet.DefinitionName }, tenet);
                break;
            case "wonders":
                var wonder = Unique(view.WondersAndProjects.ArtificialWonders.Where(w => Same(w.DefinitionName, id)));
                if (wonder != null) return new(new() { DefinitionType = "constructible", DefinitionName = wonder.DefinitionName }, wonder);
                break;
            case "cities":
                if (!ulong.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out ulong guid) || guid == 0)
                    return null;
                var city = Unique(view.Settlements.Where(s => s.SettlementGuid == guid));
                if (city == null) return null;
                var item = Unique(city.AvailableConstructions.Where(c => Same(c.DefinitionName, id)));
                if (item == null) return null;
                if (Same(item.Category, "Unit"))
                    return new(new() { DefinitionType = "unit", DefinitionName = item.DefinitionName }, item);
                string name = item.DefinitionName;
                if (item.IsSharedParticipation == true ||
                    (item.IsSharedParticipation == null && Same(item.Category, "EmpireWideConstructionParticipation")))
                {
                    // A public wonder card may also describe a foreign or finished project.
                    // Only the active project on this player's own ledger links a city row.
                    var project = Unique(view.WondersAndProjects.EmpireWideConstructions.Where(p =>
                        p.EmpireIndex == view.Meta.EmpireIndex && p.IsAllocated &&
                        p.Status is "InConstruction" or "Freezed" && p.ParticipationDefinitionName == name));
                    if (string.IsNullOrWhiteSpace(project?.DefinitionName)) return null;
                    name = project.DefinitionName;
                }
                return new(new() { DefinitionType = "constructible", DefinitionName = name,
                    ContextCityId = guid.ToString(CultureInfo.InvariantCulture) }, item);
        }
        return null;
    }

    private static string Render(Selection selected, DefinitionInspectionDto dto, EmpireCompleteHumanView view)
    {
        // Faction cards include unit statistics alongside grouped traits and district effects.
        if (selected.Row is CultureCard card)
            return $"## Culture effects | {dto.DefinitionName} | E{dto.ViewerEmpireIndex} T{dto.Turn}\n{card.Help()}\n" +
                FormatResult(dto, view, includeDiagnostics: false);
        var effects = new List<string>();
        var modifiers = new List<string>();
        var notes = new List<string>();
        foreach (var group in dto.Groups ?? new())
        {
            if (group == null) continue;
            string scope = CleanMarkup(group.Context);
            string label = CleanMarkup(group.Label);
            string condition = CleanMarkup(group.ConditionHeader);
            if (condition.Length == 0 && group.ConditionIndex != -1)
                condition = $"unresolved condition (index={group.ConditionIndex?.ToString() ?? "unknown"})";
            string prefix = (scope.Length > 0 ? $"[{scope}] " : "") + (label.Length > 0 ? $"{label} | " : "") +
                (condition.Length > 0 ? $"Condition: {condition} | " : "");
            foreach (string line in CleanLines(group.EffectLines).Concat(SimpleLines(group)))
                effects.Add(prefix + line);
            foreach (string line in CleanLines(group.CostModifierLines)) modifiers.Add(prefix + line);
            foreach (string line in CleanLines(group.Requirements)) notes.Add(prefix + "Requires: " + line);
            foreach (string line in CleanLines(group.Notes)) notes.Add(prefix + line);
        }

        var text = new StringBuilder($"## Engine effects | {dto.DefinitionName} | E{dto.ViewerEmpireIndex} T{dto.Turn}\n");
        switch (selected.Row)
        {
            case CivicChoiceDto choice:
                var option = choice.WithInspectedEffects(effects, modifiers);
                text.AppendLine($"Choice {option.ChoiceIndex}: {option.Name} {CleanMarkup(HumankindArena.CliHost.LiveSocietyReadout.Shift(option,HumankindArena.CliHost.LiveSocietyReadout.Current(view)))}");
                Append(option.EffectLines, option.CostModifierLines);
                break;
            case ArtificialWonderDto wonder:
                var project = wonder.WithInspectedEffects(effects);
                text.AppendLine($"Wonder | {CleanMarkup(project.Status)}");
                Append(project.EffectLines, modifiers);
                if (!string.IsNullOrWhiteSpace(project.SpecialEffectsText))
                    text.AppendLine("- "+CleanMarkup(project.SpecialEffectsText));
                if (!string.IsNullOrWhiteSpace(project.PlacementRequirements))
                    text.AppendLine("- Placement · "+CleanMarkup(project.PlacementRequirements));
                break;
            case TenetDto tenet:
                var belief = tenet.WithInspectedEffects(effects);
                text.AppendLine($"Tenet | Tier {belief.TierIndex}");
                Append(belief.EffectLines, modifiers);
                break;
            case AvailableConstructionDto construction:
                var item = construction.WithInspectedEffects(effects);
                if (dto.DefinitionType == "unit") text.AppendLine("Unit definition | Excludes army-specific modifiers.");
                else if (DefinitionInspectionSession.CeremonyMenu(dto,view) is string ceremony) text.AppendLine(ceremony);
                else text.AppendLine($"City {dto.ContextCityId} | {CleanMarkup(item.Category)} | Use map_city for tile placement.");
                if (!Same(dto.DefinitionName, item.DefinitionName))
                    text.AppendLine($"Parent project effects for {item.DefinitionName}");
                Append(item.EffectLines, modifiers);
                if (!string.IsNullOrWhiteSpace(item.PlacementRequirements))
                    text.AppendLine("- Placement · "+CleanMarkup(item.PlacementRequirements));
                break;
        }
        foreach (string requirement in CleanLines(dto.Requirements)) notes.Add("Requires: " + requirement);
        foreach (string note in notes.Concat(CleanLines(dto.Warnings)).Concat(CleanLines(dto.SourceWarnings)))
            text.AppendLine("- " + note);
        if (dto.Truncated) text.AppendLine("TRUNCATED: inspect_definition can request a higher maxLines.");
        string scaling = BuildGameSpeedDurationScalingNote(text.ToString(), dto, view);
        if (scaling.Length > 0) text.AppendLine(scaling);
        return text.ToString().TrimEnd();

        void Append(List<string> lines, List<string> costs)
        {
            if (lines.Count == 0 && costs.Count == 0) text.AppendLine("No effect lines returned. Impact unknown.");
            foreach (string line in lines) text.AppendLine("- " + line);
            foreach (string line in costs) text.AppendLine("- Cost modifier: " + line);
        }
    }
}
