using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

/// <summary>
/// Batch 3 (P1): ground-truth state-diff verification for the new spawn-position / culture-transition
/// actions. Registered after the Batch 1/2 domain verifiers in
/// <c>StateDiffVerifier.ClassifyStateDiffOutcome</c>; every uncovered action still falls back to the
/// Batch 1 three-state (Applied only with a confirmed diff, Timeout =&gt; PendingOrUnverified).
/// Failures always echo the live viewer-own DTO evidence (current spawn slot / READY candidates /
/// pending-culture booleans) so the model can correct course instead of seeing a bare rejection.
/// </summary>
public sealed partial class SimulationOrderToolHandler
{
    private static (bool VerifiedOk, string Feedback)? TryVerifySpawnAndCultureDiff(
        int empireIndex,
        GameActionCommandDto cmd,
        GameActionResultDto bridgeRes,
        EmpireCompleteHumanView before,
        EmpireCompleteHumanView after,
        Dictionary<string, string> p,
        string act,
        int worldW)
    {
        switch (act)
        {
            case "change_unit_spawn_position":
            {
                ulong.TryParse(p.GetValueOrDefault("settlementGuid"), out ulong cityGuid);
                string spawnType = (p.GetValueOrDefault("spawnType") ?? string.Empty).Trim();
                int.TryParse(p.GetValueOrDefault("tileIndex"), out int targetTile);

                var aCity = after.Settlements.FirstOrDefault(s => s.SettlementGuid == cityGuid);
                if (aCity == null)
                {
                    return (false,
                        $"Spawn point change could not be verified: City `{cityGuid}` is not in your own settlements in the " +
                        "fresh snapshot (it may have been merged/liberated/captured mid-turn).");
                }

                var aSlots = aCity.UnitSpawnSlots ?? new List<UnitSpawnSlotDto>();
                var aSlot = aSlots.FirstOrDefault(s =>
                    string.Equals(s.UnitSpawnType, spawnType, StringComparison.OrdinalIgnoreCase));
                var aSelectedCandidate = (aCity.AvailableSpawns ?? new List<AvailableSpawnDto>()).FirstOrDefault(sp =>
                    sp.TileIndex == targetTile &&
                    string.Equals(sp.UnitSpawnType, spawnType, StringComparison.OrdinalIgnoreCase) &&
                    sp.IsSelected);

                bool moved = (aSlot != null && aSlot.HasSpawnPoint && aSlot.TileIndex == targetTile) ||
                             aSelectedCandidate != null;
                if (moved)
                {
                    string coord = aSlot != null && aSlot.Column >= 0 && aSlot.Row >= 0
                        ? $"({aSlot.Column},{aSlot.Row})"
                        : (aSelectedCandidate != null && aSelectedCandidate.Column >= 0
                            ? $"({aSelectedCandidate.Column},{aSelectedCandidate.Row})"
                            : $"tile #{targetTile}");
                    string queueNote = aSlot != null && aSlot.HasAvailableUnitToBuild
                        ? " A unit of this spawn type is still buildable."
                        : string.Empty;
                    return (true,
                        $"Spawn point for `{spawnType}` on City `{cityGuid}` moved to {coord} (persistent for future units; " +
                        $"the engine revalidated the construction queue).{queueNote}");
                }

                return (false,
                    $"Spawn point for `{spawnType}` on City `{cityGuid}` did NOT change to tile #{targetTile}. " +
                    FormatSpawnSlotEvidence(aCity, spawnType) +
                    " Re-check `view_panel(tab=\"cities\")` and retry with another READY candidate pin (or move the blocking army first).");
            }

            case "adopt_culture":
            {
                var (chosen, confirmed, name) = ResolvePendingCulture(after.EraAndCulture);
                string requested = (p.GetValueOrDefault("factionName") ?? string.Empty).Trim();
                bool nameMatches = requested.Length > 0 && name.Length > 0 &&
                                   string.Equals(name, requested, StringComparison.Ordinal);
                if (chosen && !confirmed && nameMatches)
                {
                    string label = string.IsNullOrWhiteSpace(name) ? requested : name;
                    return (true,
                        $"Reserved next-Era culture **{OfficialEnglishLocalization.FormatDefinitionLabel(null, label)}** " +
                        $"(unconfirmed). {LiveSocietyReadout.CultureActions(after)}");
                }

                return (false,
                    "Next-Era culture reservation did not take effect (the culture may have been claimed by a rival earlier in " +
                    "simultaneous play). " + FormatCultureEcho(after) +
                    " Re-check `view_panel(tab=\"cultures\")` and pick a still-available culture.");
            }

            case "confirm_culture_change":
            {
                var (chosen, confirmed, name) = ResolvePendingCulture(after.EraAndCulture);
                if (chosen && confirmed)
                {
                    string label = string.IsNullOrWhiteSpace(name) ? "(pending culture)" : name;
                    int curEra = after.EraAndCulture.CurrentEraIndex;
                    return (true,
                        $"Next-Era culture **{OfficialEnglishLocalization.FormatDefinitionLabel(null, label)}** CONFIRMED " +
                        $"(EffectiveAtTurnEnd=`True`) — the era flips at turn resolution (`TurnEndPass_ChangeFactionIfNecessary`). " +
                        $"Remaining same-turn actions still run under Era `{curEra}`'s current culture, affinity, and Era-Star counters/thresholds; " +
                        "the culture/affinity swap, star-tier reset, and next-Era threshold calculation execute together at Turn End. " +
                        "This choice is now irreversible for the rest of the turn.");
                }
                return (false,
                    "Culture confirmation did not take effect (no pending unconfirmed choice was confirmed). " + FormatCultureEcho(after));
            }

            case "cancel_culture_change":
            {
                var (chosen, confirmed, name) = ResolvePendingCulture(after.EraAndCulture);
                var (beforeChosen, beforeConfirmed, beforeName) = ResolvePendingCulture(before.EraAndCulture);
                bool hadPendingBefore = (beforeChosen && !beforeConfirmed) || beforeName.Length > 0;
                bool cleared = !chosen && string.IsNullOrWhiteSpace(name);
                if (cleared && hadPendingBefore)
                {
                    return (true,
                        "Pending next-Era culture choice CANCELLED — the reserved culture is released back to all empires and " +
                        "`advance_era` is mounted again (you may adopt a different culture this turn).");
                }
                if (cleared)
                {
                    // Defensive: the pre-order snapshot never showed a pending choice, so a "cleared" after-view is NOT
                    // evidence that this order mutated anything (stale snapshot / duplicate call) - never claim Applied.
                    return (false,
                        "Culture cancellation could not be verified: no pending choice was reserved in the pre-order snapshot. " +
                        FormatCultureEcho(after));
                }
                return (false,
                    "Culture cancellation did not take effect (a choice is still pending). " + FormatCultureEcho(after) +
                    (confirmed
                        ? " The choice is already CONFIRMED — cancel is illegal after confirmation (engine + human-UI parity)."
                        : string.Empty));
            }

            default:
                return null;
        }
    }

    /// <summary>Live spawn-slot evidence for failure feedback (viewer-own settlement DTO only).</summary>
    internal static string FormatSpawnSlotEvidence(SettlementCompleteState city, string spawnType)
    {
        var slots = city.UnitSpawnSlots ?? new List<UnitSpawnSlotDto>();
        var matching = slots.FirstOrDefault(s =>
            string.Equals(s.UnitSpawnType, spawnType, StringComparison.OrdinalIgnoreCase));
        string current = matching == null
            ? "(no slot row for this type)"
            : matching.HasSpawnPoint
                ? $"tile #{matching.TileIndex} ({(matching.Column >= 0 && matching.Row >= 0 ? $"({matching.Column},{matching.Row})" : "coord unknown")})" +
                  $"{((matching.IsValidForSelection) ? ", valid" : ", INVALID")}" +
                  $"{(string.IsNullOrWhiteSpace(matching.FailureFlags) ? string.Empty : $", flags=`{matching.FailureFlags}`")}"
                : "(no spawn point stored)";

        var candidates = (city.AvailableSpawns ?? new List<AvailableSpawnDto>())
            .Where(sp => string.Equals(sp.UnitSpawnType, spawnType, StringComparison.OrdinalIgnoreCase))
            .ToList();
        string candidateList = candidates.Count > 0
            ? string.Join("; ", candidates.Take(8).Select(sp =>
                $"{FormatSpawnCoord(sp)}({(sp.CanSelectNow ? "READY" : $"BLOCKED:{sp.FailureFlags}")}){(sp.IsSelected ? " CURRENT" : string.Empty)}"))
            : "none";

        return $"[LiveSpawn: City=`{city.SettlementGuid}` Status=`{city.Status}`; Current {spawnType}={current}; " +
               $"{spawnType} candidates=[{candidateList}]]";
    }

    /// <summary>Live pending-culture evidence for failure feedback (viewer-own era DTO only).</summary>
    internal static string FormatCultureEcho(EmpireCompleteHumanView view)
    {
        var era = view?.EraAndCulture;
        if (era == null) return "[LiveCulture: unavailable]";
        var nc = era.NextFactionChoice;
        var (chosen, confirmed, name) = ResolvePendingCulture(era);
        return $"[LiveCulture: HasChosenNextFaction={era.HasChosenNextFaction}, IsNextFactionConfirmed={era.Confirmation()?.ToString() ?? "unknown"}, " +
               $"Chosen={chosen}, Confirmed={confirmed}, NextFactionName=`{(string.IsNullOrWhiteSpace(name) ? string.Empty : name)}`, " +
               $"CanConfirm={nc?.CanConfirm?.ToString() ?? "unknown"}, CanCancel={nc?.CanCancel?.ToString() ?? "unknown"}, " +
               $"Flags=`{(string.IsNullOrWhiteSpace(nc?.FailureFlags) ? "-" : nc!.FailureFlags)}`, " +
               $"IsNextEraUnlocked={era.IsNextEraUnlocked?.ToString() ?? "unknown"}, EraStars={HumankindArena.CliHost.EraDisplay.StarProgress(era.EraStarsEarned,era.EraStarsRequired)}]";
    }
}
