using System;
using System.Reflection;
using HarmonyLib;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    internal static partial class LlmTurnBarrierController
    {
        private static bool _enableTacticalBattles;
        private static bool _manualBattles;
        internal static bool IsManualBattleSeat(int viewer)
        {
            string cacheKey = SnapshotSyncHook.CacheKey;
            lock (BarrierLock) return _manualBattles && ReserveBattleInputLocked(viewer) &&
                _tacticalLoad==cacheKey;
        }
        private static string _tacticalLoad = string.Empty;

        private static bool ReserveBattleInputLocked(int seat)
        {
            return _enabled && _enableTacticalBattles && _suppressNativeAiBrain && _holdTurnUntilLlmReady &&
                   !string.IsNullOrEmpty(_tacticalLoad) && _tacticalLoad == _trackedGameId &&
                   SpectatorController.AllAiAutoPlay && LlmEmpires.Contains(seat);
        }

        internal static bool HasBattleInput(int viewer)
        {
            string cacheKey = SnapshotSyncHook.CacheKey;
            lock (BarrierLock)
                return ReserveBattleInputLocked(viewer) && _tacticalLoad == cacheKey;
        }

        // The game's strategic AI and native battle decisions run on different controllers.
        // Use the same local input flags as a player solely during the native tactical decision.
        // Forced AI control remains the engine's explicit per-battle delegation. Do not alter
        // the simulation's human count, battle clock, unit stats, phase or another seat's flags.
        [HarmonyPatch]
        internal static class TacticalInput
        {
            private static MethodBase TargetMethod() =>
                AccessTools.Method(AccessTools.TypeByName("Amplitude.Mercury.AI.Battle.BattleController"), "Run", Type.EmptyTypes);

            private static void Prefix(ref bool[] ___IsEmpireControlledByHuman, out bool[] __state)
            {
                __state = null;
                var original = ___IsEmpireControlledByHuman;
                if (original == null) return;
                string gameId = SnapshotSyncHook.CacheKey;
                lock (BarrierLock)
                {
                    if (!_enabled || !_enableTacticalBattles) return;
                    SyncTurnLocked(gameId);
                    bool[] copy = null;
                    foreach (int index in LlmEmpires)
                    {
                        if (index < 0 || index >= original.Length || original[index] || !ReserveBattleInputLocked(index)) continue;
                        if (copy == null) copy = (bool[])original.Clone();
                        copy[index] = true;
                    }
                    if (copy == null) return;
                    __state = original;
                    ___IsEmpireControlledByHuman = copy;
                }
            }

            private static void Finalizer(ref bool[] ___IsEmpireControlledByHuman, bool[] __state)
            {
                if (__state != null) ___IsEmpireControlledByHuman = __state;
            }
        }
    }
}
