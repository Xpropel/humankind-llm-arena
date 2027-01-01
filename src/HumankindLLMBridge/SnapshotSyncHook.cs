using System;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using System.Threading;
using Amplitude.Mercury.AI;
using Amplitude.Mercury.Sandbox;
using HarmonyLib;
using HumankindArena.Contracts;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Hooks AISynchronizationController.RunPostSynchronizationPasses() to capture
    /// zero-race-condition, complete game snapshots on turn changes or on-demand HTTP
    /// refresh requests with zero steady-state FPS cost.
    /// </summary>
    internal static partial class SnapshotSyncHook
    {
        internal sealed class SnapshotUnavailableException : Exception { }
        // Heavy late-turn worlds (e.g. T420) spend 417-454ms per domain and >450ms including
        // native AI sync; give Sandbox.ThreadStart 3000ms before falling back off-sync so
        // _inOffSyncFallbackCapture does not suppress TryDetachment / sync-thread RPN reads.
        // Strictly below PublicationWaitMs (14000ms), leaving room for the 4x1500ms fallback window.
        private const int SyncCaptureWaitMs = 5000;
        // Cold match load extracts all 12 domains (~2.7s alone) before TurnBarrier holds the sandbox;
        // give the very first capture in a scope (scope.Completed == 0) headroom inside PublicationWaitMs.
        private const int ColdStartSyncCaptureWaitMs = 8000;
        private const int FallbackMutexTimeoutMs = 1500;
        private const int FallbackMutexMaxAttempts = 4;
        // A late world can take several seconds to extract. Wait only for a known in-flight
        // capture, outside the engine mutex. A stalled game without a producer still fails fast.
        internal const int PublicationWaitMs = 14000;
        private static int _capturesInProgress;
        private static long _syncPassCount;
        private static int _battleSyncWaiters;
        private static int _pendingSessionResets;
        private static long _lastCapturedUtcTicks;
        private static readonly FieldInfo FiSandboxFrame = AccessTools.Field(
            AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox"), "Frame");

        // One gate for lifetime, requests, publication and reads. Never enter an engine mutex or a
        // controller lock while holding it. Captures do their expensive work outside this gate.
        private static readonly object RefreshGate = new object();
        private static MatchSnapshotLifetime _active;
        private static volatile bool _shutdown;
        private static GameOverviewDto _cachedOverview;
        private static Dictionary<int, PlayerObservation> _cachedFullViews;
        private static volatile BattleWaitPublication _battleWaitPublication;
        private static SpectatorGodViewDto _cachedGodView;
        private static DateTimeOffset _lastSnapshotUtc = DateTimeOffset.MinValue;
        private static bool _hasPublishedInScope;
        private static int _lastKnownTurn = -1;
        private static int _lastKnownFrame = -1;
        private static int _lastOverviewTurn = -1;
        private static bool _cachedOverviewStale;
        private static int _cachedViewsTurn = -1;
        private static int _cachedViewsFrame = -1;
        private static long _invalidationEpoch;
        private static long _cachedOverviewSeq;
        private static GameOverviewDto _lastObserverOverview;
        private static SpectatorGodViewDto _lastObserverGodView;
        private static Dictionary<int, PlayerObservation> _lastObserverFullViews;
        [ThreadStatic] internal static bool IsOnSandboxSyncThread;
        [ThreadStatic] private static MatchSnapshotLifetime _extracting;

        internal static bool Closing => _shutdown;
        internal static MatchSnapshotLifetime ObservedScope => Volatile.Read(ref _active);
        internal static MatchSnapshotLifetime ObservedBattleScope => ObservedScope;

        internal static DateTimeOffset NextCapturedAtUtc()
        {
            while (true)
            {
                long prev = Volatile.Read(ref _lastCapturedUtcTicks);
                long now = DateTimeOffset.UtcNow.Ticks;
                long next = now > prev ? now : (prev + 1L);
                if (Interlocked.CompareExchange(ref _lastCapturedUtcTicks, next, prev) == prev)
                    return new DateTimeOffset(next, TimeSpan.Zero);
            }
        }

        internal static string CurrentRulesLoadId
        {
            get
            {
                string id;
                bool shouldResetCaches;
                lock (RefreshGate) id = ObserveLocked(out shouldResetCaches)?.LoadId;
                FlushDeferredSessionResetsIfUnlocked(shouldResetCaches);
                return id;
            }
        }

        internal static bool MatchesLoad(string loadId)
        {
            bool matched;
            bool shouldResetCaches = false;
            lock (RefreshGate)
                matched = !string.IsNullOrEmpty(loadId) && ObserveLocked(out shouldResetCaches)?.LoadId == loadId;
            FlushDeferredSessionResetsIfUnlocked(shouldResetCaches);
            return matched;
        }

        // Use a private per-load key for first-seen ledgers, messages and turn permissions. The engine
        // GameId in the external contract stays intact so a saved match can still be resumed.
        internal static string CacheKey
        {
            get
            {
                string key;
                bool shouldResetCaches;
                lock (RefreshGate)
                {
                    var live = ObserveLocked(out shouldResetCaches);
                    // Do not let a delayed extractor write old observations into a replacement match.
                    if (_extracting != null && live != _extracting) throw new SnapshotUnavailableException();
                    key = live?.CacheKey ?? string.Empty;
                }
                FlushDeferredSessionResetsIfUnlocked(shouldResetCaches);
                return key;
            }
        }

        internal static event Action SessionCleared;

        private static void ClearLocked()
        {
            _active?.Close();
            _battleWaitPublication=null;
            _active = null;
            _capturesInProgress = 0;
            _cachedOverview = null;
            _cachedFullViews = null;
            _cachedGrid = default;
            _cachedGodView = null;
            _observerSource = null;
            _lastFullObserverGodView = null;
            _lastSnapshotUtc = DateTimeOffset.MinValue;
            _hasPublishedInScope = false;
            _lastKnownTurn = -1;
            _lastKnownFrame = -1;
            _lastOverviewTurn = -1;
            _cachedOverviewStale = false;
            _cachedViewsTurn = -1;
            _cachedViewsFrame = -1;
            _lastObserverOverview = null;
            _lastObserverGodView = null;
            _lastObserverFullViews = null;
            AbortPendingSingleSeatLocked();
            AbortPendingSyncWork();
            Interlocked.Exchange(ref _pendingSessionResets, 1);
            Monitor.PulseAll(RefreshGate);
        }

        private static void FlushDeferredSessionResets(bool shouldResetCaches)
        {
            if (!shouldResetCaches && Interlocked.CompareExchange(ref _pendingSessionResets, 0, 1) == 0)
                return;
            if (shouldResetCaches)
                Interlocked.Exchange(ref _pendingSessionResets, 0);
            CityStatusDurations.Reset();
            NativeDescriptorEffectFormatter.Reset();
            CivicChoiceNativeEffects.Reset();
            CaptureDiagnostics.Reset();
            ResetOffSyncSkipCounter();
            SocietyRead.Reset();
            CompleteHumanStateExtractor.ResetSlowSections();
            MatchRulesExtractor.Reset();
            SandboxCostCache.Reset();
            try { SessionCleared?.Invoke(); } catch { CaptureDiagnostics.Unavailable(); }
            LateWarTelemetryExtractor.ClearLiveEntityMapsCache();
        }

        private static void FlushDeferredSessionResetsIfUnlocked(bool shouldResetCaches)
        {
            if (!shouldResetCaches && Volatile.Read(ref _pendingSessionResets) == 0)
                return;
            if (IsOnSandboxSyncThread || _extracting != null)
            {
                if (Plugin.HasMainThreadHost)
                    Plugin.EnqueueMainThread(() => FlushDeferredSessionResets(false));
                return;
            }
            FlushDeferredSessionResets(shouldResetCaches);
        }

        /// <summary>
        /// Clears cached pre-order snapshot projections without altering match lifetime or in-flight capture state,
        /// guaranteeing that subsequent <c>fresh=false</c> reads force a fresh capture.
        /// </summary>
        internal static void InvalidateCache()
        {
            long nextEpoch = PlayerObservation.NextSequence();
            while (true)
            {
                long cur = Volatile.Read(ref _invalidationEpoch);
                if (cur >= nextEpoch || Interlocked.CompareExchange(ref _invalidationEpoch, nextEpoch, cur) == cur) break;
            }
            lock (RefreshGate)
            {
                _cachedOverview = null;
                if (_cachedFullViews != null) _cachedFullViews.Clear();
                _cachedGrid = default;
                _cachedGodView = null;
                _observerSource = null;
                _cachedOverviewStale = true;
                _cachedViewsTurn = -1;
                _cachedViewsFrame = -1;
                _cachedOverviewSeq = 0L;
            }
            LateWarTelemetryExtractor.ClearLiveEntityMapsCache();
            SandboxCostCache.Reset();
        }

        private static MatchSnapshotLifetime ObserveLocked() => ObserveLocked(out _);

        private static MatchSnapshotLifetime ObserveLocked(out bool shouldResetCaches)
        {
            shouldResetCaches = false;
            string id = _shutdown || !SandboxManager.IsStarted ? null : SandboxAccess.GameId;
            if (_active != null && !_active.Matches(id))
            {
                ClearLocked();
                shouldResetCaches = true;
            }
            if (_active == null && !string.IsNullOrWhiteSpace(id))
                _active = new MatchSnapshotLifetime(id);
            return _active;
        }

        private static void ResetLifetime(bool closing)
        {
            bool shouldResetCaches;
            lock (RefreshGate)
            {
                _shutdown = closing;
                ClearLocked();
                shouldResetCaches = true;
            }
            FlushDeferredSessionResetsIfUnlocked(shouldResetCaches);
        }

        [HarmonyPatch(typeof(SandboxManager), "Shutdown")]
        internal static class Patch_Shutdown
        {
            static void Prefix() { ResetLifetime(true); ScenarioPreparation.Clear("Shutdown"); }
        }

        [HarmonyPatch(typeof(SandboxManager), "Start")]
        internal static class Patch_Start
        {
            static void Prefix() { ResetLifetime(false); ScenarioPreparation.OnStart(); }
        }

        // Loading a save can reuse the same sandbox and GameID without an intervening HTTP poll.
        [HarmonyPatch("Amplitude.Mercury.AI.AISynchronizationController, Amplitude.Mercury.Firstpass", "InitializeOnLoad")]
        internal static class Patch_InitializeOnLoad
        {
            static void Prefix()
            {
                bool shouldResetCaches;
                lock (RefreshGate)
                {
                    ClearLocked();
                    shouldResetCaches = true;
                }
                FlushDeferredSessionResetsIfUnlocked(shouldResetCaches);
            }
        }

        public static bool IsInGame
        {
            get
            {
                bool value, shouldResetCaches;
                lock (RefreshGate) value = ObserveLocked(out shouldResetCaches) != null && (_cachedOverview != null || _hasPublishedInScope);
                FlushDeferredSessionResetsIfUnlocked(shouldResetCaches);
                return value;
            }
        }
        // Both full and single-seat publication update this clock while
        // holding RefreshGate. The cached overview may be older.
        internal static void CopyPublicationTo(BridgeHealthDto health)
        {
            bool shouldResetCaches;
            lock (RefreshGate)
            {
                bool published = ObserveLocked(out shouldResetCaches) != null && _hasPublishedInScope;
                HumankindArena.PlayerScope.PublishedClock.CopyTo(health, published,
                    _lastKnownTurn, _lastKnownFrame, _lastSnapshotUtc,
                    _cachedViewsTurn, _cachedViewsFrame, _cachedFullViews == null ? 0 : _cachedFullViews.Count);
            }
            FlushDeferredSessionResetsIfUnlocked(shouldResetCaches);
        }

        public static int LastTurn
        {
            get
            {
                int value;
                bool shouldResetCaches;
                lock (RefreshGate) { ObserveLocked(out shouldResetCaches); value = _lastKnownTurn; }
                FlushDeferredSessionResetsIfUnlocked(shouldResetCaches);
                return value;
            }
        }
        public static int LastFrame
        {
            get
            {
                int value;
                bool shouldResetCaches;
                lock (RefreshGate) { ObserveLocked(out shouldResetCaches); value = _lastKnownFrame; }
                FlushDeferredSessionResetsIfUnlocked(shouldResetCaches);
                return value;
            }
        }
        public static DateTimeOffset LastSnapshotUtc
        {
            get
            {
                DateTimeOffset value;
                bool shouldResetCaches;
                lock (RefreshGate) { ObserveLocked(out shouldResetCaches); value = _lastSnapshotUtc; }
                FlushDeferredSessionResetsIfUnlocked(shouldResetCaches);
                return value;
            }
        }
        public static int CachedEmpireCount
        {
            get
            {
                int value;
                bool shouldResetCaches;
                lock (RefreshGate) { ObserveLocked(out shouldResetCaches); value = _cachedFullViews != null ? _cachedFullViews.Count : 0; }
                FlushDeferredSessionResetsIfUnlocked(shouldResetCaches);
                return value;
            }
        }

        private static MatchSnapshotLifetime ReadScope(bool fresh, bool? observerHexes = null)
        {
            MatchSnapshotLifetime scope;
            bool hitCache = false;
            bool shouldResetCaches;
            lock (RefreshGate)
            {
                scope = ObserveLocked(out shouldResetCaches);
                var liveGame = AISnapshots.Game;
                if (scope != null && !fresh && _cachedOverview != null && !_cachedOverviewStale &&
                    _cachedOverviewSeq > Volatile.Read(ref _invalidationEpoch) &&
                    liveGame != null && _cachedOverview.Turn == liveGame.Turn &&
                    _cachedOverview.SandboxFrame == liveGame.SandboxFrame)
                    hitCache = observerHexes.HasValue ? CurrentObserverLocked(scope, _observerSource) :
                        CurrentGridLocked(liveGame);
            }
            FlushDeferredSessionResetsIfUnlocked(shouldResetCaches);
            if (scope == null || hitCache) return scope;
            if (observerHexes.HasValue) RefreshObserver(scope, observerHexes.Value);
            else EnsureFreshCapture(scope);
            return scope;
        }

        public static GameOverviewDto GetOverview(bool fresh)
        {
            var scope = ReadScope(fresh);
            if (scope == null) return BuildNotInGameOverview();
            var spectator = SpectatorController.GetConfig();
            var render = RenderModeController.GetConfig();
            var session = SessionController.GetStatus();
            GameOverviewDto result = null;
            bool shouldResetCaches;
            lock (RefreshGate)
            {
                if (ObserveLocked(out shouldResetCaches) == scope && _cachedOverview != null &&
                    !_cachedOverviewStale && CurrentGridLocked(AISnapshots.Game) && _cachedOverviewSeq > Volatile.Read(ref _invalidationEpoch))
                    result = ResponseOverview(_cachedOverview, spectator, render, session);
            }
            FlushDeferredSessionResetsIfUnlocked(shouldResetCaches);
            if (result == null) throw new SnapshotUnavailableException();
            return result;
        }

        // Never refresh or wait for a capture on the simulation thread. Read
        // only an immutable envelope already published for this same player.
        internal static EmpireCompleteHumanView PublishedForBattleWait(MatchSnapshotLifetime scope,int seat)
        {
            // Never compete for RefreshGate or use an invalidated HTTP cache.
            // AwaitingDecision still checks the current native actor, battle,
            // phase, round, ready/AI flags and eligibility after finding this ID.
            if (_shutdown || scope==null || scope!=ObservedBattleScope)return null;
            return _battleWaitPublication?.Candidate(scope,seat);
        }

        internal static PlayerObservation Player(int empireIndex, bool includeHexes, bool fresh)
        {
            if (empireIndex < 0) return null;
            MatchSnapshotLifetime scope;
            PlayerObservation cachedHit = null;
            bool shouldResetCaches;
            lock (RefreshGate)
            {
                scope = ObserveLocked(out shouldResetCaches);
                var liveGame = AISnapshots.Game;
                if (scope != null && !fresh && _cachedFullViews != null &&
                    _cachedFullViews.TryGetValue(empireIndex, out var cached) &&
                    cached != null && cached.CaptureSequence > Volatile.Read(ref _invalidationEpoch) &&
                    cached.View?.Meta != null && liveGame != null &&
                    cached.View.Meta.EmpireIndex == empireIndex && cached.View.Meta.LoadId == scope.LoadId &&
                    cached.View.Meta.Turn == liveGame.Turn && CurrentGridLocked(liveGame))
                {
                    bool matchesLiveFrame = cached.View.Meta.SandboxFrame == liveGame.SandboxFrame;
                    bool matchesOverviewFrame = _cachedOverview != null && !_cachedOverviewStale &&
                        _cachedOverview.LoadId == scope.LoadId &&
                        _cachedOverview.Turn == liveGame.Turn &&
                        _cachedOverview.SandboxFrame == cached.View.Meta.SandboxFrame &&
                        _cachedViewsTurn == liveGame.Turn &&
                        _cachedViewsFrame == _cachedOverview.SandboxFrame &&
                        liveGame.SandboxFrame >= cached.View.Meta.SandboxFrame;
                    if (matchesLiveFrame || matchesOverviewFrame)
                    {
                        cachedHit = cached;
                    }
                }
            }
            FlushDeferredSessionResetsIfUnlocked(shouldResetCaches);
            if (scope == null) return null;
            if (cachedHit != null)
            {
                if (includeHexes && cachedHit.View.Map?.HexTilesIncluded != true)
                    throw new SnapshotUnavailableException();
                return cachedHit;
            }
            var observation = CaptureSingleSeat(scope, empireIndex);
            if (observation == null) return null;
            if (includeHexes && observation.View?.Map?.HexTilesIncluded != true)
                throw new SnapshotUnavailableException();
            return observation;
        }

        internal static int? ReadLiveSandboxFrameInternal()
        {
            return ReadLiveSandboxFrame();
        }

        private static int? ReadLiveSandboxFrame()
        {
            try
            {
                if (FiSandboxFrame != null && FiSandboxFrame.GetValue(null) is int frame && frame >= 0)
                    return frame;
            }
            catch { CaptureDiagnostics.Unavailable(); }
            return null;
        }

        private static bool WaitForOneBattleSync(MatchSnapshotLifetime scope, int? currentSandboxFrame)
        {
            long startPass = Volatile.Read(ref _syncPassCount);
            var wait = Stopwatch.StartNew();
            lock (RefreshGate)
            {
                _battleSyncWaiters++;
                try
                {
                    while (!scope.Closed && ObserveLocked() == scope)
                    {
                        var g = AISnapshots.Game;
                        if (g != null && AreSnapshotsSyncedForLiveFrame(g.SandboxFrame, currentSandboxFrame, ReadLastAiSyncFrame()))
                            return true;
                        if (Volatile.Read(ref _syncPassCount) != startPass && g != null)
                            return true;
                        int remaining = SyncCaptureWaitMs - (int)wait.ElapsedMilliseconds;
                        if (remaining <= 0) break;
                        Monitor.Wait(RefreshGate, remaining);
                    }
                    return !scope.Closed && ObserveLocked() == scope;
                }
                finally
                {
                    _battleSyncWaiters--;
                }
            }
        }

        // Single-seat tactical micro-capture for read-only battle previews.
        // Never reads or writes shared HTTP/overview/spectator caches or match publication.
        internal static PlayerObservation PlayerBattle(int viewer)
        {
            if (viewer < 0 || _shutdown) return null;
            MatchSnapshotLifetime scope;
            lock (RefreshGate)
            {
                scope = ObserveLocked();
                if (scope == null || scope.Closed) return null;
            }

            int? currentSandboxFrame = ReadLiveSandboxFrame();
            var preGame = AISnapshots.Game;
            if (preGame == null || !AreSnapshotsSyncedForLiveFrame(preGame.SandboxFrame, currentSandboxFrame, ReadLastAiSyncFrame()))
            {
                if (!WaitForOneBattleSync(scope, currentSandboxFrame))
                    return null;
            }

            PlayerObservation CaptureUnderApiMutex()
            {
                lock (RefreshGate)
                {
                    if (ObserveLocked() != scope || scope.Closed) return null;
                }

                var gameSnap = AISnapshots.Game;
                var worldSnap = AISnapshots.World;
                if (gameSnap == null || worldSnap == null || gameSnap.MajorEmpires == null ||
                    worldSnap.Tiles == null || gameSnap.SandboxFrame < 0)
                    return null;

                string currentGameId = SandboxAccess.GameId;
                if (string.IsNullOrWhiteSpace(currentGameId) || !scope.Matches(currentGameId))
                    return null;

                bool viewerAlive = false;
                for (int i = 0; i < gameSnap.MajorEmpires.Length; i++)
                {
                    var candidate = gameSnap.MajorEmpires[i];
                    if (candidate != null && candidate.EmpireIndex == viewer)
                    {
                        viewerAlive = candidate.IsAlive;
                        break;
                    }
                }
                if (!viewerAlive) return null;

                var previous = _extracting;
                _extracting = scope;
                PlayerObservation observation;
                try
                {
                    observation = PlayerObservation.Capture(() =>
                    {
                        var battleView = BattleScopeExtraction.ExtractPlayerBattleView(viewer, gameSnap, worldSnap);
                        if (battleView?.Meta != null)
                        {
                            battleView.Meta.LoadId = scope.LoadId;
                            battleView.Meta.GameId = currentGameId;
                            battleView.Meta.SandboxFrame = gameSnap.SandboxFrame;
                        }
                        return battleView;
                    });
                }
                finally
                {
                    _extracting = previous;
                }

                var v = observation?.View;
                if (v?.Meta == null || !v.Meta.IsAlive || v.Meta.EmpireIndex != viewer ||
                    v.Meta.GameId != scope.GameId || v.Meta.LoadId != scope.LoadId ||
                    v.Meta.Turn != gameSnap.Turn || v.Meta.SandboxFrame != gameSnap.SandboxFrame ||
                    !ReferenceEquals(gameSnap, AISnapshots.Game) || !ReferenceEquals(worldSnap, AISnapshots.World))
                    return null;

                lock (RefreshGate)
                {
                    if (ObserveLocked() != scope || scope.Closed) return null;
                }
                return observation;
            }

            return ExecutePlayerBattleCapture(scope, CaptureUnderApiMutex);
        }

        public static EmpireCompleteHumanView GetEmpireHumanView(int empireIndex, bool includeHexes, bool fresh)
        {
            var view=Player(empireIndex,includeHexes,fresh)?.View;
            return !includeHexes && view?.Map?.HexTilesIncluded == true ? CloneWithoutHexes(view) : view;
        }

        public static SpectatorGodViewDto GetGodView(bool includeHexes, bool fresh)
        {
            var scope = ReadScope(fresh, includeHexes);
            if (scope == null) return null;
            var spectator = SpectatorController.GetConfig();
            var render = RenderModeController.GetConfig();
            var session = SessionController.GetStatus();
            try
            {
                var current = BuildGodViewOnDemand(scope, includeHexes);
                return current?.Overview == null ? null : ProjectGodView(current, includeHexes, spectator, render, session);
            }
            finally { FlushDeferredSessionResetsIfUnlocked(false); }
        }

        // Data from a published snapshot is immutable. Configuration is attached to a new envelope
        // for each request and never written into the cached overview shared by other readers.
        private static GameOverviewDto ResponseOverview(GameOverviewDto g,SpectatorConfigDto spectator,
            RenderConfigDto render,SessionStatusDto session) => new GameOverviewDto
        {
            PluginVersion=g.PluginVersion,Modules=g.Modules,IsInGame=g.IsInGame,GameId=g.GameId,LoadId=g.LoadId,Turn=g.Turn,
            SandboxFrame=g.SandboxFrame,CurrentSandboxState=g.CurrentSandboxState,GameSpeedMultiplier=g.GameSpeedMultiplier,
            WorldWidth=g.WorldWidth,WorldHeight=g.WorldHeight,WorldWrap=g.WorldWrap,WorldSeed=g.WorldSeed,
            NumberOfMajorEmpires=g.NumberOfMajorEmpires,NumberOfMinorEmpires=g.NumberOfMinorEmpires,
            LocalEmpireIndex=g.LocalEmpireIndex,EndGameStatus=g.EndGameStatus,FinalScoreboard=g.FinalScoreboard,CapturedAtUtc=g.CapturedAtUtc,
            Spectator=spectator,Render=render,Session=session,MajorEmpires=g.MajorEmpires,MinorEmpires=g.MinorEmpires
        };

        private static void EnsureFreshCapture(MatchSnapshotLifetime scope, ObserverDemand request = null)
        {
            long generation;
            Interlocked.Increment(ref _pendingFullCaptureCount);
            try
            {
                lock (RefreshGate)
                {
                    if (ObserveLocked() != scope) throw new SnapshotUnavailableException();
                    generation = scope.Request();
                    if (request != null)
                    {
                        request.Generation = generation;
                        ObserverRequests.Add(request);
                    }
                    int syncWaitMs = scope.Completed == 0 ? ColdStartSyncCaptureWaitMs : SyncCaptureWaitMs;
                    var wait = Stopwatch.StartNew();
                    while (!scope.Closed && scope.Completed < generation)
                    {
                        int remaining = syncWaitMs - (int)wait.ElapsedMilliseconds;
                        if (remaining <= 0) break;
                        Monitor.Wait(RefreshGate, remaining);
                    }
                    if (ObserveLocked() != scope) throw new SnapshotUnavailableException();
                    if (scope.Completed >= generation) return;
                }
            }
            finally
            {
                Interlocked.Decrement(ref _pendingFullCaptureCount);
            }

            var elapsed = Stopwatch.StartNew();
            int fallbackAttempts = 0;
            while (true)
            {
                // Requests that arrived before a capture started share its publication.
                // A later request must still see a generation that started after its arrival.
                lock (RefreshGate)
                {
                    while (ObserveLocked() == scope && scope.Completed < generation && _capturesInProgress != 0)
                    {
                        int remaining = PublicationWaitMs - (int)elapsed.ElapsedMilliseconds;
                        if (remaining <= 0) throw new SnapshotUnavailableException();
                        Monitor.Wait(RefreshGate, remaining);
                    }
                    if (ObserveLocked() != scope) throw new SnapshotUnavailableException();
                    if (scope.Completed >= generation) return;
                    if (elapsed.ElapsedMilliseconds >= PublicationWaitMs) throw new SnapshotUnavailableException();
                }
                object mutex = SandboxAccess.GetAiApiMutex();
                bool taken = false;
                try
                {
                    if (mutex != null) Monitor.TryEnter(mutex, FallbackMutexTimeoutMs, ref taken);
                    if (taken && ReferenceEquals(mutex, SandboxAccess.GetAiApiMutex()))
                    {
                        if (Volatile.Read(ref _capturesInProgress) != 0)
                            continue;
                        bool prevOffSync = _inOffSyncFallbackCapture;
                        _inOffSyncFallbackCapture = !IsOnSandboxSyncThread;
                        try { CaptureAllInsideSafeBoundary(scope, generation); }
                        finally { _inOffSyncFallbackCapture = prevOffSync; }
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log?.LogWarning($"[SnapshotSync] Mutex fallback capture error: {ex.Message}");
                }
                finally
                {
                    if (taken) Monitor.Exit(mutex);
                    FlushDeferredSessionResetsIfUnlocked(false);
                }
                lock (RefreshGate)
                {
                    if (ObserveLocked() != scope) throw new SnapshotUnavailableException();
                    if (scope.Completed >= generation) return;
                    // Bounded retry when Monitor.TryEnter timed out against live Synchronize()
                    // (up to FallbackMutexMaxAttempts x FallbackMutexTimeoutMs = 6000ms).
                    // Never spin on unavailable game data or silently return the prior frame.
                    if (_capturesInProgress == 0)
                    {
                        if (!taken && mutex != null && ++fallbackAttempts < FallbackMutexMaxAttempts &&
                            elapsed.ElapsedMilliseconds < PublicationWaitMs)
                        {
                            Monitor.Wait(RefreshGate, 50);
                            continue;
                        }
                        throw new SnapshotUnavailableException();
                    }
                }
            }
        }

        private static bool CaptureAllInsideSafeBoundary(MatchSnapshotLifetime scope, long minimumGeneration)
        {
            long generation, serial;
            bool? observerHexes;
            lock (RefreshGate)
            {
                if (ObserveLocked() != scope || (minimumGeneration > 0 && scope.Completed >= minimumGeneration)) return false;
                generation = scope.Requested;
                serial = scope.BeginCapture();
                observerHexes = RequestedGodViewLocked(scope, generation);
                _capturesInProgress++;
            }

            var previous = _extracting;
            _extracting = scope;
            try { return ExtractAndPublish(scope, generation, serial, observerHexes); }
            finally
            {
                _extracting = previous;
                lock (RefreshGate)
                {
                    if (_active == scope) _capturesInProgress--;
                    Monitor.PulseAll(RefreshGate);
                }
            }
        }

        private static bool ExtractAndPublish(MatchSnapshotLifetime scope, long generation, long serial, bool? observerHexes)
        {
            var gameSnap = AISnapshots.Game;
            var worldSnap = AISnapshots.World;
            var observerClock = ReadObserverClock(capturing: true);
            var grid = CompleteHumanStateExtractor.TileCoverage(gameSnap, worldSnap);
            if (gameSnap?.MajorEmpires == null || gameSnap.MajorEmpires.Length == 0 || !grid.Complete) return false;

            LlmTurnBarrierController.OnTurnObserved(gameSnap.Turn);
            var overview = CompleteHumanStateExtractor.ExtractOverview();
            var observations = new Dictionary<int, PlayerObservation>(gameSnap.MajorEmpires.Length);
            var views = new Dictionary<int, EmpireCompleteHumanView>(gameSnap.MajorEmpires.Length);
            foreach (var me in gameSnap.MajorEmpires)
            {
                if (me == null) continue;
                var observation=PlayerObservation.Capture(() =>
                {
                    var own=CompleteHumanStateExtractor.ExtractEmpireHumanView(me.EmpireIndex,true);
                    if (own?.Meta != null) own.Meta.LoadId = scope.LoadId;
                    MapPingFacts.Capture(own,scope);
                    return own;
                });
                observations.Add(me.EmpireIndex, observation);
                views.Add(me.EmpireIndex, observation.View);
            }
            // Use each seat's live, checked formations. The AI array can contain released slots.
            foreach (var summary in overview.MajorEmpires)
            {
                if (!views.TryGetValue(summary.EmpireIndex,out var own) || own?.Military==null ||
                    own.Meta?.EmpireIndex!=summary.EmpireIndex || own.UnavailableSections.Count!=0)continue;
                var military=own.Military;
                summary.ArmyCount=military.OwnArmies.Count;
                summary.SquadronCount=military.OwnSquadrons.Count;
                bool complete=true;
                int count=0;
                foreach (var squad in military.OwnSquadrons)
                {
                    if (squad.OwnRosterVerified!=true || squad.UnitCount!=squad.Units.Count)
                    {complete=false;break;}
                    count+=squad.UnitCount;
                }
                if (complete)summary.AircraftCount=count;
                summary.FormationCountsVerified=complete;
            }
            var source = new ObserverSource(overview, views, observerClock);
            SpectatorGodViewDto prepared = null;
            if (observerHexes.HasValue) source = PrepareObserver(source, observerHexes.Value, out prepared);
            lock (RefreshGate)
            {
                if (ObserveLocked() != scope || !ReferenceEquals(gameSnap, AISnapshots.Game) ||
                    !ReferenceEquals(worldSnap, AISnapshots.World) ||
                    !grid.Matches(CompleteHumanStateExtractor.TileCoverage(gameSnap, worldSnap)) ||
                    !scope.TryComplete(serial, generation, SandboxAccess.GameId, gameSnap.Turn,
                        gameSnap.SandboxFrame, overview, views)) return false;
                _battleWaitPublication=new BattleWaitPublication(scope,gameSnap.Turn,gameSnap.SandboxFrame,views);
                _cachedOverview = overview;
                _cachedOverviewStale = false;
                _cachedOverviewSeq = PlayerObservation.NextSequence();
                _cachedFullViews = observations;
                _cachedGrid = grid.Bind(gameSnap, worldSnap);
                _cachedViewsTurn = gameSnap.Turn;
                _cachedViewsFrame = gameSnap.SandboxFrame;
                PublishObserverSourceLocked(scope, source, prepared);
                _hasPublishedInScope = true;
                _lastKnownTurn = gameSnap.Turn;
                _lastKnownFrame = gameSnap.SandboxFrame;
                _lastOverviewTurn = gameSnap.Turn;
                _lastObserverOverview = overview;
                _lastObserverFullViews = new Dictionary<int, PlayerObservation>(observations);
                _lastSnapshotUtc = NextCapturedAtUtc();
                Monitor.PulseAll(RefreshGate);
                return true;
            }
        }

        internal static GameOverviewDto BuildNotInGameOverview()
        {
            return new GameOverviewDto
            {
                PluginVersion = Plugin.PluginVersion, Modules=Plugin.Modules,
                IsInGame = false,
                // A menu has no turn, dimensions, seed, speed or sandbox state.
                CapturedAtUtc = NextCapturedAtUtc(),
                Spectator = SpectatorController.GetConfig(),
                Render = RenderModeController.GetConfig(),
                Session = SessionController.GetStatus()
            };
        }

        private static EmpireCompleteHumanView CloneWithoutHexes(EmpireCompleteHumanView src)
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
                    // Occupied-city center rows remain null on hex-free clones per CityControlVisibility.Safe (EmpireControl17Tests).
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

        [HarmonyPatch("Amplitude.Mercury.AI.AISynchronizationController, Amplitude.Mercury.Firstpass", "RunPostSynchronizationPasses")]
        internal static class Patch_RunPostSynchronizationPasses
        {
            static void Postfix()
            {
                try
                {
                    MatchSnapshotLifetime activeScope;
                    MatchSnapshotLifetime scope;
                    List<PendingSingleSeatCapture> pendingSingles = null;
                    bool entering;
                    bool shouldResetCaches;
                    var gameSnap = AISnapshots.Game;
                    lock (RefreshGate)
                    {
                        Interlocked.Increment(ref _syncPassCount);
                        if (_battleSyncWaiters > 0) Monitor.PulseAll(RefreshGate);
                        activeScope = ObserveLocked(out shouldResetCaches);
                        scope = activeScope;
                        if (activeScope == null || gameSnap?.MajorEmpires == null || gameSnap.MajorEmpires.Length == 0)
                        {
                            entering = false;
                            scope = null;
                        }
                        else
                        {
                            pendingSingles = DrainPendingSingleSeatLocked(activeScope);
                            entering = !_hasPublishedInScope;
                            if (!entering && gameSnap.Turn == _lastOverviewTurn && scope.Completed >= scope.Requested)
                                scope = null;
                        }
                    }
                    if (shouldResetCaches && Plugin.HasMainThreadHost)
                        Plugin.EnqueueMainThread(() => FlushDeferredSessionResets(false));
                    if (activeScope == null || gameSnap?.MajorEmpires == null || gameSnap.MajorEmpires.Length == 0)
                        return;
                    if (Volatile.Read(ref _pendingSyncWorkCount) > 0)
                    {
                        bool prevSyncWorkPre = IsOnSandboxSyncThread;
                        IsOnSandboxSyncThread = true;
                        try { DrainSyncWorkItemsOnSandboxThread(true); }
                        finally { IsOnSandboxSyncThread = prevSyncWorkPre; }
                    }
                    bool fullPublished = false;
                    if (scope != null)
                    {
                        if (entering && SpectatorController.AllAiAutoPlay)
                        {
                            var enteringScope = scope;
                            Plugin.EnqueueMainThread(() =>
                            {
                                lock (RefreshGate) { if (ObserveLocked() != enteringScope) return; }
                                if (SpectatorController.AllAiAutoPlay) SpectatorController.ApplyAllAiModeInternal(true);
                            });
                        }
                        bool prevSync = IsOnSandboxSyncThread;
                        IsOnSandboxSyncThread = true;
                        try { fullPublished = CaptureAllInsideSafeBoundary(scope, 0); }
                        finally { IsOnSandboxSyncThread = prevSync; }
                    }
                    if (pendingSingles != null && pendingSingles.Count > 0)
                    {
                        ProcessPendingSingleSeatOnSyncThread(activeScope, pendingSingles, fullPublished);
                    }
                    if (Volatile.Read(ref _pendingSyncWorkCount) > 0)
                    {
                        bool prevSyncWork = IsOnSandboxSyncThread;
                        IsOnSandboxSyncThread = true;
                        try { DrainSyncWorkItemsOnSandboxThread(true); }
                        finally { IsOnSandboxSyncThread = prevSyncWork; }
                    }
                }
                catch (Exception ex)
                {
                    // Uncompleted requests stay pending and can retry on the next pass or their mutex fallback.
                    Plugin.Log?.LogWarning($"[SnapshotSync] Postfix capture warning: {ex.Message}");
                }
            }
        }
    }
}
