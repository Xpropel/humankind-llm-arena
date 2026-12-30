using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-28 Beta contract suite:
/// - Both docs/mr28_scenarios/*.json specs (ScenarioPlan.Read + Validate, Turns == 2,
///   all 4 seats [0,1,2,3], unique TimeoutSeconds [20700, 21000] and SHA-256 across mr08..mr28).
/// - scripts/profiles/xs-dual-1214-qwen4.example.json dual-model binding, wire payload flags,
///   retry/timeout/served-model-match invariants, 1M/0.70 ContextBudget, zero 1017, zero sk-.
/// - ScenarioRunner.cs MaxTurns arithmetic (plan.TargetTurn + play - 1).
/// - Pure LF / no-BOM / line-count hygiene across Beta files.
/// </summary>
public static class MR28FourSeatWarScenarioContractTests
{
    private const string T356File = "mr28_4seat_t356_3way_war_2turns.json";
    private const string T93File = "mr28_4seat_t93_active_siege_2turns.json";
    private const string T356Sha = "e4fceba8a6d6df81fbea5b68bbc77b88705c8fc0bf7d1f8cefa8597d8b53804c";
    private const string T93Sha = "ae77b3afa3848b172ea7e7a26e8c9c20e6dce2012e4726fbb3ce7719fe783fbf";

    public static void Register(Action<string, Action> run)
    {
        run("MR28-Beta-1: Both docs/mr28_scenarios/*.json validate with Turns=2, Seats=[0..3], and unique TimeoutSeconds across mr08..mr28", () =>
        {
            string root = FindRepoRoot();
            string mr28Dir = Path.Combine(root, "docs", "mr28_scenarios");
            Assert(Directory.Exists(mr28Dir), "docs/mr28_scenarios directory must exist.");

            string[] expected = { T356File, T93File };
            string[] actual = Directory.GetFiles(mr28Dir, "*.json")
                .Select(p => Path.GetFileName(p)!)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            Assert(actual.SequenceEqual(expected, StringComparer.Ordinal),
                $"Unexpected files in docs/mr28_scenarios: {string.Join(", ", actual)}");

            var seenSha = new Dictionary<string, string>(StringComparer.Ordinal);
            var seenTimeouts = new HashSet<int>();
            var plans = new Dictionary<string, ScenarioPlan>(StringComparer.Ordinal);

            foreach (string file in expected)
            {
                string path = Path.Combine(mr28Dir, file);
                string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                Assert(!seenSha.ContainsKey(sha), $"Duplicate SHA-256 in docs/mr28_scenarios for {file} ({sha}).");
                seenSha[sha] = file;

                using var doc = ScenarioPlan.Read(path);
                var plan = JsonSerializer.Deserialize<ScenarioPlan>(doc.RootElement.GetRawText(), ScenarioPlan.Options);
                Assert(plan != null, $"{file} deserialized to null.");
                plan!.Validate();
                Assert(plan.SeatCount == 4, $"{file} must set SeatCount=4.");
                Assert(plan.Players != null, $"{file} must declare a Players block.");
                Assert(plan.Players!.Turns == 2, $"{file} must set Players.Turns=2, got {plan.Players.Turns}.");
                Assert(plan.Players.Seats.OrderBy(s => s).SequenceEqual(new[] { 0, 1, 2, 3 }),
                    $"{file} must cover all 4 seats [0,1,2,3].");
                Assert(!plan.Players.ManualBattles, $"{file} must keep ManualBattles=false for 4-seat ZeroRender stress.");
                Assert(plan.AtHandoff.Count == 0, $"{file} must keep AtHandoff empty.");
                Assert(plan.Require.Count == 4, $"{file} must include Require checks for all 4 seats.");
                Assert(seenTimeouts.Add(plan.TimeoutSeconds),
                    $"{file} shares duplicate TimeoutSeconds={plan.TimeoutSeconds} within MR-28.");
                plans[file] = plan;
            }

            int[] expectedTimeouts = { 20700, 21000 };
            Assert(seenTimeouts.OrderBy(t => t).SequenceEqual(expectedTimeouts),
                $"MR-28 TimeoutSeconds must be [20700, 21000], got [{string.Join(", ", seenTimeouts.OrderBy(t => t))}].");
            Assert(!seenTimeouts.Contains(21600), "MR-28 must avoid MR-11 TimeoutSeconds=21600.");

            for (int mr = 8; mr <= 27; mr++)
            {
                string siblingDir = $"mr{mr:D2}_scenarios";
                string fullDir = Path.Combine(root, "docs", siblingDir);
                if (!Directory.Exists(fullDir)) continue;
                foreach (string path in Directory.GetFiles(fullDir, "*.json"))
                {
                    string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                    Assert(!seenSha.ContainsKey(sha),
                        $"MR-28 scenario collides with {siblingDir}/{Path.GetFileName(path)} ({sha}).");
                    using var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
                    if (doc.RootElement.TryGetProperty("TimeoutSeconds", out var ts) && ts.TryGetInt32(out int tVal))
                        Assert(!seenTimeouts.Contains(tVal),
                            $"MR-28 scenario shares TimeoutSeconds={tVal} with {siblingDir}/{Path.GetFileName(path)}.");
                }
            }

            var t356 = plans[T356File];
            AssertPin(t356, "auto-save 1829", T356Sha, 356, T356File);
            Assert(t356.TimeoutSeconds == 20700, $"{T356File} must use TimeoutSeconds=20700.");
            var t356Seat3 = t356.Require.Single(r => r.Seat == 3);
            Assert(t356Seat3.MinControlledCities == 0 && t356Seat3.MaxControlledCities == 0 &&
                   t356Seat3.MinOccupiedCities == 2 &&
                   t356Seat3.AtWarWith.OrderBy(x => x).SequenceEqual(new[] { 0, 1, 2 }),
                $"{T356File} must preserve the verified 3-way war Seat 3 Require baseline.");

            var t93 = plans[T93File];
            AssertPin(t93, "auto-save 1452", T93Sha, 93, T93File);
            Assert(t93.TimeoutSeconds == 21000, $"{T93File} must use TimeoutSeconds=21000.");
            var t93Seat0 = t93.Require.Single(r => r.Seat == 0);
            var t93Seat2 = t93.Require.Single(r => r.Seat == 2);
            Assert(t93Seat0.InBattle == true && t93Seat0.UnderSiege == true && t93Seat0.BattleRound == 3 &&
                   t93Seat0.BattlePhase == "ContenderRound" && t93Seat0.MinOccupiedCities == 1,
                $"{T93File} must preserve the verified active siege defender Seat 0 baseline.");
            Assert(t93Seat2.InBattle == true && t93Seat2.Besieging == true && t93Seat2.BattleRound == 3 &&
                   t93Seat2.BattlePhase == "ContenderRound" && t93Seat2.MinCapturedCities == 1,
                $"{T93File} must preserve the verified active siege attacker Seat 2 baseline.");
        });

        run("MR28-Beta-2: xs-dual-1214-qwen4.example.json binds 0,2=1214 and 1,3=qwen4-max with strict transport, 1M/0.70, zero 1017, zero sk-", () =>
        {
            string root = FindRepoRoot();
            string relPath = "scripts/profiles/xs-dual-1214-qwen4.example.json";
            string raw = ReadRepo(root, relPath);

            Assert(!raw.Contains("1017", StringComparison.OrdinalIgnoreCase),
                $"{relPath} must contain zero references to 1017.");
            Assert(!raw.Contains("sk-", StringComparison.OrdinalIgnoreCase),
                $"{relPath} must contain zero literal sk- secrets.");
            Assert(!raw.Contains("ApiKey", StringComparison.OrdinalIgnoreCase),
                $"{relPath} must not embed an ApiKey field.");

            var cfg = JsonSerializer.Deserialize<ArenaMatchConfig>(raw, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });
            Assert(cfg != null, $"{relPath} deserialized to null.");

            Assert(cfg!.ContextBudget.ContextWindowTokens == 1_000_000 &&
                   Math.Abs(cfg.ContextBudget.TargetContextUtilizationRatio - 0.70) < 1e-9 &&
                   cfg.ContextBudget.EnableHighCapacityPromptBudget &&
                   cfg.ContextBudget.EffectiveInputTokenBudget == 570_000,
                $"{relPath} must enforce 1M/0.70 high-capacity ContextBudget (effective 570k).");

            var sampleMessages = new[] { new LlmChatMessage { Role = "user", Content = "ping" } };
            var sampleTools = new object[]
            {
                new
                {
                    type = "function",
                    function = new { name = "get_status", parameters = new { type = "object" } }
                }
            };

            Assert(cfg.EmpireModelOverrides.Count == 4, $"{relPath} must define explicit overrides for all 4 seats.");
            AssertDeepSeek1214(cfg.DefaultModelProfile, "DefaultModelProfile", sampleMessages, sampleTools);
            foreach (int seat in new[] { 0, 2 })
                AssertDeepSeek1214(cfg.ResolveProfileForEmpire(seat), $"Seat {seat}", sampleMessages, sampleTools);
            foreach (int seat in new[] { 1, 3 })
                AssertQwen4Max(cfg.ResolveProfileForEmpire(seat), $"Seat {seat}", sampleMessages, sampleTools);

            // Check the real settings loader with distinct provider inputs. Never touch process credentials.
            string orchestratorCfgSrc = ReadRepo(root, "src/HumankindArena.Orchestrator/OrchestratorConfig.cs");
            Assert(orchestratorCfgSrc.Contains("LoadSettings(File.ReadAllText(path), Environment.GetEnvironmentVariable)", StringComparison.Ordinal),
                "Configuration loading must resolve credentials from the environment.");
            string? ReadProvider(string name) => name switch {
                "ARENA_XS_API_KEY" => "  test-relay-only  ",
                "DEEPSEEK_API_KEY" => "test-dedicated-only",
                "HUMANKIND_ARENA_API_KEY" => "test-default-only",
                _ => throw new InvalidOperationException("Unexpected credential source")
            };
            var bound = ArenaMatchConfig.LoadSettings(raw, ReadProvider);
            var endpoints = bound.EmpireModelOverrides.Values.Prepend(bound.DefaultModelProfile).ToArray();
            Assert(endpoints.Length == 5 && endpoints.All(p => p.IsXsRelay() && p.ApiKey == "test-relay-only"),
                "Only the dedicated relay credential should be bound to all four relay seats and their default.");
            // Change a single override. Even an XS profile name and relay model do not authorize a different host.
            cfg.EmpireModelOverrides[1].BaseUrl = "https://example.invalid/v1";
            var other = ArenaMatchConfig.LoadSettings(JsonSerializer.Serialize(cfg), ReadProvider);
            Assert(!other.ResolveProfileForEmpire(1).IsXsRelay() && other.ResolveProfileForEmpire(1).ApiKey == "test-default-only" &&
                   other.ResolveProfileForEmpire(2).ApiKey == "test-relay-only", "A custom endpoint must not receive the relay credential.");
        });

        run("MR28-Beta-3: ScenarioRunner.cs MaxTurns formula yields TargetTurn + Turns - 1 (T356, Turns=2 -> MaxTurns=357)", () =>
        {
            string root = FindRepoRoot();
            string runnerSrc = ReadRepo(root, "src/HumankindArena.Orchestrator/Scenarios/ScenarioRunner.cs");
            string matchSrc = ReadRepo(root, "src/HumankindArena.Orchestrator/ArenaMatchRunner.cs");

            Assert(runnerSrc.Contains("play??=settings.Turns;", StringComparison.Ordinal),
                "ScenarioRunner.cs must default play turn count from Players.Turns when CLI override is absent.");
            Assert(runnerSrc.Contains("cfg.MaxTurns = checked(plan.TargetTurn+play!.Value)-1;", StringComparison.Ordinal),
                "ScenarioRunner.cs must compute cfg.MaxTurns = checked(plan.TargetTurn+play!.Value)-1.");
            Assert(runnerSrc.Contains("cfg.RequireModelDecisions=true;", StringComparison.Ordinal) &&
                   runnerSrc.Contains("cfg.EnableTacticalBattles=true;", StringComparison.Ordinal) &&
                   runnerSrc.Contains("cfg.AutoSaveEveryNTurns=0;", StringComparison.Ordinal) &&
                   runnerSrc.Contains("cfg.EmpireCount=plan.SeatCount;", StringComparison.Ordinal),
                "ScenarioRunner.cs must enforce RequireModelDecisions, EnableTacticalBattles, AutoSaveEveryNTurns=0, and EmpireCount=plan.SeatCount.");
            Assert(matchSrc.Contains("if (currentTurn > _config.MaxTurns)", StringComparison.Ordinal),
                "ArenaMatchRunner.cs must stop once currentTurn > _config.MaxTurns so TargetTurn..TargetTurn+Turns-1 execute.");

            using var t356Doc = ScenarioPlan.Read(Path.Combine(root, "docs", "mr28_scenarios", T356File));
            var t356 = JsonSerializer.Deserialize<ScenarioPlan>(t356Doc.RootElement.GetRawText(), ScenarioPlan.Options)!;
            int t356Max = checked(t356.TargetTurn + t356.Players!.Turns) - 1;
            Assert(t356Max == 357, $"Expected T356 + 2 - 1 == 357, got {t356Max}.");

            using var t93Doc = ScenarioPlan.Read(Path.Combine(root, "docs", "mr28_scenarios", T93File));
            var t93 = JsonSerializer.Deserialize<ScenarioPlan>(t93Doc.RootElement.GetRawText(), ScenarioPlan.Options)!;
            int t93Max = checked(t93.TargetTurn + t93.Players!.Turns) - 1;
            Assert(t93Max == 94, $"Expected T93 + 2 - 1 == 94, got {t93Max}.");
        });

        run("MR28-Beta-4: Pure LF, no UTF-8 BOM, and <= 950-line hygiene across MR-28 Beta files", () =>
        {
            string root = FindRepoRoot();
            string[] betaFiles =
            {
                $"docs/mr28_scenarios/{T356File}",
                $"docs/mr28_scenarios/{T93File}",
                "src/HumankindArena.Orchestrator/Tests/MR28FourSeatWarScenarioContractTests.cs"
            };
            foreach (string rel in betaFiles)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing Beta file: {rel}");
                byte[] bytes = File.ReadAllBytes(full);
                bool hasBom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
                Assert(!hasBom, $"{rel} must not contain a UTF-8 BOM.");
                Assert(!bytes.Contains((byte)'\r'), $"{rel} must use pure LF line endings (no CR).");
                string text = Encoding.UTF8.GetString(bytes);
                if (rel.EndsWith(".cs", StringComparison.Ordinal))
                {
                    int lines = text.Split('\n').Length - (text.EndsWith('\n') ? 1 : 0);
                    Assert(lines <= 950, $"{rel} has {lines} lines, exceeding the 950-line cap.");
                }
                else
                {
                    Assert(!text.Contains("1017", StringComparison.OrdinalIgnoreCase), $"{rel} must not reference 1017.");
                }
            }
        });
    }

    private static void AssertCommonXsProfile(LlmEndpointProfile profile, string label)
    {
        Assert(profile.ProviderName == "XS", $"{label} ProviderName must be XS.");
        Assert(profile.BaseUrl == "https://relay.example.invalid/v1" && profile.IsXsRelay(),
            $"{label} must target https://relay.example.invalid/v1 (IsXsRelay).");
        Assert(!profile.Stream, $"{label} must set Stream=false.");
        Assert(!profile.ParallelToolCalls, $"{label} must set ParallelToolCalls=false.");
        Assert(profile.RequestTimeoutSeconds >= 720, $"{label} must set RequestTimeoutSeconds >= 720.");
        Assert(profile.MaxRetries >= 5, $"{label} must set MaxRetries >= 5.");
        Assert(profile.RequireServedModelMatch, $"{label} must enforce RequireServedModelMatch=true.");
        Assert(string.IsNullOrEmpty(profile.ApiKey), $"{label} must leave ApiKey empty in JSON.");
    }

    private static void AssertDeepSeek1214(
        LlmEndpointProfile profile,
        string label,
        IReadOnlyList<LlmChatMessage> messages,
        IReadOnlyList<object> tools)
    {
        AssertCommonXsProfile(profile, label);
        Assert(profile.Model == "deepseek-v4.1-flash-1214", $"{label} must bind deepseek-v4.1-flash-1214.");
        Assert(profile.ReasoningEffort == "max", $"{label} must use ReasoningEffort=max.");
        Assert(profile.MaxOutputTokens == 393216, $"{label} must use MaxOutputTokens=393216.");
        Assert(profile.DeepSeekTools() && !profile.QwenTools(), $"{label} must classify as DeepSeekTools only.");

        using var wire = JsonDocument.Parse(
            OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profile, messages, false, tools, "auto", false));
        var root = wire.RootElement;
        Assert(!root.GetProperty("stream").GetBoolean(), $"{label} wire payload must send stream=false.");
        Assert(!root.TryGetProperty("parallel_tool_calls", out _), $"{label} wire payload must omit parallel_tool_calls.");
        Assert(root.GetProperty("reasoning_effort").GetString() == "max", $"{label} wire reasoning_effort must be max.");
        Assert(root.GetProperty("max_tokens").GetInt32() == 393216, $"{label} wire max_tokens must be 393216.");
        Assert(root.GetProperty("thinking").GetProperty("type").GetString() == "enabled",
            $"{label} wire thinking.type must be enabled.");
    }

    private static void AssertQwen4Max(
        LlmEndpointProfile profile,
        string label,
        IReadOnlyList<LlmChatMessage> messages,
        IReadOnlyList<object> tools)
    {
        AssertCommonXsProfile(profile, label);
        Assert(profile.Model == "qwen4-max", $"{label} must bind qwen4-max.");
        Assert(profile.ReasoningEffort == "xhigh", $"{label} must use ReasoningEffort=xhigh.");
        Assert(profile.MaxOutputTokens == 262144, $"{label} must use MaxOutputTokens=262144.");
        Assert(profile.ThinkingBudget == 262144, $"{label} must use ThinkingBudget=262144.");
        Assert(profile.QwenTools() && !profile.DeepSeekTools(), $"{label} must classify as QwenTools only.");

        using var wire = JsonDocument.Parse(
            OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profile, messages, false, tools, "auto", false));
        var root = wire.RootElement;
        Assert(!root.GetProperty("stream").GetBoolean(), $"{label} wire payload must send stream=false.");
        Assert(!root.TryGetProperty("parallel_tool_calls", out _), $"{label} wire payload must omit parallel_tool_calls.");
        Assert(root.GetProperty("reasoning_effort").GetString() == "xhigh", $"{label} wire reasoning_effort must be xhigh.");
        Assert(root.GetProperty("max_tokens").GetInt32() == 262144, $"{label} wire max_tokens must be 262144.");
        Assert(root.GetProperty("enable_thinking").GetBoolean(), $"{label} wire enable_thinking must be true.");
        Assert(root.GetProperty("thinking_budget").GetInt32() == 262144, $"{label} wire thinking_budget must be 262144.");
    }

    private static void AssertPin(ScenarioPlan plan, string title, string sha, int turn, string name)
    {
        Assert(plan.SourceTitle == title &&
               plan.SourceFile != null &&
               plan.SourceFile.EndsWith("/" + title + ".ctr", StringComparison.Ordinal) &&
               string.Equals(plan.SourceSha256, sha, StringComparison.OrdinalIgnoreCase) &&
               plan.SourceTurn == turn && plan.TargetTurn == turn && plan.SeatCount == 4,
            $"{name} must pin exact {title} (T{turn}) hash and 4-seat contract.");
    }

    private static string ReadRepo(string root, string rel) =>
        File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)), Encoding.UTF8);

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
        if (!condition) throw new InvalidOperationException("MR28-Beta assertion failed: " + message);
    }
}
