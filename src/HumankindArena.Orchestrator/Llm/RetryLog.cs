using System.Diagnostics;
using System.Text.Json.Serialization;

namespace HumankindArena.Orchestrator;

[JsonConverter(typeof(JsonStringEnumConverter<RetryReason>))]
public enum RetryReason { HttpStatus, ParallelParameterRejected, PreConnect, TimeoutBeforeHeaders, ResetAfterSend }

/// <summary>Finished attempts before the recorded final result. Only normalized facts are retained.
/// A timeout or reset leaves upstream processing and usage unknown.</summary>
public sealed record ProviderRetryObservation(int Attempt, RetryReason Reason, int HttpStatus,
    double AttemptMs, double PlannedDelayMs)
{
    public bool UpstreamUsageUnknown => Reason is RetryReason.TimeoutBeforeHeaders or RetryReason.ResetAfterSend ||
        Reason==RetryReason.HttpStatus && AttemptAccounting.GatewayUncertain(HttpStatus);
}

// Diagnostic only. Serialized through the existing ErrorMessage string, never
// as an attempted retry or as a new permission to continue an interrupted seat.
internal sealed record RelayRetryHold(int Status,int Attempt,TimeSpan Elapsed,int TimeoutSeconds)
{
    internal RetryReason Cause {get;init;}=RetryReason.HttpStatus;
    internal int? ExceptionStatus {get;init;}
    internal bool UnknownDelivery {get;init;}
    internal string Note=>ExceptionStatus is int code
        ?FormattableString.Invariant(
            $"[XS_EXCEPTION_STATUS] exception_status={code}, attempt={Attempt}, elapsed_ms={Elapsed.TotalMilliseconds:0.00}. No HTTP response confirmed. Automatic retry suppressed. Delivery and usage unknown.")
        :UnknownDelivery
        ?FormattableString.Invariant(
            $"[XS_UNCONFIRMED_SEND] reason={Cause}, attempt={Attempt}, elapsed_ms={Elapsed.TotalMilliseconds:0.00}. No HTTP response headers confirmed. Automatic retry suppressed. Delivery and usage unknown.")
        :Cause!=RetryReason.HttpStatus
        ?FormattableString.Invariant(
            $"[XS_LONG_TRANSPORT] reason={Cause}, attempt={Attempt}, elapsed_ms={Elapsed.TotalMilliseconds:0.00}, threshold_ms={TimeoutSeconds*500L}. No HTTP headers confirmed. Automatic retry suppressed. Delivery and usage unknown.")
        :FormattableString.Invariant(
        $"HTTP {Status} [XS_LONG_GATEWAY] attempt={Attempt}, elapsed_ms={Elapsed.TotalMilliseconds:0.00}, threshold_ms={TimeoutSeconds*500L}. Automatic retry suppressed. Upstream processing and usage unknown.");
}

public sealed partial class LlmStreamCallResult
{
    internal RelayRetryHold? RetryHold {get;set;}
    public IReadOnlyList<ProviderRetryObservation> PriorRetries { get; init; } = [];
}

internal sealed class RetryLog
{
    private readonly SeatTurnProgress? progress;
    internal RetryLog(SeatTurnProgress? progress=null)=>this.progress=progress;
    private long start;
    private readonly List<ProviderRetryObservation> rows = [];
    public IReadOnlyList<ProviderRetryObservation> StartAttempt()
    {
        start = Stopwatch.GetTimestamp();
        return rows.ToArray();
    }
    // Two equally long attempts plus backoff would exceed one request timeout.
    // Use the current monotonic attempt age, not the entire call including retries.
    internal static RelayRetryHold? SelectHold(bool strictXs,int attempt,int status,int timeoutSeconds,
        RetryReason reason,TimeSpan elapsed)
    {
        if(!strictXs || attempt<1 || timeoutSeconds<60 || elapsed<TimeSpan.FromSeconds(timeoutSeconds/2d))
            return null;
        bool uncertain=reason switch
        {
            RetryReason.HttpStatus=>OpenAiStreamingClient.IsRetryableStatus(status) &&
                AttemptAccounting.GatewayUncertain(status),
            RetryReason.TimeoutBeforeHeaders or RetryReason.ResetAfterSend=>status==0,
            _=>false
        };
        return uncertain?new RelayRetryHold(status,attempt,elapsed,timeoutSeconds){Cause=reason}:null;
    }

    // Update both retry histories only when another request will be attempted.
    internal bool TryRecordStatusRetry(LlmStreamCallResult result,bool strictXs,int attempt,int status,
        int timeoutSeconds,TimeSpan pause,List<int> prior)
    {
        var hold=SelectHold(strictXs,attempt,status,timeoutSeconds,RetryReason.HttpStatus,Stopwatch.GetElapsedTime(start));
        if(hold!=null)
        {
            result.RetryHold=hold;
            result.ErrorMessage=hold.Note;
            return false;
        }
        prior.Add(status);
        Record(attempt,RetryReason.HttpStatus,status,pause);
        return true;
    }

    // Only called inside an existing retry branch with no response headers.
    // Keep this attempt terminal and ambiguous; do not invent a retry or a status.
    internal bool HoldUnconfirmed(LlmStreamCallResult result,bool strictXs,int attempt,int timeoutSeconds,
        RetryReason reason,Exception? transport=null)
    {
        if(reason is not (RetryReason.TimeoutBeforeHeaders or RetryReason.ResetAfterSend))return false;
        var elapsed=Stopwatch.GetElapsedTime(start);
        var hold=SelectHold(strictXs,attempt,result.HttpStatusCode,timeoutSeconds,reason,elapsed);
        // The handler may have thrown before returning any HttpResponseMessage.
        // A tagged failure can block a resend but cannot certify an HTTP response.
        if(hold==null && strictXs && reason==RetryReason.ResetAfterSend && result.HttpStatusCode==0 &&
            transport is System.Net.Http.HttpRequestException {StatusCode:{} code} &&
            (int)code is >=400 and <=599 && !OpenAiStreamingClient.IsRetryableStatus((int)code))
            hold=new(0,attempt,elapsed,timeoutSeconds){Cause=reason,ExceptionStatus=(int)code};
        // DNS and refused connections have a separate pre-connect branch.
        // A short reset or timeout without headers does not prove that the POST was never processed.
        if(hold==null && strictXs && result.HttpStatusCode==0)
            hold=new(0,attempt,elapsed,timeoutSeconds){Cause=reason,UnknownDelivery=true};
        if(hold==null)return false;
        result.FinalTransportStage="AmbiguousPostSend";
        result.RetryHold=hold;
        result.ErrorMessage=hold.Note;
        return true;
    }

    public void Record(int attempt, RetryReason reason, int code = 0, TimeSpan delay = default)
    {
        rows.Add(new(attempt, reason, code, Math.Round(Stopwatch.GetElapsedTime(start).TotalMilliseconds, 2),
            Math.Round(delay.TotalMilliseconds, 2)));
        progress?.Backoff(rows[^1]);
    }
}
