using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

/// <summary>
/// Batch 3 (P1): zero-engine-call pre-flight for the new culture-transition / spawn-position actions.
/// <para>
/// <c>change_unit_spawn_position</c> is fully validated in
/// <see cref="TryTranslateSpawnAndCultureCommand"/> (own City, Status=City, known spawn type, READY
/// candidate pin, flags echo), so no second check is needed here. The culture state machine pre-flight
/// mirrors the engine's two-boolean validators (IL-verified):
/// <c>OrderConfirmChangeFaction</c>/<c>OrderCancelChangeFaction</c> are legal only while the choice is
/// CHOSEN and NOT confirmed; after confirmation cancel is illegal (human UI hides the buttons too), and a
/// pending unconfirmed choice must be resolved before another adopt (human UI shows the confirmation view
/// instead of the culture gallery).
/// </para>
/// </summary>
public sealed partial class SimulationOrderToolHandler
{
    private static string? ValidateSpawnAndCulture(
        GameActionCommandDto cmd,
        EmpireCompleteHumanView view,
        Dictionary<string, string> p,
        string act,
        int worldW)
    {
        switch (act)
        {
            case "change_unit_spawn_position":
                return null; // fully pre-flighted in the translator (DTO-only, engine-parity candidate gate)

            case "evolve_culture":
            case "transcend_culture":
            case "adopt_culture":
            {
                var era = view.EraAndCulture;
                var (chosen, confirmed, pendingName) = ResolvePendingCulture(era);
                string pendingLabel = string.IsNullOrWhiteSpace(pendingName) ? "(name not exposed yet)" : pendingName;

                if (chosen && !confirmed)
                {
                    return $"ERROR [PendingCultureConfirmation]: `{pendingLabel}` is pending. {LiveSocietyReadout.CultureActions(view)}";
                }
                if (confirmed)
                {
                    return $"ERROR [NextEraAlreadyConfirmed]: the next-Era culture choice `{pendingLabel}` is already CONFIRMED " +
                           "and takes effect at turn resolution. Re-selecting/overwriting a confirmed choice is not available in the " +
                           "human UI and is rejected here for parity.";
                }
                if (era.IsNextEraUnlocked==false)
                {
                    return $"ERROR [NextEraLocked]: Era Stars `{HumankindArena.CliHost.EraDisplay.StarProgress(era.EraStarsEarned,era.EraStarsRequired)}` " +
                           "(`IsNextEraUnlocked=False`) — earn more Era Stars before adopting a next-Era culture.";
                }
                if (era.IsNextEraUnlocked == null && LiveEraReadout.Current(view))
                {
                    return "ERROR [NextEraUnlockStateUnknown]: Refresh view_panel(tab=\"cultures\") before adopting a culture.";
                }

                string factionName = (p.GetValueOrDefault("factionName") ?? string.Empty).Trim();
                bool retain = act == "transcend_culture" || (act == "adopt_culture" && factionName.Length == 0);
                if (retain) factionName = era.CurrentFactionName ?? string.Empty;
                if (era.HasNextFactionCatalog == false || (era.HasNextFactionCatalog == true && era.NextEraCultureOptions.Count == 0))
                    return "ERROR [CultureUnavailable]: No next-Era cultures listed for this empire. Refresh the cultures panel.";
                if (era.NextEraCultureOptions.Count > 0)
                {
                    var options=era.NextEraCultureOptions.Where(c=>c!=null && !string.IsNullOrWhiteSpace(c.FactionName))
                        .GroupBy(c=>c.FactionName,StringComparer.OrdinalIgnoreCase).ToArray();
                    var candidates=options.SingleOrDefault(g=>string.Equals(g.Key,factionName,StringComparison.OrdinalIgnoreCase));
                    var opt=candidates?.Count()==1 ? candidates.Single() : null;
                    if (opt==null || !opt.IsAvailable)
                    {
                        string kind=retain ? "Transcendence" : "Culture selection";
                        string reading=opt==null ? "No unique matching option." :
                            $"`{opt.FactionName}` is unavailable." +
                            (string.IsNullOrWhiteSpace(opt.Status) ? "" : $" Status=`{opt.Status}`.") +
                            (opt.LockingEmpireIndex is int owner && SocietyVisibility.VisibleCultureLock(view.Meta,opt,owner)
                                ? $" Locked by E{owner}." : "");
                        var available=options.Where(g=>g.Count()==1 && g.Single().IsAvailable)
                            .Select(g=>g.Key).ToArray();
                        return $"ERROR [CultureUnavailable]: {kind} at T{view.Meta.Turn} F{view.Meta.SandboxFrame}. {reading} "+
                            "Availability can change during simultaneous turns. No order sent. "+
                            (available.Length>0 ? $"Listed available IDs: {string.Join(", ",available)}." : "No unique available options shown.")+
                            " Refresh view_panel(tab=\"cultures\") before choosing.";
                    }
                }
                break;
            }

            case "confirm_culture_change":
            case "cancel_culture_change":
            {
                bool isConfirm = act == "confirm_culture_change";
                var era = view.EraAndCulture;
                var (chosen, confirmed, pendingName) = ResolvePendingCulture(era);

                string expected = (p.GetValueOrDefault("expectedCulture") ?? string.Empty).Trim();
                if (expected.Length > 0 && pendingName.Length > 0 &&
                    !string.Equals(expected, pendingName, StringComparison.Ordinal))
                {
                    return $"ERROR [TargetMismatch]: `target=\"{expected}\"` does not match the currently pending next-Era " +
                           $"culture `{pendingName}`. Refresh the cultures panel and use the exact pending target.";
                }

                if (era.MissingChoiceDetails())
                    return "ERROR [PendingChoiceDetailsUnavailable]: Refresh the cultures panel before resolving the reservation.";
                if (chosen && !confirmed)
                {
                    if (expected.Length==0)
                        return "ERROR [PendingCultureRequired]: Specify the exact pending culture target.";
                    if (isConfirm ? era.NextFactionChoice?.CanConfirm != true : era.NextFactionChoice?.CanCancel != true)
                        return "ERROR [CultureUnavailable]: Refresh the cultures panel to check the reservation buttons.";
                    break;
                }

                if (confirmed)
                {
                    return $"ERROR [CultureAlreadyConfirmed]: the next-Era culture choice `{pendingName}` is CONFIRMED and " +
                           "takes effect at turn resolution — cancel/confirm is no longer legal (the engine validator requires an " +
                           "UNCONFIRMED choice and the human UI hides the buttons after confirmation).";
                }

                return isConfirm
                    ? "ERROR [NoPendingCultureToConfirm]: there is no pending unconfirmed next-Era culture choice to confirm. " +
                      "Use `advance_era(culture=..., defer=true)` (or `advance_era(transcend=true, defer=true)`) first, then " +
                      "use culture_transition with op=confirm and that exact target."
                    : "ERROR [NothingToCancel]: there is no pending unconfirmed next-Era culture choice to cancel (no culture " +
                      "is reserved right now). Adopt one with `advance_era(..., defer=true)` if you want a reversible window.";
            }

            default:
                return null;
        }

        return null;
    }
}
