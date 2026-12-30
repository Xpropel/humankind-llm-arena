using System.Net;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public sealed partial class ArenaMatchRunner
{
    internal enum WakeUpWaveKind { None, Regular, Tactical }

    internal static int ComputeEffectiveWakeUpWaveCap(ArenaMatchConfig config)
    {
        if (config == null || config.MaxSubPhasesPerTurn <= 1)
            return 0;
        int requested = Math.Max(config.MaxSameTurnWakeUpWaves, config.MaxSubPhasesPerTurn - 1);
        return Math.Clamp(requested, 1, 5);
    }

    internal static int ReplyAllowance(ArenaMatchConfig config)
    {
        int normal = ComputeEffectiveWakeUpWaveCap(config);
        return normal > 0 && config.EnableTacticalBattles
            ? normal + Math.Clamp(config.MaxTacticalWakeUpWaves, 0, 60)
            : normal;
    }

    internal static int ComputeTacticalWakeUpWaveCap(ArenaMatchConfig config) =>
        ComputeEffectiveWakeUpWaveCap(config) > 0 && config.EnableTacticalBattles
            ? Math.Clamp(config.MaxTacticalWakeUpWaves, 0, 60)
            : 0;

    internal static WakeUpWaveKind ClassifySeatWakeUp(
        ReplyFrame.Signal? probe,
        bool confirm,
        int regularWavesSpent,
        int regularWaveCap,
        int tacticalWavesSpent,
        int tacticalWaveCap)
    {
        if (probe == null) return WakeUpWaveKind.None;
        if (probe.Categories.Length == 0)
            return confirm && regularWavesSpent < regularWaveCap ? WakeUpWaveKind.Regular : WakeUpWaveKind.None;

        bool actionableBattle = probe.HasActionableBattlePhase || probe.OwnTacticalPhase;
        bool hasBattleBlocker = probe.Categories.Any(c =>
            string.Equals(c, "ActiveBattle", StringComparison.OrdinalIgnoreCase));
        bool nonBattle = probe.HasNonBattleMandatory ||
                         probe.Categories.Any(c => !string.Equals(c, "ActiveBattle", StringComparison.OrdinalIgnoreCase));

        if ((actionableBattle || hasBattleBlocker) && !nonBattle)
        {
            if (tacticalWaveCap > 0)
                return tacticalWavesSpent < tacticalWaveCap ? WakeUpWaveKind.Tactical : WakeUpWaveKind.None;
            return regularWavesSpent < regularWaveCap ? WakeUpWaveKind.Regular : WakeUpWaveKind.None;
        }

        if (nonBattle)
        {
            if (regularWavesSpent < regularWaveCap) return WakeUpWaveKind.Regular;
            if (actionableBattle && tacticalWavesSpent < tacticalWaveCap) return WakeUpWaveKind.Tactical;
            return WakeUpWaveKind.None;
        }

        return regularWavesSpent < regularWaveCap ? WakeUpWaveKind.Regular : WakeUpWaveKind.None;
    }

    internal static bool ShouldSkipRepeatedWakeSignature(
        string? prevSig,
        string sig,
        bool repeatedClosingReview,
        bool actionableBattlePhase,
        string? alreadyRetriedSig,
        out bool consumeTacticalRetry)
    {
        consumeTacticalRetry = false;
        if (string.IsNullOrEmpty(prevSig) || !string.Equals(prevSig, sig, StringComparison.OrdinalIgnoreCase) || repeatedClosingReview)
            return false;
        if (actionableBattlePhase && !string.Equals(alreadyRetriedSig, sig, StringComparison.OrdinalIgnoreCase))
        {
            consumeTacticalRetry = true;
            return false;
        }
        return true;
    }

    internal static bool ShouldPollTurnAdvanceViews(string? currentSandboxState, bool hadActiveBattles, int retryCycle) =>
        currentSandboxState == "SandboxState_TurnFinish" || hadActiveBattles || retryCycle % 3 == 0;

    // A prior run's file name or a completed round is not a player's decision.
    // A marker is scoped to the loaded world, seat, turn and successful model call.
    internal sealed record EndTurnDecision(string GameId, string LoadId, int Turn, int Seat, string CallId, Guid Id)
    {
        private static string PathFor(string run, int turn, int seat) =>
            Path.Combine(run,"turns",$"turn_{turn:D4}",$"empire_{seat}","session_complete.marker");

        private string AttemptPath(string run) => PathFor(run, Turn, Seat) + "." + Id.ToString("N") + ".attempt";

        internal static void Save(string run, TurnMetaAndVictoryState frame, EmpireTurnSessionResult result)
        {
            if (!result.CalledEndTurnCleanly || result.ProviderFailed || result.ReplyExpired ||
                result.EmpireIndex != frame.EmpireIndex || string.IsNullOrWhiteSpace(result.EndTurnCallId) ||
                string.IsNullOrWhiteSpace(frame.GameId) || string.IsNullOrWhiteSpace(frame.LoadId))
                throw new InvalidDataException("No matching end_turn from this player.");
            var decision = new EndTurnDecision(frame.GameId, frame.LoadId, frame.Turn, frame.EmpireIndex,
                result.EndTurnCallId, Guid.NewGuid());
            string path = PathFor(run, frame.Turn, frame.EmpireIndex);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string draft = path + "." + decision.Id.ToString("N") + ".tmp";
            File.WriteAllBytes(draft, JsonSerializer.SerializeToUtf8Bytes(decision));
            File.Move(draft, path, true);
        }

        internal static EndTurnDecision? Read(string run, GameOverviewDto frame, int seat)
        {
            string path = PathFor(run, frame.ReadTurn(), seat);
            if (!File.Exists(path)) return null;
            EndTurnDecision? saved;
            try { saved = JsonSerializer.Deserialize<EndTurnDecision>(File.ReadAllBytes(path)); }
            catch (JsonException) { throw new InvalidDataException("Unverified end_turn marker. No orders submitted."); }
            if (saved == null || saved.GameId != frame.GameId || saved.LoadId != frame.LoadId ||
                saved.Turn != frame.Turn || saved.Seat != seat || string.IsNullOrWhiteSpace(saved.CallId) ||
                string.IsNullOrWhiteSpace(saved.GameId) || string.IsNullOrWhiteSpace(saved.LoadId) || saved.Id == Guid.Empty)
                throw new InvalidDataException("Saved player decision belongs to a different session, seat or turn.");
            return saved;
        }

        internal bool Attempted(string run) => File.Exists(AttemptPath(run));

        // A cancellation or lost HTTP response after this point is ambiguous. A new
        // attempt requires a new decision, including after an operator resumes.
        internal GameActionBatchRequest Claim(string run)
        {
            using var attempt = new FileStream(AttemptPath(run), FileMode.CreateNew, FileAccess.Write, FileShare.None);
            JsonSerializer.Serialize(attempt, this);
            attempt.Flush(flushToDisk:true);
            return new GameActionBatchRequest
            {
                ExpectedTurn = Turn,
                Commands = [new() { ActionId = CallId, ActionType = "end_turn" }]
            };
        }
    }

    // Barrier state is a duplicate-suppression observation, never evidence that
    // an order succeeded. Never expose this cross-seat status to a player.
    internal static HashSet<int> ObserveClosedSeats(TurnBarrierStatusDto barrier, int turn,
        IReadOnlyCollection<int> seats, ArenaMatchConfig config)
    {
        if (barrier?.Config == null || barrier.Empires == null || barrier.Turn != turn ||
            !barrier.BarrierEnabled || !barrier.Config.HoldTurnUntilLlmReady ||
            !barrier.Config.SuppressNativeAiBrainOnLlmEmpires || barrier.Config.AutoDelegateActiveBattlesOnEndTurn ||
            barrier.Config.EnableTacticalBattles != config.EnableTacticalBattles ||
            barrier.Config.RequireManualBattles != config.RequireManualBattles)
            throw new InvalidDataException("Current turn barrier is unavailable or player controls changed.");
        var closed = new HashSet<int>();
        foreach (int seat in seats)
        {
            var rows = barrier.Empires.Where(x => x?.EmpireIndex == seat).ToArray();
            if (rows.Length != 1 || !rows[0].IsLlmControlled ||
                barrier.Config.LlmControlledEmpireIndices?.Count(i => i == seat) != 1)
                throw new InvalidDataException("Missing or ambiguous player seat in the current barrier.");
            if (!rows[0].IsAlive || rows[0].HasSubmittedEndTurnForCurrentTurn || rows[0].IsEngineReady==true)
                closed.Add(seat);
            else if (!rows[0].IsEngineReady.HasValue)
                throw new InvalidDataException("The engine did not report readiness for a controlled seat.");
        }
        return closed;
    }

    internal static bool ConfirmedElimination(GameOverviewDto game,TurnBarrierStatusDto state,int turn,int seat) =>
        seat>=0 && seat<game.NumberOfMajorEmpires && game.IsInGame && game.Turn==turn &&
        state is {BarrierEnabled:true,Config.Enabled:true,Config.HoldTurnUntilLlmReady:true,
            Config.SuppressNativeAiBrainOnLlmEmpires:true,Config.AutoDelegateActiveBattlesOnEndTurn:false} &&
        state.Turn==turn && game.GameId==state.GameId && !string.IsNullOrEmpty(game.GameId) &&
        game.LoadId==state.LoadId && !string.IsNullOrEmpty(game.LoadId) && game.SandboxFrame>=0 &&
        state.SandboxFrame>=game.SandboxFrame && state.Config.LlmControlledEmpireIndices.Count(i=>i==seat)==1 &&
        game.MajorEmpires.Where(e=>e.EmpireIndex==seat).ToArray() is [{IsAlive:false}] &&
        state.Empires.Where(e=>e.EmpireIndex==seat).ToArray() is [{IsLlmControlled:true,IsAlive:false}];

    internal static bool UnverifiedEndTurn(GameActionResultDto row) =>
        row.IsTimeout || row.OutcomeKind == OrderOutcomeKind.PendingOrUnverified ||
        row.OrderResponse is "Timeout" or "BarrierReleased" or "PendingUnverified" or "TimeoutPendingVerification";

    internal static bool IsAcceptedValidReady(GameActionResultDto row, bool empireMarkedReady) =>
        empireMarkedReady &&
        row.Succeeded &&
        !row.IsTimeout &&
        row.ActionType == "end_turn" &&
        row.OrderType == "OrderEmpireReady" &&
        row.OrderResponse == "Valid" &&
        row.PostOrderResponse == "Valid";

    internal static string FormatEndTurnWaitMessage(int turn, int seat, GameActionResultDto row, bool empireMarkedReady) =>
        IsAcceptedValidReady(row, empireMarkedReady)
            ? $"  [End T{turn} E{seat}] Ready order accepted (Valid); awaiting other seats / engine turn advance without resubmitting."
            : $"  [End T{turn} E{seat}] Unverified. Waiting for the engine without resubmitting.";

    // Local record only. Never invent an engine response or failure flags when
    // cancellation aborts an already-claimed Step-D end_turn dispatch in flight.
    private static void RecordInterruptedEndTurn(
        MatchTelemetryRecorder recorder,
        int turn,
        int seat,
        GameActionBatchRequest request)
    {
        var results = request.Commands.Select(cmd => new GameActionResultDto
        {
            ActionId = cmd.ActionId,
            ActionType = cmd.ActionType,
            OutcomeKind = OrderOutcomeKind.PendingOrUnverified,
            VerificationMessage = "Interrupted dispatch. No bound game response available."
        }).ToList();
        var interrupted = new GameActionBatchResponse
        {
            EmpireIndex = seat,
            Turn = turn,
            TotalCommands = results.Count,
            SucceededCount = 0,
            FailedCount = results.Count,
            EmpireMarkedReady = false,
            Results = results
        };
        recorder.RecordActionExecution(turn, subPhase: 99, seat, request, interrupted);
    }

    // Check every outstanding decision before releasing the first seat. The
    // only writer of an end_turn is this pass. The wait loop performs reads.
    internal async Task<GameOverviewDto> SubmitPlayerEndsAsync(GameOverviewDto frame, int[] seats, MatchTelemetryRecorder recorder,
        CancellationToken ct, IReadOnlySet<int>? withdrawn=null)
    {
        int turn = frame.ReadTurn();
        async Task<TurnBarrierStatusDto> Register()=>_config.RequireModelDecisions &&
            frame.SandboxFrame is >=0 ? await ReadSeatRegisterAsync(frame.GameId,frame.LoadId,frame.ReadFrame(),ct)
                ?? throw new PlayerInputRequiredException(turn,seats.Min()) : await _bridge.GetTurnBarrierStatusAsync(ct);
        var register = await Register();
        if (seats.Any(i=>LifeChangedAtRelease(frame,register,i)))
        {
            var live=await _bridge.GetOverviewAsync(fresh:true,ct);
            if(live.GameId!=frame.GameId || live.LoadId!=frame.LoadId || live.Turn!=turn ||
               live.ReadFrame()<frame.ReadFrame() || live.NumberOfMajorEmpires!=frame.NumberOfMajorEmpires)
                throw new InvalidDataException("Unbound turn at withdrawal.");
            frame=live;
            register=await Register();
        }
        var eliminated=CheckReleaseRoster(frame,register,seats,withdrawn,_config);
        var closed = ObserveClosedSeats(register, turn, seats, _config);
        recorder.ObserveReadyWait(frame,register);
        var pending = new List<EndTurnDecision>();
        foreach (int seat in seats)
        {
            if (closed.Contains(seat)) continue;
            var decision = EndTurnDecision.Read(recorder.RunDirectory, frame, seat);
            if (decision == null || decision.Attempted(recorder.RunDirectory))
                throw new PlayerInputRequiredException(turn, seat);
            pending.Add(decision);
        }

        if (eliminated.Length>0) recorder.RecordEliminations(frame,register,eliminated);
        foreach (var decision in pending)
        {
            ct.ThrowIfCancellationRequested();
            var request = decision.Claim(recorder.RunDirectory);
            GameActionBatchResponse response;
            try
            {
                response = await _bridge.ExecuteActionsAsync(decision.Seat, request, ct);
            }
            catch (Exception) when (ct.IsCancellationRequested)
            {
                RecordInterruptedEndTurn(recorder, turn, decision.Seat, request);
                throw;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested &&
                ex is HttpRequestException or OperationCanceledException or JsonException or InvalidDataException)
            {
                throw new InvalidDataException($"T{turn} E{decision.Seat} readiness is unverified after transport failure. The request was consumed and will not be replayed.",ex);
            }
            recorder.RecordActionExecution(turn, subPhase: 99, decision.Seat, request, response);
            var result = response.Results.Single();
            if (UnverifiedEndTurn(result))
            {
                Console.WriteLine(FormatEndTurnWaitMessage(turn, decision.Seat, result, response.EmpireMarkedReady));
                continue;
            }
            if (result.Succeeded && response.EmpireMarkedReady) continue;
            // A race can leave a genuine rejection alongside an already ready
            // engine seat. Keep the ticket unchanged and observe separately.
            var live = await _bridge.GetOverviewAsync(fresh:true,ct);
            if (live.IsInGame && live.Turn == turn + 1 && decision == pending[^1]) return frame;
            if (!live.IsInGame || live.Turn != turn || !ObserveClosedSeats(
                await _bridge.GetTurnBarrierStatusAsync(ct), turn, seats, _config).Contains(decision.Seat))
                throw new PlayerInputRequiredException(turn, decision.Seat);
        }
        return frame;
    }

    internal static bool ShouldRequestFreshTurnAdvancePoll(string? previousState, string? currentState, bool hadActiveBattles, bool phaseChanged) =>
        previousState == "SandboxState_TurnFinish" || currentState == "SandboxState_TurnFinish" || hadActiveBattles || phaseChanged;

    internal static string ActiveBattlePhaseSignature(IEnumerable<EmpireCompleteHumanView?> views, int turn, out bool hasActive)
    {
        var tokens = views.Where(v => v?.Meta != null && v.Meta.Turn == turn && v.Meta.IsAlive && v.Military?.ActiveBattles != null)
            .SelectMany(v => v!.Military.ActiveBattles.Where(b => b != null && !b.IsFinished && b.BattleGuid != 0UL)
                .OrderBy(b => b.BattleGuid).Select(b => $"{v.Meta.EmpireIndex}:{b.BattleGuid}:{b.BattleState}:{b.CurrentRound}:{b.EmpirePlayingIndex}"))
            .ToArray();
        hasActive = tokens.Length > 0;
        return hasActive ? string.Join(";", tokens) : string.Empty;
    }

    internal static bool IsMatchOngoing(string? endGameStatus, string? sandboxState = null)
    {
        if (string.Equals(sandboxState, "SandboxState_GameOver", StringComparison.OrdinalIgnoreCase))
            return false;
        if (string.IsNullOrWhiteSpace(endGameStatus)) return true;
        // In vanilla HUMANKIND (EndGameController.UpdateEndGameStatus), LastTurn is the FINAL PLAYABLE TURN
        // before Sandbox transitions to EndGame / SandboxState_GameOver at the end of that turn.
        return endGameStatus.Equals("NotEnded", StringComparison.OrdinalIgnoreCase) ||
               endGameStatus.Equals("LastTurn", StringComparison.OrdinalIgnoreCase) ||
               endGameStatus.Equals("None", StringComparison.OrdinalIgnoreCase) ||
               endGameStatus.Equals("InProgress", StringComparison.OrdinalIgnoreCase) ||
               endGameStatus.Equals("Undefined", StringComparison.OrdinalIgnoreCase);
    }

    internal int TransientRetryDelayMs { get; set; } = 250;

    internal static bool IsTransientBridgePollError(HttpRequestException ex) =>
        ex.StatusCode is null
            or HttpStatusCode.ServiceUnavailable
            or HttpStatusCode.GatewayTimeout
            or HttpStatusCode.BadGateway
            or HttpStatusCode.RequestTimeout;

    internal async Task<TelegramFeedDto?> TryReadTelegramsWithRetryAsync(int currentTurn, CancellationToken ct)
    {
        int sinceTurn = Math.Max(0, currentTurn - 1);
        const int maxAttempts = 3;
        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                return await _bridge.GetAllTelegramsAsync(sinceTurn, ct);
            }
            catch (HttpRequestException ex) when (IsTransientBridgePollError(ex) && !ct.IsCancellationRequested)
            {
                if (attempt < maxAttempts)
                {
                    Console.WriteLine($"  [Telegrams T{currentTurn}] Transient read error ({ex.StatusCode?.ToString() ?? "Transport"}: {ex.Message}); retry {attempt}/{maxAttempts - 1}...");
                    await Task.Delay(TransientRetryDelayMs * attempt, ct);
                    continue;
                }
                Console.WriteLine($"  [Telegrams T{currentTurn}] Warning: transient telegram feed stall persisted after {maxAttempts} attempts ({ex.StatusCode?.ToString() ?? "Transport"}: {ex.Message}); continuing turn transition.");
                return null;
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                if (attempt < maxAttempts)
                {
                    Console.WriteLine($"  [Telegrams T{currentTurn}] Transient read timeout; retry {attempt}/{maxAttempts - 1}...");
                    await Task.Delay(TransientRetryDelayMs * attempt, ct);
                    continue;
                }
                Console.WriteLine($"  [Telegrams T{currentTurn}] Warning: transient telegram feed timeout persisted after {maxAttempts} attempts; continuing turn transition.");
                return null;
            }
        }
        return null;
    }

    private async Task<GameOverviewDto?> TryPollTurnAdvanceOverviewAsync(int currentTurn, CancellationToken ct)
    {
        try
        {
            return await _bridge.GetOverviewAsync(fresh: true, ct);
        }
        catch (HttpRequestException ex) when (IsTransientBridgePollError(ex) && !ct.IsCancellationRequested)
        {
            Console.WriteLine($"  [WaitTurn T{currentTurn}] Transient bridge poll error ({ex.StatusCode?.ToString() ?? "Transport"}: {ex.Message}); continuing poll window...");
            return null;
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            Console.WriteLine($"  [WaitTurn T{currentTurn}] Transient bridge overview poll timeout; continuing poll window...");
            return null;
        }
    }

    private async Task<EmpireCompleteHumanView?[]?> TryPollTurnAdvanceViewsAsync(
        int currentTurn,
        IReadOnlyList<EmpireSummaryDto> aliveLlmEmpires,
        bool requestFresh,
        bool sequential,
        CancellationToken ct)
    {
        try
        {
            if (!sequential)
                return await Task.WhenAll(aliveLlmEmpires.Select(e => _bridge.GetEmpireHumanViewAsync(e.EmpireIndex, includeHexes: false, fresh: requestFresh, ct)));
            var list = new EmpireCompleteHumanView?[aliveLlmEmpires.Count];
            for (int i = 0; i < aliveLlmEmpires.Count; i++)
                list[i] = await _bridge.GetEmpireHumanViewAsync(aliveLlmEmpires[i].EmpireIndex, includeHexes: false, fresh: requestFresh, ct);
            return list;
        }
        catch (HttpRequestException ex) when (IsTransientBridgePollError(ex) && !ct.IsCancellationRequested)
        {
            Console.WriteLine($"  [WaitTurn T{currentTurn}] Transient bridge view poll error ({ex.StatusCode?.ToString() ?? "Transport"}: {ex.Message}); continuing poll window...");
            return null;
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            Console.WriteLine($"  [WaitTurn T{currentTurn}] Transient bridge view poll timeout; continuing poll window...");
            return null;
        }
    }

    internal static (int RegularWaves, int TacticalWaves) ApplyAttemptedWakeUpWaveQuota(
        int currentRegularWaves,
        int currentTacticalWaves,
        Dictionary<int, int> seatRegularWaves,
        IEnumerable<(int Seat, WakeUpWaveKind Kind, int SeatRegularWave)> targets,
        IReadOnlySet<int> attemptedSet)
    {
        if (attemptedSet.Count == 0)
            return (currentRegularWaves, currentTacticalWaves);
        bool anyRegular = false, anyTactical = false;
        foreach (var (seat, kind, seatNextRegular) in targets)
        {
            if (!attemptedSet.Contains(seat)) continue;
            if (kind == WakeUpWaveKind.Regular)
            {
                anyRegular = true;
                seatRegularWaves[seat] = seatNextRegular;
            }
            else if (kind == WakeUpWaveKind.Tactical)
            {
                anyTactical = true;
            }
        }
        return (anyRegular ? currentRegularWaves + 1 : currentRegularWaves,
            anyTactical ? currentTacticalWaves + 1 : currentTacticalWaves);
    }

    private static void ChargeAttemptedWakeUpWave(
        SameTurnInputState inputs,
        int wave,
        IEnumerable<(int Seat, WakeUpWaveKind Kind, int SeatRegularWave)> targets,
        IReadOnlySet<int> attemptedSet)
    {
        _ = wave;
        (inputs.RegularWaves, inputs.TacticalWaves) = ApplyAttemptedWakeUpWaveQuota(
            inputs.RegularWaves, inputs.TacticalWaves, inputs.SeatRegularWaves, targets, attemptedSet);
    }

    private void RestoreResumedPendingSeats(
        TrialReplies resumed,
        Dictionary<int, EmpireCompleteHumanView> turnStartViews,
        SameTurnInputState inputs,
        int currentTurn)
    {
        foreach (int seat in resumed.TacticalPending)
        {
            ulong preferred = resumed.TacticalReceipts.TryGetValue(seat, out var receipt) ? receipt.BattleGuid : 0UL;
            if (!turnStartViews.TryGetValue(seat, out var held) ||
                !TryBindHeldActiveBattleForContinuation(_config, held, seat, currentTurn, out ulong liveBattleGuid, out string liveBlocker, preferred))
                throw new InvalidDataException("No verified manual battle at the strategic limit. No calls made.");
            if (receipt != null && (receipt.BattleGuid != liveBattleGuid ||
                receipt.MandatoryBlockerSignature != liveBlocker ||
                receipt.SandboxFrame > held.Meta.SandboxFrame))
                throw new InvalidDataException("Held manual battle no longer matches the recorded tactical continuation receipt. No calls made.");
        }
        foreach (int seat in resumed.DraftPending)
            if (!turnStartViews.TryGetValue(seat, out var draftView) || !OwnDraftAtLimit(_config, draftView, seat, currentTurn))
                throw new InvalidDataException("No outstanding own draft in this seat. No calls made.");
        foreach (int seat in resumed.ClosingPending)
        {
            if (!turnStartViews.TryGetValue(seat, out var closingView) || closingView?.Meta == null ||
                !closingView.Meta.IsAlive || closingView.Meta.IsReady != false ||
                !EmpireTurnToolSession.HasDecisionFrame(closingView) || closingView.UnavailableSections?.Count != 0)
                throw new InvalidDataException("No verified closing-reply seat at the strategic limit. No calls made.");
            bool needsReview = resumed.ReviewPending.Contains(seat);
            inputs.AddPending(_config, closingView.Meta, new EmpireTurnSessionResult
            {
                EmpireIndex = seat,
                TotalRounds = Math.Clamp(_config.PlayerRoundsPerTurn, 1, 100),
                PromptTokens = 1,
                ClosingReplyAtLimit = true,
                ClosingReviewRequired = needsReview,
                FailedToolAttempts = needsReview ? 1 : 0
            });
        }
        inputs.NoEnd.UnionWith(resumed.DraftPending);
        inputs.NoEnd.UnionWith(resumed.TacticalPending);
        inputs.RegularWaves = resumed.RegularWaves;
        inputs.TacticalWaves = resumed.TacticalWaves;
        foreach (var (seat, spent) in resumed.SeatRegularWaves)
            inputs.SeatRegularWaves[seat] = spent;
    }

    private static void PrintTurnLeaderboard(GameOverviewDto ov)
    {
        foreach (var e in ov.MajorEmpires.OrderByDescending(x => x.Fame))
        {
            string enName = OfficialEnglishLocalization.ToPureEnglishName(e.EmpireName, e.CurrentFactionName);
            Console.WriteLine($"  #{e.EmpireIndex} {enName,-18} | {e.CurrentFactionName,-28} | Era {e.EraIndex} | Fame {e.Fame,6:F0} | Stars {HumankindArena.CliHost.EraDisplay.StarProgress(e.EraStarsCount,e.EraStarsRequired)} | Cities {e.CityCount}/{e.CityCap} | Armies {e.ArmyCount}");
        }
        Console.Out.Flush();
    }
}
