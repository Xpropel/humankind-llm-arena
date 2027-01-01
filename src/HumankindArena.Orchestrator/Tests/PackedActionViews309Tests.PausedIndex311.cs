using System.Text.Json;
using System.Text.Json.Nodes;

namespace HumankindArena.Orchestrator;

public sealed partial class MatchTelemetryRecorder
{
    internal static partial class PackedActionViews309Tests
    {
        private const string Reference311 = "scenario_reference.json";
        private const string Version311 = "SameTurnIndexSchema";
        private const string Count311 = "SameTurnIndexRows";
        private const string Seal311 = "SameTurnIndexSha256";

        private static void RegisterPausedIndex311(Action<string, Action> run)
        {
            foreach (string status in new[] { "PausedForPlayerInput", "PausedProviderOutage" })
                foreach (string test in new[] { "intact", "empty", "legacy", "lost alias", "lost owner", "equal length" })
                    run($"R311 interrupted index {status} {test}", () => PausedIndex311(status, test));

            foreach (string fault in new[] { "missing seal", "null seal", "seal alias", "duplicate seal",
                         "missing count", "count type", "count changed", "missing schema", "unknown schema",
                         "missing all", "legacy downgrade", "stripped reference", "reference alias", "reference version",
                         "reference changed", "different pause", "running", "turn", "end time", "invalid time", "other run" })
                run("R311 interrupted index rejects " + fault, () => InvalidCheckpoint311(fault));
            run("R311 interrupted index compares the restored row count", RestoredCount311);
            run("R311 interrupted index keeps legacy empty evidence checks", LostLegacy311);
            run("R311 interrupted index leaves ordinary recording bytes unchanged", PlainReference311);
            run("R311 interrupted index refuses damage before final publication", LostBeforePause311);
            run("R311 marked handoff retains the original between-turn proof", Boundary311);
        }

        private static void WriteReference311(Sample s)
        {
            var body = new { GameId = "sample", LoadId = "active", Extra = new { Future = 12 } };
            string text = s.Recorder.ScenarioReferenceJson(body);
            var parsed = JsonNode.Parse(text)!.AsObject();
            Check(parsed[Version311]!.GetValue<int>() == 1 && parsed.Remove(Version311) &&
                parsed.ToJsonString() == JsonSerializer.Serialize(body), "The handoff changed unrelated fields.");
            File.WriteAllText(s.At(Reference311), text);
        }

        private static void ClearFields311(JsonObject header)
        {
            header.Remove(Version311);
            header.Remove(Count311);
            header.Remove(Seal311);
        }

        private static void Refused311(Sample s)
        {
            byte[] manifest = File.ReadAllBytes(s.At(Manifest));
            byte[] reference = File.ReadAllBytes(s.At(Reference311));
            byte[]? index = File.Exists(s.At(Index)) ? File.ReadAllBytes(s.At(Index)) : null;
            Refuse<InvalidDataException>(() => ValidateResume(s.Dir, s.First));
            s.RejectRestore();
            Check(File.ReadAllBytes(s.At(Manifest)).SequenceEqual(manifest) &&
                File.ReadAllBytes(s.At(Reference311)).SequenceEqual(reference) &&
                (index == null ? !File.Exists(s.At(Index)) : File.ReadAllBytes(s.At(Index)).SequenceEqual(index)) &&
                !File.Exists(s.At(Pending)), "A failed recovery modified its inputs.");
        }

        private static void PausedIndex311(string status, string test)
        {
            using var s = new Sample();
            if (test != "legacy") WriteReference311(s);
            byte[] reference = File.ReadAllBytes(s.At(Reference311));
            if (test != "empty")
            {
                EvidencePair(s);
                if (test != "lost owner") Put(s.Recorder, Page(12), "last1", "post_accept");
            }
            s.Recorder.FinalizeRun(status, "synthetic");
            var header = s.Header();
            int rows = test == "empty" ? 0 : test == "lost owner" ? 2 : 3;
            Check(header[Version311]!.GetValue<int>() == 1 && header[Count311]!.GetValue<long>() == rows &&
                IsHex64(header[Seal311]!.GetValue<string>()), "No complete interrupted-turn checkpoint.");
            if (test == "legacy")
            {
                // The old handoff has no anchor and the old manifest has no checkpoint.
                ClearFields311(header);
                File.WriteAllText(s.At(Manifest), header.ToJsonString());
            }
            ValidateResume(s.Dir, s.First);
            if (test == "empty")
            {
                Check(!File.Exists(s.At(Index)), "An empty pause manufactured an index.");
                File.WriteAllBytes(s.At(Index), []);
            }
            else if (test is "lost alias" or "lost owner")
            {
                var tail = s.Rows()[^1];
                Check(tail.Deduplicated == (test == "lost alias"), "Unexpected ownership in the synthetic tail.");
                string[] lines = File.ReadAllLines(s.At(Index));
                File.WriteAllLines(s.At(Index), lines[..^1]);
                if (!tail.Deduplicated) File.Delete(s.At(tail.RelativePath));
                Check(s.Rows().Length > 0 && s.Rows().All(x => File.Exists(s.At(x.RelativePath))),
                    "The prefix must still be self-contained.");
                Refused311(s);
                return;
            }
            else if (test == "equal length")
            {
                string original = File.ReadAllText(s.At(Index));
                string changed = original.Replace("\"ActionId\":\"last1\"", "\"ActionId\":\"last2\"");
                Check(changed != original && changed.Length == original.Length, "Expected one equal-length edit.");
                File.WriteAllText(s.At(Index), changed);
                Refused311(s);
                return;
            }

            var resumed = s.Restore();
            var running = s.Header();
            Check(resumed._actionViewSeq == rows && running["Status"]!.GetValue<string>() == "Running" &&
                !running.ContainsKey(Count311) && !running.ContainsKey(Seal311),
                "Recovery retained a stale checkpoint or reset the row count.");
            Put(resumed, Page(12), "last2");
            Check(s.Rows()[^1].Seq == rows + 1 && s.Rows()[^1].Deduplicated == (rows != 0),
                "The resumed recorder lost page ownership.");
            resumed.FinalizeRun("PausedForPlayerInput", "synthetic");
            Check(File.ReadAllBytes(s.At(Reference311)).SequenceEqual(reference) &&
                s.Header()[Count311]!.GetValue<long>() == rows + 1 && s.Header()[Version311]!.GetValue<int>() == 1,
                "A later pause rewrote the handoff or lost its updated count.");
            ValidateResume(s.Dir, s.First);
            Check(s.Restore()._actionViewSeq == rows + 1, "The next pause could not be restored.");
        }

        private static void InvalidCheckpoint311(string fault)
        {
            using var s = new Sample();
            WriteReference311(s);
            // An empty index has no suffix or physical file to expose a downgrade.
            if (fault != "legacy downgrade") EvidencePair(s);
            s.Recorder.FinalizeRun("PausedForPlayerInput", "synthetic");
            var h = s.Header();
            var r = JsonNode.Parse(File.ReadAllText(s.At(Reference311)))!.AsObject();
            switch (fault)
            {
                case "missing seal": h.Remove(Seal311); break;
                case "null seal": h[Seal311] = null; break;
                case "seal alias": h["sameTurnIndexSha256"] = h[Seal311]!.DeepClone(); break;
                case "duplicate seal": break;
                case "missing count": h.Remove(Count311); break;
                case "count type": h[Count311] = "2"; break;
                case "count changed": h[Count311] = 3; break;
                case "missing schema": h.Remove(Version311); break;
                case "unknown schema": h[Version311] = 2; break;
                case "missing all": ClearFields311(h); break;
                case "legacy downgrade":
                    ClearFields311(h);
                    h.Remove(EncodingKey);
                    h["RedactedConfig"]!.AsObject().Remove("CompactActionViews");
                    break;
                case "stripped reference": r.Remove(Version311); break;
                case "reference alias": r["sameTurnIndexSchema"] = 1; break;
                case "reference version": r[Version311] = "1"; break;
                case "reference changed": r["Extra"]!.AsObject()["Future"] = 13; break;
                case "different pause": h["Status"] = "PausedProviderOutage"; break;
                case "running": h["Status"] = "Running"; break;
                case "turn": h["LastRecordedTurn"] = 0; break;
                case "end time": h["EndedAtUtc"] = DateTimeOffset.UnixEpoch; break;
                case "invalid time": h["EndedAtUtc"] = "unavailable"; break;
                case "other run": h["RunId"] = "other"; break;
                default: throw new InvalidOperationException("Unknown case.");
            }
            string text = h.ToJsonString();
            if (fault == "duplicate seal") text = text.Insert(1, "\"" + Seal311 + "\":" + h[Seal311]!.ToJsonString() + ",");
            File.WriteAllText(s.At(Manifest), text);
            File.WriteAllText(s.At(Reference311), r.ToJsonString());
            Refused311(s);
        }

        private static void RestoredCount311()
        {
            using var s = new Sample();
            WriteReference311(s);
            EvidencePair(s);
            s.Recorder.FinalizeRun("PausedProviderOutage", "synthetic");
            var saved = ReadRecorderManifest(s.At(Manifest));
            saved.SameTurnIndexRows = 3;
            saved.SameTurnIndexSha256 = SameTurnIndexDigest(s.Dir, saved);
            File.WriteAllText(s.At(Manifest), JsonSerializer.Serialize(saved));
            s.RejectRestore();
        }

        private static void LostLegacy311()
        {
            using var s = new Sample();
            EvidencePair(s);
            s.Recorder.FinalizeRun("PausedProviderOutage", "synthetic");
            var h = s.Header();
            ClearFields311(h);
            File.WriteAllText(s.At(Manifest), h.ToJsonString());
            foreach (var row in s.Rows()) File.Delete(s.At(row.RelativePath));
            File.Delete(s.At(Index));
            Refused311(s);
        }

        private static void PlainReference311()
        {
            using var s = new Sample(false);
            var data = new { GameId = "sample", LoadId = "active", Extra = 5 };
            string body = s.Recorder.ScenarioReferenceJson(data);
            Check(body == JsonSerializer.Serialize(data), "Plain handoff bytes changed.");
            File.WriteAllText(s.At(Reference311), body);
            Put(s.Recorder, Page());
            s.Recorder.FinalizeRun("PausedForPlayerInput", "synthetic");
            var h = s.Header();
            Check(!h.ContainsKey(Version311) && !h.ContainsKey(Count311) && !h.ContainsKey(Seal311) &&
                s.Restore()._actionViewSeq == 1, "The packed rule changed an ordinary pause.");
        }

        private static void LostBeforePause311()
        {
            using var s = new Sample();
            WriteReference311(s);
            EvidencePair(s);
            Put(s.Recorder, Page(12), "tail");
            byte[] manifest = File.ReadAllBytes(s.At(Manifest));
            File.WriteAllLines(s.At(Index), File.ReadAllLines(s.At(Index))[..^1]);
            Refuse<InvalidDataException>(() => s.Recorder.FinalizeRun("PausedForPlayerInput", "synthetic"));
            Check(File.ReadAllBytes(s.At(Manifest)).SequenceEqual(manifest), "A shortened index was sealed as current.");
        }

        private static void Boundary311()
        {
            using var s = new Sample();
            WriteReference311(s);
            byte[] reference = File.ReadAllBytes(s.At(Reference311));
            var recorder = s.Recorder;
            recorder.RecordPlayerOpening(s.First, new Dictionary<int, HumankindArena.Contracts.EmpireCompleteHumanView>(),
                new() { BarrierEnabled = true }, s.Config, "prep");
            Put(recorder, Page());
            Put(recorder, Page(), "alias");
            recorder.RecordTurnMetrics(1, 1, s.First, 0, 0, 0, s.First, s.Next);
            foreach (string file in new[] { "llm_calls.jsonl", "tool_calls.jsonl", "action_audit.jsonl" })
                File.WriteAllText(s.At(file), "");
            recorder.PauseAtBoundary(new("prep", 1, "hash"), s.Next, 1, new Dictionary<int, List<string>>(),
                new Dictionary<int, HumankindArena.Orchestrator.Tools.IncomingDemandProjector> { { 0, new() } });
            recorder.FinalizeRun("Paused", "synthetic");
            var saved = ReadRecorderManifest(s.At(Manifest));
            Check(saved.SameTurnIndexRows == null && saved.SameTurnIndexSha256 == null &&
                IsHex64(saved.BoundaryRecoverySha256), "A turn boundary received an interrupted-turn proof.");
            var stop = TrialBoundaryPause.Read(s.Dir, saved, "prep", 1, s.Next, [0]);
            var resumed = ContinueBoundaryAsync(s.Config, s.Dir, stop, _ => Task.CompletedTask,
                CancellationToken.None, _ => new RecordingSpace.Capacity(60 * RecordingSpace.GiB, 120 * RecordingSpace.GiB))
                .GetAwaiter().GetResult();
            Check(resumed._actionViewSeq == 2 && File.ReadAllBytes(s.At(Reference311)).SequenceEqual(reference),
                "The original boundary reference or alias count changed.");
        }
    }
}
