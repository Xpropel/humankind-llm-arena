using System.Text;

namespace HumankindArena.CliHost;

/// <summary>
/// Batch 3 (P12): deterministic character budget + per-section compaction caps for the unified
/// [L1]..[L4] turn prompt.
///
/// Contract:
///  - <see cref="TurnPromptAssembler.Assemble"/> first builds the prompt at the natural verbosity; if the
///    rendered user prompt exceeds <see cref="SoftBudgetChars"/> it deterministically rebuilds the affected
///    sections at a higher guard level until the prompt fits, recording the demotions. No timestamps, no
///    randomness, no cross-turn caches: identical (view, manuals, notebook, inputs) always produce identical
///    output for every empire (fairness/determinism).
///  - The hard acceptance line is <see cref="TargetUserPromptChars"/> (80,000 chars) for a synthetic
///    long-game fixture; <see cref="SoftBudgetChars"/> reserves ~2KB for live Batch-2 conditional rows.
///  - Content that is folded out of the prompt is never deleted from the game model; every compaction has an
///    equivalent on-demand entry point: `view_panel(tab="cities"/"economy"/"civics"/"military"/"diplomacy"/
///    "wonders"/"research")`, `map_city`, `read_manual(topic)`, or `view_panel(tab="notes")` for the full
///    [L4] notebook.
/// </summary>
public static class PromptBudget
{
    // =============================================================================================
    // Global acceptance / guard budget
    // =============================================================================================

    /// <summary>Hard acceptance line for the long-game user prompt (chars, newlines included).</summary>
    public const int TargetUserPromptChars = 80_000;

    /// <summary>Guard trigger line: rebuild sections at a higher guard level above this size.</summary>
    public const int SoftBudgetChars = 78_000;

    /// <summary>Highest guard level implemented (0 = natural, 1/2/3 = progressively compacted).</summary>
    public const int MaxGuardLevel = 3;

    // =============================================================================================
    // P1: [L1] charter digest
    // =============================================================================================

    /// <summary>Target rendered size of the [L1] 5K digest.</summary>
    public const int L1DigestChars = 5_000;

    /// <summary>Hard cap enforced on the digest builder (asserted by tests/harness).</summary>
    public const int L1DigestMaxChars = 5_100;

    /// <summary>
    /// Keep the full manual-00 charter on [L1] while all other layers stay below this size. Long games whose
    /// [L2]+[L3]+[L4] exceed this switch to the deterministic ~5K digest (charter remains one `read_manual` call
    /// away). The threshold is below the raw archived long-game [L2]+[L4] total (60K in recon) because P2/P4/P5-P10
    /// compaction already shrinks those layers; 45K keeps the same "digest only in genuinely long games" intent.
    /// </summary>
    public const int L1FullModeMaxOtherChars = 45_000;

    // =============================================================================================
    // P2/P3: [L2.4] settlements
    // =============================================================================================

    /// <summary>P3: maximum size of the one-line Settlement HUD legend pointer kept in the prompt.</summary>
    public const int L24LegendPointerChars = 460;

    /// <summary>Per-city [L2.4] block soft cap (header + yields + queues + pointers).</summary>
    public const int MaxSettlementBlockChars = 5_100;

    /// <summary>Per-city breakdown block cap before only the anomaly header + pointer remains.</summary>
    public const int MaxBreakdownCharsPerCity = 1_100;

    /// <summary>Number of construction-queue rows rendered in full (index/cost/ETA/MoneyBuyout retained).</summary>
    public const int MaxQueueRowsInPrompt = 8;

    /// <summary>Cap for the per-row engine effect suffix appended to a queue row.</summary>
    public const int MaxQueueEffectChars = 90;

    /// <summary>What-if cash-buyout previews are only rendered for this many queue rows.</summary>
    public const int MaxQueueRowsWithBuyoutPreview = 2;

    /// <summary>Per-city built-assets (Infrastructure + Quarters indexes) cap.</summary>
    public const int MaxBuiltListsCharsPerCity = 360;

    /// <summary>Per-city adaptive build-menu cap; above this the compact Top-N summary is used.</summary>
    public const int MaxBuildMenuCharsPerCity = 700;

    /// <summary>Per-city specialist-workplaces cap.</summary>
    public const int MaxWorkplacesCharsPerCity = 460;

    /// <summary>[L2.4] global cap at natural Guard Level 0.</summary>
    public const int MaxL24CharsNatural = 26_750;

    /// <summary>[L2.4] global cap applied at guard level 2 (per-city blocks compacted).</summary>
    public const int MaxL24CharsGuardLevel2 = 20_000;

    /// <summary>[L2.4] global cap applied at guard level 3 (one line per city + pointer).</summary>
    public const int MaxL24CharsGuardLevel3 = 14_000;

    /// <summary>Auto-switch [L2.4] settlements to compact city blocks when empire settlement count exceeds this threshold.</summary>
    public const int CompactSettlementCountThreshold = 5;

    /// <summary>Minimum fair per-settlement block cap before spilling excess cities into the guaranteed 1-line omitted index.</summary>
    public const int MinFairPerSettlementChars = 900;

    /// <summary>Resolves the deterministic [L2.4] section character budget for the given guard level.</summary>
    public static int ResolveL24Budget(int guardLevel) =>
        guardLevel >= 3 ? MaxL24CharsGuardLevel3
        : (guardLevel >= 2 ? MaxL24CharsGuardLevel2 : MaxL24CharsNatural);

    private static int ScaleForPolicy(int legacy, int high, PromptBudgetPolicy? policy)
    {
        if (policy == null || !policy.IsHighCapacity)
            return legacy;
        double t = Math.Clamp(
            (policy.TargetUserPromptChars - PromptBudgetPolicy.Legacy80K.TargetUserPromptChars)
            / (double)(PromptBudgetPolicy.HighCapacity1M70.TargetUserPromptChars - PromptBudgetPolicy.Legacy80K.TargetUserPromptChars),
            0.0, 1.0);
        return legacy + (int)Math.Round((high - legacy) * t);
    }

    /// <summary>Policy-aware queue row limit (legacy 80K keeps 8/5/3/1; HighCapacity1M70 scales to 24/16/10/6).</summary>
    public static int ResolveMaxQueueRows(PromptVerbosity verbosity, PromptBudgetPolicy? policy)
    {
        int level = (verbosity ?? PromptVerbosity.Full).Level;
        int legacy = (verbosity ?? PromptVerbosity.Full).MaxQueueRows;
        if (policy == null || !policy.IsHighCapacity)
            return legacy;
        return level >= 3 ? ScaleForPolicy(legacy, 6, policy)
            : (level >= 2 ? ScaleForPolicy(legacy, 10, policy)
            : (level >= 1 ? ScaleForPolicy(legacy, 16, policy)
            : ScaleForPolicy(legacy, 24, policy)));
    }

    /// <summary>Policy-aware queue buyout preview limit (legacy 80K keeps 2; HighCapacity1M70 scales to 12).</summary>
    public static int ResolveMaxQueueRowsWithBuyoutPreview(PromptBudgetPolicy? policy) =>
        ScaleForPolicy(MaxQueueRowsWithBuyoutPreview, 12, policy);

    /// <summary>Policy-aware compact Quarter group count (legacy 80K keeps 4; HighCapacity1M70 scales to 24).</summary>
    public static int ResolveMaxCompactQuarterGroups(PromptBudgetPolicy? policy) =>
        ScaleForPolicy(4, 24, policy);

    /// <summary>Policy-aware infrastructure compaction threshold (legacy keeps &gt;10 / guard&gt;=1 &gt;5).</summary>
    public static bool ShouldCompactInfrastructures(int count, PromptVerbosity verbosity, PromptBudgetPolicy? policy)
    {
        int level = (verbosity ?? PromptVerbosity.Full).Level;
        if (policy == null || !policy.IsHighCapacity)
            return count > 10 || (level >= 1 && count > 5);
        return count > ScaleForPolicy(10, 40, policy) || (level >= 2 && count > ScaleForPolicy(5, 20, policy));
    }

    /// <summary>Policy-aware Top-N empire FIMS breakdown limit (legacy keeps 2/3; HighCapacity1M70 scales to 8/16).</summary>
    public static int ResolveEmpireBreakdownTopN(PromptVerbosity verbosity, PromptBudgetPolicy? policy)
    {
        bool compact = (verbosity ?? PromptVerbosity.Full).CompactEmpireBreakdowns;
        return compact ? ScaleForPolicy(2, 8, policy) : ScaleForPolicy(3, 16, policy);
    }

    /// <summary>
    /// Computes the fair per-settlement block cap so early cities never starve Cities #6+ out of [L2.4].
    /// </summary>
    public static int ResolveFairPerSettlementBlockCap(int guardLevel, int settlementCount, int headerChars, int reservedOmittedIndexChars = 0)
    {
        if (settlementCount <= 0) return MaxSettlementBlockChars;
        int sectionCap = ResolveL24Budget(guardLevel);
        int available = Math.Max(MinFairPerSettlementChars,
            sectionCap - Math.Max(0, headerChars) - Math.Max(0, reservedOmittedIndexChars) - 240);
        int fairShare = available / settlementCount;
        return Math.Min(MaxSettlementBlockChars, Math.Max(MinFairPerSettlementChars, fairShare));
    }

    /// <summary>Minimum specialist-slot information kept even at guard level 3.</summary>
    public const int MinSpecialistInfoChars = 0;

    // =============================================================================================
    // P5/P8: [L2.2]/[L2.3]
    // =============================================================================================

    public const int MaxL22Chars = 1_500;
    public const int MaxNotificationLineChars = 480;
    public const int MaxL23Chars = 5_200;
    public const int MaxResourceLedgerChars = 900;
    public const int MaxEraStarCategoriesChars = 900;
    public const int MaxLegacyTraitsChars = 450;
    public const int MaxMatchClockChars = 700;
    public const int MaxEmpireBreakdownChars = 600;
    public const int MaxEmpireBreakdownLines = 6;

    // =============================================================================================
    // P6/P9/P10: [L2.5]-[L2.8]
    // =============================================================================================

    public const int MaxL25Chars = 2_000;
    public const int MaxL26Chars = 4_800;
    public const int MaxEnactedCivicLines = 10;
    public const int MaxEnactedCivicEffectChars = 90;
    public const int MaxPendingCivicLines = 5;
    public const int MaxPendingCivicChoiceLines = 2;
    public const int MaxL27Chars = 1_600;
    public const int MaxL28Chars = 2_600;
    public const int MaxWonderRows = 6;
    public const int MaxWonderEffectChars = 120;
    public const int MaxDeedRows = 6;

    // =============================================================================================
    // P7: [L2.9]
    // =============================================================================================

    public const int MaxL29Chars = 7_000;
    public const int MaxL29RostersChars = 4_600;
    public const int MaxL29DiplomacyChars = 4_000;
    public const int MaxL29TradeChars = 1_600;

    /// <summary>
    /// v0.6.7 (C-C3): INDEPENDENT [L2.9] sub-budgets so the military/roster chunk can never eat the whole
    /// layer and let the outer layer cap tail-truncate 100% of the diplomacy/treaty/war-support intelligence.
    /// The military section is capped to <see cref="MaxL29MilitaryCharsGuardLevel2"/> and the diplomacy
    /// section to <see cref="MaxL29DiplomacyOnlyCharsGuardLevel2"/>; their sum stays below the layer cap, so
    /// the assembler never has to drop the diplomacy tail.
    /// </summary>
    public const int MaxL29MilitaryCharsGuardLevel2 = 2_200;
    public const int MaxL29DiplomacyOnlyCharsGuardLevel2 = 2_200;
    public const int MaxL29MilitaryCharsGuardLevel3 = 1_200;
    public const int MaxL29DiplomacyOnlyCharsGuardLevel3 = 1_200;
    public const int MaxL29MilitaryCharsGuardLevel1 = MaxL29RostersChars;
    public const int MaxL29DiplomacyOnlyCharsGuardLevel1 = 3_200;

    /// <summary>
    /// v0.6.7 (C-C3): guard-level-aware [L2.9] military/diplomacy sub-budgets. Level 0 uses the natural caps
    /// (rosters 4,600 + diplomacy 4,000); Guard 2 uses 2,200 + 2,200; Guard 3 uses 1,200 + 1,200. The caller
    /// caps each chunk separately, so no chunk can consume the other's budget.
    /// </summary>
    public static (int Military, int Diplomacy) ResolveL29SubBudgets(int level) =>
        level >= 3 ? (MaxL29MilitaryCharsGuardLevel3, MaxL29DiplomacyOnlyCharsGuardLevel3)
        : level >= 2 ? (MaxL29MilitaryCharsGuardLevel2, MaxL29DiplomacyOnlyCharsGuardLevel2)
        : level >= 1 ? (MaxL29MilitaryCharsGuardLevel1, MaxL29DiplomacyOnlyCharsGuardLevel1)
        : (MaxL29RostersChars, MaxL29DiplomacyChars);

    /// <summary>
    /// v0.6.7 (C-C3): total [L2.9] layer cap that is guaranteed to hold BOTH independently capped chunks
    /// (+ the joining newline and each chunk's compaction-notice slack), so <c>CapOrderedSubsections</c>
    /// can never tail-truncate the diplomacy section.
    /// </summary>
    public static int ResolveL29CombinedCap(int level)
    {
        var (military, diplomacy) = ResolveL29SubBudgets(level);
        // Each capped chunk may append a =>90-char "compacted to the prompt budget" notice; the layer cap
        // must absorb both notices or the outer cap would trim the diplomacy tail after the chunks fit.
        const int compactionNoticeSlack = 140;
        return military + diplomacy + 2 + 2 * compactionNoticeSlack;
    }

    // =============================================================================================
    // P4: [L4] notebook
    // =============================================================================================

    public const int MaxL4TotalChars = 17_000;
    public const int MaxL42SectionChars = 1_300;
    public const int MaxPinsInPrompt = 16;
    public const int MaxPinChars = 160;
    public const int PinsIndexChars = 60;
    public const int MaxPinsInPromptGuardLevel2 = 8;
    public const int MaxChronicleInPrompt = 8;
    public const int MaxChronicleChars = 360;
    public const int ChronicleDigestEntries = 17;
    public const int ChronicleDigestChars = 90;
    public const int MaxChronicleInPromptGuardLevel1 = 4;
    public const int MaxPinsInPromptGuardLevel3 = 4;
    public const int MaxChronicleInPromptGuardLevel3 = 3;
    public const int MaxL4TotalCharsGuardLevel3 = 9_000;

    // =============================================================================================
    // Section measurement
    // =============================================================================================

    private static readonly (string Key, string Marker)[] PromptSectionMarkers =
    {
        ("L2.1", "## [L2.1]"),
        ("L2.2", "## [L2.2]"),
        ("L2.3", "## [L2.3]"),
        ("L2.4", "## [L2.4]"),
        ("L2.5", "## [L2.5]"),
        ("L2.6", "## [L2.6]"),
        ("L2.7", "## [L2.7]"),
        ("L2.8", "## [L2.8]"),
        ("L2.9", "## [L2.9]"),
        ("L3.1", "## [L3.1]"),
        ("L4", "## [L4]")
    };

    /// <summary>
    /// Measures the composed prompt into its synthetic [L1]..[L4] sections. Pure string analysis (no builder
    /// instrumentation), so the numbers always reflect exactly what the model receives. Deterministic.
    /// </summary>
    public static PromptSectionReport Measure(string prompt)
    {
        var report = new PromptSectionReport
        {
            TotalChars = prompt != null ? prompt.Length : 0,
            TotalEstimatedTokens = ManualRepository.EstimateTokens(prompt)
        };
        if (string.IsNullOrEmpty(prompt))
            return report;

        int previousStart = 0;
        string previousKey = "L1";
        foreach (var (key, marker) in PromptSectionMarkers)
        {
            int idx = prompt.IndexOf(marker, previousStart, StringComparison.Ordinal);
            if (idx < 0)
                continue;
            report.SectionChars[previousKey] = idx - previousStart;
            previousStart = idx;
            previousKey = key;
        }
        report.SectionChars[previousKey] = prompt.Length - previousStart;

        int l2Total = 0;
        for (int i = 1; i <= 9; i++)
        {
            if (report.SectionChars.TryGetValue($"L2.{i}", out int chars))
                l2Total += chars;
        }
        report.SectionChars["L2"] = l2Total;
        report.SectionChars.TryGetValue("L3.1", out int l3Chars);
        report.SectionChars["L3"] = l3Chars;
        report.SectionChars.TryGetValue("L4", out int l4Chars);
        report.SectionChars["L4"] = l4Chars;
        if (!report.SectionChars.ContainsKey("L1"))
            report.SectionChars["L1"] = 0;
        return report;
    }

    /// <summary>
    /// Fixed (deterministic) guard demotion narration for a rebuild level; also used by preview-prompt and
    /// tests/telemetry to explain why a prompt is smaller than its natural verbosity.
    /// </summary>
    public static List<string> DescribeGuardDemotions(int guardLevel)
    {
        var demotions = new List<string>();
        if (guardLevel <= 0)
            return demotions;
        demotions.Add("[L1] charter digest forced (5K) — full charter via read_manual(\"00_core_rules_charter\")");
        demotions.Add("[L2.4] construction queues capped to 5 rows/city; [L2.3] breakdowns Top-2+Other; [L2.6] enacted civic effects abbreviated; [L4] chronicle 4 full + digest");
        if (guardLevel >= 2)
        {
            demotions.Add("[L2.4] compact city blocks (built lists/workplaces/build menu folded to view_panel pointers); [L2.9] army rosters + trade offers summarized; [L2.5]/[L2.7]/[L2.8] menus summarized; [L2.2] notifications capped");
            demotions.Add("[L4] pins 8 full + index, chronicle 4 full + digest");
        }
        if (guardLevel >= 3)
        {
            demotions.Add("[L2.4] one line per city (header/pop/queue head/flags only); [L2.9] aggregate lines only; [L4] pins 4 + chronicle 3 full");
            demotions.Add("[L2.3]/[L2.6]/[L2.8] counts-only summaries");
        }
        return demotions;
    }

    /// <summary>
    /// Absolute last-resort deterministic trim to the hard acceptance line. Only used if every guard level
    /// still exceeds <see cref="TargetUserPromptChars"/> (not expected for supported public max-size views).
    /// Prefers trimming inside [L2.4] so the layer headers and [L3]/[L4] stay complete.
    /// </summary>
    public static string ApplyHardCeilingTrim(string prompt, PromptSectionReport report)
    {
        if (prompt.Length <= TargetUserPromptChars)
            return prompt;

        const string l24Marker = "## [L2.4]";
        const string l25Marker = "## [L2.5]";
        const string trimNotice = "\n\n- *[[L2.4] trimmed to the hard prompt budget — full city detail via `view_panel(tab=\"cities\")` / `map_city`]*\n";
        int l24Start = prompt.IndexOf(l24Marker, StringComparison.Ordinal);
        int l25Start = prompt.IndexOf(l25Marker, StringComparison.Ordinal);
        if (l24Start >= 0 && l25Start > l24Start)
        {
            int overflow = prompt.Length - TargetUserPromptChars;
            int sectionLen = l25Start - l24Start;
            int keep = Math.Max(0, sectionLen - overflow - trimNotice.Length);
            if (keep > 0)
            {
                // Cut at the last line boundary inside the section to preserve markdown structure.
                int cut = l24Start + keep;
                while (cut > l24Start && prompt[cut - 1] != '\n')
                    cut--;
                string trimmed = prompt[..cut] + trimNotice + prompt[(l24Start + sectionLen)..];
                report.TotalChars = trimmed.Length;
                report.TotalEstimatedTokens = ManualRepository.EstimateTokens(trimmed);
                return trimmed;
            }
        }

        // Fallback: deterministic line-boundary trim of the tail.
        const string tailNotice="\n\n- *[Prompt tail trimmed to the hard prompt budget. Review `view_panel` for omitted state, messages and notes.]*\n";
        int hardCut=TargetUserPromptChars-tailNotice.Length;
        while (hardCut>0 && prompt[hardCut-1]!='\n')hardCut--;
        string tailTrimmed = prompt[..Math.Max(0, hardCut)] + tailNotice;
        report.TotalChars = tailTrimmed.Length;
        report.TotalEstimatedTokens = ManualRepository.EstimateTokens(tailTrimmed);
        return tailTrimmed;
    }
}

/// <summary>
/// Deterministic prompt verbosity for the current guard level. Producers consume only these booleans/caps
/// (never time/random/state), so each rebuild is a pure function of the level and the human view.
/// </summary>
public sealed class PromptVerbosity
{
    public static readonly PromptVerbosity Full = new(0);

    public int Level { get; }

    private PromptVerbosity(int level) => Level = level;

    /// <summary>Creates the verbosity for a guard level (clamped to [0, MaxGuardLevel]).</summary>
    public static PromptVerbosity ForLevel(int level) =>
        level <= 0 ? Full : new PromptVerbosity(Math.Min(level, PromptBudget.MaxGuardLevel));

    /// <summary>Forces the [L1] charter digest regardless of the natural other-layer size.</summary>
    public bool ForceL1Digest => Level >= 1;

    /// <summary>Max full construction-queue rows rendered per city.</summary>
    public int MaxQueueRows => Level >= 3 ? 1 : (Level >= 2 ? 3 : (Level >= 1 ? 5 : PromptBudget.MaxQueueRowsInPrompt));

    /// <summary>Guard level 2+: folds built lists/workplaces/build menus into compact summaries.</summary>
    public bool CompactSettlements => Level >= 2;

    /// <summary>Guard level 3: one line per settlement (header/pop/queue head/flags/pointer only).</summary>
    public bool MinimalSettlements => Level >= 3;

    /// <summary>Guard level 1+: [L2.3] empire breakdowns are Top-2+Other only.</summary>
    public bool CompactEmpireBreakdowns => Level >= 1;

    /// <summary>Guard level 1+: enacted civic effect prose abbreviated.</summary>
    public bool CompactCivicEffects => Level >= 1;

    /// <summary>Guard level 2+: [L2.9] army rosters + trade offers summarized.</summary>
    public bool CompactL29 => Level >= 2;

    /// <summary>Guard level 3: [L2.9] aggregate lines only (no per-unit/per-offer rows).</summary>
    public bool MinimalL29 => Level >= 3;

    /// <summary>Guard level 2+: [L2.2] notifications capped to 3 lines.</summary>
    public bool CompactNotifications => Level >= 2;

    /// <summary>Guard level 2+: [L2.5] research menus summarized.</summary>
    public bool CompactL25 => Level >= 2;

    /// <summary>Guard level 2+: [L2.7] tenets summarized.</summary>
    public bool CompactL27 => Level >= 2;

    /// <summary>Guard level 2+: [L2.8] wonder rows/effects summarized.</summary>
    public bool CompactL28 => Level >= 2;

    /// <summary>Guard level 1+: [L4] chronicle keeps fewer full entries.</summary>
    public int MaxChronicleFullEntries =>
        Level >= 3 ? PromptBudget.MaxChronicleInPromptGuardLevel3
        : (Level >= 1 ? PromptBudget.MaxChronicleInPromptGuardLevel1 : PromptBudget.MaxChronicleInPrompt);

    /// <summary>Guard level 2+: [L4] pinned milestones keep fewer full entries.</summary>
    public int MaxPinsFullEntries =>
        Level >= 3 ? PromptBudget.MaxPinsInPromptGuardLevel3
        : (Level >= 2 ? PromptBudget.MaxPinsInPromptGuardLevel2 : PromptBudget.MaxPinsInPrompt);

    /// <summary>Guard level 1+: [L4] notebook sections truncated to a smaller cap.</summary>
    public int MaxL4SectionChars => Level >= 3 ? 400 : (Level >= 2 ? 900 : PromptBudget.MaxL42SectionChars);

    /// <summary>Guard level 3: [L4] total cap.</summary>
    public int MaxL4TotalChars => Level >= 3 ? PromptBudget.MaxL4TotalCharsGuardLevel3 : PromptBudget.MaxL4TotalChars;
}

/// <summary>Per-assembly diagnostics: total/section sizes, guard level, demotions and acceptance flags.</summary>
public sealed class PromptSectionReport
{
    public int TotalChars { get; set; }
    public int TotalEstimatedTokens { get; set; }

    /// <summary>0 = natural verbosity (P1-P12 caps applied); 1..MaxGuardLevel = section rebuilds.</summary>
    public int GuardLevel { get; set; }

    public List<string> GuardDemotions { get; } = new();

    /// <summary>Section key ("L1", "L2", "L2.1".."L2.9", "L3", "L3.1", "L4") to rendered char count.</summary>
    public Dictionary<string, int> SectionChars { get; } = new(StringComparer.Ordinal);

    /// <summary>Optional policy-supplied hard budget override (null keeps legacy 80K).</summary>
    public int? TargetUserPromptCharsOverride { get; set; }

    /// <summary>Optional policy-supplied soft budget override (null keeps legacy 78K).</summary>
    public int? SoftBudgetCharsOverride { get; set; }

    public int EffectiveTargetUserPromptChars => TargetUserPromptCharsOverride ?? PromptBudget.TargetUserPromptChars;

    public int EffectiveSoftBudgetChars => SoftBudgetCharsOverride ?? PromptBudget.SoftBudgetChars;

    public bool WithinTarget => TotalChars <= EffectiveTargetUserPromptChars;

    public bool WithinSoftBudget => TotalChars <= EffectiveSoftBudgetChars;

    public int GetSectionChars(string key) => SectionChars.TryGetValue(key, out int value) ? value : 0;

    /// <summary>Formats the per-section char table used by preview-prompt and the offline harness.</summary>
    public string FormatSectionTable()
    {
        var sb = new StringBuilder(512);
        foreach (string key in new[] { "L1", "L2", "L2.1", "L2.2", "L2.3", "L2.4", "L2.5", "L2.6", "L2.7", "L2.8", "L2.9", "L3", "L4" })
        {
            if (!SectionChars.ContainsKey(key)) continue;
            sb.Append("  ").Append(key.PadRight(5)).Append(GetSectionChars(key).ToString("N0").PadLeft(9)).AppendLine();
        }
        return sb.ToString().TrimEnd();
    }
}
