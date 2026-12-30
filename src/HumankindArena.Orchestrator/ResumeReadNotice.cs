using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public sealed partial class EmpireTurnToolSession
{
    // A bounded note for an explicitly resumed session. Never restore messages,
    // arguments, order payloads, names supplied by users, answers or provider identifiers.
    internal void ContinueWithReadNotice(TrialReplies source,TrialReplies.ProviderPause pause,EmpireCompleteHumanView view)
    {
        ContinueInterrupted(pause);
        if (_interruption!=null && ReadResumeNote(source,pause,view,_turn,_empireIndex,
                Math.Clamp(_config.PlayerRoundsPerTurn,1,100)) is {} extra)
            _interruption+="\n"+extra;
    }

    internal static string? ReadResumeNote(TrialReplies source,TrialReplies.ProviderPause pause,
        EmpireCompleteHumanView view,int turn,int seat,int limit)
    {
        int r=pause.Spent-1;
        if (seat<0 || turn<=0 || r<1 || !pause.Valid(seat,turn,limit) || source.OfficialContinuation ||
            source.Waves!=0 || source.Turn!=turn || !source.Seats.Contains(seat) || source.Pending.Contains(seat) ||
            !ReferenceEquals(source.Interrupted.GetValueOrDefault(seat),pause) ||
            string.IsNullOrWhiteSpace(source.Game) || string.IsNullOrWhiteSpace(source.Load) ||
            view?.Meta is not {} meta || meta.GameId!=source.Game || meta.LoadId!=source.Load ||
            !meta.IsAlive || meta.EmpireIndex!=seat || meta.Turn!=turn || meta.EmpireGuid==0 ||
            meta.WorldSeed!=null || meta.SeatObservationSequence is not long observation || observation<=0 ||
            meta.SandboxFrame<0 || meta.CapturedAtUtc==default || meta.CapturedAtUtc.Offset!=TimeSpan.Zero ||
            view.UnavailableSections is not {Count:0})return null;
        var prior=source.EarlierCalls.Where(c=>c.EmpireIndex==seat).OrderBy(c=>c.CallSequence).ToArray();
        if (prior.Length!=pause.Spent || prior.Where((c,i)=>c.Turn!=turn || c.PhaseKind!="Interactive" ||
                c.SubPhase!=1 || c.SubPhaseIndex!=1 || c.Round!=i+1 || c.CallIndexWithinTurn!=i+1 ||
                c.CallSequence<=0 || c.TimestampUtc==default || i>0 && (c.CallSequence<=prior[i-1].CallSequence ||
                    c.TimestampUtc<=prior[i-1].TimestampUtc)).Any())return null;
        var p=prior[^2];var f=prior[^1];
        // Eligibility is checked separately by TrialReplies. This hint confers no retry rights.
        if (!p.Succeeded || p.HttpStatusCode!=200 || !p.ParseSucceeded || p.WireMatches!=true || p.StreamRequested!=false ||
            p.FinishReason!="tool_calls" || p.ReturnedToolDigests is not {Length:>0 and <=64} hashes ||
            f.HttpStatusCode!=502 || f.FinalTransportStage!="HttpStatus" || f.Succeeded || f.ParseSucceeded ||
            f.Attempts!=1 || f.TransportTraceVersion!=1 || f.WireMatches!=false || f.PromptUsageReported ||
            f.CompletionUsageReported || f.UsageReported || f.CacheUsageReported || f.ReasoningUsageReported ||
            f.PromptTokens!=null || f.CompletionTokens!=null || f.TotalTokens!=null || f.ReasoningTokens!=null ||
            f.CachedTokens!=null || f.ReasoningChars!=0 || !string.IsNullOrEmpty(f.ServedModel) || !string.IsNullOrEmpty(f.FinishReason) ||
            f.StreamRequested!=false || f.CommandCount!=0 || f.ResponseChars!=0 || f.SseChunkCount!=0 ||
            f.ReturnedToolDigests is not {Length:0} || f.RequestedModel!=p.RequestedModel ||
            f.RequestSha256 is not {Length:64} || p.RequestSha256 is not {Length:64} ||
            !f.RequestSha256.All(char.IsAsciiHexDigitUpper) || !p.RequestSha256.All(char.IsAsciiHexDigitUpper) ||
            p.RequestSha256==f.RequestSha256 || f.TimestampUtc>=meta.CapturedAtUtc)return null;

        var batch=pause.History.Where(t=>t.Round==r).ToArray();
        if (batch.Length!=hashes.Length || batch[0].Delivery is not { InputFrame:int frame,
                InputObservation:long read,InputCapturedAtUtc:DateTimeOffset captured } ||
            read<=0 || read>=observation || frame<0 || frame>meta.SandboxFrame ||
            captured==default || captured.Offset!=TimeSpan.Zero || captured>=f.TimestampUtc ||
            batch.Select(t=>t.ToolCallId).Distinct(StringComparer.Ordinal).Count()!=batch.Length)return null;
        int manual=0,definitions=0,panels=0;
        for(int i=0;i<batch.Length;i++){
            var t=batch[i];
            if(t.ProviderCallSequence!=p.CallSequence || t.Turn!=turn || t.EmpireIndex!=seat ||
               t.OrderRows!=0 || t.ReceiptId!=null || t.Observation!=null || t.VerifiedActions!=0 ||
               t.PendingVerification || !t.Succeeded || t.IsEndTurnGate || !string.IsNullOrEmpty(t.ErrorCode) ||
               string.IsNullOrWhiteSpace(t.ToolCallId) || t.Delivery is not {Schema:1,BodyChars:>0,BodySha256.Length:64} d ||
               !d.BodySha256.All(char.IsAsciiHexDigitUpper) || d.InputObservation!=read || d.ReturnedObservation!=read ||
               d.InputFrame!=frame || d.ReturnedFrame!=frame || d.InputCapturedAtUtc!=captured || d.ReturnedCapturedAtUtc!=captured ||
               ProviderToolReceipt.Digests(new LlmStreamCallResult{ToolCalls=[new(){
                    Id=t.ToolCallId,Name=t.ToolName,ArgumentsJson=t.ArgumentsJson}]})[0]!=hashes[i])return null;
            switch(t.ToolName){
                case "read_manual":manual++;break;
                case "inspect_definition":definitions++;break;
                case "view_panel":panels++;break;
                default:return null;
            }
        }
        // BuildAuditParsedSummary counts definition lookups as commands even though
        // they have no OrderRows. Do not treat that telemetry as game effects.
        if(p.CommandCount!=definitions)return null;
        var reads=new List<string>();
        if(manual>0)reads.Add("read_manual x"+manual);
        if(definitions>0)reads.Add("inspect_definition x"+definitions);
        if(panels>0)reads.Add("view_panel x"+panels);
        string note=FormattableString.Invariant($"Previous tool messages were not restored. Upstream receipt of the failed request is unknown. R{r} read only at F{frame} O{read} ({string.Join(", ",reads)}). Resume snapshot F{meta.SandboxFrame} O{observation}. Recheck only what you still need with current read-only tools. Never resubmit orders to recover replies.");
        return note.Length<320?note:null;
    }
}
