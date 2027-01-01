using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace HumankindArena.Orchestrator;

public sealed partial class LlmStreamCallResult
{
    public bool Succeeded { get; set; }
    public int HttpStatusCode { get; set; }
    public string ErrorMessage { get; set; } = string.Empty;
    public string RequestPayloadJson { get; set; } = string.Empty;
    public Llm.AgyWriteReceipt? AgyWrite { get; set; }
    public string RawResponseJson { get; set; } = string.Empty;

    public string RequestId { get; set; } = string.Empty;
    public string RequestedModel { get; set; } = string.Empty;
    public string ServedModel { get; set; } = string.Empty;
    public string ReasoningEffort { get; set; } = string.Empty;
    public int MaxOutputTokens { get; set; }
    public string FinishReason { get; set; } = string.Empty;

    public string? ReasoningContent { get; set; }
    public string Content { get; set; } = string.Empty;
    public List<LlmToolCall> ToolCalls { get; set; } = new();

    public int PromptTokens { get; set; }
    public int CompletionTokens { get; set; }
    public int ReasoningTokens { get; set; }
    public int CachedTokens { get; set; }
    public int TotalTokens { get; set; }

    public double TimeToFirstTokenMs { get; set; }
    public double TotalElapsedMs { get; set; }
    public int Attempts { get; set; }
    public int[] PriorHttpStatuses { get; set; } = Array.Empty<int>();
    public Dictionary<int,string> PriorConnectionFailures { get; set; } = new();
    public string FinalTransportStage { get; set; } = string.Empty;
    public bool UsageReported {get;set;}
    public bool ReasoningUsageReported {get;set;}
    public bool CacheUsageReported {get;set;}
    public bool? StreamRequested {get;set;}
    public bool? WireMatches { get; set; }
    public bool? ParallelToolCallsWireSent { get; set; }
    public int? ToolSchemaChars { get; set; }
    public int SseChunkCount { get; set; }
}

/// <summary>Receives one JSON reply per request and preserves trial transport statistics.</summary>
public sealed partial class OpenAiStreamingClient : IDisposable
{
    private readonly HttpClient _http;
    private static readonly ConcurrentDictionary<string, bool> ParallelToolCallsDisabledEndpoints = new(StringComparer.OrdinalIgnoreCase);
    // XS requires parallel tools on every tool request. Never silently alter a seat's payload.
    private static bool RequiresXsParallelField(LlmEndpointProfile profile) =>
        profile is { ProviderName: "XS", Model: "deepseek-v4.1-flash-1214", ReasoningEffort: "max",
            MaxOutputTokens: PromptContextBudgetConfig.DefaultOutputReserveTokens,
            Stream: false, ParallelToolCalls: true, RequireServedModelMatch: true } && profile.IsXsRelay();
    internal static readonly JsonSerializerOptions CompactJsonOptions = RequestBudgetCheck.Utf8Wire;

    internal const string ReasonStreamingResponseRejected = "StreamingResponseRejected";
    internal const string ReasonServedModelMismatch = "ServedModelMismatch";
    internal const string ReasonDuplicateJsonKey = "DuplicateJsonKey";
    internal const string ReasonTruncatedFinishReason = "TruncatedFinishReason";
    internal const string ReasonProviderErrorObject = "ProviderErrorObject";
    internal const string ReasonMalformedChoices = "MalformedChoices";
    internal const string ReasonMalformedToolCalls = "MalformedToolCalls";

    private sealed class ResponseValidationException : Exception
    {
        internal string ReasonCode { get; }
        internal ResponseValidationException(string reasonCode) : base(reasonCode) => ReasonCode = reasonCode;
    }

    public OpenAiStreamingClient() : this(Llm.AgyCliChatHandler.CreateDefaultHandler()) { }

    private readonly Func<TimeSpan,CancellationToken,Task> _wait;
    private readonly Func<TimeSpan,CancellationTokenSource> _deadline;
    internal OpenAiStreamingClient(HttpMessageHandler handler,Func<TimeSpan,CancellationToken,Task>? wait=null)
        :this(handler,wait,delay=>new CancellationTokenSource(delay)) { }
    internal OpenAiStreamingClient(HttpMessageHandler handler,Func<TimeSpan,CancellationToken,Task>? wait,
        Func<TimeSpan,CancellationTokenSource> deadline)
    {
        _deadline=deadline??throw new ArgumentNullException(nameof(deadline));
        _http = new HttpClient(handler) {Timeout = Timeout.InfiniteTimeSpan};
        _wait=wait ?? ((delay,token)=>Task.Delay(delay,token));
    }

    // Honor Retry-After or pause the seat when the provider's minimum exceeds the wait budget.
    internal static TimeSpan? RetryDelay(int attempt, RetryConditionHeaderValue? hint,
        DateTimeOffset now,int maxSeconds)
    {
        int[] backoff = { 2, 5, 12, 25, 45, 60, 60 };
        TimeSpan delay=TimeSpan.FromSeconds(backoff[Math.Clamp(attempt-1,0,backoff.Length-1)]);
        TimeSpan? minimum=hint?.Delta ?? (hint?.Date-now);
        if (minimum>delay) delay=minimum.Value;
        return delay<=TimeSpan.FromSeconds(Math.Max(0,maxSeconds)) ? delay : null;
    }

    // Only DNS failure or refused connection proves non-delivery. A reset, idle stream or missing status cannot.
    private static string? BeforeConnectFailure(HttpRequestException ex) =>
        !ex.StatusCode.HasValue && ex.HttpRequestError==HttpRequestError.NameResolutionError
            ? nameof(HttpRequestError.NameResolutionError)
            : !ex.StatusCode.HasValue && ex.HttpRequestError==HttpRequestError.ConnectionError &&
              ex.InnerException is SocketException {SocketErrorCode:SocketError.ConnectionRefused}
                ? nameof(SocketError.ConnectionRefused) : null;

    // Compatibility entry point. Direct profiles also send JSON.
    public Task<LlmStreamCallResult> CompleteStreamingAsync(
        LlmEndpointProfile profile,List<LlmChatMessage> messages,CancellationToken ct,
        IReadOnlyList<object>? tools=null,string? toolChoice=null) =>
        CompleteAsync(profile,messages,ct,tools,toolChoice);

    public Task<LlmStreamCallResult> CompleteAsync(
        LlmEndpointProfile profile,List<LlmChatMessage> messages,CancellationToken ct,
        IReadOnlyList<object>? tools = null,string? toolChoice = null) =>
        CompleteBudgetedAsync(profile, messages, ct, tools, toolChoice, null, null);

    internal async Task<LlmStreamCallResult> CompleteBudgetedAsync(
        LlmEndpointProfile profile, List<LlmChatMessage> messages, CancellationToken ct,
        IReadOnlyList<object>? tools, string? toolChoice,
        EmpireTurnToolSession.SessionBudgetResolution? policy, int? contextWindow, SeatTurnProgress? progress=null, HeldFirstSend? held=null)
    {
        profile.ValidateCodexRoute();
        string endpoint=profile.BaseUrl.TrimEnd('/') + "/chat/completions";
        string modelRoute=endpoint+"\n"+profile.Model;
        bool fixedParallel = RequiresXsParallelField(profile);
        held?.CheckRequest(fixedParallel,messages,tools,toolChoice);
        bool emitParallelToolCallsField = tools is { Count: > 0 } &&
            (fixedParallel || !ParallelToolCallsDisabledEndpoints.ContainsKey(modelRoute));
        (string Json, int ToolSchemaChars) Payload(List<LlmChatMessage> inputs) =>
            BuildChatCompletionsPayload(profile, inputs, false, tools, toolChoice, emitParallelToolCallsField);
        var builtPayload = Payload(messages);
        var budget = RequestBudgetCheck.Measure(policy, contextWindow, profile, builtPayload.Json);
        if (budget is { Enforced: true, PreflightViolation: not null } && policy is { } limits)
            budget = budget.FitOlderTools(limits, profile, messages, Payload, ref builtPayload);
        string payload = builtPayload.Json;
        var retries=new RetryLog(progress);
        var prior=new List<int>();
        var connections=new Dictionary<int,string>();
        int maxAttempts=Math.Max(1,profile.MaxRetries);
        var sw=Stopwatch.StartNew();
        for (int attempt=1; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            var result=new LlmStreamCallResult
            {
                RequestPayloadJson=payload, ToolSchemaChars=builtPayload.ToolSchemaChars, RequestedModel=profile.Model, StreamRequested=false,
                ParallelToolCallsWireSent = emitParallelToolCallsField ? profile.ParallelToolCalls : null,
                ReasoningEffort=profile.ReasoningEffort,MaxOutputTokens=profile.MaxOutputTokens,
                Attempts=attempt, PriorHttpStatuses=prior.ToArray(),PriorConnectionFailures=new(connections),
                PriorRetries=retries.StartAttempt()
            };
            if (budget?.BlockBeforeSend(result) == true)
            {
                result.TotalElapsedMs = sw.Elapsed.TotalMilliseconds;
                return result;
            }
            if(profile.IsCodexCli())return await CompleteCodexAsync(profile,messages,ct,tools,toolChoice,result,budget,progress);
            int timeout=Math.Max(60,profile.RequestTimeoutSeconds);
            progress?.Attempting(attempt,maxAttempts,timeout);
            using var deadline=_deadline(TimeSpan.FromSeconds(timeout));
            bool checking=attempt==1 && held!=null;
            try
            {
                using var request=new HttpRequestMessage(HttpMethod.Post,endpoint);
                if (!string.IsNullOrWhiteSpace(profile.ApiKey))
                    request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",profile.ApiKey);
                if (profile.IsAgyCli() && !string.IsNullOrWhiteSpace(profile.AgyCliExecutablePath))
                    request.Options.Set(Llm.AgyCliChatHandler.ExecutablePathOption, profile.AgyCliExecutablePath);
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                request.Content=new StringContent(payload,Encoding.UTF8,"application/json");
                using var cts=CancellationTokenSource.CreateLinkedTokenSource(ct,deadline.Token);
                if(checking){held!.Commit(payload,cts.Token);checking=false;}
                using var response=await _http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,cts.Token);
                int code=result.HttpStatusCode=(int)response.StatusCode;
                progress?.Headers(attempt,code);
                if(profile.IsAgyCli() && response.IsSuccessStatusCode)
                {
                    if(!request.Options.TryGetValue(Llm.AgyWriteReceipt.Option,out var write) ||
                        write is null || !write.Matches(payload))
                    {
                        result.ErrorMessage="Local AGY envelope or complete input delivery could not be verified.";
                        result.FinalTransportStage="LocalWriteMismatch";
                        result.WireMatches=false;
                        return result;
                    }
                    result.AgyWrite=write;
                }
                if(!response.IsSuccessStatusCode)
                {
                    result.FinalTransportStage = "HttpStatus";
                    // Never log upstream error bodies. For 400/413 retain only the UTF-8 request size.
                    result.ErrorMessage=FormatHttpErrorMessage(code,payload);
                    if(!fixedParallel && emitParallelToolCallsField && code is 400 or 422 && IsParallelToolCallsRejection(code,
                        await response.Content.ReadAsStringAsync(cts.Token)))
                    {
                        ParallelToolCallsDisabledEndpoints[modelRoute]=true;
                        emitParallelToolCallsField=false;
                        builtPayload = Payload(messages);
                        payload = builtPayload.Json;
                        var compacted = budget?.WireCompaction;
                        budget = RequestBudgetCheck.Measure(policy, contextWindow, profile, payload);
                        if (budget != null && compacted != null) budget = budget with { WireCompaction = compacted };
                        if(attempt>=maxAttempts)maxAttempts++;
                        retries.Record(attempt, RetryReason.ParallelParameterRejected, code);
                        prior.Add(code);
                        continue;
                    }
                    if(IsRetryableStatus(code))
                        result.RetryNotBeforeUtc=LlmStreamCallResult.Cooldown(response.Headers.RetryAfter,DateTimeOffset.UtcNow);
                    if(attempt<maxAttempts && IsRetryableStatus(code) &&
                        RetryDelay(attempt,response.Headers.RetryAfter,DateTimeOffset.UtcNow,timeout) is TimeSpan pause &&
                        retries.TryRecordStatusRetry(result,fixedParallel,attempt,code,timeout,pause,prior))
                    {
                        response.Dispose();
                        await _wait(pause,ct);
                        continue;
                    }
                }
                else
                {
                    if(string.Equals(response.Content.Headers.ContentType?.MediaType,"text/event-stream",StringComparison.OrdinalIgnoreCase))
                        throw new ResponseValidationException(ReasonStreamingResponseRejected);
                    string body=await response.Content.ReadAsStringAsync(cts.Token);
                    if (response.Headers.TryGetValues(Llm.AgyCliChatHandler.TtftHeader, out var tv) && double.TryParse(tv.FirstOrDefault(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var ttft)) result.TimeToFirstTokenMs = ttft;
                    ParseNonStreamingResponse(body,result,profile.IsAgyCli());
                    result.RawResponseJson=body;
                    if (budget?.CheckResponse(result) is string violation)
                        throw new ResponseValidationException(violation);
                    if((profile.RequireServedModelMatch || budget?.Enforced == true) && (string.IsNullOrWhiteSpace(result.ServedModel) ||
                        result.ServedModel!=result.RequestedModel))
                        throw new ResponseValidationException(ReasonServedModelMismatch);
                    if (string.IsNullOrEmpty(result.ReasoningContent))
                        result.ReasoningContent = profile.PreserveToolHistory() && result.ToolCalls.Count > 0 ? string.Empty : null;
                    result.Succeeded=true;
                }
            }
            catch(Exception) when(checking){throw;} // A local guard failure is never a transport retry.
            catch(HttpRequestException ex) when (!ct.IsCancellationRequested && attempt<maxAttempts &&
                result.HttpStatusCode==0 && result.SseChunkCount==0 && BeforeConnectFailure(ex) is string reason &&
                RetryDelay(attempt,null,DateTimeOffset.UtcNow,timeout) is TimeSpan delay)
            {
                connections[attempt]=reason;
                retries.Record(attempt, RetryReason.PreConnect, delay:delay);
                await _wait(delay,ct);
                continue;
            }
            catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
            catch(HttpRequestException ex) when (!ct.IsCancellationRequested && result.HttpStatusCode==0 && result.SseChunkCount==0 &&
                BeforeConnectFailure(ex) is string finalReason)
            {
                connections[attempt]=finalReason;
                result.PriorConnectionFailures=new(connections);
                result.FinalTransportStage="PreConnect";
                result.ErrorMessage=$"Provider {ex.GetType().Name} (attempt {attempt}/{maxAttempts}).";
            }
            catch(OperationCanceledException) when(!ct.IsCancellationRequested && deadline.IsCancellationRequested &&
                attempt<maxAttempts &&
                result.HttpStatusCode==0 && result.SseChunkCount==0 &&
                RetryDelay(attempt,null,DateTimeOffset.UtcNow,timeout) is TimeSpan timeoutDelay)
            {
                if(!retries.HoldUnconfirmed(result,fixedParallel,attempt,timeout,RetryReason.TimeoutBeforeHeaders))
                {
                    retries.Record(attempt, RetryReason.TimeoutBeforeHeaders, delay:timeoutDelay);
                    await _wait(timeoutDelay,ct);
                    continue;
                }
            }
            catch(OperationCanceledException) when(!ct.IsCancellationRequested)
            {
                // An adapter can cancel early. Only the deadline timer proves expiry.
                bool timedOut=deadline.IsCancellationRequested;
                if(result.HttpStatusCode!=0){
                    result.FinalTransportStage=timedOut?"ResponseReadTimeout":"ResponseCanceled";
                    result.ErrorMessage=$"Response incomplete after headers (attempt {attempt}/{maxAttempts}).";
                }else if(timedOut){
                    result.FinalTransportStage="RequestTimeout";
                    result.ErrorMessage=$"Request timeout after {timeout}s (attempt {attempt}/{maxAttempts}).";
                }else{
                    result.FinalTransportStage="AmbiguousPostSend";
                    result.ErrorMessage=$"Provider canceled without a timeout signal (attempt {attempt}/{maxAttempts}).";
                }
            }
            catch(ResponseValidationException ex)
            {
                result.FinalTransportStage="ResponseValidation";
                result.ErrorMessage=$"Provider {ex.ReasonCode} (attempt {attempt}/{maxAttempts}).";
            }
            catch(Exception) when(ct.IsCancellationRequested){throw new OperationCanceledException(ct);}
            catch(Exception ex) when (!ct.IsCancellationRequested &&
                ex is HttpRequestException or IOException &&
                attempt < maxAttempts &&
                result.HttpStatusCode == 0 && result.SseChunkCount == 0 &&
                result.ToolCalls.Count == 0 && string.IsNullOrEmpty(result.RawResponseJson) &&
                RetryDelay(attempt, null, DateTimeOffset.UtcNow, timeout) is TimeSpan resetDelay)
            {
                connections[attempt] = $"PostSendTransportReset{FormatAmbiguousDetail(ex)}";
                if(!retries.HoldUnconfirmed(result,fixedParallel,attempt,timeout,RetryReason.ResetAfterSend,ex))
                {
                    retries.Record(attempt, RetryReason.ResetAfterSend, delay:resetDelay);
                    await _wait(resetDelay, ct);
                    continue;
                }
                result.PriorConnectionFailures=new(connections);
            }
            catch(Exception ex) when(ex is HttpRequestException or IOException or JsonException or InvalidOperationException or InvalidDataException)
            {
                if (ex is HttpRequestException or IOException &&
                    result.HttpStatusCode == 0 && result.SseChunkCount == 0 &&
                    result.ToolCalls.Count == 0 && string.IsNullOrEmpty(result.RawResponseJson))
                {
                    connections[attempt] = $"PostSendTransportReset{FormatAmbiguousDetail(ex)}";
                    result.PriorConnectionFailures = new(connections);
                }
                result.FinalTransportStage="AmbiguousPostSend";
                result.ErrorMessage=$"Provider {ex.GetType().Name}{FormatAmbiguousDetail(ex)} (attempt {attempt}/{maxAttempts}).";
            }
            if(!result.Succeeded)
            {
                result.RawResponseJson=string.Empty;
                result.ToolCalls.Clear();
                result.Content = string.Empty;
                result.ReasoningContent = null;
            }
            ct.ThrowIfCancellationRequested();
            result.WireMatches = ComputeWireMatches(profile, messages, tools, toolChoice, result);
            result.TotalElapsedMs=sw.Elapsed.TotalMilliseconds;
            return result;
        }
    }

    internal static bool ComputeWireMatches(
        LlmEndpointProfile profile,
        IReadOnlyList<LlmChatMessage> messages,
        IReadOnlyList<object>? tools,
        string? toolChoice,
        LlmStreamCallResult r)
    {
        if (profile == null || r == null) return false;
        if (profile.ClaimsCodexRoute() && (!profile.IsCodexCli() || r.CodexWrite?.Matches(r)!=true))return false;
        if (r.BudgetCheck is { Enforced: true, PostflightViolation: not null }) return false;
        if (r.OutputCapExceeded == true || r.StreamRequested != false ||
            r.SseChunkCount != 0 ||
            string.IsNullOrWhiteSpace(profile.Model) ||
            r.RequestedModel != profile.Model ||
            r.MaxOutputTokens != profile.MaxOutputTokens ||
            r.ReasoningEffort != profile.ReasoningEffort)
            return false;
        if (!string.IsNullOrEmpty(r.ErrorMessage) &&
            r.ErrorMessage.Contains(ReasonStreamingResponseRejected, StringComparison.Ordinal))
            return false;
        if ((profile.RequireServedModelMatch || profile.IsAgyCli() || r.BudgetCheck?.Enforced == true) &&
            (string.IsNullOrWhiteSpace(r.ServedModel) || r.ServedModel != r.RequestedModel))
            return false;
        bool fixedParallel = tools is { Count: > 0 } && RequiresXsParallelField(profile);
        if (fixedParallel && r.ParallelToolCallsWireSent != true) return false;
        if (r.RequestPayloadJson == BuildChatCompletionsPayloadJson(
                profile, messages, false, tools, toolChoice, true))
            return true;
        return !fixedParallel && r.RequestPayloadJson == BuildChatCompletionsPayloadJson(
                   profile, messages, false, tools, toolChoice, false);
    }

    private static void CheckFinish(LlmStreamCallResult result,int count)
    {
        if(result.FinishReason is not ("stop" or "tool_calls" or "function_call") ||
            (result.FinishReason!="stop" && count==0))
            throw new ResponseValidationException(ReasonTruncatedFinishReason);
    }

    internal static void VerifyAgyJson(JsonElement value)
    {
        try { VerifyUnambiguous(value); }
        catch (ResponseValidationException e) { throw new JsonException(e.ReasonCode); }
    }

    private static void VerifyUnambiguous(JsonElement value)
    {
        if(value.ValueKind==JsonValueKind.Object)
        {
            var seen=new HashSet<string>(StringComparer.Ordinal);
            foreach(var member in value.EnumerateObject())
            {
                if(!seen.Add(member.Name))
                    throw new ResponseValidationException(ReasonDuplicateJsonKey);
                VerifyUnambiguous(member.Value);
            }
        }
        else if(value.ValueKind==JsonValueKind.Array)
            foreach(var item in value.EnumerateArray())VerifyUnambiguous(item);
    }

    private static void ParseNonStreamingResponse(string json, LlmStreamCallResult result, bool agyAdapter)
    {
        using var doc=JsonDocument.Parse(json);
        var root=doc.RootElement;
        if(root.ValueKind!=JsonValueKind.Object)
            throw new ResponseValidationException(ReasonMalformedChoices);
        // Reject duplicate keys before a second choice, model ID or function overwrites the first.
        VerifyUnambiguous(root);
        if(root.TryGetProperty("error",out var error) && error.ValueKind!=JsonValueKind.Null)
            throw new ResponseValidationException(ReasonProviderErrorObject);
        if(TryGetNonEmptyString(root,"request_id",out var id) || TryGetNonEmptyString(root,"id",out id))
            result.RequestId=id;
        if(TryGetNonEmptyString(root,"model",out var model))result.ServedModel=model;
        ProviderUsageEvidence.Read(root, result, agyAdapter);
        result.CheckOutputCap();
        if (result.OutputCapExceeded == true) throw new ResponseValidationException("OutputCapExceeded");
        if (result.ProviderUsage?.Issues.Contains("InvalidOutput") == true)
            throw new ResponseValidationException("InvalidOutputCount");
        if(!root.TryGetProperty("choices",out var choices) || choices.ValueKind!=JsonValueKind.Array ||
            choices.GetArrayLength()!=1 || choices[0].ValueKind!=JsonValueKind.Object ||
            !TryGetNonEmptyString(choices[0],"finish_reason",out var reason) ||
            !choices[0].TryGetProperty("message",out var message) || message.ValueKind!=JsonValueKind.Object)
            throw new ResponseValidationException(ReasonMalformedChoices);
        if(choices[0].TryGetProperty("delta",out _) ||
            (message.TryGetProperty("role",out var role) && (role.ValueKind!=JsonValueKind.String || role.GetString()!="assistant")))
            throw new ResponseValidationException(ReasonMalformedChoices);
        result.FinishReason=reason;
        if(TryGetNonEmptyString(message,"content",out var content))result.Content=content;
        if(TryGetNonEmptyString(message,"reasoning_content",out var why) ||
            TryGetNonEmptyString(message,"reasoning",out why))result.ReasoningContent=why;
        if(message.TryGetProperty("tool_calls",out var calls) && calls.ValueKind!=JsonValueKind.Null)
        {
            if(calls.ValueKind!=JsonValueKind.Array)
                throw new ResponseValidationException(ReasonMalformedToolCalls);
            var identities=new HashSet<string>(StringComparer.Ordinal);
            foreach(var tc in calls.EnumerateArray())
            {
                if(tc.ValueKind!=JsonValueKind.Object ||
                    !TryGetNonEmptyString(tc,"id",out var cid) || !identities.Add(cid) ||
                    (tc.TryGetProperty("type",out var kind) && (kind.ValueKind!=JsonValueKind.String || kind.GetString()!="function")) ||
                    !tc.TryGetProperty("function",out var fn) || fn.ValueKind!=JsonValueKind.Object ||
                    !TryGetNonEmptyString(fn,"name",out var name) ||
                    !fn.TryGetProperty("arguments",out var args) ||
                    args.ValueKind is not (JsonValueKind.String or JsonValueKind.Object))
                    throw new ResponseValidationException(ReasonMalformedToolCalls);
                result.ToolCalls.Add(new LlmToolCall {Id=cid,Name=name,
                    ArgumentsJson=args.ValueKind==JsonValueKind.Object ? args.GetRawText() : args.GetString()!});
            }
        }
        CheckFinish(result,result.ToolCalls.Count);
    }

    private static bool TryGetNonEmptyString(JsonElement obj, string propName, out string value)
    {
        if (obj.TryGetProperty(propName, out var prop) && prop.ValueKind == JsonValueKind.String)
        {
            var s = prop.GetString();
            if (!string.IsNullOrEmpty(s))
            {
                value = s;
                return true;
            }
        }
        value = string.Empty;
        return false;
    }

    public static string BuildChatCompletionsPayloadJson(
        LlmEndpointProfile profile,
        IReadOnlyList<LlmChatMessage> messages,
        bool useStream,
        IReadOnlyList<object>? tools,
        string? toolChoice,
        bool includeParallelToolCalls) =>
        BuildChatCompletionsPayload(profile, messages, useStream, tools, toolChoice, includeParallelToolCalls).Json;

    internal static (string Json, int ToolSchemaChars) BuildChatCompletionsPayload(
        LlmEndpointProfile profile,
        IReadOnlyList<LlmChatMessage> messages,
        bool useStream,
        IReadOnlyList<object>? tools,
        string? toolChoice,
        bool includeParallelToolCalls)
    {
        var serializedMessages = new List<Dictionary<string, object?>>(messages.Count);
        foreach (var m in messages)
        {
            var msgObj = new Dictionary<string, object?>
            {
                ["role"] = m.Role
            };

            if (string.Equals(m.Role, "assistant", StringComparison.OrdinalIgnoreCase) &&
                m.ToolCalls != null && m.ToolCalls.Count > 0)
            {
                msgObj["content"] = string.IsNullOrEmpty(m.Content) ? null : m.Content;
                if (m.ReasoningContent != null && (profile.PreserveToolHistory() || !string.IsNullOrEmpty(m.ReasoningContent)))
                    msgObj["reasoning_content"] = m.ReasoningContent;

                msgObj["tool_calls"] = m.ToolCalls.Select((tc, idx) => new Dictionary<string, object>
                {
                    ["index"] = idx,
                    ["id"] = tc.Id,
                    ["type"] = "function",
                    ["function"] = new Dictionary<string, object>
                    {
                        ["name"] = tc.Name,
                        ["arguments"] = string.IsNullOrWhiteSpace(tc.ArgumentsJson) ? "{}" : tc.ArgumentsJson
                    }
                }).ToList();
            }
            else if (string.Equals(m.Role, "tool", StringComparison.OrdinalIgnoreCase))
            {
                msgObj["tool_call_id"] = m.ToolCallId ?? string.Empty;
                msgObj["content"] = m.Content ?? string.Empty;
            }
            else
            {
                msgObj["content"] = m.Content ?? string.Empty;
            }

            // DeepSeek needs reasoning_content on every assistant turn while tools are active.
            // Other preserving profiles, including Qwen, replay it for tool calls only.
            if (profile.DeepSeekTools() && string.Equals(m.Role, "assistant", StringComparison.OrdinalIgnoreCase)
                && tools is { Count: > 0 } && m.ReasoningContent != null)
                msgObj["reasoning_content"] = m.ReasoningContent;
            serializedMessages.Add(msgObj);
        }

        var payloadDict = new Dictionary<string, object>
        {
            ["model"] = profile.Model,
            ["max_tokens"] = profile.MaxOutputTokens,
            // useStream is retained in the legacy serializer signature only.
            ["stream"] = false,
            ["messages"] = serializedMessages
        };

        int toolSchemaChars = 0;
        if (tools != null && tools.Count > 0)
        {
            var toolsElement = JsonSerializer.SerializeToElement(tools, CompactJsonOptions);
            toolSchemaChars = toolsElement.GetRawText().Length;
            payloadDict["tools"] = toolsElement;
            payloadDict["tool_choice"] = string.IsNullOrWhiteSpace(toolChoice) ? "auto" : toolChoice;
            if (includeParallelToolCalls)
                payloadDict["parallel_tool_calls"] = profile.ParallelToolCalls;
        }

        if (!string.IsNullOrWhiteSpace(profile.ReasoningEffort))
            payloadDict["reasoning_effort"] = profile.ReasoningEffort;

        if (profile.DeepSeekTools() && profile.ReasoningEffort is "low" or "medium" or "high" or "xhigh" or "max")
            payloadDict["thinking"] = new { type = "enabled" };
        else if (profile.QwenTools() && profile.ReasoningEffort is "low" or "medium" or "high" or "xhigh" or "max")
        {
            payloadDict["enable_thinking"]=true;
            if (profile.ThinkingBudget.HasValue)payloadDict["thinking_budget"]=profile.ThinkingBudget.Value;
        }
        else if (profile.Temperature.HasValue)
            payloadDict["temperature"] = profile.Temperature.Value;

        return (JsonSerializer.Serialize(payloadDict, CompactJsonOptions), toolSchemaChars);
    }

    public static bool IsParallelToolCallsRejection(int statusCode, string? responseBody)
    {
        if (statusCode != 400 && statusCode != 422)
            return false;
        if (string.IsNullOrWhiteSpace(responseBody))
            return false;
        return responseBody.Contains("parallel_tool_calls", StringComparison.OrdinalIgnoreCase);
    }

    internal static string FormatAmbiguousDetail(Exception ex)
    {
        string? httpErr = ex is HttpRequestException hre ? hre.HttpRequestError.ToString() : null;
        string? sockErr = null;
        int depth = 0;
        for (Exception? cur = ex.InnerException; cur != null && sockErr == null && depth < 6; cur = cur.InnerException, depth++)
        {
            if (cur is SocketException se)
                sockErr = se.SocketErrorCode.ToString();
        }
        if (httpErr != null && sockErr != null) return $" [{httpErr}/{sockErr}]";
        if (httpErr != null) return $" [{httpErr}]";
        if (sockErr != null) return $" [{sockErr}]";
        return string.Empty;
    }

    internal static string FormatHttpErrorMessage(int statusCode, string payload) =>
        statusCode is 400 or 413
            ? $"HTTP {statusCode} (requestBytes={Encoding.UTF8.GetByteCount(payload)})"
            : $"HTTP {statusCode}";

    internal static bool IsRetryableStatus(int code) => code is 408 or 429 or 499 or 500 or 502 or 503 or 504;

    public void Dispose() => _http.Dispose();
}
