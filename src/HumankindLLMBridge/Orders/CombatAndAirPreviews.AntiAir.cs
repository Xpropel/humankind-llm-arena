using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using Amplitude;
using Amplitude.Framework.Simulation;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;
using Stopwatch = System.Diagnostics.Stopwatch;
using AIGameSnapshot = Amplitude.Mercury.Interop.AI.GameSnapshot;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using AIWorldSnapshot = Amplitude.Mercury.Interop.AI.WorldSnapshot;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        private static bool SameLiveAntiAirCenter(AIGameSnapshot game, AIWorldSnapshot world, int viewer, int owner,
            TerritoryCompleteState input, ulong district)
        {
            int index = input.TerritoryIndex, admin = input.AdminCenterTileIndex, center = input.SettlementCenterTileIndex;
            if (game?.ExplorationMap == null || game.MajorEmpires == null || viewer < 0 || viewer >= game.MajorEmpires.Length ||
                owner < 0 || owner >= game.MajorEmpires.Length || game.MajorEmpires[viewer]?.EmpireIndex != viewer ||
                game.MajorEmpires[owner]?.EmpireIndex != owner || world?.Territories == null || index < 0 ||
                index >= world.Territories.Length || world.TerritoryInfo == null || index >= world.TerritoryInfo.Length ||
                world.TileInfo == null || admin < 0 || admin >= world.TileInfo.Length || admin >= game.ExplorationMap.Length ||
                center < 0 || center == admin || center >= game.ExplorationMap.Length || center >= world.TileInfo.Length ||
                !game.IsPositionExploredFor(admin, viewer) || !game.IsPositionExploredFor(center, viewer) ||
                world.TileInfo[admin].TerritoryIndex != index || world.TileInfo[center].TerritoryIndex == index) return false;
            var area = world.Territories[index];
            var info = world.TerritoryInfo[index];
            var city = area?.Settlement;
            if (city == null || city.Empire?.EmpireIndex != owner || city.SettlementStatus != SettlementStatuses.City ||
                (ulong)city.SimulationEntityGUID != input.SettlementGuid || city.TileIndex != center ||
                area.TerritoryIndex != index || info.TerritoryIndex != index || info.EmpireIndex != owner ||
                info.SettlementGUID != input.SettlementGuid || info.AdministrativeDistrictGUID != district ||
                info.AdministrativeDistrictTileIndex != admin) return false;
            if (owner == viewer)
                return CompleteHumanStateExtractor.IsVisibleCityPlacement(game, world, viewer,
                    input.SettlementGuid, admin, out var site) && site == index;
            if (game.VisibilityMap == null || admin >= game.VisibilityMap.Length || center >= game.VisibilityMap.Length ||
                !game.IsPositionVisibleFor(admin, viewer) || !game.IsPositionVisibleFor(center, viewer) ||
                !CombatPreviewLiveKnowsMajor(game, viewer, owner) || area.TileIndexes == null ||
                area.TileIndexes.Length != input.TotalTileCount) return false;
            return CombatPreviewTerritoryFullyLiveVisible(game, world, index, viewer);
        }

        // ---- Visible-only foreign Anti-Air L1 handles (zero stealth-army presence oracle) ----
        private static readonly Type AaSandboxType = AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly Type AaWorldType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.World");
        private static readonly Type AaTerritoryType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Territory");
        private static readonly Type AaDistrictType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.District");
        private static readonly Type AaUnitType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Unit");
        private static readonly Type AaUnitCollectionType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.UnitCollection");
        private static readonly Type AaArmyType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Army");
        private static readonly Type AaEmpireType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Empire");
        private static readonly Type AaMajorEmpireType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");
        private static readonly Type AaStealthType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.StealthAncillary");
        private static readonly Type AaSimEvalType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.SimulationEvaluator");
        private static readonly Type AaWorkerType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.AntiAirBreakdownWorker");
        private static readonly Type AaBreakdownSourcesType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.BreakdownSources");
        private static readonly Type AaTypesEnum = AaBreakdownSourcesType != null
            ? AaBreakdownSourcesType.GetNestedType("AntiAirTypes", BindingFlags.Public | BindingFlags.NonPublic)
            : null;
        private static readonly object AaTypeDistrict = AaTypesEnum != null ? Enum.Parse(AaTypesEnum, "District") : null;
        private static readonly object AaTypeUnit = AaTypesEnum != null ? Enum.Parse(AaTypesEnum, "Unit") : null;

        private static readonly FieldInfo FiAaSandboxWorld = AaSandboxType != null ? AccessTools.Field(AaSandboxType, "World") : null;
        private static readonly FieldInfo FiAaSandboxSimEval = AaSandboxType != null ? AccessTools.Field(AaSandboxType, "SimulationEvaluator") : null;
        private static readonly FieldInfo FiAaWorldTerritories = AaWorldType != null ? AccessTools.Field(AaWorldType, "Territories") : null;
        private static readonly FieldInfo FiAaWorldTerritoryInfo = AaWorldType != null ? AccessTools.Field(AaWorldType, "TerritoryInfo") : null;
        private static readonly FieldInfo FiAaTerrDistricts = AaTerritoryType != null ? AccessTools.Field(AaTerritoryType, "Districts") : null;
        private static readonly FieldInfo FiAaTerrPatrollingUnits = AaTerritoryType != null ? AccessTools.Field(AaTerritoryType, "PatrollingUnits") : null;
        private static readonly FieldInfo FiAaTerrArmies = AaTerritoryType != null ? AccessTools.Field(AaTerritoryType, "Armies") : null;
        private static readonly FieldInfo FiAaDistrictAntiAir = AaDistrictType != null ? AccessTools.Field(AaDistrictType, "AntiAirCombatStrength") : null;
        private static readonly FieldInfo FiAaUnitAntiAir = AaUnitType != null ? AccessTools.Field(AaUnitType, "AntiAirCombatStrength") : null;
        private static readonly FieldInfo FiAaUnitCollectionRef = AaUnitType != null ? AccessTools.Field(AaUnitType, "UnitCollection") : null;
        private static readonly PropertyInfo PiAaRefUnitCollectionEntity = FiAaUnitCollectionRef != null
            ? FiAaUnitCollectionRef.FieldType.GetProperty("Entity", BindingFlags.Public | BindingFlags.Instance)
            : null;
        private static readonly FieldInfo FiAaUcEmpireRef = AaUnitCollectionType != null ? AccessTools.Field(AaUnitCollectionType, "Empire") : null;
        private static readonly PropertyInfo PiAaRefEmpireEntity = FiAaUcEmpireRef != null
            ? FiAaUcEmpireRef.FieldType.GetProperty("Entity", BindingFlags.Public | BindingFlags.Instance)
            : null;
        private static readonly FieldInfo FiAaUcUnits = AaUnitCollectionType != null ? AccessTools.Field(AaUnitCollectionType, "Units") : null;
        private static readonly FieldInfo FiAaUcWorldPos = AaUnitCollectionType != null ? AccessTools.Field(AaUnitCollectionType, "WorldPosition") : null;
        private static readonly PropertyInfo PiAaArmyIsLocked = AaArmyType != null ? AccessTools.Property(AaArmyType, "IsLocked") : null;
        private static readonly FieldInfo FiAaEmpireIndex = AaEmpireType != null ? AccessTools.Field(AaEmpireType, "Index") : null;
        private static readonly MethodInfo MiAaIsCollectionInvisible = (AaStealthType != null && AaUnitCollectionType != null && AaMajorEmpireType != null)
            ? AccessTools.Method(AaStealthType, "IsCollectionInvisible", new[] { AaUnitCollectionType, AaMajorEmpireType })
            : null;
        private static readonly FieldInfo FiAaSimEvalWorker = AaSimEvalType != null ? AccessTools.Field(AaSimEvalType, "antiAirBreakdownWorker") : null;
        private static readonly MethodInfo MiAaWorkerClear = AaWorkerType != null ? AccessTools.Method(AaWorkerType, "Clear", Type.EmptyTypes) : null;
        private static readonly MethodInfo MiAaWorkerAddPart = (AaWorkerType != null && AaTypesEnum != null)
            ? AccessTools.Method(AaWorkerType, "AddPart", new[] { AaTypesEnum, typeof(FixedPoint), typeof(int) })
            : null;
        private static readonly MethodInfo MiAaWorkerTranslate = AaWorkerType != null
            ? AccessTools.Method(AaWorkerType, "Translate", new[] { typeof(PropertyBreakdownOutput) })
            : null;

        private struct ForeignAntiAirEvalResult
        {
            public string Status;
            public FixedPoint TotalAntiAirStrength;
            public PropertyBreakdownOutput BreakdownOutput;
        }

        internal static bool ShouldIncludeForeignAntiAirArmy(
            bool isLocked,
            bool tileExploredAndVisible,
            bool? isCollectionInvisible)
        {
            return !isLocked && tileExploredAndVisible && isCollectionInvisible == false;
        }

        internal static bool ShouldIncludeForeignPatrolUnit(bool? isCollectionInvisible)
        {
            return isCollectionInvisible == false;
        }

        private static bool? QuerySimCollectionInvisible(object collection, object viewerMajor)
        {
            if (collection == null || viewerMajor == null || MiAaIsCollectionInvisible == null)
                return null;
            object raw = MiAaIsCollectionInvisible.Invoke(null, new object[] { collection, viewerMajor });
            return raw is bool b ? (bool?)b : null;
        }

        private static int? ReadSimCollectionOwnerIndex(object collection)
        {
            if (collection == null || FiAaUcEmpireRef == null || PiAaRefEmpireEntity == null || FiAaEmpireIndex == null)
                return null;
            object empRef = FiAaUcEmpireRef.GetValue(collection);
            object empEnt = empRef != null ? PiAaRefEmpireEntity.GetValue(empRef, null) : null;
            return empEnt != null && FiAaEmpireIndex.GetValue(empEnt) is int idx ? (int?)idx : null;
        }

        private static ForeignAntiAirEvalResult EvaluateForeignVisibleAntiAirOnSyncThread(
            int viewer,
            int targetEmpire,
            int territoryIndex,
            TerritoryCompleteState pin,
            ulong district,
            NativeCombatQueryRequest q)
        {
            if (!CombatPreviewMatchCurrent(q))
                return new ForeignAntiAirEvalResult { Status = "Stale" };
            var game = AISnapshots.Game;
            var world = AISnapshots.World;
            if (!SameLiveAntiAirCenter(game, world, viewer, targetEmpire, pin, district))
                return new ForeignAntiAirEvalResult { Status = "Stale" };

            if (FiAaSandboxWorld == null || FiAaSandboxSimEval == null || FiAaWorldTerritories == null ||
                FiAaWorldTerritoryInfo == null || FiAaTerrDistricts == null || FiAaTerrPatrollingUnits == null ||
                FiAaTerrArmies == null || FiAaDistrictAntiAir == null || FiAaUnitAntiAir == null ||
                FiAaUnitCollectionRef == null || PiAaRefUnitCollectionEntity == null || FiAaUcEmpireRef == null ||
                PiAaRefEmpireEntity == null || FiAaUcUnits == null || FiAaUcWorldPos == null ||
                PiAaArmyIsLocked == null || FiAaEmpireIndex == null || MiAaIsCollectionInvisible == null ||
                FiAaSimEvalWorker == null || MiAaWorkerClear == null || MiAaWorkerAddPart == null ||
                MiAaWorkerTranslate == null || AaTypeDistrict == null || AaTypeUnit == null)
            {
                return new ForeignAntiAirEvalResult { Status = "Unavailable" };
            }

            try
            {
                object simWorld = FiAaSandboxWorld.GetValue(null);
                var simTerritories = simWorld != null ? FiAaWorldTerritories.GetValue(simWorld) as Array : null;
                if (simTerritories == null || territoryIndex < 0 || territoryIndex >= simTerritories.Length)
                    return new ForeignAntiAirEvalResult { Status = "Unavailable" };
                object simTerr = simTerritories.GetValue(territoryIndex);
                if (simTerr == null)
                    return new ForeignAntiAirEvalResult { Status = "Unavailable" };

                object rawTerrInfoArr = FiAaWorldTerritoryInfo.GetValue(simWorld);
                if (!(rawTerrInfoArr is ArrayWithFrame<TerritoryInfo> terrInfoArr) ||
                    terrInfoArr.Data == null || territoryIndex >= terrInfoArr.Data.Length)
                {
                    return new ForeignAntiAirEvalResult { Status = "Unavailable" };
                }
                var terrInfo = terrInfoArr.Data[territoryIndex];
                if (terrInfo.TerritoryIndex != territoryIndex || terrInfo.EmpireIndex != targetEmpire)
                    return new ForeignAntiAirEvalResult { Status = "Stale" };

                object viewerMajor = SandboxAccess.TryGetSimMajorEmpire(viewer);
                if (viewerMajor == null || !(FiAaEmpireIndex.GetValue(viewerMajor) is int seat) || seat != viewer)
                    return new ForeignAntiAirEvalResult { Status = "Unavailable" };

                // Compute visible AA directly matching AntiAirBreakdownWorker.Evaluate while
                // excluding invisible armies and invisible patrolling squadrons completely so
                // responses are 100% identical with or without hidden stealth units.
                int unitCount = 0;
                FixedPoint unitAA = FixedPoint.Zero;

                var patrollingUnits = SandboxAccess.ReadReferenceCollection(FiAaTerrPatrollingUnits.GetValue(simTerr));
                for (int i = 0; i < patrollingUnits.Count; i++)
                {
                    object unit = patrollingUnits[i];
                    if (unit == null) continue;
                    object ucRef = FiAaUnitCollectionRef.GetValue(unit);
                    object uc = ucRef != null ? PiAaRefUnitCollectionEntity.GetValue(ucRef, null) : null;
                    if (uc == null || ReadSimCollectionOwnerIndex(uc) != targetEmpire) continue;
                    if (!ShouldIncludeForeignPatrolUnit(QuerySimCollectionInvisible(uc, viewerMajor))) continue;
                    if (FiAaUnitAntiAir.GetValue(unit) is Property aaProp)
                    {
                        unitAA += aaProp.Value;
                        unitCount++;
                    }
                }

                var armies = SandboxAccess.ReadReferenceCollection(FiAaTerrArmies.GetValue(simTerr));
                for (int i = 0; i < armies.Count; i++)
                {
                    object army = armies[i];
                    if (army == null) continue;
                    bool isLocked = !(PiAaArmyIsLocked.GetValue(army, null) is bool locked) || locked;
                    if (isLocked || ReadSimCollectionOwnerIndex(army) != targetEmpire) continue;

                    bool tileVisible = false;
                    if (FiAaUcWorldPos.GetValue(army) is WorldPosition wp && wp.IsWorldPositionValid())
                    {
                        int aTile = wp.ToTileIndex();
                        tileVisible = aTile >= 0 && aTile < world.Tiles.Length &&
                            aTile < game.ExplorationMap.Length && aTile < game.VisibilityMap.Length &&
                            game.IsPositionExploredFor(aTile, viewer) &&
                            game.IsPositionVisibleFor(aTile, viewer);
                    }
                    if (!ShouldIncludeForeignAntiAirArmy(isLocked, tileVisible, QuerySimCollectionInvisible(army, viewerMajor)))
                        continue;

                    var armyUnits = SandboxAccess.ReadReferenceCollection(FiAaUcUnits.GetValue(army));
                    for (int u = 0; u < armyUnits.Count; u++)
                    {
                        object unit = armyUnits[u];
                        if (unit != null && FiAaUnitAntiAir.GetValue(unit) is Property aaProp)
                        {
                            unitAA += aaProp.Value;
                            unitCount++;
                        }
                    }
                }

                int districtCount = 0;
                FixedPoint districtAA = FixedPoint.Zero;
                var districts = SandboxAccess.ReadReferenceCollection(FiAaTerrDistricts.GetValue(simTerr));
                for (int i = 0; i < districts.Count; i++)
                {
                    object dist = districts[i];
                    if (dist != null && FiAaDistrictAntiAir.GetValue(dist) is Property dProp)
                    {
                        districtAA += dProp.Value;
                        districtCount++;
                    }
                }

                FixedPoint totalAA = unitAA + districtAA;
                if (totalAA <= FixedPoint.Zero)
                    return new ForeignAntiAirEvalResult { Status = "Unavailable" };

                object simEval = FiAaSandboxSimEval.GetValue(null);
                object boxedWorker = simEval != null ? FiAaSimEvalWorker.GetValue(simEval) : null;
                if (boxedWorker == null)
                    return new ForeignAntiAirEvalResult { Status = "Unavailable" };

                var output = new PropertyBreakdownOutput();
                try
                {
                    MiAaWorkerClear.Invoke(boxedWorker, null);
                    if (unitAA > FixedPoint.Zero)
                        MiAaWorkerAddPart.Invoke(boxedWorker, new object[] { AaTypeUnit, unitAA, unitCount });
                    if (districtAA > FixedPoint.Zero)
                        MiAaWorkerAddPart.Invoke(boxedWorker, new object[] { AaTypeDistrict, districtAA, districtCount });
                    MiAaWorkerTranslate.Invoke(boxedWorker, new object[] { output });
                }
                finally
                {
                    try { MiAaWorkerClear.Invoke(boxedWorker, null); } catch { CaptureDiagnostics.Unavailable(); }
                }

                return new ForeignAntiAirEvalResult
                {
                    Status = "Completed",
                    TotalAntiAirStrength = totalAA,
                    BreakdownOutput = output
                };
            }
            catch
            {
                return new ForeignAntiAirEvalResult { Status = "Unavailable" };
            }
        }

        private static NativeCombatQueryResponse InspectForeignAntiAirPreview(
            int viewer,
            int targetEmpire,
            int territoryIndex,
            TerritoryCompleteState pin,
            ulong district,
            NativeCombatQueryRequest q,
            EmpireCompleteHumanView before)
        {
            const int timeoutMs = MainThreadWork.DefaultTimeoutMs;
            const int maxRetries = PreviewLockRetry.DefaultMaxAttempts;
            const int retryDelayMs = PreviewLockRetry.DefaultRetryDelayMs;
            bool ran = false;
            ForeignAntiAirEvalResult evalResult = default(ForeignAntiAirEvalResult);
            Stopwatch clock = Stopwatch.StartNew();
            for (int attempt = 0; attempt <= maxRetries; attempt++)
            {
                if (attempt > 0)
                {
                    if (clock.ElapsedMilliseconds + retryDelayMs >= timeoutMs)
                        break;
                    Thread.Sleep(retryDelayMs);
                    if (!SnapshotSyncHook.MatchesLoad(q.LoadId))
                        break;
                }
                int remainingMs = timeoutMs - (int)clock.ElapsedMilliseconds;
                if (remainingMs <= 0)
                    break;
                ran = SnapshotSyncHook.TryExecuteOnSandboxSyncThread(
                    () => EvaluateForeignVisibleAntiAirOnSyncThread(viewer, targetEmpire, territoryIndex, pin, district, q),
                    out evalResult,
                    remainingMs);
                if (ran || MainThreadWork.IsInsideDispatchedWork || clock.ElapsedMilliseconds >= timeoutMs)
                    break;
            }
            const string foreignUnavailableError = "Target territory air-defense preview unavailable.";
            if (!ran)
                return CombatPreviewFail(q, SnapshotSyncHook.MatchesLoad(q.LoadId) ? "DispatchUnavailable" : "Stale",
                    SnapshotSyncHook.MatchesLoad(q.LoadId) ? "DispatchUnavailable: sandbox sync thread timed out or was busy." : "Stale: match load changed during preview.");
            if (evalResult.Status != "Completed")
                return CombatPreviewFail(q, string.IsNullOrEmpty(evalResult.Status) ? "Unavailable" : evalResult.Status,
                    evalResult.Status == "Stale" ? "Stale: territory or match state changed during preview." : foreignUnavailableError);

            var observed = AntiAirTooltip(viewer, targetEmpire, pin, district, evalResult.TotalAntiAirStrength, evalResult.BreakdownOutput);
            if (observed == null)
                return CombatPreviewFail(q, "Unavailable", foreignUnavailableError);
            var after = SnapshotSyncHook.GetEmpireHumanView(viewer, includeHexes: true, fresh: true);
            if (after == null || after.Meta.SandboxFrame < before.Meta.SandboxFrame)
                return CombatPreviewFail(q, "Stale");

            var resp = new NativeCombatQueryResponse
            {
                Selection = q,
                SandboxFrame = after.Meta.SandboxFrame,
                Succeeded = true,
                RequestStatus = "Completed",
                AntiAir = observed
            };
            return CombatPreviewFinalize(before, after, q, resp);
        }

        private static readonly Type PinUtilsType = AccessTools.TypeByName("Amplitude.Mercury.UI.Utils");
        private static readonly FieldInfo PinFormat = PinUtilsType == null ? null : AccessTools.Field(PinUtilsType, "FormatUtils");
        private static readonly Type PinRounding = AccessTools.TypeByName("Amplitude.Mercury.UI.Helpers.Rounding");
        private static readonly MethodInfo PinAmount = PinFormat == null || PinRounding == null ? null :
            AccessTools.Method(PinFormat.FieldType, "FormatAmount",
                new[] { typeof(FixedPoint), typeof(bool), PinRounding, typeof(bool), typeof(int), typeof(bool) });

        private static string AirTooltipValue(FixedPoint strength)
        {
            if (PinAmount == null || PinAmount.ReturnType != typeof(string)) return null;
            string text = null;
            // The exact presentation arguments at AdministrativeCenterPin_DetailsItem.RefreshValue
            // IL_0113..0118 and AntiAirStrengthBreakdownTooltipBrick.BindRequestedData IL_002c..0031.
            // The engine formatter performs all rounding, scaling and localization.
            if (!MainThreadWork.TryRun(() =>
            {
                try
                {
                    var utils = PinFormat.GetValue(null);
                    if (utils != null)
                        text = PinAmount.Invoke(utils, new object[]
                        {
                            strength, true, Enum.Parse(PinRounding, "Floor"), false, 0, false
                        }) as string;
                }
                catch (Exception) { CaptureDiagnostics.Unavailable(); }
            }, MainThreadWork.DefaultTimeoutMs, out _)) return null;
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }

        private static AntiAirStrengthPreviewDto AntiAirTooltip(int viewer, int owner, TerritoryCompleteState area,
            ulong district, RequestAntiAirStrengthBreakdown request)
        {
            return AntiAirTooltip(viewer, owner, area, district, request.TotalAntiAirStrength, request.PropertyBreakdownOutput);
        }

        private static AntiAirStrengthPreviewDto AntiAirTooltip(int viewer, int owner, TerritoryCompleteState area,
            ulong district, FixedPoint totalStrength, PropertyBreakdownOutput breakdownOutput)
        {
            var amount = NativeValue.Exact(totalStrength);
            if (!amount.HasValue || amount.Value <= 0m) return null;
            var result = new AntiAirStrengthPreviewDto
            {
                EmpireIndex = owner,
                TerritoryIndex = area.TerritoryIndex,
                SelectedSettlementGuid = area.SettlementGuid,
                SelectedAdminTileIndex = area.AdminCenterTileIndex,
                SelectedDistrictGuid = district
            };
            if (owner == viewer)
            {
                result.TotalAntiAirStrengthExact = amount;
                result.Lines = CombatPreviewMapBreakdownLines(breakdownOutput);
                return result;
            }
            result.Lines = new List<CombatBreakdownLineDto>();
            if (breakdownOutput?.Lines != null)
                foreach (var entry in breakdownOutput.Lines)
                    if (!string.IsNullOrWhiteSpace(entry.Line))
                        result.Lines.Add(new CombatBreakdownLineDto { Line = entry.Line });
            result.TotalDisplay = AirTooltipValue(totalStrength);
            if (result.TotalDisplay != null)
                result.TotalDisplaySource = PinAmount.DeclaringType.Name + "." + PinAmount.Name;
            return result.TotalDisplay == null && result.Lines.Count == 0 ? null : result;
        }
    }
}
