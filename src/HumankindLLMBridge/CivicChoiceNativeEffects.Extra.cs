using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Data.World;
using Amplitude.Mercury.Interop;
using Amplitude.UI;
using HarmonyLib;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Typed native handlers for additional vanilla <see cref="SimulationEventEffect"/> subtypes
    /// mirroring <c>SimulationEventEffectHelper.Translate</c> and simulation <c>Localize</c> methods
    /// so civic choices, ideology sections, and wonders never silently drop native mechanical effects.
    /// </summary>
    internal static partial class CivicChoiceNativeEffects
    {
        private static readonly Type TSimEventEffectRuntime =
            AccessTools.TypeByName("Amplitude.Mercury.Simulation.SimulationEventEffect");
        private static readonly MethodInfo MiNativeSimEventEffectLocalize =
            TSimEventEffectRuntime != null
                ? AccessTools.Method(TSimEventEffectRuntime, "Localize", new[] { typeof(SimulationEventEffect) })
                : null;

        internal static void CollectEffectLines(
            SimulationEventEffect[] effects,
            List<string> effectLines,
            List<string> costModifierLines,
            bool skipFame)
        {
            if (effects == null || effects.Length == 0) return;

            IDatabase<DescriptorEvaluation> descEvalDb = Databases.GetDatabase<DescriptorEvaluation>(false);
            IDatabase<CostModifierEvaluation> costEvalDb = Databases.GetDatabase<CostModifierEvaluation>(false);
            IDatabase<UIMapper> uiMapperDb = Databases.GetDatabase<UIMapper>(false);

            if (!skipFame)
            {
                CollectEffects(effects, descEvalDb, costEvalDb, uiMapperDb, effectLines, costModifierLines);
                return;
            }

            var filtered = new List<SimulationEventEffect>(effects.Length);
            for (int i = 0; i < effects.Length; i++)
            {
                SimulationEventEffect eff = effects[i];
                if (eff == null || eff is SimulationEventEffect_AddFame) continue;
                filtered.Add(eff);
            }
            if (filtered.Count > 0)
                CollectEffects(filtered.ToArray(), descEvalDb, costEvalDb, uiMapperDb, effectLines, costModifierLines);
        }

        private static bool TryCollectExtraEffect(
            SimulationEventEffect eff,
            IDatabase<UIMapper> uiMapperDb,
            List<string> effectLines)
        {
            if (eff == null || effectLines == null) return false;

            if (eff is SimulationEventEffect_ForceAntiImperialism)
            {
                AddExtraLine(eff, uiMapperDb, effectLines,
                    "Forces Anti-Imperialism",
                    "%ForceAntiImperialism",
                    "%Effect_ForceAntiImperialism",
                    "%SimulationEventEffect_ForceAntiImperialism");
                return true;
            }

            if (eff is SimulationEventEffect_ForceImperialism)
            {
                AddExtraLine(eff, uiMapperDb, effectLines,
                    "Forces Imperialism",
                    "%ForceImperialism",
                    "%Effect_ForceImperialism",
                    "%SimulationEventEffect_ForceImperialism");
                return true;
            }

            if (eff is SimulationEventEffect_RaiseOveruseFlag)
            {
                AddExtraLine(eff, uiMapperDb, effectLines,
                    "Enables Overuse",
                    "%SimulationEventEffect_RaiseOveruseFlag",
                    "%Effect_RaiseOveruseFlag",
                    "%RaiseOveruseFlag");
                return true;
            }

            if (eff is SimulationEventEffect_ForceAtheism)
            {
                AddExtraLine(eff, uiMapperDb, effectLines,
                    "Forces State Atheism",
                    "%ForceAtheism",
                    "%Effect_ForceAtheism",
                    "%SimulationEventEffect_ForceAtheism");
                return true;
            }

            if (eff is SimulationEventEffect_ForceSecular)
            {
                AddExtraLine(eff, uiMapperDb, effectLines,
                    "Forces Secularism",
                    "%ForceSecular",
                    "%Effect_ForceSecular",
                    "%SimulationEventEffect_ForceSecular");
                return true;
            }

            if (eff is SimulationEventEffect_ForceBuyOutpostWithMoney)
            {
                AddExtraLine(eff, uiMapperDb, effectLines,
                    "Money must be used to claim, attach, and merge Territories",
                    "%SimulationEventEffect_ForceBuyOutpostWithMoneyEffect",
                    "%ForceBuyOutpostWithMoney",
                    "%Effect_ForceBuyOutpostWithMoney");
                return true;
            }

            if (eff is SimulationEventEffect_AddBuyoutWithInfluence)
            {
                AddExtraLine(eff, uiMapperDb, effectLines,
                    "Enables Buyout with Influence",
                    "%SimulationEventEffect_AddBuyoutWithInfluence",
                    "%Effect_AddBuyoutWithInfluence",
                    "%AddBuyoutWithInfluence");
                return true;
            }

            if (eff is SimulationEventEffect_UpgradeAllRoads)
            {
                AddExtraLine(eff, uiMapperDb, effectLines,
                    "Upgrades all roads",
                    "%SimulationEventEffect_UpgradeAllRoadsDescription",
                    "%SimulationEventEffect_UpgradeAllRoadsTitle",
                    "%Effect_UpgradeRoads");
                return true;
            }

            if (eff is SimulationEventEffect_ApplyExperienceModifier expMod)
            {
                string line = TryResolveOverrideMapper(eff.UIMapperOverride, uiMapperDb);
                if (string.IsNullOrEmpty(line))
                    line = FormatExperienceModifierEffect(expMod.ExperienceModifierReference.ElementName, uiMapperDb);
                if (!string.IsNullOrEmpty(line)) AddUnique(effectLines, line);
                return true;
            }

            if (eff is SimulationEventEffect_AddEmpireWidePathfindingFlags pathFlags)
            {
                string line = TryResolveOverrideMapper(eff.UIMapperOverride, uiMapperDb);
                if (!string.IsNullOrEmpty(line))
                {
                    AddUnique(effectLines, line);
                }
                else
                {
                    AppendPathfindingFlagLines(pathFlags.PathfindingFlags, uiMapperDb, effectLines);
                }
                return true;
            }

            if (eff is SimulationEventEffect_UnlockSettlementStartingPackage startPkg)
            {
                string line = TryResolveOverrideMapper(eff.UIMapperOverride, uiMapperDb);
                if (string.IsNullOrEmpty(line))
                    line = FormatStartingPackageEffect(startPkg.StartingPackageReference.ElementName, uiMapperDb);
                if (!string.IsNullOrEmpty(line)) AddUnique(effectLines, line);
                return true;
            }

            if (eff is SimulationEventEffect_AddEmpireBattleAbility battleAbility)
            {
                string line = TryResolveOverrideMapper(eff.UIMapperOverride, uiMapperDb);
                if (string.IsNullOrEmpty(line))
                    line = FormatBattleAbilityEffect(battleAbility, uiMapperDb);
                if (!string.IsNullOrEmpty(line)) AddUnique(effectLines, line);
                return true;
            }

            if (eff is SimulationEventEffect_UnlockResource unlockRes)
            {
                string line = TryResolveOverrideMapper(eff.UIMapperOverride, uiMapperDb);
                if (string.IsNullOrEmpty(line))
                    line = FormatResourceListEffect(false, unlockRes.ResourceReferences);
                if (!string.IsNullOrEmpty(line)) AddUnique(effectLines, line);
                return true;
            }

            if (eff is SimulationEventEffect_ProhibitResource prohibitRes)
            {
                string line = TryResolveOverrideMapper(eff.UIMapperOverride, uiMapperDb);
                if (string.IsNullOrEmpty(line))
                    line = FormatSingleResourceEffect(true, prohibitRes.ResourceReference.ElementName);
                if (!string.IsNullOrEmpty(line)) AddUnique(effectLines, line);
                return true;
            }

            return false;
        }

        private static string TryNativeLocalizeSimulationEventEffect(SimulationEventEffect eff)
        {
            // Skip UpgradeAllRoads whose native Localize logs a warning and returns empty string.
            // SimulationEventEffect.Localize mutates static LocalizedStringParametersPerLength; invoke on-sync only.
            if (eff == null || MiNativeSimEventEffectLocalize == null || eff is SimulationEventEffect_UpgradeAllRoads ||
                !SnapshotSyncHook.IsOnSandboxSyncThread)
                return null;
            try
            {
                if (!(MiNativeSimEventEffectLocalize.Invoke(null, new object[] { eff }) is string raw) ||
                    string.IsNullOrWhiteSpace(raw))
                    return null;
                string cleaned = MatchRulesExtractor.CleanRichText(raw);
                if (string.IsNullOrWhiteSpace(cleaned))
                    return null;
                cleaned = cleaned.Trim();
                if (cleaned.StartsWith("%", StringComparison.Ordinal) ||
                    cleaned.IndexOf("{0}", StringComparison.Ordinal) >= 0 ||
                    cleaned.IndexOf("LocalizationEffectNotLocalized", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cleaned.IndexOf("SimulationEventEffect_", StringComparison.Ordinal) >= 0)
                    return null;
                return cleaned;
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                return null;
            }
        }

        private static void AddExtraLine(
            SimulationEventEffect eff,
            IDatabase<UIMapper> uiMapperDb,
            List<string> effectLines,
            string fallbackText,
            params string[] locKeys)
        {
            string line = TryResolveOverrideMapper(eff.UIMapperOverride, uiMapperDb);
            if (string.IsNullOrEmpty(line))
                line = TryNativeLocalizeSimulationEventEffect(eff);
            if (string.IsNullOrEmpty(line) && locKeys != null)
            {
                for (int i = 0; i < locKeys.Length; i++)
                {
                    string resolved = ResolveDisplayLine(locKeys[i]);
                    if (!string.IsNullOrEmpty(resolved) && resolved.IndexOf("{0}", StringComparison.Ordinal) < 0)
                    {
                        line = resolved;
                        break;
                    }
                }
            }
            if (string.IsNullOrEmpty(line))
                line = fallbackText;
            if (!string.IsNullOrEmpty(line))
                AddUnique(effectLines, line);
        }

        private static string TryResolveOverrideMapper(string mapperKey, IDatabase<UIMapper> uiMapperDb)
        {
            if (string.IsNullOrEmpty(mapperKey) || uiMapperDb == null) return null;
            if (!uiMapperDb.TryGetValue(new StaticString(mapperKey), out UIMapper mapper) || mapper == null)
                return null;
            string desc = ResolveDisplayLine(mapper.Description);
            if (!string.IsNullOrEmpty(desc) && desc.IndexOf("{0}", StringComparison.Ordinal) < 0)
                return desc;
            string title = ResolveDisplayLine(mapper.Title);
            if (!string.IsNullOrEmpty(title) && title.IndexOf("{0}", StringComparison.Ordinal) < 0)
                return title;
            return null;
        }

        private static string FormatExperienceModifierEffect(StaticString modifierKey, IDatabase<UIMapper> uiMapperDb)
        {
            if (StaticString.IsNullOrEmpty(modifierKey)) return null;

            string keyStr = modifierKey.ToString();
            string mapped = TryResolveOverrideMapper(keyStr, uiMapperDb);
            if (!string.IsNullOrEmpty(mapped)) return mapped;

            IDatabase<ExperienceModifierDefinition> expDb = Databases.GetDatabase<ExperienceModifierDefinition>(false);
            if (expDb != null && expDb.TryGetValue(modifierKey, out ExperienceModifierDefinition def) && def != null)
            {
                decimal? exact = NativeValue.Exact(def.CostModifierValue);
                if (exact.HasValue)
                {
                    string amount = exact.Value.ToString("+0.##;-0.##;0", CultureInfo.InvariantCulture);
                    string gainLabel = def.ExperienceGainType == ExperienceModifierDefinition.ExperienceGainTypes.VeterancyLevel
                        ? "Veterancy Level"
                        : "Experience";
                    string targetPart = FormatExperienceTargets(def.ValidNames, def.TargetType);
                    return string.IsNullOrEmpty(targetPart)
                        ? amount + " " + gainLabel
                        : amount + " " + gainLabel + " on " + targetPart;
                }
            }

            string loc = MatchRulesExtractor.CleanRichText(LocalizationResolver.Localize(modifierKey));
            if (string.IsNullOrEmpty(loc) || string.Equals(loc, keyStr, StringComparison.Ordinal))
                loc = MatchRulesExtractor.HumanizeUnresolvedLocKey(keyStr);
            return string.IsNullOrEmpty(loc) ? null : "Applies experience modifier " + loc;
        }

        private static string FormatExperienceTargets(StaticString[] validNames, ExperienceModifierDefinition.TargetTypes targetType)
        {
            if (validNames == null || validNames.Length == 0)
                return targetType.ToString();

            var labels = new List<string>(validNames.Length);
            for (int i = 0; i < validNames.Length; i++)
            {
                StaticString name = validNames[i];
                if (StaticString.IsNullOrEmpty(name)) continue;
                string loc = MatchRulesExtractor.CleanRichText(LocalizationResolver.Localize(name));
                if (string.IsNullOrEmpty(loc)) loc = name.ToString();
                if (!labels.Contains(loc)) labels.Add(loc);
            }
            return labels.Count > 0 ? string.Join(", ", labels.ToArray()) : targetType.ToString();
        }

        private static void AppendPathfindingFlagLines(
            PathfindingFlags mask,
            IDatabase<UIMapper> uiMapperDb,
            List<string> target)
        {
            ulong rawMask = Convert.ToUInt64(mask, CultureInfo.InvariantCulture);
            if (rawMask == 0UL) return;

            var flagLabels = new List<string>();
            Array values = Enum.GetValues(typeof(PathfindingFlags));
            for (int i = 0; i < values.Length; i++)
            {
                PathfindingFlags flag = (PathfindingFlags)values.GetValue(i);
                ulong bit = Convert.ToUInt64(flag, CultureInfo.InvariantCulture);
                // Skip None and composite bitmasks (only enumerate individual bits).
                if (bit == 0UL || (bit & (bit - 1UL)) != 0UL || (rawMask & bit) != bit)
                    continue;
                string title = ResolveEnumTitle("PathfindingFlags", flag.ToString(), uiMapperDb);
                if (string.IsNullOrEmpty(title))
                    title = MatchRulesExtractor.HumanizeUnresolvedLocKey(flag.ToString());
                if (!string.IsNullOrEmpty(title) && !flagLabels.Contains(title))
                    flagLabels.Add(title);
            }

            if (flagLabels.Count > 0)
            {
                AddUnique(target, "Adds pathfinding flags: " + string.Join(", ", flagLabels.ToArray()));
                return;
            }

            string genericLoc = ResolveDisplayLine("%SimulationEventEffect_AddPathfindingFlagsFormat");
            if (!string.IsNullOrEmpty(genericLoc))
                AddUnique(target, genericLoc);
        }

        private static string FormatStartingPackageEffect(StaticString packageKey, IDatabase<UIMapper> uiMapperDb)
        {
            if (StaticString.IsNullOrEmpty(packageKey)) return null;

            string keyStr = packageKey.ToString();
            string title = TryResolveOverrideMapper(keyStr, uiMapperDb);
            if (string.IsNullOrEmpty(title))
                title = MatchRulesExtractor.CleanRichText(LocalizationResolver.Localize(packageKey));
            if (string.IsNullOrEmpty(title) || string.Equals(title, keyStr, StringComparison.Ordinal))
                title = MatchRulesExtractor.HumanizeUnresolvedLocKey(keyStr);

            string template = CompleteHumanStateExtractor.ResolveLocalizationDisplayText(
                "%SimulationEventEffect_UnlockSettlementStartingPackageFormat");
            string baseLine = FormatConstructibleTemplate(template, "Unlocks settlement starting package {0}", title, null);

            IDatabase<SettlementStartingPackageDefinition> pkgDb =
                Databases.GetDatabase<SettlementStartingPackageDefinition>(false);
            if (pkgDb != null && pkgDb.TryGetValue(packageKey, out SettlementStartingPackageDefinition pkg) && pkg != null)
            {
                var parts = new List<string>(3);
                decimal? startPop = NativeValue.Exact(pkg.StartingPopulation);
                if (startPop.HasValue && startPop.Value > 0m)
                    parts.Add("Starting Population " + startPop.Value.ToString("0.##", CultureInfo.InvariantCulture));
                decimal? startInd = NativeValue.Exact(pkg.StartingIndustry);
                if (startInd.HasValue && startInd.Value > 0m)
                    parts.Add("Starting Industry " + startInd.Value.ToString("0.##", CultureInfo.InvariantCulture));
                if (pkg.Improvements != null && pkg.Improvements.Length > 0)
                    parts.Add(pkg.Improvements.Length.ToString(CultureInfo.InvariantCulture) + " starting improvements");
                if (parts.Count > 0 && !string.IsNullOrEmpty(baseLine))
                    return baseLine + " (" + string.Join(", ", parts.ToArray()) + ")";
            }

            return baseLine;
        }

        private static string FormatBattleAbilityEffect(
            SimulationEventEffect_AddEmpireBattleAbility ability,
            IDatabase<UIMapper> uiMapperDb)
        {
            StaticString abilityKey = ability.BattleAbilityDefinition.ElementName;
            string line = null;
            if (!StaticString.IsNullOrEmpty(abilityKey))
            {
                line = TryResolveOverrideMapper(abilityKey.ToString(), uiMapperDb);
                if (string.IsNullOrEmpty(line))
                    line = MatchRulesExtractor.CleanRichText(LocalizationResolver.Localize(abilityKey));
                if (string.IsNullOrEmpty(line) || string.Equals(line, abilityKey.ToString(), StringComparison.Ordinal))
                    line = "Adds battle ability " + MatchRulesExtractor.HumanizeUnresolvedLocKey(abilityKey.ToString());
            }
            if (string.IsNullOrEmpty(line))
                line = ResolveDisplayLine("%SimulationEventEffect_AddEmpireBattleAbility");
            if (string.IsNullOrEmpty(line))
                line = "Adds empire battle ability";

            var filters = new List<string>(3);
            AppendFilterLabel(ability.UnitFamilyDefinitionFilter.ElementName, filters);
            AppendFilterLabel(ability.UnitClassFilter.ElementName, filters);
            AppendFilterLabel(ability.UnitSpecialtyFilter.ElementName, filters);
            if (filters.Count > 0)
                line = line + " (" + string.Join(", ", filters.ToArray()) + ")";

            return line;
        }

        private static void AppendFilterLabel(StaticString key, List<string> target)
        {
            if (StaticString.IsNullOrEmpty(key)) return;
            string loc = MatchRulesExtractor.CleanRichText(LocalizationResolver.Localize(key));
            if (string.IsNullOrEmpty(loc)) loc = key.ToString();
            if (!target.Contains(loc)) target.Add(loc);
        }

        private static string FormatResourceListEffect(bool isProhibit, DatatableElementReference[] refs)
        {
            if (refs == null || refs.Length == 0) return null;
            var names = new List<string>(refs.Length);
            for (int i = 0; i < refs.Length; i++)
            {
                StaticString el = refs[i].ElementName;
                if (StaticString.IsNullOrEmpty(el)) continue;
                string title = MatchRulesExtractor.CleanRichText(LocalizationResolver.Localize(el));
                if (string.IsNullOrEmpty(title)) title = el.ToString();
                if (!names.Contains(title)) names.Add(title);
            }
            if (names.Count == 0) return null;

            string formatKey = isProhibit
                ? "%SimulationEventEffect_ProhibitResourceFormat"
                : "%SimulationEventEffect_UnlockResourceFormat";
            string fallbackFmt = isProhibit ? "Prohibits Resource {0}" : "Unlocks Resource {0}";
            string template = CompleteHumanStateExtractor.ResolveLocalizationDisplayText(formatKey);
            return FormatConstructibleTemplate(template, fallbackFmt, string.Join(", ", names.ToArray()), null);
        }

        private static string FormatSingleResourceEffect(bool isProhibit, StaticString resourceKey)
        {
            if (StaticString.IsNullOrEmpty(resourceKey)) return null;
            string title = MatchRulesExtractor.CleanRichText(LocalizationResolver.Localize(resourceKey));
            if (string.IsNullOrEmpty(title)) title = resourceKey.ToString();
            string formatKey = isProhibit
                ? "%SimulationEventEffect_ProhibitResourceFormat"
                : "%SimulationEventEffect_UnlockResourceFormat";
            string fallbackFmt = isProhibit ? "Prohibits Resource {0}" : "Unlocks Resource {0}";
            string template = CompleteHumanStateExtractor.ResolveLocalizationDisplayText(formatKey);
            return FormatConstructibleTemplate(template, fallbackFmt, title, null);
        }
    }
}
