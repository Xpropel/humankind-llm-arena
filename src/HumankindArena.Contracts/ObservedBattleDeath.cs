namespace HumankindArena.Contracts
{
    // The native attack report is private. Only the player's own unit and the
    // previously selected visible contact can appear in the receipt.
    public sealed class ObservedBattleDeath
    {
        public string ActionId { get; set; }
        public string OrderType { get; set; }
        public BattleCellRequest Selection { get; set; }
        public ulong OwnUnitGuid { get; set; }
        public int? AttackOrigin { get; set; }
        public int? ObservedAtFrame { get; set; }
        public bool? IsDead { get; set; }
    }
}
