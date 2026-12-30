using System.Text.RegularExpressions;

namespace HumankindArena.CliHost;

public static partial class OfficialEnglishLocalization
{
    private static readonly Regex TbdDevTagRegex = new(@"\[TBD_[A-Za-z0-9_]+\]\s*", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex RedundantBracketDistrictIconRegex = new(
        @"\[(?:Food|FoodColored)\]\s*(?=Farmers\s+Quarters?\b)" +
        @"|\[(?:Industry|IndustryColored)\]\s*(?=Makers\s+Quarters?\b)" +
        @"|\[(?:Money|MoneyColored)\]\s*(?=Market\s+Quarters?\b)" +
        @"|\[(?:Science|ScienceColored)\]\s*(?=Research\s+Quarters?\b)" +
        @"|\[(?:PublicOrder|PublicOrderColored|Stability|StabilityColored)\]\s*(?=Commons\s+Quarters?\b)" +
        @"|\[(?:Faith|FaithColored|HolySite|HolySiteColored)\]\s*(?=Holy\s+Sites?\b)" +
        @"|\[(?:Wonder|WonderColored)\]\s*(?=(?:Cultural\s+)?Wonders?\b)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex RedundantPlainDistrictPrefixRegex = new(
        @"\bFood\s+(Farmers\s+Quarters?)\b" +
        @"|\bIndustry\s+(Makers\s+Quarters?)\b" +
        @"|\bMoney\s+(Market\s+Quarters?)\b" +
        @"|\bScience\s+(Research\s+Quarters?)\b" +
        @"|\bStability\s+(Commons\s+Quarters?)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex ExtractorDepositTagRegex = new(
        @"Effect_Extractor_ResourceDeposit(\d{2})",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// Formats a raw engine modifier key inside City/Empire FIMS, Food, Industry, Money, Science,
    /// Influence, Faith, or Stability breakdowns into a human-readable official English title while
    /// preserving the exact raw key in parentheses for deterministic traceability and test parity.
    /// </summary>
    public static string HumanizeBreakdownModifierLabel(string? rawLabel, IReadOnlyDictionary<string, string>? enByKey = null)
    {
        string clean = ToPureEnglishName(rawLabel, rawLabel ?? string.Empty);
        if (string.IsNullOrWhiteSpace(clean))
            return string.Empty;
        IReadOnlyDictionary<string, string>? lookup = enByKey ?? TextTables.Value.EnByKey;

        // 1. Canonical engine GameEffect_* keys
        string? canonical = clean switch
        {
            "GameEffect_CityFlags_Capital" => "Capital City",
            "GameEffect_City_Overpopulated" => "Overpopulation Penalty",
            "GameEffect_FIMS_Workplaces" => "City Workplaces / Specialists",
            "GameEffect_Settlement_TradeRoadGain" => "Trade Route Income",
            "GameEffect_MajorEmpire_Bankrupt" => "Bankruptcy Penalty",
            "GameEffect_City" => "City Base",
            "GameEffect_Territory" => "Territory & Population Base",
            _ => null
        };
        if (canonical != null)
            return $"{canonical} ({clean})";

        // 1b. General GameEffect_Status_*, GameEffect_City*, GameEffect_Settlement*, GameEffect_Territory*
        string? gameEffectTitle = ResolveGameEffectTitle(clean, lookup);
        if (!string.IsNullOrWhiteSpace(gameEffectTitle))
            return $"{gameEffectTitle} ({clean})";

        // 2. Luxury / Strategic EmpireBonus exploitation & per-copy & wondrous bonuses
        if (clean.StartsWith("Effect_EmpireBonus_Exploitation_Resource", StringComparison.OrdinalIgnoreCase) &&
            clean.Length >= "Effect_EmpireBonus_Exploitation_Resource".Length + 2)
        {
            string digits = clean["Effect_EmpireBonus_Exploitation_Resource".Length..];
            string resTitle = ResolveResourceTitleFromDigits(digits, lookup);
            if (!string.IsNullOrWhiteSpace(resTitle))
                return $"{resTitle} Bonus ({clean})";
        }

        if (clean.StartsWith("Effect_EmpireBonus_WondrousResource", StringComparison.OrdinalIgnoreCase) &&
            clean.Length >= "Effect_EmpireBonus_WondrousResource".Length + 2)
        {
            string digits = clean["Effect_EmpireBonus_WondrousResource".Length..];
            string? manuTitle = enByKey != null
                ? TryResolveShortLocTitle(lookup, $"%ConstructibleExtension_WondrousLuxury{digits}Title", $"%Extension_Wondrous_Resource{digits}Title")
                : ResolveOfficialTitle("Extension_Wondrous_Resource" + digits);
            if (!string.IsNullOrWhiteSpace(manuTitle) && !manuTitle.StartsWith("Extension_", StringComparison.OrdinalIgnoreCase))
                return $"{manuTitle} Wondrous Bonus ({clean})";
            string resTitle = ResolveResourceTitleFromDigits(digits, lookup);
            if (!string.IsNullOrWhiteSpace(resTitle))
                return $"{resTitle} Wondrous Bonus ({clean})";
        }

        if (clean.StartsWith("Effect_EmpireBonus_Resource", StringComparison.OrdinalIgnoreCase) &&
            clean.Length >= "Effect_EmpireBonus_Resource".Length + 2)
        {
            string digits = clean["Effect_EmpireBonus_Resource".Length..];
            string resTitle = ResolveResourceTitleFromDigits(digits, lookup);
            if (!string.IsNullOrWhiteSpace(resTitle))
                return $"{resTitle} Per-Copy Bonus ({clean})";
        }

        // 3. Ideological Axis bonuses: Effect_EmpireBonus_Ideology_<Axis>_<Pole>
        if (clean.StartsWith("Effect_EmpireBonus_Ideology_", StringComparison.OrdinalIgnoreCase))
        {
            string rest = clean["Effect_EmpireBonus_Ideology_".Length..];
            int us = rest.IndexOf('_');
            if (us > 0 && us < rest.Length - 1)
            {
                string axisTok = rest[..us];
                string secTok = rest[(us + 1)..];
                string axisHuman = axisTok switch
                {
                    "Economic" or "Economy" => "Economy",
                    "Geopolitic" or "Geopolitical" => "Geopolitics",
                    "Social" or "Society" => "Society",
                    "Order" or "Governance" => "Order",
                    _ => axisTok
                };
                string secHuman = secTok switch
                {
                    "Left02" => "Left Extreme",
                    "Left01" => "Left Leaning",
                    "Middle01" => "Neutral",
                    "Right01" => "Right Leaning",
                    "Right02" => "Right Extreme",
                    _ => secTok
                };
                return $"Ideology: {axisHuman} [{secHuman}] ({clean})";
            }
        }

        if (clean.StartsWith("Effect_EmpireBonus_PopulationInstabilityReduction", StringComparison.OrdinalIgnoreCase))
            return $"Population Stability Bonus ({clean})";

        if (clean.StartsWith("Effect_EmpireBonus_EndGame_", StringComparison.OrdinalIgnoreCase))
        {
            string tail = clean["Effect_EmpireBonus_EndGame_".Length..];
            string? liveTitle = TryResolveShortLocTitle(
                lookup,
                $"%{clean}Title",
                $"%EmpireBonus_EndGame_{tail}Title",
                $"%EndGame_{tail}Title",
                $"%EndGameBonus_{tail}Title",
                $"%{clean}");
            string label = !string.IsNullOrWhiteSpace(liveTitle) &&
                           !liveTitle.Equals(clean, StringComparison.OrdinalIgnoreCase) &&
                           !liveTitle.Equals(tail, StringComparison.OrdinalIgnoreCase)
                ? liveTitle
                : SplitPascalCase(tail);
            if (!string.IsNullOrWhiteSpace(label))
            {
                return label.StartsWith("Endgame Bonus:", StringComparison.OrdinalIgnoreCase)
                    ? $"{label} ({clean})"
                    : $"Endgame Bonus: {label} ({clean})";
            }
        }

        if (clean.StartsWith("Effect_EmpireBonus_SatelliteCityBonuses", StringComparison.OrdinalIgnoreCase))
        {
            string tail = clean["Effect_EmpireBonus_".Length..];
            var satMatch = Regex.Match(tail, @"^([A-Za-z_]+?)_?(?:Level|L)?0*(\d+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            string? liveTitle = TryResolveShortLocTitle(lookup, $"%{clean}Title", $"%{tail}Title", $"%{clean}");
            if (!string.IsNullOrWhiteSpace(liveTitle) &&
                !liveTitle.Equals(clean, StringComparison.OrdinalIgnoreCase) &&
                !liveTitle.Equals(tail, StringComparison.OrdinalIgnoreCase))
            {
                if (satMatch.Success && !liveTitle.Contains(satMatch.Groups[2].Value, StringComparison.Ordinal))
                    return $"{liveTitle} L{satMatch.Groups[2].Value} ({clean})";
                return $"{liveTitle} ({clean})";
            }
            if (satMatch.Success)
                return $"{SplitPascalCase(satMatch.Groups[1].Value)} L{satMatch.Groups[2].Value} ({clean})";
            return $"{SplitPascalCase(tail)} ({clean})";
        }

        string? empireBonusTitle = ResolveEmpireBonusTitle(clean, lookup);
        if (!string.IsNullOrWhiteSpace(empireBonusTitle))
            return $"{empireBonusTitle} ({clean})";

        // 4. Embassy / Consulate bonuses
        if (clean.StartsWith("Effect_EmbassyBonus_", StringComparison.OrdinalIgnoreCase))
        {
            string embName = SplitPascalCase(clean["Effect_EmbassyBonus_".Length..]);
            return $"Embassy: {embName} ({clean})";
        }

        // 5. Legacy Traits (Neolithic Era0, Affinity upgrades, and Culture Legacy Traits)
        if (clean.StartsWith("Effect_LegacyTrait_", StringComparison.OrdinalIgnoreCase))
        {
            string traitDef = clean["Effect_".Length..];
            string? traitTitle = ResolveOfficialTitle(traitDef);
            if (!string.IsNullOrWhiteSpace(traitTitle) &&
                !traitTitle.Equals(traitDef, StringComparison.OrdinalIgnoreCase) &&
                !traitTitle.StartsWith("LegacyTrait", StringComparison.OrdinalIgnoreCase))
            {
                return $"{traitTitle} ({clean})";
            }

            string tail = clean["Effect_LegacyTrait_".Length..];
            if (tail.StartsWith("Era0_", StringComparison.OrdinalIgnoreCase))
                return $"Neolithic Legacy: {SplitPascalCase(tail["Era0_".Length..])} ({clean})";
            var upgMatch = Regex.Match(tail, @"^Era(\d+)_Upgrade_([A-Za-z]+)$", RegexOptions.IgnoreCase);
            if (upgMatch.Success)
                return $"Era {upgMatch.Groups[1].Value} {upgMatch.Groups[2].Value} Affinity Bonus ({clean})";

            string? civTitle = ResolveOfficialTitle("Civilization_" + tail);
            if (!string.IsNullOrWhiteSpace(civTitle) && !civTitle.StartsWith("Civilization_", StringComparison.OrdinalIgnoreCase))
                return $"{civTitle} Legacy Trait ({clean})";

            return $"Legacy Trait: {SplitPascalCase(tail)} ({clean})";
        }

        // 6. Standard direct-prefix lookup families (Infrastructures, Wonders, Civics, Statuses, Tenets, Extensions)
        string? lookupDef = null;
        if (clean.StartsWith("Effect_Infrastructure_", StringComparison.OrdinalIgnoreCase))
            lookupDef = clean["Effect_".Length..];
        else if (clean.StartsWith("Effect_ArtificialWonder_", StringComparison.OrdinalIgnoreCase))
            lookupDef = "Extension_" + clean["Effect_".Length..];
        else if (clean.StartsWith("Effect_Civics_", StringComparison.OrdinalIgnoreCase))
            lookupDef = clean["Effect_".Length..];
        else if (clean.StartsWith("Effect_ReligionTenet_", StringComparison.OrdinalIgnoreCase))
            lookupDef = clean["Effect_".Length..];
        else if (clean.StartsWith("Effect_ReligionBonus_", StringComparison.OrdinalIgnoreCase))
        {
            string? relBonus = ResolveReligionBonusTitle(clean, lookup);
            if (!string.IsNullOrWhiteSpace(relBonus))
                return $"{relBonus} ({clean})";
        }
        else if (clean.StartsWith("Effect_Extension_", StringComparison.OrdinalIgnoreCase))
            lookupDef = clean["Effect_".Length..];
        else if (clean.StartsWith("Effect_Status_", StringComparison.OrdinalIgnoreCase))
            lookupDef = clean["Effect_".Length..];
        else if (clean.StartsWith("Extension_", StringComparison.OrdinalIgnoreCase))
            lookupDef = clean;
        else if (clean.StartsWith("Effect_Feature_", StringComparison.OrdinalIgnoreCase))
            return $"{SplitPascalCase(clean["Effect_Feature_".Length..])} ({clean})";

        if (!string.IsNullOrEmpty(lookupDef))
        {
            string? title = ResolveOfficialTitle(lookupDef);
            if (!string.IsNullOrWhiteSpace(title) &&
                !title.Equals(clean, StringComparison.OrdinalIgnoreCase) &&
                !title.Equals(lookupDef, StringComparison.OrdinalIgnoreCase))
            {
                return $"{title} ({clean})";
            }
            if (clean.StartsWith("Effect_Status_City_Repeatable", StringComparison.OrdinalIgnoreCase))
            {
                string repTail = clean["Effect_Status_City_Repeatable".Length..];
                string? repTitle = ResolveOfficialTitle("Repeatable_" + repTail);
                if (!string.IsNullOrWhiteSpace(repTitle) && !repTitle.StartsWith("Repeatable_", StringComparison.OrdinalIgnoreCase))
                    return $"{repTitle} ({clean})";
            }
            if (clean.StartsWith("Effect_Status_City_", StringComparison.OrdinalIgnoreCase))
            {
                string stTail = Regex.Replace(clean["Effect_Status_City_".Length..], @"\d+$", string.Empty);
                if (!string.IsNullOrWhiteSpace(stTail))
                    return $"City Status: {SplitPascalCase(stTail)} ({clean})";
            }
        }

        // 7. CulturalProximity_*, POI_NaturalModifier*, Effect_NaturalModifier*, Biome_*
        if (clean.StartsWith("CulturalProximity_", StringComparison.OrdinalIgnoreCase))
        {
            string? proxTitle = TryResolveShortLocTitle(lookup, $"%{clean}Title", $"%{clean}");
            string label = !string.IsNullOrWhiteSpace(proxTitle) && !proxTitle.Equals(clean, StringComparison.OrdinalIgnoreCase)
                ? proxTitle
                : SplitPascalCase(clean["CulturalProximity_".Length..]);
            if (!string.IsNullOrWhiteSpace(label))
                return $"{label} ({clean})";
        }

        if (clean.StartsWith("POI_NaturalModifier", StringComparison.OrdinalIgnoreCase) ||
            clean.StartsWith("Effect_NaturalModifier", StringComparison.OrdinalIgnoreCase))
        {
            string? natTitle = ResolveNaturalModifierTitle(clean, lookup);
            if (!string.IsNullOrWhiteSpace(natTitle))
                return $"{natTitle} ({clean})";
        }

        if (clean.StartsWith("Biome_", StringComparison.OrdinalIgnoreCase))
        {
            string? biomeTitle = ResolveBiomeTitle(clean, lookup);
            if (!string.IsNullOrWhiteSpace(biomeTitle))
                return $"{biomeTitle} ({clean})";
        }

        return clean;
    }

    public static string FormatCulturalProximityLabel(string? raw, IReadOnlyDictionary<string, string>? enByKey = null)
    {
        string def = string.IsNullOrWhiteSpace(raw)
            ? string.Empty
            : raw.Replace("\r\n", " ", StringComparison.Ordinal).Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (string.IsNullOrEmpty(def))
            return "`unknown`";
        string? title = TryResolveShortLocTitle(enByKey ?? TextTables.Value.EnByKey, $"%{def}Title", $"%{def}");
        if (!string.IsNullOrWhiteSpace(title) && !title.Equals(def, StringComparison.OrdinalIgnoreCase))
            return $"{title} (`{def}`)";
        return $"`{def}`";
    }

    public static string FormatBiomeLabel(string? raw, IReadOnlyDictionary<string, string>? enByKey = null)
    {
        string def = raw?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(def))
            return "Unknown";
        string? title = ResolveBiomeTitle(def, enByKey ?? TextTables.Value.EnByKey);
        return !string.IsNullOrWhiteSpace(title) ? $"{title} (`{def}`)" : $"`{def}`";
    }

    private static string? ResolveBiomeTitle(string def, IReadOnlyDictionary<string, string>? lookup)
    {
        string? liveTitle = TryResolveShortLocTitle(lookup, $"%{def}Title", $"%{def}");
        if (!string.IsNullOrWhiteSpace(liveTitle) &&
            !liveTitle.Equals(def, StringComparison.OrdinalIgnoreCase))
            return liveTitle;
        if (def.StartsWith("Biome_", StringComparison.OrdinalIgnoreCase) && def.Length > "Biome_".Length)
        {
            string label = SplitPascalCase(def["Biome_".Length..]);
            if (!string.IsNullOrWhiteSpace(label) && !label.Equals(def, StringComparison.OrdinalIgnoreCase))
                return label;
        }
        return null;
    }

    private static string? ResolveNaturalModifierTitle(string raw, IReadOnlyDictionary<string, string>? lookup)
    {
        string core;
        if (raw.StartsWith("POI_NaturalModifier", StringComparison.OrdinalIgnoreCase))
            core = raw["POI_".Length..];
        else if (raw.StartsWith("Effect_NaturalModifier", StringComparison.OrdinalIgnoreCase))
            core = raw["Effect_".Length..];
        else
            return null;

        string compactCore = core.StartsWith("NaturalModifier_", StringComparison.OrdinalIgnoreCase)
            ? "NaturalModifier" + core["NaturalModifier_".Length..]
            : core;
        string? liveTitle = TryResolveShortLocTitle(lookup, $"%POI_{compactCore}Title", $"%{compactCore}Title", $"%{raw}Title", $"%{raw}");
        if (!string.IsNullOrWhiteSpace(liveTitle) && !liveTitle.Equals(raw, StringComparison.OrdinalIgnoreCase))
            return liveTitle;
        return SplitPascalCase(core);
    }

    private static string FormatEmpireBonusFallback(string tail)
    {
        if (string.IsNullOrWhiteSpace(tail))
            return string.Empty;
        string stripped = Regex.Replace(tail, @"^(?:Strategic|Luxury|Resource)\d+_", string.Empty, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (string.IsNullOrWhiteSpace(stripped))
            stripped = tail;
        int firstUs = stripped.IndexOf('_');
        if (firstUs > 0 && firstUs < stripped.Length - 1)
        {
            string head = SplitPascalCase(stripped[..firstUs]);
            string rest = SplitPascalCase(stripped[(firstUs + 1)..]);
            if (!string.IsNullOrWhiteSpace(head) && !string.IsNullOrWhiteSpace(rest))
                return $"{head}: {rest}";
        }
        return SplitPascalCase(stripped);
    }

    private static string? ResolveEmpireBonusTitle(string raw, IReadOnlyDictionary<string, string>? lookup)
    {
        if (!raw.StartsWith("Effect_EmpireBonus_", StringComparison.OrdinalIgnoreCase))
            return null;
        string tail = raw["Effect_EmpireBonus_".Length..];
        string? liveTitle = TryResolveShortLocTitle(lookup, $"%{raw}Title", $"%{raw}");
        if (!string.IsNullOrWhiteSpace(liveTitle) &&
            !liveTitle.Equals(raw, StringComparison.OrdinalIgnoreCase) &&
            !liveTitle.Equals(tail, StringComparison.OrdinalIgnoreCase))
            return liveTitle;
        string fallback = FormatEmpireBonusFallback(tail);
        return string.IsNullOrWhiteSpace(fallback) ? null : fallback;
    }

    private static string? ResolveGameEffectTitle(string raw, IReadOnlyDictionary<string, string>? lookup)
    {
        bool isStatus = raw.StartsWith("GameEffect_Status_", StringComparison.OrdinalIgnoreCase);
        if (!isStatus &&
            !raw.StartsWith("GameEffect_City_", StringComparison.OrdinalIgnoreCase) &&
            !raw.StartsWith("GameEffect_CityFlags_", StringComparison.OrdinalIgnoreCase) &&
            !raw.StartsWith("GameEffect_CityGrowth_", StringComparison.OrdinalIgnoreCase) &&
            !raw.StartsWith("GameEffect_Settlement", StringComparison.OrdinalIgnoreCase) &&
            !raw.StartsWith("GameEffect_Territory", StringComparison.OrdinalIgnoreCase))
            return null;
        string? liveTitle = isStatus
            ? TryResolveShortLocTitle(lookup, $"%{raw}Title", $"%{raw}", $"%{raw["GameEffect_".Length..]}Title")
            : TryResolveShortLocTitle(lookup, $"%{raw}Title", $"%{raw}");
        if (!string.IsNullOrWhiteSpace(liveTitle) && !liveTitle.Equals(raw, StringComparison.OrdinalIgnoreCase))
            return liveTitle;
        string label = SplitPascalCase(StripGameEffectPrefix(raw));
        return string.IsNullOrWhiteSpace(label) ? null : label;
    }

    private static string StripGameEffectPrefix(string clean)
    {
        foreach (string prefix in new[]
        {
            "GameEffect_Status_Settlement_",
            "GameEffect_Status_City_",
            "GameEffect_Status_",
            "GameEffect_CityFlags_",
            "GameEffect_CityGrowth_",
            "GameEffect_City_",
            "GameEffect_Settlement_",
            "GameEffect_Territory_",
            "GameEffect_"
        })
        {
            if (clean.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && clean.Length > prefix.Length)
                return clean[prefix.Length..];
        }
        return clean;
    }

    private static string ResolveResourceTitleFromDigits(string digits, IReadOnlyDictionary<string, string>? lookup = null)
    {
        if (string.IsNullOrWhiteSpace(digits) || digits.Length < 2) return string.Empty;
        string d2 = digits[..2];
        IReadOnlyDictionary<string, string>? effective = lookup ?? TextTables.Value.EnByKey;
        string normId = NormalizeInternalResourceId("Resource" + d2, effective, allowLegacyRangeFallback: effective == null || effective.Count == 0);
        string? title = TryResolveShortLocTitle(effective, $"%{normId}Title", $"%Resource_{normId}Title", $"%Strategic{d2}Title", $"%Luxury{d2}Title", $"%Resource{d2}Title");
        if (!string.IsNullOrWhiteSpace(title) &&
            !title.Equals(normId, StringComparison.OrdinalIgnoreCase) &&
            !title.StartsWith("Resource", StringComparison.OrdinalIgnoreCase))
        {
            return title;
        }
        return string.Empty;
    }

    private static string? TryResolveShortLocTitle(IReadOnlyDictionary<string, string>? lookup, params string[] keys)
    {
        if (lookup == null || lookup.Count == 0)
            return null;
        foreach (string key in keys)
        {
            if (lookup.TryGetValue(key, out string? raw) &&
                !string.IsNullOrWhiteSpace(raw) &&
                !raw.StartsWith("%", StringComparison.Ordinal) &&
                !raw.Contains("{0}", StringComparison.Ordinal))
            {
                string cleaned = CleanMarkup(raw);
                if (!string.IsNullOrWhiteSpace(cleaned) &&
                    cleaned.Length <= 64 &&
                    cleaned[0] != '+' &&
                    cleaned[0] != '-' &&
                    !cleaned.Contains('.') &&
                    !cleaned.Contains(';') &&
                    !cleaned.Contains('%') &&
                    !cleaned.StartsWith("on ", StringComparison.OrdinalIgnoreCase))
                {
                    return cleaned;
                }
            }
        }
        return null;
    }

    private static string SplitPascalCase(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string spaced = raw.Replace('_', ' ');
        spaced = Regex.Replace(spaced, @"(?<=[a-z])(?=[A-Z])", " ");
        spaced = Regex.Replace(spaced, @"(?<=[A-Za-z])(?=\d)", " ");
        return Regex.Replace(spaced, @"\s+", " ").Trim();
    }

    internal static string StripDevPlaceholderTags(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        string cleaned = TbdDevTagRegex.Replace(s, string.Empty);
        cleaned = RedundantBracketDistrictIconRegex.Replace(cleaned, string.Empty);
        return CleanRedundantDistrictYieldEcho(cleaned);
    }

    public static string CleanRedundantDistrictYieldEcho(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? string.Empty;
        string cleaned = RedundantPlainDistrictPrefixRegex.Replace(text, m =>
        {
            for (int i = 1; i < m.Groups.Count; i++)
                if (m.Groups[i].Success) return m.Groups[i].Value;
            return m.Value;
        });
        return CleanRedundantStatEchoes(cleaned);
    }

    public static string HumanizeSimProperty(string prop, IReadOnlyDictionary<string, string>? enByKey = null)
    {
        if (string.IsNullOrWhiteSpace(prop))
            return string.Empty;
        string trimmed = prop.Trim();
        IReadOnlyDictionary<string, string>? lookup = enByKey ?? TextTables.Value.EnByKey;
        if (trimmed.Equals("InstantOtherEmpireRetreatedMoralGain", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("InstantOtherEmpireRefusedDemands", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("InstantOtherEmpireBrokeAgreement", StringComparison.OrdinalIgnoreCase))
        {
            if (lookup != null && lookup.Count > 0 &&
                lookup.TryGetValue($"%{trimmed}", out string? rawLoc) &&
                !string.IsNullOrWhiteSpace(rawLoc) &&
                !rawLoc.StartsWith("%", StringComparison.Ordinal) &&
                !rawLoc.Contains("{0}", StringComparison.Ordinal))
            {
                string cleanLoc = CleanMarkup(rawLoc);
                if (!string.IsNullOrWhiteSpace(cleanLoc))
                    return cleanLoc;
            }
            return trimmed.ToLowerInvariant() switch
            {
                "instantotherempireretreatedmoralgain" => "War Support gained when opponent retreats",
                "instantotherempirerefuseddemands" => "War Support when opponent refuses your Demand",
                _ => "War Support when opponent breaks a Treaty"
            };
        }
        if (trimmed.Equals("InstantGrievanceMoralGain", StringComparison.OrdinalIgnoreCase))
            return "War Support when gaining a Grievance";

        string p = trimmed
            .Replace("FoodWorkplaceGainPerPopulation", "Food per Farmer (Food Specialist)")
            .Replace("IndustryWorkplaceGainPerPopulation", "Industry per Worker (Industry Specialist)")
            .Replace("MoneyWorkplaceGainPerPopulation", "Money per Trader (Money Specialist)")
            .Replace("ScienceWorkplaceGainPerPopulation", "Science per Researcher (Science Specialist)")
            .Replace("WorkplaceGainPerPopulation", " per Specialist")
            .Replace("FoodWorkplaceNumberOfSlots", "Food Workplace Slot (Farmer slot)")
            .Replace("IndustryWorkplaceNumberOfSlots", "Industry Workplace Slot (Worker slot)")
            .Replace("MoneyWorkplaceNumberOfSlots", "Money Workplace Slot (Trader slot)")
            .Replace("ScienceWorkplaceNumberOfSlots", "Science Workplace Slot (Researcher slot)")
            .Replace("ResourceDepositSupremacyRatio", "Luxury Manufactory Supremacy Share Threshold (read the current ResourceDepositSupremacyRatio in view_panel(tab=\"economy\"))")
            .Replace("PublicOrderProduced", "Stability")
            .Replace("PublicOrder", "Stability")
            .Replace("CultureProduced", "Influence")
            .Replace("ResearchNet", "Science")
            .Replace("ScienceNet", "Science")
            .Replace("ProductionNet", "Industry")
            .Replace("GrowthNet", "Food (GrowthNet)")
            .Replace("FoodProduced", "Food")
            .Replace("MoneyProduced", "Money")
            .Replace("ScienceProduced", "Science")
            .Replace("IndustryProduced", "Industry")
            .Replace("InfluenceProduced", "Influence")
            .Replace("FaithProduced", "Faith")
            .Replace("PollutionHealingNet", "Pollution Healing/t")
            .Replace("PollutionNet", "Pollution/t")
            .Replace("FameOnBuild", "Fame on Build")
            .Replace("ResourceAccessProduced", "Extra Resource Access")
            .Replace("SumOfLuxuryResourceAccessCount", "Luxury Resource Access")
            .Replace("SumOfStrategicResourceAccessCount", "Strategic Resource Access")
            .Replace("ResourceTypeAccessCount", "Distinct Resource Type (types with >=1 access, NOT stacked copies)")
            .Replace("FameGainBonus", "FameGainBonus (additive percentage points in Fame * (1 + FameGainBonus), e.g. +0.1 = +10%)")
            .Replace("ArmyMaximumSize", "Max Army Size")
            .Replace("SettlementCap", "City Cap");

        if (p.StartsWith("Resource", StringComparison.OrdinalIgnoreCase) &&
            p.EndsWith("AccessCount", StringComparison.OrdinalIgnoreCase) &&
            p.Length == "Resource00AccessCount".Length)
        {
            p = FormatResourceAccessCountProperty(p.Substring(8, 2), enByKey);
        }
        if (p.Equals("TerritoryCount", StringComparison.OrdinalIgnoreCase))
            return "City TerritoryCount (Main + Attached) [min 1 per City; matches engine 'number of attached Territories']";
        if (p.Equals("NumberOfCulturallyControlledTerritory", StringComparison.OrdinalIgnoreCase))
            return "Culturally Controlled Territory";
        if (p.Equals("ExtensionDistrictsCount", StringComparison.OrdinalIgnoreCase))
            return "Districts";
        if (p.Equals("InfluencedTerritoryCount", StringComparison.OrdinalIgnoreCase))
            return "Territories following Religion";
        if (p.Equals("FollowerCount", StringComparison.OrdinalIgnoreCase))
            return "Followers";
        if (p.Equals("InfluenceNet", StringComparison.OrdinalIgnoreCase))
            return "Influence";
        if (p.Equals("VisionRange", StringComparison.OrdinalIgnoreCase))
            return "Vision Range";
        if (p.Equals("VisionHeight", StringComparison.OrdinalIgnoreCase))
            return "Vision Height";
        return p;
    }

    public static string FormatResourceAccessCountProperty(string digits, IReadOnlyDictionary<string, string>? enByKey = null)
    {
        bool? liveStrategic = null;
        string? title = null;
        IReadOnlyDictionary<string, string>? lookup = enByKey ?? TextTables.Value.EnByKey;
        if (lookup != null && lookup.Count > 0)
        {
            if (lookup.TryGetValue($"%Strategic{digits}Title", out string? sVal) && !string.IsNullOrWhiteSpace(sVal))
            {
                liveStrategic = true;
                title = CleanMarkup(sVal);
            }
            else if (lookup.TryGetValue($"%Luxury{digits}Title", out string? lVal) && !string.IsNullOrWhiteSpace(lVal))
            {
                liveStrategic = false;
                title = CleanMarkup(lVal);
            }
            else if (lookup.TryGetValue($"%Resource{digits}Title", out string? rVal) && !string.IsNullOrWhiteSpace(rVal))
                title = CleanMarkup(rVal);
        }
        if (!liveStrategic.HasValue)
        {
            string fallbackId = $"Resource{digits}";
            return !string.IsNullOrWhiteSpace(title)
                ? $"{title} Resource Access ({fallbackId})"
                : $"Resource Access ({fallbackId})";
        }
        bool isStrategic = liveStrategic.Value;
        string canonicalId = isStrategic ? $"Strategic{digits}" : $"Luxury{digits}";
        string kind = isStrategic ? "Strategic" : "Luxury";
        return !string.IsNullOrWhiteSpace(title)
            ? $"{title} {kind} Access ({canonicalId})"
            : $"{kind} Access ({canonicalId})";
    }

    public static string HumanizeSimPath(IReadOnlyList<string> pathSegs)
    {
        if (pathSegs == null || pathSegs.Count == 0)
            return string.Empty;
        string raw = string.Join("/", pathSegs);
        if (TryHumanizeExactSimPath(raw, out string exact))
            return exact;

        string? longestStripped = null;
        foreach (string prefix in new[] { "Settlement/Empire/Religion/", "Settlement/Empire/", "Settlement/" })
        {
            if (raw.StartsWith(prefix, StringComparison.Ordinal) && raw.Length > prefix.Length)
            {
                string stripped = raw[prefix.Length..];
                longestStripped ??= stripped;
                if (TryHumanizeExactSimPath(stripped, out string matched))
                    return matched;
            }
        }

        return longestStripped ?? raw;
    }

    private static bool TryHumanizeExactSimPath(string path, out string humanized)
    {
        if (path.StartsWith("EmpireDioceses/Dioceses/InfluencedTerritories/", StringComparison.Ordinal))
        {
            string tail = path["EmpireDioceses/Dioceses/InfluencedTerritories/".Length..];
            humanized = tail switch
            {
                "AdministrativeDistrict" => "Administrative Districts in Territories following this Religion",
                "Armies/Units" => "Units in Territories following this Religion",
                "Districts" => "matching Districts in Territories following this Religion",
                "Districts/Settlement" => "Settlements with matching Districts in Territories following this Religion",
                "Region/Settlement" => "Settlements in Territories following this Religion",
                _ => $"{SplitPascalCase(tail.Replace('/', ' '))} in Territories following this Religion"
            };
            return true;
        }
        string? mapped = path switch
        {
            "Settlements/Region/Territories" or "Empire/Settlements/Region/Territories" => "each City Territory (Main + Attached)",
            "Settlements/Region" or "Empire/Settlements/Region" => "each City Region",
            "Settlements" or "Empire/Settlements" or "Settlement/Empire/Settlements" => "each City",
            "Cities/Districts/Settlement" or "Cities/Districts" or "Settlements/Districts" or "Settlements/Districts/Settlement" => "each matching District in each City",
            "Settlement/Districts" => "each matching District in this City",
            "Territory/Districts" => "each matching District in this Territory",
            "Districts" => "each matching District",
            "MyDiocese" => "Settlement's Diocese",
            "Empire/Cities" => "Empire Cities",
            "Empire/Units" => "Empire Units",
            "Cities/Dioceses/InfluencedTerritories" or "Settlements/Dioceses/InfluencedTerritories" => "each Religiously Influenced Territory in each City",
            "EmpireDioceses/Dioceses/InfluencedTerritories" => "Territories following this Religion",
            "EmpireDioceses/Dioceses" => "Dioceses following this Religion",
            "EmpireDioceses/Empire/Units" => "matching Units in Empires following this Religion",
            "Empires/Cities" => "Cities of Empires following this Religion",
            "Empires/Cities/Districts" => "each matching District in Cities of following Empires",
            "Empires/Settlements" => "each Settlement in following Empires",
            "Empires/Settlements/Districts" => "each matching District in Settlements of following Empires",
            "Empires/Armies/Units" or "Empires/Units" => "all Units in following Empires",
            "Empires/MyAmbassyToOthers" => "diplomatic relations with other Empires",
            "Empires" => "following Empires",
            "Settlement/Empire/Religion" or "Empire/Religion" => "State Religion",
            "Settlement/Empire" => "Empire",
            "Empire/Armies" or "Armies" => "all Armies",
            "Empire/Armies/Units" or "Armies/Units" => "all Units",
            _ => null
        };
        if (mapped != null)
        {
            humanized = mapped;
            return true;
        }
        humanized = string.Empty;
        return false;
    }

    public static string HumanizeSimTag(string tag, IReadOnlyDictionary<string, string>? enByKey = null)
    {
        if (string.IsNullOrWhiteSpace(tag))
            return string.Empty;
        string trimmed = tag.Trim();
        if (trimmed.Equals("GameEffect_City", StringComparison.OrdinalIgnoreCase))
            return string.Empty;

        IReadOnlyDictionary<string, string>? lookup = enByKey ?? TextTables.Value.EnByKey;
        string s = ExtractorDepositTagRegex.Replace(trimmed, m =>
        {
            string digits = m.Groups[1].Value;
            if (lookup != null && lookup.Count > 0)
            {
                if (lookup.TryGetValue($"%Strategic{digits}Title", out string? sVal) && !string.IsNullOrWhiteSpace(sVal))
                    return $"{CleanMarkup(sVal)} Extractor";
                if (lookup.TryGetValue($"%Luxury{digits}Title", out string? lVal) && !string.IsNullOrWhiteSpace(lVal))
                    return $"{CleanMarkup(lVal)} Extractor";
                if (lookup.TryGetValue($"%Resource{digits}Title", out string? rVal) && !string.IsNullOrWhiteSpace(rVal))
                    return $"{CleanMarkup(rVal)} Extractor";
            }
            return $"Resource{digits} Extractor";
        });

        if (s.StartsWith("Effect_Extension_", StringComparison.OrdinalIgnoreCase))
        {
            string extName = s["Effect_".Length..];
            string? extTitle = TryResolveShortLocTitle(lookup, $"%{s}", $"%Constructible{extName}Title", $"%{extName}Title");
            if (!string.IsNullOrWhiteSpace(extTitle))
                return extTitle;
            if (!s.StartsWith("Effect_Extension_Base_", StringComparison.OrdinalIgnoreCase))
            {
                string extTail = SplitPascalCase(s["Effect_Extension_".Length..]);
                if (!string.IsNullOrWhiteSpace(extTail))
                    return extTail;
            }
        }

        if (s.StartsWith("Effect_Exploitation_", StringComparison.OrdinalIgnoreCase))
        {
            if (lookup != null && lookup.Count > 0 &&
                lookup.TryGetValue($"%{s}", out string? expRaw) &&
                !string.IsNullOrWhiteSpace(expRaw) &&
                !expRaw.StartsWith("%", StringComparison.Ordinal) &&
                !expRaw.Contains("{0}", StringComparison.Ordinal))
            {
                string expTitle = CleanMarkup(expRaw);
                if (!string.IsNullOrWhiteSpace(expTitle))
                    return expTitle.Contains("Exploitation", StringComparison.OrdinalIgnoreCase)
                        ? expTitle
                        : $"{expTitle} Exploitation";
            }
            string expTail = SplitPascalCase(s["Effect_Exploitation_".Length..]);
            return string.IsNullOrWhiteSpace(expTail) ? s : $"{expTail} Exploitation";
        }

        if (s.StartsWith("Tag_Extension_", StringComparison.OrdinalIgnoreCase))
        {
            if (lookup != null && lookup.Count > 0)
            {
                foreach (string key in new[] { $"%{s}", $"%{s}Title" })
                {
                    if (lookup.TryGetValue(key, out string? extRaw) &&
                        !string.IsNullOrWhiteSpace(extRaw) &&
                        !extRaw.StartsWith("%", StringComparison.Ordinal) &&
                        !extRaw.Contains("{0}", StringComparison.Ordinal))
                    {
                        string extTitle = CleanMarkup(extRaw);
                        if (!string.IsNullOrWhiteSpace(extTitle))
                            return extTitle;
                    }
                }
            }
            if (s.Equals("Tag_Extension_Religious", StringComparison.OrdinalIgnoreCase))
                return "Religious District";
        }

        if (s.StartsWith("Tag_Diocese_", StringComparison.OrdinalIgnoreCase) ||
            s.StartsWith("Tag_Settlement_", StringComparison.OrdinalIgnoreCase))
        {
            string? tagTitle = TryResolveShortLocTitle(lookup, $"%{s}Title", $"%{s}");
            if (!string.IsNullOrWhiteSpace(tagTitle))
                return tagTitle;
            int prefixLen = s.StartsWith("Tag_Diocese_", StringComparison.OrdinalIgnoreCase) ? "Tag_Diocese_".Length : "Tag_Settlement_".Length;
            string tagTail = SplitPascalCase(s[prefixLen..]);
            return string.IsNullOrWhiteSpace(tagTail) ? s : tagTail;
        }

        if (s.StartsWith("Effect_UnitAbility_", StringComparison.OrdinalIgnoreCase))
        {
            string uaSuffix = s["Effect_UnitAbility_".Length..];
            string? uaTitle = TryResolveShortLocTitle(lookup, $"%UnitAbility_{uaSuffix}Title", $"%UnitAbility{uaSuffix}Title", $"%{s}Title", $"%{s}");
            if (!string.IsNullOrWhiteSpace(uaTitle))
                return uaTitle;
            string uaLabel = SplitPascalCase(uaSuffix);
            if (!string.IsNullOrWhiteSpace(uaLabel))
                return uaLabel;
        }

        if (s.StartsWith("Effect_UnitPrototype_", StringComparison.OrdinalIgnoreCase) ||
            s.StartsWith("Effect_Unit_", StringComparison.OrdinalIgnoreCase))
        {
            string? unitTitle = TryResolveShortLocTitle(lookup, $"%{s}Title");
            if (!string.IsNullOrWhiteSpace(unitTitle))
                return unitTitle.Contains("Unit", StringComparison.OrdinalIgnoreCase) ? unitTitle : $"{unitTitle} Units";
            string rawTail = s.StartsWith("Effect_UnitPrototype_", StringComparison.OrdinalIgnoreCase)
                ? s["Effect_UnitPrototype_".Length..]
                : s["Effect_Unit_".Length..];
            if (rawTail.StartsWith("Has", StringComparison.Ordinal) && rawTail.Length > 3 && char.IsUpper(rawTail[3]))
                rawTail = rawTail[3..];
            else if (rawTail.StartsWith("Is", StringComparison.Ordinal) && rawTail.Length > 2 && char.IsUpper(rawTail[2]))
                rawTail = rawTail[2..];
            string unitLabel = SplitPascalCase(rawTail);
            if (!string.IsNullOrWhiteSpace(unitLabel))
                return unitLabel.Contains("Unit", StringComparison.OrdinalIgnoreCase) ? unitLabel : $"{unitLabel} Units";
        }

        if (s.StartsWith("Effect_LegacyTrait_", StringComparison.OrdinalIgnoreCase))
        {
            string traitDef = s["Effect_".Length..];
            string? traitTitle = TryResolveShortLocTitle(lookup, $"%{s}Title", $"%{traitDef}Title");
            if (!string.IsNullOrWhiteSpace(traitTitle))
                return traitTitle;
            string traitTail = SplitPascalCase(s["Effect_LegacyTrait_".Length..]);
            if (!string.IsNullOrWhiteSpace(traitTail))
                return traitTail;
        }

        if (s.StartsWith("GameEffect_CityFlags_", StringComparison.OrdinalIgnoreCase))
        {
            string? flagTitle = TryResolveShortLocTitle(lookup, $"%{s}Title");
            if (!string.IsNullOrWhiteSpace(flagTitle))
                return flagTitle;
            string flagLabel = SplitPascalCase(s["GameEffect_CityFlags_".Length..]);
            if (!string.IsNullOrWhiteSpace(flagLabel))
                return flagLabel.Contains("City", StringComparison.OrdinalIgnoreCase) ? flagLabel : $"{flagLabel} City";
        }

        string? gameEffectTitle = ResolveGameEffectTitle(s, lookup);
        if (!string.IsNullOrWhiteSpace(gameEffectTitle))
            return gameEffectTitle;

        string? empireBonusTitle = ResolveEmpireBonusTitle(s, lookup);
        if (!string.IsNullOrWhiteSpace(empireBonusTitle))
            return empireBonusTitle;

        if (s.StartsWith("CulturalProximity_", StringComparison.OrdinalIgnoreCase))
        {
            string? proxTitle = TryResolveShortLocTitle(lookup, $"%{s}Title", $"%{s}");
            if (!string.IsNullOrWhiteSpace(proxTitle))
                return proxTitle;
            string proxTail = SplitPascalCase(s["CulturalProximity_".Length..]);
            if (!string.IsNullOrWhiteSpace(proxTail))
                return proxTail;
        }

        if (s.StartsWith("POI_NaturalModifier", StringComparison.OrdinalIgnoreCase) ||
            s.StartsWith("Effect_NaturalModifier", StringComparison.OrdinalIgnoreCase))
        {
            string? natTitle = ResolveNaturalModifierTitle(s, lookup);
            if (!string.IsNullOrWhiteSpace(natTitle))
                return natTitle;
        }

        if (s.StartsWith("Biome_", StringComparison.OrdinalIgnoreCase))
        {
            string? biomeTitle = ResolveBiomeTitle(s, lookup);
            if (!string.IsNullOrWhiteSpace(biomeTitle))
                return biomeTitle;
        }

        return s
            .Replace("Effect_Extension_Base_", "")
            .Replace("Tag_Extension_", "")
            .Replace("Descriptor_", "");
    }

    public static string ResolveWonderPlacementHint(HumankindArena.Contracts.ArtificialWonderDto? w, string? defName = null)
    {
        if (w?.Prerequisites!=null || w?.PlacementRulesKnown!=null) return ActionAvailabilityEvaluator.FormatWonderEngineRequirements(w);
        if (w != null && !string.IsNullOrWhiteSpace(w.PlacementRequirements))
            return w.PlacementRequirements;
        if (w != null && !string.IsNullOrWhiteSpace(w.TerrainRequirementSummary))
            return w.TerrainRequirementSummary;
        if (w != null && (w.RequiresLuxuryDeposit || w.RequiresCoastalWater.HasValue || w.RequiresMountain || w.RequiresRiver || w.IsHolySite))
            return ActionAvailabilityEvaluator.FormatWonderEngineRequirements(w);
        if (w == null)
            return string.Empty;

        // Legacy pre-v0.6.17 archived recordings only (PlacementRulesKnown == null and no engine terrain fields).
        string def = ResolveParentEmpireWideDefinitionName(w.DefinitionName ?? defName);
        if (string.IsNullOrWhiteSpace(def)) return string.Empty;

        if (def.Contains("HangingGardens", StringComparison.OrdinalIgnoreCase))
            return "Requires Luxury Resource Deposit hex (Wondrous Luxury Extractor; can upgrade/replace existing Artisans Quarter)";
        if (def.Contains("ColossusOfRhodes", StringComparison.OrdinalIgnoreCase) ||
            def.Contains("LighthouseOfAlexandria", StringComparison.OrdinalIgnoreCase) ||
            def.Contains("StatueOfLiberty", StringComparison.OrdinalIgnoreCase) ||
            def.Contains("SydneyOperaHouse", StringComparison.OrdinalIgnoreCase))
            return "Requires Coastal Water / Lake hex adjacent to land";
        if (def.Contains("BigBen", StringComparison.OrdinalIgnoreCase) ||
            def.Contains("TajMahal", StringComparison.OrdinalIgnoreCase))
            return "Walkable land hex in City territory; Requires River hex";
        if (def.Contains("MachuPicchu", StringComparison.OrdinalIgnoreCase) ||
            def.Contains("ChristTheRedeemer", StringComparison.OrdinalIgnoreCase) ||
            def.Contains("MaunaKea", StringComparison.OrdinalIgnoreCase))
            return "Requires Mountain hex";
        if (def.Contains("Stonehenge", StringComparison.OrdinalIgnoreCase) ||
            def.Contains("LadyMaryOfZion", StringComparison.OrdinalIgnoreCase) ||
            def.Contains("AngkorWat", StringComparison.OrdinalIgnoreCase) ||
            def.Contains("NotreDame", StringComparison.OrdinalIgnoreCase) ||
            def.Contains("GreatMosqueOfDjenne", StringComparison.OrdinalIgnoreCase) ||
            def.Contains("TodaiJi", StringComparison.OrdinalIgnoreCase) ||
            def.Contains("SaintBasilsCathedral", StringComparison.OrdinalIgnoreCase) ||
            def.Contains("SaintMaryOfFlower", StringComparison.OrdinalIgnoreCase) ||
            def.Contains("StMaryofFlower", StringComparison.OrdinalIgnoreCase))
            return "Walkable land hex in City territory (also acts as Holy Site)";
        if (def.StartsWith("Extension_ArtificialWonder_", StringComparison.OrdinalIgnoreCase))
            return "Walkable land hex in City territory";
        return string.Empty;
    }

    public static bool IsIndependentMinorEmpireIndex(HumankindArena.Contracts.EmpireCompleteHumanView view, int empireIndex)
    {
        // A slot beyond the major empires also includes the lesser empire.
        // Only a known people or an observed native owner class can identify one.
        if (view?.Meta==null || empireIndex<0 || empireIndex==view.Meta.EmpireIndex ||
            empireIndex<view.Meta.NumberOfMajorEmpires || view.Diplomacy?.MajorRelations?.Any(r=>r?.OtherEmpireIndex==empireIndex)==true ||
            view.Meta.KnownFameStandings?.Any(f=>f?.EmpireIndex==empireIndex)==true)return false;
        var reports=view.Military?.VisibleForeignArmies?.Where(a=>a!=null && a.OwnerEmpireIndex==empireIndex).ToArray();
        if (reports?.Any(a=>a.IsAnimal==true || a.IsMinorEmpireArmy==false)==true)return false;
        return view.Diplomacy?.KnownMinorFactions?.Any(m=>m?.MinorEmpireIndex==empireIndex)==true ||
            reports?.Any(a=>a.IsMinorEmpireArmy==true)==true;
    }

    public static bool IsWildlifeArmy(HumankindArena.Contracts.ArmyCompleteState? army)=>
        army is {IsAnimal:true,IsMinorEmpireArmy:false};

    public static string FormatEmpireActorLabel(HumankindArena.Contracts.EmpireCompleteHumanView view, int empireIndex)
    {
        if (empireIndex == view.Meta.EmpireIndex)
            return $"E{empireIndex} (You)";
        var minor = view.Diplomacy.KnownMinorFactions.FirstOrDefault(m => m.MinorEmpireIndex == empireIndex);
        if (minor != null)
        {
            string mName = ToPureEnglishName(minor.Name, $"Minor_{empireIndex}");
            return $"Independent People `{mName}` (Minor #{empireIndex}, {(minor.IsPeaceful==true ? "Peaceful" : minor.IsPeaceful==false ? "Peaceful=False" : "Unknown")})";
        }
        var major = view.Diplomacy.MajorRelations.FirstOrDefault(r => r.OtherEmpireIndex == empireIndex);
        if (major != null)
        {
            string eName = ToPureEnglishName(major.OtherEmpireName, $"Empire_{empireIndex}");
            return $"E{empireIndex} ({eName})";
        }
        if(ParticipantWildlife(view,empireIndex))return "Wildlife (no diplomatic contact)";
        var contacts=view.Military?.VisibleForeignArmies?.Where(a=>a!=null && a.OwnerEmpireIndex==empireIndex).ToArray();
        if (empireIndex>=0 && contacts is {Length:>0} && contacts.All(IsWildlifeArmy) && empireIndex>=view.Meta.NumberOfMajorEmpires)
            return $"Wildlife (Fauna #{empireIndex})";
        if (IsIndependentMinorEmpireIndex(view,empireIndex))return $"Independent People (Minor #{empireIndex})";
        if (empireIndex<0)return "unknown";
        if (contacts is {Length:>0} && empireIndex<view.Meta.NumberOfMajorEmpires)
            return $"E{empireIndex} (visible banner, no current diplomatic record)";
        if (view.Meta.NumberOfMajorEmpires>0 && empireIndex>=view.Meta.NumberOfMajorEmpires)
            return "Unidentified faction (no diplomatic contact)";
        return $"E{empireIndex}";
    }
}
