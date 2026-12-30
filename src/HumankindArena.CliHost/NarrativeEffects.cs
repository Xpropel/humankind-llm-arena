using System.Text.RegularExpressions;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static class NarrativeEffects
{
    private const string TraitKind="SimulationEventEffect_AddEmpirePermanentFactionTrait";
    private static readonly Regex PositionalPlaceholderRegex = new(@"\{\d+\}", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex StatusOrDescriptorPrefixRegex = new(@"^(?:Status|Descriptor)_(?:City|Settlement|Empire|Army|Unit)_|^(?:Status|Descriptor)_", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex TrailingDigitsRegex = new(@"\d+$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex PascalSplitRegex = new(@"(?<=[a-z])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static string FormatStatusOrDescriptorDef(string defName, bool preserveUnmatchedRaw, bool includeRawKeyInParens = true)
    {
        string trimmed = defName?.Trim() ?? string.Empty;
        if (trimmed.Length == 0) return string.Empty;
        string? official = OfficialEnglishLocalization.ResolveOfficialTitle(trimmed);
        if (!string.IsNullOrWhiteSpace(official) &&
            !string.Equals(official, trimmed, StringComparison.OrdinalIgnoreCase) &&
            !official.StartsWith("Status_", StringComparison.OrdinalIgnoreCase) &&
            !official.StartsWith("Descriptor_", StringComparison.OrdinalIgnoreCase))
        {
            return includeRawKeyInParens ? $"{official} ({trimmed})" : official;
        }
        bool hasKnownPrefix = StatusOrDescriptorPrefixRegex.IsMatch(trimmed);
        if (!hasKnownPrefix && preserveUnmatchedRaw)
            return trimmed;
        string stripped = hasKnownPrefix ? StatusOrDescriptorPrefixRegex.Replace(trimmed, string.Empty) : trimmed;
        string noDigits = TrailingDigitsRegex.Replace(stripped, string.Empty);
        if (noDigits.Length > 0) stripped = noDigits;
        string humanized = Regex.Replace(PascalSplitRegex.Replace(stripped.Replace('_', ' '), " "), @"\s+", " ").Trim();
        return humanized.Length > 0 && !string.Equals(humanized, trimmed, StringComparison.OrdinalIgnoreCase)
            ? (includeRawKeyInParens ? $"{humanized} ({trimmed})" : humanized)
            : trimmed;
    }

    internal static bool HasUnresolvedPositionalPlaceholder(string? text) =>
        !string.IsNullOrWhiteSpace(text) && PositionalPlaceholderRegex.IsMatch(text);

    public static IReadOnlyList<string> LegacyTraits(NarrativeChoiceDto choice,bool live)
    {
        if (choice.Effects is {Count:>0})
            return choice.Effects.Where(e=>e?.Kind==TraitKind).Select(Token).ToArray();
        return live?[]:Lines(choice).Where(t=>t.StartsWith("LegacyTrait:",StringComparison.OrdinalIgnoreCase)).ToArray();
    }

    public static IReadOnlyList<string> Lines(NarrativeChoiceDto choice,bool live=false)
    {
        if (choice.Effects is not {Count:>0})return live?[]:choice.EffectLines ?? [];
        return choice.Effects.Where(x=>x!=null).Select(Token).ToArray();
    }

    public static IEnumerable<string> Technology(TechnologyNodeDto node)
    {
        // Earlier recordings copied the entire multi-faction family into the
        // effect list. The current technology card already has the selected entry.
        if (node.PublicEffects is { Count:>0 })
            return node.PublicEffects.Where(row=>row!=null &&
                (node.NativeUnlocks==null || row.Kind!="SimulationEventEffect_UnlockConstructible") &&
                (row.Kind!="SimulationEventEffect_UnlockAction" || row.DefinitionNames?.Count!=1 ||
                    !node.UnlockedActions.Contains(row.DefinitionNames[0]))).Select(Token);
        var recorded=node.DefinitionEffects??[];
        return node.NativeUnlocks==null ? recorded :
            recorded.Where(line=>!string.IsNullOrWhiteSpace(line) &&
                !line.StartsWith("UnlockConstructible:",StringComparison.Ordinal));
    }

    private static string Token(NarrativeEffectDto row)
    {
        string kind=(row.Kind??"").Replace("SimulationEventEffect_","",StringComparison.Ordinal);
        string label=kind switch
        {
            "ModifyIdeologicalAxis"=>row.LocalizedAxis is {Length:>0} axis && !axis.StartsWith('%') ? axis : "Ideology",
            "ApplyStatus" or "AddSettlementEventStatus"=>"Status",
            "ApplyDescriptor"=>"Descriptor",
            "AddEmpirePermanentFactionTrait"=>"LegacyTrait",
            "AddKnowledge"=>"Knowledge",
            "AddResearchOrKnowledge"=>"Science/Knowledge",
            "AddCivicPoints"=>"Civic Points",
            "AddStatusOnSettlementCreation"=>"StatusOnSettlementCreation",
            "UnlockCivics"=>"UnlockCivic",
            "UnlockTechnology"=>"UnlockTech",
            "AddOrRemoveMoney"=>"Money",
            "AddInfluence"=>"Influence",
            "AddFame"=>"Fame",
            "AddOrRemovePopulation"=>"Population",
            "AddOrRemovePublicOrder"=>"Stability",
            "AddResearch"=>"Science",
            "AddGrowth"=>"Food/Growth",
            "AddOrRemoveLeverage"=>"Leverage",
            "AddOrRemoveWarScore"=>"War Score",
            "AddPollution"=>"Pollution",
            "AddSynergyToAllSettlements"=>"Synergy",
            "ApplyCostModifier"=>"CostModifier",
            "ApplyExperienceModifier"=>"ExperienceModifier",
            "AddEmpireBattleAbility"=>"BattleAbility",
            "AddEmpireExoticDiplomaticAbility"=>"DiplomaticAbility",
            "AddStealthValue"=>"Stealth",
            "ForceCivicChoice"=>"ForceCivicChoice",
            "ApplyDiplomaticDescriptor"=>"DiplomaticDescriptor",
            "AddAutoBuilder"=>"AutoBuilder",
            "AddEmpireWidePathfindingFlags"=>"EmpirePathfinding",
            "UnlockResource"=>"UnlockResource",
            "ProhibitResource"=>"ProhibitResource",
            "ProhibitConstructibles"=>"ProhibitConstructibles",
            "UnlockEmpireExoticAbilityFlags"=>"EmpireExoticAbility",
            "UnlockSettlementStartingPackage"=>"SettlementStartingPackage",
            "SpawnArmyFromFamillyAt"=>"SpawnArmyFamily",
            "SpawnNavalArmyOnSettlement"=>"SpawnNavalArmy",
            "SpawnSettlement"=>"SpawnSettlement",
            "RemoveSettlementImprovement"=>"RemoveImprovement",
            "ResetAllCivics"=>"ResetAllCivics",
            "GiveVision"=>"GiveVision",
            "RevealNewWorld"=>"RevealNewWorld",
            "RevealRandomOceanicTiles"=>"RevealOceanicTiles",
            "KillUnitFromArmy"=>"KillUnitFromArmy",
            "AddEmpireNaming"=>"EmpireNaming",
            "LaunchSatellite"=>"LaunchSatellite",
            "TriggerCustomEndGame"=>"CustomEndGame",
            "ArtificialWonderParticipationReward"=>"WonderParticipationReward",
            _=>kind
        };
        var effectParts = new List<string>();
        if (row.EffectLines is { Count: > 0 })
        {
            foreach (string rawLine in row.EffectLines)
            {
                string? clean = OfficialEnglishLocalization.SanitizeLiveEffectLine(rawLine);
                if (string.IsNullOrWhiteSpace(clean) || HasUnresolvedPositionalPlaceholder(clean))
                    continue;
                if (!effectParts.Any(p => p.Equals(clean, StringComparison.OrdinalIgnoreCase)))
                    effectParts.Add(clean);
            }
        }

        string? desc = string.IsNullOrWhiteSpace(row.LocalizedDescription) ? null : row.LocalizedDescription.Trim();
        if (desc != null && HasUnresolvedPositionalPlaceholder(desc))
            desc = null;
        bool hasRenderedEffects = effectParts.Count > 0 || desc != null;

        bool hasCleanAxis = kind == "ModifyIdeologicalAxis" &&
            row.LocalizedAxis is { Length: > 0 } cleanAxis && !cleanAxis.StartsWith('%') && !string.IsNullOrWhiteSpace(cleanAxis);
        if (row.DefinitionNames is { Count: > 0 } names)
        {
            if (hasCleanAxis && names.All(n => !string.IsNullOrWhiteSpace(n) && n.StartsWith("IdeologicalAxis_", StringComparison.OrdinalIgnoreCase)))
            {
                // Omit redundant :IdeologicalAxis_* when LocalizedAxis already names the axis cleanly.
            }
            else if (kind is "ApplyStatus" or "AddSettlementEventStatus")
            {
                var cleaned = names.Select(n => FormatStatusOrDescriptorDef(n, preserveUnmatchedRaw: false, includeRawKeyInParens: !hasRenderedEffects)).Where(s => s.Length > 0).ToList();
                if (cleaned.Count > 0) label += ": " + string.Join(", ", cleaned);
            }
            else if (kind == "ApplyDescriptor")
            {
                var cleaned = names.Select(n => FormatStatusOrDescriptorDef(n, preserveUnmatchedRaw: true, includeRawKeyInParens: !hasRenderedEffects)).Where(s => s.Length > 0).ToList();
                bool anyHumanized = cleaned.Count == names.Count &&
                    cleaned.Where((c, idx) => !string.Equals(c, names[idx]?.Trim(), StringComparison.Ordinal)).Any();
                if (cleaned.Count > 0) label += (anyHumanized ? ": " : ":") + string.Join(", ", cleaned);
            }
            else
            {
                label += ":" + string.Join(",", names);
            }
        }
        if (!string.IsNullOrWhiteSpace(row.AmountRpnDefinition))label+=$" [dynamic amount, {row.AmountRpnDefinition}]";
        else if (row.Amount.HasValue)label+=FormattableString.Invariant($" {row.Amount:+0.############################;-0.############################;0}");
        bool status=kind is "ApplyStatus" or "AddSettlementEventStatus";
        if (kind=="AddSettlementEventStatus")label+=" (on settlement event)";
        if (status && row.DurationIsPermanent==true && !row.EffectiveDurationTurns.HasValue)
            label+=" [duration=permanent]";
        else if (status && row.DurationIsPermanent==false && row.EffectiveDurationTurns is >=0 and <int.MaxValue)
            label+=FormattableString.Invariant($" [duration={row.EffectiveDurationTurns} turns]");
        else if (row.Duration.HasValue)
        {
            if (status)
                label+=FormattableString.Invariant($" [raw duration={row.Duration}, effective turns unknown]");
            else label+=FormattableString.Invariant($" [duration={row.Duration}]");
        }
        if (!string.IsNullOrWhiteSpace(row.TargetScope))
            label += $" [Scope: {row.TargetScope.Trim()}]";

        if (effectParts.Count > 0)
        {
            bool descAlreadyCoversAll = desc != null &&
                effectParts.All(p => desc.Contains(p, StringComparison.OrdinalIgnoreCase));
            if (descAlreadyCoversAll)
            {
                label += " " + desc;
            }
            else
            {
                label += " (" + string.Join(", ", effectParts) + ")";
                if (desc != null &&
                    !effectParts.Any(p => p.Contains(desc, StringComparison.OrdinalIgnoreCase)))
                {
                    label += " " + desc;
                }
            }
        }
        else if (desc != null)
        {
            label += " " + desc;
        }
        return label;
    }
}
