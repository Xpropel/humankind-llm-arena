using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Framework.Simulation.Description;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Data.Simulation.Costs;
using Amplitude.Mercury.Data.Simulation.Prerequisites;
using Amplitude.Mercury.Data.World;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.UI;
using HarmonyLib;
using HumankindArena.Contracts;
using UIMapper = Amplitude.UI.UIMapper;
using SimEditableProperty = Amplitude.Framework.Simulation.EditableProperty;
using Math = System.Math;

namespace HumankindLLMBridge
{
    internal static partial class DefinitionInspector
    {
        private static readonly Type ExtSandboxType = AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly Type ExtPollutionMgrType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.PollutionManager");
        private static readonly Type ExtWorldAtmosphereType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.WorldAtmosphere");
        private static readonly Type ExtDiploAncillaryType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DiplomaticAncillary");
        private static readonly Type ExtDiploGrievanceHelperType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DiplomaticGrievanceHelper");
        private static readonly Type ExtDiploConsulatHelperType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DiplomaticConsulatHelper");

        private static readonly FieldInfo FiExtPollutionMgr = ExtSandboxType != null ? AccessTools.Field(ExtSandboxType, "PollutionManager") : null;
        private static readonly FieldInfo FiExtPollutionDef = ExtPollutionMgrType != null ? AccessTools.Field(ExtPollutionMgrType, "PollutionDefinition") : null;
        private static readonly FieldInfo FiExtPollutionDisabled = ExtPollutionMgrType != null ? AccessTools.Field(ExtPollutionMgrType, "IsPollutionDisabled") : null;
        private static readonly FieldInfo FiExtWorldAtmosphere = ExtPollutionMgrType != null ? AccessTools.Field(ExtPollutionMgrType, "WorldAtmosphere") : null;
        private static readonly FieldInfo FiExtAtmoWorldSizeFactor = ExtWorldAtmosphereType != null ? AccessTools.Field(ExtWorldAtmosphereType, "WorldSizeFactor") : null;
        private static readonly MethodInfo MiExtGetEndGamePollutionThreshold = ExtPollutionMgrType != null ? AccessTools.Method(ExtPollutionMgrType, "GetEndGamePollutionThreshold", Type.EmptyTypes) : null;
        private static readonly FieldInfo FiExtDemandWarCost = ExtDiploAncillaryType != null ? AccessTools.Field(ExtDiploAncillaryType, "DemandWarCost") : null;
        private static readonly FieldInfo FiExtGrievanceSpawners = ExtDiploGrievanceHelperType != null ? AccessTools.Field(ExtDiploGrievanceHelperType, "diplomaticGrievancesSpawner") : null;
        private static readonly FieldInfo FiExtAggressionCostRpn = ExtDiploGrievanceHelperType != null ? AccessTools.Field(ExtDiploGrievanceHelperType, "AggressionDemandCostRpn") : null;
        private static readonly FieldInfo FiExtObsoleteCostRpn = ExtDiploGrievanceHelperType != null ? AccessTools.Field(ExtDiploGrievanceHelperType, "ObsoleteDemandCostRpn") : null;
        private static readonly FieldInfo FiExtTradeLeechCostRpn = ExtDiploGrievanceHelperType != null ? AccessTools.Field(ExtDiploGrievanceHelperType, "TradeLeechDemandCostRpn") : null;
        private static readonly FieldInfo FiExtRenounceLeverageRpn = ExtDiploConsulatHelperType != null ? AccessTools.Field(ExtDiploConsulatHelperType, "DiplomaticConsulatGainRenounceGrievance") : null;

        private static bool IsExtendedDefinitionType(string canonicalType) =>
            canonicalType == DefinitionInspectionCodes.DefinitionTypeUnitAbility || canonicalType == DefinitionInspectionCodes.DefinitionTypeTerrain ||
            canonicalType == DefinitionInspectionCodes.DefinitionTypeGrievance || canonicalType == DefinitionInspectionCodes.DefinitionTypeEra ||
            canonicalType == DefinitionInspectionCodes.DefinitionTypePollution;

        private static bool TryResolveSocietyOrExtended(string canonicalType, string definitionName, string choiceName, out ResolvedSocietyDefinition resolved, out string failureReason, out string failureMessage)
        {
            if (IsSocietyDefinitionType(canonicalType))
                return TryResolveSocietyDefinition(canonicalType, definitionName, choiceName, out resolved, out failureReason, out failureMessage);
            switch (canonicalType)
            {
                case DefinitionInspectionCodes.DefinitionTypeUnitAbility: return TryResolveUnitAbility(definitionName, out resolved, out failureReason, out failureMessage);
                case DefinitionInspectionCodes.DefinitionTypeTerrain: return TryResolveTerrain(definitionName, out resolved, out failureReason, out failureMessage);
                case DefinitionInspectionCodes.DefinitionTypeGrievance: return TryResolveGrievance(definitionName, out resolved, out failureReason, out failureMessage);
                case DefinitionInspectionCodes.DefinitionTypeEra: return TryResolveEra(definitionName, out resolved, out failureReason, out failureMessage);
                case DefinitionInspectionCodes.DefinitionTypePollution: return TryResolvePollution(definitionName, out resolved, out failureReason, out failureMessage);
                default:
                    resolved = null; failureReason = DefinitionInspectionCodes.FailureReasonUnknownDefinitionType;
                    failureMessage = "Unknown extended definition type '" + canonicalType + "'."; return false;
            }
        }

        private static SocietyGroupBlueprint NewBp(string context, string label, string engineSource) => new SocietyGroupBlueprint { Context = context, Label = label, EngineSource = engineSource };

        private static bool FailNotFound(string dbLabel, string name, out string reason, out string msg)
        { reason = DefinitionInspectionCodes.FailureReasonDefinitionNotFound; msg = "No " + dbLabel + " '" + name + "' was found in the loaded game databases."; return false; }

        private static string ResolveStatusDefinitionNameDynamic(string rawName)
        {
            return TryResolveStatusDefinitionNameDynamic(rawName, out string resolved, out _) ? resolved : (rawName ?? string.Empty).Trim();
        }

        private static bool TryResolveStatusDefinitionNameDynamic(string rawName, out string resolvedName, out List<string> ambiguousCandidates)
        {
            ambiguousCandidates = null;
            string trimmed = (rawName ?? string.Empty).Trim();
            resolvedName = trimmed;
            if (trimmed.Length == 0) return true;
            StatusDefinition direct = FindInDatabase<StatusDefinition>(trimmed);
            if (direct != null) { resolvedName = DefinitionDatabaseResolver.GetElementName(direct, trimmed); return true; }
            string candidate = trimmed.StartsWith("GameEffect_Status_", StringComparison.OrdinalIgnoreCase)
                ? trimmed.Substring("GameEffect_".Length) : trimmed;
            resolvedName = candidate;
            if (!string.Equals(candidate, trimmed, StringComparison.Ordinal) && FindInDatabase<StatusDefinition>(candidate) is StatusDefinition stripped)
            { resolvedName = DefinitionDatabaseResolver.GetElementName(stripped, candidate); return true; }
            IDatabase<StatusDefinition> stDb = Databases.GetDatabase<StatusDefinition>(false);
            if (stDb == null) return true;

            string explicitDomain = ExtractStatusDomain(candidate);
            bool hasExplicitDomain = candidate.StartsWith("Status_", StringComparison.OrdinalIgnoreCase) && explicitDomain != "General" && explicitDomain != "Other";
            bool isCityOrSettlement = string.Equals(explicitDomain, "City", StringComparison.OrdinalIgnoreCase) ||
                                      string.Equals(explicitDomain, "Settlement", StringComparison.OrdinalIgnoreCase);
            string stem = StripStatusPrefix(candidate), candCompact = CompactStatusKey(candidate), stemCompact = CompactStatusKey(stem);
            string citySwap = candidate.StartsWith("Status_City_", StringComparison.OrdinalIgnoreCase)
                ? "Status_Settlement_" + candidate.Substring("Status_City_".Length)
                : candidate.StartsWith("Status_Settlement_", StringComparison.OrdinalIgnoreCase)
                    ? "Status_City_" + candidate.Substring("Status_Settlement_".Length) : null;
            var bestNames = new List<string>(); int bestRank = int.MaxValue;
            foreach (StatusDefinition item in stDb)
            {
                if (item == null) continue;
                string itemName = DefinitionDatabaseResolver.GetElementName(item, string.Empty);
                if (string.IsNullOrEmpty(itemName)) continue;
                if (string.Equals(itemName, candidate, StringComparison.OrdinalIgnoreCase)) { resolvedName = itemName; return true; }
                string itemDomain = ExtractStatusDomain(itemName);
                int rank = int.MaxValue;
                if (citySwap != null && string.Equals(itemName, citySwap, StringComparison.OrdinalIgnoreCase)) rank = 10;
                else if (hasExplicitDomain && !isCityOrSettlement && !string.Equals(itemDomain, explicitDomain, StringComparison.OrdinalIgnoreCase)) continue;
                else if (isCityOrSettlement && !string.Equals(itemDomain, "City", StringComparison.OrdinalIgnoreCase) && !string.Equals(itemDomain, "Settlement", StringComparison.OrdinalIgnoreCase)) continue;
                else if (stem.Length > 0 && string.Equals(StripStatusPrefix(itemName), stem, StringComparison.OrdinalIgnoreCase)) rank = 20;
                else if (!hasExplicitDomain)
                {
                    string loc = ResolveStatusLocalizedTitle(item, itemName), locCompact = CompactStatusKey(loc);
                    if (!string.IsNullOrEmpty(loc) && !string.Equals(loc, itemName, StringComparison.OrdinalIgnoreCase) &&
                        (string.Equals(loc, candidate, StringComparison.OrdinalIgnoreCase) ||
                         (stem.Length > 0 && string.Equals(loc, stem, StringComparison.OrdinalIgnoreCase)) ||
                         (locCompact.Length > 0 && (locCompact == candCompact || (stemCompact.Length > 0 && locCompact == stemCompact)))))
                        rank = 30;
                    else if (string.Equals(DefinitionDatabaseResolver.SafeElementName(item.Category), candidate, StringComparison.OrdinalIgnoreCase))
                        rank = 40;
                }
                if (rank == int.MaxValue) continue;
                bool hasEff = !string.IsNullOrEmpty(DefinitionDatabaseResolver.SafeElementName(item.Descriptor)) ||
                              !string.IsNullOrEmpty(DefinitionDatabaseResolver.SafeElementName(item.CostModifier)) ||
                              NativeFlags.Bits(item.PathfindingFlags) != 0UL;
                int score = rank * 10 + (hasEff ? 0 : 2) + (item.OnlyUsedByCode ? 1 : 0);
                if (score < bestRank) { bestRank = score; bestNames.Clear(); bestNames.Add(itemName); }
                else if (score == bestRank) DefinitionResponse.AddUnique(bestNames, itemName);
            }
            if (bestNames.Count > 1) { ambiguousCandidates = bestNames; return false; }
            if (bestNames.Count == 1) resolvedName = bestNames[0];
            return true;
        }

        private static void AddStatusMetadataGroup(PrepareResult result, StatusDefinition stDef, string resolvedName)
        {
            if (result == null || stDef == null) return;
            var group = new DefinitionEffectGroupDto { Context = "StatusMetadata", Label = "Status definition & category metadata", EngineSource = "Databases.GetDatabase<StatusDefinition>(false) + UIMapper" };
            string catName = DefinitionDatabaseResolver.SafeElementName(stDef.Category);
            AppendUiMapperLines(FindUiMapper(catName, resolvedName), group.SimpleEffectLines);
            if (!string.IsNullOrEmpty(catName))
            {
                StatusCategory catDef = FindInDatabase<StatusCategory>(catName);
                string extra = catDef != null ? " (" + catDef.GetType().Name + (catDef.FeedbackStatusOnUIPinTypes != StatusUIPinTypes.None ? ", Pins=" + NativeFlags.Describe(catDef.FeedbackStatusOnUIPinTypes) : string.Empty) + ")" : string.Empty;
                group.SimpleEffectLines.Add("Category: " + catName + extra);
            }
            string durLabel = stDef.DefaultDuration == StatusDefinition.Forever ? "Forever (permanent)" : stDef.DefaultDuration.ToString(CultureInfo.InvariantCulture) + " turn(s)";
            group.SimpleEffectLines.Add("DefaultDuration: " + durLabel + " | IgnoreGameSpeed: " + (stDef.IgnoreGameSpeed ? "true" : "false"));
            if (NativeFlags.Bits(stDef.PathfindingFlags) != 0UL) group.SimpleEffectLines.Add("PathfindingFlags: " + NativeFlags.Describe(stDef.PathfindingFlags));
            string descName = DefinitionDatabaseResolver.SafeElementName(stDef.Descriptor), cmName = DefinitionDatabaseResolver.SafeElementName(stDef.CostModifier);
            if (!string.IsNullOrEmpty(descName)) group.Notes.Add("Descriptor: " + descName);
            if (!string.IsNullOrEmpty(cmName)) group.Notes.Add("CostModifier: " + cmName);
            AppendStatusRefListNote(group.Notes, "InhibitedBy", stDef.InhibitedBy);
            AppendStatusRefListNote(group.Notes, "CancelOnApply", stDef.CancelOnApply);
            group.TotalLines = group.SimpleEffectLines.Count;
            if (group.SimpleEffectLines.Count + group.Notes.Count > 0) result.PrecomputedGroups.Add(group);
        }

        private static void AppendStatusRefListNote(List<string> notes, string label, DatatableElementReference[] refs)
        {
            if (refs == null || refs.Length == 0) return;
            var names = new List<string>(refs.Length);
            for (int i = 0; i < refs.Length; i++) { string n = DefinitionDatabaseResolver.SafeElementName(refs[i]); if (!string.IsNullOrEmpty(n)) DefinitionResponse.AddUnique(names, n); }
            if (names.Count > 0) notes.Add(label + ": " + string.Join(", ", names.ToArray()));
        }

        // ---- 1. unitAbility (UnitAbility + UnitSpecialty + BattleAbilityDefinition + UIMapper) ----
        private static bool TryResolveUnitAbility(
            string definitionName, out ResolvedSocietyDefinition resolved, out string failureReason, out string failureMessage)
        {
            resolved = null;
            failureReason = string.Empty;
            failureMessage = string.Empty;
            string trimmed = (definitionName ?? string.Empty).Trim();
            string explicitDomain = ExtractExplicitUnitAbilityDomain(trimmed);

            if (explicitDomain.Length == 0 || explicitDomain == "UnitAbility")
            {
                UnitAbility ua = FindUnitAbilityDynamic(trimmed, out List<string> ambUa);
                if (ambUa != null && ambUa.Count > 1) return FailAmbiguous("UnitAbility", trimmed, ambUa, out failureReason, out failureMessage);
                if (ua != null)
                {
                    string uaName = DefinitionDatabaseResolver.GetElementName(ua, trimmed);
                    UIMapper mapper = FindUiMapper(uaName, trimmed);
                    var res = new ResolvedSocietyDefinition { ResolvedName = uaName, LocalizedName = ResolveUiTitleOrFallback(mapper, uaName) };
                    AppendUnitAbilityGroups(res, ua, uaName, trimmed);
                    resolved = res;
                    return true;
                }
            }

            if (explicitDomain.Length == 0 || explicitDomain == "BattleAbility")
            {
                BattleAbilityDefinition directBa = FindBattleAbilityDynamic(trimmed, out List<string> ambBa);
                if (ambBa != null && ambBa.Count > 1) return FailAmbiguous("BattleAbilityDefinition", trimmed, ambBa, out failureReason, out failureMessage);
                if (directBa != null)
                {
                    string baName = DefinitionDatabaseResolver.GetElementName(directBa, trimmed);
                    var res = new ResolvedSocietyDefinition { ResolvedName = baName, LocalizedName = ResolveUiTitleOrFallback(FindUiMapper(baName, trimmed), baName) };
                    res.Groups.Add(BuildBattleAbilityBlueprint(directBa, baName));
                    resolved = res;
                    return true;
                }
            }

            if (explicitDomain.Length == 0 || explicitDomain == "UnitSpecialty")
            {
                if (TryResolveUnitSpecialtyDynamic(trimmed, out resolved, out List<string> ambSpec)) return true;
                if (ambSpec != null && ambSpec.Count > 1) return FailAmbiguous("UnitSpecialty", trimmed, ambSpec, out failureReason, out failureMessage);
            }

            if (explicitDomain.Length == 0 || explicitDomain == "StatusUnit")
            {
                string unitStem = StripAnyPrefix(trimmed, UnitAbilityAliasPrefixes);
                StatusDefinition unitStatus = FindInDatabase<StatusDefinition>(trimmed) ?? FindInDatabase<StatusDefinition>("Status_Unit_" + unitStem);
                if (unitStatus != null)
                {
                    string stName = DefinitionDatabaseResolver.GetElementName(unitStatus, trimmed);
                    UIMapper stMapper = FindUiMapper(stName, trimmed);
                    var res = new ResolvedSocietyDefinition { ResolvedName = stName, LocalizedName = ResolveUiTitleOrFallback(stMapper, stName) };
                    var bp = NewBp("UnitAbilityStatus", "Unit ability status: " + res.LocalizedName, "Databases.GetDatabase<StatusDefinition>(false)");
                    AppendUiMapperLines(stMapper, bp.SimpleLines);
                    string descName = DefinitionDatabaseResolver.SafeElementName(unitStatus.Descriptor);
                    if (!string.IsNullOrEmpty(descName)) bp.DescriptorNames.Add(descName);
                    res.Groups.Add(bp);
                    resolved = res;
                    return true;
                }
            }
            failureReason = DefinitionInspectionCodes.FailureReasonDefinitionNotFound;
            failureMessage = BuildUnitAbilityNotFoundMessage(trimmed);
            return false;
        }

        private static SocietyGroupBlueprint BuildBattleAbilityBlueprint(BattleAbilityDefinition ba, string baName)
        {
            UIMapper mapper = FindUiMapper(baName, null);
            var bp = NewBp("BattleAbility", "Battle ability: " + ResolveUiTitleOrFallback(mapper, baName), "Databases.GetDatabase<BattleAbilityDefinition>(false)");
            AppendUiMapperLines(mapper, bp.SimpleLines);
            if (ba.BattleTagAsAbility != BattleTagAsAbility.None) bp.SimpleLines.Add("BattleTagAsAbility: " + ba.BattleTagAsAbility);
            if (ba.IsGlobal) bp.SimpleLines.Add("IsGlobal: true");
            if (ba.AIBattleAbility != Amplitude.Mercury.Data.AI.BattleAbility.None) bp.Notes.Add("AIBattleAbility=" + NativeFlags.Describe(ba.AIBattleAbility));
            if (ba.BattleActions == null) return bp;

            for (int a = 0; a < ba.BattleActions.Length; a++)
            {
                BattleAction action = ba.BattleActions[a];
                if (action == null) continue;
                string trigger = "Trigger=" + action.EventType;
                if (!string.IsNullOrWhiteSpace(action.Note)) bp.Notes.Add(trigger + " (" + action.Note.Trim() + ")");
                if (action.Effects == null) continue;
                for (int e = 0; e < action.Effects.Length; e++)
                {
                    BattleEffect eff = action.Effects[e];
                    if (eff == null) continue;
                    if (eff is BattleEffect_AddDescriptor addDesc)
                    {
                        string dName = DefinitionDatabaseResolver.SafeElementName(addDesc.Descriptor);
                        if (!string.IsNullOrEmpty(dName))
                        { bp.DescriptorNames.Add(dName); bp.SimpleLines.Add(trigger + " -> AddDescriptor(" + dName + ", Duration=" + addDesc.Duration + ")"); }
                    }
                    else if (eff is BattleEffect_AddStatus addSt)
                    {
                        string sName = DefinitionDatabaseResolver.SafeElementName(addSt.Status);
                        if (string.IsNullOrEmpty(sName)) continue;
                        bp.SimpleLines.Add(trigger + " -> AddStatus(" + sName + ", Duration=" + addSt.Duration + ")");
                        StatusDefinition stDef = FindInDatabase<StatusDefinition>(sName);
                        string stDesc = stDef != null ? DefinitionDatabaseResolver.SafeElementName(stDef.Descriptor) : string.Empty;
                        if (!string.IsNullOrEmpty(stDesc))
                            foreach (string line in EvaluateSocietyDescriptorLines(stDesc))
                                bp.Notes.Add(InlineEffectLinePrefix + sName + ": " + line);
                    }
                    else if (eff is BattleEffect_ApplyFixedDamage dmg)
                    {
                        decimal? ratio = NativeValue.Exact(dmg.HealthRatioDamage);
                        bp.SimpleLines.Add(trigger + " -> FixedDamage(HealthRatio=" + (ratio.HasValue ? ratio.Value.ToString(CultureInfo.InvariantCulture) : "unknown") + ")");
                    }
                    else bp.SimpleLines.Add(trigger + " -> " + eff.GetType().Name.Replace("BattleEffect_", string.Empty));
                }
            }
            return bp;
        }

        // ---- 2. terrain (TerrainTypeDefinition + BiomeDefinition + NaturalModifier POI + TerrainTypeUIMapper) ----
        private static bool TryResolveTerrain(
            string definitionName, out ResolvedSocietyDefinition resolved, out string failureReason, out string failureMessage)
        {
            resolved = null;
            failureReason = string.Empty;
            failureMessage = string.Empty;
            string trimmed = (definitionName ?? string.Empty).Trim();
            string explicitDomain = ExtractExplicitTerrainDomain(trimmed);

            if (explicitDomain.Length == 0 || explicitDomain == "TerrainType")
            {
                TerrainTypeDefinition terrain = FindTerrainTypeDynamic(trimmed, out List<string> ambT);
                if (ambT != null && ambT.Count > 1) return FailAmbiguous("TerrainTypeDefinition", trimmed, ambT, out failureReason, out failureMessage);
                if (terrain != null)
                {
                    string tName = DefinitionDatabaseResolver.GetElementName(terrain, trimmed);
                    UIMapper mapper = FindUiMapper(tName, trimmed);
                    var res = new ResolvedSocietyDefinition { ResolvedName = tName, LocalizedName = ResolveUiTitleOrFallback(mapper, tName) };
                    AppendTerrainBlueprints(res, terrain, tName, mapper);
                    resolved = res;
                    return true;
                }
            }

            if (explicitDomain.Length == 0 || explicitDomain == "Biome")
            {
                BiomeDefinition biome = FindBiomeDynamic(trimmed, out List<string> ambB);
                if (ambB != null && ambB.Count > 1) return FailAmbiguous("BiomeDefinition", trimmed, ambB, out failureReason, out failureMessage);
                if (biome != null)
                {
                    string bName = DefinitionDatabaseResolver.GetElementName(biome, trimmed);
                    UIMapper bMapper = FindUiMapper(bName, trimmed);
                    var res = new ResolvedSocietyDefinition { ResolvedName = bName, LocalizedName = ResolveUiTitleOrFallback(bMapper, bName) };
                    var bp = NewBp("Biome", "Biome: " + res.LocalizedName, "Databases.GetDatabase<BiomeDefinition>(false)");
                    AppendUiMapperLines(bMapper, bp.SimpleLines);
                    string defTerrainName = DefinitionDatabaseResolver.SafeElementName(biome.DefaultTerrainType);
                    if (!string.IsNullOrEmpty(defTerrainName)) bp.SimpleLines.Add("DefaultTerrainType: " + defTerrainName);
                    res.Groups.Add(bp);
                    TerrainTypeDefinition defTerrain = FindInDatabase<TerrainTypeDefinition>(defTerrainName);
                    if (defTerrain != null) AppendTerrainBlueprints(res, defTerrain, defTerrainName, FindUiMapper(defTerrainName, null));
                    resolved = res;
                    return true;
                }
            }

            if (explicitDomain.Length == 0 || explicitDomain == "POI")
            {
                if (TryResolveNaturalModifierPoi(trimmed, out resolved, out List<string> ambPoi)) return true;
                if (ambPoi != null && ambPoi.Count > 1) return FailAmbiguous("PointOfInterestDefinition", trimmed, ambPoi, out failureReason, out failureMessage);
            }

            failureReason = DefinitionInspectionCodes.FailureReasonDefinitionNotFound;
            failureMessage = BuildTerrainNotFoundMessage(trimmed);
            return false;
        }

        private static void AppendTerrainBlueprints(ResolvedSocietyDefinition res, TileDefinition terrain, string tName, UIMapper mapper)
        {
            var metaBp = NewBp("Terrain", "Terrain rules & movement: " + ResolveUiTitleOrFallback(mapper, tName),
                "Databases.GetDatabase<TerrainTypeDefinition>(false) + TerrainTypeUIMapper");
            AppendUiMapperLines(mapper, metaBp.SimpleLines);
            if (mapper is TerrainTypeUIMapper tMapper)
            {
                string bt = LocalizeUiField(tMapper.BattleSpecialRuleTitle);
                string bd = LocalizeUiField(tMapper.BattleSpecialRuleDescription);
                if (!string.IsNullOrEmpty(bt) || !string.IsNullOrEmpty(bd))
                    metaBp.SimpleLines.Add("BattleSpecialRule: " + (!string.IsNullOrEmpty(bt) && !string.IsNullOrEmpty(bd) ? bt + " — " + bd : (!string.IsNullOrEmpty(bd) ? bd : bt)));
            }
            metaBp.SimpleLines.Add("AllowCityConstruction: " + (terrain.AllowCityConstruction ? "true" : "false"));
            if (NativeFlags.Bits(terrain.AggregatedMovementAbilites) != 0UL)
                metaBp.SimpleLines.Add("MovementAbilities: " + NativeFlags.Describe(terrain.AggregatedMovementAbilites));
            if (terrain.PathfindingRules != null)
            {
                for (int i = 0; i < terrain.PathfindingRules.Length; i++)
                {
                    PathfindingRule r = terrain.PathfindingRules[i];
                    decimal? cost = NativeValue.Exact(r.MovementCost);
                    string flags = NativeFlags.Bits(r.FlagsNeededToApplyRule) != 0UL ? ", Flags=" + NativeFlags.Describe(r.FlagsNeededToApplyRule) : string.Empty;
                    metaBp.SimpleLines.Add("Pathfinding[" + i.ToString(CultureInfo.InvariantCulture) + "]: Abilities=" + NativeFlags.Describe(r.RelatedMovementAbilities) +
                        ", CanGoThrough=" + (r.CanGoThrough ? "true" : "false") + ", Stoppable=" + (r.IsStoppable ? "true" : "false") +
                        ", Cost=" + r.Operation + "(" + (cost.HasValue ? cost.Value.ToString(CultureInfo.InvariantCulture) : "unknown") + ")" + flags);
                }
            }
            res.Groups.Add(metaBp);

            if (DefinitionDatabaseResolver.HasAnyReference(terrain.ExploitationDescriptorReferences))
            {
                var expBp = NewBp("TerrainExploitation", "Terrain exploitation yields & effects", "GetUnlockEmpireBonusEffects(terrain.ExploitationDescriptorReferences)");
                expBp.DescriptorReferences = terrain.ExploitationDescriptorReferences;
                res.Groups.Add(expBp);
            }
            Descriptor matchingDesc = FindInDatabase<Descriptor>(tName) ?? FindInDatabase<Descriptor>("Effect_" + tName);
            if (matchingDesc != null)
            {
                string dName = DefinitionDatabaseResolver.GetElementName(matchingDesc, tName);
                var descBp = NewBp("TerrainDescriptor", "Terrain descriptor: " + dName, "GetUnlockEmpireBonusEffects(" + dName + ")");
                descBp.DescriptorNames.Add(dName);
                res.Groups.Add(descBp);
            }
        }

        // ---- 3. grievance (DiplomaticGrievanceType + DiplomaticGrievanceHelper + DiplomaticGrievanceUIMapper) ----
        private static bool TryResolveGrievance(
            string definitionName, out ResolvedSocietyDefinition resolved, out string failureReason, out string failureMessage)
        {
            resolved = null;
            failureReason = string.Empty;
            failureMessage = string.Empty;
            string trimmed = (definitionName ?? string.Empty).Trim();
            if (!TryResolveGrievanceTypeDynamic(trimmed, out DiplomaticGrievanceType gType, out List<string> ambG))
            {
                if (ambG != null && ambG.Count > 1) return FailAmbiguous("DiplomaticGrievanceType", trimmed, ambG, out failureReason, out failureMessage);
                failureReason = DefinitionInspectionCodes.FailureReasonDefinitionNotFound;
                failureMessage = BuildGrievanceNotFoundMessage(trimmed);
                return false;
            }

            string gName = gType.ToString();
            DiplomaticGrievanceUIMapper gMapper = FindGrievanceUiMapper(gName);
            var res = new ResolvedSocietyDefinition { ResolvedName = gName, LocalizedName = ResolveUiTitleOrFallback(gMapper, gName) };
            var bp = NewBp("Grievance", "Diplomatic grievance: " + res.LocalizedName, "DiplomaticGrievanceHelper.diplomaticGrievancesSpawner + DiplomaticGrievanceUIMapper");

            object spawner = FindGrievanceSpawner(gType);
            if (spawner != null)
            {
                Type st = spawner.GetType();
                object cat = AccessTools.Property(st, "Category")?.GetValue(spawner, null);
                object gain = AccessTools.Property(st, "GrievanceGain")?.GetValue(spawner, null);
                object maxDur = AccessTools.Property(st, "MaxDuration")?.GetValue(spawner, null);
                object overrideTitle = AccessTools.Property(st, "OverrideTitleKey")?.GetValue(spawner, null);
                if (cat != null) bp.SimpleLines.Add("Category: " + cat);
                if (gain != null) bp.SimpleLines.Add("DemandGainType: " + gain);
                if (maxDur is int dur) bp.SimpleLines.Add("MaxDurationTurns: " + dur.ToString(CultureInfo.InvariantCulture));
                if (overrideTitle is string otk && !string.IsNullOrWhiteSpace(otk))
                {
                    string locTitle = LocalizeUiField(otk);
                    if (!string.IsNullOrEmpty(locTitle)) bp.SimpleLines.Add("OverrideTitle: " + locTitle);
                }
            }
            if (FiExtDemandWarCost?.GetValue(null) is int warCost)
                bp.SimpleLines.Add("DemandWarScoreCost: " + warCost.ToString(CultureInfo.InvariantCulture));
            AppendStaticRpnNote(bp.Notes, "AggressionDemandCostRpn", FiExtAggressionCostRpn);
            AppendStaticRpnNote(bp.Notes, "ObsoleteDemandCostRpn", FiExtObsoleteCostRpn);
            AppendStaticRpnNote(bp.Notes, "TradeLeechDemandCostRpn", FiExtTradeLeechCostRpn);
            AppendStaticRpnNote(bp.Notes, "RenounceGrievanceLeverageRpn", FiExtRenounceLeverageRpn);
            if (gMapper != null)
            {
                AppendUiMapperLines(gMapper, bp.SimpleLines);
                string brief = LocalizeUiField(gMapper.BriefDescription);
                string byMe = LocalizeUiField(gMapper.CauseIfSpawnedByMe);
                string byThem = LocalizeUiField(gMapper.CauseIfSpawnedByThem);
                if (!string.IsNullOrEmpty(brief)) bp.SimpleLines.Add("Brief: " + brief);
                if (!string.IsNullOrEmpty(byMe)) bp.Notes.Add("CauseIfSpawnedByMe: " + byMe);
                if (!string.IsNullOrEmpty(byThem)) bp.Notes.Add("CauseIfSpawnedByThem: " + byThem);
            }
            res.Groups.Add(bp);
            resolved = res;
            return true;
        }

        private static object FindGrievanceSpawner(DiplomaticGrievanceType gType)
        {
            try
            {
                if (!(FiExtGrievanceSpawners?.GetValue(null) is Array spawners)) return null;
                int idx = (int)gType;
                if (idx >= 0 && idx < spawners.Length && spawners.GetValue(idx) is object direct) return direct;
                for (int i = 0; i < spawners.Length; i++)
                {
                    object item = spawners.GetValue(i);
                    if (item != null && AccessTools.Property(item.GetType(), "GrievanceType")?.GetValue(item, null) is DiplomaticGrievanceType gt && gt == gType)
                        return item;
                }
            }
            catch { CaptureDiagnostics.Unavailable(); }
            return null;
        }

        private static DiplomaticGrievanceUIMapper FindGrievanceUiMapper(string grievanceName)
        {
            IDatabase<UIMapper> uiDb = Databases.GetDatabase<UIMapper>(false);
            if (uiDb == null || string.IsNullOrEmpty(grievanceName)) return null;
            string[] keys = { grievanceName, "DiplomaticGrievanceType" + grievanceName, "DiplomaticGrievanceType_" + grievanceName, "DiplomaticGrievance_" + grievanceName };
            for (int i = 0; i < keys.Length; i++)
                if (uiDb.TryGetValue(new StaticString(keys[i]), out UIMapper m) && m is DiplomaticGrievanceUIMapper gm) return gm;
            foreach (UIMapper m in uiDb)
            {
                if (!(m is DiplomaticGrievanceUIMapper gm)) continue;
                string n = DefinitionDatabaseResolver.GetElementName(gm, string.Empty);
                if (string.Equals(n, grievanceName, StringComparison.OrdinalIgnoreCase) || n.EndsWith(grievanceName, StringComparison.OrdinalIgnoreCase)) return gm;
            }
            return null;
        }

        // ---- 4. era (EraDefinition + EraUIMapper) ----
        private static bool TryResolveEra(
            string definitionName, out ResolvedSocietyDefinition resolved, out string failureReason, out string failureMessage)
        {
            resolved = null;
            failureReason = string.Empty;
            failureMessage = string.Empty;
            string trimmed = (definitionName ?? string.Empty).Trim();

            EraDefinition era = FindInDatabase<EraDefinition>(trimmed) ??
                                FindInDatabase<EraDefinition>("EraDefinition_" + trimmed) ??
                                FindInDatabase<EraDefinition>("Era" + trimmed);
            if (era == null && Databases.GetDatabase<EraDefinition>(false) is IDatabase<EraDefinition> eraDb)
            {
                bool hasNum = int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out int eraNum);
                int bestRank = int.MaxValue;
                var bestMatches = new List<EraDefinition>();
                var bestNames = new List<string>();
                foreach (EraDefinition item in eraDb)
                {
                    if (item == null) continue;
                    string n = DefinitionDatabaseResolver.GetElementName(item, string.Empty);
                    int rank = int.MaxValue;
                    if (hasNum && item.EraIndex == eraNum) rank = 10;
                    else if (FindUiMapper(n, null) is EraUIMapper em &&
                             (string.Equals(LocalizeUiField(em.Title), trimmed, StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(LocalizeUiField(em.EraFullName), trimmed, StringComparison.OrdinalIgnoreCase))) rank = 15;
                    else if (n.EndsWith("_" + trimmed, StringComparison.OrdinalIgnoreCase) ||
                             n.EndsWith("Era" + trimmed, StringComparison.OrdinalIgnoreCase)) rank = 20;
                    if (rank == int.MaxValue) continue;
                    if (rank < bestRank) { bestRank = rank; bestMatches.Clear(); bestNames.Clear(); bestMatches.Add(item); bestNames.Add(n); }
                    else if (rank == bestRank) { bestMatches.Add(item); DefinitionResponse.AddUnique(bestNames, n); }
                }
                if (bestNames.Count > 1) return FailAmbiguous("EraDefinition", trimmed, bestNames, out failureReason, out failureMessage);
                if (bestMatches.Count == 1) era = bestMatches[0];
            }
            if (era == null) return FailNotFound("EraDefinition", trimmed, out failureReason, out failureMessage);

            string eraName = DefinitionDatabaseResolver.GetElementName(era, trimmed);
            UIMapper mapper = FindUiMapper(eraName, null);
            string locName = mapper is EraUIMapper eraMapper && !string.IsNullOrEmpty(LocalizeUiField(eraMapper.EraFullName))
                ? LocalizeUiField(eraMapper.EraFullName) : ResolveUiTitleOrFallback(mapper, eraName);
            var res = new ResolvedSocietyDefinition { ResolvedName = eraName, LocalizedName = locName };

            var bp = NewBp("Era", "Era " + era.EraIndex.ToString(CultureInfo.InvariantCulture) + ": " + locName, "Databases.GetDatabase<EraDefinition>(false)");
            bp.DescriptorReferences = era.DescriptorReferences;
            AppendUiMapperLines(mapper, bp.SimpleLines);
            bp.SimpleLines.Add("EraIndex: " + era.EraIndex.ToString(CultureInfo.InvariantCulture));
            if (NativeValue.Exact(era.EraStarsCountEvolutionRequirement) is decimal starsReq)
                bp.SimpleLines.Add("EraStarsRequiredForEvolution: " + starsReq.ToString(CultureInfo.InvariantCulture));
            bp.SimpleLines.Add("BaseGlobalEraThreshold: " + era.BaseGlobalEraThreshold.ToString(CultureInfo.InvariantCulture));
            bp.SimpleLines.Add("TheoreticalTurnCount: " + era.TheoreticalTurnCount.ToString(CultureInfo.InvariantCulture));
            string curRpn = DefinitionDatabaseResolver.SafeElementName(era.NumberOfCuriosityToSpawnRpnReference);
            if (!string.IsNullOrEmpty(curRpn)) bp.Notes.Add("NumberOfCuriosityToSpawnRpn: " + curRpn);
            if (era.TechnologyCostRpnPerTier != null)
            {
                for (int i = 0; i < era.TechnologyCostRpnPerTier.Length; i++)
                {
                    string rpnName = DefinitionDatabaseResolver.SafeElementName(era.TechnologyCostRpnPerTier[i].TechnologyCostRpnReference);
                    if (!string.IsNullOrEmpty(rpnName)) bp.SimpleLines.Add("TechnologyCostRpn[" + era.TechnologyCostRpnPerTier[i].Tier + "]: " + rpnName);
                }
            }
            if (era.UpgradeTraitsReferences != null && era.UpgradeTraitsReferences.Length > 0)
            {
                var traitNames = new List<string>();
                for (int i = 0; i < era.UpgradeTraitsReferences.Length; i++)
                {
                    string tn = DefinitionDatabaseResolver.SafeElementName(era.UpgradeTraitsReferences[i]);
                    if (!string.IsNullOrEmpty(tn)) traitNames.Add(tn);
                }
                if (traitNames.Count > 0) bp.Notes.Add("UpgradeTraits: " + string.Join(", ", traitNames.ToArray()));
            }
            if (era.EvolutionBaseRequirementMiscEmpireFlags != null && era.EvolutionBaseRequirementMiscEmpireFlags.Length > 0)
            {
                var flagList = new List<string>();
                for (int i = 0; i < era.EvolutionBaseRequirementMiscEmpireFlags.Length; i++)
                {
                    string fd = NativeFlags.Describe(era.EvolutionBaseRequirementMiscEmpireFlags[i]);
                    if (!string.IsNullOrEmpty(fd)) flagList.Add(fd);
                }
                if (flagList.Count > 0) bp.Requirements.Add("EvolutionBaseFlags: " + string.Join(", ", flagList.ToArray()));
            }
            res.Groups.Add(bp);
            if (era.EmpireEventEffects != null && era.EmpireEventEffects.Length > 0)
            {
                res.HasViewerScopedEffects = true;
                var effBp = NewBp("EraEmpireEffects", "Era empire event effects (viewer-scoped)", "GetSimulationEventEffectsEvaluation(era.EmpireEventEffects, viewer)");
                effBp.SimulationEffects = era.EmpireEventEffects;
                res.Groups.Add(effBp);
            }
            resolved = res;
            return true;
        }

        // ---- 5. pollution (PollutionDefinition + PollutionManager) ----
        private static bool TryResolvePollution(string definitionName, out ResolvedSocietyDefinition resolved, out string failureReason, out string failureMessage)
        {
            resolved = null; failureReason = string.Empty; failureMessage = string.Empty;
            string trimmed = (definitionName ?? string.Empty).Trim();
            PollutionDefinition pol = FindInDatabase<PollutionDefinition>(trimmed);
            bool keywordLookup = trimmed.Equals("default", StringComparison.OrdinalIgnoreCase) || trimmed.Equals("current", StringComparison.OrdinalIgnoreCase) ||
                                 trimmed.Equals("pollution", StringComparison.OrdinalIgnoreCase) || trimmed.Equals("GlobalPollution", StringComparison.OrdinalIgnoreCase) ||
                                 trimmed.Equals("Pollution_Default", StringComparison.OrdinalIgnoreCase) || trimmed.Equals("atmosphere", StringComparison.OrdinalIgnoreCase) ||
                                 trimmed.Equals("territory", StringComparison.OrdinalIgnoreCase) || trimmed.Equals("global", StringComparison.OrdinalIgnoreCase);
            bool resolvedFromActive = false; PollutionDefinition activePolDef = null; bool? pollutionDisabled = null;
            decimal? worldSizeFactor = null; FixedPoint? worldSizeFp = null; decimal? liveEngineEndThreshold = null;
            try
            {
                object pm = FiExtPollutionMgr?.GetValue(null);
                if (pm != null)
                {
                    activePolDef = FiExtPollutionDef?.GetValue(pm) as PollutionDefinition;
                    if (FiExtPollutionDisabled?.GetValue(pm) is bool dis) pollutionDisabled = (bool?)dis;
                    if (MiExtGetEndGamePollutionThreshold?.Invoke(pm, null) is FixedPoint effFp) liveEngineEndThreshold = NativeValue.Exact(effFp);
                    object atmo = FiExtWorldAtmosphere?.GetValue(pm);
                    if (atmo != null && FiExtAtmoWorldSizeFactor?.GetValue(atmo) is SimEditableProperty wsProp) { worldSizeFp = wsProp.Value; worldSizeFactor = NativeValue.Exact(wsProp.Value); }
                }
            }
            catch { CaptureDiagnostics.Unavailable(); }
            if (pol == null && keywordLookup)
            {
                if (activePolDef != null) { pol = activePolDef; resolvedFromActive = true; }
                if (pol == null && Databases.GetDatabase<PollutionDefinition>(false) is IDatabase<PollutionDefinition> polDb)
                {
                    var allPols = new List<PollutionDefinition>();
                    var allPolNames = new List<string>();
                    foreach (PollutionDefinition item in polDb)
                        if (item != null) { allPols.Add(item); DefinitionResponse.AddUnique(allPolNames, DefinitionDatabaseResolver.GetElementName(item, string.Empty)); }
                    if (allPols.Count == 1) pol = allPols[0];
                    else if (allPolNames.Count > 1) return FailAmbiguous("PollutionDefinition", trimmed, allPolNames, out failureReason, out failureMessage);
                }
            }
            else if (pol == null && !keywordLookup)
            {
                pol = FindInDatabase<PollutionDefinition>("PollutionDefinition_" + trimmed);
                if (pol == null && Databases.GetDatabase<PollutionDefinition>(false) is IDatabase<PollutionDefinition> polDb)
                {
                    var matchedPols = new List<PollutionDefinition>();
                    var matchedNames = new List<string>();
                    foreach (PollutionDefinition item in polDb)
                    {
                        if (item == null) continue;
                        string n = DefinitionDatabaseResolver.GetElementName(item, string.Empty);
                        if (n.EndsWith("_" + trimmed, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(ResolveUiTitleOrFallback(FindUiMapper(n, null), n), trimmed, StringComparison.OrdinalIgnoreCase))
                        { matchedPols.Add(item); DefinitionResponse.AddUnique(matchedNames, n); }
                    }
                    if (matchedNames.Count > 1) return FailAmbiguous("PollutionDefinition", trimmed, matchedNames, out failureReason, out failureMessage);
                    if (matchedPols.Count == 1) pol = matchedPols[0];
                }
            }
            if (pol == null)
            {
                failureReason = DefinitionInspectionCodes.FailureReasonDefinitionNotFound;
                var liveNames = new List<string>();
                if (Databases.GetDatabase<PollutionDefinition>(false) is IDatabase<PollutionDefinition> allPolDb)
                    foreach (PollutionDefinition item in allPolDb)
                        if (item != null) { string n = DefinitionDatabaseResolver.GetElementName(item, string.Empty); if (!string.IsNullOrEmpty(n)) DefinitionResponse.AddUnique(liveNames, n); }
                string listNote = liveNames.Count > 0
                    ? " Available live PollutionDefinition names: " + string.Join(", ", liveNames.ToArray()) + " (or use 'default' / 'current' for the active match definition)."
                    : " Use 'default' or 'current' to inspect the active match's PollutionDefinition.";
                failureMessage = "No PollutionDefinition '" + trimmed + "' was found in the loaded game databases." + listNote;
                return false;
            }
            string polName = DefinitionDatabaseResolver.GetElementName(pol, trimmed);
            var res = new ResolvedSocietyDefinition { ResolvedName = polName, LocalizedName = ResolveUiTitleOrFallback(FindUiMapper(polName, null), polName) };
            var metaBp = NewBp("Pollution", "Pollution rules: " + polName, "Databases.GetDatabase<PollutionDefinition>(false) + PollutionManager");
            if (resolvedFromActive) metaBp.Notes.Add("Resolved active match pollution definition: " + polName);
            else if (keywordLookup && !string.Equals(trimmed, polName, StringComparison.OrdinalIgnoreCase)) metaBp.Notes.Add("Resolved pollution definition from alias '" + trimmed + "': " + polName);
            decimal? baseEndThreshold = NativeValue.Exact(pol.EndGamePollutionThreshold);
            if (baseEndThreshold.HasValue) metaBp.SimpleLines.Add("EndGamePollutionThreshold: " + baseEndThreshold.Value.ToString("0.######", CultureInfo.InvariantCulture));
            decimal? effectiveEndThreshold = (ReferenceEquals(pol, activePolDef) && liveEngineEndThreshold.HasValue) ? liveEngineEndThreshold
                : (baseEndThreshold.HasValue && worldSizeFactor.HasValue ? (decimal?)(baseEndThreshold.Value * worldSizeFactor.Value) : null);
            if (effectiveEndThreshold.HasValue)
            {
                string effStr = effectiveEndThreshold.Value.ToString("0.######", CultureInfo.InvariantCulture);
                metaBp.SimpleLines.Add(baseEndThreshold.HasValue && worldSizeFactor.HasValue
                    ? "EffectiveMatchEndGameThreshold: " + effStr + " (Base=" + baseEndThreshold.Value.ToString("0.######", CultureInfo.InvariantCulture) + " x WorldSizeFactor=" + worldSizeFactor.Value.ToString("0.######", CultureInfo.InvariantCulture) + ")"
                    : "EffectiveMatchEndGameThreshold: " + effStr);
            }
            if (pollutionDisabled.HasValue) metaBp.SimpleLines.Add("PollutionDisabledInCurrentMatch: " + (pollutionDisabled.Value ? "true" : "false"));
            string atmoCat = DefinitionDatabaseResolver.SafeElementName(pol.AtmospherePollutionStatusCategory), terrCat = DefinitionDatabaseResolver.SafeElementName(pol.TerritoryPollutionStatusCategory);
            if (!string.IsNullOrEmpty(atmoCat)) metaBp.Notes.Add("AtmosphereStatusCategory: " + atmoCat);
            if (!string.IsNullOrEmpty(terrCat)) metaBp.Notes.Add("TerritoryStatusCategory: " + terrCat);
            res.Groups.Add(metaBp);
            AppendPollutionLevelGroup(res, "AtmospherePollution", "Atmosphere pollution thresholds & level effects", pol.AtmospherePollution, pol, worldSizeFp);
            AppendPollutionLevelGroup(res, "TerritoryPollution", "Territory pollution thresholds & level effects", pol.TerritoryPollution, null, null);
            resolved = res; return true;
        }

        private static void AppendPollutionLevelGroup(
            ResolvedSocietyDefinition res, string context, string label, PollutionDefinition.PollutionLevel[] levels,
            PollutionDefinition polForAtmoScale, FixedPoint? worldSizeFp)
        {
            if (levels == null || levels.Length == 0) return;
            var bp = NewBp(context, label, "Databases.GetDatabase<PollutionDefinition>(false) + StatusDefinition");
            for (int i = 0; i < levels.Length; i++)
            {
                PollutionDefinition.PollutionLevel lv = levels[i];
                decimal? threshold = NativeValue.Exact(lv.Threshold);
                decimal? effectiveThreshold = (polForAtmoScale != null && worldSizeFp.HasValue)
                    ? NativeValue.Exact(polForAtmoScale.GetAtmospherePollutionThresholdValue(i, worldSizeFp.Value))
                    : null;
                decimal? topFame = NativeValue.Exact(lv.FameBonusForTopPolluter);
                string statusName = DefinitionDatabaseResolver.SafeElementName(lv.Status);
                bp.SimpleLines.Add("Level " + i.ToString(CultureInfo.InvariantCulture) +
                    ": Threshold=" + (threshold.HasValue ? threshold.Value.ToString("0.######", CultureInfo.InvariantCulture) : "unknown") +
                    (effectiveThreshold.HasValue ? ", EffectiveThreshold=" + effectiveThreshold.Value.ToString("0.######", CultureInfo.InvariantCulture) : string.Empty) +
                    ", Status=" + (string.IsNullOrEmpty(statusName) ? "(none)" : statusName) +
                    (topFame.HasValue && topFame.Value != 0m ? ", TopPolluterFame=" + topFame.Value.ToString("0.######", CultureInfo.InvariantCulture) : string.Empty));
                if (string.IsNullOrEmpty(statusName)) continue;
                StatusDefinition stDef = FindInDatabase<StatusDefinition>(statusName);
                string descName = stDef != null ? DefinitionDatabaseResolver.SafeElementName(stDef.Descriptor) : string.Empty;
                if (!string.IsNullOrEmpty(descName))
                    foreach (string line in EvaluateSocietyDescriptorLines(descName))
                        bp.Notes.Add(InlineEffectLinePrefix + "[Level " + i.ToString(CultureInfo.InvariantCulture) + " " + statusName + "] " + line);
            }
            res.Groups.Add(bp);
        }

        // ---- 6. Strategic resource (StrategicResourceDefinition + unlocked constructibles/units) ----
        private static bool TryResolveStrategicResource(string definitionName, out ResolvedSocietyDefinition resolved, out List<string> ambiguousCandidates)
        {
            resolved = null;
            ambiguousCandidates = null;
            string trimmed = (definitionName ?? string.Empty).Trim();
            if (trimmed.Length == 0) return false;

            ResourceDefinition resDef = FindInDatabase<ResourceDefinition>(trimmed);
            if (resDef == null && Databases.GetDatabase<ResourceDefinition>(false) is IDatabase<ResourceDefinition> resDb)
            {
                var matches = new List<ResourceDefinition>();
                var matchNames = new List<string>();
                foreach (ResourceDefinition item in resDb)
                {
                    if (!(item is StrategicResourceDefinition)) continue;
                    string n = DefinitionDatabaseResolver.GetElementName(item, string.Empty);
                    if (string.Equals(item.ResourceType.ToString(), trimmed, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(DefinitionDatabaseResolver.LocalizeDefinitionName(n), trimmed, StringComparison.OrdinalIgnoreCase))
                    { matches.Add(item); DefinitionResponse.AddUnique(matchNames, n); }
                }
                if (matchNames.Count > 1) { ambiguousCandidates = matchNames; return false; }
                if (matches.Count == 1) resDef = matches[0];
            }
            if (!(resDef is StrategicResourceDefinition strat)) return false;

            string stratName = DefinitionDatabaseResolver.GetElementName(strat, trimmed);
            var res = new ResolvedSocietyDefinition { ResolvedName = stratName, LocalizedName = DefinitionDatabaseResolver.LocalizeDefinitionName(stratName) };
            var metaBp = NewBp("StrategicResource", "Strategic resource: " + res.LocalizedName, "Databases.GetDatabase<ResourceDefinition>(false)");
            metaBp.SimpleLines.Add("ResourceType: " + strat.ResourceType);
            metaBp.SimpleLines.Add("EraOfApparition: " + strat.EraOfApparition.ToString(CultureInfo.InvariantCulture) +
                (strat.EraDefinition != null ? " (" + DefinitionDatabaseResolver.GetElementName(strat.EraDefinition, string.Empty) + ")" : string.Empty));
            metaBp.SimpleLines.Add("NeedToBeUnlocked: " + (strat.NeedToBeUnlocked ? "true" : "false"));
            metaBp.SimpleLines.Add("TradeBaseLicenceCost: " + strat.TradeBaseLicenceCost.ToString(CultureInfo.InvariantCulture));
            Descriptor stratDesc = FindInDatabase<Descriptor>(stratName);
            if (stratDesc != null) metaBp.DescriptorNames.Add(DefinitionDatabaseResolver.GetElementName(stratDesc, stratName));
            res.Groups.Add(metaBp);

            var unitBp = NewBp("UnlockedUnits", "Units requiring " + res.LocalizedName, "Databases.GetDatabase<ConstructibleDefinition>(false)");
            var buildBp = NewBp("UnlockedConstructibles", "Districts/Buildings requiring " + res.LocalizedName, "Databases.GetDatabase<ConstructibleDefinition>(false)");
            if (Databases.GetDatabase<ConstructibleDefinition>(false) is IDatabase<ConstructibleDefinition> cDb)
            {
                foreach (ConstructibleDefinition c in cDb)
                {
                    if (c == null || c.IsObsolete || c.IsScenarioObsolete || !IsSocietyDlcActive(c.DLCPrerequisite) || c.ResourceAccessPrerequisites == null) continue;
                    for (int i = 0; i < c.ResourceAccessPrerequisites.Length; i++)
                    {
                        ResourceAccessPrerequisite req = c.ResourceAccessPrerequisites[i];
                        if (req.Resource != strat.ResourceType) continue;
                        string cName = DefinitionDatabaseResolver.GetElementName(c, string.Empty);
                        string cLoc = DefinitionDatabaseResolver.LocalizeDefinitionName(cName);
                        string line = (string.Equals(cLoc, cName, StringComparison.OrdinalIgnoreCase) ? cName : cLoc + " (" + cName + ")") + " [requires " + FormatResourcePrereqQty(req) + "]";
                        DefinitionResponse.AddUnique(c is UnitDefinition ? unitBp.SimpleLines : buildBp.SimpleLines, line);
                        break;
                    }
                }
            }
            if (unitBp.SimpleLines.Count > 0) res.Groups.Add(unitBp);
            if (buildBp.SimpleLines.Count > 0) res.Groups.Add(buildBp);
            resolved = res;
            return true;
        }

        // ---- 7. Static Constructible/District Metadata & City-Context Gain Preview ----
        private static void AddInfrastructureGainPreview(PrepareResult result, SettlementImprovementDefinition improvement, int empireIndex)
        {
            try
            {
                List<PropertyBreakdownLineDto> gains = SandboxTooltipEvaluators.ExtractInfrastructureGainPreview(empireIndex, result.ContextCityGuid, improvement);
                if (gains == null) { DefinitionResponse.AddWarning(result.Warnings, "CityImprovementGainsUnavailable"); return; }
                var group = new DefinitionEffectGroupDto
                {
                    Context = "ContextCity", Label = "City-context FIMS gains",
                    EngineSource = "SimulationEvaluator.Evaluate(RequestSettlementImprovementGainsEvaluation)", CityGains = gains
                };
                foreach (var gain in gains) group.SimpleEffectLines.Add(gain.Label);
                group.TotalLines = group.SimpleEffectLines.Count;
                result.PrecomputedGroups.Add(group);
            }
            catch (Exception) { DefinitionResponse.AddWarning(result.Warnings, "ContextCityGainPreviewUnavailable"); }
        }

        private static void AddConstructibleMetadataGroup(PrepareResult result, ConstructibleDefinition definition, int viewer)
        {
            if (result == null || definition == null) return;
            var group = new DefinitionEffectGroupDto
            {
                Context = "ConstructibleMetadata", Label = "Constructible cost and placement metadata",
                EngineSource = "Databases.GetDatabase<ConstructibleDefinition>(false)"
            };
            group.SimpleEffectLines.Add("ConstructibleType: " + definition.ConstructibleType + " | Category: " + definition.Category);
            ProductionCostDefinition cost = definition.ProductionCostDefinition;
            string costRpn = DefinitionDatabaseResolver.SafeElementName(cost.RpnDefinitionReference);
            if (cost.Type != ProductionCostType.None)
                group.SimpleEffectLines.Add("ProductionCost: Type=" + cost.Type + (!string.IsNullOrEmpty(costRpn)
                    ? ", FormulaRpn=" + costRpn
                    : (cost.Constant > 0 ? ", BaseConstant=" + cost.Constant.ToString(CultureInfo.InvariantCulture) : string.Empty)));
            if (definition.Unicity != ConstructibleDefinition.UnicityFlags.Any) group.SimpleEffectLines.Add("Unicity: " + definition.Unicity);
            if (definition.Unlocker != null)
            {
                string unlockerName = DefinitionDatabaseResolver.GetElementName(definition.Unlocker, string.Empty);
                if (!string.IsNullOrEmpty(unlockerName)) group.Requirements.Add("UnlockedBy: " + unlockerName);
            }
            if (definition.EraOfUnlock != null)
                group.Requirements.Add("EraOfUnlock: Era " + definition.EraOfUnlock.EraIndex.ToString(CultureInfo.InvariantCulture) +
                    " (" + DefinitionDatabaseResolver.GetElementName(definition.EraOfUnlock, string.Empty) + ")");
            if (definition.MinimalPopulationPrerequisite > 0)
                group.Requirements.Add("MinimalPopulation: " + definition.MinimalPopulationPrerequisite.ToString(CultureInfo.InvariantCulture));
            if (definition.ResourceAccessPrerequisites != null)
                for (int i = 0; i < definition.ResourceAccessPrerequisites.Length; i++)
                    group.Requirements.Add("ResourcePrerequisite: " + definition.ResourceAccessPrerequisites[i].Resource + " (" + FormatResourcePrereqQty(definition.ResourceAccessPrerequisites[i]) + ")");

            if (definition is DistrictDefinition dist)
            {
                if (dist is ExtensionDistrictDefinition ext)
                {
                    if (ext.UnitSpawnType != UnitSpawnType.None) group.SimpleEffectLines.Add("UnitSpawnPoint: " + ext.UnitSpawnType);
                    if (ext.ExploitationRuleDefinition != null)
                    {
                        string fims = NativeFlags.Describe(ext.ExploitationRuleDefinition.ExploitedFIMS);
                        if (!string.IsNullOrEmpty(fims))
                            group.SimpleEffectLines.Add("Exploitation: FIMS=" + fims + ", DistanceMax=" + ext.ExploitationRuleDefinition.DistanceMax.ToString(CultureInfo.InvariantCulture));
                    }
                    var extFlags = new List<string>();
                    if (ext.ExtractResource) extFlags.Add("ExtractResource");
                    if (ext.AllowShipping) extFlags.Add("AllowShipping");
                    if (ext.ProvidesRail) extFlags.Add("ProvidesRail");
                    if (ext.ProvidesSecondaryRoad) extFlags.Add("ProvidesSecondaryRoad");
                    if (ext.IsEmblematic) extFlags.Add("Emblematic");
                    if (ext.IsWondrous) extFlags.Add("Wondrous");
                    if (extFlags.Count > 0) group.SimpleEffectLines.Add("DistrictAbilities: " + string.Join(", ", extFlags.ToArray()));
                }
                var defFlags = new List<string>();
                if (dist.IsFortified) defFlags.Add("Fortified");
                if (dist.IsImmuneToBombardment) defFlags.Add("ImmuneToBombardment");
                if (dist.ProtectAgainstStealthDetection) defFlags.Add("ProtectAgainstStealthDetection");
                if (dist.ProtectsNeighboursFromRansack) defFlags.Add("ProtectsNeighboursFromRansack");
                if (NativeValue.Exact(dist.ZoneOfControlDistance) is decimal zoc && zoc > 0m) defFlags.Add("ZoC=" + zoc.ToString(CultureInfo.InvariantCulture));
                if (defFlags.Count > 0) group.SimpleEffectLines.Add("DefenseProperties: " + string.Join(", ", defFlags.ToArray()));
                AppendDistrictPlacementPrerequisites(dist, group.Requirements, viewer);
            }
            group.TotalLines = group.SimpleEffectLines.Count;
            if (group.SimpleEffectLines.Count + group.Requirements.Count > 0) result.PrecomputedGroups.Add(group);
        }

        private static void AppendDistrictPlacementPrerequisites(DistrictDefinition dist, List<string> reqs, int viewer)
        {
            reqs.Add("BoroughPlacement: " + dist.BoroughPrerequisite.ExtensionRules + (dist.AllowBoroughExtension ? " (extends borough)" : " (does not extend borough)"));
            if (dist.TerrainPrerequisite.Constraint != TerrainPrerequisite.TerrainConstraint.None && dist.TerrainPrerequisite.TerrainTypes != null && dist.TerrainPrerequisite.TerrainTypes.Length > 0)
                reqs.Add("Terrain(" + dist.TerrainPrerequisite.Constraint + "): " + JoinStaticStrings(dist.TerrainPrerequisite.TerrainTypes));
            if (dist.MountainPrerequisite.Constraint != MountainPrerequisite.MountainConstraint.NoConstraint) reqs.Add("Mountain: " + dist.MountainPrerequisite.Constraint);
            if (dist.RiverPrerequisite.Constraint != RiverPrerequisite.RiverConstraint.NoConstraint) reqs.Add("River: " + dist.RiverPrerequisite.Constraint);
            if (dist.CliffPrerequisite.Constraint != CliffPrerequisite.CliffConstraint.NoConstraint) reqs.Add("Cliff: " + dist.CliffPrerequisite.Constraint);
            if (dist.TerritoryTypePrerequisite.IsOceanic != TerritoryTypePrerequisite.TerritoryTypeConstraint.NoConstraint) reqs.Add("OceanicTerritory: " + dist.TerritoryTypePrerequisite.IsOceanic);
            if (dist.PointOfInterestPrerequisite.Constraint != PointOfInterestPrerequisite.POIConstraint.None)
            { string poiNames = JoinStaticStrings(dist.PointOfInterestPrerequisite.PointOfInterestNames); reqs.Add("POI: " + dist.PointOfInterestPrerequisite.Constraint + (poiNames.Length > 0 ? " [" + poiNames + "]" : string.Empty)); }
            if (dist.BiomePrerequisite.Constraint != BiomePrerequisite.BiomeConstraint.None && dist.BiomePrerequisite.BiomeNames != null && dist.BiomePrerequisite.BiomeNames.Length > 0)
                reqs.Add("Biome(" + dist.BiomePrerequisite.Constraint + "): " + JoinStaticStrings(dist.BiomePrerequisite.BiomeNames));
            if (dist.PlacementPolicies != Amplitude.Mercury.Data.AI.DistrictPlacementPolicies.None) reqs.Add("PlacementPolicies: " + NativeFlags.Describe(dist.PlacementPolicies));
            AppendExtendedDistrictPlacementPrerequisites(dist, reqs);
            if (dist is NationalProjectDefinition stage)
                AppendNationalProjectExclusionRadiusLine(stage,viewer,reqs);
        }

        private static void AddUnitAbilitiesNote(PreparedGroup statsGroup, UnitDefinition definition)
        {
            if (statsGroup == null || definition == null) return;
            if (statsGroup.UnitStats != null) statsGroup.UnitStats.AddUnitPopCost(UnitPropertiesSnapshot.ReadUnitPopCost(definition));
            if (!StaticString.IsNullOrEmpty(definition.UnitClassName)) statsGroup.Notes.Add("UnitClass: " + definition.UnitClassName);
            if (definition.UnitAbilities == null || definition.UnitAbilities.Length == 0) return;
            var names = new List<string>();
            for (int i = 0; i < definition.UnitAbilities.Length; i++)
                if (definition.UnitAbilities[i] != null) { string n = DefinitionDatabaseResolver.GetElementName(definition.UnitAbilities[i], string.Empty); if (!string.IsNullOrEmpty(n)) DefinitionResponse.AddUnique(names, n); }
            if (names.Count > 0) statsGroup.Notes.Add("UnitAbilities (inspectable via definitionType=unitAbility): " + string.Join(", ", names.ToArray()));
        }

        // ---- Status Helpers ----
        private static readonly string[] KnownStatusPrefixes =
        {
            "Status_City_", "Status_Settlement_", "Status_Unit_", "Status_UnitCollection_",
            "Status_Army_", "Status_District_", "Status_Territory_", "Status_Empire_", "Status_Battle_", "Status_"
        };

        private static string ExtractStatusDomain(string defName)
        {
            if (string.IsNullOrEmpty(defName) || !defName.StartsWith("Status_", StringComparison.OrdinalIgnoreCase)) return "Other";
            int second = defName.IndexOf('_', 7);
            return second > 7 ? defName.Substring(7, second - 7) : "General";
        }

        private static string StripStatusPrefix(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            if (raw.StartsWith("StatusCategory_", StringComparison.OrdinalIgnoreCase))
                return StripStatusPrefix("Status_" + raw.Substring(15));
            for (int i = 0; i < KnownStatusPrefixes.Length; i++)
                if (raw.StartsWith(KnownStatusPrefixes[i], StringComparison.OrdinalIgnoreCase))
                    return raw.Substring(KnownStatusPrefixes[i].Length);
            return raw;
        }

        private static string CompactStatusKey(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            var chars = new char[raw.Length]; int len = 0;
            for (int i = 0; i < raw.Length; i++) if (char.IsLetterOrDigit(raw[i])) chars[len++] = char.ToLowerInvariant(raw[i]);
            return new string(chars, 0, len);
        }

        private static string ResolveStatusLocalizedTitle(StatusDefinition stDef, string defName)
        {
            if (stDef != null)
            {
                UIMapper m = FindUiMapper(DefinitionDatabaseResolver.SafeElementName(stDef.Category), defName);
                if (m != null) { string t = LocalizeUiField(m.Title); if (!string.IsNullOrEmpty(t)) return t; }
                string descName = DefinitionDatabaseResolver.SafeElementName(stDef.Descriptor);
                UIMapper dm = !string.IsNullOrEmpty(descName) ? FindUiMapper(descName, null) : null;
                if (dm != null) { string dt = LocalizeUiField(dm.Title); if (!string.IsNullOrEmpty(dt)) return dt; }
            }
            return DefinitionDatabaseResolver.LocalizeDefinitionName(defName);
        }

        private static string BuildStatusNotFoundMessage(string requestedName, string defaultMessage)
        {
            IDatabase<StatusDefinition> stDb = Databases.GetDatabase<StatusDefinition>(false);
            if (stDb == null) return defaultMessage;
            string reqStem = CompactStatusKey(StripStatusPrefix(requestedName ?? string.Empty));
            var matchesByDomain = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            var fallbackByDomain = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (StatusDefinition item in stDb)
            {
                if (item == null) continue;
                string name = DefinitionDatabaseResolver.GetElementName(item, string.Empty);
                if (string.IsNullOrEmpty(name)) continue;
                string domain = ExtractStatusDomain(name), loc = ResolveStatusLocalizedTitle(item, name);
                string label = !string.IsNullOrEmpty(loc) && !string.Equals(loc, name, StringComparison.OrdinalIgnoreCase) ? name + " (\"" + loc + "\")" : name;
                if (!fallbackByDomain.ContainsKey(domain)) fallbackByDomain[domain] = label;
                if (reqStem.Length >= 3 && (CompactStatusKey(name).IndexOf(reqStem, StringComparison.Ordinal) >= 0 || CompactStatusKey(loc).IndexOf(reqStem, StringComparison.Ordinal) >= 0))
                {
                    if (!matchesByDomain.TryGetValue(domain, out List<string> list)) { list = new List<string>(); matchesByDomain[domain] = list; }
                    if (list.Count < 4) list.Add(label);
                }
            }
            var suggestions = new List<string>(12);
            for (int r = 0; r < 3 && suggestions.Count < 8; r++)
                foreach (var kv in matchesByDomain)
                    if (r < kv.Value.Count && suggestions.Count < 8) DefinitionResponse.AddUnique(suggestions, kv.Value[r]);
            foreach (var kv in fallbackByDomain)
                if (suggestions.Count < 12) DefinitionResponse.AddUnique(suggestions, kv.Value);
            return suggestions.Count == 0 ? defaultMessage
                : defaultMessage + " Live StatusDefinitions across domains (Unit/Army/City/District/Territory/Empire): " +
                  string.Join(", ", suggestions.ToArray()) + " (pass an exact DefinitionName or localized status title).";
        }
    }
}
