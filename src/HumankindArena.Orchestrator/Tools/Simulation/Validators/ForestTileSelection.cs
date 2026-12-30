using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // The native OrderCutForest operates on the actor's origin. An explicit
    // OrderGoToAndCutForest has a separate path contract and can change position.
    private static string? ForestTileMismatch(GameActionCommandDto cmd, EmpireCompleteHumanView v)
    {
        var p=cmd.Parameters;
        var m=v.Meta;
        if(!PlayerViewBoundary.SupportsLiveOrders(m.BridgeVersion) || p==null ||
            !ulong.TryParse(p.GetValueOrDefault("armyGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var id) ||
            !int.TryParse(p.GetValueOrDefault("tileIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int target) ||
            p.GetValueOrDefault("stop") is not ("true" or "false") ||
            FieldIdentity.Army(v,id) is not {} actor || actor.TileIndex==target)return null;

        // Without a consistent own position retain the authoritative bridge check.
        int width=m.WorldWidth;
        long cells=(long)width*m.WorldHeight;
        if(!m.IsAlive || m.WorldSeed.HasValue || m.SandboxFrame<0 || m.SeatObservationSequence is not >0 ||
            m.CapturedAtUtc==default || m.Turn<=0 || width<=0 || m.WorldHeight<=0 || cells>int.MaxValue ||
            target<0 || target>=cells || actor.TileIndex<0 || actor.TileIndex>=cells ||
            actor.Column!=actor.TileIndex%width || actor.Row!=actor.TileIndex/width ||
            v.UnavailableSections is not {Count:0})return null;

        string why=FormattableString.Invariant($"ERROR [InvalidParameters] No order sent. F{m.SandboxFrame} army {id} is at ({actor.Column},{actor.Row}). cut_forest requires this current tile for start and stop.");
        string inspect=FormattableString.Invariant($" Check view_panel(tab=\"military\", targetId=\"cut_forest:{id}\").");
        if(p["stop"]=="true")
            return why+" To stop existing work, recheck this army and use its current coordinates with stop=true.";
        if(actor.IsLocked!=false || actor.IsRetreating || actor.IsAutoExplore!=false ||
            actor.OwnCondition is not {OwnRosterVerified:true,IsLockedByBattle:false,HasGoToAction:false} ||
            actor.GoToDestinationTileIndex.HasValue || actor.GoToDestinationTurn.HasValue ||
            !string.IsNullOrEmpty(actor.ActiveOvertimeAction) || v.Map?.HexTilesIncluded!=true ||
            v.Map.ExploredHexTiles==null || v.Map.ExploredHexTiles.Any(h=>h==null) ||
            actor.OvertimeRemainingTurns is >0 || actor.OwnCondition.CanFurtherGoToAction!=false ||
            actor.OwnCondition.CutForest!=null || PreviewReadAdvice.OwnReadKey(v,id,actor.TileIndex)==null ||
            !RouteDisclosure.CurrentCell(v,target) ||
            FieldIdentity.Visible(v,target) is not {VisibleArmyGuid:0,TerrainType:"TerrainType_Forest" or "TerrainType_WoodLand"} ||
            v.Map.ExploredHexTiles.Count(h=>h.Column==actor.Column && h.Row==actor.Row)!=1 ||
            v.Map.ExploredHexTiles.Count(h=>h.Column==target%width && h.Row==target/width)!=1 ||
            v.Military.OwnArmies.Concat(v.Military.VisibleForeignArmies).Any(a=>a.TileIndex==target ||
                a.Column==target%width && a.Row==target/width ||
                a.ArmyGuid!=id && a.Column==actor.Column && a.Row==actor.Row) ||
            v.Military.OwnArmies.Any(a=>a.ArmyGuid!=id && a.Units?.Any(u=>
                u?.UnitGuid is ulong member && actor.Units.Any(own=>own.UnitGuid==member))==true))return why+inspect;
        return why+inspect+FormattableString.Invariant($" For movement, check map_route(armyId=\"{id}\", x={target%width}, y={target/width}, maxTurns=1) first.")+
            " If you intend to move and cut, use move_cut_forest with x,y and a positive maxTurns. Omit stop. A route alone cannot confirm permission to cut.";
    }
}
