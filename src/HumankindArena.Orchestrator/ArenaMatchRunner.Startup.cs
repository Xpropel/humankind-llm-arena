using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public sealed partial class ArenaMatchRunner
{
    private async Task<GameOverviewDto> ConnectMatchAsync(int waitForGameSeconds,bool attachExisting,
        CancellationToken ct,string? resumeRunDirectory,bool startFresh)
    {
        Console.WriteLine($"[Arena] Starting match with {_config.EmpireCount} major seats (Cap={_config.MaxTurns}, ExposeLimitToLlm={_config.ExposeMatchMaxTurnsToLlm}, Mode={_config.RenderMode}, EndGame={_config.NewGameOptions?.EndGameConditions ?? "Default"}, NativeTools=True)");
        for (int i = 0; i < _config.EmpireCount; i++)
        {
            if (_config.PlayerSeats!=null && !_config.PlayerSeats.Contains(i))continue;
            var ep = _config.ResolveProfileForEmpire(i);
            Console.WriteLine($"[Arena]   Empire #{i}: Model={ep.Model} | reasoning_effort={ep.ReasoningEffort} | max_tokens={ep.MaxOutputTokens} | parallel_tools={ep.ParallelToolCalls}");
        }

        if (startFresh && !string.IsNullOrWhiteSpace(resumeRunDirectory))
            throw new ArgumentException("--start-fresh and --resume-run refer to different match lifetimes.");

        // 1. Wait for HumankindLLMBridge to respond
        var health = await WaitForBridgeHealthAsync(waitForGameSeconds, ct);
        if (health == null)
        {
            throw new TimeoutException(
                $"HumankindLLMBridge at {_config.BridgeBaseUrl} did not respond within {waitForGameSeconds}s. " +
                "Please launch HUMANKIND from Epic Games Launcher first.");
        }

        Console.WriteLine($"[Arena] Bridge Connected: Plugin v{health.PluginVersion}, Game v{health.GameVersion}, RenderMode={health.Render?.Mode}, InGame={health.IsInGame}, Turn={health.Turn}");
        string pv = health.PluginVersion?.Trim() ?? string.Empty;
        if (pv!=ArenaRelease.Current || health.Modules?.Contracts!=typeof(GameOverviewDto).Assembly.ManifestModule.ModuleVersionId.ToString("N"))
            throw new InvalidOperationException($"Live player inputs require matching HumankindLLMBridge {ArenaRelease.Current} and Contracts binaries.");

        // 2. Start a new match (leaving any old match first when --start-fresh is set) BEFORE switching to ZeroRender
        var overview = startFresh ? await _bridge.GetOverviewAsync(fresh:true,ct)
            : await _bridge.ReadControllerOverviewAsync(ct);
        int? previousWorldSeed = overview.WorldSeed;
        if (Prepared==null && (overview.Session?.PreparationState=="Held" ||
            resumeRunDirectory!=null && File.Exists(Path.Combine(resumeRunDirectory,"scenario_reference.json"))))
            throw new InvalidDataException("Use scenario --handoff for a held experiment. Continuing a blocked end requires --resume-trial.");
        if (Replies!=null && (Prepared==null || resumeRunDirectory==null || startFresh || !attachExisting ||
            !Replies.Matches(overview,await _bridge.GetTurnBarrierStatusAsync(ct),_config)))
            throw new InvalidDataException("Trial continuation cannot replace a player or start another game.");
        if (startFresh && overview.IsInGame)
        {
            Console.WriteLine($"[Arena] --start-fresh requested while at Turn {overview.Turn} (Seed={previousWorldSeed}); disabling Turn Barrier and leaving active match to OutGame...");
            await _bridge.SetTurnBarrierConfigAsync(new TurnBarrierConfigUpdateRequest
            {
                Enabled = false,
                HoldTurnUntilLlmReady = false,
                SuppressNativeAiBrainOnLlmEmpires = false
            }, ct);
            if (!(await _bridge.LeaveGameAsync(ct)).Accepted)
                throw new InvalidOperationException("The current game could not be closed. No new game was started.");

            var leaveDeadline = DateTimeOffset.UtcNow.AddSeconds(60);
            while (DateTimeOffset.UtcNow < leaveDeadline && !ct.IsCancellationRequested)
            {
                await Task.Delay(1500, ct);
                var st = await _bridge.GetSessionStatusAsync(ct);
                overview = await _bridge.GetOverviewAsync(fresh: true, ct);
                if (!overview.IsInGame && !st.SandboxStarted && st.RuntimeState == "RuntimeState_OutGame")
                    break;
            }
            ct.ThrowIfCancellationRequested();
            if (overview.IsInGame || (await _bridge.TryGetHealthAsync(ct))?.CanQuitFromMenu!=true)
                throw new InvalidOperationException("The return to the main menu was not confirmed. No players were attached.");
        }

        if (!overview.IsInGame)
        {
            if (!string.IsNullOrWhiteSpace(resumeRunDirectory))
                throw new InvalidOperationException("Resume requires the original active load. No game was started.");
            if (attachExisting && !startFresh)
                throw new InvalidOperationException("--attach-existing was specified, but no active match is currently running in HUMANKIND.");

            await WaitForOutGameAndStartNewMatchAsync(ct);
            overview = await WaitForMatchInGameAsync(180, startFresh ? previousWorldSeed : null, ct);
        }
        else
        {
            Console.WriteLine($"[Arena] Attached to active match: Turn={overview.Turn}, MajorEmpires={overview.MajorEmpires?.Count}, World={overview.WorldWidth}x{overview.WorldHeight}");
        }

        if (IsMatchOngoing(overview.EndGameStatus,overview.CurrentSandboxState))
            RequireCompleteRoster(overview,overview.ReadSeatCount());
        _bridge.BindLiveMatch(overview);
        return overview;
    }

    private async Task PrepareRunAsync(GameOverviewDto overview,string? resumeRunDirectory,CancellationToken ct)
    {
        // 3. Apply Approach 2 ZeroRender mode (or configured mode) once safely InGame
        var postStartHealth = await _bridge.TryGetHealthAsync(ct);
        if (!string.IsNullOrWhiteSpace(_config.RenderMode) &&
            !string.Equals(postStartHealth?.Render?.Mode, _config.RenderMode, StringComparison.OrdinalIgnoreCase))
        {
            var renderResp = await _bridge.SetRenderConfigAsync(new RenderConfigUpdateRequest { Mode = _config.RenderMode }, ct);
            Console.WriteLine($"[Arena] RenderMode configured: {renderResp.Mode} ({renderResp.Note})");
        }

        if (Replies?.OfficialContinuation==true)
        {
            var switchLog=Path.Combine(resumeRunDirectory!,"provider_changes.jsonl");
            var audit=new { Turn=Replies.Turn,Frame=overview.ReadFrame(),Time=DateTimeOffset.UtcNow,
                Reason="EmptyProviderFailure",Interrupted=Replies.Interrupted.Select(p=>new{Seat=p.Key,RoundsUsed=p.Value.Spent}),
                Previous="XS",Next="DeepSeek",_config.DefaultModelProfile.Model,StrictComparison=false };
            File.AppendAllText(switchLog,System.Text.Json.JsonSerializer.Serialize(audit)+Environment.NewLine);
            Console.WriteLine("[Arena] Operator selected official DeepSeek for outage recovery. Excluded from matched comparisons.");
        }
        else if (_config.ResumeOnOfficialDeepSeek)
            throw new InvalidDataException("The recovery profile requires the original interrupted trial.");
        if (Replies?.Boundary is {} stop)stop.Claim(resumeRunDirectory!);
    }

    private async Task<TurnBarrierStatusDto> ReserveAsync(List<int> seats,CancellationToken ct)
    {
        var status=await _bridge.SetTurnBarrierConfigAsync(new TurnBarrierConfigUpdateRequest
        {
            Enabled=true,LlmControlledEmpireIndices=seats,HoldTurnUntilLlmReady=true,
            SuppressNativeAiBrainOnLlmEmpires=true,AutoDelegateActiveBattlesOnEndTurn=false,
            EnableTacticalBattles=_config.EnableTacticalBattles,RequireManualBattles=_config.RequireManualBattles
        },ct);
        if (!status.BarrierEnabled || !status.Config.HoldTurnUntilLlmReady ||
            !status.Config.SuppressNativeAiBrainOnLlmEmpires ||
            status.Config.EnableTacticalBattles!=_config.EnableTacticalBattles ||
            status.Config.RequireManualBattles!=_config.RequireManualBattles ||
            status.Config.AutoDelegateActiveBattlesOnEndTurn ||
            !status.Config.LlmControlledEmpireIndices.Order().SequenceEqual(seats.Order()))
            throw new InvalidOperationException("Active seats or battle controls differ from the requested run. No player calls.");
        return status;
    }
    private async Task<BridgeHealthDto?> WaitForBridgeHealthAsync(int timeoutSeconds, CancellationToken ct)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(Math.Max(5, timeoutSeconds));
        bool loggedWait = false;

        while (DateTimeOffset.UtcNow < deadline && !ct.IsCancellationRequested)
        {
            var h = await _bridge.TryGetHealthAsync(ct);
            if (h != null) return h;

            if (!loggedWait)
            {
                loggedWait = true;
                Console.WriteLine($"[Arena] Waiting up to {timeoutSeconds}s for HumankindLLMBridge at {_config.BridgeBaseUrl} (please launch HUMANKIND from Epic Games Launcher)...");
            }
            await Task.Delay(1500, ct);
        }

        return null;
    }

    private async Task<GameOverviewDto> WaitForMatchInGameAsync(int timeoutSec, int? oldWorldSeedToAvoid, CancellationToken ct)
    {
        Console.WriteLine("[Arena] Waiting for world generation & match start (InGame=True)...");
        var deadline = DateTimeOffset.UtcNow.AddSeconds(timeoutSec);
        while (DateTimeOffset.UtcNow < deadline && !ct.IsCancellationRequested)
        {
            var ov = await _bridge.ReadControllerOverviewAsync(ct);
            if (ov.IsInGame && ov.MajorEmpires is {Count:>0} &&
                (!oldWorldSeedToAvoid.HasValue || (ov.WorldSeed.HasValue && ov.WorldSeed != oldWorldSeedToAvoid.Value && ov.Turn is >=0 and <=2)))
            {
                Console.WriteLine($"[Arena] Match Started! Turn={ov.Turn}, World={ov.WorldWidth}x{ov.WorldHeight}, Seed={ov.WorldSeed}, MajorEmpires={ov.MajorEmpires.Count}");
                return ov;
            }
            await Task.Delay(2000, ct);
        }
        throw new TimeoutException($"Timed out waiting {timeoutSec}s for new match to reach InGame=True.");
    }

    internal static void WriteHandoffDiagnostics(
        string runDirectory, bool prepIdMatch, bool prepStateHeld, bool turnMatch,
        bool fingerprintMatch, bool seatCountMatch, int? frame, TrialBuild? build)
    {
        Directory.CreateDirectory(runDirectory);
        string path = Path.Combine(runDirectory, "handoff_diagnostics.json");
        string json = System.Text.Json.JsonSerializer.Serialize(new
        {
            prepIdMatch, prepStateHeld, turnMatch, fingerprintMatch, seatCountMatch, frame, build
        });
        File.WriteAllText(path, json, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }
}
