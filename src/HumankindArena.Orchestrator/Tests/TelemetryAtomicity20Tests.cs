using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

internal static class TelemetryAtomicity20Tests
{
    private static void DefaultAssert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    internal static void Run(Action<string, Action> runTest)
    {
        runTest("TelemetryAtomicity20-1: standalone RecordActionExecution, RecordToolCall, RecordLlmCall and RecordBridgeFeedback immediately persist match_manifest.json without FinalizeRun",
            () => TestStandaloneWritersPersistManifestImmediately(DefaultAssert));
        runTest("TelemetryAtomicity20-2: CommitTool atomically updates action_audit.jsonl, tool_calls.jsonl and match_manifest.json in a single flush",
            () => TestCommitToolAtomicSingleFlush(DefaultAssert));
        runTest("TelemetryAtomicity20-3: concurrent multi-seat telemetry writes keep match_manifest.json counters exact against JSONL counts with zero split-lock drift",
            () => TestConcurrentMultiSeatNoSplitLockDrift(DefaultAssert));
        runTest("TelemetryAtomicity20-4: Step-D Readiness in-flight cancellation records interrupted end_turn to action_audit.jsonl and match_manifest.json while propagating OperationCanceledException",
            () => TestReadinessInFlightCancellationAudit(DefaultAssert));
    }

    internal static void Run(Action<bool, string> assert)
    {
        TestStandaloneWritersPersistManifestImmediately(assert);
        TestCommitToolAtomicSingleFlush(assert);
        TestConcurrentMultiSeatNoSplitLockDrift(assert);
        TestReadinessInFlightCancellationAudit(assert);
    }

    private static MatchManifestRecord ReadManifest(string runDir) =>
        JsonSerializer.Deserialize<MatchManifestRecord>(
            ManifestFile.ReadText(Path.Combine(runDir, "match_manifest.json")))!;

    private static void TestStandaloneWritersPersistManifestImmediately(Action<bool, string> assert)
    {
        var root = Directory.CreateTempSubdirectory("tel-standalone20-");
        try
        {
            var log = new MatchTelemetryRecorder(new ArenaMatchConfig
            {
                RunsOutputDirectory = root.FullName,
                RequireModelDecisions = false
            });
            string FileAt(string name) => Path.Combine(log.RunDirectory, name);

            assert(log.ManifestFlushCount == 1, $"Expected initial ctor manifest flush count 1, got {log.ManifestFlushCount}.");
            var initial = ReadManifest(log.RunDirectory);
            assert(initial.TotalCommandsExecuted == 0 && initial.TotalToolCalls == 0 && initial.TotalLlmCalls == 0,
                "Fresh manifest should start with zero telemetry counts.");

            // 1. Standalone RecordActionExecution with a 2-command batch (1 Applied + 1 end_turn TurnControl)
            var moveCmd = new GameActionCommandDto { ActionId = "act-1", ActionType = "move_army" };
            var endCmd = new GameActionCommandDto { ActionId = "act-2", ActionType = "end_turn" };
            var batchReq = new GameActionBatchRequest { ExpectedTurn = 4, Commands = [moveCmd, endCmd] };
            var batchResp = new GameActionBatchResponse
            {
                EmpireIndex = 0,
                Turn = 4,
                TotalCommands = 2,
                SucceededCount = 1,
                FailedCount = 1,
                Results =
                [
                    new GameActionResultDto
                    {
                        ActionId = moveCmd.ActionId,
                        ActionType = moveCmd.ActionType,
                        Succeeded = true,
                        OutcomeKind = OrderOutcomeKind.Applied,
                        OrderResponse = "Valid"
                    },
                    new GameActionResultDto
                    {
                        ActionId = endCmd.ActionId,
                        ActionType = endCmd.ActionType,
                        Succeeded = false,
                        OutcomeKind = OrderOutcomeKind.Failed,
                        OrderResponse = "Rejected"
                    }
                ]
            };
            log.RecordActionExecution(turn: 4, subPhase: 99, empireIndex: 0, batchReq, batchResp);

            var afterAction = ReadManifest(log.RunDirectory);
            assert(log.ManifestFlushCount == 2,
                $"Standalone 2-command RecordActionExecution should flush manifest once (got {log.ManifestFlushCount}).");
            assert(afterAction.TotalCommandsExecuted == 2 &&
                   afterAction.AppliedOrders == 1 &&
                   afterAction.TurnControlRows == 1 &&
                   afterAction.TotalCommandsSucceeded == 1 &&
                   afterAction.TotalCommandsFailed == 1 &&
                   File.ReadLines(FileAt("action_audit.jsonl")).Count() == 2,
                "Standalone RecordActionExecution did not persist matching manifest counters without FinalizeRun.");

            // 2. Standalone RecordToolCall (rejected gate, then accepted gate)
            log.RecordToolCall(new ToolCallAuditLine
            {
                Turn = 4,
                Round = 1,
                EmpireIndex = 0,
                ToolCallId = "gate-reject",
                ToolName = "end_turn",
                Succeeded = false,
                IsEndTurnGate = true,
                ErrorCode = "MandatoryDecisionsPending"
            });
            var afterRejectedGate = ReadManifest(log.RunDirectory);
            assert(log.ManifestFlushCount == 3 &&
                   afterRejectedGate.TotalToolCalls == 1 &&
                   afterRejectedGate.TotalGateRejections == 1 &&
                   File.ReadLines(FileAt("tool_calls.jsonl")).Count() == 1,
                "Standalone RecordToolCall (rejected gate) did not immediately persist match_manifest.json.");

            log.RecordToolCall(new ToolCallAuditLine
            {
                Turn = 4,
                Round = 2,
                EmpireIndex = 0,
                ToolCallId = "gate-pass",
                ToolName = "end_turn",
                Succeeded = true,
                IsEndTurnGate = true
            });
            var afterPassedGate = ReadManifest(log.RunDirectory);
            assert(log.ManifestFlushCount == 4 &&
                   afterPassedGate.TotalToolCalls == 2 &&
                   afterPassedGate.TotalGateRejections == 1 &&
                   File.ReadLines(FileAt("tool_calls.jsonl")).Count() == 2,
                "Standalone RecordToolCall (accepted gate) did not immediately persist match_manifest.json.");

            // 3. Standalone RecordLlmCall
            log.RecordLlmCall(
                turn: 4, subPhase: 1, callIndexWithinTurn: 1, empireIndex: 0,
                empireName: "Empire0", factionName: "Faction_Test", eraIndex: 1,
                systemPrompt: "sys", userPromptMarkdown: "usr",
                callResult: new LlmStreamCallResult
                {
                    Succeeded = true,
                    PromptTokens = 500,
                    CompletionTokens = 120,
                    ReasoningTokens = 40,
                    CachedTokens = 100
                },
                parsed: new ParsedTurnDecision { ParseSucceeded = true },
                round: 1, subPhaseIndex: 1, phaseKind: ActionAuditPhaseKind.Interactive);
            var afterLlm = ReadManifest(log.RunDirectory);
            assert(log.ManifestFlushCount == 5 &&
                   afterLlm.TotalLlmCalls == 1 &&
                   afterLlm.TotalPromptTokens == 500 &&
                   afterLlm.TotalCompletionTokens == 120 &&
                   afterLlm.TotalReasoningTokens == 40 &&
                   afterLlm.TotalCachedTokens == 100 &&
                   File.ReadLines(FileAt("llm_calls.jsonl")).Count() == 1,
                "Standalone RecordLlmCall did not immediately persist LLM counters and token totals to match_manifest.json.");

            // 4. Standalone RecordBridgeFeedback
            log.RecordBridgeFeedback(new BridgeFeedbackRecordDto
            {
                Turn = 4,
                EmpireIndex = 0,
                Type = "diagnostic",
                Severity = "info",
                Issue = "test"
            });
            var afterFeedback = ReadManifest(log.RunDirectory);
            assert(log.ManifestFlushCount == 6 &&
                   afterFeedback.TotalBridgeFeedbackItems == 1 &&
                   File.ReadLines(FileAt("bridge_feedback.jsonl")).Count() == 1,
                "Standalone RecordBridgeFeedback did not immediately persist match_manifest.json.");

            assert(!Directory.EnumerateFiles(log.RunDirectory, "*.tmp", SearchOption.AllDirectories).Any(),
                "Unexpected leftover .tmp files after standalone telemetry writes.");
        }
        finally
        {
            root.Delete(true);
        }
    }

    private static void TestCommitToolAtomicSingleFlush(Action<bool, string> assert)
    {
        var root = Directory.CreateTempSubdirectory("tel-commit20-");
        try
        {
            var log = new MatchTelemetryRecorder(new ArenaMatchConfig
            {
                RunsOutputDirectory = root.FullName,
                RequireModelDecisions = false
            });
            string FileAt(string name) => Path.Combine(log.RunDirectory, name);
            string manifestPath = FileAt("match_manifest.json");
            string actionsPath = FileAt("action_audit.jsonl");
            string toolsPath = FileAt("tool_calls.jsonl");

            var cmd1 = new GameActionCommandDto { ActionId = "c1", ActionType = "move_army" };
            var res1 = new GameActionResultDto
            {
                ActionId = "c1",
                ActionType = "move_army",
                Succeeded = true,
                OutcomeKind = OrderOutcomeKind.Applied,
                OrderResponse = "Valid"
            };
            var cmd2 = new GameActionCommandDto { ActionId = "c2", ActionType = "move_army" };
            var res2 = new GameActionResultDto
            {
                ActionId = "c2",
                ActionType = "move_army",
                Succeeded = false,
                OutcomeKind = OrderOutcomeKind.PendingOrUnverified,
                VerificationMessage = "Interrupted before player-side confirmation."
            };
            var toolLine = new ToolCallAuditLine
            {
                Turn = 10,
                Round = 3,
                EmpireIndex = 1,
                ToolCallId = "call-1",
                ToolName = "move_army",
                Succeeded = false,
                VerifiedActions = 1,
                PendingVerification = true
            };

            // Hold match_manifest.json without FileShare.Delete so the very first manifest publish attempt stalls
            // on Windows while ManifestFile.Publish retries. Before that first publish completes, BOTH JSONL files
            // must already contain the committed rows (proving RecordActionExecutionLocked did not flush prematurely).
            using (var held = new FileStream(manifestPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var writer = Task.Run(() =>
                    log.CommitTool(toolLine, [(cmd1, res1), (cmd2, res2)], phase: 1, kind: ActionAuditPhaseKind.Interactive));
                try
                {
                    assert(SpinWait.SpinUntil(() => writer.IsCompleted ||
                        Directory.EnumerateFiles(log.RunDirectory, "*.tmp").Any(), TimeSpan.FromSeconds(10)),
                        "CommitTool never attempted manifest publication.");
                    assert(File.Exists(actionsPath) && File.ReadLines(actionsPath).Count() == 2 &&
                           File.Exists(toolsPath) && File.ReadLines(toolsPath).Count() == 1,
                        "CommitTool attempted manifest flush before both action_audit.jsonl and tool_calls.jsonl were written.");
                }
                finally
                {
                    held.Dispose();
                    writer.GetAwaiter().GetResult();
                }
            }

            var saved = ReadManifest(log.RunDirectory);
            assert(log.ManifestFlushCount == 2,
                $"CommitTool must perform exactly one manifest flush (expected total 2 including ctor, got {log.ManifestFlushCount}).");
            assert(saved.TotalCommandsExecuted == 2 &&
                   saved.AppliedOrders == 1 &&
                   saved.PendingOrders == 1 &&
                   saved.TotalCommandsSucceeded == 1 &&
                   saved.TotalCommandsFailed == 1 &&
                   saved.TotalToolCalls == 1 &&
                   saved.TotalGateRejections == 0,
                "CommitTool manifest counters did not match committed action and tool rows.");

            var actionRows = File.ReadLines(actionsPath).Select(l => JsonSerializer.Deserialize<ActionAuditLine>(l)!).ToArray();
            var toolRow = JsonSerializer.Deserialize<ToolCallAuditLine>(File.ReadLines(toolsPath).Single())!;
            assert(actionRows.Length == 2 &&
                   toolRow.OrderRows == 2 &&
                   !string.IsNullOrEmpty(toolRow.ReceiptId) &&
                   actionRows.All(a => a.ReceiptId == toolRow.ReceiptId && a.ToolCallId == toolRow.ToolCallId),
                "CommitTool receipt linkage mismatch between tool_calls.jsonl and action_audit.jsonl.");
            assert(!Directory.EnumerateFiles(log.RunDirectory, "*.tmp", SearchOption.AllDirectories).Any(),
                "Leftover .tmp files remained after CommitTool.");
        }
        finally
        {
            root.Delete(true);
        }
    }

    private static void TestConcurrentMultiSeatNoSplitLockDrift(Action<bool, string> assert)
    {
        var root = Directory.CreateTempSubdirectory("tel-concurrent20-");
        try
        {
            var log = new MatchTelemetryRecorder(new ArenaMatchConfig
            {
                RunsOutputDirectory = root.FullName,
                RequireModelDecisions = false
            });
            string FileAt(string name) => Path.Combine(log.RunDirectory, name);
            string manifestPath = FileAt("match_manifest.json");

            const int seats = 4;
            const int iterations = 6;
            using var done = new ManualResetEventSlim(false);
            Exception? readerFailure = null;

            var readerTask = Task.Run(() =>
            {
                try
                {
                    int reads = 0;
                    while (!done.IsSet || reads < 20)
                    {
                        string text;
                        try { text = ManifestFile.ReadText(manifestPath); }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Thread.Sleep(1); continue; }
                        var snap = JsonSerializer.Deserialize<MatchManifestRecord>(text)!;
                        long outcomeSum = snap.AppliedOrders + snap.VerifiedQueueMembers + snap.PendingOrders +
                            snap.RejectedOrders + snap.TurnControlRows + snap.NonGameRows;
                        assert(snap.TotalCommandsExecuted == outcomeSum,
                            $"Torn command outcome counters in manifest snapshot: total={snap.TotalCommandsExecuted}, sum={outcomeSum}.");
                        assert(snap.TotalCommandsExecuted == snap.TotalCommandsSucceeded + snap.TotalCommandsFailed,
                            $"Torn command success/fail counters: total={snap.TotalCommandsExecuted}, ok={snap.TotalCommandsSucceeded}, fail={snap.TotalCommandsFailed}.");
                        assert(snap.TotalPromptTokens == snap.TotalLlmCalls * 100 &&
                               snap.TotalCompletionTokens == snap.TotalLlmCalls * 25 &&
                               snap.TotalReasoningTokens == snap.TotalLlmCalls * 10 &&
                               snap.TotalCachedTokens == snap.TotalLlmCalls * 5,
                            "Torn LLM call count vs token totals in manifest snapshot.");
                        // Every AppliedOrder is emitted inside CommitTool alongside a ToolCall in one flush,
                        // so a reader must never observe AppliedOrders ahead of TotalToolCalls.
                        assert(snap.TotalToolCalls >= snap.AppliedOrders,
                            $"Torn CommitTool manifest snapshot: AppliedOrders={snap.AppliedOrders} > TotalToolCalls={snap.TotalToolCalls}.");
                        reads++;
                        if (done.IsSet && reads >= 20) break;
                        Thread.Sleep(1);
                    }
                }
                catch (Exception ex)
                {
                    readerFailure = ex;
                }
            });

            try
            {
                Parallel.For(0, seats, seat =>
                {
                    for (int i = 0; i < iterations; i++)
                    {
                        log.RecordLlmCall(
                            turn: 7, subPhase: 1, callIndexWithinTurn: i + 1, empireIndex: seat,
                            empireName: $"Empire{seat}", factionName: "Faction_Test", eraIndex: 1,
                            systemPrompt: "sys", userPromptMarkdown: "usr",
                            callResult: new LlmStreamCallResult
                            {
                                Succeeded = true,
                                PromptTokens = 100,
                                CompletionTokens = 25,
                                ReasoningTokens = 10,
                                CachedTokens = 5
                            },
                            parsed: new ParsedTurnDecision { ParseSucceeded = true },
                            round: i + 1, subPhaseIndex: 1, phaseKind: ActionAuditPhaseKind.Interactive);

                        var commitCmd = new GameActionCommandDto { ActionId = $"s{seat}-c{i}", ActionType = "move_army" };
                        var commitRes = new GameActionResultDto
                        {
                            ActionId = commitCmd.ActionId,
                            ActionType = commitCmd.ActionType,
                            Succeeded = true,
                            OutcomeKind = OrderOutcomeKind.Applied,
                            OrderResponse = "Valid"
                        };
                        log.CommitTool(
                            new ToolCallAuditLine
                            {
                                Turn = 7,
                                Round = i + 1,
                                EmpireIndex = seat,
                                ToolCallId = $"tc-{seat}-{i}",
                                ToolName = "move_army",
                                Succeeded = true,
                                VerifiedActions = 1
                            },
                            [(commitCmd, commitRes)],
                            phase: 1,
                            kind: ActionAuditPhaseKind.Interactive);

                        var endCmd = new GameActionCommandDto { ActionId = $"s{seat}-end-{i}", ActionType = "end_turn" };
                        log.RecordActionExecution(
                            turn: 7,
                            subPhase: 99,
                            empireIndex: seat,
                            new GameActionBatchRequest { ExpectedTurn = 7, Commands = [endCmd] },
                            new GameActionBatchResponse
                            {
                                EmpireIndex = seat,
                                Turn = 7,
                                TotalCommands = 1,
                                SucceededCount = 1,
                                EmpireMarkedReady = true,
                                Results =
                                [
                                    new GameActionResultDto
                                    {
                                        ActionId = endCmd.ActionId,
                                        ActionType = endCmd.ActionType,
                                        Succeeded = true,
                                        OutcomeKind = OrderOutcomeKind.Applied,
                                        OrderType = "OrderEmpireReady",
                                        OrderResponse = "Valid"
                                    }
                                ]
                            });

                        log.RecordToolCall(new ToolCallAuditLine
                        {
                            Turn = 7,
                            Round = i + 1,
                            EmpireIndex = seat,
                            ToolCallId = $"gate-{seat}-{i}",
                            ToolName = "end_turn",
                            Succeeded = i % 2 == 1,
                            IsEndTurnGate = true,
                            ErrorCode = i % 2 == 0 ? "MandatoryDecisionsPending" : string.Empty
                        });

                        log.RecordBridgeFeedback(new BridgeFeedbackRecordDto
                        {
                            Turn = 7,
                            EmpireIndex = seat,
                            RoundIndex = i + 1,
                            Type = "diagnostic",
                            Severity = "info",
                            Issue = $"seat-{seat}-iter-{i}"
                        });
                    }
                });
            }
            finally
            {
                done.Set();
                readerTask.GetAwaiter().GetResult();
            }

            assert(readerFailure == null, $"Concurrent manifest reader failed: {readerFailure}");

            int totalCycles = seats * iterations; // 24
            var finalManifest = ReadManifest(log.RunDirectory);
            int llmLines = File.ReadLines(FileAt("llm_calls.jsonl")).Count();
            int actionLines = File.ReadLines(FileAt("action_audit.jsonl")).Count();
            int toolLines = File.ReadLines(FileAt("tool_calls.jsonl")).Count();
            int feedbackLines = File.ReadLines(FileAt("bridge_feedback.jsonl")).Count();

            assert(llmLines == totalCycles && finalManifest.TotalLlmCalls == totalCycles &&
                   finalManifest.TotalPromptTokens == totalCycles * 100 &&
                   finalManifest.TotalCompletionTokens == totalCycles * 25 &&
                   finalManifest.TotalReasoningTokens == totalCycles * 10 &&
                   finalManifest.TotalCachedTokens == totalCycles * 5,
                $"Concurrent LLM counts drifted: jsonl={llmLines}, manifest={finalManifest.TotalLlmCalls}.");
            assert(actionLines == totalCycles * 2 &&
                   finalManifest.TotalCommandsExecuted == totalCycles * 2 &&
                   finalManifest.AppliedOrders == totalCycles &&
                   finalManifest.TurnControlRows == totalCycles &&
                   finalManifest.TotalCommandsSucceeded == totalCycles * 2 &&
                   finalManifest.TotalCommandsFailed == 0,
                $"Concurrent action counts drifted: jsonl={actionLines}, manifest={finalManifest.TotalCommandsExecuted}.");
            assert(toolLines == totalCycles * 2 &&
                   finalManifest.TotalToolCalls == totalCycles * 2 &&
                   finalManifest.TotalGateRejections == seats * (iterations / 2),
                $"Concurrent tool counts drifted: jsonl={toolLines}, manifest={finalManifest.TotalToolCalls}, gateRejects={finalManifest.TotalGateRejections}.");
            assert(feedbackLines == totalCycles && finalManifest.TotalBridgeFeedbackItems == totalCycles,
                $"Concurrent bridge feedback counts drifted: jsonl={feedbackLines}, manifest={finalManifest.TotalBridgeFeedbackItems}.");
            assert(log.ManifestFlushCount == 1 + totalCycles * 5,
                $"Expected exact manifest flush count {1 + totalCycles * 5}, got {log.ManifestFlushCount}.");
            assert(!Directory.EnumerateFiles(log.RunDirectory, "*.tmp", SearchOption.AllDirectories).Any(),
                "Leftover .tmp files remained after concurrent multi-seat telemetry writes.");
        }
        finally
        {
            root.Delete(true);
        }
    }

    private sealed class CancelReadinessStub : HttpMessageHandler
    {
        internal int CancelOnSeat = 0;
        internal int Seat0Posts;
        internal int Seat1Posts;
        internal readonly ManualResetEventSlim InFlightStarted = new(false);
        internal CancellationTokenSource? CancelAfterBarrierRead;

        protected override void Dispose(bool disposing)
        {
            if (disposing) InFlightStarted.Dispose();
            base.Dispose(disposing);
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage msg, CancellationToken ct)
        {
            static HttpResponseMessage Reply(object value) =>
                new() { Content = new StringContent(JsonSerializer.Serialize(value)) };

            string path = msg.RequestUri!.AbsolutePath;
            if (path == "/api/v1/turn-barrier/status")
            {
                var barrier = new TurnBarrierStatusDto
                {
                    Turn = 5,
                    BarrierEnabled = true,
                    Config = new TurnBarrierConfigDto
                    {
                        HoldTurnUntilLlmReady = true,
                        SuppressNativeAiBrainOnLlmEmpires = true,
                        EnableTacticalBattles = true,
                        RequireManualBattles = false,
                        LlmControlledEmpireIndices = [0, 1]
                    },
                    Empires =
                    [
                        new TurnBarrierEmpireStateDto { EmpireIndex = 0, IsAlive = true, IsLlmControlled = true, IsEngineReady = false },
                        new TurnBarrierEmpireStateDto { EmpireIndex = 1, IsAlive = true, IsLlmControlled = true, IsEngineReady = false }
                    ]
                };
                CancelAfterBarrierRead?.Cancel();
                return Reply(barrier);
            }

            if (path == "/api/v1/game/overview")
            {
                return Reply(new GameOverviewDto
                {
                    GameId = "g-cancel",
                    LoadId = "l-cancel",
                    Turn = 5,
                    IsInGame = true,
                    NumberOfMajorEmpires = 2,
                    MajorEmpires =
                    [
                        new EmpireSummaryDto { EmpireIndex = 0, IsAlive = true },
                        new EmpireSummaryDto { EmpireIndex = 1, IsAlive = true }
                    ]
                });
            }

            int seat = path == "/api/v1/empires/0/actions" ? 0
                : path == "/api/v1/empires/1/actions" ? 1
                : throw new InvalidOperationException($"Unexpected path {path}");
            if (seat == 0) Seat0Posts++;
            else Seat1Posts++;

            var req = JsonSerializer.Deserialize<GameActionBatchRequest>(await msg.Content!.ReadAsStringAsync(ct))!;
            var cmd = req.Commands.Single();

            if (seat == CancelOnSeat)
            {
                InFlightStarted.Set();
                await Task.Delay(Timeout.Infinite, ct);
            }

            return Reply(new GameActionBatchResponse
            {
                EmpireIndex = seat,
                Turn = 5,
                TotalCommands = 1,
                SucceededCount = 1,
                EmpireMarkedReady = true,
                Results =
                [
                    new GameActionResultDto
                    {
                        ActionId = cmd.ActionId,
                        ActionType = cmd.ActionType,
                        Succeeded = true,
                        OutcomeKind = OrderOutcomeKind.Applied,
                        OrderType = "OrderEmpireReady",
                        OrderResponse = "Valid",
                        PostOrderResponse = "Valid"
                    }
                ]
            });
        }
    }

    private static void TestReadinessInFlightCancellationAudit(Action<bool, string> assert)
    {
        static GameOverviewDto MakeOverview() => new()
        {
            GameId = "g-cancel",
            LoadId = "l-cancel",
            Turn = 5,
            IsInGame = true,
            NumberOfMajorEmpires = 2,
            MajorEmpires =
            [
                new EmpireSummaryDto { EmpireIndex = 0, IsAlive = true },
                new EmpireSummaryDto { EmpireIndex = 1, IsAlive = true }
            ]
        };

        static void SaveDecision(string runDir, int seat, string callId) =>
            ArenaMatchRunner.EndTurnDecision.Save(
                runDir,
                new TurnMetaAndVictoryState { GameId = "g-cancel", LoadId = "l-cancel", Turn = 5, EmpireIndex = seat },
                new EmpireTurnSessionResult { EmpireIndex = seat, CalledEndTurnCleanly = true, EndTurnCallId = callId });

        // Case A: In-flight cancellation after Claim on seat 0 (seat 1 must remain unclaimed and untouched).
        var rootA = Directory.CreateTempSubdirectory("tel-readiness-cancelA-");
        try
        {
            var config = new ArenaMatchConfig
            {
                RunsOutputDirectory = rootA.FullName,
                RequireModelDecisions = false,
                EnableTacticalBattles = true,
                RequireManualBattles = false
            };
            var log = new MatchTelemetryRecorder(config);
            var stub = new CancelReadinessStub { CancelOnSeat = 0 };
            using var bridge = new BridgeApiClient(new HttpClient(stub) { BaseAddress = new Uri("http://seat.invalid/") });
            using var llm = new OpenAiStreamingClient();
            var runner = new ArenaMatchRunner(config, bridge, llm, new ManualRepository());
            var game = MakeOverview();
            SaveDecision(log.RunDirectory, 0, "end-seat-0");
            SaveDecision(log.RunDirectory, 1, "end-seat-1");

            using var cts = new CancellationTokenSource();
            var task = runner.SubmitPlayerEndsAsync(game, [0, 1], log, cts.Token);
            assert(stub.InFlightStarted.Wait(TimeSpan.FromSeconds(10)), "Seat 0 ExecuteActionsAsync did not start in time.");
            cts.Cancel();

            bool canceled = false;
            try
            {
                task.GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
                canceled = true;
            }
            assert(canceled, "SubmitPlayerEndsAsync must propagate OperationCanceledException on Ctrl+C.");

            var d0 = ArenaMatchRunner.EndTurnDecision.Read(log.RunDirectory, game, 0)!;
            var d1 = ArenaMatchRunner.EndTurnDecision.Read(log.RunDirectory, game, 1)!;
            assert(d0.Attempted(log.RunDirectory) && !d1.Attempted(log.RunDirectory) && stub.Seat0Posts == 1 && stub.Seat1Posts == 0,
                "Expected seat 0 claimed/dispatched once and seat 1 unclaimed/untouched.");

            var auditPath = Path.Combine(log.RunDirectory, "action_audit.jsonl");
            assert(File.Exists(auditPath), "Cancelled Step-D end_turn must still write action_audit.jsonl.");
            var rows = File.ReadLines(auditPath).Select(l => JsonSerializer.Deserialize<ActionAuditLine>(l)!).ToArray();
            assert(rows.Length == 1, $"Expected exactly 1 interrupted end_turn audit row, got {rows.Length}.");
            var row = rows[0];
            assert(row.Turn == 5 &&
                   row.SubPhase == 99 &&
                   row.PhaseKind == ActionAuditPhaseKind.BarrierRelease &&
                   row.EmpireIndex == 0 &&
                   row.ActionId == "end-seat-0" &&
                   row.ActionType == "end_turn" &&
                   !row.Succeeded &&
                   row.Outcome == OrderAudit.Ready &&
                   !row.IsTimeout &&
                   row.OrderType == string.Empty &&
                   row.OrderResponse == string.Empty &&
                   row.PostOrderResponse == null &&
                   row.EngineFailureFlags == null &&
                   row.VerificationMessage == "Interrupted dispatch. No bound game response available.",
                "Interrupted Step-D end_turn audit row did not match local-unverified InterruptedTool schema.");

            var manifest = ReadManifest(log.RunDirectory);
            assert(manifest.TotalCommandsExecuted == 1 &&
                   manifest.TurnControlRows == 1 &&
                   manifest.TotalCommandsFailed == 1 &&
                   manifest.TotalCommandsSucceeded == 0,
                "match_manifest.json was not atomically updated for the interrupted Step-D end_turn.");

            string execFile = Path.Combine(log.RunDirectory, "turns", "turn_0005", "empire_0", "execution_subphase_99.json");
            assert(File.Exists(execFile), "Expected execution_subphase_99.json artifact for interrupted Step-D end_turn.");
            using var execDoc = JsonDocument.Parse(File.ReadAllText(execFile));
            var respEl = execDoc.RootElement.GetProperty("Response");
            assert(!respEl.GetProperty("EmpireMarkedReady").GetBoolean() &&
                   respEl.GetProperty("Results")[0].GetProperty("OutcomeKind").GetInt32() == (int)OrderOutcomeKind.PendingOrUnverified,
                "execution_subphase_99.json must record PendingOrUnverified and EmpireMarkedReady=false.");
        }
        finally
        {
            rootA.Delete(true);
        }

        // Case B: Cancellation BEFORE Claim (right after barrier read) must NOT write any attempt or audit row.
        var rootB = Directory.CreateTempSubdirectory("tel-readiness-cancelB-");
        try
        {
            var config = new ArenaMatchConfig
            {
                RunsOutputDirectory = rootB.FullName,
                RequireModelDecisions = false,
                EnableTacticalBattles = true,
                RequireManualBattles = false
            };
            var log = new MatchTelemetryRecorder(config);
            using var cts = new CancellationTokenSource();
            var stub = new CancelReadinessStub { CancelOnSeat = -1, CancelAfterBarrierRead = cts };
            using var bridge = new BridgeApiClient(new HttpClient(stub) { BaseAddress = new Uri("http://seat.invalid/") });
            using var llm = new OpenAiStreamingClient();
            var runner = new ArenaMatchRunner(config, bridge, llm, new ManualRepository());
            var game = MakeOverview();
            SaveDecision(log.RunDirectory, 0, "pre-claim-0");

            bool canceled = false;
            try
            {
                runner.SubmitPlayerEndsAsync(game, [0], log, cts.Token).GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
                canceled = true;
            }
            var d0 = ArenaMatchRunner.EndTurnDecision.Read(log.RunDirectory, game, 0)!;
            var manifest = ReadManifest(log.RunDirectory);
            assert(canceled && !d0.Attempted(log.RunDirectory) && stub.Seat0Posts == 0 &&
                   !File.Exists(Path.Combine(log.RunDirectory, "action_audit.jsonl")) &&
                   manifest.TotalCommandsExecuted == 0,
                "Pre-claim cancellation must not consume the readiness ticket or fabricate an audit row.");
        }
        finally
        {
            rootB.Delete(true);
        }

        // Case C: Seat 0 completes normally, then Seat 1 cancels in-flight -> both rows persisted and manifest reflects 2 rows (1 ok, 1 interrupted).
        var rootC = Directory.CreateTempSubdirectory("tel-readiness-cancelC-");
        try
        {
            var config = new ArenaMatchConfig
            {
                RunsOutputDirectory = rootC.FullName,
                RequireModelDecisions = false,
                EnableTacticalBattles = true,
                RequireManualBattles = false
            };
            var log = new MatchTelemetryRecorder(config);
            var stub = new CancelReadinessStub { CancelOnSeat = 1 };
            using var bridge = new BridgeApiClient(new HttpClient(stub) { BaseAddress = new Uri("http://seat.invalid/") });
            using var llm = new OpenAiStreamingClient();
            var runner = new ArenaMatchRunner(config, bridge, llm, new ManualRepository());
            var game = MakeOverview();
            SaveDecision(log.RunDirectory, 0, "ok-seat-0");
            SaveDecision(log.RunDirectory, 1, "cancel-seat-1");

            using var cts = new CancellationTokenSource();
            var task = runner.SubmitPlayerEndsAsync(game, [0, 1], log, cts.Token);
            assert(stub.InFlightStarted.Wait(TimeSpan.FromSeconds(10)), "Seat 1 ExecuteActionsAsync did not start in time.");
            cts.Cancel();

            bool canceled = false;
            try
            {
                task.GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
                canceled = true;
            }
            assert(canceled, "Multi-seat cancellation must propagate OperationCanceledException.");

            var rows = File.ReadLines(Path.Combine(log.RunDirectory, "action_audit.jsonl"))
                .Select(l => JsonSerializer.Deserialize<ActionAuditLine>(l)!).ToArray();
            var manifest = ReadManifest(log.RunDirectory);
            assert(rows.Length == 2 &&
                   rows[0].EmpireIndex == 0 && rows[0].Succeeded && rows[0].OrderResponse == "Valid" &&
                   rows[1].EmpireIndex == 1 && !rows[1].Succeeded && rows[1].OrderResponse == string.Empty &&
                   rows[1].PostOrderResponse == null &&
                   rows[1].VerificationMessage == "Interrupted dispatch. No bound game response available." &&
                   manifest.TotalCommandsExecuted == 2 &&
                   manifest.TurnControlRows == 2 &&
                   manifest.TotalCommandsSucceeded == 1 &&
                   manifest.TotalCommandsFailed == 1,
                "Partial multi-seat Step-D cancellation did not preserve both completed seat 0 and interrupted seat 1 in audit and manifest.");
        }
        finally
        {
            rootC.Delete(true);
        }
    }
}
