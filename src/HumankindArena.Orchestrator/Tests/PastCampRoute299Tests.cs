using System.Globalization;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Orders = HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPastCampRoute299Tests(Action<string, Action> run)
    {
        const string tool = "found_outpost";
        const string warning = "WARNING [PendingOrUnverified] ";
        const string saved = "T9 F47 army 4107 had an active route to (4,28). Founding was unconfirmed. Recheck the army before reissuing.";

        static EmpireCompleteHumanView Page(bool after, ulong army, bool details, bool stayed)
        {
            var view = TacticalView(1);
            var m = view.Meta;
            m.Turn = 9;
            m.BridgeVersion = ArenaRelease.Current;
            m.EmpireGuid = 91;
            m.IsReady = false;
            m.IsAlive = true;
            m.WorldWidth = m.WorldHeight = 40;
            m.SandboxFrame = after ? 47 : 41;
            m.ObservationSequence = after ? 82 : 73;
            m.SeatObservationSequence = after ? 23 : 21;
            m.CapturedAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(m.SandboxFrame);
            view.Map.TotalWorldTiles = 1600;
            var selected = view.Map.ExploredHexTiles[3];
            selected.TileIndex = 1124;
            selected.Column = 4;
            selected.Row = 28;
            selected.VisibilityState = "ExploredFogged";
            int pos = after && !stayed ? 2 : 0;
            view.Map.ExploredHexTiles[pos].VisibleArmyGuid = army;
            view.Military.ActiveBattles.Clear();
            view.Military.OwnArmyCount = view.Military.OwnArmiesTotalCount = 1;
            view.Military.OwnArmies = [new()
            {
                ArmyGuid = army, OwnerEmpireIndex = 1, Column = pos, Row = 0, TileIndex = pos,
                MovementSpeed = 4, State = "Idle", IsAutoExplore = false, IsLocked = false,
                GoToDestinationTileIndex = after ? 1124 : null, GoToDestinationTurn = after ? 2 : null,
                UnitsTotalCount = 1, Units = [new() { UnitGuid = 902, DefinitionName = "SyntheticUnit",
                    MovementRatio = after ? 0 : 1, MovementRatioExact = details ? (after ? 0m : 1m) : null }],
                OwnCondition = new() { OwnRosterVerified = true, HasGoToAction = after,
                    CanFurtherGoToAction = false, IsLockedByBattle = false }
            }];
            return view;
        }

        static void Check(string variation, bool details = false, bool wide = false, bool stayed = false)
        {
            ulong army = wide ? ulong.MaxValue : 4107UL;
            string id = army.ToString(CultureInfo.InvariantCulture);
            var before = Page(false, army, details, stayed);
            var after = Page(true, army, details, stayed);
            var input = before.Military.OwnArmies.Single();
            var actor = after.Military.OwnArmies.Single();
            if (variation == "independent battle")
                after.Military.ActiveBattles.Add(TacticalView(1).Military.ActiveBattles.Single());
            var call = new LlmToolCall
            {
                Id = "synthetic-route", Name = tool,
                ArgumentsJson = JsonSerializer.Serialize(new { armyId = id, mode = "move", x = 4, y = 28,
                    maxTurns = 7, convertIntoCity = false })
            };
            var args = TurnToolCatalog.ParseArgumentsToStringMap(tool, call.ArgumentsJson);
            var cmd = Orders.TranslateToBridgeCommand(call.Id, tool, args, before).Cmd!;
            var p = cmd.Parameters;
            Assert(p.Count == 8 && p["siteSight"] == "ExploredFogged" && p["observedRoster"] == "902" &&
                Orders.ValidateAgainstLiveState(cmd, before) == null, "Synthetic cursor did not bind.");
            var ticket = new GameActionResultDto
            {
                ActionId = call.Id, ActionType = "goto_and_settle", OrderType = "OrderGoToAndSettle", Succeeded = true,
                OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1,
                OutcomeKind = OrderOutcomeKind.PendingOrUnverified
            };
            var read = Orders.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, after);
            Assert(read.Outcome == OrderOutcomeKind.PendingOrUnverified && read.Feedback.StartsWith("[RouteCommittedInTransit]") &&
                read.Feedback.Contains(" Observed F41 ") == details &&
                read.Feedback.Contains("NEW ACTIVE BATTLE ALERT") == (variation == "independent battle"),
                "The generated receipt missed the intended branch.");
            ticket.VerificationMessage = read.Feedback;
            string scope = ToolSessionContext.BuildTargetScopeKey(TurnToolCatalog.AllSpecs[tool], args);
            var result = new ToolProcessOutcome(false, warning + read.Feedback, [(cmd, ticket)], after, OrderAudit.Pending, scope);
            var ctx = new ToolSessionContext(9, 1, new(), null!, null!, null!)
                { NeedsFreshViewBeforeNextMutation = true, CurrentRoundIndex = 4 };

            switch (variation)
            {
                case "bound": case "independent battle": case "other update": break;
                case "unread metadata": after.Map.ExploredHexTiles[3].DistrictName = "SyntheticHiddenField"; break;
                case "legacy": before.Meta.BridgeVersion = after.Meta.BridgeVersion = "0.6.19"; break;
                case "load": after.Meta.LoadId = "other"; break;
                case "seat": after.Meta.EmpireIndex = 2; break;
                case "viewer": after.Meta.EmpireGuid++; break;
                case "turn": after.Meta.Turn++; break;
                case "frame": after.Meta.SandboxFrame = before.Meta.SandboxFrame; break;
                case "seat clock": after.Meta.SeatObservationSequence = before.Meta.SeatObservationSequence; break;
                case "utc": after.Meta.CapturedAtUtc = before.Meta.CapturedAtUtc; break;
                case "wake": ctx.ReplyOnlyGuidance = true; break;
                case "input closed": ctx.MarkRefreshFailed(); break;
                case "wrong round": ctx.CurrentRoundIndex++; break;
                case "scope": result = result with { TargetKey = "found_outpost:77" }; break;
                case "actor": call.ArgumentsJson = call.ArgumentsJson.Replace(id, "5000"); break;
                case "site": call.ArgumentsJson = call.ArgumentsJson.Replace("\"y\":28", "\"y\":29"); break;
                case "extra key": call.ArgumentsJson = "{\"x\":4," + call.ArgumentsJson[1..]; break;
                case "horizon": p["maxTurns"] = "6"; break;
                case "notation": p["expectedOrigin"] = "00"; break;
                case "cursor": p["fromFrame"] = "40"; break;
                case "city": p["convertIntoCity"] = "true"; break;
                case "not remembered": p["siteSight"] = "Detected"; break;
                case "missing cursor": p.Remove("observedRoster"); break;
                case "other tool": call.Name = "move_army"; break;
                case "ticket": ticket.ActionId = "different"; break;
                case "second order": result.AuditedActions.Add((cmd, ticket)); break;
                case "timeout": ticket.IsTimeout = true; break;
                case "contradiction": ticket.PostOrderResponseValue = 2; break;
                case "not posted": ticket.PostOrderResponse = null; break;
                case "path verdict": ticket.PathResultStatus = "Success"; break;
                case "not pending": ticket.OutcomeKind = OrderOutcomeKind.Applied; break;
                case "prior goal": input.GoToDestinationTileIndex = 1124; input.OwnCondition.HasGoToAction = true; break;
                case "old activity unknown": input.OwnCondition.HasGoToAction = null; break;
                case "member": actor.Units[0].UnitGuid = 903; break;
                case "incomplete": input.UnitsTotalCount = 2; break;
                case "unchecked": actor.OwnCondition.OwnRosterVerified = false; break;
                case "duplicate": after.Military.OwnArmies.Add(actor); break;
                case "shared member": after.Military.OwnSquadrons.Add(new() { SquadronGuid = 97,
                    OwnerEmpireIndex = 1, Units = [new() { UnitGuid = 902 }] }); break;
                case "off": actor.OwnCondition.HasGoToAction = false; break;
                case "different goal": actor.GoToDestinationTileIndex = 1125; break;
                case "arrived": actor.TileIndex = 1124; actor.Column = 4; actor.Row = 28; break;
                case "camp": after.Settlements.Add(new() { SettlementGuid = 321, TileIndex = 1124, Status = "Camp" }); break;
                case "before notice": result = result.PrependReadAlert("- Synthetic notice"); break;
                case "after notice": result = result.AppendTurnAlert("- Synthetic update"); break;
                case "cut": result = result with { Feedback = result.Feedback[..^1] }; break;
                case "two copies": result = result with { Feedback = result.Feedback + result.Feedback }; break;
                case "forged text":
                    ticket.VerificationMessage += " Other statement.";
                    result = result with { Feedback = warning + ticket.VerificationMessage };
                    break;
                default: throw new ArgumentException("Unknown test variation.");
            }

            string body = variation == "other update" ? result.Feedback + "\nOther update." : result.Feedback;
            string? message = ticket.VerificationMessage;
            var proof = ToolDeliveryProof.Capture(body, 1, 9, before, after, call.Name, call.ArgumentsJson, action: call.Id);
            string? audit = Orders.ArmyOrderSummaries(call, before, result, ctx, 4, body, out var memory);
            Assert(audit == null && Orders.ArmyOrderBrief(call, before, result, ctx, 4) == null &&
                ticket.VerificationMessage == message && proof == ToolDeliveryProof.Capture(body, 1, 9, before, after,
                    call.Name, call.ArgumentsJson, action: call.Id), "Immediate reply, audit summary or delivery changed.");
            if (variation is not ("bound" or "unread metadata"))
            {
                Assert(memory == null, "Unverified historical route: " + variation);
                return;
            }
            string expected = wide ? $"Army {id} had GoTo (4,28). Founding was unconfirmed. Recheck army first." : saved;
            Assert(memory == expected && proof!.HasFullBody(result.Feedback) && !proof.HasFullBody(memory!) &&
                OrderAudit.Kind(ticket) == OrderAudit.Pending && OrderAudit.VerifiedActions([ticket]) == 0,
                "The reminder changed a route into arrival, spending or settlement credit.");
            void Save(string text) => ctx.RecordToolOutcomeForRejectionFeedback(tool, scope, false, OrderAudit.Pending, text);
            var next = Batch2BaseView(1);
            next.Meta.Turn = 10; next.Meta.EmpireGuid = before.Meta.EmpireGuid;
            next.Meta.GameId = before.Meta.GameId; next.Meta.LoadId = before.Meta.LoadId;
            next.Meta.BridgeVersion = ArenaRelease.Current;
            string Prompt() => TurnPromptAssembler.Assemble(next, new ManualRepository(),
                previousTurnRejections: ctx.CollectTopUnrecoverableRejections()).PromptMarkdown;
            Save(body);
            if (!wide) Assert(Prompt().Contains("Arrival and settlement rema..."), "Missing original double clipping.");
            var old = new EarlierMoveGoal().Record(call, before, result, ctx, result.Feedback, false);
            Save(old == result.Feedback ? memory! : old);
            ctx.RecordToolOutcomeForRejectionFeedback(tool, "found_outpost:42", true, "", "");
            string row = ctx.CollectTopUnrecoverableRejections().Single();
            string shown = Prompt();
            Assert(row == $"[PendingOrUnverified @ found_outpost({scope})] " + expected && row.Length <= 180 &&
                shown.Split(row, StringSplitOptions.None).Length == 2 && !shown.Contains("Arrival and settlement rema...") &&
                !shown.Contains("SyntheticHiddenField"), "The next player prompt lost, duplicated or clipped a route.");
            ctx.RecordToolOutcomeForRejectionFeedback(tool, scope, true, "", "");
            Assert(ctx.CollectTopUnrecoverableRejections().Count == 0 && !Prompt().Contains(row),
                "A resolved scope carried a stale route.");
        }

        run("R299 past camp route keeps the next prompt short with a base or extended receipt", () =>
        {
            Check("bound");
            Check("bound", details: true);
            Check("bound", wide: true);
            Check("bound", stayed: true);
            Check("unread metadata");
        });
        run("R299 past camp route binds the caller, selection, clocks and current protocol", () =>
        {
            foreach (var variant in new[] { "legacy", "load", "seat", "viewer", "turn", "frame", "seat clock", "utc",
                "wake", "input closed", "wrong round", "scope", "actor", "site", "extra key", "horizon",
                "notation", "cursor", "city", "not remembered", "missing cursor", "other tool" }) Check(variant);
        });
        run("R299 past camp route never replaces an alert, another slot or a conflicting receipt", () =>
        {
            foreach (var variant in new[] { "independent battle", "other update", "ticket", "second order", "timeout",
                "contradiction", "not posted", "path verdict", "not pending", "before notice", "after notice",
                "cut", "two copies", "forged text" }) Check(variant, details: true);
        });
        run("R299 past camp route rejects an ambiguous roster, prior target, arrival or changed route", () =>
        {
            foreach (var variant in new[] { "prior goal", "old activity unknown", "member", "incomplete", "unchecked",
                "duplicate", "shared member", "off", "different goal", "arrived", "camp" }) Check(variant);
        });
    }
}
