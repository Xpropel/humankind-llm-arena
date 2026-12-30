namespace HumankindArena.Contracts
{
    // Local operator archive only. This record never appears in a player
    // observation, a command, an HTTP result or a match configuration.
    public sealed class ExperimentSiege
    {
        public string PreparationId { get; set; }
        public string GameId { get; set; }
        public string LoadId { get; set; }
        public int? Turn { get; set; }
        public int? EmpireIndex { get; set; }
        public string ActionId { get; set; }
        public string OrderType { get; set; }
        public ulong? BattleGuid { get; set; }
        public string OwnGroupRole { get; set; }
        public string OwnResult { get; set; }
        public string VictoryType { get; set; }
        public string BattleState { get; set; }
        public int? EntryFrame { get; set; }
        public int? FinishFrame { get; set; }
        public int? NotificationId { get; set; }
    }
}
