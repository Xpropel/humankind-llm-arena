using System.Diagnostics;
using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static int? PlacementTerritory(EmpireCompleteHumanView view, GameActionCommandDto cmd) =>
        int.TryParse(cmd.Parameters.GetValueOrDefault("tileIndex"), out int tile) && tile >= 0
            ? view.Map.ExploredHexTiles?.FirstOrDefault(h => h.TileIndex == tile)?.TerritoryIndex
            : null;

    private static bool OwnsPlacementTerritory(EmpireCompleteHumanView view, int? territory, int seat) =>
        territory is int id && id >= 0 &&
        view.Map.ExploredTerritories.Any(t => t.TerritoryIndex == id && t.OwnerEmpireIndex == seat);

    // The simulation can deduct influence and consume movement before the
    // player-facing settlement list publishes the site. A fresh observation
    // of the same sandbox frame is useful when both observation clocks advance.
    // This path has no order sender. It never requests another seat or turn.
    internal static async Task<EmpireCompleteHumanView> ReadDirectPlacementAsync(
        int seat,GameActionCommandDto cmd,GameActionResultDto ticket,EmpireCompleteHumanView before,
        EmpireCompleteHumanView initial,Func<EmpireCompleteHumanView,CancellationToken,Task<EmpireCompleteHumanView>> read,
        Func<bool> stopped,CancellationToken ct)
    {
        if(cmd.ActionType!="found_outpost" || before.Meta.EmpireIndex!=seat || !IdentifiedObservation(before) ||
            !PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion) || before.UnavailableSections is not {Count:0} ||
            before.Map?.HexTilesIncluded!=true || cmd.Parameters==null ||
            !bool.TryParse(cmd.Parameters.GetValueOrDefault("convertIntoCity"),out bool city) ||
            !BoundNativeTicket(cmd,ticket,city?"OrderArmyConvertToCity":"OrderArmySettle") || !ConsistentNativeResult(ticket) ||
            !ulong.TryParse(cmd.Parameters.GetValueOrDefault("armyGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var army) ||
            !int.TryParse(cmd.Parameters.GetValueOrDefault("tileIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int tile) ||
            FieldIdentity.Army(before,army) is not {} actor || actor.TileIndex!=tile ||
            !MovementCellsMatch(before.Meta,before.Meta,actor,actor,tile) || before.Settlements==null ||
            before.Settlements.Any(c=>c==null || c.TileIndex==tile))return initial;

        bool Complete(EmpireCompleteHumanView v)=>
            PlayerViewBoundary.SameFrameScope(before,v) && v.Meta.BridgeVersion==before.Meta.BridgeVersion &&
            v.Meta.WorldWidth==before.Meta.WorldWidth && v.Meta.WorldHeight==before.Meta.WorldHeight &&
            v.UnavailableSections is {Count:0} && v.Map?.HexTilesIncluded==true && v.Settlements!=null &&
            v.Settlements.All(x=>x!=null);
        bool Forward(EmpireCompleteHumanView prior,EmpireCompleteHumanView v)
        {
            if(!Complete(v) || v.Meta.SandboxFrame<prior.Meta.SandboxFrame)return false;
            if(prior.Meta.SeatObservationSequence is long n &&
                (v.Meta.SeatObservationSequence is not long m || n<0 || m<=n))return false;
            if(prior.Meta.CapturedAtUtc!=default && v.Meta.CapturedAtUtc<=prior.Meta.CapturedAtUtc)return false;
            return v.Meta.SandboxFrame>prior.Meta.SandboxFrame ||
                prior.Meta.SeatObservationSequence.HasValue && prior.Meta.CapturedAtUtc!=default;
        }
        var current=initial;
        if(!ReferenceEquals(current,before) && !Forward(before,current))return before;
        var elapsed=Stopwatch.StartNew();
        for(int i=0;i<16 && elapsed.Elapsed<TimeSpan.FromSeconds(6) && !stopped();i++){
            ct.ThrowIfCancellationRequested();
            if(VerifySimulationStateDiffOutcome(seat,cmd,ticket,before,current).Outcome!=OrderOutcomeKind.PendingOrUnverified)
                break;
            // A mismatched/duplicate site or a founder that left the tile
            // cannot be reinterpreted using later data.
            if(current.Settlements.Any(c=>c.TileIndex==tile) || current.Military?.OwnArmies==null ||
                current.Military.OwnArmies.Any(a=>a?.ArmyGuid==army) &&
                FieldIdentity.Army(current,army)?.TileIndex!=tile)break;
            var next=await read(current,ct);
            ct.ThrowIfCancellationRequested();
            if(stopped() || !Forward(current,next))break;
            current=next;
        }
        return current;
    }
}
