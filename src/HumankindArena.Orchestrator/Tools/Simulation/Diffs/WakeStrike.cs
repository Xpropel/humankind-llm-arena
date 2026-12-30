using System.Globalization;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Consume only the committed single-order row. Never replay the previous tool body.
    internal static (decimal Before,decimal After)? StationaryRead(ToolCallAuditLine row,
        EmpireCompleteHumanView before,ToolProcessOutcome outcome)
    {
        if(row is not {ToolName:"battle_command",Succeeded:true,PendingVerification:false,
               VerifiedActions:1,OrderRows:1,IsEndTurnGate:false,DegradedSoftGatePass:false,
               ProviderCallSequence:long seq,Observation:{} obs,Delivery:{} delivery} ||
           !string.IsNullOrEmpty(row.ErrorCode) || outcome.AuditedActions is not [(var cmd,var ticket)] ||
           outcome.UpdatedView is not {} after || ticket?.OutcomeKind!=OrderOutcomeKind.Applied ||
           ticket.ObservedTargetImpact?.Selection is not {} q ||
           OwnAttackRead(row.ReceiptId,row.ToolCallId,seq,row.EmpireIndex,row.Turn,before,outcome,true) is not {} own ||
           !OriginalAttack(row.ArgumentsJson,q,own.Width,own.Height) ||
           delivery!=ToolDeliveryProof.Capture(outcome.Feedback,row.EmpireIndex,row.Turn,before,after,row.ToolName,
               row.ArgumentsJson,action:row.ToolCallId) || delivery.InputFrame!=own.Start || delivery.ReturnedFrame!=own.End ||
           obs.GameId!=own.Game || obs.LoadId!=own.Load || obs.EmpireIndex!=own.Seat || obs.Turn!=own.Turn ||
           obs.InputFrame!=own.Start || obs.ReturnedFrame!=own.End || obs.ActionIds is not [var id] || id!=row.ToolCallId ||
           obs.Input.ValueKind!=JsonValueKind.Object || obs.Returned is not {ValueKind:JsonValueKind.Object} returned ||
           PlayerOrderObservation.Capture(own.Seat,own.Turn,before,outcome) is not {Returned:{} end} fresh ||
           obs.Input.GetRawText()!=fresh.Input.GetRawText() || returned.GetRawText()!=end.GetRawText())return null;
        // Accept only the recomputed action and exactly the selected own HP observation.
        var evidence=BattleOrderEvidence(own.Seat,cmd,ticket,before,after);
        var verified=VerifySimulationStateDiffOutcome(own.Seat,cmd,ticket,before,after);
        string side=ObservedTacticalChange(cmd,before,after);
        string expected=FormattableString.Invariant(
            $"\nOwn observations F{own.Start} -> F{own.End}: battleUnitId={q.Unit} HP {own.Before*100:G29}% -> {own.After*100:G29}%. Other actions may have occurred in this interval.");
        if(own.Before==own.After || side!=expected || !evidence.HasValue ||
           evidence.Value.Outcome!=OrderOutcomeKind.Applied || evidence.Value.Feedback+side!=verified.Feedback ||
           verified.Outcome!=OrderOutcomeKind.Applied || ticket.VerificationMessage!=verified.Feedback)return null;
        return (own.Before,own.After);
    }

    private static bool OriginalAttack(string text,BattleCellRequest q,int width,int height)
    {
        if(string.IsNullOrEmpty(text) || text.Length>1024 || q.To<0 || q.To>=(long)width*height)return false;
        using var doc=JsonDocument.Parse(text);
        var json=doc.RootElement;
        bool Id(string name,string value)=>json.TryGetProperty(name,out var x) && x.ValueKind==JsonValueKind.String && x.GetString()==value;
        bool Axis(string name,int value)=>json.TryGetProperty(name,out var x) && x.ValueKind==JsonValueKind.Number &&
            x.TryGetInt32(out int v) && v==value;
        return json.ValueKind==JsonValueKind.Object && json.EnumerateObject().Count()==5 &&
            Id("action",TacticalRules.Attack) && Id("battleId",q.BattleGuid.ToString(CultureInfo.InvariantCulture)) &&
            Id("battleUnitId",q.Unit.ToString(CultureInfo.InvariantCulture)) && Axis("x",q.To%width) && Axis("y",q.To/width);
    }
}
