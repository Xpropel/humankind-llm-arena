#nullable disable
using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    /// <summary>
    /// One live sandbox instance. A reload can reuse a save's GameId, turn and frame.
    /// The caller serializes changes under its refresh gate. This object never goes on the wire.
    /// </summary>
    public sealed class MatchSnapshotLifetime
    {
        public string GameId { get; }
        public string CacheKey { get; }
        // The host pins this public load identifier. The private cache key stays in-process.
        public string LoadId { get; } = Guid.NewGuid().ToString("N");
        private volatile bool _closed;
        public bool Closed => _closed;
        public long Requested { get; private set; }
        public long Completed { get; private set; }
        private long _lastPublished;
        private long _started;

        public MatchSnapshotLifetime(string gameId)
        {
            if (string.IsNullOrWhiteSpace(gameId)) throw new ArgumentException(nameof(gameId));
            GameId = gameId;
            CacheKey = Guid.NewGuid().ToString("N");
        }

        public bool Matches(string gameId) => !Closed && GameId == gameId;
        public void Close() => _closed = true;
        public long Request() => ++Requested;
        public long BeginCapture() => ++_started;

        public bool TryComplete(long serial, long generation, string currentId, int turn, int frame,
            GameOverviewDto overview, Dictionary<int, EmpireCompleteHumanView> views)
        {
            if (!Matches(currentId) || serial <= _lastPublished || serial > _started ||
                generation < Completed || generation > Requested ||
                overview == null || !overview.IsInGame || overview.GameId != GameId ||
                overview.Turn != turn || overview.SandboxFrame != frame || views == null || views.Count == 0)
                return false;
            foreach (var pair in views)
            {
                var meta = pair.Value?.Meta;
                if (pair.Key < 0 || meta == null || meta.EmpireIndex != pair.Key ||
                    meta.GameId != GameId || meta.Turn != turn || meta.SandboxFrame != frame)
                    return false;
            }
            overview.LoadId = LoadId;
            foreach (var v in views.Values)
            {
                v.Meta.LoadId = LoadId;
                // One publication, one capture start. Two reads can have the same turn and
                // engine frame while the underlying UI changes between generations.
                v.Meta.CapturedAtUtc = overview.CapturedAtUtc;
            }
            _lastPublished = serial;
            Completed = generation;
            return true;
        }
    }
}
