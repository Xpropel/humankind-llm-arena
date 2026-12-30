using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Pending only. These are two player observations, never a reconstructed path,
    // a reason for stopping, or confirmation that a camp order is still queued.
    private static string? CampStride(GameActionCommandDto cmd, GameActionResultDto ticket,
        EmpireCompleteHumanView before, EmpireCompleteHumanView after)
    {
        var a = before.Meta;
        var b = after.Meta;
        if (ticket is not { OutcomeKind: OrderOutcomeKind.PendingOrUnverified, PathResultStatus: null or "Success",
                ObservedEndRound: null, ObservedEndDeployment: null, ObservedTargetDeath: null,
                ObservedTargetImpact: null, ObservedBattleMove: null, ObservedWallBreach: null,
                ObservedPingAcknowledgement: null, ObservedAirReport: null, ObservedBuyout: null,
                ObservedDisband: null, ObservedLicenseChange: null } ||
            !BoundNativeChange(cmd, ticket, "OrderGoToAndSettle", before, after) || !ConsistentNativeResult(ticket) ||
            a.EmpireGuid != b.EmpireGuid || a.NumberOfMajorEmpires != b.NumberOfMajorEmpires ||
            a.IsReady != false || b.IsReady != false || a.ObservationSequence is not > 0 ||
            !(b.ObservationSequence > a.ObservationSequence) || !(b.SeatObservationSequence > a.SeatObservationSequence) ||
            b.CapturedAtUtc <= a.CapturedAtUtc ||
            VisibleCampSelection(cmd, ticket, before) is not {} first ||
            VisibleCampSelection(cmd, ticket, after) is not {} last ||
            first.Site.TerritoryIndex != last.Site.TerritoryIndex || !first.Members.SetEquals(last.Members) ||
            !Unclaimed(before, first.Site) || !Unclaimed(after, last.Site)) return null;

        var old = first.Army;
        var now = last.Army;
        if (!NoRoute(old) || !NoRoute(now) || old.TileIndex == now.TileIndex ||
            old.MovementSpeed != now.MovementSpeed || CityReadings.Value(null, old.MovementSpeed) is not decimal speed ||
            speed <= 0 || speed > int.MaxValue || (float)speed != old.MovementSpeed) return null;

        // VisibleCampSelection has already verified each roster and excluded
        // conflicting markers, battle participation and ambiguous member IDs.
        decimal prior = 1, left = 1;
        foreach (var unit in old.Units)
        {
            var next = now.Units.FirstOrDefault(u => u.UnitGuid == unit.UnitGuid);
            if (next == null || string.IsNullOrWhiteSpace(unit.DefinitionName) ||
                unit.DefinitionName != next.DefinitionName ||
                unit.HealthRatio is not (> 0 and <= 1) || unit.HealthRatio != next.HealthRatio ||
                unit.MovementRatioExact is not decimal start || start is <= 0 or > 1 ||
                next.MovementRatioExact is not decimal end || end < 0 || end > start ||
                unit.MovementRatio != (float)start || next.MovementRatio != (float)end) return null;
            prior = Math.Min(prior, start);
            left = Math.Min(left, end);
        }
        if (left >= prior || left * speed >= prior * speed) return null;

        string Position(int frame, ArmyCompleteState army, decimal ratio) =>
            FormattableString.Invariant($"F{frame} ({army.Column},{army.Row}) MP {Number(ratio * speed)}/{Number(speed)}");
        static string Number(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);
        string text = FormattableString.Invariant($"Accepted. Army {old.ArmyGuid} {Position(a.SandboxFrame, old, prior)}") +
            $" -> {Position(b.SandboxFrame, now, left)}. No GoTo shown. " +
            FormattableString.Invariant($"Outpost ({first.Site.Column},{first.Site.Row}) unconfirmed. Recheck army and site first.");
        return "WARNING [PendingOrUnverified] ".Length + text.Length <= 180 ? text : null;

        static bool NoRoute(ArmyCompleteState army) =>
            army.OwnCondition is { HasGoToAction: false, CanFurtherGoToAction: false } &&
            army.GoToDestinationTileIndex == null && army.GoToDestinationTurn == null &&
            string.IsNullOrEmpty(army.OwnCondition.BattleRole) && string.IsNullOrEmpty(army.ActiveOvertimeAction);

        static bool Unclaimed(EmpireCompleteHumanView v, HexTileCompleteState site) =>
            site.TerritoryIndex >= 0 && site.VisibleArmyGuid == 0 && site.VisibleDistrictGuid is not > 0 &&
            string.IsNullOrEmpty(site.DistrictName) &&
            v.Military.OwnArmies.All(u => u.TileIndex != site.TileIndex) &&
            v.Military.VisibleForeignArmies.All(u => u.TileIndex != site.TileIndex) &&
            v.Map.ExploredTerritories is {} areas &&
            areas.Where(t => t?.TerritoryIndex == site.TerritoryIndex).Take(2).ToArray() is
                [{ Claimed: false, OwnerEmpireIndex: -1, IsOwnedByCity: false, SettlementGuid: 0,
                    SettlementCenterTileIndex: -1, AdminCenterTileIndex: -1 } land] &&
            string.IsNullOrEmpty(land.SettlementName) && string.IsNullOrEmpty(land.SettlementStatus) &&
            v.Settlements.All(s => s.TileIndex != site.TileIndex && s.MainTerritoryIndex != site.TerritoryIndex &&
                s.AttachedTerritoryIndices?.Contains(site.TerritoryIndex) == false);
    }
}
