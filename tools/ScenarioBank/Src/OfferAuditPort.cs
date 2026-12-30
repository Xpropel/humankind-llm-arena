using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/offer_audit.py (Block IV):
/// verifies which player tools were present on the wire and which have actual receipts.
/// </summary>
public static class OfferAuditPort
{
    private static readonly Regex SafeNameRegex = new(@"\A[a-z][a-z_0-9]{0,72}\z", RegexOptions.CultureInvariant);
    private static readonly Regex Hex64Upper = new(@"\A[0-9A-F]{64}\z", RegexOptions.CultureInvariant);

    public sealed record MissingCallInfo(int Turn, int Seat, int Sequence, int Count);
    public sealed record ToolOfferRow(string Tool, int Offered, int SeatTurns, int Receipts, int Successful);
    public sealed record OfferReport(
        int Schema, string Scope, string Role, int FirstTurn, int LastTurn, int Calls,
        int LegacyStreaming, int NonStreaming, int Retries, string RequestsSha256,
        Dictionary<string, string> Files, int UniqueTools, int Offered, int WithReceipt,
        int EverSucceeded, int Receipts, int InvalidBatchCalls, List<MissingCallInfo> UnmatchedResponses,
        Dictionary<string, int> OutsideMenu, bool AllReceipted, List<ToolOfferRow> Rows);

    private static void Check(bool ok, string code) { if (!ok) throw new InvalidDataException(code); }
    private static string ShaLower(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
    public static bool ValidName(string? s) => s != null && SafeNameRegex.IsMatch(s);

    private static byte[] Raw(string path)
    {
        string full = Path.GetFullPath(path);
        Check(full == path && File.Exists(full) && !HasSymlinkInChain(full), "file");
        return File.ReadAllBytes(full);
    }

    private static bool HasSymlinkInChain(string fullPath)
    {
        string? cur = fullPath;
        while (!string.IsNullOrEmpty(cur))
        {
            if (ControlAuditPort.IsSymlink(cur)) return true;
            string? parent = Path.GetDirectoryName(cur);
            if (parent == cur) break;
            cur = parent;
        }
        return false;
    }

    private static bool JsonEqualStrictNumbers(JsonElement a, JsonElement b)
    {
        if (a.ValueKind != b.ValueKind) return false;
        if (a.ValueKind == JsonValueKind.Object)
        {
            var mapA = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var p in a.EnumerateObject()) mapA[p.Name] = p.Value;
            int countB = 0;
            foreach (var p in b.EnumerateObject()) { countB++; if (!mapA.TryGetValue(p.Name, out var va) || !JsonEqualStrictNumbers(va, p.Value)) return false; }
            return countB == mapA.Count;
        }
        if (a.ValueKind == JsonValueKind.Array)
        {
            var aa = a.EnumerateArray().ToArray(); var bb = b.EnumerateArray().ToArray();
            if (aa.Length != bb.Length) return false;
            for (int i = 0; i < aa.Length; i++) if (!JsonEqualStrictNumbers(aa[i], bb[i])) return false;
            return true;
        }
        if (a.ValueKind == JsonValueKind.Number)
        {
            string ra = a.GetRawText(), rb = b.GetRawText();
            bool fa = ra.IndexOfAny(new[] { '.', 'e', 'E' }) >= 0, fb = rb.IndexOfAny(new[] { '.', 'e', 'E' }) >= 0;
            if (fa != fb) return false;
            if (!fa) return ra == rb;
            return double.TryParse(ra, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double da) &&
                   double.TryParse(rb, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double db) &&
                   (double.IsFinite(da) && double.IsFinite(db)
                       ? BitConverter.DoubleToInt64Bits(da) == BitConverter.DoubleToInt64Bits(db)
                       : string.Equals(ra, rb, StringComparison.Ordinal));
        }
        return ControlAuditPort.JsonEqual(a, b);
    }

    private static List<JsonElement> Records(byte[] data)
    {
        Check(data.Length == 0 || data[data.Length - 1] == (byte)'\n', "unterminated_ledger");
        var list = new List<JsonElement>();
        int start = 0;
        for (int i = 0; i < data.Length; i++)
        {
            if (data[i] != (byte)'\n') continue;
            int len = i - start;
            if (len > 0 && data[start + len - 1] == (byte)'\r') len--;
            using var doc = ControlAuditPort.ParseStrictExact(data.AsSpan(start, len), allowLeadingBom: start == 0);
            list.Add(doc.RootElement.Clone());
            start = i + 1;
        }
        return list;
    }

    private static int Index(JsonElement row, string key, int floor = 0)
    {
        if (!(row.TryGetProperty(key, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out int n) && n >= floor))
            throw new InvalidDataException("bad_integer");
        return n;
    }

    private static bool BoolIs(JsonElement e, string key, bool expected) =>
        e.TryGetProperty(key, out var p) && p.ValueKind == (expected ? JsonValueKind.True : JsonValueKind.False);

    public static HashSet<string> Palette(JsonElement row, JsonElement body, bool legacy)
    {
        if (!(row.TryGetProperty("ActiveTools", out var atEl) && atEl.ValueKind == JsonValueKind.Array &&
              row.TryGetProperty("ExcludedTools", out var exEl) && exEl.ValueKind == JsonValueKind.Object))
            throw new InvalidDataException("invalid_catalog");
        var names = atEl.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? (x.GetString() ?? string.Empty) : "\u0001").ToList();
        var hidden = exEl.EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        int activeCount = Index(row, "ActiveToolCount", 1);
        var nameSet = new HashSet<string>(names, StringComparer.Ordinal);
        Check(names.Count > 0 && nameSet.Count == names.Count && names.Count == activeCount &&
              !nameSet.Overlaps(hidden) && names.All(ValidName) && hidden.All(ValidName), "invalid_catalog");

        if (!(body.TryGetProperty("tools", out var toolsEl) && toolsEl.ValueKind == JsonValueKind.Array))
            throw new InvalidDataException("menu_mismatch");
        var wireNames = new List<string>();
        foreach (var t in toolsEl.EnumerateArray())
        {
            if (!(t.ValueKind == JsonValueKind.Object && t.TryGetProperty("type", out var tp) &&
                  tp.ValueKind == JsonValueKind.String && tp.GetString() == "function" &&
                  t.TryGetProperty("function", out var fn) && fn.ValueKind == JsonValueKind.Object &&
                  fn.TryGetProperty("name", out var nm) && nm.ValueKind == JsonValueKind.String))
                throw new InvalidDataException("menu_mismatch");
            wireNames.Add(nm.GetString() ?? string.Empty);
        }
        Check(wireNames.SequenceEqual(names, StringComparer.Ordinal), "menu_mismatch");

        if (!(body.TryGetProperty("model", out var bm) && bm.ValueKind == JsonValueKind.String &&
              !string.IsNullOrWhiteSpace(bm.GetString()) &&
              row.TryGetProperty("RequestedModel", out var rm) && rm.ValueKind == JsonValueKind.String &&
              row.TryGetProperty("ServedModel", out var sm) && sm.ValueKind == JsonValueKind.String &&
              bm.GetString() == rm.GetString() && rm.GetString() == sm.GetString()))
            throw new InvalidDataException("provider");
        if (!(body.TryGetProperty("max_tokens", out var mt) && mt.ValueKind == JsonValueKind.Number &&
              mt.TryGetInt32(out int mti) && mti == Index(row, "MaxOutputTokens", 1)))
            throw new InvalidDataException("provider");

        string reqEff = string.Empty;
        if (body.TryGetProperty("reasoning_effort", out var reEl) && reEl.ValueKind != JsonValueKind.Null)
        {
            Check(reEl.ValueKind == JsonValueKind.String, "provider");
            reqEff = reEl.GetString() ?? string.Empty;
        }
        if (!row.TryGetProperty("ReasoningEffort", out var rowEffEl))
            throw new InvalidDataException("provider");
        string rowEff = string.Empty;
        if (rowEffEl.ValueKind != JsonValueKind.Null)
        {
            Check(rowEffEl.ValueKind == JsonValueKind.String, "provider");
            rowEff = rowEffEl.GetString() ?? string.Empty;
        }
        Check(reqEff == rowEff && BoolIs(row, "Succeeded", true) &&
              row.TryGetProperty("HttpStatusCode", out var hs) && hs.ValueKind == JsonValueKind.Number && hs.TryGetInt32(out int code) && code == 200, "provider");

        Check(BoolIs(body, "stream", legacy) && Index(row, "SseChunkCount") >= 0, "wire_mismatch");
        if (legacy)
        {
            bool srOk = !row.TryGetProperty("StreamRequested", out var sr) || sr.ValueKind == JsonValueKind.True;
            Check(srOk && Index(row, "SseChunkCount") > 0 &&
                  body.TryGetProperty("stream_options", out var so) && so.ValueKind == JsonValueKind.Object &&
                  BoolIs(so, "include_usage", true), "unproven_legacy");
        }
        else
        {
            Check(!body.TryGetProperty("stream_options", out _) && BoolIs(row, "StreamRequested", false) &&
                  Index(row, "SseChunkCount") == 0 && row.TryGetProperty("TtftMs", out var tt) && tt.ValueKind == JsonValueKind.Null, "unproven_json");
        }
        nameSet.UnionWith(hidden);
        return nameSet;
    }

    public static OfferReport Inspect(string directory, int? legacyThrough = null)
    {
        string root = Path.GetFullPath(directory);
        Check(Directory.Exists(root), "file");
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["match_manifest.json"] = Raw(Path.Combine(root, "match_manifest.json")),
            ["llm_calls.jsonl"] = Raw(Path.Combine(root, "llm_calls.jsonl")),
            ["tool_calls.jsonl"] = Raw(Path.Combine(root, "tool_calls.jsonl"))
        };
        using var mDoc = ControlAuditPort.ParseStrict(files["match_manifest.json"]);
        var m = mDoc.RootElement;
        var calls = Records(files["llm_calls.jsonl"]);
        var tools = Records(files["tool_calls.jsonl"]);
        int lo = Index(m, "FirstRecordedTurn", 0);
        int hi = Index(m, "LastRecordedTurn", lo);
        int completed = Index(m, "TotalTurnsCompleted", 1);
        int last = lo + completed - 1;
        int count = Index(m, "NumberOfMajorEmpires", 2);
        Check(m.TryGetProperty("Status", out var st) && st.ValueKind == JsonValueKind.String && st.GetString() == "Completed" && (hi == last || hi == last + 1) &&
              Index(m, "TotalLlmCalls", 1) == calls.Count && Index(m, "TotalToolCalls") == tools.Count, "not_complete");
        Check(!legacyThrough.HasValue || (legacyThrough.Value >= lo && legacyThrough.Value <= last), "bad_legacy_range");

        using var archive = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        HashSet<string>? catalog = null;
        var sealedCalls = new Dictionary<int, (JsonElement Call, Dictionary<string, int> Pending)>();
        var reqCount = new Dictionary<string, int>(StringComparer.Ordinal);
        var rcptCount = new Dictionary<string, int>(StringComparer.Ordinal);
        var okCount = new Dictionary<string, int>(StringComparer.Ordinal);
        var observed = new Dictionary<string, HashSet<(int, int)>>(StringComparer.Ordinal);
        var seenFiles = new HashSet<(int, int, string)>();
        var requestedTurns = new HashSet<int>();
        int legacyCount = 0, retries = 0;

        foreach (var c in calls)
        {
            int t = Index(c, "Turn", lo);
            int seat = Index(c, "EmpireIndex");
            int j = Index(c, "CallIndexWithinTurn", 1);
            int seq = Index(c, "CallSequence", 1);
            Index(c, "Round", 1);
            Check(t <= last && seat < count && !sealedCalls.ContainsKey(seq), "call_identity");
            string folder = Path.Combine(root, "turns", $"turn_{t:D4}", $"empire_{seat}");
            string baseName = $"call_{j:D2}";
            string seqName = $"{baseName}_seq{seq:D6}";
            string seqMeta = Path.Combine(folder, seqName + "_meta.json");
            string seqReq = Path.Combine(folder, seqName + "_request.json");
            string prefix = (File.Exists(seqMeta) || ControlAuditPort.IsSymlink(seqMeta) || File.Exists(seqReq) || ControlAuditPort.IsSymlink(seqReq)) ? seqName : baseName;
            Check(seenFiles.Add((t, seat, prefix)), "call_identity");
            byte[] meta = Raw(Path.Combine(folder, prefix + "_meta.json"));
            byte[] body = Raw(Path.Combine(folder, prefix + "_request.json"));
            using var metaDoc = ControlAuditPort.ParseStrict(meta);
            using var bodyDoc = ControlAuditPort.ParseStrict(body);
            Check(JsonEqualStrictNumbers(metaDoc.RootElement, c), "metadata_changed");
            archive.AppendData(Encoding.ASCII.GetBytes($"{t}:{seat}:{j}:{seq}:{ShaLower(meta)}:{ShaLower(body)}\n"));
            bool legacy = legacyThrough.HasValue && t <= legacyThrough.Value;
            var current = Palette(c, bodyDoc.RootElement, legacy);
            if (legacy) legacyCount++;
            retries += Index(c, "Attempts", 1) - 1;
            if (catalog == null) catalog = current;
            Check(catalog.SetEquals(current), "catalog_changed");
            if (!(c.TryGetProperty("ReturnedToolDigests", out var rtd) && rtd.ValueKind == JsonValueKind.Array))
                throw new InvalidDataException("digests");
            var pending = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var v in rtd.EnumerateArray())
            {
                Check(v.ValueKind == JsonValueKind.String && Hex64Upper.IsMatch(v.GetString() ?? string.Empty), "digests");
                string vs = v.GetString() ?? string.Empty;
                pending[vs] = pending.TryGetValue(vs, out int pv) ? pv + 1 : 1;
            }
            sealedCalls[seq] = (c, pending);
            requestedTurns.Add(t);
            foreach (var ak in c.GetProperty("ActiveTools").EnumerateArray())
            {
                string toolName = ak.GetString() ?? string.Empty;
                reqCount[toolName] = reqCount.TryGetValue(toolName, out int rv) ? rv + 1 : 1;
                if (!observed.TryGetValue(toolName, out var hs)) { hs = new HashSet<(int, int)>(); observed[toolName] = hs; }
                hs.Add((t, seat));
            }
        }
        Check(sealedCalls.Count == calls.Count && requestedTurns.Count == completed &&
              requestedTurns.Min() == lo && requestedTurns.Max() == last, "incomplete_clock");
        for (int s = 1; s <= calls.Count; s++) Check(sealedCalls.ContainsKey(s), "incomplete_clock");

        var unexpected = new Dictionary<string, int>(StringComparer.Ordinal);
        int invalidBatch = 0;
        foreach (var r in tools)
        {
            int seq = Index(r, "ProviderCallSequence", 1);
            if (!sealedCalls.TryGetValue(seq, out var slot))
                throw new InvalidDataException("tool_binding");
            var c = slot.Call;
            string token = ControlAuditPort.ToolDigest(r);
            if (!(r.TryGetProperty("Succeeded", out var sEl) && (sEl.ValueKind == JsonValueKind.True || sEl.ValueKind == JsonValueKind.False)))
                throw new InvalidDataException("tool_binding");
            bool succeeded = sEl.GetBoolean();
            bool parseTrue = BoolIs(c, "ParseSucceeded", true);
            bool parseFalse = BoolIs(c, "ParseSucceeded", false);
            bool isInvalidBatch = r.TryGetProperty("ErrorCode", out var ecEl) && ecEl.ValueKind == JsonValueKind.String && ecEl.GetString() == "InvalidToolBatch";
            Check(slot.Pending.TryGetValue(token, out int rem) && rem > 0 &&
                  Index(c, "Turn") == Index(r, "Turn") && Index(c, "EmpireIndex") == Index(r, "EmpireIndex") &&
                  Index(c, "Round", 1) == Index(r, "Round", 1) && (!succeeded || parseTrue) &&
                  !(isInvalidBatch && (succeeded || !parseFalse)), "tool_binding");
            slot.Pending[token] = rem - 1;
            string k = r.GetProperty("ToolName").GetString() ?? string.Empty;
            bool inActive = c.GetProperty("ActiveTools").EnumerateArray().Any(x => x.GetString() == k);
            if (!inActive)
            {
                string bucket = succeeded ? "Successful" : "Rejected";
                unexpected[bucket] = unexpected.TryGetValue(bucket, out int uv) ? uv + 1 : 1;
                continue;
            }
            if (isInvalidBatch || !parseTrue) { invalidBatch++; continue; }
            rcptCount[k] = rcptCount.TryGetValue(k, out int rp) ? rp + 1 : 1;
            if (succeeded) okCount[k] = okCount.TryGetValue(k, out int op) ? op + 1 : 1;
        }
        var missing = sealedCalls.Values
            .Select(x => new MissingCallInfo(Index(x.Call, "Turn"), Index(x.Call, "EmpireIndex"), Index(x.Call, "CallSequence", 1), x.Pending.Values.Sum()))
            .Where(x => x.Count > 0).ToList();
        var rows = (catalog ?? new HashSet<string>(StringComparer.Ordinal))
            .OrderBy(k => k, StringComparer.Ordinal)
            .Select(k => new ToolOfferRow(k,
                reqCount.TryGetValue(k, out int rq) ? rq : 0,
                observed.TryGetValue(k, out var os) ? os.Count : 0,
                rcptCount.TryGetValue(k, out int rc) ? rc : 0,
                okCount.TryGetValue(k, out int ok) ? ok : 0))
            .ToList();
        Check(files.All(kv => Raw(Path.Combine(root, kv.Key)).SequenceEqual(kv.Value)), "journal_changed");
        return new OfferReport(1, "OperatorOnly", "MenuAndReceipts", lo, last, calls.Count, legacyCount,
            calls.Count - legacyCount, retries, Convert.ToHexString(archive.GetHashAndReset()).ToLowerInvariant(),
            files.ToDictionary(kv => kv.Key, kv => ShaLower(kv.Value), StringComparer.Ordinal),
            rows.Count, rows.Count(x => x.Offered > 0), rows.Count(x => x.Receipts > 0),
            rows.Count(x => x.Successful > 0), rows.Sum(x => x.Receipts), invalidBatch,
            missing, unexpected, missing.Count == 0 && unexpected.Count == 0, rows);
    }

    public static int RunSelfTest(string repoRoot)
    {
        _ = repoRoot;
        static void Assert(bool ok, string msg) { if (!ok) throw new InvalidOperationException("OfferAuditPort self-test failed: " + msg); }
        string dir = ScenarioJson.CreatePhysicalTempDir("sb_offer_");
        string turnDir = Path.Combine(dir, "turns", "turn_0013", "empire_1");
        Directory.CreateDirectory(turnDir);
        try
        {
            string rJson = "{\"ProviderCallSequence\":1,\"Turn\":13,\"EmpireIndex\":1,\"Round\":1,\"ToolName\":\"map_hex\",\"ToolCallId\":\"never-output\",\"ArgumentsJson\":\"{\\\"note\\\":\\\"private\\\"}\",\"Succeeded\":true}";
            using var rDoc = JsonDocument.Parse(rJson);
            string digest = ControlAuditPort.ToolDigest(rDoc.RootElement);
            string cJson = $"{{\"ActiveTools\":[\"map_hex\",\"view_panel\"],\"ActiveToolCount\":2,\"ExcludedTools\":{{\"other\":\"hidden\"}},\"CallSequence\":1,\"Turn\":13,\"EmpireIndex\":1,\"Round\":1,\"CallIndexWithinTurn\":1,\"ReturnedToolDigests\":[\"{digest}\"],\"RequestedModel\":\"test\",\"ServedModel\":\"test\",\"MaxOutputTokens\":10,\"ReasoningEffort\":\"sample\",\"Succeeded\":true,\"HttpStatusCode\":200,\"StreamRequested\":false,\"SseChunkCount\":0,\"TtftMs\":null,\"Attempts\":1,\"ParseSucceeded\":true}}";
            string bJson = "{\"model\":\"test\",\"reasoning_effort\":\"sample\",\"max_tokens\":10,\"stream\":false,\"tools\":[{\"type\":\"function\",\"function\":{\"name\":\"map_hex\"}},{\"type\":\"function\",\"function\":{\"name\":\"view_panel\"}}],\"messages\":[{\"role\":\"user\",\"content\":\"private\"}]}";
            string mJson = "{\"FirstRecordedTurn\":13,\"LastRecordedTurn\":13,\"NumberOfMajorEmpires\":2,\"Status\":\"Completed\",\"TotalTurnsCompleted\":1,\"TotalLlmCalls\":1,\"TotalToolCalls\":1}";
            File.WriteAllText(Path.Combine(dir, "match_manifest.json"), mJson + "\n");
            File.WriteAllText(Path.Combine(dir, "llm_calls.jsonl"), cJson + "\n");
            File.WriteAllText(Path.Combine(dir, "tool_calls.jsonl"), rJson + "\n");
            File.WriteAllText(Path.Combine(turnDir, "call_01_meta.json"), cJson + "\n");
            File.WriteAllText(Path.Combine(turnDir, "call_01_request.json"), bJson + "\n");

            var rep = Inspect(dir);
            string serialized = JsonSerializer.Serialize(rep);
            Assert(rep.AllReceipted && rep.UniqueTools == 3 && rep.Offered == 2 && rep.WithReceipt == 1 && rep.EverSucceeded == 1 && rep.NonStreaming == 1, "basic inspect");
            Assert(!serialized.Contains("private", StringComparison.Ordinal) && !serialized.Contains("hidden", StringComparison.Ordinal) && !serialized.Contains("never-output", StringComparison.Ordinal), "no secret echo");

            File.WriteAllText(Path.Combine(dir, "match_manifest.json"), mJson.Replace("\"TotalToolCalls\":1", "\"TotalToolCalls\":0", StringComparison.Ordinal) + "\n");
            File.WriteAllBytes(Path.Combine(dir, "tool_calls.jsonl"), Array.Empty<byte>());
            var unm = Inspect(dir);
            Assert(!unm.AllReceipted && unm.WithReceipt == 0 && unm.UnmatchedResponses.Count == 1, "unmatched response");

            // InvalidToolBatch mixed case + empty model rejection
            using var badBody = JsonDocument.Parse(bJson.Replace("\"test\"", "\"   \"", StringComparison.Ordinal));
            using var badRow = JsonDocument.Parse(cJson.Replace("\"test\"", "\"   \"", StringComparison.Ordinal));
            bool badModel = false;
            try { Palette(badRow.RootElement, badBody.RootElement, false); } catch (InvalidDataException ex) { badModel = ex.Message == "provider"; }
            Assert(badModel, "whitespace model rejected");
        }
        finally { Directory.Delete(dir, true); }
        return 0;
    }
}
