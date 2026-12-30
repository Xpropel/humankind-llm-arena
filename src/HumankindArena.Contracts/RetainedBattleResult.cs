using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    public sealed partial class MilitaryCompleteState
    {
        // Only reports received by this viewer and observed immediately before notification
        // cleanup. Historical evidence, never a pending acknowledgment or a new event.
        public List<RetainedBattleResult> RetainedBattleResults { get; set; } = new List<RetainedBattleResult>();
    }

    public sealed class RetainedBattleResult
    {
        public string GameId { get; set; }
        public string LoadId { get; set; }
        public int? ViewerEmpireIndex { get; set; }
        public int? NotificationId { get; set; }
        public int? ObservedAtTurn { get; set; }
        public int? ObservedAtFrame { get; set; }
        public ulong BattleGuid { get; set; }
        public string OwnGroupRole { get; set; }
        public string GroupResult { get; set; }
        public string VictoryType { get; set; }
        public int? NumberOfRounds { get; set; }
        public bool? WasSiege { get; set; }
        public bool? WasAmbush { get; set; }
        public int? NumberOfOwnUnits { get; set; }
        // Null if individual participant rows could not be identified with this seat.
        public List<OwnBattleUnitResult> OwnUnits { get; set; }
    }

    public sealed class OwnBattleUnitResult
    {
        public int? EmpireIndex { get; set; }
        public ulong UnitGuid { get; set; }
        public decimal? HealthRatioBefore { get; set; }
        public decimal? HealthRatioAfter { get; set; }
        public bool? IsDead { get; set; }
    }
}
