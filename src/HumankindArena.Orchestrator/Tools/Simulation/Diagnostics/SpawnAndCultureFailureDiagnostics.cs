using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

/// <summary>
/// Batch 3 (P1): engine-diagnostic backfill for the new spawn-position / culture-transition actions.
/// Appended by <see cref="AppendEngineDiagnostics"/> on definitive Bridge failures so the model always sees
/// the LIVE viewer-own DTO evidence (current spawn slot, target candidate flags, pending-culture booleans)
/// plus a concrete next step instead of a bare `Invalid`. Timeout keeps the Batch 1 three-state semantics
/// (this helper is only reached on definitive failures).
/// </summary>
public sealed partial class SimulationOrderToolHandler
{
    /// <summary>Live spawn-slot + target-candidate evidence for a rejected <c>change_unit_spawn_position</c>.</summary>
    internal static string FormatSpawnPositionFailureEcho(Dictionary<string, string> p, EmpireCompleteHumanView view)
    {
        if (view == null) return string.Empty;
        ulong.TryParse(p.GetValueOrDefault("settlementGuid"), out ulong cityGuid);
        int.TryParse(p.GetValueOrDefault("tileIndex"), out int targetTile);
        string spawnType = (p.GetValueOrDefault("spawnType") ?? string.Empty).Trim();
        if (spawnType.Length == 0) spawnType = "?";

        var city = view.Settlements.FirstOrDefault(s => s.SettlementGuid == cityGuid);
        if (city == null)
        {
            return $" [LiveSpawn: City `{cityGuid}` was not found among your own settlements in the current snapshot — re-check " +
                   "`view_panel(tab=\"cities\")` (the city may have been merged/captured mid-turn).]";
        }

        var targetCandidate = (city.AvailableSpawns ?? new List<AvailableSpawnDto>()).FirstOrDefault(sp =>
            sp.TileIndex == targetTile && string.Equals(sp.UnitSpawnType, spawnType, StringComparison.OrdinalIgnoreCase));
        string targetFlags = targetCandidate == null
            ? "candidate-missing"
            : (string.IsNullOrWhiteSpace(targetCandidate.FailureFlags) ? "None" : targetCandidate.FailureFlags);
        string selectedNote = targetCandidate?.IsSelected == true ? " (currently selected)" : string.Empty;
        string next = targetCandidate == null
            ? "The target tile is not a candidate spawn pin of this City/type — pick a READY pin from the cities panel and retry."
            : DescribeSpawnFailureFlags(targetCandidate.FailureFlags);

        return $" {FormatSpawnSlotEvidence(city, spawnType)} Target `{spawnType}` tile #{targetTile}{selectedNote} " +
               $"CandidateFlags=`{targetFlags}`. {next}";
    }

    /// <summary>Live pending-culture evidence for a rejected adopt/confirm/cancel culture transition.</summary>
    internal static string FormatCultureTransitionFailureEcho(
        string act,
        Dictionary<string, string> p,
        EmpireCompleteHumanView view)
    {
        if (view == null) return string.Empty;
        var (chosen, confirmed, name) = ResolvePendingCulture(view.EraAndCulture);
        string next;
        if (confirmed)
        {
            next = "The pending choice is already CONFIRMED (irreversible until turn end; engine + human-UI parity).";
        }
        else if (chosen)
        {
            next = LiveSocietyReadout.CultureActions(view);
        }
        else if (act.Equals("adopt_culture", StringComparison.OrdinalIgnoreCase) ||
                 act.Equals("evolve_culture", StringComparison.OrdinalIgnoreCase) ||
                 act.Equals("transcend_culture", StringComparison.OrdinalIgnoreCase))
        {
            var era = view.EraAndCulture;
            string stars = era?.EraStarsEarned is int earned
                ? earned.ToString(CultureInfo.InvariantCulture) : "unknown";
            string req = era?.EraStarsRequired is int required
                ? required.ToString(CultureInfo.InvariantCulture) : "unknown";
            string unlocked = era?.IsNextEraUnlocked?.ToString() ?? "unknown";
            string availOpts = era?.NextEraCultureOptions is { } options
                ? options.Count(o => o != null && o.IsAvailable).ToString(CultureInfo.InvariantCulture)
                : "unknown";
            next = $"EraStars={stars}/{req}, NextEraUnlocked={unlocked}, AvailableCultures={availOpts}. " +
                   "Check view_panel(tab=\"cultures\") for current star thresholds and unclaimed cultures.";
        }
        else
        {
            next = "There is no pending unconfirmed culture choice to transition — adopt one with " +
                   "`advance_era(..., defer=true)` first if you want a confirm/cancel window.";
        }
        return $" {FormatCultureEcho(view)} {next}";
    }
}
