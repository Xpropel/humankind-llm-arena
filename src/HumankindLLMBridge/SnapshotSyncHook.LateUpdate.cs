using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Amplitude.Mercury.Sandbox;
using HarmonyLib;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace HumankindLLMBridge
{
    internal static partial class SnapshotSyncHook
    {
        private const int MaxSyncWorkItemsPerTick = 64;
        private const int MaxSyncWorkDrainBudgetMs = 50;

        private sealed class SandboxSyncWorkItem
        {
            internal const int StatePending = 0;
            internal const int StateRunning = 1;
            internal const int StateDone = 2;
            internal const int StateCancelled = 3;

            internal Func<object> Work;
            internal object Result;
            internal Exception Error;
            internal bool CallerHoldsApiMutex;
            internal long Epoch;
            internal int State;
            internal TaskCompletionSource<bool> Done;
        }

        private static readonly object SyncWorkGate = new object();
        private static readonly Queue<SandboxSyncWorkItem> _pendingSyncWork = new Queue<SandboxSyncWorkItem>();
        private static long _syncWorkEpoch;
        private static int _pendingSyncWorkCount;
        private static int _pendingFullCaptureCount;
        private static int _pendingSingleSeatCount;
        [ThreadStatic]
        private static bool _inOffSyncFallbackCapture;
        internal static bool IsOffSyncFallbackCaptureActive => _inOffSyncFallbackCapture;

        private static readonly Type AiControllerTypeLate =
            AccessTools.TypeByName("Amplitude.Mercury.AI.AIController");
        private static readonly FieldInfo FiAiControllerStateLate = AiControllerTypeLate == null
            ? null
            : AccessTools.Field(AiControllerTypeLate, "state");
        private static readonly FieldInfo FiAiSyncControllerLate = AiControllerTypeLate == null
            ? null
            : AccessTools.Field(AiControllerTypeLate, "aiSynchronizationController");
        private static readonly Type SimControllerTypeLate =
            typeof(Amplitude.Framework.Simulation.SimulationController);
        private static readonly PropertyInfo PiSimControllerInitializedLate = SimControllerTypeLate == null
            ? null
            : AccessTools.Property(SimControllerTypeLate, "initialized");
        private static readonly Type SandboxTypeLate =
            AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly FieldInfo FiSandboxWorldLate = SandboxTypeLate == null
            ? null
            : AccessTools.Field(SandboxTypeLate, "World");
        private static readonly FieldInfo FiSandboxEvaluatorLate = SandboxTypeLate == null
            ? null
            : AccessTools.Field(SandboxTypeLate, "SimulationEvaluator");
        private static readonly Type AiSyncControllerTypeLate =
            AccessTools.TypeByName("Amplitude.Mercury.AI.AISynchronizationController");
        private static readonly FieldInfo FiLastAiSyncFrame = AiSyncControllerTypeLate == null
            ? null
            : AccessTools.Field(AiSyncControllerTypeLate, "SandboxFrameOfLastSynchronization");
        private static readonly MethodInfo MiAiSyncSynchronizeLate = AiSyncControllerTypeLate == null
            ? null
            : AccessTools.Method(AiSyncControllerTypeLate, "Synchronize", new[] { typeof(long) });

        private static long _lastSyncErrorTicks;
        private static long _lastOffSyncSkipWarnTicks;
        private static long _lastSyncTimeoutWarnTicks;
        private static int _offSyncSkippedSyncCalls;
        internal static int OffSyncSkippedSyncCalls => Volatile.Read(ref _offSyncSkippedSyncCalls);
        internal static void ResetOffSyncSkipCounter() => Interlocked.Exchange(ref _offSyncSkippedSyncCalls, 0);

        private static void WarnSyncDispatchThrottled(ref long lastTicks, string message)
        {
            long nowTicks = Stopwatch.GetTimestamp();
            long prevTicks = Interlocked.Read(ref lastTicks);
            if (prevTicks != 0 && nowTicks - prevTicks < Stopwatch.Frequency * 5)
                return;
            if (Interlocked.CompareExchange(ref lastTicks, nowTicks, prevTicks) == prevTicks)
                Plugin.Log?.LogWarning(message);
        }

        /// <summary>
        /// Native <c>GameSnapshot.Synchronize</c> (IL_0010..IL_0018) writes
        /// <c>GameSnapshot.SandboxFrame = Sandbox.Frame - 1</c>, while
        /// <c>AISynchronizationController.Synchronize</c> (IL_02B5..IL_02BC) writes
        /// <c>SandboxFrameOfLastSynchronization = Sandbox.Frame</c>.
        /// Snapshots are converged with <paramref name="liveFrame"/> iff
        /// <c>gameSnapFrame &gt;= max(0, liveFrame - 1)</c> and
        /// <c>lastSyncFrame &gt;= liveFrame</c> (when readable).
        /// </summary>
        internal static bool AreSnapshotsSyncedForLiveFrame(int gameSnapFrame, int? liveFrame, int? lastSyncFrame)
        {
            if (!liveFrame.HasValue || liveFrame.Value < 0)
                return true;
            int expectedSnapFrame = liveFrame.Value > 0 ? liveFrame.Value - 1 : 0;
            return gameSnapFrame >= expectedSnapFrame && (!lastSyncFrame.HasValue || lastSyncFrame.Value < 0 || lastSyncFrame.Value >= liveFrame.Value);
        }
        private static void TryCompleteFullAiSync(object aiController)
        {
            if (aiController == null || FiAiSyncControllerLate == null || MiAiSyncSynchronizeLate == null)
                return;
            try
            {
                object syncCtrl = FiAiSyncControllerLate.GetValue(aiController);
                if (syncCtrl == null) return;
                Interlocked.Increment(ref _observerResyncs);
                MiAiSyncSynchronizeLate.Invoke(syncCtrl, new object[] { -1L });
            }
            catch (Exception ex)
            {
                long nowTicks = Stopwatch.GetTimestamp();
                if (nowTicks - Volatile.Read(ref _lastSyncErrorTicks) > Stopwatch.Frequency * 5)
                {
                    Volatile.Write(ref _lastSyncErrorTicks, nowTicks);
                    Exception inner = ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
                    Plugin.Log?.LogWarning("[SnapshotSync] TryCompleteFullAiSync warning: " + inner.GetType().Name + ": " + inner.Message);
                }
            }
        }

        private static int? ReadLastAiSyncFrame()
        {
            try
            {
                if (FiLastAiSyncFrame != null && FiLastAiSyncFrame.GetValue(null) is int frame && frame >= 0)
                    return frame;
            }
            catch { CaptureDiagnostics.Unavailable(); }
            return null;
        }

        private static void CancelSyncWorkItem(SandboxSyncWorkItem item)
        {
            if (item == null)
                return;
            if (Interlocked.CompareExchange(
                    ref item.State,
                    SandboxSyncWorkItem.StateCancelled,
                    SandboxSyncWorkItem.StatePending) == SandboxSyncWorkItem.StatePending)
            {
                item.Done?.TrySetResult(true);
            }
        }

        internal static bool HasPendingSyncWork()
        {
            return Volatile.Read(ref _pendingSyncWorkCount) > 0 ||
                   Volatile.Read(ref _pendingFullCaptureCount) > 0 ||
                   Volatile.Read(ref _pendingSingleSeatCount) > 0;
        }

        /// <summary>
        /// Executes <paramref name="work"/> strictly on the Sandbox simulation thread
        /// (<see cref="IsOnSandboxSyncThread"/> == true), either inline when already on it or
        /// via the <c>AIController.LateUpdate()</c> / <c>RunPostSynchronizationPasses()</c> queue.
        /// Fails closed (returns false) on shutdown, timeout, or unhandled exception.
        /// </summary>
        internal static bool TryExecuteOnSandboxSyncThread<T>(Func<T> work, out T result, int timeoutMs = SyncCaptureWaitMs, bool isOptionalProbe = false)
        {
            result = default(T);
            if (work == null)
                return false;

            if (IsOnSandboxSyncThread)
            {
                try
                {
                    result = work();
                    return true;
                }
                catch
                {
                    result = default(T);
                    return false;
                }
            }

            if (_shutdown || !SandboxManager.IsStarted || _inOffSyncFallbackCapture)
            {
                if (_inOffSyncFallbackCapture)
                {
                    Interlocked.Increment(ref _offSyncSkippedSyncCalls);
                    CaptureDiagnostics.Unavailable("TryExecuteOnSandboxSyncThread.OffSyncFallbackActive");
                    WarnSyncDispatchThrottled(
                        ref _lastOffSyncSkipWarnTicks,
                        "[SnapshotSync] TryExecuteOnSandboxSyncThread skipped: off-sync fallback capture active.");
                }
                return false;
            }

            object mutex = SandboxAccess.GetAiApiMutex();
            bool callerHoldsApiMutex = mutex != null && Monitor.IsEntered(mutex);

            var item = new SandboxSyncWorkItem
            {
                Work = () => (object)work(),
                CallerHoldsApiMutex = callerHoldsApiMutex,
                State = SandboxSyncWorkItem.StatePending,
                Done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously)
            };

            lock (SyncWorkGate)
            {
                if (_shutdown || !SandboxManager.IsStarted)
                    return false;
                item.Epoch = Volatile.Read(ref _syncWorkEpoch);
                _pendingSyncWork.Enqueue(item);
                Interlocked.Increment(ref _pendingSyncWorkCount);
            }

            int boundedWait = timeoutMs > 0 ? timeoutMs : SyncCaptureWaitMs;
            string callerTag = work.Method != null
                ? ((work.Method.DeclaringType?.Name ?? "unknown") + "." + work.Method.Name)
                : "unknown";
            bool signaled = item.Done.Task.Wait(boundedWait);
            if (!signaled)
            {
                int qDepth = Volatile.Read(ref _pendingSyncWorkCount);
                int frame = Volatile.Read(ref _lastKnownFrame);
                int activeOrder153Count = ZeroRenderBattleAckShim.TryGetActiveOrder153Count();
                string diagSuffix = ", frame=" + frame +
                    ", apiMutexHeld=" + callerHoldsApiMutex +
                    ", isOptionalProbe=" + isOptionalProbe +
                    ", activeOrder153Count=" + activeOrder153Count + ").";
                if (Interlocked.CompareExchange(
                        ref item.State,
                        SandboxSyncWorkItem.StateCancelled,
                        SandboxSyncWorkItem.StatePending) == SandboxSyncWorkItem.StatePending)
                {
                    WarnSyncDispatchThrottled(
                        ref _lastSyncTimeoutWarnTicks,
                        "[SnapshotSync] TryExecuteOnSandboxSyncThread timed out after " + boundedWait + "ms (cancelled pending, caller=" + callerTag + ", queueDepth=" + qDepth + diagSuffix);
                    item.Done.TrySetResult(true);
                    return false;
                }
                WarnSyncDispatchThrottled(
                    ref _lastSyncTimeoutWarnTicks,
                    "[SnapshotSync] TryExecuteOnSandboxSyncThread wait expired after " + boundedWait + "ms (awaiting running completion, caller=" + callerTag + ", queueDepth=" + qDepth + diagSuffix);
                // Sandbox thread already claimed StateRunning (or AbortPendingSyncWork cancelled it);
                // wait for completion so we never release apiMutex mid-execution.
                item.Done.Task.Wait();
            }

            bool ok = Volatile.Read(ref item.State) == SandboxSyncWorkItem.StateDone && item.Error == null;
            if (ok)
                result = item.Result == null ? default(T) : (T)item.Result;
            return ok;
        }

        private static PlayerObservation ExecutePlayerBattleCapture(
            MatchSnapshotLifetime scope,
            Func<PlayerObservation> captureUnderApiMutex)
        {
            // Preferred path: execute strictly on the Sandbox sync thread (holds apiMutex via
            // RunLateUpdateSyncDispatch / RunPostSynchronizationPasses with zero cross-thread L1 reads).
            if (TryExecuteOnSandboxSyncThread(() =>
            {
                try
                {
                    return captureUnderApiMutex();
                }
                catch (SnapshotUnavailableException)
                {
                    CaptureDiagnostics.Unavailable();
                    return null;
                }
                catch (Exception ex)
                {
                    Plugin.Log?.LogWarning("[SnapshotSync] PlayerBattle sync capture warning: " + ex.Message);
                    return null;
                }
            }, out PlayerObservation syncedObs, SyncCaptureWaitMs))
            {
                FlushDeferredSessionResetsIfUnlocked(false);
                return syncedObs;
            }

            // Bounded off-sync fallback only when the Sandbox sync thread is unavailable.
            var elapsed = Stopwatch.StartNew();
            int attempts = 0;
            while (attempts < FallbackMutexMaxAttempts && elapsed.ElapsedMilliseconds < PublicationWaitMs)
            {
                lock (RefreshGate)
                {
                    if (ObserveLocked() != scope || scope.Closed) return null;
                }

                object mutex = SandboxAccess.GetAiApiMutex();
                if (mutex == null) return null;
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
                                if (ObserveLocked() != scope || scope.Closed) return null;
                                Monitor.Wait(RefreshGate, 50);
                            }
                            continue;
                        }
                        return null;
                    }

                    if (!ReferenceEquals(mutex, SandboxAccess.GetAiApiMutex())) return null;
                    bool prevFallback = _inOffSyncFallbackCapture;
                    _inOffSyncFallbackCapture = true;
                    try
                    {
                        return captureUnderApiMutex();
                    }
                    finally
                    {
                        _inOffSyncFallbackCapture = prevFallback;
                    }
                }
                catch (SnapshotUnavailableException)
                {
                    CaptureDiagnostics.Unavailable();
                    return null;
                }
                catch (Exception ex)
                {
                    Plugin.Log?.LogWarning("[SnapshotSync] PlayerBattle capture warning: " + ex.Message);
                    return null;
                }
                finally
                {
                    if (taken) Monitor.Exit(mutex);
                    FlushDeferredSessionResetsIfUnlocked(false);
                }
            }

            return null;
        }

        private static void AbortPendingSyncWork()
        {
            List<SandboxSyncWorkItem> aborted = null;
            lock (SyncWorkGate)
            {
                Interlocked.Increment(ref _syncWorkEpoch);
                if (_pendingSyncWork.Count == 0)
                    return;
                aborted = new List<SandboxSyncWorkItem>(_pendingSyncWork.Count);
                while (_pendingSyncWork.Count > 0)
                {
                    aborted.Add(_pendingSyncWork.Dequeue());
                    Interlocked.Decrement(ref _pendingSyncWorkCount);
                }
            }

            for (int i = 0; i < aborted.Count; i++)
                CancelSyncWorkItem(aborted[i]);
        }

        private static bool IsSandboxReadyForSyncDispatch(object aiController)
        {
            if (_shutdown || !SandboxManager.IsStarted || aiController == null)
                return false;

            try
            {
                if (FiAiControllerStateLate != null)
                {
                    object rawState = FiAiControllerStateLate.GetValue(aiController);
                    if (rawState == null)
                        return false;
                    // AIControllerState: None=0, Initializing=1, WaitingForNextRun=2,
                    // Running=3, Sleeping=4, Releasing=5, Saving=6.
                    int stateVal = Convert.ToInt32(rawState);
                    if (stateVal < 2 || stateVal > 4)
                        return false;
                }

                if (PiSimControllerInitializedLate != null)
                {
                    object initObj = PiSimControllerInitializedLate.GetValue(null, null);
                    if (!(initObj is bool isInit) || !isInit)
                        return false;
                }

                if (FiSandboxWorldLate == null || FiSandboxWorldLate.GetValue(null) == null)
                    return false;
                if (FiSandboxEvaluatorLate == null || FiSandboxEvaluatorLate.GetValue(null) == null)
                    return false;

                var gameSnap = AISnapshots.Game;
                var worldSnap = AISnapshots.World;
                if (gameSnap == null || gameSnap.MajorEmpires == null ||
                    gameSnap.MajorEmpires.Length == 0 || worldSnap == null)
                    return false;

                return true;
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                return false;
            }
        }

        private static void DrainSyncWorkItemsOnSandboxThread(bool holdsApiMutex)
        {
            if (Volatile.Read(ref _pendingSyncWorkCount) <= 0)
                return;

            int drained = 0;
            List<SandboxSyncWorkItem> requeue = null;
            var sw = Stopwatch.StartNew();

            while (drained < MaxSyncWorkItemsPerTick && sw.ElapsedMilliseconds < MaxSyncWorkDrainBudgetMs)
            {
                SandboxSyncWorkItem item = null;
                long currentEpoch;
                lock (SyncWorkGate)
                {
                    currentEpoch = Volatile.Read(ref _syncWorkEpoch);
                    if (_pendingSyncWork.Count == 0)
                        break;
                    item = _pendingSyncWork.Dequeue();
                    Interlocked.Decrement(ref _pendingSyncWorkCount);
                }

                if (item == null)
                    break;

                if (_shutdown || !SandboxManager.IsStarted || item.Epoch != currentEpoch)
                {
                    CancelSyncWorkItem(item);
                    continue;
                }

                if (!holdsApiMutex && !item.CallerHoldsApiMutex)
                {
                    if (Volatile.Read(ref item.State) == SandboxSyncWorkItem.StatePending)
                    {
                        if (requeue == null)
                            requeue = new List<SandboxSyncWorkItem>();
                        requeue.Add(item);
                    }
                    continue;
                }

                if (_shutdown || !SandboxManager.IsStarted || item.Epoch != Volatile.Read(ref _syncWorkEpoch))
                {
                    CancelSyncWorkItem(item);
                    continue;
                }

                if (Interlocked.CompareExchange(
                        ref item.State,
                        SandboxSyncWorkItem.StateRunning,
                        SandboxSyncWorkItem.StatePending) != SandboxSyncWorkItem.StatePending)
                {
                    continue;
                }

                try
                {
                    item.Result = item.Work();
                    Volatile.Write(ref item.State, SandboxSyncWorkItem.StateDone);
                }
                catch (Exception ex)
                {
                    item.Error = ex;
                    Volatile.Write(ref item.State, SandboxSyncWorkItem.StateDone);
                }
                finally
                {
                    item.Done.TrySetResult(true);
                }

                drained++;
            }

            if (requeue != null && requeue.Count > 0)
            {
                List<SandboxSyncWorkItem> cancelledDeferred = null;
                lock (SyncWorkGate)
                {
                    long requeueEpoch = Volatile.Read(ref _syncWorkEpoch);
                    for (int i = 0; i < requeue.Count; i++)
                    {
                        var deferred = requeue[i];
                        if (_shutdown || !SandboxManager.IsStarted || deferred.Epoch != requeueEpoch)
                        {
                            if (cancelledDeferred == null)
                                cancelledDeferred = new List<SandboxSyncWorkItem>();
                            cancelledDeferred.Add(deferred);
                            continue;
                        }
                        if (Volatile.Read(ref deferred.State) == SandboxSyncWorkItem.StatePending)
                        {
                            _pendingSyncWork.Enqueue(deferred);
                            Interlocked.Increment(ref _pendingSyncWorkCount);
                        }
                    }
                }

                if (cancelledDeferred != null)
                {
                    for (int i = 0; i < cancelledDeferred.Count; i++)
                        CancelSyncWorkItem(cancelledDeferred[i]);
                }
            }
        }

        private static void RunLateUpdateSyncDispatch(object aiController)
        {
            // Pump ZeroRender/multi-human battle ack shim (throttled >= 100ms, zero reflection when idle).
            if (!_shutdown && ZeroRenderBattleAckShim.ShouldAttemptPump() && IsSandboxReadyForSyncDispatch(aiController))
                ZeroRenderBattleAckShim.PumpIfNeeded();

            // Zero-overhead steady-state hot path when no capture or sync work is queued.
            if (_shutdown || !HasPendingSyncWork())
                return;

            if (!IsSandboxReadyForSyncDispatch(aiController))
                return;

            object mutex = SandboxAccess.GetAiApiMutex();
            if (mutex == null)
                return;

            bool taken = false;
            try
            {
                // Never block Sandbox.ThreadStart if the AI thread holds apiMutex; retry next tick.
                Monitor.TryEnter(mutex, 0, ref taken);
                if (!taken)
                {
                    // Still service queued work whose caller synchronously holds apiMutex (avoids deadlock).
                    if (Volatile.Read(ref _pendingSyncWorkCount) > 0)
                    {
                        bool prevSyncNoMutex = IsOnSandboxSyncThread;
                        IsOnSandboxSyncThread = true;
                        try
                        {
                            DrainSyncWorkItemsOnSandboxThread(false);
                        }
                        finally
                        {
                            IsOnSandboxSyncThread = prevSyncNoMutex;
                        }
                    }
                    return;
                }

                if (_shutdown || !SandboxManager.IsStarted || !ReferenceEquals(mutex, SandboxAccess.GetAiApiMutex()))
                    return;

                bool prevSync = IsOnSandboxSyncThread;
                IsOnSandboxSyncThread = true;
                try
                {
                    // Drain low-latency sync work BEFORE heavy multi-seat/single-seat captures
                    // so queued RPN/preview callbacks never starve behind 450ms capture passes.
                    DrainSyncWorkItemsOnSandboxThread(true);

                    MatchSnapshotLifetime activeScope = null;
                    MatchSnapshotLifetime fullScope = null;
                    List<PendingSingleSeatCapture> pendingSingles = null;
                    bool shouldResetCaches = false;
                    var gameSnap = AISnapshots.Game;

                    bool needCaptures = Volatile.Read(ref _pendingFullCaptureCount) > 0 ||
                                        Volatile.Read(ref _pendingSingleSeatCount) > 0;
                    if (needCaptures)
                    {
                        int? liveFrame = ReadLiveSandboxFrameInternal();
                        int? lastSyncFrame = ReadLastAiSyncFrame();
                        bool snapshotsSynced = gameSnap != null &&
                            AreSnapshotsSyncedForLiveFrame(gameSnap.SandboxFrame, liveFrame, lastSyncFrame);
                        if (!snapshotsSynced)
                        {
                            // Complete native full AI snapshot sync (-1L, identical to AIController.LateUpdate IL_0041)
                            // on Sandbox.ThreadStart under apiMutex so held TurnBarrier frames never stall or tear.
                            TryCompleteFullAiSync(aiController);
                            gameSnap = AISnapshots.Game;
                            liveFrame = ReadLiveSandboxFrameInternal();
                            lastSyncFrame = ReadLastAiSyncFrame();
                            snapshotsSynced = gameSnap != null &&
                                AreSnapshotsSyncedForLiveFrame(gameSnap.SandboxFrame, liveFrame, lastSyncFrame);
                        }
                        if (!snapshotsSynced)
                            needCaptures = false;
                    }
                    if (needCaptures)
                    {
                        lock (RefreshGate)
                        {
                            activeScope = ObserveLocked(out shouldResetCaches);
                            if (activeScope != null && gameSnap != null && gameSnap.MajorEmpires != null &&
                                gameSnap.MajorEmpires.Length > 0)
                            {
                                pendingSingles = DrainPendingSingleSeatLocked(activeScope);
                                if (!_hasPublishedInScope || gameSnap.Turn != _lastOverviewTurn ||
                                    activeScope.Completed < activeScope.Requested)
                                {
                                    fullScope = activeScope;
                                }
                            }
                        }

                        if (shouldResetCaches && Plugin.HasMainThreadHost)
                            Plugin.EnqueueMainThread(() => FlushDeferredSessionResets(false));

                        if (fullScope != null)
                            CaptureAllInsideSafeBoundary(fullScope, 0);

                        if (pendingSingles != null && pendingSingles.Count > 0)
                            ProcessPendingSingleSeatOnSyncThread(activeScope, pendingSingles, fullScope != null);
                    }

                    DrainSyncWorkItemsOnSandboxThread(true);
                }
                finally
                {
                    IsOnSandboxSyncThread = prevSync;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning("[SnapshotSync] LateUpdate sync dispatch warning: " + ex.Message);
            }
            finally
            {
                if (taken)
                    Monitor.Exit(mutex);
            }
        }

        private static void RunLateUpdateCallerHeldSyncWork(object aiController)
        {
            // Zero-overhead steady-state hot path: only enter when a sync work callback is queued.
            if (_shutdown || Volatile.Read(ref _pendingSyncWorkCount) <= 0)
                return;

            if (!IsSandboxReadyForSyncDispatch(aiController))
                return;

            object mutex = SandboxAccess.GetAiApiMutex();
            if (mutex == null)
                return;

            bool taken = false;
            try
            {
                // AIController.LateUpdate() calls UpdateAIControllerState() -> SynchronizeData() -> Monitor.Enter(apiMutex).
                // If an HTTP/main-thread caller (e.g., SocietyCurrent / CityRead.Locked) already synchronously holds apiMutex
                // and is blocked inside TryExecuteOnSandboxSyncThread waiting for Sandbox.ThreadStart, servicing its
                // CallerHoldsApiMutex item here in Prefix BEFORE UpdateAIControllerState() eliminates AB-BA deadlock.
                Monitor.TryEnter(mutex, 0, ref taken);
                if (!taken)
                {
                    bool prevSyncNoMutex = IsOnSandboxSyncThread;
                    IsOnSandboxSyncThread = true;
                    try
                    {
                        DrainSyncWorkItemsOnSandboxThread(false);
                    }
                    finally
                    {
                        IsOnSandboxSyncThread = prevSyncNoMutex;
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning("[SnapshotSync] LateUpdate prefix sync dispatch warning: " + ex.Message);
            }
            finally
            {
                if (taken)
                    Monitor.Exit(mutex);
            }
        }

        [HarmonyPatch("Amplitude.Mercury.AI.AIController, Amplitude.Mercury.Firstpass", "LateUpdate")]
        internal static class Patch_AIController_LateUpdate
        {
            static void Prefix(object __instance)
            {
                RunLateUpdateCallerHeldSyncWork(__instance);
            }

            static void Postfix(object __instance)
            {
                RunLateUpdateSyncDispatch(__instance);
            }
        }

        [HarmonyPatch("Amplitude.Mercury.AI.AIController, Amplitude.Mercury.Firstpass", "SynchronizeData")]
        internal static class Patch_AIController_SynchronizeData
        {
            static void Prefix(object __instance)
            {
                RunLateUpdateCallerHeldSyncWork(__instance);
            }
        }
    }
}
