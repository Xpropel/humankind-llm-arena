#nullable disable
using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    /// <summary>
    /// Thread-safe first-seen-turn ledger for turn notifications, keyed by
    /// (gameId, empireIndex, notificationId).
    /// <para>
    /// Engine notification payloads carry no reliable producing-turn field, so the turn in which a
    /// viewer first observed a notification id is recorded once here and kept stable for the rest of
    /// the match. Prompts can then distinguish genuinely new events from history instead of stamping
    /// every stale notification with the current turn.
    /// </para>
    /// <para>
    /// A GameId change (new match) clears the ledger automatically so notifications from a previous
    /// match can never leak into the next one; <see cref="ResetGame"/> does the same explicitly.
    /// </para>
    /// </summary>
    public sealed class ViewerNotificationTimeline
    {
        private readonly object _gate = new object();
        private readonly Dictionary<NotificationKey, int> _firstSeenTurnByNotification = new Dictionary<NotificationKey, int>();
        private string _gameId = string.Empty;

        /// <summary>
        /// First turn this notification was observed for this empire. Records <paramref name="currentTurn"/>
        /// on first sight and returns the recorded turn on every later call.
        /// </summary>
        public int GetFirstSeenTurn(string gameId, int empireIndex, int notificationId, int currentTurn)
        {
            lock (_gate)
            {
                EnsureGameLocked(gameId);
                NotificationKey key = new NotificationKey(empireIndex, notificationId);
                int firstSeenTurn;
                if (_firstSeenTurnByNotification.TryGetValue(key, out firstSeenTurn)) return firstSeenTurn;
                _firstSeenTurnByNotification[key] = currentTurn;
                return currentTurn;
            }
        }

        /// <summary>
        /// True when the notification was first observed within the last <paramref name="graceTurns"/>
        /// turns (the current turn included). With the default <c>graceTurns = 1</c> this is exactly
        /// "first seen on the current turn", i.e. equivalent to <c>FirstSeenTurn == currentTurn</c>.
        /// Untracked notifications are recorded as first seen on <paramref name="currentTurn"/>.
        /// </summary>
        public bool IsNewSince(string gameId, int empireIndex, int notificationId, int currentTurn, int graceTurns = 1)
        {
            int grace = graceTurns < 1 ? 1 : graceTurns;
            int firstSeenTurn;
            lock (_gate)
            {
                EnsureGameLocked(gameId);
                NotificationKey key = new NotificationKey(empireIndex, notificationId);
                if (!_firstSeenTurnByNotification.TryGetValue(key, out firstSeenTurn))
                {
                    _firstSeenTurnByNotification[key] = currentTurn;
                    firstSeenTurn = currentTurn;
                }
            }
            int age = currentTurn - firstSeenTurn;
            return age >= 0 && age < grace;
        }

        /// <summary>
        /// Clears every tracked notification and binds the timeline to <paramref name="gameId"/>.
        /// Called when a match starts/ends; also happens implicitly whenever a different GameId is seen.
        /// </summary>
        public void ResetGame(string gameId)
        {
            lock (_gate)
            {
                _gameId = gameId ?? string.Empty;
                _firstSeenTurnByNotification.Clear();
            }
        }

        private void EnsureGameLocked(string gameId)
        {
            string normalized = gameId ?? string.Empty;
            if (string.Equals(_gameId, normalized, StringComparison.Ordinal)) return;
            _gameId = normalized;
            _firstSeenTurnByNotification.Clear();
        }

        private readonly struct NotificationKey : IEquatable<NotificationKey>
        {
            private readonly int _empireIndex;
            private readonly int _notificationId;

            public NotificationKey(int empireIndex, int notificationId)
            {
                _empireIndex = empireIndex;
                _notificationId = notificationId;
            }

            public bool Equals(NotificationKey other)
            {
                return _empireIndex == other._empireIndex && _notificationId == other._notificationId;
            }

            public override bool Equals(object obj)
            {
                return obj is NotificationKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    return (_empireIndex * 397) ^ _notificationId;
                }
            }
        }
    }
}
