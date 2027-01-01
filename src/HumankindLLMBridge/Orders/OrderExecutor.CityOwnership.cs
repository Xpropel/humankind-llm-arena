using System;
using System.Collections.Generic;
using System.Threading;
using HumankindArena.PlayerScope;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        private static bool ProtectedCityThread() => insideOrderCheck || MainThreadWork.IsInsideDispatchedWork ||
            MainThreadWork.IsOnMainThread || SnapshotSyncHook.IsOnSandboxSyncThread;

        // The caller still owns the original monitor and its finally block.
        // The final check is local to that critical section, before posting is possible.
        private static bool TryExtendCityRead(object mutex,MatchSnapshotLifetime scope,int empireIndex,
            string actionId,string actionType,Dictionary<string,string> p,ref bool taken,out Func<bool> finish)
        {
            finish=null;
            if (!CityOwnershipWait.Candidate(actionType,p))return false;
            var command=activeCommand;
            // MatchesLoad can advance the lifetime and clear caches. Only observe
            // the pinned lifetime here, including after taking the lock.
            bool Current() => command!=null && ReferenceEquals(command,activeCommand) &&
                command.SingleOrderClock!=null && ReferenceEquals(command.SingleOrderClock,BridgeHttpServer.ActiveOrderClock) &&
                !ProtectedCityThread() && !command.Posted && !command.EnteredPost &&
                command.Viewer==empireIndex && command.Id==actionId && command.Type==actionType &&
                command.Turn>=0 && !SnapshotSyncHook.Closing && scope!=null && ReferenceEquals(scope,SnapshotSyncHook.ObservedScope) &&
                scope.LoadId==command.Load && scope.Matches(SandboxAccess.GameId) && AISnapshots.Game?.Turn==command.Turn;
            if (!CityOwnershipWait.Extend(mutex,SandboxAccess.GetAiApiMutex,Current,
                ()=>command.SingleOrderClock.ElapsedMilliseconds,Monitor.TryEnter,ref taken))return false;

            var game=AISnapshots.Game;
            if (game==null) return false;
            var roster=game.MajorEmpires;
            int frame=game.SandboxFrame;
            if (frame<0 || game.Turn!=command.Turn ||
                ManualReadyCheck.Life(roster,empireIndex,e=>e.EmpireIndex,e=>e.IsAlive)!=null)return false;
            finish=()=>Current() && ReferenceEquals(game,AISnapshots.Game) &&
                ReferenceEquals(mutex,SandboxAccess.GetAiApiMutex()) && ReferenceEquals(roster,game.MajorEmpires) &&
                game.SandboxFrame==frame && command.SingleOrderClock.ElapsedMilliseconds<CityOwnershipWait.BudgetMs;
            command.ExtendedCityLife=FinalCityLifeReview(scope,empireIndex,command.Turn);
            return true;
        }

        // Only the immutable seat, turn and load lifetime cross the worker boundary.
        // The caller runs this last under its existing city selection lock. A later
        // frame and a replacement roster are valid if this fresh reading is stable.
        private static Func<bool> FinalCityLifeReview(MatchSnapshotLifetime scope,int seat,int turn)
        {
            bool Bound() => !SnapshotSyncHook.Closing && ReferenceEquals(scope,SnapshotSyncHook.ObservedScope) &&
                scope.Matches(SandboxAccess.GameId);
            bool Refuse(string reason)
            {
                checkIssue=reason;
                return false;
            }
            return () =>
            {
                var mutex=SandboxAccess.GetAiApiMutex();
                if (mutex==null || !Monitor.IsEntered(mutex) || !Bound())return Refuse("SnapshotUnavailable");
                var game=AISnapshots.Game;
                if (game==null || game.Turn!=turn || game.SandboxFrame<0)return Refuse("SnapshotUnavailable");
                int frame=game.SandboxFrame;
                var roster=game.MajorEmpires;
                string issue=ManualReadyCheck.Life(roster,seat,e=>e.EmpireIndex,e=>e.IsAlive);
                if (!ReferenceEquals(game,AISnapshots.Game) || game.Turn!=turn || game.SandboxFrame!=frame ||
                    !ReferenceEquals(roster,game.MajorEmpires) || !ReferenceEquals(mutex,SandboxAccess.GetAiApiMutex()) ||
                    !Bound())return Refuse("SnapshotUnavailable");
                return issue==null || Refuse(issue);
            };
        }
    }
}
