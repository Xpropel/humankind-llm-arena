using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/test_control_audit.py.
/// Exercises ControlAuditPort.Evidence, CheckCalls, ToolDigest, ReadJson, and NativeResult.
/// </summary>
public static partial class SbTestControlAuditPort
{
    private sealed class Fixture : IDisposable
    {
        public string Root { get; }
        public string Folder { get; }
        public JsonObject Manifest { get; }
        public JsonObject Reference { get; }
        public JsonObject Metric { get; }
        public JsonObject Proof { get; }
        public List<JsonObject> Calls { get; } = new();
        public List<JsonObject> Orders { get; } = new();
        public List<JsonObject> Tools { get; } = new();
        public List<(string Marker, string Attempt)> Markers { get; } = new();

        public Fixture()
        {
            Root = ScenarioJson.CreatePhysicalTempDir("sb_ctrl_suite_");
            Directory.CreateDirectory(Root);
            Manifest = new JsonObject
            {
                ["RunId"] = "trial", ["GameId"] = "g", ["LastLoadId"] = "l",
                ["TotalTurnsCompleted"] = 1, ["NumberOfMajorEmpires"] = 2, ["Status"] = "Completed"
            };
            Reference = new JsonObject
            {
                ["GameId"] = "g", ["LoadId"] = "l", ["Turn"] = 1, ["Id"] = "p",
                ["Players"] = new JsonArray(0, 1),
                ["Build"] = new JsonObject { ["Game"] = new JsonObject { ["Bridge"] = "x" } },
                ["FingerprintVersion"] = 13, ["RequireManualBattles"] = true
            };
            var seats = new JsonArray(
                new JsonObject { ["EmpireIndex"] = 0, ["IsAlive"] = true },
                new JsonObject { ["EmpireIndex"] = 1, ["IsAlive"] = true });
            Metric = new JsonObject
            {
                ["Turn"] = 1, ["Played"] = true, ["Following"] = new JsonObject { ["Turn"] = 2 },
                ["OpeningFrame"] = 101, ["Empires"] = seats,
                ["RoundCapAutoFinalizedSessions"] = 0, ["RoundCapAutoFinalizedEmpires"] = new JsonArray()
            };
            var config = new JsonObject
            {
                ["Enabled"] = true, ["SuppressNativeAiBrainOnLlmEmpires"] = true,
                ["HoldTurnUntilLlmReady"] = true, ["RequireManualBattles"] = true,
                ["LlmControlledEmpireIndices"] = new JsonArray(0, 1),
                ["EnableTacticalBattles"] = true, ["AutoDelegateActiveBattlesOnEndTurn"] = false
            };
            var hashes = new JsonArray();
            var ctrl = new JsonArray();
            for (int i = 0; i < 2; i++)
            {
                ctrl.Add(new JsonObject
                {
                    ["EmpireIndex"] = i, ["IsAlive"] = true, ["IsLlmControlled"] = true,
                    ["HasSubmittedEndTurnForCurrentTurn"] = false, ["IsEngineReady"] = false,
                    ["SuppressedAiBrainRunCount"] = 1, ["BlockedOrderEmpireReadyCount"] = 0
                });
                string dest = Path.Combine(Root, "turns", "turn_0001", $"empire_{i}");
                Directory.CreateDirectory(dest);
                byte[] viewBytes = ScenarioJson.Utf8NoBom.GetBytes(
                    new JsonObject
                    {
                        ["Meta"] = new JsonObject
                        {
                            ["GameId"] = "g", ["LoadId"] = "l", ["Turn"] = 1,
                            ["EmpireIndex"] = i, ["WorldSeed"] = null, ["SandboxFrame"] = 101
                        }
                    }.ToJsonString(ScenarioJson.CompactJson));
                using (var fs = File.Create(Path.Combine(dest, "human_view.json.gz")))
                using (var gz = new GZipStream(fs, CompressionMode.Compress))
                    gz.Write(viewBytes, 0, viewBytes.Length);
                hashes.Add(new JsonObject { ["Seat"] = i, ["Sha256"] = ControlAuditPort.Sha256Upper(viewBytes) });
                var tok = Guid.NewGuid();
                string marker = Path.Combine(dest, "session_complete.marker");
                string attempt = Path.Combine(dest, $"session_complete.marker.{tok:N}.attempt");
                string record = new JsonObject
                {
                    ["Id"] = tok.ToString("D"), ["GameId"] = "g", ["LoadId"] = "l",
                    ["Turn"] = 1, ["Seat"] = i, ["CallId"] = "shared"
                }.ToJsonString(ScenarioJson.CompactJson);
                File.WriteAllText(marker, record, ScenarioJson.Utf8NoBom);
                File.WriteAllText(attempt, record, ScenarioJson.Utf8NoBom);
                Markers.Add((marker, attempt));

                var tool = new JsonObject
                {
                    ["Turn"] = 1, ["EmpireIndex"] = i, ["Round"] = 1, ["Succeeded"] = true,
                    ["ToolCallId"] = "shared", ["ToolName"] = "end_turn",
                    ["ArgumentsJson"] = "{\"summary\":\"ok\"}",
                    ["IsEndTurnGate"] = true, ["ProviderCallSequence"] = i + 1
                };
                Tools.Add(tool);
                Orders.Add(new JsonObject
                {
                    ["Turn"] = 1, ["EmpireIndex"] = i, ["Round"] = 1, ["Succeeded"] = true,
                    ["ActionType"] = "end_turn", ["ActionId"] = "shared",
                    ["OrderResponse"] = "Valid", ["OrderType"] = "OrderEmpireReady",
                    ["Outcome"] = "TurnControl", ["PostOrderResponse"] = "Valid",
                    ["IsTimeout"] = false, ["PhaseKind"] = "BarrierRelease"
                });
                string digest = ControlAuditPort.ToolDigest(ToElement(tool));
                Calls.Add(new JsonObject
                {
                    ["Turn"] = 1, ["EmpireIndex"] = i, ["Round"] = 1, ["Succeeded"] = true,
                    ["HttpStatusCode"] = 200, ["ServedModel"] = "fixture", ["RequestedModel"] = "fixture",
                    ["ParseSucceeded"] = true, ["CallSequence"] = i + 1,
                    ["ReturnedToolDigests"] = new JsonArray(digest)
                });
            }
            Proof = new JsonObject
            {
                ["RunId"] = "trial", ["Schema"] = 1, ["Mode"] = "IndependentPlayerOpening",
                ["GameId"] = "g", ["LoadId"] = "l", ["Turn"] = 1, ["PreparationId"] = "p",
                ["BarrierFrame"] = 102, ["SandboxFrame"] = 101, ["NumberOfMajorEmpires"] = 2,
                ["Modules"] = new JsonObject { ["Bridge"] = "x" }, ["Config"] = config,
                ["BarrierEnabled"] = true, ["RequireModelDecisions"] = true,
                ["Control"] = ctrl, ["ArchiveSeatSha256"] = hashes
            };
            Folder = Path.Combine(Root, "operator_control");
            Directory.CreateDirectory(Folder);
        }

        public ControlAuditPort.ControlReport Report()
        {
            File.WriteAllText(Path.Combine(Folder, "turn_0001.json"),
                Proof.ToJsonString(ScenarioJson.CompactJson), ScenarioJson.Utf8NoBom);
            return ControlAuditPort.Evidence(
                Root,
                ToElement(Manifest),
                ToElement(Reference),
                new[] { ToElement(Metric) },
                Calls.Select(ToElement).ToList(),
                Tools.Select(ToElement).ToList(),
                Orders.Select(ToElement).ToList());
        }

        public void Dispose()
        {
            if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true);
        }
    }

    private static JsonElement ToElement(JsonNode node)
    {
        using var doc = JsonDocument.Parse(node.ToJsonString(ScenarioJson.CompactJson));
        return doc.RootElement.Clone();
    }

    private static void TestLinkedSuccessAndIncompleteOrAutomaticTurn()
    {
        using var f = new Fixture();
        f.Calls.Reverse();
        var r = f.Report();
        ScenarioJson.Check(r.ControlEvidenceComplete && r.ProviderToolsLinked == true, "linked success");
        ScenarioJson.Check(r.ExplicitReadyOrders == 2 && r.VerifiedSeatViews == 2, "ready orders and views == 2");
        f.Metric["RoundCapAutoFinalizedSessions"] = 1;
        ScenarioJson.Check(f.Report().Discrepancies.ContainsKey("AutomaticEnd"), "AutomaticEnd discrepancy");
        f.Metric["RoundCapAutoFinalizedSessions"] = 0;
        f.Metric["Following"]!["Turn"] = 3;
        ScenarioJson.Check(f.Report().Discrepancies.ContainsKey("UnconfirmedTransition"), "UnconfirmedTransition discrepancy");
    }

    private static void TestDuplicateTicketAndCrossSeatAttempt()
    {
        using var f = new Fixture();
        f.Orders.Add((JsonObject)f.Orders[f.Orders.Count - 1].DeepClone());
        ScenarioJson.Check(f.Report().ExplicitReadyOrders == 1, "duplicate ready order invalidates seat");
        f.Orders.RemoveAt(f.Orders.Count - 1);
        var (marker, attempt) = f.Markers[1];
        File.Copy(f.Markers[0].Marker, attempt, overwrite: true);
        ScenarioJson.Check(!f.Report().ControlEvidenceComplete, "cross-seat attempt rejected");
        File.Copy(marker, attempt, overwrite: true);
        File.Delete(attempt);
        ScenarioJson.Check(f.Report().Discrepancies.ContainsKey("NoLinkedPlayerRelease"), "missing attempt rejected");
    }

    private static void TestProviderBindingRejectsOmissionDupReplayAndRewrites()
    {
        using var f = new Fixture();
        var calls = f.Calls.Select(ToElement).ToList();
        var tools = f.Tools.Select(ToElement).ToList();
        ScenarioJson.Check(!ControlAuditPort.CheckCalls(calls, new[] { tools[0] }), "omitted tool rejected");
        ScenarioJson.Check(!ControlAuditPort.CheckCalls(calls, new[] { tools[0], tools[1], tools[0] }), "duplicate tool rejected");
        ScenarioJson.Check(!ControlAuditPort.CheckCalls(new[] { calls[0], calls[1], calls[0] }, tools), "replayed call rejected");

        Action<JsonObject>[] mutations =
        {
            t => t["ProviderCallSequence"] = 2,
            t => t["ToolCallId"] = "x",
            t => t["ArgumentsJson"] = "{}",
            t => t["ToolName"] = "move_army",
            t => t["Round"] = 2,
            t => t["Turn"] = 2,
            t => t["EmpireIndex"] = 1
        };
        foreach (var mutate in mutations)
        {
            var edited = (JsonObject)f.Tools[0].DeepClone();
            mutate(edited);
            ScenarioJson.Check(!ControlAuditPort.CheckCalls(calls, new[] { ToElement(edited), tools[1] }),
                "rewritten tool binding rejected");
        }
        f.Calls[0]["ServedModel"] = "other";
        ScenarioJson.Check(f.Report().Discrepancies.ContainsKey("NoCleanProviderChain"), "ServedModel mismatch");
    }

    private static void TestWrongLoadControlledSeatAndForgedVisibility()
    {
        using var f = new Fixture();
        f.Proof["LoadId"] = "other";
        bool badLoad = false;
        try { f.Report(); } catch (InvalidDataException) { badLoad = true; }
        ScenarioJson.Check(badLoad, "wrong LoadId rejected");

        f.Proof["LoadId"] = "l";
        f.Proof["Control"]![1]!["IsLlmControlled"] = false;
        bool badSeat = false;
        try { f.Report(); } catch (InvalidDataException) { badSeat = true; }
        ScenarioJson.Check(badSeat, "uncontrolled seat rejected");

        f.Proof["Control"]![1]!["IsLlmControlled"] = true;
        f.Proof["ArchiveSeatSha256"]![1]!["Sha256"] = new string('0', 64);
        ScenarioJson.Check(f.Report().Discrepancies.ContainsKey("OpeningMismatch"), "forged archive hash flagged");

        string badJson = Path.Combine(f.Root, "invalid.json");
        File.WriteAllText(badJson, "{\"Seat\":0,\"Seat\":1}", ScenarioJson.Utf8NoBom);
        bool dupKey = false;
        try { using var _ = ControlAuditPort.ReadJson(badJson); } catch (InvalidDataException) { dupKey = true; }
        ScenarioJson.Check(dupKey, "duplicate JSON key rejected");
    }

    private static void TestHostLimitNotResultAndTiedScoresKeepNativeOrder()
    {
        using var f = new Fixture();
        void Write(string name, JsonObject row) =>
            File.WriteAllText(Path.Combine(f.Root, name), row.ToJsonString(ScenarioJson.CompactJson), ScenarioJson.Utf8NoBom);

        Write("match_manifest.json", f.Manifest);
        ScenarioJson.Check(ControlAuditPort.NativeResult(f.Root) == false, "unfinished match returns false");

        f.Reference["StopTurn"] = 101;
        Write("scenario_reference.json", f.Reference);
        var result = new JsonObject
        {
            ["GameId"] = "g", ["LoadId"] = "l", ["Turn"] = 2, ["SandboxFrame"] = 221,
            ["DefinitionName"] = "rule", ["TriggeredConditionType"] = "limit",
            ["FirstPlaceEmpireIndex"] = 1,
            ["Standings"] = new JsonArray(
                new JsonObject { ["Rank"] = 1, ["EmpireIndex"] = 1, ["FinalFame"] = 1.125 },
                new JsonObject { ["Rank"] = 2, ["EmpireIndex"] = 0, ["FinalFame"] = 1.125 })
        };
        f.Manifest["ConfirmedGameEnd"] = true;
        f.Manifest["GameResult"] = result.DeepClone();
        Write("match_manifest.json", f.Manifest);
        Write("game_result.json", result);
        bool missingWitness = false;
        try { ControlAuditPort.NativeResult(f.Root); } catch (InvalidDataException) { missingWitness = true; }
        ScenarioJson.Check(missingWitness, "missing native_scoreboard rejected");

        var witness = new JsonObject
        {
            ["GameId"] = "g", ["LoadId"] = "l", ["Turn"] = 2, ["SandboxFrame"] = 221,
            ["RunId"] = "trial", ["Schema"] = 1, ["Mode"] = "NativeScoreboard",
            ["NumberOfMajorEmpires"] = 2,
            ["Modules"] = f.Reference["Build"]!["Game"]!.DeepClone(),
            ["EndGameStatus"] = "EndGame",
            ["FinalScoreboard"] = new JsonObject
            {
                ["DefinitionName"] = "rule", ["TriggeredConditionType"] = "limit",
                ["EndGameStatus"] = "EndGame",
                ["RankedEmpireIndexes"] = new JsonArray(1, 0),
                ["FinalFamePerEmpireIndex"] = new JsonArray(1.125, 1.125)
            }
        };
        Write("native_scoreboard.json", witness);
        ScenarioJson.Check(ControlAuditPort.NativeResult(f.Root) == true, "tied scoreboard preserves native order");

        (string Key, JsonNode Value)[] brokenCases =
        {
            ("RankedEmpireIndexes", new JsonArray(0, 1)),
            ("RankedEmpireIndexes", new JsonArray(1, 1)),
            ("FinalFamePerEmpireIndex", new JsonArray(1.125, 1.124)),
            ("EndGameStatus", JsonValue.Create("LastTurn")!)
        };
        foreach (var (key, val) in brokenCases)
        {
            var broken = (JsonObject)witness.DeepClone();
            broken["FinalScoreboard"]![key] = val.DeepClone();
            Write("native_scoreboard.json", broken);
            bool rejected = false;
            try { ControlAuditPort.NativeResult(f.Root); } catch (InvalidDataException) { rejected = true; }
            ScenarioJson.Check(rejected, "broken scoreboard rejected: " + key);
        }
    }

    public static int RunSelfTest(string repoRoot)
    {
        _ = repoRoot;
        TestLinkedSuccessAndIncompleteOrAutomaticTurn();
        TestDuplicateTicketAndCrossSeatAttempt();
        TestProviderBindingRejectsOmissionDupReplayAndRewrites();
        TestWrongLoadControlledSeatAndForgedVisibility();
        TestHostLimitNotResultAndTiedScoresKeepNativeOrder();
        TestV14TerminalFields();
        Console.WriteLine("SbTestControlAuditPort self-test: 6/6 suites passed");
        return 0;
    }

    private static void TestV14TerminalFields()
    {
        using var f = new Fixture();
        void Write(string name, JsonNode row) =>
            File.WriteAllText(Path.Combine(f.Root, name), row.ToJsonString(ScenarioJson.CompactJson) + "\n", ScenarioJson.Utf8NoBom);
        f.Reference["FingerprintVersion"] = 14; f.Reference["StopTurn"] = 101;
        f.Manifest["TotalTurnsCompleted"] = 2; f.Manifest["PluginVersion"] = "0.6.20"; f.Manifest["ConfirmedGameEnd"] = true;
        var result = new JsonObject
        {
            ["GameId"] = "g", ["LoadId"] = "l", ["Turn"] = 3, ["SandboxFrame"] = 100,
            ["DefinitionName"] = "End", ["TriggeredConditionType"] = "MaxTurns", ["FirstPlaceEmpireIndex"] = 1,
            ["Standings"] = new JsonArray(
                new JsonObject { ["Rank"] = 1, ["EmpireIndex"] = 1, ["FinalFame"] = 2.5 },
                new JsonObject { ["Rank"] = 2, ["EmpireIndex"] = 0, ["FinalFame"] = 1.5 })
        };
        f.Manifest["GameResult"] = result.DeepClone();
        f.Manifest["FinalStandings"] = new JsonArray(
            new JsonObject { ["FameRank"] = 1, ["EmpireIndex"] = 1, ["FameExact"] = 2.5 },
            new JsonObject { ["FameRank"] = 2, ["EmpireIndex"] = 0, ["FameExact"] = 1.5 });
        var witness = new JsonObject
        {
            ["GameId"] = "g", ["LoadId"] = "l", ["Turn"] = 3, ["SandboxFrame"] = 100, ["RunId"] = "trial",
            ["Schema"] = 1, ["Mode"] = "NativeScoreboard", ["NumberOfMajorEmpires"] = 2, ["PluginVersion"] = "0.6.20",
            ["Modules"] = f.Reference["Build"]!["Game"]!.DeepClone(), ["EndGameStatus"] = "EndGame",
            ["CurrentSandboxState"] = "SandboxState_GameOver", ["NativeTieBreakRuleMatched"] = true,
            ["InitialEndSignal"] = new JsonObject { ["Turn"] = 3, ["SandboxFrame"] = 95, ["EndGameStatus"] = "EndGame", ["CurrentSandboxState"] = "SandboxState_GameOver" },
            ["FinalScoreboard"] = new JsonObject
            {
                ["DefinitionName"] = "End", ["TriggeredConditionType"] = "MaxTurns", ["EndGameStatus"] = "EndGame",
                ["RankedEmpireIndexes"] = new JsonArray(1, 0), ["FinalFamePerEmpireIndex"] = new JsonArray(1.5, 2.5)
            }
        };
        string metrics = "{\"Turn\":1,\"Played\":true,\"OpeningFrame\":10,\"Following\":{\"Turn\":2,\"Frame\":50}}\n" +
                         "{\"Turn\":2,\"Played\":true,\"OpeningFrame\":50,\"Following\":{\"Turn\":3,\"Frame\":90}}\n";
        void Reset()
        {
            Write("scenario_reference.json", f.Reference); Write("match_manifest.json", f.Manifest);
            Write("game_result.json", result); Write("native_scoreboard.json", witness);
            File.WriteAllText(Path.Combine(f.Root, "turn_metrics.jsonl"), metrics, ScenarioJson.Utf8NoBom);
        }
        Reset();
        ScenarioJson.Check(ControlAuditPort.NativeResult(f.Root) == true, "v14 nominal terminal accepted");
        PlayedPublicationCases(f.Root, f.Manifest, f.Reference, witness, result);
        foreach (string mode in new[] { "missing_final", "missing_signal", "signal_early_frame", "signal_unplayed_round", "score_plugin_mismatch" })
        {
            Reset();
            var m = (JsonObject)f.Manifest.DeepClone(); var w = (JsonObject)witness.DeepClone();
            if (mode == "missing_final") m.Remove("FinalStandings");
            if (mode == "missing_signal") w.Remove("InitialEndSignal");
            if (mode == "signal_early_frame") w["InitialEndSignal"]!["SandboxFrame"] = 1;
            if (mode == "signal_unplayed_round") w["InitialEndSignal"]!["Turn"] = 1;
            if (mode == "score_plugin_mismatch") w["PluginVersion"] = "0.5.1";
            Write("match_manifest.json", m); Write("native_scoreboard.json", w);
            bool rejected = false;
            try { ControlAuditPort.NativeResult(f.Root); } catch (InvalidDataException) { rejected = true; }
            ScenarioJson.Check(rejected, "v14 rejected: " + mode);
        }
    }
}
