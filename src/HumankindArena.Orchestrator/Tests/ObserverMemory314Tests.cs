using System.Text.Json;
using HumankindArena.Contracts;
using Clock314 = HumankindLLMBridge.ObserverClock;
using Projection314 = HumankindLLMBridge.ObserverProjection;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    // SnapshotSyncHook depends on the game. Pin this offline copy to its actual
    // method body below, and use the linked production filters and cache helper.
    private static EmpireCompleteHumanView LegacySummarySeat314(EmpireCompleteHumanView src)
    {
        CompactDeeds.Project(src,out var projects,out var events);
        return new EmpireCompleteHumanView
        {
            RenameChoices = src.RenameChoices,
            Meta = src.Meta,
            EraAndCulture = src.EraAndCulture,
            Economy = src.Economy,
            Settlements = src.Settlements,
            Technology = src.Technology,
            CultureAndCivics = src.CultureAndCivics,
            Religion = src.Religion,
            Map = new MapVisionState
            {
                TotalWorldTiles = src.Map.TotalWorldTiles,
                ExploredTileCount = src.Map.ExploredTileCount,
                VisibleTileCount = src.Map.VisibleTileCount,
                DetectedTileCount = src.Map.DetectedTileCount,
                HexTilesIncluded = false,
                RawTileYieldsFilteredInBridge = src.Map.RawTileYieldsFilteredInBridge,
                DeedContinentNames = src.Map.DeedContinentNames,
                ExploredTerritories = src.Map.ExploredTerritories,
                ExploredHexTiles = new List<HexTileCompleteState>(),
                VisibleCollectibles = src.Map.VisibleCollectibles
            },
            Military = PublicBattleMarker.WithoutPinLocations(src.Military),
            Diplomacy = src.Diplomacy,
            WondersAndProjects = projects,
            EventsAndNotifications = NarrativeScope.WithoutSites(events),
            LateWarTelemetry = LateMapVisibility.CompactWar(src.LateWarTelemetry),
            LateSocietyEconomy = LateMapVisibility.CompactSociety(src.LateSocietyEconomy),
            IncomingTelegrams = src.IncomingTelegrams,
            MemoryScratchpad = src.MemoryScratchpad,
            ExtractionDurationMs = src.ExtractionDurationMs,
            UnavailableSections = src.UnavailableSections,
            DiagnosticsWarnings = src.DiagnosticsWarnings
        };
    }

    private static void RunObserverMemory314Tests(Action<string, Action> Run)
    {
        static SpectatorGodViewDto Sample(int frame = 40)
        {
            var snapshot = new SpectatorGodViewDto
            {
                Overview = new()
                {
                    IsInGame = true, GameId = "synthetic", Turn = 8, SandboxFrame = frame,
                    WorldWidth = 2, WorldHeight = 2, NumberOfMajorEmpires = 4,
                    CapturedAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(frame)
                }
            };
            foreach (int seat in new[] { 2, 0, 3, 1 })
            {
                snapshot.Overview.MajorEmpires.Add(new() { EmpireIndex = seat, IsAlive = true });
                var view = new EmpireCompleteHumanView
                {
                    Meta = new()
                    {
                        GameId = snapshot.Overview.GameId, Turn = 8, SandboxFrame = frame,
                        WorldWidth = 2, WorldHeight = 2, EmpireIndex = seat, NumberOfMajorEmpires = 4,
                        CapturedAtUtc = snapshot.Overview.CapturedAtUtc.AddTicks(seat + 1),
                        ObservationSequence = frame * 4 + seat, SeatObservationSequence = frame
                    },
                    Map = new()
                    {
                        TotalWorldTiles = 4, ExploredTileCount = 4, VisibleTileCount = seat + 1,
                        DetectedTileCount = 0, HexTilesIncluded = true, RawTileYieldsFilteredInBridge = true,
                        VisibleOccupiedCities = [new()], MapPings = new() { ViewerEmpireIndex = seat },
                        ExploredTerritories = [new() { TerritoryIndex = 7 }]
                    },
                    LateWarTelemetry = new() { OwnArmyStealthDetails = [new() { QueuedPathTileIndices = [0] }] },
                    LateSocietyEconomy = new() { ExploredTransitLinks = [new()] }
                };
                for (int i = 0; i < 4; i++)
                    view.Map.ExploredHexTiles.Add(new()
                    {
                        TileIndex = i, Column = i % 2, Row = i / 2, TerritoryIndex = 7,
                        VisibilityState = i <= seat ? "LiveVisible" : "ExploredFogged",
                        Neighbors = [new() { TileIndex = i ^ 1, Column = (i ^ 1) % 2, Row = i / 2 }]
                    });
                view.Military.ActiveBattles.Add(new()
                {
                    BattleState = "ContenderRound", ViewerBattleSlot = 0,
                    BattleTileIndex = 0, BattleColumn = 0, BattleRow = 0, ArenaSize = -1
                });
                view.WondersAndProjects.CompetitiveDeeds.Add(new()
                {
                    DefinitionName = "SyntheticDeed", DeedType = "PerNaturalWonder",
                    MapTargetName = "SyntheticSite", ViewerFameRewardExact = 2.5m
                });
                view.EventsAndNotifications.PendingNarrativeEvents.Add(new() { TargetColumn = 0, TargetRow = 0 });
                snapshot.MajorEmpireViews.Add(view);
            }
            return snapshot;
        }

        static Dictionary<int, EmpireCompleteHumanView> Source(SpectatorGodViewDto sample) =>
            sample.MajorEmpireViews.ToDictionary(v => v.Meta.EmpireIndex);

        static void Stamp(MatchSnapshotLifetime scope, GameOverviewDto header, Dictionary<int, EmpireCompleteHumanView> seats)
        {
            Assert(scope.TryComplete(scope.BeginCapture(), scope.Request(), header.GameId, 8,
                header.SandboxFrame!.Value, header, seats), "The source publication failed.");
        }

        Run("ObserverMemory314 both builders detach through the original player filter before validation", () =>
        {
            const string root = "src/HumankindLLMBridge/";
            static string Body(string file, string name)
            {
                string code = V065Code(file);
                int method = code.IndexOf("private static EmpireCompleteHumanView " + name + "(", StringComparison.Ordinal);
                Assert(method >= 0, "Missing compact projection.");
                int open = code.IndexOf('{', method);
                int close = code.IndexOf("};", open, StringComparison.Ordinal);
                Assert(open >= 0 && close > open, "Invalid compact projection body.");
                return string.Join(" ", code[open..(close + 2)].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            }
            Assert(Body(root + "SnapshotSyncHook.cs", "CloneWithoutHexes") ==
                Body("src/HumankindArena.Orchestrator/Tests/ObserverMemory314Tests.cs", "LegacySummarySeat314"),
                "The offline compact projection no longer matches the Bridge.");
            string path = V065Code(root + "SnapshotSyncHook.SingleSeat.cs");
            int build = path.IndexOf("CompleteHumanStateExtractor.BuildGodView(overview, views, includeHexes)", StringComparison.Ordinal);
            int detach = path.IndexOf("if (!includeHexes && !ObserverProjection.DetachSummary(built, CloneWithoutHexes)) return null;", StringComparison.Ordinal);
            int check = path.IndexOf("return ObserverProjection.Check(overview, built, includeHexes);", StringComparison.Ordinal);
            const string project = "BuildObserverProjection(source.Header, source.Seats, includeHexes)";
            Assert(build >= 0 && build < detach && detach < check && path.Contains(project, StringComparison.Ordinal) &&
                V065Code(root + "SnapshotSyncHook.Observer.cs").Contains(project, StringComparison.Ordinal) &&
                path.Contains("v.Map?.HexTilesIncluded == true ? CloneWithoutHexes(v) : v", StringComparison.Ordinal),
                "A builder bypasses the shared guard or a full response lost per-request filtering.");
        });

        Run("ObserverMemory314 eager summary releases four tile graphs without moving the source clocks", () =>
        {
            var scope = new MatchSnapshotLifetime("synthetic");
            var summary = Sample();
            var source = Source(summary);
            var captured = summary.MajorEmpireViews;
            var original = JsonSerializer.SerializeToUtf8Bytes(captured);
            int calls = 0;
            Assert(Projection314.DetachSummary(summary, v => { calls++; return LegacySummarySeat314(v); }) &&
                calls == 4 && !ReferenceEquals(summary.MajorEmpireViews, captured) &&
                Projection314.Check(summary.Overview, summary, false) == summary &&
                original.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(captured)),
                "An unpublished summary damaged or reused its source.");
            var clock = new Clock314(new(), new(), new(), 8, 40, 3, 1, 40);
            Assert(!clock.Covers(summary.Overview, source), "The eager timestamp mismatch was hidden.");
            Stamp(scope, summary.Overview, source);
            Assert(clock.Covers(summary.Overview, source) && clock.Covers(summary.Overview, Source(summary)),
                "The compact rows missed the final load and capture timestamp.");
            foreach (var seat in summary.MajorEmpireViews)
            {
                var full = source[seat.Meta.EmpireIndex];
                Assert(ReferenceEquals(seat.Meta, full.Meta) && seat.Meta.LoadId == scope.LoadId &&
                    seat.Meta.SeatObservationSequence == 40 && !ReferenceEquals(seat, full) &&
                    !ReferenceEquals(seat.Map, full.Map) && !ReferenceEquals(seat.Map.ExploredHexTiles, full.Map.ExploredHexTiles) &&
                    !seat.Map.HexTilesIncluded && seat.Map.ExploredHexTiles.Count == 0 && full.Map.ExploredHexTiles.Count == 4 &&
                    seat.Map.VisibleTileCount == seat.Meta.EmpireIndex + 1 && seat.Map.ExploredTileCount == 4 &&
                    seat.Map.DetectedTileCount == 0 && seat.Map.RawTileYieldsFilteredInBridge == true,
                    "A tile list, a seat-specific counter or a publication identity changed.");
                Assert(PublicBattleMarker.CompactSafe(seat) && seat.Map.VisibleOccupiedCities == null && seat.Map.MapPings == null &&
                    seat.EventsAndNotifications.PendingNarrativeEvents.Single().TargetColumn == null &&
                    seat.WondersAndProjects.CompetitiveDeeds.Single().MapTargetName == null &&
                    seat.WondersAndProjects.CompetitiveDeeds.Single().ViewerFameRewardExact == 2.5m &&
                    seat.LateWarTelemetry.OwnArmyStealthDetails.Single().QueuedPathTileIndices == null &&
                    seat.LateSocietyEconomy.ExploredTransitLinks == null &&
                    full.Military.ActiveBattles.Single().BattleTileIndex == 0 && full.Map.MapPings != null,
                    "A map-dependent fact escaped or a full row lost its location.");
            }
            var expected = JsonSerializer.SerializeToUtf8Bytes(captured.Select(LegacySummarySeat314).ToList());
            Assert(expected.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(summary.MajorEmpireViews)),
                "The filtered seat rows differ from the former response-time projection.");
        });

        Run("ObserverMemory314 lazy summary keeps the old grid and a later full capture independent", () =>
        {
            static void AddGrid(SpectatorGodViewDto snapshot)
            {
                for (int i = 0; i < 4; i++)
                    snapshot.AllGodHexTiles.Add(new()
                    {
                        TileIndex = i, Column = i % 2, Row = i / 2, VisibilityState = "GodOmniscient"
                    });
                Assert(Projection314.Check(snapshot.Overview, snapshot, true) == snapshot, "Invalid full grid fixture.");
            }

            var scope = new MatchSnapshotLifetime("synthetic");
            var prior = Sample(36);
            Stamp(scope, prior.Overview, Source(prior));
            AddGrid(prior);
            var saved = JsonSerializer.SerializeToUtf8Bytes(prior);
            var summary = Sample();
            var source = Source(summary);
            Stamp(scope, summary.Overview, source);
            var next = new SpectatorGodViewDto { Overview = summary.Overview, MajorEmpireViews = summary.MajorEmpireViews };
            var wait = new HumankindLLMBridge.BattleWaitPublication(scope, 8, 40, source);
            Assert(Projection314.DetachSummary(summary, LegacySummarySeat314) &&
                Projection314.Check(summary.Overview, summary, false) == summary &&
                Clock314.Cached(false, summary, prior) == summary && Clock314.Cached(true, summary, prior) == prior &&
                saved.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(prior)) && !Projection314.CanServe(summary, true),
                "A summary displaced the retained map, changed its clock or became a full response.");
            AddGrid(next);
            Assert(Clock314.Cached(true, next, prior) == next && next.MajorEmpireViews.Count == 4 &&
                next.MajorEmpireViews.All(v => v.Map.HexTilesIncluded && v.Map.ExploredHexTiles.Count == 4 &&
                    ReferenceEquals(v, source[v.Meta.EmpireIndex]) && ReferenceEquals(v, wait.Candidate(scope, v.Meta.EmpireIndex))),
                "A full publication or battle wait candidate lost the original player page.");
            var reload = new MatchSnapshotLifetime(scope.GameId);
            var latest = Sample();
            Stamp(reload, latest.Overview, Source(latest));
            Assert(Projection314.DetachSummary(latest, LegacySummarySeat314) &&
                !Projection314.CanServe(Clock314.Cached(true, latest, next), true) && wait.Candidate(reload, 0) == null,
                "A same-game, same-frame reload inherited old evidence.");
        });

        Run("ObserverMemory314 a late bad seat cannot publish a partial replacement", () =>
        {
            Action<EmpireCompleteHumanView>[] invalid =
            [
                v => v.Meta = null!,
                v => v.Meta = new() { EmpireIndex = v.Meta.EmpireIndex, SandboxFrame = v.Meta.SandboxFrame },
                v => v.Map = null!,
                v => v.Map.ExploredHexTiles = null!,
                v => v.Map.HexTilesIncluded = true,
                v => v.Map.ExploredHexTiles.Add(new())
            ];
            foreach (var damage in invalid)
            {
                var summary = Sample();
                var before = summary.MajorEmpireViews;
                int calls = 0;
                Assert(!Projection314.DetachSummary(summary, v =>
                {
                    var projected = LegacySummarySeat314(v);
                    if (++calls == 4) damage(projected);
                    return projected;
                }) && calls == 4 && ReferenceEquals(before, summary.MajorEmpireViews) &&
                    before.All(v => v.Map.HexTilesIncluded && v.Map.ExploredHexTiles.Count == 4),
                    "A failed last projection replaced some of the source rows.");
            }
            var crossed = Sample();
            Assert(!Projection314.DetachSummary(crossed, _ => LegacySummarySeat314(crossed.MajorEmpireViews[0])) &&
                !Projection314.DetachSummary(crossed, v => v) && !Projection314.DetachSummary(crossed, _ => null!),
                "A foreign seat, full page or missing projection entered a summary.");
        });

        Run("ObserverMemory314 malformed grids and incomplete input stay unavailable", () =>
        {
            Action<SpectatorGodViewDto>[] invalid =
            [
                g => g.HexTilesIncluded = true,
                g => g.AllGodHexTiles.Add(new()),
                g => g.AllGodHexTiles = null!,
                g => g.MajorEmpireViews = null!,
                g => g.MajorEmpireViews[0] = null!,
                g => g.MajorEmpireViews[0].Meta = null!,
                g => g.MajorEmpireViews[0].Map = null!,
                g => g.MajorEmpireViews[0].Map.HexTilesIncluded = false
            ];
            foreach (var damage in invalid)
            {
                var summary = Sample();
                damage(summary);
                var rows = summary.MajorEmpireViews;
                Assert(!Projection314.DetachSummary(summary, _ => throw new InvalidOperationException("Unexpected clone.")) &&
                    ReferenceEquals(rows, summary.MajorEmpireViews), "An unverified summary was silently repaired.");
            }
            var wrongHeader = Sample();
            Assert(Projection314.DetachSummary(wrongHeader, LegacySummarySeat314) &&
                Projection314.Check(Sample().Overview, wrongHeader, false) == null,
                "A different observation supplied the header even with equal values.");
        });

        Run("ObserverMemory314 compact rows need no second projection and do not share tile lists", () =>
        {
            var summary = Sample();
            var mixed = summary.MajorEmpireViews;
            mixed[0] = LegacySummarySeat314(mixed[0]);
            int count = 0;
            Assert(Projection314.DetachSummary(summary, v => { count++; return LegacySummarySeat314(v); }) &&
                count == 3 && ReferenceEquals(mixed[0], summary.MajorEmpireViews[0]), "The compact row was projected twice.");
            var earlier = summary.MajorEmpireViews;
            Assert(Projection314.DetachSummary(summary, _ => throw new InvalidOperationException("Second clone.")) &&
                earlier.SequenceEqual(summary.MajorEmpireViews), "Repeated compact projection mutated a seat.");
            var visible = summary.MajorEmpireViews[1];
            mixed[1].Map.ExploredHexTiles[0].Neighbors[0].HasRidge = true;
            Assert(visible.Map.ExploredHexTiles.Count == 0 && !ReferenceEquals(visible.Map, mixed[1].Map),
                "A compact row retained the live tile container.");
        });
    }
}
