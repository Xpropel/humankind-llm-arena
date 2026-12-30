using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    public sealed class EraAndCultureState
    {
        public int CurrentEraIndex { get; set; }
        public string CurrentEraName { get; set; }
        public string CurrentFactionName { get; set; }
        public string CurrentFactionLocalizedName { get; set; }
        public string AffinityOrientation { get; set; }
        public bool HasChosenNextFaction { get; set; }
        public string NextFactionName { get; set; }
        public bool? IsNextFactionConfirmed { get; set; }

        /// <summary>
        /// Current reservation and native button validators for this empire only.
        /// Unavailable UI and simulation readings are null.
        /// </summary>
        public NextFactionChoiceDto NextFactionChoice { get; set; } = new NextFactionChoiceDto();

        public List<string> HistoricalFactionNames { get; set; } = new List<string>();
        public List<string> LegacyTraitNames { get; set; } = new List<string>();
        // Only when the engine offers a complete current-era collection.
        public List<string> CurrentEraLegacyTooltipTraits { get; set; }
        public List<string> EmblematicUnitNames { get; set; } = new List<string>();
        // Current own culture, even when the next-era gallery is absent.
        // Missing source and a known empty list remain distinct.
        public List<string> CurrentEmblematicQuarterNames { get; set; }
        public int EraStarsEarned { get; set; }
        public int EraStarsRequired { get; set; }
        public int LockedEraStarsCount { get; set; }
        public bool? IsNextEraUnlocked { get; set; }
        public int? UnlockedFactionCount { get; set; }
        public float? CulturalEraStarFameMultiplier { get; set; }
        public decimal? CulturalEraStarFameMultiplierExact { get; set; }
        public List<EraStarDto> EraStars { get; set; } = new List<EraStarDto>();
        public List<NextCultureOptionDto> NextEraCultureOptions { get; set; } = new List<NextCultureOptionDto>();
        // Null in old recordings. False means the game did not supply the viewer's candidate table.
        public bool? HasNextFactionCatalog { get; set; }
        public bool? NeedsPrehistoricTraitChoice { get; set; }

        public AffinityChoiceSet AffinityTargets { get; set; }
        public PowerInvestorDto PowerInvestor { get; set; }
        public Dictionary<string, string> AffinityStatus { get; set; } = new Dictionary<string, string>();
        /// <summary>Read-only B5 orphaned culture-lock warnings scoped strictly to this viewer's own locks (empty = none observed or manager unavailable).</summary>
        public List<string> CultureLockLeakWarnings { get; set; } = new List<string>();
    }

    public sealed class EraStarDto
    {
        public string DefinitionName { get; set; }
        public string LocalizedName { get; set; }
        public string Orientation { get; set; }
        public bool? IsAffinityStar { get; set; }
        public string LocalizedDescription { get; set; }
        public string LocalizedOrientation { get; set; }
        public int UnlockedLevel { get; set; }
        public int MaxLevel { get; set; }
        public float? CurrentScore { get; set; }
        public decimal? CurrentScoreExact { get; set; }
        public float? NextThreshold { get; set; }
        public decimal? NextThresholdExact { get; set; }
        public float? ExtraThreshold { get; set; }
        public decimal? ExtraThresholdExact { get; set; }
        public List<float?> AllThresholds { get; set; } = new List<float?>();
        public List<decimal?> AllThresholdsExact { get; set; } = new List<decimal?>();
        public float? FameReward { get; set; }
        public decimal? FameRewardExact { get; set; }
        public bool? FameRewardKnown { get; set; }
        public float? CurrentRewardBeforeFameBonus { get; set; }
        public decimal? CurrentRewardBeforeFameBonusExact { get; set; }
        public List<EarnedEraStarTierDto> EarnedTiers { get; set; } = new List<EarnedEraStarTierDto>();
        // Historical bridge flag. No native per-row lock is exposed.
        // Current snapshots supply UnlockedLevel / MaxLevel for tier progress.
        public bool? IsLocked { get; set; }
    }

    public sealed class EarnedEraStarTierDto
    {
        public int Level { get; set; }
        public int? UnlockTurn { get; set; }
        public float? UnlockedReward { get; set; }
        public decimal? UnlockedRewardExact { get; set; }
    }

    public sealed class CultureDefinitionReference
    {
        public string DefinitionName {get;set;}
        public string LocalizedName {get;set;}
        public string StaticDescription {get;set;}
    }

    public sealed class NextCultureOptionDto
    {
        public string FactionName { get; set; }
        public string LocalizedName { get; set; }
        public string Orientation { get; set; }
        public int EraIndex { get; set; }
        public string Status { get; set; }
        public bool IsAvailable { get; set; }
        // Present only for another known empire locking this specific culture.
        public int? LockingEmpireIndex { get; set; }
        // Null means no definition list was read. Empty is a known absence.
        public List<CultureDefinitionReference> LegacyTraits {get;set;}
        public List<CultureDefinitionReference> EmblematicQuarters {get;set;}
        public List<CultureDefinitionReference> EmblematicUnits {get;set;}
        public string LegacyTraitName { get; set; } = string.Empty;
        public List<string> LegacyTraitEffects { get; set; } = new List<string>();
        public string EmblematicQuarterName { get; set; } = string.Empty;
        public List<string> EmblematicQuarterEffects { get; set; } = new List<string>();
        public List<string> EmblematicUnitNames { get; set; } = new List<string>();
    }

    /// <summary>
    /// Batch 3 (P1): consolidated viewer-owned pending next-Era culture choice. Mirrors the human
    /// "NextFactionChoice" panel state machine (adopt/reserve -&gt; confirm | cancel) so the CliHost hard
    /// lock, the Orchestrator <c>culture_transition</c> validator and the prompt/panel rendering all read
    /// the same booleans. Engine semantics (IL-verified): confirm/cancel are legal only while the choice
    /// is chosen AND not confirmed; once confirmed the choice is irreversible until turn end (cancel must
    /// be rejected). Fail-closed defaults: empty / false / -1 = "no pending choice / not extracted" -
    /// never fabricated. Never populated for foreign empires.
    /// </summary>
    public sealed class NextFactionChoiceDto
    {
        /// <summary>Reserved next-Era culture DefinitionName; empty = no pending choice / unknown.</summary>
        public string NextFactionName { get; set; } = string.Empty;

        /// <summary>Localized culture display name; empty = unknown / same as <see cref="NextFactionName"/>.</summary>
        public string NextFactionDisplayName { get; set; } = string.Empty;

        /// <summary>True when a next-Era culture is chosen (reserved / pending), whether confirmed or not.</summary>
        public bool IsChosen { get; set; }

        /// <summary>True when the pending choice is confirmed (engine applies it at turn end; cancel is then illegal).</summary>
        public bool? IsConfirmed { get; set; }

        /// <summary>
        /// True when <c>culture_transition(op="confirm")</c> is legal now: <see cref="IsChosen"/> &amp;&amp;
        /// !<see cref="IsConfirmed"/> (same truth table as the engine validator and the human confirm button).
        /// </summary>
        public bool? CanConfirm { get; set; }

        /// <summary>
        /// True when <c>culture_transition(op="cancel")</c> is legal now:
        /// <see cref="IsChosen"/> &amp; !<see cref="IsConfirmed"/> (cancel releases the culture lock; after
        /// confirmation there is no human-UI or engine-legal cancel path).
        /// </summary>
        public bool? CanCancel { get; set; }

        /// <summary>
        /// Legacy recording text. Native validators return booleans only.
        /// </summary>
        public string FailureFlags { get; set; }
        /// <summary>Legacy display string. Live star counts and the unlock latch are on EraAndCultureState.</summary>
        public string UnlockRequirement { get; set; }
        /// <summary>Legacy recording field. No reservation timestamp is supplied by the current game.</summary>
        public int? PendingSinceTurn { get; set; }
        /// <summary>First observation for the active load, seat, era and reservation, never the engine order turn.</summary>
        public int? FirstObservedPendingTurn { get; set; }
    }

    public sealed class EconomyAndResourcesState
    {
        // Signed engine balances before the conversion to binary32. Null in legacy recordings.
        /// <summary>Runtime FixedPoint.One.Raw. Exact values retain the underlying stock reading independently of Single display precision.</summary>
        public int? FixedPointScale { get; set; }
        public int? MoneyStockRaw { get; set; }
        public int? InfluenceStockRaw { get; set; }
        public decimal? MoneyStockExact { get; set; }
        public decimal? InfluenceStockExact { get; set; }
        public float? MoneyStock { get; set; }
        public float? MoneyNet { get; set; }
        public decimal? MoneyNetExact { get; set; }
        public float? UnitCollectionUpkeep { get; set; }
        public decimal? UnitCollectionUpkeepExact { get; set; }
        /// <summary>Engine TradeUpkeep. A successful zero is distinct from an unavailable property.</summary>
        public float? TradeUpkeep { get; set; }
        public decimal? TradeUpkeepExact { get; set; }
        // Earlier recordings only. An AI deficit timer is not a player-facing measurement.
        public int? ConsecutiveTurnsInMoneyDeficit { get; set; }

        public float? InfluenceStock { get; set; }
        public float? InfluenceNet { get; set; }
        public decimal? InfluenceNetExact { get; set; }
        public float? CulturalInfluenceCityCapUpkeep { get; set; }

        public float? ResearchNet { get; set; }
        public decimal? ResearchNetExact { get; set; }
        public float? FaithTotal { get; set; }
        public decimal? FaithTotalExact { get; set; }
        public float? SwayStock { get; set; }
        public decimal? SwayStockExact { get; set; }

        public float? Stability { get; set; }
        public float? PublicOrderCrisisThreshold { get; set; }
        public float? PublicOrderEcstaticThreshold { get; set; }
        public float? AllOutWarStabilityPenalty { get; set; }
        public decimal? AllOutWarStabilityPenaltyExact { get; set; }
        public float? RevolutionPointStock { get; set; }
        public float? RevolutionPointNet { get; set; }

        // v0.6.5 (P1-6 / SRC-011): viewer mercenary contracts (engine Interop.MercenaryInfo /
        // GameSnapshot.Data.MercenaryInfo). Empty = none / not extracted.
        public List<MercenaryInfoDto> MercenaryInfos { get; set; } = new List<MercenaryInfoDto>();

        public int CityCap { get; set; }
        public int CityCountingTowardCap { get; set; }
        public EmpireCityCountsDto CityCounts { get; set; }
        public int ConsecutiveTurnsWithExtraCities { get; set; }
        public bool CanAttachCamps { get; set; }
        public int TotalCitiesPopulation { get; set; }
        public int TotalArmiesPopulation { get; set; }
        public decimal? TotalPopulationAndUnitsExact { get; set; }
        public decimal? TotalUnitsCountExact { get; set; }
        public float? AgentHardCap { get; set; }
        public decimal? AgentHardCapExact { get; set; }

        // Pollution
        public bool? PollutionEnabled { get; set; }
        public float? EmpirePollutionStock { get; set; }
        public decimal? EmpirePollutionStockExact { get; set; }
        public float? EmpirePollutionNet { get; set; }
        public decimal? EmpirePollutionNetExact { get; set; }
        public float? GlobalPollutionStock { get; set; }
        public decimal? GlobalPollutionStockExact { get; set; }
        public float? GlobalPollutionNet { get; set; }
        public decimal? GlobalPollutionNetExact { get; set; }
        public float? GlobalLowPollutionThreshold { get; set; }
        public decimal? GlobalLowPollutionThresholdExact { get; set; }
        public float? GlobalEndGamePollutionThreshold { get; set; }
        public decimal? GlobalEndGamePollutionThresholdExact { get; set; }
        [NativeSentinel("Native invalid or FoW-masked top polluter empire index sentinel (-1 = none/unknown).")]
        public int TopPolluterEmpireIndex { get; set; } = -1;
        public List<GlobalPollutionParticipantDto> GlobalPollutionParticipants { get; set; } = new List<GlobalPollutionParticipantDto>();

        // Resources
        public int ExtractedStrategicsCount { get; set; }
        public int ExtractedLuxuriesCount { get; set; }
        public List<EmpireResourceStateDto> Resources { get; set; } = new List<EmpireResourceStateDto>();
        public List<PropertyBreakdownLineDto> MoneyBreakdown { get; set; } = new List<PropertyBreakdownLineDto>();
        public List<PropertyBreakdownLineDto> InfluenceBreakdown { get; set; } = new List<PropertyBreakdownLineDto>();
        public List<PropertyBreakdownLineDto> ScienceBreakdown { get; set; } = new List<PropertyBreakdownLineDto>();
        public List<PropertyBreakdownLineDto> FaithBreakdown { get; set; } = new List<PropertyBreakdownLineDto>();
    }

    public sealed class GlobalPollutionParticipantDto
    {
        [NativeSentinel("Native invalid participant empire index sentinel (-1 = unknown).")]
        public int EmpireIndex { get; set; } = -1;
        public float? PollutionStock { get; set; }
        public float? PollutionNet { get; set; }
        public bool IsTopPolluter { get; set; }
    }

    // Own tooltip rows. No path, interceptor identity or foreign settlement ID is exposed.
    public sealed class SettlementResourceSourceDto
    {
        public ulong SettlementGuid { get; set; }
        public bool Frozen { get; set; }
        public int Value { get; set; }
        public int LeechedResources { get; set; }
    }

    public sealed class ResourceReceiptDto
    {
        public int Cities { get; set; }
        public int Outposts { get; set; }
        public int Foreign { get; set; }
        public int Spy { get; set; }
        public int Leech { get; set; }
        public decimal? UnlockedBonusAccess { get; set; }
        public decimal? GameDifficultyAccess { get; set; }
        public List<SettlementResourceSourceDto> AccessesFromCities { get; set; }
        public List<SettlementResourceSourceDto> AccessesFromOutposts { get; set; }
    }

    public sealed partial class EmpireResourceStateDto
    {
        // Name emitted by the resource definition on this map, e.g. Resource01.
        public string MapResourceName { get; set; } = string.Empty;
        public string Name { get; set; }
        public string LocalizedName { get; set; }
        public bool IsStrategic { get; set; }
        public bool IsDiscovered { get; set; }
        public bool HasAppeared { get; set; }
        public bool? IsExtractionUnlocked { get; set; }
        public float? TotalAccessCount { get; set; }
        public decimal? TotalAccessCountExact { get; set; }
        // Despite their historical names these count access units, not hexes. The AI
        // synchronizer classifies the latter by a district index, not by current output.
        public int? DepositsInOwnTerritories { get; set; }
        public int? ExtractedInOwnTerritories { get; set; }
        // Legacy AI aggregate. Current player views expose the visible market offers.
        public int? BuyableAccesses { get; set; }
        public decimal? ProducedAccessCount { get; set; }
        public ResourceReceiptDto Receipt { get; set; }
        public float? ResourceDepositSupremacyRatio { get; set; }
        public decimal? ResourceDepositSupremacyRatioExact { get; set; }
        public string WondrousDefinitionName { get; set; } = string.Empty;
        public bool? WondrousTechnologyKnown { get; set; }
        public string WondrousTechnologyName { get; set; }
        public bool? WondrousTechnologyResearched { get; set; }
        // Native DepositAccessSumPerResources, only where the luxury tooltip discloses it.
        public int? WorldTotalDepositsCount { get; set; }
        public bool? HasResourceSupremacy { get; set; }
        // Older recordings carried a calculated threshold. New snapshots carry its inputs.
        public int? SupremacyRequiredCount { get; set; }
        public int? WondrousOwnerEmpireIndex { get; set; }
        public bool? IsWondrous { get; set; }
        public bool? HaveGodAccess { get; set; }
        public string ResourceFailureFlags { get; set; }
        public string UnlockInfo { get; set; }
        // NeedToBeUnlocked is static requirement metadata. Current unlock and
        // extraction permission are separate readings from this player's departments.
        public bool? NeedToBeUnlocked { get; set; }
        public bool? IsResourceUnlocked { get; set; }
        /// <summary>Native effect lines evaluated by Bridge for revealed resources (empty/absent on hidden or legacy recordings).</summary>
        public List<string> EffectLines { get; set; } = new List<string>();
        /// <summary>Native wondrous-effect lines evaluated by Bridge for revealed wondrous resources.</summary>
        public List<string> WondrousEffectLines { get; set; } = new List<string>();
    }

    public sealed class CultureAndCivicsState
    {
        public float? EnactCivicInfluenceCost { get; set; }
        public decimal? EnactCivicInfluenceCostExact { get; set; }
        public float? CancelCivicInfluenceCost { get; set; }
        public decimal? CancelCivicInfluenceCostExact { get; set; }
        public bool? CanAffordEnactCivic { get; set; }
        public bool? CanAffordCancelCivic { get; set; }
        public int? CulturallyControlledTerritoryCount { get; set; }
        public bool? AxesUnlocked { get; set; }
        public bool? CombinationUnlocked { get; set; }
        public string ActiveCombination { get; set; } = string.Empty;
        public List<IdeologicalAxisDto> IdeologicalAxes { get; set; } = new List<IdeologicalAxisDto>();
        public bool? CivicEffectsPopulatedByBridge { get; set; }
        public List<CivicStateDto> Civics { get; set; } = new List<CivicStateDto>();
        /// <summary>True includes a verified empty list. False means the pool could not be fully read. Null on older recordings.</summary>
        public bool? OsmosisListComplete { get; set; }
        public List<CulturalOsmosisDto> ActiveOsmosisEvents { get; set; } = new List<CulturalOsmosisDto>();
        public List<TerritoryBeliefDto> TerritoryCulturalSpheres { get; set; } = new List<TerritoryBeliefDto>();
    }

    public sealed class IdeologySectionDto
    {
        public string Orientation { get; set; } = string.Empty;
        public int SectionIndex { get; set; }
        public int Minimum { get; set; }
        public int Maximum { get; set; }
        public List<string> PublicDescriptors { get; set; } = new List<string>();
        /// <summary>Native effect lines evaluated by Bridge from section ApplyDescriptor / ApplyCostModifier definitions.</summary>
        public List<string> EffectLines { get; set; } = new List<string>();
    }

    public sealed class IdeologicalAxisDto
    {
        // A null list belongs to legacy recordings. Empty means this game's scale was unavailable.
        public List<IdeologySectionDto> Sections { get; set; }
        public string AxisName { get; set; }
        public string LocalizedAxisName { get; set; }
        public string OrientationName { get; set; }
        public int Value { get; set; }
        public int SectionIndex { get; set; }
        public bool IsActive { get; set; }
    }

    public sealed class CivicStateDto
    {
        public string DefinitionName { get; set; }
        public string LocalizedName { get; set; }
        public string Status { get; set; }
        public string ActiveChoiceName { get; set; }
        public string LocalizedActiveChoiceName { get; set; }
        public string ActivateFailureFlags { get; set; }
        // Per active civic. Null when the current cancellation check could not be bound.
        public string CancelFailureFlags { get; set; }
        public bool CanEnactNow { get; set; }
        // Source: viewer AI civic's current definition. Null distinguishes older recordings.
        public bool? IsReversible { get; set; }

        // Public definition references. Absence in older snapshots does not imply eligibility.
        public string RequiredCivic { get; set; } = string.Empty;
        public string ForbiddenCivic { get; set; } = string.Empty;
        public string MutuallyExclusiveCivic { get; set; } = string.Empty;
        public List<string> RequiredChoices { get; set; } = new List<string>();
        public List<string> ForbiddenChoices { get; set; } = new List<string>();
        public List<CivicChoiceDto> Choices { get; set; } = new List<CivicChoiceDto>();
    }

    public sealed class CivicChoiceDto
    {

        public int ChoiceIndex { get; set; }
        public string Name { get; set; }
        public string LocalizedName { get; set; }
        public string IdeologicalShift { get; set; } // archived recordings
        public string ShiftAxis { get; set; }
        public string LocalizedShiftAxis { get; set; }
        public int? ShiftDelta { get; set; }
        public List<string> EffectLines { get; set; } = new List<string>();
        public List<string> CostModifierLines { get; set; } = new List<string>();

    }

    public sealed class CulturalOsmosisDto
    {
        /// <summary>Native IsAChoice(). Passive events do not require a response.</summary>
        public bool? IsChoice { get; set; }
        public string PlayerEventId {get;set;}=string.Empty;
        /// <summary>Legacy recordings only. Current player orders use the opaque PlayerEventId.</summary>
        public int? PoolAllocationIndex { get; set; }
        /// <summary>Read-only native order validators for this recipient. Null means unavailable.</summary>
        public bool? PurchaseOrderValid {get;set;}
        public bool? DiscardOrderValid {get;set;}
        public int TerritoryIndex { get; set; }
        public int InfluencerEmpireIndex { get; set; }
        public string OsmosisType { get; set; }
        public int? Receiver { get; set; }
        public string ItemName { get; set; }
        public string CivicChoiceName { get; set; }
        public string EffectsDefinition { get; set; }
        public decimal? AcceptMoneyCostExact { get; set; }
        public decimal? DiscardInfluenceCostExact { get; set; }
        public decimal? DiscardScienceBoostExact { get; set; }
        public decimal? CivicsPublicOrderPenaltyExact { get; set; }
        // Archived free text. Current choices carry item, recipient and native price/flag fields.
        public string Details { get; set; }
        // The active receiver's own popup. Legacy frames only have the display string.
        public ulong SettlementGuid { get; set; }
        public float? AcceptMoneyCost { get; set; }
        public float? DiscardInfluenceCost { get; set; }
        public float? DiscardScienceBoost { get; set; }
        public float? CivicsPublicOrderPenalty { get; set; }
        public string AcceptFailureFlags { get; set; }
        public string DiscardFailureFlags { get; set; }
        public string DiscardTriggeringGrievanceType { get; set; }
        public bool? SpyingOsmosis { get; set; }
    }

    public sealed class TerritoryBeliefDto
    {
        public int TerritoryIndex { get; set; }
        [NativeSentinel("Native invalid or unjoined dominant belief index sentinel (-1 = none/unknown).")]
        public int DominantIndex { get; set; } = -1;
        // Locally produced strength for the owner's own belief, the value in
        // AdministrativeCenterInfo.CultureProduced or FaithProduced. A foreign
        // influencer's production is never substituted for local production.
        public decimal? OwnerStrengthExact { get; set; }
        public float? DominantStrength { get; set; }
        public decimal? DominantStrengthExact { get; set; }
        public int? ConversionDurationTurns { get; set; }
        public int? TurnsBeforeConversion { get; set; }
        [NativeSentinel("Native invalid or FoW-masked contestant belief index sentinel (-1 = none/unknown).")]
        public int ContestantBeliefIndex { get; set; } = -1;
        // Culture belief indices are not empire IDs. Only set after a successful viewer-specific lookup.
        [NativeSentinel("FoW-masked or unresolved contestant culture empire index sentinel (-1 = unknown).")]
        public int ContestantCultureEmpireIndex { get; set; } = -1;
        public bool? CanBeInfluenced { get; set; }
        public bool? CanProduceInfluence { get; set; }
    }

}
