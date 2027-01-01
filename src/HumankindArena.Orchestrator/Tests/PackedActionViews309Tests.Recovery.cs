using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public sealed partial class MatchTelemetryRecorder
{
    internal static partial class PackedActionViews309Tests
    {
        private const string Actions = "action_audit.jsonl";

        private static void RegisterEmptyPackedJournal(Action<string, Action> run)
        {
            RegisterPausedIndex311(run);
            RegisterProvider311(run);
            RegisterWake311(run);
            foreach (string status in new[] { "PausedForPlayerInput", "PausedProviderOutage" })
                foreach (bool empty in new[] { false, true })
                    run($"R309 packed recovery checks {status} with {(empty ? "zero bytes" : "missing index")}",
                        () => LostPackedJournal(status, empty));
            run("R309 direct packed restore cannot restart a lost journal at sequence one",
                () => LostPackedJournal("Running", false));
            run("R309 intact packed evidence resumes with its original owner and alias",
                IntactPackedJournal);
            run("R309 plain historical orders do not require a packed journal", PlainOrderWithoutViews);
            foreach (string kind in new[]{ "ready", "memory", "pending", "rejected", "batch", "preflight",
                         "unavailable", "other value", "null value", "short type", "lowercase type" })
                run("R309 empty packed recovery excludes " + kind, () => AllowedEmptyJournal(kind));
            foreach (bool duplicate in new[] { false, true })
                run("R309 empty packed recovery rejects " + (duplicate ? "ambiguous" : "invalid") + " earlier row",
                    () => BadEarlierOrder(duplicate));
        }

        // Exercise the recorder's classification, hash chain and actual resume constructor.
        private static void LogOrder(Sample sample, string kind)
        {
            var request = new GameActionCommandDto
            {
                ActionId = "sample-" + kind,
                ActionType = kind switch { "ready" => "end_turn", "memory" => "save_notes", _ => "move_army" }
            };
            var result = new GameActionResultDto
            {
                ActionId = request.ActionId, ActionType = request.ActionType,
                Succeeded = kind != "rejected",
                OrderType = kind switch
                {
                    "ready" => "OrderEmpireReady", "memory" => "EmpireMemoryScratchpad",
                    "preflight" => "PreFlightValidation", "short type" => "Order",
                    "lowercase type" => "OrdergoTo", _ => "OrderGoTo"
                },
                OrderResponse = kind switch
                {
                    "memory" => "NotGameOrder", "batch" => "VerifiedQueueBatch", _ => "Valid"
                },
                OutcomeKind = kind switch
                {
                    "pending" => OrderOutcomeKind.PendingOrUnverified,
                    "rejected" => OrderOutcomeKind.Failed, _ => OrderOutcomeKind.Applied
                },
                PostOrderResponse = kind == "unavailable" ? "Unknown" : "Valid",
                PostOrderResponseValue = kind switch { "other value" => (byte)2, "null value" => null, _ => (byte)1 }
            };
            sample.Recorder.RecordActionExecution(1, kind == "ready" ? 99 : 1, 0,
                new GameActionBatchRequest { ExpectedTurn = 1, Commands = [request] },
                new GameActionBatchResponse { Turn = 1, EmpireIndex = 0, TotalCommands = 1,
                    SucceededCount = result.Succeeded ? 1 : 0, FailedCount = result.Succeeded ? 0 : 1,
                    Results = [result] });
        }

        private static void EvidencePair(Sample sample)
        {
            var page = Page();
            sample.Recorder.RecordActionView(1, 0, "move_army", "move_army", "pre_action", page, "sample-applied");
            sample.Recorder.RecordActionView(1, 0, "move_army", "move_army", "post_settle", Page(12), "sample-applied");
            LogOrder(sample, "applied");
            // Only inspecting the last audit line would miss the applied order.
            LogOrder(sample, "memory");
            Check(sample.Rows() is [{ Deduplicated: false }, { Deduplicated: false }] &&
                File.ReadLines(sample.At(Actions)).Select(line=>JsonSerializer.Deserialize<ActionAuditLine>(line)!.Outcome)
                    .SequenceEqual(new[]{OrderAudit.Applied, OrderAudit.Meta}), "Synthetic order ledger did not match its fixture.");
        }

        private static void LostPackedJournal(string status, bool empty)
        {
            using var sample = new Sample();
            EvidencePair(sample);
            if (status != "Running") sample.Recorder.FinalizeRun(status, "synthetic");
            ValidateResume(sample.Dir, sample.First);
            foreach (var row in sample.Rows()) File.Delete(sample.At(row.RelativePath));
            if (empty) File.WriteAllBytes(sample.At(Index), []);
            else
            {
                File.Delete(sample.At(Index));
                Directory.Delete(sample.At("action_views"));
            }
            byte[] actions = File.ReadAllBytes(sample.At(Actions));
            byte[] manifest = File.ReadAllBytes(sample.At(Manifest));
            if (status != "Running") Refuse<InvalidDataException>(() => ValidateResume(sample.Dir, sample.First));
            sample.RejectRestore();
            Check(manifest.SequenceEqual(File.ReadAllBytes(sample.At(Manifest))) &&
                actions.SequenceEqual(File.ReadAllBytes(sample.At(Actions))) &&
                !File.Exists(sample.At(Pending)) && !File.Exists(sample.At("provider_changes.jsonl")) &&
                Directory.Exists(sample.At("action_views")) == empty &&
                (empty ? new FileInfo(sample.At(Index)).Length == 0 : !File.Exists(sample.At(Index))),
                "A failed recovery wrote to the old recording.");
        }

        private static void IntactPackedJournal()
        {
            using var sample = new Sample();
            EvidencePair(sample);
            sample.Recorder.FinalizeRun("PausedForPlayerInput", "synthetic");
            var before = File.ReadAllBytes(sample.At(Index));
            ValidateResume(sample.Dir, sample.First);
            var copy = sample.Restore();
            Put(copy, Page(12), "another");
            var rows = sample.Rows();
            Check(rows.Length == 3 && rows[2].Seq == 3 && rows[2].Deduplicated &&
                rows[2].RelativePath == rows[1].RelativePath && rows[2].StoredSha256 == rows[1].StoredSha256 &&
                before.SequenceEqual(File.ReadAllBytes(sample.At(Index)).Take(before.Length)),
                "Recovery changed an intact journal or its stored identity.");
        }

        private static void PlainOrderWithoutViews()
        {
            using var sample = new Sample(false);
            LogOrder(sample, "applied");
            sample.Recorder.FinalizeRun("PausedForPlayerInput", "synthetic");
            ValidateResume(sample.Dir, sample.First);
            var copy = sample.Restore();
            Check(!copy.PackedActionViews && copy._actionViewSeq == 0 && !File.Exists(sample.At(Index)),
                "The packed guard changed a plain archive.");
        }

        private static void AllowedEmptyJournal(string kind)
        {
            using var sample = new Sample();
            LogOrder(sample, kind);
            sample.Recorder.FinalizeRun("PausedProviderOutage", "synthetic");
            if (kind == "ready") File.WriteAllBytes(sample.At(Index), []);
            ValidateResume(sample.Dir, sample.First);
            var copy = sample.Restore();
            Check(copy.PackedActionViews && copy._actionViewSeq == 0, "Recovery invented an action page.");
            Put(copy, Page());
            Check(sample.Rows() is [{ Seq: 1, Deduplicated: false }] && File.Exists(sample.At(FirstPath + ".gz")),
                "A legal first write lost its storage mode.");
        }

        private static void BadEarlierOrder(bool duplicate)
        {
            using var sample = new Sample();
            LogOrder(sample, "ready");
            string path = sample.At(Actions);
            string last = File.ReadAllText(path);
            string damaged = duplicate ? """{"Outcome":"Applied","Outcome":"TurnControl"}""" : "{";
            File.WriteAllText(path, damaged + "\n" + last);
            sample.RejectRestore();
            Check(File.ReadAllText(path) == damaged + "\n" + last, "Invalid input was rewritten.");
        }
    }
}
