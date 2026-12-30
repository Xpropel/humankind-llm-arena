using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    // =========================================================================
    // Batch 3 (P1): spawn-slot + next-Era culture-choice panel rendering.
    //   - Owner: B3-CliActions (Panels/** except PanelInspectorCore.cs).
    //   - Viewer-own data only: SettlementCompleteState.UnitSpawnSlots is emitted for the viewer's own
    //     settlements (foreign settlements always leave it empty); NextFactionChoice is this empire's
    //     private pending state. No E0/cursor UI snapshot is consumed anywhere here (Batch2 red line).
    //   - Old Bridge / archived snapshots: the new lists/booleans are fail-closed defaults, so every
    //     helper degrades to the legacy output (or to "" when there is nothing to show).
    // =========================================================================

    /// <summary>
    /// Batch 3 (P1): resolves the next-Era culture choice state from the consolidated
    /// <see cref="NextFactionChoiceDto"/> with the legacy <c>HasChosenNextFaction</c> /
    /// <c>IsNextFactionConfirmed</c> fallback (old snapshots). Returns false when nothing is chosen.
    /// </summary>
    internal static bool TryGetNextFactionChoicePanelState(
        EmpireCompleteHumanView? view,
        out bool chosen,
        out bool confirmed,
        out bool pending)
    {
        chosen = false;
        confirmed = false;
        pending = false;
        var ec = view?.EraAndCulture;
        if (ec == null)
            return false;

        chosen=ec.HasReservation();
        confirmed=chosen && ec.Confirmation()==true;
        pending=chosen && ec.Confirmation()==false && !ec.MissingChoiceDetails();
        return chosen;
    }

    /// <summary>
    /// Batch 3 (P1): one-line cities/research panel banner for a chosen-but-UNCONFIRMED next-Era culture
    /// (defer window). Empty unless a pending choice exists, so confirmed-only views keep their historic
    /// "Pending Era Transition (Effective at Turn End)" banner byte-compatible.
    /// </summary>
    internal static string FormatPendingCultureConfirmationPanelLine(EmpireCompleteHumanView? view)
    {
        if (view == null || !ActionAvailabilityEvaluator.HasPendingUnconfirmedCultureChoice(view))
            return string.Empty;

        var ec = view.EraAndCulture;
        var choice = ec.NextFactionChoice;
        string definitionName = ActionAvailabilityEvaluator.ResolvePendingCultureChoiceName(view);
        string displayName = !string.IsNullOrWhiteSpace(choice?.NextFactionDisplayName)
            ? choice!.NextFactionDisplayName!.Trim()
            : (!string.IsNullOrWhiteSpace(definitionName)
                ? OfficialEnglishLocalization.FormatDefinitionLabel(null, definitionName)
                : "next-Era culture");
        string cultureTag = !string.IsNullOrWhiteSpace(definitionName) &&
                            !definitionName.Equals(displayName, StringComparison.OrdinalIgnoreCase)
            ? $" (`{definitionName}`)"
            : string.Empty;

        var facts = new List<string>(3) { "IsChosen=`true`", "IsConfirmed=`false`" };
        if (choice != null)
        {
            facts.Add($"CanConfirm=`{choice.CanConfirm?.ToString() ?? "unknown"}`");
            facts.Add($"CanCancel=`{choice.CanCancel?.ToString() ?? "unknown"}`");
            if (LiveSocietyReadout.ObservedCultureTurn(view) is int first)
                facts.Add($"FirstObservedPendingTurn=`{first}`");
            else if (!LiveSocietyReadout.Current(view) && choice.PendingSinceTurn > 0)
                facts.Add($"PendingSinceTurn=`{choice.PendingSinceTurn}`");
        }
        string flags = LiveSocietyReadout.Current(view) ? string.Empty : choice?.FailureFlags?.Trim() ?? string.Empty;
        if (flags.Length > 0 && !flags.Equals("None", StringComparison.OrdinalIgnoreCase))
            facts.Add($"Flags=`{flags}`");

        return $"- **Culture Evolution — PENDING CONFIRMATION** {displayName}{cultureTag} ({string.Join(", ", facts)}). {LiveSocietyReadout.CultureActions(view)}";
    }

    /// <summary>
    /// Batch 3 (P1): multi-line cultures-panel section for the next-Era culture choice state machine —
    /// PENDING CONFIRMATION (chosen, not confirmed) vs CONFIRMED (effective at turn end). Renders the
    /// exact booleans the human NextFactionChoice panel uses (IsChosen / IsConfirmed / CanConfirm /
    /// CanCancel / FailureFlags / FirstObservedPendingTurn; legacy pre-0.6.17 archives may also
    /// render PendingSinceTurn). Empty when no choice is pending/confirmed.
    /// </summary>
    internal static string FormatNextFactionChoicePanelSection(EmpireCompleteHumanView? view)
    {
        if (view == null || !TryGetNextFactionChoicePanelState(view, out bool chosen, out bool confirmed, out bool pending) || !chosen)
            return string.Empty;

        var ec = view.EraAndCulture;
        var choice = ec.NextFactionChoice;
        string definitionName = ActionAvailabilityEvaluator.ResolvePendingCultureChoiceName(view);
        string displayName = !string.IsNullOrWhiteSpace(choice?.NextFactionDisplayName)
            ? choice!.NextFactionDisplayName!.Trim()
            : (!string.IsNullOrWhiteSpace(definitionName)
                ? OfficialEnglishLocalization.FormatDefinitionLabel(null, definitionName)
                : "next-Era culture");
        string cultureTag = !string.IsNullOrWhiteSpace(definitionName)
            ? $" (`{definitionName}`)"
            : string.Empty;
        bool dtoDetailed = choice != null &&
                           (choice.IsChosen || choice.IsConfirmed==true || !string.IsNullOrWhiteSpace(choice.NextFactionName));

        var sb = new StringBuilder(1024);
        if (ec.MissingChoiceDetails())
            return "### Next-Era Culture Choice\n- Reservation details unavailable. Refresh before confirming or canceling.";
        if (LiveEraReadout.Current(view) && confirmed)
            return "### Culture selection\n- "+LiveEraReadout.Transition(view);
        if (pending)
        {
            sb.AppendLine("### Next-Era Culture Choice — PENDING CONFIRMATION (chosen, NOT confirmed)");
            if (LiveEraReadout.Current(view))
                sb.AppendLine($"- Reserved {displayName}{cultureTag} | CurrentEra={ec.CurrentEraIndex} | IsChosen={chosen}, IsConfirmed={confirmed}");
            else sb.AppendLine($"- **Reserved Culture**: **{displayName}**{cultureTag} | Era `{ec.CurrentEraIndex} -> {ec.CurrentEraIndex + 1}` | IsChosen=`true`, IsConfirmed=`false`");
            var stateParts = new List<string>(4);
            if (dtoDetailed)
            {
                stateParts.Add($"CanConfirm=`{choice!.CanConfirm?.ToString() ?? "unknown"}`");
                stateParts.Add($"CanCancel=`{choice.CanCancel?.ToString() ?? "unknown"}`");
                if (LiveSocietyReadout.ObservedCultureTurn(view) is int first)
                    stateParts.Add($"FirstObservedPendingTurn=`{first}`");
                else if (!LiveSocietyReadout.Current(view))
                    stateParts.Add($"PendingSinceTurn=`{(choice.PendingSinceTurn > 0 ? choice.PendingSinceTurn.ToString() : "unknown")}`");
                string flags = LiveSocietyReadout.Current(view) ? string.Empty : choice.FailureFlags?.Trim() ?? string.Empty;
                if (flags.Length > 0 && !flags.Equals("None", StringComparison.OrdinalIgnoreCase))
                    stateParts.Add($"Flags=`{flags}`");
                if (LiveSocietyReadout.Current(view) && ec.EraStarsRequired>0 && ec.EraStarsEarned>=0)
                    stateParts.Add($"EraStars=`{ec.EraStarsEarned}/{ec.EraStarsRequired}`");
                else if (!LiveSocietyReadout.Current(view) && !string.IsNullOrWhiteSpace(choice.UnlockRequirement))
                    stateParts.Add($"UnlockRequirement=`{choice.UnlockRequirement}`");
            }
            else
            {
                stateParts.Add("NextFactionChoice detail not extracted by this Bridge; state derived from legacy HasChosenNextFaction/IsNextFactionConfirmed");
            }
            sb.AppendLine($"- **State**: {string.Join(", ", stateParts)}");
            sb.AppendLine("- "+LiveSocietyReadout.CultureActions(view));
            sb.AppendLine("- The era change applies at turn end only after confirmation.");
        }
        else if (confirmed)
        {
            sb.AppendLine("### Next-Era Culture Choice — CONFIRMED (effective at Turn End)");
            sb.AppendLine($"- **Confirmed Culture**: **{displayName}**{cultureTag} | Era `{ec.CurrentEraIndex} -> {ec.CurrentEraIndex + 1}` | IsConfirmed=`true`, EffectiveAtTurnEnd=`True` — `TurnEndPass_ChangeFactionIfNecessary` applies it at Turn End; the choice can no longer be cancelled (engine validator + human UI hide cancel once confirmed).");
            sb.AppendLine($"- **Same-Turn Timing Rule**: Your current Era `{ec.CurrentEraIndex}` culture, affinity, and Era-Star counters/thresholds stay live for the remainder of this turn (remaining same-turn builds/kills/yields still credit Era `{ec.CurrentEraIndex}` scores); the culture/affinity swap, star-tier reset, and Era `{ec.CurrentEraIndex + 1}` threshold calculation execute together at Turn End (`ApplyFactionChange` -> `PickCurrentEraStars`). Next-Era thresholds are never previewed in human UI before Turn End.");
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// Batch 3 (P1): legacy-compatible candidate pin line for the cities panel
    /// (<c>- **Unit Spawn Points**: Land@(x,y)[flags]; ...</c>). When the Batch-3 flags are present it
    /// appends <c>[SELECTED]</c> / <c>[READY]</c> markers mirroring the human spawn-pin interactive state.
    /// </summary>
    internal static string FormatUnitSpawnCandidatePanelLine(SettlementCompleteState? city)
    {
        var candidates = city?.AvailableSpawns;
        if (candidates == null || candidates.Count == 0)
            return string.Empty;

        bool hasBatch3Flags = candidates.Any(sp => sp != null && (sp.CanSelectNow || sp.IsSelected));
        string entries = string.Join("; ", candidates.Where(sp => sp != null).Select(sp =>
        {
            string markers = hasBatch3Flags
                ? $"{(sp.IsSelected ? " [SELECTED]" : string.Empty)}{(sp.CanSelectNow ? " [READY]" : string.Empty)}"
                : string.Empty;
            return $"{sp.UnitSpawnType}@({sp.Column},{sp.Row})[{sp.FailureFlags}]{markers}";
        }));
        return "- **Unit Spawn Points**: " + entries;
    }

    internal const int LegacyUnitSpawnSlotPanelLimit = 4;

    /// <summary>
    /// Batch 3 (P1): cities-panel rows for the CURRENT per-<c>UnitSpawnType</c> spawn slots of one own
    /// City (engine <c>Settlement.UnitSpawnPositionsPerUnitSpawnType</c>, legacy cap of 4 rows for compact
    /// callers). Use <see cref="FormatUnitSpawnSlotPanelLinesForPolicy"/> or
    /// <see cref="FormatUnitSpawnSlotPanelLinesWithLimit"/> for HighCapacity/full rendering. Shows type,
    /// position, IsSelected / CanSelectNow / FailureFlags and — only when a legal alternative READY pin
    /// exists — the exact <c>change_unit_spawn_position</c> call shape. Foreign/Bridge-old views emit
    /// nothing (fail-closed).
    /// </summary>
    internal static List<string> FormatUnitSpawnSlotPanelLines(EmpireCompleteHumanView? view, SettlementCompleteState? city) =>
        FormatUnitSpawnSlotPanelLinesWithLimit(view, city, LegacyUnitSpawnSlotPanelLimit);

    internal static List<string> FormatUnitSpawnSlotPanelLinesForPolicy(
        EmpireCompleteHumanView? view,
        SettlementCompleteState? city,
        PromptBudgetPolicy? policy) =>
        FormatUnitSpawnSlotPanelLinesWithLimit(
            view,
            city,
            policy?.IsHighCapacity == true ? int.MaxValue : LegacyUnitSpawnSlotPanelLimit);

    internal static List<string> FormatUnitSpawnSlotPanelLinesWithLimit(
        EmpireCompleteHumanView? view,
        SettlementCompleteState? city,
        int maxRows)
    {
        var lines = new List<string>();
        if (view == null || city == null ||
            !string.Equals(city.Status, "City", StringComparison.OrdinalIgnoreCase))
        {
            return lines;
        }

        var slots = city.UnitSpawnSlots;
        if (slots == null || slots.Count == 0)
            return lines;

        var allRows = slots.Where(s => s != null).ToList();
        if (allRows.Count == 0)
            return lines;
        bool unbounded = maxRows == int.MaxValue;
        int limit = maxRows < 0 ? 0 : maxRows;
        var rows = unbounded ? allRows : allRows.Take(limit).ToList();

        lines.Add("- **Unit Spawn Slots (current persistent spawn point per type; City-only `change_unit_spawn_position`)**:");
        foreach (var slot in rows)
        {
            string type = string.IsNullOrWhiteSpace(slot.UnitSpawnType) ? "unknown" : slot.UnitSpawnType.Trim();
            bool hasPosition = slot.HasSpawnPoint && slot.TileIndex >= 0 && slot.Column >= 0 && slot.Row >= 0;
            string positionTag = hasPosition
                ? $"CURRENT=`({slot.Column},{slot.Row})` tile=`{slot.TileIndex}`"
                : "CURRENT=`none` (no stored spawn point for this type)";
            var tags = new List<string>(4) { $"Selected=`{slot.IsSelected}`", $"CanSelectNow=`{slot.CanSelectNow}`" };
            if (slot.BuildAvailabilityKnown)
                tags.Add($"BuildableUnit={slot.HasAvailableUnitToBuild}");
            if (slot.IsValidForSelection)
                tags.Add("CurrentValid=`true`");
            else if (hasPosition)
                tags.Add("CurrentValid=`false`");
            string flags = slot.FailureFlags?.Trim() ?? string.Empty;
            if (flags.Length > 0 && !flags.Equals("None", StringComparison.OrdinalIgnoreCase))
                tags.Add($"Flags=`{flags}`");
            lines.Add($"  - `{type}`: {positionTag} | {string.Join(", ", tags)}");
        }
        if (!unbounded && allRows.Count > limit)
        {
            lines.Add($"  - (+{allRows.Count - limit} more; use map_city(cityId={city.SettlementGuid}))");
        }

        bool slotReady = allRows.Any(s => s.CanSelectNow);
        bool readyAlternative = (city.AvailableSpawns ?? new List<AvailableSpawnDto>())
            .Any(sp => sp != null && sp.CanSelectNow && !sp.IsSelected);
        if (slotReady && readyAlternative)
        {
            lines.Add($"  - **Move A Spawn Point (`change_unit_spawn_position`)**: `change_unit_spawn_position(cityId={city.SettlementGuid}, spawnType=<READY type above>, x=..., y=...)` using a `[READY]` pin from the Unit Spawn Points list that is not already `[SELECTED]`. No cost/no cooldown; the engine persists the new point and revalidates this City's construction queue (verifies `ConstructibleHelper.CheckSpawnPosition`).");
        }
        return lines;
    }
}
