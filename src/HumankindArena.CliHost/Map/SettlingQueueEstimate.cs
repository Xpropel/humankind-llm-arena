using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

internal static class SettlingQueueEstimate
{
    // Read the named construction only. An estimated duration cannot certify
    // the next settlement status or the action menu on that future turn.
    internal static ConstructionQueueTiming? Read(EmpireCompleteHumanView view, SettlementCompleteState city)
    {
        if (city.Status!="BeingSettled" || city.SettlementGuid==0 ||
            city.ConstructionQueue is not [{QueueIndex:0,DefinitionName:"Instantiate_Extension_Camp_CampCenter"} row] ||
            city.ObservedConstructionQueueLength is int length && length!=1 ||
            view.Settlements.Count(s=>s?.SettlementGuid==city.SettlementGuid)!=1 ||
            !view.Settlements.Contains(city))return null;
        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17) &&
            (view.UnavailableSections is not {Count:0} || row.ConstructionId==0 || row.FailureFlags!="None" ||
             row.TargetTileIndex < -1 || row.TargetTileIndex>=0 &&
             (row.TargetTileIndex!=city.TileIndex || row.TargetColumn!=city.Column || row.TargetRow!=city.Row ||
              row.TargetColumn<0 || row.TargetColumn>=view.Meta.WorldWidth || row.TargetRow<0 ||
              row.TargetRow>=view.Meta.WorldHeight || row.TargetTileIndex!=row.TargetColumn+(long)row.TargetRow*view.Meta.WorldWidth)))return null;
        var timing=ConstructionQueueTiming.For(row,city,view);
        if (timing.IsShared || timing.Blocked || timing.Besieged || timing.Turns is not >0 ||
            timing.Cost is not >0 || timing.Invested is not >=0 || timing.Invested>=timing.Cost ||
            timing.UiTurns is int ui && ui!=timing.Turns)return null;
        return timing;
    }
}
