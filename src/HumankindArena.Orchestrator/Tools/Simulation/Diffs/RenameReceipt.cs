using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static (OrderOutcomeKind Outcome,string Feedback) RenameReceipt(GameActionCommandDto cmd,
        GameActionResultDto ticket, EmpireCompleteHumanView before, EmpireCompleteHumanView after)
    {
        const string pending = "The requested display name has not been confirmed for this entity. Check a later frame before retrying.";
        if (string.IsNullOrWhiteSpace(cmd.ActionId) || ticket.ActionId != cmd.ActionId || ticket.ActionType != cmd.ActionType ||
            ticket.OrderType != "OrderRenameSimulationEntity" || ticket.OrderResponse != "Valid" ||
            ticket.PostOrderResponse is not (null or "" or "Valid") || string.IsNullOrEmpty(before.Meta.LoadId) ||
            string.IsNullOrEmpty(before.Meta.GameId) || after.Meta.SandboxFrame <= before.Meta.SandboxFrame ||
            !PlayerViewBoundary.SameFrameScope(before,after) || !EntityRename.Bound(before,cmd.Parameters))
            return (OrderOutcomeKind.PendingOrUnverified,pending);
        string kind=cmd.Parameters["kind"], id=cmd.Parameters["entityGuid"];
        var was=EntityRename.Find(before,kind,id);
        var now=EntityRename.Find(after,kind,id);
        string digest=EntityRename.Hash(cmd.Parameters["name"]);
        // The platform may verify text asynchronously. Confirm only the actual
        // current game reading and never claim that external verification finished.
        if (was == null || now == null || was.ReligionIndex != now.ReligionIndex ||
            was.UserNameHash == digest || now.UserNameHash != digest || now.EffectiveNameHash != digest)
            return (OrderOutcomeKind.PendingOrUnverified,pending);
        return (OrderOutcomeKind.Applied,$"The game now shows the requested name for {kind} entityId={id}.");
    }
}
