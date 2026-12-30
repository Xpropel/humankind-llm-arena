using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-30 Ctrl+C CancellationToken propagation tests for OpenAiStreamingClient:
/// - SR30-CT-1: Pre-canceled token aborts before sending any HTTP request
/// - SR30-CT-2: In-flight SendAsync cancellation aborts immediately without retrying as RequestTimeout
/// - SR30-CT-3: Retry delay after RequestTimeout honors user CancellationToken immediately via real Task.Delay
/// - SR30-CT-4: Socket/IO exceptions racing with canceled token propagate OperationCanceledException (not PreConnect/AmbiguousPostSend)
/// - SR30-CT-5: Internal RequestTimeout without user cancellation still retries up to MaxRetries and reports RequestTimeout
/// - SR30-Hygiene: Pure LF, zero BOM, zero secrets, zero null-zero coalesce, and line caps
/// </summary>
public static class SR30FowPurityPatchTests
{
    private static readonly LlmEndpointProfile Profile = new()
    {
        BaseUrl = "https://fixture.invalid/v1", ProviderName = "XS", Model = "deepseek-v4.1-flash-1214",
        ApiKey = "test-only", MaxOutputTokens = 8192, Stream = false, MaxRetries = 3, RequestTimeoutSeconds = 60
    };

    private static readonly List<LlmChatMessage> Messages = new() { new() { Role = "user", Content = "ping" } };

    public static void Register(Action<string, Action> run)
    {
        run("SR30-CT-1: Pre-canceled CancellationToken throws OperationCanceledException before any HTTP POST", () =>
        {
            using var h = new ScriptedHandler((_, _) => throw new InvalidOperationException("Must not invoke HTTP."));
            using var client = new OpenAiStreamingClient(h);
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            AssertCanceled(() => client.CompleteAsync(Profile, Messages, cts.Token).GetAwaiter().GetResult(), "pre-canceled");
            Assert(h.Calls == 0, $"Expected 0 HTTP calls for pre-canceled token, got {h.Calls}.");
        });

        run("SR30-CT-2: User cancellation aborts in-flight SendAsync promptly without retrying as RequestTimeout", () =>
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var h = new ScriptedHandler(async (_, token) =>
            {
                entered.TrySetResult();
                await Task.Delay(TimeSpan.FromSeconds(30), token);
                return new HttpResponseMessage(HttpStatusCode.OK);
            });
            using var client = new OpenAiStreamingClient(h);
            using var cts = new CancellationTokenSource();
            var sw = Stopwatch.StartNew();
            var call = Task.Run(() => client.CompleteAsync(Profile, Messages, cts.Token));
            Assert(entered.Task.Wait(TimeSpan.FromSeconds(5)), "Handler was never entered.");
            cts.Cancel();
            AssertCanceled(() => call.GetAwaiter().GetResult(), "in-flight SendAsync");
            sw.Stop();
            Assert(h.Calls == 1 && sw.Elapsed < TimeSpan.FromSeconds(5),
                $"Expected prompt abort after 1 attempt, got calls={h.Calls}, elapsed={sw.Elapsed.TotalMilliseconds:F0}ms.");
        });

        run("SR30-CT-3: User cancellation aborts real Task.Delay retry backoff after RequestTimeout immediately", () =>
        {
            var timer=new TestProviderDeadline();
            var timedOutOnce = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var h = new ScriptedHandler((_, _) =>
            {
                timedOutOnce.TrySetResult();
                throw timer.Expire("simulated internal HTTP timeout");
            });
            using var client = new OpenAiStreamingClient(h,null,timer.Start);
            using var cts = new CancellationTokenSource();
            var sw = Stopwatch.StartNew();
            var call = Task.Run(() => client.CompleteAsync(Profile, Messages, cts.Token));
            Assert(timedOutOnce.Task.Wait(TimeSpan.FromSeconds(5)), "First timeout did not occur.");
            Task.Delay(50).GetAwaiter().GetResult();
            cts.Cancel();
            AssertCanceled(() => call.GetAwaiter().GetResult(), "RequestTimeout retry delay");
            sw.Stop();
            Assert(h.Calls == 1 && sw.Elapsed < TimeSpan.FromSeconds(5),
                $"Expected prompt cancel during backoff after 1 attempt, got calls={h.Calls}, elapsed={sw.Elapsed.TotalMilliseconds:F0}ms.");
        });

        run("SR30-CT-4: HttpRequestException or IOException racing with canceled token propagates OperationCanceledException", () =>
        {
            foreach (Exception ex in new Exception[]
            {
                new HttpRequestException("simulated abort", null, HttpStatusCode.InternalServerError),
                new IOException("simulated reset")
            })
            {
                using var cts = new CancellationTokenSource();
                using var h = new ScriptedHandler((_, _) => { cts.Cancel(); throw ex; });
                using var client = new OpenAiStreamingClient(h);
                AssertCanceled(() => client.CompleteAsync(Profile, Messages, cts.Token).GetAwaiter().GetResult(), ex.GetType().Name);
                Assert(h.Calls == 1, $"Expected 1 call when racing {ex.GetType().Name}, got {h.Calls}.");
            }
        });

        run("SR30-CT-5: Internal RequestTimeout without user cancel still retries MaxRetries and reports RequestTimeout", () =>
        {
            var timer=new TestProviderDeadline();
            using var h = new ScriptedHandler((_, _) => throw timer.Expire("simulated internal HTTP timeout"));
            using var client = new OpenAiStreamingClient(h, (_, _) => Task.CompletedTask,timer.Start);
            var res = client.CompleteAsync(Profile, Messages, CancellationToken.None).GetAwaiter().GetResult();
            Assert(!res.Succeeded && res.Attempts == 3 && h.Calls == 3 &&
                   res.HttpStatusCode == 0 && res.FinalTransportStage == "RequestTimeout" &&
                   res.ErrorMessage.StartsWith("Request timeout after ", StringComparison.Ordinal),
                $"Internal RequestTimeout regression: {res.Succeeded}/{res.Attempts}/{res.FinalTransportStage}/{res.ErrorMessage}");
        });

        run("SR30-Hygiene: Touched/new files satisfy pure LF, zero BOM, zero secrets, zero null-zero coalesce, and line caps", () =>
        {
            string root = FindRepoRoot(), secret = "sk-" + "st-", qq0 = "??" + " 0";
            foreach (var (rel, cap) in new[]
            {
                ("src/HumankindArena.Orchestrator/OpenAiStreamingClient.cs", 960),
                ("src/HumankindArena.Orchestrator/Tests/SR30FowPurityPatchTests.cs", 250)
            })
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), $"{rel} has UTF-8 BOM.");
                string raw = Encoding.UTF8.GetString(bytes);
                Assert(!raw.Contains('\r') && !raw.Contains(secret, StringComparison.Ordinal) &&
                       !raw.Contains(qq0, StringComparison.Ordinal), $"{rel} violated LF/secret/coalesce hygiene.");
                int lines = raw.Split('\n').Length - (raw.EndsWith('\n') ? 1 : 0);
                Assert(lines <= cap, $"{rel} has {lines}L (cap {cap}L).");
            }
        });
    }

    private sealed class ScriptedHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> fn) : HttpMessageHandler
    {
        private int _calls;
        internal int Calls => Volatile.Read(ref _calls);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref _calls);
            return fn(request, ct);
        }
    }

    private static void AssertCanceled(Action act, string label)
    {
        try { act(); }
        catch (OperationCanceledException) { return; }
        throw new InvalidOperationException($"ASSERTION FAILED: Expected OperationCanceledException for {label}.");
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln"))) return dir.FullName;
        throw new InvalidOperationException($"Could not locate HumankindLLMArena.sln above {AppContext.BaseDirectory}.");
    }

    private static void Assert(bool condition, string message) { if (!condition) throw new InvalidOperationException("ASSERTION FAILED: " + message); }
}
