using System.Diagnostics;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Full-auto Multi-LLM HUMANKIND Arena Match Orchestrator (Approach 2 ZeroRender default).
/// Coordinates parallel LLM turns across all Major Empires, supports on-demand Tier 2 manual
/// consultation, returns mandatory decisions to the same player, enforces the Turn Barrier,
/// and records 100% of prompts, reasoning traces, responses, snapshots, and actions locally.
/// </summary>
public sealed partial class ArenaMatchRunner
{
    private readonly ArenaMatchConfig _config;
    internal sealed record Handoff(string Id,int Turn,string Fingerprint);
    internal Handoff? Prepared {get;init;}
    internal TrialReplies? Replies {get;init;}
    private readonly BridgeApiClient _bridge;
    private readonly OpenAiStreamingClient _llm;
    private readonly ManualRepository _manuals;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, List<string>> _previousTurnRejections = new();
    // Each player has an independent record of proposals that player sent.
    // Live receipts come only from the requesting player's own Bridge view.
    private readonly Dictionary<int,Tools.IncomingDemandProjector> _proposalHistory = new();

    public ArenaMatchRunner(ArenaMatchConfig config, BridgeApiClient bridge, OpenAiStreamingClient llm, ManualRepository manuals)
    {
        _config = config;
        _bridge = bridge;
        _llm = llm;
        _manuals = manuals;
    }

    public async Task<string> RunMatchAsync(
        int waitForGameSeconds,
        bool attachExisting,
        CancellationToken ct,
        string? resumeRunDirectory = null,
        bool startFresh = false)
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
        if (!string.IsNullOrWhiteSpace(resumeRunDirectory))
            MatchTelemetryRecorder.ValidateResume(resumeRunDirectory, overview, _config);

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
        var recorder = new MatchTelemetryRecorder(_config, resumeRunDirectory: resumeRunDirectory);
        recorder.UpdateGameMetadata(overview);
        Console.WriteLine($"[Arena] Telemetry Archive Directory: {recorder.RunDirectory}{(!string.IsNullOrWhiteSpace(resumeRunDirectory) ? " (RESUMED IN-PLACE)" : "")}");

        // 4. Register all alive Major Empires (up to configured EmpireCount) under the LLM Turn Barrier
        var llmEmpireIndices = Replies?.Controllers.ToList() ?? _config.SelectPlayerSeats(overview);
        if (llmEmpireIndices.Count == 0) throw new InvalidOperationException("No live player seats selected.");
        _previousTurnRejections.Clear();
        var districtNotes=new System.Collections.Concurrent.ConcurrentDictionary<int,PriorDistrictHistory>();
        _proposalHistory.Clear();
        foreach (int seat in llmEmpireIndices) _proposalHistory.Add(seat, new());
        if (Replies?.Boundary is {} checkpoint)
        {
            foreach(var m in checkpoint.Memories)
            {
                _previousTurnRejections[m.Seat]=m.Rejections;
                _proposalHistory[m.Seat].RestoreOwn(m.Seat,checkpoint.GameId,checkpoint.LoadId,checkpoint.NextTurn,m.Proposals);
            }
            File.AppendAllText(Path.Combine(recorder.RunDirectory,"trial_continuations.jsonl"),
                System.Text.Json.JsonSerializer.Serialize(new{Turn=checkpoint.NextTurn,Mode="BetweenTurns",
                    checkpoint.NextFrame,Time=DateTimeOffset.UtcNow,Build=TrialBuild.Current(overview.Modules,_manuals),
                    PauseSha256=TrialBoundaryPause.Digest(TrialBoundaryPause.FileName(recorder.RunDirectory,checkpoint.NextTurn))})+
                    Environment.NewLine);
        }

        async Task<TurnBarrierStatusDto> ReserveAsync(List<int> seats)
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
        bool handoff=Prepared!=null && Replies==null;
        var initialSeats=Enumerable.Range(0,overview.ReadSeatCount()).ToArray();
        if (handoff)
        {
            if (overview.Session?.PreparationState!="Held" || overview.Session.PreparationId!=Prepared!.Id ||
                overview.Turn!=Prepared.Turn || !attachExisting || resumeRunDirectory!=null || startFresh)
                throw new InvalidDataException("The requested starting branch is no longer held.");
            ScenarioRunner.RequireBarrier(await _bridge.GetTurnBarrierStatusAsync(ct),overview,initialSeats);
        }
        // Keep all seats held until the first group of player observations has been captured.
        // Otherwise, unselected native players can play before a selected model sees the starting state.
        var barrierStatus=Replies==null ? await ReserveAsync(handoff?initialSeats.ToList():llmEmpireIndices)
            : await _bridge.GetTurnBarrierStatusAsync(ct);
        if (handoff && !ScenarioOutcome.AtBoundary(await _bridge.GetSessionStatusAsync(ct),Prepared!,_config.MaxTurns+1,false))
            throw new InvalidDataException("The bridge did not reserve the experiment result. No player calls.");
        Console.WriteLine($"[Arena] Controlled empires [{string.Join(", ",llmEmpireIndices)}] (Turn={barrierStatus.Turn})");

        string finalStatus = "Completed";
        string completionReason = "Reached MaxTurns";

        try
        {
            _bridge.AttachCultureChoiceTimeline(new CultureChoiceTimelineTracker(recorder.RunDirectory));
            int turnsExecuted = 0;

            while (!ct.IsCancellationRequested)
            {
                overview = await _bridge.ReadControllerOverviewAsync(ct);
                if (!overview.IsInGame)
                {
                    finalStatus = "Stopped";
                    completionReason = "Game left InGame state.";
                    break;
                }

                int currentTurn = overview.ReadTurn();
                _bridge.BindPlayerTurn(currentTurn);
                if (!IsMatchOngoing(overview.EndGameStatus, overview.CurrentSandboxState))
                {
                    var terminal=await PublishedEndAsync(overview,ct);
                    recorder.RecordTurnMetrics(currentTurn, 0, terminal, 0, 0, 0,played:false);
                    (finalStatus,completionReason)=RecordEnd(recorder,terminal,overview);
                    break;
                }

                if (currentTurn > _config.MaxTurns)
                {
                    if (Prepared!=null)
                        await ScenarioOutcome.FinishAsync(recorder.RunDirectory,_bridge,Prepared,_config.MaxTurns+1,initialSeats,overview,ct);
                    finalStatus = "Completed";
                    completionReason = $"Reached configured MaxTurns={_config.MaxTurns} (current Turn={currentTurn}).";
                    break;
                }

                var turnSw = Stopwatch.StartNew();
                Console.WriteLine();
                Console.WriteLine($"==================== TURN {currentTurn} / {_config.MaxTurns} ====================");

                RequireCompleteRoster(overview,initialSeats.Length);
                var aliveLlmEmpires = overview.MajorEmpires
                    .Where(e => e.IsAlive && llmEmpireIndices.Contains(e.EmpireIndex))
                    .OrderBy(e => e.EmpireIndex)
                    .ToList();

                if (aliveLlmEmpires.Count == 0)
                {
                    await VerifyNoLiveControllersAsync(overview,llmEmpireIndices,ct);
                    finalStatus = "Completed";
                    completionReason = "No alive LLM-controlled empires remaining.";
                    break;
                }

                // Allow queued MultiTurnGoTo / AutoExplore turn-start steps to settle across 15-FPS frames
                // so [L2.9], view_panel(military), map_hex, and move_army read identical authoritative coordinates & MP.
                await Tools.TurnStartMovementSettler.AwaitTurnStartMovementSettledAsync(_bridge, aliveLlmEmpires.Select(e => e.EmpireIndex).ToList(), currentTurn, ct);
                overview = await _bridge.GetOverviewAsync(fresh: true, ct);

                // Capture start-of-turn God View & Overview + live Host-Only God-View Map Archive
                bool captureFullHexes = turnsExecuted == 0 ||
                                        (_config.FullHexSnapshotEveryNTurns > 0 && currentTurn % _config.FullHexSnapshotEveryNTurns == 0);
                var resumed=Replies?.Turn==currentTurn && Replies.Boundary==null ? Replies : null;
                if (resumed==null)
                {
                    var godSummary = await _bridge.GetGodViewAsync(includeHexes: false, fresh: false, ct);
                    var godFullForMap = await _bridge.GetGodViewAsync(includeHexes: true, fresh: false, ct);
                    LiveMapDatabase.WriteGodViewArchive(recorder.RunDirectory, godFullForMap ?? godSummary, currentTurn);
                    recorder.RecordTurnStartSnapshots(currentTurn, overview, godSummary, captureFullHexes ? godFullForMap : null);
                }

                int turnPromptTokens = 0;
                int turnCompletionTokens = 0;
                int turnReasoningTokens = 0;
                int turnZeroTokenFailures = 0;
                var inputs = new SameTurnInputState();
                var incomplete = new List<EmpireTurnSessionResult>();
                object tokenAggLock = new();
                void AddUsage(int prompt,int completion,int reasoning)
                {
                    lock (tokenAggLock)
                    {
                        turnPromptTokens += prompt;
                        turnCompletionTokens += completion;
                        turnReasoningTokens += reasoning;
                    }
                }

                // Capture individually filtered player views at a common frame.
                var modelSeats=aliveLlmEmpires.Select(e=>e.EmpireIndex).ToArray();
                var (playerStart,turnStartViews) = await PlayerFrameBatch.CaptureAsync(_bridge,currentTurn,
                    handoff?initialSeats:modelSeats,ct,requireCompleteLivingViews:Prepared!=null);
                if (handoff)
                {
                    ScenarioRunner.RequireBarrier(await _bridge.GetTurnBarrierStatusAsync(ct),playerStart,initialSeats);
                    bool prepIdMatch = playerStart.Session?.PreparationId == Prepared!.Id;
                    bool prepStateHeld = playerStart.Session?.PreparationState == "Held";
                    bool turnMatch = Prepared.Turn == currentTurn;
                    bool fingerprintMatch = Prepared.Fingerprint == ScenarioPlan.Fingerprint(turnStartViews);
                    bool seatCountMatch = modelSeats.Length == llmEmpireIndices.Count;
                    if (!prepIdMatch || !prepStateHeld || !turnMatch || !fingerprintMatch || !seatCountMatch)
                    {
                        WriteHandoffDiagnostics(recorder.RunDirectory, prepIdMatch, prepStateHeld, turnMatch,
                            fingerprintMatch, seatCountMatch, playerStart.SandboxFrame,
                            TrialBuild.Current(playerStart.Modules, _manuals));
                        throw new InvalidDataException("The checked scenario changed before the first player input. No model calls.");
                    }
                    ScenarioOutcome.Publish(recorder.RunDirectory,Prepared,playerStart,turnStartViews,_config.MaxTurns+1,false);
                    turnStartViews=turnStartViews.Where(x=>modelSeats.Contains(x.Key)).ToDictionary();
                    foreach (var (seat,view) in turnStartViews)
                        PlayerViewBoundary.Check(view,seat,playerStart.GameId,currentTurn);
                    File.WriteAllText(Path.Combine(recorder.RunDirectory,"scenario_reference.json"),
                        System.Text.Json.JsonSerializer.Serialize(new { Prepared.Id,Prepared.Turn,Prepared.Fingerprint,FingerprintVersion=OpeningDecisions.Version,
                            StopTurn=_config.MaxTurns+1,playerStart.GameId,playerStart.LoadId,playerStart.SandboxFrame,Players=modelSeats,
                            _config.RequireManualBattles,Build=TrialBuild.Current(playerStart.Modules,_manuals),Verified=true }));
                    if (modelSeats.Length!=initialSeats.Length)
                    {
                        var handover=await ReserveAsync(llmEmpireIndices);
                        if (handover.Turn!=currentTurn)throw new InvalidDataException("Scenario changed at handoff.");
                    }
                    handoff=false;
                }
                if (resumed!=null)
                {
                    if (!resumed.Matches(playerStart,await _bridge.GetTurnBarrierStatusAsync(ct),_config))
                        throw new InvalidDataException("Player barrier changed during recovery.");
                    RestoreResumedPendingSeats(resumed, turnStartViews, inputs, currentTurn);
                    recorder.RestoreOpeningCounts(currentTurn,resumed.EarlierCalls);
                    inputs.PendingEnd.UnionWith(resumed.Pending);
                    if (resumed.OriginalOpening is {} priorFrame)
                        inputs.Withdrawn.UnionWith(priorFrame.MajorEmpires.Where(e=>e.IsAlive && llmEmpireIndices.Contains(e.EmpireIndex))
                            .Select(e=>e.EmpireIndex).Except(modelSeats));
                    File.AppendAllText(Path.Combine(recorder.RunDirectory,"trial_continuations.jsonl"),
                        System.Text.Json.JsonSerializer.Serialize(new{Turn=currentTurn,resumed.Waves,
                            OriginalOpeningFrame=resumed.OriginalOpening?.SandboxFrame,ResumeFrame=playerStart.SandboxFrame,
                            playerStart.GameId,playerStart.LoadId,
                            resumed.Pending,resumed.TacticalPending,resumed.DraftPending,resumed.ClosingPending,resumed.ReviewPending,
                            TacticalContinuationSeats=resumed.TacticalReceipts.Keys.Order().ToArray(),
                            Build=TrialBuild.Current(playerStart.Modules,_manuals),
                            Time=DateTimeOffset.UtcNow})+Environment.NewLine);
                    inputs.Waves=resumed.Waves;
                    AddUsage(resumed.Input,resumed.Output,resumed.Reasoning);
                    Console.WriteLine($"[Arena] Continuing T{currentTurn} with {resumed.Interrupted.Count} provider interruption(s) and {resumed.Pending.Length} pending player response(s). No input budget renewed.");
                }

                // Step A+B: Interactive Multi-Round Native Tool-Calling Turn Sessions across all alive LLM empires
                var authority=await _bridge.GetTurnBarrierStatusAsync(ct);
                var closedAtStart = ObserveClosedSeats(authority,currentTurn,modelSeats,_config);
                if (Prepared!=null && playerStart.PluginVersion==ArenaRelease.Current)
                {
                    PlayerControlAudit.Validate(playerStart,authority,turnStartViews,llmEmpireIndices,_config);
                    if (resumed==null && closedAtStart.Count!=0)
                        throw new InvalidDataException("A live controlled seat was already ready before its first input. Turn held.");
                    if (resumed==null)
                        recorder.RecordPlayerOpening(playerStart,turnStartViews,authority,_config,Prepared.Id);
                }
                // Do not renew strategic budgets after an operator resumes a blocked release.
                var openSessions = new HashSet<int>();
                foreach (int seat in modelSeats)
                {
                    if (closedAtStart.Contains(seat)) continue;
                    var prior = EndTurnDecision.Read(recorder.RunDirectory,playerStart,seat);
                    if (prior == null)
                    {
                        if (resumed == null || resumed.Interrupted.ContainsKey(seat)) openSessions.Add(seat);
                        else if (!inputs.PendingEnd.Contains(seat)) throw new PlayerInputRequiredException(currentTurn,seat);
                    }
                    else if (prior.Attempted(recorder.RunDirectory))
                    {
                        inputs.PendingEnd.Add(seat);
                        inputs.Reconfirm.Add(seat);
                    }
                }
                if (resumed==null || openSessions.Count>0)
                using (var sem = new SemaphoreSlim(Math.Max(1, _config.MaxParallelLlmCalls)))
                {
                    var tasks = aliveLlmEmpires.Select(async emp =>
                    {
                        await sem.WaitAsync(ct);
                        try
                        {
                            if (!openSessions.Contains(emp.EmpireIndex)) return;
                            if (!turnStartViews.TryGetValue(emp.EmpireIndex, out var view) || view == null)
                                throw new InvalidDataException("Current player view is missing. Turn held.");

                            var pause=resumed?.Interrupted.GetValueOrDefault(emp.EmpireIndex);
                            if (pause==null) recorder.RecordEmpireHumanView(currentTurn, emp.EmpireIndex, view);
                            _previousTurnRejections.TryGetValue(emp.EmpireIndex, out var prevRej);

                            var toolSession = new EmpireTurnToolSession(
                                currentTurn, emp.EmpireIndex, _config, _bridge, _llm, _manuals, recorder, null, _proposalHistory[emp.EmpireIndex]);
                            toolSession.InspectInput=CheckSeatBeforeCallAsync;
                            if (pause!=null)toolSession.ContinueWithReadNotice(resumed!,pause,view);
                            var opening=pause==null?recorder.PreviewIssues.Opening(prevRej,view,emp.EmpireIndex,currentTurn):prevRej;
                            if (districtNotes.TryRemove(emp.EmpireIndex,out var earlierSite) && pause==null)
                                opening=earlierSite.Opening(opening,view,emp.EmpireIndex,currentTurn);
                            var sessionRes = await toolSession.ExecuteInteractiveTurnAsync(view, opening, ct,
                                maxRoundsOverride:Math.Clamp(_config.PlayerRoundsPerTurn,1,100));

                            bool zeroTokenProviderFailure = ProviderWaitRequired(sessionRes);

                            lock (tokenAggLock)
                            {
                                if (!sessionRes.CalledEndTurnCleanly)
                                {
                                    if (CanFinishInReplyPhase(_config,sessionRes))
                                    {
                                        inputs.AddPending(_config,view.Meta,sessionRes);
                                        if (sessionRes.ClosingReplyAtLimit && !sessionRes.ManualBattleAtLimit && !sessionRes.OpenDraftAtLimit)
                                            TrialReplies.SaveClosingReply(recorder.RunDirectory,view.Meta,sessionRes);
                                        if (sessionRes.TacticalContinuationAtLimit && sessionRes.TacticalReceipt != null)
                                            TrialReplies.SaveTacticalContinuation(recorder.RunDirectory,view.Meta,sessionRes);
                                    }
                                    else incomplete.Add(sessionRes);
                                }
                                if (zeroTokenProviderFailure)
                                    turnZeroTokenFailures++;
                                turnPromptTokens += sessionRes.PromptTokens;
                                turnCompletionTokens += sessionRes.CompletionTokens;
                                turnReasoningTokens += sessionRes.ReasoningTokens;
                                if (!zeroTokenProviderFailure)
                                    _previousTurnRejections[emp.EmpireIndex] = sessionRes.UnrecoverableRejections;
                                if (pause==null && !zeroTokenProviderFailure && sessionRes.CalledEndTurnCleanly &&
                                    !sessionRes.UsedSoftGateDegradation && !sessionRes.ProviderFailed &&
                                    !sessionRes.ReplyExpired && !sessionRes.InactiveFrame.HasValue)
                                    districtNotes[emp.EmpireIndex]=toolSession.DistrictHistory;
                            }

                            Console.WriteLine($"  [Session T{currentTurn} E{emp.EmpireIndex}] Rounds={sessionRes.TotalRounds}, VerifiedActions={sessionRes.VerifiedSucceededActions}, FailedToolCalls={sessionRes.FailedToolAttempts}, EndTurnClean={sessionRes.CalledEndTurnCleanly}{(sessionRes.SkippedPassiveBattleWaitPolls > 0 ? $", SkippedWaitPolls={sessionRes.SkippedPassiveBattleWaitPolls}" : string.Empty)}");
                            if (sessionRes.CalledEndTurnCleanly)
                                EndTurnDecision.Save(recorder.RunDirectory, view.Meta, sessionRes);
                        }
                        finally
                        {
                            sem.Release();
                        }
                    }).ToList();

                    await Task.WhenAll(tasks);
                }

                if (turnZeroTokenFailures > 0)
                {
                    finalStatus = "PausedProviderOutage";
                    completionReason = $"Turn {currentTurn} held. {turnZeroTokenFailures} player session(s) lack recorded input tokens and verified actions. "+
                        "Check all failed calls before considering continuation. Ambiguous sends and HTTP 409 block trial resume.";
                    break;
                }
                if (incomplete.Count!=0)
                {
                    var withdrawn=await ResolveMissingEndsAsync(playerStart,incomplete,llmEmpireIndices,ct);
                    aliveLlmEmpires.RemoveAll(e=>withdrawn.Contains(e.EmpireIndex));
                    inputs.Withdrawn.UnionWith(withdrawn);
                }
                // Return only current, mandatory choices to their own seat before release.
                bool advanced = await RunSameTurnMandatoryWakeUpWavesAsync(
                    currentTurn,aliveLlmEmpires,recorder,inputs,AddUsage,ct,afterReady:closedAtStart.Count==modelSeats.Length);

                var beforeRelease = await _bridge.GetOverviewAsync(fresh:true,ct);
                if (!beforeRelease.IsInGame || (advanced || beforeRelease.Turn != currentTurn) &&
                    (beforeRelease.Turn != currentTurn + 1 || closedAtStart.Count != modelSeats.Length))
                    throw new InvalidDataException("Unexpected game transition before end_turn dispatch. No completed turn recorded.");
                if (beforeRelease.Turn == currentTurn)
                    beforeRelease=await SubmitPlayerEndsAsync(beforeRelease,modelSeats.Union(inputs.Withdrawn).Order().ToArray(),recorder,ct,inputs.Withdrawn);

                // Record newly sent diplomatic telegrams
                var tgFeed = await TryReadTelegramsWithRetryAsync(currentTurn, ct);
                if (tgFeed != null) recorder.RecordNewTelegrams(tgFeed, currentTurn);

                // Step E: Wait for engine turn transition to Turn > currentTurn
                var nextOverview = await WaitForTurnAdvanceAsync(currentTurn, aliveLlmEmpires, recorder, inputs, AddUsage, ct);
                turnSw.Stop();

                if (nextOverview==null || !nextOverview.IsInGame)
                    throw new InvalidDataException("Game unavailable before the next turn boundary. No completed turn recorded.");
                var boundary=nextOverview;
                try
                {
                    if (!IsMatchOngoing(boundary.EndGameStatus,boundary.CurrentSandboxState))
                        nextOverview=await PublishedEndAsync(boundary,ct);
                }
                finally
                {
                    // If cancelled, keep the already observed transition and every real ticket.
                    recorder.RecordTurnMetrics(currentTurn,turnSw.Elapsed.TotalMilliseconds,resumed?.OriginalOpening??playerStart,
                        turnPromptTokens,turnCompletionTokens,turnReasoningTokens,beforeRelease.Turn == currentTurn ? beforeRelease : null,nextOverview);
                }
                turnsExecuted++;

                Console.WriteLine($"[Arena] Turn {currentTurn} finished in {turnSw.Elapsed.TotalSeconds:F1}s | Tokens: prompt={turnPromptTokens:N0}, comp={turnCompletionTokens:N0} (reason={turnReasoningTokens:N0})");
                PrintTurnLeaderboard(nextOverview ?? overview);

                // Periodic in-game QuickSave checkpoint
                if (_config.AutoSaveEveryNTurns > 0 && currentTurn % _config.AutoSaveEveryNTurns == 0)
                {
                    try
                    {
                        var saveResp = await _bridge.TriggerQuickSaveAsync(ct);
                        recorder.RecordCheckpointMetadata(currentTurn, saveResp);
                        Console.WriteLine($"[Arena] Periodic QuickSave triggered at Turn {currentTurn}: {saveResp.Message}");
                    }
                    catch (Exception saveEx)
                    {
                        Console.WriteLine($"[Arena] QuickSave warning at Turn {currentTurn}: {saveEx.Message}");
                    }
                }

                if (nextOverview != null && !IsMatchOngoing(nextOverview.EndGameStatus, nextOverview.CurrentSandboxState))
                {
                    (finalStatus,completionReason)=RecordEnd(recorder,nextOverview,boundary);
                    break;
                }

                string pauseFlagPath = Path.Combine(recorder.RunDirectory, "pause_after_turn.flag");
                if (File.Exists(pauseFlagPath) && (Prepared==null || currentTurn<_config.MaxTurns))
                {
                    if (Prepared!=null)recorder.PauseAtBoundary(Prepared,nextOverview!,currentTurn,_previousTurnRejections,_proposalHistory);
                    try { File.Delete(pauseFlagPath); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        Console.Error.WriteLine($"[Arena] Best-effort pause flag cleanup failed for '{pauseFlagPath}': {ex.GetType().Name}: {ex.Message}");
                    }
                    finalStatus = "Paused";
                    completionReason = $"Cleanly paused at turn boundary after Turn {currentTurn} (next Turn={nextOverview?.Turn ?? (currentTurn + 1)}).";
                    Console.WriteLine($"[Arena] {completionReason}");
                    break;
                }
            }

            if (ct.IsCancellationRequested)
            {
                finalStatus = "Interrupted";
                completionReason = "Gracefully stopped by user cancellation (Ctrl+C).";
            }
        }
        catch (PlayerInputRequiredException ex)
        {
            finalStatus = "PausedForPlayerInput";
            completionReason = ex.Message;
            Console.Error.WriteLine($"[Arena] {completionReason}");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            finalStatus = "Interrupted";
            completionReason = "Gracefully stopped by user cancellation.";
        }
        catch (Exception ex)
        {
            finalStatus = "Failed";
            completionReason = $"{ex.GetType().Name}: {ex.Message}";
            Console.Error.WriteLine($"[Arena ERROR] {ex}");
        }
        finally
        {
            _bridge.AttachCultureChoiceTimeline(null);
            recorder.FinalizeRun(finalStatus, completionReason);
            Console.WriteLine($"[Arena] Match finalized ({finalStatus}: {completionReason})");
            Console.WriteLine($"[Arena] All prompts, reasoning traces, snapshots, and audit logs saved to: {recorder.RunDirectory}");
        }

        return recorder.RunDirectory;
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

    private async Task WaitForOutGameAndStartNewMatchAsync(CancellationToken ct)
    {
        Console.WriteLine("[Arena] Waiting for HUMANKIND main menu (RuntimeState_OutGame)...");
        var deadline = DateTimeOffset.UtcNow.AddSeconds(120);
        while (DateTimeOffset.UtcNow < deadline && !ct.IsCancellationRequested)
        {
            var st = await _bridge.GetSessionStatusAsync(ct);
            if (st.RuntimeState == "RuntimeState_OutGame" && !st.SandboxStarted)
                break;
            await Task.Delay(1500, ct);
        }

        await LobbyChoicesValidator.RequireValidAsync(_bridge, _config.NewGameOptions, ct);
        Console.WriteLine($"[Arena] Launching New Game: Slots={_config.NewGameOptions.SlotCount}, World={_config.NewGameOptions.WorldSize}, Speed={_config.NewGameOptions.GameSpeed}, Diff={_config.NewGameOptions.Difficulty}, EndGame={_config.NewGameOptions.EndGameConditions ?? "Default"}");
        var resp = await _bridge.StartNewGameAsync(_config.NewGameOptions, ct);
        Console.WriteLine($"[Arena] StartNewGame response: Accepted={resp.Accepted} | {resp.Message}");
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
