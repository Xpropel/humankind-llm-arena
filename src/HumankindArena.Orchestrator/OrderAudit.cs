using HumankindArena.Contracts;
namespace HumankindArena.Orchestrator;

// The legacy "Succeeded" flag controls retry behavior, not whether a player effect
// was observed. Preserve it for old consumers but never use it as proof of an effect.
internal static class OrderAudit
{
    internal const string Applied="Applied", Batch="VerifiedQueueMember", Pending="PendingOrUnverified",
        Rejected="Rejected", Ready="TurnControl", Meta="NotGameOrder";
    internal static string Kind(GameActionResultDto result)
    {
        if (result.OrderResponse=="NotGameOrder" || result.OrderType=="EmpireMemoryScratchpad") return Meta;
        if (result.ActionType=="end_turn" || result.OrderType=="OrderEmpireReady")return Ready;
        if (result.OutcomeKind==OrderOutcomeKind.PendingOrUnverified ||
            result.OrderResponse is "PendingUnverified" or "TimeoutPendingVerification" ||
            result.IsTimeout && result.OutcomeKind!=OrderOutcomeKind.Applied) return Pending;
        if (!result.Succeeded)return Rejected;
        if (result.OutcomeKind!=OrderOutcomeKind.Applied)return Pending;
        return result.OrderResponse=="VerifiedQueueBatch"?Batch:Applied;
    }

    internal static int VerifiedActions(IEnumerable<GameActionResultDto> rows)
    {
        int direct=0;
        bool batch=false;
        foreach(var row in rows)
        {
            switch (Kind(row))
            {
                case Applied:direct++;break;
                case Batch:batch=true;break;
            }
        }
        return direct+(batch?1:0);
    }
}
