using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    public sealed partial class SquadronCompleteState
    {
        public ulong SquadronGuid { get; set; }
        public int OwnerEmpireIndex { get; set; }
        public string Name { get; set; } = string.Empty;
        public int Column { get; set; }
        public int Row { get; set; }
        [NativeSentinel("Native invalid tile index sentinel (-1 = unavailable).")]
        public int TileIndex { get; set; } = -1;
        [NativeSentinel("Native invalid territory index sentinel (-1 = unavailable).")]
        public int TerritoryIndex { get; set; } = -1;
        public string SquadronState { get; set; } = string.Empty;
        public bool? OwnRosterVerified { get; set; }
        public ulong? OwnCarrierArmyGuid { get; set; }
        public float? OwnHealthRegen { get; set; }
        public float? OwnStealthDetection { get; set; }
        public string LeaderUnitDefinitionName { get; set; } = string.Empty;
        public int UnitCount { get; set; }
        public float? CombatStrength { get; set; }
        public decimal? CombatStrengthExact { get; set; }
        public float? AttackRange { get; set; }
        public float? HealthRatio { get; set; }
        public float? MovementRatio { get; set; }
        public decimal? MovementRatioExact { get; set; }
        public float? Upkeep { get; set; }
        public decimal? UpkeepExact { get; set; }
        public bool? IsLockedByBattle { get; set; }
        public bool? IsLockedByAirStrike { get; set; }
        // A self-only formation attribute, never an opponent's detection map.
        public bool? IsInvisible { get; set; }
        public List<UnitCompleteState> Units { get; set; } = new List<UnitCompleteState>();
    }

    public sealed partial class OwnStrikeReport
    {
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown).")]
        public int Viewer { get; set; } = -1;
        public string Action { get; set; } = string.Empty;
        public bool AsInitiator { get; set; }
        [NativeSentinel("Native invalid tile index sentinel (-1 = unavailable).")]
        public int TileIndex { get; set; } = -1;
        public ulong OwnFormation { get; set; }
        public List<ulong> OwnUnitIds { get; set; } = new List<ulong>();
        public int? OwnLandLosses { get; set; }
        public int? OwnNavalLosses { get; set; }
        public int OwnAirLosses { get; set; }
        public int? OwnDistrictLosses { get; set; }
        public decimal? OwnWarSupportGainExact {get;set;}
        public float? OwnWarSupportGain { get; set; }
    }

    public sealed partial class NuclearStrikeDto
    {
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown).")]
        public int InstigatorEmpireIndex { get; set; } = -1;
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown).")]
        public int TargetEmpireIndex { get; set; } = -1;
        [NativeSentinel("Native invalid tile index sentinel (-1 = unavailable).")]
        public int TargetTileIndex { get; set; } = -1;
        public int TargetColumn { get; set; }
        public int TargetRow { get; set; }
        public int Radius { get; set; }
        public int TurnLaunched { get; set; }
        public int TurnToTrigger { get; set; }
    }

    public sealed partial class ActiveRansackDto
    {
        public ulong ArmyGuid { get; set; }
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown).")]
        public int ArmyEmpireIndex { get; set; } = -1;
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown).")]
        public int TargetEmpireIndex { get; set; } = -1;
        [NativeSentinel("Native invalid tile index sentinel (-1 = unavailable).")]
        public int TileIndex { get; set; } = -1;
        public int Column { get; set; }
        public int Row { get; set; }
        public string TargetType { get; set; } = string.Empty;
        public string DistrictDefinitionName { get; set; } = string.Empty;
        public int RemainingTurns { get; set; }
        public int InitialDuration { get; set; }
    }

    public sealed partial class ActiveInfiltrationDto
    {
        public ulong ArmyGuid { get; set; }
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown).")]
        public int ArmyEmpireIndex { get; set; } = -1;
        public int? TargetEmpireIndex { get; set; }
        [System.Runtime.Serialization.IgnoreDataMember]
        public ulong? TargetGuid { get; set; }
        [NativeSentinel("Native invalid tile index sentinel (-1 = unavailable).")]
        public int TileIndex { get; set; } = -1;
        public int Column { get; set; }
        public int Row { get; set; }
        public string InfiltrationType { get; set; } = string.Empty;
        public int InfiltrationTurnsRemaining { get; set; }
        public int EffectTurnsRemaining { get; set; }
        public bool IsFinished { get; set; }
    }

    public sealed class ActiveTradeTheftDto
    {
        // IsStealing alone can also be true for an empty legacy slot at tile zero.
        // Only export whether the bridge verified allocation, never the global pool index.
        public bool AllocationVerified { get; set; }
        /// <summary>Own acting army GUID bound from verified live tile occupancy; null when unavailable or in legacy snapshots.</summary>
        public ulong? ArmyGuid { get; set; }
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown).")]
        public int StealerEmpireIndex { get; set; } = -1;
        [NativeSentinel("Native invalid tile index sentinel (-1 = unavailable).")]
        public int TileIndex { get; set; } = -1;
        public int Column { get; set; }
        public int Row { get; set; }
        public int SetupRemainingTurns { get; set; }
        public bool IsStealing { get; set; }
    }

    public sealed partial class OwnUnitConditionDto
    {
        public float? StealthValue { get; set; }
        public float? StealthMax { get; set; }
        public float? StealthRegen { get; set; }
        public float? StealthDetection { get; set; }
        public bool HasPlacedDecoyThisTurn { get; set; }
        public float? LostAtSeaDamageRatio { get; set; }
        public int? TurnsBeforeDyingInDeepWater { get; set; }
    }

    /// <summary>Facts read on the selected player's unit. Capacity is separate from remaining movement.</summary>
    public sealed class UnitOperationsDto
    {
        public string FlightState { get; set; } = string.Empty;
        public float? StrikeRadius { get; set; }
        public float? BombardPerTurn { get; set; }
        public float? HackingRadius { get; set; }
        public float? HealthRegen { get; set; }
    }

    public sealed class UnitCompleteState
    {
        public ulong? UnitGuid { get; set; }
        public string DefinitionName { get; set; }
        public string LocalizedName { get; set; }
        public string CustomName { get; set; }
        public float? CombatStrength { get; set; }
        public decimal? CombatStrengthExact { get; set; }
        public float? LandCombatStrength { get; set; }
        public decimal? LandCombatStrengthExact { get; set; }
        public float? AntiAirCombatStrength { get; set; }
        public decimal? AntiAirCombatStrengthExact { get; set; }
        public float? HealthRatio { get; set; }
        public float? MovementRatio {get;set;}
        public decimal? MovementRatioExact { get; set; }
        public float? LandSpeed { get; set; }
        public float? NavalSpeed { get; set; }
        public float? AttackRange { get; set; }
        public float? VisionRange { get; set; }
        public float? Upkeep { get; set; }
        public decimal? UpkeepExact { get; set; }
        /// <summary>Native <c>UnitDefinition.PopulationInstantCostDefinition.Constant</c> (own armies only); null when foreign or unknown.</summary>
        public int? PopCost { get; set; }
        public float? VeterancyLevel { get; set; }
        public float? Experience { get; set; }

        /// <summary>Current own unit definition's tags. Null if unreadable or foreign, empty if none.</summary>
        public List<string> OwnAbilityTags { get; set; }
        public OwnUnitConditionDto OwnCondition { get; set; }
        public UnitOperationsDto Operations { get; set; }
        public bool IsEmbarked { get; set; }
        public bool? IsPatrolling { get; set; }
        public bool? HasUpgrade { get; set; }
        public bool? CanUpgradeNow { get; set; }
        public string UpgradeDefinitionName { get; set; }
        // Bound to the upgrade offered by this frame. Later legality checks may revise its target.
        public string UpgradeRequirementsFor { get; set; } = string.Empty;
        public List<ResourceRequirementDto> UpgradeRequirements { get; set; } = new List<ResourceRequirementDto>();
        public float? UpgradeCost { get; set; }
        public decimal? UpgradeCostExact {get;set;}
        public bool? HealResourcesMet {get;set;}
        public bool? UpgradeResourcesMet {get;set;}
        public bool? CanHealNow { get; set; }
        public float? HealCost { get; set; }
        public decimal? HealCostExact {get;set;}
        public List<EngineFlags> HealMasks {get;set;}
        public List<EngineFlags> UpgradeMasks {get;set;}
        public bool? HealCostKnown { get; set; }

        // Batch 2 (P0-B): per-unit upgrade/heal legality (own armies only; desensitized for foreign).
        /// <summary>Engine per-unit upgrade failure flags; empty = unknown/none.</summary>
        public string UpgradeFailureFlags { get; set; } = string.Empty;

        /// <summary>Readable short blocker (e.g. "NotEnoughVeterancyLevel", "UpgradeUnavailableAtPosition"); empty = none.</summary>
        public string UpgradeBlockedReason { get; set; } = string.Empty;

        /// <summary>True only when the engine proves this unit can upgrade at the army's current position.</summary>
        public bool? HasUpgradeRightHere { get; set; }

        /// <summary>Engine per-unit heal failure flags; empty = unknown/none.</summary>
        public string HealFailureFlags { get; set; } = string.Empty;
    }

    /// <summary>
    /// Batch 2 (P0-B): one empire-level blocked action from
    /// <c>AI.Entities.MajorEmpire.ActionFailureFlags[(int)ActionType]</c> (viewer empire only).
    /// Empty <see cref="FailureFlags"/> strings are never emitted: rows mean "this action is blocked".
    /// </summary>
    public sealed class BlockedEmpireActionDto
    {
        /// <summary>Engine <c>Data.Simulation.ActionType</c> name (e.g. "BuyNeighbourSettlementWithMoney").</summary>
        public string ActionTypeName { get; set; } = string.Empty;

        /// <summary>Engine <c>Simulation.FailureFlags</c> names (e.g. "ActionLocked|ActionProhibited").</summary>
        public string FailureFlags { get; set; } = string.Empty;
    }

    public sealed partial class BattleCompleteState
    {
        public ulong BattleGuid { get; set; }
        /// <summary>Global allocation index, exposed only in a host-only snapshot.</summary>
        public int? NativeBattleIndex { get; set; }
        /// <summary>Index into this viewer’s ActiveBattles. No relation to the global allocation order.</summary>
        public int? ViewerBattleSlot { get; set; }
        public string BattleType { get; set; }
        public string BattleState { get; set; }
        public bool IsFinished { get; set; }
        public bool? IsAmbush { get; set; }
        public int ArenaSize { get; set; }
        public int? CurrentRound { get; set; }
        public int? MaximumRoundCount { get; set; }
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown/none playing).")]
        public int EmpirePlayingIndex { get; set; } = -1;
        /// <summary>Live phase and viewer readiness from a participating empire's battle. Null when unavailable.</summary>
        public BattleViewerTurnDto ViewerTurn { get; set; }
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown).")]
        public int AttackerEmpireIndex { get; set; } = -1;
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown).")]
        public int DefenderEmpireIndex { get; set; } = -1;
        /// <summary>True strictly when this participant battle side is native Sandbox.LesserEmpire (wildlife, disjoint from MinorEmpire).</summary>
        public bool? AttackerIsWildlife { get; set; }
        /// <summary>True strictly when this participant battle side is native Sandbox.LesserEmpire (wildlife, disjoint from MinorEmpire).</summary>
        public bool? DefenderIsWildlife { get; set; }
        public ulong AttackerMainArmyGuid { get; set; }
        public ulong DefenderMainArmyGuid { get; set; }
        /// <summary>Opaque receipt for a dispatch by the current attacker in this turn.
        /// Host verification only. Never re-expose a hidden opposing army for correlation.</summary>
        public string OwnEngagementReceipt {get;set;}
        public bool? AttackerConfirmationReady { get; set; }
        public bool? DefenderConfirmationReady { get; set; }
        public bool? CanHumanInstantResolve { get; set; }
        // Batch 1 (P0-A): battle theatre tile resolved from the main participant army; -1 when not viewer-visible.
        [NativeSentinel("Native invalid tile index sentinel (-1 = not viewer-visible/unavailable).")]
        public int BattleTileIndex { get; set; } = -1;
        [NativeSentinel("Native invalid hex column sentinel (-1 = not viewer-visible/unavailable).")]
        public int BattleColumn { get; set; } = -1;
        [NativeSentinel("Native invalid hex row sentinel (-1 = not viewer-visible/unavailable).")]
        public int BattleRow { get; set; } = -1;
        public string AttackerRetreatFailures { get; set; }
        public string DefenderRetreatFailures { get; set; }
        public List<BattleUnitDto> BattleUnits { get; set; } = new List<BattleUnitDto>();

        // v0.6.5 (P1-6 / SRC-002..004): viewer-safe battle report / reinforcement / bombard-preview
        // mounts. All three stay empty/null when the data is unreadable or the viewer is a
        // non-visible third party - absence is never fabricated into zeros.
        /// <summary>Battle report (null = not readable / no report for this battle).</summary>
        public BattleReportDto Report { get; set; }

        /// <summary>Potential reinforcement armies visible to the viewer; empty = none / not extracted.</summary>
        public List<BattleReinforcementDto> Reinforcements { get; set; } = new List<BattleReinforcementDto>();

        /// <summary>Arena configuration kind derived strictly from visible battle signals ("Ambush", "NavalHighRange", "NavalLowRange", "Ground"); null if unknown or public pin.</summary>
        public string BattleArenaConfigKind { get; set; }
        /// <summary>True when the battle uses naval/water rules (derived strictly from native <c>Battle.IsNavalBattle(battle)</c>); null when unreadable or public pin.</summary>
        public bool? IsWaterBattle { get; set; }
        /// <summary>Decoded BattleTileTypeFlag terrain tags strictly for already viewer-visible arena tiles; null when unavailable or public pin.</summary>
        public List<BattleTileTerrainTagDto> VisibleTileTerrainTags { get; set; }
        /// <summary>Bombard / air-strike preview (null = not evaluated / not readable).</summary>
        public BombardPreviewDto BombardPreview { get; set; }
    }

    public sealed partial class BattleUnitDto
    {
        /// <summary>Only present on an identified unit owned by the current participant.</summary>
        public ulong? OwnBattleUnitGuid { get; set; }
        /// <summary>Only the current participant's battle vision and matching deployed row cover this position.</summary>
        public bool BattleSightOnly {get;set;}
        /// <summary>Viewer-safe stealth trait note (UnitTagAsAbility.Stealth = 27) emitted ONLY for own units or foreign units verified via Battle.DetectionMap and GetDetectedAndAliveBattleUnitAt; null when unknown.</summary>
        public bool? IsStealthUnit { get; set; }
        /// <summary>Viewer-safe embarked flag (<c>BattleUnit.IsEmbarked()</c>) emitted ONLY for own units or already-visible detected deployed units; null when unknown or undeployed (<c>IsUndeployed || TileIndex &lt; 0</c>).</summary>
        public bool? IsEmbarked { get; set; }
        /// <summary>Viewer-safe land-unit flag derived strictly from <c>Unit.UnitDefinition.SpawnType == UnitSpawnType.Land (0)</c>; null when unreadable.</summary>
        public bool? IsLandUnit { get; set; }
        public int EmpireIndex { get; set; }
        /// <summary>True strictly when this already-visible unit belongs to native Sandbox.LesserEmpire (wildlife, disjoint from MinorEmpire).</summary>
        public bool? IsWildlife { get; set; }
        public string State { get; set; }
        public int TileIndex { get; set; }
        public int Column { get; set; }
        public int Row { get; set; }
        public float? AntiAirCombatStrength { get; set; }
        // Batch 1 (P0-A): only deployed units inside the viewer's vision are emitted by the extractor.
        public bool IsVisibleToViewer { get; set; }

        // v0.6.5 (P1-6 / SRC-003): per-unit combat detail (viewer-visible units only). FixedPoint
        // engine values are carried as nullable floats; null = unknown, never -1 or re-computed client-side.
        public string DefinitionName { get; set; } = string.Empty;
        public string LocalizedName { get; set; } = string.Empty;
        public float? CombatHealthRatio { get; set; }
        public float? TotalHealth { get; set; }
        public float? AttackDamage { get; set; }

        /// <summary>Engine <c>UnitsKilled</c> (FixedPoint kill attribution); null = unknown.</summary>
        public float? UnitsKilled { get; set; }

        public bool IsDead { get; set; }
    }

    /// <summary>
    /// Engine-independent mirror of <c>Amplitude.Mercury.Data.Simulation.BattleTileTypeFlag</c>
    /// (<c>09_enums.il.txt:428-441</c>). Native bit 64 is spelled <c>Alguaes</c>.
    /// </summary>
    [System.Flags]
    public enum BattleTileTerrainFlags
    {
        None = 0,
        Regular = 1,
        River = 2,
        Forest = 4,
        City = 8,
        Ruin = 16,
        Coastal = 32,
        Algae = 64,
        Reefs = 128,
        Turbulent = 256,
        Fog = 512
    }

    /// <summary>Decoded <c>BattleTileTypeFlag</c> terrain tags for one already viewer-visible arena cell.</summary>
    public sealed class BattleTileTerrainTagDto
    {
        [NativeSentinel("Native invalid tile index sentinel (-1 = unavailable).")]
        public int TileIndex { get; set; } = -1;
        public int? RawTileTypeFlags { get; set; }
        public List<string> Tags { get; set; }
    }

    /// <summary>
    /// Pure, fail-closed explainability helpers matching <c>Battle.GetMaximumRoundCount</c> (RVA=0xB9A68)
    /// and <c>BattleTileTypeFlag</c> decoding without guessing missing state.
    /// </summary>
    public static class BattleTacticalExplainability
    {
        public const int AmbushMaxRoundCount = 3;
        public const int KnownTileTypeFlagMask = 1 | 2 | 4 | 8 | 16 | 32 | 64 | 128 | 256 | 512;
        /// <summary>
        /// Native <c>Amplitude.Mercury.Data.World.PathfindingFlags.CannotCrossHostileFortifications</c> (131072 / 0x20000).
        /// Checked in <c>Battle.CanEmpireLaunchAssault</c> for wall-climbing without siege engines/breach; NOT a naval-only flag.
        /// </summary>
        public const long CannotCrossHostileFortificationsFlagBit = 131072L;
        /// <summary>Native <c>Amplitude.Mercury.Data.Simulation.UnitSpawnType.Land</c> (None=-1, Count=4).</summary>
        public const int UnitSpawnTypeLand = 0;
        /// <summary>Native <c>Amplitude.Mercury.Data.Simulation.UnitSpawnType.Maritime</c>.</summary>
        public const int UnitSpawnTypeMaritime = 1;
        /// <summary>Native <c>Amplitude.Mercury.Data.Simulation.UnitSpawnType.Air</c>.</summary>
        public const int UnitSpawnTypeAir = 2;
        /// <summary>Native <c>Amplitude.Mercury.Data.Simulation.UnitSpawnType.Missile</c>.</summary>
        public const int UnitSpawnTypeMissile = 3;

        /// <summary>
        /// Derives whether a unit is a land unit from native <c>UnitDefinition.SpawnType</c>.
        /// Returns <c>null</c> for <c>null</c>, <c>None (-1)</c>, <c>Count (4)</c>, or any out-of-range value.
        /// </summary>
        public static bool? DeriveIsLandUnitFromSpawnType(int? spawnType)
        {
            if (!spawnType.HasValue || spawnType.Value < 0 || spawnType.Value >= 4)
                return null;
            return spawnType.Value == UnitSpawnTypeLand;
        }

        public static string ClassifyArenaConfigKind(bool? isAmbush, bool? isNavalBattle, int? visibleMaxAttackRange)
        {
            if (isAmbush == true)
                return "Ambush";
            if (isAmbush != false)
                return null;
            if (isNavalBattle == false)
                return "Ground";
            if (isNavalBattle == true)
            {
                if (!visibleMaxAttackRange.HasValue || visibleMaxAttackRange.Value < 0)
                    return null;
                return visibleMaxAttackRange.Value >= 3 ? "NavalHighRange" : "NavalLowRange";
            }
            return null;
        }

        public static List<string> DecodeTileTypeFlags(int? rawFlags)
        {
            if (!rawFlags.HasValue || rawFlags.Value < 0 || (rawFlags.Value & ~KnownTileTypeFlagMask) != 0)
                return null;

            var tags = new List<string>();
            int bits = rawFlags.Value;
            if (bits == 0)
                return tags;

            if ((bits & (int)BattleTileTerrainFlags.Regular) != 0) tags.Add("Regular");
            if ((bits & (int)BattleTileTerrainFlags.River) != 0) tags.Add("River");
            if ((bits & (int)BattleTileTerrainFlags.Forest) != 0) tags.Add("Forest");
            if ((bits & (int)BattleTileTerrainFlags.City) != 0) tags.Add("City");
            if ((bits & (int)BattleTileTerrainFlags.Ruin) != 0) tags.Add("Ruin");
            if ((bits & (int)BattleTileTerrainFlags.Coastal) != 0) tags.Add("Coastal");
            if ((bits & (int)BattleTileTerrainFlags.Algae) != 0) tags.Add("Algae");
            if ((bits & (int)BattleTileTerrainFlags.Reefs) != 0) tags.Add("Reefs");
            if ((bits & (int)BattleTileTerrainFlags.Turbulent) != 0) tags.Add("Turbulent");
            if ((bits & (int)BattleTileTerrainFlags.Fog) != 0) tags.Add("Fog");
            return tags;
        }
    }
}
