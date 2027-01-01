using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class Round12FieldOpsAndPollingTests
{
    private static void RegisterAirClock314(Action<string, Action> run, Action<bool, string> check)
    {
        foreach (string mode in new[] { "future", "due", "unknown cancellation", "unknown turn",
                     "consumed", "omitted launcher", "two schedules", "canceled", "contradictory ticket",
                     "older format", "separate launch proof" })
            run("R314 air launch clock " + mode, () => LaunchClock314(mode, check));
        foreach (string mode in new[] { "published", "retained", "older format", "missing ID", "no publication",
                     "prior acknowledgement", "completed roster", "replaced history", "duplicate publication",
                     "duplicate initiator", "two new reports", "wrong seat", "wrong phase", "wrong turn",
                     "wrong load", "same frame", "hidden", "wrong order", "wrong action", "invalid post",
                     "absent number", "wrong number", "failure flags", "timeout", "rejected" })
            run("R314 air report identity " + mode, () => ReportIdentity314(mode, check));
    }

    private static void AddNuclearReport314(EmpireCompleteHumanView v, char key)
    {
        string id = new(key, 64);
        v.Military.ReportAcknowledgements.Add(new()
        {
            Action = "ack_bombardment", Phase = "NuclearStrike", TileIndex = 2,
            OwnParticipationVerified = true, Viewer = 1, Turn = v.Meta.Turn, ReportId = id
        });
        v.Military.OwnStrikeReports.Add(new()
        {
            Viewer = 1, AsInitiator = true, Action = "NuclearStrike", OwnFormation = 701,
            TileIndex = 2, OwnUnitIds = [73], SourceReportId = id
        });
    }

    private static void LaunchClock314(string mode, Action<bool, string> check)
    {
        var before = BuildFieldView(80);
        var after = BuildFieldView(81);
        var cmd = StrikeCmd("nuclear_strike", "clock-test", 701, [73]);
        var ticket = BoundTicket(cmd, "OrderNuclearStrike");
        ticket.PostOrderResponseValue = 1;
        var row = OwnNuclearRow(after.Meta.Turn);
        after.Military.ActiveNuclearStrikes.Add(row);
        after.Military.OwnSquadrons.Single(x => x.SquadronGuid == 701).Units[0].Operations!.FlightState = "OnMission";
        switch (mode)
        {
            case "future": break;
            case "due": row.TurnToTrigger = after.Meta.Turn; break;
            case "unknown cancellation": row.IsCanceled = null; break;
            case "unknown turn": row.TurnToTrigger = int.MaxValue; break;
            case "consumed":
                after.Military.OwnSquadrons.RemoveAll(s => s.SquadronGuid == 701);
                row.IsCanceled = null;
                break;
            case "omitted launcher":
            case "two schedules":
                after.Military.OwnSquadrons.RemoveAll(s => s.SquadronGuid == 701);
                row.OwnLauncherUnitGuid = null;
                if (mode == "omitted launcher") row.TurnToTrigger = after.Meta.Turn;
                else
                {
                    before.Military.ActiveNuclearStrikes.Add(OwnNuclearRow(before.Meta.Turn, null));
                    after.Military.ActiveNuclearStrikes.Add(OwnNuclearRow(after.Meta.Turn, null));
                    row.TurnToTrigger++;
                }
                break;
            case "canceled": row.IsCanceled = true; break;
            case "contradictory ticket": ticket.PostOrderResponseValue = 2; break;
            case "older format":
                before.Meta.BridgeVersion = after.Meta.BridgeVersion = "0.6.19";
                row.IsCanceled = null;
                ticket.PostOrderResponseValue = null;
                break;
            case "separate launch proof":
                AddNuclearReport314(before, 'A');
                before.Military.OwnStrikeReports.Clear();
                AddNuclearReport314(after, 'A');
                break;
            default: throw new InvalidOperationException("Unknown launch case.");
        }

        var result = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, after);
        if (mode is "canceled" or "contradictory ticket")
        {
            check(result.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                !result.Feedback.Contains("in progress"), "A contradictory launch cannot be verified.");
            return;
        }
        bool scheduled = mode is "future" or "older format" or "separate launch proof";
        check(result.Outcome == OrderOutcomeKind.Applied && !result.Feedback.Contains("own mission report") &&
            result.Feedback.Contains("in progress") == scheduled &&
            result.Feedback.Contains("Impact unconfirmed") == !scheduled &&
            result.Feedback.Contains("Cancellation unknown") == (mode is "unknown cancellation" or "consumed"),
            "A launch record must preserve the observed schedule and uncertainty: " + mode);
        if (scheduled)
            check(result.Feedback == "Verified nuclear_strike for formation 701. Observed new matching nuclear launch " +
                "in progress (launcher committed to mission).", "The established launch text changed.");
        if (mode is "omitted launcher" or "two schedules")
            check(result.Feedback.Contains("OwnLauncherUnitGuid omitted"), "Do not infer a missing launcher ID.");
    }

    private static void ReportIdentity314(string mode, Action<bool, string> check)
    {
        var before = BuildFieldView(80);
        var after = BuildFieldView(81);
        var cmd = StrikeCmd("nuclear_strike", "report-test", 701, [73]);
        var ticket = BoundTicket(cmd, "OrderNuclearStrike");
        ticket.PostOrderResponseValue = 1;
        AddNuclearReport314(after, 'A');
        var report = after.Military.OwnStrikeReports.Single();
        var ack = after.Military.ReportAcknowledgements.Single();
        switch (mode)
        {
            case "published": break;
            case "retained":
                AddNuclearReport314(before, 'B');
                AddNuclearReport314(after, 'B');
                break;
            case "older format":
                before.Meta.BridgeVersion = after.Meta.BridgeVersion = "0.6.19";
                ticket.PostOrderResponseValue = null;
                report.SourceReportId = null!;
                after.Military.ReportAcknowledgements.Clear();
                break;
            case "missing ID": report.SourceReportId = null!; break;
            case "no publication": after.Military.ReportAcknowledgements.Clear(); break;
            case "prior acknowledgement":
                AddNuclearReport314(before, 'a');
                before.Military.OwnStrikeReports.Clear();
                break;
            case "completed roster":
                AddNuclearReport314(before, 'A');
                var old = before.Military.OwnStrikeReports.Single();
                old.OwnFormation = 0;
                old.OwnUnitIds.Clear();
                check(FieldIdentity.PublishedForViewer(before, old) && FieldIdentity.PublishedForViewer(after, report),
                    "The old report must already be published before its roster is available.");
                break;
            case "replaced history":
                AddNuclearReport314(before, 'B');
                AddNuclearReport314(after, 'C');
                break;
            case "duplicate publication": after.Military.ReportAcknowledgements.Add(ack); break;
            case "duplicate initiator":
                after.Military.OwnStrikeReports.Add(new()
                {
                    Viewer = 1, AsInitiator = true, Action = report.Action, TileIndex = 2,
                    OwnFormation = 700, OwnUnitIds = [71], SourceReportId = report.SourceReportId
                });
                break;
            case "two new reports": AddNuclearReport314(after, 'B'); break;
            case "wrong seat": ack.Viewer = 0; break;
            case "wrong phase": ack.Phase = "AirStrike"; break;
            case "wrong turn": ack.Turn--; break;
            case "wrong load": after.Meta.LoadId = "other"; break;
            case "same frame": after.Meta.SandboxFrame = before.Meta.SandboxFrame; break;
            case "hidden": after.Map.ExploredHexTiles[2].VisibilityState = "ExploredFogged"; break;
            case "wrong order": ticket.OrderType = "OrderMissileStrike"; break;
            case "wrong action": ticket.ActionId = "another-command"; break;
            case "invalid post": ticket.PostOrderResponse = "Invalid"; break;
            case "absent number": ticket.PostOrderResponseValue = null; break;
            case "wrong number": ticket.PostOrderResponseValue = 2; break;
            case "failure flags": ticket.EngineFailureFlags = ["Invalid"]; break;
            case "timeout": ticket.IsTimeout = true; break;
            case "rejected": ticket.Succeeded = false; ticket.OrderResponse = "Invalid"; break;
            default: throw new InvalidOperationException("Unknown report case.");
        }

        var result = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, after);
        var expected = mode switch
        {
            "published" or "retained" or "older format" => OrderOutcomeKind.Applied,
            "rejected" => OrderOutcomeKind.Failed,
            _ => OrderOutcomeKind.PendingOrUnverified
        };
        check(result.Outcome == expected && ticket.ObservedAirReport == null &&
            result.Feedback.Contains("new matching own mission report") == (expected == OrderOutcomeKind.Applied) &&
            result.Feedback.Contains("Impact unconfirmed") == (mode is "published" or "retained") &&
            !result.Feedback.Contains(new string('A', 64)), "Wrong report or ticket attribution: " + mode);
    }
}
