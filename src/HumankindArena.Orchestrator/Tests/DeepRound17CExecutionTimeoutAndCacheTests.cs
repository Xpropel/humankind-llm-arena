using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static class DeepRound17CExecutionTimeoutAndCacheTests
{
    private sealed class ScriptedBridgeHandler : HttpMessageHandler
    {
        public readonly Queue<HttpResponseMessage> Replies = new();
        public readonly List<string> Requests = new();

        public void AddJson(object dto) =>
            Replies.Enqueue(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(dto))
            });

        public void AddStatus(HttpStatusCode status) =>
            Replies.Enqueue(new HttpResponseMessage(status));

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string path = request.RequestUri!.PathAndQuery;
            Requests.Add($"{request.Method} {path}");
            if (request.Method == HttpMethod.Get &&
                (path.Equals("/api/v1/match-rules", StringComparison.OrdinalIgnoreCase) ||
                 path.EndsWith("/live-rules", StringComparison.OrdinalIgnoreCase)))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }
            if (Replies.Count == 0)
                throw new InvalidOperationException($"Unexpected HTTP request with empty reply queue: {request.Method} {path}");
            return Task.FromResult(Replies.Dequeue());
        }
    }

    public static void Run(ref int passed, ref int failed)
    {
        int localPassed = 0;
        int localFailed = 0;
        Run((name, body) =>
        {
            try
            {
                body();
                localPassed++;
                Console.WriteLine($"  [PASS] {name}");
            }
            catch (Exception ex)
            {
                localFailed++;
                Console.WriteLine($"  [FAIL] {name} -> {ex.Message}\n{ex.StackTrace}");
            }
        });
        passed += localPassed;
        failed += localFailed;
    }

    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR17C-1: SimulationOrderToolHandler returns Succeeded=false + ErrorCode=PendingOrUnverified on transport failure, null-ticket/exception, timeout, and unverified state diff while preserving OrderAudit.Pending", () =>
        {
            // (a) Transport failure, NullTicket, Exception -> Succeeded == false, ErrorCode == PendingOrUnverified, OrderAudit.Kind == Pending.
            foreach (string mode in new[] { "transport", "NullTicket", "Exception" })
            {
                var view = BuildLiveView(frame: 100);
                var script = new ScriptedBridgeHandler();
                if (mode == "transport")
                {
                    script.AddStatus(HttpStatusCode.ServiceUnavailable);
                }
                else
                {
                    script.AddJson(new GameActionBatchResponse
                    {
                        EmpireIndex = 1,
                        Turn = 127,
                        TotalCommands = 1,
                        FailedCount = 1,
                        Results = new List<GameActionResultDto>
                        {
                            new()
                            {
                                ActionId = "r17c-uncertain",
                                ActionType = "toggle_auto_explore",
                                Succeeded = false,
                                OrderResponse = mode,
                                Message = "internal bridge detail"
                            }
                        }
                    });
                }
                script.AddStatus(HttpStatusCode.NotFound);
                using var bridge = new BridgeApiClient(new HttpClient(script) { BaseAddress = new Uri("http://test.invalid") });
                var ctx = new ToolSessionContext(127, 1, new ArenaMatchConfig(), bridge, null!, null!);
                var outcome = new SimulationOrderToolHandler().ExecuteAsync(
                    ctx,
                    new LlmToolCall { Id = "r17c-uncertain", Name = "auto_explore" },
                    TurnToolCatalog.AllSpecs["auto_explore"],
                    new Dictionary<string, string> { ["armyId"] = "33", ["enabled"] = "false" },
                    view,
                    CancellationToken.None).GetAwaiter().GetResult();

                Assert(!outcome.Succeeded &&
                       outcome.ErrorCode == "PendingOrUnverified" &&
                       outcome.Feedback.Contains("WARNING [PendingOrUnverified]", StringComparison.Ordinal) &&
                       outcome.Feedback.Contains("Do not resubmit", StringComparison.Ordinal) &&
                       outcome.AuditedActions.Count == 1 &&
                       OrderAudit.Kind(outcome.AuditedActions[0].Res) == OrderAudit.Pending &&
                       ctx.NeedsFreshViewBeforeNextMutation,
                    $"Mode={mode} must return Succeeded=false, ErrorCode=PendingOrUnverified, OrderAudit.Pending, and NeedsFreshViewBeforeNextMutation=true. Got Succeeded={outcome.Succeeded}, Code={outcome.ErrorCode}, Feedback={outcome.Feedback}");
            }

            // (b) Timeout (OrderResponse="Timeout", IsTimeout=true) landing on verification path -> Succeeded == false, ErrorCode == PendingOrUnverified, OrderAudit.Kind == Pending.
            {
                var view = BuildLiveView(frame: 100);
                var sameFrameAfter = BuildLiveView(frame: 100);
                var script = new ScriptedBridgeHandler();
                script.AddJson(new GameActionBatchResponse
                {
                    EmpireIndex = 1,
                    Turn = 127,
                    TotalCommands = 1,
                    FailedCount = 1,
                    Results = new List<GameActionResultDto>
                    {
                        new()
                        {
                            ActionId = "r17c-timeout",
                            ActionType = "toggle_auto_explore",
                            Succeeded = false,
                            IsTimeout = true,
                            OrderResponse = "Timeout",
                            Message = "PostAndWaitOrder timed out"
                        }
                    }
                });
                // Initial post-mutation refresh + timeout light re-check refresh.
                script.AddJson(sameFrameAfter);
                script.AddJson(sameFrameAfter);
                using var bridge = new BridgeApiClient(new HttpClient(script) { BaseAddress = new Uri("http://test.invalid") });
                var ctx = new ToolSessionContext(127, 1, new ArenaMatchConfig(), bridge, null!, null!);
                var outcome = new SimulationOrderToolHandler().ExecuteAsync(
                    ctx,
                    new LlmToolCall { Id = "r17c-timeout", Name = "auto_explore" },
                    TurnToolCatalog.AllSpecs["auto_explore"],
                    new Dictionary<string, string> { ["armyId"] = "33", ["enabled"] = "false" },
                    view,
                    CancellationToken.None).GetAwaiter().GetResult();

                Assert(!outcome.Succeeded &&
                       outcome.ErrorCode == "PendingOrUnverified" &&
                       outcome.Feedback.StartsWith("WARNING [PendingOrUnverified]", StringComparison.Ordinal) &&
                       outcome.AuditedActions.Count == 1 &&
                       outcome.AuditedActions[0].Res.OutcomeKind == OrderOutcomeKind.PendingOrUnverified &&
                       OrderAudit.Kind(outcome.AuditedActions[0].Res) == OrderAudit.Pending &&
                       ctx.NeedsFreshViewBeforeNextMutation,
                    $"Timeout PendingOrUnverified must return Succeeded=false with OrderAudit.Pending and NeedsFreshViewBeforeNextMutation=true. Got Succeeded={outcome.Succeeded}, Code={outcome.ErrorCode}, Feedback={outcome.Feedback}");
            }
        });

        runTest("DeepR17C-2: QueueExecution refreshes uncertain transport/mismatch/timeout steps and flags NeedsFreshViewBeforeNextMutation on rejections and unverified queue outcomes", () =>
        {
            // (a) ExecuteSteps refreshes currentView on transport error, mismatched reply, and Timeout when a newer frame is available.
            foreach (string kind in new[] { "transport", "mismatch", "timeout" })
            {
                var before = BuildQueueView(frame: 10);
                var after = BuildQueueView(frame: 11);
                var plan = EditableQueueToolHandler.MakeQueuePlan(
                    before, "q-uncertain",
                    new Dictionary<string, string> { ["op"] = "add", ["cityId"] = "791", ["item"] = "Workshop" },
                    research: false);
                int refreshes = 0;
                var outcome = EditableQueueToolHandler.ExecuteSteps(
                    before,
                    plan,
                    (_, _) => Task.CompletedTask,
                    cmd =>
                    {
                        if (kind == "transport")
                            throw new HttpRequestException("simulated drop");
                        if (kind == "mismatch")
                            return Task.FromResult(new GameActionResultDto
                            {
                                ActionId = "other-id",
                                ActionType = cmd.ActionType,
                                Succeeded = true,
                                OrderResponse = "Valid"
                            });
                        return Task.FromResult(new GameActionResultDto
                        {
                            ActionId = cmd.ActionId,
                            ActionType = cmd.ActionType,
                            Succeeded = false,
                            IsTimeout = true,
                            OrderResponse = "Timeout",
                            OrderType = "OrderEnqueueConstructible"
                        });
                    },
                    _ =>
                    {
                        refreshes++;
                        return Task.FromResult<EmpireCompleteHumanView?>(after);
                    },
                    CancellationToken.None).GetAwaiter().GetResult();

                Assert(!outcome.Succeeded &&
                       outcome.ErrorCode == "PendingOrUnverified" &&
                       refreshes == 1 &&
                       ReferenceEquals(outcome.UpdatedView, after),
                    $"QueueExecution {kind} must invoke refresh once and adopt fresher view (refreshes={refreshes}, sameRef={ReferenceEquals(outcome.UpdatedView, after)}).");
            }

            // (b) Live EditableQueueToolHandler.ExecuteAsync on engine rejection preserves single POST (no extra GET) and flags NeedsFreshViewBeforeNextMutation=true.
            {
                var before = BuildQueueView(frame: 20);
                var script = new ScriptedBridgeHandler();
                script.AddJson(new GameActionBatchResponse
                {
                    EmpireIndex = 1,
                    Turn = 127,
                    TotalCommands = 1,
                    FailedCount = 1,
                    Results = new List<GameActionResultDto>
                    {
                        new()
                        {
                            ActionId = "q-rej_0",
                            ActionType = "enqueue_construction",
                            OrderType = "OrderEnqueueConstructible",
                            Succeeded = false,
                            OrderResponse = "Invalid",
                            Message = "Queue state changed concurrently"
                        }
                    }
                });
                using var bridge = new BridgeApiClient(new HttpClient(script) { BaseAddress = new Uri("http://test.invalid") });
                var ctx = new ToolSessionContext(127, 1, new ArenaMatchConfig(), bridge, null!, null!);
                Assert(!ctx.NeedsFreshViewBeforeNextMutation, "Fresh context must start with NeedsFreshViewBeforeNextMutation=false.");

                var outcome = new EditableQueueToolHandler().ExecuteAsync(
                    ctx,
                    new LlmToolCall { Id = "q-rej", Name = "city_queue" },
                    TurnToolCatalog.AllSpecs["city_queue"],
                    new Dictionary<string, string> { ["op"] = "add", ["cityId"] = "791", ["item"] = "Workshop" },
                    before,
                    CancellationToken.None).GetAwaiter().GetResult();

                Assert(!outcome.Succeeded &&
                       outcome.ErrorCode == "Invalid" &&
                       script.Requests.Count == 1 &&
                       ctx.NeedsFreshViewBeforeNextMutation,
                    $"Rejected queue edit must flag NeedsFreshViewBeforeNextMutation=true without extra HTTP requests (reqs={script.Requests.Count}, flag={ctx.NeedsFreshViewBeforeNextMutation}).");
            }

            // (c) Live EditableQueueToolHandler.ExecuteAsync on Timeout with failing refresh flags BOTH LastRefreshFailed and NeedsFreshViewBeforeNextMutation.
            {
                var before = BuildQueueView(frame: 20);
                var script = new ScriptedBridgeHandler();
                script.AddJson(new GameActionBatchResponse
                {
                    EmpireIndex = 1,
                    Turn = 127,
                    TotalCommands = 1,
                    FailedCount = 1,
                    Results = new List<GameActionResultDto>
                    {
                        new()
                        {
                            ActionId = "q-to_0",
                            ActionType = "enqueue_construction",
                            OrderType = "OrderEnqueueConstructible",
                            Succeeded = false,
                            IsTimeout = true,
                            OrderResponse = "Timeout",
                            Message = "Timed out"
                        }
                    }
                });
                script.AddStatus(HttpStatusCode.ServiceUnavailable);
                script.AddStatus(HttpStatusCode.ServiceUnavailable);
                using var bridge = new BridgeApiClient(new HttpClient(script) { BaseAddress = new Uri("http://test.invalid") });
                var ctx = new ToolSessionContext(127, 1, new ArenaMatchConfig(), bridge, null!, null!);
                var outcome = new EditableQueueToolHandler().ExecuteAsync(
                    ctx,
                    new LlmToolCall { Id = "q-to", Name = "city_queue" },
                    TurnToolCatalog.AllSpecs["city_queue"],
                    new Dictionary<string, string> { ["op"] = "add", ["cityId"] = "791", ["item"] = "Workshop" },
                    before,
                    CancellationToken.None).GetAwaiter().GetResult();

                Assert(!outcome.Succeeded &&
                       outcome.ErrorCode == "PendingOrUnverified" &&
                       ctx.LastRefreshFailed &&
                       ctx.NeedsFreshViewBeforeNextMutation &&
                       script.Requests.Count(r => r.StartsWith("POST ", StringComparison.Ordinal)) == 1 &&
                       script.Requests.Count(r => r.StartsWith("GET ", StringComparison.Ordinal)) == 2,
                    $"Timed-out queue edit with unavailable refresh must set LastRefreshFailed & NeedsFreshViewBeforeNextMutation (LastRefreshFailed={ctx.LastRefreshFailed}, NeedsFresh={ctx.NeedsFreshViewBeforeNextMutation}).");
            }
        });

        runTest("DeepR17C-3: ToolSessionContext.NeedsFreshViewBeforeNextMutation, FinalizeSequentialToolView cache invalidation, and rejection-feedback preservation under PendingOrUnverified", () =>
        {
            var before = BuildLiveView(frame: 50);
            var fresher = BuildLiveView(frame: 51);

            // (a) RefreshViewAfterMutationAsync clears NeedsFreshViewBeforeNextMutation on valid refresh and sets it on failure.
            {
                var script = new ScriptedBridgeHandler();
                script.AddJson(fresher);
                script.AddStatus(HttpStatusCode.NotFound);
                using var bridge = new BridgeApiClient(new HttpClient(script) { BaseAddress = new Uri("http://test.invalid") });
                var ctx = new ToolSessionContext(127, 1, new ArenaMatchConfig(), bridge, null!, null!)
                {
                    NeedsFreshViewBeforeNextMutation = true
                };
                var live = ctx.RefreshViewAfterMutationAsync(before, includeHexes: true, isSpatialMutation: false, CancellationToken.None, settleDelayMs: 0).GetAwaiter().GetResult();
                Assert(!ctx.LastRefreshFailed && !ctx.NeedsFreshViewBeforeNextMutation && live.Meta.SandboxFrame == 51,
                    "Successful RefreshViewAfterMutationAsync must clear NeedsFreshViewBeforeNextMutation.");

                var failed = ctx.RefreshViewAfterMutationAsync(live, includeHexes: true, isSpatialMutation: false, CancellationToken.None, settleDelayMs: 0).GetAwaiter().GetResult();
                Assert(ReferenceEquals(failed, live) && ctx.LastRefreshFailed && ctx.NeedsFreshViewBeforeNextMutation,
                    "Failed RefreshViewAfterMutationAsync must set both LastRefreshFailed and NeedsFreshViewBeforeNextMutation.");
            }

            // (b) FinalizeSequentialToolView with LastRefreshFailed=true on PendingOrUnverified NEVER overwrites Succeeded to true.
            {
                var ctx = new ToolSessionContext(127, 1, new ArenaMatchConfig(), null!, null!, null!);
                ctx.MarkRefreshFailed();
                bool observed = true;
                var pendingInput = new ToolProcessOutcome(
                    Succeeded: true, // even a defensive malformed Succeeded=true input must be normalized to false!
                    Feedback: "WARNING [PendingOrUnverified] Order outcome unverified.",
                    AuditedActions: new List<(GameActionCommandDto, GameActionResultDto)>
                    {
                        (new GameActionCommandDto { ActionId = "p1", ActionType = "move_army" },
                         new GameActionResultDto { ActionId = "p1", ActionType = "move_army", Succeeded = false, OrderResponse = "Timeout", IsTimeout = true, OutcomeKind = OrderOutcomeKind.PendingOrUnverified })
                    },
                    UpdatedView: before,
                    ErrorCode: "PendingOrUnverified");

                var (finalOut, nextView, refreshWonders) = EmpireTurnToolSession.FinalizeSequentialToolView(
                    ctx, readGroup: false, before, pendingInput, ref observed);
                Assert(!finalOut.Succeeded &&
                       finalOut.ErrorCode == "PendingOrUnverified" &&
                       finalOut.Feedback.Contains("Live state unavailable. Do not resubmit.", StringComparison.Ordinal) &&
                       !observed &&
                       ctx.NeedsFreshViewBeforeNextMutation &&
                       !refreshWonders &&
                       ReferenceEquals(nextView, before),
                    $"LastRefreshFailed + PendingOrUnverified must keep Succeeded=false and reset observedThisResponse. Got Succeeded={finalOut.Succeeded}, observed={observed}.");
            }

            // (c) FinalizeSequentialToolView preserves confirmed engine rejections and NotGameOrder under LastRefreshFailed while invalidating cache.
            {
                var ctx = new ToolSessionContext(127, 1, new ArenaMatchConfig(), null!, null!, null!);
                ctx.MarkRefreshFailed();
                bool observed = true;
                var rejected = new ToolProcessOutcome(
                    Succeeded: false,
                    Feedback: "ERROR [Invalid] Not enough influence.",
                    AuditedActions: new List<(GameActionCommandDto, GameActionResultDto)>
                    {
                        (new GameActionCommandDto { ActionId = "r1", ActionType = "activate_civic" },
                         new GameActionResultDto { ActionId = "r1", ActionType = "activate_civic", Succeeded = false, OrderResponse = "Invalid", OutcomeKind = OrderOutcomeKind.Failed })
                    },
                    UpdatedView: before,
                    ErrorCode: "Invalid");
                var (rejOut, _, _) = EmpireTurnToolSession.FinalizeSequentialToolView(ctx, false, before, rejected, ref observed);
                Assert(!rejOut.Succeeded && rejOut.ErrorCode == "Invalid" && !observed && ctx.NeedsFreshViewBeforeNextMutation,
                    $"Confirmed rejection under failed diagnostics refresh must preserve ErrorCode=Invalid and reset observedThisResponse. Got Code={rejOut.ErrorCode}.");

                observed = true;
                var metaOrder = new ToolProcessOutcome(
                    Succeeded: true,
                    Feedback: "SUCCESS: Telegram sent.",
                    AuditedActions: new List<(GameActionCommandDto, GameActionResultDto)>
                    {
                        (new GameActionCommandDto { ActionId = "m1", ActionType = "send_diplomatic_telegram" },
                         new GameActionResultDto { ActionId = "m1", ActionType = "send_diplomatic_telegram", Succeeded = true, OrderResponse = "NotGameOrder", OutcomeKind = OrderOutcomeKind.Applied })
                    },
                    UpdatedView: before);
                var (metaOut, _, _) = EmpireTurnToolSession.FinalizeSequentialToolView(ctx, false, before, metaOrder, ref observed);
                Assert(metaOut.Succeeded && !observed && ctx.NeedsFreshViewBeforeNextMutation,
                    "NotGameOrder under failed optional refresh must preserve Succeeded=true while resetting observedThisResponse.");
            }

            // (d) FinalizeSequentialToolView resets observedThisResponse when a mutating call finishes without a fresher SandboxFrame, and preserves it when a fresher frame is returned.
            {
                var ctx = new ToolSessionContext(127, 1, new ArenaMatchConfig(), null!, null!, null!);
                bool observed = true;
                var sameFrameFail = new ToolProcessOutcome(false, "ERROR [Invalid] Rejected", new(), before, "Invalid");
                EmpireTurnToolSession.FinalizeSequentialToolView(ctx, false, before, sameFrameFail, ref observed);
                Assert(!observed && ctx.NeedsFreshViewBeforeNextMutation,
                    "Rejected call without fresher SandboxFrame must reset observedThisResponse and flag NeedsFreshViewBeforeNextMutation.");

                ctx.NeedsFreshViewBeforeNextMutation = false;
                observed = true;
                var appliedFresher = new ToolProcessOutcome(
                    true,
                    "SUCCESS: Moved",
                    new List<(GameActionCommandDto, GameActionResultDto)>
                    {
                        (new GameActionCommandDto { ActionId = "ok1", ActionType = "move_army" },
                         new GameActionResultDto { ActionId = "ok1", ActionType = "move_army", Succeeded = true, OrderResponse = "Valid", OutcomeKind = OrderOutcomeKind.Applied })
                    },
                    fresher);
                var (_, nextView, refreshWonders) = EmpireTurnToolSession.FinalizeSequentialToolView(ctx, false, before, appliedFresher, ref observed);
                Assert(observed && !ctx.NeedsFreshViewBeforeNextMutation && refreshWonders && ReferenceEquals(nextView, fresher),
                    "Applied mutation with fresher SandboxFrame must keep observedThisResponse=true and advance currentView.");
            }

            // (e) RecordToolOutcomeForRejectionFeedback never clears an unresolved rejection on PendingOrUnverified.
            {
                var ctx = new ToolSessionContext(127, 1, new ArenaMatchConfig(), null!, null!, null!);
                ctx.RecordToolOutcomeForRejectionFeedback("move_army", "33", succeeded: false, errorCode: "Invalid", feedback: "ERROR [Invalid] Path blocked.");
                ctx.RecordToolOutcomeForRejectionFeedback("move_army", "33", succeeded: false, errorCode: "PendingOrUnverified", feedback: "WARNING [PendingOrUnverified] Order outcome unverified.");
                Assert(ctx.CollectTopUnrecoverableRejections().Count == 1,
                    "PendingOrUnverified (Succeeded=false) must never erase rejection feedback.");
                ctx.RecordToolOutcomeForRejectionFeedback("move_army", "33", succeeded: true, errorCode: "PendingOrUnverified", feedback: "WARNING [PendingOrUnverified] Defensive guard.");
                Assert(ctx.CollectTopUnrecoverableRejections().Count == 1,
                    "Defensive guard: PendingOrUnverified must never erase rejection feedback even if Succeeded=true were passed.");
                ctx.RecordToolOutcomeForRejectionFeedback("move_army", "33", succeeded: true, errorCode: "", feedback: "SUCCESS: Moved.");
                Assert(ctx.CollectTopUnrecoverableRejections().Count == 0,
                    "A verified non-pending success must clear the tracked rejection scope.");
            }
        });

        runTest("DeepR17C-4: Broadened LiveFailureRefresh updates stale view for rejected actions outside narrow allowlist and NotGameOrder (send_message) refreshes IncomingTelegrams cleanly", () =>
        {
            // (a) Rejected action outside narrow allowlist (toggle_auto_explore / activate_civic) refreshes to fresher live view via LiveFailureRefresh.
            {
                var before = BuildLiveView(frame: 70);
                var fresher = BuildLiveView(frame: 71);
                fresher.Economy.InfluenceStock = 12f;

                var script = new ScriptedBridgeHandler();
                script.AddJson(new GameActionBatchResponse
                {
                    EmpireIndex = 1,
                    Turn = 127,
                    TotalCommands = 1,
                    FailedCount = 1,
                    Results = new List<GameActionResultDto>
                    {
                        new()
                        {
                            ActionId = "r17c-rej-refresh",
                            ActionType = "toggle_auto_explore",
                            Succeeded = false,
                            OrderResponse = "Invalid",
                            PostOrderResponse = "Invalid",
                            Message = "Rejected due to mid-turn state change",
                            EngineFailureFlags = new List<string> { "ArmyLocked" }
                        }
                    }
                });
                script.AddJson(fresher);
                using var bridge = new BridgeApiClient(new HttpClient(script) { BaseAddress = new Uri("http://test.invalid") });
                var ctx = new ToolSessionContext(127, 1, new ArenaMatchConfig(), bridge, null!, null!);

                var outcome = new SimulationOrderToolHandler().ExecuteAsync(
                    ctx,
                    new LlmToolCall { Id = "r17c-rej-refresh", Name = "auto_explore" },
                    TurnToolCatalog.AllSpecs["auto_explore"],
                    new Dictionary<string, string> { ["armyId"] = "33", ["enabled"] = "false" },
                    before,
                    CancellationToken.None).GetAwaiter().GetResult();

                Assert(!outcome.Succeeded &&
                       outcome.ErrorCode == "Invalid" &&
                       outcome.Feedback.Contains("Engine validation [ArmyLocked].", StringComparison.Ordinal) &&
                       outcome.UpdatedView.Meta.SandboxFrame == 71 &&
                       outcome.UpdatedView.Economy.InfluenceStock == 12f &&
                       !ctx.NeedsFreshViewBeforeNextMutation,
                    $"Broadened LiveFailureRefresh must return fresher frame 71 on rejected non-allowlist action. Got frame={outcome.UpdatedView.Meta.SandboxFrame}, flag={ctx.NeedsFreshViewBeforeNextMutation}.");
            }

            // (b) LiveFailureRefresh with null bridge or failed refresh flags NeedsFreshViewBeforeNextMutation=true without throwing.
            {
                var view = BuildLiveView(frame: 70);
                var offlineCtx = new ToolSessionContext(127, 1, new ArenaMatchConfig(), null!, null!, null!);
                var res = SimulationOrderToolHandler.TryRefreshFailureStateAsync(
                    offlineCtx,
                    new GameActionCommandDto { ActionId = "x", ActionType = "activate_civic" },
                    view,
                    CancellationToken.None,
                    "Invalid",
                    "Rejected").GetAwaiter().GetResult();
                Assert(res == null && offlineCtx.NeedsFreshViewBeforeNextMutation,
                    "LiveFailureRefresh with null bridge must return null and flag NeedsFreshViewBeforeNextMutation=true.");
            }

            // (c) NotGameOrder (send_message -> send_diplomatic_telegram) refreshes IncomingTelegrams when bridge is live and flags NeedsFreshViewBeforeNextMutation when unavailable.
            {
                var before = BuildLiveView(frame: 80);
                var withTelegram = BuildLiveView(frame: 80);
                withTelegram.IncomingTelegrams.Add(new DiplomaticTelegramDto
                {
                    TelegramId = 501,
                    Turn = 127,
                    SenderEmpireIndex = 2,
                    SenderEmpireName = "Rival",
                    RecipientEmpireIndex = 1,
                    IsPublicBroadcast = false,
                    Subject = "Border",
                    Message = "Hold your scouts."
                });

                var script = new ScriptedBridgeHandler();
                script.AddJson(new GameActionBatchResponse
                {
                    EmpireIndex = 1,
                    Turn = 127,
                    TotalCommands = 1,
                    SucceededCount = 1,
                    Results = new List<GameActionResultDto>
                    {
                        new()
                        {
                            ActionId = "msg-1",
                            ActionType = "send_diplomatic_telegram",
                            Succeeded = true,
                            OrderType = "DiplomaticTelegram",
                            OrderResponse = "NotGameOrder",
                            Message = "Telegram delivered to Empire #2."
                        }
                    }
                });
                script.AddJson(withTelegram);
                using var bridge = new BridgeApiClient(new HttpClient(script) { BaseAddress = new Uri("http://test.invalid") });
                var ctx = new ToolSessionContext(127, 1, new ArenaMatchConfig(), bridge, null!, null!);
                var outcome = new SimulationOrderToolHandler().ExecuteAsync(
                    ctx,
                    new LlmToolCall { Id = "msg-1", Name = "send_message" },
                    TurnToolCatalog.AllSpecs["send_message"],
                    new Dictionary<string, string> { ["empireId"] = "2", ["subject"] = "Hello", ["body"] = "Peace?" },
                    before,
                    CancellationToken.None).GetAwaiter().GetResult();

                Assert(outcome.Succeeded &&
                       outcome.UpdatedView.IncomingTelegrams.Count == 1 &&
                       outcome.UpdatedView.IncomingTelegrams[0].TelegramId == 501 &&
                       ctx.NeedsFreshViewBeforeNextMutation,
                    $"NotGameOrder send_message must refresh IncomingTelegrams cleanly and keep NeedsFreshViewBeforeNextMutation=true on same SandboxFrame. Got count={outcome.UpdatedView.IncomingTelegrams.Count}, flag={ctx.NeedsFreshViewBeforeNextMutation}.");
            }
        });

        runTest("DeepR17C-5: Strict line caps (EmpireTurnToolSession.cs <= 998/1000, all other owned files <= 980) and PendingOrUnverified Succeeded=false source invariants", () =>
        {
            string repoRoot = FindRepoRoot();
            string sessionPath = Path.Combine(repoRoot, "src", "HumankindArena.Orchestrator", "EmpireTurnToolSession.cs");
            int sessionLines = File.ReadAllLines(sessionPath).Length;
            Assert(sessionLines > 0 && sessionLines <= 998,
                $"EmpireTurnToolSession.cs has {sessionLines} lines (must stay <= 998 and strictly <= 1000).");

            string[] capped980 =
            {
                "src/HumankindArena.Orchestrator/Tools/Simulation/SimulationOrderToolHandler.cs",
                "src/HumankindArena.Orchestrator/Tools/Queues/QueueExecution.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/Diagnostics/LiveFailureRefresh.cs",
                "src/HumankindArena.Orchestrator/Tools/ITurnToolHandler.cs",
                "src/HumankindArena.Orchestrator/EmpireTurnToolSession.Palette.cs",
                "src/HumankindArena.Orchestrator/Tests/DeepRound17CExecutionTimeoutAndCacheTests.cs"
            };
            foreach (string rel in capped980)
            {
                int lines = File.ReadAllLines(Path.Combine(repoRoot, rel)).Length;
                Assert(lines > 0 && lines <= 980, $"{rel} has {lines} lines (cap 980).");
            }

            string simSource = File.ReadAllText(Path.Combine(repoRoot, "src/HumankindArena.Orchestrator/Tools/Simulation/SimulationOrderToolHandler.cs"));
            Assert(!simSource.Contains("new ToolProcessOutcome(true,\"WARNING [PendingOrUnverified]", StringComparison.Ordinal) &&
                   !simSource.Contains("new ToolProcessOutcome(true,$\"WARNING [PendingOrUnverified]", StringComparison.Ordinal),
                "SimulationOrderToolHandler must never return Succeeded=true for PendingOrUnverified outcomes.");

            string sessionSource = File.ReadAllText(sessionPath);
            Assert(sessionSource.Contains("NeedsFreshViewBeforeNextMutation", StringComparison.Ordinal) &&
                   sessionSource.Contains("FinalizeSequentialToolView", StringComparison.Ordinal),
                "EmpireTurnToolSession.cs must wire NeedsFreshViewBeforeNextMutation and FinalizeSequentialToolView.");
        });
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root from test base directory.");
    }

    private static EmpireCompleteHumanView BuildLiveView(int frame)
    {
        var v = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = 1,
                GameId = "r17c-test",
                LoadId = "r17c-load",
                BridgeVersion = "0.6.17",
                Turn = 127,
                SandboxFrame = frame,
                WorldWidth = 12,
                WorldHeight = 10,
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 1, IsSelf = true, EmpireName = "Self" },
                    new() { EmpireIndex = 2, IsSelf = false, EmpireName = "Rival" }
                }
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 250f,
                InfluenceStock = 100f
            }
        };
        v.Map.HexTilesIncluded = true;
        v.Map.TotalWorldTiles = 120;
        v.Map.ExploredTileCount = 4;
        v.Map.VisibleTileCount = 3;
        for (int i = 0; i < 4; i++)
        {
            v.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = i,
                Column = i,
                Row = 0,
                TerrainType = "Plain",
                BattleUnitIndex = -1,
                MovementCost = null,
                BorderDistance = -1,
                VisibilityState = i == 3 ? "ExploredFogged" : "LiveVisible"
            });
        }
        v.Military.OwnArmies.Add(new ArmyCompleteState
        {
            OwnerEmpireIndex = 1,
            ArmyGuid = 33UL,
            TileIndex = 0,
            Column = 0,
            Row = 0,
            MovementSpeed = 4f,
            IsLocked = false,
            Units = new List<UnitCompleteState>
            {
                new() { UnitGuid = 31UL, DefinitionName = "Scout", HealthRatio = 1f, MovementRatio = 1f, OwnCondition = new OwnUnitConditionDto() }
            }
        });
        v.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
        {
            OtherEmpireIndex = 2,
            DiplomaticState = "Peace",
            IsFullyKnown = true
        });
        PlayerViewBoundary.Check(v, 1, "r17c-test", 127);
        return v;
    }

    private static EmpireCompleteHumanView BuildQueueView(int frame)
    {
        var v = BuildLiveView(frame);
        v.Map.ExploredTerritories.Add(new TerritoryCompleteState
        {
            TerritoryIndex = 3,
            OwnerEmpireIndex = 1,
            Claimed = true,
            SettlementGuid = 791UL
        });
        v.Map.ExploredHexTiles[0].TerritoryIndex = 3;
        v.Settlements.Add(new SettlementCompleteState
        {
            SettlementGuid = 791UL,
            Name = "Babylon",
            Status = "City",
            IsAbleToProduce = true,
            Column = 0,
            Row = 0,
            MainTerritoryIndex = 3,
            AttachedTerritoryIndices = new List<int> { 3 },
            Population = 6f,
            PopulationLimit = 10f,
            StabilityCurrent = 85f,
            StabilityTarget = 85f,
            ConstructionQueue = new List<QueuedConstructionDto>
            {
                new() { QueueIndex = 0, ConstructionId = 30UL, DefinitionName = "Granary", TargetTileIndex = -1 }
            },
            AvailableConstructions = new List<AvailableConstructionDto>
            {
                new() { DefinitionName = "Workshop", IsAvailable = true, IsPositionable = false },
                new() { DefinitionName = "Market", IsAvailable = true, IsPositionable = false }
            }
        });
        PlayerViewBoundary.Check(v, 1, "r17c-test", 127);
        return v;
    }
}
