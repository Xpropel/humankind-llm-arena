using System.IO.Compression;
using System.Net;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    // No live HTTP client, sessions, player prompts or saved records.
    private sealed class MapFeed294 : HttpMessageHandler
    {
        internal int Reads;
        internal Func<bool, HttpResponseMessage> Reply = _ => throw new Exception("No synthetic reply.");

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            bool full = ++Reads % 2 == 0;
            string query = full ? "?includeHexes=true&fresh=false" : "?includeHexes=false&fresh=false";
            Assert(req.Method == HttpMethod.Get && req.RequestUri!.AbsolutePath == "/api/v1/spectator/god-view" &&
                req.RequestUri.Query == query && req.Headers.GetValues("X-Arena-Game").Single() == "fixture" &&
                req.Headers.GetValues("X-Arena-Session").Single() == "active", "Unexpected request or unbound read.");
            return Task.FromResult(Reply(full));
        }
    }

    private static void MapArchive294Tests(Action<string, Action> run)
    {
        OpeningFreshness295Tests(run);
        const string latest = "god_world_map_latest.json";
        const string first = "god_static_topography_turn0001.json";
        const string atlas = "god_world_atlas_latest.md";
        const string status = "god_world_map_status.json";
        const string summary = "god_view_summary.json.gz";
        const string full = "god_view_full_hexes.json.gz";
        static GameOverviewDto Frame(int turn, int tick = 0, int count = 2) => new()
        {
            GameId = "fixture", LoadId = "active", Turn = turn, SandboxFrame = 10 * turn,
            IsInGame = true, NumberOfMajorEmpires = count, WorldWidth = 3, WorldHeight = 2,
            WorldWrap = false, WorldSeed = 17, PluginVersion = ArenaRelease.Current,
            MajorEmpires = Enumerable.Range(0, count).Select(i => new EmpireSummaryDto { EmpireIndex = i, IsAlive = true }).ToList(),
            CapturedAtUtc = DateTimeOffset.UnixEpoch.AddDays(turn).AddTicks(tick)
        };

        static SpectatorGodViewDto Sample(int turn, bool grid, int tick = 0, int advance = 0, int count = 2)
        {
            var g = Frame(turn, tick, count);
            g.SandboxFrame += advance;
            var sample = new SpectatorGodViewDto { Overview = g, HexTilesIncluded = grid };
            foreach (int seat in Enumerable.Range(0, count))
                sample.MajorEmpireViews.Add(new()
                {
                    Meta = new()
                    {
                        Turn = turn, SandboxFrame = g.SandboxFrame!.Value, CapturedAtUtc = g.CapturedAtUtc,
                        GameId = g.GameId, LoadId = g.LoadId, EmpireIndex = seat, NumberOfMajorEmpires = count,
                        IsAlive = true, WorldWidth = 3, WorldHeight = 2, WorldWrap = false
                    },
                    Map = new() { HexTilesIncluded = grid }
                });
            if (grid)
                foreach (int i in Enumerable.Range(0, 6).Reverse())
                    sample.AllGodHexTiles.Add(new()
                    {
                        TileIndex = i, Column = i % 3, Row = i / 3, VisibilityState = "GodOmniscient",
                        TerrainType = "TerrainType_Forest"
                    });
            return sample;
        }

        static void Dead(SpectatorGodViewDto sample, int index)
        {
            sample.Overview.MajorEmpires.Single(x => x.EmpireIndex == index).IsAlive = false;
            sample.MajorEmpireViews.Single(x => x.Meta.EmpireIndex == index).Meta.IsAlive = false;
        }
        static HttpResponseMessage Ok(SpectatorGodViewDto sample) =>
            new() { Content = new StringContent(JsonSerializer.Serialize(sample)) };
        static string Map(MatchTelemetryRecorder rec, string name) => Path.Combine(rec.RunDirectory, "maps", "god_view", name);
        static string Snapshot(MatchTelemetryRecorder rec, int turn, string name) =>
            Path.Combine(rec.RunDirectory, "turns", $"turn_{turn:D4}", name);
        static JsonElement Read(string path) => JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(path));
        static JsonElement Unpack(string path)
        {
            using var file = File.OpenRead(path);
            using var stream = new GZipStream(file, CompressionMode.Decompress);
            return JsonSerializer.Deserialize<JsonElement>(stream);
        }
        static void Fixture(Action<MatchTelemetryRecorder, ArenaMatchRunner, MapFeed294> test)
        {
            var dir = Directory.CreateTempSubdirectory("map294-");
            try
            {
                var config = new ArenaMatchConfig { RunsOutputDirectory = dir.FullName };
                var rec = new MatchTelemetryRecorder(config);
                var feed = new MapFeed294();
                using var client = new BridgeApiClient(new HttpClient(feed) { BaseAddress = new Uri("http://fixture.invalid/") });
                client.BindLiveMatch(Frame(1));
                test(rec, new ArenaMatchRunner(config, client, null!, null!), feed);
                Assert(!Directory.EnumerateFiles(dir.FullName, "*.tmp", SearchOption.AllDirectories).Any(),
                    "A pending map draft escaped publication.");
            }
            finally { dir.Delete(true); }
        }
        static void Take(MatchTelemetryRecorder rec, ArenaMatchRunner runner, MapFeed294 feed, int turn,
            Func<bool, HttpResponseMessage>? reply = null, bool save = true, GameOverviewDto? opening = null)
        {
            int before = feed.Reads;
            feed.Reply = reply ?? (grid => Ok(Sample(turn, grid)));
            runner.CaptureSpectatorOpeningAsync(rec, opening ?? Frame(turn), turn, save, default).GetAwaiter().GetResult();
            Assert(feed.Reads == before + 2, "Missing spectator request or unplanned retry.");
        }

        run("MapArchive294 publishes a full ordered grid and separate opening snapshots", () => Fixture((rec, runner, feed) =>
        {
            Take(rec, runner, feed, 1);
            var map = Read(Map(rec, latest));
            var state = Read(Map(rec, status));
            Assert(map.GetProperty("Turn").GetInt32() == 1 && map.GetProperty("SandboxFrame").GetInt32() == 10 &&
                map.GetProperty("CapturedAtUtc").GetDateTimeOffset() == Frame(1).CapturedAtUtc &&
                map.GetProperty("TotalTiles").GetInt32() == 6 && map.GetProperty("HexCellCount").GetInt32() == 6 &&
                map.GetProperty("HexCells").EnumerateArray().Select(x => x.GetProperty("TileIndex").GetInt32())
                    .SequenceEqual(Enumerable.Range(0, 6)) &&
                File.ReadAllBytes(Map(rec, latest)).SequenceEqual(File.ReadAllBytes(Map(rec, first))) &&
                File.ReadAllText(Map(rec, atlas)).Contains("6/6") &&
                state.GetProperty("Status").GetString() == "Published" &&
                state.GetProperty("MapAlignment").GetString() == "ExactCapture" &&
                state.GetProperty("MapSandboxFrame").GetInt32() == 10 &&
                !state.TryGetProperty("GameId", out _) && !state.TryGetProperty("LoadId", out _) &&
                !map.TryGetProperty("GameId", out _) && !map.TryGetProperty("LoadId", out _) &&
                Unpack(Snapshot(rec, 1, full)).GetProperty("AllGodHexTiles").GetArrayLength() == 6 &&
                Unpack(Snapshot(rec, 1, summary)).GetProperty("AllGodHexTiles").GetArrayLength() == 0,
                "Missing full map, exposed identity or mixed archive layers.");
        }));

        run("MapArchive294 full 503 preserves the last three files and records pending refresh", () => Fixture((rec, runner, feed) =>
        {
            Take(rec, runner, feed, 1);
            var old = new[] { latest, first, atlas }.ToDictionary(x => x, x => File.ReadAllBytes(Map(rec, x)));
            Take(rec, runner, feed, 2, grid => grid ? new(HttpStatusCode.ServiceUnavailable) : Ok(Sample(2, false)));
            var state = Read(Map(rec, status));
            Assert(old.All(p => p.Value.SequenceEqual(File.ReadAllBytes(Map(rec, p.Key)))) &&
                Read(Map(rec, latest)).GetProperty("SandboxFrame").GetInt32() == 10 &&
                state.GetProperty("RequestedTurn").GetInt32() == 2 && state.GetProperty("RequestedSandboxFrame").GetInt32() == 20 &&
                state.GetProperty("Status").GetString() == "PendingRefresh" &&
                state.GetProperty("MapCapturedAtUtc").ValueKind == JsonValueKind.Null &&
                state.GetProperty("MapSandboxFrame").ValueKind == JsonValueKind.Null &&
                state.GetProperty("MapAlignment").ValueKind == JsonValueKind.Null &&
                File.Exists(Snapshot(rec, 2, summary)) && !File.Exists(Snapshot(rec, 2, full)) &&
                Read(Snapshot(rec, 2, "overview_start.json")).GetProperty("Turn").GetInt32() == 2,
                "A missing full map must not advance or erase the prior map.");
        }));

        run("MapArchive294 compact player views cannot stand in for a god grid", () => Fixture((rec, runner, feed) =>
        {
            var stripped = Sample(1, false);
            LiveMapDatabase.WriteGodViewArchive(rec.RunDirectory, stripped, 1);
            Assert(!File.Exists(Map(rec, latest)), "A zero-cell summary was published.");
            stripped.HexTilesIncluded = true;
            stripped.MajorEmpireViews[0].Map.ExploredHexTiles = Sample(1, true).AllGodHexTiles;
            LiveMapDatabase.WriteGodViewArchive(rec.RunDirectory, stripped, 1);
            Assert(!File.Exists(Map(rec, latest)) && !File.Exists(Map(rec, first)) && !File.Exists(Map(rec, atlas)),
                "A union of player views was accepted as omniscient.");
        }));

        run("MapArchive294 a later same-frame capture keeps its own clock without changing snapshot cadence", () =>
            Fixture((rec, runner, feed) =>
        {
            Take(rec, runner, feed, 1);
            var old = File.ReadAllBytes(Map(rec, first));
            Take(rec, runner, feed, 3, grid => Ok(Sample(3, grid, grid ? 2 : 1)), save: false);
            Assert(Read(Map(rec, latest)).GetProperty("CapturedAtUtc").GetDateTimeOffset() == Frame(3, 2).CapturedAtUtc &&
                Read(Map(rec, status)).GetProperty("MapCapturedAtUtc").GetDateTimeOffset() == Frame(3, 2).CapturedAtUtc &&
                Read(Map(rec, status)).GetProperty("MapAlignment").GetString() == "LaterSameFrame" &&
                Read(Map(rec, status)).GetProperty("MapSandboxFrame").GetInt32() == 30 &&
                Read(Snapshot(rec, 3, "overview_start.json")).GetProperty("CapturedAtUtc").GetDateTimeOffset() == Frame(3).CapturedAtUtc &&
                File.Exists(Snapshot(rec, 3, summary)) && !File.Exists(Snapshot(rec, 3, full)) &&
                old.SequenceEqual(File.ReadAllBytes(Map(rec, first))), "Mixed clocks, changed static map or extra full snapshot.");
        }));

        run("MapArchive294 keeps three independent clocks and a complete roster including inactive seats", () =>
            Fixture((rec, runner, feed) =>
        {
            var opening = Frame(3, count: 4);
            opening.MajorEmpires[3].IsAlive = false;
            var compact = Sample(3, false, 2, 3, 4);
            var grid = Sample(3, true, 6, 7, 4);
            Dead(compact, 3);
            Dead(grid, 3);
            Dead(grid, 2);
            grid.MajorEmpireViews.Reverse();
            compact.Overview.MajorEmpires.Reverse();
            Take(rec, runner, feed, 3, fullRead => Ok(fullRead ? grid : compact), opening: opening);
            var saved = Read(Snapshot(rec, 3, "overview_start.json"));
            var shortRead = Unpack(Snapshot(rec, 3, summary)).GetProperty("Overview");
            var longRead = Unpack(Snapshot(rec, 3, full));
            var map = Read(Map(rec, latest));
            var state = Read(Map(rec, status));
            Assert(saved.GetProperty("SandboxFrame").GetInt32() == 30 &&
                saved.GetProperty("CapturedAtUtc").GetDateTimeOffset() == Frame(3).CapturedAtUtc &&
                saved.GetProperty("MajorEmpires")[2].GetProperty("IsAlive").GetBoolean() &&
                shortRead.GetProperty("SandboxFrame").GetInt32() == 33 &&
                shortRead.GetProperty("CapturedAtUtc").GetDateTimeOffset() == Frame(3, 2).CapturedAtUtc &&
                longRead.GetProperty("Overview").GetProperty("SandboxFrame").GetInt32() == 37 &&
                longRead.GetProperty("MajorEmpireViews").GetArrayLength() == 4 &&
                longRead.GetProperty("MajorEmpireViews").EnumerateArray().All(v =>
                    v.GetProperty("Meta").GetProperty("SandboxFrame").GetInt32() == 37 &&
                    v.GetProperty("Meta").GetProperty("CapturedAtUtc").GetDateTimeOffset() == Frame(3, 6).CapturedAtUtc) &&
                map.GetProperty("SandboxFrame").GetInt32() == 37 &&
                map.GetProperty("CapturedAtUtc").GetDateTimeOffset() == Frame(3, 6).CapturedAtUtc &&
                state.GetProperty("Status").GetString() == "Published" &&
                state.GetProperty("RequestedSandboxFrame").GetInt32() == 30 &&
                state.GetProperty("RequestedAtUtc").GetDateTimeOffset() == Frame(3).CapturedAtUtc &&
                state.GetProperty("MapSandboxFrame").GetInt32() == 37 &&
                state.GetProperty("MapCapturedAtUtc").GetDateTimeOffset() == Frame(3, 6).CapturedAtUtc &&
                state.GetProperty("MapAlignment").GetString() == "LaterSameTurn" &&
                !state.TryGetProperty("GameId", out _) && !state.TryGetProperty("LoadId", out _),
                "A spectator sample changed the opening or lost its own frame, seat or capture time.");
        }));

        run("MapArchive294 accepts one later publication for both observer reads without changing cadence", () =>
            Fixture((rec, runner, feed) =>
        {
            Take(rec, runner, feed, 4, grid => Ok(Sample(4, grid, 2, 3)), save: false);
            Assert(File.Exists(Snapshot(rec, 4, summary)) && !File.Exists(Snapshot(rec, 4, full)) &&
                Read(Map(rec, latest)).GetProperty("SandboxFrame").GetInt32() == 43 &&
                Read(Map(rec, status)).GetProperty("MapAlignment").GetString() == "LaterSameTurn",
                "The shared observer publication was discarded or caused an extra snapshot.");
        }));

        run("MapArchive294 missing summary still permits a later complete same-turn map", () =>
            Fixture((rec, runner, feed) =>
        {
            Take(rec, runner, feed, 5, grid => grid ? Ok(Sample(5, true, 4, 2)) : new(HttpStatusCode.ServiceUnavailable));
            Assert(!File.Exists(Snapshot(rec, 5, summary)) && File.Exists(Snapshot(rec, 5, full)) &&
                Read(Map(rec, latest)).GetProperty("SandboxFrame").GetInt32() == 52 &&
                Read(Map(rec, status)).GetProperty("MapAlignment").GetString() == "LaterSameTurn",
                "A failed summary suppressed a valid independent map.");
        }));

        run("MapArchive294 neither clock may regress and a new frame needs a new capture", () =>
            Fixture((rec, runner, feed) =>
        {
            Take(rec, runner, feed, 1);
            var prior = File.ReadAllBytes(Map(rec, latest));
            foreach (var (tick, advance) in new[] { (3, -1), (-1, 4), (4, 1), (1, 3), (2, 3), (0, 3) })
            {
                Take(rec, runner, feed, 2, grid => Ok(grid ? Sample(2, true, tick, advance) : Sample(2, false, 2, 2)));
                Assert(File.Exists(Snapshot(rec, 2, summary)) && !File.Exists(Snapshot(rec, 2, full)) &&
                    prior.SequenceEqual(File.ReadAllBytes(Map(rec, latest))) &&
                    Read(Map(rec, status)).GetProperty("Status").GetString() == "PendingRefresh",
                    "A regressing or contradictory full capture replaced the map.");
            }
            Take(rec, runner, feed, 3, grid => Ok(grid ? Sample(3, true, 1, -1) : Sample(3, false, 1, -1)));
            Assert(!File.Exists(Snapshot(rec, 3, summary)) && !File.Exists(Snapshot(rec, 3, full)),
                "Two internally consistent publications predating the opening were accepted.");
        }));

        run("MapArchive294 rejects a mixed later publication and contradictory life changes", () =>
            Fixture((rec, runner, feed) =>
        {
            Take(rec, runner, feed, 1);
            var prior = File.ReadAllBytes(Map(rec, latest));
            void Reject(SpectatorGodViewDto compact, SpectatorGodViewDto map)
            {
                Take(rec, runner, feed, 2, grid => Ok(grid ? map : compact));
                Assert(!File.Exists(Snapshot(rec, 2, full)) && prior.SequenceEqual(File.ReadAllBytes(Map(rec, latest))) &&
                    Read(Map(rec, status)).GetProperty("MapAlignment").ValueKind == JsonValueKind.Null,
                    "A mixed observation or invalid life change was accepted.");
            }
            var mixedFrame = Sample(2, true, 4, 4);
            mixedFrame.MajorEmpireViews[0].Meta.SandboxFrame = 22;
            Reject(Sample(2, false, 2, 2), mixedFrame);
            var mixedTime = Sample(2, true, 4, 4);
            mixedTime.MajorEmpireViews[0].Meta.CapturedAtUtc = Frame(2, 3).CapturedAtUtc;
            Reject(Sample(2, false, 2, 2), mixedTime);
            var loss = Sample(2, false, 2, 2);
            Dead(loss, 1);
            Reject(loss, Sample(2, true, 4, 4));
            var changed = Sample(2, true, 2, 2);
            Dead(changed, 1);
            Reject(Sample(2, false, 2, 2), changed);
        }));

        run("MapArchive294 rejects foreign, stale, incomplete and ambiguous observations", () => Fixture((rec, runner, feed) =>
        {
            Take(rec, runner, feed, 1);
            var prior = File.ReadAllBytes(Map(rec, latest));
            (string Name, Action<SpectatorGodViewDto> Mutate)[] cases =
            [
                ("game", s => s.Overview.GameId = "other"),
                ("load", s => s.Overview.LoadId = "other"),
                ("turn", s => s.Overview.Turn = 1),
                ("previous frame", s => s.Overview.SandboxFrame--),
                ("later header with earlier seats", s => s.Overview.SandboxFrame++),
                ("unknown clock", s => s.Overview.SandboxFrame = null),
                ("non-UTC", s => s.Overview.CapturedAtUtc = s.Overview.CapturedAtUtc.ToOffset(TimeSpan.FromHours(2))),
                ("seed", s => s.Overview.WorldSeed++),
                ("wrap", s => s.Overview.WorldWrap = true),
                ("shape", s => { s.Overview.WorldWidth = 2; s.Overview.WorldHeight = 3; }),
                ("invalid dimensions", s => s.Overview.WorldWidth = int.MaxValue),
                ("missing sample", s => s.Overview = null!),
                ("no explicit grid", s => s.HexTilesIncluded = false),
                ("empty grid", s => s.AllGodHexTiles.Clear()),
                ("missing last", s => s.AllGodHexTiles.RemoveAt(0)),
                ("duplicate", s => s.AllGodHexTiles[0] = s.AllGodHexTiles[1]),
                ("out of bounds", s => s.AllGodHexTiles[0].TileIndex = 6),
                ("negative", s => s.AllGodHexTiles[1].TileIndex = -1),
                ("column", s => s.AllGodHexTiles[0].Column--),
                ("row", s => s.AllGodHexTiles[0].Row--),
                ("null cell", s => s.AllGodHexTiles[1] = null!),
                ("player projection", s => s.AllGodHexTiles[1].VisibilityState = "LiveVisible"),
                ("grid extraction", s => s.DiagnosticsWarnings.Add("GodView.AllTerritories: fixture")),
                ("other embedded game", s => s.MajorEmpireViews[1].Meta.GameId = "other"),
                ("other embedded load", s => s.MajorEmpireViews[1].Meta.LoadId = "other"),
                ("other embedded time", s => s.MajorEmpireViews[1].Meta.CapturedAtUtc = Frame(2, 1).CapturedAtUtc),
                ("duplicate perspective", s => s.MajorEmpireViews[1].Meta.EmpireIndex = 0),
                ("missing perspective", s => s.MajorEmpireViews.RemoveAt(1)),
                ("no perspectives", s => s.MajorEmpireViews.Clear()),
                ("null perspective", s => s.MajorEmpireViews[0] = null!),
                ("wrong major count", s => s.MajorEmpireViews[1].Meta.NumberOfMajorEmpires = 3),
                ("unexpected player seed", s => s.MajorEmpireViews[1].Meta.WorldSeed = 17),
                ("different source version", s => s.Overview.PluginVersion = "unrelated"),
                ("different seat version", s => s.MajorEmpireViews[1].Meta.BridgeVersion = "unrelated"),
                ("inconsistent seat life", s => s.MajorEmpireViews[1].Meta.IsAlive = false),
                ("missing major", s => s.Overview.MajorEmpires.RemoveAt(0)),
                ("null major", s => s.Overview.MajorEmpires[1] = null!),
                ("duplicate major", s => s.Overview.MajorEmpires[1].EmpireIndex = 0),
                ("out of range major", s => s.Overview.MajorEmpires[1].EmpireIndex = 2),
                ("null roster", s => s.Overview.MajorEmpires = null!)
            ];
            foreach (var (name, mutate) in cases)
            {
                var invalid = Sample(2, true);
                mutate(invalid);
                Take(rec, runner, feed, 2, grid => Ok(grid ? invalid : Sample(2, false)));
                Assert(prior.SequenceEqual(File.ReadAllBytes(Map(rec, latest))) && !File.Exists(Snapshot(rec, 2, full)) &&
                    Read(Map(rec, status)).GetProperty("Status").GetString() == "PendingRefresh",
                    "Invalid spectator publication: " + name);
            }
        }));

        run("MapArchive294 a map cannot predate the opening or the preceding accepted summary", () => Fixture((rec, runner, feed) =>
        {
            Take(rec, runner, feed, 1, grid => Ok(Sample(1, grid, -1)));
            Assert(!File.Exists(Snapshot(rec, 1, summary)) && !File.Exists(Snapshot(rec, 1, full)) &&
                !File.Exists(Map(rec, latest)), "Older observations were recorded.");
            Take(rec, runner, feed, 2, grid => Ok(Sample(2, grid, grid ? 1 : 2)));
            Assert(File.Exists(Snapshot(rec, 2, summary)) && !File.Exists(Snapshot(rec, 2, full)) &&
                !File.Exists(Map(rec, latest)), "A regressing same-frame map was published.");
        }));

        run("MapArchive294 summary failure cannot suppress a valid full read", () => Fixture((rec, runner, feed) =>
        {
            Take(rec, runner, feed, 1, grid => grid ? Ok(Sample(1, true)) : throw new HttpRequestException());
            Assert(!File.Exists(Snapshot(rec, 1, summary)) && File.Exists(Snapshot(rec, 1, full)) &&
                File.Exists(Map(rec, latest)), "The summary was made a prerequisite.");
            Take(rec, runner, feed, 2, grid => Ok(Sample(2, true)));
            Assert(!File.Exists(Snapshot(rec, 2, summary)) && File.Exists(Snapshot(rec, 2, full)),
                "The summary path accepted a full grid.");
        }));

        run("MapArchive294 malformed and timed-out reads retain the previous frame without retry", () => Fixture((rec, runner, feed) =>
        {
            Take(rec, runner, feed, 1);
            Take(rec, runner, feed, 2, grid => grid ? new() { Content = new StringContent("{") } : Ok(Sample(2, false)));
            Take(rec, runner, feed, 3, grid => grid ? throw new TaskCanceledException() : Ok(Sample(3, false)));
            Assert(Read(Map(rec, latest)).GetProperty("Turn").GetInt32() == 1 && File.Exists(Snapshot(rec, 3, summary)) &&
                !File.Exists(Snapshot(rec, 2, full)) && !File.Exists(Snapshot(rec, 3, full)), "Read error advanced the map.");
            Take(rec, runner, feed, 4);
            Assert(Read(Map(rec, latest)).GetProperty("Turn").GetInt32() == 4 &&
                Read(Map(rec, status)).GetProperty("Status").GetString() == "Published", "Publication did not recover.");
        }));

        run("MapArchive294 an interrupted render or blocked rename retains complete canonical JSON", () => Fixture((rec, runner, feed) =>
        {
            Take(rec, runner, feed, 1);
            var old = File.ReadAllBytes(Map(rec, latest));
            var invalid = Sample(3, true);
            invalid.AllGodHexTiles[0].BaseFims = new() { Food = float.NaN };
            Assert(!MatchTelemetryRecorder.OptionalSpectatorFile(() =>
                LiveMapDatabase.WriteGodViewArchive(rec.RunDirectory, invalid, 3)) &&
                old.SequenceEqual(File.ReadAllBytes(Map(rec, latest))), "Partial serialization leaked to the map.");
            File.Delete(Map(rec, atlas));
            Directory.CreateDirectory(Map(rec, atlas));
            Take(rec, runner, feed, 3);
            Assert(old.SequenceEqual(File.ReadAllBytes(Map(rec, latest))) &&
                Read(Map(rec, status)).GetProperty("Status").GetString() == "PendingRefresh" &&
                File.Exists(Snapshot(rec, 3, full)), "One optional publication failure damaged the others.");
        }));

        run("MapArchive294 optional gzip and map-folder errors do not stop opening telemetry", () => Fixture((rec, runner, feed) =>
        {
            File.WriteAllText(Path.Combine(rec.RunDirectory, "maps"), "blocked");
            Directory.CreateDirectory(Snapshot(rec, 1, summary));
            Take(rec, runner, feed, 1);
            Assert(File.Exists(Snapshot(rec, 1, "overview_start.json")) && File.Exists(Snapshot(rec, 1, full)) &&
                !File.Exists(Map(rec, latest)), "An optional error interrupted required telemetry or the independent gzip.");
        }));

        run("MapArchive294 opening overview failure still propagates", () => Fixture((rec, runner, feed) =>
        {
            Directory.CreateDirectory(Snapshot(rec, 1, "overview_start.json"));
            try { Take(rec, runner, feed, 1); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Assert(!File.Exists(Map(rec, latest)), "A failed opening was published.");
                return;
            }
            throw new Exception("A mandatory record was silently lost.");
        }));

        run("MapArchive294 caller cancellation stops between requests", () => Fixture((rec, runner, feed) =>
        {
            using var cancel = new CancellationTokenSource();
            feed.Reply = _ => { cancel.Cancel(); return Ok(Sample(1, false)); };
            try
            {
                runner.CaptureSpectatorOpeningAsync(rec, Frame(1), 1, true, cancel.Token).GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
                Assert(feed.Reads == 1 && !File.Exists(Map(rec, latest)), "A cancelled opening requested or published a map.");
                return;
            }
            throw new Exception("Caller cancellation was swallowed.");
        }));
    }
}
