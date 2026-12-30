using System.Collections.Generic;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Framework.Simulation.Description;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Simulation;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    internal static partial class DefinitionInspector
    {
        private static void BuildResourceOperations(PrepareResult result, LuxuryResourceDefinition definition)
        {
            DefinitionResponse.AddWarning(result.Warnings, DefinitionInspectionCodes.WarningCodeDescriptorLevelOnly);
            DefinitionResponse.AddWarning(result.Warnings,
                "ResourcePerCopyScaledEffectsUnavailable: the engine resource effect evaluator is bound to the LOCAL " +
                "empire (unfair for other viewers), so only descriptor-level luxury effects are exposed.");

            IDatabase<Descriptor> descDb = Databases.GetDatabase<Descriptor>(false);
            if (descDb != null && definition.DescriptorReferences != null && definition.DescriptorReferences.Length > 0)
            {
                var flatRefs = new List<DatatableElementReference>();
                var scaledRefs = new List<DatatableElementReference>();
                for (int i = 0; i < definition.DescriptorReferences.Length; i++)
                {
                    DatatableElementReference dRef = definition.DescriptorReferences[i];
                    StaticString elName = dRef.ElementName;
                    if (StaticString.IsNullOrEmpty(elName)) continue;
                    if (descDb.TryGetValue(elName, out Descriptor desc) && desc != null &&
                        desc.Category == SimulationEvaluatorHelper.Category.ResourceFirstAccess)
                        flatRefs.Add(dRef);
                    else
                        scaledRefs.Add(dRef);
                }
                if (flatRefs.Count > 0)
                {
                    PreparedGroup flatGroup = AddGroup(result, "FirstAccess",
                        "Luxury resource effects (first access / flat, non-stacking)",
                        "GetUnlockEmpireBonusEffects(resource.DescriptorReferences[ResourceFirstAccess])");
                    AddDescriptorOperations(result, flatGroup, flatRefs.ToArray());
                }
                if (scaledRefs.Count > 0)
                {
                    PreparedGroup scaledGroup = AddGroup(result, "PerCopy",
                        "Luxury resource effects (per copy / scaled)",
                        "GetUnlockEmpireBonusEffects(resource.DescriptorReferences[PerCopy])");
                    AddDescriptorOperations(result, scaledGroup, scaledRefs.ToArray());
                }
                if (flatRefs.Count == 0 && scaledRefs.Count == 0)
                {
                    PreparedGroup group = AddGroup(result, "DescriptorReferences", "Luxury resource effects (descriptors)",
                        "GetUnlockEmpireBonusEffects(resource.DescriptorReferences)");
                    AddDescriptorOperations(result, group, definition.DescriptorReferences);
                }
            }
            else
            {
                PreparedGroup group = AddGroup(result, "DescriptorReferences", "Luxury resource effects (descriptors)",
                    "GetUnlockEmpireBonusEffects(resource.DescriptorReferences)");
                AddDescriptorOperations(result, group, definition.DescriptorReferences);
            }

            PreparedGroup wondrousGroup = AddGroup(result, "WondrousDescriptorReferences",
                "Wondrous owner effects (descriptors)",
                "GetUnlockEmpireBonusEffects(resource.WondrousDescriptorReferences)");
            AddDescriptorOperations(result, wondrousGroup, definition.WondrousDescriptorReferences);
        }

        private static void BuildTenetOperations(PrepareResult result, TenetDefinition definition)
        {
            string stateSource = "GetUnlockEmpireBonusEffects(descriptor refs) + GetCostModifierAsyncOperation(cost modifier refs)";
            if (DefinitionDatabaseResolver.HasAnyReference(definition.StateReligionDescriptorReferences) ||
                DefinitionDatabaseResolver.HasAnyReference(definition.StateReligionCostModifierReferences))
            {
                PreparedGroup group = AddGroup(result, "StateReligion", "Effects (state religion)", stateSource);
                AddDescriptorOperations(result, group, definition.StateReligionDescriptorReferences);
                AddCostModifierOperations(result, group, definition.StateReligionCostModifierReferences);
            }
            if (DefinitionDatabaseResolver.HasAnyReference(definition.LocalReligionDescriptorReferences) ||
                DefinitionDatabaseResolver.HasAnyReference(definition.LocalReligionCostModifierReferences))
            {
                PreparedGroup group = AddGroup(result, "LocalReligion", "Effects (local religion)", stateSource);
                AddDescriptorOperations(result, group, definition.LocalReligionDescriptorReferences);
                AddCostModifierOperations(result, group, definition.LocalReligionCostModifierReferences);
            }
        }

        private static void AddFactionTraitGroups(PrepareResult result, string context, string labelPrefix, FactionTrait[] traits, int empireIndex)
        {
            if (traits == null) return;
            for (int i = 0; i < traits.Length; i++)
            {
                FactionTrait trait = traits[i];
                if (!DefinitionDatabaseResolver.VisibleFactionTrait(trait)) continue;
                string name = DefinitionDatabaseResolver.GetElementName(trait, string.Empty);
                string localized = DefinitionDatabaseResolver.LocalizeDefinitionName(name);
                PreparedGroup group = AddGroup(result, context,
                    labelPrefix + ": " + (string.IsNullOrEmpty(localized) ? name : localized) + " (" + name + ")",
                    "GetSimulationEventEffectsEvaluation(trait.SimulationEventEffects, viewer)");
                AddSimulationEventOperation(result, group, trait.SimulationEventEffects, empireIndex);
            }
        }

        private static void PopulateSocietyPrepareResult(PrepareResult result, ResolvedSocietyDefinition resolved, int empireIndex)
        {
            result.ResolvedDefinitionName = resolved.ResolvedName;
            result.LocalizedName = resolved.LocalizedName;
            result.ChoiceName = resolved.ChoiceName;
            DefinitionResponse.AppendWarnings(result.Warnings, resolved.Warnings);
            result.Cacheable = false;
            BuildSocietyOperations(result, resolved, empireIndex);
        }

        private static AssembledResult Assemble(PrepareResult prepare)
        {
            var assembled = new AssembledResult();
            DefinitionResponse.AppendWarnings(assembled.Warnings, prepare.Warnings);
            // B-H7: unconditional lines stay in the base group; each engine condition becomes its own group with header+index.
            var conditionGroups = new List<DefinitionEffectGroupDto>();
            for (int g = 0; g < prepare.Groups.Count; g++)
            {
                DefinitionEffectGroupDto baseGroup = BuildBaseGroup(prepare.Groups[g], conditionGroups);
                if (HasGroupContent(baseGroup))
                    assembled.Groups.Add(baseGroup);
            }
            assembled.Groups.AddRange(conditionGroups);
            for (int p = 0; p < prepare.PrecomputedGroups.Count; p++)
                assembled.Groups.Add(prepare.PrecomputedGroups[p]);
            if (DefinitionResponse.CountTotalLines(assembled.Groups) <= 0)
                DefinitionResponse.AddWarning(assembled.Warnings, DefinitionInspectionCodes.WarningCodeEmptyEffects);
            return assembled;
        }
    }
}
