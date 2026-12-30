using System;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

// Synthetic evidence for current-protocol incoming replies only. Drafts, preparation
// orders and older protocols retain their own fixture contracts.
internal static class R294GiftReplyFixture
{
    internal static EmpireCompleteHumanView Observed(EmpireCompleteHumanView view)
    {
        var meta = view.Meta;
        meta.EmpireGuid = checked((ulong)(700 + meta.EmpireIndex));
        meta.SeatObservationSequence = 10L + meta.SandboxFrame;
        meta.CapturedAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(meta.SandboxFrame);
        return view;
    }

    internal static GameActionResultDto Ticket(GameActionCommandDto command) => new()
    {
        ActionId = command.ActionId,
        ActionType = command.ActionType,
        Succeeded = true,
        OrderType = "OrderDiplomaticAction",
        OrderResponse = "Valid",
        PostOrderResponse = "Valid",
        PostOrderResponseValue = 1,
        OutcomeKind = OrderOutcomeKind.PendingOrUnverified
    };

    internal static void RequireEvidence(GameActionCommandDto command, EmpireCompleteHumanView before,
        Func<EmpireCompleteHumanView> next)
    {
        void Pending(GameActionResultDto result, EmpireCompleteHumanView after, string missing)
        {
            var verdict = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                before.Meta.EmpireIndex, command, result, before, after);
            if (verdict.Outcome != OrderOutcomeKind.PendingOrUnverified)
                throw new InvalidOperationException("An incoming gift reply needs " + missing + ".");
        }

        // The former partial ticket cannot prove a reply, even with the expected balance.
        Pending(new() { Succeeded = true, OrderResponse = "Valid", OrderType = "OrderDiplomaticAction" },
            next(), "a bound native ticket");
        var unnumbered = Ticket(command);
        unnumbered.PostOrderResponseValue = null;
        Pending(unnumbered, next(), "the numeric post response");
        var owner = next();
        owner.Meta.EmpireGuid = 0;
        Pending(Ticket(command), owner, "a known receiving empire");
        var unsequenced = next();
        unsequenced.Meta.SeatObservationSequence = null;
        Pending(Ticket(command), unsequenced, "a seat observation");
        var undated = next();
        undated.Meta.CapturedAtUtc = default;
        Pending(Ticket(command), undated, "a capture time");
    }
}
