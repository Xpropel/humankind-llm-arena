using System.Security.Cryptography;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public sealed partial class ArenaMatchRunner
{
    // Preserve first-play, takeover and recovery semantics. On later ordinary turns
    // put the existing player capture after all optional reads and heavy map writes.
    internal async Task<SeatOpening> CaptureTurnOpeningAsync(MatchTelemetryRecorder recorder,
        GameOverviewDto initial, List<int> assigned, int[] allSeats, bool handoff, bool resumed,
        bool restoring, int completed, CancellationToken ct, SurvivorWindow? preceding = null)
    {
        int turn = initial.ReadTurn();
        bool saveGrid = completed == 0 ||
            (_config.FullHexSnapshotEveryNTurns > 0 && turn % _config.FullHexSnapshotEveryNTurns == 0);
        bool early = turn > 1 && completed > 0 && !handoff && !resumed && !restoring;
        using var draft = early ? new OpeningObserverDraft(recorder, turn) : null;
        GameOverviewDto? settled = null;

        Task BeforePlayers(GameOverviewDto basis)
        {
            settled = basis;
            return CaptureMapSamplesAsync(recorder, basis, turn, saveGrid, ct, draft);
        }

        var start = await CaptureSeatOpeningAsync(initial, assigned, allSeats, handoff, resumed || restoring,
            ct, early ? BeforePlayers : null);
        if (resumed || start.Living.Count == 0 || !IsMatchOngoing(start.Game.EndGameStatus, start.Game.CurrentSandboxState))
            return start;

        if (draft == null)
        {
            await CaptureSpectatorOpeningAsync(recorder, start.Game, turn, saveGrid, ct);
            return start;
        }

        // These two clocks come from independent controller reads. No observer
        // header, view, marker or success flag participates in a player decision.
        ct.ThrowIfCancellationRequested();
        if (settled == null || !OrderedPublications(settled, start.Game) ||
            start.Views.Values.Any(v => !v.Meta.CapturedAtUtc.EqualsExact(start.Game.CapturedAtUtc) ||
                v.Meta.WorldWrap != start.Game.WorldWrap || v.Meta.NumberOfMajorEmpires != start.Game.NumberOfMajorEmpires ||
                v.Meta.BridgeVersion != start.Game.PluginVersion || v.Meta.WorldSeed.HasValue))
            throw RegisterError("PlayerOpeningClock");
        // Publish no next-turn files before the existing boundary receipt has been sealed.
        if (preceding != null && Prepared is { } prep && start.Authority is { } register &&
            _proposalHistory.Keys.Order().SequenceEqual(assigned) &&
            SoleSurvivorReason(_config, prep, preceding, initial, settled, start, assigned) is { } reason)
        {
            PlayerControlAudit.Validate(start.Game, register, start.Views, assigned, _config);
            ct.ThrowIfCancellationRequested();
            recorder.PauseAtBoundary(prep, preceding.Following, turn - 1, _previousTurnRejections, _proposalHistory,
                SurvivorPauseProof.Capture(preceding.Following, settled, start, register));
            return start with { PauseReason = reason };
        }
        string folder = recorder.EnsureTurnDirectory(turn);
        draft.Begin(folder);
        string header = MatchTelemetryRecorder.WriteOpeningHeader(folder, start.Game);
        ct.ThrowIfCancellationRequested();
        draft.Publish(folder, settled, start.Game, header, ct);
        return start;
    }

    private static bool OrderedPublications(GameOverviewDto a, GameOverviewDto b) =>
        a.IsInGame && b.IsInGame && !string.IsNullOrWhiteSpace(a.GameId) && a.GameId == b.GameId &&
        !string.IsNullOrWhiteSpace(a.LoadId) && a.LoadId == b.LoadId && a.Turn is > 0 && b.Turn == a.Turn &&
        !string.IsNullOrWhiteSpace(a.PluginVersion) && b.PluginVersion == a.PluginVersion &&
        a.WorldWidth is > 0 && a.WorldHeight is > 0 && a.WorldWrap.HasValue && b.WorldWidth == a.WorldWidth &&
        b.WorldHeight == a.WorldHeight && b.WorldWrap == a.WorldWrap && b.WorldSeed == a.WorldSeed &&
        SpectatorWindow(a, b, out _);

    // Staging never retains an omniscient grid across the player batch. Only
    // the source headers, digests and completed files stay.
    private sealed class OpeningObserverDraft(MatchTelemetryRecorder recorder, int turn) : IDisposable
    {
        private const string Summary = "god_view_summary.json.gz", Grid = "god_view_full_hexes.json.gz";
        private const string StaticMap = "god_static_topography_turn0001.json";
        private const string Atlas = "god_world_atlas_latest.md", Latest = "god_world_map_latest.json";
        private readonly string root = Path.Combine(recorder.RunDirectory, ".observer-" + Guid.NewGuid().ToString("N") + ".tmp");
        private string Maps => Path.Combine(root, "maps", "god_view");
        private string Destination => Path.Combine(recorder.RunDirectory, "maps", "god_view");
        private sealed record Sample(GameOverviewDto At, string Sha256);
        private Sample? summary, grid;
        private GameOverviewDto? rendered;
        private bool publishBase, pending;

        private Sample? StageSnapshot(string name, SpectatorGodViewDto? data)
        {
            if (data == null) return null;
            Sample? saved = null;
            MatchTelemetryRecorder.OptionalSpectatorFile(() =>
            {
                Directory.CreateDirectory(root);
                var raw = JsonSerializer.SerializeToUtf8Bytes(data, PlayerArchiveJson.Write);
                var digest = Convert.ToHexString(SHA256.HashData(raw));
                MatchTelemetryRecorder.WriteGzipBytes(Path.Combine(root, name), raw);
                saved = new(data.Overview, digest);
            });
            return saved;
        }

        internal void Stage(SpectatorGodViewDto? compact, SpectatorGodViewDto? full, bool saveGrid, CancellationToken ct)
        {
            summary = StageSnapshot(Summary, compact);
            ct.ThrowIfCancellationRequested();
            if (full == null) return;
            if (saveGrid) grid = StageSnapshot(Grid, full);
            ct.ThrowIfCancellationRequested();
            MatchTelemetryRecorder.OptionalSpectatorFile(() =>
            {
                Directory.CreateDirectory(Maps);
                publishBase = turn <= 2 || !File.Exists(Path.Combine(Destination, StaticMap));
                // The map writer skips a preexisting base after turn two. This
                // private staging marker is never published as an archive.
                if (!publishBase) File.WriteAllBytes(Path.Combine(Maps, StaticMap), Array.Empty<byte>());
                LiveMapDatabase.WriteGodViewArchive(root, full, turn);
                rendered = full.Overview;
            });
        }

        // Invalidate any previous window before replacing its header or samples.
        // A missing marker write keeps all optional turn samples unpublished.
        internal void Begin(string folder) => pending = MatchTelemetryRecorder.OptionalSpectatorFile(() =>
            MatchTelemetryRecorder.WriteObserverWindow(folder, new { Schema = 1, Mode = "Pending", Turn = turn }));

        internal void Publish(string folder, GameOverviewDto basis, GameOverviewDto player,
            string header, CancellationToken ct)
        {
            bool Fits(GameOverviewDto sample) => OrderedPublications(basis, sample) && OrderedPublications(sample, player);
            object? Snapshot(string name, Sample? item)
            {
                if (item == null || !Fits(item.At)) return null;
                if (!MatchTelemetryRecorder.OptionalSpectatorFile(() =>
                    File.Move(Path.Combine(root, name), Path.Combine(folder, name), true))) return null;
                return new { item.At.SandboxFrame, item.At.CapturedAtUtc, item.Sha256 };
            }

            if (pending)
            {
                var compact = Snapshot(Summary, summary);
                ct.ThrowIfCancellationRequested();
                var full = Snapshot(Grid, grid);
                ct.ThrowIfCancellationRequested();
                MatchTelemetryRecorder.OptionalSpectatorFile(() => MatchTelemetryRecorder.WriteObserverWindow(folder, new
                {
                    Schema = 1, Mode = "BeforePlayerOpening", Turn = turn,
                    Basis = new { basis.SandboxFrame, basis.CapturedAtUtc },
                    Summary = compact, Grid = full,
                    Player = new { player.SandboxFrame, player.CapturedAtUtc,
                        Sha256 = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(header))) }
                }));
            }

            ct.ThrowIfCancellationRequested();
            if (rendered == null || !Fits(rendered)) return;
            if (MatchTelemetryRecorder.OptionalSpectatorFile(() =>
            {
                Directory.CreateDirectory(Destination);
                void Move(string file) => File.Move(Path.Combine(Maps, file), Path.Combine(Destination, file), true);
                if (publishBase) Move(StaticMap);
                Move(Atlas);
                Move(Latest);
            })) recorder.MarkMapRefresh(basis, rendered);
        }

        public void Dispose()
        {
            // Only remove known files from this unique draft. Never walk the run.
            if (!Directory.Exists(root)) return;
            foreach (string file in new[] { Path.Combine(root, Summary), Path.Combine(root, Grid),
                Path.Combine(Maps, StaticMap), Path.Combine(Maps, Atlas), Path.Combine(Maps, Latest) })
                if (File.Exists(file)) MatchTelemetryRecorder.OptionalSpectatorFile(() => File.Delete(file));
            foreach (string dir in new[] { Maps, Path.Combine(root, "maps"), root })
                if (Directory.Exists(dir)) MatchTelemetryRecorder.OptionalSpectatorFile(() => Directory.Delete(dir));
        }
    }
}

public sealed partial class MatchTelemetryRecorder
{
    internal static string WriteOpeningHeader(string folder, GameOverviewDto player)
    {
        string header = JsonSerializer.Serialize(player, PrettyJson);
        WriteUtf8Atomic(Path.Combine(folder, "overview_start.json"), header);
        return header;
    }

    internal static void WriteObserverWindow(string folder, object value) =>
        WriteUtf8Atomic(Path.Combine(folder, "observer_window.json"), JsonSerializer.Serialize(value));
}
