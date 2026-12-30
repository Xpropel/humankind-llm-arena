using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-29 Alpha verification suite (MR28-P1-1 CatalogChanged refresh loop &amp; MR28-P2-3 double bound log):
/// - MR29-Alpha-1: Same-turn CatalogChanged refreshes cleanly once on live viewer-scoped catalog without looping.
/// - MR29-Alpha-2: CatalogChanged fails closed when refresh fails, diverges in turn/seat/frame/queue/def, or engine rejects.
/// - MR29-Alpha-3: PresentationBattleResultAckGatePatch latches bind/skip/fail logs once with single PatchAll site.
/// - MR29-Alpha-4: net472 / C# 7.3 compatibility, pure LF, no BOM, line caps, zero null-coalesce-0/-1, zero silent catches.
/// </summary>
public static class MR29PlacementRefreshAndPatchOnceTests
{
    private const ulong CityGuid = 7267UL;
    private const string DistrictName = "Extension_Base_Science";

    private static readonly string[] AlphaTouchedRelativePaths =
    {
        "src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.Placement.cs",
        "src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.PlacementRefresh.cs",
        "src/HumankindArena.Orchestrator/Tools/Queues/CityQueueWonderPlacement.cs",
        "src/HumankindLLMBridge/Patches/PresentationBattleResultAckGatePatch.cs",
        "src/HumankindArena.Orchestrator/Tests/MR29PlacementRefreshAndPatchOnceTests.cs"
    };

    public static void Register(Action<string, Action> run)
    {
        run("MR29-Alpha-1: CatalogChanged refreshes once on same-turn live catalog change without looping or bypassing guards", () =>
        {
            // Case A: Native L1 catalog omits stale AI-snapshot tile 77 on both view and latest (live MR-28 loop shape).
            var initial = BuildFrame(100, includeCatalogTile77: false);
            var latest = BuildFrame(101, includeCatalogTile77: false);
            int requests = 0;
            int refreshes = 0;
            var result = InspectionAndMetaToolHandler.TryHydrateLivePlacementPreviewAsync(
                initial, 0, 356, "7267", DistrictName, 1, 1,
                (seat, req, _) =>
                {
                    requests++;
                    Assert(seat == 0 && req.SettlementGuid == CityGuid && req.DistrictDefinitionName == DistrictName &&
                           req.BreakdownColumn == 1 && req.BreakdownRow == 1,
                        "Preview request must preserve viewer seat, city, definition, and coordinates.");
                    var reply = Reply(requests == 1 ? initial : latest, resultFrame: 101, x: 1, y: 1);
                    reply.ValidTiles = new List<DistrictPlacementOptionDto> { Site78() };
                    reply.SnapshotOnlyTiles = new List<SnapshotPlacementSiteDto> { SnapshotSite77() };
                    return Task.FromResult<DistrictPlacementPreviewResponseDto?>(reply);
                },
                _ =>
                {
                    refreshes++;
                    return Task.FromResult<EmpireCompleteHumanView?>(latest);
                },
                CancellationToken.None).GetAwaiter().GetResult();

            Assert(requests == 2 && refreshes == 1 && result.Failure == null && result.FirstIssue == "CatalogChanged",
                $"Expected single refresh after CatalogChanged; requests={requests}, refreshes={refreshes}, failure={result.Failure}, first={result.FirstIssue}.");
            Assert(result.Placement != null &&
                   result.Placement.Selected == null &&
                   result.Placement.Build.ValidPlacementTiles.Count == 1 &&
                   result.Placement.Build.ValidPlacementTiles[0].TileIndex == 78 &&
                   result.Placement.SnapshotOnlyTiles != null &&
                   result.Placement.SnapshotOnlyTiles.Count == 1 &&
                   result.Placement.SnapshotOnlyTiles[0].TileIndex == 77,
                "Unlisted AI-snapshot site must stay strictly informational and never enter ValidPlacementTiles or Selected.");

            // Case B: Standard catalog catch-up where latest DOES include tile 77 still succeeds cleanly in 1 refresh.
            var catchingUpInitial = BuildFrame(100, includeCatalogTile77: false);
            var catchingUpLatest = BuildFrame(102, includeCatalogTile77: true);
            requests = 0;
            refreshes = 0;
            var catchUpResult = InspectionAndMetaToolHandler.TryHydrateLivePlacementPreviewAsync(
                catchingUpInitial, 0, 356, "7267", DistrictName, 1, 1,
                (_, _, _) =>
                {
                    requests++;
                    var reply = Reply(requests == 1 ? catchingUpInitial : catchingUpLatest, resultFrame: 102, x: 1, y: 1);
                    reply.ValidTiles = new List<DistrictPlacementOptionDto> { Site78() };
                    reply.SnapshotOnlyTiles = new List<SnapshotPlacementSiteDto> { SnapshotSite77() };
                    return Task.FromResult<DistrictPlacementPreviewResponseDto?>(reply);
                },
                _ =>
                {
                    refreshes++;
                    return Task.FromResult<EmpireCompleteHumanView?>(catchingUpLatest);
                },
                CancellationToken.None).GetAwaiter().GetResult();

            Assert(requests == 2 && refreshes == 1 && catchUpResult.Failure == null &&
                   catchUpResult.FirstIssue == "CatalogChanged" &&
                   catchUpResult.Placement?.SnapshotOnlyTiles?.Count == 1 &&
                   catchUpResult.Placement.Selected == null,
                "Standard catalog catch-up refresh must remain intact.");

            // Case C: Direct ReadCityPreview (allowUnlistedSnapshotOnly=false) still reports CatalogChanged on unlisted site 77.
            string? directFailure = null;
            var directPreview = InspectionAndMetaToolHandler.ReadCityPreview(
                initial, initial.Settlements[0], Item(initial),
                (_, _, _) =>
                {
                    var reply = Reply(initial, resultFrame: 100);
                    reply.ValidTiles = new List<DistrictPlacementOptionDto> { Site78() };
                    reply.SnapshotOnlyTiles = new List<SnapshotPlacementSiteDto> { SnapshotSite77() };
                    return Task.FromResult<DistrictPlacementPreviewResponseDto?>(reply);
                },
                CancellationToken.None, onFailure: r => directFailure = r).GetAwaiter().GetResult();
            Assert(directPreview == null && directFailure == "CatalogChanged",
                $"Direct ReadCityPreview must retain default CatalogChanged detection; got '{directFailure}'.");

            // Case D: Unlisted-snapshot allowance never weakens FoW, ownership, overlap, duplicate, mismatch, or null checks.
            string[] guardCases = { "Unexplored", "Foreign", "Overlap", "DuplicateCatalog", "CoordMismatch", "NullCatalog" };
            foreach (string guardCase in guardCases)
            {
                var v1 = BuildFrame(100, includeCatalogTile77: false);
                var v2 = BuildFrame(101, includeCatalogTile77: false);
                if (guardCase == "Unexplored")
                    v2.Map.ExploredHexTiles[0].VisibilityState = "Unexplored";
                else if (guardCase == "Foreign")
                    v2.Map.ExploredTerritories[0].OwnerEmpireIndex = 2;
                else if (guardCase == "DuplicateCatalog")
                {
                    Item(v2).ValidPlacementTiles.Add(Site77());
                    Item(v2).ValidPlacementTiles.Add(Site77());
                }
                else if (guardCase == "CoordMismatch")
                {
                    var bad = Site77();
                    bad.Column = 9;
                    Item(v2).ValidPlacementTiles.Add(bad);
                }
                else if (guardCase == "NullCatalog")
                {
                    Item(v2).ValidPlacementTiles = null!;
                }

                int calls = 0;
                var guarded = InspectionAndMetaToolHandler.TryHydrateLivePlacementPreviewAsync(
                    v1, 0, 356, "7267", DistrictName, null, null,
                    (_, _, _) =>
                    {
                        calls++;
                        var reply = Reply(calls == 1 ? v1 : v2, resultFrame: 101);
                        reply.ValidTiles = guardCase == "Overlap"
                            ? new List<DistrictPlacementOptionDto> { Site77(), Site78() }
                            : new List<DistrictPlacementOptionDto> { Site78() };
                        reply.SnapshotOnlyTiles = new List<SnapshotPlacementSiteDto> { SnapshotSite77() };
                        return Task.FromResult<DistrictPlacementPreviewResponseDto?>(reply);
                    },
                    _ => Task.FromResult<EmpireCompleteHumanView?>(v2),
                    CancellationToken.None).GetAwaiter().GetResult();

                string expected = guardCase switch
                {
                    "Unexplored" => "MapEvidenceChanged",
                    "Foreign" => "CityUnavailable",
                    "Overlap" => "Incomplete",
                    _ => "CatalogChanged"
                };
                Assert(guarded.Placement == null && guarded.Failure == expected,
                    $"Guard case '{guardCase}' expected '{expected}' with null placement, got '{guarded.Failure}' (calls={calls}).");
                Assert(calls <= 2, $"Guard case '{guardCase}' looped beyond one refresh (calls={calls}).");
            }

            // Case E: city_queue path passes allowUnlistedSnapshotOnly: true while keeping SnapshotOnlyTiles hard-block intact.
            string cqPath = Path.Combine(FindRepoRoot(), "src", "HumankindArena.Orchestrator", "Tools", "Queues", "CityQueueWonderPlacement.cs");
            string cqCode = StripCommentsAndStrings(File.ReadAllText(cqPath));
            int previewIdx = cqCode.IndexOf("allowUnlistedSnapshotOnly:true", StringComparison.Ordinal);
            int rejectIdx = cqCode.IndexOf("live.SnapshotOnlyTiles?.Any(t=>t.TileIndex==tile)==true", StringComparison.Ordinal);
            Assert(previewIdx > 0 && rejectIdx > previewIdx &&
                   cqCode.Contains("InspectionAndMetaToolHandler.ReadCityPreview(view,city,item,", StringComparison.Ordinal),
                "CityQueueWonderPlacement must pass allowUnlistedSnapshotOnly:true and still reject any requested tile in SnapshotOnlyTiles.");
        });

        run("MR29-Alpha-2: CatalogChanged fails closed when refreshed frame, turn, seat, queue, or engine reply diverges or fails", () =>
        {
            var cases = new (string Name, Action<EmpireCompleteHumanView>? Mutate, string ExpectedFailure)[]
            {
                ("NullRefresh", null, "RefreshUnavailable"),
                ("TurnChanged", v => v.Meta.Turn++, "ScopeChanged"),
                ("SeatChanged", v => v.Meta.EmpireIndex = 1, "ScopeChanged"),
                ("LoadChanged", v => v.Meta.LoadId = "load-other", "ScopeChanged"),
                ("GameChanged", v => v.Meta.GameId = "game-other", "ScopeChanged"),
                ("BridgeChanged", v => v.Meta.BridgeVersion = "0.6.19", "ScopeChanged"),
                ("AliveChanged", v => v.Meta.IsAlive = false, "ScopeChanged"),
                ("FrameBehindResult", v => v.Meta.SandboxFrame = 104, "ScopeChanged"),
                ("QueueChanged", v => v.Settlements[0].ConstructionQueue[0].ConstructionId = 31UL, "QueueChanged"),
                ("AvailabilityChanged", v => Item(v).IsAvailable = false, "DefinitionChanged")
            };

            foreach (var item in cases)
            {
                var v1 = BuildFrame(100, includeCatalogTile77: false);
                var v2 = item.Mutate == null ? null : BuildFrame(105, includeCatalogTile77: false);
                if (v2 != null && item.Mutate != null)
                    item.Mutate(v2);

                int calls = 0;
                int refreshes = 0;
                var outcome = InspectionAndMetaToolHandler.TryHydrateLivePlacementPreviewAsync(
                    v1, 0, 356, "7267", DistrictName, null, null,
                    (_, _, _) =>
                    {
                        calls++;
                        var reply = Reply(v1, resultFrame: 105);
                        reply.ValidTiles = new List<DistrictPlacementOptionDto> { Site78() };
                        reply.SnapshotOnlyTiles = new List<SnapshotPlacementSiteDto> { SnapshotSite77() };
                        return Task.FromResult<DistrictPlacementPreviewResponseDto?>(reply);
                    },
                    _ =>
                    {
                        refreshes++;
                        return Task.FromResult(v2);
                    },
                    CancellationToken.None).GetAwaiter().GetResult();

                Assert(calls == 1 && refreshes == 1 && outcome.Placement == null &&
                       outcome.FirstIssue == "CatalogChanged" && outcome.Failure == item.ExpectedFailure,
                    $"Divergence '{item.Name}' expected '{item.ExpectedFailure}', got '{outcome.Failure}' (calls={calls}, refreshes={refreshes}).");
            }

            // Refresh transport exception fails closed without retry loop.
            {
                var v1 = BuildFrame(100, includeCatalogTile77: false);
                int calls = 0;
                var outcome = InspectionAndMetaToolHandler.TryHydrateLivePlacementPreviewAsync(
                    v1, 0, 356, "7267", DistrictName, null, null,
                    (_, _, _) =>
                    {
                        calls++;
                        var reply = Reply(v1, resultFrame: 101);
                        reply.SnapshotOnlyTiles = new List<SnapshotPlacementSiteDto> { SnapshotSite77() };
                        return Task.FromResult<DistrictPlacementPreviewResponseDto?>(reply);
                    },
                    _ => throw new HttpRequestException("simulated refresh failure"),
                    CancellationToken.None).GetAwaiter().GetResult();
                Assert(calls == 1 && outcome.Placement == null && outcome.Failure == "RefreshUnavailable",
                    $"Refresh exception must fail closed with RefreshUnavailable; got '{outcome.Failure}'.");
            }

            // Genuine engine failure on second preview fails closed without looping.
            {
                var v1 = BuildFrame(100, includeCatalogTile77: false);
                var v2 = BuildFrame(101, includeCatalogTile77: false);
                int calls = 0;
                var outcome = InspectionAndMetaToolHandler.TryHydrateLivePlacementPreviewAsync(
                    v1, 0, 356, "7267", DistrictName, null, null,
                    (_, _, _) =>
                    {
                        calls++;
                        if (calls == 1)
                        {
                            var first = Reply(v1, resultFrame: 101);
                            first.SnapshotOnlyTiles = new List<SnapshotPlacementSiteDto> { SnapshotSite77() };
                            return Task.FromResult<DistrictPlacementPreviewResponseDto?>(first);
                        }
                        var fail = Reply(v2, resultFrame: -1, status: "RequestFailed", succeeded: false, issue: "NoValidTileInRegion");
                        return Task.FromResult<DistrictPlacementPreviewResponseDto?>(fail);
                    },
                    _ => Task.FromResult<EmpireCompleteHumanView?>(v2),
                    CancellationToken.None).GetAwaiter().GetResult();
                Assert(calls == 2 && outcome.Placement == null && outcome.Failure == "RequestFailed" &&
                       outcome.FirstIssue == "CatalogChanged",
                    $"Second-read engine failure must fail closed with RequestFailed; got '{outcome.Failure}' (calls={calls}).");
            }

            // Pre-cancelled token propagates cancellation before any request or refresh.
            {
                var v1 = BuildFrame(100, includeCatalogTile77: false);
                int calls = 0;
                int refreshes = 0;
                bool canceled = false;
                try
                {
                    InspectionAndMetaToolHandler.TryHydrateLivePlacementPreviewAsync(
                        v1, 0, 356, "7267", DistrictName, null, null,
                        (_, _, _) => { calls++; return Task.FromResult<DistrictPlacementPreviewResponseDto?>(null); },
                        _ => { refreshes++; return Task.FromResult<EmpireCompleteHumanView?>(v1); },
                        new CancellationToken(true)).GetAwaiter().GetResult();
                }
                catch (OperationCanceledException)
                {
                    canceled = true;
                }
                Assert(canceled && calls == 0 && refreshes == 0,
                    "Canceled token must throw immediately without issuing preview or refresh.");
            }
        });

        run("MR29-Alpha-3: PresentationBattleResultAckGatePatch logs/binds idempotently once with zero duplicate manual patch", () =>
        {
            string root = FindRepoRoot();
            string patchPath = Path.Combine(root, "src", "HumankindLLMBridge", "Patches", "PresentationBattleResultAckGatePatch.cs");
            string pluginPath = Path.Combine(root, "src", "HumankindLLMBridge", "Plugin.cs");
            string patch = File.ReadAllText(patchPath);
            string patchCode = StripCommentsAndStrings(patch);
            string plugin = File.ReadAllText(pluginPath);

            Assert(patch.Contains("using System.Threading;", StringComparison.Ordinal) &&
                   patchCode.Contains("private static int _boundLogEmitted;", StringComparison.Ordinal) &&
                   patchCode.Contains("private static int _skippedLogEmitted;", StringComparison.Ordinal) &&
                   patchCode.Contains("private static int _failedLogEmitted;", StringComparison.Ordinal) &&
                   patchCode.Contains("Interlocked.CompareExchange(ref _boundLogEmitted, 1, 0) == 0", StringComparison.Ordinal) &&
                   patchCode.Contains("Interlocked.CompareExchange(ref _skippedLogEmitted, 1, 0) == 0", StringComparison.Ordinal) &&
                   patchCode.Contains("Interlocked.CompareExchange(ref _failedLogEmitted, 1, 0) == 0", StringComparison.Ordinal) &&
                   patchCode.Contains("return bound;", StringComparison.Ordinal),
                "PresentationBattleResultAckGatePatch.Prepare must gate bound/skipped/failed logs with Interlocked once-latches while still returning bound.");

            int resetIdx = patch.IndexOf("internal static void ResetLogLatch()", StringComparison.Ordinal);
            Assert(resetIdx > 0, "ResetLogLatch missing from PresentationBattleResultAckGatePatch.cs.");
            int resetEnd = patch.IndexOf("private static MethodBase TargetMethod()", resetIdx, StringComparison.Ordinal);
            Assert(resetEnd > resetIdx, "Could not bound ResetLogLatch body.");
            string resetBody = patch.Substring(resetIdx, resetEnd - resetIdx);
            Assert(resetBody.Contains("LoggedBattleGuids.Clear();", StringComparison.Ordinal) &&
                   !resetBody.Contains("_boundLogEmitted", StringComparison.Ordinal) &&
                   !resetBody.Contains("_skippedLogEmitted", StringComparison.Ordinal) &&
                   !resetBody.Contains("_failedLogEmitted", StringComparison.Ordinal),
                "ResetLogLatch must clear only per-battle LoggedBattleGuids, never the one-time Harmony bind log latch.");

            int patchAllCount = Regex.Matches(plugin, @"\.PatchAll\s*\(").Count;
            Assert(patchAllCount == 1, $"Plugin.cs must call PatchAll exactly once (found {patchAllCount}).");

            string bridgeDir = Path.Combine(root, "src", "HumankindLLMBridge");
            foreach (string csFile in Directory.GetFiles(bridgeDir, "*.cs", SearchOption.AllDirectories))
            {
                if (string.Equals(Path.GetFullPath(csFile), Path.GetFullPath(patchPath), StringComparison.Ordinal))
                    continue;
                string content = StripCommentsAndStrings(File.ReadAllText(csFile));
                bool manualPatchRef = content.Contains("PresentationBattleResultAckGatePatch", StringComparison.Ordinal) &&
                                      (content.Contains(".Patch(", StringComparison.Ordinal) ||
                                       content.Contains("PatchAll(", StringComparison.Ordinal));
                Assert(!manualPatchRef, $"Duplicate manual Harmony patch reference detected in {csFile}.");
            }
        });

        run("MR29-Alpha-4: Alpha-touched files satisfy net472/C# 7.3, pure LF, <= 1000L, zero null-coalesce-0/-1, zero silent catches", () =>
        {
            string root = FindRepoRoot();
            var nullCoalesceZero = new Regex(@"\?\?\s*" + "0" + @"\b");
            var nullCoalesceMinusOne = new Regex(@"\?\?\s*-" + "1" + @"\b");
            var emptyCatch = new Regex(@"\b" + "catch" + @"\b(?:\s*\([^)]*\))?(?:\s+when\s*\([^)]*\))?\s*\{\s*\}");

            foreach (string rel in AlphaTouchedRelativePaths)
            {
                string fullPath = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(fullPath), $"Missing Alpha-touched file: {fullPath}");
                byte[] bytes = File.ReadAllBytes(fullPath);
                bool hasBom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
                Assert(!hasBom, $"{rel} must not contain a UTF-8 BOM.");
                string text = File.ReadAllText(fullPath);
                Assert(!text.Contains('\r'), $"{rel} must use pure LF line endings.");
                Assert(text.EndsWith("\n", StringComparison.Ordinal), $"{rel} must end with newline.");
                int lineCount = text.Split('\n').Length - 1;
                int cap = rel.EndsWith("PresentationBattleResultAckGatePatch.cs", StringComparison.Ordinal) ? 200 : 960;
                Assert(lineCount <= cap && lineCount <= 1000, $"{rel} exceeds line cap {cap} (got {lineCount}).");

                string code = StripCommentsAndStrings(text);
                Assert(!nullCoalesceZero.IsMatch(code), $"{rel} must not contain null-coalesce-zero fallback.");
                Assert(!nullCoalesceMinusOne.IsMatch(code), $"{rel} must not contain null-coalesce-minus-one fallback.");
                Assert(!emptyCatch.IsMatch(code), $"{rel} must not contain empty/silent catch handlers.");
                Assert(CountBraces(code) == 0, $"{rel} has unbalanced braces.");

                if (rel.StartsWith("src/HumankindLLMBridge/", StringComparison.Ordinal))
                {
                    Assert(!code.Contains("float.IsFinite", StringComparison.Ordinal) &&
                           !code.Contains("is not ", StringComparison.Ordinal) &&
                           !Regex.IsMatch(code, @"(?m)^\s*namespace\s+[^\s;{]+\s*;") &&
                           !Regex.IsMatch(code, @"\bnew\s*\(\s*\)") &&
                           !Regex.IsMatch(code, @"\[\s*\^\d+\s*\]") &&
                           !Regex.IsMatch(code, @"\bswitch\s*\{"),
                        $"{rel} must remain strict net472 / C# 7.3 compatible.");
                }
            }
        });
    }

    private static EmpireCompleteHumanView BuildFrame(int frame, bool includeCatalogTile77)
    {
        var ac = new AvailableConstructionDto
        {
            DefinitionName = DistrictName,
            Category = "District",
            IsAvailable = true,
            IsPositionable = true,
            IsEmpireWideConstruction = false,
            IsSharedParticipation = false,
            IsArtificialWonder = false,
            AllowsBoroughExtension = true,
            ValidPlacementTiles = includeCatalogTile77
                ? new List<DistrictPlacementOptionDto> { Site77(), Site78() }
                : new List<DistrictPlacementOptionDto> { Site78() },
            ValidPlacementTilesTotalCount = includeCatalogTile77 ? 2 : 1,
            ValidPlacementTilesTruncated = false,
            ValidPlacementTileOrder = "EngineTerritoryOrder"
        };

        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                GameId = "mr29-placement",
                LoadId = "load-1",
                BridgeVersion = "0.6.20",
                Turn = 356,
                SandboxFrame = frame,
                WorldWidth = 76,
                WorldHeight = 43,
                WorldWrap = true,
                NumberOfMajorEmpires = 4,
                EmpireIndex = 0,
                EmpireName = "Indians",
                IsAlive = true
            },
            Settlements = new List<SettlementCompleteState>
            {
                new SettlementCompleteState
                {
                    SettlementGuid = CityGuid,
                    Name = "Delhi",
                    Status = "City",
                    IsCapital = true,
                    IsAbleToProduce = true,
                    MainTerritoryIndex = 3,
                    AttachedTerritoryIndices = new List<int> { 3 },
                    ConstructionQueue = new List<QueuedConstructionDto>
                    {
                        new QueuedConstructionDto { QueueIndex = 0, ConstructionId = 30UL, DefinitionName = "Unit_Era1_Warrior", TargetTileIndex = -1 }
                    },
                    AvailableConstructions = new List<AvailableConstructionDto> { ac }
                }
            },
            Map = new MapVisionState
            {
                HexTilesIncluded = true,
                ExploredTerritories = new List<TerritoryCompleteState>
                {
                    new TerritoryCompleteState { TerritoryIndex = 3, OwnerEmpireIndex = 0, SettlementGuid = CityGuid }
                },
                ExploredHexTiles = new List<HexTileCompleteState>
                {
                    new HexTileCompleteState { TileIndex = 77, Column = 1, Row = 1, TerritoryIndex = 3, VisibilityState = "ExploredFogged" },
                    new HexTileCompleteState { TileIndex = 78, Column = 2, Row = 1, TerritoryIndex = 3, VisibilityState = "LiveVisible" }
                }
            }
        };
    }

    private static AvailableConstructionDto Item(EmpireCompleteHumanView view) =>
        view.Settlements[0].AvailableConstructions.Single(c => c.DefinitionName == DistrictName);

    private static DistrictPlacementOptionDto Site77() =>
        new DistrictPlacementOptionDto { TileIndex = 77, Column = 1, Row = 1, TerritoryIndex = 3 };

    private static DistrictPlacementOptionDto Site78() =>
        new DistrictPlacementOptionDto { TileIndex = 78, Column = 2, Row = 1, TerritoryIndex = 3 };

    private static SnapshotPlacementSiteDto SnapshotSite77() =>
        new SnapshotPlacementSiteDto { TileIndex = 77, Column = 1, Row = 1, TerritoryIndex = 3 };

    private static DistrictPlacementPreviewResponseDto Reply(
        EmpireCompleteHumanView view,
        int resultFrame,
        int? x = null,
        int? y = null,
        string status = "Completed",
        bool succeeded = true,
        string? issue = null) =>
        new DistrictPlacementPreviewResponseDto
        {
            Scope = PlacementIdentity.For(view.Meta, view.Settlements[0]),
            ViewerEmpireIndex = 0,
            SettlementGuid = CityGuid,
            DistrictDefinitionName = DistrictName,
            BreakdownColumn = x,
            BreakdownRow = y,
            RequestStatus = status,
            Succeeded = succeeded,
            ObservationIssue = issue,
            ResultFrame = resultFrame
        };

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
            string.Empty,
            RegexOptions.Singleline);

    private static int CountBraces(string code)
    {
        int depth = 0;
        for (int i = 0; i < code.Length; i++)
        {
            if (code[i] == '{') depth++;
            else if (code[i] == '}') depth--;
        }
        return depth;
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from " + AppContext.BaseDirectory);
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("MR29-Alpha assertion failed: " + message);
    }
}
