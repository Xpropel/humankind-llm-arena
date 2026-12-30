using HumankindArena.Contracts;
namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private const string UnconfirmedRoster="\nPurchase completed. A new unit is not yet confirmed in the visible roster. Refresh military before any new purchase.";

    // A valid processor receipt already accounts for the charge. No dispatch,
    // queue edit, barrier advance or order retry is permitted here.
    internal static async Task<EmpireCompleteHumanView> RefreshRecruitmentOnce(
        GameActionCommandDto cmd,GameActionResultDto result,EmpireCompleteHumanView opening,EmpireCompleteHumanView first,
        Func<EmpireCompleteHumanView,CancellationToken,Task<EmpireCompleteHumanView>> read,Func<bool> stop,CancellationToken ct)
    {
        if(cmd.ActionType!="buyout_available_construction" || stop() ||
            !ObservedPurchase(cmd,result,opening,first).EndsWith(UnconfirmedRoster,StringComparison.Ordinal))return first;
        ct.ThrowIfCancellationRequested();
        var next=await read(first,ct);
        ct.ThrowIfCancellationRequested();
        if(next==null || stop() || !PlayerViewBoundary.SameFrameScope(first,next) ||
            first.Meta.BridgeVersion!=next.Meta.BridgeVersion || !next.Meta.IsAlive || next.Meta.WorldSeed.HasValue ||
            next.UnavailableSections is not {Count:0} || next.Map?.HexTilesIncluded!=true ||
            next.Meta.SandboxFrame<first.Meta.SandboxFrame || next.Meta.SeatObservationSequence is not >0 ||
            next.Meta.SeatObservationSequence<=first.Meta.SeatObservationSequence ||
            next.Meta.CapturedAtUtc<=first.Meta.CapturedAtUtc)return first;
        return next;
    }
}
