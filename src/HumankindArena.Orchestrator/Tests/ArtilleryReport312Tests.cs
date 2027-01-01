using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class SR20MilTacticalTests
{
    private const string ReportHint312 = "Check military targetId=\"reports\". Do not auto-retry. No damage inferred.";
    private const string EmptyReports312 = "[Panel page 1/1]\nNo current mission reports visible to your seat.";

    private static void RegisterArtillery312(Action<string, Action> run)
    {
        foreach (string mode in new[] { "fresh", "prior retained", "other unit", "other tile", "self collateral",
                     "legacy numeric omission", "legacy page", "completed roster", "old acknowledgement",
                     "old report", "case variant", "two replacing one", "missing publication", "missing key",
                     "wrong viewer", "wrong turn", "wrong phase", "wrong tile", "duplicate publication",
                     "second initiator", "hidden", "duplicate cell", "different load", "different version",
                     "missing pre-read", "wrong ticket", "different command", "native conflict", "wrong post",
                     "wrong number", "timeout", "rejected" })
            run("R312 artillery publication " + mode, () => CheckArtillery312(mode));

        run("R312 artillery stays unverified for an idle battery with spent movement and no report", () =>
        {
            var before = BuildView(520);
            var first = BuildView(526);
            var last = BuildView(529);
            var command = StrikeCmd("artillery_strike", "waiting", 33, [32], 2);
            var ticket = BoundTicket(command, "OrderArtilleryStrike");
            ticket.PostOrderResponseValue = 1;
            foreach (var view in new[] { first, last })
            {
                var unit = view.Military.OwnArmies.Single().Units.Single();
                unit.MovementRatioExact = 0m;
                unit.MovementRatio = 0f;
                Assert(FieldIdentity.Visible(view, 2) != null && view.Military.OwnArmies.Single().State == "Idle" &&
                    view.Military.OwnStrikeReports.Count == 0 && view.Military.ReportAcknowledgements.Count == 0,
                    "Expected a visible target and no report on either read.");
            }
            int reads = 0;
            var returned = SimulationOrderToolHandler.PollStrikeMissionAsync(Seat, command, ticket, before, first,
                v => SimulationOrderToolHandler.ResolvingArtilleryMission(v, 33),
                (_, _) => { reads++; return Task.FromResult(last); },
                () => reads >= 2, CancellationToken.None).GetAwaiter().GetResult();
            var result = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, command, ticket, before, returned);
            Assert(reads == 1 && ReferenceEquals(returned, last) && result.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                result.Feedback.Contains("TargetProof=Unconfirmed") && result.Feedback.Contains("32:1->0(spent=1)") &&
                result.Feedback.EndsWith(ReportHint312, StringComparison.Ordinal) &&
                ReadReports312(last) == EmptyReports312,
                "A valid ticket and movement cost cannot establish a hit.");
        });

        run("R312 artillery waits without credit for a lost intermediate publication", () =>
        {
            var before = BuildView(501);
            var mid = BuildView(502);
            var final = BuildView(504);
            var command = StrikeCmd("artillery_strike", "poll", 33, [32], 2);
            var ticket = BoundTicket(command, "OrderArtilleryStrike");
            ticket.PostOrderResponseValue = 1;
            mid.Military.OwnArmies[0].State = "Bombarding";
            AddStrikeReport(mid, 'B', "ArtilleryStrike", 33, 2, 32);
            int reads = 0;
            var returned = SimulationOrderToolHandler.PollStrikeMissionAsync(Seat, command, ticket, before, mid,
                v => SimulationOrderToolHandler.ResolvingArtilleryMission(v, 33),
                (_, _) => Task.FromResult(++reads == 1 ? BuildView(503) : final),
                () => reads >= 3, CancellationToken.None).GetAwaiter().GetResult();
            var result = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, command, ticket, before, returned);
            Assert(reads == 2 && ReferenceEquals(returned, final) && ticket.ObservedAirReport == null &&
                result.Outcome == OrderOutcomeKind.PendingOrUnverified && result.Feedback.Contains("TargetProof=Unconfirmed"),
                "An intermediate page without a retained receipt was promoted or replaced the final view.");
        });

        run("R312 artillery same-frame guidance keeps the old size limit and other operations unchanged", () =>
        {
            const string prefix = "Pending verification for artillery_strike. ";
            const string old = "Check your own military operations panel before retrying. No damage inferred.";
            static int WireBytes(string value) =>
                System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(value, RequestBudgetCheck.Utf8Wire).Length;
            var command = StrikeCmd("artillery_strike", "held", 33, [32], 2);
            var ticket = BoundTicket(command, "OrderArtilleryStrike");
            ticket.PostOrderResponseValue = 1;
            var before = BuildView(520);
            var after = BuildView(520);
            var held = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, command, ticket, before, after);
            Assert(held.Outcome == OrderOutcomeKind.PendingOrUnverified && held.Feedback == prefix + ReportHint312 &&
                held.Feedback.Length <= prefix.Length + old.Length && WireBytes(held.Feedback) <= WireBytes(prefix + old),
                "The short wait lost the report selector or grew.");
            var missile = StrikeCmd("missile_strike", "missile", 701, [73], 2);
            var air = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, missile,
                BoundTicket(missile, "OrderMissileStrike"), before, BuildView(521));
            Assert(air.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                air.Feedback.EndsWith("Check your own military air panel before retrying. No damage inferred.",
                    StringComparison.Ordinal), "A different mission lost its own guidance.");
            before.Meta.BridgeVersion = after.Meta.BridgeVersion = "0.6.19";
            var legacy = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, command, ticket, before, after);
            Assert(legacy.Outcome == OrderOutcomeKind.PendingOrUnverified && legacy.Feedback == prefix + old,
                "Legacy pending feedback changed.");
        });

        run("R312 artillery reports selector keeps mission rows within the current viewer's sight", () =>
        {
            var view = BuildView(530);
            AddStrikeReport(view, 'B', "ArtilleryStrike", 33, 2, 32);
            var row = view.Military.OwnStrikeReports.Single();
            var ack = view.Military.ReportAcknowledgements.Single();
            string visible = ReadReports312(view);
            Assert(visible.Contains("Your mission ArtilleryStrike @ (2,0)") &&
                visible.Contains($"acknowledge_report(reportId=\"{ack.ReportId}\")") &&
                ReadReports312(view, true) == visible, "The recommended selector must work on both military panels.");
            row.Viewer = ack.Viewer = Foe;
            Assert(ReadReports312(view) == EmptyReports312,
                "Another viewer's report was returned.");
            row.Viewer = ack.Viewer = Seat;
            view.Map.ExploredHexTiles[2].VisibilityState = "ExploredFogged";
            Assert(ReadReports312(view, true) == EmptyReports312,
                "The report retained a fogged location.");
        });

        run("R312 a readable artillery row without a publication ID cannot confirm this order", () =>
        {
            var before = BuildView(540);
            var after = BuildView(542);
            AddStrikeReport(after, 'B', "ArtilleryStrike", 33, 2, 32);
            after.Military.OwnStrikeReports.Single().SourceReportId = null!;
            after.Military.ReportAcknowledgements.Clear();
            string visible = ReadReports312(after);
            var command = StrikeCmd("artillery_strike", "unbound", 33, [32], 2);
            var ticket = BoundTicket(command, "OrderArtilleryStrike");
            ticket.PostOrderResponseValue = 1;
            var result = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, command, ticket, before, after);
            Assert(visible.Contains("Your mission ArtilleryStrike @ (2,0)") && !visible.Contains("acknowledge_report(") &&
                result.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                result.Feedback.EndsWith(ReportHint312, StringComparison.Ordinal),
                "A descriptive row was mistaken for an attributable publication.");
        });
    }

    private static string ReadReports312(EmpireCompleteHumanView view, bool replyOnly = false)
    {
        var ctx = new ToolSessionContext(Turn, Seat, new(), null!, null!, null!) { ReplyOnlyGuidance = replyOnly };
        var call = new LlmToolCall
        {
            Id = "inspection", Name = "view_panel", ArgumentsJson = """{"tab":"military","targetId":"reports"}"""
        };
        var result = new InspectionAndMetaToolHandler().ExecuteAsync(ctx, call, TurnToolCatalog.AllSpecs[call.Name],
            TurnToolCatalog.ParseArgumentsToStringMap(call.Name, call.ArgumentsJson), view,
            CancellationToken.None).GetAwaiter().GetResult();
        Assert(result.Succeeded && result.TargetKey == "military" && result.AuditedActions.Count == 0 &&
            ReferenceEquals(view, result.UpdatedView), "The report selector must be a read-only player panel.");
        return result.Feedback;
    }

    private static void CheckArtillery312(string mode)
    {
        var before = BuildView(501);
        var after = BuildView(503);
        var command = StrikeCmd("artillery_strike", "sample", 33, [32], 2);
        var ticket = BoundTicket(command, "OrderArtilleryStrike");
        ticket.PostOrderResponseValue = 1;
        AddStrikeReport(after, 'B', "ArtilleryStrike", 33, 2, 32);
        var report = after.Military.OwnStrikeReports.Single();
        var notice = after.Military.ReportAcknowledgements.Single();
        void Earlier(char id) => AddStrikeReport(before, id, "ArtilleryStrike", 33, 2, 32);

        switch (mode)
        {
            case "fresh": break;
            case "prior retained":
                Earlier('A');
                AddStrikeReport(after, 'A', "ArtilleryStrike", 33, 2, 32);
                break;
            case "other unit":
                AddStrikeReport(after, 'C', "ArtilleryStrike", 33, 2, 34);
                break;
            case "other tile":
                AddStrikeReport(after, 'C', "ArtilleryStrike", 33, 1, 32);
                break;
            case "self collateral":
                after.Military.OwnStrikeReports.Add(new()
                {
                    AsInitiator = false, Action = report.Action, TileIndex = report.TileIndex, Viewer = Seat,
                    SourceReportId = report.SourceReportId, OwnLandLosses = 1, OwnNavalLosses = 0, OwnDistrictLosses = 0
                });
                break;
            case "legacy numeric omission": ticket.PostOrderResponseValue = null; break;
            case "legacy page":
                before.Meta.BridgeVersion = after.Meta.BridgeVersion = "0.6.19";
                report.SourceReportId = null!;
                after.Military.ReportAcknowledgements.Clear();
                break;
            case "completed roster":
                // A real projected row can carry a published key with no verified
                // striker collection. Completing the row leaves its key unchanged.
                Earlier('B');
                var old = before.Military.OwnStrikeReports.Single();
                old.OwnFormation = 0;
                old.OwnUnitIds.Clear();
                Assert(FieldIdentity.PublishedForViewer(before, old) && FieldIdentity.PublishedForViewer(after, report),
                    "The duplicate-identity control must use two publishable rows.");
                break;
            case "old acknowledgement":
                Earlier('B');
                before.Military.OwnStrikeReports.Clear();
                break;
            case "old report":
                Earlier('B');
                before.Military.ReportAcknowledgements.Clear();
                before.Military.OwnStrikeReports[0].OwnUnitIds = [34];
                break;
            case "case variant":
                Earlier('b');
                before.Military.OwnStrikeReports.Clear();
                break;
            case "two replacing one":
                Earlier('A');
                AddStrikeReport(after, 'C', "ArtilleryStrike", 33, 2, 32);
                break;
            case "missing publication": after.Military.ReportAcknowledgements.Clear(); break;
            case "missing key": report.SourceReportId = null!; break;
            case "wrong viewer": notice.Viewer = Foe; break;
            case "wrong turn": notice.Turn--; break;
            case "wrong phase": notice.Phase = "AirStrike"; break;
            case "wrong tile": notice.TileIndex = 1; break;
            case "duplicate publication": after.Military.ReportAcknowledgements.Add(notice); break;
            case "second initiator":
                after.Military.OwnStrikeReports.Add(new()
                {
                    Viewer = Seat, AsInitiator = true, Action = report.Action, TileIndex = 2,
                    OwnFormation = 33, OwnUnitIds = [34], SourceReportId = report.SourceReportId
                });
                break;
            case "hidden": after.Map.ExploredHexTiles[2].VisibilityState = "ExploredFogged"; break;
            case "duplicate cell": after.Map.ExploredHexTiles.Add(after.Map.ExploredHexTiles[2]); break;
            case "different load": after.Meta.LoadId = "other"; break;
            case "different version": before.Meta.BridgeVersion = "0.6.19"; break;
            case "missing pre-read": before.UnavailableSections.Add("Domain9.Military"); break;
            case "wrong ticket": ticket.OrderType = "OrderCreateAirStrike"; break;
            case "different command": ticket.ActionId = "other"; break;
            case "native conflict": ticket.EngineFailureFlags = ["Invalid"]; break;
            case "wrong post": ticket.PostOrderResponse = "Invalid"; break;
            case "wrong number": ticket.PostOrderResponseValue = 2; break;
            case "timeout": ticket.IsTimeout = true; break;
            case "rejected": ticket.Succeeded = false; ticket.OrderResponse = "Invalid"; break;
            default: throw new InvalidOperationException("Unknown artillery control.");
        }

        var result = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, command, ticket, before, after);
        var expected = mode switch
        {
            "fresh" or "prior retained" or "other unit" or "other tile" or "self collateral" or
                "legacy numeric omission" or "legacy page" => OrderOutcomeKind.Applied,
            "rejected" => OrderOutcomeKind.Failed,
            _ => OrderOutcomeKind.PendingOrUnverified
        };
        Assert(result.Outcome == expected && ticket.ObservedAirReport == null &&
            result.Feedback.Contains("new matching own mission report") == (expected == OrderOutcomeKind.Applied),
            "Artillery report evidence was misclassified: " + mode);
    }
}
