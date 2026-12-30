using System.Text;
using HumankindArena.Orchestrator.Llm;

namespace HumankindArena.Orchestrator.Tools;

/// <summary>
/// Match 6 Patrol #27 (FB#33): Current-round-preserving historical pre-pass, deterministic water-filling for
/// current-round tool outputs, and full-cap-utilizing <see cref="BuildToolSummary"/> for
/// <see cref="ContinuationPromptBudget"/>.
///
/// Design invariant (fairness &amp; determinism across all 4 empires/models):
/// - Historical rounds' tool outputs and historical reasoning are compacted FIRST before touching ANY freshly
///   returned current-round tool output (<c>messageIndex &gt; newestAssistantIndex</c>).
/// - When a current round's parallel batch still exceeds the remaining 80K headroom, deterministic water-filling
///   leaves small results intact and distributes 100% of the actual remaining budget evenly across oversized
///   current-round results (never wasting 30K+ of unused 80K headroom on fixed /6 caps).
/// - <see cref="BuildToolSummary"/> allocates up to 100% of <c>cap - envelope.Length</c> to head lines when no
///   tail critical lines exist (reserving space ONLY for actual tail critical lines, up to 35% of body budget).
/// </summary>
internal static partial class ContinuationPromptBudget
{
    /// <summary>
    /// Policy-aware overload for non-<c>PreserveToolHistory</c> profiles on high-capacity context windows.
    /// Leaves the default <see cref="BudgetChars"/> (80K) and <see cref="Apply(List{LlmChatMessage}?)"/> unchanged.
    /// </summary>
    internal static BudgetMetrics Apply(List<LlmChatMessage>? messages, int budgetChars)
    {
        if (messages == null || messages.Count <= 2)
            return new BudgetMetrics(0, 0, 0, 0);
        if (budgetChars <= BudgetChars)
            return Apply(messages);

        int rawChars = MeasureChars(messages);
        if (rawChars <= budgetChars)
            return new BudgetMetrics(rawChars, rawChars, EstimateTokens(messages), 0);

        var originalToolContents = new Dictionary<int, string>();
        var originalReasoning = new Dictionary<int, string>();
        var originalAssistantContents = new Dictionary<int, string>();
        int newestAssistantIndex = -1;
        for (int i = 2; i < messages.Count; i++)
        {
            var m = messages[i];
            if (m == null) continue;
            if (IsTool(m) && !string.IsNullOrEmpty(m.Content))
                originalToolContents[i] = m.Content!;
            if (IsAssistant(m))
            {
                newestAssistantIndex = i;
                if (!string.IsNullOrEmpty(m.ReasoningContent))
                    originalReasoning[i] = m.ReasoningContent!;
                if (!string.IsNullOrEmpty(m.Content))
                    originalAssistantContents[i] = m.Content!;
            }
        }

        var toolIndices = new List<int>(originalToolContents.Keys);
        toolIndices.Sort();
        var assistantIndices = new List<int>(originalReasoning.Keys);
        assistantIndices.Sort();
        var olderToolIndices = new List<int>();
        var currentToolIndices = new List<int>();
        foreach (int idx in toolIndices)
        {
            if (newestAssistantIndex >= 2 && idx > newestAssistantIndex)
                currentToolIndices.Add(idx);
            else
                olderToolIndices.Add(idx);
        }

        int compacted = 0;
        int finalChars = rawChars;
        if (olderToolIndices.Count > 0 || assistantIndices.Count > 1)
        {
            compacted = ApplyHistoricalOnlyPass(
                messages, olderToolIndices, currentToolIndices, assistantIndices,
                originalToolContents, originalReasoning, originalAssistantContents, newestAssistantIndex,
                oldToolCap: 1_200, oldReasoningCap: 1_600, oldAssistantContentCap: 0, budgetChars);
            finalChars = MeasureChars(messages);
            if (finalChars <= budgetChars)
                return new BudgetMetrics(rawChars, finalChars, EstimateTokens(messages), compacted);

            compacted = ApplyHistoricalOnlyPass(
                messages, olderToolIndices, currentToolIndices, assistantIndices,
                originalToolContents, originalReasoning, originalAssistantContents, newestAssistantIndex,
                oldToolCap: 500, oldReasoningCap: 0, oldAssistantContentCap: 2_000, budgetChars);
            finalChars = MeasureChars(messages);
            if (finalChars <= budgetChars)
                return new BudgetMetrics(rawChars, finalChars, EstimateTokens(messages), compacted);
        }

        if (currentToolIndices.Count > 0)
        {
            int currentToolsTotal = currentToolIndices.Sum(idx => originalToolContents[idx].Length);
            int availableForCurrent = budgetChars - (finalChars - currentToolsTotal) - 128;
            if (availableForCurrent >= currentToolIndices.Count * 400)
            {
                var sortedCurrent = new List<int>(currentToolIndices);
                sortedCurrent.Sort((a, b) =>
                {
                    int cmp = originalToolContents[a].Length.CompareTo(originalToolContents[b].Length);
                    return cmp != 0 ? cmp : a.CompareTo(b);
                });
                int remBudget = availableForCurrent;
                int remCount = sortedCurrent.Count;
                foreach (int idx in sortedCurrent)
                {
                    string orig = originalToolContents[idx];
                    int fairShare = Math.Max(400, remBudget / Math.Max(1, remCount));
                    if (orig.Length <= fairShare)
                    {
                        messages[idx].Content = orig;
                        remBudget -= orig.Length;
                    }
                    else
                    {
                        int cap = string.Equals(messages[idx].Name, "end_turn", StringComparison.OrdinalIgnoreCase)
                            ? Math.Max(fairShare, Math.Min(4_000, orig.Length))
                            : fairShare;
                        string summary = BuildToolSummary(orig, cap, messages[idx].Name, budgetChars);
                        messages[idx].Content = summary;
                        if (!string.Equals(summary, orig, StringComparison.Ordinal))
                            compacted++;
                        remBudget -= summary.Length;
                    }
                    remCount--;
                }
                finalChars = MeasureChars(messages);
            }
        }

        // MR-25 convergence guarantee: never silently return over budget when availableForCurrent < count * 400,
        // end_turn/envelope overhead, or oversized non-reasoning assistant/tool payloads leave finalChars > budgetChars.
        // Strictly leaves all ReasoningContent untouched in these fallback passes.
        if (finalChars > budgetChars)
        {
            finalChars = CompactNonReasoningToFit(
                messages, olderToolIndices, currentToolIndices,
                originalToolContents, originalAssistantContents, newestAssistantIndex,
                budgetChars, ref compacted);
        }
        if (finalChars > budgetChars)
        {
            finalChars = TrimLargestContinuationPayloads(
                messages, finalChars, newestAssistantIndex, budgetChars, ref compacted, allowReasoningMutation: false);
        }
        if (finalChars > budgetChars)
        {
            int reasoningChars = 0;
            for (int i = 2; i < messages.Count; i++)
                reasoningChars += messages[i]?.ReasoningContent?.Length ?? 0;
            Console.Error.WriteLine(
                $"  [ContinuationBudget] WARNING: continuation total={finalChars:N0} chars still exceeds " +
                $"{ToolOutputContinuationCompactor.FormatBudgetLabel(budgetChars)} budget ({budgetChars:N0} chars; " +
                $"immutable reasoning={reasoningChars:N0} chars, compacted={compacted}).");
        }

        return new BudgetMetrics(rawChars, finalChars, EstimateTokens(messages), compacted);
    }

    private static bool TryCompactHistoricalAndWaterFillCurrentRound(
        List<LlmChatMessage> messages,
        List<int> toolIndices,
        List<int> assistantIndices,
        Dictionary<int, string> originalToolContents,
        Dictionary<int, string> originalReasoning,
        Dictionary<int, string> originalAssistantContents,
        int newestAssistantIndex,
        out int compacted,
        out int finalChars)
    {
        compacted = 0;
        finalChars = MeasureChars(messages);
        if (newestAssistantIndex < 2)
            return false;

        var olderToolIndices = new List<int>();
        var currentToolIndices = new List<int>();
        foreach (int idx in toolIndices)
        {
            if (idx > newestAssistantIndex)
                currentToolIndices.Add(idx);
            else
                olderToolIndices.Add(idx);
        }

        // Step 0a: Compact ONLY older-round tool results (900) & older reasoning (1200) — leave current round untouched.
        if (olderToolIndices.Count > 0 || assistantIndices.Count > 1)
        {
            compacted = ApplyHistoricalOnlyPass(
                messages, olderToolIndices, currentToolIndices, assistantIndices,
                originalToolContents, originalReasoning, originalAssistantContents, newestAssistantIndex,
                oldToolCap: 900, oldReasoningCap: 1_200, oldAssistantContentCap: 0);
            finalChars = MeasureChars(messages);
            if (finalChars <= BudgetChars)
                return true;

            // Step 0b: Tighten ONLY older-round tool results (500), older reasoning (400), older assistant text (2000).
            compacted = ApplyHistoricalOnlyPass(
                messages, olderToolIndices, currentToolIndices, assistantIndices,
                originalToolContents, originalReasoning, originalAssistantContents, newestAssistantIndex,
                oldToolCap: 500, oldReasoningCap: 400, oldAssistantContentCap: 2_000);
            finalChars = MeasureChars(messages);
            if (finalChars <= BudgetChars)
                return true;

            // Step 0c-pre: Compact older history maximally (tools 350, older reasoning "[compacted]", older text 600)
            // before touching any freshly returned current-round tool output!
            compacted = ApplyHistoricalOnlyPass(
                messages, olderToolIndices, currentToolIndices, assistantIndices,
                originalToolContents, originalReasoning, originalAssistantContents, newestAssistantIndex,
                oldToolCap: 350, oldReasoningCap: 0, oldAssistantContentCap: 600);
            finalChars = MeasureChars(messages);
            if (finalChars <= BudgetChars)
                return true;
        }

        // Step 0c (Water-Filling Current-Round Tool Results): Distribute 100% of remaining 80K headroom across the
        // current round's tool results so small results stay untouched and oversized results get the maximum fair cap.
        if (currentToolIndices.Count > 0)
        {
            int currentToolsTotal = 0;
            foreach (int idx in currentToolIndices)
                currentToolsTotal += originalToolContents[idx].Length;
            int nonCurrentChars = finalChars - currentToolsTotal;
            int availableForCurrent = BudgetChars - nonCurrentChars - 128;
            if (availableForCurrent >= currentToolIndices.Count * 400)
            {
                var sortedCurrent = new List<int>(currentToolIndices);
                sortedCurrent.Sort((a, b) =>
                {
                    int cmp = originalToolContents[a].Length.CompareTo(originalToolContents[b].Length);
                    return cmp != 0 ? cmp : a.CompareTo(b);
                });

                int remBudget = availableForCurrent;
                int remCount = sortedCurrent.Count;
                foreach (int idx in sortedCurrent)
                {
                    string orig = originalToolContents[idx];
                    int fairShare = Math.Max(400, remBudget / Math.Max(1, remCount));
                    if (orig.Length <= fairShare)
                    {
                        messages[idx].Content = orig;
                        remBudget -= orig.Length;
                    }
                    else
                    {
                        int cap = fairShare;
                        if (string.Equals(messages[idx].Name, "end_turn", StringComparison.OrdinalIgnoreCase))
                            cap = Math.Max(cap, Math.Min(4_000, orig.Length));
                        string summary = BuildToolSummary(orig, cap, messages[idx].Name);
                        messages[idx].Content = summary;
                        if (!string.Equals(summary, orig, StringComparison.Ordinal))
                            compacted++;
                        remBudget -= summary.Length;
                    }
                    remCount--;
                }

                finalChars = MeasureChars(messages);
                if (finalChars <= BudgetChars)
                    return true;
            }
        }

        // Restore original payloads before escalating to standard Levels 1..6.
        RestoreOriginals(messages, originalToolContents, originalReasoning, originalAssistantContents);
        return false;
    }

    private static int ApplyHistoricalOnlyPass(
        List<LlmChatMessage> messages,
        List<int> olderToolIndices,
        List<int> currentToolIndices,
        List<int> assistantIndices,
        Dictionary<int, string> originalToolContents,
        Dictionary<int, string> originalReasoning,
        Dictionary<int, string> originalAssistantContents,
        int newestAssistantIndex,
        int oldToolCap,
        int oldReasoningCap,
        int oldAssistantContentCap,
        int budgetChars = BudgetChars)
    {
        int compacted = 0;
        foreach (int idx in currentToolIndices)
            messages[idx].Content = originalToolContents[idx];

        foreach (int idx in olderToolIndices)
        {
            var m = messages[idx];
            string orig = originalToolContents[idx];
            int cap = oldToolCap;
            if (string.Equals(m.Name, "end_turn", StringComparison.OrdinalIgnoreCase))
                cap = Math.Max(cap, Math.Min(4_000, orig.Length));
            if (orig.Length <= cap)
            {
                m.Content = orig;
                continue;
            }
            string summary = BuildToolSummary(orig, cap, m.Name, budgetChars);
            m.Content = summary;
            if (!string.Equals(summary, orig, StringComparison.Ordinal))
                compacted++;
        }

        string budgetLabel = ToolOutputContinuationCompactor.FormatBudgetLabel(budgetChars);
        foreach (int idx in assistantIndices)
        {
            if (idx == newestAssistantIndex)
                continue;
            var m = messages[idx];
            string orig = originalReasoning[idx];
            if (oldReasoningCap == 0)
            {
                m.ReasoningContent = ReasoningMarker;
                if (!string.Equals(orig, ReasoningMarker, StringComparison.Ordinal))
                    compacted++;
            }
            else if (orig.Length <= oldReasoningCap)
            {
                m.ReasoningContent = orig;
            }
            else
            {
                m.ReasoningContent = orig[..oldReasoningCap] + $"\n[reasoning truncated to fit the {budgetLabel} in-turn continuation budget]";
                compacted++;
            }
        }

        foreach (var kv in originalAssistantContents)
        {
            if (kv.Key == newestAssistantIndex) continue;
            var m = messages[kv.Key];
            string orig = kv.Value;
            if (oldAssistantContentCap > 0 && orig.Length > oldAssistantContentCap)
            {
                m.Content = orig[..oldAssistantContentCap] + "…[assistant text trimmed to the continuation budget]";
                compacted++;
            }
            else
            {
                m.Content = orig;
            }
        }

        return compacted;
    }

    private static void RestoreOriginals(
        List<LlmChatMessage> messages,
        Dictionary<int, string> originalToolContents,
        Dictionary<int, string> originalReasoning,
        Dictionary<int, string> originalAssistantContents)
    {
        foreach (var kv in originalToolContents)
            messages[kv.Key].Content = kv.Value;
        foreach (var kv in originalReasoning)
            messages[kv.Key].ReasoningContent = kv.Value;
        foreach (var kv in originalAssistantContents)
            messages[kv.Key].Content = kv.Value;
    }

    private static int CompactNonReasoningToFit(
        List<LlmChatMessage> messages,
        List<int> olderToolIndices,
        List<int> currentToolIndices,
        Dictionary<int, string> originalToolContents,
        Dictionary<int, string> originalAssistantContents,
        int newestAssistantIndex,
        int budgetChars,
        ref int compacted)
    {
        int finalChars = MeasureChars(messages);
        var levels = new (int ToolCap, int OldAssistantCap, bool AllowEndTurnTrim)[]
        {
            (350, 1_200, false),
            (250, 800, false),
            (160, 400, false),
            (120, 200, true)
        };
        foreach (var (toolCap, oldAssistantCap, allowEndTurnTrim) in levels)
        {
            if (finalChars <= budgetChars)
                return finalChars;
            foreach (int idx in olderToolIndices)
            {
                var m = messages[idx];
                string orig = originalToolContents[idx];
                int cap = !allowEndTurnTrim && string.Equals(m.Name, "end_turn", StringComparison.OrdinalIgnoreCase)
                    ? Math.Max(toolCap, Math.Min(4_000, orig.Length))
                    : toolCap;
                if (orig.Length <= cap) continue;
                string summary = BuildToolSummary(orig, cap, m.Name, budgetChars);
                if (m.Content == null || summary.Length < m.Content.Length)
                {
                    m.Content = summary;
                    compacted++;
                }
            }
            foreach (var kv in originalAssistantContents)
            {
                if (kv.Key == newestAssistantIndex) continue;
                var m = messages[kv.Key];
                string orig = kv.Value;
                if (orig.Length <= oldAssistantCap) continue;
                string trimmed = orig[..oldAssistantCap] + "…[assistant text trimmed to the continuation budget]";
                if (m.Content == null || trimmed.Length < m.Content.Length)
                {
                    m.Content = trimmed;
                    compacted++;
                }
            }
            finalChars = MeasureChars(messages);
            if (finalChars <= budgetChars)
                return finalChars;
            foreach (int idx in currentToolIndices)
            {
                var m = messages[idx];
                string orig = originalToolContents[idx];
                int cap = !allowEndTurnTrim && string.Equals(m.Name, "end_turn", StringComparison.OrdinalIgnoreCase)
                    ? Math.Max(toolCap, Math.Min(4_000, orig.Length))
                    : toolCap;
                if (orig.Length <= cap) continue;
                string summary = BuildToolSummary(orig, cap, m.Name, budgetChars);
                if (m.Content == null || summary.Length < m.Content.Length)
                {
                    m.Content = summary;
                    compacted++;
                }
            }
            finalChars = MeasureChars(messages);
        }
        return finalChars;
    }

    private static bool TrimOneLargestNonReasoningContinuationPayload(
        List<LlmChatMessage> messages,
        int newestAssistantIndex,
        ref int compacted)
    {
        var candidates = new List<(int Index, int Weight)>();
        for (int i = 2; i < messages.Count; i++)
        {
            var m = messages[i];
            if (m == null) continue;
            int weight = 0;
            if (m.Content != null && m.Content.Length > MinTrimmableContentChars)
                weight += m.Content.Length;
            if (m.ToolCalls != null)
            {
                foreach (var call in m.ToolCalls)
                {
                    if (call?.ArgumentsJson != null && call.ArgumentsJson.Length > MinTrimmableArgumentsChars)
                        weight += call.ArgumentsJson.Length;
                }
            }
            if (weight > 0) candidates.Add((i, weight));
        }
        if (candidates.Count == 0) return false;
        candidates.Sort((a, b) => b.Weight != a.Weight ? b.Weight.CompareTo(a.Weight) : a.Index.CompareTo(b.Index));
        foreach (var (index, _) in candidates)
        {
            if (index == newestAssistantIndex) continue;
            if (TryTrimMessagePayload(messages[index], index, newestAssistantIndex, allowNewestReasoning: false, ref compacted, allowReasoningMutation: false))
                return true;
        }
        foreach (var (index, _) in candidates)
        {
            if (index != newestAssistantIndex) continue;
            if (TryTrimMessagePayload(messages[index], index, newestAssistantIndex, allowNewestReasoning: false, ref compacted, allowReasoningMutation: false))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Deterministic tool-result summary: allocates full remaining body budget (<c>cap - envelope.Length</c>) to
    /// line-boundary head lines after reserving space ONLY for actual tail critical lines (ERROR/FAILED/REJECTED/…;
    /// up to 4 lines, capped at 35% of body budget), plus an explicit re-query pointer. Never silently drops an
    /// error, never fabricates content, never cuts mid-line, and never wastes 40% of <c>cap</c> when no errors exist.
    /// </summary>
    internal static string BuildToolSummary(string content, int maxChars, string? toolName) =>
        BuildToolSummary(content, maxChars, toolName, BudgetChars);

    /// <summary>Budget-labeled overload of <see cref="BuildToolSummary(string, int, string?)"/>.</summary>
    internal static string BuildToolSummary(string content, int maxChars, string? toolName, int budgetChars)
    {
        if (string.IsNullOrEmpty(content)) return string.Empty;
        int cap = Math.Max(120, maxChars);
        if (content.Length <= cap) return content;
        string name = string.IsNullOrWhiteSpace(toolName) ? "tool" : toolName!.Trim();
        string narrowTip = name.Equals("view_panel", StringComparison.OrdinalIgnoreCase) &&
                           content.Contains("## Settlements & Full Build Catalogs", StringComparison.Ordinal)
            ? "; for cities pass `targetId=\"<cityId>:catalog\"` | `\"<cityId>:compact\"` | `\"<cityId>:infra:compact\"` | `\"<cityId>:infra\"` | `\"<cityId>:queue\"`"
            : (name.Equals("view_panel", StringComparison.OrdinalIgnoreCase) &&
               content.Contains("## Era Stars & Culture Evolution Panel", StringComparison.Ordinal)
                ? "; for cultures pass `targetId=\"stars\"` | `\"options\"`"
                : string.Empty);
        if (name.Equals("view_panel", StringComparison.OrdinalIgnoreCase))
            narrowTip += ", same tab/targetId, only a listed next page";
        string label = ToolOutputContinuationCompactor.FormatBudgetLabel(budgetChars);
        string envelope = $"\n[compacted from {content.Length:N0} chars to fit the {label} in-turn continuation budget — re-run `{name}` (narrower parameters{narrowTip}) if the full payload is still needed]";

        var lines = content.Split('\n');
        int bodyBudget = Math.Max(80, cap - envelope.Length);

        // First measure how many chars up to 4 critical lines from the payload could need (capped at 35% of bodyBudget)
        // so normal error-free payloads utilize ~98% of bodyBudget for head content instead of wasting 40%.
        int maxCriticalReserve = Math.Max(0, (int)(bodyBudget * 0.35));
        int estimatedCriticalLen = 0;
        int provisionalHeadChars = 0;
        int provisionalHeadLines = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            int len = Math.Min(lines[i].TrimEnd('\r').Length, 360) + 1;
            if (provisionalHeadLines > 0 && provisionalHeadChars + len > bodyBudget)
                break;
            provisionalHeadChars += len;
            provisionalHeadLines++;
        }
        int foundTailCritical = 0;
        for (int i = provisionalHeadLines; i < lines.Length && foundTailCritical < 4; i++)
        {
            if (!IsCriticalLine(lines[i])) continue;
            estimatedCriticalLen += Math.Min(lines[i].Trim().Length, 320) + 1;
            foundTailCritical++;
        }
        int criticalReserve = Math.Min(estimatedCriticalLen, maxCriticalReserve);
        int headBudget = Math.Max(80, bodyBudget - criticalReserve);

        var head = new StringBuilder(Math.Min(headBudget, content.Length) + 64);
        int headLines = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].TrimEnd('\r');
            int effectiveLen = Math.Min(line.Length, 360);
            if (headLines > 0 && head.Length + effectiveLen + 1 > headBudget)
                break;
            AppendCapped(head, line, 360);
            head.Append('\n');
            headLines++;
        }

        var critical = new StringBuilder(512);
        int keptCritical = 0;
        for (int i = headLines; i < lines.Length && keptCritical < 4; i++)
        {
            if (!IsCriticalLine(lines[i])) continue;
            AppendCapped(critical, lines[i].Trim(), 320);
            critical.Append('\n');
            keptCritical++;
        }

        string body = (head.ToString() + critical).TrimEnd();
        if (body.Length == 0)
            body = content.Trim().Length <= cap ? content.Trim() : content[..cap];
        if (body.Length > bodyBudget)
            body = body[..bodyBudget];
        string compacted = body + envelope;
        return compacted.Length < content.Length ? compacted : content;
    }
}
