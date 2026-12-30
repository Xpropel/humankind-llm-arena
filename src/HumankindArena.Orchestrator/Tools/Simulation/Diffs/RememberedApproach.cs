using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // A remembered target can already be the army's destination before this order.
    // Report only the two readings. Neither the cause of the move nor the unseen site is known.
    private static string? RememberedApproach(GameActionCommandDto cmd, GameActionResultDto ticket,
        EmpireCompleteHumanView before, EmpireCompleteHumanView after, ulong army, int site)
    {
        if (cmd.ActionType != "goto_and_settle" || !cmd.Parameters.ContainsKey(SettlementCursorBinding.Evidence) ||
            !BoundNativeChange(cmd, ticket, "OrderGoToAndSettle", before, after) || !ConsistentNativeResult(ticket) ||
            !IdentifiedObservation(before) || !IdentifiedObservation(after) ||
            !SettlementCursorBinding.Bound(before, cmd.Parameters) ||
            cmd.Parameters["convertIntoCity"] != "false" || !string.IsNullOrEmpty(ticket.PathResultStatus))
            return null;

        var a = before.Meta;
        var b = after.Meta;
        if (a.BridgeVersion != ArenaRelease.Current || a.IsAlive != true || b.IsAlive != true ||
            a.EmpireGuid is not > 0 || a.EmpireGuid != b.EmpireGuid || a.Turn < 1 || a.Turn != b.Turn || a.EmpireIndex != b.EmpireIndex ||
            a.GameId != b.GameId || a.LoadId != b.LoadId || a.WorldWidth != b.WorldWidth ||
            a.WorldHeight != b.WorldHeight || a.WorldWrap != b.WorldWrap ||
            a.NumberOfMajorEmpires != b.NumberOfMajorEmpires || a.EmpireIndex < 0 ||
            a.EmpireIndex >= a.NumberOfMajorEmpires || a.SeatObservationSequence is not > 0 ||
            !(b.SeatObservationSequence > a.SeatObservationSequence) ||
            a.CapturedAtUtc == default || b.CapturedAtUtc <= a.CapturedAtUtc ||
            SettlementCursorBinding.Read(cmd.Parameters, a.EmpireIndex, a.GameId, a.LoadId, a.Turn) is not {} input ||
            input.FromFrame != a.SandboxFrame || input.Formation != army ||
            SettlementCursorBinding.Actor(after, army, site) is not {} output ||
            !input.Units.SequenceEqual(output.Units) || input.Tile == output.Tile ||
            before.Settlements.Any(s => s.TileIndex == site) || after.Settlements.Any(s => s.TileIndex == site))
            return null;

        bool Readable(EmpireCompleteHumanView v, ArmyCompleteState u, int tile) =>
            u.TileIndex == tile && u.Column == tile % a.WorldWidth && u.Row == tile / a.WorldWidth &&
            u.UnitsTotalCount == input.Units.Length && u.IsLocked == false && u.IsAutoExplore == false &&
            u.State == "Idle" && u.IsRetreating == false &&
            FieldIdentity.Visible(v, tile)?.VisibleArmyGuid == army;

        if (FieldIdentity.Army(before, army) is not {} old || !Readable(before, old, input.Tile) ||
            FieldIdentity.Army(after, army) is not {} now || !Readable(after, now, output.Tile) ||
            old.OwnCondition is not { HasGoToAction: true, CanFurtherGoToAction: true } ||
            old.GoToDestinationTileIndex != site || old.GoToDestinationTurn is not >= 0 ||
            now.OwnCondition is not { HasGoToAction: false, CanFurtherGoToAction: false } ||
            now.GoToDestinationTileIndex != null || now.GoToDestinationTurn != null) return null;

        return FormattableString.Invariant($"Army {army} was at ({old.Column},{old.Row}), now ({now.Column},{now.Row}). Its previous destination ({site % a.WorldWidth},{site / a.WorldWidth}) is no longer listed. Settlement unconfirmed. Check your army and sites before another order.");
    }
}
