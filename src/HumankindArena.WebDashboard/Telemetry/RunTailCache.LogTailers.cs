using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HumankindArena.WebDashboard;

public sealed partial class LiveTelemetryService
{
    private sealed partial class RunTailCache
    {
        private void RefreshManifest()
        {
            string p = Path.Combine(_runDir, "match_manifest.json");
            if (!IsSafeDirectory(_runDir) || !IsSafeRegularFile(p)) return;
            try
            {
                DateTime wt = File.GetLastWriteTimeUtc(p);
                if (_manifestNode == null || wt != _manifestMtime)
                {
                    _manifestNode = JsonNode.Parse(ReadAllTextShared(p));
                    _manifestMtime = wt;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                RecordTailError("manifest", ex);
            }
        }

        private const int TailChunkBytes = 65536;
        private const int MaxTailLineBytes = 4 * 1024 * 1024;

        private void TailFile(string path, ref long offset, Action onReset, Action<string> onLine)
        {
            if (!IsSafeRegularFile(path)) return;
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                long end = fs.Length;
                if (end < offset)
                {
                    offset = 0;
                    onReset();
                }
                if (end == offset) return;

                long pos = offset;
                fs.Seek(pos, SeekOrigin.Begin);
                byte[] block = new byte[TailChunkBytes];
                using var lineBuf = new MemoryStream(4096);
                bool skipLine = false;

                while (pos < end)
                {
                    int toRead = (int)Math.Min(block.Length, end - pos);
                    int read = fs.Read(block, 0, toRead);
                    if (read <= 0) break;

                    int begin = 0;
                    while (begin < read)
                    {
                        int stop = Array.IndexOf(block, (byte)'\n', begin, read - begin);
                        int amount = (stop < 0 ? read : stop) - begin;
                        if (!skipLine)
                        {
                            if (lineBuf.Length + amount > MaxTailLineBytes)
                                skipLine = true;
                            else if (amount > 0)
                                lineBuf.Write(block, begin, amount);
                        }
                        if (stop < 0) break;

                        if (!skipLine && lineBuf.Length > 0)
                        {
                            byte[] raw = lineBuf.GetBuffer();
                            int len = (int)lineBuf.Length;
                            if (len > 0 && raw[len - 1] == (byte)'\r')
                                len--;
                            int bom = (len >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF) ? 3 : 0;
                            if (len > bom)
                            {
                                string line = Encoding.UTF8.GetString(raw, bom, len - bom);
                                if (!string.IsNullOrWhiteSpace(line))
                                {
                                    try { onLine(line); }
                                    catch (Exception ex) { RecordTailError("tailLine", ex); }
                                }
                            }
                        }

                        offset = pos + stop + 1;
                        lineBuf.SetLength(0);
                        skipLine = false;
                        begin = stop + 1;
                    }
                    pos += read;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                RecordTailError("tailFile", ex);
            }
        }

        private void ResetTurnMetrics()
        {
            _turnHistory.Clear();
            _turnByNumber.Clear();
        }

        private void ProcessTurnMetricLine(string line)
        {
            var n = JsonNode.Parse(line);
            if (n == null) return;
            int turn = GetInt(n, "Turn", "turn", 0);
            if (turn <= 0) return;

            var entry = new TurnHistoryEntry
            {
                Turn = turn,
                TimestampUtc = GetStr(n, "TimestampUtc", "timestampUtc", ""),
                ElapsedSec = Math.Round(GetDouble(n, "TurnElapsedMs", "turnElapsedMs", 0) / 1000.0, 1),
                PromptTokens = GetLong(n, "TurnPromptTokens", "turnPromptTokens", 0),
                CompletionTokens = GetLong(n, "TurnCompletionTokens", "turnCompletionTokens", 0),
                ReasoningTokens = GetLong(n, "TurnReasoningTokens", "turnReasoningTokens", 0)
            };

            if (n["Empires"] is JsonArray arr)
            {
                foreach (var e in arr)
                {
                    if (e == null) continue;
                    if (ObservedValue.Count(e, "EmpireIndex") is not int idx) continue;
                    entry.Empires[idx] = new TurnEmpirePoint
                    {
                        EmpireIndex = idx,
                        EmpireName = GetStr(e, "EmpireName", "empireName", $"E{idx}"),
                        FactionName = GetStr(e, "CurrentFactionLocalizedName", "CurrentFactionName", ""),
                        Affinity = GetStr(e, "AffinityOrientation", "affinityOrientation", ""),
                        EraIndex = ObservedValue.Count(e, "EraIndex"),
                        EraStars = ObservedValue.Count(e, "EraStarsCount"),
                        Fame = ObservedValue.Number(e, "Fame"),
                        CityCount = ObservedValue.Count(e, "CityCount"),
                        TerritoryCount = GetInt(e, "TerritoryCount", "territoryCount", 0),
                        ArmyCount = GetInt(e, "ArmyCount", "armyCount", 0),
                        CombatStrength = ObservedValue.Number(e, "CombatStrength"),
                        MoneyStock = ObservedValue.Number(e, "MoneyStock"),
                        MoneyNet = ObservedValue.Number(e, "MoneyNet"),
                        InfluenceStock = ObservedValue.Number(e, "InfluenceStock"),
                        InfluenceNet = ObservedValue.Number(e, "InfluenceNet"),
                        ScienceNet = ObservedValue.Number(e, "ResearchNet"),
                        Stability = ObservedValue.Number(e, "Stability"),
                        ExploredTiles = GetInt(e, "ExploredTileCount", "exploredTileCount", 0)
                    };
                }
            }

            if (_turnByNumber.TryGetValue(turn, out var existing))
            {
                int idxInList = _turnHistory.IndexOf(existing);
                if (idxInList >= 0) _turnHistory[idxInList] = entry;
            }
            else
            {
                _turnHistory.Add(entry);
            }
            _turnByNumber[turn] = entry;
        }

        private void ResetLlmCalls()
        {
            _llmCallCount = 0;
            _llmSucceededCount = 0;
            _llmTotalElapsedMs = 0;
            _promptTokens = 0;
            _cachedTokens = 0;
            _completionTokens = 0;
            _reasoningTokens = 0;
            _recentLlmCalls.Clear();
        }

        private void ProcessLlmCallLine(string line)
        {
            var n = JsonNode.Parse(line);
            if (n == null) return;

            _llmCallCount++;
            bool ok = GetBool(n, "Succeeded", "succeeded", true);
            if (ok) _llmSucceededCount++;

            double elapsedMs = GetDouble(n, "TotalElapsedMs", "totalElapsedMs", 0);
            long pTok = GetLong(n, "PromptTokens", "promptTokens", 0);
            long cTok = GetLong(n, "CompletionTokens", "completionTokens", 0);
            long rTok = GetLong(n, "ReasoningTokens", "reasoningTokens", 0);
            long cacheTok = GetLong(n, "CachedTokens", "cachedTokens", 0);
            int turn = GetInt(n, "Turn", "turn", 0);
            int round = GetInt(n, "CallIndexWithinTurn", "callIndexWithinTurn", 0);
            int empIdx = GetInt(n, "EmpireIndex", "empireIndex", 0);
            int activeTools = GetInt(n, "ActiveToolCount", "activeToolCount", 0);

            _llmTotalElapsedMs += elapsedMs;
            _promptTokens += pTok;
            _cachedTokens += cacheTok;
            _completionTokens += cTok;
            _reasoningTokens += rTok;

            var act = GetOrCreateActivity(empIdx, turn);
            if (turn >= act.Turn)
            {
                if (turn > act.Turn) act.ResetForTurn(turn);
                if (round > act.Round) act.Round = round;
                act.ActiveToolCount = activeTools;
                act.LastLlmLatencyMs = elapsedMs;
            }

            _recentLlmCalls.AddFirst(new
            {
                seq = GetInt(n, "CallSequence", "callSequence", (int)_llmCallCount),
                timestampUtc = GetStr(n, "TimestampUtc", "timestampUtc", ""),
                turn,
                round,
                empireIndex = empIdx,
                factionName = GetStr(n, "FactionName", "factionName", ""),
                succeeded = ok,
                model = GetStr(n, "ServedModel", "RequestedModel", ""),
                promptTokens = pTok,
                cachedTokens = cacheTok,
                completionTokens = cTok,
                reasoningTokens = rTok,
                elapsedSec = Math.Round(elapsedMs / 1000.0, 1),
                activeToolCount = activeTools,
                commandCount = GetInt(n, "CommandCount", "commandCount", 0)
            });
            while (_recentLlmCalls.Count > 80)
                _recentLlmCalls.RemoveLast();
        }

        private void ResetToolCalls()
        {
            _toolCallCount = 0;
            _toolSucceededCount = 0;
            _toolFailedCount = 0;
            _gateRejections = 0;
            _toolSeqCounter = 0;
            _toolStats.Clear();
            _errorCounts.Clear();
            _recentToolCalls.Clear();
            _empireActivity.Clear();
        }

        private void ProcessToolCallLine(string line)
        {
            var n = JsonNode.Parse(line);
            if (n == null) return;

            _toolCallCount++;
            long seq = ++_toolSeqCounter;
            string toolName = GetStr(n, "ToolName", "toolName", "unknown");
            bool ok = GetBool(n, "Succeeded", "succeeded", false);
            string errCode = GetStr(n, "ErrorCode", "errorCode", "");
            bool isGate = GetBool(n, "IsEndTurnGate", "isEndTurnGate", false);
            double durMs = GetDouble(n, "DurationMs", "durationMs", 0);
            int turn = GetInt(n, "Turn", "turn", 0);
            int round = GetInt(n, "Round", "round", 0);
            int empIdx = GetInt(n, "EmpireIndex", "empireIndex", 0);
            string ts = GetStr(n, "TimestampUtc", "timestampUtc", "");
            string argsJson = GetStr(n, "ArgumentsJson", "argumentsJson", "");
            string diff = GetStr(n, "StateDiffSummary", "stateDiffSummary", "");

            if (ok) _toolSucceededCount++;
            else
            {
                _toolFailedCount++;
                if (isGate) _gateRejections++;
                string errKey = string.IsNullOrWhiteSpace(errCode) ? "UnspecifiedError" : errCode;
                _errorCounts[errKey] = _errorCounts.GetValueOrDefault(errKey) + 1;
            }

            if (!_toolStats.TryGetValue(toolName, out var stat))
                _toolStats[toolName] = stat = new ToolAggStat { ToolName = toolName };
            stat.Calls++;
            if (ok) stat.Succeeded++; else stat.Failed++;
            stat.TotalDurationMs += durMs;

            var act = GetOrCreateActivity(empIdx, turn);
            if (turn >= act.Turn)
            {
                if (turn > act.Turn) act.ResetForTurn(turn);
                if (round >= act.Round) act.Round = round;
                act.LastToolName = toolName;
                act.LastToolSucceeded = ok;
                act.LastToolAtUtc = ts;
                act.TurnToolCalls++;
                if (!ok) act.TurnFailedTools++;

                if (ok && string.Equals(toolName, "end_turn", StringComparison.OrdinalIgnoreCase))
                {
                    act.EndedTurn = true;
                    try
                    {
                        var argNode = JsonNode.Parse(argsJson);
                        string sum = argNode?["summary"]?.GetValue<string>() ?? "";
                        if (!string.IsNullOrWhiteSpace(sum))
                            act.EndTurnSummary = sum;
                    }
                    catch (System.Text.Json.JsonException ex)
                    {
                        RecordTailError("endTurnArgs", ex);
                    }
                }
            }

            _recentToolCalls.AddFirst(new ToolCallRecord
            {
                Seq = seq,
                TimestampUtc = ts,
                Turn = turn,
                Round = round,
                EmpireIndex = empIdx,
                ToolName = toolName,
                Succeeded = ok,
                ErrorCode = errCode,
                IsEndTurnGate = isGate,
                DurationMs = Math.Round(durMs, 1),
                RawArgsJson = argsJson,
                CompactArgs = argsJson.Length > 2200 ? argsJson[..2200] : argsJson,
                CompactDiff = diff.Length > 900 ? diff[..900] : diff
            });
            while (_recentToolCalls.Count > 180)
                _recentToolCalls.RemoveLast();
        }

        private void ResetFeedbacks()
        {
            _feedbacks.Clear();
            _totalFeedbackCount = 0;
        }

        private void ProcessFeedbackLine(string line)
        {
            var n = JsonNode.Parse(line);
            if (n == null) return;
            _totalFeedbackCount++;
            _feedbacks.AddLast(new
            {
                feedbackId = GetInt(n, "FeedbackId", "feedbackId", _totalFeedbackCount),
                timestampUtc = GetStr(n, "TimestampUtc", "timestampUtc", ""),
                turn = GetInt(n, "Turn", "turn", 0),
                round = GetInt(n, "RoundIndex", "roundIndex", 0),
                empireIndex = GetInt(n, "EmpireIndex", "empireIndex", 0),
                factionName = GetStr(n, "FactionName", "factionName", ""),
                type = GetStr(n, "Type", "type", ""),
                severity = GetStr(n, "Severity", "severity", "medium"),
                target = GetStr(n, "Target", "target", ""),
                issue = GetStr(n, "Issue", "issue", ""),
                suggestion = GetStr(n, "Suggestion", "suggestion", "")
            });
            while (_feedbacks.Count > MaxRetainedFeedbacks)
                _feedbacks.RemoveFirst();
        }

        private EmpireLiveActivity GetOrCreateActivity(int empIdx, int turn)
        {
            if (!_empireActivity.TryGetValue(empIdx, out var act))
            {
                act = new EmpireLiveActivity { Turn = turn };
                _empireActivity[empIdx] = act;
            }
            return act;
        }
    }
}
