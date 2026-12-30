using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HumankindArena.PlayerScope;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Amplitude.Mercury.Sandbox;
using HumankindArena.Contracts;
using Newtonsoft.Json;
using UnityEngine;

namespace HumankindLLMBridge
{
    /// <summary>
    /// High-performance, zero-ACL async HTTP/1.1 server built directly on TcpListener(127.0.0.1:18765)
    /// so it works seamlessly even when Epic Games Launcher starts Humankind.exe non-elevated.
    /// Supports gzip response compression for fast multi-megabyte full-hex state transfer.
    /// </summary>
    internal sealed partial class BridgeHttpServer : IDisposable
    {
        public const int DefaultPort = 18765;
        private const int MaxConcurrentClients = 32;
        private const int ReadTimeoutMs = 5000;
        private const int WriteTimeoutMs = 10000;
        private const int OverloadReplyTimeoutMs = 1000;
        private const int MaxHeaderBytes = 65536;
        private const int MaxBodyBytes = 4 * 1024 * 1024;

        private readonly int _port;
        private readonly DateTimeOffset _startedUtc;
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private readonly SemaphoreSlim _clientSlots = new SemaphoreSlim(MaxConcurrentClients, MaxConcurrentClients);
        private int _activeOverloadRejects;
        private TcpListener _listener;
        private Task _acceptLoop;

        private static readonly JsonSerializerSettings JsonSettings = new JsonSerializerSettings
        {
            Formatting = Formatting.None,
            NullValueHandling = NullValueHandling.Include
        };

        public int Port => _port;
        public bool IsRunning => Volatile.Read(ref _disposed) == 0 && _listener != null;

        public BridgeHttpServer(int port = DefaultPort)
        {
            _port = port;
            _startedUtc = DateTimeOffset.UtcNow;
        }

        public void Start()
        {
            PropertyTitleProvider.Register(EffectMapperAccess.GetPropertyDisplayTitles);
            _listener = new TcpListener(IPAddress.Loopback, _port);
            _listener.Start();
            StartHeavyWorkerPool();
            _acceptLoop = Task.Factory.StartNew(AcceptLoopThread, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            Plugin.Log?.LogInfo($"[BridgeHttp] Listening on http://127.0.0.1:{_port}/api/v1/health");
        }

        private void AcceptLoopThread()
        {
            while (Volatile.Read(ref _disposed) == 0)
            {
                TcpClient client;
                try
                {
                    client = _listener.AcceptTcpClient();
                }
                catch (ObjectDisposedException)
                {
                    CaptureDiagnostics.Unavailable(); break;
                }
                catch (SocketException)
                {
                    if (Volatile.Read(ref _disposed) != 0) break;
                    continue;
                }
                catch (Exception ex)
                {
                    if (Volatile.Read(ref _disposed) == 0)
                        Plugin.Log?.LogWarning($"[BridgeHttp] Accept warning: {ex.Message}");
                    continue;
                }

                if (Volatile.Read(ref _disposed) != 0)
                {
                    TryCloseClient(client);
                    break;
                }

                if (!_clientSlots.Wait(0))
                {
                    if (Interlocked.Increment(ref _activeOverloadRejects) <= MaxConcurrentClients)
                        _ = Task.Run(() => RejectOverloadedClientAsync(client));
                    else
                    {
                        Interlocked.Decrement(ref _activeOverloadRejects);
                        TryCloseClient(client);
                    }
                    continue;
                }

                Interlocked.Increment(ref _activeClients);
                try { _ = Task.Run(() => HandleClientWithSlotAsync(client)); }
                catch
                {
                    try { _clientSlots.Release(); } catch (ObjectDisposedException) { CaptureDiagnostics.Unavailable(); }
                    Interlocked.Decrement(ref _activeClients);
                    TryCloseClient(client);
                }
            }
        }

        private async Task HandleClientWithSlotAsync(TcpClient client)
        {
            try
            {
                await HandleClientAsync(client).ConfigureAwait(false);
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Swallow unexpected escape so fire-and-forget Task.Run never raises unobserved exceptions.
            }
            finally
            {
                try { _clientSlots.Release(); }
                catch (ObjectDisposedException) { CaptureDiagnostics.Unavailable(); }
                Interlocked.Decrement(ref _activeClients);
            }
        }

        private async Task RejectOverloadedClientAsync(TcpClient client)
        {
            try
            {
                using (client)
                using (var stream = client.GetStream())
                {
                    await TryWriteJsonResponseAsync(client, stream, 503, "Service Unavailable",
                        new { error = "Bridge server busy. Retry shortly." }, false, OverloadReplyTimeoutMs).ConfigureAwait(false);
                }
            }
            catch
            {
                TryCloseClient(client);
            }
            finally
            {
                Interlocked.Decrement(ref _activeOverloadRejects);
            }
        }

        private async Task HandleClientAsync(TcpClient client)
        {
            using (client)
            {
                client.ReceiveTimeout = ReadTimeoutMs;
                client.SendTimeout = WriteTimeoutMs;
                using (var stream = client.GetStream())
                {
                    try
                    {
                        var req = await ReadHttpRequestAsync(client, stream).ConfigureAwait(false);
                        if (req == null) return;

                        var (statusCode, statusText, payload) = IsHeavyRoute(req)
                            ? await ExecuteOnHeavyWorkerAsync(req).ConfigureAwait(false)
                            : RouteRequest(req);
                        bool wantsGzip = req.Headers.TryGetValue("accept-encoding", out var enc) &&
                                         enc.IndexOf("gzip", StringComparison.OrdinalIgnoreCase) >= 0;

                        await WriteJsonResponseAsync(client, stream, statusCode, statusText, payload, wantsGzip).ConfigureAwait(false);
                    }
                    catch (HttpProtocolError e)
                    {
                        await TryWriteJsonResponseAsync(client, stream, e.StatusCode, e.StatusText, new { error = e.Message }, false).ConfigureAwait(false);
                    }
                    catch (TimeoutException)
                    {
                        CaptureDiagnostics.Unavailable(); // Stalled or half-open client; socket already closed by timeout guard.
                    }
                    catch (PlayerInputError e)
                    {
                        await TryWriteJsonResponseAsync(client, stream, 400, "Bad Request", new { error = e.Message }, false).ConfigureAwait(false);
                    }
                    catch (Exception e) when (e is JsonException || e is FormatException || e is OverflowException)
                    {
                        await TryWriteJsonResponseAsync(client, stream, 400, "Bad Request", new { error = "Malformed request." }, false).ConfigureAwait(false);
                    }
                    catch (SnapshotSyncHook.SnapshotUnavailableException)
                    {
                        await TryWriteJsonResponseAsync(client, stream, 503, "Service Unavailable",
                            new { error = "Fresh snapshot unavailable. Retry the read." }, false).ConfigureAwait(false);
                    }
                    catch (Exception failure)
                    {
                        // Exclude request content, headers, snapshots and exception text from the log.
                        Plugin.Log?.LogError("[BridgeHttp] HTTP 500 " + failure.GetType().Name);
                        await TryWriteJsonResponseAsync(client, stream, 500, "Internal Server Error",
                            new { error = "Bridge could not complete this request." }, false).ConfigureAwait(false);
                    }
                }
            }
        }

        private (int, string, object) RouteRequest(HttpRequestData req)
        {
            // Pin one load even if the same save is reloaded on the same turn while a request waits.
            bool pinned = req.Headers.TryGetValue("X-Arena-Session", out var load);
            bool preview = req.Headers.TryGetValue("X-Arena-Turn", out var rawTurn);
            int turn = -1;
            if (preview && (!pinned || !int.TryParse(rawTurn, out turn) || turn < 0))
                return (409, "Conflict", new { error = "Missing preview scope." });

            bool Current() => (!pinned || SnapshotSyncHook.MatchesLoad(load)) &&
                (!preview || Amplitude.Mercury.Interop.AI.Snapshots.Game?.Turn == turn);
            if (!Current()) return (409, "Conflict", new { error = "Stale player request." });
            var result = RouteInScope(req);
            if (!Current()) return (409, "Conflict", new { error = "Discarded stale reply." });
            return result;
        }

        private (int, string, object) RouteInScope(HttpRequestData req)
        {
            string path = req.Path.TrimEnd('/');
            if (string.IsNullOrEmpty(path)) path = "/";

            if (req.Method == "GET" && path.Equals("/api/v1/health", StringComparison.OrdinalIgnoreCase))
            {
                var health = new BridgeHealthDto
                {
                    Status = "ok",
                    MainThreadAgeMs = SpectatorHudOverlay.MainThreadAgeMs,
                    PluginVersion = Plugin.PluginVersion, Modules=Plugin.Modules,
                    GameVersion = Plugin.GameVersion,
                    UptimeSeconds = (long)(DateTimeOffset.UtcNow - _startedUtc).TotalSeconds,
                    SandboxState = SandboxManager.IsStarted ? "Started" : "NotStarted",
                    Spectator = SpectatorController.GetConfig(),
                    Render = RenderModeController.GetConfig(),
                    Session = SessionController.GetStatus(),
                    TurnBarrier = LlmTurnBarrierController.GetStatus()
                };
                SnapshotSyncHook.CopyPublicationTo(health);
                health.CanQuitFromMenu = MenuExitPolicy.Responsive(health.MainThreadAgeMs) && MenuExitPolicy.Allows(health.Session, health.TurnBarrier.BarrierEnabled);
                return (200, "OK", health);
            }

            if (req.Method == "GET" && path.Equals("/api/v1/game/overview", StringComparison.OrdinalIgnoreCase))
            {
                if (IsObserverCacheOnly(req))
                    return (200, "OK", SnapshotSyncHook.GetObserverOverview());
                bool fresh = ParseBoolQuery(req.Query, "fresh", false);
                return (200, "OK", SnapshotSyncHook.GetOverview(fresh));
            }

            if (req.Method == "GET" && path.Equals("/api/v1/match-rules", StringComparison.OrdinalIgnoreCase))
            {
                if (req.Headers.TryGetValue("X-Arena-Game", out var rulesMatchId) &&
                    (string.IsNullOrWhiteSpace(rulesMatchId) || !string.Equals(rulesMatchId, SandboxAccess.GameId, StringComparison.Ordinal)))
                    return (409, "Conflict", new { error = "The active match changed." });
                if (!SandboxManager.IsStarted)
                    return (503, "Service Unavailable", new { error = "Game match is not started yet." });
                var rules = MatchRulesExtractor.GetSnapshot();
                if (rules == null || !SnapshotSyncHook.MatchesLoad(rules.LoadId) ||
                    !rules.ExtractedTurn.HasValue || rules.ExtractedTurn!=Amplitude.Mercury.Interop.AI.Snapshots.Game?.Turn ||
                    string.IsNullOrEmpty(rules.GameId) || !string.Equals(rules.GameId, SandboxAccess.GameId, StringComparison.Ordinal))
                    return (503, "Service Unavailable", new { error = "Match rules unavailable." });
                return (200, "OK", rules);
            }

            if (req.Method == "GET" && path.Equals("/api/v1/spectator/config", StringComparison.OrdinalIgnoreCase))
            {
                return (200, "OK", SpectatorController.GetConfig());
            }

            if (req.Method == "POST" && path.Equals("/api/v1/spectator/config", StringComparison.OrdinalIgnoreCase))
            {
                var body = BridgeInput.Body<SpectatorConfigUpdateRequest>(req.Body);
                var updated = SpectatorController.ApplyUpdate(body);
                return (200, "OK", updated);
            }

            if (req.Method == "GET" && path.Equals("/api/v1/render/config", StringComparison.OrdinalIgnoreCase))
            {
                return (200, "OK", RenderModeController.GetConfig());
            }

            if (req.Method == "GET" && path.Equals("/api/v1/localization", StringComparison.OrdinalIgnoreCase))
            {
                return (200, "OK", new
                {
                    currentLanguage = LocalizationResolver.GetCurrentLanguage(),
                    desiredLanguage = LocalizationResolver.DesiredLanguage
                });
            }

            if (req.Method == "POST" && path.Equals("/api/v1/localization", StringComparison.OrdinalIgnoreCase))
            {
                var settings=BridgeInput.Body<Dictionary<string,string>>(req.Body);
                StrictInput.Only(settings,"language");
                string lang=StrictInput.Text(settings,"language");
                var (ok, msg) = LocalizationResolver.RequestSwitchLanguage(lang);
                return ok ? (200, "OK", new { ok, message = msg, desiredLanguage = LocalizationResolver.DesiredLanguage })
                          : (400, "Bad Request", new { ok, error = msg });
            }

            if (req.Method == "POST" && path.Equals("/api/v1/render/config", StringComparison.OrdinalIgnoreCase))
            {
                var body = BridgeInput.Body<RenderConfigUpdateRequest>(req.Body);
                return (200, "OK", RenderModeController.ApplyUpdate(body));
            }

            if (req.Method == "GET" && path.Equals("/api/v1/session/status", StringComparison.OrdinalIgnoreCase))
            {
                return (200, "OK", SessionController.GetStatus());
            }

            if (req.Method == "GET" && path.Equals("/api/v1/session/lobby-choices", StringComparison.OrdinalIgnoreCase))
            {
                if (req.Headers.ContainsKey("X-Arena-Session") || req.Headers.ContainsKey("X-Arena-Game") ||
                    req.Headers.ContainsKey("X-Arena-Turn") || !SessionController.TryLobbyChoices(out var choices))
                    return (409, "Conflict", new { error = "The idle menu has no available lobby choices." });
                return (200,"OK",choices);
            }

            if (req.Method == "GET" && path.Equals("/api/v1/session/saves", StringComparison.OrdinalIgnoreCase))
            {
                return (200, "OK", SessionController.ListSaves());
            }

            if (req.Method == "POST" && path.Equals("/api/v1/session/load-save", StringComparison.OrdinalIgnoreCase))
            {
                var body = BridgeInput.Body<SessionLoadSaveRequest>(req.Body);
                var answer=SessionController.RequestLoadSave(body);
                return answer.Accepted ? (200,"OK",answer) : (400,"Bad Request",answer);
            }

            if (req.Method == "POST" && path.Equals("/api/v1/session/new-game", StringComparison.OrdinalIgnoreCase))
            {
                var body = BridgeInput.Body<SessionNewGameRequest>(req.Body);
                var answer=SessionController.RequestNewGame(body);
                return answer.Accepted ? (200,"OK",answer) : (400,"Bad Request",answer);
            }

            if (req.Method == "POST" && path.Equals("/api/v1/session/save-game", StringComparison.OrdinalIgnoreCase))
            {
                var body = BridgeInput.Body<SessionSaveGameRequest>(req.Body);
                var answer=SessionController.RequestSaveGame(body);
                return answer.Accepted ? (200,"OK",answer) : (400,"Bad Request",answer);
            }

            // Host lifecycle only. A quit cannot load, save, or end a running match.
            if (req.Method == "POST" && path.Equals("/api/v1/session/quit-game", StringComparison.OrdinalIgnoreCase))
            {
                if (req.Headers.ContainsKey("origin") ||
                    !req.Headers.TryGetValue("x-arena-command", out var command) || command != "quit-idle" ||
                    !req.Headers.TryGetValue("host", out var host) || host != "127.0.0.1:" + _port)
                    return (403, "Forbidden", new { Accepted = false });
                return (200, "OK", new { Accepted = SessionController.RequestQuitFromMenu() });
            }

            if (req.Method == "POST" && path.Equals("/api/v1/session/leave-game", StringComparison.OrdinalIgnoreCase))
            {
                if (req.Headers.ContainsKey("origin"))return (403,"Forbidden",new { Accepted=false });
                if (req.Headers.TryGetValue("X-Arena-Scenario",out var setup))
                {
                    if (req.Headers.ContainsKey("origin") || !ExperimentFiles.ValidId(setup) ||
                        !req.Headers.TryGetValue("x-arena-command",out var purpose) || purpose!="discard-held" ||
                        !req.Headers.TryGetValue("host",out var targetHost) || targetHost!="127.0.0.1:"+_port ||
                        !req.Headers.TryGetValue("X-Arena-Session",out var expectedLoad))
                        return (403,"Forbidden",new { Accepted=false });
                    return (200,"OK",SessionController.RequestLeaveGame(setup,expectedLoad));
                }
                return (200, "OK", SessionController.RequestLeaveGame());
            }

            if (req.Method == "GET" && path.Equals("/api/v1/spectator/god-view", StringComparison.OrdinalIgnoreCase))
            {
                bool includeHexes = ParseBoolQuery(req.Query, "includeHexes", false);
                var god = IsObserverCacheOnly(req)
                    ? SnapshotSyncHook.GetObserverGodView(includeHexes)
                    : SnapshotSyncHook.GetGodView(includeHexes, ParseBoolQuery(req.Query, "fresh", false));
                if (god == null)
                    return (503, "Service Unavailable", new { error = "Game match is not started yet." });
                return (200, "OK", god);
            }

            if (req.Method == "GET" && path.Equals("/api/v1/turn-barrier/status", StringComparison.OrdinalIgnoreCase))
            {
                return (200, "OK", BuildTurnBarrierStatusWithBattleAck());
            }

            if (req.Method == "GET" && path.Equals("/api/v1/turn-barrier/config", StringComparison.OrdinalIgnoreCase))
            {
                return (200, "OK", LlmTurnBarrierController.GetConfig());
            }

            if (req.Method == "POST" && path.Equals("/api/v1/turn-barrier/config", StringComparison.OrdinalIgnoreCase))
            {
                var body = BridgeInput.Body<TurnBarrierConfigUpdateRequest>(req.Body);
                return (200, "OK", LlmTurnBarrierController.ApplyConfig(body));
            }

            if (req.Method == "POST" && path.Equals("/api/v1/turn-barrier/battle-ack-config", StringComparison.OrdinalIgnoreCase))
            {
                return HandleBattleAckConfigUpdate(req);
            }

            if (req.Method == "GET" && path.Equals("/api/v1/diplomacy/telegrams", StringComparison.OrdinalIgnoreCase))
            {
                return (200, "OK", DiplomaticTelegramBus.GetRequestedFeed(req.Query));
            }

            if (req.Method == "POST" && path.Equals("/api/v1/diplomacy/telegrams", StringComparison.OrdinalIgnoreCase))
            {
                // Sending is a state change even though no simulation ticket is created.
                if (!req.Headers.TryGetValue("X-Arena-Game",out var mailGame) ||
                    string.IsNullOrEmpty(mailGame) || mailGame!=SandboxAccess.GameId ||
                    !req.Headers.TryGetValue("X-Arena-Session",out var mailLoad) ||
                    !req.Headers.TryGetValue("X-Arena-Turn",out var mailTurn) ||
                    !int.TryParse(mailTurn,out int expectedMailTurn) || expectedMailTurn<0)
                    return (409,"Conflict",new { error="The current game, load and turn are required to send a telegram." });
                var body = BridgeInput.Body<SendTelegramRequest>(req.Body);
                var (ok, msg, tg) = DiplomaticTelegramBus.SendTelegram(body, expectedMailTurn, mailLoad, out bool contactBusy);
                if (!ok) return (contactBusy ? 503 : 400, contactBusy ? "Service Unavailable" : "Bad Request", new { error = msg });
                return (200, "OK", tg);
            }

            // /api/v1/empires/{id}/(human-view|actions|scratchpad)
            if (path.StartsWith("/api/v1/empires/", StringComparison.OrdinalIgnoreCase))
            {
                // Host-pinned match identity on all player requests, including read-only previews.
                if (req.Headers.TryGetValue("X-Arena-Game", out var matchId) &&
                    (string.IsNullOrWhiteSpace(matchId) || !string.Equals(matchId, SandboxAccess.GameId, StringComparison.Ordinal)))
                    return (409, "Conflict", new { error = "The active match changed." });
                var parts = path.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
                // ["api", "v1", "empires", "{id}", "{action}"]
                if (parts.Length == 5 && int.TryParse(parts[3], out int empireIdx))
                {
                    if (empireIdx<0 || !SpectatorController.SeatList().Contains(empireIdx))
                        return (404,"Not Found",new {error="Player unavailable."});
                    if (req.Method=="POST" && (!req.Headers.ContainsKey("X-Arena-Session") || !req.Headers.ContainsKey("X-Arena-Game")))
                        return (409,"Conflict",new {error="Pin the current game and load before using a player tool."});
                    if (req.Method == "GET" && parts[4].Equals("human-view", StringComparison.OrdinalIgnoreCase))
                    {
                        bool includeHexes = ParseBoolQuery(req.Query, "includeHexes", true);
                        var view = SeatReadProjection.HumanView(empireIdx, IsObserverCacheOnly(req),
                            () => SnapshotSyncHook.GetEmpireHumanView(empireIdx, includeHexes, ParseBoolQuery(req.Query, "fresh", false)),
                            () => SnapshotSyncHook.GetObserverEmpireHumanView(empireIdx, includeHexes),
                            SnapshotSyncHook.MatchesLoad);
                        if (empireIdx < 0 || view?.Meta == null || view.Meta.EmpireIndex != empireIdx ||
                            string.IsNullOrEmpty(view.Meta.GameId) || view.Meta.GameId != SandboxAccess.GameId)
                            return (404, "Not Found", new { error = "Player view unavailable." });
                        return (200, "OK", view);
                    }

                    if (req.Method == "GET" && parts[4].Equals("live-rules", StringComparison.OrdinalIgnoreCase))
                    {
                        var liveRules = EmpireLiveRulesFacts.Extract(empireIdx);
                        if (liveRules == null || liveRules.EmpireIndex != empireIdx ||
                            !SnapshotSyncHook.MatchesLoad(liveRules.LoadId) || !liveRules.Turn.HasValue ||
                            liveRules.Turn!=Amplitude.Mercury.Interop.AI.Snapshots.Game?.Turn ||
                            string.IsNullOrEmpty(liveRules.GameId) || !string.Equals(liveRules.GameId, SandboxAccess.GameId, StringComparison.Ordinal))
                            return (503, "Service Unavailable", new { error = "Live empire rules unavailable." });
                        return (200, "OK", liveRules);
                    }

                    if (req.Method == "GET" && parts[4].Equals("tech-tree", StringComparison.OrdinalIgnoreCase))
                        return HandleTechTree(empireIdx, req);

                    if (req.Method == "POST" && parts[4].Equals("actions", StringComparison.OrdinalIgnoreCase))
                    {
                        var body = BridgeInput.Body<GameActionBatchRequest>(req.Body);
                        if (!body.ExpectedTurn.HasValue || body.Commands==null || body.Commands.Count==0 ||
                            body.Commands.Any(c=>c==null || string.IsNullOrWhiteSpace(c.ActionType) || c.Parameters==null) ||
                            body.Commands.Select((c,i)=>string.IsNullOrEmpty(c.ActionId)?$"cmd-{i+1}":c.ActionId).Distinct().Count()!=body.Commands.Count)
                            throw new PlayerInputError("Supply the turn and explicit commands with distinct action IDs.");
                        if (!PendingChoiceBatch.Distinct(body.Commands))
                            throw new PlayerInputError("Submit one explicit choice per event.");
                        using (var witness=req.Query.Count==0 && req.Headers.ContainsKey(SiegeExperimentFiles.Header)
                            ? OperatorSiegeWitness.Enter(req.Headers,req.Path,_port,req.Body,body,empireIdx) : null)
                        {
                            var answer=OrderExecutor.ExecuteBatch(empireIdx,body,
                                req.Headers.TryGetValue("X-Arena-Session",out var expectedLoad)?expectedLoad:null);
                            witness?.Publish(answer);
                            return (200,"OK",answer);
                        }
                    }

                    if (req.Method == "POST" && parts[4].Equals("route-preview", StringComparison.OrdinalIgnoreCase))
                    {
                        var body = BridgeInput.Body<RoutePreviewRequestDto>(req.Body);
                        if (body.ExpectedTurn==null || body.ExpectedOriginTileIndex<0 || body.TargetTileIndex<0 ||
                            body.ArmyGuid==0 || body.Options?.MaxTurns is null or <=0 || string.IsNullOrEmpty(body.LoadId))
                            throw new PlayerInputError("Supply army, origin, destination, current load, turn and a positive search horizon.");
                        if (!req.Headers.TryGetValue("X-Arena-Session", out var routeLoad) || routeLoad != body.LoadId ||
                            !req.Headers.TryGetValue("X-Arena-Turn", out var routeTurn) ||
                            routeTurn != body.ExpectedTurn.Value.ToString(System.Globalization.CultureInfo.InvariantCulture))
                            return (409, "Conflict", new { error = "Player scope required." });
                        return (200, "OK", OrderExecutor.PreviewArmyRoute(empireIdx, body));
                    }

                    if (req.Method == "POST" && parts[4].Equals("placement-preview", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!req.Headers.TryGetValue("X-Arena-Game", out var game) || !req.Headers.TryGetValue("X-Arena-Session", out var load) ||
                            !req.Headers.TryGetValue("X-Arena-Turn", out var bound)) return (409, "Conflict", new { error = "Player scope required." });
                        var body = BridgeInput.Body<DistrictPlacementPreviewRequestDto>(req.Body);
                        if (!ValidatePlacementPreviewScope(empireIdx, body, game, load, bound))
                            return (409, "Conflict", new { error = "Player scope required." });
                        return (200, "OK", OrderExecutor.PreviewDistrictPlacement(empireIdx, body));
                    }

                    if (req.Method == "POST" && parts[4].Equals("city-action-sites", StringComparison.OrdinalIgnoreCase))
                    {
                        var body=BridgeInput.Body<CityActionSitesQuery>(req.Body);
                        var source=body.Source;
                        if (source?.Valid(empireIdx)!=true ||
                            !req.Headers.TryGetValue("X-Arena-Game",out var game) || game!=source.Game ||
                            !req.Headers.TryGetValue("X-Arena-Session",out var load) || load!=source.Load ||
                            !req.Headers.TryGetValue("X-Arena-Turn",out var actionTurn) ||
                            actionTurn!=source.Turn.ToString(System.Globalization.CultureInfo.InvariantCulture))
                            return (409,"Conflict",new { error="Player scope required." });
                        var answer=OrderExecutor.PreviewCityActionSites(empireIdx,body);
                        if (answer==null)return (409,"Conflict",new { error="No current visible selection." });
                        return (200,"OK",answer);
                    }

                    if (req.Method == "POST" && parts[4].Equals("army-cursor", StringComparison.OrdinalIgnoreCase))
                    {
                        var cell=BridgeInput.Body<ArmyCursorSelection>(req.Body);
                        var source=cell.Source;
                        if (source==null || source.Viewer!=empireIdx ||
                            !req.Headers.TryGetValue("X-Arena-Game",out var game) || game!=source.GameId ||
                            !req.Headers.TryGetValue("X-Arena-Session",out var load) || load!=source.LoadId ||
                            !req.Headers.TryGetValue("X-Arena-Turn",out var bound) ||
                            bound!=source.Turn.ToString(System.Globalization.CultureInfo.InvariantCulture))
                            return (409, "Conflict", new { error = "Player scope required." });
                        object conflict=null;
                        var answer=OrderExecutor.PreviewArmyCursor(empireIdx,cell,(review,frame,observation)=>
                            conflict=new { error=TransferRosterReview.Conflict,review,frame,observation,
                                binding=TransferRosterReview.Digest(req.Body,review,frame,observation) });
                        if(answer==null)return (409,"Conflict",conflict??new { error=TransferRosterReview.Conflict });
                        return (200,"OK",answer);
                    }

                    if (req.Method == "POST" && parts[4].Equals("formation-menu", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!req.Headers.ContainsKey("X-Arena-Game") || !req.Headers.ContainsKey("X-Arena-Session") ||
                            !req.Headers.ContainsKey("X-Arena-Turn")) return (409, "Conflict", new { error = "Player scope required." });
                        var cell = BridgeInput.Body<FormationSelection>(req.Body);
                        return (200, "OK", OrderExecutor.InspectFormation(empireIdx, cell));
                    }

                    if (req.Method == "POST" && parts[4].Equals("movement-range", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!req.Headers.ContainsKey("X-Arena-Game") || !req.Headers.ContainsKey("X-Arena-Session") ||
                            !req.Headers.ContainsKey("X-Arena-Turn")) return (409, "Conflict", new { error = "Player scope required." });
                        var cell = BridgeInput.Body<MovementSelection>(req.Body);
                        return (200, "OK", OrderExecutor.GetMovementRange(empireIdx, cell));
                    }

                    if (req.Method == "POST" && parts[4].Equals("strike-preview", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!req.Headers.ContainsKey("X-Arena-Game") || !req.Headers.ContainsKey("X-Arena-Session") ||
                            !req.Headers.ContainsKey("X-Arena-Turn")) return (409, "Conflict", new { error = "Player scope required." });
                        var cell = BridgeInput.Body<StrikeSelection>(req.Body);
                        return (200, "OK", OrderExecutor.PreviewStrike(empireIdx, cell));
                    }

                    if (req.Method == "POST" && (parts[4].Equals("battle-cell", StringComparison.OrdinalIgnoreCase) ||
                        parts[4].Equals("battle-targets", StringComparison.OrdinalIgnoreCase)))
                        return HandleBattleCellOrTargets(empireIdx, req,
                            parts[4].Equals("battle-targets", StringComparison.OrdinalIgnoreCase));

                    if (req.Method == "POST" && parts[4].Equals("battle-cells", StringComparison.OrdinalIgnoreCase))
                        return HandleBattleCellsBatch(empireIdx, req);

                    if (req.Method == "POST" && parts[4].Equals("diplomacy-details", StringComparison.OrdinalIgnoreCase))
                    {
                        var body = BridgeInput.Body<DiplomaticDetailRequest>(req.Body);
                        if (body == null || body.Viewer != empireIdx ||
                            !req.Headers.TryGetValue("X-Arena-Game", out var game) || game != body.GameId ||
                            !req.Headers.TryGetValue("X-Arena-Session", out var load) || load != body.LoadId ||
                            !req.Headers.TryGetValue("X-Arena-Turn", out var bound) ||
                            bound != body.Turn.ToString(System.Globalization.CultureInfo.InvariantCulture))
                            return (409, "Conflict", new { error = "Player scope required." });
                        var answer = OrderExecutor.InspectDiplomacyDetails(empireIdx, body);
                        if (answer == null) return (409, "Conflict", new { error = "Diplomacy details unavailable." });
                        return (200, "OK", answer);
                    }

                    if (req.Method == "POST" && parts[4].Equals("combat-preview", StringComparison.OrdinalIgnoreCase))
                    {
                        var body = BridgeInput.Body<NativeCombatQueryRequest>(req.Body);
                        if (body == null || body.Viewer != empireIdx ||
                            !req.Headers.TryGetValue("X-Arena-Game", out var game) || game != body.GameId ||
                            !req.Headers.TryGetValue("X-Arena-Session", out var load) || load != body.LoadId ||
                            !req.Headers.TryGetValue("X-Arena-Turn", out var bound) ||
                            bound != body.Turn.ToString(System.Globalization.CultureInfo.InvariantCulture))
                            return (409, "Conflict", new { error = "Player scope required." });
                        var answer = OrderExecutor.InspectCombatPreview(empireIdx, body);
                        if (answer == null) return (409, "Conflict", new { error = "Combat preview unavailable." });
                        return (200, "OK", answer);
                    }

                    if (req.Method == "POST" && parts[4].Equals("empire-preview", StringComparison.OrdinalIgnoreCase))
                    {
                        var body = BridgeInput.Body<NativeEmpireQueryRequest>(req.Body);
                        if (body == null || body.Viewer != empireIdx ||
                            !req.Headers.TryGetValue("X-Arena-Game", out var game) || game != body.GameId ||
                            !req.Headers.TryGetValue("X-Arena-Session", out var load) || load != body.LoadId ||
                            !req.Headers.TryGetValue("X-Arena-Turn", out var bound) ||
                            bound != body.Turn.ToString(System.Globalization.CultureInfo.InvariantCulture))
                            return (409, "Conflict", new { error = "Player scope required." });
                        var answer = OrderExecutor.InspectEmpirePreview(empireIdx, body);
                        if (answer == null) return (409, "Conflict", new { error = "Empire preview unavailable." });
                        return (200, "OK", answer);
                    }

                    if (req.Method == "POST" && parts[4].Equals("extra-preview", StringComparison.OrdinalIgnoreCase))
                    {
                        var body = BridgeInput.Body<NativeExtraQueryRequest>(req.Body);
                        if (body == null || !body.Viewer.HasValue || body.Viewer.Value != empireIdx ||
                            !body.Turn.HasValue ||
                            !req.Headers.TryGetValue("X-Arena-Game", out var game) || game != body.GameId ||
                            !req.Headers.TryGetValue("X-Arena-Session", out var load) || load != body.LoadId ||
                            !req.Headers.TryGetValue("X-Arena-Turn", out var bound) ||
                            bound != body.Turn.Value.ToString(System.Globalization.CultureInfo.InvariantCulture))
                            return (409, "Conflict", new { error = "Player scope required." });
                        var answer = OrderExecutor.InspectExtraPreview(empireIdx, body);
                        if (answer == null) return (409, "Conflict", new { error = "Extra preview unavailable." });
                        return (200, "OK", answer);
                    }

                    if (req.Method == "POST" && parts[4].Equals("army-unit-actions", StringComparison.OrdinalIgnoreCase))
                    {
                        var body = BridgeInput.Body<ArmyUnitsActionRequestDto>(req.Body);
                        if (body == null || !body.Viewer.HasValue || body.Viewer.Value != empireIdx ||
                            !body.Turn.HasValue ||
                            !req.Headers.TryGetValue("X-Arena-Game", out var game) || game != body.GameId ||
                            !req.Headers.TryGetValue("X-Arena-Session", out var load) || load != body.LoadId ||
                            !req.Headers.TryGetValue("X-Arena-Turn", out var bound) ||
                            bound != body.Turn.Value.ToString(System.Globalization.CultureInfo.InvariantCulture))
                            return (409, "Conflict", new { error = "Player scope required." });
                        var answer = OrderExecutor.InspectArmyUnitsAction(empireIdx, body);
                        if (answer == null) return (409, "Conflict", new { error = "Army unit actions unavailable." });
                        return (200, "OK", answer);
                    }

                    // Batch 2 (P0-B): read-only pre-battle preview (engine RequestBattlePreview with optional player cursor path).
                    // No order is posted; failures are encoded inside BattlePreviewDto (Succeeded=false + UnavailableReason).
                    if (req.Method == "POST" && parts[4].Equals("battle-preview", StringComparison.OrdinalIgnoreCase))
                    {
                        var body = BridgeInput.Body<BattlePreviewRequestDto>(req.Body);
                        if (body == null || body.ExpectedTurn < 0 ||
                            !req.Headers.TryGetValue("X-Arena-Game", out var bpGame) || bpGame != body.ExpectedGameId ||
                            !req.Headers.TryGetValue("X-Arena-Session", out var bpLoad) || bpLoad != body.ExpectedLoadId ||
                            !req.Headers.TryGetValue("X-Arena-Turn", out var bpTurn) ||
                            bpTurn != body.ExpectedTurn.ToString(System.Globalization.CultureInfo.InvariantCulture))
                            return (409, "Conflict", new { error = "Player scope required." });
                        return (200, "OK", BattlePreviewOrders.PreviewBattle(empireIdx, body));
                    }

                    // Batch 2 (P0-B): read-only wonder / empire-wide-construction placement preview
                    // (engine RequestEmpireWideConstructionPlacement, implemented by B2-Wonders).
                    if (req.Method == "POST" && parts[4].Equals("wonder-placement-preview", StringComparison.OrdinalIgnoreCase))
                    {
                        var body = BridgeInput.Body<WonderPlacementPreviewRequestDto>(req.Body);
                        if (body.ExpectedTurn==null || body.SettlementGuid==null || string.IsNullOrEmpty(body.LoadId) ||
                            string.IsNullOrWhiteSpace(body.DefinitionName))throw new PlayerInputError("Choose a current placement and settlement scope.");
                        if (!req.Headers.TryGetValue("X-Arena-Session", out var wpLoad) || wpLoad != body.LoadId ||
                            !req.Headers.TryGetValue("X-Arena-Turn", out var wpTurn) ||
                            wpTurn != body.ExpectedTurn.Value.ToString(System.Globalization.CultureInfo.InvariantCulture))
                            return (409, "Conflict", new { error = "Player scope required." });
                        return (200, "OK", WonderPlacementPreviewOrders.TryPreview(empireIdx, body));
                    }

                    // Batch 3 (P1): read-only definition inspection (static game definitions via the human-UI
                    // EffectMapper tooltip evaluators). Never issues an order; failures are encoded inside the
                    // fail-closed DefinitionInspectionDto (Succeeded=false + FailureReason).
                    if (req.Method == "POST" && parts[4].Equals("inspect-definition", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!req.Headers.TryGetValue("X-Arena-Turn", out var turnHeader) ||
                            !int.TryParse(turnHeader, out int definitionTurn) || definitionTurn < 0)
                            return (409, "Conflict", new { error = "The current player turn is required." });
                        var body = BridgeInput.Body<DefinitionInspectionRequestDto>(req.Body);
                        if (!DefinitionInspector.TryBegin(empireIdx, matchId, req.Headers["X-Arena-Session"],
                            definitionTurn, out var scope))
                            return (503, "Service Unavailable", new { error = "Current definition frame unavailable." });
                        return (200, "OK", DefinitionInspector.Inspect(scope, body));
                    }

                    if (req.Method == "GET" && parts[4].Equals("scratchpad", StringComparison.OrdinalIgnoreCase))
                    {
                        return (200, "OK", DiplomaticTelegramBus.GetScratchpad(empireIdx));
                    }

                    if (req.Method == "POST" && parts[4].Equals("scratchpad", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!req.Headers.TryGetValue("X-Arena-Session", out var padLoad) || !SnapshotSyncHook.MatchesLoad(padLoad) ||
                            !req.Headers.TryGetValue("X-Arena-Turn", out var padTurnRaw) || !int.TryParse(padTurnRaw, out int padTurn) ||
                            padTurn < 0 || Amplitude.Mercury.Interop.AI.Snapshots.Game?.Turn != padTurn)
                            return (409, "Conflict", new { error = "Current load and turn are required to update scratchpad." });
                        var body = BridgeInput.Body<UpdateScratchpadRequest>(req.Body);
                        return (200, "OK", DiplomaticTelegramBus.UpdateScratchpad(
                            empireIdx, padTurn, body.StrategicGoals, body.GrudgeAndPromiseLedger, body.TurnNote));
                    }
                }
            }

            return (404, "Not Found", new { error = $"Unknown endpoint: {req.Method} {req.Path}" });
        }

        private static bool ParseBoolQuery(Dictionary<string,string> query,string key,bool missing)
        {
            if (!query.TryGetValue(key,out var value))return missing;
            if (value=="1" || value=="0")return value=="1";
            return StrictInput.Flag(query,key);
        }

        private static bool IsObserverCacheOnly(HttpRequestData req)
        {
            if (ParseBoolQuery(req.Query, "cacheOnly", false))
                return true;
            return req.Headers.TryGetValue("X-Arena-Observer", out var obs) && obs == "1";
        }

        public void Dispose()
        {
            DisposeServer();
        }

        private sealed class HttpProtocolError : Exception
        {
            public int StatusCode { get; }
            public string StatusText { get; }

            public HttpProtocolError(int statusCode, string statusText, string message) : base(message)
            {
                StatusCode = statusCode;
                StatusText = statusText;
            }
        }

        private sealed class HttpRequestData
        {
            public string Method { get; set; }
            public string Path { get; set; }
            public Dictionary<string, string> Query { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, string> Headers { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public string Body { get; set; }
        }
    }
}
