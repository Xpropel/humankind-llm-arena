using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    /// <summary>
    /// Batch 2 (P0-B): engine end-game rules/status, attached to
    /// <see cref="TurnMetaAndVictoryState.EndGame"/>. Data sources: <c>Interop.EndGameSnapshot</c>
    /// (one of the five allowed global snapshots) plus read-only L1 <c>Sandbox.EndGameController</c>
    /// / L4 <c>Data.Simulation.EndGameCondition_*</c> reflection. The extractor must NEVER call
    /// <c>CheckEndConditions</c> / <c>IsValid()</c> / <c>TryNotify()</c>, so this DTO carries rule
    /// switches (<see cref="EndGameConditionDto.IsEnabled"/>) and never a predicted "will trigger".
    /// </summary>
    public sealed class EndGameStatusDto
    {
        /// <summary>Configured <c>EndGameDefinition</c> name (e.g. "EndGameDefinition_LastHumanStanding"); empty = unknown.</summary>
        public string DefinitionName { get; set; } = string.Empty;

        /// <summary>
        /// Runtime-active end-game definition name (<c>Sandbox.EndGameController.EndGameDefinition.Name</c>);
        /// empty = unknown / reflection unavailable.
        /// </summary>
        public string ActiveDefinitionName { get; set; } = string.Empty;

        /// <summary><c>EndGameDefinition.IsEndless</c>; null if the active definition is missing.</summary>
        public bool? IsEndless { get; set; }

        /// <summary>NotEnded | LastTurn | EndGame | "" (unknown).</summary>
        public string EndGameStatus { get; set; } = string.Empty;

        /// <summary>The <c>EndGameConditionType</c> that already triggered; empty = none/unknown.</summary>
        public string TriggeredConditionType { get; set; } = string.Empty;

        /// <summary>Configured turn limit (null = unavailable or no active turn limit).</summary>
        public int? TurnLimit { get; set; }

        public bool? IsInPostEndGame { get; set; }
        public bool? BlockContinueGame { get; set; }

        /// <summary>Per-condition rule list. <c>IsEnabled</c> is the activation switch, NOT progress.</summary>
        public List<EndGameConditionDto> Conditions { get; set; } = new List<EndGameConditionDto>();

        /// <summary>Last-Human-Standing public derived progress; null when the configuration has no LHS condition.</summary>
        public LastHumanStandingProgressDto LastHumanStanding { get; set; }

        /// <summary>
        /// Ranked empires with final Fame. Empty unless <see cref="EndGameStatus"/> == "EndGame" AND
        /// <see cref="FinalRankingsAvailable"/> is true: the engine only fills rank/FinalFame at end-game,
        /// so emitting them earlier would leak the outcome (hard fairness red line).
        /// </summary>
        public List<EndGameRankedEmpireDto> RankedEmpires { get; set; } = new List<EndGameRankedEmpireDto>();

        /// <summary>Engine <c>RankedEmpireIndexes</c> order; empty unless end-game rankings are available.</summary>
        public List<int> FinalRankedEmpireIndexes { get; set; } = new List<int>();

        /// <summary>True only when the rankings above are engine-authoritative final values.</summary>
        public bool FinalRankingsAvailable { get; set; }
    }

    /// <summary>
    /// Batch 2 (P0-B): one end-game condition. <see cref="IsEnabled"/> comes from
    /// <c>EndGameController.EndGameConditionActivation[i]</c> — it is a rule switch, NOT progress or
    /// "already met". The arena must not compute condition satisfaction (forbidden engine trigger APIs),
    /// so <see cref="IsMetKnown"/> stays false and <see cref="IsMet"/> is never a prediction.
    /// </summary>
    public sealed class EndGameConditionDto
    {
        /// <summary>L4 definition/parameter type name (e.g. "EndGameCondition_TurnLimit"); empty = unknown.</summary>
        public string DefinitionName { get; set; } = string.Empty;

        /// <summary><c>EndGameConditionType</c> name (e.g. "TurnLimit", "Pollution", "AllPlayerVassalized").</summary>
        public string TypeName { get; set; } = string.Empty;

        /// <summary>Activation switch (enabled for this match). Not progress, not "met".</summary>
        public bool? IsEnabled { get; set; }

        /// <summary>True only when <c>TriggeredConditionType</c> equals this condition's type.</summary>
        public bool? IsTriggered { get; set; }

        /// <summary>Engine hidden flag (condition not surfaced in the rules UI).</summary>
        public bool IsHidden { get; set; }

        /// <summary>Definition base turn count. The active, speed-adjusted clock is on EndGameStatusDto.</summary>
        public int? TurnLimit { get; set; }
        public float? ValueThreshold { get; set; }
        public decimal? ValueThresholdExact { get; set; }

        /// <summary>Fame | EraStars | "" (unknown).</summary>
        public string ThresholdType { get; set; } = string.Empty;

        public int? EraLimit { get; set; }
        public int? EraStarLevelThresholdByCategory { get; set; }
        public int? OptionalTurnBeforeTrigger { get; set; }
        public int? NumberOfConcurentTurnBeforeEnd { get; set; }

        /// <summary>
        /// False in Batch 2: the engine has no viewer-safe public progress API and calling its triggers
        /// would mutate simulation state. Renderers must show "unknown", never "not met".
        /// </summary>
        public bool IsMetKnown { get; set; }

        /// <summary>Only meaningful when <see cref="IsMetKnown"/> is true; otherwise null.</summary>
        public bool? IsMet { get; set; }

        /// <summary>Optional engine progress text (empty = unavailable).</summary>
        public string ProgressText { get; set; }

        /// <summary>Public technology definition names for EndGameCondition_ResearchesDone; empty for other conditions.</summary>
        public List<string> RequiredTechnologies { get; set; } = new List<string>();

        /// <summary>Unrecognized condition-subclass parameters as "key=value" notes (fail-closed fallback).</summary>
        public List<string> ParameterNotes { get; set; } = new List<string>();
    }

    /// <summary>
    /// Batch 2 (P0-B): Last-Human-Standing progress derived from viewer-safe public state only
    /// (alive sovereign major empires, liege/vassal relations, global pollution). Never from
    /// engine predicates and never a "who is about to win" prediction.
    /// </summary>
    public sealed class LastHumanStandingProgressDto
    {
        /// <summary>Alive major empires that are sovereign (no liege); null = unknown.</summary>
        public int? SovereignMajorEmpireCount { get; set; }

        /// <summary>Total major empires in the match; null = unknown.</summary>
        public int? TotalMajorEmpireCount { get; set; }

        public List<int> EliminatedEmpireIndices { get; set; } = new List<int>();
        public List<int> VassalizedEmpireIndices { get; set; } = new List<int>();

        /// <summary>True when the sovereign count is known AND equals 1.</summary>
        public bool? OnlyOneSovereignRemains { get; set; }

        /// <summary>True when the active condition set contains a Pollution condition.</summary>
        public bool? PollutionTriggerEnabled { get; set; }

        public float? GlobalPollutionStock { get; set; }
        public decimal? GlobalPollutionStockExact { get; set; }
        public float? GlobalPollutionThreshold { get; set; }
        public decimal? GlobalPollutionThresholdExact { get; set; }

        /// <summary>True only when both pollution values are known and stock &gt;= threshold.</summary>
        public bool? GlobalPollutionReached { get; set; }
    }

    /// <summary>
    /// Batch 2 (P0-B): final ranking row. Only populated when <c>EndGameStatus == "EndGame"</c>;
    /// before that the engine arrays are zero placeholders and must not be emitted.
    /// </summary>
    public sealed class EndGameRankedEmpireDto
    {
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown seat).")]
        public int EmpireIndex { get; set; } = -1;
        public string EmpireName { get; set; } = string.Empty;
        [NativeSentinel("Unset 1-based podium rank sentinel (non-native default, future int?; -1 = unknown/unranked).")]
        public int Rank { get; set; } = -1;
        public float? FinalFame { get; set; }
        public decimal? FinalFameExact { get; set; }
        public bool? IsAlive { get; set; }
        public bool IsSelf { get; set; }
    }
}
