#nullable enable
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.CliHost;

public static partial class LiveMapDatabase
{
    // Use only this seat's own published goal. No inference about arrival, pin ownership or collection.
    private static string CuriosityRouteTag(EmpireCompleteHumanView view, CuriosityDto pin)
    {
        if (view.Meta is not {IsAlive:true,EmpireIndex:>=0,WorldWidth:>0,WorldHeight:>0} m ||
            view.Military?.OwnArmies is not {} own || pin.TileIndex < 0 ||
            pin.TileIndex >= (long)m.WorldWidth*m.WorldHeight ||
            pin.Column != pin.TileIndex%m.WorldWidth || pin.Row != pin.TileIndex/m.WorldWidth) return "";

        var rows = own.Where(a => a != null && a.GoToDestinationTileIndex == pin.TileIndex &&
                ReferenceEquals(FieldIdentity.Army(view,a.ArmyGuid),a))
            .ToLookup(a => a.OwnCondition?.HasGoToAction, a => $"Army {a.ArmyGuid}");
        string Group(bool? state, string name) => rows[state].Any()
            ? $" [{name}: {string.Join(", ",rows[state])}]" : "";
        return Group(true,"GoToTargetOf") +
               Group(false,"Listed destination only, GoTo off") +
               Group(null,"Listed destination only, GoTo status unknown");
    }
}
