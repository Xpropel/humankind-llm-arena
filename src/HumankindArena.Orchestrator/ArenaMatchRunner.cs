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

    // A cancellation during synchronous boundary serialization must not invalidate
    // the pause after its checkpoint has been flushed and the digest recorded.
    internal static bool InterruptedAtExit(bool cancelled, bool prepared, string status)
        => cancelled && !(prepared && status == "Paused");

    public async Task<string> RunMatchAsync(
        int waitForGameSeconds,
        bool attachExisting,
        CancellationToken ct,
        string? resumeRunDirectory = null,
        bool startFresh = false)
    {
        if (Prepared != null && !string.IsNullOrWhiteSpace(resumeRunDirectory))
            RecordingSpace.Require(resumeRunDirectory);
        var overview=await ConnectMatchAsync(waitForGameSeconds,attachExisting,ct,resumeRunDirectory,startFresh);
        var registered=Reentry?.Controllers(_config,Prepared,overview,Replies?.Controllers);
        if (!string.IsNullOrWhiteSpace(resumeRunDirectory))
            MatchTelemetryRecorder.ValidateResume(resumeRunDirectory, overview, _config);
        await PrepareRunAsync(ct, overview);
        HeldFirstSend? held = null;
        var recorder = HeldAdvance is { } permit
            ? await MatchTelemetryRecorder.ContinueHeldAsync(_config, permit, async token =>
              {
                  (overview, held) = await VerifyRestoredHeldAsync(permit, token);
              }, token => RecheckHeldControlAsync(permit, token), ct)
            : Replies is { Boundary: {} pauseReceipt } continuation
            ? await MatchTelemetryRecorder.ContinueBoundaryAsync(_config, resumeRunDirectory!, pauseReceipt,
                async token =>
                {
                    overview = await VerifyBoundaryAsync(continuation,overview,resumeRunDirectory!,token);
                    Reentry?.RequireEligible(overview,false);
                },ct)
            : Replies is { OfficialContinuation: true } change
                ? MatchTelemetryRecorder.ContinueOfficial(_config, resumeRunDirectory!, change, overview, ct)
                : new MatchTelemetryRecorder(_config, resumeRunDirectory: resumeRunDirectory);
        // Select a storage format only once. Reopened directories inherit their manifest.
        if (Prepared != null && _config.CompactActionViews && string.IsNullOrWhiteSpace(resumeRunDirectory))
            recorder.EnablePackedActionViews();
        recorder.UpdateGameMetadata(overview);
        Console.WriteLine($"[Arena] Telemetry Archive Directory: {recorder.RunDirectory}{(!string.IsNullOrWhiteSpace(resumeRunDirectory) ? " (RESUMED IN-PLACE)" : "")}");
        var llmEmpireIndices = registered ?? Replies?.Controllers.ToList() ?? _config.SelectPlayerSeats(overview);
        if (llmEmpireIndices.Count == 0) throw new InvalidOperationException("No live player seats selected.");
        _previousTurnRejections.Clear();
        var priorNotes=new System.Collections.Concurrent.ConcurrentDictionary<int,(PriorDistrictHistory Sites,EarlierMoveGoal Goals)>();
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
        var barrierStatus=Replies==null ? await ReserveAsync(handoff?initialSeats.ToList():llmEmpireIndices,ct)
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
            SurvivorWindow? preceding = null;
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
                if (turnsExecuted == 0 && held != null && currentTurn != held.Turn) throw HeldFirstSend.Refused();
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

                var resumed=Replies?.Turn==currentTurn && Replies.Boundary==null ? Replies : null;
                Reentry?.RequireEligible(overview,handoff);
                var start=await CaptureTurnOpeningAsync(recorder,overview,llmEmpireIndices,initialSeats,handoff,
                    resumed!=null,turnsExecuted==0 && resumeRunDirectory!=null,turnsExecuted,ct,preceding);
                overview=start.Game;
                if (!IsMatchOngoing(overview.EndGameStatus,overview.CurrentSandboxState))
                {
                    var terminal=await PublishedEndAsync(overview,ct);
                    recorder.RecordTurnMetrics(currentTurn,0,terminal,0,0,0,played:false);
                    (finalStatus,completionReason)=RecordEnd(recorder,terminal,overview);
                    break;
                }
                if (start.PauseReason is { } reason) { finalStatus="Paused"; completionReason=reason; break; }
                var aliveLlmEmpires=start.Living;
                if (aliveLlmEmpires.Count == 0)
                {
                    await VerifyNoLiveControllersAsync(overview,llmEmpireIndices,ct);
                    finalStatus = "Completed";
                    completionReason = "No alive LLM-controlled empires remaining.";
                    break;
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
                var (playerStart,turnStartViews)=(start.Game,start.Views);
                if (handoff)
                {
                    ScenarioRunner.RequireBarrier(await _bridge.GetTurnBarrierStatusAsync(ct),playerStart,initialSeats);
                    bool prepIdMatch = playerStart.Session?.PreparationId == Prepared!.Id;
                    bool prepStateHeld = playerStart.Session?.PreparationState == "Held";
                    bool turnMatch = Prepared.Turn == currentTurn;
                    bool fingerprintMatch = Prepared.Fingerprint == ScenarioPlan.Fingerprint(turnStartViews);
                    bool seatCountMatch = HandoffSeatsMatch(llmEmpireIndices,modelSeats,playerStart,turnStartViews);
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
                        recorder.ScenarioReferenceJson(new { Prepared.Id,Prepared.Turn,Prepared.Fingerprint,FingerprintVersion=OpeningDecisions.Version,
                            StopTurn=_config.MaxTurns+1,playerStart.GameId,playerStart.LoadId,playerStart.SandboxFrame,Players=Reentry==null?modelSeats:llmEmpireIndices.ToArray(),
                            _config.RequireManualBattles,Build=TrialBuild.Current(playerStart.Modules,_manuals),Verified=true }));
                    if (llmEmpireIndices.Count!=initialSeats.Length)
                    {
                        var handover=await ReserveAsync(llmEmpireIndices,ct);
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
                    inputs.Waves=resumed.SchedulerWave;
                    AddUsage(resumed.Input,resumed.Output,resumed.Reasoning);
                    Console.WriteLine($"[Arena] Continuing T{currentTurn} with {resumed.Interrupted.Count} provider interruption(s) and {resumed.Pending.Length} pending player response(s). No input budget renewed.");
                }
                // Step A+B: Interactive Multi-Round Native Tool-Calling Turn Sessions across all alive LLM empires
                var authority=start.Authority ?? await _bridge.GetTurnBarrierStatusAsync(ct);
                if (turnsExecuted == 0 && HeldAdvance is { } approval)
                    approval.RequireCurrent(playerStart, authority, _config, resumed ?? throw HeldFirstSend.Refused());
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
                if (turnsExecuted == 0 && held != null && !openSessions.SetEquals([held.Seat])) throw HeldFirstSend.Refused();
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
                            if (turnsExecuted == 0 && held != null) toolSession.BindHeldInput(held, view);
                            var opening=pause==null?recorder.PreviewIssues.Opening(prevRej,view,emp.EmpireIndex,currentTurn):prevRej;
                            if (priorNotes.TryRemove(emp.EmpireIndex,out var notes) && pause==null)
                            {
                                opening=notes.Sites.Opening(opening,view,emp.EmpireIndex,currentTurn);
                                opening=notes.Goals.Opening(opening,view,emp.EmpireIndex,currentTurn);
                            }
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
                                    priorNotes[emp.EmpireIndex]=(toolSession.DistrictHistory,toolSession.EarlierGoals);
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
                if (turnsExecuted == 0 && held is {Committed:false}) throw HeldFirstSend.Refused();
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
                GameOverviewDto? observedBoundary=null;
                if (!IsMatchOngoing(beforeRelease.EndGameStatus,beforeRelease.CurrentSandboxState))
                    observedBoundary=beforeRelease;
                else if (beforeRelease.Turn==currentTurn)
                {
                    var release=await ReleaseWithChecksAsync(beforeRelease,modelSeats.Union(inputs.Withdrawn).Order().ToArray(),
                        recorder,ct,inputs.Withdrawn,llmEmpireIndices);
                    beforeRelease=release.Before;
                    observedBoundary=release.Boundary;
                }

                if (observedBoundary==null)
                {
                    var tgFeed=await TryReadTelegramsWithRetryAsync(currentTurn,ct);
                    if (tgFeed!=null)recorder.RecordNewTelegrams(tgFeed,currentTurn);
                }
                var nextOverview=observedBoundary ??
                    await WaitForTurnAdvanceAsync(currentTurn,aliveLlmEmpires,recorder,inputs,AddUsage,ct);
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
                        turnPromptTokens,turnCompletionTokens,turnReasoningTokens,
                        beforeRelease.Turn==currentTurn && !ReferenceEquals(beforeRelease,boundary) ? beforeRelease : null,nextOverview);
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
                var pause = RecordingSpace.AtBoundary(Prepared != null, currentTurn < _config.MaxTurns,
                    File.Exists(pauseFlagPath), recorder.RunDirectory);
                if (pause != RecordingSpace.Pause.None)
                {
                    if (Prepared!=null)recorder.PauseAtBoundary(Prepared,nextOverview!,currentTurn,_previousTurnRejections,_proposalHistory);
                    if (pause == RecordingSpace.Pause.Manual)
                    {
                        try { File.Delete(pauseFlagPath); }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            Console.Error.WriteLine($"[Arena] Best-effort pause flag cleanup failed for '{pauseFlagPath}': {ex.GetType().Name}: {ex.Message}");
                        }
                    }
                    finalStatus = "Paused";
                    completionReason = pause == RecordingSpace.Pause.Space
                        ? RecordingSpace.PauseReason
                        : $"Cleanly paused at turn boundary after Turn {currentTurn} (next Turn={nextOverview?.Turn ?? (currentTurn + 1)}).";
                    Console.WriteLine($"[Arena] {completionReason}");
                    break;
                }
                preceding = _config.PauseOnSoleSurvivor && Prepared != null && nextOverview != null
                    ? new(playerStart, nextOverview, llmEmpireIndices.ToArray()) : null;
            }

            if (InterruptedAtExit(ct.IsCancellationRequested, Prepared != null, finalStatus))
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
}
