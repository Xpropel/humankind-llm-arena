namespace HumankindArena.Contracts
{
    public sealed partial class OwnArmyConditionDto
    {
        public FormationCareQuote HealQuote { get; set; }
        public FormationCareQuote UpgradeQuote { get; set; }
    }

    // One native action-panel quote. A partial resource selection prices only
    // its members. With no eligible members the game quotes all candidates.
    public sealed class FormationCareQuote
    {
        public decimal? MoneyExact { get; set; }
        public bool? EnoughMoney { get; set; }
        public bool? EnoughStrategicForOne { get; set; }
        public ulong[] ResourceEligibleUnitIds { get; set; }
    }
}
