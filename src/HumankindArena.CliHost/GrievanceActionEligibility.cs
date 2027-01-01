using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class ActionAvailabilityEvaluator
{
    // Guidance only. Never rewrite a selected batch as a single order.
    public static GrievanceBatch? GrievanceChoices(EmpireCompleteHumanView view, int peer, string action)
    {
        if (!LiveSocietyReadout.Current(view) ||
            GrievanceBatch.Read(view, peer, action) is not { } list ||
            view.Diplomacy.MajorRelations.Any(r => r?.OtherEmpireIndex == peer && DiplomaticViewerRules.PartialContact(r)))
            return null;
        return list.Rows.All(g => IsGrievanceActionableNow(view, g, out _, out _, action)) ? list : null;
    }

    private static bool CheckGrievanceRows(EmpireCompleteHumanView view, MajorDiplomaticRelationDto rel,
        GrievanceDto grievance, string? action, out string code, out string detail)
    {
        var rows = (rel.GrievanceOpportunities ?? new()).Where(row => row != null &&
            row.GrievanceIndex == grievance.Index &&
            (string.IsNullOrEmpty(action) || string.Equals(row.Action, action, StringComparison.OrdinalIgnoreCase)) &&
            DiplomaticViewerRules.MatchesGrievance(view, rel.OtherEmpireIndex, row)).ToList();
        bool uniqueMatch = !string.IsNullOrEmpty(action) ? rows.Count == 1 : rows.Count >= 1;
        if (uniqueMatch && rows.Any(row => row.IsAvailable && row.NumberOfUsableGrievances != 0))
        {
            code = detail = "";
            return true;
        }
        if (!string.IsNullOrEmpty(action) && rows.Count > 1)
        {
            code = "GrievanceActionAmbiguous";
            detail = $"Multiple ({rows.Count}) embassy entries match grievance {grievance.Index} for {action}; refresh diplomacy panel.";
            return false;
        }
        code = rows.Count == 0 ? "GrievanceActionUnavailable" : "GrievanceActionBlocked";
        detail = rows.Count == 0 ? "No matching action in the current embassy. Reopen the diplomacy panel."
            : string.Join(", ", rows.Select(row => $"{row.Action}={row.FailureFlags} (usable={(row.NumberOfUsableGrievances is null or <0 ? "unknown" : row.NumberOfUsableGrievances.ToString())})"));
        return false;
    }
}
