using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Data.World;
using Amplitude.Mercury.Sandbox;
using Amplitude.Mercury.Simulation;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using AIGameSnapshot = Amplitude.Mercury.Interop.AI.GameSnapshot;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using Math = System.Math;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Batch 3 (P1): on-demand <c>inspect_definition</c> facade. Static definitions are public knowledge; every evaluation is scoped to the explicit viewer empire index and only the viewer's own settlement/army may be
    /// engine context (foreign/fogged instances fail closed with ContextNotOwned). No E0/cursor UI snapshot is
    /// touched and per-turn extraction never calls this; static results go through <see cref="DefinitionEffectCache"/>,
    /// viewer-scoped evaluations are live (CacheStatus=Bypass). Nothing here issues an order or mutates simulation state.
    /// </summary>
    internal static partial class DefinitionInspector
    {
        private const int TotalInspectTimeoutMs = 2500;

        /// <summary>Well-known game concepts that require live instance state (not static definitions): fail with UnsupportedDefinitionType.</summary>
        private static readonly HashSet<string> KnownUnsupportedTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ability",
            "narrativeEventChoice",
            "narrativeChoice"
        };

        private sealed class PreparedGroup
        {
            internal string Context = string.Empty;
            internal string Label = string.Empty;
            internal string EngineSource = string.Empty;
            internal readonly List<EffectMapperAccess.EffectLinesSnapshot> Snapshots = new List<EffectMapperAccess.EffectLinesSnapshot>();
            internal readonly List<string> SimpleLines = new List<string>();
            internal readonly List<string> Requirements = new List<string>();
            internal readonly List<string> Notes = new List<string>();
            internal UnitPropertiesSnapshot UnitStats;
            internal VeterancySnapshot VeterancyStats;
        }

        private sealed class PrepareResult
        {
            internal string FailureReason = string.Empty;
            internal string FailureMessage = string.Empty;
            internal string ResolvedDefinitionName = string.Empty;
            internal string ResolvedFromParticipationName = string.Empty;
            internal string LocalizedName = string.Empty;
            internal string ChoiceName = string.Empty;
            internal int Frame;
            internal int Turn;
            internal string GameId;
            internal string LoadId;
            internal string Variant = "static";
            internal bool Cacheable;
            internal bool CacheHit;
            internal string CacheKey = string.Empty;
            internal List<DefinitionEffectGroupDto> CachedGroups;
            internal List<string> CachedWarnings;
            internal int? CachedEffectiveDurationTurns;
            internal float? CachedGameSpeedMultiplier;
            internal List<string> CachedSourceWarnings = new List<string>();
            internal bool HasCityContext;
            internal ulong ContextCityGuid;
            internal RepeatableDefinition Ceremony;
            internal bool HasArmyContext;
            internal ulong ContextArmyGuid;
            internal SimulationEntityGUID UnitInstanceGuid;
            internal int? EffectiveDurationTurns;
            internal int? BaseDurationTurns;
            internal float? GameSpeedMultiplier;
            internal readonly List<string> Warnings = new List<string>();
            internal readonly List<string> SourceWarnings = new List<string>();
            internal readonly List<PreparedGroup> Groups = new List<PreparedGroup>();
            internal readonly List<DefinitionEffectGroupDto> PrecomputedGroups = new List<DefinitionEffectGroupDto>();
            internal readonly List<EffectMapperAccess.OperationSpec> Operations = new List<EffectMapperAccess.OperationSpec>();
        }

        private sealed class AssembledResult
        {
            internal List<DefinitionEffectGroupDto> Groups = new List<DefinitionEffectGroupDto>();
            internal List<string> Warnings = new List<string>();
        }

        private static void InspectCore(
            int empireIndex, DefinitionInspectionRequestDto request, DefinitionInspectionDto dto, Stopwatch stopwatch)
        {
            if (request == null)
            {
                Fail(dto, DefinitionInspectionCodes.FailureReasonUnknownDefinition, "Missing definition-inspection request body.");
                return;
            }

            string requestedType = request.DefinitionType ?? string.Empty;
            string canonicalType = DefinitionInspectionCodes.NormalizeDefinitionType(requestedType);
            if (canonicalType.Length == 0)
            {
                string supported = string.Join(", ", DefinitionInspectionCodes.SupportedDefinitionTypes);
                bool knownUnsupported = KnownUnsupportedTypes.Contains(requestedType.Trim());
                Fail(dto,
                    knownUnsupported ? DefinitionInspectionCodes.FailureReasonUnsupportedDefinitionType : DefinitionInspectionCodes.FailureReasonUnknownDefinitionType,
                    knownUnsupported
                        ? $"definitionType '{requestedType}' is not inspectable as a static definition (supported: {supported})."
                        : $"Unknown definitionType '{requestedType}'. Supported: {supported}.");
                return;
            }

            if (request.DurationTurns.HasValue &&
                (canonicalType!=DefinitionInspectionCodes.DefinitionTypeStatus || request.DurationTurns<=0))
            {
                Fail(dto,DefinitionInspectionCodes.FailureReasonUnsupported,
                    "Only a status preview accepts an explicit positive duration.");
                return;
            }
            string definitionName = (request.DefinitionName ?? string.Empty).Trim();
            dto.DefinitionType = canonicalType;
            dto.DefinitionName = definitionName;
            if (definitionName.Length == 0) { Fail(dto, DefinitionInspectionCodes.FailureReasonUnknownDefinition, "definitionName is required."); return; }
            if (request.ContextTileIndex >= 0)
            {
                Fail(dto, DefinitionInspectionCodes.FailureReasonUnsupported,
                    "contextTileIndex is not evaluated by inspect_definition (tile INSTANCE effects are not exposed); " +
                    "for district placement breakdown use map_city on that tile, otherwise remove contextTileIndex. " +
                    "contextArmyId is supported only for definitionType=unit (your own unit instance).");
                return;
            }
            if (empireIndex < 0)
            {
                Fail(dto, DefinitionInspectionCodes.FailureReasonNoViewerContext, "The viewer empireIndex is invalid; inspect_definition always evaluates for one explicit major empire.");
                return;
            }
            bool cityContextRequested = !string.IsNullOrWhiteSpace(request.ContextCityId);
            if (cityContextRequested && !string.Equals(canonicalType, DefinitionInspectionCodes.DefinitionTypeConstructible, StringComparison.Ordinal))
            {
                Fail(dto, DefinitionInspectionCodes.FailureReasonUnsupported, "contextCityId is only supported for definitionType=constructible (remove it for other types).");
                return;
            }
            if (!SandboxManager.IsStarted)
            {
                Fail(dto, DefinitionInspectionCodes.FailureReasonSandboxUnavailable, "The game sandbox is not started; definition inspection is unavailable.");
                return;
            }
            if (!EffectMapperAccess.TryEnterEvaluation(RemainingMs(stopwatch)))
            {
                Fail(dto, DefinitionInspectionCodes.FailureReasonTimedOut, "Another engine / definition evaluation is still in progress; retry shortly.");
                return;
            }

            try
            {
                if (!EffectMapperAccess.TryRunOnMainThread(
                        () => Prepare(empireIndex, request, canonicalType, definitionName, cityContextRequested, dto.LoadId),
                        RemainingMs(stopwatch), out PrepareResult prepare, out string mainThreadError, out bool mainThreadTimedOut))
                {
                    Fail(dto,
                        mainThreadTimedOut ? DefinitionInspectionCodes.FailureReasonTimedOut : DefinitionInspectionCodes.FailureReasonEngineEvaluationFailed,
                        (mainThreadTimedOut ? "Definition resolution on the Unity main thread did not complete: " : "Definition resolution on the Unity main thread failed: ") + mainThreadError);
                    return;
                }
                if (prepare == null) { Fail(dto, DefinitionInspectionCodes.FailureReasonEngineEvaluationFailed, "Definition resolution returned no result."); return; }
                if (prepare.FailureReason.Length > 0) { Fail(dto, prepare.FailureReason, prepare.FailureMessage); return; }

                if (prepare.Frame < dto.SandboxFrame || prepare.LoadId != dto.LoadId ||
                    prepare.Turn != dto.Turn || !string.Equals(prepare.GameId, dto.GameId, StringComparison.Ordinal))
                {
                    Fail(dto, DefinitionInspectionCodes.FailureReasonSandboxUnavailable, "Session changed during inspection. Refresh the player view.");
                    return;
                }
                dto.SandboxFrame = prepare.Frame;
                var preparedScope = new DefinitionReadScope(empireIndex, prepare.GameId, prepare.LoadId,
                    prepare.Turn, prepare.Frame);
                if (!Current(preparedScope))
                {
                    Fail(dto, DefinitionInspectionCodes.FailureReasonSandboxUnavailable, "The inspection expired.");
                    return;
                }
                dto.DefinitionName = prepare.ResolvedDefinitionName;
                dto.LocalizedName = prepare.LocalizedName;
                dto.ChoiceName = prepare.ChoiceName ?? string.Empty;
                dto.EffectiveDurationTurns = prepare.CacheHit ? prepare.CachedEffectiveDurationTurns : prepare.EffectiveDurationTurns;
                dto.GameSpeedMultiplier = prepare.CacheHit ? prepare.CachedGameSpeedMultiplier : prepare.GameSpeedMultiplier;
                DefinitionResponse.AppendWarnings(dto.SourceWarnings, prepare.CacheHit ? prepare.CachedSourceWarnings : prepare.SourceWarnings);
                if (prepare.CacheHit)
                {
                    if (!CheckLiveScope(prepare, dto, stopwatch)) return;
                    var cached = new AssembledResult
                    {
                        Groups = prepare.CachedGroups ?? new List<DefinitionEffectGroupDto>(),
                        Warnings = prepare.CachedWarnings ?? new List<string>()
                    };
                    DefinitionResponse.AppendWarnings(cached.Warnings, prepare.Warnings);
                    DefinitionResponse.Populate(dto, cached.Groups, cached.Warnings);
                    dto.Succeeded = true;
                    dto.Source = DefinitionInspectionCodes.SourceEngine;
                    dto.CacheHit = true;
                    dto.CacheStatus = "Hit";
                    return;
                }

                if (prepare.Operations.Count > 0)
                {
                    if (!EffectMapperAccess.TryRunBatch(
                            prepare.Operations, RemainingMs(stopwatch), () => Current(preparedScope), preparedScope,
                            out List<EffectMapperAccess.OperationOutcome> outcomes,
                            out string batchFailureReason, out string batchFailureMessage))
                    {
                        Fail(dto, batchFailureReason, batchFailureMessage);
                        return;
                    }
                    for (int i = 0; i < outcomes.Count; i++)
                    {
                        EffectMapperAccess.OperationOutcome outcome = outcomes[i];
                        if (outcome.Succeeded) continue;
                        if (outcome.Optional)
                        {
                            DefinitionResponse.AddWarning(prepare.Warnings, "OptionalGroupUnavailable:" + outcome.Label + ":" + outcome.FailureReason);
                            continue;
                        }
                        Fail(dto, outcome.FailureReason, "Engine group '" + outcome.Label + "' (" + outcome.EngineSource + ") failed: " + outcome.FailureMessage);
                        return;
                    }
                }

                if (!CheckLiveScope(prepare, dto, stopwatch)) return;
                if (prepare.HasCityContext) dto.ContextCityId = prepare.ContextCityGuid.ToString(CultureInfo.InvariantCulture);
                if (prepare.HasArmyContext)
                {
                    dto.ContextArmyId = prepare.ContextArmyGuid.ToString(CultureInfo.InvariantCulture);
                    dto.ContextUnitId = ((ulong)prepare.UnitInstanceGuid).ToString(CultureInfo.InvariantCulture);
                }
                AssembledResult assembled = Assemble(prepare);
                // Only viewer-independent results may enter the shared static cache.
                if (prepare.Cacheable && prepare.CacheKey.Length > 0 && Current(preparedScope))
                    DefinitionEffectCache.Put(prepare.CacheKey, assembled.Groups, assembled.Warnings, prepare.LocalizedName,
                        prepare.EffectiveDurationTurns, prepare.GameSpeedMultiplier, prepare.SourceWarnings);

                DefinitionResponse.Populate(dto, assembled.Groups, assembled.Warnings);
                dto.ResolvedFromParticipationName = prepare.ResolvedFromParticipationName;
                dto.Succeeded = true;
                dto.Source = DefinitionInspectionCodes.SourceEngine;
                dto.CacheHit = false;
                dto.CacheStatus = prepare.Cacheable ? "Miss" : "Bypass";
            }
            finally
            {
                EffectMapperAccess.ExitEvaluation();
            }
        }

        private static PrepareResult Prepare(
            int empireIndex, DefinitionInspectionRequestDto request, string canonicalType,
            string definitionName, bool cityContextRequested, string expectedLoad)
        {
            var result = new PrepareResult { LoadId = SnapshotSyncHook.CurrentRulesLoadId };
            string cacheScope = SnapshotSyncHook.CacheKey;
            if (result.LoadId != expectedLoad || string.IsNullOrWhiteSpace(cacheScope) ||
                !SnapshotSyncHook.MatchesLoad(expectedLoad)) return null;

            AIGameSnapshot game = AISnapshots.Game;
            if (game == null || game.MajorEmpires == null)
            {
                result.FailureReason = DefinitionInspectionCodes.FailureReasonSandboxUnavailable;
                result.FailureMessage = "The AI game snapshot is not ready yet; retry on a later frame.";
                return result;
            }

            result.Frame = game.SandboxFrame;
            result.Turn = game.Turn;
            result.GameId = SandboxAccess.GameId ?? string.Empty;
            AIEmpire viewer = FindViewerEmpire(game, empireIndex);
            if (viewer == null)
            {
                result.FailureReason = DefinitionInspectionCodes.FailureReasonNoViewerContext;
                result.FailureMessage = "Empire " + empireIndex + " was not found in the current match.";
                return result;
            }

            SimulationEntityGUID contextGuid = SimulationEntityGUID.Zero;
            if (cityContextRequested)
            {
                if (!TryParseEntityGuid(request.ContextCityId, out ulong cityGuid))
                {
                    result.FailureReason = DefinitionInspectionCodes.FailureReasonContextNotOwned;
                    result.FailureMessage = "contextCityId '" + request.ContextCityId + "' is not a valid simulation entity id.";
                    return result;
                }
                if (!ViewerOwnsSettlement(viewer, cityGuid))
                {
                    result.FailureReason = DefinitionInspectionCodes.FailureReasonContextNotOwned;
                    result.FailureMessage = "City " + cityGuid.ToString(CultureInfo.InvariantCulture) + " is not owned by Empire " + empireIndex + "; only your own cities may be used as definition context.";
                    return result;
                }
                contextGuid = new SimulationEntityGUID(cityGuid);
                result.HasCityContext = true;
                result.ContextCityGuid = cityGuid;
                result.Ceremony = VisibleCeremony(viewer, cityGuid, definitionName);
            }
            if (!EffectMapperAccess.IsAvailableOnMainThread(out string unavailableMessage))
            {
                result.FailureReason = DefinitionInspectionCodes.FailureReasonEffectMapperUnavailable;
                result.FailureMessage = unavailableMessage;
                return result;
            }
            if (IsSocietyDefinitionType(canonicalType) || IsExtendedDefinitionType(canonicalType))
            {
                if (!string.IsNullOrWhiteSpace(request.ContextArmyId) || !string.IsNullOrWhiteSpace(request.ContextUnitId))
                { result.FailureReason = DefinitionInspectionCodes.FailureReasonUnsupported; result.FailureMessage = "contextArmyId/contextUnitId is only evaluated for definitionType=unit."; return result; }
                if (!TryResolveSocietyOrExtended(canonicalType, definitionName, request.ChoiceName,
                        out ResolvedSocietyDefinition extResolved, out string extFailReason, out string extFailMsg))
                { result.FailureReason = extFailReason; result.FailureMessage = extFailMsg; return result; }
                PopulateSocietyPrepareResult(result, extResolved, empireIndex);
                return result;
            }
            if (canonicalType == DefinitionInspectionCodes.DefinitionTypeResource)
            {
                if (!TryResolveResourceDefinitionNameFromL4(definitionName, out string l4ResName, out List<string> ambRes))
                { FailAmbiguous("ResourceDefinition", definitionName, ambRes, out result.FailureReason, out result.FailureMessage); return result; }
                definitionName = l4ResName;
                if (TryResolveStrategicResource(definitionName, out ResolvedSocietyDefinition strategicResolved, out List<string> ambStrat))
                {
                    if (!string.IsNullOrWhiteSpace(request.ContextArmyId) || !string.IsNullOrWhiteSpace(request.ContextUnitId))
                    { result.FailureReason = DefinitionInspectionCodes.FailureReasonUnsupported; result.FailureMessage = "contextArmyId/contextUnitId is only evaluated for definitionType=unit."; return result; }
                    PopulateSocietyPrepareResult(result, strategicResolved, empireIndex);
                    return result;
                }
                if (ambStrat != null && ambStrat.Count > 1)
                { FailAmbiguous("StrategicResourceDefinition", definitionName, ambStrat, out result.FailureReason, out result.FailureMessage); return result; }
            }
            if (canonicalType == DefinitionInspectionCodes.DefinitionTypeStatus)
            {
                if (!TryResolveStatusDefinitionNameDynamic(definitionName, out string resolvedStatus, out List<string> ambStatus))
                { FailAmbiguous("StatusDefinition", definitionName, ambStatus, out result.FailureReason, out result.FailureMessage); return result; }
                definitionName = resolvedStatus;
            }
            DefinitionDatabaseResolver.ResolvedDefinition resolved;
            if (!ReferenceEquals(result.Ceremony, null))
                resolved = new DefinitionDatabaseResolver.ResolvedDefinition
                    { Definition = result.Ceremony, ResolvedName = result.Ceremony.Name.ToString() };
            else if (!DefinitionDatabaseResolver.TryResolve(
                    canonicalType, definitionName, request.ChoiceName, request.DurationTurns,
                    out resolved, out string failureReason, out string failureMessage))
            {
                if (canonicalType == DefinitionInspectionCodes.DefinitionTypeConstructible &&
                    TryResolveNationalProjectFamily(viewer, definitionName, contextGuid, out ResolvedSocietyDefinition familyRes))
                { PopulateNationalProjectFamilyResult(result, request, familyRes, empireIndex); return result; }
                result.FailureReason = failureReason;
                result.FailureMessage = canonicalType == DefinitionInspectionCodes.DefinitionTypeStatus
                    ? BuildStatusNotFoundMessage(definitionName, failureMessage)
                    : failureMessage;
                return result;
            }

            // Check before resolving a title or reading cached effects, including participation aliases.
            if ((cityContextRequested && resolved.Definition is RepeatableDefinition && ReferenceEquals(result.Ceremony, null)) ||
                (resolved.Definition is ArtificialWonderDefinition card &&
                 !SandboxWondersL1Access.ReadVisibleClaim(empireIndex,card.Name,out _,out _)))
            {
                result.FailureReason = DefinitionInspectionCodes.FailureReasonDefinitionNotFound;
                result.FailureMessage = "No ConstructibleDefinition with DefinitionName '" + definitionName +
                    "' was found in the loaded game databases (check the HUD spelling).";
                return result;
            }
            result.ResolvedDefinitionName = resolved.ResolvedName;
            if (resolved.ResolvedFromParticipation) result.ResolvedFromParticipationName = definitionName;
            result.ChoiceName = resolved.ChoiceName;
            result.LocalizedName = resolved.Definition is StatusDefinition stLocalized
                ? ResolveStatusLocalizedTitle(stLocalized, resolved.ResolvedName)
                : DefinitionDatabaseResolver.LocalizeDefinitionName(resolved.ResolvedName);
            DefinitionResponse.AppendWarnings(result.Warnings, resolved.Warnings);
            DefinitionResponse.AppendWarnings(result.SourceWarnings, resolved.SourceWarnings);
            result.EffectiveDurationTurns = resolved.EffectiveDurationTurns;
            result.BaseDurationTurns = resolved.BaseDurationTurns;
            result.GameSpeedMultiplier = resolved.GameSpeedMultiplier;
            if (DefinitionDatabaseResolver.IsObsoleteDefinition(resolved.Definition))
                DefinitionResponse.AddWarning(result.Warnings, DefinitionInspectionCodes.WarningCodeObsoleteDefinition);
            if ((!string.IsNullOrWhiteSpace(request.ContextArmyId) || !string.IsNullOrWhiteSpace(request.ContextUnitId)) &&
                !TryPrepareUnitInstance(result, viewer, canonicalType, resolved, request.ContextArmyId, request.ContextUnitId))
                return result;

            if (!SnapshotSyncHook.MatchesLoad(result.LoadId)) return null;
            DefinitionEffectCache.PrepareScope(cacheScope, Databases.CurrentRevision, LocalizationResolver.GetCurrentLanguage());
            result.Cacheable = result.GameId.Length > 0 && result.Frame >= 0 && !resolved.ResolvedFromParticipation &&
                IsCacheableResult(canonicalType, resolved, result.HasCityContext, result.HasArmyContext);
            if (result.Cacheable)
            {
                // Cache provenance is returned to callers. A lookup by a different viewer must
                // never be observable as a cache hit, even for a public, static definition.
                result.Variant = empireIndex.ToString(CultureInfo.InvariantCulture) + "|" + result.Turn.ToString(CultureInfo.InvariantCulture) +
                    "|" + result.Frame.ToString(CultureInfo.InvariantCulture) + "|" + BuildVariant(canonicalType, resolved);
                if (DefinitionEffectCache.TryMakeKey(canonicalType, resolved.ResolvedName, result.Variant, out string cacheKey))
                {
                    result.CacheKey = cacheKey;
                    if (DefinitionEffectCache.TryGet(cacheKey,
                            out List<DefinitionEffectGroupDto> cachedGroups,
                            out List<string> cachedWarnings,
                            out string cachedLocalizedName,
                            out int? cachedEffectiveDuration,
                            out float? cachedGameSpeedMultiplier,
                            out List<string> cachedSourceWarnings))
                    {
                        result.CacheHit = true;
                        result.CachedGroups = cachedGroups;
                        result.CachedWarnings = cachedWarnings;
                        result.CachedEffectiveDurationTurns = cachedEffectiveDuration;
                        result.CachedGameSpeedMultiplier = cachedGameSpeedMultiplier;
                        result.CachedSourceWarnings = cachedSourceWarnings ?? new List<string>();
                        if (!string.IsNullOrEmpty(cachedLocalizedName)) result.LocalizedName = cachedLocalizedName;
                        return result;
                    }
                }
                else
                {
                    result.Cacheable = false;
                }
            }

            BuildOperations(result, canonicalType, resolved, contextGuid, empireIndex);
            return result;
        }

        private static void BuildOperations(
            PrepareResult result, string canonicalType, DefinitionDatabaseResolver.ResolvedDefinition resolved,
            SimulationEntityGUID contextGuid, int empireIndex)
        {
            switch (canonicalType)
            {
                case DefinitionInspectionCodes.DefinitionTypeConstructible:
                    BuildConstructibleOperations(result, (ConstructibleDefinition)resolved.Definition, contextGuid, empireIndex);
                    break;

                case DefinitionInspectionCodes.DefinitionTypeTechnology:
                {
                    var definition = (TechnologyDefinition)resolved.Definition;
                    PreparedGroup group = AddGroup(result, "Definition", "Effects (viewer-scoped)",
                        "GetSimulationEventEffectsEvaluation(tech.SimulationEventEffects, viewer)");
                    AddSimulationEventOperation(result, group, definition.SimulationEventEffects, empireIndex);
                    break;
                }

                case DefinitionInspectionCodes.DefinitionTypeCivic:
                {
                    var choice = (CivicChoice)resolved.Choice;
                    PreparedGroup group = AddGroup(result, "Definition", "Effects (civic choice, viewer-scoped)",
                        "GetSimulationEventEffectsEvaluation(civicChoice.SimulationEventEffects, viewer)");
                    AddSimulationEventOperation(result, group, choice == null ? null : choice.SimulationEventEffects, empireIndex);
                    break;
                }

                case DefinitionInspectionCodes.DefinitionTypeFactionTrait:
                {
                    var definition = (FactionTrait)resolved.Definition;
                    PreparedGroup group = AddGroup(result, "Definition", "Effects (viewer-scoped)",
                        "GetSimulationEventEffectsEvaluation(trait.SimulationEventEffects, viewer)");
                    AddSimulationEventOperation(result, group, definition.SimulationEventEffects, empireIndex);
                    break;
                }

                case DefinitionInspectionCodes.DefinitionTypeFaction:
                    BuildFactionOperations(result, (FactionDefinition)resolved.Definition, empireIndex);
                    break;

                case DefinitionInspectionCodes.DefinitionTypeTenet:
                    BuildTenetOperations(result, (TenetDefinition)resolved.Definition);
                    break;

                case DefinitionInspectionCodes.DefinitionTypeUnit:
                    BuildUnitOperations(result, (UnitDefinition)resolved.Definition);
                    break;

                case DefinitionInspectionCodes.DefinitionTypeStatus:
                {
                    var stDef = resolved.Definition as StatusDefinition;
                    PreparedGroup group = AddGroup(result, "Definition", "Status preview effects",
                        "GetStatusEffectsPreview(statusName, duration)");
                    var snapshot = AddSnapshot(group);
                    // B-L3: non-positive duration must never reach the engine status preview (engine LogError); skip + report.
                    if (resolved.DurationTurns == StatusDefinition.Forever)
                    {
                        DefinitionResponse.AddWarning(result.Warnings, "DurationForever");
                        AddStatusStaticDescriptorOperations(result, group, stDef);
                    }
                    else if (resolved.DurationTurns > 0)
                        TryAddOperation(result, EffectMapperAccess.CreateStatusPreviewSpec(
                            "StatusPreview", group.EngineSource, resolved.ResolvedName, resolved.DurationTurns.Value, snapshot, false));
                    else
                    {
                        DefinitionResponse.AddWarning(result.Warnings, "DurationUnavailable: the status definition exposes no valid preview duration; engine status preview skipped.");
                        AddStatusStaticDescriptorOperations(result, group, stDef);
                    }
                    AddStatusMetadataGroup(result, stDef, resolved.ResolvedName);
                    break;
                }

                case DefinitionInspectionCodes.DefinitionTypeNaturalWonder:
                {
                    var definition = (NaturalWonderDefinition)resolved.Definition;
                    PreparedGroup group = AddGroup(result, "Definition", "Effects (descriptors)",
                        "GetUnlockEmpireBonusEffects(naturalWonder.EffectDescritorReferences)");
                    AddDescriptorOperations(result, group, definition.EffectDescritorReferences);
                    break;
                }

                case DefinitionInspectionCodes.DefinitionTypeResource:
                    BuildResourceOperations(result, (LuxuryResourceDefinition)resolved.Definition);
                    break;
            }
        }

        private static void BuildConstructibleOperations(
            PrepareResult result, ConstructibleDefinition definition, SimulationEntityGUID contextGuid, int empireIndex)
        {
            string engineSource = result.HasCityContext
                ? "GetConstructibleEffects(def, contextCity)"
                : "GetConstructibleEffects(def, Zero)";
            PreparedGroup group = AddGroup(result, "Definition", "Effects (definition)", engineSource);
            var snapshot = AddSnapshot(group);
            TryAddOperation(result, EffectMapperAccess.CreateConstructibleSpec(
                "Definition", engineSource, definition, contextGuid, snapshot, false));

            // Only SettlementImprovementDefinition and NationalProjectDefinition evaluation branches fill the
            // engine CostModifierOutput (recon_b3/effectmapper_inspect.md section 0.2). Never synthesize the lines.
            if (!(definition is SettlementImprovementDefinition) && !(definition is NationalProjectDefinition))
                DefinitionResponse.AddWarning(result.Warnings, DefinitionInspectionCodes.WarningCodeCostModifiersUnavailable);

            if (definition is ArtificialWonderDefinition wonder)
            {
                PreparedGroup overallGroup = AddGroup(result, "Overall", "Wonder overall effects (viewer-scoped)",
                    "GetSimulationEventEffectsEvaluation(wonder.OverallSimulationEventEffects, viewer)");
                if (wonder.OverallSimulationEventEffects != null && wonder.OverallSimulationEventEffects.Length > 0)
                {
                    var overallSnapshot = AddSnapshot(overallGroup);
                    TryAddOperation(result, EffectMapperAccess.CreateSimulationEventSpec(
                        "WonderOverall", overallGroup.EngineSource, wonder.OverallSimulationEventEffects,
                        empireIndex, overallSnapshot, true));
                }
                else
                {
                    DefinitionResponse.AddWarning(result.Warnings,
                        "WonderOverallEffectsUnavailable: the engine exposes no overall effects for this wonder.");
                }

                if (wonder.OwnerSimulationEventEffects != null && wonder.OwnerSimulationEventEffects.Length > 0)
                {
                    PreparedGroup ownerGroup = AddGroup(result, "Owner", "Wonder owner effects (viewer-scoped)",
                        "GetSimulationEventEffectsEvaluation(wonder.OwnerSimulationEventEffects, viewer)");
                    var ownerSnapshot = AddSnapshot(ownerGroup);
                    TryAddOperation(result, EffectMapperAccess.CreateSimulationEventSpec(
                        "WonderOwner", ownerGroup.EngineSource, wonder.OwnerSimulationEventEffects,
                        empireIndex, ownerSnapshot, true));
                }

                if (wonder.FirstOwnerSimulationEventEffects != null && wonder.FirstOwnerSimulationEventEffects.Length > 0)
                {
                    PreparedGroup firstOwnerGroup = AddGroup(result, "FirstOwner", "Wonder first-owner effects (viewer-scoped)",
                        "GetSimulationEventEffectsEvaluation(wonder.FirstOwnerSimulationEventEffects, viewer)");
                    var firstOwnerSnapshot = AddSnapshot(firstOwnerGroup);
                    TryAddOperation(result, EffectMapperAccess.CreateSimulationEventSpec(
                        "WonderFirstOwner", firstOwnerGroup.EngineSource, wonder.FirstOwnerSimulationEventEffects,
                        empireIndex, firstOwnerSnapshot, true));
                }
            }

            if (result.HasCityContext && definition is SettlementImprovementDefinition improvement)
                AddInfrastructureGainPreview(result, improvement, empireIndex);
            AddConstructibleMetadataGroup(result, definition, empireIndex);
        }

        private static void BuildUnitOperations(PrepareResult result, UnitDefinition definition)
        {
            if (result.HasArmyContext)
            {
                // v0.6.5 (EFF-001): viewer-owned unit INSTANCE numeric card + veterancy (viewer-scoped, Bypass).
                const string instanceSource = "GetUnitProperties(unitGuid)";
                PreparedGroup instanceGroup = AddGroup(result, "UnitInstance", "Own unit instance properties", instanceSource);
                var instanceStats = new UnitPropertiesSnapshot();
                instanceGroup.UnitStats = instanceStats;
                AddUnitAbilitiesNote(instanceGroup, definition);
                TryAddOperation(result, EffectMapperAccess.CreateUnitInstancePropertiesSpec("UnitInstance", instanceSource, result.UnitInstanceGuid, instanceStats, false));

                const string veterancySource = "GetVeterancyEffectsAsyncOperation(unitGuid)";
                PreparedGroup veterancyGroup = AddGroup(result, "Veterancy", "Veterancy: already-applied effects", veterancySource);
                var veterancyStats = new VeterancySnapshot();
                veterancyGroup.VeterancyStats = veterancyStats;
                EffectMapperAccess.EffectLinesSnapshot appliedSnapshot = AddSnapshot(veterancyGroup);
                PreparedGroup nextGroup = AddGroup(result, "VeterancyNext", "Veterancy: next unlock effects", veterancySource);
                EffectMapperAccess.EffectLinesSnapshot nextSnapshot = AddSnapshot(nextGroup);
                TryAddOperation(result, EffectMapperAccess.CreateVeterancySpec("Veterancy", veterancySource, result.UnitInstanceGuid, veterancyStats, appliedSnapshot, nextSnapshot, true));
            }
            else
            {
                PreparedGroup statsGroup = AddGroup(result, "UnitStats", "Base UnitStats", "GetUnitProperties(def, Zero)");
                var statsSnapshot = new UnitPropertiesSnapshot();
                statsGroup.UnitStats = statsSnapshot;
                AddUnitAbilitiesNote(statsGroup, definition);
                TryAddOperation(result, EffectMapperAccess.CreateUnitPropertiesSpec("UnitStats", statsGroup.EngineSource, definition, statsSnapshot, false));
            }
            PreparedGroup descriptorGroup = AddGroup(result, "Descriptors", "Additional Descriptor Modifiers", "GetUnlockEmpireBonusEffects(unit.AllDescriptors)");
            AddDescriptorOperations(result, descriptorGroup, definition.AllDescriptors);
        }

        /// <summary>v0.6.5 (EFF-005/EFF-006): whole-faction card (legacy/faction traits + emblematic quarter/unit); trait effects are viewer-scoped (Bypass), quarter/unit cards are static definition evaluations.</summary>
        private static void BuildFactionOperations(PrepareResult result, FactionDefinition faction, int empireIndex)
        {
            AddFactionTraitGroups(result, "LegacyTraits", "Legacy trait", faction.LegacyTraits, empireIndex);
            AddFactionTraitGroups(result, "FactionTraits", "Faction trait", faction.Traits, empireIndex);
            ExtensionDistrictDefinition[] quarters = faction.EmblematicExtensionDefinitions;
            if (quarters != null)
            {
                for (int i = 0; i < quarters.Length; i++)
                {
                    ExtensionDistrictDefinition quarter = quarters[i];
                    if (quarter == null) continue;
                    string name = DefinitionDatabaseResolver.GetElementName(quarter, string.Empty);
                    PreparedGroup group = AddGroup(result, "EmblematicQuarter",
                        "Emblematic quarter: " + DefinitionDatabaseResolver.LocalizeDefinitionName(name), "GetConstructibleEffects(emblematicQuarter, Zero)");
                    TryAddOperation(result, EffectMapperAccess.CreateConstructibleSpec("EmblematicQuarter:" + name, group.EngineSource, quarter, SimulationEntityGUID.Zero, AddSnapshot(group), true));
                }
            }
            UnitDefinition[] units = faction.EmblematicUnitDefinitions;
            if (units != null)
            {
                for (int i = 0; i < units.Length; i++)
                {
                    UnitDefinition unit = units[i];
                    if (unit == null) continue;
                    string name = DefinitionDatabaseResolver.GetElementName(unit, string.Empty);
                    PreparedGroup group = AddGroup(result, "EmblematicUnit",
                        "Emblematic unit: " + DefinitionDatabaseResolver.LocalizeDefinitionName(name), "GetUnitProperties(emblematicUnit, Zero)");
                    var stats = new UnitPropertiesSnapshot();
                    stats.AddUnitPopCost(UnitPropertiesSnapshot.ReadUnitPopCost(unit));
                    group.UnitStats = stats;
                    TryAddOperation(result, EffectMapperAccess.CreateUnitPropertiesSpec("EmblematicUnit:" + name, group.EngineSource, unit, stats, true));
                }
            }
            if (result.Groups.Count == 0)
                DefinitionResponse.AddWarning(result.Warnings,
                    "FactionHasNoStaticTraitsOrEmblematicDefinitions: the engine database exposes no legacy/faction trait or emblematic quarter/unit for this faction.");
        }

        private static void AddSimulationEventOperation(PrepareResult result, PreparedGroup group, SimulationEventEffect[] effects, int viewerEmpireIndex)
        {
            if (effects == null || effects.Length == 0)
            {
                DefinitionResponse.AddWarning(result.Warnings, "NoSimulationEventEffects: the definition carries no simulation-event effects.");
                return;
            }
            TryAddOperation(result, EffectMapperAccess.CreateSimulationEventSpec(group.Context, group.EngineSource, effects, viewerEmpireIndex, AddSnapshot(group), false));
        }

        private static void BuildSocietyOperations(PrepareResult result, ResolvedSocietyDefinition resolved, int empireIndex)
        {
            for (int i = 0; i < resolved.Groups.Count; i++)
            {
                SocietyGroupBlueprint bp = resolved.Groups[i];
                PreparedGroup group = AddGroup(result, bp.Context, bp.Label, bp.EngineSource);
                if (bp.SimpleLines.Count > 0) group.SimpleLines.AddRange(bp.SimpleLines);
                if (bp.Requirements.Count > 0) group.Requirements.AddRange(bp.Requirements);
                if (bp.Notes.Count > 0) group.Notes.AddRange(bp.Notes);
                if (bp.SimulationEffects != null && bp.SimulationEffects.Length > 0) AddSimulationEventOperation(result, group, bp.SimulationEffects, empireIndex);
                if (bp.DescriptorReferences != null && bp.DescriptorReferences.Length > 0) AddDescriptorOperations(result, group, bp.DescriptorReferences);
                for (int d = 0; d < bp.DescriptorNames.Count; d++)
                    if (!string.IsNullOrEmpty(bp.DescriptorNames[d]))
                        TryAddOperation(result, EffectMapperAccess.CreateDescriptorSpec("Descriptor:" + bp.DescriptorNames[d], "GetUnlockEmpireBonusEffects(" + bp.DescriptorNames[d] + ")", bp.DescriptorNames[d], AddSnapshot(group), false));
            }
        }

        private static void AddDescriptorOperations(PrepareResult result, PreparedGroup group, DatatableElementReference[] references)
        {
            if (references == null) return;
            for (int i = 0; i < references.Length; i++)
            {
                string name = DefinitionDatabaseResolver.SafeElementName(references[i]);
                if (!string.IsNullOrEmpty(name))
                    TryAddOperation(result, EffectMapperAccess.CreateDescriptorSpec("Descriptor:" + name, "GetUnlockEmpireBonusEffects(" + name + ")", name, AddSnapshot(group), false));
            }
        }

        private static void AddCostModifierOperations(PrepareResult result, PreparedGroup group, DatatableElementReference[] references)
        {
            if (references == null) return;
            for (int i = 0; i < references.Length; i++)
            {
                string name = DefinitionDatabaseResolver.SafeElementName(references[i]);
                if (string.IsNullOrEmpty(name)) continue;
                if (!(DefinitionDatabaseResolver.GetDatabaseElement(typeof(CostModifierDefinition), name) is CostModifierDefinition definition))
                { DefinitionResponse.AddWarning(result.Warnings, "CostModifierReferenceUnresolved:" + name); continue; }
                TryAddOperation(result, EffectMapperAccess.CreateCostModifierSpec("CostModifier:" + name, "GetCostModifierAsyncOperation(" + name + ")", definition, AddSnapshot(group), false));
            }
        }

        private static void AddStatusStaticDescriptorOperations(PrepareResult result, PreparedGroup group, StatusDefinition stDef)
        {
            if (stDef == null) return;
            group.EngineSource = "GetUnlockEmpireBonusEffects(status.Descriptor) + GetCostModifierAsyncOperation(status.CostModifier)";
            AddDescriptorOperations(result, group, new[] { stDef.Descriptor });
            AddCostModifierOperations(result, group, new[] { stDef.CostModifier });
        }

        private static PreparedGroup AddGroup(PrepareResult result, string context, string label, string engineSource)
        { var group = new PreparedGroup { Context = context, Label = label, EngineSource = engineSource }; result.Groups.Add(group); return group; }

        private static EffectMapperAccess.EffectLinesSnapshot AddSnapshot(PreparedGroup group)
        { var snapshot = new EffectMapperAccess.EffectLinesSnapshot(); group.Snapshots.Add(snapshot); return snapshot; }

        private static bool TryAddOperation(PrepareResult result, EffectMapperAccess.OperationSpec spec) { result.Operations.Add(spec); return true; }

        // Viewer / context gating (no foreign or fogged instance data is ever read).
        // The mapper can yield over several Unity updates. Do not use the ownership check made
        // at request start as authorization to publish an instance preview after the batch.
        private static bool CheckLiveScope(PrepareResult prepared, DefinitionInspectionDto dto, Stopwatch timer)
        {
            var scope = new DefinitionReadScope(dto.ViewerEmpireIndex, prepared.GameId, prepared.LoadId,
                prepared.Turn, prepared.Frame);
            if (!scope.Accepts(dto) || !Current(scope))
            {
                Fail(dto, DefinitionInspectionCodes.FailureReasonSandboxUnavailable, "The inspection expired.");
                return false;
            }
            if (prepared.Operations.Count == 0 && !prepared.HasArmyContext && !prepared.HasCityContext) return true;
            bool ran = EffectMapperAccess.TryRunOnMainThread(() =>
            {
                var game = AISnapshots.Game;
                if (game == null || !Current(scope))
                    return false;
                var viewer = FindViewerEmpire(game, dto.ViewerEmpireIndex);
                if (viewer == null) return false;
                if (prepared.HasCityContext && !ViewerOwnsSettlement(viewer, prepared.ContextCityGuid)) return false;
                if (!ReferenceEquals(prepared.Ceremony, null) && !ReferenceEquals(prepared.Ceremony,
                    VisibleCeremony(viewer, prepared.ContextCityGuid, prepared.ResolvedDefinitionName))) return false;
                if (!prepared.HasArmyContext) return true;
                var army = FindViewerArmy(viewer, prepared.ContextArmyGuid);
                return army != null &&
                    TryFindUnitInstance(army, prepared.ResolvedDefinitionName, (ulong)prepared.UnitInstanceGuid, out ulong unitGuid, out _, out _) &&
                    unitGuid == (ulong)prepared.UnitInstanceGuid;
            }, RemainingMs(timer), out bool valid, out _, out bool timedOut);
            if (ran && valid) return true;
            Fail(dto, timedOut ? DefinitionInspectionCodes.FailureReasonTimedOut : DefinitionInspectionCodes.FailureReasonSandboxUnavailable,
                "Inspection context changed or could not be revalidated. Refresh the player view.");
            return false;
        }

        // Assembly of captured engine output into DTO groups.
        private static DefinitionEffectGroupDto BuildBaseGroup(PreparedGroup prepared, List<DefinitionEffectGroupDto> conditionGroups)
        {
            var group = NewGroupDto(prepared);
            if (prepared.SimpleLines.Count > 0) group.SimpleEffectLines.AddRange(prepared.SimpleLines);
            if (prepared.Requirements.Count > 0) group.Requirements.AddRange(prepared.Requirements);
            if (prepared.Notes.Count > 0) group.Notes.AddRange(prepared.Notes);
            if (prepared.UnitStats != null) prepared.UnitStats.CopyTo(group, group.SimpleEffectLines);
            if (prepared.VeterancyStats != null) prepared.VeterancyStats.CopyTo(group, group.SimpleEffectLines);
            for (int s = 0; s < prepared.Snapshots.Count; s++)
            {
                // Condition indexes are local to one evaluation. Identical localized
                // headers can represent different engine conditions or descriptors.
                var byCondition = new Dictionary<int, DefinitionEffectGroupDto>();
                EffectMapperAccess.EffectLinesSnapshot snapshot = prepared.Snapshots[s];
                group.SimpleEffectLines.AddRange(snapshot.SimpleEffectLines);
                group.CostModifierLines.AddRange(snapshot.CostModifierLines);
                for (int b = 0; b < snapshot.BreakdownLines.Count; b++)
                    group.Notes.Add(snapshot.BreakdownLines[b]);
                for (int e = 0; e < snapshot.EffectLines.Count; e++)
                {
                    int conditionIndex = e < snapshot.ConditionIndexPerEffect.Count ? snapshot.ConditionIndexPerEffect[e] : -1;
                    bool mapped = e < snapshot.HasConditionIndex.Count && snapshot.HasConditionIndex[e];
                    string header = mapped && conditionIndex >= 0 && conditionIndex < snapshot.Conditions.Count
                        ? snapshot.Conditions[conditionIndex] : null;
                    bool inlineOrUnconditional = mapped && (conditionIndex == -1 ||
                        (conditionIndex >= 0 && conditionIndex < snapshot.Conditions.Count && string.IsNullOrEmpty(header)));
                    if (inlineOrUnconditional) { group.EffectLines.Add(snapshot.EffectLines[e]); continue; }
                    // A missing mapping has no grouping key. Never merge such rows by guessed header.
                    if (!mapped || !byCondition.TryGetValue(conditionIndex, out DefinitionEffectGroupDto conditionGroup))
                    {
                        conditionGroup = NewGroupDto(prepared);
                        conditionGroup.ConditionHeader = header;
                        conditionGroup.ConditionIndex = mapped ? (int?)conditionIndex : null;
                        if (mapped) byCondition[conditionIndex] = conditionGroup;
                        conditionGroups.Add(conditionGroup);
                    }
                    conditionGroup.EffectLines.Add(snapshot.EffectLines[e]);
                    conditionGroup.TotalLines = conditionGroup.EffectLines.Count;
                }
            }
            group.TotalLines = group.SimpleEffectLines.Count + group.EffectLines.Count + group.CostModifierLines.Count;
            return group;
        }

        private static DefinitionEffectGroupDto NewGroupDto(PreparedGroup prepared) =>
            new DefinitionEffectGroupDto { Context = prepared.Context, Label = prepared.Label, EngineSource = prepared.EngineSource };

        private static int RemainingMs(Stopwatch stopwatch) => Math.Max(50, TotalInspectTimeoutMs - (int)stopwatch.ElapsedMilliseconds);
    }
}
