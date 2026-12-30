using System.Text.Json;
using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

public static partial class SbTestCrossoverPort
{
    internal static void BuildSyntheticArm(string runDir, string armTag, Dictionary<int, string> seatModels, JsonObject normManifest, string release, int fpVersion, string gameId = "multi-test")
    {
        var seats = seatModels.Keys.OrderBy(x => x).ToList();
        int count = seats.Count;
        JsonObject byModel = ScenarioJson.GetObj(normManifest, "ByModel")!;
        JsonObject defaultSpec = ScenarioJson.GetArr(normManifest, "Models")![0]!.AsObject();
        var game = new JsonObject { ["Bridge"] = new string('1', 32), ["Contracts"] = new string('2', 32), ["Simulation"] = new string('3', 32) };
        var build = new JsonObject { ["Game"] = game.DeepClone(), ["Contracts"] = new string('2', 32), ["Client"] = new string('4', 32), ["Host"] = new string('5', 32), ["ManualsSha256"] = new string('6', 64) };
        var overrides = new JsonObject();
        foreach (int s in seats) overrides[s.ToString()] = ProfileFromSpec(ScenarioJson.GetObj(byModel, seatModels[s])!);
        var cfg = BuildDefaultArenaSettings();
        cfg["DefaultModelProfile"] = ProfileFromSpec(defaultSpec);
        cfg["EmpireModelOverrides"] = overrides;
        cfg["MaxTurns"] = 1;
        cfg["PlayerSeats"] = new JsonArray(seats.Select(s => (JsonNode)JsonValue.Create(s)!).ToArray());
        cfg["RequireManualBattles"] = true;
        string fp = new string('E', 64);
        string loadId = "load-" + armTag;
        string prepId = "prep-" + armTag;
        var refDoc = new JsonObject
        {
            ["Id"] = prepId, ["GameId"] = gameId, ["LoadId"] = loadId, ["Turn"] = 1, ["StopTurn"] = 2,
            ["SandboxFrame"] = 101, ["Players"] = new JsonArray(seats.Select(s => (JsonNode)JsonValue.Create(s)!).ToArray()),
            ["Verified"] = true, ["RequireManualBattles"] = true, ["Build"] = build.DeepClone(),
            ["FingerprintVersion"] = fpVersion, ["Fingerprint"] = fp
        };
        WriteJsonLineFile(Path.Combine(runDir, "match_manifest.json"), new JsonObject
        {
            ["RunId"] = Path.GetFileName(runDir), ["GameId"] = gameId, ["LastLoadId"] = loadId,
            ["NumberOfMajorEmpires"] = count, ["Status"] = "Completed", ["TotalTurnsCompleted"] = 1, ["RedactedConfig"] = cfg
        });
        WriteJsonLineFile(Path.Combine(runDir, "scenario_reference.json"), refDoc);
        var states = new JsonArray(seats.Select(i => (JsonNode)new JsonObject { ["EmpireIndex"] = i, ["IsAlive"] = true, ["Fame"] = 20 + i + 1, ["MoneyStock"] = 0 }).ToArray());
        WriteJsonLineFile(Path.Combine(runDir, "turn_metrics.jsonl"), new JsonObject
        {
            ["Turn"] = 1, ["Played"] = true, ["Following"] = new JsonObject { ["Turn"] = 2, ["Frame"] = 102, ["Empires"] = states.DeepClone() },
            ["OpeningFrame"] = 101, ["Empires"] = states.DeepClone(), ["RoundCapAutoFinalizedSessions"] = 0, ["RoundCapAutoFinalizedEmpires"] = new JsonArray()
        });
        var archiveSha = new JsonArray();
        foreach (int turn in new[] { 1, 2 })
        {
            var hashes = new JsonArray();
            string dir = Path.Combine(runDir, "scenario", "turns", $"turn_{turn:D4}");
            foreach (int i in seats)
            {
                var frame = new JsonObject
                {
                    ["Meta"] = new JsonObject { ["Turn"] = turn, ["SandboxFrame"] = turn + 100, ["NumberOfMajorEmpires"] = count, ["EmpireIndex"] = i, ["WorldSeed"] = null, ["GameId"] = gameId, ["LoadId"] = loadId, ["IsAlive"] = true, ["BridgeVersion"] = release, ["OwnFame"] = 20 + turn * (i + 1), ["WorldWidth"] = 4, ["WorldHeight"] = 4 },
                    ["Economy"] = new JsonObject { ["Resources"] = new JsonArray(), ["MoneyStock"] = 0, ["InfluenceStock"] = 0, ["CityCountingTowardCap"] = 0 },
                    ["Military"] = new JsonObject { ["OwnArmies"] = new JsonArray(), ["OwnSquadrons"] = new JsonArray(), ["VisibleForeignArmies"] = new JsonArray(), ["ActiveBattles"] = new JsonArray(), ["ActiveSieges"] = new JsonArray(), ["AirportTileIndices"] = new JsonArray() },
                    ["Diplomacy"] = new JsonObject { ["NumberOfWars"] = 0, ["MajorRelations"] = new JsonArray(), ["KnownMinorFactions"] = new JsonArray(), ["Demands"] = new JsonArray(), ["SurrenderPropositions"] = new JsonArray() },
                    ["EventsAndNotifications"] = new JsonObject { ["PendingNarrativeEvents"] = new JsonArray() },
                    ["CultureAndCivics"] = new JsonObject { ["Civics"] = new JsonArray(), ["ActiveOsmosisEvents"] = new JsonArray() },
                    ["Settlements"] = new JsonArray(), ["UnavailableSections"] = new JsonArray(),
                    ["Map"] = new JsonObject { ["HexTilesIncluded"] = true, ["ExploredHexTiles"] = new JsonArray() },
                    ["Technology"] = new JsonObject { ["CompletedCount"] = 0 },
                    ["EraAndCulture"] = new JsonObject { ["CurrentEraIndex"] = 1, ["EraStarsEarned"] = 0, ["CurrentFactionName"] = "fixture", ["NextFactionName"] = null, ["IsNextEraUnlocked"] = false }
                };
                byte[] raw = ScenarioJson.Utf8NoBom.GetBytes(frame.ToJsonString(ScenarioJson.CompactJson));
                string sha = ScenarioJson.Sha256HexUpper(raw);
                hashes.Add(sha);
                WriteGzipBytes(Path.Combine(dir, $"empire_{i}", "human_view.json.gz"), raw);
                if (turn == 1)
                {
                    archiveSha.Add(new JsonObject { ["Seat"] = i, ["Sha256"] = sha });
                    WriteGzipBytes(Path.Combine(runDir, "turns", "turn_0001", $"empire_{i}", "human_view.json.gz"), raw);
                }
            }
            WriteJsonLineFile(Path.Combine(dir, "observation.json"), new JsonObject
            {
                ["Schema"] = 1, ["Mode"] = turn == 1 ? "PlayerOpening" : "PlayerResult", ["PreparationId"] = prepId,
                ["FingerprintVersion"] = fpVersion, ["StartTurn"] = 1, ["StopTurn"] = 2, ["GameId"] = gameId, ["LoadId"] = loadId,
                ["Turn"] = turn, ["NumberOfMajorEmpires"] = count, ["AllSeatsHeld"] = true,
                ["CurrentSandboxState"] = "SandboxState_TurnMain", ["OpeningDigest"] = fp, ["ObservedDigest"] = fp,
                ["SandboxFrame"] = turn + 100, ["PluginVersion"] = release, ["Modules"] = game.DeepClone(),
                ["Build"] = build.DeepClone(), ["ArchiveSeatSha256"] = hashes
            });
        }
        WriteJsonLineFile(Path.Combine(runDir, "operator_control", "turn_0001.json"), new JsonObject
        {
            ["RunId"] = Path.GetFileName(runDir), ["Schema"] = 1, ["Mode"] = "IndependentPlayerOpening",
            ["GameId"] = gameId, ["LoadId"] = loadId, ["Turn"] = 1, ["PreparationId"] = prepId,
            ["BarrierFrame"] = 101, ["SandboxFrame"] = 101, ["NumberOfMajorEmpires"] = count, ["Modules"] = game.DeepClone(),
            ["Config"] = new JsonObject { ["Enabled"] = true, ["SuppressNativeAiBrainOnLlmEmpires"] = true, ["HoldTurnUntilLlmReady"] = true, ["RequireManualBattles"] = true, ["EnableTacticalBattles"] = true, ["LlmControlledEmpireIndices"] = new JsonArray(seats.Select(s => (JsonNode)JsonValue.Create(s)!).ToArray()), ["AutoDelegateActiveBattlesOnEndTurn"] = false },
            ["BarrierEnabled"] = true, ["RequireModelDecisions"] = true, ["PluginVersion"] = release,
            ["ManualBattleWait"] = new JsonObject { ["HookBound"] = true, ["Enabled"] = true }, ["ArchiveSeatSha256"] = archiveSha,
            ["Control"] = new JsonArray(seats.Select(i => (JsonNode)new JsonObject { ["EmpireIndex"] = i, ["IsAlive"] = true, ["IsLlmControlled"] = true, ["IsEngineReady"] = false, ["HasSubmittedEndTurnForCurrentTurn"] = false, ["SuppressedAiBrainRunCount"] = 0, ["BlockedOrderEmpireReadyCount"] = 0 }).ToArray())
        });
        var calls = new List<JsonObject>(); var tools = new List<JsonObject>(); var orders = new List<JsonObject>();
        foreach (int i in seats)
        {
            string active = Path.Combine(runDir, "turns", "turn_0001", $"empire_{i}");
            string model = seatModels[i]; JsonObject spec = ScenarioJson.GetObj(byModel, model)!;
            var payload = new JsonObject
            {
                ["model"] = model, ["max_tokens"] = spec["MaxOutputTokens"]!.DeepClone(), ["stream"] = false,
                ["tool_choice"] = "auto", ["tools"] = new JsonArray(new JsonObject { ["type"] = "function", ["function"] = new JsonObject { ["name"] = "end_turn" } }),
                ["messages"] = new JsonArray(new JsonObject { ["role"] = "system", ["content"] = "fixture" }, new JsonObject { ["role"] = "user", ["content"] = $"secret-prompt-{i}" })
            };
            if (ScenarioJson.Prop(spec, "ReasoningEffort") != null) payload["reasoning_effort"] = spec["ReasoningEffort"]!.DeepClone();
            if (ScenarioJson.Prop(spec, "Temperature") != null) payload["temperature"] = spec["Temperature"]!.DeepClone();
            if (ScenarioJson.GetBoolOrFalse(spec, "ParallelToolCalls")) payload["parallel_tool_calls"] = true;
            foreach (var kv in ScenarioJson.GetObj(spec, "RequestFields") ?? new JsonObject()) payload[kv.Key] = ScenarioJson.CloneOrNull(kv.Value);
            string reqPath = Path.Combine(active, "call_01_request.json");
            WriteJsonLineFile(reqPath, payload);
            Guid tok = Guid.NewGuid();
            var complete = new JsonObject { ["Id"] = tok.ToString(), ["GameId"] = gameId, ["LoadId"] = loadId, ["Turn"] = 1, ["Seat"] = i, ["CallId"] = $"c-{i}" };
            WriteJsonLineFile(Path.Combine(active, "session_complete.marker"), complete);
            WriteJsonLineFile(Path.Combine(active, $"session_complete.marker.{tok:N}.attempt"), complete);
            var tRow = new JsonObject { ["Turn"] = 1, ["EmpireIndex"] = i, ["Round"] = 1, ["Succeeded"] = true, ["ToolCallId"] = $"c-{i}", ["ToolName"] = "end_turn", ["ArgumentsJson"] = "{\"summary\":\"ok\"}", ["OrderRows"] = 0, ["IsEndTurnGate"] = true, ["ProviderCallSequence"] = i + 1 };
            tools.Add(tRow);
            orders.Add(new JsonObject { ["Turn"] = 1, ["EmpireIndex"] = i, ["Round"] = 1, ["Succeeded"] = true, ["ActionType"] = "end_turn", ["ActionId"] = $"c-{i}", ["OrderResponse"] = "Valid", ["OrderType"] = "OrderEmpireReady", ["Outcome"] = "TurnControl", ["PostOrderResponse"] = "Valid", ["IsTimeout"] = false, ["PhaseKind"] = "BarrierRelease" });
            using JsonDocument tDoc = JsonDocument.Parse(tRow.ToJsonString(ScenarioJson.CompactJson));
            string digest = ControlAuditPort.ToolDigest(tDoc.RootElement);
            var cRow = new JsonObject
            {
                ["Turn"] = 1, ["EmpireIndex"] = i, ["Round"] = 1, ["Succeeded"] = true,
                ["RequestedModel"] = model, ["ServedModel"] = model, ["HttpStatusCode"] = 200, ["Attempts"] = 1,
                ["ReasoningEffort"] = ScenarioJson.CloneOrNull(spec["ReasoningEffort"]), ["MaxOutputTokens"] = spec["MaxOutputTokens"]!.DeepClone(),
                ["StreamRequested"] = false, ["PriorHttpStatuses"] = new JsonArray(), ["PriorConnectionFailures"] = new JsonObject(),
                ["SseChunkCount"] = 0, ["TtftMs"] = null, ["TotalElapsedMs"] = 12,
                ["ActiveTools"] = new JsonArray("end_turn"), ["ActiveToolCount"] = 1, ["UsageReported"] = true,
                ["PromptTokens"] = 10, ["CachedTokens"] = 0, ["CompletionTokens"] = 4, ["ReasoningTokens"] = 0,
                ["SubPhaseIndex"] = 1, ["PhaseKind"] = "Interactive", ["ParseSucceeded"] = true,
                ["CallSequence"] = i + 1, ["CallIndexWithinTurn"] = 1,
                ["RequestSha256"] = Sha256UpperFile(reqPath), ["ReturnedToolDigests"] = new JsonArray(digest)
            };
            calls.Add(cRow);
            WriteJsonLineFile(Path.Combine(active, "call_01_meta.json"), cRow);
        }
        WriteJsonLineFile(Path.Combine(runDir, "llm_calls.jsonl"), calls.ToArray());
        WriteJsonLineFile(Path.Combine(runDir, "tool_calls.jsonl"), tools.ToArray());
        WriteJsonLineFile(Path.Combine(runDir, "action_audit.jsonl"), orders.ToArray());
    }
}
