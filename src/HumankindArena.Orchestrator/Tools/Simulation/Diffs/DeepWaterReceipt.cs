using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.CliHost;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // This is additional feedback on an already verified move. Being on a
    // visible deep-water cell and being lost at sea are different observations.
    internal static string DeepWaterReceipt(GameActionCommandDto cmd,GameActionResultDto ticket,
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
            FieldIdentity.Army(before,id) is not {} old || FieldIdentity.Army(after,id) is not {} current ||
            !MovementCellsMatch(before.Meta,after.Meta,old,current,target) ||
            before.Map?.HexTilesIncluded!=true || after.Map?.HexTilesIncluded!=true ||
            !ExploreLocation(before,old) || !ExploreLocation(after,current) ||
            before.Meta.WorldSeed.HasValue || after.Meta.WorldSeed.HasValue ||
            !before.Meta.IsAlive || !after.Meta.IsAlive || !current.IsOnWater || !current.CanLostAtSea ||
            current.IsLostAtSea==null || current.OwnCondition is not {IsLockedByBattle:false} now ||
            old.OwnCondition is not {OwnRosterVerified:true,IsLockedByBattle:false} ||
            old.TileIndex==current.TileIndex && (current.GoToDestinationTileIndex!=target ||
                now.HasGoToAction!=true || old.GoToDestinationTileIndex==target) ||
            after.Map?.ExploredHexTiles?.Where(h=>h!=null && h.TileIndex==current.TileIndex).Take(2).ToArray()
                is not [{IsWater:true,VisibilityState:"LiveVisible",MovementType:"DeepWater"} cell] ||
            cell.Column!=current.Column || cell.Row!=current.Row || cell.TerrainType=="TerrainType_CoastalWater" ||
            OwnSeaReadout.Describe(after,current,true) is not {Length:>0} risk ||
            old.Units is not {Count:>0} || old.Units.Count!=old.UnitsTotalCount ||
            old.Units.Any(u=>u?.UnitGuid is not >0) || !old.Units.Select(u=>u.UnitGuid).Order()
                .SequenceEqual(current.Units.Select(u=>u.UnitGuid).Order()) ||
            before.Military.OwnArmies.Any(a=>a==null || a!=old && (a.Units==null ||
                a.Units.Any(u=>u==null || old.Units.Any(k=>k.UnitGuid==u.UnitGuid)))))return "";
        string Members(){
            var facts=new List<string>();
            foreach(var u in current.Units){
                var start=old.Units.Single(e=>e.UnitGuid==u.UnitGuid);
                if(start.HealthRatio is not float a || !float.IsFinite(a) || a is <0 or >1 ||
                    u.HealthRatio is not float b || !float.IsFinite(b) || b is <0 or >1)return "";
                facts.Add($"{u.UnitGuid} {a.ToString("R",CultureInfo.InvariantCulture)} -> {b.ToString("R",CultureInfo.InvariantCulture)}");
            }
            return $" HP ratio (1 = full) F{before.Meta.SandboxFrame} -> F{after.Meta.SandboxFrame} | {string.Join(", ",facts)}.";
        }
        return $" Post-order deep water ({current.Column},{current.Row}). {risk}"+Members()+
            (now.HasGoToAction==true && current.GoToDestinationTileIndex==target && current.TileIndex!=target?
                " Active route, still in deep water. Check position, status and remaining MP at the start of the next turn.":"");
    }
}