using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Amplitude.Mercury;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        // IL-verified (LocalEmpire=False) nuclear readiness bindings on Amplitude.Mercury.Firstpass.dll:
        // - UnitCollection.IsLockedByBattle (bool property; ValidateOrderNuclearStrike rejects locked squadrons)
        // - SquadronActionHelper.FillNuclearFailuresPerUnit(Unit, ref SquadronActionFailureFlags)
        // - BombardmentHelper.GetNuclearFailureFlags(Squadron, int, out SimulationEntityGUID, out SquadronActionFailureFlags, out bool)
        private static readonly Type SimUnitCollectionTypeNuke = AccessTools.TypeByName("Amplitude.Mercury.Simulation.UnitCollection");
        private static readonly Type SimSquadronTypeNuke = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Squadron");
        private static readonly Type SimUnitTypeNuke = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Unit");
        private static readonly Type SimSquadronActionHelperTypeNuke = AccessTools.TypeByName("Amplitude.Mercury.Simulation.SquadronActionHelper");
        private static readonly Type SimBombardmentHelperTypeNuke = AccessTools.TypeByName("Amplitude.Mercury.Simulation.BombardmentHelper");
        private static readonly Type SimDistrictTypeNuke = AccessTools.TypeByName("Amplitude.Mercury.Simulation.District");
        private static readonly Type SimWorldMapsTypeNuke = AccessTools.TypeByName("Amplitude.Mercury.Simulation.World+Maps");
        private static readonly FieldInfo FiWorldMapsDistrictMapNuke = SimWorldMapsTypeNuke != null
            ? AccessTools.Field(SimWorldMapsTypeNuke, "DistrictMap")
            : null;

        private static readonly PropertyInfo PiSqIsLockedByBattleNuke = SimUnitCollectionTypeNuke != null
            ? AccessTools.Property(SimUnitCollectionTypeNuke, "IsLockedByBattle")
            : null;
        private static readonly PropertyInfo PiSqEmpireIndexNuke = SimSquadronTypeNuke != null
            ? AccessTools.Property(SimSquadronTypeNuke, "EmpireIndex")
            : null;
        private static readonly FieldInfo FiSqWorldPositionNuke = SimSquadronTypeNuke != null
            ? AccessTools.Field(SimSquadronTypeNuke, "WorldPosition")
            : null;
        private static readonly FieldInfo FiSqAttackRangeNuke = SimSquadronTypeNuke != null
            ? AccessTools.Field(SimSquadronTypeNuke, "AttackRange")
            : null;

        private static readonly MethodInfo MiFillNuclearFailuresPerUnit =
            SimSquadronActionHelperTypeNuke != null && SimUnitTypeNuke != null
                ? AccessTools.Method(
                    SimSquadronActionHelperTypeNuke,
                    "FillNuclearFailuresPerUnit",
                    new[] { SimUnitTypeNuke, typeof(SquadronActionFailureFlags).MakeByRefType() })
                : null;

        private static readonly MethodInfo MiGetNuclearFailureFlags =
            SimBombardmentHelperTypeNuke != null && SimSquadronTypeNuke != null
                ? AccessTools.Method(
                    SimBombardmentHelperTypeNuke,
                    "GetNuclearFailureFlags",
                    new[]
                    {
                        SimSquadronTypeNuke,
                        typeof(int),
                        typeof(SimulationEntityGUID).MakeByRefType(),
                        typeof(SquadronActionFailureFlags).MakeByRefType(),
                        typeof(bool).MakeByRefType()
                    })
                : null;

        private static readonly MethodInfo MiGetNuclearFailureFlagsByDistrict =
            SimBombardmentHelperTypeNuke != null && SimSquadronTypeNuke != null && SimDistrictTypeNuke != null
                ? AccessTools.Method(
                    SimBombardmentHelperTypeNuke,
                    "GetNuclearFailureFlags",
                    new[] { SimSquadronTypeNuke, SimDistrictTypeNuke })
                : null;

        private static bool TryEvaluateNuclearDistrictFlags(object simSq, ulong districtGuid, out SquadronActionFailureFlags flags)
        {
            flags = SquadronActionFailureFlags.None;
            if (simSq == null || districtGuid == 0UL || SimDistrictTypeNuke == null ||
                MiGetNuclearFailureFlagsByDistrict == null)
                return false;
            object simDistrict = SandboxAccess.TryGetRawSimulationEntityObject(districtGuid);
            if (simDistrict == null || !SimDistrictTypeNuke.IsInstanceOfType(simDistrict))
                return false;
            if (!(MiGetNuclearFailureFlagsByDistrict.Invoke(null, new[] { simSq, simDistrict }) is SquadronActionFailureFlags resolved))
                return false;
            flags = resolved;
            return true;
        }

        /// <summary>
        /// Pure target-status precedence helper matching native DepartmentOfDefense.ValidateOrderNuclearStrike:
        /// rejects out-of-range targets BEFORE GetNuclearFailureFlags, preserves 2-arg district fallback
        /// closing CannotNuclearStrikeSameTarget masking, and never exports foreign target GUIDs.
        /// </summary>
        internal static string ResolveNuclearTargetStatus(
            int distance,
            int maxRange,
            bool sqLockedByBattle,
            bool? targetExists,
            SquadronActionFailureFlags rawTargetFlags,
            bool hasKnownStrikeOnTile,
            bool usedTwoArgFallback,
            bool twoArgSucceeded,
            SquadronActionFailureFlags twoArgFlags,
            out bool? resolvedTargetExists,
            out SquadronActionFailureFlags? finalTargetFlags,
            out bool? canStrikeTarget,
            out string failureStatus)
        {
            resolvedTargetExists = null;
            finalTargetFlags = null;
            canStrikeTarget = null;
            failureStatus = null;

            if (distance > maxRange)
            {
                SquadronActionFailureFlags rangeFlags = SquadronActionFailureFlags.TargetOutOfRange;
                if (sqLockedByBattle)
                    rangeFlags |= SquadronActionFailureFlags.SquadronLockedByBattle;
                canStrikeTarget = false;
                return NativeFlags.Describe(rangeFlags);
            }

            resolvedTargetExists = targetExists;
            if (targetExists == true)
            {
                SquadronActionFailureFlags parsedTargetFlags = rawTargetFlags;
                if ((parsedTargetFlags & SquadronActionFailureFlags.CannotNuclearStrikeSameTarget) != 0 &&
                    !hasKnownStrikeOnTile)
                {
                    if (!usedTwoArgFallback || !twoArgSucceeded)
                    {
                        failureStatus = "Unavailable";
                        return null;
                    }
                    parsedTargetFlags = twoArgFlags;
                }
                if (sqLockedByBattle)
                    parsedTargetFlags |= SquadronActionFailureFlags.SquadronLockedByBattle;
                finalTargetFlags = parsedTargetFlags;
                string described = NativeFlags.Describe(parsedTargetFlags);
                canStrikeTarget = described == null
                    ? (bool?)null
                    : (bool?)(!sqLockedByBattle && parsedTargetFlags == SquadronActionFailureFlags.None);
                return described;
            }

            if (targetExists == false)
            {
                canStrikeTarget = false;
                return "NoTargetOnTile";
            }

            return null;
        }

        private static bool TryEvaluateNuclearDistrictFlags(object simSq, int tile, out SquadronActionFailureFlags flags)
        {
            flags = SquadronActionFailureFlags.None;
            if (simSq == null || tile < 0 || FiWorldMapsDistrictMapNuke == null)
                return false;
            var districtMap = FiWorldMapsDistrictMapNuke.GetValue(null) as SimulationEntityGUID[];
            if (districtMap == null || tile >= districtMap.Length)
                return false;
            return TryEvaluateNuclearDistrictFlags(simSq, (ulong)districtMap[tile], out flags);
        }

        private static NativeCombatQueryResponse InspectNuclearReadinessPreview(
            int viewer, NativeCombatQueryRequest q, EmpireCompleteHumanView before)
        {
            if (!q.SquadronGuid.HasValue || q.SquadronGuid.Value == 0UL ||
                (q.TileIndex.HasValue && q.TileIndex.Value < 0))
                return CombatPreviewFail(q, "InvalidRequest");

            ulong squadronGuid = q.SquadronGuid.Value;
            int? targetTile = q.TileIndex;

            var sqBefore = FieldIdentity.Squadron(before, squadronGuid);
            if (sqBefore == null)
                return CombatPreviewFail(q, "OutOfScope");

            if (targetTile.HasValue &&
                (!CombatPreviewChecks.ExploredTile(before, targetTile.Value) ||
                 !CombatPreviewChecks.VisibleTile(before, targetTile.Value)))
                return CombatPreviewFail(q, "OutOfScope");

            if (SimSquadronTypeNuke == null || SimUnitTypeNuke == null || PiSqEmpireIndexNuke == null ||
                PiSqIsLockedByBattleNuke == null || MiFillNuclearFailuresPerUnit == null ||
                (targetTile.HasValue && (MiGetNuclearFailureFlags == null || FiSqWorldPositionNuke == null || FiSqAttackRangeNuke == null)))
                return CombatPreviewFail(q, "Unavailable");

            List<NuclearReadinessUnitDto> units = null;
            int? targetCol = null;
            int? targetRow = null;
            bool? targetExists = null;
            string targetFailureFlags = null;
            SquadronActionFailureFlags? finalTargetFlags = null;
            bool? canStrikeTarget = null;
            string failureStatus = null;

            bool ran = PreviewLockRetry.TryMainThreadLocked(() =>
            {
                units = null;
                targetCol = null;
                targetRow = null;
                targetExists = null;
                targetFailureFlags = null;
                finalTargetFlags = null;
                canStrikeTarget = null;
                failureStatus = null;

                if (!CombatPreviewMatchCurrent(q))
                {
                    failureStatus = "Stale";
                    return false;
                }

                if (!CompleteHumanStateExtractor.TryOwnCollection(viewer, squadronGuid, sqBefore.TileIndex, true, out var roster) ||
                    roster == null)
                {
                    failureStatus = "Stale";
                    return false;
                }

                object simSq = SandboxAccess.TryGetSimulationEntity(squadronGuid);
                if (simSq == null || !SimSquadronTypeNuke.IsInstanceOfType(simSq) ||
                    !(PiSqEmpireIndexNuke.GetValue(simSq, null) is int sqOwner) || sqOwner != viewer)
                {
                    failureStatus = "OutOfScope";
                    return false;
                }

                if (!(PiSqIsLockedByBattleNuke.GetValue(simSq, null) is bool sqLockedByBattle))
                {
                    failureStatus = "Unavailable";
                    return false;
                }

                WorldPosition sqPos = default(WorldPosition);
                if (FiSqWorldPositionNuke != null)
                {
                    if (!(FiSqWorldPositionNuke.GetValue(simSq) is WorldPosition livePos) ||
                        !livePos.IsWorldPositionValid() || livePos.ToTileIndex() != sqBefore.TileIndex)
                    {
                        failureStatus = "Stale";
                        return false;
                    }
                    sqPos = livePos;
                }

                var unitList = new List<NuclearReadinessUnitDto>(roster.Count);
                foreach (var kvp in roster.OrderBy(k => k.Key))
                {
                    ulong unitGuid = kvp.Key;
                    object simUnit = kvp.Value;
                    if (unitGuid == 0UL || simUnit == null || !SimUnitTypeNuke.IsInstanceOfType(simUnit))
                    {
                        failureStatus = "Stale";
                        return false;
                    }

                    // FillNuclearFailuresPerUnit takes `ref SquadronActionFailureFlags` (ORs into it).
                    object[] unitArgs = { simUnit, SquadronActionFailureFlags.None };
                    MiFillNuclearFailuresPerUnit.Invoke(null, unitArgs);
                    string flagsDesc = null;
                    bool? canLaunch = null;
                    if (unitArgs[1] is SquadronActionFailureFlags parsedUnitFlags)
                    {
                        if (sqLockedByBattle)
                            parsedUnitFlags |= SquadronActionFailureFlags.SquadronLockedByBattle;
                        flagsDesc = NativeFlags.Describe(parsedUnitFlags);
                        canLaunch = flagsDesc == null
                            ? (bool?)null
                            : (bool?)(!sqLockedByBattle && parsedUnitFlags == SquadronActionFailureFlags.None);
                    }

                    unitList.Add(new NuclearReadinessUnitDto
                    {
                        UnitGuid = unitGuid,
                        FailureFlags = flagsDesc,
                        CanLaunch = canLaunch
                    });
                }

                if (targetTile.HasValue)
                {
                    int tile = targetTile.Value;
                    var game = AISnapshots.Game;
                    var world = AISnapshots.World;
                    if (game == null || world?.Tiles == null || tile < 0 || tile >= world.Tiles.Length)
                    {
                        failureStatus = "Stale";
                        return false;
                    }
                    // Strict live FoW gate: explored AND currently visible to this viewer.
                    if (!game.IsPositionExploredFor(tile, viewer) || !game.IsPositionVisibleFor(tile, viewer))
                    {
                        failureStatus = "OutOfScope";
                        return false;
                    }

                    CombatPreviewTryTileCoords(world, tile, out targetCol, out targetRow);

                    // Match native DepartmentOfDefense.ValidateOrderNuclearStrike: reject out-of-range
                    // targets BEFORE calling GetNuclearFailureFlags (which never checks range).
                    if (!(FiSqAttackRangeNuke.GetValue(simSq) is Amplitude.Framework.Simulation.Property attackRangeProp))
                    {
                        failureStatus = "Unavailable";
                        return false;
                    }
                    int maxRange = (int)attackRangeProp.Value;
                    int distance = new WorldPosition(tile).GetDistance(sqPos);
                    if (distance > maxRange)
                    {
                        targetFailureFlags = ResolveNuclearTargetStatus(
                            distance, maxRange, sqLockedByBattle,
                            null, SquadronActionFailureFlags.None,
                            false, false, false, SquadronActionFailureFlags.None,
                            out targetExists, out finalTargetFlags, out canStrikeTarget, out failureStatus);
                    }
                    else
                    {
                        // Out targetGUID is intentionally NOT exported so foreign district GUIDs never leak.
                        object[] targetArgs =
                        {
                            simSq,
                            tile,
                            new SimulationEntityGUID(0UL),
                            SquadronActionFailureFlags.None,
                            false
                        };
                        MiGetNuclearFailureFlags.Invoke(null, targetArgs);
                        bool? rawExists = targetArgs[4] is bool te ? (bool?)te : null;
                        bool hasRawFlags = rawExists == true && targetArgs[3] is SquadronActionFailureFlags;
                        if (rawExists == true && !hasRawFlags)
                        {
                            targetExists = true;
                            targetFailureFlags = null;
                            canStrikeTarget = null;
                        }
                        else
                        {
                            SquadronActionFailureFlags rawFlags = hasRawFlags
                                ? (SquadronActionFailureFlags)targetArgs[3]
                                : SquadronActionFailureFlags.None;
                            bool hasKnownStrike = hasRawFlags &&
                                (rawFlags & SquadronActionFailureFlags.CannotNuclearStrikeSameTarget) != 0 &&
                                CombatPreviewChecks.HasKnownNuclearStrikeOnTile(before, tile);
                            bool usedTwoArgFallback = false;
                            bool twoArgSucceeded = false;
                            SquadronActionFailureFlags parsedTargetFlags = rawFlags;
                            if (hasRawFlags &&
                                (rawFlags & SquadronActionFailureFlags.CannotNuclearStrikeSameTarget) != 0 &&
                                !hasKnownStrike)
                            {
                                // A-P1-1 / A-P2-1: The 5-arg overload early-returns CannotNuclearStrikeSameTarget BEFORE
                                // checking diplomatic/own-empire/health rules, while still populating out targetArgs[2]
                                // (District SimulationEntityGUID). Unless an own or already-exposed strike targets this tile,
                                // resolve the District directly via targetArgs[2] (falling back to World.Maps.DistrictMap[tile]
                                // only if invalid/0) and invoke the 2-arg GetNuclearFailureFlags(Squadron, District) directly
                                // (fail-closed to Unavailable if lookup or binding fails).
                                usedTwoArgFallback = true;
                                ulong targetGuid = targetArgs[2] is SimulationEntityGUID g ? (ulong)g : 0UL;
                                twoArgSucceeded = (targetGuid != 0UL &&
                                                   TryEvaluateNuclearDistrictFlags(simSq, targetGuid, out parsedTargetFlags)) ||
                                                  TryEvaluateNuclearDistrictFlags(simSq, tile, out parsedTargetFlags);
                            }
                            targetFailureFlags = ResolveNuclearTargetStatus(
                                distance, maxRange, sqLockedByBattle,
                                rawExists, rawFlags,
                                hasKnownStrike, usedTwoArgFallback, twoArgSucceeded, parsedTargetFlags,
                                out targetExists, out finalTargetFlags, out canStrikeTarget, out failureStatus);
                            if (failureStatus != null)
                                return false;
                        }
                    }
                }

                units = unitList;
                return true;
            }, out bool mutexBusy, out bool dispatchBusy, q.LoadId);

            if (!ran)
            {
                if (failureStatus != null)
                    return CombatPreviewFail(q, failureStatus);
                return CombatPreviewFail(q, (mutexBusy || dispatchBusy) ? "DispatchUnavailable" : "Stale");
            }
            if (failureStatus != null || units == null)
                return CombatPreviewFail(q, failureStatus ?? "Unavailable");

            var after = SnapshotSyncHook.GetEmpireHumanView(viewer, includeHexes: targetTile.HasValue, fresh: true);
            if (after == null || after.Meta.SandboxFrame < before.Meta.SandboxFrame)
                return CombatPreviewFail(q, "Stale");

            var sqAfter = FieldIdentity.Squadron(after, squadronGuid);
            if (sqAfter?.Units == null)
                return CombatPreviewFail(q, "Stale");
            for (int i = 0; i < units.Count; i++)
            {
                ulong uid = units[i].UnitGuid;
                if (!sqAfter.Units.Exists(u => u != null && u.UnitGuid == uid))
                    return CombatPreviewFail(q, "Stale");
            }

            // UI-modal-aligned (SquadronNuclearStrikeCursor.MessageModalWindow_AcceptDeclareWarAndPostOrder):
            // BombardmentHelper sets DiplomaticAbilityCannotNuclearStrike (1UL << 31) when declaring war
            // is required to strike (vs DiplomaticAbilityCannotAttackAlly, 1UL << 32, for Allies/Vassals/Truces).
            // WillDeclareWar is true iff DiplomaticAbilityCannotNuclearStrike on a known major,
            // false otherwise, and null when out-of-range, unmet, or targetExists != true.
            bool? willDeclareWar = null;
            if (targetTile.HasValue && targetExists == true && finalTargetFlags.HasValue)
            {
                bool? scopedWar = CombatPreviewChecks.EvaluateNuclearAutoWar(after, targetTile.Value, targetFailureFlags);
                if (scopedWar.HasValue)
                {
                    willDeclareWar = scopedWar.Value &&
                        finalTargetFlags.Value == SquadronActionFailureFlags.DiplomaticAbilityCannotNuclearStrike;
                }
            }

            var dto = new NuclearReadinessPreviewDto
            {
                SquadronGuid = squadronGuid,
                Units = units,
                TargetTileIndex = targetTile,
                TargetColumn = targetTile.HasValue ? targetCol : null,
                TargetRow = targetTile.HasValue ? targetRow : null,
                TargetExists = targetTile.HasValue ? targetExists : null,
                TargetFailureFlags = targetTile.HasValue ? targetFailureFlags : null,
                CanStrikeTarget = targetTile.HasValue ? canStrikeTarget : null,
                WillDeclareWar = willDeclareWar
            };

            var resp = new NativeCombatQueryResponse
            {
                Selection = q,
                SandboxFrame = after.Meta.SandboxFrame,
                Succeeded = true,
                RequestStatus = "Ok",
                NuclearReadiness = dto
            };
            return CombatPreviewFinalize(before, after, q, resp);
        }
    }
}
