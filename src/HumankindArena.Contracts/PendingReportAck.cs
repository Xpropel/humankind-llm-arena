namespace HumankindArena.Contracts
{
    public sealed class PendingReportAck
    {
        // Present only for the current viewer's own delivered battle result pin.
        public ulong? ResultBattleGuid {get;set;}
        public int Viewer {get;set;}
        public int Turn {get;set;}
        public int? TileIndex {get;set;}
        public bool? OwnParticipationVerified {get;set;}
        public string Action {get;set;}
        public string Phase {get;set;}
        public string ReportId {get;set;}
    }
}
