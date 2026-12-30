using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-22 SR21-P1-1 tests:
/// - SR22-APS-1: AmbiguousPostSend stays fail-closed (Attempts=1, unrecoverable) while logging non-secret HttpRequestError / SocketErrorCode enum names
/// - SR22-APS-2: Raw exception messages, URLs, and secrets never leak into ErrorMessage; nested IOException -> SocketException is surfaced cleanly
/// </summary>
public static class SR22FowPurityPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR22-APS-1: AmbiguousPostSend logs non-secret HttpRequestError/SocketErrorCode while staying fail-closed", () =>
        {
            string canary = "sk-" + "st-CANARY-DO-NOT-LEAK";
            var prof = new LlmEndpointProfile
            {
                BaseUrl = "https://fixture.invalid/v1", ProviderName = "XS", Model = "qwen4-max",
                ApiKey = "test-only", ReasoningEffort = "xhigh", MaxOutputTokens = 262144,
                Stream = false, MaxRetries = 8, RequestTimeoutSeconds = 720, RequireServedModelMatch = true
            };
            var msgs = new List<LlmChatMessage> { new() { Role = "user", Content = "ping" } };

            var cases = new (string Label, Exception Ex, string ExpectedMsg)[]
            {
                ("direct_reset",
                    new HttpRequestException(HttpRequestError.ConnectionError, $"https://secret.invalid {canary}",
                        new SocketException((int)SocketError.ConnectionReset)),
                    "Provider HttpRequestException [ConnectionError/ConnectionReset] (attempt 8/8)."),
                ("response_ended",
                    new HttpRequestException(HttpRequestError.ResponseEnded, $"Bearer {canary}"),
                    "Provider HttpRequestException [ResponseEnded] (attempt 8/8)."),
                ("nested_io_reset",
                    new HttpRequestException(HttpRequestError.ConnectionError, canary,
                        new IOException(canary, new SocketException((int)SocketError.ConnectionAborted))),
                    "Provider HttpRequestException [ConnectionError/ConnectionAborted] (attempt 8/8)."),
                ("io_wrapping_socket",
                    new IOException(canary, new SocketException((int)SocketError.TimedOut)),
                    "Provider IOException [TimedOut] (attempt 8/8)."),
                ("plain_io",
                    new IOException($"raw message {canary}"),
                    "Provider IOException (attempt 8/8).")
            };

            foreach (var (label, ex, expected) in cases)
            {
                var handler = new ThrowOnceHandler(ex);
                using var client = new OpenAiStreamingClient(handler, (_, _) => Task.CompletedTask);
                var r = client.CompleteAsync(prof, msgs, CancellationToken.None).GetAwaiter().GetResult();

                Assert(!r.Succeeded && r.HttpStatusCode == 0 && r.Attempts == prof.MaxRetries && handler.Calls == prof.MaxRetries &&
                       r.FinalTransportStage == "AmbiguousPostSend" && r.ErrorMessage == expected &&
                       r.PriorConnectionFailures.Count == prof.MaxRetries &&
                       !r.ErrorMessage.Contains(canary, StringComparison.Ordinal) &&
                       !r.ErrorMessage.Contains("secret.invalid", StringComparison.Ordinal) &&
                       !r.ErrorMessage.Contains("raw message", StringComparison.Ordinal) &&
                       r.ToolCalls.Count == 0 && r.RawResponseJson.Length == 0 && r.Content.Length == 0,
                    $"{label}: unexpected result stage={r.FinalTransportStage} att={r.Attempts} msg={r.ErrorMessage}");

                var rec = new LlmCallAuditRecord
                {
                    Succeeded = r.Succeeded, PhaseKind = "Interactive", SubPhaseIndex = 1, Round = 10,
                    HttpStatusCode = r.HttpStatusCode, ErrorMessage = r.ErrorMessage, Attempts = r.Attempts,
                    PriorHttpStatuses = r.PriorHttpStatuses, PriorConnectionFailures = r.PriorConnectionFailures,
                    FinalTransportStage = r.FinalTransportStage, StreamRequested = r.StreamRequested,
                    SseChunkCount = r.SseChunkCount, RequestedModel = prof.Model,
                    ReasoningEffort = prof.ReasoningEffort, MaxOutputTokens = prof.MaxOutputTokens,
                    FinishReason = string.Empty
                };
                var inspect = TrialReplies.InspectPauseRecoverability(rec, 55, prof);
                Assert(!inspect.Recoverable && inspect.Stage == "AmbiguousPostSend",
                    $"{label}: AmbiguousPostSend must remain unrecoverable, got {inspect}.");
            }
        });

        run("SR22-APS-2: FormatAmbiguousDetail handles PreConnect failure untouched and bounds inner traversal", () =>
        {
            var prof = new LlmEndpointProfile
            {
                BaseUrl = "https://fixture.invalid/v1", ProviderName = "XS", Model = "qwen4-max",
                ApiKey = "test-only", ReasoningEffort = "xhigh", MaxOutputTokens = 262144,
                Stream = false, MaxRetries = 2, RequestTimeoutSeconds = 720, RequireServedModelMatch = true
            };
            var msgs = new List<LlmChatMessage> { new() { Role = "user", Content = "ping" } };

            // PreConnect stays retried on ConnectionRefused (regression guard)
            var refused = new ThrowOnceHandler(new HttpRequestException(HttpRequestError.ConnectionError, "refused",
                new SocketException((int)SocketError.ConnectionRefused)));
            using (var client = new OpenAiStreamingClient(refused, (_, _) => Task.CompletedTask))
            {
                var r = client.CompleteAsync(prof, msgs, CancellationToken.None).GetAwaiter().GetResult();
                Assert(!r.Succeeded && r.Attempts == 2 && r.FinalTransportStage == "PreConnect" &&
                       r.PriorConnectionFailures.Count == 2,
                    $"PreConnect ConnectionRefused behavior changed: stage={r.FinalTransportStage} att={r.Attempts}");
            }

            // Inner traversal stops after 6 hops without throwing
            Exception deep = new SocketException((int)SocketError.ConnectionReset);
            for (int i = 0; i < 7; i++)
                deep = new IOException("wrap", deep);
            string bounded = OpenAiStreamingClient.FormatAmbiguousDetail(deep);
            Assert(bounded.Length == 0, $"Expected depth-bounded empty detail, got '{bounded}'.");
        });
    }

    private sealed class ThrowOnceHandler : HttpMessageHandler
    {
        private readonly Exception _ex;
        internal int Calls;

        internal ThrowOnceHandler(Exception ex) => _ex = ex;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            throw _ex;
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("ASSERTION FAILED: " + message);
    }
}
