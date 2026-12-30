using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    public sealed class NativeCombatQueryRequest
    {
        [NativeSentinel("Unset combat preview viewer empire index sentinel (-1 = unknown/unbound).")]
        public int Viewer { get; set; } = -1;
        public string GameId { get; set; }
        public string LoadId { get; set; }
        [NativeSentinel("Unset combat preview turn sentinel (-1 = unknown/unbound).")]
        public int Turn { get; set; } = -1;
        public string Kind { get; set; }

        public ulong? BattleGuid { get; set; }
        public ulong? ArmyGuid { get; set; }
        public ulong? SquadronGuid { get; set; }
        public ulong? UnitGuid { get; set; }
        public int? TerritoryIndex { get; set; }
        public int? TileIndex { get; set; }
        public int? DepartureTileIndex { get; set; }
        public int? ArrivalTileIndex { get; set; }
        public string BattleType { get; set; }
        public int? InfiltrationInfoIndex { get; set; }
        public string InfiltrationType { get; set; }
        public int? EmpireIndex { get; set; }
        public int? StealingTradeInfoIndex { get; set; }
        public ulong? SettlementGuid { get; set; }
    }

    public sealed class BattleRetreatPreviewDto
    {
        public ulong BattleGuid { get; set; }
        public string FailureFlags { get; set; }
        public bool? CanRetreat { get; set; }
    }

    public sealed class UnitSimplifiedPreviewDto
    {
        public ulong? UnitGuid { get; set; }
        public decimal? CombatStrengthExact { get; set; }
        public decimal? DamageResistanceExact { get; set; }
        public decimal? HealthRatioExact { get; set; }
        public decimal? ExperienceToReceiveExact { get; set; }
        public decimal? AttackRangeExact { get; set; }
        public bool? IsRanged { get; set; }
        public bool? IsFortification { get; set; }
        public bool? CanRetaliate { get; set; }
        public bool? CanAttackUnits { get; set; }
        public bool? CanAttackFortifications { get; set; }
        public bool? IsOnWater { get; set; }
    }

    public sealed class InstantBattlePreviewDto
    {
        public ulong BattleGuid { get; set; }
        public string BattleType { get; set; }
        public bool? RequestSuccess { get; set; }
        public string Winner { get; set; }
        public decimal? TotalFortificationDamageExact { get; set; }
        public List<UnitSimplifiedPreviewDto> AttackerUnits { get; set; }
        public List<UnitSimplifiedPreviewDto> DefenderUnits { get; set; }
    }

    public sealed class JoinBattlePreviewDto
    {
        public ulong BattleGuid { get; set; }
        public ulong ArmyGuid { get; set; }
        public int TargetTileIndex { get; set; }
        public string FailureFlags { get; set; }
        public bool? CanJoin { get; set; }
    }

    public sealed class SquadronPatrolUnitPreviewDto
    {
        public ulong UnitGuid { get; set; }
        public string FailureFlags { get; set; }
        public bool? CanPatrol { get; set; }
    }

    public sealed class SquadronPatrolPreviewDto
    {
        public ulong SquadronGuid { get; set; }
        public List<SquadronPatrolUnitPreviewDto> Units { get; set; }
    }

    public sealed class UseAirportPreviewDto
    {
        public ulong ArmyGuid { get; set; }
        public int DepartureTileIndex { get; set; }
        public int ArrivalTileIndex { get; set; }
        public bool? IsArrivalAirport { get; set; }
        public string DepartureFailureFlags { get; set; }
        public string ArrivalFailureFlags { get; set; }
        public bool? CanUse { get; set; }
    }

    public sealed class RewardsRangePreviewDto
    {
        public decimal? MinExact { get; set; }
        public decimal? MaxExact { get; set; }
    }

    public sealed class PopulationRewardPreviewDto
    {
        public decimal? MinExact { get; set; }
        public decimal? MaxExact { get; set; }
        public ulong? DestinationSettlementGuid { get; set; }
    }

    public sealed class RansackTargetPreviewDto
    {
        public int TileIndex { get; set; }
        public int? Column { get; set; }
        public int? Row { get; set; }
        public int? TargetEmpireIndex { get; set; }
        public string TargetType { get; set; }
        public string DistrictDefinitionName { get; set; }
        public bool? IsAdministrativeCenter { get; set; }
        public int? InitialDuration { get; set; }
        public decimal? HealthRatioExact { get; set; }
        public decimal? ExtraHealthRatioExact { get; set; }
        public RewardsRangePreviewDto ScienceRewards { get; set; }
        public RewardsRangePreviewDto FoodRewards { get; set; }
        public RewardsRangePreviewDto MoneyRewards { get; set; }
        public RewardsRangePreviewDto FameRewards { get; set; }
        public RewardsRangePreviewDto InfluenceRewards { get; set; }
        public PopulationRewardPreviewDto PopulationReward { get; set; }
        public decimal? DiplomaticMoralGainForInitiatorExact { get; set; }
        public decimal? DiplomaticMoralGainForTargetExact { get; set; }
        public int? AffectedTradeRouteCount { get; set; }
        public string FailureFlags { get; set; }
        public float? EstimatedRansackDamagePerTurn { get; set; }
    }

    public sealed class RansackTargetsPreviewDto
    {
        public ulong ArmyGuid { get; set; }
        public int TerritoryIndex { get; set; }
        public List<RansackTargetPreviewDto> Targets { get; set; }
    }

    public sealed class InfiltrationCandidateTileDto
    {
        public int TileIndex { get; set; }
        public int? Column { get; set; }
        public int? Row { get; set; }
    }

    public sealed class InfiltrationActionCandidatesDto
    {
        public string ActionType { get; set; }
        public List<InfiltrationCandidateTileDto> CandidateTiles { get; set; }
    }

    public sealed class InfiltrationCandidatesPreviewDto
    {
        public ulong ArmyGuid { get; set; }
        public int TargetTerritoryIndex { get; set; }
        public List<InfiltrationActionCandidatesDto> Actions { get; set; }
    }

    public sealed class InfiltrationEffectsPreviewDto
    {
        public int? InfiltrationInfoIndex { get; set; }
        public string InfiltrationType { get; set; }
        public ulong? ArmyGuid { get; set; }
        public ulong? UnitGuid { get; set; }
        public int? TileIndex { get; set; }
        public string Effects { get; set; }
    }

    public sealed class StealthRegenLineDto
    {
        public string Line { get; set; }
        public decimal? GainExact { get; set; }
        public string BaseValue { get; set; }
    }

    public sealed class StealthRegenPreviewDto
    {
        public ulong ArmyGuid { get; set; }
        public ulong? SquadronGuid { get; set; }
        public List<StealthRegenLineDto> Lines { get; set; }
    }

    public sealed class EmpireStealthDetectionDto
    {
        public int EmpireIndex { get; set; }
        public decimal? DetectionExact { get; set; }
        public string DetectionDisplay { get; set; }
        public string DetectionDisplaySource { get; set; }
    }

    public sealed class TerritoryStealthPreviewDto
    {
        public int TerritoryIndex { get; set; }
        public decimal? EmpireDetectionExact { get; set; }
        public decimal? HostileDetectionExact { get; set; }
        // Native tooltip labels. A rounded display does not populate historical exact fields.
        public string EmpireDetectionDisplay { get; set; }
        public string HostileDetectionDisplay { get; set; }
        public string DetectionDisplaySource { get; set; }
        public int? HostileDetectionKnownEmpireIndex { get; set; }
        public List<EmpireStealthDetectionDto> KnownEmpireDetections { get; set; }
    }

    public sealed class CutForestTargetPreviewDto
    {
        public int TileIndex { get; set; }
        public int? Column { get; set; }
        public int? Row { get; set; }
        public string FailureFlags { get; set; }
        public bool? CanCut { get; set; }
        public int? Duration { get; set; }
        public decimal? ProductionGainExact { get; set; }
        public ulong? RecipientSettlementGuid { get; set; }
        public decimal? SiegePointNetExact { get; set; }
        public ulong? RecipientSiegeGuid { get; set; }
        public decimal? PollutionGainExact { get; set; }
        public string DestinationTerrainType { get; set; }
    }

    public sealed class CutForestPreviewDto
    {
        public ulong ArmyGuid { get; set; }
        public string ArmyFailureFlags { get; set; }
        public List<CutForestTargetPreviewDto> Targets { get; set; }
    }

    public sealed partial class NativeCombatQueryResponse
    {
        public NativeCombatQueryRequest Selection { get; set; }
        public int? SandboxFrame { get; set; }
        public bool Succeeded { get; set; }
        public string RequestStatus { get; set; }
        public string Error { get; set; }

        public BattleRetreatPreviewDto Retreat { get; set; }
        public InstantBattlePreviewDto InstantBattle { get; set; }
        public JoinBattlePreviewDto JoinBattle { get; set; }
        public SquadronPatrolPreviewDto SquadronPatrol { get; set; }
        public UseAirportPreviewDto UseAirport { get; set; }
        public RansackTargetsPreviewDto RansackTargets { get; set; }
        public InfiltrationCandidatesPreviewDto InfiltrationCandidates { get; set; }
        public InfiltrationEffectsPreviewDto InfiltrationEffects { get; set; }
        public StealthRegenPreviewDto StealthRegen { get; set; }
        public TerritoryStealthPreviewDto TerritoryStealth { get; set; }
        public CutForestPreviewDto CutForest { get; set; }
        public AntiAirStrengthPreviewDto AntiAir { get; set; }
        public RansackTradeNodePreviewDto RansackTradeNode { get; set; }
        public StealTargetPreviewDto StealTarget { get; set; }
        public LeechTargetsPreviewDto LeechTargets { get; set; }
        public StealingTradeBreakdownPreviewDto StealingTrade { get; set; }
        public ManipulatedStatusPreviewDto ManipulatedStatus { get; set; }
        public TerritoryStealthBreakdownPreviewDto TerritoryStealthBreakdown { get; set; }
    }
}
