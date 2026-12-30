namespace HumankindArena.Contracts
{
    /// <summary>
    /// v0.6.5 (P1-2 / SRC-020): one viewer-embassy leverage action attached to
    /// <see cref="MajorDiplomaticRelationDto.LeverageActions"/> (engine
    /// <c>DiplomaticEmbassy.LeverageActions[]</c> / <c>LastLeveragActionTurnPerAction[]</c>). These are
    /// the same "spend leverage points" options the human diplomacy screen shows for the viewer's own
    /// embassy; foreign embassies are never read for this surface.
    /// Fail-closed defaults: -1 / empty / false = unknown.
    /// </summary>
    public sealed class LeverageActionDto
    {
        /// <summary>Engine <c>DiplomaticConsulatAction</c> name (e.g. "ReduceWarSupport"); empty = unknown.</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>True only when the engine failure flags are empty for this action (usable now).</summary>
        public bool IsAvailable { get; set; }

        /// <summary>Engine <c>ConsulatActionFailureFlags</c> names; empty = none/unknown.</summary>
        public string FailureFlags { get; set; } = string.Empty;

        /// <summary>Engine <c>LeveragePointCost</c>. Missing amounts are null.</summary>
        public float? LeveragePointCost { get; set; }

        /// <summary>Engine <c>Value</c> (action-specific effect amount, e.g. war-support reduction); null = unknown.</summary>
        public float? Value { get; set; }
        public decimal? ValueExact { get; set; }
        public decimal? LeveragePointCostExact { get; set; }

        /// <summary>Engine <c>AppliedStatusName</c> (status applied by the action); empty = none/unknown.</summary>
        public string AppliedStatusName { get; set; } = string.Empty;

        /// <summary>Engine <c>Duration</c> of the applied effect (turns). Null when not reported.</summary>
        public int? DurationTurns { get; set; }

        /// <summary>
        /// Turn on which this action was last used (<c>LastLeveragActionTurnPerAction</c>); -1 = never/unknown.
        /// </summary>
        [NativeSentinel("Native LastLeveragActionTurnPerAction sentinel (-1 = never/unknown).")]
        public int LastUsedTurn { get; set; } = -1;

        /// <summary>Only present when supplied. ActionNotReady is a flag, not a countdown.</summary>
        public int? CooldownRemainingTurns { get; set; }
    }

    /// <summary>
    /// v0.6.5 (P1-2 / SRC-021): one bribe price row attached to
    /// <see cref="MajorDiplomaticRelationDto.BribeCosts"/> (engine
    /// <c>DiplomaticEmbassy.BribeCostPerTreatyType[]</c> /
    /// <c>BribeCostPerAgreementCategory[]</c>) so the LLM can budget "buy a treaty/vote".
    /// Fail-closed: -1 = unknown.
    /// </summary>
    public sealed class BribeCostDto
    {
        /// <summary>"TreatyType" | "AgreementCategory" | "" (unknown) - which engine array the row came from.</summary>
        public string CostKind { get; set; } = string.Empty;

        /// <summary>Engine enum name of the treaty type / agreement category; empty = unknown.</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>Index inside the engine array; -1 = unknown.</summary>
        [NativeSentinel("Native engine bribe array index sentinel (-1 = unknown).")]
        public int Index { get; set; } = -1;

        /// <summary>Engine bribe cost (Money). Missing amounts are null.</summary>
        public float? Cost { get; set; }
        public decimal? CostExact { get; set; }
    }

    /// <summary>
    /// v0.6.5 (P1-2 / SRC-020): one currently actionable grievance opportunity attached to
    /// <see cref="MajorDiplomaticRelationDto.GrievanceOpportunities"/>. Sources: engine
    /// <c>DiplomaticEmbassy.AvailableGrievances</c> /
    /// <c>AvailableDiplomaticGrievanceActions</c> / <c>RenounceGrievanceLeveragePoint</c>; the viewer
    /// can already see these grievances in the human diplomacy screen (public relation state).
    /// Fail-closed: -1 / empty / false = unknown.
    /// </summary>
    public sealed class GrievanceOpportunityDto
    {
        /// <summary>Engine grievance index; -1 = unknown.</summary>
        [NativeSentinel("Native invalid grievance index sentinel (-1 = unknown).")]
        public int GrievanceIndex { get; set; } = -1;

        /// <summary>Engine <c>DiplomaticGrievanceType</c> name; empty = unknown.</summary>
        public string GrievanceType { get; set; } = string.Empty;

        /// <summary>Engine <c>DiplomaticGrievanceCategory</c> name; empty = unknown.</summary>
        public string Category { get; set; } = string.Empty;

        /// <summary>Action the opportunity would issue (CreateDemand | RenounceGrievance | ...); empty = unknown.</summary>
        public string Action { get; set; } = string.Empty;

        /// <summary>True only when the action is proven usable now (failure flags empty).</summary>
        public bool IsAvailable { get; set; }

        /// <summary>Engine <c>DiplomaticGrievanceActionFailureFlags</c> names; empty = none/unknown.</summary>
        public string FailureFlags { get; set; } = string.Empty;

        /// <summary>Leverage / war-score cost the action would consume. No quote is available in this engine.</summary>
        public float? Cost { get; set; }

        /// <summary>Duration from the same grievance slot as TurnObserved.</summary>
        public int? MaxDuration { get; set; }

        /// <summary>Legacy estimate. Current player observations have no action cooldown field here.</summary>
        public int? CooldownTurns { get; set; }

        /// <summary>True when both signed deltas were evaluated. A real loss of one is valid.</summary>
        public bool HasMoralPreview { get; set; }

        /// <summary>Leverage credited on this action, separate from its cost. Null if unavailable.</summary>
        public float? LeveragePointGain { get; set; }
        public decimal? LeveragePointGainExact { get; set; }

        /// <summary>Observation turn of the source grievance. Prevents reusing another complaint's slot.</summary>
        [NativeSentinel("Native invalid grievance observation turn sentinel (-1 = unknown).")]
        public int TurnObserved { get; set; } = -1;

        /// <summary>Signed viewer war support delta for one action. See HasMoralPreview.</summary>
        public float? MoralGain { get; set; }
        public decimal? MoralGainExact { get; set; }

        /// <summary>Signed counterpart war support delta for one action. See HasMoralPreview.</summary>
        public float? OtherMoralGain { get; set; }
        public decimal? OtherMoralGainExact { get; set; }

        /// <summary>Engine <c>NumberOfUsableGrievances</c> behind this opportunity. Null if unknown.</summary>
        public int? NumberOfUsableGrievances { get; set; }
        /// <summary>True only for a checked member of the local UI's enabled batch.</summary>
        public bool? BatchAvailable {get;set;}
    }
}
