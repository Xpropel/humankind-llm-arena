using System;
using System.Threading;
using System.Threading.Tasks;
using Amplitude.Mercury.Sandbox;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Unity-main-thread dispatch plumbing for HTTP/worker-thread callers.
    /// <list type="bullet">
    /// <item><see cref="TryRun(Action, int, out string)"/> executes read-only live-L1 / engine work on the
    /// Unity main thread and fails closed when no main-thread host is mounted, on timeout, on scope mismatch,
    /// or on exception, so no worker thread ever touches simulation objects directly.</item>
    /// <item>Atomic 3-state cancellation (<c>StatePending=0, StateRunning=1, StateCancelled=2</c>) backed by
    /// <see cref="TaskCompletionSource{TResult}"/> ensures timed-out delegates become 10ns no-ops and never
    /// mutate caller locals or run after a load/turn change.</item>
    /// <item>Reentrant inline dispatch executes nested main-thread calls inline while already inside a
    /// dispatched main-thread work item.</item>
    /// <item><see cref="RequestTicketPump"/> coalesces <c>SandboxManager.RaiseTicketsFromCallingThread</c>
    /// nudges so at most one pump delegate is pending at any time.</item>
    /// </list>
    /// </summary>
    internal static class MainThreadWork
    {
        internal const int DefaultTimeoutMs = 5000;
        private const int MinTimeoutMs = 50;

        private const int StatePending = 0;
        private const int StateRunning = 1;
        private const int StateCancelled = 2;

        [ThreadStatic] private static bool _insideDispatchedWork;
        private static int _mainThreadId = -1;
        private static int _ticketPumpPending;

        internal static bool IsInsideDispatchedWork => _insideDispatchedWork;

        internal static bool IsOnMainThread
        {
            get
            {
                int mainId = Volatile.Read(ref _mainThreadId);
                return mainId >= 0 && Thread.CurrentThread.ManagedThreadId == mainId;
            }
        }

        internal static void RegisterMainThread()
        {
            Volatile.Write(ref _mainThreadId, Thread.CurrentThread.ManagedThreadId);
        }

        /// <summary>
        /// Runs <paramref name="work"/> on the Unity main thread (or inline when already on it) and waits up
        /// to <paramref name="timeoutMs"/>. Returns false (error set) when dispatch is impossible/timed out;
        /// callers must then skip the optional diagnostics instead of reading live L1 state themselves.
        /// </summary>
        internal static bool TryRun(Action work, int timeoutMs, out string error)
        {
            return TryRun(work, timeoutMs, out error, null, null);
        }

        /// <summary>
        /// Runs <paramref name="work"/> on the Unity main thread with optional match-load and turn pinning.
        /// Uses an atomic 3-state gate so timed-out or out-of-scope delegates become immediate no-ops and
        /// never execute after the waiter has moved on.
        /// </summary>
        internal static bool TryRun(Action work, int timeoutMs, out string error, string expectedLoadId, int? expectedTurn = null)
        {
            error = string.Empty;
            if (work == null)
                return true;

            if (!ScopeMatches(expectedLoadId, expectedTurn))
            {
                error = "Main-thread dispatch cancelled: match scope changed.";
                return false;
            }

            if (_insideDispatchedWork || IsOnMainThread)
            {
                bool prevInside = _insideDispatchedWork;
                _insideDispatchedWork = true;
                try
                {
                    work();
                    return true;
                }
                catch (Exception ex)
                {
                    error = ex.GetType().Name + ": " + ex.Message;
                    return false;
                }
                finally
                {
                    _insideDispatchedWork = prevInside;
                }
            }

            if (!Plugin.HasMainThreadHost)
            {
                error = "Main-thread dispatch host is unavailable.";
                return false;
            }

            int boundedTimeout = Math.Max(MinTimeoutMs, timeoutMs);
            int state = StatePending;
            var completion = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);

            try
            {
                Plugin.EnqueueMainThread(() =>
                {
                    if (Interlocked.CompareExchange(ref state, StateRunning, StatePending) != StatePending)
                        return;

                    _insideDispatchedWork = true;
                    try
                    {
                        if (!ScopeMatches(expectedLoadId, expectedTurn))
                        {
                            completion.TrySetResult(new OperationCanceledException("Match scope changed before main-thread execution."));
                            return;
                        }
                        work();
                        completion.TrySetResult(null);
                    }
                    catch (Exception ex)
                    {
                        completion.TrySetResult(ex);
                    }
                    finally
                    {
                        _insideDispatchedWork = false;
                    }
                });
            }
            catch (Exception ex)
            {
                Interlocked.Exchange(ref state, StateCancelled);
                error = "Main-thread dispatch failed: " + ex.GetType().Name + ": " + ex.Message;
                return false;
            }

            if (!completion.Task.Wait(boundedTimeout))
            {
                if (Interlocked.CompareExchange(ref state, StateCancelled, StatePending) != StatePending)
                {
                    // Main thread already claimed StateRunning; drain completion so work()
                    // never races caller locals/DTOs after timeout.
                    completion.Task.Wait();
                }
                error = "Main-thread dispatch timed out after " + boundedTimeout + " ms.";
                return false;
            }

            Exception captured = completion.Task.Result;
            if (captured != null)
            {
                error = captured.GetType().Name + ": " + captured.Message;
                return false;
            }
            return true;
        }

        private static bool ScopeMatches(string expectedLoadId, int? expectedTurn)
        {
            if (!string.IsNullOrEmpty(expectedLoadId) && !SnapshotSyncHook.MatchesLoad(expectedLoadId))
                return false;
            if (expectedTurn.HasValue)
            {
                var g = AISnapshots.Game;
                if (g == null || g.Turn != expectedTurn.Value)
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Coalesced sandbox ticket pump: enqueues at most one
        /// <c>RaiseTicketsFromCallingThread</c> delegate while a pump is already pending.
        /// </summary>
        internal static void RequestTicketPump()
        {
            if (Interlocked.CompareExchange(ref _ticketPumpPending, 1, 0) != 0)
                return;
            try
            {
                Plugin.EnqueueMainThread(() =>
                {
                    Interlocked.Exchange(ref _ticketPumpPending, 0);
                    try { SandboxManager.RaiseTicketsFromCallingThread(false); } catch { CaptureDiagnostics.Unavailable(); }
                });
            }
            catch
            {
                // Never leave the coalescing latch stuck: a future pump must still be requestable.
                Interlocked.Exchange(ref _ticketPumpPending, 0);
            }
        }

        private static void RunInline(Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning("[MainThreadDispatch] Inline main-thread action failed: " + ex.Message);
            }
        }

        /// <summary>
        /// Executes a nested main-thread dispatch inline while a dispatched work item is already running on the
        /// Unity main thread (called from <c>SpectatorHudOverlay.Enqueue</c>). Keeps the frame queue from
        /// deadlocking behind work that is itself already executing inside that queue.
        /// </summary>
        internal static void RunReentrantInline(Action action)
        {
            if (action != null)
                RunInline(action);
        }
    }
}
