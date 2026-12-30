using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

/// <summary>
/// Batch 3 (P4): compact / full renderers for the persistent cross-turn strategic memory notebook.
///
/// The prompt rendition is bounded so long games stay within budget: [L4.1]–[L4.4] are capped per section,
/// [L4.5] shows the latest N pinned milestones in full plus one-line indexes for older pins, and [L4.6] shows
/// the latest N chronicle entries with longer excerpts than the older entries inside the 25-entry
/// prompt window. The full text of all 250 retained turn entries is available on demand via
/// <c>view_panel(tab="notes")</c> which calls <see cref="RenderFullForPanel"/>.
/// All rendering is a pure function of the notebook DTO (deterministic, no time/random/state).
/// </summary>
public static class StrategicNotebookPromptRenderer
{
    /// <summary>Renders the budgeted [L4] layer embedded in the per-turn user prompt.</summary>
    public static string RenderForPrompt(EmpireStrategicNotebookDto notebook, PromptVerbosity? verbosity = null)
    {
        var v = verbosity ?? PromptVerbosity.Full;
        return RenderForPromptCore(notebook, v, v.MaxL4SectionChars, PromptBudgetPolicy.Legacy80K);
    }

    /// <summary>Policy-aware overload of <see cref="RenderForPrompt"/> for high-capacity context windows.</summary>
    public static string RenderForPrompt(EmpireStrategicNotebookDto notebook, PromptVerbosity? verbosity, PromptBudgetPolicy policy)
    {
        var v = verbosity ?? PromptVerbosity.Full;
        var effectivePolicy = policy ?? PromptBudgetPolicy.Legacy80K;
        int maxSectionChars = effectivePolicy.ResolveL4SectionChars(v.Level);
        return RenderForPromptCore(notebook, v, maxSectionChars, effectivePolicy);
    }

    private static string RenderForPromptCore(
        EmpireStrategicNotebookDto notebook,
        PromptVerbosity? verbosity,
        int maxSectionChars,
        PromptBudgetPolicy policy)
    {
        var v = verbosity ?? PromptVerbosity.Full;
        var sb = new StringBuilder(8192);
        var nb = notebook ?? new EmpireStrategicNotebookDto();

        sb.AppendLine("<!-- LAYER 4: PERSISTENT CROSS-TURN STRATEGIC MEMORY NOTEBOOK -->");
        sb.AppendLine($"## [L4] Persistent Cross-Turn Strategic Memory Notebook (`save_notes` — Last Updated Turn `{nb.LastUpdatedTurn}`)");
        string notice=NotebookStorageNotice.For(nb);
        if(notice.Length>0)sb.AppendLine(notice);
        string latest=FinalToolObservation.Format(nb);
        if(latest.Length>0)sb.AppendLine(latest);
        sb.AppendLine($"- _Soft target: `~{EmpireStrategicMemoryStore.SoftSectionCharLimit}` chars per section (omitted fields stay intact). Same-turn `save_notes.note` and `end_turn.summary` automatically merge into one deduplicated `[T{{turn}}]` chronicle entry; full notebook incl. every pin & chronicle entry: `view_panel(tab=\"notes\")`._");
        sb.AppendLine();

        AppendSection(sb, "[L4.1] Grand Strategy, Fame Roadmap & Era Transition Plan (`strategy`)",
            nb.GrandStrategyAndEraPlan,
            "*(Empty — call `save_notes(strategy=...)` to record your multi-era Fame & Culture roadmap.)*",
            maxSectionChars);

        AppendSection(sb, "[L4.2] City Specialization, Expansion, Queue & Economy Plan (`cityPlan`)",
            nb.CityAndEconomyPlan,
            "*(Empty — call `save_notes(cityPlan=...)` to track per-city roles, planned Outposts/City upgrades/territory attachments, and multi-turn builds.)*",
            maxSectionChars);

        AppendSection(sb, "[L4.3] Research, Civics/Ideology & Religion Roadmap (`techAndSociety`)",
            nb.ResearchSocietyAndReligionPlan,
            "*(Empty — call `save_notes(techAndSociety=...)` to track target technology branches, civic choices, and religious tenets.)*",
            maxSectionChars);

        AppendSection(sb, "[L4.4] Per-Empire Diplomatic Promises, Grievances, Trade & Military Plan (`diplomacy`)",
            nb.DiplomacyAndMilitaryLedger,
            "*(Empty — call `save_notes(diplomacy=...)` to track treaties, promises, threats, war plans, and army assignments.)*",
            maxSectionChars);

        RenderPinnedMilestones(sb, nb, v, policy);
        RenderChronicle(sb, nb, v, policy);

        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// Renders the complete notebook for the on-demand <c>view_panel(tab="notes")</c> inspector: every stored
    /// pinned milestone and every stored chronicle entry, untruncated (this output is only paid for when the
    /// model explicitly asks for it).
    /// </summary>
    public static string RenderFullForPanel(EmpireStrategicNotebookDto notebook)
    {
        var nb = notebook ?? new EmpireStrategicNotebookDto();
        var sb = new StringBuilder(16384);

        sb.AppendLine($"## [L4 NOTEBOOK — FULL] Empire #{nb.EmpireIndex} Persistent Cross-Turn Strategic Memory (Last Updated Turn `{nb.LastUpdatedTurn}`)");
        sb.AppendLine($"- Stored sections (`strategy`/`cityPlan`/`techAndSociety`/`diplomacy`) target `~{EmpireStrategicMemoryStore.SoftSectionCharLimit}` chars each; pinned milestones=`{nb.PinnedMilestones.Count}`/{EmpireStrategicMemoryStore.MaxPinnedMilestones} (FIFO); chronicle entries=`{nb.TurnChronicle.Count}`/{EmpireStrategicMemoryStore.MaxChronicleEntriesStored}. This is the FULL notebook behind the compact `[L4]` prompt layer (`view_panel(tab=\"notes\")` = human textarea parity).");
        sb.AppendLine();

        AppendPanelSection(sb, "[L4.1] Grand Strategy, Fame Roadmap & Era Transition Plan (`strategy`)", nb.GrandStrategyAndEraPlan);
        AppendPanelSection(sb, "[L4.2] City Specialization, Expansion, Queue & Economy Plan (`cityPlan`)", nb.CityAndEconomyPlan);
        AppendPanelSection(sb, "[L4.3] Research, Civics/Ideology & Religion Roadmap (`techAndSociety`)", nb.ResearchSocietyAndReligionPlan);
        AppendPanelSection(sb, "[L4.4] Per-Empire Diplomatic Promises, Grievances, Trade & Military Plan (`diplomacy`)", nb.DiplomacyAndMilitaryLedger);

        sb.AppendLine($"### [L4.5] Permanent Pinned Strategic Milestones (`pinMilestone` — {nb.PinnedMilestones.Count}/{EmpireStrategicMemoryStore.MaxPinnedMilestones} stored; FIFO rolling cap)");
        if (nb.PinnedMilestones.Count == 0)
        {
            sb.AppendLine("- *(Empty — pass `pinMilestone=...` in `save_notes` to pin durable multi-era commitments or key coordinates.)*");
        }
        else
        {
            for (int i = 0; i < nb.PinnedMilestones.Count; i++)
                sb.AppendLine($"- `#{i + 1}` {nb.PinnedMilestones[i]}");
        }
        sb.AppendLine();

        sb.AppendLine($"### [L4.6] Rolling Cross-Turn Decision Chronicle ({nb.TurnChronicle.Count} of max {EmpireStrategicMemoryStore.MaxChronicleEntriesStored} stored turn entries, oldest first)");
        if (nb.TurnChronicle.Count == 0)
        {
            sb.AppendLine("- *(No prior turn chronicle entries yet.)*");
        }
        else
        {
            foreach (string entry in nb.TurnChronicle)
                sb.AppendLine($"- {entry}");
        }

        return sb.ToString().TrimEnd();
    }

    private static void RenderPinnedMilestones(StringBuilder sb, EmpireStrategicNotebookDto nb, PromptVerbosity v, PromptBudgetPolicy policy)
    {
        var (maxFullPins, maxPinChars) = policy.ResolveL4PinsLimits(v.Level);
        int total = nb.PinnedMilestones.Count;
        int fullCount = Math.Min(maxFullPins, total);
        int olderCount = total - fullCount;
        sb.AppendLine(olderCount > 0
            ? $"### [L4.5] Permanent Pinned Strategic Milestones (`pinMilestone` — `{total}/{EmpireStrategicMemoryStore.MaxPinnedMilestones}` pinned; latest `{fullCount}` shown in full, older `{olderCount}` as one-line index; full notebook: `view_panel(tab=\"notes\")`)"
            : $"### [L4.5] Permanent Pinned Strategic Milestones (`pinMilestone` — `{total}/{EmpireStrategicMemoryStore.MaxPinnedMilestones}` pinned; FIFO rolling cap: adding a new pin at `{EmpireStrategicMemoryStore.MaxPinnedMilestones}/{EmpireStrategicMemoryStore.MaxPinnedMilestones}` automatically evicts the oldest entry)");

        if (total == 0)
        {
            sb.AppendLine("- *(Empty — pass `pinMilestone=...` in `save_notes` to pin durable multi-era commitments or key coordinates.)*");
            sb.AppendLine();
            return;
        }

        for (int i = 0; i < olderCount; i++)
            sb.AppendLine($"- `#{i + 1}` {TruncateWithEllipsis(nb.PinnedMilestones[i], PromptBudget.PinsIndexChars)}");
        for (int i = olderCount; i < total; i++)
            sb.AppendLine($"- {TruncateWithEllipsis(nb.PinnedMilestones[i], maxPinChars)}");
        sb.AppendLine();
    }

    private static void RenderChronicle(StringBuilder sb, EmpireStrategicNotebookDto nb, PromptVerbosity v, PromptBudgetPolicy policy)
    {
        var (maxFullEntries, maxChronicleChars) = policy.ResolveL4ChronicleLimits(v.Level);
        int total = nb.TurnChronicle.Count;
        int window = Math.Min(EmpireStrategicMemoryStore.MaxChronicleEntriesInPrompt, total);
        int fullCount = Math.Min(maxFullEntries, window);
        int digestCount = window - fullCount;
        sb.AppendLine(digestCount > 0
            ? $"### [L4.6] Rolling Cross-Turn Decision Chronicle (latest `{fullCount}` of `{total}` stored entries + `{digestCount}` older one-line digests; full notebook: `view_panel(tab=\"notes\")`)"
            : $"### [L4.6] Rolling Cross-Turn Decision Chronicle ({Math.Min(window, fullCount)} of {total} Turn Entries)");

        if (total == 0)
        {
            sb.AppendLine("- *(No prior turn chronicle entries yet.)*");
            return;
        }

        int windowStart = total - window;
        for (int i = windowStart; i < windowStart + digestCount; i++)
            sb.AppendLine($"- {TruncateWithEllipsis(nb.TurnChronicle[i], PromptBudget.ChronicleDigestChars)}");
        for (int i = windowStart + digestCount; i < total; i++)
            sb.AppendLine($"- {ChronicleExcerpt(nb.TurnChronicle[i], maxChronicleChars)}");
    }

    // A literal in the omitted middle must not cancel a one-shot host receipt.
    // This check only decides whether to expand. Preserve the original excerpt.
    private static bool ContainsOpeningReceiptLabel(string entry) =>
        entry.Contains("[Prior buyout T", StringComparison.OrdinalIgnoreCase) ||
        entry.Contains("[Prior procession T", StringComparison.OrdinalIgnoreCase) ||
        entry.Contains("[Final batch ", StringComparison.OrdinalIgnoreCase) ||
        entry.Contains("[Past own attack T", StringComparison.OrdinalIgnoreCase) ||
        entry.Contains("[Expired panel reads]", StringComparison.OrdinalIgnoreCase) ||
        entry.Contains("[Own moves T", StringComparison.OrdinalIgnoreCase) ||
        entry.Contains("[Earlier own action T", StringComparison.OrdinalIgnoreCase) ||
        entry.Contains("[Earlier own counter T", StringComparison.OrdinalIgnoreCase) ||
        entry.Contains("[Earlier agreement result", StringComparison.OrdinalIgnoreCase) ||
        entry.Contains("[Earlier battle result", StringComparison.OrdinalIgnoreCase) ||
        entry.Contains("[Earlier queue result", StringComparison.OrdinalIgnoreCase);

    // Only the normal first request may spend room left after all higher-priority
    // rows. Never trade a queue tail, letter, earlier entry or pin for a longer note.
    internal static string FillPreviousChronicle(EmpireStrategicNotebookDto nb, EmpireCompleteHumanView view,
        PromptBudgetPolicy policy, bool opening, int level, string layer, long outside)
        => FillBoundChronicle(nb,view,policy,opening,level,layer,outside,false);

    internal static string FillBoundChronicle(EmpireStrategicNotebookDto nb, EmpireCompleteHumanView view,
        PromptBudgetPolicy policy, bool opening, int level, string layer, long outside, bool three)
    {
        if (!opening || level != 0 || !policy.IsHighCapacity || outside <= 0 ||
            policy.TargetUserPromptChars < PromptBudgetPolicy.HighCapacity1M70.TargetUserPromptChars ||
            policy.SoftBudgetChars < PromptBudgetPolicy.HighCapacity1M70.SoftBudgetChars ||
            view.UnavailableSections is not { Count: 0 } ||
            view.Meta is not { IsAlive: true, Turn: > 1, EmpireIndex: >= 0, EmpireGuid: > 0, WorldSeed: null } m ||
            m.EmpireIndex != nb.EmpireIndex || string.IsNullOrWhiteSpace(m.GameId) || m.GameId != nb.GameId ||
            string.IsNullOrWhiteSpace(m.LoadId) || m.LoadId != nb.LoadId ||
            nb.LastUpdatedTurn != m.Turn - 1 || nb.FragmentTurn != nb.LastUpdatedTurn ||
            nb.ShortenedChronicleTurn == nb.LastUpdatedTurn ||
            nb.TurnChronicle is not { Count: > 0 and <= EmpireStrategicMemoryStore.MaxChronicleEntriesStored } rows ||
            nb.CurrentTurnFragments is not {} parts || parts.Count != (three ? 3 : 2) ||
            parts.Any(string.IsNullOrWhiteSpace) || parts.Distinct(StringComparer.Ordinal).Count() != parts.Count)
            return layer;
        string note = parts[0], summary = parts[^1];

        string entry = rows[^1];
        int limit = policy.ResolveL4ChronicleLimits(level).MaxChars;
        if (entry.Length <= limit || entry.Length > EmpireStrategicMemoryStore.HardChronicleEntryCharCeiling ||
            string.IsNullOrWhiteSpace(note) || string.IsNullOrWhiteSpace(summary) || note == summary ||
            note.Length + (long)summary.Length >= entry.Length || entry.Any(char.IsControl) ||
            entry.Contains('\u2028') || entry.Contains('\u2029') ||
            entry.Contains("<!-- LAYER", StringComparison.OrdinalIgnoreCase) ||
            entry.Contains("## [L", StringComparison.OrdinalIgnoreCase) ||
            ContainsOpeningReceiptLabel(entry) ||
            entry.Contains("[full: view_panel(tab=notes)]", StringComparison.Ordinal) ||
            entry.Contains("[section truncated", StringComparison.Ordinal) ||
            entry.Contains("[Storage notice ", StringComparison.Ordinal)) return layer;
        for (int i = 0; i < entry.Length; i++)
            if (char.IsSurrogate(entry[i]))
            {
                if (!char.IsSurrogatePair(entry, i)) return layer;
                i++;
            }

        // Preserve authored separators. Replay the same single-line merge in a
        // fresh DTO, without reading files or changing the persisted fragments.
        int turn = nb.LastUpdatedTurn;
        string tag = $"[T{turn}]";
        if (rows.Take(rows.Count - 1).Any(s => string.IsNullOrWhiteSpace(s) || s.StartsWith(tag, StringComparison.OrdinalIgnoreCase))) return layer;
        var replay = new EmpireStrategicNotebookDto();
        EmpireStrategicMemoryStore.UpsertDeduplicatedTurnChronicle(replay, turn, note, false);
        if (three) EmpireStrategicMemoryStore.UpsertDeduplicatedTurnChronicle(replay, turn, parts[1], false);
        EmpireStrategicMemoryStore.UpsertDeduplicatedTurnChronicle(replay, turn, summary, true);
        if (replay.ShortenedChronicleTurn != null || replay.TurnChronicle is not [string merged] ||
            merged != entry || !replay.CurrentTurnFragments.SequenceEqual(nb.CurrentTurnFragments)) return layer;

        string excerpt = ChronicleExcerpt(entry, limit);
        long size = layer.Length + (long)entry.Length - excerpt.Length;
        if (size > policy.ResolveL4TotalChars(level) ||
            outside > Math.Min(policy.SoftBudgetChars, policy.TargetUserPromptChars) - size ||
            !layer.EndsWith(Environment.NewLine + "- " + excerpt, StringComparison.Ordinal) ||
            layer != RenderForPrompt(nb, PromptVerbosity.Full, policy)) return layer;
        return layer[..^excerpt.Length] + entry;
    }

    // Include the most recent correction or summary even if earlier text filled the preview.
    private static string ChronicleExcerpt(string entry, int maxChronicleChars)
    {
        const string gap=" … [full: view_panel(tab=notes)] … ";
        if (entry.Length<=maxChronicleChars)return entry;
        int available=maxChronicleChars-gap.Length;
        int head=available/2, tail=entry.Length-(available-head);
        if (char.IsHighSurrogate(entry[head-1]))head--;
        if (char.IsLowSurrogate(entry[tail]))tail++;
        return entry[..head]+gap+entry[tail..];
    }

    private static void AppendSection(StringBuilder sb, string heading, string? content, string emptyPlaceholder, int maxChars)
    {
        string text = content?.Trim() ?? string.Empty;
        int len = text.Length;
        string sizeBadge = len > EmpireStrategicMemoryStore.SoftSectionCharLimit
            ? $" [`{len}/{EmpireStrategicMemoryStore.SoftSectionCharLimit}` chars — OVER SOFT LIMIT, condense completed items]"
            : (len > 0 ? $" [`{len}/{EmpireStrategicMemoryStore.SoftSectionCharLimit}` chars]" : string.Empty);
        sb.AppendLine($"### {heading}{sizeBadge}");
        if (len == 0)
        {
            sb.AppendLine($"- {emptyPlaceholder}");
        }
        else if (len > maxChars)
        {
            sb.AppendLine(TruncateWithEllipsis(text, maxChars));
            sb.AppendLine($"- *[section truncated to {maxChars} chars — full text: `view_panel(tab=\"notes\")`]*");
        }
        else
        {
            sb.AppendLine(text);
        }
        sb.AppendLine();
    }

    private static void AppendPanelSection(StringBuilder sb, string heading, string? content)
    {
        string text = content?.Trim() ?? string.Empty;
        int len = text.Length;
        sb.AppendLine($"### {heading} [`{len}/{EmpireStrategicMemoryStore.SoftSectionCharLimit}` chars]");
        sb.AppendLine(string.IsNullOrWhiteSpace(text)
            ? "- *(Empty — no saved content for this section yet.)*"
            : text);
        sb.AppendLine();
    }

    private static string TruncateWithEllipsis(string? value, int maxChars)
    {
        string s = value?.Trim() ?? string.Empty;
        if (s.Length <= maxChars) return s;
        int cut = Math.Max(0, maxChars - 3);
        if (cut > 0 && char.IsHighSurrogate(s[cut - 1]))
            cut--;
        return s[..cut].TrimEnd() + "...";
    }
}
