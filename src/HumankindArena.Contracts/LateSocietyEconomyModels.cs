using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    public sealed class LateSocietyEconomyTelemetryDto
    {
        public int? ViewerEmpireIndex { get; set; }
        public int? Turn { get; set; }
        public int? SandboxFrame { get; set; }

        public ClimateAndTimelineDto ClimateAndTimeline { get; set; }
        public List<CulturalProximityDto> CulturalProximity { get; set; } = new List<CulturalProximityDto>();
        public List<SettlementCultureTradeDto> OwnSettlementCultureAndTrade { get; set; } = new List<SettlementCultureTradeDto>();
        public OsmosisCooldownsDto OsmosisCooldowns { get; set; }
        public EmpireRevolutionDetailDto RevolutionDetails { get; set; }
        public ReligionBarriersAndTerritoriesDto ReligionBarriersAndTerritories { get; set; }
        public List<NationalProjectBonusDto> NationalProjectLiveBonuses { get; set; } = new List<NationalProjectBonusDto>();
        public List<TransitLineDto> ExploredTransitLinks { get; set; } = new List<TransitLineDto>();
    }

    public sealed class ClimateAndTimelineDto
    {
        public string TimelineDefinitionName { get; set; }
        public int? StartingEraIndex { get; set; }
        public int? EndingEraIndex { get; set; }
        public int? GlobalEraIndex { get; set; }
        public bool? IsPollutionDisabled { get; set; }
        public bool? HasWorldPollutionStarted { get; set; }
        public int? AtmospherePollutionLevel { get; set; }
        public string AtmospherePollutionLevelName { get; set; }
        public string AtmospherePollutionStatusName { get; set; }
        public string AtmosphericPollutionStatusCategoryName { get; set; }
        public decimal? AtmosphereWorldSizeFactorExact { get; set; }
        public decimal? WorldAtmospherePollutionStockExact { get; set; }
        public decimal? WorldAtmospherePollutionNetExact { get; set; }
        public int? HighestAtmospherePollutionLevelApplied { get; set; }
        public decimal? NextAtmospherePollutionThresholdExact { get; set; }
        public decimal? TurnsToNextAtmosphereThresholdExact { get; set; }
        public decimal? EndGamePollutionThresholdExact { get; set; }
        public List<AtmospherePollutionTierDto> AtmospherePollutionTiers { get; set; } = new List<AtmospherePollutionTierDto>();
        // Legacy property name. Current data contains only own per-source counters sampled at Turn.
        // A measured zero does not assert that an event was fired.
        public List<EmpirePonctualPollutionDto> MetEmpirePonctualPollutions { get; set; } = new List<EmpirePonctualPollutionDto>();
    }

    public sealed class AtmospherePollutionTierDto
    {
        public int Level { get; set; }
        public string LevelName { get; set; }
        public string StatusName { get; set; }
        public decimal? ThresholdExact { get; set; }
        public decimal? TopPolluterFameBonusExact { get; set; }
    }

    public sealed class EmpirePonctualPollutionDto
    {
        public int? EmpireIndex { get; set; }
        public int? Turn { get; set; }
        public decimal? PollutionAmountExact { get; set; }
        public string SourceName { get; set; }
    }

    public sealed class CulturalProximityDto
    {
        public int? OtherEmpireIndex { get; set; }
        public string ProximityDefinitionName { get; set; }
        public decimal? ProximityValueExact { get; set; }
    }

    public sealed class SettlementCultureTradeDto
    {
        public ulong? SettlementGuid { get; set; }
        public decimal? CulturalOsmosisScoreExact { get; set; }
        public decimal? OsmosisPerTurnMultiplierExact { get; set; }
        public decimal? OwnerCulturalInfluenceRatioExact { get; set; }
        public decimal? ForeignCulturalInfluenceRatioExact { get; set; }
        public decimal? CultureConversionModifierExact { get; set; }
        public decimal? ReligionConversionModifierExact { get; set; }
        public decimal? MoneyGainPerTradeRoadExact { get; set; }
        public decimal? LandTradeRoadsCountExact { get; set; }
        public int? LandTradeRoadsCount { get; set; }
        public decimal? NavalTradeRoadsCountExact { get; set; }
        public int? NavalTradeRoadsCount { get; set; }
        public decimal? PollutionFromForestCutExact { get; set; }
        public decimal? PollutionPerForestCutExact { get; set; }
        public decimal? EmpireWideConstructionProductionBoostExact { get; set; }
    }

    public sealed class OsmosisCooldownEntryDto
    {
        public string ItemName { get; set; }
        public int? RemainingTurns { get; set; }
    }

    public sealed class OsmosisCooldownsDto
    {
        public List<OsmosisCooldownEntryDto> TechnologyCooldowns { get; set; } = new List<OsmosisCooldownEntryDto>();
        public List<OsmosisCooldownEntryDto> CivicCooldowns { get; set; } = new List<OsmosisCooldownEntryDto>();
    }

    public sealed class EmpireRevolutionDetailDto
    {
        public string EmpireRevolutionDefinitionName { get; set; }
        public bool? IsInRevolution { get; set; }
        public decimal? RevolutionPointStockExact { get; set; }
        public decimal? RevolutionPointNetExact { get; set; }
        public decimal? RevolutionTimer { get; set; }
        public int? ReformationRemainingTurns { get; set; }
        public decimal? ReformationFollowerPercentExact { get; set; }
    }

    public sealed class ReligionBarriersAndTerritoriesDto
    {
        public List<int> KnownBlockingEmpireIndices { get; set; } = new List<int>();
        public List<TerritoryFaithDetailDto> TerritoryFaithDetails { get; set; } = new List<TerritoryFaithDetailDto>();
    }

    public sealed class TerritoryFaithDetailDto
    {
        public int? TerritoryIndex { get; set; }
        public decimal? FaithDefenceExact { get; set; }
        public decimal? CultureConversionExtraTurnsExact { get; set; }
        public int? CultureConversionExtraTurns { get; set; }
        public decimal? ReligionConversionExtraTurnsExact { get; set; }
        public int? ReligionConversionExtraTurns { get; set; }
        public int? LastPollutionLevelApplied { get; set; }
        public decimal? CultureProducedByPollutionExact { get; set; }
        public decimal? FaithProducedByPollutionExact { get; set; }
        // Own-territory live pollution readings from PollutionManager.GetSettlementPollutionInformation.
        // Strictly null on foreign territories (preserves R19 F-02 0-leak invariant).
        public decimal? LivePollutionNetExact { get; set; }
        public int? LivePollutionLevel { get; set; }
        public string LivePollutionStatus { get; set; }
        public decimal? NextTerritoryPollutionThresholdExact { get; set; }
    }

    public sealed class NationalProjectBonusDto
    {
        public ulong? ProjectGuid { get; set; }
        public string DefinitionName { get; set; }
        public string NationalProjectFamily { get; set; }
        public decimal? SuccessfulIterationsExact { get; set; }
        public int? SuccessfulIterations { get; set; }
        public decimal? BonusMoneyNetExact { get; set; }
        public decimal? BonusScienceNetExact { get; set; }
    }

    public sealed class TransitLineDto
    {
        public string TransitKind { get; set; }
        public int? LeftTerritoryIndex { get; set; }
        public int? RightTerritoryIndex { get; set; }
        public int? LeftEndpointTileIndex { get; set; }
        public int? RightEndpointTileIndex { get; set; }
        public int? TurnNumberAtFirstActivation { get; set; }
        /// <summary>Archive only. The engine counter aggregates all trading parties on this segment.</summary>
        public int? NumberOfTradeRoad { get; set; }
        public string TransitConnexionFlags { get; set; }
        public string PathResultStatus { get; set; }
        public int? PathStepCount { get; set; }
    }

    public sealed class NativeExtraQueryRequest
    {
        public int? Viewer { get; set; }
        public string GameId { get; set; }
        public string LoadId { get; set; }
        public int? Turn { get; set; }
        public string Kind { get; set; }

        public string AgreementCategory { get; set; }
        public int? AgreementLevel { get; set; }
        public string DiplomaticAbilityName { get; set; }

        public ulong? SettlementGuid { get; set; }
        public string ConstructibleName { get; set; }

        public int? TileIndex { get; set; }
        public ulong? BattleGuid { get; set; }

        // MR03 extensions for the 7 safe unconstructed Request* types.
        public string FactionDefinitionName { get; set; }
        public string StatusDefinitionName { get; set; }
        public int? StatusDuration { get; set; }
        public string DescriptorName { get; set; }
        public string SourceKind { get; set; }
        public string SourceKey { get; set; }
        public int? ChoiceIndex { get; set; }
        public int? AbilityType { get; set; }
        public int? WithEmpireIndex { get; set; }
        public ulong? TargetGuid { get; set; }
        public ulong? NarrativeEventGuid { get; set; }
    }

    public sealed class DiplomaticAbilityEffectPreviewDto
    {
        public string AgreementCategory { get; set; }
        public int? AgreementLevel { get; set; }
        public string AgreementLevelName { get; set; }
        public List<string> EffectLines { get; set; } = new List<string>();
        public List<string> SimpleEffectLines { get; set; } = new List<string>();
        public List<string> BreakdownLines { get; set; } = new List<string>();
    }

    public sealed class ConstructibleUnlockPreviewDto
    {
        public ulong? SettlementGuid { get; set; }
        public string ConstructibleName { get; set; }
        public string FailureFlags { get; set; }
        public EngineFlags FailureFlagsRaw { get; set; }
        public bool? IsUnlocked { get; set; }
    }

    public sealed class WorldPositionEvaluationPreviewDto
    {
        public int? TileIndex { get; set; }
        public int? Column { get; set; }
        public int? Row { get; set; }
        public int? OwnerEmpireIndex { get; set; }
        public decimal? MovementCostExact { get; set; }
        public bool? CanGoThrough { get; set; }
        public bool? IsStoppable { get; set; }
        public bool? MovingOnRoad { get; set; }
        public bool? MovingOnRail { get; set; }
        public bool? MovingOnRiver { get; set; }
        public decimal? FollowRiverCostExact { get; set; }
        public decimal? ZoneOfControlCostExact { get; set; }
        public bool? HasHealthRatio { get; set; }
        public decimal? EntityHealthRatioExact { get; set; }
        public decimal? EntityHealthRegenExact { get; set; }
        public bool? IsFortified { get; set; }
        public decimal? FortificationExact { get; set; }
        public decimal? FortificationHealthRatioExact { get; set; }
        public decimal? FortificationHealthRegenExact { get; set; }
        public string NaturalWonderDefinitionName { get; set; }
        public string DistrictConstructibleDefinitionName { get; set; }
        public string SettlementStatus { get; set; }
        public string DistrictStatus { get; set; }
        public string DistrictInactiveFlags { get; set; }
        public int? CurrentNumberOfTurnBeforeRuin { get; set; }
        public int? MaximumNumberOfTurnBeforeRuin { get; set; }
        public string ResourceGain { get; set; }
        public bool? IsOutputValid { get; set; }
        public List<string> EffectLines { get; set; } = new List<string>();
        public List<NativeBreakdownLineDto> BreakdownLines { get; set; } = new List<NativeBreakdownLineDto>();
    }

    public sealed class BattleWorldPositionEvaluationPreviewDto
    {
        public ulong? BattleGuid { get; set; }
        public int? TileIndex { get; set; }
        public int? Column { get; set; }
        public int? Row { get; set; }
        public string TerrainTypeDefinitionName { get; set; }
        public bool? IsRiver { get; set; }
        public bool? HasHealthRatio { get; set; }
        public decimal? EntityHealthRatioExact { get; set; }
        public decimal? EntityHealthRegenExact { get; set; }
        public bool? IsFortified { get; set; }
        public decimal? FortificationHealthRatioExact { get; set; }
        public decimal? FortificationHealthRegenExact { get; set; }
        public string DistrictStatus { get; set; }
        public List<string> EffectLines { get; set; } = new List<string>();
        public List<NativeBreakdownLineDto> BreakdownLines { get; set; } = new List<NativeBreakdownLineDto>();
    }

    public sealed class NativeExtraQueryResponse
    {
        public NativeExtraQueryRequest Selection { get; set; }
        public int? SandboxFrame { get; set; }
        public bool? Succeeded { get; set; }
        public string RequestStatus { get; set; }
        public string Error { get; set; }

        public DiplomaticAbilityEffectPreviewDto DiplomaticAbility { get; set; }
        public ConstructibleUnlockPreviewDto ConstructibleUnlock { get; set; }
        public WorldPositionEvaluationPreviewDto WorldPosition { get; set; }
        public BattleWorldPositionEvaluationPreviewDto BattlePosition { get; set; }

        // MR03 extensions for the 7 safe unconstructed Request* types.
        public ConstructibleEffectsPreviewDto ConstructibleEffects { get; set; }
        public StatusInfosEffectsPreviewDto StatusPreview { get; set; }
        public UnlockEmpireBonusPreviewDto UnlockEmpireBonus { get; set; }
        public SimulationEventEffectsPreviewDto SimEventEffects { get; set; }
        public AllTechnologiesSnapshotDto AllTechnologies { get; set; }
        public DiplomaticAbilityGateDto DiplomaticAbilityGate { get; set; }
        public NarrativeEventLocalizedParamsDto NarrativeEventParams { get; set; }
    }
}
