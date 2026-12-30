using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class LiveMapDatabase
{
    private static void AppendHexGuidance(StringBuilder sb, EmpireCompleteHumanView view,
        bool current, IEnumerable<HexTileCompleteState> selectedHexes, ulong? armyId,
        IReadOnlyDictionary<int, ArmyCompleteState> ownArmyByTile)
    {
        var m = view.Meta;
        if (current && selectedHexes.Any(h => h.VisibilityState == "LiveVisible" && !string.IsNullOrWhiteSpace(h.DistrictName)))
            sb.AppendLine("- `Built` identifies a structure. Match `OwnArmy` and `ForeignArmy` IDs to the military roster in this view. Tile flags give no unit count. A missing marker does not prove the hex is empty.");
        if (m.BridgeVersion=="0.6.20" && m.IsAlive && m.WorldSeed==null && m.SeatObservationSequence>0 &&
            m.CapturedAtUtc!=default && m.Turn>0 &&
            armyId is ulong selectedArmy && view.UnavailableSections is {Count:0} &&
            HumankindArena.PlayerScope.MovementSearch.TrySelect(view,selectedArmy,1,out _) is {} choice &&
            ownArmyByTile.TryGetValue(choice.Origin,out var boundArmy) && boundArmy.ArmyGuid==selectedArmy)
            sb.AppendLine($"- If no route is confirmed, check visible stops this turn with view_panel(tab=\"military\", targetId=\"range:{selectedArmy}:1\").");
    }
}
