using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    public sealed class VisibleFortification
    {
        [NativeSentinel("Native invalid tile index sentinel (-1 = unavailable).")]
        public int TileIndex {get;set;}=-1;
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown/unowned).")]
        public int EmpireIndex {get;set;}=-1;
        public float? HealthRatio { get; set; }
        public string VisibleGroupRole { get; set; }
    }

    public sealed class BattleViewerTurnDto
    {
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown).")]
        public int EmpireIndex { get; set; } = -1;
        [NativeSentinel("Native invalid/non-participant turn sentinel (-1 = unavailable or ally reinforcement pin).")]
        public int CurrentTurn { get; set; } = -1;
        public string BattleState { get; set; } = string.Empty;
        public string ViewerRole { get; set; } = string.Empty;
        public bool? DeploymentReady { get; set; }
        public bool? UnstackReady { get; set; }
        public bool? ForceAIControl { get; set; }
        /// <summary>The acting empire's reinforcement deployment preference, shared across its battles.</summary>
        public bool? AutoDeploy { get; set; }
        /// <summary>Contender membership verified from the live battle, including a third party.</summary>
        public bool? OwnContenderVerified { get; set; }
        public bool? OwnConfirmationReady { get; set; }
        public string OwnGroupRole { get; set; }
        public bool? WantsToContinueSiege { get; set; }
        public bool? WantsInstantResolve { get; set; }
        public int? DeployedUnitThisRound { get; set; }
        public bool? HasAcknowledgedPhase { get; set; }
        public bool? CanRetreatNow { get; set; }
        /// <summary>Only the current participant's own ongoing naval withdrawal, if known.</summary>
        public bool? OwnRetreatInProgress { get; set; }
        public bool? CanSurrenderNow { get; set; }
        // Current participant's native validators. Missing is not a negative answer.
        public bool? CanConfirmNow { get; set; }
        public bool? CanRequestInstantResolveNow { get; set; }
        public bool? CanAcknowledgeResultNow { get; set; }
        /// <summary>Whether the native controller handles this result's acknowledgement.
        /// A missing observation, including an older replay, is distinct from false.</summary>
        public bool? NativeResultPresentationActive { get; set; }
        public bool? CanSetAiControlNow { get; set; }
        public bool? CanSetAutoDeployNow { get; set; }
        public bool? CanContinueSiegeNow { get; set; }
        public bool? CanAbandonSiegeNow { get; set; }
        public decimal? OwnWarSupportWonByUnitsExact { get; set; }
        public decimal? OwnWarSupportLossByUnitsExact { get; set; }
        public string OwnGroupModifiers { get; set; } = string.Empty;
        public int? ConfirmationTimeLimitSeconds { get; set; }
        public int? ConfirmationElapsedSeconds { get; set; }
        /// <summary>True when the host reserves active tactical decisions for this seat.</summary>
        public bool PlayerControlEnabled { get; set; }
        public bool RequireManualBattles {get;set;}
        /// <summary>Intersection of the actual battle arena with the current player's line of sight.</summary>
        public List<int> VisibleArenaTiles { get; set; }
        /// <summary>Live-visible native arena edges. No reachability, occupancy or admission claim.</summary>
        public List<int> VisibleReinforcementEdges { get; set; }
        /// <summary>Extra cursor positions positively reported by the participant's tactical sight.
        /// They grant no world visibility, terrain updates or right to look up an opponent.</summary>
        public List<int> BattleSightOnly { get; set; } = new List<int>();
        /// <summary>Capture points on currently visible strategic cells inside this arena.</summary>
        public List<BattleCapturePointDto> VisibleCapturePoints { get; set; } = new List<BattleCapturePointDto>();
        /// <summary>Participant-only objectives on BattleSightOnly cells. Null when the
        /// native sight or point list is unavailable. Never authorizes a world lookup.</summary>
        public List<BattleCapturePointDto> BattleSightCapturePoints { get; set; }
        public List<ReserveQueue> OwnReserves {get;set;}=new List<ReserveQueue>();
        /// <summary>True for a complete own queue roster, false for a partial read, null when unavailable.</summary>
        public bool? OwnReserveQueuesComplete {get;set;}
        public List<VisibleFortification> VisibleFortifications {get;set;}=new List<VisibleFortification>();
        public List<int> ViewerDeploymentTiles { get; set; }
    }

    /// <summary>Engine report facts, independent of command policy. Null means no verified observation.</summary>
    public sealed class BattleViewerUnitTurnDto
    {
        public int? LandSpeed { get; set; }
        public int? NavalSpeed { get; set; }
        public float? MovementRatio { get; set; }
        public float? AttackRange { get; set; }
        public float? VisionRange { get; set; }
        public bool? IsTurnFinished { get; set; }
        /// <summary>Explicit UnitEndTurn rows retained for this own battle unit. Null if unavailable.</summary>
        public int? EndUnitOrderCount {get;set;}
        /// <summary>Own completed attack actions retained in this battle report, split by native action type.</summary>
        public int? AttackCount {get;set;}
        public int? MoveAttackCount {get;set;}
        public bool? IsImmobile { get; set; }
        public bool? IsDeployedAndIdle { get; set; }
        public float? BaseStrength { get; set; }
        public decimal? BaseStrengthExact { get; set; }
        public float? DamageResistance { get; set; }
        public float? VeterancyLevel { get; set; }
        public bool? IgnoreLineOfSight { get; set; }
        public bool? IsBreachUnit { get; set; }
        public bool? CannotAttackUnits { get; set; }
        /// <summary>Own live battle layer, never the simulation's hypothetical preview layer.</summary>
        public EngineFlags OwnRoundActions { get; set; }
    }

    /// <summary>
    /// v0.6.5 (P1-6 / SRC-002..004): viewer-safe battle report attached to
    /// <see cref="BattleCompleteState.Report"/> (null when no report is readable). Sources are the
    /// read-only viewer-side battle structures (<c>Interop.BattleReport</c> /
    /// <c>BattleReportUnitInfo</c> / <c>BattleExternalSupport</c>); only a battle the viewer
    /// participates in or can currently see may carry a report, and a report row is emitted only for
    /// a viewer-visible unit/army (fogged or stealthed rows are dropped entirely, never counted).
    /// Missing measurements are null. Participant, tile and pool indices retain their native invalid markers.
    /// Nothing is fabricated client-side (no combat math, no AI-only forecast).
    /// </summary>
    public sealed class BattleReportDto
    {
        /// <summary>True when the engine battle report was readable for this battle.</summary>
        public bool Available { get; set; }

        /// <summary>Engine BattleReport.MaximumRoundPerTurn, null if unavailable.</summary>
        public int? MaximumRoundPerTurn { get; set; }

        /// <summary>Native round index captured with this report. Null when the round cannot be established.</summary>
        public int? RoundCount { get; set; }

        /// <summary>Engine <c>WaitingForThirdPartyReinforcement</c> (human "waiting for reinforcement" hint).</summary>
        public bool? WaitingForThirdPartyReinforcement { get; set; }

        public bool? CanHumanInstantResolve { get; set; }
        public bool? IsAmbush { get; set; }

        /// <summary>Engine <c>SimulationBattleState</c> name; empty = unknown.</summary>
        public string SimulationBattleState { get; set; } = string.Empty;

        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown).")]
        public int AttackerEmpireIndex { get; set; } = -1;
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown).")]
        public int DefenderEmpireIndex { get; set; } = -1;
        [NativeSentinel("Native invalid tile index sentinel (-1 = unavailable).")]
        public int AttackerTileIndex { get; set; } = -1;
        [NativeSentinel("Native invalid tile index sentinel (-1 = unavailable).")]
        public int DefenderTileIndex { get; set; } = -1;

        /// <summary>Legacy recordings only. The game pool slot is private.</summary>
        public int? SiegeInfoIndex { get; set; }

        /// <summary>Global engine action count. Withheld from player snapshots.</summary>
        public int? BattleActionCount { get; set; }

        /// <summary>EndEmpireRound entries for this participant only. Includes engine-driven ends.</summary>
        public int? OwnEndRoundCount { get; set; }

        /// <summary>Attacker group summary; null = unknown / no report.</summary>
        public BattleReportGroupDto Attacker { get; set; }

        /// <summary>Defender group summary; null = unknown / no report.</summary>
        public BattleReportGroupDto Defender { get; set; }

        /// <summary>Per-unit report rows (viewer-visible units only); empty = none / not extracted.</summary>
        public List<BattleReportUnitDto> Units { get; set; } = new List<BattleReportUnitDto>();

        /// <summary>True only after both of this participant's native support lists were read in full.</summary>
        public bool? SupportRosterAvailable { get; set; }
        public bool? SupportRosterComplete { get; set; }

        /// <summary>Own formations listed by the human battle support panel. Target eligibility is separate.</summary>
        public List<BattleExternalSupportDto> ExternalSupports { get; set; } = new List<BattleExternalSupportDto>();

        /// <summary>Provenance / FoW degradation notes (never failures).</summary>
        public List<string> Warnings { get; set; } = new List<string>();
    }

    /// <summary>
    /// v0.6.5 (P1-6 / SRC-002): one battle side summary (engine <c>BattleReportGroupInfo</c>).
    /// Third-party reinforcement empire indexes come from the same structure; only empires the viewer
    /// may know about are emitted (hidden third parties are dropped, never counted).
    /// </summary>
    public sealed class BattleReportGroupDto
    {
        /// <summary>Attacker | Defender | "" (unknown) (engine <c>BattleGroupRoleType</c> name).</summary>
        public string Role { get; set; } = string.Empty;

        /// <summary>Engine <c>LeaderEmpireIndex</c>; -1 = unknown.</summary>
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown).")]
        public int LeaderEmpireIndex { get; set; } = -1;

        /// <summary>True strictly when verified against native Sandbox.LesserEmpire.Index (wildlife, disjoint from MinorEmpire).</summary>
        public bool? LeaderIsWildlife { get; set; }

        /// <summary>Engine <c>ArmyGuid</c>; 0 = unknown.</summary>
        public ulong ArmyGuid { get; set; }

        /// <summary>Empire indexes declared as potential third-party reinforcements; empty = none/unknown.</summary>
        public List<int> ThirdPartyReinforcementEmpireIndexes { get; set; } = new List<int>();
    }

    /// <summary>
    /// v0.6.5 (P1-6 / SRC-003): one per-unit battle report row (engine
    /// <c>BattleReportUnitInfo</c>). HealthRatio / AttackDamage / UnitsKilled / CombatStrength are the
    /// engine FixedPoint values. Missing readings stay null. Only viewer-visible units are
    /// emitted by the extractor.
    /// </summary>
    public sealed class BattleReportUnitDto
    {
        // A verified contact in this observer's current round. Never an enemy GUID.
        public string VisibleGroupRole { get; set; }
        /// <summary>Own full report rows only. When null, the legacy CanMove/CanAttack flags are unknown.</summary>
        public BattleViewerUnitTurnDto ViewerTurn { get; set; }

        /// <summary>Engine <c>BattleUnitGuid</c>; 0 = unknown.</summary>
        public ulong BattleUnitGuid { get; set; }

        /// <summary>Engine <c>UnitGuid</c>; 0 = unknown.</summary>
        public ulong UnitGuid { get; set; }

        /// <summary>Engine <c>ArmyGuid</c>; 0 = unknown.</summary>
        public ulong ArmyGuid { get; set; }

        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown).")]
        public int EmpireIndex { get; set; } = -1;

        /// <summary>True strictly when this already-visible unit belongs to native Sandbox.LesserEmpire (wildlife, disjoint from MinorEmpire).</summary>
        public bool? IsWildlife { get; set; }

        /// <summary>Engine <c>UnitDefinitionName</c>; empty = unknown.</summary>
        public string DefinitionName { get; set; } = string.Empty;

        /// <summary>Localized unit name; empty = unknown / not resolved.</summary>
        public string LocalizedName { get; set; } = string.Empty;

        /// <summary>Native <c>UnitDefinition.UnitClassName</c> (e.g. HeavyCavalry, Gunner, Ranged, Siege); null when unknown.</summary>
        public string UnitClassName { get; set; }

        /// <summary>Engine <c>BattleEntityDefinitionName</c> (in-battle entity, e.g. siege engine); empty = none/unknown.</summary>
        public string BattleEntityDefinitionName { get; set; } = string.Empty;

        /// <summary>Engine <c>BattleUnitState</c> name; empty = unknown.</summary>
        public string BattleUnitState { get; set; } = string.Empty;

        [NativeSentinel("Native invalid tile index sentinel (-1 = unavailable).")]
        public int TileIndex { get; set; } = -1;
        [NativeSentinel("Native invalid hex column sentinel (-1 = unavailable).")]
        public int Column { get; set; } = -1;
        [NativeSentinel("Native invalid hex row sentinel (-1 = unavailable).")]
        public int Row { get; set; } = -1;

        public float? CombatStrength { get; set; }
        public decimal? CombatStrengthExact { get; set; }
        public float? HealthMax { get; set; }
        public float? HealthRatio { get; set; }
        public float? AttackDamage { get; set; }

        /// <summary>Engine UnitsKilled can be fractional. Null means the reading was unavailable.</summary>
        public float? UnitsKilled { get; set; }

        // IsDead and IsUndeployed are required membership states on every emitted row.
        public bool IsDead { get; set; }
        public bool? CanMove { get; set; }
        public bool? CanAttack { get; set; }
        public bool? IsRangedUnit { get; set; }
        public bool IsUndeployed { get; set; }
        public bool? IsFortified { get; set; }
        public bool? AtSea { get; set; }
        public bool? IsStealth { get; set; }
        /// <summary>Viewer-safe embarked flag (<c>BattleUnit.IsEmbarked()</c>) emitted ONLY for own units or already-visible detected deployed units; null when unreadable or undeployed (<c>IsUndeployed || TileIndex &lt; 0</c>).</summary>
        public bool? IsEmbarked { get; set; }
        /// <summary>Viewer-safe land-unit flag derived strictly from <c>Unit.UnitDefinition.SpawnType == UnitSpawnType.Land (0)</c>; null when unreadable.</summary>
        public bool? IsLandUnit { get; set; }

        /// <summary>True only when the extractor proved this row is inside the viewer's vision.</summary>
        public bool IsVisibleToViewer { get; set; }
    }

    /// <summary>
    /// v0.6.5 (P1-6 / SRC-002): one external support army (engine <c>BattleExternalSupport</c>:
    /// bombard / air / missile support) of a battle the viewer can see. Only viewer-visible support
    /// armies are emitted; unresolved/hidden ones are dropped (never a bare count).
    /// </summary>
    public sealed class BattleExternalSupportDto
    {
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown).")]
        public int EmpireIndex { get; set; } = -1;

        /// <summary>Engine <c>EntityGuid</c>; 0 = unknown.</summary>
        public ulong EntityGuid { get; set; }

        /// <summary>Engine <c>EntityName</c>; empty = unknown.</summary>
        public string EntityName { get; set; } = string.Empty;

        [NativeSentinel("Native invalid tile index sentinel (-1 = unavailable).")]
        public int TileIndex { get; set; } = -1;

        /// <summary>Engine unit count. Null when the formation cannot be verified.</summary>
        public int? UnitCount { get; set; }

        public float? CombatStrength { get; set; }
        public decimal? CombatStrengthExact { get; set; }
        public float? HealthRatio { get; set; }

        /// <summary>Engine <c>DamageActionType</c> name (Bombard | AirStrike | MissileStrike | ...); empty = unknown.</summary>
        public string SupportType { get; set; } = string.Empty;

        public float? AttackRange { get; set; }
        /// <summary>Ground or air roster that supplied this row, independent of its native action type.</summary>
        public bool IsSquadron { get; set; }

        /// <summary>Engine <c>LockedByBattle</c>.</summary>
        public bool? LockedByBattle { get; set; }

        /// <summary>True only when the extractor proved this support army is inside the viewer's vision.</summary>
        public bool IsVisibleToViewer { get; set; }
    }

    /// <summary>
    /// v0.6.5 (P1-6 / SRC-002): one potential battle reinforcement row attached to
    /// <see cref="BattleCompleteState.Reinforcements"/>. Sources: AI battle brain reinforcements
    /// (<c>ArmyGuid</c> / <c>EmpireIndex</c> / <c>DestinationTileIndex</c>) plus battle group
    /// third-party declarations. Only the viewer's own confirmed roster is eligible.
    /// A destination is included only while the viewer can see its tile.
    /// </summary>
    public sealed class BattleReinforcementDto
    {
        /// <summary>Reinforcing army GUID; 0 = unknown.</summary>
        public ulong ArmyGuid { get; set; }

        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown).")]
        public int EmpireIndex { get; set; } = -1;

        /// <summary>Current army tile index; -1 = unknown / hidden.</summary>
        [NativeSentinel("Native invalid tile index sentinel (-1 = unknown/hidden).")]
        public int TileIndex { get; set; } = -1;

        /// <summary>Engine <c>DestinationTileIndex</c> the army is moving to; -1 = unknown.</summary>
        [NativeSentinel("Native invalid destination tile index sentinel (-1 = unknown/hidden).")]
        public int DestinationTileIndex { get; set; } = -1;

        /// <summary>Native geometric hex distance from this own army to the current visible
        /// battle marker. Unknown without both observations. Distinct from movement or admission.</summary>
        public int? DistanceToBattle { get; set; }

        /// <summary>True only when the engine reports this army can still join the battle.</summary>
        public bool? CanJoin { get; set; }
        // Only for a fresh own candidate. Missing engine reads do not imply either success or rejection.
        public bool OwnCandidate { get; set; }
        public bool? CanJoinHere { get; set; }
        /// <summary>Native refusal read only for this own army at its current visible position.</summary>
        public EngineFlags DirectJoinFailure { get; set; }
        /// <summary>SandboxFrame when ValidateOrderJoinBattle (CanJoin/CanJoinHere) was captured.</summary>
        public int? OrderCheckFrame { get; set; }
        /// <summary>Separate GetBattleReinforcementFailureFlag/RequestJoinBattleAvailability verdict at own TileIndex. Null when unavailable or OccupiedPosition unexplained.</summary>
        public bool? PositionJoinAllowed { get; set; }
        /// <summary>Public refusal from GetBattleReinforcementFailureFlag at own TileIndex (never unexplained OccupiedPosition).</summary>
        public EngineFlags PositionJoinFailure { get; set; }
        /// <summary>SandboxFrame when PositionJoinAllowed/PositionJoinFailure was captured (never backfilled).</summary>
        public int? PositionJoinCheckFrame { get; set; }
        public bool? CanJoinAtDestination { get; set; }

        /// <summary>True when this army belongs to a declared third party (not attacker/defender).</summary>
        public bool IsThirdParty { get; set; }

        /// <summary>Attacker | Defender | ThirdParty | "" (unknown).</summary>
        public string Role { get; set; } = string.Empty;

        /// <summary>True only when the extractor proved this army is inside the viewer's vision.</summary>
        public bool IsVisibleToViewer { get; set; }
    }

    /// <summary>
    /// A native RequestBombardPreview response for a specific player's own formation, units
    /// and observed target. Read through StrikeAnswer after an explicit selection. Ordinary
    /// snapshots have no cursor selection and keep BattleCompleteState.BombardPreview null.
    /// A failed request can carry the two verified native masks without any damage estimates.
    /// </summary>
    public sealed class BombardPreviewDto
    {
        /// <summary>True when the engine preview was readable.</summary>
        public bool Available { get; set; }

        /// <summary>True when the native request completed and both engine failure masks were zero.</summary>
        public bool IsValid { get; set; }

        /// <summary>Engine <c>DamageActionType</c> name; empty = unknown.</summary>
        public string DamageActionType { get; set; } = string.Empty;

        /// <summary>Engine <c>ArmyActionFailureFlags</c> names; empty = none/unknown.</summary>
        public string FailureFlags {get;set;}
        public List<EngineFlags> FailureMasks {get;set;}
        public decimal? AttackerMinimumAttackRange {get;set;}
        public bool? TargetingABattle {get;set;}

        public int? AttackerEmpireIndex {get;set;}
        public int? DefenderEmpireIndex {get;set;}

        /// <summary>Previewed center tile; -1 when unavailable (native sentinel retained for wire compatibility).</summary>
        [NativeSentinel("Native invalid center tile index sentinel (-1 = unavailable).")]
        public int CenterTileIndex { get; set; } = -1;

        public decimal? AttackerCombatStrength {get;set;}
        public int? AttackerInvolvedUnitCount {get;set;}
        /// <summary>Withheld. This aggregate can include concealed patrols and invisible units.</summary>
        public decimal? AntiAirDefenderCombatStrength {get;set;}

        /// <summary>Per-target preview rows; empty = none / not extracted.</summary>
        public List<BombardResultDto> Results { get; set; } = new List<BombardResultDto>();

        /// <summary>Withheld. The native request merges sources at a tile without their identities.
        /// An empty list cannot establish the absence of interception.</summary>
        public List<BombardAntiAirSourceDto> AntiAirSources { get; set; } = new List<BombardAntiAirSourceDto>();

        /// <summary>Provenance / FoW degradation notes (never failures).</summary>
        public List<string> Warnings { get; set; } = new List<string>();
    }

    /// <summary>
    /// v0.6.5 (P1-6 / SRC-004): one bombard preview target row (engine
    /// <c>RequestBombardPreview.BombardResultPreview</c>). Damage fields are engine damage
    /// min/max values; null when unavailable. Only viewer-visible targets are emitted.
    /// </summary>
    public sealed class BombardResultDto
    {
        /// <summary>Target entity GUID; null when the player has no visibility of this identifier.</summary>
        public ulong? EntityGuid { get; set; }

        /// <summary>Engine <c>BombardTargetEntityType</c> name; empty = unknown.</summary>
        public string TargetEntityType { get; set; } = string.Empty;

        /// <summary>Engine EntityNameInfo label of an independently observed formation.
        /// Empty when the identifier or the label cannot be verified in the player's view.</summary>
        public string EntityName { get; set; } = string.Empty;

        /// <summary>Engine <c>ConstructibleDefinitionName</c> (district being hit); empty = none/unknown.</summary>
        public string ConstructibleDefinitionName { get; set; } = string.Empty;

        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown).")]
        public int EmpireIndex { get; set; } = -1;
        [NativeSentinel("Native invalid tile index sentinel (-1 = unavailable).")]
        public int TileIndex { get; set; } = -1;

        public decimal? CombatStrength {get;set;}
        public bool? HasFortification { get; set; }
        public decimal? HealthRatio {get;set;}
        public decimal? FortificationRatio {get;set;}
        public decimal? HealthHitpoints {get;set;}
        public decimal? FortificationHitpoints {get;set;}
        public decimal? TotalHitPoints {get;set;}
        public decimal? HealthDamageMinimum {get;set;}
        public decimal? HealthDamageMaximum {get;set;}
        public decimal? FortificationDamageMinimum {get;set;}
        public decimal? FortificationDamageMaximum {get;set;}
    }

    /// <summary>
    /// v0.6.5 (P1-6 / SRC-004): one anti-air defender source of a bombard preview
    /// (engine <c>RequestBombardPreview.AntiAirDefenderSource</c>).
    /// </summary>
    public sealed class BombardAntiAirSourceDto
    {
        [NativeSentinel("Native invalid tile index sentinel (-1 = unavailable).")]
        public int TileIndex { get; set; } = -1;

        /// <summary>Engine <c>AntiAirCombatStrength</c>; null when unavailable.</summary>
        public decimal? AntiAirCombatStrength {get;set;}
    }
}
