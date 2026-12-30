using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

internal sealed partial class BattlePreviewIssues
{
    // One session, one committed read group. Preserve no selection text,
    // military label or panel contents. Parallel completion order is irrelevant.
    internal sealed class ReadGroup
    {
        private sealed record Scope(string Run,int Turn,int Round,long Sequence,int Frame,long Observation,DateTimeOffset Capture);
        private sealed record Echo(string Signature,ReadAlertBoundary Body);
        private readonly List<Echo> echoes=new();
        private Scope? batch;
        private DateTimeOffset issued;
        private int previewSlot;
        internal int Origin {get;private set;}=-1;
        internal bool Complete=>batch!=null && previewSlot>1 && echoes.Count>previewSlot;

        internal void Observe(ToolCallAuditLine t,EmpireCompleteHumanView? v,ToolProcessOutcome result,int slot,bool primary)
        {
            if(slot==1){echoes.Clear();batch=null;previewSlot=0;Origin=-1;issued=default;}
            if(slot!=1 && batch==null)return;
            bool preview=t.ToolName=="battle_preview";
            if(!primary || slot!=echoes.Count+1 || slot>16 ||
                (preview ? slot<2 || previewSlot!=0 || result.PreviewIssue is not {Resolved:false,City:false} :
                    t.ToolName!=(previewSlot==0?"map_route":"view_panel")) ||
                t is not {OrderRows:0,VerifiedActions:0,PendingVerification:false,IsEndTurnGate:false,Round:>0,
                    Observation:null,ReceiptId:null,ProviderCallSequence:long seq and >0,
                    Delivery:{Schema:1,BodyChars:>0,BodySha256:{Length:64}} d} ||
                t.Succeeded==preview || t.Succeeded!=result.Succeeded || t.ErrorCode!=(preview?"BattlePreviewUnavailable":"") ||
                !string.Equals(t.ErrorCode,result.ErrorCode,StringComparison.Ordinal) ||
                result.AuditedActions.Count!=0 || !ReferenceEquals(v,result.UpdatedView) ||
                string.IsNullOrWhiteSpace(t.ToolCallId) || string.IsNullOrWhiteSpace(t.ArgumentsJson) ||
                v?.Meta is not {SeatObservationSequence:>0} m || Run(v,t.EmpireIndex,t.Turn) is not string run ||
                d.InputFrame!=m.SandboxFrame || d.ReturnedFrame!=m.SandboxFrame ||
                d.InputObservation!=m.SeatObservationSequence || d.ReturnedObservation!=m.SeatObservationSequence ||
                d.InputCapturedAtUtc!=m.CapturedAtUtc || d.ReturnedCapturedAtUtc!=m.CapturedAtUtc ||
                t.TimestampUtc<m.CapturedAtUtc || t.TimestampUtc<issued)
            {
                batch=null;
                return;
            }
            var current=new Scope(run,t.Turn,t.Round,seq,m.SandboxFrame,m.SeatObservationSequence!.Value,m.CapturedAtUtc);
            if(slot==1)batch=current;
            if(batch!=current){batch=null;return;}
            if(preview){previewSlot=slot;Origin=result.PreviewIssue!.Origin;}
            issued=t.TimestampUtc;
            echoes.Add(new(CallKey(t.ToolCallId,t.ArgumentsJson,t.ToolName),new(d.BodyChars,d.BodySha256)));
        }

        internal bool Bound(string run,int turn,int round,long seq,MenuReceipt preview,
            List<LlmToolCall> calls,List<LlmChatMessage> history,int first,int bodyLength)
        {
            if(batch==null || batch!=new Scope(run,turn,round-1,seq,preview.Frame,preview.Observation,preview.Captured) ||
                previewSlot!=preview.Slot || previewSlot<2 || previewSlot>=calls.Count || calls.Count!=echoes.Count ||
                first<1 || first+calls.Count!=history.Count || bodyLength<=0)return false;
            for(int i=0;i<calls.Count;i++)
            {
                var t=calls[i];var row=history[first+i];
                if(t==null || string.IsNullOrWhiteSpace(t.Id) || string.IsNullOrWhiteSpace(t.ArgumentsJson) ||
                    t.Name!=(i+1<previewSlot?"map_route":i+1==previewSlot?"battle_preview":"view_panel") ||
                    row is not {Role:"tool",Content:string body,HostLimit:null,FirstError:null} ||
                    row.ToolCallId!=t.Id || row.Name!=t.Name || i+1<calls.Count && row.HostClock!=null ||
                    history.Count(x=>x.Role=="tool" && x.ToolCallId==t.Id)!=1 ||
                    echoes[i].Signature!=CallKey(t.Id,t.ArgumentsJson,t.Name))return false;
                int chars=i+1==calls.Count?bodyLength:body.Length;
                if(chars>body.Length || chars!=echoes[i].Body.Chars || ReadAlertBoundary.From(body[..chars])!=echoes[i].Body)
                    return false;
            }
            return true;
        }
    }
}
