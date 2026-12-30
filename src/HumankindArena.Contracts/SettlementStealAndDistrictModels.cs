using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    public sealed partial class SettlementCompleteState
    {
        /// <summary>
        /// True when an active Expansionist <c>ArmyStealTerritoryAction</c> targets this settlement's
        /// main or attached territory (from <c>Sandbox.ArmyOvertimeActionController.ArmyStealTerritoryActionAllocator</c>
        /// or <c>CityFlags.DistrictCenterBeingStolen</c>). False when observed and none active; null when unobserved.
        /// </summary>
        public bool? IsActivelyBeingStolen { get; set; }

        // Legacy aggregate fields. Current views keep the native inputs on each distinct operation.
        public int? ActiveStealRemainingTurns { get; set; }
        public int? ActiveStealTotalTurns { get; set; }

        /// <summary>
        /// Active Expansionist territory-steal entries targeting any territory of this settlement (main or attached).
        /// </summary>
        public List<ActiveTerritoryStealDto> ActiveTerritorySteals { get; set; } = new List<ActiveTerritoryStealDto>();
    }

    public sealed class ActiveTerritoryStealDto
    {
        [NativeSentinel("Native invalid territory index sentinel (-1 = unknown).")]
        public int TerritoryIndex { get; set; } = -1;
        [NativeSentinel("Native invalid tile index sentinel (-1 = unavailable).")]
        public int TileIndex { get; set; } = -1;
        public ulong? DistrictGuid { get; set; }
        /// <summary>Only present for an identified, visible army on this exact district tile.</summary>
        public ulong? StealingArmyGuid { get; set; }
        public int? StealerEmpireIndex { get; set; }
        public int? TurnAtStart { get; set; }
        public int? TotalTurns { get; set; }
        public int? ObservedTurn { get; set; }
        // Legacy recording only. No native remaining-turn field exists for this operation.
        public int? RemainingTurns { get; set; }
    }
}
