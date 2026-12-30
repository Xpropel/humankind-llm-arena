using System.Text.Json.Nodes;

namespace HumankindArena.Observer;

internal static partial class ObserverSelfTest
{
    private static void RunCaseAndLiveTests(Action<bool, string> check)
    {
        // 1. test_case_recording.py: exact trial matching, dedupe, cacheOnly, held stop, map_ping filter.
        string tmp = Path.Combine(Path.GetTempPath(), "obs_cl_st_" + Guid.NewGuid().ToString("N"));
        try
        {
            string runsDir = Path.Combine(tmp, "runs");
            string runDir = Path.Combine(runsDir, "test");
            Directory.CreateDirectory(runDir);
            string prep = new string('a', 32);
            string fp = new string('f', 64);
            string sha = new string('b', 64);
            var doc = new JsonObject
            {
                ["Schema"] = 2, ["GameId"] = "same", ["LoadId"] = "demo", ["Turn"] = 300, ["EndFrame"] = 12,
                ["PreparationId"] = prep, ["FingerprintVersion"] = 5, ["Fingerprint"] = fp,
                ["ConditionsMet"] = true, ["Failures"] = new JsonArray(),
                ["Plan"] = new JsonObject
                {
                    ["SourceTurn"] = 300, ["TargetTurn"] = 300, ["SeatCount"] = 2, ["SourceSha256"] = sha,
                    ["Players"] = new JsonObject { ["Seats"] = new JsonArray(1), ["Turns"] = 1 }
                }
            };
            var marker = new JsonObject
            {
                ["Verified"] = true, ["Players"] = new JsonArray(1), ["Id"] = prep, ["GameId"] = "same",
                ["LoadId"] = "demo", ["Turn"] = 300, ["StopTurn"] = 301, ["FingerprintVersion"] = 5, ["Fingerprint"] = fp
            };
            string markerPath = Path.Combine(runDir, "scenario_reference.json");
            File.WriteAllBytes(markerPath, RecordWatchLibrary.Encode(marker));

            bool matchOk = CaseRecordingPort.RunForCase(runsDir, doc) == runDir;
            foreach (var (key, val) in new (string, JsonNode)[]
            {
                ("Players", new JsonArray(0)),
                ("Players", new JsonArray(false)),
                ("Players", new JsonArray(1.5)),
                ("Players", new JsonArray(0L - 1L)),
                ("Fingerprint", JsonValue.Create("other")),
                ("Turn", JsonValue.Create(302)),
                ("LoadId", JsonValue.Create("other")),
                ("Verified", JsonValue.Create(false))
            })
            {
                var bad = (JsonObject)marker.DeepClone();
                bad[key] = val.DeepClone();
                File.WriteAllBytes(markerPath, RecordWatchLibrary.Encode(bad));
                if (CaseRecordingPort.RunForCase(runsDir, doc) != null) matchOk = false;
            }
            File.WriteAllBytes(markerPath, RecordWatchLibrary.Encode(marker));
            check(matchOk, "test_case_recording exact trial match rejects mutated markers");

            var world = MakeObserverWorld(300, "demo");
            world["Overview"]!["Session"] = new JsonObject
            {
                ["PreparationId"] = prep, ["PreparationState"] = "Held",
                ["PreparationResultHeld"] = false, ["LoadingScreenVisible"] = false
            };
            world["Overview"]!["Spectator"] = new JsonObject { ["AllAiAutoPlay"] = true };
            var routes = new List<string>();
            var sampler = new CaseRecordingPort.SessionSampler(runsDir, doc, 5, (route, _) =>
            {
                routes.Add(route);
                return route.StartsWith("game/overview", StringComparison.Ordinal)
                    ? world["Overview"]!.AsObject()
                    : world;
            });
            bool s1 = sampler.Step();
            bool s2 = sampler.Step();
            world["Overview"]!["LoadId"] = "other";
            bool s3 = sampler.Step();
            check(s1 && s2 && !s3 && sampler.SampleCount == 1 &&
                  routes.Count(r => r.StartsWith("spectator", StringComparison.Ordinal)) == 1 &&
                  routes.All(r => !r.Contains("fresh=true", StringComparison.Ordinal)),
                "test_case_recording dedupes frames, forbids fresh=true, stops on LoadId change");

            var heldWorld = MakeObserverWorld(301, "demo");
            heldWorld["Overview"]!["Session"] = new JsonObject
            {
                ["PreparationId"] = prep, ["PreparationState"] = "Held",
                ["PreparationResultHeld"] = true, ["LoadingScreenVisible"] = false
            };
            heldWorld["Overview"]!["Spectator"] = new JsonObject { ["AllAiAutoPlay"] = true };
            var heldSampler = new CaseRecordingPort.SessionSampler(runsDir, doc, 5, (route, _) =>
                route.StartsWith("game/overview", StringComparison.Ordinal) ? heldWorld["Overview"]!.AsObject() : heldWorld);
            bool heldStep = heldSampler.Step();
            check(!heldStep && heldSampler.SampleCount == 1 && heldSampler.Reason.Contains("Result reached", StringComparison.Ordinal),
                "test_case_recording stops cleanly on PreparationResultHeld");

            string[] toolNames = { "map_ping", "map_atlas", "map_city", "map_hex", "map_pins", "map_route", "send_message", "city_queue" };
            var toolRows = toolNames.Select(n => new JsonObject
            {
                ["EmpireIndex"] = 1, ["Round"] = 1, ["Turn"] = 301, ["ToolName"] = n,
                ["ArgumentsJson"] = "private", ["Succeeded"] = true
            }).ToList();
            toolRows.Add(new JsonObject { ["EmpireIndex"] = 0, ["Round"] = 1, ["Turn"] = 301, ["ToolName"] = "move_army", ["Succeeded"] = true });
            var filtered = CaseRecordingPort.FilterPublicToolEvents(toolRows, new HashSet<long> { 1 });
            var keptNames = filtered.Select(r => ObserverJson.GetStrOrNull(r, "ToolName")).ToArray();
            check(keptNames.SequenceEqual(new[] { "map_ping", "city_queue" }) &&
                  filtered.All(r => !r.ContainsKey("ArgumentsJson")),
                "test_case_recording keeps map_ping/city_queue and strips send_message/lenses/private args");

            File.Delete(markerPath);
            int unmCalls = 0;
            var unmSampler = new CaseRecordingPort.SessionSampler(runsDir, doc, 5, (_, _) => { unmCalls++; return new JsonObject(); });
            check(!unmSampler.Step() && unmCalls == 0 && unmSampler.SampleCount == 0,
                "test_case_recording exits without reading unmatched game");

            // R28: Matches rejects overview missing LoadingScreenVisible.
            var ovMissingLoad = (JsonObject)world["Overview"]!.DeepClone();
            ovMissingLoad["Session"]!.AsObject().Remove("LoadingScreenVisible");
            check(!CaseRecordingPort.Matches(ovMissingLoad, doc),
                "test_case_recording R28 Matches rejects missing LoadingScreenVisible");
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }

        // 2. test_live.py: FameLeaderboardEnabled stripping via ExportWatchValidators.LimitScores.
        bool liveBoardOk = true;
        object?[] boardModes = { false, null, "true", 1, true };
        foreach (object? mode in boardModes)
        {
            var f = MakeValidFrame("e1", 300);
            f["fameLeaderboardEnabled"] = mode switch
            {
                bool b => JsonValue.Create(b),
                int i => JsonValue.Create(i),
                string s => JsonValue.Create(s),
                _ => (JsonNode?)null
            };
            f["seats"]![0]!["fame"] = 48000; f["seats"]![0]!["rank"] = 0;
            f["seats"]![1]!["fame"] = 72001; f["seats"]![1]!["rank"] = 1;
            ExportWatchValidators.LimitScores(f, "e1");
            bool isEnabled = mode is bool mb && mb;
            if (!isEnabled)
            {
                if (f["fameLeaderboardEnabled"] != null && (mode is bool || ObserverJson.IsBool(f["fameLeaderboardEnabled"], out _)) && mode is not bool)
                    liveBoardOk = false;
                JsonObject first = f["seats"]![0]!.AsObject();
                JsonObject second = f["seats"]![1]!.AsObject();
                if (ExportWatchValidators.ReadLong(first["id"]) != 1 || first["rank"] != null || second["fame"] != null)
                    liveBoardOk = false;
            }
            else if (ExportWatchValidators.ReadLong(f["seats"]![0]!["fame"]) != 48000)
            {
                liveBoardOk = false;
            }
        }
        check(liveBoardOk, "test_live FameLeaderboardEnabled gates foreign score/rank safely");

        // 3. test_telegrams.py: strict TelegramId Int64 bounds and scope validation.
        long noneSeat = 0L - 1L;
        var validIds = new long[] { 1L, 1L << 31, (1L << 53) + 23L, long.MaxValue };
        bool tgOk = validIds.All(id => ValidateTelegramRow(MakeTelegram(id, id == (1L << 31) ? noneSeat : 1L, id == (1L << 31)), "g", "first", 3));
        var badRows = new List<JsonObject>
        {
            WithField(MakeTelegram(1, 1, false), "GameId", "else"),
            WithField(MakeTelegram(1, 1, false), "LoadId", "old"),
            WithField(MakeTelegram(1, 1, false), "SenderEmpireIndex", 3),
            WithField(MakeTelegram(1, 1, false), "SenderEmpireIndex", 0.1),
            WithField(MakeTelegram(1, 1, false), "SenderEmpireIndex", true),
            WithField(MakeTelegram(1, noneSeat, false), "RecipientEmpireIndex", noneSeat),
            WithField(MakeTelegram(1, 0, false), "RecipientEmpireIndex", 0),
            WithField(MakeTelegram(1, 1, false), "Turn", 0L - 1L),
            WithField(MakeTelegram(0, 1, false), "TelegramId", 0),
            WithField(MakeTelegram(1, 1, false), "TelegramId", 0L - 1L),
            WithField(MakeTelegram(1, 1, false), "IsPublicBroadcast", true),
            WithField(MakeTelegram(1, 1, false), "Message", "   ")
        };
        tgOk &= badRows.All(r => !ValidateTelegramRow(r, "g", "first", 3));
        check(tgOk, "test_telegrams enforces Int64 decimal identity and strict scope");
    }

    private static JsonObject MakeTelegram(long id, long recipient, bool isPublic) => new()
    {
        ["GameId"] = "g", ["LoadId"] = "first", ["TelegramId"] = id, ["Turn"] = 8,
        ["SenderEmpireIndex"] = 0, ["RecipientEmpireIndex"] = recipient,
        ["IsPublicBroadcast"] = isPublic, ["Message"] = "synthetic"
    };

    private static JsonObject WithField(JsonObject obj, string key, object val)
    {
        obj[key] = val switch
        {
            bool b => JsonValue.Create(b),
            int i => JsonValue.Create(i),
            long l => JsonValue.Create(l),
            double d => JsonValue.Create(d),
            string s => JsonValue.Create(s),
            _ => (JsonNode?)null
        };
        return obj;
    }

    private static bool ValidateTelegramRow(JsonObject row, string gameId, string loadId, long seats)
    {
        long noneRec = 0L - 1L;
        if (ObserverJson.GetStrOrNull(row, "GameId") != gameId || ObserverJson.GetStrOrNull(row, "LoadId") != loadId) return false;
        if (!ObserverJson.IsExactInt(row["TelegramId"], out long id) || id <= 0) return false;
        if (!ObserverJson.IsExactInt(row["Turn"], out long turn) || turn < 0) return false;
        if (!ObserverJson.IsExactInt(row["SenderEmpireIndex"], out long sender) || sender < 0 || sender >= seats) return false;
        if (!ObserverJson.IsExactInt(row["RecipientEmpireIndex"], out long rec)) return false;
        if (!ObserverJson.IsBool(row["IsPublicBroadcast"], out bool pub)) return false;
        if (pub ? rec != noneRec : (rec < 0 || rec >= seats || rec == sender)) return false;
        string? msg = ObserverJson.GetStrOrNull(row, "Message");
        return !string.IsNullOrWhiteSpace(msg);
    }
}
