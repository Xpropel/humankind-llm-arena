using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    public sealed partial class NativeEmpireQueryRequest
    {
        [NativeSentinel("Unset empire preview viewer empire index sentinel (-1 = unknown/unbound).")]
        public int Viewer { get; set; } = -1;
        public string GameId { get; set; } = string.Empty;
        public string LoadId { get; set; } = string.Empty;
        [NativeSentinel("Unset empire preview turn sentinel (-1 = unknown/unbound).")]
        public int Turn { get; set; } = -1;
        public string Kind { get; set; } = string.Empty;

        public ulong? SettlementGuid { get; set; }
        public string OriginWorkplace { get; set; }
        public string DestinationWorkplace { get; set; }
        public int? MovedPopulationsCount { get; set; }
        public string DefinitionName { get; set; }
        public ulong? NarrativeEventGuid { get; set; }
        public int? ChoiceIndex { get; set; }
        public string OsmosisEventId { get; set; }
        public int? ReligionIndex { get; set; }
        public int? TerritoryIndex { get; set; }
        public int? PartnerEmpireIndex { get; set; }
        public int? MinorEmpireIndex { get; set; }
    }

    public sealed class SettlementOutputsPreviewDto
    {
        public ulong SettlementGuid { get; set; }
        public string OriginWorkplace { get; set; }
        public string DestinationWorkplace { get; set; }
        public int MovedPopulationsCount { get; set; }
        public decimal? GrowthNetExact { get; set; }
        public decimal? ProductionNetExact { get; set; }
        public decimal? MoneyNetExact { get; set; }
        public decimal? ScienceNetExact { get; set; }
        public decimal? GrowthGainInPercentExact { get; set; }
        public decimal? PublicOrderTargetInPercentExact { get; set; }
        public decimal? PublicOrderGainInPercentExact { get; set; }
        public int? PopFood { get; set; }
        public int? PopIndustry { get; set; }
        public int? PopMoney { get; set; }
        public int? PopScience { get; set; }
    }

    public sealed class CityMergeOptionPreviewDto
    {
        public ulong IntoCityGuid { get; set; }
        public ulong ToMergeCityGuid { get; set; }
        public bool? CanBeMerge { get; set; }
        public string FailureFlags { get; set; }
        public decimal? CostExact { get; set; }
    }

    public sealed class CityLiberateOptionPreviewDto
    {
        public ulong CityGuid { get; set; }
        public bool? CanLiberate { get; set; }
        public bool? CanDetachAllTerritories { get; set; }
    }

    public sealed class CityMergeAndLiberatePreviewDto
    {
        public List<CityMergeOptionPreviewDto> MergeOptions { get; set; } = new List<CityMergeOptionPreviewDto>();
        public List<CityLiberateOptionPreviewDto> LiberateOptions { get; set; } = new List<CityLiberateOptionPreviewDto>();
    }

    public sealed class ConstructibleResourcePrereqDto
    {
        public string Resource { get; set; }
        public string ResourceDefinitionName { get; set; }
        public decimal? MinimalLevelAccessExact { get; set; }
        public decimal? OptimalLevelAccessExact { get; set; }
    }

    public sealed class ConstructibleDistrictPrereqDto
    {
        public string Text { get; set; }
        public bool? IsValid { get; set; }
        public int? CurrentDistrictCount { get; set; }
        public int? DesiredDistrictCount { get; set; }
        public string DistrictDescriptorName { get; set; }
    }

    public sealed class ConstructiblePrereqsPreviewDto
    {
        public ulong SettlementGuid { get; set; }
        public string DefinitionName { get; set; }
        public decimal? MissingResourceMalusRatioExact { get; set; }
        public List<ConstructibleResourcePrereqDto> Resources { get; set; } = new List<ConstructibleResourcePrereqDto>();
        public bool? AnyMissingDistricts { get; set; }
        public List<ConstructibleDistrictPrereqDto> DistrictPrereqs { get; set; } = new List<ConstructibleDistrictPrereqDto>();
    }

    public sealed class NationalProjectCostPreviewDto
    {
        public string DefinitionName { get; set; }
        public ulong? SettlementGuid { get; set; }
        public decimal? StartingProductionExact { get; set; }
        public decimal? LeftProductionCostExact { get; set; }
    }

    public sealed class NarrativeLocalizedParamDto
    {
        public string StringValue { get; set; }
        public float? FloatValue { get; set; }
        public string Prefix { get; set; }
        public string Suffix { get; set; }
    }

    public sealed class NarrativeChoiceEffectDetailDto
    {
        public string EffectType { get; set; }
        public string StatusName { get; set; }
        public int? StatusDuration { get; set; }
        // The engine uses a special value for a permanent status. Older
        // recordings did not distinguish it from a finite number of turns.
        public bool? StatusDurationIsPermanent { get; set; }
        public string EntityType { get; set; }
        public string EntityName { get; set; }
        public string Action { get; set; }
        public string ExoticDiplomaticAbility { get; set; }
        public string AxisName { get; set; }
        public int? AxisDelta { get; set; }
        public string CivicName { get; set; }
        public string CivicChoiceName { get; set; }
        public string Localization { get; set; }
    }

    public sealed class NarrativeIdeologyShiftDto
    {
        public string AxisName { get; set; }
        public string CurrentOrientation { get; set; }
        public int? CurrentSection { get; set; }
        public int? CurrentValue { get; set; }
        public string PreviewOrientation { get; set; }
        public int? PreviewSection { get; set; }
        public int? PreviewValue { get; set; }
    }

    public sealed class NarrativeChoiceDetailDto
    {
        public int ChoiceIndex { get; set; }
        public string FailureFlags { get; set; }
        public string Failure { get; set; }
        public List<NarrativeChoiceEffectDetailDto> Effects { get; set; } = new List<NarrativeChoiceEffectDetailDto>();
        public List<NarrativeIdeologyShiftDto> IdeologyShifts { get; set; } = new List<NarrativeIdeologyShiftDto>();
        public List<string> LostEffectLines { get; set; } = new List<string>();
        public List<string> NewEffectLines { get; set; } = new List<string>();
        public List<string> LostCostModifierLines { get; set; } = new List<string>();
        public List<string> NewCostModifierLines { get; set; } = new List<string>();
    }

    public sealed class NarrativeEventDetailsPreviewDto
    {
        public ulong NarrativeEventGuid { get; set; }
        public List<NarrativeLocalizedParamDto> LocalizedParams { get; set; } = new List<NarrativeLocalizedParamDto>();
        public List<NarrativeChoiceDetailDto> Choices { get; set; } = new List<NarrativeChoiceDetailDto>();
    }

    public sealed class CulturalOsmosisPreviewDto
    {
        public string OsmosisEventId { get; set; }
        public string EventType { get; set; }
        public string ItemName { get; set; }
        public string ChoiceName { get; set; }
        public string TechnologyName { get; set; }
        public string TechnologyState { get; set; }
        public decimal? ResearchCostExact { get; set; }
        public decimal? ResearchInvestedPercentExact { get; set; }
        public int? RemainingTurns { get; set; }
        public int? TechnologyEraIndex { get; set; }
        public List<string> TechUnlocks { get; set; } = new List<string>();
        public List<string> TechPrerequisites { get; set; } = new List<string>();
        public string CivicName { get; set; }
        public int? CurrentChoiceIndex { get; set; }
        public int? ForcedChoiceIndex { get; set; }
        public List<string> ChoiceEffectLines { get; set; } = new List<string>();
        public List<string> ChoiceCostModifierLines { get; set; } = new List<string>();
        public List<string> DiscardEffectLines { get; set; } = new List<string>();
        public List<string> DiscardCostModifierLines { get; set; } = new List<string>();
    }

    public sealed class TerraformationValidTileDto
    {
        public int TileIndex { get; set; }
        public int Column { get; set; }
        public int Row { get; set; }
    }

    public sealed class TerraformationPreviewDto
    {
        public ulong SettlementGuid { get; set; }
        public string TerraformationName { get; set; }
        public List<TerraformationValidTileDto> ValidTiles { get; set; } = new List<TerraformationValidTileDto>();
    }

    public sealed class NativeBreakdownLineDto
    {
        public string Line { get; set; }
        public decimal? GainExact { get; set; }
        public string BaseValue { get; set; }
    }

    public sealed class ReligionEmpireFollowerDto
    {
        public int EmpireIndex { get; set; }
        public bool? IsStateReligion { get; set; }
        public int? HolySitesCount { get; set; }
        public int? FollowersCount { get; set; }
    }

    public sealed class FaithAndReligionPreviewDto
    {
        public int ReligionIndex { get; set; }
        public int? TerritoryIndex { get; set; }
        public ulong? SettlementGuid { get; set; }
        public List<NativeBreakdownLineDto> FaithLines { get; set; } = new List<NativeBreakdownLineDto>();
        public List<ReligionEmpireFollowerDto> KnownEmpireFollowers { get; set; } = new List<ReligionEmpireFollowerDto>();
    }

    public sealed class EmpirePatronageStockDto
    {
        public int EmpireIndex { get; set; }
        public decimal? PatronageStockExact { get; set; }
    }

    public sealed class SphereAndMinorPreviewDto
    {
        public int? PartnerEmpireIndex { get; set; }
        public int? OtherTerritoriesInMySphere { get; set; }
        public int? MyTerritoriesInOtherSphere { get; set; }
        public int? MinorEmpireIndex { get; set; }
        public List<NativeBreakdownLineDto> PatronageNetLines { get; set; } = new List<NativeBreakdownLineDto>();
        public List<EmpirePatronageStockDto> KnownEmpirePatronageStocks { get; set; } = new List<EmpirePatronageStockDto>();
    }

    public sealed partial class NativeEmpireQueryResponse
    {
        public NativeEmpireQueryRequest Selection { get; set; }
        public int? SandboxFrame { get; set; }
        public bool Succeeded { get; set; }
        public string RequestStatus { get; set; }
        public string Error { get; set; }

        public SettlementOutputsPreviewDto SettlementOutputs { get; set; }
        public CityMergeAndLiberatePreviewDto CityMergeAndLiberate { get; set; }
        public ConstructiblePrereqsPreviewDto ConstructiblePrereqs { get; set; }
        public NationalProjectCostPreviewDto NationalProjectCost { get; set; }
        public NarrativeEventDetailsPreviewDto NarrativeEvent { get; set; }
        public CulturalOsmosisPreviewDto CulturalOsmosis { get; set; }
        public TerraformationPreviewDto Terraformation { get; set; }
        public FaithAndReligionPreviewDto FaithAndReligion { get; set; }
        public SphereAndMinorPreviewDto SphereAndMinor { get; set; }
    }
}
