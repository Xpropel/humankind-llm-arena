namespace HumankindArena.Contracts
{
    // Round 4C: extended viewer-scoped grievance validity, obsolescence payout, original parties
    // (KnowsMajor-gated), and incident tile coordinates (IsPositionExploredFor-gated).
    // RemainingTurns is declared on the primary partial class in MilitaryAndDiplomacyModels.cs.
    public sealed partial class GrievanceDto
    {
        public bool? IsCurrentlyValid { get; set; }
        public decimal? ObsoleteGainExact { get; set; }
        public int? OriginalOffenderEmpireIndex { get; set; }
        public int? OriginalVictimEmpireIndex { get; set; }
        public int? TileIndex { get; set; }
        public int? Column { get; set; }
        public int? Row { get; set; }
    }
}
