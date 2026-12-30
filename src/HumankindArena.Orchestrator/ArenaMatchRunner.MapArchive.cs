using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public sealed partial class ArenaMatchRunner
{
    // Each active spectator GET can publish a new generation. A frame can be
    // reused, but the Bridge assigns a distinct UTC tick to a new capture.
    private static bool SpectatorWindow(GameOverviewDto earlier, GameOverviewDto sample,
        out Dictionary<int, bool> roster)
    {
        roster = new();
        if (earlier.SandboxFrame is not int first || first < 0 || sample.SandboxFrame is not int next ||
            next < first || earlier.CapturedAtUtc == default || earlier.CapturedAtUtc.Offset != TimeSpan.Zero ||
            sample.CapturedAtUtc.Offset != TimeSpan.Zero || sample.CapturedAtUtc < earlier.CapturedAtUtc ||
            next != first && sample.CapturedAtUtc == earlier.CapturedAtUtc ||
            earlier.NumberOfMajorEmpires is not int count || count <= 0 || sample.NumberOfMajorEmpires != count ||
            earlier.MajorEmpires == null || earlier.MajorEmpires.Count != count ||
            sample.MajorEmpires == null || sample.MajorEmpires.Count != count)
            return false;

        // A dead seat still has a perspective. A later sample can record a loss,
        // but cannot resurrect a seat or change life within one publication.
        var prior = new Dictionary<int, bool>();
        foreach (var row in earlier.MajorEmpires)
            if (row == null || row.EmpireIndex < 0 || row.EmpireIndex >= count ||
                !prior.TryAdd(row.EmpireIndex, row.IsAlive)) return false;
        foreach (var row in sample.MajorEmpires)
            if (row == null || !prior.TryGetValue(row.EmpireIndex, out bool alive) ||
                !roster.TryAdd(row.EmpireIndex, row.IsAlive) ||
                row.IsAlive != alive && (row.IsAlive || sample.CapturedAtUtc == earlier.CapturedAtUtc)) return false;
        return true;
    }

    // Validate each spectator publication against the immutable opening, never
    // against a player's current view or a grid assembled from player tiles.
    private static bool OpeningSpectatorRead(GameOverviewDto opening, int turn, SpectatorGodViewDto? data, bool full)
    {
        if (data?.Overview is not { IsInGame: true } sample || !opening.IsInGame || turn < 0 ||
            string.IsNullOrWhiteSpace(opening.GameId) || string.IsNullOrWhiteSpace(opening.LoadId) ||
            sample.GameId != opening.GameId || sample.LoadId != opening.LoadId ||
            opening.Turn != turn || sample.Turn != turn || sample.PluginVersion != opening.PluginVersion ||
            !SpectatorWindow(opening, sample, out var seats) || opening.WorldWidth is not > 0 ||
            opening.WorldHeight is not > 0 || opening.WorldWrap == null ||
            sample.WorldWidth != opening.WorldWidth || sample.WorldHeight != opening.WorldHeight ||
            sample.WorldWrap != opening.WorldWrap || sample.WorldSeed != opening.WorldSeed ||
            data.MajorEmpireViews == null || data.MajorEmpireViews.Count != seats.Count)
            return false;

        // Full and compact spectator projections both copy the source metadata.
        // A mixed seat cache must not be saved as one observation.
        int count = seats.Count;
        foreach (var seat in data.MajorEmpireViews)
        {
            if (seat?.Meta is not {} m || !seats.Remove(m.EmpireIndex, out bool alive) || m.IsAlive != alive ||
                m.NumberOfMajorEmpires != count ||
                !string.IsNullOrEmpty(m.BridgeVersion) && m.BridgeVersion != sample.PluginVersion ||
                m.GameId != sample.GameId || m.LoadId != sample.LoadId || m.Turn != turn ||
                m.SandboxFrame != sample.SandboxFrame || !m.CapturedAtUtc.EqualsExact(sample.CapturedAtUtc) ||
                m.WorldWidth != sample.WorldWidth || m.WorldHeight != sample.WorldHeight || m.WorldWrap != sample.WorldWrap ||
                m.WorldSeed.HasValue || !full && (seat.Map?.HexTilesIncluded == true || seat.Map?.ExploredHexTiles?.Count > 0))
                return false;
        }
        return full ? LiveMapDatabase.CompleteGodViewGrid(data, turn)
            : !data.HexTilesIncluded && data.AllGodHexTiles is { Count: 0 };
    }

    internal Task CaptureSpectatorOpeningAsync(MatchTelemetryRecorder recorder, GameOverviewDto opening,
        int turn, bool captureFullHexes, CancellationToken ct) =>
        CaptureMapSamplesAsync(recorder, opening, turn, captureFullHexes, ct, null);

    private async Task CaptureMapSamplesAsync(MatchTelemetryRecorder recorder, GameOverviewDto opening,
        int turn, bool captureFullHexes, CancellationToken ct, OpeningObserverDraft? draft)
    {
        async Task<SpectatorGodViewDto?> Read(bool full)
        {
            ct.ThrowIfCancellationRequested();
            SpectatorGodViewDto? data;
            try
            {
                data = await _bridge.GetGodViewAsync(includeHexes: full, fresh: false, ct);
            }
            catch (Exception error) when (!ct.IsCancellationRequested &&
                error is HttpRequestException or IOException or JsonException or NotSupportedException or
                    OperationCanceledException or FormatException or InvalidDataException or
                    InvalidOperationException or ArgumentException or OverflowException)
            {
                // The optional GET timed out or returned unusable data. Never echo its body.
                Console.Error.WriteLine("[MapArchive] Spectator read unavailable.");
                return null;
            }
            ct.ThrowIfCancellationRequested();
            return OpeningSpectatorRead(opening, turn, data, full) ? data : null;
        }

        ct.ThrowIfCancellationRequested();
        recorder.MarkMapRefresh(opening, null);
        var summary = await Read(false);
        var map = await Read(true);
        if (map != null && summary != null && !SpectatorWindow(summary.Overview, map.Overview, out _))
            map = null;

        ct.ThrowIfCancellationRequested();
        if (draft != null)
        {
            draft.Stage(summary, map, captureFullHexes, ct);
            return;
        }
        // Only the opening is mandatory. The summary and grid keep their own
        // overview, frame and UTC. Neither one becomes a player observation.
        recorder.RecordTurnStartSnapshots(turn, opening, summary, captureFullHexes ? map : null);
        ct.ThrowIfCancellationRequested();
        if (map != null && MatchTelemetryRecorder.OptionalSpectatorFile(() =>
                LiveMapDatabase.WriteGodViewArchive(recorder.RunDirectory, map, turn)))
            recorder.MarkMapRefresh(opening, map.Overview);
    }
}

public sealed partial class MatchTelemetryRecorder
{
    internal static bool OptionalSpectatorFile(Action write)
    {
        try { write(); return true; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or
            NotSupportedException or InvalidOperationException or ArgumentException or FormatException or
            OverflowException or InvalidDataException or System.Security.SecurityException)
        {
            Console.Error.WriteLine("[MapArchive] Optional spectator publication failed.");
            return false;
        }
    }

    private static void WriteSpectatorSnapshot(string dir, string name, SpectatorGodViewDto view) =>
        OptionalSpectatorFile(() => WriteGzipJson(Path.Combine(dir, name), view));

    // The map stays at its own clock while refresh is pending. A consumer must
    // match the status and the map clocks before treating them as one publication.
    internal void MarkMapRefresh(GameOverviewDto opening, GameOverviewDto? published) =>
        OptionalSpectatorFile(() =>
        {
            string dir = Path.Combine(RunDirectory, "maps", "god_view");
            Directory.CreateDirectory(dir);
            WriteUtf8Atomic(Path.Combine(dir, "god_world_map_status.json"), JsonSerializer.Serialize(new
            {
                Status = published != null ? "Published" : "PendingRefresh",
                RequestedTurn = opening.Turn,
                RequestedSandboxFrame = opening.SandboxFrame,
                RequestedAtUtc = opening.CapturedAtUtc,
                MapCapturedAtUtc = published?.CapturedAtUtc,
                MapSandboxFrame = published?.SandboxFrame,
                MapAlignment = published == null ? null
                    : published.SandboxFrame != opening.SandboxFrame ? "LaterSameTurn"
                    : published.CapturedAtUtc != opening.CapturedAtUtc ? "LaterSameFrame" : "ExactCapture"
            }));
        });
}
