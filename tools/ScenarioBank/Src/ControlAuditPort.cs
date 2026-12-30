using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/control_audit.py (Block IV):
/// cross-checks one experiment's opening views, player decisions, and ready orders.
/// </summary>
public static class ControlAuditPort
{
    private static readonly Regex Hex64Upper = new(@"\A[0-9A-F]{64}\z", RegexOptions.CultureInvariant);

    public sealed record ControlReport(
        string Mode,
        int ControlledOpenings,
        int VerifiedSeatViews,
        int RequiredSeatTurns,
        int ExplicitReadyOrders,
        bool AllMajorSeatsSelected,
        bool? ProviderToolsLinked,
        Dictionary<string, int> Discrepancies,
        bool ControlEvidenceComplete);

    public static string Sha256Upper(byte[] data) => Convert.ToHexString(SHA256.HashData(data));
    public static string Sha256Upper(string text) => Sha256Upper(Encoding.UTF8.GetBytes(text));

    public static bool IsSymlink(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) return false;
        string full = Path.GetFullPath(path);
        if (string.Equals(full, Path.GetPathRoot(full), StringComparison.OrdinalIgnoreCase)) return false;
        if ((File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0) return true;
        FileSystemInfo? target = Directory.Exists(full)
            ? Directory.ResolveLinkTarget(full, true)
            : File.ResolveLinkTarget(full, true);
        return target != null;
    }

    public static byte[] ReadSharedBytes(string path)
    {
        if (IsSymlink(path)) throw new InvalidDataException("indirect operator evidence");
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        using var ms = new MemoryStream();
        fs.CopyTo(ms);
        return ms.ToArray();
    }

    public static JsonDocument ParseStrict(byte[] raw) => ParseStrictExact(raw, allowLeadingBom: true);

    internal static JsonDocument ParseStrictExact(ReadOnlySpan<byte> raw, bool allowLeadingBom)
    {
        if (allowLeadingBom && raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF)
            raw = raw.Slice(3);
        ValidateNoDuplicateKeys(raw);
        return JsonDocument.Parse(raw.ToArray());
    }

    public static JsonDocument ReadJson(string path) => ParseStrict(ReadSharedBytes(path));

    public static JsonDocument ReadManifestShared(string path)
    {
        if (Path.GetFileName(path) != "match_manifest.json")
            throw new InvalidDataException("Expected a match manifest.");
        return ReadJson(path);
    }

    private static void ValidateNoDuplicateKeys(ReadOnlySpan<byte> utf8)
    {
        var reader = new Utf8JsonReader(utf8, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Disallow });
        var stack = new Stack<HashSet<string>?>();
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.StartObject)
                stack.Push(new HashSet<string>(StringComparer.Ordinal));
            else if (reader.TokenType == JsonTokenType.StartArray)
                stack.Push(null);
            else if (reader.TokenType == JsonTokenType.EndObject || reader.TokenType == JsonTokenType.EndArray)
                stack.Pop();
            else if (reader.TokenType == JsonTokenType.PropertyName && stack.Count > 0 && stack.Peek() is HashSet<string> keys)
            {
                string prop = reader.GetString() ?? string.Empty;
                if (!keys.Add(prop)) throw new InvalidDataException("duplicate property in player evidence");
            }
        }
    }

    public static bool JsonEqual(JsonElement a, JsonElement b)
    {
        if (a.ValueKind != b.ValueKind) return false;
        switch (a.ValueKind)
        {
            case JsonValueKind.Object:
                var mapA = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
                foreach (var p in a.EnumerateObject()) mapA[p.Name] = p.Value;
                int countB = 0;
                foreach (var p in b.EnumerateObject())
                {
                    countB++;
                    if (!mapA.TryGetValue(p.Name, out var va) || !JsonEqual(va, p.Value)) return false;
                }
                return countB == mapA.Count;
            case JsonValueKind.Array:
                var aa = a.EnumerateArray().ToArray();
                var bb = b.EnumerateArray().ToArray();
                if (aa.Length != bb.Length) return false;
                for (int i = 0; i < aa.Length; i++) if (!JsonEqual(aa[i], bb[i])) return false;
                return true;
            case JsonValueKind.String: return string.Equals(a.GetString(), b.GetString(), StringComparison.Ordinal);
            case JsonValueKind.Number:
                if (a.TryGetDecimal(out decimal da) && b.TryGetDecimal(out decimal db)) return da == db;
                return string.Equals(a.GetRawText(), b.GetRawText(), StringComparison.Ordinal);
            case JsonValueKind.True:
            case JsonValueKind.False:
            case JsonValueKind.Null:
            default: return true;
        }
    }

    private static bool TryStr(JsonElement e, string key, out string val)
    {
        val = string.Empty;
        if (!e.TryGetProperty(key, out var p)) return false;
        if (p.ValueKind == JsonValueKind.Null) return true;
        if (p.ValueKind != JsonValueKind.String) return false;
        val = p.GetString() ?? string.Empty;
        return true;
    }

    private static bool TryInt(JsonElement e, string key, out int val)
    {
        val = 0;
        return e.TryGetProperty(key, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out val);
    }

    private static bool TryBool(JsonElement e, string key, out bool val)
    {
        val = false;
        if (!e.TryGetProperty(key, out var p)) return false;
        if (p.ValueKind == JsonValueKind.True) { val = true; return true; }
        if (p.ValueKind == JsonValueKind.False) { val = false; return true; }
        return false;
    }

    private static bool NonEmptyStrIs(JsonElement e, string key, string? expected) => !string.IsNullOrEmpty(expected) && e.TryGetProperty(key, out var p) && p.ValueKind == JsonValueKind.String && p.GetString() == expected;
    private static bool IsTruthyJson(JsonElement e) => e.ValueKind switch { JsonValueKind.True => true, JsonValueKind.Array => e.GetArrayLength() > 0, JsonValueKind.Object => e.EnumerateObject().Any(), JsonValueKind.String => !string.IsNullOrEmpty(e.GetString()), JsonValueKind.Number => e.GetRawText().Split('e', 'E')[0].Any(c => c is >= '1' and <= '9'), _ => false };
    private static bool BoolIs(JsonElement e, string key, bool expected) => TryBool(e, key, out bool v) && v == expected;
    private static bool StrIs(JsonElement e, string key, string expected) => TryStr(e, key, out string v) && v == expected;
    private static bool IntIs(JsonElement e, string key, int expected) => TryInt(e, key, out int v) && v == expected;

    private static List<int> IntList(JsonElement arr) => arr.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Number && x.TryGetInt32(out int v) ? v : throw new InvalidDataException("non_int")).ToList();

    public static string ToolDigest(JsonElement row)
    {
        var sb = new StringBuilder(192);
        foreach (string key in new[] { "ToolCallId", "ToolName", "ArgumentsJson" })
        {
            if (!TryStr(row, key, out string v)) throw new InvalidDataException("missing_tool_digest_field");
            sb.Append(Sha256Upper(v));
        }
        return Sha256Upper(sb.ToString());
    }

    public static bool CheckCalls(IReadOnlyList<JsonElement> calls, IReadOnlyList<JsonElement> tools)
    {
        var byId = new Dictionary<int, (JsonElement Call, Dictionary<string, int> Counts)>();
        foreach (var c in calls)
        {
            if (!TryInt(c, "CallSequence", out int seq) || seq <= 0 || byId.ContainsKey(seq)) return false;
            if (!c.TryGetProperty("ReturnedToolDigests", out var rtd) || rtd.ValueKind != JsonValueKind.Array) return false;
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var d in rtd.EnumerateArray())
            {
                if (d.ValueKind != JsonValueKind.String) return false;
                string ds = d.GetString() ?? string.Empty;
                if (!Hex64Upper.IsMatch(ds)) return false;
                counts[ds] = counts.TryGetValue(ds, out int prev) ? prev + 1 : 1;
            }
            byId[seq] = (c, counts);
        }
        if (byId.Count != calls.Count) return false;
        for (int s = 1; s <= calls.Count; s++) if (!byId.ContainsKey(s)) return false;
        foreach (var t in tools)
        {
            if (!TryInt(t, "ProviderCallSequence", out int seq) || !byId.TryGetValue(seq, out var slot)) return false;
            var c = slot.Call;
            if (!BoolIs(c, "Succeeded", true)) return false;
            foreach (string k in new[] { "Turn", "EmpireIndex", "Round" })
                if (!TryInt(t, k, out int tv) || !TryInt(c, k, out int cv) || tv != cv) return false;
            if (BoolIs(t, "Succeeded", true) && !BoolIs(c, "ParseSucceeded", true)) return false;
            string digest = ToolDigest(t);
            if (!slot.Counts.TryGetValue(digest, out int rem) || rem < 1) return false;
            slot.Counts[digest] = rem - 1;
        }
        return byId.Values.All(x => x.Counts.Values.All(v => v == 0));
    }

    public static Dictionary<int, string> InspectTurn(JsonElement proof, JsonElement reference, JsonElement manifest, JsonElement observation)
    {
        var config = proof.GetProperty("Config");
        int count = manifest.GetProperty("NumberOfMajorEmpires").GetInt32();
        var players = IntList(reference.GetProperty("Players")).ToHashSet();
        var ctrl = proof.GetProperty("Control").EnumerateArray().ToArray();
        var emps = observation.GetProperty("Empires").EnumerateArray().ToArray();
        int turn = observation.GetProperty("Turn").GetInt32();
        int openFrame = observation.GetProperty("OpeningFrame").GetInt32();
        bool reqManual = reference.GetProperty("RequireManualBattles").GetBoolean();
        bool ok = IntIs(proof, "Schema", 1) && StrIs(proof, "Mode", "IndependentPlayerOpening") &&
            NonEmptyStrIs(proof, "PreparationId", reference.GetProperty("Id").GetString()) &&
            NonEmptyStrIs(proof, "RunId", manifest.GetProperty("RunId").GetString()) &&
            NonEmptyStrIs(proof, "GameId", reference.GetProperty("GameId").GetString()) &&
            NonEmptyStrIs(manifest, "GameId", reference.GetProperty("GameId").GetString()) &&
            NonEmptyStrIs(proof, "LoadId", reference.GetProperty("LoadId").GetString()) &&
            NonEmptyStrIs(manifest, "LastLoadId", reference.GetProperty("LoadId").GetString()) &&
            IntIs(proof, "Turn", turn) && IntIs(proof, "SandboxFrame", openFrame) &&
            TryInt(proof, "BarrierFrame", out int bf) && bf >= openFrame && openFrame >= 0 &&
            IntIs(proof, "NumberOfMajorEmpires", count) &&
            JsonEqual(proof.GetProperty("Modules"), reference.GetProperty("Build").GetProperty("Game")) &&
            BoolIs(proof, "RequireModelDecisions", true) && BoolIs(proof, "BarrierEnabled", true) &&
            BoolIs(config, "Enabled", true) && BoolIs(config, "SuppressNativeAiBrainOnLlmEmpires", true) &&
            BoolIs(config, "HoldTurnUntilLlmReady", true) && BoolIs(config, "AutoDelegateActiveBattlesOnEndTurn", false) &&
            BoolIs(config, "RequireManualBattles", reqManual) &&
            (!reqManual || BoolIs(config, "EnableTacticalBattles", true)) &&
            IntList(config.GetProperty("LlmControlledEmpireIndices")).OrderBy(x => x).SequenceEqual(players.OrderBy(x => x)) &&
            ctrl.Select(x => x.GetProperty("EmpireIndex").GetInt32()).OrderBy(x => x).SequenceEqual(Enumerable.Range(0, count)) &&
            emps.Select(x => x.GetProperty("EmpireIndex").GetInt32()).OrderBy(x => x).SequenceEqual(Enumerable.Range(0, count));
        if (!ok) throw new InvalidDataException("missing or mismatched controller receipt");

        var before = emps.ToDictionary(r => r.GetProperty("EmpireIndex").GetInt32(), r => r.GetProperty("IsAlive").GetBoolean());
        var living = new HashSet<int>();
        foreach (var entry in ctrl)
        {
            if (!TryInt(entry, "EmpireIndex", out int i) || !TryBool(entry, "IsAlive", out bool alive) || alive != before[i] ||
                !BoolIs(entry, "IsLlmControlled", players.Contains(i)) ||
                !TryInt(entry, "SuppressedAiBrainRunCount", out int sc) || sc < 0 ||
                !TryInt(entry, "BlockedOrderEmpireReadyCount", out int bc) || bc < 0)
                throw new InvalidDataException("incorrect seat assignment");
            if (players.Contains(i) && before[i])
            {
                if (!BoolIs(entry, "HasSubmittedEndTurnForCurrentTurn", false) || !BoolIs(entry, "IsEngineReady", false))
                    throw new InvalidDataException("already-ready seat in independent opening");
                living.Add(i);
            }
        }
        var rawHashes = proof.GetProperty("ArchiveSeatSha256").EnumerateArray().ToArray();
        var hashes = new Dictionary<int, string>();
        foreach (var k in rawHashes)
        {
            string sv = k.GetProperty("Sha256").ValueKind == JsonValueKind.String ? (k.GetProperty("Sha256").GetString() ?? string.Empty) : string.Empty;
            if (!Hex64Upper.IsMatch(sv)) throw new InvalidDataException("incomplete per-seat hashes");
            hashes[k.GetProperty("Seat").GetInt32()] = sv;
        }
        if (living.Count == 0 || hashes.Count != rawHashes.Length || !living.SetEquals(hashes.Keys))
            throw new InvalidDataException("incomplete per-seat hashes");
        return hashes;
    }

    public static bool Decision(string directory, JsonElement reference, int turn, int seat,
        IReadOnlyList<JsonElement> tools, IReadOnlyList<JsonElement> orders)
    {
        string marker = Path.Combine(directory, "session_complete.marker");
        if (!File.Exists(marker) || IsSymlink(marker)) return false;
        using var recDoc = ReadJson(marker);
        var rec = recDoc.RootElement;
        if (!TryStr(rec, "Id", out string idStr) || !Guid.TryParse(idStr, out Guid token) || token == Guid.Empty) return false;
        if (!TryStr(rec, "CallId", out string call) || string.IsNullOrEmpty(call)) return false;
        string attempt = Path.Combine(directory, "session_complete.marker." + token.ToString("N") + ".attempt");
        if (IsSymlink(attempt) || !File.Exists(attempt)) return false;
        using var attDoc = ReadJson(attempt);
        if (!JsonEqual(attDoc.RootElement, rec) ||
            !NonEmptyStrIs(rec, "GameId", reference.GetProperty("GameId").GetString()) ||
            !NonEmptyStrIs(rec, "LoadId", reference.GetProperty("LoadId").GetString()) ||
            !IntIs(rec, "Turn", turn) || !IntIs(rec, "Seat", seat)) return false;
        var gates = tools.Where(t => StrIs(t, "ToolName", "end_turn") && StrIs(t, "ToolCallId", call) &&
            BoolIs(t, "Succeeded", true) && BoolIs(t, "IsEndTurnGate", true)).ToList();
        var readies = orders.Where(o => StrIs(o, "ActionType", "end_turn") && StrIs(o, "ActionId", call)).ToList();
        if (gates.Count != 1 || readies.Count != 1) return false;
        var r = readies[0];
        return StrIs(r, "OrderType", "OrderEmpireReady") && StrIs(r, "PhaseKind", "BarrierRelease") &&
            StrIs(r, "Outcome", "TurnControl") && BoolIs(r, "Succeeded", true) &&
            BoolIs(r, "IsTimeout", false) && StrIs(r, "OrderResponse", "Valid") && StrIs(r, "PostOrderResponse", "Valid");
    }

    public static bool? NativeResult(string runDir)
    {
        using var mDoc = ReadManifestShared(Path.Combine(runDir, "match_manifest.json"));
        var m = mDoc.RootElement;
        bool hasEnd = BoolIs(m, "ConfirmedGameEnd", true) && m.TryGetProperty("GameResult", out var mgr) && mgr.ValueKind == JsonValueKind.Object;
        string sbPath = Path.Combine(runDir, "native_scoreboard.json");
        string grPath = Path.Combine(runDir, "game_result.json");
        if (!hasEnd)
        {
            if (File.Exists(sbPath) || File.Exists(grPath)) throw new InvalidDataException("unexpected final result before native conclusion");
            return false;
        }
        using var refDoc = ReadJson(Path.Combine(runDir, "scenario_reference.json"));
        var reference = refDoc.RootElement;
        if (!File.Exists(sbPath))
        {
            if (reference.GetProperty("FingerprintVersion").GetInt32() < 13) return null;
            throw new InvalidDataException("original native scoreboard missing");
        }
        using var rDoc = ReadJson(grPath);
        using var wDoc = ReadJson(sbPath);
        var r = rDoc.RootElement; var w = wDoc.RootElement;
        int n = m.GetProperty("NumberOfMajorEmpires").GetInt32();
        var board = w.GetProperty("FinalScoreboard");
        var order = board.GetProperty("RankedEmpireIndexes").EnumerateArray().ToArray();
        var scores = board.GetProperty("FinalFamePerEmpireIndex").EnumerateArray().ToArray();
        bool ok = StrIs(m, "Status", "Completed") && (!reference.TryGetProperty("Verified", out var vp) || vp.ValueKind == JsonValueKind.True) && JsonEqual(m.GetProperty("GameResult"), r) && n >= 2 &&
            IntIs(w, "Schema", 1) && StrIs(w, "Mode", "NativeScoreboard") &&
            NonEmptyStrIs(w, "RunId", m.GetProperty("RunId").GetString()) && IntIs(w, "NumberOfMajorEmpires", n) &&
            JsonEqual(w.GetProperty("Modules"), reference.GetProperty("Build").GetProperty("Game")) &&
            NonEmptyStrIs(w, "GameId", reference.GetProperty("GameId").GetString()) &&
            NonEmptyStrIs(r, "GameId", reference.GetProperty("GameId").GetString()) &&
            NonEmptyStrIs(w, "LoadId", reference.GetProperty("LoadId").GetString()) &&
            NonEmptyStrIs(r, "LoadId", reference.GetProperty("LoadId").GetString()) &&
            JsonEqual(w.GetProperty("SandboxFrame"), r.GetProperty("SandboxFrame")) &&
            IntIs(w, "Turn", r.GetProperty("Turn").GetInt32()) &&
            (r.GetProperty("Turn").GetInt32() == reference.GetProperty("Turn").GetInt32() + m.GetProperty("TotalTurnsCompleted").GetInt32() - 1 ||
             r.GetProperty("Turn").GetInt32() == reference.GetProperty("Turn").GetInt32() + m.GetProperty("TotalTurnsCompleted").GetInt32()) &&
            StrIs(w, "EndGameStatus", "EndGame") && StrIs(board, "EndGameStatus", "EndGame") &&
            JsonEqual(r.GetProperty("DefinitionName"), board.GetProperty("DefinitionName")) &&
            JsonEqual(r.GetProperty("TriggeredConditionType"), board.GetProperty("TriggeredConditionType")) &&
            order.All(x => x.ValueKind == JsonValueKind.Number && x.TryGetInt32(out _)) &&
            order.Select(x => x.GetInt32()).OrderBy(x => x).SequenceEqual(Enumerable.Range(0, n)) &&
            scores.Length == n && scores.All(x => x.ValueKind == JsonValueKind.Number && x.TryGetDecimal(out _)) &&
            IntIs(r, "FirstPlaceEmpireIndex", order[0].GetInt32());
        if (ok)
        {
            var standings = r.GetProperty("Standings").EnumerateArray().ToArray();
            ok = standings.Length == n;
            for (int k = 0; ok && k < n; k++)
            {
                int emp = order[k].GetInt32();
                ok = IntIs(standings[k], "Rank", k + 1) && IntIs(standings[k], "EmpireIndex", emp) &&
                     standings[k].GetProperty("FinalFame").TryGetDecimal(out decimal sf) &&
                     scores[emp].TryGetDecimal(out decimal bf) && sf == bf;
            }
        }
        if (ok) ok = AuditPort.VerifyTerminalExtrasJson(m, w, order.Select(x => (long)x.GetInt32()).ToList(), board.GetProperty("FinalFamePerEmpireIndex"), reference.GetProperty("Turn").GetInt32(), r.GetProperty("Turn").GetInt32(), runDir,
            reference.GetProperty("FingerprintVersion").GetInt32(), reference, r);
        if (!ok) throw new InvalidDataException("game result does not match the original score provider");
        return true;
    }

    public static ControlReport Evidence(string runDir, JsonElement manifest, JsonElement reference,
        IReadOnlyList<JsonElement> metrics, IReadOnlyList<JsonElement> calls,
        IReadOnlyList<JsonElement> tools, IReadOnlyList<JsonElement> orders)
    {
        string folder = Path.Combine(runDir, "operator_control");
        string mode = Directory.Exists(folder) ? "Bound" : "Historical";
        var played = metrics.Where(m => BoolIs(m, "Played", true)).ToList();
        var problems = new Dictionary<string, int>(StringComparer.Ordinal);
        void Bump(string k) => problems[k] = problems.TryGetValue(k, out int v) ? v + 1 : 1;
        int startTurn = reference.GetProperty("Turn").GetInt32();
        if (played.Count == 0 || !IntIs(manifest, "TotalTurnsCompleted", played.Count) ||
            !played.Select(m => m.GetProperty("Turn").GetInt32()).SequenceEqual(Enumerable.Range(startTurn, played.Count)))
            Bump("MissingTurnBoundary");
        bool? callLinks = null;
        int fpv = reference.GetProperty("FingerprintVersion").GetInt32();
        if (fpv >= 13) { callLinks = CheckCalls(calls, tools); if (callLinks == false) Bump("ProviderToolMismatch"); }
        if (mode == "Historical" && fpv >= 12) Bump("NoControllerJournal");
        static Dictionary<(int Turn, int Seat), List<JsonElement>> Group(IReadOnlyList<JsonElement> src)
        {
            var map = new Dictionary<(int, int), List<JsonElement>>();
            foreach (var r in src)
            {
                var k = (r.GetProperty("Turn").GetInt32(), r.GetProperty("EmpireIndex").GetInt32());
                if (!map.TryGetValue(k, out var list)) { list = new List<JsonElement>(); map[k] = list; }
                list.Add(r);
            }
            return map;
        }
        var gCalls = Group(calls); var gTools = Group(tools); var gOrders = Group(orders);
        var players = IntList(reference.GetProperty("Players")).ToHashSet();
        var required = new HashSet<(int, int)>();
        int proofCount = 0, decisions = 0, views = 0;
        foreach (var row in played)
        {
            int turn = row.GetProperty("Turn").GetInt32();
            if (!IntIs(row, "RoundCapAutoFinalizedSessions", 0) ||
                (row.TryGetProperty("RoundCapAutoFinalizedEmpires", out var rce) && IsTruthyJson(rce)))
                Bump("AutomaticEnd");
            bool followOk = row.TryGetProperty("Following", out var flw) && flw.ValueKind == JsonValueKind.Object &&
                (IntIs(flw, "Turn", turn + 1) || (StrIs(flw, "Status", "EndGame") && IntIs(flw, "Turn", turn)));
            if (!followOk) Bump("UnconfirmedTransition");
            var hashes = new Dictionary<int, string>();
            if (mode == "Bound")
            {
                using var pDoc = ReadJson(Path.Combine(folder, $"turn_{turn:D4}.json"));
                hashes = InspectTurn(pDoc.RootElement, reference, manifest, row);
                proofCount++;
            }
            int openFrame = row.GetProperty("OpeningFrame").GetInt32();
            foreach (var emp in row.GetProperty("Empires").EnumerateArray())
            {
                int i = emp.GetProperty("EmpireIndex").GetInt32();
                if (!BoolIs(emp, "IsAlive", true) || !players.Contains(i)) continue;
                required.Add((turn, i));
                var cc = gCalls.TryGetValue((turn, i), out var cl) ? cl : new List<JsonElement>();
                var tt = gTools.TryGetValue((turn, i), out var tl) ? tl : new List<JsonElement>();
                var aa = gOrders.TryGetValue((turn, i), out var ol) ? ol : new List<JsonElement>();
                string dir = Path.Combine(runDir, "turns", $"turn_{turn:D4}", $"empire_{i}");
                if (hashes.TryGetValue(i, out string? expectedSha))
                {
                    string gz = Path.Combine(dir, "human_view.json.gz");
                    if (IsSymlink(gz)) throw new InvalidDataException("indirect player view");
                    using var rawFs = new FileStream(gz, FileMode.Open, FileAccess.Read, FileShare.Read);
                    using var gzip = new GZipStream(rawFs, CompressionMode.Decompress);
                    using var ms = new MemoryStream();
                    gzip.CopyTo(ms);
                    byte[] data = ms.ToArray();
                    using var vDoc = ParseStrict(data);
                    var meta = vDoc.RootElement.GetProperty("Meta");
                    bool seedNull = !meta.TryGetProperty("WorldSeed", out var ws) || ws.ValueKind == JsonValueKind.Null;
                    if (Sha256Upper(data) != expectedSha || !IntIs(meta, "EmpireIndex", i) || !IntIs(meta, "Turn", turn) ||
                        !seedNull || !NonEmptyStrIs(meta, "GameId", reference.GetProperty("GameId").GetString()) ||
                        !NonEmptyStrIs(meta, "LoadId", reference.GetProperty("LoadId").GetString()) ||
                        !IntIs(meta, "SandboxFrame", openFrame))
                        Bump("OpeningMismatch");
                    else views++;
                }
                if (cc.Count == 0 || cc.Any(c => !IntIs(c, "HttpStatusCode", 200) || !BoolIs(c, "Succeeded", true) ||
                    !TryStr(c, "RequestedModel", out string rm) || string.IsNullOrEmpty(rm) || !StrIs(c, "ServedModel", rm)))
                    Bump("NoCleanProviderChain");
                if (Decision(dir, reference, turn, i, tt, aa)) decisions++;
                else Bump("NoLinkedPlayerRelease");
            }
        }
        foreach (var grp in new[] { gCalls, gTools, gOrders })
            if (grp.Keys.Any(k => !required.Contains(k))) Bump("UnexpectedTurnOrSeat");
        if (mode == "Bound" && Directory.GetFiles(folder, "turn_*.json").Length != played.Count)
            Bump("ExtraControlRecords");
        bool full = players.SetEquals(Enumerable.Range(0, manifest.GetProperty("NumberOfMajorEmpires").GetInt32()));
        bool complete = problems.Count == 0 && mode == "Bound" && required.Count > 0 && StrIs(manifest, "Status", "Completed");
        return new ControlReport(mode, proofCount, views, required.Count, decisions, full, callLinks,
            problems.OrderBy(kv => kv.Key, StringComparer.Ordinal).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal), complete);
    }

    public static int RunSelfTest(string repoRoot)
    {
        _ = repoRoot;
        static void Assert(bool ok, string msg) { if (!ok) throw new InvalidOperationException("ControlAuditPort self-test failed: " + msg); }
        static JsonElement El(string json) { using var d = JsonDocument.Parse(json); return d.RootElement.Clone(); }
        string dir = ScenarioJson.CreatePhysicalTempDir("sb_ctrl_");
        Directory.CreateDirectory(dir);
        try
        {
            var manifest = El("{\"RunId\":\"trial\",\"GameId\":\"g\",\"LastLoadId\":\"l\",\"TotalTurnsCompleted\":1,\"NumberOfMajorEmpires\":2,\"Status\":\"Completed\"}");
            var reference = El("{\"GameId\":\"g\",\"LoadId\":\"l\",\"Turn\":1,\"Id\":\"p\",\"Players\":[0,1],\"Build\":{\"Game\":{\"Bridge\":\"x\"}},\"FingerprintVersion\":13,\"RequireManualBattles\":true}");
            var metric = El("{\"Turn\":1,\"Played\":true,\"Following\":{\"Turn\":2},\"OpeningFrame\":101,\"Empires\":[{\"EmpireIndex\":0,\"IsAlive\":true},{\"EmpireIndex\":1,\"IsAlive\":true}],\"RoundCapAutoFinalizedSessions\":0,\"RoundCapAutoFinalizedEmpires\":[]}");
            var calls = new List<JsonElement>(); var tools = new List<JsonElement>(); var orders = new List<JsonElement>(); var hashes = new List<string>();
            for (int i = 0; i < 2; i++)
            {
                string seatDir = Path.Combine(dir, "turns", "turn_0001", $"empire_{i}");
                Directory.CreateDirectory(seatDir);
                byte[] viewBytes = Encoding.UTF8.GetBytes($"{{\"Meta\":{{\"GameId\":\"g\",\"LoadId\":\"l\",\"Turn\":1,\"EmpireIndex\":{i},\"WorldSeed\":null,\"SandboxFrame\":101}}}}");
                using (var fs = File.Create(Path.Combine(seatDir, "human_view.json.gz")))
                using (var gz = new GZipStream(fs, CompressionMode.Compress)) gz.Write(viewBytes, 0, viewBytes.Length);
                hashes.Add($"{{\"Seat\":{i},\"Sha256\":\"{Sha256Upper(viewBytes)}\"}}");
                var tok = Guid.NewGuid();
                string rec = $"{{\"Id\":\"{tok:D}\",\"GameId\":\"g\",\"LoadId\":\"l\",\"Turn\":1,\"Seat\":{i},\"CallId\":\"shared\"}}";
                File.WriteAllText(Path.Combine(seatDir, "session_complete.marker"), rec);
                File.WriteAllText(Path.Combine(seatDir, $"session_complete.marker.{tok:N}.attempt"), rec);
                var t = El($"{{\"Turn\":1,\"EmpireIndex\":{i},\"Round\":1,\"Succeeded\":true,\"ToolCallId\":\"shared\",\"ToolName\":\"end_turn\",\"ArgumentsJson\":\"{{}}\",\"IsEndTurnGate\":true,\"ProviderCallSequence\":{i + 1}}}");
                tools.Add(t);
                orders.Add(El($"{{\"Turn\":1,\"EmpireIndex\":{i},\"Round\":1,\"Succeeded\":true,\"ActionType\":\"end_turn\",\"ActionId\":\"shared\",\"OrderResponse\":\"Valid\",\"OrderType\":\"OrderEmpireReady\",\"Outcome\":\"TurnControl\",\"PostOrderResponse\":\"Valid\",\"IsTimeout\":false,\"PhaseKind\":\"BarrierRelease\"}}"));
                calls.Add(El($"{{\"Turn\":1,\"EmpireIndex\":{i},\"Round\":1,\"Succeeded\":true,\"HttpStatusCode\":200,\"ServedModel\":\"fixture\",\"RequestedModel\":\"fixture\",\"ParseSucceeded\":true,\"CallSequence\":{i + 1},\"ReturnedToolDigests\":[\"{ToolDigest(t)}\"]}}"));
            }
            calls.Reverse();
            Directory.CreateDirectory(Path.Combine(dir, "operator_control"));
            string proof = $"{{\"RunId\":\"trial\",\"Schema\":1,\"Mode\":\"IndependentPlayerOpening\",\"GameId\":\"g\",\"LoadId\":\"l\",\"Turn\":1,\"PreparationId\":\"p\",\"BarrierFrame\":102,\"SandboxFrame\":101,\"NumberOfMajorEmpires\":2,\"Modules\":{{\"Bridge\":\"x\"}},\"Config\":{{\"Enabled\":true,\"SuppressNativeAiBrainOnLlmEmpires\":true,\"HoldTurnUntilLlmReady\":true,\"RequireManualBattles\":true,\"LlmControlledEmpireIndices\":[0,1],\"EnableTacticalBattles\":true,\"AutoDelegateActiveBattlesOnEndTurn\":false}},\"BarrierEnabled\":true,\"RequireModelDecisions\":true,\"Control\":[{{\"EmpireIndex\":0,\"IsAlive\":true,\"IsLlmControlled\":true,\"HasSubmittedEndTurnForCurrentTurn\":false,\"IsEngineReady\":false,\"SuppressedAiBrainRunCount\":1,\"BlockedOrderEmpireReadyCount\":0}},{{\"EmpireIndex\":1,\"IsAlive\":true,\"IsLlmControlled\":true,\"HasSubmittedEndTurnForCurrentTurn\":false,\"IsEngineReady\":false,\"SuppressedAiBrainRunCount\":1,\"BlockedOrderEmpireReadyCount\":0}}],\"ArchiveSeatSha256\":[{string.Join(",", hashes)}]}}";
            File.WriteAllText(Path.Combine(dir, "operator_control", "turn_0001.json"), proof);
            var rep = Evidence(dir, manifest, reference, new[] { metric }, calls, tools, orders);
            Assert(rep.ControlEvidenceComplete && rep.ProviderToolsLinked == true && rep.ExplicitReadyOrders == 2 && rep.VerifiedSeatViews == 2, "linked evidence");
            Assert(!CheckCalls(calls, new[] { tools[0] }) && !CheckCalls(calls, new[] { tools[0], tools[1], tools[0] }), "call binding rejects omission/dup");
            bool dupKey = false;
            try { ParseStrict(Encoding.UTF8.GetBytes("{\"Seat\":0,\"Seat\":1}")); } catch (InvalidDataException) { dupKey = true; }
            Assert(dupKey, "duplicate key rejected");
            File.WriteAllText(Path.Combine(dir, "match_manifest.json"), manifest.GetRawText());
            Assert(NativeResult(dir) == false, "unended match returns false");
        }
        finally { Directory.Delete(dir, true); }
        return 0;
    }
}
