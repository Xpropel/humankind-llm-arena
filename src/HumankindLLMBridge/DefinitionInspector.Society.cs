using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Framework.Simulation.Description;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Data.Simulation.Prerequisites;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindLLMBridge
{
    internal static partial class DefinitionInspector
    {
        private const string SocietyTypeIdeology = DefinitionInspectionCodes.DefinitionTypeIdeology;
        private const string SocietyTypeIdeologySection = DefinitionInspectionCodes.DefinitionTypeIdeologySection;
        private const string SocietyTypeDiplomacy = DefinitionInspectionCodes.DefinitionTypeDiplomacy;
        private const string SocietyTypeDiplomaticAbility = DefinitionInspectionCodes.DefinitionTypeDiplomaticAbility;
        private const string SocietyTypeAgreement = DefinitionInspectionCodes.DefinitionTypeAgreement;
        private const string InlineEffectLinePrefix = "\x1FEffect:";

        private static readonly Type DiploAbilityHelperType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DiplomaticAbilityHelper");
        private static readonly FieldInfo FiDiploAbilityFlagToCheck = DiploAbilityHelperType != null ? AccessTools.Field(DiploAbilityHelperType, "FlagToCheck") : null;

        private static readonly MethodInfo MiSocietyEffectTranslatorPair = AccessTools.Method(
            typeof(EffectTranslator), "Translate",
            new[] { typeof(PropertyEffectEvaluation).MakeByRefType(), typeof(EffectPathEvaluation).MakeByRefType() });

        private static readonly MethodInfo MiSocietyEffectTranslatorSingle = AccessTools.Method(
            typeof(EffectTranslator), "Translate",
            new[] { typeof(PropertyEffectEvaluation).MakeByRefType() });

        private static readonly MethodInfo MiSocietyDlcIsValid = ResolveSocietyDlcValidator();

        private static MethodInfo ResolveSocietyDlcValidator()
        {
            try
            {
                Type h = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DownloadableContentHelper");
                return h != null ? AccessTools.Method(h, "IsValid", new[] { typeof(DownloadableContentPrerequisite).MakeByRefType() }) : null;
            }
            catch { CaptureDiagnostics.Unavailable(); return null; }
        }

        private static bool IsSocietyDlcActive(DownloadableContentPrerequisite prerequisite)
        {
            // Missing or failing native validation is unknown, never proof that a
            // DLC-gated society effect is active. Suppress it until the game helper
            // gives an explicit answer.
            if (MiSocietyDlcIsValid == null) return false;
            try { return MiSocietyDlcIsValid.Invoke(null, new object[] { prerequisite }) is bool valid && valid; }
            catch { CaptureDiagnostics.Unavailable(); return false; }
        }

        private sealed class SocietyGroupBlueprint
        {
            internal string Context = string.Empty;
            internal string Label = string.Empty;
            internal string EngineSource = string.Empty;
            internal SimulationEventEffect[] SimulationEffects;
            internal DatatableElementReference[] DescriptorReferences;
            internal readonly List<string> DescriptorNames = new List<string>();
            internal readonly List<string> SimpleLines = new List<string>();
            internal readonly List<string> Requirements = new List<string>();
            internal readonly List<string> Notes = new List<string>();
        }

        private sealed class ResolvedSocietyDefinition
        {
            internal string ResolvedName = string.Empty;
            internal string LocalizedName = string.Empty;
            internal string ChoiceName = string.Empty;
            internal bool HasViewerScopedEffects;
            internal readonly List<SocietyGroupBlueprint> Groups = new List<SocietyGroupBlueprint>();
            internal readonly List<string> Warnings = new List<string>();
        }

        private static bool IsSocietyDefinitionType(string canonicalType) =>
            canonicalType == SocietyTypeIdeology ||
            canonicalType == SocietyTypeIdeologySection ||
            canonicalType == SocietyTypeDiplomacy ||
            canonicalType == SocietyTypeDiplomaticAbility ||
            canonicalType == SocietyTypeAgreement;

        private static bool TryResolveSocietyDefinition(
            string canonicalType,
            string definitionName,
            string choiceName,
            out ResolvedSocietyDefinition resolved,
            out string failureReason,
            out string failureMessage)
        {
            resolved = null;
            failureReason = string.Empty;
            failureMessage = string.Empty;

            switch (canonicalType)
            {
                case SocietyTypeIdeology:
                    return TryResolveIdeology(definitionName, choiceName, out resolved, out failureReason, out failureMessage);
                case SocietyTypeIdeologySection:
                    return TryResolveIdeologySection(definitionName, choiceName, out resolved, out failureReason, out failureMessage);
                case SocietyTypeDiplomacy:
                    return TryResolveDiplomacy(definitionName, out resolved, out failureReason, out failureMessage);
                case SocietyTypeDiplomaticAbility:
                case SocietyTypeAgreement:
                    return TryResolveAgreementOrAbility(canonicalType, definitionName, choiceName, out resolved, out failureReason, out failureMessage);
                default:
                    failureReason = DefinitionInspectionCodes.FailureReasonUnknownDefinitionType;
                    failureMessage = "Unknown society/diplomacy definition type '" + canonicalType + "'.";
                    return false;
            }
        }

        private static bool TryResolveIdeology(
            string definitionName, string choiceName,
            out ResolvedSocietyDefinition resolved, out string failureReason, out string failureMessage)
        {
            resolved = null;
            failureReason = string.Empty;
            failureMessage = string.Empty;

            IdeologicalAxisDefinition axis = FindInDatabase<IdeologicalAxisDefinition>(definitionName);
            if (axis != null)
            {
                string axisName = DefinitionDatabaseResolver.GetElementName(axis, definitionName);
                string trimmedChoice = (choiceName ?? string.Empty).Trim();
                var res = new ResolvedSocietyDefinition
                {
                    ResolvedName = axisName,
                    LocalizedName = DefinitionDatabaseResolver.LocalizeDefinitionName(axisName),
                    ChoiceName = trimmedChoice
                };
                if (!AppendAxisOrientationBlueprints(res, axis, trimmedChoice, -1))
                {
                    failureReason = DefinitionInspectionCodes.FailureReasonChoiceNotFound;
                    failureMessage = "No orientation or section '" + trimmedChoice + "' found on IdeologicalAxisDefinition '" + axisName + "'.";
                    return false;
                }
                resolved = res;
                return true;
            }

            IdeologicalCombinationDefinition combo = FindInDatabase<IdeologicalCombinationDefinition>(definitionName);
            if (combo != null)
            {
                string comboName = DefinitionDatabaseResolver.GetElementName(combo, definitionName);
                var res = new ResolvedSocietyDefinition
                {
                    ResolvedName = comboName,
                    LocalizedName = DefinitionDatabaseResolver.LocalizeDefinitionName(comboName)
                };
                var bp = new SocietyGroupBlueprint
                {
                    Context = "IdeologicalCombination",
                    Label = "Ideological combination: " + comboName,
                    EngineSource = "Databases.GetDatabase<IdeologicalCombinationDefinition>()"
                };
                if (combo.Orientations != null && combo.Orientations.Length > 0)
                {
                    var parts = new List<string>();
                    for (int i = 0; i < combo.Orientations.Length; i++)
                    {
                        if (!StaticString.IsNullOrEmpty(combo.Orientations[i]))
                            parts.Add(combo.Orientations[i].ToString());
                    }
                    if (parts.Count > 0) bp.Notes.Add("Orientations: " + string.Join(", ", parts.ToArray()));
                }
                Descriptor comboDesc = FindInDatabase<Descriptor>(comboName);
                if (comboDesc != null)
                {
                    bp.EngineSource = "GetUnlockEmpireBonusEffects(Descriptor:" + comboName + ")";
                    bp.DescriptorNames.Add(DefinitionDatabaseResolver.GetElementName(comboDesc, comboName));
                }
                res.Groups.Add(bp);
                resolved = res;
                return true;
            }

            return TryResolveDirectDescriptor(SocietyTypeIdeology, definitionName, out resolved, out failureReason, out failureMessage);
        }

        private static bool TryResolveIdeologySection(
            string definitionName, string choiceName,
            out ResolvedSocietyDefinition resolved, out string failureReason, out string failureMessage)
        {
            resolved = null;
            failureReason = string.Empty;
            failureMessage = string.Empty;

            string axisLookup = definitionName;
            string orientationFilter = (choiceName ?? string.Empty).Trim();
            int sectionIndexFilter = -1;

            if (axisLookup.IndexOf(':') >= 0)
            {
                string[] parts = axisLookup.Split(':');
                axisLookup = parts[0].Trim();
                if (parts.Length >= 2 && orientationFilter.Length == 0)
                    orientationFilter = parts[1].Trim();
                if (parts.Length >= 3 && int.TryParse(parts[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedIdx))
                    sectionIndexFilter = parsedIdx;
            }
            if (orientationFilter.IndexOf(':') >= 0)
            {
                string[] cParts = orientationFilter.Split(':');
                orientationFilter = cParts[0].Trim();
                if (cParts.Length >= 2 && int.TryParse(cParts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedIdx))
                    sectionIndexFilter = parsedIdx;
            }
            else if (sectionIndexFilter < 0 && orientationFilter.Length > 0 &&
                     int.TryParse(orientationFilter, NumberStyles.Integer, CultureInfo.InvariantCulture, out int directIdx))
            {
                sectionIndexFilter = directIdx;
                orientationFilter = string.Empty;
            }

            IdeologicalAxisDefinition axis = FindInDatabase<IdeologicalAxisDefinition>(axisLookup);
            if (axis == null)
            {
                failureReason = DefinitionInspectionCodes.FailureReasonDefinitionNotFound;
                failureMessage = "No IdeologicalAxisDefinition '" + axisLookup + "' was found in the loaded game databases.";
                return false;
            }

            string axisName = DefinitionDatabaseResolver.GetElementName(axis, axisLookup);
            var res = new ResolvedSocietyDefinition
            {
                ResolvedName = axisName,
                LocalizedName = DefinitionDatabaseResolver.LocalizeDefinitionName(axisName),
                ChoiceName = (choiceName ?? string.Empty).Trim()
            };
            if (!AppendAxisOrientationBlueprints(res, axis, orientationFilter, sectionIndexFilter))
            {
                failureReason = DefinitionInspectionCodes.FailureReasonChoiceNotFound;
                failureMessage = "No matching ideology section found on axis '" + axisName + "' for choice '" + choiceName + "'.";
                return false;
            }
            resolved = res;
            return true;
        }

        private static bool AppendAxisOrientationBlueprints(
            ResolvedSocietyDefinition res, IdeologicalAxisDefinition axis, string orientationFilter, int sectionIndexFilter)
        {
            if (axis?.Orientations == null || axis.Orientations.Length == 0)
                return false;

            int matched = 0;
            for (int o = 0; o < axis.Orientations.Length; o++)
            {
                IdeologicalOrientationDefinition orient = axis.Orientations[o];
                if (orient == null) continue;
                string oName = !StaticString.IsNullOrEmpty(orient.Name)
                    ? orient.Name.ToString()
                    : (orient.SerializableName ?? ("Orientation_" + o.ToString(CultureInfo.InvariantCulture)));
                if (orientationFilter.Length > 0 &&
                    !string.Equals(oName, orientationFilter, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(orient.SerializableName ?? string.Empty, orientationFilter, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (orient.Sections == null || orient.Sections.Length == 0)
                    continue;

                for (int s = 0; s < orient.Sections.Length; s++)
                {
                    if (sectionIndexFilter >= 0 && s != sectionIndexFilter) continue;
                    IdeologicalSectionDefinition sec = orient.Sections[s];
                    if (sec == null) continue;
                    matched++;

                    var directLines = new List<string>();
                    var descriptorNames = new List<string>();
                    var unhandledEffects = new List<SimulationEventEffect>();
                    CollectIdeologySectionEffects(sec.Effects, descriptorNames, directLines, unhandledEffects);

                    var bp = new SocietyGroupBlueprint
                    {
                        Context = oName + ":Section" + s.ToString(CultureInfo.InvariantCulture),
                        Label = "Ideology section: " + oName + " [" + sec.MinValue.ToString(CultureInfo.InvariantCulture) + ".." +
                                sec.MaxValue.ToString(CultureInfo.InvariantCulture) + "]",
                        EngineSource = unhandledEffects.Count == 0
                            ? "Databases.GetDatabase<DescriptorEvaluation>(false)"
                            : "Databases.GetDatabase<DescriptorEvaluation>(false) + GetSimulationEventEffectsEvaluation(ideologySection.Effects, viewer)",
                        SimulationEffects = unhandledEffects.Count > 0 ? unhandledEffects.ToArray() : null
                    };
                    for (int l = 0; l < directLines.Count; l++)
                        bp.Notes.Add(InlineEffectLinePrefix + directLines[l]);
                    bp.Notes.Add("AxisRange=[" + axis.MinValue.ToString(CultureInfo.InvariantCulture) + ".." +
                        axis.MaxValue.ToString(CultureInfo.InvariantCulture) + "], SectionRange=[" +
                        sec.MinValue.ToString(CultureInfo.InvariantCulture) + ".." +
                        sec.MaxValue.ToString(CultureInfo.InvariantCulture) + "]");
                    if (descriptorNames.Count > 0)
                        bp.Notes.Add("Descriptors: " + string.Join(", ", descriptorNames.ToArray()));
                    if (unhandledEffects.Count > 0)
                        res.HasViewerScopedEffects = true;
                    res.Groups.Add(bp);
                }
            }
            return matched > 0;
        }

        private static void CollectIdeologySectionEffects(
            SimulationEventEffect[] effects, List<string> descriptorNames, List<string> evaluatedLines, List<SimulationEventEffect> unhandledEffects)
        {
            if (effects == null || effects.Length == 0) return;
            for (int i = 0; i < effects.Length; i++)
            {
                SimulationEventEffect eff = effects[i];
                if (eff == null || eff.Hidden || !IsSocietyDlcActive(eff.DlcPrerequisite)) continue;
                if (!string.IsNullOrEmpty(eff.SimulationEffectDescriptionOverride))
                {
                    string overrideLine = MatchRulesExtractor.CleanRichText(eff.SimulationEffectDescriptionOverride);
                    if (!string.IsNullOrEmpty(overrideLine)) { DefinitionResponse.AddUnique(evaluatedLines, overrideLine); continue; }
                }

                string descName = null;
                if (eff is SimulationEventEffect_ApplyDescriptor ad && !StaticString.IsNullOrEmpty(ad.Descriptor.ElementName))
                    descName = ad.Descriptor.ElementName.ToString();
                else if (eff is SimulationEventEffect_ApplyDiplomaticDescriptor add && !StaticString.IsNullOrEmpty(add.Descriptor.ElementName))
                    descName = add.Descriptor.ElementName.ToString();

                if (!string.IsNullOrEmpty(descName))
                {
                    DefinitionResponse.AddUnique(descriptorNames, descName);
                    var lines = EvaluateSocietyDescriptorLines(descName);
                    if (lines.Count > 0)
                        for (int l = 0; l < lines.Count; l++) DefinitionResponse.AddUnique(evaluatedLines, lines[l]);
                    else
                        unhandledEffects.Add(eff);
                    continue;
                }
                unhandledEffects.Add(eff);
            }
        }

        private static List<string> EvaluateSocietyDescriptorLines(string descriptorName)
        {
            var lines = new List<string>();
            if (string.IsNullOrEmpty(descriptorName)) return lines;
            var key = new StaticString(descriptorName);
            IDatabase<DescriptorEvaluation> evalDb = Databases.GetDatabase<DescriptorEvaluation>(false);
            if (evalDb != null && evalDb.TryGetValue(key, out DescriptorEvaluation eval) && eval?.PropertyEffectEvaluations != null)
            {
                for (int i = 0; i < eval.PropertyEffectEvaluations.Length; i++)
                {
                    PropertyEffectEvaluation pe = eval.PropertyEffectEvaluations[i];
                    string line = MatchRulesExtractor.CleanRichText(pe.TranslationCache);
                    if (string.IsNullOrEmpty(line) && !pe.IsRPNFormula)
                    {
                        if (MiSocietyEffectTranslatorPair != null && eval.EffectPathEvaluations != null &&
                            pe.EffectIndex >= 0 && pe.EffectIndex < eval.EffectPathEvaluations.Length)
                        {
                            try { line = MatchRulesExtractor.CleanRichText(MiSocietyEffectTranslatorPair.Invoke(null, new object[] { pe, eval.EffectPathEvaluations[pe.EffectIndex] }) as string); }
                            catch { CaptureDiagnostics.Unavailable(); }
                        }
                        if (string.IsNullOrEmpty(line) && MiSocietyEffectTranslatorSingle != null)
                        {
                            try { line = MatchRulesExtractor.CleanRichText(MiSocietyEffectTranslatorSingle.Invoke(null, new object[] { pe }) as string); }
                            catch { CaptureDiagnostics.Unavailable(); }
                        }
                    }
                    if (string.IsNullOrEmpty(line)) line = MatchRulesExtractor.FormatPropertyEffectEvaluationFallbackClean(pe);
                    if (!string.IsNullOrEmpty(line)) DefinitionResponse.AddUnique(lines, line);
                }
            }
            if (lines.Count == 0)
            {
                foreach (string fb in MatchRulesExtractor.DecompileDescriptorFallbackLines(descriptorName))
                    DefinitionResponse.AddUnique(lines, fb);
            }
            return lines;
        }

        private static bool TryResolveDiplomacy(
            string definitionName,
            out ResolvedSocietyDefinition resolved, out string failureReason, out string failureMessage)
        {
            if (TryResolveDiplomacyDatabaseElements(definitionName, out resolved))
            {
                failureReason = string.Empty;
                failureMessage = string.Empty;
                return true;
            }
            return TryResolveDirectDescriptor(SocietyTypeDiplomacy, definitionName, out resolved, out failureReason, out failureMessage);
        }

        private static bool TryResolveAgreementOrAbility(
            string canonicalType, string definitionName, string choiceName,
            out ResolvedSocietyDefinition resolved, out string failureReason, out string failureMessage)
        {
            resolved = null;
            failureReason = string.Empty;
            failureMessage = string.Empty;

            // 1. Dynamic agreement / diplomatic-ability resolution via DiplomaticAgreementHelper + DiplomaticAbilityHelper.FlagToCheck + DiplomaticAbilityUIMapper.
            if (TryResolveAgreementDescriptorsDynamic(definitionName, choiceName,
                    out List<string> mappedDescs, out DiplomaticAbility resolvedMask, out string pairLabel))
            {
                var res = new ResolvedSocietyDefinition
                {
                    ResolvedName = definitionName,
                    LocalizedName = DefinitionDatabaseResolver.LocalizeDefinitionName(definitionName),
                    ChoiceName = (choiceName ?? string.Empty).Trim()
                };
                var bp = new SocietyGroupBlueprint
                {
                    Context = "DiplomaticAbility",
                    Label = "Agreement / Diplomatic ability: " + pairLabel,
                    EngineSource = mappedDescs.Count > 0
                        ? "DiplomaticAgreementHelper.GetAbilityFor + DiplomaticAbilityHelper.FlagToCheck + GetUnlockEmpireBonusEffects"
                        : "DiplomaticAgreementHelper.GetAbilityFor + DiplomaticAbilityUIMapper"
                };
                for (int i = 0; i < mappedDescs.Count; i++)
                    bp.DescriptorNames.Add(mappedDescs[i]);
                AppendDiplomaticAbilityFacetLines(resolvedMask, bp.SimpleLines, bp.Notes);
                if (mappedDescs.Count == 0 && bp.SimpleLines.Count == 0)
                {
                    bp.Notes.Add("DiplomaticAbilityFlags=" + NativeFlags.Describe(resolvedMask));
                    DefinitionResponse.AddWarning(res.Warnings, DefinitionInspectionCodes.WarningCodeEmptyEffects);
                }
                res.Groups.Add(bp);
                resolved = res;
                return true;
            }

            // 2. Direct descriptor match (exact name or Effect_EmbassyBonus_<name> / Effect_DiplomaticAbility_<name>).
            Descriptor direct = FindInDatabase<Descriptor>(definitionName) ??
                                FindInDatabase<Descriptor>("Effect_EmbassyBonus_" + definitionName) ??
                                FindInDatabase<Descriptor>("Effect_DiplomaticAbility_" + definitionName);
            if (direct != null)
            {
                string exactDesc = DefinitionDatabaseResolver.GetElementName(direct, definitionName);
                var res = new ResolvedSocietyDefinition
                {
                    ResolvedName = exactDesc,
                    LocalizedName = DefinitionDatabaseResolver.LocalizeDefinitionName(exactDesc),
                    ChoiceName = (choiceName ?? string.Empty).Trim()
                };
                var bp = new SocietyGroupBlueprint
                {
                    Context = "Descriptor",
                    Label = "Descriptor: " + exactDesc,
                    EngineSource = "GetUnlockEmpireBonusEffects(" + exactDesc + ")"
                };
                bp.DescriptorNames.Add(exactDesc);
                res.Groups.Add(bp);
                resolved = res;
                return true;
            }

            // 3. Diplomacy database records (DiplomaticBadgeDefinition / CulturalProximityDefinition / MinorPatronageTreaty).
            if (TryResolveDiplomacyDatabaseElements(definitionName, out resolved))
                return true;

            failureReason = DefinitionInspectionCodes.FailureReasonDefinitionNotFound;
            failureMessage = "No " + canonicalType + " definition or descriptor '" + definitionName + "' was found in the loaded game databases.";
            return false;
        }

        private static bool TryResolveDiplomacyDatabaseElements(string definitionName, out ResolvedSocietyDefinition resolved)
        {
            resolved = null;

            DiplomaticBadgeDefinition badge = FindInDatabase<DiplomaticBadgeDefinition>(definitionName);
            if (badge != null)
            {
                string name = DefinitionDatabaseResolver.GetElementName(badge, definitionName);
                var res = new ResolvedSocietyDefinition
                {
                    ResolvedName = name,
                    LocalizedName = DefinitionDatabaseResolver.LocalizeDefinitionName(name)
                };
                var bp = new SocietyGroupBlueprint
                {
                    Context = "DiplomaticBadge",
                    Label = "Diplomatic badge (" + badge.BadgeType + ")",
                    EngineSource = "GetUnlockEmpireBonusEffects(badge.DescriptorReferencesByLevel)",
                    DescriptorReferences = badge.DescriptorReferencesByLevel
                };
                bp.Notes.Add("BadgeType=" + badge.BadgeType);
                res.Groups.Add(bp);
                resolved = res;
                return true;
            }

            CulturalProximityDefinition prox = FindInDatabase<CulturalProximityDefinition>(definitionName);
            if (prox != null)
            {
                string name = DefinitionDatabaseResolver.GetElementName(prox, definitionName);
                var res = new ResolvedSocietyDefinition
                {
                    ResolvedName = name,
                    LocalizedName = DefinitionDatabaseResolver.LocalizeDefinitionName(name)
                };
                if (DefinitionDatabaseResolver.HasAnyReference(prox.AmbassyDescriptorReferences))
                {
                    res.Groups.Add(new SocietyGroupBlueprint
                    {
                        Context = "EmbassyDescriptors",
                        Label = "Cultural proximity embassy effects",
                        EngineSource = "GetUnlockEmpireBonusEffects(prox.AmbassyDescriptorReferences)",
                        DescriptorReferences = prox.AmbassyDescriptorReferences
                    });
                }
                if (DefinitionDatabaseResolver.HasAnyReference(prox.TerritoryDescriptorReferences))
                {
                    res.Groups.Add(new SocietyGroupBlueprint
                    {
                        Context = "TerritoryDescriptors",
                        Label = "Cultural proximity territory effects",
                        EngineSource = "GetUnlockEmpireBonusEffects(prox.TerritoryDescriptorReferences)",
                        DescriptorReferences = prox.TerritoryDescriptorReferences
                    });
                }
                if (res.Groups.Count == 0)
                {
                    var noteBp = new SocietyGroupBlueprint
                    {
                        Context = "CulturalProximity",
                        Label = "Cultural proximity: " + name,
                        EngineSource = "Databases.GetDatabase<CulturalProximityDefinition>(false)"
                    };
                    noteBp.Notes.Add("Range=[" + prox.RangeMin.ToString(CultureInfo.InvariantCulture) + ".." +
                        prox.RangeMax.ToString(CultureInfo.InvariantCulture) + "]");
                    res.Groups.Add(noteBp);
                }
                resolved = res;
                return true;
            }

            MinorPatronageTreaty treaty = FindInDatabase<MinorPatronageTreaty>(definitionName);
            if (treaty != null)
            {
                string name = DefinitionDatabaseResolver.GetElementName(treaty, definitionName);
                var res = new ResolvedSocietyDefinition
                {
                    ResolvedName = name,
                    LocalizedName = DefinitionDatabaseResolver.LocalizeDefinitionName(name)
                };
                var bp = new SocietyGroupBlueprint
                {
                    Context = "MinorPatronageTreaty",
                    Label = "Minor patronage treaty: " + treaty.Treaty,
                    EngineSource = "GetUnlockEmpireBonusEffects(minorTreaty.Descriptor)",
                    DescriptorReferences = new[] { treaty.Descriptor }
                };
                bp.Notes.Add("Treaty=" + treaty.Treaty + ", Permission=" + treaty.Permission);
                res.Groups.Add(bp);
                resolved = res;
                return true;
            }

            RevolutionDefinition rev = FindInDatabase<RevolutionDefinition>(definitionName);
            if (rev != null)
            {
                string name = DefinitionDatabaseResolver.GetElementName(rev, definitionName);
                var res = new ResolvedSocietyDefinition
                {
                    ResolvedName = name,
                    LocalizedName = DefinitionDatabaseResolver.LocalizeDefinitionName(name)
                };
                var bp = new SocietyGroupBlueprint
                {
                    Context = "Revolution",
                    Label = "Revolution effects: " + name,
                    EngineSource = "GetUnlockEmpireBonusEffects(revolution.Descriptors)",
                    DescriptorReferences = new[] { rev.RevolutionEffectDescriptor, rev.PostRevolutionDescriptor }
                };
                bp.Notes.Add("PointThreshold=" + rev.RevolutionPointThreshold.ToString(CultureInfo.InvariantCulture) +
                    ", Duration=" + rev.RevolutionDuration.ToString(CultureInfo.InvariantCulture) +
                    ", PostDuration=" + rev.PostRevolutionDuration.ToString(CultureInfo.InvariantCulture));
                res.Groups.Add(bp);
                resolved = res;
                return true;
            }

            return false;
        }

        private static bool TryResolveDirectDescriptor(
            string canonicalType, string definitionName,
            out ResolvedSocietyDefinition resolved, out string failureReason, out string failureMessage)
        {
            resolved = null;
            Descriptor desc = FindInDatabase<Descriptor>(definitionName);
            if (desc == null)
            {
                failureReason = DefinitionInspectionCodes.FailureReasonDefinitionNotFound;
                failureMessage = "No " + canonicalType + " definition or Descriptor '" + definitionName + "' was found in the loaded game databases.";
                return false;
            }
            string exactName = DefinitionDatabaseResolver.GetElementName(desc, definitionName);
            var res = new ResolvedSocietyDefinition
            {
                ResolvedName = exactName,
                LocalizedName = DefinitionDatabaseResolver.LocalizeDefinitionName(exactName)
            };
            var bp = new SocietyGroupBlueprint
            {
                Context = "Descriptor",
                Label = "Descriptor: " + exactName,
                EngineSource = "GetUnlockEmpireBonusEffects(" + exactName + ")"
            };
            bp.DescriptorNames.Add(exactName);
            res.Groups.Add(bp);
            resolved = res;
            failureReason = string.Empty;
            failureMessage = string.Empty;
            return true;
        }

        private static bool TryResolveAgreementDescriptorsDynamic(
            string definitionName, string choiceName,
            out List<string> descriptorNames, out DiplomaticAbility resolvedMask, out string pairLabel)
        {
            descriptorNames = new List<string>();
            resolvedMask = DiplomaticAbility.None;
            pairLabel = null;

            string rawDef = (definitionName ?? string.Empty).Trim();
            string rawChoice = (choiceName ?? string.Empty).Trim();
            int? parsedChoiceLevel = int.TryParse(rawChoice, NumberStyles.None, CultureInfo.InvariantCulture, out int lv) ? (int?)lv : null;
            string cat = null;
            int? level = parsedChoiceLevel;
            string ability = rawDef;
            if (rawDef.IndexOf(':') >= 0)
            {
                string[] parts = rawDef.Split(':');
                if (parts.Length != 2 || rawChoice.Length>0) return false;
                cat = parts[0].Trim();
                ability = parts.Length >= 2 ? parts[1].Trim() : null;
                if (ability != null && int.TryParse(ability, NumberStyles.None, CultureInfo.InvariantCulture, out int lv2))
                { level = lv2; ability = null; }
            }
            else if (rawChoice.Length > 0 && !parsedChoiceLevel.HasValue)
            {
                cat = rawDef;
                ability = rawChoice;
            }
            else if (parsedChoiceLevel.HasValue)
            {
                cat = rawDef;
                ability = null;
            }

            bool matched = false;
            if (NativeExtrasChecks.TryResolveAgreementPair(NativeAgreementCatalog.Levels,cat, level, ability, out string cCat, out int rLv, out string lvName) &&
                Enum.TryParse<AgreementCategory>(cCat, true, out AgreementCategory agreementCategory))
            {
                try
                {
                    resolvedMask = DiplomaticAgreementHelper.GetAbilityFor(agreementCategory, rLv);
                    pairLabel = cCat + ":" + lvName;
                    matched = true;
                }
                catch { CaptureDiagnostics.Unavailable(); }
            }

            if (!matched && cat==null && rawChoice.Length==0)
            {
                string abCandidate = rawDef.StartsWith("DiplomaticAbility_", StringComparison.OrdinalIgnoreCase)
                    ? rawDef.Substring("DiplomaticAbility_".Length) : rawDef;
                if (Enum.TryParse<DiplomaticAbility>(abCandidate, true, out DiplomaticAbility directFlag) && directFlag != DiplomaticAbility.None &&
                    Enum.IsDefined(typeof(DiplomaticAbility),directFlag) &&
                    string.Equals(abCandidate,directFlag.ToString(),StringComparison.OrdinalIgnoreCase))
                {
                    resolvedMask = directFlag;
                    pairLabel = "DiplomaticAbility:" + directFlag;
                    matched = true;
                }
            }
            if (!matched) return false;

            try
            {
                if (FiDiploAbilityFlagToCheck?.GetValue(null) is Array abilityFlags)
                {
                    ulong maskBits = (ulong)resolvedMask;
                    for (int i = 0; i < abilityFlags.Length; i++)
                    {
                        object entry = abilityFlags.GetValue(i);
                        if (entry == null) continue;
                        Type et = entry.GetType();
                        object flagObj = AccessTools.Field(et, "Flag")?.GetValue(entry);
                        object descObj = AccessTools.Field(et, "DescriptorName")?.GetValue(entry);
                        if (!(flagObj is DiplomaticAbility entryFlag) || entryFlag == DiplomaticAbility.None) continue;
                        if (!(descObj is StaticString descSs) || StaticString.IsNullOrEmpty(descSs)) continue;
                        ulong entryBits = (ulong)entryFlag;
                        if ((maskBits & entryBits) != entryBits) continue;
                        Descriptor desc = FindInDatabase<Descriptor>(descSs.ToString());
                        if (desc != null)
                            DefinitionResponse.AddUnique(descriptorNames, DefinitionDatabaseResolver.GetElementName(desc, descSs.ToString()));
                    }
                }
            }
            catch { CaptureDiagnostics.Unavailable(); }
            return true;
        }

        private static T FindInDatabase<T>(string name) where T : class, IDatatableElement
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            IDatabase<T> db = Databases.GetDatabase<T>(false);
            if (db == null) return null;
            string trimmed = name.Trim();
            if (db.TryGetValue(new StaticString(trimmed), out T exact) && exact != null)
                return exact;
            foreach (T item in db)
            {
                if (item != null && !StaticString.IsNullOrEmpty(item.Name) &&
                    string.Equals(item.Name.ToString(), trimmed, StringComparison.OrdinalIgnoreCase))
                    return item;
            }
            return null;
        }

        // Shared non-mapper helpers moved from DefinitionInspector.cs to keep both files modular (<= 850 lines).
        private static bool TryParseEntityGuid(string raw, out ulong guid)
        {
            guid = 0UL;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string value = raw.Trim();
            if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                return ulong.TryParse(value.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out guid) && guid != 0UL;
            return ulong.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out guid) && guid != 0UL;
        }

        private static bool HasGroupContent(DefinitionEffectGroupDto group)
        {
            PromoteInlineEffectLines(group);
            return group.SimpleEffectLines.Count + group.EffectLines.Count + group.CostModifierLines.Count + group.Requirements.Count + group.Notes.Count > 0;
        }

        private static void PromoteInlineEffectLines(DefinitionEffectGroupDto group)
        {
            if (group == null || group.Notes == null || group.Notes.Count == 0) return;
            bool promoted = false;
            for (int i = group.Notes.Count - 1; i >= 0; i--)
            {
                string note = group.Notes[i];
                if (note != null && note.StartsWith(InlineEffectLinePrefix, StringComparison.Ordinal))
                    promoted = true;
            }
            if (!promoted) return;

            var remainingNotes = new List<string>(group.Notes.Count);
            for (int i = 0; i < group.Notes.Count; i++)
            {
                string note = group.Notes[i];
                if (note != null && note.StartsWith(InlineEffectLinePrefix, StringComparison.Ordinal))
                {
                    string line = note.Substring(InlineEffectLinePrefix.Length);
                    if (!string.IsNullOrEmpty(line))
                        DefinitionResponse.AddUnique(group.EffectLines, line);
                }
                else
                {
                    remainingNotes.Add(note);
                }
            }
            group.Notes = remainingNotes;
            group.TotalLines = group.SimpleEffectLines.Count + group.EffectLines.Count + group.CostModifierLines.Count;
        }

        private static bool IsCacheableResult(
            string canonicalType, DefinitionDatabaseResolver.ResolvedDefinition resolved, bool hasCityContext, bool hasArmyContext)
        {
            if (hasCityContext || hasArmyContext || resolved == null) return false;
            switch (canonicalType)
            {
                case DefinitionInspectionCodes.DefinitionTypeConstructible:
                    return !(resolved.Definition is ArtificialWonderDefinition);
                case DefinitionInspectionCodes.DefinitionTypeTenet:
                case DefinitionInspectionCodes.DefinitionTypeUnit:
                case DefinitionInspectionCodes.DefinitionTypeStatus:
                case DefinitionInspectionCodes.DefinitionTypeNaturalWonder:
                case DefinitionInspectionCodes.DefinitionTypeResource:
                    return true;
                default:
                    return false;
            }
        }

        private static string BuildVariant(string canonicalType, DefinitionDatabaseResolver.ResolvedDefinition resolved)
        {
            switch (canonicalType)
            {
                case DefinitionInspectionCodes.DefinitionTypeCivic:
                    return "choice:" + resolved.ChoiceName;
                case DefinitionInspectionCodes.DefinitionTypeStatus:
                    return "duration:" + (resolved.DurationTurns?.ToString(CultureInfo.InvariantCulture) ?? "missing") +
                           ":base:" + (resolved.BaseDurationTurns?.ToString(CultureInfo.InvariantCulture) ?? "missing") +
                           ":requested:" + (resolved.RequestedDurationTurns > 0 ? "1" : "0");
                default: return "static";
            }
        }

        private static void Fail(DefinitionInspectionDto dto, string reason, string message)
        {
            dto.Succeeded = false;
            dto.FailureReason = reason ?? string.Empty;
            dto.Message = message ?? string.Empty;
            dto.Source = SourceForFailure(reason);
            dto.CacheHit = false;
            dto.CacheStatus = string.Empty;
            dto.Groups = new List<DefinitionEffectGroupDto>();
            dto.Requirements = new List<string>();
            dto.Warnings = new List<string>();
            dto.SourceWarnings = new List<string>();
            dto.EffectiveDurationTurns = null;
            dto.GameSpeedMultiplier = null;
            dto.Truncated = false;
            dto.TotalLineCount = null;
        }

        private static string SourceForFailure(string reason)
        {
            switch (reason)
            {
                case DefinitionInspectionCodes.FailureReasonUnknownDefinitionType:
                case DefinitionInspectionCodes.FailureReasonUnsupportedDefinitionType:
                case DefinitionInspectionCodes.FailureReasonUnsupported:
                    return DefinitionInspectionCodes.SourceUnsupported;
                case DefinitionInspectionCodes.FailureReasonHumanizerOnly:
                    return DefinitionInspectionCodes.SourceHumanizer;
                default:
                    return string.Empty;
            }
        }
    }
}
