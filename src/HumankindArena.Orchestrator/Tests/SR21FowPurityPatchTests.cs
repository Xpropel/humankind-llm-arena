using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-21 HTTP 499 burst ride-through tests (SR20r2-P1-2):
/// - SR21-499-1: OpenAiStreamingClient retries HTTP 499 with MaxRetries=8 and widened tail backoff {2,5,12,25,45,60,60}s
/// - SR21-499-2: Live profiles carry symmetric MaxRetries=8 across all 15 entries while pinned defaults/examples remain unchanged
/// </summary>
public static class SR21FowPurityPatchTests
{
    private static readonly int[] ExpectedBackoffSeconds = { 2, 5, 12, 25, 45, 60, 60 };

    public static void Register(Action<string, Action> run)
    {
        run("SR21-499-1: MaxRetries=8 rides through 7x HTTP 499 with widened tail backoff and exhausts cleanly at 8", () =>
        {
            const string okBody = """{"id":"r499x8","model":"qwen4-max","choices":[{"index":0,"message":{"role":"assistant","content":"ok"},"finish_reason":"stop"}],"usage":{"prompt_tokens":10,"completion_tokens":2}}""";
            var prof = new LlmEndpointProfile
            {
                BaseUrl = "https://fixture.invalid/v1", ProviderName = "XS", Model = "qwen4-max",
                ApiKey = "test-only", ReasoningEffort = "xhigh", MaxOutputTokens = 262144,
                Stream = false, MaxRetries = 8, RequestTimeoutSeconds = 720, RequireServedModelMatch = true
            };
            var msgs = new List<LlmChatMessage> { new() { Role = "user", Content = "ping" } };
            var expectedWaits = ExpectedBackoffSeconds.Select(s => TimeSpan.FromSeconds(s)).ToArray();

            // Verify RetryDelay schedule including clamped tail and Retry-After overflow
            var now = DateTimeOffset.UtcNow;
            for (int attempt = 1; attempt <= ExpectedBackoffSeconds.Length; attempt++)
            {
                Assert(OpenAiStreamingClient.RetryDelay(attempt, null, now, 720) == TimeSpan.FromSeconds(ExpectedBackoffSeconds[attempt - 1]),
                    $"Unexpected RetryDelay for attempt {attempt}.");
            }
            Assert(OpenAiStreamingClient.RetryDelay(8, null, now, 720) == TimeSpan.FromSeconds(60) &&
                   OpenAiStreamingClient.RetryDelay(1, new RetryConditionHeaderValue(now.AddSeconds(800)), now, 720) == null,
                "Tail clamp or Retry-After cap mismatch.");

            // (a) 7x HTTP 499 -> 200 succeeds on attempt 8 with identical payloads and zero 499 body reads
            bool bodyReadOk = false;
            var waitsOk = new List<TimeSpan>();
            var repliesOk = Enumerable.Range(0, 7)
                .Select(_ => (Func<HttpResponseMessage>)(() => new HttpResponseMessage((HttpStatusCode)499) { Content = new NoReadHttpContent(() => bodyReadOk = true) }))
                .Concat(new Func<HttpResponseMessage>[] { () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(okBody, Encoding.UTF8, "application/json") } })
                .ToArray();
            var handlerOk = new StatusQueueHandler(repliesOk);
            using (var client = new OpenAiStreamingClient(handlerOk, (d, _) => { waitsOk.Add(d); return Task.CompletedTask; }))
            {
                var r = client.CompleteAsync(prof, msgs, CancellationToken.None).GetAwaiter().GetResult();
                Assert(r.Succeeded && r.HttpStatusCode == 200 && r.Attempts == 8 &&
                       r.PriorHttpStatuses.SequenceEqual(Enumerable.Repeat(499, 7)) && !bodyReadOk &&
                       handlerOk.Payloads.Count == 8 && handlerOk.Payloads.Distinct(StringComparer.Ordinal).Count() == 1 &&
                       waitsOk.SequenceEqual(expectedWaits),
                    "7x HTTP 499 -> 200 must recover on attempt 8 with exact widened backoff and zero body reads.");
            }

            // (b) 8x HTTP 499 exhausts cleanly at Attempts=8 with empty outputs
            bool bodyReadEx = false;
            var waitsEx = new List<TimeSpan>();
            var repliesEx = Enumerable.Range(0, 8)
                .Select(_ => (Func<HttpResponseMessage>)(() => new HttpResponseMessage((HttpStatusCode)499) { Content = new NoReadHttpContent(() => bodyReadEx = true) }))
                .ToArray();
            var handlerEx = new StatusQueueHandler(repliesEx);
            using (var client = new OpenAiStreamingClient(handlerEx, (d, _) => { waitsEx.Add(d); return Task.CompletedTask; }))
            {
                var r = client.CompleteAsync(prof, msgs, CancellationToken.None).GetAwaiter().GetResult();
                Assert(!r.Succeeded && r.HttpStatusCode == 499 && r.Attempts == 8 &&
                       r.PriorHttpStatuses.SequenceEqual(Enumerable.Repeat(499, 7)) &&
                       r.FinalTransportStage == "HttpStatus" && r.ErrorMessage == "HTTP 499" &&
                       r.ToolCalls.Count == 0 && r.RawResponseJson.Length == 0 &&
                       r.Content.Length == 0 && r.ReasoningContent == null &&
                       !bodyReadEx && handlerEx.Payloads.Count == 8 &&
                       waitsEx.SequenceEqual(expectedWaits),
                    "8x HTTP 499 must exhaust cleanly at attempt 8 with empty outputs.");
            }
        });

        run("SR21-499-2: Live profiles set symmetric MaxRetries=8 while pinned example and default stay untouched", () =>
        {
            string root = FindRepoRoot();
            string secretPrefix = "sk-" + "st-";
            string legacyTag = "10" + "17";
            string[] liveProfiles =
            {
                "docs/sr12_scenarios/profiles/highcap_700k_default.json",
                "docs/sr12_scenarios/profiles/xover_armA.json",
                "docs/sr12_scenarios/profiles/xover_armB.json"
            };
            int checkedEntries = 0;
            foreach (string rel in liveProfiles)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] rawBytes = File.ReadAllBytes(full);
                Assert(!(rawBytes.Length >= 3 && rawBytes[0] == 0xEF && rawBytes[1] == 0xBB && rawBytes[2] == 0xBF),
                    rel + " must not have a UTF-8 BOM.");
                string raw = Encoding.UTF8.GetString(rawBytes);
                Assert(!raw.Contains('\r') && !raw.Contains(secretPrefix, StringComparison.Ordinal) &&
                       !raw.Contains(legacyTag, StringComparison.Ordinal),
                    rel + " violated LF/secret/legacy hygiene.");
                int lines = raw.Split('\n').Length - (raw.EndsWith('\n') ? 1 : 0);
                Assert(lines <= 200, $"{rel} exceeded 200L cap ({lines}).");

                var cfg = ArenaMatchConfig.LoadFromFile(full);
                Assert(cfg.DefaultModelProfile.MaxRetries == 8, rel + " DefaultModelProfile.MaxRetries must be 8.");
                checkedEntries++;
                for (int seat = 0; seat < 4; seat++)
                {
                    Assert(cfg.ResolveProfileForEmpire(seat).MaxRetries == 8, $"{rel} seat {seat} MaxRetries must be 8.");
                    checkedEntries++;
                }
            }
            Assert(checkedEntries == 15, $"Expected 15 live profile MaxRetries entries, checked {checkedEntries}.");

            // Pinned defaults and MR28 example profile must remain untouched
            Assert(new LlmEndpointProfile().MaxRetries == 3, "LlmEndpointProfile.MaxRetries default must remain 3.");
            var mr28Example = ArenaMatchConfig.LoadFromFile(Path.Combine(root, "scripts", "profiles", "xs-dual-1214-qwen4.example.json"));
            for (int seat = 0; seat < 4; seat++)
                Assert(mr28Example.ResolveProfileForEmpire(seat).MaxRetries == 5, $"MR28 example seat {seat} must remain MaxRetries=5.");
        });
    }

    private sealed class StatusQueueHandler : HttpMessageHandler
    {
        private readonly Queue<Func<HttpResponseMessage>> _replies;
        internal readonly List<string> Payloads = new();

        internal StatusQueueHandler(params Func<HttpResponseMessage>[] replies) =>
            _replies = new Queue<Func<HttpResponseMessage>>(replies);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Payloads.Add(request.Content == null ? string.Empty : await request.Content.ReadAsStringAsync(ct));
            return _replies.Dequeue()();
        }
    }

    private sealed class NoReadHttpContent : HttpContent
    {
        private readonly Action _onRead;
        internal NoReadHttpContent(Action onRead) => _onRead = onRead;

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            _onRead();
            throw new InvalidOperationException("HTTP 499 body must not be read.");
        }

        protected override Task<Stream> CreateContentReadStreamAsync()
        {
            _onRead();
            throw new InvalidOperationException("HTTP 499 body must not be read.");
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 10;
            return true;
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException($"Could not locate HumankindLLMArena.sln above {AppContext.BaseDirectory}.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("ASSERTION FAILED: " + message);
    }
}
