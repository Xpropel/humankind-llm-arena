using System.Net;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>Host-only verification. No spectator endpoint, model calls, orders, or transcript writes.</summary>
internal static partial class LivePlayerAudit
{
    internal const string Usage = "audit-live [--new-game] [--check-tools] [--timeout 180] [--samples 2] [--require-next-turn]\n  audit-live placement --seat N [--city ID] [--definition NAME] [--x X --y Y] [--overbuild]";
    private const string Version = ArenaRelease.Current;

    private sealed record Options(bool NewGame, bool NextTurn, bool CheckTools, int Samples, int Timeout)
    {
        public static Options Parse(string[] args)
        {
            bool start = false, next = false, tools = false;
            int samples = 2, seconds = 180;
            var seen = new HashSet<string>();
            for (int i = 0; i < args.Length; i++)
            {
                if (!seen.Add(args[i])) throw new ArgumentException(Usage);
                switch (args[i])
                {
                    case "--new-game": start = true; break;
                    case "--check-tools": tools = true; break;
                    case "--require-next-turn": next = true; break;
                    case "--timeout" when i + 1 < args.Length && int.TryParse(args[i + 1], out seconds):
                    case "--samples" when i + 1 < args.Length && int.TryParse(args[i + 1], out samples):
                        i++;
                        break;
                    default: throw new ArgumentException(Usage);
                }
            }
            if (seconds is < 1 or > 86400 || samples < (next ? 2 : 1)) throw new ArgumentException(Usage);
            return new(start, next, tools, samples, seconds);
        }
    }

    public static async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        using var bridge = new BridgeApiClient(new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        }) { BaseAddress = new Uri("http://127.0.0.1:18765"), Timeout = TimeSpan.FromSeconds(45) });
        if (args.Length>0 && args[0]=="placement")
            return await AuditPlacementAsync(bridge,args[1..],Console.Out,ct);
        return await CheckAsync(bridge, args, Console.Out, ct);
    }

    // Only print our own diagnostics. Session errors, prompts, game IDs and telegram bodies stay local.
    private sealed class AuditFailure(string reason) : Exception(reason) { }
    internal static async Task<int> CheckAsync(BridgeApiClient bridge, string[] args, TextWriter output,
        CancellationToken ct, int pauseMs = 600)
    {
        var options = Options.Parse(args);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(options.Timeout));
        try
        {
            await ObserveAsync(bridge, options, output, pauseMs, deadline.Token);
            output.WriteLine("[audit-live] PASS");
            return 0;
        }
        catch (OperationCanceledException)
        {
            output.WriteLine(ct.IsCancellationRequested ? "[audit-live] cancelled" : "[audit-live] timed out before verification.");
        }
        catch (AuditFailure ex) { output.WriteLine("[audit-live] FAIL " + ex.Message); }
        catch (Exception ex) { output.WriteLine($"[audit-live] FAIL {ex.GetType().Name} while checking the player feed."); }
        return 1;
    }

    private static async Task ObserveAsync(BridgeApiClient bridge, Options options, TextWriter output,
        int pauseMs, CancellationToken ct)
    {
        var previous = new Dictionary<int, Measurement>();
        var manuals = new ManualRepository();
        bool requested = false;
        int[]? boundSeats = null;
        int turn = -1, samples = 0;
        int toolRetryRecoveries = 0, toolFirstAttemptFailures = 0;
        int sampleAttempts = 0, discardedSamples = 0;
        string last = "";
        void Status(string value)
        {
            if (last != value) output.WriteLine($"[audit-live] {value}");
            last = value;
        }

        int lastRosterRetry = -1;
        for (int poll = 0; samples < options.Samples; poll++)
        {
            if (poll != 0) await Task.Delay(pauseMs, ct);
            var health = await bridge.TryGetHealthAsync(ct);
            ct.ThrowIfCancellationRequested();
            if (health == null)
            {
                if (requested || boundSeats != null) throw new AuditFailure("Bridge disconnected.");
                Status("Waiting for the local bridge.");
                continue;
            }
            if (health.PluginVersion != Version || health.Status != "ok")
                throw new AuditFailure($"A healthy bridge v{Version} is required.");
            var session = health.Session ?? throw new AuditFailure("Missing session state.");
            if (options.NewGame && !requested)
            {
                if (health.IsInGame || session.SandboxStarted ||
                    session.RuntimeState is "RuntimeState_Staging" or "RuntimeState_InGame" ||
                    session.LastSessionAction is "NewGameRequested" or "OpeningNewGameLobby" or "LoadSaveRequested")
                    throw new AuditFailure("Refusing to replace a running or pending match.");
                if (session.RuntimeState != "RuntimeState_OutGame" || session.LoadingScreenVisible)
                {
                    Status($"Bridge v{Version} ready. Waiting for an idle menu.");
                    continue;
                }
                // This is the only write. The bridge repeats the menu guard on the Unity main thread.
                requested = true;
                var start = await bridge.StartNewGameAsync(new SessionNewGameRequest
                {
                    RequireIdleMenu = true, EnableAllAi = true, SlotCount = 4, WorldSize = "Small", GameSpeed = "Fast"
                }, ct);
                if (!start.Accepted) throw new AuditFailure("New match request rejected.");
                Status("Requested one four-seat AI match.");
                continue;
            }
            if (requested && session.LastSessionAction == "NewGameFailed")
                throw new AuditFailure("Game reported a new match failure.");
            if (!session.SandboxStarted || session.LoadingScreenVisible || session.RuntimeState != "RuntimeState_InGame")
            {
                if (boundSeats != null) throw new AuditFailure("Match closed or reloaded.");
                Status($"Bridge v{Version} ready. Waiting for gameplay.");
                continue;
            }

            GameOverviewDto game;
            try { game = await bridge.GetOverviewAsync(true, ct); }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.ServiceUnavailable)
            {
                Status("Waiting for a fresh snapshot.");
                continue;
            }
            if (game.PluginVersion != Version) throw new AuditFailure("Overview version mismatch.");
            if (!game.IsInGame)
            {
                if (boundSeats != null) throw new AuditFailure("Running world disappeared.");
                Status("Waiting for the first game snapshot.");
                continue;
            }
            if (string.IsNullOrWhiteSpace(game.GameId) ||
                game.Turn < 0 || game.SandboxFrame < 0 || game.WorldWidth <= 0 || game.WorldHeight <= 0 ||
                game.MajorEmpires.Count == 0 || game.NumberOfMajorEmpires != game.MajorEmpires.Count ||
                !game.MajorEmpires.Any(e => e.IsAlive))
                throw new AuditFailure("Missing world or player data.");
            // Never pass host standings, seed, balances or positions into the player renderer.
            int[] seats = game.MajorEmpires.Select(e => e.EmpireIndex).Order().ToArray();
            if (!seats.SequenceEqual(Enumerable.Range(0, seats.Length)) ||
                (boundSeats != null && !boundSeats.SequenceEqual(seats)) ||
                (requested && (seats.Length != 4 || game.Spectator?.AllAiAutoPlay != true)))
                throw new AuditFailure("Invalid or changed player roster.");
            if (boundSeats == null)
            {
                bridge.BindLiveMatch(game);
                boundSeats = seats;
            }
            if (game.Turn < turn) throw new AuditFailure("Turn regressed.");
            if (game.Turn == turn && options.NextTurn)
            {
                Status($"Waiting for the game to advance past T{turn}.");
                continue;
            }

            // The fresh overview and all filtered player perspectives were published together.
            // Re-capturing each player independently can mix generations and starve late maps.
            var views = await Task.WhenAll(seats.Select(async id =>
                await bridge.GetEmpireHumanViewAsync(id, true, false, ct)
                ?? throw new AuditFailure($"Missing player observation for E{id}.")));
            // AI turns can roll over while the parallel HTTP responses are serialized.
            // Never fold a partial set of observations into the previous sample.
            if (views.Any(v => v.Meta.Turn < game.Turn)) throw new AuditFailure("Stale player turn.");
            if (views.Any(v => v.Meta.Turn > game.Turn))
            {
                Status("Turn changed while sampling. Retrying the entire group.");
                continue;
            }
            // A cache refresh between the overview and any one of these reads invalidates the group.
            if (views.Any(v => v.Meta.SandboxFrame < game.SandboxFrame))
                throw new AuditFailure("Stale or incomplete player frame.");
            if (views.Any(v => v.Meta.SandboxFrame != game.SandboxFrame || v.Meta.CapturedAtUtc != game.CapturedAtUtc))
            {
                Status("Frame changed while sampling. Retrying the entire group.");
                continue;
            }
            bool advanced = true;
            for (int i = 0; i < seats.Length; i++)
            {
                CheckScope(game, seats[i], views[i]);
                if (!previous.TryGetValue(seats[i], out var prior)) continue;
                var meta = views[i].Meta;
                if (prior.Guid != meta.EmpireGuid || (game.Turn == turn && prior.Frame > meta.SandboxFrame))
                    throw new AuditFailure($"Player identity changed or frame regressed for E{seats[i]}.");
                if (game.Turn == turn && prior.Frame == meta.SandboxFrame) advanced = false;
            }
            if (!advanced)
            {
                Status($"Waiting for a new frame at T{turn}.");
                continue;
            }
            sampleAttempts++;
            string checkedTools = "";
            if (options.CheckTools)
            {
                bridge.BindPlayerTurn(game.ReadTurn());
                var probes = await Task.WhenAll(views.Select(v => CheckPlayerToolsAsync(bridge, v, manuals, ct)));
                var confirmed = await bridge.GetOverviewAsync(true, ct);
                if (!confirmed.IsInGame || confirmed.Turn < game.Turn) throw new AuditFailure("Match changed during tool checks.");
                if (confirmed.Turn > game.Turn)
                {
                    Status("Turn changed during tool checks. Retrying the entire group.");
                    continue;
                }
                if(confirmed.MajorEmpires.Count!=seats.Length || views.Any(v=>confirmed.MajorEmpires.Count(x=>
                    x.EmpireIndex==v.Meta.EmpireIndex && x.IsAlive==v.Meta.IsAlive)!=1))
                    throw new AuditFailure("Player survival changed during tool checks.");
                var failed = probes.FirstOrDefault(p => p.Failed.Length != 0);
                bool contextUnavailable = failed.Failed == "inspect_definition [ContextUnavailable]";
                bool contextSelectionChanged = failed.Failed == "inspect_definition [ContextNotOwned]" && failed.Unit is ulong ctxUnit && ctxUnit != 0;
                bool mapSelectionChanged = failed.Failed == "map_hex [InvalidHexQuery]" && failed.Army is ulong mapArmy && mapArmy != 0;
                if ((contextUnavailable || contextSelectionChanged || mapSelectionChanged) && lastRosterRetry != game.Turn &&
                    probes.Count(p => p.Failed.Length != 0) == 1)
                {
                    var fresh = await bridge.GetEmpireHumanViewAsync(failed.Seat, true, true, ct);
                    // A read-only definition probe can race the same-turn native roster
                    // refresh even when the selected unit GUID is still present. Retry
                    // one complete fresh frame for that seat, then surface the failure if
                    // the context remains unavailable. This does not retry an order.
                    bool completeFresh = fresh?.Meta != null && fresh.UnavailableSections.Count == 0 &&
                        fresh.Meta.EmpireIndex == failed.Seat && fresh.Meta.Turn == game.Turn &&
                        fresh.Meta.GameId == views[failed.Seat].Meta.GameId &&
                        fresh.Meta.LoadId == views[failed.Seat].Meta.LoadId &&
                        fresh.Meta.EmpireGuid == views[failed.Seat].Meta.EmpireGuid &&
                        fresh.Meta.SandboxFrame > views[failed.Seat].Meta.SandboxFrame;
                    bool changedSelection = fresh != null && failed.Unit is ulong chUnit && chUnit != 0 && failed.Army is ulong chArmy && chArmy != 0 &&
                        UnitSelectionInvalidatedForRetry(views[failed.Seat], fresh!, chArmy, chUnit, failed.Definition);
                    bool changedArmy = fresh != null && mapSelectionChanged && failed.Army is ulong chMapArmy && chMapArmy != 0 &&
                        ArmySelectionChanged(views[failed.Seat], fresh!, chMapArmy);
                    if (completeFresh && (mapSelectionChanged && changedArmy ||
                        contextSelectionChanged && changedSelection ||
                        contextUnavailable && (!failed.Unit.HasValue || failed.Unit.Value == 0 || changedSelection)))
                    {
                        toolFirstAttemptFailures++;
                        toolRetryRecoveries++;
                        discardedSamples++;
                        lastRosterRetry = game.ReadTurn();
                        Status($"T{game.Turn} E{failed.Seat} definition context was not stable. Discarding the entire sample and retrying once.");
                        continue;
                    }
                }
                if (!string.IsNullOrEmpty(failed.Failed))
                    throw new AuditFailure($"Read-only tool {failed.Failed} failed at T{game.Turn} for E{failed.Seat}. Samples attempted={sampleAttempts}, discarded={discardedSamples}, recoveries={toolRetryRecoveries}.");
                checkedTools = $", tool reads={probes.Sum(p => p.Total-p.CultureDenials)}, unit evaluations={probes.Sum(p => p.Units)}, city reads={probes.Sum(p => p.Cities)}, tool retries={toolRetryRecoveries}, first-attempt failures={toolFirstAttemptFailures}, samples attempted={sampleAttempts}, discarded={discardedSamples}, living={views.Count(v => v.Meta.IsAlive)}, expected culture denials={probes.Sum(p => p.CultureDenials)}";
            }
            var deltas = new List<string>();
            int warnings = 0, units = 0, placements = 0;
            foreach (var view in views)
            {
                ct.ThrowIfCancellationRequested();
                var now = RenderAndMeasure(view, manuals);
                int id = view.Meta.EmpireIndex;
                if (previous.TryGetValue(id, out var before))
                    deltas.Add($"E{id}={now.CountChanges(before)}");
                previous[id] = now;
                warnings += view.DiagnosticsWarnings.Count;
                units += now.Experience.Count;
                placements += view.Settlements.Sum(s => s.AvailableConstructions.Sum(a => a.ValidPlacementTiles.Count));
            }
            ct.ThrowIfCancellationRequested();
            turn = game.ReadTurn();
            samples++;
            Status($"v{Version} sample {samples}/{options.Samples} T{turn} frame={views[0].Meta.SandboxFrame}, player views={seats.Length}, " +
                $"unit panels={units}, warnings={warnings}, placement rows={placements}{checkedTools}" +
                (deltas.Count > 0 ? ", changed measurements " + string.Join(", ", deltas) : ""));
        }
    }

    private static void CheckScope(GameOverviewDto game, int id, EmpireCompleteHumanView view)
    {
        PlayerViewBoundary.Check(view, id, game.GameId, game.Turn);
        var m = view.Meta;
        if (game.MajorEmpires.Count(e=>e.EmpireIndex==id && e.IsAlive==m.IsAlive)!=1 ||
            m.BridgeVersion != Version || m.EmpireGuid == 0 || m.SandboxFrame < game.SandboxFrame ||
            m.NumberOfMajorEmpires != game.MajorEmpires.Count || m.WorldWidth != game.WorldWidth ||
            m.WorldHeight != game.WorldHeight || m.WorldWrap != game.WorldWrap ||
            view.UnavailableSections.Count != 0)
            throw new AuditFailure($"Stale or incomplete player frame for E{id}.");
        var map = view.Map;
        if (!map.HexTilesIncluded || map.TotalWorldTiles <= 0 || map.ExploredTileCount != map.ExploredHexTiles.Count ||
            (m.IsAlive && map.ExploredTileCount == 0))
            throw new AuditFailure($"Incomplete player map for E{id}.");
    }

    private sealed record Measurement(ulong Guid, int Frame, PlayerCounters Counters, int Exploration,
        Dictionary<ulong, int> Positions, Dictionary<ulong, decimal?> Population, Dictionary<ulong, float?> Experience)
    {
        // Exclude turn, frame number and timestamps. Matched entities use only this seat's previous observation.
        public int CountChanges(Measurement old)
        {
            static int Count<T>(Dictionary<ulong, T> current, Dictionary<ulong, T> before) =>
                current.Count(p => !before.TryGetValue(p.Key, out var value) ||
                    !EqualityComparer<T>.Default.Equals(value, p.Value)) + before.Keys.Count(k => !current.ContainsKey(k));
            return (Counters != old.Counters ? 1 : 0) + (Exploration != old.Exploration ? 1 : 0) +
                Count(Positions, old.Positions) + Count(Population, old.Population) + Count(Experience, old.Experience);
        }
    }

    private static Measurement RenderAndMeasure(EmpireCompleteHumanView view, ManualRepository manuals)
    {
        var m = view.Meta;
        var counters = PlayerCounters.Read(view);
        var palette = EmpireTurnToolSession.PlayerPalette(view,new HashSet<string>(),manual:true,replies:false);
        var (prompt, _, _) = TurnPromptAssembler.AssembleWithReport(view, manuals,
            excludedTools: palette.ExcludedToolsWithReason);
        var standings = PlayerCounters.LiveStandings(view);
        string Panel(string tab, string? target = null) =>
            EnginePanelInspector.InspectPanel(view, tab, target, standings);
        if (prompt.Length > PromptBudget.TargetUserPromptChars || prompt.Contains("GodOmniscient") ||
            !PlayerChangesReplay.ContainsStocks(prompt,counters) ||
            !Panel("empire").Contains($"Fame {CityReadings.Text(counters.Fame)} | rank"))
            throw new AuditFailure($"Player prompt or empire panel mismatch for E{m.EmpireIndex}.");
        foreach (var tab in new[] { "cities", "research", "cultures", "religion", "diplomacy", "military", "messages" })
        {
            string panel = Panel(tab);
            if (panel.StartsWith("Unknown tab") || panel.Contains("GodOmniscient"))
                throw new AuditFailure($"Unexpected {tab} panel for E{m.EmpireIndex}.");
        }
        var xp = new Dictionary<ulong, float?>();
        foreach (var unit in view.Military.OwnArmies.SelectMany(a => a.Units))
        {
            var panel = Panel("military", $"unit:{unit.UnitGuid}");
            if (!unit.UnitGuid.HasValue || !xp.TryAdd(unit.UnitGuid.Value, unit.Experience) || !panel.Contains($"`unitId={unit.UnitGuid}`") ||
                !panel.Contains($"XP={ViewerUnitFacts.Number(unit.Experience)},"))
                throw new AuditFailure($"Own unit panel mismatch for E{m.EmpireIndex}.");
        }
        return new(m.EmpireGuid, m.SandboxFrame, counters, view.Map.ExploredTileCount,
            view.Military.OwnArmies.ToDictionary(a => a.ArmyGuid, a => a.TileIndex),
            view.Settlements.ToDictionary(c => c.SettlementGuid, CityReadings.Population), xp);
    }
}
