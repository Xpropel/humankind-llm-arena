using System;
using System.Linq;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class NativeEmpirePreviewPanels
{
    private static void AppendObservedOsmosisCivicComparison(
        StringBuilder sb,
        EmpireCompleteHumanView? view,
        CulturalOsmosisPreviewDto p)
    {
        if (view?.CultureAndCivics?.Civics is not { Count: > 0 } civics ||
            string.IsNullOrWhiteSpace(p.CivicName))
            return;

        CivicStateDto? civic = civics.FirstOrDefault(c =>
            c != null && string.Equals(c.DefinitionName, p.CivicName, StringComparison.OrdinalIgnoreCase));
        if (civic == null)
            return;

        var choices = civic.Choices;
        CivicChoiceDto? currentChoice = null;
        if (choices is { Count: > 0 })
        {
            if (!string.IsNullOrWhiteSpace(civic.ActiveChoiceName))
                currentChoice = choices.FirstOrDefault(ch =>
                    ch != null && string.Equals(ch.Name, civic.ActiveChoiceName, StringComparison.OrdinalIgnoreCase));
            if (currentChoice == null && p.CurrentChoiceIndex is >= 0)
                currentChoice = choices.FirstOrDefault(ch =>
                    ch != null && ch.ChoiceIndex == p.CurrentChoiceIndex.Value);
        }

        CivicChoiceDto? forcedChoice = null;
        if (choices is { Count: > 0 })
        {
            if (!string.IsNullOrWhiteSpace(p.ChoiceName))
                forcedChoice = choices.FirstOrDefault(ch =>
                    ch != null && string.Equals(ch.Name, p.ChoiceName, StringComparison.OrdinalIgnoreCase));
            if (forcedChoice == null && p.ForcedChoiceIndex is >= 0)
                forcedChoice = choices.FirstOrDefault(ch =>
                    ch != null && ch.ChoiceIndex == p.ForcedChoiceIndex.Value);
        }

        if (string.Equals(civic.Status, "Enacted", StringComparison.OrdinalIgnoreCase) &&
            (currentChoice != null || !string.IsNullOrWhiteSpace(civic.ActiveChoiceName)))
        {
            string currentName = !string.IsNullOrWhiteSpace(civic.ActiveChoiceName)
                ? civic.ActiveChoiceName
                : currentChoice!.Name;
            string currentShift = CleanIdeologyShift(currentChoice?.IdeologicalShift);
            string shiftTag = currentShift.Length > 0 ? $", IdeologicalShift=`{currentShift}`" : string.Empty;
            sb.AppendLine($"- **Current Enacted Choice (Replaced on Accept)**: `{TextVal(currentName)}` (Status=`{TextVal(civic.Status)}`{shiftTag})");
            if (currentChoice != null)
            {
                AppendStringBullets(sb, "CurrentChoiceEffectLines", currentChoice.EffectLines);
                AppendStringBullets(sb, "CurrentChoiceCostModifierLines", currentChoice.CostModifierLines);
            }
        }
        else if (!string.IsNullOrWhiteSpace(civic.Status))
        {
            sb.AppendLine($"- **Current Viewer Civic Status**: `{TextVal(civic.Status)}`");
        }

        string forcedShift = CleanIdeologyShift(forcedChoice?.IdeologicalShift);
        if (forcedShift.Length > 0)
            sb.AppendLine($"- **ForcedChoiceIdeologicalShift**: `{forcedShift}`");
    }

    private static string CleanIdeologyShift(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;
        string trimmed = raw.Trim();
        return trimmed.StartsWith("Amplitude.", StringComparison.Ordinal) ? string.Empty : trimmed;
    }
}
