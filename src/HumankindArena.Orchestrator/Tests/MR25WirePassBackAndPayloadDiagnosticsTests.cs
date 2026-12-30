using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-25 Beta verification suite:
/// - OpenAiStreamingClient reasoning_content pass-back (ToolCalls.Count > 0 for 1214 &amp; qwen4-max,
///   deliberate DeepSeekTools vs QwenTools asymmetry when ToolCalls.Count == 0, empty-string normalization).
/// - Non-secret UTF-8 requestBytes= diagnostic on HTTP 400/413 only (zero secret/prompt/body logging).
/// - CurrentRulesPanel.EndGameWarnings Q1 note on enabled visible AllEmpireVassalized (MR24 P2-1),
///   suppressed when disabled, unknown, or hidden in the viewer snapshot.
/// - scripts/Build-Arena.ps1 enables --include-dto-sentinels alongside --mode strict (Python AST retired in SR-25).
/// </summary>
public static class MR25WirePassBackAndPayloadDiagnosticsTests
{
    private const string Q1Text =
        "NumberOfConcurentTurnBeforeEnd unused; Q1: TryNotify suppresses approaching alert when aliveCount == 2";

    private sealed class StubHttpHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> _responder;
        private int _calls;

        internal int CallCount => _calls;

        internal StubHttpHandler(Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> responder) =>
            _responder = responder;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            int callIndex = Interlocked.Increment(ref _calls);
            return _responder(request, callIndex, cancellationToken);
        }
    }

    public static void Register(Action<string, Action> run)
    {
        run("MR25-Beta-1: OpenAiStreamingClient preserves reasoning_content on tool turns, documents no-tool asymmetry, and normalizes empty string", () =>
        {
            var tools = new object[] { new { type = "function" } };
            var ds1214 = new LlmEndpointProfile
            {
                BaseUrl = "https://relay.example.invalid/v1",
                Model = "deepseek-v4.1-flash-1214",
                ApiKey = "k-test-never-logged",
                ReasoningEffort = "max",
                MaxOutputTokens = 393216,
                RequireServedModelMatch = true,
                MaxRetries = 1
            };
            var qwen4 = new LlmEndpointProfile
            {
                BaseUrl = "https://relay.example.invalid/v1",
                Model = "qwen4-max",
                ApiKey = "k-test-never-logged",
                ReasoningEffort = "xhigh",
                MaxOutputTokens = 262144,
                ThinkingBudget = 262144,
                RequireServedModelMatch = true,
                MaxRetries = 1
            };
            var plain = new LlmEndpointProfile
            {
                BaseUrl = "https://fixture.invalid/v1",
                Model = "plain-chat",
                ApiKey = "k-test-never-logged",
                ReasoningEffort = string.Empty,
                RequireServedModelMatch = false,
                MaxRetries = 1
            };

            Assert(ds1214.DeepSeekTools() && !ds1214.QwenTools() && ds1214.PreserveToolHistory(),
                "1214 profile flags mismatch.");
            Assert(qwen4.QwenTools() && !qwen4.DeepSeekTools() && qwen4.PreserveToolHistory(),
                "qwen4-max profile flags mismatch.");
            Assert(!plain.PreserveToolHistory() && !plain.DeepSeekTools() && !plain.QwenTools(),
                "plain profile must not enable PreserveToolHistory.");

            // (a) ToolCalls.Count > 0: both 1214 and qwen4-max pass back non-empty and empty-string reasoning_content.
            var toolTurnMsgs = new List<LlmChatMessage>
            {
                new()
                {
                    Role = "assistant",
                    Content = null,
                    ReasoningContent = "tool-thought",
                    ToolCalls = new List<LlmToolCall>
                    {
                        new() { Id = "c1", Name = "view_panel", ArgumentsJson = "{\"tab\":\"rules\"}" }
                    }
                },
                new()
                {
                    Role = "assistant",
                    Content = null,
                    ReasoningContent = string.Empty,
                    ToolCalls = new List<LlmToolCall>
                    {
                        new() { Id = "c2", Name = "end_turn", ArgumentsJson = "{\"summary\":\"done\"}" }
                    }
                }
            };
            foreach (var profile in new[] { ds1214, qwen4 })
            {
                string json = OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profile, toolTurnMsgs, false, tools, "auto", false);
                using var doc = JsonDocument.Parse(json);
                var msgs = doc.RootElement.GetProperty("messages");
                Assert(msgs[0].GetProperty("reasoning_content").GetString() == "tool-thought",
                    $"{profile.Model} must pass back non-empty reasoning_content when ToolCalls.Count > 0.");
                Assert(msgs[1].TryGetProperty("reasoning_content", out var emptyRc) && emptyRc.GetString() == string.Empty,
                    $"{profile.Model} must pass back empty-string reasoning_content when ToolCalls.Count > 0.");
            }

            // (b) ToolCalls.Count == 0 (retry turn with tools active): DeepSeekTools passes back; QwenTools intentionally omits.
            var noToolMsgs = new List<LlmChatMessage>
            {
                new() { Role = "assistant", Content = "forgot tool", ReasoningContent = "retry-thought" },
                new() { Role = "assistant", Content = "forgot again", ReasoningContent = string.Empty }
            };
            string dsNoToolJson = OpenAiStreamingClient.BuildChatCompletionsPayloadJson(ds1214, noToolMsgs, false, tools, "auto", false);
            using (var doc = JsonDocument.Parse(dsNoToolJson))
            {
                var msgs = doc.RootElement.GetProperty("messages");
                Assert(msgs[0].GetProperty("reasoning_content").GetString() == "retry-thought" &&
                       msgs[1].TryGetProperty("reasoning_content", out var rc1) && rc1.GetString() == string.Empty,
                    "DeepSeekTools (1214) must pass back reasoning_content on no-tool assistant turns while tools are active.");
            }
            string qwenNoToolJson = OpenAiStreamingClient.BuildChatCompletionsPayloadJson(qwen4, noToolMsgs, false, tools, "auto", false);
            using (var doc = JsonDocument.Parse(qwenNoToolJson))
            {
                var msgs = doc.RootElement.GetProperty("messages");
                Assert(!msgs[0].TryGetProperty("reasoning_content", out _) &&
                       !msgs[1].TryGetProperty("reasoning_content", out _),
                    "QwenTools (qwen4-max) intentionally omits reasoning_content on no-tool retry turns (documented at OpenAiStreamingClient.cs).");
            }

            // (c) Empty-string normalization on HTTP 200 responses with missing reasoning_content.
            static LlmStreamCallResult RunOk(LlmEndpointProfile profile, string body)
            {
                var handler = new StubHttpHandler((_, _, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json")
                }));
                using var client = new OpenAiStreamingClient(handler);
                return client.CompleteAsync(profile, new List<LlmChatMessage> { new() { Role = "user", Content = "go" } },
                    CancellationToken.None, new object[] { new { type = "function" } }, "auto").GetAwaiter().GetResult();
            }

            static string ToolCallBody(string model) =>
                "{\"model\":\"" + model + "\",\"choices\":[{\"finish_reason\":\"tool_calls\",\"message\":{\"role\":\"assistant\",\"content\":null,\"tool_calls\":[{\"id\":\"t1\",\"type\":\"function\",\"function\":{\"name\":\"view_panel\",\"arguments\":\"{}\"}}]}}]}";
            static string StopBody(string model) =>
                "{\"model\":\"" + model + "\",\"choices\":[{\"finish_reason\":\"stop\",\"message\":{\"role\":\"assistant\",\"content\":\"hi\"}}]}";

            var dsToolRes = RunOk(ds1214, ToolCallBody(ds1214.Model));
            Assert(dsToolRes.Succeeded && dsToolRes.ReasoningContent == string.Empty,
                "1214 empty reasoning_content on tool_calls must normalize to empty string, not null.");
            var qwenToolRes = RunOk(qwen4, ToolCallBody(qwen4.Model));
            Assert(qwenToolRes.Succeeded && qwenToolRes.ReasoningContent == string.Empty,
                "qwen4-max empty reasoning_content on tool_calls must normalize to empty string, not null.");
            var dsStopRes = RunOk(ds1214, StopBody(ds1214.Model));
            Assert(dsStopRes.Succeeded && dsStopRes.ReasoningContent == null,
                "1214 empty reasoning_content on no-tool stop response must normalize to null.");
            var qwenStopRes = RunOk(qwen4, StopBody(qwen4.Model));
            Assert(qwenStopRes.Succeeded && qwenStopRes.ReasoningContent == null,
                "qwen4-max empty reasoning_content on no-tool stop response must normalize to null.");
            var plainToolRes = RunOk(plain, ToolCallBody(plain.Model));
            Assert(plainToolRes.Succeeded && plainToolRes.ReasoningContent == null,
                "Non-PreserveToolHistory profile must keep missing reasoning_content as null even on tool_calls.");
        });

        run("MR25-Beta-2: OpenAiStreamingClient appends non-secret UTF-8 requestBytes= on HTTP 400/413 only", () =>
        {
            const string secretKey = "FAKE_API_KEY_CANARY_NEVER_LOG";
            const string promptCanary = "PROMPT_CANARY_UTF8_你好世界_é";
            const string bodyCanary = "UPSTREAM_BODY_SECRET_CANARY";

            static LlmStreamCallResult RunStatus(HttpStatusCode status, string responseBody, string baseUrl, bool parallel = false)
            {
                var handler = new StubHttpHandler((_, _, _) => Task.FromResult(new HttpResponseMessage(status)
                {
                    Content = new StringContent(responseBody, Encoding.UTF8, "application/json")
                }));
                using var client = new OpenAiStreamingClient(handler);
                var profile = new LlmEndpointProfile
                {
                    BaseUrl = baseUrl,
                    Model = "qwen4-max",
                    ApiKey = secretKey,
                    MaxRetries = 1,
                    ParallelToolCalls = parallel,
                    RequireServedModelMatch = false
                };
                return client.CompleteAsync(
                    profile,
                    new List<LlmChatMessage> { new() { Role = "user", Content = promptCanary } },
                    CancellationToken.None,
                    new object[] { new { type = "function" } },
                    "auto").GetAwaiter().GetResult();
            }

            const string multibyteSample = "é你好";
            int multibyteLen = Encoding.UTF8.GetByteCount(multibyteSample);
            Assert(multibyteLen > multibyteSample.Length &&
                   OpenAiStreamingClient.FormatHttpErrorMessage(400, multibyteSample) == $"HTTP 400 (requestBytes={multibyteLen})" &&
                   OpenAiStreamingClient.FormatHttpErrorMessage(413, multibyteSample) == $"HTTP 413 (requestBytes={multibyteLen})" &&
                   OpenAiStreamingClient.FormatHttpErrorMessage(500, multibyteSample) == "HTTP 500",
                "FormatHttpErrorMessage must count UTF-8 bytes (not UTF-16 chars) on HTTP 400/413 only.");

            foreach (var status in new[] { HttpStatusCode.BadRequest, HttpStatusCode.RequestEntityTooLarge })
            {
                int code = (int)status;
                var res = RunStatus(status, $"{{\"error\":\"{bodyCanary} {secretKey} {promptCanary}\"}}", $"https://mr25-b2-{code}.invalid/v1");
                int expectedBytes = Encoding.UTF8.GetByteCount(res.RequestPayloadJson);
                Assert(expectedBytes > 0, "Request payload byte count must be positive.");
                Assert(!res.Succeeded && res.HttpStatusCode == code, $"Expected failed HTTP {code}.");
                Assert(res.ErrorMessage == $"HTTP {code} (requestBytes={expectedBytes})",
                    $"Expected exact non-secret requestBytes diagnostic for HTTP {code}, got: {res.ErrorMessage}");
                Assert(!res.ErrorMessage.Contains(secretKey, StringComparison.Ordinal) &&
                       !res.ErrorMessage.Contains(promptCanary, StringComparison.Ordinal) &&
                       !res.ErrorMessage.Contains(bodyCanary, StringComparison.Ordinal) &&
                       !res.ErrorMessage.Contains("mr25-b2-", StringComparison.Ordinal),
                    $"HTTP {code} ErrorMessage leaked sensitive text: {res.ErrorMessage}");
            }

            var r500 = RunStatus(HttpStatusCode.InternalServerError, $"{{\"error\":\"{bodyCanary}\"}}", "https://mr25-b2-500.invalid/v1");
            Assert(!r500.Succeeded && r500.ErrorMessage == "HTTP 500" &&
                   !r500.ErrorMessage.Contains("requestBytes=", StringComparison.Ordinal) &&
                   !r500.ErrorMessage.Contains(bodyCanary, StringComparison.Ordinal),
                $"HTTP 500 must stay concise without requestBytes= or body text, got: {r500.ErrorMessage}");

            // When parallel_tool_calls is rejected on attempt 1 and attempt 2 still returns 400,
            // requestBytes= must reflect the rebuilt retry payload without parallel_tool_calls.
            var retryHandler = new StubHttpHandler((_, callIndex, _) =>
            {
                string err = callIndex == 1 ? "{\"error\":\"parallel_tool_calls unsupported\"}" : $"{{\"error\":\"{bodyCanary}\"}}";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent(err, Encoding.UTF8, "application/json")
                });
            });
            using (var client = new OpenAiStreamingClient(retryHandler))
            {
                var profile = new LlmEndpointProfile
                {
                    BaseUrl = "https://mr25-b2-parallel.invalid/v1",
                    Model = "qwen4-max",
                    ApiKey = secretKey,
                    MaxRetries = 1,
                    ParallelToolCalls = true,
                    RequireServedModelMatch = false
                };
                var res = client.CompleteAsync(
                    profile,
                    new List<LlmChatMessage> { new() { Role = "user", Content = promptCanary } },
                    CancellationToken.None,
                    new object[] { new { type = "function" } },
                    "auto").GetAwaiter().GetResult();
                int rebuiltBytes = Encoding.UTF8.GetByteCount(res.RequestPayloadJson);
                Assert(!res.Succeeded && retryHandler.CallCount == 2 &&
                       !res.RequestPayloadJson.Contains("parallel_tool_calls", StringComparison.Ordinal) &&
                       res.ErrorMessage == $"HTTP 400 (requestBytes={rebuiltBytes})" &&
                       !res.ErrorMessage.Contains(bodyCanary, StringComparison.Ordinal),
                    $"Expected rebuilt retry payload byte count after parallel_tool_calls downgrade, got calls={retryHandler.CallCount}, err={res.ErrorMessage}");
            }
        });

        run("MR25-Beta-3: CurrentRulesPanel.EndGameWarnings emits Q1 for enabled visible AllEmpireVassalized and suppresses otherwise", () =>
        {
            static MatchRulesSnapshotDto MakeVassalRules(string typeName, string defName, bool? enabled) => new()
            {
                GameId = "mr25-beta",
                LoadId = "mr25-load",
                ExtractedTurn = 420,
                SandboxFrame = 22,
                DatabaseRevision = 1,
                EndGame = new EndGameRulesDto
                {
                    DefinitionName = "EndGameDefinition_Custom",
                    IsEndless = false,
                    Conditions = new List<EndGameConditionRuleDto>
                    {
                        new() { DefinitionName = defName, TypeName = typeName, IsEnabled = enabled },
                        new() { DefinitionName = "EndGameCondition_EmpireEliminated", TypeName = "EmpireEliminated", IsEnabled = true }
                    }
                }
            };

            static EmpireCompleteHumanView MakeView(bool includeVassal, bool isHidden)
            {
                var view = new EmpireCompleteHumanView
                {
                    Meta = new TurnMetaAndVictoryState
                    {
                        EmpireIndex = 1,
                        Turn = 420,
                        SandboxFrame = 22,
                        GameId = "mr25-beta",
                        LoadId = "mr25-load",
                        BridgeVersion = "0.6.20",
                        IsAlive = true,
                        WorldWidth = 20,
                        WorldHeight = 10,
                        NumberOfMajorEmpires = 2,
                        KnownFameStandings = new List<FameStandingDto>
                        {
                            new() { EmpireIndex = 0, IsSelf = false, IsAlive = true },
                            new() { EmpireIndex = 1, IsSelf = true, IsAlive = true }
                        }
                    },
                    Economy = new EconomyAndResourcesState(),
                    EraAndCulture = new EraAndCultureState(),
                    CultureAndCivics = new CultureAndCivicsState(),
                    Religion = new ReligionCompleteState(),
                    Diplomacy = new DiplomacyCompleteState(),
                    Military = new MilitaryCompleteState(),
                    Map = new MapVisionState(),
                    EventsAndNotifications = new EventsAndNotificationsState(),
                    WondersAndProjects = new WondersAndProjectsState()
                };
                if (includeVassal)
                {
                    view.Meta.EndGame = new EndGameStatusDto
                    {
                        EndGameStatus = "NotEnded",
                        Conditions = new List<EndGameConditionDto>
                        {
                            new()
                            {
                                TypeName = "AllEmpireVassalized",
                                DefinitionName = "EndGameCondition_AllPlayerVassalized",
                                IsEnabled = true,
                                IsHidden = isHidden
                            }
                        }
                    };
                }
                return view;
            }

            // Enabled and visible in viewer snapshot -> Q1 emitted in speed_endgame.
            string visiblePanel = CurrentRulesPanel.Format(
                MakeView(includeVassal: true, isHidden: false),
                MakeVassalRules("AllEmpireVassalized", "EndGameCondition_AllPlayerVassalized", enabled: true),
                null,
                "speed_endgame");
            Assert(visiblePanel.Contains(Q1Text, StringComparison.Ordinal),
                $"speed_endgame must emit Q1 for enabled visible AllEmpireVassalized:\n{visiblePanel}");

            // Alias AllPlayerVassalized with no viewer EndGame entry (offline rules-only snapshot) -> Q1 emitted.
            string aliasPanel = CurrentRulesPanel.Format(
                MakeView(includeVassal: false, isHidden: false),
                MakeVassalRules("AllPlayerVassalized", "EndGameCondition_AllPlayerVassalized", enabled: true),
                null,
                "speed_endgame");
            Assert(aliasPanel.Contains(Q1Text, StringComparison.Ordinal),
                $"speed_endgame must emit Q1 for enabled AllPlayerVassalized rules entry:\n{aliasPanel}");

            // Disabled / unknown / hidden in viewer snapshot -> Q1 suppressed.
            string disabledPanel = CurrentRulesPanel.Format(
                MakeView(includeVassal: true, isHidden: false),
                MakeVassalRules("AllEmpireVassalized", "EndGameCondition_AllPlayerVassalized", enabled: false),
                null,
                "speed_endgame");
            Assert(!disabledPanel.Contains("Q1:", StringComparison.Ordinal),
                $"Disabled AllEmpireVassalized must not emit Q1:\n{disabledPanel}");

            string unknownPanel = CurrentRulesPanel.Format(
                MakeView(includeVassal: true, isHidden: false),
                MakeVassalRules("AllEmpireVassalized", "EndGameCondition_AllPlayerVassalized", enabled: null),
                null,
                "speed_endgame");
            Assert(!unknownPanel.Contains("Q1:", StringComparison.Ordinal),
                $"Unknown-activation AllEmpireVassalized must not emit Q1:\n{unknownPanel}");

            string hiddenPanel = CurrentRulesPanel.Format(
                MakeView(includeVassal: true, isHidden: true),
                MakeVassalRules("AllEmpireVassalized", "EndGameCondition_AllPlayerVassalized", enabled: true),
                null,
                "speed_endgame");
            Assert(!hiddenPanel.Contains("Q1:", StringComparison.Ordinal) &&
                   !hiddenPanel.Contains("NumberOfConcurentTurnBeforeEnd", StringComparison.Ordinal),
                $"Hidden AllEmpireVassalized on viewer snapshot must suppress Q1:\n{hiddenPanel}");

            // Unrelated condition never emits Q1.
            var elimOnlyRules = new MatchRulesSnapshotDto
            {
                GameId = "mr25-beta",
                LoadId = "mr25-load",
                ExtractedTurn = 420,
                SandboxFrame = 22,
                DatabaseRevision = 1,
                EndGame = new EndGameRulesDto
                {
                    DefinitionName = "EndGameDefinition_Custom",
                    IsEndless = false,
                    Conditions = new List<EndGameConditionRuleDto>
                    {
                        new() { DefinitionName = "EndGameCondition_EmpireEliminated", TypeName = "EmpireEliminated", IsEnabled = true }
                    }
                }
            };
            string elimOnlyPanel = CurrentRulesPanel.Format(
                MakeView(includeVassal: false, isHidden: false),
                elimOnlyRules,
                null,
                "speed_endgame");
            Assert(!elimOnlyPanel.Contains("Q1:", StringComparison.Ordinal) &&
                   !elimOnlyPanel.Contains("NumberOfConcurentTurnBeforeEnd", StringComparison.Ordinal),
                $"Unexpected Q1 warning on EmpireEliminated-only rules:\n{elimOnlyPanel}");
        });

        run("MR25-Beta-4: scripts/Build-Arena.ps1 enforces --include-dto-sentinels in strict fallback audit gate", () =>
        {
            string repo = FindRepoRoot();
            string scriptPath = Path.Combine(repo, "scripts", "Build-Arena.ps1");
            byte[] bytes = File.ReadAllBytes(scriptPath);
            Assert(!bytes.Contains((byte)'\r'), "scripts/Build-Arena.ps1 must preserve pure LF endings.");
            string[] lines = File.ReadAllLines(scriptPath);
            bool foundGateLine = false;
            foreach (string line in lines)
            {
                if (line.Contains("--mode strict", StringComparison.Ordinal) &&
                    !line.Contains("--include-python", StringComparison.Ordinal) &&
                    line.Contains("--include-dto-sentinels", StringComparison.Ordinal))
                {
                    foundGateLine = true;
                    break;
                }
            }
            Assert(foundGateLine,
                "scripts/Build-Arena.ps1 must pass '--mode strict --include-dto-sentinels' without '--include-python' on the fallback-audit gate line.");
        });
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "scripts", "Build-Arena.ps1")))
                return dir.FullName;
            dir = dir.Parent;
        }
        return Directory.GetCurrentDirectory();
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
