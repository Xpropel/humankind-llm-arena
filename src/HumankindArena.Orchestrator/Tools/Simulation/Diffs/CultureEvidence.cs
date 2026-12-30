using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static bool IsCultureEdit(string operation)=>operation is
        "evolve_culture" or "adopt_culture" or "transcend_culture" or "confirm_culture_change" or "cancel_culture_change";

    // Use only the named reservation and the phase actually observed for this
    // seat. Choosing, confirming and changing era are distinct engine events.
    private static (OrderOutcomeKind Outcome,string Feedback) CultureEvidence(
        GameActionCommandDto cmd,GameActionResultDto ticket,EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        var pending=(OrderOutcomeKind.PendingOrUnverified,
            "Culture order accepted. The requested culture and confirmation state have not both been verified. Refresh view_panel(tab='cultures') before making another selection.");
        bool strict=ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) ||
            ActionAvailabilityEvaluator.SupportsBridgeVersion(after,0,6,20);
        if(strict && (before.Meta.BridgeVersion!=after.Meta.BridgeVersion || !before.Meta.IsAlive || !after.Meta.IsAlive ||
            before.Meta.Turn<=0 || !IdentifiedObservation(before) || string.IsNullOrWhiteSpace(cmd.ActionId) ||
            cmd.ActionId!=ticket.ActionId || cmd.ActionType!=ticket.ActionType ||
            !ticket.Succeeded || IsTimeoutResult(ticket) || ticket.PostOrderResponse!="Valid" || ticket.OrderResponse!="Valid" ||
            !ConsistentNativeResult(ticket)))
            return (OrderOutcomeKind.PendingOrUnverified,
                "This culture order has no matching complete game receipt. Inspect the cultures panel before any retry.");
        if(!PlayerViewBoundary.SameFrameScope(before,after) ||
            string.IsNullOrWhiteSpace(before.Meta.GameId) || string.IsNullOrWhiteSpace(before.Meta.LoadId) ||
            after.Meta.SandboxFrame<=before.Meta.SandboxFrame || before.UnavailableSections?.Count!=0 ||
            after.UnavailableSections?.Count!=0 || before.EraAndCulture is not {} old || after.EraAndCulture is not {} now ||
            string.IsNullOrWhiteSpace(old.CurrentFactionName) || now.CurrentFactionName!=old.CurrentFactionName ||
            old.CurrentEraIndex!=now.CurrentEraIndex || ticket.OrderResponse!="Valid" ||
            ticket.PostOrderResponse is not (null or "" or "Valid"))return pending;
        // A current live selection is recorded twice in the same player
        // observation. Never fuse missing or contradictory card flags.
        static bool ConsistentSelection(EraAndCultureState state)=>state.NextFactionChoice is {} card &&
            state.CurrentEraIndex>=0 && card.NextFactionName==state.NextFactionName &&
            card.IsChosen==state.HasChosenNextFaction && state.IsNextFactionConfirmed is bool verified &&
            card.IsConfirmed==verified;
        if(strict && (!ConsistentSelection(old) || !ConsistentSelection(now)))return pending;
        var op=cmd.ActionType;
        bool changing=op is "transcend_culture" or "evolve_culture" or "adopt_culture";
        string? requested=cmd.Parameters.GetValueOrDefault(changing?"factionName":"expectedCulture");
        if(string.IsNullOrWhiteSpace(requested) || requested!=requested.Trim())return pending;
        bool Choice(EraAndCultureState state,bool confirm)
        {
            var detail=state.NextFactionChoice;
            return state.HasChosenNextFaction && state.NextFactionName==requested && state.Confirmation()==confirm &&
                (detail==null || detail.IsChosen && detail.NextFactionName==requested &&
                    (!detail.IsConfirmed.HasValue || detail.IsConfirmed==confirm));
        }
        static bool Empty(EraAndCultureState state)=>!state.HasChosenNextFaction &&
            state.NextFactionName==string.Empty && state.Confirmation()==false &&
            (state.NextFactionChoice==null || !state.NextFactionChoice.IsChosen &&
                state.NextFactionChoice.NextFactionName==string.Empty && state.NextFactionChoice.IsConfirmed!=true);
        if(changing)
        {
            // Defense-in-depth (!Empty(old)): require cancel before re-selecting.
            // Per raw IL [ERRATA-1], ComputeFactionStatus returns LockedByYou(1) for A
            // and LockedByEra(16) for B!=A while a reservation is held, so normal
            // IgnoreFactionStatus=false OrderChangeFaction(A->B) is rejected;
            // B5's missing UnlockFaction leak is only reachable via
            // IgnoreFactionStatus=true, OrderInstantChangeFaction, or save corruption.
            if(ticket.OrderType!="OrderChangeFaction" || !Empty(old) ||
                op=="transcend_culture" && requested!=old.CurrentFactionName ||
                !bool.TryParse(cmd.Parameters.GetValueOrDefault("confirm"),out var confirm) ||
                !Choice(now,confirm))return pending;
            if(!confirm)return (OrderOutcomeKind.Applied,
                $"Reserved {requested} (unconfirmed). Your current culture remains {now.CurrentFactionName}. "+
                $"Use culture_transition with target={requested} and op=confirm or op=cancel.");
        }
        else
        {
            if(!Choice(old,false))return pending;
            if(op=="cancel_culture_change")
            {
                if(ticket.OrderType!="OrderCancelChangeFaction" || !Empty(now))return pending;
                return (OrderOutcomeKind.Applied,$"Your reservation of {requested} was cleared. Recheck the cultures panel before selecting again.");
            }
            if(ticket.OrderType!="OrderConfirmChangeFaction" || !Choice(now,true))return pending;
        }
        if(LiveEraReadout.Transition(after) is {Length:>0} observed)
            return (OrderOutcomeKind.Applied,observed);
        return (OrderOutcomeKind.Applied,
            $"Confirmed {requested} as your next culture. The current observation still shows Era {now.CurrentEraIndex}, {now.CurrentFactionName}. Check the era after turn resolution.");
    }
}
