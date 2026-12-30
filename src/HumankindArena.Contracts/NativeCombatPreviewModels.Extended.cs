using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    public sealed class CombatBreakdownLineDto
    {
        public string Line { get; set; }
        public decimal? GainExact { get; set; }
        public string BaseValue { get; set; }
    }

    public sealed class AntiAirStrengthPreviewDto
    {
        public int EmpireIndex { get; set; }
        public int TerritoryIndex { get; set; }
        // Bind a reply to the same publicly observed pin without exposing native IDs in the panel.
        public int? SelectedAdminTileIndex { get; set; }
        public ulong? SelectedSettlementGuid { get; set; }
        public ulong? SelectedDistrictGuid { get; set; }
        public string TotalDisplay { get; set; }
        public string TotalDisplaySource { get; set; }
        public decimal? TotalAntiAirStrengthExact { get; set; }
        public List<CombatBreakdownLineDto> Lines { get; set; }
    }

    public sealed class RansackTradeNodePreviewDto
    {
        public int TargetTileIndex { get; set; }
        public int? Column { get; set; }
        public int? Row { get; set; }
        public bool? HasTarget { get; set; }
        public int? InitiatorEmpireIndex { get; set; }
        public int? TargetEmpireIndex { get; set; }
        public decimal? ScienceRewardEstimatedExact { get; set; }
        public decimal? FoodRewardEstimatedExact { get; set; }
        public decimal? MoneyRewardEstimatedExact { get; set; }
        public decimal? FameRewardEstimatedExact { get; set; }
        public decimal? InfluenceRewardEstimatedExact { get; set; }
        public decimal? PopulationRewardEstimatedExact { get; set; }
        public decimal? DiplomaticMoralGainForInitiatorExact { get; set; }
        public decimal? DiplomaticMoralGainForTargetExact { get; set; }
    }

    public sealed class StealTargetPreviewDto
    {
        public ulong ArmyGuid { get; set; }
        public int TerritoryIndex { get; set; }
        public bool? HasStealableTarget { get; set; }
        public int? StealableTileIndex { get; set; }
        public int? Column { get; set; }
        public int? Row { get; set; }
    }

    public sealed class LeechTargetPreviewDto
    {
        public int TileIndex { get; set; }
        public int? Column { get; set; }
        public int? Row { get; set; }
        public string FailureFlags { get; set; }
        public bool? CanLeech { get; set; }
    }

    public sealed class LeechTargetsPreviewDto
    {
        public ulong ArmyGuid { get; set; }
        public int TerritoryIndex { get; set; }
        public List<LeechTargetPreviewDto> Targets { get; set; }
    }

    public sealed class StealingTradeResourceDto
    {
        public int ResourceIndex { get; set; }
        public string ResourceName { get; set; }
        public int MaxTransit { get; set; }
    }

    public sealed class StealingTradeEmpireBreakdownDto
    {
        public int EmpireIndex { get; set; }
        public int? OverallResources { get; set; }
        public int? NumberOfDifferentResources { get; set; }
        public bool? IsFrozen { get; set; }
        public bool? IsStolen { get; set; }
        public List<StealingTradeResourceDto> Resources { get; set; }
    }

    public sealed class StealingTradeBreakdownPreviewDto
    {
        public int StealingTradeInfoIndex { get; set; }
        public ulong? ArmyGuid { get; set; }
        public int TileIndex { get; set; }
        public int? Column { get; set; }
        public int? Row { get; set; }
        public bool? IsStealing { get; set; }
        public int? SetupDurationRemaining { get; set; }
        public List<StealingTradeEmpireBreakdownDto> KnownEmpires { get; set; }
    }

    public sealed class ManipulatedStatusCategoryDto
    {
        public string Category { get; set; }
        public List<string> EffectLines { get; set; }
        public List<string> CostModifierLines { get; set; }
    }

    public sealed class ManipulatedStatusPreviewDto
    {
        public ulong SettlementGuid { get; set; }
        public List<ManipulatedStatusCategoryDto> Categories { get; set; }
    }

    public sealed class TerritoryStealthBreakdownPreviewDto
    {
        public int TerritoryIndex { get; set; }
        public List<CombatBreakdownLineDto> Lines { get; set; }
    }

    public sealed partial class NativeCombatQueryResponse
    {
        public NuclearReadinessPreviewDto NuclearReadiness { get; set; }
    }
}
