using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

public static class CampaignPathPort
{
    private static readonly UTF8Encoding Utf8StrictNoBom = new(false, throwOnInvalidBytes: true);
    private static readonly UTF8Encoding Utf8Bom = new(true);
    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private static readonly JsonSerializerOptions PrettyJson = new() { WriteIndented = true };

    public sealed record PlayerRowData(int Turn, int Frame, int Seat, bool Phase, bool Alive, int? Era, string? Culture, double? OwnFame, int Cities, int Armies, int? Wars, int ParticipantRowsWithInputs, int PrincipalRowsWithoutInputs, int CombatReceipts, int Notifications, int WarningCount, string? EndStatus, string? PublicRule);
    public sealed record LifecycleResult(int FirstOpening, int LastOpening, int OpeningGroups, List<int> MissingTurns, bool CapturedAllMainTurns, bool OfficialResult);
    public sealed record TransitionEntry(int Turn, int? Era, string? Culture);
    public sealed record SeatDetail(int Seat, List<TransitionEntry> Transitions, int WarTurns, int BattleGroups, int WarningFrames);
    public sealed record StandingEntry(int Rank, int EmpireIndex, double FinalFame);
    public sealed record PodiumResult(int Turn, int SandboxFrame, string? DefinitionName, string? TriggeredConditionType, int FirstPlaceEmpireIndex, List<StandingEntry> Standings);
    public sealed record CampaignReport(int FirstOpening, int LastOpening, int OpeningGroups, List<int> MissingTurns, bool CapturedAllMainTurns, bool OfficialResult, int Schema, string Mode, JsonElement Build, bool BoundStart, int? ModelCalls, bool? FreshLobby, int SeatCount, int SeatFrames, int ExtraGroups, Dictionary<string, int> OpeningStatuses, PodiumResult? Result, List<SeatDetail> Seats);

    private static void Ensure(bool condition, string message) { if (!condition) throw new InvalidDataException(message); }
    public static string Sha256Hex(byte[] raw) => Convert.ToHexString(SHA256.HashData(raw));
    private static byte[] StripBom(byte[] raw) => raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF ? raw[3..] : raw;
    private static void EnsureNotSymlink(string path, string message)
    {
        Ensure(File.Exists(path), message);
        var info = new FileInfo(path);
        Ensure(info.LinkTarget == null && (info.Attributes & FileAttributes.ReparsePoint) == 0, message);
    }
    public static JsonElement ReadJson(string path) { EnsureNotSymlink(path, "missing or indirect record"); return ParseUniqueJson(File.ReadAllBytes(path)); }

    private static JsonElement ParseUniqueJson(byte[] raw)
    {
        byte[] utf8 = StripBom(raw);
        _ = Utf8StrictNoBom.GetCharCount(utf8);
        var reader = new Utf8JsonReader(utf8, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Disallow });
        var stack = new Stack<HashSet<string>>();
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.StartObject) stack.Push(new HashSet<string>(StringComparer.Ordinal));
            else if (reader.TokenType == JsonTokenType.EndObject) stack.Pop();
            else if (reader.TokenType == JsonTokenType.PropertyName)
            {
                string key = reader.GetString() ?? throw new InvalidDataException("null record property");
                Ensure(stack.Count > 0 && stack.Peek().Add(key), "duplicate record property");
            }
        }
        using var doc = JsonDocument.Parse(utf8);
        return doc.RootElement.Clone();
    }

    private static JsonElement Req(JsonElement obj, string key) { if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(key, out var val)) throw new InvalidDataException($"missing property: {key}"); return val; }
    private static JsonElement? Opt(JsonElement obj, string key) => obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var val) ? val : null;
    private static bool IsStrictInt(JsonElement el, out int value) { value = 0; if (el.ValueKind != JsonValueKind.Number) return false; string raw = el.GetRawText(); return raw.IndexOf('.') < 0 && raw.IndexOf('e') < 0 && raw.IndexOf('E') < 0 && el.TryGetInt32(out value); }
    private static int ReqInt(JsonElement obj, string key) { Ensure(IsStrictInt(Req(obj, key), out int v), $"expected integer property: {key}"); return v; }
    private static int? OptInt(JsonElement obj, string key) { var el = Opt(obj, key); if (el == null || el.Value.ValueKind == JsonValueKind.Null) return null; Ensure(IsStrictInt(el.Value, out int v), $"expected integer property: {key}"); return v; }
    private static double? OptFiniteNumber(JsonElement obj, string key) { var el = Opt(obj, key); if (el == null || el.Value.ValueKind == JsonValueKind.Null) return null; if (el.Value.ValueKind != JsonValueKind.Number || !el.Value.TryGetDouble(out double d) || !double.IsFinite(d)) throw new InvalidDataException($"expected finite number: {key}"); return d; }
    private static string ReqString(JsonElement obj, string key) { var el = Req(obj, key); Ensure(el.ValueKind == JsonValueKind.String, $"expected string property: {key}"); return el.GetString()!; }
    private static string? OptString(JsonElement obj, string key) { var el = Opt(obj, key); if (el == null || el.Value.ValueKind == JsonValueKind.Null) return null; Ensure(el.Value.ValueKind == JsonValueKind.String, $"expected string property: {key}"); return el.Value.GetString(); }
    private static bool ReqBool(JsonElement obj, string key) { var el = Req(obj, key); Ensure(el.ValueKind is JsonValueKind.True or JsonValueKind.False, $"expected bool property: {key}"); return el.GetBoolean(); }

    private static bool IsTruthy(JsonElement? el) => el != null && el.Value.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.String => !string.IsNullOrEmpty(el.Value.GetString()),
        JsonValueKind.Number => el.Value.TryGetDouble(out double d) && d != 0.0,
        JsonValueKind.Array => el.Value.GetArrayLength() > 0,
        JsonValueKind.Object => el.Value.EnumerateObject().Any(),
        _ => false
    };

    private static bool IsMissingOrNull(JsonElement? el) => el == null || el.Value.ValueKind == JsonValueKind.Null;

    private static bool MissingOrNegInt(JsonElement obj, string key)
    {
        var el = Opt(obj, key);
        if (el == null) return true;
        return IsStrictInt(el.Value, out int v) && v < 0;
    }

    private static bool JsonEquals(JsonElement? a, JsonElement? b)
    {
        if (IsMissingOrNull(a) && IsMissingOrNull(b)) return true;
        if (a == null || b == null) return false;
        if (a.Value.ValueKind == JsonValueKind.Number && b.Value.ValueKind == JsonValueKind.Number)
        {
            string ra = a.Value.GetRawText(), rb = b.Value.GetRawText();
            if (IsPlainIntToken(ra) && IsPlainIntToken(rb))
                return string.Equals(NormalizeIntText(ra), NormalizeIntText(rb), StringComparison.Ordinal);
            return a.Value.TryGetDouble(out double da) && b.Value.TryGetDouble(out double db) &&
                   double.IsFinite(da) && double.IsFinite(db) && da == db;
        }
        if (a.Value.ValueKind != b.Value.ValueKind) return false;
        return a.Value.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.True or JsonValueKind.False => true,
            JsonValueKind.String => string.Equals(a.Value.GetString(), b.Value.GetString(), StringComparison.Ordinal),
            JsonValueKind.Array => a.Value.GetArrayLength() == b.Value.GetArrayLength() &&
                a.Value.EnumerateArray().Zip(b.Value.EnumerateArray()).All(p => JsonEquals(p.First, p.Second)),
            JsonValueKind.Object => ObjectEquals(a.Value, b.Value),
            _ => false
        };
    }

    private static bool IsPlainIntToken(string raw) =>
        raw.Length > 0 && raw.IndexOf('.') < 0 && raw.IndexOf('e') < 0 && raw.IndexOf('E') < 0;

    private static string NormalizeIntText(string raw)
    {
        bool neg = raw[0] == '-';
        string digits = (neg ? raw.Substring(1) : raw).TrimStart('0');
        if (digits.Length == 0) return "0";
        return neg ? "-" + digits : digits;
    }

    private static string OpeningStatusKey(string? endStatus) =>
        endStatus == null ? "<null>" : (endStatus == "<null>" ? "\"<null>\"" : endStatus);

    private static bool ObjectEquals(JsonElement a, JsonElement b)
    {
        var pa = a.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal);
        var pb = b.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal);
        return pa.Count == pb.Count && pa.All(kv => pb.TryGetValue(kv.Key, out var vb) && JsonEquals(kv.Value, vb));
    }

    public static PodiumResult Podium(JsonElement record, JsonElement run, int n)
    {
        Ensure(n > 0 && IsStrictInt(Opt(record, "Schema") ?? default, out int schema) && schema == 1 &&
               OptString(record, "Mode") == "NativeGameEnd" &&
               IsStrictInt(Opt(record, "ModelCalls") ?? default, out int calls) && calls == 0 &&
               OptString(record, "EndGameStatus") == "EndGame" &&
               ReqString(record, "PreparationId") == ReqString(run, "PreparationId") &&
               ReqInt(record, "NumberOfMajorEmpires") == n &&
               JsonEquals(Opt(record, "StartSha256"), Opt(run, "StartSha256")) &&
               Req(run, "ReachedBarrier").ValueKind == JsonValueKind.False, "terminal record identity");
        var official = Req(record, "GameResult");
        var board = Req(record, "FinalScoreboard");
        var framesObj = Req(run, "Frames");
        Ensure(framesObj.ValueKind == JsonValueKind.Object && framesObj.EnumerateObject().Any(), "missing frames");
        int maxFrame = framesObj.EnumerateObject().Select(p => { Ensure(IsStrictInt(p.Value, out int f), "invalid frame"); return f; }).Max();
        Ensure(JsonEquals(official, Opt(run, "GameResult")) &&
               ReqString(official, "GameId") == ReqString(run, "GameId") &&
               ReqString(official, "LoadId") == ReqString(run, "LoadId") &&
               ReqInt(official, "Turn") == ReqInt(run, "LastTurn") &&
               ReqString(board, "EndGameStatus") == "EndGame" &&
               ReqInt(official, "SandboxFrame") >= maxFrame &&
               JsonEquals(Opt(board, "DefinitionName"), Opt(official, "DefinitionName")) &&
               JsonEquals(Opt(board, "TriggeredConditionType"), Opt(official, "TriggeredConditionType")),
            "final result belongs to another game or moment");

        var orderEl = Req(board, "RankedEmpireIndexes");
        var scoreEl = Req(board, "FinalFamePerEmpireIndex");
        var standingsEl = Req(official, "Standings");
        Ensure(orderEl.ValueKind == JsonValueKind.Array && scoreEl.ValueKind == JsonValueKind.Array &&
               standingsEl.ValueKind == JsonValueKind.Array, "incomplete or reordered podium");
        var order = orderEl.EnumerateArray().Select(item => { Ensure(IsStrictInt(item, out int i), "incomplete or reordered podium"); return i; }).ToList();
        var scores = scoreEl.EnumerateArray().ToArray();
        var standingsArr = standingsEl.EnumerateArray().ToArray();
        Ensure(order.OrderBy(x => x).SequenceEqual(Enumerable.Range(0, n)) && scores.Length == n &&
               standingsArr.Length == n && ReqInt(official, "FirstPlaceEmpireIndex") == order[0], "incomplete or reordered podium");

        var standings = new List<StandingEntry>(n);
        for (int rank = 0; rank < n; rank++)
        {
            int idx = order[rank];
            if (scores[idx].ValueKind != JsonValueKind.Number || !scores[idx].TryGetDouble(out double sc) || !double.IsFinite(sc)) throw new InvalidDataException("rank and score mapping");
            var row = standingsArr[rank];
            Ensure(row.ValueKind == JsonValueKind.Object && row.EnumerateObject().Count() == 3 &&
                   ReqInt(row, "Rank") == rank + 1 && ReqInt(row, "EmpireIndex") == idx &&
                   JsonEquals(Req(row, "FinalFame"), scores[idx]), "rank and score mapping");
            standings.Add(new StandingEntry(rank + 1, idx, sc));
        }
        return new PodiumResult(ReqInt(official, "Turn"), ReqInt(official, "SandboxFrame"),
            OptString(official, "DefinitionName"), OptString(official, "TriggeredConditionType"),
            ReqInt(official, "FirstPlaceEmpireIndex"), standings);
    }

    public static PlayerRowData PlayerRow(byte[] raw, JsonElement obs, int seat)
    {
        var hashes = Req(obs, "ArchiveSeatSha256");
        Ensure(hashes.ValueKind == JsonValueKind.Array && seat >= 0 && seat < hashes.GetArrayLength() &&
               Sha256Hex(raw) == (hashes[seat].GetString() ?? "").ToUpperInvariant(), "changed player view");
        var v = ParseUniqueJson(raw);
        var m = Req(v, "Meta");
        bool isAlive = ReqBool(m, "IsAlive");
        var unavailable = Req(v, "UnavailableSections");
        Ensure(ReqInt(m, "EmpireIndex") == seat && ReqString(m, "BridgeVersion") == ReqString(obs, "PluginVersion") &&
               ReqString(m, "GameId") == ReqString(obs, "GameId") && ReqString(m, "LoadId") == ReqString(obs, "LoadId") &&
               ReqInt(m, "Turn") == ReqInt(obs, "Turn") && ReqInt(m, "SandboxFrame") == ReqInt(obs, "SandboxFrame") &&
               ReqInt(m, "NumberOfMajorEmpires") == ReqInt(obs, "NumberOfMajorEmpires") &&
               IsMissingOrNull(Opt(m, "WorldSeed")) && ReqBool(Req(v, "Map"), "HexTilesIncluded") &&
               unavailable.ValueKind == JsonValueKind.Array && (!isAlive || unavailable.GetArrayLength() == 0),
            "wrong seat, load, turn, frame or visibility");

        var end = Req(m, "EndGame");
        Ensure(!IsTruthy(Opt(end, "FinalRankingsAvailable")) && !IsTruthy(Opt(end, "RankedEmpires")) &&
               !IsTruthy(Opt(end, "FinalRankedEmpireIndexes")) && OptString(end, "EndGameStatus") != "EndGame",
            "final standings published in a nonterminal observation");

        var mil = Req(v, "Military");
        var dip = Req(v, "Diplomacy");
        var battles = Req(mil, "ActiveBattles");
        var ownArmies = Req(mil, "OwnArmies");
        Ensure(battles.ValueKind == JsonValueKind.Array && ownArmies.ValueKind == JsonValueKind.Array, "invalid military arrays");
        int waiting = 0, withInputs = 0;
        foreach (var b in battles.EnumerateArray())
        {
            var actor = Opt(b, "ViewerTurn");
            Ensure(IsMissingOrNull(actor) || OptInt(actor!.Value, "EmpireIndex") == seat, "foreign battle response");
            if (!IsTruthy(Opt(b, "BattleGuid")))
            {
                Ensure(IsMissingOrNull(actor) && !IsTruthy(Opt(b, "Report")) && !IsTruthy(Opt(b, "BattleUnits")) &&
                       !IsTruthy(Opt(b, "Reinforcements")) && MissingOrNegInt(b, "AttackerEmpireIndex") &&
                       MissingOrNegInt(b, "DefenderEmpireIndex"), "actionable public battle marker");
                continue;
            }
            bool principal = OptInt(b, "AttackerEmpireIndex") == seat || OptInt(b, "DefenderEmpireIndex") == seat;
            bool supporting = false;
            if (IsTruthy(actor) && actor!.Value.ValueKind == JsonValueKind.Object &&
                OptString(actor.Value, "ViewerRole") == "Reinforcement" &&
                JsonEquals(Opt(actor.Value, "BattleState"), Opt(b, "BattleState")))
            {
                supporting = Opt(actor.Value, "OwnContenderVerified") is { ValueKind: JsonValueKind.True } ||
                    (Opt(b, "Report") is { ValueKind: JsonValueKind.Object } rep &&
                     Opt(rep, "Units") is { ValueKind: JsonValueKind.Array } units &&
                     units.EnumerateArray().Any(u => OptInt(u, "EmpireIndex") == seat && IsTruthy(Opt(u, "IsVisibleToViewer"))));
            }
            Ensure(principal || supporting, "outsider obtained a battle handle or report");
            if (IsTruthy(actor)) withInputs++;
            else waiting++;
        }

        var settlements = Req(v, "Settlements");
        int cities = settlements.ValueKind == JsonValueKind.Array ? settlements.EnumerateArray().Count(s => OptString(s, "Status") == "City") : 0;
        var era = Req(v, "EraAndCulture");
        var events = Req(v, "EventsAndNotifications");
        int receipts = Opt(mil, "RetainedBattleResults") is { ValueKind: JsonValueKind.Array } rbr ? rbr.GetArrayLength() : 0;
        int notifs = Opt(events, "RecentNotifications") is { ValueKind: JsonValueKind.Array } rn ? rn.GetArrayLength() : 0;
        int warnings = Opt(v, "DiagnosticsWarnings") is { ValueKind: JsonValueKind.Array } dw ? dw.GetArrayLength() : 0;
        return new PlayerRowData(ReqInt(m, "Turn"), ReqInt(m, "SandboxFrame"), seat, ReqBool(obs, "AdditionalFrame"), isAlive,
            OptInt(era, "CurrentEraIndex"), OptString(era, "CurrentFactionName"), OptFiniteNumber(m, "OwnFameExact"),
            cities, ownArmies.GetArrayLength(), OptInt(dip, "NumberOfWars"), withInputs, waiting, receipts, notifs,
            warnings, OptString(end, "EndGameStatus"), OptString(end, "ActiveDefinitionName"));
    }

    public static LifecycleResult Lifecycle(IEnumerable<int> frameTurns, int start, int end, bool newLobby, bool ended)
    {
        var frames = frameTurns.ToHashSet();
        Ensure(frames.Count > 0, "missing or repeated opening");
        int first = frames.Min(), last = frames.Max();
        int expected = newLobby && (first == 0 || first == 1) ? first : (newLobby ? 1 : start);
        Ensure(0 <= expected && expected <= first && first <= last && last <= end, "implausible turn range");
        int expectedLast = ended && last < end ? end - 1 : end;
        var missing = new List<int>();
        for (int t = expected; t <= expectedLast; t++) if (!frames.Contains(t)) missing.Add(t);
        return new LifecycleResult(first, last, frames.Count, missing, missing.Count == 0, ended);
    }

    public static (CampaignReport Report, List<PlayerRowData> Rows) Summary(string root)
    {
        string recPath = Path.Combine(root, "recording.json");
        var marker = ReadJson(recPath);
        var run = ReadJson(Path.Combine(root, "journey.json"));
        int n = ReqInt(marker, "SeatCount");
        Ensure(n is >= 2 and <= 10 && ReqInt(marker, "Schema") == 1 && ReqInt(run, "Schema") == 1 &&
               ReqString(marker, "Mode") == "NativeObservation" && ReqString(marker, "PreparationId") == ReqString(run, "PreparationId") &&
               ReqInt(marker, "SourceTurn") == ReqInt(run, "SourceTurn") && ReqInt(marker, "TargetTurn") == ReqInt(run, "RequestedTurn") &&
               ReqInt(run, "SourceTurn") <= ReqInt(run, "LastTurn") && ReqInt(run, "LastTurn") <= ReqInt(run, "RequestedTurn") &&
               IsTruthy(Opt(run, "GameId")) && IsTruthy(Opt(run, "LoadId")), "recording and journey mismatch");

        bool bound = run.TryGetProperty("StartSha256", out var startSha);
        Ensure(bound == marker.TryGetProperty("NewLobby", out _) &&
               (!bound || (startSha.ValueKind == JsonValueKind.String && startSha.GetString() == Sha256Hex(File.ReadAllBytes(recPath)))),
            "unbound start record");
        bool ended = !IsMissingOrNull(Opt(run, "GameResult"));
        string actual = Path.Combine(root, "game_result.json");
        Ensure(ended == File.Exists(actual) &&
               (!ended || !bound || Opt(marker, "NoOperatorInputs") is { ValueKind: JsonValueKind.True }) &&
               (ended || (Opt(run, "ReachedBarrier") is { ValueKind: JsonValueKind.True } && ReqInt(run, "LastTurn") == ReqInt(run, "RequestedTurn"))),
            "interrupted, provisional or ambiguous end");
        JsonElement? finalDoc = ended ? ReadJson(actual) : null;
        PodiumResult? result = finalDoc.HasValue ? Podium(finalDoc.Value, run, n) : null;

        var rawFrames = Req(run, "Frames");
        var frames = new Dictionary<int, int>();
        Ensure(rawFrames.ValueKind == JsonValueKind.Object, "missing or repeated opening");
        foreach (var p in rawFrames.EnumerateObject())
            Ensure(int.TryParse(p.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int t) &&
                   IsStrictInt(p.Value, out int fr) && frames.TryAdd(t, fr), "missing or repeated opening");
        Ensure(frames.Count > 0 && frames.Count == rawFrames.EnumerateObject().Count(), "missing or repeated opening");

        var files = new SortedDictionary<int, (JsonElement Obs, string Dir)>();
        foreach (var (kind, extra) in new[] { ("turns", false), ("phases", true) })
        {
            string kindDir = Path.Combine(root, kind);
            var locations = Directory.Exists(kindDir)
                ? Directory.EnumerateDirectories(kindDir).Select(d => Path.Combine(d, "observation.json")).Where(File.Exists).ToList()
                : new List<string>();
            Ensure(locations.Count == (extra ? ReqInt(run, "AdditionalFrames") : frames.Count), "group count");
            foreach (string obsPath in locations)
            {
                var r = ReadJson(obsPath);
                int t = ReqInt(r, "Turn"), frame = ReqInt(r, "SandboxFrame");
                string dir = Path.GetDirectoryName(obsPath)!;
                string expectedName = extra ? $"T{t:D4}-{frame:D6}" : $"turn_{t:D4}";
                Ensure(frames.TryGetValue(t, out int openFrame) && (extra ? frame > openFrame : frame == openFrame) &&
                       !files.ContainsKey(frame) && frame >= 0 && ReqBool(r, "AdditionalFrame") == extra &&
                       ReqInt(r, "Schema") == 1 && ReqString(r, "Mode") == "NativeObservation" &&
                       ReqInt(r, "NumberOfMajorEmpires") == n && Req(r, "ArchiveSeatSha256").ValueKind == JsonValueKind.Array &&
                       Req(r, "ArchiveSeatSha256").GetArrayLength() == n && ReqString(r, "LoadId") == ReqString(run, "LoadId") &&
                       ReqString(r, "GameId") == ReqString(run, "GameId") && ReqString(r, "PreparationId") == ReqString(run, "PreparationId") &&
                       Path.GetFileName(dir) == expectedName && Directory.EnumerateFileSystemEntries(dir, "empire_*").Count() == n,
                    "mixed observation group");
                files[frame] = (r, dir);
            }
        }

        var rows = new List<PlayerRowData>();
        int? previous = null;
        (JsonElement Modules, JsonElement Build, JsonElement Plugin, JsonElement Fingerprint)? sig = null;
        foreach (var (frame, (obs, dir)) in files)
        {
            int turn = ReqInt(obs, "Turn");
            Ensure((previous == null || turn >= previous.Value) && (result == null || frame <= result.SandboxFrame), "frame ordering");
            var cur = (Req(obs, "Modules"), Req(obs, "Build"), Req(obs, "PluginVersion"), Req(obs, "FingerprintVersion"));
            sig ??= cur;
            Ensure(JsonEquals(cur.Item1, sig.Value.Modules) && JsonEquals(cur.Item2, sig.Value.Build) &&
                   JsonEquals(cur.Item3, sig.Value.Plugin) && JsonEquals(cur.Item4, sig.Value.Fingerprint) &&
                   (!finalDoc.HasValue || (JsonEquals(Req(obs, "Build"), Opt(finalDoc.Value, "Build")) &&
                                           JsonEquals(Req(obs, "Modules"), Opt(finalDoc.Value, "Modules")) &&
                                           JsonEquals(Req(obs, "PluginVersion"), Opt(finalDoc.Value, "PluginVersion")))), "mixed build");
            previous = turn;
            for (int i = 0; i < n; i++)
            {
                string seatPath = Path.Combine(dir, $"empire_{i}", "human_view.json.gz");
                EnsureNotSymlink(seatPath, "missing seat");
                using var fs = File.OpenRead(seatPath);
                using var gz = new GZipStream(fs, CompressionMode.Decompress);
                using var ms = new MemoryStream();
                gz.CopyTo(ms);
                rows.Add(PlayerRow(ms.ToArray(), obs, i));
            }
        }

        var info = Lifecycle(frames.Keys, ReqInt(run, "SourceTurn"), ReqInt(run, "LastTurn"), Opt(marker, "NewLobby") is { ValueKind: JsonValueKind.True }, ended);
        var live = rows.Where(r => !r.Phase).ToList();
        string? pubRule = OptString(marker, "PublicEndRule");
        Ensure(string.IsNullOrEmpty(pubRule) || live.All(r => !r.Alive || r.PublicRule == pubRule), "different public end rule");

        var details = new List<SeatDetail>(n);
        for (int i = 0; i < n; i++)
        {
            var own = live.Where(r => r.Seat == i).ToList();
            var change = new List<TransitionEntry>();
            foreach (var r in own)
                if (change.Count == 0 || change[^1].Era != r.Era || change[^1].Culture != r.Culture)
                    change.Add(new TransitionEntry(r.Turn, r.Era, r.Culture));
            details.Add(new SeatDetail(i, change, own.Count(r => r.Wars.HasValue && r.Wars.Value > 0),
                rows.Count(r => r.Seat == i && r.ParticipantRowsWithInputs + r.PrincipalRowsWithoutInputs > 0),
                rows.Count(r => r.Seat == i && r.WarningCount > 0)));
        }
        var statuses = live.GroupBy(r => OpeningStatusKey(r.EndStatus), StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        bool? freshLobby = Opt(marker, "NewLobby") is { ValueKind: JsonValueKind.True or JsonValueKind.False } nl ? nl.GetBoolean() : null;
        return (new CampaignReport(info.FirstOpening, info.LastOpening, info.OpeningGroups, info.MissingTurns, info.CapturedAllMainTurns,
            info.OfficialResult, 1, "NativeObservation", sig!.Value.Build.Clone(), bound, ended ? 0 : null, freshLobby,
            n, rows.Count, ReqInt(run, "AdditionalFrames"), statuses, result, details), rows);
    }

    private static string CsvEsc(string? s)
    {
        string v = s ?? string.Empty;
        return v.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
    }

    public static void WriteCsv(string path, List<PlayerRowData> rows)
    {
        using var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var sw = new StreamWriter(fs, Utf8Bom) { NewLine = "\r\n" };
        sw.WriteLine("Turn,Frame,Seat,Phase,Alive,Era,Culture,OwnFame,Cities,Armies,Wars,ParticipantRowsWithInputs,PrincipalRowsWithoutInputs,CombatReceipts,Notifications,WarningCount,EndStatus,PublicRule");
        foreach (var r in rows)
            sw.WriteLine(string.Join(",", r.Turn, r.Frame, r.Seat, r.Phase, r.Alive,
                r.Era?.ToString(CultureInfo.InvariantCulture) ?? "", CsvEsc(r.Culture), r.OwnFame?.ToString("G", CultureInfo.InvariantCulture) ?? "",
                r.Cities, r.Armies, r.Wars?.ToString(CultureInfo.InvariantCulture) ?? "", r.ParticipantRowsWithInputs,
                r.PrincipalRowsWithoutInputs, r.CombatReceipts, r.Notifications, r.WarningCount, CsvEsc(r.EndStatus), CsvEsc(r.PublicRule)));
    }

    public static int RunCli(string[] args)
    {
        if (args.Length >= 1 && args[0] == "--self-test") return RunSelfTest(args.Length >= 2 ? args[1] : Directory.GetCurrentDirectory());
        if (args.Length != 3 || args[1] != "--out") { Console.Error.WriteLine("CampaignPathPort <root> --out <path.json>"); return 2; }
        try
        {
            var (report, rows) = Summary(args[0]);
            string outJson = args[2], outCsv = Path.ChangeExtension(outJson, ".csv");
            Ensure(outJson.EndsWith(".json", StringComparison.Ordinal) && !File.Exists(outJson) && !File.Exists(outCsv), "use a new .json output");
            WriteCsv(outCsv, rows);
            using var fs = new FileStream(outJson, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var sw = new StreamWriter(fs, Utf8NoBom);
            sw.Write(JsonSerializer.Serialize(report, PrettyJson));
            Console.WriteLine($"Recorded {report.OpeningGroups} opening and {report.ExtraGroups} additional groups missing turns [{string.Join(", ", report.MissingTurns)}] official end {report.OfficialResult} bound start {report.BoundStart}");
            return report.CapturedAllMainTurns ? 0 : 1;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException or FormatException or InvalidOperationException or OverflowException)
        {
            Console.Error.WriteLine(ex.Message);
            return 2;
        }
    }

    public static int RunSelfTest(string repoRoot)
    {
        static void Check(bool ok, string msg) { if (!ok) throw new InvalidOperationException("CampaignPathPort self-test failed: " + msg); }
        static void ExpectFail(Action act, string msg) { try { act(); } catch (InvalidDataException) { return; } throw new InvalidOperationException("CampaignPathPort self-test expected failure: " + msg); }
        static JsonElement J(string s) { using var d = JsonDocument.Parse(s); return d.RootElement.Clone(); }

        var held = Lifecycle(new[] { 1, 2, 3 }, 0, 3, true, false);
        Check(held.CapturedAllMainTurns && !held.OfficialResult, "held lifecycle");
        Check(Lifecycle(new[] { 2, 4 }, 0, 5, true, true).MissingTurns.SequenceEqual(new[] { 1, 3 }), "missing 1,3");
        Check(Lifecycle(new[] { 0, 1, 2 }, 0, 3, true, true).CapturedAllMainTurns, "turn 0 opening");
        Check(Lifecycle(new[] { 14, 15, 16 }, 13, 17, false, false).MissingTurns.SequenceEqual(new[] { 13, 17 }), "resume bounds");

        string recJson = "{\"Schema\":1,\"Mode\":\"NativeGameEnd\",\"ModelCalls\":0,\"EndGameStatus\":\"EndGame\",\"PreparationId\":\"p\",\"NumberOfMajorEmpires\":2,\"StartSha256\":\"hash\",\"GameResult\":{\"GameId\":\"game\",\"LoadId\":\"load\",\"Turn\":80,\"SandboxFrame\":700,\"FirstPlaceEmpireIndex\":1,\"DefinitionName\":\"active\",\"TriggeredConditionType\":\"Time\",\"Standings\":[{\"Rank\":1,\"EmpireIndex\":1,\"FinalFame\":91.5},{\"Rank\":2,\"EmpireIndex\":0,\"FinalFame\":91.5}]},\"FinalScoreboard\":{\"EndGameStatus\":\"EndGame\",\"RankedEmpireIndexes\":[1,0],\"FinalFamePerEmpireIndex\":[91.5,91.5],\"DefinitionName\":\"active\",\"TriggeredConditionType\":\"Time\"}}";
        string runJson = "{\"PreparationId\":\"p\",\"ReachedBarrier\":false,\"GameResult\":{\"GameId\":\"game\",\"LoadId\":\"load\",\"Turn\":80,\"SandboxFrame\":700,\"FirstPlaceEmpireIndex\":1,\"DefinitionName\":\"active\",\"TriggeredConditionType\":\"Time\",\"Standings\":[{\"Rank\":1,\"EmpireIndex\":1,\"FinalFame\":91.5},{\"Rank\":2,\"EmpireIndex\":0,\"FinalFame\":91.5}]},\"Frames\":{\"79\":617},\"GameId\":\"game\",\"LoadId\":\"load\",\"LastTurn\":80,\"StartSha256\":\"hash\"}";
        Check(Podium(J(recJson), J(runJson), 2).FirstPlaceEmpireIndex == 1, "tied podium");
        ExpectFail(() => Podium(J(recJson.Replace("\"EndGameStatus\":\"EndGame\",\"Prep", "\"EndGameStatus\":\"LastTurn\",\"Prep")), J(runJson), 2), "bad status");
        ExpectFail(() => Podium(J(recJson.Replace("\"ModelCalls\":0", "\"ModelCalls\":1")), J(runJson), 2), "nonzero calls");
        ExpectFail(() => Podium(J(recJson.Replace("\"RankedEmpireIndexes\":[1,0]", "\"RankedEmpireIndexes\":[0,1]")), J(runJson), 2), "reordered");
        ExpectFail(() => Podium(J(recJson.Replace("\"FinalFamePerEmpireIndex\":[91.5,91.5]", "\"FinalFamePerEmpireIndex\":[null,91.5]")), J(runJson), 2), "null fame");
        ExpectFail(() => Podium(J(recJson), J(runJson.Replace("\"ReachedBarrier\":false", "\"ReachedBarrier\":true")), 2), "barrier true");
        ExpectFail(() => Podium(J(recJson), J(runJson.Replace("\"79\":617", "\"79\":701")), 2), "frame ahead");

        string MkView(string metaExtra, string battlesJson) =>
            "{\"Meta\":{\"SandboxFrame\":17,\"Turn\":2,\"NumberOfMajorEmpires\":2,\"LoadId\":\"load\",\"GameId\":\"game\",\"EmpireIndex\":0,\"BridgeVersion\":\"fixture\",\"IsAlive\":true,\"EndGame\":{\"EndGameStatus\":\"NotEnded\"}" + metaExtra + "},\"EraAndCulture\":{},\"Military\":{\"ActiveBattles\":[" + battlesJson + "],\"OwnArmies\":[]},\"Map\":{\"HexTilesIncluded\":true},\"Settlements\":[],\"EventsAndNotifications\":{},\"UnavailableSections\":[],\"Diplomacy\":{}}";
        PlayerRowData RunRow(string view)
        {
            byte[] bytes = Utf8NoBom.GetBytes(view);
            var obs = J("{\"SandboxFrame\":17,\"Turn\":2,\"NumberOfMajorEmpires\":2,\"LoadId\":\"load\",\"GameId\":\"game\",\"AdditionalFrame\":false,\"PluginVersion\":\"fixture\",\"ArchiveSeatSha256\":[\"" + Sha256Hex(bytes) + "\"]}");
            return PlayerRow(bytes, obs, 0);
        }
        Check(RunRow(MkView("", "")).Turn == 2, "clean view");
        ExpectFail(() => RunRow(MkView(",\"WorldSeed\":0", "")), "world seed");
        ExpectFail(() => RunRow(MkView("", "").Replace("\"EmpireIndex\":0", "\"EmpireIndex\":1")), "foreign seat");
        ExpectFail(() => RunRow(MkView("", "").Replace("\"EndGameStatus\":\"NotEnded\"", "\"RankedEmpires\":[1,0]")), "early ranking");
        Check(RunRow(MkView("", "{\"BattleGuid\":991,\"AttackerEmpireIndex\":6,\"DefenderEmpireIndex\":0}")).PrincipalRowsWithoutInputs == 1, "principal waiting");
        ExpectFail(() => RunRow(MkView("", "{\"BattleGuid\":991}")), "outsider battle");
        ExpectFail(() => RunRow(MkView("", "{\"ViewerTurn\":{\"EmpireIndex\":1}}")), "foreign actor");
        ExpectFail(() => RunRow(MkView("", "{\"BattleGuid\":0,\"Report\":{\"Available\":true}}")), "zero guid report");
        ExpectFail(() => RunRow(MkView("", "{\"BattleGuid\":0,\"AttackerEmpireIndex\":null}")), "null attacker on public marker");
        ExpectFail(() => ParseUniqueJson(Utf8NoBom.GetBytes("{\"a\":1,\"a\":2}")), "duplicate key");
        Check(!JsonEquals(J("100000000000000000000"), J("100000000000000000001")), "exact int beyond 2^53");
        Check(JsonEquals(J("100000000000000000000"), J("100000000000000000000")), "equal large int");
        Check(OpeningStatusKey(null) != OpeningStatusKey("null"), "null vs string null key");
        _ = repoRoot;
        return 0;
    }
}
