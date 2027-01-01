using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunGrievanceChoices314Tests(Action<string, Action> run)
    {
        const string tool = "grievance", token = "example-claim", operation = "grievance_action_batch";
        const string batch = """{"action":"demand_all","empireId":2,"grievanceIds":"7"}""";
        const string direct = """{"action":"demand","empireId":2,"grievanceId":7}""";
        const string refusal = "Review the complete current list of your grievances with this empire.";
        const string decline = "Refresh your bilateral grievance and select an active action.";
        const string overview = """ No native order sent. Refresh view_panel(tab="diplomacy").""";
        const string detail = """ No native order sent. Refresh view_panel(tab="diplomacy",targetId="2").""";
        static LlmToolCall Call(string json = batch) => new() { Name = tool, Id = token, ArgumentsJson = json };
        static GameActionResultDto Ticket(bool single = false) => new()
        {
            ActionId = token, ActionType = single ? "grievance_action" : operation,
            OrderResponse = "BridgeRejected", Message = single ? decline : refusal
        };

        static void Add(EmpireCompleteHumanView v, int peer, int[] demand, int[] renounce)
        {
            var r = new MajorDiplomaticRelationDto { OtherEmpireIndex = peer, OtherIsAlive = true,
                OtherEmpireName = "Contact", IsFullyKnown = true, DiplomaticState = "Peace", IsAtWar = false };
            v.Diplomacy.MajorRelations.Add(r);
            if (!v.Meta.KnownFameStandings.Any(x => x.EmpireIndex == peer))
                v.Meta.KnownFameStandings.Add(new() { EmpireIndex = peer, IsAlive = true });
            foreach (int id in demand.Concat(renounce).Distinct().OrderBy(i => i))
                v.Diplomacy.Grievances.Add(new() { Index = id, AggrievedEmpireIndex = v.Meta.EmpireIndex,
                    OffenderEmpireIndex = peer, Status = "Active", GrievanceType = "StoleMyPopulation",
                    TurnCreated = 28, MaxDuration = 10, Renounced = false, OverridedByDemand = false, IsCurrentlyValid = true,
                    TargetGainType = "Money", MoneyValueExact = 125, MoneyValue = 125 });
            foreach (var (action, ids) in new[] { (GrievanceBatch.Demand, demand), (GrievanceBatch.Renounce, renounce) })
                foreach (int id in ids)
                    r.GrievanceOpportunities.Add(new() { Action = action, GrievanceIndex = id, TurnObserved = 28,
                        IsAvailable = true, FailureFlags = "None", BatchAvailable = true, NumberOfUsableGrievances = ids.Length,
                        GrievanceType = "StoleMyPopulation", MaxDuration = 10 });
        }

        static EmpireCompleteHumanView Page(bool fresh = false, int seat = 1, bool group = false)
        {
            var v = TacticalView(seat);
            v.Military.ActiveBattles.Clear();
            var m = v.Meta;
            m.Turn = 31; m.SandboxFrame = 64; m.IsAlive = true; m.IsReady = false;
            m.EmpireGuid = (ulong)(seat + 100); m.WorldSeed = null; m.BridgeVersion = "0.6.20";
            m.SeatObservationSequence = fresh ? 14 : 12;
            m.ObservationSequence = fresh ? 38 : 36;
            m.CapturedAtUtc = DateTimeOffset.UnixEpoch.AddDays(2).AddSeconds(fresh ? 3 : 1);
            m.KnownFameStandings.ForEach(x => x.IsAlive = true);
            v.Diplomacy.GrievanceViewerEmpireIndex = seat;
            Add(v, (seat + 1) % 4, group ? [7, 4] : [7], [7]);
            return v;
        }

        static string Panel(EmpireCompleteHumanView v, string? id = "2") =>
            EnginePanelInspector.InspectPanel(v, "diplomacy", id);
        static string[] Actions(EmpireCompleteHumanView v)
        {
            var t = (JsonObject)JsonSerializer.SerializeToNode(TurnToolCatalog.AllSpecs[tool].OpenAiDefinition)!;
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<JsonObject> { t }, v);
            return t["function"]!["parameters"]!["properties"]!["action"]!["enum"]!.AsArray()
                .Select(x => x!.GetValue<string>()).ToArray();
        }
        static GameActionCommandDto? Command(EmpireCompleteHumanView input, string json) =>
            SimulationOrderToolHandler.TranslateToBridgeCommand(token, tool,
                TurnToolCatalog.ParseArgumentsToStringMap(tool, json), input).Cmd;

        run("R314 one grievance suggests one ID while an explicit batch retains its own guard", () =>
        {
            var v = Page();
            string shown = Panel(v);
            Assert(Actions(v) is ["demand", "renounce"] &&
                shown.Contains("grievance(empireId=2, action=demand, grievanceId=7)") &&
                shown.Contains("grievance(empireId=2, action=renounce, grievanceId=7)") &&
                !shown.Contains("grievanceIds="), "A singleton suggested a batch.");
            var one = Command(v, direct)!;
            var all = Command(v, batch)!;
            Assert(one.ActionType == "grievance_action" && one.Parameters.Count == 3 &&
                one.Parameters["grievanceIndex"] == "7" && SimulationOrderToolHandler.ValidateAgainstLiveState(one, v) == null &&
                all.ActionType == operation && all.Parameters.Count == 4 && GrievanceBatch.Checked(v, all.Parameters)?.Indices == "7",
                "The requested operation was rewritten.");
            v.Diplomacy.Grievances[0].MoneyValueExact++;
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(all, v)?.Contains("GrievanceBatchChanged") == true,
                "Changing the terms bypassed the batch review.");
        });

        run("R314 grievance selectors preserve native order and separate actions, contacts and seats", () =>
        {
            var a = Page(group: true);
            Add(a, 3, [5], [9, 5]);
            var b = Page(seat: 3);
            string first = Panel(a), second = Panel(a, "3");
            Assert(Actions(a) is ["demand", "renounce", "demand_all", "renounce_all"] &&
                first.Contains("action=demand_all, grievanceIds=\"7,4\"") && first.Contains("action=renounce, grievanceId=7") &&
                !first.Contains("action=renounce_all") && !first.Contains("grievance(empireId=3") &&
                second.Contains("action=demand, grievanceId=5") && second.Contains("action=renounce_all, grievanceIds=\"9,5\"") &&
                !second.Contains("action=demand_all") && !second.Contains("grievance(empireId=2"),
                "One opponent or action supplied another's list.");
            Assert(Actions(b) is ["demand", "renounce"] && Panel(b, "0").Contains("grievance(empireId=0, action=demand, grievanceId=7)") &&
                Panel(a) == first && Command(a, batch) == null && Command(a, batch.Replace("\"7\"", "\"4,7\"")) == null &&
                Command(a, batch.Replace("\"7\"", "\"7,4\""))?.ActionType == operation, "Stale or reordered batch.");
            a.Diplomacy.MajorRelations[1].GrievanceOpportunities.Last().BatchAvailable = null;
            Assert(Actions(a) is ["demand", "renounce", "demand_all"] && Panel(a) == first &&
                !Panel(a, "3").Contains("action=renounce_all"), "Missing proof changed the other embassy.");
            Assert(JsonSerializer.Serialize(TurnToolCatalog.AllSpecs.Values.Select(s => s.OpenAiDefinition).ToList()).Length <= 52_000,
                "Grievance guidance exceeded the tool catalog budget.");
        });

        run("R314 incomplete grievance batch proof keeps available single choices", () =>
        {
            foreach (var fault in new Action<EmpireCompleteHumanView>[]
            {
                v => v.Diplomacy.MajorRelations[0].GrievanceOpportunities[1].BatchAvailable = null,
                v => v.Diplomacy.MajorRelations[0].GrievanceOpportunities[1].NumberOfUsableGrievances = 1,
                v => v.Diplomacy.MajorRelations[0].GrievanceOpportunities[1].FailureFlags = "Unknown",
                v => v.Diplomacy.MajorRelations[0].GrievanceOpportunities[1].TurnObserved--,
                v => v.Diplomacy.Grievances.Add(v.Diplomacy.Grievances[0])
            })
            {
                var v = Page(group: true);
                fault(v);
                Assert(Actions(v) is ["demand", "renounce"] && !Panel(v).Contains("grievanceIds=") &&
                    Panel(v).Contains("action=renounce, grievanceId=7"), "An unverified batch displaced a legal single action.");
            }
            var hidden = Page(group: true);
            hidden.Meta.KnownFameStandings.RemoveAll(x => !x.IsSelf);
            Assert(!Panel(hidden, null).Contains("grievance(empireId=") &&
                !ActionAvailabilityEvaluator.EvaluateToolAvailability(tool, hidden).Item1, "Lost contact disclosed an action.");
            var old = Page(group: true);
            old.Meta.BridgeVersion = "0.6.16";
            Assert(!Panel(old).Contains("grievance(empireId=") && Command(old, batch) == null, "Legacy input acquired a live order.");
        });

        // Exercise one Bridge refusal through the real dispatch and refresh path.
        static void Pipeline(bool single, bool loseContact)
        {
            var a = Page();
            var b = Page(fresh: true);
            if (loseContact)
            {
                b.Diplomacy.Grievances.Clear();
                b.Diplomacy.MajorRelations.Clear();
                b.Meta.KnownFameStandings.RemoveAll(x => !x.IsSelf);
            }
            foreach (var v in new[] { a, b }) PlayerViewBoundary.Check(v, 1, a.Meta.GameId, 31);
            var wire = new ScriptedObservations();
            wire.Add(new GameActionBatchResponse { EmpireIndex = 1, Turn = 31, TotalCommands = 1, FailedCount = 1, Results = [Ticket(single)] });
            wire.Add(b);
            using var bridge = new BridgeApiClient(new HttpClient(wire) { BaseAddress = new Uri("http://grievance.invalid/") });
            bridge.BindLiveMatch(new() { IsInGame = true, GameId = a.Meta.GameId, LoadId = a.Meta.LoadId,
                Turn = 31, NumberOfMajorEmpires = 4, PluginVersion = a.Meta.BridgeVersion });
            bridge.BindPlayerTurn(31);
            var ctx = new ToolSessionContext(31, 1, new() { MapDiskSyncMode = "Disabled" }, bridge, null!, null!);
            string json = single ? direct : batch;
            var result = new SimulationOrderToolHandler().ExecuteAsync(ctx, Call(json), TurnToolCatalog.AllSpecs[tool],
                TurnToolCatalog.ParseArgumentsToStringMap(tool, json), a, default).GetAwaiter().GetResult();
            var (cmd, reply) = result.AuditedActions.Single();
            string message = single ? decline : refusal;
            string original = "ERROR [BridgeRejected] " + message;
            string expected = original + (loseContact ? overview : detail);
            Assert(!result.Succeeded && result.ErrorCode == "BridgeRejected" && result.Feedback == expected &&
                result.Feedback.Length <= 180 && reply.Message == message && reply.OrderType == "" &&
                OrderAudit.Kind(reply) == OrderAudit.Rejected && OrderAudit.VerifiedActions([reply]) == 0 &&
                cmd.ActionType == (single ? "grievance_action" : operation) && cmd.Parameters.Count == (single ? 3 : 4),
                "Rejection, action, credit or refresh destination changed.");
            Assert(wire.Requests.SequenceEqual(new[] { "POST /api/v1/empires/1/actions",
                "GET /api/v1/empires/1/human-view?includeHexes=true&fresh=true" }) && wire.Replies.Count == 0 &&
                !ctx.LastRefreshFailed && ctx.NeedsFreshViewBeforeNextMutation,
                "Unexpected retry, extra read or loss of the next mutation guard.");
            var receipt = ToolDeliveryProof.Capture(result.Feedback, 1, 31, a, result.UpdatedView, tool, json, action: token);
            Assert(receipt is { InputFrame: 64, InputObservation: 12, ReturnedFrame: 64, ReturnedObservation: 14 } &&
                receipt.HasFullBody(expected) && !receipt.HasFullBody(original), "Feedback body or observation identity lost.");
        }

        run("R314 unposted grievance keeps the rejection and the same-frame refresh gate", () => Pipeline(false, false));
        run("R314 direct refusal and lost contact use only confirmed diplomacy selectors", () =>
        {
            Pipeline(true, false);
            Pipeline(false, true);
        });

        static string Hint(EmpireCompleteHumanView a, EmpireCompleteHumanView b, GameActionCommandDto cmd,
            GameActionResultDto? ticket = null, LlmToolCall? call = null, int seat = 1) =>
            SimulationOrderToolHandler.GrievanceRecheck(cmd, ticket ?? Ticket(), a,
                new ToolSessionContext(31, seat, new(), null!, null!, null!), call ?? Call(), new(b, null, null, null));

        run("R314 grievance hint requires a bound pre-order refusal and the exact selection", () =>
        {
            var a = Page();
            var b = Page(fresh: true);
            var cmd = Command(a, batch)!;
            Assert(Hint(a, b, cmd) == detail && Hint(a, b, cmd, seat: 0) == "", "Crossed viewer.");
            var renamed = Call();
            renamed.Name = "diplomacy";
            Assert(Hint(a, b, cmd, call: renamed) == "", "A different tool acquired the hint.");
            var crossed = Call();
            crossed.Id += "x";
            Assert(Hint(a, b, cmd, call: crossed) == "", "A different call acquired the hint.");
            foreach (var change in new Action<GameActionResultDto>[]
            {
                t => t.ActionId += "x", t => t.ActionType = "grievance_action", t => t.Message += " ",
                t => t.Succeeded = true, t => t.IsTimeout = true, t => t.OutcomeKind = OrderOutcomeKind.PendingOrUnverified,
                t => t.OrderType = "OrderExecuteGrievanceActionBatch", t => t.OrderResponse = "Invalid",
                t => t.PostOrderResponse = "Invalid", t => t.PostOrderResponseValue = 2, t => t.ValidationFrame = 64,
                t => t.EngineFailureFlags = ["Other"], t => t.ValidationReadings = [new()], t => t.FailureCode = "Other",
                t => t.ObservedBuyout = new(), t => t.VerificationMessage = "Other"
            })
            {
                var t = Ticket(); change(t);
                Assert(Hint(a, b, cmd, t) == "", "A different ticket acquired a no-order statement.");
            }
            foreach (string key in cmd.Parameters.Keys)
            {
                var old = Command(a, batch)!;
                old.Parameters[key] += "0";
                Assert(Hint(a, b, old) == "", "An altered command acquired the hint.");
            }
            foreach (var json in new[] { direct, batch[..^1], batch.Replace("demand", "renounce"),
                batch.Replace(":2", ":3"), batch.Replace("\"7\"", "\"4\""), batch.Replace("\"7\"", "7"),
                batch.Replace("}", ",\"empireId\":2}") })
                Assert(Hint(a, b, cmd, call: Call(json)) == "", "A crossed or malformed selector acquired the hint.");
        });

        run("R314 unavailable contact and invalid refresh clocks never yield a numeric target", () =>
        {
            var a = Page();
            var cmd = Command(a, batch)!;
            foreach (var change in new Action<EmpireCompleteHumanView>[]
            {
                v => v.Meta.LoadId += "x", v => v.Meta.EmpireIndex = 0, v => v.Meta.Turn++,
                v => v.Meta.EmpireGuid++, v => v.Meta.SeatObservationSequence = 12,
                v => v.Meta.CapturedAtUtc = a.Meta.CapturedAtUtc, v => v.Meta.SandboxFrame--,
                v => v.Meta.KnownFameStandings.Clear(), v => v.Diplomacy.GrievanceViewerEmpireIndex = 3,
                v => v.Diplomacy.MajorRelations[0].IsFullyKnown = false, v => v.Diplomacy.MajorRelations[0].OtherIsAlive = false,
                v => v.Diplomacy.MajorRelations.Add(v.Diplomacy.MajorRelations[0])
            })
            {
                var b = Page(fresh: true); change(b);
                Assert(Hint(a, b, cmd) == overview, "The refusal revealed or endorsed an unverified contact.");
            }
        });
    }
}
