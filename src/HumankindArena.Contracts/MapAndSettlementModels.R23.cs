namespace HumankindArena.Contracts
{
    public sealed partial class DistrictCompleteState
    {
        /// <summary>Native DistrictDefinition.IsHolySite (true for physical Holy Sites and holy-site Wonders); null on legacy snapshots.</summary>
        public bool? IsHolySite { get; set; }

        /// <summary>Native ConstructibleDefinition.ConstructibleType name (e.g. "HolySite", "ArtificialWonder", "Extension"); null on legacy snapshots.</summary>
        public string ConstructibleType { get; set; }

        /// <summary>Native ExtensionDistrictDefinition.ExtractResource; null on non-extension districts or legacy snapshots.</summary>
        public bool? ExtractResource { get; set; }

        /// <summary>Native ExtensionDistrictDefinition.IsWondrous (WondrousResourceType != Count); null on non-extension districts or legacy snapshots.</summary>
        public bool? IsWondrous { get; set; }

        /// <summary>Native DistrictDefinition.PointOfInterestPrerequisite.Constraint name; null on legacy snapshots.</summary>
        public string ExtractorPoiConstraint { get; set; }

        /// <summary>Native resource definition name resolved from POI prerequisite or WondrousResourceType; null when not a resource-specific extractor.</summary>
        public string ExtractorResourceName { get; set; }
    }
}
