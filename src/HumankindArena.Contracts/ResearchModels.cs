using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    /// <summary>Player-facing information when the native collaboration mask would
    /// identify an unknown party. No positions or counts of unidentified parties.</summary>
    public sealed class ResearchContributorsDto
    {
        public int? ViewerEmpireIndex {get;set;}
        public string TechnologyDefinitionName {get;set;}
        public List<int> KnownEmpireIndices {get;set;}
        public bool? HasUnidentifiedContributor {get;set;}
    }

    /// <summary>Inputs to the technology screen gauge, before its visual clamp.
    /// Ratios are engine values. A queued item need not be receiving science this turn.</summary>
    public sealed class TechnologyGaugeDto
    {
        public int? ViewerEmpireIndex {get;set;}
        public int? Turn {get;set;}
        public int? SandboxFrame {get;set;}
        public string TechnologyDefinitionName {get;set;}
        public int? IndexInQueue {get;set;}
        public decimal? ResearchInvestedInPercentExact {get;set;}
        public decimal? ResearchGainInPercentExact {get;set;}
    }

    public sealed class TechnologyCompleteState
    {
        public int CompletedCount { get; set; }
        /// <summary>Same-empire EmpireInfo.AvailableTechnologiesCount when it agrees with the player list.</summary>
        public int? AvailableCount { get; set; }
        /// <summary>Native AreAllTechnologyResearched for the witnessed science department. Missing on older saves.</summary>
        public bool? AllTechnologiesResearched { get; set; }
        /// <summary>Actual queued dependencies for the viewer. Null means unavailable.</summary>
        public List<ResearchQueueLink> QueueConstraints {get;set;}
        public float? CurrentResearchStock { get; set; }
        public decimal? ResearchStockExact { get; set; }
        public string ResearchStockSource { get; set; }
        /// <summary>False distinguishes a failed read from an observed empty queue. Null on older recordings.</summary>
        public bool? QueueObserved {get;set;}
        /// <summary>One source for the full ordered queue, stock and rate.</summary>
        public string QueueSource {get;set;}
        public int? QueueViewerEmpireIndex {get;set;}
        public float? ResearchNet { get; set; }
        public decimal? ResearchNetExact {get;set;}
        public List<QueuedTechnologyDto> Queue { get; set; } = new List<QueuedTechnologyDto>();
        /// <summary>Synchronous L1 DepartmentOfScience.TechnologicalEras era-unlock states.</summary>
        public List<TechnologyEraStateDto> EraUnlockStates { get; set; } = new List<TechnologyEraStateDto>();
        public List<TechnologyNodeDto> AllTechnologies { get; set; } = new List<TechnologyNodeDto>();
    }

    public sealed class TechnologyEraStateDto
    {
        public int EraIndex { get; set; }
        public string EraDefinitionName { get; set; } = string.Empty;
        public string LocalizedName { get; set; } = string.Empty;
        public string State { get; set; } = string.Empty;
    }

    public sealed class ResearchQueueLink
    {
        public string Parent {get;set;}
        public string Child {get;set;}
    }

    public sealed class QueuedTechnologyDto
    {
        public int QueueIndex { get; set; }
        public string DefinitionName { get; set; }
        public string LocalizedName { get; set; }
        public int EraIndex { get; set; }
        public float? Cost { get; set; }
        public decimal? CostExact { get; set; }
        public float? InvestedScience { get; set; }
        public decimal? InvestedScienceExact { get; set; }
        public float? TurnsRemainingEstimate { get; set; }
        /// <summary>Native GetNumberOfRemainingResearchTurn for this row, excluding time spent on other items.</summary>
        public int? ExactTurnsRemaining {get;set;}
    }

    public sealed class TechnologyUnlockDto
    {
        public string UnlockType {get;set;}
        public string UnlockCategory {get;set;}
        public string UnlockElementName {get;set;}
        /// <summary>Raw native quantity. Only effects using an amount interpret it as a grant.</summary>
        public decimal? Amount {get;set;}
    }

    public sealed class TechnologyNodeDto
    {
        public string DefinitionName { get; set; }
        public string LocalizedName { get; set; }
        public int EraIndex { get; set; }

        /// <summary>
        /// Batch 2 (P0-B): canonical <c>Simulation.TechnologyStates</c> name —
        /// LockedByEra | LockedByTechnology | Available | Completed | "" (unknown).
        /// </summary>
        public string State { get; set; }

        /// <summary>Own science department flag bound to this exact native queue. Null when not verified.</summary>
        public bool? IsInQueue { get; set; }
        public TechnologyGaugeDto Gauge { get; set; }
        public float? Cost { get; set; }
        public decimal? CostExact { get; set; }
        public float? InvestedScience { get; set; }
        public decimal? InvestedScienceExact { get; set; }
        public float? TurnsRemainingEstimate { get; set; }

        /// <summary>
        /// Engine prerequisite technology names (L4 <c>TechnologyDefinition.TechnologyPrerequisite</c>,
        /// alternative paths). A named predecessor need not be individually mandatory.
        /// </summary>
        public List<string> Prerequisites { get; set; } = new List<string>();
        /// <summary>DepartmentOfScience.CheckTechnologyPrerequisite, independent of the era lock.</summary>
        public bool? PrerequisiteSatisfied {get;set;}

        /// <summary>Rows on this player's technology screen, in engine order. Null means unobserved.</summary>
        public List<TechnologyUnlockDto> NativeUnlocks {get;set;}
        /// <summary>Native mask only when every participant is identified by this viewer.</summary>
        public int? OtherEmpireContributingFlag {get;set;}
        public ResearchContributorsDto AnonymousResearchContributors {get;set;}
        public List<string> UnlockedConstructibles { get; set; } = new List<string>();
        /// <summary>Native per-item duration. It is not the final queue completion date.</summary>
        public int? ExactTurnsRemaining { get; set; }
        /// <summary>Pre-0.6.17 recordings with preformatted display strings.</summary>
        public List<string> ExactUnlocks { get; set; } = new List<string>();

        /// <summary>Public definition effects after the current ruleset's visibility and DLC checks.</summary>
        public List<NarrativeEffectDto> PublicEffects { get; set; } = new List<NarrativeEffectDto>();

        /// <summary>Legacy display lines for recordings without structured effects.</summary>
        public List<string> DefinitionEffects { get; set; }

        // Batch 2 (P0-B): prerequisites / unlock semantics + engine research cost surface.
        /// <summary>True when State == "LockedByEra".</summary>
        public bool IsEraLocked { get; set; }

        /// <summary>True when State == "LockedByTechnology".</summary>
        public bool IsPrerequisiteLocked { get; set; }

        /// <summary>Alternatives when the native prerequisite test failed. Earlier versions also copied incomplete alternatives after the test passed.</summary>
        public List<string> UnsatisfiedPrerequisites { get; set; } = new List<string>();

        /// <summary>
        /// Reverse unlock map: actions unlocked by this technology
        /// (L1 <c>DepartmentOfScience.ActionUnlockInfo[]</c> reverse lookup), format "ActionTypeName". Empty = unknown.
        /// </summary>
        public List<string> UnlockedBy { get; set; } = new List<string>();

        /// <summary>ActionType names unlocked by this technology (subset of <see cref="UnlockedBy"/>).</summary>
        public List<string> UnlockedActions { get; set; } = new List<string>();

        /// <summary>Own science department slot rows with this technology as their named source.</summary>
        public List<EmpireArmyUnitSlotUnlockDto> ArmySlotSources {get;set;}

        /// <summary>Legacy formatted army-unit-slot unlock names.</summary>
        public List<string> UnlockedArmySlots { get; set; } = new List<string>();

        /// <summary>L1 <c>Interop.TechnologyInfo.ResearchCost</c> (engine cost incl. modifiers), null if unavailable.</summary>
        public float? ResearchCost { get; set; }
        public decimal? ResearchCostExact { get; set; }
    }
}
