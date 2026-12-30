using System.Text;
using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.OverlayHud;

public sealed partial class LiveArenaStateTracker
{
    private void RefreshActiveRunDirectory()
    {
        if ((DateTime.UtcNow - _lastRunScanUtc).TotalSeconds < 2.0 && !string.IsNullOrEmpty(_activeRunDir))
            return;

        _lastRunScanUtc = DateTime.UtcNow;
        if (!Directory.Exists(_runsRootDir))
            return;

        string? bestDir = null;
        DateTime bestStamp = DateTime.MinValue;
        bool bestIsRealMatch = false;

        foreach (string dir in Directory.EnumerateDirectories(_runsRootDir))
        {
            if (IsReparsePointPath(dir))
                continue;
            string manifest = Path.Combine(dir, "match_manifest.json");
            if (!File.Exists(manifest) || IsReparsePointPath(manifest))
                continue;

            string dirName = Path.GetFileName(dir);
            bool isRealMatch = !dirName.Contains("smoke_test", StringComparison.OrdinalIgnoreCase);

            DateTime stamp = File.GetLastWriteTimeUtc(manifest);
            string llmPath = Path.Combine(dir, "llm_calls.jsonl");
            if (File.Exists(llmPath) && !IsReparsePointPath(llmPath))
            {
                DateTime llmStamp = File.GetLastWriteTimeUtc(llmPath);
                if (llmStamp > stamp) stamp = llmStamp;
            }
            string actPath = Path.Combine(dir, "action_audit.jsonl");
            if (File.Exists(actPath) && !IsReparsePointPath(actPath))
            {
                DateTime actStamp = File.GetLastWriteTimeUtc(actPath);
                if (actStamp > stamp) stamp = actStamp;
            }

            if (bestDir == null ||
                (isRealMatch && !bestIsRealMatch) ||
                (isRealMatch == bestIsRealMatch && stamp > bestStamp))
            {
                bestDir = dir;
                bestStamp = stamp;
                bestIsRealMatch = isRealMatch;
            }
        }

        if (bestDir != null && !string.Equals(bestDir, _activeRunDir, StringComparison.OrdinalIgnoreCase))
        {
            lock (_historyLock)
            {
                _activeRunDir = bestDir;
                _lastManifestWriteUtc = DateTime.MinValue;
                _llmCallsOffset = 0;
                _actionAuditOffset = 0;
                _telegramsOffset = 0;
                _latestCallByEmpire.Clear();
                _lastEndTurnSubmittedTurn.Clear();
                _realFailureCountByEmpire.Clear();
                _allLlmCalls.Clear();
                _allAuditedActions.Clear();
                _allTelegrams.Clear();
                _allStreamOperations.Clear();
                _seenTelegramKeys.Clear();
                _seenTelegramKeyOrder.Clear();
                _runId = Path.GetFileName(bestDir);
                _modelName = string.Empty;
                _reasoningEffort = string.Empty;
                _maxTurns = DefaultMaxTurns;
                _observedTurn = -1;
                _turnStartedUtc = DateTimeOffset.UtcNow;
                _totalLlmCalls = 0;
                _totalPromptTokens = 0;
                _totalCompletionTokens = 0;
                _totalReasoningTokens = 0;
                _totalCommandsExecuted = 0;
                _tailedCommandsExecuted = 0;
                _tailedPromptTokens = 0;
                _tailedCompletionTokens = 0;
                _tailedReasoningTokens = 0;
                _tailedFromStart = true;
                _dataRevision++;
            }
        }
    }

    private static void TrimListToCap<T>(List<T> list, int cap)
    {
        if (list.Count > cap)
            list.RemoveRange(0, list.Count - cap);
    }

    private bool TrackTelegramKeyLocked(string key)
    {
        if (!_seenTelegramKeys.Add(key))
            return false;
        _seenTelegramKeyOrder.Enqueue(key);
        while (_seenTelegramKeys.Count > MaxRetainedTelegramKeys && _seenTelegramKeyOrder.Count > 0)
        {
            string oldest = _seenTelegramKeyOrder.Dequeue();
            _seenTelegramKeys.Remove(oldest);
        }
        return true;
    }

    private void ReadManifestIfUpdated()
    {
        string path = Path.Combine(_activeRunDir, "match_manifest.json");
        if (!File.Exists(path) || IsReparsePointPath(path)) return;

        DateTime writeUtc = File.GetLastWriteTimeUtc(path);
        if (writeUtc <= _lastManifestWriteUtc) return;

        try
        {
            string json = ReadAllTextShared(path);
            if (string.IsNullOrWhiteSpace(json)) return;

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            lock (_historyLock)
            {
                _runId = GetStringProp(root, "RunId") ?? _runId;
                _totalLlmCalls = Math.Max(_totalLlmCalls, GetLongProp(root, "TotalLlmCalls"));
                _totalPromptTokens = Math.Max(_totalPromptTokens, GetLongProp(root, "TotalPromptTokens"));
                _totalCompletionTokens = Math.Max(_totalCompletionTokens, GetLongProp(root, "TotalCompletionTokens"));
                _totalReasoningTokens = Math.Max(_totalReasoningTokens, GetLongProp(root, "TotalReasoningTokens"));
                _totalCommandsExecuted = Math.Max(_totalCommandsExecuted, GetLongProp(root, "TotalCommandsExecuted"));

                if (root.TryGetProperty("RedactedConfig", out var cfg) && cfg.ValueKind == JsonValueKind.Object)
                {
                    int mt = (int)GetLongProp(cfg, "MaxTurns");
                    if (mt > 0) _maxTurns = mt;

                    if (cfg.TryGetProperty("DefaultModelProfile", out var prof) && prof.ValueKind == JsonValueKind.Object)
                    {
                        string? m = GetStringProp(prof, "Model");
                        if (!string.IsNullOrWhiteSpace(m)) _modelName = m;
                        string? eff = GetStringProp(prof, "ReasoningEffort");
                        if (!string.IsNullOrWhiteSpace(eff)) _reasoningEffort = eff;
                    }
                }
            }

            _lastManifestWriteUtc = writeUtc;
        }
        catch (Exception ex)
        {
            // Manifest mid-write
            RecordTrackerError("manifest", ex);
        }
    }

    private void TailLlmCalls()
    {
        string path = Path.Combine(_activeRunDir, "llm_calls.jsonl");
        var lines = ReadNewLinesShared(path, ref _llmCallsOffset);
        if (lines.Count == 0) return;

        lock (_historyLock)
        {
            foreach (string line in lines)
            {
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var r = doc.RootElement;

                    var topicsList = new List<string>();
                    if (r.TryGetProperty("ConsultedTopics", out var topics) && topics.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var t in topics.EnumerateArray())
                        {
                            if (t.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(t.GetString()))
                                topicsList.Add(t.GetString()!);
                        }
                    }

                    var activeToolsList = new List<string>();
                    if (r.TryGetProperty("ActiveTools", out var atArr) && atArr.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var t in atArr.EnumerateArray())
                        {
                            if (t.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(t.GetString()))
                                activeToolsList.Add(t.GetString()!);
                        }
                    }

                    int excludedToolCount = 0;
                    if (r.TryGetProperty("ExcludedTools", out var exObj) && exObj.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var _ in exObj.EnumerateObject())
                            excludedToolCount++;
                    }

                    var entry = new LlmCallHistoryEntry
                    {
                        CallSequence = GetLongProp(r, "CallSequence"),
                        TimestampUtc = GetDateTimeOffsetProp(r, "TimestampUtc"),
                        Turn = (int)GetLongProp(r, "Turn"),
                        SubPhase = GetSubPhaseProp(r),
                        CallIndexWithinTurn = (int)GetLongProp(r, "CallIndexWithinTurn"),
                        EmpireIndex = (int)GetLongProp(r, "EmpireIndex"),
                        EmpireName = GetStringProp(r, "EmpireName") ?? string.Empty,
                        FactionName = GetStringProp(r, "FactionName") ?? string.Empty,
                        EraIndex = (int)GetLongProp(r, "EraIndex"),
                        Succeeded = GetBoolProp(r, "Succeeded"),
                        HttpStatusCode = (int)GetLongProp(r, "HttpStatusCode"),
                        ErrorMessage = GetStringProp(r, "ErrorMessage") ?? string.Empty,
                        RequestedModel = GetStringProp(r, "RequestedModel") ?? string.Empty,
                        ReasoningEffort = GetStringProp(r, "ReasoningEffort") ?? string.Empty,
                        PromptTokens = (int)GetLongProp(r, "PromptTokens"),
                        CompletionTokens = (int)GetLongProp(r, "CompletionTokens"),
                        ReasoningTokens = (int)GetLongProp(r, "ReasoningTokens"),
                        CachedTokens = (int)GetLongProp(r, "CachedTokens"),
                        TotalElapsedMs = GetDoubleProp(r, "TotalElapsedMs"),
                        ParseSucceeded = GetBoolProp(r, "ParseSucceeded"),
                        ParseError = GetStringProp(r, "ParseError") ?? string.Empty,
                        TurnSummary = GetStringProp(r, "TurnSummary") ?? string.Empty,
                        ConsultedTopics = topicsList,
                        CommandCount = (int)GetLongProp(r, "CommandCount"),
                        Layer1CharterTokens = (int)GetLongProp(r, "Layer1CharterTokens"),
                        Layer2StateAndFeedTokens = (int)GetLongProp(r, "Layer2StateAndFeedTokens"),
                        Layer3DiplomacyAndNotesTokens = (int)GetLongProp(r, "Layer3DiplomacyAndNotesTokens"),
                        Layer4MemoryAndActionsTokens = (int)GetLongProp(r, "Layer4MemoryAndActionsTokens"),
                        EstimatedBasePromptTokens = (int)GetLongProp(r, "EstimatedBasePromptTokens"),
                        ActiveToolCount = (int)GetLongProp(r, "ActiveToolCount"),
                        ActiveTools = activeToolsList,
                        ExcludedToolCount = excludedToolCount,
                        RelativePromptPath = GetStringProp(r, "RelativePromptPath") ?? string.Empty,
                        RelativeReasoningPath = GetStringProp(r, "RelativeReasoningPath") ?? string.Empty,
                        RelativeResponsePath = GetStringProp(r, "RelativeResponsePath") ?? string.Empty
                    };

                    if (!string.IsNullOrWhiteSpace(entry.RequestedModel) && string.IsNullOrWhiteSpace(_modelName))
                        _modelName = entry.RequestedModel;
                    if (!string.IsNullOrWhiteSpace(entry.ReasoningEffort) && string.IsNullOrWhiteSpace(_reasoningEffort))
                        _reasoningEffort = entry.ReasoningEffort;

                    if (entry.CallSequence > _totalLlmCalls)
                        _totalLlmCalls = entry.CallSequence;

                    if (_tailedFromStart)
                    {
                        _tailedPromptTokens += entry.PromptTokens;
                        _tailedCompletionTokens += entry.CompletionTokens;
                        _tailedReasoningTokens += entry.ReasoningTokens;
                        _totalPromptTokens = Math.Max(_totalPromptTokens, _tailedPromptTokens);
                        _totalCompletionTokens = Math.Max(_totalCompletionTokens, _tailedCompletionTokens);
                        _totalReasoningTokens = Math.Max(_totalReasoningTokens, _tailedReasoningTokens);
                    }

                    _allLlmCalls.Add(entry);
                    _latestCallByEmpire[entry.EmpireIndex] = entry;
                    _dataRevision++;
                }
                catch (Exception ex)
                {
                    // Skip malformed line
                    RecordTrackerError("llmCallsLine", ex);
                }
            }
            TrimListToCap(_allLlmCalls, MaxRetainedLlmCalls);
        }
    }

    private void TailActionAudit()
    {
        string path = Path.Combine(_activeRunDir, "action_audit.jsonl");
        var lines = ReadNewLinesShared(path, ref _actionAuditOffset);
        if (lines.Count == 0) return;

        lock (_historyLock)
        {
            foreach (string line in lines)
            {
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var r = doc.RootElement;

                    int turn = (int)GetLongProp(r, "Turn");
                    int subPhase = GetSubPhaseProp(r);
                    int empIdx = (int)GetLongProp(r, "EmpireIndex");
                    string actionId = GetStringProp(r, "ActionId") ?? string.Empty;
                    string actionType = GetStringProp(r, "ActionType") ?? string.Empty;
                    bool succeeded = GetBoolProp(r, "Succeeded");
                    string orderType = GetStringProp(r, "OrderType") ?? string.Empty;
                    string orderResponse = GetStringProp(r, "OrderResponse") ?? string.Empty;
                    double durationMs = GetDoubleProp(r, "DurationMs");
                    string message = GetStringProp(r, "Message") ?? string.Empty;
                    DateTimeOffset ts = GetDateTimeOffsetProp(r, "TimestampUtc");

                    var paramDict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    if (r.TryGetProperty("Parameters", out var pEl) && pEl.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var prop in pEl.EnumerateObject())
                        {
                            paramDict[prop.Name] = prop.Value.ValueKind == JsonValueKind.String
                                ? (prop.Value.GetString() ?? string.Empty)
                                : prop.Value.ToString();
                        }
                    }

                    var formatted = ActionSummaryFormatter.FormatAction(actionType, paramDict, succeeded, orderResponse, message);

                    var entry = new AuditedActionHistoryEntry
                    {
                        TimestampUtc = ts,
                        Turn = turn,
                        SubPhase = subPhase,
                        EmpireIndex = empIdx,
                        ActionId = actionId,
                        ActionType = actionType,
                        Parameters = paramDict,
                        Succeeded = succeeded,
                        OrderType = orderType,
                        OrderResponse = orderResponse,
                        DurationMs = durationMs,
                        Message = message,
                        Outcome = formatted.Outcome,
                        OutcomeLabel = formatted.OutcomeLabel,
                        FormattedDescription = formatted.Description,
                        CategoryTag = formatted.CategoryTag,
                        CategoryColor = formatted.CategoryColor
                    };

                    _allAuditedActions.Add(entry);
                    _tailedCommandsExecuted++;
                    _totalCommandsExecuted = Math.Max(_totalCommandsExecuted, _tailedCommandsExecuted);

                    if (actionType.Equals("end_turn", StringComparison.OrdinalIgnoreCase))
                    {
                        _lastEndTurnSubmittedTurn[empIdx] = Math.Max(_lastEndTurnSubmittedTurn.GetValueOrDefault(empIdx), turn);
                    }
                    else if (formatted.Outcome == ActionOutcomeKind.Failed)
                    {
                        _realFailureCountByEmpire[empIdx] = _realFailureCountByEmpire.GetValueOrDefault(empIdx) + 1;
                    }

                    if (actionType.Equals("send_diplomatic_telegram", StringComparison.OrdinalIgnoreCase))
                    {
                        string subj = paramDict.GetValueOrDefault("subject", string.Empty);
                        string body = paramDict.GetValueOrDefault("message", string.Empty);
                        TrackTelegramKeyLocked($"{turn}|{empIdx}|{subj}|{body}");
                    }

                    if (!ActionSummaryFormatter.ShouldHideFromStream(actionType))
                    {
                        _allStreamOperations.Add(new OperationFeedItem
                        {
                            TimestampUtc = ts,
                            Turn = turn,
                            EmpireIndex = empIdx,
                            ActionType = actionType,
                            CategoryTag = formatted.CategoryTag,
                            CategoryColor = formatted.CategoryColor,
                            Description = formatted.Description,
                            Outcome = formatted.Outcome,
                            OutcomeLabel = formatted.OutcomeLabel
                        });
                    }

                    _dataRevision++;
                }
                catch (Exception ex)
                {
                    // Skip malformed line
                    RecordTrackerError("actionAuditLine", ex);
                }
            }
            TrimListToCap(_allAuditedActions, MaxRetainedAuditedActions);
            TrimListToCap(_allStreamOperations, MaxRetainedStreamOperations);
        }
    }

    private void TailTelegrams()
    {
        string path = Path.Combine(_activeRunDir, "diplomacy_telegrams.jsonl");
        var lines = ReadNewLinesShared(path, ref _telegramsOffset);
        if (lines.Count == 0) return;

        lock (_historyLock)
        {
            foreach (string line in lines)
            {
                try
                {
                    var tg = JsonSerializer.Deserialize<DiplomaticTelegramDto>(line, JsonOpts);
                    if (tg == null) continue;

                    _allTelegrams.Add(tg);

                    string dedupKey = $"{tg.Turn}|{tg.SenderEmpireIndex}|{tg.Subject}|{tg.Message}";
                    if (TrackTelegramKeyLocked(dedupKey))
                    {
                        var formatted = ActionSummaryFormatter.FormatTelegram(tg);
                        _allStreamOperations.Add(new OperationFeedItem
                        {
                            TimestampUtc = tg.CreatedAtUtc,
                            Turn = tg.Turn,
                            EmpireIndex = tg.SenderEmpireIndex,
                            ActionType = "send_diplomatic_telegram",
                            CategoryTag = formatted.CategoryTag,
                            CategoryColor = formatted.CategoryColor,
                            Description = formatted.Description,
                            Outcome = formatted.Outcome,
                            OutcomeLabel = formatted.OutcomeLabel
                        });
                    }
                    _dataRevision++;
                }
                catch (Exception ex)
                {
                    // Skip malformed line
                    RecordTrackerError("telegramLine", ex);
                }
            }
            TrimListToCap(_allTelegrams, MaxRetainedTelegrams);
            TrimListToCap(_allStreamOperations, MaxRetainedStreamOperations);
        }
    }

    private static int _securityCheckErrorCount;
    private static string? _lastSecurityCheckError;
    public static int SecurityCheckErrorCount => Volatile.Read(ref _securityCheckErrorCount);
    public static string? LastSecurityCheckError => Volatile.Read(ref _lastSecurityCheckError);

    internal static bool IsReparsePointPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return true;
        try
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception ex)
        {
            Interlocked.Increment(ref _securityCheckErrorCount);
            Volatile.Write(ref _lastSecurityCheckError, ex.GetType().Name);
            return true;
        }
    }

    private static string ReadAllTextShared(string path)
    {
        if (IsReparsePointPath(path)) return string.Empty;
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var sr = new StreamReader(fs, Encoding.UTF8);
        return sr.ReadToEnd();
    }

    internal List<string> ReadNewLinesShared(string path, ref long offset, int maxChunkBytes = 4 * 1024 * 1024)
    {
        var lines = new List<string>();
        if (!File.Exists(path) || IsReparsePointPath(path)) return lines;
        int chunkLimit = Math.Max(64, maxChunkBytes);

        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long length = fs.Length;
            if (length < offset)
                offset = 0;
            if (length == offset)
                return lines;

            // Only skip head if file exceeds 16 MB (a full 150-turn match is typically < 2 MB)
            if (offset == 0 && length > 16L * 1024 * 1024)
            {
                fs.Seek(length - 2L * 1024 * 1024, SeekOrigin.Begin);
                int b;
                while ((b = fs.ReadByte()) != -1 && b != '\n') { }
                offset = fs.Position;
                if (path.EndsWith("llm_calls.jsonl", StringComparison.OrdinalIgnoreCase))
                    _tailedFromStart = false;
            }

            for (int pass = 0; pass < 4 && offset < length; pass++)
            {
                fs.Seek(offset, SeekOrigin.Begin);
                int toRead = (int)Math.Min(length - offset, chunkLimit);
                byte[] buf = new byte[toRead];
                int actuallyRead = fs.Read(buf, 0, toRead);
                if (actuallyRead <= 0) break;

                int lastNewline = Array.LastIndexOf(buf, (byte)'\n', actuallyRead - 1);
                if (lastNewline < 0)
                {
                    // Partial short line still being written: retain offset until newline arrives.
                    if (actuallyRead < chunkLimit)
                        break;

                    // Single JSONL line exceeds chunkLimit: skip forward to its terminating '\n'
                    // so incremental tailing never stalls permanently.
                    byte[] skipBuf = new byte[65536];
                    long scanPos = offset + actuallyRead;
                    bool foundEnd = false;
                    while (scanPos < length)
                    {
                        int n = fs.Read(skipBuf, 0, (int)Math.Min(skipBuf.Length, length - scanPos));
                        if (n <= 0) break;
                        int nl = Array.IndexOf(skipBuf, (byte)'\n', 0, n);
                        if (nl >= 0)
                        {
                            offset = scanPos + nl + 1;
                            foundEnd = true;
                            break;
                        }
                        scanPos += n;
                    }
                    if (!foundEnd)
                        break;
                    continue;
                }

                string chunk = Encoding.UTF8.GetString(buf, 0, lastNewline + 1);
                offset += lastNewline + 1;

                foreach (string raw in chunk.Split('\n'))
                {
                    string trimmed = raw.Trim();
                    if (!string.IsNullOrEmpty(trimmed))
                        lines.Add(trimmed);
                }
                break;
            }
        }
        catch (Exception ex)
        {
            // Transient file share issue
            RecordTrackerError("readNewLines", ex);
        }

        return lines;
    }

    private static string? GetStringProp(JsonElement el, string name)
    {
        return el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }

    internal static int GetSubPhaseProp(JsonElement el)
    {
        if (el.TryGetProperty("SubPhaseIndex", out var v))
            return v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long idx) ? (int)idx : 0;
        return (int)GetLongProp(el, "SubPhase");
    }

    private static long GetLongProp(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var v)) return 0;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long l)) return l;
        return 0;
    }

    private static double GetDoubleProp(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var v)) return 0;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d)) return d;
        return 0;
    }

    private static bool GetBoolProp(JsonElement el, string name)
    {
        return el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
    }

    private static DateTimeOffset GetDateTimeOffsetProp(JsonElement el, string name)
    {
        if (el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(v.GetString(), out var dt))
            return dt;
        return DateTimeOffset.UtcNow;
    }
}
