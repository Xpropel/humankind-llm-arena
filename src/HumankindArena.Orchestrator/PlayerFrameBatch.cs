using HumankindArena.Contracts;
namespace HumankindArena.Orchestrator;

internal static class PlayerFrameBatch
{
    internal static bool SameCapture(GameOverviewDto game, IReadOnlyCollection<int> seats,
        IReadOnlyCollection<EmpireCompleteHumanView?> views, bool includeHexes = true) =>
        !string.IsNullOrWhiteSpace(game.GameId) && !string.IsNullOrWhiteSpace(game.LoadId) &&
        seats.Count > 0 && seats.Count == seats.Distinct().Count() && views.Count == seats.Count &&
        views.All(v => v?.Meta is { } m && m.GameId == game.GameId && m.LoadId == game.LoadId &&
            m.Turn == game.Turn && m.SandboxFrame == game.SandboxFrame && m.WorldWidth == game.WorldWidth &&
            m.WorldHeight == game.WorldHeight && m.EmpireIndex >= 0 && m.CapturedAtUtc == game.CapturedAtUtc &&
            v.Map?.HexTilesIncluded == includeHexes && (includeHexes || v.Map.ExploredHexTiles?.Count == 0)) &&
        views.Select(v => v!.Meta.EmpireIndex).Order().SequenceEqual(seats.Order());

    // A single fresh bridge capture contains every independently filtered perspective.
    // Reading each with fresh=true would advance the shared cache between seats.
    internal static async Task<(GameOverviewDto Game, Dictionary<int,EmpireCompleteHumanView> Views)> CaptureAsync(
        BridgeApiClient bridge, int turn, int[] seats, CancellationToken ct, bool includeHexes = true,
        bool requireCompleteLivingViews = false, Func<GameOverviewDto,int[]>? selectOpeningSeats = null)
    {
        for (int tryNumber = 0; tryNumber < 5; tryNumber++)
        {
            var frame = await bridge.GetOverviewAsync(true,ct);
            if (!frame.IsInGame || frame.Turn != turn)
                throw new InvalidDataException("Game changed during player capture. No order submitted.");
            // Only a match opening may narrow an already authorized roster. An empty
            // selection returns the observed boundary without reading a player.
            var selected=selectOpeningSeats?.Invoke(frame) ?? seats;
            if (selectOpeningSeats!=null)
            {
                if (selected.Except(seats).Any() || selected.Distinct().Count()!=selected.Length)
                    throw new InvalidDataException("An opening selected an unassigned or duplicate player.");
                if (selected.Length==0)return (frame, new());
            }
            var players = await Task.WhenAll(selected.Select(i => bridge.GetEmpireHumanViewAsync(i,includeHexes,false,ct)));
            // An unavailable decision section cannot be used as an empty menu.
            // Retry the whole group before releasing any player's observation.
            if (SameCapture(frame,selected,players,includeHexes) && (!requireCompleteLivingViews ||
                players.All(v=>v?.Meta.IsAlive==false || v?.UnavailableSections?.Count==0)))
                return (frame, players.ToDictionary(v => v!.Meta.EmpireIndex,v => v!));
            await Task.Delay(100,ct);
        }
        throw new InvalidDataException("No consistent frame for the requested player group. No order submitted.");
    }
}
