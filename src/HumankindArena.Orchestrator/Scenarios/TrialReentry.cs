using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

// A full registration can include seats that were already out in a named save.
// The barrier owns the register. Only its living members receive player inputs.
internal sealed class TrialReentry
{
    private readonly int[] all, living;
    private readonly string id, game, load;
    private readonly int turn;

    private TrialReentry(ScenarioPlan plan, string id, string game, string load)
    {
        this.id = id;
        this.game = game;
        this.load = load;
        turn = plan.TargetTurn;
        all = Enumerable.Range(0, plan.SeatCount).ToArray();
        living = plan.Require.Where(r => r.Alive == true).Select(r => r.Seat).Order().ToArray();
    }

    internal static bool Declared(ScenarioPlan plan) =>
        plan.SeatCount is >= 3 and <= 10 && plan.NewGame == null &&
        ExperimentFiles.IsSource(plan.SourceTitle) && !plan.SourceTitle.Equals("quick-save", StringComparison.OrdinalIgnoreCase) &&
        plan.SourceTurn > 1 && plan.SourceTurn == plan.TargetTurn &&
        plan.BeforeHandoff is { Count: 0 } && plan.AtHandoff is { Count: 0 } && plan.Stocks is { Count: 0 } &&
        plan.Players?.Seats is { } seats && seats.Order().SequenceEqual(Enumerable.Range(0, plan.SeatCount)) &&
        plan.Require is { } rows && rows.Count == plan.SeatCount && rows.All(r => r?.Alive.HasValue == true) &&
        rows.Select(r => r.Seat).Order().SequenceEqual(Enumerable.Range(0, plan.SeatCount)) &&
        rows.Any(r => r.Alive == false) && rows.Count(r => r.Alive == true) >= 2;

    private static InvalidDataException Conflict() =>
        new("The complete registration, opening life declarations or held game changed. No new player call authorized.");

    // The operator report already records one explicit public life flag per seat.
    // Check them on both initial handoff and resume without changing the report schema.
    internal static TrialReentry? FromReport(ScenarioPlan plan, string id, string game, string load, JsonElement doc)
    {
        if (!Declared(plan)) return null;
        var roster = new TrialReentry(plan, id, game, load);
        if (!doc.TryGetProperty("Seats", out var rows) || rows.ValueKind != JsonValueKind.Array ||
            rows.GetArrayLength() != roster.all.Length) throw Conflict();
        var seen = new HashSet<int>();
        foreach (var row in rows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object ||
                !row.TryGetProperty("Seat", out var s) || s.ValueKind != JsonValueKind.Number ||
                !s.TryGetInt32(out int seat) || !roster.all.Contains(seat) || !seen.Add(seat) ||
                !row.TryGetProperty("Turn", out var t) || t.ValueKind != JsonValueKind.Number ||
                !t.TryGetInt32(out int stamp) || stamp != roster.turn ||
                !row.TryGetProperty("IsAlive", out var a) || a.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
                a.GetBoolean() != roster.living.Contains(seat)) throw Conflict();
        }
        return roster;
    }

    internal static async Task<TrialReentry?> BeforeClaimAsync(ScenarioPlan plan, ArenaMatchConfig cfg,
        GameOverviewDto current, string id, BridgeApiClient bridge, CancellationToken ct)
    {
        if (!Declared(plan))
        {
            var selected = cfg.SelectPlayerSeats(current);
            if (selected.Count == 0 || cfg.PlayerSeats != null && selected.Count != cfg.PlayerSeats.Length)
                throw new InvalidDataException("A requested player seat is no longer alive.");
            return null;
        }

        var roster = new TrialReentry(plan, id, current.GameId, current.LoadId);
        roster.RequirePolicy(cfg);
        roster.RequireEligible(current, true);
        if (cfg.ResumeOnOfficialDeepSeek || !ExperimentFiles.ValidId(id) || current.Session.PreparationStopTurn != -1)
            throw Conflict();

        // Confirm the full register before consuming a one-use claim. The prepared
        // hold may enable manual battles only when the player policy is installed.
        var barrier = await bridge.GetTurnBarrierStatusAsync(ct);
        if (!ScenarioRunner.BarrierMatches(barrier, current, roster.all) ||
            barrier.PreArmProof != null || barrier.SnapshotReadable != true || !string.IsNullOrEmpty(barrier.SnapshotUnavailableReason) ||
            barrier.Empires.Any(e => e.HasSubmittedEndTurnForCurrentTurn) ||
            !TrialReplies.RosterMatches(current, barrier, cfg, roster.all, roster.living)) throw Conflict();
        return roster;
    }

    private void RequirePolicy(ArenaMatchConfig cfg)
    {
        if (cfg.EmpireCount != all.Length || cfg.PlayerSeats == null || !cfg.PlayerSeats.Order().SequenceEqual(all) ||
            !cfg.RequireModelDecisions || !cfg.RequireManualBattles || !cfg.EnableTacticalBattles ||
            !cfg.PauseOnSoleSurvivor || cfg.MaxTurns < turn || cfg.MaxTurns == int.MaxValue ||
            ArenaMatchRunner.ReplyAllowance(cfg) <= 0) throw Conflict();
    }

    internal void RequireEligible(GameOverviewDto frame, bool opening)
    {
        ArenaMatchRunner.RequireCompleteRoster(frame, all.Length);
        if (string.IsNullOrWhiteSpace(game) || string.IsNullOrWhiteSpace(load) ||
            frame.GameId != game || frame.LoadId != load || frame.PluginVersion != ArenaRelease.Current ||
            frame.Turn is not int now || now < turn || frame.SandboxFrame is not >= 0 ||
            frame.MajorEmpires.Any(e => e.IsAlive && !living.Contains(e.EmpireIndex))) throw Conflict();
        if (opening && (now != turn || frame.Session is not
            { PreparationState: "Held", PreparationResultHeld: false, LoadingScreenVisible: false } hold ||
            hold.PreparationId != id || hold.PreparationTurn != turn || frame.Spectator?.AllAiAutoPlay != true ||
            frame.CurrentSandboxState != "SandboxState_TurnMain" || frame.EndGameStatus is not ("NotEnded" or "LastTurn") ||
            frame.FinalScoreboard != null || frame.MajorEmpires.Any(e => e.IsAlive != living.Contains(e.EmpireIndex) ||
                e.IsAlive && e.IsReady != false))) throw Conflict();
    }

    internal List<int> Controllers(ArenaMatchConfig cfg, ArenaMatchRunner.Handoff? prep,
        GameOverviewDto frame, int[]? resumed)
    {
        RequirePolicy(cfg);
        if (prep == null || prep.Id != id || prep.Turn != turn ||
            resumed != null && !resumed.SequenceEqual(all)) throw Conflict();
        RequireEligible(frame, resumed == null);
        return all.ToList();
    }

    internal bool OpeningMatches(List<int> controllers, int[] models, GameOverviewDto frame,
        IReadOnlyDictionary<int, EmpireCompleteHumanView> views)
    {
        RequireEligible(frame, true);
        return controllers.SequenceEqual(all) && models.SequenceEqual(living) &&
            PlayerFrameBatch.SameCapture(frame, all, views.Values.ToArray()) &&
            all.All(i => views.TryGetValue(i, out var v) && v.Meta.EmpireIndex == i &&
                v.Meta.BridgeVersion == frame.PluginVersion && v.Meta.NumberOfMajorEmpires == all.Length &&
                v.Meta.IsAlive == living.Contains(i) && (!v.Meta.IsAlive || v.Meta.IsReady == false));
    }
}

public sealed partial class ArenaMatchRunner
{
    internal TrialReentry? Reentry { get; init; }

    internal bool HandoffSeatsMatch(List<int> controllers, int[] models, GameOverviewDto game,
        IReadOnlyDictionary<int, EmpireCompleteHumanView> views) =>
        Reentry?.OpeningMatches(controllers, models, game, views) ?? (models.Length == controllers.Count);
}
