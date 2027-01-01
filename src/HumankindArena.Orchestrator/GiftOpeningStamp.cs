using System.Text.Json.Serialization;

namespace HumankindArena.Orchestrator;

// A local link between an earlier order and the optional history suffix.
// This is not a replay of the original tool body and does not credit a new order.
public sealed record GiftOpeningStamp(int Schema,string ReceiptId,int PrefixChars,string PrefixSha256);

public sealed partial class LlmStreamCallResult
{
    [JsonIgnore] internal object? GiftIssuer;
}

public sealed partial class EmpireTurnToolSession
{
    private void BindWakeClaim(LlmStreamCallResult result,ExpiredPanelReads.TacticalRequest? tactic)
    {
        result.TacticCandidate=tactic;
        if(!_replyOnly && _spentRounds==0)result.GiftIssuer=_strikeRound;
    }
}

public sealed partial class MatchTelemetryRecorder
{
    private void BindWakeClaims(LlmStreamCallResult result,LlmCallAuditRecord record)
    {
        record.PreviousTacticalReceiptId=Interlocked.Exchange(ref result.TacticCandidate,null)?.Finish(ExpiredPanels,record);
        record.PreviousGiftReceipt=ExpiredPanels.FinishGift(Interlocked.Exchange(ref result.GiftIssuer,null),record);
    }
}

internal sealed partial class ExpiredPanelReads
{
    private sealed record GiftWire(string Digest,DecisionViewStamp View,long Source,string Model,GiftOpeningStamp Link);

    internal GiftOpeningStamp? FinishGift(object? request,LlmCallAuditRecord row)
    {
        if(request==null)return null;
        lock(strikes){
            if(!strikes.TryGetValue(row.EmpireIndex,out var state) || state.Closed ||
               !ReferenceEquals(state.Token,request) || state.GiftWire is not {} proof)return null;
            strikes[row.EmpireIndex]=state with{GiftWire=null};
            return row is {Succeeded:true,ParseSucceeded:true,WireMatches:true,StreamRequested:false,
                Attempts:1,HttpStatusCode:200,PhaseKind:"Interactive",Round:1,SubPhase:1,SubPhaseIndex:1,
                PreviousQueueReceiptId:null,PreviousAgreementReceiptIds:null,PreviousTacticalReceiptId:null,
                PreviousRoundReceiptId:null,PreviousMoveSegments:null,PreviousGiftReceipt:null,
                BudgetCheck:{Enforced:true,PreflightViolation:null,PostflightViolation:null}} &&
                row.DecisionView==proof.View && row.RequestSha256==proof.Digest && row.EmpireIndex==proof.View.Seat &&
                row.Turn==proof.View.Turn && row.CallSequence>proof.Source && row.TimestampUtc.Offset==TimeSpan.Zero &&
                row.TimestampUtc>=proof.View.CapturedAtUtc && row.RequestedModel==proof.Model &&
                row.ServedModel==proof.Model && row.OutputCapExceeded!=true ? proof.Link:null;
        }
    }
}
