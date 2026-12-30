using System;
using System.Reflection;
using HarmonyLib;
using SimEntityGUID = Amplitude.Mercury.Simulation.SimulationEntityGUID;
using WorldPosition = Amplitude.Mercury.WorldPosition;
using System.Collections.Generic;
using System.Collections;
using Amplitude;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Interop.AI;
using Amplitude.Mercury.Interop.AI.Data;
using Amplitude.Mercury.Interop.AI.Entities;
using HumankindArena.Contracts;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AISettlement = Amplitude.Mercury.Interop.AI.Entities.Settlement;
using SimFailureFlags = Amplitude.Mercury.Simulation.FailureFlags;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Batch 2 (P0-B) legality facts for settlements and own armies:
    /// <list type="bullet">
    /// <item>real L1 population-assignment policy + priority-ordered workplaces;</item>
    /// <item>the <c>city_admin</c> operation summaries (procession / inquisition / banish / sacrifice /
    /// buy_territory / liberate / change_capital / policy / revolution /
    /// unclaim_wonder) built from the viewer's own AI <c>SettlementActionInfo</c> mirrors,
    /// the viewer's purchase candidates and the engine's own <c>DepartmentOfTheInterior.Can*</c>
    /// predicates; empire-wide ops stay fail-closed/unknown here because their precise surface belongs to
    /// the wonders/empire-wide construction extraction;</item>
    /// <item><c>AvailableConstructionDto</c> legality / buyout / true placement-count enrichment;</item>
    /// <item><c>BlockedEmpireActions</c> from the viewer's own <c>MajorEmpire.ActionFailureFlags</c>;</item>
    /// <item>own-army upgrade / heal diagnostics (Batch 1 <c>CanUpgradeNow</c> was optimistic: it only
    /// checked upgrade definition + resources, not position / lock / mercenary / treasury).</item>
    /// </list>
    /// Read-only; every section is fail-open and never fabricates flags or availability.
    /// </summary>
    internal static partial class CompleteHumanStateExtractor
    {
        // ---- own-army upgrade legality reflection handles (mirrors DepartmentOfDefense.ValidateOrderUpgradeUnits) ----
        private static readonly Type EmpireSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Empire");
        private static readonly Type MajorEmpireSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");
        private static readonly Type ArmySimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Army");
        private static readonly Type UnitCollectionSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.UnitCollection");
        private static readonly Type UnitSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Unit");
        private static readonly Type SimEntityType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.SimulationEntity");
        private static readonly Type ConstructibleHelperType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.ConstructibleHelper");
        private static readonly Type UnitHelperType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.UnitHelper");
        private static readonly Type DeptTreasuryType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfTheTreasury");
        private static readonly Type DeptForeignAffairsType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfForeignAffairs");
        private static readonly FieldInfo FiMajorDeptTreasury = MajorEmpireSimType != null ? AccessTools.Field(MajorEmpireSimType, "DepartmentOfTheTreasury") : null;
        private static readonly FieldInfo FiMajorDeptForeignAffairs = MajorEmpireSimType != null ? AccessTools.Field(MajorEmpireSimType, "DepartmentOfForeignAffairs") : null;
        private static readonly PropertyInfo PiArmyIsLocked = ArmySimType != null ? AccessTools.Property(ArmySimType, "IsLocked") : null;
        private static readonly PropertyInfo PiArmyEmpireIndex = ArmySimType != null ? AccessTools.Property(ArmySimType, "EmpireIndex") : null;
        private static readonly FieldInfo FiArmyMercenaryIndex = ArmySimType != null ? AccessTools.Field(ArmySimType, "MercenaryIndex") : null;
        private static readonly FieldInfo FiUnitCollectionUnits = UnitCollectionSimType != null ? AccessTools.Field(UnitCollectionSimType, "Units") : null;
        private static readonly FieldInfo FiUnitCollectionWorldPos = UnitCollectionSimType != null ? AccessTools.Field(UnitCollectionSimType, "WorldPosition") : null;
        private static readonly FieldInfo FiUnitUnitDefinition = UnitSimType != null ? AccessTools.Field(UnitSimType, "UnitDefinition") : null;
        private static readonly FieldInfo FiSimEntityGuidField = SimEntityType != null ? AccessTools.Field(SimEntityType, "GUID") : null;
        private static readonly MethodInfo MiHasUpgradeUnitAbilityAt = DeptForeignAffairsType != null
            ? AccessTools.Method(DeptForeignAffairsType, "HasUpgradeUnitAbilityAt", new[] { typeof(int) })
            : null;
        private static readonly MethodInfo MiGetUnitUpgradeDefinition = (UnitHelperType != null && EmpireSimType != null && UnitSimType != null)
            ? AccessTools.Method(UnitHelperType, "GetUnitUpgradeDefinition", new[] { EmpireSimType, UnitSimType })
            : null;
        private static readonly MethodInfo MiCanUnitUpgradeIntoUnit = UnitHelperType != null
            ? AccessTools.Method(UnitHelperType, "CanUnitUpgradeIntoUnit", new[] { typeof(UnitDefinition), typeof(UnitDefinition) })
            : null;
        private static readonly FieldInfo FiUnitDefResourcePrereqs = typeof(UnitDefinition).GetField(
            "ResourceAccessPrerequisites", BindingFlags.Public | BindingFlags.Instance);
        private static readonly MethodInfo MiCheckResourcePrerequisite = (ConstructibleHelperType != null && EmpireSimType != null && FiUnitDefResourcePrereqs != null)
            ? AccessTools.Method(ConstructibleHelperType, "CheckPrerequisite", new[] { FiUnitDefResourcePrereqs.FieldType, EmpireSimType })
            : null;
        private static readonly MethodInfo MiGetUpgradeCost = DeptTreasuryType != null
            ? AccessTools.Method(DeptTreasuryType, "GetUpgradeCost", new[] { typeof(UnitDefinition) })
            : null;
        private static readonly MethodInfo MiTreasuryCanAfford = DeptTreasuryType != null
            ? AccessTools.Method(DeptTreasuryType, "CanAfford", new[] { typeof(FixedPoint) })
            : null;
        // =========================================================================================
        // Settlement legality (assignment policy / workplaces / city_admin op summaries)
        // =========================================================================================
        private static SandboxLegalityAccess.SettlementL1Facts PopulateSettlementLegalityFacts(
            SettlementCompleteState dto,
            AISettlement settlement,
            AIEmpire viewerEmpire,
            Amplitude.Mercury.Interop.AI.WorldSnapshot worldSnap)
        {
            SandboxLegalityAccess.SettlementL1Facts l1Facts = null;
            if (dto == null || settlement == null || viewerEmpire == null) return null;

            try
            {
                l1Facts = SandboxLegalityAccess.TryGetSettlementL1Facts(dto.SettlementGuid, viewerEmpire.EmpireIndex);
                if (l1Facts != null && l1Facts.Valid)
                {
                    if (!string.IsNullOrEmpty(l1Facts.PopulationAssignmentPolicyName))
                    {
                        dto.PopulationAssignmentPolicyName = l1Facts.PopulationAssignmentPolicyName;
                        // Batch 1 legacy field is read by old renderers; mirror the real value.
                        dto.AssignmentPolicyName = l1Facts.PopulationAssignmentPolicyName;
                    }
                    dto.WorkplacePriorityOrder = l1Facts.WorkplacePriorityOrder;
                    HumankindArena.PlayerScope.WorkplaceRanks.Attach(dto, l1Facts.AssignmentWeights);
                    dto.QueuedPopulation = l1Facts.QueuedPopulation;
                }
            }
            catch
            {
                dto.PopulationAssignmentPolicyName = string.Empty;
            }

            try
            {
                dto.SettlementActionSummaries = BuildSettlementActionSummaries(dto, settlement, viewerEmpire);
            }
            catch
            {
                dto.SettlementActionSummaries = new List<SettlementActionSummaryDto>();
            }

            try
            {
                PopulateDepositDevelopmentOptions(dto, settlement, viewerEmpire, worldSnap);
            }
            catch
            {
                dto.DepositDevelopmentOptions = new List<DepositDevelopmentOptionDto>();
            }

            return l1Facts;
        }

        /// <summary>
        /// Builds the <c>city_admin</c> op summaries for one own settlement. Only engine-proven
        /// availability sets <see cref="SettlementActionSummaryDto.CanDoNow"/>;
        /// unknown/unsupported ops stay false with empty flags (callers must treat that as "unknown").
        /// </summary>
        private static List<SettlementActionSummaryDto> BuildSettlementActionSummaries(
            SettlementCompleteState dto,
            AISettlement settlement,
            AIEmpire viewerEmpire)
        {
            var summaries = new List<SettlementActionSummaryDto>();
            summaries.Add(MapSettlementActionInfoSummary("procession", settlement.ProcessionActionInfos));
            summaries.Add(MapSettlementActionInfoSummary("inquisition", settlement.InquisitionActionInfos));
            summaries.Add(MapSettlementActionInfoSummary("banish", settlement.BanishActionInfos));
            summaries.Add(MapSettlementActionInfoSummary("sacrifice", settlement.SacrificeActionInfos));

            // The engine prices a merge for a specific source and destination. Preserve
            // those rows only in AbsorbableCities, even if just one quote was read.

            // Purchase quotes also remain per target in PurchasableTerritories.

            // The department handles ownership, status, current capital, cooldowns and
            // original empire. Preserve its combined flags, including on the current capital.
            foreach (var row in new[]
            {
                new SettlementActionSummaryDto { OperationName = "liberate", ActionName = "LiberateSettlement" },
                new SettlementActionSummaryDto { OperationName = "change_capital", ActionName = "ChangeCapital" }
            })
            {
                if (SandboxLegalityAccess.TryGetSettlementAdminLegality(
                    viewerEmpire.EmpireIndex, dto.SettlementGuid, row.OperationName, out var verdict))
                {
                    row.AvailabilityKnown = true;
                    row.IsAvailable = row.CanDoNow = verdict.Available;
                    row.FailureFlags = verdict.FailureFlags;
                }
                summaries.Add(row);
            }

            // Never derive a verdict from a status string. The assignment predicate is scoped
            // to the actual policy named on the row. Other choices require their own validation.
            foreach (var action in new[]
            {
                new SettlementActionSummaryDto { OperationName = "policy", ActionName = "SetAssignmentPolicyDefinition",
                    ItemName = dto.PopulationAssignmentPolicyName }
            })
            {
                bool? verdict = SandboxLegalityAccess.ValidateOwnCityAction(viewerEmpire.EmpireIndex, dto.SettlementGuid,
                    action.OperationName, action.ItemName);
                action.AvailabilityKnown = verdict.HasValue;
                action.CanDoNow = action.IsAvailable = verdict == true;
                summaries.Add(action);
            }
            // Revolution is read-only. Empire targets are resolved after Domain 11 has completed.
            summaries.Add(new SettlementActionSummaryDto { OperationName = "revolution", ActionName = "RevolutionState" });
            summaries.Add(new SettlementActionSummaryDto { OperationName = "unclaim_wonder", ActionName = "UnclaimArtificialWonder" });

            return summaries;
        }

        private static SettlementActionSummaryDto MapSettlementActionInfoSummary(string operationName, SettlementActionInfo info)
        {
            // Batch 2 live audit: the AI snapshot does NOT populate SettlementActionInfo.ActionType for the
            // procession/inquisition/banish/sacrifice rows (it stays at enum default 0 = RenameSettlement),
            // while the per-op costs/failure flags ARE correct. Use the canonical engine ActionType name that
            // this row represents instead of leaking that default sentinel to the LLM.
            string actionName;
            switch (operationName)
            {
                case "procession":
                case "Procession":
                    actionName = "SettlementProcession"; break;
                case "inquisition":
                case "Inquisition":
                    actionName = "InquisitionOnSettlement"; break;
                case "banish":
                case "Banish":
                    actionName = "BanishPopulationFromSettlement"; break;
                case "sacrifice":
                case "Sacrifice":
                    actionName = "SacrificePopulation"; break;
                default: actionName = info.ActionType.ToString(); break;
            }

            var summary = new SettlementActionSummaryDto
            {
                OperationName = operationName,
                ActionName = actionName,
                IsAvailable = info.IsValid,
                AvailabilityKnown = true,
                CanDoNow = info.IsValid,
                MoneyCostExact = NativeValue.ExactPrice(info.MoneyCost),
                InfluenceCostExact = NativeValue.ExactPrice(info.InfluenceCost),
                PopulationCostExact = NativeValue.ExactPrice(info.PopulationCost),
                MoneyCost = NativeValue.Price(info.MoneyCost),
                InfluenceCost = NativeValue.Price(info.InfluenceCost),
                PopulationCost = NativeValue.Price(info.PopulationCost),
                CooldownDuration = PublicTimer(info.CooldownDuration),
                RemainingCooldown = PublicTimer(info.RemainingCooldown),
                StatusDefinitionName = info.StatusDefinitionName.ToString(),
                IsToggledOn = info.IsToggledOn,
                WarningFlags = info.SettlementActionWarning.ToString(),
                FailureFlags = info.FailureFlags.ToString()
            };

            // Legacy merged single-currency cost, same precedence as the Batch 1 mapper.
            if (summary.InfluenceCost > 0f)
            {
                summary.Cost = summary.InfluenceCost;
                summary.CostExact = summary.InfluenceCostExact;
                summary.CurrencyType = "Influence";
            }
            else if (summary.MoneyCost > 0f)
            {
                summary.Cost = summary.MoneyCost;
                summary.CostExact = summary.MoneyCostExact;
                summary.CurrencyType = "Money";
            }
            else if (summary.PopulationCost > 0f)
            {
                summary.Cost = summary.PopulationCost;
                summary.CostExact = summary.PopulationCostExact;
                summary.CurrencyType = "Population";
            }
            else
            {
                summary.Cost = summary.InfluenceCost == 0 && summary.MoneyCost == 0 && summary.PopulationCost == 0 ? (float?)0f : null;
                summary.CostExact = summary.Cost == 0 ? (decimal?)0m : null;
                summary.CurrencyType = summary.Cost.HasValue ? "None" : string.Empty;
            }

            var unlock = info.ActionUnlockInfo;
            if (!unlock.NeedToBeUnlocked)
            {
                ActionType? mappedAction = null;
                switch (operationName)
                {
                    case "procession":
                    case "Procession":
                        mappedAction = ActionType.SettlementProcession;
                        break;
                    case "inquisition":
                    case "Inquisition":
                        mappedAction = ActionType.InquisitionOnSettlement;
                        break;
                    case "banish":
                    case "Banish":
                        mappedAction = ActionType.BanishPopulationFromSettlement;
                        break;
                    case "sacrifice":
                    case "Sacrifice":
                        // IL-verified (DepartmentOfTheInterior.CanSettlementSacrificePopulation): Sacrifice is gated
                        // by SacrificialDistrictDefinition rather than DepartmentOfScience.ActionUnlockInfo;
                        // Amplitude.Mercury.Data.Simulation.ActionType has no SacrificePopulation member
                        // (SettlementActionType.SacrificePopulation exists only in Interop).
                        break;
                    case "RaiseReservist":
                        mappedAction = ActionType.RaiseSettlementReservistArmy;
                        break;
                    case "EvolveToCity":
                        mappedAction = ActionType.EvolveOutpostToCity;
                        break;
                }
                if (mappedAction.HasValue && SandboxLegalityAccess.TryGetActionUnlockInfo(mappedAction.Value, out var nativeUnlock) &&
                    nativeUnlock.NeedToBeUnlocked)
                {
                    unlock = nativeUnlock;
                }
            }
            if (unlock.NeedToBeUnlocked)
            {
                string typeName = unlock.UnlockedByDatatableElementType != null
                    ? unlock.UnlockedByDatatableElementType.Name
                    : string.Empty;
                string elementName = unlock.UnlockedByDatatableElementName.ToString();
                string subElementName = unlock.UnlockedBySubElementName.ToString();
                if (!string.IsNullOrEmpty(elementName) || !string.IsNullOrEmpty(typeName))
                {
                    summary.UnlockSource = typeName + "|" + elementName + "|" + subElementName;
                    summary.UnlockRequirement = elementName;
                }
            }
            return summary;
        }

        // =========================================================================================
        // AvailableConstruction legality / buyout / true placement counts
        // =========================================================================================
        /// <summary>
        /// Fills the Batch 2 legality fields of an <see cref="AvailableConstructionDto"/>:
        /// raw <c>FullFailureFlags</c> (AI snapshot keeps the unmasked engine flags), L4 constructible
        /// definition flags/prerequisites (zero reflection) and 闂?when the L1 settlement facts are
        /// available 闂?exact Influence instant+buyout totals and affordability from
        /// <c>DepartmentOfTheTreasury</c>/<c>DepartmentOfCulture</c>.
        /// </summary>
        private const Amplitude.Mercury.Simulation.ConstructionFailureFlags HiddenSpawnArmyFailureMask =
            Amplitude.Mercury.Simulation.ConstructionFailureFlags.SettlementSpawnLocationIsFull |
            Amplitude.Mercury.Simulation.ConstructionFailureFlags.NomadicArmyAtSpawnLocation |
            Amplitude.Mercury.Simulation.ConstructionFailureFlags.NomadicUnitCannotBeAddedToRegularArmy |
            Amplitude.Mercury.Simulation.ConstructionFailureFlags.MercenaryArmyAtSpawnLocation;

        internal static Amplitude.Mercury.Simulation.ConstructionFailureFlags MaskHiddenSpawnArmyFailureFlags(
            Amplitude.Mercury.Simulation.ConstructionFailureFlags flags,
            ConstructibleDefinition definition,
            AISettlement settlement,
            int viewer)
        {
            if ((flags & HiddenSpawnArmyFailureMask) == 0 || !(definition is UnitDefinition unitDef))
                return flags;
            var spawnType = unitDef.SpawnType;
            if (spawnType == UnitSpawnType.Air || spawnType == UnitSpawnType.Missile)
                return flags;
            if (!TryResolveAiSpawnTile(settlement, spawnType, out int spawnTileIndex, out var spawnArmy))
                return flags & ~HiddenSpawnArmyFailureMask;
            return ShouldMaskHiddenSpawnArmyFlags(spawnTileIndex, spawnArmy, viewer)
                ? (flags & ~HiddenSpawnArmyFailureMask)
                : flags;
        }

        internal static Amplitude.Mercury.Simulation.ConstructionFailureFlags MaskHiddenSpawnArmyFailureFlagsByTile(
            Amplitude.Mercury.Simulation.ConstructionFailureFlags flags,
            ConstructibleDefinition definition,
            int spawnTileIndex,
            int viewer)
        {
            if ((flags & HiddenSpawnArmyFailureMask) == 0 || !(definition is UnitDefinition unitDef))
                return flags;
            var spawnType = unitDef.SpawnType;
            if (spawnType == UnitSpawnType.Air || spawnType == UnitSpawnType.Missile)
                return flags;
            return ShouldMaskHiddenSpawnArmyFlags(spawnTileIndex, null, viewer)
                ? (flags & ~HiddenSpawnArmyFailureMask)
                : flags;
        }

        private static bool TryResolveAiSpawnTile(
            AISettlement settlement, UnitSpawnType spawnType, out int tileIndex, out Army spawnArmy)
        {
            tileIndex = -1;
            spawnArmy = null;
            var spawns = settlement?.UnitSpawnPositionsPerUnitSpawnType;
            if (spawns == null) return false;
            int idx = (int)spawnType;
            if (idx >= 0 && idx < spawns.Length && spawns[idx].Type == spawnType)
            {
                if (!spawns[idx].Position.IsWorldPositionValid()) return false;
                tileIndex = spawns[idx].Position.ToTileIndex();
                spawnArmy = spawns[idx].Army;
                return tileIndex >= 0;
            }
            for (int i = 0; i < spawns.Length; i++)
            {
                if (spawns[i].Type != spawnType) continue;
                if (!spawns[i].Position.IsWorldPositionValid()) return false;
                tileIndex = spawns[i].Position.ToTileIndex();
                spawnArmy = spawns[i].Army;
                return tileIndex >= 0;
            }
            return false;
        }

        private static bool ShouldMaskHiddenSpawnArmyFlags(int spawnTileIndex, Army spawnArmy, int viewer)
        {
            if (viewer < 0 || spawnTileIndex < 0)
                return true;
            var gameSnap = AISnapshots.Game;
            var worldSnap = AISnapshots.World;
            if (gameSnap == null || worldSnap?.Tiles == null || spawnTileIndex >= worldSnap.Tiles.Length)
                return true;
            var army = spawnArmy ?? worldSnap.Tiles[spawnTileIndex].Army;
            if (army == null)
                return true;
            if (army.EmpireIndex == viewer)
                return false;
            if (gameSnap.VisibilityMap == null || spawnTileIndex >= gameSnap.VisibilityMap.Length ||
                !gameSnap.IsPositionVisibleFor(spawnTileIndex, viewer))
                return true;
            return IsArmyInvisibleToViewer(army, viewer);
        }

        private static void ApplyAvailableConstructionLegality(
            AvailableConstructionDto acDto,
            AvailableConstruction ac,
            AISettlement settlement,
            int viewer,
            SandboxLegalityAccess.SettlementL1Facts l1Facts)
        {
            if (acDto == null) return;
            try
            {
                var maskedFlags = MaskHiddenSpawnArmyFailureFlags(ac.FailureFlags, ac.ConstructibleDefinition, settlement, viewer);
                var maskedFullFlags = MaskHiddenSpawnArmyFailureFlags(ac.FullFailureFlags, ac.ConstructibleDefinition, settlement, viewer);
                acDto.FailureFlags = NativeFlags.Describe(maskedFlags);
                acDto.FullFailureFlags = NativeFlags.Describe(maskedFullFlags);
                if (maskedFlags != ac.FailureFlags || maskedFullFlags != ac.FullFailureFlags)
                {
                    const Amplitude.Mercury.Simulation.ConstructionFailureFlags extensionCapMask =
                        Amplitude.Mercury.Simulation.ConstructionFailureFlags.NotEnoughAvailableExtensions |
                        Amplitude.Mercury.Simulation.ConstructionFailureFlags.NotEnoughAvailableExtensionsForCamp;
                    acDto.IsAvailable = maskedFlags == Amplitude.Mercury.Simulation.ConstructionFailureFlags.None &&
                        (maskedFullFlags & extensionCapMask) == Amplitude.Mercury.Simulation.ConstructionFailureFlags.None;
                }
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                // Non-fatal.
            }

            try
            {
                var definition = ac.ConstructibleDefinition;
                if (definition != null)
                {
                    acDto.MinimalPopulation = NativeValue.FiniteTurns(definition.MinimalPopulationPrerequisite);
                    acDto.RequiredResources = BuildConstructibleResourceRequirements(definition);
                }
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                // Non-fatal.
            }

            if (l1Facts == null || !l1Facts.Valid || string.IsNullOrEmpty(acDto.DefinitionName) ||
                !l1Facts.AvailableConstructions.TryGetValue((acDto.DefinitionName, ac.ProviderEmpireIndex),out var facts) ||
                facts==null)return;
            try
            {
                acDto.BuyoutInputs=facts.BuyoutInputs;
                acDto.UiBuyoutPrices=facts.UiBuyoutPrices;
                // Raw native order buyout costs remain unmasked; gate executability via BuyoutInputs.DefinitionAllowsBuyout.
                acDto.OrderMoneyBuyoutExact=facts.OrderMoneyBuyoutExact;
                acDto.OrderInfluenceBuyoutExact=facts.OrderInfluenceBuyoutExact;
                acDto.Overbuildable=facts.Overbuildable;
                if (!string.IsNullOrEmpty(facts.FullFailureFlags)) acDto.FullFailureFlags = facts.FullFailureFlags;
                // R18 A-01: Bridge emits raw native BuyoutInputs only; client derives channel eligibility via CatalogBuyoutRules.
                acDto.NumberOfProductionTurns = NativeValue.FiniteTurns(facts.NumberOfProductionTurns);
                if (facts.NumberOfProductionTurns is int turns && turns >= 0 && turns != int.MaxValue &&
                    NativeValue.Cost(ac.ProductionCost)) acDto.ExactTurnsToBuild = turns;
                acDto.BuyoutPopulationExact = facts.BuyoutPopulationExact;
                acDto.CanAffordMoneyBuyout=facts.CanAffordMoneyBuyout;
                acDto.CanAffordPopulationBuyout=facts.CanAffordPopulationBuyout;
                acDto.CanAffordInfluenceBuyout=facts.CanAffordInfluenceBuyout;
                acDto.CanAffordOrderPopulationBuyout=facts.CanAffordOrderPopulationBuyout;
                acDto.InfluenceTotalExact = facts.InfluenceTotalCost;
                acDto.InfluenceBuyoutExact = facts.InfluenceBuyoutCost;
                acDto.InfluenceTotalCost = (float?)facts.InfluenceTotalCost;
                acDto.InfluenceBuyoutCost = (float?)facts.InfluenceBuyoutCost;
                if (facts.InfluenceInstantCost.HasValue)
                {
                    acDto.InfluenceInstantExact = facts.InfluenceInstantCost;
                    acDto.InfluenceInstantCost = (float?)facts.InfluenceInstantCost;
                }
                if (facts.MoneyInstantCost.HasValue)
                {
                    acDto.MoneyInstantExact = facts.MoneyInstantCost;
                    acDto.MoneyInstantCost = (float?)facts.MoneyInstantCost;
                }
                if (facts.PopulationInstantCost.HasValue)
                {
                    acDto.PopulationInstantExact = facts.PopulationInstantCost;
                    acDto.PopulationInstantCost = (float?)facts.PopulationInstantCost;
                }
                if (facts.ResourceAccessInfos.Count > 0) acDto.RequiredResources = facts.ResourceAccessInfos;
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                // Non-fatal.
            }
        }

        private static List<ResourceRequirementDto> BuildConstructibleResourceRequirements(ConstructibleDefinition definition)
        {
            var requirements = new List<ResourceRequirementDto>();
            if (definition?.ResourceAccessPrerequisites == null) return requirements;
            var prerequisites = definition.ResourceAccessPrerequisites;
            for (int i = 0; i < prerequisites.Length; i++)
            {
                var prerequisite = prerequisites[i];
                requirements.Add(new ResourceRequirementDto
                {
                    ResourceName = prerequisite.Resource.ToString(),
                    ResourceDefinitionName = string.Empty,
                    IsStrategic = TryResolveResourceIsStrategic(prerequisite.Resource)
                });
            }
            return requirements;
        }

        /// <summary>
        /// DistrictPlacementSnapshot can include undiscovered hexes even in an owned territory.
        /// Filter before counting. Retain engine order within the visible set.
        /// </summary>
        private static void PopulateValidPlacementTiles(
            AvailableConstructionDto acDto,
            AvailableConstruction ac,
            AISettlement settlement,
            DistrictPlacementSnapshot placementSnap,
            Amplitude.Mercury.Interop.AI.WorldSnapshot worldSnap,
            List<int> validTilesBuffer)
        {
            if (acDto == null || settlement?.Territories == null) return;
            if (ac.ConstructibleDefinition == null || !ac.ConstructibleDefinition.IsPositionable) return;
            if (worldSnap?.Tiles == null) return;

            var viewer = settlement.Empire as AIEmpire;
            if (viewer == null) return;
            if (TryPopulateNativeValidPlacementTiles(acDto, ac, settlement, viewer, worldSnap))
                return;
            if (placementSnap == null) return;
            bool complete = VisitPlacementSnapshot(settlement, ac.ConstructibleDefinition.Name, placementSnap,
                worldSnap, validTilesBuffer, (tileIndex, territory) =>
                {
                    var worldPosition = worldSnap.Tiles[tileIndex].WorldPosition;
                    acDto.ValidPlacementTiles.Add(new DistrictPlacementOptionDto
                    {
                        TileIndex = tileIndex, Column = worldPosition.Column, Row = worldPosition.Row,
                        TerritoryIndex = territory, RawTileFims = MapSafeTileFimsPublic(worldSnap, tileIndex, viewer)
                    });
                }, out int? accessibleCount);
            // An unresolved placement key or missing territory data cannot prove an empty list.
            if (!complete)
            {
                acDto.ValidPlacementTiles.Clear();
                return;
            }
            acDto.ValidPlacementTilesLimit = null;
            acDto.ValidPlacementTilesTotalCount = accessibleCount;
            acDto.ValidPlacementTilesTruncated = acDto.ValidPlacementTiles.Count < accessibleCount.Value;
            acDto.ValidPlacementTileOrder = "EngineTerritoryOrder";
        }

        // The engine caches per-definition placement bits for the catalog. An on-demand evaluation
        // checks individual sites again. Use the identical exploration and city filter for both reads.
        internal static bool VisitPlacementSnapshot(AISettlement settlement, StaticString definitionName,
            DistrictPlacementSnapshot placementSnap, Amplitude.Mercury.Interop.AI.WorldSnapshot worldSnap,
            List<int> validTilesBuffer, System.Action<int,int> visit, out int? accessibleCount)
        {
            accessibleCount=null;
            var game = AISnapshots.Game;
            var viewer = settlement?.Empire as AIEmpire;
            if (game == null || viewer == null || placementSnap == null || settlement.Territories == null ||
                worldSnap?.Tiles == null || worldSnap.TileInfo == null || worldSnap.TerritoryInfo == null) return false;
            var seen = new HashSet<int>();
            bool complete = true;
            for (int t = 0; t < settlement.Territories.Length; t++)
            {
                var territory = settlement.Territories[t];
                if (territory == null) { complete = false; continue; }
                if (placementSnap.TryFindTerritoryValidity(territory.TerritoryIndex, definitionName, out bool territoryValid)
                    && !territoryValid)
                {
                    continue;
                }
                validTilesBuffer.Clear();
                if (!placementSnap.TryFindValidTiles(territory, definitionName, validTilesBuffer))
                {
                    complete = false;
                    continue;
                }
                for (int v = 0; v < validTilesBuffer.Count; v++)
                {
                    int tileIndex = validTilesBuffer[v];
                    if (!IsVisibleCityPlacement(game, worldSnap, viewer.EmpireIndex, settlement.SimulationEntityGUID,
                        tileIndex, out int districtTerritory) || districtTerritory != territory.TerritoryIndex ||
                        !seen.Add(tileIndex)) continue;
                    visit(tileIndex, districtTerritory);
                }
            }
            if (complete) accessibleCount=seen.Count;
            return complete;
        }

        internal static bool IsOwnConstructionSite(int viewer,int tile)
        {
            var world=AISnapshots.World;
            if (world?.TileInfo == null || world.TerritoryInfo == null || tile<0 || tile>=world.TileInfo.Length)
                return false;
            int zone=world.TileInfo[tile].TerritoryIndex;
            return zone>=0 && zone<world.TerritoryInfo.Length &&
                IsVisibleCityPlacement(AISnapshots.Game,world,viewer,world.TerritoryInfo[zone].SettlementGUID,tile,out _);
        }

        internal static bool IsVisibleCityPlacement(Amplitude.Mercury.Interop.AI.GameSnapshot game,
            Amplitude.Mercury.Interop.AI.WorldSnapshot world, int viewer, ulong settlement, int tile, out int territory)
        {
            territory = -1;
            if (viewer < 0 || settlement == 0 || game?.MajorEmpires == null || game.ExplorationMap == null ||
                world?.Tiles == null || world.TileInfo == null || world.TerritoryInfo == null ||
                tile < 0 || tile >= world.Tiles.Length || tile >= world.TileInfo.Length ||
                tile >= game.ExplorationMap.Length || !game.IsPositionExploredFor(tile, viewer)) return false;
            int zone = world.TileInfo[tile].TerritoryIndex;
            if (zone < 0 || zone >= world.TerritoryInfo.Length ||
                world.TerritoryInfo[zone].EmpireIndex != viewer ||
                (ulong)world.TerritoryInfo[zone].SettlementGUID != settlement) return false;
            // Own placement does not require current sight. Explicit visibility
            // prerequisites remain with the engine, including on remote coasts.
            foreach (var empire in game.MajorEmpires)
            {
                if (empire?.EmpireIndex != viewer || empire.Settlements == null) continue;
                foreach (var city in empire.Settlements)
                {
                    if (city?.Empire?.EmpireIndex != viewer || (ulong)city.SimulationEntityGUID != settlement ||
                        city.Territories == null) continue;
                    foreach (var attached in city.Territories)
                        if (attached != null && attached.TerritoryIndex == zone)
                        {
                            territory = zone;
                            return true;
                        }
                }
            }
            return false;
        }

        // =========================================================================================
        // Empire-level blocked actions (viewer's own AI snapshot; zero reflection)
        // =========================================================================================
        /// <summary>
        /// Collects the viewer's own blocked empire actions from
        /// <c>AI.Entities.MajorEmpire.ActionFailureFlags[(int)ActionType]</c> (the same array the engine's
        /// own <c>IsActionAvailable</c> reads). Only non-None entries are emitted; foreign empires never.
        /// </summary>
        private static void PopulateBlockedEmpireActions(TurnMetaAndVictoryState meta, AIEmpire viewerEmpire)
        {
            if (meta == null || viewerEmpire?.ActionFailureFlags == null) return;
            try
            {
                var actionFlags = viewerEmpire.ActionFailureFlags;
                for (int i = 0; i < actionFlags.Length; i++)
                {
                    string flagText = FormatEngineEnumFlags(actionFlags[i]);
                    if (string.IsNullOrEmpty(flagText) || string.Equals(flagText, "None", StringComparison.Ordinal))
                        continue;
                    string actionTypeName = Enum.IsDefined(typeof(ActionType), i)
                        ? ((ActionType)i).ToString()
                        : "ActionType_" + i;
                    meta.BlockedEmpireActions.Add(new BlockedEmpireActionDto
                    {
                        ActionTypeName = actionTypeName,
                        FailureFlags = flagText
                    });
                }
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                // Fail-open: no blocked-action rows rather than fabricated ones.
            }
        }

        // =========================================================================================
        // Read native validators for each current formation. An unresolved roster stays unavailable.
        private static void ApplyOwnArmyLegalityFacts(EmpireCompleteHumanView view,AIEmpire viewerEmpire)
        {
            if (viewerEmpire==null || view?.Military?.OwnArmies==null ||
                view.Meta.EmpireIndex!=viewerEmpire.EmpireIndex)return;
            foreach (var army in view.Military.OwnArmies)
            {
                if (army==null || army.OwnerEmpireIndex!=viewerEmpire.EmpireIndex)continue;
                try
                {
                    string reason=ReadArmyCare(viewerEmpire.EmpireIndex,army);
                    if (reason!=null)
                        view.DiagnosticsWarnings.Add($"Own formation {army.ArmyGuid} has incomplete care data because {reason}.");
                }
                catch (Exception)
                {
                    view.DiagnosticsWarnings.Add($"Own formation {army.ArmyGuid} care data unavailable.");
                }
            }
        }

        private static bool IsArmyInstance(object obj)
        {
            return obj != null && (ArmySimType == null || ArmySimType.IsInstanceOfType(obj));
        }

        private static ulong TryGetUnitGuid(object unit)
        {
            try
            {
                object raw = FiSimEntityGuidField != null ? FiSimEntityGuidField.GetValue(unit) : null;
                if (raw is SimEntityGUID guid) return (ulong)guid;
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                // Non-fatal.
            }
            return 0UL;
        }

        /// <summary>Rejects the engine FixedPoint.MaxValue "impossible cost" sentinel.</summary>
        private static bool IsSaneCost(FixedPoint value)
        {
            return NativeValue.Cost(value);
        }
    }
}
