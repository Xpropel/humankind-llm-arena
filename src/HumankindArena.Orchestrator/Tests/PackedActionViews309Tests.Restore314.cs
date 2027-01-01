using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Recording;

namespace HumankindArena.Orchestrator;

public sealed partial class MatchTelemetryRecorder
{
    internal static partial class PackedActionViews309Tests
    {
        private static void RegisterRestoreAliases314(Action<string, Action> run)
        {
            const string tag = "R314Restore ";
            run(tag + "interleaved aliases retain owner clocks and individual stage references", RestoreClocks314);
            run(tag + "an alias rehashes a byte change even when the decoded payload is identical", RestoreBytes314);
            run(tag + "the same owner cannot be borrowed by another path or page identity", RestoreIdentity314);
            run(tag + "matching aliases cannot conceal malformed non-meta data", () => RestoreBody314(false));
            run(tag + "matching aliases cannot conceal a wrong load", () => RestoreBody314(true));
            run(tag + "plain historical duplicate owners must each pass physical verification", RestorePlain314);
        }

        private static void RestoreClocks314()
        {
            using var s = new Sample();
            var a = Page();
            a.Meta.ObservationSequence = 0;
            a.Meta.SeatObservationSequence = 8;
            var b = Page(seat: 1);
            b.Meta.ObservationSequence = null;
            b.Meta.SeatObservationSequence = 13;
            var c = Page();
            c.Meta.ObservationSequence = c.Meta.SeatObservationSequence = null;
            Put(s.Recorder, a, "");
            Put(s.Recorder, b, "prior");
            Put(s.Recorder, c, "prior", "post_settle");
            Put(s.Recorder, b, "first", "post_reject");
            Put(s.Recorder, a, "second");
            Put(s.Recorder, c, "second", "post_settle");
            Put(s.Recorder, b, "prior", "post_settle");
            Put(s.Recorder, a, "", "post_settle");
            var before = File.ReadAllBytes(s.At(Index));
            var restored = s.Restore();
            var refs = restored._actionViewRefsByActionStage;
            Check(restored._actionViewSeq == 8 && restored._occupiedActionViewPaths.Count == 3 &&
                restored._actionViewPathsByHash.Count == 3 && refs.Count == 5 &&
                refs[("second", "pre_action")].ObsSeq == 0 && refs[("first", "post_reject")].ObsSeq == 13 &&
                refs[("second", "post_settle")].ObsSeq == null && refs[("prior", "post_settle")].Seat == 1 &&
                s.Recorder._actionViewRefsByActionStage.All(pair => refs.TryGetValue(pair.Key, out var v) && v == pair.Value) &&
                before.SequenceEqual(File.ReadAllBytes(s.At(Index))), "Restore changed an alias reference or the journal.");
            Put(restored, a, "after");
            Check(s.Rows()[^1] is { Seq: 9, Deduplicated: true } after && after.RelativePath == FirstPath + ".gz",
                "A later alias did not retain the original owner.");
        }

        private static void RestoreBytes314()
        {
            using var s = new Sample();
            var page = Page();
            Put(s.Recorder, page);
            const string relative = FirstPath + ".gz";
            string path = s.At(relative);
            var valid = s.Restore();
            var owner = valid._occupiedActionViewPaths[relative];
            var proof = new Dictionary<(string, ViewPage), long?>
                { [(path, owner)] = valid._actionViewRefsByActionStage[("action", "pre_action")].ObsSeq };
            Check(RecheckPackedAlias(proof, path, owner) == page.Meta.ObservationSequence, "Owner was not rechecked.");
            // Alter only MTIME in the gzip header. The alternative member still decodes to the same JSON.
            var stamp = File.GetLastWriteTimeUtc(path);
            byte[] wire = File.ReadAllBytes(path);
            wire[4] ^= 1;
            var replacement = new ActionPageStorage(wire.Length, Hash(wire));
            Check(ActionPageCodec.Decode(wire, replacement, owner.Bytes, owner.Sha256).SequenceEqual(Raw(page)),
                "The replacement must preserve every decoded byte.");
            File.WriteAllBytes(path, wire);
            File.SetLastWriteTimeUtc(path, stamp);
            Refuse<InvalidDataException>(() => RecheckPackedAlias(proof, path, owner));
            Refuse<InvalidDataException>(() => RecheckPackedAlias(proof, path, owner with { Storage = replacement }));
            s.RejectRestore();
        }

        private static void RestoreIdentity314()
        {
            using var s = new Sample();
            Put(s.Recorder, Page());
            const string relative = FirstPath + ".gz";
            string path = s.At(relative);
            var owner = s.Restore()._occupiedActionViewPaths[relative];
            var proof = new Dictionary<(string, ViewPage), long?> { [(path, owner)] = null };
            Check(RecheckPackedAlias(proof, path, owner) == null, "A verified null clock is not a missing owner.");
            foreach (var other in new[]
            {
                owner with { Turn = 2 }, owner with { Frame = 12 }, owner with { Seat = 1 },
                owner with { Bytes = owner.Bytes + 1 }, owner with { Sha256 = new string('0', 64) },
                owner with { Storage = null }
            })
                Refuse<InvalidDataException>(() => RecheckPackedAlias(proof, path, other));
            string another = s.At("action_views/T0001_E0_seq0002_pre_action.json.gz");
            File.Copy(path, another);
            Refuse<InvalidDataException>(() => RecheckPackedAlias(proof, another, owner));
            proof.Clear();
            Refuse<InvalidDataException>(() => RecheckPackedAlias(proof, path, owner));
        }

        private static void RestoreBody314(bool wrongLoad)
        {
            using var s = new Sample();
            var page = Page();
            Put(s.Recorder, page, "");
            Put(s.Recorder, page, "alias", "post_settle");
            var root = JsonNode.Parse(Raw(page))!.AsObject();
            if (wrongLoad) root["Meta"]!["LoadId"] = "other";
            else root["Settlements"] = "invalid list";
            byte[] raw = JsonSerializer.SerializeToUtf8Bytes(root);
            var encoded = ActionPageCodec.Encode(raw);
            var rows = s.Rows();
            File.WriteAllBytes(s.At(rows[0].RelativePath), encoded.Data);
            foreach (var row in rows)
            {
                row.Bytes = raw.Length;
                row.Sha256 = Hash(raw);
                row.StoredBytes = encoded.Storage.StoredBytes;
                row.StoredSha256 = encoded.Storage.StoredSha256;
            }
            File.WriteAllLines(s.At(Index), rows.Select(r => JsonSerializer.Serialize(r)));
            s.RejectRestore();
        }

        private static void RestorePlain314()
        {
            using var s = new Sample(false);
            var page = Page();
            Put(s.Recorder, page, "first");
            Put(s.Recorder, page, "other");
            Put(s.Recorder, page, "alias");
            var rows = s.Rows();
            rows[1].Deduplicated = false;
            rows[1].RelativePath = "action_views/T0001_E0_seq0002_pre_action.json";
            File.Copy(s.At(FirstPath), s.At(rows[1].RelativePath));
            File.WriteAllLines(s.At(Index), rows.Select(r => JsonSerializer.Serialize(r)));
            var restored = s.Restore();
            Check(restored._occupiedActionViewPaths.Count == 2 &&
                restored._actionViewRefsByActionStage[("alias", "pre_action")].RelativePath == FirstPath,
                "A historical second owner stole the first alias.");
            Mutate(s.At(rows[1].RelativePath));
            s.RejectRestore();
        }
    }
}
