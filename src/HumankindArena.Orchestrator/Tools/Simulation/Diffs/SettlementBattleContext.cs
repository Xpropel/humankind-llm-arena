using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // A queue failure identifies a row, not the battle that caused it. Only a currently
    // visible intersection with the selected row or center can name a nearby arena.
    private static string QueueBattleLocation(EmpireCompleteHumanView view, SettlementCompleteState city,
        QueuedConstructionDto row)
    {
        const string unknown = "No arena overlap verified.";
        if (view.Military?.ActiveBattles is not { Count: > 0 } battles || battles.Any(b => b == null))
            return unknown;
        // Old recordings can name a single listed battle but lack a viewer-local arena.
        if (!PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))
            return battles is [{ IsFinished: false, BattleGuid: > 0 } only]
                ? $"Listed battleId={only.BattleGuid}. {unknown}" : unknown;

        var m = view.Meta;
        if (m.BridgeVersion != ArenaRelease.Current || !m.IsAlive || m.WorldSeed != null || m.EmpireGuid == 0 ||
            m.EmpireIndex < 0 || m.EmpireIndex >= m.NumberOfMajorEmpires || m.Turn < 1 ||
            m.CapturedAtUtc == default || m.SeatObservationSequence is not > 0 || !IdentifiedObservation(view) ||
            view.UnavailableSections is not { Count: 0 } || row.QueueIndex != 0 || row.ConstructionId == 0 ||
            !ReferenceEquals(city.ConstructionQueue[0], row) || !SiteObservation(view, city) ||
            row.FailureFlags?.Split('|', ',', ' ').Contains("ConstructionInsideBattle") != true)
            return unknown;

        bool target = row.TargetTileIndex >= 0 && row.TargetColumn == row.TargetTileIndex % m.WorldWidth &&
            row.TargetRow == row.TargetTileIndex / m.WorldWidth && RouteDisclosure.CurrentCell(view, row.TargetTileIndex);
        string? location = null;
        foreach (var battle in battles)
        {
            if (!OwnArena(view, battle) || battle.ViewerTurn.VisibleArenaTiles is not { Count: > 0 } tiles)
                continue;
            bool InArena(int tile) => tiles.Count(i => i == tile) == 1 &&
                battle.ViewerTurn.BattleSightOnly?.Contains(tile) != true;
            string? part = target && InArena(row.TargetTileIndex) ? "Queue target" :
                InArena(city.TileIndex) ? "Settlement center" : null;
            if (part == null) continue;
            if (location != null) return unknown;
            location = FormattableString.Invariant($"{part} in visible arena of battleId={battle.BattleGuid}.");
        }
        return location ?? unknown;
    }

    private static bool OwnArena(EmpireCompleteHumanView view, BattleCompleteState b)
    {
        int seat = view.Meta.EmpireIndex;
        var battles = view.Military.ActiveBattles;
        return b.BattleGuid > 0 && !b.IsFinished && PublicBattleMarker.ActivePhase(b.BattleState) &&
            b.ViewerTurn is { OwnContenderVerified: true } t && t.EmpireIndex == seat && t.BattleState == b.BattleState &&
            (b.AttackerEmpireIndex != seat || t.ViewerRole == "Attacker" && t.OwnGroupRole == "Attacker") &&
            (b.DefenderEmpireIndex != seat || t.ViewerRole == "Defender" && t.OwnGroupRole == "Defender") &&
            TacticalGuard.Participant(b, seat) && ReferenceEquals(TacticalGuard.Find(view, b.BattleGuid), b) &&
            b.ViewerBattleSlot is int slot && slot >= 0 && slot < battles.Count && ReferenceEquals(battles[slot], b) &&
            battles.Count(other => other?.ViewerBattleSlot == slot) == 1;
    }

    // This is only a description of the last player observation after the normal arrival wait.
    // A battle does not explain the missing outpost, and a later site cannot prove this order built it.
    private static string? FoundingBattleNotice(GameActionCommandDto cmd, GameActionResultDto ticket,
        EmpireCompleteHumanView before, EmpireCompleteHumanView after, ArmyCompleteState first, int target)
    {
        var a = before.Meta;
        var b = after.Meta;
        ulong army = first.ArmyGuid;
        if (cmd.Parameters is not { Count: 4 } p || p.GetValueOrDefault("convertIntoCity") != "false" ||
            p.GetValueOrDefault("armyGuid") != army.ToString(CultureInfo.InvariantCulture) ||
            p.GetValueOrDefault("tileIndex") != target.ToString(CultureInfo.InvariantCulture) ||
            !int.TryParse(p.GetValueOrDefault("maxTurns"), NumberStyles.None, CultureInfo.InvariantCulture, out int n) || n <= 0 ||
            !BoundNativeChange(cmd, ticket, "OrderGoToAndSettle", before, after) || !ConsistentNativeResult(ticket) ||
            ticket.PathResultStatus != "Success" || a.BridgeVersion != ArenaRelease.Current ||
            !IdentifiedObservation(before) || !a.IsAlive || !b.IsAlive || a.WorldSeed != null || b.WorldSeed != null ||
            a.EmpireGuid == 0 || a.EmpireGuid != b.EmpireGuid || a.NumberOfMajorEmpires != b.NumberOfMajorEmpires ||
            a.EmpireIndex >= a.NumberOfMajorEmpires || a.Turn < 1 || a.SeatObservationSequence is not > 0 ||
            !(b.SeatObservationSequence > a.SeatObservationSequence) || a.CapturedAtUtc == default ||
            b.CapturedAtUtc <= a.CapturedAtUtc || first.TileIndex == target ||
            first is not { IsLocked: false, ViewerBattleSlot: null, OwnCondition.IsLockedByBattle: false } ||
            FieldIdentity.Army(after, army) is not { IsLocked: true, ViewerBattleSlot: int slot,
                OwnCondition: { IsLockedByBattle: true, BattleRole: "MainParticipant" } } last ||
            last.TileIndex != target || !MovementCellsMatch(a, b, first, last, target) ||
            !SameMovementRoster(first, last) || !Located(before, first) || !Located(after, last) ||
            !RouteDisclosure.CurrentCell(before, target) ||
            before.Settlements.Any(s => s.TileIndex == target) || after.Settlements.Any(s => s.TileIndex == target))
            return null;

        if (after.Military.ActiveBattles is not {} battles || slot < 0 || slot >= battles.Count ||
            battles[slot] is not { BattleState: "Confirmation" } battle || !OwnArena(after, battle) ||
            !ManualBattleWindow.Published(after, battle, b.EmpireIndex, a.GameId, a.LoadId, a.Turn) ||
            before.Military.ActiveBattles is not {} old || old.Any(x => x == null || x.BattleGuid == battle.BattleGuid ||
                !x.IsFinished && (x.AttackerMainArmyGuid == army || x.DefenderMainArmyGuid == army)) ||
            battles.Any(x => x == null || x != battle && (x.AttackerMainArmyGuid == army || x.DefenderMainArmyGuid == army)))
            return null;

        bool attacker = battle.AttackerEmpireIndex == b.EmpireIndex;
        if (attacker == (battle.DefenderEmpireIndex == b.EmpireIndex) ||
            (attacker ? battle.AttackerMainArmyGuid : battle.DefenderMainArmyGuid) != army ||
            (attacker ? battle.DefenderMainArmyGuid : battle.AttackerMainArmyGuid) == army ||
            (attacker ? battle.AttackerConfirmationReady : battle.DefenderConfirmationReady) != false)
            return null;

        return FormattableString.Invariant($"Order accepted. Army {army} at target ({last.Column},{last.Row}) in battle {battle.BattleGuid}. Settlement unconfirmed. Do not resend. Recheck the site after combat.");

        static bool Located(EmpireCompleteHumanView view, ArmyCompleteState actor) =>
            actor.OwnCondition?.OwnRosterVerified == true && actor.UnitsTotalCount == actor.Units.Count &&
            actor.Units.All(u => u.UnitGuid is ulong id && ViewerUnitFacts.TryLocate(view, id, out var owner, out _) &&
                owner == actor && view.Military.OwnSquadrons?.All(s => s?.Units?.All(x => x?.UnitGuid != id) == true) == true) &&
            RouteDisclosure.CurrentCell(view, actor.TileIndex) &&
            FieldIdentity.Visible(view, actor.TileIndex)?.VisibleArmyGuid == actor.ArmyGuid &&
            view.Map.ExploredHexTiles.Count(h => h.VisibilityState == "LiveVisible" && h.VisibleArmyGuid == actor.ArmyGuid) == 1;
    }
}
