using System;
using System.Linq.Expressions;
using System.Reflection;
using Amplitude;
using Amplitude.Framework.Simulation;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;
using SimFailureFlags = Amplitude.Mercury.Simulation.FailureFlags;

namespace HumankindLLMBridge
{
    internal static partial class SandboxLegalityAccess
    {
        private static readonly MethodInfo CheckCityBuyout = DeptDevelopmentType == null ? null :
            AccessTools.Method(DeptDevelopmentType, "IsActionAvailable", new[] { typeof(ActionType), typeof(SimFailureFlags).MakeByRefType() });
        private static readonly FieldInfo CityStatusField = SettlementSimType == null ? null : AccessTools.Field(SettlementSimType, "SettlementStatus");
        private static readonly FieldInfo CityBitsField = SettlementSimType == null ? null : AccessTools.Field(SettlementSimType, "CityFlags");
        private static readonly FieldInfo MajorMiscField = MajorEmpireSimType == null ? null : AccessTools.Field(MajorEmpireSimType, "MiscFlags");
        private static readonly FieldInfo FiSettlementPopulation = SettlementSimType == null ? null : AccessTools.Field(SettlementSimType, "Population");
        private static readonly FieldInfo FiSettlementQueuedPopulation = SettlementSimType == null ? null : AccessTools.Field(SettlementSimType, "QueuedPopulation");
        private static readonly FieldInfo FiSettlementDistricts = SettlementSimType == null ? null : AccessTools.Field(SettlementSimType, "Districts");
        private static readonly Type OverbuildDistrictSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.District");
        private static readonly FieldInfo FiDistrictSimType = OverbuildDistrictSimType == null ? null : AccessTools.Field(OverbuildDistrictSimType, "DistrictType");
        private static readonly FieldInfo FiDistrictSimDef = OverbuildDistrictSimType == null ? null : AccessTools.Field(OverbuildDistrictSimType, "DistrictDefinition");
        private static readonly FieldInfo FiDistrictSimWorldPos = OverbuildDistrictSimType == null ? null : AccessTools.Field(OverbuildDistrictSimType, "WorldPosition");
        private static readonly Type CheckPrereqOptionsType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.ConstructibleHelper+CheckPrerequisiteOptions");
        private static readonly MethodInfo MiCheckTilePrerequisite =
            (ConstructibleHelperType != null && SettlementSimType != null && CheckPrereqOptionsType != null)
            ? AccessTools.Method(ConstructibleHelperType, "CheckTilePrerequisite",
                new[] { typeof(DistrictDefinition), SettlementSimType, typeof(int), CheckPrereqOptionsType })
            : null;
        private static readonly object CheckPrereqOptionsNone = CheckPrereqOptionsType != null ? Enum.ToObject(CheckPrereqOptionsType, 0) : null;
        private static readonly Func<DistrictDefinition, object, int, bool> FastCheckTilePrerequisite = CompileCheckTilePrerequisite();
        private static readonly Func<object, int> FastReadDistrictType = CompileDistrictIntFieldGetter(FiDistrictSimType);
        private static readonly Func<object, DistrictDefinition> FastReadDistrictDef = CompileDistrictFieldGetter<DistrictDefinition>(FiDistrictSimDef);
        private static readonly Func<object, Amplitude.Mercury.WorldPosition> FastReadDistrictWorldPos = CompileDistrictFieldGetter<Amplitude.Mercury.WorldPosition>(FiDistrictSimWorldPos);

        private static Func<DistrictDefinition, object, int, bool> CompileCheckTilePrerequisite()
        {
            if (MiCheckTilePrerequisite == null || SettlementSimType == null ||
                CheckPrereqOptionsType == null || CheckPrereqOptionsNone == null)
                return null;
            try
            {
                var pDef = Expression.Parameter(typeof(DistrictDefinition), "def");
                var pSettlement = Expression.Parameter(typeof(object), "settlement");
                var pTile = Expression.Parameter(typeof(int), "tileIndex");
                var call = Expression.Call(
                    MiCheckTilePrerequisite,
                    pDef,
                    Expression.Convert(pSettlement, SettlementSimType),
                    pTile,
                    Expression.Constant(CheckPrereqOptionsNone, CheckPrereqOptionsType));
                return Expression.Lambda<Func<DistrictDefinition, object, int, bool>>(
                    call, pDef, pSettlement, pTile).Compile();
            }
            catch (Exception)
            {
                CaptureDiagnostics.Unavailable();
                return null;
            }
        }

        private static Func<object, int> CompileDistrictIntFieldGetter(FieldInfo field)
        {
            if (field == null || field.DeclaringType == null) return null;
            try
            {
                var p = Expression.Parameter(typeof(object), "inst");
                var access = Expression.Field(Expression.Convert(p, field.DeclaringType), field);
                Expression body = field.FieldType == typeof(int) ? (Expression)access : Expression.Convert(access, typeof(int));
                return Expression.Lambda<Func<object, int>>(body, p).Compile();
            }
            catch (Exception)
            {
                CaptureDiagnostics.Unavailable();
                return null;
            }
        }

        private static Func<object, T> CompileDistrictFieldGetter<T>(FieldInfo field)
        {
            if (field == null || field.DeclaringType == null) return null;
            try
            {
                var p = Expression.Parameter(typeof(object), "inst");
                var access = Expression.Field(Expression.Convert(p, field.DeclaringType), field);
                Expression body = field.FieldType == typeof(T) ? (Expression)access : Expression.Convert(access, typeof(T));
                return Expression.Lambda<Func<object, T>>(body, p).Compile();
            }
            catch (Exception)
            {
                CaptureDiagnostics.Unavailable();
                return null;
            }
        }

        // SettlementScreen_BuyoutActionTypeItem.UpdateVisibility has a scenario
        // gate and, when NeedToBeUnlocked is true, delegates to
        // UnlockUtils.Actions.ShouldShowLockedAction. We mirror that exact check
        // strictly against the target seat's DepartmentOfDevelopment (never LocalEmpire).
        private static class BuyoutActionGateInputs
        {
            private static readonly Type Department = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfScience");
            private static readonly FieldInfo Unlocks = Department == null ? null : AccessTools.Field(Department, "ActionUnlockInfo");
            private static readonly FieldInfo DevEraIndex = DeptDevelopmentType == null ? null : AccessTools.Field(DeptDevelopmentType, "CurrentEraIndex");
            private static readonly MethodInfo DevCivicIndex = DeptDevelopmentType == null ? null :
                AccessTools.Method(DeptDevelopmentType, "GetCivicIndex", new[] { typeof(StaticString) });
            private static readonly MethodInfo DevCivicStatus = DeptDevelopmentType == null ? null :
                AccessTools.Method(DeptDevelopmentType, "GetCivicStatus", new[] { typeof(StaticString) });

            internal static bool TryGetActionUnlockInfo(ActionType action, out ActionUnlockInfo info)
            {
                info = default(ActionUnlockInfo);
                try
                {
                    if (Unlocks != null && Unlocks.IsStatic && Unlocks.GetValue(null) is ActionUnlockInfo[] rows &&
                        (int)action >= 0 && (int)action < rows.Length)
                    {
                        info = rows[(int)action];
                        return true;
                    }
                }
                catch (Exception) { CaptureDiagnostics.Unavailable(); }
                return false;
            }

            private static bool? ReadRequiresUnlock(ActionType action)
            {
                return TryGetActionUnlockInfo(action, out var info) ? (bool?)info.NeedToBeUnlocked : null;
            }

            // Seat-scoped mirror of Amplitude.Mercury.UI.Helpers.UnlockUtils.Actions.ShouldShowLockedAction.
            // Null when unlock info does not require unlock or when seat/scenario state cannot be read.
            private static bool? ReadUnlockVisibleForSeat(object development, ActionType action)
            {
                if (!TryGetActionUnlockInfo(action, out var info) || !info.NeedToBeUnlocked)
                    return null;
                if (StaticString.IsNullOrEmpty(info.UnlockedByDatatableElementName))
                    return false;
                var elemType = info.UnlockedByDatatableElementType;
                if (elemType == null)
                    return false;
                try
                {
                    if (typeof(TechnologyDefinition).IsAssignableFrom(elemType))
                    {
                        bool? techsOn = ScenarioL1Access.AreTechnologiesEnabled();
                        if (!techsOn.HasValue) return null;
                        if (!techsOn.Value) return false;
                        if (development == null || DevEraIndex == null) return null;
                        if (!(DevEraIndex.GetValue(development) is int seatEra)) return null;
                        var db = Amplitude.Framework.Databases.GetDatabase<TechnologyDefinition>(false);
                        if (db == null || !db.TryGetValue(info.UnlockedByDatatableElementName, out var tech) || tech == null || tech.EraDefinition == null)
                            return false;
                        return tech.EraDefinition.EraIndex <= seatEra;
                    }
                    if (typeof(FactionAffinityDefinition).IsAssignableFrom(elemType))
                        return false;
                    if (typeof(CivicDefinition).IsAssignableFrom(elemType))
                    {
                        bool? civicsOn = ScenarioL1Access.AreCivicsEnabled();
                        if (!civicsOn.HasValue) return null;
                        if (!civicsOn.Value) return false;
                        if (development == null || DevCivicIndex == null || DevCivicStatus == null) return null;
                        if (!(DevCivicIndex.Invoke(development, new object[] { info.UnlockedByDatatableElementName }) is int idx))
                            return null;
                        if (idx < 0) return false;
                        var statusObj = DevCivicStatus.Invoke(development, new object[] { info.UnlockedByDatatableElementName });
                        if (statusObj == null) return null;
                        return Convert.ToInt32(statusObj) != 0;
                    }
                    return false;
                }
                catch (Exception)
                {
                    CaptureDiagnostics.Unavailable();
                    return null;
                }
            }

            internal static void Read(CatalogBuyoutInputs result, object development)
            {
                if (result == null) return;
                result.MoneyActionEnabledByScenario = ScenarioL1Access.IsActionEnabled(ActionType.BuyoutWithMoney);
                result.MoneyActionRequiresUnlock = ReadRequiresUnlock(ActionType.BuyoutWithMoney);
                result.MoneyActionUnlockVisible = ReadUnlockVisibleForSeat(development, ActionType.BuyoutWithMoney);
                result.InfluenceActionEnabledByScenario = ScenarioL1Access.IsActionEnabled(ActionType.BuyoutWithInfluence);
                result.InfluenceActionRequiresUnlock = ReadRequiresUnlock(ActionType.BuyoutWithInfluence);
                result.InfluenceActionUnlockVisible = ReadUnlockVisibleForSeat(development, ActionType.BuyoutWithInfluence);
                result.PopulationActionEnabledByScenario = ScenarioL1Access.IsActionEnabled(ActionType.BuyoutWithPopulation);
                result.PopulationActionRequiresUnlock = ReadRequiresUnlock(ActionType.BuyoutWithPopulation);
                result.PopulationActionUnlockVisible = ReadUnlockVisibleForSeat(development, ActionType.BuyoutWithPopulation);
            }
        }

        internal static bool TryGetActionUnlockInfo(ActionType action, out ActionUnlockInfo info)
        {
            return BuyoutActionGateInputs.TryGetActionUnlockInfo(action, out info);
        }

        private static CatalogBuyoutInputs ReadCityBuyoutActions(object settlement, object major)
        {
            var result = new CatalogBuyoutInputs();
            try
            {
                var development = FiMajorDeptDevelopment?.GetValue(major);
                bool? Read(ActionType action) => DepositRead<bool>(CheckCityBuyout, development, action, SimFailureFlags.None);
                result.BuyoutWithMoney = Read(ActionType.BuyoutWithMoney);
                result.BuyoutWithInfluence = Read(ActionType.BuyoutWithInfluence);
                result.BuyoutWithPopulation = Read(ActionType.BuyoutWithPopulation);
                result.SettlementStatus = CityStatusField?.GetValue(settlement)?.ToString();
                if (CityBitsField?.GetValue(settlement) is Amplitude.Mercury.Simulation.CityFlags flags)
                    result.Captured = (flags & Amplitude.Mercury.Simulation.CityFlags.Captured) != 0;
                if (MajorMiscField?.GetValue(major) is EmpireMiscFlags misc)
                    result.BuyConstructionWithInfluence = (misc & EmpireMiscFlags.BuyConstructionWithInfluence) != 0;
                BuyoutActionGateInputs.Read(result, development);
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); }
            return result;
        }

        private static FixedPoint? ReadSettlementEditableFixedPoint(FieldInfo field, object settlement)
        {
            try
            {
                if (field != null && settlement != null && field.GetValue(settlement) is EditableProperty prop)
                {
                    FixedPoint val = prop.Value;
                    if (NativeValue.Cost(val)) return val;
                }
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); }
            return null;
        }

        private static int? ReadSettlementQueuedPopulation(object settlement)
        {
            var fp = ReadSettlementEditableFixedPoint(FiSettlementQueuedPopulation, settlement);
            if (!fp.HasValue) return null;
            int value = (int)fp.Value;
            return value >= 0 && value < int.MaxValue ? (int?)value : null;
        }

        // Collects tile indices of already-built Extension districts (DistrictTypes.Extension == 1) on this
        // settlement whose DistrictDefinition.IsReplaceableOrDestroyable is true, mirroring
        // ConstructibleHelper.CheckTilePrerequisite IL_0067..IL_0080.
        private static System.Collections.Generic.List<int> CollectReplaceableExtensionTiles(object simSettlement)
        {
            if (simSettlement == null || FiSettlementDistricts == null ||
                FiDistrictSimType == null || FiDistrictSimDef == null || FiDistrictSimWorldPos == null)
                return null;
            var result = new System.Collections.Generic.List<int>();
            try
            {
                var districts = SandboxAccess.ReadReferenceCollection(FiSettlementDistricts.GetValue(simSettlement));
                var readType = FastReadDistrictType;
                var readDef = FastReadDistrictDef;
                var readPos = FastReadDistrictWorldPos;
                for (int i = 0; i < districts.Count; i++)
                {
                    var d = districts[i];
                    if (d == null) continue;
                    int districtType;
                    if (readType != null)
                    {
                        districtType = readType(d);
                    }
                    else
                    {
                        var dtObj = FiDistrictSimType.GetValue(d);
                        if (dtObj == null) continue;
                        districtType = Convert.ToInt32(dtObj);
                    }
                    if (districtType != 1) continue; // DistrictTypes.Extension == 1

                    var dDef = readDef != null ? readDef(d) : (FiDistrictSimDef.GetValue(d) as DistrictDefinition);
                    if (dDef == null || !dDef.IsReplaceableOrDestroyable) continue;

                    int tileIdx;
                    if (readPos != null)
                    {
                        tileIdx = readPos(d).ToTileIndex();
                    }
                    else if (FiDistrictSimWorldPos.GetValue(d) is Amplitude.Mercury.WorldPosition pos)
                    {
                        tileIdx = pos.ToTileIndex();
                    }
                    else
                    {
                        continue;
                    }
                    if (tileIdx >= 0) result.Add(tileIdx);
                }
            }
            catch (Exception)
            {
                CaptureDiagnostics.Unavailable();
                return null;
            }
            return result;
        }

        // Evaluates whether this constructible has at least one legal overbuild target among this settlement's
        // existing replaceable Extension tiles via native ConstructibleHelper.CheckTilePrerequisite (pure read-only).
        // Non-positionable constructibles stay null; positionable non-DistrictDefinitions (e.g. Reforestation/Raze) are false.
        private static bool? EvaluateHasValidOverbuildTile(
            object simSettlement,
            ConstructibleDefinition definition,
            System.Collections.Generic.List<int> replaceableExtensionTiles)
        {
            if (definition == null || !definition.IsPositionable) return null;
            var district = definition as DistrictDefinition;
            if (district == null) return false;
            if (!MetaEraL1Facts.IsOnSandboxSyncThreadSafe()) return null;
            if (simSettlement == null || MiCheckTilePrerequisite == null ||
                CheckPrereqOptionsNone == null || replaceableExtensionTiles == null)
                return null;
            try
            {
                var fastCheck = FastCheckTilePrerequisite;
                if (fastCheck != null)
                {
                    for (int i = 0; i < replaceableExtensionTiles.Count; i++)
                    {
                        if (fastCheck(district, simSettlement, replaceableExtensionTiles[i]))
                            return true;
                    }
                    return false;
                }
                for (int i = 0; i < replaceableExtensionTiles.Count; i++)
                {
                    var ok = MiCheckTilePrerequisite.Invoke(null,
                        new object[] { district, simSettlement, replaceableExtensionTiles[i], CheckPrereqOptionsNone });
                    if (ok is bool b && b) return true;
                }
                return false;
            }
            catch (Exception)
            {
                CaptureDiagnostics.Unavailable();
                return null;
            }
        }

        private static void PopulateSettlementConstructibleCosts(
            int empireIndex,
            ulong settlementGuid,
            ConstructibleDefinition definition,
            object simSettlement,
            object simEmpire,
            AvailableConstructionL1Facts facts,
            FixedPoint? simSettlementPop,
            ref FixedPoint? popInstantFp,
            FixedPoint? popBuyoutFp,
            out decimal? orderMoneyBuyoutExact,
            out decimal? orderInfluenceBuyoutExact)
        {
            orderMoneyBuyoutExact = null;
            orderInfluenceBuyoutExact = null;
            string defKey = definition.Name.ToString();
            if (MetaEraL1Facts.IsOnSandboxSyncThreadSafe())
            {
                var treasury = FiMajorDeptTreasury?.GetValue(simEmpire);
                if (treasury == null) return;
                FixedPoint influenceInstant = FixedPoint.Zero;
                FixedPoint influenceBuyout = FixedPoint.Zero;
                bool instantKnown = false;
                bool buyoutKnown = false;
                var cacheEntry = default(SandboxCostCache.SettlementConstructibleCostEntry);

                if (MiGetConstructibleInfluenceInstantCost != null)
                {
                    object value = MiGetConstructibleInfluenceInstantCost.Invoke(treasury, new object[] { simSettlement, definition });
                    if (value is FixedPoint fp && IsSaneCost(fp))
                    {
                        influenceInstant = fp;
                        facts.InfluenceInstantCost = NativeValue.ExactPrice(fp);
                        cacheEntry.InfluenceInstantCost = facts.InfluenceInstantCost;
                        instantKnown = true;
                    }
                }
                if (MiDepositMoneyBuyout != null)
                {
                    object value = MiDepositMoneyBuyout.Invoke(treasury, new object[] { simSettlement, definition });
                    if (value is FixedPoint fp && IsSaneCost(fp))
                    {
                        orderMoneyBuyoutExact = NativeValue.ExactPrice(fp);
                        cacheEntry.OrderMoneyBuyoutExact = orderMoneyBuyoutExact;
                    }
                }
                if (MiGetInfluenceBuyoutCost != null)
                {
                    object value = MiGetInfluenceBuyoutCost.Invoke(treasury, new object[] { simSettlement, definition });
                    if (value is FixedPoint fp && IsSaneCost(fp))
                    {
                        influenceBuyout = fp;
                        orderInfluenceBuyoutExact = NativeValue.ExactPrice(fp);
                        facts.InfluenceBuyoutCost = orderInfluenceBuyoutExact;
                        cacheEntry.OrderInfluenceBuyoutExact = orderInfluenceBuyoutExact;
                        cacheEntry.InfluenceBuyoutCost = facts.InfluenceBuyoutCost;
                        buyoutKnown = true;
                    }
                }
                if (instantKnown && buyoutKnown && NativeValue.TryTotal(influenceInstant, influenceBuyout, out var total))
                {
                    facts.InfluenceTotalCost = NativeValue.ExactPrice(total);
                    cacheEntry.InfluenceTotalCost = facts.InfluenceTotalCost;
                }
                if (MiGetConstructibleMoneyInstantCost != null)
                {
                    object value = MiGetConstructibleMoneyInstantCost.Invoke(treasury, new object[] { simSettlement, definition });
                    if (value is FixedPoint fp && IsSaneCost(fp))
                    {
                        facts.MoneyInstantCost = NativeValue.ExactPrice(fp);
                        cacheEntry.MoneyInstantCost = facts.MoneyInstantCost;
                    }
                }
                if (MiGetConstructiblePopulationCost != null)
                {
                    object value = MiGetConstructiblePopulationCost.Invoke(treasury, new object[] { simSettlement, definition });
                    if (value is int populationCost && populationCost >= 0 && populationCost != int.MaxValue)
                    {
                        facts.PopulationInstantCost = populationCost;
                        cacheEntry.PopulationInstantCost = populationCost;
                        popInstantFp = (FixedPoint)populationCost;
                    }
                }
                SandboxCostCache.StoreSettlementConstructibleCost(empireIndex, settlementGuid, defKey, cacheEntry);
                facts.CanAffordOrderPopulationBuyout = ComputeCanAffordOrderPopulationBuyout(
                    simSettlementPop, popInstantFp, popBuyoutFp);
            }
            else if (SandboxCostCache.TryGetSettlementConstructibleCost(empireIndex, settlementGuid, defKey, out var cached))
            {
                if (cached.InfluenceInstantCost.HasValue) facts.InfluenceInstantCost = cached.InfluenceInstantCost;
                if (cached.OrderMoneyBuyoutExact.HasValue) orderMoneyBuyoutExact = cached.OrderMoneyBuyoutExact;
                if (cached.OrderInfluenceBuyoutExact.HasValue) orderInfluenceBuyoutExact = cached.OrderInfluenceBuyoutExact;
                if (cached.InfluenceBuyoutCost.HasValue) facts.InfluenceBuyoutCost = cached.InfluenceBuyoutCost;
                if (cached.InfluenceTotalCost.HasValue) facts.InfluenceTotalCost = cached.InfluenceTotalCost;
                if (cached.MoneyInstantCost.HasValue) facts.MoneyInstantCost = cached.MoneyInstantCost;
                if (cached.PopulationInstantCost.HasValue)
                {
                    facts.PopulationInstantCost = cached.PopulationInstantCost;
                    popInstantFp = (FixedPoint)(int)cached.PopulationInstantCost.Value;
                }
            }
        }

        private static bool? ComputeCanAffordOrderPopulationBuyout(
            FixedPoint? settlementPopulation,
            FixedPoint? popInstant,
            FixedPoint? popBuyout)
        {
            if (!settlementPopulation.HasValue || !popInstant.HasValue || !popBuyout.HasValue)
                return null;
            if (!NativeValue.TryTotal(popInstant.Value, popBuyout.Value, out var required))
                return null;
            return settlementPopulation.Value.Raw >= required.Raw;
        }

        // SettlementCursorSnapshot.Synchronize copies every operand from one catalog entry.
        // The public UI getters apply the game's own rounding, independently of order validation.
        private static CatalogBuyoutPrices ReadCatalogPrices(object entry)
        {
            var prices = new CatalogBuyoutPrices();
            FixedPoint? Read(FieldInfo field)
            {
                try { return field?.GetValue(entry) is FixedPoint x && NativeValue.Cost(x) ? (FixedPoint?)x : null; }
                catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
            }
            decimal? Get(FixedPoint sum, Func<FixedPoint> getter)
            {
                try
                {
                    var value = getter();
                    return value.Raw >= sum.Raw ? NativeValue.ExactPrice(value) : null;
                }
                catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
            }
            // Partial additions only guard against integer overflow. Never publish them.
            var ui = new AvailableConstructionInfo();
            if (Read(FiAcMoneyInstantCost) is FixedPoint m && Read(FiAcMoneyCompletionCost) is FixedPoint end &&
                NativeValue.TryTotal(m, end, out var startAndEnd))
            {
                ui.MoneyInstantCost = m;
                ui.MoneyCompletionCost = end;
                prices.MoneyCost = Get(startAndEnd, () => ui.MoneyCost);
                if (Read(FiAcBuyoutWithMoneyCost) is FixedPoint buy && NativeValue.TryTotal(startAndEnd, buy, out var total))
                {
                    ui.BuyoutWithMoneyCost = buy;
                    prices.TotalBuyoutWithMoneyCost = Get(total, () => ui.TotalBuyoutWithMoneyCost);
                }
            }
            if (Read(FiAcInfluenceInstantCost) is FixedPoint influence)
            {
                prices.InfluenceInstantCost = NativeValue.ExactPrice(influence);
                if (Read(FiAcBuyoutWithInfluenceCost) is FixedPoint buy && NativeValue.TryTotal(influence, buy, out var total))
                {
                    ui.InfluenceInstantCost = influence;
                    ui.BuyoutWithInfluenceCost = buy;
                    prices.TotalBuyoutWithInfluenceCost = Get(total, () => ui.TotalBuyoutWithInfluenceCost);
                }
            }
            if (Read(FiAcPopulationInstantCost) is FixedPoint population)
            {
                prices.PopulationInstantCost = NativeValue.ExactPrice(population);
                if (Read(FiAcPopBuyout) is FixedPoint buy && NativeValue.TryTotal(population, buy, out var total))
                {
                    ui.PopulationInstantCost = population;
                    ui.BuyoutWithPopulationCost = buy;
                    prices.TotalBuyoutWithPopulationCost = Get(total, () => ui.TotalBuyoutWithPopulationCost);
                }
            }
            return prices;
        }

        // Mirrors the exact human-UI channel gate (SettlementCursorSnapshot.Synchronize +
        // SettlementScreen_BuyoutActionTypeItem.UpdateVisibility) on live L1 Settlement + ConstructibleDefinition
        // before posting OrderBuyoutAvailableConstruction*. Native validators omit these UI channel checks.
        internal static bool IsDirectBuyoutChannelAllowedOnLiveSettlement(
            int viewerEmpireIndex,
            ulong settlementGuid,
            ConstructibleDefinition definition,
            string aiFailureFlags,
            string currency,
            out string blockDetail)
        {
            if (currency != "Money" && currency != "Influence" && currency != "Population")
            {
                blockDetail = "InvalidBuyoutArguments";
                return false;
            }
            if (!TryReadDirectBuyoutProbe(viewerEmpireIndex, settlementGuid, definition, aiFailureFlags,
                out var probe, out blockDetail)) return false;
            var actions = probe.BuyoutInputs;
            if (actions.Captured == true && (currency == "Money" || currency == "Population"))
            {
                blockDetail = "CityFlags.Captured";
                return false;
            }
            string fullFlags = probe.FullFailureFlags;
            if (CatalogBuyoutInputs.EvaluateCurrency(probe, currency) == true)
                return true;
            blockDetail = "ChannelDenied(flags=" + (string.IsNullOrEmpty(fullFlags) ? (aiFailureFlags ?? string.Empty) : fullFlags) +
                ", status=" + (actions.SettlementStatus ?? string.Empty) + ", captured=" + actions.Captured + ")";
            return false;
        }

        private static bool TryReadDirectBuyoutProbe(int viewerEmpireIndex, ulong settlementGuid,
            ConstructibleDefinition definition, string aiFailureFlags, out AvailableConstructionDto probe,
            out string blockDetail)
        {
            probe = null;
            blockDetail = string.Empty;
            if (viewerEmpireIndex < 0 || settlementGuid == 0UL || definition == null)
            {
                blockDetail = "InvalidBuyoutArguments";
                return false;
            }
            try
            {
                var simSettlement = SandboxAccess.TryGetSimulationEntity(settlementGuid);
                var simEmpire = SandboxAccess.TryGetSimMajorEmpire(viewerEmpireIndex);
                if (!IsSettlementInstance(simSettlement) ||
                    !CompleteHumanStateExtractor.OwnsLiveSettlement(simSettlement, simEmpire))
                {
                    blockDetail = "OwnershipMismatch";
                    return false;
                }

                var actions = ReadCityBuyoutActions(simSettlement, simEmpire);
                var industry = FiMajorIndustry?.GetValue(simEmpire);
                var inputs = new CatalogBuyoutInputs
                {
                    SettlementStatus = actions.SettlementStatus,
                    Captured = actions.Captured,
                    BuyConstructionWithInfluence = actions.BuyConstructionWithInfluence,
                    BuyoutWithMoney = actions.BuyoutWithMoney,
                    BuyoutWithInfluence = actions.BuyoutWithInfluence,
                    BuyoutWithPopulation = actions.BuyoutWithPopulation,
                    MoneyActionEnabledByScenario = actions.MoneyActionEnabledByScenario,
                    MoneyActionRequiresUnlock = actions.MoneyActionRequiresUnlock,
                    MoneyActionUnlockVisible = actions.MoneyActionUnlockVisible,
                    InfluenceActionEnabledByScenario = actions.InfluenceActionEnabledByScenario,
                    InfluenceActionRequiresUnlock = actions.InfluenceActionRequiresUnlock,
                    InfluenceActionUnlockVisible = actions.InfluenceActionUnlockVisible,
                    PopulationActionEnabledByScenario = actions.PopulationActionEnabledByScenario,
                    PopulationActionRequiresUnlock = actions.PopulationActionRequiresUnlock,
                    PopulationActionUnlockVisible = actions.PopulationActionUnlockVisible,
                    DefinitionAllowsBuyout = definition.CanBeBoughtOut,
                    DefinitionAllowsPopulation = definition.CanBeBoughtOutWithPopulation,
                    MoneyOnly = DepositRead<bool>(OnlyMoney, industry, simSettlement, definition),
                    InfluenceOnly = DepositRead<bool>(OnlyInfluence, industry, simSettlement, definition)
                };

                string fullFlags = string.Empty;
                if (FiSettlementAvailableConstructions?.GetValue(simSettlement) is Array catalog)
                {
                    int count = CatalogSize(simSettlement, catalog);
                    string targetName = definition.Name.ToString();
                    int matchCount = 0;
                    object matchedAc = null;
                    for (int i = 0; i < count; i++)
                    {
                        object ac = catalog.GetValue(i);
                        if (ac == null) continue;
                        var acDef = FiAcConstructibleDefinition?.GetValue(ac) as ConstructibleDefinition;
                        if (acDef != null && acDef.Name.ToString() == targetName)
                        {
                            matchCount++;
                            matchedAc = ac;
                        }
                    }
                    if (matchCount > 1)
                    {
                        blockDetail = "DuplicateCatalogEntry(matchCount=" + matchCount + ")";
                        return false;
                    }
                    if (matchCount == 1 && matchedAc != null && FiAcFailureFlags != null)
                        fullFlags = FormatEngineFlags(FiAcFailureFlags.GetValue(matchedAc));
                }

                probe = new AvailableConstructionDto
                {
                    DefinitionName = definition.Name.ToString(),
                    Category = definition.ConstructibleType.ToString(),
                    IsSharedParticipation = definition is EmpireWideConstructionParticipationDefinition,
                    IsPositionable = definition.IsPositionable,
                    FailureFlags = aiFailureFlags ?? string.Empty,
                    FullFailureFlags = fullFlags,
                    BuyoutInputs = inputs
                };
                return true;
            }
            catch (Exception ex)
            {
                CaptureDiagnostics.Unavailable();
                blockDetail = "LiveChannelReadException:" + ex.GetType().Name;
                return false;
            }
        }
    }
}
