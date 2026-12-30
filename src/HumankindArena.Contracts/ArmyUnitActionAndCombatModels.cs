using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    // =========================================================================
    // Task 1: Native RequestArmyUnitsAction (mixed-army per-unit action legality)
    // =========================================================================

    public sealed class ArmyUnitsActionRequestDto
    {
        public int? Viewer { get; set; }
        public string GameId { get; set; }
        public string LoadId { get; set; }
        public int? Turn { get; set; }
        public ulong ArmyGuid { get; set; }
        public int? TargetTileIndex { get; set; }
    }

    public sealed class ArmyUnitActionEntryDto
    {
        public string ActionName { get; set; }
        public int ActionValue { get; set; }
        public bool? IsValid { get; set; }
        public string FailureFlags { get; set; }
    }

    public sealed class ArmyUnitActionsRowDto
    {
        public ulong UnitGuid { get; set; }
        public string DefinitionName { get; set; }
        public string LocalizedName { get; set; }
        public List<ArmyUnitActionEntryDto> Actions { get; set; } = new List<ArmyUnitActionEntryDto>();
    }

    public sealed class ArmyUnitsActionResponseDto
    {
        public ArmyUnitsActionRequestDto Selection { get; set; }
        public int? SandboxFrame { get; set; }
        public bool Succeeded { get; set; }
        public string RequestStatus { get; set; }
        public ulong ArmyGuid { get; set; }
        public int? TargetTileIndex { get; set; }
        public int? TargetColumn { get; set; }
        public int? TargetRow { get; set; }
        public List<ArmyUnitActionsRowDto> Units { get; set; } = new List<ArmyUnitActionsRowDto>();
    }

    // =========================================================================
    // Task 2: Own Army / Unit / Empire / BattleUnit combat & mobility properties
    // =========================================================================

    public sealed partial class MilitaryCompleteState
    {
        /// <summary>Viewer empire's DepartmentOfDefense.BestNavalTransportDefinition.Name; null if unknown.</summary>
        public string OwnBestNavalTransportDefinitionName { get; set; }
    }

    public sealed partial class OwnArmyConditionDto
    {
        public float? SiegeWorksNet { get; set; }
        public decimal? SiegeWorksNetExact { get; set; }
        public float? LandSpeed { get; set; }
        public float? NavalSpeed { get; set; }
        public string NavalTransportDefinitionName { get; set; }
        public float? RoadSpeedMultiplier { get; set; }
        public float? RailSpeedMultiplier { get; set; }
        public float? OceanSpeedMultiplier { get; set; }
        public float? RansackDurationReduction { get; set; }
        public float? RansackCombatStrengthBonus { get; set; }
        public float? StealTradePower { get; set; }
    }

    public sealed partial class OwnUnitConditionDto
    {
        public float? SiegeWorksNet { get; set; }
        public decimal? SiegeWorksNetExact { get; set; }
        public float? BombardStrengthBonus { get; set; }
        public float? BombardCenterStrengthBonus { get; set; }
        public float? BombardSplashStrengthBonus { get; set; }
        public float? AmbushBonusCombatStrength { get; set; }
        public float? DistrictCombatStrengthBonus { get; set; }
        public float? RansackCombatStrengthBonus { get; set; }
        public float? RoadSpeedMultiplier { get; set; }
        public float? RailSpeedMultiplier { get; set; }
        public float? OceanSpeedMultiplier { get; set; }
        public float? StealTradePower { get; set; }
        public string NavalTransportDefinitionName { get; set; }
        public decimal? ExperienceThresholdExact { get; set; }
        public decimal? ExperienceToNextLevelExact { get; set; }
        public bool? IsMaxVeterancyLevel { get; set; }
    }

    public sealed partial class BattleUnitDto
    {
        /// <summary>Native Simulation.BattleUnit.ActionDoneInBattleFlags[0] for viewer's own unit only; always null for foreign units.</summary>
        public string OwnActionDoneInBattleFlags { get; set; }
    }

    // =========================================================================
    // Task 3: Active RansackInfo rewards/war-support/trade-routes & InfiltrationGains
    // =========================================================================

    public sealed class AffectedTradeRouteDto
    {
        public int? ResourceOwnerEmpireIndex { get; set; }
        public int? DestinationEmpireIndex { get; set; }
    }

    public sealed partial class ActiveRansackDto
    {
        public bool? IsAdministrativeCenter { get; set; }
        public decimal? HealthRatioExact { get; set; }
        public decimal? ExtraHealthRatioExact { get; set; }
        public RewardsRangePreviewDto ScienceRewardEstimated { get; set; }
        public RewardsRangePreviewDto FoodRewardEstimated { get; set; }
        public RewardsRangePreviewDto MoneyRewardEstimated { get; set; }
        public RewardsRangePreviewDto FameRewardEstimated { get; set; }
        public RewardsRangePreviewDto InfluenceRewardEstimated { get; set; }
        public PopulationRewardPreviewDto PopulationRewardEstimated { get; set; }
        public decimal? DiplomaticMoralGainForInitiatorExact { get; set; }
        public decimal? DiplomaticMoralGainForTargetExact { get; set; }
        public int? AffectedTradeRouteCount { get; set; }
        public List<AffectedTradeRouteDto> AffectedTradeRoutes { get; set; }
        public int? TurnCompleted { get; set; }
        public decimal? ScienceRewardReceivedExact { get; set; }
        public decimal? FoodRewardReceivedExact { get; set; }
        public decimal? MoneyRewardReceivedExact { get; set; }
        public decimal? FameRewardReceivedExact { get; set; }
        public decimal? InfluenceRewardReceivedExact { get; set; }
        public decimal? PopulationRewardReceivedExact { get; set; }
    }

    public sealed class InfiltrationGainsDto
    {
        public decimal? FoodExact { get; set; }
        public decimal? IndustryExact { get; set; }
        public decimal? MoneyExact { get; set; }
        public decimal? ScienceExact { get; set; }
        public decimal? PublicOrderExact { get; set; }
        public decimal? StealthDetectionExact { get; set; }
        public decimal? FaithExact { get; set; }
        public decimal? InfluenceExact { get; set; }
        public string ResourceAccess { get; set; }
        public int? ResourceAccessCount { get; set; }
        public int? LeverageGain { get; set; }
        public int? LeverageAgainstEmpireIndex { get; set; }
    }

    public sealed partial class ActiveInfiltrationDto
    {
        public ulong? OwnUnitGuid { get; set; }
        public int? InfiltrationTurnsTotal { get; set; }
        public int? EffectTurnsTotal { get; set; }
        public int? TurnCompleted { get; set; }
        public InfiltrationGainsDto Gains { get; set; }
    }
}
