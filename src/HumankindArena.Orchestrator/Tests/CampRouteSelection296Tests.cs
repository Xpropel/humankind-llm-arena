using System.Globalization;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Orders = HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunCampRouteSelection296Tests(Action<string, Action> run)
    {
        const string tool = "found_outpost";
        const string first = "existing-destination";
        const string second = "independent-search";
        const string observation = "Accepted. Founding unconfirmed. Do not resend. Army 51, same destination 13 (1,1). " +
            "Input maxTurns=4. At (0,0) on F71 and F74.";
        const string rejection = "No order sent. Input F75 army 61, tile 14 (2,1), maxTurns=1. No route verdict shown. " +
            "map_route previews movement only.";
        const string oldWait = "The exact territory change is not visible yet. Recheck your city or outpost before another order.";
        const string oldRejection = "Settlement response=PlayerPathUnavailable, post=unavailable. No verified site reason. " +
            "Check the owned army and another visible site before retrying. No alternate order was sent.";

        static EmpireCompleteHumanView View(int frame)
        {
            var v = TacticalView(1);
            var m = v.Meta;
            m.BridgeVersion = ArenaRelease.Current;
            m.EmpireGuid = 88;
            m.IsAlive = true;
            m.Turn = 8;
            m.SandboxFrame = frame;
            m.SeatObservationSequence = frame - 60;
            m.ObservationSequence = frame + 100;
            m.CapturedAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(frame);
            v.Military.ActiveBattles.Clear();
            v.Military.OwnArmyCount = v.Military.OwnArmiesTotalCount = 2;
            v.Military.OwnArmies = [Army(51, 0, 13), Army(61, 2, null)];
            foreach (var h in v.Map.ExploredHexTiles) h.TerritoryIndex = 6;
            v.Map.ExploredHexTiles[0].VisibleArmyGuid = 51;
            v.Map.ExploredHexTiles[2].VisibleArmyGuid = 61;
            foreach (var tile in new[] { 13, 14 })
                v.Map.ExploredHexTiles.Add(new() { TileIndex = tile, Column = tile % m.WorldWidth, Row = 1,
                    TerritoryIndex = 8, TerrainType = "Plain", VisibilityState = "LiveVisible", BattleUnitIndex = -1, BorderDistance = -1 });
            v.Map.VisibleTileCount += 2;
            v.Map.ExploredTileCount += 2;
            v.Map.ExploredTerritories = [new() { TerritoryIndex = 8, OwnerEmpireIndex = -1, IsOwnedByCity = false,
                Claimed = false, SettlementCenterTileIndex = -1 }];
            return v;

            static ArmyCompleteState Army(ulong id, int tile, int? goal) => new()
            {
                ArmyGuid = id, OwnerEmpireIndex = 1, TileIndex = tile, Column = tile, Row = 0, TerritoryIndex = 6,
                IsLocked = false, IsAutoExplore = false, State = "Idle", MovementSpeed = 4,
                OwnCondition = new() { OwnRosterVerified = true, IsLockedByBattle = false,
                    HasGoToAction = goal.HasValue, CanFurtherGoToAction = false },
                GoToDestinationTileIndex = goal, GoToDestinationTurn = goal.HasValue ? 1 : null,
                UnitsTotalCount = 1, Units = [new() { UnitGuid = id + 1, DefinitionName = "Scout", HealthRatio = 1,
                    MovementRatio = goal.HasValue ? 0 : 1, MovementRatioExact = goal.HasValue ? 0 : 1 }]
            };
        }

        static LlmToolCall Select(string action, string army, int x, int limit) => new()
        {
            Id = action, Name = tool,
            ArgumentsJson = JsonSerializer.Serialize(new { mode = "move", armyId = army, x, y = 1, maxTurns = limit, convertIntoCity = false })
        };
        static GameActionCommandDto Command(EmpireCompleteHumanView view, LlmToolCall call) =>
            Orders.TranslateToBridgeCommand(call.Id, call.Name,
                TurnToolCatalog.ParseArgumentsToStringMap(call.Name, call.ArgumentsJson), view).Cmd!;
        static GameActionResultDto Accepted(string id = first) => new()
        {
            ActionId = id, ActionType = "goto_and_settle", Succeeded = true, OrderType = "OrderGoToAndSettle",
            OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1, PathResultStatus = "Success",
            OutcomeKind = OrderOutcomeKind.PendingOrUnverified
        };
        static GameActionResultDto Unposted() => new()
        {
            ActionId = second, ActionType = "goto_and_settle", Succeeded = false, OrderResponse = "PlayerPathUnavailable",
            OutcomeKind = OrderOutcomeKind.Failed, Message = "Synthetic private diagnostic"
        };

        static GameActionResultDto Claimed() => new()
        {
            ActionId = second, ActionType = "goto_and_settle", OrderType = "OrderGoToAndSettle",
            OrderResponse = "Invalid", PostOrderResponse = "Invalid", PostOrderResponseValue = 2,
            OutcomeKind = OrderOutcomeKind.Failed, PathResultStatus = "Success", Message = "Untrusted camp name",
            ValidationFrame = 76, ValidationStatus = "Rechecked", EngineFailureFlags = ["TerritoryAlreadyClaimed"],
            ValidationReadings = [new() { Source = "ArmyActionHelper.FillCreateCampFailures", Masks = [
                new() { EnumType = "ArmyActionFailureFlags_Part1", MaskHex = "0x1", Names = ["TerritoryAlreadyClaimed"] },
                new() { EnumType = "ArmyActionFailureFlags_Part2", MaskHex = "0x0", Names = [] }] }]
        };

        RunStationaryCamp315Tests(run, View, () => Select(first, "51", 1, 4), () => Accepted());

        run("R300 camp claim keeps a successful path, a rejected order and a neighboring center separate", () =>
        {
            var before = View(75);
            var after = View(76);
            var area = after.Map.ExploredTerritories.Single();
            area.Claimed = true; area.OwnerEmpireIndex = 2;
            area.SettlementGuid = 805; area.SettlementName = "Test camp";
            area.SettlementStatus = "BeingSettled";
            area.SettlementCenterTileIndex = 13;
            PlayerViewBoundary.Check(before, 1, before.Meta.GameId, 8);
            PlayerViewBoundary.Check(after, 1, before.Meta.GameId, 8);
            string Map(EmpireCompleteHumanView page) => LiveMapDatabase.ExecuteMapHex(page, 2, 1, null, null, 0);
            Assert(Map(before).Contains("Unclaimed(suitability unknown)") &&
                after.Map.ExploredHexTiles.Count(h => h.TileIndex is 13 or 14 && h.TerritoryIndex == area.TerritoryIndex) == 2,
                "The two sites must share a territory with an initially unclaimed border.");
            var wire = new ScriptedObservations();
            wire.Add(new GameActionBatchResponse { EmpireIndex = 1, Turn = 8, TotalCommands = 1, FailedCount = 1, Results = [Claimed()] });
            wire.Add(after);
            using var bridge = new BridgeApiClient(new HttpClient(wire) { BaseAddress = new Uri("http://test.invalid") });
            bridge.BindLiveMatch(new() { IsInGame = true, GameId = before.Meta.GameId, LoadId = before.Meta.LoadId,
                PluginVersion = before.Meta.BridgeVersion, Turn = 8, NumberOfMajorEmpires = 4 });
            bridge.BindPlayerTurn(8);
            var ctx = new ToolSessionContext(8, 1, new() { MapDiskSyncMode = "Disabled" }, bridge, null!, null!);
            var call = Select(second, "61", 2, 1);
            var args = TurnToolCatalog.ParseArgumentsToStringMap(tool, call.ArgumentsJson);
            var outcome = new Orders().ExecuteAsync(ctx, call, TurnToolCatalog.AllSpecs[tool], args, before, default)
                .GetAwaiter().GetResult();
            var (cmd, ticket) = outcome.AuditedActions.Single();
            Assert(cmd.Parameters["armyGuid"] == "61" && cmd.Parameters["tileIndex"] == "14" &&
                cmd.ActionId == second && ticket.ActionId == second && ticket.PostOrderResponseValue == 2 &&
                !outcome.Succeeded && outcome.ErrorCode == "Invalid" && OrderAudit.Kind(ticket) == OrderAudit.Rejected &&
                OrderAudit.VerifiedActions([ticket]) == 0 && wire.Replies.Count == 0 &&
                wire.Requests.Select(x => x.Split(' ')[0]).SequenceEqual(new[] { "POST", "GET" }),
                "The failed order gained credit, changed sites or was retried.");
            string text = outcome.Feedback;
            var proof = ToolDeliveryProof.Capture(text, 1, 8, before, outcome.UpdatedView, tool, call.ArgumentsJson, action: second);
            Assert(text == "ERROR [Invalid] " + Orders.SiteRejection(cmd, ticket, before) &&
                text.Contains("Player path to (2,1) with maxTurns=1 returned Success. The combined order was rejected.") &&
                text.Contains("Rechecked camp site (2,1) at F76. ArmyActionHelper.FillCreateCampFailures flags=TerritoryAlreadyClaimed.") &&
                !text.Contains("E2") && !text.Contains("BeingSettled") && !text.Contains("camp name") && !text.Contains("Test camp") &&
                !text.Contains("805") && !text.Contains("(1,1)") && !text.Contains("No order sent.") &&
                proof is { InputFrame: 75, ReturnedFrame: 76, InputObservation: 15, ReturnedObservation: 16 } &&
                proof.HasFullBody(text) && !proof.HasFullBody(text.Replace("F76", "F75")),
                "A later map reading displaced the original refusal or its recheck clock.");
            var next = Map(outcome.UpdatedView!);
            Assert(next.Contains("Owner=E2(BeingSettled,settlementId=805") && !next.Contains("Owner=E2(Camp"),
                "The refreshed map lost the visible neighboring site or reported a completed camp.");
        });

        run("R300 camp claim hides foreign center details behind fog and preserves the public border", () =>
        {
            var v = View(76);
            var area = v.Map.ExploredTerritories.Single();
            area.Claimed = true; area.OwnerEmpireIndex = null;
            v.Map.ExploredHexTiles.Single(h => h.TileIndex == 13).VisibilityState = "ExploredFogged";
            v.Map.VisibleTileCount--;
            PlayerViewBoundary.Check(v, 1, v.Meta.GameId, 8);
            Assert(LiveMapDatabase.ExecuteMapHex(v, 2, 1, null, null, 0).Contains("Owner=Unknown (claimed)"),
                "An unidentified border acquired a claimant or became unclaimed.");
            area.OwnerEmpireIndex = 2;
            PlayerViewBoundary.Check(v, 1, v.Meta.GameId, 8);
            string map = LiveMapDatabase.ExecuteMapHex(v, 2, 1, null, null, 0);
            Assert(map.Contains("Owner=E2(Unknown") && !map.Contains("BeingSettled") && !map.Contains("settlementId="),
                "The visible target supplied a hidden center.");
            area.SettlementCenterTileIndex = 13;
            area.SettlementGuid = 805;
            area.SettlementStatus = "BeingSettled";
            try { PlayerViewBoundary.Check(v, 1, v.Meta.GameId, 8); }
            catch (InvalidDataException) { return; }
            throw new InvalidOperationException("A foreign center under fog passed the player boundary.");
        });

        run("R300 camp claim requires a visible target and a single current safe recheck", () =>
        {
            var v = View(75);
            var cmd = Command(v, Select(second, "61", 2, 1));
            foreach (var alter in new Action<GameActionResultDto>[] { t => t.ActionId = first, t => t.ValidationFrame = 74,
                t => t.ValidationReadings.Add(t.ValidationReadings.Single()), t => t.ValidationStatus = "Unavailable",
                t => t.ValidationReadings[0].Masks[0].Names = ["TerritoryAlreadyClaimed", "TileIsOccupied"] })
            {
                var t = Claimed();
                alter(t);
                string line = Orders.SiteRejection(cmd, t, v)!;
                Assert(!line.Contains("TerritoryAlreadyClaimed") && !line.Contains("TileIsOccupied") &&
                    !line.Contains(t.Message), "An unsafe or unrelated recheck supplied a claim.");
            }
            v.Map.ExploredHexTiles.Single(h => h.TileIndex == 14).VisibilityState = "ExploredFogged";
            string fog = Orders.SiteRejection(cmd, Claimed(), v)!;
            Assert(!fog.Contains("TerritoryAlreadyClaimed") && !fog.Contains("Player path"), "Fog exposed a path or a site.");
        });

        run("R296 camp selection keeps two orders, two scopes and their original responses separate", () =>
        {
            // The first formation has exhausted movement, so normal arrival polling can stop on its next frame.
            var start = View(71);
            var fresh = View(75);
            var end = View(76);
            end.Map.ExploredHexTiles.Single(h => h.TileIndex == 14).VisibilityState = "ExploredFogged";
            end.Map.VisibleTileCount--;
            PlayerViewBoundary.Check(end, 1, start.Meta.GameId, 8);
            var wire = new ScriptedObservations();
            void Enqueue(GameActionResultDto ticket) => wire.Add(new GameActionBatchResponse
            {
                EmpireIndex = 1, Turn = 8, TotalCommands = 1, Results = [ticket],
                FailedCount = ticket.Succeeded ? 0 : 1, SucceededCount = ticket.Succeeded ? 1 : 0
            });
            Enqueue(Accepted());
            wire.Add(View(74));
            wire.Add(fresh);
            Enqueue(Unposted());
            wire.Add(end);
            using var bridge = new BridgeApiClient(new HttpClient(wire) { BaseAddress = new Uri("http://test.invalid") });
            bridge.BindLiveMatch(new() { IsInGame = true, GameId = start.Meta.GameId, LoadId = start.Meta.LoadId,
                PluginVersion = start.Meta.BridgeVersion, Turn = 8, NumberOfMajorEmpires = 4 });
            bridge.BindPlayerTurn(8);
            var ctx = new ToolSessionContext(8, 1, new() { MapDiskSyncMode = "Disabled" }, bridge, null!, null!);
            ToolProcessOutcome Submit(LlmToolCall call, EmpireCompleteHumanView page)
            {
                PlayerViewBoundary.Check(page, 1, start.Meta.GameId, 8);
                var args = TurnToolCatalog.ParseArgumentsToStringMap(call.Name, call.ArgumentsJson);
                var result = new Orders().ExecuteAsync(ctx, call, TurnToolCatalog.AllSpecs[tool], args, page, default)
                    .GetAwaiter().GetResult();
                var (cmd, reply) = result.AuditedActions.Single();
                Assert(cmd.ActionId == call.Id && reply.ActionId == call.Id && cmd.Parameters.Count == 4 &&
                    cmd.ActionType == "goto_and_settle" && cmd.Parameters["convertIntoCity"] == "false" &&
                    !result.Succeeded && OrderAudit.VerifiedActions([reply]) == 0, "Changed the command or credited an effect.");
                ctx.RecordToolOutcomeForRejectionFeedback(tool, result.TargetKey, false, result.ErrorCode, result.Feedback);
                return result;
            }

            var a = Select(first, "51", 1, 4);
            var pending = Submit(a, start);
            var accepted = pending.AuditedActions.Single().Res;
            var body = ToolDeliveryProof.Capture(pending.Feedback, 1, 8, start, pending.UpdatedView, tool, a.ArgumentsJson, action: a.Id);
            Assert(pending.ErrorCode == OrderAudit.Pending && pending.TargetKey == "found_outpost:51" &&
                pending.Feedback == "WARNING [PendingOrUnverified] " + observation && accepted.VerificationMessage == observation &&
                accepted.Succeeded && accepted.PostOrderResponseValue == 1 && OrderAudit.Kind(accepted) == OrderAudit.Pending &&
                ctx.NeedsFreshViewBeforeNextMutation && body is { InputFrame: 71, ReturnedFrame: 74, March: null, Route: null },
                "An old destination acquired new movement, settlement or retry credit.");

            var next = ctx.RefreshViewAfterMutationAsync(pending.UpdatedView, true, false, default, 0).GetAwaiter().GetResult();
            Assert(!ctx.NeedsFreshViewBeforeNextMutation && next.Meta.SandboxFrame == 75, "Pending actions still require a fresh read.");
            var b = Select(second, "61", 2, 1);
            var denied = Submit(b, next);
            var local = denied.AuditedActions.Single().Res;
            var other = ToolDeliveryProof.Capture(denied.Feedback, 1, 8, next, denied.UpdatedView, tool, b.ArgumentsJson, action: b.Id);
            Assert(denied.TargetKey == "found_outpost:61" && denied.ErrorCode == "PlayerPathUnavailable" &&
                denied.Feedback == "ERROR [PlayerPathUnavailable] " + rejection && local.OrderType == "" &&
                local.PostOrderResponse == null && local.PathResultStatus == null && OrderAudit.Kind(local) == OrderAudit.Rejected &&
                other is { InputFrame: 75, ReturnedFrame: 76, Route: null } && other.HasFullBody(denied.Feedback) &&
                !other.HasFullBody(pending.Feedback) && body!.HasFullBody(pending.Feedback) && !body.HasFullBody(denied.Feedback),
                "A refresh, a raw message or the other army's response displaced this input.");
            var history = ctx.CollectTopUnrecoverableRejections();
            Assert(history.Count == 2 && history.Count(h => h.EndsWith(pending.Feedback, StringComparison.Ordinal)) == 1 &&
                history.Count(h => h.EndsWith(denied.Feedback, StringComparison.Ordinal)) == 1 &&
                wire.Replies.Count == 0 && wire.Requests.Select(s => s.Split(' ')[0]).SequenceEqual(new[] { "POST", "GET", "GET", "POST", "GET" }),
                "A choice was retried, replaced or lost from the two scopes.");
        });

        run("R296 camp selection separates an old goal from a new route or a new settlement", () =>
        {
            var a = View(71);
            var b = View(74);
            var cmd = Command(a, Select(first, "51", 1, 4));
            var ticket = Accepted();
            var old = Orders.VerifySimulationStateDiffOutcome(1, cmd, ticket, a, b);
            Assert(old.Outcome == OrderOutcomeKind.PendingOrUnverified && old.Feedback == observation &&
                !Orders.IsVerifiedInTransitGoToAndSettle(cmd, ticket, a, b) &&
                !old.Feedback.Contains(Orders.RouteCommittedInTransitTag), "A prior route was relabeled as newly committed.");
            var actor = a.Military.OwnArmies[0];
            actor.GoToDestinationTileIndex = actor.GoToDestinationTurn = null;
            actor.OwnCondition.HasGoToAction = false;
            var route = Orders.VerifySimulationStateDiffOutcome(1, cmd, ticket, a, b);
            Assert(route.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                route.Feedback.StartsWith("[RouteCommittedInTransit]") && !route.Feedback.Contains("same destination"),
                "The new route lost its original evidence.");
            var landed = View(79);
            landed.Military.OwnArmies.RemoveAt(0);
            landed.Military.OwnArmyCount = landed.Military.OwnArmiesTotalCount = 1;
            landed.Map.ExploredHexTiles[0].VisibleArmyGuid = 0;
            landed.Settlements.Add(new() { SettlementGuid = 123, TileIndex = 13, Column = 1, Row = 1, MainTerritoryIndex = 8, Status = "Camp" });
            var area = landed.Map.ExploredTerritories.Single();
            area.Claimed = true;
            area.OwnerEmpireIndex = 1;
            area.SettlementGuid = 123;
            area.SettlementCenterTileIndex = 13;
            // The optional notice must not stop normal polling while movement is still possible.
            var start = View(71);
            var mid = View(74);
            foreach (var page in new[] { start, mid })
            {
                var member = page.Military.OwnArmies[0].Units[0];
                member.MovementRatio = 0.5f;
                member.MovementRatioExact = 0.5m;
            }
            int polls = 0;
            var end = Orders.ReadArrivalAsync(cmd, ticket, start, mid,
                (_, _) => ++polls == 1 ? Task.FromResult(landed) : throw new InvalidOperationException("Extra arrival read."),
                () => false, default).GetAwaiter().GetResult();
            var completed = Orders.VerifySimulationStateDiffOutcome(1, cmd, ticket, start, end);
            Assert(polls == 1 && ReferenceEquals(end, landed) &&
                completed.Outcome == OrderOutcomeKind.Applied && completed.Feedback.StartsWith("Founded Camp") &&
                !completed.Feedback.Contains("same destination") && old.Feedback == observation,
                "The new notice displaced a real site or rewrote a prior reading.");
        });

        run("R296 camp selection rejects stale, contradictory or unbound observations of a prior destination", () =>
        {
            foreach (string variant in new[] { "seat", "game", "load", "turn", "owner", "world", "frame", "sequence",
                "time", "offset", "partial", "dead", "prior fog", "fog", "position", "duplicate", "member", "roster",
                "overlap", "army flag", "formation", "lock", "participant", "explore", "retreat", "eta", "no eta",
                "prior flag", "action", "diverted", "goal territory", "claim", "unknown", "site", "prior site",
                "territory conflict", "binding", "path", "post", "outcome", "flags", "timeout", "other mode", "extra" })
            {
                var a = View(71);
                var b = View(74);
                var cmd = Command(a, Select(first, "51", 1, 4));
                var ticket = Accepted();
                var unit = b.Military.OwnArmies[0];
                var site = b.Map.ExploredHexTiles.Single(h => h.TileIndex == 13);
                var area = b.Map.ExploredTerritories.Single();
                switch (variant)
                {
                    case "seat": b.Meta.EmpireIndex = 2; break;
                    case "game": b.Meta.GameId = "other"; break;
                    case "load": b.Meta.LoadId = "other"; break;
                    case "turn": b.Meta.Turn++; break;
                    case "owner": b.Meta.EmpireGuid++; break;
                    case "world": b.Meta.WorldWrap = !a.Meta.WorldWrap; break;
                    case "frame": b.Meta.SandboxFrame = a.Meta.SandboxFrame; break;
                    case "sequence": b.Meta.SeatObservationSequence = a.Meta.SeatObservationSequence; break;
                    case "time": b.Meta.CapturedAtUtc = a.Meta.CapturedAtUtc; break;
                    case "offset": b.Meta.CapturedAtUtc = b.Meta.CapturedAtUtc.ToOffset(TimeSpan.FromHours(1)); break;
                    case "partial": b.UnavailableSections.Add("Map"); break;
                    case "dead": b.Meta.IsAlive = false; break;
                    case "prior fog": a.Map.ExploredHexTiles.Single(h => h.TileIndex == 13).VisibilityState = "ExploredFogged"; break;
                    case "fog": site.VisibilityState = "ExploredFogged"; break;
                    case "position": unit.TileIndex = unit.Column = 1; break;
                    case "duplicate": b.Map.ExploredHexTiles.Add(site); break;
                    case "member": unit.Units[0].UnitGuid++; break;
                    case "roster": unit.OwnCondition.OwnRosterVerified = null; break;
                    case "overlap": b.Military.OwnArmies[1].Units[0].UnitGuid = unit.Units[0].UnitGuid; break;
                    case "army flag": b.Map.ExploredHexTiles[0].VisibleArmyGuid = 0; break;
                    case "formation": unit.OwnerEmpireIndex = 0; break;
                    case "lock": unit.IsLocked = true; break;
                    case "participant": unit.ViewerBattleSlot = 0; break;
                    case "explore": unit.IsAutoExplore = true; break;
                    case "retreat": unit.IsRetreating = true; break;
                    case "eta": unit.GoToDestinationTurn++; break;
                    case "no eta": unit.GoToDestinationTurn = null; break;
                    case "prior flag": a.Military.OwnArmies[0].OwnCondition.HasGoToAction = false; break;
                    case "action": unit.OwnCondition.HasGoToAction = null; break;
                    case "diverted": unit.GoToDestinationTileIndex = 14; break;
                    case "goal territory": site.TerritoryIndex++; break;
                    case "claim": area.Claimed = true; break;
                    case "unknown": area.Claimed = null; break;
                    case "site": b.Settlements.Add(new() { TileIndex = 13 }); break;
                    case "prior site": a.Settlements.Add(new() { TileIndex = 13 }); break;
                    case "territory conflict": b.Map.ExploredTerritories.Add(area); break;
                    case "binding": ticket.ActionId = second; break;
                    case "path": ticket.PathResultStatus = null; break;
                    case "post": ticket.PostOrderResponseValue = 2; break;
                    case "outcome": ticket.OutcomeKind = OrderOutcomeKind.Failed; break;
                    case "flags": ticket.EngineFailureFlags = ["Rejected"]; break;
                    case "timeout": ticket.IsTimeout = true; break;
                    case "other mode": cmd.Parameters["convertIntoCity"] = "true"; break;
                    case "extra": cmd.Parameters["acceptDirectTransition"] = "false"; break;
                    default: throw new ArgumentOutOfRangeException(nameof(variant));
                }
                var result = Orders.VerifySimulationStateDiffOutcome(1, cmd, ticket, a, b);
                Assert(result.Outcome == OrderOutcomeKind.PendingOrUnverified && !result.Feedback.Contains("same destination") &&
                    !result.Feedback.Contains(Orders.RouteCommittedInTransitTag), "Unsound destination observation: " + variant);
                if (variant is "eta" or "action" or "extra" or "claim" or "prior site" or "partial")
                    Assert(result.Feedback == oldWait, "Original fallback changed: " + variant);
            }
        });

        run("R296 camp selection echoes only the submitted visible search, with no verdict or inferred reason", () =>
        {
            var v = View(75);
            var cmd = Command(v, Select(second, "61", 2, 1));
            var ticket = Unposted();
            string Read() => Orders.SiteRejection(cmd, ticket, v)!;
            Assert(Read() == rejection, "Missing the exact visible request.");
            ticket.Message = "Different private diagnostic";
            Assert(Read() == rejection && !Read().Contains("Player path") && !Read().Contains("retry"),
                "The absence of a route verdict revealed a reason or recommended a retry.");
            ticket.PathResultStatus = "Fail";
            Assert(Read().Contains("Player path to (2,1) with maxTurns=1 returned Fail.") &&
                Read().Contains("No settlement order was posted.") && !Read().Contains("No route verdict"),
                "A real visible path status lost its original meaning.");
            ticket.PathResultStatus = "Success";
            ticket.OrderType = "OrderGoToAndSettle";
            ticket.OrderResponse = ticket.PostOrderResponse = "Invalid";
            ticket.PostOrderResponseValue = 2;
            Assert(Read().Contains("combined order was rejected") && !Read().Contains("No order sent."),
                "A posted rejection was confused with a local search.");

            // A fresh, explicit input has its own receipt. It cannot explain an earlier refusal.
            var later = View(79);
            var actor = later.Military.OwnArmies[1];
            actor.GoToDestinationTileIndex = 14;
            actor.GoToDestinationTurn = 1;
            actor.OwnCondition.HasGoToAction = true;
            var separate = Command(v, Select("new-choice", "61", 2, 5));
            var readback = Orders.VerifySimulationStateDiffOutcome(1, separate, Accepted(separate.ActionId), v, later);
            Assert(separate.Parameters["maxTurns"] == "5" && Orders.ValidateAgainstLiveState(separate, v) == null &&
                readback.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                readback.Feedback.StartsWith("[RouteCommittedInTransit]") && Orders.SiteRejection(cmd, Unposted(), v) == rejection,
                "A later manual choice was blocked or used to rewrite an earlier search.");
        });

        run("R296 camp selection never reinterprets unbound, hidden or possibly posted searches", () =>
        {
            foreach (string variant in new[] { "action", "id", "success", "timeout", "uncertain", "status", "code", "post",
                "order", "submitted", "failure", "flags", "frame", "checks", "sight", "absent", "duplicate", "actor",
                "own flag", "actor count", "owner", "clock", "version", "army spelling", "tile spelling", "limit", "key",
                "options", "convert", "same cell", "different tool" })
            {
                var v = View(75);
                var cmd = Command(v, Select(second, "61", 2, 1));
                var ticket = Unposted();
                var tile = v.Map.ExploredHexTiles.Single(h => h.TileIndex == 14);
                switch (variant)
                {
                    case "action": ticket.ActionType = "move_army"; break;
                    case "id": ticket.ActionId = first; break;
                    case "success": ticket.Succeeded = true; break;
                    case "timeout": ticket.IsTimeout = true; break;
                    case "uncertain": ticket.OutcomeKind = OrderOutcomeKind.PendingOrUnverified; break;
                    case "status": ticket.PathResultStatus = "Unknown"; break;
                    case "code": ticket.OrderResponse = "Invalid"; break;
                    case "post": ticket.PostOrderResponseValue = 2; break;
                    case "order": ticket.OrderType = "OrderGoToAndSettle"; break;
                    case "submitted": ticket.SubmittedTargetTile = 14; break;
                    case "failure": ticket.FailureCode = "Unverified"; break;
                    case "flags": ticket.EngineFailureFlags = ["Hidden"]; break;
                    case "frame": ticket.ValidationFrame = 75; break;
                    case "checks": ticket.ValidationReadings = []; break;
                    case "sight": tile.VisibilityState = "ExploredFogged"; break;
                    case "absent": v.Map.ExploredHexTiles.Remove(tile); break;
                    case "duplicate": v.Map.ExploredHexTiles.Add(tile); break;
                    case "actor": v.Military.OwnArmies[1].OwnerEmpireIndex = 3; break;
                    case "own flag": v.Map.ExploredHexTiles[2].VisibleArmyGuid = 0; break;
                    case "actor count": v.Military.OwnArmiesTotalCount++; break;
                    case "owner": v.Meta.EmpireGuid = 0; break;
                    case "clock": v.Meta.SeatObservationSequence = null; break;
                    case "version": v.Meta.BridgeVersion = "0.6.19"; break;
                    case "army spelling": cmd.Parameters["armyGuid"] = "061"; break;
                    case "tile spelling": cmd.Parameters["tileIndex"] = "014"; break;
                    case "limit": cmd.Parameters["maxTurns"] = "01"; break;
                    case "key": cmd.Parameters.Remove("maxTurns"); cmd.Parameters["MaxTurns"] = "1"; break;
                    case "options": cmd.Parameters["acceptDirectTransition"] = "false"; break;
                    case "convert": cmd.Parameters["convertIntoCity"] = "true"; break;
                    case "same cell": cmd.Parameters["tileIndex"] = "2"; break;
                    case "different tool": cmd.ActionType = ticket.ActionType = "found_outpost"; break;
                    default: throw new ArgumentOutOfRangeException(nameof(variant));
                }
                string text = Orders.SiteRejection(cmd, ticket, v)!;
                Assert(!text.Contains("No order sent.") && !text.Contains("maxTurns=") &&
                    !text.Contains("Player path") && !text.Contains("diagnostic") && !text.Contains("Hidden"),
                    "An unverified search gained an input receipt: " + variant);
                if (variant is "sight" or "absent" or "duplicate" or "version" or "options")
                    Assert(text == oldRejection, "Original rejection changed: " + variant);
            }
        });

        run("R296 camp selection keeps the remembered-site boundary and limits the signed first line", () =>
        {
            var a = View(71);
            var b = View(74);
            var call = Select(second, "61", 2, 1);
            var target = a.Map.ExploredHexTiles.Single(h => h.TileIndex == 14);
            target.VisibilityState = "ExploredFogged";
            var remembered = Command(a, call);
            var cursor = Unposted();
            cursor.OrderResponse = "SettlementCursorUnconfirmed";
            string fog = Orders.SiteRejection(remembered, cursor, a)!;
            Assert(remembered.Parameters.Count == 8 && fog.Contains("No route or site details are available under fog.") &&
                !fog.Contains("map_route") && !fog.Contains("No route verdict"), "A remembered site acquired a visible search.");
            target.VisibilityState = "LiveVisible";

            string limit = int.MaxValue.ToString(CultureInfo.InvariantCulture);
            string id = ulong.MaxValue.ToString(CultureInfo.InvariantCulture);
            foreach (var v in new[] { a, b })
            {
                v.Military.OwnArmies[0].ArmyGuid = v.Map.ExploredHexTiles[0].VisibleArmyGuid = ulong.MaxValue;
                v.Meta.SandboxFrame += 1000000000;
            }
            var cmd = Command(a, Select(first, id, 1, int.MaxValue));
            var pending = Orders.VerifySimulationStateDiffOutcome(1, cmd, Accepted(), a, b);
            var line = "WARNING [PendingOrUnverified] " + pending.Feedback;
            var local = Unposted();
            local.ActionId = first;
            string declined = "ERROR [PlayerPathUnavailable] " + Orders.SiteRejection(cmd, local, a);
            Assert(pending.Outcome == OrderOutcomeKind.PendingOrUnverified && line.Contains("Do not resend.") &&
                declined.Contains("No order sent.") && declined.Contains("No route verdict shown.") &&
                new[] { line, declined }.All(value => value.Length <= 180 && !value.Contains('\n') &&
                    value.Contains(id) && value.Contains("13 (1,1)") && value.Contains("maxTurns=" + limit)),
                "A long input obscured the selection or the disposition.");
        });
    }
}
