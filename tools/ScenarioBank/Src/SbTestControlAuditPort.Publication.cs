using System.Text.Json;
using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

public static partial class SbTestControlAuditPort
{
    // Internal assertions in the existing v14 suite. Both result readers must
    // evaluate the same serialized recording, including typed metric clocks.
    private static void PlayedPublicationCases(string root, JsonObject original, JsonObject scenario,
        JsonObject native, JsonObject result)
    {
        void Write(string name, JsonNode data) =>
            File.WriteAllText(Path.Combine(root, name), data.ToJsonString() + "\n", ScenarioJson.Utf8NoBom);

        void Expect(string label, bool expected, Action<JsonObject, JsonObject, JsonObject, JsonObject, JsonArray>? edit = null)
        {
            var m = original.DeepClone().AsObject();
            var w = native.DeepClone().AsObject();
            var r = result.DeepClone().AsObject();
            var refDoc = scenario.DeepClone().AsObject();
            refDoc["Verified"] = true;
            refDoc["SandboxFrame"] = 10;
            refDoc["Build"]!["Game"] = new JsonObject
                { ["Bridge"] = "bridge", ["Contracts"] = "contracts", ["Simulation"] = "simulation" };
            m["Build"] = refDoc["Build"]!.DeepClone();
            w["Modules"] = refDoc["Build"]!["Game"]!.DeepClone();
            w["InitialEndSignal"]!["EndGameStatus"] = "LastTurn";
            m["FirstRecordedTurn"] = 1;
            m["LastRecordedTurn"] = 2;
            m["StandingsObservedTurn"] = 3;
            m["StandingsObservedFrame"] = 100;
            foreach (var row in m["FinalStandings"]!.AsArray()) row!["IsAlive"] = true;
            m["LatestStandings"] = new JsonArray(
                new JsonObject { ["EmpireIndex"] = 0, ["FameRank"] = 1, ["FameExact"] = 1.5m, ["IsAlive"] = true },
                new JsonObject { ["EmpireIndex"] = 1, ["FameRank"] = 0, ["FameExact"] = 2.5m, ["IsAlive"] = true });
            var metrics = JsonNode.Parse("""
                [
                  {"Turn":1,"OpeningFrame":10,"Played":true,"EndGameStatus":"NotEnded",
                   "BeforeRelease":{"Turn":1,"Frame":20,"Status":"NotEnded"},
                   "Following":{"Turn":2,"Frame":50,"Status":"LastTurn"}},
                  {"Turn":2,"OpeningFrame":50,"Played":true,"EndGameStatus":"LastTurn",
                   "BeforeRelease":{"Turn":2,"Frame":92,"Status":"LastTurn"},
                   "BeforeReadyWait":{"Turn":2,"BarrierFrame":94},
                   "Following":{"Turn":3,"Frame":100,"Status":"EndGame"}}
                ]
                """)!.AsArray();
            metrics[1]!["Following"]!["Empires"] = m["LatestStandings"]!.DeepClone();
            edit?.Invoke(m, w, r, refDoc, metrics);
            Write("scenario_reference.json", refDoc);
            Write("match_manifest.json", m);
            Write("game_result.json", r);
            Write("native_scoreboard.json", w);
            File.WriteAllText(Path.Combine(root, "turn_metrics.jsonl"),
                string.Concat(metrics.Select(item => item!.ToJsonString() + "\n")), ScenarioJson.Utf8NoBom);

            void Verify(string route, Func<string, bool?> read)
            {
                bool accepted;
                try { accepted = read(root) == true; }
                catch (Exception ex) when (ex is InvalidDataException or KeyNotFoundException or JsonException)
                {
                    accepted = false;
                }
                ScenarioJson.Check(accepted == expected, "terminal publication " + route + " " + label);
            }
            Verify("control", ControlAuditPort.NativeResult);
            Verify("summary", AuditPort.NativeResult);
        }

        Expect("GameOver first", true);
        Expect("early scoreboard", true, (_, w, _, _, _) =>
        {
            w["InitialEndSignal"]!["EndGameStatus"] = "EndGame";
            w["InitialEndSignal"]!["CurrentSandboxState"] = "SandboxState_TurnFinish";
        });
        Expect("flags before publication", true, (_, w, _, _, _) => w["InitialEndSignal"]!["EndGameStatus"] = "EndGame");
        Expect("immediate", true, (_, w, _, _, _) =>
        {
            w["InitialEndSignal"]!["EndGameStatus"] = "EndGame";
            w["InitialEndSignal"]!["SandboxFrame"] = 100;
        });
        Expect("same played turn", true, (m, w, r, _, rows) =>
        {
            m["StandingsObservedTurn"] = 2;
            m["GameResult"]!["Turn"] = 2;
            w["Turn"] = 2;
            w["InitialEndSignal"]!["Turn"] = 2;
            r["Turn"] = 2;
            rows[1]!["Following"]!["Turn"] = 2;
        });
        Expect("no wait sample", true, (_, _, _, _, rows) => rows[1]!.AsObject().Remove("BeforeReadyWait"));
        Expect("first at barrier", true, (_, w, _, _, _) => w["InitialEndSignal"]!["SandboxFrame"] = 94);
        foreach (int frame in new[] { 1, 91, 93, 100, 101 })
            Expect("invalid signal clock " + frame, false, (_, w, _, _, _) => w["InitialEndSignal"]!["SandboxFrame"] = frame);
        Expect("missing frame", false, (_, w, _, _, _) => w["InitialEndSignal"]!.AsObject().Remove("SandboxFrame"));
        Expect("string frame", false, (_, w, _, _, _) => w["InitialEndSignal"]!["SandboxFrame"] = "95");
        Expect("different turn", false, (_, w, _, _, _) => w["InitialEndSignal"]!["Turn"] = 2);
        Expect("contradictory signal", false, (_, w, _, _, _) => w["InitialEndSignal"]!["LoadId"] = "other");
        Expect("no terminal flag", false, (_, w, _, _, _) => w["InitialEndSignal"]!["CurrentSandboxState"] = "SandboxState_TurnFinish");
        Expect("playing", false, (_, w, _, _, _) => w["InitialEndSignal"]!["CurrentSandboxState"] = "SandboxState_Playing");
        Expect("in progress", false, (_, w, _, _, _) => w["InitialEndSignal"]!["EndGameStatus"] = "InProgress");
        Expect("wrong game", false, (m, _, _, _, _) => m["GameId"] = "other");
        Expect("wrong load", false, (_, w, _, _, _) => w["LoadId"] = "other");
        Expect("wrong run", false, (_, w, _, _, _) => w["RunId"] = "other");
        Expect("wrong reference", false, (_, _, _, r, _) => r["SandboxFrame"] = 11);
        Expect("wrong version", false, (_, _, _, r, _) => r["FingerprintVersion"] = 13);
        Expect("module mismatch", false, (_, w, _, _, _) => w["Modules"]!["Simulation"] = "other");
        Expect("attachment", false, (_, _, _, _, rows) => rows[1]!["Played"] = false);
        Expect("trailing marker", false, (_, _, _, _, rows) => rows.Add(new JsonObject { ["Turn"] = 3, ["Played"] = false }));
        Expect("no history", false, (_, _, _, _, rows) => rows.Clear());
        Expect("duplicate", false, (_, _, _, _, rows) => rows.Add(rows[1]!.DeepClone()));
        Expect("missing previous", false, (_, _, _, _, rows) => rows[0]!["Following"]!.AsObject().Remove("Frame"));
        Expect("missing opening", false, (_, _, _, _, rows) => rows[1]!.AsObject().Remove("OpeningFrame"));
        Expect("wrong wait type", false, (_, _, _, _, rows) => rows[1]!["BeforeReadyWait"]!["BarrierFrame"] = JsonNode.Parse("94.0"));
        Expect("missing release frame", false, (_, _, _, _, rows) => rows[1]!["BeforeRelease"]!.AsObject().Remove("Frame"));
        Expect("early end", false, (_, _, _, _, rows) => rows[1]!["BeforeRelease"]!["Status"] = "EndGame");
        Expect("unpublished frame", false, (_, _, _, _, rows) => rows[1]!["Following"]!["Frame"] = 99);
        Expect("missing final frame", false, (_, _, _, _, rows) => rows[1]!["Following"]!.AsObject().Remove("Frame"));
        Expect("wrong turn", false, (_, _, _, _, rows) => rows[1]!["Following"]!["Turn"] = 2);
        Expect("wrong status", false, (_, _, _, _, rows) => rows[1]!["Following"]!["Status"] = "LastTurn");
        Expect("foreign row", false, (_, _, _, _, rows) => rows[1]!["Following"]!["GameId"] = "other");
        Expect("wrong fame", false, (_, _, _, _, rows) => rows[1]!["Following"]!["Empires"]![0]!["FameExact"] = 1.5000000000000001m);
        Expect("wrong rank", false, (m, _, _, _, _) => m["LatestStandings"]![1]!["FameRank"] = 1);
        Expect("wrong life", false, (m, _, _, _, _) => m["FinalStandings"]![0]!["IsAlive"] = false);
        Expect("unconfirmed", false, (m, _, _, _, _) => m["ConfirmedGameEnd"] = false);
        Expect("unpublished", false, (_, w, _, _, _) => w["CurrentSandboxState"] = "SandboxState_TurnFinish");
        Expect("missing scoreboard", false, (_, w, _, _, _) => w.Remove("FinalScoreboard"));
        Expect("unpublished standings", false, (m, _, _, _, _) => m["StandingsObservedFrame"] = 95);
        Expect("missing result", false, (_, _, r, _, _) => r.Clear());
        Expect("wrong winner", false, (_, _, r, _, _) => r["FirstPlaceEmpireIndex"] = 0);
    }
}
