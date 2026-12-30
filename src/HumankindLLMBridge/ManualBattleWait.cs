using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading;
using Amplitude.Mercury.Sandbox;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindLLMBridge
{
    internal static partial class LlmTurnBarrierController
    {
        // No simulation-thread lock nesting. A contested or stale read cannot
        // create or extend a wait. Only a successful end_turn for this load
        // qualifies a seat for a later tactical battle input wait.
        internal static bool ReservedTacticalWait(MatchSnapshotLifetime scope,int turn,int seat)
        {
            if (scope==null || turn<0 || !Monitor.TryEnter(BarrierLock))return false;
            try
            {
                return !scope.Closed && _trackedTurn==turn && _tacticalLoad==scope.CacheKey &&
                    ReserveBattleInputLocked(seat) && AuthorizedEndTurnEmpires.Contains(seat);
            }
            finally { Monitor.Exit(BarrierLock); }
        }

        internal static int[] AcceptedTacticalSeats(MatchSnapshotLifetime scope,int turn)
        {
            if (scope==null || turn<0 || !Monitor.TryEnter(BarrierLock))return Array.Empty<int>();
            try
            {
                if (scope.Closed || _trackedTurn!=turn || !_enableTacticalBattles || _tacticalLoad!=scope.CacheKey)
                    return Array.Empty<int>();
                return AuthorizedEndTurnEmpires.Where(ReserveBattleInputLocked).ToArray();
            }
            finally { Monitor.Exit(BarrierLock); }
        }

        private static bool TacticalWaitEnabledLocked(MatchSnapshotLifetime scope,int turn)
        {
            return scope!=null && turn>=0 && !scope.Closed && _trackedTurn==turn && _enableTacticalBattles &&
                _tacticalLoad==scope.CacheKey && LlmEmpires.Any(ReserveBattleInputLocked);
        }

        internal static bool TacticalWaitEnabled(MatchSnapshotLifetime scope,int turn)
        {
            if (scope==null || turn<0 || !Monitor.TryEnter(BarrierLock))return false;
            try
            {
                return TacticalWaitEnabledLocked(scope,turn);
            }
            finally { Monitor.Exit(BarrierLock); }
        }

        internal static bool ReservedManualInput(MatchSnapshotLifetime scope,int turn,int seat)
        {
            if (scope==null || turn<0 || !Monitor.TryEnter(BarrierLock))return false;
            try
            {
                return !scope.Closed && _trackedTurn==turn && _manualBattles && _tacticalLoad==scope.CacheKey &&
                    ReserveBattleInputLocked(seat) && AuthorizedEndTurnEmpires.Contains(seat);
            }
            finally { Monitor.Exit(BarrierLock); }
        }

        internal static int[] AcceptedManualSeats(MatchSnapshotLifetime scope,int turn)
        {
            if (scope==null || turn<0 || !Monitor.TryEnter(BarrierLock))return Array.Empty<int>();
            try
            {
                if (scope.Closed || _trackedTurn!=turn || !_manualBattles || _tacticalLoad!=scope.CacheKey)
                    return Array.Empty<int>();
                return AuthorizedEndTurnEmpires.Where(ReserveBattleInputLocked).ToArray();
            }
            finally { Monitor.Exit(BarrierLock); }
        }

        internal static bool ManualWaitEnabled(MatchSnapshotLifetime scope,int turn)
        {
            if (scope==null || turn<0 || !Monitor.TryEnter(BarrierLock))return false;
            try
            {
                return !scope.Closed && _trackedTurn==turn && _manualBattles && _tacticalLoad==scope.CacheKey &&
                    LlmEmpires.Any(ReserveBattleInputLocked);
            }
            finally { Monitor.Exit(BarrierLock); }
        }
    }

    // The original UI sets a mandatory lock through a desktop-only order.
    // Reuse the game's existing human wait branch solely for verified live
    // participant input. Never write player flags, clocks, orders or outcomes.
    [HarmonyPatch("Amplitude.Mercury.Sandbox.SandboxState_TurnFinish, Amplitude.Mercury.Firstpass",
        "RefreshSandboxImpatience")]
    internal static partial class ManualBattleWait
    {
        private static readonly object JournalsLock = new object();
        private static readonly ConditionalWeakTable<MatchSnapshotLifetime,ManualBattleWaitJournal> Journals =
            new ConditionalWeakTable<MatchSnapshotLifetime,ManualBattleWaitJournal>();

        private static ManualBattleWaitJournal GetOrCreateJournal(MatchSnapshotLifetime scope)
        {
            lock (JournalsLock)
                return Journals.GetOrCreateValue(scope);
        }
        private static readonly FieldInfo SandboxInstance=AccessTools.Field(typeof(SandboxManager),"Sandbox");
        private static readonly Type SandboxType=AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly PropertyInfo Turn=AccessTools.Property(SandboxType,"Turn");
        private static readonly PropertyInfo CurrentState=AccessTools.Property(SandboxType,"CurrentStateName");
        private static readonly Type Empire=AccessTools.TypeByName("Amplitude.Mercury.Simulation.Empire");
        private static readonly FieldInfo Index=AccessTools.Field(Empire,"Index");
        private static readonly FieldInfo Alive=AccessTools.Field(Empire,"IsAlive");
        private static readonly PropertyInfo Human=AccessTools.Property(Empire,"IsControlledByHuman");
        private static readonly PropertyInfo Ready=AccessTools.Property(Empire,"IsReady");
        private static volatile bool bound;
        [ThreadStatic] private static MatchSnapshotLifetime checking;
        [ThreadStatic] private static int checkingTurn;
        [ThreadStatic] private static bool waited;
        [ThreadStatic] private static bool failed;

        internal static ManualBattleWaitStatusDto Status(MatchSnapshotLifetime scope,int trackedTurn,bool tacticalWaitEnabled) =>
            GetOrCreateJournal(scope).Read(bound,tacticalWaitEnabled,trackedTurn);

        internal static ManualBattleWaitStatusDto Status(MatchSnapshotLifetime scope,int turn) =>
            Status(scope,turn,LlmTurnBarrierController.TacticalWaitEnabled(scope,turn));

        private static bool Context(out MatchSnapshotLifetime scope,out int turn)
        {
            scope=SnapshotSyncHook.ObservedBattleScope;
            turn=-1;
            if (SnapshotSyncHook.Closing || scope==null || !scope.Matches(SandboxAccess.GameId))return false;
            object sandbox=SandboxInstance?.GetValue(null);
            if (sandbox==null || !(Turn?.GetValue(sandbox,null) is int live) || live<0 ||
                CurrentState?.GetValue(sandbox,null) as string!="SandboxState_TurnFinish")return false;
            turn=live;
            return LlmTurnBarrierController.TacticalWaitEnabled(scope,turn);
        }

        private static void Prefix()
        {
            checking=null;
            failed=false;
            waited=false;
            try
            {
                if (bound && Context(out var scope,out int turn))
                {
                    checking=scope;
                    checkingTurn=turn;
                }
            }
            catch (Exception) { checking=null; }
        }

        // Called inside the original loop after its own alive test. Inspects live
        // Sandbox.BattleRepository.Battles directly for this seat (read-only, zero
        // DTO output, zero FoW leakage) so TurnFinish never races a stale snapshot.
        private static bool AwaitingDecision(object empire)
        {
            var scope=checking;
            if (scope==null || empire==null)return false;
            try
            {
                // In All-AI spectator mode, host Seat 0 keeps Simulation.Empire.IsControlledByHuman == true
                // even though AIController hands its brain off; ReservedTacticalWait already proves
                // AllAiAutoPlay && LlmEmpires.Contains(seat), so Seat 0 must receive symmetric wait protection.
                if (!(Index?.GetValue(empire) is int seat) || seat<0 ||
                    !LlmTurnBarrierController.ReservedTacticalWait(scope,checkingTurn,seat) ||
                    !ReferenceEquals(empire,SandboxAccess.TryGetSimMajorEmpire(seat)) ||
                    !object.Equals(Alive?.GetValue(empire),true) ||
                    !(Human?.GetValue(empire,null) is bool isHuman && (!isHuman || SpectatorController.AllAiAutoPlay)) ||
                    !object.Equals(Ready?.GetValue(empire,null),true))return false;
                if (!BattleReportL1Reader.WaitingForLiveParticipant(seat,empire,out bool readError))
                {
                    if (readError) failed=true;
                    return false;
                }
                if (!ReferenceEquals(scope,SnapshotSyncHook.ObservedBattleScope) || !scope.Matches(SandboxAccess.GameId) ||
                    !LlmTurnBarrierController.ReservedTacticalWait(scope,checkingTurn,seat))return false;
                waited=true;
                return true;
            }
            catch (Exception) { failed=true; }
            return false;
        }

        private static void Postfix()
        {
            var scope=checking;
            checking=null;
            if (scope==null || scope.Closed || scope!=SnapshotSyncHook.ObservedBattleScope)return;
            try { GetOrCreateJournal(scope).Observe(checkingTurn,waited,failed); }
            catch (Exception) { CaptureDiagnostics.Unavailable(); /* Diagnostics do not affect the simulation. */ }
        }

        // Refuse a changed game build or competing IL rewrite. Keep the original
        // human test, mandatory test, stopwatch operations and all original labels.
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions,ILGenerator generator)
        {
            bound=false;
            var code=instructions.ToList();
            var check=AccessTools.Method(typeof(ManualBattleWait),nameof(AwaitingDecision));
            int h;
            string issue;
            try { issue=ShapeIssue(code,check,out h); }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning("Manual battle wait binding unavailable. Inspection failed ("+ex.GetType().Name+"). Using native timing.");
                return code;
            }
            if (issue!=null || generator==null)
            {
                string shape=h<0?"":string.Join(" ",code.Skip(Math.Max(0,h-4)).Take(18).Select(i=>i.opcode.Name));
                Plugin.Log?.LogWarning("Manual battle wait binding unavailable. "+
                    (issue??"missing IL generator")+". Using native timing. "+shape);
                return code;
            }
            var nativeWait=generator.DefineLabel();
            code[h+5].labels.Add(nativeWait);
            code.InsertRange(h-1,new[]{new CodeInstruction(OpCodes.Ldloc_2),new CodeInstruction(OpCodes.Call,check),
                new CodeInstruction(OpCodes.Brtrue,nativeWait)});
            bound=true;
            Plugin.Log?.LogInfo($"Manual battle wait bound. Native branch {h+5}, shared skip {h+13} (original instruction indices).");
            return code;
        }

        internal static void Forced(object battle)
        {
            try
            {
                if (battle==null || !Context(out var scope,out int turn) ||
                    !(AccessTools.Field(battle.GetType(),"GUID")?.GetValue(battle) is
                        Amplitude.Mercury.Simulation.SimulationEntityGUID value) || (ulong)value==0)return;
                foreach(int seat in LlmTurnBarrierController.AcceptedTacticalSeats(scope,turn))
                {
                    if (!BattleReportL1Reader.IsLiveControlledParticipant(battle,seat))continue;
                    GetOrCreateJournal(scope).ObserveForcedRelease();
                    Plugin.Log?.LogWarning("Observed native compatibility release of a controlled participant battle.");
                    return;
                }
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); /* Observation only. */ }
        }
    }

    // An observed forced closure is not an ordinary battle result. Do not
    // suppress, replay, or reinterpret this engine method.
    [HarmonyPatch("Amplitude.Mercury.Simulation.Battle, Amplitude.Mercury.Firstpass","BackwardCompatibility_Release")]
    internal static class NativeBattleReleaseAudit
    {
        private static void Prefix(object __instance) => ManualBattleWait.Forced(__instance);
    }
}
