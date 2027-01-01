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
                Ordered(single, "if (!CompleteHumanStateExtractor.TileCoverage(gameSnap, worldSnap).Complete) return;",
                    "if (fullPublished && gameSnap != null)", "_cachedFullViews.TryGetValue(",
                    open, "!grid.Complete", "ExtractEmpireHumanView(", close, "_cachedFullViews",
                    open, "!grid.Complete", "ExtractEmpireHumanView(", close, "_cachedFullViews") &&
                new[] { sync, late }.All(code => Ordered(code, "fullPublished =", "CaptureAllInsideSafeBoundary(",
                    "ProcessPendingSingleSeatOnSyncThread(activeScope, pendingSingles, fullPublished)")),
                "A partial capture can reach a publication, a fresh single seat or an older cache entry.");
        });
    }
}
