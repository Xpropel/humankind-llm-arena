namespace HumankindArena.Contracts
{
    public sealed partial class OwnStrikeReport
    {
        // Same viewer-scoped token as the actual published acknowledgment row.
        public string SourceReportId { get; set; }
    }

    // Client-side verification on one published frame. A later observation
    // can show a different roster or no longer contain this report.
    public sealed class ObservedAirMission
    {
        public string ActionId { get; set; }
        public string GameId { get; set; }
        public string LoadId { get; set; }
        public int? Turn { get; set; }
        public int? Viewer { get; set; }
        public int? ObservedAtFrame { get; set; }
        public string SourceReportId { get; set; }
        public ulong SquadronGuid { get; set; }
        public ulong[] OwnUnitIds { get; set; }
        public int? TileIndex { get; set; }
    }
}
