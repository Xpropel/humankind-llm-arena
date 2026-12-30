using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    public sealed class ReligionCompleteState
    {
        public int? CurrentTierIndex { get; set; }
        public string NextTierFailureFlags { get; set; }
        public bool? TenetsExclusive { get; set; }
        public int? AtheistReligionIndex { get; set; }
        public int? AnimismReligionIndex { get; set; }
        [NativeSentinel("Native EmpireInfo.ReligionIndex invalid sentinel (-1 = none/unknown).")]
        public int StateReligionIndex { get; set; } = -1;
        public string StateReligionName { get; set; }
        // Own EmpireMiscFlags (the engine evaluates the active game's founding rules).
        // Null only for recordings from bridges that did not send this bit.
        public bool? CanCreateFirstReligion { get; set; }
        // Public game definition only. Scenario restrictions and current eligibility still use the empire bit.
        public int? FirstReligionPopulationThreshold { get; set; }
        public bool? IsAtheist { get; set; }
        public bool? IsSecular { get; set; }
        // Last tier of the complete engine tier table. -1 means unavailable.
        [NativeSentinel("Unavailable tenet tier table upper bound sentinel (-1 = unavailable).")]
        public int MaxTenetTierIndex { get; set; } = -1;
        public string StateReligionAffinity { get; set; } = string.Empty;
        public int? StateReligionHolySiteCap { get; set; }
        public List<string> AvailableReligionAffinityNames { get; set; } = new List<string>();
        public int? StateReligionHolySiteCount { get; set; }
        public int? EmpireDioceseCount { get; set; }

        // v0.6.5 (P1-3 / SRC-030/033): state-religion aggregates for the viewer's own empire (engine
        // AI.ReligionSnapshot.ReligionEmpireInfo / EmpireDioceseInfo / EmpireInfo). Holy-site and
        // diocese counts reuse the pre-existing StateReligionHolySiteCount / EmpireDioceseCount above;
        // per-religion values live on ReligionSummaryDto. Fail-closed: null = unknown.
        /// <summary>Viewer-empire followers of the state religion (ReligionEmpireInfo.FollowersCount); null = unknown.</summary>
        public int? FollowersCount { get; set; }

        /// <summary>Global total followers of the state religion (ReligionInfo[stateReligion].FollowerCount), which drives tenet tier thresholds; null = unknown.</summary>
        public int? StateReligionTotalFollowersCount { get; set; }

        /// <summary>Viewer-empire influenced territories of the state religion (ReligionEmpireInfo.InfluencedTerritoriesCount); null = unknown.</summary>
        public int? InfluencedTerritoryCount { get; set; }

        /// <summary>Engine ReligionInfo.NumberOfEmpires for the state religion; null = unknown.</summary>
        public int? NumberOfEmpires { get; set; }

        /// <summary>v0.6.5 (P1-3): religion tenet tier thresholds / remaining picks (engine TenetTierInfo).</summary>
        public List<TenetTierInfoDto> TenetTiers { get; set; } = new List<TenetTierInfoDto>();

        public List<ReligionSummaryDto> KnownReligions { get; set; } = new List<ReligionSummaryDto>();
        public bool? TenetsEffectsPopulatedByBridge { get; set; }
        public List<TenetDto> Tenets { get; set; } = new List<TenetDto>();
        public List<TerritoryBeliefDto> TerritoryReligiousSpheres { get; set; } = new List<TerritoryBeliefDto>();
    }

    public sealed class ReligionSummaryDto
    {
        public string ReligionStatus { get; set; } = string.Empty;
        public bool? CanBeStateReligion { get; set; }
        public int? ViewerFollowers { get; set; }
        public int? ViewerInfluencedTerritories { get; set; }
        public int? ViewerHolySites { get; set; }
        public bool? ConversionKnown { get; set; }
        public int ReligionIndex { get; set; }
        public string Name { get; set; }
        // Historical records may supply a founder. ReligionInfo publishes
        // only its current leader. Never substitute one for the other.
        public int? FounderEmpireIndex { get; set; }
        public int? LeaderEmpireIndex { get; set; }
        public int? FollowersCount { get; set; }
        public int? HolySitesCount { get; set; }
        public int Tier { get; set; }
        public bool? CanConvertTo { get; set; }
        public string ConvertFailureFlags { get; set; }
        public List<string> AdoptedTenetNames { get; set; } = new List<string>();

        // v0.6.5 (P1-3 / SRC-030): per-religion influence/diocese facts (ReligionInfo /
        // ReligionEmpireInfo / EmpireDioceseInfo). FollowersCount/HolySitesCount above already exist;
        // null = unknown.
        public int? InfluencedTerritoryCount { get; set; }
        public int? DioceseCount { get; set; }

        /// <summary>Engine ReligionInfo.NumberOfEmpires (empires following this religion); null = unknown.</summary>
        public int? NumberOfEmpires { get; set; }
    }

    public sealed class TenetDto
    {

        public string DefinitionName { get; set; }
        public string LocalizedName { get; set; }
        public int TierIndex { get; set; }
        // The lock owner's identity can be hidden even when the lock is visible.
        public int? OwnerReligionIndex { get; set; }
        public bool IsAvailable { get; set; }
        public List<string> EffectLines { get; set; } = new List<string>();

        // Legacy recordings only. No active prerequisite is inferred from these fields.
        public int? PreviousTenetIndex { get; set; }
        public string PreviousTenetName { get; set; }
        public int? FollowersThreshold { get; set; }
        public int? RemainingTenets { get; set; }

        /// <summary>Machine-readable reason why pick_tenet is blocked; empty = none/unknown.</summary>
        public bool? NextTenetCheckKnown { get; set; }
        public string ChooseFailureFlags { get; set; }

    }

    public sealed class WondersAndProjectsState
    {
        public float? WonderClaimInfluenceThreshold { get; set; }
        public decimal? ClaimInfluenceExact { get; set; }

        /// <summary>
        /// Batch 2 (P0-B): global "can claim any wonder" failure flags from L1
        /// <c>ArtificialWonderManager.CanClaimAnyArtificialWonder</c> (viewer only); empty = none/unknown.
        /// </summary>
        public string ClaimAnyWonderFailures { get; set; } = string.Empty;

        // v0.6.5 (P1-8 render): true number of wonders claimable right now (before any renderer cap);
        // -1 = unknown. Lets the render layer sort claimable-first and print "+N more" without losing
        // a unique claimable wonder (E0 BigBen regression).
        [NativeSentinel("Non-native bridge claimable wonder count unavailable sentinel (-1 = not counted; wire-compat).")]
        public int ClaimableWondersTotalCount { get; set; } = -1;

        public List<ArtificialWonderDto> ArtificialWonders { get; set; } = new List<ArtificialWonderDto>();
        public List<EmpireWideConstructionDto> EmpireWideConstructions { get; set; } = new List<EmpireWideConstructionDto>();
        public List<NationalProjectDto> NationalProjects { get; set; } = new List<NationalProjectDto>();
        public List<NationalProjectDefinitionDto> NationalProjectDefinitions { get; set; } = new List<NationalProjectDefinitionDto>();
        public bool? CompetitiveDeedsEnabled {get;set;}
        public bool? CompetitiveDeedsObserved {get;set;}
        public List<CompetitiveDeedDto> CompetitiveDeeds { get; set; } = new List<CompetitiveDeedDto>();
    }

    public sealed class WonderPrerequisitesDto
    {
        public string Oceanic { get; set; }
        public string Terrain { get; set; }
        public string[] TerrainTypes { get; set; }
        public string Mountain { get; set; }
        public string River { get; set; }
        public string Biome { get; set; }
        public string[] BiomeNames { get; set; }
        public string PointOfInterest { get; set; }
        public string[] PointOfInterestNames { get; set; }
        public string Cliff { get; set; }
    }

    /// <summary>
    /// Batch 2 (P0-B): artificial wonder lifecycle. Sources: L1 <c>Sandbox.ArtificialWonderManager.ArtificialWonders</c>
    /// (Status/Claimer/Era/SettlementGUID/WorldPosition/EWC index) + claim/unclaim predicates +
    /// L4 definition cost/Fame. Legacy Batch 1 fields are kept; extractors should mirror canonical values into
    /// them while old renderers still read the legacy names. Unknown scalars are -1/empty/false.
    /// </summary>
    public sealed class ArtificialWonderDto
    {

        // ---- Batch 1 legacy fields ----
        public string DefinitionName { get; set; }
        public string LocalizedName { get; set; }
        public int EraIndex { get; set; }
        public string Status { get; set; }
        public int? ClaimedByEmpireIndex { get; set; }
        [NativeSentinel("Native invalid built tile index sentinel (-1 = unbuilt/unknown).")]
        public int BuiltTileIndex { get; set; } = -1;
        public bool CanClaimNow { get; set; }
        public bool? ClaimCheckKnown { get; set; }
        public bool? PlacementCheckKnown { get; set; }
        public string ClaimFailureFlags { get; set; }
        public float? ProductionCost { get; set; }
        public float? FameReward { get; set; }
        // Localized native card text. The structured rules remain separate.
        public string PlacementRequirements { get; set; }
        public string SpecialEffectsText { get; set; }
        public string ParticipationDefinitionName { get; set; } = string.Empty;
        public List<string> EffectLines { get; set; } = new List<string>();

        // ---- Batch 2 (P0-B): L1 lifecycle ----
        /// <summary>L1 <c>ArtificialWonder.ClaimerEmpireIndex</c>. No disclosed claimant is represented by null.</summary>
        public int? ClaimerEmpireIndex { get; set; }

        /// <summary>L1 <c>ArtificialWonder.CurrentEmpireIndex</c> when the current owner or builder is known to this seat.</summary>
        public int? CurrentEmpireIndex { get; set; }

        /// <summary>L1 <c>EraAtWhichItWasClaimed</c>; -1 = not claimed / unknown.</summary>
        [NativeSentinel("Native EraAtWhichItWasClaimed sentinel (-1 = unclaimed/unknown).")]
        public int EraAtWhichItWasClaimed { get; set; } = -1;

        [NativeSentinel("Native invalid hex column sentinel (-1 = unavailable).")]
        public int Column { get; set; } = -1;
        [NativeSentinel("Native invalid hex row sentinel (-1 = unavailable).")]
        public int Row { get; set; } = -1;

        /// <summary>Remaining production turns as supplied by the engine. Null when unavailable.</summary>
        public int? NumberOfRemainingProductionTurns { get; set; }
        /// <summary>Own EmpireWideConstructionInfo.NumberOfRemainingProductionTurn. Includes native status codes.</summary>
        public int? RawProductionTimer { get; set; }
        /// <summary>Display state recorded by older clients. Current games send the native timer and IsFrozen.</summary>
        public string ProductionTimeState { get; set; }

        public bool CanUnclaimNow { get; set; }
        public bool UnclaimAvailabilityKnown { get; set; }
        public string UnclaimFailureFlags { get; set; } = string.Empty;
        public bool IsBuilt { get; set; }

        /// <summary>Viewer influence threshold needed to claim (L1 <c>WonderCulturalThreshold</c>); null = unknown.</summary>
        public float? WonderInfluenceThreshold { get; set; }

        /// <summary>True only when the viewer is the claimer (claim-related fields are viewer-only).</summary>
        public bool IsClaimedByViewer { get; set; }

        /// <summary>True when the viewer can place an already-claimed wonder (L1 <c>CanEmpireBuildArtificialWonder</c>).</summary>
        public bool? CanPlaceNow { get; set; }

        // ---- Batch 2 (P0-B): engine production cost / Fame provenance (no heuristics) ----
        /// <summary>Exact engine Industry cost (L1 <c>DepartmentOfIndustry.GetEmpireWideConstructionProductionCost</c>); null = unknown.</summary>
        public float? EngineProductionCost { get; set; }

        /// <summary>Null if this player has no verified cost reading.</summary>
        public bool? IsEngineProductionCostExact { get; set; }

        /// <summary>EngineDefCost or L1Ewc when the corresponding cost was observed.</summary>
        public string ProductionCostSource { get; set; }

        /// <summary>Literal of one visible FirstOwner AddFame effect, before the beneficiary's bonus.</summary>
        public int? FirstOwnerFameBaseAmount { get; set; }
        /// <summary>Engine quote for this eligible viewer with the current bonus. Not an award at completion.</summary>
        public decimal? ViewerFameAtCurrentBonusExact { get; set; }
        /// <summary>Legacy mirror of a single FirstOwner literal, before any bonus.</summary>
        public float? FameOnFirstCompletion { get; set; }

        /// <summary>FirstOwnerAddFame only if a visible FirstOwner amount was found.</summary>
        public string FameSource { get; set; }

        // ---- Batch 2 (P0-B): placement / EWC linkage ----
        public ulong PlacementSettlementGuid { get; set; }
        public string PlacementSettlementName { get; set; } = string.Empty;
        // Local join during extraction only. The native allocation order is global.
        [System.Runtime.Serialization.IgnoreDataMember]
        [NativeSentinel("Legacy private global construction pool index sentinel (-1 = unavailable).")]
        public int EmpireWideConstructionIndex { get; set; } = -1;
        public bool IsInConstruction { get; set; }

        /// <summary>Historical rounded value. Current clients display ProductionInvestedRatio.</summary>
        public int? ProgressPercent { get; set; }
        public decimal? ProductionInvestedRatio { get; set; }

        /// <summary>Remaining turns for the viewer's own build (null = unknown, -2 = frozen / never).</summary>
        public int? RemainingTurns { get; set; }

        public bool? IsFrozen { get; set; }
        public string EwcFailureFlags { get; set; }

        // Legacy client preview only. The active player snapshot carries no all-city verdict.
        public bool? ValidPlacementSitesKnown { get; set; }

        /// <summary>Engine-valid placement site count from the wonder placement preview. Null if not evaluated.</summary>
        public int? ValidPlacementSiteCount { get; set; }

        public int? ValidPlacementCityCount { get; set; }

        // ---- Batch 2 (P0-B): structured L4 terrain/placement requirements (replace name heuristics) ----
        public bool RequiresRiver { get; set; }
        public bool RequiresMountain { get; set; }
        // Archive-only flag. A terrain name can occur in a forbidden list.
        public bool? RequiresCoastalWater { get; set; }
        public bool RequiresLuxuryDeposit { get; set; }
        public bool ExtractResource { get; set; }
        public bool IsHolySite { get; set; }
        public string ProvidedResourceName { get; set; } = string.Empty;
        public int? ProvidedAccessCount { get; set; }

        /// <summary>True when the native constraints were read, false if unavailable, null in archived views.</summary>
        public bool? PlacementRulesKnown { get; set; }
        public WonderPrerequisitesDto Prerequisites { get; set; }
        public decimal? EngineProductionCostExact { get; set; }
        // Archive-only formatted summary. Current views render Prerequisites in CliHost.
        public string TerrainRequirementSummary { get; set; }

    }

    /// <summary>
    /// Batch 2 (P0-B): empire-wide construction (shared project) progress. Own rows carry engine progress;
    /// foreign rows carry only visible status/owner/tile. Costs, progress and UI ratios are absent.
    /// </summary>
    public sealed partial class EmpireWideConstructionDto
    {
        public decimal? CostExact { get; set; }
        public decimal? InvestedExact { get; set; }
        // Native fractions, scoped to the viewer's project. A gain ratio
        // cannot determine an exact absolute production rate.
        public decimal? ProductionGainRatio { get; set; }
        public decimal? ProductionInvestedRatio { get; set; }
        public int? NumberOfRemainingProductionTurns { get; set; }
        /// <summary>Own EmpireWideConstructionInfo.NumberOfRemainingProductionTurn. Includes native status codes.</summary>
        public int? RawProductionTimer { get; set; }
        /// <summary>Display state recorded by older clients. Current games send the native timer and IsFrozen.</summary>
        public string ProductionTimeState { get; set; }
        // ---- Batch 1 legacy fields ----
        public string DefinitionName { get; set; }
        public string LocalizedName { get; set; }
        public string ParticipationDefinitionName { get; set; } = string.Empty;
        public int EmpireIndex { get; set; }
        public int TileIndex { get; set; }
        public float? Cost { get; set; }

        /// <summary>Legacy invested amount; Batch 2 extractors should keep this in sync with <see cref="Invested"/>.</summary>
        public float? InvestedResource { get; set; }

        // This visibility marker describes the projection, not a native project status.
        public bool? VisibleSiteOnly { get; set; }
        public string PresentationFailureFlags { get; set; }
        public string Status { get; set; }

        // ---- Batch 2 (P0-B) ----
        /// <summary>
        /// Canonical engine invested Industry amount (L1 EWC pool);
        /// null = unknown. Mirror this into <see cref="InvestedResource"/> for legacy renderers.
        /// </summary>
        public float? Invested { get; set; }

        /// <summary>Engine <c>ProductionInvestedInPercent</c> ratio in 0..1; null = unknown / not exposed.</summary>
        public float? InvestedPercent { get; set; }

        /// <summary>Historical rounded value. Current clients display ProductionInvestedRatio.</summary>
        public int? ProgressPercent { get; set; }

        /// <summary>Own project production from the engine, before float conversion.</summary>
        public decimal? ProductionGainPerTurnExact { get; set; }
        /// <summary>Legacy absolute per-turn production gain for this player; null = unknown / foreign row.</summary>
        public float? ProductionGainPerTurn { get; set; }

        /// <summary>Remaining turns for the viewer's own row (null = unknown, -2 = frozen / never).</summary>
        public int? RemainingTurns { get; set; }

        public bool? IsFrozen { get; set; }

        /// <summary>Legacy debug predicate. Never a player permission. Absent from live reads.</summary>
        public bool? CanCancelNow { get; set; }
        public bool? IsArtificialWonder { get; set; }

        /// <summary>Engine EWC failure flags; empty = none/unknown.</summary>
        public string FailureFlags { get; set; }

        /// <summary>True only when the viewer's native participant list was actually read, including a confirmed empty list.</summary>
        public bool? ParticipantsObserved { get; set; }

        /// <summary>Viewer-owned participating settlement GUIDs (empty for foreign rows: never leaked).</summary>
        public List<ulong> ParticipatingSettlementGuids { get; set; } = new List<ulong>();

        [System.Runtime.Serialization.IgnoreDataMember]
        [NativeSentinel("Native PoolAllocationIndex free/invalid sentinel (-1 = unallocated).")]
        public int PoolAllocationIndex { get; set; } = -1;
        /// <summary>Opaque binding only for the viewer's participation toggle in this load.</summary>
        public string ProjectReference { get; set; }
        public bool IsAllocated { get; set; }
    }

    /// <summary>
    /// Batch 2 (P0-B): national project lifecycle (own empire). Source: allowed global GameSnapshot
    /// <c>NationalProjectInfo</c> / L1 NationalProject (never the E0 cursor snapshots).
    /// </summary>
    public sealed class NationalProjectDto
    {
        public ulong? Guid { get; set; }
        public string Family { get; set; }
        public int? EmpireIndex { get; set; }
        /// <summary>AI NationalProjectInfo.Level reads the iteration counter, separate from a definition level.</summary>
        public int? Level { get; set; }
        public int? TileIndex { get; set; }
        public bool? IsPlacedOnTerrain { get; set; }
        public int? ExclusionRadius { get; set; }
        public int? CurrentTileIndex { get; set; }
        public int? LastCompletionTileIndex { get; set; }
        public int? IterationCount { get; set; }
        public ulong? DistrictGuid { get; set; }
        public bool IsOwnEmpire { get; set; }

        // Legacy archives only. New observations do not export global pool positions
        // or attribute a stage's NextProject reference to an entire family.
        public int? PoolAllocationIndex { get; set; }
        public int? EmpireWideConstructionPoolAllocationIndex { get; set; }
        public string NextProjectDefinitionName { get; set; }
    }

    /// <summary>Public stage definition with the current player's two independent science flags.</summary>
    public sealed partial class NationalProjectDefinitionDto
    {
        public int? ViewerEmpireIndex { get; set; }
        public string Family { get; set; }
        public string DefinitionName { get; set; }
        public int? NationalProjectLevel { get; set; }
        public bool? NeedToBeUnlocked { get; set; }
        public bool? IsUnlocked { get; set; }
        public bool? IsForbidden { get; set; }
        public bool? LockOnCompletion { get; set; }
        public bool? CanBuildProjectSite { get; set; }
        public bool? HasNextProject { get; set; }
        public string NextProjectDefinitionName { get; set; }
    }

    public sealed class CompetitiveDeedDto
    {
        public string DefinitionName {get;set;}
        public string LocalizedName {get;set;}
        public string Description {get;set;}
        public string DeedType {get;set;}
        public int? ViewerEmpireIndex {get;set;}
        public bool? IsSpecified {get;set;}
        public bool? GroupedUntilWon {get;set;}
        public bool? IsActive {get;set;}
        public bool? CanBeWonByViewer {get;set;}
        public bool? WonByViewer {get;set;}
        public int? ViewerWinningTurn {get;set;}
        /// <summary>One entry per winner icon. An anonymous icon is null. Hidden groups have no list.</summary>
        public List<int?> WinningEmpireIndices {get;set;}
        /// <summary>Player-visible element or project family. Never an array position or a construction order.</summary>
        public string ElementName {get;set;}
        public string MapTargetName {get;set;}
        public float? FameReward {get;set;}
        public decimal? FameRewardExact {get;set;}
        public decimal? ViewerFameRewardExact {get;set;}
        // Legacy recordings only. The current panel has no single-winner or exposed numeric-target contract.
        public int? InstanceIndex {get;set;}
        public bool? IsCompleted {get;set;}
        public int? WinnerEmpireIndex {get;set;}
    }

    public sealed class EventsAndNotificationsState
    {
        /// <summary>Pending native player menus. A false AI brain flag cannot dismiss an actual menu.</summary>
        public bool? HasPendingNarrativeChoice { get; set; }
        /// <summary>Completeness of this seat's pending event list and its options. Null on older recordings.</summary>
        public bool? NarrativeListComplete { get; set; }
        public List<NarrativeEventDto> PendingNarrativeEvents { get; set; } = new List<NarrativeEventDto>();
        // Size of this viewer’s native list at capture, including obsolete entries still present.
        public int? NotificationCount { get; set; }
        public bool? NotificationsTruncated { get; set; }
        public int? UnreadableNotificationCount { get; set; }
        public List<TurnNotificationDto> RecentNotifications { get; set; } = new List<TurnNotificationDto>();
    }

    public sealed class NarrativeEventDto
    {
        public ulong EventGuid { get; set; }
        public string DefinitionName { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        public int? TriggerTurn { get; set; }
        // Owner comes from the allocated narrative row. No pool position is published.
        public int? ViewerEmpireIndex { get; set; }
        public int? ObservedAtTurn { get; set; }
        public string ObservedLoadId { get; set; }
        // Absent or unowned targets and positions without current sight are omitted.
        public ulong? TargetEntityGuid { get; set; }
        public int? TargetColumn { get; set; }
        public int? TargetRow { get; set; }
        public List<string> LocalizationArgs { get; set; } = new List<string>();
        public List<NarrativeChoiceDto> Choices { get; set; } = new List<NarrativeChoiceDto>();
    }

    public sealed class NarrativeEffectDto
    {
        public string Kind {get;set;}
        /// <summary>Name of the public dynamic-amount definition, not an evaluated quantity.</summary>
        public string AmountRpnDefinition {get;set;}
        public string LocalizedDescription {get;set;}
        public string LocalizedAxis {get;set;}
        public List<string> DefinitionNames {get;set;} = new List<string>();
        public decimal? Amount {get;set;}
        /// <summary>Native effect parameter. A nonpositive value can request the status default.</summary>
        public int? Duration {get;set;}
        /// <summary>Current game's native result for a visible status preview, including zero.</summary>
        public int? EffectiveDurationTurns {get;set;}
        /// <summary>Null means the native status duration could not be verified.</summary>
        public bool? DurationIsPermanent {get;set;}
        /// <summary>Native status target scope (e.g. TargetID name) and public static descriptor modifier lines.</summary>
        public string TargetScope {get;set;}
        public List<string> EffectLines {get;set;} = new List<string>();
    }

    public sealed class NarrativeChoiceDto
    {
        public List<NarrativeEffectDto> Effects {get;set;} = new List<NarrativeEffectDto>();
        public int ChoiceIndex { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        public bool IsAvailable { get; set; }
        public string FailureFlags { get; set; }
        // Text fields are for old recordings only. Live rows use Effects, including
        // SimulationEventEffect_ModifyIdeologicalAxis and its native signed Delta.
        public List<string> EffectLines { get; set; }
        public string IdeologyEffectSummary { get; set; }
    }

    public sealed class TurnNotificationDto
    {
        // Opaque local join key used by the action verifier, never in the prompt or Fields.
        public string EngagementReceipt {get;set;}
        // A join inside this seat's own notification list. No additional map position is exported.
        public int? ParticipantVerdictNotificationId { get; set; }
        public int NotificationId { get; set; }
        public int? ViewerEmpireIndex { get; set; }
        // Source event turn, when explicitly supplied. Never substitute the time of observation.
        public int? Turn { get; set; }
        public string TurnSource { get; set; }
        public int? ObservedAtTurn { get; set; }
        public bool? PayloadComplete { get; set; }
        // Wire values are JSON primitives, lists, or dictionaries produced by the notification projection.
        public Dictionary<string,object> Payload { get; set; } = new Dictionary<string,object>();
        // Batch 1 (P0-A): stable first-observed turn from ViewerNotificationTimeline; -1 = not tracked yet.
        [NativeSentinel("Non-native bridge notification first-seen turn cache sentinel (-1 = not tracked yet; wire-compat).")]
        public int FirstSeenTurn { get; set; } = -1;
        public bool IsNewThisTurn { get; set; }
        public string DataType { get; set; }
        // Native UI mapper group for this received payload type. Category identifies the event.
        public string Channel { get; set; }
        public string Category { get; set; }
        public string Priority { get; set; }
        public string Status { get; set; }
        public string Flags { get; set; }
        // Localized generic heading from the native UI mapper. Scoped details remain in Fields and Payload.
        public string Summary { get; set; }
        // Localized, parameter-free UI description. Not an event payload or a source of timing.
        public string StaticDescription { get; set; }
        public Dictionary<string, string> Fields { get; set; } = new Dictionary<string, string>();
    }
}
