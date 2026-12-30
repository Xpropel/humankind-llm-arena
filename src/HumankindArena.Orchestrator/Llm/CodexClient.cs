using System.Diagnostics;
using System.Text.Json;
using HumankindArena.Orchestrator.Llm;

namespace HumankindArena.Orchestrator;

public sealed partial class LlmStreamCallResult
{
    public CodexWriteReceipt? CodexWrite {get;set;}
    public CodexNoticeReceipt? CodexNotices {get;set;}
    internal CodexUnclosedCounts? CodexUnclosed {get;set;}
    [System.Text.Json.Serialization.JsonIgnore]
    internal CodexDeadlineData? DeadlineDiagnostic {get;set;}
}

public sealed partial class OpenAiStreamingClient
{
    // The Codex route never enters the HTTP stack, including its retry loop.
    // The existing recorder uses status 200 for a successful adapter exchange.
    // Local execution and usage evidence are required independently.
    private async Task<LlmStreamCallResult> CompleteCodexAsync(
        LlmEndpointProfile profile,List<LlmChatMessage> messages,CancellationToken ct,
        IReadOnlyList<object>? tools,string? choice,LlmStreamCallResult result,RequestBudgetCheck? budget,SeatTurnProgress? progress)
    {
        var clock=Stopwatch.StartNew();
        var probe=new CodexDeadlineProbe(clock);
        CancellationToken deadline=default;
        void Failed(string stage){
            result.FinalTransportStage=stage;
            result.ErrorMessage=stage;
            result.WireMatches=false;result.Succeeded=false;
            result.Content="";result.ReasoningContent=null;result.ToolCalls.Clear();result.RawResponseJson="";
            result.HttpStatusCode=0;
        }
        try{
            profile.ValidateCodexRoute();
            CodexSeat.Check(profile.IsCodexCli() && result.Attempts==1,"CodexRoute");
            progress?.Attempting(1,1,profile.RequestTimeoutSeconds);
            using var timer=_deadline(TimeSpan.FromSeconds(profile.RequestTimeoutSeconds));
            deadline=timer.Token;
            using var stop=CancellationTokenSource.CreateLinkedTokenSource(ct,deadline);
            var answer=await CodexSeat.SendAsync(result.RequestPayloadJson,stop.Token,probe);
            stop.Token.ThrowIfCancellationRequested();
            result.CodexWrite=answer.Receipt;
            result.CodexNotices=answer.Notices;
            ParseNonStreamingResponse(answer.Json,result,false);
            result.RawResponseJson=answer.Json;
            result.TimeToFirstTokenMs=answer.FirstMs;
            if(budget?.CheckResponse(result) is string reason)throw new CodexSeat.Rejected(reason);
            result.HttpStatusCode=200;result.Succeeded=true;result.FinalTransportStage="CodexCli";
            result.WireMatches=ComputeWireMatches(profile,messages,tools,choice,result);
            CodexSeat.Check(result.WireMatches==true,"CodexWriteMismatch");
            progress?.Headers(1,200);
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(OperationCanceledException){
            Failed("CodexTimeout");
            if(result.CodexWrite==null && result.CodexUnclosed==null && result.CodexNotices==null)
                result.DeadlineDiagnostic=probe.Observe(deadline.IsCancellationRequested);
        }
        catch(CodexSeat.Rejected ex){Failed(ex.Message);result.CodexUnclosed=ex.Unclosed;}
        catch(ResponseValidationException ex){Failed(ex.ReasonCode);}
        catch(Exception ex) when(ex is InvalidDataException or IOException or InvalidOperationException or ArgumentException or
            UnauthorizedAccessException or System.ComponentModel.Win32Exception or JsonException or NotSupportedException or
            System.Security.Cryptography.CryptographicException)
        {
            Failed("CodexTransport"+ex.GetType().Name);
        }
        ct.ThrowIfCancellationRequested();
        result.TotalElapsedMs=clock.Elapsed.TotalMilliseconds;
        return result;
    }
}
