using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    public sealed class DiplomaticDetailRequest
    {
        [NativeSentinel("Unset viewer empire index sentinel (-1 = unknown/unbound).")]
        public int Viewer { get; set; } = -1;
        [NativeSentinel("Unset partner empire index sentinel (-1 = unknown/unbound).")]
        public int Partner { get; set; } = -1;
        public string GameId { get; set; } = string.Empty;
        public string LoadId { get; set; } = string.Empty;
        [NativeSentinel("Unset turn sentinel (-1 = unknown/unbound).")]
        public int Turn { get; set; } = -1;
        public string Kind { get; set; } = string.Empty; // "warscore" | "morale" | "shared_units"
    }

    public sealed class WarScoreSideBreakdownDto
    {
        [NativeSentinel("Native invalid side empire index sentinel (-1 = unknown).")]
        public int EmpireIndex { get; set; } = -1;
        [NativeSentinel("Native invalid opponent empire index sentinel (-1 = unknown).")]
        public int OpponentEmpireIndex { get; set; } = -1;
        public decimal? TotalWarScoreExact { get; set; }
        public decimal MoralExact { get; set; }
        public decimal MoralAtWarStartExact { get; set; }
        public decimal FromDemandsExact { get; set; }
        public int DemandsCount { get; set; }
        public decimal FromCapturedCitiesExact { get; set; }
        public int CapturedCityTerritoriesCount { get; set; }
        public decimal FromPreviousWhitePeaceExact { get; set; }
        public decimal? WarScoreGlobalMultiplierExact { get; set; }
    }

    public sealed class MoraleDeltaLineDto
    {
        public string InfluenceCode { get; set; } = string.Empty;
        public int? Occurrences { get; set; }
        public decimal ValueExact { get; set; }
        public string Label { get; set; } = string.Empty;
    }

    public sealed class MoraleSideBreakdownDto
    {
        [NativeSentinel("Native invalid side empire index sentinel (-1 = unknown).")]
        public int EmpireIndex { get; set; } = -1;
        [NativeSentinel("Native invalid opponent empire index sentinel (-1 = unknown).")]
        public int OpponentEmpireIndex { get; set; } = -1;
        public decimal MoraleExact { get; set; }
        public decimal MaxMoraleExact { get; set; }
        public decimal DefaultMoraleExact { get; set; }
        public decimal BonusDefaultMoraleFromAffinityExact { get; set; }
        public decimal DeltaOverTimeTotalExact { get; set; }
        public List<MoraleDeltaLineDto> OverTimeLines { get; set; } = new List<MoraleDeltaLineDto>();
        public decimal DeltaInstantTotalExact { get; set; }
        public List<MoraleDeltaLineDto> InstantLines { get; set; } = new List<MoraleDeltaLineDto>();
        public decimal? MoraleDeltaMultiplierExact { get; set; }
    }

    public sealed class DiplomaticDetailResponse
    {
        public DiplomaticDetailRequest Selection { get; set; }
        [NativeSentinel("Native invalid SandboxFrame sentinel (-1 = unavailable/unpopulated).")]
        public int SandboxFrame { get; set; } = -1;
        public WarScoreSideBreakdownDto MyWarScore { get; set; }
        public WarScoreSideBreakdownDto TheirWarScore { get; set; }
        public MoraleSideBreakdownDto MyMorale { get; set; }
        public MoraleSideBreakdownDto TheirMorale { get; set; }
        public SharedUnitsPreviewDto SharedUnits { get; set; }
    }
}
