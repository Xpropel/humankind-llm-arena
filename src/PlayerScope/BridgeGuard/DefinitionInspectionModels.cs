#nullable disable
using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{

    /// <summary>
    /// Batch 3 (P1): shared, engine-independent constants for <c>inspect_definition</c>. The Bridge
    /// (evaluation/cache), the Orchestrator (static tool schema / formatter) and the offline tests all
    /// read these so the four-empire schema and the failure vocabulary cannot drift apart.
    /// Pure strings only - no game types are referenced from Contracts.
    /// </summary>
    public static partial class DefinitionInspectionCodes
    {
        // ---------------------------------------------------------------------------------------
        // definitionType values (v1 supported matrix, recon_b3/effectmapper_inspect.md section 3).
        // ---------------------------------------------------------------------------------------
        public const string DefinitionTypeConstructible = "constructible";
        public const string DefinitionTypeTechnology = "technology";
        public const string DefinitionTypeCivic = "civic";
        public const string DefinitionTypeTenet = "tenet";
        public const string DefinitionTypeUnit = "unit";
        public const string DefinitionTypeStatus = "status";
        public const string DefinitionTypeNaturalWonder = "naturalWonder";
        public const string DefinitionTypeResource = "resource";
        public const string DefinitionTypeFactionTrait = "factionTrait";

        /// <summary>
        /// v0.6.5 (P2-1 / EFF-005): whole-faction definition (legacy traits + emblematic quarter/unit
        /// names). Distinct from <see cref="DefinitionTypeFactionTrait"/> (a single trait card).
        /// </summary>
        public const string DefinitionTypeFaction = "faction";

        public const string DefinitionTypeIdeology = "ideology";
        public const string DefinitionTypeIdeologySection = "ideologySection";
        public const string DefinitionTypeDiplomacy = "diplomacy";
        public const string DefinitionTypeDiplomaticAbility = "diplomaticAbility";
        public const string DefinitionTypeAgreement = "agreement";
        public const string DefinitionTypeUnitAbility = "unitAbility";
        public const string DefinitionTypeTerrain = "terrain";
        public const string DefinitionTypeGrievance = "grievance";
        public const string DefinitionTypeEra = "era";
        public const string DefinitionTypePollution = "pollution";

        /// <summary>
        /// Canonical tool-schema enum (stable order; four empires must serialize it byte-identically).
        /// The original 10-element prefix (constructible..faction) stays unchanged; society/diplomacy
        /// and late-game database types are appended in fixed order.
        /// </summary>
        public static readonly IReadOnlyList<string> SupportedDefinitionTypes = new[]
        {
            DefinitionTypeConstructible,
            DefinitionTypeTechnology,
            DefinitionTypeCivic,
            DefinitionTypeTenet,
            DefinitionTypeUnit,
            DefinitionTypeStatus,
            DefinitionTypeNaturalWonder,
            DefinitionTypeResource,
            DefinitionTypeFactionTrait,
            DefinitionTypeFaction,
            DefinitionTypeIdeology,
            DefinitionTypeIdeologySection,
            DefinitionTypeDiplomacy,
            DefinitionTypeDiplomaticAbility,
            DefinitionTypeAgreement,
            DefinitionTypeUnitAbility,
            DefinitionTypeTerrain,
            DefinitionTypeGrievance,
            DefinitionTypeEra,
            DefinitionTypePollution
        };

        // ---------------------------------------------------------------------------------------
        // Source values (DefinitionInspectionDto.Source).
        // ---------------------------------------------------------------------------------------
        public const string SourceEngine = "Engine";
        public const string SourceHumanizer = "Humanizer";
        public const string SourceUnsupported = "Unsupported";

        // ---------------------------------------------------------------------------------------
        // Failure reasons (DefinitionInspectionDto.FailureReason). "" = no failure.
        // ---------------------------------------------------------------------------------------
        public const string FailureReasonNone = "";

        /// <summary>The definitionType string is outside the supported enum.</summary>
        public const string FailureReasonUnknownDefinitionType = "UnknownDefinitionType";

        /// <summary>The request's DefinitionName was empty / malformed before any database lookup.</summary>
        public const string FailureReasonUnknownDefinition = "UnknownDefinition";

        /// <summary>The engine database does not contain the requested definition under that type.</summary>
        public const string FailureReasonDefinitionNotFound = "DefinitionNotFound";

        /// <summary>A civic was resolved but the requested choice name does not exist on it.</summary>
        public const string FailureReasonChoiceNotFound = "ChoiceNotFound";

        /// <summary>The endpoint/request had no usable viewer empire context (viewer index invalid).</summary>
        public const string FailureReasonNoViewerContext = "NoViewerContext";

        /// <summary>The supplied context city / army GUID is not owned by the viewer (or is unknown).</summary>
        public const string FailureReasonContextNotOwned = "ContextNotOwned";

        /// <summary>Reserved: instance context would be under the viewer's fog (v1 never emits instance data).</summary>
        public const string FailureReasonContextUnderFog = "ContextUnderFog";

        /// <summary>The engine <c>IEffectMapperService</c> is unavailable on this game build/frame.</summary>
        public const string FailureReasonEffectMapperUnavailable = "EffectMapperUnavailable";

        /// <summary>The sandbox is not started / no snapshot is ready, so no main-thread evaluation can run.</summary>
        public const string FailureReasonSandboxUnavailable = "SandboxUnavailable";

        /// <summary>The definition type exists but has no v1 evaluation path (e.g. diplomacy / narrative event choice).</summary>
        public const string FailureReasonUnsupportedDefinitionType = "UnsupportedDefinitionType";

        /// <summary>Generic unsupported request/feature fallback.</summary>
        public const string FailureReasonUnsupported = "Unsupported";

        /// <summary>Only humanizer-style text is available; no engine evaluation is exposed (degraded, labelled).</summary>
        public const string FailureReasonHumanizerOnly = "HumanizerOnly";

        /// <summary>The main-thread ticket wait exceeded its budget; nothing was read or cached.</summary>
        public const string FailureReasonTimedOut = "TimedOut";

        /// <summary>The engine evaluation threw / failed; nothing was fabricated or cached.</summary>
        public const string FailureReasonEngineEvaluationFailed = "EngineEvaluationFailed";

        /// <summary>All canonical failure reasons ("" is deliberately not part of this list).</summary>
        public static readonly IReadOnlyList<string> AllFailureReasons = new[]
        {
            FailureReasonUnknownDefinitionType,
            FailureReasonUnknownDefinition,
            FailureReasonDefinitionNotFound,
            FailureReasonChoiceNotFound,
            FailureReasonNoViewerContext,
            FailureReasonContextNotOwned,
            FailureReasonContextUnderFog,
            FailureReasonEffectMapperUnavailable,
            FailureReasonSandboxUnavailable,
            FailureReasonUnsupportedDefinitionType,
            FailureReasonUnsupported,
            FailureReasonHumanizerOnly,
            FailureReasonTimedOut,
            FailureReasonEngineEvaluationFailed
        };

        // ---------------------------------------------------------------------------------------
        // Warning codes (DefinitionInspectionDto.Warnings / DefinitionEffectGroupDto.Notes). Warnings
        // are informational; they never change a success into a failure.
        // ---------------------------------------------------------------------------------------
        public const string WarningCodeEmptyEffects = "EmptyEffects";
        public const string WarningCodeObsoleteDefinition = "ObsoleteDefinition";
        public const string WarningCodeCostModifiersUnavailable = "CostModifiersUnavailableForThisDefinitionType";
        public const string WarningCodeFirstOwnerEffectsNotIncluded = "FirstOwnerEffectsNotIncluded";
        public const string WarningCodeDescriptorLevelOnly = "DescriptorLevelOnly";

        /// <summary>
        /// Normalizes a raw <c>definitionType</c> string to its canonical value (trim +
        /// case-insensitive match + canonical aliases). Returns "" for unknown/empty input (fail-closed).
        /// </summary>
        public static string NormalizeDefinitionType(string rawDefinitionType)
        {
            if (string.IsNullOrEmpty(rawDefinitionType)) return string.Empty;
            string value = rawDefinitionType.Trim();
            if (value.Length == 0) return string.Empty;

            for (int i = 0; i < SupportedDefinitionTypes.Count; i++)
            {
                if (string.Equals(value, SupportedDefinitionTypes[i], StringComparison.OrdinalIgnoreCase))
                    return SupportedDefinitionTypes[i];
            }

            if (string.Equals(value, "legacyTrait", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "legacyFactionTrait", StringComparison.OrdinalIgnoreCase))
                return DefinitionTypeFactionTrait;

            if (string.Equals(value, "district", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "infrastructure", StringComparison.OrdinalIgnoreCase))
                return DefinitionTypeConstructible;

            if (string.Equals(value, "ideologyAxis", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "ideologyCombination", StringComparison.OrdinalIgnoreCase))
                return DefinitionTypeIdeology;

            return string.Empty;
        }

        /// <summary>True when <paramref name="canonicalDefinitionType"/> accepts a <c>choiceName</c> selector.</summary>
        public static bool SupportsChoiceName(string canonicalDefinitionType)
        {
            return string.Equals(canonicalDefinitionType, DefinitionTypeCivic, StringComparison.Ordinal) ||
                   string.Equals(canonicalDefinitionType, DefinitionTypeIdeology, StringComparison.Ordinal) ||
                   string.Equals(canonicalDefinitionType, DefinitionTypeIdeologySection, StringComparison.Ordinal) ||
                   string.Equals(canonicalDefinitionType, DefinitionTypeDiplomaticAbility, StringComparison.Ordinal) ||
                   string.Equals(canonicalDefinitionType, DefinitionTypeAgreement, StringComparison.Ordinal);
        }

        /// <summary>True when <see cref="NormalizeDefinitionType"/> resolves a v1 supported type.</summary>
        public static bool IsSupportedDefinitionType(string rawDefinitionType)
        {
            return NormalizeDefinitionType(rawDefinitionType).Length > 0;
        }

        /// <summary>True when the given failure reason is one of the canonical non-empty codes.</summary>
        public static bool IsKnownFailureReason(string failureReason)
        {
            if (string.IsNullOrEmpty(failureReason)) return false;
            for (int i = 0; i < AllFailureReasons.Count; i++)
            {
                if (string.Equals(failureReason, AllFailureReasons[i], StringComparison.Ordinal))
                    return true;
            }
            return false;
        }
    }
}
