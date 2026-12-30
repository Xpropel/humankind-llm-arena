using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Optional detail only. The caller already verified a successful ticket,
    // current player scope, the selected army and a newly active cut at this tile.
    private static string ObservedForestWork(GameActionCommandDto command,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,ArmyCompleteState old,
        ArmyCompleteState army,int tile,bool route)
    {
        var l=before.Meta;var h=after.Meta;var p=command.Parameters;var id=army.ArmyGuid;
        int width=l.WorldWidth,height=l.WorldHeight,origin=old.TileIndex;
        if(p.Count!=3 || p.GetValueOrDefault("armyGuid")!=id.ToString(CultureInfo.InvariantCulture) ||
           p.GetValueOrDefault("tileIndex")!=tile.ToString(CultureInfo.InvariantCulture) ||
           (route?p.GetValueOrDefault("maxTurns")!="1" || ticket.PathResultStatus!="Success":
              p.GetValueOrDefault("stop")!="false" || ticket.PathResultStatus!=null) ||
           ticket.PostOrderResponseValue!=1 || HasEngineFailureFlags(ticket) || !string.IsNullOrEmpty(ticket.FailureCode) ||
           ticket.EngagementReceipt!=null || l.Turn<1 || !l.IsAlive || !h.IsAlive || l.WorldSeed.HasValue || h.WorldSeed.HasValue ||
           l.EmpireGuid==0 || l.EmpireGuid!=h.EmpireGuid || l.NumberOfMajorEmpires!=h.NumberOfMajorEmpires ||
           l.EmpireIndex>=l.NumberOfMajorEmpires || l.NumberOfMajorEmpires<2 || string.IsNullOrWhiteSpace(l.BridgeVersion) ||
           string.IsNullOrWhiteSpace(l.GameId) || string.IsNullOrWhiteSpace(l.LoadId) ||
           l.SeatObservationSequence is not >0 || h.SeatObservationSequence is not >0 || l.SeatObservationSequence>=h.SeatObservationSequence ||
           l.CapturedAtUtc==default || l.CapturedAtUtc>=h.CapturedAtUtc || width<1 || height<1 || (long)width*height>int.MaxValue ||
           origin<0 || origin>=width*height || (origin!=tile)!=route || old.State!="Idle" || old.OwnCondition?.CutForest!=null ||
           army.OwnCondition?.CutForest is not {Stock:0,GaugeSize:>0,RemainingTurns:>0 and <int.MaxValue,
               ProductionGain:>=0,PollutionGain:>=0,SiegePointNet:not null} work ||
           before.Economy?.FixedPointScale is not int scale || scale<=0 || after.Economy?.FixedPointScale!=scale)return "";
        bool Fixed(decimal? n)=>n is {} amount && amount>int.MinValue/(decimal)scale && amount<int.MaxValue/(decimal)scale &&
            amount*scale==decimal.Truncate(amount*scale);
        if(!Fixed(work.GaugeSize) || !Fixed(work.ProductionGain) || !Fixed(work.PollutionGain) || !Fixed(work.SiegePointNet))return "";
        bool missingFlag=false;string? terrain=null;int region=-1;
        foreach(bool end in new[]{false,true}){
            var view=end?after:before;var actor=end?army:old;
            if(actor.OwnCondition is not {OwnRosterVerified:true,IsLockedByBattle:false,HasGoToAction:false,CanFurtherGoToAction:false} ||
               actor.IsLocked!=false || actor.IsRetreating || actor.IsAutoExplore!=false ||
               actor.GoToDestinationTileIndex.HasValue || actor.GoToDestinationTurn.HasValue || actor.Column!=actor.TileIndex%width ||
               actor.Row!=actor.TileIndex/width || actor.UnitsTotalCount<=0 || actor.Units?.Count!=actor.UnitsTotalCount ||
               actor.Units.Any(u=>u==null || u.UnitGuid==0 || u.UnitGuid==id || u.MovementRatioExact is not (>=0 and <=1)) ||
               actor.Units.Select(u=>u.UnitGuid).Distinct().Count()!=actor.Units.Count ||
               view.Map?.HexTilesIncluded!=true || view.Map.ExploredHexTiles is not {} cells || cells.Any(c=>c==null) ||
               view.Military.VisibleForeignArmies is not {} others || view.Military.OwnArmies.Any(a=>a==null || a.Units==null) ||
               actor.Units.Any(u=>view.Military.OwnArmies.SelectMany(a=>a.Units).Count(m=>m?.UnitGuid==u.UnitGuid)!=1))return "";
            foreach(int n in route?new[]{origin,tile}:new[]{tile}){
                if(cells.Count(c=>c.TileIndex==n || c.Column==n%width && c.Row==n/width)!=1 ||
                   FieldIdentity.Visible(view,n) is not {} cell ||
                   others.Any(a=>a==null || a.TileIndex==n || a.Column==n%width && a.Row==n/width) ||
                   view.Military.OwnArmies.Count(a=>a.TileIndex==n || a.Column==n%width && a.Row==n/width)!=(actor.TileIndex==n?1:0))return "";
                if(n==tile){
                    if(cell.TerritoryIndex<0 || cell.TerrainType is not ("TerrainType_Forest" or "TerrainType_WoodLand"))return "";
                    if(end && (terrain!=cell.TerrainType || region!=cell.TerritoryIndex))return "";
                    terrain=cell.TerrainType;region=cell.TerritoryIndex;
                }
                if(n==actor.TileIndex && cell.VisibleArmyGuid==id)continue;
                if(cell.VisibleArmyGuid!=0)return "";
                if(n==actor.TileIndex){
                    if(!route || !end)return "";
                    missingFlag=true;
                }
            }
            if(cells.Count(c=>c.VisibleArmyGuid==id)!=(missingFlag?0:1))return "";
        }
        if(old.Units.Count!=army.Units.Count)return "";
        bool spent=false;
        foreach(var u in old.Units){
            var now=army.Units.FirstOrDefault(n=>n.UnitGuid==u.UnitGuid);
            if(now==null || u.MovementRatioExact<=0 || now.MovementRatioExact>u.MovementRatioExact)return "";
            spent|=now.MovementRatioExact<u.MovementRatioExact;
        }
        if(spent!=route)return "";
        static string Value(decimal amount)=>amount.ToString("G29",CultureInfo.InvariantCulture);
        string marker=missingFlag?$"Own roster at tile {tile}. Map flag absent. ":"";
        return $"\nF{h.SandboxFrame} | {marker}Forest work 0/{Value(work.GaugeSize.Value)}, estimated turns left {work.RemainingTurns}. "+
            $"Listed production gain {Value(work.ProductionGain.Value)} is a forecast. No city credit verified. "+
            $"Recheck view_panel(tab=\"military\",targetId=\"{id}\") before reissuing.";
    }
}
