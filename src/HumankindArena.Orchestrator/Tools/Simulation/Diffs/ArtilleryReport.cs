using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // The reports selector can be empty. Its visible rows do not prove a particular order.
    private static string PendingFieldHint(string op, bool air, EmpireCompleteHumanView before) =>
        op == "artillery_strike" && ActionAvailabilityEvaluator.SupportsBridgeVersion(before, 0, 6, 20)
            ? "Check military targetId=\"reports\". Do not auto-retry. No damage inferred."
            : air ? "Check your own military air panel before retrying. No damage inferred."
            : "Check your own military operations panel before retrying. No damage inferred.";

    // Additional veto only. The existing exact formation, unit and tile count
    // must already have increased by one. The report says nothing about damage.
    private static bool FreshStrikeReport(GameActionCommandDto command, GameActionResultDto ticket,
        EmpireCompleteHumanView before, EmpireCompleteHumanView after,
        Func<OwnStrikeReport, bool> matches, ulong[] units, int tile)
    {
        // Preserve the historical comparison for older recordings. A mixed
        // version pair cannot establish a new report on the current protocol.
        if (before.Meta.BridgeVersion != after.Meta.BridgeVersion) return false;
        if (!ActionAvailabilityEvaluator.SupportsBridgeVersion(before, 0, 6, 20)) return true;
        bool bound = command.ActionType switch
        {
            "artillery_strike" => BoundNativeChange(command, ticket, "OrderArtilleryStrike", before, after),
            "nuclear_strike" => BoundNuclearLaunch(command, ticket, before, after) && ticket.PostOrderResponseValue == 1,
            _ => false
        };
        if (!bound ||
            !IdentifiedObservation(before) || ticket.PostOrderResponseValue is not (null or 1) ||
            HasEngineFailureFlags(ticket) || !string.IsNullOrEmpty(ticket.FailureCode) ||
            command.Parameters.Count != 3 || units.Length != 1 || !Visible(before) || !Visible(after) ||
            before.Military.ReportAcknowledgements == null || after.Military.ReportAcknowledgements == null)
            return false;

        bool Visible(EmpireCompleteHumanView v) =>
            v.Map?.ExploredHexTiles is { } tiles && !tiles.Any(h => h == null) &&
            tiles.Count(h => h.TileIndex == tile) == 1 && FieldIdentity.Visible(v, tile) != null;

        // A single report can also carry a self-collateral row. Only duplicate
        // initiator rows compete for the mission. The publication must be unique.
        static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        static bool Published(EmpireCompleteHumanView v, OwnStrikeReport r) =>
            FieldIdentity.PublishedForViewer(v, r) &&
            v.Military.ReportAcknowledgements.Count(a => Same(a?.ReportId, r.SourceReportId)) == 1 &&
            v.Military.OwnStrikeReports.Count(x => x?.AsInitiator == true && Same(x.SourceReportId, r.SourceReportId)) == 1;

        // A prior acknowledgement may exist even when the striker roster was
        // unavailable. Completing that same row is not a new mission.
        var prior = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in before.Military.OwnStrikeReports.Where(matches))
            if (!Published(before, r) || !prior.Add(r.SourceReportId)) return false;

        int added = 0;
        foreach (var r in after.Military.OwnStrikeReports.Where(matches))
        {
            if (!Published(after, r)) return false;
            if (prior.Remove(r.SourceReportId)) continue;
            if (++added != 1 ||
                before.Military.ReportAcknowledgements.Any(a => Same(a?.ReportId, r.SourceReportId)) ||
                before.Military.OwnStrikeReports.Any(x => Same(x?.SourceReportId, r.SourceReportId))) return false;
        }
        return added == 1 && prior.Count == 0;
    }
}
