using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    public sealed partial class NativeEmpireQueryRequest
    {
        public ulong? EntityGuid { get; set; }
        public string PropertyName { get; set; }
        public string SubPropertyName { get; set; }
        public ulong? DistrictGuid { get; set; }
        public int? TileIndex { get; set; }
        public List<int> TileIndices { get; set; }
        public int? TradeNodeIndex { get; set; }
        public string AxisName { get; set; }
        public string MinorTreatyName { get; set; }
        public ulong? UnitGuid { get; set; }
        public ulong? ContextGuid { get; set; }
    }

    public sealed class PropertyBreakdownLineHierarchyDto
    {
        public int? IndentationLevel { get; set; }
        public bool? IsAggregateCategoryLine { get; set; }
    }

    public sealed class PropertyBreakdownPreviewDto
    {
        public ulong EntityGuid { get; set; }
        public string PropertyName { get; set; }
        public string SubPropertyName { get; set; }
        public decimal? CurrentValueExact { get; set; }
        public string LocalizedPropertyName { get; set; }
        public bool? IsEditableStockProperty { get; set; }
        public List<NativeBreakdownLineDto> Lines { get; set; } = new List<NativeBreakdownLineDto>();
        public List<PropertyBreakdownLineHierarchyDto> LineHierarchy { get; set; }
        public List<string> AvailablePropertyNames { get; set; }
        public string TopMatchedDisplayTitle { get; set; }
    }

    public sealed class DistrictTileFailureDto
    {
        public int TileIndex { get; set; }
        public int? Column { get; set; }
        public int? Row { get; set; }
        public bool? CanPlace { get; set; }
        public string FailureFlags { get; set; }
    }

    public sealed class DistrictPlacementFailuresPreviewDto
    {
        public ulong SettlementGuid { get; set; }
        public string DistrictName { get; set; }
        public List<DistrictTileFailureDto> Tiles { get; set; } = new List<DistrictTileFailureDto>();
    }

    public sealed class FortificationBreakdownPartDto
    {
        public string BaseValue { get; set; }
        public string SourceCategory { get; set; }
        public string SourceType { get; set; }
        public string SourceName { get; set; }
        public string PropertyName { get; set; }
        public string DescriptorName { get; set; }
        public string LocalizedSourceName { get; set; }
        public int? NumberOfSources { get; set; }
        public decimal? GainExact { get; set; }
    }

    public sealed class FortificationBreakdownPreviewDto
    {
        public ulong SettlementGuid { get; set; }
        public ulong DistrictGuid { get; set; }
        public decimal? SettlementFortificationExact { get; set; }
        public int? SettlementFortificationLevel { get; set; }
        public decimal? DistrictFortificationBonusExact { get; set; }
        public decimal? DistrictFortificationHealthRatioExact { get; set; }
        public List<FortificationBreakdownPartDto> Parts { get; set; } = new List<FortificationBreakdownPartDto>();
    }

    public sealed class DepositExtractionPreviewDto
    {
        public int TileIndex { get; set; }
        public int? Column { get; set; }
        public int? Row { get; set; }
        public string ResourceName { get; set; }
        public List<NativeBreakdownLineDto> Lines { get; set; } = new List<NativeBreakdownLineDto>();
    }

    public sealed class TradeNodeRoadCountEntryDto
    {
        public int EmpireIndex { get; set; }
        public int? OverallResources { get; set; }
        public int? NumberOfDifferentResources { get; set; }
        public bool? IsFrozen { get; set; }
        public bool? IsStolen { get; set; }
    }

    public sealed class TradeRoadsPreviewDto
    {
        public int TerritoryIndex { get; set; }
        public int TradeNodeIndex { get; set; }
        public int? NodeTileIndex { get; set; }
        public string TradeRoadCountFlags { get; set; }
        public List<TradeNodeRoadCountEntryDto> SellingRoads { get; set; } = new List<TradeNodeRoadCountEntryDto>();
        public List<TradeNodeRoadCountEntryDto> BuyingRoads { get; set; } = new List<TradeNodeRoadCountEntryDto>();
        public List<TradeNodeRoadCountEntryDto> InternalRoads { get; set; } = new List<TradeNodeRoadCountEntryDto>();
    }

    public sealed class MinorTendencyPreviewDto
    {
        public int MinorEmpireIndex { get; set; }
        public string AxisName { get; set; }
        public bool? IsAxisActive { get; set; }
        public int? CurrentAxisValue { get; set; }
        public int? TargetAxisValue { get; set; }
        public int? LocalEmpireAxisValue { get; set; }
        // Null is unobserved. An observed empty list means no known influencers were returned.
        public List<int> KnownInfluencingEmpires { get; set; }
    }

    public sealed class MinorTreatyEffectsPreviewDto
    {
        public int MinorEmpireIndex { get; set; }
        public string TreatyName { get; set; }
        public List<string> EffectLines { get; set; } = new List<string>();
    }

    public sealed class UnitPropertiesPreviewDto
    {
        public ulong? UnitGuid { get; set; }
        public string DefinitionName { get; set; }
        public ulong? ContextGuid { get; set; }
        public bool? IsAir { get; set; }
        public bool? IsNaval { get; set; }
        public bool? IsVehicle { get; set; }

        public decimal? HealthRatioExact { get; set; }
        public decimal? HitPointsExact { get; set; }
        public decimal? HealthRegenExact { get; set; }
        public decimal? BaseStrengthExact { get; set; }
        public decimal? CombatStrengthExact { get; set; }
        public decimal? MovementRatioExact { get; set; }
        public decimal? LandSpeedExact { get; set; }
        public decimal? NavalSpeedExact { get; set; }
        public decimal? AttackRangeExact { get; set; }
        public decimal? VeterancyExact { get; set; }
        public decimal? AntiAirCombatStrengthExact { get; set; }
        public decimal? UnitUpkeepExact { get; set; }
        /// <summary>Native <c>UnitDefinition.PopulationInstantCostDefinition.Constant</c>; null when unavailable.</summary>
        public int? PopCost { get; set; }
        public decimal? HealthRegenAfterBattleExact { get; set; }
        public decimal? LostAtSeaDamageRatioExact { get; set; }
        public decimal? TrespassingDamageRatioExact { get; set; }
        public decimal? SpyHuntDamageRatioExact { get; set; }
        public decimal? AttritionDamageRatioExact { get; set; }
        public decimal? HitPointsNetExact { get; set; }
        public decimal? RemainingHitPointsExact { get; set; }
        public decimal? MissingHitPointsExact { get; set; }
        public decimal? StealthValueExact { get; set; }
        public decimal? StealthMaxExact { get; set; }
        public decimal? StealthRegenExact { get; set; }
        public decimal? StealthDetectionExact { get; set; }
        public decimal? UnitsKilledExact { get; set; }
        public decimal? VisionRangeExact { get; set; }

        public List<NativeBreakdownLineDto> HealthRegenBreakdown { get; set; } = new List<NativeBreakdownLineDto>();
    }

    public sealed class UnitVeterancyPreviewDto
    {
        public ulong UnitGuid { get; set; }
        public decimal? CurrentVeterancyLevelExact { get; set; }
        public bool? IsMaxLevel { get; set; }
        public decimal? LowerExperienceThresholdExact { get; set; }
        public decimal? UpperExperienceThresholdExact { get; set; }
        public decimal? CurrentExperienceExact { get; set; }
        public List<string> AlreadyAppliedEffects { get; set; } = new List<string>();
        public List<string> NextEffectsToUnlock { get; set; } = new List<string>();
    }

    public sealed class StatusCategoryEffectsDto
    {
        public string CategoryName { get; set; }
        public List<string> LocalizedEffects { get; set; } = new List<string>();
        public List<string> CostModifierLines { get; set; } = new List<string>();
    }

    public sealed class StatusEffectsPreviewDto
    {
        public ulong EntityGuid { get; set; }
        public List<StatusCategoryEffectsDto> Categories { get; set; } = new List<StatusCategoryEffectsDto>();
    }

    public sealed class DistrictPropertiesPreviewDto
    {
        public ulong SettlementGuid { get; set; }
        public ulong DistrictGuid { get; set; }
        public string DistrictDefinitionName { get; set; }
        public string DistrictStatus { get; set; }
        public string InactiveFlags { get; set; }
        public int? TileIndex { get; set; }
        public int? Column { get; set; }
        public int? Row { get; set; }

        public decimal? FoodNetExact { get; set; }
        public decimal? IndustryNetExact { get; set; }
        public decimal? MoneyNetExact { get; set; }
        public decimal? ScienceNetExact { get; set; }
        public decimal? InfluenceNetExact { get; set; }
        public decimal? FaithNetExact { get; set; }
        public decimal? PublicOrderNetExact { get; set; }
        public decimal? PollutionNetExact { get; set; }
        public decimal? PollutionHealingNetExact { get; set; }
        public decimal? FortificationBonusExact { get; set; }
        public decimal? FortificationHealthRatioExact { get; set; }
        public decimal? StealthDetectionExact { get; set; }
    }

    public sealed partial class NativeEmpireQueryResponse
    {
        public PropertyBreakdownPreviewDto PropertyBreakdown { get; set; }
        public DistrictPlacementFailuresPreviewDto DistrictFailures { get; set; }
        public FortificationBreakdownPreviewDto FortificationBreakdown { get; set; }
        public DepositExtractionPreviewDto DepositExtraction { get; set; }
        public TradeRoadsPreviewDto TradeRoads { get; set; }
        public MinorTendencyPreviewDto MinorTendency { get; set; }
        public MinorTreatyEffectsPreviewDto MinorTreatyEffects { get; set; }
        public UnitPropertiesPreviewDto UnitProperties { get; set; }
        public UnitVeterancyPreviewDto UnitVeterancy { get; set; }
        public StatusEffectsPreviewDto StatusEffects { get; set; }
        public DistrictPropertiesPreviewDto DistrictProperties { get; set; }
    }
}
