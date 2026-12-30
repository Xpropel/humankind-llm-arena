using System;
using System.Collections.Generic;
using System.Reflection;
using Amplitude;
using Amplitude.Framework.Simulation;
using Amplitude.Mercury.Data.Simulation;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using HarmonyLib;
using AIEmpire=Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AISettlement=Amplitude.Mercury.Interop.AI.Entities.Settlement;
using SimFailureFlags=Amplitude.Mercury.Simulation.FailureFlags;

namespace HumankindLLMBridge
{
    internal static class SettlementExpansion
    {
        private static readonly Type SandboxType = AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly Type GameSpeedCtrlType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.GameSpeedController");
        private static readonly Type MajorEmpireSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");
        private static readonly FieldInfo FiSandboxGameSpeedCtrl = SandboxType != null ? AccessTools.Field(SandboxType, "GameSpeedController") : null;
        private static readonly FieldInfo FiCurrentGameSpeedDef = GameSpeedCtrlType != null ? AccessTools.Field(GameSpeedCtrlType, "CurrentGameSpeedDefinition") : null;
        private static readonly FieldInfo FiMajorMiscFlags = MajorEmpireSimType != null ? AccessTools.Field(MajorEmpireSimType, "MiscFlags") : null;

        // Mirrors HumankindArena.PlayerScope.MergeCityQuoteRules.ShouldWarnMergeCityB9
        // (PlayerRules/ is not compiled into HumankindLLMBridge.csproj; only BridgeGuard/ is).
        // Fails closed to null whenever live MiscFlags or GameSpeed multipliers are unreadable.
        internal static bool? ReadUsesMoneySpeedMultiplierOnInfluence(object liveOwner)
        {
            if (liveOwner == null || FiMajorMiscFlags == null ||
                FiSandboxGameSpeedCtrl == null || FiCurrentGameSpeedDef == null)
                return null;
            try
            {
                if (!(FiMajorMiscFlags.GetValue(liveOwner) is EmpireMiscFlags misc))
                    return null;
                object speedCtrl = FiSandboxGameSpeedCtrl.GetValue(null);
                GameSpeedDefinition def = speedCtrl != null ? FiCurrentGameSpeedDef.GetValue(speedCtrl) as GameSpeedDefinition : null;
                if (def == null)
                    return null;
                decimal? moneyMult = NativeValue.Exact(def.MoneyInstantCostMultiplier);
                decimal? influenceMult = NativeValue.Exact(def.InfluenceInstantCostMultiplier);
                if (!moneyMult.HasValue || !influenceMult.HasValue)
                    return null;
                bool usesMoney = (misc & EmpireMiscFlags.BuyOutpostWithMoney) != 0;
                return !usesMoney && moneyMult.Value != influenceMult.Value;
            }
            catch (Exception)
            {
                CaptureDiagnostics.Unavailable();
                return null;
            }
        }

        // The city, camp and territory arguments always come from the caller's owned roster.
        internal static void Read(AIEmpire me,AISettlement settlement,SettlementCompleteState dto)
        {
            if (settlement.Empire?.EmpireIndex!=me.EmpireIndex)return;
            if (settlement.SettlementStatus==SettlementStatuses.Camp)
            {
                var action=dto.EvolveCityAction;
                if (action!=null && SandboxAccess.TryEvolution(me.EmpireIndex,dto.SettlementGuid,out var price,out var error))
                {
                    action.CostExact = action.InfluenceCostExact = price;
                    action.Cost = action.InfluenceCost = (float?)price;
                    action.CurrencyType="Influence";action.IsAvailable=error==SimFailureFlags.None;
                    action.FailureFlags=error.ToString();
                }
                return;
            }
            if (settlement.SettlementStatus!=SettlementStatuses.City)return;
            foreach (int territory in dto.AttachedTerritoryIndices)
            {
                if (territory<0 || territory==dto.MainTerritoryIndex) continue;
                bool known=SandboxAccess.TryDetachment(me.EmpireIndex,dto.SettlementGuid,territory,out var flags);
                dto.DetachOptions.Add(new DetachOptionDto{TerritoryIndex=territory,
                    FailureFlags=known?flags.ToString():null,
                    CanDetachNow=known ? flags==SimFailureFlags.None : (bool?)null});
            }
            var seenCamps = new HashSet<ulong>();
            var seenTerritories = new HashSet<int>();
            bool money = (me.MiscFlags & EmpireMiscFlags.BuyOutpostWithMoney) != 0;
            if (me.Camps != null)
            {
                foreach (var camp in me.Camps)
                {
                    if (camp?.Empire?.EmpireIndex != me.EmpireIndex || camp.Territories == null || camp.Territories.Length == 0 ||
                        camp.SettlementStatus != SettlementStatuses.Camp) continue;
                    if (camp.Territories[0] == null || camp.SimulationEntityGUID == 0UL ||
                        settlement.AdjacenciesInfo == null) continue;
                    uint territory = camp.Territories[0].TerritoryIndex;
                    // The native lookup keys only on territory. An old adjacency after a
                    // transfer can still point at the previous city or camp on that land.
                    int matches = 0;
                    foreach (var link in settlement.AdjacenciesInfo)
                    {
                        if (link.TerritoryIndex != territory) continue;
                        if (link.SettlementGuid != camp.SimulationEntityGUID) { matches = 0; break; }
                        matches++;
                    }
                    if (matches != 1 || !settlement.TryFindAttachTerritoryInfo(territory, out var listed, out var listedFlags)) continue;
                    if (!seenCamps.Add(camp.SimulationEntityGUID)) continue;
                    seenTerritories.Add((int)territory);
                    bool known = SandboxAccess.TryAttachment(me.EmpireIndex, dto.SettlementGuid,
                        camp.SimulationEntityGUID, out var price, out var error);
                    dto.AttachableTerritories.Add(new AttachableTerritoryDto
                    {
                        TerritoryIndex = (int)territory, CampSettlementGuid = camp.SimulationEntityGUID,
                        AttachCurrency = money ? "Money" : "Influence",
                        AttachCostExact = known ? price : NativeValue.ExactPrice(listed),
                        AttachCost = known ? (float?)price : NativeValue.Price(listed),
                        FailureFlags = known ? NativeFlags.Describe(error) : NativeFlags.Describe(listedFlags),
                        CanAttachNow = known ? error == SimFailureFlags.None : (bool?)null
                    });
                }
            }

            // R6-B3: Supplement synchronous L1 simCity.AdjacentSettlements (own Camp) so valid
            // attachable outposts never vanish when AI AdjacenciesInfo lags after transfer/camp creation/detach.
            var viewer = SandboxAccess.TryGetSimMajorEmpire(me.EmpireIndex);
            var simCity = SandboxAccess.TryGetSimulationEntity(dto.SettlementGuid);
            if (!CompleteHumanStateExtractor.OwnsLiveSettlement(simCity, viewer)) return;
            var adjacent = WorldL1Pools.ReadAdjacentSettlements(simCity);
            for (int i = 0; i < adjacent.Count; i++)
            {
                var adjCamp = adjacent[i] as BaseSimulationEntity;
                if (!CompleteHumanStateExtractor.OwnsLiveSettlement(adjCamp, viewer)) continue;
                if (!WorldL1Pools.TryReadSettlementStatus(adjCamp, out var adjStatus) ||
                    adjStatus != SettlementStatuses.Camp) continue;
                ulong campGuid = WorldL1Pools.ReadEntityGuid(adjCamp);
                if (campGuid == 0UL || campGuid == dto.SettlementGuid || seenCamps.Contains(campGuid)) continue;
                if (!WorldL1Pools.TryReadCampTerritoryIndex(adjCamp, me.EmpireIndex, campGuid, out int campTerr) ||
                    campTerr < 0 || seenTerritories.Contains(campTerr)) continue;
                if (!SandboxAccess.TryAttachment(me.EmpireIndex, dto.SettlementGuid, campGuid, out var price, out var error))
                    continue;
                if (!seenCamps.Add(campGuid)) continue;
                seenTerritories.Add(campTerr);
                dto.AttachableTerritories.Add(new AttachableTerritoryDto
                {
                    TerritoryIndex = campTerr, CampSettlementGuid = campGuid,
                    AttachCurrency = money ? "Money" : "Influence",
                    AttachCostExact = price, AttachCost = (float?)price,
                    FailureFlags = NativeFlags.Describe(error),
                    CanAttachNow = error == SimFailureFlags.None
                });
            }
        }

        // R6-B3: Supplement AbsorbableCities (own adjacent City) and PurchasableTerritories
        // (explored foreign surrounding territory of a met major) directly from synchronous L1
        // simCity.AdjacentSettlements & simCity.Region.SurroundingTerritories when AI AdjacenciesInfo lags.
        internal static void SupplementCityAdjacencies(
            EmpireCompleteHumanView view,
            AIEmpire me,
            AISettlement settlement,
            BaseSimulationEntity liveCity,
            object owner,
            SettlementCompleteState dto,
            HashSet<ulong> seenMergeCities,
            HashSet<int> seenBuyTerrs)
        {
            if (liveCity == null || owner == null || !CompleteHumanStateExtractor.OwnsLiveSettlement(liveCity, owner)) return;
            var adjacent = WorldL1Pools.ReadAdjacentSettlements(liveCity);
            for (int i = 0; i < adjacent.Count; i++)
            {
                var adjCity = adjacent[i] as BaseSimulationEntity;
                if (!CompleteHumanStateExtractor.OwnsLiveSettlement(adjCity, owner)) continue;
                ulong adjGuid = WorldL1Pools.ReadEntityGuid(adjCity);
                if (adjGuid == 0UL || adjGuid == settlement.SimulationEntityGUID ||
                    !WorldL1Pools.TryReadSettlementStatus(adjCity, out var adjStatus) ||
                    adjStatus != SettlementStatuses.City || !seenMergeCities.Add(adjGuid)) continue;
                if (SandboxAccess.TryCheckMergeCity(me.EmpireIndex, settlement.SimulationEntityGUID, adjGuid, out decimal? mergeCost, out string mergeFail))
                {
                    string targetName = null;
                    if (me.Settlements != null)
                    {
                        for (int m = 0; m < me.Settlements.Length; m++)
                            if (me.Settlements[m] != null && me.Settlements[m].SimulationEntityGUID == adjGuid) { targetName = me.Settlements[m].Name; break; }
                    }
                    if (string.IsNullOrEmpty(targetName)) targetName = WorldL1Pools.ReadSettlementName(adjCity);
                    dto.AbsorbableCities.Add(new MergeCityOptionDto
                    {
                        TargetCityGuid = adjGuid, TargetCityName = targetName,
                        CanMergeNow = string.Equals(mergeFail, "None", StringComparison.OrdinalIgnoreCase),
                        FailureFlags = mergeFail, Cost = (float?)mergeCost, CostExact = mergeCost,
                        UsesMoneySpeedMultiplierOnInfluence = ReadUsesMoneySpeedMultiplierOnInfluence(owner)
                    });
                }
            }

            var surrounding = WorldL1Pools.ReadSurroundingTerritoryIndices(liveCity);
            for (int i = 0; i < surrounding.Count; i++)
            {
                int terrIdx = surrounding[i];
                if (terrIdx < 0 || seenBuyTerrs.Contains(terrIdx) ||
                    !WorldL1Pools.TryGetTerritoryInfo(terrIdx, out var terrInfo, out _) ||
                    !terrInfo.Claimed || terrInfo.SettlementGUID == 0UL) continue;
                int targetEmp = terrInfo.EmpireIndex;
                if (targetEmp == me.EmpireIndex || (terrInfo.ExploredByEmpires & me.EmpireBits) == 0 ||
                    !DiplomaticViewerRules.KnowsMajor(view.Meta, targetEmp) || !seenBuyTerrs.Add(terrIdx)) continue;
                if (SandboxAccess.TryCheckBuyNeighbourTerritory(me.EmpireIndex, terrIdx, settlement.SimulationEntityGUID, out decimal? buyCost, out string buyFail))
                {
                    dto.PurchasableTerritories.Add(new BuyTerritoryOptionDto
                    {
                        TerritoryIndex = terrIdx, TargetEmpireIndex = targetEmp,
                        CanBuyNow = string.Equals(buyFail, "None", StringComparison.OrdinalIgnoreCase),
                        FailureFlags = buyFail, Cost = (float?)buyCost, CostExact = buyCost
                    });
                }
            }
        }
    }

    internal static partial class SandboxAccess
    {
        // Partial class files can be compiled in either order. Resolve these accessors
        // in their own initializer after the outer reflection cache exists.
        private static class RegionApi
        {
            internal static readonly MethodInfo CanJoinCity=DeptInteriorType==null ? null : AccessTools.Method(DeptInteriorType,"CanTerritoryBeAttachedToCity");
            internal static readonly MethodInfo CanReceiveCamp=DeptInteriorType==null ? null : AccessTools.Method(DeptInteriorType,"CanCityAttachTerritories");
            internal static readonly MethodInfo CanDetachArea=(DeptInteriorType==null || TerritorySimType==null || SettlementSimType==null)
                ? null : AccessTools.Method(DeptInteriorType,"CanDetachTerritoryFromCity",new[]{TerritorySimType,SettlementSimType});
            internal static readonly MethodInfo CanEvolveCamp=DeptInteriorType==null ? null : AccessTools.Method(DeptInteriorType,"CanEvolveToCity");
            internal static readonly MethodInfo CityInfluence=DeptInteriorType==null ? null : AccessTools.Method(DeptInteriorType,"GetEvolveToCityInfluenceCost");
        }

        internal static bool TryEvolution(int seat,ulong camp,out decimal? cost,out SimFailureFlags flags)
        {
            cost=null;flags=default(SimFailureFlags);
            try
            {
                decimal? localCost=null;
                SimFailureFlags localFlags=default(SimFailureFlags);
                if (!SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() =>
                {
                    var me=TryGetSimMajorEmpire(seat);
                    var entity=TryGetSimulationEntity(camp);
                    if (!CompleteHumanStateExtractor.OwnsLiveSettlement(entity,me) || RegionApi.CanEvolveCamp==null)return false;
                    localFlags=(SimFailureFlags)RegionApi.CanEvolveCamp.Invoke(null,new object[]{me,entity});
                    try
                    {
                        if (RegionApi.CityInfluence?.Invoke(null,new object[]{entity}) is FixedPoint quote)
                            localCost=NativeValue.ExactPrice(quote);
                    }
                    catch (Exception ex) { CaptureDiagnostics.Unavailable(); WarnRegionUnavailable("TryEvolutionQuote", ex); /* Preserve the native verdict independently from the price. */ }
                    return CompleteHumanStateExtractor.OwnsLiveSettlement(entity,me);
                }, out bool ok) || !ok)return false;
                cost=localCost;
                flags=localFlags;
                return true;
            }
            catch (Exception ex) { CaptureDiagnostics.Unavailable(); WarnRegionUnavailable("TryEvolution", ex); return false; }
        }

        private static long _lastDetachGuardWarnTicks;

        private static void WarnRegionUnavailable(string opName, Exception ex)
        {
            Exception root = ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
            WarnDetachGuard(opName + " unavailable: " + root.GetType().Name);
        }

        private static void WarnDetachGuard(string reason)
        {
            long nowTicks = System.Diagnostics.Stopwatch.GetTimestamp();
            long prevTicks = System.Threading.Interlocked.Read(ref _lastDetachGuardWarnTicks);
            if (prevTicks != 0 && nowTicks - prevTicks < System.Diagnostics.Stopwatch.Frequency * 5)
                return;
            if (System.Threading.Interlocked.CompareExchange(ref _lastDetachGuardWarnTicks, nowTicks, prevTicks) == prevTicks)
                Plugin.Log?.LogWarning("[SettlementExpansion] TryDetachment guard: " + reason);
        }

        internal static bool TryDetachment(int seat,ulong city,int index,out SimFailureFlags flags)
        {
            flags=default(SimFailureFlags);
            try
            {
                SimFailureFlags localFlags=default(SimFailureFlags);
                string guardReason=null;
                bool dispatched=SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() =>
                {
                    var viewer=TryGetSimMajorEmpire(seat);
                    guardReason="viewer_null";
                    if (viewer==null)return false;
                    var department=FiDeptInterior?.GetValue(viewer);
                    guardReason="dept_interior_null";
                    if (department==null)return false;
                    var settlement=TryGetSimulationEntity(city);
                    guardReason="settlement_not_owned";
                    if (!CompleteHumanStateExtractor.OwnsLiveSettlement(settlement,viewer))return false;
                    var territory=TryGetSimTerritory(index);
                    guardReason="territory_null";
                    if (territory==null)return false;
                    guardReason="territory_type_mismatch";
                    if (TerritorySimType!=null && !TerritorySimType.IsInstanceOfType(territory))return false;
                    guardReason="can_detach_method_missing";
                    if (RegionApi.CanDetachArea==null)return false;
                    guardReason="can_detach_method_static";
                    if (RegionApi.CanDetachArea.IsStatic)return false;
                    object raw=RegionApi.CanDetachArea.Invoke(department,new object[]{territory,settlement});
                    guardReason="raw_not_sim_failure_flags";
                    if (!(raw is SimFailureFlags resultFlags))return false;
                    guardReason=null;
                    localFlags=resultFlags;
                    return true;
                }, out bool ok);
                if (!dispatched)
                {
                    WarnDetachGuard(SnapshotSyncHook.IsOffSyncFallbackCaptureActive
                        ? "off_sync_fallback_active"
                        : "sync_dispatch_failed");
                    return false;
                }
                if (!ok)
                {
                    WarnDetachGuard(guardReason ?? "delegate_returned_false");
                    return false;
                }
                flags=localFlags;
                return true;
            }
            catch (Exception ex)
            {
                CaptureDiagnostics.Unavailable();
                Exception root = ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
                Plugin.Log?.LogWarning("[SettlementExpansion] TryDetachment unavailable: " + root.GetType().Name);
                return false;
            }
        }

        internal static bool TryAttachment(int seat,ulong city,ulong camp,out decimal? cost,out SimFailureFlags flags)
        {
            cost=null;flags=default(SimFailureFlags);
            try
            {
                decimal? localCost=null;
                SimFailureFlags localFlags=default(SimFailureFlags);
                if (!SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() =>
                {
                    var viewer=TryGetSimMajorEmpire(seat);
                    var department=FiDeptInterior?.GetValue(viewer);
                    var settlement=TryGetSimulationEntity(city);
                    var outpost=TryGetSimulationEntity(camp);
                    if (department==null || !CompleteHumanStateExtractor.OwnsLiveSettlement(settlement,viewer) ||
                        !CompleteHumanStateExtractor.OwnsLiveSettlement(outpost,viewer) ||
                        RegionApi.CanJoinCity==null || RegionApi.CanReceiveCamp==null)return false;
                    // The native method may reject before writing the by-ref price.
                    object[] args={outpost,settlement,FixedPoint.MaxValue};
                    var cityFlags=(SimFailureFlags)RegionApi.CanReceiveCamp.Invoke(department,new object[]{settlement});
                    localFlags=cityFlags|(SimFailureFlags)RegionApi.CanJoinCity.Invoke(department,args);
                    localCost=NativeValue.ExactPrice((FixedPoint)args[2]);
                    return CompleteHumanStateExtractor.OwnsLiveSettlement(settlement,viewer) &&
                           CompleteHumanStateExtractor.OwnsLiveSettlement(outpost,viewer);
                }, out bool ok) || !ok)return false;
                cost=localCost;
                flags=localFlags;
                return true;
            }
            catch (Exception ex) { CaptureDiagnostics.Unavailable(); WarnRegionUnavailable("TryAttachment", ex); return false; }
        }
    }
}
