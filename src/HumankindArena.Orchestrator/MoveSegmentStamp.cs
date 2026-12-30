using System.Text;
using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

// Operator ledger only. A stamp describes a candidate split, not proof of a
// delivery. It is checked against both sealed requests in the offline reader.
public sealed record MovePart(int Chars,int Utf8Bytes,string Sha256)
{
    internal static MovePart Measure(string text)=>new(text.Length,Encoding.UTF8.GetByteCount(text),MarchReading.Digest(text));
}
public sealed record MoveBudget(string RequestSha,int Bytes,long Estimate,int Actual,int Limit,int Window,int Reserve)
{
    internal static MoveBudget? Read(LlmCallAuditRecord r)
    {
        if(r is not {Succeeded:true,ParseSucceeded:true,HttpStatusCode:200,WireMatches:true,StreamRequested:false,
            PhaseKind:"Interactive",SubPhaseIndex:1,SubPhase:1,Turn:>0,EmpireIndex:>=0 and <4,CallSequence:>0,
            FinishReason:"tool_calls",UsageReported:true,PromptUsageReported:true,CompletionUsageReported:true,
            CompletionTokens:>0,OutputCapExceeded:false,ParallelToolCallsWireSent:true,ReasoningEffort:"max",
            RequestedModel:"deepseek-v4.1-flash-1214",MaxOutputTokens:393216,CompactionApplied:false,
            CompactionTruncatedChars:0,EffectiveInputTokenCap:570784,EffectiveInputBudgetTokens:570784,
            EffectiveOutputReserveTokens:393216,ConfiguredContextWindowTokens:1000000,BudgetMode:"EqualBudgetResearch"} ||
            r.ServedModel!=r.RequestedModel || r.Round<2 || r.CallIndexWithinTurn!=r.Round ||
            r.RequestSha256 is not {Length:64} sha || !sha.All(Uri.IsHexDigit) ||
            r.BudgetCheck is not {Enforced:true,InputLimit:570784,OutputReserve:393216,ContextWindow:1000000,
                PreflightViolation:null,PostflightViolation:null,WireCompaction:null,AgyPromptAndSchemaBytes:null,
                CodexInputBytes:null,CandidateUtf8Bytes:>0,ActualInput:>0 and <=570784,EstimatedInputTokens:>0 and <=570784} b ||
            b.EstimatedInputTokens!=(b.CandidateUtf8Bytes*2L+4)/5 || b.ActualInput!=r.PromptTokens)return null;
        return new(sha,b.CandidateUtf8Bytes,b.EstimatedInputTokens,b.ActualInput.Value,570784,1000000,393216);
    }
}

public sealed record MoveSegmentStamp(int Schema,int Turn,int Seat,int Round,long Source,long Receiver,int Slot,int Count,
    int Frame,long Observation,long CaptureTicks,string ScopeSha,string ActionSha,string ReceiptSha,string ToolDigest,
    MoveBudget Prior,MoveBudget Next,MovePart Body,MovePart? Menu,MovePart Clock,MovePart? Advisory,MovePart Delivered,int JsonValueBytes);

public sealed partial class LlmStreamCallResult
{
    [System.Text.Json.Serialization.JsonIgnore]
    internal MoveSegmentTrail.Emission? MoveTailCandidate {get;set;}
}

// One instance in one interactive tool loop. No cross-seat cache, no changes to
// the palette, budget, body, dispatch, provider retry or receipt writer.
internal sealed class MoveSegmentTrail
{
    internal sealed record Emission(int Turn,int Seat,int Round,long Source,int Count,
        int Frame,long Observation,long CaptureTicks,string ScopeSha,string ActionSha,string ReceiptSha,string ToolDigest,
        MoveBudget Prior,MovePart Body,MovePart? Menu,MovePart Clock,MovePart? Advisory,MovePart Delivered,int JsonValueBytes)
    {
        internal MoveSegmentStamp? Finish(LlmCallAuditRecord next)
        {
            if(next.CallSequence<=Source || next.Round!=Round+1 || next.Turn!=Turn || next.EmpireIndex!=Seat ||
                MoveBudget.Read(next) is not {} budget || budget.RequestSha==Prior.RequestSha)return null;
            return new(1,Turn,Seat,Round,Source,next.CallSequence,Count,Count,Frame,Observation,CaptureTicks,ScopeSha,
                ActionSha,ReceiptSha,ToolDigest,Prior,budget,Body,Menu,Clock,Advisory,Delivered,JsonValueBytes);
        }
    }
    private sealed record Origin(LlmCallAuditRecord Source,ToolCallAuditLine Tool);
    private Origin? pending;
    private string? menu;
    private LlmChatMessage? placed;

    internal void Observe(LlmCallAuditRecord c,ToolCallAuditLine row)
    {
        if(row.ToolName is not ("move_army" or "army_upkeep") ||
            c.ReturnedToolDigests is not {Length:>0} ds || row.ToolCallId is not {Length:>0} id ||
            row.ArgumentsJson is not {Length:>0 and <=8192} args || row.ProviderCallSequence!=c.CallSequence ||
            ds[^1]!=MarchReading.Digest(MarchReading.Digest(id)+MarchReading.Digest(row.ToolName)+MarchReading.Digest(args)))return;
        if(row.ToolName=="army_upkeep"){
            try{
                using var doc=JsonDocument.Parse(args);
                var x=doc.RootElement;
                if(x.ValueKind!=JsonValueKind.Object || x.EnumerateObject().Count()!=2 ||
                    !x.TryGetProperty("op",out var op) || op.ValueKind!=JsonValueKind.String ||
                    op.GetString()!="continue_routes" || !x.TryGetProperty("armyIds",out var ids) ||
                    ids.ValueKind!=JsonValueKind.String || string.IsNullOrEmpty(ids.GetString()))return;
            }catch(JsonException){
                System.Diagnostics.Trace.TraceWarning("Skipped the route segment annotation because the tool arguments were invalid JSON.");
                return;
            }
        }
        pending=new(c,row);
    }

    internal void Placed(List<LlmChatMessage> messages,string? notice)
    {
        if(pending?.Tool is not {} tool || messages.Count==0 || notice is {Length:>1024})return;
        var last=messages[^1];
        if(last.Role!="tool" || last.ToolCallId!=tool.ToolCallId || last.Name!=tool.ToolName ||
           last.HostClock!=null || last.Content is not {} body || tool.Delivery is not {} d ||
           body.Length>20480 || d.BodyChars>16384 || !d.HasFullBody(body))return;
        string addition=string.IsNullOrEmpty(notice)?"":"\n"+notice;
        var trimmed=body.TrimEnd();
        if(trimmed.Length<d.BodyChars || trimmed[d.BodyChars..]!=addition)return;
        placed=last;
        menu=addition;
    }

    internal void Forward(LlmStreamCallResult result,List<LlmChatMessage> messages,EmpireCompleteHumanView current,
        RequestBudgetCheck? previous,int limit,bool ready)
    {
        var prior=pending;var msg=placed;string? addition=menu;
        pending=null;placed=null;menu=null;
        result.MoveTailCandidate=null;
        if(!ready || limit!=80 || prior==null || msg==null || addition==null || messages.Count==0 ||
            !ReferenceEquals(msg,messages[^1]) || msg.HostClock is not {} tag || msg.HostLimit!=null ||
            msg.Content is not {Length:>0 and <=20480} wire || msg.Role!="tool")return;
        var c=prior.Source;var tool=prior.Tool;
        if(!ReferenceEquals(previous,c.BudgetCheck) || MoveBudget.Read(c) is not {} budget || c.Round>76 ||
            c.ReturnedToolDigests is not {Length:>0} digests ||
            tool is not {Succeeded:true,PendingVerification:false,IsEndTurnGate:false,OrderRows:1,VerifiedActions:1} ||
            !string.IsNullOrEmpty(tool.ErrorCode) || tool.ProviderCallSequence!=c.CallSequence || c.Turn!=tool.Turn ||
            c.Round!=tool.Round || c.EmpireIndex!=tool.EmpireIndex || msg.ToolCallId!=tool.ToolCallId || msg.Name!=tool.ToolName ||
            tool.ReceiptId is not {} key || !Guid.TryParseExact(key,"N",out var receipt) || receipt==Guid.Empty ||
            tool.Delivery is not {Schema:1,InputObservation:>0,ReturnedObservation:>0,InputFrame:>=0,ReturnedFrame:>0,
                MovementAlert:null,OrderText:null} d || tool.ToolName=="move_army" && d.MovePairVersion!=1 ||
            d.InputFrame>=d.ReturnedFrame || d.InputObservation>=d.ReturnedObservation ||
            d.InputCapturedAtUtc is not {} before || d.ReturnedCapturedAtUtc is not {} when || before==default || before>=when ||
            !d.HasFullBody(wire) || tag.At!=d.BodyChars+addition.Length+2 ||
            tool.Observation is not {ActionIds:[var action]} obs || action!=tool.ToolCallId ||
            obs.Turn!=c.Turn || obs.EmpireIndex!=c.EmpireIndex || obs.InputFrame!=d.InputFrame || obs.ReturnedFrame!=d.ReturnedFrame ||
            current?.Meta is not {IsAlive:true,WorldSeed:null} m || current.UnavailableSections is not {Count:0} ||
            m.EmpireIndex!=c.EmpireIndex || m.Turn!=c.Turn || m.SandboxFrame!=d.ReturnedFrame ||
            m.SeatObservationSequence!=d.ReturnedObservation || m.CapturedAtUtc!=when ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            m.GameId!=obs.GameId || m.LoadId!=obs.LoadId)return;
        string header=$"[T{c.Turn} E{c.EmpireIndex} turn response {c.Round+1}/{limit}] {limit-c.Round} response(s) left including this one.";
        string tick="\n\n"+header,notice=LocalInputLimit.Advisory(previous);
        if(tag.Line!=header || !wire.AsSpan(d.BodyChars).SequenceEqual((addition+tick+notice).AsSpan()))return;
        var measured=MovePart.Measure(wire);
        // The receiver's assigned sequence and measured request are filled only
        // after provider telemetry is finalized. Nothing on this path changes the request.
        result.MoveTailCandidate=new(c.Turn,c.EmpireIndex,c.Round,c.CallSequence,digests.Length,
            d.ReturnedFrame.Value,d.ReturnedObservation.Value,when.UtcDateTime.Ticks,MarchReading.ScopeOf(m),
            MarchReading.Digest(action),MarchReading.Digest(key),digests[^1],budget,MovePart.Measure(wire[..d.BodyChars]),
            addition.Length==0?null:MovePart.Measure(addition),MovePart.Measure(tick),
            notice.Length==0?null:MovePart.Measure(notice),measured,
            JsonSerializer.SerializeToUtf8Bytes(wire,RequestBudgetCheck.Utf8Wire).Length);
    }
}
