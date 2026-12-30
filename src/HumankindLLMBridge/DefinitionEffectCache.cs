using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Data.World;
using HarmonyLib;
using HumankindArena.Contracts;
using Math = System.Math;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Batch 3 (P1): per-match cache of viewer-independent static definition effects (scope = GameId +
    /// Databases.CurrentRevision + language; failures/partial results never cached; viewer-scoped evaluations never
    /// inserted; values deep-cloned). Also hosts <see cref="DefinitionDatabaseResolver"/> and <see cref="DefinitionResponse"/>.
    /// </summary>
    internal static class DefinitionEffectCache
    {
        internal const int MaxEntries = 1024;
        internal const int MaxTotalCharacters = 2_000_000;

        private sealed class CacheEntry
        {
            internal string Key;
            internal List<DefinitionEffectGroupDto> Groups;
            internal List<string> Warnings;
            internal string LocalizedName;
            internal int Characters;
            internal long LastAccessTicks;
            internal int? EffectiveDurationTurns;
            internal float? GameSpeedMultiplier;
            internal List<string> SourceWarnings;
        }

        private static readonly object Gate = new object();
        private static readonly Dictionary<string, CacheEntry> Entries = new Dictionary<string, CacheEntry>(StringComparer.Ordinal);

        private static bool _scopePrepared;
        private static string _scopeGameId = string.Empty;
        private static int _scopeRevision = -1;
        private static string _scopeLanguage = string.Empty;
        private static long _scopeToken;
        private static long _accessClock;
        private static int _totalCharacters;
        private static int _evictions;

        static DefinitionEffectCache()
        {
            SnapshotSyncHook.SessionCleared += Clear;
        }

        internal static int EntryCount { get { lock (Gate) { return Entries.Count; } } }

        internal static int TotalCharacters { get { lock (Gate) { return _totalCharacters; } } }

        internal static int EvictionCount { get { lock (Gate) { return _evictions; } } }

        internal static long ScopeToken { get { lock (Gate) { return _scopeToken; } } }

        /// <summary>Refreshes the cache scope (Unity main thread only). Any scope change clears the table.</summary>
        internal static void PrepareScope(string gameId, int revision, string language)
        {
            string normalizedGameId = gameId ?? string.Empty;
            string normalizedLanguage = language ?? string.Empty;
            lock (Gate)
            {
                if (_scopePrepared &&
                    string.Equals(normalizedGameId, _scopeGameId, StringComparison.Ordinal) &&
                    revision == _scopeRevision &&
                    string.Equals(normalizedLanguage, _scopeLanguage, StringComparison.OrdinalIgnoreCase))
                    return;

                bool gameChanged = _scopePrepared && !string.Equals(normalizedGameId, _scopeGameId, StringComparison.Ordinal);
                bool revisionChanged = _scopePrepared && revision != _scopeRevision;
                bool languageChanged = _scopePrepared && !string.Equals(normalizedLanguage, _scopeLanguage, StringComparison.OrdinalIgnoreCase);

                Entries.Clear();
                _totalCharacters = 0;
                _scopePrepared = true;
                _scopeGameId = normalizedGameId;
                _scopeRevision = revision;
                _scopeLanguage = normalizedLanguage;
                _scopeToken += 1;

                if (gameChanged)
                {
                    Plugin.Log?.LogInfo($"[DefinitionCache] Reset for new match GameId={normalizedGameId} revision={revision} language={normalizedLanguage}");
                }
                else if (revisionChanged || languageChanged)
                {
                    Plugin.Log?.LogInfo($"[DefinitionCache] Reset for revision/language change revision={revision} language={normalizedLanguage}");
                }
            }
        }

        /// <summary>Builds the cache key for the current scope; false when the scope is not prepared yet.</summary>
        internal static bool TryMakeKey(string definitionType, string definitionName, string variant, out string key)
        {
            key = string.Empty;
            if (string.IsNullOrEmpty(definitionType) || string.IsNullOrEmpty(definitionName))
                return false;

            lock (Gate)
            {
                if (!_scopePrepared)
                    return false;

                key = _scopeToken.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                      "|" + definitionType + "|" + definitionName + "|" + (variant ?? string.Empty);
                return true;
            }
        }

        /// <summary>Looks up a cached definition entry and returns a deep clone so callers can mutate freely.</summary>
        internal static bool TryGet(
            string key, out List<DefinitionEffectGroupDto> groups, out List<string> warnings, out string localizedName,
            out int? effectiveDurationTurns, out float? gameSpeedMultiplier, out List<string> sourceWarnings)
        {
            groups = null;
            warnings = null;
            localizedName = string.Empty;
            effectiveDurationTurns = null;
            gameSpeedMultiplier = null;
            sourceWarnings = null;
            if (string.IsNullOrEmpty(key))
                return false;

            lock (Gate)
            {
                if (!Entries.TryGetValue(key, out CacheEntry entry))
                    return false;

                entry.LastAccessTicks = Interlocked.Increment(ref _accessClock);
                groups = CloneGroups(entry.Groups);
                warnings = new List<string>(entry.Warnings);
                localizedName = entry.LocalizedName ?? string.Empty;
                effectiveDurationTurns = entry.EffectiveDurationTurns;
                gameSpeedMultiplier = entry.GameSpeedMultiplier;
                sourceWarnings = entry.SourceWarnings == null ? new List<string>() : new List<string>(entry.SourceWarnings);
                return true;
            }
        }

        /// <summary>Stores a successful viewer-independent static result; false when rejected by the size caps.</summary>
        internal static bool Put(
            string key, List<DefinitionEffectGroupDto> groups, List<string> warnings, string localizedName,
            int? effectiveDurationTurns = null, float? gameSpeedMultiplier = null, List<string> sourceWarnings = null)
        {
            if (string.IsNullOrEmpty(key) || groups == null)
                return false;

            List<DefinitionEffectGroupDto> clone = CloneGroups(groups);
            List<string> warningClone = warnings == null ? new List<string>() : new List<string>(warnings);
            List<string> sourceWarningClone = sourceWarnings == null ? new List<string>() : new List<string>(sourceWarnings);
            int characters = DefinitionResponse.CountPayloadCharacters(clone, warningClone) +
                             DefinitionResponse.CountLineCharacters(sourceWarningClone);
            if (characters <= 0)
                return false;

            lock (Gate)
            {
                if (!_scopePrepared)
                    return false;

                // Reject an entry produced under a stale scope (a match/revision/language change cleared the table
                // while the engine evaluation was still running): its key's scope token no longer matches.
                string expectedKeyPrefix = _scopeToken.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|";
                if (!key.StartsWith(expectedKeyPrefix, StringComparison.Ordinal))
                    return false;

                if (Entries.TryGetValue(key, out CacheEntry existing))
                {
                    _totalCharacters -= existing.Characters;
                    Entries.Remove(key);
                }

                // Reject an oversized single entry instead of evicting the whole table for it.
                if (characters > MaxTotalCharacters)
                    return false;

                if (Entries.Count >= MaxEntries || _totalCharacters + characters > MaxTotalCharacters)
                    EvictLocked(characters);

                var entry = new CacheEntry
                {
                    Key = key,
                    Groups = clone,
                    Warnings = warningClone,
                    LocalizedName = localizedName ?? string.Empty,
                    Characters = characters,
                    LastAccessTicks = Interlocked.Increment(ref _accessClock),
                    EffectiveDurationTurns = effectiveDurationTurns,
                    GameSpeedMultiplier = gameSpeedMultiplier,
                    SourceWarnings = sourceWarningClone
                };
                Entries[key] = entry;
                _totalCharacters += characters;
                return true;
            }
        }

        /// <summary>Drops all cached entries (kept for session/match resets and diagnostics).</summary>
        internal static void Clear()
        {
            lock (Gate)
            {
                Entries.Clear();
                _totalCharacters = 0;
                _scopePrepared = false;
                _scopeToken += 1;
            }
        }

        private static void EvictLocked(int incomingCharacters)
        {
            while (Entries.Count >= MaxEntries || _totalCharacters + incomingCharacters > MaxTotalCharacters)
            {
                if (Entries.Count == 0)
                    return;

                string oldestKey = null;
                long oldestTicks = long.MaxValue;
                foreach (KeyValuePair<string, CacheEntry> pair in Entries)
                {
                    if (pair.Value.LastAccessTicks < oldestTicks)
                    {
                        oldestTicks = pair.Value.LastAccessTicks;
                        oldestKey = pair.Key;
                    }
                }

                if (oldestKey == null)
                    return;

                _totalCharacters -= Entries[oldestKey].Characters;
                Entries.Remove(oldestKey);
                _evictions++;
            }
        }

        internal static List<DefinitionEffectGroupDto> CloneGroups(List<DefinitionEffectGroupDto> source)
        {
            var clone = new List<DefinitionEffectGroupDto>(source == null ? 0 : source.Count);
            if (source == null)
                return clone;

            for (int i = 0; i < source.Count; i++)
            {
                DefinitionEffectGroupDto group = source[i];
                if (group == null) continue;
                clone.Add(new DefinitionEffectGroupDto
                {
                    Context = group.Context ?? string.Empty,
                    Label = group.Label ?? string.Empty,
                    EngineSource = group.EngineSource ?? string.Empty,
                    SimpleEffectLines = group.SimpleEffectLines == null ? new List<string>() : new List<string>(group.SimpleEffectLines),
                    EffectLines = group.EffectLines == null ? new List<string>() : new List<string>(group.EffectLines),
                    CostModifierLines = group.CostModifierLines == null ? new List<string>() : new List<string>(group.CostModifierLines),
                    Requirements = group.Requirements == null ? new List<string>() : new List<string>(group.Requirements),
                    Notes = group.Notes == null ? new List<string>() : new List<string>(group.Notes),
                    NumericValues = new Dictionary<string, decimal?>(group.NumericValues),
                    BooleanValues = new Dictionary<string, bool>(group.BooleanValues),
                    CityGains = group.CityGains.ConvertAll(line => new PropertyBreakdownLineDto
                    {
                        Label = line.Label, Gain = line.Gain, BaseValue = line.BaseValue,
                        GainRaw = line.GainRaw, GainExact = line.GainExact, TerritoryIndex = line.TerritoryIndex,
                        BaseValueCode = line.BaseValueCode, Operation = line.Operation, DescriptorName = line.DescriptorName
                    }),
                    TotalLines = group.TotalLines,
                    ConditionHeader = group.ConditionHeader,
                    ConditionIndex = group.ConditionIndex
                });
            }
            return clone;
        }
    }

    /// <summary>Batch 3 (P1): viewer-independent engine definition database resolution (Unity main thread only).</summary>
    internal static class DefinitionDatabaseResolver
    {
        // EmpireScreen_LegacyTraits.FindValidLegacyTraits filters the loaded
        // definition before title lookup. Use the same boundary for direct
        // inspection, whole culture cards and both lists of player trait IDs.
        internal static bool VisibleFactionTrait(FactionTrait trait) =>
            trait!=null && !trait.Hidden && !StaticString.IsNullOrEmpty(trait.Name);

        internal sealed class ResolvedDefinition
        {
            internal object Definition;
            internal object Choice;
            internal string ResolvedName = string.Empty;
            internal string ChoiceName = string.Empty;
            internal int? DurationTurns;
            internal int? RequestedDurationTurns;
            internal int? BaseDurationTurns;
            internal int? EffectiveDurationTurns;
            internal float? GameSpeedMultiplier;
            internal bool ResolvedFromParticipation;
            internal readonly List<string> SourceWarnings = new List<string>();
            internal readonly List<string> Warnings = new List<string>();
        }

        /// <summary>Main-thread resolution. Only the caller may supply a forced duration.</summary>
        internal static bool TryResolve(
            string canonicalType, string definitionName, string choiceName, int? durationTurns,
            out ResolvedDefinition resolved, out string failureReason, out string failureMessage)
        {
            resolved = null;
            failureReason = string.Empty;
            failureMessage = string.Empty;

            switch (canonicalType)
            {
                case DefinitionInspectionCodes.DefinitionTypeConstructible:
                {
                    object raw = GetDatabaseElement(typeof(ConstructibleDefinition), definitionName);
                    if (raw is EmpireWideConstructionParticipationDefinition participation)
                    {
                        if (!TryResolveParticipationParent(participation, definitionName,
                                out object parent, out string parentName, out string participationWarning,
                                out failureReason, out failureMessage))
                            return false;
                        resolved = NewResolved(parent, parentName);
                        resolved.ResolvedFromParticipation = true;
                        resolved.Warnings.Add(participationWarning);
                        return true;
                    }
                    if (!(raw is ConstructibleDefinition definition))
                        return DefinitionNotFound("ConstructibleDefinition", definitionName, out failureReason, out failureMessage);
                    resolved = NewResolved(definition, definitionName);
                    if (definition is UnitDefinition)
                    {
                        resolved.Warnings.Add(
                            "UnitDefinitionHasNoConstructibleEffectPath: this definition is a unit; use definitionType=unit for its stats/abilities.");
                    }
                    return true;
                }

                case DefinitionInspectionCodes.DefinitionTypeTechnology:
                {
                    object raw = GetDatabaseElement(typeof(TechnologyDefinition), definitionName);
                    if (!(raw is TechnologyDefinition definition))
                        return DefinitionNotFound("TechnologyDefinition", definitionName, out failureReason, out failureMessage);
                    resolved = NewResolved(definition, definitionName);
                    return true;
                }

                case DefinitionInspectionCodes.DefinitionTypeCivic:
                    return TryResolveCivic(definitionName, choiceName, out resolved, out failureReason, out failureMessage);

                case DefinitionInspectionCodes.DefinitionTypeTenet:
                {
                    object raw = GetDatabaseElement(typeof(TenetDefinition), definitionName);
                    if (!(raw is TenetDefinition definition))
                        return DefinitionNotFound("TenetDefinition", definitionName, out failureReason, out failureMessage);
                    resolved = NewResolved(definition, definitionName);
                    return true;
                }

                case DefinitionInspectionCodes.DefinitionTypeUnit:
                {
                    object raw = GetDatabaseElement(typeof(UnitDefinition), definitionName);
                    if (!(raw is UnitDefinition definition))
                    {
                        raw = GetDatabaseElement(typeof(ConstructibleDefinition), definitionName);
                        if (raw is UnitDefinition constructibleUnit)
                        {
                            definition = constructibleUnit;
                        }
                        else if (raw is ConstructibleDefinition notAUnit)
                        {
                            failureReason = DefinitionInspectionCodes.FailureReasonDefinitionNotFound;
                            failureMessage = "'" + definitionName + "' is a " + notAUnit.GetType().Name +
                                             ", not a UnitDefinition. Use definitionType=constructible for it.";
                            return false;
                        }
                        else
                        {
                            return DefinitionNotFound("UnitDefinition", definitionName, out failureReason, out failureMessage);
                        }
                    }
                    resolved = NewResolved(definition, definitionName);
                    return true;
                }

                case DefinitionInspectionCodes.DefinitionTypeStatus:
                {
                    object raw = GetDatabaseElement(typeof(StatusDefinition), definitionName);
                    if (!(raw is StatusDefinition definition))
                        return DefinitionNotFound("StatusDefinition", definitionName, out failureReason, out failureMessage);
                    resolved = NewResolved(definition, definitionName);
                    ResolveStatusDuration(definition, durationTurns, resolved);
                    return true;
                }

                case DefinitionInspectionCodes.DefinitionTypeNaturalWonder:
                {
                    object raw = GetDatabaseElement(typeof(NaturalWonderDefinition), definitionName);
                    if (!(raw is NaturalWonderDefinition definition))
                        return DefinitionNotFound("NaturalWonderDefinition", definitionName, out failureReason, out failureMessage);
                    resolved = NewResolved(definition, definitionName);
                    return true;
                }

                case DefinitionInspectionCodes.DefinitionTypeResource:
                {
                    object raw = GetDatabaseElement(typeof(ResourceDefinition), definitionName);
                    if (!(raw is ResourceDefinition resourceDefinition))
                    {
                        raw = GetDatabaseElement(typeof(LuxuryResourceDefinition), definitionName);
                        if (!(raw is LuxuryResourceDefinition luxuryFallback))
                            return DefinitionNotFound("ResourceDefinition", definitionName, out failureReason, out failureMessage);
                        resolved = NewResolved(luxuryFallback, definitionName);
                        return true;
                    }
                    if (!(resourceDefinition is LuxuryResourceDefinition luxury))
                    {
                        failureReason = DefinitionInspectionCodes.FailureReasonUnsupportedDefinitionType;
                        failureMessage = "'" + definitionName + "' is a " + resourceDefinition.GetType().Name +
                                         "; v1 inspect_definition supports only luxury resources (descriptor-level effects).";
                        return false;
                    }
                    resolved = NewResolved(luxury, definitionName);
                    return true;
                }

                case DefinitionInspectionCodes.DefinitionTypeFaction:
                {
                    object raw = GetDatabaseElement(typeof(FactionDefinition), definitionName);
                    if (!(raw is FactionDefinition definition))
                        return DefinitionNotFound("FactionDefinition", definitionName, out failureReason, out failureMessage);
                    resolved = NewResolved(definition, definitionName);
                    return true;
                }

                case DefinitionInspectionCodes.DefinitionTypeFactionTrait:
                {
                    object raw = GetDatabaseElement(typeof(FactionTrait), definitionName);
                    if (raw is FactionTrait definition && VisibleFactionTrait(definition))
                    {
                        resolved = NewResolved(definition, definitionName);
                        return true;
                    }
                    if (GetDatabaseElement(typeof(FactionDefinition), definitionName) != null)
                    {
                        failureReason = DefinitionInspectionCodes.FailureReasonUnsupportedDefinitionType;
                        failureMessage = "'" + definitionName + "' is a whole FactionDefinition, not a single FactionTrait. " +
                                         "Use definitionType=faction to inspect its legacy traits / faction traits / emblematic quarter & unit.";
                        return false;
                    }
                    return DefinitionNotFound("FactionTrait", definitionName, out failureReason, out failureMessage);
                }

                default:
                    failureReason = DefinitionInspectionCodes.FailureReasonUnsupportedDefinitionType;
                    failureMessage = "definitionType '" + canonicalType + "' has no v1 evaluation path.";
                    return false;
            }
        }

        // v0.6.5 (EFF-002): status duration = engine game-speed-scaled duration (positive request = forced).
        private static readonly Type GameSpeedControllerType =
            AccessTools.TypeByName("Amplitude.Mercury.Simulation.GameSpeedController");
        private static readonly Type SandboxStaticsType =
            AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly FieldInfo GameSpeedControllerField = SandboxStaticsType == null
            ? null
            : SandboxStaticsType.GetField("GameSpeedController", BindingFlags.Public | BindingFlags.Static);
        private static readonly MethodInfo GetDurationMethod = GameSpeedControllerType == null
            ? null
            : AccessTools.Method(GameSpeedControllerType, "GetDurationWithGameSpeed",
                new[] { typeof(StatusDefinition), typeof(int) });
        private static readonly FieldInfo CurrentGameSpeedDefinitionField = GameSpeedControllerType == null
            ? null
            : GameSpeedControllerType.GetField("CurrentGameSpeedDefinition",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

        private static void ResolveStatusDuration(StatusDefinition definition, int? requestedDurationTurns, ResolvedDefinition resolved)
        {
            resolved.RequestedDurationTurns = requestedDurationTurns;
            resolved.BaseDurationTurns = definition.DefaultDuration;
            resolved.GameSpeedMultiplier = ReadGameSpeedMultiplier();
            // The native controller logs an error if neither source supplies a positive duration.
            if (!(requestedDurationTurns > 0) && definition.DefaultDuration <= 0)
            {
                resolved.SourceWarnings.Add("DurationUnavailable");
                return;
            }
            int? effective = null;
            bool engineReturned=false;
            try
            {
                object controller = GameSpeedControllerField?.GetValue(null);
                // The instance overload declares its forced duration optional. Obtain that
                // sentinel from THIS managed assembly. Do not inject a fixed request value.
                var durationParameter=GetDurationMethod?.GetParameters()[1];
                int? input=requestedDurationTurns;
                if (!input.HasValue && durationParameter?.IsOptional==true &&
                    durationParameter.HasDefaultValue && durationParameter.DefaultValue is int nativeDefault)
                    input=nativeDefault;
                if (controller != null && GetDurationMethod != null && input.HasValue)
                {
                    object raw = GetDurationMethod.Invoke(controller, new object[] { definition, input.Value });
                    if (raw is int scaled)
                    {
                        effective = scaled;
                        engineReturned=true;
                        resolved.SourceWarnings.Add(requestedDurationTurns.HasValue ? "DurationForcedByRequest" : "DurationFromGameSpeedController");
                    }
                }
                else
                {
                    resolved.SourceWarnings.Add("DurationGameSpeedUnavailable");
                }
            }
            catch (Exception)
            {
                resolved.SourceWarnings.Add("DurationGameSpeedUnavailable");
                CaptureDiagnostics.Unavailable();
            }

            // Scaling can truncate a positive duration to zero. Forever has a separate native sentinel.
            if (effective == StatusDefinition.Forever)
                resolved.SourceWarnings.Add("DurationForever");
            if (!engineReturned)
                resolved.SourceWarnings.Add("DurationUnavailable");
            resolved.EffectiveDurationTurns = effective;
            // Only positive durations are accepted by the effect evaluator.
            resolved.DurationTurns = effective;
        }

        private static float? ReadGameSpeedMultiplier()
        {
            try
            {
                object controller = GameSpeedControllerField?.GetValue(null);
                if (controller == null || CurrentGameSpeedDefinitionField == null)
                    return null;
                if (CurrentGameSpeedDefinitionField.GetValue(controller) is GameSpeedDefinition speedDefinition)
                    return NativeValue.Number(speedDefinition.StatusDurationMultiplier);
            }
            catch (Exception ex) { Plugin.Log?.LogWarning("[DefinitionCache] game-speed multiplier unavailable: " + Message(ex)); }
            return null;
        }

        /// <summary>v0.6.5 (EFF-009): participation cards normalize onto their parent wonder / holy site.</summary>
        private static bool TryResolveParticipationParent(
            EmpireWideConstructionParticipationDefinition participation, string requestedName,
            out object parent, out string parentName, out string warning,
            out string failureReason, out string failureMessage)
        {
            parent = null;
            parentName = string.Empty;
            warning = string.Empty;
            failureReason = string.Empty;
            failureMessage = string.Empty;
            try { parentName = SafeElementName(participation.EmpireWideConstructionReference); }
            catch { parentName = string.Empty; }

            if (parentName.Length > 0)
            {
                parent = GetDatabaseElement(typeof(ArtificialWonderDefinition), parentName) ??
                         GetDatabaseElement(typeof(HolySiteDefinition), parentName) ??
                         GetDatabaseElement(typeof(ConstructibleDefinition), parentName);
            }
            if (parent != null)
            {
                warning = "ResolvedParticipationParent:" + parentName +
                          ": the requested definition is an EmpireWideConstructionParticipation card; showing its parent wonder/holy-site effects instead.";
                return true;
            }
            failureReason = DefinitionInspectionCodes.FailureReasonUnsupportedDefinitionType;
            failureMessage = "'" + requestedName + "' is an EmpireWideConstructionParticipationDefinition" +
                             (parentName.Length > 0
                                 ? " whose parent '" + parentName + "' could not be resolved in the loaded databases"
                                 : " with no EmpireWideConstructionReference") +
                             "; the engine exposes no constructible effect path for participation cards.";
            return false;
        }

        private static string Message(Exception exception)
        {
            if (exception == null) return string.Empty;
            Exception inner = exception is TargetInvocationException && exception.InnerException != null
                ? exception.InnerException
                : exception;
            return string.IsNullOrEmpty(inner.Message) ? inner.GetType().Name : inner.Message;
        }

        private static bool TryResolveCivic(
            string definitionName, string choiceName,
            out ResolvedDefinition resolved, out string failureReason, out string failureMessage)
        {
            resolved = null;
            failureReason = string.Empty;
            failureMessage = string.Empty;

            object raw = GetDatabaseElement(typeof(CivicDefinition), definitionName);
            if (!(raw is CivicDefinition civic))
                return DefinitionNotFound("CivicDefinition", definitionName, out failureReason, out failureMessage);

            CivicChoice[] choices = civic.Choices;
            CivicChoice choice = null;
            string requestedChoice = (choiceName ?? string.Empty).Trim();

            if (requestedChoice.Length > 0)
            {
                int index = -1;
                try { index = civic.GetChoiceIndex(new StaticString(requestedChoice)); }
                catch { index = -1; }
                if (index < 0 || choices == null || index >= choices.Length)
                {
                    // v0.6.5 (EFF-011): accept the localized HUD title / localized choice name, not only the engine name.
                    for (int i = 0; choices != null && i < choices.Length; i++)
                    {
                        CivicChoice candidate = choices[i];
                        if (candidate == null) continue;
                        if (string.Equals(SafeStaticString(candidate.Name), requestedChoice, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(LocalizationResolver.Localize(candidate.Name), requestedChoice, StringComparison.OrdinalIgnoreCase))
                        { index = i; break; }
                    }
                }
                if (index < 0 || choices == null || index >= choices.Length)
                {
                    failureReason = DefinitionInspectionCodes.FailureReasonChoiceNotFound;
                    failureMessage = "Civic '" + definitionName + "' has no choice '" + requestedChoice +
                                     "'. Available: " + DescribeChoices(choices);
                    return false;
                }
                choice = choices[index];
            }
            else if (choices != null && choices.Length == 1)
            {
                choice = choices[0];
            }
            else if (choices != null && choices.Length > 1)
            {
                failureReason = DefinitionInspectionCodes.FailureReasonChoiceNotFound;
                failureMessage = "Civic '" + definitionName + "' has " + choices.Length +
                                 " choices; pass choiceName. Available: " + DescribeChoices(choices);
                return false;
            }
            else
            {
                failureReason = DefinitionInspectionCodes.FailureReasonChoiceNotFound;
                failureMessage = "Civic '" + definitionName + "' exposes no choices in the engine database.";
                return false;
            }

            resolved = NewResolved(civic, definitionName);
            resolved.Choice = choice;
            resolved.ChoiceName = SafeStaticString(choice.Name);
            return true;
        }

        internal static bool IsObsoleteDefinition(object definition)
        {
            switch (definition)
            {
                case ConstructibleDefinition constructible: return constructible.IsObsolete;
                case CivicDefinition civic: return civic.IsObsolete;
                case TenetDefinition tenet: return tenet.IsObsolete;
                case NaturalWonderDefinition naturalWonder: return naturalWonder.IsObsolete;
                case CostModifierDefinition costModifier: return costModifier.IsObsolete;
                case FactionDefinition faction: return faction.IsDeprecated;
                default: return false;
            }
        }

        internal static string LocalizeDefinitionName(string definitionName)
        {
            if (string.IsNullOrEmpty(definitionName)) return string.Empty;
            try
            {
                string localized = LocalizationResolver.LocalizeConstructible(new StaticString(definitionName));
                if (!string.IsNullOrEmpty(localized)) return localized;
            }
            catch { CaptureDiagnostics.Unavailable(); /* fall back to the engine name */ }
            return definitionName;
        }

        /// <summary>Resolves a definition from the engine database of <paramref name="elementType"/> (main thread).</summary>
        internal static object GetDatabaseElement(Type elementType, string elementName)
        {
            if (elementType == null || string.IsNullOrEmpty(elementName))
                return null;
            try
            {
                object database = Databases.GetDatabase(elementType);
                if (!(database is IDatabaseTypeless typeless))
                    return null;
                return typeless.GetTypelessValue(new StaticString(elementName));
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                return null;
            }
        }

        internal static string SafeElementName(DatatableElementReference reference)
        {
            try
            {
                return SafeStaticString(reference.ElementName);
            }
            catch
            {
                return string.Empty;
            }
        }

        internal static bool HasAnyReference(DatatableElementReference[] references)
        {
            if (references == null) return false;
            for (int i = 0; i < references.Length; i++)
                if (!string.IsNullOrEmpty(SafeElementName(references[i]))) return true;
            return false;
        }

        private static ResolvedDefinition NewResolved(object definition, string fallbackName)
        {
            return new ResolvedDefinition
            {
                Definition = definition,
                ResolvedName = GetElementName(definition, fallbackName)
            };
        }

        private static bool DefinitionNotFound(
            string expectedDatabase, string definitionName, out string failureReason, out string failureMessage)
        {
            failureReason = DefinitionInspectionCodes.FailureReasonDefinitionNotFound;
            failureMessage = "No " + expectedDatabase + " with DefinitionName '" + definitionName +
                             "' was found in the loaded game databases (check the HUD spelling).";
            return false;
        }

        internal static string GetElementName(object definition, string fallback)
        {
            try
            {
                if (definition is IDatatableElement element)
                {
                    string name = SafeStaticString(element.Name);
                    if (!string.IsNullOrEmpty(name))
                        return name;
                }
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                // Fall through to the requested spelling.
            }
            return fallback ?? string.Empty;
        }

        private static string DescribeChoices(CivicChoice[] choices)
        {
            if (choices == null || choices.Length == 0) return "(none)";
            var names = new List<string>();
            for (int i = 0; i < choices.Length; i++)
            {
                if (choices[i] == null) continue;
                string name = SafeStaticString(choices[i].Name);
                if (string.IsNullOrEmpty(name)) continue;
                string localized = LocalizationResolver.Localize(choices[i].Name);
                names.Add(string.Equals(name, localized, StringComparison.OrdinalIgnoreCase) ? name : name + " (" + localized + ")");
            }
            return string.Join(", ", names.ToArray());
        }

        private static string SafeStaticString(StaticString value)
        {
            try { return value.ToString() ?? string.Empty; }
            catch { return string.Empty; }
        }
    }

    // Cache sizing controls admission only. No presentation budget may mutate the wire result.
    internal static class DefinitionResponse
    {
        internal static void Populate(DefinitionInspectionDto dto, List<DefinitionEffectGroupDto> groups, List<string> warnings)
        {
            dto.Groups = groups ?? new List<DefinitionEffectGroupDto>();
            dto.Warnings = warnings ?? new List<string>();
            dto.TotalLineCount = CountTotalLines(dto.Groups);
            dto.Truncated = false;
        }

        internal static void AddWarning(List<string> warnings, string warning)
        {
            if (warnings == null || string.IsNullOrEmpty(warning))
                return;
            for (int i = 0; i < warnings.Count; i++)
            {
                if (string.Equals(warnings[i], warning, StringComparison.Ordinal))
                    return;
            }
            warnings.Add(warning);
        }

        internal static void AddUnique(List<string> lines, string line)
        {
            if (lines == null || string.IsNullOrEmpty(line))
                return;
            for (int i = 0; i < lines.Count; i++)
            {
                if (string.Equals(lines[i], line, StringComparison.Ordinal))
                    return;
            }
            lines.Add(line);
        }

        internal static void AppendWarnings(List<string> target, List<string> source)
        {
            if (target == null || source == null)
                return;
            for (int i = 0; i < source.Count; i++)
                AddWarning(target, source[i]);
        }

        internal static int CountTotalLines(List<DefinitionEffectGroupDto> groups)
        {
            int total = 0;
            if (groups == null)
                return total;
            for (int g = 0; g < groups.Count; g++)
            {
                DefinitionEffectGroupDto group = groups[g];
                if (group == null) continue;
                total += group.SimpleEffectLines.Count + group.EffectLines.Count + group.CostModifierLines.Count;
            }
            return total;
        }

        internal static int CountPayloadCharacters(List<DefinitionEffectGroupDto> groups, List<string> warnings)
        {
            int total = 0;
            if (groups != null)
            {
                for (int g = 0; g < groups.Count; g++)
                {
                    DefinitionEffectGroupDto group = groups[g];
                    if (group == null) continue;
                    total += SafeLength(group.Context) + SafeLength(group.Label) + SafeLength(group.EngineSource) +
                             SafeLength(group.ConditionHeader);
                    total += CountLineCharacters(group.SimpleEffectLines);
                    total += CountLineCharacters(group.EffectLines);
                    total += CountLineCharacters(group.CostModifierLines);
                    total += CountLineCharacters(group.Requirements);
                    total += CountLineCharacters(group.Notes);
                }
            }
            total += CountLineCharacters(warnings);
            return total;
        }

        internal static int CountLineCharacters(List<string> lines)
        {
            if (lines == null) return 0;
            int total = 0;
            for (int i = 0; i < lines.Count; i++)
                total += SafeLength(lines[i]);
            return total;
        }

        private static int SafeLength(string value)
        {
            return string.IsNullOrEmpty(value) ? 0 : value.Length;
        }
    }
}
