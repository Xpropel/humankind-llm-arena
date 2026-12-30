using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    /// <summary>Unsubmitted native gift, visible to its sender only. Review is an opaque freshness check.</summary>
    public sealed class OwnGiftDraftDto
    {
        public int Sender {get;set;}
        public int Recipient {get;set;}
        public decimal? Money {get;set;}
        public decimal? Influence {get;set;}
        public bool CancelOnly {get;set;}
        public List<ulong> Entities {get;set;}
        public string Review {get;set;}
    }

    public sealed class GiftPropositionDto
    {
        // Historical captures only. A live player never receives a global gift allocator index.
        public int? GiftPropositionIndex { get; set; }
        // Per-load, per-viewer proof used only to bind an answer to the observed bilateral gift.
        public string Review { get; set; }
        [NativeSentinel("Native invalid initiator empire index sentinel (-1 = unknown initiator).")]
        public int InitiatorEmpireIndex { get; set; } = -1;
        [NativeSentinel("Native invalid recipient empire index sentinel (-1 = unknown recipient/other empire).")]
        public int OtherEmpireIndex { get; set; } = -1;
        public string Status { get; set; } = string.Empty;
        public int ProposedAtTurn { get; set; }
        public bool IsInitiator { get; set; }
        public decimal? MoneyExact {get;set;}
        public decimal? InfluenceExact {get;set;}
        public float? MoneyCurrent { get; set; }
        public float? MoneyMax { get; set; }
        public decimal? MoneyMaxExact { get; set; }
        public float? InfluenceCurrent { get; set; }
        public float? InfluenceMax { get; set; }
        public decimal? InfluenceMaxExact { get; set; }
        public List<GiftEntityOptionDto> AvailableEntities { get; set; } = new List<GiftEntityOptionDto>();
    }

    public sealed class GiftEntityOptionDto
    {
        public ulong EntityGuid { get; set; }
        public string EntityName { get; set; } = string.Empty;
        public string GiftType { get; set; } = string.Empty;
        public bool IsIncluded { get; set; }
        public string FailureFlags { get; set; } = string.Empty;
    }

    public sealed class SurrenderPropositionDto
    {
        // Retain legacy file decoding only. The current wire representation cannot select a pool slot.
        [System.Runtime.Serialization.IgnoreDataMember]
        public int? PoolAllocationIndex { get; set; }
        public string OfferReference { get; set; }
        [NativeSentinel("Native invalid winner empire index sentinel (-1 = unknown winner).")]
        public int WinnerEmpireIndex { get; set; } = -1;
        [NativeSentinel("Native invalid loser empire index sentinel (-1 = unknown loser).")]
        public int LoserEmpireIndex { get; set; } = -1;
        [NativeSentinel("Native invalid empire-to-fill empire index sentinel (-1 = none/unknown).")]
        public int EmpireToFill { get; set; } = -1;
        // ProposeSurrender sets the turn and force flag on submission.
        // Editor slots do not initialize either value.
        public int? ProposedAtTurn { get; set; }
        public string Status { get; set; }
        // Source field on this viewer’s embassy. The engine routes edits to the voluntary slot first.
        public string EditorSlot { get; set; }
        public bool? ReceivesEdits { get; set; }
        // No private term ids or counts. A filtered offer cannot be signed.
        public bool? IncludedTermsComplete { get; set; }
        public float? WinnerWarScore { get; set; }
        public decimal? WinnerWarScoreExact { get; set; }
        public float? OverallDemandCost { get; set; }
        public decimal? OverallDemandCostExact { get; set; }
        // The game's demand switches use this property on the current editor.
        public bool? MustIncludeDemands { get; set; }
        public float? IncludedDemandCost { get; set; }
        public decimal? IncludedDemandCostExact { get; set; }
        public float? IncludedTerritoriesCost { get; set; }
        public decimal? IncludedTerritoriesCostExact { get; set; }
        public bool? IsForced { get; set; }
        public bool MoneyRetributionIncluded { get; set; }
        public int? MoneyRetributionCount { get; set; }
        public float? MoneyRetributionGainPer { get; set; }
        public decimal? MoneyRetributionGainPerExact { get; set; }
        public float? MoneyRetributionWarCostPer { get; set; }
        public decimal? MoneyRetributionWarCostPerExact { get; set; }
        public bool SubmissionIncluded { get; set; }
        public float? SubmissionWarCost { get; set; }
        public decimal? SubmissionWarCostExact { get; set; }
        public string SubmissionFailureFlags { get; set; } = string.Empty;
        public decimal? TotalIncludedWarCostExact { get; set; }
        public decimal? RemainingWarScoreExact { get; set; }
        public bool? BetterPropositionPossible { get; set; }
        public List<int> IncludedTerritoryIndices { get; set; } = new List<int>();
        public List<SurrenderTerritoryTermDto> TerritoryTerms { get; set; } = new List<SurrenderTerritoryTermDto>();
        public List<SurrenderDemandTermDto> DemandTerms { get; set; } = new List<SurrenderDemandTermDto>();
    }

    public sealed class SurrenderTerritoryTermDto
    {
        [NativeSentinel("Native invalid territory index sentinel (-1 = unknown).")]
        public int TerritoryIndex { get; set; } = -1;
        public bool Included { get; set; }
        public float? WarCost { get; set; }
        public decimal? WarCostExact { get; set; }
        public string Connectivity { get; set; } = string.Empty;
        public string FailureFlags { get; set; } = string.Empty;
        public int TargetedByDemandCount { get; set; }
    }

    public sealed partial class DemandDto
    {
        // Only on incoming rows. Index is then a seat-local selector, never the other empire's allocator slot.
        public string IncomingReference { get; set; }
    }

    public sealed class SurrenderDemandTermDto
    {
        // The same private binding as the corresponding incoming claim, never a native index.
        public string IncomingReference { get; set; }
        [NativeSentinel("Native invalid demand array index sentinel (-1 = unknown).")]
        public int DemandIndex { get; set; } = -1;
        public bool Included { get; set; }
        public string DemandGainType { get; set; } = string.Empty;
        public float? WarCostPerGrievance { get; set; }
        public decimal? WarCostPerGrievanceExact { get; set; }
        [NativeSentinel("Non-native unavailable grievance count sentinel (-1 = unknown; wire-compat, native count >= 0).")]
        public int NumberOfGrievances { get; set; } = -1;
        // Legacy recordings only. The editor's initialization cache can disagree
        // with the active claim shown by the native surrender panel.
        public bool? IsObsolete { get; set; }
        public decimal? MoneyGainedForObsolescence { get; set; }
        public string GrievanceType { get; set; }
        public string CurrentStatus { get; set; }
        public float? MoneyPerGrievance { get; set; }
        public decimal? MoneyPerGrievanceExact { get; set; }
        public bool? CurrentValidity { get; set; }
        [NativeSentinel("Native/bridge unset claim-created sentinel (-1 = none/unknown).")]
        public int ClaimCreated { get; set; } = -1;
        [NativeSentinel("Native invalid target territory index sentinel (-1 = none/unknown).")]
        public int TargetTerritoryIndex { get; set; } = -1;
        public string TargetGainParamName { get; set; }
        public decimal? MoneyAmount { get; set; }
        public float? ConversionGain { get; set; }
        public decimal? ConversionGainExact { get; set; }
    }
}
