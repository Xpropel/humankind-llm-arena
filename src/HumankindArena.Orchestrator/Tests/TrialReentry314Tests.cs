using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    // Use the ordinary in-memory seat transport. No claim, run directory, provider or game is created.
    private sealed class ReentryCase314 : IDisposable
    {
        internal readonly SeatFeed293 Feed;
        internal readonly GameOverviewDto Held;
        internal readonly ScenarioPlan Plan;
        internal readonly ArenaMatchConfig Policy = new SurvivorCase312().Policy;
        internal readonly BridgeApiClient Client;
        internal readonly string Id = Guid.NewGuid().ToString("N");
        internal ArenaMatchRunner.Handoff Prep => new(Id, 3, new string('A', 64));

        internal ReentryCase314(params int[] dead)
        {
            Plan = new()
            {
                SeatCount = 4, SourceTitle = "Synthetic boundary", TargetTurn = 3, SourceTurn = 3,
                Players = new() { Seats = [0, 1, 2, 3], ManualBattles = true, Turns = 10 },
                Require = SeatFeed293.All.Select(i => new SeatConditions { Seat = i, Alive = !dead.Contains(i) }).ToList()
            };
            Feed = new() { Dead = dead.ToHashSet(), EditFrame = Stamp };
            Held = Feed.Sample();
            Stamp(Held);
            Client = new BridgeApiClient(new HttpClient(Feed) { BaseAddress = new Uri("http://replay.invalid/") });
            Client.BindLiveMatch(Held);
            Client.BindPlayerTurn(3);
        }

        private void Stamp(GameOverviewDto g) => g.Session = new()
        {
            PreparationId = Id, PreparationState = "Held", PreparationTurn = 3, Turn = 3
        };

        internal TrialReentry? Check()
        {
            Plan.Validate();
            return TrialReentry.BeforeClaimAsync(Plan, Policy, Held, Id, Client, default).GetAwaiter().GetResult();
        }

        internal PreparedBranch Report(object rows) => PreparedBranch.FromReport(JsonSerializer.SerializeToElement(new
        {
            Schema = 2, FingerprintVersion = OpeningDecisions.Version, PreparationId = Id, Plan,
            Held.GameId, Held.LoadId, Held.Turn, ConditionsMet = true, Failures = Array.Empty<string>(),
            Prep.Fingerprint, Seats = rows
        }));

        public void Dispose() => Client.Dispose();
    }

    private static void TrialReentry314Tests(Action<string, Action> run)
    {
        const string tag = "R314Reentry ";
        static void Reject(Action call)
        {
            try { call(); }
            catch (InvalidDataException) { return; }
            throw new InvalidOperationException("An unverified full registration was admitted.");
        }
        static void RejectCases(params Action<ReentryCase314>[] changes)
        {
            foreach (var change in changes)
            {
                using var c = new ReentryCase314(2);
                change(c);
                Reject(() => c.Check());
                Assert(c.Feed.Posts.Count == 0, "A roster check sent an order.");
            }
        }

        run(tag + "all seats stay registered while only living IDs receive openings", () =>
        {
            foreach (int[] lost in new[] { new[] { 2 }, new[] { 1, 2 }, new[] { 0, 3 } })
            {
                using var c = new ReentryCase314(lost);
                var roster = c.Check() ?? throw new Exception("Missing full registration.");
                Assert(c.Feed.Registers == 1 && c.Feed.Overviews == 0, "Unexpected pre-claim reads.");
                var runner = new ArenaMatchRunner(c.Policy, c.Client, null!, null!) { Prepared = c.Prep, Reentry = roster };
                var registered = roster.Controllers(c.Policy, c.Prep, c.Held, null);
                var opened = runner.CaptureSeatOpeningAsync(c.Held, registered, SeatFeed293.All, true, false, default)
                    .GetAwaiter().GetResult();
                var models = opened.Living.Select(e => e.EmpireIndex).ToArray();
                Assert(registered.SequenceEqual(SeatFeed293.All) && models.SequenceEqual(SeatFeed293.All.Except(lost)) &&
                    opened.Views.Count == 4 && c.Feed.FullViews == 4 && !c.Plan.Check(opened.Views).Any() &&
                    runner.HandoffSeatsMatch(registered, models, opened.Game, opened.Views),
                    "An eliminated seat became a player, changed the opening or lost its original ID.");
                var selected = opened.Views.Where(p => models.Contains(p.Key)).ToDictionary();
                var register = c.Client.GetTurnBarrierStatusAsync(default).GetAwaiter().GetResult();
                PlayerControlAudit.Validate(opened.Game, register, selected, registered, c.Policy);
                var keys = JsonSerializer.SerializeToElement(PlayerControlAudit.HashViews(selected));
                Assert(keys.EnumerateArray().Select(x => x.GetProperty("Seat").GetInt32()).SequenceEqual(models) &&
                    TrialReplies.RosterMatches(opened.Game, register, c.Policy, registered.ToArray(), models) &&
                    c.Feed.Posts.Count == 0, "A living digest, controller or release identity changed.");
            }
        });

        run(tag + "old implicit, partial and fully live registrations use no additional request", () =>
        {
            using var all = new ReentryCase314();
            Assert(all.Check() == null && all.Feed.Registers == 0, "A normal full start changed.");
            using var partial = new ReentryCase314(2);
            partial.Policy.PlayerSeats = partial.Plan.Players!.Seats = [0, 1, 3];
            Assert(partial.Check() == null && partial.Feed.Registers == 0, "A partial request became full.");
            partial.Plan.Players = null;
            partial.Policy.PlayerSeats = null;
            Assert(partial.Check() == null && partial.Feed.Registers == 0, "An implicit request changed.");
            partial.Policy.PlayerSeats = [0, 1, 2, 3];
            Reject(() => partial.Check());
            Assert(partial.Feed.Registers == 0, "Configuration alone authorized reentry.");
        });

        run(tag + "no implicit loss declarations, partial registration or opening intervention", () =>
        {
            RejectCases(c => c.Plan.Require.Clear(), c => c.Plan.Require.RemoveAt(0), c => c.Plan.Require[2].Alive = null,
                c => c.Plan.Require[0].Alive = null, c => c.Plan.Require[1].Seat = 0,
                c => c.Plan.Players!.Seats = [0, 2, 3], c => c.Plan.Players!.Seats = [0, 2, 2, 3],
                c => c.Plan.SourceTurn = 2, c => c.Plan.SourceTurn = c.Plan.TargetTurn = 1, c => c.Plan.SourceTitle = "quick-save",
                c => c.Plan.Stocks.Add(new() { Seat = 0, Money = 3m }),
                c => c.Plan.Require[2].Alive = true, c => c.Plan.SeatCount = 3);
            using var sole = new ReentryCase314(0, 1, 2);
            using var empty = new ReentryCase314(0, 1, 2, 3);
            Reject(() => sole.Plan.Validate());
            Reject(() => empty.Plan.Validate());
        });

        run(tag + "unchanged explicit policy is required before the handoff", () =>
            RejectCases(c => c.Policy.EmpireCount = 3, c => c.Policy.PlayerSeats = [0, 1, 3],
                c => c.Policy.PlayerSeats = null, c => c.Policy.RequireManualBattles = false,
                c => c.Policy.EnableTacticalBattles = false, c => c.Policy.RequireModelDecisions = false,
                c => c.Policy.PauseOnSoleSurvivor = false, c => c.Policy.ResumeOnOfficialDeepSeek = true,
                c => c.Policy.MaxSubPhasesPerTurn = 1, c => c.Policy.MaxTurns = 2));

        run(tag + "life, held scope and native end state are independently checked", () =>
            RejectCases(c => c.Held.MajorEmpires[2].IsAlive = true, c => c.Held.MajorEmpires[3].IsAlive = false,
                c => { c.Held.MajorEmpires[2].IsAlive = true; c.Held.MajorEmpires[0].IsAlive = false; },
                c => c.Held.MajorEmpires.RemoveAt(2), c => c.Held.MajorEmpires[2].EmpireIndex = 3,
                c => c.Held.NumberOfMajorEmpires = 3, c => c.Held.Session.PreparationId = "different",
                c => c.Held.Session.PreparationResultHeld = true, c => c.Held.Session.PreparationStopTurn = 5,
                c => c.Held.Session.LoadingScreenVisible = true, c => c.Held.Session.PreparationState = "Other",
                c => c.Held.PluginVersion = "older", c => c.Held.SandboxFrame = null, c => c.Held.Turn = 4,
                c => c.Held.MajorEmpires[3].IsReady = null, c => c.Held.Spectator.AllAiAutoPlay = false,
                c => c.Held.EndGameStatus = "EndGame", c => c.Held.CurrentSandboxState = "SandboxState_GameOver",
                c => c.Held.FinalScoreboard = new()));

        run(tag + "never claim a busy, changed or partially released register", () =>
        {
            foreach (var edit in new Action<TurnBarrierStatusDto>[]
            {
                SeatFeed293.Busy, s => s.SnapshotReadable = null, s => s.SnapshotUnavailableReason = "busy",
                s => s.SandboxFrame = 9, s => s.Turn = 4, s => s.GameId = "other", s => s.LoadId = "other",
                s => s.Empires.RemoveAt(2), s => s.Empires[2].EmpireIndex = 3, s => s.Empires[2].IsAlive = true,
                s => s.Empires[2].IsLlmControlled = false, s => s.Empires[3].IsEngineReady = null,
                s => s.Empires[2].HasSubmittedEndTurnForCurrentTurn = true, s => s.Empires[1].IsEngineReady = true,
                s => s.Config.LlmControlledEmpireIndices = [0, 1, 3], s => s.Config.AutoDelegateActiveBattlesOnEndTurn = true,
                s => s.Config.HoldTurnUntilLlmReady = false, s => s.PreArmProof = new()
            })
                RejectCases(c => c.Feed.AtRegister = (_, state) => edit(state));
        });

        run(tag + "the original four-seat player group cannot be narrowed, swapped or borrowed", () =>
        {
            using var c = new ReentryCase314(2);
            var roster = c.Check() ?? throw new Exception("Missing full registration.");
            var runner = new ArenaMatchRunner(c.Policy, c.Client, null!, null!) { Prepared = c.Prep, Reentry = roster };
            var assigned = roster.Controllers(c.Policy, c.Prep, c.Held, null);
            var opened = runner.CaptureSeatOpeningAsync(c.Held, assigned, SeatFeed293.All, true, false, default)
                .GetAwaiter().GetResult();
            var frame = opened.Game;
            var pages = opened.Views;
            bool Matches() => runner.HandoffSeatsMatch(assigned, [0, 1, 3], frame, pages);
            Assert(Matches() && !runner.HandoffSeatsMatch(assigned, [0, 2, 3], frame, pages) &&
                !runner.HandoffSeatsMatch([0, 1, 3], [0, 1, 3], frame, pages), "Count alone authorized an opening.");
            pages[2].Meta.IsAlive = true;
            Assert(!Matches(), "Conflicting death accepted.");
            pages[2].Meta.IsAlive = false;
            pages[1].Meta.SandboxFrame++;
            Assert(!Matches(), "Mixed player frames accepted.");
            pages[1].Meta.SandboxFrame--;
            pages.Remove(2);
            Assert(!Matches(), "Missing dead player page accepted.");
        });

        run(tag + "the report names every original seat even on recovery", () =>
        {
            using var c = new ReentryCase314(2);
            var rows = c.Plan.Require.Select(r => new { r.Seat, Turn = 3, IsAlive = r.Alive }).ToArray();
            Assert(c.Report(rows).Reentry != null, "A verified operator roster was lost.");
            Reject(() => c.Report(rows.Take(3)));
            Reject(() => c.Report(rows.Append(rows[0])));
            Reject(() => c.Report(rows.Select(r => r.Seat == 2 ? r with { IsAlive = true } : r)));
            Reject(() => c.Report(rows.Select(r => r.Seat == 2 ? r with { IsAlive = null } : r)));
            Reject(() => c.Report(rows.Select(r => r.Seat == 2 ? r with { Turn = 4 } : r)));
            Reject(() => c.Report(rows.Select(r => r.Seat == 2 ? r with { Seat = 3 } : r)));
        });

        run(tag + "later deaths never replace a controller or authorize an earlier loss", () =>
        {
            using var c = new ReentryCase314(2);
            var roster = c.Check() ?? throw new Exception("Missing full registration.");
            var frame = c.Feed.Sample();
            frame.Turn = 4;
            frame.MajorEmpires[1].IsAlive = false;
            var registered = roster.Controllers(c.Policy, c.Prep, frame, [0, 1, 2, 3]);
            Assert(registered.SequenceEqual(SeatFeed293.All) && c.Policy.SelectPlayerSeats(frame).SequenceEqual([0, 3]),
                "A later loss caused renumbering.");
            Reject(() => roster.Controllers(c.Policy, c.Prep, frame, [0, 3]));
            Reject(() => roster.Controllers(c.Policy, c.Prep with { Turn = 4 }, frame, [0, 1, 2, 3]));
            frame.MajorEmpires[0].IsAlive = false;
            roster.RequireEligible(frame, false);
            frame.MajorEmpires[2].IsAlive = true;
            Reject(() => roster.RequireEligible(frame, false));
            frame.MajorEmpires[2].IsAlive = false;
            frame.LoadId = "another";
            Reject(() => roster.RequireEligible(frame, false));
        });

        run(tag + "a later sole survivor still needs the complete barrier and two readings", () =>
        {
            using var c = new ReentryCase314(0, 3);
            c.Held.SandboxFrame = c.Feed.Frame = 1;
            c.Held.CapturedAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(1);
            c.Held.EndGameStatus = "NotEnded";
            var roster = c.Check() ?? throw new Exception("Missing full registration.");
            var assigned = roster.Controllers(c.Policy, c.Prep, c.Held, null);
            var f = new SurvivorCase312();
            foreach (var frame in new[] { f.Played, f.Next, f.Initial, f.Probe, f.Full })
            {
                frame.Turn = frame.Session.Turn = frame == f.Played ? 3 : 4;
                frame.Session.PreparationId = c.Id;
                frame.Session.PreparationTurn = 3;
                roster.RequireEligible(frame, frame == f.Played);
            }
            f.Player.Meta.Turn = 4;
            f.Barrier.Turn = 4;
            string? Reason() => ArenaMatchRunner.SoleSurvivorReason(
                c.Policy, c.Prep, f.Prior, f.Initial, f.Probe, f.Opening, assigned);
            Assert(Reason() != null, "Full registration suppressed a verified survivor pause.");
            f.Probe.MajorEmpires[1].IsAlive = true;
            Assert(Reason() == null, "One reading was treated as two.");
            f.Probe.MajorEmpires[1].IsAlive = false;
            f.Barrier.Empires[0].IsLlmControlled = false;
            Assert(Reason() == null, "A dropped controller was ignored.");
        });
    }
}
