namespace HumankindArena.Contracts
{
    public sealed class CutForestProgressDto
    {
        public decimal? Stock { get; set; }
        public decimal? GaugeSize { get; set; }
        public int? RemainingTurns { get; set; }
        public decimal? ProductionGain { get; set; }
        public decimal? SiegePointNet { get; set; }
        public decimal? PollutionGain { get; set; }
    }

    /// <summary>Native inputs for the owner's active annexation pin. No pool index or target identity.</summary>
    public sealed class OwnAnnexationProgressDto
    {
        public int? TurnAtStart { get; set; }
        public int? TotalTurns { get; set; }
        public int? ObservedTurn { get; set; }
    }

    public sealed partial class OwnArmyConditionDto
    {
        /// <summary>Same occupied formation and same set of own unit IDs in the AI and simulation rosters.
        /// Null means a comparable collection was unavailable. No unobserved IDs are included.</summary>
        public bool? OwnRosterVerified { get; set; }

        /// <summary>Current own ArmyInfo and ExtendedArmyInfo joint observation, absent outside CuttingForest.</summary>
        public CutForestProgressDto CutForest { get; set; }

        /// <summary>One verified active entry for this exact army, tile, territory and turn.</summary>
        public OwnAnnexationProgressDto Annexation { get; set; }
    }
}
