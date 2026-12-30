using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator.Llm;

/// <summary>
/// Round 14 (OPT 3.7): Assistant-intact continuation compactor for <c>PreserveToolHistory()</c>
/// thinking/reasoning models (<c>qwen4-max</c>, <c>deepseek-v4.1-flash-1017</c>, <c>glm-5.3</c>,
/// <c>minimax-m4</c>, <c>kimi-k3.1-pro</c>, and official DeepSeek).
///
/// Golden Rules (strictly enforced):
/// - NEVER modify, truncate, merge, drop, or reorder ANY <c>assistant</c> message (<c>Content</c>,
///   <c>ReasoningContent</c>, <c>ToolCalls</c>, <c>ToolCallId</c> remain 100% byte-identical).
/// - NEVER drop ANY <c>tool</c> message (every <c>tool_call_id</c> keeps its exact paired <c>role="tool"</c>
///   message in exact order).
/// - NEVER mutate <c>messages[0]</c> (system prompt), <c>messages[1]</c> (Round-1 user prompt),
///   or any continuation <c>user</c> message.
/// - Compact ONLY the <c>Content</c> string of older superseded read-only <c>role="tool"</c> outputs
///   once total continuation chars exceed <see cref="TriggerChars"/> (64,000), oldest-first down toward
///   <see cref="ReadOnlyTargetChars"/> (60,000) — keeping the newest 4 tool outputs, all short outputs
///   (&lt;= 600 chars), all error outputs (<c>ERROR</c>/<c>REJECTED</c>/<c>FAILED</c>), and all normal action
///   receipts 100% verbatim.
/// </summary>
public static class ToolOutputContinuationCompactor
{
    /// <summary>Continuation contexts at or below this threshold are left 100% untouched (strict no-op).</summary>
    public const int TriggerChars = 64_000;

    /// <summary>Pass 1 target when compacting older large read-only tool outputs oldest-first (4K hysteresis below TriggerChars).</summary>
    public const int ReadOnlyTargetChars = 60_000;

    /// <summary>Pass 2 fallback ceiling: only huge (&gt; 4,000-char) older non-error action dumps are gently capped if STILL over 80K after Pass 1.</summary>
    public const int HardBudgetChars = 80_000;

    /// <summary>Upper safety ceiling for high-capacity continuation windows (500K tokens at dense 2.5 chars/token, leaving full output + schema reserves inside 1M).</summary>
    public const int MaxSafeHighCapacityHardBudgetChars = 1_250_000;

    /// <summary>Newest <c>role="tool"</c> messages preferred to stay 100% verbatim while under budget.</summary>
    public const int RecentToolOutputsKeptVerbatim = 4;

    /// <summary>Hard floor: at least this many newest <c>role="tool"</c> messages always remain 100% verbatim.</summary>
    public const int MinRecentToolOutputsKeptVerbatim = 1;

    /// <summary>Total char budget for recent verbatim read-only tool outputs when Pass 1 older compaction alone cannot satisfy <see cref="ReadOnlyTargetChars"/>.</summary>
    public const int MaxRecentReadOnlyVerbatimChars = 24_000;

    /// <summary>Read-only tool outputs at or below this length are always kept 100% verbatim.</summary>
    public const int MinCompactableReadOnlyChars = 600;

    /// <summary>Action/mutation tool receipts at or below this length are always kept 100% verbatim even under Pass 2.</summary>
    public const int MinCompactableActionDumpChars = 4_000;

    /// <summary>Hard maximum character length for any compacted read-only output stub.</summary>
    public const int MaxReadOnlyStubChars = 320;

    /// <summary>Pass 2 gentle cap for oversized (&gt; 4,000-char) older action dumps, preserving opening receipt status and tail lines.</summary>
    public const int ActionDumpCappedChars = 1_600;

    private const int MaxBriefArgsChars = 84;
    private const int MaxSingleArgValueChars = 36;
    private const string ReadOnlyStubPrefix = "[Compacted earlier read-only output from Round ";
    private const string ActionDumpMarker = "[... compacted middle of earlier Round ";

    /// <summary>
    /// Pure read-only inspection tools whose older verbose outputs can be safely replaced with a compact
    /// re-callable stub once superseded by later rounds. Matches <see cref="EmpireTurnToolSession.ParallelSafeReadOnlyTools"/>.
    /// </summary>
    internal static readonly HashSet<string> CompactableReadOnlyTools = new(StringComparer.OrdinalIgnoreCase)
    {
        "view_panel",
        "read_manual",
        "map_atlas",
        "map_city",
        "map_hex",
        "map_pins",
        "map_route",
        "army_cursor_preview",
        "battle_preview",
        "inspect_definition"
    };

    private readonly record struct ToolCallMetadata(int Round, string ToolName, string ArgumentsJson);

    /// <summary>
    /// Applies deterministic, assistant-intact, tool-outputs-only continuation compaction in place to
    /// <paramref name="messages"/> (leaving <c>messages[0]</c>, <c>messages[1]</c>, every <c>assistant</c>
    /// message, every <c>user</c> message, all <c>tool_call_id</c> pairings, and message count/order untouched).
    /// </summary>
    internal static ContinuationPromptBudget.BudgetMetrics ApplyToolOutputsOnly(List<LlmChatMessage>? messages) =>
        ApplyToolOutputsOnly(
            messages,
            TriggerChars,
            ReadOnlyTargetChars,
            HardBudgetChars,
            RecentToolOutputsKeptVerbatim,
            MinCompactableReadOnlyChars);

    /// <summary>Text-tag-based approximate retention metrics (semantic counts normalize separators on regex tags; excludes suffix keys such as <c>armyId</c>/<c>cityId</c>).</summary>
    internal readonly record struct CompactionRetentionMetrics(
        int PreVisibleObjectCount,
        int PostVisibleObjectCount,
        int PreToolOutputCount,
        int PostVerbatimToolOutputCount,
        int PreSemanticEntityCount = 0,
        int PostSemanticEntityCount = 0);

    private static readonly Regex VisibleObjectIdRegex = new(
        @"\b(battle|army|city|settlement|unit|squadron|district|deposit|wonder|narrative|event|tile|hex|empire|minor)[:=# ]+([0-9]+)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static string NormalizeSemanticEntityKey(string entityType, string rawId)
    {
        string trimmed = rawId.TrimStart('0');
        return entityType.ToLowerInvariant() + ":" + (trimmed.Length == 0 ? "0" : trimmed);
    }

    internal static CompactionRetentionMetrics MeasureRetention(List<LlmChatMessage>? messages)
    {
        if (messages == null || messages.Count <= 2)
            return new CompactionRetentionMetrics(0, 0, 0, 0, 0, 0);
        var distinctTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var distinctSemantic = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int toolOutputs = 0;
        int verbatimToolOutputs = 0;
        for (int i = 2; i < messages.Count; i++)
        {
            var msg = messages[i];
            if (msg == null || !IsTool(msg)) continue;
            toolOutputs++;
            string content = msg.Content ?? string.Empty;
            if (!IsAlreadyCompacted(content)) verbatimToolOutputs++;
            foreach (Match m in VisibleObjectIdRegex.Matches(content))
            {
                distinctTags.Add(m.Value);
                distinctSemantic.Add(NormalizeSemanticEntityKey(m.Groups[1].Value, m.Groups[2].Value));
            }
        }
        return new CompactionRetentionMetrics(
            distinctTags.Count, distinctTags.Count, toolOutputs, verbatimToolOutputs,
            distinctSemantic.Count, distinctSemantic.Count);
    }

    internal static (ContinuationPromptBudget.BudgetMetrics Metrics, CompactionRetentionMetrics Retention) ApplyToolOutputsOnlyWithRetention(
        List<LlmChatMessage>? messages) =>
        ApplyToolOutputsOnlyWithRetention(
            messages,
            TriggerChars,
            ReadOnlyTargetChars,
            HardBudgetChars,
            RecentToolOutputsKeptVerbatim,
            MinCompactableReadOnlyChars);

    internal static (ContinuationPromptBudget.BudgetMetrics Metrics, CompactionRetentionMetrics Retention) ApplyToolOutputsOnlyWithRetention(
        List<LlmChatMessage>? messages,
        int triggerChars,
        int readOnlyTargetChars,
        int hardBudgetChars,
        int recentKept,
        int minCompactableReadOnlyChars,
        int? totalHardChars = null)
    {
        var pre = MeasureRetention(messages);
        var metrics = ApplyToolOutputsOnly(
            messages,
            triggerChars,
            readOnlyTargetChars,
            hardBudgetChars,
            recentKept,
            minCompactableReadOnlyChars,
            totalHardChars);
        var post = MeasureRetention(messages);
        return (metrics, new CompactionRetentionMetrics(
            pre.PreVisibleObjectCount,
            post.PreVisibleObjectCount,
            pre.PreToolOutputCount,
            post.PostVerbatimToolOutputCount,
            pre.PreSemanticEntityCount,
            post.PreSemanticEntityCount));
    }

    /// <summary>
    /// Policy-aware overload allowing high-capacity context windows to retain large tool histories verbatim
    /// while preserving identical assistant-intact compaction invariants.
    /// </summary>
    internal static ContinuationPromptBudget.BudgetMetrics ApplyToolOutputsOnly(
        List<LlmChatMessage>? messages,
        int triggerChars,
        int readOnlyTargetChars,
        int hardBudgetChars,
        int recentKept,
        int minCompactableReadOnlyChars,
        int? totalHardChars = null)
    {
        if (messages == null || messages.Count <= 2)
            return new ContinuationPromptBudget.BudgetMetrics(0, 0, 0, 0);

        int effHard = Math.Clamp(hardBudgetChars, 0, MaxSafeHighCapacityHardBudgetChars);
        int effTrigger = Math.Clamp(triggerChars, 0, effHard);
        int effTarget = Math.Clamp(readOnlyTargetChars, 0, effTrigger);
        int effRecent = Math.Max(MinRecentToolOutputsKeptVerbatim, recentKept);
        int effMinReadOnly = Math.Max(0, minCompactableReadOnlyChars);
        int effMaxRecentReadOnlyVerbatim = effTarget > ReadOnlyTargetChars
            ? Math.Max(MaxRecentReadOnlyVerbatimChars, effTarget / 3)
            : MaxRecentReadOnlyVerbatimChars;
        int effMinActionDump = effHard > HardBudgetChars
            ? Math.Max(MinCompactableActionDumpChars, 16_000)
            : MinCompactableActionDumpChars;
        int? effTotalSafetyCeiling = totalHardChars.HasValue
            ? Math.Max(effHard, totalHardChars.Value)
            : (effHard > HardBudgetChars ? Math.Max(effHard, MaxSafeHighCapacityHardBudgetChars) : null);

        int rawChars = MeasureContinuationChars(messages);
        int compactableChars = MeasureCompactableContinuationChars(messages);
        bool safetyTriggered = effTotalSafetyCeiling.HasValue && rawChars > effTotalSafetyCeiling.Value;
        if (compactableChars <= effTrigger && !safetyTriggered)
            return new ContinuationPromptBudget.BudgetMetrics(rawChars, rawChars, EstimateContinuationTokens(messages), 0);

        // Providers may reuse a tool ID in a later assistant response.
        var callLookup = new Dictionary<(int Round, string Id), ToolCallMetadata>();
        var toolIndices = new List<int>();
        var fallbackRoundByIndex = new Dictionary<int, int>();
        int assistantRound = 0;

        for (int i = 2; i < messages.Count; i++)
        {
            var msg = messages[i];
            if (msg == null) continue;

            if (IsAssistant(msg))
            {
                assistantRound++;
                if (msg.ToolCalls != null)
                {
                    foreach (var tc in msg.ToolCalls)
                    {
                        if (tc != null && !string.IsNullOrEmpty(tc.Id))
                        {
                            callLookup[(assistantRound, tc.Id)] = new ToolCallMetadata(
                                assistantRound,
                                (tc.Name ?? string.Empty).Trim(),
                                tc.ArgumentsJson ?? string.Empty);
                        }
                    }
                }
            }
            else if (IsTool(msg))
            {
                toolIndices.Add(i);
                fallbackRoundByIndex[i] = assistantRound;
            }
        }

        if (toolIndices.Count <= MinRecentToolOutputsKeptVerbatim)
        {
            EmitSafetyCeilingWarningIfExceeded(rawChars, compactableChars, effTotalSafetyCeiling, effHard, compactedEntries: 0);
            return new ContinuationPromptBudget.BudgetMetrics(rawChars, rawChars, EstimateContinuationTokens(messages), 0);
        }

        int eligibleCount = Math.Max(0, toolIndices.Count - effRecent);
        int currentChars = rawChars;
        int currentCompactableChars = compactableChars;
        int compactedEntries = 0;

        // Normal compaction runs before the host retires stale battle controls.
        // Give a bounded, contiguous final batch one delivery at the soft target.
        // Never displace hard-limit compaction or change the wire preflight.
        int checkedBatchStart = messages.Count;
        int FirstDeliveryStart()
        {
            if (rawChars > effHard || compactableChars > effHard || safetyTriggered)
                return messages.Count;
            int i = messages.FindLastIndex(m => m != null && IsAssistant(m));
            if (i < 2 || messages[i].ToolCalls is not { Count: > 0 and <= 64 } calls ||
                messages.Count - i - 1 != calls.Count)
                return messages.Count;
            bool marked = false;
            int left = MaxRecentReadOnlyVerbatimChars;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int j = 0; j < calls.Count; j++)
            {
                var c = calls[j];
                var output = messages[i + 1 + j];
                if (c == null || string.IsNullOrWhiteSpace(c.Id) || !ids.Add(c.Id) ||
                    output is not { Role: "tool", Content: { Length: > 0 } text } ||
                    output.ToolCallId != c.Id || output.Name != c.Name)
                    return messages.Count;
                if (!IsCompactableReadOnlyTool(c.Name)) continue;
                if (text.Length > left) return messages.Count;
                left -= text.Length;
                if (c.Name is "view_panel" or "battle_preview" && text.StartsWith("[Player view T", StringComparison.Ordinal) &&
                    Regex.IsMatch(text.AsSpan(0, Math.Min(64, text.Length)),
                        @"\A\[Player view T[1-9][0-9]{0,9} E[0-9]{1,3} F[0-9]{1,10}\]\n", RegexOptions.CultureInvariant))
                    marked = true;
            }
            checkedBatchStart = i + 1;
            return marked ? i + 1 : messages.Count;
        }
        int firstDelivery = FirstDeliveryStart();

        bool TryCompactReadOnlyAt(int toolPos)
        {
            int msgIndex = toolIndices[toolPos];
            if (msgIndex >= firstDelivery) return false;
            var msg = messages[msgIndex];
            string? content = msg.Content;
            if (string.IsNullOrEmpty(content) || content.Length <= effMinReadOnly)
                return false;
            // Only a validated error in this contiguous batch can use this exception.
            if (msgIndex >= checkedBatchStart && msg.FirstError is {} failure &&
                messages[checkedBatchStart-1].ToolCalls is {} issued &&
                failure.Matches(msgIndex-checkedBatchStart,issued[msgIndex-checkedBatchStart],content))
                return false;
            if (IsAlreadyCompacted(content))
                return false;

            var meta = ResolveToolMetadata(msg, msgIndex, callLookup, fallbackRoundByIndex);
            if (!IsCompactableReadOnlyTool(meta.ToolName) || IsProtectedToolOutput(content, meta.ToolName))
                return false;

            string stub = BuildReadOnlyCompactedStub(meta.Round, meta.ToolName, meta.ArgumentsJson, content);
            if (stub.Length >= content.Length)
                return false;

            int saved = content.Length - stub.Length;
            msg.Content = stub;
            currentChars -= saved;
            currentCompactableChars -= saved;
            compactedEntries++;
            return true;
        }

        // Pass 1a: Compact older large non-error read-only inspection outputs oldest-first down toward <= effTarget
        // (and, when a high-capacity/explicit total-chars safety ceiling is active, until total chars incl. immutable
        // ReasoningContent drop back under effTotalSafetyCeiling). ReasoningContent itself is NEVER mutated.
        for (int k = 0; k < eligibleCount && (currentCompactableChars > effTarget || (effTotalSafetyCeiling.HasValue && currentChars > effTotalSafetyCeiling.Value)); k++)
            TryCompactReadOnlyAt(k);

        // Pass 1b: If compactable chars still exceed effTarget (or total chars still exceed effTotalSafetyCeiling),
        // enforce effMaxRecentReadOnlyVerbatim across the recent tail while always keeping at least the newest 1 tool output verbatim.
        bool overTargetOrSafety = currentCompactableChars > effTarget ||
            (effTotalSafetyCeiling.HasValue && currentChars > effTotalSafetyCeiling.Value);
        if (overTargetOrSafety && toolIndices.Count > MinRecentToolOutputsKeptVerbatim)
        {
            int tailStart = eligibleCount;
            var protectedTailPositions = new HashSet<int>();
            int keptRecentReadOnlyChars = 0;
            for (int k = toolIndices.Count - 1; k >= tailStart; k--)
            {
                int msgIndex = toolIndices[k];
                var msg = messages[msgIndex];
                var meta = ResolveToolMetadata(msg, msgIndex, callLookup, fallbackRoundByIndex);
                int len = msg.Content?.Length ?? 0;
                bool isNewestFloor = k >= toolIndices.Count - MinRecentToolOutputsKeptVerbatim;
                if (isNewestFloor)
                {
                    protectedTailPositions.Add(k);
                    if (IsCompactableReadOnlyTool(meta.ToolName))
                        keptRecentReadOnlyChars += len;
                    continue;
                }
                if (!IsCompactableReadOnlyTool(meta.ToolName))
                {
                    protectedTailPositions.Add(k);
                    continue;
                }
                if (keptRecentReadOnlyChars + len <= effMaxRecentReadOnlyVerbatim)
                {
                    protectedTailPositions.Add(k);
                    keptRecentReadOnlyChars += len;
                }
            }
            for (int k = tailStart; k < toolIndices.Count && (currentCompactableChars > effTarget || (effTotalSafetyCeiling.HasValue && currentChars > effTotalSafetyCeiling.Value)); k++)
            {
                if (protectedTailPositions.Contains(k)) continue;
                TryCompactReadOnlyAt(k);
            }
        }

        // Pass 2 (strictly fallback only if compactable/non-reasoning continuation chars are STILL > effHard
        // after compacting all eligible read-only outputs):
        // Gently cap huge older non-error non-end_turn action dumps oldest-first, preserving opening receipt
        // status lines and closing summary lines. Never mutates assistant messages, errors, or the newest effRecent tool outputs.
        if (currentCompactableChars > effHard)
        {
            int actionDumpCap = ResolveActionDumpCapChars(effHard);
            for (int k = 0; k < eligibleCount && currentCompactableChars > effHard; k++)
            {
                int msgIndex = toolIndices[k];
                var msg = messages[msgIndex];
                string? content = msg.Content;
                if (string.IsNullOrEmpty(content) || content.Length <= effMinActionDump)
                    continue;
                if (IsAlreadyCompacted(content))
                    continue;

                var meta = ResolveToolMetadata(msg, msgIndex, callLookup, fallbackRoundByIndex);
                if (IsProtectedToolOutput(content, meta.ToolName) ||
                    IsCompactableReadOnlyTool(meta.ToolName) ||
                    string.Equals(meta.ToolName, "end_turn", StringComparison.OrdinalIgnoreCase))
                    continue;

                string capped = BuildCappedActionReceipt(meta.Round, meta.ToolName, content, actionDumpCap, effHard);
                if (capped.Length >= content.Length)
                    continue;

                int saved = content.Length - capped.Length;
                msg.Content = capped;
                currentChars -= saved;
                currentCompactableChars -= saved;
                compactedEntries++;
            }
        }

        int finalChars = MeasureContinuationChars(messages);
        EmitSafetyCeilingWarningIfExceeded(finalChars, currentCompactableChars, effTotalSafetyCeiling, effHard, compactedEntries);
        return new ContinuationPromptBudget.BudgetMetrics(rawChars, finalChars, EstimateContinuationTokens(messages), compactedEntries);
    }

    /// <summary>
    /// Builds a deterministic, informative, &lt;= 320-char stub for an older superseded read-only tool output,
    /// preserving the exact round, tool name, brief arguments, original char count, and first summary header line.
    /// </summary>
    internal static string BuildReadOnlyCompactedStub(
        int round,
        string toolName,
        string? argumentsJson,
        string originalContent)
    {
        string safeName = string.IsNullOrWhiteSpace(toolName) ? "tool" : toolName.Trim();
        string briefArgs = FormatBriefArgs(argumentsJson, MaxBriefArgsChars);
        string charCount = originalContent.Length.ToString("N0", CultureInfo.InvariantCulture);

        string line1 = $"{ReadOnlyStubPrefix}{round}: {safeName}({briefArgs}) — {charCount} chars. Re-call if you need fresh details.]";
        if (line1.Length > MaxReadOnlyStubChars)
        {
            int overflow = line1.Length - MaxReadOnlyStubChars;
            int reducedArgsBudget = Math.Max(0, briefArgs.Length - overflow - 3);
            briefArgs = FormatBriefArgs(argumentsJson, reducedArgsBudget);
            line1 = $"{ReadOnlyStubPrefix}{round}: {safeName}({briefArgs}) — {charCount} chars. Re-call if you need fresh details.]";
            if (line1.Length > MaxReadOnlyStubChars)
                line1 = line1[..(MaxReadOnlyStubChars - 1)] + "]";
            return line1;
        }

        string header = ExtractFirstHeaderLine(originalContent);
        if (string.IsNullOrEmpty(header))
            return line1;

        const string headerPrefix = "\nHeader: ";
        int availableForHeader = MaxReadOnlyStubChars - line1.Length - headerPrefix.Length;
        if (availableForHeader < 16)
            return line1;

        if (header.Length > availableForHeader)
            header = header[..(availableForHeader - 3)].TrimEnd() + "...";

        return line1 + headerPrefix + header;
    }

    /// <summary>Formats a character budget for user/model-visible marker text (e.g. <c>80000</c> -&gt; <c>"80K"</c>, <c>980000</c> -&gt; <c>"980K"</c>).</summary>
    internal static string FormatBudgetLabel(int budgetChars)
    {
        int safe = Math.Max(0, budgetChars);
        if (safe >= 1_000 && safe % 1_000 == 0)
            return $"{safe / 1_000}K";
        if (safe >= 1_000)
            return (safe / 1_000.0).ToString("0.#", CultureInfo.InvariantCulture) + "K";
        return safe.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Scales Pass 2 action receipt cap proportionally above 80K (clamped to [1,600, 12,000]) while keeping default 80K at 1,600.</summary>
    internal static int ResolveActionDumpCapChars(int effHard) =>
        effHard > HardBudgetChars
            ? Math.Clamp(effHard / 100, ActionDumpCappedChars, 12_000)
            : ActionDumpCappedChars;

    private static void EmitSafetyCeilingWarningIfExceeded(
        int finalChars,
        int compactableChars,
        int? totalSafetyCeiling,
        int effHard,
        int compactedEntries)
    {
        if (!totalSafetyCeiling.HasValue || finalChars <= totalSafetyCeiling.Value)
            return;
        int reasoningChars = Math.Max(0, finalChars - compactableChars);
        Console.Error.WriteLine(
            $"  [ToolCompactor] WARNING: continuation total={finalChars:N0} chars exceeds safety ceiling " +
            $"{totalSafetyCeiling.Value:N0} ({FormatBudgetLabel(effHard)} continuation budget; immutable reasoning={reasoningChars:N0} chars, " +
            $"compacted={compactedEntries}). Assistant ReasoningContent preserved byte-identical.");
    }

    /// <summary>
    /// Gently caps an oversized (&gt; 4,000-char) older non-error action dump while preserving opening receipt status
    /// lines and closing tail lines at clean line boundaries.
    /// </summary>
    internal static string BuildCappedActionReceipt(
        int round,
        string toolName,
        string originalContent,
        int maxChars) =>
        BuildCappedActionReceipt(round, toolName, originalContent, maxChars, HardBudgetChars);

    /// <summary>Budget-labeled overload of <see cref="BuildCappedActionReceipt(int, string, string, int)"/>.</summary>
    internal static string BuildCappedActionReceipt(
        int round,
        string toolName,
        string originalContent,
        int maxChars,
        int budgetChars)
    {
        int cap = Math.Max(400, maxChars);
        if (originalContent.Length <= cap)
            return originalContent;

        string safeName = string.IsNullOrWhiteSpace(toolName) ? "action" : toolName.Trim();
        string charCount = originalContent.Length.ToString("N0", CultureInfo.InvariantCulture);
        string label = FormatBudgetLabel(budgetChars);
        string marker = $"\n{ActionDumpMarker}{round} {safeName} receipt ({charCount} chars) to stay within the {label} continuation budget ...]\n";

        int bodyBudget = Math.Max(200, cap - marker.Length);
        int headBudget = (int)(bodyBudget * 0.65);
        int tailBudget = bodyBudget - headBudget;

        string head = TakeHeadAtLineBoundary(originalContent, headBudget);
        string tail = TakeTailAtLineBoundary(originalContent, tailBudget);

        string result = head.TrimEnd() + marker + tail.TrimStart();
        return result.Length < originalContent.Length ? result : originalContent;
    }

    /// <summary>
    /// Measures continuation-only context chars (all messages after index 0 system prompt and index 1 Round-1 user prompt),
    /// matching <see cref="ContinuationPromptBudget"/> metrics accounting identically.
    /// </summary>
    internal static int MeasureContinuationChars(List<LlmChatMessage>? messages)
    {
        if (messages == null || messages.Count <= 2)
            return 0;

        int total = 0;
        for (int i = 2; i < messages.Count; i++)
        {
            var m = messages[i];
            if (m == null) continue;
            total += m.Content?.Length ?? 0;
            total += m.ReasoningContent?.Length ?? 0;
            if (m.ToolCalls != null)
            {
                foreach (var call in m.ToolCalls)
                {
                    if (call == null) continue;
                    if (call.ArgumentsJson != null) total += call.ArgumentsJson.Length;
                    if (call.Name != null) total += call.Name.Length;
                    if (call.Id != null) total += call.Id.Length;
                }
            }
        }
        return total;
    }

    /// <summary>
    /// Measures non-reasoning continuation chars (excluding immutable <c>ReasoningContent</c>) so heavy
    /// thinking-model reasoning tokens cannot trigger premature compaction of recent read-only tool outputs
    /// or Pass 2 action receipt capping, while telemetry still reports full <see cref="MeasureContinuationChars"/>.
    /// </summary>
    internal static int MeasureCompactableContinuationChars(List<LlmChatMessage>? messages)
    {
        if (messages == null || messages.Count <= 2)
            return 0;

        int total = 0;
        for (int i = 2; i < messages.Count; i++)
        {
            var m = messages[i];
            if (m == null) continue;
            total += m.Content?.Length ?? 0;
            if (m.ToolCalls != null)
            {
                foreach (var call in m.ToolCalls)
                {
                    if (call == null) continue;
                    if (call.ArgumentsJson != null) total += call.ArgumentsJson.Length;
                    if (call.Name != null) total += call.Name.Length;
                    if (call.Id != null) total += call.Id.Length;
                }
            }
        }
        return total;
    }

    // A wire retry is stricter than ordinary char-budget compaction. Never use the
    // recent-tail or action-receipt fallback passes. Require an unambiguous pair in
    // the same assistant batch, even if a provider reuses call IDs across rounds.
    internal static IEnumerable<(int Index, string Stub)> OlderReadOnlyCandidates(
        List<LlmChatMessage> messages, PromptBudgetPolicy policy)
    {
        int remaining = messages.Count(IsTool) - Math.Max(RecentToolOutputsKeptVerbatim,
            policy.ContinuationRecentToolOutputsKeptVerbatim);
        int lastFrame = messages.FindLastIndex(IsAssistant);
        if (remaining <= 0 || lastFrame <= 2) yield break;

        var ambiguous = new HashSet<string>(StringComparer.Ordinal);
        var calls = new HashSet<string>(StringComparer.Ordinal);
        var replies = new HashSet<string>(StringComparer.Ordinal);
        foreach (var m in messages)
        {
            if (IsAssistant(m) && m.ToolCalls != null)
                foreach (var c in m.ToolCalls)
                    if (!calls.Add(c.Id)) ambiguous.Add(c.Id);
            if (IsTool(m) && m.ToolCallId is string id && !replies.Add(id)) ambiguous.Add(id);
        }

        int round = 0;
        List<LlmToolCall>? frame = null;
        for (int i = 2; i < lastFrame && remaining > 0; i++)
        {
            var msg = messages[i];
            if (!IsTool(msg))
            {
                frame = IsAssistant(msg) ? msg.ToolCalls : null;
                if (IsAssistant(msg)) round++;
                continue;
            }
            remaining--;
            if (msg.Content is not { } content || content.Length <= Math.Max(MinCompactableReadOnlyChars,
                    policy.ContinuationMinCompactableReadOnlyChars) || IsAlreadyCompacted(content) ||
                string.IsNullOrWhiteSpace(msg.ToolCallId) || ambiguous.Contains(msg.ToolCallId)) continue;

            var call = frame?.Find(c => c.Id == msg.ToolCallId);
            if (call == null || call.Name != msg.Name || !IsCompactableReadOnlyTool(call.Name) ||
                IsProtectedToolOutput(content, call.Name) || IsProtectedToolOutput(content)) continue;
            var stub = BuildReadOnlyCompactedStub(round, call.Name, call.ArgumentsJson, content);
            if (stub.Length < content.Length) yield return (i, stub);
        }
    }

    internal static void UpdateWireMetrics(List<LlmChatMessage> messages, RequestBudgetCheck? check,
        ref ContinuationPromptBudget.BudgetMetrics prior, ref CompactionRetentionMetrics retention)
    {
        if (check?.WireCompaction is not { Applied: true } pass) return;
        // Both raw and final sizes include the last-round notices appended after normal compaction.
        int final = MeasureContinuationChars(messages);
        prior = new(final + prior.SavedChars + pass.SavedChars, final, EstimateContinuationTokens(messages),
            prior.CompactedEntries + pass.Entries);
        retention = MeasureRetention(messages);
    }

    internal static bool IsCompactableReadOnlyTool(string? toolName) =>
        !string.IsNullOrWhiteSpace(toolName) && CompactableReadOnlyTools.Contains(toolName.Trim());

    internal static bool IsProtectedToolOutput(string content, string? toolName = null)
    {
        if (string.IsNullOrEmpty(content)) return false;
        if (content.Contains("DEFERRED [", StringComparison.Ordinal) ||
            content.Contains("[RoundCapNotice:", StringComparison.Ordinal) ||
            content.Contains("FINAL ROUND", StringComparison.Ordinal))
            return true;

        if (IsCompactableReadOnlyTool(toolName))
            return HasStructuredErrorHeader(content);

        return ContainsWordToken(content, "ERROR") ||
               ContainsWordToken(content, "REJECTED") ||
               ContainsWordToken(content, "FAILED") ||
               content.Contains("WARNING [", StringComparison.Ordinal);
    }

    private static bool HasStructuredErrorHeader(string content)
    {
        int start = 0;
        while (start < content.Length && (content[start] == ' ' || content[start] == '\t' || content[start] == '\r' || content[start] == '\n'))
            start++;
        if (start >= content.Length) return false;
        ReadOnlySpan<char> head = content.AsSpan(start);
        return head.StartsWith("ERROR [", StringComparison.Ordinal) ||
               head.StartsWith("ERROR:", StringComparison.Ordinal) ||
               head.StartsWith("WARNING [", StringComparison.Ordinal) ||
               head.StartsWith("DEFERRED [", StringComparison.Ordinal) ||
               head.StartsWith("REJECTED [", StringComparison.Ordinal) ||
               head.StartsWith("REJECTED:", StringComparison.Ordinal) ||
               head.StartsWith("FAILED [", StringComparison.Ordinal) ||
               head.StartsWith("FAILED:", StringComparison.Ordinal);
    }

    private static bool IsAlreadyCompacted(string content) =>
        content.StartsWith(ReadOnlyStubPrefix, StringComparison.Ordinal) ||
        content.Contains(ActionDumpMarker, StringComparison.Ordinal);

    private static ToolCallMetadata ResolveToolMetadata(
        LlmChatMessage toolMessage,
        int msgIndex,
        Dictionary<(int Round, string Id), ToolCallMetadata> callLookup,
        Dictionary<int, int> fallbackRoundByIndex)
    {
        int round = fallbackRoundByIndex.TryGetValue(msgIndex, out int r) ? r : 0;
        if (round > 0 && !string.IsNullOrEmpty(toolMessage.ToolCallId) &&
            callLookup.TryGetValue((round, toolMessage.ToolCallId), out var paired))
        {
            string resolvedName = !string.IsNullOrEmpty(paired.ToolName)
                ? paired.ToolName
                : (toolMessage.Name ?? string.Empty).Trim();
            return paired with { ToolName = resolvedName };
        }

        return new ToolCallMetadata(Math.Max(1, round), (toolMessage.Name ?? string.Empty).Trim(), string.Empty);
    }

    internal static string FormatBriefArgs(string? argumentsJson, int maxChars)
    {
        if (string.IsNullOrWhiteSpace(argumentsJson) || maxChars <= 0)
            return string.Empty;

        string trimmed = argumentsJson.Trim();
        if (trimmed == "{}")
            return string.Empty;

        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return CapCleanText(CollapseWhitespace(trimmed), maxChars);

            var sb = new StringBuilder(Math.Min(maxChars + 16, 128));
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                string val = FormatJsonArgValue(prop.Value);
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(prop.Name).Append('=').Append(val);
                if (sb.Length > maxChars + 8)
                    break;
            }
            return CapCleanText(sb.ToString(), maxChars);
        }
        catch (JsonException)
        {
            return CapCleanText(CollapseWhitespace(trimmed), maxChars);
        }
    }

    private static string FormatJsonArgValue(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => CapCleanText(CollapseWhitespace(value.GetString() ?? string.Empty), MaxSingleArgValueChars),
        JsonValueKind.Number => value.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Null => "null",
        _ => CapCleanText(CollapseWhitespace(value.GetRawText()), 28)
    };

    private static string ExtractFirstHeaderLine(string content)
    {
        if (string.IsNullOrEmpty(content)) return string.Empty;
        string? first = null;
        string? second = null;
        int pos = 0;
        while (pos < content.Length && second == null)
        {
            int nl = content.IndexOf('\n', pos);
            string rawLine = nl < 0 ? content[pos..] : content[pos..nl];
            pos = nl < 0 ? content.Length : nl + 1;
            string clean = CollapseWhitespace(rawLine);
            if (clean.Length == 0) continue;
            if (first == null) first = clean;
            else second = clean;
        }
        if (first == null) return string.Empty;
        if (second != null &&
            first.StartsWith("[Panel page", StringComparison.OrdinalIgnoreCase) &&
            first.Length <= 40)
        {
            return $"{first} | {second}";
        }
        return first;
    }

    private static string CollapseWhitespace(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var sb = new StringBuilder(text.Length);
        bool inSpace = true;
        foreach (char ch in text)
        {
            if (char.IsWhiteSpace(ch) || char.IsControl(ch))
            {
                if (!inSpace)
                {
                    sb.Append(' ');
                    inSpace = true;
                }
            }
            else
            {
                sb.Append(ch);
                inSpace = false;
            }
        }
        if (sb.Length > 0 && sb[^1] == ' ')
            sb.Length--;
        return sb.ToString();
    }

    private static string CapCleanText(string text, int maxChars)
    {
        if (string.IsNullOrEmpty(text) || maxChars <= 0) return string.Empty;
        if (text.Length <= maxChars) return text;
        if (maxChars <= 3) return text[..maxChars];
        return text[..(maxChars - 3)].TrimEnd(',', ' ') + "...";
    }

    private static string TakeHeadAtLineBoundary(string text, int budget)
    {
        if (text.Length <= budget) return text;
        int nl = text.LastIndexOf('\n', budget);
        if (nl >= budget / 3) return text[..nl];
        return text[..budget];
    }

    private static string TakeTailAtLineBoundary(string text, int budget)
    {
        if (text.Length <= budget) return text;
        int start = text.Length - budget;
        int nl = text.IndexOf('\n', start);
        if (nl >= 0 && text.Length - (nl + 1) >= budget / 3)
            return text[(nl + 1)..];
        return text[start..];
    }

    private static bool ContainsWordToken(string text, string token)
    {
        int start = 0;
        while (start <= text.Length - token.Length)
        {
            int idx = text.IndexOf(token, start, StringComparison.Ordinal);
            if (idx < 0) return false;
            bool leftOk = idx == 0 || !char.IsLetter(text[idx - 1]);
            int after = idx + token.Length;
            bool rightOk = after >= text.Length || !char.IsLetter(text[after]);
            if (leftOk && rightOk) return true;
            start = idx + 1;
        }
        return false;
    }

    private static int EstimateContinuationTokens(List<LlmChatMessage> messages)
    {
        long cjk = 0L;
        long nonCjk = 0L;
        for (int i = 2; i < messages.Count; i++)
        {
            var m = messages[i];
            if (m == null) continue;
            if (!string.IsNullOrEmpty(m.Role)) { ManualRepository.AddTokenCounts(m.Role, ref cjk, ref nonCjk); nonCjk++; }
            if (!string.IsNullOrEmpty(m.Content)) { ManualRepository.AddTokenCounts(m.Content, ref cjk, ref nonCjk); nonCjk++; }
            if (!string.IsNullOrEmpty(m.ReasoningContent)) { ManualRepository.AddTokenCounts(m.ReasoningContent, ref cjk, ref nonCjk); nonCjk++; }
            if (m.ToolCalls != null)
            {
                foreach (var call in m.ToolCalls)
                {
                    if (call == null) continue;
                    if (!string.IsNullOrEmpty(call.Name)) { ManualRepository.AddTokenCounts(call.Name, ref cjk, ref nonCjk); nonCjk++; }
                    if (!string.IsNullOrEmpty(call.ArgumentsJson)) { ManualRepository.AddTokenCounts(call.ArgumentsJson, ref cjk, ref nonCjk); nonCjk++; }
                }
            }
        }
        return ManualRepository.CeilingFromCounts(cjk, nonCjk);
    }

    private static bool IsAssistant(LlmChatMessage m) =>
        string.Equals(m.Role, "assistant", StringComparison.OrdinalIgnoreCase);

    private static bool IsTool(LlmChatMessage m) =>
        string.Equals(m.Role, "tool", StringComparison.OrdinalIgnoreCase);
}
