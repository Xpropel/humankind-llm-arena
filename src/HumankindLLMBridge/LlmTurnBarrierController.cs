using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using HumankindArena.PlayerScope;
using Amplitude.Mercury.AI;
using Amplitude.Mercury.AI.Brain;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Sandbox;
using HarmonyLib;
using HumankindArena.Contracts;
using Math = System.Math;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using UISnapshots = Amplitude.Mercury.Interop.Snapshots;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Coordinates multi-LLM turn synchronization:
    /// 1. Suppresses native MajorEmpireBrain (AIPlayer.Run) on LLM-controlled empires while
    ///    reserving confirmation and battle commands for those same seats when configured.
    /// 2. Holds premature OrderEmpireReady orders on LLM-controlled empires until the
    ///    orchestrator/LLM explicitly invokes end_turn for the current turn.
    /// </summary>
    internal static partial class LlmTurnBarrierController
    {
        private static readonly object BarrierLock = new object();

        private static bool _enabled;
        private static bool _holdTurnUntilLlmReady;
        private static bool _suppressNativeAiBrain;

        private static int? _trackedTurn;
        private static string _trackedGameId = string.Empty;
        // Only an explicit hold binds the UI path to a load. Polling a newly
        // opened copy of the same save must not transfer the old reservation.
        private static string _resolvedReadyLoad = string.Empty;

        private static readonly HashSet<int> LlmEmpires = new HashSet<int>();
        private static readonly HashSet<int> AuthorizedEndTurnEmpires = new HashSet<int>();
        private static readonly Dictionary<int, long> BlockedReadyCounts = new Dictionary<int, long>();
        private static readonly Dictionary<int, long> SuppressedBrainCounts = new Dictionary<int, long>();

        public static bool Enabled
        {
            get { lock (BarrierLock) return _enabled; }
        }

        // Do not briefly re-enable a native player before returning to the menu.
        // Called only on sandbox shutdown after invalidating the old load.
        internal static void CloseScenario()
        {
            lock (BarrierLock)
            {
                _enabled=false;
                _enableTacticalBattles=false;
                _tacticalLoad=string.Empty;
                _manualBattles=false;
                _trackedGameId=string.Empty;
                _resolvedReadyLoad=string.Empty;
                _trackedTurn = null;
                LlmEmpires.Clear();
                AuthorizedEndTurnEmpires.Clear();
                BlockedReadyCounts.Clear();
                SuppressedBrainCounts.Clear();
            }
            BattlePinRetention.Reset();
        }

        public static void OnTurnObserved(int turn)
        {
            if (turn < 0) return;
            string gameId = SnapshotSyncHook.CacheKey;

            lock (BarrierLock)
            {
                bool gameChanged = !string.IsNullOrEmpty(gameId) &&
                                   !string.Equals(gameId, _trackedGameId, StringComparison.Ordinal);

                if (gameChanged)
                {
                    _trackedGameId = gameId;
                    _trackedTurn = turn;
                    AuthorizedEndTurnEmpires.Clear();
                    BlockedReadyCounts.Clear();
                    SuppressedBrainCounts.Clear();
                    return;
                }

                if (!_trackedTurn.HasValue || turn != _trackedTurn.Value)
                {
                    _trackedTurn = turn;
                    AuthorizedEndTurnEmpires.Clear();
                }
            }
        }

        private static void SyncTurnLocked(string gameId)
        {
            var gameSnap = string.IsNullOrEmpty(gameId) ? null : AISnapshots.Game;
            if (!string.Equals(gameId, _trackedGameId, StringComparison.Ordinal))
            {
                _trackedGameId = gameId;
                _trackedTurn = gameSnap != null ? (int?)gameSnap.Turn : null;
                AuthorizedEndTurnEmpires.Clear();
                BlockedReadyCounts.Clear();
                SuppressedBrainCounts.Clear();
                return;
            }

            if (gameSnap != null && (!_trackedTurn.HasValue || gameSnap.Turn != _trackedTurn.Value))
            {
                _trackedTurn = gameSnap.Turn;
                AuthorizedEndTurnEmpires.Clear();
            }
        }

        public static TurnBarrierConfigDto GetConfig()
        {
            lock (BarrierLock)
            {
                var list = new List<int>(LlmEmpires);
                list.Sort();
                return new TurnBarrierConfigDto
                {
                    Enabled = _enabled,
                    LlmControlledEmpireIndices = list,
                    HoldTurnUntilLlmReady = _holdTurnUntilLlmReady,
                    SuppressNativeAiBrainOnLlmEmpires = _suppressNativeAiBrain,
                    EnableTacticalBattles = _enableTacticalBattles,
                    RequireManualBattles = _manualBattles
                };
            }
        }

        public static TurnBarrierStatusDto ApplyConfig(TurnBarrierConfigUpdateRequest req)
        {
            List<int> llmListCopy;
            bool isEnabled;
            string gameId = SnapshotSyncHook.CacheKey;

            lock (BarrierLock)
            {
                SyncTurnLocked(gameId);
                if (req==null || req.AutoDelegateActiveBattlesOnEndTurn==true)
                    throw new PlayerInputError("Only explicit battle commands can change a player's battle control.");
                if (req.LlmControlledEmpireIndices != null &&
                    (req.LlmControlledEmpireIndices.Distinct().Count()!=req.LlmControlledEmpireIndices.Count ||
                    req.LlmControlledEmpireIndices.Any(i=>!SpectatorController.SeatList().Contains(i))))
                    throw new PlayerInputError("Supply distinct, active player indices.");
                if (!_enabled && req.Enabled==true && (req.LlmControlledEmpireIndices==null ||
                    req.LlmControlledEmpireIndices.Count==0 || !req.HoldTurnUntilLlmReady.HasValue ||
                    !req.SuppressNativeAiBrainOnLlmEmpires.HasValue))
                    throw new PlayerInputError("Enabling a barrier requires explicit seats, turn hold and native AI settings.");
                if (req.EnableTacticalBattles==true && (!PlayerBattleInput.Ready || !(req.Enabled??_enabled)) ||
                    req.RequireManualBattles==true && !(req.EnableTacticalBattles??_enableTacticalBattles))
                    throw new PlayerInputError("Requested battle controls are unavailable in this session.");
                {
                    if (req.Enabled.HasValue)
                        _enabled = req.Enabled.Value;
                    if (req.HoldTurnUntilLlmReady.HasValue)
                        _holdTurnUntilLlmReady = req.HoldTurnUntilLlmReady.Value;
                    if (req.SuppressNativeAiBrainOnLlmEmpires.HasValue)
                        _suppressNativeAiBrain = req.SuppressNativeAiBrainOnLlmEmpires.Value;
                    if (req.EnableTacticalBattles.HasValue)
                        _enableTacticalBattles = req.EnableTacticalBattles.Value && PlayerBattleInput.Ready;
                    if (!_enabled) _enableTacticalBattles = false;
                    if (req.RequireManualBattles.HasValue)_manualBattles=req.RequireManualBattles.Value;
                    if (!_enableTacticalBattles)_manualBattles=false;
                    _tacticalLoad = _enableTacticalBattles ? _trackedGameId : string.Empty;
                    _resolvedReadyLoad = _enabled && _holdTurnUntilLlmReady ? _trackedGameId : string.Empty;
                    if (req.LlmControlledEmpireIndices != null)
                    {
                        LlmEmpires.Clear();
                        for (int i = 0; i < req.LlmControlledEmpireIndices.Count; i++)
                        {
                            LlmEmpires.Add(req.LlmControlledEmpireIndices[i]);
                        }
                    }
                }

                isEnabled = _enabled;
                llmListCopy = new List<int>(LlmEmpires);
                llmListCopy.Sort();
            }

            if (!isEnabled) ScenarioPreparation.OnRelease();
            else ScenarioPreparation.ReadOperatorStop();
            if (isEnabled && llmListCopy.Count > 0)
            {
                Plugin.EnqueueMainThread(() => EnsureEngineAiBindingsForLlmEmpires(llmListCopy));
            }

            Plugin.Log?.LogInfo($"[TurnBarrier] Config updated: Enabled={isEnabled}, Empires=[{string.Join(",", llmListCopy)}], Hold={_holdTurnUntilLlmReady}, SuppressAI={_suppressNativeAiBrain}");
            return GetStatus();
        }

        private static void EnsureEngineAiBindingsForLlmEmpires(List<int> llmIndices)
        {
            try
            {
                if (!SandboxManager.IsStarted)
                    return;

                Preferences.ControlledByHumanBindingAfterStartup = ControlledByHumanBinding.ActivateAIOnAllEmpires;
                SandboxAccess.SetControlledByHumanStateBinding(ControlledByHumanBinding.ActivateAIOnAllEmpires);

                for (int i = 0; i < llmIndices.Count; i++)
                {
                    SandboxAccess.SetControlledByHuman(llmIndices[i], false);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[TurnBarrier] EnsureEngineAiBindings warning: {ex.Message}");
            }
        }

        public static bool IsLlmControlled(int empireIndex)
        {
            lock (BarrierLock)
            {
                return _enabled && LlmEmpires.Contains(empireIndex);
            }
        }

        public static bool ShouldSuppressAiBrain(int empireIndex)
        {
            string gameId = SnapshotSyncHook.CacheKey;
            lock (BarrierLock)
            {
                SyncTurnLocked(gameId);
                if (!_enabled || !_suppressNativeAiBrain || !LlmEmpires.Contains(empireIndex))
                    return false;

                SuppressedBrainCounts.TryGetValue(empireIndex, out long c);
                SuppressedBrainCounts[empireIndex] = c + 1;
                return true;
            }
        }

        public static bool ShouldBlockOrderEmpireReady(int empireIndex)
        {
            string gameId = SnapshotSyncHook.CacheKey;
            lock (BarrierLock)
            {
                SyncTurnLocked(gameId);
                if (!_enabled || !_holdTurnUntilLlmReady || !LlmEmpires.Contains(empireIndex))
                    return false;

                CountBlockedReadyLocked(empireIndex);
                return true;
            }
        }

        private static void CountBlockedReadyLocked(int empireIndex)
        {
            BlockedReadyCounts.TryGetValue(empireIndex, out long c);
            BlockedReadyCounts[empireIndex] = c + 1;
        }

        // Only the exact OrderEmpireReady submitted by the authenticated seat may pass
        // a held barrier. A failed or late ticket does not authorize a replacement.
        [ThreadStatic] private static Order inFlightPlayerOrder;
        internal static void BeginPlayerOrder(Order order) => inFlightPlayerOrder=order;
        internal static void EndPlayerOrder() => inFlightPlayerOrder=null;

        internal static void RecordAcceptedReady(int seat, int turn, string game)
        {
            string gameId = SnapshotSyncHook.CacheKey;
            lock (BarrierLock)
            {
                SyncTurnLocked(gameId);
                if (!string.IsNullOrEmpty(game) && _trackedGameId==game && _trackedTurn.HasValue && _trackedTurn.Value==turn)
                    AuthorizedEndTurnEmpires.Add(seat);
            }
        }

        public static TurnBarrierStatusDto GetStatus()
        {
            string gameId = SnapshotSyncHook.CacheKey;
            var scope = SnapshotSyncHook.ObservedBattleScope;

            bool enabledCopy;
            int trackedTurnCopy;
            string trackedGameIdCopy;
            bool tacticalWaitEnabledCopy;
            TurnBarrierConfigDto configCopy;
            HashSet<int> llmEmpiresCopy;
            HashSet<int> authorizedCopy;
            Dictionary<int, long> blockedCopy;
            Dictionary<int, long> suppressedCopy;

            lock (BarrierLock)
            {
                SyncTurnLocked(gameId);
                enabledCopy = _enabled;
                trackedTurnCopy = _trackedTurn.HasValue ? _trackedTurn.Value : -1;
                trackedGameIdCopy = _trackedGameId;
                tacticalWaitEnabledCopy = TacticalWaitEnabledLocked(scope, trackedTurnCopy);
                var list = new List<int>(LlmEmpires);
                list.Sort();
                configCopy = new TurnBarrierConfigDto
                {
                    Enabled = _enabled,
                    LlmControlledEmpireIndices = list,
                    HoldTurnUntilLlmReady = _holdTurnUntilLlmReady,
                    SuppressNativeAiBrainOnLlmEmpires = _suppressNativeAiBrain,
                    EnableTacticalBattles = _enableTacticalBattles,
                    RequireManualBattles = _manualBattles
                };
                llmEmpiresCopy = new HashSet<int>(LlmEmpires);
                authorizedCopy = new HashSet<int>(AuthorizedEndTurnEmpires);
                blockedCopy = new Dictionary<int, long>(BlockedReadyCounts);
                suppressedCopy = new Dictionary<int, long>(SuppressedBrainCounts);
            }

            // Acquire apiMutex non-blockingly with fast bounded retries (~200ms max) strictly AFTER
            // releasing BarrierLock so /health never deadlocks on heavy captures and transient contention
            // does not surface as an indistinguishable empty 200 OK payload.
            int? turn = null;
            int? sandboxFrame = null;
            bool current = false;
            bool snapshotReadable = false;
            string snapshotUnavailableReason = null;
            bool allLlmReady = true;
            int llmAliveCount = 0;
            var empires = new List<TurnBarrierEmpireStateDto>();

            const int MaxMutexAttempts = 4;
            const int MutexWaitMs = 45;
            const int MutexRetryDelayMs = 10;

            if (string.IsNullOrEmpty(trackedGameIdCopy))
            {
                snapshotUnavailableReason = "NoTrackedGame";
            }
            else
            {
                for (int attempt = 0; attempt < MaxMutexAttempts; attempt++)
                {
                    object apiMutex = SandboxAccess.GetAiApiMutex();
                    bool mutexTaken = false;
                    try
                    {
                        if (apiMutex == null)
                        {
                            snapshotUnavailableReason = "AiApiMutexUnavailable";
                        }
                        else
                        {
                            Monitor.TryEnter(apiMutex, MutexWaitMs, ref mutexTaken);
                            if (!mutexTaken)
                            {
                                snapshotUnavailableReason = "AiApiMutexBusy";
                            }
                            else if (!ReferenceEquals(apiMutex, SandboxAccess.GetAiApiMutex()))
                            {
                                snapshotUnavailableReason = "AiApiMutexChanged";
                            }
                            else
                            {
                                var gameSnap = AISnapshots.Game;
                                if (gameSnap == null)
                                {
                                    snapshotUnavailableReason = "AiGameSnapshotNull";
                                }
                                else
                                {
                                    turn = gameSnap.Turn;
                                    bool scopeLive = scope != null && !scope.Closed;
                                    bool scopeMatches = scopeLive && string.Equals(scope.CacheKey, trackedGameIdCopy, StringComparison.Ordinal);
                                    bool turnMatches = turn == trackedTurnCopy;
                                    bool stableSnap = ReferenceEquals(gameSnap, AISnapshots.Game);
                                    current = scopeMatches && turnMatches && stableSnap;
                                    if (current)
                                        sandboxFrame = gameSnap.SandboxFrame;

                                    if (gameSnap.MajorEmpires == null)
                                    {
                                        snapshotUnavailableReason = "MajorEmpiresNull";
                                    }
                                    else
                                    {
                                        for (int i = 0; i < gameSnap.MajorEmpires.Length; i++)
                                        {
                                            var me = gameSnap.MajorEmpires[i];
                                            if (me == null) continue;
                                            int idx = me.EmpireIndex;

                                            bool isLlm = enabledCopy && llmEmpiresCopy.Contains(idx);
                                            bool hasSubmitted = authorizedCopy.Contains(idx);
                                            bool hasL1Flags = EndGameL1Scoreboard.TryReadEmpireTurnFlags(idx, out var l1Flags);
                                            bool? isEngineReady = hasL1Flags ? l1Flags.IsReady : null;
                                            bool? isLockedByMandatories = hasL1Flags ? l1Flags.IsLockedByMandatories : null;
                                            if (!isEngineReady.HasValue || !isLockedByMandatories.HasValue)
                                            {
                                                var uiGameData = UISnapshots.GameSnapshot?.PresentationData;
                                                var native = CompleteHumanStateExtractor.TryGetEmpireInfo(uiGameData, idx);
                                                if (!isEngineReady.HasValue) isEngineReady = native?.IsReady;
                                                if (!isLockedByMandatories.HasValue) isLockedByMandatories = native?.IsLockedByMandatories;
                                            }

                                            if (isLlm && me.IsAlive)
                                            {
                                                llmAliveCount++;
                                                if (!hasSubmitted) allLlmReady = false;
                                            }

                                            blockedCopy.TryGetValue(idx, out long blockedCnt);
                                            suppressedCopy.TryGetValue(idx, out long suppressedCnt);

                                            empires.Add(new TurnBarrierEmpireStateDto
                                            {
                                                EmpireIndex = idx,
                                                EmpireName = me.EmpireName,
                                                IsAlive = me.IsAlive,
                                                IsLlmControlled = isLlm,
                                                HasSubmittedEndTurnForCurrentTurn = hasSubmitted,
                                                IsEngineReady = isEngineReady,
                                                IsLockedByMandatories = isLockedByMandatories,
                                                BlockedOrderEmpireReadyCount = blockedCnt,
                                                SuppressedAiBrainRunCount = suppressedCnt
                                            });
                                        }

                                        if (current)
                                        {
                                            snapshotReadable = true;
                                            snapshotUnavailableReason = null;
                                        }
                                        else if (!scopeLive)
                                        {
                                            snapshotUnavailableReason = "BattleScopeClosed";
                                        }
                                        else if (!scopeMatches)
                                        {
                                            snapshotUnavailableReason = "GameScopeMismatch";
                                        }
                                        else if (!turnMatches)
                                        {
                                            snapshotUnavailableReason = "TrackedTurnMismatch";
                                        }
                                        else
                                        {
                                            snapshotUnavailableReason = "SnapshotSuperseded";
                                        }
                                    }
                                    break;
                                }
                            }
                        }
                    }
                    finally
                    {
                        if (mutexTaken)
                            Monitor.Exit(apiMutex);
                    }

                    if (attempt + 1 < MaxMutexAttempts)
                        Thread.Sleep(MutexRetryDelayMs);
                }
            }

            var status = new TurnBarrierStatusDto
            {
                GameId = current ? scope.GameId : null,
                LoadId = current ? scope.LoadId : null,
                SandboxFrame = sandboxFrame,
                Turn = turn,
                BarrierEnabled = enabledCopy,
                SnapshotReadable = snapshotReadable,
                SnapshotUnavailableReason = snapshotUnavailableReason,
                ManualBattleWait = current
                    ? HumankindLLMBridge.ManualBattleWait.Status(scope, trackedTurnCopy, tacticalWaitEnabledCopy)
                    : null,
                Config = configCopy,
                AllLlmEmpiresReady = llmAliveCount > 0 && allLlmReady,
                PreArmProof = ScenarioPreparation.GetPreArmProof()
            };
            status.Empires.AddRange(empires);
            return status;
        }

        [HarmonyPatch(typeof(AIPlayer), "Run")]
        internal static class Patch_AIPlayer_Run
        {
            static bool Prefix(Amplitude.Mercury.Interop.AI.Entities.Empire ___controlledEmpire)
            {
                if (___controlledEmpire != null &&
                    (ShouldSuppressAiBrain(___controlledEmpire.EmpireIndex) ||
                     ScenarioPreparation.TryInterceptPreArmAiRun(___controlledEmpire.EmpireIndex)))
                {
                    return false;
                }
                return true;
            }
        }

        [HarmonyPatch(typeof(SandboxManager), "PostOrder", new[] { typeof(Order), typeof(int) })]
        internal static class Patch_SandboxManager_PostOrder
        {
            static bool Prefix(Order order, int empireIndex)
            {
                if (order is OrderEmpireReady && !ReferenceEquals(order,inFlightPlayerOrder) &&
                    (ShouldBlockOrderEmpireReady(empireIndex) || ScenarioPreparation.TryInterceptPreArmOrder(empireIndex, true)))
                {
                    return false;
                }
                if (!(order is OrderEmpireReady) && !ReferenceEquals(order,inFlightPlayerOrder))
                    ScenarioPreparation.TryInterceptPreArmOrder(empireIndex, false);
                return true;
            }
        }

        [HarmonyPatch(typeof(SandboxManager), "PostAndTrackOrder", new[] { typeof(Order), typeof(int) })]
        internal static class Patch_SandboxManager_PostAndTrackOrder
        {
            // The native AI controller checks IsReadyOrderTicket for null before use.
            // Suppress its premature request, without posting a substitute to the sandbox.
            static bool Prefix(Order order, int empireIndex)
            {
                if (order is OrderEmpireReady && !ReferenceEquals(order,inFlightPlayerOrder) &&
                    (ShouldBlockOrderEmpireReady(empireIndex) || ScenarioPreparation.TryInterceptPreArmOrder(empireIndex, true)))
                    return false;
                if (!(order is OrderEmpireReady) && !ReferenceEquals(order,inFlightPlayerOrder))
                    ScenarioPreparation.TryInterceptPreArmOrder(empireIndex, false);
                return true;
            }
        }
    }
}
