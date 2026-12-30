namespace HumankindArena.Contracts
{
    public sealed partial class SettlementCompleteState
    {
        /// <summary>Native <c>ConstructionQueue.LastConstructionInfo.ConstructionDefinitionName</c> (null when unobserved or none completed).</summary>
        public string LastConstructionDefinitionName { get; set; }
        /// <summary>Native <c>ConstructionQueue.LastConstructionInfo.TileIndex</c> (null when unobserved or none completed).</summary>
        public int? LastConstructionTileIndex { get; set; }
        /// <summary>Native <c>Settlement.CityFlags &amp; (CityFlags)128</c> set when <c>ExecuteConstructibleAction_RazeDistrict</c> targets the city's main borough (null when unobserved).</summary>
        public bool? MainBoroughRazedFlag { get; set; }
    }
}
