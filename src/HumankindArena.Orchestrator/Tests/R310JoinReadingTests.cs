using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunJoinReading310Tests(Action<string, Action> run)
    {
        static EmpireCompleteHumanView Page(bool direct)
        {
            var v = FieldView(2);
            v.Meta.BridgeVersion = "0.6.20";
            v.Meta.IsAlive = true;
            v.Meta.SeatObservationSequence = 8;
            v.Meta.CapturedAtUtc = DateTimeOffset.UnixEpoch.AddMinutes(12);
            v.Military.VisibleForeignArmies.Clear();
            v.Map.ExploredHexTiles[2].VisibleArmyGuid = 0;
            v.Map.ExploredHexTiles[0].VisibleArmyGuid = 33;
            var a = v.Military.OwnArmies.Single();
            a.State = "Idle";
            a.UnitsTotalCount = a.Units.Count;
            a.OwnCondition = new() { OwnRosterVerified = true };
            a.Units.ForEach(u => { u.MovementRatio = 1; u.MovementRatioExact = 1; });
            var b = TacticalView(2).Military.ActiveBattles.Single();
            b.ViewerTurn.OwnContenderVerified = true;
            b.ViewerTurn.OwnGroupRole = "Attacker";
            b.ViewerTurn.VisibleReinforcementEdges = [1];
            b.Reinforcements = [new() { ArmyGuid = 33, TileIndex = 0, EmpireIndex = 2,
                OwnCandidate = true, IsVisibleToViewer = true, CanJoin = direct, CanJoinHere = direct,
                PositionJoinAllowed = direct, OrderCheckFrame = v.Meta.SandboxFrame }];
            v.Military.ActiveBattles.Add(b);
            return v;
        }

        static NativeCombatQueryResponse Sample(EmpireCompleteHumanView v, int tile, bool? allowed)
        {
            var m = v.Meta;
            return new() { Succeeded = true, RequestStatus = "Completed", SandboxFrame = m.SandboxFrame,
                Selection = new() { Kind = CombatPreviewChecks.JoinBattleKind, Viewer = m.EmpireIndex,
                    GameId = m.GameId, LoadId = m.LoadId, Turn = m.Turn, ArmyGuid = 33, BattleGuid = 99, TileIndex = tile },
                JoinBattle = new() { BattleGuid = 99, ArmyGuid = 33, TargetTileIndex = tile,
                    CanJoin = allowed, FailureFlags = allowed switch
                    { true => "None", false => "CannotJoinInnerAreaOfBattle", null => null } } };
        }

        static string Read(EmpireCompleteHumanView v, int tile, bool? allowed, bool wake)
        {
            var sample = Sample(v, tile, allowed);
            string args = System.Text.Json.JsonSerializer.Serialize(new { tab = "military", targetId = $"battle:99:join:33:{tile}" });
            var result = ReadWakePreview283(v, args, sample, wake, false);
            Assert(result.Succeeded && result.TargetKey == "military" &&
                result.Feedback.Contains("Read only. Native engine preview, no order sent.") &&
                result.Feedback.Contains("CanJoin refers to the selected tile.") &&
                result.Feedback.Contains("DirectJoin (CanJoinHere) refers to the army's current tile.") &&
                result.Feedback.Contains("Neither confirms a route or participation."), "Join checks lost their scope.");
            var proof = ToolDeliveryProof.Capture(result.Feedback, 2, v.Meta.Turn, v, v, "view_panel", args);
            Assert(proof?.HasFullBody(result.Feedback) == true &&
                !proof.HasFullBody(result.Feedback.Replace("selected tile", "current tile", StringComparison.Ordinal)),
                "Altered position advice matched the original body.");
            return result.Feedback;
        }

        static bool Separate(string text) => !text.Contains("Live battle snapshot disagrees") &&
            !text.Contains("Reconciliation:") && !text.Contains("move_reinforce");

        run("R310 a remote join preview never contradicts a direct check at the origin", () =>
        {
            foreach (bool direct in new[] { false, true })
            {
                var v = Page(direct);
                var row = v.Military.ActiveBattles.Single().Reinforcements.Single();
                row.DestinationTileIndex = 1;
                row.CanJoinAtDestination = !direct;
                string normal = Read(v, 1, !direct, false);
                Assert(Separate(normal) && normal == Read(v, 1, !direct, true) &&
                    normal.Contains(direct ? "- CanJoin: `false`" : "- CanJoin: `true`"),
                    "An existing destination replaced the current army tile or the selected check was hidden.");
            }
        });

        run("R310 a same-tile disagreement still preserves both checks and closed reply scope", () =>
        {
            var v = Page(false);
            var normal = Read(v, 0, true, false);
            var wake = Read(v, 0, true, true);
            Assert(normal.Contains("Live battle snapshot disagrees") && normal.Contains("CanJoinHere=`false`") &&
                wake.Contains("Reinforcement orders are unavailable in this reply.") && !wake.Contains("move_reinforce"),
                "The direct warning or its restricted wording disappeared.");
            Assert(Read(Page(true), 0, false, false).Contains("Reconciliation:") &&
                Read(Page(true), 0, false, true).Contains("Joined remains unconfirmed"),
                "A direct order check was mistaken for a successful position check.");
        });

        run("R310 a join preview never borrows an ambiguous row, a hidden flag or another frame", () =>
        {
            var v = Page(false);
            var b = v.Military.ActiveBattles.Single();
            var row = b.Reinforcements.Single();
            var remote = Sample(v, 1, true);
            remote.SandboxFrame = v.Meta.SandboxFrame + 1;
            string later = NativeCombatPreviewPanels.Format(v, remote);
            Assert(Separate(later) && later.Contains("different frames"), "A later preview became a current comparison.");
            string masked = Read(v, 1, null, true);
            Assert(Separate(masked) && masked.Contains("- CanJoin: `unknown`") && !masked.Contains("OccupiedPosition"),
                "A hidden cause became an admission verdict.");
            remote.JoinBattle.CanJoin = false;
            remote.JoinBattle.FailureFlags = "OccupiedPosition";
            Assert(!CombatPreviewChecks.SafeResponse(v, v, remote.Selection, remote), "Unexplained occupancy escaped.");
            remote = Sample(v, 1, true);
            v.Map.ExploredHexTiles[1].VisibilityState = "ExploredFogged";
            Assert(!CombatPreviewChecks.SafeResponse(v, v, remote.Selection, remote), "A fogged edge was previewed.");
            v.Map.ExploredHexTiles[1].VisibilityState = "LiveVisible";
            var local = Sample(v, 0, true);
            string Show() => NativeCombatPreviewPanels.Format(v, local);
            row.EmpireIndex = 1;
            Assert(Separate(Show()), "Another seat supplied a direct refusal.");
            row.EmpireIndex = 2;
            row.TileIndex = -1;
            Assert(Separate(Show()), "An unknown tile was assumed to be the origin.");
            row.DirectJoinFailure = new() { EnumType = "BattleReinforcementFailureFlags", MaskHex = "0x10",
                Names = ["CannotJoinInnerAreaOfBattle"] };
            Assert(Show().Contains("The original tile is unknown.") && Show().Contains("CannotJoinInnerAreaOfBattle"),
                "A public legacy refusal was either lost or assigned to a known tile.");
            row.DirectJoinFailure = null;
            row.TileIndex = 0;
            b.Reinforcements.Add(row);
            Assert(Separate(Show()), "Duplicate reinforcement rows supplied a comparison.");
            b.Reinforcements.RemoveAt(1);
            v.Military.ActiveBattles.Add(b);
            Assert(Separate(Show()), "Duplicate battle rows supplied a comparison.");
        });

        const string routeArgs = """{"armyId":"33","x":1,"y":0,"maxTurns":1}""";
        static RoutePreviewResponseDto Route(EmpireCompleteHumanView v, bool disclosed)
        {
            var a = new RoutePreviewResponseDto { ViewerEmpireIndex = 2, ArmyGuid = 33, OriginTileIndex = 0,
                Turn = v.Meta.Turn, LoadId = v.Meta.LoadId, TargetTileIndex = 1, TerrainOnly = !disclosed,
                Steps = [], StepTileIndices = [], UnexploredBoundaryTileIndex = -1 };
            if (disclosed)
            {
                a.RequestStatus = "Completed";
                a.PathResultStatus = "Fail";
                a.EffectiveOptions = new() { MaxTurns = 1 };
            }
            return a;
        }

        run("R310 an edge supplies neither a route nor a blocker when the route read has no verdict", () =>
        {
            var v = Page(false);
            var army = v.Military.OwnArmies.Single();
            var query = new RoutePreviewRequestDto { ArmyGuid = 33, ExpectedOriginTileIndex = 0,
                TargetTileIndex = 1, LoadId = v.Meta.LoadId, ExpectedTurn = v.Meta.Turn, Options = new() { MaxTurns = 1 } };
            foreach (bool disclosed in new[] { false, true })
            {
                var response = Route(v, disclosed);
                var route = RouteReading.Capture(v, query, response, routeArgs);
                string Show(bool wake) => LiveMapDatabase.FormatRouteRead(v, army, 1, 0, response, wake);
                var normal = Show(false);
                var wake = Show(true);
                var proof = ToolDeliveryProof.Capture(normal, 2, v.Meta.Turn, v, v, "map_route", routeArgs, route);
                Assert(proof?.Route is { Steps.Length: 0, Horizon: 1, Destination: 1 } signed &&
                    signed.State == (disclosed ? "Fail" : "NoDisclosedPath") &&
                    proof.HasFullBody(normal) && !proof.HasFullBody(wake), "The route state or body binding changed.");
                foreach (string text in new[] { normal, wake })
                    Assert(text.Contains("listed reinforcement perimeter edge of battleId=99") &&
                        text.Contains("listing an edge does not prove a path") &&
                        text.Contains("Admission is checked separately.") && !text.Contains("report this edge blocked") &&
                        text.Contains("Player path status Fail.") == disclosed &&
                        text.Contains("The failure cause is unconfirmed.") == disclosed &&
                        text.Contains("no steps or path status were disclosed") != disclosed &&
                        text.Contains("The path result remains unknown.") != disclosed, "A map observation became a verdict.");
                Assert(normal.Contains("a visible edge listed as a stop") && normal.Contains("or wait for a change") &&
                    normal.Contains("only if DirectJoin=true at the current tile") &&
                    wake.Contains("Reinforcement orders are unavailable in this reply.") &&
                    !wake.Contains("army_upkeep") && !wake.Contains("move_reinforce"), "A closed action was suggested.");
            }
        });

        run("R310 reinforcement edge guidance stays off confirmed paths and unbound observations", () =>
        {
            var v = Page(false);
            var battle = v.Military.ActiveBattles.Single();
            var a = Route(v, true);
            string Show() => LiveMapDatabase.FormatRoutePreview(v, v.Military.OwnArmies.Single(), 1, 0, a);
            battle.ViewerTurn.EmpireIndex = 1;
            Assert(!Show().Contains("battleId=99"), "An edge from another seat was attributed to this viewer.");
            battle.ViewerTurn.EmpireIndex = 2;
            battle.ViewerTurn.VisibleReinforcementEdges = [];
            Assert(Show().Contains("interior arena tile") && !Show().Contains("move_reinforce"), "Interior tile became an edge.");
            battle.ViewerTurn.VisibleReinforcementEdges = [1];
            v.Map.ExploredHexTiles[1].VisibilityState = "ExploredFogged";
            Assert(!Show().Contains("battleId=99"), "A fogged tile disclosed a reinforcement edge.");
            v.Map.ExploredHexTiles[1].VisibilityState = "LiveVisible";
            a.Succeeded = true;
            a.PathResultStatus = a.AStarResultStatus = "Success";
            a.TotalSteps = 1;
            a.TurnsRequired = 1;
            a.StepTileIndices = [1];
            a.Steps = [new() { TileIndex = 1, Column = 1, Row = 0, StepIndex = 0, TurnIndex = 1, IsExplored = true,
                TransitionFlags = "None", TransitionCost = .5m, TransitionCostRaw = 500 }];
            Assert(Show().Contains("Player path status Success.") && !Show().Contains("move_reinforce") &&
                !Show().Contains("listing an edge"), "An observed path became a reinforcement instruction.");
        });
    }
}
