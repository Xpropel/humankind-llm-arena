using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunLivePlayerAuditTests(Action<string, Action> Run)
    {
        static BridgeHealthDto Health(bool playing = true) => new()
        {
            Status = "ok", PluginVersion = ArenaRelease.Current, IsInGame = playing,
            Session = new()
            {
                RuntimeState = playing ? "RuntimeState_InGame" : "RuntimeState_OutGame",
                SandboxStarted = playing, LastSessionAction = "None"
            }
        };

        static GameOverviewDto Overview(int turn, int frame, int count = 2) => new()
        {
            PluginVersion = ArenaRelease.Current, GameId = "private-match", LoadId = "test-load", IsInGame = true,
            WorldWidth = 10, WorldHeight = 10, WorldWrap=false, Turn = turn, SandboxFrame = frame,
            NumberOfMajorEmpires = count, Spectator = new() { AllAiAutoPlay = true },
            MajorEmpires = Enumerable.Range(0, count).Select(i => new EmpireSummaryDto
            {
                EmpireIndex = i, IsAlive = true, EmpireName = "other-empire", MoneyStock = 90999
            }).ToList()
        };

        static EmpireCompleteHumanView Frame(GameOverviewDto game, int seat)
        {
            var v = new EmpireCompleteHumanView();
            var m = v.Meta;
            m.GameId = game.GameId;
            m.LoadId = game.LoadId;
            m.EmpireIndex = seat;
            m.EmpireGuid = 100UL + (ulong)seat;
            m.EmpireName = "own-private-name";
            m.NumberOfMajorEmpires = game.ReadSeatCount();
            m.Turn = game.ReadTurn();
            m.SandboxFrame = game.ReadFrame();
            m.WorldWidth = game.WorldWidth ?? throw new InvalidDataException();
            m.WorldHeight = game.WorldHeight ?? throw new InvalidDataException();
            m.BridgeVersion = game.PluginVersion;
            m.IsAlive = true;
            m.KnownFameStandings.Add(new() { EmpireIndex = seat, IsSelf = true, EmpireName = m.EmpireName });
            v.Map.HexTilesIncluded = true;
            v.Map.TotalWorldTiles = 100;
            v.Map.ExploredTileCount = v.Map.VisibleTileCount = 1;
            v.Map.ExploredHexTiles.Add(new() { TileIndex = seat, Column = seat, VisibilityState = "LiveVisible" });
            v.Economy.MoneyStock = seat + game.Turn;
            v.Military.OwnArmies.Add(new()
            {
                ArmyGuid = 202UL + (ulong)seat, OwnerEmpireIndex = seat, TileIndex = seat,
                Units = new() { new() { UnitGuid = 303UL + (ulong)seat, Experience = game.Turn, DefinitionName = "Tribe" } }
            });
            return v;
        }

        static void Sample(ScriptedObservations script, GameOverviewDto game,
            Action<EmpireCompleteHumanView>? changeFirst = null)
        {
            script.Add(Health());
            script.Add(game);
            for (int seat = 0; seat < game.NumberOfMajorEmpires; seat++)
            {
                var view = Frame(game, seat);
                if (seat == 0) changeFirst?.Invoke(view);
                script.Add(view);
            }
        }

        static string Audit(ScriptedObservations script, bool pass, params string[] options)
        {
            using var bridge = new BridgeApiClient(new HttpClient(script) { BaseAddress = new Uri("http://test.invalid") });
            using var log = new StringWriter();
            int code = LivePlayerAudit.CheckAsync(bridge, options, log, CancellationToken.None, 0)
                .GetAwaiter().GetResult();
            var report = log.ToString();
            Assert((code == 0) == pass && report.Contains("PASS") == pass, "Audit result mismatch: " + report);
            Assert(!report.Contains("private-match") && !report.Contains("other-empire") &&
                !report.Contains("own-private-name") && !report.Contains("90999"), "Audit must report counts only.");
            return report;
        }

        Run("Live audit takes one fresh overview and reads all seats from that capture and counts only complete, advancing turns", () =>
        {
            var script = new ScriptedObservations();
            Sample(script, Overview(2, 20));
            script.Add(Health());
            script.Add(Overview(2, 21));
            Sample(script, Overview(3, 30), v => v.Meta.Turn = 4);
            Sample(script, Overview(4, 40));
            string log = Audit(script, true, "--require-next-turn", "--samples", "2", "--timeout", "30");
            Assert(log.Contains("sample 2/2 T4") && log.Contains("E0=2, E1=2") && log.Contains("unit panels=2") &&
                script.Replies.Count == 0 && script.Requests.All(r => r is "GET /api/v1/health" or
                    "GET /api/v1/game/overview?fresh=true" or
                    "GET /api/v1/empires/0/human-view?includeHexes=true&fresh=false" or
                    "GET /api/v1/empires/1/human-view?includeHexes=true&fresh=false"), "No spectator data or orders.");
        });

        Run("Optional model-facing tool checks report only counts and call no order endpoint", () =>
        {
            var script = new ScriptedObservations();
            var game = Overview(2, 20);
            Sample(script, game, v => v.Military.OwnArmies.Clear());
            // Both seats have no unit to inspect. Use empty own lists to exercise the base probes.
            var raw = script.Replies.Last();
            var other = Frame(game, 1);
            other.Military.OwnArmies.Clear();
            raw.Content = new StringContent(System.Text.Json.JsonSerializer.Serialize(other));
            script.Add(game);
            var report = Audit(script, true, "--samples", "1", "--check-tools");
            Assert(script.Requests.Count == 9 && script.Requests.All(r => r.StartsWith("GET ", StringComparison.Ordinal)),
                "The two-seat audit must use only the nine scheduled player reads.");
            // Each living seat has six base panels, including cultures, and one atlas in this fixture.
            Assert(report.Contains("tool reads=14, unit evaluations=0, city reads=0") &&
                report.Contains("living=2, expected culture denials=0"), "Living seats must pass all fourteen tool reads.");
        });

        Run("Live audit waits for the first world and discards split frames across seats", () =>
        {
            var script = new ScriptedObservations();
            script.Add(Health());
            script.Add(new GameOverviewDto { PluginVersion = ArenaRelease.Current, IsInGame = false });
            Sample(script, Overview(2, 20), v => v.Meta.SandboxFrame = 21);
            Sample(script, Overview(2, 22));
            string log = Audit(script, true, "--samples", "1");
            Assert(log.Contains("frame=22") && !log.Contains("frame=21") && script.Replies.Count == 0,
                "A pre-game overview and a group spanning two frames are not accepted samples.");

            script = new();
            Sample(script, Overview(2, 20));
            script.Add(Health());
            script.Add(new GameOverviewDto { PluginVersion = ArenaRelease.Current, IsInGame = false });
            Sample(script, Overview(2, 22));
            Audit(script, false);
            Assert(script.Replies.Count == 4, "Never continue a bound audit across a missing world.");
        });

        Run("Live audit ignores a repeated frame, rejects changed games and requires a complete world", () =>
        {
            var script = new ScriptedObservations();
            Sample(script, Overview(2, 20));
            Sample(script, Overview(2, 20));
            Sample(script, Overview(2, 21));
            Assert(Audit(script, true).Contains("E0=0, E1=0") && script.Replies.Count == 0, "Ignore identical stamps.");
            script = new();
            Sample(script, Overview(2, 20));
            var other = Overview(3, 30);
            other.GameId = "replacement";
            script.Add(Health());
            script.Add(other);
            Audit(script, false);
            script = new();
            script.Add(Health());
            script.Add(Overview(1, 1, 0));
            Audit(script, false, "--samples", "1");
        });

        Run("Live audit rejects seat mixups, incomplete maps, hidden troops, improvements and private messages", () =>
        {
            void Reject(Action<EmpireCompleteHumanView> edit)
            {
                var script = new ScriptedObservations();
                Sample(script, Overview(2, 20), edit);
                Audit(script, false, "--samples", "1");
            }
            Reject(v => v.Meta.EmpireIndex = 1);
            var stale = new ScriptedObservations();
            stale.Add(Health());
            stale.Add(Overview(2, 20));
            stale.Add(Frame(Overview(2, 19), 0));
            stale.Add(Frame(Overview(2, 19), 1));
            Assert(Audit(stale, false, "--samples", "1").Contains("Stale or incomplete"),
                "Both replies must be at least as recent as the overview.");
            Reject(v => v.Meta.WorldSeed = 99);
            Reject(v => {v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.WorldSeed = 0;});
            Reject(v => v.Meta.BridgeVersion = "0.6.12");
            Reject(v => v.Map.HexTilesIncluded = false);
            Reject(v => v.UnavailableSections.Add("Economy"));
            Reject(v => v.Military.VisibleForeignArmies.Add(new() { OwnerEmpireIndex = 1, TileIndex = 88 }));
            Reject(v => v.IncomingTelegrams.Add(new() { SenderEmpireIndex = 3, RecipientEmpireIndex = 1 }));
            Reject(v =>
            {
                v.Map.VisibleTileCount = 0;
                var hex = v.Map.ExploredHexTiles.Single();
                hex.VisibilityState = "Detected";
                hex.BorderDistance = -1;
                hex.DistrictName = "hidden";
            });
        });

        Run("Live model input rejects leaked fog identifiers and road flags before rendering", () =>
        {
            foreach (var apply in new Action<HexTileCompleteState>[]
            {
                h => h.VisibleArmyGuid = 111, h => h.VisibleSquadronGuid = 222,
                h => h.CollectibleIndex = 0, h => h.BattleUnitIndex = 0, h => h.NodeFlags = "Stoppable, MovingOnRoad",
                h => h.MovementCost = 1, h => h.BorderDistance = 0, h => h.DistrictName = "hidden"
            })
            {
                var view = Frame(Overview(2, 20), 0);
                var tile = view.Map.ExploredHexTiles.Single();
                tile.VisibilityState = "ExploredFogged";
                tile.BorderDistance = -1;
                view.Map.VisibleTileCount = 0;
                PlayerViewBoundary.Check(view, 0, "private-match", 2);
                apply(tile);
                bool rejected = false;
                try { PlayerViewBoundary.Check(view, 0, "private-match", 2); }
                catch (InvalidDataException) { rejected = true; }
                Assert(rejected, "Private map data must never reach the real player path.");
            }
        });

        Run("Live audit can request one new AI match only from an explicitly authorized idle menu", () =>
        {
            var script = new ScriptedObservations();
            script.Add(Health(false));
            script.Add(new SessionActionResponseDto { Accepted = true });
            Sample(script, Overview(1, 1, 4));
            Audit(script, true, "--new-game", "--samples", "1");
            Assert(script.Requests.Where(r => r.StartsWith("POST")).SequenceEqual(
                new[] { "POST /api/v1/session/new-game" }), "No repeated session writes.");
            var legacy = Health(false);
            legacy.PluginVersion = "0.6.9";
            var pending = Health(false);
            pending.Session.LastSessionAction = "NewGameRequested";
            foreach (var blocked in new[] { Health(), legacy, pending })
            {
                script = new();
                script.Add(blocked);
                Audit(script, false, "--new-game");
                Assert(script.Requests.SequenceEqual(new[] { "GET /api/v1/health" }), "Fail before any write.");
            }
        });
    }
}
