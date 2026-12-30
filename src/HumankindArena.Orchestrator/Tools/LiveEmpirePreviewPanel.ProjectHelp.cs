using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

internal static partial class LiveEmpirePreviewPanel
{
    // Classify the spelling supplied by the caller only after both price
    // sources declined. Never echo a city, suggest a match or infer its owner.
    private static string ProjectCostDirections(string? input)
    {
        const string prefix="Repeatable_";
        if(input!=null && input.StartsWith(prefix,StringComparison.Ordinal) && input.Length>prefix.Length &&
           input.Length<=prefix.Length+96 && input.All(c=>char.IsAsciiLetterOrDigit(c) || c=='_'))
            return "For Repeatable_ items check view_panel(tab=\"cities\",targetId=\"<cityId>:catalog\"). "+
                "Replace <cityId> with your own city ID. A deed or definition alone confirms neither local cost nor availability.";
        return ExplainOutOfScope(EmpirePreviewChecks.NationalProjectCostKind);
    }
}
