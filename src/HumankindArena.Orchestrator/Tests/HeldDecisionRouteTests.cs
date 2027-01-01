using System.Text.Json;
using System.Text.Json.Nodes;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    // Pure filters only. No permit, provider client, claim file or live session is constructed.
    private static void HeldDecisionRouteTests(Action<string, Action> run)
    {
        const string tag = "HeldRoute ";
        static LlmEndpointProfile Profile() => new()
        {
            Model = "fixture", ReasoningEffort = "high", MaxOutputTokens = 4096,
            ProviderName = "offline", Stream = false, RequestTimeoutSeconds = 60, MaxRetries = 2
        };
        static LlmCallAuditRecord Call(long seq, int seat, int round, bool failed = false) => new()
        {
            CallSequence = seq, Turn = 5, EmpireIndex = seat, Round = round, CallIndexWithinTurn = round,
            SubPhase = 1, SubPhaseIndex = 1, PhaseKind = "Interactive", Succeeded = !failed,
            ParseSucceeded = !failed, CommandCount = 0, HttpStatusCode = failed ? 0 : 200,
            FinalTransportStage = failed ? "AmbiguousPostSend" : "", StreamRequested = false,
            Attempts = 1, PriorRetries = [], TransportTraceVersion = 1, TotalElapsedMs = 120,
            RequestedModel = "fixture", ReasoningEffort = "high", MaxOutputTokens = 4096,
            ReturnedToolDigests = []
        };
        static LlmCallAuditRecord Final() => Call(7, 0, 3, true);
        static bool Fits(LlmCallAuditRecord row, bool recoverable = false) =>
            TrialReplies.HeldFailureMatches(row, 0, 5, 3, 7, 4, recoverable);
        static TrialReplies Window() => new(5, [0, 1, 3], [], 20, 8, 1, "sample", "one", "prepared", 2, 8, 9)
        {
            Controllers = [0, 1, 2, 3],
            EarlierCalls = [Call(3, 1, 1), Call(2, 0, 1), Call(4, 2, 1), Call(5, 0, 2), Call(6, 3, 1), Final()],
            Interrupted = new() { [0] = new(0, 5, 3, [new() { EmpireIndex = 0, Turn = 5, Round = 1 }]) }
        };
        static bool Closed(TrialReplies trial, params int[] terminal) =>
            TrialReplies.HeldSeatComplete(trial, terminal.ToHashSet(), 0, 5, 3, 7, 4);

        run(tag + "the ambiguous failure stays ineligible for ordinary recovery", () =>
        {
            var row = Final();
            Assert(Fits(row) && !TrialReplies.Recoverable(row, 4, Profile()) &&
                TrialReplies.InspectPauseRecoverability(row, 4, Profile()).Stage == "AmbiguousPostSend" &&
                !Fits(row, true), "An uncertain send acquired replay rights.");
            row.HttpStatusCode = 503;
            row.FinalTransportStage = "HttpStatus";
            Assert(TrialReplies.Recoverable(row, 4, Profile()) && !Fits(row),
                "A regular interruption could enter the separate held route.");
        });

        run(tag + "an explicit empty last record is required, including seat zero", () =>
        {
            static bool Last(JsonObject o) => TrialReplies.HeldLedgerEntry(JsonSerializer.SerializeToElement(o), 7, 7, 5);
            var sample = JsonSerializer.SerializeToNode(Final())!.AsObject();
            Assert(Last(sample), "An empty failure with no decision stamp was rejected.");
            foreach (string key in new[] { "Succeeded", "EmpireIndex", "Turn", "CallSequence", "PhaseKind",
                "HttpStatusCode", "CommandCount", "ResponseChars", "ReasoningChars", "SseChunkCount",
                "ParseSucceeded", "ReturnedToolDigests" })
            {
                var copy = sample.DeepClone().AsObject();
                copy.Remove(key);
                Assert(!Last(copy), "A missing field supplied an implicit zero.");
            }
            sample["ReturnedToolDigests"] = new JsonArray("extra");
            Assert(!Last(sample), "The failure declared a returned tool.");
        });

        run(tag + "all earlier provider rows must have succeeded, even in older turns", () =>
        {
            static bool Seen(LlmCallAuditRecord row, long ordinal) =>
                TrialReplies.HeldLedgerEntry(JsonSerializer.SerializeToElement(row), ordinal, 7, 5);
            var row = Call(3, 3, 1);
            Assert(Seen(row, 2) && !Seen(row, 7) && !Seen(Final(), 6),
                "Earlier interleaving or the last append was misread.");
            row.PhaseKind = "WakeUp";
            Assert(!Seen(row, 2), "A same-turn reply was ignored.");
            row.Turn = 4;
            Assert(Seen(row, 2), "A completed older turn was mistaken for an active wave.");
            row.Succeeded = false;
            Assert(!Seen(row, 2), "An earlier provider failure was lost.");
        });

        run(tag + "wrong actor, exhausted budget and returned content cannot match", () =>
        {
            foreach (var change in new Action<LlmCallAuditRecord>[]
            {
                x => x.CallSequence--, x => x.EmpireIndex++, x => x.Round++, x => x.Turn++,
                x => x.SubPhase++, x => x.SubPhaseIndex++, x => x.PhaseKind = "WakeUp",
                x => x.CallIndexWithinTurn++, x => x.Succeeded = true, x => x.ParseSucceeded = true,
                x => x.FinalTransportStage = "PreConnect", x => x.HttpStatusCode = 409,
                x => x.CommandCount++, x => x.ResponseChars++, x => x.ReasoningChars++, x => x.SseChunkCount++,
                x => x.ReturnedToolDigests = null, x => x.ReturnedToolDigests = ["extra"],
                x => x.DecisionView = new(1, 5, 0, 2, 1, DateTimeOffset.UnixEpoch)
            })
            {
                var row = Final();
                change(row);
                Assert(!Fits(row), "A different failure qualified.");
            }
            Assert(!TrialReplies.HeldFailureMatches(Final(), 0, 5, 3, 7, 3, false),
                "The spent call was refunded.");
        });

        run(tag + "only the interrupted living actor may lack an end gate", () =>
        {
            var trial = Window();
            Assert(Closed(trial, 1, 3) && Closed(trial, 1, 2, 3) && !Closed(trial, 1, 2) && !Closed(trial, 0, 1, 3),
                "A previously eliminated actor replaced a living end gate.");
            Assert(!Closed(trial with { Seats = [1, 3] }, 1, 3) &&
                !Closed(trial with { Pending = [1] }, 1, 3) && !Closed(trial with { Waves = 1 }, 1, 3) &&
                !Closed(trial with { ScannedThrough = 1 }, 1, 3), "A closed seat or reply wave was reopened.");
            trial.Interrupted.Add(1, new(1, 5, 1, []));
            Assert(!Closed(trial, 1, 3), "A second interruption was ignored.");
        });

        run(tag + "the actor's prior calls, history and spent round stay bound", () =>
        {
            var trial = Window();
            Assert(Closed(trial, 1, 3), "A complete history did not fit.");
            trial.Interrupted[0].History[0].EmpireIndex = 1;
            Assert(!Closed(trial, 1, 3), "Another seat's tools crossed the boundary.");
            trial = Window();
            trial.EarlierCalls.RemoveAt(1);
            Assert(!Closed(trial, 1, 3), "A prior round was dropped.");
            trial = Window();
            trial.EarlierCalls[^1].Succeeded = true;
            Assert(!Closed(trial, 1, 3), "A successful last row was treated as empty.");
            trial = Window();
            trial.EarlierCalls.Add(Call(8, 1, 2));
            Assert(!Closed(trial, 1, 3), "A later call was hidden.");
        });

        run(tag + "read tools count as history, not as orders", () =>
        {
            var read = new ToolCallAuditLine { ToolName = "view_panel", TimestampUtc = DateTimeOffset.UnixEpoch,
                ProviderCallSequence = 2, VerifiedActions = 0, OrderRows = 0, Succeeded = true };
            Assert(TrialReplies.HeldToolSettled(read, 7), "A successful read needed an action receipt.");
            read.Succeeded = false;
            Assert(TrialReplies.HeldToolSettled(read, 7), "A settled refusal was classified as pending.");
            read.PendingVerification = true;
            Assert(!TrialReplies.HeldToolSettled(read, 7), "A pending tool was accepted.");
            read.PendingVerification = false;
            read.ProviderCallSequence = 7;
            Assert(!TrialReplies.HeldToolSettled(read, 7), "A tool belongs to the empty call.");
            read.ProviderCallSequence = null;
            Assert(!TrialReplies.HeldToolSettled(read, 7), "An unbound tool was accepted.");
            var trial = Window();
            trial.EarlierCalls[1].ReturnedToolDigests = ["read", "refused"];
            var counts = new Dictionary<long, int> { [2] = 2 };
            Assert(TrialReplies.HeldToolsComplete(trial.EarlierCalls, counts), "A read or soft refusal was dropped.");
            counts[2]--;
            Assert(!TrialReplies.HeldToolsComplete(trial.EarlierCalls, counts), "Incomplete tool history accepted.");
            counts[2]++;
            counts[7] = 1;
            Assert(!TrialReplies.HeldToolsComplete(trial.EarlierCalls, counts), "A tool was assigned to the failed call.");
        });

        run(tag + "only unresolved and release orders stop a settled history", () =>
        {
            static bool Accept(string outcome, string order = "", string response = "") =>
                TrialReplies.HeldOrderResolved(new() { Outcome = outcome, OrderType = order, OrderResponse = response });
            Assert(Accept(OrderAudit.Applied) && Accept(OrderAudit.Batch) && Accept(OrderAudit.Rejected) &&
                Accept(OrderAudit.Meta) && !Accept(OrderAudit.Pending) && !Accept(OrderAudit.Ready) &&
                !Accept("") && !Accept(OrderAudit.Rejected, "OrderEmpireReady") &&
                !Accept(OrderAudit.Applied, response: "PendingUnverified"), "Incorrect order classification.");
        });
    }
}
