using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HumankindArena.Observer;

/// <summary>
/// C# port of tools/Observer/export_watch.py validation helpers (privacy scan, diplomacy,
/// podium tie-break badges, late-game FoW validation, activity header checks, and frame checks).
/// </summary>
internal static partial class ExportWatchValidators
{
    private const long MaxMapSize = 250_000;
    private const long MaxSeatCount = 10;
    private const long Int32Max = int.MaxValue;

    internal static readonly JsonSerializerOptions CompactJson = new() { WriteIndented = false };

    internal static readonly string[] MatchKeys =
        { "id", "title", "date", "state", "count", "players", "models", "first", "last", "calls", "live" };

    internal static readonly string[] PointKeys = { "key", "turn", "frame", "god", "seats" };

    internal static readonly string[] SeriesKeys =
    {
        "turn", "frame", "era", "culture", "fame", "money", "income", "population", "influence",
        "research", "armies", "cities", "wars", "warCounter", "engaged", "sieges", "captured",
        "occupied", "technologies", "shortfall", "demands", "drafts"
    };

    private static readonly HashSet<string> FrameFields = new(StringComparer.Ordinal)
    {
        "scope", "turn", "frame", "width", "height", "wrap", "coverage", "phase", "end",
        "terrain", "labels", "tiles", "seats", "cities", "forces", "wars", "battles",
        "resources", "activity", "peoples", "relations", "accounts", "projects"
    };

    private static readonly HashSet<string> OptionalFrameKeys = new(StringComparer.Ordinal)
    {
        "fameLeaderboardEnabled", "nativeTurnLimit", "podium", "lateGame"
    };

    private static readonly HashSet<string> TieBreakAuditBadges = new(StringComparer.Ordinal)
    {
        "truncated-tie-order-differs-from-decimal",
        "native-order-differs-from-truncated-tie-rule"
    };

    private const long NoneIndex = 0L - 1L;

    private static readonly string[] PrivateSeatMetrics =
    {
        "money", "net", "science", "influence", "population", "cities",
        "armies", "stars", "needed", "air", "ready"
    };

    private static readonly string[] PrivateSeatExtras =
    {
        "nextCulture", "confirmed", "control", "reputation", "exchanges", "warCounter"
    };

    private static readonly HashSet<string> ExchangeKeys = new(StringComparer.Ordinal)
    {
        "kind", "state", "a", "b", "amount", "since"
    };

    private static readonly Dictionary<string, HashSet<string>> ExchangeStates = new(StringComparer.Ordinal)
    {
        ["Demand"] = new(StringComparer.Ordinal) { "Valid" },
        ["Agreement"] = new(StringComparer.Ordinal) { "Proposed", "Countered" },
        ["Treaty"] = new(StringComparer.Ordinal) { "Proposed", "Countered" },
        ["Forced"] = new(StringComparer.Ordinal) { "Proposed", "Countered", "WaitingForValidation" },
        ["Surrender"] = new(StringComparer.Ordinal) { "Proposed", "Countered", "WaitingForValidation", "Draft" }
    };

    private static readonly HashSet<string> ActivityKeys = new(StringComparer.Ordinal)
    {
        "seat", "round", "name", "outcome", "at"
    };

    private static readonly HashSet<string> ActivityOutcomes = new(StringComparer.Ordinal)
    {
        "notice", "ok", "pending", "expired", "blocked"
    };

    private static readonly Regex DisallowedRegex = new(
        @"\b(?:sk-[a-z0-9_-]{12,}|api[_-]?key|worldseed|loadid|gameid|reasoning[_-]?content|arguments[_-]?json|authorization)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex PrivateKeyRegex = new(
        @"""(?:messages|(?:system|user|raw|request)?[_-]?prompt|reasoning|chain[_-]?of[_-]?thought|arguments|response[_-]?body|access[_-]?token|raw[_-]?response)""\s*:",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ScopeSeatRegex = new(@"\Ae[0-9]\z", RegexOptions.Compiled);
    private static readonly Regex ActivityNameRegex = new(@"\A[A-Za-z0-9_]{1,128}\z", RegexOptions.Compiled);

    internal static string Packed(JsonNode node)
    {
        AssertFiniteJson(node);
        string text = node.ToJsonString(CompactJson);
        ObserverJson.Require(!DisallowedRegex.IsMatch(text) && !PrivateKeyRegex.IsMatch(text),
            "Unrecognized or private content in a display projection");
        return text;
    }

    internal static void LimitScores(JsonObject frame, string scope)
    {
        if (scope == "god") return;
        bool enabledVal = false;
        bool hasBool = frame.TryGetPropertyValue("fameLeaderboardEnabled", out JsonNode? en) &&
                       ObserverJson.IsBool(en, out enabledVal);
        bool enabled = hasBool && enabledVal;
        if (!hasBool) frame["fameLeaderboardEnabled"] = null;
        if (enabled) return;

        long owner = long.Parse(scope.AsSpan(1), CultureInfo.InvariantCulture);
        JsonArray seats = RequireArr(frame, "seats", "Invalid seats");
        var rows = new List<(long Id, JsonObject Row)>(seats.Count);
        foreach (JsonNode? n in seats)
        {
            if (n is not JsonObject ro || !ObserverJson.IsExactInt(ro["id"], out long id))
                throw new InvalidDataException("Invalid seat label");
            var copy = (JsonObject)ro.DeepClone();
            copy["rank"] = null;
            copy["fame"] = id == owner && ro.TryGetPropertyValue("fame", out JsonNode? f) && f != null ? f.DeepClone() : (JsonNode?)null;
            rows.Add((id, copy));
        }
        var sorted = new JsonArray();
        foreach (var item in rows.OrderBy(r => r.Id != owner).ThenBy(r => r.Id))
            sorted.Add(item.Row);
        frame["seats"] = sorted;
    }

    internal static void Diplomacy(JsonObject frame, long count)
    {
        JsonArray seats = RequireArr(frame, "seats", "Invalid seats");
        var ids = new HashSet<long>();
        foreach (JsonNode? n in seats)
        {
            if (n is not JsonObject so || !ObserverJson.IsExactInt(so["id"], out long id) || id < 0 || id >= count || !ids.Add(id))
                throw new InvalidDataException("Invalid participant list");
        }
        string scope = RequireStr(frame, "scope", "Invalid scope");
        long? me = scope == "god" ? (long?)null : long.Parse(scope.AsSpan(1), CultureInfo.InvariantCulture);
        long turn = RequireInt(frame, "turn", "Invalid turn");

        bool ValidPair(JsonObject o, out long a, out long b)
        {
            a = 0;
            b = 0;
            return ObserverJson.IsExactInt(o["a"], out a) && ObserverJson.IsExactInt(o["b"], out b) &&
                   a != b && ids.Contains(a) && ids.Contains(b);
        }

        JsonArray relations = RequireArr(frame, "relations", "Invalid relations");
        JsonArray wars = RequireArr(frame, "wars", "Invalid wars");
        foreach (JsonNode? n in relations.Concat(wars))
        {
            if (n is not JsonObject xo || !ValidPair(xo, out long a, out _) || (me.HasValue && a != me.Value))
                throw new InvalidDataException("Other seat's diplomacy");
        }
        foreach (JsonNode? n in relations)
        {
            var xo = (JsonObject)n!;
            if (xo.TryGetPropertyValue("liege", out JsonNode? liegeNode) && liegeNode != null)
            {
                string? state = ObserverJson.GetStrOrNull(xo, "state");
                ObserverJson.Require(
                    ObserverJson.IsExactInt(liegeNode, out long liege) &&
                    (liege == ReadLong(xo["a"]) || liege == ReadLong(xo["b"])) &&
                    (state == "VassalToLiege" || state == "LiegeToVassal"),
                    "Unrelated liege");
            }
        }
        if (me.HasValue)
        {
            foreach (JsonNode? n in wars)
            {
                var xo = (JsonObject)n!;
                ObserverJson.Require(!xo.TryGetPropertyValue("maximumB", out JsonNode? mb) || mb == null,
                    "Opponent's private war scale");
            }
        }
        foreach (JsonNode? sn in seats)
        {
            var seat = (JsonObject)sn!;
            JsonArray? exchanges = ObserverJson.GetArr(seat, "exchanges");
            if (exchanges == null) continue;
            long seatId = ReadLong(seat["id"]);
            bool participant = ObserverJson.GetBoolOrFalse(seat, "participant");
            foreach (JsonNode? xn in exchanges)
            {
                if (xn is not JsonObject x || !KeySetEquals(x, ExchangeKeys))
                    throw new InvalidDataException("Invalid exchange");
                string? kind = ObserverJson.GetStrOrNull(x, "kind");
                string? state = ObserverJson.GetStrOrNull(x, "state");
                ObserverJson.Require(kind != null && state != null && ExchangeStates.TryGetValue(kind, out var okStates) && okStates.Contains(state),
                    "Invalid exchange");
                ObserverJson.Require(participant && (!me.HasValue || seatId == me.Value) &&
                                     ValidPair(x, out long a, out long b) && (seatId == a || seatId == b),
                    "Unrelated parties");
                if (x["amount"] != null)
                {
                    ObserverJson.Require(kind == "Demand" && ObserverJson.IsNumber(x["amount"], out _, out double amt) && amt >= 0,
                        "Invalid amount");
                }
                if (x["since"] != null)
                {
                    ObserverJson.Require(ObserverJson.IsExactInt(x["since"], out long since) && since >= 0 && since <= turn,
                        "Invalid proposal time");
                }
                if (state == "Draft")
                {
                    ObserverJson.Require(ReadLong(x["a"]) == seatId && x["since"] == null,
                        "Another seat's private draft");
                }
            }
        }
    }


    internal static void ValidateActivity(JsonNode? rowNode, long count)
    {
        if (rowNode is not JsonObject row || !KeySetEquals(row, ActivityKeys))
            throw new InvalidDataException("Unexpected event data");
        string? name = ObserverJson.GetStrOrNull(row, "name");
        string? outcome = ObserverJson.GetStrOrNull(row, "outcome");
        ObserverJson.Require(
            ObserverJson.IsExactInt(row["seat"], out long seat) && seat >= 0 && seat < count &&
            outcome != null && ActivityOutcomes.Contains(outcome) &&
            name != null && ActivityNameRegex.IsMatch(name) &&
            OptInt(row, "round", 0, Int32Max) && OptInt(row, "at", 0, Int32Max),
            "Unexpected event data");
    }

    internal static void Validate(JsonObject frame, JsonObject point, string scope, long count)
    {
        if (frame.TryGetPropertyValue("nativeTurnLimit", out JsonNode? ntl))
            ObserverJson.Require(ObserverJson.IsExactInt(ntl, out long n) && n > 0 && n < Int32Max, "Invalid native game clock");
        long pointTurn = RequireInt(point, "turn", "Invalid point turn");
        if (frame.TryGetPropertyValue("podium", out JsonNode? podNode))
            ValidatePodium(podNode, scope, pointTurn, count);

        var coreKeys = new HashSet<string>(frame.Select(kv => kv.Key), StringComparer.Ordinal);
        coreKeys.ExceptWith(OptionalFrameKeys);
        ObserverJson.Require(coreKeys.SetEquals(FrameFields) &&
                             ObserverJson.GetStrOrNull(frame, "scope") == scope &&
                             ObserverJson.IsExactInt(frame["turn"], out long fTurn) && fTurn == pointTurn,
            "Mismatched observation or unknown fields");
        JsonNode? pFrame = point["frame"];
        ObserverJson.Require(pFrame == null || (ObserverJson.IsExactInt(pFrame, out long pf) &&
                                                ObserverJson.IsExactInt(frame["frame"], out long ff) && pf == ff),
            "Mismatched sample");

        long width = RequireInt(frame, "width", "Invalid map");
        long height = RequireInt(frame, "height", "Invalid map");
        long size = width * height;
        ObserverJson.Require(size > 0 && size <= MaxMapSize, "Invalid map");
        HashSet<long> live = ValidateTiles(frame, size);

        JsonArray seats = RequireArr(frame, "seats", "Invalid seats");
        foreach (JsonNode? sn in seats)
        {
            var s = sn as JsonObject ?? throw new InvalidDataException("Invalid seat row");
            ObserverJson.Require(OptInt(s, "warCounter", 0, count - 1), "Invalid diplomatic counter");
        }

        if (scope == "god")
        {
            string? cov = ObserverJson.GetStrOrNull(frame, "coverage");
            ObserverJson.Require(cov == "combined" || cov == "world", "Invalid coverage");
            if (cov == "world") ObserverJson.Require(live.Count == size, "World is incomplete");
        }
        else
        {
            ValidatePlayerScope(frame, scope, count, size, live);
        }

        if (frame.TryGetPropertyValue("lateGame", out JsonNode? lg))
            ValidateLateGame(lg, scope, frame, count, live);
        Diplomacy(frame, count);
        foreach (JsonNode? row in RequireArr(frame, "activity", "Invalid activity"))
            ValidateActivity(row, count);
    }

    private static void ValidatePodium(JsonNode? podNode, string scope, long pointTurn, long count)
    {
        if (scope != "god" || podNode is not JsonObject end)
            throw new InvalidDataException("Invalid scoreboard context");
        var keys = new HashSet<string>(end.Select(kv => kv.Key), StringComparer.Ordinal);
        ObserverJson.Require(keys.Contains("turn") && keys.Contains("standings") &&
                             keys.All(k => k == "turn" || k == "standings" || k == "tieBreakAuditBadge") &&
                             ObserverJson.IsExactInt(end["turn"], out long endTurn) &&
                             (endTurn == pointTurn || endTurn == pointTurn + 1),
            "Invalid scoreboard context");
        if (end.TryGetPropertyValue("tieBreakAuditBadge", out JsonNode? badgeNode) && badgeNode != null)
        {
            ObserverJson.Require(ObserverJson.IsStr(badgeNode, out string badge) && TieBreakAuditBadges.Contains(badge),
                "Invalid podium tie-break audit badge");
        }
        JsonArray ranks = RequireArr(end, "standings", "Invalid game standings");
        ObserverJson.Require(ranks.Count == count, "Invalid game standings");
        var seen = new SortedSet<long>();
        foreach (JsonNode? rn in ranks)
        {
            if (rn is not JsonObject ro || ro.Count != 2 || !ro.ContainsKey("seat") || !ro.ContainsKey("fame") ||
                !ObserverJson.IsExactInt(ro["seat"], out long seat) ||
                !ObserverJson.IsNumber(ro["fame"], out _, out _))
                throw new InvalidDataException("Invalid game standings");
            seen.Add(seat);
        }
        ObserverJson.Require(seen.Count == count && seen.Min == 0 && seen.Max == count - 1, "Invalid game standings");
    }

    private static HashSet<long> ValidateTiles(JsonObject frame, long size)
    {
        JsonArray tiles = RequireArr(frame, "tiles", "Invalid cell");
        int terrainLen = RequireArr(frame, "terrain", "Invalid terrain").Count;
        int labelsLen = RequireArr(frame, "labels", "Invalid labels").Count;
        var seen = new HashSet<long>();
        var live = new HashSet<long>();
        foreach (JsonNode? tn in tiles)
        {
            if (tn is not JsonArray t || t.Count != 8) throw new InvalidDataException("Invalid cell");
            long[] vals = new long[8];
            for (int i = 0; i < 8; i++)
            {
                if (i == 2 && t[i] == null) continue;
                ObserverJson.Require(ObserverJson.IsExactInt(t[i], out vals[i]), "Invalid cell");
            }
            ObserverJson.Require(vals[0] >= 0 && vals[0] < size && seen.Add(vals[0]) &&
                                 vals[1] >= 0 && vals[1] < terrainLen &&
                                 vals[6] >= 0 && vals[6] < labelsLen && vals[7] >= 0 && vals[7] < labelsLen,
                "Invalid cell");
            if ((vals[4] & 4) != 0)
                ObserverJson.Require(vals[3] == NoneIndex && vals[6] == 0 && vals[7] == 0, "Live attributes in fog");
            else
                live.Add(vals[0]);
        }
        return live;
    }

    private static void ValidatePlayerScope(JsonObject frame, string scope, long count, long size, HashSet<long> live)
    {
        ObserverJson.Require(ScopeSeatRegex.IsMatch(scope), "Not a seat view");
        long me = long.Parse(scope.AsSpan(1), CultureInfo.InvariantCulture);
        ObserverJson.Require(ObserverJson.GetStrOrNull(frame, "coverage") == "player" && me >= 0 && me < count,
            "Not a seat view");
        JsonArray seats = RequireArr(frame, "seats", "Invalid seats");
        var parts = seats.OfType<JsonObject>().Where(s => ObserverJson.GetBoolOrFalse(s, "participant"))
            .Select(s => ReadLong(s["id"])).ToList();
        ObserverJson.Require(parts.Count == 1 && parts[0] == me, "Seat mismatch");
        LimitScores(frame, scope);
        foreach (JsonObject row in RequireArr(frame, "seats", "Invalid seats").OfType<JsonObject>())
        {
            if (ReadLong(row["id"]) == me) continue;
            foreach (string k in PrivateSeatMetrics.Concat(PrivateSeatExtras))
                ObserverJson.Require(!row.TryGetPropertyValue(k, out JsonNode? v) || v == null, "Opponent's private metrics");
            if (row.TryGetPropertyValue("blockers", out JsonNode? blockersNode) && blockersNode != null)
                ObserverJson.Require(blockersNode is JsonArray ba && ba.Count == 0, "Opponent's private metrics");
        }
        foreach (JsonObject c in RequireArr(frame, "cities", "Invalid cities").OfType<JsonObject>())
        {
            if (ReadLong(c["seat"]) == me) continue;
            ObserverJson.Require((!c.ContainsKey("production") || c["production"] == null) &&
                                 (!c.ContainsKey("original") || c["original"] == null) &&
                                 (!c.ContainsKey("people") || c["people"] == null),
                "Other player's city controls");
        }
        foreach (JsonObject a in RequireArr(frame, "forces", "Invalid forces").OfType<JsonObject>())
        {
            if (ObserverJson.IsExactInt(a["seat"], out long fs) && fs == me) continue;
            ObserverJson.Require((!a.ContainsKey("operation") || a["operation"] == null || ObserverJson.GetStrOrNull(a, "operation") == string.Empty) &&
                                 (!a.ContainsKey("turns") || a["turns"] == null),
                "Another player's operation in this view");
        }
        var ids = new HashSet<long>();
        foreach (JsonObject s in RequireArr(frame, "seats", "Invalid seats").Concat(RequireArr(frame, "peoples", "Invalid peoples")).OfType<JsonObject>())
            if (ObserverJson.IsExactInt(s["id"], out long id)) ids.Add(id);
        foreach (JsonArray t in RequireArr(frame, "tiles", "Invalid tiles").OfType<JsonArray>())
            ObserverJson.Require(ObserverJson.IsExactInt(t[3], out long ow) && (ow == NoneIndex || ids.Contains(ow)), "Unknown territorial owner");
        foreach (JsonObject x in RequireArr(frame, "forces", "Invalid forces").Concat(RequireArr(frame, "cities", "Invalid cities")).OfType<JsonObject>())
            ObserverJson.Require(ObserverJson.IsExactInt(x["at"], out long at) && live.Contains(at) &&
                                 ObserverJson.IsExactInt(x["seat"], out long sid) && ids.Contains(sid),
                "Live overlay outside player sight");
        foreach (JsonObject p in RequireArr(frame, "projects", "Invalid projects").OfType<JsonObject>())
            ObserverJson.Require(ObserverJson.IsExactInt(p["at"], out long at) && (at == NoneIndex || live.Contains(at)),
                "Live overlay outside player sight");
        foreach (JsonObject b in RequireArr(frame, "battles", "Invalid battles").OfType<JsonObject>())
            ValidateBattleFoW(b, me, size, live, ids);
        foreach (string key in new[] { "resources", "activity", "projects", "accounts" })
        {
            foreach (JsonObject x in RequireArr(frame, key, "Invalid " + key).OfType<JsonObject>())
                ObserverJson.Require(ObserverJson.IsExactInt(x["seat"], out long sid) && sid == me, "Different seat in " + key);
        }
    }

    private static void ValidateBattleFoW(JsonObject b, long me, long size, HashSet<long> live, HashSet<long> ids)
    {
        JsonArray? sides = ObserverJson.GetArr(b, "sides");
        bool bPart = ObserverJson.GetBoolOrFalse(b, "participant");
        if (sides != null)
        {
            foreach (JsonObject sx in sides.OfType<JsonObject>())
            {
                ObserverJson.Require(ObserverJson.IsExactInt(sx["seat"], out long ss) && ss == me, "Another participant's controls");
                JsonObject? siege = ObserverJson.GetObj(sx, "siege");
                if (siege != null)
                {
                    long a = RequireInt(b, "a", "Unrelated siege report");
                    long bb = RequireInt(b, "b", "Unrelated siege report");
                    long bs = RequireInt(siege, "besieger", "Unrelated siege report");
                    long df = RequireInt(siege, "defender", "Unrelated siege report");
                    ObserverJson.Require(bPart && a != bb && (me == a || me == bb) &&
                                         ((bs == a && df == bb) || (bs == bb && df == a)), "Unrelated siege report");
                }
            }
        }
        if (!bPart)
        {
            foreach (string k in new[] { "arena", "points", "sides", "walls", "units" })
            {
                JsonNode? v = b.ContainsKey(k) ? b[k] : null;
                ObserverJson.Require(v == null || (v is JsonArray arr && arr.Count == 0), "Private battle overlay");
            }
            ObserverJson.Require(ObserverJson.IsExactInt(b["playing"], out long pl) && pl == NoneIndex &&
                                 ObserverJson.GetStrOrNull(b, "state") == "Observed", "Private battle overlay");
        }
        foreach (JsonNode? t in ObserverJson.GetArr(b, "arena") ?? new JsonArray())
            ObserverJson.Require(ObserverJson.IsExactInt(t, out long ti) && live.Contains(ti), "Invisible battlefield overlay");
        foreach (JsonObject x in (ObserverJson.GetArr(b, "points") ?? new JsonArray()).Concat(RequireArr(b, "walls", "Invalid walls")).OfType<JsonObject>())
            ObserverJson.Require(ObserverJson.IsExactInt(x["at"], out long at) && live.Contains(at), "Invisible battlefield overlay");
        string? bState = ObserverJson.GetStrOrNull(b, "state");
        bool tactical = sides != null && sides.Count > 0 && bPart &&
                        (bState == "ContenderRound" || bState == "ContenderRoundAcknowledge");
        JsonArray units = RequireArr(b, "units", "Invalid units");
        foreach (JsonObject u in units.OfType<JsonObject>())
        {
            long at = RequireInt(u, "at", "Unverified tactical contact");
            bool sightOnly = ObserverJson.GetBoolOrFalse(u, "sightOnly");
            ObserverJson.Require(at >= 0 && at < size && ObserverJson.IsExactInt(u["seat"], out long us) && ids.Contains(us) &&
                                 ((live.Contains(at) && !sightOnly) || (!live.Contains(at) && tactical && sightOnly)),
                "Unverified tactical contact");
        }
        bool siteOk = (ObserverJson.IsExactInt(b["at"], out long bat) && live.Contains(bat)) ||
                      (b["at"] == null && bPart) ||
                      units.OfType<JsonObject>().Any(u => ObserverJson.IsExactInt(u["at"], out long uat) &&
                                                          ObserverJson.IsExactInt(b["at"], out long ba) && uat == ba &&
                                                          ObserverJson.GetBoolOrFalse(u, "sightOnly"));
        ObserverJson.Require(siteOk, "Invisible battle site");
    }


    private static void AssertFiniteJson(JsonNode? node)
    {
        if (node is JsonObject o) { foreach (var kv in o) AssertFiniteJson(kv.Value); }
        else if (node is JsonArray a) { foreach (var item in a) AssertFiniteJson(item); }
        else if (node is JsonValue v && v.TryGetValue<double>(out double d) && !double.IsFinite(d))
            throw new InvalidDataException("Non-finite number in display projection");
    }

    private static bool KeySetSubset(JsonObject o, HashSet<string> allowed) => o.All(kv => allowed.Contains(kv.Key));
    private static bool KeySetEquals(JsonObject o, HashSet<string> expected) => o.Count == expected.Count && KeySetSubset(o, expected);
    private static JsonArray RequireArr(JsonObject o, string key, string msg) => ObserverJson.GetArr(o, key) ?? throw new InvalidDataException(msg);
    private static string RequireStr(JsonObject o, string key, string msg) => ObserverJson.GetStrOrNull(o, key) ?? throw new InvalidDataException(msg);
    internal static long ReadLong(JsonNode? node) =>
        ObserverJson.IsExactInt(node, out long n) ? n : throw new InvalidDataException("Expected exact integer");

    private static long RequireInt(JsonObject o, string key, string msg) =>
        o.TryGetPropertyValue(key, out JsonNode? v) && ObserverJson.IsExactInt(v, out long n) ? n : throw new InvalidDataException(msg);
}
