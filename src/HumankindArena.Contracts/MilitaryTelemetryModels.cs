namespace HumankindArena.Contracts
{
    /// <summary>
    /// R20 P2 tactical telemetry extensions for battles and sieges.
    /// Strictly nullable defaults so legacy snapshots and third-party projections stay fail-closed.
    /// </summary>
    public sealed partial class BattleCompleteState
    {
        /// <summary>Native <c>Battle.IsNavalBattle(battle)</c>; null for public pins or when unavailable.</summary>
        public bool? IsNavalBattle { get; set; }
    }

    public sealed partial class SiegeSummaryDto
    {
        /// <summary>Native <c>MainBesieger.DepartmentOfDefense.BestSiegeUnitDefinition.Name</c>; null for non-participants or when unavailable.</summary>
        public string NextSiegeEngineName { get; set; }

        /// <summary>Native <c>SiegeUnitHelper.GetSiegeUnitPointCost(bestDef, mainBesieger)</c>; null for non-participants or when unavailable.</summary>
        public decimal? NextSiegeEngineCost { get; set; }

        /// <summary>Native <c>Battle.siegeEnginesParticipant.UnitsCount</c>; null for non-participants or when unavailable.</summary>
        public int? SpawnedSiegeEngineCount { get; set; }
    }
}
