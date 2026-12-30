using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Llm;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

internal static class Round19ConcurrencyPlatform20Tests
{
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

    private static string StripComments(string source) => Regex.Replace(
        source,
        @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|(/\*[\s\S]*?\*/|//[^\r\n]*)",
        m => m.Groups[1].Success ? m.Groups[1].Value : string.Empty);

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, int, Task<HttpResponseMessage>> _responder;
        public int CallCount { get; private set; }

        public StubHandler(Func<HttpRequestMessage, int, Task<HttpResponseMessage>> responder) => _responder = responder;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            int idx = ++CallCount;
            return _responder(request, idx);
        }
    }

    private static EmpireCompleteHumanView BuildSeatView(string gameId, string loadId, int seat, int turn, int frame) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            GameId = gameId,
            LoadId = loadId,
            BridgeVersion = ArenaRelease.Current,
            EmpireIndex = seat,
            IsAlive = true,
            Turn = turn,
            SandboxFrame = frame,
            WorldWidth = 30,
            WorldHeight = 20,
            NumberOfMajorEmpires = 4,
            KnownFameStandings = new List<FameStandingDto>
            {
                new() { EmpireIndex = seat, IsSelf = true },
                new() { EmpireIndex = (seat + 1) % 4 }
            }
        },
        Map = new MapVisionState { HexTilesIncluded = true },
        Diplomacy = new DiplomacyCompleteState { GrievanceViewerEmpireIndex = seat }
    };

    internal static void Register(Action<string, Action> run)
    {
        run("R19-1: BattleWaitPublication.WithSeat updates one seat immutably, preserves sibling seats across frames, blocks downgrades & drops prior turns", () =>
        {
            var scope = new MatchSnapshotLifetime("game-r19");
            var v0 = BuildSeatView("game-r19", scope.LoadId, 0, 7, 53);
            var v1 = BuildSeatView("game-r19", scope.LoadId, 1, 7, 53);
            var v2 = BuildSeatView("game-r19", scope.LoadId, 2, 7, 53);
            var initial = new HumankindLLMBridge.BattleWaitPublication(scope, 7, 53,
                new Dictionary<int, EmpireCompleteHumanView> { [0] = v0, [1] = v1, [2] = v2 });

            // Single-seat advance of seat 1 from frame 53 -> 54 must preserve seats 0 and 2 on frame 53!
            var v1New = BuildSeatView("game-r19", scope.LoadId, 1, 7, 54);
            var updated = initial.WithSeat(scope, 7, 54, 1, v1New);
            Assert(!ReferenceEquals(initial, updated), "WithSeat must return a new immutable publication.");
            Assert(ReferenceEquals(initial.Candidate(scope, 1), v1), "Original publication must remain immutable.");
            Assert(ReferenceEquals(updated.Candidate(scope, 1), v1New) &&
                   ReferenceEquals(updated.Candidate(scope, 0), v0) &&
                   ReferenceEquals(updated.Candidate(scope, 2), v2),
                "Updating seat 1 to frame 54 must preserve sibling seats 0 and 2 on frame 53.");

            // Downgrade refusal for seat 1 (frame 53 < 54)
            var downgradeAttempt = updated.WithSeat(scope, 7, 53, 1, v1);
            Assert(ReferenceEquals(downgradeAttempt.Candidate(scope, 1), v1New),
                "WithSeat must refuse downgrading a seat to an older frame.");

            // Turn advance (7 -> 8) drops prior-turn sibling seats cleanly
            var v1Turn8 = BuildSeatView("game-r19", scope.LoadId, 1, 8, 60);
            var nextTurn = updated.WithSeat(scope, 8, 60, 1, v1Turn8);
            Assert(ReferenceEquals(nextTurn.Candidate(scope, 1), v1Turn8) &&
                   nextTurn.Candidate(scope, 0) == null &&
                   nextTurn.Candidate(scope, 2) == null,
                "WithSeat on a new turn must evict prior-turn seats.");

            // Wrong load / closed scope rejected
            var otherScope = new MatchSnapshotLifetime("game-r19");
            var wrongLoadView = BuildSeatView("game-r19", otherScope.LoadId, 1, 8, 61);
            var rejected = nextTurn.WithSeat(scope, 8, 61, 1, wrongLoadView);
            Assert(ReferenceEquals(rejected.Candidate(scope, 1), v1Turn8), "Mismatched LoadId must not replace seat.");
            scope.Close();
            Assert(nextTurn.Candidate(scope, 1) == null, "Closed scope must never supply a battle wait candidate.");
        });

        run("R19-2: SnapshotSyncHook single-seat fresh capture, lazy BuildGodView, mid-turn elimination, observer slots & ClearLiveEntityMapsCache", () =>
        {
            string root = FindRepoRoot();
            string sync = StripComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "SnapshotSyncHook.cs")));
            string single = StripComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "SnapshotSyncHook.SingleSeat.cs")));
            string extractor = StripComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "StateExtractorCore.cs")));
            string core = StripComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "OrderExecutorCore.cs")));
            string http = StripComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "BridgeHttpServer.cs")));
            string ser = StripComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "BridgeHttpServer.Serialization.cs")));

            Assert(sync.Contains("internal static partial class SnapshotSyncHook", StringComparison.Ordinal) &&
                   !sync.Contains("BuildGodView(", StringComparison.Ordinal) &&
                   sync.Contains("CaptureSingleSeat(scope, empireIndex)", StringComparison.Ordinal) &&
                   sync.Contains("BuildGodViewOnDemand(scope, includeHexes)", StringComparison.Ordinal) &&
                   sync.Contains("entering = !_hasPublishedInScope;", StringComparison.Ordinal) &&
                   sync.Contains("LateWarTelemetryExtractor.ClearLiveEntityMapsCache();", StringComparison.Ordinal),
                "SnapshotSyncHook.cs missing partial single-seat/lazy-GodView/ClearLiveEntityMapsCache wiring.");

            // Verify ClearLiveEntityMapsCache is called outside lock(RefreshGate) in both ResetLifetime and Patch_InitializeOnLoad.
            int resetIdx = sync.IndexOf("private static void ResetLifetime(", StringComparison.Ordinal);
            int loadIdx = sync.IndexOf("Patch_InitializeOnLoad", StringComparison.Ordinal);
            int clearCount = Regex.Matches(sync, @"LateWarTelemetryExtractor\.ClearLiveEntityMapsCache\(\);").Count;
            Assert(resetIdx > 0 && loadIdx > resetIdx && clearCount >= 2,
                $"Expected ClearLiveEntityMapsCache() in both ResetLifetime and Patch_InitializeOnLoad (found {clearCount}).");

            Assert(single.Contains("ExtractEmpireHumanView(empireIndex, true)", StringComparison.Ordinal) &&
                   single.Contains("prevPub.WithSeat(scope, turn, frame, empireIndex, view)", StringComparison.Ordinal) &&
                   single.Contains("_cachedOverviewStale = true;", StringComparison.Ordinal) &&
                   single.Contains("BuildGodView(overview, views, includeHexes)", StringComparison.Ordinal) &&
                   single.Contains("!_cachedGodView.HexTilesIncluded || built.HexTilesIncluded", StringComparison.Ordinal) &&
                   single.Contains("GetObserverOverview()", StringComparison.Ordinal) &&
                   single.Contains("GetObserverGodView(", StringComparison.Ordinal) &&
                   single.Contains("GetObserverEmpireHumanView(", StringComparison.Ordinal),
                "SnapshotSyncHook.SingleSeat.cs missing full-hex single-seat, non-downgrading lazy GodView, or observer cache readers.");

            Assert(extractor.Contains("BuildGodView(GameOverviewDto overview, Dictionary<int, EmpireCompleteHumanView> views, bool includeHexes = true)", StringComparison.Ordinal),
                "StateExtractorCore.BuildGodView must accept bool includeHexes = true.");

            Assert(core.Contains("anySimOrderSucceeded && !response.EmpireMarkedReady", StringComparison.Ordinal) &&
                   core.Contains("anySimOrderSucceeded && response.EmpireMarkedReady", StringComparison.Ordinal),
                "OrderExecutorCore must skip GetOverview(fresh: true) on mid-turn orders and run it only when EmpireMarkedReady.");

            Assert(http.Contains("IsObserverCacheOnly(req)", StringComparison.Ordinal) &&
                   http.Contains("X-Arena-Observer", StringComparison.Ordinal) &&
                   http.Contains("cacheOnly", StringComparison.Ordinal) &&
                   http.Contains("GetObserverOverview()", StringComparison.Ordinal) &&
                   http.Contains("GetObserverGodView(", StringComparison.Ordinal) &&
                   http.Contains("GetObserverEmpireHumanView(", StringComparison.Ordinal),
                "BridgeHttpServer.cs must route observer cacheOnly/X-Arena-Observer requests without acquiring AiApiMutex.");

            Assert(ser.Contains("JsonSerializer.Create(JsonSettings)", StringComparison.Ordinal) &&
                   ser.Contains("new StreamWriter(", StringComparison.Ordinal) &&
                   ser.Contains("ThresholdGzipStream", StringComparison.Ordinal) &&
                   !ser.Contains("JsonConvert.SerializeObject", StringComparison.Ordinal),
                "BridgeHttpServer.Serialization.cs must stream JSON directly without intermediate UTF-16 string allocation.");
        });

        run("R19-3: MainThreadWork 3-state atomic cancellation, HasMainThreadHost fail-closed, PreviewLockRetry loadId & Overbuild compiled delegate", () =>
        {
            string root = FindRepoRoot();
            string plugin = StripComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Plugin.cs")));
            string mtw = StripComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "MainThreadWork.cs")));
            string retry = StripComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "PreviewLockRetry.cs")));
            string overbuild = StripComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "SandboxLegalityAccess.ProjectPopulation.cs")));

            Assert(plugin.Contains("internal static bool HasMainThreadHost => _hudOverlay != null;", StringComparison.Ordinal),
                "Plugin.cs must expose HasMainThreadHost.");

            Assert(mtw.Contains("if (!Plugin.HasMainThreadHost)", StringComparison.Ordinal) &&
                   mtw.Contains("TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously)", StringComparison.Ordinal) &&
                   mtw.Contains("StatePending = 0", StringComparison.Ordinal) &&
                   mtw.Contains("StateRunning = 1", StringComparison.Ordinal) &&
                   mtw.Contains("StateCancelled = 2", StringComparison.Ordinal) &&
                   mtw.Contains("Interlocked.CompareExchange(ref state, StateRunning, StatePending)", StringComparison.Ordinal) &&
                   mtw.Contains("Interlocked.CompareExchange(ref state, StateCancelled, StatePending)", StringComparison.Ordinal) &&
                   !mtw.Contains("ManualResetEventSlim", StringComparison.Ordinal) &&
                   mtw.Contains("TryRun(Action work, int timeoutMs, out string error)", StringComparison.Ordinal) &&
                   mtw.Contains("TryRun(Action work, int timeoutMs, out string error, string expectedLoadId, int? expectedTurn = null)", StringComparison.Ordinal),
                "MainThreadWork.cs must implement fail-closed HasMainThreadHost check, 3-state atomic cancellation, and load/turn overload.");

            Assert(retry.Contains("remainingMs,\r\n                    out _,\r\n                    loadId", StringComparison.Ordinal) ||
                   retry.Contains("remainingMs,\n                    out _,\n                    loadId", StringComparison.Ordinal) ||
                   Regex.IsMatch(retry, @"MainThreadWork\.TryRun\([^;]+remainingMs,\s*out _,\s*loadId\)"),
                "PreviewLockRetry.TryMainThreadLocked must pass loadId to MainThreadWork.TryRun.");

            Assert(overbuild.Contains("Expression.Lambda<Func<DistrictDefinition, object, int, bool>>", StringComparison.Ordinal) &&
                   overbuild.Contains("CheckTilePrerequisite", StringComparison.Ordinal) &&
                   overbuild.Contains("IsReplaceableOrDestroyable", StringComparison.Ordinal) &&
                   overbuild.Contains("MiCheckTilePrerequisite.Invoke(", StringComparison.Ordinal) &&
                   overbuild.Contains("FastReadDistrictType", StringComparison.Ordinal) &&
                   overbuild.Contains("FastReadDistrictDef", StringComparison.Ordinal) &&
                   overbuild.Contains("FastReadDistrictWorldPos", StringComparison.Ordinal),
                "SandboxLegalityAccess.ProjectPopulation.cs must compile CheckTilePrerequisite + district getters with safe fallback.");
        });

        run("R19-4: BridgeApiClient preserves StatusCode on PostJsonAsync and never retries after full HttpClient.Timeout", () =>
        {
            // (a) PostJsonAsync preserves HttpStatusCode on HttpRequestException
            var statusHandler = new StubHandler((_, _) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.Conflict)
                {
                    Content = new StringContent("{\"error\":\"stale\"}", Encoding.UTF8, "application/json")
                }));
            using (var bridge = new BridgeApiClient(new HttpClient(statusHandler) { BaseAddress = new Uri("http://test.invalid") }))
            {
                HttpRequestException? caught = null;
                try { bridge.LeaveGameAsync(CancellationToken.None).GetAwaiter().GetResult(); }
                catch (HttpRequestException ex) { caught = ex; }
                Assert(caught != null && caught.StatusCode == HttpStatusCode.Conflict,
                    $"PostJsonAsync must attach StatusCode=409 to HttpRequestException (got {caught?.StatusCode}).");
            }

            // (b) ReadPlayerViewAsync does NOT retry on HttpClient.Timeout (TaskCanceledException while ct not cancelled)
            var timeoutHandler = new StubHandler((_, _) => throw new TaskCanceledException("Simulated 45s HttpClient timeout"));
            using (var bridge = new BridgeApiClient(new HttpClient(timeoutHandler) { BaseAddress = new Uri("http://test.invalid") }))
            {
                var res = bridge.GetEmpireHumanViewAsync(0, includeHexes: true, fresh: true, CancellationToken.None).GetAwaiter().GetResult();
                Assert(res == null && timeoutHandler.CallCount == 1,
                    $"ReadPlayerViewAsync must not retry after HttpClient timeout (got calls={timeoutHandler.CallCount}).");
            }

            // (c) ReadPlayerViewAsync still retries once on transient HTTP 503 when fresh=true
            var retryHandler = new StubHandler((_, attempt) =>
            {
                if (attempt == 1)
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
                var v = BuildSeatView("g-r19", "load-r19", 0, 5, 12);
                v.Map.ExploredTerritories = new List<TerritoryCompleteState>();
                v.Map.ExploredHexTiles = new List<HexTileCompleteState>();
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(v), Encoding.UTF8, "application/json")
                });
            });
            using (var bridge = new BridgeApiClient(new HttpClient(retryHandler) { BaseAddress = new Uri("http://test.invalid") }))
            {
                var view = bridge.GetEmpireHumanViewAsync(0, includeHexes: false, fresh: true, CancellationToken.None).GetAwaiter().GetResult();
                Assert(view != null && view.Meta.EmpireIndex == 0 && retryHandler.CallCount == 2,
                    $"ReadPlayerViewAsync should retry transient 503 once (got calls={retryHandler.CallCount}, viewNull={view == null}).");
            }
        });

        run("R19-5: OpenAiStreamingClient closed static reason codes, ValueKind.Array checks & ParseUsage guards with zero body echo", () =>
        {
            static LlmStreamCallResult RunOne(HttpResponseMessage msg, bool requireServedModel = true)
            {
                var h = new StubHandler((_, _) => Task.FromResult(msg));
                using var client = new OpenAiStreamingClient(h);
                var profile = new LlmEndpointProfile
                {
                    Model = "qwen4-max",
                    BaseUrl = "https://fixture.invalid/v1",
                    ApiKey = "k",
                    MaxRetries = 1,
                    RequireServedModelMatch = requireServedModel
                };
                return client.CompleteAsync(profile, new List<LlmChatMessage> { new() { Role = "user", Content = "hi" } },
                    CancellationToken.None, null, "auto").GetAwaiter().GetResult();
            }

            // 1. StreamingResponseRejected
            var sseResp = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("data: SECRET_LEAK_TOKEN\n\n") };
            sseResp.Content.Headers.ContentType = new MediaTypeHeaderValue("text/event-stream");
            var r1 = RunOne(sseResp);
            Assert(!r1.Succeeded && r1.ErrorMessage.Contains("StreamingResponseRejected", StringComparison.Ordinal) &&
                   !r1.ErrorMessage.Contains("SECRET_LEAK_TOKEN", StringComparison.Ordinal),
                $"Expected StreamingResponseRejected, got: {r1.ErrorMessage}");

            // 2. ServedModelMismatch
            var r2 = RunOne(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"model\":\"SECRET_LEAK_TOKEN\",\"choices\":[{\"finish_reason\":\"stop\",\"message\":{\"role\":\"assistant\",\"content\":\"ok\"}}]}")
            });
            Assert(!r2.Succeeded && r2.ErrorMessage.Contains("ServedModelMismatch", StringComparison.Ordinal) &&
                   !r2.ErrorMessage.Contains("SECRET_LEAK_TOKEN", StringComparison.Ordinal),
                $"Expected ServedModelMismatch, got: {r2.ErrorMessage}");

            // 3. DuplicateJsonKey
            var r3 = RunOne(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"model\":\"qwen4-max\",\"model\":\"SECRET_LEAK_TOKEN\",\"choices\":[{\"finish_reason\":\"stop\",\"message\":{\"role\":\"assistant\",\"content\":\"ok\"}}]}")
            });
            Assert(!r3.Succeeded && r3.ErrorMessage.Contains("DuplicateJsonKey", StringComparison.Ordinal) &&
                   !r3.ErrorMessage.Contains("SECRET_LEAK_TOKEN", StringComparison.Ordinal),
                $"Expected DuplicateJsonKey, got: {r3.ErrorMessage}");

            // 4. TruncatedFinishReason
            var r4 = RunOne(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"model\":\"qwen4-max\",\"choices\":[{\"finish_reason\":\"length\",\"message\":{\"role\":\"assistant\",\"content\":\"SECRET_LEAK_TOKEN\"}}]}")
            });
            Assert(!r4.Succeeded && r4.ErrorMessage.Contains("TruncatedFinishReason", StringComparison.Ordinal) &&
                   !r4.ErrorMessage.Contains("SECRET_LEAK_TOKEN", StringComparison.Ordinal),
                $"Expected TruncatedFinishReason, got: {r4.ErrorMessage}");

            // 5. ProviderErrorObject
            var r5 = RunOne(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"error\":{\"message\":\"SECRET_LEAK_TOKEN\"}}")
            });
            Assert(!r5.Succeeded && r5.ErrorMessage.Contains("ProviderErrorObject", StringComparison.Ordinal) &&
                   !r5.ErrorMessage.Contains("SECRET_LEAK_TOKEN", StringComparison.Ordinal),
                $"Expected ProviderErrorObject, got: {r5.ErrorMessage}");

            // 6. MalformedChoices (non-array choices)
            var r6 = RunOne(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"model\":\"qwen4-max\",\"choices\":\"SECRET_LEAK_TOKEN\"}")
            });
            Assert(!r6.Succeeded && r6.ErrorMessage.Contains("MalformedChoices", StringComparison.Ordinal) &&
                   !r6.ErrorMessage.Contains("SECRET_LEAK_TOKEN", StringComparison.Ordinal),
                $"Expected MalformedChoices, got: {r6.ErrorMessage}");

            // 7. MalformedToolCalls (non-array tool_calls)
            var r7 = RunOne(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"model\":\"qwen4-max\",\"choices\":[{\"finish_reason\":\"tool_calls\",\"message\":{\"role\":\"assistant\",\"tool_calls\":\"SECRET_LEAK_TOKEN\"}}]}")
            });
            Assert(!r7.Succeeded && r7.ErrorMessage.Contains("MalformedToolCalls", StringComparison.Ordinal) &&
                   !r7.ErrorMessage.Contains("SECRET_LEAK_TOKEN", StringComparison.Ordinal),
                $"Expected MalformedToolCalls, got: {r7.ErrorMessage}");

            // 8. ParseUsage guards: negative values & cached > prompt rejected; valid values accepted
            var badUsage = RunOne(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"model\":\"qwen4-max\",\"choices\":[{\"finish_reason\":\"stop\",\"message\":{\"role\":\"assistant\",\"content\":\"ok\"}}],\"usage\":{\"prompt_tokens\":100,\"completion_tokens\":20,\"prompt_tokens_details\":{\"cached_tokens\":150},\"completion_tokens_details\":{\"reasoning_tokens\":-5}}}")
            });
            Assert(badUsage.Succeeded && badUsage.UsageReported && badUsage.PromptTokens == 100 && badUsage.CompletionTokens == 20 &&
                   !badUsage.CacheUsageReported && badUsage.CachedTokens == 0 &&
                   !badUsage.ReasoningUsageReported && badUsage.ReasoningTokens == 0,
                "ParseUsage must reject cached > prompt and negative reasoning tokens while preserving valid prompt/completion counts.");

            var negUsage = RunOne(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"model\":\"qwen4-max\",\"choices\":[{\"finish_reason\":\"stop\",\"message\":{\"role\":\"assistant\",\"content\":\"ok\"}}],\"usage\":{\"prompt_tokens\":-1,\"completion_tokens\":10}}")
            });
            Assert(negUsage.Succeeded && !negUsage.UsageReported && negUsage.PromptTokens == 0,
                "ParseUsage must reject negative prompt_tokens and leave UsageReported=false.");
        });

        run("R19-6: ToolOutputContinuationCompactor budgets Pass 1 & Pass 2 triggers against non-reasoning chars while reporting full telemetry metrics", () =>
        {
            // Thinking model Round 8: 80K immutable ReasoningContent + only 36K read-only tool outputs -> must NOT wipe out read-only outputs!
            var msgs = new List<LlmChatMessage>
            {
                new() { Role = "system", Content = "sys" },
                new() { Role = "user", Content = "turn 1" }
            };
            for (int r = 1; r <= 8; r++)
            {
                msgs.Add(new LlmChatMessage
                {
                    Role = "assistant",
                    Content = $"plan {r}",
                    ReasoningContent = new string('T', 10_000),
                    ToolCalls = new List<LlmToolCall>
                    {
                        new() { Id = $"t_{r}", Name = "view_panel", ArgumentsJson = "{\"tab\":\"cities\"}" }
                    }
                });
                msgs.Add(new LlmChatMessage
                {
                    Role = "tool",
                    ToolCallId = $"t_{r}",
                    Name = "view_panel",
                    Content = $"## Panel R{r}\n" + new string('P', 4_500)
                });
            }

            int fullBefore = ToolOutputContinuationCompactor.MeasureContinuationChars(msgs);
            int compactableBefore = ToolOutputContinuationCompactor.MeasureCompactableContinuationChars(msgs);
            Assert(fullBefore > 110_000 && compactableBefore < 64_000,
                $"Sanity check failed: full={fullBefore}, compactable={compactableBefore}.");

            var metrics = ToolOutputContinuationCompactor.ApplyToolOutputsOnly(msgs);
            Assert(metrics.CompactedEntries == 0 && metrics.RawChars == fullBefore && metrics.Chars == fullBefore,
                $"Heavy ReasoningContent must not trigger premature compaction of 36K tool outputs (compacted={metrics.CompactedEntries}, raw={metrics.RawChars}, chars={metrics.Chars}).");

            // Now push compactable chars to ~70K (50K read-only + 20K huge action dumps) alongside 85K reasoning:
            // Pass 1 triggers (> 64K non-reasoning), compacts read-only outputs, dropping non-reasoning < 80K -> Pass 2 MUST NOT touch action dumps!
            var pass2Guard = new List<LlmChatMessage>
            {
                new() { Role = "system", Content = "sys" },
                new() { Role = "user", Content = "turn 1" }
            };
            for (int r = 1; r <= 10; r++)
            {
                bool isAction = r <= 4;
                string name = isAction ? "city_queue" : "view_panel";
                string content = isAction
                    ? $"OK [Verified]: City {800 + r}\n" + new string('A', 5_000)
                    : $"## Cities {r}\n" + new string('R', 8_500);
                pass2Guard.Add(new LlmChatMessage
                {
                    Role = "assistant",
                    Content = "step",
                    ReasoningContent = new string('W', 8_500),
                    ToolCalls = new List<LlmToolCall> { new() { Id = $"g_{r}", Name = name, ArgumentsJson = "{}" } }
                });
                pass2Guard.Add(new LlmChatMessage
                {
                    Role = "tool",
                    ToolCallId = $"g_{r}",
                    Name = name,
                    Content = content
                });
            }
            string origAction1 = pass2Guard.Single(m => m.ToolCallId == "g_1").Content!;
            var m2 = ToolOutputContinuationCompactor.ApplyToolOutputsOnly(pass2Guard);
            Assert(m2.CompactedEntries > 0 &&
                   pass2Guard.Single(m => m.ToolCallId == "g_1").Content == origAction1 &&
                   m2.Chars == ToolOutputContinuationCompactor.MeasureContinuationChars(pass2Guard),
                "Pass 2 must not cap action receipts when non-reasoning continuation chars are <= 80K after Pass 1.");
        });

        run("R19-7: MatchTelemetryRecorder prunes per-turn aggregates and IncomingDemandProjector prunes resolved Bridge >=0.6.20 proposals", () =>
        {
            string tmpDir = Path.Combine(Path.GetTempPath(), "hk_r19_rec_" + Guid.NewGuid().ToString("N")[..8]);
            try
            {
                var cfg = new ArenaMatchConfig { RunName = "r19test", RunsOutputDirectory = tmpDir };
                var rec = new MatchTelemetryRecorder(cfg);
                rec.RecordTurnAutoFinalized(turn: 1, empireIndex: 0, rounds: 10);
                var ov = new GameOverviewDto
                {
                    IsInGame = true,
                    GameId = "g1",
                    LoadId = "l1",
                    Turn = 1,
                    SandboxFrame = 10,
                    NumberOfMajorEmpires = 2,
                    MajorEmpires = new List<EmpireSummaryDto>
                    {
                        new() { EmpireIndex = 0, IsAlive = true },
                        new() { EmpireIndex = 1, IsAlive = true }
                    }
                };
                rec.RecordTurnMetrics(1, 100, ov, 10, 5, 0);

                var fiAgg = typeof(MatchTelemetryRecorder).GetField("_turnCallAggregates", BindingFlags.NonPublic | BindingFlags.Instance)!;
                var fiCap = typeof(MatchTelemetryRecorder).GetField("_roundCapFinalizedByTurn", BindingFlags.NonPublic | BindingFlags.Instance)!;
                var aggDict = (System.Collections.IDictionary)fiAgg.GetValue(rec)!;
                var capDict = (System.Collections.IDictionary)fiCap.GetValue(rec)!;
                Assert(!aggDict.Contains(1) && !capDict.Contains(1),
                    "RecordTurnMetrics must prune _turnCallAggregates and _roundCapFinalizedByTurn for the recorded turn.");
            }
            finally
            {
                try { if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, recursive: true); } catch { }
            }

            // IncomingDemandProjector pruning on Bridge >= 0.6.20
            var before = BuildSeatView("g-prop", "load-prop", 1, 10, 100);
            before.Diplomacy.MajorRelations = new List<MajorDiplomaticRelationDto>
            {
                new() { OtherEmpireIndex = 2, OtherIsAlive = true, DiplomaticState = "Peace" }
            };
            var projector = new IncomingDemandProjector();
            projector.RecordOutgoingProposal(1, 2, "ProposeCulturalAgreement", 10, before);
            projector.RecordOutgoingProposal(1, 2, "ProposeAllianceTreaty", 10, before);
            Assert(projector.CaptureOwn(1, "g-prop", "load-prop").Length == 2, "Both proposals should be recorded on Turn 10.");

            // On Turn 12: CulturalAgreement is still live Proposed; AllianceTreaty is resolved (absent from native records).
            var later = BuildSeatView("g-prop", "load-prop", 1, 12, 120);
            later.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 2 });
            later.Diplomacy.MajorRelations = new List<MajorDiplomaticRelationDto>
            {
                new()
                {
                    OtherEmpireIndex = 2,
                    OtherIsAlive = true,
                    DiplomaticState = "Peace",
                    PendingAgreementProposition = new DiplomaticPropositionDto
                    {
                        Category = "Cultural",
                        Status = "Proposed",
                        InitiatorEmpireIndex = 1,
                        SignerEmpireIndex = 2,
                        TurnProposed = 10
                    }
                }
            };
            string rendered = projector.FormatViewerOutgoingProposalsSection(1, later);
            var remaining = projector.CaptureOwn(1, "g-prop", "load-prop");
            Assert(rendered.Contains("ProposeCulturalAgreement", StringComparison.Ordinal) &&
                   !rendered.Contains("ProposeAllianceTreaty", StringComparison.Ordinal) &&
                   remaining.Length == 1 && remaining[0].ActionName == "ProposeCulturalAgreement",
                $"Expected resolved AllianceTreaty to be pruned while keeping live CulturalAgreement (remaining={remaining.Length}).");
        });

        run("R19-8: WebDashboard zero-LOH chunked tailing, LRU eviction, observer isolation & strict Bridge C# 7.3 / line-cap hygiene", () =>
        {
            string root = FindRepoRoot();
            string tailers = StripComments(File.ReadAllText(Path.Combine(root, "src", "HumankindArena.WebDashboard", "Telemetry", "RunTailCache.LogTailers.cs")));
            string analytics = StripComments(File.ReadAllText(Path.Combine(root, "src", "HumankindArena.WebDashboard", "Analytics", "RunAnalyticsIndexer.cs")));
            string liveSvc = StripComments(File.ReadAllText(Path.Combine(root, "src", "HumankindArena.WebDashboard", "Telemetry", "LiveTelemetryService.cs")));
            string coreTail = StripComments(File.ReadAllText(Path.Combine(root, "src", "HumankindArena.WebDashboard", "Telemetry", "RunTailCache.Core.cs")));
            string watch = StripComments(File.ReadAllText(Path.Combine(root, "src", "HumankindArena.WebDashboard", "Watch", "WatchLive.cs")));

            Assert(!tailers.Contains("32 * 1024 * 1024", StringComparison.Ordinal) &&
                   tailers.Contains("TailChunkBytes = 65536", StringComparison.Ordinal) &&
                   !analytics.Contains("64 * 1024 * 1024", StringComparison.Ordinal) &&
                   analytics.Contains("AnalyticsTailChunkBytes = 65536", StringComparison.Ordinal),
                "WebDashboard tailers must use 64KB chunked scanning instead of 32MB/64MB single-read LOH buffers.");

            Assert(liveSvc.Contains("AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate", StringComparison.Ordinal) &&
                   liveSvc.Contains("UseProxy = false", StringComparison.Ordinal) &&
                   liveSvc.Contains("AllowAutoRedirect = false", StringComparison.Ordinal) &&
                   liveSvc.Contains("X-Arena-Observer", StringComparison.Ordinal) &&
                   liveSvc.Contains("cacheOnly=true", StringComparison.Ordinal) &&
                   liveSvc.Contains("MaxCachedRuns = 10", StringComparison.Ordinal) &&
                   liveSvc.Contains("TouchRunLru(", StringComparison.Ordinal) &&
                   coreTail.Contains("MaxRetainedTelegrams = 500", StringComparison.Ordinal) &&
                   coreTail.Contains("MaxRetainedFeedbacks = 500", StringComparison.Ordinal),
                "LiveTelemetryService / RunTailCache.Core must configure decompression, observer headers, LRU eviction cap=10, and bounded telegram/feedback retention.");

            Assert(watch.Contains("X-Arena-Observer", StringComparison.Ordinal) &&
                   watch.Contains("cacheOnly=true", StringComparison.Ordinal) &&
                   watch.Contains("sample.Turn-2", StringComparison.Ordinal) &&
                   !watch.Contains("activities.Clear()", StringComparison.Ordinal),
                "WatchLive must send observer headers/cacheOnly, prune turns < sample.Turn-2, and evict single oldest LRU entry.");

            // Strict C# 7.3 / net472 + red-line hygiene across all Round 19 Bridge files
            (string Rel, int Cap, bool AllowEffectMapperAccess)[] bridgeFiles =
            {
                ("src/HumankindLLMBridge/SnapshotSyncHook.cs", 980, false),
                ("src/HumankindLLMBridge/SnapshotSyncHook.SingleSeat.cs", 980, false),
                ("src/HumankindLLMBridge/MainThreadWork.cs", 980, false),
                ("src/HumankindLLMBridge/Plugin.cs", 980, false),
                ("src/HumankindLLMBridge/Extractors/PlayerObservation.cs", 980, false),
                ("src/HumankindLLMBridge/Extractors/StateExtractorCore.cs", 980, false),
                ("src/HumankindLLMBridge/Orders/OrderExecutorCore.cs", 980, false),
                ("src/HumankindLLMBridge/Orders/PreviewLockRetry.cs", 250, false),
                ("src/HumankindLLMBridge/BridgeHttpServer.cs", 975, true),
                ("src/HumankindLLMBridge/BridgeHttpServer.Serialization.cs", 980, false),
                ("src/HumankindLLMBridge/SandboxLegalityAccess.ProjectPopulation.cs", 980, false)
            };

            foreach (var (rel, cap, allowEffectMapperAccess) in bridgeFiles)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing expected Bridge file: {rel}");
                int lineCount = File.ReadAllLines(full).Length;
                Assert(lineCount > 0 && lineCount <= cap, $"{rel} has {lineCount} lines (cap <= {cap}).");

                string code = StripComments(File.ReadAllText(full));
                Assert(!code.Contains("LocalEmpire.", StringComparison.OrdinalIgnoreCase) &&
                       !code.Contains("Sandbox.LocalEmpire", StringComparison.OrdinalIgnoreCase),
                    $"{rel} must never read LocalEmpire.");
                if (allowEffectMapperAccess)
                    Assert(!Regex.IsMatch(code, @"\bEffectMapper\b"), $"{rel} must never reference EffectMapper directly.");
                else
                    Assert(!code.Contains("EffectMapper", StringComparison.Ordinal), $"{rel} must never reference EffectMapper.");

                Assert(!code.Contains("is not null", StringComparison.Ordinal) &&
                       !Regex.IsMatch(code, @"\bnew\(\)") &&
                       !Regex.IsMatch(code, @"\bswitch\s*\{") &&
                       !code.Contains("^1", StringComparison.Ordinal) &&
                       !Regex.IsMatch(code, @"(?m)^\s*namespace\s+[\w.]+\s*;"),
                    $"{rel} must use strict C# 7.3 / net472 syntax.");
            }
        });
    }
}
