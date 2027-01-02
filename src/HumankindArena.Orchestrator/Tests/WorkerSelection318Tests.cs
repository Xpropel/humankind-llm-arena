using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunWorkerSelection318Tests(Action<string, Action> run)
    {
        const string worker = "city_workers", action = "adjust_workplace_population";
        const string refused = "RosterUnavailable";
        const string expired = "No order sent. The time limit expired before your roster could be read. Refresh your player view before deciding.";
        const string unknown = "No order sent. Your roster could not be verified. Refresh your player view before deciding.";
        const string post = "POST /api/v1/empires/1/actions";
        const string read = "GET /api/v1/empires/1/human-view?includeHexes=true&fresh=true";

        static string CityId(int index) => (241 + index).ToString(CultureInfo.InvariantCulture);

        static EmpireCompleteHumanView Page(int frame, int moved = 0)
        {
            var view = TacticalView();
            var m = view.Meta;
            m.BridgeVersion = "0.6.20";
            m.IsAlive = true;
            m.IsReady = false;
            m.EmpireGuid = 37;
            m.SandboxFrame = frame;
            m.SeatObservationSequence = frame + 7;
            m.ObservationSequence = 2 * frame + 19;
            m.CapturedAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(frame);
            view.Military.ActiveBattles.Clear();
            view.Map.ExploredHexTiles.Clear();
            view.Map.ExploredTileCount = 5;
            view.Map.VisibleTileCount = 5;
            for (int i = 0; i < 5; i++)
            {
                view.Map.ExploredHexTiles.Add(new()
                {
                    TileIndex = i, Column = i, Row = 0, TerrainType = "Plain", BattleUnitIndex = -1,
                    MovementCost = null, BorderDistance = -1, VisibilityState = "LiveVisible"
                });
                int science = (i == 1 ? 2 : 1) - ((moved >> i) & 1);
                view.Settlements.Add(new()
                {
                    SettlementGuid = (ulong)(241 + i), Name = "Village " + CityId(i), Status = "City",
                    TileIndex = i, Column = i, Row = 0, CityFlags = "None", Population = 4, PopulationLimit = 8,
                    UiInputs = new() { AssignedPopulation = 4 },
                    Workplaces =
                    [
                        new() { WorkplaceType = "Food", AssignedPopulation = 1, MaxSlots = 2 },
                        new() { WorkplaceType = "Industry", AssignedPopulation = 1, MaxSlots = 2 },
                        new() { WorkplaceType = "Money", AssignedPopulation = 2 - science, MaxSlots = 2 },
                        new() { WorkplaceType = "Science", AssignedPopulation = science, MaxSlots = 2 }
                    ]
                });
            }
            PlayerViewBoundary.Check(view, 1, m.GameId, m.Turn);
            return view;
        }

        static EmpireCompleteHumanView OnePair()
        {
            var view = Page(31);
            var city = view.Settlements[1];
            view.Settlements = [city];
            city.Population = 2;
            city.UiInputs.AssignedPopulation = 2;
            foreach (var slot in city.Workplaces.Take(2))
                slot.AssignedPopulation = slot.MaxSlots = 0;
            return view;
        }

        static JsonObject Menu(EmpireCompleteHumanView page, JsonObject? parameters = null)
        {
            parameters ??= JsonSerializer.SerializeToNode(TurnToolCatalog.AllSpecs[worker].OpenAiDefinition)!
                ["function"]!["parameters"]!.AsObject();
            DynamicActionSchemaPersonalizer.Enrich(worker, parameters, page);
            return parameters;
        }

        static string Note(JsonObject menu, string field = "job") =>
            menu["properties"]![field]!["description"]!.GetValue<string>();

        static string[] Choices(JsonObject menu, string field) =>
            menu["properties"]![field]!["enum"]!.AsArray().Select(node => node!.GetValue<string>()).ToArray();

        static bool Unrestricted(JsonObject menu) => new[] { "job", "toJob" }.All(key =>
            Choices(menu, key).SequenceEqual(new[] { "food", "industry", "money", "science" }));

        static LlmToolCall Request(int index, int round) => new()
        {
            Id = $"transfer-{round}-{index}", Name = worker,
            ArgumentsJson = JsonSerializer.Serialize(new { cityId = CityId(index), job = "science", toJob = "money", delta = 1 })
        };

        static LlmToolCall Panel(int index) => new()
        {
            Id = $"check-{index}", Name = "view_panel",
            ArgumentsJson = JsonSerializer.Serialize(new { tab = "cities", targetId = CityId(index) + ":workforce" })
        };

        static BridgeApiClient Client(ScriptedObservations wire, EmpireCompleteHumanView view)
        {
            // The optional live ledger must stay detached in this in-memory fixture.
            Assert(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(BridgeApiClient.ReceiptLedgerEnvVar)),
                "Worker tests require an isolated transport without a live ledger.");
            var client = new BridgeApiClient(new HttpClient(wire) { BaseAddress = new Uri("http://test.invalid") });
            var m = view.Meta;
            client.BindLiveMatch(new() { IsInGame = true, GameId = m.GameId, LoadId = m.LoadId,
                PluginVersion = m.BridgeVersion, Turn = m.Turn, NumberOfMajorEmpires = 4 });
            client.BindPlayerTurn(m.Turn);
            return client;
        }

        static ToolSessionContext Seat(BridgeApiClient client, EmpireCompleteHumanView view) =>
            new(view.Meta.Turn, 1, new() { MapDiskSyncMode = "Disabled" }, client, null!, null!) { CurrentRoundIndex = 1 };

        static ToolProcessOutcome Execute(ToolSessionContext ctx, EmpireCompleteHumanView page, LlmToolCall call)
        {
            ITurnToolHandler handler = call.Name == worker
                ? new SimulationOrderToolHandler() : new InspectionAndMetaToolHandler();
            var args = TurnToolCatalog.ParseArgumentsToStringMap(call.Name, call.ArgumentsJson);
            return handler.ExecuteAsync(ctx, call, TurnToolCatalog.AllSpecs[call.Name], args, page, default)
                .GetAwaiter().GetResult();
        }

        static GameActionBatchResponse Reply(int turn, string id, string? refusal = null)
        {
            bool accepted = refusal == null;
            return new()
            {
                EmpireIndex = 1, Turn = turn, TotalCommands = 1,
                SucceededCount = accepted ? 1 : 0, FailedCount = accepted ? 0 : 1,
                Results = [new()
                {
                    ActionId = id, ActionType = action, Succeeded = accepted, IsTimeout = false,
                    OrderType = accepted ? "OrderMoveWorkplacePopulation" : "OwnershipGuard",
                    OrderResponse = accepted ? "Valid" : refused,
                    PostOrderResponse = accepted ? "Valid" : null!, PostOrderResponseValue = accepted ? (byte)1 : null,
                    OutcomeKind = accepted ? OrderOutcomeKind.PendingOrUnverified : OrderOutcomeKind.Failed,
                    DurationMs = 1200, Message = refusal ?? "Order OrderMoveWorkplacePopulation accepted (Valid)."
                }]
            };
        }

        static void CheckSelection(JsonElement page, string id, int index, bool applied)
        {
            var selected = page.GetProperty("Selections").EnumerateArray().Single();
            var jobs = selected.GetProperty("Workplaces").EnumerateArray().ToArray();
            float Count(string name) => jobs.Single(row => row.GetProperty("WorkplaceType").GetString() == name)
                .GetProperty("AssignedPopulation").GetSingle();
            int science = (index == 1 ? 2 : 1) - (applied ? 1 : 0);
            Assert(selected.GetProperty("ActionId").GetString() == id &&
                selected.GetProperty("SettlementGuid").GetUInt64() == (ulong)(241 + index) &&
                jobs.Length == 4 && Count("Food") == 1 && Count("Industry") == 1 &&
                Count("Science") == science && Count("Money") == 2 - science,
                "The action observation copied another city or another transfer's counts.");
        }

        run("R318 inconsistent UI total clears only the affected worker hints and prevents dispatch", () =>
        {
            var page = OnePair();
            var city = page.Settlements.Single();
            var menu = Menu(page);
            string valid = menu.ToJsonString();
            Assert(Choices(menu, "job").SequenceEqual(new[] { "science" }) &&
                Choices(menu, "toJob").SequenceEqual(new[] { "money" }) &&
                Note(menu).Contains("242(occ=2/4, vac=2, maxMov=2, science>money<=2)"),
                "The only legal move is absent.");
            city.UiInputs.AssignedPopulation = 1;
            Menu(page, menu);
            Assert(Unrestricted(menu) && Note(menu).Contains("242(occ=?, vac=?, maxMov=?)") &&
                !Note(menu).Contains("science>money") &&
                EnginePanelInspector.InspectPanel(page, "cities", "242:workforce").Contains("Idle and assignable counts unknown"),
                "Contradictory counts inherited a transfer or kept an old restriction.");
            var wire = new ScriptedObservations();
            using var bridge = Client(wire, page);
            var result = Execute(Seat(bridge, page), page, Request(1, 1));
            var ticket = result.AuditedActions.Single().Res;
            Assert(wire.Requests.Count == 0 && !result.Succeeded && result.ErrorCode == "WorkforceUnavailable" &&
                ticket is { OrderType: "PreFlightValidation", OrderResponse: "WorkforceUnavailable", PostOrderResponse: null } &&
                ReferenceEquals(result.UpdatedView, page) && OrderAudit.VerifiedActions([ticket]) == 0,
                "A UI conflict reached the Bridge or was mistaken for a roster refusal.");
            city.UiInputs.AssignedPopulation = 2;
            Assert(Menu(page, menu).ToJsonString() == valid, "A later consistent page did not restore the original move.");
            city.UiInputs = null!;
            Assert(Menu(page, menu).ToJsonString() == valid, "An absent UI total was treated as a conflicting total.");
        });

        run("R318 unavailable rows never lend transfer limits to a healthy city", () =>
        {
            var page = OnePair();
            var second = Page(31).Settlements[3];
            page.Settlements.Add(second);
            second.UiInputs.AssignedPopulation = 3;
            var menu = Menu(page);
            Assert(Unrestricted(menu) && Note(menu).Contains("242(occ=2/4, vac=2, maxMov=2, science>money<=2)") &&
                Note(menu).Contains("244(occ=?, vac=?, maxMov=?)") && !Note(menu).Contains("244(Food"),
                "A healthy city and a contradictory city shared limits.");
            second.SettlementGuid = 242;
            second.Status = "Camp";
            Menu(page, menu);
            Assert(Unrestricted(menu) && !Note(menu).Contains("science>money"),
                "An ambiguous city ID supplied a transfer.");
            page.Settlements.Clear();
            Menu(page, menu);
            Assert(Unrestricted(menu) && !Note(menu).Contains(" Live note:") && !Note(menu, "toJob").Contains(" Live note:"),
                "An empty view inherited a city note.");
        });

        run("R318 partial capacity differs from malformed or conflicting worker counts", () =>
        {
            var page = OnePair();
            var city = page.Settlements.Single();
            var menu = Menu(page);
            city.Workplaces[2].MaxSlots = null;
            Menu(page, menu);
            Assert(Choices(menu, "job").SequenceEqual(new[] { "science" }) && Choices(menu, "toJob").Length == 4 &&
                Note(menu).Contains("capacity unknown") && !Note(menu, "toJob").Contains(" Live note:"),
                "An unknown capacity changed the source or preserved the previous destination.");
            city.UiInputs.AssignedPopulation = 1;
            Assert(Unrestricted(Menu(page, menu)) && !Note(menu).Contains("science>money"),
                "A missing capacity hid a known UI conflict.");
            foreach (Action<SettlementCompleteState> corrupt in new Action<SettlementCompleteState>[]
            {
                c => c.Workplaces[2].MaxSlots = 2.5f,
                c => c.Workplaces[2].MaxSlots = float.PositiveInfinity,
                c => c.Workplaces[2].MaxSlots = 2147483648f,
                c => c.Workplaces[2].MaxSlots = -1,
                c => c.Workplaces[3].AssignedPopulation = 1.5f,
                c => c.Workplaces[3].AssignedPopulation = float.NaN,
                c => c.Workplaces[3].MaxSlots = 1,
                c => c.Workplaces[3].WorkplaceType = "Science ",
                c => c.Workplaces[2].WorkplaceType = "science",
                c => { c.Workplaces[2].MaxSlots = 1073741824f; c.Workplaces[3].MaxSlots = 1073741824f; }
            })
            {
                var bad = OnePair();
                corrupt(bad.Settlements.Single());
                Menu(bad, menu);
                Assert(Unrestricted(menu) && Note(menu).Contains("242(occ=?, vac=?, maxMov=?)") &&
                    !Note(menu).Contains("science>money"), "Malformed workplace data advertised a numeric bound.");
            }
        });

        run("R318 native labels stay exact in current city menus", () =>
        {
            var view = OnePair();
            var menu = Menu(view);
            foreach (var slot in view.Settlements.Single().Workplaces)
            {
                string original = slot.WorkplaceType;
                slot.WorkplaceType = original.ToLowerInvariant();
                Menu(view, menu);
                Assert(Unrestricted(menu) && Note(menu).Contains("242(occ=?, vac=?, maxMov=?)") &&
                    !Note(menu).Contains("science>money"), "A single noncanonical label still allowed a transfer.");
                view.Meta.BridgeVersion = "0.6.19";
                Assert(Note(Menu(view, menu)).Contains("science>money<=2"), "A legacy label lost its worker hint.");
                view.Meta.BridgeVersion = "0.6.20";
                slot.WorkplaceType = original;
            }
        });

        run("R318 negative UI totals block transfers while an absent row remains valid", () =>
        {
            var page = OnePair();
            var city = page.Settlements.Single();
            var wire = new ScriptedObservations();
            using var bridge = Client(wire, page);
            var ctx = Seat(bridge, page);
            foreach (int count in new[] { -1, int.MinValue })
            {
                city.UiInputs = new() { AssignedPopulation = count };
                var result = Execute(ctx, page, Request(1, 1));
                var (command, ticket) = result.AuditedActions.Single();
                var menu = Menu(page);
                Assert(Unrestricted(menu) && Note(menu).Contains("242(occ=?, vac=?, maxMov=?)") &&
                    !result.Succeeded && result.ErrorCode == "WorkforceUnavailable" && wire.Requests.Count == 0 &&
                    ticket is { OrderType: "PreFlightValidation", PostOrderResponse: null },
                    "A negative UI observation became a missing row or reached dispatch.");
                city.UiInputs = null!;
                Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(command, page) == null &&
                    Note(Menu(page)).Contains("science>money<=2"), "An absent UI row blocked a valid move.");
            }
        });

        run("R318 five cities keep two legacy deadline refusals across reads and explicit retries", () => FiveCities(expired));
        run("R318 five cities keep two generic refusals across reads and explicit retries", () => FiveCities(unknown));

        static void FiveCities(string refusal)
        {
            var page = Page(41);
            var wire = new ScriptedObservations();
            using var bridge = Client(wire, page);
            var ctx = Seat(bridge, page);
            var tickets = new List<GameActionResultDto>();
            var originals = new List<string>();
            var expected = new List<string>();
            int moved = 0;
            bool observed = false;

            void VerifyTransport()
            {
                // The city panel may ask for optional rules. The mock always returns a local miss.
                Assert(wire.Replies.Count == 0 &&
                    wire.Requests.Where(s => s != "GET /api/v1/match-rules").SequenceEqual(expected),
                    "A write was repeated, reordered or replaced by a read of a different player.");
            }

            void Fresh()
            {
                int frame = page.Meta.SandboxFrame + 1;
                wire.Add(Page(frame, moved));
                expected.Add(read);
                page = ctx.RefreshViewAfterMutationAsync(page, true, false, default, settleDelayMs: 0)
                    .GetAwaiter().GetResult();
                Assert(!ctx.LastRefreshFailed && !ctx.NeedsFreshViewBeforeNextMutation &&
                    page.Meta.SandboxFrame == frame, "The next group reused an old page.");
                observed = true;
                VerifyTransport();
            }

            void Submit(LlmToolCall call, int index, bool applied)
            {
                Assert(observed && !ctx.NeedsFreshViewBeforeNextMutation && (moved & (1 << index)) == 0,
                    "The fixture submitted without a fresh input or reused a completed transfer.");
                var input = page;
                int frame = input.Meta.SandboxFrame + 1;
                if (applied) moved |= 1 << index;
                var reply = Reply(ctx.Turn, call.Id, applied ? null : refusal);
                var initial = reply.Results.Single();
                Assert(initial.OutcomeKind == (applied ? OrderOutcomeKind.PendingOrUnverified : OrderOutcomeKind.Failed) &&
                    initial.VerificationMessage == null && OrderAudit.VerifiedActions([initial]) == 0,
                    "The raw Bridge result already claimed a verified transfer.");
                wire.Add(reply);
                wire.Add(Page(frame, moved));
                expected.Add(post);
                expected.Add(read);
                var result = Execute(ctx, input, call);
                var final = EmpireTurnToolSession.FinalizeSequentialToolView(ctx, false, input, result, ref observed);
                page = final.NextView;
                result = final.Outcome;
                VerifyTransport();
                var (cmd, ticket) = result.AuditedActions.Single();
                var p = cmd.Parameters;
                Assert(page.Meta.SandboxFrame == frame && ReferenceEquals(page, result.UpdatedView) &&
                    result.TargetKey == CityId(index) && cmd.ActionId == call.Id && ticket.ActionId == call.Id &&
                    cmd.ActionType == action && ticket.ActionType == action && p.Count == 4 &&
                    p["settlementGuid"] == CityId(index) && p["workplace"] == "Science" &&
                    p["toWorkplace"] == "Money" && p["delta"] == "1" && !ticket.IsTimeout &&
                    result.Succeeded == applied && ticket.Succeeded == applied &&
                    OrderAudit.Kind(ticket) == (applied ? OrderAudit.Applied : OrderAudit.Rejected) &&
                    AtomicOrderReceiptLedger.ClassifyOrderOutcome(ticket) ==
                        (applied ? ReceiptOutcomeKinds.Applied : ReceiptOutcomeKinds.Rejected) &&
                    OrderAudit.VerifiedActions([ticket]) == (applied ? 1 : 0),
                    "The submitted city, requested transfer, reply or evidence level changed.");
                if (applied)
                    Assert(ticket is { OrderType: "OrderMoveWorkplacePopulation", OrderResponse: "Valid",
                            PostOrderResponse: "Valid", PostOrderResponseValue: 1, OutcomeKind: OrderOutcomeKind.Applied } &&
                        result.Feedback == "SUCCESS: " + ticket.VerificationMessage &&
                        result.Feedback.Contains("cityId=" + CityId(index)),
                        "An accepted transfer lacks its own verified city report.");
                else
                    Assert(ticket is { OrderType: "OwnershipGuard", OrderResponse: refused, PostOrderResponse: null,
                            PostOrderResponseValue: null, OutcomeKind: OrderOutcomeKind.Failed,
                            FailureCode: null, VerificationMessage: null } &&
                        ticket.Message == refusal && result.ErrorCode == refused &&
                        result.Feedback == "ERROR [" + refused + "] " + refusal,
                        "The host invented a native verdict or dropped the original no-order response.");

                var proof = ToolDeliveryProof.Capture(result.Feedback, 1, ctx.Turn, input, page,
                    call.Name, call.ArgumentsJson, action: call.Id);
                var observation = PlayerOrderObservation.Capture(1, ctx.Turn, input, result);
                Assert(proof != null && proof.HasFullBody(result.Feedback) && !proof.HasFullBody(result.Feedback[..^1]) &&
                    proof.InputFrame == input.Meta.SandboxFrame && proof.ReturnedFrame == frame &&
                    proof.InputObservation == input.Meta.SeatObservationSequence &&
                    proof.ReturnedObservation == page.Meta.SeatObservationSequence &&
                    proof.InputCapturedAtUtc == input.Meta.CapturedAtUtc && proof.ReturnedCapturedAtUtc == page.Meta.CapturedAtUtc &&
                    observation != null && observation.InputFrame == input.Meta.SandboxFrame && observation.ReturnedFrame == frame &&
                    observation.ActionIds.SequenceEqual(new[] { call.Id }) && observation.Returned.HasValue,
                    "Input/output frames, clocks, body digest or action identity no longer agree.");
                CheckSelection(observation!.Input, call.Id, index, false);
                CheckSelection(observation.Returned!.Value, call.Id, index, applied);
                tickets.Add(ticket);
                originals.Add(JsonSerializer.Serialize(ticket));
                ctx.RecordToolOutcomeForRejectionFeedback(call.Name, result.TargetKey, result.Succeeded, result.ErrorCode, result.Feedback);
            }

            void Unresolved(params int[] indexes)
            {
                var notices = ctx.CollectTopUnrecoverableRejections();
                Assert(notices.Count == indexes.Length && indexes.All(i =>
                    notices.Contains($"[{refused} @ {worker}({CityId(i)})] ERROR [{refused}] {refusal}")),
                    "A read, unrelated success or later transfer cleared the wrong city.");
            }

            var first = Enumerable.Range(0, 5).Select(i => Request(i, 1)).Append(Panel(1)).Append(Panel(3)).ToList();
            var groups = EmpireTurnToolSession.PartitionNonTerminalCallsIntoExecutionGroups(first);
            Assert(groups.Count == 6 && groups.Take(5).All(g => !g.IsParallelReadOnlyBatch && g.Calls.Count == 1) &&
                groups[5].IsParallelReadOnlyBatch && groups[5].Calls.Count == 2 &&
                groups.SelectMany(g => g.Calls).SequenceEqual(first),
                "City mutations ran as parallel reads or the two city panels were reordered.");
            Fresh();
            for (int i = 0; i < 5; i++) Submit(groups[i].Calls.Single(), i, i is not (1 or 3));
            Assert(OrderAudit.VerifiedActions(tickets) == 3 && tickets.Count == 5,
                "The first reply received credit for an unposted order.");
            Unresolved(1, 3);

            var panels = groups[5].Calls;
            Assert(EmpireTurnToolSession.ShouldRefreshLiveViewBeforeReadOnlyGroup(page, panels) &&
                EmpireTurnToolSession.NeedsFreshHexes(panels), "The follow-up reads were not eligible for a fresh page.");
            Fresh();
            // Use one shared read-group snapshot without scheduling background work.
            for (int j = 0; j < panels.Count; j++)
            {
                int index = j == 0 ? 1 : 3;
                var call = panels[j];
                var panel = Execute(ctx, page, call);
                string body = EmpireTurnToolSession.FramePlayerPanel(call, page, panel.Feedback);
                var proof = ToolDeliveryProof.Capture(body, 1, ctx.Turn, page, panel.UpdatedView,
                    call.Name, call.ArgumentsJson, action: call.Id);
                Assert(panel.Succeeded && panel.AuditedActions.Count == 0 && ReferenceEquals(page, panel.UpdatedView) &&
                    body.StartsWith($"[Panel input T{ctx.Turn} E1 F{page.Meta.SandboxFrame}]\n", StringComparison.Ordinal) &&
                    body.Contains($"(cityId={CityId(index)}, City)") && !body.Contains("cityId=" + CityId(4 - index)) &&
                    body.Contains(index == 1 ? "Science 2/2" : "Science 1/2") &&
                    body.Contains(index == 1 ? "Money 0/2" : "Money 1/2") &&
                    proof != null && proof.HasFullBody(body) && proof.InputObservation == page.Meta.SeatObservationSequence &&
                    proof.ReturnedObservation == proof.InputObservation,
                    "A workforce panel dispatched an order, changed frames or showed a different city.");
                ctx.RecordToolOutcomeForRejectionFeedback(call.Name, panel.TargetKey, panel.Succeeded, panel.ErrorCode, panel.Feedback);
                VerifyTransport();
                Unresolved(1, 3);
            }

            ctx.CurrentRoundIndex = 2;
            observed = false;
            var later = EmpireTurnToolSession.PartitionNonTerminalCallsIntoExecutionGroups([Request(1, 2), Request(3, 2)]);
            Assert(later.Count == 2 && later.All(g => !g.IsParallelReadOnlyBatch && g.Calls.Count == 1),
                "The second reply did not contain two explicit operations.");
            Fresh();
            for (int j = 0; j < later.Count; j++)
            {
                int index = j == 0 ? 1 : 3;
                var call = later[j].Calls.Single();
                Assert(call.Id != first[index].Id && call.ArgumentsJson == first[index].ArgumentsJson,
                    "The second reply must use a new action ID and the exact original arguments.");
                Submit(call, index, true);
                if (j == 0) Unresolved(3);
            }
            Unresolved();
            Assert(moved == 31 && tickets.Count == 7 && tickets.Distinct().Count() == 7 &&
                tickets.Select(t => t.ActionId).Distinct(StringComparer.Ordinal).Count() == 7 &&
                tickets.Select(t => JsonSerializer.Serialize(t)).SequenceEqual(originals) &&
                OrderAudit.VerifiedActions(tickets) == 5 && tickets.Count(t => OrderAudit.Kind(t) == OrderAudit.Rejected) == 2,
                "A later success overwrote a refusal, merged action identities or counted a transfer twice.");
        }

        run("R318 a changed city after a generic refusal proves neither a deadline nor an applied order", () =>
        {
            var input = Page(60);
            var wire = new ScriptedObservations();
            using var bridge = Client(wire, input);
            var call = Request(1, 1);
            wire.Add(Reply(input.Meta.Turn, call.Id, unknown));
            wire.Add(Page(61, 1 << 1));
            var result = Execute(Seat(bridge, input), input, call);
            var ticket = result.AuditedActions.Single().Res;
            Assert(wire.Requests.SequenceEqual(new[] { post, read }) && wire.Replies.Count == 0 &&
                result.UpdatedView.Meta.SandboxFrame == 61 && result.Feedback == "ERROR [" + refused + "] " + unknown &&
                ticket is { Message: unknown, OrderType: "OwnershipGuard", PostOrderResponse: null,
                    OrderResponse: refused, IsTimeout: false, Succeeded: false } && OrderAudit.VerifiedActions([ticket]) == 0,
                "Duration or a later reassignment was interpreted as evidence of dispatch or a timed wait.");
        });

        run("R318 an acknowledged transfer with conflicting UI evidence remains unverified", () =>
        {
            var before = Page(80);
            var after = Page(81, 1 << 1);
            var call = Request(1, 1);
            var cmd = SimulationOrderToolHandler.TranslateToBridgeCommand(call.Id, call.Name,
                TurnToolCatalog.ParseArgumentsToStringMap(call.Name, call.ArgumentsJson), before).Cmd!;
            var ack = Reply(before.Meta.Turn, call.Id).Results.Single();
            OrderOutcomeKind Verify() =>
                SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ack, before, after).Outcome;
            Assert(Verify() == OrderOutcomeKind.Applied, "The control transfer did not match the native ticket.");
            after.Settlements[1].UiInputs.AssignedPopulation = 3;
            Assert(Verify() == OrderOutcomeKind.PendingOrUnverified, "An inconsistent returned UI confirmed the order.");
            after.Settlements[1].UiInputs.AssignedPopulation = 4;
            before.Settlements[1].UiInputs.AssignedPopulation = 3;
            Assert(Verify() == OrderOutcomeKind.PendingOrUnverified, "An inconsistent input UI confirmed the order.");
            before.Settlements[1].UiInputs = after.Settlements[1].UiInputs = null!;
            Assert(Verify() == OrderOutcomeKind.Applied, "Two complete worker tables required an absent UI row.");
        });
    }
}
