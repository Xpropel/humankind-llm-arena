using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    /// <summary>
    /// Engine-forwarded public match rulebook snapshot extracted from live HUMANKIND Sandbox controllers,
    /// Databases, RPN definitions, and DescriptorEvaluations. 100% global/public — zero viewer-private state.
    /// Nullable scalars remain null when unobserved or unavailable (never masked by 0, false, or -1).
    /// </summary>
    public sealed class MatchRulesSnapshotDto
    {
        public string GameId { get; set; }
        public string LoadId { get; set; }
        public int? DatabaseRevision { get; set; }
        public string Language { get; set; }
        public int? ExtractedTurn { get; set; }
        public int? SandboxFrame { get; set; }
        public bool? DiplomacyExpansionActive { get; set; }

        public Dictionary<string, string> VisibleSessionOptions { get; set; } = new Dictionary<string, string>();
        public GameSpeedRulesDto GameSpeed { get; set; }
        public TimelineAndErasRulesDto TimelineAndEras { get; set; }
        public EndGameRulesDto EndGame { get; set; }
        public PollutionAndClimateRulesDto PollutionAndClimate { get; set; }
        public StabilityAndRevolutionRulesDto StabilityAndRevolution { get; set; }
        public CombatSiegeAndNukesRulesDto CombatSiegeAndNukes { get; set; }
        public DiplomacyAndWarScoreRulesDto DiplomacyAndWarScore { get; set; }
        public CultureAndReligionRulesDto CultureAndReligion { get; set; }
        public TradeAndMinorsRulesDto TradeAndMinors { get; set; }

        public Dictionary<string, LiveRpnFormulaDto> Formulas { get; set; } = new Dictionary<string, LiveRpnFormulaDto>();
        public Dictionary<string, LiveRuleDescriptorDto> RuleDescriptors { get; set; } = new Dictionary<string, LiveRuleDescriptorDto>();
        public List<string> Warnings { get; set; } = new List<string>();
    }

    /// <summary>
    /// Viewer-owned live evaluated Tier-4 MajorEmpire multipliers and current global minor-era rule.
    /// Scoped strictly to one viewer empire index; never exposes another empire's multipliers.
    /// </summary>
    public sealed class EmpireLiveRulesDto
    {
        public string GameId { get; set; }
        public string LoadId { get; set; }
        public int? Turn { get; set; }
        public int EmpireIndex { get; set; }
        public int? SandboxFrame { get; set; }
        public int? GlobalEraIndex { get; set; }
        public MinorEraRuleDto ActiveMinorEraRule { get; set; }
        public Dictionary<string, decimal?> EvaluatedMultipliers { get; set; } = new Dictionary<string, decimal?>();
        public EmpireExtendedLiveRulesDto ExtendedRules { get; set; }
    }

    /// <summary>
    /// Viewer-owned extended live rule fields split cleanly across Empire base internal fields,
    /// non-Property cooldown integers, boolean flags, and enum flag strings.
    /// Nullable values remain null when unavailable or unobserved (zero fabricated defaults).
    /// </summary>
    public sealed class EmpireExtendedLiveRulesDto
    {
        public Dictionary<string, decimal?> EmpireBaseProperties { get; set; } = new Dictionary<string, decimal?>();
        public Dictionary<string, int?> LiveCooldowns { get; set; } = new Dictionary<string, int?>();
        public Dictionary<string, string> LiveFlags { get; set; } = new Dictionary<string, string>();
        public bool? BattleAutoDeployment { get; set; }
    }

    public sealed class GameSpeedRulesDto
    {
        public string DefinitionName { get; set; }
        public string LocalizedName { get; set; }
        public decimal? DefaultGameSpeedMultiplier { get; set; }
        public decimal? ProductionCostMultiplier { get; set; }
        public decimal? MoneyInstantCostMultiplier { get; set; }
        public decimal? InfluenceInstantCostMultiplier { get; set; }
        public decimal? PopulationInstantCostMultiplier { get; set; }
        public decimal? TechnologyCostMultiplier { get; set; }
        public int? EscaladingThreshold { get; set; }
        public int? TreatyThreshold { get; set; }
        public int? BadgeTimeoutDuration { get; set; }
        public decimal? EraStarCatchupMultiplier { get; set; }
        public decimal? EraStarRewardProgressMultiplier { get; set; }
        public decimal? NarrativeEventDurationMultiplier { get; set; }
        public decimal? StatusDurationMultiplier { get; set; }
        public decimal? ArmyActionCutForestDurationFactor { get; set; }
        public int? EliminationCountdownDuration { get; set; }
        public decimal? GrowthGainMultiplier { get; set; }
        public decimal? MinorLifeTimeMultiplierForPattern { get; set; }
        public decimal? MinorArmySpawnMultiplierForPattern { get; set; }
        public float? EndGameTurnLimitMultiplier { get; set; }
        public float? CalendarSpeedFactor { get; set; }
        public string RevolutionReferenceName { get; set; }
        public string PollutionDefinitionName { get; set; }
    }

    public sealed class TimelineAndErasRulesDto
    {
        public string TimelineDefinitionName { get; set; }
        public int? StartingEraIndex { get; set; }
        public int? EndingEraIndex { get; set; }
        public int? GlobalEraIndex { get; set; }
        public List<EraRuleDto> Eras { get; set; } = new List<EraRuleDto>();
        public List<EraStarRuleDto> EraStars { get; set; } = new List<EraStarRuleDto>();
        public List<EraStarCatchupRuleDto> EraStarCatchups { get; set; } = new List<EraStarCatchupRuleDto>();
        public List<GameDifficultyRuleDto> GameDifficulties { get; set; } = new List<GameDifficultyRuleDto>();
    }

    public sealed class EraRuleDto
    {
        public string DefinitionName { get; set; }
        public string LocalizedName { get; set; }
        public int? EraIndex { get; set; }
        public int? TheoreticalTurnCount { get; set; }
        public decimal? EraStarsRequiredExact { get; set; }
        public int? BaseGlobalEraThreshold { get; set; }
        public string CuriositySpawnRpnName { get; set; }
        public Dictionary<string, string> TechnologyCostRpnPerTier { get; set; } = new Dictionary<string, string>();
        public List<string> DescriptorNames { get; set; } = new List<string>();
        public List<string> DescriptorLines { get; set; } = new List<string>();
        public List<string> UpgradeTraitNames { get; set; } = new List<string>();
    }

    public sealed class EraStarRuleDto
    {
        public string DefinitionName { get; set; }
        public string LocalizedName { get; set; }
        public string GameplayOrientation { get; set; }
        public float? GameplayOrientationFactor { get; set; }
        public bool? EnableGameplayOrientationBonus { get; set; }
        public decimal? MaxFameRewardExact { get; set; }
        public string BaseRpnName { get; set; }
        public int? LevelsCount { get; set; }
        public List<EraStarLevelRuleDto> Levels { get; set; } = new List<EraStarLevelRuleDto>();
    }

    public sealed class EraStarLevelRuleDto
    {
        public int LevelIndex { get; set; }
        public bool? UseCustomDelta { get; set; }
        public decimal? CustomDeltaExact { get; set; }
        public string DeltaRpnName { get; set; }
    }

    public sealed class EraStarCatchupRuleDto
    {
        public string DefinitionName { get; set; }
        public decimal? HumanParamExact { get; set; }
        public string ThresholdRpnName { get; set; }
        public Dictionary<string, decimal?> AiDifficultyParams { get; set; } = new Dictionary<string, decimal?>();
    }

    public sealed class GameDifficultyRuleDto
    {
        public string DefinitionName { get; set; }
        public string GameDifficulty { get; set; }
        public string GameDifficultyType { get; set; }
        public List<string> HumanDescriptorNames { get; set; } = new List<string>();
        public List<string> AiDescriptorNames { get; set; } = new List<string>();
        public List<string> MinorDescriptorNames { get; set; } = new List<string>();
    }

    public sealed class EndGameRulesDto
    {
        public string DefinitionName { get; set; }
        public bool? IsEndless { get; set; }
        public int? TurnLimit { get; set; }
        public bool? BlockContinueGame { get; set; }
        public List<EndGameConditionRuleDto> Conditions { get; set; } = new List<EndGameConditionRuleDto>();
    }

    public sealed class EndGameConditionRuleDto
    {
        public string DefinitionName { get; set; }
        public string TypeName { get; set; }
        public bool? IsEnabled { get; set; }
        public int? TurnLimit { get; set; }
        public int? EraLimit { get; set; }
        public string EraLimitTrigger { get; set; }
        public int? EraStarLevelThresholdByCategory { get; set; }
        public int? OptionalTurnBeforeTrigger { get; set; }
        public decimal? ValueThresholdExact { get; set; }
        public string ThresholdType { get; set; }
        public decimal? FirstNotificationPollutionDeltaExact { get; set; }
        public List<string> EndGameTechNames { get; set; } = new List<string>();
    }

    public sealed class PollutionAndClimateRulesDto
    {
        public string PollutionDefinitionName { get; set; }
        public bool? IsPollutionDisabled { get; set; }
        public decimal? BaseEndGamePollutionThresholdExact { get; set; }
        public decimal? EffectiveEndGamePollutionThresholdExact { get; set; }
        public decimal? WorldSizeFactorExact { get; set; }
        public int? MajorEmpireCount { get; set; }
        public List<PollutionTierRuleDto> TerritoryTiers { get; set; } = new List<PollutionTierRuleDto>();
        public List<PollutionTierRuleDto> AtmosphereTiers { get; set; } = new List<PollutionTierRuleDto>();
    }

    public sealed class PollutionTierRuleDto
    {
        public int LevelIndex { get; set; }
        public decimal? BaseThresholdExact { get; set; }
        public decimal? EffectiveThresholdExact { get; set; }
        public string StatusName { get; set; }
        public string LocalizedStatusName { get; set; }
        public decimal? FameBonusForTopPolluterExact { get; set; }
        public List<string> DescriptorLines { get; set; } = new List<string>();
    }

    public sealed class StabilityAndRevolutionRulesDto
    {
        public decimal? GrowthStockLimitExact { get; set; }
        public int? ArmySettleCampInstantUnitCost { get; set; }
        public List<StabilityBracketRuleDto> SettlementPublicOrderBrackets { get; set; } = new List<StabilityBracketRuleDto>();
        public List<StabilityBracketRuleDto> EmpireStabilityBrackets { get; set; } = new List<StabilityBracketRuleDto>();
        public List<RevolutionRuleDto> Revolutions { get; set; } = new List<RevolutionRuleDto>();
        public List<CrisisSpawnerRuleDto> CrisisSpawners { get; set; } = new List<CrisisSpawnerRuleDto>();
        public Dictionary<string, List<string>> BaseDescriptors { get; set; } = new Dictionary<string, List<string>>();
    }

    public sealed class StabilityBracketRuleDto
    {
        public string DefinitionName { get; set; }
        public int? RangeMin { get; set; }
        public int? RangeMax { get; set; }
        public string RangeMinType { get; set; }
        public string RangeMaxType { get; set; }
        public bool? GenerateSettlementCrisis { get; set; }
        public List<string> DescriptorNames { get; set; } = new List<string>();
        public List<string> DescriptorLines { get; set; } = new List<string>();
    }

    public sealed class RevolutionRuleDto
    {
        public string DefinitionName { get; set; }
        public bool? IsActiveForGameSpeed { get; set; }
        public int? RevolutionPointThreshold { get; set; }
        public int? RevolutionDuration { get; set; }
        public int? RevolutionCivicPointPenalty { get; set; }
        public int? NumberOfTurnBeforeWarningRevolution { get; set; }
        public int? PostRevolutionDuration { get; set; }
        public string RevolutionEffectDescriptorName { get; set; }
        public List<string> RevolutionEffectLines { get; set; } = new List<string>();
        public string PostRevolutionDescriptorName { get; set; }
        public List<string> PostRevolutionLines { get; set; } = new List<string>();
        public List<RevolutionStepRuleDto> Steps { get; set; } = new List<RevolutionStepRuleDto>();
    }

    public sealed class RevolutionStepRuleDto
    {
        public int StabilityMinimum { get; set; }
        public int RevolutionPointDelta { get; set; }
    }

    public sealed class CrisisSpawnerRuleDto
    {
        public string DefinitionName { get; set; }
        public int? CrisisPublicOrderThreshold { get; set; }
        public int? MinTimeBetweenCrisisArmySpawn { get; set; }
        public int? MaxTimeBetweenCrisisArmySpawn { get; set; }
        public int? MaximalCrisisTurnProgression { get; set; }
    }

    public sealed class CombatSiegeAndNukesRulesDto
    {
        public int? CaptureSiegeWorksLimit { get; set; }
        public int? NuclearStrikeTurnDelay { get; set; }
        public int? SentryWakeUpDistance { get; set; }
        public decimal? DamagedHealthRatioExact { get; set; }
        public decimal? HeavilyDamagedHealthRatioExact { get; set; }
        public int? NavalHighLowRangeThreshold { get; set; }
        public float? MidBattleRetreatCombatStrengthMaximumShare { get; set; }
        public int? ThirdPartyReinforcementJoinMaxTime { get; set; }
        public int? ThirdPartyReinforcementMaxDistanceToBattle { get; set; }
        public List<BattleConfigTableRuleDto> BattleConfigTables { get; set; } = new List<BattleConfigTableRuleDto>();
        public List<CombatDamageIntervalRuleDto> CombatDamageIntervals { get; set; } = new List<CombatDamageIntervalRuleDto>();
        public List<VeterancyLevelRuleDto> VeterancyLevels { get; set; } = new List<VeterancyLevelRuleDto>();
        public List<RiverRuleDto> Rivers { get; set; } = new List<RiverRuleDto>();
        public Dictionary<string, List<string>> CombatStatusDescriptors { get; set; } = new Dictionary<string, List<string>>();
    }

    public sealed class CombatDamageIntervalRuleDto
    {
        public int StrengthDelta { get; set; }
        public decimal? MinDamageExact { get; set; }
        public decimal? MaxDamageExact { get; set; }
    }

    public sealed class BattleConfigTableRuleDto
    {
        public string Name { get; set; }
        public int? MinimumValue { get; set; }
        public List<BattleConfigRangeDto> Ranges { get; set; } = new List<BattleConfigRangeDto>();
    }

    public sealed class BattleConfigRangeDto
    {
        public int RangeStart { get; set; }
        public int RangeEnd { get; set; }
        public int Value { get; set; }
    }

    public sealed class VeterancyLevelRuleDto
    {
        public string DefinitionName { get; set; }
        public int Level { get; set; }
        public List<string> DescriptorNames { get; set; } = new List<string>();
        public List<string> DescriptorLines { get; set; } = new List<string>();
    }

    public sealed class RiverRuleDto
    {
        public string DefinitionName { get; set; }
        public string RelatedMovementAbilities { get; set; }
        public decimal? EntryMovementCostExact { get; set; }
        public decimal? FollowRiverMovementCostExact { get; set; }
    }

    public sealed class DiplomacyAndWarScoreRulesDto
    {
        public int? DemandWarCost { get; set; }
        public int? CapturedCityTerritoryWarScoreValue { get; set; }
        public int? MoneyPerWarScore { get; set; }
        public int? PriceForTerritory { get; set; }
        public int? AllOutWarPenaltyNotificationReminderCycle { get; set; }
        public bool? IsVassalizationDisabled { get; set; }
        public string SubmissionCostRpnName { get; set; }
        public int? DefaultWarSupport { get; set; }
        public int? MinWarSupport { get; set; }
        public int? MaxWarSupport { get; set; }
        public float? BaseFormalWarSupportThreshold { get; set; }
        public float? BaseSurpriseWarSupportThreshold { get; set; }
        public float? BaseLowWarSupportNotificationThreshold { get; set; }
        public float? BaseAllOutWarStabilityPenaltyMultiplier { get; set; }
        public float? BaseWarScoreGlobalMultiplier { get; set; }
        public float? BaseWhitePeaceWarScoreSaved { get; set; }
        public float? BaseWhitePeaceWarScoreSavedWarmonger { get; set; }
        public float? BaseWhitePeaceWarScoreSavedExpansionist { get; set; }
        public Dictionary<string, List<string>> DiplomaticStateDescriptors { get; set; } = new Dictionary<string, List<string>>();
        public List<DiplomaticBadgeRuleDto> Badges { get; set; } = new List<DiplomaticBadgeRuleDto>();
    }

    public sealed class DiplomaticBadgeRuleDto
    {
        public string DefinitionName { get; set; }
        public string BadgeType { get; set; }
        public List<DiplomaticBadgeLevelRuleDto> Levels { get; set; } = new List<DiplomaticBadgeLevelRuleDto>();
    }

    public sealed class DiplomaticBadgeLevelRuleDto
    {
        public int LevelIndex { get; set; }
        public string DescriptorName { get; set; }
        public List<string> DescriptorLines { get; set; } = new List<string>();
    }

    public sealed class CultureAndReligionRulesDto
    {
        public bool? TenetsAreExclusive { get; set; }
        public bool? IsBeliefPropagationEnabled { get; set; }
        public List<CulturalOsmosisRuleDto> CulturalOsmosis { get; set; } = new List<CulturalOsmosisRuleDto>();
        public List<CulturalProximityRuleDto> CulturalProximityBrackets { get; set; } = new List<CulturalProximityRuleDto>();
        public List<BeliefTypeRuleDto> BeliefTypes { get; set; } = new List<BeliefTypeRuleDto>();
        public List<TenetTierRuleDto> TenetTiers { get; set; } = new List<TenetTierRuleDto>();
    }

    public sealed class CulturalOsmosisRuleDto
    {
        public string DefinitionName { get; set; }
        public string OsmosisPerTurnRpn { get; set; }
        public string OsmosisThresholdRpn { get; set; }
        public string ResearchBoostOnDiscardRpn { get; set; }
        public decimal? ScienceToMoneyExact { get; set; }
        public int? TechnologyForSaleCooldown { get; set; }
        public int? CivicsShakedownCooldown { get; set; }
    }

    public sealed class CulturalProximityRuleDto
    {
        public string DefinitionName { get; set; }
        public float? RangeMin { get; set; }
        public float? RangeMax { get; set; }
        public string RangeMinType { get; set; }
        public string RangeMaxType { get; set; }
        public List<string> EmbassyDescriptorLines { get; set; } = new List<string>();
        public List<string> TerritoryDescriptorLines { get; set; } = new List<string>();
    }

    public sealed class BeliefTypeRuleDto
    {
        public string DefinitionName { get; set; }
        public bool? IsReligious { get; set; }
        public float? PropagationPower { get; set; }
        public float? PropagationDistanceCutoff { get; set; }
        public float? AmountOfExtraHoldValueToConvertTerritory { get; set; }
        public int? NumberOfTurnToUnclaimedTerritory { get; set; }
        public int? NumberOfTurnToConvertCamp { get; set; }
        public int? NumberOfTurnToConvertCity { get; set; }
        public int? NumberOfTurnToConvertOwnCamp { get; set; }
        public int? NumberOfTurnToConvertOwnCity { get; set; }
        public int? FirstReligionPopulationThreshold { get; set; }
        public int? ReformationDuration { get; set; }
    }

    public sealed class TenetTierRuleDto
    {
        public string DefinitionName { get; set; }
        public int Tier { get; set; }
        public string FollowersThresholdRpnName { get; set; }
    }

    public sealed class TradeAndMinorsRulesDto
    {
        public List<ResourceRuleDto> Resources { get; set; } = new List<ResourceRuleDto>();
        public List<LuxuryCategoryRuleDto> LuxuryCategories { get; set; } = new List<LuxuryCategoryRuleDto>();
        public List<PatronageRuleDto> PatronageDefinitions { get; set; } = new List<PatronageRuleDto>();
        public float? GlobalMaxMinorFactionFactor { get; set; }
        public int? TotalMaxFactionCount { get; set; }
        public int? MaxNumberOfFactionSpawnsPerTurn { get; set; }
        public MinorEraRuleDto ActiveMinorEraRule { get; set; }
        public List<MinorEraRuleDto> MinorEraRules { get; set; } = new List<MinorEraRuleDto>();
    }

    public sealed class ResourceRuleDto
    {
        public string DefinitionName { get; set; }
        public string LocalizedName { get; set; }
        public string ResourceType { get; set; }
        public int? EraOfApparition { get; set; }
        public bool? NeedToBeUnlocked { get; set; }
        public int? TradeBaseLicenceCost { get; set; }
    }

    public sealed class LuxuryCategoryRuleDto
    {
        public string DefinitionName { get; set; }
        public string LocalizedName { get; set; }
        public List<string> ResourceTypes { get; set; } = new List<string>();
        public List<string> DescriptorLines { get; set; } = new List<string>();
        public List<string> WondrousDescriptorLines { get; set; } = new List<string>();
    }

    public sealed class PatronageRuleDto
    {
        public string DefinitionName { get; set; }
        public int? NumberOfNonCenteredIdeologicalAxes { get; set; }
        public List<PatronageGroupRuleDto> Groups { get; set; } = new List<PatronageGroupRuleDto>();
        public List<PatronageTreatyRuleDto> Treaties { get; set; } = new List<PatronageTreatyRuleDto>();
        public Dictionary<string, string> RpnReferences { get; set; } = new Dictionary<string, string>();
        public List<string> BaseRelationDescriptorLines { get; set; } = new List<string>();
        public List<string> SameReligionDescriptorLines { get; set; } = new List<string>();
        public List<string> InSphereOfInfluenceDescriptorLines { get; set; } = new List<string>();
    }

    public sealed class PatronageGroupRuleDto
    {
        public int Index { get; set; }
        public int? SwayBulkCap { get; set; }
        public decimal? SwayShareCapExact { get; set; }
        public string Permission { get; set; }
        public bool? CanAutomaticalyEnactTreatyLost { get; set; }
        public List<string> DescriptorLines { get; set; } = new List<string>();
    }

    public sealed class PatronageTreatyRuleDto
    {
        public string DefinitionName { get; set; }
        public string Treaty { get; set; }
        public int? GroupIndex { get; set; }
        public string Permission { get; set; }
        public string CostRpnName { get; set; }
        public List<string> DescriptorLines { get; set; } = new List<string>();
    }

    public sealed class MinorEraRuleDto
    {
        public string DefinitionName { get; set; }
        public int? EraIndex { get; set; }
        public float? MinorFactionDensity { get; set; }
        public int? MinorFactionStartingTurn { get; set; }
        public float? MaxNumberOfMinorFactionSpawnInPercent { get; set; }
        public int? PatronageBaseEraCost { get; set; }
        public bool? CanSpawnOnNewContinents { get; set; }
        public bool? CanSpawnOnIslands { get; set; }
        public int? PeacefulStartingCityPopulation { get; set; }
        public int? PeacefulTimeBeforeEvolveToCity { get; set; }
        public int? ViolentStartingCityPopulation { get; set; }
        public int? ViolentTimeBeforeEvolveToCity { get; set; }
        public int? CrisisPublicOrderThreshold { get; set; }
    }

    public sealed class LiveRpnFormulaDto
    {
        public string Key { get; set; }
        public string Category { get; set; }
        public string InfixFormula { get; set; }
        public List<string> Variables { get; set; } = new List<string>();
        public string TargetType { get; set; }
        public string SourceType { get; set; }
        public string Note { get; set; }
    }

    public sealed class LiveRuleDescriptorDto
    {
        public string Key { get; set; }
        public string Category { get; set; }
        public string LocalizedName { get; set; }
        public List<string> Lines { get; set; } = new List<string>();
    }
}
