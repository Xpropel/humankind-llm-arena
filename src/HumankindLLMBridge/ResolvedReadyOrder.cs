using System;
using System.Reflection;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Sandbox;
using HarmonyLib;
using HumankindArena.PlayerScope;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class LlmTurnBarrierController
    {
        // The one-argument manager overload resolves its local target inside the
        // controller. It never calls the two-argument manager overload. Inspect
        // the resolved argument before enqueue, without reading the UI cursor.
        [HarmonyPatch]
        internal static class ResolvedReadyOrder
        {
            private static MethodBase TargetMethod()
            {
                var controller=typeof(SandboxManager).Assembly.GetType(
                    "Amplitude.Mercury.Sandbox.PostOrderController",true);
                var method=controller.GetMethod("PostOrder",
                    BindingFlags.DeclaredOnly|BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,
                    null,new[]{typeof(Order),typeof(int)},null);
                if (method==null || method.IsGenericMethod || method.ReturnType!=typeof(void))
                    throw new MissingMethodException("Missing native resolved order target.");
                return method;
            }

            private static bool Prefix(Order __0,int __1)
            {
                if (!(__0 is OrderEmpireReady) || ReferenceEquals(__0,inFlightPlayerOrder))return true;
                lock (BarrierLock)
                {
                    if (!_enabled || !_holdTurnUntilLlmReady || !LlmEmpires.Contains(__1) ||
                        SnapshotSyncHook.Closing || !SandboxManager.IsStarted)return true;
                    var scope=SnapshotSyncHook.ObservedBattleScope;
                    var game=AISnapshots.Game;
                    var roster=game?.MajorEmpires;
                    if (scope==null || roster==null || game.Turn<0 || __1<0 || __1>=roster.Length)return true;
                    int? livingSeat=null;
                    foreach(var empire in roster)
                    {
                        if (empire==null || empire.EmpireIndex!=__1)continue;
                        if (!empire.IsAlive || livingSeat.HasValue)return true;
                        livingSeat=empire.EmpireIndex;
                    }
                    if (!ReadyOrderScope.Blocks<OrderEmpireReady>(__0,inFlightPlayerOrder,__1,livingSeat,
                        LlmEmpires,_enabled,_holdTurnUntilLlmReady,SpectatorController.AllAiAutoPlay,
                        scope,_resolvedReadyLoad,SandboxAccess.GameId) ||
                        !ReferenceEquals(game,AISnapshots.Game) || !ReferenceEquals(scope,SnapshotSyncHook.ObservedBattleScope))
                        return true;
                    CountBlockedReadyLocked(__1);
                    return false;
                }
            }
        }
    }
}
