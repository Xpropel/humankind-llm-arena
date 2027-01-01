using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Orders = HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunStationaryCamp315Tests(Action<string, Action> run, Func<int, EmpireCompleteHumanView> page,
        Func<LlmToolCall> select, Func<GameActionResultDto> accepted)
    {
        const string receipt = "Accepted. Army 51 already had GoTo (1,1). 0 MP on both reads. Camp queue unconfirmed. Recheck first.";
        GameActionResultDto Ticket()
        {
            var ticket = accepted();
            ticket.PathResultStatus = null;
            ticket.Message = "Private route diagnostic";
            return ticket;
        }

        run("R315 move and found separates posted orders from queued camps even with no movement left", () =>
        {
            var a = page(71);
            var b = page(74);
            var call = select();
            var wire = new ScriptedObservations();
            wire.Add(new GameActionBatchResponse { EmpireIndex = 1, Turn = 8, TotalCommands = 1,
                SucceededCount = 1, Results = [Ticket()] });
            wire.Add(b);
            using var bridge = new BridgeApiClient(new HttpClient(wire) { BaseAddress = new Uri("https://bridge.invalid/") });
            bridge.BindLiveMatch(new() { IsInGame = true, GameId = a.Meta.GameId, LoadId = a.Meta.LoadId,
                PluginVersion = a.Meta.BridgeVersion, Turn = 8, NumberOfMajorEmpires = 4 });
            bridge.BindPlayerTurn(8);
            var ctx = new ToolSessionContext(8, 1, new() { MapDiskSyncMode = "Disabled" }, bridge, null!, null!);
            var args = TurnToolCatalog.ParseArgumentsToStringMap(call.Name, call.ArgumentsJson);
            var result = new Orders().ExecuteAsync(ctx, call, TurnToolCatalog.AllSpecs[call.Name], args, a, default)
                .GetAwaiter().GetResult();
            var (cmd, reply) = result.AuditedActions.Single();
            var d = ToolDeliveryProof.Capture(result.Feedback, 1, 8, a, result.UpdatedView, call.Name, call.ArgumentsJson, action: call.Id);
            Assert(result.ErrorCode == OrderAudit.Pending && !result.Succeeded && reply.Succeeded &&
                reply.PostOrderResponseValue == 1 && reply.PathResultStatus == null && cmd.ActionId == call.Id &&
                reply.VerificationMessage == receipt && result.Feedback == "WARNING [PendingOrUnverified] " + receipt &&
                result.Feedback.Length <= 180 && OrderAudit.Kind(reply) == OrderAudit.Pending && OrderAudit.VerifiedActions([reply]) == 0 &&
                d is { InputFrame: 71, ReturnedFrame: 74, March: null, Route: null } && d.HasFullBody(result.Feedback) &&
                !d.HasFullBody(result.Feedback.Replace("unconfirmed", "confirmed")) &&
                wire.Requests.Count(s => s.StartsWith("POST ", StringComparison.Ordinal)) == 1 && wire.Replies.Count == 0,
                "A prior GoTo must not certify a path, a new queue or an applied settlement.");
        });

        run("R315 the stationary camp message needs matching exact zero movement on every member", () =>
        {
            foreach (var before in new[] { true, false })
            foreach (var variant in new[] { "exact", "approximate", "tiny", "partial", "speed", "continue", "unknown" })
            {
                var a = page(71);
                var b = page(74);
                var call = select();
                var cmd = Orders.TranslateToBridgeCommand(call.Id, call.Name,
                    TurnToolCatalog.ParseArgumentsToStringMap(call.Name, call.ArgumentsJson), a).Cmd!;
                var actor = (before ? a : b).Military.OwnArmies[0];
                var member = actor.Units.Single();
                switch (variant)
                {
                    case "exact": member.MovementRatioExact = null; break;
                    case "approximate": member.MovementRatio = 1; break;
                    case "tiny": member.MovementRatioExact = .001m; member.MovementRatio = .001f; break;
                    case "partial":
                        foreach (var v in new[] { a, b })
                        {
                            var u = v.Military.OwnArmies[0];
                            u.UnitsTotalCount++;
                            u.Units.Add(new() { UnitGuid = 88, DefinitionName = "Scout", HealthRatio = 1,
                                MovementRatio = 0, MovementRatioExact = 0 });
                        }
                        actor.Units[1].MovementRatio = .5f;
                        actor.Units[1].MovementRatioExact = .5m;
                        break;
                    case "speed": actor.MovementSpeed = 0; break;
                    case "continue": actor.OwnCondition.CanFurtherGoToAction = true; break;
                    case "unknown": actor.OwnCondition.CanFurtherGoToAction = null; break;
                }
                var result = Orders.VerifySimulationStateDiffOutcome(1, cmd, Ticket(), a, b);
                Assert(!result.Feedback.Contains("0 MP on both reads") && result.Outcome == OrderOutcomeKind.PendingOrUnverified,
                    "Incomplete or contradictory movement evidence: " + variant);
            }
        });

        run("R315 the camp acknowledgement is unavailable for unsupported paths or ambiguous selections", () =>
        {
            foreach (var variant in new[] { "empty", "other", "failed", "site", "hidden", "order", "post", "rejected",
                "previous", "shift", "clock", "estimate", "route", "member", "override", "unbound", "status", "seat" })
            {
                var a = page(71);
                var b = page(74);
                var call = select();
                var cmd = Orders.TranslateToBridgeCommand(call.Id, call.Name,
                    TurnToolCatalog.ParseArgumentsToStringMap(call.Name, call.ArgumentsJson), a).Cmd!;
                var ticket = Ticket();
                var actor = b.Military.OwnArmies[0];
                switch (variant)
                {
                    case "empty": ticket.PathResultStatus = ""; break;
                    case "other": ticket.PathResultStatus = "Unknown"; break;
                    case "failed": ticket.PathResultStatus = "Fail"; break;
                    case "site": b.Settlements.Add(new() { TileIndex = 13 }); break;
                    case "hidden": b.Map.ExploredHexTiles.Single(x => x.TileIndex == 13).VisibilityState = "ExploredFogged"; break;
                    case "order": ticket.OrderResponse = "Invalid"; break;
                    case "post": ticket.PostOrderResponseValue = null; break;
                    case "rejected": ticket.Succeeded = false; break;
                    case "previous": a.Military.OwnArmies[0].GoToDestinationTileIndex = 14; break;
                    case "shift": actor.TileIndex++; break;
                    case "clock": b.Meta.CapturedAtUtc = a.Meta.CapturedAtUtc; break;
                    case "estimate": actor.GoToDestinationTurn++; break;
                    case "route": actor.GoToDestinationTileIndex = 14; break;
                    case "member": actor.Units[0].UnitGuid = 88; break;
                    case "override": cmd.Parameters["acceptFriendlyAtDestination"] = "true"; break;
                    case "unbound": ticket.ActionId = "different"; break;
                    case "status": ticket.ValidationStatus = "Rechecked"; break;
                    case "seat": b.Meta.EmpireIndex = 3; break;
                }
                var result = Orders.VerifySimulationStateDiffOutcome(1, cmd, ticket, a, b);
                Assert(!result.Feedback.Contains("already had GoTo") && !result.Feedback.Contains("Camp queue unconfirmed"),
                    "Borrowed an unverified destination receipt: " + variant);
            }
        });
    }
}
