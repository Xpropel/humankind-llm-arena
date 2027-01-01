using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using HumankindArena.Recording;

namespace HumankindArena.ScenarioBank;

public static partial class ArchivePort
{
    private const long MaxDecompressedViewBytes = 128L * 1024L * 1024L;

    private static readonly Regex CanonicalOpeningRegex = new(
        @"\Aturns/turn_([0-9]{4,})/empire_([0-9]+)/human_view\.json\.gz\z",
        RegexOptions.CultureInvariant);

    private static readonly string[] ValidatedJsonlLedgers =
    {
        "action_audit.jsonl", "tool_calls.jsonl", "llm_calls.jsonl",
        "turn_metrics.jsonl", "action_view_index.jsonl"
    };

    // Keep only five scalars. JsonNode.Parent would retain the whole action page.
    private readonly record struct IndexedViewMeta(long Seat, long Turn, long Frame, string? GameId, string? LoadId);

    private static void ValidateActionViewMeta(string path, IndexedViewMeta expected,
        ActionPageStorage? storage, long bytes, string sha)
    {
        if (storage is {} encoded)
        {
            byte[] data;
            try { data = ActionPageCodec.Read(path, encoded, checked((int)bytes), sha); }
            catch (InvalidDataException) { throw new InvalidDataException("IndexReferenceInvalid"); }
            // Validate the original UTF-8 before checking the five identity fields.
            JsonDocument doc;
            try { ValidateNoDuplicateKeysUtf8(data); doc = JsonDocument.Parse(data); }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            { throw new InvalidDataException("InvalidJsonContent"); }
            using (doc)
            {
                if (doc.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("InvalidJsonContent");
                if (expected.GameId is null || expected.LoadId is null) throw new InvalidDataException("IndexReferenceInvalid");
                try { ActionPageCodec.CheckIdentity(doc.RootElement, checked((int)expected.Seat), checked((int)expected.Turn),
                    checked((int)expected.Frame), expected.GameId, expected.LoadId); }
                catch (Exception ex) when (ex is InvalidDataException or OverflowException)
                { throw new InvalidDataException("IndexReferenceInvalid"); }
            }
            return;
        }
        var avDoc = ReadStrictJsonObjectStrict(path);
        if (avDoc["Meta"] is not JsonObject avMeta ||
            !ScenarioJson.IsExactInt(avMeta["EmpireIndex"], out long ms) || expected.Seat != ms ||
            !ScenarioJson.IsExactInt(avMeta["Turn"], out long mtt) || expected.Turn != mtt ||
            !ScenarioJson.IsExactInt(avMeta["SandboxFrame"], out long mf) || expected.Frame != mf ||
            (!string.IsNullOrEmpty(expected.GameId) && ScenarioJson.GetStrOrNull(avMeta, "GameId") != expected.GameId) ||
            (!string.IsNullOrEmpty(expected.LoadId) && ScenarioJson.GetStrOrNull(avMeta, "LoadId") != expected.LoadId))
            throw new InvalidDataException("IndexReferenceInvalid");
    }

    private static void ValidateSealedRunContent(string root,
                                                 Dictionary<string, string> inventory,
                                                 JsonObject manifest,
                                                 bool zeroTurnPause,
                                                 bool checkFolderName = true)
    {
        // 1. RunId identity check against source folder name (no timestamp exemption: F04) & optional native_scoreboard.
        string runId = ScenarioJson.GetStrOrNull(manifest, "RunId") ?? string.Empty;
        string folderName = Path.GetFileName(root);
        if (checkFolderName && !string.Equals(folderName, runId, StringComparison.Ordinal))
            throw new InvalidDataException("IdentityMismatch");
        if (inventory.ContainsKey("native_scoreboard.json"))
        {
            JsonObject sb = ReadStrictJsonObjectStrict(Path.Combine(root, "native_scoreboard.json"));
            string? sbRunId = ScenarioJson.GetStrOrNull(sb, "RunId");
            if (!string.IsNullOrWhiteSpace(sbRunId) && !string.Equals(sbRunId, runId, StringComparison.Ordinal))
                throw new InvalidDataException("IdentityMismatch");
        }

        // 2. Strict scenario_reference.json parse + required non-empty player roster extraction (G05).
        JsonObject refDoc = ReadStrictJsonObjectStrict(Path.Combine(root, "scenario_reference.json"));
        var players = new HashSet<int>();
        if (refDoc["Players"] is not JsonArray pArr || pArr.Count == 0)
            throw new InvalidDataException("InvalidJsonContent");
        foreach (JsonNode? pn in pArr)
        {
            if (!ScenarioJson.IsExactInt(pn, out long s) || s < 0 || s > int.MaxValue || !players.Add((int)s))
                throw new InvalidDataException("InvalidJsonContent");
        }
        int expectedOpenTurn = ScenarioJson.IsExactInt(refDoc["Turn"], out long rt) && rt >= 0
            ? (int)rt
            : (ScenarioJson.IsExactInt(manifest["FirstRecordedTurn"], out long ft) && ft >= 0 ? (int)ft : 0);
        bool hasExpectedOpenTurn = ScenarioJson.IsExactInt(refDoc["Turn"], out _) || ScenarioJson.IsExactInt(manifest["FirstRecordedTurn"], out _);

        // 3. Strict JSONL parsing for all required/present ledgers + manifest-count reconciliation (F04).
        bool packed = PackedArchive(manifest, refDoc);
        var ledgerCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        List<JsonObject>? indexRows = null;
        List<JsonObject>? metricRows = null;
        foreach (string rel in ValidatedJsonlLedgers)
        {
            if (!inventory.ContainsKey(rel))
            {
                if (zeroTurnPause && rel == "turn_metrics.jsonl") continue;
                throw new InvalidDataException("MissingRequiredFile");
            }
            string ledgerPath = Path.Combine(root, rel);
            var rows = packed && rel == "action_view_index.jsonl" ? ReadPackedIndex(ledgerPath) : ReadStrictJsonlStrict(ledgerPath);
            ledgerCounts[rel] = rows.Count;
            if (rel == "action_view_index.jsonl") indexRows = rows;
            if (rel == "turn_metrics.jsonl") metricRows = rows;
        }
        bool hasCompletedTurns = ScenarioJson.IsExactInt(manifest["TotalTurnsCompleted"], out long done) && done > 0;
        int aaCount = ledgerCounts.TryGetValue("action_audit.jsonl", out int aac) ? aac : 0;
        int llmCount = ledgerCounts.TryGetValue("llm_calls.jsonl", out int llc) ? llc : 0;
        int tcCount = ledgerCounts.TryGetValue("tool_calls.jsonl", out int tcc) ? tcc : 0;
        int tmCount = ledgerCounts.TryGetValue("turn_metrics.jsonl", out int tmc) ? tmc : 0;
        if (ScenarioJson.IsExactInt(manifest["TotalCommandsExecuted"], out long tCmd))
        {
            if (tCmd > 0 && aaCount == 0) throw new InvalidDataException("EmptyRequiredLedger");
            if (tCmd >= 0 && tCmd != aaCount) throw new InvalidDataException("CountMismatch");
        }
        else if (hasCompletedTurns && aaCount == 0) throw new InvalidDataException("EmptyRequiredLedger");
        if (ScenarioJson.IsExactInt(manifest["TotalLlmCalls"], out long tLlm))
        {
            if (tLlm > 0 && llmCount == 0) throw new InvalidDataException("EmptyRequiredLedger");
            if (tLlm >= 0 && tLlm != llmCount) throw new InvalidDataException("CountMismatch");
        }
        if (ScenarioJson.IsExactInt(manifest["TotalToolCalls"], out long tTool))
        {
            if (tTool > 0 && tcCount == 0) throw new InvalidDataException("EmptyRequiredLedger");
            if (tTool >= 0 && tTool != tcCount) throw new InvalidDataException("CountMismatch");
        }
        if (hasCompletedTurns && tmCount == 0) throw new InvalidDataException("EmptyRequiredLedger");
        if ((aaCount > 0 || hasCompletedTurns) && (indexRows == null || indexRows.Count == 0))
            throw new InvalidDataException("EmptyRequiredLedger");

        // 4. action_view_index.jsonl strict integrity (G05): all 9 keys, contiguous Seq 1..N,
        // canonical non-dedup path, registered dedup source, avMeta GameId/LoadId match, and zero orphans.
        string? refGid = ScenarioJson.GetStrOrNull(refDoc, "GameId");
        string? manGid = ScenarioJson.GetStrOrNull(manifest, "GameId");
        string? expectedGid = !string.IsNullOrEmpty(refGid) ? refGid : manGid;
        string? refLid = ScenarioJson.GetStrOrNull(refDoc, "LoadId");
        string? manLid = ScenarioJson.GetStrOrNull(manifest, "LastLoadId");
        string? expectedExactLid = (!string.IsNullOrEmpty(refLid) && !string.IsNullOrEmpty(manLid) && string.Equals(refLid, manLid, StringComparison.Ordinal))
            ? refLid : null;
        if (indexRows != null)
        {
            var lengths = new Dictionary<string, long>(StringComparer.Ordinal);
            var avMetaCache = new Dictionary<string, IndexedViewMeta>(StringComparer.Ordinal);
            var claimedSlots = new HashSet<string>(StringComparer.Ordinal);
            var registeredBySeatSha = new Dictionary<(long Seat, string ShaLower), string>();
            var indexedPaths = new HashSet<string>(StringComparer.Ordinal);
            long prevSeq = 0;
            foreach (JsonObject row in indexRows)
            {
                bool isFullSchema = row.ContainsKey("Seq") || row.ContainsKey("RelativePath") ||
                                    row.ContainsKey("Sha256") || row.ContainsKey("Bytes") ||
                                    row.ContainsKey("Stage") || row.ContainsKey("SandboxFrame") ||
                                    row.ContainsKey("Deduplicated") || row.ContainsKey("Seat");
                if (!isFullSchema)
                {
                    if (packed || row.Any(p => p.Key.Equals("StoredBytes", StringComparison.OrdinalIgnoreCase) ||
                        p.Key.Equals("StoredSha256", StringComparison.OrdinalIgnoreCase)))
                        throw new InvalidDataException("IndexReferenceInvalid");
                    continue;
                }
                long expectedSeq = prevSeq + 1;
                string? relPath = ScenarioJson.GetStrOrNull(row, "RelativePath");
                string? sha = ScenarioJson.GetStrOrNull(row, "Sha256");
                string? stage = ScenarioJson.GetStrOrNull(row, "Stage");
                if (packed && (stage is not { Length: > 0 } ||
                    stage.Any(c => c is not (>= 'a' and <= 'z' or >= '0' and <= '9' or '_')) ||
                    row.Select(p=>p.Key.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != row.Count))
                    throw new InvalidDataException("IndexReferenceInvalid");
                if (string.IsNullOrEmpty(relPath) || string.IsNullOrEmpty(sha) || !ScenarioJson.IsHex64(sha, upperOnly: false) ||
                    string.IsNullOrWhiteSpace(stage))
                    throw new InvalidDataException("IndexReferenceInvalid");
                if (!row.ContainsKey("Seq") || !ScenarioJson.IsExactInt(row["Seq"], out long seq) || seq <= prevSeq || seq != expectedSeq)
                    throw new InvalidDataException("IndexReferenceInvalid");
                prevSeq = seq;
                if (!row.ContainsKey("Turn") || !ScenarioJson.IsExactInt(row["Turn"], out long rtt) || rtt < 0)
                    throw new InvalidDataException("IndexReferenceInvalid");
                if (!row.ContainsKey("Seat") || !ScenarioJson.IsExactInt(row["Seat"], out long rs) || rs < 0)
                    throw new InvalidDataException("IndexReferenceInvalid");
                if (!row.ContainsKey("SandboxFrame") || !ScenarioJson.IsExactInt(row["SandboxFrame"], out long rf) || rf < 0)
                    throw new InvalidDataException("IndexReferenceInvalid");
                if (!row.ContainsKey("Bytes") || !ScenarioJson.IsExactInt(row["Bytes"], out long declBytes) || declBytes <= 0)
                    throw new InvalidDataException("IndexReferenceInvalid");
                if (!row.TryGetPropertyValue("Deduplicated", out JsonNode? dn) || dn is not JsonValue djv || !djv.TryGetValue(out bool isDedup))
                    throw new InvalidDataException("IndexReferenceInvalid");

                string norm = relPath.Replace('\\', '/');
                if (!IsSafeArchiveRelPath(norm) || !norm.StartsWith("action_views/", StringComparison.Ordinal) ||
                    !inventory.TryGetValue(norm, out string? invEntry))
                    throw new InvalidDataException("IndexReferenceInvalid");
                ActionPageStorage? storage;
                try { storage = ActionPageCodec.Parse(JsonSerializer.SerializeToElement(row)); }
                catch (InvalidDataException) { throw new InvalidDataException("IndexReferenceInvalid"); }
                if (storage.HasValue != packed || (packed && norm != relPath))
                    throw new InvalidDataException("IndexReferenceInvalid");

                // The inventory represents physical files. Reused index rows still
                // have to agree with the original page's byte length and identity.
                string[] invParts = invEntry.Split('|');
                if (invParts.Length < 3 || !long.TryParse(invParts[invParts.Length - 2], NumberStyles.None, CultureInfo.InvariantCulture, out long diskBytes) ||
                    (storage?.StoredBytes ?? declBytes) != diskBytes ||
                    (packed && !string.Equals(invParts[0], norm, StringComparison.Ordinal)))
                    throw new InvalidDataException("IndexReferenceInvalid");
                string gotHash = invParts[invParts.Length - 1];
                if (!string.Equals(gotHash, storage?.StoredSha256 ?? sha, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("IndexReferenceInvalid");

                string shaLower = sha.ToLowerInvariant();
                if (!isDedup)
                {
                    string expectedNorm = string.Format(CultureInfo.InvariantCulture, "action_views/T{0:D4}_E{1}_seq{2:D4}_{3}", rtt, rs, seq, stage)
                        + ActionPageCodec.Suffix(packed);
                    if (!string.Equals(norm, expectedNorm, StringComparison.Ordinal) || !claimedSlots.Add(norm))
                        throw new InvalidDataException("IndexReferenceInvalid");
                    if (!registeredBySeatSha.TryAdd((rs, shaLower), norm) && packed)
                        throw new InvalidDataException("IndexReferenceInvalid");
                    lengths.Add(norm, declBytes);
                }
                else
                {
                    if (!registeredBySeatSha.TryGetValue((rs, shaLower), out string? priorNorm) ||
                        !string.Equals(priorNorm, norm, StringComparison.Ordinal) || lengths[norm] != declBytes)
                        throw new InvalidDataException("IndexReferenceInvalid");
                }
                indexedPaths.Add(norm);

                var expected = new IndexedViewMeta(rs, rtt, rf, expectedGid, expectedExactLid);
                if (avMetaCache.TryGetValue(norm, out var prior))
                {
                    if (prior != expected) throw new InvalidDataException("IndexReferenceInvalid");
                }
                else
                {
                    ValidateActionViewMeta(Path.Combine(root, norm.Replace('/', Path.DirectorySeparatorChar)),
                        expected, storage, declBytes, sha);
                    avMetaCache.Add(norm, expected);
                }
            }
            foreach (string k in inventory.Keys)
            {
                if (k.StartsWith("action_views/", StringComparison.OrdinalIgnoreCase) && !indexedPaths.Contains(k))
                    throw new InvalidDataException("IndexReferenceInvalid");
            }
        }

        // 5. Canonical opening path regex, gzip integrity + Meta.{Turn,EmpireIndex}, and seat coverage.
        var openingSeatsByTurn = new Dictionary<int, HashSet<int>>();
        var foundViewFiles = inventory.Keys
            .Where(k => k.StartsWith("turns/", StringComparison.OrdinalIgnoreCase) &&
                        k.EndsWith("/human_view.json.gz", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (foundViewFiles.Count == 0)
            throw new InvalidDataException("MissingOpening");

        foreach (string rel in foundViewFiles)
        {
            Match m = CanonicalOpeningRegex.Match(rel);
            if (!m.Success ||
                !int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int pathTurn) ||
                !int.TryParse(m.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int pathSeat))
                throw new InvalidDataException("InvalidOpeningPath");

            byte[] plain = DecompressGzipBounded(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
            JsonObject viewDoc = ParseStrictObjectBytes(plain, "InvalidGzip");
            if (viewDoc["Meta"] is not JsonObject meta)
                throw new InvalidDataException("InvalidGzip");
            if (!ScenarioJson.IsExactInt(meta["Turn"], out long mt) || mt != pathTurn ||
                !ScenarioJson.IsExactInt(meta["EmpireIndex"], out long ms) || ms != pathSeat)
                throw new InvalidDataException("OpeningIdentityMismatch");
            if (meta.ContainsKey("SandboxFrame") && (!ScenarioJson.IsExactInt(meta["SandboxFrame"], out long sf) || sf < 0))
                throw new InvalidDataException("OpeningIdentityMismatch");
            string? mGid = ScenarioJson.GetStrOrNull(meta, "GameId");
            string? mLid = ScenarioJson.GetStrOrNull(meta, "LoadId");
            if (!string.IsNullOrEmpty(refGid) && (string.IsNullOrEmpty(mGid) || !string.Equals(refGid, mGid, StringComparison.Ordinal)))
                throw new InvalidDataException("OpeningIdentityMismatch");
            if (!string.IsNullOrEmpty(refLid) && (string.IsNullOrEmpty(mLid) || !string.Equals(refLid, mLid, StringComparison.Ordinal)))
                throw new InvalidDataException("OpeningIdentityMismatch");

            if (!openingSeatsByTurn.TryGetValue(pathTurn, out HashSet<int>? seats))
            {
                seats = new HashSet<int>();
                openingSeatsByTurn[pathTurn] = seats;
            }
            seats.Add(pathSeat);
        }

        if (players.Count > 0)
        {
            int targetTurn = hasExpectedOpenTurn ? expectedOpenTurn : openingSeatsByTurn.Keys.Min();
            if (!openingSeatsByTurn.TryGetValue(targetTurn, out HashSet<int>? seenSeats) ||
                !players.All(s => seenSeats.Contains(s)))
                throw new InvalidDataException("MissingSeatOpening");

            // F04/G05: require valid FirstRecordedTurn..LastRecordedTurn whenever not zero-turn pause,
            // and require every alive seat's opening human_view.json.gz across that range.
            bool hasFirst = ScenarioJson.IsExactInt(manifest["FirstRecordedTurn"], out long fTurn) && fTurn >= 0;
            bool hasLast = ScenarioJson.IsExactInt(manifest["LastRecordedTurn"], out long lTurn) && lTurn >= 0;
            if ((!zeroTurnPause || hasCompletedTurns) && (!hasFirst || !hasLast || lTurn < fTurn))
                throw new InvalidDataException("InvalidJsonContent");
            if (hasFirst && hasLast && lTurn >= fTurn && (lTurn - fTurn) <= 2000)
            {
                var deadFromTurn = CollectEliminatedSeatTurns(metricRows);
                for (int t = (int)fTurn; t <= (int)lTurn; t++)
                {
                    openingSeatsByTurn.TryGetValue(t, out HashSet<int>? tSeats);
                    foreach (int s in players)
                    {
                        if (deadFromTurn.TryGetValue(s, out int dt) && t >= dt) continue;
                        if (tSeats == null || !tSeats.Contains(s))
                            throw new InvalidDataException("MissingSeatOpening");
                    }
                }
            }
        }
    }

    private static Dictionary<int, int> CollectEliminatedSeatTurns(List<JsonObject>? metricRows)
    {
        var deadFrom = new Dictionary<int, int>();
        var aliveByTurnSeat = new Dictionary<(int Turn, int Seat), bool>();
        if (metricRows == null) return deadFrom;

        void RecordAlive(int turn, int seat, bool alive)
        {
            if (aliveByTurnSeat.TryGetValue((turn, seat), out bool prev) && prev != alive)
                throw new InvalidDataException("InvalidJsonContent");
            aliveByTurnSeat[(turn, seat)] = alive;
            if (!alive && (!deadFrom.TryGetValue(seat, out int dt) || turn < dt))
                deadFrom[seat] = turn;
        }

        void ReadEmpiresArray(JsonArray emps, int turn)
        {
            var seenInArr = new HashSet<int>();
            foreach (JsonNode? n in emps)
            {
                if (n is not JsonObject eo ||
                    !ScenarioJson.IsExactInt(eo["EmpireIndex"], out long es) || es < 0 || es > int.MaxValue ||
                    !seenInArr.Add((int)es))
                    throw new InvalidDataException("InvalidJsonContent");
                if (eo.TryGetPropertyValue("IsAlive", out JsonNode? al) && al is JsonValue ajv && ajv.TryGetValue(out bool alive))
                    RecordAlive(turn, (int)es, alive);
            }
        }

        foreach (JsonObject row in metricRows)
        {
            bool hasRowTurn = ScenarioJson.IsExactInt(row["Turn"], out long rt) && rt >= 0 && rt <= int.MaxValue;
            int rTurn = hasRowTurn ? (int)rt : 0;
            if (row["Empires"] is JsonArray emps)
            {
                if (!hasRowTurn) throw new InvalidDataException("InvalidJsonContent");
                ReadEmpiresArray(emps, rTurn);
            }
            if (row["Following"] is JsonObject fol && fol["Empires"] is JsonArray fEmps)
            {
                if (!ScenarioJson.IsExactInt(fol["Turn"], out long ft) || ft < 0 || ft > int.MaxValue)
                    throw new InvalidDataException("InvalidJsonContent");
                ReadEmpiresArray(fEmps, (int)ft);
            }
            foreach (string key in new[] { "SeatEliminations", "EliminatedSeats" })
            {
                if (row[key] is JsonArray elims)
                {
                    foreach (JsonNode? n in elims)
                    {
                        if (n is not JsonObject eo ||
                            !ScenarioJson.IsExactInt(eo["Seat"], out long es) || es < 0 || es > int.MaxValue ||
                            !ScenarioJson.IsExactInt(eo["Turn"], out long et) || et < 0 || et > int.MaxValue)
                            throw new InvalidDataException("InvalidJsonContent");
                        if (hasRowTurn && (int)et != rTurn)
                            throw new InvalidDataException("InvalidJsonContent");
                        if (eo.ContainsKey("Frame") && (!ScenarioJson.IsExactInt(eo["Frame"], out long ef) || ef < 0))
                            throw new InvalidDataException("InvalidJsonContent");
                        RecordAlive((int)et, (int)es, false);
                    }
                }
            }
        }

        foreach (var kv in aliveByTurnSeat)
        {
            if (kv.Value && deadFrom.TryGetValue(kv.Key.Seat, out int dt) && kv.Key.Turn >= dt)
                throw new InvalidDataException("InvalidJsonContent");
        }
        return deadFrom;
    }

    private static bool IsSafeArchiveRelPath(string rel)
    {
        if (rel.Length == 0 || rel[0] == '/' || rel.IndexOf(':') >= 0 || rel.IndexOf('\0') >= 0)
            return false;
        foreach (string seg in rel.Split('/'))
            if (seg.Length == 0 || seg == "." || seg == "..") return false;
        return true;
    }

    private static JsonObject ReadStrictJsonObjectStrict(string path) =>
        ParseStrictObjectBytes(File.ReadAllBytes(path), "InvalidJsonContent");

    private static List<JsonObject> ReadStrictJsonlStrict(string path)
    {
        byte[] raw = File.ReadAllBytes(path);
        if (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF)
            throw new InvalidDataException("InvalidJsonContent");
        string text;
        try { text = ScenarioJson.Utf8NoBom.GetString(raw); }
        catch (System.Text.DecoderFallbackException) { throw new InvalidDataException("InvalidJsonContent"); }

        var rows = new List<JsonObject>();
        string[] lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].TrimEnd('\r');
            if (line.Length == 0) continue;
            byte[] lineBytes = ScenarioJson.Utf8NoBom.GetBytes(line);
            rows.Add(ParseStrictObjectBytes(lineBytes, "InvalidJsonContent"));
        }
        return rows;
    }

    private static JsonObject ParseStrictObjectBytes(byte[] utf8, string errorCode)
    {
        if (utf8.Length >= 3 && utf8[0] == 0xEF && utf8[1] == 0xBB && utf8[2] == 0xBF)
            throw new InvalidDataException(errorCode);
        try
        {
            ValidateNoDuplicateKeysUtf8(utf8);
            JsonNode? node = JsonNode.Parse(utf8);
            if (node is not JsonObject obj) throw new InvalidDataException(errorCode);
            return obj;
        }
        catch (JsonException)
        {
            throw new InvalidDataException(errorCode);
        }
    }

    private static void ValidateNoDuplicateKeysUtf8(ReadOnlySpan<byte> utf8)
    {
        var reader = new Utf8JsonReader(utf8, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Disallow });
        var stack = new Stack<HashSet<string>?>();
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.StartObject)
                stack.Push(new HashSet<string>(StringComparer.Ordinal));
            else if (reader.TokenType == JsonTokenType.StartArray)
                stack.Push(null);
            else if (reader.TokenType is JsonTokenType.EndObject or JsonTokenType.EndArray)
                stack.Pop();
            else if (reader.TokenType == JsonTokenType.PropertyName && stack.Count > 0 && stack.Peek() is HashSet<string> keys)
            {
                string prop = reader.GetString() ?? string.Empty;
                if (!keys.Add(prop)) throw new InvalidDataException("InvalidJsonContent");
            }
        }
    }

    private static byte[] DecompressGzipBounded(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var gz = new GZipStream(fs, CompressionMode.Decompress);
            using var ms = new MemoryStream();
            var buf = new byte[65536];
            long total = 0;
            while (true)
            {
                int read = gz.Read(buf, 0, buf.Length);
                if (read <= 0) break;
                total += read;
                if (total > MaxDecompressedViewBytes) throw new InvalidDataException("InvalidGzip");
                ms.Write(buf, 0, read);
            }
            return ms.ToArray();
        }
        catch (InvalidDataException)
        {
            throw new InvalidDataException("InvalidGzip");
        }
    }
}
