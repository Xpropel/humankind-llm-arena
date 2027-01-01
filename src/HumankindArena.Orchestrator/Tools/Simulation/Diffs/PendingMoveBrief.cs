using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Keep this first line within the existing 180-character opening budget, including scope.
    private const string PendingMoveVerdict="OrderGoTo result Valid/Valid. Effect unconfirmed. Do not resubmit yet.";

    // Keep the full alert and the original body in the signed tool slot.
    // Only the two short, first-line projections can use this compact reminder.
    internal static string PendingMoveBrief(LlmToolCall call,EmpireCompleteHumanView? input,
        ToolProcessOutcome outcome,int seat,int turn)
    {
        const string warning="WARNING [PendingOrUnverified] ";
        string raw=outcome.Feedback;
        if(call.Name!="move_army" || outcome is not {Succeeded:false,ErrorCode:OrderAudit.Pending,
            ReadAlert:{Chars:>=5 and <=8192} leading,March:null,SeaForecast:null,
            UpdatedView:{Meta:{} b} after,
            AuditedActions:[{Cmd:{ActionType:"move_army",Parameters:{} p} cmd,Res:{
                OutcomeKind:OrderOutcomeKind.PendingOrUnverified,VerificationMessage:{Length:>0 and <=16384} vm} ticket}]} ||
            !vm.StartsWith(PendingMoveVerdict+" Army ",StringComparison.Ordinal) || raw.Length>32768 ||
            raw.Length<=leading.Chars || call.Id!=cmd.ActionId || string.IsNullOrWhiteSpace(call.Id))return raw;

        try{
            if(input?.Meta is not {BridgeVersion:"0.6.20",IsAlive:true,WorldSeed:null,EmpireGuid:>0} a ||
                !b.IsAlive || b.WorldSeed!=null || seat<0 || turn<1 || a.EmpireIndex!=seat || b.EmpireIndex!=seat ||
                a.Turn!=turn || b.Turn!=turn || a.EmpireGuid!=b.EmpireGuid || a.NumberOfMajorEmpires!=b.NumberOfMajorEmpires ||
                seat>=a.NumberOfMajorEmpires || a.WorldWrap!=b.WorldWrap ||
                !IdentifiedObservation(input) || !BoundNativeChange(cmd,ticket,"OrderGoTo",input,after) ||
                !ConsistentNativeResult(ticket) || ticket.PathResultStatus is not (null or "" or "Success") ||
                a.CapturedAtUtc==default || a.CapturedAtUtc>=b.CapturedAtUtc || a.SeatObservationSequence is not >0 ||
                !(b.SeatObservationSequence>a.SeatObservationSequence) ||
                !ulong.TryParse(p.GetValueOrDefault("armyGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out ulong id) ||
                id==0 || outcome.TargetKey!=p["armyGuid"] ||
                !int.TryParse(p.GetValueOrDefault("tileIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int goal) ||
                !MarchReading.Selected(call.ArgumentsJson,p,id,goal,a.WorldWidth,a.WorldHeight))return raw;

            string head=raw[..leading.Chars],reply=warning+vm;
            if(ReadAlertBoundary.From(head)!=leading || !ToolDeliveryProof.NoticePart(head,true) ||
                head.Contains(warning,StringComparison.OrdinalIgnoreCase) ||
                !raw.AsSpan(leading.Chars).StartsWith(reply,StringComparison.Ordinal))return raw;
            string tail=raw[(leading.Chars+reply.Length)..];
            if(outcome.TurnAlert is {} end){
                if(!ToolDeliveryProof.NoticePart(tail,false) || ReadAlertBoundary.From(tail)!=end ||
                    tail.Contains(warning,StringComparison.OrdinalIgnoreCase))return raw;
            }else if(tail.Length!=0)return raw;
            // Rebuild the same pending command and any independent battle notice
            // from these two views only. Never attribute that notice to the army.
            var read=ClassifyStateDiffOutcome(seat,cmd,ticket,input,after,null);
            if(read.Outcome!=OrderOutcomeKind.PendingOrUnverified ||
                read.Feedback+FormatNewlySpawnedActiveBattlesAlert(input,after,cmd.ActionType)!=vm)return raw;
            return warning+PendingMoveVerdict+" Pre-order alert.";
        }catch(Exception ex) when(ex is not (OperationCanceledException or OutOfMemoryException)){
            System.Diagnostics.Trace.TraceWarning("Kept the original pending movement summary ({0}).",ex.GetType().Name);
            return raw;
        }
    }
}
