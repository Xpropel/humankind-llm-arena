using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    // Only inspected, read-only DepartmentOfBattles validators are bound.
    // Order values are local argument containers. No queue, ticket or transport is involved.
    internal static class OwnBattleEligibility
    {
        private static readonly Type MajorEmpireType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");
        private static readonly Type TargetToBattleType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.ISimulationTargetToBattle");
        private static readonly FieldInfo FiDepartmentOfBattles = MajorEmpireType != null
            ? AccessTools.Field(MajorEmpireType, "DepartmentOfBattles") : null;
        private static readonly FieldInfo FiDepartmentOfForeignAffairs = MajorEmpireType != null
            ? AccessTools.Field(MajorEmpireType, "DepartmentOfForeignAffairs") : null;
        private static readonly Type DepartmentOfBattlesType = FiDepartmentOfBattles?.FieldType;
        private static readonly Type DepartmentOfForeignAffairsType = FiDepartmentOfForeignAffairs?.FieldType;
        private static readonly MethodInfo MiValidateBattleCreation =
            DepartmentOfBattlesType != null && TargetToBattleType != null
                ? AccessTools.Method(DepartmentOfBattlesType, "ValidateBattleCreation",
                    new[] { typeof(OrderCreateBattle), TargetToBattleType.MakeByRefType(), TargetToBattleType.MakeByRefType() })
                : null;
        private static readonly MethodInfo MiHasAttackDiplomaticAbility =
            DepartmentOfForeignAffairsType != null && TargetToBattleType != null
                ? AccessTools.Method(DepartmentOfForeignAffairsType, "HasAttackDiplomaticAbility", new[] { TargetToBattleType })
                : null;
        private static readonly ConcurrentDictionary<string, MethodInfo> ValidatorCache =
            new ConcurrentDictionary<string, MethodInfo>(StringComparer.Ordinal);
        private const int OptionalProbeTimeoutMs = 1500;
        private static readonly long OptionalProbeCooldownTicks = (long)(Stopwatch.Frequency * 1.5);
        private static readonly long OptionalProbeTimeoutThresholdMs = OptionalProbeTimeoutMs - 100;
        private static MatchSnapshotLifetime _cooldownScope;
        private static long _lastOptionalProbeTimeoutTicks;
        private struct ButtonProbe
        {
            public readonly string Method;
            public readonly object Input;
            public readonly Action<bool?> Assign;

            public ButtonProbe(string method, object input, Action<bool?> assign)
            {
                Method = method;
                Input = input;
                Assign = assign;
            }
        }

        internal static void ReadButtons(int me, ulong battle, BattleViewerTurnDto turn)
        {
            if (turn == null || turn.OwnContenderVerified != true || me < 0 || battle == 0 || turn.EmpireIndex != me) return;
            var id = new SimulationEntityGUID(battle);
            var probes = new System.Collections.Generic.List<ButtonProbe>(7);
            // These validators only inspect the requested battle and contender. Echo
            // the contender's own observed setting, never a synthetic enabled/disabled value.
            if (turn.ForceAIControl is bool forced)
                probes.Add(new ButtonProbe("ValidateOrderBattleSetForcedAIControl",
                    new OrderBattleSetForcedAIControl(id, me, forced), v => turn.CanSetAiControlNow = v));
            if (turn.AutoDeploy is bool deploy)
                probes.Add(new ButtonProbe("ValidateOrderBattleSetAutoDeploy",
                    new OrderBattleSetAutoDeploy(id, me, deploy), v => turn.CanSetAutoDeployNow = v));
            probes.Add(new ButtonProbe("ValidateOrderBattleConfirmation",
                new OrderBattleConfirmation(id, me), v => turn.CanConfirmNow = v));
            probes.Add(new ButtonProbe("ValidateOrderBattleSetInstantResolve",
                new OrderBattleSetInstantResolve(id, me), v => turn.CanRequestInstantResolveNow = v));
            if (turn.BattleState == BattleState.Result.ToString() || turn.BattleState == BattleState.ResultAcknowledge.ToString())
            {
                probes.Add(new ButtonProbe("ValidateOrderBattleResultAcknowledge",
                    new OrderBattleResultAcknowledge(id, me), v => turn.CanAcknowledgeResultNow = v));
                // Eligibility is a distinct game reading. Do not overwrite it
                // when the presentation controller will consume the result.
                turn.NativeResultPresentationActive = RenderModeController.NativeBattleResultPresentation();
            }
            if (turn.BattleState == BattleState.Siege.ToString())
            {
                probes.Add(new ButtonProbe("ValidateOrderBattleContinueSiege",
                    new OrderBattleContinueSiege { BattleGUID = id, EmpireIndex = me }, v => turn.CanContinueSiegeNow = v));
                probes.Add(new ButtonProbe("ValidateOrderBattleAbandonSiege",
                    new OrderBattleAbandonSiege { BattleGUID = id, EmpireIndex = me }, v => turn.CanAbandonSiegeNow = v));
            }
            if (probes.Count == 0) return;

            object apiMutex = SandboxAccess.GetAiApiMutex();
            bool callerHoldsApiMutex = apiMutex != null && System.Threading.Monitor.IsEntered(apiMutex);
            if (!SnapshotSyncHook.IsOnSandboxSyncThread && callerHoldsApiMutex && MainThreadWork.IsOnMainThread)
            {
                for (int i = 0; i < probes.Count; i++)
                {
                    ButtonProbe probe = probes[i];
                    bool? val = null;
                    if (!MainThreadWork.TryRun(() => { val = InvokeDepartmentValidator(me, probe.Method, probe.Input); }, OptionalProbeTimeoutMs, out _))
                        CaptureDiagnostics.Unavailable("OwnBattleEligibility.ReadButtons");
                    probe.Assign(val);
                }
                return;
            }

            MatchSnapshotLifetime scope = SnapshotSyncHook.ObservedScope;
            if (scope != null && ReferenceEquals(scope, Volatile.Read(ref _cooldownScope)))
            {
                long lastTimeout = Volatile.Read(ref _lastOptionalProbeTimeoutTicks);
                if (lastTimeout > 0L && Stopwatch.GetTimestamp() - lastTimeout < OptionalProbeCooldownTicks)
                    return;
            }

            Stopwatch sw = Stopwatch.StartNew();
            bool?[] results;
            if (!SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() =>
            {
                var batch = new bool?[probes.Count];
                for (int i = 0; i < probes.Count; i++)
                    batch[i] = InvokeDepartmentValidator(me, probes[i].Method, probes[i].Input);
                return batch;
            }, out results, OptionalProbeTimeoutMs, isOptionalProbe: true))
            {
                if (scope != null && sw.ElapsedMilliseconds >= OptionalProbeTimeoutThresholdMs)
                {
                    Volatile.Write(ref _cooldownScope, scope);
                    Volatile.Write(ref _lastOptionalProbeTimeoutTicks, Stopwatch.GetTimestamp());
                }
                return;
            }
            if (scope != null && ReferenceEquals(scope, Volatile.Read(ref _cooldownScope)))
                Volatile.Write(ref _lastOptionalProbeTimeoutTicks, 0L);
            if (results == null || results.Length != probes.Count) return;
            for (int i = 0; i < probes.Count; i++)
                probes[i].Assign(results[i]);
        }

        // Single-action eligibility refresh for main-thread CityRead.Locked dispatch validation.
        internal static void PopulateSingleDispatchButton(int me, ulong battle, string actionKey, bool needsContinueSiege, BattleViewerTurnDto turn)
        {
            if (turn == null || turn.OwnContenderVerified != true || me < 0 || battle == 0 || turn.EmpireIndex != me) return;
            var id = new SimulationEntityGUID(battle);
            if (actionKey == "instant_resolve_battle")
                turn.CanRequestInstantResolveNow = Validate(me, battle, "ValidateOrderBattleSetInstantResolve",
                    new OrderBattleSetInstantResolve(id, me), false);
            else if (actionKey == "acknowledge_battle_result")
                turn.CanAcknowledgeResultNow = Validate(me, battle, "ValidateOrderBattleResultAcknowledge",
                    new OrderBattleResultAcknowledge(id, me), false);
            if (needsContinueSiege)
                turn.CanContinueSiegeNow = Validate(me, battle, "ValidateOrderBattleContinueSiege",
                    new OrderBattleContinueSiege { BattleGUID = id, EmpireIndex = me }, false);
        }

        // Checked against the same loaded game as the cursor request. The native method
        // reads the two GUIDs only. No instant-resolve preference or order is submitted.
        internal static bool? Direct(int me,ulong own,ulong target) =>
            own==0 || target==0 || own==target ? null :
            Validate(me,own,"ValidateOrderCreateBattle",
                new OrderCreateBattle(new SimulationEntityGUID(own),new SimulationEntityGUID(target)));

        // Native ValidateOrderCreateBattle calls these two read-only predicates in
        // sequence. Preserve each result. In particular, a valid cursor forecast
        // does not imply permission to start a battle with the selected target.
        internal static (bool? creation,bool? diplomacy) ReadDirectChecks(int seat,OrderCreateBattle order)
        {
            if(seat<0 || order==null)return (null,null);
            try
            {
                if (!SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() =>
                {
                    bool? creation=null;
                    var empire=SandboxAccess.TryGetSimMajorEmpire(seat);
                    if(empire==null || FiDepartmentOfBattles==null || MiValidateBattleCreation==null ||
                        MiValidateBattleCreation.ReturnType!=typeof(bool) || MiValidateBattleCreation.IsStatic)return (creation,(bool?)null);
                    var battles=FiDepartmentOfBattles.GetValue(empire);
                    if(battles==null)return (creation,(bool?)null);
                    object[] args={order,null,null};
                    creation=MiValidateBattleCreation.Invoke(battles,args) as bool?;
                    if(creation!=true || args[1]==null || args[2]==null ||
                        !ReferenceEquals(args[1],SandboxAccess.TryGetRawSimulationEntityObject(order.AttackerArmyGUID)) ||
                        !ReferenceEquals(args[2],SandboxAccess.TryGetRawSimulationEntityObject(order.TargetGUID)))return (creation,(bool?)null);
                    var foreign=FiDepartmentOfForeignAffairs?.GetValue(empire);
                    if(foreign==null)return (creation,(bool?)null);
                    return (creation,MiHasAttackDiplomaticAbility==null || MiHasAttackDiplomaticAbility.IsStatic ||
                        MiHasAttackDiplomaticAbility.ReturnType!=typeof(bool) ? (bool?)null :
                        MiHasAttackDiplomaticAbility.Invoke(foreign,new[]{args[2]}) as bool?);
                }, out (bool? creation, bool? diplomacy) checkedPair))
                {
                    return (null,null);
                }
                return checkedPair;
            }
            catch(Exception){return (null,null);}
        }

        internal static bool? Retreat(int me, ulong battle) => Validate(me, battle,
            "ValidateOrderBattleRetreat",
            new OrderBattleRetreat { EmpireIndex = me, BattleGUID = new SimulationEntityGUID(battle) });

        internal static bool? Surrender(int me, ulong battle) => Validate(me, battle,
            "ValidateOrderBattleSurrender",
            new OrderBattleSurrender { EmpireIndex = me, BattleGUID = new SimulationEntityGUID(battle) });

        internal static bool? Join(int me, ulong battle, ulong ownArmy) => ownArmy == 0 ? null : Validate(me, battle,
            "ValidateOrderJoinBattle", new OrderJoinBattle(new SimulationEntityGUID(ownArmy), new SimulationEntityGUID(battle)));

        // The native validators only inspect the selected battle and contender.
        // These are local argument objects, never dispatched.
        internal static bool? CanFinishInput(int seat,ulong battle,string phase)
        {
            if (battle==0 || seat<0)return null;
            var id=new SimulationEntityGUID(battle);
            if (phase==BattleState.Confirmation.ToString())
                return Validate(seat,battle,"ValidateOrderBattleConfirmation",new OrderBattleConfirmation(id,seat));
            if (phase==BattleState.Deployment.ToString())
                return Validate(seat,battle,"ValidateOrderBattleEndDeployment",new OrderBattleEndDeployment(id,seat));
            if (phase==BattleState.ContenderRound.ToString())
                return Validate(seat,battle,"ValidateOrderBattleEndRound",new OrderBattleEndRound(id,seat));
            return null;
        }

        private static bool IsPureReadOnlyBattleStateValidator(string method)
        {
            switch (method)
            {
                case "ValidateOrderBattleSetForcedAIControl":
                case "ValidateOrderBattleSetAutoDeploy":
                case "ValidateOrderBattleConfirmation":
                case "ValidateOrderBattleSetInstantResolve":
                case "ValidateOrderBattleResultAcknowledge":
                case "ValidateOrderBattleContinueSiege":
                case "ValidateOrderBattleAbandonSiege":
                    return true;
                default:
                    return false;
            }
        }

        private static bool? InvokeDepartmentValidator(int me, string method, object input)
        {
            var empire = SandboxAccess.TryGetSimMajorEmpire(me);
            if (empire == null) return (bool?)null;
            var department = FiDepartmentOfBattles.GetValue(empire);
            if (department == null) return (bool?)null;
            Type inputType = input.GetType();
            string cacheKey = method + "|" + inputType.FullName;
            var validator = ValidatorCache.GetOrAdd(cacheKey, _ =>
            {
                var found = AccessTools.Method(department.GetType(), method, new[] { inputType });
                return found != null && !found.IsStatic && found.ReturnType == typeof(bool) ? found : null;
            });
            if (validator == null) return (bool?)null;
            return validator.Invoke(department, new[] { input }) as bool?;
        }

        private static bool? Validate(int me, ulong subject, string method, object input, bool isOptionalProbe = true)
        {
            if (me < 0 || subject == 0 || input == null || FiDepartmentOfBattles == null) return null;
            try
            {
                object apiMutex = SandboxAccess.GetAiApiMutex();
                bool callerHoldsApiMutex = apiMutex != null && System.Threading.Monitor.IsEntered(apiMutex);
                if (!SnapshotSyncHook.IsOnSandboxSyncThread && callerHoldsApiMutex &&
                    MainThreadWork.IsOnMainThread && IsPureReadOnlyBattleStateValidator(method))
                {
                    return InvokeDepartmentValidator(me, method, input);
                }

                MatchSnapshotLifetime scope = isOptionalProbe ? SnapshotSyncHook.ObservedScope : null;
                if (isOptionalProbe && scope != null && ReferenceEquals(scope, Volatile.Read(ref _cooldownScope)))
                {
                    long lastTimeout = Volatile.Read(ref _lastOptionalProbeTimeoutTicks);
                    if (lastTimeout > 0L && Stopwatch.GetTimestamp() - lastTimeout < OptionalProbeCooldownTicks)
                        return null;
                }

                int timeoutMs = isOptionalProbe ? OptionalProbeTimeoutMs : 0; // 0 => SnapshotSyncHook.SyncCaptureWaitMs (5000ms)
                Stopwatch sw = isOptionalProbe ? Stopwatch.StartNew() : null;
                if (!SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() => InvokeDepartmentValidator(me, method, input), out bool? result, timeoutMs, isOptionalProbe: isOptionalProbe))
                {
                    if (isOptionalProbe && scope != null && sw != null && sw.ElapsedMilliseconds >= OptionalProbeTimeoutThresholdMs)
                    {
                        Volatile.Write(ref _cooldownScope, scope);
                        Volatile.Write(ref _lastOptionalProbeTimeoutTicks, Stopwatch.GetTimestamp());
                    }
                    return null;
                }
                if (isOptionalProbe && scope != null && ReferenceEquals(scope, Volatile.Read(ref _cooldownScope)))
                    Volatile.Write(ref _lastOptionalProbeTimeoutTicks, 0L);
                return result;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }
    }
}
