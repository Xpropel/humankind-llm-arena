using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Amplitude;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        // Synchronous L1 port of GameUtils.MilitaryForce.ComputeHealActionInfos /
        // ComputeUpgradeActionInfos using viewer-scoped AISnapshots.Game.MajorEmpires[seat]
        // MoneyStock & Resources and read-only DepartmentOfIndustry.FillResourceAccessInfoFor.
        // Zero 1Hz PresentationData dependency and zero mutating cost-helper calls.
        private static class OwnFormationQuote
        {
            private static readonly FieldInfo Health = UnitSimType == null ? null : AccessTools.Field(UnitSimType, "HealthRatio");
            private static readonly Type DeptIndustryType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfIndustry");
            private static readonly MethodInfo FillResourceAccess =
                (DeptIndustryType != null && MajorEmpireSimType != null)
                    ? AccessTools.Method(DeptIndustryType, "FillResourceAccessInfoFor",
                        new[] { typeof(ConstructibleDefinition), MajorEmpireSimType, typeof(ResourceAccessInfo[]).MakeByRefType() })
                    : null;

            internal static bool TryReadHealthFixedPoint(object live, out FixedPoint hp)
            {
                hp = default(FixedPoint);
                return live != null && TryReadPropertyFixedPoint(live, Health, out hp);
            }

            internal static bool SameUnitState(UnitCompleteState unit, object live)
            {
                return unit != null && live != null && FiUnitUnitDefinition?.GetValue(live) is UnitDefinition definition &&
                    definition.Name.ToString() == unit.DefinitionName && unit.HealthRatio.HasValue &&
                    TryReadPropertyFixedPoint(live, Health, out var hp) && NativeValue.Number(hp) == unit.HealthRatio;
            }

            private static bool HasMissingStrategicResources(AIEmpire seatEmpire, ResourceAccessInfo[] accessInfos)
            {
                if (accessInfos == null || accessInfos.Length == 0)
                    return false;
                var resources = seatEmpire.Resources;
                if (resources == null)
                    return true;
                for (int i = 0; i < accessInfos.Length; i++)
                {
                    var req = accessInfos[i];
                    int idx = (int)req.Resource;
                    if (idx < 0 || idx >= resources.Length)
                        return true;
                    // Exact match to ResourcesUtils.GetMissingStrategicResources (IL_011E..012F)
                    // and AI.Entities.MajorEmpire.HaveAccessToResources (IL_0027..0043).
                    if (!(resources[idx].AccessCount >= (float)req.MinimalLevelAccess))
                        return true;
                }
                return false;
            }

            private static ResourceAccessInfo[] ReadResourceAccess(ConstructibleDefinition def, object simEmpire)
            {
                if (def == null || simEmpire == null || FillResourceAccess == null)
                    return null;
                object[] args = { def, simEmpire, null };
                FillResourceAccess.Invoke(null, args);
                return args[2] as ResourceAccessInfo[];
            }

            private static FormationCareQuote ComputeHealActionInfos(
                AIEmpire seatEmpire,
                List<(ulong Guid, FixedPoint Cost, ResourceAccessInfo[] Access)> candidates,
                out FixedPoint totalCostFp)
            {
                totalCostFp = FixedPoint.Zero;
                var eligibleSubtotal = FixedPoint.Zero;
                var allTotal = FixedPoint.Zero;
                bool enoughStrategicForOne = false;
                var selected = new List<ulong>(candidates.Count);

                for (int i = 0; i < candidates.Count; i++)
                {
                    var item = candidates[i];
                    allTotal += item.Cost;
                    if (!HasMissingStrategicResources(seatEmpire, item.Access))
                    {
                        eligibleSubtotal += item.Cost;
                        enoughStrategicForOne = true;
                        selected.Add(item.Guid);
                    }
                }

                totalCostFp = enoughStrategicForOne ? eligibleSubtotal : allTotal;
                decimal? exact = NativeValue.ExactPrice(totalCostFp);
                if (!exact.HasValue)
                    return null;
                bool? enoughMoney = NativeValue.Present(seatEmpire.MoneyStock)
                    ? (bool?)(seatEmpire.MoneyStock >= totalCostFp)
                    : null;
                return new FormationCareQuote
                {
                    MoneyExact = exact.Value,
                    EnoughStrategicForOne = enoughStrategicForOne,
                    EnoughMoney = enoughMoney,
                    ResourceEligibleUnitIds = selected.ToArray()
                };
            }

            private static FormationCareQuote ComputeUpgradeActionInfos(
                AIEmpire seatEmpire,
                List<(ulong Guid, FixedPoint Cost, ResourceAccessInfo[] Access)> candidates,
                out FixedPoint totalCostFp)
            {
                return ComputeHealActionInfos(seatEmpire, candidates, out totalCostFp);
            }

            internal static void Read(
                int seat,
                ArmyCompleteState army,
                object empire,
                Dictionary<ulong, object> live,
                Dictionary<ulong, FixedPoint> healCostsFp,
                Dictionary<ulong, FixedPoint> upgradeCostsFp)
            {
                if (seat < 0 || seat > byte.MaxValue || army.OwnerEmpireIndex != seat || army.Units.Count == 0 ||
                    !army.Units.Any(u => u.HealthRatio < 1 || u.HasUpgrade == true))
                    return;
                try
                {
                    var game = AISnapshots.Game;
                    if (army.OwnCondition?.OwnRosterVerified != true || game?.MajorEmpires == null ||
                        seat >= game.MajorEmpires.Length)
                        return;
                    var copy = game.MajorEmpires[seat];
                    if (copy == null || copy.EmpireIndex != seat || (ulong)copy.SimulationEntityGUID == 0UL ||
                        copy.Resources == null)
                        return;

                    var hurtIds = new List<ulong>();
                    var hurtCandidates = new List<(ulong Guid, FixedPoint Cost, ResourceAccessInfo[] Access)>();
                    var upgradeIds = new List<ulong>();
                    var upgradeCandidates = new List<(ulong Guid, FixedPoint Cost, ResourceAccessInfo[] Access)>();

                    foreach (var u in army.Units)
                    {
                        if (!(u.UnitGuid is ulong id) || !live.TryGetValue(id, out var actor) ||
                            !(FiUnitUnitDefinition?.GetValue(actor) is UnitDefinition def) ||
                            def.Name.ToString() != u.DefinitionName || !TryReadPropertyFixedPoint(actor, Health, out var hp) ||
                            !u.HealthRatio.HasValue || NativeValue.Number(hp) != u.HealthRatio || !u.HasUpgrade.HasValue)
                            return;
                        if (hp <= FixedPoint.Zero)
                            return;

                        if (hp < FixedPoint.One)
                        {
                            if (healCostsFp == null || !healCostsFp.TryGetValue(id, out var price) ||
                                !u.HealCostExact.HasValue || NativeValue.ExactPrice(price) != u.HealCostExact)
                                return;
                            hurtIds.Add(id);
                            hurtCandidates.Add((id, price, ReadResourceAccess(def, empire)));
                        }
                        if (u.HasUpgrade == true)
                        {
                            if (!(MiGetUnitUpgradeDefinition?.Invoke(null, new[] { empire, actor }) is UnitDefinition target) ||
                                StaticString.IsNullOrEmpty(target.Name) || target.Name.ToString() != u.UpgradeDefinitionName)
                                return;
                            if (upgradeCostsFp == null || !upgradeCostsFp.TryGetValue(id, out var price) ||
                                !u.UpgradeCostExact.HasValue || NativeValue.ExactPrice(price) != u.UpgradeCostExact)
                                return;
                            upgradeIds.Add(id);
                            upgradeCandidates.Add((id, price, ReadResourceAccess(target, empire)));
                        }
                    }

                    if (!ReferenceEquals(game, AISnapshots.Game))
                        return;

                    if (hurtCandidates.Count > 0)
                    {
                        var data = ComputeHealActionInfos(copy, hurtCandidates, out FixedPoint healTotalFp);
                        if (data != null && ReferenceEquals(game, AISnapshots.Game) &&
                            FormationQuoteScope.Bound(hurtIds, data, out bool full))
                        {
                            army.OwnCondition.HealQuote = data;
                            if (full)
                            {
                                army.HealCostExact = data.MoneyExact;
                                army.HealCost = NativeValue.Price(healTotalFp);
                                army.HealCostKnown = army.HealCost.HasValue;
                            }
                        }
                    }

                    if (upgradeCandidates.Count > 0)
                    {
                        var data = ComputeUpgradeActionInfos(copy, upgradeCandidates, out FixedPoint upgradeTotalFp);
                        if (data != null && ReferenceEquals(game, AISnapshots.Game) &&
                            FormationQuoteScope.Bound(upgradeIds, data, out bool full))
                        {
                            army.OwnCondition.UpgradeQuote = data;
                            if (full)
                                army.UpgradeTotalCost = NativeValue.Price(upgradeTotalFp);
                        }
                    }
                }
                catch (Exception) { CaptureDiagnostics.Unavailable(); /* Preserve the independently verified per-unit values. */ }
            }
        }
    }
}
