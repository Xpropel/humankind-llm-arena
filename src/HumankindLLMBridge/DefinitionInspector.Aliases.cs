using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Data.Simulation.Prerequisites;
using Amplitude.Mercury.Data.World;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.UI;
using HumankindArena.Contracts;
using UIMapper = Amplitude.UI.UIMapper;

namespace HumankindLLMBridge
{
    internal static partial class DefinitionInspector
    {
        // ---- Shared UIMapper & Formatting Helpers ----
        private static void AppendDiplomaticAbilityFacetLines(DiplomaticAbility mask, List<string> simpleLines, List<string> notes)
        {
            if (mask == DiplomaticAbility.None) return;
            ulong maskBits = (ulong)mask;
            string flagDesc = NativeFlags.Describe(mask);
            if (!string.IsNullOrEmpty(flagDesc)) notes.Add("DiplomaticAbilityFlags=" + flagDesc);
            IDatabase<UIMapper> uiDb = Databases.GetDatabase<UIMapper>(false);
            if (uiDb == null) return;
            foreach (UIMapper mapper in uiDb)
            {
                if (!(mapper is DiplomaticAbilityUIMapper abilityMapper) || abilityMapper.Facets == null) continue;
                for (int i = 0; i < abilityMapper.Facets.Length; i++)
                {
                    DiplomaticAbilityUIMapper.Facet facet = abilityMapper.Facets[i];
                    ulong fBits = unchecked((ulong)facet.DiplomaticAbility);
                    if (fBits == 0UL || (maskBits & fBits) != fBits) continue;
                    string title = LocalizeUiField(facet.Title), desc = LocalizeUiField(facet.Description);
                    string line = !string.IsNullOrEmpty(title) && !string.IsNullOrEmpty(desc) ? title + ": " + desc : (!string.IsNullOrEmpty(desc) ? desc : title);
                    if (!string.IsNullOrEmpty(line)) DefinitionResponse.AddUnique(simpleLines, line);
                }
            }
        }

        private static UIMapper FindUiMapper(string primaryKey, string secondaryKey)
        {
            IDatabase<UIMapper> uiDb = Databases.GetDatabase<UIMapper>(false);
            if (uiDb == null) return null;
            if (!string.IsNullOrEmpty(primaryKey) && uiDb.TryGetValue(new StaticString(primaryKey), out UIMapper m1) && m1 != null) return m1;
            if (!string.IsNullOrEmpty(secondaryKey) && uiDb.TryGetValue(new StaticString(secondaryKey), out UIMapper m2) && m2 != null) return m2;
            return null;
        }

        private static string ResolveUiTitleOrFallback(UIMapper mapper, string fallbackName)
        {
            string title = mapper != null ? LocalizeUiField(mapper.Title) : string.Empty;
            return !string.IsNullOrEmpty(title) ? title : DefinitionDatabaseResolver.LocalizeDefinitionName(fallbackName);
        }

        private static void AppendUiMapperLines(UIMapper mapper, List<string> target)
        { if (mapper != null && target != null) { string desc = LocalizeUiField(mapper.Description); if (!string.IsNullOrEmpty(desc)) DefinitionResponse.AddUnique(target, desc); } }

        private static string LocalizeUiField(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string key = raw.Trim(), cleaned = MatchRulesExtractor.CleanRichText(LocalizationResolver.LocalizeKey(key, key)) ?? string.Empty;
            return cleaned.StartsWith("%", StringComparison.Ordinal) ? string.Empty : cleaned;
        }

        private static string FormatResourcePrereqQty(ResourceAccessPrerequisite req)
        {
            float? val = NativeValue.Reading(req.ConstantValue);
            string vStr = val.HasValue ? val.Value.ToString("0.##", CultureInfo.InvariantCulture) : "unknown";
            return string.Equals(req.ConstantType.ToString(), "OverallDepositsPercentage", StringComparison.Ordinal) ? vStr + "% world deposits" : vStr + " deposit(s)";
        }

        private static string JoinStaticStrings(StaticString[] items)
        {
            if (items == null || items.Length == 0) return string.Empty;
            var list = new List<string>(items.Length);
            for (int i = 0; i < items.Length; i++) if (!StaticString.IsNullOrEmpty(items[i])) list.Add(items[i].ToString());
            return string.Join(", ", list.ToArray());
        }

        private static void AppendStaticRpnNote(List<string> notes, string label, FieldInfo field)
        { try { if (field?.GetValue(null) is StaticString ss && !StaticString.IsNullOrEmpty(ss)) notes.Add(label + ": " + ss); } catch { CaptureDiagnostics.Unavailable(); } }

        private static readonly string[] UnitAbilityAliasPrefixes =
        {
            "UnitAbility_", "BattleAbility_", "UnitSpecialty_", "Status_Unit_",
            "UnitTagAsAbility_", "UnitTagAsAbility", "Ability_"
        };

        private static readonly string[] TerrainAliasPrefixes =
        {
            "TerrainType_", "Terrain_", "Biome_", "POI_"
        };

        private static readonly string[] GrievanceAliasPrefixes =
        {
            "DiplomaticGrievanceType_", "DiplomaticGrievanceType",
            "DiplomaticGrievance_", "DiplomaticGrievance",
            "GrievanceType_", "Grievance_"
        };

        private static string CompactAliasKey(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            var chars = new char[raw.Length];
            int len = 0;
            for (int i = 0; i < raw.Length; i++)
                if (char.IsLetterOrDigit(raw[i])) chars[len++] = char.ToLowerInvariant(raw[i]);
            return new string(chars, 0, len);
        }

        private static string StripAnyPrefix(string raw, string[] prefixes)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            for (int i = 0; i < prefixes.Length; i++)
                if (raw.StartsWith(prefixes[i], StringComparison.OrdinalIgnoreCase))
                    return raw.Substring(prefixes[i].Length);
            return raw;
        }

        private static string StripTrailingLevelSuffix(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            int idx = raw.LastIndexOf("_Level", StringComparison.OrdinalIgnoreCase);
            if (idx <= 0) return raw;
            for (int i = idx + 6; i < raw.Length; i++)
                if (!char.IsDigit(raw[i])) return raw;
            return idx + 6 < raw.Length ? raw.Substring(0, idx) : raw;
        }

        private static string DeriveUnitAbilityAltCompact(string compact)
        {
            if (string.IsNullOrEmpty(compact)) return string.Empty;
            if (compact == "artillerystrike") return "artillery";
            if (compact == "decoy" || compact == "createarmydecoy") return "armydecoy";
            if (compact.Length > 6 && compact.EndsWith("strike", StringComparison.Ordinal))
                return compact.Substring(0, compact.Length - 6);
            return string.Empty;
        }

        private static bool HasUnitAbilityContent(UnitAbility ua)
        {
            if (ua == null) return false;
            return ua.TagAsAbility != UnitTagAsAbility.None ||
                   NativeFlags.Bits(ua.MovementAbility) != 0UL ||
                   NativeFlags.Bits(ua.PathfindingFlags) != 0UL ||
                   DefinitionDatabaseResolver.HasAnyReference(ua.DescriptorReferences) ||
                   DefinitionDatabaseResolver.HasAnyReference(ua.BattleAbilityReference);
        }

        private static bool MatchesLocalizedTitle(UIMapper mapper, string trimmed, string stem, string compact, string altCompact)
        {
            if (mapper == null) return false;
            string loc = LocalizeUiField(mapper.Title);
            if (string.IsNullOrEmpty(loc)) return false;
            if (string.Equals(loc, trimmed, StringComparison.OrdinalIgnoreCase) ||
                (stem.Length > 0 && string.Equals(loc, stem, StringComparison.OrdinalIgnoreCase)))
                return true;
            string locCompact = CompactAliasKey(loc);
            if (locCompact.Length == 0) return false;
            return (compact.Length > 0 && locCompact == compact) ||
                   (altCompact.Length > 0 && locCompact == altCompact);
        }

        private static bool FailAmbiguous(
            string dbLabel, string requestedName, List<string> candidates,
            out string failureReason, out string failureMessage)
        {
            failureReason = DefinitionInspectionCodes.FailureReasonDefinitionNotFound;
            var sorted = new List<string>(candidates != null ? candidates.Count : 0);
            if (candidates != null)
            {
                for (int i = 0; i < candidates.Count; i++)
                    DefinitionResponse.AddUnique(sorted, candidates[i]);
            }
            sorted.Sort(StringComparer.Ordinal);
            int cap = sorted.Count > 8 ? 8 : sorted.Count;
            var sample = new string[cap];
            for (int i = 0; i < cap; i++) sample[i] = sorted[i];
            string more = sorted.Count > cap ? " (+" + (sorted.Count - cap).ToString(CultureInfo.InvariantCulture) + " more)" : string.Empty;
            failureMessage = "AmbiguousDefinition: '" + requestedName + "' matched multiple " + dbLabel +
                             " entries. DidYouMean: " + string.Join(", ", sample) + more + ".";
            return false;
        }

        private static bool TryResolveResourceDefinitionNameFromL4(
            string rawName, out string resolvedName, out List<string> ambiguousCandidates)
        {
            resolvedName = (rawName ?? string.Empty).Trim();
            ambiguousCandidates = null;
            if (resolvedName.Length == 0) return true;
            if (FindInDatabase<ResourceDefinition>(resolvedName) is ResourceDefinition exact)
            {
                resolvedName = DefinitionDatabaseResolver.GetElementName(exact, resolvedName);
                return true;
            }

            IDatabase<ResourceDefinition> resDb = Databases.GetDatabase<ResourceDefinition>(false);
            if (resDb == null) return true;

            var byType = new List<string>();
            var byLocalized = new List<string>();
            foreach (ResourceDefinition item in resDb)
            {
                if (item == null) continue;
                string itemName = DefinitionDatabaseResolver.GetElementName(item, string.Empty);
                if (string.IsNullOrEmpty(itemName)) continue;
                if (string.Equals(item.ResourceType.ToString(), resolvedName, StringComparison.OrdinalIgnoreCase))
                    DefinitionResponse.AddUnique(byType, itemName);
                else if (string.Equals(DefinitionDatabaseResolver.LocalizeDefinitionName(itemName), resolvedName, StringComparison.OrdinalIgnoreCase))
                    DefinitionResponse.AddUnique(byLocalized, itemName);
            }

            List<string> winner = byType.Count > 0 ? byType : byLocalized;
            if (winner.Count == 1)
            {
                resolvedName = winner[0];
                return true;
            }
            if (winner.Count > 1)
            {
                ambiguousCandidates = winner;
                return false;
            }
            return true;
        }

        private static string ExtractExplicitUnitAbilityDomain(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            if (raw.StartsWith("UnitAbility_", StringComparison.OrdinalIgnoreCase)) return "UnitAbility";
            if (raw.StartsWith("BattleAbility_", StringComparison.OrdinalIgnoreCase)) return "BattleAbility";
            if (raw.StartsWith("UnitSpecialty_", StringComparison.OrdinalIgnoreCase)) return "UnitSpecialty";
            if (raw.StartsWith("Status_Unit_", StringComparison.OrdinalIgnoreCase)) return "StatusUnit";
            return string.Empty;
        }

        private static string ExtractExplicitTerrainDomain(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            if (raw.StartsWith("TerrainType_", StringComparison.OrdinalIgnoreCase)) return "TerrainType";
            if (raw.StartsWith("Biome_", StringComparison.OrdinalIgnoreCase)) return "Biome";
            if (raw.StartsWith("POI_", StringComparison.OrdinalIgnoreCase)) return "POI";
            return string.Empty;
        }

        private static UnitAbility FindUnitAbilityDynamic(string rawName, out List<string> ambiguousCandidates)
        {
            ambiguousCandidates = null;
            string trimmed = (rawName ?? string.Empty).Trim();
            if (trimmed.Length == 0) return null;
            string stem = StripAnyPrefix(trimmed, UnitAbilityAliasPrefixes);
            UnitAbility direct = FindInDatabase<UnitAbility>(trimmed) ??
                                 FindInDatabase<UnitAbility>("UnitAbility_" + stem);
            if (direct != null) return direct;

            IDatabase<UnitAbility> uaDb = Databases.GetDatabase<UnitAbility>(false);
            if (uaDb == null) return null;

            string compact = CompactAliasKey(stem);
            string altCompact = DeriveUnitAbilityAltCompact(compact);
            UnitAbility best = null;
            var bestNames = new List<string>();
            int bestScore = int.MaxValue;

            foreach (UnitAbility item in uaDb)
            {
                if (item == null) continue;
                string itemName = DefinitionDatabaseResolver.GetElementName(item, string.Empty);
                if (string.IsNullOrEmpty(itemName)) continue;
                string itemStem = StripAnyPrefix(itemName, UnitAbilityAliasPrefixes);
                string itemCompact = CompactAliasKey(itemStem);
                string tagCompact = item.TagAsAbility != UnitTagAsAbility.None
                    ? CompactAliasKey(item.TagAsAbility.ToString()) : string.Empty;

                int rank = int.MaxValue;
                if (compact.Length > 0 && itemCompact == compact) rank = 10;
                else if (compact.Length > 0 && tagCompact.Length > 0 && tagCompact == compact) rank = 15;
                else if (altCompact.Length > 0 && itemCompact == altCompact) rank = 20;
                else if (altCompact.Length > 0 && tagCompact.Length > 0 && tagCompact == altCompact) rank = 25;
                else if (stem.Length > 0 && itemName.EndsWith("_" + stem, StringComparison.OrdinalIgnoreCase)) rank = 30;
                else if (MatchesLocalizedTitle(FindUiMapper(itemName, null), trimmed, stem, compact, altCompact)) rank = 35;
                else
                {
                    string noLevelCompact = CompactAliasKey(StripTrailingLevelSuffix(itemStem));
                    if (compact.Length > 0 && noLevelCompact == compact) rank = 40;
                    else if (altCompact.Length > 0 && noLevelCompact == altCompact) rank = 45;
                }
                if (rank == int.MaxValue) continue;

                bool isPrototype = itemName.StartsWith("UnitAbility_Prototype_", StringComparison.OrdinalIgnoreCase);
                bool isCostMod = itemName.EndsWith("_CostModifier", StringComparison.OrdinalIgnoreCase);
                int score = rank * 10 + (isCostMod ? 6 : 0) + (isPrototype ? 4 : 0) + (HasUnitAbilityContent(item) ? 0 : 1);
                if (score < bestScore)
                { bestScore = score; best = item; bestNames.Clear(); bestNames.Add(itemName); }
                else if (score == bestScore)
                { DefinitionResponse.AddUnique(bestNames, itemName); }
            }
            if (bestNames.Count > 1) { ambiguousCandidates = bestNames; return null; }
            return best;
        }

        private static BattleAbilityDefinition FindBattleAbilityDynamic(string rawName, out List<string> ambiguousCandidates)
        {
            ambiguousCandidates = null;
            string trimmed = (rawName ?? string.Empty).Trim();
            if (trimmed.Length == 0) return null;
            string stem = StripAnyPrefix(trimmed, UnitAbilityAliasPrefixes);
            BattleAbilityDefinition direct = FindInDatabase<BattleAbilityDefinition>(trimmed) ??
                                             FindInDatabase<BattleAbilityDefinition>("BattleAbility_" + stem);
            if (direct != null) return direct;

            IDatabase<BattleAbilityDefinition> baDb = Databases.GetDatabase<BattleAbilityDefinition>(false);
            if (baDb == null) return null;

            string compact = CompactAliasKey(stem);
            string altCompact = DeriveUnitAbilityAltCompact(compact);
            BattleAbilityDefinition best = null;
            var bestNames = new List<string>();
            int bestRank = int.MaxValue;

            foreach (BattleAbilityDefinition item in baDb)
            {
                if (item == null) continue;
                string itemName = DefinitionDatabaseResolver.GetElementName(item, string.Empty);
                if (string.IsNullOrEmpty(itemName)) continue;
                string itemStem = StripAnyPrefix(itemName, UnitAbilityAliasPrefixes);
                string itemCompact = CompactAliasKey(itemStem);
                string tagCompact = item.BattleTagAsAbility != BattleTagAsAbility.None
                    ? CompactAliasKey(item.BattleTagAsAbility.ToString()) : string.Empty;

                int rank = int.MaxValue;
                if (compact.Length > 0 && itemCompact == compact) rank = 10;
                else if (compact.Length > 0 && tagCompact.Length > 0 && tagCompact == compact) rank = 15;
                else if (altCompact.Length > 0 && itemCompact == altCompact) rank = 20;
                else if (MatchesLocalizedTitle(FindUiMapper(itemName, null), trimmed, stem, compact, altCompact)) rank = 30;
                if (rank == int.MaxValue) continue;

                if (rank < bestRank)
                { bestRank = rank; best = item; bestNames.Clear(); bestNames.Add(itemName); }
                else if (rank == bestRank)
                { DefinitionResponse.AddUnique(bestNames, itemName); }
            }
            if (bestNames.Count > 1) { ambiguousCandidates = bestNames; return null; }
            return best;
        }

        private static bool TryResolveUnitSpecialtyDynamic(string rawName, out ResolvedSocietyDefinition resolved, out List<string> ambiguousCandidates)
        {
            resolved = null;
            ambiguousCandidates = null;
            string trimmed = (rawName ?? string.Empty).Trim();
            if (trimmed.Length == 0) return false;
            string stem = StripAnyPrefix(trimmed, UnitAbilityAliasPrefixes);
            string compact = CompactAliasKey(stem);
            string altCompact = DeriveUnitAbilityAltCompact(compact);

            UnitSpecialty spec = FindInDatabase<UnitSpecialty>(trimmed) ??
                                 FindInDatabase<UnitSpecialty>("UnitSpecialty_" + stem);
            if (spec == null && Databases.GetDatabase<UnitSpecialty>(false) is IDatabase<UnitSpecialty> specDb)
            {
                var bestNames = new List<string>();
                int bestRank = int.MaxValue;
                foreach (UnitSpecialty item in specDb)
                {
                    if (item == null) continue;
                    string itemName = DefinitionDatabaseResolver.GetElementName(item, string.Empty);
                    if (string.IsNullOrEmpty(itemName)) continue;
                    string itemStem = StripAnyPrefix(itemName, UnitAbilityAliasPrefixes);
                    string itemCompact = CompactAliasKey(itemStem);
                    string noLevelCompact = CompactAliasKey(StripTrailingLevelSuffix(itemStem));

                    int rank = int.MaxValue;
                    if (compact.Length > 0 && itemCompact == compact) rank = 10;
                    else if (compact.Length > 0 && noLevelCompact == compact) rank = 15;
                    else if (altCompact.Length > 0 && (itemCompact == altCompact || noLevelCompact == altCompact)) rank = 20;
                    else if (MatchesLocalizedTitle(FindUiMapper(itemName, null), trimmed, stem, compact, altCompact)) rank = 25;
                    if (rank == int.MaxValue) continue;

                    if (rank < bestRank)
                    { bestRank = rank; spec = item; bestNames.Clear(); bestNames.Add(itemName); }
                    else if (rank == bestRank)
                    { DefinitionResponse.AddUnique(bestNames, itemName); }
                }
                if (bestNames.Count > 1) { ambiguousCandidates = bestNames; return false; }
            }
            if (spec == null) return false;

            string specName = DefinitionDatabaseResolver.GetElementName(spec, trimmed);
            UIMapper mapper = FindUiMapper(specName, trimmed);
            var res = new ResolvedSocietyDefinition { ResolvedName = specName, LocalizedName = ResolveUiTitleOrFallback(mapper, specName) };
            var bp = NewBp("UnitSpecialty", "Unit specialty: " + res.LocalizedName, "Databases.GetDatabase<UnitSpecialty>(false)");
            AppendUiMapperLines(mapper, bp.SimpleLines);
            res.Groups.Add(bp);

            if (spec.AbilityReferences != null)
            {
                for (int i = 0; i < spec.AbilityReferences.Length; i++)
                {
                    string uaName = DefinitionDatabaseResolver.SafeElementName(spec.AbilityReferences[i]);
                    if (string.IsNullOrEmpty(uaName)) continue;
                    UnitAbility ua = FindInDatabase<UnitAbility>(uaName);
                    if (ua != null) AppendUnitAbilityGroups(res, ua, uaName, null);
                    else bp.Notes.Add("AbilityReference: " + uaName);
                }
            }
            resolved = res;
            return true;
        }

        private static void AppendUnitAbilityGroups(ResolvedSocietyDefinition res, UnitAbility ua, string uaName, string secondaryMapperKey)
        {
            UIMapper mapper = FindUiMapper(uaName, secondaryMapperKey);
            var bp = NewBp("UnitAbility", "Unit ability: " + ResolveUiTitleOrFallback(mapper, uaName), "Databases.GetDatabase<UnitAbility>(false)");
            bp.DescriptorReferences = ua.DescriptorReferences;
            AppendUiMapperLines(mapper, bp.SimpleLines);
            if (ua.TagAsAbility != UnitTagAsAbility.None) bp.SimpleLines.Add("TagAsAbility: " + ua.TagAsAbility);
            if (NativeFlags.Bits(ua.MovementAbility) != 0UL) bp.SimpleLines.Add("MovementAbility: " + NativeFlags.Describe(ua.MovementAbility));
            if (NativeFlags.Bits(ua.PathfindingFlags) != 0UL) bp.SimpleLines.Add("PathfindingFlags: " + NativeFlags.Describe(ua.PathfindingFlags));
            res.Groups.Add(bp);
            if (ua.BattleAbilityReference == null) return;
            for (int i = 0; i < ua.BattleAbilityReference.Length; i++)
            {
                string baName = DefinitionDatabaseResolver.SafeElementName(ua.BattleAbilityReference[i]);
                if (string.IsNullOrEmpty(baName)) continue;
                BattleAbilityDefinition ba = FindInDatabase<BattleAbilityDefinition>(baName);
                if (ba != null) res.Groups.Add(BuildBattleAbilityBlueprint(ba, baName));
                else bp.Notes.Add("BattleAbilityReference: " + baName);
            }
        }

        private static string BuildUnitAbilityNotFoundMessage(string requestedName)
        {
            string baseMsg = "No UnitAbility, UnitSpecialty, or BattleAbilityDefinition '" + requestedName + "' was found in the loaded game databases.";
            string reqKey = CompactAliasKey(StripAnyPrefix(requestedName ?? string.Empty, UnitAbilityAliasPrefixes));
            var matches = new List<string>(12);
            var fallback = new List<string>(12);
            if (Databases.GetDatabase<UnitAbility>(false) is IDatabase<UnitAbility> uaDb)
            {
                foreach (UnitAbility item in uaDb)
                {
                    if (item == null) continue;
                    string n = DefinitionDatabaseResolver.GetElementName(item, string.Empty);
                    if (string.IsNullOrEmpty(n) || n.StartsWith("UnitAbility_Prototype_", StringComparison.OrdinalIgnoreCase)) continue;
                    string label = item.TagAsAbility != UnitTagAsAbility.None ? n + " (Tag=" + item.TagAsAbility + ")" : n;
                    if (fallback.Count < 8) DefinitionResponse.AddUnique(fallback, label);
                    if (reqKey.Length >= 3 && (CompactAliasKey(n).IndexOf(reqKey, StringComparison.Ordinal) >= 0 ||
                        (item.TagAsAbility != UnitTagAsAbility.None && CompactAliasKey(item.TagAsAbility.ToString()).IndexOf(reqKey, StringComparison.Ordinal) >= 0)))
                        if (matches.Count < 8) DefinitionResponse.AddUnique(matches, label);
                }
            }
            if (Databases.GetDatabase<BattleAbilityDefinition>(false) is IDatabase<BattleAbilityDefinition> baDb)
            {
                foreach (BattleAbilityDefinition item in baDb)
                {
                    if (item == null) continue;
                    string n = DefinitionDatabaseResolver.GetElementName(item, string.Empty);
                    if (string.IsNullOrEmpty(n)) continue;
                    if (fallback.Count < 12) DefinitionResponse.AddUnique(fallback, n);
                    if (reqKey.Length >= 3 && CompactAliasKey(n).IndexOf(reqKey, StringComparison.Ordinal) >= 0 && matches.Count < 10)
                        DefinitionResponse.AddUnique(matches, n);
                }
            }
            var suggestions = matches.Count > 0 ? matches : fallback;
            return suggestions.Count == 0 ? baseMsg
                : baseMsg + " Live UnitAbility/BattleAbility names: " + string.Join(", ", suggestions.ToArray()) + ".";
        }

        private static TerrainTypeDefinition FindTerrainTypeDynamic(string rawName, out List<string> ambiguousCandidates)
        {
            ambiguousCandidates = null;
            string trimmed = (rawName ?? string.Empty).Trim();
            if (trimmed.Length == 0) return null;
            string stem = StripAnyPrefix(trimmed, TerrainAliasPrefixes);
            TerrainTypeDefinition direct = FindInDatabase<TerrainTypeDefinition>(trimmed) ??
                                           FindInDatabase<TerrainTypeDefinition>("TerrainType_" + stem);
            if (direct != null) return direct;

            IDatabase<TerrainTypeDefinition> db = Databases.GetDatabase<TerrainTypeDefinition>(false);
            if (db == null) return null;

            string compact = CompactAliasKey(stem);
            TerrainTypeDefinition best = null;
            var bestNames = new List<string>();
            int bestRank = int.MaxValue;
            foreach (TerrainTypeDefinition item in db)
            {
                if (item == null) continue;
                string itemName = DefinitionDatabaseResolver.GetElementName(item, string.Empty);
                if (string.IsNullOrEmpty(itemName)) continue;
                string itemCompact = CompactAliasKey(StripAnyPrefix(itemName, TerrainAliasPrefixes));

                int rank = int.MaxValue;
                if (compact.Length > 0 && itemCompact == compact) rank = 10;
                else if (MatchesLocalizedTitle(FindUiMapper(itemName, null), trimmed, stem, compact, string.Empty)) rank = 20;
                if (rank == int.MaxValue) continue;

                if (rank < bestRank)
                { bestRank = rank; best = item; bestNames.Clear(); bestNames.Add(itemName); }
                else if (rank == bestRank)
                { DefinitionResponse.AddUnique(bestNames, itemName); }
            }
            if (bestNames.Count > 1) { ambiguousCandidates = bestNames; return null; }
            return best;
        }

        private static BiomeDefinition FindBiomeDynamic(string rawName, out List<string> ambiguousCandidates)
        {
            ambiguousCandidates = null;
            string trimmed = (rawName ?? string.Empty).Trim();
            if (trimmed.Length == 0) return null;
            string stem = StripAnyPrefix(trimmed, TerrainAliasPrefixes);
            BiomeDefinition direct = FindInDatabase<BiomeDefinition>(trimmed) ??
                                     FindInDatabase<BiomeDefinition>("Biome_" + stem);
            if (direct != null) return direct;

            IDatabase<BiomeDefinition> db = Databases.GetDatabase<BiomeDefinition>(false);
            if (db == null) return null;

            string compact = CompactAliasKey(stem);
            BiomeDefinition best = null;
            var bestNames = new List<string>();
            int bestRank = int.MaxValue;
            foreach (BiomeDefinition item in db)
            {
                if (item == null) continue;
                string itemName = DefinitionDatabaseResolver.GetElementName(item, string.Empty);
                if (string.IsNullOrEmpty(itemName)) continue;
                string itemCompact = CompactAliasKey(StripAnyPrefix(itemName, TerrainAliasPrefixes));

                int rank = int.MaxValue;
                if (compact.Length > 0 && itemCompact == compact) rank = 10;
                else if (MatchesLocalizedTitle(FindUiMapper(itemName, null), trimmed, stem, compact, string.Empty)) rank = 20;
                if (rank == int.MaxValue) continue;

                if (rank < bestRank)
                { bestRank = rank; best = item; bestNames.Clear(); bestNames.Add(itemName); }
                else if (rank == bestRank)
                { DefinitionResponse.AddUnique(bestNames, itemName); }
            }
            if (bestNames.Count > 1) { ambiguousCandidates = bestNames; return null; }
            return best;
        }

        private static bool TryResolveNaturalModifierPoi(string rawName, out ResolvedSocietyDefinition resolved, out List<string> ambiguousCandidates)
        {
            resolved = null;
            ambiguousCandidates = null;
            string trimmed = (rawName ?? string.Empty).Trim();
            if (trimmed.Length == 0) return false;
            string stem = StripAnyPrefix(trimmed, TerrainAliasPrefixes);
            string compact = CompactAliasKey(stem);

            PointOfInterestDefinition poi = FindInDatabase<PointOfInterestDefinition>(trimmed);
            if (poi is ResourceDepositDefinition) poi = null;
            if (poi == null)
            {
                PointOfInterestDefinition prefixed = FindInDatabase<PointOfInterestDefinition>("POI_" + stem);
                if (prefixed != null && !(prefixed is ResourceDepositDefinition)) poi = prefixed;
            }
            if (poi == null && Databases.GetDatabase<PointOfInterestDefinition>(false) is IDatabase<PointOfInterestDefinition> poiDb)
            {
                var bestNames = new List<string>();
                int bestRank = int.MaxValue;
                foreach (PointOfInterestDefinition item in poiDb)
                {
                    if (item == null || item is ResourceDepositDefinition) continue;
                    string itemName = DefinitionDatabaseResolver.GetElementName(item, string.Empty);
                    if (string.IsNullOrEmpty(itemName)) continue;
                    string itemCompact = CompactAliasKey(StripAnyPrefix(itemName, TerrainAliasPrefixes));

                    int rank = int.MaxValue;
                    if (compact.Length > 0 && itemCompact == compact) rank = 10;
                    else if (MatchesLocalizedTitle(FindUiMapper(itemName, null), trimmed, stem, compact, string.Empty)) rank = 20;
                    if (rank == int.MaxValue) continue;

                    if (rank < bestRank)
                    { bestRank = rank; poi = item; bestNames.Clear(); bestNames.Add(itemName); }
                    else if (rank == bestRank)
                    { DefinitionResponse.AddUnique(bestNames, itemName); }
                }
                if (bestNames.Count > 1) { ambiguousCandidates = bestNames; return false; }
            }
            if (poi == null) return false;

            string pName = DefinitionDatabaseResolver.GetElementName(poi, trimmed);
            UIMapper mapper = FindUiMapper(pName, trimmed);
            var res = new ResolvedSocietyDefinition { ResolvedName = pName, LocalizedName = ResolveUiTitleOrFallback(mapper, pName) };
            AppendTerrainBlueprints(res, poi, pName, mapper);
            if (res.Groups.Count > 0)
            {
                res.Groups[0].SimpleLines.Add("BlockVision: " + (poi.BlockVision ? "true" : "false"));
                if (NativeFlags.Bits(poi.BattleTileTypeFlag) != 0UL)
                    res.Groups[0].SimpleLines.Add("BattleTileTypeFlag: " + NativeFlags.Describe(poi.BattleTileTypeFlag));
            }
            resolved = res;
            return true;
        }

        private static string BuildTerrainNotFoundMessage(string requestedName)
        {
            string baseMsg = "No TerrainTypeDefinition, BiomeDefinition, or natural modifier POI '" + requestedName + "' was found in the loaded game databases.";
            var names = new List<string>(24);
            if (Databases.GetDatabase<TerrainTypeDefinition>(false) is IDatabase<TerrainTypeDefinition> tDb)
                foreach (TerrainTypeDefinition item in tDb)
                    if (item != null) { string n = DefinitionDatabaseResolver.GetElementName(item, string.Empty); if (!string.IsNullOrEmpty(n)) DefinitionResponse.AddUnique(names, n); }
            if (Databases.GetDatabase<BiomeDefinition>(false) is IDatabase<BiomeDefinition> bDb)
                foreach (BiomeDefinition item in bDb)
                    if (item != null && names.Count < 24) { string n = DefinitionDatabaseResolver.GetElementName(item, string.Empty); if (!string.IsNullOrEmpty(n)) DefinitionResponse.AddUnique(names, n); }
            return names.Count == 0 ? baseMsg
                : baseMsg + " Live TerrainType/Biome names: " + string.Join(", ", names.ToArray()) + ".";
        }

        private static bool TryResolveGrievanceTypeDynamic(string rawName, out DiplomaticGrievanceType resolvedType, out List<string> ambiguousCandidates)
        {
            resolvedType = DiplomaticGrievanceType.None;
            ambiguousCandidates = null;
            string trimmed = (rawName ?? string.Empty).Trim();
            if (trimmed.Length == 0) return false;
            string stem = StripAnyPrefix(trimmed, GrievanceAliasPrefixes);

            if (Enum.TryParse<DiplomaticGrievanceType>(stem, true, out DiplomaticGrievanceType direct) &&
                Enum.IsDefined(typeof(DiplomaticGrievanceType), direct) &&
                direct != DiplomaticGrievanceType.None && direct != DiplomaticGrievanceType.Count)
            {
                resolvedType = direct;
                return true;
            }

            string compact = CompactAliasKey(stem);
            string rawCompact = CompactAliasKey(trimmed);
            Array values = Enum.GetValues(typeof(DiplomaticGrievanceType));
            var compactMatches = new List<DiplomaticGrievanceType>();
            for (int i = 0; i < values.Length; i++)
            {
                var gt = (DiplomaticGrievanceType)values.GetValue(i);
                if (gt == DiplomaticGrievanceType.None || gt == DiplomaticGrievanceType.Count) continue;
                if (compact.Length > 0 && CompactAliasKey(gt.ToString()) == compact)
                    compactMatches.Add(gt);
            }
            if (compactMatches.Count == 1) { resolvedType = compactMatches[0]; return true; }
            if (compactMatches.Count > 1)
            {
                ambiguousCandidates = new List<string>(compactMatches.Count);
                for (int i = 0; i < compactMatches.Count; i++) DefinitionResponse.AddUnique(ambiguousCandidates, compactMatches[i].ToString());
                return false;
            }

            var locMatches = new List<DiplomaticGrievanceType>();
            for (int i = 0; i < values.Length; i++)
            {
                var gt = (DiplomaticGrievanceType)values.GetValue(i);
                if (gt == DiplomaticGrievanceType.None || gt == DiplomaticGrievanceType.Count) continue;
                DiplomaticGrievanceUIMapper gm = FindGrievanceUiMapper(gt.ToString());
                if (gm == null) continue;
                string loc = LocalizeUiField(gm.Title);
                if (string.IsNullOrEmpty(loc)) continue;
                string locCompact = CompactAliasKey(loc);
                if (string.Equals(loc, trimmed, StringComparison.OrdinalIgnoreCase) ||
                    (stem.Length > 0 && string.Equals(loc, stem, StringComparison.OrdinalIgnoreCase)) ||
                    (locCompact.Length > 0 && (locCompact == compact || locCompact == rawCompact)))
                    locMatches.Add(gt);
            }
            if (locMatches.Count == 1) { resolvedType = locMatches[0]; return true; }
            if (locMatches.Count > 1)
            {
                ambiguousCandidates = new List<string>(locMatches.Count);
                for (int i = 0; i < locMatches.Count; i++) DefinitionResponse.AddUnique(ambiguousCandidates, locMatches[i].ToString());
                return false;
            }
            return false;
        }

        private static string BuildGrievanceNotFoundMessage(string requestedName)
        {
            string baseMsg = "No DiplomaticGrievanceType '" + requestedName + "' was found in the loaded game databases.";
            string reqKey = CompactAliasKey(StripAnyPrefix(requestedName ?? string.Empty, GrievanceAliasPrefixes));
            var matches = new List<string>(12);
            var fallback = new List<string>(16);
            Array values = Enum.GetValues(typeof(DiplomaticGrievanceType));
            for (int i = 0; i < values.Length; i++)
            {
                var gt = (DiplomaticGrievanceType)values.GetValue(i);
                if (gt == DiplomaticGrievanceType.None || gt == DiplomaticGrievanceType.Count) continue;
                string gName = gt.ToString();
                if (fallback.Count < 14) DefinitionResponse.AddUnique(fallback, gName);
                if (reqKey.Length >= 3 && CompactAliasKey(gName).IndexOf(reqKey, StringComparison.Ordinal) >= 0 && matches.Count < 10)
                    DefinitionResponse.AddUnique(matches, gName);
            }
            var suggestions = matches.Count > 0 ? matches : fallback;
            return suggestions.Count == 0 ? baseMsg
                : baseMsg + " Live DiplomaticGrievanceType names: " + string.Join(", ", suggestions.ToArray()) + ".";
        }
    }
}
