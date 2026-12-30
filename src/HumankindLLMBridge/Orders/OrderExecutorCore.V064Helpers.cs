using System;
using System.Collections.Generic;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Sandbox;
using HumankindArena.Contracts;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using UISnapshots = Amplitude.Mercury.Interop.Snapshots;
using AIArmy = Amplitude.Mercury.Interop.AI.Entities.Army;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        internal static bool HasArmyZeroMovement(AIArmy army)
        {
            if (army == null || army.Units == null || army.Units.Length == 0)
                return false;
            for (int i = 0; i < army.Units.Length; i++)
            {
                if ((float)army.Units[i].MovementRatio <= 0f)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// V67-H3: resolves Army/Squadron owner from synchronized AI/UI snapshots without touching L1
        /// SimulationEntityRepository (zero lock contention / thread-safety hazard).
        /// </summary>
        private static bool TryResolveSimEntityOwnerFromSnapshots(ulong guid, out int owner)
        {
            owner = -1;
            if (guid == 0UL) return false;
            try
            {
                var empires = AISnapshots.Game?.Empires;
                if (empires != null)
                {
                    for (int e = 0; e < empires.Length; e++)
                    {
                        var armies = empires[e]?.Armies;
                        if (armies == null) continue;
                        for (int a = 0; a < armies.Length; a++)
                        {
                            var army = armies[a];
                            if (army == null) continue;
                            if ((ulong)army.SimulationEntityGUID == guid)
                            {
                                owner = army.EmpireIndex;
                                return true;
                            }
                            var sq = army.AttachedSquadron;
                            if (sq != null && (ulong)sq.SimulationEntityGUID == guid)
                            {
                                owner = sq.EmpireIndex;
                                return true;
                            }
                        }
                    }
                }

                // Prefer synchronous frame-validated L1 pools before 1Hz PresentationData fallback.
                bool checkedL1Sq = false;
                if (MilitaryL1Pools.TryGetSquadronInfoPool(out var l1SqPool, out int l1SqCap))
                {
                    int sqFrame0 = l1SqPool.Frame;
                    if (sqFrame0 >= 0)
                    {
                        for (int i = 0; i < l1SqCap; i++)
                        {
                            var sq = l1SqPool[i];
                            if (sq.PoolAllocationIndex == i && sq.SimulationEntityGUID == guid && sq.NumberOfUnits > 0)
                            {
                                if (l1SqPool.Frame == sqFrame0)
                                {
                                    owner = sq.EmpireIndex;
                                    return true;
                                }
                                break;
                            }
                        }
                        if (l1SqPool.Frame == sqFrame0)
                            checkedL1Sq = true;
                    }
                }

                bool checkedL1Army = false;
                if (MilitaryL1Pools.TryGetArmyInfoPool(out var l1ArmyPool, out int l1ArmyCap))
                {
                    int armyFrame0 = l1ArmyPool.Frame;
                    if (armyFrame0 >= 0)
                    {
                        for (int i = 0; i < l1ArmyCap; i++)
                        {
                            var ai = l1ArmyPool[i];
                            if (ai.PoolAllocationIndex == i && ai.SimulationEntityGUID == guid)
                            {
                                if (l1ArmyPool.Frame == armyFrame0)
                                {
                                    owner = ai.EmpireIndex;
                                    return true;
                                }
                                break;
                            }
                        }
                        if (l1ArmyPool.Frame == armyFrame0)
                            checkedL1Army = true;
                    }
                }

                if (!checkedL1Sq || !checkedL1Army)
                {
                    var uiData = UISnapshots.GameSnapshot?.PresentationData;
                    if (uiData != null)
                    {
                        if (!checkedL1Sq && uiData.SquadronInfo.Data != null)
                        {
                            var sqs = uiData.SquadronInfo;
                            int sqCount = Math.Min(sqs.Length, sqs.Data.Length);
                            for (int i = 0; i < sqCount; i++)
                            {
                                var sq = sqs[i];
                                if (sq.PoolAllocationIndex == i && sq.SimulationEntityGUID == guid && sq.NumberOfUnits > 0)
                                {
                                    owner = sq.EmpireIndex;
                                    return true;
                                }
                            }
                        }
                        if (!checkedL1Army && uiData.ArmyInfo.Data != null)
                        {
                            var ais = uiData.ArmyInfo;
                            int aiCount = Math.Min(ais.Length, ais.Data.Length);
                            for (int i = 0; i < aiCount; i++)
                            {
                                var ai = ais[i];
                                if (ai.PoolAllocationIndex == i && ai.SimulationEntityGUID == guid)
                                {
                                    owner = ai.EmpireIndex;
                                    return true;
                                }
                            }
                        }
                    }
                }
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                // Non-fatal: caller falls back to main-thread L1 probe.
            }
            return false;
        }

        /// <summary>V67-H3: reads EmpireIndex from live L1 Sandbox entity strictly on the Unity main thread.</summary>
        private static bool TryReadSimEntityOwnerOnMainThreadInline(ulong guid, out int owner)
        {
            owner = -1;
            try
            {
                object entity = SandboxAccess.TryGetSimulationEntity(guid);
                var pi = entity == null ? null : HarmonyLib.AccessTools.Property(entity.GetType(), "EmpireIndex");
                if (pi == null || pi.PropertyType != typeof(int)) return false;
                owner = (int)pi.GetValue(entity, null);
                return true;
            }
            catch { CaptureDiagnostics.Unavailable(); return false; }
        }

        private static bool TryResolveSimEntityOwnerViaMainThread(ulong guid, out int owner)
        {
            owner = -1;
            if (guid == 0UL) return false;
            int resolvedOwner = -1;
            bool found = false;
            if (!MainThreadWork.TryRun(() => { found = TryReadSimEntityOwnerOnMainThreadInline(guid, out resolvedOwner); }, 1500, out _))
                return false;
            owner = resolvedOwner;
            return found;
        }

        /// <summary>
        /// V67-H3: verifies any army/squadron GUIDs not found in snapshots on the Unity main thread AFTER
        /// apiMutex has been released (eliminating both unlocked L1 reads and apiMutex/main-thread lock inversion).
        /// </summary>
        private static GameActionResultDto VerifyPendingOwnGuidsOnMainThread(
            int empireIndex, string actionId, string actionType, List<KeyValuePair<string, ulong>> pendingL1,
            bool verifySquadronSelection = false, ulong deferredSquadronGuid = 0UL, ulong[] deferredSquadronUnits = null)
        {
            if ((pendingL1 == null || pendingL1.Count == 0) && !verifySquadronSelection) return null;
            KeyValuePair<string, ulong>? rejected = null;
            bool squadronRejected = false;
            bool ok = MainThreadWork.TryRun(() =>
            {
                if (pendingL1 != null)
                {
                    for (int i = 0; i < pendingL1.Count; i++)
                    {
                        var item = pendingL1[i];
                        if (TryReadSimEntityOwnerOnMainThreadInline(item.Value, out int owner) && owner == empireIndex)
                            continue;
                        rejected = item;
                        return;
                    }
                }
                if (verifySquadronSelection &&
                    !CompleteHumanStateExtractor.VerifyOwnSquadronUnitSelection(
                        empireIndex, deferredSquadronGuid, deferredSquadronUnits))
                {
                    squadronRejected = true;
                }
            }, 1500, out _);
            if (!ok)return FailOwned(actionId,actionType,"Unable to check this formation. Refresh the player roster.");
            if (rejected.HasValue)
            {
                return FailOwned(actionId, actionType,
                    $"{rejected.Value.Key}={rejected.Value.Value} does not belong to your empire {empireIndex} (foreign / destroyed / invalid GUID); own-only order rejected before dispatch.");
            }
            if (squadronRejected)
                return FailOwned(actionId, actionType, "Choose distinct members of the selected own squadron.");
            return null;
        }
    }
}
