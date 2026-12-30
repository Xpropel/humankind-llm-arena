using System.Text.Json.Nodes;

namespace HumankindArena.Observer;

/// <summary>
/// C# port of tools/Observer/case_recording.py (operator-only bounded case recorder helpers).
/// Never advances the game, reads model prompts/responses, or issues orders.
/// </summary>
internal static class CaseRecordingPort
{
    private static readonly HashSet<string> ExcludedPublicTools = new(StringComparer.Ordinal)
    {
        "map_atlas", "map_city", "map_hex", "map_pins", "map_route", "send_message"
    };

    internal static bool Matches(JsonObject overview, JsonObject doc)
    {
        JsonObject? session = ObserverJson.GetObj(overview, "Session");
        JsonObject? spectator = ObserverJson.GetObj(overview, "Spectator");
        JsonObject? plan = ObserverJson.GetObj(doc, "Plan");
        JsonObject? players = ObserverJson.GetObj(plan, "Players");
        if (session == null || plan == null || players == null) return false;
        if (!ObserverJson.IsExactInt(doc["Turn"], out long first) ||
            !ObserverJson.IsExactInt(players["Turns"], out long dur) ||
            !ObserverJson.IsExactInt(plan["SeatCount"], out long seatCount) ||
            !ObserverJson.IsExactInt(doc["EndFrame"], out long endFrame) ||
            !ObserverJson.IsExactInt(overview["SandboxFrame"], out long curFrame) ||
            !ObserverJson.IsExactInt(overview["Turn"], out long curTurn) ||
            !ObserverJson.IsExactInt(overview["NumberOfMajorEmpires"], out long majorCount))
        {
            return false;
        }
        long last = first + dur;
        bool prepHeld = ObserverJson.GetStrOrNull(session, "PreparationState") == "Held";
        bool resultHeld = ObserverJson.GetBoolOrFalse(session, "PreparationResultHeld");
        bool loadingVisible = session.TryGetPropertyValue("LoadingScreenVisible", out JsonNode? lv) &&
                              ObserverJson.IsBool(lv, out bool lb) && lb;
        return ObserverJson.GetBoolOrFalse(overview, "IsInGame") &&
               !loadingVisible &&
               session.TryGetPropertyValue("LoadingScreenVisible", out _) &&
               ObserverJson.GetStrOrNull(session, "PreparationId") == ObserverJson.GetStrOrNull(doc, "PreparationId") &&
               prepHeld &&
               ObserverJson.GetBoolOrFalse(spectator, "AllAiAutoPlay") &&
               ObserverJson.GetStrOrNull(overview, "LoadId") == ObserverJson.GetStrOrNull(doc, "LoadId") &&
               ObserverJson.GetStrOrNull(overview, "GameId") == ObserverJson.GetStrOrNull(doc, "GameId") &&
               majorCount == seatCount &&
               curFrame >= endFrame &&
               curTurn >= first && curTurn <= last &&
               (curTurn < last || resultHeld);
    }

    internal static Dictionary<string, string> BuildObserverHeaders(JsonObject doc) => new(StringComparer.Ordinal)
    {
        ["X-Arena-Observer"] = "1",
        ["X-Arena-Game"] = ObserverJson.GetStrOrNull(doc, "GameId") ?? string.Empty,
        ["X-Arena-Session"] = ObserverJson.GetStrOrNull(doc, "LoadId") ?? string.Empty
    };

    internal static string FormatObservationUnavailable(Exception exc) =>
        $"Observation unavailable ({exc.GetType().Name})";

    internal static string FormatRecordedWithoutActionList(Exception exc) =>
        $"Recorded without an action list ({exc.GetType().Name})";

    internal static string? RunForCase(string runsDir, JsonObject doc) =>
        RunForCase(runsDir, doc, stats: null);

    internal static string? RunForCase(string runsDir, JsonObject doc, JsonObject? stats)
    {
        if (!Directory.Exists(runsDir)) return null;
        var found = new List<string>();
        var skipped = new List<string>();
        JsonObject? plan = ObserverJson.GetObj(doc, "Plan");
        JsonObject? players = ObserverJson.GetObj(plan, "Players");
        JsonArray? seatsArr = ObserverJson.GetArr(players, "Seats");
        if (plan == null || players == null || seatsArr == null) return null;
        if (!ObserverJson.IsExactInt(doc["Turn"], out long docTurn) ||
            !ObserverJson.IsExactInt(players["Turns"], out long docTurns))
        {
            return null;
        }
        var expectedSeats = ReadSortedSeatList(seatsArr);
        if (expectedSeats == null || expectedSeats.Count == 0) return null;
        foreach (string dir in Directory.EnumerateDirectories(runsDir).OrderBy(d => d, StringComparer.Ordinal))
        {
            string marker = Path.Combine(dir, "scenario_reference.json");
            if (!File.Exists(marker)) continue;
            try
            {
                var info = new FileInfo(marker);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0 || info.Length > 16384) continue;
                JsonObject r = ObserverJson.ReadObject(marker);
                if (!ObserverJson.GetBoolOrFalse(r, "Verified")) continue;
                if (ObserverJson.GetStrOrNull(r, "Id") != ObserverJson.GetStrOrNull(doc, "PreparationId")) continue;
                if (!SameScalar(r["FingerprintVersion"], doc["FingerprintVersion"]) ||
                    ObserverJson.GetStrOrNull(r, "Fingerprint") != ObserverJson.GetStrOrNull(doc, "Fingerprint") ||
                    ObserverJson.GetStrOrNull(r, "GameId") != ObserverJson.GetStrOrNull(doc, "GameId") ||
                    ObserverJson.GetStrOrNull(r, "LoadId") != ObserverJson.GetStrOrNull(doc, "LoadId") ||
                    !SameScalar(r["Turn"], doc["Turn"]))
                {
                    continue;
                }
                if (!ObserverJson.IsExactInt(r["StopTurn"], out long stopTurn) || stopTurn != docTurn + docTurns)
                    continue;
                JsonArray? rPlayers = ObserverJson.GetArr(r, "Players");
                var actualSeats = rPlayers == null ? null : ReadSortedSeatList(rPlayers);
                if (actualSeats == null || !expectedSeats.SequenceEqual(actualSeats))
                    continue;
                found.Add(dir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
            {
                skipped.Add(ex.GetType().Name);
                continue;
            }
        }
        if (skipped.Count > 0)
        {
            if (stats != null)
            {
                long prev = stats.TryGetPropertyValue("skipped_markers", out JsonNode? ps) &&
                            ObserverJson.IsExactInt(ps, out long pv) ? pv : 0L;
                stats["skipped_markers"] = prev + skipped.Count;
                stats["last_skip_error"] = skipped[^1];
            }
            Console.Error.WriteLine($"Observer skipped {skipped.Count} malformed scenario_reference.json ({skipped[0]})");
        }
        return found.Count == 1 ? found[0] : null;
    }

    internal static List<JsonObject> FilterPublicToolEvents(IEnumerable<JsonObject> rows, HashSet<long> playerSeats)
    {
        var result = new List<JsonObject>();
        foreach (JsonObject row in rows)
        {
            if (!ObserverJson.IsExactInt(row["EmpireIndex"], out long seat) || !playerSeats.Contains(seat))
                continue;
            string? toolName = ObserverJson.GetStrOrNull(row, "ToolName");
            if (string.IsNullOrEmpty(toolName) || ExcludedPublicTools.Contains(toolName))
                continue;
            // Whitelist public fields only; drop ArgumentsJson / private text.
            result.Add(ObserverJson.Pick(row, "EmpireIndex", "Round", "Turn", "ToolName", "Succeeded"));
        }
        return result;
    }

    internal sealed class SessionSampler
    {
        private readonly JsonObject _doc;
        private readonly string _runsDir;
        private readonly Func<string, JsonObject, JsonObject> _fetch;
        private readonly HashSet<(long Turn, long Frame)> _seenFrames = new();
        private readonly int _limit;
        public int SampleCount { get; private set; }
        public string Reason { get; private set; } = string.Empty;
        public string? MatchedRunDir { get; private set; }
        public JsonObject ScanStats { get; } = new();

        public SessionSampler(string runsDir, JsonObject doc, int limit, Func<string, JsonObject, JsonObject> fetch)
        {
            ObserverJson.Require(ObserverJson.GetBoolOrFalse(doc, "ConditionsMet"), "Verified case required.");
            ObserverJson.Require(limit > 0, "Positive sample limit required.");
            _runsDir = runsDir;
            _doc = doc;
            _limit = limit;
            _fetch = fetch;
        }

        public bool Step()
        {
            try
            {
                if (MatchedRunDir == null)
                {
                    MatchedRunDir = RunForCase(_runsDir, _doc, ScanStats);
                    if (MatchedRunDir == null)
                    {
                        Reason = "Unmatched run";
                        return false;
                    }
                }
                JsonObject overview;
                try
                {
                    overview = _fetch("game/overview?fresh=false&cacheOnly=true", _doc);
                }
                catch (WatchHttpException ex) when (ex.StatusCode is 409 or 503)
                {
                    return true;
                }
                if (!Matches(overview, _doc))
                {
                    Reason = "No matching case in progress";
                    return false;
                }
                bool done = ObserverJson.GetBoolOrFalse(ObserverJson.GetObj(overview, "Session"), "PreparationResultHeld");
                if (ObserverJson.IsExactInt(overview["Turn"], out long turn) &&
                    ObserverJson.IsExactInt(overview["SandboxFrame"], out long frame) &&
                    _seenFrames.Add((turn, frame)))
                {
                    JsonObject world;
                    try
                    {
                        world = _fetch("spectator/god-view?includeHexes=true&fresh=false&cacheOnly=true", _doc);
                    }
                    catch (WatchHttpException ex) when (ex.StatusCode is 409 or 503)
                    {
                        _seenFrames.Remove((turn, frame));
                        return true;
                    }
                    JsonObject? wOv = ObserverJson.GetObj(world, "Overview");
                    if (wOv == null || !Matches(wOv, _doc))
                    {
                        Reason = "Different case or result";
                        return false;
                    }
                    SampleCount++;
                    done = ObserverJson.GetBoolOrFalse(ObserverJson.GetObj(wOv, "Session"), "PreparationResultHeld");
                }
                if (done)
                {
                    Reason = "Result reached";
                    return false;
                }
                if (SampleCount >= _limit)
                {
                    Reason = "Sample limit";
                    return false;
                }
                return true;
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or WatchHttpException or System.Text.Json.JsonException or ArgumentException)
            {
                Reason = FormatObservationUnavailable(ex);
                return false;
            }
        }

        public bool TryFinalizeLink(Action linkAction)
        {
            if (SampleCount <= 0) return false;
            try
            {
                if (MatchedRunDir == RunForCase(_runsDir, _doc, ScanStats))
                {
                    linkAction();
                    return true;
                }
                return false;
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException)
            {
                Reason = FormatRecordedWithoutActionList(ex);
                return false;
            }
        }
    }

    private static List<long>? ReadSortedSeatList(JsonArray arr)
    {
        var list = new List<long>(arr.Count);
        foreach (JsonNode? item in arr)
        {
            if (!ObserverJson.IsExactInt(item, out long seat) || seat < 0)
                return null;
            list.Add(seat);
        }
        list.Sort();
        return list;
    }

    internal static int RunCli(string[] args)
    {
        if (args.Length == 3 && args[0] == "--match")
        {
            JsonObject overview = ObserverJson.ReadObject(Path.GetFullPath(args[1]));
            JsonObject doc = ObserverJson.ReadObject(Path.GetFullPath(args[2]));
            bool matched = Matches(overview, doc);
            Console.WriteLine(new JsonObject { ["matched"] = matched }.ToJsonString());
            return matched ? 0 : 1;
        }
        if (args.Length == 3 && args[0] == "--run-for-case")
        {
            JsonObject doc = ObserverJson.ReadObject(Path.GetFullPath(args[2]));
            string? runDir = RunForCase(Path.GetFullPath(args[1]), doc);
            Console.WriteLine(new JsonObject { ["runDir"] = runDir }.ToJsonString());
            return runDir != null ? 0 : 1;
        }
        Console.Error.WriteLine("Usage: case-recording (--match <overview.json> <doc.json> | --run-for-case <runsDir> <doc.json>)");
        return 2;
    }

    private static bool SameScalar(JsonNode? a, JsonNode? b) =>
        (a?.ToJsonString() ?? "null") == (b?.ToJsonString() ?? "null");
}
