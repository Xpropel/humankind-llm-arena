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
        private readonly string _runId;
        private readonly string _runDir;
        private readonly object _sync = new();

        private JsonNode? _manifestNode;
        private DateTime _manifestMtime = DateTime.MinValue;

        private string? _cachedMapJson;
        private DateTime _mapMtime = DateTime.MinValue;

        private JsonNode? _diskGodFallback;
        private string _diskGodFallbackPath = "";

        private long _turnMetricsOffset;
        private long _llmCallsOffset;
        private long _toolCallsOffset;
        private long _telegramsOffset;
        private long _feedbackOffset;
        private long _toolSeqCounter;

        private readonly List<TurnHistoryEntry> _turnHistory = new();
        private readonly Dictionary<int, TurnHistoryEntry> _turnByNumber = new();

        private long _llmCallCount;
        private long _llmSucceededCount;
        private double _llmTotalElapsedMs;
        private long _promptTokens;
        private long _cachedTokens;
        private long _completionTokens;
        private long _reasoningTokens;
        private readonly LinkedList<object> _recentLlmCalls = new();

        private long _toolCallCount;
        private long _toolSucceededCount;
        private long _toolFailedCount;
        private long _gateRejections;
        private readonly Dictionary<string, ToolAggStat> _toolStats = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _errorCounts = new(StringComparer.OrdinalIgnoreCase);
        private readonly LinkedList<ToolCallRecord> _recentToolCalls = new();

        private const int MaxRetainedTelegrams = 500;
        private const int MaxRetainedFeedbacks = 500;

        private readonly Dictionary<int, EmpireLiveActivity> _empireActivity = new();
        private readonly LinkedList<object> _telegrams = new();
        private readonly LinkedList<object> _feedbacks = new();
        private int _totalTelegramCount;
        private int _totalFeedbackCount;

        // Memoized caches to eliminate repeated JsonNode traversal & 180x JSON parses on every 3s poll!
        private JsonNode? _cachedWorldGodRef;
        private object? _cachedWorldEntities;
        private Dictionary<string, (int Col, int Row, int Empire)> _cachedSettlementCoords = new(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, (int Col, int Row, int Empire)> _cachedArmyCoords = new(StringComparer.OrdinalIgnoreCase);
        private Dictionary<int, (int Col, int Row)> _cachedCapitalCoords = new();
        private Dictionary<int, string> _cachedEmpirePrimaryColors = new();
        private int? _cachedEndGameEraLimit;

        private long _cachedEnrichedToolSeq = -1;
        private JsonNode? _cachedEnrichedGodRef;
        private List<object>? _cachedEnrichedToolCallsFull;
        private List<object>? _cachedEnrichedToolCallsLite;
        private int _tailErrorCount;
        private string? _lastTailError;

        private void RecordTailError(string site, Exception ex)
        {
            Interlocked.Increment(ref _tailErrorCount);
            Volatile.Write(ref _lastTailError, $"{site}:{ex.GetType().Name}");
        }

        public RunTailCache(string runId, string runDir)
        {
            _runId = runId;
            _runDir = runDir;
        }

        public string? GetCachedWorldMapJson()
        {
            string mapsDir = Path.Combine(_runDir, "maps");
            string godDir = Path.Combine(mapsDir, "god_view");
            string mapPath = Path.Combine(godDir, "god_world_map_latest.json");
            if (!IsSafeDirectory(_runDir) || !IsSafeDirectory(mapsDir) ||
                !IsSafeDirectory(godDir) || !IsSafeRegularFile(mapPath))
                return null;

            lock (_sync)
            {
                try
                {
                    if (!IsSafeRegularFile(mapPath)) return null;
                    DateTime wt = File.GetLastWriteTimeUtc(mapPath);
                    if (_cachedMapJson == null || wt != _mapMtime)
                    {
                        _cachedMapJson = ReadAllTextShared(mapPath);
                        _mapMtime = wt;
                    }
                    return _cachedMapJson;
                }
                catch (Exception ex)
                {
                    RecordTailError("map", ex);
                    return _cachedMapJson;
                }
            }
        }

        public void RefreshFromDisk()
        {
            lock (_sync)
            {
                RefreshManifest();
                RefreshTelegramScope();
                TailFile(Path.Combine(_runDir, "turn_metrics.jsonl"), ref _turnMetricsOffset, ResetTurnMetrics, ProcessTurnMetricLine);
                TailFile(Path.Combine(_runDir, "llm_calls.jsonl"), ref _llmCallsOffset, ResetLlmCalls, ProcessLlmCallLine);
                TailFile(Path.Combine(_runDir, "tool_calls.jsonl"), ref _toolCallsOffset, ResetToolCalls, ProcessToolCallLine);
                if (_telegramScope!=null)
                    TailFile(Path.Combine(_runDir, "diplomacy_telegrams.jsonl"), ref _telegramsOffset, ResetTelegramRows, ProcessTelegramLine);
                TailFile(Path.Combine(_runDir, "bridge_feedback.jsonl"), ref _feedbackOffset, ResetFeedbacks, ProcessFeedbackLine);
            }
        }

        public object GetTelegramsResponse()
        {
            lock (_sync)
            {
                return new
                {
                    runId = _runId,
                    telegramScope = _telegramScope,
                    totalCount = _totalTelegramCount,
                    telegrams = _telegrams.AsEnumerable().Reverse().ToList()
                };
            }
        }

        public object GetFeedbacksResponse()
        {
            lock (_sync)
            {
                return new
                {
                    runId = _runId,
                    totalCount = _totalFeedbackCount,
                    feedbacks = _feedbacks.AsEnumerable().Reverse().ToList()
                };
            }
        }

        public object GetTurnHistoryResponse()
        {
            lock (_sync)
            {
                return new
                {
                    runId = _runId,
                    totalCount = _turnHistory.Count,
                    turnHistory = _turnHistory.ToList()
                };
            }
        }

        public object BuildSnapshotResponse(
            JsonNode? liveOv,
            JsonNode? liveGod,
            bool bridgeReachable,
            Func<JsonNode?, JsonNode?, int, string, int> resolveEffectiveMaxTurns,
            bool lite = false)
        {
            lock (_sync)
            {
                string status = _manifestNode?["Status"]?.GetValue<string>() ?? "Running";
                int manifestTurn = _manifestNode?["LastRecordedTurn"]?.GetValue<int>() ?? (_turnHistory.Count > 0 ? _turnHistory[^1].Turn : 1);

                bool useLiveBridge = bridgeReachable &&
                                     SameObservation(liveOv) &&
                                     string.Equals(status, "Running", StringComparison.OrdinalIgnoreCase);

                int liveTurn = manifestTurn;
                bool isInGame = false;
                string endGameStatus = "NotEnded";

                if (useLiveBridge && liveOv != null)
                {
                    int ovTurn = GetInt(liveOv, "Turn", "turn", manifestTurn);
                    isInGame = GetBool(liveOv, "IsInGame", "isInGame", false);
                    endGameStatus = GetStr(liveOv, "EndGameStatus", "endGameStatus", "NotEnded");
                    if (isInGame && ovTurn >= manifestTurn)
                        liveTurn = ovTurn;
                }

                foreach (var kv in _empireActivity.Values)
                {
                    if (kv.Turn > liveTurn)
                        liveTurn = kv.Turn;
                }

                int maxTurns = resolveEffectiveMaxTurns(_manifestNode, useLiveBridge ? liveOv : null, liveTurn, status);

                var godSource = useLiveBridge ? liveGod : GetDiskGodFallback();
                if (!SameObservation(godSource?["Overview"])) godSource=null;
                if (_cachedWorldEntities == null || !ReferenceEquals(godSource, _cachedWorldGodRef))
                {
                    _cachedWorldEntities = BuildWorldEntities(
                        godSource,
                        out _cachedSettlementCoords,
                        out _cachedArmyCoords,
                        out _cachedCapitalCoords,
                        out _cachedEmpirePrimaryColors,
                        out _cachedEndGameEraLimit);
                    _cachedWorldGodRef = godSource;
                }
                var worldEntities = _cachedWorldEntities;
                var empires = BuildMergedEmpires(useLiveBridge ? liveOv : null, liveTurn, _cachedEmpirePrimaryColors);

                // Memoize coordinate enrichment so unchanged polls don't re-parse 180 tool arg JSONs every 3s!
                if (_cachedEnrichedToolCallsFull == null ||
                    _cachedEnrichedToolSeq != _toolSeqCounter ||
                    !ReferenceEquals(godSource, _cachedEnrichedGodRef))
                {
                    _cachedEnrichedToolCallsFull = _recentToolCalls
                        .Select(tc => EnrichToolCallWithCoordinates(tc, _cachedSettlementCoords, _cachedArmyCoords, _cachedCapitalCoords))
                        .ToList();
                    _cachedEnrichedToolCallsLite = _cachedEnrichedToolCallsFull.Count > 80
                        ? _cachedEnrichedToolCallsFull.Take(80).ToList()
                        : _cachedEnrichedToolCallsFull;
                    _cachedEnrichedToolSeq = _toolSeqCounter;
                    _cachedEnrichedGodRef = godSource;
                }
                var enrichedToolCalls = lite ? _cachedEnrichedToolCallsLite! : _cachedEnrichedToolCallsFull!;

                double avgTurnSec = _turnHistory.Count > 0 ? _turnHistory.Average(t => t.ElapsedSec) : 0;
                double lastTurnSec = _turnHistory.Count > 0 ? _turnHistory[^1].ElapsedSec : 0;
                int remainingTurns = Math.Max(0, maxTurns - liveTurn);
                var recentTurns = _turnHistory.TakeLast(6).Where(t => t.ElapsedSec > 1).ToList();
                double paceSec = recentTurns.Count > 0 ? recentTurns.Average(t => t.ElapsedSec) : avgTurnSec;
                double etaMinutes = paceSec > 0 ? (remainingTurns * paceSec) / 60.0 : 0;

                double cacheHitRate = _promptTokens > 0 ? (_cachedTokens * 100.0 / _promptTokens) : 0;
                double toolSuccessRate = _toolCallCount > 0 ? (_toolSucceededCount * 100.0 / _toolCallCount) : 100.0;
                double avgLlmMs = _llmCallCount > 0 ? (_llmTotalElapsedMs / _llmCallCount) : 0;

                var topTools = _toolStats.Values
                    .OrderByDescending(x => x.Calls)
                    .Take(24)
                    .Select(x => new
                    {
                        toolName = x.ToolName,
                        calls = x.Calls,
                        succeeded = x.Succeeded,
                        failed = x.Failed,
                        successRate = x.Calls > 0 ? Math.Round(x.Succeeded * 100.0 / x.Calls, 1) : 100.0,
                        avgDurationMs = x.Calls > 0 ? Math.Round(x.TotalDurationMs / x.Calls, 1) : 0
                    })
                    .ToList();

                var topErrors = _errorCounts
                    .OrderByDescending(kv => kv.Value)
                    .Take(16)
                    .Select(kv => new { errorCode = kv.Key, count = kv.Value })
                    .ToList();

                int? worldSeed = useLiveBridge && liveOv != null ? GetIntNullable(liveOv, "WorldSeed", "worldSeed") : GetJsonIntNullable(_manifestNode?["WorldSeed"]);
                int? worldWidth = useLiveBridge && liveOv != null ? GetIntNullable(liveOv, "WorldWidth", "worldWidth") : GetJsonIntNullable(_manifestNode?["WorldWidth"]);
                int? worldHeight = useLiveBridge && liveOv != null ? GetIntNullable(liveOv, "WorldHeight", "worldHeight") : GetJsonIntNullable(_manifestNode?["WorldHeight"]);
                bool? worldWrap = useLiveBridge && liveOv != null ? GetBoolNullable(liveOv, "WorldWrap", "worldWrap") : GetJsonBoolNullable(_manifestNode?["WorldWrap"]);
                bool geometryUnknown = !(worldWidth is > 0 && worldHeight is > 0 && worldWrap.HasValue);

                return new
                {
                    runId = _runId,
                    telegramScope = _telegramScope,
                    lite,
                    serverTimeUtc = DateTimeOffset.UtcNow,
                    bridgeReachable,
                    isInGame,
                    endGameStatus,
                    liveTurn,
                    maxTurns,
                    endGameEraLimit = _cachedEndGameEraLimit,
                    empireCount = empires.Count,
                    status,
                    cacheErrorCount = Volatile.Read(ref _tailErrorCount),
                    lastCacheError = Volatile.Read(ref _lastTailError),
                    manifest = new
                    {
                        startedAtUtc = _manifestNode?["StartedAtUtc"]?.GetValue<string>() ?? "",
                        endedAtUtc = _manifestNode?["EndedAtUtc"]?.GetValue<string>() ?? "",
                        completionReason = _manifestNode?["CompletionReason"]?.GetValue<string>() ?? "",
                        worldSeed,
                        worldWidth,
                        worldHeight,
                        worldWrap,
                        geometryUnknown,
                        provider = _manifestNode?["RedactedConfig"]?["DefaultModelProfile"]?["ProviderName"]?.GetValue<string>() ?? "",
                        model = _manifestNode?["RedactedConfig"]?["DefaultModelProfile"]?["Model"]?.GetValue<string>() ?? "",
                        reasoningEffort = _manifestNode?["RedactedConfig"]?["DefaultModelProfile"]?["ReasoningEffort"]?.GetValue<string>() ?? ""
                    },
                    kpis = new
                    {
                        totalTurnsCompleted = _turnHistory.Count,
                        totalLlmCalls = _llmCallCount,
                        llmSucceededCalls = _llmSucceededCount,
                        avgLlmLatencySec = Math.Round(avgLlmMs / 1000.0, 2),
                        totalPromptTokens = _promptTokens,
                        totalCachedTokens = _cachedTokens,
                        cacheHitRatePct = Math.Round(cacheHitRate, 1),
                        totalCompletionTokens = _completionTokens,
                        totalReasoningTokens = _reasoningTokens,
                        totalToolCalls = _toolCallCount,
                        succeededToolCalls = _toolSucceededCount,
                        failedToolCalls = _toolFailedCount,
                        toolSuccessRatePct = Math.Round(toolSuccessRate, 1),
                        totalGateRejections = _gateRejections,
                        totalTelegrams = _totalTelegramCount,
                        totalFeedbacks = _totalFeedbackCount,
                        avgTurnSeconds = Math.Round(avgTurnSec, 1),
                        lastTurnSeconds = Math.Round(lastTurnSec, 1),
                        recentPaceSeconds = Math.Round(paceSec, 1),
                        etaMinutes = Math.Round(etaMinutes, 1)
                    },
                    empires,
                    worldEntities,
                    turnHistory = lite ? (object)Array.Empty<object>() : _turnHistory,
                    toolLeaderboard = topTools,
                    errorBreakdown = topErrors,
                    recentToolCalls = enrichedToolCalls,
                    recentLlmCalls = lite ? (object)Array.Empty<object>() : _recentLlmCalls.ToList(),
                    telegrams = lite ? (object)Array.Empty<object>() : _telegrams.AsEnumerable().Reverse().ToList(),
                    feedbacks = lite ? (object)Array.Empty<object>() : _feedbacks.AsEnumerable().Reverse().ToList()
                };
            }
        }

        private JsonNode? GetDiskGodFallback()
        {
            string turnsDir = Path.Combine(_runDir, "turns");
            if (!IsSafeDirectory(_runDir) || !IsSafeDirectory(turnsDir)) return null;

            var candidateTurnDirs = new DirectoryInfo(turnsDir)
                .GetDirectories("turn_*")
                .Where(d => (d.Attributes & FileAttributes.ReparsePoint) == 0)
                .OrderByDescending(d => ParseTurnDirNumber(d.Name))
                .ThenByDescending(d => d.Name, StringComparer.OrdinalIgnoreCase);

            foreach (var turnDir in candidateTurnDirs)
            {
                string gzPath = Path.Combine(turnDir.FullName, "god_view_summary.json.gz");
                if (!IsSafeRegularFile(gzPath)) continue;

                if (_diskGodFallback != null && string.Equals(_diskGodFallbackPath, gzPath, StringComparison.OrdinalIgnoreCase))
                    return _diskGodFallback;

                try
                {
                    var parsed = JsonNode.Parse(ReadGzipTextShared(gzPath, MaxGzipSummaryBytes));
                    if (parsed != null)
                    {
                        _diskGodFallback = parsed;
                        _diskGodFallbackPath = gzPath;
                        return _diskGodFallback;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
                {
                    RecordTailError("diskGodFallback", ex);
                }
            }

            return _diskGodFallback;
        }

        private List<object> BuildMergedEmpires(JsonNode? liveOv, int liveTurn, Dictionary<int, string> empirePrimaryColors)
        {
            JsonArray? empArray = null;
            if (liveOv != null)
            {
                empArray = liveOv["MajorEmpires"] as JsonArray ?? liveOv["majorEmpires"] as JsonArray;
            }

            if (empArray == null || empArray.Count == 0)
            {
                empArray = _manifestNode?["FinalStandings"] as JsonArray;
                if (empArray==null || empArray.Count==0)
                    empArray=_manifestNode?["LatestStandings"] as JsonArray;
            }

            TurnHistoryEntry? prevTurnEntry = null;
            if (_turnHistory.Count >= 2)
                prevTurnEntry = _turnHistory[^2];
            else if (_turnHistory.Count == 1)
                prevTurnEntry = _turnHistory[0];

            var list = new List<EmpireCardDto>();
            if (empArray != null && empArray.Count > 0)
            {
                foreach (var item in empArray)
                {
                    if (item == null) continue;
                    if (ObservedValue.Count(item, "EmpireIndex") is not int idx) continue;
                    double? fame = ObservedValue.Number(item, "Fame");
                    double? prevFame = null;
                    if (prevTurnEntry?.Turn == liveTurn - 1 && prevTurnEntry.Empires.TryGetValue(idx, out var pEmp))
                        prevFame = pEmp.Fame;

                    _empireActivity.TryGetValue(idx, out var act);
                    bool actIsCurrent = act != null && act.Turn == liveTurn;
                    empirePrimaryColors.TryGetValue(idx, out string? primaryColor);

                    list.Add(new EmpireCardDto
                    {
                        EmpireIndex = idx,
                        EmpireName = GetStr(item, "EmpireName", "empireName", $"Empire #{idx}"),
                        PersonaName = GetStr(item, "PersonaName", "personaName", $"Leader #{idx}"),
                        PrimaryColor = primaryColor ?? "",
                        IsAlive = GetBool(item, "IsAlive", "isAlive", true),
                        IsInBattle = GetBool(item, "IsInBattle", "isInBattle", false),
                        EraIndex = ObservedValue.Count(item, "EraIndex"),
                        CurrentFactionName = GetStr(item, "CurrentFactionName", "currentFactionName", ""),
                        CurrentFactionLocalizedName = GetStr(item, "CurrentFactionLocalizedName", "currentFactionLocalizedName", ""),
                        AffinityOrientation = GetStr(item, "AffinityOrientation", "affinityOrientation", ""),
                        Fame = fame,
                        FameDelta = fame - prevFame,
                        FameRank = ObservedValue.Count(item, "FameRank"),
                        EraStarsCount = ObservedValue.Count(item, "EraStarsCount"),
                        EraStarsRequired = ObservedValue.Count(item, "EraStarsRequired"),
                        CityCount = ObservedValue.Count(item, "CityCount"),
                        CityCap = ObservedValue.Count(item, "CityCap"),
                        TerritoryCount = GetInt(item, "TerritoryCount", "territoryCount", 0),
                        ArmyCount = GetInt(item, "ArmyCount", "armyCount", 0),
                        CombatStrength = ObservedValue.Number(item, "CombatStrength"),
                        MoneyStock = ObservedValue.Number(item, "MoneyStock"),
                        MoneyNet = ObservedValue.Number(item, "MoneyNet"),
                        InfluenceStock = ObservedValue.Number(item, "InfluenceStock"),
                        InfluenceNet = ObservedValue.Number(item, "InfluenceNet"),
                        ResearchNet = ObservedValue.Number(item, "ResearchNet"),
                        Stability = ObservedValue.Number(item, "Stability"),
                        ExploredTileCount = GetInt(item, "ExploredTileCount", "exploredTileCount", 0),
                        VisibleTileCount = GetInt(item, "VisibleTileCount", "visibleTileCount", 0),
                        Activity = new
                        {
                            turn = act?.Turn ?? liveTurn,
                            round = actIsCurrent ? act!.Round : 0,
                            lastToolName = actIsCurrent ? act!.LastToolName : "",
                            lastToolSucceeded = act?.LastToolSucceeded,
                            lastToolAtUtc = act?.LastToolAtUtc ?? "",
                            endedTurn = actIsCurrent && act!.EndedTurn,
                            endTurnSummary = act?.EndTurnSummary ?? "",
                            activeToolCount = act?.ActiveToolCount ?? 0,
                            lastLlmLatencySec = Math.Round((act?.LastLlmLatencyMs ?? 0) / 1000.0, 1),
                            turnToolCalls = actIsCurrent ? act!.TurnToolCalls : 0,
                            turnFailedTools = actIsCurrent ? act!.TurnFailedTools : 0
                        }
                    });
                }
            }

            return list
                .OrderByDescending(e => e.Fame)
                .ThenBy(e => e.FameRank.HasValue ? 0 : 1)
                .ThenBy(e => e.FameRank)
                .ThenBy(e => e.EmpireIndex)
                .Cast<object>()
                .ToList();
        }
    }
}
