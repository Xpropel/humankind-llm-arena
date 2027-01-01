using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class EditableQueueToolHandler
{
    private enum QueueRead { New, Cached, OutOfOrder }

    private sealed class QueueObservationClock(EmpireCompleteHumanView start)
    {
        private long? sequence=start.Meta.SeatObservationSequence;
        private DateTimeOffset time=start.Meta.CapturedAtUtc;

        public static bool Ready(EmpireCompleteHumanView current,GameActionCommandDto cmd) =>
            !string.IsNullOrWhiteSpace(cmd.ActionId) && current.Meta.SandboxFrame>=0 &&
            !string.IsNullOrWhiteSpace(current.Meta.GameId) && !string.IsNullOrWhiteSpace(current.Meta.LoadId) &&
            current.UnavailableSections?.Count==0 && current.Meta.SeatObservationSequence is >0 &&
            current.Meta.CapturedAtUtc!=default;

        // A cached publication may reappear while the game advances. Never
        // consume a repeated payload even when it would confirm an edit.
        public QueueRead Check(EmpireCompleteHumanView next,int previousFrame)
        {
            var m=next.Meta;
            if(m.SandboxFrame==previousFrame && m.SeatObservationSequence==sequence && m.CapturedAtUtc==time)
                return QueueRead.Cached;
            if(m.SeatObservationSequence is not >0 || m.SeatObservationSequence<=sequence || m.CapturedAtUtc<=time)
                return QueueRead.OutOfOrder;
            sequence=m.SeatObservationSequence;
            time=m.CapturedAtUtc;
            return QueueRead.New;
        }
    }

    // A request sent to the bridge can fail the final queue check before posting.
    // Do not infer which source differed, or infer a refusal from a missing ticket.
    private static bool ResearchEditStoppedBeforePost(EmpireCompleteHumanView view, GameActionCommandDto cmd,
        GameActionResultDto result) =>
        QueueObservationClock.Ready(view,cmd) && PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion) &&
        cmd.ActionType is "move_technology" or "remove_technology_at" &&
        cmd.Parameters.TryGetValue(QueueIdentity.Field,out var token) && !string.IsNullOrEmpty(token) &&
        token==QueueIdentity.For(view,null) && result.ActionId==cmd.ActionId && result.ActionType==cmd.ActionType &&
        result is {Succeeded:false, IsTimeout:false, OutcomeKind:OrderOutcomeKind.Failed, OrderType:"",
            OrderResponse:"SelectionUnconfirmed", PostOrderResponse:null, PostOrderResponseValue:null,
            FailureCode:null, EngineFailureFlags:null, ValidationStatus:null, ValidationFrame:null,
            ValidationReadings:null, VerificationMessage:null,
            Message:"SelectionUnconfirmed. No order sent. Refresh the relevant player panel before deciding."};

    private static string PreviousResearchQueue(EmpireCompleteHumanView view)
    {
        const string title="- **Live Research Queue";
        var text=FormatLiveResearchQueueTimeline(view);
        return text.StartsWith(title,StringComparison.Ordinal)
            ? $"- **Last player queue F{view.Meta.SandboxFrame} before the check"+text[title.Length..]
            : "Check view_panel(tab='research') before selecting indices.";
    }

    // No fresh read accompanies these local failures. Suppress only the
    // timeline. Post status and the exact SelectionUnconfirmed path stay separate.
    private static string? UnrefreshedResearchEdit(EmpireCompleteHumanView view,string code,
        IReadOnlyList<(GameActionCommandDto Cmd, GameActionResultDto Res)> replies)
    {
        if (code is not ("SnapshotBusy" or "SnapshotUnavailable" or "PlayerTurnUnavailable" or
            "DispatchExpired" or "DispatchCheckFailed") || replies.Count!=1 ||
            !HumankindArena.CliHost.ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20)) return null;
        var (cmd,result)=replies[0];
        return cmd.ActionType is ("move_technology" or "remove_technology_at") &&
            result.ActionId==cmd.ActionId && result.ActionType==cmd.ActionType && result.OrderResponse==code &&
            result is {Succeeded:false,IsTimeout:false,OutcomeKind:OrderOutcomeKind.Failed,
                OrderType:"",PostOrderResponse:null,PostOrderResponseValue:null}
            ? "Research queue not refreshed. Recheck view_panel(tab=\"research\") for current zero-based indices before editing."
            : null;
    }

    // No refreshed list accompanies a failed selection check. Do not publish the
    // old positions, buyout amounts or availability under a live queue heading.
    private static string? CityQueueRefresh(ulong id,string code) =>
        code is "SelectionUnconfirmed" or "QueueChanged" or "QueueUnverified" or "SnapshotBusy" or "SnapshotUnavailable" or "PlayerTurnUnavailable"
             or "DispatchExpired" or "DispatchCheckFailed" or "RosterUnavailable"
            ? $"City queue unconfirmed. Recheck view_panel(tab=\"cities\",targetId=\"{id}:queue\") before using any index or quote."
            : null;

    // A coincidental queue change cannot authenticate a different order's ticket.
    private static bool QueueTicketMismatch(EmpireCompleteHumanView current, GameActionCommandDto cmd,
        GameActionResultDto result, bool strictReceipt) =>
        PlayerViewBoundary.SupportsLiveOrders(current.Meta.BridgeVersion) &&
        (NativeQueueOrder(cmd.ActionType) is not string native || result.OrderType != native ||
         result.OrderResponse != "Valid" || result.PostOrderResponse is not (null or "" or "Valid") ||
         strictReceipt && (result.PostOrderResponse!="Valid" || result.PostOrderResponseValue!=1 ||
            !string.IsNullOrEmpty(result.FailureCode) || result.EngineFailureFlags is {Count:>0}) ||
         cmd.ActionType=="move_technology" && (result.PostOrderResponseValue is not (null or 1) ||
            !string.IsNullOrEmpty(result.FailureCode) || result.EngineFailureFlags is {Count:>0}));
}
