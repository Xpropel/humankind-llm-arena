using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    // Real opening coordinator and player HTTP boundary. The handler accepts
    // only the expected reads. There is no model, game, socket or order endpoint.
    private sealed class OpeningFeed295(int turn) : HttpMessageHandler
    {
        internal readonly List<string> Reads = [];
        internal int Groups, Registers;
        internal bool PlayerBattle = true, DropSecond, MissObserver, Busy, SkewSeat;
        internal Action<bool, SpectatorGodViewDto>? EditObserver;
        internal Action<GameOverviewDto>? EditPlayer;
        internal Action<TurnBarrierStatusDto>? EditRegister;
        internal Action? AfterSummary;
        private GameOverviewDto? current;

        internal GameOverviewDto Header(int frame, bool second = true)
        {
            var g = LifeGame(second);
            g.Turn = turn;
            g.SandboxFrame = frame;
            g.WorldWrap = false;
            g.WorldSeed = 23;
            g.CapturedAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(frame);
            g.Spectator = new() { AllAiAutoPlay = true };
            return g;
        }

        private SpectatorGodViewDto Observer(bool full)
        {
            int frame = (Groups == 1 ? 11 : current!.ReadFrame()) + (full ? 2 : 1);
            var g = Header(frame);
            var s = new SpectatorGodViewDto { Overview = g, HexTilesIncluded = full };
            s.AllActiveBattles.Add(new() { BattleGuid = 909 });
            foreach (int seat in new[] { 0, 1 })
            {
                var v = LifeView();
                v.Meta.EmpireIndex = seat;
                v.Meta.SandboxFrame = frame;
                v.Meta.CapturedAtUtc = g.CapturedAtUtc;
                v.Meta.Turn = turn;
                v.Map.HexTilesIncluded = full;
                s.MajorEmpireViews.Add(v);
            }
            if (full)
                for (int i = 0; i < 16; i++)
                    s.AllGodHexTiles.Add(new() { TileIndex = i, Row = i / 4, Column = i % 4,
                        VisibilityState = "GodOmniscient", TerrainType = "TerrainType_Forest" });
            EditObserver?.Invoke(full, s);
            return s;
        }

        private EmpireCompleteHumanView Player(int seat, bool full)
        {
            using var source = new WakeDispatchBridge289("", "", "");
            var v = full && seat == 1 && PlayerBattle ? source.Page("battle", true) : LifeView();
            v.Meta.EmpireIndex = seat;
            v.Meta.EmpireGuid = (ulong)seat + 1;
            v.Meta.Turn = turn;
            v.Meta.IsReady = false;
            if (current is null) throw new InvalidDataException("A player view needs a published opening.");
            v.Meta.SandboxFrame = current.ReadFrame();
            v.Meta.SeatObservationSequence = Groups;
            v.Meta.CapturedAtUtc = current.CapturedAtUtc;
            if (SkewSeat && full && seat == 1 && Groups == 2)
                v.Meta.CapturedAtUtc = v.Meta.CapturedAtUtc.AddTicks(1);
            v.Map.HexTilesIncluded = full;
            v.Map.TotalWorldTiles = 16;
            if (full)
            {
                v.Map.ExploredTileCount = 1;
                v.Map.VisibleTileCount = seat == 0 ? 1 : 0;
                v.Map.ExploredHexTiles.Add(new() { TileIndex = seat, Column = seat, Row = 0,
                    VisibilityState = seat == 0 ? "LiveVisible" : "ExploredFogged", BorderDistance = -1,
                    BattleUnitIndex = -1, CollectibleIndex = -1, ResourceDepositIndex = -1 });
            }
            return v;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            static Task<HttpResponseMessage> Ok(object value) => Task.FromResult(new HttpResponseMessage
                { Content = new StringContent(JsonSerializer.Serialize(value)) });
            ct.ThrowIfCancellationRequested();
            var uri = req.RequestUri!;
            Assert(req.Method == HttpMethod.Get && req.Headers.GetValues("X-Arena-Game").Single() == "fixture" &&
                req.Headers.GetValues("X-Arena-Session").Single() == "active", "Unbound or non-read request.");
            if (uri.AbsolutePath == "/api/v1/game/overview")
            {
                Assert(uri.Query == "?fresh=true", "Player publication was not fresh.");
                Reads.Add("overview");
                current = Header(++Groups == 1 ? 11 : 12 + Groups, !DropSecond || Groups == 1);
                if (Groups > 1) EditPlayer?.Invoke(current);
                return Ok(current);
            }
            if (uri.AbsolutePath == "/api/v1/turn-barrier/status")
            {
                Reads.Add("barrier");
                var state = LifeState(!DropSecond);
                state.Turn = turn;
                state.SandboxFrame = current!.SandboxFrame;
                if (++Registers == 1 && Busy) SeatFeed293.Busy(state);
                EditRegister?.Invoke(state);
                return Ok(state);
            }
            bool full = uri.Query == "?includeHexes=true&fresh=false";
            Assert(full || uri.Query == "?includeHexes=false&fresh=false", "Unexpected per-seat capture.");
            if (uri.AbsolutePath == "/api/v1/spectator/god-view")
            {
                Reads.Add(full ? "grid" : "summary");
                if (!full) AfterSummary?.Invoke();
                return MissObserver ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)) :
                    Ok(Observer(full));
            }
            var seat = new[] { 0, 1 }.Single(i => uri.AbsolutePath == $"/api/v1/empires/{i}/human-view");
            Reads.Add((full ? "player" : "compact") + seat);
            return Ok(Player(seat, full));
        }
    }

    private sealed class OpeningRun295 : IDisposable
    {
        private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("fresh-opening-");
        internal readonly OpeningFeed295 Feed;
        internal readonly ArenaMatchConfig Policy;
        internal readonly MatchTelemetryRecorder Recorder;
        internal readonly int Turn;
        internal string Folder => Path.Combine(Recorder.RunDirectory, "turns", $"turn_{Turn:D4}");
        internal string Map => Path.Combine(Recorder.RunDirectory, "maps", "god_view");
        internal string FileAt(string name) => Path.Combine(Folder, name);
        internal JsonElement Window => Read("observer_window.json");
        internal JsonElement Read(string name) => JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(FileAt(name)));

        internal OpeningRun295(int turn = 3)
        {
            Turn = turn;
            Feed = new(turn);
            Policy = new() { EmpireCount = 2, PlayerSeats = [0, 1], RequireManualBattles = true, EnableTacticalBattles = true,
                RequireModelDecisions = true, RunsOutputDirectory = root.FullName, FullHexSnapshotEveryNTurns = 1,
                MapDiskSyncMode = "Disabled" };
            Recorder = new(Policy);
            Recorder.UpdateGameMetadata(Feed.Header(10));
        }

        internal ArenaMatchRunner.SeatOpening Open(bool handoff = false, bool resumed = false, bool restoring = false,
            int completed = 1, CancellationToken ct = default)
        {
            using var client = new BridgeApiClient(new HttpClient(Feed, false) { BaseAddress = new Uri("http://fixture.invalid/") });
            var initial = Feed.Header(10);
            client.BindLiveMatch(initial);
            client.BindPlayerTurn(Turn);
            var runner = new ArenaMatchRunner(Policy, client, null!, null!);
            return runner.CaptureTurnOpeningAsync(Recorder, initial, [0, 1], [0, 1], handoff, resumed, restoring, completed, ct)
                .GetAwaiter().GetResult();
        }

        internal string Digest(string name)
        {
            using var file = File.OpenRead(FileAt(name));
            if (!name.EndsWith(".gz", StringComparison.Ordinal)) return Convert.ToHexString(SHA256.HashData(file));
            using var plain = new GZipStream(file, CompressionMode.Decompress);
            return Convert.ToHexString(SHA256.HashData(plain));
        }

        public void Dispose()
        {
            Feed.Dispose();
            try
            {
                Assert(!Directory.EnumerateFileSystemEntries(root.FullName, "*.tmp", SearchOption.AllDirectories).Any(),
                    "Observer draft leaked.");
            }
            finally { root.Delete(true); }
        }
    }

    private static void OpeningFreshness295Tests(Action<string, Action> run)
    {
        const string prefix = "R295OpeningFreshness ";
        const string overview = "overview_start.json", window = "observer_window.json";
        const string summary = "god_view_summary.json.gz", grid = "god_view_full_hexes.json.gz";
        const string latest = "god_world_map_latest.json", status = "god_world_map_status.json";
        const string ordinary = "overview compact0 compact1 summary grid overview player0 player1 barrier";
        static int Frame(JsonElement e) => e.GetProperty("SandboxFrame").GetInt32();
        static void ExpectBlocked(Action act)
        {
            try { act(); }
            catch (InvalidDataException) { return; }
            throw new Exception("A contradictory player batch opened.");
        }
        static void Stamp(SpectatorGodViewDto sample, int frame, int ticks)
        {
            sample.Overview.SandboxFrame = frame;
            sample.Overview.CapturedAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(frame).AddTicks(ticks);
            foreach (var v in sample.MajorEmpireViews)
            {
                v.Meta.SandboxFrame = frame;
                v.Meta.CapturedAtUtc = sample.Overview.CapturedAtUtc;
            }
        }
        run(prefix + "players see a new own decision after the grid and preserve their opening proof", () =>
        {
            using var f = new OpeningRun295();
            var start = f.Open();
            var seat = start.Views[1];
            Assert(string.Join(" ", f.Feed.Reads) == ordinary && start.Game.ReadFrame() == 14 &&
                start.Authority?.SandboxFrame == 14 && start.Views.Count == 2 &&
                seat.Meta.SandboxFrame == 14 && seat.Meta.SeatObservationSequence == 2 &&
                seat.Military.ActiveBattles.Single().BattleGuid == 99 && ReplyFrame.Describe(seat)?.HasActionableBattlePhase == true &&
                start.Views[0].Military.ActiveBattles.Count == 0 && seat.Map.VisibleTileCount == 0 &&
                seat.Map.ExploredHexTiles.Single().VisibilityState == "ExploredFogged",
                "The group retained the earlier page, borrowed observation data or issued extra requests.");
            PlayerControlAudit.Validate(start.Game, start.Authority!, start.Views, [0, 1], f.Policy);
            f.Recorder.RecordPlayerOpening(start.Game, start.Views, start.Authority!, f.Policy, "synthetic");
            foreach (var pair in start.Views) f.Recorder.RecordEmpireHumanView(f.Turn, pair.Key, pair.Value);
            var control = JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(
                Path.Combine(f.Recorder.RunDirectory, "operator_control", "turn_0003.json")));
            Assert(Frame(control) == 14 && control.GetProperty("MetricOpening").GetProperty("Frame").GetInt32() == 14 &&
                control.GetProperty("ArchiveSeatSha256").EnumerateArray().All(x =>
                    x.GetProperty("Sha256").GetString() == f.Digest($"empire_{x.GetProperty("Seat").GetInt32()}/human_view.json.gz")),
                "Control proof refers to a different frame or different player bytes.");
            var proof = f.Window;
            Assert(proof.EnumerateObject().Count() == 7 && proof.GetProperty("Schema").GetInt32() == 1 &&
                proof.GetProperty("Mode").GetString() == "BeforePlayerOpening" && proof.GetProperty("Turn").GetInt32() == 3 &&
                Frame(proof.GetProperty("Basis")) == 11 && proof.GetProperty("Basis").EnumerateObject().Count() == 2 &&
                Frame(f.Read(overview)) == 14 && !proof.GetRawText().Contains("fixture", StringComparison.Ordinal),
                "Incorrect window identity or exposed header.");
            foreach (var (key, name, frame) in new[] { ("Summary", summary, 12), ("Grid", grid, 13), ("Player", overview, 14) })
            {
                var sample = proof.GetProperty(key);
                Assert(sample.EnumerateObject().Count() == 3 && Frame(sample) == frame &&
                    sample.GetProperty("CapturedAtUtc").GetDateTimeOffset() == DateTimeOffset.UnixEpoch.AddSeconds(frame) &&
                    sample.GetProperty("Sha256").GetString() == f.Digest(name), "File clock or serialized digest mismatch.");
            }
            var mark = JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(Path.Combine(f.Map, status)));
            Assert(mark.GetProperty("RequestedSandboxFrame").GetInt32() == 11 &&
                mark.GetProperty("MapSandboxFrame").GetInt32() == 13, "Map mislabeled as a player input.");
        });
        run(prefix + "observer-only battles stay outside player views and the normal grid cadence", () =>
        {
            using var f = new OpeningRun295();
            f.Policy.FullHexSnapshotEveryNTurns = 0;
            f.Feed.PlayerBattle = false;
            var start = f.Open();
            Assert(string.Join(" ", f.Feed.Reads) == ordinary &&
                start.Views.Values.All(v => v.Military.ActiveBattles.Count == 0 && v.Map.ExploredTileCount == 1) &&
                f.Window.GetProperty("Grid").ValueKind == JsonValueKind.Null && !File.Exists(f.FileAt(grid)) &&
                File.Exists(f.FileAt(summary)) && File.Exists(Path.Combine(f.Map, latest)), "Observer leaked or cadence changed.");
        });
        foreach (int ticks in new[] { -1, 0 })
            run(prefix + (ticks == 0 ? "exact same publication" : "earlier observation on the same frame"), () =>
            {
                using var f = new OpeningRun295();
                f.Feed.EditObserver = (full, sample) => { if (full) Stamp(sample, 14, ticks); };
                var start = f.Open();
                var sample = f.Window.GetProperty("Grid");
                Assert(Frame(sample) == 14 && sample.GetProperty("CapturedAtUtc").GetDateTimeOffset() ==
                    start.Game.CapturedAtUtc.AddTicks(ticks), "Different publication times were conflated.");
            });

        run(prefix + "two observer 503 responses keep the same player read and do not retry", () =>
        {
            using var f = new OpeningRun295();
            f.Feed.MissObserver = true;
            var start = f.Open();
            Assert(string.Join(" ", f.Feed.Reads) == ordinary && start.Game.ReadFrame() == 14 &&
                start.Views[1].Military.ActiveBattles.Single().BattleGuid == 99 && Frame(f.Read(overview)) == 14 &&
                f.Window.GetProperty("Grid").ValueKind == JsonValueKind.Null &&
                f.Window.GetProperty("Summary").ValueKind == JsonValueKind.Null &&
                !File.Exists(Path.Combine(f.Map, latest)), "Observer outage altered player data.");
        });
        foreach (var (name, edit) in new (string, Action<SpectatorGodViewDto>)[]
        {
            ("later frame", s => Stamp(s, 15, 0)),
            ("later UTC", s => Stamp(s, 14, 1)),
            ("earlier than summary", s => Stamp(s, 11, 0)),
            ("different load", s => s.Overview.LoadId = "other"),
            ("different seat clock", s => s.MajorEmpireViews[0].Meta.CapturedAtUtc = DateTimeOffset.UnixEpoch),
            ("revived player", s => { s.Overview.MajorEmpires[1].IsAlive = false; s.MajorEmpireViews[1].Meta.IsAlive = false; })
        })
            run(prefix + "bad observer data cannot change the approved players: " + name, () =>
            {
                using var f = new OpeningRun295();
                f.Feed.EditObserver = (full, sample) => { if (full) edit(sample); };
                var start = f.Open();
                Assert(string.Join(" ", f.Feed.Reads) == ordinary && start.Living.Count == 2 &&
                    start.Views[1].Military.ActiveBattles.Single().BattleGuid == 99 &&
                    f.Window.GetProperty("Grid").ValueKind == JsonValueKind.Null &&
                    Frame(f.Window.GetProperty("Summary")) == 12 && !File.Exists(f.FileAt(grid)) &&
                    !File.Exists(Path.Combine(f.Map, latest)), "An observer error contaminated a player decision.");
            });

        run(prefix + "barrier and mixed-clock retries repeat the players only", () =>
        {
            using var f = new OpeningRun295();
            f.Feed.SkewSeat = f.Feed.Busy = true;
            var start = f.Open();
            Assert(f.Feed.Groups == 4 && f.Feed.Registers == 2 &&
                f.Feed.Reads.Count(v => v == "summary") == 1 && f.Feed.Reads.Count(v => v == "grid") == 1 &&
                start.Views.Values.All(v => v.Meta.SandboxFrame == 16 && v.Meta.SeatObservationSequence == 4) &&
                Frame(f.Window.GetProperty("Player")) == 16 && Frame(f.Window.GetProperty("Basis")) == 11,
                "Retry mixed player clocks or repeated the observer work.");
        });
        run(prefix + "death after the spectator read keeps the original controller assignment", () =>
        {
            using var f = new OpeningRun295();
            f.Feed.DropSecond = true;
            var start = f.Open();
            PlayerControlAudit.Validate(start.Game, start.Authority!, start.Views, [0, 1], f.Policy);
            Assert(start.Living.Single().EmpireIndex == 0 && start.Views.Single().Key == 0 &&
                !f.Feed.Reads.Contains("player1") && Frame(f.Window.GetProperty("Grid")) == 13,
                "A later death was ignored or the earlier map was lost.");
        });
        run(prefix + "an invalid controller stops publication without replacing a good map", () =>
        {
            using var f = new OpeningRun295();
            Directory.CreateDirectory(f.Map);
            File.WriteAllText(Path.Combine(f.Map, latest), "prior");
            f.Feed.EditRegister = state => state.Empires[1].IsLlmControlled = false;
            ExpectBlocked(() => f.Open());
            Assert(!File.Exists(f.FileAt(overview)) && !File.Exists(f.FileAt(summary)) && !File.Exists(f.FileAt(grid)) &&
                !File.Exists(f.FileAt(window)) && File.ReadAllText(Path.Combine(f.Map, latest)) == "prior",
                "An invalid opening published provisional files.");
        });
        run(prefix + "an earlier player clock cannot be certified by an observer", () =>
        {
            using var f = new OpeningRun295();
            f.Feed.EditPlayer = player => player.CapturedAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(10);
            ExpectBlocked(() => f.Open());
            Assert(!File.Exists(f.FileAt(overview)) && !File.Exists(f.FileAt(window)), "Player UTC regressed.");
        });
        run(prefix + "a blocked mandatory header leaves the window pending", () =>
        {
            using var f = new OpeningRun295();
            Directory.CreateDirectory(f.FileAt(overview));
            try { f.Open(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Assert(f.Window.GetProperty("Mode").GetString() == "Pending" &&
                    !File.Exists(f.FileAt(grid)) && !File.Exists(Path.Combine(f.Map, latest)), "Partial publication.");
                return;
            }
            throw new Exception("A mandatory header failure was ignored.");
        });
        run(prefix + "a failed optional publication cannot claim a digest or block the player opening", () =>
        {
            using var f = new OpeningRun295();
            Directory.CreateDirectory(f.FileAt(grid));
            var start = f.Open();
            Assert(Frame(f.Read(overview)) == start.Game.ReadFrame() && f.Window.GetProperty("Grid").ValueKind ==
                JsonValueKind.Null && File.Exists(Path.Combine(f.Map, latest)), "A failed file got a digest or stopped the player.");
        });
        run(prefix + "cancellation before the grid cancels the whole opening", () =>
        {
            using var f = new OpeningRun295();
            using var cancel = new CancellationTokenSource();
            f.Feed.AfterSummary = cancel.Cancel;
            try { f.Open(ct: cancel.Token); }
            catch (OperationCanceledException)
            {
                Assert(f.Feed.Reads.Last() == "summary" && f.Feed.Groups == 1 &&
                    !File.Exists(f.FileAt(overview)), "Cancellation scheduled another read.");
                return;
            }
            throw new Exception("Caller cancellation was swallowed.");
        });

        foreach (string kind in new[] { "first", "attach", "handoff", "restore", "interrupted" })
            run(prefix + "preserves the original " + kind + " opening", () =>
            {
                using var f = new OpeningRun295(kind == "first" ? 1 : 3);
                var start = f.Open(handoff: kind == "handoff", resumed: kind == "interrupted",
                    restoring: kind == "restore", completed: kind == "attach" ? 0 : 1);
                bool pinned = kind is "handoff" or "restore" or "interrupted";
                string expected = "overview compact0 compact1 overview player0 player1" +
                    (pinned ? "" : " barrier") + (kind == "interrupted" ? "" : " summary grid");
                Assert(start.Game.ReadFrame() == 14 && string.Join(" ", f.Feed.Reads) == expected &&
                    !File.Exists(f.FileAt(window)) && File.Exists(f.FileAt(overview)) == (kind != "interrupted"),
                    "A protected opening changed order or overwrote an interrupted turn.");
            });
    }
}
