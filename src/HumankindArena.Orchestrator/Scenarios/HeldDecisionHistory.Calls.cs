using System.Text.Json;

namespace HumankindArena.Orchestrator;

internal static partial class HeldDecisionHistory
{
    private static bool SeatCall(LlmCallAuditRecord row, Pins p, int round) =>
        row.EmpireIndex == p.Seat && row.Turn == p.Turn && row.Round == round &&
        row.PhaseKind == "Interactive" && row.SubPhase == 1 && row.SubPhaseIndex == 1 &&
        row.CallIndexWithinTurn == round;

    private static bool Success(LlmCallAuditRecord row) =>
        row is { Succeeded: true, ParseSucceeded: true, HttpStatusCode: 200, WireMatches: true,
            Attempts: > 0, TransportTraceVersion: 1, PriorConnectionFailures.Count: 0 } &&
        row.PriorRetries != null && row.PriorRetries.All(r => r is { Reason: RetryReason.HttpStatus }) &&
        row.PriorHttpStatuses != null && row.Attempts == row.PriorHttpStatuses.Length + 1 &&
        AttemptAccounting.PriorConsistent(row, true);

    private static bool CallFields(JsonElement x) =>
        Unique(x) && Has(x, "CallSequence", "EmpireIndex", "Turn", "Round", "PhaseKind", "SubPhase",
            "SubPhaseIndex", "CallIndexWithinTurn", "Succeeded", "TimestampUtc", "HttpStatusCode",
            "ParseSucceeded", "WireMatches", "Attempts", "TransportTraceVersion", "PriorHttpStatuses",
            "PriorRetries", "PriorConnectionFailures") && Unique(x.GetProperty("PriorConnectionFailures")) &&
        x.GetProperty("PriorRetries").ValueKind == JsonValueKind.Array &&
        x.GetProperty("PriorRetries").EnumerateArray().All(r => Unique(r) &&
            Has(r, "Attempt", "Reason", "HttpStatus", "AttemptMs", "PlannedDelayMs", "UpstreamUsageUnknown") &&
            r.GetProperty("Reason").ValueEquals("HttpStatus") &&
            r.GetProperty("UpstreamUsageUnknown").GetBoolean() ==
                AttemptAccounting.GatewayUncertain(r.GetProperty("HttpStatus").GetInt32())) &&
        (!x.TryGetProperty("DecisionView", out var point) || Stamp(point));

    private static bool Budget(JsonElement raw) =>
        raw.TryGetProperty("BudgetCheck", out var b) && Unique(b) &&
        b.GetProperty("Enforced").ValueKind == JsonValueKind.True &&
        b.GetProperty("PreflightViolation").ValueKind == JsonValueKind.Null &&
        b.GetProperty("PostflightViolation").ValueKind == JsonValueKind.Null;

    private static bool Failure(JsonElement raw, LlmCallAuditRecord row, Pins p, int bytes)
    {
        // A failed HTTP 0 with no usage report is different from a completed call
        // with a retryable HTTP status in its earlier attempt history.
        if (!Has(raw, "RequestSha256", "UsageReported", "PromptUsageReported", "CompletionUsageReported",
            "CacheUsageReported", "ReasoningUsageReported", "ProviderUsage", "PromptTokens", "CompletionTokens",
            "ReasoningTokens", "CachedTokens", "TotalTokens", "ResponseChars", "ReasoningChars", "CommandCount",
            "SseChunkCount", "StreamRequested", "ReturnedToolDigests", "BudgetCheck") ||
            !Budget(raw) || !SeatCall(row, p, p.Round) ||
            row.CallSequence != p.Sequence || !row.TimestampUtc.EqualsExact(p.FailedAt) ||
            row.RequestSha256 != p.RequestHash || row.BudgetCheck?.CandidateUtf8Bytes != bytes ||
            row is not
            {
                Succeeded: false, ParseSucceeded: false, HttpStatusCode: 0, FinalTransportStage: "AmbiguousPostSend",
                DecisionView: null, Attempts: 1, TransportTraceVersion: 1, WireMatches: false, StreamRequested: false,
                UsageReported: false, PromptUsageReported: false, CompletionUsageReported: false,
                ReasoningUsageReported: false, CacheUsageReported: false, ProviderUsage: null,
                PromptTokens: null, CompletionTokens: null, ReasoningTokens: null, TotalTokens: null, CachedTokens: null,
                SseChunkCount: 0, ReasoningChars: 0, ResponseChars: 0, CommandCount: 0, ReturnedToolDigests.Length: 0,
                PriorHttpStatuses.Length: 0, PriorRetries.Count: 0, PriorConnectionFailures.Count: 1,
                RetryNotBeforeUtc: null, MaxOutputTokens: > 0, CodexUnclosed: null, CodexWrite: null, CodexNotices: null,
                BudgetCheck: { Enforced: true, PreflightViolation: null, PostflightViolation: null }
            } ||
            !Exact(raw.GetProperty("PriorConnectionFailures"), "1") ||
            raw.GetProperty("PriorConnectionFailures").GetProperty("1").GetString() != "PostSendTransportReset [ResponseEnded]" ||
            row.OutputCapExceeded == true || row.ConsultedTopics is { Count: > 0 } ||
            !string.IsNullOrEmpty(row.FinishReason) || string.IsNullOrWhiteSpace(row.ErrorMessage) ||
            !string.IsNullOrEmpty(row.ServedModel) || string.IsNullOrWhiteSpace(row.RequestedModel) ||
            string.IsNullOrWhiteSpace(row.ReasoningEffort) || row.TotalElapsedMs <= 0 || !double.IsFinite(row.TotalElapsedMs))
            return false;
        var accounting = new AttemptAccounting();
        accounting.Observe(row);
        return accounting is { MissingHistory: 0, Attempts: 1, FinalUncertain: 1, PriorUncertain: 0 };
    }

    private static bool Payload(ReadOnlyMemory<byte> bytes, LlmCallAuditRecord row, bool fresh)
    {
        using var source = JsonDocument.Parse(bytes);
        var root = source.RootElement;
        if (!Unique(root) || !root.GetProperty("model").ValueEquals(row.RequestedModel) ||
            root.GetProperty("max_tokens").GetInt32() != row.MaxOutputTokens ||
            root.GetProperty("stream").ValueKind != JsonValueKind.False ||
            !root.GetProperty("reasoning_effort").ValueEquals(row.ReasoningEffort) ||
            root.GetProperty("parallel_tool_calls").ValueKind != JsonValueKind.True ||
            !root.GetProperty("tool_choice").ValueEquals("auto") ||
            root.GetProperty("tools").GetArrayLength() == 0) return false;
        var messages = root.GetProperty("messages");
        if (messages.GetArrayLength() < 2) return false;
        if (!fresh) return true;
        static bool Message(JsonElement m, string role) =>
            Exact(m, "role", "content") && m.GetProperty("role").ValueEquals(role) &&
            !string.IsNullOrWhiteSpace(m.GetProperty("content").GetString());
        return messages.GetArrayLength() == 2 && Message(messages[0], "system") && Message(messages[1], "user");
    }

    private static bool Previous(LlmCallAuditRecord? row, Pins p) =>
        row is { DecisionView: { Schema: 1 } view } && SeatCall(row, p, p.Round - 1) &&
        view.Turn == p.Turn && view.Seat == p.Seat && view.Frame >= 0 && view.Frame <= p.Frame &&
        view.SeatObservation == p.PriorObservation && Utc(view.CapturedAtUtc) && Utc(row.TimestampUtc) &&
        view.CapturedAtUtc <= row.TimestampUtc && row.TimestampUtc < p.FailedAt;

    // Only check the recorded shape required by DecisionPoint.Finish. No tool is executed or credited.
    private static bool Response(LlmCallAuditRecord row) =>
        row.FinalTransportStage == "" && row.SseChunkCount == 0 && row.ReturnedToolDigests is { } tools &&
        (tools.Length == 0 ? row.FinishReason == "stop" && row.ResponseChars > 0 :
            row.FinishReason is "stop" or "tool_calls" or "function_call" &&
            tools.All(hash => Hex(hash) && hash.All(char.IsAsciiHexDigitUpper)));

    private static bool NewDecision(LlmCallAuditRecord row, LlmCallAuditRecord old, Pins p, DateTimeOffset authorized,
        string newHash, DecisionViewStamp stamp, int bytes) =>
        Success(row) && Response(row) && SeatCall(row, p, p.Round + 1) && row.CallSequence == p.Sequence + 1 &&
        row.DecisionView is { } point && point == stamp && point.CapturedAtUtc.EqualsExact(stamp.CapturedAtUtc) &&
        Utc(row.TimestampUtc) && row.TimestampUtc >= authorized && row.RequestSha256 == newHash &&
        row.RequestedModel == old.RequestedModel && row.ServedModel == row.RequestedModel &&
        row.ReasoningEffort == old.ReasoningEffort && row.MaxOutputTokens == old.MaxOutputTokens &&
        row.StreamRequested == false && row.OutputCapExceeded != true && row.CodexUnclosed == null &&
        row.BudgetCheck is { Enforced: true, PreflightViolation: null, PostflightViolation: null } budget &&
        budget.CandidateUtf8Bytes == bytes;

    // Sequence numbers are issued before the recorder acquires its append lock. Only distinct
    // seats in one phase can finish their writes out of order. Never sort or re-encode the journal.
    private sealed class CallOrder
    {
        private int turn, phase;
        private long? wakeStride;
        private long first, high;
        private readonly HashSet<long> window = [];
        private readonly Dictionary<int, (long Sequence, int Round, DateTimeOffset At)> seats = [];
        internal bool Complete => window.Count == 0;

        private bool PhaseClock(Pins p, LlmCallAuditRecord row)
        {
            if (row.SubPhase < 1 || row.SubPhaseIndex != row.SubPhase || row.Round < 1) return false;
            if (row.SubPhase == 1)
                return row.PhaseKind == "Interactive" && row.Round <= p.RoundLimit && row.CallIndexWithinTurn == row.Round;
            // The tactical limit is not in the receipt. Check the encoded stride against the writer's
            // possible range, without assuming the optional setting or requiring all seats to wake.
            long waves = row.SubPhase - 1L, delta = (long)row.CallIndexWithinTurn - row.Round;
            long stride = delta / waves;
            if (row.PhaseKind != "WakeUp" || delta % waves != 0 ||
                stride < Math.Max(20, p.RoundLimit) || stride > Math.Max(40, p.RoundLimit) ||
                row.Round > stride || wakeStride.HasValue && wakeStride != stride) return false;
            wakeStride = stride;
            return true;
        }

        internal bool Observe(long physical, Pins p, JsonElement raw, LlmCallAuditRecord row)
        {
            long id = row.CallSequence;
            if (row.Turn < 1 || row.EmpireIndex < 0 || !PhaseClock(p, row) || !Utc(row.TimestampUtc) ||
                row.DecisionView is { } point && (point.Schema != 1 || point.Turn != row.Turn ||
                    point.Seat != row.EmpireIndex || point.Frame < 0 || point.SeatObservation < 1 ||
                    !Utc(point.CapturedAtUtc) || point.CapturedAtUtc > row.TimestampUtc)) return false;
            if (row.Turn != turn || row.SubPhase != phase)
            {
                if (!Complete || row.Turn < turn || row.Turn == turn && row.SubPhase < phase) return false;
                seats.Clear();
                turn = row.Turn;
                phase = row.SubPhase;
            }
            if (seats.TryGetValue(row.EmpireIndex, out var last) &&
                (id <= last.Sequence || row.Round <= last.Round || row.TimestampUtc < last.At)) return false;
            seats[row.EmpireIndex] = (id, row.Round, row.TimestampUtc);

            // Both transition records remain at their original physical positions.
            if (physical == p.Sequence || physical == p.Sequence + 1) return Complete && id == physical;
            if (Complete && physical == id) return true;
            if (!CompleteReply(raw, row) || physical < p.Sequence && id >= p.Sequence) return false;
            if (Complete) first = high = physical;
            if (id < first || !window.Add(id)) return false;
            high = Math.Max(high, id);
            // There are now physical - first + 1 distinct numbers in [first, high].
            // A closed window proves continuity and excludes duplicate IDs in later windows.
            if (high == physical) window.Clear();
            return true;
        }
    }

    private static bool CompleteReply(JsonElement raw, LlmCallAuditRecord row) =>
        Has(raw, "FinalTransportStage", "SseChunkCount") && Success(row) && Response(row) &&
        row.StreamRequested == false && row.OutputCapExceeded != true &&
        row.RequestSha256 is { Length: 64 } digest && digest.All(char.IsAsciiHexDigitUpper) &&
        !string.IsNullOrWhiteSpace(row.RequestedModel) && row.ServedModel == row.RequestedModel &&
        Budget(raw) && row.BudgetCheck is { Enforced: true, CandidateUtf8Bytes: > 0,
            PreflightViolation: null, PostflightViolation: null };

    private static Finding Ledger(Pins p, Evidence data, DateTimeOffset authorized, DecisionViewStamp stamp,
        string newHash, ref Stage stage)
    {
        int start = 0, actorRounds = 0, recovered = 0;
        long count = 0;
        var order = new CallOrder();
        LlmCallAuditRecord? previous = null, failed = null;
        bool recorded = false;
        DateTimeOffset completed = default;
        while (start < data.Calls.Length)
        {
            count++;
            stage = count <= p.Sequence ? Stage.Calls : recorded ? Stage.LaterRows : Stage.NewDecision;
            using var doc = JsonDocument.Parse(Line(data.Calls, ref start));
            var raw = doc.RootElement;
            if (!CallFields(raw)) return new(Status.Conflict, stage);
            var row = LlmCallAuditRecord.ReadChecked(raw);
            if (!order.Observe(count, p, raw, row)) return new(Status.Conflict, stage);
            if (recorded)
            {
                // A subsequent interruption can only be historical context, never a new authorization.
                if (row.CallSequence <= p.Sequence + 1 || row.TimestampUtc < completed ||
                    row.Turn == p.Turn && row.SubPhase == 1 &&
                        (row.EmpireIndex != p.Seat || row.Round <= p.Round + 1) ||
                    string.Equals(row.RequestSha256, p.RequestHash, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(row.RequestSha256, newHash, StringComparison.OrdinalIgnoreCase) ||
                    !AttemptAccounting.PriorConsistent(row, false)) return new(Status.Conflict, stage);
                continue;
            }
            if (row.Turn > p.Turn || row.Turn == p.Turn && row.SubPhase != 1) return new(Status.Conflict, stage);
            if (count < p.Sequence)
            {
                if (!Success(row)) return new(Status.Conflict, Stage.Previous);
                recovered = checked(recovered + row.PriorHttpStatuses.Count(code => code == 502));
                if (row.EmpireIndex == p.Seat && row.Turn == p.Turn)
                {
                    if (row.Round != ++actorRounds) return new(Status.Conflict, Stage.Previous);
                    previous = row;
                }
                continue;
            }
            if (count == p.Sequence)
            {
                // The original journal digest covers the last newline, including CR when present.
                if (Sha(data.Calls[..start]) != p.CallsSha) return new(Status.Conflict, Stage.Prefix);
                if (!Previous(previous, p)) return new(Status.Conflict, Stage.Previous);
                stage = Stage.Failure;
                if (!Failure(raw, row, p, data.FailedRequest.Length) || !Payload(data.FailedRequest, row, false))
                    return new(Status.Conflict, stage);
                failed = row;
                continue;
            }
            if (data.NewRequest.IsEmpty) return new(Status.MissingEvidence, Stage.RequestBytes, recovered, true);
            if (failed == null || !Budget(raw) || !Has(raw, "FinalTransportStage", "SseChunkCount") ||
                !NewDecision(row, failed, p, authorized, newHash, stamp, data.NewRequest.Length) ||
                !Payload(data.NewRequest, row, true)) return new(Status.Conflict, Stage.NewDecision, recovered, true);
            recorded = true;
            completed = row.TimestampUtc;
        }
        if (!order.Complete) return new(Status.Conflict, stage);
        if (failed == null) return new(Status.MissingEvidence, Stage.Failure);
        bool? priorRetry = previous?.PriorHttpStatuses.Contains(502);
        return recorded ? new(Status.HistoricalDecisionRecorded, Stage.Complete, recovered, true, priorRetry) :
            new(Status.SendReceiptOnly, Stage.NewDecision, recovered, true, priorRetry);
    }
}
