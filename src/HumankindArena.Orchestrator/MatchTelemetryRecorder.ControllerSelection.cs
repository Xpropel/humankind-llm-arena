using System.Text.Json.Serialization;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public sealed partial class MatchManifestRecord
{
    // Needed only when the original policy took the first N living empires.
    // Save the selected IDs separately, leaving the requested settings intact.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public int[]? InitialLimitedControllers { get; set; }
}

public sealed partial class MatchTelemetryRecorder
{
    private static bool CompleteSeats(GameOverviewDto game, int count) =>
        game.MajorEmpires?.Count == count && game.MajorEmpires.All(e => e != null) &&
        game.MajorEmpires.Select(e => e.EmpireIndex).Order().SequenceEqual(Enumerable.Range(0, count));

    private static void CaptureCountedSeats(MatchManifestRecord saved, GameOverviewDto game)
    {
        if (saved.RedactedConfig is { PlayerSeats: null } policy &&
            game.NumberOfMajorEmpires is int count && count > Math.Max(1, policy.EmpireCount) &&
            game.IsInGame && !string.IsNullOrWhiteSpace(game.GameId) && CompleteSeats(game, count))
            saved.InitialLimitedControllers = policy.SelectPlayerSeats(game).ToArray();
    }

    private static bool SameControllerSelection(MatchManifestRecord saved, GameOverviewDto game, ArenaMatchConfig current)
    {
        if (saved.RedactedConfig is not { } prior || game.NumberOfMajorEmpires is not int count || count <= 0 ||
            game.IsInGame && !CompleteSeats(game, count))
            return false;

        // An all-seat declaration has the same scope as an uncapped implicit selection.
        // A smaller limit is dynamic. It cannot stand in for a fixed list of IDs.
        static bool Limited(ArenaMatchConfig c, int n) => c.PlayerSeats == null && Math.Max(1, c.EmpireCount) < n;
        if (!Limited(prior, count) && !Limited(current, count))
        {
            int[] Fixed(ArenaMatchConfig c) => c.PlayerSeats?.Order().ToArray() ?? Enumerable.Range(0, count).ToArray();
            int[] seats = Fixed(prior);
            return saved.InitialLimitedControllers == null && seats.Length > 0 &&
                seats.All(i => i >= 0 && i < count) && seats.Distinct().Count() == seats.Length &&
                seats.SequenceEqual(Fixed(current));
        }

        int limit = Math.Max(1, prior.EmpireCount);
        if (!Limited(prior, count) || !Limited(current, count) || limit != Math.Max(1, current.EmpireCount) ||
            !game.IsInGame)
            return false;

        // A legacy recording has no selection receipt. Only IDs below the
        // limit are guaranteed to have belonged to the first N living seats.
        // Never promote a surviving native player to fill a newly vacant slot.
        var requested = current.SelectPlayerSeats(game);
        if (saved.InitialLimitedControllers is not { } initial)
            return requested.All(i => i < limit);
        return initial.Length > 0 && initial.Length <= limit && initial.All(i => i >= 0 && i < count) &&
            initial.SequenceEqual(initial.Distinct().Order()) &&
            requested.SequenceEqual(initial.Where(i => game.MajorEmpires.Any(e => e.EmpireIndex == i && e.IsAlive)));
    }
}
