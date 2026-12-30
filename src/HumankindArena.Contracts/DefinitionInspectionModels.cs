using System;
using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    /// <summary>
    /// Batch 3 (P1): request body for the read-only definition inspection endpoint
    /// (<c>POST /api/v1/empires/{empireIndex}/inspect-definition</c>) and the Zone A
    /// <c>inspect_definition</c> tool.
    /// This is a pure read of static game definitions (the same data the human UI shows in its
    /// tooltips / Codex); it never issues an order and never exposes foreign or fogged INSTANCES.
    /// The viewer empire index is carried by the endpoint path (never by the body) so that every
    /// evaluation is explicitly viewer-scoped. Fail-closed defaults: empty / -1 means "not provided";
    /// the Bridge must fail closed with a <see cref="DefinitionInspectionCodes"/> reason instead of
    /// silently substituting a value.
    /// </summary>
    public sealed class DefinitionInspectionRequestDto
    {
        /// <summary>
        /// Definition kind, canonical value from <see cref="DefinitionInspectionCodes.SupportedDefinitionTypes"/>:
        /// constructible | technology | civic | tenet | unit | status | naturalWonder | resource | factionTrait | faction |
        /// ideology | ideologySection | diplomacy | diplomaticAbility | agreement | unitAbility | terrain | grievance | era | pollution.
        /// Aliases (district, infrastructure, ideologyAxis, ideologyCombination, legacyTrait) normalize canonically.
        /// Empty / unknown =&gt; <see cref="DefinitionInspectionCodes.FailureReasonUnknownDefinitionType"/>.
        /// </summary>
        public string DefinitionType { get; set; } = string.Empty;

        /// <summary>
        /// Engine DefinitionName exactly as shown in the HUD (e.g. "Extension_FarmersQuarter",
        /// "Technology_Era2_03"). Required; empty =&gt; <see cref="DefinitionInspectionCodes.FailureReasonUnknownDefinition"/>.
        /// </summary>
        public string DefinitionName { get; set; } = string.Empty;

        /// <summary>
        /// Optional choice/section/level selector for <c>civic</c>, <c>ideology</c>, <c>ideologySection</c>,
        /// <c>diplomaticAbility</c>, or <c>agreement</c>. For <c>civic</c>, empty =&gt; the Bridge uses the
        /// default/single choice when resolvable, otherwise fails closed with
        /// <see cref="DefinitionInspectionCodes.FailureReasonChoiceNotFound"/>.
        /// </summary>
        public string ChoiceName { get; set; } = string.Empty;

        /// <summary>
        /// Optional viewer-owned settlement GUID (string, e.g. "123456789"). Only own cities are
        /// accepted; a foreign / unknown GUID fails closed with
        /// <see cref="DefinitionInspectionCodes.FailureReasonContextNotOwned"/>. For constructible
        /// infrastructure this asks the engine for the city-context evaluation (next-level / synergy
        /// lines), grouped under <see cref="DefinitionEffectGroupDto.Context"/> = "ContextCity".
        /// </summary>
        public string ContextCityId { get; set; } = string.Empty;

        /// <summary>
        /// Reserved (v1 does not evaluate tile-instance context). -1 = not provided. A Bridge that
        /// cannot honor an explicitly supplied tile context must fail closed (never fabricate
        /// instance data); this field exists so future versions can extend the static schema.
        /// </summary>
        [NativeSentinel("Reserved optional context tile index sentinel (non-native unused placeholder, future int?; -1 = unused/unspecified).")]
        public int ContextTileIndex { get; set; } = -1;

        /// <summary>
        /// v0.6.5: accepted for <c>definitionType=unit</c>; must be one of the viewer's **own** army
        /// GUIDs (unit-instance stats/veterancy). Foreign/unknown GUIDs fail closed
        /// (<c>ContextNotOwned</c>) and never fabricate instance data. Empty = not provided.
        /// </summary>
        public string ContextArmyId { get; set; } = string.Empty;

        /// <summary>Exact unit inside ContextArmyId. An omitted unit retains the army-only lookup.</summary>
        public string ContextUnitId { get; set; } = string.Empty;

        /// <summary>
        /// For <c>definitionType=status</c>: force this preview duration in turns (not game-speed
        /// scaled). When omitted the game resolves duration via
        /// <c>GameSpeedController.GetDurationWithGameSpeed</c>.
        /// </summary>
        public int? DurationTurns { get; set; }

        /// <summary>
        /// Optional client display budget. The Bridge always forwards complete engine groups.
        /// </summary>
        public int? MaxLines { get; set; }
    }

    /// <summary>
    /// Batch 3 (P1): viewer-safe result of <c>inspect_definition</c>. Default values are fail-closed
    /// (<see cref="Succeeded"/>=false, empty <see cref="FailureReason"/>=no known reason,
    /// <see cref="Source"/>=unknown, empty groups, -1 counters); a failed inspection never reports
    /// fabricated effect lines. <see cref="DefinitionType"/>/<see cref="DefinitionName"/> echo the
    /// resolved request so callers can detect silent normalization.
    /// </summary>
    public sealed class DefinitionInspectionDto
    {
        /// <summary>True only when the engine evaluation completed and at least the definition card was resolved.</summary>
        public bool Succeeded { get; set; }

        /// <summary>
        /// Machine-readable failure reason; "" = no failure. Canonical values are listed in
        /// <see cref="DefinitionInspectionCodes.AllFailureReasons"/> (e.g. UnknownDefinitionType /
        /// UnknownDefinition / DefinitionNotFound / ChoiceNotFound / NoViewerContext / ContextNotOwned /
        /// ContextUnderFog / EffectMapperUnavailable / SandboxUnavailable / UnsupportedDefinitionType /
        /// Unsupported / HumanizerOnly / TimedOut / EngineEvaluationFailed). Never a fabricated success.
        /// </summary>
        public string FailureReason { get; set; } = string.Empty;

        /// <summary>Human-readable failure/diagnostic message (empty on clean success).</summary>
        public string Message { get; set; } = string.Empty;

        /// <summary>
        /// Provenance of the returned text: <see cref="DefinitionInspectionCodes.SourceEngine"/> (engine
        /// EffectMapper / descriptor evaluator / status preview), <see cref="DefinitionInspectionCodes.SourceHumanizer"/>
        /// (degraded humanizer-only text; must be labelled in the tool output) or
        /// <see cref="DefinitionInspectionCodes.SourceUnsupported"/> (no v1 evaluation path).
        /// "" = not resolved / unknown.
        /// </summary>
        public string Source { get; set; } = string.Empty;

        /// <summary>True when the result was served from the per-game static definition cache.</summary>
        public bool CacheHit { get; set; }

        /// <summary>
        /// Optional cache detail: "Hit" | "Miss" | "Bypass" (viewer-dependent / non-cacheable) |
        /// "" (not reported). <see cref="CacheHit"/> is the canonical boolean; this field is only
        /// extra provenance for the tool output/tests.
        /// </summary>
        public string CacheStatus { get; set; } = string.Empty;

        /// <summary>Resolved definition kind (canonical lowercase value); echoes the request.</summary>
        public string DefinitionType { get; set; } = string.Empty;

        /// <summary>Resolved engine DefinitionName; echoes the request (canonical casing when known).</summary>
        public string DefinitionName { get; set; } = string.Empty;

        /// <summary>Original participation ID when the engine resolved its EmpireWideConstructionReference.</summary>
        public string ResolvedFromParticipationName { get; set; } = string.Empty;

        /// <summary>Engine-localized display name; empty = unknown / not exposed.</summary>
        public string LocalizedName { get; set; } = string.Empty;

        /// <summary>Resolved civic choice name; empty = not applicable / not provided.</summary>
        public string ChoiceName { get; set; } = string.Empty;

        /// <summary>Viewer empire index this evaluation was scoped to; -1 = unknown.</summary>
        [NativeSentinel("Unset viewer empire index sentinel (-1 = unknown/unbound).")]
        public int ViewerEmpireIndex { get; set; } = -1;

        /// <summary>Turn of the evaluation (-1 = unknown).</summary>
        [NativeSentinel("Unset evaluation turn sentinel (non-native when unbound; -1 = unknown).")]
        public int Turn { get; set; } = -1;

        /// <summary>Simulation frame at evaluation start. Negative when unsupported by an older bridge.</summary>
        [NativeSentinel("Native invalid simulation SandboxFrame sentinel (-1 = unsupported/unavailable).")]
        public int SandboxFrame { get; set; } = -1;

        /// <summary>Canonical decimal ID only after verifying that the viewer owns the context city.</summary>
        public string ContextCityId { get; set; } = string.Empty;

        /// <summary>Canonical IDs revalidated against the viewer's current army after evaluation.</summary>
        public string ContextArmyId { get; set; } = string.Empty;
        public string ContextUnitId { get; set; } = string.Empty;

        /// <summary>Game id of the evaluated session; empty = unknown. Cache/diagnostic provenance only.</summary>
        public string GameId { get; set; } = string.Empty;

        /// <summary>Public sandbox load identity. An older archived response can omit it.
        /// A reply without a matching load is never evidence for a current player request.</summary>
        public string LoadId { get; set; }

        /// <summary>
        /// Effect groups (never null). Covers the engine definition / context-city / domain groups.
        /// Empty on failure; <see cref="DefinitionInspectionCodes.WarningCodeEmptyEffects"/> marks a
        /// successfully resolved definition that genuinely has no effect lines.
        /// </summary>
        public List<DefinitionEffectGroupDto> Groups { get; set; } = new List<DefinitionEffectGroupDto>();

        /// <summary>
        /// Definition-wide requirement / unlock lines (v1: mostly empty - per-group requirements live in
        /// <see cref="DefinitionEffectGroupDto.Requirements"/>; v1.1 may populate engine prerequisites).
        /// Never synthesized from name heuristics.
        /// </summary>
        public List<string> Requirements { get; set; } = new List<string>();

        /// <summary>
        /// Machine-readable warnings (never failures). Suggested values:
        /// <see cref="DefinitionInspectionCodes.WarningCodeEmptyEffects"/>,
        /// <see cref="DefinitionInspectionCodes.WarningCodeObsoleteDefinition"/>,
        /// <see cref="DefinitionInspectionCodes.WarningCodeCostModifiersUnavailable"/>,
        /// <see cref="DefinitionInspectionCodes.WarningCodeFirstOwnerEffectsNotIncluded"/>,
        /// <see cref="DefinitionInspectionCodes.WarningCodeDescriptorLevelOnly"/>, plus
        /// "showing X of Y lines" when truncated.
        /// </summary>
        public List<string> Warnings { get; set; } = new List<string>();

        /// <summary>True when one or more groups/lines were capped (no silent data loss; see Warnings).</summary>
        public bool Truncated { get; set; }

        /// <summary>Legacy cap, absent on complete current responses.</summary>
        public int? MaxLinesApplied { get; set; }

        /// <summary>Total effect lines, null if not evaluated.</summary>
        public int? TotalLineCount { get; set; }

        /// <summary>Measured processing time in milliseconds.</summary>
        public int? ElapsedMs { get; set; }

        // v0.6.5 (P2-1 / EFF-002): effective, game-speed-scaled duration actually used for the
        // evaluation. Preserve native zero and Forever. Null means no value returned.
        // The game resolves this value in the current speed controller. Its status duration
        // multiplier is separate. An explicit positive preview request is unscaled.
        public int? EffectiveDurationTurns { get; set; }

        /// <summary>
        /// Game-speed duration multiplier if the current controller reports one.
        /// Echoed so callers can show "base x speed = effective" provenance.
        /// </summary>
        public float? GameSpeedMultiplier { get; set; }

        /// <summary>
        /// v0.6.5 (P2-1): provenance/degradation warnings about the ENGINE SOURCE used for this
        /// evaluation (e.g. "DurationFromGameSpeedController", "DurationGameSpeedUnavailable",
        /// "DescriptorLevelOnly"). Informational only - never turns a success into a failure; separate
        /// from <see cref="Warnings"/> which describes definition/effect content.
        /// </summary>
        public List<string> SourceWarnings { get; set; } = new List<string>();
    }

    /// <summary>
    /// Batch 3 (P1): one labeled effect group of an inspected definition. The engine separates simple
    /// localized lines (<c>EffectEvaluation.SimpleEffectLines</c>), the full conditional effect lines
    /// (<c>EffectEvaluation.EffectLines</c>) and localized cost-modifier lines
    /// (<c>LocalizedCostModifierLineCollection.CostModifierLines</c>); this DTO keeps that split so the
    /// tool output can mirror the human tooltip without merging structured/plain rows.
    /// </summary>
    public sealed class DefinitionEffectGroupDto
    {
        /// <summary>
        /// Group context, e.g. "Definition" (static definition evaluation), "ContextCity" (viewer-owned
        /// city context), "StateReligion" / "LocalReligion" (tenet domains), "UnitStats" (numeric unit
        /// properties), "Descriptors" (descriptor-level evaluation), "Overall" / "FirstOwner" (wonder
        /// simulation effects), "" = unknown.
        /// </summary>
        public string Context { get; set; } = string.Empty;

        /// <summary>Optional short human-readable group label (e.g. "Effects (descriptor)"); empty = none.</summary>
        public string Label { get; set; } = string.Empty;

        /// <summary>
        /// Exact engine API that produced this group (provenance), e.g.
        /// "GetConstructibleEffects(def)" / "GetSimulationEventEffectsEvaluation(effects, viewer)".
        /// Empty = unknown.
        /// </summary>
        public string EngineSource { get; set; } = string.Empty;

        /// <summary>Unrounded native values for a unit/veterancy card, independent of its localized text.</summary>
        public Dictionary<string, decimal?> NumericValues { get; set; } = new Dictionary<string, decimal?>();
        public Dictionary<string, bool> BooleanValues { get; set; } = new Dictionary<string, bool>();
        public List<PropertyBreakdownLineDto> CityGains { get; set; } = new List<PropertyBreakdownLineDto>();

        /// <summary>Engine <c>EffectEvaluation.SimpleEffectLines</c> (plain localized lines).</summary>
        public List<string> SimpleEffectLines { get; set; } = new List<string>();

        /// <summary>Engine <c>EffectEvaluation.EffectLines</c> (full structured/conditional lines).</summary>
        public List<string> EffectLines { get; set; } = new List<string>();

        /// <summary>Engine localized cost-modifier lines; empty when unavailable for this definition type.</summary>
        public List<string> CostModifierLines { get; set; } = new List<string>();

        /// <summary>Requirement / unlock lines for this group (v1: mostly empty, never heuristically derived).</summary>
        public List<string> Requirements { get; set; } = new List<string>();

        /// <summary>Provenance / degradation notes for this group (e.g. which engine sub-effects are not included).</summary>
        public List<string> Notes { get; set; } = new List<string>();

        /// <summary>Number of lines in this group before any truncation (-1 = unknown / not tracked).</summary>
        public int? TotalLines { get; set; }

        // v0.6.5 (P2-2 / EFF-003): condition correlation. The engine
        // EffectEvaluation.ConditionIndexPerEffect maps each effect line onto a Conditions[] entry;
        // the human tooltip prints the condition header before its owned effects. -1 / "" = the group
        // is unconditional or the engine did not expose the mapping.
        /// <summary>Condition header text this group's effects belong to; empty = unconditional / unknown.</summary>
        public string ConditionHeader { get; set; } = string.Empty;

        /// <summary>Native index, including out-of-range references. Null means missing mapping.
        /// The unconditional group and legacy responses use -1.</summary>
        [NativeSentinel("Native unconditional/legacy condition group sentinel (-1 = unconditional/legacy; null = missing mapping).")]
        public int? ConditionIndex { get; set; } = -1;
    }
}
