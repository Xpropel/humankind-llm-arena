using System.Text.Json;

namespace HumankindArena.Orchestrator;

// Token counters belong to the final response. Other attempts may also
// have consumed service resources. A missing usage report is never a zero.
public sealed class AttemptAccounting
{
    public long Calls {get;set;}
    public long Attempts {get;set;}
    public long LocalLimits {get;set;}
    public long RetriedCalls {get;set;}
    public long RecoveredCalls {get;set;}
    public long MissingHistory {get;set;}
    public long PreConnectFailures {get;set;}
    public long PriorUncertain {get;set;}
    public long FinalUncertain {get;set;}
    public long WithUncertainUsage {get;set;}
    public long UnreportedHttpRejected {get;set;}

    internal static bool GatewayUncertain(int code)=>code is 408 or 499 or >=500 and <=599;
    static bool PreConnect(string? code)=>code is "NameResolutionError" or "ConnectionRefused";

    // Verify both encodings of the provider history. No message or attempted
    // command is reloaded by this rule. Resets and incomplete traces never
    // become safe to resume because of a different last status.
    internal static bool PriorConsistent(LlmCallAuditRecord row,bool resume)
    {
        int n=row.Attempts;
        var links=row.PriorConnectionFailures;var statuses=row.PriorHttpStatuses;
        if(n<0 || links==null || statuses==null || statuses.Any(c=>!OpenAiStreamingClient.IsRetryableStatus(c) && c is not (400 or 422)) ||
            links.Any(p=>p.Key<1 || p.Key>n || !PreConnect(p.Value) &&
                (resume || p.Value?.StartsWith("PostSendTransportReset",StringComparison.Ordinal)!=true)))return false;
        if(n==0)return row.TransportTraceVersion==null && row.PriorRetries==null && statuses.Length==0 && links.Count==0 &&
            row.FinalTransportStage=="" && row.HttpStatusCode>0;
        if(links.ContainsKey(n) && (row.HttpStatusCode!=0 || row.FinalTransportStage is not ("PreConnect" or "AmbiguousPostSend" or "")))return false;
        var history=row.PriorRetries;
        if(history==null){
            // Older logs can have only the ordered HTTP codes and the indexed
            // connection failures. All prior attempts still have to be covered.
            return row.TransportTraceVersion==null && statuses.Length+(long)links.Count(x=>x.Key<n)==n-1;
        }
        if(history.Count!=n-1 || row.TransportTraceVersion is not (null or 1))return false;
        int h=0;
        bool droppedParallel=false;
        for(int i=0;i<history.Count;i++){
            var previous=history[i];
            if(previous==null || previous.Attempt!=i+1 || !double.IsFinite(previous.AttemptMs) ||
                !double.IsFinite(previous.PlannedDelayMs) || previous.AttemptMs<0 || previous.PlannedDelayMs<0)return false;
            bool recorded=links.TryGetValue(i+1,out string? reason);
            switch(previous.Reason){
                case RetryReason.PreConnect:
                    if(previous.HttpStatus!=0 || !recorded || !PreConnect(reason))return false;
                    break;
                case RetryReason.TimeoutBeforeHeaders:
                    if(previous.HttpStatus!=0 || recorded)return false;
                    break;
                case RetryReason.ResetAfterSend:
                    if(previous.HttpStatus!=0 || !recorded || resume ||
                        reason?.StartsWith("PostSendTransportReset",StringComparison.Ordinal)!=true)return false;
                    break;
                case RetryReason.HttpStatus:
                case RetryReason.ParallelParameterRejected:
                    if(previous.Reason==RetryReason.ParallelParameterRejected){
                        if(droppedParallel || previous.PlannedDelayMs!=0)return false;
                        droppedParallel=true;
                    }
                    if(recorded || h>=statuses.Length || statuses[h++]!=previous.HttpStatus ||
                        (previous.Reason==RetryReason.HttpStatus ? !OpenAiStreamingClient.IsRetryableStatus(previous.HttpStatus)
                            : previous.HttpStatus is not (400 or 422)))return false;
                    break;
                default:return false;
            }
        }
        return h==statuses.Length;
    }

    internal static (bool Recoverable,string Stage,string Reason) Interruption(LlmCallAuditRecord row,LlmEndpointProfile profile)
    {
        var unclear=(false,"AmbiguousPostSend","incomplete_or_ambiguous_attempts");
        // The local route never enters the HTTP retry loop, including HTTP pre-connect recovery.
        if(row.CodexUnclosed is {} counts)
            return profile.IsCodexCli() && counts.MatchesFailure(row)
                ? (false,"CodexUnclosedItem","unclosed_items_diagnostic_only") : unclear;
        if(profile.IsCodexCli() || row.RequestedModel==Llm.CodexSeat.Model ||
            row.CodexWrite!=null || row.CodexNotices!=null)return unclear;
        if(!PriorConsistent(row,true) || row.ReasoningChars!=0 || row.CachedTokens is not (null or 0) ||
            row.TotalTokens is not (null or 0) || row.ConsultedTopics is {Count:>0} || row.ParseSucceeded ||
            row.TransportTraceVersion==1 && row.StreamRequested!=false || row.FinalTransportStage=="AmbiguousPostSend")
            return unclear;
        int n=row.Attempts;
        int seconds=Math.Max(60,profile.RequestTimeoutSeconds);
        int limit=Math.Max(1,profile.MaxRetries);
        if(row.PriorRetries?.LastOrDefault() is {Reason:RetryReason.ParallelParameterRejected,Attempt:var at} &&
            at==limit && limit<int.MaxValue)limit++;
        if(row.TransportTraceVersion==1 && (n>limit || !double.IsFinite(row.TotalElapsedMs) || row.TotalElapsedMs<0 ||
            row.PriorRetries!.Any(x=>x.Reason==RetryReason.TimeoutBeforeHeaders && x.AttemptMs<seconds*1000d-50 ||
                x.PlannedDelayMs>seconds*1000d) || row.TotalElapsedMs+50d <
                row.PriorRetries!.Sum(x=>x.AttemptMs+x.PlannedDelayMs)))return unclear;
        if(row.RetryNotBeforeUtc!=null && (row.HttpStatusCode==0 || !OpenAiStreamingClient.IsRetryableStatus(row.HttpStatusCode)))return unclear;
        if(row.HttpStatusCode!=0){
            if(row.RetryNotBeforeUtc is {} atUtc && atUtc>DateTimeOffset.UtcNow)
                return (false,"RetryAfter","provider_cooldown_active");
            if(row.FinalTransportStage!="HttpStatus" && !(row.TransportTraceVersion==null && row.FinalTransportStage==""))
                return unclear;
            return OpenAiStreamingClient.IsRetryableStatus(row.HttpStatusCode)
                ?(true,"HttpStatus","retryable_http_status"):(false,"HttpStatus","non_retryable_http_status");
        }
        if(n<=0)return unclear;
        if(row.FinalTransportStage=="RequestTimeout"){
            bool exact=row.ErrorMessage==$"Request timeout after {seconds}s (attempt {n}/{limit})." &&
                n==limit && !row.PriorConnectionFailures.ContainsKey(n) && (n==1 || row.PriorRetries!=null);
            if(!exact)return unclear;
            // A first attempt has no prior time. Later attempts above require
            // a verified receipt for every previous send and planned delay.
            double spent=n==1?0:row.PriorRetries!.Sum(x=>x.AttemptMs+x.PlannedDelayMs);
            bool timed=double.IsFinite(row.TotalElapsedMs) && row.TotalElapsedMs-spent>=seconds*1000d-50 &&
                row.PriorRetries?.Any(x=>x.Reason==RetryReason.TimeoutBeforeHeaders && x.AttemptMs<seconds*1000d-50)!=true;
            return timed ?(true,"RequestTimeout","request_timeout"):unclear;
        }
        if((row.FinalTransportStage=="PreConnect" || row.TransportTraceVersion==null && row.FinalTransportStage=="") &&
            row.PriorConnectionFailures.Count==n && row.PriorConnectionFailures.Values.All(PreConnect))
            return (true,"PreConnect","all_attempts_pre_connect");
        return unclear;
    }

    internal void Observe(LlmCallAuditRecord row)
    {
        if(row.CodexUnclosed is {} d && !d.MatchesFailure(row))
            throw new InvalidDataException("Contradictory CLI diagnostic.");
        Calls++;
        if(row.Attempts==0 && row.FinalTransportStage=="BudgetPreflight" && row.HttpStatusCode==0 && !row.Succeeded &&
            row.PriorRetries is not {Count:>0} && row.PriorConnectionFailures is {Count:0} && row.PriorHttpStatuses is {Length:0}){LocalLimits++;return;}
        if(row.Attempts<1){MissingHistory++;return;}
        Attempts+=row.Attempts;
        if(row.Attempts>1){
            RetriedCalls++;
            if(row.Succeeded)RecoveredCalls++;
        }
        if(!PriorConsistent(row,false)){MissingHistory++;return;}
        int links=row.PriorConnectionFailures.Count(x=>x.Key<row.Attempts && PreConnect(x.Value));
        var codes=row.PriorHttpStatuses;
        int uncertain=row.Attempts-1-links-codes.Count(c=>!GatewayUncertain(c));
        bool disconnected=row.HttpStatusCode==0 && row.FinalTransportStage=="PreConnect" &&
            PreConnect(row.PriorConnectionFailures.GetValueOrDefault(row.Attempts));
        bool reported=row.UsageReported && row.PromptUsageReported && row.CompletionUsageReported &&
            row.PromptTokens>=0 && row.CompletionTokens>=0 && row.ProviderUsage?.Issues is not {Length:>0};
        int http=row.HttpStatusCode;
        bool rejected=http is >=400 and <=499 && !GatewayUncertain(http);
        bool unknown=!reported && !disconnected && !rejected;
        PreConnectFailures+=links+(disconnected?1:0);
        PriorUncertain+=uncertain;
        UnreportedHttpRejected+=codes.Count(c=>!GatewayUncertain(c))+(!reported && rejected?1:0);
        if(unknown)FinalUncertain++;
        if(uncertain>0 || unknown)WithUncertainUsage++;
    }
}

public sealed partial class LlmStreamCallResult
{
    public DateTimeOffset? RetryNotBeforeUtc {get;set;}
    internal static DateTimeOffset? Cooldown(System.Net.Http.Headers.RetryConditionHeaderValue? value,DateTimeOffset now)
    {
        if(value?.Date is {} date)return date>now?date.ToUniversalTime():null;
        if(value?.Delta is not {} delta || delta<=TimeSpan.Zero)return null;
        return delta>=DateTimeOffset.MaxValue-now ? DateTimeOffset.MaxValue : now+delta;
    }
}

public sealed partial class MatchManifestRecord
{
    public AttemptAccounting TransportAccounting {get;set;}=new();
}
public sealed partial class MatchTelemetryRecorder
{
    private void RestoreAttemptAccounting()
    {
        // Rebuild this one aggregate from the existing ledger. No second
        // pass over the billing counters or earlier requests.
        var summary=new AttemptAccounting();
        List<WakeCall>? wakeRows = _manifest.TrackWakeAdmissions &&
            _manifest.Status is ("PausedForPlayerInput" or "PausedProviderOutage") ? [] : null;
        if(File.Exists(_llmCallsPath)){
            foreach(string line in File.ReadLines(_llmCallsPath,Utf8NoBom)){
                if(string.IsNullOrWhiteSpace(line))continue;
                using var doc=JsonDocument.Parse(line);
                var row=LlmCallAuditRecord.ReadChecked(doc.RootElement,ReadJson);
                if (wakeRows != null && row.Turn == _manifest.LastRecordedTurn && row.PhaseKind == "WakeUp")
                {
                    TrialReplies.ValidateWakeFields(doc.RootElement, row);
                    wakeRows.Add(WakeCall.From(row));
                }
                summary.Observe(row);
            }
        }
        if(summary.Calls!=_manifest.TotalLlmCalls)
            throw new InvalidDataException("Provider receipt count differs from the resume checkpoint.");
        if (wakeRows != null) RecheckWakeLedger(wakeRows);
        _manifest.TransportAccounting=summary;
    }
    private void AppendProviderSummary(System.Text.StringBuilder sb)
    {
        sb.AppendLine($"- **Model**: `{_manifest.RedactedConfig?.DefaultModelProfile?.Model}` | `reasoning_effort={_manifest.RedactedConfig?.DefaultModelProfile?.ReasoningEffort}` | `max_tokens={_manifest.RedactedConfig?.DefaultModelProfile?.MaxOutputTokens}`");
        sb.AppendLine($"- **Seat Models**: {FormatEffectiveSeatModels(_manifest)}");
        sb.AppendLine(AttemptSummaryLine());
        sb.AppendLine($"- Explicit double zeros in eligible follow-up responses {_manifest.UsageDetails.BothZero}/{_manifest.UsageDetails.Eligible} (both details required).");
        sb.AppendLine($"- **Total LLM Calls**: `{_manifest.TotalLlmCalls}` | **Prompt Tokens**: `{_manifest.TotalPromptTokens:N0}` | **Completion Tokens**: `{_manifest.TotalCompletionTokens:N0}` (Reasoning: `{_manifest.TotalReasoningTokens:N0}`, Cached: `{_manifest.TotalCachedTokens:N0}`)");
    }

    private string AttemptSummaryLine()
    {
        var s=_manifest.TransportAccounting;
        return $"- {s.Calls} model calls, {s.Attempts} recorded attempts, {s.RetriedCalls} calls retried, {s.RecoveredCalls} recovered. "+
            $"Unknown service usage on {s.PriorUncertain} earlier and {s.FinalUncertain} final attempts. "+
            (s.UnreportedHttpRejected>0 ? $"{s.UnreportedHttpRejected} other HTTP rejection(s) had no usage report. Their cost is unconfirmed. " : "")+
            $"{s.MissingHistory} calls have incomplete attempt records. Token totals include reported amounts only.";
    }
}
