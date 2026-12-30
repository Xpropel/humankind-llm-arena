using System.Text;
using System.Text.RegularExpressions;

namespace HumankindArena.CliHost;

public static partial class OfficialEnglishLocalization
{
    private static TextBundleTables LoadTextTables()
    {
        var tables = new TextBundleTables();
        try
        {
            string? installDir = ResolveHumankindInstallDir();
            if (string.IsNullOrEmpty(installDir))
                return tables;

            string enPath = Path.Combine(installDir, "AssetBundles", "en-US-Localization", "en-us-localization.assetbundle");
            string zhPath = Path.Combine(installDir, "AssetBundles", "zh-CN-Localization", "zh-cn-localization.assetbundle");

            if (File.Exists(enPath))
            {
                var enDict = ParseUncompressedLocalizationBundle(enPath);
                foreach (var kv in enDict)
                    tables.EnByKey[kv.Key] = kv.Value;
            }

            if (File.Exists(zhPath) && tables.EnByKey.Count > 0)
            {
                var zhDict = ParseUncompressedLocalizationBundle(zhPath);
                foreach (var kv in zhDict)
                {
                    if (!string.IsNullOrWhiteSpace(kv.Value) &&
                        tables.EnByKey.TryGetValue(kv.Key, out string? enVal) &&
                        !string.IsNullOrWhiteSpace(enVal) &&
                        !tables.ZhToEn.ContainsKey(kv.Value))
                    {
                        tables.ZhToEn[kv.Value.Trim()] = enVal.Trim();
                    }
                }
            }
        }
        catch (Exception ex)
        {
            System.Threading.Interlocked.Increment(ref _localizationLoadErrorCount);
            System.Threading.Volatile.Write(ref _lastLocalizationLoadError, $"textTables:{ex.GetType().Name}");
        }
        return tables;
    }

    private static int _localizationLoadErrorCount;
    private static string? _lastLocalizationLoadError;
    public static int LocalizationLoadErrorCount => System.Threading.Volatile.Read(ref _localizationLoadErrorCount);
    public static string? LastLocalizationLoadError => System.Threading.Volatile.Read(ref _lastLocalizationLoadError);

    public static string? ResolveHumankindInstallDir()
    {
        foreach (string envName in new[] { "HUMANKIND_INSTALL_DIR", "HUMANKIND_GAME_DIR" })
        {
            string? envDir = Environment.GetEnvironmentVariable(envName);
            if (!string.IsNullOrWhiteSpace(envDir))
            {
                string trimmed = envDir.Trim();
                if (Directory.Exists(trimmed))
                    return trimmed;
            }
        }

        string[] candidates =
        {
            @".local\HUMANKIND",
            @"C:\Program Files\Epic Games\Humankind",
            @"C:\Program Files (x86)\Steam\steamapps\common\Humankind"
        };

        foreach (string c in candidates)
        {
            if (Directory.Exists(Path.Combine(c, "AssetBundles", "en-US-Localization")))
                return c;
        }
        return null;
    }

    private static Dictionary<string, string> ParseUncompressedLocalizationBundle(string path)
    {
        byte[] b = File.ReadAllBytes(path);
        var entries = new Dictionary<string, RawEntry>(50000, StringComparer.OrdinalIgnoreCase);
        int n = b.Length;

        for (int i = 0; i < n - 32; i++)
        {
            if (b[i + 4] != (byte)'%') continue;
            int keyLen = BitConverter.ToInt32(b, i);
            if (keyLen < 2 || keyLen > 160 || i + 4 + keyLen > n) continue;

            bool validKey = true;
            for (int k = 1; k < keyLen; k++)
            {
                byte c = b[i + 4 + k];
                if (c < 0x20 || c > 0x7E)
                {
                    validKey = false;
                    break;
                }
            }
            if (!validKey) continue;

            int pos = i + 4 + Align4(keyLen);
            if (!TryReadIntArray(b, ref pos, 64, out int[] roots) || roots.Length == 0) continue;
            if (pos + 4 > n) continue;

            int nodeCount = BitConverter.ToInt32(b, pos);
            pos += 4;
            if (nodeCount <= 0 || nodeCount > 256) continue;

            var nodes = new RawNode[nodeCount];
            bool ok = true;
            for (int m = 0; m < nodeCount; m++)
            {
                if (pos + 8 > n) { ok = false; break; }
                int id = BitConverter.ToInt32(b, pos);
                pos += 4;
                if (id < 0 || id > 12) { ok = false; break; }

                int tLen = BitConverter.ToInt32(b, pos);
                pos += 4;
                if (tLen < 0 || tLen > 16384 || pos + Align4(tLen) > n) { ok = false; break; }

                string txt = tLen > 0 ? Encoding.UTF8.GetString(b, pos, tLen) : string.Empty;
                pos += Align4(tLen);

                if (pos + 12 > n) { ok = false; break; }
                int paramIdx = BitConverter.ToInt32(b, pos);
                pos += 12; // ParameterIndex, VariationIndex, Mask

                if (!TryReadIntArray(b, ref pos, 64, out int[] children)) { ok = false; break; }
                nodes[m] = new RawNode { Id = id, Text = txt, ParamIndex = paramIdx, Children = children };
            }
            if (!ok) continue;

            if (!TryReadIntArray(b, ref pos, 64, out _)) continue; // TagCodes
            if (pos + 4 > n) continue;
            pos += 4; // LocalizedStringElementFlag

            string key = Encoding.ASCII.GetString(b, i + 4, keyLen);
            entries[key] = new RawEntry { Key = key, Roots = roots, Nodes = nodes };
            i = pos - 1;
        }

        var resolved = new Dictionary<string, string>(entries.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var kv in entries)
            resolved[kv.Key] = RenderEntry(kv.Value, entries, 0);
        return resolved;
    }

    private static string RenderEntry(RawEntry e, Dictionary<string, RawEntry> all, int depth)
    {
        if (depth > 5 || e.Nodes.Length == 0 || e.Roots.Length == 0) return string.Empty;
        var sb = new StringBuilder();
        int rootIdx = e.Roots[0];
        if (rootIdx >= 0 && rootIdx < e.Nodes.Length)
            RenderNode(e, rootIdx, all, depth, sb);
        return sb.ToString();
    }

    private static void RenderNode(RawEntry e, int idx, Dictionary<string, RawEntry> all, int depth, StringBuilder sb)
    {
        if (idx < 0 || idx >= e.Nodes.Length) return;
        var nd = e.Nodes[idx];
        switch (nd.Id)
        {
            case 1: // Terminal
                sb.Append(nd.Text);
                break;
            case 2: // InsertionFromLine
                if (!string.IsNullOrEmpty(nd.Text) && all.TryGetValue(nd.Text, out var sub))
                    sb.Append(RenderEntry(sub, all, depth + 1));
                else
                    sb.Append(nd.Text);
                break;
            case 3: // InsertionFromParameter
            case 4: // InsertionFloat
                sb.Append('{').Append(nd.ParamIndex).Append('}');
                break;
            case 9: // Sequence
                foreach (int c in nd.Children)
                    RenderNode(e, c, all, depth, sb);
                break;
            default:
                if (nd.Children.Length > 0)
                    RenderNode(e, nd.Children[0], all, depth, sb);
                else if (!string.IsNullOrEmpty(nd.Text))
                    sb.Append(nd.Text);
                break;
        }
    }

    private static int Align4(int len) => (len + 3) & ~3;

    private static void ParseUncompressedSimulationDescriptors(
        byte[] b,
        IReadOnlyDictionary<string, string> enByKey,
        Dictionary<string, string> dest)
    {
        ParseUncompressedSimulationDescriptorsByPrefix(b, "Effect_"u8, enByKey, dest);
        ParseUncompressedSimulationDescriptorsByPrefix(b, "Ideology_"u8, enByKey, dest);
    }

    private static void ParseUncompressedSimulationDescriptorsByPrefix(
        byte[] b,
        ReadOnlySpan<byte> needle,
        IReadOnlyDictionary<string, string> enByKey,
        Dictionary<string, string> dest)
    {
        int searchFrom = 4;
        while (searchFrom < b.Length - 64)
        {
            int rel = b.AsSpan(searchFrom).IndexOf(needle);
            if (rel < 0) break;
            int strPos = searchFrom + rel;
            searchFrom = strPos + needle.Length;

            int lenPos = strPos - 4;
            int nameLen = BitConverter.ToInt32(b, lenPos);
            if (nameLen < needle.Length + 1 || nameLen > 120 || strPos + Align4(nameLen) + 16 > b.Length)
                continue;

            int p = lenPos;
            if (!TryReadAsciiString(b, ref p, 120, out string name) || string.IsNullOrEmpty(name))
                continue;
            if (p + 4 > b.Length) continue;
            int effCount = BitConverter.ToInt32(b, p);
            p += 4;
            if (effCount <= 0 || effCount > 16) continue;

            var modLines = new List<string>(effCount * 2);
            bool ok = true;
            for (int e = 0; e < effCount; e++)
            {
                if (p + 8 > b.Length) { ok = false; break; }
                p += 4; // Boolean ApplyEffectOnSource (4-byte aligned)
                int pathLen = BitConverter.ToInt32(b, p);
                p += 4;
                if (pathLen < 0 || pathLen > 12) { ok = false; break; }
                var pathSegs = new List<string>(pathLen);
                for (int ps = 0; ps < pathLen; ps++)
                {
                    if (!TryReadAsciiString(b, ref p, 96, out string seg)) { ok = false; break; }
                    if (!string.IsNullOrEmpty(seg)) pathSegs.Add(seg);
                }
                if (!ok || p + 4 > b.Length) { ok = false; break; }

                int valCount = BitConverter.ToInt32(b, p);
                p += 4;
                if (valCount < 0 || valCount > 12) { ok = false; break; }
                var filterTags = new List<string>(valCount);
                var seenFilterTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int v = 0; v < valCount; v++)
                {
                    if (p + 4 > b.Length) { ok = false; break; }
                    p += 4; // PathIndex
                    if (!TryReadAsciiString(b, ref p, 96, out _)) { ok = false; break; }
                    if (p + 4 > b.Length) { ok = false; break; }
                    int inv = BitConverter.ToInt32(b, p);
                    p += 4;
                    if (!TryReadAsciiString(b, ref p, 96, out string elemName)) { ok = false; break; }
                    if (!string.IsNullOrEmpty(elemName) && inv == 0)
                    {
                        string humanizedTag = HumanizeSimTag(elemName, enByKey);
                        if (!string.IsNullOrWhiteSpace(humanizedTag) && seenFilterTags.Add(humanizedTag))
                            filterTags.Add(humanizedTag);
                    }
                }
                if (!ok || !TryReadAsciiString(b, ref p, 160, out _)) { ok = false; break; } // specificTargetType
                if (p + 4 > b.Length) { ok = false; break; }

                int propEffCount = BitConverter.ToInt32(b, p);
                p += 4;
                if (propEffCount < 0 || propEffCount > 24) { ok = false; break; }
                for (int pe = 0; pe < propEffCount; pe++)
                {
                    if (!TryReadAsciiString(b, ref p, 256, out string note)) { ok = false; break; } // Note
                    if (!TryReadAsciiString(b, ref p, 128, out string targetProp)) { ok = false; break; }
                    if (p + 4 > b.Length) { ok = false; break; }
                    int toTargetOp = BitConverter.ToInt32(b, p);
                    p += 4;
                    if (!TryReadIntArray(b, ref p, 32, out _)) { ok = false; break; } // RpnOperationStack
                    if (!TryReadIntArray(b, ref p, 32, out int[] constStack)) { ok = false; break; } // ConstantStack (FixedPoint * 1000)
                    if (p + 4 > b.Length) { ok = false; break; }
                    int localNameCnt = BitConverter.ToInt32(b, p);
                    p += 4;
                    if (localNameCnt < 0 || localNameCnt > 16) { ok = false; break; }
                    var localProps = new List<string>(localNameCnt);
                    for (int ln = 0; ln < localNameCnt; ln++)
                    {
                        if (!TryReadAsciiString(b, ref p, 128, out string lp)) { ok = false; break; }
                        if (!string.IsNullOrEmpty(lp)) localProps.Add(HumanizeSimProperty(lp, enByKey));
                    }
                    if (!ok) break;

                    // Skip Amplitude's dummy 0-value localization-hook placeholders (e.g. Brussels Town Hall
                    // "Placeholder for effect localization key1/key2 in DescriptorMapper") and compound
                    // multi-constant FameOnBuild RPN formulas where constStack[0] is not the Fame multiplier.
                    if (!string.IsNullOrEmpty(note) &&
                        note.Contains("Placeholder for effect localization", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    if (targetProp.Equals("FameOnBuild", StringComparison.OrdinalIgnoreCase) && constStack.Length > 1)
                    {
                        continue;
                    }
                    if (IsNonPlayerInternalSimProperty(targetProp))
                    {
                        continue;
                    }

                    if (!string.IsNullOrEmpty(targetProp) && constStack.Length > 0)
                    {
                        float val = constStack[0] / 1000f;
                        string? valStr = FormatSimOperationValue(toTargetOp, val);
                        if (valStr == null)
                            continue;
                        string perPart = localProps.Count > 0 ? $" per {string.Join("/", localProps)}" : "";
                        string filterPart = filterTags.Count > 0 ? $" ({string.Join(", ", filterTags)})" : "";
                        string scopePart = pathSegs.Count > 0 ? $" on {HumanizeSimPath(pathSegs)}{filterPart}" : filterPart;
                        modLines.Add($"{valStr} {HumanizeSimProperty(targetProp, enByKey)}{perPart}{scopePart}");
                    }
                }
                if (!ok) break;
            }
            if (!ok) continue;
            if (!TryReadAsciiString(b, ref p, 128, out _)) continue; // serializableCategory
            if (!TryReadAsciiString(b, ref p, 200, out string startingType)) continue;
            if (!startingType.StartsWith("Amplitude.", StringComparison.Ordinal)) continue;

            if (modLines.Count > 0)
                dest[name] = string.Join(", ", modLines);
        }
    }

    public static bool IsNonPlayerInternalSimProperty(string? targetProp) =>
        !string.IsNullOrWhiteSpace(targetProp) &&
        targetProp.Trim().EndsWith("LeaderPriority", StringComparison.OrdinalIgnoreCase);

    // Amplitude.Framework.Simulation.Operation: Add=0, Sub=1, Mult=2, Div=3, Percent=4, Pow=5, Max=6 (floor), Min=7 (cap).
    public static string? FormatSimOperationValue(int toTargetOp, float val)
    {
        if (toTargetOp == 6 && Math.Abs(val) < 0.0001f)
            return null;
        return toTargetOp switch
        {
            1 => $"-{val:0.##}",
            2 => $"x{val:0.##}",
            4 => $"{val * 100f:+0.#;-0.#;0}%",
            6 => $"min {val:0.##}",
            7 => $"max {val:0.##}",
            _ => $"{val:+0.##;-0.##;0}"
        };
    }

    public static Dictionary<string, string> ParseSimulationDescriptorsForTest(
        byte[] bytes,
        IReadOnlyDictionary<string, string>? enByKey = null)
    {
        var dest = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (bytes == null || bytes.Length < 64) return dest;
        ParseUncompressedSimulationDescriptors(bytes, enByKey ?? new Dictionary<string, string>(), dest);
        return dest;
    }

    /// <summary>
    /// Parses HUMANKIND's `ConstructibleCostModifier_*`, `ResearchCostModifier_*`, and
    /// `ActionCostModifier_*` records directly from the uncompressed MercuryDatabases AssetBundle
    /// (covering both LegacyTraits like Era 6 Japan / Australia / USSR / Carthage AND Narrative Event
    /// choices like `ResearchCostModifier_NarrativeEvent_Technology04` -> `-25% Research Cost on Domestication`).
    /// </summary>
    private static void ParseLegacyTraitCostModifiers(
        byte[] b,
        Dictionary<string, string> enByKey,
        Dictionary<string, string> dest)
    {
        var span = b.AsSpan();
        ReadOnlySpan<byte> needle = "CostModifier_"u8;
        int searchFrom = 32;
        while (searchFrom < b.Length - 64)
        {
            int rel = span.Slice(searchFrom).IndexOf(needle);
            if (rel < 0) break;
            int hitPos = searchFrom + rel;
            searchFrom = hitPos + needle.Length;

            // Walk backward up to 24 bytes to find the exact ASCII prefix ("Constructible" / "Research" / "Action")
            int nameStart = hitPos;
            int minStart = Math.Max(4, hitPos - 24);
            while (nameStart > minStart && b[nameStart - 1] >= (byte)'A' && b[nameStart - 1] <= (byte)'z')
                nameStart--;

            int lenPos = nameStart - 4;
            int p = lenPos;
            if (!TryReadAsciiString(b, ref p, 120, out string modName))
                continue;
            bool isResearchMod = modName.StartsWith("ResearchCostModifier_", StringComparison.Ordinal);
            bool isConstructibleMod = modName.StartsWith("ConstructibleCostModifier_", StringComparison.Ordinal);
            bool isActionMod = modName.StartsWith("ActionCostModifier_", StringComparison.Ordinal);
            if (!isResearchMod && !isConstructibleMod && !isActionMod)
                continue;
            if (modName.EndsWith("Title", StringComparison.Ordinal) ||
                modName.EndsWith("Description", StringComparison.Ordinal))
                continue;

            // CostModifierDefinition binary layout:
            //   int CostType (0=Production, 1=Money, 2=Population, 3=Buyout, 4=Research)
            //   int OperationType (0=Add, 1=Mult)
            //   int ModifierType (0=ConstantValue, 1=RpnDefinition)
            //   int CostModifierValue (FixedPoint * 1000)
            //   string CostModifierRpn
            //   int ApplyIfCostZero (bool, 4B), int CanBeCumulated (bool, 4B)
            //   string SpecificLocalization
            //   int IsObsolete (bool, 4B)
            if (p + 16 > b.Length) continue;
            int costType = BitConverter.ToInt32(b, p); p += 4;
            int opType = BitConverter.ToInt32(b, p); p += 4;
            int modType = BitConverter.ToInt32(b, p); p += 4;
            int rawVal = BitConverter.ToInt32(b, p); p += 4;

            if (costType < 0 || costType > 4 || opType < 0 || opType > 1 || modType < 0 || modType > 1)
                continue;
            if (!TryReadAsciiString(b, ref p, 128, out _)) continue; // CostModifierRpn
            if (p + 8 > b.Length) continue;
            p += 8; // ApplyIfCostZero + CanBeCumulated
            if (!TryReadAsciiString(b, ref p, 160, out string specLoc)) continue;
            if (p + 4 > b.Length) continue;
            int isObsolete = BitConverter.ToInt32(b, p); p += 4;
            if (isObsolete != 0) continue;

            string? summaryLine = null;
            if (!string.IsNullOrWhiteSpace(specLoc) &&
                specLoc.StartsWith("%", StringComparison.Ordinal) &&
                enByKey.TryGetValue(specLoc, out string? locVal) &&
                !string.IsNullOrWhiteSpace(locVal) &&
                !locVal.Contains("{0}", StringComparison.Ordinal))
            {
                summaryLine = CleanMarkup(locVal);
            }

            if (string.IsNullOrWhiteSpace(summaryLine) && modType == 0)
            {
                string valLabel;
                if (opType == 1) // Mult
                {
                    float pctDelta = (rawVal - 1000) / 10f;
                    if (Math.Abs(pctDelta) < 0.05f) continue;
                    valLabel = $"{pctDelta:+0.#;-0.#;0}%";
                }
                else // Add
                {
                    float flat = rawVal / 1000f;
                    if (Math.Abs(flat) < 0.01f) continue;
                    valLabel = $"{flat:+0.##;-0.##;0}";
                }

                string costLabel = costType switch
                {
                    0 => "Industry Cost",
                    1 => "Money Cost",
                    2 => "Population Cost",
                    3 => "Buyout Cost",
                    4 => "Research Cost",
                    _ => "Cost"
                };

                if (isResearchMod)
                {
                    string targetLabel = "All Technologies";
                    if (p + 8 <= b.Length)
                    {
                        int targetType = BitConverter.ToInt32(b, p); p += 4;
                        int nameCount = BitConverter.ToInt32(b, p); p += 4;
                        if (targetType == 1 && nameCount > 0 && nameCount <= 8)
                        {
                            var techTargets = new List<string>(nameCount);
                            for (int i = 0; i < nameCount; i++)
                            {
                                if (!TryReadAsciiString(b, ref p, 128, out string tName)) break;
                                if (!string.IsNullOrWhiteSpace(tName))
                                {
                                    string tTitle = enByKey.TryGetValue($"%{tName}Title", out string? locTitle) && !string.IsNullOrWhiteSpace(locTitle)
                                        ? $"{CleanMarkup(locTitle)} (`{tName}`)"
                                        : $"`{tName}`";
                                    techTargets.Add(tTitle);
                                }
                            }
                            if (techTargets.Count > 0)
                                targetLabel = string.Join(" / ", techTargets);
                        }
                    }
                    summaryLine = targetLabel == "All Technologies"
                        ? $"{valLabel} Technology {costLabel}"
                        : $"{valLabel} {costLabel} on {targetLabel}";
                }
                else if (isConstructibleMod)
                {
                    string targetLabel = "Construction";
                    if (p + 8 <= b.Length)
                    {
                        int targetType = BitConverter.ToInt32(b, p); p += 4;
                        int nameCount = BitConverter.ToInt32(b, p); p += 4;
                        if (targetType == 0)
                        {
                            targetLabel = costType == 3 ? string.Empty : "All Construction";
                        }
                        else if (nameCount > 0 && nameCount <= 8)
                        {
                            var targets = new List<string>(nameCount);
                            for (int i = 0; i < nameCount; i++)
                            {
                                if (!TryReadAsciiString(b, ref p, 128, out string tName)) break;
                                if (!string.IsNullOrWhiteSpace(tName))
                                    targets.Add(HumanizeCostTarget(tName, enByKey));
                            }
                            if (targets.Count > 0)
                                targetLabel = string.Join("/", targets);
                        }
                    }
                    summaryLine = string.IsNullOrEmpty(targetLabel)
                        ? $"{valLabel} {costLabel}"
                        : $"{valLabel} {targetLabel} {costLabel}";
                }
                else if (isActionMod)
                {
                    string actionLabel = "Action";
                    if (TryReadIntArray(b, ref p, 16, out int[] actTypes) && actTypes.Length > 0)
                    {
                        var names = actTypes.Select(HumanizeActionType).Where(x => !string.IsNullOrEmpty(x)).Distinct().ToList();
                        if (names.Count > 0)
                            actionLabel = string.Join("/", names);
                    }
                    string actCostLabel = costType == 1 ? "Cost" : costLabel;
                    summaryLine = $"{valLabel} {actionLabel} {actCostLabel}";
                }
            }

            if (string.IsNullOrWhiteSpace(summaryLine))
                continue;

            // Index every parsed CostModifier under its exact engine DefinitionName (covers NarrativeEvent,
            // Civic, and standalone CostModifier:* choice lines in MandatoryDecisionService).
            if (!dest.ContainsKey(modName))
                dest[modName] = summaryLine;

            // Also aggregate LegacyTrait cost modifiers under Effect_{baseTrait} for Culture Legacy Trait tooltips.
            int ltIdx = modName.IndexOf("LegacyTrait_", StringComparison.Ordinal);
            if (ltIdx >= 0)
            {
                string rawTrait = modName[ltIdx..];
                string baseTrait = Regex.Replace(rawTrait, @"\d+$", string.Empty, RegexOptions.CultureInvariant);
                if (!string.IsNullOrEmpty(baseTrait))
                {
                    string effectKey = $"Effect_{baseTrait}";
                    if (dest.TryGetValue(effectKey, out string? existing) && !string.IsNullOrWhiteSpace(existing))
                    {
                        if (!existing.Contains(summaryLine, StringComparison.OrdinalIgnoreCase))
                            dest[effectKey] = $"{existing}, {summaryLine}";
                    }
                    else
                    {
                        dest[effectKey] = summaryLine;
                    }
                }
            }
        }
    }

    public static string HumanizeCostTarget(string raw, IReadOnlyDictionary<string, string>? enByKey = null)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string trimmed = raw.Trim();
        if (trimmed.EndsWith(".UnitDefinition", StringComparison.OrdinalIgnoreCase)) return "Unit";
        if (trimmed.EndsWith(".ExtensionDistrictDefinition", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith(".DistrictDefinition", StringComparison.OrdinalIgnoreCase)) return "District";
        if (trimmed.EndsWith(".ArtificialWonderDefinition", StringComparison.OrdinalIgnoreCase)) return "Cultural Wonder";
        if (trimmed.EndsWith(".HolySiteDefinition", StringComparison.OrdinalIgnoreCase)) return "Holy Site";
        if (trimmed.EndsWith(".NationalProjectDefinition", StringComparison.OrdinalIgnoreCase)) return "National Project";
        if (trimmed.EndsWith(".EmpireWideConstructionDefinition", StringComparison.OrdinalIgnoreCase)) return "Shared Project";
        if (trimmed.EndsWith(".RepeatableDefinition", StringComparison.OrdinalIgnoreCase)) return "Public Ceremony";
        if (trimmed.EndsWith(".InfrastructureDefinition", StringComparison.OrdinalIgnoreCase)) return "Infrastructure";
        string? resolved = TryResolveEffectTitleFromEn(trimmed, enByKey ?? TextTables.Value.EnByKey);
        if (!string.IsNullOrEmpty(resolved)) return resolved;
        // Offline fallbacks strictly when enByKey did not provide a title
        if (trimmed.Equals("Effect_Extension_Base_PublicOrder", StringComparison.OrdinalIgnoreCase)) return "Commons Quarter";
        if (trimmed.Equals("Effect_Extension_Base_Military", StringComparison.OrdinalIgnoreCase)) return "Garrison";
        if (trimmed.Equals("Tag_Extension_Religious", StringComparison.OrdinalIgnoreCase)) return "Religious District";
        if (trimmed.Equals("Tag_Extension_Emblematic", StringComparison.OrdinalIgnoreCase)) return "Emblematic District";
        if (trimmed.StartsWith("UnitClass_", StringComparison.OrdinalIgnoreCase)) return trimmed["UnitClass_".Length..];
        int dot = trimmed.LastIndexOf('.');
        string tail = dot >= 0 && dot + 1 < trimmed.Length ? trimmed[(dot + 1)..] : trimmed;
        return tail.Replace("Definition", "", StringComparison.OrdinalIgnoreCase);
    }

    private static string HumanizeActionType(int actionType) => actionType switch
    {
        0 => "Attach Territory",
        1 => "Move Capital",
        2 => "Trade",
        3 => "Rent Mercenary",
        7 => "Absorb City",
        14 => "Assimilate Independent People",
        16 => "Found Outpost",
        24 => "Force Submission",
        27 => "Create City",
        44 => "Upgrade Outpost",
        46 => "Leverage Action",
        _ => "Empire Action"
    };

    /// <summary>
    /// Extracts exact `Fame_CompetitiveDeed_ResearchTechnology_*` -> `Technology_Era\d+_\d+`
    /// links directly from HUMANKIND's uncompressed MercuryDatabases AssetBundle (for example,
    /// `Fame_CompetitiveDeed_ResearchTechnology_Printing` -> `Technology_Era4_05` "Movable Typeface").
    /// </summary>
    private static void ParseCompetitiveDeedTechnologies(byte[] b, Dictionary<string, string> dest)
    {
        var span = b.AsSpan();
        byte[] deedPrefix = Encoding.ASCII.GetBytes("Fame_CompetitiveDeed_ResearchTechnology_");
        byte[] techPrefix = Encoding.ASCII.GetBytes("Technology_Era");

        int searchFrom = 4;
        while (searchFrom < b.Length - deedPrefix.Length)
        {
            int rel = span.Slice(searchFrom).IndexOf(deedPrefix);
            if (rel < 0) break;
            int idx = searchFrom + rel;
            searchFrom = idx + deedPrefix.Length;

            int lenPos = idx - 4;
            if (!TryReadAsciiString(b, ref lenPos, 120, out string deedName))
                continue;
            if (deedName.Length <= deedPrefix.Length ||
                !deedName.StartsWith("Fame_CompetitiveDeed_ResearchTechnology_", StringComparison.Ordinal))
                continue;
            if (deedName.EndsWith("Title", StringComparison.Ordinal) ||
                deedName.EndsWith("Description", StringComparison.Ordinal))
                continue;
            if (dest.ContainsKey(deedName))
                continue;

            int windowStart = lenPos;
            int windowEnd = Math.Min(b.Length, idx + 320);
            int techSearch = windowStart;
            while (techSearch < windowEnd - techPrefix.Length)
            {
                int tRel = span.Slice(techSearch, windowEnd - techSearch).IndexOf(techPrefix);
                if (tRel < 0) break;
                int tIdx = techSearch + tRel;
                techSearch = tIdx + techPrefix.Length;

                int tLenPos = tIdx - 4;
                if (tLenPos < windowStart) continue;
                if (!TryReadAsciiString(b, ref tLenPos, 40, out string techDef))
                    continue;
                if (Regex.IsMatch(techDef, @"^Technology_Era\d+_\d+$", RegexOptions.CultureInvariant))
                {
                    dest[deedName] = techDef;
                    break;
                }
            }
        }
    }

    private static bool TryReadAsciiString(byte[] b, ref int pos, int maxLen, out string s)
    {
        s = string.Empty;
        if (pos + 4 > b.Length) return false;
        int len = BitConverter.ToInt32(b, pos);
        if (len < 0 || len > maxLen || pos + 4 + Align4(len) > b.Length) return false;
        pos += 4;
        for (int i = 0; i < len; i++)
        {
            byte c = b[pos + i];
            if (c < 0x20 || c > 0x7E) return false;
        }
        if (len > 0)
            s = Encoding.ASCII.GetString(b, pos, len);
        pos += Align4(len);
        return true;
    }

    /// <summary>
    /// Resolves the exact engine TargetID scope (e.g. "All Cities", "Capital City", "Anchor/Single City")
    /// for a Narrative Event choice's ApplyStatus effect directly from mercurydatabases.assetbundle.
    /// </summary>
    public static string? ResolveNarrativeStatusScope(string? narrativeEventDefName, string? statusDefName)
    {
        if (string.IsNullOrWhiteSpace(narrativeEventDefName) || string.IsNullOrWhiteSpace(statusDefName))
            return null;

        string key = $"{narrativeEventDefName.Trim()}|{statusDefName.Trim()}";
        return GetLegacyMercuryDb().NarrativeStatusScopeByEventAndStatus.TryGetValue(key, out string? scope)
            ? scope
            : null;
    }

    private static void ParseNarrativeEventStatusScopes(byte[] b, IReadOnlyDictionary<string, string>? enByKey, Dictionary<string, string> target)
    {
        if (b == null || b.Length < 1024) return;
        string ascii = Encoding.ASCII.GetString(b);
        var headerMatches = Regex.Matches(ascii, @"(?<![A-Za-z0-9_%])NarrativeEvent_[A-Za-z0-9_]+(?![A-Za-z0-9_])", RegexOptions.CultureInvariant);
        var scopeRegex = new Regex(@"([A-Za-z0-9_{}]{2,35})\s+StatusDefinition\s+(Status_[A-Za-z0-9_]+)", RegexOptions.CultureInvariant | RegexOptions.Compiled);
        var tokenRegex = new Regex(@"[A-Za-z0-9_\.\{\}\[\]]{3,}", RegexOptions.CultureInvariant | RegexOptions.Compiled);

        foreach (Match h in headerMatches)
        {
            string evName = h.Value;
            if (evName.EndsWith("Title", StringComparison.OrdinalIgnoreCase) ||
                evName.EndsWith("Description", StringComparison.OrdinalIgnoreCase) ||
                Regex.IsMatch(evName, @"Choice\d+$", RegexOptions.CultureInvariant))
                continue;

            int titleIdx = ascii.IndexOf(evName + "Title", h.Index + evName.Length, StringComparison.Ordinal);
            if (titleIdx < 0) continue;
            int span = titleIdx - h.Index;
            if (span < 40 || span > 45000) continue;

            // Collect byte-ordered UTF-16LE tokens across both byte parities so per-variable ElementPrerequisites
            // (e.g. NarrativeEventVariable_Empire_Cities -> AllMyCities -> Besieged / StateReligion -> SortOrder)
            // are associated strictly with their owning TargetID variable.
            var orderedTokens = new List<(int ByteOff, string Val)>();
            var cleanParities = new string[2];
            for (int parity = 0; parity <= 1; parity++)
            {
                int byteLen = span - parity;
                if (byteLen < 20) continue;
                string u16 = Encoding.Unicode.GetString(b, h.Index + parity, byteLen);
                foreach (Match tm in tokenRegex.Matches(u16))
                {
                    string tv = tm.Value;
                    if (tv.Contains("NarrativeEventVariable_", StringComparison.Ordinal) ||
                        tv.Equals("SortOrder", StringComparison.Ordinal) ||
                        tv.StartsWith("Tag_", StringComparison.Ordinal) ||
                        tv.StartsWith("GameEffect_", StringComparison.Ordinal) ||
                        tv.StartsWith("Effect_", StringComparison.Ordinal) ||
                        tv.StartsWith("Status_", StringComparison.Ordinal) ||
                        tv.StartsWith("Choice01", StringComparison.Ordinal) ||
                        tv.EndsWith("Choice01Title", StringComparison.Ordinal) ||
                        (tv.Length <= 35 && (tv.Contains("Cit", StringComparison.OrdinalIgnoreCase) || tv.Contains("Cap", StringComparison.OrdinalIgnoreCase))))
                    {
                        orderedTokens.Add((tm.Index * 2 + parity, tv));
                    }
                }
                var sbClean = new StringBuilder(u16.Length);
                bool prevSpace = false;
                for (int k = 0; k < u16.Length; k++)
                {
                    char c = u16[k];
                    if (c >= 0x20 && c <= 0x7E)
                    {
                        sbClean.Append(c);
                        prevSpace = false;
                    }
                    else if (!prevSpace)
                    {
                        sbClean.Append(' ');
                        prevSpace = true;
                    }
                }
                cleanParities[parity] = sbClean.ToString();
            }

            orderedTokens.Sort((a, c) => a.ByteOff.CompareTo(c.ByteOff));
            var varCityFilters = ExtractCityVariableFilters(orderedTokens, enByKey);

            for (int parity = 0; parity <= 1; parity++)
            {
                if (string.IsNullOrEmpty(cleanParities[parity])) continue;
                foreach (Match sm in scopeRegex.Matches(cleanParities[parity]))
                {
                    string rawTargetId = sm.Groups[1].Value;
                    string statusName = sm.Groups[2].Value;
                    string humanScope = HumanizeNarrativeStatusTargetId(rawTargetId);
                    if (!string.IsNullOrWhiteSpace(humanScope))
                    {
                        if ((humanScope == "All Cities" || humanScope == "All Matching Cities") &&
                            varCityFilters.TryGetValue(rawTargetId, out var filters) &&
                            filters.Count > 0)
                        {
                            humanScope = $"All Matching Cities ({string.Join(", ", filters)})";
                        }
                        target[$"{evName}|{statusName}"] = humanScope;
                    }
                }
            }
        }
    }

    private static Dictionary<string, List<string>> ExtractCityVariableFilters(
        List<(int ByteOff, string Val)> orderedTokens,
        IReadOnlyDictionary<string, string>? enByKey = null)
    {
        var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < orderedTokens.Count; i++)
        {
            if (orderedTokens[i].Val.EndsWith("Choice01Title", StringComparison.Ordinal))
                break;

            string cur = orderedTokens[i].Val;
            bool isExplicitCitiesVar = cur.Contains("NarrativeEventVariable_Empire_Cities", StringComparison.Ordinal);
            bool isInlineCityVarName = !isExplicitCitiesVar &&
                                       (cur.Equals("MyOtherCities", StringComparison.OrdinalIgnoreCase) ||
                                        cur.Equals("AllMyCities", StringComparison.OrdinalIgnoreCase) ||
                                        cur.Equals("AllCities", StringComparison.OrdinalIgnoreCase) ||
                                        cur.Equals("MyCities", StringComparison.OrdinalIgnoreCase)) &&
                                       !result.ContainsKey(cur);
            if (!isExplicitCitiesVar && !isInlineCityVarName)
                continue;

            int varStartOff = orderedTokens[i].ByteOff;
            string? varName = isInlineCityVarName ? cur : null;
            var filters = new List<string>();
            for (int j = i + 1; j < orderedTokens.Count; j++)
            {
                string tok = orderedTokens[j].Val;
                if (tok.Equals("SortOrder", StringComparison.Ordinal) ||
                    tok.Contains("NarrativeEventVariable_", StringComparison.Ordinal) ||
                    tok.EndsWith("Choice01Title", StringComparison.Ordinal))
                    break;

                if (varName == null &&
                    orderedTokens[j].ByteOff - varStartOff <= 420 &&
                    !tok.StartsWith("Tag_", StringComparison.Ordinal) &&
                    !tok.StartsWith("GameEffect_", StringComparison.Ordinal) &&
                    !tok.StartsWith("Effect_", StringComparison.Ordinal) &&
                    !tok.StartsWith("Status_", StringComparison.Ordinal))
                {
                    varName = tok;
                    continue;
                }

                string? flt = HumanizeCityScopeFilter(tok, enByKey);
                if (!string.IsNullOrWhiteSpace(flt) && !filters.Contains(flt, StringComparer.OrdinalIgnoreCase))
                    filters.Add(flt);
            }

            if (!string.IsNullOrWhiteSpace(varName) && filters.Count > 0)
                result[varName] = filters;
        }
        return result;
    }

    private static string? TryResolveEffectTitleFromEn(string token, IReadOnlyDictionary<string, string>? lookup)
    {
        if (lookup == null || lookup.Count == 0 || string.IsNullOrWhiteSpace(token)) return null;
        string extName = token.StartsWith("Effect_", StringComparison.OrdinalIgnoreCase) && token.Length > "Effect_".Length
            ? token["Effect_".Length..] : token;
        string[] keys = string.Equals(extName, token, StringComparison.Ordinal)
            ? new[] { $"%{token}", $"%Constructible{token}Title", $"%{token}Title" }
            : new[] { $"%{token}", $"%Constructible{extName}Title", $"%{extName}Title", $"%Constructible{token}Title", $"%{token}Title" };
        foreach (string key in keys)
        {
            if (lookup.TryGetValue(key, out string? loc) && !string.IsNullOrWhiteSpace(loc) &&
                !loc.StartsWith("%", StringComparison.Ordinal) && !loc.Contains("{0}", StringComparison.Ordinal))
            {
                string stripped = Regex.Replace(loc, @"^\s*\[[A-Za-z]+Colored\]\s*", string.Empty, RegexOptions.CultureInvariant);
                string clean = CleanMarkup(stripped);
                if (!string.IsNullOrWhiteSpace(clean) && !clean.StartsWith("on ", StringComparison.OrdinalIgnoreCase))
                    return clean;
            }
        }
        return null;
    }

    public static string? HumanizeCityScopeFilter(string token, IReadOnlyDictionary<string, string>? enByKey = null)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        bool hasEn = enByKey != null && enByKey.Count > 0;
        if (hasEn && token.StartsWith("Effect_Extension_", StringComparison.OrdinalIgnoreCase))
        {
            string? title = TryResolveEffectTitleFromEn(token, enByKey);
            if (!string.IsNullOrEmpty(title)) return $"with {title}";
        }
        return token switch
        {
            "GameEffect_CityFlags_Besieged" => "unbesieged",
            "Tag_Diocese_StateReligion" => "following State Religion",
            "GameEffect_CityFlags_Capital" => "Capital",
            "GameEffect_Exploitation_River" => "on River",
            "Tag_Settlement_FoundedByMinorFaction" => "Independent-founded",
            "Effect_PublicOrderStatus_Unhappy" => "Unhappy/Unrest",
            "Effect_Extension_Base_Science" when !hasEn => "with Research Quarter",
            "Effect_Extension_Base_Food" when !hasEn => "with Farmers Quarter",
            "Effect_Extension_Base_Industry" when !hasEn => "with Makers Quarter",
            "Effect_Extension_Base_Money" when !hasEn => "with Market Quarter",
            "Effect_Extension_Base_PublicOrder" when !hasEn => "with Commons Quarter",
            "Effect_Extension_Base_Military" when !hasEn => "with Garrison",
            "Effect_Extension_Base_Harbour" when !hasEn => "with Harbor",
            "Effect_Extension_HolySite" when !hasEn => "with Holy Site",
            "Effect_Extension_Base_Extractor" when !hasEn => "with Extractor",
            _ when token.StartsWith("Tag_", StringComparison.Ordinal) ||
                   token.StartsWith("GameEffect_", StringComparison.Ordinal) ||
                   token.StartsWith("Effect_", StringComparison.Ordinal) ||
                   token.StartsWith("Status_", StringComparison.Ordinal) => $"requires `{token}`",
            _ => null
        };
    }

    internal static string HumanizeNarrativeStatusTargetId(string rawTargetId)
    {
        string t = (rawTargetId ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(t) ||
            t.Equals("DownloadableContent", StringComparison.OrdinalIgnoreCase) ||
            t.Equals("TargetID", StringComparison.OrdinalIgnoreCase) ||
            t.Equals("Hidden", StringComparison.OrdinalIgnoreCase))
            return string.Empty;

        string low = t.ToLowerInvariant();
        if (low is "allmycities" or "allcities" or "mycities" or "allmycites" or "cities")
            return "All Cities";
        if (low is "unsiegecities")
            return "All Unbesieged Cities";
        if (low is "myothercities")
            return "All Matching Cities";
        if (low is "mycapital" or "capitalcity" or "{0_capital}" or "capital")
            return "Capital City";
        if (low is "onecity" or "{0_city}" or "city" or "targetcity" or "settlement")
            return "Single/Anchor City";
        if (low is "allmyunits" or "myunits" or "allunits" or "myarmyunits")
            return "All Units";
        if (low is "allmynavalunits" or "mynavyunits")
            return "All Naval Units";
        if (low is "empire" or "myempire")
            return "Empire-Wide";
        if (low.Contains("cities", StringComparison.Ordinal))
            return $"Matching Cities (`{t}`)";
        return $"Matching Target (`{t}`)";
    }

    private static bool TryReadIntArray(byte[] b, ref int pos, int maxCount, out int[] arr)
    {
        arr = Array.Empty<int>();
        if (pos + 4 > b.Length) return false;
        int cnt = BitConverter.ToInt32(b, pos);
        if (cnt < 0 || cnt > maxCount || pos + 4 + cnt * 4 > b.Length) return false;
        pos += 4;
        if (cnt == 0) return true;
        arr = new int[cnt];
        for (int i = 0; i < cnt; i++)
        {
            arr[i] = BitConverter.ToInt32(b, pos);
            pos += 4;
        }
        return true;
    }
}
