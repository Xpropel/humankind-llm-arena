using System;
using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    public sealed class QueuedConstructionDto
    {
        public string Unicity { get; set; }
        public QueuePresentationDto Presentation {get;set;}
        public int QueueIndex { get; set; }
        public ulong ConstructionId { get; set; }
        public string DefinitionName { get; set; }
        public string LocalizedName { get; set; }
        public string Category { get; set; }
        public float? ProductionCost { get; set; }
        public float? InvestedProduction { get; set; }
        public decimal? ProductionCostExact { get; set; }
        public decimal? InvestedProductionExact { get; set; }
        public float? TurnsRemainingEstimate { get; set; }
        public int? CurrentUiRemainingTurns { get; set; }
        public decimal? BuyoutMoneyExact {get;set;}
        public decimal? BuyoutPopulationExact {get;set;}
        public float? BuyoutMoneyCost { get; set; }
        public float? BuyoutPopulationCost { get; set; }
        public int TargetColumn { get; set; }
        public int TargetRow { get; set; }
        public int TargetTileIndex { get; set; }
        public string FailureFlags { get; set; }
    }

    /// <summary>Inputs to the settlement cursor, independent of funds and the selected site.</summary>
    public sealed class CatalogBuyoutInputs
    {
        public string SettlementStatus {get;set;}
        public bool? Captured {get;set;}
        public bool? BuyConstructionWithInfluence {get;set;}
        public bool? BuyoutWithMoney {get;set;}
        public bool? BuyoutWithInfluence {get;set;}
        public bool? BuyoutWithPopulation {get;set;}
        // Native SettlementScreen_BuyoutActionTypeItem scenario + unlock gates. Null without an observed gate.
        public bool? MoneyActionEnabledByScenario {get;set;}
        public bool? MoneyActionRequiresUnlock {get;set;}
        public bool? MoneyActionUnlockVisible {get;set;}
        public bool? InfluenceActionEnabledByScenario {get;set;}
        public bool? InfluenceActionRequiresUnlock {get;set;}
        public bool? InfluenceActionUnlockVisible {get;set;}
        public bool? PopulationActionEnabledByScenario {get;set;}
        public bool? PopulationActionRequiresUnlock {get;set;}
        public bool? PopulationActionUnlockVisible {get;set;}
        public bool? DefinitionAllowsBuyout {get;set;}
        public bool? DefinitionAllowsPopulation {get;set;}
        public bool? MoneyOnly {get;set;}
        public bool? InfluenceOnly {get;set;}

        private static readonly char[] FailureFlagSeparators = new char[] { ',', '|', ' ' };

        public static bool IsSharedParticipation(AvailableConstructionDto row)
        {
            if (row == null) return false;
            return row.IsSharedParticipation ?? row.Category == "EmpireWideConstructionParticipation";
        }

        public static bool IsSharedParticipation(QueuedConstructionDto row)
        {
            if (row == null) return false;
            return row.Category == "EmpireWideConstructionParticipation";
        }

        public static bool HasFailureFlag(AvailableConstructionDto row, string flag)
        {
            if (row == null || string.IsNullOrEmpty(flag)) return false;
            return HasFlagIn(row.FullFailureFlags, flag) || HasFlagIn(row.FailureFlags, flag);
        }

        private static bool HasFlagIn(string flags, string flag)
        {
            if (string.IsNullOrEmpty(flags)) return false;
            string[] parts = flags.Split(FailureFlagSeparators, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                if (string.Equals(parts[i], flag, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public static bool IsCurrencyDenied(AvailableConstructionDto row, string currency)
        {
            if (row == null || (currency != "Money" && currency != "Influence" && currency != "Population"))
                return false;
            return HasFailureFlag(row, "CanNeverBeBoughtOut") || HasFailureFlag(row, "CannotBeBoughtOutWith" + currency);
        }

        // Single source of truth matching SettlementCursorSnapshot.Synchronize + SettlementScreen_BuyoutActionTypeItem IL.
        // Evaluates currency-channel eligibility only (strictly separate from buildability and affordability).
        // Preserves Kleene lifted bool? semantics so unknown inputs stay null rather than false.
        public static bool? EvaluateCurrency(AvailableConstructionDto row, string currency)
        {
            if (row == null || (currency != "Money" && currency != "Influence" && currency != "Population"))
                return null;
            if (IsCurrencyDenied(row, currency))
                return false;
            var f = row.BuyoutInputs;
            if (f == null)
                return null;

            bool? scenarioEnabled;
            bool? requiresUnlock;
            bool? unlockVisible;
            if (currency == "Money")
            {
                scenarioEnabled = f.MoneyActionEnabledByScenario;
                requiresUnlock = f.MoneyActionRequiresUnlock;
                unlockVisible = f.MoneyActionUnlockVisible;
            }
            else if (currency == "Influence")
            {
                scenarioEnabled = f.InfluenceActionEnabledByScenario;
                requiresUnlock = f.InfluenceActionRequiresUnlock;
                unlockVisible = f.InfluenceActionUnlockVisible;
            }
            else
            {
                scenarioEnabled = f.PopulationActionEnabledByScenario;
                requiresUnlock = f.PopulationActionRequiresUnlock;
                unlockVisible = f.PopulationActionUnlockVisible;
            }

            // Mirrors SettlementScreen_BuyoutActionTypeItem.UpdateVisibility:
            //   if (!IsActionEnabled(action)) -> false
            //   if (IsValid && NeedToBeUnlocked) -> ShouldShowLockedAction(seat, ActionUnlockInfo) (unlockVisible)
            // When NeedToBeUnlocked == true and unlockVisible is unobserved (legacy snapshot), stays fail-closed null.
            bool? actionGate;
            if (scenarioEnabled == false)
                actionGate = false;
            else if (requiresUnlock == true)
                actionGate = scenarioEnabled == true
                    ? unlockVisible
                    : (unlockVisible == false ? (bool?)false : null);
            else if (requiresUnlock == false)
                actionGate = scenarioEnabled == true
                    ? (bool?)true
                    : (IsSharedParticipation(row) ? (bool?)null : true);
            else
                actionGate = IsSharedParticipation(row) ? (bool?)null : true;

            bool? regular;
            if (f.SettlementStatus == "BeingSettled" || f.SettlementStatus == "Camp" || f.SettlementStatus == "Evolving")
                regular = false;
            else if (f.SettlementStatus == "City" || f.SettlementStatus == "Relocating")
                regular = !f.Captured;
            else
                regular = null;

            // IL_159F handles MoneyOnly before the InfluenceOnly branch.
            if (currency == "Money")
                return f.DefinitionAllowsBuyout & f.BuyoutWithMoney & regular & (f.MoneyOnly | !f.InfluenceOnly) & actionGate;
            if (currency == "Population")
                return f.DefinitionAllowsPopulation & f.BuyoutWithPopulation & regular & !f.MoneyOnly & !f.InfluenceOnly & actionGate;
            if (currency == "Influence")
                return f.DefinitionAllowsBuyout & f.BuyoutWithInfluence & !f.MoneyOnly & (!regular | f.BuyConstructionWithInfluence) & actionGate;
            return null;
        }
    }

    // Native settlement cursor display amounts. No balance or transaction is inferred.
    public sealed class CatalogBuyoutPrices
    {
        public decimal? MoneyCost {get;set;}
        public decimal? InfluenceInstantCost {get;set;}
        public decimal? PopulationInstantCost {get;set;}
        public decimal? TotalBuyoutWithMoneyCost {get;set;}
        public decimal? TotalBuyoutWithInfluenceCost {get;set;}
        public decimal? TotalBuyoutWithPopulationCost {get;set;}
    }

    public sealed class AvailableConstructionDto
    {
        public CatalogBuyoutInputs BuyoutInputs {get;set;}
        public CatalogBuyoutPrices UiBuyoutPrices {get;set;}
        // Read from the active ruleset. Legacy snapshots omit these fields.
        public bool? IsEmpireWideConstruction { get; set; }
        public bool? IsSharedParticipation { get; set; }
        public bool? IsProvidingFameOnBuild { get; set; }
        public bool? IsHolySite { get; set; }
        public bool? ExtractResource { get; set; }
        public bool? IsWondrous { get; set; }
        public string ExtractorPoiConstraint { get; set; }
        public string ExtractorResourceName { get; set; }
        public bool? IsPositionable {get;set;}
        public string Unicity {get;set;}
        public bool? AllowsBoroughExtension {get;set;}
        /// <summary>True when native ConstructibleHelper.CheckTilePrerequisite confirms at least one legal overbuild target among this settlement's existing replaceable Extension districts; null on non-positionable items or legacy snapshots.</summary>
        public bool? Overbuildable {get;set;}
        public string VisibilityConstraint {get;set;}
        public string VisibilityStatus {get;set;}

        public string DefinitionName { get; set; }
        public string LocalizedName { get; set; }
        public string Category { get; set; }
        public bool IsAvailable { get; set; }
        public string FailureFlags { get; set; }
        public decimal? ProductionCostExact { get; set; }
        public float? ProductionCost { get; set; }
        public decimal? MoneyInstantExact { get; set; }
        public decimal? InfluenceInstantExact { get; set; }
        public decimal? PopulationInstantExact { get; set; }
        public decimal? InfluenceTotalExact { get; set; }
        public decimal? InfluenceBuyoutExact { get; set; }
        public float? MoneyInstantCost { get; set; }
        public float? InfluenceInstantCost { get; set; }
        public float? PopulationInstantCost { get; set; }
        public decimal? BuyoutMoneyExact {get;set;}
        public decimal? BuyoutInfluenceExact {get;set;}
        public float? BuyoutWithMoneyCost { get; set; }
        public float? BuyoutWithInfluenceCost { get; set; }
        public decimal? BuyoutPopulationExact { get; set; }
        public decimal? MoneyCompletionExact { get; set; }
        public int? NumberOfProductionTurns { get; set; }
        public int? ExactTurnsToBuild { get; set; }
        public string PlacementRequirements { get; set; }
        public bool? IsArtificialWonder { get; set; }
        public int AdditionalExploitationTiles { get; set; }
        [NativeSentinel("Native invalid cultural/shared provider empire index sentinel (-1 = self/none/unknown).")]
        public int ProviderEmpireIndex { get; set; } = -1;
        public List<string> EffectLines { get; set; } = new List<string>();
        public bool? ImmediateCityGainsAvailable { get; set; }
        public List<PropertyBreakdownLineDto> ImmediateCityGainLines { get; set; } = new List<PropertyBreakdownLineDto>();
        public List<DistrictPlacementOptionDto> ValidPlacementTiles { get; set; } = new List<DistrictPlacementOptionDto>();

        // Batch 2 (P0-B): engine legality / buyout / true placement-count surface.
        // Raw engine failure flags are the diagnostic source of truth; FailureFlags above stays masked.
        public string FullFailureFlags { get; set; } = string.Empty;

        /// <summary>Resource prerequisites from the L4/L1 constructible definition (empty = none/unknown).</summary>
        public List<ResourceRequirementDto> RequiredResources { get; set; } = new List<ResourceRequirementDto>();

        /// <summary>L4 <c>ConstructibleDefinition.MinimalPopulationPrerequisite</c>. Missing definition yields null.</summary>
        public int? MinimalPopulation { get; set; }

        // Legacy archived snapshot fields only; live R18+ Bridge leaves these null and client derives via CatalogBuyoutRules.
        public bool? CanBeBoughtOutWithMoney { get; set; }
        public bool? CanBeBoughtOutWithInfluence { get; set; }
        public bool? CanBeBoughtOutWithPopulation { get; set; }

        // Native order-validator GetBuyoutCost(Settlement, ConstructibleDefinition) / GetInfluenceBuyoutCost(Settlement, ConstructibleDefinition)
        // overloads (including ConstructiblePopulationCost in the RPN, distinct from pop=0 UI catalog quotes in UiBuyoutPrices).
        public decimal? OrderMoneyBuyoutExact { get; set; }
        public decimal? OrderInfluenceBuyoutExact { get; set; }

        public bool? CanAffordMoneyBuyout { get; set; }
        public bool? CanAffordPopulationBuyout { get; set; }
        public bool? CanAffordInfluenceBuyout { get; set; }
        /// <summary>Order-validator population affordability: Settlement.Population >= PopulationInstantCost + BuyoutWithPopulationCost.</summary>
        public bool? CanAffordOrderPopulationBuyout { get; set; }

        /// <summary>Total influence payment. Null when the game returned no quote.</summary>
        public float? InfluenceTotalCost { get; set; }

        /// <summary>Influence buyout payment before the instant cost.</summary>
        public float? InfluenceBuyoutCost { get; set; }

        // ---- True placement count / truncation (Batch 1 capped the tile list at 64) ----
        /// <summary>Count of unique, player-scoped native sites. A missing enumeration is unknown.</summary>
        public int? ValidPlacementTilesTotalCount { get; set; }

        /// <summary>Only available with a completed enumeration and its emitted rows.</summary>
        public bool? ValidPlacementTilesTruncated { get; set; }

        /// <summary>Optional cap recorded by archived snapshots. Current lists have no transport cap.</summary>
        public int? ValidPlacementTilesLimit { get; set; }

        /// <summary>Source order for a completed read, absent when the placement key was not resolved.</summary>
        public string ValidPlacementTileOrder { get; set; }

    }
}
