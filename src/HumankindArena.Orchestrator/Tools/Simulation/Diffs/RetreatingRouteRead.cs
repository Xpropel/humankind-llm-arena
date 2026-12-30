using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Called only after MarchWindow.Finish bound the selection, native reply,
    // own roster and each sampled position. This is NOT the ordinary transit
    // marker warning and must never add a history link for a retreating army.
    private static string RetreatingRouteRead(string lead, GameActionCommandDto cmd, GameActionResultDto ticket,
        EmpireCompleteHumanView before, EmpireCompleteHumanView after, MarchReading march)
    {
        ulong id = march.Army;
        int goal = march.Target;
        if (march.Horizon <= 1 || march.MarkerPendingAt != null || cmd.Parameters.Count != 3 ||
            ticket.PathResultStatus != "Success" || string.IsNullOrEmpty(lead) || lead.IndexOfAny(['\r','\n']) >= 0 ||
            FieldIdentity.Army(before,id) is not { IsRetreating:true, State:"Idle", IsLocked:false,
                GoToDestinationTileIndex:null, GoToDestinationTurn:null,
                OwnCondition:{ HasGoToAction:false, CanFurtherGoToAction:false } } first ||
            FieldIdentity.Army(after,id) is not { IsRetreating:true, State:"Idle", IsLocked:false,
                GoToDestinationTurn:>=0 and <int.MaxValue,
                OwnCondition:{ HasGoToAction:true, CanFurtherGoToAction:false } } last ||
            first.TileIndex == last.TileIndex || last.TileIndex == goal || last.GoToDestinationTileIndex != goal ||
            first.MovementSpeed != last.MovementSpeed ||
            FoundingMovement.MoveOrderLine(before,after,id,goal).Length == 0 ||
            first.Units.Any(u => u.MovementRatioExact is not >0) || last.Units.Any(u => u.MovementRatioExact != 0m))
            return lead;

        bool Clear(EmpireCompleteHumanView v, ArmyCompleteState a, bool marked)
        {
            var side = v.Military;
            var cells = v.Map.ExploredHexTiles;
            if (a.NativeBattleIndex >= 0 || a.ViewerBattleSlot >= 0 ||
                side.VisibleForeignArmies == null || side.OwnSquadrons == null ||
                side.OwnArmies.Count != side.OwnArmiesTotalCount ||
                side.OwnArmies.Count(x => x.TileIndex == a.TileIndex) != 1 ||
                side.VisibleForeignArmies.Any(x => x == null || x.TileIndex == a.TileIndex || x.ArmyGuid == id) ||
                !RouteDisclosure.CurrentCell(v,goal) || cells.Count(h => h.Column == a.Column && h.Row == a.Row) != 1 ||
                FieldIdentity.Visible(v,a.TileIndex)?.VisibleArmyGuid != (marked ? id : 0UL) ||
                cells.Count(h => h.VisibilityState == "LiveVisible" && h.VisibleArmyGuid == id) != (marked ? 1 : 0))
                return false;
            var members = a.Units.Select(u => u.UnitGuid).ToHashSet();
            return !side.OwnSquadrons.Any(s => s?.Units == null ||
                s.Units.Any(u => u?.UnitGuid is not >0 || members.Contains(u.UnitGuid)));
        }

        // Keep the exact renderer's MP and other observations. Do not insert
        // anything into the March line or the final own-order summary.
        if (!Clear(before,first,true) || !Clear(after,last,false) ||
            TryVerifyMilitaryDiff(march.Viewer,cmd,ticket,before,after,cmd.Parameters,cmd.ActionType,march.Width)
                is not { VerifiedOk:true } replay || replay.Feedback != lead) return lead;
        return lead + FormattableString.Invariant($" At F{after.Meta.SandboxFrame} your roster shows IsRetreating=true and GoTo active. No army flag on the reported tile. Recheck map_hex(x={last.Column},y={last.Row}) before targeting.") +
            " Next turn check position and continue_routes in view_panel(tab=\"military\"). DestinationTurn alone cannot confirm progress.";
    }
}
