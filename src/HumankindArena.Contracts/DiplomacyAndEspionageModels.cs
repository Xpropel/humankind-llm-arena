using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    // Read from the viewer's bilateral embassy, never the shared UI cursor. Linked empires
    // include only known contacts. Missing identities and unsupported reads remain null.
    public sealed partial class EmbassyConflictDto
    {
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown viewer).")]
        public int ViewerEmpireIndex { get; set; } = -1;
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown partner).")]
        public int PartnerEmpireIndex { get; set; } = -1;
        public string RelationState { get; set; }
        public string EffectiveState { get; set; }
        public string ExternalSubState { get; set; }
        public bool? OwnerIsLiege { get; set; }
        public int? KnownPartnerLiege { get; set; }
        public List<int> KnownPartnerVassals { get; set; }
        public string CrisisStatus { get; set; }
        public int? LastRefuserEmpireIndex { get; set; }
        public int? InternationalCrisisWinnerEmpireIndex { get; set; }
        public bool? MustAnswerEnforcedDemand { get; set; }
        public bool? HasStalled { get; set; }
        public bool? SurrenderSlotsRead { get; set; }
        public bool? DemandSourcesRead { get; set; }
        public int? TurnWhenLastTreatyProposed { get; set; }
        public DiplomaticPropositionDto Treaty { get; set; }
        public DiplomaticPropositionDto Agreement { get; set; }
    }

    /// <summary>
    /// A treaty proposition visible to the viewer, resolved from Simulation.TreatyInfo / PropositionInfo.
    /// </summary>
    public sealed class PendingTreatyPropositionDto
    {
        public string TreatyType { get; set; } = string.Empty;
        public string PropositionStatus { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        [NativeSentinel("Native invalid initiator empire index sentinel (-1 = unknown).")]
        public int InitiatorEmpireIndex { get; set; } = -1;
        [NativeSentinel("Native invalid signer empire index sentinel (-1 = unknown).")]
        public int SignerEmpireIndex { get; set; } = -1;
        public int TurnProposed { get; set; }
        public float? Bribe { get; set; }
        public decimal? BribeExact { get; set; }
    }

    public sealed partial class ViewerTradeNetworkDto
    {
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown viewer).")]
        public int ViewerEmpireIndex { get; set; } = -1;
        public List<TradeTerritoryDto> OwnTerritories { get; set; } = new List<TradeTerritoryDto>();
    }

    public sealed class TradeTerritoryDto
    {
        [NativeSentinel("Native invalid territory index sentinel (-1 = unknown).")]
        public int TerritoryIndex { get; set; } = -1;
        public string InternalRoadStatus { get; set; }
        // Negative means that the source row was missing, not a zero flow.
        [NativeSentinel("Native missing trade flow sentinel (-1 = source row unavailable, not zero).")]
        public int Imports { get; set; } = -1;
        [NativeSentinel("Native missing trade flow sentinel (-1 = source row unavailable, not zero).")]
        public int Exports { get; set; } = -1;
        public bool HasAccessLedger { get; set; }
        public List<InternalResourceAccessDto> Resources { get; set; } = new List<InternalResourceAccessDto>();
    }

    public sealed class InternalResourceAccessDto
    {
        public string ResourceName { get; set; }
        public int Accesses { get; set; }
    }

    public sealed partial class TradePartnerStateDto
    {
        public string TradeFailureFlags { get; set; } = string.Empty;
        public string RoadStatus { get; set; } = string.Empty;
        public bool IsLuxuryTradeAllowed { get; set; }
        public bool IsStrategicTradeAllowed { get; set; }
        public float? BaseUpkeep { get; set; }
        public decimal? BaseUpkeepExact { get; set; }
        public float? CurrentUpkeep { get; set; }
        public decimal? CurrentUpkeepExact { get; set; }
        public float? UpkeepPreview { get; set; }
        public decimal? UpkeepPreviewExact { get; set; }
        // False when EstimateUpkeep returned no usable basis. Null on older bridges.
        public bool? HasUpkeepPreview { get; set; }
        public float? IncreaseResourceUpkeep { get; set; }
        public decimal? IncreaseResourceUpkeepExact { get; set; }
        public float? DecreaseResourceUpkeep { get; set; }
        public decimal? DecreaseResourceUpkeepExact { get; set; }
        public float? BuyAllLuxuriesUpkeep { get; set; }
        public decimal? BuyAllLuxuriesUpkeepExact { get; set; }
        public float? BuyAllStrategicsUpkeep { get; set; }
        public decimal? BuyAllStrategicsUpkeepExact { get; set; }
        public bool? HasSharedResourcesDescriptor { get; set; }
        public List<TradedResourceOfferDto> Offers { get; set; } = new List<TradedResourceOfferDto>();
    }

    public sealed class TradeResourceSourceDto
    {
        public int Value { get; set; }
        public int ShortSupply { get; set; }
        public int LeechedResources { get; set; }
    }

    public sealed class TradedResourceOfferDto
    {
        public string ResourceType { get; set; } = string.Empty;
        public string ResourceName { get; set; } = string.Empty;
        public string LocalizedName { get; set; } = string.Empty;
        public bool IsStrategic { get; set; }
        public int AvailableCount { get; set; }
        public int PurchasedCount { get; set; }
        public int AffordableCount { get; set; }
        public int SharedCount { get; set; }
        public int OtherPurchasedCount { get; set; }
        // Scoped to the enclosing, known trade partner and this exact resource. Null means
        // unavailable, an empty list means no matching native rows in that collection.
        public List<TradeResourceSourceDto> ValidAccesses { get; set; }
        public List<TradeResourceSourceDto> FrozenAccesses { get; set; }
        // Legacy recordings only. New snapshots preserve the native components above.
        public int? ReceivedCount { get; set; }
        public decimal? NativeDeliveredAccessCount { get; set; }
        public bool? IsSharedExchange { get; set; }
        public string ExchangeRoadStatus { get; set; }
        public decimal? MoneyCostExact { get; set; }
        public float? MoneyCost { get; set; }
        public string IncreaseTradeFailures { get; set; } = string.Empty;
        public string DecreaseTradeFailures { get; set; } = string.Empty;
    }

    public sealed class ConsulateAgreementDto
    {
        public string AgreementType { get; set; } = string.Empty;
        public string State { get; set; } = string.Empty;
        [NativeSentinel("Native invalid initiator empire index sentinel (-1 = unknown).")]
        public int InitiatorEmpireIndex { get; set; } = -1;
        public int TurnActivated { get; set; }
    }

    public sealed class ConsulatePropositionDto
    {
        public string AgreementType { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        [NativeSentinel("Native invalid initiator empire index sentinel (-1 = unknown).")]
        public int InitiatorEmpireIndex { get; set; } = -1;
        [NativeSentinel("Native invalid signer empire index sentinel (-1 = unknown).")]
        public int SignerEmpireIndex { get; set; } = -1;
        public float? Bribe { get; set; }
        public decimal? BribeExact { get; set; }
        public int TurnProposed { get; set; }
    }

    public sealed class DiplomaticPropositionDto
    {
        public string Category { get; set; }
        public string Status { get; set; }
        [NativeSentinel("Native invalid initiator empire index sentinel (-1 = unknown).")]
        public int InitiatorEmpireIndex { get; set; } = -1;
        [NativeSentinel("Native invalid signer empire index sentinel (-1 = unknown).")]
        public int SignerEmpireIndex { get; set; } = -1;
        [NativeSentinel("Native invalid proposition turn sentinel (-1 = unknown).")]
        public int TurnProposed { get; set; } = -1;
        public int? TurnRefused { get; set; }
        public float? Bribe { get; set; }
        public decimal? BribeExact { get; set; }
    }

    public sealed partial class DiplomaticActionOptionDto
    {
        public string Action { get; set; }
        public bool IsAvailable { get; set; }
        public bool CanAfford { get; set; }
        public string FailureFlags { get; set; }
        public string DestinationState { get; set; }
        public string DestinationAgreements { get; set; }
        public bool HasWarSupportPreview { get; set; }
        public float? MoneyCost { get; set; }
        public decimal? MoneyCostExact { get; set; }
        public float? InfluenceCost { get; set; }
        public decimal? InfluenceCostExact { get; set; }
        public float? MyWarSupportGain { get; set; }
        public decimal? MyWarSupportGainExact { get; set; }
        public float? OtherWarSupportGain { get; set; }
        public decimal? OtherWarSupportGainExact { get; set; }
        // Exact values in the native action tooltip, never a transfer receipt.
        public decimal? OtherEmpiresLeverageGain { get; set; }
        public decimal? LocalWarScoreThatWillBeSaved { get; set; }
        public decimal? OtherWarScoreThatWillBeSaved { get; set; }
    }

    public sealed partial class GrievanceDto
    {
        public int Index { get; set; }
        // Allocator index in this viewer's outgoing demands. -1 means no confirmed join.
        [NativeSentinel("Native unlinked demand pool index sentinel (-1 = no confirmed demand join).")]
        public int LinkedDemandIndex {get;set;}=-1;
        public bool? Renounced {get;set;}
        public bool? OverridedByDemand {get;set;}
        public int AggrievedEmpireIndex { get; set; }
        public int OffenderEmpireIndex { get; set; }
        public string GrievanceType { get; set; }
        public string Status { get; set; }
        [NativeSentinel("Native invalid territory index sentinel (-1 = none/unknown).")]
        public int TargetTerritoryIndex { get; set; } = -1;
        // Public only for a target already present in this seat's own roster.
        // The engine's original reference stays inside the snapshot envelope.
        public ulong? TargetEntityGuid { get; set; }
        // Batch 1 (P0-A): raw DemandGain.GainType / GainParamName so renderers can resolve conditionally.
        public string TargetGainType { get; set; } = string.Empty;
        public string TargetGainParamName { get; set; } = string.Empty;
        // Monetary gain per grievance. Interop.DemandGain.GainParam is an Int32.
        public float? MoneyValue { get; set; }
        public decimal? MoneyValueExact { get; set; }
        public int TurnCreated { get; set; }
        public int? MaxDuration { get; set; }
        // Older recordings calculated this. Live views forward TurnWhenObserved and MaxDuration.
        public int? RemainingTurns { get; set; }
    }

    public sealed partial class DemandDto
    {
        public int Index { get; set; }
        public int InitiatorEmpireIndex { get; set; }
        public int TargetEmpireIndex { get; set; }
        public string GrievanceType { get; set; }
        public string Status { get; set; }
        [NativeSentinel("Native invalid territory index sentinel (-1 = none/unknown).")]
        public int TargetTerritoryIndex { get; set; } = -1;
        // Batch 1 (P0-A): raw DemandGain.GainType / GainParamName so renderers can resolve conditionally.
        public string TargetGainType { get; set; } = string.Empty;
        public string TargetGainParamName { get; set; } = string.Empty;
        // Monetary gain per grievance. Interop.DemandGain.GainParam is an Int32.
        public float? MoneyValue { get; set; }
        public decimal? MoneyValueExact { get; set; }
        [NativeSentinel("Native unset grievance count sentinel (-1 = unknown).")]
        public int GrievanceCount { get; set; } = -1;
        public float? ConversionGain { get; set; }
        public decimal? ConversionGainExact { get; set; }
        /// <summary>Cost quoted on this player's current surrender terms. Missing means no confirmed quote.</summary>
        public float? WarScoreCost { get; set; }
        public decimal? WarScoreCostExact { get; set; }
        public int TurnCreated { get; set; }
    }

    public sealed class MinorInvestmentTierDto
    {
        public string Currency { get; set; }
        public string Tier { get; set; }
        public float? Cost { get; set; }
        public decimal? CostExact { get; set; }
        public float? PatronageGain { get; set; }
        public decimal? PatronageGainExact { get; set; }
    }

    public sealed partial class EmbassyAccessDto
    {
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown viewer).")]
        public int ViewerEmpireIndex { get; set; } = -1;
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown partner).")]
        public int PartnerEmpireIndex { get; set; } = -1;
        public bool CanCrossTerritory { get; set; }
        public bool CanCrossCity { get; set; }
        public bool CanCrossBattle { get; set; }
        public bool CanJoinBattle { get; set; }
        public int BaseWarSupport { get; set; }
        [NativeSentinel("Native unset proposal timeout end turn sentinel (-1 = none/unknown).")]
        public int ProposalTimeoutEndTurn { get; set; } = -1;
        public float? AllOutWarStabilityPenalty { get; set; }
    }

    public sealed class MinorPatronageGroupDto
    {
        [NativeSentinel("Native invalid patronage group level sentinel (-1 = unknown).")]
        public int Level { get; set; } = -1;
        public int? RequiredStock { get; set; }
        public float? RequiredShare { get; set; }
        public decimal? RequiredShareExact { get; set; }
        public List<string> Treaties { get; set; } = new List<string>();
    }

    public sealed partial class RentableMercenaryArmyDto
    {
        public ulong ArmyGuid { get; set; }
        public int Column { get; set; }
        public int Row { get; set; }
        public float? CombatStrength { get; set; }
        public decimal? CombatStrengthExact { get; set; }
        public int UnitCount { get; set; }
        public float? RentCost { get; set; }
        public decimal? RentCostExact { get; set; }
        public bool? LiveRentQuote { get; set; }
        public string RentFailureFlags { get; set; } = string.Empty;
        public bool? CanRentNow { get; set; }
    }

    public sealed partial class InternationalCivicVoteDto
    {
        public string CivicName { get; set; } = string.Empty;
        public string State { get; set; } = string.Empty;
        public int TurnBegin { get; set; }
        public int TurnEnd { get; set; }
        [NativeSentinel("Native invalid session leader empire index sentinel (-1 = unknown).")]
        public int SessionLeaderEmpireIndex { get; set; } = -1;
        public bool MyBallotKnown { get; set; }
        [NativeSentinel("Native uncommitted/unknown civic ballot choice sentinel (-1 = none/unknown).")]
        public int MyChoiceIndex { get; set; } = -1;
    }

    public sealed partial class InternationalCrisisVoteDto
    {
        public string State { get; set; } = string.Empty;
        [NativeSentinel("Native invalid declarator empire index sentinel (-1 = unknown).")]
        public int DeclaratorEmpireIndex { get; set; } = -1;
        [NativeSentinel("Native invalid targeted empire index sentinel (-1 = unknown).")]
        public int TargetedEmpireIndex { get; set; } = -1;
        public int TurnBegin { get; set; }
        public int TurnEnd { get; set; }
        public bool MyBallotKnown { get; set; }
        [NativeSentinel("Native uncommitted/unknown crisis ballot side sentinel (-1 = none/unknown).")]
        public int MySidedEmpireIndex { get; set; } = -1;
        public decimal? MySwayContributionExact { get; set; }
    }

    public sealed partial class IdeologicalConsensusDto
    {
        public int? MyContributionCount { get; set; }
        public int ConsensusIndex { get; set; }
        public string DefinitionName { get; set; } = string.Empty;
        public float? ContributionCount { get; set; }
        public decimal? ContributionCountExact { get; set; }
        public float? ContributionRequired { get; set; }
        public decimal? ContributionRequiredExact { get; set; }
        public float? GlobalConsensus { get; set; }
        public decimal? GlobalConsensusExact { get; set; }
        public string ActiveOrientationName { get; set; } = string.Empty;
    }
}
