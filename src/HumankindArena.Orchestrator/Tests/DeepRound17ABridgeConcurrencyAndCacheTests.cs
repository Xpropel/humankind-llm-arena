using System;
using System.IO;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator;

public static class DeepRound17ABridgeConcurrencyAndCacheTests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root from test base directory.");
    }

    private static string ReadRepoFile(string repoRoot, string relPath)
    {
        string full = Path.Combine(repoRoot, relPath.Replace('/', Path.DirectorySeparatorChar));
        Assert(File.Exists(full), $"Missing expected file: {relPath}");
        return File.ReadAllText(full);
    }

    private static string StripCSharpComments(string source)
    {
        return Regex.Replace(
            source,
            @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|(/\*[\s\S]*?\*/|//[^\r\n]*)",
            m => m.Groups[1].Success ? m.Groups[1].Value : string.Empty);
    }

    public static void Run(ref int passed, ref int failed)
    {
        int localPassed = passed;
        int localFailed = failed;
        Run((name, test) =>
        {
            try
            {
                test();
                localPassed++;
                Console.WriteLine($"  [PASS] {name}");
            }
            catch (Exception ex)
            {
                localFailed++;
                Console.WriteLine($"  [FAIL] {name} -> {ex.Message}\n{ex.StackTrace}");
            }
        });
        passed = localPassed;
        failed = localFailed;
    }

    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR17A-1: BridgeHttpServer enforces real socket timeouts, concurrency semaphore, chunked-411/431 guards, zero per-chunk ToArray, and safe error writes", () =>
        {
            string root = FindRepoRoot();
            string http = StripCSharpComments(
                ReadRepoFile(root, "src/HumankindLLMBridge/BridgeHttpServer.cs") + "\n" +
                ReadRepoFile(root, "src/HumankindLLMBridge/BridgeHttpServer.Transport.cs"));

            // Real async I/O timeouts with socket close and fault observation.
            Assert(http.Contains("ReadWithTimeoutAsync(", StringComparison.Ordinal) &&
                   http.Contains("WriteWithTimeoutAsync(", StringComparison.Ordinal) &&
                   http.Contains("RunWithTimeoutAsync(", StringComparison.Ordinal) &&
                   http.Contains("Task.WhenAny(", StringComparison.Ordinal) &&
                   http.Contains("ObserveFaultOnTimeout(", StringComparison.Ordinal) &&
                   http.Contains("TryCloseClient(client)", StringComparison.Ordinal),
                "BridgeHttpServer must guard NetworkStream ReadAsync/WriteAsync/FlushAsync with Task.WhenAny + timeout socket closure + fault observation.");

            // Bounded concurrency semaphore with 503 overload rejection.
            Assert(http.Contains("MaxConcurrentClients = 32", StringComparison.Ordinal) &&
                   http.Contains("SemaphoreSlim _clientSlots", StringComparison.Ordinal) &&
                   http.Contains("_clientSlots.Wait(0)", StringComparison.Ordinal) &&
                   http.Contains("HandleClientWithSlotAsync(", StringComparison.Ordinal) &&
                   http.Contains("RejectOverloadedClientAsync(", StringComparison.Ordinal) &&
                   http.Contains("_clientSlots.Release()", StringComparison.Ordinal),
                "BridgeHttpServer must bound active concurrent clients with SemaphoreSlim and return 503 cleanly when saturated.");

            // Protocol hardening: Transfer-Encoding chunked -> 411/400, oversized headers -> 431, no per-chunk ToArray().
            Assert(http.Contains("\"transfer-encoding\"", StringComparison.Ordinal) &&
                   http.Contains("\"chunked\"", StringComparison.Ordinal) &&
                   http.Contains("HttpProtocolError(411", StringComparison.Ordinal) &&
                   http.Contains("HttpProtocolError(431", StringComparison.Ordinal) &&
                   http.Contains("headerBytes.GetBuffer()", StringComparison.Ordinal) &&
                   !http.Contains("headerBytes.ToArray()", StringComparison.Ordinal),
                "BridgeHttpServer must reject Transfer-Encoding: chunked with 411/400, reject >64KB headers with 431, and avoid headerBytes.ToArray() per chunk.");

            // Error catches route through safe inner try/catch writer while preserving existing log/property contracts.
            Assert(http.Contains("TryWriteJsonResponseAsync(", StringComparison.Ordinal) &&
                   http.Contains("failure.GetType().Name", StringComparison.Ordinal) &&
                   http.Contains("PropertyTitleProvider.Register(EffectMapperAccess.GetPropertyDisplayTitles)", StringComparison.Ordinal),
                "BridgeHttpServer must write all error responses via safe inner try/catch TryWriteJsonResponseAsync while keeping existing error logging and PropertyTitleProvider registration.");
        });

        runTest("DeepR17A-2: SnapshotSyncHook exposes InvalidateCache + bounded capture retry and OrderExecutorCore invalidates stale cache on post-order timeout/exception/failed-refresh", () =>
        {
            string root = FindRepoRoot();
            string sync = StripCSharpComments(ReadRepoFile(root, "src/HumankindLLMBridge/SnapshotSyncHook.cs"));
            string core = StripCSharpComments(ReadRepoFile(root, "src/HumankindLLMBridge/Orders/OrderExecutorCore.cs"));

            // InvalidateCache clears cached views under RefreshGate without closing MatchSnapshotLifetime.
            int invStart = sync.IndexOf("internal static void InvalidateCache()", StringComparison.Ordinal);
            Assert(invStart > 0, "SnapshotSyncHook.InvalidateCache() not found.");
            int invEnd = sync.IndexOf("private static MatchSnapshotLifetime ObserveLocked()", invStart, StringComparison.Ordinal);
            Assert(invEnd > invStart, "Could not bound SnapshotSyncHook.InvalidateCache() body.");
            string invBody = sync[invStart..invEnd];
            Assert(invBody.Contains("lock (RefreshGate)", StringComparison.Ordinal) &&
                   invBody.Contains("_cachedOverview = null;", StringComparison.Ordinal) &&
                   invBody.Contains("_cachedFullViews.Clear();", StringComparison.Ordinal) &&
                   invBody.Contains("_cachedGodView = null;", StringComparison.Ordinal) &&
                   !invBody.Contains("_active", StringComparison.Ordinal),
                "SnapshotSyncHook.InvalidateCache() must clear _cachedOverview/_cachedFullViews/_cachedGodView under lock(RefreshGate) without mutating MatchSnapshotLifetime.");

            // CloneWithoutHexes must still omit VisibleOccupiedCities (EmpireControl17Tests invariant).
            int cloneStart = sync.IndexOf("private static EmpireCompleteHumanView CloneWithoutHexes(", StringComparison.Ordinal);
            Assert(cloneStart > 0, "CloneWithoutHexes not found.");
            int cloneEnd = sync.IndexOf("Patch_RunPostSynchronizationPasses", cloneStart, StringComparison.Ordinal);
            Assert(cloneEnd > cloneStart && !sync[cloneStart..cloneEnd].Contains("VisibleOccupiedCities", StringComparison.Ordinal),
                "CloneWithoutHexes must continue omitting VisibleOccupiedCities.");

            // Bounded capture fallback retry (4 x 1500ms = 6000ms) checking _capturesInProgress == 0.
            Assert(sync.Contains("FallbackMutexTimeoutMs = 1500;", StringComparison.Ordinal) &&
                   sync.Contains("FallbackMutexMaxAttempts = 4;", StringComparison.Ordinal) &&
                   sync.Contains("Monitor.TryEnter(mutex, FallbackMutexTimeoutMs, ref taken)", StringComparison.Ordinal) &&
                   sync.Contains("if (_capturesInProgress == 0)", StringComparison.Ordinal) &&
                   sync.Contains("++fallbackAttempts < FallbackMutexMaxAttempts", StringComparison.Ordinal),
                "SnapshotSyncHook.EnsureFreshCapture must retry FallbackMutexTimeoutMs up to FallbackMutexMaxAttempts (4) when _capturesInProgress == 0.");

            // OrderExecutorCore tracks EnteredPost and invalidates cache on timeout/exception/PendingOrUnverified/refresh error.
            Assert(core.Contains("internal volatile bool EnteredPost;", StringComparison.Ordinal) &&
                   core.Contains("command.EnteredPost=true;", StringComparison.Ordinal) &&
                   core.Contains("OrderOutcomeKind.PendingOrUnverified", StringComparison.Ordinal) &&
                   core.Contains("SnapshotSyncHook.InvalidateCache();", StringComparison.Ordinal),
                "OrderExecutorCore must track EnteredPost and call SnapshotSyncHook.InvalidateCache() whenever a posted sim order times out, throws, returns PendingOrUnverified, or fails post-order refresh.");

            // R23 P0-1: end_turn must invalidate cache non-blockingly instead of stalling on synchronous GetOverview(fresh: true).
            Assert(!core.Contains("SnapshotSyncHook.GetOverview(fresh: true);", StringComparison.Ordinal),
                "OrderExecutorCore must not synchronously block on SnapshotSyncHook.GetOverview(fresh: true) during ExecuteBatch/end_turn.");
            int invCount = 0;
            for (int idx = 0; (idx = core.IndexOf("SnapshotSyncHook.InvalidateCache();", idx, StringComparison.Ordinal)) >= 0; idx += 1)
                invCount++;
            Assert(invCount >= 2,
                "OrderExecutorCore must call SnapshotSyncHook.InvalidateCache() on both mid-turn/unverified mutations and end_turn completion.");

            // Preserve PureMap17Tests & VisibilitySettings17Tests contracts.
            Assert(core.Contains("insideOrderCheck || MainThreadWork.IsInsideDispatchedWork ? 0 : 500", StringComparison.Ordinal) &&
                   core.Contains("if (notSent!=null)return NoPost(actionId,actionType,notSent);", StringComparison.Ordinal) &&
                   core.Contains("if (!enteredPost && postError!=null)", StringComparison.Ordinal),
                "OrderExecutorCore must preserve existing PureMap17Tests and VisibilitySettings17Tests contracts.");
        });

        runTest("DeepR17A-3: BattleReportFacts marks _initDone and _initFailed volatile to fix double-checked locking visibility", () =>
        {
            string root = FindRepoRoot();
            string facts = StripCSharpComments(ReadRepoFile(root, "src/HumankindLLMBridge/Extractors/BattleReportFacts.cs"));

            Assert(facts.Contains("private static volatile bool _initDone;", StringComparison.Ordinal) &&
                   facts.Contains("private static volatile bool _initFailed;", StringComparison.Ordinal) &&
                   facts.Contains("if (_initDone) return !_initFailed;", StringComparison.Ordinal) &&
                   facts.Contains("lock (InitGate)", StringComparison.Ordinal),
                "BattleReportL1Reader must declare both _initDone and _initFailed as private static volatile bool for safe double-checked locking.");
        });

        runTest("DeepR17A-4: PreviewLockRetry centralizes 12x40ms contention backoff across preview handlers and wraps unsynchronized AISnapshots reads without breaking existing lock tests", () =>
        {
            string root = FindRepoRoot();
            string retry = StripCSharpComments(ReadRepoFile(root, "src/HumankindLLMBridge/Orders/PreviewLockRetry.cs"));

            Assert(retry.Contains("internal const int DefaultMaxAttempts = 12;", StringComparison.Ordinal) &&
                   retry.Contains("internal const int DefaultRetryDelayMs = 40;", StringComparison.Ordinal) &&
                   retry.Contains("internal static bool TryMainThreadLocked(", StringComparison.Ordinal) &&
                   retry.Contains("internal static bool TryWorkerLocked(", StringComparison.Ordinal) &&
                   retry.Contains("internal static bool TryRunWithLockRetry(", StringComparison.Ordinal) &&
                   retry.Contains("internal static bool TryReadPlayerRequestWithRetry", StringComparison.Ordinal) &&
                   retry.Contains("MainThreadWork.IsInsideDispatchedWork", StringComparison.Ordinal) &&
                   retry.Contains("CityRead.Locked(body, out innerBusy)", StringComparison.Ordinal),
                "PreviewLockRetry.cs must expose DefaultMaxAttempts=12, DefaultRetryDelayMs=40, and main-thread/worker/PlayerRequest retry helpers.");

            // Verify every assigned preview handler wires PreviewLockRetry.
            string[] mustWirePreviewLockRetry =
            {
                "src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.cs",
                "src/HumankindLLMBridge/Orders/BattlePreviewOrders.cs",
                "src/HumankindLLMBridge/Orders/BattleForecast.cs",
                "src/HumankindLLMBridge/Orders/ArmyCursor.cs",
                "src/HumankindLLMBridge/Orders/MilitaryAndCombatOrdersRoutePreview.cs",
                "src/HumankindLLMBridge/Orders/MovementOverlay.cs",
                "src/HumankindLLMBridge/Orders/WonderPlacementPreviewOrders.cs",
                "src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.cs",
                "src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Extended.cs",
                "src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Society.cs",
                "src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Units.cs",
                "src/HumankindLLMBridge/Orders/CombatAndAirPreviews.cs",
                "src/HumankindLLMBridge/Orders/CombatAndAirPreviews.ArmyActions.cs",
                "src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Operations.cs",
                "src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Extended.cs",
                "src/HumankindLLMBridge/Orders/WarDiplomacyDetails.cs"
            };
            foreach (string rel in mustWirePreviewLockRetry)
            {
                string src = StripCSharpComments(ReadRepoFile(root, rel));
                Assert(src.Contains("PreviewLockRetry.", StringComparison.Ordinal),
                    $"{rel} must use PreviewLockRetry for transient lock-contention retries.");
            }

            // Verify CityRead.Locked synchronization in key handlers previously reading AISnapshots unsynchronized.
            foreach (string rel in new[]
            {
                "src/HumankindLLMBridge/Orders/BattlePreviewOrders.cs",
                "src/HumankindLLMBridge/Orders/BattleForecast.cs",
                "src/HumankindLLMBridge/Orders/ArmyCursor.cs",
                "src/HumankindLLMBridge/Orders/MilitaryAndCombatOrdersRoutePreview.cs",
                "src/HumankindLLMBridge/Orders/CombatAndAirPreviews.cs",
                "src/HumankindLLMBridge/Orders/CombatAndAirPreviews.ArmyActions.cs",
                "src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Operations.cs",
                "src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Extended.cs",
                "src/HumankindLLMBridge/Orders/WarDiplomacyDetails.cs"
            })
            {
                string src = StripCSharpComments(ReadRepoFile(root, rel));
                Assert(src.Contains("CityRead.Locked(", StringComparison.Ordinal),
                    $"{rel} must protect AISnapshots reads under CityRead.Locked.");
            }

            // Preserve critical DeepRound04 / Cycle1 / Cycle2 / Batch2 tokens verbatim.
            string settle = StripCSharpComments(ReadRepoFile(root, "src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.cs"));
            string wonder = StripCSharpComments(ReadRepoFile(root, "src/HumankindLLMBridge/Orders/WonderPlacementPreviewOrders.cs"));
            string extras = StripCSharpComments(ReadRepoFile(root, "src/HumankindLLMBridge/Orders/NativeExtrasPreviews.cs"));
            string overlay = StripCSharpComments(ReadRepoFile(root, "src/HumankindLLMBridge/Orders/MovementOverlay.cs"));
            string route = StripCSharpComments(ReadRepoFile(root, "src/HumankindLLMBridge/Orders/MilitaryAndCombatOrdersRoutePreview.cs"));
            string battle = StripCSharpComments(ReadRepoFile(root, "src/HumankindLLMBridge/Orders/BattlePreviewOrders.cs"));

            Assert(settle.Contains("(OrderExecutor.InsideOrderCheck || MainThreadWork.IsInsideDispatchedWork) ? 0 : 500", StringComparison.Ordinal) &&
                   (wonder.Contains("CityRead.Locked(Project, out projectedBusy)", StringComparison.Ordinal) ||
                    wonder.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(Project,", StringComparison.Ordinal)) &&
                   wonder.Contains("Thread.Sleep(TransientDispatchRetryDelayMs)", StringComparison.Ordinal) &&
                   extras.Contains("TryCheckScopeLockedWithRetry", StringComparison.Ordinal) &&
                   overlay.Contains("MainThreadWork.TryRun(()=>current=SameArmy()", StringComparison.Ordinal) &&
                   overlay.Contains("MaxDispatchRetries = 3", StringComparison.Ordinal) &&
                   route.Contains("FindOwnArmy(seat,id,out bool mutexBusy)", StringComparison.Ordinal) &&
                   route.Contains("MaxBusyRetries=2", StringComparison.Ordinal) &&
                   battle.Contains("PlayerRequest.Read(", StringComparison.Ordinal),
                "Existing PureMap17 / DeepRound04 / Cycle1 / Cycle2 / Batch2 lock and preview contracts must remain 100% intact.");
        });

        runTest("DeepR17A-5: All Round 17A Bridge files obey strict net472/C#7.3 syntax, zero forbidden LocalEmpire/EffectMapper, and exact line caps", () =>
        {
            string root = FindRepoRoot();
            (string RelPath, int MaxLines, bool AllowEffectMapper, bool CheckNet472)[] owned =
            {
                ("src/HumankindLLMBridge/BridgeHttpServer.cs", 980, true, true),
                ("src/HumankindLLMBridge/SnapshotSyncHook.cs", 980, false, true),
                ("src/HumankindLLMBridge/Orders/OrderExecutorCore.cs", 980, false, true),
                ("src/HumankindLLMBridge/Extractors/BattleReportFacts.cs", 980, false, true),
                ("src/HumankindLLMBridge/Orders/PreviewLockRetry.cs", 250, false, true),
                ("src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.cs", 980, false, true),
                ("src/HumankindLLMBridge/Orders/BattlePreviewOrders.cs", 880, false, true),
                ("src/HumankindLLMBridge/Orders/BattleForecast.cs", 980, false, true),
                ("src/HumankindLLMBridge/Orders/ArmyCursor.cs", 980, false, true),
                ("src/HumankindLLMBridge/Orders/MilitaryAndCombatOrdersRoutePreview.cs", 980, false, true),
                ("src/HumankindLLMBridge/Orders/MovementOverlay.cs", 980, false, true),
                ("src/HumankindLLMBridge/Orders/WonderPlacementPreviewOrders.cs", 980, false, true),
                ("src/HumankindLLMBridge/Orders/NativeExtrasPreviews.cs", 750, false, true),
                ("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.cs", 980, false, true),
                ("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Extended.cs", 900, false, true),
                ("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Society.cs", 980, false, true),
                ("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Units.cs", 980, false, true),
                ("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.cs", 980, false, true),
                ("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.ArmyActions.cs", 980, false, true),
                ("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Operations.cs", 980, false, true),
                ("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Extended.cs", 980, false, true),
                ("src/HumankindLLMBridge/Orders/WarDiplomacyDetails.cs", 980, false, true),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound17ABridgeConcurrencyAndCacheTests.cs", 980, true, false)
            };

            foreach (var (relPath, maxLines, allowEffectMapper, checkNet472) in owned)
            {
                string fullPath = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(fullPath), $"Missing Round 17A owned file: {relPath}");
                string[] lines = File.ReadAllLines(fullPath);
                Assert(lines.Length > 0 && lines.Length <= maxLines,
                    $"{relPath} has {lines.Length} lines (strict cap <= {maxLines}).");

                if (!checkNet472) continue;

                string code = StripCSharpComments(string.Join("\n", lines));
                Assert(!code.Contains("LocalEmpire.", StringComparison.OrdinalIgnoreCase) &&
                       !code.Contains("Sandbox.LocalEmpire", StringComparison.OrdinalIgnoreCase),
                    $"{relPath} must contain zero LocalEmpire property/sandbox accesses.");
                if (!allowEffectMapper)
                {
                    Assert(!code.Contains("EffectMapper", StringComparison.Ordinal),
                        $"{relPath} must contain zero EffectMapper references.");
                }
                Assert(!code.Contains("is not null", StringComparison.Ordinal) &&
                       !Regex.IsMatch(code, @"\bnew\(\)") &&
                       !Regex.IsMatch(code, @"\bswitch\s*\{") &&
                       !code.Contains("^1", StringComparison.Ordinal) &&
                       !Regex.IsMatch(code, @"(?m)^\s*namespace\s+[\w.]+\s*;"),
                    $"{relPath} must use strict net472 / C# 7.3 compatible syntax.");
            }
        });
    }
}
