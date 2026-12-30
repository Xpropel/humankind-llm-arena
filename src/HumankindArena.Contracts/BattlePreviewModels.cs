using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    /// <summary>
    /// Batch 2 (P0-B): request body for the read-only battle preview endpoint
    /// (<c>POST /api/v1/empires/{empireIndex}/battle-preview</c>).
    /// Select a visible army, district, city center or tile. Generic target handles
    /// identify only a visible army or district. An optional player path supplies
    /// the approach position for a movement preview.
    /// </summary>
    public sealed class BattlePreviewRequestDto
    {
        /// <summary>Bound by the orchestrator from this player's snapshot, never supplied by the model.</summary>
        public string ExpectedGameId { get; set; } = string.Empty;
        public string ExpectedLoadId {get;set;}
        public RouteOptions Approach {get;set;}
        [NativeSentinel("Native unset turn expectation sentinel (-1 = not provided).")]
        public int ExpectedTurn { get; set; } = -1;

        /// <summary>Viewer-owned attacking army GUID.</summary>
        public ulong ArmyGuid { get; set; }

        /// <summary>Optional visible hostile army GUID (defender = army).</summary>
        public ulong TargetArmyGuid { get; set; }

        /// <summary>Optional visible hostile district / main-borough GUID (defender = district).</summary>
        public ulong TargetDistrictGuid { get; set; }
        /// <summary>A currently visible city center. Only this selector resolves a main borough.</summary>
        public ulong TargetSettlementGuid { get; set; }

        /// <summary>Optional target tile index (-1 = not provided). Resolved by the Bridge into a district.</summary>
        [NativeSentinel("Native unset target tile index sentinel (-1 = not provided).")]
        public int TargetTileIndex { get; set; } = -1;

        /// <summary>
        /// Optional generic target GUID fallback: foreign army GUID or district / settlement GUID.
        /// Kept for callers that cannot know the target kind up-front (mirrors the recon request shape).
        /// </summary>
        public ulong TargetGuid { get; set; }

        /// <summary>
        /// Compatibility flag only. The bridge never exposes AI-only instantaneous predictions.
        /// </summary>
        public bool IncludeInstantForecast { get; set; }
    }

    public enum FieldApproachStatus
    {
        Unknown = 0, // Older bridge, incomplete visibility, or pathfinder unavailable.
        PathFound = 1,
        NoPath = 2,
        DirectOnly = 3 // City or district. No field approach order is attempted.
    }

    /// <summary>Request status, engine verdict and viewer-safe data are separate.
    /// An unavailable preview has no engine verdict and no hidden participants.</summary>
    public sealed class BattlePreviewDto
    {
        public string LoadId { get; set; }
        public int? ResultFrame { get; set; }
        public string RequestStatus { get; set; }
        public bool? EngineValid { get; set; }
        /// <summary>Read-only ValidateOrderCreateBattle at the selected army's real position.
        /// Not a receipt, nor an estimate for a routed approach. Null if the query cannot be bound.</summary>
        public bool? DirectOrderAllowed { get; set; }
        /// <summary>Native checks at the real origin. The diplomatic check only runs after a
        /// successful ValidateBattleCreation with both visible participants still bound.</summary>
        public bool? BattleCreationAllowed {get;set;}
        public bool? AttackDiplomaticAbility {get;set;}
        public bool? IsFinished { get; set; }
        public int? AttackerPositionTileIndex { get; set; }
        public string PathResultStatus { get; set; }
        /// <summary>Effective native options for this fully visible approach. Unavailable for a direct preview.</summary>
        public RouteOptions EffectiveApproach { get; set; }
        public List<BattlePreviewArmyRefDto> LockedArmies { get; set; }
        public string TargetSelector { get; set; }
        /// <summary>Bridge-side request completion (ticket / sandbox / FoW gating).</summary>
        public bool Succeeded { get; set; }

        /// <summary>Engine <c>RequestBattlePreview.IsValid</c> (battle-combination check passed).</summary>
        public bool IsValid { get; set; }

        /// <summary>
        /// Separate from IsValid. A read-only check of the approach path used after a rejected
        /// direct field attack. It cannot establish whether OrderCreateBattle will be accepted.
        /// </summary>
        public FieldApproachStatus ApproachStatus { get; set; }

        /// <summary>
        /// Machine-readable unavailability reason. Known values: "" (none), "NeedAdjacentFirst",
        /// "UnderFog", "NotVisible", "NotOwnArmy", "InvalidTarget", "TimedOut", "SandboxUnavailable",
        /// plus the v0.6.5 (P0-4) preflight subdivisions "NotAdjacent", "WaterLandMismatch",
        /// "EmbarkedTarget", "StandingDistrict", "NotAtWar", "LockedArmy".
        /// </summary>
        public string UnavailableReason { get; set; } = string.Empty;

        /// <summary>Human-readable message (never a fabricated success).</summary>
        public string Message { get; set; } = string.Empty;

        /// <summary>SR-20 (D12): independent direct-engagement preview status
        /// ("Confirmed" | "NotAdjacent" | "EngineInvalid" | "Finished" | "NotVisible" | "Unavailable" | "Stale" | "Incomplete").</summary>
        public string DirectPreviewStatus { get; set; }

        /// <summary>SR-20 (D12): independent approach-route preview status
        /// ("Omitted" | "Confirmed" | "Fail" | "UnderFog" | "NotVisible" | "Unavailable" | "Stale" | "TimedOut" | "Busy" | "PenultimateMismatch").</summary>
        public string ApproachPreviewStatus { get; set; }

        /// <summary>SR-20 (D12): read-only direct RequestBattlePreview verdict captured when approach routing failed
        /// on a currently visible target, leaving top-level EngineValid/IsFinished null for BattleApproachFeedback parity.</summary>
        public bool? DirectEngineValid { get; set; }
        public bool? DirectIsFinished { get; set; }
        public string DirectPreviewMessage { get; set; }
        public string ApproachFailureReason { get; set; }
        public string ApproachFailureMessage { get; set; }

        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown).")]
        public int ViewerEmpireIndex { get; set; } = -1;
        public string GameId { get; set; } = string.Empty;
        [NativeSentinel("Native invalid turn sentinel (-1 = unknown).")]
        public int Turn { get; set; } = -1;

        /// <summary>Visible portion of the player's own deployment area, null when unreadable.</summary>
        public List<int> ViewerDeploymentTiles { get; set; }
        public ulong AttackerArmyGuid { get; set; }
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown).")]
        public int AttackerEmpireIndex { get; set; } = -1;
        public ulong DefenderGuid { get; set; }

        /// <summary>City ID only when its center is in current vision. Never inferred from a visible outer hex.</summary>
        public ulong? DefenderSettlementGuid { get; set; }
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown).")]
        public int DefenderEmpireIndex { get; set; } = -1;

        /// <summary>Army | District | MainBorough | Settlement | "" (unknown).</summary>
        public string DefenderKind { get; set; } = string.Empty;

        /// <summary>Attacker position used for the request (tile index; -1 unknown).</summary>
        [NativeSentinel("Native invalid tile index sentinel (-1 = unknown).")]
        public int AttackerTileIndex { get; set; } = -1;

        [NativeSentinel("Native invalid tile index sentinel (-1 = unknown).")]
        public int BattleTileIndex { get; set; } = -1;
        [NativeSentinel("Native invalid hex column sentinel (-1 = unknown).")]
        public int BattleColumn { get; set; } = -1;
        [NativeSentinel("Native invalid hex row sentinel (-1 = unknown).")]
        public int BattleRow { get; set; } = -1;

        /// <summary>True only when the attacker tile and target tile are engine-adjacent (v1 requirement).</summary>
        public bool? AttackerIsAdjacent { get; set; }

        /// <summary>Attacker group; null when <see cref="IsValid"/> is false (no half-initialized data).</summary>
        public BattleGroupPreviewDto Attacker { get; set; }

        /// <summary>Defender group; null when <see cref="IsValid"/> is false.</summary>
        public BattleGroupPreviewDto Defender { get; set; }

        /// <summary>
        /// Neutral reinforcement summary (both sides, viewer-ordered, deduplicated). Only armies the viewer
        /// may see are emitted; unresolved third-party armies are dropped entirely (never a bare count).
        /// </summary>
        public List<BattlePreviewArmyRefDto> Reinforcements { get; set; } = new List<BattlePreviewArmyRefDto>();

        /// <summary>Capture points restricted to tiles inside the viewer's vision.</summary>
        public List<BattleCapturePointDto> CapturePoints { get; set; } = new List<BattleCapturePointDto>();

        /// <summary>Engine battle-area tiles filtered to the viewer's explored/visible tiles (cap by Bridge).</summary>
        public List<int> BattleAreaTileIndices { get; set; } = new List<int>();

        /// <summary>Total unique arena hexes reported by native <c>RequestBattleArea</c>; null when unavailable.</summary>
        public int? BattleAreaTileCount { get; set; }

        /// <summary>Unique <c>RequestBattleArea</c> hexes explored by the viewer; null when unavailable.</summary>
        public int? BattleAreaExploredTileCount { get; set; }

        /// <summary>Viewer-explored attacker deployment hex count from native <c>RequestBattleArea</c>; null when unavailable.</summary>
        public int? AttackerDeploymentTileCount { get; set; }

        /// <summary>Viewer-explored defender deployment hex count from native <c>RequestBattleArea</c>; null when unavailable.</summary>
        public int? DefenderDeploymentTileCount { get; set; }

        /// <summary>FoW-safe terrain and elevation summary strictly over viewer-explored battle-area hexes; null when unavailable.</summary>
        public string BattleAreaTerrainSummary { get; set; }

        /// <summary>
        /// Combat-strength modifiers / breakdown lines. v1: empty unless a viewer-safe engine breakdown
        /// is available; never compute client-side (the engine <c>BattleGroupPreview</c> has no breakdown).
        /// </summary>
        public List<BattlePreviewModifierDto> Modifiers { get; set; } = new List<BattlePreviewModifierDto>();

        public List<string> Warnings { get; set; } = new List<string>();

        /// <summary>Echo of the request flag.</summary>
        public bool IncludeInstantForecast { get; set; }

        /// <summary>
        /// Reserved for compatibility. Always null in the player-facing bridge.
        /// </summary>
        public BattleInstantForecastDto InstantForecast { get; set; }
    }

    /// <summary>
    /// Batch 2 (P0-B): one side of the battle preview (mirrors <c>Interop.BattleGroupPreview</c>
    /// viewer-safe fields). Unknown readings remain null.
    /// </summary>
    public sealed class BattleGroupPreviewDto
    {
        /// <summary>Attacker | Defender | "" (unknown).</summary>
        public string Role { get; set; } = string.Empty;

        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown).")]
        public int EmpireIndex { get; set; } = -1;

        public float? MainCombatStrength { get; set; }
        public decimal? MainCombatStrengthExact { get; set; }
        // Archive compatibility only. Native aggregate strength includes unseen formations.
        public float? ReinforcementCombatStrength { get; set; }

        /// <summary>Engine army-info index (-1 = unknown); implementation detail of the engine snapshot.</summary>
        public int? MainArmyInfoIndex { get; set; }

        /// <summary>Engine army-info indexes of reinforcements (-1 entries are never emitted).</summary>
        public List<int> ReinforcementArmyInfoIndexes { get; set; } = new List<int>();

        /// <summary>
        /// Engine army-info indexes of potential third-party joiners. Only resolvable + viewer-visible
        /// armies are listed; unresolved entries are dropped to avoid leaking hidden armies.
        /// </summary>
        public List<int> PotentialThirdPartyArmyInfoIndexes { get; set; } = new List<int>();

        /// <summary>Resolved, viewer-visible reinforcement armies (guid / empire / tile / strength).</summary>
        public List<BattlePreviewArmyRefDto> ReinforcementArmies { get; set; } = new List<BattlePreviewArmyRefDto>();

        /// <summary>Resolved, viewer-visible potential third-party armies.</summary>
        public List<BattlePreviewArmyRefDto> PotentialThirdPartyArmies { get; set; } = new List<BattlePreviewArmyRefDto>();

        /// <summary>Per-unit preview entries of this group (already FoW-filtered by the Bridge).</summary>
        public List<BattlePreviewUnitDto> Units { get; set; } = new List<BattlePreviewUnitDto>();

        /// <summary>Visible unit count, or null for an unavailable roster.</summary>
        public int? UnitCount { get; set; }
    }

    /// <summary>
    /// Batch 2 (P0-B): a resolved battle participant army reference (reinforcement / third-party).
    /// Only armies visible to the viewer are ever emitted.
    /// </summary>
    public sealed class BattlePreviewArmyRefDto
    {
        public ulong ArmyGuid { get; set; }
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown).")]
        public int EmpireIndex { get; set; } = -1;

        /// <summary>Attacker | Defender | Reinforcement | ThirdParty | "" (unknown).</summary>
        public string Role { get; set; } = string.Empty;

        [NativeSentinel("Native invalid tile index sentinel (-1 = unknown).")]
        public int TileIndex { get; set; } = -1;
        [NativeSentinel("Native invalid hex column sentinel (-1 = unknown).")]
        public int Column { get; set; } = -1;
        [NativeSentinel("Native invalid hex row sentinel (-1 = unknown).")]
        public int Row { get; set; } = -1;
        public float? CombatStrength { get; set; }
        public decimal? CombatStrengthExact { get; set; }
        public int? UnitCount { get; set; }
        public bool IsVisibleToViewer { get; set; }
    }

    /// <summary>
    /// Batch 2 (P0-B): one unit in the pre-battle preview (mirrors <c>Interop.BattlePreviewUnitInfo</c>
    /// viewer-safe fields). Foreign units are only emitted when visible and not invisible/stealthed.
    /// </summary>
    public sealed class BattlePreviewUnitDto
    {
        /// <summary>The native siege preview emitted both GUIDs as zero for a militia unit.
        /// Its projected deployment position may be concealed independently.</summary>
        public bool? IsSettlementMilitia { get; set; }
        /// <summary>Attacker | Defender | "" (unknown).</summary>
        public string GroupRole { get; set; } = string.Empty;

        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown).")]
        public int EmpireIndex { get; set; } = -1;
        public ulong ArmyGuid { get; set; }
        public ulong? UnitGuid { get; set; }
        public string UnitDefinitionName { get; set; } = string.Empty;
        public string LocalizedName { get; set; } = string.Empty;
        public string VisualAffinityName { get; set; } = string.Empty;
        public string NavalTransportDefinitionName { get; set; } = string.Empty;
        [NativeSentinel("Native invalid tile index sentinel (-1 = unknown).")]
        public int TileIndex { get; set; } = -1;
        [NativeSentinel("Native invalid hex column sentinel (-1 = unknown).")]
        public int Column { get; set; } = -1;
        [NativeSentinel("Native invalid hex row sentinel (-1 = unknown).")]
        public int Row { get; set; } = -1;
        public float? HealthMax { get; set; }
        public float? HealthRatio { get; set; }
        public float? CombatStrength { get; set; }
        public decimal? CombatStrengthExact { get; set; }
        public bool IsVisibleToViewer { get; set; }
    }

    /// <summary>
    /// Batch 2 (P0-B): one battle capture point (mirrors <c>Interop.BattleCapturePoint</c>).
    /// Only capture points on viewer-visible tiles are emitted.
    /// </summary>
    public sealed class BattleCapturePointDto
    {
        [NativeSentinel("Native invalid tile index sentinel (-1 = unknown).")]
        public int TileIndex { get; set; } = -1;
        [NativeSentinel("Native invalid hex column sentinel (-1 = unknown).")]
        public int Column { get; set; } = -1;
        [NativeSentinel("Native invalid hex row sentinel (-1 = unknown).")]
        public int Row { get; set; } = -1;
        [NativeSentinel("Native invalid empire index sentinel (-1 = neutral/unknown).")]
        public int OwnerEmpireIndex { get; set; } = -1;

        /// <summary>Attacker | Defender | Neutral | "" (unknown) (engine <c>BattleGroupRoleType</c>).</summary>
        public string OwnerGroup { get; set; } = string.Empty;

        public ulong? OriginatorGuid { get; set; }
        public int? OriginatorEmpireIndex { get; set; }
        public bool IsVisibleToViewer { get; set; }
    }

    /// <summary>
    /// Batch 2 (P0-B): one combat-strength modifier line of the preview. v1 leaves the list empty:
    /// the engine <c>BattleGroupPreview</c> does not carry a modifier breakdown and client-side
    /// estimation is forbidden by the arena's fairness rules.
    /// </summary>
    public sealed class BattlePreviewModifierDto
    {
        /// <summary>Human-readable label (e.g. "Fortification").</summary>
        public string Label { get; set; } = string.Empty;

        /// <summary>Signed combat-strength modifier. A real -1 is distinct from a missing value.</summary>
        public float? Value { get; set; }

        /// <summary>Attacker | Defender | "" (unknown).</summary>
        public string GroupRole { get; set; } = string.Empty;

        /// <summary>Provenance tag (e.g. "EngineBreakdown" / "Unknown"). Empty = unknown.</summary>
        public string Source { get; set; } = string.Empty;
    }

    /// <summary>
    /// Reserved for decoding old files. Human previews never request AI-only
    /// predictions and reject any forecast supplied to a player endpoint.
    /// </summary>
    public sealed class BattleInstantForecastDto
    {
        public bool Available { get; set; }

        /// <summary>Attacker | Defender | "" (unknown).</summary>
        public string Winner { get; set; } = string.Empty;

        public float? TotalFortificationDamage { get; set; }
        public List<BattlePreviewUnitLossDto> AttackerUnits { get; set; } = new List<BattlePreviewUnitLossDto>();
        public List<BattlePreviewUnitLossDto> DefenderUnits { get; set; } = new List<BattlePreviewUnitLossDto>();
    }

    /// <summary>Batch 2 (P0-B): per-unit instant-resolve forecast row (AI-only surface; see parent type).</summary>
    public sealed class BattlePreviewUnitLossDto
    {
        public ulong UnitGuid { get; set; }
        public string UnitDefinitionName { get; set; } = string.Empty;
        public float? HealthRatio { get; set; }
        public bool? IsRanged { get; set; }
        public bool? CanRetaliate { get; set; }
    }
}
