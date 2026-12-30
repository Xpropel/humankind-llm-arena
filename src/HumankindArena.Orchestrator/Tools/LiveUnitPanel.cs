using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

/// <summary>Only an explicit single-unit lookup triggers the two live unit tooltip requests.</summary>
internal static class LiveUnitPanel
{
    internal static async Task<ToolProcessOutcome> ReadAsync(EmpireCompleteHumanView view, int viewer, int turn,
        string selector, string? page,
        Func<int, DefinitionInspectionRequestDto, CancellationToken, Task<DefinitionInspectionDto?>>? inspect,
        CancellationToken ct)
    {
        const string key = "military";
        if (viewer < 0 || viewer != view.Meta.EmpireIndex || turn != view.Meta.Turn ||
            !selector.StartsWith("unit:", StringComparison.OrdinalIgnoreCase) ||
            !ulong.TryParse(selector["unit:".Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var id))
            return new(false, "No matching own unit. Copy a unitId from your military roster.",
                new(), view, "UnitUnavailable", key);

        if (!ViewerUnitFacts.TryLocate(view, id, out var army, out var unit))
        {
            if (EnginePanelInspector.TryRenderOwnBattleUnitInspection(view, id) is string tacticalCard)
            {
                if (!PanelPages.ReadSelection(tacticalCard, page, out var tacticalPage, city: false))
                    return new(false, tacticalPage, new(), view, "InvalidPage", key);
                return new(true, tacticalPage, new(), view, TargetKey: key);
            }
            return new(false, "No matching own unit. Copy a unitId from your military roster.",
                new(), view, "UnitUnavailable", key);
        }

        string card = EnginePanelInspector.InspectPanel(view, key, selector);
        string live;
        if (unit.OwnCondition?.IsMaxVeterancyLevel == true)
            live = "- XPToNextLevel: Max veterancy level reached";
        else if (unit.OwnCondition?.ExperienceToNextLevelExact is decimal xpRem)
            live = "- XPToNextLevel: " + xpRem.ToString("0.###", CultureInfo.InvariantCulture) +
                (unit.OwnCondition.ExperienceThresholdExact is decimal xpThr
                    ? $" (next threshold {xpThr.ToString("0.###", CultureInfo.InvariantCulture)})"
                    : string.Empty);
        else
            live = inspect == null
                ? "- XPToNextLevel: Unknown (offline snapshot; live bridge required for unit evaluation)"
                : "- XPToNextLevel: Unknown (live unit evaluation unavailable from bridge)";
        if (inspect != null && !string.IsNullOrWhiteSpace(unit.DefinitionName) &&
            turn >= 0 && !string.IsNullOrWhiteSpace(view.Meta.GameId))
        {
            var query = new DefinitionInspectionRequestDto
            {
                DefinitionType = DefinitionInspectionCodes.DefinitionTypeUnit,
                DefinitionName = unit.DefinitionName,
                ContextArmyId = army.ArmyGuid.ToString(CultureInfo.InvariantCulture),
                ContextUnitId = id.ToString(CultureInfo.InvariantCulture)
            };
            ct.ThrowIfCancellationRequested();
            var result = await inspect(viewer, query, ct);
            ct.ThrowIfCancellationRequested();
            if (result is { Succeeded: true })
            {
                if (!DefinitionInspectionSession.MatchesView(result, view) ||
                    !DefinitionInspectionSession.MatchesUnit(query, result, view))
                    return new(false, "No matching current unit evaluation. Refresh the roster.",
                        new(), view, "UnitUnavailable", key);
                live = DefinitionInspectFormatter.FormatResult(result, view, includeDiagnostics: false);
            }
            else if (result?.FailureReason == DefinitionInspectionCodes.FailureReasonContextNotOwned ||
                     result?.FailureReason == DefinitionInspectionCodes.FailureReasonSandboxUnavailable)
                return new(false, "No matching current unit evaluation. Refresh the roster.",
                    new(), view, "UnitUnavailable", key);
        }
        if (!PanelPages.ReadSelection(card + "\n\n" + live, page, out var text, city: false))
            return new(false, text, new(), view, "InvalidPage", key);
        return new(true, text, new(), view, TargetKey: key);
    }
}
