using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    /// <summary>
    /// Viewer-owned air squadron stealth, airfield link, patrol end-turn queue, and awake-state telemetry.
    /// Pure DTO extension on <see cref="SquadronCompleteState"/>: strictly null defaults, populated only for own squadrons.
    /// </summary>
    public sealed partial class SquadronCompleteState
    {
        public decimal? OwnStealthValueExact { get; set; }
        public decimal? OwnStealthMaxExact { get; set; }
        public decimal? OwnStealthRegenExact { get; set; }
        public int? OwnTurnsToReplenishStealth { get; set; }
        public int? OwnTurnsToDepleteStealth { get; set; }
        public string OwnStealthRegenFailures { get; set; }
        public string OwnUncoveredCauseFlags { get; set; }
        public ulong? OwnAirfieldDistrictGuid { get; set; }
        public string OwnAirfieldStatus { get; set; }
        public string OwnAirfieldInactiveFlags { get; set; }
        public List<ulong> OwnPatrolQueuedUnitGuids { get; set; }
        public string OwnAwakeState { get; set; }
        public ulong? AircraftCarrierArmyGuid { get; set; }
        public int? MaxUnitCapacity { get; set; }
        public string OwnSquadronType { get; set; }
        public bool? CanFlyWholeSquadronNow { get; set; }
        public List<int> OwnPatrolCoveredTerritoryIndices { get; set; }
    }
}
