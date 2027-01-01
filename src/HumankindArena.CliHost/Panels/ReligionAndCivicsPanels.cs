using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    private static readonly Regex RawReligionNameKeyRx = new(
        @"^%?ReligionName0*(\d+)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex RawTagTokenRx = new(
        @"\bTag_([A-Za-z0-9_]+)\b",
        RegexOptions.Compiled);

    private static readonly Regex TenetPascalSplitRx = new(
        @"(?<=[a-z])(?=[A-Z])|(?<=[A-Za-z])(?=\d)",
        RegexOptions.Compiled);

    private static string SplitIdentifierWords(string raw)
    {
        string spaced = raw.Replace('_', ' ');
        spaced = TenetPascalSplitRx.Replace(spaced, " ");
        return Regex.Replace(spaced, @"\s+", " ").Trim();
    }

    private static string? ResolveKnownReligionRealName(ReligionSummaryDto? myRel, ReligionCompleteState rel)
    {
        int idx = rel.StateReligionIndex;
        string? rawName = !string.IsNullOrWhiteSpace(myRel?.Name) ? myRel!.Name : rel.StateReligionName;
        if (string.IsNullOrWhiteSpace(rawName)) return null;
        string display = EntityNameDisplay.ReligionName(rawName, idx);
        if (string.IsNullOrWhiteSpace(display) ||
            display.Equals($"Religion {idx}", StringComparison.OrdinalIgnoreCase) ||
            display.Equals("None Founded Yet", StringComparison.OrdinalIgnoreCase) ||
            RawReligionNameKeyRx.IsMatch(display))
        {
            return null;
        }
        return display;
    }

    private static string FormatReligionAffinityDisplay(string rawAffinity, ReligionSummaryDto? myRel, ReligionCompleteState rel)
    {
        string raw = rawAffinity.Trim();
        if (raw.Length == 0) return string.Empty;

        static bool IsCleanResolved(string? val, string rawInput) =>
            !string.IsNullOrWhiteSpace(val) &&
            !val.StartsWith("%", StringComparison.Ordinal) &&
            !string.Equals(val, rawInput, StringComparison.OrdinalIgnoreCase) &&
            !RawReligionNameKeyRx.IsMatch(val);

        string? direct = OfficialEnglishLocalization.ResolveOfficialTitle(raw);
        if (IsCleanResolved(direct, raw))
            return direct!;

        var exactCandidates = new List<string>
        {
            $"%{raw}Title",
            $"%{raw}",
            $"%Religion_{raw}Title",
            $"%ReligionAffinity_{raw}Title",
            $"%{raw}Name"
        };
        var numMatch = RawReligionNameKeyRx.Match(raw);
        if (numMatch.Success)
        {
            string trimmedKey = raw.TrimStart('%');
            exactCandidates.Add($"%{trimmedKey}Title");
            exactCandidates.Add($"%{trimmedKey}");
        }
        string? exact = OfficialEnglishLocalization.TryResolveExactEnKey(exactCandidates.ToArray());
        if (IsCleanResolved(exact, raw))
            return exact!;

        bool isRawEngineKey = numMatch.Success ||
            raw.StartsWith("%", StringComparison.Ordinal) ||
            raw.StartsWith("Religion_Affinity_", StringComparison.OrdinalIgnoreCase) ||
            raw.StartsWith("ReligionAffinity_", StringComparison.OrdinalIgnoreCase);
        if (isRawEngineKey)
        {
            string? knownRealName = ResolveKnownReligionRealName(myRel, rel);
            if (!string.IsNullOrWhiteSpace(knownRealName))
                return knownRealName;
            if (numMatch.Success && int.TryParse(numMatch.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int affNum))
                return $"Religion Affinity #{affNum}";
            string stripped = raw.TrimStart('%');
            if (stripped.StartsWith("Religion_Affinity_", StringComparison.OrdinalIgnoreCase))
                stripped = stripped["Religion_Affinity_".Length..];
            else if (stripped.StartsWith("ReligionAffinity_", StringComparison.OrdinalIgnoreCase))
                stripped = stripped["ReligionAffinity_".Length..];
            if (stripped.EndsWith("Title", StringComparison.OrdinalIgnoreCase) && stripped.Length > 5)
                stripped = stripped[..^5];
            return SplitIdentifierWords(stripped);
        }

        return raw;
    }

    private static string FormatCandidateReligionAffinity(string rawName)
    {
        string raw = rawName.Trim();
        if (raw.Length == 0) return "`unknown`";
        string? resolved = OfficialEnglishLocalization.ResolveOfficialTitle(raw)
            ?? OfficialEnglishLocalization.TryResolveExactEnKey($"%{raw}Title", $"%{raw}", $"%Religion_{raw}Title", $"%ReligionAffinity_{raw}Title");
        if (!string.IsNullOrWhiteSpace(resolved) &&
            !string.Equals(resolved, raw, StringComparison.OrdinalIgnoreCase) &&
            !RawReligionNameKeyRx.IsMatch(resolved))
        {
            return $"{resolved} (`{raw}`)";
        }
        return $"`{raw}`";
    }

    internal static string FormatTenetDisplayLabel(string? defName, IReadOnlyDictionary<string, string> tenetLocalizedByDef, bool liveView)
    {
        string def = defName?.Trim() ?? string.Empty;
        if (def.Length == 0) return "Unknown";

        tenetLocalizedByDef.TryGetValue(def, out string? rawLoc);
        if (!string.IsNullOrWhiteSpace(rawLoc) &&
            (rawLoc.StartsWith("%", StringComparison.Ordinal) || string.Equals(rawLoc, def, StringComparison.OrdinalIgnoreCase)))
        {
            rawLoc = null;
        }

        string? title = null;
        if (liveView && !string.IsNullOrWhiteSpace(rawLoc))
        {
            title = OfficialEnglishLocalization.ContainsCjk(rawLoc)
                ? OfficialEnglishLocalization.ResolveOfficialTitle(def, rawLoc)
                : OfficialEnglishLocalization.CleanMarkup(rawLoc);
        }
        if (string.IsNullOrWhiteSpace(title) || string.Equals(title, def, StringComparison.OrdinalIgnoreCase))
            title = OfficialEnglishLocalization.ResolveOfficialTitle(def, rawLoc);
        if (string.IsNullOrWhiteSpace(title) || string.Equals(title, def, StringComparison.OrdinalIgnoreCase))
        {
            var keys = new List<string>(5);
            if (def.StartsWith("ReligionTenet_", StringComparison.OrdinalIgnoreCase))
            {
                string tail = def["ReligionTenet_".Length..];
                keys.Add($"%Effect_ReligionBonus_{tail}Title");
                keys.Add($"%ReligionBonus_{tail}Title");
                keys.Add($"%ReligionTenet_{tail}_Title");
            }
            if (!liveView)
            {
                if (def.Equals("ReligionTenet_Tier0_Tenet01", StringComparison.OrdinalIgnoreCase))
                {
                    keys.Add("%ReligionTenet_Tier0_PolytheismTitle");
                    keys.Add("%ReligionTenet_PolytheismTitle");
                }
                else if (def.Equals("ReligionTenet_Tier0_Tenet02", StringComparison.OrdinalIgnoreCase))
                {
                    keys.Add("%ReligionTenet_Tier0_ShamanismTitle");
                    keys.Add("%ReligionTenet_ShamanismTitle");
                }
            }
            if (keys.Count > 0)
                title = OfficialEnglishLocalization.TryResolveExactEnKey(keys.ToArray());
        }

        if (!string.IsNullOrWhiteSpace(title) && !string.Equals(title, def, StringComparison.OrdinalIgnoreCase))
            return $"{title} (`{def}`)";

        return OfficialEnglishLocalization.FormatDefinitionLabel(rawLoc, def);
    }

    public static string? ResolveTenetEffectDescription(TenetDto tenet, bool populatedByBridge, int maxChars = 360)
    {
        if (tenet == null) return null;
        if (tenet.EffectLines is { Count: > 0 })
        {
            var cleaned = tenet.EffectLines
                .Where(line => !OfficialEnglishLocalization.IsInternalBookkeepingFormulaLine(line))
                .Select(line => FormatCleanTenetDescription(line, Math.Max(maxChars, 1000)))
                .Select(line => string.IsNullOrWhiteSpace(line) ? null : OfficialEnglishLocalization.CleanRedundantDistrictYieldEcho(line))
                .Where(line => !string.IsNullOrWhiteSpace(line))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            return cleaned.Count > 0 ? TruncateAtCleanBoundary(string.Join("; ", cleaned), maxChars) : null;
        }
        if (populatedByBridge)
            return null;
        return FormatCleanTenetDescription(
            OfficialEnglishLocalization.ResolveOfficialDescription(tenet.DefinitionName, Math.Max(maxChars, 1000), includeFlavorLore: false),
            maxChars);
    }

    public static string? FormatCleanTenetDescription(string? rawDesc, int maxChars = 360)
    {
        if (string.IsNullOrWhiteSpace(rawDesc)) return null;

        string cleaned = RawTagTokenRx.Replace(rawDesc, match =>
        {
            string token = match.Groups[1].Value;
            if (token.StartsWith("Extension_Base_", StringComparison.OrdinalIgnoreCase))
                token = token["Extension_Base_".Length..];
            else if (token.StartsWith("Extension_", StringComparison.OrdinalIgnoreCase))
                token = token["Extension_".Length..];
            else if (token.StartsWith("District_", StringComparison.OrdinalIgnoreCase))
                token = token["District_".Length..];
            return SplitIdentifierWords(token);
        });

        cleaned = StripTrailingLoreParenthetical(cleaned);
        cleaned = Regex.Replace(cleaned, @"\s+", " ").Trim();
        if (cleaned.Length == 0) return null;
        return TruncateAtCleanBoundary(cleaned, maxChars);
    }

    public static string TruncateAtCleanBoundary(string text, int maxChars)
    {
        if (string.IsNullOrEmpty(text) || maxChars <= 0 || text.Length <= maxChars)
            return text ?? string.Empty;

        int cut = Math.Min(maxChars - 1, text.Length);
        if (HasUnclosedParen(text, cut))
        {
            int closeIdx = text.IndexOf(')', cut);
            if (closeIdx > cut && closeIdx <= maxChars + 48 && !HasUnclosedParen(text, closeIdx + 1))
                return closeIdx + 1 >= text.Length ? text : text[..(closeIdx + 1)].TrimEnd() + "…";
        }

        int boundary = FindCleanTruncationBoundary(text, cut);
        if (HasUnclosedParen(text, boundary))
        {
            int openIdx = FindLastUnclosedOpenParen(text, boundary);
            if (openIdx >= 12)
                boundary = openIdx;
        }

        string truncated = text[..boundary].TrimEnd(' ', ',', ';', ':', '-', '/', '(');
        return truncated.Length > 0 ? truncated + "…" : text[..cut].TrimEnd() + "…";
    }

    private static string StripTrailingLoreParenthetical(string text)
    {
        string s = text.TrimEnd();
        if (!s.EndsWith(')')) return s;
        int open = s.LastIndexOf('(');
        if (open <= 0) return s;
        string inside = s[(open + 1)..^1].Trim();
        if (inside.Length < 25) return s;
        bool looksMechanical = inside.Any(char.IsDigit) ||
            inside.IndexOfAny(new[] { '+', '-', '%' }) >= 0 ||
            inside.Contains(" per ", StringComparison.OrdinalIgnoreCase) ||
            inside.Contains(" on ", StringComparison.OrdinalIgnoreCase) ||
            inside.Contains("adjacent", StringComparison.OrdinalIgnoreCase) ||
            inside.Contains("diocese", StringComparison.OrdinalIgnoreCase) ||
            inside.Contains("state religion", StringComparison.OrdinalIgnoreCase) ||
            inside.Contains("holy site", StringComparison.OrdinalIgnoreCase) ||
            inside.Contains("district", StringComparison.OrdinalIgnoreCase) ||
            inside.Contains("territory", StringComparison.OrdinalIgnoreCase) ||
            inside.Contains("follower", StringComparison.OrdinalIgnoreCase) ||
            inside.Contains("yield", StringComparison.OrdinalIgnoreCase);
        if (looksMechanical) return s;
        string before = s[..open].TrimEnd();
        return before.Length >= 8 ? before : s;
    }

    private static int FindCleanTruncationBoundary(string text, int maxExclusive)
    {
        int minFloor = Math.Max(1, maxExclusive / 3);
        for (int i = maxExclusive; i >= minFloor; i--)
        {
            if (i < text.Length && (text[i] == ';' || text[i] == ',') && (i + 1 >= text.Length || text[i + 1] == ' '))
                return i;
        }
        for (int i = maxExclusive; i >= minFloor; i--)
        {
            if (i < text.Length && char.IsWhiteSpace(text[i]))
                return i;
        }
        for (int i = maxExclusive - 1; i >= 1; i--)
        {
            if (char.IsWhiteSpace(text[i]))
                return i;
        }
        return maxExclusive;
    }

    private static bool HasUnclosedParen(string text, int length)
    {
        int depth = 0;
        for (int i = 0; i < length && i < text.Length; i++)
        {
            if (text[i] == '(') depth++;
            else if (text[i] == ')' && depth > 0) depth--;
        }
        return depth > 0;
    }

    private static int FindLastUnclosedOpenParen(string text, int length)
    {
        var stack = new Stack<int>();
        for (int i = 0; i < length && i < text.Length; i++)
        {
            if (text[i] == '(') stack.Push(i);
            else if (text[i] == ')' && stack.Count > 0) stack.Pop();
        }
        return stack.Count > 0 ? stack.Peek() : -1;
    }

    private static string FormatReligionHeaderPopulation(ReligionCompleteState rel, decimal? totalEmpirePop, EmpireCompleteHumanView view)
    {
        string popText = FormatPopulationReading(totalEmpirePop);
        if (rel.StateReligionIndex >= 0)
        {
            return rel.FirstReligionPopulationThreshold is int foundedTh && foundedTh >= 0
                ? $"`{popText}` (Pantheon founded; founding threshold: {foundedTh})"
                : $"`{popText}` (Pantheon founded)";
        }
        if (rel.FirstReligionPopulationThreshold is int th && th >= 0)
        {
            if (!totalEmpirePop.HasValue)
                return $"`unknown` (founding threshold: {th})";
            return totalEmpirePop.Value >= th
                ? $"`{popText}` (founding threshold met: {th})"
                : $"`{popText}/{th}`";
        }
        string raw = ActionAvailabilityEvaluator.FoundingPopulation(rel, totalEmpirePop, view);
        if (!LiveSocietyReadout.Current(view) && totalEmpirePop.HasValue && raw.EndsWith("/10", StringComparison.Ordinal) && totalEmpirePop.Value >= 10m)
            return $"`{popText}` (founding threshold met: 10)";
        return $"`{raw}`";
    }

    private static string FormatReligionHeaderHolySites(ReligionCompleteState rel, ReligionSummaryDto? myRel, int ownPhysicalDistrictCount)
    {
        int? viewerStateRelBuilt = rel.StateReligionHolySiteCount ?? myRel?.ViewerHolySites;
        int? religionTotalBuilt = myRel?.HolySitesCount;
        int? regularCap = rel.StateReligionHolySiteCap is int cap && cap >= 0 ? cap : null;
        var parts = new List<string>(4)
        {
            $"YourStateRelBuilt=`{viewerStateRelBuilt?.ToString() ?? "unknown"}`"
        };
        if (religionTotalBuilt.HasValue)
            parts.Add($"ReligionTotalBuilt=`{religionTotalBuilt.Value}`");
        if (regularCap.HasValue)
            parts.Add($"RegularBuildCap=`{regularCap.Value}`");
        if (ownPhysicalDistrictCount > 0)
            parts.Add($"YourPhysicalDistricts=`{ownPhysicalDistrictCount}`");
        bool needsWonderNote =
            (regularCap.HasValue && ((viewerStateRelBuilt.HasValue && viewerStateRelBuilt.Value > regularCap.Value) ||
                                     (religionTotalBuilt.HasValue && religionTotalBuilt.Value > regularCap.Value))) ||
            (viewerStateRelBuilt.HasValue && ownPhysicalDistrictCount != viewerStateRelBuilt.Value);
        string note = needsWonderNote
            ? " (Wonder Holy Sites count in religion totals without consuming RegularBuildCap slots)"
            : string.Empty;
        return string.Join(", ", parts) + note;
    }

    private static string RenderReligionPanel(EmpireCompleteHumanView view, bool highCapacity = false)
    {
        var rel = view.Religion;
        var e = view.Economy;
        string faithSummary = FormatEmpireFaithSummary(view);

        var sb = new StringBuilder(4096);
        var irrelLock = ActionAvailabilityEvaluator.GetIrreligionLockState(view);
        bool live=LiveSocietyReadout.Current(view);
        string stateName = live && irrelLock.IsLocked ? irrelLock.ChoiceLabel : irrelLock.IsLocked
            ? (irrelLock.IsStateAtheism ? "Atheism (State Atheism — IRREVERSIBLE)" : "Secularism (Irreligion — IRREVERSIBLE)")
            : (rel.StateReligionIndex >= 0
                ? EntityNameDisplay.ReligionName(rel.StateReligionName, rel.StateReligionIndex)
                : "None Founded Yet");
        decimal? totalEmpirePop = ResolveNativeTotalPopulation(view);
        decimal? nativeUnits = ResolveNativeUnitsCount(view);
        bool modernPop = ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20) || e.TotalPopulationAndUnitsExact.HasValue;
        string popBreakdown = modernPop
            ? (nativeUnits.HasValue ? $" (`Units={FormatPopulationReading(nativeUnits)}`)" : string.Empty)
            : $" (`Settlements={e.TotalCitiesPopulation} + Armies={ResolveLiveArmiesPopulationOrUnknown(view)?.ToString(CultureInfo.InvariantCulture) ?? "unknown"}`)";
        bool live0620 = ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20);
        var ownCompletedHolySites = view.Settlements
            .SelectMany(s => s.Districts ?? new List<DistrictCompleteState>())
            .Where(d => IsPhysicalNonWonderHolySite(d, live0620))
            .Select(d => $"{OfficialEnglishLocalization.ResolveOfficialTitle(d.DefinitionName, d.LocalizedName) ?? d.DefinitionName} @({d.Column},{d.Row})")
            .ToList();
        int worldW = Math.Max(1, view.Meta.WorldWidth);
        var ownInConstructionHolySites = view.WondersAndProjects.EmpireWideConstructions
            .Where(ew => ew.EmpireIndex == view.Meta.EmpireIndex &&
                         IsPhysicalNonWonderHolySite(ew, live0620) &&
                         ew.Cost >= 0f &&
                         !string.Equals(ew.Status, "Finished", StringComparison.OrdinalIgnoreCase))
            .Select(ew =>
            {
                string coord = ew.TileIndex >= 0 ? $" @({ew.TileIndex % worldW},{ew.TileIndex / worldW})" : string.Empty;
                return $"{OfficialEnglishLocalization.ResolveOfficialTitle(ew.DefinitionName, ew.LocalizedName) ?? ew.DefinitionName}{coord} (`{ConstructionDuration.ProjectProgress(ew)}` Ind, `InConstruction`)";
            })
            .ToList();
        var myRel = rel.StateReligionIndex >= 0
            ? rel.KnownReligions.FirstOrDefault(r => r.ReligionIndex == rel.StateReligionIndex)
            : null;
        sb.AppendLine($"## Religion & Faith Panel (Turn {view.Meta.Turn})");
        sb.AppendLine($"- **Empire Faith Output**: {faithSummary} | **State Religion**: `{stateName}` (`religionId={(rel.StateReligionIndex >= 0 ? rel.StateReligionIndex.ToString(System.Globalization.CultureInfo.InvariantCulture) : "none")}`{EntityNameDisplay.ReligionRenameTag(view, rel.StateReligionIndex)}) | **Total Empire Pop**: {FormatReligionHeaderPopulation(rel, totalEmpirePop, view)}{popBreakdown} | **Holy Sites**: {FormatReligionHeaderHolySites(rel, myRel, ownCompletedHolySites.Count)} | **Dioceses**: `{rel.EmpireDioceseCount?.ToString() ?? "unknown"}`{V065FollowupRenderFacts.FormatReligionScaleTag(rel)}");
        if (live && irrelLock.IsLocked)
            sb.AppendLine($"- Current status `{irrelLock.ChoiceLabel}`. Founding, conversion and tenet choices are unavailable.");
        else if (irrelLock.IsLocked)
        {
            bool fromMiscFlags = rel.IsAtheist == true || rel.IsSecular == true;
            string sourceLabel = fromMiscFlags ? "EmpireMiscFlags" : "Irreligion";
            sb.AppendLine($"- **Irreligion Lock (`{sourceLabel}` -> `{irrelLock.ChoiceLabel}`, IRREVERSIBLE)**: Picking Tenets (`pick_tenet`), founding a Pantheon, building new Holy Sites, and converting State Religion are **permanently disabled** for your empire (`{irrelLock.ChoiceLabel}` bonuses remain permanently active and cannot be broken).");
        }
        sb.AppendLine("- *`CanChangeReligion` Gates*: `EmpireMiscFlags` (`HasUnlockedReligion=1024`, `IsAtheist=16384`, `IsSecular=32768`) + not vassal (distinct from `ReligionFailureFlags`).");
        if (ownCompletedHolySites.Count > 0 || ownInConstructionHolySites.Count > 0)
        {
            string builtStr = ownCompletedHolySites.Count > 0 ? $"[{string.Join("; ", ownCompletedHolySites)}]" : "None";
            string wipStr = ownInConstructionHolySites.Count > 0 ? $"[{string.Join("; ", ownInConstructionHolySites)}]" : "None";
            string atheismHolyNote = (!live && irrelLock.IsLocked && ownCompletedHolySites.Count > 0 && rel.StateReligionHolySiteCount == 0)
                ? $" — *Reconciliation: these `{ownCompletedHolySites.Count}` physical district(s) were built under your former religion and still stand on the map, whereas `{stateName}` has `StateReligionHolySiteCount=0`*"
                : string.Empty;
            sb.AppendLine($"- **Physical Holy Site Districts in Your Cities** (non-Wonder Holy Site districts across all religions in your cities; State Religion totals above also include Cultural Wonders acting as Holy Sites): Completed (`{ownCompletedHolySites.Count}`): {builtStr} | InConstruction (`{ownInConstructionHolySites.Count}`): {wipStr}{atheismHolyNote}");
        }
        string tierReadings=LiveSocietyReadout.TenetReadings(view);
        if(tierReadings.Length!=0)sb.AppendLine("- "+tierReadings);
        var thresholds = rel.TenetTiers.Where(t => t.TierIndex > 0 && t.FollowersThreshold >= 0)
            .OrderBy(t => t.TierIndex).Select(t => $"Tier {t.TierIndex} (`{t.FollowersThreshold}` followers)");
        if (rel.StateReligionIndex < 0)
            sb.AppendLine(rel.CanCreateFirstReligion.HasValue
                ? $"- **Pantheon Founding**: `CanCreateFirstReligion={rel.CanCreateFirstReligion}`"
                : live ? "- Pantheon founding eligibility unknown." : $"- **Pantheon Founding**: legacy population estimate `{ActionAvailabilityEvaluator.FoundingPopulation(rel, totalEmpirePop,view)}`.");
        if (thresholds.Any())
            sb.AppendLine("- **Engine Unlock Thresholds** " + string.Join(" -> ", thresholds));
        if (rel.StateReligionIndex >= 0 && rel.StateReligionHolySiteCap >= 0)
            sb.AppendLine($"- State religion holy site cap `{rel.StateReligionHolySiteCap}` (regular non-Wonder Holy Site build slots; Cultural Wonders acting as Holy Sites do not consume cap slots)");
        if (rel.StateReligionIndex >= 0 && !string.IsNullOrWhiteSpace(rel.StateReligionAffinity))
            sb.AppendLine($"- Current religion affinity `{FormatReligionAffinityDisplay(rel.StateReligionAffinity, myRel, rel)}`");
        var pick = ActionAvailabilityEvaluator.EvaluateToolAvailability("pick_tenet", view);
        if (pick.IsAvailable && rel.StateReligionIndex >= 0 &&
            rel.KnownReligions.Any(r => r.ReligionIndex == rel.StateReligionIndex && r.LeaderEmpireIndex == view.Meta.EmpireIndex)
            && rel.AvailableReligionAffinityNames.Count > 0)
            sb.AppendLine("- `definitionType=\"tenet\"` uses All Religious Tenets IDs.")
              .AppendLine("- Optional `religionAffinity` for `pick_tenet` (tier 1+, engine decides) — " +
                string.Join(", ", rel.AvailableReligionAffinityNames.Select(FormatCandidateReligionAffinity)) +
                ". `inspect_definition` has no affinity type.");
        // v0.6.5 follow-up (P1-3 / SRC-030): the engine's own TenetTierInfo thresholds/remaining picks/blocker.
        string nextTenetTierLine = V065FollowupRenderFacts.FormatNextTenetTierPanelLine(rel);
        if (nextTenetTierLine.Length > 0)
            sb.AppendLine(nextTenetTierLine);

        if (rel.TenetsExclusive.HasValue)
            sb.AppendLine($"- Tenets exclusive after founding: {rel.TenetsExclusive.Value}. Use the current lock and tier rows for each choice.");
        var tenetLocalizedByDef = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (rel.Tenets != null)
        {
            foreach (var t in rel.Tenets)
            {
                if (t != null && !string.IsNullOrWhiteSpace(t.DefinitionName) && !string.IsNullOrWhiteSpace(t.LocalizedName))
                    tenetLocalizedByDef[t.DefinitionName.Trim()] = t.LocalizedName.Trim();
            }
        }
        var activeRels = LiveSocietyReadout.Religions(view).ToList();
        var relLabelByIndex = new Dictionary<int, string>();
        foreach (var r in rel.KnownReligions)
        {
            string baseName = EntityNameDisplay.ReligionName(r.Name, r.ReligionIndex);
            bool isAtheismRel = LiveSocietyReadout.IsAtheism(rel,r,view);
            relLabelByIndex[r.ReligionIndex] = isAtheismRel
                ? $"Rel#{r.ReligionIndex} ({baseName} / Atheism-Irreligion)"
                : $"Rel#{r.ReligionIndex} ({baseName})";
        }
        if (activeRels.Count > 0)
        {
            sb.AppendLine("### World Religions");
            foreach (var r in activeRels)
            {
                string rName = EntityNameDisplay.ReligionName(r.Name, r.ReligionIndex);
                string identity=string.IsNullOrWhiteSpace(r.ReligionStatus)?"":$" · Status={r.ReligionStatus}";
                if (r.CanBeStateReligion.HasValue)identity+=$" · State religion permitted={r.CanBeStateReligion.Value}";
                string adoptedTag = r.AdoptedTenetNames != null && r.AdoptedTenetNames.Count > 0
                    ? $" | AdoptedTenets=[{string.Join(", ", r.AdoptedTenetNames.Select(tn => FormatTenetDisplayLabel(tn, tenetLocalizedByDef, live)))}]"
                    : string.Empty;
                string atheismNote = (LiveSocietyReadout.IsAtheism(rel,r,view) && r.FollowersCount > 0)
                    ? " *(Atheism / Irreligion — spread via Territory Influence by State Atheism empires; no Leader, Holy Sites, or Tenets)*"
                    : string.Empty;
                sb.AppendLine($"- **`religionId={r.ReligionIndex}` {rName}**{EntityNameDisplay.ReligionRenameTag(view, r.ReligionIndex)} | Leader=`{(r.LeaderEmpireIndex >= 0 ? $"Empire #{r.LeaderEmpireIndex}" : "unreported")}`, Tier=`{r.Tier}`, Followers=`{r.FollowersCount?.ToString() ?? "unknown"}`, HolySites=`{r.HolySitesCount?.ToString() ?? "unknown"}` (religion total), CanAdopt=`{LiveSocietyReadout.Conversion(r,view)}` ({r.ConvertFailureFlags}){identity}{LiveSocietyReadout.LocalReligion(r)}{adoptedTag}{V065FollowupRenderFacts.FormatReligionSummaryScaleTag(r)}{atheismNote}");
            }
        }

        if (rel.TerritoryReligiousSpheres.Count > 0 || view.Settlements.Any(s =>
            s.LiveMeasures?.FollowerCount.HasValue == true || s.LiveMeasures?.NonFollowerCount.HasValue == true ||
            s.LiveMeasures?.SumOfFaithInSettlement.HasValue == true))
        {
            var sphereByTerr = rel.TerritoryReligiousSpheres
                .GroupBy(ts => ts.TerritoryIndex)
                .Where(g => !live0620 || g.Count() == 1)
                .ToDictionary(g => g.Key, g => g.First());
            if (view.Settlements.Count > 0)
            {
                int ownTerrTotal = 0;
                int ownTerrFollowingState = 0;
                int identifiedDominance = 0;
                var cityDomLines = new List<string>();
                foreach (var s in view.Settlements)
                {
                    var sTerrs = new List<int>();
                    if (s.MainTerritoryIndex >= 0) sTerrs.Add(s.MainTerritoryIndex);
                    if (s.AttachedTerritoryIndices != null)
                    {
                        foreach (int ti in s.AttachedTerritoryIndices)
                        {
                            if (ti >= 0 && !sTerrs.Contains(ti)) sTerrs.Add(ti);
                        }
                    }
                    var tParts = new List<string>();
                    foreach (int ti in sTerrs)
                    {
                        ownTerrTotal++;
                        if (sphereByTerr.TryGetValue(ti, out var ts))
                        {
                            bool identified=SocietyVisibility.KnownReligion(view,ts.DominantIndex);
                            if (identified) identifiedDominance++;
                            bool matchesState = identified && rel.StateReligionIndex >= 0 && ts.DominantIndex == rel.StateReligionIndex;
                            if (matchesState) ownTerrFollowingState++;
                            string domLbl = relLabelByIndex.TryGetValue(ts.DominantIndex, out var dl) ? dl : $"Rel#{ts.DominantIndex}";
                            string matchTag = rel.StateReligionIndex < 0
                                ? string.Empty
                                : (matchesState ? " [YOUR STATE RELIGION]" : " [OTHER DOMINANT BELIEF]");
                            string contender = ts.ContestantBeliefIndex >= 0 && relLabelByIndex.TryGetValue(ts.ContestantBeliefIndex, out var rival)
                                ? $" Contender={rival}" : string.Empty;
                            string remaining = ts.TurnsBeforeConversion >= 0 ? $" Remaining={ts.TurnsBeforeConversion}t" : string.Empty;
                            string duration = ts.ConversionDurationTurns >= 0 ? $" Duration={ts.ConversionDurationTurns:0.##}t" : string.Empty;
                            if (!identified) { domLbl = "No identified dominant religion"; matchTag = string.Empty; }
                            string production=ts.OwnerStrengthExact.HasValue && SocietyVisibility.StrengthMatches(view,ts,true)
                                ? $" Faith produced={ts.OwnerStrengthExact:G29}"+(ts.DominantStrengthExact.HasValue?" (current dominant belief)":"") : "";
                            tParts.Add($"Terr#{ti}->{domLbl}{matchTag}{contender}{remaining}{duration}{production}");
                        }
                        else
                        {
                            tParts.Add($"Terr#{ti}->Unknown");
                        }
                    }
                    string sName = MapIdentity.Name(s.Name, $"Settlement_{s.SettlementGuid}");
                    string religionMeasures = FormatSettlementFaith(s);
                    if (s.LiveMeasures?.NonFollowerCount is float others) religionMeasures += $", NonFollowers=`{others:0.##}`";
                    cityDomLines.Add($"  - **{sName}** ({s.Status}, Pop=`{CityReadings.Text(CityReadings.Population(s))}`, {religionMeasures}): {string.Join("; ", tParts)}");
                }
                sb.AppendLine("### Your Cities & Territories Religious Dominance");
                foreach (string cl in cityDomLines)
                    sb.AppendLine(cl);
                if (rel.StateReligionIndex >= 0 && ownTerrTotal > 0 && identifiedDominance == ownTerrTotal && ownTerrFollowingState == 0 &&
                    (!ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17)
                        ? !view.Settlements.Any(s => s.LiveMeasures?.FollowerCount > 0)
                        : view.Settlements.All(s => s.LiveMeasures?.FollowerCount == 0)))
                {
                    sb.AppendLine($"- **Follower Reconciliation**: `0/{ownTerrTotal}` of your own territories currently follow your State Religion (`Rel#{rel.StateReligionIndex}`) — a competing religion/Atheism currently dominates all of your territories, so your own Cities contribute `0` Followers to `Rel#{rel.StateReligionIndex}` until your Faith pressure (Cities/Holy Sites or `city_admin(op=\"inquisition\")` if unlocked) flips territory dominance back.");
                }
            }
            sb.AppendLine("- **All Visible Territory Religious Spheres**: " + string.Join(", ", rel.TerritoryReligiousSpheres.Select(ts =>
                !SocietyVisibility.KnownReligion(view,ts.DominantIndex) ? $"Terr#{ts.TerritoryIndex}->undetermined" : $"Terr#{ts.TerritoryIndex}->Rel#{ts.DominantIndex}")));
        }

        ReligionTenetsPanelHelper.AppendTenetsSection(
            sb, view, rel, myRel, tenetLocalizedByDef, irrelLock, pick, totalEmpirePop, live, live0620, highCapacity);

        sb.AppendLine(EmpireNativeBreakdownPanels.FormatReligionNativePreviewPointer(view));
        return sb.ToString().TrimEnd();
    }

    private static string CivicRequirements(CivicStateDto law, IReadOnlyList<CivicStateDto> civics)
    {
        var parts = new List<string>();
        void Append(string rule, string civic, List<string>? choices)
        {
            if (string.IsNullOrWhiteSpace(civic) && (choices == null || choices.Count == 0)) return;
            var parent = civics.FirstOrDefault(c => string.Equals(c.DefinitionName, civic, StringComparison.OrdinalIgnoreCase));
            var active = parent == null ? "unknown" : string.IsNullOrWhiteSpace(parent.ActiveChoiceName)
                ? "no active choice" : parent.ActiveChoiceName;
            string options = choices != null && choices.Count > 0 ? $" choices=[{string.Join(", ", choices)}]" : "";
            parts.Add($"{rule} {civic}{options} (yours: {active})");
        }
        Append("Requires", law.RequiredCivic, law.RequiredChoices);
        Append("Forbidden by", law.ForbiddenCivic, law.ForbiddenChoices);
        Append("Mutually exclusive with", law.MutuallyExclusiveCivic, null);
        return string.Join(" | ", parts);
    }

    private static string RenderCivicsPanel(EmpireCompleteHumanView view, string? targetId = null)
    {
        var cc = view.CultureAndCivics;
        var sb = new StringBuilder(4096);
        sb.AppendLine($"## Society, Civics & Ideology Panel (Turn {view.Meta.Turn})");
        string key = targetId?.Trim() ?? "";
        bool overview = key.Length == 0 || key.Equals("overview", StringComparison.OrdinalIgnoreCase);
        bool showAll = key.Equals("all", StringComparison.OrdinalIgnoreCase);
        bool listView = overview || showAll;
        bool dependencies = key.Equals("requirements", StringComparison.OrdinalIgnoreCase);
        var laws = listView || dependencies ? cc.Civics : cc.Civics.Where(c =>
            string.Equals(c.DefinitionName, key, StringComparison.OrdinalIgnoreCase) ||
            c.Choices.Any(ch => string.Equals(ch.Name, key, StringComparison.OrdinalIgnoreCase))).ToList();
        if (!listView && !dependencies && laws.Count == 0)
            return "No matching civic in this view. Use the civic or choice ID, targetId=\"all\", or targetId=\"requirements\".";
        if (dependencies)
        {
            sb.AppendLine("Definition links and your active choices. These links do not replace gameplay triggers or action eligibility.");
            int displayed = 0;
            foreach (var law in laws)
            {
                string details = CivicRequirements(law, cc.Civics);
                if (details.Length == 0) continue;
                sb.AppendLine($"- {law.DefinitionName} [{law.Status}] | {details}");
                displayed++;
            }
            if (displayed == 0) sb.AppendLine("No civic dependency links supplied in this snapshot. Check the individual civic's status and failure flags.");
            return sb.ToString().TrimEnd();
        }
        sb.AppendLine("Filter with targetId=\"all\" for full catalog, targetId=\"requirements\" for dependency links, or a Civics_* ID for one law.");
        sb.AppendLine($"- **Influence**: Stock=`{LiveSocietyReadout.Influence(view)}`, Net=`{view.Economy.InfluenceNet:+0.0;-0.0;0.0}/t` | {LiveSocietyReadout.FormatPanelCivicCosts(view)} | **Territories under your cultural influence** `{LiveSocietyReadout.CulturalTerritories(cc)}`");
        bool current=LiveSocietyReadout.Current(view);
        if (current)
            sb.AppendLine("- Use `enact_civic(civic,choice)` with the parent ID and a listed choice index. To change an enacted law, check its reversibility, then inspect the new status and price after `repeal_civic(civic)`. The game checks dependencies on repeal.");
        else sb.AppendLine("- *Civic Unlock & Switch Rule*: Civics marked `[MustBeAvailable]` have not yet had their in-game gameplay trigger fired (specific Population, Religion, Technology, District, or Diplomacy milestones automatically unlock individual Civics into `Available` status; there is no separate CivicPoints currency). To **switch an already-enacted reversible Civic** to its alternative choice, call `repeal_civic(civic)` first — repealing immediately returns that Civic to `Available` status (zero cooldown) and dynamically re-mounts `enact_civic` on the very next round of the same turn so you can enact the other choice. **Dependent Child Rule (`OtherCivicDependant`)**: A parent Civic whose choice unlocked an enacted child Civic (e.g. `Civics_Government02` `Autarch` while `Civics_Government04` `Monarchy` is enacted) cannot be repealed until the dependent child Civic is repealed first.");

        if (listView && (current || LiveSocietyReadout.UsesGameRules(cc)))
        {
            sb.AppendLine("### Ideological Axes (current game rules)");
            sb.AppendLine(LiveSocietyReadout.Summary(cc, detailed: true,
                liveView: ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20) || cc.CivicEffectsPopulatedByBridge == true));
        }
        else if (listView && cc.IdeologicalAxes.Count > 0)
        {
            sb.AppendLine("### Ideological Axes (Scale `-10..+10`, clamped at poles | Tiers: `Tier 0/2` Neutral `[-2..+2]`, `Tier 1/2` Leaning `[-6..-3]`/`[+3..+6]`, `Tier 2/2` Extreme `[-10..-7]`/`[+7..+10]`)");
            foreach (var ax in cc.IdeologicalAxes)
            {
                int trueTier = OfficialEnglishLocalization.ComputeIdeologyTier(ax.Value);
                string activeSuffix = OfficialEnglishLocalization.ResolveIdeologySectionSuffix(ax.Value);
                string tierLabel = activeSuffix switch
                {
                    "Left02" => "Left Extreme [-10..-7]",
                    "Left01" => "Left Leaning [-6..-3]",
                    "Middle01" => "Neutral [-2..+2]",
                    "Right01" => "Right Leaning [+3..+6]",
                    _ => "Right Extreme [+7..+10]"
                };
                string nextThresholdNote = activeSuffix switch
                {
                    "Left02" => "At Left Extreme (`-10..-7`); `>=-6` steps back to Left Leaning",
                    "Left01" => $"Next Left Extreme at `<=-7` (need `{-7 - ax.Value}`); Neutral at `>=-2`",
                    "Middle01" => $"Left Leaning at `<=-3` (need `{-3 - ax.Value}`); Right Leaning at `>=+3` (need `+{3 - ax.Value}`)",
                    "Right01" => $"Next Right Extreme at `>=+7` (need `+{7 - ax.Value}`); Neutral at `<=+2`",
                    _ => "At Right Extreme (`+7..+10`); `<=+6` steps back to Right Leaning"
                };

                string? activeFx = OfficialEnglishLocalization.ResolveIdeologySectionEffect(ax.AxisName, activeSuffix);
                string activeFxTag = !string.IsNullOrWhiteSpace(activeFx) ? $" | **ActiveBonus**: `{activeFx}`" : string.Empty;
                sb.AppendLine($"- **{OfficialEnglishLocalization.FormatDefinitionLabel(ax.LocalizedAxisName, ax.AxisName)}**: Orientation=`{ax.OrientationName}`, Value=`{ax.Value}`, Tier=`{trueTier}/2` (`{tierLabel}`){activeFxTag} | Thresholds: {nextThresholdNote}");

                var scaleParts = new List<string>(5);
                foreach (var (sfx, rangeLbl) in new[]
                {
                    ("Left02", "[-10..-7]"),
                    ("Left01", "[-6..-3]"),
                    ("Middle01", "[-2..+2]"),
                    ("Right01", "[+3..+6]"),
                    ("Right02", "[+7..+10]")
                })
                {
                    string? sFx = OfficialEnglishLocalization.ResolveIdeologySectionEffect(ax.AxisName, sfx);
                    if (!string.IsNullOrWhiteSpace(sFx))
                        scaleParts.Add($"{rangeLbl}: {sFx}");
                }
                if (scaleParts.Count > 0)
                    sb.AppendLine($"  - *Axis Tier Scale*: {string.Join(" | ", scaleParts)}");
            }
        }

        bool compactOverview = overview && cc.Civics.Count >= 10;
        static bool IsPendingOrAvailableCivic(CivicStateDto c) =>
            string.IsNullOrWhiteSpace(c.ActiveChoiceName) &&
            (c.CanEnactNow ||
             string.Equals(c.Status, "Available", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(c.Status, "Unlocked", StringComparison.OrdinalIgnoreCase));
        var orderedLaws = compactOverview
            ? laws.OrderBy(c => IsPendingOrAvailableCivic(c) ? 0 : !string.IsNullOrWhiteSpace(c.ActiveChoiceName) ? 1 : 2).ToList()
            : laws;
        sb.AppendLine(showAll ? "### Complete Civics & Law Choices (full catalog)" : overview ? "### Complete Civics & Law Choices" : "### Selected civic");
        bool civicEffectsPopulatedByBridge = cc.CivicEffectsPopulatedByBridge == true ||
            ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20);
        if (orderedLaws.Any(law => (!compactOverview || IsPendingOrAvailableCivic(law)) &&
            law.Choices.Any(ch => !ResolveCivicChoiceEffects(ch, civicEffectsPopulatedByBridge, out _))))
            sb.AppendLine("- *Effect Legend*: Choices tagged `[inspect_definition(...)]` show static flavor/ideology only — call that tool to check whether engine district/synergy modifiers apply or if it is a Pure Ideological Shift.");
        foreach (var c in orderedLaws)
        {
            bool enacted = !string.IsNullOrWhiteSpace(c.ActiveChoiceName);
            bool isPending = IsPendingOrAvailableCivic(c);
            bool irreversible = ActionAvailabilityEvaluator.IsIrreversibleCivic(c,view);
            string irrevTag = irreversible ? " **[IRREVERSIBLE — CANNOT BE REPEALED ONCE ENACTED]**" : string.Empty;
            var enactedDeps = enacted && !current
                ? ActionAvailabilityEvaluator.GetEnactedDependentChildCivics(c, cc.Civics)
                : new List<CivicStateDto>();
            string depBlockTag = enactedDeps.Count > 0
                ? $" [`RepealBlocked: OtherCivicDependant` — repeal {string.Join(", ", enactedDeps.Select(d => OfficialEnglishLocalization.FormatDefinitionLabel(d.LocalizedName, d.DefinitionName)))} first]"
                : string.Empty;
            string st;
            if (enacted)
            {
                st = $"**ENACTED => {OfficialEnglishLocalization.FormatDefinitionLabel(c.LocalizedActiveChoiceName, c.ActiveChoiceName)}**{depBlockTag}";
            }
            else if (!c.CanEnactNow && string.Equals(c.Status, "Unknown", StringComparison.OrdinalIgnoreCase))
            {
                st = c.ActivateFailureFlags?.Contains("CivicForbiddenByOther", StringComparison.OrdinalIgnoreCase) == true
                    ? $"Status=Locked/Forbidden (native CivicStatuses.Unknown) [{c.ActivateFailureFlags}]"
                    : $"Status=NotYetTriggered (native CivicStatuses.Unknown — awaiting unlock trigger) [{c.ActivateFailureFlags}]";
            }
            else
            {
                st = LiveSocietyReadout.Enactment(view, c, false);
            }
            if (current && enacted && (!compactOverview || !string.Equals(c.CancelFailureFlags, "None", StringComparison.OrdinalIgnoreCase)))
                st+=$" | CancelFailureFlags=`{c.CancelFailureFlags ?? "unknown"}`";
            if (current && enacted && c.IsReversible==null)st+=" (reversibility unknown)";

            // Compact overview folds locked/not-yet-triggered civics to 1 concise line (full details in targetId="all" or targetId="<CivicId>").
            if (compactOverview && !enacted && !isPending)
            {
                string choiceNames = c.Choices.Count > 0
                    ? " | Choices: " + string.Join(" / ", c.Choices.Select(ch => OfficialEnglishLocalization.ResolveOfficialTitle(ch.Name, ch.LocalizedName) ?? ch.Name))
                    : string.Empty;
                sb.AppendLine($"- {OfficialEnglishLocalization.FormatDefinitionLabel(c.LocalizedName, c.DefinitionName)}{irrevTag} | {st}{choiceNames}");
                continue;
            }

            // Compact overview folds enacted civics to 1-2 tight lines: active choice effect inline + compact alt label.
            if (compactOverview && enacted)
            {
                var activeCh = c.Choices.FirstOrDefault(ch => string.Equals(ch.Name, c.ActiveChoiceName, StringComparison.OrdinalIgnoreCase));
                string activeTail = string.Empty;
                if (activeCh != null)
                {
                    bool hasMech = ResolveCivicChoiceEffects(activeCh, civicEffectsPopulatedByBridge, out string? chDesc);
                    var rawShift = LiveSocietyReadout.Shift(activeCh, current);
                    string shift = !string.IsNullOrWhiteSpace(rawShift) && !rawShift.StartsWith("Amplitude.", StringComparison.Ordinal) ? $" [Ideology: {rawShift}]" : "";
                    string fx = !string.IsNullOrWhiteSpace(chDesc) && hasMech ? $" — {chDesc}" : "";
                    activeTail = shift + fx + CivicUnlockedActionHint.FormatUnlockedCityActionHint(view, c.DefinitionName, activeCh.Name);
                }
                var alts = c.Choices
                    .Where(ch => !string.Equals(ch.Name, c.ActiveChoiceName, StringComparison.OrdinalIgnoreCase))
                    .Select(ch => $"`choice={ch.ChoiceIndex}` {OfficialEnglishLocalization.ResolveOfficialTitle(ch.Name, ch.LocalizedName) ?? ch.Name}")
                    .ToList();
                string altPart = alts.Count > 0 ? $" | Alt: {string.Join(", ", alts)}" : string.Empty;
                sb.AppendLine($"- {OfficialEnglishLocalization.FormatDefinitionLabel(c.LocalizedName, c.DefinitionName)}{irrevTag} | {st}{activeTail}{altPart}");
                continue;
            }

            sb.AppendLine($"- {OfficialEnglishLocalization.FormatDefinitionLabel(c.LocalizedName, c.DefinitionName)}{irrevTag} | {st}");
            string requirements = CivicRequirements(c, cc.Civics);
            if (requirements.Length > 0) sb.AppendLine("  " + requirements);
            if (!listView)
            {
                var dependants = cc.Civics.Where(other => string.Equals(other.RequiredCivic, c.DefinitionName, StringComparison.OrdinalIgnoreCase))
                    .Select(other => other.DefinitionName).ToList();
                if (dependants.Count > 0) sb.AppendLine("  Referenced as a prerequisite by: " + string.Join(", ", dependants));
            }
            foreach (var ch in c.Choices)
            {
                bool hasMechanicalEffect = ResolveCivicChoiceEffects(ch, civicEffectsPopulatedByBridge, out string? chDesc);
                var rawShift=LiveSocietyReadout.Shift(ch,current);
                bool hasCleanShift=!string.IsNullOrWhiteSpace(rawShift) && !rawShift.StartsWith("Amplitude.",StringComparison.Ordinal);
                string shift = hasCleanShift ? $" [Ideology: {rawShift}]" : "";
                string staticSummaryNote = ShouldKeepCivicInspectHint(ch, hasMechanicalEffect, chDesc)
                    ? $" [inspect_definition(definitionType=\"civic\", definitionName=\"{c.DefinitionName}\", choiceName=\"{ch.Name}\")]"
                    : string.Empty;
                string irrelNote;
                if (current)
                {
                    var forbiddenByChoice = !enacted
                        ? cc.Civics.Where(other => !string.IsNullOrWhiteSpace(other.ActiveChoiceName) &&
                            ((string.Equals(other.ForbiddenCivic, c.DefinitionName, StringComparison.OrdinalIgnoreCase) &&
                              (other.ForbiddenChoices == null || other.ForbiddenChoices.Count == 0 ||
                               other.ForbiddenChoices.Contains(ch.Name, StringComparer.OrdinalIgnoreCase))) ||
                             string.Equals(other.MutuallyExclusiveCivic, c.DefinitionName, StringComparison.OrdinalIgnoreCase)))
                            .Select(other => OfficialEnglishLocalization.FormatDefinitionLabel(other.LocalizedName, other.DefinitionName))
                            .ToList()
                        : new List<string>();
                    irrelNote = forbiddenByChoice.Count > 0
                        ? $" [Conflicts with enacted civic(s): {string.Join(", ", forbiddenByChoice)} — inspect definition effects and repeal rules before enactment]"
                        : string.Empty;
                }
                else
                {
                    irrelNote = !enacted && ch.Name.Equals("Civics_Religion06_Choice02", StringComparison.OrdinalIgnoreCase)
                        ? FormatStateAtheismAutoCancelWarning(view)
                        : (!enacted && ch.Name.Equals("Civics_Religion06_Choice01", StringComparison.OrdinalIgnoreCase)
                            ? FormatSecularismAbandonWarning(view)
                            : string.Empty);
                }
                string effectSuffix = !string.IsNullOrWhiteSpace(chDesc) && (hasMechanicalEffect || !listView)
                    ? $" — {chDesc}"
                    : string.Empty;
                sb.AppendLine($"  - `choice={ch.ChoiceIndex}`: **{OfficialEnglishLocalization.FormatDefinitionLabel(ch.LocalizedName, ch.Name)}**{shift}{staticSummaryNote}{effectSuffix}{CivicUnlockedActionHint.FormatUnlockedCityActionHint(view, c.DefinitionName, ch.Name)}{irrelNote}");
            }
        }

        sb.AppendLine("- *Native Previews*: `view_panel(tab=\"civics\", targetId=\"all\" | \"requirements\" | \"<CivicId>\")`; full effects via `inspect_definition(definitionType=\"civic\", definitionName=\"<CivicId>\", choiceName=\"<ChoiceName>\")`.");
        return sb.ToString().TrimEnd();
    }

    internal static string FormatSecularismAbandonWarning(EmpireCompleteHumanView view)
    {
        if (LiveSocietyReadout.Current(view))
            return " [Review this civic's definition effects and active religion modifiers via `inspect_definition` before enactment.]";
        var affectedRelCivics = new List<string>();
        foreach (var rc in (view.CultureAndCivics?.Civics ?? new List<CivicStateDto>())
            .Where(c => !string.IsNullOrWhiteSpace(c.ActiveChoiceName) &&
                        c.DefinitionName.StartsWith("Civics_Religion0", StringComparison.OrdinalIgnoreCase) &&
                        !c.DefinitionName.Equals("Civics_Religion06", StringComparison.OrdinalIgnoreCase)))
        {
            string? chDesc = OfficialEnglishLocalization.ResolveOfficialDescription(rc.ActiveChoiceName, 1000, includeFlavorLore: false);
            if (!string.IsNullOrWhiteSpace(chDesc) &&
                (chDesc.Contains("Follower", StringComparison.OrdinalIgnoreCase) ||
                 chDesc.Contains("State Religion", StringComparison.OrdinalIgnoreCase) ||
                 chDesc.Contains("StateReligion", StringComparison.OrdinalIgnoreCase) ||
                 chDesc.Contains("Holy Site", StringComparison.OrdinalIgnoreCase)))
            {
                string cTitle = OfficialEnglishLocalization.FormatDefinitionLabel(rc.LocalizedName, rc.DefinitionName);
                string chTitle = OfficialEnglishLocalization.ResolveOfficialTitle(rc.ActiveChoiceName, rc.LocalizedActiveChoiceName) ?? rc.ActiveChoiceName;
                affectedRelCivics.Add($"{cTitle} (`{chTitle}`)");
            }
        }
        string affectedPart = affectedRelCivics.Count > 0
            ? $"; affected currently enacted Religious Civic(s) whose State-Religion/Follower/NonFollower-scaled effects immediately drop to `0`: {string.Join("; ", affectedRelCivics)}"
            : string.Empty;
        return $" [**ABANDONS CURRENT STATE RELIGION (`AbandonReligion`)** — immediately strips all State Religion & Tenet bonuses and sets `FollowerCount`, `NonFollowerCount`, `StateReligionTerritoryCount`, and `StateReligionHolySiteCount` to `0` across all Cities (unlike State Atheism, enacted `Civics_Religion01..05` Civics stay enacted with NO auto-cancel, NO Ideology reversal, and NO Influence refund, so any Follower/NonFollower/State-Religion-scaled effects evaluate to `0`{affectedPart})]";
    }

    internal static string FormatStateAtheismAutoCancelWarning(EmpireCompleteHumanView view)
    {
        if (LiveSocietyReadout.Current(view))
            return " [Review this civic's definition effects, forbidden civic links, and active choices via `inspect_definition` before enactment.]";
        var enactedRelCivics = (view.CultureAndCivics?.Civics ?? new List<CivicStateDto>())
            .Where(c => !string.IsNullOrWhiteSpace(c.ActiveChoiceName) &&
                        c.DefinitionName.StartsWith("Civics_Religion0", StringComparison.OrdinalIgnoreCase) &&
                        !c.DefinitionName.Equals("Civics_Religion06", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (enactedRelCivics.Count == 0)
            return " [Locks all `Civics_Religion01..05` religious Civics (`CivicForbiddenByOther`)]";

        var items = new List<string>(enactedRelCivics.Count);
        foreach (var rc in enactedRelCivics)
        {
            string cTitle = OfficialEnglishLocalization.FormatDefinitionLabel(rc.LocalizedName, rc.DefinitionName);
            var activeCh = rc.Choices?.FirstOrDefault(ch => ch.Name.Equals(rc.ActiveChoiceName, StringComparison.OrdinalIgnoreCase));
            string chTitle = OfficialEnglishLocalization.ResolveOfficialTitle(rc.ActiveChoiceName, rc.LocalizedActiveChoiceName) ?? rc.ActiveChoiceName;
            string revShift = string.Empty;
            if (activeCh?.ShiftDelta is int delta && delta!=0)
                revShift=$" (current shift `{LiveSocietyReadout.Shift(activeCh)}`)";
            else if (activeCh != null && !string.IsNullOrWhiteSpace(activeCh.IdeologicalShift))
            {
                var m = System.Text.RegularExpressions.Regex.Match(activeCh.IdeologicalShift, @"([A-Za-z]+)\s*([+-]?\d+)");
                if (m.Success && int.TryParse(m.Groups[2].Value, out int origDelta) && origDelta != 0)
                {
                    int reversed = -origDelta;
                    revShift = $": reverses `{m.Groups[1].Value} {origDelta:+0;-0}` -> **`{m.Groups[1].Value} {reversed:+0;-0}`**";
                }
            }
            items.Add($"{cTitle} (`{chTitle}`{revShift})");
        }
        return $" [**AUTO-CANCELS {enactedRelCivics.Count} ENACTED RELIGIOUS CIVIC(S)** — strips their bonuses, reverses their enacted ideology shifts ON TOP OF State Atheism's own axis shift, and reimburses `50%` EnactCost each: {string.Join("; ", items)}]";
    }

    private static bool ResolveCivicChoiceEffects(CivicChoiceDto choice, bool populatedByBridge, out string? desc)
    {
        var lines = new List<string>();
        if ((choice.EffectLines != null && choice.EffectLines.Count > 0) || (choice.CostModifierLines != null && choice.CostModifierLines.Count > 0))
        {
            foreach (string raw in (choice.EffectLines ?? Enumerable.Empty<string>()).Concat(choice.CostModifierLines ?? Enumerable.Empty<string>()))
            {
                if (OfficialEnglishLocalization.IsInternalBookkeepingFormulaLine(raw)) continue;
                string? cleaned = StripFlavorLoreParenthetical(raw);
                if (!string.IsNullOrWhiteSpace(cleaned)) cleaned = OfficialEnglishLocalization.CleanRedundantDistrictYieldEcho(cleaned);
                if (!string.IsNullOrWhiteSpace(cleaned) && !lines.Any(x => x.Equals(cleaned, StringComparison.OrdinalIgnoreCase))) lines.Add(cleaned);
            }
            var mech = lines.Where(IsMechanicalCivicEffectLine).ToList();
            if (mech.Count > 0) { desc = string.Join("; ", mech); return true; }
            desc = lines.Count > 0 ? string.Join("; ", lines) : null;
            return false;
        }
        if (populatedByBridge)
        {
            desc = null;
            return false;
        }
        string? baseCleaned = StripFlavorLoreParenthetical(OfficialEnglishLocalization.ResolveOfficialDescription(choice.Name, 1600, includeFlavorLore: false));
        if (!string.IsNullOrWhiteSpace(baseCleaned) && IsMechanicalCivicEffectLine(baseCleaned)) lines.Add(baseCleaned);
        if (!string.IsNullOrWhiteSpace(choice.Name) &&
            OfficialEnglishLocalization.GetLegacyCivicChoiceSupplementaryEffects().TryGetValue(choice.Name.Trim(), out var extraLines))
            foreach (string extra in extraLines)
            {
                string? cleaned = StripFlavorLoreParenthetical(extra);
                if (!string.IsNullOrWhiteSpace(cleaned) && IsMechanicalCivicEffectLine(cleaned) && !lines.Any(e => e.Contains(cleaned, StringComparison.OrdinalIgnoreCase)))
                    lines.Add(cleaned);
            }
        if (lines.Count > 0) { desc = TruncateAtCleanBoundary(string.Join("; ", lines), 1000); return true; }
        desc = string.IsNullOrWhiteSpace(baseCleaned) ? null : TruncateAtCleanBoundary(baseCleaned, 1000);
        return false;
    }
}
