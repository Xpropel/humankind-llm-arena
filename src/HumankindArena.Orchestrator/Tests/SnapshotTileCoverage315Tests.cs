using HumankindArena.Contracts;
using Coverage315 = HumankindLLMBridge.SnapshotTileCoverage;
using Projection315 = HumankindLLMBridge.ObserverProjection;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSnapshotTileCoverage315Tests(Action<string, Action> Run)
    {
        Run("SnapshotTileCoverage315 requires a whole grid and both sight masks", () =>
        {
            var six = new int[6];
            var five = new int[5];
            var one = new int[1];
            var invalid = new Coverage315[]
            {
                default, new(0, 2, Array.Empty<int>(), six, six), new(-3, -2, six, six, six),
                new(int.MaxValue, int.MaxValue, one, one, one),
                new(3, 2, null!, six, six), new(3, 2, Array.Empty<int>(), six, six),
                new(3, 2, five, six, six), new(3, 2, new int[7], new int[7], new int[7]),
                new(3, 2, six, null!, six), new(3, 2, six, six, null!),
                new(3, 2, six, five, six), new(3, 2, six, six, five)
            };
            Assert(invalid.All(x => !x.Complete && !x.Matches(x)), "Incomplete sight inputs passed as observations.");
            Assert(new Coverage315(1, 1, one, one, one).Complete &&
                new Coverage315(3, 2, six, new int[8], new int[7]).Complete,
                "A covered grid was rejected because the masks were zero or had spare capacity.");
        });

        Run("SnapshotTileCoverage315 rejects a backing array change at an unchanged frame", () =>
        {
            var tiles = new byte[6];
            var explored = new int[6];
            var visible = new int[6];
            var start = new Coverage315(3, 2, tiles, explored, visible);
            Assert(start.Matches(new(3, 2, tiles, explored, visible)) &&
                !start.Matches(new(2, 3, tiles, explored, visible)) &&
                !start.Matches(new(3, 2, new byte[6], explored, visible)) &&
                !start.Matches(new(3, 2, tiles, new int[6], visible)) &&
                !start.Matches(new(3, 2, tiles, explored, new int[6])) &&
                !start.Matches(default), "A replacement grid reused an earlier sample.");
        });

        Run("SnapshotFingerprint316 recognizes only the published game, world and complete sight arrays", () =>
        {
            var game = new object();
            var world = new object();
            var tiles = new byte[6];
            var explored = new int[8];
            var visible = new int[7];
            var grid = new Coverage315(3, 2, tiles, explored, visible);
            var stamp = grid.Bind(game, world);
            Assert(stamp.Matches(game, world, new(3, 2, tiles, explored, visible)) &&
                !stamp.Matches(new object(), world, grid) && !stamp.Matches(game, new object(), grid) &&
                !stamp.Matches(null!, world, grid) && !stamp.Matches(game, null!, grid) &&
                !stamp.Matches(game, world, new(2, 3, tiles, explored, visible)) &&
                !stamp.Matches(game, world, new(3, 2, new byte[6], explored, visible)) &&
                !stamp.Matches(game, world, new(3, 2, tiles, new int[8], visible)) &&
                !stamp.Matches(game, world, new(3, 2, tiles, explored, new int[7])),
                "The same frame or equal zero counts were treated as a common source.");
            var shortGrid = new Coverage315(3, 2, tiles, explored, new int[5]);
            Assert(!stamp.Matches(game, world, default) && !stamp.Matches(game, world, shortGrid) &&
                !shortGrid.Bind(game, world).Matches(game, world, grid) &&
                !grid.Bind(null!, world).Matches(game, world, grid) &&
                !grid.Bind(game, null!).Matches(game, world, grid) &&
                !default(Coverage315.Fingerprint).Matches(game, world, grid),
                "A missing publication or incomplete active grid passed the cache gate.");
            var replacement = new Coverage315(3, 2, tiles, explored, new int[7]);
            var next = replacement.Bind(game, world);
            Assert(!stamp.Matches(game, world, replacement) && next.Matches(game, world, replacement) &&
                !next.Matches(game, world, grid) && stamp.Matches(game, world, grid),
                "A single-seat refresh could merge an older seat into the replacement grid.");
        });

        Run("SnapshotEpoch316 an invalidation between lookup and response blocks only the active overview", () =>
        {
            // InvalidateCache advances the epoch before taking RefreshGate. Model the interval
            // in which the old header and every backing array are still present.
            var game = new object();
            var world = new object();
            var grid = new Coverage315(1, 1, new byte[1], new int[1], new int[1]);
            var stamp = grid.Bind(game, world);
            long epoch = 4, publication = 5;
            bool Active() => stamp.Matches(game, world, grid) && publication > System.Threading.Volatile.Read(ref epoch);
            var retained = new SpectatorGodViewDto { Overview = new GameOverviewDto {
                GameId = "sample", LoadId = "load", Turn = 9, SandboxFrame = 20,
                CapturedAtUtc = DateTimeOffset.UnixEpoch } };
            Assert(Active(), "The initial lookup rejected a newer publication.");
            System.Threading.Interlocked.Exchange(ref epoch, 6);
            Assert(!Active() && ReferenceEquals(HumankindLLMBridge.ObserverClock.Cached(false, retained, null!), retained) &&
                retained.Overview.CapturedAtUtc == DateTimeOffset.UnixEpoch,
                "The active response survived invalidation or historical replay lost its original stamp.");
            publication = 6;
            Assert(!Active(), "A publication equal to the invalidating sequence was considered fresh.");
            publication = 7;
            Assert(Active(), "A later publication on the same grid remained unavailable.");
        });

        Run("SnapshotTileCoverage315 keeps a failed generation pending and accepts a real four-seat zero on retry", () =>
        {
            var scope = new MatchSnapshotLifetime("synthetic-grid");
            var grid = new Coverage315(3, 2, new byte[6], new int[6], new int[6]);
            var header = new GameOverviewDto
            {
                GameId = scope.GameId, IsInGame = true, Turn = 1, SandboxFrame = 0,
                NumberOfMajorEmpires = 4, WorldWidth = 3, WorldHeight = 2,
                CapturedAtUtc = DateTimeOffset.UnixEpoch
            };
            var pages = new Dictionary<int, EmpireCompleteHumanView>();
            foreach (int id in new[] { 3, 1, 0, 2 })
            {
                header.MajorEmpires.Add(new() { EmpireIndex = id, IsAlive = id != 2 });
                pages.Add(id, new()
                {
                    Meta = new() { GameId = scope.GameId, EmpireIndex = id, IsAlive = id != 2,
                        Turn = 1, SandboxFrame = 0, WorldWidth = 3, WorldHeight = 2, NumberOfMajorEmpires = 4 },
                    Map = new() { HexTilesIncluded = true, TotalWorldTiles = 6,
                        ExploredTileCount = 0, VisibleTileCount = 0, DetectedTileCount = null }
                });
            }
            long generation = scope.Request();
            bool Publish(Coverage315 after)
            {
                long serial = scope.BeginCapture();
                return grid.Matches(after) && scope.TryComplete(serial, generation, scope.GameId, 1, 0, header, pages);
            }
            Assert(!Publish(default) && scope.Completed == 0 && string.IsNullOrEmpty(header.LoadId) &&
                pages.Values.All(p => string.IsNullOrEmpty(p.Meta.LoadId)), "A failed capture stamped a publication.");
            Assert(Publish(grid) && scope.Completed == generation && header.LoadId == scope.LoadId,
                "A valid retry failed after the world became available.");
            var compact = new SpectatorGodViewDto { Overview = header, MajorEmpireViews = pages.Values.ToList() };
            Assert(Projection315.DetachSummary(compact, LegacySummarySeat314) &&
                Projection315.Check(header, compact, false) == compact && compact.MajorEmpireViews.Count == 4 &&
                compact.MajorEmpireViews.All(v => !v.Map.HexTilesIncluded && v.Map.TotalWorldTiles == 6 &&
                    v.Map.ExploredTileCount == 0 && v.Map.VisibleTileCount == 0 && v.Map.DetectedTileCount == null) &&
                pages.Values.All(v => v.Map.HexTilesIncluded) && !pages[2].Meta.IsAlive,
                "A zero, optional detection reading or eliminated seat changed during compact projection.");
        });

        Run("SnapshotTileCoverage315 validates all capture entries before publication and reuses only a committed batch", () =>
        {
            // Unity hooks are outside the offline assembly. Pin the guard and the two dispatch paths.
            const string root = "src/HumankindLLMBridge/";
            string core = V065Code(root + "Extractors/StateExtractorCore.cs");
            string sync = V065Code(root + "SnapshotSyncHook.cs");
            string single = V065Code(root + "SnapshotSyncHook.SingleSeat.cs");
            string observer = V065Code(root + "SnapshotSyncHook.Observer.cs");
            string late = V065Code(root + "SnapshotSyncHook.LateUpdate.cs");
            static bool Ordered(string source, params string[] terms)
            {
                int at = 0;
                foreach (var term in terms)
                {
                    int found = source.IndexOf(term, at, StringComparison.Ordinal);
                    if (found < 0) return false;
                    at = found + term.Length;
                }
                return true;
            }
            const string open = "var grid = CompleteHumanStateExtractor.TileCoverage(gameSnap, worldSnap);";
            const string close = "!grid.Matches(CompleteHumanStateExtractor.TileCoverage(gameSnap, worldSnap))";
            Assert(Ordered(core, "if (!SandboxManager.IsStarted)", "return SnapshotSyncHook.BuildNotInGameOverview();",
                    "if (!TileCoverage(gameSnap, worldSnap).Complete)", "throw new SnapshotSyncHook.SnapshotUnavailableException();",
                    "int tileCount = worldSnap.Tiles.Length;") &&
                Ordered(sync, open, "!grid.Complete", "CompleteHumanStateExtractor.ExtractOverview()", close,
                    "scope.TryComplete(", "_cachedOverview = overview;", "return true;") &&
                Ordered(single, "var batchGrid = CompleteHumanStateExtractor.TileCoverage(gameSnap, worldSnap);",
                    "if (!batchGrid.Complete) return;", "!ReferenceEquals(gameSnap, AISnapshots.Game)",
                    "!ReferenceEquals(worldSnap, AISnapshots.World)", "!batchGrid.Matches(",
                    "resolvedBySeat.TryGetValue(", "if (fullPublished && gameSnap != null)",
                    "_cachedGrid.Matches(gameSnap, worldSnap, batchGrid)", "_cachedFullViews.TryGetValue(",
                    "hit.View.Meta.EmpireIndex == req.EmpireIndex", "hit.View.Meta.LoadId == scope.LoadId",
                    open, "!grid.Complete", "ExtractEmpireHumanView(", close, "_cachedFullViews",
                    open, "!grid.Complete", "ExtractEmpireHumanView(", close, "_cachedFullViews") &&
                new[] { sync, late }.All(code => Ordered(code, "fullPublished =", "CaptureAllInsideSafeBoundary(",
                    "ProcessPendingSingleSeatOnSyncThread(activeScope, pendingSingles, fullPublished)")),
                "A partial capture can reach a publication, a fresh single seat or an older cache entry.");
            const string bind = "_cachedGrid = grid.Bind(gameSnap, worldSnap);";
            // The game hook is not part of the offline assembly. Pin the volatile comparison
            // at the final active read, independently of the first check in ReadScope.
            const string newer = "_cachedOverviewSeq > Volatile.Read(ref _invalidationEpoch)";
            Assert(Ordered(sync, "internal static void InvalidateCache()", "Interlocked.CompareExchange(ref _invalidationEpoch,",
                    "lock (RefreshGate)", "_cachedOverview = null;", "private static MatchSnapshotLifetime ReadScope(",
                    newer, "GetOverview(bool fresh)", "ReadScope(fresh)", "SessionController.GetStatus()", "lock (RefreshGate)",
                    "!_cachedOverviewStale && CurrentGridLocked(AISnapshots.Game) && " + newer + ")",
                    "result = ResponseOverview(_cachedOverview", "if (result == null) throw new SnapshotUnavailableException();"),
                "The active overview no longer checks invalidation after the unlocked configuration reads.");
            const string reset = "if (!sameCachedFrame || !_cachedGrid.Matches(gameSnap, worldSnap, grid))";
            const string history = "if (!sameCachedFrame || _lastObserverFullViews == null)";
            Assert(Ordered(sync, "private static void ClearLocked()", "_cachedGrid = default;",
                    "internal static void InvalidateCache()", "_cachedGrid = default;",
                    "private static MatchSnapshotLifetime ReadScope(", "CurrentGridLocked(liveGame)",
                    "GetOverview(bool fresh)", "!_cachedOverviewStale && CurrentGridLocked(AISnapshots.Game)",
                    "ResponseOverview(_cachedOverview", "internal static PlayerObservation Player(",
                    "cached.View.Meta.EmpireIndex == empireIndex", "CurrentGridLocked(liveGame)",
                    "if (matchesLiveFrame || matchesOverviewFrame)", "scope.TryComplete(", bind,
                    "PublishObserverSourceLocked(") &&
                Ordered(observer, "private static bool CurrentGridLocked(", "_cachedGrid.Matches(game, world,",
                    "ReferenceEquals(game, AISnapshots.Game)", "ReferenceEquals(world, AISnapshots.World)",
                    "private static bool CurrentObserverLocked(", "CurrentGridLocked(AISnapshots.Game)",
                    "source.Clock.SameSample(ReadObserverClock())"),
                "A normal overview, observer projection or player read bypassed the active grid.");
            Assert(Ordered(single, reset, "_cachedFullViews = new Dictionary", bind, "_cachedOverviewStale = true;",
                    "_cachedFullViews[empireIndex] = built;", "DropObserverSourceLocked();", history,
                    reset, "_cachedFullViews = new Dictionary", bind, "_cachedOverviewStale = true;",
                    "_cachedFullViews[empireIndex] = observation;", "DropObserverSourceLocked();", history,
                    "GetObserverOverview()", "_cachedOverview ?? _lastObserverOverview",
                    "GetObserverGodView(", "ObserverCacheLocked(includeHexes)", "GetObserverEmpireHumanView(",
                    "_lastObserverFullViews.TryGetValue(empireIndex"),
                "Active seats crossed a replacement grid or cache-only history lost its independent fallback.");
        });
    }
}
