using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public sealed partial record ToolDeliveryProof
{
    // Local soft-budget protection only. This cannot be imported from a provider
    // message, a persisted transcript or a line that happens to look like an error.
    internal sealed class FirstPanelFailure
    {
        private readonly WeakReference<LlmToolCall> pair;
        private readonly int slot;
        private readonly string callHash,outputHash;

        private FirstPanelFailure(int at,LlmToolCall c,string text)
        {
            slot=at;pair=new(c);callHash=CallHash(c);outputHash=Hash(text);
        }

        private static string CallHash(LlmToolCall c)=>Hash(Hash(c.Id)+Hash(c.Name)+Hash(c.ArgumentsJson));

        internal bool Matches(int at,LlmToolCall c,string text)=>at==slot && c.Name=="view_panel" &&
            c.ArgumentsJson!=null && pair.TryGetTarget(out var saved) && ReferenceEquals(saved,c) &&
            CallHash(c)==callHash && Hash(text)==outputHash;

        // One transient instance for the assistant response. The call list is
        // already the sanitized, ordered copy that will go into the next request.
        internal sealed class Batch(List<LlmToolCall>? history)
        {
            private Dictionary<string,FirstPanelFailure>? markers;
            internal FirstPanelFailure? Find(string id)=>markers?.GetValueOrDefault(id);
            // Compare the submitted slot with the independent history copy before recording a read.
            internal bool MatchesOriginalSlot(int at,LlmToolCall call) =>
                history is {Count:>0 and <=64} && at>=0 && at<history.Count && history[at] is {} sent &&
                !string.IsNullOrWhiteSpace(call.Id) && sent.Id==call.Id && sent.Name==call.Name &&
                sent.ArgumentsJson==call.ArgumentsJson && history.Count(x=>x?.Id==call.Id)==1;

            internal void Capture(int seat,int turn,int round,long sequence,int at,LlmToolCall call,
                ToolProcessOutcome outcome,EmpireCompleteHumanView? view,ToolCallAuditLine row,string text)
            {
                if (outcome.Succeeded || call.Name!="view_panel" || history is not {Count:>0 and <=64} ||
                    at<0 || at>=history.Count || history[at] is not {} sent || string.IsNullOrWhiteSpace(call.Id) ||
                    string.IsNullOrWhiteSpace(call.ArgumentsJson) || sent.Id!=call.Id || sent.Name!=call.Name ||
                    sent.ArgumentsJson!=call.ArgumentsJson || text.Length>24_000 ||
                    row.Succeeded || row.OrderRows!=0 || row.VerifiedActions!=0 || row.IsEndTurnGate ||
                    row.ReceiptId!=null || row.PendingVerification || row.Observation!=null ||
                    row.Turn!=turn || row.Round!=round || row.EmpireIndex!=seat || row.ProviderCallSequence!=sequence ||
                    row.ToolCallId!=call.Id || row.ToolName!=call.Name || row.ArgumentsJson!=call.ArgumentsJson ||
                    outcome.AuditedActions is not {Count:0} || outcome.ReadAlert!=null || outcome.TurnAlert!=null ||
                    outcome.ErrorCode is not {Length:>0 and <=64} code || row.ErrorCode!=code ||
                    !code.All(char.IsAsciiLetterOrDigit) || round<1 || sequence<=0 ||
                    !ReferenceEquals(view,outcome.UpdatedView) ||
                    view?.Meta is not {IsAlive:true,WorldSeed:null,SeatObservationSequence:>0,SandboxFrame:>=0} m ||
                    turn<1 || seat<0 || m.EmpireIndex!=seat || m.Turn!=turn || m.CapturedAtUtc==default ||
                    string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
                    view.UnavailableSections is not {Count:0} || !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) ||
                    row.Delivery is not {Schema:1,PanelAlert:null} d ||
                    d.InputFrame!=m.SandboxFrame || d.ReturnedFrame!=d.InputFrame ||
                    d.InputObservation!=m.SeatObservationSequence || d.ReturnedObservation!=d.InputObservation ||
                    d.InputCapturedAtUtc!=m.CapturedAtUtc || d.ReturnedCapturedAtUtc!=d.InputCapturedAtUtc ||
                    text.TrimEnd().Length!=d.BodyChars || !d.HasFullBody(text))return;

                string body=outcome.Feedback;
                string head=$"[Panel page 1/1]\nERROR [{code}]: ";
                if (!TurnToolCatalog.TryParseArguments(call.Name,call.ArgumentsJson,out var args) ||
                    args.TryGetValue("page",out var page) && page!="1" ||
                    !body.StartsWith(head,StringComparison.Ordinal) || body.AsSpan(head.Length).Trim().IsEmpty ||
                    body.Contains("[Panel input T",StringComparison.Ordinal) ||
                    body.Contains("[Player view T",StringComparison.Ordinal) ||
                    body.Contains("[Superseded T",StringComparison.Ordinal) ||
                    body.AsSpan(head.Length).Contains("[Panel page ",StringComparison.Ordinal) ||
                    text!=$"[Panel input T{turn} E{seat} F{m.SandboxFrame}]\n"+body ||
                    text!=EmpireTurnToolSession.FramePlayerPanel(call,view,body))return;
                (markers??=new(StringComparer.Ordinal)).TryAdd(call.Id,new(at,sent,text));
            }
        }
    }
}
