using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Recording;

namespace HumankindArena.ScenarioBank;

public static partial class ArchivePort
{
    private static bool PackedArchive(JsonObject manifest, JsonObject reference)
    {
        try
        {
            var head = JsonSerializer.SerializeToElement(manifest);
            if (!ActionPageCodec.CheckedEncoding(head, true)) return false;
            ActionPageCodec.CheckReference(head, JsonSerializer.SerializeToElement(reference));
            return true;
        }
        catch (InvalidDataException) { throw new InvalidDataException("IndexReferenceInvalid"); }
    }

    private static List<JsonObject> ReadPackedIndex(string path)
    {
        try
        {
            return ActionPageCodec.IndexRows(path)
                .Select(s => ParseStrictObjectBytes(ScenarioJson.Utf8NoBom.GetBytes(s), "InvalidJsonContent")).ToList();
        }
        catch (InvalidDataException) { throw new InvalidDataException("InvalidJsonContent"); }
    }

    private static void CheckPackedViews(string tmp, string source)
    {
        string folder = Path.Combine(tmp, "packed");
        string[] roots = [Path.Combine(folder, "src_run"), Path.Combine(folder, "copy")];
        const string relative = "action_views/T0001_E0_seq0001_pre_action.json";
        const string plain = "{\"Meta\":{\"GameId\":\"g1\",\"LoadId\":\"l1\",\"Turn\":1,\"EmpireIndex\":0,\"SandboxFrame\":10},\"value\":1.00}\n";
        const string invalid = "IndexReferenceInvalid";
        int count = 0;
        foreach (string root in roots)
        {
            CopyTreeWithRetry(source, root);
            File.Delete(Path.Combine(root, relative));
        }
        var manifest = ReadStrictJsonObjectStrict(Path.Combine(source, "match_manifest.json"));

        void Verify(string sample, string? error, Action<JsonObject, JsonObject, JsonObject>? edit = null,
            Func<byte[],byte[]>? editStream = null)
        {
            var data = ScenarioJson.Utf8NoBom.GetBytes(sample);
            var encoded = ActionPageCodec.Encode(data);
            var physical = editStream?.Invoke(encoded.Data) ?? encoded.Data;
            var meta = manifest.DeepClone().AsObject();
            meta["ActionViewEncoding"] = ActionPageCodec.EncodingName;
            meta["RedactedConfig"] = new JsonObject { ["CompactActionViews"] = true };
            var a = new JsonObject
            {
                ["Seq"] = 1, ["Seat"] = 0, ["Turn"] = 1, ["SandboxFrame"] = 10, ["Stage"] = "pre_action",
                ["Bytes"] = data.Length, ["Sha256"] = Convert.ToHexString(SHA256.HashData(data)),
                ["StoredBytes"] = physical.Length, ["StoredSha256"] = Convert.ToHexString(SHA256.HashData(physical)),
                ["Deduplicated"] = false, ["RelativePath"] = relative + ".gz"
            };
            var b = a.DeepClone().AsObject();
            b["Seq"] = 2;
            b["Deduplicated"] = true;
            b["Stage"] = "post_reject";
            b["StoredSha256"] = b["StoredSha256"]!.GetValue<string>().ToLowerInvariant();
            edit?.Invoke(meta,a,b);
            foreach (var root in roots)
            {
                File.WriteAllText(Path.Combine(root,"match_manifest.json"), meta.ToJsonString(), ScenarioJson.Utf8NoBom);
                File.WriteAllBytes(Path.Combine(root,relative + ".gz"),physical);
                File.WriteAllText(Path.Combine(root,"action_view_index.jsonl"),
                    a.ToJsonString() + "\n" + b.ToJsonString() + "\n", ScenarioJson.Utf8NoBom);
            }
            var result = VerifyArchive(roots[0], roots[1]);
            count++;
            ScenarioJson.Check(result.Code == error && result.Writes == 0 &&
                (error == null ? result.Equal && result.Passes == 2 && result.Files == 9 :
                    !result.Equal && result.Passes == 0 && result.Files == 0), "Packed view check " + count);
        }

        Verify(plain, null);
        Verify(plain, invalid, (m,_,_) => m.Remove("RedactedConfig"));
        Verify(plain, invalid, (m,_,_) => m["RedactedConfig"]!.AsObject().Remove("CompactActionViews"));
        Verify(plain, invalid, (m,_,_) => m["RedactedConfig"]!["CompactActionViews"] = false);
        Verify(plain, invalid, (m,_,_) => m["RedactedConfig"]!["CompactActionViews"] = null);
        Verify(plain, invalid, (m,_,_) => m["RedactedConfig"]!["CompactActionViews"] = "true");
        Verify(plain, invalid, (m,_,_) => m["RedactedConfig"]!["compactActionViews"] = true);
        Verify(plain, invalid, (m,_,_) => m["redactedConfig"] = m["RedactedConfig"]!.DeepClone());
        string refused = Path.Combine(folder, "refused");
        ScenarioJson.Check(ArchiveRun(roots[0], refused).Code == invalid && !Path.Exists(refused),
            "Invalid packed storage created a destination");
        Verify(plain, invalid, (m,_,_) => m.Remove("ActionViewEncoding"));
        Verify(plain, invalid, (m,_,_) => m["ActionViewEncoding"] = "gzip2");
        Verify(plain, invalid, (m,_,_) => m["actionviewencoding"] = "gzip1");
        Verify(plain, invalid, (m,_,_) => m["GameId"] = "other");
        Verify(plain, invalid, (m,_,_) => m["LastLoadId"] = "other");
        Verify(plain, invalid, (m,_,_) => m.Remove("LastLoadId"));
        Verify(plain, invalid, (_,_,b) => b["Stage"] = "Bad/slash");
        Verify(plain, invalid, (_,a,_) => a["seat"] = 1);
        Verify(plain, invalid, (_,a,_) => a.Remove("StoredBytes"));
        Verify(plain, invalid, (_,a,_) => a["StoredSha256"] = new string('0',64));
        Verify(plain, invalid, (_,a,_) => a["Bytes"] = ActionPageCodec.MaxBytes+1);
        Verify(plain, invalid, (_,a,_) => a["Sha256"] = new string('0',64));
        Verify(plain, invalid, (_,_,b) => b.Remove("StoredSha256"));
        Verify(plain, invalid, (_,_,b) => b["StoredBytes"] = 1);
        Verify(plain, invalid, (_,_,b) => b["Bytes"] = 1);
        Verify(plain, invalid, (_,_,b) => b["Seat"] = 1);
        Verify(plain, invalid, (_,_,b) => b["RelativePath"] = relative);
        Verify(plain, invalid, (_,_,b) => b["SandboxFrame"] = 11);
        Verify(plain, invalid, editStream: input => [..input,0]);
        Verify(plain, invalid, editStream: input => input[..^1]);
        Verify(plain.Replace("g1", "g2"), invalid);
        Verify(plain.Replace("l1", "l2"), invalid);
        Verify(plain.Replace("\"value\"", "\"value\":0,\"v\\u0061lue\""), "InvalidJsonContent");
        Verify("\uFEFF"+plain, "InvalidJsonContent");
        File.WriteAllText(Path.Combine(roots[0],relative), plain, ScenarioJson.Utf8NoBom);
        Verify(plain, invalid);
        ScenarioJson.Check(count == 26 + 7, "Packed view controls incomplete");
        File.Delete(Path.Combine(roots[0], relative));

        // Recompute both hashes and both index rows so only the decoded identity varies.
        Verify(plain.Replace("\"Turn\"", "\"\\u0054urn\"")
            .Replace("\"value\":1.00", "\"value\":1.00,\"other\":{\"turn\":2}"), null);
        Verify(plain.Replace("\"Meta\":", "\"meta\":{},\"Meta\":"), invalid);
        foreach (var (key, value) in new[]
        {
            ("GameId", "\"g1\""), ("LoadId", "\"l1\""), ("Turn", "1"),
            ("EmpireIndex", "0"), ("SandboxFrame", "10")
        })
        {
            string field = $"\"{key}\":";
            Verify(plain.Replace(field, $"\"{key.ToLowerInvariant()}\":{value}," + field), invalid);
        }
        Verify(plain.Replace("\"Turn\":1", "\"Turn\":1,\"\\u0074urn\":2"), invalid);
        Verify(plain.Replace("\"Turn\":1", "\"Turn\":1,\"\\u0054urn\":1"), "InvalidJsonContent");
        Verify(plain.Replace("\"Turn\":1", "\"Turn\":\"1\""), invalid);
        Verify(plain.Replace("\"SandboxFrame\":10", "\"SandboxFrame\":10.0"), invalid);
        Verify(plain.Replace("\"SandboxFrame\":10", "\"SandboxFrame\":2147483648"), invalid, (_, a, b) =>
        {
            a["SandboxFrame"] = 2147483648L;
            b["SandboxFrame"] = 2147483648L;
        });
        ScenarioJson.Check(count == 33 + 12, "Packed identity controls incomplete");
        string extra = Path.Combine(roots[0], "action_views", "T0001_E0_seq0003_pre_action.json.gz");
        File.WriteAllBytes(extra, ActionPageCodec.Encode(ScenarioJson.Utf8NoBom.GetBytes(plain)).Data);
        Verify(plain, invalid);
        ScenarioJson.Check(count == 46 && File.Exists(extra), "Unindexed gzip page escaped validation or was removed");
    }

    private static void CheckArchiveDestinations(string tmp, string source, string withReport, string unsealedRun)
    {
        void NoCreate(string run, string parent, string expected, string? name = null)
        {
            ScenarioJson.Check(!Path.Exists(parent), "Expected an unused destination");
            var result = ArchiveRun(run, parent, name);
            ScenarioJson.Check(!result.Ok && result.Code == expected && !Path.Exists(parent),
                "Archive preflight failed to preserve the destination for " + expected);
        }

        string inside = Path.Combine(source, "not-created");
        NoCreate(source, Path.Combine(inside, "nested"), "Overlap");
        ScenarioJson.Check(!Path.Exists(inside), "Overlap changed the source tree");
        NoCreate(unsealedRun, Path.Combine(tmp, "unsealed-destination"), "UnsealedRun");
        NoCreate(source, Path.Combine(tmp, "plain-reserved"), "Overlap", "operator_reports");
        NoCreate(withReport, Path.Combine(tmp, "report-overlap"), "Overlap", "operator_reports");
        NoCreate(withReport, Path.Combine(tmp, "report-case"), "Overlap", "Operator_Reports");
        NoCreate(withReport, Path.Combine(tmp, "report-dot"), "Overlap", "operator_reports.");

        string legacy = Path.Combine(tmp, "older-copy");
        string priorCopy = Path.Combine(legacy, "operator_reports");
        CopyTreeWithRetry(source, priorCopy);
        var prior = VerifyArchive(source, priorCopy);
        var nested = ArchiveRun(withReport, legacy, "next");
        ScenarioJson.Check(prior.Equal && !nested.Ok && nested.Code == "Overlap" && !Path.Exists(Path.Combine(legacy, "next")) &&
            VerifyArchive(source, priorCopy).InventorySha256 == prior.InventorySha256,
            "A report changed a previous archive occupying the reserved directory");

        string occupied = Path.Combine(tmp, "occupied");
        Directory.CreateDirectory(occupied);
        string file = Path.Combine(occupied, "operator_reports");
        File.WriteAllText(file, "retained", ScenarioJson.Utf8NoBom);
        var conflict = ArchiveRun(withReport, occupied, "copy");
        ScenarioJson.Check(!conflict.Ok && conflict.Code == "NotDirectory" &&
            Directory.EnumerateFileSystemEntries(occupied).Single() == file && File.ReadAllText(file) == "retained",
            "An occupied operator report directory was overwritten or the archive was published first");

        string reportParent = Path.Combine(tmp, "report-blocked");
        string reportName = Path.GetFileName(Directory.EnumerateFiles(
            Path.Combine(Path.GetDirectoryName(withReport)!, "operator_reports"), "*.operator.json").Single());
        string sidecar = Path.Combine(reportParent, "operator_reports", reportName + ".sha256");
        Directory.CreateDirectory(sidecar);
        var sideConflict = ArchiveRun(withReport, reportParent, "copy");
        ScenarioJson.Check(!sideConflict.Ok && sideConflict.Code == "ContentMismatch" &&
            Directory.Exists(sidecar) && !Path.Exists(Path.Combine(reportParent, "copy")) &&
            !Path.Exists(Path.Combine(reportParent, "operator_reports", reportName)),
            "A directory occupying the sidecar path allowed partial publication");

        string plain = Path.Combine(tmp, "request", "src_run");
        CopyTreeWithRetry(source, plain);
        string header = Path.Combine(plain, "match_manifest.json");
        var meta = ReadStrictJsonObjectStrict(header);
        meta["RedactedConfig"] = new JsonObject { ["CompactActionViews"] = true };
        File.WriteAllText(header, meta.ToJsonString(), ScenarioJson.Utf8NoBom);
        string fresh = Path.Combine(tmp, "fresh", "deep");
        NoCreate(plain, fresh, "IndexReferenceInvalid");
        meta["RedactedConfig"]!["CompactActionViews"] = false;
        File.WriteAllText(header, meta.ToJsonString(), ScenarioJson.Utf8NoBom);
        var accepted = ArchiveRun(plain, fresh);
        ScenarioJson.Check(accepted.Ok && accepted.Files == 9 &&
            VerifyArchive(plain, accepted.FinalPath).InventorySha256 == accepted.InventorySha256,
            "A valid plain run could not create a new nested destination");

        // Unprivileged Windows accounts cannot always create directory links.
        if (!OperatingSystem.IsWindows())
        {
            string link = Path.Combine(tmp, "linked-parent");
            Directory.CreateSymbolicLink(link, source);
            NoCreate(source, Path.Combine(link, "missing"), "ReparsePoint");
            ScenarioJson.Check(!Path.Exists(Path.Combine(source, "missing")), "A link wrote into the sealed run");
        }
    }

    private static void CheckIndexedViews(string tmp, string source)
    {
        var roots = new[] { Path.Combine(tmp, "memo", "src_run"), Path.Combine(tmp, "memo", "copy") };
        foreach (string root in roots) CopyTreeWithRetry(source, root);
        const string rel = "action_views/T0001_E0_seq0001_pre_action.json";
        const string invalid = "IndexReferenceInvalid";
        const string valid = "{\"Meta\":{\"GameId\":\"g1\",\"LoadId\":\"l1\",\"Turn\":1,\"EmpireIndex\":0,\"SandboxFrame\":10}}";
        int checks = 0;
        void Verify(string body, string? code, Action<JsonObject>? editSecond = null)
        {
            byte[] bytes = ScenarioJson.Utf8NoBom.GetBytes(body);
            string sha = Convert.ToHexString(SHA256.HashData(bytes));
            var first = new JsonObject
            {
                ["Seq"] = 1, ["Seat"] = 0, ["Turn"] = 1, ["SandboxFrame"] = 10,
                ["Stage"] = "pre_action", ["RelativePath"] = rel, ["Deduplicated"] = false,
                ["Bytes"] = bytes.Length, ["Sha256"] = sha
            };
            var second = first.DeepClone().AsObject();
            second["Seq"] = 2; second["Deduplicated"] = true; second["Sha256"] = sha.ToLowerInvariant();
            editSecond?.Invoke(second);
            string ledger = first.ToJsonString() + "\n" + second.ToJsonString() + "\n";
            foreach (string root in roots)
            {
                File.WriteAllBytes(Path.Combine(root, rel), bytes);
                File.WriteAllText(Path.Combine(root, "action_view_index.jsonl"), ledger, ScenarioJson.Utf8NoBom);
            }
            var v = VerifyArchive(roots[0], roots[1]);
            checks++;
            ScenarioJson.Check(v.Code == code && v.Writes == 0 && (code == null
                ? v.Equal && v.Passes == 2 && v.Files == 9 && ScenarioJson.IsHex64(v.InventorySha256, true)
                : !v.Equal && v.Passes == 0 && v.Files == 0 && v.InventorySha256 == ""),
                "Action view control " + checks);
        }
        Verify(valid, null);
        Verify(valid, invalid, r => r["Turn"] = 2);
        Verify(valid, invalid, r => r["SandboxFrame"] = 11);
        Verify(valid, invalid, r => r["Seat"] = 1);
        Verify(valid, invalid, r => r["Seq"] = 3);
        Verify(valid, invalid, r => r["RelativePath"] = "action_views/other.json");
        Verify(valid, invalid, r => r["Deduplicated"] = false);
        Verify(valid, invalid, r => r["Bytes"] = 1);
        Verify(valid, invalid, r => r["Sha256"] = new string('0', 64));
        Verify("{}", invalid);
        Verify("{\"Meta\":[]}", invalid);
        foreach (string k in new[] { "GameId", "LoadId", "Turn", "EmpireIndex", "SandboxFrame" })
        {
            JsonObject doc = JsonNode.Parse(valid)!.AsObject();
            JsonObject meta = doc["Meta"]!.AsObject();
            meta.Remove(k);
            Verify(doc.ToJsonString(), invalid);
            foreach (string bad in new[] { "null", "true", "[]", "{}", "9223372036854775808", "\"0\"", "\"1\"", "\"10\"", "\"G1\"", "\"L1\"" })
            {
                meta[k] = JsonNode.Parse(bad);
                Verify(doc.ToJsonString(), invalid);
            }
        }
        Verify(valid.Replace("10}", "10.0}"), invalid);
        Verify(valid.Replace("10}", "1e1}"), invalid);
        Verify(valid[..^1] + ",\"Other\":{\"nested\":0,\"nest\\u0065d\":1}}", "InvalidJsonContent");
        Verify("\uFEFF" + valid, "InvalidJsonContent");
        foreach (string root in roots)
        foreach (string file in new[] { "match_manifest.json", "scenario_reference.json" })
        {
            string path = Path.Combine(root, file);
            var doc = ReadStrictJsonObjectStrict(path);
            doc.Remove("GameId");
            if (file == "match_manifest.json") doc["LastLoadId"] = "different";
            File.WriteAllText(path, doc.ToJsonString(), ScenarioJson.Utf8NoBom);
        }
        Verify("{\"Meta\":{\"Turn\":1,\"EmpireIndex\":0,\"SandboxFrame\":10,\"LoadId\":[]}}", null);
        ScenarioJson.Check(checks == 71, "Incomplete action view controls");
        const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        var shape = typeof(ArchivePort).GetNestedType("IndexedViewMeta", all);
        var fields = shape?.GetFields(all | System.Reflection.BindingFlags.Instance);
        ScenarioJson.Check(shape?.IsValueType == true && fields is { Length: 5 } &&
            fields.Count(f => f.FieldType == typeof(long)) == 3 && fields.Count(f => f.FieldType == typeof(string)) == 2,
            "Action view cache values must not retain JSON nodes or backing documents");
        Console.WriteLine($"ArchivePort indexed views: {checks} controls passed. Cache field types verified.");
    }
}
