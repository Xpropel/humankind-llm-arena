using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // The launch path historically accepts a missing numeric echo. An explicit
    // contradiction cannot authenticate either a modern launch or a report.
    private static bool BoundNuclearLaunch(GameActionCommandDto command, GameActionResultDto ticket,
        EmpireCompleteHumanView before, EmpireCompleteHumanView after) =>
        BoundNativeChange(command, ticket, "OrderNuclearStrike", before, after) &&
        (!ActionAvailabilityEvaluator.SupportsBridgeVersion(before, 0, 6, 20) ||
         IdentifiedObservation(before) && command.Parameters.Count == 3 &&
         ticket.PostOrderResponseValue is (null or 1) && !HasEngineFailureFlags(ticket) &&
         string.IsNullOrEmpty(ticket.FailureCode));

    private static string MissionReportEvidence(string action, EmpireCompleteHumanView view) =>
        action == "nuclear_strike" && ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20)
            ? "new matching own mission report. Impact unconfirmed"
            : "new matching own mission report";

    // The caller has already verified the launch transition. A count increase
    // without a unique row cannot identify which schedule belongs to this order.
    private static string NuclearLaunchEvidence(EmpireCompleteHumanView after,
        Func<NuclearStrikeDto, bool> matches, ulong? launcher, string detail)
    {
        string progress = $"new matching nuclear launch in progress ({detail})";
        if (!ActionAvailabilityEvaluator.SupportsBridgeVersion(after, 0, 6, 20)) return progress;
        var rows = after.Military.ActiveNuclearStrikes
            .Where(s => matches(s) && s.OwnLauncherUnitGuid == launcher).Take(2).ToArray();
        // Match the modern military panel. A scheduled turn is not an outcome.
        if (rows is [var row] && ActionAvailabilityEvaluator.IsAllocatedNuclearStrike(row) &&
            row.IsCanceled == false && row.TurnLaunched >= 0 && row.TurnLaunched <= after.Meta.Turn &&
            row.TurnToTrigger > after.Meta.Turn && row.TurnToTrigger < int.MaxValue)
            return progress;
        string caveat = rows is [{ IsCanceled: null }] ? " Cancellation unknown." : "";
        return $"new matching nuclear launch record ({detail}).{caveat} Impact unconfirmed";
    }
}
