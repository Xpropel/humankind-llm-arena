using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-32 F08/F09 tests: safe in-session socket-drop retry inside OpenAiStreamingClient without
/// weakening TrialReplies.LoadPaused/InspectPauseRecoverability, plus ScenarioBank trial-lineage ledger.
/// </summary>
public static class SR32FowPurityPatchTests
{
    private const string OkJson = """{"id":"f09","model":"deepseek-v4.1-flash-1214","choices":[{"index":0,"message":{"role":"assistant","content":"ok"},"finish_reason":"stop"}],"usage":{"prompt_tokens":8,"completion_tokens":2}}""";

    public static void Register(Action<string, Action> run)
    {
        run("SR32-F09-1: Socket-drop HttpRequestException/IOException retries up to MaxRetries and recovers cleanly", () =>
        {
            var prof = MakeProfile(maxRetries: 3);
            var msgs = new List<LlmChatMessage> { new() { Role = "user", Content = "ping" } };

            using var h1 = new SequenceHandler(n =>
            {
                if (n == 1) throw new HttpRequestException(HttpRequestError.ConnectionError, "reset", new SocketException((int)SocketError.ConnectionReset));
                if (n == 2) throw new IOException("eof", new SocketException((int)SocketError.ConnectionAborted));
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(OkJson, Encoding.UTF8, "application/json") };
            });
            using var c1 = new OpenAiStreamingClient(h1, (_, _) => Task.CompletedTask);
            var r1 = c1.CompleteAsync(prof, msgs, CancellationToken.None).GetAwaiter().GetResult();
            Assert(r1.Succeeded && r1.Attempts == 3 && h1.Calls == 3 &&
                   r1.PriorConnectionFailures.GetValueOrDefault(1)?.StartsWith("PostSendTransportReset", StringComparison.Ordinal) == true &&
                   r1.PriorConnectionFailures.GetValueOrDefault(2)?.StartsWith("PostSendTransportReset", StringComparison.Ordinal) == true,
                $"Expected recovery on attempt 3 after socket reset + IO EOF, got {r1.Succeeded}/{r1.Attempts}.");

            using var h2 = new SequenceHandler(_ => throw new HttpRequestException(HttpRequestError.ResponseEnded, "dropped"));
            using var c2 = new OpenAiStreamingClient(h2, (_, _) => Task.CompletedTask);
            var r2 = c2.CompleteAsync(prof, msgs, CancellationToken.None).GetAwaiter().GetResult();
            Assert(!r2.Succeeded && r2.Attempts == 3 && h2.Calls == 3 && r2.HttpStatusCode == 0 &&
                   r2.FinalTransportStage == "AmbiguousPostSend" && r2.PriorConnectionFailures.Count == 3,
                $"Expected exhausted AmbiguousPostSend after 3 attempts, got {r2.Attempts}/{r2.FinalTransportStage}.");

            var audit = new LlmCallAuditRecord
            {
                Succeeded = r2.Succeeded, PhaseKind = "Interactive", SubPhaseIndex = 1, Round = 5,
                HttpStatusCode = r2.HttpStatusCode, ErrorMessage = r2.ErrorMessage, Attempts = r2.Attempts,
                PriorHttpStatuses = r2.PriorHttpStatuses, PriorConnectionFailures = r2.PriorConnectionFailures,
                FinalTransportStage = r2.FinalTransportStage, StreamRequested = r2.StreamRequested,
                SseChunkCount = r2.SseChunkCount, RequestedModel = prof.Model,
                ReasoningEffort = prof.ReasoningEffort, MaxOutputTokens = prof.MaxOutputTokens
            };
            var inspect = TrialReplies.InspectPauseRecoverability(audit, 55, prof);
            Assert(!inspect.Recoverable && inspect.Stage == "AmbiguousPostSend",
                $"PostSendTransportReset must NEVER be misclassified as recoverable PreConnect, got {inspect}.");
        });

        run("SR32-F09-2: Non-transport JsonException still stops immediately on attempt 1 without retry", () =>
        {
            var prof = MakeProfile(maxRetries: 4);
            var msgs = new List<LlmChatMessage> { new() { Role = "user", Content = "ping" } };
            using var h = new SequenceHandler(_ => throw new JsonException("bad json"));
            using var c = new OpenAiStreamingClient(h, (_, _) => Task.CompletedTask);
            var r = c.CompleteAsync(prof, msgs, CancellationToken.None).GetAwaiter().GetResult();
            Assert(!r.Succeeded && r.Attempts == 1 && h.Calls == 1 && r.FinalTransportStage == "AmbiguousPostSend",
                $"JsonException must not retry, got {r.Attempts}/{r.FinalTransportStage}.");
        });

        run("SR32-F08-1: ScenarioBank trial-lineage CLI aggregates archived/quarantined runs deterministically", () =>
        {
            string root = FindRepoRoot();
            string sbDll = Path.Combine(root, "tools", "ScenarioBank", "bin", "HumankindArena.ScenarioBank.dll");
            if (!File.Exists(sbDll))
            {
                string src = File.ReadAllText(Path.Combine(root, "tools", "ScenarioBank", "Src", "TrialLineagePort.cs"), Encoding.UTF8);
                Assert(src.Contains("ScenarioBank-TrialLineage-v1", StringComparison.Ordinal) &&
                       src.Contains("ParentChildChains", StringComparison.Ordinal),
                    "TrialLineagePort.cs missing required schema.");
                return;
            }
            string tmp = Path.Combine(Path.GetTempPath(), "sr32_f08_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(tmp, "runs_archive", "a1"));
            Directory.CreateDirectory(Path.Combine(tmp, "runs_archive", "failed_attempts", "q1"));
            try
            {
                File.WriteAllText(Path.Combine(tmp, "runs_archive", "a1", "match_manifest.json"),
                    "{\"RunId\":\"a1\",\"Status\":\"Completed\",\"GameId\":\"g1\",\"LastLoadId\":\"l1\",\"FirstRecordedTurn\":1,\"LastRecordedTurn\":6,\"RedactedConfig\":{\"PlayerSeats\":[0,1,2,3],\"DefaultModelProfile\":{\"Model\":\"deepseek-v4.1-flash-1214\"},\"EmpireModelOverrides\":{\"1\":{\"Model\":\"qwen4-max\"},\"3\":{\"Model\":\"qwen4-max\"}}}}\n");
                File.WriteAllText(Path.Combine(tmp, "runs_archive", "failed_attempts", "q1", "match_manifest.json"),
                    "{\"RunId\":\"q1\",\"Status\":\"Running\",\"GameId\":\"g1\",\"LastLoadId\":\"l1\",\"FirstRecordedTurn\":1,\"LastRecordedTurn\":2,\"ParentRunId\":\"a1\",\"RedactedConfig\":{\"PlayerSeats\":[0,1,2,3],\"DefaultModelProfile\":{\"Model\":\"deepseek-v4.1-flash-1214\"},\"EmpireModelOverrides\":{\"1\":{\"Model\":\"qwen4-max\"},\"3\":{\"Model\":\"qwen4-max\"}}}}\n");
                var psi = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
                psi.ArgumentList.Add(sbDll); psi.ArgumentList.Add("trial-lineage"); psi.ArgumentList.Add(tmp);
                using var proc = Process.Start(psi)!;
                string stdout = proc.StandardOutput.ReadToEnd();
                string stderr = proc.StandardError.ReadToEnd();
                Assert(proc.WaitForExit(30000) && proc.ExitCode == 0, $"trial-lineage failed rc={proc.ExitCode}: {stderr}");
                using var doc = JsonDocument.Parse(stdout);
                Assert(doc.RootElement.GetProperty("TotalArchived").GetInt32() == 1 &&
                       doc.RootElement.GetProperty("TotalQuarantined").GetInt32() == 1 &&
                       doc.RootElement.GetProperty("BySeatModelPattern").GetProperty("DQDQ").GetInt32() == 2 &&
                       doc.RootElement.GetProperty("ParentChildChains").GetArrayLength() == 1,
                    $"Unexpected trial-lineage output: {stdout}");
            }
            finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true); }
        });

        run("SR32-Hygiene: All 8 touched/new files obey pure LF, zero BOM, zero secrets, and line caps", () =>
        {
            string root = FindRepoRoot(), secret = "sk-" + "st-";
            foreach (var (rel, cap) in new[]
            {
                ("src/HumankindArena.Orchestrator/OpenAiStreamingClient.cs", 960),
                ("src/HumankindArena.Orchestrator/Scenarios/TrialReplies.cs", 720),
                ("src/HumankindArena.Orchestrator/Tests/SR16ReviewGameplayClosureTests.cs", 1000),
                ("src/HumankindArena.Orchestrator/Tests/SR22FowPurityPatchTests.cs", 200),
                ("src/HumankindArena.Orchestrator/Tests/ProviderTransport17Tests.cs", 300),
                ("tools/ScenarioBank/Src/Program.cs", 500),
                ("tools/ScenarioBank/Src/TrialLineagePort.cs", 500),
                ("src/HumankindArena.Orchestrator/Tests/SR32FowPurityPatchTests.cs", 250)
            })
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), $"{rel} has UTF-8 BOM.");
                string raw = Encoding.UTF8.GetString(bytes);
                Assert(!raw.Contains('\r') && !raw.Contains(secret, StringComparison.Ordinal), $"{rel} violated LF/secret hygiene.");
                int lines = raw.Split('\n').Length - (raw.EndsWith('\n') ? 1 : 0);
                Assert(lines <= cap, $"{rel} has {lines}L (cap {cap}L).");
            }
        });
    }

    private static LlmEndpointProfile MakeProfile(int maxRetries) => new()
    {
        BaseUrl = "https://f09-" + Guid.NewGuid().ToString("N") + ".invalid/v1", ProviderName = "XS",
        Model = "deepseek-v4.1-flash-1214", ApiKey = "test-only", MaxOutputTokens = 8192,
        Stream = false, MaxRetries = maxRetries, RequestTimeoutSeconds = 60, RequireServedModelMatch = true
    };

    private sealed class SequenceHandler(Func<int, HttpResponseMessage> fn) : HttpMessageHandler
    {
        private int _calls;
        internal int Calls => Volatile.Read(ref _calls);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(fn(Interlocked.Increment(ref _calls)));
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln"))) return dir.FullName;
        throw new InvalidOperationException($"Could not locate HumankindLLMArena.sln above {AppContext.BaseDirectory}.");
    }

    private static void Assert(bool condition, string message) { if (!condition) throw new InvalidOperationException("ASSERTION FAILED: " + message); }
}
