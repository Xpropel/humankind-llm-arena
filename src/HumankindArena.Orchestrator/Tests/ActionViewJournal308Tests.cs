using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public sealed partial class MatchTelemetryRecorder
{
    // A nested fixture exercises the production append path without a mutable fault hook.
    internal static class ActionViewJournal308Tests
    {
        private const string Index = "action_view_index.jsonl";
        private const string Pending = "action_view_index.pending";
        private const string Stage = "pre_action";

        private static void Check(bool passed, string message)
        {
            if (!passed) throw new InvalidOperationException(message);
        }

        private static void Refuse<T>(Action action) where T : Exception
        {
            try { action(); }
            catch (Exception error) when (error is T) { return; }
            throw new InvalidOperationException("Expected " + typeof(T).Name);
        }

        private static EmpireCompleteHumanView Page(int seat, int frame) => new()
        {
            Meta = new() { GameId = "test", LoadId = "active", Turn = 1, EmpireIndex = seat, SandboxFrame = frame }
        };

        private static void Put(MatchTelemetryRecorder recorder, EmpireCompleteHumanView page, string id) =>
            recorder.RecordActionView(1, page.Meta.EmpireIndex, "view_panel", "test", Stage, page, id);

        private sealed class Sample : IDisposable
        {
            private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("view-journal-");
            internal readonly ArenaMatchConfig Config;
            internal readonly MatchTelemetryRecorder Recorder;
            internal readonly GameOverviewDto First = new() { GameId = "test", LoadId = "active", Turn = 1,
                SandboxFrame = 11, IsInGame = true, EndGameStatus = "NotEnded" };
            internal readonly GameOverviewDto Next = new() { GameId = "test", LoadId = "active", Turn = 2,
                SandboxFrame = 21, IsInGame = true, EndGameStatus = "NotEnded", Session = new() { PreparationId = "prep" } };
            internal Sample()
            {
                Config = new() { RunsOutputDirectory = _temp.FullName };
                Recorder = new(Config);
                Recorder.UpdateGameMetadata(First);
            }
            internal string Dir => Recorder.RunDirectory;
            internal string At(string name) => Path.Combine(Dir, name);
            internal MatchTelemetryRecorder Restore() => new(Config, "", Dir);
            internal void Pause() => Recorder.PauseAtBoundary(new("prep", 1, "hash"), Next, 1,
                new Dictionary<int, List<string>>(), new Dictionary<int, IncomingDemandProjector> { { 0, new() } });
            public void Dispose() => _temp.Delete(true);
        }

        internal static void Register(Action<string, Action> run)
        {
            run("R308 action view journal keeps legacy bytes and appends contiguous references", Legacy);
            run("R308 action view journal serializes parallel seats and deduplicates per seat", Concurrent);
            run("R308 action view journal refuses another writer during a real append", Contention);
            run("R308 action view journal refuses a stale recorder after an index-only append", Stale);
            run("R308 action view journal keeps a late pending marker and the unclaimed pause", Boundary);
            foreach (string kind in new[] { "file", "directory", "alias", "missing original", "foreign marker" })
                run("R308 action view journal refuses collision without skipping " + kind, () => Collision(kind));
            foreach (bool duplicate in new[] { false, true })
                foreach (string fault in new[] { "open", "partial", "short", "close" })
                    run($"R308 action view journal stops on {fault} failure, duplicate={duplicate}",
                        () => WriteFault(duplicate, fault));
        }

        private static void Legacy()
        {
            using var sample = new Sample();
            var page = Page(0, 11);
            byte[] raw = JsonSerializer.SerializeToUtf8Bytes(page, PlayerArchiveJson.Write);
            const string relative = "action_views/T0001_E0_seq0001_pre_action.json";
            Directory.CreateDirectory(sample.At("action_views"));
            File.WriteAllBytes(sample.At(relative), raw);
            byte[] first = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
            {
                Seq = 1, Turn = 1, Seat = 0, SandboxFrame = 11, Stage, Bytes = raw.Length, ActionId = "old",
                Sha256 = Convert.ToHexString(SHA256.HashData(raw)).ToLowerInvariant(),
                RelativePath = relative, Deduplicated = false
            }) + "\n");
            File.WriteAllBytes(sample.At(Index), first);
            MatchTelemetryRecorder.ValidateResume(sample.Dir, sample.First);
            var recorder = sample.Restore();
            Put(recorder, page, "alias");
            recorder.RecordActionView(1, 0, "city_queue", "test", "Post-Verify", Page(0, 12), "new",
                new("batch", 1, 1, "order", "done", ["fixture"]));
            byte[] bytes = File.ReadAllBytes(sample.At(Index));
            var rows = File.ReadLines(sample.At(Index)).Select(s => JsonSerializer.Deserialize<ActionViewIndexLine>(s)!).ToArray();
            Check(rows.Length == 3 && rows[1].Seq == 2 && rows[1].Deduplicated && rows[1].RelativePath == relative &&
                rows[2].Seq == 3 && !rows[2].Deduplicated && rows[2].BatchId == "batch" &&
                rows[2].RelativePath == "action_views/T0001_E0_seq0003_post_verify.json", "Legacy view mapping changed.");
            var suffix = rows.Skip(1).SelectMany(row => Encoding.UTF8.GetBytes(JsonSerializer.Serialize(row) + Environment.NewLine));
            Check(bytes.SequenceEqual(first.Concat(suffix)) && raw.SequenceEqual(File.ReadAllBytes(sample.At(relative))) &&
                !File.Exists(sample.At(Pending)) && sample.Restore()._actionViewSeq == 3,
                "The original page, index prefix or compact UTF-8 append format changed.");
        }

        private static void Concurrent()
        {
            using var sample = new Sample();
            var pages = Enumerable.Range(0, 8).Select(i => Page(i % 4, 11 + i / 4)).ToArray();
            Parallel.For(0, 24, i => Put(sample.Recorder, pages[i % pages.Length], "id-" + i));
            var rows = File.ReadLines(sample.At(Index)).Select(s => JsonSerializer.Deserialize<ActionViewIndexLine>(s)!).ToArray();
            Check(rows.Length == 24 && rows.Select(r => r.ActionId).Distinct().Count() == 24 &&
                rows.Select((r, i) => r.Seq == i + 1).All(x => x), "Missing or reordered view sequence.");
            var groups = rows.GroupBy(r => (r.Seat, r.SandboxFrame)).ToArray();
            Check(groups.Length == 8 && groups.All(g => g.Count() == 3 && !g.First().Deduplicated &&
                g.Skip(1).All(r => r.Deduplicated && r.RelativePath == g.First().RelativePath)) &&
                Directory.GetFiles(sample.At("action_views"), "*.json").Length == 8 && sample.Restore()._actionViewSeq == 24,
                "Parallel recording changed the seat, page digest or alias owner.");
        }

        private static void Contention()
        {
            using var sample = new Sample();
            var other = sample.Restore();
            int opens = 0;
            Stream Acquire(string index)
            {
                opens++;
                Check(File.Exists(sample.At(Pending)), "The first writer has no marker.");
                Refuse<IOException>(() => Put(other, Page(1, 11), "rival"));
                Refuse<InvalidDataException>(() => sample.Restore());
                Check(File.Exists(sample.At(Pending)), "A competing recorder removed the first writer's marker.");
                return new FileStream(index, FileMode.Append, FileAccess.Write, FileShare.Read);
            }
            sample.Recorder.RecordActionViewTo(1, 0, "view_panel", "test", Stage, Page(0, 11), "first", null, Acquire);
            Refuse<InvalidOperationException>(() => Put(other, Page(1, 11), "retry"));
            Put(sample.Recorder, Page(1, 11), "next");
            Check(opens == 1 && !File.Exists(sample.At(Pending)) && sample.Restore()._actionViewSeq == 2,
                "A second writer disrupted the active recorder.");
        }

        private static void Stale()
        {
            using var sample = new Sample();
            var page = Page(0, 11);
            Put(sample.Recorder, page, "first");
            var stale = sample.Restore();
            Put(sample.Recorder, page, "alias");
            byte[] bytes = File.ReadAllBytes(sample.At(Index));
            Refuse<IOException>(() => Put(stale, page, "duplicate sequence"));
            Check(bytes.SequenceEqual(File.ReadAllBytes(sample.At(Index))) && !File.Exists(sample.At(Pending)) &&
                stale._actionViewSeq == 1, "A stale recorder appended an alias or blocked its peer.");
            Put(sample.Recorder, Page(1, 12), "next");
            Check(sample.Restore()._actionViewSeq == 3, "The current recorder lost its place.");
        }

        private static void Collision(string kind)
        {
            using var sample = new Sample();
            var page = Page(0, 11);
            var recorder = sample.Recorder;
            Put(recorder, page, "old");
            byte[] bytes = File.ReadAllBytes(sample.At(Index));
            string file = sample.At("action_views/T0001_E0_seq0002_pre_action.json");
            var next = kind is "alias" or "missing original" ? page : Page(0, 12);
            byte[] raw = JsonSerializer.SerializeToUtf8Bytes(next, PlayerArchiveJson.Write);
            if (kind == "directory") Directory.CreateDirectory(file);
            else if (kind == "missing original") File.Delete(Directory.GetFiles(sample.At("action_views")).Single());
            else if (kind == "foreign marker") File.WriteAllText(sample.At(Pending), "retained");
            else File.WriteAllBytes(file, raw);
            Refuse<IOException>(() => Put(recorder, next, "collision"));
            Refuse<InvalidOperationException>(() => Put(recorder, Page(1, 12), "other"));
            Refuse<InvalidDataException>(() => sample.Restore());
            Check(File.Exists(sample.At(Pending)) && bytes.SequenceEqual(File.ReadAllBytes(sample.At(Index))) &&
                recorder._actionViewSeq == 1 && !File.Exists(sample.At("action_views/T0001_E0_seq0003_pre_action.json")),
                "A collision was silently renumbered.");
            if (kind == "foreign marker") Check(File.ReadAllText(sample.At(Pending)) == "retained", "Marker replaced.");
            if (kind is "file" or "alias") Check(raw.SequenceEqual(File.ReadAllBytes(file)), "Existing page overwritten.");
            if (kind == "directory") Check(Directory.Exists(file), "Existing directory removed.");
        }

        // Complete the real file close before throwing. In the alias case the
        // index and every referenced page are then independently well formed.
        private sealed class FaultStream(string path, string fault)
            : FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read)
        {
            internal int Writes;
            public override void Write(byte[] buffer, int offset, int count)
            {
                Writes++;
                base.Write(buffer, offset, fault == "close" ? count : count / 2);
                if (fault == "partial") throw new IOException("Partial append.", unchecked((int)0x80070020));
            }

            protected override void Dispose(bool disposing)
            {
                base.Dispose(disposing);
                if (disposing && fault == "close") throw new IOException("Closed.", unchecked((int)0x80070020));
            }
        }

        private static void WriteFault(bool duplicate, string fault)
        {
            using var sample = new Sample();
            var recorder = sample.Recorder;
            var page = Page(0, 11);
            Put(recorder, page, "committed");
            byte[] before = File.ReadAllBytes(sample.At(Index));
            int opens = 0;
            FaultStream? stream = null;
            Stream Acquire(string path)
            {
                opens++;
                if (fault == "open") throw new IOException("Cannot open the index.");
                return stream = new FaultStream(path, fault);
            }
            Refuse<IOException>(() => recorder.RecordActionViewTo(1, 0, "view_panel", "test", Stage,
                duplicate ? page : Page(0, 12), "incomplete", null, Acquire));
            byte[] after = File.ReadAllBytes(sample.At(Index));
            Check(opens == 1 && (fault == "open" ? stream == null : stream?.Writes == 1) &&
                after.Take(before.Length).SequenceEqual(before) && File.Exists(sample.At(Pending)) &&
                recorder._actionViewSeq == 1 && recorder._actionViewRefsByActionStage.Count == 1 &&
                recorder._occupiedActionViewPaths.Count == 1 && recorder._actionViewPathsByHash.Count == 1 &&
                Directory.GetFiles(sample.At("action_views"), "*.json").Length == (duplicate ? 1 : 2),
                "An uncertain append was retried, rolled back or published.");
            if (fault == "close")
            {
                var row = JsonSerializer.Deserialize<ActionViewIndexLine>(File.ReadLines(sample.At(Index)).Skip(1).Single());
                Check(row is { Seq: 2 } && row.Deduplicated == duplicate &&
                    after.SequenceEqual(before.Concat(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(row) + Environment.NewLine))),
                    "The simulated close did not leave exactly one complete line.");
            }
            else Check(fault == "open" ? after.Length == before.Length : after.Length > before.Length && after[^1] != '\n',
                "The write fault did not leave the expected prefix.");
            Refuse<InvalidOperationException>(() => Put(recorder, page, "alias"));
            Refuse<InvalidOperationException>(() => Put(recorder, Page(1, 12), "other"));
            Refuse<InvalidOperationException>(sample.Pause);
            Check(after.SequenceEqual(File.ReadAllBytes(sample.At(Index))) &&
                !File.Exists(TrialBoundaryPause.FileName(sample.Dir, 2)), "The recorder continued after failure.");
            // A previously issued order can still be journaled by the interrupted tool.
            recorder.RecordActionExecution(1, 1, 0,
                new() { Commands = [new() { ActionId = "issued", ActionType = "test" }] },
                new() { Results = [new() { ActionId = "issued", ActionType = "test", Succeeded = false }] });
            var receipt = JsonSerializer.Deserialize<ActionAuditLine>(File.ReadLines(sample.At("action_audit.jsonl")).Single());
            Check(receipt is { ActionId: "issued", Succeeded: false }, "An independent order receipt was lost.");
            recorder.FinalizeRun("Paused", "synthetic");
            string manifest = sample.At("match_manifest.json");
            byte[] saved = File.ReadAllBytes(manifest);
            Check(JsonSerializer.Deserialize<MatchManifestRecord>(saved)?.Status == "Failed", "Invalid clean pause.");
            Refuse<InvalidDataException>(() => MatchTelemetryRecorder.ValidateResume(sample.Dir, sample.First));
            Refuse<InvalidDataException>(() => sample.Restore());
            Check(saved.SequenceEqual(File.ReadAllBytes(manifest)) && after.SequenceEqual(File.ReadAllBytes(sample.At(Index))),
                "Resume mutated evidence after an uncertain append.");
        }

        private static void Boundary()
        {
            using var sample = new Sample();
            var recorder = sample.Recorder;
            recorder.RecordPlayerOpening(sample.First, new Dictionary<int, EmpireCompleteHumanView>(),
                new() { BarrierEnabled = true }, sample.Config, "prep");
            Put(recorder, Page(0, 11), "first");
            recorder.RecordTurnMetrics(1, 1, sample.First, 0, 0, 0, sample.First, sample.Next);
            foreach (string name in new[] { "scenario_reference.json", "llm_calls.jsonl", "tool_calls.jsonl", "action_audit.jsonl" })
                File.WriteAllText(sample.At(name), "");
            sample.Pause();
            recorder.FinalizeRun("Paused", "synthetic");
            byte[] saved = File.ReadAllBytes(sample.At("match_manifest.json"));
            var manifest = JsonSerializer.Deserialize<MatchManifestRecord>(saved)!;
            TrialBoundaryPause Read() => TrialBoundaryPause.Read(sample.Dir, manifest, "prep", 1, sample.Next, [0]);
            var pause = Read();
            int probes = 0;
            Task CheckControl(CancellationToken cancellation)
            {
                probes++;
                File.WriteAllText(sample.At(Pending), "occupied");
                return Task.CompletedTask;
            }
            Refuse<InvalidDataException>(() => ContinueBoundaryAsync(sample.Config, sample.Dir, pause,
                CheckControl, CancellationToken.None,
                _ => new RecordingSpace.Capacity(60 * RecordingSpace.GiB, 120 * RecordingSpace.GiB)).GetAwaiter().GetResult());
            Refuse<InvalidDataException>(() => Read());
            Refuse<InvalidDataException>(() => pause.Claim(sample.Dir));
            Check(probes == 1 && !File.Exists(TrialBoundaryPause.FileName(sample.Dir, 2) + ".claimed") &&
                File.ReadAllText(sample.At(Pending)) == "occupied" &&
                saved.SequenceEqual(File.ReadAllBytes(sample.At("match_manifest.json"))),
                "A late marker consumed the boundary or changed the archive.");
        }
    }
}
