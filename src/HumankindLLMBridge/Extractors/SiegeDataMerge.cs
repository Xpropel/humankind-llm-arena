using System;
using System.Collections.Generic;
using System.Reflection;
using Amplitude;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using AIBattleSnapshot = Amplitude.Mercury.Interop.AI.BattleSnapshot;
using AIGameSnapshot = Amplitude.Mercury.Interop.AI.GameSnapshot;
using AIWorldSnapshot = Amplitude.Mercury.Interop.AI.WorldSnapshot;
using UIGameSnapshot = Amplitude.Mercury.Interop.GameSnapshot;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Per-field merge of UI (<c>GameSnapshot.PresentationData.SiegeInfo</c>) and L1 (<c>Simulation.World.SiegeInfo</c>)
    /// siege sources. Participants read L1 quantities and engine launch predicates; third parties receive only public
    /// summaries per <c>BridgeViewerSafetyRules.CanExposeSiegeFullFields</c>. Read-only; emits provenance/staleness.
    /// </summary>
    internal static partial class CompleteHumanStateExtractor
    {
        private const string SiegeMergeSourceUi = "UI";
        private const string SiegeMergeSourceL1 = "L1";
        private const string SiegeMergeSourceMerged = "Merged";

        // ---- L1 read-only source: Simulation.World.SiegeInfo pool (same source the UI frame mirrors) ----
        private static readonly FieldInfo FiSiegeMergeWorldPool = SimWorldRefType != null
            ? AccessTools.Field(SimWorldRefType, "SiegeInfo")
            : null;
        private static readonly PropertyInfo PiSiegeMergePoolCapacity = FiSiegeMergeWorldPool != null
            ? AccessTools.Property(FiSiegeMergeWorldPool.FieldType, "Capacity")
            : null;
        private static readonly PropertyInfo PiSiegeMergePoolItem = FiSiegeMergeWorldPool != null
            ? AccessTools.Property(FiSiegeMergeWorldPool.FieldType, "Item")
            : null;

        // ---- L1 object graph (participants only): engine launch predicates, engines and army refs ----
        private static readonly Type SiegeMergeSiegeSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Siege");
        private static readonly Type SiegeMergeBattleSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Battle");
        private static readonly Type SiegeMergeSettlementSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Settlement");
        private static readonly Type SiegeMergeEntityBaseType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.SimulationEntity");
        private static readonly Type SiegeMergeUnitCollectionType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.UnitCollection");
        private static readonly Type SiegeMergeEmpireSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Empire");
        private static readonly Type SiegeMergeDeptDefenseType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfDefense");
        private static readonly Type SiegeMergeSiegeUnitHelperType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.SiegeUnitHelper");
        private static readonly Type SiegeMergeParticipantType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Participant");

        private static readonly FieldInfo FiSiegeMergeSiegeBattle = SiegeMergeSiegeSimType != null
            ? AccessTools.Field(SiegeMergeSiegeSimType, "Battle") : null;
        private static readonly FieldInfo FiSiegeMergeSiegeMainBesieger = SiegeMergeSiegeSimType != null
            ? AccessTools.Field(SiegeMergeSiegeSimType, "MainBesieger") : null;
        private static readonly FieldInfo FiSiegeMergeSiegeEngines = SiegeMergeSiegeSimType != null
            ? AccessTools.Field(SiegeMergeSiegeSimType, "SiegeEngines") : null;
        private static readonly FieldInfo FiSiegeMergeSiegeBesiegerArmies = SiegeMergeSiegeSimType != null
            ? AccessTools.Field(SiegeMergeSiegeSimType, "BesiegerArmies") : null;
        private static readonly FieldInfo FiSiegeMergeSiegeDefenderArmies = SiegeMergeSiegeSimType != null
            ? AccessTools.Field(SiegeMergeSiegeSimType, "DefenderArmies") : null;
        private static readonly FieldInfo FiSiegeMergeArmySiegeAsBesieger = SiegeMergeUnitCollectionType != null
            ? AccessTools.Field(SiegeMergeUnitCollectionType, "SiegeAsBesieger") : null;
        private static readonly FieldInfo FiSiegeMergeArmySiegeAsDefender = SiegeMergeUnitCollectionType != null
            ? AccessTools.Field(SiegeMergeUnitCollectionType, "SiegeAsDefender") : null;
        private static readonly FieldInfo FiSiegeMergeUnitCollectionUnits = SiegeMergeUnitCollectionType != null
            ? AccessTools.Field(SiegeMergeUnitCollectionType, "Units") : null;
        private static readonly FieldInfo FiSiegeMergeSimEntityGuid = SiegeMergeEntityBaseType != null
            ? AccessTools.Field(SiegeMergeEntityBaseType, "GUID") : null;
        private static readonly FieldInfo FiSiegeMergeSettlementEntityName = SiegeMergeSettlementSimType != null
            ? AccessTools.Field(SiegeMergeSettlementSimType, "EntityName") : null;
        private static readonly FieldInfo FiSiegeMergeEmpireDeptDefense = SiegeMergeEmpireSimType != null
            ? AccessTools.Field(SiegeMergeEmpireSimType, "DepartmentOfDefense") : null;
        private static readonly FieldInfo FiSiegeMergeBestSiegeUnitDef = SiegeMergeDeptDefenseType != null
            ? AccessTools.Field(SiegeMergeDeptDefenseType, "BestSiegeUnitDefinition") : null;
        private static readonly MethodInfo MiSiegeMergeGetSiegeUnitPointCost =
            SiegeMergeSiegeUnitHelperType != null && SiegeMergeEmpireSimType != null
                ? AccessTools.Method(SiegeMergeSiegeUnitHelperType, "GetSiegeUnitPointCost",
                    new[] { typeof(Amplitude.Mercury.Data.Simulation.UnitDefinition), SiegeMergeEmpireSimType })
                : null;
        private static readonly FieldInfo FiSiegeMergeBattleSiegeEnginesPart = SiegeMergeBattleSimType != null
            ? AccessTools.Field(SiegeMergeBattleSimType, "siegeEnginesParticipant") : null;
        private static readonly FieldInfo FiSiegeMergeParticipantUnitsCount = SiegeMergeParticipantType != null
            ? AccessTools.Field(SiegeMergeParticipantType, "UnitsCount") : null;
        private static readonly MethodInfo MiSiegeMergeCanLaunchAssault = SiegeMergeBattleSimType != null
            ? AccessTools.Method(SiegeMergeBattleSimType, "CanEmpireLaunchAssault", new[] { SiegeMergeBattleSimType, typeof(int) })
            : null;
        private static readonly MethodInfo MiSiegeMergeCanLaunchSortie = SiegeMergeBattleSimType != null
            ? AccessTools.Method(SiegeMergeBattleSimType, "CanEmpireLaunchSortie", new[] { SiegeMergeBattleSimType, typeof(int) })
            : null;
        private static readonly MethodInfo MiSiegeMergeWaitingForBesiegerFirstAction = SiegeMergeBattleSimType != null
            ? AccessTools.Method(SiegeMergeBattleSimType, "WaitingForBesiegerFirstAction", new[] { SiegeMergeBattleSimType })
            : null;
        private static readonly Type SiegeMergeDeptInteriorType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfTheInterior");
        private static readonly Type SiegeMergeGameSpeedCtrlType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.GameSpeedController");
        private static readonly FieldInfo FiSiegeMergeGameSpeedCtrl = AccessTools.Field(AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox"), "GameSpeedController");
        private static readonly FieldInfo FiSiegeMergeCurrentGameSpeedDef = SiegeMergeGameSpeedCtrlType != null ? AccessTools.Field(SiegeMergeGameSpeedCtrlType, "CurrentGameSpeedDefinition") : null;
        private static readonly MethodInfo MiSiegeMergeGetMaxMilitiaFatigueStock = SiegeMergeBattleSimType != null ? AccessTools.Method(SiegeMergeBattleSimType, "GetMaximumMilitiaFatigueStock", Type.EmptyTypes) : null;
        private static readonly MethodInfo MiSiegeMergeIsCityBreached = SiegeMergeDeptInteriorType != null && SiegeMergeSettlementSimType != null ? AccessTools.Method(SiegeMergeDeptInteriorType, "IsCityBreached", new[] { SiegeMergeSettlementSimType }) : null;

        /// <summary>One L1 siege row read out of <c>Simulation.World.SiegeInfo</c> (read-only copy).</summary>
        private sealed class SiegeMergeL1Row
        {
            public SiegeInfo Info;
            public int PoolIndex;
            public ulong SiegeGuid;
            public ulong SettlementGuid;
            public ulong BattleGuid;
        }

        // =========================================================================================
        // L1 pool reading + UI/L1 row matching
        // =========================================================================================
        /// <summary>Reads live L1 <c>Simulation.World.SiegeInfo</c> rows; skips freed pool slots and dead entities.</summary>
        private static List<SiegeMergeL1Row> ReadSiegeMergeL1Rows(out string warning, out bool poolAvailable)
        {
            warning = string.Empty;
            poolAvailable = false;
            var rows = new List<SiegeMergeL1Row>();
            if (FiSiegeMergeWorldPool == null || PiSiegeMergePoolCapacity == null || PiSiegeMergePoolItem == null)
            {
                warning = "L1 World.SiegeInfo reflection unavailable.";
                return rows;
            }
            try
            {
                object world = FiSandboxWorldRef?.GetValue(null);
                object pool = world != null ? FiSiegeMergeWorldPool.GetValue(world) : null;
                if (pool == null)
                {
                    warning = "L1 World.SiegeInfo pool null.";
                    return rows;
                }
                int capacity;
                try
                {
                    capacity = (int)PiSiegeMergePoolCapacity.GetValue(pool, null);
                }
                catch
                {
                    warning = "L1 World.SiegeInfo pool capacity unavailable.";
                    return rows;
                }
                poolAvailable = true;
                int liveCandidates = 0;
                int entityResolvedCandidates = 0;
                for (int i = 0; i < capacity; i++)
                {
                    SiegeInfo info;
                    try
                    {
                        object raw = PiSiegeMergePoolItem.GetValue(pool, new object[] { i });
                        if (!(raw is SiegeInfo value)) continue;
                        info = value;
                    }
                    catch
                    {
                        CaptureDiagnostics.Unavailable();
                        continue;
                    }
                    if (IsSiegeMergeL1InfoReleased(info, i)) continue; // freed / never-allocated pool slot
                    ulong siegeGuid = (ulong)info.SiegeGuid;
                    if (siegeGuid == 0UL) continue; // allocated but not synchronized yet
                    liveCandidates++;
                    // B-C1: the pool slot alone is not proof of life; the L1 Siege entity must still resolve.
                    if (IsSiegeMergeSiegeEntity(SandboxAccess.TryGetSimulationEntity(siegeGuid)))
                        entityResolvedCandidates++;
                    rows.Add(new SiegeMergeL1Row
                    {
                        Info = info,
                        PoolIndex = i,
                        SiegeGuid = siegeGuid,
                        SettlementGuid = (ulong)info.SettlementGuid,
                        BattleGuid = (ulong)info.BattleGuid
                    });
                }
                if (entityResolvedCandidates < liveCandidates)
                {
                    int before = rows.Count;
                    rows.RemoveAll(row => !IsSiegeMergeSiegeEntity(SandboxAccess.TryGetSimulationEntity(row.SiegeGuid)));
                    int releasedEntityRows = before - rows.Count;
                    if (releasedEntityRows > 0)
                    {
                        warning = "L1 World.SiegeInfo: skipped " + releasedEntityRows
                            + " allocated row(s) whose L1 Siege entity no longer exists.";
                    }
                }
            }
            catch (Exception ex)
            {
                // Partial read: fail open for the UI fallback (never let a broken L1 read silently drop live rows).
                poolAvailable = false;
                warning = "L1 World.SiegeInfo: " + ex.Message;
            }
            return rows;
        }

        /// <summary>True when a pool slot is released/unallocated or its state is <c>None</c>.</summary>
        private static bool IsSiegeMergeL1InfoReleased(SiegeInfo info, int poolIndex)
        {
            if (info.PoolAllocationIndex < 0 || info.PoolAllocationIndex != poolIndex) return true;
            return info.SiegeState == SiegeStates.None;
        }

        /// <summary>True when a UI-frame pool slot is empty, released, or <c>None</c>.</summary>
        private static bool IsSiegeMergeUiRowEmpty(SiegeInfo uiRow, int uiIndex)
        {
            if ((ulong)uiRow.SiegeGuid == 0UL && (ulong)uiRow.SettlementGuid == 0UL) return true;
            if (uiRow.PoolAllocationIndex < 0 || uiRow.PoolAllocationIndex != uiIndex) return true;
            return uiRow.SiegeState == SiegeStates.None;
        }

        /// <summary>
        /// True when the current row has no usable measurements
        /// (the ZeroRender / save-resume symptom from LIVE-01: state/name may survive, numbers never).
        /// Used only as a provenance/staleness hint and to fail closed on untrusted UI empire indices.
        /// </summary>
        private static bool IsSiegeMergeUiRowLooksZeroed(SiegeInfo uiRow)
        {
            return !(NativeValue.Number(uiRow.SiegeWorksStock) > 0f)
                && !(NativeValue.Number(uiRow.SiegeWorksMax) > 0f)
                && !(NativeValue.Number(uiRow.BesiegersCombatStrength) > 0f)
                && !(NativeValue.Number(uiRow.DefendersCombatStrength) > 0f)
                && uiRow.CurrentMilitiaCount <= 0
                && !(NativeValue.Number(uiRow.MilitiaFatigueStock) > 0f)
                && !uiRow.CanLaunchAssault
                && !uiRow.CanLaunchSortie;
        }

        /// <summary>Never attach a stale UI row to a new siege at the same tile.</summary>
        private static int FindSiegeMergeL1Match(List<SiegeMergeL1Row> l1Rows, bool[] used, SiegeInfo uiRow)
        {
            if (l1Rows == null || l1Rows.Count == 0) return -1;
            ulong uiSiegeGuid = (ulong)uiRow.SiegeGuid;
            ulong uiSettlementGuid = (ulong)uiRow.SettlementGuid;
            if (uiSiegeGuid != 0UL)
            {
                for (int r = 0; r < l1Rows.Count; r++)
                {
                    var candidate = l1Rows[r];
                    if (used[r] || candidate.SiegeGuid != uiSiegeGuid ||
                        uiSettlementGuid != 0 && candidate.SettlementGuid != uiSettlementGuid ||
                        uiRow.TileIndex >= 0 && candidate.Info.TileIndex != uiRow.TileIndex ||
                        uiRow.BattleGuid != 0UL && (ulong)uiRow.BattleGuid != candidate.BattleGuid) continue;
                    return r;
                }
                return -1;
            }
            if (uiSettlementGuid != 0UL)
            {
                for (int r = 0; r < l1Rows.Count; r++)
                {
                    if (!used[r] && l1Rows[r].SettlementGuid == uiSettlementGuid &&
                        l1Rows[r].Info.TileIndex == uiRow.TileIndex && l1Rows[r].PoolIndex == uiRow.PoolAllocationIndex) return r;
                }
            }
            return -1;
        }

        // =========================================================================================
        // L1 simulation object graph (read-only; participants only — the besieging army is public to both
        // sides of the siege through the siege panel, and only participants ever reach these calls)
        // =========================================================================================
        private static object TryResolveSiegeMergeSimSiege(SiegeMergeL1Row l1Row, SiegeInfo? uiRow)
        {
            ulong siegeGuid = l1Row != null
                ? l1Row.SiegeGuid
                : (uiRow.HasValue ? (ulong)uiRow.Value.SiegeGuid : 0UL);
            ulong armyGuid = l1Row != null
                ? l1Row.Info.BesiegerArmyGUID
                : (uiRow.HasValue ? uiRow.Value.BesiegerArmyGUID : 0UL);
            return ResolveParticipantSiege(siegeGuid,armyGuid);
        }

        // Never attach a different siege just because the army has moved to it.
        private static object ResolveParticipantSiege(ulong siegeGuid,ulong armyGuid)
        {
            if (siegeGuid==0UL)return null;
            bool Same(object s)=>SiegeMergeSiegeSimType?.IsInstanceOfType(s)==true && ReadSiegeMergeEntityGuid(s)==siegeGuid;
            object simSiege=SandboxAccess.TryGetSimulationEntity(siegeGuid);
            if (Same(simSiege))return simSiege;
            if (armyGuid==0UL || !SandboxAccess.IsArmyLiveInSandbox(armyGuid))return null;
            object simArmy = SandboxAccess.TryGetSimulationEntity(armyGuid);
            if (simArmy == null) return null;
            simSiege = ReadSiegeMergeSiegeReference(simArmy, FiSiegeMergeArmySiegeAsBesieger);
            if (Same(simSiege)) return simSiege;
            simSiege = ReadSiegeMergeSiegeReference(simArmy, FiSiegeMergeArmySiegeAsDefender);
            return Same(simSiege) ? simSiege : null;
        }

        private static object ReadSiegeMergeSiegeReference(object simArmy, FieldInfo siegeReferenceField)
        {
            if (simArmy == null || siegeReferenceField == null) return null;
            try
            {
                object reference = siegeReferenceField.GetValue(simArmy);
                return ReadSiegeMergeReferenceEntity(reference);
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                return null;
            }
        }

        private static object ReadSiegeMergeReferenceEntity(object reference)
        {
            if (reference == null) return null;
            try
            {
                var entityProperty = AccessTools.Property(reference.GetType(), "Entity");
                return entityProperty?.GetValue(reference, null);
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                return null;
            }
        }

        /// <summary>
        /// v0.6.7 (B-H2): distinguishes "the reference object/property could not be inspected" (false = unknown)
        /// from "the reference inspected fine but points at no entity" (true + null entity = a real empty
        /// reference, e.g. a brand-new siege with zero siege engines). A default <c>Reference&lt;T&gt;</c> struct is
        /// boxed (never null), so the old null-returning helper wrongly reported unknown/-1 for a genuine 0.
        /// </summary>
        private static bool TryReadSiegeMergeReferenceEntity(object reference, out object entity)
        {
            entity = null;
            if (reference == null) return false;
            try
            {
                var entityProperty = AccessTools.Property(reference.GetType(), "Entity");
                if (entityProperty == null) return false;
                entity = entityProperty.GetValue(reference, null);
                return true;
            }
            catch (Exception)
            {
                CaptureDiagnostics.Unavailable();
                return false;
            }
        }

        private static bool IsSiegeMergeSiegeEntity(object candidate)
        {
            return candidate != null && (SiegeMergeSiegeSimType == null || SiegeMergeSiegeSimType.IsInstanceOfType(candidate));
        }

        private static ulong ReadSiegeMergeEntityGuid(object entity)
        {
            if (entity == null || FiSiegeMergeSimEntityGuid == null) return 0UL;
            try
            {
                object raw = FiSiegeMergeSimEntityGuid.GetValue(entity);
                return raw is SimulationEntityGUID guid ? (ulong)guid : 0UL;
            }
            catch
            {
                return 0UL;
            }
        }

        // The world siege entity and the running battle have distinct GUID
        // fields. Verify their live link before consulting the same native
        // predicate the panel uses. Never reuse the UI fallback for dispatch.
        internal static bool? LiveSiegeWaiting(SiegeSummaryDto selected,object battle,int viewer)
        {
            if (selected==null || selected.SiegeGuid==0 || viewer<0 ||
                viewer!=selected.BesiegerEmpireIndex && viewer!=selected.DefenderEmpireIndex ||
                !BattleRoundReader.MatchesBattle(battle,selected.BattleGuid))return null;
            try
            {
                object siege=ResolveParticipantSiege(selected.SiegeGuid,selected.BesiegerArmyGuid);
                if (siege==null || !object.ReferenceEquals(FiSiegeMergeSiegeBattle?.GetValue(siege),battle))
                    return null;
                return TryCallSiegeMergeBattleBool(MiSiegeMergeWaitingForBesiegerFirstAction,battle,viewer);
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }

        // Re-evaluates the native Battle.CanEmpireLaunchAssault/Sortie predicate on the live L1 battle
        // linked to this exact siege. Required because DepartmentOfBattles.ValidateOrderBattleLaunchCityAssault
        // omits both AttackerEmpireIndex and CanEmpireLaunchAssault checks for AssaultRole == Attacker.
        internal static bool? LiveSiegeLaunchAllowed(SiegeSummaryDto selected,object battle,int viewer,bool sortie)
        {
            if (selected==null || selected.SiegeGuid==0 || viewer<0 ||
                (sortie ? viewer!=selected.DefenderEmpireIndex : viewer!=selected.BesiegerEmpireIndex) ||
                !BattleRoundReader.MatchesBattle(battle,selected.BattleGuid))return null;
            try
            {
                object siege=ResolveParticipantSiege(selected.SiegeGuid,selected.BesiegerArmyGuid);
                if (siege==null || !object.ReferenceEquals(FiSiegeMergeSiegeBattle?.GetValue(siege),battle))
                    return null;
                return TryCallSiegeMergeBattleBool(
                    sortie ? MiSiegeMergeCanLaunchSortie : MiSiegeMergeCanLaunchAssault,
                    battle,viewer);
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }

        private static bool? TryReadIsCityBreached(ulong settlementGuid)
        {
            if (settlementGuid == 0UL || MiSiegeMergeIsCityBreached == null || !MiSiegeMergeIsCityBreached.IsStatic || SiegeMergeSettlementSimType == null) return null;
            try
            {
                object s = SandboxAccess.TryGetSimulationEntity(settlementGuid);
                return s != null && SiegeMergeSettlementSimType.IsInstanceOfType(s) && MiSiegeMergeIsCityBreached.Invoke(null, new[] { s }) is bool b ? (bool?)b : null;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }

        private static void TryReadMilitiaFatigueMax(out float? fatigueMax, out bool? speedScaled)
        {
            fatigueMax = null; speedScaled = null;
            try
            {
                object ctrl = FiSiegeMergeGameSpeedCtrl?.GetValue(null);
                var def = ctrl != null ? FiSiegeMergeCurrentGameSpeedDef?.GetValue(ctrl) as Amplitude.Mercury.Data.Simulation.GameSpeedDefinition : null;
                decimal? mult = def != null ? NativeValue.Exact(def.DefaultGameSpeedMultiplier) : null;
                if (!mult.HasValue || mult.Value <= 0m) return;
                if (MiSiegeMergeGetMaxMilitiaFatigueStock != null && MiSiegeMergeGetMaxMilitiaFatigueStock.IsStatic &&
                    MiSiegeMergeGetMaxMilitiaFatigueStock.Invoke(null, null) is FixedPoint fp && NativeValue.Number(fp) is float nativeMax && nativeMax > 0f)
                { fatigueMax = nativeMax; speedScaled = true; return; }
                if (SiegeSummaryDto.ComputeSpeedScaledMilitiaFatigueMax(mult) is float scaled) { fatigueMax = scaled; speedScaled = true; }
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); fatigueMax = null; speedScaled = null; }
        }

        private static bool TryReadSiegeMergeNextEngine(object simSiege, int besiegerEmpireIndex, out string nextName, out decimal? nextCost)
        {
            nextName = null;
            nextCost = null;
            if (simSiege == null || FiSiegeMergeSiegeMainBesieger == null ||
                FiSiegeMergeEmpireDeptDefense == null || FiSiegeMergeBestSiegeUnitDef == null)
                return false;
            try
            {
                object mainBesiegerRef = FiSiegeMergeSiegeMainBesieger.GetValue(simSiege);
                object mainBesieger = ReadSiegeMergeReferenceEntity(mainBesiegerRef);
                if (mainBesieger == null) return false;
                object defense = FiSiegeMergeEmpireDeptDefense.GetValue(mainBesieger);
                if (defense == null) return false;
                var bestDef = FiSiegeMergeBestSiegeUnitDef.GetValue(defense) as Amplitude.Mercury.Data.Simulation.UnitDefinition;
                if (bestDef == null || StaticString.IsNullOrEmpty(bestDef.Name)) return false;
                nextName = bestDef.Name.ToString();
                if (MiSiegeMergeGetSiegeUnitPointCost != null && MiSiegeMergeGetSiegeUnitPointCost.IsStatic)
                {
                    if (MetaEraL1Facts.IsOnSandboxSyncThreadSafe())
                    {
                        object rawCost = MiSiegeMergeGetSiegeUnitPointCost.Invoke(null, new[] { bestDef, mainBesieger });
                        if (rawCost is FixedPoint fpCost)
                        {
                            SandboxCostCache.StoreSiegePointCost(besiegerEmpireIndex, nextName, fpCost);
                            nextCost = NativeValue.Exact(fpCost);
                        }
                    }
                    else if (SandboxCostCache.TryGetSiegePointCost(besiegerEmpireIndex, nextName, out FixedPoint cachedCost))
                    {
                        nextCost = NativeValue.Exact(cachedCost);
                    }
                }
                return true;
            }
            catch
            {
                nextName = null;
                nextCost = null;
                return false;
            }
        }

        private static bool TryReadSiegeMergeSpawnedEngineCount(object simBattle, out int spawnedCount)
        {
            spawnedCount = 0;
            if (simBattle == null || FiSiegeMergeBattleSiegeEnginesPart == null || FiSiegeMergeParticipantUnitsCount == null)
                return false;
            try
            {
                object part = FiSiegeMergeBattleSiegeEnginesPart.GetValue(simBattle);
                if (part == null) return true;
                if (FiSiegeMergeParticipantUnitsCount.GetValue(part) is int count && count >= 0)
                {
                    spawnedCount = count;
                    return true;
                }
                return false;
            }
            catch (Exception)
            {
                CaptureDiagnostics.Unavailable();
                return false;
            }
        }

        private static bool? TryCallSiegeMergeBattleBool(MethodInfo method, object simBattle, int viewerEmpireIndex)
        {
            if (method == null || simBattle == null) return null;
            try
            {
                object[] args = method.GetParameters().Length == 1
                    ? new object[] { simBattle }
                    : new object[] { simBattle, viewerEmpireIndex };
                return (bool)method.Invoke(null, args);
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                return null;
            }
        }

        /// <summary>
        /// Real siege-engine count from the L1 <c>Simulation.Siege.SiegeEngines</c> unit collection.
        /// Returns true when the siege object + that reference were readable (count may legitimately be 0);
        /// false = unknown (DTO keeps -1, never a fabricated -1/0 role constant).
        /// <para>v0.6.7 (B-H2): an unassigned <c>SiegeEngines</c> reference on a brand-new siege means "no siege
        /// engines" (a real 0) — only an unreadable reference/property stays unknown (-1).</para>
        /// </summary>
        private static bool TryReadSiegeMergeEngineCount(object simSiege, out int engineCount)
        {
            engineCount = -1;
            if (simSiege == null || FiSiegeMergeSiegeEngines == null || FiSiegeMergeUnitCollectionUnits == null) return false;
            try
            {
                object enginesReference = FiSiegeMergeSiegeEngines.GetValue(simSiege);
                if (enginesReference == null)
                {
                    engineCount = 0;
                    return true;
                }
                if (!TryReadSiegeMergeReferenceEntity(enginesReference, out object enginesEntity)) return false;
                if (enginesEntity == null)
                {
                    engineCount = 0;
                    return true;
                }
                object units = FiSiegeMergeUnitCollectionUnits.GetValue(enginesEntity);
                if (units == null || !(AccessTools.Property(units.GetType(), "Count")?.GetValue(units, null) is int count) ||
                    count < 0) return false;
                engineCount = count;
                return true;
            }
            catch (Exception)
            {
                CaptureDiagnostics.Unavailable();
                return false;
            }
        }

        private static void AddSiegeMergeSimArmyGuids(object simSiege, List<ulong> besiegingArmyGuids, List<ulong> defendingArmyGuids)
        {
            AddSiegeMergeArmyGuids(FiSiegeMergeSiegeBesiegerArmies, simSiege, besiegingArmyGuids);
            AddSiegeMergeArmyGuids(FiSiegeMergeSiegeDefenderArmies, simSiege, defendingArmyGuids);
        }

        private static void AddSiegeMergeArmyGuids(FieldInfo armyCollectionField, object simSiege, List<ulong> target)
        {
            if (simSiege == null || armyCollectionField == null || target == null) return;
            try
            {
                object collection = armyCollectionField.GetValue(simSiege);
                var armies = SandboxAccess.ReadReferenceCollection(collection);
                for (int i = 0; i < armies.Count; i++)
                {
                    ulong armyGuid = ReadSiegeMergeEntityGuid(armies[i]);
                    if (SandboxAccess.IsArmyLiveInSandbox(armyGuid) && !target.Contains(armyGuid)) target.Add(armyGuid);
                }
            }
            catch (Exception)
            {
                // Non-fatal: army-reference enrichment is optional.
                CaptureDiagnostics.Unavailable();
            }
        }

        // =========================================================================================
        // Viewer-safe name resolution
        // =========================================================================================
        private static string GetSiegeMergeFullName(EntityNameInfo nameInfo)
        {
            try
            {
                string fullName = nameInfo.GetFullName();
                if (!string.IsNullOrEmpty(fullName)) return fullName;
                string defaultName = nameInfo.GetDefaultName();
                if (!string.IsNullOrEmpty(defaultName)) return defaultName;
                return nameInfo.UniqueName ?? string.Empty;
            }
            catch (Exception)
            {
                CaptureDiagnostics.Unavailable();
                return string.Empty;
            }
        }

        private static string ResolveSiegeMergeSimSettlementName(ulong settlementGuid)
        {
            if (settlementGuid == 0UL || FiSiegeMergeSettlementEntityName == null || SiegeMergeSettlementSimType == null)
                return string.Empty;
            try
            {
                object entity = SandboxAccess.TryGetSimulationEntity(settlementGuid);
                if (entity == null || !SiegeMergeSettlementSimType.IsInstanceOfType(entity)) return string.Empty;
                object nameInfo = FiSiegeMergeSettlementEntityName.GetValue(entity);
                return nameInfo is EntityNameInfo info ? GetSiegeMergeFullName(info) : string.Empty;
            }
            catch (Exception)
            {
                CaptureDiagnostics.Unavailable();
                return string.Empty;
            }
        }

        // =========================================================================================
        // Per-field merge helpers
        // =========================================================================================
        /// <summary>
        /// v0.6.7 (B-H2): L1 (<c>Simulation.World.SiegeInfo</c>) is the simulation-authoritative mirror the UI
        /// frame is copied from, so a real L1 zero (e.g. every militia unit dead) must never be overwritten by a
        /// lagging non-zero UI value. Only use a matching source and preserve signed values, including a real -1.
        /// </summary>
        private static float? MergeSiegeFloat(FixedPoint? value)
            => value.HasValue ? NativeValue.Number(value.Value) : null;

        /// <summary>Empire/tile indices: L1 is authoritative when populated, then valid UI, else -1.</summary>
        private static int MergeSiegeIndex(bool hasL1, int l1Value, bool hasUi, int uiValue)
        {
            if (hasL1) return l1Value;
            return hasUi ? uiValue : -1;
        }

        private static void AddSiegeGuidUnique(List<ulong> list, ulong guid, bool insertFirst)
        {
            if (list == null || guid == 0UL || list.Contains(guid)) return;
            if (insertFirst) list.Insert(0, guid);
            else list.Add(guid);
        }

        // =========================================================================================
        // The merge itself
        // =========================================================================================
        /// <summary>
        /// Builds one viewer-filtered siege DTO from the UI row (optional) and the matched L1 row (optional).
        /// The caller already classified the viewer role (the row is dropped when the role is empty).
        /// Returns null when the row cannot be emitted (invalid tile / missing world snapshot).
        /// </summary>
        private static SiegeSummaryDto BuildSiegeMergeRow(
            SiegeInfo? uiRow,
            SiegeMergeL1Row l1Row,
            int uiIndex,
            bool uiFrameZeroed,
            int viewerEmpireIndex,
            string viewerRole,
            bool participant,
            bool tileVisible,
            AIGameSnapshot gameSnap,
            AIWorldSnapshot worldSnap,
            AIBattleSnapshot battleSnapshot,
            int battleCount,
            UIGameSnapshot.Data uiGameData,
            EmpireCompleteHumanView view)
        {
            bool hasUi = uiRow.HasValue;
            bool hasL1 = l1Row != null;
            SiegeInfo ui = hasUi ? uiRow.Value : default;
            int poolIndex = hasL1 ? l1Row.PoolIndex : uiIndex;
            // v0.6.7 (B-H2): the L1/UI action flags are role-specific: OnBeforeSynchronization writes
            // CanLaunchAssault from Battle.CanEmpireLaunchAssault(MainBesieger) and CanLaunchSortie from
            // Battle.CanEmpireLaunchSortie(MainDefender). The viewer-scoped engine predicates are preferred;
            // the raw fallback must never hand the besieger's assault flag to the defender (or vice versa).
            bool viewerIsBesieger = string.Equals(viewerRole, BattlePhase.ViewerRoleBesieger, StringComparison.OrdinalIgnoreCase);
            bool viewerIsDefender = string.Equals(viewerRole, BattlePhase.ViewerRoleDefender, StringComparison.OrdinalIgnoreCase);

            // ---- identity (L1 is the simulation-authoritative mirror) ----
            ulong siegeGuid = hasL1 ? l1Row.SiegeGuid : (hasUi ? (ulong)ui.SiegeGuid : 0UL);
            ulong settlementGuid = hasL1 ? l1Row.SettlementGuid : (hasUi ? (ulong)ui.SettlementGuid : 0UL);
            int tileIndex = MergeSiegeIndex(hasL1, hasL1 ? l1Row.Info.TileIndex : -1, hasUi, hasUi ? ui.TileIndex : -1);
            if (tileIndex < 0 || worldSnap == null || worldSnap.Tiles == null || tileIndex >= worldSnap.Tiles.Length)
                return null;
            int besiegerEmpireIndex = MergeSiegeIndex(hasL1, hasL1 ? l1Row.Info.BesiegerEmpireIndex : -1, hasUi, hasUi ? ui.BesiegerEmpireIndex : -1);
            int defenderEmpireIndex = MergeSiegeIndex(hasL1, hasL1 ? l1Row.Info.DefenderEmpireIndex : -1, hasUi, hasUi ? ui.DefenderEmpireIndex : -1);
            int originalOwnerEmpireIndex = MergeSiegeIndex(hasL1, hasL1 ? l1Row.Info.OriginalOwnerEmpireIndex : -1, hasUi, hasUi ? ui.OriginalOwnerEmpireIndex : -1);
            SiegeStates siegeState = hasL1 ? l1Row.Info.SiegeState : SiegeStates.None;
            if (!hasL1 && hasUi) siegeState = ui.SiegeState;

            // ---- L1 object graph: only participants may read/recompute participant-only fields ----
            object simSiege = participant ? TryResolveSiegeMergeSimSiege(l1Row, uiRow) : null;
            object simBattle = null;
            if (simSiege != null && FiSiegeMergeSiegeBattle != null)
            {
                try
                {
                    simBattle = FiSiegeMergeSiegeBattle.GetValue(simSiege);
                }
                catch
                {
                    simBattle = null;
                }
            }
            if (simBattle != null && SiegeMergeBattleSimType != null && !SiegeMergeBattleSimType.IsInstanceOfType(simBattle))
                simBattle = null;

            ulong battleGuid = 0UL;
            bool? canLaunchAssault = null;
            bool? canLaunchSortie = null;
            bool? waitingForBesiegerFirstAction = null;
            bool uiRowLooksZeroed = hasUi && IsSiegeMergeUiRowLooksZeroed(ui);
            SiegeInfo? source = hasL1 ? (SiegeInfo?)l1Row.Info : !uiFrameZeroed && !uiRowLooksZeroed ? uiRow : null;
            string siegeEngineFailureFlags = null;
            int? siegeEnginesCount = null;
            string nextSiegeEngineName = null;
            decimal? nextSiegeEngineCost = null;
            int? spawnedSiegeEngineCount = null;
            int battleIndex = -1;
            ulong besiegerArmyGuid = 0UL;
            bool? isCityBreached = null, militiaFatigueMaxSpeedScaled = null;
            float? militiaFatigueMax = null;
            if (participant)
            {
                battleGuid = hasL1
                    ? l1Row.BattleGuid
                    : (hasUi ? (ulong)ui.BattleGuid : 0UL);
                // Simulation.Battle owns a separate GUID. Preserve the
                // original L1 row if the live link cannot be read, but never
                // merge facts from a known different battle.
                ulong? liveId=BattleRoundReader.NativeBattleGuid(simBattle);
                if (liveId>0UL && battleGuid!=0UL && liveId!=battleGuid)return null;
                if (battleGuid==0UL || liveId!=battleGuid)simBattle=null;

                bool? engineCanLaunchAssault = TryCallSiegeMergeBattleBool(MiSiegeMergeCanLaunchAssault, simBattle, viewerEmpireIndex);
                bool? engineCanLaunchSortie = TryCallSiegeMergeBattleBool(MiSiegeMergeCanLaunchSortie, simBattle, viewerEmpireIndex);
                bool? engineWaitingForFirstAction = TryCallSiegeMergeBattleBool(MiSiegeMergeWaitingForBesiegerFirstAction, simBattle, viewerEmpireIndex);
                canLaunchAssault = engineCanLaunchAssault ?? (viewerIsBesieger ? source?.CanLaunchAssault : null);
                canLaunchSortie = engineCanLaunchSortie ?? (viewerIsDefender ? source?.CanLaunchSortie : null);
                waitingForBesiegerFirstAction = engineWaitingForFirstAction ?? source?.WaitingForBesiegerFirstAction;
                if (source.HasValue) siegeEngineFailureFlags=source.Value.SiegeEngineFailureFlags.ToString();

                if (TryReadSiegeMergeEngineCount(simSiege, out int engineCount)) siegeEnginesCount = engineCount;
                TryReadSiegeMergeNextEngine(simSiege, besiegerEmpireIndex, out nextSiegeEngineName, out nextSiegeEngineCost);
                if (TryReadSiegeMergeSpawnedEngineCount(simBattle, out int spawnedCount)) spawnedSiegeEngineCount = spawnedCount;
                isCityBreached = TryReadIsCityBreached(settlementGuid); TryReadMilitiaFatigueMax(out militiaFatigueMax, out militiaFatigueMaxSpeedScaled);

                battleIndex = FindBattleIndexForGuid(battleSnapshot, battleCount, battleGuid);
                besiegerArmyGuid = hasL1
                    ? l1Row.Info.BesiegerArmyGUID
                    : (hasUi ? ui.BesiegerArmyGUID : 0UL);
            }

            // Never mix quantities from different frames. A zeroed UI fallback
            // cannot tell a true zero from an unavailable reading.
            float? settlementFortification = MergeSiegeFloat(source?.SettlementFortification);
            float? siegeWorksStock = MergeSiegeFloat(source?.SiegeWorksStock);
            float? siegeWorksNet = MergeSiegeFloat(source?.SiegeWorksNet);
            float? siegeWorksMax = MergeSiegeFloat(source?.SiegeWorksMax);
            int? currentMilitiaCount = source?.CurrentMilitiaCount;
            float? militiaFatigueStock = MergeSiegeFloat(source?.MilitiaFatigueStock);
            float? militiaFatigueNet = MergeSiegeFloat(source?.MilitiaFatigueNet);
            float? militiaMaximumSize = MergeSiegeFloat(source?.MilitiaMaximumSize);
            float? besiegersCombatStrength = MergeSiegeFloat(source?.BesiegersCombatStrength);
            float? defendersCombatStrength = MergeSiegeFloat(source?.DefendersCombatStrength);

            // ---- names: a valid UI value wins (localized / fortification improvement), L1 + L1 settlement are fillers ----
            string uiSettlementName = hasUi ? GetSiegeMergeFullName(ui.SettlementEntityName) : string.Empty;
            string l1SettlementName = hasL1 ? GetSiegeMergeFullName(l1Row.Info.SettlementEntityName) : string.Empty;
            string settlementName = !string.IsNullOrEmpty(uiSettlementName) ? uiSettlementName : l1SettlementName;
            if (string.IsNullOrEmpty(settlementName))
                settlementName = ResolveSiegeMergeSimSettlementName(settlementGuid);
            if (string.IsNullOrEmpty(settlementName) && settlementGuid != 0UL)
            {
                var ownSettlement = FindOwnSettlementDto(view, settlementGuid);
                if (ownSettlement != null) settlementName = ownSettlement.Name ?? string.Empty;
            }

            StaticString militiaDefinitionName = source?.MilitiaDefinitionName ?? StaticString.Empty;
            StaticString fortificationDefinitionName = source?.FortificationImprovementDefinitionName ?? StaticString.Empty;

            string dataSource;
            if (hasL1 && hasUi) dataSource = uiRowLooksZeroed ? SiegeMergeSourceL1 : SiegeMergeSourceMerged;
            else if (hasL1) dataSource = SiegeMergeSourceL1;
            else dataSource = SiegeMergeSourceUi;

            // A visible observer receives no command handle. Only retain the local display join
            // if the battle and both public participants survive the final visibility projection.
            if (!participant && tileVisible)
            {
                ulong candidate = hasL1 ? l1Row.BattleGuid : hasUi ? (ulong)ui.BattleGuid : 0;
                if (!hasL1 || !hasUi || ui.BattleGuid==0 || l1Row.BattleGuid==0 || ui.BattleGuid==l1Row.BattleGuid)
                    battleIndex=FindBattleIndexForGuid(battleSnapshot,battleCount,candidate);
            }
            var dto = new SiegeSummaryDto
            {
                SiegeGuid = participant ? siegeGuid : 0UL,
                BattleGuid = participant ? battleGuid : 0UL,
                SettlementGuid = settlementGuid,
                SettlementName = settlementName ?? string.Empty,
                SiegeState = siegeState.ToString(),
                TileIndex = tileIndex,
                Column = worldSnap.Tiles[tileIndex].WorldPosition.Column,
                Row = worldSnap.Tiles[tileIndex].WorldPosition.Row,
                BesiegerEmpireIndex = besiegerEmpireIndex,
                DefenderEmpireIndex = defenderEmpireIndex,
                OriginalOwnerEmpireIndex = originalOwnerEmpireIndex,
                ViewerRole = viewerRole ?? string.Empty,
                IsVisibleToViewer = participant || tileVisible,
                MainBesiegerEmpireIndex = besiegerEmpireIndex,
                MilitiaUnitsCount = currentMilitiaCount,
                SiegeEnginesCount = siegeEnginesCount,
                NextSiegeEngineName = nextSiegeEngineName,
                NextSiegeEngineCost = nextSiegeEngineCost,
                SpawnedSiegeEngineCount = spawnedSiegeEngineCount,
                SettlementFortification = settlementFortification,
                SettlementFortificationExact = source.HasValue ? NativeValue.Exact(source.Value.SettlementFortification) : null,
                SiegeWorksStock = siegeWorksStock,
                SiegeWorksNet = siegeWorksNet,
                SiegeWorksMax = siegeWorksMax,
                CurrentMilitiaCount = currentMilitiaCount,
                MilitiaFatigueStock = militiaFatigueStock,
                MilitiaFatigueNet = militiaFatigueNet,
                // MR-11: live Battle.GetMaximumMilitiaFatigueStock() / 100 * DefaultGameSpeedMultiplier; fail closed to null.
                MilitiaFatigueMax = militiaFatigueMax,
                MilitiaFatigueMaxSpeedScaled = militiaFatigueMaxSpeedScaled,
                MilitiaMaximumSize = militiaMaximumSize,
                IsCityBreached = isCityBreached,
                SiegeAssaultReason = participant ? SiegeSummaryDto.FormatSiegeAssaultReason(canLaunchAssault, viewerIsBesieger, spawnedSiegeEngineCount ?? siegeEnginesCount, isCityBreached, siegeState.ToString()) : null,
                TurnsUntilMilitiaLoss = participant ? SiegeSummaryDto.ComputeTurnsUntilMilitiaLoss(militiaFatigueStock, militiaFatigueNet) : null,
                BesiegersCombatStrength = besiegersCombatStrength,
                BesiegersCombatStrengthExact = source.HasValue ? NativeValue.Exact(source.Value.BesiegersCombatStrength) : null,
                DefendersCombatStrength = defendersCombatStrength,
                DefendersCombatStrengthExact = source.HasValue ? NativeValue.Exact(source.Value.DefendersCombatStrength) : null,
                MilitiaDefinitionName = militiaDefinitionName.ToString(),
                FortificationImprovementDefinitionName = fortificationDefinitionName.ToString(),
                CanLaunchSortie = canLaunchSortie,
                CanLaunchAssault = canLaunchAssault,
                WaitingForBesiegerFirstAction = waitingForBesiegerFirstAction,
                SiegeEngineFailureFlags = siegeEngineFailureFlags,
                NativeBattleIndex = battleIndex >= 0 ? (int?)battleIndex : null,
                BesiegerArmyGuid = besiegerArmyGuid,
                SiegeDataSource = dataSource,
                SiegeDataStale = !hasL1 && (uiFrameZeroed || !hasUi || uiRowLooksZeroed)
            };
            if (!string.IsNullOrEmpty(dto.MilitiaDefinitionName))
                dto.MilitiaLocalizedName = LocalizationResolver.LocalizeConstructible(militiaDefinitionName);
            if (!string.IsNullOrEmpty(dto.FortificationImprovementDefinitionName))
            {
                dto.FortificationLocalizedName = LocalizationResolver.LocalizeConstructible(fortificationDefinitionName);
                if (string.IsNullOrEmpty(dto.FortificationLocalizedName))
                    dto.FortificationLocalizedName = dto.FortificationImprovementDefinitionName;
            }

            // v0.6.7 (B-H5): a visible third party only gets the public siege summary. Works / fatigue /
            // strengths / militia composition / engine counts are participant-only per
            // BridgeViewerSafetyRules.CanExposeSiegeFullFields; fail closed to the DTO's documented
            // null / empty defaults for participant-only measurements.
            if (!BridgeViewerSafetyRules.CanExposeSiegeFullFields(viewerRole))
            {
                dto.SettlementFortification = null;
                dto.SettlementFortificationExact = null;
                dto.CurrentMilitiaCount = dto.MilitiaUnitsCount = null;
                dto.SiegeWorksStock = null;
                dto.SiegeWorksNet = null;
                dto.SiegeWorksMax = null;
                dto.MilitiaFatigueStock = null;
                dto.MilitiaFatigueNet = null;
                dto.MilitiaFatigueMax = null;
                dto.MilitiaFatigueMaxSpeedScaled = dto.IsCityBreached = null;
                dto.SiegeAssaultReason = null; dto.TurnsUntilMilitiaLoss = null;
                dto.MilitiaMaximumSize = null;
                dto.BesiegersCombatStrength = null;
                dto.BesiegersCombatStrengthExact = null;
                dto.DefendersCombatStrength = null;
                dto.DefendersCombatStrengthExact = null;
                dto.SiegeEnginesCount = null;
                dto.NextSiegeEngineName = null;
                dto.NextSiegeEngineCost = null;
                dto.SpawnedSiegeEngineCount = null;
                dto.MilitiaDefinitionName = string.Empty;
                dto.MilitiaLocalizedName = string.Empty;
            }

            // ---- army cross-references: participant = public siege participants; third party = visible armies only ----
            if (participant)
            {
                AddSiegeMergeSimArmyGuids(simSiege, dto.BesiegingArmyGuids, dto.DefendingArmyGuids);
            }
            if (uiGameData?.ArmyInfo.Data != null)
            {
                int armyInfoCount = Math.Min(uiGameData.ArmyInfo.Length, uiGameData.ArmyInfo.Data.Length);
                for (int a = 0; a < armyInfoCount; a++)
                {
                    var armyInfo = uiGameData.ArmyInfo.Data[a];
                    // v0.6.7 (B-M3): ArmyInfo.SiegeInfoIndex is the L1 Siege pool index
                    // (Battle.IncludeParticipant: Army.SiegeInfoIndex = Siege.PoolAllocationIndex). Accepting the
                    // UI array index as an alias cross-attached the armies of a different siege whenever the two
                    // indices differed; match the simulation pool index only.
                    if (armyInfo.PoolAllocationIndex<0 || armyInfo.PoolAllocationIndex!=a || armyInfo.SiegeInfoIndex != poolIndex) continue;
                    ulong armyGuid = armyInfo.SimulationEntityGUID;
                    if (!SandboxAccess.IsArmyLiveInSandbox(armyGuid)) continue;
                    if (!participant)
                    {
                        if (!tileVisible) continue;
                        if (armyInfo.TileIndex < 0 || armyInfo.TileIndex>=worldSnap.Tiles.Length ||
                            gameSnap?.ExplorationMap==null || armyInfo.TileIndex>=gameSnap.ExplorationMap.Length ||
                            gameSnap.VisibilityMap==null || armyInfo.TileIndex>=gameSnap.VisibilityMap.Length ||
                            !gameSnap.IsPositionExploredFor(armyInfo.TileIndex,viewerEmpireIndex) ||
                            !gameSnap.IsPositionVisibleFor(armyInfo.TileIndex,viewerEmpireIndex))
                            continue;
                        if (IsArmyInvisibleToViewer(gameSnap, armyGuid, viewerEmpireIndex)) continue;
                    }
                    if(dto.BesiegingArmyGuids.Contains(armyGuid) || dto.DefendingArmyGuids.Contains(armyGuid))continue;
                    if(besiegerEmpireIndex>=0 && armyInfo.EmpireIndex==besiegerEmpireIndex)
                        AddSiegeGuidUnique(dto.BesiegingArmyGuids,armyGuid,insertFirst:false);
                    else if(defenderEmpireIndex>=0 && armyInfo.EmpireIndex==defenderEmpireIndex)
                        AddSiegeGuidUnique(dto.DefendingArmyGuids,armyGuid,insertFirst:false);
                }
            }
            if (participant)
            {
                if (SandboxAccess.IsArmyLiveInSandbox(dto.BesiegerArmyGuid) && !dto.DefendingArmyGuids.Contains(dto.BesiegerArmyGuid))
                    AddSiegeGuidUnique(dto.BesiegingArmyGuids, dto.BesiegerArmyGuid, insertFirst: true);
                else dto.BesiegerArmyGuid = 0UL;
            }
            else
            {
                dto.BesiegerArmyGuid = 0UL;
            }
            return dto;
        }
    }
}
