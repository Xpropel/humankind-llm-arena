using HumankindArena.Contracts;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static string BattleCommandRejection(string code,GameActionCommandDto command,
        GameActionResultDto ticket,EmpireCompleteHumanView input,ToolSessionContext context,
        LlmToolCall call,LiveFailureRefresh? observed) =>
        input?.Meta is null ? "" : code switch
        {
            "BridgeRejected" when command.Parameters?.GetValueOrDefault("operation")==TacticalRules.Attack =>
                UnconfirmedBattleAttack(command,ticket,input,context,call,observed),
            "BridgeRejected" => UnconfirmedBattleMove(command,ticket,input),
            "BattleCursorUnavailable" when ticket.ValidationFrame>input.Meta.SandboxFrame =>
                LaterMoveCursor(command,ticket,input,context,call,observed),
            "BattleCursorUnavailable" => UnsentBattleCursor(command,ticket,input,context.EmpireIndex,context.Turn) is {Length:>0} prior
                ? prior : command.Parameters?.GetValueOrDefault("operation")==TacticalRules.Move
                    ? RoundMoveRefusal(command,ticket,input,context,call,observed)
                    : BattleSightRefusal(command,ticket,input,context,call,observed),
            _ => ""
        };

    // This rejection precedes posting, even if an order was built. Report only
    // what is known about the submitted seat selection. Never diagnose a
    // hidden obstruction or claim that an engine path has been checked.
    private static bool RejectedBattleSelection(GameActionCommandDto cmd,GameActionResultDto ticket)
    {
        const string message="Battle selection unavailable. Refresh your military panel and verify the phase, acting side, battle unit and visible cell.";
        return cmd?.ActionType=="battle_tactical" && !string.IsNullOrWhiteSpace(cmd.ActionId) &&
            ticket!=null && ticket.ActionId==cmd.ActionId && ticket.ActionType==cmd.ActionType &&
            !ticket.Succeeded && !IsTimeoutResult(ticket) && ticket.Message==message &&
            ticket.OutcomeKind==OrderOutcomeKind.Failed && ticket.ObservedBattleMove==null && ticket.ObservedTargetImpact==null &&
            ticket.ObservedTargetDeath==null && ticket.ObservedWallBreach==null && ticket.ObservedEndRound==null &&
            ticket.ObservedEndDeployment==null && string.IsNullOrEmpty(ticket.PathResultStatus) &&
            ticket.OrderResponse=="BridgeRejected" && string.IsNullOrEmpty(ticket.OrderType) && ticket.PostOrderResponse==null &&
            ticket.PostOrderResponseValue==null && string.IsNullOrEmpty(ticket.FailureCode) && ticket.EngineFailureFlags is not {Count:>0} &&
            ticket.ValidationReadings is not {Count:>0} && ticket.ValidationFrame==null && string.IsNullOrEmpty(ticket.ValidationStatus);
    }

    internal static string UnconfirmedBattleMove(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView view)
    {
        if(!RejectedBattleSelection(cmd,ticket) ||
            view?.Meta is not {EmpireIndex:>=0,Turn:>0,SeatObservationSequence:>0,SandboxFrame:>=0,WorldSeed:null,
                WorldWidth:>0,WorldHeight:>0,IsAlive:true} m || !IdentifiedObservation(view) ||
            view.UnavailableSections is not {Count:0} || !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) ||
            cmd.Parameters?.GetValueOrDefault("operation")!=TacticalRules.Move ||
            TacticalRules.Resolve(view,cmd.Parameters) is not {Phase:"ContenderRound",Unit:>0,From:>=0,To:>=0,
                Round:>=0,Target:"open",PenultimateTileIndex:null} q || q.Viewer!=m.EmpireIndex || q.From==q.To ||
            q.To>=(long)m.WorldWidth*m.WorldHeight || q.From>=(long)m.WorldWidth*m.WorldHeight)return "";
        string cell=$"{q.To%m.WorldWidth},{q.To/m.WorldWidth}";
        string selector=$"battle:{q.BattleGuid}:unit:{q.Unit}";
        string selected=$" No native move was posted. Selected at F{m.SandboxFrame}, battle {q.BattleGuid} round {q.Round}, "+
            $"unit {q.Unit} ({q.From%m.WorldWidth},{q.From/m.WorldWidth}) to ({cell}). The cause is unconfirmed. ";
        string point=$"{selector}:{q.To%m.WorldWidth}:{q.To/m.WorldWidth}";
        // These are read-only selectors for the submitted observation. A refresh may have changed the turn.
        if(LiveBattleMoves.Actor(view,q.Viewer,m.Turn,q.BattleGuid,q.Unit) &&
            TacticalRules.Same(q,TacticalRules.Select(view,q.BattleGuid,q.Unit,q.To,"inspect")))
        {
            var battle=TacticalRules.Find(view,q.BattleGuid);
            string scope=TacticalRules.SightScope(view,battle,q.To);
            return selected+(scope.Length==0?"":scope+" ")+"Sight and range alone cannot confirm a move. "+
                $"If still active, optional military reads: {selector}:moves (checked moves), {point} (one cell), "+
                $"battle:{q.BattleGuid}:roster (other units). No automatic retry.";
        }
        return selected+"A movement range lists candidates only. Do not repeat this order from the list. "+
            $"Inspect {point} for this exact cell. "+
            $"If no move is offered, inspect a different cell or another unit via battle:{q.BattleGuid}:roster. No automatic retry.";
    }
}
