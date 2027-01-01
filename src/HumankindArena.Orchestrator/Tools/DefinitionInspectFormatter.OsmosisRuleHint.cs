using System;
using System.Linq;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

internal static partial class DefinitionInspectFormatter
{
    private static string BuildOsmosisEventRuleInspectHint(
        DefinitionInspectionDto dto,
        EmpireCompleteHumanView? view)
    {
        if (dto.Succeeded ||
            dto.CacheHit ||
            !string.Equals(dto.FailureReason, DefinitionInspectionCodes.FailureReasonDefinitionNotFound, StringComparison.Ordinal) ||
            !string.Equals(dto.DefinitionType, DefinitionInspectionCodes.DefinitionTypeStatus, StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(dto.DefinitionName))
            return string.Empty;

        string req = dto.DefinitionName.Trim();
        CulturalOsmosisDto? matchingOffer = null;
        if (view?.Meta != null &&
            view.CultureAndCivics?.ActiveOsmosisEvents is { Count: > 0 } offers)
        {
            matchingOffer = offers.FirstOrDefault(o =>
                o != null &&
                o.Receiver == view.Meta.EmpireIndex &&
                string.Equals(o.EffectsDefinition?.Trim(), req, StringComparison.OrdinalIgnoreCase));
        }

        bool isRulePrefix = req.StartsWith("OsmosisEffects", StringComparison.OrdinalIgnoreCase);
        if (matchingOffer == null && !isRulePrefix)
            return string.Empty;

        if (matchingOffer != null &&
            !string.IsNullOrWhiteSpace(matchingOffer.PlayerEventId) &&
            PlayerEventReadings.Osmosis(view!) == true &&
            PlayerEventIdentity.Scoped(view!) &&
            EmpirePreviewChecks.OwnsSaleOsmosisEvent(view!, matchingOffer.PlayerEventId))
        {
            string targetId = matchingOffer.PlayerEventId.StartsWith("osmosis:", StringComparison.OrdinalIgnoreCase)
                ? matchingOffer.PlayerEventId
                : "osmosis:" + matchingOffer.PlayerEventId;
            return $"`{req}` is a Cultural Osmosis event rule identifier, not a `StatusDefinition`. " +
                   $"Preview this active offer via `view_panel(tab=\"events\", targetId=\"{targetId}\")`.";
        }

        return $"`{req}` is a Cultural Osmosis event rule identifier, not a `StatusDefinition`. " +
               "Preview active cultural osmosis offers via `view_panel(tab=\"events\", targetId=\"osmosis:<eventId>\")` (list IDs via `view_panel(tab=\"events\")`).";
    }

    private static void AppendDefinitionContextNotes(
        StringBuilder sb,
        DefinitionInspectionDto dto,
        EmpireCompleteHumanView view)
    {
        if (DefinitionInspectionSession.CeremonyMenu(dto, view) is string ceremony)
            sb.AppendLine("- " + ceremony);
        if (string.Equals(dto.DefinitionType, DefinitionInspectionCodes.DefinitionTypeCivic, StringComparison.OrdinalIgnoreCase) &&
            CivicUnlockedActionHint.FormatUnlockedCityActionsForDefinition(view, dto.DefinitionName, dto.ChoiceName) is { Length: > 0 } unlockedCityAction)
            sb.AppendLine("- " + unlockedCityAction);
    }
}
