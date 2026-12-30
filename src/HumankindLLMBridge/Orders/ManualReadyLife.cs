using System;
using System.Threading;
using Amplitude.Mercury.Sandbox;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class LlmTurnBarrierController
    {
        private static ReadyLifeMode ReadyModeLocked(int seat,int turn,string key)
        {
            // Keep the configured seat separate from the current load. A stale
            // reservation must not turn a manual command into an ordinary one.
            bool manualSeat=_manualBattles && _enabled && _enableTacticalBattles &&
                _holdTurnUntilLlmReady && _suppressNativeAiBrain && SpectatorController.AllAiAutoPlay &&
                LlmEmpires.Contains(seat);
            return ManualReadyCheck.Mode(manualSeat,ReserveBattleInputLocked(seat),turn,_trackedTurn,
                key,_resolvedReadyLoad,_tacticalLoad);
        }

        internal static ReadyLifeMode CaptureReadyMode(int seat,int turn,string key)
        {
            lock (BarrierLock)return ReadyModeLocked(seat,turn,key);
        }

        internal static ReadyLifeMode ReviewReadyMode(int seat,int turn,string key)
        {
            if (!Monitor.TryEnter(BarrierLock))return ReadyLifeMode.Busy;
            try { return ReadyModeLocked(seat,turn,key); }
            finally { Monitor.Exit(BarrierLock); }
        }
    }

    internal static partial class OrderExecutor
    {
        private static Func<bool> ReadyLifeReview(int seat,int turn,string key)
        {
            // Capture the request on its worker. Never look up the thread-local
            // command from Unity or carry a mutable empire across the mutex.
            var scope=SnapshotSyncHook.ObservedScope;
            string load=activeCommand?.Load;
            var request=LlmTurnBarrierController.CaptureReadyMode(seat,turn,key);

            bool Bound()
            {
                var mode=LlmTurnBarrierController.ReviewReadyMode(seat,turn,key);
                checkIssue=ManualReadyCheck.Gate(request,mode);
                return checkIssue==null;
            }

            bool LiveScope() => scope!=null && scope.CacheKey==key && scope.LoadId==load &&
                !SnapshotSyncHook.Closing && SandboxManager.IsStarted &&
                ReferenceEquals(scope,SnapshotSyncHook.ObservedScope) && scope.Matches(SandboxAccess.GameId);

            bool Living()
            {
                var game=AISnapshots.Game;
                if (game==null || game.Turn!=turn || game.SandboxFrame<0 || !LiveScope())
                    return CheckUnavailable();
                int frame=game.SandboxFrame;
                var roster=game.MajorEmpires;
                string issue=ManualReadyCheck.Life(roster,seat,e=>e.EmpireIndex,e=>e.IsAlive);
                if (!ReferenceEquals(game,AISnapshots.Game) || !ReferenceEquals(roster,game.MajorEmpires) ||
                    game.Turn!=turn || game.SandboxFrame!=frame || !LiveScope())return CheckUnavailable();
                checkIssue=issue;
                return issue==null;
            }

            // No nested barrier and snapshot locks. Busy reads yield through
            // the existing bounded dispatch window, always before BeginPlayerOrder.
            return () => insideOrderCheck && Bound() && (request==ReadyLifeMode.Ordinary ||
                (CityRead.Locked(Living) && Bound() && (LiveScope() || CheckUnavailable())));
        }
    }
}
