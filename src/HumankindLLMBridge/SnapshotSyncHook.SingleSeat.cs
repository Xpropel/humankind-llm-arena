using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace HumankindLLMBridge
{
    internal static partial class SnapshotSyncHook
    {
        private sealed class PendingSingleSeatCapture
        {
            public MatchSnapshotLifetime Scope;
            public int EmpireIndex;
            public bool Completed;
            public bool Succeeded;
            public bool SeatMissing;
            public PlayerObservation Result;
        }

        private static readonly List<PendingSingleSeatCapture> _pendingSingleSeatCaptures =
            new List<PendingSingleSeatCapture>();

        private static void AbortPendingSingleSeatLocked()
        {
            if (_pendingSingleSeatCaptures.Count == 0) return;
            for (int i = 0; i < _pendingSingleSeatCaptures.Count; i++)
            {
                var req = _pendingSingleSeatCaptures[i];
                req.Completed = true;
                req.Succeeded = false;
            }
            int abortedCount = _pendingSingleSeatCaptures.Count;
            _pendingSingleSeatCaptures.Clear();
            if (abortedCount > 0)
                Interlocked.Add(ref _pendingSingleSeatCount, -abortedCount);
        }

        private static List<PendingSingleSeatCapture> DrainPendingSingleSeatLocked(MatchSnapshotLifetime activeScope)
        {
            if (_pendingSingleSeatCaptures.Count == 0) return null;
            var ready = new List<PendingSingleSeatCapture>(_pendingSingleSeatCaptures.Count);
            bool abortedAny = false;
            for (int i = 0; i < _pendingSingleSeatCaptures.Count; i++)
            {
                var req = _pendingSingleSeatCaptures[i];
                if (req.Scope == activeScope && !activeScope.Closed)
                {
                    ready.Add(req);
                }
                else
                {
                    req.Completed = true;
                    req.Succeeded = false;
                    abortedAny = true;
                }
            }
            int drainedCount = _pendingSingleSeatCaptures.Count;
            _pendingSingleSeatCaptures.Clear();
            if (drainedCount > 0)
                Interlocked.Add(ref _pendingSingleSeatCount, -drainedCount);
            if (abortedAny) Monitor.PulseAll(RefreshGate);
            return ready;
        }

        private static bool TryWaitSingleSeatOnSyncThread(
            MatchSnapshotLifetime scope, int empireIndex, out PlayerObservation observation, out bool seatMissing)
        {
            observation = null;
            seatMissing = false;
            var req = new PendingSingleSeatCapture
            {
                Scope = scope,
                EmpireIndex = empireIndex
            };
            var wait = Stopwatch.StartNew();
            lock (RefreshGate)
            {
                if (ObserveLocked() != scope || scope.Closed)
                    throw new SnapshotUnavailableException();
                _pendingSingleSeatCaptures.Add(req);
                Interlocked.Increment(ref _pendingSingleSeatCount);
                while (!req.Completed && !scope.Closed && ObserveLocked() == scope)
                {
                    int budget = _capturesInProgress > 0 ? PublicationWaitMs : SyncCaptureWaitMs;
                    int remaining = budget - (int)wait.ElapsedMilliseconds;
                    if (remaining <= 0) break;
                    Monitor.Wait(RefreshGate, remaining);
                }
                if (!req.Completed && _pendingSingleSeatCaptures.Remove(req))
                    Interlocked.Decrement(ref _pendingSingleSeatCount);
                if (ObserveLocked() != scope || scope.Closed)
                    throw new SnapshotUnavailableException();
                if (req.Completed && req.Succeeded)
                {
                    observation = req.Result;
                    seatMissing = req.SeatMissing;
                    return true;
                }
            }
            return false;
        }

        private static void ProcessPendingSingleSeatOnSyncThread(
            MatchSnapshotLifetime scope, List<PendingSingleSeatCapture> pending, bool fullCaptureJustRan)
        {
            if (pending == null || pending.Count == 0) return;
            var resolvedBySeat = new Dictionary<int, (bool Ok, bool Missing, PlayerObservation Obs)>();
            bool prevSync = IsOnSandboxSyncThread;
            IsOnSandboxSyncThread = true;
            try
            {
                var gameSnap = AISnapshots.Game;
                var worldSnap = AISnapshots.World;
                for (int i = 0; i < pending.Count; i++)
                {
                    var req = pending[i];
                    if (resolvedBySeat.TryGetValue(req.EmpireIndex, out var cachedRes))
                    {
                        CompleteSingleSeatRequest(req, cachedRes.Ok, cachedRes.Missing, cachedRes.Obs);
                        continue;
                    }

                    if (fullCaptureJustRan && gameSnap != null)
                    {
                        PlayerObservation already = null;
                        long batchEpoch = System.Threading.Volatile.Read(ref _invalidationEpoch);
                        lock (RefreshGate)
                        {
                            if (ObserveLocked() == scope && _cachedFullViews != null &&
                                _cachedFullViews.TryGetValue(req.EmpireIndex, out var hit) &&
                                hit != null && hit.CaptureSequence > batchEpoch &&
                                hit.View?.Meta != null &&
                                hit.View.Meta.Turn == gameSnap.Turn &&
                                hit.View.Meta.SandboxFrame == gameSnap.SandboxFrame)
                            {
                                already = hit;
                            }
                        }
                        if (already != null)
                        {
                            resolvedBySeat[req.EmpireIndex] = (true, false, already);
                            CompleteSingleSeatRequest(req, true, false, already);
                            continue;
                        }
                    }

                    bool ok = TryExtractSingleSeatLockedBody(
                        scope, req.EmpireIndex, gameSnap, worldSnap, out var obs, out bool missing);
                    resolvedBySeat[req.EmpireIndex] = (ok, missing, obs);
                    CompleteSingleSeatRequest(req, ok, missing, obs);
                }
            }
            finally
            {
                IsOnSandboxSyncThread = prevSync;
                lock (RefreshGate)
                {
                    for (int i = 0; i < pending.Count; i++)
                    {
                        if (!pending[i].Completed)
                        {
                            pending[i].Completed = true;
                            pending[i].Succeeded = false;
                        }
                    }
                    Monitor.PulseAll(RefreshGate);
                }
            }
        }

        private static void CompleteSingleSeatRequest(
            PendingSingleSeatCapture req, bool ok, bool missing, PlayerObservation obs)
        {
            lock (RefreshGate)
            {
                req.Result = obs;
                req.SeatMissing = missing;
                req.Succeeded = ok;
                req.Completed = true;
                Monitor.PulseAll(RefreshGate);
            }
        }

        private static bool TryExtractSingleSeatLockedBody(
            MatchSnapshotLifetime scope,
            int empireIndex,
            Amplitude.Mercury.Interop.AI.GameSnapshot gameSnap,
            Amplitude.Mercury.Interop.AI.WorldSnapshot worldSnap,
            out PlayerObservation observation,
            out bool seatMissing)
        {
            observation = null;
            seatMissing = false;
            try
            {
                if (gameSnap?.MajorEmpires == null || gameSnap.MajorEmpires.Length == 0 ||
                    worldSnap == null || gameSnap.SandboxFrame < 0)
                    return false;
                string currentGameId = SandboxAccess.GameId;
                if (string.IsNullOrWhiteSpace(currentGameId) || !scope.Matches(currentGameId))
                    return false;

                bool seatExists = false;
                for (int i = 0; i < gameSnap.MajorEmpires.Length; i++)
                {
                    var candidate = gameSnap.MajorEmpires[i];
                    if (candidate != null && candidate.EmpireIndex == empireIndex)
                    {
                        seatExists = true;
                        break;
                    }
                }
                if (!seatExists)
                {
                    seatMissing = true;
                    return true;
                }

                LlmTurnBarrierController.OnTurnObserved(gameSnap.Turn);

                var capturedUtc = NextCapturedAtUtc();
                var previous = _extracting;
                _extracting = scope;
                PlayerObservation built;
                try
                {
                    built = PlayerObservation.Capture(() =>
                    {
                        var own = CompleteHumanStateExtractor.ExtractEmpireHumanView(empireIndex, true);
                        if (own?.Meta != null) own.Meta.LoadId = scope.LoadId;
                        MapPingFacts.Capture(own, scope);
                        return own;
                    });
                }
                finally
                {
                    _extracting = previous;
                }

                var view = built?.View;
                if (view?.Meta == null || view.Meta.EmpireIndex != empireIndex ||
                    view.Meta.GameId != scope.GameId || view.Meta.Turn != gameSnap.Turn ||
                    view.Meta.SandboxFrame != gameSnap.SandboxFrame ||
                    !ReferenceEquals(gameSnap, AISnapshots.Game) || !ReferenceEquals(worldSnap, AISnapshots.World))
                    return false;

                view.Meta.LoadId = scope.LoadId;
                view.Meta.CapturedAtUtc = capturedUtc;

                int turn = gameSnap.Turn;
                int frame = gameSnap.SandboxFrame;
                lock (RefreshGate)
                {
                    if (ObserveLocked() != scope || scope.Closed ||
                        !scope.Matches(SandboxAccess.GameId) ||
                        !ReferenceEquals(gameSnap, AISnapshots.Game) ||
                        !ReferenceEquals(worldSnap, AISnapshots.World))
                        return false;

                    bool isForwardOrCurrent = turn > _lastKnownTurn ||
                        (turn == _lastKnownTurn && frame >= _lastKnownFrame);
                    if (isForwardOrCurrent)
                    {
                        bool sameCachedFrame = _cachedFullViews != null &&
                            _cachedViewsTurn == turn && _cachedViewsFrame == frame;
                        if (!sameCachedFrame)
                        {
                            _cachedFullViews = new Dictionary<int, PlayerObservation>();
                            _cachedViewsTurn = turn;
                            _cachedViewsFrame = frame;
                            if (_cachedOverview == null || _cachedOverview.Turn != turn ||
                                _cachedOverview.SandboxFrame != frame)
                            {
                                _cachedOverviewStale = true;
                            }
                        }
                        _cachedFullViews[empireIndex] = built;
                        _cachedGodView = null;
                        _hasPublishedInScope = true;
                        _lastKnownTurn = turn;
                        _lastKnownFrame = frame;
                        _lastSnapshotUtc = capturedUtc;

                        if (!sameCachedFrame || _lastObserverFullViews == null)
                            _lastObserverFullViews = new Dictionary<int, PlayerObservation>();
                        _lastObserverFullViews[empireIndex] = built;

                        var prevPub = _battleWaitPublication;
                        _battleWaitPublication = prevPub != null
                            ? prevPub.WithSeat(scope, turn, frame, empireIndex, view)
                            : new BattleWaitPublication(scope, turn, frame,
                                new Dictionary<int, EmpireCompleteHumanView> { { empireIndex, view } });
                    }
                }

                observation = built;
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning("[SnapshotSync] Single-seat sync capture warning: " + ex.Message);
                return false;
            }
        }

        // Single-seat fresh capture with full-hex FoW extraction (never drops hexes before
        // BattlefieldVisibility.Project), frame-pinned cache merge, and immutable BattleWaitPublication update.
        private static PlayerObservation CaptureSingleSeat(MatchSnapshotLifetime scope, int empireIndex)
        {
            if (scope == null || empireIndex < 0 || _shutdown)
                return null;

            // Prefer executing on the Sandbox sync thread (RunPostSynchronizationPasses) so
            // mutating engine cost helpers run race-free without contending with Sandbox.ThreadStart.
            if (!IsOnSandboxSyncThread)
            {
                if (TryWaitSingleSeatOnSyncThread(scope, empireIndex, out var syncObs, out bool syncMissing))
                    return syncMissing ? null : syncObs;

                int? currentSandboxFrame = ReadLiveSandboxFrame();
                var preGame = AISnapshots.Game;
                if (preGame == null || !AreSnapshotsSyncedForLiveFrame(preGame.SandboxFrame, currentSandboxFrame, ReadLastAiSyncFrame()))
                {
                    if (!WaitForOneBattleSync(scope, currentSandboxFrame))
                        throw new SnapshotUnavailableException();
                }
            }

            var elapsed = Stopwatch.StartNew();
            int attempts = 0;
            while (attempts < FallbackMutexMaxAttempts && elapsed.ElapsedMilliseconds < PublicationWaitMs)
            {
                lock (RefreshGate)
                {
                    if (ObserveLocked() != scope || scope.Closed)
                        throw new SnapshotUnavailableException();
                }

                object mutex = SandboxAccess.GetAiApiMutex();
                if (mutex == null)
                    throw new SnapshotUnavailableException();

                bool taken = false;
                try
                {
                    Monitor.TryEnter(mutex, FallbackMutexTimeoutMs, ref taken);
                    if (!taken)
                    {
                        attempts++;
                        if (attempts < FallbackMutexMaxAttempts && elapsed.ElapsedMilliseconds < PublicationWaitMs)
                        {
                            lock (RefreshGate)
                            {
                                if (ObserveLocked() != scope || scope.Closed)
                                    throw new SnapshotUnavailableException();
                                Monitor.Wait(RefreshGate, 50);
                            }
                            continue;
                        }
                        throw new SnapshotUnavailableException();
                    }

                    if (!ReferenceEquals(mutex, SandboxAccess.GetAiApiMutex()))
                        throw new SnapshotUnavailableException();

                    lock (RefreshGate)
                    {
                        if (ObserveLocked() != scope || scope.Closed)
                            throw new SnapshotUnavailableException();
                    }

                    var gameSnap = AISnapshots.Game;
                    var worldSnap = AISnapshots.World;
                    if (gameSnap?.MajorEmpires == null || gameSnap.MajorEmpires.Length == 0 ||
                        worldSnap == null || gameSnap.SandboxFrame < 0)
                        throw new SnapshotUnavailableException();

                    string currentGameId = SandboxAccess.GameId;
                    if (string.IsNullOrWhiteSpace(currentGameId) || !scope.Matches(currentGameId))
                        throw new SnapshotUnavailableException();

                    bool seatExists = false;
                    for (int i = 0; i < gameSnap.MajorEmpires.Length; i++)
                    {
                        var candidate = gameSnap.MajorEmpires[i];
                        if (candidate != null && candidate.EmpireIndex == empireIndex)
                        {
                            seatExists = true;
                            break;
                        }
                    }
                    if (!seatExists)
                        return null;

                    LlmTurnBarrierController.OnTurnObserved(gameSnap.Turn);

                    var capturedUtc = NextCapturedAtUtc();
                    var previous = _extracting;
                    bool prevOffSync = _inOffSyncFallbackCapture;
                    _extracting = scope;
                    _inOffSyncFallbackCapture = !IsOnSandboxSyncThread;
                    PlayerObservation observation;
                    try
                    {
                        observation = PlayerObservation.Capture(() =>
                        {
                            var own = CompleteHumanStateExtractor.ExtractEmpireHumanView(empireIndex, true);
                            if (own?.Meta != null) own.Meta.LoadId = scope.LoadId;
                            MapPingFacts.Capture(own, scope);
                            return own;
                        });
                    }
                    finally
                    {
                        _inOffSyncFallbackCapture = prevOffSync;
                        _extracting = previous;
                    }

                    var view = observation?.View;
                    if (view?.Meta == null || view.Meta.EmpireIndex != empireIndex ||
                        view.Meta.GameId != scope.GameId || view.Meta.Turn != gameSnap.Turn ||
                        view.Meta.SandboxFrame != gameSnap.SandboxFrame ||
                        !ReferenceEquals(gameSnap, AISnapshots.Game) || !ReferenceEquals(worldSnap, AISnapshots.World))
                        throw new SnapshotUnavailableException();

                    view.Meta.LoadId = scope.LoadId;
                    view.Meta.CapturedAtUtc = capturedUtc;

                    int turn = gameSnap.Turn;
                    int frame = gameSnap.SandboxFrame;
                    lock (RefreshGate)
                    {
                        if (ObserveLocked() != scope || scope.Closed ||
                            !scope.Matches(SandboxAccess.GameId) ||
                            !ReferenceEquals(gameSnap, AISnapshots.Game) ||
                            !ReferenceEquals(worldSnap, AISnapshots.World))
                            throw new SnapshotUnavailableException();

                        bool isForwardOrCurrent = turn > _lastKnownTurn ||
                            (turn == _lastKnownTurn && frame >= _lastKnownFrame);
                        if (isForwardOrCurrent)
                        {
                            bool sameCachedFrame = _cachedFullViews != null &&
                                _cachedViewsTurn == turn && _cachedViewsFrame == frame;
                            if (!sameCachedFrame)
                            {
                                _cachedFullViews = new Dictionary<int, PlayerObservation>();
                                _cachedViewsTurn = turn;
                                _cachedViewsFrame = frame;
                                if (_cachedOverview == null || _cachedOverview.Turn != turn ||
                                    _cachedOverview.SandboxFrame != frame)
                                {
                                    _cachedOverviewStale = true;
                                }
                            }
                            _cachedFullViews[empireIndex] = observation;
                            _cachedGodView = null;
                            _hasPublishedInScope = true;
                            _lastKnownTurn = turn;
                            _lastKnownFrame = frame;
                            _lastSnapshotUtc = capturedUtc;

                            if (!sameCachedFrame || _lastObserverFullViews == null)
                                _lastObserverFullViews = new Dictionary<int, PlayerObservation>();
                            _lastObserverFullViews[empireIndex] = observation;

                            var prevPub = _battleWaitPublication;
                            _battleWaitPublication = prevPub != null
                                ? prevPub.WithSeat(scope, turn, frame, empireIndex, view)
                                : new BattleWaitPublication(scope, turn, frame,
                                    new Dictionary<int, EmpireCompleteHumanView> { { empireIndex, view } });
                        }
                    }

                    return observation;
                }
                catch (SnapshotUnavailableException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Plugin.Log?.LogWarning("[SnapshotSync] Single-seat capture warning: " + ex.Message);
                    throw new SnapshotUnavailableException();
                }
                finally
                {
                    if (taken) Monitor.Exit(mutex);
                    FlushDeferredSessionResetsIfUnlocked(false);
                }
            }

            throw new SnapshotUnavailableException();
        }

        // Lazy on-demand GodView builder: builds & caches _cachedGodView only when requested,
        // and never downgrades HexTilesIncluded from true to false.
        private static SpectatorGodViewDto BuildGodViewOnDemand(MatchSnapshotLifetime scope, bool includeHexes)
        {
            GameOverviewDto overview;
            Dictionary<int, EmpireCompleteHumanView> views;
            lock (RefreshGate)
            {
                if (ObserveLocked() != scope || scope.Closed || _cachedOverview == null || _cachedFullViews == null)
                    return null;
                if (_cachedGodView?.Overview != null && (!includeHexes || _cachedGodView.HexTilesIncluded))
                    return _cachedGodView;
                overview = _cachedOverview;
                views = new Dictionary<int, EmpireCompleteHumanView>(_cachedFullViews.Count);
                foreach (var kv in _cachedFullViews)
                {
                    if (kv.Value?.View != null)
                        views[kv.Key] = kv.Value.View;
                }
            }
            if (views.Count == 0) return null;

            var elapsed = Stopwatch.StartNew();
            int attempts = 0;
            while (attempts < FallbackMutexMaxAttempts && elapsed.ElapsedMilliseconds < PublicationWaitMs)
            {
                lock (RefreshGate)
                {
                    if (ObserveLocked() != scope || scope.Closed)
                        throw new SnapshotUnavailableException();
                    if (_cachedGodView?.Overview != null && ReferenceEquals(_cachedOverview, overview) &&
                        (!includeHexes || _cachedGodView.HexTilesIncluded))
                        return _cachedGodView;
                }

                object mutex = SandboxAccess.GetAiApiMutex();
                if (mutex == null)
                    throw new SnapshotUnavailableException();

                bool taken = false;
                try
                {
                    Monitor.TryEnter(mutex, FallbackMutexTimeoutMs, ref taken);
                    if (!taken)
                    {
                        attempts++;
                        if (attempts < FallbackMutexMaxAttempts && elapsed.ElapsedMilliseconds < PublicationWaitMs)
                        {
                            lock (RefreshGate)
                            {
                                if (ObserveLocked() != scope || scope.Closed)
                                    throw new SnapshotUnavailableException();
                                Monitor.Wait(RefreshGate, 50);
                            }
                            continue;
                        }
                        throw new SnapshotUnavailableException();
                    }

                    if (!ReferenceEquals(mutex, SandboxAccess.GetAiApiMutex()))
                        throw new SnapshotUnavailableException();

                    var gameSnap = AISnapshots.Game;
                    var worldSnap = AISnapshots.World;
                    if (gameSnap == null || worldSnap == null)
                        throw new SnapshotUnavailableException();

                    var previous = _extracting;
                    _extracting = scope;
                    SpectatorGodViewDto built;
                    try
                    {
                        built = CompleteHumanStateExtractor.BuildGodView(overview, views, includeHexes);
                        if (built != null)
                            built.HexTilesIncluded = built.AllGodHexTiles != null && built.AllGodHexTiles.Count > 0;
                    }
                    finally
                    {
                        _extracting = previous;
                    }

                    if (built?.Overview == null)
                        return null;

                    lock (RefreshGate)
                    {
                        if (ObserveLocked() != scope || scope.Closed)
                            throw new SnapshotUnavailableException();
                        if (ReferenceEquals(_cachedOverview, overview))
                        {
                            // Never downgrade an existing full-hex cached GodView to HexTilesIncluded == false.
                            if (_cachedGodView == null || !_cachedGodView.HexTilesIncluded || built.HexTilesIncluded)
                            {
                                _cachedGodView = built;
                                _lastObserverGodView = built;
                            }
                            return _cachedGodView;
                        }
                        if (_lastObserverGodView == null ||
                            (ReferenceEquals(_lastObserverOverview, overview) &&
                             (!_lastObserverGodView.HexTilesIncluded || built.HexTilesIncluded)))
                        {
                            _lastObserverGodView = built;
                        }
                    }
                    return built;
                }
                catch (SnapshotUnavailableException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Plugin.Log?.LogWarning("[SnapshotSync] Lazy BuildGodView warning: " + ex.Message);
                    throw new SnapshotUnavailableException();
                }
                finally
                {
                    if (taken) Monitor.Exit(mutex);
                    FlushDeferredSessionResetsIfUnlocked(false);
                }
            }

            throw new SnapshotUnavailableException();
        }

        private static SpectatorGodViewDto ProjectGodView(
            SpectatorGodViewDto current,
            bool includeHexes,
            SpectatorConfigDto spectator,
            RenderConfigDto render,
            SessionStatusDto session)
        {
            return new SpectatorGodViewDto
            {
                Overview = ResponseOverview(current.Overview, spectator, render, session),
                AllContinents = current.AllContinents,
                AllTerritories = current.AllTerritories,
                AllGodHexTiles = includeHexes ? current.AllGodHexTiles : new List<HexTileCompleteState>(),
                HexTilesIncluded = includeHexes && current.HexTilesIncluded,
                AllCuriosities = current.AllCuriosities,
                MajorEmpireViews = includeHexes
                    ? current.MajorEmpireViews
                    : current.MajorEmpireViews.Select(v => v.Map?.HexTilesIncluded == true ? CloneWithoutHexes(v) : v).ToList(),
                AllActiveBattles = current.AllActiveBattles,
                TurnBarrier = current.TurnBarrier,
                AllTelegrams = current.AllTelegrams,
                DiagnosticsWarnings = current.DiagnosticsWarnings
            };
        }

        // Observer-safe cache readers: NEVER acquire AiApiMutex and NEVER trigger captures.
        // Backed by _lastObserverOverview / _lastObserverGodView / _lastObserverFullViews which are
        // cleared ONLY in ClearLocked(), never by mid-turn InvalidateCache().
        internal static GameOverviewDto GetObserverOverview()
        {
            GameOverviewDto ov = null;
            MatchSnapshotLifetime scope;
            bool shouldResetCaches;
            lock (RefreshGate)
            {
                scope = ObserveLocked(out shouldResetCaches);
                if (scope != null) ov = _cachedOverview ?? _lastObserverOverview;
            }
            FlushDeferredSessionResetsIfUnlocked(shouldResetCaches);
            if (scope == null) return BuildNotInGameOverview();
            if (ov == null) throw new SnapshotUnavailableException();
            var spectator = SpectatorController.GetConfig();
            var render = RenderModeController.GetConfig();
            var session = SessionController.GetStatus();
            return ResponseOverview(ov, spectator, render, session);
        }

        internal static SpectatorGodViewDto GetObserverGodView(bool includeHexes)
        {
            SpectatorGodViewDto current = null;
            bool shouldResetCaches;
            lock (RefreshGate)
            {
                var scope = ObserveLocked(out shouldResetCaches);
                if (scope != null) current = _cachedGodView ?? _lastObserverGodView;
            }
            FlushDeferredSessionResetsIfUnlocked(shouldResetCaches);
            if (current?.Overview == null) return null;
            var spectator = SpectatorController.GetConfig();
            var render = RenderModeController.GetConfig();
            var session = SessionController.GetStatus();
            return ProjectGodView(current, includeHexes, spectator, render, session);
        }

        internal static EmpireCompleteHumanView GetObserverEmpireHumanView(int empireIndex, bool includeHexes)
        {
            if (empireIndex < 0) return null;
            MatchSnapshotLifetime scope;
            PlayerObservation observation = null;
            bool shouldResetCaches;
            lock (RefreshGate)
            {
                scope = ObserveLocked(out shouldResetCaches);
                if (scope != null)
                {
                    if (_cachedFullViews != null && _cachedFullViews.TryGetValue(empireIndex, out var activeObs))
                        observation = activeObs;
                    else if (_lastObserverFullViews != null && _lastObserverFullViews.TryGetValue(empireIndex, out var obsFallback))
                        observation = obsFallback;
                }
            }
            FlushDeferredSessionResetsIfUnlocked(shouldResetCaches);
            if (scope == null) return null;
            if (observation?.View == null) throw new SnapshotUnavailableException();
            if (includeHexes && observation.View.Map?.HexTilesIncluded != true)
                throw new SnapshotUnavailableException();
            var view = observation.View;
            return !includeHexes && view.Map?.HexTilesIncluded == true ? CloneWithoutHexes(view) : view;
        }
    }
}
