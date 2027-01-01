using System.Net;
using System.Security.Cryptography;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunHeldFreshInputTests(Action<string, Action> run)
    {
        static string Digest(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
        var failed = new DateTimeOffset(2021, 2, 3, 4, 5, 6, TimeSpan.Zero);
        TurnMetaAndVictoryState Page(int tick) => new()
        {
            BridgeVersion = "0.6.20", GameId = "sample", LoadId = "same", Turn = 7, EmpireIndex = 1,
            NumberOfMajorEmpires = 3, EmpireGuid = 8, IsReady = false, IsAlive = true,
            SandboxFrame = 11, SeatObservationSequence = tick + 4, CapturedAtUtc = failed.AddTicks(tick)
        };
        DecisionViewStamp Point() => new(1, 7, 1, 11, 6, failed.AddTicks(2));
        static void Denied(Action action)
        {
            try { action(); }
            catch (InvalidDataException) { return; }
            throw new InvalidOperationException("An invalid fresh input passed.");
        }
        run("Held fresh decision accepts only the exact failed interactive input", () =>
        {
            string previous = Digest("old");
            var profile = new LlmEndpointProfile {ProviderName="XS"};
            LlmCallAuditRecord Row(int seat, int round, long number, bool success) => new()
            {
                Turn=7, EmpireIndex=seat, PhaseKind="Interactive", SubPhase=1, SubPhaseIndex=1,
                Round=round, CallIndexWithinTurn=round, CallSequence=number,
                TimestampUtc=success ? failed.AddSeconds(-1) : failed, Succeeded=success, ParseSucceeded=success,
                WireMatches=success, StreamRequested=false, HttpStatusCode=success ? 200 : 0,
                FinalTransportStage=success ? "Completed" : "AmbiguousPostSend", ReturnedToolDigests=[],
                RequestedModel=profile.Model, ReasoningEffort=profile.ReasoningEffort, MaxOutputTokens=profile.MaxOutputTokens,
                RequestSha256=success ? Digest("other") : previous, Attempts=1, TransportTraceVersion=1
            };
            LlmCallAuditRecord[] Rows() => [Row(1,1,6,true), Row(0,1,5,true), Row(1,2,7,false)];
            bool Accept(LlmCallAuditRecord[] rows) =>
                ArenaMatchRunner.HeldFailureBound(rows, profile, 1, 7, 2, 7, previous, failed);
            var intact = Rows();
            Assert(Accept(intact) && Accept(intact), "Inspection must not consume the failed request.");
            Assert(!Accept([]) && !Accept(intact[1..]) && !Accept([..intact, Row(0,2,8,true)]),
                "An incomplete or superseded failure must not authorize another send.");
            foreach (Action<LlmCallAuditRecord> change in new Action<LlmCallAuditRecord>[]
            {
                x => x.Turn++, x => x.EmpireIndex++, x => x.Round++, x => x.CallSequence--,
                x => x.CallIndexWithinTurn++, x => x.TimestampUtc = failed.AddTicks(1),
                x => x.TimestampUtc = failed.ToOffset(TimeSpan.FromHours(1)),
                x => x.PhaseKind = "WakeUp", x => x.SubPhase++, x => x.SubPhaseIndex++,
                x => x.RequestSha256 = Digest("different"), x => x.FinalTransportStage = "PreConnect",
                x => x.Attempts = 0, x => x.WireMatches = true, x => x.ResponseChars = 1, x => x.DecisionView = Point(),
                x => x.CommandCount = 1, x => x.ReturnedToolDigests = null, x => x.ReturnedToolDigests = [previous],
                x => x.RequestedModel = "other", x => x.ReasoningEffort = "other", x => x.MaxOutputTokens--,
                x => x.UsageReported = true, x => x.PromptTokens = 0, x => x.TotalTokens = 10
            })
            {
                var rows = Rows();
                change(rows[^1]);
                Assert(!Accept(rows), "A crossed input or reported usage cannot replace the approved loss.");
            }
        });

        run("Held fresh decision inspects the existing renderer and game modules without updating them", () =>
        {
            BridgeModulesDto Modules() => new()
            {
                Bridge=new string('a', 32), Simulation=new string('b', 32),
                Contracts=typeof(GameOverviewDto).Assembly.ManifestModule.ModuleVersionId.ToString("N")
            };
            var live = new GameOverviewDto {PluginVersion="0.6.20", IsInGame=true, Modules=Modules()};
            var health = new BridgeHealthDto {PluginVersion=live.PluginVersion, IsInGame=true,
                Modules=Modules(), Render=new() {Mode="ZeroRender"}};
            void Require(string mode) => ArenaMatchRunner.RequireHeldHealth(health, live, mode);
            Require("zerorender");
            Denied(() => Require("other"));
            Assert(health.Render.Mode=="ZeroRender", "An inspection must not repair the live configuration.");
            Denied(() => ArenaMatchRunner.RequireHeldHealth(null, live, ""));
            health.Modules.Simulation = new string('c', 32);
            Denied(() => Require("ZeroRender"));
            health.Modules = Modules();
            health.IsInGame = false;
            Denied(() => Require("ZeroRender"));
        });

        run("Held fresh decision requires a later observation from the same live player", () =>
        {
            var old = Digest("previous");
            HeldFirstSend Gate(int tick) => new(Page(tick), failed, 3, old, (_, _) => throw new InvalidOperationException());
            Denied(() => Gate(0));
            Denied(() => Gate(-1));
            var guard = Gate(1);
            Assert(guard.Fresh(Page(2)), "Same-frame captures can advance observation and time.");
            foreach (Action<TurnMetaAndVictoryState> change in new Action<TurnMetaAndVictoryState>[]
            {
                m => m.SeatObservationSequence = 5, m => m.CapturedAtUtc = failed.AddTicks(1),
                m => m.SeatObservationSequence = null, m => m.SandboxFrame--, m => m.Turn++,
                m => m.GameId = "other", m => m.LoadId = "new", m => m.EmpireIndex = 0,
                m => m.EmpireGuid++, m => m.IsReady = true, m => m.IsReady = null, m => m.IsAlive = false
            })
            {
                var wrong = Page(2);
                change(wrong);
                Denied(() => guard.Bind(wrong, 4, 1, Point()));
            }
            Denied(() => guard.Bind(Page(2), 3, 1, Point()));
            Denied(() => guard.Bind(Page(2), 5, 1, Point()));
            Denied(() => guard.Bind(Page(2), 4, 2, Point()));
            Denied(() => guard.Bind(Page(2), 4, 1, Point() with {SeatObservation=7}));
            guard.Bind(Page(2), 4, 1, Point());
            Denied(() => guard.Bind(Page(2), 4, 1, Point()));
        });

        foreach (string mode in new[] { "first", "preconnect", "uncertain", "same payload", "commit failure",
                     "local limit", "canceled", "old messages", "unbound clock", "ordinary" })
            run("Held fresh decision before send " + mode, () =>
            {
                var profile = new LlmEndpointProfile {ProviderName="XS",
                    MaxOutputTokens=PromptContextBudgetConfig.DefaultOutputReserveTokens, MaxRetries=2,
                    RequestTimeoutSeconds=1200, RequireServedModelMatch=true, Stream=false, ParallelToolCalls=true};
                List<LlmChatMessage> messages = [new(){Role="system", Content="test"}, new(){Role="user", Content="new reading"}];
                if (mode == "old messages") messages.Add(new(){Role="assistant", Content="old"});
                object[] tools = [new { type="function", function=new { name="inspect", description="sample" } }];
                string wire = OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profile, messages, false, tools, "auto", true);
                string previous = mode == "same payload" ? Digest(wire) : Digest("previous");
                int commits = 0;
                string? committed = null;
                var injected = new IOException("Synthetic local refusal");
                HttpResponseMessage Stop()
                {
                    Assert(commits == (mode == "ordinary" ? 0 : 1), "Authorization must precede HTTP.");
                    return new(HttpStatusCode.Conflict) {Content=new StringContent("")};
                }
                using var handler = new ProviderFixture(() => mode switch
                {
                    "preconnect" => throw new HttpRequestException(HttpRequestError.NameResolutionError),
                    "uncertain" => throw new IOException("Synthetic transport reset"),
                    _ => Stop()
                }, Stop);
                using var client = new OpenAiStreamingClient(handler, (_, _) => Task.CompletedTask);
                var guard = new HeldFirstSend(Page(1), failed, 3, previous, (digest, stamp) =>
                {
                    Assert(++commits == 1 && handler.Payloads.Count == 0 && stamp == Point() && digest == Digest(wire),
                        "Commit the exact new request and decision clock once before transport.");
                    if (mode == "commit failure") throw injected;
                    committed = digest;
                });
                if (mode != "unbound clock") guard.Bind(Page(2), 4, 1, Point());
                var limits = new EmpireTurnToolSession.SessionBudgetResolution(CliHost.PromptBudgetPolicy.Legacy80K,
                    profile.MaxOutputTokens, mode == "local limit" ? 1 : 10000, "EqualBudgetResearch");
                LlmStreamCallResult Send() => client.CompleteBudgetedAsync(profile, messages, new CancellationToken(mode == "canceled"),
                    tools, "auto", limits, 1_000_000, held:mode == "ordinary" ? null : guard).GetAwaiter().GetResult();
                if (mode is "same payload" or "old messages" or "unbound clock") Denied(() => Send());
                else if (mode == "commit failure")
                {
                    try { Send(); throw new InvalidOperationException("Commit failure was suppressed."); }
                    catch (IOException ex) when (ReferenceEquals(ex, injected)) { Denied(() => Send()); }
                }
                else if (mode == "canceled")
                {
                    try { Send(); throw new InvalidOperationException("Ignored cancellation."); }
                    catch (OperationCanceledException) { Assert(!guard.Committed, "Canceled send was authorized."); }
                }
                else
                {
                    var result = Send();
                    if (mode == "local limit") Assert(result.FinalTransportStage == "BudgetPreflight", "Budget gate skipped.");
                    else
                    {
                        int expected = mode == "preconnect" ? 2 : 1;
                        Assert(result.Attempts == expected && handler.Payloads.Count == expected &&
                            handler.Payloads.All(x => x == wire) && (mode == "ordinary" ? !guard.Committed :
                                guard.Committed && commits == 1 && committed == Digest(wire)),
                            "Fresh input altered the retry or send contract.");
                        if (mode == "uncertain") Assert(result.FinalTransportStage == "AmbiguousPostSend",
                            "An uncertain first POST must retain its original classification.");
                        if (mode != "ordinary") Denied(() => Send());
                        Assert(handler.Payloads.Count == expected, "Reused a consumed approval.");
                        return;
                    }
                }
                Assert(handler.Payloads.Count == 0 && !guard.Committed && commits == (mode == "commit failure" ? 1 : 0),
                    "Rejected input must never reach the transport.");
            });
    }
}
