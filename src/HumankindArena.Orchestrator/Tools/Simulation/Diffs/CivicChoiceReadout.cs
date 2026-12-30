using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static string? FormatLiveCivicChoiceEffects(CivicChoiceDto? choice)
    {
        if (choice == null) return null;
        var parts = new List<string>();
        if (choice.EffectLines != null)
        {
            foreach (var line in choice.EffectLines)
            {
                string cleaned = LateTelemetryInlineSummaries.CleanNativeMarkup(line).Trim();
                if (cleaned.Length > 0) parts.Add(cleaned);
            }
        }
        if (choice.CostModifierLines != null)
        {
            foreach (var line in choice.CostModifierLines)
            {
                string cleaned = LateTelemetryInlineSummaries.CleanNativeMarkup(line).Trim();
                if (cleaned.Length > 0) parts.Add(cleaned);
            }
        }
        return parts.Count > 0 ? string.Join("; ", parts) : null;
    }
}
