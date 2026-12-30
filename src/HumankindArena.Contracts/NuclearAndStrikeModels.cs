using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    public sealed partial class NuclearStrikeDto
    {
        /// <summary>Launcher unit GUID, strictly populated only when InstigatorEmpireIndex == viewer; null otherwise.</summary>
        public ulong? OwnLauncherUnitGuid { get; set; }
        public bool? IsFirst { get; set; }
        public bool? IsFirstCapital { get; set; }
        public bool? IsCanceled { get; set; }
    }

    public sealed partial class OwnStrikeReport
    {
        public bool? WasInDogfight { get; set; }
        public decimal? OwnHealthLostExact { get; set; }
        public decimal? OwnCombatStrengthLostExact { get; set; }
        public int? OwnLostCitiesCount { get; set; }
        public int? OwnLostTerritoriesCount { get; set; }
        public int? OwnLostTradeRoadsCount { get; set; }
    }

    public sealed class NuclearReadinessUnitDto
    {
        public ulong UnitGuid { get; set; }
        public string FailureFlags { get; set; }
        public bool? CanLaunch { get; set; }
    }

    public sealed class NuclearReadinessPreviewDto
    {
        public ulong SquadronGuid { get; set; }
        public List<NuclearReadinessUnitDto> Units { get; set; }
        public int? TargetTileIndex { get; set; }
        public int? TargetColumn { get; set; }
        public int? TargetRow { get; set; }
        public bool? TargetExists { get; set; }
        public string TargetFailureFlags { get; set; }
        public bool? CanStrikeTarget { get; set; }
        public bool? WillDeclareWar { get; set; }
    }
}
