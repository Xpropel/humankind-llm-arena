using System.Net;
using System.Text;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Typed pure-C# HTTP client for HumankindLLMBridge (127.0.0.1:18765) with GZip decompression.
/// </summary>
public sealed partial class BridgeApiClient : IDisposable
{
    private readonly HttpClient _http;
    private string? _gameId;
    private string? _loadId;
    private volatile int _playerTurn = -1;
    private int? _mailRoster;
    private readonly object _ruleGate = new();
    private (string? Game,string? Load,int? Turn) _lastObserved = (null,null,null);
    private long _rulesEpoch;
    private long _readErrorCount;
    private string? _lastReadError;
    private CultureChoiceTimelineTracker? _cultureChoiceTimeline;
    internal long ReadErrorCount => Interlocked.Read(ref _readErrorCount);
    internal string? LastReadError => Volatile.Read(ref _lastReadError);
    internal void AttachCultureChoiceTimeline(CultureChoiceTimelineTracker? tracker) =>
        Volatile.Write(ref _cultureChoiceTimeline, tracker);

    private void RecordReadError(string operation, Exception ex)
    {
        Interlocked.Increment(ref _readErrorCount);
        string summary = $"{operation}: {ex.GetType().Name}: {ex.Message}";
        Volatile.Write(ref _lastReadError, summary);
        Console.Error.WriteLine($"[BridgeApiClient] {summary}");
    }

    private void InvalidateMatchRulesCache()
    {
        lock(_ruleGate)
        {
            _lastObserved=(null,null,null);
            ++_rulesEpoch;
        }
    }

    internal void BindLiveMatch(GameOverviewDto overview)
    {
        if (!overview.IsInGame || !PlayerViewBoundary.SupportsLiveOrders(overview.PluginVersion) ||
            string.IsNullOrWhiteSpace(overview.LoadId) || (_loadId != null && _loadId != overview.LoadId))
            throw new InvalidDataException("A current, loaded game is required. No player tools opened.");
        BindMatch(overview.GameId);
        if (_loadId == null) _http.DefaultRequestHeaders.Add("X-Arena-Session", overview.LoadId);
        if (!string.Equals(_loadId, overview.LoadId, StringComparison.Ordinal))
            InvalidateMatchRulesCache();
        _loadId = overview.LoadId;
        _mailRoster = overview.NumberOfMajorEmpires;
    }

    // ArenaMatchRunner sets this once before starting the concurrent seat sessions.
    // Background observations never change the turn expected by a pending preview.
    internal void BindPlayerTurn(int turn)
    {
        if (_loadId == null || turn < 0 || turn < _playerTurn)
            throw new InvalidDataException("Invalid player turn.");
        if (turn != _playerTurn)
            InvalidateMatchRulesCache();
        _playerTurn = turn;
    }

    private async Task<HttpResponseMessage> PostPreviewAsync(string path, HttpContent content, CancellationToken ct)
    {
        // Retry only an explicit temporary read failure. Commands have their own
        // one-shot transport. Do not let another turn or load inherit a pending read.
        int turn=_playerTurn;
        var load=_loadId;
        if (load!=null && turn<0)throw new InvalidOperationException("No player turn is active.");
        string json=await content.ReadAsStringAsync(ct);
        for (int attempt=0;;attempt++)
        {
            if (load!=_loadId || turn!=_playerTurn)throw new InvalidDataException("Observation expired.");
            using var message=new HttpRequestMessage(HttpMethod.Post,path)
            {
                Content=new StringContent(json,Encoding.UTF8,"application/json")
            };
            if (load!=null)message.Headers.Add("X-Arena-Turn",turn.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var response=await _http.SendAsync(message,ct);
            if ((int)response.StatusCode!=503 || attempt!=0 || load==null)return response;
            response.Dispose();
            await Task.Delay(120,ct);
        }
    }

    internal void BindMatch(string gameId)
    {
        if (string.IsNullOrWhiteSpace(gameId) || (_gameId != null && _gameId != gameId))
            throw new InvalidDataException("Cannot bind the player bridge to a missing or different match.");
        if (_gameId == null)
            _http.DefaultRequestHeaders.Add("X-Arena-Game", gameId);
        _gameId = gameId;
    }

    private static readonly JsonSerializerOptions ReadOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new TelegramWire() }
    };

    internal BridgeApiClient(HttpClient client) => _http = client;

    public BridgeApiClient(string baseUrl)
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };
        _http = new HttpClient(handler)
        {
            BaseAddress = new Uri(baseUrl.TrimEnd('/')),
            Timeout = TimeSpan.FromSeconds(45)
        };
    }

    public async Task<BridgeHealthDto?> TryGetHealthAsync(CancellationToken ct)
    {
        try
        {
            using var resp = await _http.GetAsync("/api/v1/health", ct);
            if (!resp.IsSuccessStatusCode) return null;
            var raw = await resp.Content.ReadAsStringAsync(ct);
            return JsonSerializer.Deserialize<BridgeHealthDto>(raw, ReadOpts);
        }
        catch (Exception ex)
        {
            RecordReadError("TryGetHealthAsync", ex);
            return null;
        }
    }

    public async Task<SessionStatusDto> GetSessionStatusAsync(CancellationToken ct)
    {
        var raw = await _http.GetStringAsync("/api/v1/session/status", ct);
        return JsonSerializer.Deserialize<SessionStatusDto>(raw, ReadOpts) ?? new SessionStatusDto();
    }

    public async Task<RenderConfigDto> SetRenderConfigAsync(RenderConfigUpdateRequest req, CancellationToken ct)
    {
        return await PostJsonAsync<RenderConfigUpdateRequest, RenderConfigDto>("/api/v1/render/config", req, ct);
    }

    public async Task<SessionActionResponseDto> StartNewGameAsync(SessionNewGameRequest req, CancellationToken ct)
    {
        var resp = await PostJsonAsync<SessionNewGameRequest, SessionActionResponseDto>("/api/v1/session/new-game", req, ct);
        InvalidateMatchRulesCache();
        return resp;
    }

    public async Task<SessionActionResponseDto> LeaveGameAsync(CancellationToken ct)
    {
        var resp = await PostJsonAsync<object, SessionActionResponseDto>("/api/v1/session/leave-game", new { }, ct);
        InvalidateMatchRulesCache();
        return resp;
    }

    public async Task<SessionActionResponseDto> LoadSaveAsync(SessionLoadSaveRequest req, CancellationToken ct)
    {
        var resp = await PostJsonAsync<SessionLoadSaveRequest, SessionActionResponseDto>("/api/v1/session/load-save", req, ct);
        InvalidateMatchRulesCache();
        return resp;
    }

    public async Task<List<SaveDescriptorDto>> ListSavesAsync(CancellationToken ct)
    {
        string raw = await _http.GetStringAsync("/api/v1/session/saves",ct);
        return JsonSerializer.Deserialize<List<SaveDescriptorDto>>(raw,ReadOpts) ?? new();
    }

    public Task<SessionActionResponseDto> SaveCheckpointAsync(string title, GameOverviewDto frame, CancellationToken ct) =>
        PostJsonAsync<SessionSaveGameRequest, SessionActionResponseDto>("/api/v1/session/save-game",
            new SessionSaveGameRequest { QuickSave=false, Title=title, ExpectedLoadId=frame.LoadId, ExpectedTurn=frame.Turn },ct);

    public async Task<SessionActionResponseDto> TriggerQuickSaveAsync(CancellationToken ct)
    {
        return await PostJsonAsync<SessionSaveGameRequest, SessionActionResponseDto>(
            "/api/v1/session/save-game",
            new SessionSaveGameRequest { QuickSave = true },
            ct);
    }

    public async Task<TurnBarrierStatusDto> SetTurnBarrierConfigAsync(TurnBarrierConfigUpdateRequest req, CancellationToken ct)
    {
        return await PostJsonAsync<TurnBarrierConfigUpdateRequest, TurnBarrierStatusDto>("/api/v1/turn-barrier/config", req, ct);
    }

    public async Task<TurnBarrierStatusDto> GetTurnBarrierStatusAsync(CancellationToken ct)
    {
        var raw = await ReadSnapshotJsonAsync("/api/v1/turn-barrier/status",true,ct);
        var state=JsonSerializer.Deserialize<TurnBarrierStatusDto>(raw, ReadOpts)
            ?? throw new InvalidDataException("No live control observation returned.");
        if (_loadId!=null && state.Empires?.Any(e=>e?.IsAlive!=true)==true)
            LifeObservation.RequireExplicit(raw,"Empires");
        return state;
    }

    public Task<GameOverviewDto> GetOverviewAsync(bool fresh, CancellationToken ct) => ReadOverviewAsync(fresh,ct,false);

    // The initial controller read must detect missing fields even before BindLiveMatch.
    internal Task<GameOverviewDto> ReadControllerOverviewAsync(CancellationToken ct) => ReadOverviewAsync(true,ct,true);

    private async Task<GameOverviewDto> ReadOverviewAsync(bool fresh, CancellationToken ct, bool controllerRead)
    {
        string path = $"/api/v1/game/overview?fresh={fresh.ToString().ToLowerInvariant()}";
        string raw = await ReadSnapshotJsonAsync(path, fresh, ct);
        var overview = JsonSerializer.Deserialize<GameOverviewDto>(raw, ReadOpts)
            ?? throw new InvalidDataException("Missing game overview.");
        if (controllerRead && overview.IsInGame && overview.MajorEmpires is {Count:>0})
            LifeObservation.RequireExplicit(raw,"MajorEmpires",overview.NumberOfMajorEmpires);
        else if (_loadId!=null && overview.IsInGame && overview.MajorEmpires?.Any(e=>e?.IsAlive!=true)==true)
            LifeObservation.RequireExplicit(raw,"MajorEmpires");
        if (_gameId != null && overview.IsInGame && (_gameId != overview.GameId || (_loadId != null && overview.LoadId != _loadId)))
            throw new InvalidDataException("The running game changed during the match.");
        lock (_ruleGate)
        {
            var identity = overview.IsInGame
                ? (overview.GameId,overview.LoadId,overview.Turn)
                : ((string?)null,(string?)null,(int?)null);
            if (_lastObserved!=identity) { _lastObserved=identity; ++_rulesEpoch; }
        }
        return overview;
    }

    public Task<EmpireCompleteHumanView?> GetEmpireHumanViewAsync(int empireIndex, bool includeHexes, bool fresh, CancellationToken ct)
        => ReadPlayerViewAsync(empireIndex,includeHexes,fresh,ct,replyProbe:false);

    // Internal scheduler reads one independently filtered, compact view.
    // A busy read invalidates this cohort. A rejection must stop it outright.
    internal Task<EmpireCompleteHumanView?> ReadReplySeatAsync(int empireIndex,int turn,CancellationToken ct)
    {
        if (_loadId==null || _gameId==null || turn<0 || _playerTurn!=turn)
            throw new InvalidDataException("Reply scan is not bound to the current turn.");
        return ReadPlayerViewAsync(empireIndex,false,false,ct,replyProbe:true);
    }

    internal Task<EmpireCompleteHumanView?> ReadToolRefreshAsync(int empireIndex,bool includeHexes,
        CancellationToken ct,EmpireCompleteHumanView previous) =>
        ReadPlayerViewAsync(empireIndex,includeHexes,true,ct,replyProbe:false,previous:previous);

    private async Task<EmpireCompleteHumanView?> ReadPlayerViewAsync(int empireIndex,bool includeHexes,bool fresh,
        CancellationToken ct,bool replyProbe,EmpireCompleteHumanView? previous=null)
    {
        string path = $"/api/v1/empires/{empireIndex}/human-view?includeHexes={includeHexes.ToString().ToLowerInvariant()}&fresh={fresh.ToString().ToLowerInvariant()}";
        // A fresh read is idempotent. Never retry an order on a failed observation.
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                using var resp = await _http.GetAsync(path, ct);
                if (resp.IsSuccessStatusCode)
                {
                    var raw = await resp.Content.ReadAsStringAsync(ct);
                    var view = JsonSerializer.Deserialize<EmpireCompleteHumanView>(raw, ReadOpts);
                    PlayerViewBoundary.Check(view, empireIndex, _gameId);
                    if (_loadId != null && (view!.Meta.LoadId != _loadId ||
                        view.EventsAndNotifications?.PendingNarrativeEvents?.Count>0 && !NarrativeScope.Scoped(view,true) ||
                        !PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion) ||
                        (includeHexes && !view.Map.HexTilesIncluded)))
                        throw new InvalidDataException("Discarded a player frame from a different load or an incomplete map.");
                    if (replyProbe) ReplyFrame.RequireExplicitMeta(raw);
                    // This sidecar can write before the session checks the returned view.
                    if (!PlayerViewBoundary.LiveOwnerConflict(previous,view))
                        Volatile.Read(ref _cultureChoiceTimeline)?.Apply(view);
                    return view;
                }
                if (resp.StatusCode!=HttpStatusCode.ServiceUnavailable)
                {
                    if (replyProbe)throw new InvalidDataException("Rejected compact reply scan.");
                    return null;
                }
            }
            catch (HttpRequestException e) when (!ct.IsCancellationRequested && (!replyProbe || e.StatusCode==null))
            {
                RecordReadError("ReadPlayerViewAsync", e);
            }
            catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
            {
                // Do not retry after a full HttpClient.Timeout (45s); only retry transient 503 / socket resets.
                RecordReadError("ReadPlayerViewAsync.Timeout", ex);
                return null;
            }
            if (!fresh || attempt > 0) return null;
            await Task.Delay(100, ct);
        }
    }

    public async Task<SpectatorGodViewDto?> GetGodViewAsync(bool includeHexes, bool fresh, CancellationToken ct)
    {
        using var resp = await _http.GetAsync(
            $"/api/v1/spectator/god-view?includeHexes={includeHexes.ToString().ToLowerInvariant()}&fresh={fresh.ToString().ToLowerInvariant()}",
            ct);
        if (!resp.IsSuccessStatusCode) return null;
        var raw = await resp.Content.ReadAsStringAsync(ct);
        return JsonSerializer.Deserialize<SpectatorGodViewDto>(raw, ReadOpts);
    }

    // The turn transition can briefly hold the API mutex. Only idempotent GETs can
    // retry a busy snapshot. Keep the session headers and never retry a conflict or a POST.
    private async Task<string> ReadSnapshotJsonAsync(string path, bool retryBusy, CancellationToken ct)
    {
        for (int attempt = 0; ; attempt++)
        {
            try { return await _http.GetStringAsync(path, ct); }
            catch (HttpRequestException ex) when (retryBusy && attempt < 2 &&
                ex.StatusCode == HttpStatusCode.ServiceUnavailable && !ct.IsCancellationRequested)
            {
                await Task.Delay(150 * (attempt + 1), ct);
            }
        }
    }

    public async Task<TelegramFeedDto> GetAllTelegramsAsync(int sinceTurn, CancellationToken ct)
    {
        string? game=_gameId,load=_loadId;
        int turn=_playerTurn;
        if (string.IsNullOrWhiteSpace(game) || string.IsNullOrWhiteSpace(load) ||
            turn<0 || _mailRoster is not int roster || roster<=0)
            throw new InvalidDataException("Missing observer game, load, roster or turn.");
        if (sinceTurn<0 || sinceTurn>turn)throw new ArgumentOutOfRangeException(nameof(sinceTurn));
        var raw = await ReadSnapshotJsonAsync($"/api/v1/diplomacy/telegrams?sinceTurn={sinceTurn}", true, ct);
        var feed = TelegramWire.ReadFeed(raw);
        if (game!=_gameId || load!=_loadId || turn!=_playerTurn || roster!=_mailRoster)
            throw new InvalidDataException("Discarded an expired observer telegram feed.");
        TelegramWire.RequireObserver(feed,game,load,turn,sinceTurn,roster);
        return feed;
    }

    public async Task<GameActionBatchResponse> ExecuteActionsAsync(int empireIndex, GameActionBatchRequest req, CancellationToken ct)
    {
        var response = await PostJsonAsync<GameActionBatchRequest, GameActionBatchResponse>($"/api/v1/empires/{empireIndex}/actions", req, ct);
        if (!PlayerViewBoundary.Matches(empireIndex, req, response) ||
            response.Results.Any(r=>r.ObservedLicenseChange is {} license &&
                (string.IsNullOrEmpty(_gameId) || string.IsNullOrEmpty(_loadId) ||
                 _gameId!=license.GameId || _loadId!=license.LoadId || _playerTurn!=license.Turn) ||
                r.ObservedBuyout is { } purchase &&
                (_gameId!=null && purchase.GameId!=_gameId || _loadId!=null && purchase.LoadId!=_loadId) ||
                r.ObservedDisband is {} removal &&
                (_gameId!=null && removal.GameId!=_gameId || _loadId!=null && removal.LoadId!=_loadId ||
                 _playerTurn>=0 && removal.Turn!=_playerTurn)))
            throw new InvalidDataException("Discarded an unbound order reply. Execution is unconfirmed. Do not retry automatically.");
        RecordActionBatchReceipts(empireIndex, req, response);
        return response;
    }

    public async Task<RoutePreviewResponseDto?> TryPreviewArmyRouteAsync(int empireIndex, RoutePreviewRequestDto req, CancellationToken ct)
    {
        bool Selected()=>_loadId==null || req.LoadId==_loadId && req.ExpectedTurn==_playerTurn &&
            req.Options?.MaxTurns>0 && req.ArmyGuid!=0 && req.ExpectedOriginTileIndex>=0 && req.TargetTileIndex>=0;
        if (req==null || empireIndex<0 || !Selected())return null;
        try
        {
            var json = JsonSerializer.Serialize(req);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            using var resp = await PostPreviewAsync($"/api/v1/empires/{empireIndex}/route-preview", content, ct);
            if (!resp.IsSuccessStatusCode)
            {
                RecordRoutePreviewReceipt(empireIndex, req, null, $"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}");
                return null;
            }
            var raw = await resp.Content.ReadAsStringAsync(ct);
            var reply = JsonSerializer.Deserialize<RoutePreviewResponseDto>(raw, ReadOpts);
            var accepted = Selected() && reply!=null && PlayerViewBoundary.Matches(empireIndex,req,reply) &&
                (req.LoadId==null || RouteDisclosure.Bound(req,reply)) ? reply : null;
            RecordRoutePreviewReceipt(empireIndex, req, accepted ?? reply, accepted == null ? "Unbound or failed route preview." : null);
            return accepted;
        }
        catch (Exception ex)
        {
            RecordRoutePreviewReceipt(empireIndex, req, null, $"{ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    internal async Task<CityActionSitesAnswer?> TryCityActionSitesAsync(CityActionSitesQuery query,
        EmpireCompleteHumanView view,CancellationToken ct)
    {
        bool Current()=>query.Source.Game==_gameId && query.Source.Load==_loadId && query.Source.Turn==_playerTurn;
        if (!query.Bound(view) || !Current())return null;
        try
        {
            using var content=new StringContent(JsonSerializer.Serialize(query),Encoding.UTF8,"application/json");
            using var response=await PostPreviewAsync($"/api/v1/empires/{query.Source.Seat}/city-action-sites",content,ct);
            if (!response.IsSuccessStatusCode)return null;
            var answer=JsonSerializer.Deserialize<CityActionSitesAnswer>(await response.Content.ReadAsStringAsync(ct),ReadOpts);
            return Current() && answer!=null && answer.InScope(query,view) ? answer : null;
        }
        catch(Exception ex) when(ex is HttpRequestException or JsonException or InvalidDataException ||
            ex is TaskCanceledException && !ct.IsCancellationRequested)
        {
            RecordReadError("TryCityActionSitesAsync", ex);
            return null;
        }
    }

    internal bool IsCurrentCursorScope(ArmyCursorSelection req) =>
        req?.Source is { Viewer:>=0 } s && !string.IsNullOrWhiteSpace(s.GameId) && s.GameId==_gameId &&
        !string.IsNullOrWhiteSpace(s.LoadId) && s.LoadId==_loadId && s.Turn==_playerTurn;

    internal async Task<ArmyCursorAnswer?> TryArmyCursorAsync(ArmyCursorSelection req,EmpireCompleteHumanView view,CancellationToken ct,
        Action<string>? onReview=null)
    {
        if(!IsCurrentCursorScope(req) || !req.Bound(view))return null;
        try
        {
            var input=JsonSerializer.Serialize(req);
            using var content=new StringContent(input,Encoding.UTF8,"application/json");
            using var resp=await PostPreviewAsync($"/api/v1/empires/{req.Source.Viewer}/army-cursor",content,ct);
            if(!resp.IsSuccessStatusCode)
            {
                if(onReview!=null && req.Cursor=="Transfer" && resp.StatusCode==HttpStatusCode.Conflict &&
                    resp.Content.Headers.ContentType is { MediaType:"application/json", CharSet:null or "utf-8" } &&
                    resp.Content.Headers.ContentLength is >0 and <=512)
                {
                    var json=await resp.Content.ReadAsStringAsync(ct);
                    if(IsCurrentCursorScope(req) && PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion) &&
                        Tools.TransferReviewFeedback.Read(json,input,req,view) is {} review)onReview(review);
                }
                return null;
            }
            var answer=JsonSerializer.Deserialize<ArmyCursorAnswer>(await resp.Content.ReadAsStringAsync(ct),ReadOpts);
            return answer!=null && answer.InScope(req,view) ? answer : null;
        }
        catch(Exception ex) when(ex is HttpRequestException or JsonException or InvalidDataException ||
            ex is TaskCanceledException && !ct.IsCancellationRequested)
        {
            RecordReadError("TryArmyCursorAsync", ex);
            return null;
        }
    }

    internal async Task<FormationMenu?> TryFormationMenuAsync(FormationSelection req, CancellationToken ct)
    {
        if (req.Viewer < 0 || req.GameId != _gameId || req.LoadId != _loadId || req.Turn != _playerTurn) return null;
        try
        {
            using var content = new StringContent(JsonSerializer.Serialize(req), Encoding.UTF8, "application/json");
            using var resp = await PostPreviewAsync($"/api/v1/empires/{req.Viewer}/formation-menu", content, ct);
            if (!resp.IsSuccessStatusCode) return null;
            var reply = JsonSerializer.Deserialize<FormationMenu>(await resp.Content.ReadAsStringAsync(ct), ReadOpts);
            return reply?.Safe(req)==true ? reply : null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { RecordReadError("TryFormationMenuAsync", ex); return null; }
    }

    internal async Task<MovementRange?> TryMovementRangeAsync(MovementSelection req, CancellationToken ct)
    {
        if (req.Viewer < 0 || req.GameId != _gameId || req.LoadId != _loadId || req.Turn != _playerTurn) return null;
        try
        {
            using var content = new StringContent(JsonSerializer.Serialize(req), Encoding.UTF8, "application/json");
            using var resp = await PostPreviewAsync($"/api/v1/empires/{req.Viewer}/movement-range", content, ct);
            if (!resp.IsSuccessStatusCode) return null;
            var reply = JsonSerializer.Deserialize<MovementRange>(await resp.Content.ReadAsStringAsync(ct), ReadOpts);
            return req.Matches(reply?.Selection) ? reply : null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { RecordReadError("TryMovementRangeAsync", ex); return null; }
    }

    internal async Task<StrikeAnswer?> TryStrikePreviewAsync(StrikeSelection req, CancellationToken ct)
    {
        if (req.Viewer < 0 || req.GameId != _gameId || req.LoadId != _loadId || req.Turn != _playerTurn) return null;
        try
        {
            using var content = new StringContent(JsonSerializer.Serialize(req), Encoding.UTF8, "application/json");
            using var resp = await PostPreviewAsync($"/api/v1/empires/{req.Viewer}/strike-preview", content, ct);
            if (!resp.IsSuccessStatusCode)
            {
                RecordStrikePreviewReceipt(req, null, $"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}");
                return null;
            }
            var reply = JsonSerializer.Deserialize<StrikeAnswer>(await resp.Content.ReadAsStringAsync(ct), ReadOpts);
            var accepted = StrikePreviewRules.Same(req, reply?.Selection) ? reply : null;
            RecordStrikePreviewReceipt(req, accepted ?? reply, accepted == null ? "Unbound or unavailable strike preview." : null);
            return accepted;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { RecordStrikePreviewReceipt(req, null, $"{ex.GetType().Name}: {ex.Message}"); return null; }
    }

    internal async Task<BattleTargetHighlights?> TryBattleTargetsAsync(BattleCellRequest req,CancellationToken ct)
    {
        if (req.Viewer<0 || req.GameId!=_gameId || req.LoadId!=_loadId || req.Turn!=_playerTurn)return null;
        try
        {
            using var content=new StringContent(JsonSerializer.Serialize(req),Encoding.UTF8,"application/json");
            using var resp=await PostPreviewAsync($"/api/v1/empires/{req.Viewer}/battle-targets",content,ct);
            if (!resp.IsSuccessStatusCode)return null;
            var reply=JsonSerializer.Deserialize<BattleTargetHighlights>(await resp.Content.ReadAsStringAsync(ct),ReadOpts);
            return TacticalRules.Same(req,reply?.Cursor?.Selection) ? reply : null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { RecordReadError("TryBattleTargetsAsync", ex); return null; }
    }

    internal async Task<BattleCellResult?> TryBattleCellAsync(BattleCellRequest req, CancellationToken ct)
    {
        if (req.Viewer < 0 || req.GameId != _gameId || req.LoadId != _loadId || req.Turn != _playerTurn) return null;
        try
        {
            using var content = new StringContent(JsonSerializer.Serialize(req), Encoding.UTF8, "application/json");
            using var resp = await PostPreviewAsync($"/api/v1/empires/{req.Viewer}/battle-cell", content, ct);
            if (!resp.IsSuccessStatusCode) return null;
            var reply = JsonSerializer.Deserialize<BattleCellResult>(await resp.Content.ReadAsStringAsync(ct), ReadOpts);
            return TacticalRules.Same(req, reply?.Selection) ? reply : null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { RecordReadError("TryBattleCellAsync", ex); return null; }
    }

    internal async Task<BattleCellResult?[]?> TryBattleCellsBatchAsync(
        IReadOnlyList<BattleCellRequest> requests,
        CancellationToken ct)
    {
        if (requests == null || requests.Count == 0 || requests.Count > Tools.LiveBattleChoices.Size)
            return null;
        var first = requests[0];
        if (first == null || first.Viewer < 0 || first.GameId != _gameId || first.LoadId != _loadId ||
            first.Turn != _playerTurn || first.BattleGuid == 0UL || string.IsNullOrWhiteSpace(first.Phase))
            return null;
        int seat = first.Viewer;
        var batch = new BattleCellBatchRequest { Items = new List<BattleCellRequest>(requests.Count) };
        for (int i = 0; i < requests.Count; i++)
        {
            var req = requests[i];
            if (req == null || req.Viewer != seat || req.GameId != first.GameId || req.LoadId != first.LoadId ||
                req.Turn != first.Turn || req.BattleGuid != first.BattleGuid || req.Phase != first.Phase ||
                req.Round != first.Round || req.BattleTurn != first.BattleTurn)
                return null;
            batch.Items.Add(req);
        }
        try
        {
            using var content = new StringContent(JsonSerializer.Serialize(batch), Encoding.UTF8, "application/json");
            using var resp = await PostPreviewAsync($"/api/v1/empires/{seat}/battle-cells", content, ct);
            if (!resp.IsSuccessStatusCode) return null;
            var reply = JsonSerializer.Deserialize<BattleCellBatchResult>(await resp.Content.ReadAsStringAsync(ct), ReadOpts);
            if (reply?.Items == null || reply.Items.Count != requests.Count)
                return null;
            var results = new BattleCellResult?[requests.Count];
            for (int i = 0; i < requests.Count; i++)
            {
                var item = reply.Items[i];
                results[i] = item != null && TacticalRules.Same(requests[i], item.Selection) ? item : null;
            }
            return results;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { RecordReadError("TryBattleCellsBatchAsync", ex); return null; }
    }

    internal async Task<DiplomaticDetailResponse?> TryDiplomacyDetailsAsync(
        DiplomaticDetailRequest req, EmpireCompleteHumanView view, CancellationToken ct)
    {
        if (req == null || view == null || req.Viewer < 0 || req.GameId != _gameId ||
            req.LoadId != _loadId || req.Turn != _playerTurn)
            return null;
        bool allowed = req.Kind == WarDiplomacyDetailChecks.WarScoreKind
            ? WarDiplomacyDetailChecks.CanQueryWarScore(view, req, out _)
            : req.Kind == WarDiplomacyDetailChecks.MoraleKind
                ? WarDiplomacyDetailChecks.CanQueryMorale(view, req, out _)
                : req.Kind == WarDiplomacyDetailChecks.SharedUnitsKind && WarDiplomacyDetailChecks.CanQuerySharedUnits(view, req, out _);
        if (!allowed) return null;
        try
        {
            using var content = new StringContent(JsonSerializer.Serialize(req), Encoding.UTF8, "application/json");
            using var resp = await PostPreviewAsync($"/api/v1/empires/{req.Viewer}/diplomacy-details", content, ct);
            if (!resp.IsSuccessStatusCode) return null;
            var reply = JsonSerializer.Deserialize<DiplomaticDetailResponse>(await resp.Content.ReadAsStringAsync(ct), ReadOpts);
            return WarDiplomacyDetailChecks.Safe(view, req, reply) ? reply : null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { RecordReadError("TryDiplomacyDetailsAsync", ex); return null; }
    }

    public async Task<NativeCombatQueryResponse?> TryCombatPreviewAsync(
        NativeCombatQueryRequest req,
        EmpireCompleteHumanView view,
        CancellationToken ct)
    {
        if (req == null || view == null || req.Viewer < 0 || req.GameId != _gameId ||
            req.LoadId != _loadId || req.Turn != _playerTurn ||
            !CombatPreviewChecks.ValidRequest(req) || !CombatPreviewChecks.MatchesView(view, req))
            return null;
        try
        {
            using var content = new StringContent(JsonSerializer.Serialize(req), Encoding.UTF8, "application/json");
            using var resp = await PostPreviewAsync($"/api/v1/empires/{req.Viewer}/combat-preview", content, ct);
            if (!resp.IsSuccessStatusCode) return null;
            var reply = JsonSerializer.Deserialize<NativeCombatQueryResponse>(await resp.Content.ReadAsStringAsync(ct), ReadOpts);
            return reply != null && CombatPreviewChecks.SafeResponse(view, view, req, reply) &&
                NativeCombatPreviewPanels.ConsistentLeechFlags(reply) ? reply : null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { RecordReadError("TryCombatPreviewAsync", ex); return null; }
    }

    public async Task<NativeEmpireQueryResponse?> TryEmpirePreviewAsync(
        NativeEmpireQueryRequest req,
        EmpireCompleteHumanView view,
        CancellationToken ct)
    {
        if (req == null || view == null || req.Viewer < 0 || req.GameId != _gameId ||
            req.LoadId != _loadId || req.Turn != _playerTurn ||
            !EmpirePreviewChecks.CanQuery(view, req))
            return null;
        try
        {
            using var content = new StringContent(JsonSerializer.Serialize(req), Encoding.UTF8, "application/json");
            using var resp = await PostPreviewAsync($"/api/v1/empires/{req.Viewer}/empire-preview", content, ct);
            if (!resp.IsSuccessStatusCode) return null;
            var reply = JsonSerializer.Deserialize<NativeEmpireQueryResponse>(await resp.Content.ReadAsStringAsync(ct), ReadOpts);
            return reply != null && EmpirePreviewChecks.SafeResponse(view, view, req, reply) ? reply : null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { RecordReadError("TryEmpirePreviewAsync", ex); return null; }
    }

    public async Task<NativeExtraQueryResponse?> TryExtraPreviewAsync(
        NativeExtraQueryRequest req,
        EmpireCompleteHumanView view,
        CancellationToken ct)
    {
        if (req == null || view == null || !req.Viewer.HasValue || req.Viewer.Value < 0 ||
            req.GameId != _gameId || req.LoadId != _loadId || req.Turn != _playerTurn ||
            !NativeExtrasChecks.CanQuery(view, req))
            return null;
        try
        {
            using var content = new StringContent(JsonSerializer.Serialize(req), Encoding.UTF8, "application/json");
            using var resp = await PostPreviewAsync($"/api/v1/empires/{req.Viewer.Value}/extra-preview", content, ct);
            if (!resp.IsSuccessStatusCode) return null;
            var reply = JsonSerializer.Deserialize<NativeExtraQueryResponse>(await resp.Content.ReadAsStringAsync(ct), ReadOpts);
            return reply != null && NativeExtrasChecks.SafeResponse(view, view, req, reply) ? reply : null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { RecordReadError("TryExtraPreviewAsync", ex); return null; }
    }

    public async Task<ArmyUnitsActionResponseDto?> TryArmyUnitsActionAsync(
        ArmyUnitsActionRequestDto req,
        EmpireCompleteHumanView view,
        CancellationToken ct)
    {
        if (req == null || view?.Meta == null || !req.Viewer.HasValue || req.Viewer.Value < 0 ||
            req.Viewer.Value != view.Meta.EmpireIndex || !req.Turn.HasValue || req.Turn.Value != _playerTurn ||
            req.Turn.Value != view.Meta.Turn || req.GameId != _gameId || req.LoadId != _loadId ||
            req.GameId != view.Meta.GameId || req.LoadId != view.Meta.LoadId ||
            req.ArmyGuid == 0UL || !CombatPreviewChecks.OwnsArmy(view, req.ArmyGuid))
            return null;
        if (req.TargetTileIndex.HasValue &&
            (req.TargetTileIndex.Value < 0 || !CombatPreviewChecks.VisibleTile(view, req.TargetTileIndex.Value)))
            return null;
        try
        {
            using var content = new StringContent(JsonSerializer.Serialize(req), Encoding.UTF8, "application/json");
            using var resp = await PostPreviewAsync($"/api/v1/empires/{req.Viewer.Value}/army-unit-actions", content, ct);
            if (!resp.IsSuccessStatusCode) return null;
            var reply = JsonSerializer.Deserialize<ArmyUnitsActionResponseDto>(await resp.Content.ReadAsStringAsync(ct), ReadOpts);
            if (reply?.Selection == null ||
                reply.Selection.Viewer != req.Viewer ||
                reply.Selection.GameId != req.GameId ||
                reply.Selection.LoadId != req.LoadId ||
                reply.Selection.Turn != req.Turn ||
                reply.Selection.ArmyGuid != req.ArmyGuid ||
                reply.Selection.TargetTileIndex != req.TargetTileIndex)
                return null;
            if (!reply.Succeeded)
                return reply;
            if (reply.ArmyGuid != req.ArmyGuid || reply.TargetTileIndex != req.TargetTileIndex ||
                !reply.SandboxFrame.HasValue || reply.SandboxFrame.Value < view.Meta.SandboxFrame ||
                reply.Units == null)
                return null;
            var ownArmy = FieldIdentity.Army(view, req.ArmyGuid);
            if (ownArmy?.Units == null) return null;
            var seen = new HashSet<ulong>();
            for (int i = 0; i < reply.Units.Count; i++)
            {
                var row = reply.Units[i];
                if (row == null || row.UnitGuid == 0UL || !seen.Add(row.UnitGuid) ||
                    !ownArmy.Units.Exists(u => u != null && u.UnitGuid == row.UnitGuid))
                    return null;
            }
            return reply;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { RecordReadError("TryArmyUnitsActionAsync", ex); return null; }
    }

    public async Task<DistrictPlacementPreviewResponseDto?> TryPreviewDistrictPlacementAsync(
        int empireIndex,
        DistrictPlacementPreviewRequestDto req,
        CancellationToken ct)
    {
        try
        {
            var json = JsonSerializer.Serialize(req);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            using var resp = await PostPreviewAsync($"/api/v1/empires/{empireIndex}/placement-preview", content, ct);
            if (!resp.IsSuccessStatusCode)
            {
                RecordPlacementPreviewReceipt(empireIndex, req, null, $"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}");
                return null;
            }
            var raw = await resp.Content.ReadAsStringAsync(ct);
            var reply = JsonSerializer.Deserialize<DistrictPlacementPreviewResponseDto>(raw, ReadOpts);
            var accepted = PlayerViewBoundary.Matches(empireIndex, req, reply) ? reply : null;
            RecordPlacementPreviewReceipt(empireIndex, req, accepted ?? reply, accepted == null ? "Unbound or rejected placement preview." : null);
            return accepted;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            RecordPlacementPreviewReceipt(empireIndex, req, null, $"{ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Batch 2 (P0-B): read-only pre-battle preview (engine <c>RequestBattlePreview</c>, v1 adjacent attacks).
    /// Returns null only when the HTTP route is unavailable/older bridge; the DTO itself carries
    /// <c>Succeeded=false</c> + <c>UnavailableReason</c> for FoW / adjacency / timeout / engine-rejection failures.
    /// </summary>
    public async Task<BattlePreviewDto?> TryPreviewBattleAsync(
        int empireIndex,
        BattlePreviewRequestDto req,
        CancellationToken ct)
    {
        try
        {
            var json = JsonSerializer.Serialize(req);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            using var resp = await PostPreviewAsync($"/api/v1/empires/{empireIndex}/battle-preview", content, ct);
            if (!resp.IsSuccessStatusCode) return null;
            var raw = await resp.Content.ReadAsStringAsync(ct);
            var reply = JsonSerializer.Deserialize<BattlePreviewDto>(raw, ReadOpts);
            return PlayerViewBoundary.Matches(empireIndex, req, reply) ? reply : null;
        }
        catch (Exception ex)
        {
            RecordReadError("TryPreviewBattleAsync", ex);
            return null;
        }
    }

    /// <summary>
    /// Batch 2 (P0-B): read-only wonder / empire-wide-construction placement preview (engine
    /// <c>RequestEmpireWideConstructionPlacement</c>; implemented by the B2-Wonders bridge orders).
    /// </summary>
    public async Task<WonderPlacementPreviewDto?> TryPreviewWonderPlacementAsync(
        int empireIndex,
        WonderPlacementPreviewRequestDto req,
        CancellationToken ct)
    {
        try
        {
            var json = JsonSerializer.Serialize(req);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            using var resp = await PostPreviewAsync($"/api/v1/empires/{empireIndex}/wonder-placement-preview", content, ct);
            if (!resp.IsSuccessStatusCode) return null;
            var raw = await resp.Content.ReadAsStringAsync(ct);
            var reply = JsonSerializer.Deserialize<WonderPlacementPreviewDto>(raw, ReadOpts);
            return empireIndex >= 0 && reply?.EmpireIndex == empireIndex && reply.DefinitionName == req.DefinitionName &&
                reply.SettlementGuid==req.SettlementGuid && reply.LoadId==req.LoadId && reply.Turn==req.ExpectedTurn ? reply : null;
        }
        catch (Exception ex)
        {
            RecordReadError("TryPreviewWonderPlacementAsync", ex);
            return null;
        }
    }

    /// <summary>
    /// Batch 3 (P1): read-only static definition inspection (engine EffectMapper / descriptor evaluator,
    /// per-game definition cache). Implemented by the B3-EffectMapper bridge endpoint
    /// <c>POST /api/v1/empires/{empireIndex}/inspect-definition</c>.
    /// Returns null only when the HTTP route is unavailable/older bridge; the DTO itself carries
    /// <c>Succeeded=false</c> + <c>FailureReason</c> for viewer/context/timeout/unsupported failures.
    /// This never issues an order and never returns foreign/fogged instance data.
    /// </summary>
    public async Task<DefinitionInspectionDto?> TryInspectDefinitionAsync(
        int empireIndex,
        DefinitionInspectionRequestDto req,
        CancellationToken ct)
    {
        try
        {
            var game = _gameId;
            var load = _loadId;
            int turn = _playerTurn;
            if (empireIndex < 0 || string.IsNullOrWhiteSpace(game) || string.IsNullOrWhiteSpace(load) || turn < 0)
                return null;
            var json = JsonSerializer.Serialize(req);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            using var resp = await PostPreviewAsync($"/api/v1/empires/{empireIndex}/inspect-definition", content, ct);
            if (!resp.IsSuccessStatusCode) return null;
            var raw = await resp.Content.ReadAsStringAsync(ct);
            var reply = JsonSerializer.Deserialize<DefinitionInspectionDto>(raw, ReadOpts);
            return game == _gameId && load == _loadId && turn == _playerTurn &&
                reply?.ViewerEmpireIndex == empireIndex && reply.Turn == turn && reply.SandboxFrame >= 0 &&
                reply.GameId == game && reply.LoadId == load ? reply : null;
        }
        catch (Exception ex)
        {
            RecordReadError("TryInspectDefinitionAsync", ex);
            return null;
        }
    }

    // Static rule definitions are cached by the plugin. Never reuse the envelope:
    // the live era, pollution and minor faction rules can change within a turn.
    public Task<MatchRulesSnapshotDto?> GetMatchRulesAsync(CancellationToken ct) =>
        GetCachedMatchRulesAsync(_gameId,ct);

    public Task<MatchRulesSnapshotDto?> GetCachedMatchRulesAsync(string? expectedGameId, CancellationToken ct) =>
        ReadRulesAsync<MatchRulesSnapshotDto>("/api/v1/match-rules",expectedGameId,
            m=>(m.GameId,m.LoadId,m.ExtractedTurn,m.SandboxFrame,true),ct);

    public Task<EmpireLiveRulesDto?> GetEmpireLiveRulesAsync(int empireIndex,CancellationToken ct) =>
        empireIndex<0 ? Task.FromResult<EmpireLiveRulesDto?>(null) :
        ReadRulesAsync<EmpireLiveRulesDto>($"/api/v1/empires/{empireIndex}/live-rules",_gameId,
            m=>(m.GameId,m.LoadId,m.Turn,m.SandboxFrame,m.EmpireIndex==empireIndex),ct);

    public Task<AllTechnologiesSnapshotDto?> GetAllTechnologiesAsync(int empireIndex, CancellationToken ct) =>
        empireIndex < 0 ? Task.FromResult<AllTechnologiesSnapshotDto?>(null) :
        ReadRulesAsync<AllTechnologiesSnapshotDto>($"/api/v1/empires/{empireIndex}/tech-tree", _gameId,
            m => (m.GameId, m.LoadId, m.Turn, m.SandboxFrame, m.EmpireIndex == empireIndex), ct);

    private async Task<T?> ReadRulesAsync<T>(string url,string? expectedGame,
        Func<T,(string Game,string? Load,int? Turn,int? Frame,bool SeatMatches)> read,CancellationToken ct) where T:class
    {
        var boundGame=_gameId;var boundLoad=_loadId;int boundTurn=_playerTurn;
        long epoch;
        (string? Game,string? Load,int? Turn) observed;
        lock(_ruleGate) { epoch=_rulesEpoch;observed=_lastObserved; }
        string? game=boundGame ?? observed.Game ?? expectedGame;
        string? load=boundLoad ?? observed.Load;
        int? turn=boundLoad!=null ? (int?)boundTurn : observed.Turn;
        bool Current() => epoch==Interlocked.Read(ref _rulesEpoch) && _gameId==boundGame &&
            _loadId==boundLoad && _playerTurn==boundTurn;
        if((expectedGame!=null && game!=expectedGame) || (load!=null && (turn is not int reqTurn || reqTurn<0)))return null;
        for(int attempt=0; ; attempt++)
        {
            try
            {
                if(!Current())return null;
                using var req=new HttpRequestMessage(HttpMethod.Get,url);
                if(load!=null)
                {
                    if(boundLoad==null)req.Headers.Add("X-Arena-Session",load);
                    if(boundGame==null && game!=null)req.Headers.Add("X-Arena-Game",game);
                    req.Headers.Add("X-Arena-Turn",turn!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
                using var resp=await _http.SendAsync(req,ct);
                if(resp.IsSuccessStatusCode)
                {
                    var dto=JsonSerializer.Deserialize<T>(await resp.Content.ReadAsStringAsync(ct),ReadOpts);
                    if(dto==null)return null;
                    var id=read(dto);
                    if(!id.SeatMatches || string.IsNullOrWhiteSpace(id.Game) || (game!=null && id.Game!=game) ||
                       (load!=null && (id.Load!=load || id.Turn!=turn || id.Frame is not >=0)) ||
                       !Current())return null;
                    return dto;
                }
                if((int)resp.StatusCode!=503 || attempt>0)return null;
            }
            catch(OperationCanceledException) when(ct.IsCancellationRequested) { throw; }
            catch(Exception ex) { RecordReadError($"ReadRulesAsync({url})", ex); return null; }
            await Task.Delay(120,ct);
        }
    }

    private async Task<TResp> PostJsonAsync<TReq, TResp>(string path, TReq body, CancellationToken ct) where TResp : new()
    {
        var json = JsonSerializer.Serialize(body);
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using var resp = await _http.PostAsync(path, content, ct);
        var raw = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new HttpRequestException($"POST {path} failed with HTTP {(int)resp.StatusCode}", null, resp.StatusCode);

        return JsonSerializer.Deserialize<TResp>(raw, ReadOpts) ?? new TResp();
    }

    public void Dispose() => _http.Dispose();
}
