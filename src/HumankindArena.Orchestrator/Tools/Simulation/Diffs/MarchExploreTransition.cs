using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // This is additional feedback on an already verified move. A flag
    // change alone can never prove that a route was followed.
    internal static string MarchExploreTransition(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        if(cmd.ActionType!="move_army" || !BoundNativeChange(cmd,ticket,"OrderGoTo",before,after) ||
            !ConsistentNativeResult(ticket) || !IdentifiedObservation(before) || !IdentifiedObservation(after) ||
            before.Meta.BridgeVersion!=after.Meta.BridgeVersion || !PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion) ||
            before.UnavailableSections?.Count!=0 || after.UnavailableSections?.Count!=0 ||
            before.Meta.SeatObservationSequence is not >0 || after.Meta.SeatObservationSequence is not >0 ||
            before.Meta.SeatObservationSequence>=after.Meta.SeatObservationSequence ||
            before.Meta.CapturedAtUtc==default || before.Meta.CapturedAtUtc>=after.Meta.CapturedAtUtc ||
            !ulong.TryParse(cmd.Parameters?.GetValueOrDefault("armyGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var id) ||
            id==0 || id.ToString(CultureInfo.InvariantCulture)!=cmd.Parameters["armyGuid"] ||
            !int.TryParse(cmd.Parameters.GetValueOrDefault("tileIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int target) ||
            target.ToString(CultureInfo.InvariantCulture)!=cmd.Parameters["tileIndex"] ||
            FieldIdentity.Army(before,id) is not {IsAutoExplore:bool was} old ||
            FieldIdentity.Army(after,id) is not {IsAutoExplore:bool now} current || now==was ||
            !MovementCellsMatch(before.Meta,after.Meta,old,current,target) ||
            !ExploreLocation(before,old) || !ExploreLocation(after,current) ||
            old.TileIndex==current.TileIndex && (current.GoToDestinationTileIndex!=target ||
                current.OwnCondition?.HasGoToAction!=true || old.GoToDestinationTileIndex==target) ||
            old.Units is not {Count:>0} || current.Units is not {Count:>0})return "";
        var start=old.Units.Select(x=>x?.UnitGuid).Order().ToArray();
        if(start.Any(x=>x is null or 0) || start.Distinct().Count()!=start.Length ||
            !start.SequenceEqual(current.Units.Select(x=>x?.UnitGuid).Order()))return "";
        string advice=now?"It is now on.":"It is already off. No disable order needed.";
        return $" AutoExplore changed {was} -> {now} for army {id} (F{before.Meta.SandboxFrame} -> F{after.Meta.SandboxFrame}). {advice}";
    }
}