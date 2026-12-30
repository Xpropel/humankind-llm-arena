using System.Globalization;
using System.Text.Json.Nodes;

namespace HumankindArena.WebDashboard;

public sealed partial class LiveTelemetryService
{
    /// <summary>
    /// R28 (P3-P1-3): Aggregates per-seat / per-model tool calls, succeeded/failed counts, error code
    /// breakdowns, timeouts, and LLM retries into a formula-escaped CSV stream for scientific audits.
    /// </summary>
    public async Task StreamActionAuditCsvAsync(string safeRunId, string? toolCallsPath, Stream output, CancellationToken ct)
    {
        var manifest = TryReadManifest(safeRunId);
        ExtractSeatModelsSummary(manifest, out _, out var seatModels);
        string runDir = Path.Combine(_runsRoot, safeRunId);

        var seats = new SortedSet<int>();
        foreach (string sk in seatModels.Keys)
            if (int.TryParse(sk, NumberStyles.Integer, CultureInfo.InvariantCulture, out int si) && si is >= 0 and < 10)
                seats.Add(si);

        var callsBySeat = new Dictionary<int, (long Calls, long Succeeded, long Failed, long Timeouts, Dictionary<string, int> Errors)>();
        var retriesBySeat = new Dictionary<int, long>();

        void TouchSeat(int seatIdx)
        {
            if (seatIdx is < 0 or >= 10) return;
            seats.Add(seatIdx);
            if (!callsBySeat.ContainsKey(seatIdx))
                callsBySeat[seatIdx] = (0, 0, 0, 0, new Dictionary<string, int>(StringComparer.Ordinal));
        }

        var countedTimeoutReceipts = new HashSet<string>(StringComparer.Ordinal);
        var countedTimeoutLegacyKeys = new HashSet<(int Seat, int Turn, int Round, string ToolCallId)>();

        if (toolCallsPath != null)
        {
            await StreamJsonlAsync(toolCallsPath, line =>
            {
                JsonNode? node;
                try { node = JsonNode.Parse(line); } catch { return Task.CompletedTask; }
                if (node == null) return Task.CompletedTask;
                int seatIdx = GetInt(node, "EmpireIndex", "empireIndex", -1);
                if (seatIdx is < 0 or >= 10) return Task.CompletedTask;
                TouchSeat(seatIdx);
                var acc = callsBySeat[seatIdx];
                bool ok = GetBool(node, "Succeeded", "succeeded", false);
                string errCode = SanitizePublicText(GetStr(node, "ErrorCode", "errorCode", ""), 64);
                bool isTimeout = GetBool(node, "IsTimeout", "isTimeout", false) ||
                                 errCode.Contains("Timeout", StringComparison.OrdinalIgnoreCase);
                acc.Calls++;
                if (ok) acc.Succeeded++;
                else
                {
                    acc.Failed++;
                    if (isTimeout)
                    {
                        acc.Timeouts++;
                        string receiptId = GetStr(node, "ReceiptId", "receiptId", "").Trim();
                        if (!string.IsNullOrEmpty(receiptId))
                            countedTimeoutReceipts.Add(receiptId);
                        string toolCallId = GetStr(node, "ToolCallId", "toolCallId", "").Trim();
                        if (!string.IsNullOrEmpty(toolCallId))
                        {
                            int turn = GetInt(node, "Turn", "turn", -1);
                            int round = GetInt(node, "Round", "round", -1);
                            countedTimeoutLegacyKeys.Add((seatIdx, turn, round, toolCallId));
                        }
                    }
                    string codeKey = string.IsNullOrEmpty(errCode) ? "UnspecifiedError" : errCode;
                    acc.Errors[codeKey] = acc.Errors.GetValueOrDefault(codeKey) + 1;
                }
                callsBySeat[seatIdx] = acc;
                return Task.CompletedTask;
            }, ct);
        }

        string auditPath = Path.Combine(runDir, "action_audit.jsonl");
        if (IsSafeRegularFile(auditPath))
        {
            await StreamJsonlAsync(auditPath, line =>
            {
                JsonNode? node;
                try { node = JsonNode.Parse(line); } catch { return Task.CompletedTask; }
                if (node == null) return Task.CompletedTask;
                int seatIdx = GetInt(node, "EmpireIndex", "empireIndex", -1);
                if (seatIdx is < 0 or >= 10) return Task.CompletedTask;
                TouchSeat(seatIdx);
                if (GetBool(node, "IsTimeout", "isTimeout", false))
                {
                    string receiptId = GetStr(node, "ReceiptId", "receiptId", "").Trim();
                    string toolCallId = GetStr(node, "ToolCallId", "toolCallId", "").Trim();
                    int turn = GetInt(node, "Turn", "turn", -1);
                    int round = GetInt(node, "Round", "round", -1);

                    bool receiptDup = !string.IsNullOrEmpty(receiptId) && !countedTimeoutReceipts.Add(receiptId);
                    bool legacyDup = !string.IsNullOrEmpty(toolCallId) && !countedTimeoutLegacyKeys.Add((seatIdx, turn, round, toolCallId));
                    bool duplicate = receiptDup || legacyDup;

                    if (!duplicate)
                    {
                        var acc = callsBySeat[seatIdx];
                        acc.Timeouts++;
                        callsBySeat[seatIdx] = acc;
                    }
                }
                return Task.CompletedTask;
            }, ct);
        }

        string llmPath = Path.Combine(runDir, "llm_calls.jsonl");
        if (IsSafeRegularFile(llmPath))
        {
            await StreamJsonlAsync(llmPath, line =>
            {
                JsonNode? node;
                try { node = JsonNode.Parse(line); } catch { return Task.CompletedTask; }
                if (node == null) return Task.CompletedTask;
                int seatIdx = GetInt(node, "EmpireIndex", "empireIndex", -1);
                if (seatIdx is < 0 or >= 10) return Task.CompletedTask;
                TouchSeat(seatIdx);
                int retryCount = GetInt(node, "RetryCount", "retryCount", -1);
                int addRetries = retryCount >= 0 ? retryCount : Math.Max(0, GetInt(node, "Attempts", "attempts", 1) - 1);
                if (addRetries > 0)
                    retriesBySeat[seatIdx] = retriesBySeat.GetValueOrDefault(seatIdx) + addRetries;
                return Task.CompletedTask;
            }, ct);
        }

        await using var writer = new StreamWriter(output, Utf8NoBom, bufferSize: 16384, leaveOpen: true);
        await writer.WriteLineAsync("run_id,empire_index,model,tool_calls,succeeded,failed,error_codes,timeouts,retries");
        foreach (int seatIdx in seats)
        {
            string sKey = seatIdx.ToString(CultureInfo.InvariantCulture);
            string seatModel = seatModels.TryGetValue(sKey, out var sm) ? sm : string.Empty;
            callsBySeat.TryGetValue(seatIdx, out var acc);
            string errSummary = acc.Errors is { Count: > 0 }
                ? string.Join("; ", acc.Errors.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal)
                    .Select(kv => $"{kv.Key}:{kv.Value}"))
                : string.Empty;
            long retries = retriesBySeat.GetValueOrDefault(seatIdx);
            await writer.WriteLineAsync(string.Join(',',
                CsvEscape(safeRunId),
                Fmt(seatIdx),
                CsvEscape(seatModel),
                Fmt(acc.Calls),
                Fmt(acc.Succeeded),
                Fmt(acc.Failed),
                CsvEscape(errSummary),
                Fmt(acc.Timeouts),
                Fmt(retries)));
        }
        await writer.FlushAsync(ct);
    }
}
