using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using System.Globalization;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    // The selected destination and the current action flag come from different player readings.
    // Keep the coordinate. A lingering selection does not prove cancellation or arrival.
    public static string ListedRouteNote(EmpireCompleteHumanView view, ArmyCompleteState army)
    {
        if (army?.GoToDestinationTileIndex is not int goal || goal < 0 ||
            army.OwnCondition?.HasGoToAction == true || !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) ||
            FieldIdentity.Army(view,army.ArmyGuid) != army || view.Meta.WorldWidth <= 0 || view.Meta.WorldHeight <= 0 ||
            goal >= (long)view.Meta.WorldWidth * view.Meta.WorldHeight) return "";
        return army.OwnCondition is {HasGoToAction:false,CanFurtherGoToAction:not true} &&
               view.UnavailableSections?.Contains("Domain9.Military") == false
            ? " [listed target, GoTo off]" : " [listed target, GoTo unknown]";
    }

    // The game exposes the final path counter plus an action-start
    // offset. Neither component is independently present on this DTO.
    public static string ArmyPathTime(EmpireCompleteHumanView view,ArmyCompleteState army)
    {
        if(army?.GoToDestinationTurn is not int hint || hint<0 || hint==int.MaxValue)return "";
        string number=hint.ToString(CultureInfo.InvariantCulture);
        if(!ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20))return $" [DestinationTurn={number}]";
        if(FieldIdentity.Army(view,army.ArmyGuid)!=army || army.GoToDestinationTileIndex is not int tile ||
            tile<0 || view.Meta.WorldWidth<=0 || view.Meta.WorldHeight<=0 ||
            tile>=(long)view.Meta.WorldWidth*view.Meta.WorldHeight || tile==army.TileIndex ||
            army.OwnCondition?.HasGoToAction!=true)return "";
        return $" [DestinationTurn={number}] (raw path estimate. Verify arrival by position.)";
    }
}