using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.Recording;

namespace HumankindArena.Orchestrator;

public sealed partial class MatchTelemetryRecorder
{
    internal static partial class PackedActionViews309Tests
    {
        private const string Index = "action_view_index.jsonl";
        private const string Manifest = "match_manifest.json";
        private const string EncodingKey = "ActionViewEncoding";
        private const string Pending = "action_view_index.pending";
        private const string FirstPath = "action_views/T0001_E0_seq0001_pre_action.json";
        private static string Hash(byte[] raw) => Convert.ToHexString(SHA256.HashData(raw)).ToLowerInvariant();
        private static byte[] Raw(EmpireCompleteHumanView view) => JsonSerializer.SerializeToUtf8Bytes(view, PlayerArchiveJson.Write);
        private static void Check(bool ok, string error)
        {
            if (!ok) throw new InvalidOperationException(error);
        }

        private static void Refuse<T>(Action action) where T : Exception
        {
            try { action(); }
            catch (Exception ex) when (ex is T) { return; }
            throw new InvalidOperationException("Expected " + typeof(T).Name);
        }

        private static EmpireCompleteHumanView Page(int frame = 11, int seat = 0) => new()
        {
            Meta = new() { GameId = "sample", LoadId = "active", EmpireIndex = seat, Turn = 1,
                SandboxFrame = frame, ObservationSequence = frame }
        };

        private static void Put(MatchTelemetryRecorder recorder, EmpireCompleteHumanView view,
            string id = "action", string stage = "pre_action") =>
            recorder.RecordActionView(1, view.Meta.EmpireIndex, "city_admin", "found_outpost", stage, view, id);

        private sealed class Sample : IDisposable
        {
            private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("page-storage-");
            internal readonly ArenaMatchConfig Config;
            internal readonly MatchTelemetryRecorder Recorder;
            internal readonly GameOverviewDto First = new() { IsInGame = true, GameId = "sample", LoadId = "active",
                Turn = 1, SandboxFrame = 11, EndGameStatus = "NotEnded" };
            internal readonly GameOverviewDto Next = new() { IsInGame = true, GameId = "sample", LoadId = "active",
                Turn = 2, SandboxFrame = 21, EndGameStatus = "NotEnded", Session = new() { PreparationId = "prep" } };
            internal Sample(bool packed = true, bool start = true, bool? optIn = null)
            {
                Config = new() { RunsOutputDirectory = _temp.FullName, CompactActionViews = optIn ?? packed };
                Recorder = new(Config);
                if (packed)
                {
                    Recorder.EnablePackedActionViews();
                    File.WriteAllText(At("scenario_reference.json"), """{"GameId":"sample","LoadId":"active"}""");
                }
                if (start) Recorder.UpdateGameMetadata(First);
            }
            internal string Dir => Recorder.RunDirectory;
            internal string At(string relative) => Path.Combine(Dir, relative);
            internal MatchTelemetryRecorder Restore() => new(Config, "", Dir);
            internal JsonObject Header() => JsonNode.Parse(File.ReadAllText(At(Manifest)))!.AsObject();
            internal ActionViewIndexLine[] Rows() => File.ReadLines(At(Index))
                .Select(line => JsonSerializer.Deserialize<ActionViewIndexLine>(line)!).ToArray();
            internal void RejectRestore()
            {
                byte[] original = File.ReadAllBytes(At(Manifest));
                Refuse<InvalidDataException>(() => Restore());
                Check(original.SequenceEqual(File.ReadAllBytes(At(Manifest))), "A refused resume published a new manifest.");
            }
            public void Dispose() => _temp.Delete(true);
        }

        internal static void Register(Action<string, Action> run)
        {
            RegisterEmptyPackedJournal(run);
            RegisterRestoreAliases314(run);
            run("R309 action pages preserve plain bytes and legacy null mode", Legacy);
            run("R309 action pages select storage once before opening and inherit empty journals", Mode);
            run("R309 action pages ignore the option on ordinary recordings and never convert a resume", Ordinary);
            run("R309 action pages bind original and stored bytes across restart", Packed);
            run("R309 action pages serialize parallel seat aliases", ParallelAliases);
            run("R309 action pages reject a changed encoding before issuing an alias", ChangedMode);
            run("R309 action pages refuse a foreign load before publishing a page", ForeignLoad);
            run("R309 action pages retain original deferred settlement anchors and gzip opening", Settlement);
            run("R309 action pages retain the pending fence after a complete line fails to close", FailedClose);
            foreach (string fault in new[] { "version", "case", "number", "duplicate", "alias", "missing request",
                "false request", "null request", "request type", "request alias", "missing reference", "empty outage" })
                run("R309 action pages reject manifest " + fault, () => BadManifest(fault));
            foreach (string fault in new[] { "missing mode", "plain mode changed", "mixed", "plain stored null",
                "stored bytes", "stored hash", "missing length", "missing hash", "duplicate storage", "duplicate seat",
                "seat", "frame", "turn", "path", "alias owner", "second owner", "raw bytes", "raw hash", "physical",
                "different load", "trailing data", "opening path" })
                run("R309 action pages reject restored " + fault, () => BadIndex(fault));
            foreach (bool resume in new[] { false, true })
                foreach (string fault in new[] { "same length", "missing", "sibling", "next slot" })
                    run($"R309 action pages refuse stale alias {fault}, resumed={resume}", () => BadAlias(resume, fault));
            foreach (bool packed in new[] { false, true })
                foreach (string suffix in new[] { ".json", ".json.gz" })
                    run($"R309 action pages reject orphan {suffix} without index, packed={packed}", () => Orphan(packed, suffix));
            foreach (string fault in new[] { "none", "late plain", "late packed", "same length", "missing seal",
                "empty mode removed", "empty success", "empty lost pair", "empty lost selection", "late index",
                "late physical", "legacy success", "late journal 0", "late journal 1", "late journal 2",
                "late journal 3", "late journal 4", "late journal 5" })
                run("R309 action pages bind the completed boundary " + fault, () => Boundary(fault));
        }

        private static void Legacy()
        {
            using var sample = new Sample(false);
            var view = Page();
            Put(sample.Recorder, view);
            byte[] first = File.ReadAllBytes(sample.At(Index));
            var header = sample.Header();
            Check(!header.ContainsKey(EncodingKey), "Fresh plain run added an encoding key.");
            header[EncodingKey] = null;
            File.WriteAllText(sample.At(Manifest), header.ToJsonString());
            var resumed = sample.Restore();
            Put(resumed, view, "alias");
            Check(first.SequenceEqual(File.ReadAllBytes(sample.At(Index)).Take(first.Length)) &&
                Raw(view).SequenceEqual(File.ReadAllBytes(sample.At(FirstPath))), "Legacy page bytes changed.");
            foreach (string line in File.ReadLines(sample.At(Index)))
            {
                var row = JsonNode.Parse(line)!.AsObject();
                Check(!row.ContainsKey("StoredBytes") && !row.ContainsKey("StoredSha256") &&
                    row["RelativePath"]!.GetValue<string>() == FirstPath, "Plain metadata leaked a storage field.");
            }
            Check(!sample.Header().ContainsKey(EncodingKey) && sample.Restore()._actionViewSeq == 2, "Plain mode changed.");
        }

        private static void Mode()
        {
            using var packed = new Sample(true, false);
            Check(packed.Header()[EncodingKey]!.GetValue<string>() == "gzip1" && !File.Exists(packed.At(Pending)),
                "The packed choice was not published before opening.");
            Refuse<InvalidOperationException>(packed.Recorder.EnablePackedActionViews);
            Refuse<InvalidDataException>(() => packed.Restore());
            packed.Recorder.UpdateGameMetadata(packed.First);
            var resumed = packed.Restore();
            Refuse<InvalidOperationException>(resumed.EnablePackedActionViews);
            Put(resumed, Page());
            Check(File.Exists(packed.At(FirstPath + ".gz")), "An empty packed recording resumed as plain.");
            using var plain = new Sample(false, false);
            Refuse<InvalidOperationException>(plain.Recorder.EnablePackedActionViews);
            Refuse<InvalidOperationException>(plain.Restore().EnablePackedActionViews);
            plain.Recorder.UpdateGameMetadata(plain.First);
            Refuse<InvalidOperationException>(plain.Recorder.EnablePackedActionViews);
            using var started = new Sample(false, false);
            Put(started.Recorder, Page());
            Refuse<InvalidOperationException>(started.Recorder.EnablePackedActionViews);
            Check(!started.Header().ContainsKey(EncodingKey), "A late choice changed the manifest.");
        }

        private static void Ordinary()
        {
            using var sample = new Sample(false, true, true);
            Check(!sample.Restore().PackedActionViews, "A non-trial setting enabled compression.");
            var header = sample.Header();
            header[EncodingKey] = "gzip1";
            File.WriteAllText(sample.At(Manifest), header.ToJsonString());
            sample.RejectRestore();
            using var old = new Sample(false);
            old.Config.CompactActionViews = true;
            var resumed = old.Restore();
            Put(resumed, Page());
            Check(!resumed.PackedActionViews && File.Exists(old.At(FirstPath)), "Resume changed a plain recording.");
        }

        private static void Packed()
        {
            using var sample = new Sample();
            var view = Page();
            byte[] raw = Raw(view);
            Put(sample.Recorder, view);
            Put(sample.Recorder, view, "second", "post_verify");
            var resumed = sample.Restore();
            Put(resumed, view, "third");
            Put(resumed, Page(12), "fourth");
            var rows = sample.Rows();
            string path = sample.At(FirstPath + ".gz");
            byte[] packed = File.ReadAllBytes(path);
            Check(rows.Length == 4 && !rows[0].Deduplicated && rows[1].Deduplicated && rows[2].Deduplicated &&
                !rows[3].Deduplicated && rows[3].RelativePath == "action_views/T0001_E0_seq0004_pre_action.json.gz",
                "Restart changed page ownership or skipped a sequence.");
            Check(rows.Take(3).All(row => row.RelativePath == FirstPath + ".gz" &&
                row.Bytes == raw.Length && row.Sha256 == Hash(raw) &&
                row.StoredBytes == packed.Length && row.StoredSha256 == Hash(packed)), "Alias hashes differ.");
            using var input = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
            using var output = new MemoryStream();
            input.CopyTo(output);
            Check(output.ToArray().SequenceEqual(raw) && !File.Exists(sample.At(FirstPath)) &&
                sample.Restore()._actionViewSeq == 4, "Gzip round trip lost original bytes.");
        }

        private static void ParallelAliases()
        {
            using var sample = new Sample();
            var pages = Enumerable.Range(0, 4).Select(seat => Page(11, seat)).ToArray();
            Parallel.For(0, 12, i => Put(sample.Recorder, pages[i % 4], "case-" + i));
            var rows = sample.Rows();
            Check(rows.Length == 12 && rows.Select((row, i) => row.Seq == i + 1).All(x => x) &&
                rows.GroupBy(row => row.Seat).Count(group => group.Count() == 3 && !group.First().Deduplicated &&
                    group.Skip(1).All(row => row.Deduplicated && row.RelativePath == group.First().RelativePath &&
                        row.StoredSha256 == group.First().StoredSha256)) == 4 &&
                sample.Restore()._occupiedActionViewPaths.Count == 4, "Concurrent pages crossed seats.");
        }

        private static void ChangedMode()
        {
            using var sample = new Sample();
            var view = Page();
            Put(sample.Recorder, view);
            var header = sample.Header();
            header.Remove(EncodingKey);
            File.WriteAllText(sample.At(Manifest), header.ToJsonString());
            var prefix = File.ReadAllBytes(sample.At(Index));
            Refuse<IOException>(() => Put(sample.Recorder, view, "stale"));
            Check(prefix.SequenceEqual(File.ReadAllBytes(sample.At(Index))) && !File.Exists(sample.At(FirstPath)),
                "A live recorder published an alias under another storage mode.");
            sample.RejectRestore();
        }

        private static void ForeignLoad()
        {
            using var sample = new Sample();
            var page = Page();
            page.Meta.LoadId = "unrelated";
            Refuse<IOException>(() => Put(sample.Recorder, page));
            Check(!File.Exists(sample.At(Index)) && !File.Exists(sample.At(FirstPath + ".gz")) &&
                File.Exists(sample.At(Pending)), "A foreign page was published or the stop marker was lost.");
        }

        private static void Settlement()
        {
            using var sample = new Sample();
            var pre = Page();
            var post = Page(12);
            var later = Page(13);
            later.Settlements.Add(new SettlementCompleteState { SettlementGuid = 42, TileIndex = 8,
                MainTerritoryIndex = 2, Status = "BeingSettled" });
            Put(sample.Recorder, pre);
            Put(sample.Recorder, post, "action", "post_verify");
            Put(sample.Recorder, later, "look");
            var restored = sample.Restore();
            var ticket = new ActionAuditLine { ActionId = "action", Hash = new string('a', 64), OrderType = "OrderArmySettle",
                Turn = 1, EmpireIndex = 0, Outcome = OrderAudit.Pending, VerificationMessage = "[SettleTurnPending]",
                ValidationFrame = 12, Parameters = new() { ["armyGuid"] = "9", ["tileIndex"] = "8" } };
            lock (restored._fileLock) restored.OpenDeferredSettlementLocked(ticket, null);
            restored.RecordEmpireHumanView(1, 0, later);
            var records = File.ReadLines(sample.At("deferred_settlement_receipts.jsonl"))
                .Select(line => JsonSerializer.Deserialize<DeferredSettlementReceiptLine>(line)!).ToArray();
            var observed = sample.Rows().Last();
            Check(records.Length == 2 && records[0].OriginPreSha256 == Hash(Raw(pre)) &&
                records[0].OriginPostSha256 == Hash(Raw(post)) && records[0].OriginPreObsSeq == 11 &&
                records[0].OriginPostObsSeq == 12 && records[1].ObservedRelativePath == observed.RelativePath &&
                records[1].ObservedSha256 == Hash(Raw(later)) && records[1].ObservedBytes == Raw(later).Length &&
                records[1].ObservedObsSeq == 13, "A settlement receipt used the physical identity.");
            using var input = new GZipStream(File.OpenRead(sample.At("turns/turn_0001/empire_0/human_view.json.gz")),
                CompressionMode.Decompress);
            using var output = new MemoryStream();
            input.CopyTo(output);
            Check(output.ToArray().SequenceEqual(Raw(later)) && sample.Restore()._actionViewSeq == 3,
                "An opening was confused with a packed action page.");
        }

        private sealed class FailedCloseStream(string path) : FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read)
        {
            protected override void Dispose(bool disposing)
            {
                base.Dispose(disposing);
                if (disposing) throw new IOException("Synthetic index close failure.");
            }
        }

        private static void FailedClose()
        {
            using var sample = new Sample();
            var view = Page();
            Put(sample.Recorder, view);
            Refuse<IOException>(() => sample.Recorder.RecordActionViewTo(1, 0, "city_admin", "test", "pre_action",
                view, "second", null, path => new FailedCloseStream(path)));
            Refuse<InvalidOperationException>(() => Put(sample.Recorder, view));
            Check(sample.Rows() is [_, { Deduplicated: true }] && sample.Recorder._actionViewSeq == 1 &&
                File.Exists(sample.At(Pending)), "A full pending row was considered committed.");
            sample.RejectRestore();
        }

        private static void BadManifest(string fault)
        {
            using var sample = new Sample();
            var header = sample.Header();
            var config = header["RedactedConfig"]!.AsObject();
            switch (fault)
            {
                case "missing request": config.Remove("CompactActionViews"); break;
                case "false request": config["CompactActionViews"] = false; break;
                case "null request": config["CompactActionViews"] = null; break;
                case "request type": config["CompactActionViews"] = "true"; break;
                case "request alias": config["compactActionViews"] = true; break;
                case "missing reference": File.Delete(sample.At("scenario_reference.json")); break;
                case "empty outage": header["Status"] = "PausedProviderOutage"; header.Remove(EncodingKey); break;
                case "version": header[EncodingKey] = "gzip2"; break;
                case "case": header[EncodingKey] = "GZIP1"; break;
                case "number": header[EncodingKey] = 1; break;
                case "alias": header["actionViewEncoding"] = "gzip1"; break;
            }
            string text = header.ToJsonString();
            if (fault == "duplicate") text = text.Insert(1, "\"ActionViewEncoding\":\"gzip1\",");
            File.WriteAllText(sample.At(Manifest), text);
            Refuse<InvalidDataException>(() => ValidateResume(sample.Dir, sample.First));
            sample.RejectRestore();
        }

        private static void BadIndex(string fault)
        {
            bool plain = fault is "plain mode changed" or "plain stored null";
            using var sample = new Sample(!plain);
            var view = Page();
            Put(sample.Recorder, view);
            Put(sample.Recorder, view, "alias");
            var lines = File.ReadAllLines(sample.At(Index));
            int i = fault is "seat" or "frame" or "turn" or "path" or "alias owner" or "second owner" or
                "mixed" or "stored bytes" or "stored hash" ? 1 : 0;
            var row = JsonNode.Parse(lines[i])!.AsObject();
            string path = sample.At(FirstPath + ".gz");
            switch (fault)
            {
                case "missing mode":
                case "plain mode changed":
                    var header = sample.Header();
                    if (plain) header[EncodingKey] = "gzip1";
                    else header.Remove(EncodingKey);
                    File.WriteAllText(sample.At(Manifest), header.ToJsonString());
                    break;
                case "mixed":
                    row["RelativePath"] = FirstPath;
                    row.Remove("StoredBytes");
                    row.Remove("StoredSha256");
                    File.WriteAllBytes(sample.At(FirstPath), Raw(view));
                    break;
                case "plain stored null": row["StoredBytes"] = null; break;
                case "missing length": row.Remove("StoredBytes"); break;
                case "missing hash": row.Remove("StoredSha256"); break;
                case "stored bytes": row["StoredBytes"] = 1; break;
                case "stored hash": row["StoredSha256"] = new string('0', 64); break;
                case "duplicate storage": row["storedSha256"] = row["StoredSha256"]!.GetValue<string>(); break;
                case "duplicate seat": row["seat"] = 0; break;
                case "seat": row["Seat"] = 1; break;
                case "frame": row["SandboxFrame"] = 12; break;
                case "turn": row["Turn"] = 2; break;
                case "opening path":
                    sample.Recorder.RecordEmpireHumanView(1, 0, view);
                    row["RelativePath"] = "turns/turn_0001/empire_0/human_view.json.gz";
                    break;
                case "path": row["RelativePath"] = FirstPath.Replace('/', '\\') + ".gz"; break;
                case "alias owner": row["RelativePath"] = "action_views/T0001_E0_seq0002_pre_action.json.gz"; break;
                case "second owner":
                    const string extra = "action_views/T0001_E0_seq0002_pre_action.json.gz";
                    File.Copy(path, sample.At(extra));
                    row["RelativePath"] = extra;
                    row["Deduplicated"] = false;
                    break;
                case "raw bytes": row["Bytes"] = Raw(view).Length + 1; break;
                case "raw hash": row["Sha256"] = new string('0', 64); break;
                case "physical": Mutate(path); break;
                case "different load":
                    view.Meta.LoadId = "other";
                    var raw = Raw(view);
                    var encoded = ActionPageCodec.Encode(raw);
                    File.WriteAllBytes(path, encoded.Data);
                    row["Bytes"] = raw.Length;
                    row["Sha256"] = Hash(raw);
                    row["StoredBytes"] = encoded.Data.Length;
                    row["StoredSha256"] = Hash(encoded.Data);
                    break;
                case "trailing data":
                    byte[] data = [.. File.ReadAllBytes(path), 1];
                    File.WriteAllBytes(path, data);
                    row["StoredBytes"] = data.Length;
                    row["StoredSha256"] = Hash(data);
                    break;
            }
            lines[i] = row.ToJsonString();
            File.WriteAllLines(sample.At(Index), lines.Take(i + 1));
            sample.RejectRestore();
        }

        private static void Mutate(string path)
        {
            var stamp = File.GetLastWriteTimeUtc(path);
            byte[] data = File.ReadAllBytes(path);
            data[^1] ^= 1;
            File.WriteAllBytes(path, data);
            File.SetLastWriteTimeUtc(path, stamp);
        }

        private static void BadAlias(bool resume, string fault)
        {
            using var sample = new Sample();
            var view = Page();
            Put(sample.Recorder, view);
            var recorder = resume ? sample.Restore() : sample.Recorder;
            string path = sample.At(FirstPath + ".gz");
            var rows = File.ReadAllBytes(sample.At(Index));
            if (fault == "same length") Mutate(path);
            if (fault == "missing") File.Delete(path);
            if (fault == "sibling") File.WriteAllBytes(sample.At(FirstPath), Raw(view));
            if (fault == "next slot") File.WriteAllBytes(sample.At("action_views/T0001_E0_seq0002_pre_action.json"), Raw(view));
            Refuse<IOException>(() => Put(recorder, view, "alias"));
            Check(rows.SequenceEqual(File.ReadAllBytes(sample.At(Index))) && File.Exists(sample.At(Pending)),
                "An invalid alias changed the index.");
            sample.RejectRestore();
        }

        private static void Orphan(bool packed, string suffix)
        {
            using var sample = new Sample(packed);
            Directory.CreateDirectory(sample.At("action_views"));
            File.WriteAllBytes(sample.At("action_views/extra" + suffix), [1]);
            sample.RejectRestore();
        }

        private static void Boundary(string fault)
        {
            bool legacy = fault == "legacy success";
            using var sample = new Sample(!legacy);
            var recorder = sample.Recorder;
            recorder.RecordPlayerOpening(sample.First, new Dictionary<int, EmpireCompleteHumanView>(),
                new() { BarrierEnabled = true }, sample.Config, "prep");
            bool empty = fault.StartsWith("empty", StringComparison.Ordinal);
            if (!empty)
            {
                var page = Page();
                Put(recorder, page);
                Put(recorder, page, "alias");
            }
            recorder.RecordTurnMetrics(1, 1, sample.First, 0, 0, 0, sample.First, sample.Next);
            foreach (string file in new[] { "scenario_reference.json", "llm_calls.jsonl", "tool_calls.jsonl", "action_audit.jsonl" })
                File.WriteAllText(sample.At(file), file == "scenario_reference.json" ? """{"GameId":"sample","LoadId":"active"}""" : "");
            recorder.PauseAtBoundary(new("prep", 1, "hash"), sample.Next, 1, new Dictionary<int, List<string>>(),
                new Dictionary<int, IncomingDemandProjector> { { 0, new() } });
            recorder.FinalizeRun("Paused", "synthetic");
            var manifest = ReadRecorderManifest(sample.At(Manifest));
            var stop = TrialBoundaryPause.Read(sample.Dir, manifest, "prep", 1, sample.Next, [0]);
            if (legacy || fault is "missing seal" or "empty mode removed" or "empty lost pair" or "empty lost selection")
            {
                var header = sample.Header();
                if (fault != "empty mode removed") header.Remove("BoundaryRecoverySha256");
                if (!legacy && fault != "missing seal") header.Remove(EncodingKey);
                if (fault == "empty lost selection") header["RedactedConfig"]!.AsObject().Remove("CompactActionViews");
                File.WriteAllText(sample.At(Manifest), header.ToJsonString());
            }
            byte[] before = File.ReadAllBytes(sample.At(Manifest));
            Task Probe(CancellationToken token)
            {
                if (fault == "late plain") File.WriteAllBytes(sample.At("action_views/extra.json"), [1]);
                if (fault == "late packed") File.WriteAllBytes(sample.At("action_views/extra.json.gz"), [1]);
                if (fault == "same length") Mutate(sample.At(FirstPath + ".gz"));
                return Task.CompletedTask;
            }
            RecordingSpace.Capacity? Volume(string _)
            {
                if (fault == "late index")
                {
                    string text = File.ReadAllText(sample.At(Index));
                    string edit = text.Replace("\"ActionId\":\"action\"", "\"ActionId\":\"second\"");
                    Check(text != edit && text.Length == edit.Length, "Expected an equal-length index edit.");
                    File.WriteAllText(sample.At(Index), edit);
                }
                if (fault == "late physical") Mutate(sample.At(FirstPath + ".gz"));
                if (fault.StartsWith("late journal ", StringComparison.Ordinal))
                    File.AppendAllText(sample.At(stop.Journals.Keys.ElementAt(fault[^1] - '0')), " ");
                return new RecordingSpace.Capacity(60 * RecordingSpace.GiB, 120 * RecordingSpace.GiB);
            }
            MatchTelemetryRecorder Resume() => ContinueBoundaryAsync(sample.Config, sample.Dir, stop, Probe,
                CancellationToken.None, Volume).GetAwaiter().GetResult();
            string claim = TrialBoundaryPause.FileName(sample.Dir, 2) + ".claimed";
            if (legacy || fault is "none" or "empty success")
            {
                var resumed = Resume();
                Check(resumed.PackedActionViews == !legacy && resumed._actionViewSeq == (empty ? 0 : 2) &&
                    resumed.ManifestFlushCount == 1 && File.Exists(claim), "A clean boundary did not resume once.");
                Refuse<InvalidOperationException>(resumed.EnablePackedActionViews);
                Refuse<InvalidDataException>(() => Resume());
            }
            else
            {
                Refuse<InvalidDataException>(() => Resume());
                Check(!File.Exists(claim) && before.SequenceEqual(File.ReadAllBytes(sample.At(Manifest))),
                    "A failed recovery consumed the pause or replaced its manifest.");
            }
        }
    }
}
