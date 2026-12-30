using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

/// <summary>
/// Patrol #99 (FB#28): Bounded turn-start movement settle coordinator.
/// Allows queued <c>MultiTurnGoTo</c> / <c>AutoExplore</c> turn-start steps to finish across
/// 15-FPS ZeroRender frames (respecting HUMANKIND's <c>ArmyGoToAction</c> step timer) before
/// capturing <c>human_view.json.gz</c> and rendering <c>[L2.9]</c>, with zero extra latency
/// when no unlocked army has a pending turn-start auto-move.
/// </summary>
internal static class TurnStartMovementSettler
{
    internal const int InitialDelayMs = 340;
    internal const int PollIntervalMs = 250;
    internal const int DefaultMaxPasses = 8;
    internal const int DefaultMaxUnchangedWhilePending = 4;

    internal static bool HasPendingActiveAutoMove(EmpireCompleteHumanView? view)
    {
        if (view?.Military?.OwnArmies == null)
            return false;

        foreach (var a in view.Military.OwnArmies)
        {
            if (IsArmyPendingAutoMove(a))
                return true;
        }
        return false;
    }

    internal static bool IsArmyPendingAutoMove(ArmyCompleteState? a)
    {
        if (a == null || a.IsLocked!=false)
            return false;
        float? movement = GetArmyMinMovement(a);
        if (movement is not >0f)
            return false;
        bool hasActiveGoTo = a.GoToDestinationTileIndex >= 0 && a.GoToDestinationTileIndex != a.TileIndex;
        return a.IsAutoExplore==true || hasActiveGoTo;
    }

    internal static float? GetArmyMinMovement(ArmyCompleteState a) =>
        HumankindArena.CliHost.EnginePanelInspector.RemainingMovement(a);

    /// <summary>
    /// Pure deterministic settle-loop policy: exits immediately once no unlocked army still has a
    /// pending auto-move with remaining MP, resets unchanged counter whenever any army steps/spends MP,
    /// and tolerates up to <paramref name="maxUnchangedWhilePending"/> consecutive unchanged polls
    /// (~1.0s at 250ms) while a pending auto-move is waiting for HUMANKIND's step timer to fire.
    /// </summary>
    internal static bool ShouldContinueTurnStartSettlePoll(
        bool stillPendingAutoMove,
        bool anyChanged,
        int passIndex,
        ref int consecutiveUnchanged,
        int maxPasses = DefaultMaxPasses,
        int maxUnchangedWhilePending = DefaultMaxUnchangedWhilePending)
    {
        if (!stillPendingAutoMove)
            return false;
        if (passIndex + 1 >= maxPasses)
            return false;
        if (anyChanged)
        {
            consecutiveUnchanged = 0;
            return true;
        }
        consecutiveUnchanged++;
        return consecutiveUnchanged < maxUnchangedWhilePending;
    }

    public static async Task AwaitTurnStartMovementSettledAsync(
        BridgeApiClient bridge,
        IReadOnlyList<int> empireIndices,
        int turn,
        CancellationToken ct, Func<GameOverviewDto,int[]>? selectOpeningSeats = null)
    {
        if (empireIndices.Count == 0) return;
        int[] seats = empireIndices.ToArray();
        // Wait ~5 frames at 15 FPS ZeroRender so automatic turn-start MultiTurnGoTo / AutoExplore ticks start.
        await Task.Delay(InitialDelayMs, ct);

        var prevPositions = new Dictionary<ulong, (int Tile, float? Movement, int? GoToTile)>();
        bool anyPendingAutoMove = false;

        var (_, first) = await PlayerFrameBatch.CaptureAsync(bridge,turn,seats,ct,includeHexes:false,selectOpeningSeats:selectOpeningSeats);
        foreach (var v in first.Values)
        {
            foreach (var a in v.Military.OwnArmies)
            {
                float? movement = GetArmyMinMovement(a);
                prevPositions[a.ArmyGuid] = (a.TileIndex, movement, a.GoToDestinationTileIndex);
                if (IsArmyPendingAutoMove(a))
                    anyPendingAutoMove = true;
            }
        }

        if (!anyPendingAutoMove)
            return;

        int consecutiveUnchanged = 0;
        var watch=System.Diagnostics.Stopwatch.StartNew();
        for (int pass=0; watch.Elapsed<TimeSpan.FromSeconds(45) && !ct.IsCancellationRequested; pass++)
        {
            await Task.Delay(PollIntervalMs, ct);
            bool anyChanged = false;
            bool stillPending = false;
            var (_, current) = await PlayerFrameBatch.CaptureAsync(bridge,turn,seats,ct,includeHexes:false,selectOpeningSeats:selectOpeningSeats);
            foreach (var v in current.Values)
            {
                foreach (var a in v.Military.OwnArmies)
                {
                    float? movement = GetArmyMinMovement(a);
                    if (prevPositions.TryGetValue(a.ArmyGuid, out var old) &&
                        (old.Tile != a.TileIndex || old.Movement != movement || old.GoToTile != a.GoToDestinationTileIndex))
                    {
                        anyChanged = true;
                    }
                    prevPositions[a.ArmyGuid] = (a.TileIndex, movement, a.GoToDestinationTileIndex);
                    if (IsArmyPendingAutoMove(a))
                        stillPending = true;
                }
            }
            if (anyChanged)pass=0;
            if (!ShouldContinueTurnStartSettlePoll(stillPending, anyChanged, pass, ref consecutiveUnchanged))
                break;
        }
    }

    public static async Task<EmpireCompleteHumanView> SettleSingleEmpireIfNeededAsync(
        BridgeApiClient bridge,
        int empireIndex,
        EmpireCompleteHumanView initialView,
        CancellationToken ct)
    {
        if (!HasPendingActiveAutoMove(initialView))
            return initialView;

        var prev = initialView.Military.OwnArmies.ToDictionary(
            a => a.ArmyGuid,
            a => (a.TileIndex, GetArmyMinMovement(a), a.GoToDestinationTileIndex));

        int consecutiveUnchanged = 0;
        bool anyMutated = false;
        const int maxSinglePasses = 4;
        var watch=System.Diagnostics.Stopwatch.StartNew();
        for (int pass=0; watch.Elapsed<TimeSpan.FromSeconds(45) && !ct.IsCancellationRequested; pass++)
        {
            await Task.Delay(PollIntervalMs, ct);
            var probe = await bridge.GetEmpireHumanViewAsync(empireIndex, includeHexes: false, fresh: true, ct);
            if (probe?.Military?.OwnArmies == null)
                break;

            bool anyChanged = false;
            bool stillPending = false;
            foreach (var a in probe.Military.OwnArmies)
            {
                float? movement = GetArmyMinMovement(a);
                if (prev.TryGetValue(a.ArmyGuid, out var old) &&
                    (old.TileIndex != a.TileIndex || old.Item2 != movement || old.GoToDestinationTileIndex != a.GoToDestinationTileIndex))
                {
                    anyChanged = true;
                    anyMutated = true;
                }
                prev[a.ArmyGuid] = (a.TileIndex, movement, a.GoToDestinationTileIndex);
                if (IsArmyPendingAutoMove(a))
                    stillPending = true;
            }
            if (anyChanged)pass=0;
            if (!ShouldContinueTurnStartSettlePoll(stillPending, anyChanged, pass, ref consecutiveUnchanged, maxPasses: maxSinglePasses, maxUnchangedWhilePending: 3))
                break;
        }

        if (!anyMutated)
            return initialView;

        var settled = await bridge.GetEmpireHumanViewAsync(empireIndex, includeHexes: true, fresh: true, ct);
        return settled ?? initialView;
    }
}
