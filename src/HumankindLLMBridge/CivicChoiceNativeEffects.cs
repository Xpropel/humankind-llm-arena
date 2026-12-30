using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Data.Simulation.Prerequisites;
using Amplitude.Mercury.Interop;
using Amplitude.UI;
using HarmonyLib;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Thread-safe, database-revision-cached native civic choice effect reader.
    /// Reads live CivicDefinition, DescriptorEvaluation, CostModifierEvaluation, SynergyDefinition,
    /// StatusDefinition, and UIMapper tables directly without touching any unsynchronized static
    /// localization scratch buffers.
    /// </summary>
    internal static partial class CivicChoiceNativeEffects
    {
        private sealed class CachedChoiceEffects
        {
            internal readonly List<string> EffectLines;
            internal readonly List<string> CostModifierLines;

            internal CachedChoiceEffects(List<string> effectLines, List<string> costModifierLines)
            {
                EffectLines = effectLines;
                CostModifierLines = costModifierLines;
            }
        }

        private static readonly object CacheLock = new object();
        private static int _cachedDbRevision = int.MinValue;
        private static string _cachedLanguage = string.Empty;
        private static ulong _cachedDlcMask = ulong.MaxValue;
        private static readonly Dictionary<string, CachedChoiceEffects> Cache =
            new Dictionary<string, CachedChoiceEffects>(StringComparer.Ordinal);

        private static readonly MethodInfo MiDlcIsValid = ResolveDlcValidator();
        private static readonly MethodInfo MiDlcPackIsValid = ResolveDlcPackValidator();
        private static readonly DownloadableContentPrerequisite.DownloadableContents[] KnownDlcPacks = ResolveKnownDlcPacks();

        private static MethodInfo ResolveDlcValidator()
        {
            try
            {
                Type helperType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DownloadableContentHelper");
                return helperType != null
                    ? AccessTools.Method(helperType, "IsValid", new[] { typeof(DownloadableContentPrerequisite).MakeByRefType() })
                    : null;
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                return null;
            }
        }

        private static MethodInfo ResolveDlcPackValidator()
        {
            try
            {
                Type helperType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DownloadableContentHelper");
                return helperType != null
                    ? AccessTools.Method(helperType, "IsValid", new[] { typeof(DownloadableContentPrerequisite.DownloadableContents) })
                    : null;
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                return null;
            }
        }

        private static DownloadableContentPrerequisite.DownloadableContents[] ResolveKnownDlcPacks()
        {
            try
            {
                Array values = Enum.GetValues(typeof(DownloadableContentPrerequisite.DownloadableContents));
                var packs = new List<DownloadableContentPrerequisite.DownloadableContents>(values.Length);
                for (int i = 0; i < values.Length; i++)
                {
                    var pack = (DownloadableContentPrerequisite.DownloadableContents)values.GetValue(i);
                    if (pack == DownloadableContentPrerequisite.DownloadableContents.None ||
                        pack == DownloadableContentPrerequisite.DownloadableContents.Count)
                        continue;
                    packs.Add(pack);
                }
                return packs.ToArray();
            }
            catch
            {
                return new DownloadableContentPrerequisite.DownloadableContents[0];
            }
        }

        internal static ulong ComputeActiveDlcBitmask()
        {
            if (MiDlcPackIsValid == null || KnownDlcPacks == null || KnownDlcPacks.Length == 0)
                return ulong.MaxValue;
            ulong mask = 0UL;
            for (int i = 0; i < KnownDlcPacks.Length; i++)
            {
                var pack = KnownDlcPacks[i];
                int bit = (int)pack;
                if (bit < 0 || bit >= 64) continue;
                try
                {
                    object res = MiDlcPackIsValid.Invoke(null, new object[] { pack });
                    if (res is bool active && active)
                        mask |= (1UL << bit);
                }
                catch
                {
                    return ulong.MaxValue;
                }
            }
            return mask;
        }

        private static bool IsDlcActive(DownloadableContentPrerequisite prerequisite)
        {
            // A missing validator cannot prove that a gated effect is active. Keep
            // unknown content out of the player projection instead of treating it as
            // enabled. The native helper remains authoritative when available.
            if (MiDlcIsValid == null) return false;
            try
            {
                object res = MiDlcIsValid.Invoke(null, new object[] { prerequisite });
                return res is bool valid && valid;
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                return false;
            }
        }

        internal static void Reset()
        {
            lock (CacheLock)
            {
                Cache.Clear();
                _cachedDbRevision = int.MinValue;
                _cachedLanguage = string.Empty;
                _cachedDlcMask = ulong.MaxValue;
            }
        }

        internal static bool IsDatabaseReady()
        {
            try
            {
                return Databases.GetDatabase<CivicDefinition>(false) != null &&
                       Databases.GetDatabase<DescriptorEvaluation>(false) != null &&
                       Databases.GetDatabase<CostModifierEvaluation>(false) != null;
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                return false;
            }
        }

        internal static void Populate(CivicChoiceDto choiceDto, string civicDefName, int choiceIndex)
        {
            if (choiceDto == null || string.IsNullOrEmpty(civicDefName) || choiceIndex < 0)
                return;

            try
            {
                CachedChoiceEffects resolved = GetOrResolve(civicDefName, choiceIndex);
                if (resolved == null) return;

                if (choiceDto.EffectLines == null) choiceDto.EffectLines = new List<string>();
                if (choiceDto.CostModifierLines == null) choiceDto.CostModifierLines = new List<string>();

                for (int i = 0; i < resolved.EffectLines.Count; i++)
                    AddUnique(choiceDto.EffectLines, resolved.EffectLines[i]);
                for (int i = 0; i < resolved.CostModifierLines.Count; i++)
                    AddUnique(choiceDto.CostModifierLines, resolved.CostModifierLines[i]);
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Fail-closed: leave choice effect lists untouched on unexpected runtime database state.
            }
        }

        private static CachedChoiceEffects GetOrResolve(string civicDefName, int choiceIndex)
        {
            int dbRev = Databases.CurrentRevision;
            string language = LocalizationResolver.GetCurrentLanguage() ?? string.Empty;
            ulong dlcMask = ComputeActiveDlcBitmask();
            string cacheKey = civicDefName + "\x1F" + choiceIndex.ToString(CultureInfo.InvariantCulture) +
                "\x1F" + dlcMask.ToString("X16", CultureInfo.InvariantCulture);

            lock (CacheLock)
            {
                if (_cachedDbRevision != dbRev ||
                    _cachedDlcMask != dlcMask ||
                    !string.Equals(_cachedLanguage, language, StringComparison.OrdinalIgnoreCase))
                {
                    Cache.Clear();
                    _cachedDbRevision = dbRev;
                    _cachedLanguage = language;
                    _cachedDlcMask = dlcMask;
                }

                if (dlcMask != ulong.MaxValue && Cache.TryGetValue(cacheKey, out CachedChoiceEffects cached))
                    return cached;

                IDatabase<CivicDefinition> civicDb = Databases.GetDatabase<CivicDefinition>(false);
                if (civicDb == null) return null;

                if (!civicDb.TryGetValue(new StaticString(civicDefName), out CivicDefinition civicDef) ||
                    civicDef == null || civicDef.Choices == null || choiceIndex >= civicDef.Choices.Length)
                    return null;

                CivicChoice choice = civicDef.Choices[choiceIndex];
                if (choice == null) return null;

                IDatabase<DescriptorEvaluation> descEvalDb = Databases.GetDatabase<DescriptorEvaluation>(false);
                IDatabase<CostModifierEvaluation> costEvalDb = Databases.GetDatabase<CostModifierEvaluation>(false);
                IDatabase<UIMapper> uiMapperDb = Databases.GetDatabase<UIMapper>(false);

                var effectLines = new List<string>();
                var costModifierLines = new List<string>();
                CollectEffects(choice.SimulationEventEffects, descEvalDb, costEvalDb, uiMapperDb, effectLines, costModifierLines);

                var entry = new CachedChoiceEffects(effectLines, costModifierLines);
                if (descEvalDb != null && costEvalDb != null && dlcMask != ulong.MaxValue)
                    Cache[cacheKey] = entry;
                return entry;
            }
        }

        private static void CollectEffects(
            SimulationEventEffect[] effects,
            IDatabase<DescriptorEvaluation> descEvalDb,
            IDatabase<CostModifierEvaluation> costEvalDb,
            IDatabase<UIMapper> uiMapperDb,
            List<string> effectLines,
            List<string> costModifierLines)
        {
            if (effects == null || effects.Length == 0) return;

            for (int i = 0; i < effects.Length; i++)
            {
                SimulationEventEffect eff = effects[i];
                if (eff == null || eff.Hidden || !IsDlcActive(eff.DlcPrerequisite))
                    continue;

                if (eff is SimulationEventEffect_ModifyIdeologicalAxis ||
                    eff is SimulationEventEffect_AddNarratorSentence ||
                    eff is SimulationEventEffect_AddMeetFirstCultureNarratorSentence ||
                    eff is SimulationEventEffect_AddEmpireNaming ||
                    eff is SimulationEventEffect_Log)
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(eff.SimulationEffectDescriptionOverride))
                {
                    string overrideLine = ResolveDisplayLine(eff.SimulationEffectDescriptionOverride);
                    if (!string.IsNullOrEmpty(overrideLine) && overrideLine.IndexOf("{0}", StringComparison.Ordinal) < 0)
                    {
                        if (eff is SimulationEventEffect_ApplyCostModifier)
                            AddUnique(costModifierLines, overrideLine);
                        else
                            AddUnique(effectLines, overrideLine);
                        continue;
                    }
                }

                if (eff is SimulationEventEffect_ApplyDescriptor applyDesc)
                {
                    AppendDescriptorLines(applyDesc.Descriptor.ElementName, descEvalDb, effectLines);
                    continue;
                }

                if (eff is SimulationEventEffect_ApplyDiplomaticDescriptor applyDiploDesc)
                {
                    AppendDescriptorLines(applyDiploDesc.Descriptor.ElementName, descEvalDb, effectLines);
                    continue;
                }

                if (eff is SimulationEventEffect_ApplyCostModifier applyCost)
                {
                    AppendCostModifierLines(applyCost.CostModifierReference.ElementName, costEvalDb, costModifierLines);
                    continue;
                }

                if (eff is SimulationEventEffect_AddSynergyToAllSettlements synergy)
                {
                    AppendSynergyLines(synergy.SynergyReference.ElementName, descEvalDb, effectLines);
                    continue;
                }

                if (eff is SimulationEventEffect_UnlockAction unlockAction)
                {
                    string line = FormatActionEffect(false, unlockAction.ActionType, uiMapperDb);
                    if (!string.IsNullOrEmpty(line)) AddUnique(effectLines, line);
                    continue;
                }

                if (eff is SimulationEventEffect_ProhibitAction prohibitAction)
                {
                    string line = FormatActionEffect(true, prohibitAction.ActionType, uiMapperDb);
                    if (!string.IsNullOrEmpty(line)) AddUnique(effectLines, line);
                    continue;
                }

                if (eff is SimulationEventEffect_UnlockConstructible unlockCons)
                {
                    string line = FormatConstructibleListEffect(false, unlockCons.ConstructibleReferences);
                    if (!string.IsNullOrEmpty(line)) AddUnique(effectLines, line);
                    continue;
                }

                if (eff is SimulationEventEffect_ProhibitConstructibles prohibitCons)
                {
                    string line = FormatConstructibleListEffect(true, prohibitCons.ConstructibleReferences);
                    if (!string.IsNullOrEmpty(line)) AddUnique(effectLines, line);
                    continue;
                }

                if (eff is SimulationEventEffect_AddEmpireExoticDiplomaticAbility exoticDiplo)
                {
                    AppendExoticDiplomaticAbilityLines(exoticDiplo.DiplomaticAbilities, uiMapperDb, effectLines);
                    continue;
                }

                if (eff is SimulationEventEffect_UnlockEmpireExoticAbilityFlags exoticFlags)
                {
                    AppendExoticAbilityFlagLines(exoticFlags.AbilityType, effectLines);
                    continue;
                }

                if (eff is SimulationEventEffect_AddStatusOnSettlementCreation statusOnCreate)
                {
                    AppendStatusEffectLines(statusOnCreate.StatusDefinition.ElementName, "%SimulationEventEffect_AddStatusOnSettlementCreation", descEvalDb, costEvalDb, effectLines, costModifierLines);
                    continue;
                }

                if (eff is SimulationEventEffect_ApplyStatus applyStatus)
                {
                    AppendStatusEffectLines(applyStatus.StatusDefinition.ElementName, null, descEvalDb, costEvalDb, effectLines, costModifierLines);
                    continue;
                }

                if (eff is SimulationEventEffect_AddEmpirePermanentFactionTrait permTrait)
                {
                    AppendPermanentTraitLines(permTrait.FactionTrait.ElementName, descEvalDb, costEvalDb, uiMapperDb, effectLines, costModifierLines);
                    continue;
                }

                if (eff is SimulationEventEffect_SupressRevolutionGauge)
                {
                    string sup = ResolveDisplayLine("%SimulationEventEffect_SupressRevolutionGaugeFormat");
                    if (!string.IsNullOrEmpty(sup)) AddUnique(effectLines, sup);
                    continue;
                }

                if (TryCollectExtraEffect(eff, uiMapperDb, effectLines))
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(eff.UIMapperOverride) && uiMapperDb != null &&
                    uiMapperDb.TryGetValue(new StaticString(eff.UIMapperOverride), out UIMapper overrideMapper) &&
                    overrideMapper != null)
                {
                    string mapped = ResolveDisplayLine(overrideMapper.Description);
                    if (string.IsNullOrEmpty(mapped)) mapped = ResolveDisplayLine(overrideMapper.Title);
                    if (!string.IsNullOrEmpty(mapped) && mapped.IndexOf("{0}", StringComparison.Ordinal) < 0)
                        AddUnique(effectLines, mapped);
                }
            }
        }

        internal static void AppendDescriptorLines(
            StaticString descriptorKey,
            IDatabase<DescriptorEvaluation> descEvalDb,
            List<string> target)
        {
            if (StaticString.IsNullOrEmpty(descriptorKey)) return;

            int before = target.Count;
            if (descEvalDb != null && descEvalDb.TryGetValue(descriptorKey, out DescriptorEvaluation eval) &&
                eval != null && eval.PropertyEffectEvaluations != null)
            {
                for (int i = 0; i < eval.PropertyEffectEvaluations.Length; i++)
                {
                    PropertyEffectEvaluation pe = eval.PropertyEffectEvaluations[i];
                    string line = MatchRulesExtractor.CleanRichText(pe.TranslationCache);
                    if (string.IsNullOrEmpty(line))
                        line = MatchRulesExtractor.FormatPropertyEffectEvaluationFallbackClean(pe);
                    if (!string.IsNullOrEmpty(line))
                        AddUnique(target, line);
                }
            }

            if (target.Count == before)
            {
                List<string> fallbackLines = MatchRulesExtractor.DecompileDescriptorFallbackLines(descriptorKey.ToString());
                for (int i = 0; i < fallbackLines.Count; i++)
                    AddUnique(target, fallbackLines[i]);
            }
        }

        internal static void AppendCostModifierLines(
            StaticString costModifierKey,
            IDatabase<CostModifierEvaluation> costEvalDb,
            List<string> target)
        {
            if (StaticString.IsNullOrEmpty(costModifierKey)) return;

            int before = target.Count;
            if (costEvalDb != null && costEvalDb.TryGetValue(costModifierKey, out CostModifierEvaluation eval) && eval != null)
            {
                if (eval.TranslationCache != null)
                {
                    for (int i = 0; i < eval.TranslationCache.Length; i++)
                    {
                        string cleaned = MatchRulesExtractor.CleanRichText(eval.TranslationCache[i]);
                        if (!string.IsNullOrEmpty(cleaned))
                            AddUnique(target, cleaned);
                    }
                }

                if (target.Count == before && !string.IsNullOrEmpty(eval.LocalizationKey))
                {
                    string loc = ResolveDisplayLine(eval.LocalizationKey);
                    if (!string.IsNullOrEmpty(loc) && loc.IndexOf('{') < 0)
                        AddUnique(target, loc);
                }

                if (target.Count == before)
                {
                    string formatted = FormatCostModifierFallback(eval.Value, eval.OperationType, eval.CostType, eval.Targets);
                    if (!string.IsNullOrEmpty(formatted))
                        AddUnique(target, formatted);
                }
            }

            if (target.Count == before)
            {
                IDatabase<CostModifierDefinition> defDb = Databases.GetDatabase<CostModifierDefinition>(false);
                if (defDb != null && defDb.TryGetValue(costModifierKey, out CostModifierDefinition def) && def != null)
                {
                    string loc = !string.IsNullOrEmpty(def.SpecificLocalization)
                        ? ResolveDisplayLine(def.SpecificLocalization)
                        : null;
                    if (!string.IsNullOrEmpty(loc) && loc.IndexOf('{') < 0)
                        AddUnique(target, loc);
                    else
                    {
                        string formatted = FormatCostModifierFallback(def.CostModifierValue, def.OperationType, def.CostType, null);
                        if (!string.IsNullOrEmpty(formatted))
                            AddUnique(target, formatted);
                    }
                }
            }
        }

        private static string FormatCostModifierFallback(
            FixedPoint rawValue,
            CostModifierDefinition.OperationTypes opType,
            CostModifierDefinition.CostTypes costType,
            StaticString[] targets)
        {
            decimal? exact = NativeValue.Exact(rawValue);
            if (!exact.HasValue) return null;

            string amount;
            if (opType == CostModifierDefinition.OperationTypes.Mult)
            {
                decimal pct = (exact.Value - 1m) * 100m;
                amount = pct.ToString("+0.##;-0.##;0", CultureInfo.InvariantCulture) + "%";
            }
            else
            {
                amount = exact.Value.ToString("+0.##;-0.##;0", CultureInfo.InvariantCulture);
            }

            string targetPart = string.Empty;
            if (targets != null && targets.Length > 0)
            {
                var names = new List<string>(targets.Length);
                for (int i = 0; i < targets.Length; i++)
                {
                    if (StaticString.IsNullOrEmpty(targets[i])) continue;
                    string loc = MatchRulesExtractor.CleanRichText(LocalizationResolver.Localize(targets[i]));
                    names.Add(!string.IsNullOrEmpty(loc) ? loc : targets[i].ToString());
                }
                if (names.Count > 0) targetPart = " on " + string.Join(", ", names.ToArray());
            }

            return amount + " " + costType.ToString() + " Cost" + targetPart;
        }

        internal static void AppendSynergyLines(
            DatatableElementReference[] synergyRefs,
            List<string> target)
        {
            if (synergyRefs == null || synergyRefs.Length == 0 || target == null) return;
            IDatabase<DescriptorEvaluation> descEvalDb = Databases.GetDatabase<DescriptorEvaluation>(false);
            for (int i = 0; i < synergyRefs.Length; i++)
                AppendSynergyLines(synergyRefs[i].ElementName, descEvalDb, target);
        }

        internal static void AppendSynergyLines(
            StaticString synergyKey,
            IDatabase<DescriptorEvaluation> descEvalDb,
            List<string> target)
        {
            if (StaticString.IsNullOrEmpty(synergyKey)) return;
            IDatabase<SynergyDefinition> synDb = Databases.GetDatabase<SynergyDefinition>(false);
            if (synDb == null || !synDb.TryGetValue(synergyKey, out SynergyDefinition synDef) || synDef == null)
                return;

            if (synDef.DescriptorReferences != null)
            {
                for (int i = 0; i < synDef.DescriptorReferences.Length; i++)
                    AppendDescriptorLines(synDef.DescriptorReferences[i].ElementName, descEvalDb, target);
            }
        }

        private static string FormatActionEffect(
            bool isProhibit,
            Amplitude.Mercury.Data.Simulation.ActionType actionType,
            IDatabase<UIMapper> uiMapperDb)
        {
            if (actionType == Amplitude.Mercury.Data.Simulation.ActionType.Count) return null;

            string actionName = actionType.ToString();
            string title = ResolveEnumTitle("ActionType", actionName, uiMapperDb);
            if (string.IsNullOrEmpty(title))
                title = MatchRulesExtractor.HumanizeUnresolvedLocKey(actionName);

            string formatKey = isProhibit
                ? "%SimulationEventEffect_ProhibitActionFormat"
                : "%SimulationEventEffect_UnlockActionFormatNoTarget";
            string fallbackFmt = isProhibit ? "Prohibits action {0}" : "Unlocks action {0}";
            return FormatSinglePlaceholder(formatKey, fallbackFmt, title);
        }

        private static string FormatConstructibleListEffect(
            bool isProhibit,
            DatatableElementReference[] refs,
            string targetLabel = null)
        {
            if (refs == null || refs.Length == 0) return null;
            var names = new List<string>(refs.Length);
            for (int i = 0; i < refs.Length; i++)
            {
                StaticString el = refs[i].ElementName;
                if (StaticString.IsNullOrEmpty(el)) continue;
                string title = MatchRulesExtractor.CleanRichText(LocalizationResolver.LocalizeConstructible(el));
                if (string.IsNullOrEmpty(title)) title = el.ToString();
                if (!names.Contains(title)) names.Add(title);
            }
            if (names.Count == 0) return null;

            string formatKey = isProhibit
                ? "%SimulationEventEffect_ProhibitConstructiblesFormat"
                : "%SimulationEventEffect_UnlockConstructibleFormat";
            string fallbackFmt = isProhibit ? "Prohibits constructible {0}" : "Unlocks constructible {0}";
            string template = CompleteHumanStateExtractor.ResolveLocalizationDisplayText(formatKey);
            return FormatConstructibleTemplate(template, fallbackFmt, string.Join(", ", names.ToArray()), targetLabel);
        }

        internal static string FormatConstructibleTemplate(
            string template,
            string fallbackFormat,
            string constructibleNames,
            string targetLabel)
        {
            if (string.IsNullOrEmpty(constructibleNames)) return null;
            string raw = !string.IsNullOrEmpty(template) ? template : fallbackFormat;
            if (string.IsNullOrEmpty(raw)) return null;

            string cleanNames = constructibleNames.Trim();
            string cleanTarget = string.IsNullOrWhiteSpace(targetLabel) ? null : targetLabel.Trim();
            bool omitTarget = string.IsNullOrEmpty(cleanTarget) ||
                              string.Equals(cleanTarget, cleanNames, StringComparison.OrdinalIgnoreCase);

            string result = raw;
            int firstZero = result.IndexOf("{0}", StringComparison.Ordinal);
            if (firstZero >= 0)
            {
                int secondPlaceholder = result.IndexOf("{1}", firstZero + 3, StringComparison.Ordinal);
                if (secondPlaceholder < 0)
                    secondPlaceholder = result.IndexOf("{0}", firstZero + 3, StringComparison.Ordinal);

                if (secondPlaceholder >= 0)
                {
                    if (omitTarget)
                    {
                        result = result.Substring(0, firstZero) + cleanNames + result.Substring(secondPlaceholder + 3);
                    }
                    else
                    {
                        result = result.Substring(0, firstZero) + cleanNames +
                                 result.Substring(firstZero + 3, secondPlaceholder - (firstZero + 3)) + cleanTarget +
                                 result.Substring(secondPlaceholder + 3);
                    }
                }
                else
                {
                    result = result.Substring(0, firstZero) + cleanNames + result.Substring(firstZero + 3);
                    if (!omitTarget)
                        result = result.TrimEnd() + " on " + cleanTarget;
                }
            }
            else
            {
                result = result.Trim() + " " + cleanNames;
                if (!omitTarget)
                    result = result + " on " + cleanTarget;
            }

            string redundantTail = " on " + cleanNames;
            if (result.EndsWith(redundantTail, StringComparison.OrdinalIgnoreCase))
            {
                string trimmed = result.Substring(0, result.Length - redundantTail.Length).TrimEnd();
                if (trimmed.IndexOf(cleanNames, StringComparison.OrdinalIgnoreCase) >= 0)
                    result = trimmed;
            }

            return MatchRulesExtractor.CleanRichText(result);
        }

        private static void AppendExoticDiplomaticAbilityLines(
            ExoticDiplomaticAbility mask,
            IDatabase<UIMapper> uiMapperDb,
            List<string> target)
        {
            if (mask == ExoticDiplomaticAbility.None) return;
            Array values = Enum.GetValues(typeof(ExoticDiplomaticAbility));
            for (int i = 0; i < values.Length; i++)
            {
                ExoticDiplomaticAbility flag = (ExoticDiplomaticAbility)values.GetValue(i);
                if (flag == ExoticDiplomaticAbility.None || (mask & flag) != flag) continue;
                string title = ResolveEnumTitle("ExoticDiplomaticAbility", flag.ToString(), uiMapperDb);
                if (string.IsNullOrEmpty(title)) title = MatchRulesExtractor.HumanizeUnresolvedLocKey(flag.ToString());
                string line = FormatSinglePlaceholder(
                    "%SimulationEventEffect_AddEmpireExoticDiplomaticAbilityFormat",
                    "{0}",
                    title);
                if (!string.IsNullOrEmpty(line)) AddUnique(target, line);
            }
        }

        private static void AppendExoticAbilityFlagLines(EmpireExoticAbilityFlags mask, List<string> target)
        {
            if (mask == EmpireExoticAbilityFlags.None) return;
            Array values = Enum.GetValues(typeof(EmpireExoticAbilityFlags));
            for (int i = 0; i < values.Length; i++)
            {
                EmpireExoticAbilityFlags flag = (EmpireExoticAbilityFlags)values.GetValue(i);
                if (flag == EmpireExoticAbilityFlags.None || (mask & flag) != flag) continue;
                string key = ResolveExoticAbilityFlagLocKey(flag);
                string line = !string.IsNullOrEmpty(key) ? ResolveDisplayLine(key) : null;
                if (string.IsNullOrEmpty(line))
                    line = "Unlocks " + MatchRulesExtractor.HumanizeUnresolvedLocKey(flag.ToString());
                if (!string.IsNullOrEmpty(line)) AddUnique(target, line);
            }
        }

        private static string ResolveExoticAbilityFlagLocKey(EmpireExoticAbilityFlags flag)
        {
            switch (flag)
            {
                case EmpireExoticAbilityFlags.PopulationGainStabilityBonus:
                    return "%SimulationEventEffect_UnlockPopulationGainStabilityBonus";
                case EmpireExoticAbilityFlags.ConstructionStabilityBonus:
                    return "%SimulationEventEffect_UnlockConstructionStabilityBonus";
                case EmpireExoticAbilityFlags.AlwaysHasMaxCulturalProximity:
                    return "%SimulationEventEffect_AlwaysHasMaxCulturalProximity";
                case EmpireExoticAbilityFlags.CanTrespass:
                    return "%SimulationEventEffect_CanTrespass";
                case EmpireExoticAbilityFlags.ResourceDepositInvestment:
                    return "%SimulationEventEffect_UnlockResourceDepositInvestment";
                case EmpireExoticAbilityFlags.CanCollectIntel:
                    return "%SimulationEventEffect_UnlockCanCollectIntel";
                case EmpireExoticAbilityFlags.DisbandUnitOutsideGivesPopulationToCapital:
                    return "%SimulationEventEffect_UnlockDisbandUnitOutsideGivesPopulationToCapital";
                case EmpireExoticAbilityFlags.HuntRevealedSpyOnSelfTerritory:
                    return "%SimulationEventEffect_HuntRevealedSpyOnSelfTerritory";
                default:
                    return "%SimulationEventEffect_Unlock" + flag.ToString();
            }
        }

        private static void AppendStatusEffectLines(
            StaticString statusKey,
            string formatKey,
            IDatabase<DescriptorEvaluation> descEvalDb,
            IDatabase<CostModifierEvaluation> costEvalDb,
            List<string> effectLines,
            List<string> costModifierLines)
        {
            if (StaticString.IsNullOrEmpty(statusKey)) return;

            if (!string.IsNullOrEmpty(formatKey))
            {
                string title = MatchRulesExtractor.CleanRichText(LocalizationResolver.Localize(statusKey));
                if (string.IsNullOrEmpty(title)) title = statusKey.ToString();
                string formatted = FormatSinglePlaceholder(formatKey, "Applies status {0}", title);
                if (!string.IsNullOrEmpty(formatted)) AddUnique(effectLines, formatted);
            }

            IDatabase<StatusDefinition> statusDb = Databases.GetDatabase<StatusDefinition>(false);
            if (statusDb != null && statusDb.TryGetValue(statusKey, out StatusDefinition statusDef) && statusDef != null)
            {
                AppendDescriptorLines(statusDef.Descriptor.ElementName, descEvalDb, effectLines);
                AppendCostModifierLines(statusDef.CostModifier.ElementName, costEvalDb, costModifierLines);
            }
        }

        private static void AppendPermanentTraitLines(
            StaticString traitKey,
            IDatabase<DescriptorEvaluation> descEvalDb,
            IDatabase<CostModifierEvaluation> costEvalDb,
            IDatabase<UIMapper> uiMapperDb,
            List<string> effectLines,
            List<string> costModifierLines)
        {
            if (StaticString.IsNullOrEmpty(traitKey)) return;
            string title = MatchRulesExtractor.CleanRichText(LocalizationResolver.Localize(traitKey));
            if (!string.IsNullOrEmpty(title))
            {
                string formatted = FormatSinglePlaceholder(
                    "%SimulationEventEffect_AddEmpirePermanentFactionTraitNoTarget",
                    "Add {0} Legacy Trait",
                    title);
                if (!string.IsNullOrEmpty(formatted)) AddUnique(effectLines, formatted);
            }

            IDatabase<FactionTrait> traitDb = Databases.GetDatabase<FactionTrait>(false);
            if (traitDb != null && traitDb.TryGetValue(traitKey, out FactionTrait trait) &&
                trait != null && trait.SimulationEventEffects != null)
            {
                CollectEffects(trait.SimulationEventEffects, descEvalDb, costEvalDb, uiMapperDb, effectLines, costModifierLines);
            }
        }

        internal static string ResolveEnumTitle(string enumTypeName, string valueName, IDatabase<UIMapper> uiMapperDb)
        {
            if (string.IsNullOrEmpty(enumTypeName) || string.IsNullOrEmpty(valueName)) return null;
            string combined = enumTypeName + valueName;

            if (uiMapperDb != null && uiMapperDb.TryGetValue(new StaticString(combined), out UIMapper mapper) &&
                mapper != null && !string.IsNullOrEmpty(mapper.Title))
            {
                string title = ResolveDisplayLine(mapper.Title);
                if (!string.IsNullOrEmpty(title)) return title;
            }

            return ResolveDisplayLine("%" + combined + "Title");
        }

        private static string FormatSinglePlaceholder(string formatKey, string fallbackFormat, string arg0)
        {
            if (string.IsNullOrEmpty(arg0)) return null;
            string template = CompleteHumanStateExtractor.ResolveLocalizationDisplayText(formatKey);
            if (string.IsNullOrEmpty(template)) template = fallbackFormat;
            string formatted = template.IndexOf("{0}", StringComparison.Ordinal) >= 0
                ? template.Replace("{0}", arg0)
                : template.Trim() + " " + arg0;
            return MatchRulesExtractor.CleanRichText(formatted);
        }

        internal static string ResolveDisplayLine(string rawKeyOrText)
        {
            if (string.IsNullOrEmpty(rawKeyOrText)) return null;
            string resolved = CompleteHumanStateExtractor.ResolveLocalizationDisplayText(rawKeyOrText);
            if (string.IsNullOrEmpty(resolved) && rawKeyOrText[0] != '%')
                resolved = rawKeyOrText;
            return MatchRulesExtractor.CleanRichText(resolved);
        }

        internal static void AddUnique(List<string> list, string line)
        {
            if (list == null || string.IsNullOrWhiteSpace(line)) return;
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], line, StringComparison.OrdinalIgnoreCase))
                    return;
            }
            list.Add(line);
        }
    }
}
