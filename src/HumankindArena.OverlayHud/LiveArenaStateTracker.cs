using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using HumankindArena.Contracts;

namespace HumankindArena.OverlayHud;

/// <summary>
/// Polls the live HUMANKIND HTTP Bridge and incrementally tails the active Orchestrator
/// run's full JSONL history (using FileShare.ReadWrite) so both the top-left overview
/// and the clickable Empire Inspector Drawer stay live and responsive with zero file locking.
/// </summary>
public sealed partial class LiveArenaStateTracker : IDisposable
{
    private readonly string _bridgeBaseUrl;
    private readonly string _runsRootDir;
    private readonly HttpClient _http;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _pollLoop;
    private readonly object _historyLock = new();

    internal const int DefaultMaxTurns = 150;
    internal const int MaxRetainedLlmCalls = 4000;
    internal const int MaxRetainedAuditedActions = 8000;
    internal const int MaxRetainedTelegrams = 2000;
    internal const int MaxRetainedStreamOperations = 4000;
    internal const int MaxRetainedTelegramKeys = 4000;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly JsonSerializerOptions SpectatorUpdateJsonOpts = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private volatile OverlaySnapshot _latestSnapshot = new();

    // Run directory incremental tailing state
    private string _activeRunDir = string.Empty;
    private DateTime _lastRunScanUtc = DateTime.MinValue;
    private DateTime _lastManifestWriteUtc = DateTime.MinValue;

    private long _llmCallsOffset;
    private long _actionAuditOffset;
    private long _telegramsOffset;

    // Parsed telemetry caches
    private string _runId = string.Empty;
    private string _modelName = string.Empty;
    private string _reasoningEffort = string.Empty;
    private int _maxTurns = DefaultMaxTurns;
    private long _totalLlmCalls;
    private long _totalPromptTokens;
    private long _totalCompletionTokens;
    private long _totalReasoningTokens;
    private long _totalCommandsExecuted;
    private long _tailedCommandsExecuted;

    private long _tailedPromptTokens;
    private long _tailedCompletionTokens;
    private long _tailedReasoningTokens;
    private bool _tailedFromStart = true;
    private long _dataRevision;

    private int _observedTurn = -1;
    private DateTimeOffset _turnStartedUtc = DateTimeOffset.UtcNow;

    private readonly Dictionary<int, LlmCallHistoryEntry> _latestCallByEmpire = new();
    private readonly Dictionary<int, int> _lastEndTurnSubmittedTurn = new();
    private readonly Dictionary<int, int> _realFailureCountByEmpire = new();
    private readonly List<LlmCallHistoryEntry> _allLlmCalls = new();
    private readonly List<AuditedActionHistoryEntry> _allAuditedActions = new();
    private readonly List<DiplomaticTelegramDto> _allTelegrams = new();
    private readonly List<OperationFeedItem> _allStreamOperations = new();
    private readonly HashSet<string> _seenTelegramKeys = new();
    private readonly Queue<string> _seenTelegramKeyOrder = new();

    public string BridgeBaseUrl => _bridgeBaseUrl;
    public HttpClient HttpClient => _http;

    internal static string ValidateLoopbackBridgeUrl(string bridgeBaseUrl)
    {
        if (string.IsNullOrWhiteSpace(bridgeBaseUrl))
            throw new ArgumentException("BridgeBaseUrl must be a loopback HTTP(S) URL.", nameof(bridgeBaseUrl));
        string trimmed = bridgeBaseUrl.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment))
        {
            throw new ArgumentException($"BridgeBaseUrl must be a plain loopback HTTP(S) URL without credentials or query: '{bridgeBaseUrl}'.", nameof(bridgeBaseUrl));
        }
        bool isLoopback = IPAddress.TryParse(uri.Host, out var ip)
            ? IPAddress.IsLoopback(ip)
            : uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase);
        if (!isLoopback)
            throw new ArgumentException($"BridgeBaseUrl must target loopback (127.0.0.1 / ::1 / localhost), got '{uri.Host}'.", nameof(bridgeBaseUrl));
        return trimmed.TrimEnd('/');
    }

    internal static HttpClientHandler CreateObserverHttpHandler() => new()
    {
        UseProxy = false,
        AllowAutoRedirect = false
    };

    internal static string BuildObserverPollUrl(string bridgeBaseUrl, string pathAndQuery)
    {
        string baseUrl = bridgeBaseUrl.TrimEnd('/');
        string path = pathAndQuery.StartsWith("/", StringComparison.Ordinal) ? pathAndQuery : "/" + pathAndQuery;
        int qIdx = path.IndexOf('?');
        string basePath = qIdx >= 0 ? path[..qIdx] : path;
        var parts = new List<string>();
        if (qIdx >= 0 && qIdx + 1 < path.Length)
        {
            foreach (string pair in path[(qIdx + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = pair.IndexOf('=');
                string key = eq >= 0 ? pair[..eq] : pair;
                if (key.Equals("fresh", StringComparison.OrdinalIgnoreCase) ||
                    key.Equals("cacheOnly", StringComparison.OrdinalIgnoreCase))
                    continue;
                parts.Add(pair);
            }
        }
        parts.Add("fresh=false");
        parts.Add("cacheOnly=true");
        return $"{baseUrl}{basePath}?{string.Join("&", parts)}";
    }

    public LiveArenaStateTracker(string bridgeBaseUrl, string runsRootDir)
        : this(bridgeBaseUrl, runsRootDir, customHandler: null, startPolling: true)
    {
    }

    internal LiveArenaStateTracker(string bridgeBaseUrl, string runsRootDir, HttpMessageHandler? customHandler, bool startPolling)
    {
        _bridgeBaseUrl = ValidateLoopbackBridgeUrl(bridgeBaseUrl);
        _runsRootDir = runsRootDir;
        _http = customHandler != null
            ? new HttpClient(customHandler, disposeHandler: false)
            : new HttpClient(CreateObserverHttpHandler(), disposeHandler: true);
        _http.Timeout = TimeSpan.FromMilliseconds(2200);
        _http.DefaultRequestHeaders.Add("X-Arena-Observer", "1");
        _pollLoop = startPolling ? Task.Run(PollLoopAsync) : Task.CompletedTask;
    }

    public OverlaySnapshot GetSnapshot() => _latestSnapshot;

    public List<OperationFeedItem> GetFilteredOperations(int maxCount, int? empireFilter, bool onlyFailures)
    {
        lock (_historyLock)
        {
            var result = new List<OperationFeedItem>(Math.Min(maxCount, _allStreamOperations.Count));
            for (int i = _allStreamOperations.Count - 1; i >= 0 && result.Count < maxCount; i--)
            {
                var item = _allStreamOperations[i];
                if (empireFilter.HasValue && item.EmpireIndex != empireFilter.Value)
                    continue;
                if (onlyFailures && item.Outcome != ActionOutcomeKind.Failed)
                    continue;
                result.Add(item);
            }
            return result;
        }
    }

    public List<int> GetEmpireAvailableTurns(int empireIndex)
    {
        lock (_historyLock)
        {
            var set = new SortedSet<int>();
            foreach (var c in _allLlmCalls)
            {
                if (c.EmpireIndex == empireIndex && c.Turn > 0)
                    set.Add(c.Turn);
            }
            foreach (var a in _allAuditedActions)
            {
                if (a.EmpireIndex == empireIndex && a.Turn > 0)
                    set.Add(a.Turn);
            }
            int cur = _latestSnapshot.CurrentTurn;
            if (cur > 0) set.Add(cur);
            return set.ToList();
        }
    }

    public List<LlmCallHistoryEntry> GetEmpireLlmCalls(int empireIndex, int turn)
    {
        lock (_historyLock)
        {
            return _allLlmCalls
                .Where(c => c.EmpireIndex == empireIndex && c.Turn == turn)
                .OrderBy(c => c.CallSequence)
                .ToList();
        }
    }

    public List<AuditedActionHistoryEntry> GetEmpireAuditedActions(int empireIndex, int? turnFilter)
    {
        lock (_historyLock)
        {
            return _allAuditedActions
                .Where(a => a.EmpireIndex == empireIndex && (!turnFilter.HasValue || a.Turn == turnFilter.Value))
                .ToList();
        }
    }

    public (int total, int succeeded, int pendingVerification, int failed) GetEmpireActionStats(int empireIndex)
    {
        lock (_historyLock)
        {
            int total = 0, ok = 0, pending = 0, fail = 0;
            foreach (var a in _allAuditedActions)
            {
                if (a.EmpireIndex != empireIndex) continue;
                if (a.ActionType.Equals("end_turn", StringComparison.OrdinalIgnoreCase)) continue;
                total++;
                if (a.Outcome == ActionOutcomeKind.Succeeded) ok++;
                else if (a.Outcome == ActionOutcomeKind.PendingVerification) pending++;
                else fail++;
            }
            return (total, ok, pending, fail);
        }
    }

    public List<DiplomaticTelegramDto> GetEmpireTelegrams(int empireIndex)
    {
        lock (_historyLock)
        {
            return _allTelegrams
                .Where(t => t.SenderEmpireIndex == empireIndex ||
                            t.RecipientEmpireIndex == empireIndex ||
                            t.IsPublicBroadcast ||
                            t.RecipientEmpireIndex < 0)
                .OrderByDescending(t => t.Turn)
                .ThenByDescending(t => t.TelegramId)
                .ToList();
        }
    }

    private string? _pollLoopStoppedAtUtc;
    public string? PollLoopStoppedAtUtc => Volatile.Read(ref _pollLoopStoppedAtUtc);
    private int _trackerErrorCount;
    private string? _lastTrackerError;
    public int TrackerErrorCount => Volatile.Read(ref _trackerErrorCount);
    public string? LastTrackerError => Volatile.Read(ref _lastTrackerError);

    private void RecordTrackerError(string site, Exception ex)
    {
        Interlocked.Increment(ref _trackerErrorCount);
        Volatile.Write(ref _lastTrackerError, $"{site}:{ex.GetType().Name}");
    }

    public async Task<bool> SetSpectatorVisionAsync(string visionMode, int empireIndex = 0)
    {
        try
        {
            var payload = new SpectatorConfigUpdateRequest
            {
                AllAiAutoPlay = null,
                VisionMode = visionMode,
                VisionEmpireIndex = empireIndex
            };
            using var resp = await _http.PostAsJsonAsync($"{_bridgeBaseUrl}/api/v1/spectator/config", payload, SpectatorUpdateJsonOpts).ConfigureAwait(false);
            return resp.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            RecordTrackerError("setVision", ex);
            return false;
        }
    }

    public async Task<bool> ToggleRenderModeAsync()
    {
        try
        {
            string cur = _latestSnapshot.RenderMode ?? "Normal";
            string next = cur.Equals("Normal", StringComparison.OrdinalIgnoreCase) ? "ZeroRender" : "Normal";
            var payload = new RenderConfigUpdateRequest { Mode = next };
            using var resp = await _http.PostAsJsonAsync($"{_bridgeBaseUrl}/api/v1/render/config", payload).ConfigureAwait(false);
            return resp.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            RecordTrackerError("toggleRender", ex);
            return false;
        }
    }

    private async Task PollLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                await PollOnceAsync(_cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                Volatile.Write(ref _pollLoopStoppedAtUtc, DateTimeOffset.UtcNow.ToString("O"));
                break;
            }
            catch (Exception ex)
            {
                // Keep overlay resilient during transient IO/HTTP issues
                RecordTrackerError("pollLoop", ex);
            }

            try
            {
                await Task.Delay(550, _cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                Volatile.Write(ref _pollLoopStoppedAtUtc, DateTimeOffset.UtcNow.ToString("O"));
                break;
            }
        }
    }

    internal async Task PollOnceAsync(CancellationToken ct)
    {
        RefreshActiveRunDirectory();
        if (!string.IsNullOrEmpty(_activeRunDir))
        {
            ReadManifestIfUpdated();
            TailLlmCalls();
            TailActionAudit();
            TailTelegrams();
        }

        BridgeHealthDto? health = null;
        GameOverviewDto? overview = null;

        try
        {
            health = await _http.GetFromJsonAsync<BridgeHealthDto>(
                BuildObserverPollUrl(_bridgeBaseUrl, "/api/v1/health"), JsonOpts, ct).ConfigureAwait(false);
        }
        catch
        {
            health = null;
        }

        if (health != null && health.IsInGame)
        {
            try
            {
                overview = await _http.GetFromJsonAsync<GameOverviewDto>(
                    BuildObserverPollUrl(_bridgeBaseUrl, "/api/v1/game/overview"), JsonOpts, ct).ConfigureAwait(false);
            }
            catch
            {
                overview = null;
            }
        }

        int currentTurn;
        int totalFailures;
        List<EmpireLiveStatusRow> empireRows;
        List<OperationFeedItem> recentOps;
        long revision;

        lock (_historyLock)
        {
            currentTurn = overview?.Turn ?? health?.Turn ??
                _latestCallByEmpire.Values.Select(c => c.Turn).DefaultIfEmpty(0).Max();

            if (currentTurn > 0 && currentTurn != _observedTurn)
            {
                _observedTurn = currentTurn;
                _turnStartedUtc = DateTimeOffset.UtcNow;
                _dataRevision++;
            }

            double turnElapsed = currentTurn > 0
                ? Math.Max(0, (DateTimeOffset.UtcNow - _turnStartedUtc).TotalSeconds)
                : 0;

            empireRows = BuildEmpireRowsLocked(health, overview, currentTurn, turnElapsed);
            totalFailures = _realFailureCountByEmpire.Values.Sum();
            revision = _dataRevision;

            int take = Math.Min(30, _allStreamOperations.Count);
            recentOps = new List<OperationFeedItem>(take);
            for (int i = _allStreamOperations.Count - 1; i >= _allStreamOperations.Count - take; i--)
                recentOps.Add(_allStreamOperations[i]);
        }

        string renderMode = health?.Render?.Mode ?? overview?.Render?.Mode ?? (health == null ? "Offline" : "Unknown");
        string visionMode = health?.Spectator?.VisionMode ?? overview?.Spectator?.VisionMode ?? "Default";
        int? visionEmpIdx = health?.Spectator?.VisionEmpireIndex ?? overview?.Spectator?.VisionEmpireIndex;

        _latestSnapshot = new OverlaySnapshot
        {
            CapturedAtUtc = DateTimeOffset.UtcNow,
            BridgeConnected = health != null,
            IsInGame = health?.IsInGame ?? false,
            RuntimeState = health?.Session?.RuntimeState ?? (health == null ? "Bridge offline" : "Running"),
            CurrentTurn = currentTurn,
            MaxTurns = _maxTurns,
            RenderMode = renderMode,
            VisionMode = visionMode,
            VisionEmpireIndex = visionEmpIdx,
            EndGameStatus = overview?.EndGameStatus ?? string.Empty,
            TurnBarrierEnabled = health?.TurnBarrier?.BarrierEnabled ?? false,
            ActiveRunId = _runId,
            ActiveRunDirectory = _activeRunDir,
            ModelName = _modelName,
            ReasoningEffort = _reasoningEffort,
            TotalLlmCalls = _totalLlmCalls,
            TotalPromptTokens = _totalPromptTokens,
            TotalCompletionTokens = _totalCompletionTokens,
            TotalReasoningTokens = _totalReasoningTokens,
            TotalCommandsExecuted = _totalCommandsExecuted,
            TotalRealFailures = totalFailures,
            CurrentTurnElapsedSec = currentTurn > 0 ? Math.Max(0, (DateTimeOffset.UtcNow - _turnStartedUtc).TotalSeconds) : 0,
            DataRevision = revision,
            Empires = empireRows,
            RecentOperations = recentOps
        };
    }

    private List<EmpireLiveStatusRow> BuildEmpireRowsLocked(
        BridgeHealthDto? health,
        GameOverviewDto? overview,
        int currentTurn,
        double turnElapsedSec)
    {
        var barrierByEmp = new Dictionary<int, TurnBarrierEmpireStateDto>();
        if (health?.TurnBarrier?.Empires != null)
        {
            foreach (var be in health.TurnBarrier.Empires)
                barrierByEmp[be.EmpireIndex] = be;
        }

        var rows = new List<EmpireLiveStatusRow>();

        if (overview?.MajorEmpires != null && overview.MajorEmpires.Count > 0)
        {
            foreach (var me in overview.MajorEmpires.OrderBy(e => e.EmpireIndex))
            {
                barrierByEmp.TryGetValue(me.EmpireIndex, out var be);
                _latestCallByEmpire.TryGetValue(me.EmpireIndex, out var call);

                var (phase, phaseText) = ComputeEmpirePhaseLocked(
                    me.EmpireIndex,
                    me.IsAlive,
                    health?.IsInGame ?? false,
                    health?.TurnBarrier?.BarrierEnabled ?? false,
                    currentTurn,
                    turnElapsedSec,
                    be,
                    call);

                rows.Add(new EmpireLiveStatusRow
                {
                    EmpireIndex = me.EmpireIndex,
                    FactionDisplay = ActionSummaryFormatter.FormatFactionDisplay(me.CurrentFactionName, me.CurrentFactionLocalizedName, me.EraIndex),
                    EraIndex = me.EraIndex,
                    Fame = me.Fame,
                    FameRank = me.FameRank,
                    EraStarsCount = me.EraStarsCount,
                    EraStarsRequired = me.EraStarsRequired,
                    CityCount = me.CityCount,
                    CityCap = me.CityCap,
                    TerritoryCount = me.TerritoryCount,
                    ArmyCount = me.ArmyCount,
                    MoneyStock = me.MoneyStock,
                    MoneyNet = me.MoneyNet,
                    InfluenceStock = me.InfluenceStock,
                    InfluenceNet = me.InfluenceNet,
                    ResearchNet = me.ResearchNet,
                    Stability = me.Stability,
                    IsAlive = me.IsAlive,
                    IsInBattle = me.IsInBattle,
                    Phase = phase,
                    PhaseText = phaseText,
                    LatestSummary = call?.TurnSummary ?? string.Empty,
                    LatestSummaryTurn = call?.Turn,
                    LatestReasoningTokens = call?.ReasoningTokens,
                    LatestLatencySec = call != null ? call.TotalElapsedMs / 1000.0 : null,
                    LatestCommandCount = call != null ? call.CommandCount : 0,
                    FailedActionCount = _realFailureCountByEmpire.GetValueOrDefault(me.EmpireIndex)
                });
            }
        }
        else if (_latestCallByEmpire.Count > 0)
        {
            foreach (var kv in _latestCallByEmpire.OrderBy(k => k.Key))
            {
                var call = kv.Value;
                rows.Add(new EmpireLiveStatusRow
                {
                    EmpireIndex = kv.Key,
                    FactionDisplay = ActionSummaryFormatter.FormatFactionDisplay(call.FactionName, call.EmpireName, call.EraIndex),
                    EraIndex = call.EraIndex,
                    IsAlive = true,
                    Phase = EmpireLivePhase.Waiting,
                    PhaseText = "Archive",
                    LatestSummary = call.TurnSummary,
                    LatestSummaryTurn = call.Turn,
                    LatestReasoningTokens = call.ReasoningTokens,
                    LatestLatencySec = call.TotalElapsedMs / 1000.0,
                    LatestCommandCount = call.CommandCount,
                    FailedActionCount = _realFailureCountByEmpire.GetValueOrDefault(kv.Key)
                });
            }
        }

        return rows;
    }

    private (EmpireLivePhase, string) ComputeEmpirePhaseLocked(
        int empireIndex,
        bool isAlive,
        bool isInGame,
        bool barrierEnabled,
        int currentTurn,
        double turnElapsedSec,
        TurnBarrierEmpireStateDto? barrierState,
        LlmCallHistoryEntry? latestCall)
    {
        if (!isAlive)
            return (EmpireLivePhase.Eliminated, "Eliminated");

        if (!isInGame || currentTurn <= 0)
            return (EmpireLivePhase.Waiting, "Waiting for start");

        bool endTurnSubmitted = (barrierState?.HasSubmittedEndTurnForCurrentTurn ?? false) ||
                                (_lastEndTurnSubmittedTurn.TryGetValue(empireIndex, out int etTurn) && etTurn >= currentTurn);

        if (endTurnSubmitted)
            return (EmpireLivePhase.Ready, "✓ End turn submitted");

        if (latestCall != null && latestCall.Turn >= currentTurn)
        {
            if (!latestCall.Succeeded)
                return (EmpireLivePhase.Error, "! Last call failed");

            if (latestCall.ConsultedTopics.Count > 0 && latestCall.CommandCount == 0)
                return (EmpireLivePhase.Thinking, "◆ Reading manual");

            return (EmpireLivePhase.Executing, $"▶ Commands {latestCall.CommandCount}");
        }

        if (barrierEnabled && (barrierState == null || barrierState.IsLlmControlled))
        {
            int sec = Math.Max(1, (int)Math.Round(turnElapsedSec));
            return (EmpireLivePhase.Thinking, $"● Waiting · {sec}s");
        }

        return (EmpireLivePhase.Waiting, "Waiting for turn");
    }


    public void Dispose()
    {
        _cts.Cancel();
        try { _pollLoop.Wait(500); }
        catch (AggregateException ex) { RecordTrackerError("disposeWait", ex); }
        _cts.Dispose();
        _http.Dispose();
    }
}
