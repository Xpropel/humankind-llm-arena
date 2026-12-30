using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    /// <summary>
    /// v0.6.5 (P1-6 / SRC-050): viewer-owned empire UI facts attached to
    /// <see cref="TurnMetaAndVictoryState.EmpireInfo"/>. Data source is the allowed global
    /// <c>GameSnapshot.Data.EmpireInfo</c> for the viewer's OWN empire only (the same data the human
    /// empire screens show) - foreign EmpireInfo is never read for these fields. Zero fairness risk;
    /// four-empire symmetric reads.
    /// Nullable measurements distinguish unknown from zero. Empty lists mean none or unavailable.
    /// </summary>
    public sealed class EmpireInfoExtraDto
    {
        /// <summary>Engine <c>EmpireInfo.CurrentAgentCount</c> (agent slots in use); null = unknown.</summary>
        public float? CurrentAgentCount { get; set; }
        public decimal? CurrentAgentCountExact { get; set; }

        /// <summary>Engine <c>EmpireInfo.OverallAgentCount</c> (agent slots unlocked); null = unknown.</summary>
        public float? OverallAgentCount { get; set; }
        public decimal? OverallAgentCountExact { get; set; }

        // Absent on older archives. Zero stock is meaningful, so keep missing values distinct.
        public float? PopulationTotal { get; set; }
        public decimal? PopulationTotalExact { get; set; }
        public float? KnowledgeStock { get; set; }
        public decimal? KnowledgeStockExact { get; set; }
        public float? ArmyReinforcementCap { get; set; }
        public decimal? ArmyReinforcementCapExact { get; set; }
        public string NavalTransportName { get; set; } = string.Empty;
        public string MilitiaUnitName { get; set; } = string.Empty;
        public string FameTrend { get; set; } = string.Empty;
        public int? RankSinceTurn { get; set; }
        public int? BaselineRank { get; set; }
        public int? BaselineTurn { get; set; }

        /// <summary>
        /// Engine <c>EmpireInfo.AvailableSiegeUnit</c> (the siege unit the viewer can currently
        /// produce, with its cost); empty = none / not extracted.
        /// </summary>
        public List<EmpireAvailableSiegeUnitDto> AvailableSiegeUnits { get; set; } = new List<EmpireAvailableSiegeUnitDto>();

        /// <summary>
        /// Engine <c>EmpireInfo.ArmyUnitSlotUnlockInfos</c> (army unit slots unlocked per era and the
        /// unlocking datatable element); empty = not extracted / no unlock info.
        /// </summary>
        public List<EmpireArmyUnitSlotUnlockDto> ArmyUnitSlotUnlockInfos { get; set; } = new List<EmpireArmyUnitSlotUnlockDto>();

        /// <summary>Engine <c>EmpireInfo.CurrentTechnologyInfo</c>; null = unknown / no current research.</summary>
        public CurrentTechnologyInfoDto CurrentTechnologyInfo { get; set; }

        /// <summary>
        /// Engine <c>EmpireInfo.ResearchStock</c> (authoritative research progress; SRC-042);
        /// null = unknown. Legacy sink: mirror into <see cref="TechnologyCompleteState.CurrentResearchStock"/>.
        /// </summary>
        public float? ResearchStock { get; set; }
        public decimal? ResearchStockExact { get; set; }

        /// <summary>Engine <c>EmpireInfo.StrategicResourceAccessCount</c>; null = unknown.</summary>
        public float? StrategicResourceAccessCount { get; set; }
        public decimal? StrategicResourceAccessCountExact { get; set; }

        /// <summary>Engine <c>EmpireInfo.LuxuryResourceAccessCount</c>; null = unknown.</summary>
        public float? LuxuryResourceAccessCount { get; set; }
        public decimal? LuxuryResourceAccessCountExact { get; set; }

        /// <summary>Engine <c>EmpireInfo.CapitalSettlementIndex</c> (index space of the settlement snapshot); -1 = unknown.</summary>
        [NativeSentinel("Native EmpireInfo.CapitalSettlementIndex invalid sentinel (-1 = none/unknown).")]
        public int CapitalSettlementIndex { get; set; } = -1;

        /// <summary>Engine <c>EmpireInfo.ChangeCapitalRemainingCooldown</c> (turns); null = unknown.</summary>
        public int? ChangeCapitalRemainingCooldown { get; set; }

        /// <summary>Engine <c>EmpireInfo.EmpireStability</c>; null = unknown.</summary>
        public float? EmpireStability { get; set; }
        public decimal? EmpireStabilityExact { get; set; }

        /// <summary>Engine <c>EmpireInfo.EmpireStabilityDefinitionName</c>; empty = unknown.</summary>
        public string EmpireStabilityDefinitionName { get; set; } = string.Empty;

        /// <summary>Engine <c>EmpireInfo.RevolutionTimer</c> (turns until the revolution resolves); null = unknown.</summary>
        public float? RevolutionTimer { get; set; }
        public decimal? RevolutionTimerExact { get; set; }

        /// <summary>Engine <c>EmpireInfo.CultureAffinityWonderPointsBonus</c> (<c>MajorEmpire.WonderBoostFromCultureAffinity</c>); null = unknown.</summary>
        public float? CultureAffinityWonderPointsBonus { get; set; }
        public decimal? CultureAffinityWonderPointsBonusExact { get; set; }

        /// <summary>
        /// Engine <c>EmpireInfo.EraStarCatchupInfo</c> catch-up progress (one row per new-game setting;
        /// the engine struct is a single value, so normally 0 or 1 entry). Empty = none / not extracted.
        /// </summary>
        public List<EraStarCatchupInfoDto> EraStarCatchupInfos { get; set; } = new List<EraStarCatchupInfoDto>();

        /// <summary>Provenance / degradation notes (never failures).</summary>
        public List<string> Warnings { get; set; } = new List<string>();
    }

    /// <summary>
    /// v0.6.5 (P1-6 / SRC-050): one engine <c>AvailableSiegeUnitInfo</c> row
    /// (<see cref="EmpireInfoExtraDto.AvailableSiegeUnits"/>).
    /// </summary>
    public sealed class EmpireAvailableSiegeUnitDto
    {
        /// <summary>Engine <c>UnitDefinitionName</c>; empty = unknown.</summary>
        public string UnitDefinitionName { get; set; } = string.Empty;

        /// <summary>Localized unit name; empty = unknown / not resolved.</summary>
        public string LocalizedName { get; set; } = string.Empty;

        /// <summary>Engine <c>Cost</c>; null = unknown.</summary>
        public float? Cost { get; set; }
        public decimal? CostExact { get; set; }
    }

    /// <summary>
    /// v0.6.5 (P1-6 / SRC-044): one engine <c>ArmyUnitSlotUnlockInfo</c> row
    /// (<see cref="EmpireInfoExtraDto.ArmyUnitSlotUnlockInfos"/>) answering "when/why the next army
    /// unit slot unlocks".
    /// </summary>
    public sealed class EmpireArmyUnitSlotUnlockDto
    {
        /// <summary>Era index of the observed unlock, null when unavailable.</summary>
        public int? EraIndex { get; set; }

        /// <summary>Engine <c>UnlockedByDatatableElementType</c> name (Technology | Constructible | ...); empty = unknown.</summary>
        public string UnlockedByDatatableElementType { get; set; } = string.Empty;

        /// <summary>Engine <c>UnlockedByDatatableElementName</c>; empty = unknown.</summary>
        public string UnlockedByDatatableElementName { get; set; } = string.Empty;

        /// <summary>Engine <c>UnlockedBySubElementName</c> (e.g. specific unlock entry); empty = none/unknown.</summary>
        public string UnlockedBySubElementName { get; set; } = string.Empty;
    }

    /// <summary>
    /// v0.6.5 (P1-1 / SRC-042/043): the viewer empire's current research, mirroring
    /// <c>Interop.TechnologyInfo</c> from <c>EmpireInfo.CurrentTechnologyInfo</c> (never a
    /// per-empire frozen snapshot). Missing measurements remain null.
    /// </summary>
    public sealed class CurrentTechnologyInfoDto
    {
        /// <summary>Engine <c>TechnologyDefinitionName</c>; empty = no current research / unknown.</summary>
        public string TechnologyDefinitionName { get; set; } = string.Empty;

        /// <summary>Localized technology name; empty = unknown / not resolved.</summary>
        public string LocalizedName { get; set; } = string.Empty;

        /// <summary>Engine <c>TechnologyState</c> name; empty = unknown.</summary>
        public string TechnologyState { get; set; } = string.Empty;

        /// <summary>Engine <c>ResearchCost</c>; null = unknown.</summary>
        public float? ResearchCost { get; set; }
        public decimal? ResearchCostExact { get; set; }

        /// <summary>Engine <c>ResearchInvestedInPercent</c> (0..1 ratio); null = unknown.</summary>
        public float? ResearchInvestedInPercent { get; set; }
        public decimal? ResearchInvestedInPercentExact { get; set; }

        /// <summary>Engine <c>ResearchGainInPercent</c> (0..1 ratio); null = unknown.</summary>
        public float? ResearchGainInPercent { get; set; }
        public decimal? ResearchGainInPercentExact { get; set; }

        /// <summary>Engine <c>NumberOfRemainingResearchTurn</c>; null = unknown.</summary>
        public int? NumberOfRemainingResearchTurn { get; set; }

        /// <summary>Native mask only when every participant is identified by this viewer.</summary>
        public int? OtherEmpireContributingFlag { get; set; }
        public ResearchContributorsDto AnonymousResearchContributors {get;set;}

        /// <summary>Engine <c>TechnologyEraIndex</c> if observed.</summary>
        public int? TechnologyEraIndex { get; set; }

        /// <summary>The engine's index when this technology is in the queue.</summary>
        public int? IndexInQueue { get; set; }

        public List<TechnologyUnlockDto> NativeUnlocks {get;set;}
        /// <summary>
        /// Legacy formatted <c>UnlockInfo[]</c> entries ("Type|Name|SubElement"); empty = none / not extracted.
        /// </summary>
        public List<string> UnlockInfo { get; set; }

        /// <summary>Ordered visible science-card alternatives for the confirmed queue head. Null when unbound. Older recordings may use an empty list for unknown.</summary>
        public List<string> PrerequisiteTechnologyNames { get; set; } = new List<string>();
    }

    /// <summary>
    /// v0.6.5 (P1-6 / SRC-041): one engine <c>EraStarCatchupInfo</c> row
    /// (<see cref="EmpireInfoExtraDto.EraStarCatchupInfos"/>). Catch-up mechanic values are the
    /// engine FixedPoint values; null = unknown.
    /// </summary>
    public sealed class EraStarCatchupInfoDto
    {
        /// <summary>Engine <c>EraStarCatchupDefinitionName</c>; empty = unknown.</summary>
        public string EraStarCatchupDefinitionName { get; set; } = string.Empty;

        public float? Threshold { get; set; }
        public decimal? ThresholdExact { get; set; }
        public float? Score { get; set; }
        public decimal? ScoreExact { get; set; }
        public float? PointsPerTurn { get; set; }
        public decimal? PointsPerTurnExact { get; set; }

        /// <summary>Engine catch-up level; null = unknown.</summary>
        public int? Level { get; set; }

        /// <summary>Engine <c>UnlockTurn</c> array; empty = none / unknown.</summary>
        public List<int> UnlockTurns { get; set; } = new List<int>();
    }

    /// <summary>
    /// v0.6.5 (P1-6 / SRC-011): one mercenary contract row attached to
    /// <see cref="EconomyAndResourcesState.MercenaryInfos"/> (engine <c>Interop.MercenaryInfo</c> /
    /// <c>GameSnapshot.Data.MercenaryInfo</c>). Only the viewer's own rented/lent contracts are
    /// meaningful for the viewer; foreign rows never leak private terms.
    /// Missing duration and participation readings stay null. Identity indices keep the native -1 convention.
    /// </summary>
    public sealed class MercenaryInfoDto
    {
        /// <summary>Legacy archive only. An army's link into the global contract pool stays in the bridge.</summary>
        [System.Runtime.Serialization.IgnoreDataMember]
        [NativeSentinel("Legacy private mercenary pool index sentinel (-1 = unavailable).")]
        public int MercenaryIndex { get; set; } = -1;

        /// <summary>Legacy archive only. The native allocation slot is private to the engine.</summary>
        [System.Runtime.Serialization.IgnoreDataMember]
        [NativeSentinel("Native PoolAllocationIndex free/invalid sentinel (-1 = unallocated).")]
        public int PoolAllocationIndex { get; set; } = -1;

        /// <summary>Rented army GUID; 0 = unknown.</summary>
        public ulong ArmyGuid { get; set; }

        /// <summary>Empire that rents the army; -1 = unknown.</summary>
        [NativeSentinel("Native invalid renter empire index sentinel (-1 = unknown renter).")]
        public int RenterEmpireIndex { get; set; } = -1;

        /// <summary>Empire that lends the army; -1 = unknown.</summary>
        [NativeSentinel("Native invalid lender empire index sentinel (-1 = unknown lender).")]
        public int LenderEmpireIndex { get; set; } = -1;

        /// <summary>Original lender (before any re-lending); -1 = unknown.</summary>
        [NativeSentinel("Native invalid original lender empire index sentinel (-1 = unknown original lender).")]
        public int OriginalLenderEmpireIndex { get; set; } = -1;

        /// <summary>Engine <c>NumberOfTurnRemaining</c> until the contract ends, null if unavailable.</summary>
        public int? NumberOfTurnRemaining { get; set; }

        /// <summary>Turn the rental started, null if unavailable.</summary>
        public int? TurnWhenRentingStarted { get; set; }

        /// <summary>Engine <c>BattleThirdPartyReinforcement</c> (contract allows third-party battle join).</summary>
        public bool? BattleThirdPartyReinforcement { get; set; }
    }
}
