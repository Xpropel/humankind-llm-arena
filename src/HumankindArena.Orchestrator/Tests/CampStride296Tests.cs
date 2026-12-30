using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Orders = HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunCampStride296Tests(Action<string, Action> run)
    {
        const string marker = "No GoTo shown.";
        const string prior = "The exact territory change is not visible yet. Recheck your city or outpost before another order.";
        const string warning = "WARNING [PendingOrUnverified] ";
        const string first = "Accepted. Army 81 F11 (0,0) MP 4/4 -> F14 (1,0) MP 3/4. No GoTo shown. " +
            "Outpost (4,1) unconfirmed. Recheck army and site first.";

        static EmpireCompleteHumanView View(int frame, int position, decimal ratio)
        {
            var v = TacticalView(1);
            var m = v.Meta;
            m.BridgeVersion = ArenaRelease.Current;
            m.IsAlive = true;
            m.IsReady = false;
            m.EmpireGuid = 50;
            m.SandboxFrame = frame;
            m.ObservationSequence = frame + 100;
            m.SeatObservationSequence = frame - 5;
            m.CapturedAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(frame);
            v.Military.ActiveBattles.Clear();
            v.Military.OwnArmyCount = v.Military.OwnArmiesTotalCount = 2;
            v.Military.OwnArmies = [Army(81, position, ratio), Army(91, 12, 1m)];
            foreach (var hex in v.Map.ExploredHexTiles) hex.TerritoryIndex = 7;
            foreach (int tile in new[] { 12, 16 })
                v.Map.ExploredHexTiles.Add(new() { TileIndex = tile, Column = tile % 12, Row = 1,
                    TerritoryIndex = tile == 16 ? 9 : 7, VisibilityState = "LiveVisible", TerrainType = "Plain",
                    BattleUnitIndex = -1, BorderDistance = -1 });
            foreach (var army in v.Military.OwnArmies)
                v.Map.ExploredHexTiles.Single(h => h.TileIndex == army.TileIndex).VisibleArmyGuid = army.ArmyGuid;
            v.Map.VisibleTileCount += 2;
            v.Map.ExploredTileCount += 2;
            v.Map.ExploredTerritories = [new() { TerritoryIndex = 9, Claimed = false, OwnerEmpireIndex = -1,
                IsOwnedByCity = false, SettlementCenterTileIndex = -1, AdminCenterTileIndex = -1 }];
            return v;

            static ArmyCompleteState Army(ulong id, int tile, decimal remaining) => new()
            {
                ArmyGuid = id, OwnerEmpireIndex = 1, TileIndex = tile, Column = tile % 12, Row = tile / 12,
                TerritoryIndex = tile == 16 ? 9 : 7, State = "Idle", MovementSpeed = 4, IsAutoExplore = false,
                IsLocked = false, OwnCondition = new() { OwnRosterVerified = true, IsLockedByBattle = false,
                    HasGoToAction = false, CanFurtherGoToAction = false },
                UnitsTotalCount = 1, Units = [new() { UnitGuid = id + 1, DefinitionName = "Scout",
                    MovementRatio = (float)remaining, MovementRatioExact = remaining, HealthRatio = 1 }]
            };
        }

        static (GameActionCommandDto Cmd, GameActionResultDto Ticket, string Args) Order(
            EmpireCompleteHumanView page, string action = "first")
        {
            string json = JsonSerializer.Serialize(new { armyId = "81", x = 4, y = 1, mode = "move",
                maxTurns = 3, convertIntoCity = false });
            var args = TurnToolCatalog.ParseArgumentsToStringMap("found_outpost", json);
            var cmd = Orders.TranslateToBridgeCommand(action, "found_outpost", args, page).Cmd!;
            return (cmd, new GameActionResultDto
            {
                ActionId = action, ActionType = "goto_and_settle", Succeeded = true,
                OrderType = "OrderGoToAndSettle", OrderResponse = "Valid", PostOrderResponse = "Valid",
                PostOrderResponseValue = 1, OutcomeKind = OrderOutcomeKind.PendingOrUnverified
            }, json);
        }

        run("R296 camp stride identifies two separate pending selections without a path verdict", () =>
        {
            var a = View(11, 0, 1m);
            var b = View(14, 1, .75m);
            var c = View(18, 1, .75m);
            var d = View(21, 2, .5m);
            var (cmd, ticket, args) = Order(a);
            var (other, reply, again) = Order(c, "second");
            var x = Orders.VerifySimulationStateDiffOutcome(1, cmd, ticket, a, b);
            var y = Orders.VerifySimulationStateDiffOutcome(1, other, reply, c, d);
            Assert(args == again && cmd.ActionId != other.ActionId && cmd.Parameters.Count == 4 &&
                cmd.Parameters["tileIndex"] == "16" && cmd.Parameters["maxTurns"] == "3" &&
                x.Outcome == OrderOutcomeKind.PendingOrUnverified && x.Feedback == first &&
                y.Outcome == x.Outcome && y.Feedback == "Accepted. Army 81 F18 (1,0) MP 3/4 -> F21 (2,0) MP 2/4. " +
                "No GoTo shown. Outpost (4,1) unconfirmed. Recheck army and site first.",
                "A pending founding order lost the actual endpoints or inherited another selection.");
            var proof = ToolDeliveryProof.Capture(warning + x.Feedback, 1, a.Meta.Turn, a, b,
                "found_outpost", args, action: cmd.ActionId);
            Assert(proof is { InputFrame: 11, ReturnedFrame: 14, InputObservation: 6, ReturnedObservation: 9,
                    March: null, MovePairVersion: null, Route: null, BodyChars: <= 180 } &&
                proof.HasFullBody(warning + first) && !proof.HasFullBody(warning + y.Feedback) &&
                OrderAudit.VerifiedActions([ticket, reply]) == 0 && ticket.PathResultStatus == null &&
                !Orders.IsVerifiedInTransitGoToAndSettle(cmd, ticket, a, b), "Receipt acquired route or settlement credit.");
            ticket.Message = "Synthetic detail";
            ticket.PathResultStatus = "Success";
            Assert(Orders.VerifySimulationStateDiffOutcome(1, cmd, ticket, a, b).Feedback == first,
                "A path verdict or free text changed the position observation.");
        });

        run("R296 camp stride respects member identity and the soldier with least movement", () =>
        {
            var a = View(11, 0, 1m);
            var b = View(14, 1, .75m);
            var (cmd, ticket, _) = Order(a);
            foreach (var page in new[] { a, b })
            {
                var army = page.Military.OwnArmies[0];
                army.UnitsTotalCount++;
                decimal ratio = page == a ? .625m : .375m;
                army.Units.Add(new() { UnitGuid = 83, DefinitionName = "Warrior", HealthRatio = 1,
                    MovementRatioExact = ratio, MovementRatio = (float)ratio });
            }
            b.Military.OwnArmies[0].Units.Reverse();
            var result = Orders.VerifySimulationStateDiffOutcome(1, cmd, ticket, a, b);
            Assert(result.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                result.Feedback == first.Replace("MP 4/4", "MP 2.5/4").Replace("MP 3/4", "MP 1.5/4"),
                "A reordered roster changed the army's movement allowance.");
            var fast = b.Military.OwnArmies[0].Units[1];
            a.Military.OwnArmies[0].Units[0].MovementRatio = .75f;
            a.Military.OwnArmies[0].Units[0].MovementRatioExact = .75m;
            fast.MovementRatio = 1;
            fast.MovementRatioExact = 1;
            Assert(Orders.VerifySimulationStateDiffOutcome(1, cmd, ticket, a, b).Feedback == prior,
                "One member regained movement during the comparison.");
        });

        run("R296 camp stride preserves polling and keeps later routes and founding separate", () =>
        {
            var a = View(11, 0, 1m);
            var mid = View(14, 1, .75m);
            var (cmd, ticket, _) = Order(a);
            var pending = Orders.VerifySimulationStateDiffOutcome(1, cmd, ticket, a, mid);
            var later = View(18, 2, .5m);
            var army = later.Military.OwnArmies[0];
            army.GoToDestinationTileIndex = 16;
            army.GoToDestinationTurn = 1;
            army.OwnCondition.HasGoToAction = true;
            var route = Orders.VerifySimulationStateDiffOutcome(1, cmd, ticket, a, later);
            Assert(route.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                route.Feedback.StartsWith("[RouteCommittedInTransit]") && !route.Feedback.Contains(marker),
                "A current route was reported as absent.");
            var camp = View(22, 16, 0);
            camp.Settlements.Add(new() { SettlementGuid = 120, TileIndex = 16, Column = 4, Row = 1,
                MainTerritoryIndex = 9, Status = "BeingSettled" });
            var land = camp.Map.ExploredTerritories.Single();
            land.Claimed = true;
            land.OwnerEmpireIndex = 1;
            land.SettlementGuid = 120;
            land.SettlementCenterTileIndex = 16;
            int reads = 0;
            var end = Orders.ReadArrivalAsync(cmd, ticket, a, mid,
                (_, _) => ++reads == 1 ? Task.FromResult(camp) : throw new InvalidOperationException("Unexpected poll."),
                () => false, default).GetAwaiter().GetResult();
            var founded = Orders.VerifySimulationStateDiffOutcome(1, cmd, ticket, a, end);
            Assert(pending.Feedback == first && reads == 1 && ReferenceEquals(end, camp) &&
                founded.Outcome == OrderOutcomeKind.Applied && founded.Feedback.StartsWith("Started outpost construction") &&
                !founded.Feedback.Contains(marker), "An earlier observation replaced the actual site or stopped verification.");
        });

        run("R296 camp stride with no movement left adds no poll and never confirms arrival", () =>
        {
            var a = View(11, 0, .25m);
            var b = View(14, 1, 0m);
            var (cmd, ticket, _) = Order(a);
            var end = Orders.ReadArrivalAsync(cmd, ticket, a, b,
                (_, _) => throw new InvalidOperationException("Unexpected extra read."),
                () => false, default).GetAwaiter().GetResult();
            var result = Orders.VerifySimulationStateDiffOutcome(1, cmd, ticket, a, end);
            Assert(ReferenceEquals(end, b) && result.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                result.Feedback == first.Replace("MP 4/4", "MP 1/4").Replace("MP 3/4", "MP 0/4"),
                "Exhausted movement became evidence of arrival or changed the read boundary.");
        });

        run("R296 camp stride rejects contradictory tickets, input overrides and stale observations", () =>
        {
            foreach (string test in new[] { "different action", "different type", "wrong order", "post", "code", "timeout",
                "rejected", "status", "outcome", "failure", "validation", "unrelated", "actor", "extra", "mode",
                "limit", "site", "legacy", "seat", "owner", "turn", "load", "game", "wrap", "majors", "frame",
                "global", "seat clock", "missing clock", "utc", "offset", "incomplete", "dead", "ready", "spectator" })
            {
                var a = View(11, 0, 1m);
                var b = View(14, 1, .75m);
                var (cmd, t, _) = Order(a);
                switch (test)
                {
                    case "different action": t.ActionId = "other"; break;
                    case "different type": t.ActionType = "move_army"; break;
                    case "wrong order": t.OrderType = "OrderGoTo"; break;
                    case "post": t.PostOrderResponse = null; break;
                    case "code": t.PostOrderResponseValue = 2; break;
                    case "timeout": t.IsTimeout = true; break;
                    case "rejected": t.Succeeded = false; t.OutcomeKind = OrderOutcomeKind.Failed; break;
                    case "status": t.PathResultStatus = "Fail"; break;
                    case "outcome": t.OutcomeKind = OrderOutcomeKind.Applied; break;
                    case "failure": t.EngineFailureFlags = ["Rejected"]; break;
                    case "validation": t.ValidationReadings = [new() { Accepted = false }]; break;
                    case "unrelated": t.ObservedEndRound = new(); break;
                    case "actor": cmd.Parameters["armyGuid"] = "91"; break;
                    case "extra": cmd.Parameters["acceptFriendlyAtDestination"] = "false"; break;
                    case "mode": cmd.Parameters["convertIntoCity"] = "true"; break;
                    case "limit": cmd.Parameters["maxTurns"] = "0"; break;
                    case "site": cmd.Parameters["tileIndex"] = "016"; break;
                    case "legacy": a.Meta.BridgeVersion = b.Meta.BridgeVersion = "0.6.19"; break;
                    case "seat": b.Meta.EmpireIndex++; break;
                    case "owner": b.Meta.EmpireGuid++; break;
                    case "turn": b.Meta.Turn++; break;
                    case "load": b.Meta.LoadId = "other"; break;
                    case "game": b.Meta.GameId = "other"; break;
                    case "wrap": b.Meta.WorldWrap = !a.Meta.WorldWrap; break;
                    case "majors": b.Meta.NumberOfMajorEmpires++; break;
                    case "frame": b.Meta.SandboxFrame = a.Meta.SandboxFrame; break;
                    case "global": b.Meta.ObservationSequence = a.Meta.ObservationSequence; break;
                    case "seat clock": b.Meta.SeatObservationSequence = a.Meta.SeatObservationSequence; break;
                    case "missing clock": b.Meta.ObservationSequence = null; break;
                    case "utc": b.Meta.CapturedAtUtc = a.Meta.CapturedAtUtc; break;
                    case "offset": b.Meta.CapturedAtUtc = b.Meta.CapturedAtUtc.ToOffset(TimeSpan.FromHours(-2)); break;
                    case "incomplete": b.UnavailableSections.Add("Map"); break;
                    case "dead": b.Meta.IsAlive = false; break;
                    case "ready": a.Meta.IsReady = true; break;
                    case "spectator": a.Meta.WorldSeed = 1; break;
                    default: throw new ArgumentOutOfRangeException(nameof(test));
                }
                var result = Orders.VerifySimulationStateDiffOutcome(1, cmd, t, a, b);
                Assert(result.Outcome != OrderOutcomeKind.Applied && !result.Feedback.Contains(marker),
                    "Displaced army attached to a different selection or clock: " + test);
            }
        });

        run("R296 camp stride requires visible sites, stable rosters and measured movement without a destination", () =>
        {
            foreach (string test in new[] { "fog", "prior fog", "marker", "occupied", "district", "mixed", "duplicate",
                "foreign", "own site", "owned", "claim", "unknown", "wrong area", "duplicate area", "no roster",
                "member", "unit type", "overlap", "owner", "army count", "member count", "lock", "battle", "slot", "role", "main",
                "explore", "retreat", "damage", "speed", "ratio", "no exact", "no spend", "no step", "arrived",
                "activity", "old route", "different goal", "route unknown", "further", "eta", "budget" })
            {
                var a = View(11, 0, 1m);
                var b = View(14, test == "no step" ? 0 : test == "arrived" ? 16 : 1, .75m);
                var (cmd, ticket, _) = Order(a);
                var old = a.Military.OwnArmies[0];
                var army = b.Military.OwnArmies[0];
                var unit = army.Units[0];
                var hex = b.Map.ExploredHexTiles.Single(h => h.TileIndex == 16);
                var area = b.Map.ExploredTerritories.Single();
                switch (test)
                {
                    case "fog": hex.VisibilityState = "Detected"; break;
                    case "prior fog": a.Map.ExploredHexTiles.Single(h => h.TileIndex == 16).VisibilityState = "ExploredFogged"; break;
                    case "marker": b.Map.ExploredHexTiles[1].VisibleArmyGuid = 0; break;
                    case "occupied": hex.VisibleArmyGuid = 91; break;
                    case "district": hex.VisibleDistrictGuid = 100; break;
                    case "mixed": b.Map.ExploredHexTiles[1].TerritoryIndex++; break;
                    case "duplicate": b.Map.ExploredHexTiles.Add(hex); break;
                    case "foreign": b.Military.VisibleForeignArmies.Add(new() { ArmyGuid = 71, OwnerEmpireIndex = 2, TileIndex = 16 }); break;
                    case "own site": b.Settlements.Add(new() { SettlementGuid = 123, TileIndex = 16 }); break;
                    case "owned": area.OwnerEmpireIndex = 2; break;
                    case "claim": area.Claimed = true; break;
                    case "unknown": area.Claimed = null; break;
                    case "wrong area": hex.TerritoryIndex = ++area.TerritoryIndex; break;
                    case "duplicate area": b.Map.ExploredTerritories.Add(area); break;
                    case "no roster": army.OwnCondition.OwnRosterVerified = null; break;
                    case "member": unit.UnitGuid++; break;
                    case "unit type": unit.DefinitionName = "Other"; break;
                    case "overlap": b.Military.OwnArmies[1].Units[0].UnitGuid = unit.UnitGuid; break;
                    case "owner": army.OwnerEmpireIndex = 2; break;
                    case "army count": b.Military.OwnArmiesTotalCount++; break;
                    case "member count": army.UnitsTotalCount++; break;
                    case "lock": army.IsLocked = true; break;
                    case "battle": army.OwnCondition.IsLockedByBattle = true; break;
                    case "slot": army.ViewerBattleSlot = 0; break;
                    case "role": army.OwnCondition.BattleRole = "MainParticipant"; break;
                    case "main":
                        foreach (var page in new[] { a, b })
                            page.Military.ActiveBattles.Add(new() { BattleGuid = 73, AttackerEmpireIndex = 1,
                                DefenderEmpireIndex = 2, AttackerMainArmyGuid = army.ArmyGuid });
                        break;
                    case "explore": army.IsAutoExplore = true; break;
                    case "retreat": army.IsRetreating = true; break;
                    case "damage": unit.HealthRatio = .75f; break;
                    case "speed": army.MovementSpeed = 6; break;
                    case "ratio": unit.MovementRatio = 1; break;
                    case "no exact": unit.MovementRatioExact = null; break;
                    case "no spend": unit.MovementRatioExact = 1; unit.MovementRatio = 1; break;
                    case "no step": case "arrived": break;
                    case "activity": army.ActiveOvertimeAction = "Other"; break;
                    case "old route": old.GoToDestinationTileIndex = 16; old.GoToDestinationTurn = 1; old.OwnCondition.HasGoToAction = true; break;
                    case "different goal": army.GoToDestinationTileIndex = 14; army.OwnCondition.HasGoToAction = true; break;
                    case "route unknown": army.OwnCondition.HasGoToAction = null; break;
                    case "further": army.OwnCondition.CanFurtherGoToAction = true; break;
                    case "eta": army.GoToDestinationTurn = 1; break;
                    case "budget":
                        old.ArmyGuid = army.ArmyGuid = ulong.MaxValue;
                        a.Map.ExploredHexTiles[0].VisibleArmyGuid = b.Map.ExploredHexTiles[1].VisibleArmyGuid = army.ArmyGuid;
                        cmd.Parameters["armyGuid"] = "18446744073709551615";
                        unit.MovementRatioExact = .71727374757677787981828384m;
                        unit.MovementRatio = (float)unit.MovementRatioExact.Value;
                        break;
                    default: throw new ArgumentOutOfRangeException(nameof(test));
                }
                var result = Orders.VerifySimulationStateDiffOutcome(1, cmd, ticket, a, b);
                Assert(result.Outcome == OrderOutcomeKind.PendingOrUnverified && result.Feedback == prior,
                    "Uncertain camp observation displaced the original pending response: " + test);
            }
        });
    }
}
