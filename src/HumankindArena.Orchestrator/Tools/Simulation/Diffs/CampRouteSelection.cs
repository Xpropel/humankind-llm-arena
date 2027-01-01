using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Only the plain, visible move-and-found selection. Never interpret a free-form
    // path error, a remembered site, an order with overrides or another actor's receipt.
    private static (ArmyCompleteState Army, HexTileCompleteState Site, int Limit, HashSet<ulong> Members)?
        VisibleCampSelection(GameActionCommandDto cmd, GameActionResultDto ticket, EmpireCompleteHumanView view)
    {
        var m = view.Meta;
        var culture = CultureInfo.InvariantCulture;
        if (cmd.ActionType != "goto_and_settle" || string.IsNullOrWhiteSpace(cmd.ActionId) ||
            ticket.ActionId != cmd.ActionId || ticket.ActionType != cmd.ActionType || ticket.IsTimeout ||
            ticket is not { FailureCode: null, EngineFailureFlags: null, ValidationFrame: null,
                ValidationStatus: null, ValidationReadings: null, SubmittedTargetTile: null,
                SubmittedTargetKind: null, SubmittedVisibleSettlement: null, EngagementReceipt: null } ||
            cmd.Parameters is not { Count: 4 } p ||
            p.Keys.Any(k => k is not ("armyGuid" or "tileIndex" or "maxTurns" or "convertIntoCity")) ||
            p["convertIntoCity"] != "false" ||
            !ulong.TryParse(p["armyGuid"], NumberStyles.None, culture, out var id) || id.ToString(culture) != p["armyGuid"] ||
            !int.TryParse(p["tileIndex"], NumberStyles.None, culture, out var tile) || tile.ToString(culture) != p["tileIndex"] ||
            !int.TryParse(p["maxTurns"], NumberStyles.None, culture, out var limit) || limit < 1 ||
            limit.ToString(culture) != p["maxTurns"] ||
            m.BridgeVersion != ArenaRelease.Current || !m.IsAlive || m.WorldSeed != null || m.EmpireGuid == 0 ||
            m.EmpireIndex < 0 || m.EmpireIndex >= m.NumberOfMajorEmpires || m.Turn < 1 ||
            m.SeatObservationSequence is not > 0 || m.CapturedAtUtc == default || m.CapturedAtUtc.Offset != TimeSpan.Zero ||
            !IdentifiedObservation(view) || view.UnavailableSections is not { Count: 0 } ||
            FieldIdentity.Army(view, id) is not { IsAutoExplore: false, ViewerBattleSlot: null, NativeBattleIndex: null } actor ||
            actor.TileIndex == tile || !MovementCellsMatch(m, m, actor, actor, tile) ||
            !RouteDisclosure.CurrentCell(view, tile) || FieldIdentity.Visible(view, tile) is not {} site ||
            FreeRouteRoster(view, actor) is not {} members || !ClearTransitCell(view, actor, false) ||
            actor.TerritoryIndex < 0 || FieldIdentity.Visible(view, actor.TileIndex)?.TerritoryIndex != actor.TerritoryIndex ||
            view.Map.ExploredHexTiles.Count(h => h.Column == site.Column && h.Row == site.Row) != 1 ||
            view.Map.ExploredHexTiles.Count(h => h.Column == actor.Column && h.Row == actor.Row) != 1)
            return null;
        return (actor, site, limit, members);
    }

    // A bridge-side search can end before an order exists. Bind the input only,
    // before the failure refresh. The route to a visible endpoint may still be unknown.
    private static string? UnpostedCampSearch(GameActionCommandDto cmd, GameActionResultDto ticket,
        EmpireCompleteHumanView input)
    {
        if (ticket is not { Succeeded: false, OutcomeKind: OrderOutcomeKind.Failed, OrderType: "",
                OrderResponse: "PlayerPathUnavailable", PostOrderResponse: null, PostOrderResponseValue: null,
                PathResultStatus: null } || VisibleCampSelection(cmd, ticket, input) is not {} read)
            return null;
        var site = read.Site;
        string line = FormattableString.Invariant($"No order sent. Input F{input.Meta.SandboxFrame} army {read.Army.ArmyGuid}, tile {site.TileIndex} ({site.Column},{site.Row}), maxTurns={read.Limit}. No route verdict shown.");
        const string hint = " map_route previews movement only.";
        return line.Length + hint.Length + "ERROR [PlayerPathUnavailable] ".Length <= 180 ? line + hint : line;
    }

    // The same GoTo can predate the accepted order. Only compare the two endpoints.
    // Neither the destination nor its estimate identifies a queued founding step.
    private static string? ExistingCampDestination(GameActionCommandDto cmd, GameActionResultDto ticket,
        EmpireCompleteHumanView before, EmpireCompleteHumanView after)
    {
        var a = before.Meta;
        var b = after.Meta;
        if (ticket is not { OutcomeKind: OrderOutcomeKind.PendingOrUnverified, PathResultStatus: "Success" or null } ||
            !BoundNativeChange(cmd, ticket, "OrderGoToAndSettle", before, after) || !ConsistentNativeResult(ticket) ||
            a.EmpireGuid != b.EmpireGuid || a.NumberOfMajorEmpires != b.NumberOfMajorEmpires ||
            !(b.SeatObservationSequence > a.SeatObservationSequence) || b.CapturedAtUtc <= a.CapturedAtUtc ||
            VisibleCampSelection(cmd, ticket, before) is not {} first ||
            first.Army.GoToDestinationTileIndex != first.Site.TileIndex ||
            first.Army.GoToDestinationTurn is not (>= 0 and < int.MaxValue) ||
            first.Army.OwnCondition.HasGoToAction != true ||
            VisibleCampSelection(cmd, ticket, after) is not {} last ||
            last.Army.GoToDestinationTileIndex != first.Site.TileIndex ||
            last.Army.GoToDestinationTurn != first.Army.GoToDestinationTurn || last.Army.OwnCondition.HasGoToAction != true ||
            last.Army.TileIndex != first.Army.TileIndex || last.Army.TerritoryIndex != first.Army.TerritoryIndex ||
            !first.Members.SetEquals(last.Members) ||
            first.Site.TerritoryIndex != last.Site.TerritoryIndex ||
            !Unclaimed(before, first.Site) || !Unclaimed(after, last.Site))
            return null;

        var army = first.Army;
        var site = first.Site;
        // A valid receipt can omit the path result. Use only the two visible endpoints
        // and the matching own roster. Never infer a new route or a queued camp.
        if (ticket.PathResultStatus is null)
        {
            if (army.OwnCondition.CanFurtherGoToAction != false || last.Army.OwnCondition.CanFurtherGoToAction != false ||
                !FoundingMovement.ExhaustedOnBothReads(before, after, army.ArmyGuid, army.TileIndex))
                return null;
            return FormattableString.Invariant($"Accepted. Army {army.ArmyGuid} already had GoTo ({site.Column},{site.Row}). 0 MP on both reads. Camp queue unconfirmed. Recheck first.");
        }

        // The opening reminder also counts the tool scope against its 180-character budget.
        // Put the disposition first, then the selection, then optional position clocks.
        string line = FormattableString.Invariant($"Accepted. Founding unconfirmed. Do not resend. Army {army.ArmyGuid}, same destination {site.TileIndex} ({site.Column},{site.Row}). Input maxTurns={first.Limit}.");
        string position = FormattableString.Invariant($" At ({army.Column},{army.Row}) on F{a.SandboxFrame} and F{b.SandboxFrame}.");
        return line.Length + position.Length + "WARNING [PendingOrUnverified] ".Length <= 180 ? line + position : line;

        static bool Unclaimed(EmpireCompleteHumanView view, HexTileCompleteState site) =>
            site.TerritoryIndex >= 0 && view.Map.ExploredTerritories is {} areas &&
            areas.Where(t => t?.TerritoryIndex == site.TerritoryIndex).Take(2).ToArray() is
                [{ Claimed: false, OwnerEmpireIndex: -1, IsOwnedByCity: false, SettlementGuid: 0,
                    SettlementCenterTileIndex: -1, AdminCenterTileIndex: -1 } land] &&
            string.IsNullOrEmpty(land.SettlementName) && string.IsNullOrEmpty(land.SettlementStatus) &&
            view.Settlements.All(s => s.TileIndex != site.TileIndex && s.MainTerritoryIndex != site.TerritoryIndex &&
                s.AttachedTerritoryIndices?.Contains(site.TerritoryIndex) == false);
    }
}
