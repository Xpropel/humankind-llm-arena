using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using Amplitude.Framework.Networking;
using Amplitude.Framework.Session;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Sandbox;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Periodic main/sandbox-thread battle synchronization shim for <c>ZeroRender</c>,
    /// <c>PureSandboxHeadless</c>, and multi-human <c>LlmTurnBarrierController</c> matches.
    /// Advances stuck IL-proven synchronization barriers strictly via <c>SandboxManager.PostOrder</c>
    /// for exactly the 6 verified order IDs (132, 134, 135, 137, 138, 153). Never mutates simulation
    /// collections directly and never emits player decisions or 152/154.
    /// </summary>
    internal static partial class ZeroRenderBattleAckShim
    {
        // MR-05 (REDTEAM_AUDIT_MR04 P2-2): keep ZeroRender initial 153 fast (250ms in {2,8,11}, 0ms in state 9),
        // give Normal-render BarrierEnabled local seat animations a 1500ms grace window, reduce 153 retry noise
        // while sequential orders drain (3000ms backoff), and raise stuck threshold to 20000ms to match observed
        // T92/T93 4-17.6s sequential drainage without false positives.
        internal const int ZeroRenderActiveOrderWaitMs = BattleAckShimConstants.DefaultActiveOrderWaitMs;
        internal const int NormalRenderActiveOrderWaitMs = 1500;
        internal const int ShimRetryBackoffMs = 3000; // Matches BattleAckShimConstants.DefaultRetryBackoffMs (literal preserved for MR05-AckShim-1)
        internal const int ShimStuckOrderThresholdMs = 20000; // Matches BattleAckShimConstants.DefaultStuckOrderThresholdMs (literal preserved for MR05-AckShim-1)

        private static readonly object StateLock = new object();
        private static readonly object StatsLock = new object();
        private static readonly Stopwatch PumpSw = Stopwatch.StartNew();

        private static int _inPump;
        private static long _lastPumpElapsedMs = -BattleAckShimConstants.DefaultMinPumpIntervalMs;
        private static int _autoAckBattleResultOverride = -1; // -1 = mode default, 0 = false, 1 = true
        private static int _autoAckBattleResultDelayMs = BattleAckShimConstants.DefaultAutoAckBattleResultDelayMs;

        private static string _lastGameId = string.Empty;
        private static string _lastLoadId = string.Empty;

        private static readonly Dictionary<BattleAckDedupKey, long> DedupLastPostedMs =
            new Dictionary<BattleAckDedupKey, long>();
        private static readonly Dictionary<BattleAckDedupKey, long> Order153NextAllowedMs =
            new Dictionary<BattleAckDedupKey, long>();
        private static readonly Dictionary<BattleAckDedupKey, int> Order153PostsByDedup =
            new Dictionary<BattleAckDedupKey, int>();
        private static readonly Dictionary<BattleAckOrderKey, long> OrderFirstSeenActiveMs =
            new Dictionary<BattleAckOrderKey, long>();
        private static readonly Dictionary<BattleAckBattleStateKey, long> ResultFirstSeenMs =
            new Dictionary<BattleAckBattleStateKey, long>();
        private static readonly HashSet<BattleAckDedupKey> LoggedTransitions =
            new HashSet<BattleAckDedupKey>();
        private static readonly HashSet<BattleAckDedupKey> LoggedState17Entries =
            new HashSet<BattleAckDedupKey>();

        private static long _order132Count;
        private static long _order134Count;
        private static long _order135Count;
        private static long _order137Count;
        private static long _state17SeenCount;
        private static long? _lastState17SeenUtcMs;
        private static long _order138Count;
        private static long _order153Count;
        private static BattleAckOrder153Tracker Order153Tracker = new BattleAckOrder153Tracker();
        private static int _activeBattleCount;
        private static ulong? _lastBattleGuid;
        private static int? _lastBattleState;
        private static string _lastBattleStateName;
        private static int? _lastCurrentRound;
        private static List<ulong> _stuckOrderUniqueIds = new List<ulong>();
        private static long _lastPumpUtcMs;
        private static string _lastError;

        // Cached IL-verified reflection handles (07_mr03_05_gaps.il.txt & 03_battle_assault_and_ui_orders.il.txt).
        private static readonly Type SandboxType = AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly FieldInfo FiSandboxBattleRepo = Field(SandboxType, "BattleRepository");
        private static readonly FieldInfo FiSandboxNumberOfMajorEmpires = Field(SandboxType, "NumberOfMajorEmpires");
        private static readonly FieldInfo FiSandboxMajorEmpires = Field(SandboxType, "MajorEmpires");

        private static readonly Type EmpireType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Empire");
        private static readonly PropertyInfo PiEmpireIsHuman = EmpireType == null ? null : AccessTools.Property(EmpireType, "IsControlledByHuman");
        private static readonly FieldInfo FiEmpireIndex = Field(EmpireType, "Index");

        private static readonly Type BattleRepoType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.BattleRepository");
        private static readonly FieldInfo FiRepoBattles = Field(BattleRepoType, "Battles");
        private static readonly FieldInfo FiRepoSessionService = Field(BattleRepoType, "SessionService");
        private static readonly MethodInfo MiRepoGetPlayerBits = BattleRepoType == null
            ? null
            : AccessTools.Method(BattleRepoType, "GetPlayerBits", new[] { typeof(NetworkIdentifier) });

        private static readonly Type BattleType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Battle");
        private static readonly FieldInfo FiBattleGuid = Field(BattleType, "GUID");
        private static readonly FieldInfo FiBattleState = Field(BattleType, "BattleState");
        private static readonly FieldInfo FiBattleCurrentRound = Field(BattleType, "CurrentRound");
        private static readonly FieldInfo FiBattleUnstackReady = Field(BattleType, "UnstackReadyByEmpire");
        private static readonly FieldInfo FiBattleEmpiresOrdered = Field(BattleType, "EmpiresOrdered");
        private static readonly FieldInfo FiBattleOngoingOrders = Field(BattleType, "OngoingBattleOrders");
        private static readonly MethodInfo MiBattleHasEmpireAck = BattleType == null
            ? null
            : AccessTools.Method(BattleType, "HasEmpireAcknowledge", new[] { typeof(int) });
        private static readonly MethodInfo MiBattleTryGetContender = FindMethodByArity(BattleType, "TryGetContender", 2);

        private static Type _cachedOrderListType;
        private static FieldInfo _fiOrderListData;
        private static FieldInfo _fiOrderListLength;
        private static Type _cachedOrderInfoType;
        private static FieldInfo _fiOrderUniqueId;
        private static FieldInfo _fiOrderStatus;
        private static FieldInfo _fiOrderNeedAckBits;
        private static FieldInfo _fiOrderHasAckBits;

        /// <summary>
        /// When false, participant human seats stay at <c>BattleState == ResultAcknowledge (17)</c> so a live
        /// harness can inspect the state before manually invoking <c>acknowledge_battle_result</c> (Order 137).
        /// When true (ZeroRender/Headless default), Order 137 is posted strictly in state 17 after
        /// <see cref="AutoAckBattleResultDelayMs"/> (1500ms default). In MR-06, <c>9 -&gt; 19</c> occurred with
        /// <c>delta137 == 0</c> and <c>State17SeenCount == 0</c> (engine exited without dwelling at state 17 on a pump tick).
        /// </summary>
        public static bool AutoAckBattleResult
        {
            get
            {
                int ov = Volatile.Read(ref _autoAckBattleResultOverride);
                if (ov == 0) return false;
                if (ov == 1) return true;
                return IsZeroRenderOrHeadless();
            }
            set
            {
                Volatile.Write(ref _autoAckBattleResultOverride, value ? 1 : 0);
            }
        }

        public static void ResetAutoAckBattleResultToDefault()
        {
            Volatile.Write(ref _autoAckBattleResultOverride, -1);
        }

        public static int AutoAckBattleResultDelayMs
        {
            get { return Volatile.Read(ref _autoAckBattleResultDelayMs); }
            set
            {
                if (value < 0 || value > BattleAckShimConstants.MaxAutoAckBattleResultDelayMs)
                    throw new ArgumentOutOfRangeException(nameof(value), "AutoAckBattleResultDelayMs must be within 0..10000.");
                Volatile.Write(ref _autoAckBattleResultDelayMs, value);
            }
        }

        public static BattleAckShimStatsDto ApplyConfig(BattleAckConfigUpdateRequest req)
        {
            if (req == null)
                throw new PlayerInputError("Supply a battle-ack config object.");
            string validationError;
            if (!req.TryValidate(out validationError))
                throw new PlayerInputError(validationError);

            lock (StateLock)
            {
                if (req.AutoAckBattleResult.HasValue)
                    AutoAckBattleResult = req.AutoAckBattleResult.Value;
                if (req.AutoAckBattleResultDelayMs.HasValue)
                    AutoAckBattleResultDelayMs = req.AutoAckBattleResultDelayMs.Value;
            }

            BattleAckShimStatsDto stats = GetStats();
            Plugin.Log?.LogInfo(
                "[BattleAckShim] Config updated: autoAckBattleResult=" + stats.AutoAckBattleResult +
                " autoAckBattleResultDelayMs=" + stats.AutoAckBattleResultDelayMs);
            return stats;
        }

        private static bool IsZeroRenderOrHeadless()
        {
            return RenderModeController.IsZeroRender ||
                RenderModeController.Mode == RenderExecutionMode.PureSandboxHeadless;
        }

        internal static bool ShouldSuppressPresentationResultAck()
        {
            if (!IsZeroRenderOrHeadless())
                return false;
            return !AutoAckBattleResult || AutoAckBattleResultDelayMs > 0;
        }

        private static bool IsShimActive(out bool isZeroRenderOrHeadless, out bool barrierEnabled)
        {
            isZeroRenderOrHeadless = IsZeroRenderOrHeadless();
            barrierEnabled = LlmTurnBarrierController.Enabled;
            return isZeroRenderOrHeadless || barrierEnabled;
        }

        /// <summary>
        /// Cheap allocation-free pre-check for <c>SnapshotSyncHook.LateUpdate</c> so disabled or
        /// throttled ticks perform zero reflection.
        /// </summary>
        internal static bool ShouldAttemptPump()
        {
            if (Volatile.Read(ref _inPump) != 0 || !SandboxManager.IsStarted)
                return false;
            bool isZeroOrHeadless;
            bool barrierEnabled;
            if (!IsShimActive(out isZeroOrHeadless, out barrierEnabled))
                return false;
            long nowElapsed = PumpSw.ElapsedMilliseconds;
            long prevElapsed = Volatile.Read(ref _lastPumpElapsedMs);
            return (nowElapsed - prevElapsed) >= BattleAckShimConstants.DefaultMinPumpIntervalMs;
        }

        internal static void PumpIfNeeded()
        {
            if (Interlocked.CompareExchange(ref _inPump, 1, 0) != 0)
                return;

            try
            {
                if (!SandboxManager.IsStarted)
                    return;

                bool isZeroOrHeadless;
                bool barrierEnabled;
                if (!IsShimActive(out isZeroOrHeadless, out barrierEnabled))
                    return;

                long nowElapsed = PumpSw.ElapsedMilliseconds;
                long prevElapsed = Volatile.Read(ref _lastPumpElapsedMs);
                if ((nowElapsed - prevElapsed) < BattleAckShimConstants.DefaultMinPumpIntervalMs)
                    return;
                Volatile.Write(ref _lastPumpElapsedMs, nowElapsed);

                long nowUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                string gameId = SandboxAccess.GameId ?? string.Empty;
                string loadId = SnapshotSyncHook.CurrentRulesLoadId ?? string.Empty;

                string lastStateName;
                ulong? lastBattleGuid;
                int? lastBattleState;
                int? lastCurrentRound;
                List<BattleAckBattleSnapshot> battles;
                List<BattleAckSessionMemberSnapshot> members;
                if (!TryReadLiveBattleSnapshots(
                        out battles, out members,
                        out lastBattleGuid, out lastBattleState, out lastStateName, out lastCurrentRound,
                        out string readError))
                {
                    UpdateStatsOnError(nowUtcMs, readError);
                    return;
                }

                int activeOrderWaitMs = isZeroOrHeadless
                    ? ZeroRenderActiveOrderWaitMs
                    : NormalRenderActiveOrderWaitMs;
                var options = new BattleAckPlanOptions
                {
                    IsZeroRenderOrHeadless = isZeroOrHeadless,
                    BarrierEnabled = barrierEnabled,
                    AutoAckBattleResult = AutoAckBattleResult,
                    AutoAckBattleResultDelayMs = AutoAckBattleResultDelayMs,
                    ActiveOrderWaitMs = activeOrderWaitMs,
                    RetryBackoffMs = ShimRetryBackoffMs,
                    StuckOrderThresholdMs = ShimStuckOrderThresholdMs
                };

                BattleAckPlanResult plan;
                bool resetOrder153Scope = false;
                int state17NewUniqueInPump = 0;
                bool state17ObservedInPump = false;
                List<BattleAckBattleSnapshot> state17ToLog = null;
                List<KeyValuePair<BattleAckOrderKey, long>> stuckCandidates = null;
                lock (StateLock)
                {
                    if (!string.Equals(_lastGameId, gameId, StringComparison.Ordinal) ||
                        !string.Equals(_lastLoadId, loadId, StringComparison.Ordinal))
                    {
                        _lastGameId = gameId;
                        _lastLoadId = loadId;
                        DedupLastPostedMs.Clear();
                        Order153NextAllowedMs.Clear();
                        Order153PostsByDedup.Clear();
                        OrderFirstSeenActiveMs.Clear();
                        ResultFirstSeenMs.Clear();
                        LoggedTransitions.Clear();
                        LoggedState17Entries.Clear();
                        resetOrder153Scope = true;
                    }

                    for (int i = 0; i < battles.Count; i++)
                    {
                        BattleAckBattleSnapshot snap = battles[i];
                        if (snap == null || snap.BattleGuid == 0UL || snap.BattleState != BattleAckShimConstants.StateResultAcknowledge)
                            continue;
                        state17ObservedInPump = true;
                        var s17Key = new BattleAckDedupKey(
                            gameId, loadId, snap.BattleGuid, snap.BattleState, snap.CurrentRound, "seen17");
                        if (LoggedState17Entries.Add(s17Key))
                        {
                            state17NewUniqueInPump++;
                            if (state17ToLog == null)
                                state17ToLog = new List<BattleAckBattleSnapshot>();
                            state17ToLog.Add(snap);
                        }
                    }

                    plan = BattleAckShimPlanner.Plan(
                        gameId, loadId, battles, members, options, nowUtcMs,
                        DedupLastPostedMs, OrderFirstSeenActiveMs, ResultFirstSeenMs);

                    if (plan.ActiveOrderKeys != null && plan.ActiveOrderKeys.Count > 0)
                    {
                        foreach (BattleAckOrderKey activeKey in plan.ActiveOrderKeys)
                        {
                            if (OrderFirstSeenActiveMs.TryGetValue(activeKey, out long firstSeenMs))
                            {
                                long elapsedMs = nowUtcMs >= firstSeenMs ? nowUtcMs - firstSeenMs : 0L;
                                if (elapsedMs >= ShimStuckOrderThresholdMs)
                                {
                                    if (stuckCandidates == null)
                                        stuckCandidates = new List<KeyValuePair<BattleAckOrderKey, long>>();
                                    stuckCandidates.Add(new KeyValuePair<BattleAckOrderKey, long>(activeKey, elapsedMs));
                                }
                            }
                        }
                    }

                    if (plan.ActiveOrderKeys == null || plan.ActiveOrderKeys.Count == 0) { Order153NextAllowedMs.Clear(); Order153PostsByDedup.Clear(); }
                    PruneInactiveKeys(OrderFirstSeenActiveMs, plan.ActiveOrderKeys);
                    PruneInactiveKeys(ResultFirstSeenMs, plan.ActiveResultStateKeys);
                }

                List<KeyValuePair<BattleAckOrderKey, long>> newStuckWarnings = null;
                if (resetOrder153Scope || stuckCandidates != null)
                {
                    lock (StatsLock)
                    {
                        if (resetOrder153Scope)
                        {
                            Order153Tracker.ResetPerLoadScope();
                            // Keep cumulative Order153Tracker counts consistent with _order153Count across load switches
                            // without altering BattleAckOrder153Tracker.ResetPerLoadScope() semantics checked by MR07-01.
                            Order153Tracker = new BattleAckOrder153Tracker();
                            _order132Count = 0;
                            _order134Count = 0;
                            _order135Count = 0;
                            _order137Count = 0;
                            _order138Count = 0;
                            _order153Count = 0;
                            _state17SeenCount = 0;
                            _lastState17SeenUtcMs = null;
                            _lastBattleGuid = null;
                            _lastBattleState = null;
                            _lastBattleStateName = null;
                            _lastCurrentRound = null;
                            PresentationBattleResultAckGatePatch.ResetLogLatch();
                            ResetOrder153Telemetry();
                        }
                        if (stuckCandidates != null)
                        {
                            for (int s = 0; s < stuckCandidates.Count; s++)
                            {
                                var candidate = stuckCandidates[s];
                                if (Order153Tracker.ShouldWarnStuck(candidate.Key.BattleGuid, candidate.Key.BattleOrderUniqueId))
                                {
                                    if (newStuckWarnings == null)
                                        newStuckWarnings = new List<KeyValuePair<BattleAckOrderKey, long>>();
                                    newStuckWarnings.Add(candidate);
                                }
                            }
                        }
                    }
                }

                if (state17ToLog != null)
                {
                    for (int s = 0; s < state17ToLog.Count; s++)
                    {
                        var seen = state17ToLog[s];
                        Plugin.Log?.LogInfo(
                            "[BattleAckShim] Observed state=17 (ResultAcknowledge) battle=" + seen.BattleGuid +
                            " round=" + seen.CurrentRound +
                            " autoAck=" + options.AutoAckBattleResult +
                            " delayMs=" + options.AutoAckBattleResultDelayMs);
                    }
                }

                if (newStuckWarnings != null)
                {
                    for (int s = 0; s < newStuckWarnings.Count; s++)
                    {
                        var stuck = newStuckWarnings[s];
                        Plugin.Log?.LogWarning(
                            "[BattleAckShim] Order 153 stuck threshold exceeded: battle=" + stuck.Key.BattleGuid +
                            " orderUid=" + stuck.Key.BattleOrderUniqueId +
                            " elapsedMs=" + stuck.Value +
                            " thresholdMs=" + ShimStuckOrderThresholdMs);
                    }
                }

                string postError = null;
                for (int i = 0; i < plan.Orders.Count; i++)
                {
                    BattleAckPlannedOrder item = plan.Orders[i];
                    try
                    {
                        var dedupKey = new BattleAckDedupKey(gameId, loadId, item.BattleGuid, item.BattleState, item.CurrentRound, item.DedupKey);
                        if (item.OrderId == BattleAckShimConstants.OrderIdUnitActionClientAck)
                        {
                            lock (StateLock)
                            {
                                if (Order153NextAllowedMs.TryGetValue(dedupKey, out long nextAllowedMs) && nowUtcMs < nextAllowedMs)
                                    continue;
                            }
                        }
                        Order order = BuildOrder(item);
                        if (order == null)
                            continue;

                        SandboxManager.PostOrder(order);

                        bool isRetry;
                        bool shouldLog;
                        lock (StateLock)
                        {
                            isRetry = DedupLastPostedMs.ContainsKey(dedupKey);
                            DedupLastPostedMs[dedupKey] = nowUtcMs;
                            if (item.OrderId == BattleAckShimConstants.OrderIdUnitActionClientAck)
                            {
                                int updatedPosts = Order153PostsByDedup.TryGetValue(dedupKey, out int p) ? p + 1 : 1;
                                Order153PostsByDedup[dedupKey] = updatedPosts;
                                Order153NextAllowedMs[dedupKey] = nowUtcMs + ComputeOrder153RetryDelayMs(updatedPosts, ShimRetryBackoffMs, ShimStuckOrderThresholdMs);
                            }
                            shouldLog = LoggedTransitions.Add(dedupKey);
                        }

                        int postsForUid;
                        int retriesForUid;
                        bool shouldWarnRetry;
                        IncrementOrderCounter(item, isRetry, out postsForUid, out retriesForUid, out shouldWarnRetry);
                        if (item.OrderId == BattleAckShimConstants.OrderIdUnitActionClientAck) RecordOrder153Telemetry(item, nowUtcMs, isRetry); else if (item.OrderId == BattleAckShimConstants.OrderIdResultAck) RecordOrder137Initiator(item.BattleGuid, item.EmpireIndex, "SystemZeroRenderShim", null);
                        if (shouldLog)
                        {
                            Plugin.Log?.LogInfo(
                                "[BattleAckShim] Posted order=" + item.OrderId +
                                " battle=" + item.BattleGuid +
                                " state=" + item.BattleState +
                                " round=" + item.CurrentRound +
                                " empire=" + item.EmpireIndex +
                                (item.BattleOrderUniqueId != 0UL ? " orderUid=" + item.BattleOrderUniqueId : string.Empty) + FormatOrder137ContextSuffix(item, battles, options));
                        }
                        if (shouldWarnRetry)
                        {
                            Plugin.Log?.LogWarning(
                                "[BattleAckShim] Order 153 retry threshold reached: battle=" + item.BattleGuid +
                                " orderUid=" + item.BattleOrderUniqueId +
                                " posts=" + postsForUid +
                                " retries=" + retriesForUid +
                                " state=" + item.BattleState +
                                " round=" + item.CurrentRound + " " + FormatOrder153TelemetrySummary(item));
                        }
                    }
                    catch (Exception ex)
                    {
                        postError = ex.GetType().Name + ": " + ex.Message;
                        Plugin.Log?.LogWarning("[BattleAckShim] PostOrder(" + item.OrderId + ") failed: " + postError);
                    }
                }

                lock (StatsLock)
                {
                    _activeBattleCount = battles.Count;
                    _stuckOrderUniqueIds = plan.StuckOrderUniqueIds ?? new List<ulong>();
                    _lastPumpUtcMs = nowUtcMs;
                    _lastError = postError;
                    if (state17NewUniqueInPump > 0)
                        _state17SeenCount += state17NewUniqueInPump;
                    if (state17ObservedInPump)
                        _lastState17SeenUtcMs = nowUtcMs;
                    if (lastBattleGuid.HasValue)
                    {
                        _lastBattleGuid = lastBattleGuid;
                        _lastBattleState = lastBattleState;
                        _lastBattleStateName = lastStateName;
                        _lastCurrentRound = lastCurrentRound;
                    }
                }
            }
            catch (Exception ex)
            {
                string msg = ex.GetType().Name + ": " + ex.Message;
                UpdateStatsOnError(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), msg);
                Plugin.Log?.LogWarning("[BattleAckShim] Pump warning: " + msg);
            }
            finally
            {
                Interlocked.Exchange(ref _inPump, 0);
            }
        }

        internal static long ComputeOrder153RetryDelayMs(int priorPosts, int baseBackoffMs, int maxBackoffMs)
        {
            if (priorPosts <= 0 || baseBackoffMs <= 0) return 0L;
            int cap = maxBackoffMs > baseBackoffMs ? maxBackoffMs : baseBackoffMs;
            long delay = baseBackoffMs;
            for (int i = 1; i < priorPosts && delay < cap; i++)
                delay = delay >= (cap + 1L) / 2L ? cap : delay * 2L;
            return delay > cap ? cap : delay;
        }

        internal static long Order153RetryCount
        {
            get
            {
                lock (StatsLock)
                {
                    return Order153Tracker.RetryCount;
                }
            }
        }

        internal static long Order153InitialCount
        {
            get
            {
                lock (StatsLock)
                {
                    return Order153Tracker.InitialCount;
                }
            }
        }

        public static BattleAckShimStatsDto GetStats()
        {
            bool isZeroOrHeadless;
            bool barrierEnabled;
            bool enabled = IsShimActive(out isZeroOrHeadless, out barrierEnabled);
            bool autoAck = AutoAckBattleResult;
            int autoAckDelayMs = AutoAckBattleResultDelayMs;

            lock (StatsLock)
            {
                var counts = new Dictionary<string, long>(6)
                {
                    { "132", _order132Count },
                    { "134", _order134Count },
                    { "135", _order135Count },
                    { "137", _order137Count },
                    { "138", _order138Count },
                    { "153", _order153Count }
                };

                var dto = new BattleAckShimStatsDto
                {
                    Enabled = enabled,
                    AutoAckBattleResult = autoAck,
                    AutoAckBattleResultDelayMs = autoAckDelayMs,
                    ActiveBattleCount = _activeBattleCount,
                    Order132EndUnstackCount = _order132Count,
                    Order134UnstackAckCount = _order134Count,
                    Order135DeploymentAckCount = _order135Count,
                    Order137ResultAckCount = _order137Count,
                    State17SeenCount = _state17SeenCount,
                    LastState17SeenUtcMs = _lastState17SeenUtcMs,
                    Order138RoundAckCount = _order138Count,
                    Order153ClientAckCount = _order153Count,
                    CountsByOrderId = counts,
                    LastBattleGuid = _lastBattleGuid,
                    LastBattleState = _lastBattleState,
                    LastBattleStateName = _lastBattleStateName,
                    LastCurrentRound = _lastCurrentRound,
                    StuckOrderUniqueIds = new List<ulong>(_stuckOrderUniqueIds),
                    LastPumpUtcMs = _lastPumpUtcMs,
                    LastError = _lastError
                };
                Order153Tracker.ApplyTo(dto); ApplyOrder137InitiatorsTo(dto);
                return dto;
            }
        }

        private static Order BuildOrder(BattleAckPlannedOrder item)
        {
            var battleGuid = new SimulationEntityGUID(item.BattleGuid);
            switch (item.OrderId)
            {
                case BattleAckShimConstants.OrderIdEndUnstack:
                    return new OrderBattleEndUnstack(battleGuid, item.EmpireIndex);
                case BattleAckShimConstants.OrderIdUnstackAck:
                    return new OrderBattleUnstackAcknowledge(battleGuid, item.EmpireIndex);
                case BattleAckShimConstants.OrderIdDeploymentAck:
                    return new OrderBattleDeploymentAcknowledge(battleGuid, item.EmpireIndex);
                case BattleAckShimConstants.OrderIdResultAck:
                    // Defense-in-depth lock: Order 137 must only ever be built in BattleState == 17 (ResultAcknowledge).
                    if (item.BattleState != BattleAckShimConstants.StateResultAcknowledge)
                        return null;
                    return new OrderBattleResultAcknowledge(battleGuid, item.EmpireIndex);
                case BattleAckShimConstants.OrderIdRoundAck:
                    return new OrderBattleRoundAcknowledge(battleGuid, item.EmpireIndex);
                case BattleAckShimConstants.OrderIdUnitActionClientAck:
                    return new OrderBattleUnitActionClientAcknowledge
                    {
                        BattleGUID = battleGuid,
                        BattleOrderUniqueId = item.BattleOrderUniqueId,
                        NetworkdId = new NetworkIdentifier(item.NetworkId)
                    };
                default:
                    return null;
            }
        }

        private static void IncrementOrderCounter(
            BattleAckPlannedOrder item,
            bool isRetry,
            out int postsForUid,
            out int retriesForUid,
            out bool shouldWarnRetry)
        {
            postsForUid = 0;
            retriesForUid = 0;
            shouldWarnRetry = false;
            lock (StatsLock)
            {
                switch (item.OrderId)
                {
                    case BattleAckShimConstants.OrderIdEndUnstack: _order132Count++; break;
                    case BattleAckShimConstants.OrderIdUnstackAck: _order134Count++; break;
                    case BattleAckShimConstants.OrderIdDeploymentAck: _order135Count++; break;
                    case BattleAckShimConstants.OrderIdResultAck: _order137Count++; break;
                    case BattleAckShimConstants.OrderIdRoundAck: _order138Count++; break;
                    case BattleAckShimConstants.OrderIdUnitActionClientAck:
                        _order153Count++;
                        Order153Tracker.RecordPost(
                            item.BattleGuid,
                            item.BattleOrderUniqueId,
                            isRetry,
                            out postsForUid,
                            out retriesForUid,
                            out shouldWarnRetry);
                        break;
                }
            }
        }

        private static void UpdateStatsOnError(long nowUtcMs, string error)
        {
            lock (StatsLock)
            {
                _lastPumpUtcMs = nowUtcMs;
                _lastError = error;
            }
        }

        private static bool TryReadLiveBattleSnapshots(
            out List<BattleAckBattleSnapshot> battles,
            out List<BattleAckSessionMemberSnapshot> members,
            out ulong? lastBattleGuid,
            out int? lastBattleState,
            out string lastStateName,
            out int? lastCurrentRound,
            out string error)
        {
            battles = new List<BattleAckBattleSnapshot>();
            members = new List<BattleAckSessionMemberSnapshot>();
            lastBattleGuid = null;
            lastBattleState = null;
            lastStateName = null;
            lastCurrentRound = null;
            error = null;

            if (FiSandboxBattleRepo == null || FiRepoBattles == null ||
                FiBattleGuid == null || FiBattleState == null)
            {
                error = "BattleRepository reflection contract unavailable.";
                return false;
            }

            object repo = FiSandboxBattleRepo.GetValue(null);
            if (repo == null)
                return true;

            var liveBattles = FiRepoBattles.GetValue(repo) as IList;
            if (liveBattles == null || liveBattles.Count == 0)
                return true;

            ReadSessionMembers(repo, members);

            int numMajor = 0;
            Array majorEmpires = null;
            if (FiSandboxNumberOfMajorEmpires != null && FiSandboxMajorEmpires != null)
            {
                object numObj = FiSandboxNumberOfMajorEmpires.GetValue(null);
                majorEmpires = FiSandboxMajorEmpires.GetValue(null) as Array;
                if (numObj is int n && n > 0 && majorEmpires != null)
                    numMajor = n <= majorEmpires.Length ? n : majorEmpires.Length;
            }

            for (int i = 0; i < liveBattles.Count; i++)
            {
                object live = liveBattles[i];
                if (live == null)
                    continue;

                ulong guid = ReadGuid(live, FiBattleGuid);
                if (guid == 0UL)
                    continue;

                object rawState = FiBattleState.GetValue(live);
                if (rawState == null)
                    continue;

                int stateVal = Convert.ToInt32(rawState);
                int currentRound = FiBattleCurrentRound != null && FiBattleCurrentRound.GetValue(live) is int r ? r : 0;

                lastBattleGuid = guid;
                lastBattleState = stateVal;
                lastStateName = rawState.ToString();
                lastCurrentRound = currentRound;

                var snap = new BattleAckBattleSnapshot
                {
                    BattleGuid = guid,
                    BattleState = stateVal,
                    CurrentRound = currentRound
                };

                if (stateVal == BattleAckShimConstants.StateUnstack)
                {
                    ReadUnstackFields(live, snap);
                }

                if (stateVal == BattleAckShimConstants.StateUnstackAcknowledge ||
                    stateVal == BattleAckShimConstants.StateDeploymentAcknowledge ||
                    stateVal == BattleAckShimConstants.StateContenderRoundAcknowledge ||
                    stateVal == BattleAckShimConstants.StateResultAcknowledge)
                {
                    ReadMajorEmpireStates(live, numMajor, majorEmpires, stateVal == BattleAckShimConstants.StateResultAcknowledge, snap);
                }

                if (stateVal == BattleAckShimConstants.StateSiege ||
                    stateVal == BattleAckShimConstants.StateContenderRound ||
                    stateVal == BattleAckShimConstants.StateContenderRoundAcknowledge ||
                    stateVal == BattleAckShimConstants.StateWaitingStrike)
                {
                    ReadOngoingOrders(live, snap);
                }

                battles.Add(snap);
            }

            return true;
        }

        private static void ReadSessionMembers(object repo, List<BattleAckSessionMemberSnapshot> output)
        {
            if (FiRepoSessionService == null || MiRepoGetPlayerBits == null)
                return;

            var sessionService = FiRepoSessionService.GetValue(repo) as ISessionService;
            var session = sessionService?.Session;
            var sessionMembers = session?.Members;
            if (sessionMembers == null)
                return;

            foreach (var member in sessionMembers)
            {
                if (member == null)
                    continue;
                NetworkIdentifier netId = member.NetworkIdentifier;
                object bitsObj = MiRepoGetPlayerBits.Invoke(repo, new object[] { netId });
                int bits = bitsObj is int b ? b : 0;
                if (bits == 0)
                    continue;
                output.Add(new BattleAckSessionMemberSnapshot
                {
                    NetworkId = (ulong)netId,
                    PlayerBits = bits
                });
            }
        }

        private static void ReadUnstackFields(object battle, BattleAckBattleSnapshot snap)
        {
            if (FiBattleUnstackReady?.GetValue(battle) is IDictionary dict)
            {
                foreach (DictionaryEntry entry in dict)
                {
                    if (entry.Key is int empIdx && entry.Value is bool ready)
                        snap.UnstackReadyByEmpire.Add(new KeyValuePair<int, bool>(empIdx, ready));
                }
            }

            if (FiEmpireIndex != null && FiBattleEmpiresOrdered?.GetValue(battle) is IList ordered)
            {
                for (int i = 0; i < ordered.Count; i++)
                {
                    object emp = ordered[i];
                    if (emp != null && FiEmpireIndex.GetValue(emp) is int idx && idx >= 0)
                        snap.EmpiresOrdered.Add(idx);
                }
            }
        }

        private static void ReadMajorEmpireStates(
            object battle,
            int numMajor,
            Array majorEmpires,
            bool checkParticipant,
            BattleAckBattleSnapshot snap)
        {
            if (majorEmpires == null || numMajor <= 0 || PiEmpireIsHuman == null || MiBattleHasEmpireAck == null)
                return;

            for (int e = 0; e < numMajor; e++)
            {
                object emp = majorEmpires.GetValue(e);
                if (emp == null)
                    continue;
                if (!(PiEmpireIsHuman.GetValue(emp, null) is bool isHuman) || !isHuman)
                    continue;
                if (!(MiBattleHasEmpireAck.Invoke(battle, new object[] { e }) is bool hasAck))
                    continue;

                // Fail closed: if TryGetContender cannot be resolved, treat seat as participant so
                // AutoAckBattleResult=false never prematurely acks a participant's result screen.
                bool isParticipant = true;
                if (checkParticipant && MiBattleTryGetContender != null)
                {
                    object[] args = new object[] { e, null };
                    isParticipant = (MiBattleTryGetContender.Invoke(battle, args) is bool found) && found && args[1] != null;
                }

                snap.MajorEmpires.Add(new BattleAckEmpireSnapshot
                {
                    EmpireIndex = e,
                    IsControlledByHuman = true,
                    HasAcknowledged = hasAck,
                    IsParticipant = isParticipant
                });
            }
        }

        private static void ReadOngoingOrders(object battle, BattleAckBattleSnapshot snap)
        {
            if (FiBattleOngoingOrders == null)
                return;
            object listObj = FiBattleOngoingOrders.GetValue(battle);
            if (listObj == null)
                return;

            Type listType = listObj.GetType();
            if (!ReferenceEquals(listType, _cachedOrderListType))
            {
                _fiOrderListData = AccessTools.Field(listType, "Data");
                _fiOrderListLength = AccessTools.Field(listType, "Length");
                _cachedOrderListType = listType;
            }
            if (_fiOrderListData == null || _fiOrderListLength == null)
                return;

            var data = _fiOrderListData.GetValue(listObj) as Array;
            object lenObj = _fiOrderListLength.GetValue(listObj);
            if (data == null || !(lenObj is int len) || len <= 0 || len > data.Length)
                return;

            for (int i = 0; i < len; i++)
            {
                object info = data.GetValue(i);
                if (info == null)
                    continue;

                Type infoType = info.GetType();
                if (!ReferenceEquals(infoType, _cachedOrderInfoType))
                {
                    _fiOrderUniqueId = AccessTools.Field(infoType, "UniqueId");
                    _fiOrderStatus = AccessTools.Field(infoType, "BattleOrderStatus");
                    _fiOrderNeedAckBits = AccessTools.Field(infoType, "NeedAcknowledgeFromPlayerBits");
                    _fiOrderHasAckBits = AccessTools.Field(infoType, "HasAcknowledgeFromPlayerBits");
                    _cachedOrderInfoType = infoType;
                }
                if (_fiOrderUniqueId == null || _fiOrderStatus == null ||
                    _fiOrderNeedAckBits == null || _fiOrderHasAckBits == null)
                    return;

                object rawUid = _fiOrderUniqueId.GetValue(info), rawStatus = _fiOrderStatus.GetValue(info);
                object rawNeed = _fiOrderNeedAckBits.GetValue(info), rawHas = _fiOrderHasAckBits.GetValue(info);
                Type statusType = rawStatus != null ? (rawStatus.GetType().IsEnum ? Enum.GetUnderlyingType(rawStatus.GetType()) : rawStatus.GetType()) : null;
                if (!(rawUid is ulong uid) || (statusType != typeof(int) && statusType != typeof(byte) && statusType != typeof(sbyte) && statusType != typeof(short) && statusType != typeof(ushort)) || !(rawNeed is int needBits) || !(rawHas is int hasBits))
                { CaptureDiagnostics.Unavailable(); continue; }
                int status = Convert.ToInt32(rawStatus, System.Globalization.CultureInfo.InvariantCulture);

                snap.OngoingOrders.Add(new BattleAckOrderSnapshot
                {
                    UniqueId = uid,
                    Status = status,
                    NeedAckBits = needBits,
                    HasAckBits = hasBits
                });
            }
        }

        private static void PruneInactiveKeys<TKey>(Dictionary<TKey, long> map, HashSet<TKey> activeKeys)
        {
            if (map.Count == 0)
                return;
            if (activeKeys == null || activeKeys.Count == 0)
            {
                map.Clear();
                return;
            }
            List<TKey> remove = null;
            foreach (TKey key in map.Keys)
            {
                if (!activeKeys.Contains(key))
                {
                    if (remove == null)
                        remove = new List<TKey>();
                    remove.Add(key);
                }
            }
            if (remove != null)
            {
                for (int i = 0; i < remove.Count; i++)
                    map.Remove(remove[i]);
            }
        }

        private static ulong ReadGuid(object target, FieldInfo fi)
        {
            object raw = fi.GetValue(target);
            if (raw is SimulationEntityGUID seg)
                return (ulong)seg;
            if (raw is ulong u)
                return u;
            return 0UL;
        }

        private static FieldInfo Field(Type type, string name)
        {
            return type == null ? null : AccessTools.Field(type, name);
        }

        private static MethodInfo FindMethodByArity(Type type, string name, int paramCount)
        {
            if (type == null)
                return null;
            MethodInfo[] methods = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            for (int i = 0; i < methods.Length; i++)
            {
                if (methods[i].Name == name && methods[i].GetParameters().Length == paramCount)
                    return methods[i];
            }
            return null;
        }
    }
}
