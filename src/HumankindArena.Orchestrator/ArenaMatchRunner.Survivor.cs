using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public sealed partial class ArenaMatchRunner
{
    // Created only after a completed turn. Following is the original metric clock,
    // even when two later controller observations confirm the last living seat.
    internal sealed record SurvivorWindow(GameOverviewDto Played, GameOverviewDto Following, int[] Controllers);

    internal static string? SoleSurvivorReason(ArenaMatchConfig cfg, Handoff prep, SurvivorWindow prior,
        GameOverviewDto initial, GameOverviewDto compact, SeatOpening opening, IReadOnlyCollection<int> assigned)
    {
        if (!cfg.PauseOnSoleSurvivor || !cfg.RequireModelDecisions || cfg.ResumeOnOfficialDeepSeek ||
            !cfg.EnableTacticalBattles || ReplyAllowance(cfg) <= 0 || cfg.MaxTurns == int.MaxValue ||
            string.IsNullOrWhiteSpace(prep.Id) || opening.Game is not { Turn: int turn } full ||
            turn <= prep.Turn || turn > cfg.MaxTurns || full.NumberOfMajorEmpires is not int n ||
            n is < 2 or > 10 || n != cfg.EmpireCount || opening.Living is not [{ IsAlive: true } seat] ||
            opening.Authority is not { SnapshotReadable: true, AllLlmEmpiresReady: false } register ||
            !string.IsNullOrEmpty(register.SnapshotUnavailableReason) || !ControlsIntact(register, cfg))
            return null;

        int id = seat.EmpireIndex;
        var all = Enumerable.Range(0, n);
        int[] controllers = prior.Controllers;
        if ((cfg.PlayerSeats != null && !cfg.PlayerSeats.Order().SequenceEqual(all)) ||
            !controllers.SequenceEqual(assigned) || !controllers.Contains(id) ||
            register.Config.LlmControlledEmpireIndices == null || register.Empires == null ||
            register.Empires.Any(row => row == null))
            return null;

        // The controller and barrier APIs validate explicit life flags on the wire.
        // No inference from cities, surrender, vassal status, score or an observer map.
        bool Held(GameOverviewDto g) =>
            g.IsInGame && g.PluginVersion == ArenaRelease.Current && g.Spectator?.AllAiAutoPlay == true &&
            g.EndGameStatus is ("NotEnded" or "LastTurn") && g.FinalScoreboard == null &&
            g.CurrentSandboxState != "SandboxState_GameOver" &&
            ScenarioOutcome.AtBoundary(g.Session, prep, cfg.MaxTurns + 1, false);

        var played = prior.Played;
        var next = prior.Following;
        if (!Held(played) || !Held(next) || !Held(initial) || !Held(compact) || !Held(full) ||
            played.Turn != turn - 1 || played.GameId != next.GameId || played.LoadId != next.LoadId ||
            played.WorldWidth != next.WorldWidth || played.WorldHeight != next.WorldHeight ||
            played.WorldWrap != next.WorldWrap || played.WorldSeed != next.WorldSeed ||
            !SpectatorWindow(played, next, out _) || !OrderedPublications(next, initial) ||
            !OrderedPublications(initial, compact) || !OrderedPublications(compact, full) ||
            compact.CapturedAtUtc >= full.CapturedAtUtc || full.CurrentSandboxState != "SandboxState_TurnMain")
            return null;

        // An implicit all-seat handoff can omit only seats already out before
        // the played turn. Do not substitute the surviving controller count.
        if (played.MajorEmpires.Any(row => row.IsAlive && !controllers.Contains(row.EmpireIndex)) ||
            compact.MajorEmpires.Any(row => row.IsAlive != (row.EmpireIndex == id)) ||
            full.MajorEmpires.Any(row => row.IsAlive != (row.EmpireIndex == id)) ||
            !TrialReplies.RosterMatches(full, register, cfg, controllers, [id]) ||
            full.MajorEmpires.Single(row => row.EmpireIndex == id).IsReady != false ||
            register.Empires.Single(row => row.EmpireIndex == id) is not
                { IsEngineReady: false, HasSubmittedEndTurnForCurrentTurn: false })
            return null;

        if (opening.Views.Count != 1 || !opening.Views.TryGetValue(id, out var player) ||
            !PlayerFrameBatch.SameCapture(full, [id], opening.Views.Values) ||
            player?.Meta is not { IsAlive: true, IsReady: false, WorldSeed: null } meta ||
            meta.NumberOfMajorEmpires != n || meta.BridgeVersion != full.PluginVersion ||
            !meta.CapturedAtUtc.EqualsExact(full.CapturedAtUtc) || meta.WorldWrap != full.WorldWrap ||
            meta.SandboxStateName != full.CurrentSandboxState || player.UnavailableSections is not { Count: 0 } ||
            meta.GlobalEndGameStatus != full.EndGameStatus || meta.EndGame is not { } end ||
            end.EndGameStatus != full.EndGameStatus || end.IsInPostEndGame == true || end.FinalRankingsAvailable ||
            end.RankedEmpires is not { Count: 0 } || end.FinalRankedEmpireIndexes is not { Count: 0 })
            return null;

        // Keep the checkpoint wire shape, journal hashes and native outcome unchanged.
        return FormattableString.Invariant(
            $"Paused before T{turn}. Sole living major E{id} of {n} at F{compact.SandboxFrame} ({compact.CapturedAtUtc:O}) and F{full.SandboxFrame} ({full.CapturedAtUtc:O}), barrier F{register.SandboxFrame}. No victory recorded.");
    }
}
