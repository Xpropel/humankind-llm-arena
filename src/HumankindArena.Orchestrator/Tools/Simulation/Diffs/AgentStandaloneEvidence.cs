using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static string? StandaloneAgentNativeOrder(string? actionType) =>
        (actionType ?? string.Empty).ToLowerInvariant() switch
        {
            "watch_city" => "OrderWatchCity",
            "manipulate_city" => "OrderManipulateCity",
            "disrupt_district" => "OrderDisruptDistrict",
            "exploit_district" => "OrderExploitDistrict",
            "steal_trade" => "OrderStealTrade",
            _ => null
        };

    /// <summary>
    /// Strict 3-state diff verifier for the 5 standalone agent orders:
    /// watch_city, manipulate_city, disrupt_district, exploit_district, and steal_trade.
    /// Mirrors ArmyCursorEvidence semantics: requires BoundNativeChange (OrderResponse=Valid,
    /// PostOrderResponse=Valid, exact OrderType/ActionId, newer complete frame), strict seat-owned
    /// army roster matching, and exact 0->1 (start) or 1->0 (stop) operation state transition.
    /// Never returns fake Applied on missing, ambiguous, duplicate, or stale diffs.
    /// </summary>
    private static (OrderOutcomeKind Outcome, string Feedback)? AgentStandaloneEvidence(
        int empireIndex,
        GameActionCommandDto cmd,
        GameActionResultDto ticket,
        EmpireCompleteHumanView before,
        EmpireCompleteHumanView after)
    {
        string op = (cmd?.ActionType ?? string.Empty).ToLowerInvariant();
        string? expectedOrder = StandaloneAgentNativeOrder(op);
        if (expectedOrder == null)
            return null;

        if (IsTimeoutResult(ticket))
            return (OrderOutcomeKind.PendingOrUnverified, FormatTimeoutPending(cmd!, ticket));
        if (!ticket.Succeeded)
            return (OrderOutcomeKind.Failed, FormatHardFailure(cmd!, ticket));

        var pending = (OrderOutcomeKind.PendingOrUnverified,
            $"PENDING [Unverified]: `{op}` has no matching verified operation state change on a newer complete frame. Check your military operations panel before retrying.");

        if (!PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion) ||
            !BoundNativeChange(cmd!, ticket, expectedOrder, before, after) ||
            empireIndex < 0 ||
            before.Meta.EmpireIndex != empireIndex ||
            after.Meta.EmpireIndex != empireIndex ||
            !after.Meta.IsAlive)
        {
            return pending;
        }

        var p = cmd!.Parameters;
        if (p == null ||
            FieldOperationRules.Check(before, op, p) != null ||
            !ulong.TryParse(p.GetValueOrDefault("armyGuid"), NumberStyles.None, CultureInfo.InvariantCulture, out ulong armyGuid) ||
            armyGuid == 0 ||
            !int.TryParse(p.GetValueOrDefault("tileIndex"), NumberStyles.None, CultureInfo.InvariantCulture, out int tileIndex) ||
            tileIndex < 0 ||
            !bool.TryParse(p.GetValueOrDefault("stop"), out bool stop))
        {
            return pending;
        }

        if (!HasValidOwnArmyTable(before, empireIndex) || !HasValidOwnArmyTable(after, empireIndex))
            return pending;

        var oldArmy = FieldOperationRules.Army(before, armyGuid);
        var newArmy = FieldOperationRules.Army(after, armyGuid);
        if (oldArmy == null || newArmy == null ||
            oldArmy.OwnerEmpireIndex != empireIndex || newArmy.OwnerEmpireIndex != empireIndex ||
            !SameVerifiedArmyUnits(oldArmy, newArmy) ||
            newArmy.TileIndex != tileIndex ||
            (stop && oldArmy.TileIndex != tileIndex))
        {
            return pending;
        }

        if (op == "steal_trade")
        {
            if (before.Military.ActiveTradeThefts == null || after.Military.ActiveTradeThefts == null)
                return pending;

            bool beforeStateValid = string.IsNullOrWhiteSpace(oldArmy.State) ||
                string.Equals(oldArmy.State, "StealingTrade", StringComparison.Ordinal);
            bool afterStateValid = string.IsNullOrWhiteSpace(newArmy.State) ||
                string.Equals(newArmy.State, "StealingTrade", StringComparison.Ordinal);
            if (!stop)
            {
                // Live snapshots report explicit State; reject conflicting non-StealingTrade states and already-stealing starts.
                if (string.Equals(oldArmy.State, "StealingTrade", StringComparison.Ordinal) ||
                    (!string.IsNullOrWhiteSpace(oldArmy.State) && !string.Equals(newArmy.State, "StealingTrade", StringComparison.Ordinal)) ||
                    !afterStateValid)
                {
                    return pending;
                }
            }
            else
            {
                // On stop, reject armies not previously stealing (when State is populated) or still reporting StealingTrade.
                if (!beforeStateValid ||
                    string.Equals(newArmy.State, "StealingTrade", StringComparison.Ordinal) ||
                    (!string.IsNullOrWhiteSpace(newArmy.State) && !string.Equals(oldArmy.State, "StealingTrade", StringComparison.Ordinal)))
                {
                    return pending;
                }
            }

            int? beforeCount = CountActiveTradeTheft(before, empireIndex, armyGuid, tileIndex);
            int? afterCount = CountActiveTradeTheft(after, empireIndex, armyGuid, tileIndex);
            if (!stop && beforeCount == 0 && afterCount == 1)
            {
                return (OrderOutcomeKind.Applied,
                    $"Verified `{op}` (`{expectedOrder}`) for Army `{armyGuid}` at tile `{tileIndex}`. Observed new active trade theft operation.");
            }
            if (stop && beforeCount == 1 && afterCount == 0)
            {
                return (OrderOutcomeKind.Applied,
                    $"Verified stop `{op}` (`{expectedOrder}`) for Army `{armyGuid}` at tile `{tileIndex}`. Observed active trade theft stopped.");
            }
            return pending;
        }

        string expectedType = FieldOperationRules.Tag(op);
        if (string.IsNullOrEmpty(expectedType) ||
            before.Military.ActiveInfiltrations == null ||
            after.Military.ActiveInfiltrations == null)
        {
            return pending;
        }

        int priorActive = CountActiveInfiltration(before, empireIndex, armyGuid, tileIndex, expectedType);
        int nextActive = CountActiveInfiltration(after, empireIndex, armyGuid, tileIndex, expectedType);
        bool nextFinished = HasFinishedInfiltration(after, empireIndex, armyGuid, tileIndex, expectedType);
        if (!stop && priorActive == 0 && nextActive == 1)
        {
            return (OrderOutcomeKind.Applied,
                $"Verified `{op}` (`{expectedOrder}`) for Army `{armyGuid}` at tile `{tileIndex}`. Observed new active `{expectedType}` operation.");
        }
        if (stop && priorActive == 1 && nextActive == 0 && !nextFinished)
        {
            return (OrderOutcomeKind.Applied,
                $"Verified stop `{op}` (`{expectedOrder}`) for Army `{armyGuid}` at tile `{tileIndex}`. Observed `{expectedType}` operation stopped.");
        }

        return pending;
    }

    private static bool HasValidOwnArmyTable(EmpireCompleteHumanView view, int seat)
    {
        var owned = view.Military?.OwnArmies;
        if (owned == null)
            return false;

        var seenArmies = new HashSet<ulong>();
        var seenUnits = new HashSet<ulong>();
        foreach (var army in owned)
        {
            if (army == null || army.OwnerEmpireIndex != seat || army.ArmyGuid == 0 ||
                !seenArmies.Add(army.ArmyGuid) || army.Units == null ||
                army.Units.Count != army.UnitsTotalCount)
            {
                return false;
            }
            foreach (var unit in army.Units)
            {
                if (unit?.UnitGuid is not ulong uid || uid == 0 || !seenUnits.Add(uid))
                    return false;
            }
        }
        return true;
    }

    private static bool SameVerifiedArmyUnits(ArmyCompleteState beforeArmy, ArmyCompleteState afterArmy)
    {
        if (beforeArmy.Units == null || afterArmy.Units == null ||
            beforeArmy.Units.Count != beforeArmy.UnitsTotalCount ||
            afterArmy.Units.Count != afterArmy.UnitsTotalCount ||
            beforeArmy.Units.Count != afterArmy.Units.Count)
        {
            return false;
        }
        var oldIds = new List<ulong>(beforeArmy.Units.Count);
        foreach (var u in beforeArmy.Units)
        {
            if (u != null && u.UnitGuid is ulong bUid && bUid > 0UL)
                oldIds.Add(bUid);
            else
                return false;
        }
        var newIds = new List<ulong>(afterArmy.Units.Count);
        foreach (var u in afterArmy.Units)
        {
            if (u != null && u.UnitGuid is ulong aUid && aUid > 0UL)
                newIds.Add(aUid);
            else
                return false;
        }
        oldIds.Sort();
        newIds.Sort();
        return oldIds.SequenceEqual(newIds);
    }

    internal static int? CountActiveTradeTheft(EmpireCompleteHumanView view, int seat, ulong armyGuid, int tile)
    {
        if (armyGuid == 0 || view.Military?.OwnArmies == null || view.Military.ActiveTradeThefts == null)
            return null;
        var ownAtTile = view.Military.OwnArmies
            .Where(a => a != null && a.OwnerEmpireIndex == seat && a.TileIndex == tile)
            .Take(2)
            .ToArray();
        bool uniqueLegacyOccupancy = ownAtTile.Length == 1 && ownAtTile[0].ArmyGuid == armyGuid;
        int count = 0;
        foreach (var x in view.Military.ActiveTradeThefts)
        {
            if (x == null ||
                x.StealerEmpireIndex != seat ||
                x.TileIndex != tile ||
                !x.AllocationVerified ||
                !(x.IsStealing || x.SetupRemainingTurns > 0))
            {
                continue;
            }
            if (x.ArmyGuid.HasValue)
            {
                // Direct ArmyGuid binding: fail closed on corrupt 0, ignore unrelated army at the same tile.
                if (x.ArmyGuid.Value == 0UL)
                    return null;
                if (x.ArmyGuid.Value == armyGuid)
                    count++;
                continue;
            }
            // Explicit legacy compatibility for pre-ArmyGuid snapshots: require unique own-army occupancy at tile.
            if (!uniqueLegacyOccupancy)
                return null;
            count++;
        }
        return count;
    }

    private static int CountActiveInfiltration(
        EmpireCompleteHumanView view, int seat, ulong armyGuid, int tile, string expectedType) =>
        view.Military.ActiveInfiltrations.Count(x =>
            x != null &&
            x.ArmyEmpireIndex == seat &&
            x.ArmyGuid == armyGuid &&
            x.TileIndex == tile &&
            string.Equals(x.InfiltrationType, expectedType, StringComparison.Ordinal) &&
            !x.IsFinished);

    private static bool HasFinishedInfiltration(
        EmpireCompleteHumanView view, int seat, ulong armyGuid, int tile, string expectedType) =>
        view.Military.ActiveInfiltrations.Any(x =>
            x != null &&
            x.ArmyEmpireIndex == seat &&
            x.ArmyGuid == armyGuid &&
            x.TileIndex == tile &&
            string.Equals(x.InfiltrationType, expectedType, StringComparison.Ordinal) &&
            x.IsFinished);
}
