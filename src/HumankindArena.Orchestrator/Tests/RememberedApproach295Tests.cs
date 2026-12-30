using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RememberedApproachTests(Action<string,Action> run,
        Func<int,EmpireCompleteHumanView> fixture,
        Func<EmpireCompleteHumanView,int,string,bool,GameActionCommandDto?> select)
    {
        static void Set(EmpireCompleteHumanView v, bool later)
        {
            v.Meta.BridgeVersion = ArenaRelease.Current;
            v.Meta.IsAlive = true;
            v.Meta.EmpireGuid = 55;
            v.Military.VisibleForeignArmies.Clear();
            v.Map.ExploredHexTiles[2].VisibleArmyGuid = 0;
            v.Meta.WorldSeed = null;
            v.Meta.SeatObservationSequence = later ? 7 : 3;
            v.Meta.SandboxFrame = later ? 201 : 177;
            v.Meta.CapturedAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(later ? 25 : 1);
            v.Map.ExploredHexTiles[3].VisibilityState = "ExploredFogged";
            var a = v.Military.OwnArmies.Single(x => x.ArmyGuid == 33);
            a.IsLocked = false;
            a.State = "Idle";
            a.IsAutoExplore = false;
            a.IsRetreating = false;
            a.Column = a.TileIndex = later ? 2 : 0;
            a.UnitsTotalCount = a.Units.Count;
            a.OwnCondition = new() { OwnRosterVerified = true, HasGoToAction = !later, CanFurtherGoToAction = !later };
            a.GoToDestinationTileIndex = later ? null : 3;
            a.GoToDestinationTurn = later ? null : 1;
            var tile = v.Map.ExploredHexTiles.Single(t => t.TileIndex == a.TileIndex);
            tile.VisibleArmyGuid = a.ArmyGuid;
            tile.TerritoryIndex = a.TerritoryIndex;
        }

        (OrderOutcomeKind Outcome, string Feedback) Read(string variant)
        {
            var left = fixture(1);
            var right = fixture(1);
            Set(left, false);
            Set(right, true);
            var cmd = select(left, 3, "move", false) ?? throw new InvalidDataException("Expected remembered site.");
            var native = new GameActionResultDto
            {
                ActionId = cmd.ActionId, ActionType = cmd.ActionType, OrderType = "OrderGoToAndSettle",
                Succeeded = true, OrderResponse = "Valid", PostOrderResponse = "Valid",
                PostOrderResponseValue = 1, OutcomeKind = OrderOutcomeKind.PendingOrUnverified
            };
            var start = left.Military.OwnArmies.Single(x => x.ArmyGuid == 33);
            var end = right.Military.OwnArmies.Single(x => x.ArmyGuid == 33);
            switch (variant)
            {
                case "control": break;
                case "other-empire": right.Meta.EmpireGuid = 56; break;
                case "missing-clock": right.Meta.SeatObservationSequence = null; break;
                case "missing-condition": end.OwnCondition = null; break;
                case "unknown-further": end.OwnCondition.CanFurtherGoToAction = null; break;
                case "path-evidence": native.PathResultStatus = "Success"; break;
                case "site-already-listed": right.Settlements.Add(new(){ TileIndex=3, SettlementGuid=712, Status="Camp" }); break;
                case "reloaded": right.Meta.LoadId = "another"; break;
                case "wrong-seat": right.Meta.EmpireIndex = 3; break;
                case "old-observation": right.Meta.SeatObservationSequence = 3; break;
                case "old-time": right.Meta.CapturedAtUtc = left.Meta.CapturedAtUtc; break;
                case "old-frame": cmd.Parameters["fromFrame"] = "170"; break;
                case "wrong-actor": cmd.Parameters["armyGuid"] = "42"; break;
                case "wrong-ticket": native.ActionId = "other"; break;
                case "timeout": native.IsTimeout = true; break;
                case "bad-post": native.PostOrderResponseValue = 2; break;
                case "hidden-label": right.Map.ExploredHexTiles[3].DistrictName = "unseen"; break;
                case "site-visible": right.Map.ExploredHexTiles[3].VisibilityState = "LiveVisible"; break;
                case "other-target": start.GoToDestinationTileIndex = 1; break;
                case "prior-cleared": start.OwnCondition.HasGoToAction = false; break;
                case "retained": end.GoToDestinationTileIndex = 3; break;
                case "unknown-route": end.OwnCondition.HasGoToAction = null; break;
                case "stale-chain": end.OwnCondition.CanFurtherGoToAction = true; break;
                case "hidden-actor": right.Map.ExploredHexTiles[2].VisibilityState = "ExploredFogged"; break;
                case "impostor": right.Map.ExploredHexTiles[2].VisibleArmyGuid = 64; break;
                case "roster": end.Units[0].UnitGuid = 81; break;
                case "missing-roster": end.OwnCondition.OwnRosterVerified = false; break;
                case "unknown-actor": right.Military.OwnArmies.Clear(); break;
                case "unchanged":
                    end.Column = end.TileIndex = 0;
                    right.Map.ExploredHexTiles[0].VisibleArmyGuid = 33;
                    right.Map.ExploredHexTiles[2].VisibleArmyGuid = 0;
                    break;
                default: throw new InvalidOperationException("Unknown case.");
            }
            return SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, native, left, right);
        }

        const string note = "Its previous destination";
        run("R295 remembered approach reports own readings without credit or cause", () =>
        {
            var result = Read("control");
            Assert(result.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                result.Feedback == "Army 33 was at (0,0), now (2,0). Its previous destination (3,0) is no longer listed. Settlement unconfirmed. Check your army and sites before another order.",
                "The observed movement must remain separate from settlement.");
            Assert(Read("hidden-label") == result, "Hidden metadata influenced the receipt.");
        });
        foreach (var variant in new[] { "reloaded", "wrong-seat", "old-observation", "old-time",
            "old-frame", "wrong-actor", "wrong-ticket", "timeout", "bad-post", "site-visible",
            "other-target", "prior-cleared", "retained", "unknown-route", "stale-chain", "hidden-actor",
            "impostor", "roster", "missing-roster", "unknown-actor", "unchanged",
            "other-empire", "missing-clock", "missing-condition", "unknown-further", "path-evidence", "site-already-listed" })
        {
            run("R295 remembered approach rejects " + variant, () =>
            {
                var result = Read(variant);
                Assert(result.Outcome != OrderOutcomeKind.Applied && !result.Feedback.Contains(note),
                    "Unverified input produced a movement claim.");
            });
        }
    }
}
