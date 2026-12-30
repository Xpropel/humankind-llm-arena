using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-29 Beta verification suite (MR28-P2-1 &amp; MR28-P2-2):
/// - MR28-P2-1: Valid/Valid OrderEmpireReady acceptance logs accurate awaiting wording
///   (never misleading "Unverified") while keeping barrier wait-without-resubmit safety;
///   genuinely missing/unverified/timeout receipts still log "Unverified".
/// - MR28-P2-2: LlmCallAuditRecord.WireMatches computes strictly from transport/wire fields
///   (never hardcoded true) and round-trips cleanly onto llm_calls.jsonl for Audit-4SeatMatchRun.py.
/// </summary>
public static class MR29BarrierLogAndWireAuditTests
{
    private const string ModelDeepSeek = "deepseek-v4.1-flash-1214";
    private const string ModelOther = "other-model-alias";
    private const string PlaceholderKey = "test-only-placeholder";

    private static readonly string[] BetaTouchedRelativePaths =
    {
        "src/HumankindArena.Orchestrator/ArenaMatchRunner.Readiness.cs",
        "src/HumankindArena.Orchestrator/LlmCallAuditRecord.cs",
        "src/HumankindArena.Orchestrator/OpenAiStreamingClient.cs",
        "src/HumankindArena.Orchestrator/MatchTelemetryRecorder.cs",
        "src/HumankindArena.Orchestrator/MatchTelemetryRecorder.Result.cs",
        "src/HumankindArena.Orchestrator/Tests/MR29BarrierLogAndWireAuditTests.cs"
    };

    private static readonly string[] StrictZeroNullCoalescePaths =
    {
        "src/HumankindArena.Orchestrator/ArenaMatchRunner.Readiness.cs",
        "src/HumankindArena.Orchestrator/LlmCallAuditRecord.cs",
        "src/HumankindArena.Orchestrator/OpenAiStreamingClient.cs",
        "src/HumankindArena.Orchestrator/MatchTelemetryRecorder.Result.cs",
        "src/HumankindArena.Orchestrator/Tests/MR29BarrierLogAndWireAuditTests.cs"
    };

    public static void Register(Action<string, Action> run)
    {
        run("MR29-Beta-1: Valid OrderEmpireReady emits accurate awaiting log while unverified/missing receipts remain Unverified", () =>
        {
            var validReady = new GameActionResultDto
            {
                ActionId = "end-t356-e0",
                ActionType = "end_turn",
                Succeeded = true,
                OutcomeKind = OrderOutcomeKind.PendingOrUnverified,
                IsTimeout = false,
                OrderType = "OrderEmpireReady",
                OrderResponse = "Valid",
                PostOrderResponse = "Valid",
                PostOrderResponseValue = 0
            };

            Assert(ArenaMatchRunner.UnverifiedEndTurn(validReady),
                "Valid/Valid Bridge ready receipt keeps PendingOrUnverified wait-without-resubmit flow intact.");
            Assert(ArenaMatchRunner.IsAcceptedValidReady(validReady, empireMarkedReady: true),
                "Valid/Valid OrderEmpireReady with EmpireMarkedReady=true must be classified as accepted valid ready.");
            string okMsg = ArenaMatchRunner.FormatEndTurnWaitMessage(356, 0, validReady, empireMarkedReady: true);
            Assert(okMsg.Contains("[End T356 E0]", StringComparison.Ordinal) &&
                   okMsg.Contains("accepted (Valid); awaiting", StringComparison.Ordinal) &&
                   !okMsg.Contains("Unverified", StringComparison.OrdinalIgnoreCase),
                $"Valid ready log must describe acceptance without misleading 'Unverified': '{okMsg}'.");

            var negativeCases = new (string Label, GameActionResultDto Row, bool MarkedReady)[]
            {
                ("EmpireMarkedReady=false", CloneResult(validReady), false),
                ("IsTimeout=true", With(validReady, r => r.IsTimeout = true), true),
                ("PostOrderResponse=null", With(validReady, r => r.PostOrderResponse = null), true),
                ("PostOrderResponse=Invalid", With(validReady, r => r.PostOrderResponse = "Invalid"), true),
                ("OrderResponse=Timeout", With(validReady, r => r.OrderResponse = "Timeout"), true),
                ("OrderResponse=BarrierReleased", With(validReady, r => r.OrderResponse = "BarrierReleased"), true),
                ("OrderResponse=PendingUnverified", With(validReady, r => r.OrderResponse = "PendingUnverified"), true),
                ("OrderResponse=empty", With(validReady, r => r.OrderResponse = string.Empty), true),
                ("Succeeded=false", With(validReady, r => r.Succeeded = false), true),
                ("OrderType mismatch", With(validReady, r => r.OrderType = "OrderMoveArmy"), true),
                ("ActionType mismatch", With(validReady, r => r.ActionType = "move_army"), true)
            };

            foreach (var (label, row, markedReady) in negativeCases)
            {
                Assert(!ArenaMatchRunner.IsAcceptedValidReady(row, markedReady),
                    $"Case '{label}' must not be classified as accepted valid ready.");
                string msg = ArenaMatchRunner.FormatEndTurnWaitMessage(356, 1, row, markedReady);
                Assert(msg.Contains("Unverified", StringComparison.Ordinal) &&
                       msg.Contains("Waiting for the engine without resubmitting.", StringComparison.Ordinal),
                    $"Case '{label}' must retain 'Unverified' wait log wording: '{msg}'.");
            }

            // End-to-end SubmitPlayerEndsAsync check with in-memory Bridge stub.
            var tempRoot = Directory.CreateTempSubdirectory("mr29-beta1-");
            try
            {
                var config = new ArenaMatchConfig
                {
                    RunsOutputDirectory = tempRoot.FullName,
                    RequireModelDecisions = false,
                    EnableTacticalBattles = true,
                    RequireManualBattles = false
                };
                var recorder = new MatchTelemetryRecorder(config);
                var stub = new ReadinessLogStub();
                using var bridge = new BridgeApiClient(new HttpClient(stub) { BaseAddress = new Uri("http://mr29.invalid/") });
                using var llm = new OpenAiStreamingClient();
                var runner = new ArenaMatchRunner(config, bridge, llm, new ManualRepository());
                var overview = new GameOverviewDto
                {
                    GameId = "g-mr29",
                    LoadId = "l-mr29",
                    Turn = 356,
                    IsInGame = true,
                    NumberOfMajorEmpires = 2,
                    MajorEmpires =
                    [
                        new EmpireSummaryDto { EmpireIndex = 0, IsAlive = true },
                        new EmpireSummaryDto { EmpireIndex = 1, IsAlive = true }
                    ]
                };
                SaveDecision(recorder.RunDirectory, 0, "end-356-e0");
                SaveDecision(recorder.RunDirectory, 1, "end-356-e1");

                var originalOut = Console.Out;
                using var sw = new StringWriter();
                try
                {
                    Console.SetOut(sw);
                    runner.SubmitPlayerEndsAsync(overview, [0, 1], recorder, CancellationToken.None).GetAwaiter().GetResult();
                }
                finally
                {
                    Console.SetOut(originalOut);
                }

                string stdout = sw.ToString();
                string seat0Line = stdout.Split('\n').FirstOrDefault(l => l.Contains("[End T356 E0]", StringComparison.Ordinal)) ?? string.Empty;
                string seat1Line = stdout.Split('\n').FirstOrDefault(l => l.Contains("[End T356 E1]", StringComparison.Ordinal)) ?? string.Empty;

                Assert(stub.Seat0Posts == 1 && stub.Seat1Posts == 1,
                    $"Expected exactly 1 POST per seat (no resubmit), got seat0={stub.Seat0Posts}, seat1={stub.Seat1Posts}.");
                Assert(seat0Line.Contains("accepted (Valid); awaiting", StringComparison.Ordinal) &&
                       !seat0Line.Contains("Unverified", StringComparison.OrdinalIgnoreCase),
                    $"Expected accurate accepted log for seat 0, got '{seat0Line}'.");
                Assert(seat1Line.Contains("Unverified. Waiting for the engine without resubmitting.", StringComparison.Ordinal),
                    $"Expected Unverified log for timed-out seat 1, got '{seat1Line}'.");
            }
            finally
            {
                tempRoot.Delete(true);
            }
        });

        run("MR29-Beta-2: WireMatches computes strictly from wire contract (never hardcoded true)", () =>
        {
            var profile = MakeProfile("https://mr29-ok.invalid/v1", ModelDeepSeek, requireServedModelMatch: true);
            var messages = new List<LlmChatMessage> { new() { Role = "user", Content = "Take turn." } };
            object[] tools = { new { type = "function", function = new { name = "end_turn" } } };

            using (var okClient = new OpenAiStreamingClient(new MockLlmHandler(_ => JsonReply(ModelDeepSeek))))
            {
                var okRes = okClient.CompleteAsync(profile, messages, CancellationToken.None, tools, "auto").GetAwaiter().GetResult();
                Assert(okRes.Succeeded && okRes.HttpStatusCode == 200, "Mock OK call must succeed.");
                Assert(okRes.WireMatches == true, "Matching non-stream JSON response must set WireMatches=true.");
                Assert(MatchTelemetryRecorder.ComputeAuditWireMatches(okRes, profile) == true,
                    "ComputeAuditWireMatches must return true for matching transport result.");

                // Direct negative mutations on the valid call result.
                var streamTrue = CloneCallResult(okRes);
                streamTrue.StreamRequested = true;
                Assert(!OpenAiStreamingClient.ComputeWireMatches(profile, messages, tools, "auto", streamTrue),
                    "ComputeWireMatches must reject StreamRequested=true.");
                Assert(MatchTelemetryRecorder.ComputeAuditWireMatches(streamTrue, profile) == false,
                    "ComputeAuditWireMatches must reject StreamRequested=true.");

                var streamNull = CloneCallResult(okRes);
                streamNull.StreamRequested = null;
                Assert(!OpenAiStreamingClient.ComputeWireMatches(profile, messages, tools, "auto", streamNull),
                    "ComputeWireMatches must reject StreamRequested=null.");
                Assert(MatchTelemetryRecorder.ComputeAuditWireMatches(streamNull, profile) == false,
                    "ComputeAuditWireMatches must reject StreamRequested=null.");

                var sseNonZero = CloneCallResult(okRes);
                sseNonZero.SseChunkCount = 2;
                Assert(!OpenAiStreamingClient.ComputeWireMatches(profile, messages, tools, "auto", sseNonZero),
                    "ComputeWireMatches must reject SseChunkCount>0.");
                Assert(MatchTelemetryRecorder.ComputeAuditWireMatches(sseNonZero, profile) == false,
                    "ComputeAuditWireMatches must reject SseChunkCount>0.");

                var modelMismatch = CloneCallResult(okRes);
                modelMismatch.ServedModel = ModelOther;
                Assert(!OpenAiStreamingClient.ComputeWireMatches(profile, messages, tools, "auto", modelMismatch),
                    "ComputeWireMatches must reject ServedModel != RequestedModel when RequireServedModelMatch=true.");
                Assert(MatchTelemetryRecorder.ComputeAuditWireMatches(modelMismatch, profile) == false,
                    "ComputeAuditWireMatches must reject ServedModel != RequestedModel when RequireServedModelMatch=true.");

                var blankServed = CloneCallResult(okRes);
                blankServed.ServedModel = string.Empty;
                Assert(!OpenAiStreamingClient.ComputeWireMatches(profile, messages, tools, "auto", blankServed),
                    "ComputeWireMatches must reject blank ServedModel when RequireServedModelMatch=true.");
                Assert(MatchTelemetryRecorder.ComputeAuditWireMatches(blankServed, profile) == false,
                    "ComputeAuditWireMatches must reject blank ServedModel when RequireServedModelMatch=true.");

                var tamperedPayload = CloneCallResult(okRes);
                tamperedPayload.RequestPayloadJson += " ";
                Assert(!OpenAiStreamingClient.ComputeWireMatches(profile, messages, tools, "auto", tamperedPayload),
                    "ComputeWireMatches must reject altered RequestPayloadJson.");

                var effortMismatch = CloneCallResult(okRes);
                effortMismatch.ReasoningEffort = "low";
                Assert(!OpenAiStreamingClient.ComputeWireMatches(profile, messages, tools, "auto", effortMismatch),
                    "ComputeWireMatches must reject ReasoningEffort mismatch.");
                Assert(MatchTelemetryRecorder.ComputeAuditWireMatches(effortMismatch, profile) == false,
                    "ComputeAuditWireMatches must reject ReasoningEffort mismatch.");

                var maxTokMismatch = CloneCallResult(okRes);
                maxTokMismatch.MaxOutputTokens = 1024;
                Assert(!OpenAiStreamingClient.ComputeWireMatches(profile, messages, tools, "auto", maxTokMismatch),
                    "ComputeWireMatches must reject MaxOutputTokens mismatch.");
                Assert(MatchTelemetryRecorder.ComputeAuditWireMatches(maxTokMismatch, profile) == false,
                    "ComputeAuditWireMatches must reject MaxOutputTokens mismatch.");

                // Explicit null WireMatches (transport bypassed) must remain null, never hardcoded true.
                var unverifiedPayload = CloneCallResult(okRes);
                unverifiedPayload.WireMatches = null;
                Assert(MatchTelemetryRecorder.ComputeAuditWireMatches(unverifiedPayload, profile) == null,
                    "ComputeAuditWireMatches must return null when transport did not verify payload bytes.");

                // Explicit RequireServedModelMatch=false matches PlayerTrial semantics.
                var relaxedProfile = MakeProfile("https://mr29-relaxed.invalid/v1", ModelDeepSeek, requireServedModelMatch: false);
                Assert(OpenAiStreamingClient.ComputeWireMatches(relaxedProfile, messages, tools, "auto", modelMismatch),
                    "Explicit RequireServedModelMatch=false must allow differing ServedModel in ComputeWireMatches.");
                Assert(MatchTelemetryRecorder.ComputeAuditWireMatches(modelMismatch, relaxedProfile) == true,
                    "Explicit RequireServedModelMatch=false must pass through verified WireMatches.");
            }

            // Served-model mismatch over HTTP sets WireMatches=false.
            using (var mismatchClient = new OpenAiStreamingClient(new MockLlmHandler(_ => JsonReply(ModelOther))))
            {
                var mismatchRes = mismatchClient.CompleteAsync(profile, messages, CancellationToken.None, tools, "auto").GetAwaiter().GetResult();
                Assert(!mismatchRes.Succeeded && mismatchRes.WireMatches == false,
                    "HTTP served-model mismatch must fail and set WireMatches=false.");
            }

            // SSE response rejected even when RequireServedModelMatch=false sets WireMatches=false.
            var sseProfile = MakeProfile("https://mr29-sse.invalid/v1", ModelDeepSeek, requireServedModelMatch: false);
            using (var sseClient = new OpenAiStreamingClient(new MockLlmHandler(_ =>
            {
                var resp = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("data: {}\n\n", Encoding.UTF8, "text/event-stream")
                };
                resp.Content.Headers.ContentType = new MediaTypeHeaderValue("text/event-stream");
                return resp;
            })))
            {
                var sseRes = sseClient.CompleteAsync(sseProfile, messages, CancellationToken.None, tools, "auto").GetAwaiter().GetResult();
                Assert(!sseRes.Succeeded && sseRes.WireMatches == false,
                    "Streaming text/event-stream response must set WireMatches=false even when RequireServedModelMatch=false.");
                Assert(MatchTelemetryRecorder.ComputeAuditWireMatches(sseRes, sseProfile) == false,
                    "ComputeAuditWireMatches must return false on ReasonStreamingResponseRejected.");
            }

            // parallel_tool_calls downgrade (400 -> retry without parallel_tool_calls) still matches wire contract.
            int downgradeAttempts = 0;
            var downgradeProfile = MakeProfile($"https://mr29-downgrade-{Guid.NewGuid():N}.invalid/v1", ModelDeepSeek, requireServedModelMatch: true);
            using (var downgradeClient = new OpenAiStreamingClient(new MockLlmHandler(_ =>
            {
                downgradeAttempts++;
                if (downgradeAttempts == 1)
                {
                    return new HttpResponseMessage(HttpStatusCode.BadRequest)
                    {
                        Content = new StringContent("{\"error\":\"parallel_tool_calls unsupported\"}", Encoding.UTF8, "application/json")
                    };
                }
                return JsonReply(ModelDeepSeek);
            })))
            {
                var downgradedRes = downgradeClient.CompleteAsync(downgradeProfile, messages, CancellationToken.None, tools, "auto").GetAwaiter().GetResult();
                Assert(downgradeAttempts == 2 && downgradedRes.Succeeded && downgradedRes.WireMatches == true,
                    "Downgraded parallel_tool_calls=false retry must still report WireMatches=true.");
            }
        });

        run("MR29-Beta-3: WireMatches serializes cleanly to llm_calls.jsonl (UTF-8 no BOM, Audit-4SeatMatchRun.py compatible)", () =>
        {
            var tempRoot = Directory.CreateTempSubdirectory("mr29-beta3-");
            try
            {
                var profile = MakeProfile("https://mr29-jsonl.invalid/v1", ModelDeepSeek, requireServedModelMatch: true);
                var cfg = new ArenaMatchConfig
                {
                    RunName = "mr29_wire_jsonl",
                    RunsOutputDirectory = tempRoot.FullName,
                    EmpireCount = 4,
                    DefaultModelProfile = profile
                };
                var recorder = new MatchTelemetryRecorder(cfg);
                var messages = new List<LlmChatMessage> { new() { Role = "user", Content = "Status?" } };
                object[] tools = { new { type = "function", function = new { name = "end_turn" } } };

                LlmStreamCallResult okRes;
                using (var client = new OpenAiStreamingClient(new MockLlmHandler(_ => JsonReply(ModelDeepSeek))))
                {
                    okRes = client.CompleteAsync(profile, messages, CancellationToken.None, tools, "auto").GetAwaiter().GetResult();
                }

                var badRes = CloneCallResult(okRes);
                badRes.ServedModel = ModelOther;

                var nullRes = CloneCallResult(okRes);
                nullRes.WireMatches = null;

                recorder.RecordLlmCall(356, 1, 1, 0, "India", "Indians", 5, "sys", "usr", okRes, new ParsedTurnDecision { ParseSucceeded = true }, round: 1, subPhaseIndex: 1, phaseKind: ActionAuditPhaseKind.Interactive);
                recorder.RecordLlmCall(356, 1, 2, 0, "India", "Indians", 5, "sys", "usr", badRes, new ParsedTurnDecision { ParseSucceeded = true }, round: 2, subPhaseIndex: 1, phaseKind: ActionAuditPhaseKind.Interactive);
                recorder.RecordLlmCall(356, 1, 3, 0, "India", "Indians", 5, "sys", "usr", nullRes, new ParsedTurnDecision { ParseSucceeded = true }, round: 3, subPhaseIndex: 1, phaseKind: ActionAuditPhaseKind.Interactive);

                string jsonlPath = Path.Combine(recorder.RunDirectory, "llm_calls.jsonl");
                byte[] rawBytes = File.ReadAllBytes(jsonlPath);
                bool hasBom = rawBytes.Length >= 3 && rawBytes[0] == 0xEF && rawBytes[1] == 0xBB && rawBytes[2] == 0xBF;
                Assert(!hasBom, "llm_calls.jsonl must remain UTF-8 without BOM.");

                string[] lines = File.ReadAllLines(jsonlPath);
                Assert(lines.Length == 3, $"Expected 3 llm_calls.jsonl rows, got {lines.Length}.");

                JsonValueKind[] expectedKinds = [JsonValueKind.True, JsonValueKind.False, JsonValueKind.Null];
                bool?[] expectedValues = [true, false, null];

                for (int i = 0; i < 3; i++)
                {
                    using var doc = JsonDocument.Parse(lines[i]);
                    var root = doc.RootElement;
                    Assert(root.TryGetProperty("WireMatches", out var wireProp),
                        $"Row {i + 1} must emit explicit PascalCase 'WireMatches' property for Audit-4SeatMatchRun.py.");
                    Assert(wireProp.ValueKind == expectedKinds[i],
                        $"Row {i + 1} expected WireMatches ValueKind={expectedKinds[i]}, got {wireProp.ValueKind}.");
                    Assert(root.TryGetProperty("StreamRequested", out var sr) && sr.ValueKind == JsonValueKind.False,
                        $"Row {i + 1} must emit StreamRequested=false.");
                    Assert(root.TryGetProperty("SseChunkCount", out var sc) && sc.GetInt32() == 0,
                        $"Row {i + 1} must emit SseChunkCount=0.");

                    var roundTripped = JsonSerializer.Deserialize<LlmCallAuditRecord>(lines[i]);
                    Assert(roundTripped != null && roundTripped.WireMatches == expectedValues[i],
                        $"Row {i + 1} round-tripped WireMatches expected {expectedValues[i]?.ToString() ?? "null"}, got {roundTripped?.WireMatches?.ToString() ?? "null"}.");
                }
            }
            finally
            {
                tempRoot.Delete(true);
            }
        });

        run("MR29-Beta-4: Beta-touched files satisfy line caps, pure LF, no BOM, balanced braces, and hygiene rules", () =>
        {
            string root = FindRepoRoot();
            var nullCoalesceZero = new Regex(@"\?\?\s*" + "0" + @"\b");
            var nullCoalesceMinusOne = new Regex(@"\?\?\s*-" + "1" + @"\b");
            var emptyCatch = new Regex(@"\b" + "catch" + @"\b(?:\s*\([^)]*\))?(?:\s+when\s*\([^)]*\))?\s*\{\s*\}");
            var catchToken = new Regex(@"\b" + "catch" + @"\b");

            foreach (string rel in BetaTouchedRelativePaths)
            {
                string fullPath = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(fullPath), $"Missing Beta-touched file: {fullPath}");
                byte[] bytes = File.ReadAllBytes(fullPath);
                bool hasBom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
                Assert(!hasBom, $"{rel} must not contain a UTF-8 BOM.");
                string text = File.ReadAllText(fullPath);
                Assert(!text.Contains('\r'), $"{rel} must use pure LF line endings.");
                int lineCount = File.ReadAllLines(fullPath).Length;
                int cap = rel.EndsWith("MatchTelemetryRecorder.cs", StringComparison.Ordinal) ? 955 : 960;
                Assert(lineCount <= cap, $"{rel} exceeds {cap} lines ({lineCount}).");
                Assert(CheckBraceBalance(text) == 0, $"{rel} has unbalanced braces.");
                Assert(!nullCoalesceMinusOne.IsMatch(text), $"{rel} must not contain null-coalescing-to-minus-one.");
                Assert(!emptyCatch.IsMatch(text), $"{rel} must not contain empty/silent catch handlers.");
            }

            foreach (string rel in StrictZeroNullCoalescePaths)
            {
                string text = File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!nullCoalesceZero.IsMatch(text), $"{rel} must not contain null-coalescing-to-zero.");
            }

            string telemetryText = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Orchestrator", "MatchTelemetryRecorder.cs"));
            var zeroMatches = nullCoalesceZero.Matches(telemetryText);
            Assert(zeroMatches.Count == 2 &&
                   telemetryText.Contains("ReasoningChars = callResult.ReasoningContent?.Length ??" + " 0,", StringComparison.Ordinal) &&
                   telemetryText.Contains("ResponseChars = callResult.Content?.Length ??" + " 0,", StringComparison.Ordinal),
                $"MatchTelemetryRecorder.cs must keep only its 2 pre-existing ?.Length character-count expressions (found {zeroMatches.Count}).");

            string resultText = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Orchestrator", "MatchTelemetryRecorder.Result.cs"));
            Assert(!catchToken.IsMatch(resultText), "MatchTelemetryRecorder.Result.cs must remain catch-free.");
        });
    }

    private sealed class ReadinessLogStub : HttpMessageHandler
    {
        internal int Seat0Posts;
        internal int Seat1Posts;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            static HttpResponseMessage Reply(object value) =>
                new() { Content = new StringContent(JsonSerializer.Serialize(value)) };

            string path = request.RequestUri!.AbsolutePath;
            if (path == "/api/v1/turn-barrier/status")
            {
                return Reply(new TurnBarrierStatusDto
                {
                    Turn = 356,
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
                });
            }

            if (path == "/api/v1/game/overview")
            {
                return Reply(new GameOverviewDto
                {
                    GameId = "g-mr29",
                    LoadId = "l-mr29",
                    Turn = 356,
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
            var req = JsonSerializer.Deserialize<GameActionBatchRequest>(await request.Content!.ReadAsStringAsync(ct))!;
            var cmd = req.Commands.Single();

            if (seat == 0)
            {
                Seat0Posts++;
                return Reply(new GameActionBatchResponse
                {
                    EmpireIndex = 0,
                    Turn = 356,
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
                            OutcomeKind = OrderOutcomeKind.PendingOrUnverified,
                            IsTimeout = false,
                            OrderType = "OrderEmpireReady",
                            OrderResponse = "Valid",
                            PostOrderResponse = "Valid",
                            PostOrderResponseValue = 0
                        }
                    ]
                });
            }

            Seat1Posts++;
            return Reply(new GameActionBatchResponse
            {
                EmpireIndex = 1,
                Turn = 356,
                TotalCommands = 1,
                FailedCount = 1,
                EmpireMarkedReady = false,
                Results =
                [
                    new GameActionResultDto
                    {
                        ActionId = cmd.ActionId,
                        ActionType = cmd.ActionType,
                        Succeeded = false,
                        OutcomeKind = OrderOutcomeKind.PendingOrUnverified,
                        IsTimeout = true,
                        OrderType = "OrderEmpireReady",
                        OrderResponse = "Timeout"
                    }
                ]
            });
        }
    }

    private sealed class MockLlmHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;
        internal MockLlmHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) => _responder = responder;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(_responder(request));
    }

    private static HttpResponseMessage JsonReply(string servedModel)
    {
        string body = JsonSerializer.Serialize(new
        {
            id = "req-mr29-1",
            model = servedModel,
            choices = new[]
            {
                new
                {
                    index = 0,
                    finish_reason = "tool_calls",
                    message = new
                    {
                        role = "assistant",
                        content = string.Empty,
                        tool_calls = new[]
                        {
                            new
                            {
                                id = "call-1",
                                type = "function",
                                function = new { name = "end_turn", arguments = "{\"summary\":\"done\"}" }
                            }
                        }
                    }
                }
            },
            usage = new { prompt_tokens = 100, completion_tokens = 20, total_tokens = 120 }
        });
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
    }

    private static LlmEndpointProfile MakeProfile(string baseUrl, string model, bool requireServedModelMatch) => new()
    {
        ProviderName = "MR29Mock",
        BaseUrl = baseUrl,
        ApiKey = PlaceholderKey,
        Model = model,
        ReasoningEffort = "max",
        MaxOutputTokens = 262144,
        Stream = false,
        ParallelToolCalls = true,
        RequestTimeoutSeconds = 120,
        MaxRetries = 2,
        RequireServedModelMatch = requireServedModelMatch
    };

    private static void SaveDecision(string runDir, int seat, string callId) =>
        ArenaMatchRunner.EndTurnDecision.Save(
            runDir,
            new TurnMetaAndVictoryState { GameId = "g-mr29", LoadId = "l-mr29", Turn = 356, EmpireIndex = seat },
            new EmpireTurnSessionResult { EmpireIndex = seat, CalledEndTurnCleanly = true, EndTurnCallId = callId });

    private static GameActionResultDto CloneResult(GameActionResultDto src) => new()
    {
        ActionId = src.ActionId,
        ActionType = src.ActionType,
        Succeeded = src.Succeeded,
        OutcomeKind = src.OutcomeKind,
        IsTimeout = src.IsTimeout,
        OrderType = src.OrderType,
        OrderResponse = src.OrderResponse,
        PostOrderResponse = src.PostOrderResponse,
        PostOrderResponseValue = src.PostOrderResponseValue
    };

    private static GameActionResultDto With(GameActionResultDto src, Action<GameActionResultDto> mutate)
    {
        var copy = CloneResult(src);
        mutate(copy);
        return copy;
    }

    private static LlmStreamCallResult CloneCallResult(LlmStreamCallResult src) => new()
    {
        Succeeded = src.Succeeded,
        HttpStatusCode = src.HttpStatusCode,
        ErrorMessage = src.ErrorMessage,
        RequestPayloadJson = src.RequestPayloadJson,
        RawResponseJson = src.RawResponseJson,
        RequestId = src.RequestId,
        RequestedModel = src.RequestedModel,
        ServedModel = src.ServedModel,
        ReasoningEffort = src.ReasoningEffort,
        MaxOutputTokens = src.MaxOutputTokens,
        FinishReason = src.FinishReason,
        StreamRequested = src.StreamRequested,
        WireMatches = src.WireMatches,
        SseChunkCount = src.SseChunkCount,
        PromptTokens = src.PromptTokens,
        CompletionTokens = src.CompletionTokens,
        TotalTokens = src.TotalTokens,
        UsageReported = src.UsageReported,
        Attempts = src.Attempts,
        TotalElapsedMs = src.TotalElapsedMs
    };

    private static int CheckBraceBalance(string text)
    {
        int depth = 0;
        bool inLineComment = false, inBlockComment = false, inString = false, inVerbatim = false, inChar = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            char next = i + 1 < text.Length ? text[i + 1] : '\0';
            if (inLineComment) { if (c == '\n') inLineComment = false; continue; }
            if (inBlockComment) { if (c == '*' && next == '/') { inBlockComment = false; i++; } continue; }
            if (inVerbatim)
            {
                if (c == '"' && next == '"') { i++; continue; }
                if (c == '"') inVerbatim = false;
                continue;
            }
            if (inString)
            {
                if (c == '\\') { i++; continue; }
                if (c == '"') inString = false;
                continue;
            }
            if (inChar)
            {
                if (c == '\\') { i++; continue; }
                if (c == '\'') inChar = false;
                continue;
            }
            if (c == '/' && next == '/') { inLineComment = true; i++; continue; }
            if (c == '/' && next == '*') { inBlockComment = true; i++; continue; }
            if (c == '@' && next == '"') { inVerbatim = true; i++; continue; }
            if (c == '$' && next == '@' && i + 2 < text.Length && text[i + 2] == '"') { inVerbatim = true; i += 2; continue; }
            if (c == '@' && next == '$' && i + 2 < text.Length && text[i + 2] == '"') { inVerbatim = true; i += 2; continue; }
            if (c == '"') { inString = true; continue; }
            if (c == '\'') { inChar = true; continue; }
            if (c == '{') depth++;
            else if (c == '}') depth--;
        }
        return depth;
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from " + AppContext.BaseDirectory);
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("MR29-Beta assertion failed: " + message);
    }
}
