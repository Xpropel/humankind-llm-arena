using System;
using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    /// <summary>
    /// Tracks Order 153 initial posts, retries, unique <c>(battleGuid, orderUid)</c> count,
    /// max posts per orderUid, and once-per-uid warning latches for retry/stuck thresholds.
    /// </summary>
    public sealed class BattleAckOrder153Tracker
    {
        public const int RetryWarningThreshold = 2;

        private readonly Dictionary<BattleAckOrderKey, int> _postsByUid = new Dictionary<BattleAckOrderKey, int>();
        private readonly Dictionary<BattleAckOrderKey, int> _retriesByUid = new Dictionary<BattleAckOrderKey, int>();
        private readonly HashSet<BattleAckOrderKey> _warnedRetryKeys = new HashSet<BattleAckOrderKey>();
        private readonly HashSet<BattleAckOrderKey> _warnedStuckKeys = new HashSet<BattleAckOrderKey>();
        private long _initialCount;
        private long _retryCount;
        private long _uniqueOrderCount;
        private int _maxPostsPerUid;

        public long InitialCount => _initialCount;
        public long RetryCount => _retryCount;
        public long UniqueOrderCount => _uniqueOrderCount;
        public int MaxPostsPerUid => _maxPostsPerUid;

        public void ResetPerLoadScope()
        {
            _postsByUid.Clear();
            _retriesByUid.Clear();
            _warnedRetryKeys.Clear();
            _warnedStuckKeys.Clear();
        }

        public void RecordPost(
            ulong battleGuid,
            ulong orderUid,
            bool isRetry,
            out int postsForUid,
            out int retriesForUid,
            out bool shouldWarnRetry)
        {
            if (isRetry) _retryCount++;
            else _initialCount++;

            postsForUid = 0;
            retriesForUid = 0;
            shouldWarnRetry = false;
            if (battleGuid == 0UL || orderUid == 0UL)
                return;

            var key = new BattleAckOrderKey(battleGuid, orderUid);
            if (_postsByUid.TryGetValue(key, out int prevPosts))
            {
                postsForUid = prevPosts + 1;
            }
            else
            {
                postsForUid = 1;
                _uniqueOrderCount++;
            }
            _postsByUid[key] = postsForUid;
            if (postsForUid > _maxPostsPerUid)
                _maxPostsPerUid = postsForUid;

            if (isRetry)
            {
                retriesForUid = _retriesByUid.TryGetValue(key, out int prevRetries) ? prevRetries + 1 : 1;
                _retriesByUid[key] = retriesForUid;
                if (retriesForUid >= RetryWarningThreshold && _warnedRetryKeys.Add(key))
                    shouldWarnRetry = true;
            }
            else if (_retriesByUid.TryGetValue(key, out int existingRetries))
            {
                retriesForUid = existingRetries;
            }
        }

        public bool ShouldWarnStuck(ulong battleGuid, ulong orderUid)
        {
            if (battleGuid == 0UL || orderUid == 0UL)
                return false;
            return _warnedStuckKeys.Add(new BattleAckOrderKey(battleGuid, orderUid));
        }

        public void ApplyTo(BattleAckShimStatsDto dto)
        {
            if (dto == null)
                return;
            dto.Order153InitialCount = _initialCount;
            dto.Order153RetryCount = _retryCount;
            dto.Order153UniqueOrderCount = _uniqueOrderCount;
            dto.MaxOrder153PostsPerUid = _maxPostsPerUid;
        }
    }
}
