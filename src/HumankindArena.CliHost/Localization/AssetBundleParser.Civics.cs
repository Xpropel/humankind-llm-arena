using System.Text;
using System.Text.RegularExpressions;

namespace HumankindArena.CliHost;

public static partial class OfficialEnglishLocalization
{
    private static readonly Regex CivicBlobTokenRx = new(
        @"[A-Za-z0-9_%]{4,}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex CivicChoiceNameRx = new(
        @"^(Civics_[A-Za-z0-9_]+)_Choice\d+$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex LevelSuffixRx = new(
        @"^(.+?)(_Level\d+)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// Extracts real gameplay effects from uncompressed MercuryDatabases <c>CivicDefinition</c> blobs
    /// and <c>SynergyDefinition</c> records that live outside standard <c>Effect_Civics_*_ChoiceNN</c>
    /// simulation descriptors:
    /// 1. <c>ConstructibleCostModifier_*</c> / <c>ActionCostModifier_*</c> / <c>ResearchCostModifier_*</c>
    ///    attached to each civic choice (<c>SimulationEventEffect_ApplyCostModifier</c>);
    /// 2. <c>SimulationEventEffect_UnlockConstructible</c> constructible references (plus resolved title &amp; effects);
    /// 3. <c>SimulationEventEffect_AddSynergyToAllSettlements</c> settlement synergy references resolved through
    ///    the binary <c>SynergyDefinition</c> table into target district(s) and descriptor effects.
    /// Zero hardcoded civic names or effect tables — purely data-driven from <c>mercurydatabases.assetbundle</c>.
    /// </summary>
    private static void ParseCivicBinaryEffects(
        byte[] b,
        IReadOnlyDictionary<string, string> enByKey,
        Dictionary<string, string> dest)
    {
        if (b == null || b.Length < 64)
            return;

        var synergies = ParseSynergyDefinitions(b);
        var span = b.AsSpan();
        ReadOnlySpan<byte> needle = "Civics_"u8;
        var seenCivics = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        int searchFrom = 4;
        while (searchFrom < b.Length - 64)
        {
            int rel = span.Slice(searchFrom).IndexOf(needle);
            if (rel < 0) break;
            int strPos = searchFrom + rel;
            searchFrom = strPos + needle.Length;

            int p = strPos - 4;
            if (!TryReadAsciiString(b, ref p, 80, out string civic) ||
                !civic.StartsWith("Civics_", StringComparison.Ordinal) ||
                civic.Contains("_Choice", StringComparison.OrdinalIgnoreCase) ||
                civic.EndsWith("Title", StringComparison.OrdinalIgnoreCase) ||
                civic.EndsWith("Description", StringComparison.OrdinalIgnoreCase) ||
                civic.EndsWith("Override", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (p + 8 > b.Length) continue;
            int format = BitConverter.ToInt32(b, p);
            int blobLen = BitConverter.ToInt32(b, p + 4);
            int blobStart = p + 8;
            if (format != 0 || blobLen < 64 || blobLen > 40000 || blobStart + blobLen > b.Length)
                continue;

            string headU16 = Encoding.Unicode.GetString(b, blobStart, Math.Min(160, blobLen));
            if (!headU16.Contains("Choices", StringComparison.Ordinal) || !seenCivics.Add(civic))
                continue;

            var tokens = new List<(int Off, string Val)>(48);
            for (int par = 0; par <= 1 && blobLen - par >= 16; par++)
            {
                int byteLen = (blobLen - par) & ~1;
                if (byteLen < 16) continue;
                string u16 = Encoding.Unicode.GetString(b, blobStart + par, byteLen);
                foreach (Match tm in CivicBlobTokenRx.Matches(u16))
                {
                    string tv = tm.Value;
                    if (IsRelevantCivicBinaryToken(tv))
                        tokens.Add((par + tm.Index * 2, tv));
                }
            }
            tokens.Sort((a, c) => a.Off.CompareTo(c.Off));

            string? curChoice = null;
            bool seenUnlockConstructible = false;
            bool seenAddSynergy = false;
            bool inConstructibleRef = false;
            bool inSynergyRef = false;

            foreach (var (_, tok) in tokens)
            {
                if (tok.Equals("serializableValidNecessaryChoiceNames", StringComparison.Ordinal) ||
                    tok.Equals("serializableValidForbiddenChoiceNames", StringComparison.Ordinal))
                {
                    break;
                }

                var cm = CivicChoiceNameRx.Match(tok);
                if (cm.Success && cm.Groups[1].Value.Equals(civic, StringComparison.OrdinalIgnoreCase))
                {
                    curChoice = tok;
                    inConstructibleRef = false;
                    inSynergyRef = false;
                    continue;
                }
                if (curChoice == null) continue;

                if (tok.Equals("SimulationEventEffect_UnlockConstructible", StringComparison.Ordinal) ||
                    tok.Equals("ConstructibleReferences", StringComparison.Ordinal))
                {
                    seenUnlockConstructible = true;
                    inConstructibleRef = true;
                    inSynergyRef = false;
                    continue;
                }
                if (tok.Equals("SimulationEventEffect_AddSynergyToAllSettlements", StringComparison.Ordinal) ||
                    tok.Equals("SynergyReference", StringComparison.Ordinal))
                {
                    seenAddSynergy = true;
                    inSynergyRef = true;
                    inConstructibleRef = false;
                    continue;
                }
                if (tok.StartsWith("SimulationEventEffect_", StringComparison.Ordinal))
                {
                    inConstructibleRef = false;
                    inSynergyRef = false;
                    continue;
                }

                if (tok.StartsWith("ConstructibleCostModifier_", StringComparison.Ordinal) ||
                    tok.StartsWith("ActionCostModifier_", StringComparison.Ordinal) ||
                    tok.StartsWith("ResearchCostModifier_", StringComparison.Ordinal))
                {
                    if (dest.TryGetValue(tok, out string? costSummary) && !string.IsNullOrWhiteSpace(costSummary))
                        AppendCivicEffect(dest, curChoice, costSummary);
                    continue;
                }

                if ((inConstructibleRef || seenUnlockConstructible) &&
                    (tok.StartsWith("Infrastructure_", StringComparison.Ordinal) ||
                     tok.StartsWith("Extension_", StringComparison.Ordinal) ||
                     tok.StartsWith("Unit_", StringComparison.Ordinal) ||
                     tok.StartsWith("Repeatable_", StringComparison.Ordinal)))
                {
                    string unlockLine = FormatCivicUnlockedConstructible(tok, enByKey, dest);
                    AppendCivicEffect(dest, curChoice, unlockLine);
                    continue;
                }

                if ((inSynergyRef || seenAddSynergy) &&
                    synergies.TryGetValue(tok, out var syn))
                {
                    var targetDistricts = syn.SourceTags
                        .Select(tag => HumanizeSimTag(tag, enByKey))
                        .Where(t => !string.IsNullOrWhiteSpace(t))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();
                    foreach (string descName in syn.DescriptorNames)
                    {
                        if (dest.TryGetValue(descName, out string? synFx) && !string.IsNullOrWhiteSpace(synFx))
                        {
                            string synLine = targetDistricts.Count > 0
                                ? $"Synergy on {string.Join("/", targetDistricts)}: {synFx}"
                                : $"Settlement Synergy: {synFx}";
                            AppendCivicEffect(dest, curChoice, synLine);
                        }
                    }
                }
            }
        }
    }

    private static bool IsRelevantCivicBinaryToken(string tv) =>
        tv.StartsWith("Civics_", StringComparison.Ordinal) ||
        tv.StartsWith("SimulationEventEffect_", StringComparison.Ordinal) ||
        tv.StartsWith("ConstructibleCostModifier_", StringComparison.Ordinal) ||
        tv.StartsWith("ActionCostModifier_", StringComparison.Ordinal) ||
        tv.StartsWith("ResearchCostModifier_", StringComparison.Ordinal) ||
        tv.StartsWith("Infrastructure_", StringComparison.Ordinal) ||
        tv.StartsWith("Extension_", StringComparison.Ordinal) ||
        tv.StartsWith("Unit_", StringComparison.Ordinal) ||
        tv.StartsWith("Repeatable_", StringComparison.Ordinal) ||
        tv.Contains("Synergy", StringComparison.Ordinal) ||
        tv.Equals("ConstructibleReferences", StringComparison.Ordinal) ||
        tv.Equals("serializableValidNecessaryChoiceNames", StringComparison.Ordinal) ||
        tv.Equals("serializableValidForbiddenChoiceNames", StringComparison.Ordinal);

    private static Dictionary<string, (List<string> SourceTags, List<string> DescriptorNames)> ParseSynergyDefinitions(byte[] b)
    {
        var result = new Dictionary<string, (List<string> SourceTags, List<string> DescriptorNames)>(StringComparer.OrdinalIgnoreCase);
        var span = b.AsSpan();
        ReadOnlySpan<byte> needle = "Synergy"u8;
        int searchFrom = 4;
        while (searchFrom < b.Length - 32)
        {
            int rel = span.Slice(searchFrom).IndexOf(needle);
            if (rel < 0) break;
            int hitPos = searchFrom + rel;
            searchFrom = hitPos + needle.Length;

            int start = hitPos;
            int minStart = Math.Max(4, hitPos - 64);
            while (start > minStart && IsAsciiIdentByte(b[start - 1]))
                start--;

            int p = start - 4;
            if (!TryReadAsciiString(b, ref p, 120, out string synName) ||
                string.IsNullOrEmpty(synName) ||
                synName.StartsWith("Effect_", StringComparison.Ordinal) ||
                synName.StartsWith("%", StringComparison.Ordinal) ||
                result.ContainsKey(synName))
            {
                continue;
            }

            if (p + 4 > b.Length) continue;
            int srcCount = BitConverter.ToInt32(b, p);
            p += 4;
            if (srcCount <= 0 || srcCount > 8) continue;

            var srcs = new List<string>(srcCount);
            bool ok = true;
            for (int i = 0; i < srcCount; i++)
            {
                if (!TryReadAsciiString(b, ref p, 120, out string tag) ||
                    !(tag.StartsWith("Effect_", StringComparison.Ordinal) ||
                      tag.StartsWith("Tag_", StringComparison.Ordinal) ||
                      tag.StartsWith("GameEffect_", StringComparison.Ordinal)))
                {
                    ok = false;
                    break;
                }
                srcs.Add(tag);
            }
            if (!ok || p + 4 > b.Length) continue;

            int descCount = BitConverter.ToInt32(b, p);
            p += 4;
            if (descCount <= 0 || descCount > 8) continue;

            var descs = new List<string>(descCount);
            for (int i = 0; i < descCount; i++)
            {
                if (!TryReadAsciiString(b, ref p, 120, out string descName) ||
                    !descName.StartsWith("Effect_", StringComparison.Ordinal))
                {
                    ok = false;
                    break;
                }
                descs.Add(descName);
            }
            if (ok && descs.Count > 0)
                result[synName] = (srcs, descs);
        }
        return result;
    }

    private static bool IsAsciiIdentByte(byte c) =>
        (c >= (byte)'0' && c <= (byte)'9') ||
        (c >= (byte)'A' && c <= (byte)'Z') ||
        (c >= (byte)'a' && c <= (byte)'z') ||
        c == (byte)'_';

    private static string FormatCivicUnlockedConstructible(
        string defName,
        IReadOnlyDictionary<string, string> enByKey,
        IReadOnlyDictionary<string, string> dest)
    {
        string? title = ResolveConstructibleTitleFromBundle(defName, enByKey);
        string label = !string.IsNullOrWhiteSpace(title) && !title.Equals(defName, StringComparison.OrdinalIgnoreCase)
            ? $"{title} (`{defName}`)"
            : $"`{defName}`";
        string? fx = ResolveConstructibleDescriptorSummary(defName, dest);
        return !string.IsNullOrWhiteSpace(fx)
            ? $"Unlocks constructible: {label} [{fx}]"
            : $"Unlocks constructible: {label}";
    }

    private static string? ResolveConstructibleTitleFromBundle(string defName, IReadOnlyDictionary<string, string> enByKey)
    {
        if (string.IsNullOrWhiteSpace(defName) || enByKey.Count == 0)
            return null;

        var keys = new List<string>(5)
        {
            $"%Constructible{defName}Title",
            $"%{defName}Title",
            $"%Constructible_{defName}Title"
        };
        var lvl = LevelSuffixRx.Match(defName);
        if (lvl.Success)
        {
            keys.Add($"%Constructible{lvl.Groups[1].Value}Title{lvl.Groups[2].Value}");
            keys.Add($"%{lvl.Groups[1].Value}Title{lvl.Groups[2].Value}");
        }

        foreach (string key in keys)
        {
            if (enByKey.TryGetValue(key, out string? raw) &&
                !string.IsNullOrWhiteSpace(raw) &&
                !raw.StartsWith("%", StringComparison.Ordinal))
            {
                string clean = CleanMarkup(raw);
                if (!string.IsNullOrWhiteSpace(clean))
                    return clean;
            }
        }
        return null;
    }

    private static string? ResolveConstructibleDescriptorSummary(string defName, IReadOnlyDictionary<string, string> dest)
    {
        string direct = $"Effect_{defName}";
        if (dest.TryGetValue(direct, out string? fx) && !string.IsNullOrWhiteSpace(fx))
            return fx;
        if (defName.Length > 4 && defName[^3] == '_' && char.IsDigit(defName[^2]) && char.IsDigit(defName[^1]))
        {
            string synKey = $"Effect_{defName[..^3]}_Synergy{defName[^2..]}";
            if (dest.TryGetValue(synKey, out string? synFx) && !string.IsNullOrWhiteSpace(synFx))
                return synFx;
        }
        return null;
    }

    private static void AppendCivicEffect(Dictionary<string, string> dest, string choiceName, string effectLine)
    {
        if (string.IsNullOrWhiteSpace(choiceName) || string.IsNullOrWhiteSpace(effectLine))
            return;
        string effectKey = $"Effect_{choiceName}";
        if (dest.TryGetValue(effectKey, out string? existing) && !string.IsNullOrWhiteSpace(existing))
        {
            if (!existing.Contains(effectLine, StringComparison.OrdinalIgnoreCase))
                dest[effectKey] = $"{existing}; {effectLine}";
        }
        else
        {
            dest[effectKey] = effectLine;
        }
    }

    public static Dictionary<string, string> ParseCivicBinaryEffectsForTest(
        byte[] bytes,
        IReadOnlyDictionary<string, string>? enByKey = null)
    {
        var dest = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (bytes == null || bytes.Length < 64)
            return dest;
        var enDict = enByKey is Dictionary<string, string> d
            ? d
            : (enByKey != null
                ? new Dictionary<string, string>(enByKey, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
        ParseUncompressedSimulationDescriptors(bytes, enDict, dest);
        ParseLegacyTraitCostModifiers(bytes, enDict, dest);
        ParseCivicBinaryEffects(bytes, enDict, dest);
        return dest;
    }
}
