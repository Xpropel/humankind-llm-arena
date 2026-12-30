using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    /// <summary>
    /// Mid/late-game war, air patrol, stealth, fortification, unit attrition, city crisis,
    /// agent cap, and bilateral diplomatic exhaustion/log telemetry for one viewer empire.
    /// Pure DTOs only: zero logic and zero fabricated defaults (every unknown reading is null).
    /// </summary>
    public sealed class LateWarTelemetryDto
    {
        public int? ViewerEmpireIndex { get; set; }
        public int? Turn { get; set; }
        public int? SandboxFrame { get; set; }

        /// <summary>Viewer's own <c>Simulation.Empire.OccupiedCityTerritoryCount</c> exact value; null when unavailable.</summary>
        public decimal? EmpireOccupiedCityTerritoryCountExact { get; set; }

        /// <summary>Active statuses on viewer-owned Armies, Units, Squadrons, and Districts (reuses <see cref="ActiveStatusDto"/>).</summary>
        public List<EntityActiveStatusesDto> OwnArmyStatuses { get; set; }

        /// <summary>Air patrol presence per territory (strictly own patrols or live-visible territories).</summary>
        public List<TerritoryAirPatrolDto> TerritoryAirPatrols { get; set; }

        /// <summary>Combat/fortification/shipping/rail details for own districts and live-visible foreign districts.</summary>
        public List<DistrictCombatDetailDto> DistrictCombatDetails { get; set; }

        /// <summary>Viewer's own airfields in progress and airport usage resource prerequisites.</summary>
        public OwnAirInfrastructureDto OwnAirInfrastructure { get; set; }

        /// <summary>Per-unit hitpoints, attrition damages, disband refund, battle stealth, and heal resource access for viewer's own units.</summary>
        public List<UnitAttritionDetailDto> OwnUnitAttritionDetails { get; set; }

        /// <summary>Viewer's own army stealth, uncovered causes, watching/decoy/fatality flags, and fully visible queued path tiles.</summary>
        public List<ArmyStealthDetailDto> OwnArmyStealthDetails { get; set; }

        /// <summary>Viewer's own settlement manipulation, crisis state, militia modifiers, and stealth detection.</summary>
        public List<SettlementSurveillanceDto> OwnSettlementSurveillance { get; set; }

        /// <summary>Viewer's own stealth army intel sightings (<c>AI.MajorEmpire.StealthArmyIntels</c>) with empire indices gated to met majors.</summary>
        public List<StealthIntelSightingDto> OwnStealthIntelSightings { get; set; }

        /// <summary>Viewer's own agent hard cap, queued/counted agents, global stealth detection, intel bonuses, and leverage multipliers.</summary>
        public AgentCapSummaryDto OwnAgentCap { get; set; }

        /// <summary>Per met major empire: proposal timeout, All-Out War exhaustion counters/penalties, own war-score multiplier, and recent log entries.</summary>
        public List<BilateralWarExhaustionDto> DiplomaticExhaustionAndLogs { get; set; }
    }

    public sealed class EntityActiveStatusesDto
    {
        public ulong? EntityGuid { get; set; }

        /// <summary>Army | Unit | Squadron | District</summary>
        public string EntityKind { get; set; }

        public List<ActiveStatusDto> Statuses { get; set; }
    }

    public sealed class TerritoryAirPatrolDto
    {
        public int? TerritoryIndex { get; set; }
        public int? PatrollingUnitCount { get; set; }
        public List<ulong> OwnPatrollingUnitGuids { get; set; }
        public int? ForeignPatrollingUnitCount { get; set; }
    }

    public sealed class DistrictCombatDetailDto
    {
        public ulong? SettlementGuid { get; set; }
        public ulong? DistrictGuid { get; set; }
        public int? TileIndex { get; set; }
        public decimal? FortificationHealthRatioExact { get; set; }
        // Legacy archive only. District.HealthRegen is not the resulting wall recovery.
        public decimal? FortificationHealthRegenExact { get; set; }
        public decimal? FortificationBonusExact { get; set; }
        // Native terrain-tooltip text for a visible foreign district. Deliberately
        // separate from the precise simulation value on a viewer-owned district.
        public string FortificationBonusDisplay { get; set; }
        public string FortificationBonusDisplaySource { get; set; }
        public decimal? AntiAirCombatStrengthExact { get; set; }
        public decimal? BombardmentDamageMultiplierExact { get; set; }
        public bool? HasTrainStation { get; set; }
        public bool? AllowsShipping { get; set; }
        public bool? HasAirport { get; set; }
        public bool? IsHolySite { get; set; }
        public bool? IsOwnedByViewer { get; set; }
        public string DistrictStatus { get; set; }
        public string InactiveFlags { get; set; }
    }

    public sealed class ResourceAccessDetailDto
    {
        public string Resource { get; set; }
        public string ResourceDefinitionName { get; set; }
        public decimal? MinimalLevelAccessExact { get; set; }
        public decimal? OptimalLevelAccessExact { get; set; }
    }

    public sealed class OwnAirInfrastructureDto
    {
        public int? AirFieldsInProgressCount { get; set; }
        public List<int> AirFieldsInProgressTileIndices { get; set; }
        public List<ResourceAccessDetailDto> UseAirportResourceAccess { get; set; }
    }

    public sealed class UnitAttritionDetailDto
    {
        public ulong? UnitGuid { get; set; }
        public ulong? OwnerCollectionGuid { get; set; }
        public decimal? HitpointsExact { get; set; }
        public decimal? TrespassingDamageExact { get; set; }
        public decimal? LostAtSeaDamageExact { get; set; }
        public decimal? SpyHuntDamageExact { get; set; }
        public decimal? MoneyOnDisbandExact { get; set; }
        public bool? IsStealthForBattle { get; set; }
        public List<ResourceAccessDetailDto> HealResourceAccess { get; set; }
    }

    public sealed class ArmyStealthDetailDto
    {
        public ulong? ArmyGuid { get; set; }
        public string UncoveredCauseFlags { get; set; }
        public bool? IsWatchingCity { get; set; }
        public bool? IsDecoy { get; set; }
        public bool? IsTrespassingFatal { get; set; }
        public decimal? SpyHuntedDamageRatioExact { get; set; }
        public bool? IsSpyHuntedFatal { get; set; }
        public List<int> QueuedPathTileIndices { get; set; }
    }

    public sealed class SettlementSurveillanceDto
    {
        public ulong? SettlementGuid { get; set; }
        public bool? IsManipulated { get; set; }
        public bool? CrisisActive { get; set; }
        public int? CrisisTurnsBeforeNextMigration { get; set; }
        public int? CrisisMinorEmpireIndex { get; set; }
        public decimal? MilitiaSizeMultiplierExact { get; set; }
        public decimal? MilitiaVeterancyLevel { get; set; }
        public decimal? StealthDetectionFactorBonusExact { get; set; }
        /// <summary>Archive only. Current frames use the empire-level property, never a city proxy.</summary>
        public decimal? OccupiedCityTerritoryCount { get; set; }
    }

    public sealed class StealthIntelSightingDto
    {
        public int? TileIndex { get; set; }
        public int? Column { get; set; }
        public int? Row { get; set; }
        public int? EmpireIndex { get; set; }
    }

    public sealed class AgentCapSummaryDto
    {
        public decimal? AgentHardCap { get; set; }
        public decimal? AgentCountingTowardHardCap { get; set; }
        public decimal? OverallQueuedAgent { get; set; }
        public decimal? StealthDetectionGlobalBonusExact { get; set; }
        public decimal? BonusSciencePerIntelCollectExact { get; set; }
        public decimal? BonusInfluencePerIntelCollectExact { get; set; }
        public decimal? BonusLeveragePerBattleWinWithoutLossExact { get; set; }
        public decimal? LeverageActionCostMultiplierExact { get; set; }
    }

    public sealed class DiplomaticLogEntryDto
    {
        public int? TurnNumber { get; set; }
        public int? InitiatorEmpireIndex { get; set; }
        public string LogEntryType { get; set; }
        public string InfluenceType { get; set; }
        public int? DiplomaticParameter { get; set; }
        public string DiplomaticParameterName { get; set; }
        public int? SecondaryParameter { get; set; }
        public decimal? InitiatorMoralDeltaExact { get; set; }
        public decimal? OtherMoralDeltaExact { get; set; }
    }

    public sealed class BilateralWarExhaustionDto
    {
        public int? OtherEmpireIndex { get; set; }
        public int? TimeoutEndTurn { get; set; }
        // Separate native UI reading. The simulation end turn and the displayed signed distance can both be present.
        public int? NumberOfTurnsBeforeCanProposeAgain { get; set; }
        public int? AllOutWarTurnsAtZeroWarSupport { get; set; }
        public int? AllOutWarWhitePeaceRefusedCount { get; set; }
        public int? AllOutWarSurrenderRefusedCount { get; set; }
        public int? AllOutWarTurnsWithoutMoral { get; set; }
        public int? AllOutWarOtherTurnsWithoutMoral { get; set; }
        public decimal? AllOutWarMoralPenaltyExact { get; set; }
        public decimal? AllOutWarStabilityPenaltyMultiplierExact { get; set; }
        public decimal? WarScoreGlobalMultiplierExact { get; set; }
        public List<DiplomaticLogEntryDto> RecentLogEntries { get; set; }
    }
}
