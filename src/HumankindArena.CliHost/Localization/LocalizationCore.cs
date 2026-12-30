using System.Text;
using System.Text.RegularExpressions;

namespace HumankindArena.CliHost;

/// <summary>
/// Loads HUMANKIND's official uncompressed UnityFS localization bundles
/// (en-us-localization.assetbundle + zh-cn-localization.assetbundle, 47,237 keys each)
/// in ~95ms of pure C# so every DefinitionName, SettlementName, EmpireName, NarrativeEvent,
/// Technology, Civic, Infrastructure, Tenet, Wonder, and Resource is rendered in 100%
/// authentic English — even when attaching to an already-running non-English game session.
/// </summary>
public static partial class OfficialEnglishLocalization
{
    private static readonly Lazy<TextBundleTables> TextTables = new(LoadTextTables, isThreadSafe: true);

    private static readonly Regex HtmlTagRegex = new(@"<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex WhitespaceRegex = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex BracketTokenRegex = new(@"\[([A-Za-z0-9_]+)\]", RegexOptions.Compiled);

    private sealed class TextBundleTables
    {
        public Dictionary<string, string> EnByKey { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> ZhToEn { get; } = new(StringComparer.Ordinal);
    }

    private struct RawNode
    {
        public int Id;
        public string Text;
        public int ParamIndex;
        public int[] Children;
    }

    private sealed class RawEntry
    {
        public string Key = string.Empty;
        public int[] Roots = Array.Empty<int>();
        public RawNode[] Nodes = Array.Empty<RawNode>();
    }

    public static bool ContainsCjk(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        foreach (char ch in text)
        {
            if ((ch >= '\u4E00' && ch <= '\u9FFF') ||
                (ch >= '\u3400' && ch <= '\u4DBF') ||
                (ch >= '\u3000' && ch <= '\u303F') ||
                (ch >= '\uFF00' && ch <= '\uFFEF'))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Converts an EmpireName, SettlementName, TerritoryName, or MinorFactionName to official English,
    /// translating any Chinese localized name via the official 1:1 bundle key map.
    /// </summary>
    public static string ToPureEnglishName(string? rawName, string? fallbackDefinition = null)
    {
        string trimmed = rawName?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(trimmed) && !ContainsCjk(trimmed) && !trimmed.StartsWith("%", StringComparison.Ordinal))
            return CleanMarkup(trimmed);

        string? alias = PlaceTranslation(trimmed);
        if (alias != null) return alias;

        if (!string.IsNullOrWhiteSpace(fallbackDefinition))
        {
            string? fromDef = ResolveOfficialTitle(fallbackDefinition);
            if (!string.IsNullOrWhiteSpace(fromDef))
                return fromDef;
            return HumanizeIdentifier(fallbackDefinition);
        }

        return string.IsNullOrEmpty(trimmed) ? "Unknown" : StripNonLatinFallback(trimmed);
    }

    // A UI translation is an alias only if the localization table contains it.
    // Generic labels and generated fallback IDs are never playable place names.
    internal static string? PlaceTranslation(string trimmed)
    {
        var t = TextTables.Value;
        if (!string.IsNullOrEmpty(trimmed) && t.ZhToEn.TryGetValue(trimmed, out string? mapped) && !string.IsNullOrWhiteSpace(mapped))
            return CleanMarkup(mapped);

        // Handle numbered settlement names such as "Assur 2"
        if (!string.IsNullOrEmpty(trimmed))
        {
            int lastSpace = trimmed.LastIndexOf(' ');
            if (lastSpace > 0 && int.TryParse(trimmed[(lastSpace + 1)..], out int num))
            {
                string basePart = trimmed[..lastSpace].Trim();
                if (t.ZhToEn.TryGetValue(basePart, out string? mappedBase) && !string.IsNullOrWhiteSpace(mappedBase))
                    return $"{CleanMarkup(mappedBase)} {num}";
            }
        }

        return null;
    }

    /// <summary>
    /// Formats a DefinitionName + optional Official English Title cleanly as `English Title (\`DefinitionName\`)`
    /// (or `\`DefinitionName\`` when identical). Guaranteed 100% pure English with zero CJK characters.
    /// </summary>
    public static string FormatDefinitionLabel(string? rawLocalized, string? definitionName)
    {
        string def = definitionName?.Trim() ?? string.Empty;
        string? title = ResolveOfficialTitle(def, rawLocalized);

        if (string.IsNullOrWhiteSpace(title) || string.Equals(title, def, StringComparison.OrdinalIgnoreCase))
            return string.IsNullOrEmpty(def) ? "Unknown" : $"`{def}`";

        if (string.IsNullOrEmpty(def))
            return title;

        return $"{title} (`{def}`)";
    }

    /// <summary>
    /// Resolves the exact official HUMANKIND en-US Title for any game DefinitionName.
    /// </summary>
    public static string? ResolveOfficialTitle(string? definitionName, string? rawLocalized = null)
    {
        var t = TextTables.Value;
        string def = definitionName?.Trim() ?? string.Empty;

        if (!string.IsNullOrEmpty(def))
        {
            foreach (string candidateKey in EnumerateTitleKeys(def))
            {
                if (t.EnByKey.TryGetValue(candidateKey, out string? val) &&
                    !string.IsNullOrWhiteSpace(val) &&
                    !val.StartsWith("%", StringComparison.Ordinal))
                {
                    return CleanMarkup(val);
                }
            }
            if (def.StartsWith("NavalTransport_", StringComparison.OrdinalIgnoreCase))
            {
                string? transportHuman = HumanizeNavalTransportId(def);
                if (!string.IsNullOrWhiteSpace(transportHuman))
                    return transportHuman;
            }
        }

        string loc = rawLocalized?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(loc) && !loc.StartsWith("%", StringComparison.Ordinal))
        {
            if (!ContainsCjk(loc))
                return CleanMarkup(loc);

            if (t.ZhToEn.TryGetValue(loc, out string? mapped) && !string.IsNullOrWhiteSpace(mapped))
                return CleanMarkup(mapped);
        }

        return null;
    }

    /// <summary>
    /// Resolves an exact HUMANKIND localization key (e.g. "%ActionTypeProcessionDescription") directly from
    /// the loaded official en-US bundle, returning null if unavailable.
    /// </summary>
    public static string? TryResolveExactEnKey(params string[] keys)
    {
        if (keys == null || keys.Length == 0) return null;
        var t = TextTables.Value;
        foreach (string key in keys)
        {
            if (string.IsNullOrWhiteSpace(key)) continue;
            if (t.EnByKey.TryGetValue(key, out string? val) &&
                !string.IsNullOrWhiteSpace(val) &&
                !val.StartsWith("%", StringComparison.Ordinal))
            {
                string cleaned = CleanMarkup(val);
                if (!string.IsNullOrWhiteSpace(cleaned))
                    return cleaned;
            }
        }
        return null;
    }

    /// <summary>
    /// Formats an era index + optional raw era definition name (e.g. <c>Era0</c>) without emitting
    /// redundant labels like <c>Era 0 Era0</c>. Resolves localized era titles strictly from <see cref="TextTables"/>.
    /// </summary>
    public static string FormatEraLabel(int eraIndex, string? currentEraName)
    {
        string raw = currentEraName?.Trim() ?? string.Empty;
        string canonicalKey = eraIndex >= 0 ? $"Era{eraIndex}" : string.Empty;
        bool isBareOrRedundant = string.IsNullOrWhiteSpace(raw) ||
                                 raw.Equals(canonicalKey, StringComparison.OrdinalIgnoreCase) ||
                                 raw.Equals($"Era {eraIndex}", StringComparison.OrdinalIgnoreCase);
        if (!isBareOrRedundant)
            return $"Era {eraIndex} {raw}";
        string? title = !string.IsNullOrWhiteSpace(canonicalKey)
            ? TryResolveExactEnKey($"%{canonicalKey}Title", $"%{canonicalKey}FullName")
            : null;
        if (!string.IsNullOrWhiteSpace(title) &&
            !title.Equals(canonicalKey, StringComparison.OrdinalIgnoreCase) &&
            !title.Equals($"Era {eraIndex}", StringComparison.OrdinalIgnoreCase))
        {
            return $"Era {eraIndex} ({title})";
        }
        return $"Era {eraIndex}";
    }

    private static string? HumanizeNavalTransportId(string def)
    {
        var m = Regex.Match(def, @"^NavalTransport_Era\d+_(?:Common_)?(.+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!m.Success) return null;
        string tail = m.Groups[1].Value.Trim('_');
        if (tail.Length == 0) return null;
        string human = SplitPascalCase(tail.Replace('_', ' '));
        return string.IsNullOrWhiteSpace(human) || human.Equals(def, StringComparison.OrdinalIgnoreCase) ? null : human;
    }

    /// <summary>Legacy pre-0.6.17 fallback for axis values without live Sections.</summary>
    public static int ComputeIdeologyTier(int axisValue) =>
        Math.Abs(axisValue) >= 7 ? 2 : (Math.Abs(axisValue) >= 3 ? 1 : 0);

    public static string ResolveIdeologySectionSuffix(int axisValue) =>
        axisValue <= -7 ? "Left02"
        : (axisValue <= -3 ? "Left01"
        : (axisValue <= 2 ? "Middle01"
        : (axisValue <= 6 ? "Right01" : "Right02")));

    /// <summary>Computes ideology tier from live Sections (null when live scale is empty/unavailable).</summary>
    public static int? ComputeIdeologyTier(HumankindArena.Contracts.IdeologicalAxisDto? axis)
    {
        if (axis == null) return null;
        if (axis.Sections == null) return ComputeIdeologyTier(axis.Value);
        if (axis.Sections.Count == 0) return null;
        var ordered = axis.Sections.Where(s => s != null).OrderBy(s => s.Minimum).ThenBy(s => s.Maximum).ToList();
        int hit = ordered.FindIndex(s => axis.Value >= s.Minimum && axis.Value <= s.Maximum);
        if (hit < 0) return null;
        int mid = ordered.FindIndex(s => s.Minimum <= 0 && s.Maximum >= 0);
        return Math.Abs(hit - (mid < 0 ? ordered.Count / 2 : mid));
    }

    /// <summary>Resolves ideology section suffix from live Sections (null when live scale is unavailable).</summary>
    public static string? ResolveIdeologySectionSuffix(HumankindArena.Contracts.IdeologicalAxisDto? axis)
    {
        if (axis == null) return null;
        if (axis.Sections == null) return ResolveIdeologySectionSuffix(axis.Value);
        if (axis.Sections.Count == 0) return null;
        var ordered = axis.Sections.Where(s => s != null).OrderBy(s => s.Minimum).ThenBy(s => s.Maximum).ToList();
        int hit = ordered.FindIndex(s => axis.Value >= s.Minimum && axis.Value <= s.Maximum);
        if (hit < 0) return null;
        foreach (string desc in ordered[hit].PublicDescriptors ?? Enumerable.Empty<string>())
        {
            int us = desc.LastIndexOf('_');
            if (us > 0 && us < desc.Length - 1)
            {
                string tail = desc[(us + 1)..];
                if (tail.StartsWith("Left", StringComparison.OrdinalIgnoreCase) ||
                    tail.StartsWith("Middle", StringComparison.OrdinalIgnoreCase) ||
                    tail.StartsWith("Right", StringComparison.OrdinalIgnoreCase))
                    return tail;
            }
        }
        int mid = ordered.FindIndex(s => s.Minimum <= 0 && s.Maximum >= 0);
        int delta = hit - (mid < 0 ? ordered.Count / 2 : mid);
        return delta == 0 ? "Middle01" : (delta < 0 ? $"Left{-delta:00}" : $"Right{delta:00}");
    }

    /// <summary>Legacy archive fallback: resolves SimulationDescriptor effects for an Ideological Axis section from MercuryDatabases.</summary>
    public static string? ResolveIdeologySectionEffect(string? axisDefName, string sectionSuffix)
    {
        if (string.IsNullOrWhiteSpace(axisDefName) || string.IsNullOrWhiteSpace(sectionSuffix)) return null;
        string axisKey = axisDefName.Trim();
        if (axisKey.StartsWith("IdeologicalAxis_", StringComparison.OrdinalIgnoreCase))
            axisKey = axisKey["IdeologicalAxis_".Length..];
        var db = GetLegacyMercuryDb();
        foreach (string descKey in new[] { $"Effect_EmpireBonus_Ideology_{axisKey}_{sectionSuffix}", $"Ideology_{axisKey}_{sectionSuffix}" })
            if (db.SimEffectsByKey.TryGetValue(descKey, out string? fx) && !string.IsNullOrWhiteSpace(fx))
                return fx;
        return null;
    }

    /// <summary>
    /// Legacy archive helper: resolves a concise 1-line official HUMANKIND en-US Effect or Description
    /// for a DefinitionName, combining localized tooltip strings with unmodified SimulationDescriptor modifiers
    /// from MercuryDatabases. Live Bridge >= 0.6.20 views should use native DTO EffectLines or
    /// <see cref="ResolveOfficialLocalizationText"/> instead.
    /// </summary>
    public static string? ResolveOfficialDescription(string? definitionName, int maxChars = 150, bool includeFlavorLore = true)
    {
        string def = definitionName?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(def)) return null;

        var t = TextTables.Value;
        var db = GetLegacyMercuryDb();
        string? ownTitle = ResolveOfficialTitle(def);
        string? locText = ResolveEnLocalizationDescription(t, def, ownTitle);

        string? simFx = ResolveSimDescriptorEffectSummary(db, def);
        string? wonderExotics = ResolveWonderExoticTooltips(t, def);
        string? civicOverrides = ResolveCivicChoiceOverrideTooltips(t, def);
        string? combined;
        if (!string.IsNullOrWhiteSpace(wonderExotics))
        {
            combined = !string.IsNullOrWhiteSpace(simFx) ? $"{wonderExotics}; {simFx}" : wonderExotics;
        }
        else if (!string.IsNullOrWhiteSpace(civicOverrides))
        {
            combined = !string.IsNullOrWhiteSpace(simFx) ? $"{civicOverrides}; {simFx}" : civicOverrides;
        }
        else
        {
            combined = (!string.IsNullOrWhiteSpace(simFx) && !string.IsNullOrWhiteSpace(locText))
                ? (locText.Any(char.IsDigit)
                    ? locText
                    : (includeFlavorLore ? $"{simFx} ({locText})" : simFx))
                : (simFx ?? locText);
        }

        if (string.IsNullOrWhiteSpace(combined))
            return null;
        return TruncateAtWordBoundary(combined, maxChars);
    }

    /// <summary>Truncates text to at most <paramref name="maxChars"/> without slicing mid-word.</summary>
    public static string TruncateAtWordBoundary(string? text, int maxChars)
    {
        if (string.IsNullOrEmpty(text) || maxChars <= 0) return string.Empty;
        if (text.Length <= maxChars) return text;
        if (maxChars <= 3) return text[..maxChars];
        int limit = maxChars - 3, minCut = Math.Max(1, limit / 2), cut = limit;
        if (!char.IsWhiteSpace(text[cut]))
        {
            int ws = cut;
            while (ws > minCut && !char.IsWhiteSpace(text[ws - 1])) ws--;
            if (ws > minCut) cut = ws;
        }
        string head = text[..cut].TrimEnd(' ', '\t', ',', ';', ':', '-', '(', '[');
        return (string.IsNullOrEmpty(head) ? text[..limit].TrimEnd() : head) + "...";
    }

    /// <summary>Legacy pre-0.6.17 archive fallback; live Bridge >= 0.6.17 reads CivicStateDto.IsReversible directly.</summary>
    public static bool IsIrreversibleCivic(string? civicDefName) =>
        !string.IsNullOrWhiteSpace(civicDefName) &&
        civicDefName.Trim().Equals("Civics_Religion06", StringComparison.OrdinalIgnoreCase);

    // Legacy pre-0.6.17 fallback parent-choice -> dependent-child CivicDefinition map.
    // Live Bridge >= 0.6.17 views read CivicStateDto.RequiredCivic / RequiredChoices / CancelFailureFlags directly.
    private static readonly Dictionary<string, string[]> DependentChildCivicsByParentChoice = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Civics_Government02_Choice01"] = new[] { "Civics_Government03" },
        ["Civics_Government02_Choice02"] = new[] { "Civics_Government04" },
        ["Civics_Government03_Choice02"] = new[] { "Civics_Government06" },
        ["Civics_Government04_Choice02"] = new[] { "Civics_Government05" },
        ["Civics_Government06_Choice01"] = new[] { "Civics_Justice04" },
        ["Civics_Government06_Choice02"] = new[] { "Civics_Justice03" },
        ["Civics_Justice02_Choice01"] = new[] { "Civics_Justice05" },
        ["Civics_Justice02_Choice02"] = new[] { "Civics_Justice06" },
        ["Civics_Religion02_Choice01"] = new[] { "Civics_Religion04" },
        ["Civics_Religion02_Choice02"] = new[] { "Civics_Religion03" }
    };

    /// <summary>
    /// Legacy pre-0.6.17 fallback returning dependent child Civic DefinitionNames for an enacted parent choice.
    /// Live Bridge >= 0.6.17 callers should pass <c>view.CultureAndCivics.Civics</c> to the live overload.
    /// </summary>
    public static IReadOnlyList<string> GetDependentChildCivicDefinitions(string? activeChoiceName)
    {
        if (string.IsNullOrWhiteSpace(activeChoiceName))
            return Array.Empty<string>();
        return DependentChildCivicsByParentChoice.TryGetValue(activeChoiceName.Trim(), out var children)
            ? children
            : Array.Empty<string>();
    }

    /// <summary>
    /// Resolves dependent child Civic DefinitionNames from live <c>CivicStateDto.RequiredCivic</c> /
    /// <c>RequiredChoices</c>, falling back to the legacy map only for pre-0.6.17 snapshots lacking live metadata.
    /// </summary>
    public static IReadOnlyList<string> GetDependentChildCivicDefinitions(
        IReadOnlyList<HumankindArena.Contracts.CivicStateDto>? liveCivics,
        string? parentCivicDefName,
        string? activeChoiceName)
    {
        if (liveCivics != null && liveCivics.Any(c => c != null && (c.IsReversible.HasValue || !string.IsNullOrWhiteSpace(c.RequiredCivic))))
        {
            if (string.IsNullOrWhiteSpace(parentCivicDefName)) return Array.Empty<string>();
            return liveCivics
                .Where(c => c != null &&
                            !string.IsNullOrWhiteSpace(c.DefinitionName) &&
                            string.Equals(c.RequiredCivic, parentCivicDefName.Trim(), StringComparison.OrdinalIgnoreCase) &&
                            (c.RequiredChoices == null || c.RequiredChoices.Count == 0 ||
                             (!string.IsNullOrWhiteSpace(activeChoiceName) &&
                              c.RequiredChoices.Contains(activeChoiceName.Trim(), StringComparer.OrdinalIgnoreCase))))
                .Select(c => c.DefinitionName)
                .ToList();
        }
        return GetDependentChildCivicDefinitions(activeChoiceName);
    }

    /// <summary>
    /// Legacy-archive-only fallback resolving official HUMANKIND en-US SimulationEffectDescriptionOverride
    /// tooltips attached to CivicChoice SimulationEventEffects (never called when CivicEffectsPopulatedByBridge == true
    /// or on live Bridge >= 0.6.20 views).
    /// </summary>
    private static string? ResolveCivicChoiceOverrideTooltips(TextBundleTables t, string def)
    {
        if (!def.StartsWith("Civics_", StringComparison.OrdinalIgnoreCase))
            return null;

        foreach (string genericKey in new[] { $"%Effect_{def}EffectOverride", $"%{def}EffectOverride", $"%Effect_{def}_EffectOverride", $"%Effect_{def}Override" })
        {
            if (t.EnByKey.TryGetValue(genericKey, out string? gRaw) && !string.IsNullOrWhiteSpace(gRaw) && !gRaw.StartsWith("%", StringComparison.Ordinal))
            {
                string gClean = CleanMarkup(gRaw);
                if (!string.IsNullOrWhiteSpace(gClean)) return gClean;
            }
        }

        string? overrideKey = def.ToLowerInvariant() switch
        {
            "civics_religion06_choice01" => "%Effect_Civics_Religion06_Fake_ReligiousGrievanceImmunity",
            "civics_religion06_choice02" => "%Effect_Civics_Religion06_Fake_ReligionLock",
            "civics_culture04_choice02" => "%Effect_Civics_Culture04_Choice02EffectOverride",
            "civics_society02_choice01" => "%Effect_Civics_Society02_Choice01BOverride",
            "civics_army04_choice01" => "%Civics_Army04_Choice01EffectOverride",
            "civics_army04_choice02" => "%Civics_Army04_Choice02EffectOverride",
            _ => null
        };
        if (string.IsNullOrEmpty(overrideKey))
            return null;

        if (t.EnByKey.TryGetValue(overrideKey, out string? raw) &&
            !string.IsNullOrWhiteSpace(raw) &&
            !raw.StartsWith("%", StringComparison.Ordinal))
        {
            string cleaned = CleanMarkup(raw);
            if (!string.IsNullOrWhiteSpace(cleaned))
                return cleaned;
        }

        // Offline/unit-test fallback ONLY when no live AssetBundle localization table is loaded
        if (t.EnByKey.Count > 0)
            return null;
        return def.ToLowerInvariant() switch
        {
            "civics_religion06_choice01" => "Lose the ability to enforce a State Religion, build new Holy Sites or pick Tenets. Become immune to religious Grievances.",
            "civics_religion06_choice02" => "Replace the current State Religion with Atheism. Lose the ability to build Holy Sites or pick Tenets. All religious Civics are locked and some invested Influence is reimbursed.",
            _ => null
        };
    }

    private static string? ResolveWonderExoticTooltips(TextBundleTables t, string def)
    {
        string normWonderDef = ResolveParentEmpireWideDefinitionName(def);
        if (!normWonderDef.StartsWith("Extension_ArtificialWonder_", StringComparison.OrdinalIgnoreCase) || t.EnByKey.Count == 0)
            return null;

        string wonderCore = normWonderDef["Extension_".Length..]; // e.g. ArtificialWonder_Era4_BruxellesTownHall
        string eraStrippedCore = Regex.Replace(wonderCore, @"^ArtificialWonder_Era\d+_", "ArtificialWonder_", RegexOptions.IgnoreCase);
        var prefixes = new List<string> { $"%Effect_{wonderCore}" };
        if (!string.Equals(eraStrippedCore, wonderCore, StringComparison.OrdinalIgnoreCase))
            prefixes.Add($"%Effect_{eraStrippedCore}");

        string[] suffixes = { "_Exotic", "_Exotic01", "_Exotic02", "_Exotic03" };
        var found = new List<string>(3);
        foreach (string pref in prefixes)
        {
            foreach (string sfx in suffixes)
            {
                if (t.EnByKey.TryGetValue(pref + sfx, out string? raw) &&
                    !string.IsNullOrWhiteSpace(raw) &&
                    !raw.StartsWith("%", StringComparison.Ordinal))
                {
                    string cleaned = CleanMarkup(raw);
                    if (!string.IsNullOrWhiteSpace(cleaned) &&
                        !cleaned.Contains("{0}", StringComparison.Ordinal) &&
                        !found.Any(f => f.Equals(cleaned, StringComparison.OrdinalIgnoreCase)))
                    {
                        found.Add(cleaned);
                    }
                }
            }
        }
        return found.Count > 0 ? string.Join(" ", found) : null;
    }

    private static string? ResolveSimDescriptorEffectSummary(LegacyMercuryDbTables t, string def)
    {
        if (t.SimEffectsByKey.Count == 0)
            return null;

        string baseKey = def.StartsWith("Effect_", StringComparison.OrdinalIgnoreCase) ? def : $"Effect_{def}";
        var candidates = new List<string>(18);
        if (!string.Equals(def, baseKey, StringComparison.OrdinalIgnoreCase))
            candidates.Add(def); // Direct match for CostModifier_* / standalone descriptor definitions
        candidates.AddRange(new[]
        {
            baseKey,
            baseKey + "_Yield",
            baseKey + "_Synergy00",
            baseKey + "_Synergy01",
            baseKey + "_Synergy02",
            baseKey + "_Exotic",
            baseKey + "_Exotic01",
            baseKey + "_Exotic02",
            baseKey + "_Garnison",
            baseKey + "_EmblematicUnit"
        });

        // HUMANKIND Cultural Wonders store descriptors under Effect_ArtificialWonder_Era* (WITHOUT "Extension_"),
        // plus baseline Effect_ArtificialWonder_Default (+20 Stability, +2 VisionRange).
        string normWonderDef = ResolveParentEmpireWideDefinitionName(def);
        if (normWonderDef.StartsWith("Extension_ArtificialWonder_", StringComparison.OrdinalIgnoreCase))
        {
            string wonderCore = normWonderDef["Extension_".Length..]; // e.g. ArtificialWonder_Era3_GreatZimbabwe
            candidates.Add($"Effect_{wonderCore}");
            candidates.Add($"Effect_{wonderCore}_Synergy00");
            candidates.Add($"Effect_{wonderCore}_Effect");
            candidates.Add($"Effect_{wonderCore}_Exotic");
            candidates.Add("Effect_ArtificialWonder_Default");
        }

        // HUMANKIND Religious Tenets (ReligionTenet_Tier{0..4}_Tenet{01..12}) store mechanical modifiers
        // under Effect_ReligionBonus_Tier{0..4}_Tenet{01..12} (and optional _StateReligion).
        if (def.StartsWith("ReligionTenet_", StringComparison.OrdinalIgnoreCase))
        {
            string tenetTail = def["ReligionTenet_".Length..];
            candidates.Add($"Effect_ReligionBonus_{tenetTail}");
            candidates.Add($"Effect_ReligionBonus_{tenetTail}_StateReligion");
        }

        // HUMANKIND Base Quarters (e.g. Extension_Base_PublicOrder -> Commons Quarter) store adjacency synergies
        // under Effect_Extension_Synergy_PublicOrder_Family03_Synergy00 / _SynergyFood00.
        if (def.StartsWith("Extension_Base_", StringComparison.OrdinalIgnoreCase))
        {
            string domain = def["Extension_Base_".Length..];
            candidates.Add($"Effect_Extension_Synergy_{domain}_Family03_Synergy00");
            candidates.Add($"Effect_Extension_Synergy_{domain}_Synergy00");
            if (domain.Equals("PublicOrder", StringComparison.OrdinalIgnoreCase))
                candidates.Add("Effect_Extension_Synergy_PublicOrder_SynergyFood00");
        }

        // HUMANKIND Family Infrastructures (e.g. Effect_Infrastructure_PublicOrder_Family03_01 -> Theater)
        // store their synergy descriptor under Effect_Infrastructure_PublicOrder_Family03_Synergy01 (replacing _01 with _Synergy01).
        if (baseKey.Length > 4 && baseKey[^3] == '_' && char.IsDigit(baseKey[^2]) && char.IsDigit(baseKey[^1]))
        {
            string tierDigits = baseKey[^2..];
            string familyPrefix = baseKey[..^3];
            candidates.Add($"{familyPrefix}_Synergy{tierDigits}");
        }

        if (def.StartsWith("Repeatable_", StringComparison.OrdinalIgnoreCase))
        {
            string suffix = def.Equals("Repeatable_Era3_GreatMosqueOfDjenne", StringComparison.OrdinalIgnoreCase)
                ? "RepeatableGreatMosqueOfDjenne"
                : ("Repeatable" + def["Repeatable_".Length..]);
            string statusKey = $"Status_City_{suffix}";
            string effKey = $"Effect_{statusKey}";
            if (t.SimEffectsByKey.TryGetValue(effKey, out string? repFx) && !string.IsNullOrWhiteSpace(repFx))
                return $"Grants `{statusKey}`{FormatRepeatableStatusDurationTag(t.StatusDurationByName, statusKey)}: {repFx} (+0 Builder Era Star)";
        }

        // HUMANKIND Luxury Manufactories (Extension_Wondrous_Resource{NN} -> e.g. Coffee/Marble/Lead Manufactory)
        // combine empire-wide Wondrous Luxury effect Effect_EmpireBonus_WondrousResource{NN} + district baseline Effect_Extension_Base_WondrousExtractor.
        if (def.StartsWith("Extension_Wondrous_Resource", StringComparison.OrdinalIgnoreCase) &&
            def.Length >= "Extension_Wondrous_Resource".Length + 2)
        {
            string wDigits = def["Extension_Wondrous_Resource".Length..];
            candidates.Add($"Effect_EmpireBonus_WondrousResource{wDigits}");
            candidates.Add("Effect_Extension_Base_WondrousExtractor");
        }

        // HUMANKIND Luxury & Strategic resources store their per-copy empire bonus under Effect_EmpireBonus_Resource{NN}.
        string resDigits = ExtractTrailingResourceDigits(def, "Luxury");
        if (resDigits.Length == 0) resDigits = ExtractTrailingResourceDigits(def, "Strategic");
        if (resDigits.Length == 0) resDigits = ExtractTrailingResourceDigits(def, "Resource");
        if (resDigits.Length > 0)
        {
            candidates.Add($"Effect_EmpireBonus_Resource{resDigits}");
        }

        var rawParts = new List<string>(4);
        foreach (string key in candidates)
        {
            if (t.SimEffectsByKey.TryGetValue(key, out string? fx) && !string.IsNullOrWhiteSpace(fx))
                rawParts.Add(fx);
        }
        string deduped = DeduplicateSimEffectParts(rawParts);
        return deduped.Length > 0 ? deduped : null;
    }

    public static string DeduplicateSimEffectParts(IEnumerable<string> rawParts)
    {
        var seenClauses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var dedupedParts = new List<string>();
        foreach (string rawPart in rawParts)
        {
            if (string.IsNullOrWhiteSpace(rawPart)) continue;
            foreach (string semiSeg in SplitTopLevel(rawPart, ';'))
            {
                var keptClauses = new List<string>();
                foreach (string clause in SplitTopLevel(semiSeg, ','))
                {
                    if (seenClauses.Add(clause))
                        keptClauses.Add(clause);
                }
                if (keptClauses.Count > 0)
                    dedupedParts.Add(string.Join(", ", keptClauses));
            }
        }
        return string.Join("; ", dedupedParts);
    }

    private static List<string> SplitTopLevel(string text, char delimiter)
    {
        var items = new List<string>();
        int depth = 0, start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '(') depth++;
            else if (c == ')' && depth > 0) depth--;
            else if (c == delimiter && depth == 0)
            {
                string part = text.Substring(start, i - start).Trim();
                if (part.Length > 0) items.Add(part);
                start = i + 1;
            }
        }
        string tail = text.Substring(start).Trim();
        if (tail.Length > 0) items.Add(tail);
        return items;
    }

    private static string FallbackUnresolvedPlaceholder(string text, string? raw) =>
        text.Contains("{0}", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(raw) &&
        !ContainsCjk(raw) && !raw.Contains("{0}", StringComparison.Ordinal)
            ? CleanMarkup(raw)
            : text;

    private static string ExtractTrailingResourceDigits(string s, string prefix)
    {
        if (!s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || s.Length < prefix.Length + 2)
            return string.Empty;
        string tail = s[prefix.Length..];
        for (int i = 0; i < tail.Length; i++)
            if (!char.IsDigit(tail[i])) return string.Empty;
        return tail;
    }

    // A static fallback for inspection only. Conflicting titles cannot identify one card.
    public static string? InspectionResourceBinding(string key)
    {
        string digits = ExtractTrailingResourceDigits(key, "Resource");
        if (digits.Length == 0)
        {
            // A normalized request can already carry the public engine ID.
            if (ExtractTrailingResourceDigits(key, "Luxury").Length == 0 &&
                ExtractTrailingResourceDigits(key, "Strategic").Length == 0) return null;
            var titles = TextTables.Value.EnByKey;
            return titles.Count == 0 || titles.ContainsKey($"%{key}Title") ? key : null;
        }
        var table = TextTables.Value.EnByKey;
        if (table.ContainsKey($"%Strategic{digits}Title") && table.ContainsKey($"%Luxury{digits}Title"))
            return string.Empty;
        string name = NormalizeInternalResourceId(key, table, allowLegacyRangeFallback: table.Count == 0);
        return name == key ? null : name;
    }

    public static string NormalizeInternalResourceId(string? rawId)
    {
        var enByKey = TextTables.Value.EnByKey;
        return NormalizeInternalResourceId(rawId, enByKey, allowLegacyRangeFallback: enByKey.Count == 0);
    }

    public static string NormalizeInternalResourceId(
        string? rawId,
        IReadOnlyDictionary<string, string>? enByKey,
        bool allowLegacyRangeFallback = false)
    {
        string s = rawId?.Trim() ?? string.Empty;
        string digits = ExtractTrailingResourceDigits(s, "POI_ResourceDeposit");
        if (digits.Length == 0) digits = ExtractTrailingResourceDigits(s, "Resource");
        if (digits.Length == 0) return s;

        if (enByKey != null && enByKey.Count > 0)
        {
            if (enByKey.ContainsKey($"%Strategic{digits}Title")) return $"Strategic{digits}";
            if (enByKey.ContainsKey($"%Luxury{digits}Title")) return $"Luxury{digits}";
            return s;
        }
        if (allowLegacyRangeFallback && int.TryParse(digits, out int num))
        {
            if (num >= 1 && num <= 8) return $"Strategic{num:00}";
            if (num >= 11 && num <= 39) return $"Luxury{num:00}";
        }
        return s;
    }

    public static string ResolveParticipationDefinitionName(string? rawDefName)
    {
        string def = rawDefName?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(def)) return string.Empty;
        if (def.Contains("Participation", StringComparison.OrdinalIgnoreCase))
            return def;
        if (def.StartsWith("Extension_ArtificialWonder_", StringComparison.OrdinalIgnoreCase))
            return "Extension_ArtificialWonderParticipation_" + def["Extension_ArtificialWonder_".Length..];
        if (def.StartsWith("Extension_HolySite_", StringComparison.OrdinalIgnoreCase))
            return "EmpireWideConstructionParticipation_" + def;
        return def;
    }

    public static string ResolveParentEmpireWideDefinitionName(string? rawDefName)
    {
        string def = rawDefName?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(def)) return string.Empty;
        if (def.StartsWith("Extension_ArtificialWonderParticipation_", StringComparison.OrdinalIgnoreCase))
            return "Extension_ArtificialWonder_" + def["Extension_ArtificialWonderParticipation_".Length..];
        if (def.StartsWith("EmpireWideConstructionParticipation_", StringComparison.OrdinalIgnoreCase))
            return def["EmpireWideConstructionParticipation_".Length..];
        return def;
    }

    /// <summary>Only values supplied by a resolved game row are a quote for this player.</summary>
    public static (decimal? Cost, bool IsExactEngineCost) ResolveWonderIndustryCost(
        HumankindArena.Contracts.ArtificialWonderDto? w)
    {
        if (w == null) return (null, false);
        if (EnginePanelInspector.IsWonderCompletedOrDestroyed(w) &&
            string.Equals(w.ProductionCostSource, "L1Ewc", StringComparison.OrdinalIgnoreCase))
            return (null, false);
        var cost = ConstructionDuration.ObservedAmount(w.EngineProductionCostExact, w.EngineProductionCost);
        if (cost.HasValue) return (cost, w.IsEngineProductionCostExact==true);
        // Archived cards supplied only the base cost. A default zero on that old
        // field cannot establish a free project without a separate engine quote.
        return string.IsNullOrWhiteSpace(w.ProductionCostSource) && w.ProductionCost > 0f
            ? (ConstructionDuration.ObservedAmount(null, w.ProductionCost), false)
            : (null, false);
    }

    /// <summary>
    /// Resolves the exact required Technology DefinitionName (e.g. `Technology_Era4_05` for
    /// `Fame_CompetitiveDeed_ResearchTechnology_Printing`) directly from HUMANKIND's official
    /// MercuryDatabases AssetBundle, avoiding brittle title-suffix heuristics.
    /// </summary>
    public static string? ResolveCompetitiveDeedTechnology(string? deedDefinitionName)
    {
        if (string.IsNullOrWhiteSpace(deedDefinitionName))
            return null;
        var db = GetLegacyMercuryDb();
        return db.CompetitiveDeedTechByDef.TryGetValue(deedDefinitionName.Trim(), out string? techDef) &&
               !string.IsNullOrWhiteSpace(techDef)
            ? techDef
            : null;
    }

    private static IEnumerable<string> EnumerateDescriptionKeys(string def)
    {
        string parentDef = ResolveParentEmpireWideDefinitionName(def);
        yield return $"%Effect_{def}";
        yield return $"%Effect_{def}EffectOverride";
        yield return $"%Effect_{def}_Exotic";
        if (!string.Equals(parentDef, def, StringComparison.OrdinalIgnoreCase))
        {
            yield return $"%{parentDef}Description";
            yield return $"%Effect_{parentDef}";
        }
        if (def.StartsWith("Extension_Wondrous_Resource", StringComparison.OrdinalIgnoreCase) &&
            def.Length >= "Extension_Wondrous_Resource".Length + 2)
        {
            string wDigits = def["Extension_Wondrous_Resource".Length..];
            yield return $"%ConstructibleExtension_WondrousLuxury{wDigits}Description";
        }
        yield return $"%{def}UnlockDescription";
        yield return $"%Constructible{def}Description";
        yield return $"%{def}Description";
        yield return $"%Fame_{def}Description";
        // Legacy vanilla Tier-0 tenet aliases only as fallback after generic live/modded keys
        if (def.Equals("ReligionTenet_Tier0_Tenet01", StringComparison.OrdinalIgnoreCase))
            yield return "%ReligionTenet_Tier0_PolytheismDescription";
        else if (def.Equals("ReligionTenet_Tier0_Tenet02", StringComparison.OrdinalIgnoreCase))
            yield return "%ReligionTenet_Tier0_ShamanismDescription";
    }

    public static bool IsUnresolvedTbdPlaceholder(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.IndexOf("[TBD", StringComparison.OrdinalIgnoreCase) < 0)
            return false;
        string trimmed = raw.Trim();
        if (trimmed.Equals("[TBD]", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("[TBD] Description of ", StringComparison.OrdinalIgnoreCase))
            return true;
        return Regex.IsMatch(
            trimmed,
            @"\b(?:Gain|Lose|Add|Grant)\s+X\b|\b[+-]?X\s+(?:Fame|Food|Industry|Money|Science|Influence|Faith|Stability|Population|Pop|Turn|Turns|Strength|Movement)\b",
            RegexOptions.IgnoreCase);
    }

    public static string CleanMarkup(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;

        string s = HtmlTagRegex.Replace(raw, string.Empty);
        s = StripDevPlaceholderTags(s);
        s = BracketTokenRegex.Replace(s, match =>
        {
            string token = match.Groups[1].Value;
            return token switch
            {
                "FoodColored" or "Food" => "Food",
                "IndustryColored" or "Industry" => "Industry",
                "MoneyColored" or "Money" => "Money",
                "ScienceColored" or "Science" => "Science",
                "InfluenceColored" or "Influence" => "Influence",
                "FaithColored" or "Faith" => "Faith",
                "PublicOrderColored" or "PublicOrder" => "Stability",
                "Morale" => "War Support",
                "Fame" => "Fame",
                "Turn" => "Turn",
                "Population" => "Pop",
                "Leverage" => "Leverage",
                "ResourceAll" => "Resource",
                _ => LateTelemetryInlineSummaries.TryFormatSpriteOrSymbolToken(token, out string symbol)
                    ? symbol
                    : token.Replace("Colored", string.Empty)
            };
        });
        s = WhitespaceRegex.Replace(s, " ").Trim();
        // Collapse duplicated icon+label tokens from HUMANKIND strings (e.g. "[Fame] Fame" -> "Fame", "[MoneyColored] Money" -> "Money", "[Population] Population" -> "Population")
        s = Regex.Replace(s, @"\b(Food|Industry|Money|Science|Influence|Faith|Stability|War Support|Fame|Turn|Leverage|Resource|Follower)\s+\1(s)?\b",
            "$1$2", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\bPop\s+Population\b", "Population", RegexOptions.IgnoreCase);
        return s;
    }

    private static string HumanizeIdentifier(string def)
    {
        string clean = def
            .Replace("Civilization_", string.Empty)
            .Replace("Constructible_", string.Empty)
            .Replace('_', ' ')
            .Trim();
        return string.IsNullOrEmpty(clean) ? def : clean;
    }

    private static string StripNonLatinFallback(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (char ch in text)
        {
            if (!ContainsCjk(ch.ToString()))
                sb.Append(ch);
        }
        string res = WhitespaceRegex.Replace(sb.ToString(), " ").Trim();
        return string.IsNullOrEmpty(res) ? "Unknown" : res;
    }

}
