using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.Orchestrator.Llm;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-35 AGY CLI dual-channel provider verification tests (#1400):
/// - SR35-AGY-1: 400K-char UTF-8 stdin roundtrip, TTFT header, temp cleanup, empty jail cwd, child env scrubbing, and --effort suppression
/// - SR35-AGY-2: --json-schema active-tool enum, maxItems=0/1/unbounded, multi-tool + end_turn extraction, ComputeAuditWireMatches=true, and MatchTelemetryRecorder/audit_request_proof JSONL invariants
/// - SR35-AGY-3: Fail-closed HTTP 502 + process-tree kill on tool/subagent steps, malformed/non-object arguments_json, unknown tool, excess tool calls, and non-SUCCESS status
/// - SR35-AGY-4: Single OpenAiStreamingClient mixed XS + agy-cli routing, HUMANKIND_ARENA_API_KEY isolation, empty ApiKey allowed, and all 4 dual-channel configs/*.json symmetric budget validation
/// - SR35-AGY-5: Pure LF, zero BOM, zero secrets, zero repo Python artifacts, and pinned line caps
/// </summary>
public static class SR35AgyCliProviderTests
{
    private static readonly string[] RequiredDenyRules =
    {
        "read_file(*)", "write_file(*)", "command(*)", "read_url(*)",
        "execute_url(*)", "download_url(*)", "mcp(*)"
    };

    private static readonly string[] DualChannelConfigFiles =
    {
        "configs/sr35b_blitz_8t_dhhd_1214_helium_agy_manualall.json",
        "configs/sr35b_blitz_8t_hddh_helium_1214_agy_manualall.json",
        "configs/sr35a_blitz_gameover_dhhd_1214_helium_agy_manualall.json",
        "configs/sr35a_blitz_gameover_hddh_helium_1214_agy_manualall.json"
    };

    public static void Register(Action<string, Action> run)
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "sr35_agy_ut_" + Guid.NewGuid().ToString("N"));
        string? cachedMockExe = null;

        string GetMockExe()
        {
            if (cachedMockExe != null && File.Exists(cachedMockExe)) return cachedMockExe;
            Directory.CreateDirectory(tempRoot);
            cachedMockExe = BuildMockAgyExecutable(tempRoot);
            return cachedMockExe;
        }

        run("SR35-AGY-1: 400K stdin roundtrip, TTFT, --effort suppression, deny-all settings, empty jail, env scrub, and temp cleanup", () =>
        {
            if (!OperatingSystem.IsWindows()) return;
            string exe = GetMockExe();
            string capDir = Path.Combine(tempRoot, "cap1");
            Directory.CreateDirectory(capDir);
            string cfgDir = Path.Combine(Path.GetTempPath(), "hk_arena_agy_cfg");
            string jailsRoot = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "hk_arena_agy_jails"));
            var beforeCfg = Directory.Exists(cfgDir) ? Directory.GetFiles(cfgDir).ToHashSet(StringComparer.OrdinalIgnoreCase) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string? savedHka = Environment.GetEnvironmentVariable("HUMANKIND_ARENA_API_KEY");
            string? savedDs = Environment.GetEnvironmentVariable("DEEPSEEK_API_KEY");
            string? savedXs = Environment.GetEnvironmentVariable("ARENA_XS_API_KEY");
            string? savedOa = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
            try
            {
                Environment.SetEnvironmentVariable("HUMANKIND_ARENA_API_KEY", "dummy-hka-test");
                Environment.SetEnvironmentVariable("DEEPSEEK_API_KEY", "dummy-ds-test");
                Environment.SetEnvironmentVariable("ARENA_XS_API_KEY", "dummy-xs-test");
                Environment.SetEnvironmentVariable("OPENAI_API_KEY", "dummy-oa-test");
                Environment.SetEnvironmentVariable("HK_MOCK_AGY_MODE", "ok_single_invalid_cache");
                Environment.SetEnvironmentVariable("HK_MOCK_AGY_CAP", capDir);

                var prof = BuildAgyProfile(exe, "gemini-helium-xhigh", "xhigh", parallelToolCalls: true);
                var msgs = new List<LlmChatMessage>
                {
                    new() { Role = "system", Content = "system prompt" },
                    new() { Role = "user", Content = new string('A', 410_000) + " SR35_400K_TAIL_MARKER" }
                };
                using var client = new OpenAiStreamingClient(new AgyCliChatHandler(new RejectingHttpHandler()));
                var res = client.CompleteAsync(prof, msgs, CancellationToken.None, BuildSampleTools(), "auto").GetAwaiter().GetResult();

                Assert(res.Succeeded && res.HttpStatusCode == 200 && res.ServedModel == "gemini-helium-xhigh",
                    $"Expected 200 OK from mock AGY CLI, got ok={res.Succeeded} status={res.HttpStatusCode} err={res.ErrorMessage}");
                Assert(res.PromptTokens == 1200 && res.CompletionTokens == 150 && res.TotalTokens == 1350 &&
                       !res.CacheUsageReported && res.ProviderUsage?.Cache == "1500" && res.ProviderUsage.Issues.Contains("CacheExceedsInput") && res.ReasoningTokens == 90 && res.TimeToFirstTokenMs > 0,
                    $"Usage/TTFT mismatch (cache 1500 must be flagged above input 1200): p={res.PromptTokens} c={res.CompletionTokens} tot={res.TotalTokens} cache={res.CachedTokens} reas={res.ReasoningTokens} ttft={res.TimeToFirstTokenMs}");
                Assert(res.ToolCalls.Count == 1 && res.ToolCalls[0].Name == "view_panel" &&
                       res.ToolCalls[0].Id == "call_agy_11111111_1",
                    $"Expected single view_panel call_agy_11111111_1, got {res.ToolCalls.FirstOrDefault()?.Id}.");

                string argsText = File.ReadAllText(Path.Combine(capDir, "args.txt"));
                Assert(!argsText.Contains("--effort", StringComparison.Ordinal) &&
                       argsText.Contains("--no-server", StringComparison.Ordinal) &&
                       argsText.Contains("--disable-slash-commands", StringComparison.Ordinal) &&
                       argsText.Contains("stream-json", StringComparison.Ordinal),
                    $"Unexpected AGY CLI flags: {argsText}");
                Assert(File.ReadAllText(Path.Combine(capDir, "stdin_check.txt")).Trim() == "OK_400K",
                    "400K+ UTF-8 stdin prompt did not arrive intact.");
                string usedJail = Path.GetFullPath(File.ReadAllText(Path.Combine(capDir, "cwd.txt")).Trim());
                Assert(string.Equals(Path.GetDirectoryName(usedJail), jailsRoot, StringComparison.OrdinalIgnoreCase) &&
                       Path.GetFileName(usedJail).StartsWith("jail_", StringComparison.Ordinal) &&
                       File.ReadAllText(Path.Combine(capDir, "cwd_empty.txt")).Trim() == "1" &&
                       !Directory.Exists(usedJail),
                    $"AGY CLI must run in empty per-call jail under hk_arena_agy_jails and delete it: {usedJail}");
                Assert(File.ReadAllText(Path.Combine(capDir, "env_leaked.txt")).Trim() == "0",
                    "API key env vars leaked into AGY CLI child process.");

                using (var sDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(capDir, "settings.json"))))
                {
                    var sRoot = sDoc.RootElement;
                    Assert(sRoot.GetProperty("allowNonWorkspaceAccess").GetBoolean() == false &&
                           sRoot.GetProperty("enableTerminalSandbox").GetBoolean() == true &&
                           sRoot.GetProperty("disableSlashCommands").GetBoolean() == true &&
                           sRoot.GetProperty("sharedServer").GetString() == "off" &&
                           sRoot.GetProperty("toolPermission").GetString() == "strict",
                        "AGY settings JSON missing required sandbox flags.");
                    var deny = sRoot.GetProperty("permissions").GetProperty("deny").EnumerateArray().Select(e => e.GetString()).ToHashSet(StringComparer.Ordinal);
                    foreach (string rule in RequiredDenyRules)
                        Assert(deny.Contains(rule), $"AGY settings missing permissions.deny rule {rule}.");
                }

                var afterCfg = Directory.Exists(cfgDir) ? Directory.GetFiles(cfgDir).ToHashSet(StringComparer.OrdinalIgnoreCase) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                Assert(!afterCfg.Except(beforeCfg).Any(), "Ephemeral settings/schema files were not deleted in finally.");

                Assert(!AgyCliProtocol.ShouldPassEffortFlag("gemini-helium-xhigh", "xhigh", out _) &&
                       !AgyCliProtocol.ShouldPassEffortFlag("gemini-helium-xhigh", "max", out _) &&
                       !AgyCliProtocol.ShouldPassEffortFlag("gemini-helium", "max", out _) &&
                       AgyCliProtocol.ShouldPassEffortFlag("gemini-helium", "xhigh", out string eff) && eff == "xhigh",
                    "ShouldPassEffortFlag violated suffix/max rules.");
            }
            finally
            {
                Environment.SetEnvironmentVariable("HUMANKIND_ARENA_API_KEY", savedHka);
                Environment.SetEnvironmentVariable("DEEPSEEK_API_KEY", savedDs);
                Environment.SetEnvironmentVariable("ARENA_XS_API_KEY", savedXs);
                Environment.SetEnvironmentVariable("OPENAI_API_KEY", savedOa);
                ClearMockEnv();
            }
        });

        run("SR35-AGY-2: --json-schema maxItems/enum, multi-tool+end_turn, WireMatches=true, and RecordLlmCall proof compatibility", () =>
        {
            if (!OperatingSystem.IsWindows()) return;
            string exe = GetMockExe();
            string capDir = Path.Combine(tempRoot, "cap2");
            string runsDir = Path.Combine(tempRoot, "runs2");
            Directory.CreateDirectory(capDir);
            Directory.CreateDirectory(runsDir);
            try
            {
                // Verify generated schemas directly for 0 tools, ptc=false, ptc=true.
                using (var zeroDoc = JsonDocument.Parse(AgyCliProtocol.BuildJsonSchemaJson(Array.Empty<string>(), true)))
                    Assert(zeroDoc.RootElement.GetProperty("properties").GetProperty("tool_calls").GetProperty("maxItems").GetInt32() == 0, "Empty tools must set maxItems=0.");
                using (var oneDoc = JsonDocument.Parse(AgyCliProtocol.BuildJsonSchemaJson(new[] { "view_panel", "end_turn" }, false)))
                    Assert(oneDoc.RootElement.GetProperty("properties").GetProperty("tool_calls").GetProperty("maxItems").GetInt32() == 1, "parallel_tool_calls=false must set maxItems=1.");

                Environment.SetEnvironmentVariable("HK_MOCK_AGY_MODE", "multi_tool_end_turn");
                Environment.SetEnvironmentVariable("HK_MOCK_AGY_CAP", capDir);
                var prof = BuildAgyProfile(exe, "gemini-helium-xhigh", "xhigh", parallelToolCalls: true);
                using var client = new OpenAiStreamingClient(new AgyCliChatHandler(new RejectingHttpHandler()));
                var res = client.CompleteAsync(prof, new List<LlmChatMessage> { new() { Role = "user", Content = "play" } }, CancellationToken.None, BuildSampleTools(), "auto").GetAwaiter().GetResult();

                Assert(res.Succeeded && res.ToolCalls.Count == 2 &&
                       res.ToolCalls[0].Name == "view_panel" && res.ToolCalls[1].Name == "end_turn" &&
                       res.ToolCalls[0].Id == "call_agy_22222222_1" && res.ToolCalls[1].Id == "call_agy_22222222_2",
                    $"Expected multi-tool + unique call_agy_22222222_1/_2 IDs, got {string.Join(",", res.ToolCalls.Select(t => t.Name + ":" + t.Id))}");
                using (var schDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(capDir, "schema.json"))))
                {
                    var tcProp = schDoc.RootElement.GetProperty("properties").GetProperty("tool_calls");
                    Assert(!tcProp.TryGetProperty("maxItems", out _), "parallel_tool_calls=true must not cap maxItems.");
                    var enumVals = tcProp.GetProperty("items").GetProperty("properties").GetProperty("name").GetProperty("enum")
                        .EnumerateArray().Select(e => e.GetString()).ToHashSet(StringComparer.Ordinal);
                    Assert(enumVals.SetEquals(new[] { "view_panel", "end_turn" }), "Schema enum must match active tools.");
                }

                Assert(MatchTelemetryRecorder.ComputeAuditWireMatches(res, prof) == true, "ComputeAuditWireMatches must return true.");
                var cfg = new ArenaMatchConfig { RunsOutputDirectory = runsDir, EmpireCount = 2, PlayerSeats = new[] { 0, 1 }, DefaultModelProfile = prof };
                var rec = new MatchTelemetryRecorder(cfg, "sr35agy");
                var audit = rec.RecordLlmCall(1, 1, 1, 0, "E0", "F", 1, "sys", "usr", res, new ParsedTurnDecision { ParseSucceeded = true, Commands = new() { new() } }, round: 1, subPhaseIndex: 1, phaseKind: ActionAuditPhaseKind.Interactive);
                Assert(audit.WireMatches == true && audit.StreamRequested == false && audit.SseChunkCount == 0 &&
                       audit.TotalTokens == audit.PromptTokens + audit.CompletionTokens &&
                       audit.CachedTokens <= audit.PromptTokens && audit.ReasoningTokens >= 0 &&
                       audit.ReturnedToolDigests != null && audit.ReturnedToolDigests.Length == 2 &&
                       audit.ReturnedToolDigests.All(IsUpperHex64) && IsUpperHex64(audit.RequestSha256),
                    "MatchTelemetryRecorder audit row failed audit_request_proof invariants.");
                string jsonl = File.ReadAllLines(Path.Combine(rec.RunDirectory, "llm_calls.jsonl"))[0];
                using var rowDoc = JsonDocument.Parse(jsonl);
                Assert(rowDoc.RootElement.GetProperty("WireMatches").GetBoolean() == true &&
                       rowDoc.RootElement.GetProperty("ServedModel").GetString() == "gemini-helium-xhigh",
                    "llm_calls.jsonl missing WireMatches=true or ServedModel.");
            }
            finally { ClearMockEnv(); }
        });

        run("SR35-AGY-3: Fail-closed 502 and tree kill on tool/subagent steps, bad args, unknown tool, ptc overflow, and FAILED status", () =>
        {
            if (!OperatingSystem.IsWindows()) return;
            string exe = GetMockExe();
            string capDir = Path.Combine(tempRoot, "cap3");
            Directory.CreateDirectory(capDir);
            try
            {
                Environment.SetEnvironmentVariable("HK_MOCK_AGY_CAP", capDir);
                using var client = new OpenAiStreamingClient(new AgyCliChatHandler(new RejectingHttpHandler()));
                var msgs = new List<LlmChatMessage> { new() { Role = "user", Content = "go" } };

                foreach (string mode in new[] { "tool_hang", "subagent_hang" })
                {
                    string pidFile = Path.Combine(capDir, mode + ".pid");
                    if (File.Exists(pidFile)) File.Delete(pidFile);
                    Environment.SetEnvironmentVariable("HK_MOCK_AGY_MODE", mode);
                    var sw = Stopwatch.StartNew();
                    var res = client.CompleteAsync(BuildAgyProfile(exe, "gemini-helium-xhigh", "xhigh", true), msgs, CancellationToken.None, BuildSampleTools(), "auto").GetAwaiter().GetResult();
                    sw.Stop();
                    Assert(!res.Succeeded && res.HttpStatusCode == 502 && sw.Elapsed.TotalSeconds < 15.0,
                        $"Mode {mode} must fail-closed HTTP 502 quickly via tree kill, got ok={res.Succeeded} status={res.HttpStatusCode} elapsed={sw.Elapsed.TotalSeconds:F1}s");
                    if (File.Exists(pidFile) && int.TryParse(File.ReadAllText(pidFile).Trim(), out int pid))
                    {
                        bool exited = false;
                        try { exited = Process.GetProcessById(pid).HasExited; } catch (ArgumentException) { exited = true; }
                        Assert(exited, $"Forbidden step process PID {pid} ({mode}) was not killed.");
                    }
                }

                foreach (var (mode, ptc) in new[]
                {
                    ("bad_args", true), ("non_obj_args", true), ("unknown_tool", true),
                    ("failed_status", true), ("nonzero_exit", true), ("multi_tool_end_turn", false)
                })
                {
                    Environment.SetEnvironmentVariable("HK_MOCK_AGY_MODE", mode);
                    var res = client.CompleteAsync(BuildAgyProfile(exe, "gemini-helium-xhigh", "xhigh", ptc), msgs, CancellationToken.None, BuildSampleTools(), "auto").GetAwaiter().GetResult();
                    Assert(!res.Succeeded && res.HttpStatusCode == 502,
                        $"Mode {mode} (ptc={ptc}) must return fail-closed HTTP 502, got ok={res.Succeeded} status={res.HttpStatusCode}");
                }
            }
            finally { ClearMockEnv(); }
        });

        run("SR35-AGY-4: Mixed XS+agy-cli routing, API-key isolation, and all 4 dual-channel configs load symmetrically", () =>
        {
            if (!OperatingSystem.IsWindows()) return;
            string exe = GetMockExe();
            string capDir = Path.Combine(tempRoot, "cap4");
            Directory.CreateDirectory(capDir);
            string? savedHka = Environment.GetEnvironmentVariable("HUMANKIND_ARENA_API_KEY");
            string? savedXs = Environment.GetEnvironmentVariable("ARENA_XS_API_KEY");
            string? savedDs = Environment.GetEnvironmentVariable("DEEPSEEK_API_KEY");
            try
            {
                Environment.SetEnvironmentVariable("HK_MOCK_AGY_MODE", "ok_single_invalid_cache");
                Environment.SetEnvironmentVariable("HK_MOCK_AGY_CAP", capDir);
                Environment.SetEnvironmentVariable("HUMANKIND_ARENA_API_KEY", "xs-env-only-key");
                Environment.SetEnvironmentVariable("ARENA_XS_API_KEY", null);
                Environment.SetEnvironmentVariable("DEEPSEEK_API_KEY", null);

                string? xsAuthSeen = null;
                var inner = new StubHttpHandler(req =>
                {
                    xsAuthSeen = req.Headers.Authorization?.Parameter;
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("""{"id":"xs1","model":"deepseek-v4.1-flash-1214","choices":[{"index":0,"message":{"role":"assistant","content":"xs-ok"},"finish_reason":"stop"}],"usage":{"prompt_tokens":10,"completion_tokens":2,"total_tokens":12}}""", Encoding.UTF8, "application/json")
                    };
                });
                using var client = new OpenAiStreamingClient(new AgyCliChatHandler(inner));
                var agyProf = BuildAgyProfile(exe, "gemini-helium-xhigh", "xhigh", true);
                var xsProf = new LlmEndpointProfile { ProviderName = "XS", BaseUrl = "https://relay.example.invalid/v1", ApiKey = "xs-test-token", Model = "deepseek-v4.1-flash-1214", ReasoningEffort = "max", MaxOutputTokens = 65536, Stream = false, MaxRetries = 1 };
                Assert(agyProf.IsAgyCli() && agyProf.PreserveToolHistory() && !xsProf.IsAgyCli(), "IsAgyCli/PreserveToolHistory flags incorrect.");

                var msgs = new List<LlmChatMessage> { new() { Role = "user", Content = "hi" } };
                var agyRes = client.CompleteAsync(agyProf, msgs, CancellationToken.None, BuildSampleTools(), "auto").GetAwaiter().GetResult();
                var xsRes = client.CompleteAsync(xsProf, msgs, CancellationToken.None, null, "auto").GetAwaiter().GetResult();
                Assert(agyRes.Succeeded && xsRes.Succeeded && xsAuthSeen == "xs-test-token" &&
                       File.ReadAllText(Path.Combine(capDir, "env_leaked.txt")).Trim() == "0",
                    "Mixed XS + agy-cli routing or API key isolation failed.");

                Environment.SetEnvironmentVariable("HK_MOCK_AGY_MODE", "confirm_connection");
                var probe = TransportProbe.RunAsync(agyProf, client, CancellationToken.None).GetAwaiter().GetResult();
                Assert(probe.Passed && probe.Status == "SmokeTestPassed" && probe.HttpStatusCode == 200 &&
                       probe.StreamRequested == false && probe.SseChunkCount == 0 && probe.UsageReported,
                    $"TransportProbe.RunAsync failed on agy-cli with empty ApiKey: {probe}");

                string root = FindRepoRoot();
                foreach (string rel in DualChannelConfigFiles)
                {
                    var loaded = ArenaMatchConfig.LoadFromFile(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                    Assert(loaded.ContextBudget.EqualBudgetResearchMode && loaded.ContextBudget.EqualInputBudgetTokensCap == 320_000,
                        $"{rel} must set EqualBudgetResearchMode=true and EqualInputBudgetTokensCap=320000.");
                    var p0 = EmpireTurnToolSession.ResolveSessionPromptPolicy(loaded.ContextBudget, loaded, loaded.ResolveProfileForEmpire(0), 36_000);
                    for (int seat = 0; seat < 4; seat++)
                    {
                        var sp = loaded.ResolveProfileForEmpire(seat);
                        Assert(sp.MaxOutputTokens == 65_536 && sp.ParallelToolCalls && !sp.Stream, $"{rel} seat {seat} profile mismatch.");
                        if (sp.IsAgyCli()) Assert(string.IsNullOrEmpty(sp.ApiKey), $"{rel} seat {seat} AGY ApiKey must remain empty even with HUMANKIND_ARENA_API_KEY set.");
                        else Assert(sp.ApiKey == "xs-env-only-key", $"{rel} seat {seat} XS seat must receive env key.");
                        var res = EmpireTurnToolSession.ResolveSessionPromptPolicy(loaded.ContextBudget, loaded, sp, 36_000);
                        Assert(res.EffectiveInputBudgetTokens == 320_000 && res.Policy == p0.Policy, $"{rel} seat {seat} budget asymmetry.");
                    }
                }
            }
            finally
            {
                Environment.SetEnvironmentVariable("HUMANKIND_ARENA_API_KEY", savedHka);
                Environment.SetEnvironmentVariable("ARENA_XS_API_KEY", savedXs);
                Environment.SetEnvironmentVariable("DEEPSEEK_API_KEY", savedDs);
                ClearMockEnv();
            }
        });

        run("SR35-AGY-5: Pure LF, zero BOM, zero secrets, zero repo Python artifacts, and line caps", () =>
        {
            string root = FindRepoRoot();
            string secretPrefix = "sk-" + "st-";
            foreach (var (rel, cap) in new[]
            {
                ("src/HumankindArena.Orchestrator/OpenAiStreamingClient.cs", 599),
                ("src/HumankindArena.Orchestrator/EmpireTurnToolSession.cs", 500),
                ("src/HumankindArena.Orchestrator/MatchTelemetryRecorder.cs", 955),
                ("src/HumankindArena.Orchestrator/Llm/AgyCliProtocol.cs", 450),
                ("src/HumankindArena.Orchestrator/Llm/AgyCliChatHandler.cs", 450),
                ("src/HumankindArena.Orchestrator/Tests/SR35AgyCliProviderTests.cs", 480)
            })
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), $"{rel} has UTF-8 BOM.");
                string raw = Encoding.UTF8.GetString(bytes);
                Assert(!raw.Contains('\r') && !raw.Contains(secretPrefix, StringComparison.Ordinal), $"{rel} violated LF/secret hygiene.");
                int lines = raw.Split('\n').Length - (raw.EndsWith('\n') ? 1 : 0);
                Assert(lines <= cap, $"{rel} has {lines}L (cap {cap}L).");
            }
            Assert(!Directory.EnumerateFiles(root, "*.py", SearchOption.AllDirectories).Any(), "Repo must contain zero .py files.");
            TryCleanupDir(tempRoot);
        });
    }

    private static LlmEndpointProfile BuildAgyProfile(string exe, string model, string effort, bool parallelToolCalls) => new()
    {
        ProviderName = "agy-cli", BaseUrl = "https://agy-cli.local/v1", ApiKey = string.Empty,
        Model = model, ReasoningEffort = effort, MaxOutputTokens = 65_536, Stream = false,
        ParallelToolCalls = parallelToolCalls, MaxRetries = 1, RequestTimeoutSeconds = 60,
        RequireServedModelMatch = true, AgyCliExecutablePath = exe
    };

    private static List<object> BuildSampleTools() => new()
    {
        new Dictionary<string, object> { ["type"] = "function", ["function"] = new Dictionary<string, object> { ["name"] = "view_panel", ["description"] = "Inspect", ["parameters"] = new Dictionary<string, object> { ["type"] = "object", ["properties"] = new Dictionary<string, object>() } } },
        new Dictionary<string, object> { ["type"] = "function", ["function"] = new Dictionary<string, object> { ["name"] = "end_turn", ["description"] = "End", ["parameters"] = new Dictionary<string, object> { ["type"] = "object", ["properties"] = new Dictionary<string, object>() } } }
    };

    private static string BuildMockAgyExecutable(string dir)
    {
        string csc = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Microsoft.NET\Framework64\v4.0.30319\csc.exe");
        Assert(File.Exists(csc), "Windows csc.exe not found at " + csc);
        string srcPath = Path.Combine(dir, "mock_agy.cs");
        string exePath = Path.Combine(dir, "mock_agy.exe");
        File.WriteAllText(srcPath, MockAgyCSharpSource, new UTF8Encoding(false));
        var psi = new ProcessStartInfo(csc) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        psi.ArgumentList.Add("/nologo");
        psi.ArgumentList.Add("/target:exe");
        psi.ArgumentList.Add("/out:" + exePath);
        psi.ArgumentList.Add(srcPath);
        using var proc = Process.Start(psi)!;
        string stdout = proc.StandardOutput.ReadToEnd();
        string stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        Assert(proc.ExitCode == 0 && File.Exists(exePath), $"Failed to compile mock_agy.exe: {stdout}\n{stderr}");
        return exePath;
    }

    private const string MockAgyCSharpSource = """
using System;
using System.IO;
using System.Text;
using System.Threading;
class Program {
    static int Main(string[] args) {
        string mode = Environment.GetEnvironmentVariable("HK_MOCK_AGY_MODE") ?? "ok_single_invalid_cache";
        string cap = Environment.GetEnvironmentVariable("HK_MOCK_AGY_CAP") ?? "";
        string stdinText;
        using (var r = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false))) stdinText = r.ReadToEnd();
        if (cap.Length > 0) {
            Directory.CreateDirectory(cap);
            File.WriteAllText(Path.Combine(cap, "args.txt"), string.Join("\n", args), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(cap, "cwd.txt"), Directory.GetCurrentDirectory(), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(cap, "cwd_empty.txt"), Directory.GetFileSystemEntries(Directory.GetCurrentDirectory()).Length == 0 ? "1" : "0", new UTF8Encoding(false));
            bool leaked = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("HUMANKIND_ARENA_API_KEY")) ||
                          !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DEEPSEEK_API_KEY")) ||
                          !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ARENA_XS_API_KEY")) ||
                          !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("OPENAI_API_KEY")) ||
                          !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY")) ||
                          !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GEMINI_API_KEY")) ||
                          !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GOOGLE_API_KEY"));
            File.WriteAllText(Path.Combine(cap, "env_leaked.txt"), leaked ? "1" : "0", new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(cap, "stdin_check.txt"), stdinText.Length >= 410000 && stdinText.IndexOf("SR35_400K_TAIL_MARKER", StringComparison.Ordinal) >= 0 ? "OK_400K" : "LEN=" + stdinText.Length, new UTF8Encoding(false));
            for (int i = 0; i + 1 < args.Length; i++) {
                if (args[i] == "--settings" && File.Exists(args[i + 1])) File.WriteAllText(Path.Combine(cap, "settings.json"), File.ReadAllText(args[i + 1]), new UTF8Encoding(false));
                if (args[i] == "--json-schema" && File.Exists(args[i + 1])) File.WriteAllText(Path.Combine(cap, "schema.json"), File.ReadAllText(args[i + 1]), new UTF8Encoding(false));
            }
        }
        var utf8 = new UTF8Encoding(false);
        using (var w = new StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = true }) {
            if (mode == "tool_hang" || mode == "subagent_hang") {
                if (cap.Length > 0) File.WriteAllText(Path.Combine(cap, mode + ".pid"), System.Diagnostics.Process.GetCurrentProcess().Id.ToString(), utf8);
                w.WriteLine("{\"event\":\"init\",\"conversation_id\":\"99999999-aaaa-bbbb-cccc-000000000009\",\"init\":{\"model\":\"gemini-helium-xhigh\",\"permission_mode\":\"strict\"}}");
                w.WriteLine(mode == "tool_hang"
                    ? "{\"event\":\"step_update\",\"step_update\":{\"conversation_id\":\"99999999-aaaa-bbbb-cccc-000000000009\",\"step_type\":\"tool\",\"tool_name\":\"read_file\"}}"
                    : "{\"event\":\"step_update\",\"step_update\":{\"conversation_id\":\"99999999-aaaa-bbbb-cccc-000000000009\",\"step_type\":\"subagent\"}}");
                Thread.Sleep(30000);
                return 0;
            }
            w.WriteLine("{\"event\":\"init\",\"conversation_id\":\"11111111-aaaa-bbbb-cccc-000000000001\",\"init\":{\"model\":\"gemini-helium-xhigh\",\"permission_mode\":\"strict\"}}");
            w.WriteLine("{\"event\":\"step_update\",\"step_update\":{\"conversation_id\":\"11111111-aaaa-bbbb-cccc-000000000001\",\"step_type\":\"agent_response\"}}");
            if (mode == "ok_single_invalid_cache" || mode == "nonzero_exit") {
                w.WriteLine("{\"event\":\"result\",\"result\":{\"conversation_id\":\"11111111-aaaa-bbbb-cccc-000000000001\",\"status\":\"SUCCESS\",\"response\":\"\",\"structured_output\":{\"assistant_message\":\"ok\",\"tool_calls\":[{\"name\":\"view_panel\",\"arguments_json\":\"{\\\"tab\\\":\\\"cities\\\"}\"}]},\"usage\":{\"input_tokens\":1200,\"output_tokens\":150,\"cache_read_tokens\":1500,\"thinking_tokens\":90,\"total_tokens\":1350}}}");
                return mode == "nonzero_exit" ? 2 : 0;
            } else if (mode == "multi_tool_end_turn")
                w.WriteLine("{\"event\":\"result\",\"result\":{\"conversation_id\":\"22222222-bbbb-cccc-dddd-000000000002\",\"status\":\"SUCCESS\",\"response\":\"\",\"structured_output\":{\"assistant_message\":\"done\",\"tool_calls\":[{\"name\":\"view_panel\",\"arguments_json\":\"{\\\"tab\\\":\\\"military\\\"}\"},{\"name\":\"end_turn\",\"arguments_json\":\"{\\\"summary\\\":\\\"Turn done.\\\"}\"}]},\"usage\":{\"input_tokens\":500,\"output_tokens\":80,\"cache_read_tokens\":200,\"thinking_tokens\":30,\"total_tokens\":580}}}");
            else if (mode == "bad_args")
                w.WriteLine("{\"event\":\"result\",\"result\":{\"conversation_id\":\"33333333-bbbb-cccc-dddd-000000000003\",\"status\":\"SUCCESS\",\"structured_output\":{\"assistant_message\":\"\",\"tool_calls\":[{\"name\":\"view_panel\",\"arguments_json\":\"{bad\"}]}}}");
            else if (mode == "non_obj_args")
                w.WriteLine("{\"event\":\"result\",\"result\":{\"conversation_id\":\"44444444-bbbb-cccc-dddd-000000000004\",\"status\":\"SUCCESS\",\"structured_output\":{\"assistant_message\":\"\",\"tool_calls\":[{\"name\":\"view_panel\",\"arguments_json\":\"[1,2]\"}]}}}");
            else if (mode == "confirm_connection") {
                int ix = stdinText.IndexOf("with code ", StringComparison.Ordinal);
                string code = ix >= 0 && ix + 42 <= stdinText.Length ? stdinText.Substring(ix + 10, 32) : "";
                w.WriteLine("{\"event\":\"result\",\"result\":{\"conversation_id\":\"55555555-bbbb-cccc-dddd-000000000005\",\"status\":\"SUCCESS\",\"structured_output\":{\"assistant_message\":\"\",\"tool_calls\":[{\"name\":\"confirm_connection\",\"arguments_json\":\"{\\\"code\\\":\\\"" + code + "\\\"}\"}]},\"usage\":{\"input_tokens\":50,\"output_tokens\":10,\"cache_read_tokens\":0,\"thinking_tokens\":5,\"total_tokens\":60}}}");
            }
            else if (mode == "unknown_tool")
                w.WriteLine("{\"event\":\"result\",\"result\":{\"conversation_id\":\"66666666-bbbb-cccc-dddd-000000000006\",\"status\":\"SUCCESS\",\"structured_output\":{\"assistant_message\":\"\",\"tool_calls\":[{\"name\":\"read_file\",\"arguments_json\":\"{}\"}]}}}");
            else
                w.WriteLine("{\"event\":\"result\",\"result\":{\"conversation_id\":\"77777777-bbbb-cccc-dddd-000000000007\",\"status\":\"FAILED\"}}");
        }
        return 0;
    }
}
""";

    private sealed class RejectingHttpHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            throw new InvalidOperationException("Unexpected outbound HTTP call to " + request.RequestUri);
    }

    private sealed class StubHttpHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _fn;
        internal StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> fn) => _fn = fn;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(_fn(request));
    }

    private static void ClearMockEnv()
    {
        Environment.SetEnvironmentVariable("HK_MOCK_AGY_MODE", null);
        Environment.SetEnvironmentVariable("HK_MOCK_AGY_CAP", null);
    }

    private static void TryCleanupDir(string path)
    {
        for (int i = 0; i < 2; i++)
        {
            try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); return; }
            catch (IOException) { Thread.Sleep(100); }
            catch (UnauthorizedAccessException) { Thread.Sleep(100); }
        }
    }

    private static bool IsUpperHex64(string? s) => s is { Length: 64 } && s.All(c => (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F'));

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln"))) return dir.FullName;
        throw new InvalidOperationException($"Could not locate HumankindLLMArena.sln above {AppContext.BaseDirectory}.");
    }

    private static void Assert(bool condition, string message) { if (!condition) throw new InvalidOperationException("ASSERTION FAILED: " + message); }
}
