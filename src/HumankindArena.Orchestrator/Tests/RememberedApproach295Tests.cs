using HumankindArena.CliHost;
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

        string? Reminder(string variation)
        {
            var left = fixture(1);
            var right = fixture(1);
            Set(left, false);
            Set(right, true);
            left.Meta.IsReady = right.Meta.IsReady = false;
            left.Meta.ObservationSequence = 900;
            right.Meta.ObservationSequence = 910;
            var cmd = select(left, 3, "move", false) ?? throw new InvalidDataException("Missing selection.");
            var ticket = new GameActionResultDto
            {
                ActionId = cmd.ActionId, ActionType = cmd.ActionType, OrderType = "OrderGoToAndSettle",
                Succeeded = true, OrderResponse = "Valid", PostOrderResponse = "Valid",
                PostOrderResponseValue = 1, OutcomeKind = OrderOutcomeKind.PendingOrUnverified
            };
            var call = new LlmToolCall
            {
                Name = "found_outpost", Id = cmd.ActionId,
                ArgumentsJson = """{"armyId":"33","x":3,"y":0,"mode":"move","maxTurns":1,"convertIntoCity":false}"""
            };
            var read = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, left, right);
            Assert(read.Outcome == OrderOutcomeKind.PendingOrUnverified && read.Feedback.Contains("no longer listed"),
                "The source receipt must be pending.");
            ticket.VerificationMessage = read.Feedback;
            var wire = new ScriptedObservations();
            using var bridge = new BridgeApiClient(new HttpClient(wire) { BaseAddress = new Uri("https://example.invalid/") });
            var ctx = new ToolSessionContext(2, 1, new() { MapDiskSyncMode = "Disabled" }, bridge, null!, null!)
                { CurrentRoundIndex = 3, NeedsFreshViewBeforeNextMutation = true };
            string full = "WARNING [PendingOrUnverified] " + read.Feedback;
            var output = new ToolProcessOutcome(false, full, [(cmd, ticket)], right, OrderAudit.Pending, "found_outpost:33");
            switch (variation)
            {
                case "verified": break;
                case "alerts": output = output.PrependReadAlert("- Updated city data").AppendTurnAlert("- Army update"); break;
                case "hidden": right.Map.ExploredHexTiles[3].DistrictName = "unavailable"; break;
                case "projection": call.ArgumentsJson = call.ArgumentsJson.Replace("\"x\":3", "\"x\":2"); break;
                case "extra": call.ArgumentsJson = call.ArgumentsJson.Replace("}",",\"fromFrame\":177}"); break;
                case "order": cmd.Parameters["fromFrame"] = "1"; break;
                case "site": cmd.Parameters["siteSight"] = "Detected"; break;
                case "roster": cmd.Parameters["observedRoster"] = "7,8,9"; break;
                case "missing": cmd.Parameters.Remove("expectedOrigin"); break;
                case "changed": cmd.Parameters["unexpected"] = "0"; break;
                case "same": right.Meta.SeatObservationSequence = left.Meta.SeatObservationSequence; break;
                case "retained": right.Military.OwnArmies.Single(x => x.ArmyGuid == 33).GoToDestinationTileIndex = 3; break;
                case "feedback": output = output with { Feedback = full + " Additional text." }; break;
                case "ticket": ticket.VerificationMessage += " Additional text."; break;
                default: throw new InvalidDataException("Unexpected fixture.");
            }
            string prior = output.Feedback;
            var shortText = SimulationOrderToolHandler.ArmyOrderBrief(call, left, output, ctx, 3);
            Assert(wire.Requests.Count == 0 && output.Feedback == prior && OrderAudit.Kind(ticket) == OrderAudit.Pending,
                "A reminder changed the receipt or initiated a request.");
            return shortText;
        }
        run("R298 remembered goal stays unconfirmed inside the reminder limit", () =>
        {
            string? line = Reminder("verified");
            Assert(line != null && line.Contains("F177 (0,0) -> F201 (2,0)") &&
                line.Contains("goal (3,0) no longer listed") && line.Contains("Outpost unconfirmed.") &&
                line.EndsWith("first.") && !line.Contains("canceled") &&
                ("[PendingOrUnverified @ found_outpost(found_outpost:33)] " + line).Length <= 180 &&
                line == Reminder("hidden") && line == Reminder("alerts"), "Lost the previous goal or the final instruction.");
        });
        foreach (var invalid in new[] { "projection", "extra", "order", "site", "roster", "missing",
            "changed", "same", "retained", "feedback", "ticket" })
            run("R298 remembered reminder rejects " + invalid, () =>
                Assert(Reminder(invalid) == null, "An unrelated reading was used for a short reminder."));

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
