namespace HumankindArena.Contracts
{
    /// <summary>Original FixedPoint values. A missing reading does not mean zero food.</summary>
    public sealed class CityGrowthDto
    {
        public decimal? Stock { get; set; }
        public decimal? Limit { get; set; }
        public decimal? Net { get; set; }
        public decimal? Gain { get; set; }
        public decimal? Loss { get; set; }
        public decimal? GainOrLoss { get; set; }
    }

    /// <summary>Original FixedPoint conversions for one owned settlement. No missing source implies a zero.</summary>
    public sealed class CityYieldsExactDto
    {
        public decimal? FoodProduced { get; set; }
        public decimal? Industry { get; set; }
        public decimal? Money { get; set; }
        public decimal? Science { get; set; }
        public decimal? Faith { get; set; }
        public decimal? ProductionNetBeforeAffinityBonus { get; set; }
        public decimal? ScienceNetBeforeAffinityBonus { get; set; }
        public decimal? Population { get; set; }
        public decimal? PopulationLimit { get; set; }
        public decimal? PopulationConsumption { get; set; }
        public decimal? MaxPopulationGainedPerTurn { get; set; }
        public decimal? StabilityCurrent { get; set; }
        public decimal? StabilityTarget { get; set; }
        public decimal? Fortification { get; set; }
        public decimal? PublicOrderGainInPercent { get; set; }
    }

    /// <summary>Current viewer's settlement only. Null means unavailable, including legacy snapshots.</summary>
    public sealed class SettlementLiveMeasuresDto
    {
        // GrowthNet is the food balance. TurnEndPass_CollectGrowth collects GrowthGain + GrowthLoss.
        public CityYieldsExactDto ExactYields { get; set; }
        public decimal? ProductionNetAfterAffinityBonusesExact { get; set; }
        public decimal? ScienceNetAfterAffinityBonusesExact { get; set; }
        public decimal? SumOfFaithInSettlementExact { get; set; }
        public decimal? MilitaryConsumptionExact { get; set; }
        public float? ProductionNetAfterAffinityBonuses { get; set; }
        public float? ScienceNetAfterAffinityBonuses { get; set; }
        public CityGrowthDto Growth { get; set; }
        public float? GrowthGainOrLoss { get; set; }
        public float? GrowthGain { get; set; }
        public float? GrowthLoss { get; set; }
        public float? LastPopulationDeltaFromGrowth { get; set; }
        public float? MaxPopulationLostPerTurn { get; set; }
        public float? UnemployedPopulation { get; set; }
        public float? QueuedPopulation { get; set; }
        public float? InvestedPopulation { get; set; }
        public float? MilitaryPopulationShare { get; set; }
        public float? MilitaryConsumption { get; set; }
        public float? TotalConsumption { get; set; }
        public float? TerritoryExtensionInstability { get; set; }
        public float? StabilityPerStationedUnit { get; set; }
        public float? PublicOrderMinimum { get; set; }
        public float? PublicOrderMaximum { get; set; }
        public float? PublicOrderPositiveTrend { get; set; }
        public float? PublicOrderNegativeTrend { get; set; }
        public float? FollowerCount { get; set; }
        public float? NonFollowerCount { get; set; }
        public float? StateReligionTerritoryCount { get; set; }
        public float? StabilityImpactPerNonFollower { get; set; }
        public float? FaithPerFollowerBonus { get; set; }
        public float? SumOfFaithInSettlement { get; set; }
        public float? PollutionNet { get; set; }
        public float? PublicOrderGainInPercent { get; set; }
        public float? GrowthGainInPercent { get; set; }
        /// <summary>DepartmentOfTheInterior.GetSettlementPublicOrderGain, in points per turn.</summary>
        public decimal? NativePublicOrderGainPoints { get; set; }

        // Archive-only value in points. Live SettlementInfo provides PublicOrderGainInPercent.
        // An improvement preview's PublicOrderGain is a different, hypothetical effect.
        public float? PublicOrderGain { get; set; }
        public bool? IsInCrisis { get; set; }
        public decimal? CrisisProgressionDelayExact { get; set; }
        public decimal? BadEventProbabilityMultiplierExact { get; set; }
    }
}
