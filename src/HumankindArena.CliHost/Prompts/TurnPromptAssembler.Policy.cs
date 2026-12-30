using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class TurnPromptAssembler
{
    /// <summary>
    /// Policy-aware overload of <see cref="AssembleWithReport"/>. When <paramref name="policy"/> is null or
    /// <see cref="PromptBudgetPolicy.Legacy80K"/> (non-high-capacity), delegates directly to the legacy 80K path
    /// so existing prompt assembly remains byte-identical.
    /// </summary>
    public static (string PromptMarkdown, PromptTokenBreakdownDto Breakdown, PromptSectionReport Report) AssembleWithReport(
        EmpireCompleteHumanView view,
        ManualRepository manualRepo,
        PromptBudgetPolicy policy,
        IReadOnlyList<string>? previousTurnRejections = null,
        string? runDirectory = null,
        int matchMaxTurns = 0,
        IReadOnlyDictionary<int, (int EraStarsCount, int EraStarsRequired)>? publicFameEraStars = null,
        string? endGameConditions = null,
        IReadOnlyDictionary<string, string>? excludedTools = null) =>
        AssembleWithReport(view, manualRepo, policy, previousTurnRejections, runDirectory, matchMaxTurns,
            publicFameEraStars, endGameConditions, excludedTools, normalOpening: false);

    // Existing callers and non-opening prompts retain their original limits.
    public static (string PromptMarkdown, PromptTokenBreakdownDto Breakdown, PromptSectionReport Report) AssembleWithReport(
        EmpireCompleteHumanView view,
        ManualRepository manualRepo,
        PromptBudgetPolicy policy,
        IReadOnlyList<string>? previousTurnRejections,
        string? runDirectory,
        int matchMaxTurns,
        IReadOnlyDictionary<int, (int EraStarsCount, int EraStarsRequired)>? publicFameEraStars,
        string? endGameConditions,
        IReadOnlyDictionary<string, string>? excludedTools,
        bool normalOpening)
        => AssembleWithNoteWindow(view, manualRepo, policy, previousTurnRejections, runDirectory,
            matchMaxTurns, publicFameEraStars, endGameConditions, excludedTools, normalOpening, null);

    public static (string PromptMarkdown, PromptTokenBreakdownDto Breakdown, PromptSectionReport Report) AssembleWithNoteWindow(
        EmpireCompleteHumanView view,
        ManualRepository manualRepo,
        PromptBudgetPolicy policy,
        IReadOnlyList<string>? previousTurnRejections,
        string? runDirectory,
        int matchMaxTurns,
        IReadOnlyDictionary<int, (int EraStarsCount, int EraStarsRequired)>? publicFameEraStars,
        string? endGameConditions,
        IReadOnlyDictionary<string, string>? excludedTools,
        bool normalOpening, ThreeFragmentOpening? noteWindow)
    {
        var effectivePolicy = policy ?? PromptBudgetPolicy.Legacy80K;
        if (!effectivePolicy.IsHighCapacity)
        {
            return AssembleWithReport(
                view, manualRepo, previousTurnRejections, runDirectory, matchMaxTurns,
                publicFameEraStars, endGameConditions, excludedTools);
        }

        var notebook = EmpireStrategicMemoryStore.LoadOrSeed(runDirectory, view);

        string prompt = string.Empty;
        string l1 = string.Empty, l2 = string.Empty, l3 = string.Empty, l4 = string.Empty;
        PromptSectionReport? report = null;
        bool charterDigestUsed = false;

        for (int guardLevel = 0; guardLevel <= PromptBudget.MaxGuardLevel; guardLevel++)
        {
            var verbosity = PromptVerbosity.ForLevel(guardLevel);
            HudDetailPlan? detailPlan = guardLevel==0 ? new(normalOpening) : null;
            l2 = BuildLayer2ComprehensiveHudState(
                view, previousTurnRejections, matchMaxTurns, publicFameEraStars, endGameConditions,
                excludedTools, verbosity, effectivePolicy, detailPlan);
            l4 = StrategicNotebookPromptRenderer.RenderForPrompt(notebook, verbosity, effectivePolicy);
            l4 = CapTextAtLineBoundary(l4, effectivePolicy.ResolveL4TotalChars(guardLevel),
                "view_panel(tab=\"notes\") for the full notebook");

            // Symmetric across all seats on the same turn: high-capacity mode keeps the full charter at guard 0
            // and only switches to the 5K digest if a prompt overflows SoftBudgetChars.
            bool useL1Digest = guardLevel > 0;
            charterDigestUsed = useL1Digest;
            l1 = BuildLayer1Charter(manualRepo, useL1Digest);

            int framing = 3 * 3 + 13 * Environment.NewLine.Length;
            l3 = BuildLayer3DiplomacyMessages(
                view,
                effectivePolicy.SoftBudgetChars - l1.Length - l2.Length - l4.Length - framing,
                highCapacity: effectivePolicy.IsHighCapacity);

            long room=(long)Math.Min(effectivePolicy.SoftBudgetChars,effectivePolicy.TargetUserPromptChars)
                - l1.Length - l2.Length - l3.Length - l4.Length - framing;
            l2=FillQueueTails(l2,detailPlan?.Queue,room);
            l4 = StrategicNotebookPromptRenderer.FillPreviousChronicle(notebook, view, effectivePolicy,
                normalOpening && !string.IsNullOrWhiteSpace(runDirectory), guardLevel, l4,
                (long)l1.Length + l2.Length + l3.Length + framing);
            noteWindow?.Prepare(notebook, view, effectivePolicy,
                normalOpening && !string.IsNullOrWhiteSpace(runDirectory), guardLevel, l4,
                (long)l1.Length + l2.Length + l3.Length + framing);
            if(detailPlan?.RouteRows is {Count:>0})
            {
                long safeRoom=(long)Math.Min(effectivePolicy.SoftBudgetChars,effectivePolicy.TargetUserPromptChars)
                    - l1.Length - l2.Length - l3.Length - l4.Length - framing;
                l2=detailPlan.FinishAfterNotes(l2,safeRoom,noteWindow);
            }
            var full = new StringBuilder(l1.Length + l2.Length + l3.Length + l4.Length + 128);
            full.AppendLine(l1);
            full.AppendLine();
            full.AppendLine("---");
            full.AppendLine();
            full.AppendLine(l2);
            full.AppendLine();
            full.AppendLine("---");
            full.AppendLine();
            full.AppendLine(l3);
            full.AppendLine();
            full.AppendLine("---");
            full.AppendLine();
            full.AppendLine(l4);
            prompt = full.ToString();

            report = PromptBudget.Measure(prompt);
            report.TargetUserPromptCharsOverride = effectivePolicy.TargetUserPromptChars;
            report.SoftBudgetCharsOverride = effectivePolicy.SoftBudgetChars;
            report.GuardLevel = guardLevel;
            if (guardLevel > 0)
                report.GuardDemotions.AddRange(PromptBudget.DescribeGuardDemotions(guardLevel));
            if (report.TotalChars <= effectivePolicy.SoftBudgetChars)
                break;
        }

        report ??= PromptBudget.Measure(prompt);
        report.TargetUserPromptCharsOverride = effectivePolicy.TargetUserPromptChars;
        report.SoftBudgetCharsOverride = effectivePolicy.SoftBudgetChars;
        if (report.TotalChars > effectivePolicy.TargetUserPromptChars)
            prompt = effectivePolicy.ApplyHardCeilingTrim(prompt, report);

        var breakdown = new PromptTokenBreakdownDto
        {
            EmpireIndex = view.Meta.EmpireIndex,
            Turn = view.Meta.Turn,
            Layer1CharterTokens = ManualRepository.EstimateTokens(l1),
            Layer2StateAndFeedTokens = ManualRepository.EstimateTokens(l2),
            Layer3DiplomacyAndNotesTokens = ManualRepository.EstimateTokens(l3),
            Layer4MemoryAndActionsTokens = ManualRepository.EstimateTokens(l4),
            TotalChars = prompt.Length,
            TotalEstimatedTokens = ManualRepository.EstimateTokens(prompt),
            RecommendedTier2Topics = DetermineContextualManualTopics(view, charterDigestUsed)
        };
        return (prompt, breakdown, report);
    }
}
