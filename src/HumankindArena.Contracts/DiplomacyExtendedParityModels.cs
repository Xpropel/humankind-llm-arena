using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    public sealed partial class MajorDiplomaticRelationDto
    {
        // Opponent War Support parity (strictly gated on IsFullyKnown == true; null when unavailable or partial contact).
        public decimal? TheirWarSupportDeltaOverTimeExact { get; set; }
        public decimal? TheirWarSupportDeltaInstantExact { get; set; }
        public decimal? TheirWarSupportMaximumExact { get; set; }
        public decimal? TheirBaseWarSupportExact { get; set; }
        public float? TheirTurnsBeforeOutOfWarSupport { get; set; }
        public bool? IsDefaultMoralActive { get; set; }
        public decimal? LowMoralNotificationThresholdExact { get; set; }

        // Consulate live leverage economy & active agreement bonuses (from viewer's Simulation.DiplomaticAmbassy).
        public decimal? LeverageActionPointNetExact { get; set; }
        public decimal? LeverageBonusFromExploitedConsulateExact { get; set; }
        public decimal? SharedTechnologyCostReductionFactorExact { get; set; }
        public decimal? SharedDiplomatLeverageFactorExact { get; set; }
        public decimal? DestroyConsulateMoneyPenaltyExact { get; set; }
        public decimal? SphereAgreementFoodBonusExact { get; set; }
        public decimal? SphereAgreementProductionBonusExact { get; set; }
        public decimal? MarkArmiesUnwelcomedDurationExact { get; set; }
        public int? LastTurnInExpelArmyLeverageAction { get; set; }
    }

    public sealed partial class MinorFactionRelationDto
    {
        public string HomeStatus { get; set; }
        public bool? CanAttackViewer { get; set; }
        public bool? HasActiveViewerPatronage { get; set; }
        public List<IdeologicalAxisDto> IdeologicalAxes { get; set; }
        public List<MinorPatronRankDto> KnownPatronLeaderboard { get; set; }
        public List<MinorCompetitorTreatyDto> KnownCompetitorTreaties { get; set; }
        public MinorActiveTreatyYieldsDto ActiveTreatyYields { get; set; }
        public Dictionary<string, decimal> EnactTreatyBaseCostsWithoutProximity { get; set; }
    }

    public sealed partial class RentableMercenaryArmyDto
    {
        public List<MercenaryUnitSummaryDto> Units { get; set; }
        public bool? IsDefenderArmy { get; set; }
        public int? RentDurationTurns { get; set; }
    }

    public sealed class MinorPatronRankDto
    {
        [NativeSentinel("Native unassigned patronage leaderboard rank sentinel (-1 = unranked/unknown).")]
        public int Rank { get; set; } = -1;
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown).")]
        public int EmpireIndex { get; set; } = -1;
        public bool IsViewer { get; set; }
        public bool? HasActivePatronage { get; set; }
        public decimal? PatronageStockExact { get; set; }
        public decimal? PatronageShareExact { get; set; }
        public decimal? PatronageNetExact { get; set; }
        public int? PatronageLevelApplied { get; set; }
    }

    public sealed class MinorCompetitorTreatyDto
    {
        public string Treaty { get; set; } = string.Empty;
        public List<int> KnownMajorEmpireIndices { get; set; } = new List<int>();
    }

    public sealed class MinorActiveTreatyYieldsDto
    {
        public decimal? MoneyGainForMajorExact { get; set; }
        public decimal? ResearchGainForMajorExact { get; set; }
        public decimal? InfluenceGainForMajorExact { get; set; }
        public decimal? TradeCostMultiplierExact { get; set; }
        public decimal? RentCostMultiplierExact { get; set; }
        public decimal? IdeologicalAxisModifierNetExact { get; set; }
        public decimal? AgentPatronageBonusExact { get; set; }
        public decimal? TradingPatronageBonusExact { get; set; }
        public decimal? RentArmyPatronageBonusExact { get; set; }
    }

    public sealed class MercenaryUnitSummaryDto
    {
        public string DefinitionName { get; set; } = string.Empty;
        public string LocalizedName { get; set; } = string.Empty;
        public float? HealthPercent { get; set; }
        public decimal? CombatStrengthExact { get; set; }
    }

    public sealed class SharedUnitOptionDto
    {
        public string UnitDefinitionName { get; set; } = string.Empty;
        public string LocalizedName { get; set; } = string.Empty;
        public bool IsAvailable { get; set; }
        public bool IsProhibited { get; set; }
        public bool? IsAir { get; set; }
        public bool? IsNaval { get; set; }
        public bool? IsVehicle { get; set; }
        public decimal? CombatStrengthExact { get; set; }
        public decimal? BaseStrengthExact { get; set; }
        public decimal? LandSpeedExact { get; set; }
        public decimal? NavalSpeedExact { get; set; }
        public decimal? AttackRangeExact { get; set; }
        public decimal? VisionRangeExact { get; set; }
        public decimal? UnitUpkeepExact { get; set; }
        public decimal? AntiAirCombatStrengthExact { get; set; }
    }

    public sealed class SharedUnitsPreviewDto
    {
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown viewer).")]
        public int ViewerEmpireIndex { get; set; } = -1;
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown partner).")]
        public int OtherEmpireIndex { get; set; } = -1;
        public List<SharedUnitOptionDto> Units { get; set; } = new List<SharedUnitOptionDto>();
    }
}
