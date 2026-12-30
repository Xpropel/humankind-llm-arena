using System;
using System.Threading;
using Amplitude.Mercury.Interop;
using Math = System.Math;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Shared off-main-thread retry helpers for transient <c>AiApiMutex</c> and main-thread dispatch
    /// contention during read-only preview queries. Never sleeps on the Unity main thread.
    /// </summary>
    internal static class PreviewLockRetry
    {
        internal const int DefaultMaxAttempts = 12;
        internal const int DefaultRetryDelayMs = 40;
        internal const int TotalBudgetMs = DefaultMaxAttempts * DefaultRetryDelayMs;

        internal delegate bool PlayerRequestReader(out string status, out bool dispatchBusy);

        internal static bool TryMainThreadLocked(
            Func<bool> body,
            out bool mutexBusy,
            out bool dispatchBusy,
            string loadId = null,
            int timeoutMs = MainThreadWork.DefaultTimeoutMs,
            int maxAttempts = DefaultMaxAttempts,
            int retryDelayMs = DefaultRetryDelayMs,
            bool waitForTargetMutex = false)
        {
            mutexBusy = false;
            dispatchBusy = false;
            if (body == null || waitForTargetMutex && string.IsNullOrEmpty(loadId)) return false;

            int budgetMs = Math.Max(50, timeoutMs);
            int attempts = MainThreadWork.IsInsideDispatchedWork ? 1 : Math.Max(1, maxAttempts);
            int delayMs = Math.Max(1, retryDelayMs);
            Stopwatch sw = Stopwatch.StartNew();

            // A four-seat capture can keep the mutex contended across the normal
            // retry count. Only target resolution may use the remaining wall
            // budget, and only if the read never started. Never repeat an
            // executed query, a rejection or a late dispatch on this path.
            for (int attempt = 0; attempt < attempts || waitForTargetMutex && mutexBusy; attempt++)
            {
                if (attempt > 0)
                {
                    if (sw.ElapsedMilliseconds + (waitForTargetMutex ? delayMs : 0) >= budgetMs) break;
                    Thread.Sleep(delayMs);
                    if (!string.IsNullOrEmpty(loadId) && !SnapshotSyncHook.MatchesLoad(loadId))
                    {
                        mutexBusy = false;
                        dispatchBusy = false;
                        return false;
                    }
                }

                int remainingMs = budgetMs - (int)sw.ElapsedMilliseconds;
                if (remainingMs <= 0)
                {
                    if (!mutexBusy) dispatchBusy = true;
                    break;
                }

                bool innerOk = false;
                bool innerBusy = false;
                bool ran = MainThreadWork.TryRun(
                    () => innerOk = CityRead.Locked(body, out innerBusy),
                    remainingMs,
                    out _,
                    loadId);

                if (ran && innerOk)
                {
                    mutexBusy = false;
                    dispatchBusy = false;
                    return true;
                }

                if (!ran && !string.IsNullOrEmpty(loadId) && !SnapshotSyncHook.MatchesLoad(loadId))
                {
                    mutexBusy = false;
                    dispatchBusy = false;
                    return false;
                }

                mutexBusy = ran && innerBusy;
                dispatchBusy = !ran;
                if (!mutexBusy && (!dispatchBusy || waitForTargetMutex)) return false;
                if (MainThreadWork.IsInsideDispatchedWork || sw.ElapsedMilliseconds >= budgetMs) break;
            }
            return false;
        }

        internal static bool TryWorkerLocked(
            Func<bool> body,
            out bool mutexBusy,
            string loadId = null,
            int maxAttempts = DefaultMaxAttempts,
            int retryDelayMs = DefaultRetryDelayMs,
            int maxElapsedMs = MainThreadWork.DefaultTimeoutMs)
        {
            mutexBusy = false;
            if (body == null) return false;

            int budgetMs = Math.Max(50, maxElapsedMs);
            int attempts = MainThreadWork.IsInsideDispatchedWork ? 1 : Math.Max(1, maxAttempts);
            int delayMs = Math.Max(1, retryDelayMs);
            Stopwatch sw = Stopwatch.StartNew();

            for (int attempt = 0; attempt < attempts; attempt++)
            {
                if (attempt > 0)
                {
                    if (sw.ElapsedMilliseconds >= budgetMs) break;
                    Thread.Sleep(delayMs);
                    if (!string.IsNullOrEmpty(loadId) && !SnapshotSyncHook.MatchesLoad(loadId))
                    {
                        mutexBusy = false;
                        return false;
                    }
                }

                if (CityRead.Locked(body, out mutexBusy)) return true;
                if (!mutexBusy || MainThreadWork.IsInsideDispatchedWork || sw.ElapsedMilliseconds >= budgetMs)
                    return false;
            }
            return false;
        }

        internal static bool TryRunWithLockRetry(
            Func<bool> body,
            out bool mutexBusy,
            out bool dispatchBusy,
            bool onMainThread = true,
            string loadId = null,
            int timeoutMs = MainThreadWork.DefaultTimeoutMs,
            int maxAttempts = DefaultMaxAttempts,
            int retryDelayMs = DefaultRetryDelayMs)
        {
            if (onMainThread)
                return TryMainThreadLocked(body, out mutexBusy, out dispatchBusy, loadId, timeoutMs, maxAttempts, retryDelayMs);
            dispatchBusy = false;
            return TryWorkerLocked(body, out mutexBusy, loadId, maxAttempts, retryDelayMs, timeoutMs);
        }

        internal static bool TryReadPlayerRequestWithRetry(
            string loadId,
            PlayerRequestReader reader,
            out string status,
            out bool dispatchBusy,
            int timeoutMs = MainThreadWork.DefaultTimeoutMs,
            int maxAttempts = DefaultMaxAttempts,
            int retryDelayMs = DefaultRetryDelayMs,
            bool waitForDispatchMutex = false)
        {
            status = "Unavailable";
            dispatchBusy = false;
            if (reader == null || string.IsNullOrEmpty(loadId)) return false;

            int budgetMs = Math.Max(50, timeoutMs);
            int attempts = MainThreadWork.IsInsideDispatchedWork ? 1 : Math.Max(1, maxAttempts);
            int delayMs = Math.Max(1, retryDelayMs);
            Stopwatch sw = Stopwatch.StartNew();

            for (int attempt = 0; attempt < attempts || waitForDispatchMutex && dispatchBusy; attempt++)
            {
                if (attempt > 0)
                {
                    if (sw.ElapsedMilliseconds + (waitForDispatchMutex ? delayMs : 0) >= budgetMs)
                    {
                        status = "Timeout";
                        if (waitForDispatchMutex) dispatchBusy = true;
                        return false;
                    }
                    Thread.Sleep(delayMs);
                    if (!SnapshotSyncHook.MatchesLoad(loadId))
                    {
                        status = "Stale";
                        dispatchBusy = false;
                        return false;
                    }
                }

                if (reader(out status, out dispatchBusy)) return true;
                if (status != "DispatchUnavailable" || !dispatchBusy ||
                    MainThreadWork.IsInsideDispatchedWork || sw.ElapsedMilliseconds >= budgetMs)
                    return false;
            }
            return false;
        }

        internal static bool TryReadPlayerRequestWithRetry<T>(
            T request,
            int turn,
            string loadId,
            Func<bool> stillCurrent,
            out string status,
            out bool dispatchBusy,
            int timeoutMs = MainThreadWork.DefaultTimeoutMs,
            int maxAttempts = DefaultMaxAttempts,
            int retryDelayMs = DefaultRetryDelayMs,
            bool waitForDispatchMutex = false) where T : Request
        {
            status = "Unavailable";
            dispatchBusy = false;
            if (request == null || turn < 0 || string.IsNullOrEmpty(loadId)) return false;

            int budgetMs = Math.Max(50, timeoutMs);
            Stopwatch sw = Stopwatch.StartNew();
            return TryReadPlayerRequestWithRetry(
                loadId,
                (out string s, out bool b) => PlayerRequest.Read(
                    request, turn, loadId, stillCurrent, out s, out b,
                    Math.Max(50, budgetMs - (int)sw.ElapsedMilliseconds)),
                out status,
                out dispatchBusy,
                budgetMs,
                maxAttempts,
                retryDelayMs,
                waitForDispatchMutex);
        }

        internal static bool TryReadPlayerRequestWithRetry<T>(
            T request,
            int turn,
            string loadId,
            Func<bool> stillCurrent,
            out string status,
            int timeoutMs = MainThreadWork.DefaultTimeoutMs,
            int maxAttempts = DefaultMaxAttempts,
            int retryDelayMs = DefaultRetryDelayMs) where T : Request =>
            TryReadPlayerRequestWithRetry(
                request, turn, loadId, stillCurrent, out status, out _, timeoutMs, maxAttempts, retryDelayMs);
    }
}
