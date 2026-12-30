using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HumankindArena.WebDashboard;

public sealed partial class LiveTelemetryService : IDisposable
{
    internal const int MaxCachedRuns = 10;

    private readonly string _runsRoot;
    private readonly string _configsRoot;
    private readonly string _bridgeBaseUrl;
    private readonly HttpClient _http;
    private readonly CancellationTokenSource _disposeCts = new();
    private int _disposed;
    private readonly ConcurrentDictionary<string, RunTailCache> _caches = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, RunTimelineIndexer> _timelines = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, RunAnalyticsIndexer> _analytics = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _runLruLock = new();
    private readonly LinkedList<string> _runLru = new();
    private readonly Dictionary<string, LinkedListNode<string>> _runLruNodes = new(StringComparer.OrdinalIgnoreCase);

    private readonly SemaphoreSlim _bridgeLock = new(1, 1);
    private int _bridgeRefreshing;
    private JsonNode? _cachedLiveOverview;
    private JsonNode? _cachedLiveGodSummary;
    private DateTimeOffset _lastBridgeFetchUtc = DateTimeOffset.MinValue;
    private volatile bool _bridgeReachable;

    private readonly object _configCacheLock = new();
    private DateTimeOffset _lastConfigScanUtc = DateTimeOffset.MinValue;
    private Dictionary<string, (int MaxTurns, DateTime LastWriteUtc)> _configMaxTurnsByRunName = new(StringComparer.OrdinalIgnoreCase);
    private int _serviceErrorCount;
    private string? _lastServiceError;

    private void RecordServiceError(string site, Exception ex)
    {
        Interlocked.Increment(ref _serviceErrorCount);
        Volatile.Write(ref _lastServiceError, $"{site}:{ex.GetType().Name}");
    }

    public object GetDiagnostics() => new
    {
        serviceErrorCount = Volatile.Read(ref _serviceErrorCount),
        lastServiceError = Volatile.Read(ref _lastServiceError)
    };

    private static readonly Regex CoordRegex = new(@"\((\d{1,3})\s*,\s*(\d{1,3})\)", RegexOptions.Compiled);

    public LiveTelemetryService(string runsRoot, string bridgeBaseUrl)
    {
        if (!Uri.TryCreate(bridgeBaseUrl?.Trim(), UriKind.Absolute, out var bridgeUri) ||
            !bridgeUri.IsLoopback ||
            bridgeUri.Scheme != Uri.UriSchemeHttp ||
            !string.IsNullOrEmpty(bridgeUri.UserInfo) ||
            !string.IsNullOrEmpty(bridgeUri.Query) ||
            !string.IsNullOrEmpty(bridgeUri.Fragment))
        {
            throw new ArgumentException("The telemetry bridge URL must be a local loopback HTTP endpoint.", nameof(bridgeBaseUrl));
        }

        _runsRoot = runsRoot;
        _configsRoot = Path.GetFullPath(Path.Combine(runsRoot, "..", "configs"));
        _bridgeBaseUrl = (bridgeUri.GetLeftPart(UriPartial.Authority) + bridgeUri.AbsolutePath).TrimEnd('/');
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            UseProxy = false,
            AllowAutoRedirect = false
        };
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(2.8) };
        _http.DefaultRequestHeaders.Add("X-Arena-Observer", "1");
    }

    private void TouchRunLru(string runId)
    {
        lock (_runLruLock)
        {
            if (_runLruNodes.TryGetValue(runId, out var existing))
            {
                _runLru.Remove(existing);
                _runLru.AddLast(existing);
                return;
            }
            var node = _runLru.AddLast(runId);
            _runLruNodes[runId] = node;
            while (_runLru.Count > MaxCachedRuns)
            {
                var oldest = _runLru.First;
                if (oldest == null) break;
                string evictId = oldest.Value;
                _runLru.RemoveFirst();
                _runLruNodes.Remove(evictId);
                _caches.TryRemove(evictId, out _);
                _timelines.TryRemove(evictId, out _);
                _analytics.TryRemove(evictId, out _);
            }
        }
    }

    private RunTailCache GetOrAddRunCache(string runId)
    {
        TouchRunLru(runId);
        return _caches.GetOrAdd(runId, id => new RunTailCache(id, Path.Combine(_runsRoot, id)));
    }

    private RunTimelineIndexer GetOrAddTimeline(string runId, string runDir)
    {
        TouchRunLru(runId);
        return _timelines.GetOrAdd(runId, id => new RunTimelineIndexer(id, runDir));
    }

    private RunAnalyticsIndexer GetOrAddAnalytics(string runId, string runDir)
    {
        TouchRunLru(runId);
        return _analytics.GetOrAdd(runId, id => new RunAnalyticsIndexer(id, runDir));
    }

    private int ResolveEffectiveMaxTurns(JsonNode? manifestNode, JsonNode? liveOv, int liveTurn, string status)
    {
        int effective = GetJsonIntNullable(manifestNode?["RedactedConfig"]?["MaxTurns"]) is int mm && mm > 0 ? mm : 0;
        string runName = manifestNode?["RedactedConfig"]?["RunName"]?.GetValue<string>() ?? "";

        // 1. Check live bridge overview in case game/bridge exposes TurnLimit or MaxTurns
        if (liveOv != null)
        {
            int bridgeMax = GetInt(liveOv, "MaxTurns", "TurnLimit", 0);
            if (bridgeMax > 0) effective = Math.Max(effective, bridgeMax);
        }

        // 2. For active/resumed runs, sync with live configs/*.json matching RunName (e.g. bumped 200 -> 600 on --resume-run!)
        if (!string.IsNullOrWhiteSpace(runName) &&
            (string.Equals(status, "Running", StringComparison.OrdinalIgnoreCase) || liveTurn > effective))
        {
            int cfgMax = LookupConfigMaxTurnsForRunName(runName);
            if (cfgMax > 0) effective = Math.Max(effective, cfgMax);
        }

        // 3. Never report an impossible denominator smaller than liveTurn
        if (effective <= 0) effective = Math.Max(liveTurn, 1);
        else if (liveTurn > effective) effective = liveTurn;

        return effective;
    }

    private int LookupConfigMaxTurnsForRunName(string runName)
    {
        lock (_configCacheLock)
        {
            if ((DateTimeOffset.UtcNow - _lastConfigScanUtc).TotalSeconds >= 3.0)
            {
                var map = new Dictionary<string, (int MaxTurns, DateTime LastWriteUtc)>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    if (IsSafeDirectory(_configsRoot))
                    {
                        foreach (var f in new DirectoryInfo(_configsRoot).GetFiles("*.json"))
                        {
                            if (!IsSafeRegularFile(f.FullName)) continue;
                            try
                            {
                                var node = JsonNode.Parse(ReadAllTextShared(f.FullName));
                                string rn = node?["RunName"]?.GetValue<string>() ?? "";
                                int? mt = GetJsonIntNullable(node?["MaxTurns"]);
                                if (!string.IsNullOrWhiteSpace(rn) && mt is > 0)
                                {
                                    if (!map.TryGetValue(rn, out var prev) || f.LastWriteTimeUtc > prev.LastWriteUtc)
                                        map[rn] = (mt.Value, f.LastWriteTimeUtc);
                                }
                            }
                            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
                            {
                                RecordServiceError("configFile", ex);
                            }
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    RecordServiceError("configDir", ex);
                }
                _configMaxTurnsByRunName = map;
                _lastConfigScanUtc = DateTimeOffset.UtcNow;
            }

            return _configMaxTurnsByRunName.TryGetValue(runName, out var hit) ? hit.MaxTurns : 0;
        }
    }

    private static bool IsSafeDirectory(string path) =>
        Directory.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0;

    public List<object> ListRuns(int? limit = null)
    {
        var result = new List<object>();
        if (!IsSafeDirectory(_runsRoot))
            return result;

        int take = Math.Clamp(limit ?? 25, 1, 500);
        var entries = new List<(DateTimeOffset Started, string Name, object Item)>();
        var dirs = new DirectoryInfo(_runsRoot)
            .GetDirectories()
            .Where(d => (d.Attributes & FileAttributes.ReparsePoint) == 0 &&
                        IsSafeRegularFile(Path.Combine(d.FullName, "match_manifest.json")));

        foreach (var d in dirs)
        {
            string manifestPath = Path.Combine(d.FullName, "match_manifest.json");
            try
            {
                string raw = ReadAllTextShared(manifestPath);
                var node = JsonNode.Parse(raw);
                if (node == null) continue;
                string st = node["Status"]?.GetValue<string>() ?? "Unknown";
                int? lastT = GetJsonIntNullable(node["LastRecordedTurn"]);
                int maxT = ResolveEffectiveMaxTurns(node, null, lastT is int lt ? lt : 0, st);
                string startedRaw = node["StartedAtUtc"]?.GetValue<string>() ?? "";
                DateTimeOffset started = DateTimeOffset.TryParse(startedRaw, out var parsed)
                    ? parsed.ToUniversalTime()
                    : new DateTimeOffset(d.CreationTimeUtc, TimeSpan.Zero);
                ExtractSeatModelsSummary(node, out var overridesSummary, out var seatModels);
                entries.Add((started, d.Name, new
                {
                    runId = d.Name,
                    runName = SanitizePublicText(node["RedactedConfig"]?["RunName"]?.GetValue<string>(), 96),
                    status = st,
                    startedAtUtc = startedRaw,
                    lastTurn = lastT,
                    maxTurns = maxT,
                    model = SanitizePublicText(node["RedactedConfig"]?["DefaultModelProfile"]?["Model"]?.GetValue<string>(), 96),
                    totalLlmCalls = GetJsonIntNullable(node["TotalLlmCalls"]),
                    empireModelOverrides = overridesSummary,
                    seatModels
                }));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                RecordServiceError("listRuns", ex);
            }
        }

        foreach (var entry in entries
            .OrderByDescending(x => x.Started)
            .ThenByDescending(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .Take(take))
        {
            result.Add(entry.Item);
        }

        return result;
    }

    internal static bool IsSafeRunIdSegment(string? requestedRunId) =>
        !string.IsNullOrWhiteSpace(requestedRunId) &&
        requestedRunId == requestedRunId.Trim() &&
        requestedRunId is not ("." or "..") &&
        requestedRunId.IndexOfAny(new[] { '/', '\\', ':', '\0' }) < 0 &&
        Path.GetFileName(requestedRunId) == requestedRunId;

    public string? ResolveStrictRunId(string? requestedRunId)
    {
        if (!IsSafeRunIdSegment(requestedRunId)) return null;
        string rootFull = Path.GetFullPath(_runsRoot);
        string candidate = Path.GetFullPath(Path.Combine(rootFull, requestedRunId!));
        string prefix = rootFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        var folder = new DirectoryInfo(candidate);
        string manifest = Path.Combine(folder.FullName, "match_manifest.json");
        return folder.Exists &&
               (folder.Attributes & FileAttributes.ReparsePoint) == 0 &&
               File.Exists(manifest) &&
               (File.GetAttributes(manifest) & FileAttributes.ReparsePoint) == 0
            ? requestedRunId
            : null;
    }

    public string? ResolveTargetRunId(string? requestedRunId)
    {
        if (requestedRunId != null)
            return ResolveStrictRunId(requestedRunId);

        if (!IsSafeDirectory(_runsRoot))
            return null;

        var dirs = new DirectoryInfo(_runsRoot)
            .GetDirectories()
            .Where(d => (d.Attributes & FileAttributes.ReparsePoint) == 0 &&
                        IsSafeRegularFile(Path.Combine(d.FullName, "match_manifest.json")))
            .OrderByDescending(d =>
            {
                string tc = Path.Combine(d.FullName, "tool_calls.jsonl");
                string mf = Path.Combine(d.FullName, "match_manifest.json");
                DateTime t1 = IsSafeRegularFile(tc) ? File.GetLastWriteTimeUtc(tc) : DateTime.MinValue;
                DateTime t2 = File.GetLastWriteTimeUtc(mf);
                return t1 > t2 ? t1 : t2;
            })
            .FirstOrDefault();

        return dirs?.Name;
    }

    public async Task<object?> BuildDashboardSnapshotAsync(string? requestedRunId, bool lite, CancellationToken ct)
    {
        string? runId = ResolveTargetRunId(requestedRunId);
        if (runId == null) return null;

        string runDir = Path.Combine(_runsRoot, runId);
        if (!Directory.Exists(runDir)) return null;

        var cache = GetOrAddRunCache(runId);
        cache.RefreshFromDisk();
        GetOrAddTimeline(runId, runDir).TriggerIncrementalIndexIfNeeded(backgroundOnly: true);
        GetOrAddAnalytics(runId, runDir).TriggerIncrementalIndexIfNeeded(backgroundOnly: true);

        var (liveOv, liveGod) = await GetCachedBridgeStateAsync(ct);

        return cache.BuildSnapshotResponse(liveOv, liveGod, _bridgeReachable, ResolveEffectiveMaxTurns, lite);
    }

    public object? GetTelegramsSnapshot(string? requestedRunId)
    {
        if (string.IsNullOrWhiteSpace(requestedRunId)) return null;
        string? runId = ResolveTargetRunId(requestedRunId);
        if (runId == null) return null;

        string runDir = Path.Combine(_runsRoot, runId);
        if (!Directory.Exists(runDir)) return null;

        var cache = GetOrAddRunCache(runId);
        cache.RefreshFromDisk();
        return cache.GetTelegramsResponse();
    }

    public object? GetFeedbacksSnapshot(string? requestedRunId)
    {
        string? runId = ResolveTargetRunId(requestedRunId);
        if (runId == null) return null;

        string runDir = Path.Combine(_runsRoot, runId);
        if (!Directory.Exists(runDir)) return null;

        var cache = GetOrAddRunCache(runId);
        cache.RefreshFromDisk();
        return cache.GetFeedbacksResponse();
    }

    public object? GetTurnHistorySnapshot(string? requestedRunId)
    {
        string? runId = ResolveTargetRunId(requestedRunId);
        if (runId == null) return null;

        string runDir = Path.Combine(_runsRoot, runId);
        if (!Directory.Exists(runDir)) return null;

        var cache = GetOrAddRunCache(runId);
        cache.RefreshFromDisk();
        return cache.GetTurnHistoryResponse();
    }

    public string? GetLatestWorldMapJson(string? requestedRunId)
    {
        string? runId = ResolveTargetRunId(requestedRunId);
        if (runId == null) return null;

        var cache = GetOrAddRunCache(runId);
        return cache.GetCachedWorldMapJson();
    }

    public string? GetTimelineJson(string? requestedRunId, int afterTurn = 0)
    {
        string? runId = ResolveTargetRunId(requestedRunId);
        if (runId == null) return null;

        string runDir = Path.Combine(_runsRoot, runId);
        if (!Directory.Exists(runDir)) return null;

        var indexer = GetOrAddTimeline(runId, runDir);
        return indexer.GetTimelineJson(afterTurn);
    }

    public string? GetAnalyticsJson(string? requestedRunId)
    {
        string? runId = ResolveTargetRunId(requestedRunId);
        if (runId == null) return null;

        string runDir = Path.Combine(_runsRoot, runId);
        if (!Directory.Exists(runDir)) return null;

        var indexer = GetOrAddAnalytics(runId, runDir);
        return indexer.GetAnalyticsJson();
    }

    internal static int ParseTurnDirNumber(string name) =>
        name.StartsWith("turn_", StringComparison.OrdinalIgnoreCase) &&
        int.TryParse(name.AsSpan("turn_".Length), System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out int n)
            ? n : -1;

    internal static (int CallIndex, long Seq) ParseCallArtifactOrder(string fileName)
    {
        if (!fileName.StartsWith("call_", StringComparison.OrdinalIgnoreCase))
            return (-1, -1);
        var span = fileName.AsSpan("call_".Length);
        int u1 = span.IndexOf('_');
        if (u1 <= 0 || !int.TryParse(span[..u1], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out int callIdx))
            return (-1, -1);
        long seq = 0;
        var rest = span[(u1 + 1)..];
        if (rest.StartsWith("seq", StringComparison.OrdinalIgnoreCase))
        {
            var seqPart = rest[3..];
            int u2 = seqPart.IndexOf('_');
            if (u2 > 0 && long.TryParse(seqPart[..u2], System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out long parsedSeq))
                seq = parsedSeq;
        }
        return (callIdx, seq);
    }

    public object? GetEmpireBrainSnapshot(string? requestedRunId, int empireIndex)
    {
        if (empireIndex < 0 || empireIndex >= 10) return null;
        string? runId = ResolveTargetRunId(requestedRunId);
        if (runId == null) return null;

        string runDir = Path.Combine(_runsRoot, runId);
        if (!IsSafeDirectory(runDir)) return null;
        string memDir = Path.Combine(runDir, "memory");
        string memPath = Path.Combine(memDir, $"empire_{empireIndex}_memory.json");
        JsonNode? memNode = null;
        if (IsSafeDirectory(memDir) && IsSafeRegularFile(memPath))
        {
            try { memNode = JsonNode.Parse(ReadAllTextShared(memPath)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                RecordServiceError("empireMemory", ex);
            }
        }

        string turnsRoot = Path.Combine(runDir, "turns");
        string latestReasoning = "";
        string latestResponse = "";
        string latestCallLabel = "";
        int latestTurnFound = 0;

        if (IsSafeDirectory(turnsRoot))
        {
            var turnDirs = new DirectoryInfo(turnsRoot)
                .GetDirectories("turn_*")
                .Where(d => (d.Attributes & FileAttributes.ReparsePoint) == 0)
                .OrderByDescending(d => ParseTurnDirNumber(d.Name))
                .ThenByDescending(d => d.Name, StringComparer.OrdinalIgnoreCase)
                .Take(4);

            foreach (var td in turnDirs)
            {
                string empDir = Path.Combine(td.FullName, $"empire_{empireIndex}");
                if (!IsSafeDirectory(empDir)) continue;

                var reasoningFiles = new DirectoryInfo(empDir)
                    .GetFiles("call_*_reasoning.md")
                    .Where(f => (f.Attributes & FileAttributes.ReparsePoint) == 0 && f.Length > 8)
                    .OrderByDescending(f => ParseCallArtifactOrder(f.Name))
                    .ThenByDescending(f => f.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                var respFiles = new DirectoryInfo(empDir)
                    .GetFiles("call_*_response.txt")
                    .Where(f => (f.Attributes & FileAttributes.ReparsePoint) == 0 && f.Length > 2)
                    .OrderByDescending(f => ParseCallArtifactOrder(f.Name))
                    .ThenByDescending(f => f.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (reasoningFiles.Count > 0 || respFiles.Count > 0)
                {
                    if (int.TryParse(td.Name.AsSpan("turn_".Length), out int parsedT))
                        latestTurnFound = parsedT;

                    if (reasoningFiles.Count > 0)
                    {
                        var rf = reasoningFiles[0];
                        latestCallLabel = $"{td.Name} / {rf.Name.Replace("_reasoning.md", "")}";
                        latestReasoning = SafeReadTailChars(rf.FullName, 16000);
                    }
                    if (respFiles.Count > 0)
                    {
                        var pf = respFiles[0];
                        if (string.IsNullOrEmpty(latestCallLabel))
                            latestCallLabel = $"{td.Name} / {pf.Name.Replace("_response.txt", "")}";
                        latestResponse = SafeReadTailChars(pf.FullName, 8000);
                    }
                    break;
                }
            }
        }

        return new
        {
            runId,
            empireIndex,
            latestTurn = latestTurnFound,
            latestCallLabel,
            memory = memNode,
            latestReasoning,
            latestResponse
        };
    }

    private async Task<(JsonNode? Overview, JsonNode? GodSummary)> GetCachedBridgeStateAsync(CancellationToken ct)
    {
        var ageSec = (DateTimeOffset.UtcNow - _lastBridgeFetchUtc).TotalSeconds;
        if (ageSec < 2.6)
            return (_cachedLiveOverview, _cachedLiveGodSummary);

        // Stale-while-revalidate: once warmed up, NEVER stall an HTTP request for 600ms waiting on Unity!
        if (_lastBridgeFetchUtc != DateTimeOffset.MinValue)
        {
            TriggerBackgroundBridgeRefresh();
            return (_cachedLiveOverview, _cachedLiveGodSummary);
        }

        // First cold fetch only: wait briefly so initial page render has live bridge data
        await RefreshBridgeCoreAsync(ct);
        return (_cachedLiveOverview, _cachedLiveGodSummary);
    }

    private void TriggerBackgroundBridgeRefresh()
    {
        if (Volatile.Read(ref _disposed) != 0)
            return;
        if (Interlocked.CompareExchange(ref _bridgeRefreshing, 1, 0) != 0)
            return;

        _ = Task.Run(async () =>
        {
            try
            {
                await RefreshBridgeCoreAsync(_disposeCts.Token);
            }
            catch (Exception ex)
            {
                RecordServiceError("bgBridgeRefresh", ex);
            }
            finally
            {
                Volatile.Write(ref _bridgeRefreshing, 0);
            }
        });
    }

    private async Task RefreshBridgeCoreAsync(CancellationToken ct)
    {
        if (Volatile.Read(ref _disposed) != 0)
            return;
        bool acquired = false;
        try
        {
            acquired = await _bridgeLock.WaitAsync(150, ct);
        }
        catch (ObjectDisposedException ex)
        {
            RecordServiceError("bridgeLockWaitDisposed", ex);
            return;
        }
        if (!acquired)
            return;

        Task<HttpResponseMessage>? godTask = null;
        bool callerCanceled = false;
        try
        {
            if ((DateTimeOffset.UtcNow - _lastBridgeFetchUtc).TotalSeconds < 2.4)
                return;

            var ovTask = _http.GetAsync($"{_bridgeBaseUrl}/api/v1/game/overview?fresh=false&cacheOnly=true", ct);
            godTask = _http.GetAsync($"{_bridgeBaseUrl}/api/v1/spectator/god-view?includeHexes=false&fresh=false&cacheOnly=true", ct);

            using var ovResp = await ovTask;
            if (ovResp.IsSuccessStatusCode)
            {
                _cachedLiveOverview = JsonNode.Parse(await ovResp.Content.ReadAsStringAsync(ct));
                _bridgeReachable = true;

                try
                {
                    using var godResp = await godTask;
                    godTask = null;
                    if (godResp.IsSuccessStatusCode)
                    {
                        _cachedLiveGodSummary = JsonNode.Parse(await godResp.Content.ReadAsStringAsync(ct));
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested && Volatile.Read(ref _disposed) == 0)
                {
                    godTask = null;
                    throw;
                }
                catch (Exception ex)
                {
                    RecordServiceError("bridgeGod", ex);
                    godTask = null;
                }
            }
            else
            {
                _bridgeReachable = false;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested && Volatile.Read(ref _disposed) == 0)
        {
            callerCanceled = true;
            throw;
        }
        catch (Exception ex)
        {
            RecordServiceError("bridgeOverview", ex);
            _bridgeReachable = false;
        }
        finally
        {
            if (godTask != null)
            {
                _ = godTask.ContinueWith(t =>
                {
                    if (t.IsCompletedSuccessfully)
                    {
                        try { t.Result.Dispose(); }
                        catch (Exception ex) { RecordServiceError("godDispose", ex); }
                    }
                    else
                    {
                        _ = t.Exception;
                    }
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
            if (!callerCanceled)
                _lastBridgeFetchUtc = DateTimeOffset.UtcNow;
            try { _bridgeLock.Release(); } catch (ObjectDisposedException ex) { RecordServiceError("bridgeLockRelease", ex); }
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        try { _disposeCts.Cancel(); } catch (ObjectDisposedException ex) { RecordServiceError("disposeCtsCancel", ex); }
        try { _http.Dispose(); } catch (ObjectDisposedException ex) { RecordServiceError("disposeHttp", ex); }
        try { _bridgeLock.Dispose(); } catch (ObjectDisposedException ex) { RecordServiceError("disposeLock", ex); }
        try { _disposeCts.Dispose(); } catch (ObjectDisposedException ex) { RecordServiceError("disposeCts", ex); }
        _caches.Clear();
        _timelines.Clear();
        _analytics.Clear();
        lock (_runLruLock)
        {
            _runLru.Clear();
            _runLruNodes.Clear();
        }
    }

    internal static string ReadAllTextShared(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var sr = new StreamReader(fs, Encoding.UTF8);
        return sr.ReadToEnd();
    }

    internal const int MaxGzipSummaryBytes = 32 * 1024 * 1024;
    internal const int MaxGzipFullViewBytes = 64 * 1024 * 1024;

    internal static byte[] ReadGzipBytesBounded(Stream rawStream, int maxUncompressedBytes)
    {
        if (maxUncompressedBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxUncompressedBytes));
        using var gz = new GZipStream(rawStream, CompressionMode.Decompress, leaveOpen: true);
        using var ms = new MemoryStream();
        byte[] buffer = new byte[65536];
        int total = 0;
        while (true)
        {
            int toRead = Math.Min(buffer.Length, (maxUncompressedBytes - total) + 1);
            int n = gz.Read(buffer, 0, toRead);
            if (n <= 0) break;
            total += n;
            if (total > maxUncompressedBytes)
                throw new InvalidDataException($"Decompressed GZip payload exceeded safety limit ({maxUncompressedBytes} bytes).");
            ms.Write(buffer, 0, n);
        }
        return ms.ToArray();
    }

    internal static async Task<byte[]> ReadGzipBytesBoundedAsync(Stream rawStream, int maxUncompressedBytes, CancellationToken ct)
    {
        if (maxUncompressedBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxUncompressedBytes));
        await using var gz = new GZipStream(rawStream, CompressionMode.Decompress, leaveOpen: true);
        using var ms = new MemoryStream();
        byte[] buffer = new byte[65536];
        int total = 0;
        while (true)
        {
            int toRead = Math.Min(buffer.Length, (maxUncompressedBytes - total) + 1);
            int n = await gz.ReadAsync(buffer.AsMemory(0, toRead), ct).ConfigureAwait(false);
            if (n <= 0) break;
            total += n;
            if (total > maxUncompressedBytes)
                throw new InvalidDataException($"Decompressed GZip payload exceeded safety limit ({maxUncompressedBytes} bytes).");
            ms.Write(buffer, 0, n);
        }
        return ms.ToArray();
    }

    internal static byte[] ReadGzipFileBytesBounded(string path, int maxUncompressedBytes)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return ReadGzipBytesBounded(fs, maxUncompressedBytes);
    }

    internal static string ReadGzipTextShared(string path, int maxUncompressedBytes = MaxGzipFullViewBytes)
    {
        byte[] bytes = ReadGzipFileBytesBounded(path, maxUncompressedBytes);
        using var ms = new MemoryStream(bytes, writable: false);
        using var sr = new StreamReader(ms, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return sr.ReadToEnd();
    }

    internal static string SafeReadTailChars(string path, int maxChars)
    {
        if (maxChars <= 0 || !IsSafeRegularFile(path))
            return "";
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long len = fs.Length;
            if (len == 0) return "";
            long maxBytes = Math.Min(len, (long)maxChars * 4L + 16L);
            if (len <= maxBytes)
            {
                using var sr = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                string full = sr.ReadToEnd();
                return full.Length <= maxChars ? full : "[Earlier text omitted]\n" + full[^maxChars..];
            }

            long startPos = Math.Max(0L, len - maxBytes);
            fs.Seek(startPos, SeekOrigin.Begin);
            byte[] buf = new byte[maxBytes];
            int totalRead = 0;
            while (totalRead < buf.Length)
            {
                int n = fs.Read(buf, totalRead, buf.Length - totalRead);
                if (n <= 0) break;
                totalRead += n;
            }
            int offset = 0;
            // Skip partial leading UTF-8 continuation bytes so multi-byte characters stay intact.
            while (offset < totalRead && (buf[offset] & 0xC0) == 0x80)
                offset++;
            string tail = Encoding.UTF8.GetString(buf, offset, totalRead - offset);
            return "[Earlier text omitted]\n" + (tail.Length <= maxChars ? tail : tail[^maxChars..]);
        }
        catch
        {
            return "";
        }
    }


    private static string GetStr(JsonNode n, string k1, string k2, string fallback)
    {
        var v = n[k1] ?? n[k2];
        if (v == null) return fallback;
        try { return v.GetValue<string>() ?? fallback; } catch { return v.ToString(); }
    }

    private static int GetInt(JsonNode n, string k1, string k2, int fallback)
    {
        var v = n[k1] ?? n[k2];
        if (v == null) return fallback;
        try { return (int)Math.Round(v.GetValue<double>()); } catch { return fallback; }
    }

    private static long GetLong(JsonNode n, string k1, string k2, long fallback)
    {
        var v = n[k1] ?? n[k2];
        if (v == null) return fallback;
        try { return (long)Math.Round(v.GetValue<double>()); } catch { return fallback; }
    }

    private static double GetDouble(JsonNode n, string k1, string k2, double fallback)
    {
        var v = n[k1] ?? n[k2];
        if (v == null) return fallback;
        try { return v.GetValue<double>(); } catch { return fallback; }
    }

    private static int? GetJsonIntNullable(JsonNode? node)
    {
        if (node is not JsonValue val) return null;
        if (val.TryGetValue<int>(out int i)) return i;
        if (val.TryGetValue<long>(out long l) && l is >= int.MinValue and <= int.MaxValue) return (int)l;
        if (val.TryGetValue<double>(out double d) && double.IsFinite(d) && d is >= int.MinValue and <= int.MaxValue) return (int)Math.Round(d);
        return null;
    }

    private static bool? GetJsonBoolNullable(JsonNode? node) =>
        node is JsonValue val && val.TryGetValue<bool>(out bool b) ? b : null;

    private static int? GetIntNullable(JsonNode n, string k1, string k2) => GetJsonIntNullable(n[k1] ?? n[k2]);
    private static bool? GetBoolNullable(JsonNode n, string k1, string k2) => GetJsonBoolNullable(n[k1] ?? n[k2]);

    private static bool GetBool(JsonNode n, string k1, string k2, bool fallback)
    {
        var v = n[k1] ?? n[k2];
        if (v == null) return fallback;
        try { return v.GetValue<bool>(); } catch { return fallback; }
    }

    private sealed class ToolCallRecord
    {
        public long Seq { get; set; }
        public string TimestampUtc { get; set; } = "";
        public int Turn { get; set; }
        public int Round { get; set; }
        public int EmpireIndex { get; set; }
        public string ToolName { get; set; } = "";
        public bool Succeeded { get; set; }
        public string ErrorCode { get; set; } = "";
        public bool IsEndTurnGate { get; set; }
        public double DurationMs { get; set; }
        public string RawArgsJson { get; set; } = "";
        public string CompactArgs { get; set; } = "";
        public string CompactDiff { get; set; } = "";
    }

    private sealed class ToolAggStat
    {
        public string ToolName { get; set; } = "";
        public int Calls { get; set; }
        public int Succeeded { get; set; }
        public int Failed { get; set; }
        public double TotalDurationMs { get; set; }
    }

    private sealed class EmpireLiveActivity
    {
        public int Turn { get; set; }
        public int Round { get; set; }
        public string LastToolName { get; set; } = "";
        public bool? LastToolSucceeded { get; set; }
        public string LastToolAtUtc { get; set; } = "";
        public bool EndedTurn { get; set; }
        public string EndTurnSummary { get; set; } = "";
        public int ActiveToolCount { get; set; }
        public double LastLlmLatencyMs { get; set; }
        public int TurnToolCalls { get; set; }
        public int TurnFailedTools { get; set; }

        public void ResetForTurn(int newTurn)
        {
            Turn = newTurn;
            Round = 0;
            LastToolName = "";
            LastToolSucceeded = null;
            EndedTurn = false;
            TurnToolCalls = 0;
            TurnFailedTools = 0;
        }
    }

    public sealed class TurnHistoryEntry
    {
        public int Turn { get; set; }
        public string TimestampUtc { get; set; } = "";
        public double ElapsedSec { get; set; }
        public long PromptTokens { get; set; }
        public long CompletionTokens { get; set; }
        public long ReasoningTokens { get; set; }
        public Dictionary<int, TurnEmpirePoint> Empires { get; set; } = new();
    }

    public sealed class TurnEmpirePoint
    {
        public int EmpireIndex { get; set; }
        public string EmpireName { get; set; } = "";
        public string FactionName { get; set; } = "";
        public string Affinity { get; set; } = "";
        public int? EraIndex { get; set; }
        public int? EraStars { get; set; }
        public double? Fame { get; set; }
        public int? CityCount { get; set; }
        public int TerritoryCount { get; set; }
        public int ArmyCount { get; set; }
        public double? CombatStrength { get; set; }
        public double? MoneyStock { get; set; }
        public double? MoneyNet { get; set; }
        public double? InfluenceStock { get; set; }
        public double? InfluenceNet { get; set; }
        public double? ScienceNet { get; set; }
        public double? Stability { get; set; }
        public int ExploredTiles { get; set; }
    }

    private sealed class EmpireCardDto
    {
        public int EmpireIndex { get; set; }
        public string EmpireName { get; set; } = "";
        public string PersonaName { get; set; } = "";
        public string PrimaryColor { get; set; } = "";
        public bool IsAlive { get; set; }
        public bool IsInBattle { get; set; }
        public int? EraIndex { get; set; }
        public string CurrentFactionName { get; set; } = "";
        public string CurrentFactionLocalizedName { get; set; } = "";
        public string AffinityOrientation { get; set; } = "";
        public double? Fame { get; set; }
        public double? FameDelta { get; set; }
        public int? FameRank { get; set; }
        public int? EraStarsCount { get; set; }
        public int? EraStarsRequired { get; set; }
        public int? CityCount { get; set; }
        public int? CityCap { get; set; }
        public int TerritoryCount { get; set; }
        public int ArmyCount { get; set; }
        public double? CombatStrength { get; set; }
        public double? MoneyStock { get; set; }
        public double? MoneyNet { get; set; }
        public double? InfluenceStock { get; set; }
        public double? InfluenceNet { get; set; }
        public double? ResearchNet { get; set; }
        public double? Stability { get; set; }
        public int ExploredTileCount { get; set; }
        public int VisibleTileCount { get; set; }
        public object Activity { get; set; } = new();
    }
}
