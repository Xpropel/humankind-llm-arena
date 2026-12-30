namespace HumankindArena.CliHost;

/// <summary>
/// Configurable prompt and continuation character budget policy.
/// Keeps <see cref="Legacy80K"/> byte-identical to existing <see cref="PromptBudget"/> constants
/// while enabling symmetric high-capacity budgets (e.g. 1M context window at 70% utilization).
/// </summary>
public sealed record PromptBudgetPolicy(
    int TargetUserPromptChars,
    int SoftBudgetChars,
    int L1FullModeMaxOtherChars,
    int MaxSettlementBlockChars,
    int MaxL24CharsNatural,
    int MaxL24CharsGuardLevel2,
    int MaxL24CharsGuardLevel3,
    int MaxL4SectionSoftChars,
    int MaxL4TotalChars,
    int MaxL4TotalCharsGuardLevel3,
    int ContinuationTriggerChars,
    int ContinuationReadOnlyTargetChars,
    int ContinuationHardBudgetChars,
    int ContinuationRecentToolOutputsKeptVerbatim,
    int ContinuationMinCompactableReadOnlyChars,
    bool IsHighCapacity)
{
    public static readonly PromptBudgetPolicy Legacy80K = new(
        TargetUserPromptChars: PromptBudget.TargetUserPromptChars,
        SoftBudgetChars: PromptBudget.SoftBudgetChars,
        L1FullModeMaxOtherChars: PromptBudget.L1FullModeMaxOtherChars,
        MaxSettlementBlockChars: PromptBudget.MaxSettlementBlockChars,
        MaxL24CharsNatural: PromptBudget.MaxL24CharsNatural,
        MaxL24CharsGuardLevel2: PromptBudget.MaxL24CharsGuardLevel2,
        MaxL24CharsGuardLevel3: PromptBudget.MaxL24CharsGuardLevel3,
        MaxL4SectionSoftChars: PromptBudget.MaxL42SectionChars,
        MaxL4TotalChars: PromptBudget.MaxL4TotalChars,
        MaxL4TotalCharsGuardLevel3: PromptBudget.MaxL4TotalCharsGuardLevel3,
        ContinuationTriggerChars: 64_000,
        ContinuationReadOnlyTargetChars: 60_000,
        ContinuationHardBudgetChars: 80_000,
        ContinuationRecentToolOutputsKeptVerbatim: 4,
        ContinuationMinCompactableReadOnlyChars: 600,
        IsHighCapacity: false);

    public const int DefaultOutputReserveTokens = 393_216;
    public const int DefaultSystemAndToolSchemaReserveTokens = 36_000;
    public const int MaxSafeHighCapacityInputTokens = 570_000;

    public static readonly PromptBudgetPolicy HighCapacity1M70 = new(
        TargetUserPromptChars: 420_000,
        SoftBudgetChars: 400_000,
        L1FullModeMaxOtherChars: 340_000,
        MaxSettlementBlockChars: 16_000,
        MaxL24CharsNatural: 220_000,
        MaxL24CharsGuardLevel2: 165_000,
        MaxL24CharsGuardLevel3: 110_000,
        MaxL4SectionSoftChars: 8_000,
        MaxL4TotalChars: 44_000,
        MaxL4TotalCharsGuardLevel3: 28_000,
        ContinuationTriggerChars: 900_000,
        ContinuationReadOnlyTargetChars: 820_000,
        ContinuationHardBudgetChars: 980_000,
        ContinuationRecentToolOutputsKeptVerbatim: 24,
        ContinuationMinCompactableReadOnlyChars: 8_000,
        IsHighCapacity: true);

    public static PromptBudgetPolicy FromContextWindow(int contextWindowTokens, double targetRatio, bool enabled) =>
        FromContextWindow(
            contextWindowTokens,
            targetRatio,
            enabled,
            DefaultOutputReserveTokens,
            DefaultSystemAndToolSchemaReserveTokens);

    public static int ComputeEffectiveInputTokens(
        int contextWindowTokens,
        double targetRatio,
        bool enabled,
        int outputReserveTokens,
        int systemAndToolSchemaReserveTokens)
    {
        if (!enabled || contextWindowTokens <= 0)
            return 0;

        double ratio = double.IsFinite(targetRatio)
            ? Math.Clamp(targetRatio, 0.10, 0.90)
            : 0.70;
        long reserve = Math.Max(0L, outputReserveTokens) + Math.Max(0L, systemAndToolSchemaReserveTokens);
        long availableAfterReserve = Math.Max(0L, contextWindowTokens - reserve);
        long byRatio = (long)Math.Floor(contextWindowTokens * ratio);
        return (int)Math.Min(byRatio, Math.Min(availableAfterReserve, MaxSafeHighCapacityInputTokens));
    }

    public static int ComputeDynamicEffectiveInputTokens(
        int contextWindowTokens,
        double targetRatio,
        bool enabled,
        int outputReserveTokens,
        int systemAndToolSchemaReserveTokens)
    {
        if (!enabled || contextWindowTokens <= 0)
            return 0;

        double ratio = double.IsFinite(targetRatio)
            ? Math.Clamp(targetRatio, 0.10, 0.90)
            : 0.70;
        long reserve = Math.Max(0L, outputReserveTokens) + Math.Max(0L, systemAndToolSchemaReserveTokens);
        long availableAfterReserve = Math.Max(0L, contextWindowTokens - reserve);
        long byRatio = (long)Math.Floor(contextWindowTokens * ratio);
        return (int)Math.Clamp(Math.Min(byRatio, availableAfterReserve), 0L, int.MaxValue);
    }

    public static PromptBudgetPolicy FromDynamicProfileBudget(
        int contextWindowTokens,
        double targetRatio,
        bool enabled,
        int outputReserveTokens,
        int systemAndToolSchemaReserveTokens)
    {
        if (!enabled || contextWindowTokens <= 0)
            return Legacy80K;

        long effectiveTokens = ComputeDynamicEffectiveInputTokens(
            contextWindowTokens,
            targetRatio,
            enabled,
            outputReserveTokens,
            systemAndToolSchemaReserveTokens);
        return FromExplicitEffectiveInputTokens(effectiveTokens);
    }

    public static PromptBudgetPolicy FromExplicitEffectiveInputTokens(long effectiveTokens)
    {
        if (effectiveTokens <= 32_000L)
            return Legacy80K;
        if (effectiveTokens == MaxSafeHighCapacityInputTokens)
            return HighCapacity1M70;
        if (effectiveTokens < MaxSafeHighCapacityInputTokens)
            return InterpolateHighCapacity(effectiveTokens);

        double factor = effectiveTokens / (double)MaxSafeHighCapacityInputTokens;
        static int Scale(int baseVal, double f) => (int)Math.Clamp(Math.Round(baseVal * f), 1.0, int.MaxValue);

        return new PromptBudgetPolicy(
            TargetUserPromptChars: Scale(HighCapacity1M70.TargetUserPromptChars, factor),
            SoftBudgetChars: Scale(HighCapacity1M70.SoftBudgetChars, factor),
            L1FullModeMaxOtherChars: Scale(HighCapacity1M70.L1FullModeMaxOtherChars, factor),
            MaxSettlementBlockChars: Scale(HighCapacity1M70.MaxSettlementBlockChars, factor),
            MaxL24CharsNatural: Scale(HighCapacity1M70.MaxL24CharsNatural, factor),
            MaxL24CharsGuardLevel2: Scale(HighCapacity1M70.MaxL24CharsGuardLevel2, factor),
            MaxL24CharsGuardLevel3: Scale(HighCapacity1M70.MaxL24CharsGuardLevel3, factor),
            MaxL4SectionSoftChars: Scale(HighCapacity1M70.MaxL4SectionSoftChars, factor),
            MaxL4TotalChars: Scale(HighCapacity1M70.MaxL4TotalChars, factor),
            MaxL4TotalCharsGuardLevel3: Scale(HighCapacity1M70.MaxL4TotalCharsGuardLevel3, factor),
            ContinuationTriggerChars: Scale(HighCapacity1M70.ContinuationTriggerChars, factor),
            ContinuationReadOnlyTargetChars: Scale(HighCapacity1M70.ContinuationReadOnlyTargetChars, factor),
            ContinuationHardBudgetChars: Scale(HighCapacity1M70.ContinuationHardBudgetChars, factor),
            ContinuationRecentToolOutputsKeptVerbatim: HighCapacity1M70.ContinuationRecentToolOutputsKeptVerbatim,
            ContinuationMinCompactableReadOnlyChars: HighCapacity1M70.ContinuationMinCompactableReadOnlyChars,
            IsHighCapacity: true);
    }

    public static PromptBudgetPolicy FromContextWindow(
        int contextWindowTokens,
        double targetRatio,
        bool enabled,
        int outputReserveTokens,
        int systemAndToolSchemaReserveTokens)
    {
        if (!enabled || contextWindowTokens <= 0)
            return Legacy80K;

        long effectiveTokens = ComputeEffectiveInputTokens(
            contextWindowTokens,
            targetRatio,
            enabled,
            outputReserveTokens,
            systemAndToolSchemaReserveTokens);
        if (effectiveTokens <= 32_000L)
            return Legacy80K;
        if (effectiveTokens >= MaxSafeHighCapacityInputTokens)
            return HighCapacity1M70;
        return InterpolateHighCapacity(effectiveTokens);
    }

    private static PromptBudgetPolicy InterpolateHighCapacity(long effectiveTokens)
    {
        double t = Math.Clamp((effectiveTokens - 32_000.0) / (MaxSafeHighCapacityInputTokens - 32_000.0), 0.0, 1.0);
        static int Lerp(int lo, int hi, double f) => lo + (int)Math.Round((hi - lo) * f);

        return new PromptBudgetPolicy(
            TargetUserPromptChars: Lerp(Legacy80K.TargetUserPromptChars, HighCapacity1M70.TargetUserPromptChars, t),
            SoftBudgetChars: Lerp(Legacy80K.SoftBudgetChars, HighCapacity1M70.SoftBudgetChars, t),
            L1FullModeMaxOtherChars: Lerp(Legacy80K.L1FullModeMaxOtherChars, HighCapacity1M70.L1FullModeMaxOtherChars, t),
            MaxSettlementBlockChars: Lerp(Legacy80K.MaxSettlementBlockChars, HighCapacity1M70.MaxSettlementBlockChars, t),
            MaxL24CharsNatural: Lerp(Legacy80K.MaxL24CharsNatural, HighCapacity1M70.MaxL24CharsNatural, t),
            MaxL24CharsGuardLevel2: Lerp(Legacy80K.MaxL24CharsGuardLevel2, HighCapacity1M70.MaxL24CharsGuardLevel2, t),
            MaxL24CharsGuardLevel3: Lerp(Legacy80K.MaxL24CharsGuardLevel3, HighCapacity1M70.MaxL24CharsGuardLevel3, t),
            MaxL4SectionSoftChars: Lerp(Legacy80K.MaxL4SectionSoftChars, HighCapacity1M70.MaxL4SectionSoftChars, t),
            MaxL4TotalChars: Lerp(Legacy80K.MaxL4TotalChars, HighCapacity1M70.MaxL4TotalChars, t),
            MaxL4TotalCharsGuardLevel3: Lerp(Legacy80K.MaxL4TotalCharsGuardLevel3, HighCapacity1M70.MaxL4TotalCharsGuardLevel3, t),
            ContinuationTriggerChars: Lerp(Legacy80K.ContinuationTriggerChars, HighCapacity1M70.ContinuationTriggerChars, t),
            ContinuationReadOnlyTargetChars: Lerp(Legacy80K.ContinuationReadOnlyTargetChars, HighCapacity1M70.ContinuationReadOnlyTargetChars, t),
            ContinuationHardBudgetChars: Lerp(Legacy80K.ContinuationHardBudgetChars, HighCapacity1M70.ContinuationHardBudgetChars, t),
            ContinuationRecentToolOutputsKeptVerbatim: Lerp(Legacy80K.ContinuationRecentToolOutputsKeptVerbatim, HighCapacity1M70.ContinuationRecentToolOutputsKeptVerbatim, t),
            ContinuationMinCompactableReadOnlyChars: Lerp(Legacy80K.ContinuationMinCompactableReadOnlyChars, HighCapacity1M70.ContinuationMinCompactableReadOnlyChars, t),
            IsHighCapacity: true);
    }

    public int ResolveL24Budget(int guardLevel) =>
        guardLevel >= 3 ? MaxL24CharsGuardLevel3
        : (guardLevel >= 2 ? MaxL24CharsGuardLevel2 : MaxL24CharsNatural);

    public int ResolveFairPerSettlementBlockCap(int guardLevel, int settlementCount, int headerChars, int reservedOmittedIndexChars = 0)
    {
        if (settlementCount <= 0)
            return MaxSettlementBlockChars;
        int sectionCap = ResolveL24Budget(guardLevel);
        int available = Math.Max(PromptBudget.MinFairPerSettlementChars,
            sectionCap - Math.Max(0, headerChars) - Math.Max(0, reservedOmittedIndexChars) - 240);
        int fairShare = available / settlementCount;
        return Math.Min(MaxSettlementBlockChars, Math.Max(PromptBudget.MinFairPerSettlementChars, fairShare));
    }

    public int ResolveL4SectionChars(int guardLevel)
    {
        if (!IsHighCapacity)
            return PromptVerbosity.ForLevel(guardLevel).MaxL4SectionChars;
        return guardLevel >= 3 ? Math.Max(400, MaxL4SectionSoftChars * 2 / 5)
            : (guardLevel >= 2 ? Math.Max(900, MaxL4SectionSoftChars * 7 / 10) : MaxL4SectionSoftChars);
    }

    public int ResolveL4TotalChars(int guardLevel) =>
        guardLevel >= 3 ? MaxL4TotalCharsGuardLevel3 : MaxL4TotalChars;

    private double HighCapacityScale =>
        !IsHighCapacity
            ? 0.0
            : Math.Clamp(
                (TargetUserPromptChars - Legacy80K.TargetUserPromptChars)
                / (double)(HighCapacity1M70.TargetUserPromptChars - Legacy80K.TargetUserPromptChars),
                0.0,
                1.0);

    private int ScaleInt(int legacy, int high) =>
        !IsHighCapacity ? legacy : legacy + (int)Math.Round((high - legacy) * HighCapacityScale);

    public (int MaxItems, int MaxChars) ResolveToolAvailabilityLimits() =>
        !IsHighCapacity
            ? (TurnPromptAssembler.ToolAvailabilityMaxItems, TurnPromptAssembler.ToolAvailabilityMaxChars)
            : (ScaleInt(TurnPromptAssembler.ToolAvailabilityMaxItems, 64),
               ScaleInt(TurnPromptAssembler.ToolAvailabilityMaxChars, 6_000));

    public (int Military, int Diplomacy) ResolveL29SubBudgets(int guardLevel)
    {
        if (!IsHighCapacity)
            return PromptBudget.ResolveL29SubBudgets(guardLevel);
        return guardLevel >= 3 ? (ScaleInt(1_200, 7_500), ScaleInt(1_200, 7_500))
            : guardLevel >= 2 ? (ScaleInt(2_200, 13_500), ScaleInt(2_200, 13_500))
            : guardLevel >= 1 ? (ScaleInt(4_600, 20_000), ScaleInt(3_200, 18_000))
            : (ScaleInt(4_600, 24_000), ScaleInt(4_000, 22_000));
    }

    public int ResolveL29CombinedCap(int guardLevel)
    {
        if (!IsHighCapacity)
            return PromptBudget.ResolveL29CombinedCap(guardLevel);
        var (military, diplomacy) = ResolveL29SubBudgets(guardLevel);
        const int compactionNoticeSlack = 140;
        return military + diplomacy + 2 + 2 * compactionNoticeSlack;
    }

    public int ResolveMaxResourceLedgerChars() =>
        ScaleInt(PromptBudget.MaxResourceLedgerChars, 6_000);

    public int ResolveMaxLegacyTraitsChars() =>
        ScaleInt(PromptBudget.MaxLegacyTraitsChars, 4_000);

    public int ResolveMaxEndGameEnabledShown() => ScaleInt(6, 32);
    public int ResolveMaxEndGameDisabledShown() => ScaleInt(8, 32);
    public int ResolveMaxCityAdminOpsShown() => ScaleInt(8, 32);
    public int ResolveMaxBuyTerritoryShown() => ScaleInt(6, 32);
    public int ResolveMaxTechLockedShown() => ScaleInt(4, 24);
    public int ResolveMaxTechUnlockShown() => ScaleInt(2, 16);
    public int ResolveMaxTechActionsPerNode() => ScaleInt(4, 16);
    public int ResolveMaxBattleTelemetry(int guardLevel) => guardLevel >= 2 ? ScaleInt(2, 8) : ScaleInt(6, 24);
    public int ResolveMaxSiegeTelemetry(int guardLevel) => guardLevel >= 2 ? ScaleInt(2, 8) : ScaleInt(4, 20);
    public int ResolveMaxNotifications(int guardLevel) => guardLevel >= 2 ? ScaleInt(3, 12) : ScaleInt(10, 40);
    public int ResolveMaxCultureOptions(int guardLevel) =>
        guardLevel >= 2 ? ScaleInt(3, 10) : (guardLevel >= 1 ? ScaleInt(4, 14) : ScaleInt(6, 24));
    public int ResolveMaxForeignArmiesShown() => ScaleInt(12, 48);
    public int ResolveMaxUnclaimedTerritoriesShown(int guardLevel) => guardLevel >= 2 ? ScaleInt(4, 16) : ScaleInt(8, 32);
    public int ResolveMaxTradeUnboughtShown() => ScaleInt(8, 32);
    public int ResolveMaxPendingCivicLines(int guardLevel) =>
        guardLevel >= 2 ? ScaleInt(PromptBudget.MaxPendingCivicLines, 16) : ScaleInt(12, 48);
    public int ResolveMaxCompletedTechsShown(int guardLevel) => guardLevel >= 2 ? ScaleInt(6, 24) : ScaleInt(12, 64);
    public int ResolveMaxDepositPreviewShown(bool compactMultiCity) =>
        compactMultiCity ? ScaleInt(3, 12) : ScaleInt(6, 24);

    public (int MaxFull, int MaxChars) ResolveL4PinsLimits(int guardLevel)
    {
        if (!IsHighCapacity)
            return (PromptVerbosity.ForLevel(guardLevel).MaxPinsFullEntries, PromptBudget.MaxPinChars);
        return guardLevel >= 3 ? (ScaleInt(4, 16), ScaleInt(160, 240))
            : guardLevel >= 2 ? (ScaleInt(8, 28), ScaleInt(160, 280))
            : (ScaleInt(16, 40), ScaleInt(160, 320));
    }

    public (int MaxFull, int MaxChars) ResolveL4ChronicleLimits(int guardLevel)
    {
        if (!IsHighCapacity)
            return (PromptVerbosity.ForLevel(guardLevel).MaxChronicleFullEntries, PromptBudget.MaxChronicleChars);
        return guardLevel >= 3 ? (ScaleInt(3, 10), ScaleInt(360, 480))
            : guardLevel >= 1 ? (ScaleInt(4, 16), ScaleInt(360, 600))
            : (ScaleInt(8, 25), ScaleInt(360, 640));
    }

    public (int Districts, int Infras, int Units, int Projects) ResolveCompactBuildMenuLimits() =>
        (ScaleInt(5, 24), ScaleInt(4, 24), ScaleInt(3, 16), ScaleInt(3, 16));

    public int ResolveMaxBuildMenuCharsPerCity() =>
        ScaleInt(PromptBudget.MaxBuildMenuCharsPerCity, 3_500);

    public int ResolveMaxMinorFactionsShown(int guardLevel, int totalCount) =>
        !IsHighCapacity
            ? (guardLevel >= 2 ? 5 : totalCount)
            : (guardLevel >= 2 ? ScaleInt(5, 24) : totalCount);

    public (int MaxBought, int MaxUnbought) ResolveTradeOfferSummaryLimits(bool compact) =>
        compact
            ? (ScaleInt(8, 24), ScaleInt(4, 16))
            : (ScaleInt(4, 24), ScaleInt(8, 32));

    public int ResolveMaxForeignUnitsShown(bool compact) =>
        compact ? ScaleInt(2, 8) : ScaleInt(5, 16);

    public (int L22, int L23, int L25, int L26, int L27, int L28) ResolveL2SubSectionCaps(int guardLevel) =>
        (guardLevel >= 2 ? ScaleInt(600, 4_000) : ScaleInt(PromptBudget.MaxL22Chars, 12_000),
         guardLevel >= 3 ? ScaleInt(3_000, 12_000) : (guardLevel >= 2 ? ScaleInt(4_200, 18_000) : ScaleInt(PromptBudget.MaxL23Chars, 28_000)),
         guardLevel >= 2 ? ScaleInt(1_200, 6_000) : ScaleInt(PromptBudget.MaxL25Chars, 16_000),
         guardLevel >= 3 ? ScaleInt(2_200, 10_000) : (guardLevel >= 2 ? ScaleInt(3_600, 16_000) : ScaleInt(PromptBudget.MaxL26Chars, 28_000)),
         guardLevel >= 2 ? ScaleInt(1_000, 4_000) : ScaleInt(PromptBudget.MaxL27Chars, 12_000),
         guardLevel >= 3 ? ScaleInt(1_000, 6_000) : (guardLevel >= 2 ? ScaleInt(1_800, 10_000) : ScaleInt(PromptBudget.MaxL28Chars, 20_000)));

    public string ApplyHardCeilingTrim(string prompt, PromptSectionReport report)
    {
        if (!IsHighCapacity)
            return PromptBudget.ApplyHardCeilingTrim(prompt, report);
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
                int cut = l24Start + keep;
                while (cut > l24Start && prompt[cut - 1] != '\n')
                    cut--;
                string trimmed = prompt[..cut] + trimNotice + prompt[(l24Start + sectionLen)..];
                report.TotalChars = trimmed.Length;
                report.TotalEstimatedTokens = ManualRepository.EstimateTokens(trimmed);
                return trimmed;
            }
        }

        const string tailNotice = "\n\n- *[Prompt tail trimmed to the hard prompt budget. Review `view_panel` for omitted state, messages and notes.]*\n";
        int hardCut = Math.Max(0, TargetUserPromptChars - tailNotice.Length);
        while (hardCut > 0 && prompt[hardCut - 1] != '\n')
            hardCut--;
        string tailTrimmed = prompt[..Math.Max(0, hardCut)] + tailNotice;
        report.TotalChars = tailTrimmed.Length;
        report.TotalEstimatedTokens = ManualRepository.EstimateTokens(tailTrimmed);
        return tailTrimmed;
    }
}
