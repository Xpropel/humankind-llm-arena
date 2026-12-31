using System.Text;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Editor = HumankindArena.Orchestrator.Tools.EditableQueueToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunResearchParent299Tests(Action<string, Action> run)
    {
        const string parent = "Study_Base", child = "Study_Child", other = "Study_Other", tail = "Study_Last";
        const string cue = "Skip IDs already queued.";
        const string oldAdvice = "do not replay applied items; submit only remaining unsubmitted intents";
        const string earlier = "0.6.19", current = "0.6.20";

        EmpireCompleteHumanView At(string version, int frame, params string[] names)
        {
            var view = new EmpireCompleteHumanView
            {
                Meta = new()
                {
                    GameId = "fixture", LoadId = "load", IsAlive = true, EmpireIndex = 1, EmpireGuid = 77,
                    NumberOfMajorEmpires = 3, Turn = 9, SandboxFrame = frame, BridgeVersion = version,
                    SeatObservationSequence = frame, CapturedAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(frame),
                    WorldWidth = 15, WorldHeight = 10
                },
                UnavailableSections = [],
                Technology = new()
                {
                    QueueObserved = true, QueueSource = ResearchVisibility.Department, QueueViewerEmpireIndex = 1,
                    QueueConstraints = [], ResearchNet = 10, ResearchNetExact = 10m,
                    Queue = names.Select((id, i) => new QueuedTechnologyDto
                    {
                        DefinitionName = id, QueueIndex = i, CostExact = 50m, InvestedScienceExact = 0m
                    }).ToList(),
                    AllTechnologies = new[] { parent, child, other, tail }.Select(id => new TechnologyNodeDto
                    {
                        DefinitionName = id, State = id == child ? "LockedByTechnology" : "Available",
                        IsInQueue = names.Contains(id), PrerequisiteSatisfied = id != child,
                        Prerequisites = id == child ? [parent] : []
                    }).ToList()
                }
            };
            if (names.Contains(child)) view.Technology.QueueConstraints.Add(new() { Parent = parent, Child = child });
            return view;
        }

        ToolProcessOutcome Replay(string[] request, EmpireCompleteHumanView first, EmpireCompleteHumanView[] reads,
            int expectedSends, Action<EmpireCompleteHumanView>? beforeSecond = null,
            Action<GameActionResultDto>? secondTicket = null)
        {
            var plan = Editor.MakeQueuePlan(first, "batch", new()
            {
                ["op"] = "add", ["techs"] = JsonSerializer.Serialize(request)
            }, true);
            int checks = 0, sent = 0, seen = 0;
            var events = new List<(string Stage, ActionViewBatchMeta Step)>();
            var result = Editor.ExecuteSteps(first, plan, (view, cmd) =>
            {
                if (++checks == 2) beforeSecond?.Invoke(view);
                Editor.ValidateResearchAddStep(view, cmd.Parameters["technologyName"]);
                return Task.CompletedTask;
            }, cmd =>
            {
                var ticket = new GameActionResultDto
                {
                    ActionId = cmd.ActionId, ActionType = cmd.ActionType, Succeeded = true,
                    OrderType = "OrderEnqueueTechnology", OrderResponse = "Valid",
                    PostOrderResponse = "Valid", PostOrderResponseValue = 1
                };
                if (++sent == 2) secondTicket?.Invoke(ticket);
                return Task.FromResult(ticket);
            }, (_, _) => Task.FromResult<EmpireCompleteHumanView?>(reads[seen++]), default,
                recordView: (stage, _, _, meta) => events.Add((stage, meta))).GetAwaiter().GetResult();
            Assert(sent == expectedSends && seen == reads.Length && result.AuditedActions.Count == sent &&
                result.AuditedActions.Select((x, i) => x.Cmd == plan.Orders[i] && x.Cmd.ActionId == "batch_" + i &&
                    x.Cmd.Parameters["technologyName"] == request[i] && x.Res.ActionId == x.Cmd.ActionId).All(x => x),
                "A parent was dispatched, a later intent was replayed, or a receipt was reassigned.");
            Assert(events.Count == checks * 2 && events[1].Stage == "post_accept" &&
                events[1].Step.AutoQueuedPrerequisites is [parent] &&
                events.All(x => x.Step.BatchId == "batch_0" && x.Step.BatchTotal == request.Length),
                "The native insertion was missing or the batch was split.");
            if (checks > sent)
                Assert(events[^1].Stage == "post_unsubmitted" && events[^1].Step.ItemIndex == sent + 1 &&
                    events[^1].Step.Disposition == "not_submitted" && events[^1].Step.AutoQueuedPrerequisites == null,
                    "The stopped row changed status.");
            return result;
        }

        run("ResearchParent299 automatic prerequisite is skipped without losing the unsubmitted suffix", () =>
        {
            ToolProcessOutcome Batch(string version) => Replay([child, other, parent, tail], At(version, 10),
                [At(version, 11, parent, child), At(version, 12, parent, child, other)], 2);
            var now = Batch(current);
            var old = Batch(earlier);
            Assert(!now.Succeeded && now.ErrorCode == "AlreadyQueued" && now.AuditedActions.All(x =>
                x.Res.OutcomeKind == OrderOutcomeKind.Applied) && now.Feedback.Contains("Attempted 2/4. Matched replies 2.") &&
                now.Feedback.Contains($"Stopped at item 3/4 {parent} (not submitted): {parent} is already in the research queue as a prerequisite.") &&
                now.Feedback.Contains($"[Applied]=[{child}, {other}] | [Auto-enqueued prerequisites]=[{parent}] | " +
                    $"[Unsubmitted remaining]=[{parent}, {tail}] | [Stop reason]=AlreadyQueued: {parent} — ") &&
                now.Feedback.Split(cue).Length == 2 && !now.Feedback.Contains("submit only") &&
                !now.Feedback.Contains("Use move") && now.Feedback.Contains("Live Research Queue (3 tech(s)"),
                "Unsent intents must remain visible without asking the model to queue the parent again.");
            Assert(!old.Succeeded && old.ErrorCode == "AlreadyQueued" && old.Feedback.Contains(oldAdvice) &&
                old.Feedback.Contains("Use move with explicit indices.") && !old.Feedback.Contains(cue) &&
                now.Feedback.Length <= old.Feedback.Length &&
                Encoding.UTF8.GetByteCount(now.Feedback) <= Encoding.UTF8.GetByteCount(old.Feedback) &&
                old.Feedback.Replace("queue. Use move with explicit indices.", "queue as a prerequisite.")
                    .Replace(oldAdvice, "do not replay applied items. " + cue) == now.Feedback &&
                now.AuditedActions.Select(x => x.Res.VerificationMessage).SequenceEqual(
                    old.AuditedActions.Select(x => x.Res.VerificationMessage)),
                "A legacy reply, ticket, queue row, or feedback budget changed.");
        });

        run("ResearchParent299 last explicit request can already be queued as a prerequisite", () =>
        {
            var outcome = Replay([child, parent], At(current, 10), [At(current, 11, parent, child)], 1);
            Assert(outcome.ErrorCode == "AlreadyQueued" && outcome.Feedback.Contains(cue) &&
                outcome.Feedback.Contains($"[Unsubmitted remaining]=[{parent}]") &&
                outcome.Feedback.Contains("Attempted 1/2. Matched replies 1."), "Last parent was treated as a new dispatch.");
        });

        run("ResearchParent299 different remaining IDs and a successful batch keep ordinary feedback", () =>
        {
            var done = Replay([child, other], At(current, 10),
                [At(current, 11, parent, child), At(current, 12, parent, child, other)], 2);
            Assert(done.Succeeded && done.Feedback.Contains(oldAdvice) && !done.Feedback.Contains(cue),
                "An automatic insertion alone changed success feedback.");
            var different = Replay([child, other, parent], At(current, 10), [At(current, 11, parent, child)], 1,
                view => view.Technology = At(current, 11, parent, child, other).Technology);
            Assert(different.ErrorCode == "AlreadyQueued" && different.Feedback.Contains(oldAdvice) &&
                !different.Feedback.Contains(cue), "A different queued item inherited the prerequisite warning.");
        });

        run("ResearchParent299 missing or conflicting queue witnesses cannot change the stop reason", () =>
        {
            foreach (Action<EmpireCompleteHumanView> alter in new Action<EmpireCompleteHumanView>[]
            {
                v => { v.Technology.Queue.RemoveAt(0); v.Technology.Queue[0].QueueIndex = 0; },
                v => v.Technology.Queue.RemoveAt(1),
                v => v.Technology.Queue.Add(new() { DefinitionName = parent, QueueIndex = 2 }),
                v => v.Technology.QueueConstraints.Clear(),
                v => v.Technology.AllTechnologies.Single(n => n.DefinitionName == parent).IsInQueue = false,
                v => v.Technology.AllTechnologies.Single(n => n.DefinitionName == child).Prerequisites.Clear(),
                v => v.Technology.AllTechnologies.Single(n => n.DefinitionName == child).PrerequisiteSatisfied = true,
                v => v.Technology.QueueViewerEmpireIndex = 2,
                v => { v.Technology.QueueSource = ResearchVisibility.Ai; v.Technology.QueueConstraints = null; }
            })
            {
                var stopped = Replay([child, parent], At(current, 10), [At(current, 11, parent, child)], 1, alter);
                Assert(!stopped.Succeeded && stopped.ErrorCode is ("AlreadyQueued" or "QueueUnverified") &&
                    stopped.Feedback.Contains(oldAdvice) && !stopped.Feedback.Contains(cue),
                    "A stale, ambiguous or foreign reading promoted an automatic parent.");
            }
            var fallback = At(current, 10);
            fallback.Technology.QueueSource = ResearchVisibility.Ai;
            fallback.Technology.QueueConstraints = null;
            var older = Replay([child, parent], fallback, [At(current, 11, parent, child)], 1);
            Assert(older.ErrorCode == "AlreadyQueued" && older.Feedback.Contains(oldAdvice) && !older.Feedback.Contains(cue),
                "An AI-only starting view was promoted to a full department chain.");
        });

        run("ResearchParent299 posted errors and pending tickets cannot become preflight skips", () =>
        {
            foreach (bool pending in new[] { false, true })
            {
                var stopped = Replay([child, other, parent], At(current, 10), [At(current, 11, parent, child)], 2,
                    secondTicket: ticket =>
                    {
                        ticket.PostOrderResponseValue = 2;
                        if (pending) return;
                        ticket.Succeeded = false;
                        ticket.OrderResponse = "AlreadyQueued";
                        ticket.PostOrderResponse = "Invalid";
                    });
                Assert(!stopped.Succeeded && stopped.ErrorCode == (pending ? "PendingOrUnverified" : "AlreadyQueued") &&
                    stopped.Feedback.Contains(oldAdvice) && !stopped.Feedback.Contains(cue) &&
                    stopped.Feedback.Contains($"[Unsubmitted remaining]=[{parent}]") &&
                    stopped.Feedback.Contains("Attempted 2/3. Matched replies 2."), "Submitted and unsubmitted rows were mixed.");
            }
        });

        run("ResearchParent299 planning duplicates and city queue errors cannot borrow a batch notice", () =>
        {
            foreach (string op in new[] { "add", "top" })
            {
                try
                {
                    Editor.MakeQueuePlan(At(current, 10, parent), "existing", new() { ["op"] = op, ["tech"] = parent }, true);
                    throw new InvalidOperationException("A previously queued item passed initial planning.");
                }
                catch (Editor.QueueInputException e)
                {
                    Assert(e.Code == "AlreadyQueued" && e.Message.Contains("Use move with explicit indices.") &&
                        !e.Message.Contains(cue), "A prior selection was attributed to this batch.");
                }
            }
            var city = new Editor.QueuePlan(false, 41, "add",
                [new() { ActionId = "city_0", ActionType = "enqueue_construction" },
                 new() { ActionId = "city_1", ActionType = "enqueue_construction" }]);
            var result = Editor.ExecuteSteps(At(current, 10), city,
                (_, _) => throw new Editor.QueueInputException("AlreadyQueued", "Existing city entry."),
                _ => throw new InvalidOperationException("Unexpected dispatch."),
                _ => throw new InvalidOperationException("Unexpected refresh."), default).GetAwaiter().GetResult();
            Assert(result.ErrorCode == "AlreadyQueued" && result.AuditedActions.Count == 0 &&
                result.Feedback.Contains(oldAdvice) && !result.Feedback.Contains(cue), "A city stop gained a research hint.");
        });
    }
}
