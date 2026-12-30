using System.Text.Json;
using System.Text.Json.Nodes;

public static partial class VerifyPlayerCampaignPort
{
    // Exercise the real in-process reader on the existing synthetic three-turn
    // campaign. These are subcases, independent of the CLI fixture counters.
    private static void TerminalPublicationCases(string release, int version)
    {
        if (version != 14) return;
        var temp = Directory.CreateTempSubdirectory("campaign-terminal-");
        try
        {
            string run = Path.Combine(temp.FullName, "fixture");
            string output = Path.Combine(temp.FullName, "unused.csv");
            string Field(string file) => Path.Combine(run, file);
            JsonObject ReadObject(string file) => JsonNode.Parse(File.ReadAllText(Field(file)))!.AsObject();
            var stamp = new BuildStamp(new string('1', 32), new string('2', 32), new string('3', 32),
                new string('4', 32), new string('5', 32), new string('6', 64));
            BuildFixture(run, JsonSerializer.SerializeToNode(stamp)!.AsObject(), release, version, "next", "none");
            var keys = JsonNode.Parse(DecompressGzip(File.ReadAllBytes(OpeningPath(run, 1, 0))))!
                .AsObject().Select(pair => pair.Key).ToHashSet(StringComparer.Ordinal);
            var manifest = ReadObject("match_manifest.json");
            var witness = ReadObject("native_scoreboard.json");
            var result = ReadObject("game_result.json");
            var metrics = File.ReadAllLines(Field("turn_metrics.jsonl"))
                .Select(line => JsonNode.Parse(line)!.AsObject()).ToArray();
            var latest = metrics[2]["Following"]!["Empires"]!.AsArray();
            int rank = 0;
            foreach (var item in manifest["FinalStandings"]!.AsArray())
            {
                var seat = latest[AsStrictInt(item!["EmpireIndex"])]!;
                seat["FameExact"] = item["FameExact"]!.DeepClone();
                seat["FameRank"] = rank++;
                item["IsAlive"] = seat["IsAlive"]!.DeepClone();
            }
            manifest["LatestStandings"] = latest.DeepClone();
            manifest["PluginVersion"] = release;
            manifest["StandingsObservedTurn"] = 4;
            manifest["StandingsObservedFrame"] = 38;
            metrics[2]["BeforeReadyWait"] = Obj(("Turn", 3), ("BarrierFrame", 35));
            metrics[2]["Following"]!["Frame"] = 38;
            witness["NativeTieBreakRuleMatched"] = true;
            witness["InitialEndSignal"] = Obj(("Turn", 4), ("SandboxFrame", 36),
                ("EndGameStatus", "LastTurn"), ("CurrentSandboxState", "SandboxState_GameOver"));

            void Expect(string label, bool expected, Action<JsonObject, JsonObject, JsonObject, List<JsonObject>>? edit = null)
            {
                var m = manifest.DeepClone().AsObject();
                var w = witness.DeepClone().AsObject();
                var r = result.DeepClone().AsObject();
                var rows = metrics.Select(metric => metric.DeepClone().AsObject()).ToList();
                edit?.Invoke(m, w, r, rows);
                WriteJson(Field("match_manifest.json"), m);
                WriteJson(Field("native_scoreboard.json"), w);
                WriteJson(Field("game_result.json"), r);
                WriteLines(Field("turn_metrics.jsonl"), rows.ToArray());
                int counted = 0;
                CampaignEvidence evidence;
                try { evidence = PlayerCampaign.Read(run, output, _ => ++counted, version, stamp, keys); }
                catch (Exception ex) when (!expected && (ex is CampaignError or KeyNotFoundException or FormatException))
                {
                    return;
                }
                if (!expected || evidence.Boundary != "NativeScoreboard" || evidence.TurnsPlayed != 3 ||
                    evidence.LastTurn != 3 || evidence.ObservedUntilTurn != AsStrictInt(r["Turn"]) ||
                    evidence.EndFrame != 38 || counted != 8 || evidence.AdjacentSeatTurns != 5)
                    throw new InvalidOperationException("Unexpected campaign terminal evidence: " + label);
            }

            Expect("GameOver before scoreboard", true);
            Expect("podium before GameOver", true, (_, w, _, _) =>
            {
                w["InitialEndSignal"]!["EndGameStatus"] = "EndGame";
                w["InitialEndSignal"]!["CurrentSandboxState"] = "SandboxState_TurnFinish";
            });
            Expect("flags before final fame", true, (_, w, _, _) => w["InitialEndSignal"]!["EndGameStatus"] = "EndGame");
            Expect("immediate", true, (_, w, _, _) =>
            {
                w["InitialEndSignal"]!["EndGameStatus"] = "EndGame";
                w["InitialEndSignal"]!["SandboxFrame"] = 38;
            });
            Expect("same played turn", true, (m, w, r, rows) =>
            {
                m["StandingsObservedTurn"] = 3;
                m["GameResult"]!["Turn"] = 3;
                w["Turn"] = 3;
                w["InitialEndSignal"]!["Turn"] = 3;
                r["Turn"] = 3;
                rows[2]["Following"]!["Turn"] = 3;
            });
            Expect("barrier lower bound", true, (_, w, _, _) => w["InitialEndSignal"]!["SandboxFrame"] = 35);
            Expect("optional wait", true, (_, _, _, rows) => rows[2].Remove("BeforeReadyWait"));
            foreach (int frame in new[] { 1, 32, 34, 38, 39 })
                Expect("invalid clock " + frame, false, (_, w, _, _) => w["InitialEndSignal"]!["SandboxFrame"] = frame);
            Expect("missing signal", false, (_, w, _, _) => w.Remove("InitialEndSignal"));
            Expect("missing signal frame", false, (_, w, _, _) => w["InitialEndSignal"]!.AsObject().Remove("SandboxFrame"));
            Expect("wrong turn", false, (_, w, _, _) => w["InitialEndSignal"]!["Turn"] = 3);
            Expect("wrong signal load", false, (_, w, _, _) => w["InitialEndSignal"]!["LoadId"] = "other");
            Expect("no terminal flag", false, (_, w, _, _) => w["InitialEndSignal"]!["CurrentSandboxState"] = "SandboxState_TurnFinish");
            Expect("not terminal", false, (_, w, _, _) => w["InitialEndSignal"]!["EndGameStatus"] = "InProgress");
            Expect("unpublished", false, (_, w, _, _) => w["CurrentSandboxState"] = "SandboxState_TurnFinish");
            Expect("cross-game", false, (_, w, _, _) => w["GameId"] = "other");
            Expect("cross-load", false, (_, w, _, _) => w["LoadId"] = "other");
            Expect("cross-run", false, (_, w, _, _) => w["RunId"] = "other");
            Expect("changed module", false, (_, w, _, _) => w["Modules"]!["Bridge"] = new string('7', 32));
            Expect("missing final", false, (_, w, _, _) => w.Remove("FinalScoreboard"));
            Expect("stale official result", false, (_, _, r, _) => r["SandboxFrame"] = 36);
            Expect("wrong standings clock", false, (m, _, _, _) => m["StandingsObservedFrame"] = 36);
            Expect("wrong rank", false, (m, _, _, _) => m["LatestStandings"]![3]!["FameRank"] = 1);
            Expect("changed life", false, (m, _, _, _) => m["FinalStandings"]![0]!["IsAlive"] = false);
            Expect("different score", false, (_, _, _, rows) => rows[2]["Following"]!["Empires"]![0]!["FameExact"] = 1.5000000000000001m);
            Expect("different metric load", false, (_, _, _, rows) => rows[2]["Following"]!["LoadId"] = "other");
            Expect("missing wait frame", false, (_, _, _, rows) => rows[2]["BeforeReadyWait"]!.AsObject().Remove("BarrierFrame"));
            Expect("unpublished metric", false, (_, _, _, rows) => rows[2]["Following"]!["Frame"] = 37);
            Expect("stale standing after full flags", false, (m, w, _, _) =>
            {
                w["InitialEndSignal"]!["EndGameStatus"] = "EndGame";
                m["StandingsObservedFrame"] = 36;
            });
            Expect("unplayed marker cannot supply a split release", false, (m, _, _, rows) =>
            {
                m["LastRecordedTurn"] = 4;
                rows.Add(Obj(("Turn", 4), ("Played", false), ("OpeningFrame", 38), ("LlmCallCount", 0),
                    ("Following", null), ("BeforeRelease", null), ("EndGameStatus", "EndGame")));
            });
        }
        finally { temp.Delete(recursive: true); }
    }
}
