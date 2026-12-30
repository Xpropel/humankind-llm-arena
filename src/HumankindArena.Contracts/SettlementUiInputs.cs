namespace HumankindArena.Contracts
{
    public sealed partial class SettlementCompleteState
    {
        // Native list length verified against the owner's synchronized queue.
        // An empty DTO list on its own cannot establish that the city is idle.
        public int? ObservedConstructionQueueLength { get; set; }
    }

    /// <summary>Own settlement only. A missing row stays absent, distinct from a measured zero.</summary>
    public sealed class SettlementUiInputsDto
    {
        public int AssignedPopulation { get; set; }
        public int ExtensionDistrictsInConstructionCount { get; set; }
        public int? AffinityModeRemainingActiveDuration { get; set; }
        public int TradeRoadCount { get; set; }
        public int DistanceWithCapital { get; set; }
        public string FortificationImprovementDefinitionName { get; set; }
        public string CanBeAttachedToAnyCityFailures { get; set; }
        public string CanAttachAnyTerritoryFailures { get; set; }
        public string CanAbsorbAnyCitiesFailures { get; set; }
    }

    /// <summary>Independent EmpireInfo counters. They may overlap. CityCountingTowardCap is separate.</summary>
    public sealed class EmpireCityCountsDto
    {
        public int? ViewerEmpireIndex {get;set;}
        public int? Turn {get;set;}
        public int? SandboxFrame {get;set;}
        /// <summary>EmpireInfo.ArmyCount. This is separate from the number of returned formation rows.</summary>
        public int? ArmyCount {get;set;}
        public decimal? SettlementCount { get; set; }
        public decimal? CityCount { get; set; }
        public decimal? CityInConstructionCount { get; set; }
        public decimal? OccupiedCityCount { get; set; }
        public decimal? CapturedCityCount { get; set; }
    }

    public sealed class OccupiedCityObservationDto
    {
        public ulong SettlementGuid {get;set;}
        public int? TerritoryIndex {get;set;}
        public int? CenterTileIndex {get;set;}
        public int? ControllerEmpireIndex {get;set;}
        public int? OriginalEmpireIndex {get;set;}
        public bool? IsCaptured {get;set;}
    }
}
