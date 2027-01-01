using System;
using System.Collections.Generic;
using System.Threading;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class SnapshotSyncHook
    {
        // Shared by active player and observer reads under RefreshGate. Inspect only
        // snapshot references and dimensions. Historical observer reads keep their timestamps.
        private static SnapshotTileCoverage.Fingerprint _cachedGrid;
        private static bool CurrentGridLocked(Amplitude.Mercury.Interop.AI.GameSnapshot game)
        {
            var world = AISnapshots.World;
            return _cachedGrid.Matches(game, world, CompleteHumanStateExtractor.TileCoverage(game, world)) &&
                ReferenceEquals(game, AISnapshots.Game) && ReferenceEquals(world, AISnapshots.World);
        }

        // The publication owns the original all-seat dictionary. Neither a single-seat
        // replacement nor clearing the player HTTP cache changes this dictionary.
        private sealed class ObserverSource
        {
            internal readonly GameOverviewDto Header;
            internal readonly Dictionary<int, EmpireCompleteHumanView> Seats;
            internal readonly ObserverClock Clock;

            internal ObserverSource(GameOverviewDto header, Dictionary<int, EmpireCompleteHumanView> seats,
                ObserverClock clock)
            {
                Header = header;
                Seats = seats;
                Clock = clock;
            }
        }

        private sealed class ObserverDemand
        {
            internal MatchSnapshotLifetime Scope;
            internal bool Hexes;
            internal long Generation;
        }

        private static readonly List<ObserverDemand> ObserverRequests = new List<ObserverDemand>();
        private static ObserverSource _observerSource;
        private static SpectatorGodViewDto _lastFullObserverGodView;
        private static long _observerResyncs;

        private static ObserverClock ReadObserverClock(bool capturing = false)
        {
            try
            {
                // Count explicit AI resynchronizations too. Never wake a battle waiter
                // or advance the public player capture sequence for this purpose.
                var pass = Volatile.Read(ref _syncPassCount) + Volatile.Read(ref _observerResyncs);
                var game = AISnapshots.Game;
                var live = ReadLiveSandboxFrame();
                // During a sync callback its final synchronization stamp can still be pending.
                // Require convergence again before using the source and when publishing it.
                if (game == null || !AreSnapshotsSyncedForLiveFrame(game.SandboxFrame, live,
                    capturing ? (int?)null : ReadLastAiSyncFrame())) return default;
                return new ObserverClock(game, AISnapshots.World, AISnapshots.Battle, game.Turn, game.SandboxFrame,
                    pass, Volatile.Read(ref _invalidationEpoch), live);
            }
            catch (Exception) { return default; }
        }

        // Caller holds RefreshGate. Never acquire the engine mutex here.
        private static bool CurrentObserverLocked(MatchSnapshotLifetime scope, ObserverSource source)
        {
            return source != null && scope != null && !scope.Closed && ReferenceEquals(scope, _active) &&
                ReferenceEquals(source, _observerSource) && ReferenceEquals(source.Header, _cachedOverview) &&
                !_cachedOverviewStale && source.Header.GameId == scope.GameId && source.Header.LoadId == scope.LoadId &&
                CurrentGridLocked(AISnapshots.Game) &&
                source.Clock.SameSample(ReadObserverClock()) && _cachedOverviewSeq > Volatile.Read(ref _invalidationEpoch);
        }

        private static bool HasGodViewLocked(bool includeHexes) =>
            _cachedGodView != null && ReferenceEquals(_cachedGodView.Overview, _cachedOverview) &&
            (!includeHexes || _cachedGodView.HexTilesIncluded);

        private static void RefreshObserver(MatchSnapshotLifetime scope, bool includeHexes)
        {
            var request = new ObserverDemand { Scope = scope, Hexes = includeHexes };
            try { EnsureFreshCapture(scope, request); }
            finally { lock (RefreshGate) ObserverRequests.Remove(request); }
        }

        // Bind requests to the generation chosen before capture starts. A later request
        // has to wait for its own capture even if a full projection is already in flight.
        private static bool? RequestedGodViewLocked(MatchSnapshotLifetime scope, long generation)
        {
            bool? hexes = null;
            foreach (var request in ObserverRequests)
            {
                if (request.Scope != scope || request.Generation <= scope.Completed ||
                    request.Generation > generation) continue;
                if (request.Hexes) return true;
                hexes = false;
            }
            return hexes;
        }

        // Only an active observer cache miss can schedule this. If we already own the API
        // mutex, sample with the requested full capture rather than racing the next AI pass.
        // Otherwise the ordinary bounded, lazy builder remains responsible for taking it.
        private static ObserverSource PrepareObserver(ObserverSource source, bool includeHexes,
            out SpectatorGodViewDto prepared)
        {
            prepared = null;
            try
            {
                var mutex = SandboxAccess.GetAiApiMutex();
                if (mutex == null || !Monitor.IsEntered(mutex) || !source.Clock.SameSample(ReadObserverClock()))
                    return source;
                var built = BuildObserverProjection(source.Header, source.Seats, includeHexes);
                // A failed attempt must not trigger a second extraction for the same request.
                if (!ReferenceEquals(built?.Overview, source.Header) ||
                    !ReferenceEquals(mutex, SandboxAccess.GetAiApiMutex()) ||
                    (includeHexes && !built.HexTilesIncluded)) return null;
                prepared = built;
                return source;
            }
            catch (Exception ex)
            {
                // Observer-only work must never prevent player publication.
                Plugin.Log?.LogWarning("[SnapshotSync] Observer projection unavailable: " + ex.GetType().Name);
                return null;
            }
        }

        private static void PublishObserverSourceLocked(MatchSnapshotLifetime scope, ObserverSource source,
            SpectatorGodViewDto prepared)
        {
            _cachedGodView = null;
            _observerSource = source;
            if (source != null && prepared != null && source.Clock.Covers(source.Header, source.Seats) &&
                CurrentObserverLocked(scope, source))
                PublishGodViewLocked(source, prepared);
        }

        private static void DropObserverSourceLocked()
        {
            _observerSource = null;
            _cachedGodView = null;
        }

        private static SpectatorGodViewDto ObserverCacheLocked(bool includeHexes) =>
            ObserverClock.Cached(includeHexes, _cachedGodView ?? _lastObserverGodView, _lastFullObserverGodView);
    }
}
