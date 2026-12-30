using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    public sealed class CongressBallotTallyDto
    {
        [NativeSentinel("Native invalid ballot choice/side index sentinel (-1 = unknown).")]
        public int ChoiceIndex { get; set; } = -1;
        public decimal? TotalSwayExact { get; set; }
        public int VoterCount { get; set; }
        public List<int> KnownVoterEmpireIndices { get; set; } = new List<int>();
    }

    public sealed class CongressKnownBallotDto
    {
        [NativeSentinel("Native invalid voter empire index sentinel (-1 = unknown).")]
        public int EmpireIndex { get; set; } = -1;
        [NativeSentinel("Native invalid ballot choice/side index sentinel (-1 = unknown).")]
        public int ChoiceIndex { get; set; } = -1;
        public decimal? SwayContributionExact { get; set; }
    }

    public sealed partial class InternationalCivicVoteDto
    {
        public decimal? TotalSwayEquilibriumExact { get; set; }
        public List<CongressBallotTallyDto> ChoiceTallies { get; set; } = new List<CongressBallotTallyDto>();
        public List<CongressKnownBallotDto> KnownBallots { get; set; } = new List<CongressKnownBallotDto>();
    }

    public sealed partial class InternationalCrisisVoteDto
    {
        // Historical archives only. A live selection binds visible principals and the interval.
        public int? PoolAllocationIndex { get; set; }
        public decimal? TotalSwayEquilibriumExact { get; set; }
        public bool? IsWaitingForResult { get; set; }
        public bool? IsWaitingForResultFromViewer { get; set; }
        public string LoserActionChosen { get; set; }
        public int? WinnerEmpireIndex { get; set; }
        public int? LoserEmpireIndex { get; set; }
        public List<CongressBallotTallyDto> SideTallies { get; set; } = new List<CongressBallotTallyDto>();
        public List<CongressKnownBallotDto> KnownBallots { get; set; } = new List<CongressKnownBallotDto>();
        public decimal? DeclaratorMoralExact { get; set; }
        public decimal? TargetedMoralExact { get; set; }
        public List<string> DemandSummaries { get; set; } = new List<string>();
    }

    public sealed partial class IdeologicalConsensusDto
    {
        public decimal? ActiveGlobalConsensusExact { get; set; }
        public int? ActiveSectionIndex { get; set; }
        public int? UnlockTurn { get; set; }
    }
}
