namespace HumankindArena.Contracts
{
    public sealed partial class EmpireWideConstructionDto
    {
        /// <summary>Native DistrictDefinition.IsHolySite; null on legacy snapshots.</summary>
        public bool? IsHolySite { get; set; }

        /// <summary>Native ConstructibleDefinition.ConstructibleType name (e.g. "HolySite", "ArtificialWonder"); null on legacy snapshots.</summary>
        public string ConstructibleType { get; set; }
    }

    public sealed partial class NationalProjectDefinitionDto
    {
        /// <summary>Native synchronous L1 exclusion radius evaluated for this viewer/definition (zero-iteration fallback when unbuilt); null when unavailable or legacy.</summary>
        public int? ExclusionRadius { get; set; }

        /// <summary>Native L1 production cost evaluated for this national project level; null when unavailable or legacy.</summary>
        public decimal? ProductionCostExact { get; set; }
    }
}
