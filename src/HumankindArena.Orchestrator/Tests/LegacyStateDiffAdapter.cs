using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // The older patrol tests use incomplete snapshots without a match ID and set the
    // actor separately. Keep their two-state assertions local to the test suite.
    internal static (bool VerifiedOk, string Feedback) VerifySimulationStateDiff(
        int empireIndex, GameActionCommandDto cmd, GameActionResultDto bridgeRes,
        EmpireCompleteHumanView before, EmpireCompleteHumanView after)
    {
        if (before?.Meta == null || after?.Meta == null || before.Meta.EmpireIndex < 0 ||
            before.Meta.EmpireIndex != after.Meta.EmpireIndex || before.Meta.GameId != after.Meta.GameId)
            return (false, "Cannot compare snapshots from different players or matches.");

        var (outcome, feedback) = string.IsNullOrEmpty(before.Meta.GameId)
            ? CompareSimulationStateDiff(empireIndex, cmd, bridgeRes, before, after)
            : VerifySimulationStateDiffOutcome(empireIndex, cmd, bridgeRes, before, after);
        return (PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion)
            ? outcome == OrderOutcomeKind.Applied : outcome != OrderOutcomeKind.Failed, feedback);
    }
}
