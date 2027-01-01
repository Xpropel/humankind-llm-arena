using System.Net;
using System.Reflection;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private sealed class SurvivorCase312
    {
        internal readonly ArenaMatchConfig Policy = new()
        {
            PauseOnSoleSurvivor = true, EmpireCount = 4, PlayerSeats = [0, 1, 2, 3],
            RequireModelDecisions = true, EnableTacticalBattles = true, RequireManualBattles = true,
            MaxTurns = 12, FullHexSnapshotEveryNTurns = 1, MapDiskSyncMode = "Disabled"
        };
        internal readonly ArenaMatchRunner.Handoff Prep = new("fixture-hold", 2, "fixture");
        internal readonly GameOverviewDto Played, Next, Initial, Probe, Full;
        internal readonly TurnBarrierStatusDto Barrier;
        internal readonly EmpireCompleteHumanView Player;
        internal readonly ArenaMatchRunner.SeatOpening Opening;
        internal int[] Controllers = [0, 1, 2, 3];
        internal List<int> Assigned = [0, 1, 2, 3];
        internal ArenaMatchRunner.SurvivorWindow Prior => new(Played, Next, Controllers);

        internal void Stamp(GameOverviewDto g)
        {
            g.CapturedAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(g.ReadFrame());
            g.Session = new()
            {
                PreparationId = Prep.Id, PreparationState = "Held", PreparationTurn = Prep.Turn,
                PreparationStopTurn = Policy.MaxTurns + 1, Turn = g.ReadTurn()
            };
        }

        internal static void BindPlayer(EmpireCompleteHumanView v)
        {
            var m = v.Meta;
            m.EmpireGuid = (ulong)m.EmpireIndex + 1;
            m.GlobalEndGameStatus = "LastTurn";
            m.SandboxStateName = "SandboxState_TurnMain";
            m.EndGame = new() { EndGameStatus = "LastTurn", DefinitionName = "EndGameDefinition_LastHumanStanding" };
        }

        internal SurvivorCase312()
        {
            using var feed = new SeatFeed293 { Dead = [0, 1, 3] };
            GameOverviewDto At(int frame, int turn = 3)
            {
                feed.Frame = frame;
                var g = feed.Sample();
                g.Turn = turn;
                Stamp(g);
                return g;
            }
            Played = At(5, 2);
            Played.MajorEmpires[1].IsAlive = true;
            Played.EndGameStatus = "NotEnded";
            Next = At(9);
            Initial = At(10);
            Probe = At(11);
            Full = At(12);
            Player = LifeView();
            Player.Meta.EmpireIndex = 2;
            Player.Meta.NumberOfMajorEmpires = 4;
            Player.Meta.SandboxFrame = Full.ReadFrame();
            Player.Meta.CapturedAtUtc = Full.CapturedAtUtc;
            Player.Meta.IsReady = false;
            BindPlayer(Player);
            Barrier = LifeState(false);
            Barrier.SnapshotReadable = true;
            Barrier.Config.LlmControlledEmpireIndices = [.. Controllers];
            Barrier.Empires = Controllers.Select(seat => new TurnBarrierEmpireStateDto
            {
                EmpireIndex = seat, IsAlive = seat == 2, IsEngineReady = false, IsLlmControlled = true
            }).ToList();
            Opening = new(Full, new() { [2] = Player }, [Full.MajorEmpires[2]], Barrier);
        }

        internal string? Reason() => ArenaMatchRunner.SoleSurvivorReason(Policy, Prep, Prior, Initial, Probe, Opening, Assigned);

        internal void Omit(int seat)
        {
            Policy.PlayerSeats = null;
            Controllers = Controllers.Where(i => i != seat).ToArray();
            Assigned.Remove(seat);
            Barrier.Config.LlmControlledEmpireIndices.Remove(seat);
            Barrier.Empires[seat].IsLlmControlled = false;
        }
    }

    // Run the real compact and full player opening against an in-memory transport.
    // Optional observer images are deliberately unavailable.
    private sealed class SurvivorTransport312(SeatFeed293 feed) : DelegatingHandler(feed)
    {
        internal int ObserverReads;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            Assert(req.Method == HttpMethod.Get, "The boundary must be read-only.");
            string path = req.RequestUri!.AbsolutePath;
            if (path == "/api/v1/spectator/god-view")
            {
                ObserverReads++;
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            }
            var reply = await base.SendAsync(req, ct);
            if (path.EndsWith("/human-view", StringComparison.Ordinal))
            {
                using var content = reply.Content;
                var v = JsonSerializer.Deserialize<EmpireCompleteHumanView>(await content.ReadAsStringAsync(ct))!;
                SurvivorCase312.BindPlayer(v);
                reply.Content = new StringContent(JsonSerializer.Serialize(v));
            }
            return reply;
        }
    }

    private static void SurvivorBoundary312Tests(Action<string, Action> run)
    {
        const string tag = "R312Survivor ";
        static void Reject(params Action<SurvivorCase312>[] edits)
        {
            foreach (var edit in edits)
            {
                var f = new SurvivorCase312();
                edit(f);
                Assert(f.Reason() == null, "Invalid survivor observation in " + edit.Method.Name);
            }
        }

        run(tag + "disabled by default and absent from old settings", () =>
        {
            var old = JsonSerializer.Deserialize<ArenaMatchConfig>("{}")!;
            Assert(!old.PauseOnSoleSurvivor &&
                !JsonSerializer.Serialize(old.CreateRedactedClone()).Contains("PauseOnSoleSurvivor", StringComparison.Ordinal) &&
                new SurvivorCase312().Policy.CreateRedactedClone().PauseOnSoleSurvivor,
                "The opt-in was lost or changed a legacy manifest.");
            Reject(f => f.Policy.PauseOnSoleSurvivor = false, f => f.Policy.RequireModelDecisions = false,
                f => f.Policy.ResumeOnOfficialDeepSeek = true, f => f.Policy.EnableTacticalBattles = false,
                f => f.Policy.MaxSubPhasesPerTurn = 1, f => f.Policy.MaxTurns = 2);
        });

        run(tag + "last playable turn and ordinary turn require explicit life, never a victory", () =>
        {
            var f = new SurvivorCase312();
            Assert(f.Reason()?.Contains("Sole living major E2 of 4", StringComparison.Ordinal) == true, "LastTurn was discarded.");
            f.Next.EndGameStatus = f.Initial.EndGameStatus = f.Probe.EndGameStatus = f.Full.EndGameStatus =
                f.Player.Meta.GlobalEndGameStatus = f.Player.Meta.EndGame.EndGameStatus = "NotEnded";
            f.Full.MajorEmpires[2].CityCount = 0;
            f.Player.Meta.IsEliminationCountdownActive = true;
            Assert(f.Reason() != null, "An active countdown was treated as death.");
            Reject(f => f.Full.EndGameStatus = "EndGame", f => f.Initial.EndGameStatus = "",
                f => f.Probe.EndGameStatus = "Unknown", f => f.Next.CurrentSandboxState = "SandboxState_GameOver",
                f => f.Full.CurrentSandboxState = "SandboxState_TurnFinish", f => f.Full.FinalScoreboard = new(),
                f => f.Next.FinalScoreboard = new(), f => f.Player.Meta.EndGame.FinalRankingsAvailable = true,
                f => f.Player.Meta.EndGame.IsInPostEndGame = true, f => f.Player.Meta.GlobalEndGameStatus = "EndGame");
        });

        run(tag + "a vassal with one city is still alive even with one sovereign", () =>
        {
            var f = new SurvivorCase312();
            foreach (var g in new[] { f.Next, f.Initial, f.Probe, f.Full })
            {
                g.MajorEmpires[1].IsAlive = true;
                g.MajorEmpires[1].CityCount = 1;
            }
            f.Barrier.Empires[1].IsAlive = true;
            f.Player.Meta.EndGame.LastHumanStanding = new()
                { SovereignMajorEmpireCount = 1, OnlyOneSovereignRemains = true };
            Assert(f.Reason() == null, "Sovereignty was counted as elimination.");
            f.Initial.MajorEmpires[1].IsAlive = f.Probe.MajorEmpires[1].IsAlive = f.Full.MajorEmpires[1].IsAlive = false;
            f.Barrier.Empires[1].IsAlive = false;
            Assert(f.Reason() != null, "A death after the metric boundary but before both reads was lost.");
            f.Probe.MajorEmpires[1].IsAlive = true;
            f.Initial.MajorEmpires[1].IsAlive = true;
            Assert(f.Reason() == null, "A first loss in the final read counted twice.");
        });

        run(tag + "an all-seat policy may omit only a previously dead handoff seat", () =>
        {
            var f = new SurvivorCase312();
            f.Omit(0);
            Assert(f.Reason() != null, "The prior dead seat was required to take control.");
            Reject(x => x.Omit(1), x => x.Omit(2), x => x.Policy.PlayerSeats = [1, 2, 3],
                x => x.Policy.PlayerSeats = [0, 2, 2, 3], x => x.Policy.EmpireCount = 3,
                x => x.Assigned.Remove(1), x => x.Controllers = [0, 2, 3],
                x => x.Barrier.Empires[0].IsLlmControlled = false,
                x => x.Barrier.Config.LlmControlledEmpireIndices.Remove(1));
        });

        run(tag + "complete matching rosters are mandatory through release and opening", () =>
        {
            Reject(f => f.Played.MajorEmpires.RemoveAt(3), f => f.Next.MajorEmpires[2].IsAlive = false,
                f => f.Initial.MajorEmpires[0].EmpireIndex = 1, f => f.Probe.MajorEmpires.RemoveAt(3),
                f => f.Probe.MajorEmpires[2].IsAlive = false, f => f.Full.MajorEmpires[3] = f.Full.MajorEmpires[0],
                f => f.Full.MajorEmpires[2].IsAlive = false, f => f.Barrier.Empires[1].IsAlive = true,
                f => f.Barrier.Empires[0].EmpireIndex = 1, f => f.Barrier.Empires.RemoveAt(3),
                f => f.Barrier.Empires[2].IsAlive = false, f => f.Barrier.SnapshotReadable = null,
                f => f.Barrier.SnapshotUnavailableReason = "Busy", f => f.Barrier.Config.HoldTurnUntilLlmReady = false,
                f => f.Barrier.ManualBattleWait.HookBound = false);
        });

        run(tag + "same frame needs a later publication, same load and current authority", () =>
        {
            var f = new SurvivorCase312();
            f.Probe.SandboxFrame = f.Full.SandboxFrame;
            Assert(f.Reason() != null, "Distinct publications on one frame were lost.");
            f.Probe.CapturedAtUtc = f.Full.CapturedAtUtc;
            Assert(f.Reason() == null, "One publication counted twice.");
            Reject(x => x.Played.LoadId = "different", x => x.Next.Turn = 7, x => x.Initial.GameId = "other",
                x => x.Probe.LoadId = "other", x => x.Probe.CapturedAtUtc = x.Full.CapturedAtUtc.AddTicks(1),
                x => x.Probe.CapturedAtUtc = x.Probe.CapturedAtUtc.ToOffset(TimeSpan.FromHours(1)),
                x => x.Full.PluginVersion = "other", x => x.Probe.PluginVersion = "other",
                x => x.Full.WorldWidth = 6, x => x.Barrier.Turn = 4, x => x.Barrier.SandboxFrame = 11,
                x => x.Barrier.GameId = "other", x => x.Barrier.LoadId = "new");
        });

        run(tag + "held control, complete player view and an unused turn are required", () =>
        {
            Reject(f => f.Initial.Session.PreparationId = "other", f => f.Full.Session.PreparationResultHeld = true,
                f => f.Probe.Session.LoadingScreenVisible = true, f => f.Full.Spectator.AllAiAutoPlay = false,
                f => f.Initial.Spectator = null!, f => f.Player.Meta.IsAlive = false,
                f => f.Player.Meta.EmpireIndex = 1, f => f.Player.Meta.BridgeVersion = "other",
                f => f.Player.Meta.IsReady = true, f => f.Player.Map.HexTilesIncluded = false,
                f => f.Player.UnavailableSections.Add("Domain1.Meta"), f => f.Full.MajorEmpires[2].IsReady = null,
                f => f.Barrier.Empires[2].IsEngineReady = true, f => f.Barrier.Empires[2].HasSubmittedEndTurnForCurrentTurn = true,
                f => f.Barrier.AllLlmEmpiresReady = true, f => f.Opening.Views.Clear());
        });

        run(tag + "real opening leaves the metric and unused pause receipt intact without an observer grid", () =>
            SurvivorOpening312(true));
        run(tag + "two live seats still open with the same read budget", () => SurvivorOpening312(false));
        SurvivorProof313Tests(run);
    }

    private static void SurvivorOpening312(bool one, bool delayed = false)
    {
        var f = new SurvivorCase312();
        var folder = Directory.CreateTempSubdirectory("survivor-boundary-");
        try
        {
            f.Policy.RunsOutputDirectory = folder.FullName;
            var rec = new MatchTelemetryRecorder(f.Policy);
            rec.UpdateGameMetadata(f.Played);
            rec.RecordPlayerOpening(f.Played, new Dictionary<int, EmpireCompleteHumanView>(),
                new() { BarrierEnabled = true, SandboxFrame = f.Played.SandboxFrame }, f.Policy, f.Prep.Id);
            if (!one) f.Next.MajorEmpires[1].IsAlive = f.Initial.MajorEmpires[1].IsAlive = true;
            if (delayed) f.Next.MajorEmpires[1].IsAlive = true;
            rec.RecordTurnMetrics(2, 1, f.Played, 0, 0, 0, f.Played, f.Next);
            foreach (var file in new[] { "scenario_reference.json", "llm_calls.jsonl", "tool_calls.jsonl", "action_audit.jsonl" })
                File.WriteAllText(Path.Combine(rec.RunDirectory, file), "{}");
            var feed = new SeatFeed293 { Dead = one ? [0, 1, 3] : [0, 3], EditFrame = f.Stamp };
            using var transport = new SurvivorTransport312(feed);
            using var bridge = new BridgeApiClient(new HttpClient(transport, false) { BaseAddress = new Uri("http://fixture.invalid/") });
            bridge.BindLiveMatch(f.Initial);
            bridge.BindPlayerTurn(3);
            var runner = new ArenaMatchRunner(f.Policy, bridge, null!, null!) { Prepared = f.Prep };
            var history = (Dictionary<int, IncomingDemandProjector>)typeof(ArenaMatchRunner)
                .GetField("_proposalHistory", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(runner)!;
            foreach (int i in f.Controllers) history.Add(i, new());
            var opened = runner.CaptureTurnOpeningAsync(rec, f.Initial, f.Assigned, f.Controllers, false, false,
                false, 1, default, f.Prior).GetAwaiter().GetResult();
            string path = rec.RunDirectory;
            Assert(feed.Overviews == 2 && feed.Registers == 1 && feed.FullViews == (one ? 1 : 2) &&
                transport.ObserverReads == 2 && feed.Posts.Count == 0, "Unexpected read or order.");
            Assert(Directory.Exists(Path.Combine(path, "turns", "turn_0003")) == !one &&
                !File.Exists(Path.Combine(path, "operator_control", "turn_0003.json")) &&
                File.Exists(TrialBoundaryPause.FileName(path, 3)) == one &&
                (opened.PauseReason != null) == one, "Published a paused opening or skipped a living seat.");
            if (!one) return;
            rec.FinalizeRun("Paused", opened.PauseReason!);
            var saved = JsonSerializer.Deserialize<MatchManifestRecord>(File.ReadAllBytes(Path.Combine(path, "match_manifest.json")))!;
            var proof = TrialBoundaryPause.Read(path, saved, f.Prep.Id, 2, opened.Game, f.Controllers);
            var metric = JsonSerializer.Deserialize<TurnMetricLine>(File.ReadLines(Path.Combine(path, "turn_metrics.jsonl")).Single())!;
            Assert(SurvivorPauseProof.Review(saved, proof, metric) == 2 &&
                metric.Following!.Empires.Count(x => x.IsAlive) == (delayed ? 2 : 1) &&
                saved.LatestStandings.Count(x => x.IsAlive) == (delayed ? 2 : 1) &&
                JsonSerializer.SerializeToElement(proof).EnumerateObject().Count() == 9,
                "The manifest lost the survivor observation or rewrote the original boundary.");
            var continuation = new TrialReplies(3, [2], [], 0, 0, 0, proof.GameId, proof.LoadId,
                proof.PreparationId, 2, 13, proof.NextFrame) { Controllers = f.Controllers, Boundary = proof };
            Assert(proof.NextFrame == f.Next.SandboxFrame && proof.NextFrame < opened.Game.ReadFrame() &&
                saved.Status == "Paused" && !saved.ConfirmedGameEnd && saved.GameResult == null &&
                saved.LastRecordedTurn == 2 && saved.TotalTurnsCompleted == 1 && saved.TotalLlmCalls == 0 &&
                continuation.Matches(opened.Game, opened.Authority!, f.Policy),
                "The pause fabricated a result, changed the metric clock or blocked continuation.");
        }
        finally { folder.Delete(true); }
    }
}
