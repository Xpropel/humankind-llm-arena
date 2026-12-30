using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static class Round17ReleaseAndPlacement20Tests
{
    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root.");
    }

    private static string ReadRepoFile(string root, string relPath)
    {
        string full = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(full))
            throw new FileNotFoundException($"Missing file: {relPath}", full);
        return File.ReadAllText(full);
    }

    private static string StripCSharpComments(string source) => Regex.Replace(
        source,
        @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|(/\*[\s\S]*?\*/|//[^\r\n]*)",
        m => m.Groups[1].Success ? m.Groups[1].Value : string.Empty);

    public static void Register(Action<string, Action> run, Action<bool, string> assert)
    {
        run("R17-1: PlacementBreakdown wires waitForDispatchMutex and PreviewLockRetry.TryWorkerLocked without false Stale on busy", () =>
        {
            string root = FindRepoRoot();
            string src = StripCSharpComments(ReadRepoFile(root, "src/HumankindLLMBridge/Orders/PlacementBreakdown.cs"));

            int waitCount = Regex.Matches(src, @"waitForDispatchMutex\s*:\s*true").Count;
            assert(waitCount >= 2,
                $"PlacementBreakdown.cs must wire waitForDispatchMutex:true on both RequestDistrictPlacementBreakdown and RequestDistrictPropertiesEvaluation (found {waitCount}).");
            int workerRetryCount = Regex.Matches(src, @"PreviewLockRetry\.TryWorkerLocked\(").Count;
            assert(workerRetryCount >= 3,
                $"PlacementBreakdown.cs must replace all 3 single-shot CityRead.Locked sites (StillOwned, Replacement, SameDistrict) with PreviewLockRetry.TryWorkerLocked (found {workerRetryCount}).");
            assert(src.Contains("ownBusy ? \"DispatchUnavailable\" : \"Stale\"", StringComparison.Ordinal) &&
                   src.Contains("maxElapsedMs:timeoutMs", StringComparison.Ordinal) &&
                   src.Contains("maxElapsedMs:propTimeoutMs", StringComparison.Ordinal),
                "PlacementBreakdown.cs must preserve DispatchUnavailable on lock contention instead of misclassifying as Stale.");
        });

        run("R17-2: PreviewLockRetry & SettlementAndEconomyOrders preserve SnapshotBusy across Phases 1-3 with 5000ms budget", () =>
        {
            string root = FindRepoRoot();
            string retrySrc = StripCSharpComments(ReadRepoFile(root, "src/HumankindLLMBridge/Orders/PreviewLockRetry.cs"));
            string ordersSrc = StripCSharpComments(ReadRepoFile(root, "src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.cs"));

            assert(retrySrc.Contains("if (!mutexBusy) dispatchBusy = true;", StringComparison.Ordinal) &&
                   retrySrc.Contains("if (waitForDispatchMutex) dispatchBusy = true;", StringComparison.Ordinal),
                "PreviewLockRetry must preserve mutexBusy/dispatchBusy when waitForTargetMutex or waitForDispatchMutex hits budgetMs.");

            int pStart = ordersSrc.IndexOf("public static DistrictPlacementPreviewResponseDto PreviewDistrictPlacement(", StringComparison.Ordinal);
            int pEnd = ordersSrc.IndexOf("private static bool OwnQueueIndexMatches(", pStart, StringComparison.Ordinal);
            assert(pStart > 0 && pEnd > pStart, "PreviewDistrictPlacement method bounds not found.");
            string body = ordersSrc[pStart..pEnd];

            assert(body.Contains("const int timeoutMs=MainThreadWork.DefaultTimeoutMs;", StringComparison.Ordinal) &&
                   !body.Contains("const int timeoutMs=2500;", StringComparison.Ordinal),
                "PreviewDistrictPlacement must raise timeoutMs from 2500 to MainThreadWork.DefaultTimeoutMs (5000).");
            assert(body.Contains("(status==\"DispatchUnavailable\" || status==\"Timeout\") && reqBusy && issue==\"SnapshotBusy\" ? issue : null", StringComparison.Ordinal),
                "Phase 1 must preserve ObservationIssue=SnapshotBusy on both DispatchUnavailable and Timeout when reqBusy.");
            assert(body.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal) &&
                   body.Contains("SnapshotBusy", StringComparison.Ordinal),
                "Phases 2 and 3 must run on Sandbox sync thread (zero apiMutex nesting) and preserve SnapshotBusy reporting on busy dispatch.");
            assert(body.Contains("MapSafeTileFimsPublic(worldSnap, tileIdx, me)", StringComparison.Ordinal) &&
                   !body.Contains("MapSafeTileFimsPublic(worldSnap, tileIdx, FindMajorEmpire(empireIndex))", StringComparison.Ordinal),
                "Phase 2 per-tile loop must reuse already-resolved `me` instead of calling FindMajorEmpire(empireIndex) per tile.");
            assert(ordersSrc.Contains("(OrderExecutor.InsideOrderCheck || MainThreadWork.IsInsideDispatchedWork) ? 0 : 500", StringComparison.Ordinal),
                "CityRead.Locked non-blocking main-thread timeout expression must be preserved verbatim.");

            // Behavioral check: client ReadCityPreview recognizes SnapshotBusy on Phase 2/3 DispatchUnavailable reply.
            var view = BuildMinimalPlacementView();
            var city = view.Settlements[0];
            var ac = city.AvailableConstructions[0];
            string? observedFailure = null;
            var res = InspectionAndMetaToolHandler.ReadCityPreview(
                view, city, ac,
                (_, q, _) => Task.FromResult<DistrictPlacementPreviewResponseDto?>(new DistrictPlacementPreviewResponseDto
                {
                    Scope = q.Scope,
                    ViewerEmpireIndex = 0,
                    SettlementGuid = city.SettlementGuid,
                    DistrictDefinitionName = ac.DefinitionName,
                    Succeeded = false,
                    RequestStatus = "DispatchUnavailable",
                    ObservationIssue = "SnapshotBusy"
                }),
                CancellationToken.None,
                onFailure: reason => observedFailure = reason).GetAwaiter().GetResult();
            assert(res == null && observedFailure == "SnapshotBusy",
                $"Expected ReadCityPreview to classify Phase 2/3 busy reply as SnapshotBusy, got '{observedFailure}'.");
        });

        run("R17-3: WonderPlacementPreviewOrders enforces Stopwatch budget, load-change abort, and waitForDispatchMutex", () =>
        {
            string root = FindRepoRoot();
            string src = StripCSharpComments(ReadRepoFile(root, "src/HumankindLLMBridge/Orders/WonderPlacementPreviewOrders.cs"));

                   assert(src.Contains("PreviewLockRetry.TryReadPlayerRequestWithRetry(", StringComparison.Ordinal) &&
                   src.Contains("waitForDispatchMutex: true", StringComparison.Ordinal) &&
                   src.Contains("const int timeoutMs = MainThreadWork.DefaultTimeoutMs;", StringComparison.Ordinal) &&
                   src.Contains("Stopwatch projectClock = Stopwatch.StartNew();", StringComparison.Ordinal) &&
                   src.Contains("if (!SnapshotSyncHook.MatchesLoad(request.LoadId))", StringComparison.Ordinal) &&
                   (src.Contains("CityRead.Locked(Project, out projectedBusy)", StringComparison.Ordinal) ||
                    src.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(Project,", StringComparison.Ordinal)) &&
                   src.Contains("Thread.Sleep(TransientDispatchRetryDelayMs)", StringComparison.Ordinal),
                "WonderPlacementPreviewOrders must wire waitForDispatchMutex, wall-clock Stopwatch budget, load-change abort, and sync-thread projection.");
        });

        run("R17-4: InspectDistrictFailures strips EnemyOnPosition on fogged tiles for 0-bit indistinguishability without leaking enemy presence", () =>
        {
            string root = FindRepoRoot();
            string src = StripCSharpComments(ReadRepoFile(root, "src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Extended.cs"));

            int start = src.IndexOf("private static NativeEmpireQueryResponse InspectDistrictFailures(", StringComparison.Ordinal);
            int end = src.IndexOf("private static NativeEmpireQueryResponse InspectFortificationBreakdown(", start, StringComparison.Ordinal);
            assert(start > 0 && end > start, "InspectDistrictFailures bounds not found.");
            string body = src[start..end];

            assert(body.Contains("var game = AISnapshots.Game;", StringComparison.Ordinal) &&
                   body.Contains("bool tileVisible = game.VisibilityMap != null && tile < game.VisibilityMap.Length && game.IsPositionVisibleFor(tile, viewer);", StringComparison.Ordinal) &&
                   body.Contains("var publicFlags = tileVisible ? flags : (flags & ~DistrictPlacementFailureFlags.EnemyOnPosition);", StringComparison.Ordinal) &&
                   body.Contains("string desc = NativeFlags.Describe(publicFlags);", StringComparison.Ordinal) &&
                   body.Contains("CanPlace = desc != null ? (bool?)(publicFlags == DistrictPlacementFailureFlags.None) : null", StringComparison.Ordinal) &&
                   !body.Contains("redactFogEnemy", StringComparison.Ordinal),
                "InspectDistrictFailures must strip EnemyOnPosition on !tileVisible before deriving CanPlace/FailureFlags so empty and hidden-enemy fog tiles are indistinguishable.");

            // Behavioral verification: stripped fogged tile matches empty fogged tile identically, while raw EnemyOnPosition on fog fails SafeResponse.
            var view = BuildMinimalPlacementView();
            view.Map.ExploredHexTiles[0].VisibilityState = "ExploredFogged";
            var req = new NativeEmpireQueryRequest
            {
                Kind = EmpirePreviewChecks.DistrictFailuresKind,
                Viewer = 0,
                GameId = view.Meta.GameId,
                LoadId = view.Meta.LoadId,
                Turn = view.Meta.Turn,
                SettlementGuid = 791UL,
                DefinitionName = "Extension_Base_Food",
                TileIndices = new List<int> { 77 }
            };
            var resp = new NativeEmpireQueryResponse
            {
                Selection = req,
                Succeeded = true,
                RequestStatus = "Completed",
                SandboxFrame = view.Meta.SandboxFrame,
                DistrictFailures = new DistrictPlacementFailuresPreviewDto
                {
                    SettlementGuid = 791UL,
                    DistrictName = "Extension_Base_Food",
                    Tiles = new List<DistrictTileFailureDto>
                    {
                        new() { TileIndex = 77, Column = 1, Row = 1, CanPlace = true, FailureFlags = "None" }
                    }
                }
            };
            assert(EmpirePreviewChecks.SafeResponse(view, view, req, resp),
                "EmpirePreviewChecks.SafeResponse must accept fog-stripped DistrictTileFailureDto (indistinguishable from empty fog tile).");
            string rendered = NativeEmpirePreviewPanels.Format(view, resp);
            assert(!rendered.Contains("EnemyOnPosition", StringComparison.OrdinalIgnoreCase),
                $"Stripped fog tile must never render EnemyOnPosition. Got:\n{rendered}");

            resp.DistrictFailures.Tiles[0].CanPlace = false;
            resp.DistrictFailures.Tiles[0].FailureFlags = "EnemyOnPosition";
            assert(!EmpirePreviewChecks.SafeResponse(view, view, req, resp),
                "EmpirePreviewChecks.SafeResponse must reject EnemyOnPosition leaked on a fogged tile.");
        });

        run("R17-5: BridgeHttpServer /placement-preview validates headers against body.Scope and rejects mismatches with 409", () =>
        {
            string root = FindRepoRoot();
            string httpSrc = StripCSharpComments(ReadRepoFile(root, "src/HumankindLLMBridge/BridgeHttpServer.cs"));
            string scopeSrc = StripCSharpComments(ReadRepoFile(root, "src/HumankindLLMBridge/BridgeHttpServer.PlacementScope.cs"));

            int routeStart = httpSrc.IndexOf("parts[4].Equals(\"placement-preview\"", StringComparison.Ordinal);
            assert(routeStart > 0, "placement-preview route not found in BridgeHttpServer.cs.");
            string routeSlice = httpSrc.Substring(routeStart, Math.Min(650, httpSrc.Length - routeStart));
            assert(routeSlice.Contains("ValidatePlacementPreviewScope(empireIdx, body, game, load, bound)", StringComparison.Ordinal) &&
                   routeSlice.Contains("(409, \"Conflict\"", StringComparison.Ordinal),
                "BridgeHttpServer /placement-preview must invoke ValidatePlacementPreviewScope and return HTTP 409 Conflict on mismatch.");
            assert(scopeSrc.Contains("internal static bool ValidatePlacementPreviewScope(", StringComparison.Ordinal),
                "BridgeHttpServer.PlacementScope.cs must define ValidatePlacementPreviewScope.");

            // Dynamically invoke the compiled Bridge validator method (zero Unity/Newtonsoft dependency).
            string bridgeDll = Path.Combine(root, "src", "HumankindLLMBridge", "bin", "Release", "net472", "HumankindLLMBridge.dll");
            assert(File.Exists(bridgeDll), $"Compiled Release Bridge DLL missing at {bridgeDll}.");
            Assembly bridgeAsm = Assembly.LoadFrom(bridgeDll);
            Type? validatorType = bridgeAsm.GetType("HumankindLLMBridge.PlacementPreviewScopeValidator");
            assert(validatorType != null, "PlacementPreviewScopeValidator type not found in compiled HumankindLLMBridge.dll.");
            MethodInfo? validateMethod = validatorType!.GetMethod("Validate", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            assert(validateMethod != null, "PlacementPreviewScopeValidator.Validate method not found.");

            bool Call(int seat, DistrictPlacementPreviewRequestDto? body, string? game, string? load, string? turn) =>
                (bool)validateMethod!.Invoke(null, new object?[] { seat, body, game, load, turn })!;

            DistrictPlacementPreviewRequestDto GoodReq() => new()
            {
                SettlementGuid = 791UL,
                DistrictDefinitionName = "Extension_Base_Food",
                Scope = new PlacementScope
                {
                    Game = "game-r17",
                    Load = "load-r17",
                    Seat = 1,
                    Turn = 42,
                    Frame = 100,
                    Queue = new ulong[] { 10UL },
                    QueueSites = new int[] { 77 }
                }
            };

            assert(Call(1, GoodReq(), "game-r17", "load-r17", "42"), "Valid matching placement-preview scope must pass.");
            assert(!Call(0, GoodReq(), "game-r17", "load-r17", "42"), "Wrong empireIdx seat must be rejected (409).");
            assert(!Call(1, GoodReq(), "other-game", "load-r17", "42"), "Mismatched X-Arena-Game must be rejected (409).");
            assert(!Call(1, GoodReq(), "game-r17", "other-load", "42"), "Mismatched X-Arena-Session must be rejected (409).");
            assert(!Call(1, GoodReq(), "game-r17", "load-r17", "43"), "Mismatched X-Arena-Turn must be rejected (409).");
            assert(!Call(1, GoodReq(), "", "load-r17", "42"), "Empty game header must be rejected (409).");
            assert(!Call(1, null, "game-r17", "load-r17", "42"), "Null body must be rejected (409).");
            var nullScope = GoodReq();
            nullScope.Scope = null;
            assert(!Call(1, nullScope, "game-r17", "load-r17", "42"), "Null body.Scope must be rejected (409).");
            var badQueue = GoodReq();
            badQueue.Scope.Queue = new ulong[] { 0UL };
            assert(!Call(1, badQueue, "game-r17", "load-r17", "42"), "Invalid queue in Scope must be rejected (409).");
        });

        run("R17-6: All R17 Bridge files obey strict net472/C#7.3 syntax, line caps, zero forbidden symbols, and ReleaseIntegrity wiring", () =>
        {
            string root = FindRepoRoot();
            (string RelPath, int MaxLines, bool AllowEffectMapper)[] bridgeFiles =
            {
                ("src/HumankindLLMBridge/Orders/PreviewLockRetry.cs", 250, false),
                ("src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.cs", 980, false),
                ("src/HumankindLLMBridge/Orders/PlacementBreakdown.cs", 980, false),
                ("src/HumankindLLMBridge/Orders/WonderPlacementPreviewOrders.cs", 980, false),
                ("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Extended.cs", 900, false),
                ("src/HumankindLLMBridge/BridgeHttpServer.cs", 975, true),
                ("src/HumankindLLMBridge/BridgeHttpServer.PlacementScope.cs", 980, false)
            };

            foreach (var (rel, maxLines, allowEffectMapper) in bridgeFiles)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                assert(File.Exists(full), $"Missing R17 Bridge file: {rel}");
                string[] lines = File.ReadAllLines(full);
                assert(lines.Length > 0 && lines.Length <= maxLines,
                    $"{rel} has {lines.Length} lines (strict cap <= {maxLines}).");
                string code = StripCSharpComments(string.Join("\n", lines));
                assert(!code.Contains("LocalEmpire", StringComparison.Ordinal),
                    $"{rel} must never reference LocalEmpire.");
                if (!allowEffectMapper)
                    assert(!code.Contains("EffectMapper", StringComparison.Ordinal), $"{rel} must never reference EffectMapper.");
                assert(!code.Contains("is not null", StringComparison.Ordinal) &&
                       !Regex.IsMatch(code, @"\bnew\(\)") &&
                       !Regex.IsMatch(code, @"\bswitch\s*\{") &&
                       !code.Contains("^1", StringComparison.Ordinal) &&
                       !Regex.IsMatch(code, @"(?m)^\s*namespace\s+[\w.]+\s*;"),
                    $"{rel} must remain strictly net472 / C# 7.3 compatible.");
            }

            string auditProg = ReadRepoFile(root, "tools/PlayerDataAudit/Program.cs");
            string releaseCs = ReadRepoFile(root, "tools/PlayerDataAudit/ReleaseIntegrity.cs") + "\n" +
                ReadRepoFile(root, "tools/PlayerDataAudit/ReleaseIntegrity.BinaryGates.cs");
            assert(File.ReadAllLines(Path.Combine(root, "tools", "PlayerDataAudit", "ReleaseIntegrity.cs")).Length <= 980 &&
                   File.ReadAllLines(Path.Combine(root, "tools", "PlayerDataAudit", "ReleaseIntegrity.BinaryGates.cs")).Length <= 980,
                "ReleaseIntegrity partial files must stay <= 980 lines each.");
            string verifyPs1 = ReadRepoFile(root, "scripts/Verify-ReleaseIntegrity.ps1");
            string buildPs1 = ReadRepoFile(root, "scripts/Build-Arena.ps1");
            string livePs1 = ReadRepoFile(root, "scripts/Verify-LiveArena.ps1");

            assert(auditProg.Contains("--verify-release", StringComparison.Ordinal) &&
                   auditProg.Contains("--generate-release-manifest", StringComparison.Ordinal) &&
                   releaseCs.Contains("SOURCE_MISMATCH", StringComparison.Ordinal) &&
                   releaseCs.Contains("TEST_REGISTRATION_MISMATCH", StringComparison.Ordinal) &&
                   releaseCs.Contains("MODULE_OR_STALE_MISMATCH", StringComparison.Ordinal) &&
                   releaseCs.Contains("STAGE_OR_CONTRACTS_MISMATCH", StringComparison.Ordinal) &&
                   releaseCs.Contains("BUILD_IDENTITY_MISMATCH", StringComparison.Ordinal) &&
                   verifyPs1.Contains("--verify-release", StringComparison.Ordinal) &&
                   buildPs1.Contains("Verify-ReleaseIntegrity.ps1", StringComparison.Ordinal) &&
                   livePs1.Contains("IntegrityOk=$integrityOk", StringComparison.Ordinal),
                "Pre-release integrity verifier & script wiring must cover all 5 gates and PowerShell entrypoints.");
        });
    }

    private static EmpireCompleteHumanView BuildMinimalPlacementView() => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            GameId = "r17-game",
            LoadId = "r17-load",
            BridgeVersion = ArenaRelease.Current,
            Turn = 252,
            SandboxFrame = 100,
            EmpireIndex = 0,
            NumberOfMajorEmpires = 4,
            IsAlive = true,
            WorldWidth = 76,
            WorldHeight = 43
        },
        Economy = new() { MoneyStock = 500f, InfluenceStock = 500f },
        Map = new MapVisionState
        {
            HexTilesIncluded = true,
            ExploredTileCount = 1,
            VisibleTileCount = 1,
            TotalWorldTiles = 76 * 43,
            ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 3, OwnerEmpireIndex = 0, SettlementGuid = 791UL }
            },
            ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 77, Column = 1, Row = 1, TerritoryIndex = 3, VisibilityState = "LiveVisible" }
            }
        },
        Settlements = new List<SettlementCompleteState>
        {
            new()
            {
                SettlementGuid = 791UL,
                Name = "Babylon",
                Status = "City",
                MainTerritoryIndex = 3,
                AttachedTerritoryIndices = new List<int> { 3 },
                Population = 5,
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new()
                    {
                        DefinitionName = "Extension_Base_Food",
                        Category = "ExtensionDistrict",
                        IsAvailable = true,
                        IsPositionable = true,
                        ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                        {
                            new() { TileIndex = 77, Column = 1, Row = 1, TerritoryIndex = 3 }
                        },
                        ValidPlacementTilesTotalCount = 1,
                        ValidPlacementTilesTruncated = false,
                        ValidPlacementTileOrder = "EngineTerritoryOrder"
                    }
                }
            }
        }
    };
}
