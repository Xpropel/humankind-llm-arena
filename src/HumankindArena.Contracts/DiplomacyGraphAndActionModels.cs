using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    public sealed class DiplomaticBadgeDeltaDto
    {
        public string BadgeName { get; set; } = string.Empty;
        public int Delta { get; set; }
        public int? AfterLevel { get; set; }
    }

    public sealed class ThirdPartyRelationDto
    {
        [NativeSentinel("Native invalid third-party empire index sentinel (-1 = unknown).")]
        public int ThirdPartyEmpireIndex { get; set; } = -1;
        public string DiplomaticState { get; set; } = string.Empty;
        public string EffectiveState { get; set; } = string.Empty;
    }

    public sealed class KnownOccupiedCityDto
    {
        public string Name { get; set; } = string.Empty;
        [NativeSentinel("Native invalid territory index sentinel (-1 = unknown).")]
        public int TerritoryIndex { get; set; } = -1;
        public int? OccupierEmpireIndex { get; set; }
        public ulong? SettlementGuid { get; set; }
    }

    public sealed partial class DiplomaticActionOptionDto
    {
        public List<DiplomaticBadgeDeltaDto> MyBadgeDeltas { get; set; }
        public List<DiplomaticBadgeDeltaDto> PartnerBadgeDeltas { get; set; }
    }

    public sealed partial class EmbassyConflictDto
    {
        public List<ThirdPartyRelationDto> KnownThirdPartyRelations { get; set; }
    }

    public sealed partial class EmbassyAccessDto
    {
        public int? OwnedTradeRoadsCount { get; set; }
        public string CurrentAbilities { get; set; }
    }

    public sealed partial class DiplomacyCompleteState
    {
        /// <summary>Total per-turn Money tribute paid by viewer to viewer's liege across viewer's own settlements (sum of District.MoneyProducedForLiege). Null when viewer is sovereign or unreadable.</summary>
        public decimal? VassalTributePaidToLiegeExact { get; set; }

        /// <summary>Total per-turn Money tribute received by viewer as liege across viewer's own known living vassals' settlements (sum of District.MoneyProducedForLiege). Null when viewer has no vassals or unreadable.</summary>
        public decimal? LiegeTributeReceivedFromVassalsExact { get; set; }
    }

    public sealed partial class MajorDiplomaticRelationDto
    {
        public bool? CanLaunchNuclearStrike { get; set; }
        public int? KnownPartnerCityTerritoryCount { get; set; }
        public int? KnownPartnerOccupiedCityTerritoryCount { get; set; }
        public List<KnownOccupiedCityDto> KnownPartnerOccupiedCities { get; set; } = new List<KnownOccupiedCityDto>();
        public int? KnownPartnerVassalCityTerritoryCount { get; set; }
        public decimal? SubmissionCostExact { get; set; }
        /// <summary>Per-turn Money tribute between viewer and this empire (paid by viewer if partner is viewer's liege; received by viewer if partner is viewer's vassal). Null for non-vassal/non-liege or third parties.</summary>
        public decimal? VassalTributeMoneyPerTurnExact { get; set; }
    }
}
