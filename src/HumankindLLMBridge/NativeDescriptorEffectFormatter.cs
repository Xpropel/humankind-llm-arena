using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Framework.Simulation.Description;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Data.Simulation.Prerequisites;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using Amplitude.UI;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Thread-safe, database-revision-cached native descriptor and cost-modifier effect formatter
    /// for Religion Tenets, Ideology Sections, visible Artificial Wonders, and revealed Resources.
    /// Reads live engine <see cref="DescriptorEvaluation"/>, <see cref="CostModifierEvaluation"/>,
    /// <see cref="TenetDefinition"/>, <see cref="ArtificialWonderDefinition"/>, and
    /// <see cref="ResourceDefinition"/> databases directly with strict FoW / HiddenWonderCard /
    /// HasAppeared+IsDiscovered gating and zero external asset-bundle scraping.
    /// </summary>
    internal static class NativeDescriptorEffectFormatter
    {
        private sealed class CachedResourceEffects
        {
            internal readonly List<string> EffectLines;
            internal readonly List<string> FlatEffectLines;
            internal readonly List<string> ScaledEffectLines;
            internal readonly List<string> WondrousEffectLines;

            internal CachedResourceEffects(
                List<string> effectLines,
                List<string> flatEffectLines,
                List<string> scaledEffectLines,
                List<string> wondrousEffectLines)
            {
                EffectLines = effectLines;
                FlatEffectLines = flatEffectLines;
                ScaledEffectLines = scaledEffectLines;
                WondrousEffectLines = wondrousEffectLines;
            }
        }

        private static readonly object CacheLock = new object();
        private static int _cachedDbRevision = int.MinValue;
        private static string _cachedLanguage = string.Empty;
        private static ulong _cachedDlcMask = ulong.MaxValue;
        private static readonly Dictionary<string, List<string>> TenetCache =
            new Dictionary<string, List<string>>(StringComparer.Ordinal);
        private static readonly Dictionary<string, List<string>> WonderCache =
            new Dictionary<string, List<string>>(StringComparer.Ordinal);
        private static readonly Dictionary<string, List<string>> ConstructibleCache =
            new Dictionary<string, List<string>>(StringComparer.Ordinal);
        private static readonly Dictionary<string, List<string>> EmblematicQuarterCache =
            new Dictionary<string, List<string>>(StringComparer.Ordinal);
        private static readonly Dictionary<string, CachedResourceEffects> ResourceCache =
            new Dictionary<string, CachedResourceEffects>(StringComparer.Ordinal);

        internal static void Reset()
        {
            lock (CacheLock)
            {
                TenetCache.Clear();
                WonderCache.Clear();
                ConstructibleCache.Clear();
                EmblematicQuarterCache.Clear();
                ResourceCache.Clear();
                _cachedDbRevision = int.MinValue;
                _cachedLanguage = string.Empty;
                _cachedDlcMask = ulong.MaxValue;
            }
        }

        private static bool EnsureCacheScopeLocked()
        {
            int dbRev = Databases.CurrentRevision;
            string language = LocalizationResolver.GetCurrentLanguage() ?? string.Empty;
            ulong dlcMask = CivicChoiceNativeEffects.ComputeActiveDlcBitmask();
            if (_cachedDbRevision != dbRev ||
                _cachedDlcMask != dlcMask ||
                !string.Equals(_cachedLanguage, language, StringComparison.OrdinalIgnoreCase))
            {
                TenetCache.Clear();
                WonderCache.Clear();
                ConstructibleCache.Clear();
                EmblematicQuarterCache.Clear();
                ResourceCache.Clear();
                _cachedDbRevision = dbRev;
                _cachedLanguage = language;
                _cachedDlcMask = dlcMask;
            }
            return dlcMask != ulong.MaxValue;
        }

        internal static bool IsTenetDatabaseReady()
        {
            try
            {
                return Databases.GetDatabase<TenetDefinition>(false) != null &&
                       Databases.GetDatabase<DescriptorEvaluation>(false) != null &&
                       Databases.GetDatabase<CostModifierEvaluation>(false) != null;
            }
            catch { CaptureDiagnostics.Unavailable(); return false; }
        }

        internal static void PopulateTenetEffects(TenetDto tenetDto)
        {
            if (tenetDto == null || string.IsNullOrEmpty(tenetDto.DefinitionName))
                return;

            try
            {
                List<string> lines = GetOrResolveTenetEffects(tenetDto.DefinitionName);
                if (lines == null || lines.Count == 0) return;

                if (tenetDto.EffectLines == null) tenetDto.EffectLines = new List<string>();
                for (int i = 0; i < lines.Count; i++)
                    CivicChoiceNativeEffects.AddUnique(tenetDto.EffectLines, lines[i]);
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Fail-closed: preserve core TenetDto fields if optional native effect lookup throws.
            }
        }

        private static List<string> GetOrResolveTenetEffects(string tenetDefName)
        {
            lock (CacheLock)
            {
                bool dlcReady = EnsureCacheScopeLocked();
                if (dlcReady && TenetCache.TryGetValue(tenetDefName, out List<string> cached))
                    return cached;

                IDatabase<TenetDefinition> tenetDb = Databases.GetDatabase<TenetDefinition>(false);
                if (tenetDb == null || !tenetDb.TryGetValue(new StaticString(tenetDefName), out TenetDefinition tenetDef) || tenetDef == null)
                    return null;

                IDatabase<DescriptorEvaluation> descEvalDb = Databases.GetDatabase<DescriptorEvaluation>(false);
                IDatabase<CostModifierEvaluation> costEvalDb = Databases.GetDatabase<CostModifierEvaluation>(false);

                var lines = new List<string>();
                AppendTenetDescriptorsAndCostModifiers(tenetDef, descEvalDb, costEvalDb, lines);

                if (dlcReady && descEvalDb != null && costEvalDb != null)
                    TenetCache[tenetDefName] = lines;
                return lines;
            }
        }

        private static void AppendTenetDescriptorsAndCostModifiers(
            TenetDefinition tenetDef,
            IDatabase<DescriptorEvaluation> descEvalDb,
            IDatabase<CostModifierEvaluation> costEvalDb,
            List<string> target)
        {
            if (tenetDef.DescriptorReferences != null && tenetDef.DescriptorReferences.Length > 0)
            {
                AppendDescriptorRefs(tenetDef.DescriptorReferences, descEvalDb, target);
            }
            else
            {
                AppendDescriptorRefs(tenetDef.StateReligionDescriptorReferences, descEvalDb, target);
                AppendDescriptorRefs(tenetDef.LocalReligionDescriptorReferences, descEvalDb, target);
            }

            if (tenetDef.CostModifierReferences != null && tenetDef.CostModifierReferences.Length > 0)
            {
                AppendCostModifierRefs(tenetDef.CostModifierReferences, costEvalDb, target);
            }
            else
            {
                AppendCostModifierRefs(tenetDef.StateReligionCostModifierReferences, costEvalDb, target);
                AppendCostModifierRefs(tenetDef.LocalReligionCostModifierReferences, costEvalDb, target);
            }
        }

        internal static void PopulateIdeologySectionEffects(
            IdeologySectionDto sectionDto,
            SimulationEventEffect[] effects,
            Func<DownloadableContentPrerequisite, bool> isDlcActive)
        {
            if (sectionDto == null || effects == null || effects.Length == 0)
                return;

            try
            {
                IDatabase<DescriptorEvaluation> descEvalDb = Databases.GetDatabase<DescriptorEvaluation>(false);
                IDatabase<CostModifierEvaluation> costEvalDb = Databases.GetDatabase<CostModifierEvaluation>(false);
                IDatabase<UIMapper> uiMapperDb = Databases.GetDatabase<UIMapper>(false);

                var effectLines = new List<string>();
                var costModifierLines = new List<string>();

                for (int i = 0; i < effects.Length; i++)
                {
                    SimulationEventEffect effect = effects[i];
                    if (effect == null || effect.Hidden) continue;
                    if (isDlcActive != null && !isDlcActive(effect.DlcPrerequisite)) continue;

                    if (!string.IsNullOrEmpty(effect.SimulationEffectDescriptionOverride))
                    {
                        string overrideLine = CivicChoiceNativeEffects.ResolveDisplayLine(effect.SimulationEffectDescriptionOverride);
                        if (!string.IsNullOrEmpty(overrideLine) && overrideLine.IndexOf("{0}", StringComparison.Ordinal) < 0)
                        {
                            CivicChoiceNativeEffects.AddUnique(effectLines, overrideLine);
                            continue;
                        }
                    }

                    if (effect is SimulationEventEffect_ApplyDescriptor applyDesc)
                    {
                        AppendFilteredDescriptorLines(applyDesc.Descriptor.ElementName, descEvalDb, effectLines);
                        continue;
                    }

                    if (effect is SimulationEventEffect_ApplyDiplomaticDescriptor applyDiplo)
                    {
                        AppendFilteredDescriptorLines(applyDiplo.Descriptor.ElementName, descEvalDb, effectLines);
                        continue;
                    }

                    if (effect is SimulationEventEffect_ApplyCostModifier applyCost)
                    {
                        CivicChoiceNativeEffects.AppendCostModifierLines(applyCost.CostModifierReference.ElementName, costEvalDb, costModifierLines);
                        continue;
                    }

                    if (!string.IsNullOrEmpty(effect.UIMapperOverride) && uiMapperDb != null &&
                        uiMapperDb.TryGetValue(new StaticString(effect.UIMapperOverride), out UIMapper mapper) && mapper != null)
                    {
                        string mapped = CivicChoiceNativeEffects.ResolveDisplayLine(mapper.Description);
                        if (string.IsNullOrEmpty(mapped)) mapped = CivicChoiceNativeEffects.ResolveDisplayLine(mapper.Title);
                        if (!string.IsNullOrEmpty(mapped) && mapped.IndexOf("{0}", StringComparison.Ordinal) < 0)
                            CivicChoiceNativeEffects.AddUnique(effectLines, mapped);
                    }
                }

                if (sectionDto.EffectLines == null) sectionDto.EffectLines = new List<string>();
                for (int i = 0; i < effectLines.Count; i++)
                    CivicChoiceNativeEffects.AddUnique(sectionDto.EffectLines, effectLines[i]);
                for (int i = 0; i < costModifierLines.Count; i++)
                    CivicChoiceNativeEffects.AddUnique(sectionDto.EffectLines, costModifierLines[i]);
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Fail-closed: preserve PublicDescriptors and section bounds if evaluation fails.
            }
        }

        /// <summary>
        /// Exact Bridge-side mirror of <c>PlayerViewBoundary.HiddenWonderCard</c>: returns true ONLY
        /// for visible/unlocked wonder cards whose native claim flags are known and exclude era-locked
        /// or undefined/numeric sentinel bits.
        /// </summary>
        internal static bool IsVisibleWonderCard(ArtificialWonderDto card)
        {
            if (card == null || card.ClaimCheckKnown != true || string.IsNullOrWhiteSpace(card.ClaimFailureFlags))
                return false;
            string[] bits = card.ClaimFailureFlags.Split(new[] { ',', '|', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (bits.Length == 0) return false;
            for (int i = 0; i < bits.Length; i++)
            {
                string bit = bits[i];
                if (string.Equals(bit, "ArtificialWonderLockedByEra", StringComparison.Ordinal) ||
                    string.Equals(bit, "Undefined", StringComparison.Ordinal) ||
                    int.TryParse(bit, out _))
                {
                    return false;
                }
            }
            return true;
        }

        internal static void PopulateWonderEffects(ArtificialWonderDto wonderDto, ArtificialWonderDefinition def)
        {
            if (wonderDto == null) return;
            if (!IsVisibleWonderCard(wonderDto))
            {
                if (wonderDto.EffectLines != null) wonderDto.EffectLines.Clear();
                return;
            }
            if (def == null || StaticString.IsNullOrEmpty(def.Name)) return;

            try
            {
                List<string> lines = GetOrResolveWonderEffects(def);
                if (lines == null || lines.Count == 0) return;

                if (wonderDto.EffectLines == null) wonderDto.EffectLines = new List<string>();
                for (int i = 0; i < lines.Count; i++)
                    CivicChoiceNativeEffects.AddUnique(wonderDto.EffectLines, lines[i]);
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Fail-closed: preserve wonder DTO fields if optional effect resolution throws.
            }
        }

        private static List<string> GetOrResolveWonderEffects(ArtificialWonderDefinition def)
        {
            string cacheKey = def.Name.ToString();
            lock (CacheLock)
            {
                bool dlcReady = EnsureCacheScopeLocked();
                if (dlcReady && WonderCache.TryGetValue(cacheKey, out List<string> cached))
                    return cached;

                IDatabase<DescriptorEvaluation> descEvalDb = Databases.GetDatabase<DescriptorEvaluation>(false);
                IDatabase<CostModifierEvaluation> costEvalDb = Databases.GetDatabase<CostModifierEvaluation>(false);

                var lines = new List<string>();
                var costLines = new List<string>();

                DatatableElementReference[] descRefs = def.AllDescriptors;
                if (descRefs == null || descRefs.Length == 0)
                    descRefs = def.OwnDescriptorReferences;
                AppendDescriptorRefs(descRefs, descEvalDb, lines);

                CivicChoiceNativeEffects.CollectEffectLines(def.OwnerSimulationEventEffects, lines, costLines, skipFame: true);
                CivicChoiceNativeEffects.CollectEffectLines(def.OverallSimulationEventEffects, lines, costLines, skipFame: true);
                CivicChoiceNativeEffects.CollectEffectLines(def.FirstOwnerSimulationEventEffects, lines, costLines, skipFame: true);

                for (int i = 0; i < costLines.Count; i++)
                    CivicChoiceNativeEffects.AddUnique(lines, costLines[i]);

                if (dlcReady && descEvalDb != null && costEvalDb != null)
                    WonderCache[cacheKey] = lines;
                return lines;
            }
        }

        internal static void PopulateConstructibleEffects(AvailableConstructionDto acDto, ConstructibleDefinition def)
        {
            if (acDto == null || def == null || StaticString.IsNullOrEmpty(def.Name))
                return;

            try
            {
                List<string> lines = GetOrResolveConstructibleEffects(def);
                if (lines == null || lines.Count == 0) return;

                if (acDto.EffectLines == null) acDto.EffectLines = new List<string>();
                for (int i = 0; i < lines.Count; i++)
                    CivicChoiceNativeEffects.AddUnique(acDto.EffectLines, lines[i]);
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Fail-closed: preserve core AvailableConstructionDto fields if optional native effect lookup throws.
            }
        }

        internal static void PopulateEmblematicQuarterEffects(List<string> target, ExtensionDistrictDefinition quarter)
        {
            if (target == null || quarter == null || StaticString.IsNullOrEmpty(quarter.Name))
                return;

            try
            {
                List<string> lines = GetOrResolveEmblematicQuarterEffects(quarter);
                if (lines == null || lines.Count == 0) return;

                for (int i = 0; i < lines.Count; i++)
                    CivicChoiceNativeEffects.AddUnique(target, lines[i]);
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Fail-closed: preserve culture option card metadata if static quarter effect lookup throws.
            }
        }

        private static List<string> GetOrResolveEmblematicQuarterEffects(ExtensionDistrictDefinition quarter)
        {
            string cacheKey = quarter.Name.ToString();
            lock (CacheLock)
            {
                bool dlcReady = EnsureCacheScopeLocked();
                if (dlcReady && EmblematicQuarterCache.TryGetValue(cacheKey, out List<string> cached))
                    return cached;

                IDatabase<DescriptorEvaluation> descEvalDb = Databases.GetDatabase<DescriptorEvaluation>(false);
                var lines = new List<string>();

                DatatableElementReference[] dDesc = quarter.AllDescriptors;
                if (dDesc == null || dDesc.Length == 0) dDesc = quarter.OwnDescriptorReferences;
                AppendDescriptorRefs(dDesc, descEvalDb, lines);

                if (quarter.ExploitationRuleDefinition != null)
                {
                    string fims = NativeFlags.Describe(quarter.ExploitationRuleDefinition.ExploitedFIMS);
                    if (!string.IsNullOrEmpty(fims) && !string.Equals(fims, "None", StringComparison.Ordinal))
                    {
                        int distMax = quarter.ExploitationRuleDefinition.DistanceMax;
                        CivicChoiceNativeEffects.AddUnique(lines, distMax > 0
                            ? "Exploits " + fims + " (range " + distMax.ToString(CultureInfo.InvariantCulture) + ")"
                            : "Exploits " + fims);
                    }
                }

                if (quarter.ExtractResource) CivicChoiceNativeEffects.AddUnique(lines, "Extracts Resource Deposit");
                if (quarter.AllowShipping) CivicChoiceNativeEffects.AddUnique(lines, "Allows Naval Embarkation");
                if (quarter.ProvidesRail) CivicChoiceNativeEffects.AddUnique(lines, "Provides Train Station");
                if (quarter.ProvidesSecondaryRoad) CivicChoiceNativeEffects.AddUnique(lines, "Provides Road");
                if (quarter.ForceRiverOnTerrain) CivicChoiceNativeEffects.AddUnique(lines, "Creates River");
                if (quarter.UnitSpawnType != UnitSpawnType.None)
                    CivicChoiceNativeEffects.AddUnique(lines, "Unit Spawn: " + quarter.UnitSpawnType);
                if (quarter.IsFortified) CivicChoiceNativeEffects.AddUnique(lines, "Fortified");
                if (quarter.IsImmuneToBombardment) CivicChoiceNativeEffects.AddUnique(lines, "Immune to Bombardment");
                if (quarter.ProtectsNeighboursFromRansack)
                    CivicChoiceNativeEffects.AddUnique(lines, "Protects Adjacent Districts from Ransack");
                if (quarter.ProtectAgainstStealthDetection)
                    CivicChoiceNativeEffects.AddUnique(lines, "Protects Against Stealth Detection");

                bool statusDbReady = true;
                StaticString onTopStatusKey = quarter.FriendlyUnitOnTopStatus.ElementName;
                if (!StaticString.IsNullOrEmpty(onTopStatusKey))
                {
                    IDatabase<StatusDefinition> statusDb = Databases.GetDatabase<StatusDefinition>(false);
                    if (statusDb == null)
                        statusDbReady = false;
                    else if (statusDb.TryGetValue(onTopStatusKey, out StatusDefinition stDef) && stDef != null)
                        AppendFilteredDescriptorLines(stDef.Descriptor.ElementName, descEvalDb, lines);
                }

                if (quarter.BoroughPrerequisite.ExtensionRules == BoroughPrerequisite.BoroughExtensionRules.NoConstraint)
                    CivicChoiceNativeEffects.AddUnique(lines, "Can be built anywhere in Territory");
                if (quarter.RiverPrerequisite.Constraint == RiverPrerequisite.RiverConstraint.HasToBePresent)
                    CivicChoiceNativeEffects.AddUnique(lines, "Placement: Must be on River");
                if (quarter.MountainPrerequisite.Constraint == MountainPrerequisite.MountainConstraint.Mandatory)
                    CivicChoiceNativeEffects.AddUnique(lines, "Placement: Must be on Mountain");
                var poiConstraint = quarter.PointOfInterestPrerequisite.Constraint;
                if (poiConstraint == PointOfInterestPrerequisite.POIConstraint.Authorized ||
                    poiConstraint == PointOfInterestPrerequisite.POIConstraint.AnyResourceDeposit ||
                    poiConstraint == PointOfInterestPrerequisite.POIConstraint.AnyStrategicDeposit ||
                    poiConstraint == PointOfInterestPrerequisite.POIConstraint.AnyLuxuryDeposit)
                    CivicChoiceNativeEffects.AddUnique(lines, "Placement: " + poiConstraint);
                if (quarter.TerrainPrerequisite.Constraint == TerrainPrerequisite.TerrainConstraint.Authorized &&
                    quarter.TerrainPrerequisite.TerrainTypes != null && quarter.TerrainPrerequisite.TerrainTypes.Length > 0)
                {
                    var terrains = new List<string>(quarter.TerrainPrerequisite.TerrainTypes.Length);
                    for (int i = 0; i < quarter.TerrainPrerequisite.TerrainTypes.Length; i++)
                    {
                        StaticString tKey = quarter.TerrainPrerequisite.TerrainTypes[i];
                        if (StaticString.IsNullOrEmpty(tKey)) continue;
                        string loc = MatchRulesExtractor.CleanRichText(LocalizationResolver.Localize(tKey));
                        terrains.Add(!string.IsNullOrEmpty(loc) ? loc : tKey.ToString());
                    }
                    if (terrains.Count > 0)
                        CivicChoiceNativeEffects.AddUnique(lines, "Placement: " + string.Join("/", terrains.ToArray()));
                }
                if (quarter.CanReplaceDistrict)
                    CivicChoiceNativeEffects.AddUnique(lines, "Can overbuild existing District");

                if (dlcReady && descEvalDb != null && statusDbReady)
                    EmblematicQuarterCache[cacheKey] = lines;
                return lines;
            }
        }

        private static List<string> GetOrResolveConstructibleEffects(ConstructibleDefinition def)
        {
            string cacheKey = def.Name.ToString();
            lock (CacheLock)
            {
                bool dlcReady = EnsureCacheScopeLocked();
                if (dlcReady && ConstructibleCache.TryGetValue(cacheKey, out List<string> cached))
                    return cached;

                IDatabase<DescriptorEvaluation> descEvalDb = Databases.GetDatabase<DescriptorEvaluation>(false);
                IDatabase<CostModifierEvaluation> costEvalDb = Databases.GetDatabase<CostModifierEvaluation>(false);

                var lines = new List<string>();
                var costLines = new List<string>();
                bool statusDbReady = true;

                if (def is ArtificialWonderDefinition wonderDef)
                {
                    DatatableElementReference[] wDesc = wonderDef.AllDescriptors;
                    if (wDesc == null || wDesc.Length == 0) wDesc = wonderDef.OwnDescriptorReferences;
                    AppendDescriptorRefs(wDesc, descEvalDb, lines);
                    CivicChoiceNativeEffects.CollectEffectLines(wonderDef.OwnerSimulationEventEffects, lines, costLines, skipFame: true);
                    CivicChoiceNativeEffects.CollectEffectLines(wonderDef.OverallSimulationEventEffects, lines, costLines, skipFame: true);
                    CivicChoiceNativeEffects.CollectEffectLines(wonderDef.FirstOwnerSimulationEventEffects, lines, costLines, skipFame: true);
                }
                else if (def is SettlementImprovementDefinition impDef)
                {
                    DatatableElementReference[] iDesc = impDef.DescriptorReferences;
                    if (iDesc == null || iDesc.Length == 0) iDesc = impDef.AllDescriptors;
                    AppendDescriptorRefs(iDesc, descEvalDb, lines);
                    CivicChoiceNativeEffects.AppendSynergyLines(impDef.SynergyReferences, lines);
                    AppendCostModifierRefs(impDef.CostModifierReferences, costEvalDb, costLines);
                }
                else if (def is NationalProjectDefinition npDef)
                {
                    DatatableElementReference[] npDesc = npDef.AllDescriptors;
                    if (npDesc == null || npDesc.Length == 0) npDesc = npDef.OwnDescriptorReferences;
                    AppendDescriptorRefs(npDesc, descEvalDb, lines);
                    AppendDescriptorRefs(npDef.NationalProjectDescriptorReferences, descEvalDb, lines);
                    CivicChoiceNativeEffects.CollectEffectLines(npDef.Effects, lines, costLines, skipFame: false);
                }
                else if (def is DistrictDefinition distDef)
                {
                    DatatableElementReference[] dDesc = distDef.AllDescriptors;
                    if (dDesc == null || dDesc.Length == 0) dDesc = distDef.OwnDescriptorReferences;
                    AppendDescriptorRefs(dDesc, descEvalDb, lines);
                }
                else if (def is RepeatableDefinition repDef)
                {
                    DatatableElementReference[] rDesc = repDef.DescriptorReferences;
                    if (rDesc == null || rDesc.Length == 0) rDesc = repDef.AllDescriptors;
                    AppendDescriptorRefs(rDesc, descEvalDb, lines);
                    statusDbReady = AppendRepeatableStatusEffects(repDef, descEvalDb, costEvalDb, lines, costLines);
                }
                else if (def is UnitDefinition unitDef)
                {
                    DatatableElementReference[] uDesc = unitDef.AllDescriptors;
                    if (uDesc == null || uDesc.Length == 0) uDesc = unitDef.OwnDescriptorReferences;
                    AppendDescriptorRefs(uDesc, descEvalDb, lines);
                }
                else
                {
                    AppendDescriptorRefs(def.AllDescriptors, descEvalDb, lines);
                }

                for (int i = 0; i < costLines.Count; i++)
                    CivicChoiceNativeEffects.AddUnique(lines, costLines[i]);

                if (dlcReady && descEvalDb != null && costEvalDb != null && statusDbReady)
                    ConstructibleCache[cacheKey] = lines;
                return lines;
            }
        }

        private static bool AppendRepeatableStatusEffects(
            RepeatableDefinition repDef,
            IDatabase<DescriptorEvaluation> descEvalDb,
            IDatabase<CostModifierEvaluation> costEvalDb,
            List<string> lines,
            List<string> costLines)
        {
            StaticString statusKey = repDef.Status.ElementName;
            if (StaticString.IsNullOrEmpty(statusKey)) return true;

            IDatabase<StatusDefinition> statusDb = Databases.GetDatabase<StatusDefinition>(false);
            if (statusDb == null) return false;
            if (!statusDb.TryGetValue(statusKey, out StatusDefinition statusDef) || statusDef == null)
                return true;

            string title = null;
            StaticString categoryKey = statusDef.Category.ElementName;
            if (!StaticString.IsNullOrEmpty(categoryKey))
                title = MatchRulesExtractor.CleanRichText(LocalizationResolver.Localize(categoryKey));
            if (string.IsNullOrEmpty(title))
                title = MatchRulesExtractor.CleanRichText(LocalizationResolver.Localize(statusDef.Name));
            if (string.IsNullOrEmpty(title))
                title = statusKey.ToString();

            string durationMeta = FormatStatusBaseDurationMetadata(statusDef.DefaultDuration, statusDef.IgnoreGameSpeed);
            string template = CompleteHumanStateExtractor.ResolveLocalizationDisplayText("%RepeatableStatus");
            string header;
            if (!string.IsNullOrEmpty(template) && template.IndexOf("{0}", StringComparison.Ordinal) >= 0)
                header = MatchRulesExtractor.CleanRichText(template.Replace("{0}", title));
            else
                header = "Applies status " + title;
            if (!string.IsNullOrEmpty(durationMeta))
                header = header + " (" + durationMeta + ")";
            CivicChoiceNativeEffects.AddUnique(lines, header);

            AppendFilteredDescriptorLines(statusDef.Descriptor.ElementName, descEvalDb, lines);
            CivicChoiceNativeEffects.AppendCostModifierLines(statusDef.CostModifier.ElementName, costEvalDb, costLines);
            return true;
        }

        internal static string FormatStatusBaseDurationMetadata(int defaultDuration, bool ignoreGameSpeed)
        {
            if (defaultDuration == StatusDefinition.Forever)
                return "Forever (permanent)";
            if (defaultDuration <= 0)
                return null;
            string baseTurns = defaultDuration.ToString(CultureInfo.InvariantCulture) + " turn(s) base";
            return ignoreGameSpeed ? baseTurns + ", ignores game speed" : baseTurns;
        }

        internal static void PopulateResourceEffects(EmpireResourceStateDto resDto)
        {
            // Strict FoW & GodAccess gate: never emit descriptor effects for unappeared,
            // undiscovered, or GodAccess-contaminated resources.
            if (resDto == null || !resDto.HasAppeared || !resDto.IsDiscovered ||
                resDto.HaveGodAccess == true || string.IsNullOrEmpty(resDto.Name))
                return;

            try
            {
                CachedResourceEffects resolved = GetOrResolveResourceEffects(resDto.Name, resDto.WondrousDefinitionName);
                if (resolved == null) return;

                if (resDto.EffectLines == null) resDto.EffectLines = new List<string>();
                for (int i = 0; i < resolved.EffectLines.Count; i++)
                    CivicChoiceNativeEffects.AddUnique(resDto.EffectLines, resolved.EffectLines[i]);

                if (resDto.FlatEffectLines == null) resDto.FlatEffectLines = new List<string>();
                for (int i = 0; i < resolved.FlatEffectLines.Count; i++)
                    CivicChoiceNativeEffects.AddUnique(resDto.FlatEffectLines, resolved.FlatEffectLines[i]);

                if (resDto.ScaledEffectLines == null) resDto.ScaledEffectLines = new List<string>();
                for (int i = 0; i < resolved.ScaledEffectLines.Count; i++)
                    CivicChoiceNativeEffects.AddUnique(resDto.ScaledEffectLines, resolved.ScaledEffectLines[i]);

                if (resDto.WondrousEffectLines == null) resDto.WondrousEffectLines = new List<string>();
                for (int i = 0; i < resolved.WondrousEffectLines.Count; i++)
                    CivicChoiceNativeEffects.AddUnique(resDto.WondrousEffectLines, resolved.WondrousEffectLines[i]);
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Fail-closed: preserve core resource DTO ledger if optional descriptor read throws.
            }
        }

        private static CachedResourceEffects GetOrResolveResourceEffects(string resourceDefName, string wondrousDefName)
        {
            string cacheKey = resourceDefName + "\x1F" + (wondrousDefName ?? string.Empty);
            lock (CacheLock)
            {
                bool dlcReady = EnsureCacheScopeLocked();
                if (dlcReady && ResourceCache.TryGetValue(cacheKey, out CachedResourceEffects cached))
                    return cached;

                IDatabase<ResourceDefinition> resDb = Databases.GetDatabase<ResourceDefinition>(false);
                if (resDb == null || !resDb.TryGetValue(new StaticString(resourceDefName), out ResourceDefinition resDef) || resDef == null)
                    return null;

                IDatabase<DescriptorEvaluation> descEvalDb = Databases.GetDatabase<DescriptorEvaluation>(false);
                IDatabase<Descriptor> descDb = Databases.GetDatabase<Descriptor>(false);
                var effectLines = new List<string>();
                var flatLines = new List<string>();
                var scaledLines = new List<string>();
                var wondrousLines = new List<string>();

                if (resDef is LuxuryResourceDefinition luxDef)
                {
                    DatatableElementReference[] refs = luxDef.DescriptorReferences;
                    if (refs != null)
                    {
                        for (int i = 0; i < refs.Length; i++)
                        {
                            StaticString key = refs[i].ElementName;
                            if (StaticString.IsNullOrEmpty(key)) continue;
                            var perRefLines = new List<string>();
                            AppendFilteredDescriptorLines(key, descEvalDb, perRefLines);
                            if (perRefLines.Count == 0) continue;

                            for (int k = 0; k < perRefLines.Count; k++)
                                CivicChoiceNativeEffects.AddUnique(effectLines, perRefLines[k]);

                            if (descDb != null && descDb.TryGetValue(key, out Descriptor desc) && desc != null)
                            {
                                List<string> bucket = desc.Category == SimulationEvaluatorHelper.Category.ResourceFirstAccess
                                    ? flatLines
                                    : scaledLines;
                                for (int k = 0; k < perRefLines.Count; k++)
                                    CivicChoiceNativeEffects.AddUnique(bucket, perRefLines[k]);
                            }
                        }
                    }
                    AppendDescriptorRefs(luxDef.WondrousDescriptorReferences, descEvalDb, wondrousLines);
                }

                if (wondrousLines.Count == 0 && !string.IsNullOrEmpty(wondrousDefName))
                {
                    IDatabase<ConstructibleDefinition> consDb = Databases.GetDatabase<ConstructibleDefinition>(false);
                    if (consDb != null &&
                        consDb.TryGetValue(new StaticString(wondrousDefName), out ConstructibleDefinition consDef) &&
                        consDef is DistrictDefinition wondrousDistrict)
                    {
                        DatatableElementReference[] wRefs = wondrousDistrict.AllDescriptors;
                        if (wRefs == null || wRefs.Length == 0)
                            wRefs = wondrousDistrict.OwnDescriptorReferences;
                        AppendDescriptorRefs(wRefs, descEvalDb, wondrousLines);
                    }
                }

                var entry = new CachedResourceEffects(effectLines, flatLines, scaledLines, wondrousLines);
                if (dlcReady && descEvalDb != null && descDb != null)
                    ResourceCache[cacheKey] = entry;
                return entry;
            }
        }

        private static void AppendDescriptorRefs(
            DatatableElementReference[] refs,
            IDatabase<DescriptorEvaluation> descEvalDb,
            List<string> target)
        {
            if (refs == null || refs.Length == 0) return;
            for (int i = 0; i < refs.Length; i++)
                AppendFilteredDescriptorLines(refs[i].ElementName, descEvalDb, target);
        }

        private static void AppendCostModifierRefs(
            DatatableElementReference[] refs,
            IDatabase<CostModifierEvaluation> costEvalDb,
            List<string> target)
        {
            if (refs == null || refs.Length == 0) return;
            for (int i = 0; i < refs.Length; i++)
                CivicChoiceNativeEffects.AppendCostModifierLines(refs[i].ElementName, costEvalDb, target);
        }

        // IL-verified internal unit-sorting properties on Amplitude.Mercury.Simulation.Unit
        // (Unit.LeaderPriority, Unit.LandLeaderPriority, Unit.TransportLeaderPriority, used by
        // Battle.CompareUnitByLeaderPriorityDelegate and never shown as player-facing gameplay bonuses).
        internal static bool IsInternalUnitLeaderPriorityProperty(string propertyName)
        {
            return string.Equals(propertyName, "LeaderPriority", StringComparison.Ordinal) ||
                   string.Equals(propertyName, "LandLeaderPriority", StringComparison.Ordinal) ||
                   string.Equals(propertyName, "TransportLeaderPriority", StringComparison.Ordinal);
        }

        // Internal engine-bookkeeping properties lacking TranslationCache that are used by simulation
        // internals (district counters, decay lifetime, elevation sight height, raw FIMS sum, deposit hooks)
        // and would otherwise push real gameplay effects into (+N more) on quarters/districts/wonders.
        internal static bool IsInternalEngineBookkeepingProperty(string propertyName)
        {
            return IsInternalUnitLeaderPriorityProperty(propertyName) ||
                   string.Equals(propertyName, "ExtensionDistrictsCount", StringComparison.Ordinal) ||
                   string.Equals(propertyName, "MaxLifeTimeBeforeDecay", StringComparison.Ordinal) ||
                   string.Equals(propertyName, "VisionHeight", StringComparison.Ordinal) ||
                   string.Equals(propertyName, "TotalOutput", StringComparison.Ordinal) ||
                   string.Equals(propertyName, "ResourceAccessProduced", StringComparison.Ordinal);
        }

        private static bool IsInternalLeaderPriorityFallbackLine(string line)
        {
            return line.StartsWith("LeaderPriority ", StringComparison.Ordinal) ||
                   line.StartsWith("LandLeaderPriority ", StringComparison.Ordinal) ||
                   line.StartsWith("TransportLeaderPriority ", StringComparison.Ordinal);
        }

        internal static bool IsFilteredEngineBookkeepingFallbackLine(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return true;
            if (IsInternalLeaderPriorityFallbackLine(line)) return true;
            if (line.StartsWith("ExtensionDistrictsCount ", StringComparison.Ordinal) ||
                line.StartsWith("MaxLifeTimeBeforeDecay ", StringComparison.Ordinal) ||
                line.StartsWith("VisionHeight ", StringComparison.Ordinal) ||
                line.StartsWith("TotalOutput ", StringComparison.Ordinal) ||
                line.StartsWith("ResourceAccessProduced ", StringComparison.Ordinal))
                return true;
            if (line.IndexOf("Source.", StringComparison.Ordinal) >= 0 ||
                line.IndexOf("Source(", StringComparison.Ordinal) >= 0 ||
                line.IndexOf("<RPN>", StringComparison.Ordinal) >= 0)
                return true;
            return false;
        }

        private static bool HasOnlyInternalLeaderPriorityEffects(StaticString descriptorKey)
        {
            IDatabase<Descriptor> descDb = Databases.GetDatabase<Descriptor>(false);
            if (descDb == null || !descDb.TryGetValue(descriptorKey, out Descriptor desc) || desc == null || desc.Effects == null)
                return false;
            bool sawProperty = false;
            for (int i = 0; i < desc.Effects.Length; i++)
            {
                PropertyEffect[] propEffects = desc.Effects[i].PropertyEffects;
                if (propEffects == null) continue;
                for (int j = 0; j < propEffects.Length; j++)
                {
                    PropertyEffect pe = propEffects[j];
                    if (pe == null || string.IsNullOrEmpty(pe.TargetProperty)) continue;
                    sawProperty = true;
                    if (!IsInternalUnitLeaderPriorityProperty(pe.TargetProperty))
                        return false;
                }
            }
            return sawProperty;
        }

        private static readonly Regex UnresolvedPlaceholderRegex =
            new Regex(@"\{\d+\}", RegexOptions.Compiled);

        internal static bool ContainsUnresolvedPlaceholder(string text)
        {
            return !string.IsNullOrEmpty(text) && UnresolvedPlaceholderRegex.IsMatch(text);
        }

        private static void AppendNarrativeLines(NarrativeEffectDto row, List<string> lines)
        {
            if (row == null || lines == null || lines.Count == 0) return;
            if (row.EffectLines == null) row.EffectLines = new List<string>();
            for (int i = 0; i < lines.Count; i++)
            {
                string line = lines[i];
                if (string.IsNullOrWhiteSpace(line) || ContainsUnresolvedPlaceholder(line) ||
                    IsFilteredEngineBookkeepingFallbackLine(line))
                    continue;
                CivicChoiceNativeEffects.AddUnique(row.EffectLines, line);
            }
        }

        internal static void PopulateNarrativeStatusEffects(NarrativeEffectDto row, StatusDefinition statusDef)
        {
            if (row == null || statusDef == null) return;
            try
            {
                IDatabase<DescriptorEvaluation> descEvalDb = Databases.GetDatabase<DescriptorEvaluation>(false);
                IDatabase<CostModifierEvaluation> costEvalDb = Databases.GetDatabase<CostModifierEvaluation>(false);
                var lines = new List<string>();
                AppendFilteredDescriptorLines(statusDef.Descriptor.ElementName, descEvalDb, lines);
                CivicChoiceNativeEffects.AppendCostModifierLines(statusDef.CostModifier.ElementName, costEvalDb, lines);
                AppendNarrativeLines(row, lines);
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Fail-closed: preserve core NarrativeEffectDto fields if optional static lookup fails.
            }
        }

        internal static void PopulateNarrativeStatusEffectsByKey(NarrativeEffectDto row, StaticString statusKey)
        {
            if (row == null || StaticString.IsNullOrEmpty(statusKey)) return;
            try
            {
                IDatabase<StatusDefinition> statusDb = Databases.GetDatabase<StatusDefinition>(false);
                if (statusDb != null && statusDb.TryGetValue(statusKey, out StatusDefinition statusDef) && statusDef != null)
                    PopulateNarrativeStatusEffects(row, statusDef);
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Fail-closed.
            }
        }

        internal static void PopulateNarrativeDescriptorEffects(NarrativeEffectDto row, StaticString descriptorKey)
        {
            if (row == null || StaticString.IsNullOrEmpty(descriptorKey)) return;
            try
            {
                IDatabase<DescriptorEvaluation> descEvalDb = Databases.GetDatabase<DescriptorEvaluation>(false);
                var lines = new List<string>();
                AppendFilteredDescriptorLines(descriptorKey, descEvalDb, lines);
                AppendNarrativeLines(row, lines);
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Fail-closed.
            }
        }

        internal static void PopulateNarrativeFactionTraitEffects(
            NarrativeEffectDto row,
            StaticString traitKey,
            Func<DownloadableContentPrerequisite, bool> isDlcActive)
        {
            if (row == null || StaticString.IsNullOrEmpty(traitKey)) return;
            try
            {
                IDatabase<FactionTrait> traitDb = Databases.GetDatabase<FactionTrait>(false);
                if (traitDb == null || !traitDb.TryGetValue(traitKey, out FactionTrait trait) ||
                    trait == null || trait.SimulationEventEffects == null)
                    return;

                IDatabase<DescriptorEvaluation> descEvalDb = Databases.GetDatabase<DescriptorEvaluation>(false);
                IDatabase<CostModifierEvaluation> costEvalDb = Databases.GetDatabase<CostModifierEvaluation>(false);
                IDatabase<StatusDefinition> statusDb = Databases.GetDatabase<StatusDefinition>(false);
                var lines = new List<string>();

                for (int i = 0; i < trait.SimulationEventEffects.Length; i++)
                {
                    SimulationEventEffect eff = trait.SimulationEventEffects[i];
                    if (eff == null || eff.Hidden) continue;
                    if (isDlcActive != null && !isDlcActive(eff.DlcPrerequisite)) continue;

                    if (eff is SimulationEventEffect_ApplyDescriptor applyDesc)
                    {
                        AppendFilteredDescriptorLines(applyDesc.Descriptor.ElementName, descEvalDb, lines);
                    }
                    else if (eff is SimulationEventEffect_ApplyDiplomaticDescriptor applyDiplo)
                    {
                        AppendFilteredDescriptorLines(applyDiplo.Descriptor.ElementName, descEvalDb, lines);
                    }
                    else if (eff is SimulationEventEffect_ApplyCostModifier applyCost)
                    {
                        CivicChoiceNativeEffects.AppendCostModifierLines(applyCost.CostModifierReference.ElementName, costEvalDb, lines);
                    }
                    else if (eff is SimulationEventEffect_ApplyStatus applyStatus && statusDb != null &&
                             !StaticString.IsNullOrEmpty(applyStatus.StatusDefinition.ElementName) &&
                             statusDb.TryGetValue(applyStatus.StatusDefinition.ElementName, out StatusDefinition stDef) &&
                             stDef != null)
                    {
                        AppendFilteredDescriptorLines(stDef.Descriptor.ElementName, descEvalDb, lines);
                        CivicChoiceNativeEffects.AppendCostModifierLines(stDef.CostModifier.ElementName, costEvalDb, lines);
                    }
                }

                AppendNarrativeLines(row, lines);
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Fail-closed.
            }
        }

        private static void AppendFilteredDescriptorLines(
            StaticString descriptorKey,
            IDatabase<DescriptorEvaluation> descEvalDb,
            List<string> target)
        {
            if (StaticString.IsNullOrEmpty(descriptorKey)) return;

            if (descEvalDb != null && descEvalDb.TryGetValue(descriptorKey, out DescriptorEvaluation eval) &&
                eval != null && eval.PropertyEffectEvaluations != null && eval.PropertyEffectEvaluations.Length > 0)
            {
                for (int i = 0; i < eval.PropertyEffectEvaluations.Length; i++)
                {
                    PropertyEffectEvaluation pe = eval.PropertyEffectEvaluations[i];
                    string targetProp = pe.TargetPropertyName.ToString();
                    if (IsInternalUnitLeaderPriorityProperty(targetProp)) continue;
                    string line = MatchRulesExtractor.CleanRichText(pe.TranslationCache);
                    if (string.IsNullOrEmpty(line))
                    {
                        if (IsInternalEngineBookkeepingProperty(targetProp)) continue;
                        if (pe.IsRPNFormula) continue;
                        line = MatchRulesExtractor.FormatPropertyEffectEvaluationFallbackClean(pe);
                        if (IsFilteredEngineBookkeepingFallbackLine(line)) continue;
                    }
                    if (!string.IsNullOrWhiteSpace(line) && !ContainsUnresolvedPlaceholder(line))
                        CivicChoiceNativeEffects.AddUnique(target, line);
                }
                return;
            }

            if (HasOnlyInternalLeaderPriorityEffects(descriptorKey)) return;

            List<string> fallbackLines = MatchRulesExtractor.DecompileDescriptorFallbackLines(descriptorKey.ToString());
            for (int i = 0; i < fallbackLines.Count; i++)
            {
                string line = fallbackLines[i];
                if (string.IsNullOrWhiteSpace(line) || ContainsUnresolvedPlaceholder(line) ||
                    IsFilteredEngineBookkeepingFallbackLine(line)) continue;
                CivicChoiceNativeEffects.AddUnique(target, line);
            }
        }
    }
}
