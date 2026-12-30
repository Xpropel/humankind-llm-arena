namespace HumankindArena.Contracts
{
    /// <summary>
    /// Operator-only attribution record for <c>OrderBattleResultAcknowledge</c> (Order 137).
    /// Distinguishes <c>"PlayerTool"</c> vs <c>"SystemZeroRenderShim"</c>; never injected
    /// into any player view, prompt, or panel.
    /// </summary>
    public sealed class BattleResultAckAttributionDto
    {
        public string GameId { get; set; }
        public string LoadId { get; set; }
        public int? Turn { get; set; }
        public int? SandboxFrame { get; set; }
        public ulong BattleGuid { get; set; }
        public int EmpireIndex { get; set; }
        public int OrderId { get; set; }
        public string Initiator { get; set; }
        public string ActionId { get; set; }
        public long UtcMs { get; set; }
    }
}
