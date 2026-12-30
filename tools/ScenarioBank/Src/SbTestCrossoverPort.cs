using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/test_crossover.py (all 10 tests).
/// Retargeted directly onto production AuditPort and CrossoverPort APIs.
/// </summary>
public static partial class SbTestCrossoverPort
{
    public static int RunSelfTest(string repoRoot)
    {
        string deep = ReadDeepExampleModel(repoRoot);
        JsonObject normDefault = CrossoverPort.LoadManifest((JsonObject?)null);
        int passed = 0;

        // 1. test_repeated_failures_do_not_count_successful_or_different_reads
        {
            var first = new JsonObject { ["ToolName"] = "view_panel", ["ArgumentsJson"] = "{\"target\":\"private\",\"n\":1}", ["Succeeded"] = false };
            var reverse = new JsonObject { ["ToolName"] = "view_panel", ["ArgumentsJson"] = "{\"n\":1,\"target\":\"private\"}", ["Succeeded"] = false };
            var other = new JsonObject { ["ToolName"] = "view_panel", ["ArgumentsJson"] = "{\"target\":\"different\",\"n\":1}", ["Succeeded"] = false };
            var action = new JsonObject { ["ToolName"] = "military_action", ["ArgumentsJson"] = "{\"target\":\"private\",\"n\":1}", ["Succeeded"] = false };
            var okRow = new JsonObject { ["ToolName"] = "view_panel", ["ArgumentsJson"] = "{\"target\":\"private\",\"n\":1}", ["Succeeded"] = true };
            var res = AuditPort.ReadRepetitions(new[] { first, reverse, other, action, action, okRow, first, reverse });
            ScenarioJson.Check(res.RepeatedFailedReads == 2 && res.MostFailuresForOneRead == 2 &&
                res.RepeatedByTool.Count == 1 &&
                ScenarioJson.IsExactInt(res.RepeatedByTool["view_panel"], out long v) && v == 2 &&
                !res.RepeatedByTool.ToJsonString().Contains("private", StringComparison.Ordinal),
                "repeated read failures counting");
            passed++;
        }

        // 2. test_a_missing_boundary_is_only_legal_in_an_unfinished_first_turn (real AuditPort.Summarize)
        WithTempDir("sb_xover_bnd_", tmp =>
        {
            WriteMinimalRunForBoundaryTest(tmp, "PausedForPlayerInput", 0);
            AuditPort.Summarize(tmp);
            WriteManifestStatus(tmp, "PausedProviderOutage", 0);
            AuditPort.Summarize(tmp);
            foreach (var (status, completed) in new[] { ("Completed", 0), ("Running", 0), ("PausedForPlayerInput", 1) })
            {
                WriteManifestStatus(tmp, status, completed);
                ExpectFail(() => AuditPort.Summarize(tmp), $"missing boundary {status}/{completed}");
            }
            passed++;
        });

        // 3. test_nonempty_disjoint_model_allocation_with_exact_seats
        {
            var c = CrossoverPort.Choices(new[] { 1, 3, 0 }, new[] { 3 }, manifest: normDefault);
            ScenarioJson.Check(c["A"].Keys.ToHashSet().SetEquals(new[] { 0, 1, 3 }) &&
                c["A"][3] == QwenModel && c["A"].All(kv => kv.Value != c["B"][kv.Key]),
                "choices disjoint swap");
            var badInputs = new (int[] Seats, int[] Init)[]
            {
                (new[] { 0, 1 }, Array.Empty<int>()),
                (new[] { 0, 1 }, new[] { 0, 1 }),
                (new[] { 0, 1 }, new[] { 2 }),
                (new[] { 0, 0, 1 }, new[] { 0 }),
                (new[] { 1, 3 }, new[] { 3, 3 }),
                (new[] { 1, 10 }, new[] { 1 })
            };
            foreach (var (seats, init) in badInputs)
                ExpectFail(() => CrossoverPort.Choices(seats, init, manifest: normDefault), "invalid choices subset");
            passed++;
        }

        // 4. test_model_profiles_are_exact_and_relay_specific
        {
            var profs = LoadExampleProfiles(repoRoot, deep);
            JsonObject d = profs[0], q = profs[1];
            ScenarioJson.Check(CrossoverPort.ValidateProfile(d, normDefault) == deep && CrossoverPort.ValidateProfile(q, normDefault) == QwenModel, "valid example profiles");
            var badList = new List<JsonObject>
            {
                WithKey(q, "ApiKey", "unsafe"),
                WithKey(q, "BaseUrl", XsBaseUrl + "/unverified"),
                WithKey(q, "ThinkingBudget", 1000),
                WithKey(d, "ReasoningEffort", "low"),
                WithKey(q, "ParallelToolCalls", true),
                WithKey(d, "Stream", true),
                WithKey(q, "Stream", 0),
                WithKey(d, "MaxRetries", true)
            };
            foreach (var bad in badList) ExpectFail(() => CrossoverPort.ValidateProfile(bad, normDefault), "bad profile");
            ExpectFail(() => CrossoverPort.ProfileSignatures(new[] { d, q, WithKey(q, "RequestTimeoutSeconds", 23) }, normDefault),
                "divergent seat timeout");
            passed++;
        }

        // 5. test_one_arm_cannot_change_the_rules_or_use_the_same_load
        {
            var c = CrossoverPort.Choices(new[] { 1, 3 }, new[] { 3 }, manifest: normDefault);
            var a = new JsonObject
            {
                ["Id"] = "a", ["GameId"] = "one", ["LoadId"] = "a", ["Turn"] = 252, ["StopTurn"] = 253,
                ["FingerprintVersion"] = 7, ["Fingerprint"] = new string('4', 64), ["RequireManualBattles"] = true,
                ["Players"] = new JsonArray(1, 3)
            };
            var b = WithKey(WithKey(a, "Id", "b"), "LoadId", "b");
            var pSigs = new Dictionary<string, string>(StringComparer.Ordinal) { [deep] = "providers-d", [QwenModel] = "providers-q" };
            var pSigsOther = new Dictionary<string, string>(StringComparer.Ordinal) { [deep] = "other-d", [QwenModel] = "other-q" };
            var left = new CrossoverPort.ArmEnvelope(a, c["A"], "etc", pSigs);
            var right = new CrossoverPort.ArmEnvelope(b, c["B"], "etc", pSigs);
            ScenarioJson.Check(CrossoverPort.CheckPair(left, right), "valid pair");
            foreach (var changed in new[]
            {
                WithKey(b, "Id", "a"), WithKey(b, "LoadId", "a"), WithKey(b, "StopTurn", 254),
                WithKey(b, "Players", new JsonArray(0, 1)), WithKey(b, "Players", new JsonArray(1, true)),
                WithKey(b, "Fingerprint", new string('5', 64)), WithKey(b, "GameId", "two")
            })
                ExpectFail(() => CrossoverPort.CheckPair(left, new CrossoverPort.ArmEnvelope(changed, right.Models, right.SettingsSignature, right.ProfileSigs)), "pair rule change");
            ExpectFail(() => CrossoverPort.CheckPair(left, new CrossoverPort.ArmEnvelope(b, c["A"], "etc", pSigs)), "same seat models");
            ExpectFail(() => CrossoverPort.CheckPair(left, new CrossoverPort.ArmEnvelope(b, c["B"], "other", pSigs)), "different settings");
            ExpectFail(() => CrossoverPort.CheckPair(left, new CrossoverPort.ArmEnvelope(b, c["B"], "etc", pSigsOther)), "different profiles");
            passed++;
        }

        // 6. test_identical_player_text_and_tools_can_be_checked_without_export
        {
            JsonObject Shared() => new()
            {
                ["messages"] = new JsonArray(
                    new JsonObject { ["role"] = "system", ["content"] = "player" },
                    new JsonObject { ["role"] = "user", ["content"] = "one seat" }),
                ["stream"] = false, ["tool_choice"] = "auto",
                ["tools"] = new JsonArray(new JsonObject { ["name"] = "view_panel" })
            };
            var dReq = Shared();
            dReq["model"] = deep; dReq["reasoning_effort"] = "max"; dReq["max_tokens"] = 393216;
            dReq["thinking"] = new JsonObject { ["type"] = "enabled" };
            var qReq = Shared();
            qReq["model"] = QwenModel; qReq["reasoning_effort"] = "xhigh"; qReq["max_tokens"] = 262144;
            qReq["enable_thinking"] = true; qReq["thinking_budget"] = 262144;
            var qNoStream = qReq.DeepClone().AsObject(); qNoStream.Remove("stream");
            foreach (var bad in new[]
            {
                WithKey(qReq, "stream", true), WithKey(qReq, "stream", 0),
                WithKey(qReq, "stream_options", new JsonObject()), WithKey(qReq, "stream_options", null), qNoStream
            })
                ExpectFail(() => CrossoverPort.OpeningRequest(bad, QwenModel, normDefault), "malformed opening request");
            var digD = CrossoverPort.OpeningRequest(dReq, deep, normDefault);
            var digQ = CrossoverPort.OpeningRequest(qReq, QwenModel, normDefault);
            ScenarioJson.Check(digD == digQ && !digD.TextSig.Contains("one seat", StringComparison.Ordinal), "opening digest match");
            var qDiff = qReq.DeepClone().AsObject();
            qDiff["messages"]!.AsArray()[1]!.AsObject()["content"] = "another seat";
            ScenarioJson.Check(CrossoverPort.OpeningRequest(qDiff, QwenModel, normDefault).TextSig != digD.TextSig, "opening digest differs");
            qDiff["messages"]!.AsArray().Add(new JsonObject { ["role"] = "assistant", ["content"] = "reuse" });
            ExpectFail(() => CrossoverPort.OpeningRequest(qDiff, QwenModel, normDefault), "reused assistant message");
            passed++;
        }

        // 7. test_every_paired_call_has_transport_evidence
        {
            var r = new JsonObject { ["StreamRequested"] = false, ["SseChunkCount"] = 0, ["TtftMs"] = null };
            CrossoverPort.ConfirmJsonCalls(new[] { r, r });
            var missingTtft = new JsonObject { ["StreamRequested"] = false, ["SseChunkCount"] = 0 };
            foreach (var bad in new[]
            {
                WithKey(r, "StreamRequested", true), WithKey(r, "StreamRequested", null), WithKey(r, "StreamRequested", 0),
                WithKey(r, "SseChunkCount", false), WithKey(r, "TtftMs", 0), WithKey(r, "SseChunkCount", 1),
                WithKey(r, "SseChunkCount", null), missingTtft, new JsonObject()
            })
                ExpectFail(() => CrossoverPort.ConfirmJsonCalls(new[] { r, bad }), "bad transport evidence");
            ExpectFail(() => CrossoverPort.ConfirmJsonCalls(Array.Empty<JsonObject>()), "empty calls");
            passed++;
        }

        // 8. test_separate_build_stamps_and_receipt_binding
        WithTempDir("sb_xover_bld_", tmp =>
        {
            var game = new JsonObject { ["Bridge"] = new string('a', 32), ["Contracts"] = new string('b', 32), ["Simulation"] = new string('c', 32) };
            var stamp = new JsonObject { ["Game"] = game, ["Contracts"] = new string('b', 32), ["Host"] = new string('d', 32), ["Client"] = new string('e', 32), ["ManualsSha256"] = new string('f', 64) };
            ScenarioJson.Check(CrossoverPort.ValidBuild(stamp) && !CrossoverPort.ValidBuild(null) &&
                !CrossoverPort.ValidBuild(WithKey(stamp, "Host", new string('0', 32))) &&
                !CrossoverPort.ValidBuild(WithKey(stamp, "Contracts", new string('a', 32))) &&
                !CrossoverPort.ValidBuild(WithKey(stamp, "ManualsSha256", null)), "build stamp rules");
            var refDoc = new JsonObject { ["Build"] = stamp.DeepClone(), ["Turn"] = 252, ["StopTurn"] = 253 };
            foreach (int n in new[] { 252, 253 })
                WriteJsonLineFile(Path.Combine(tmp, "scenario", "turns", $"turn_{n:D4}", "observation.json"), new JsonObject { ["Modules"] = game.DeepClone() });
            ScenarioJson.Check(CrossoverPort.BuildHistory(tmp, refDoc)!.Count == 1, "single build history");
            WriteJsonLineFile(Path.Combine(tmp, "trial_continuations.jsonl"),
                new JsonObject { ["Turn"] = 252, ["Build"] = WithKey(stamp, "Host", new string('9', 32)) });
            var bh = CrossoverPort.BuildHistory(tmp, refDoc)!;
            ScenarioJson.Check(bh.Count == 2 && bh[0] != bh[1], "continuation build differs");
            WriteJsonLineFile(Path.Combine(tmp, "scenario", "turns", "turn_0253", "observation.json"),
                new JsonObject { ["Modules"] = WithKey(game, "Bridge", new string('9', 32)) });
            ExpectFail(() => CrossoverPort.BuildHistory(tmp, refDoc), "changed game module");
            File.WriteAllText(Path.Combine(tmp, "provider_changes.jsonl"), "", ScenarioJson.Utf8NoBom);
            ExpectFailMsg(() => CrossoverPort.Envelope(tmp, normDefault), "Mixed provider", "Mixed provider");
            passed++;
        });

        // 9. test_unreported_usage_and_unverified_tickets_are_not_counted (real AuditPort.Applied)
        {
            var zero = new JsonObject { ["ReasoningTokens"] = 0, ["ReasoningUsageReported"] = true };
            ScenarioJson.Check(CrossoverPort.CompleteSum(new[] { zero }, "ReasoningTokens", "ReasoningUsageReported") == 0L, "reported zero");
            ScenarioJson.Check(CrossoverPort.CompleteSum(new[] { zero, new JsonObject { ["ReasoningTokens"] = 0 } }, "ReasoningTokens", "ReasoningUsageReported") == null, "unreported is null");
            ScenarioJson.Check(AuditPort.Applied(new JsonObject { ["Outcome"] = "Applied", ["OrderResponse"] = "Valid", ["Succeeded"] = true }), "applied ok");
            foreach (string k in new[] { "PendingOrUnverified", "Rejected", "TurnControl", "NotGameOrder" })
                ScenarioJson.Check(!AuditPort.Applied(new JsonObject { ["Outcome"] = k, ["OrderResponse"] = "VerifiedInSandbox", ["Succeeded"] = true }), "non-applied " + k);
            ScenarioJson.Check(!AuditPort.Applied(new JsonObject { ["Outcome"] = "Applied", ["Succeeded"] = true, ["IsTimeout"] = true }), "timeout not applied");
            passed++;
        }

        // 10. test_strict_request_fields_validation_in_manifest_and_profile
        {
            var profs = LoadExampleProfiles(repoRoot, deep);
            JsonObject d = profs[0], q = profs[1];
            JsonObject dMissing = d.DeepClone().AsObject(); dMissing.Remove("RequestFields");
            JsonObject qMissing = q.DeepClone().AsObject(); qMissing.Remove("RequestFields");
            foreach (var bad in new[]
            {
                dMissing, qMissing, WithKey(d, "RequestFields", null), WithKey(d, "RequestFields", new JsonObject()),
                WithKey(d, "RequestFields", new JsonArray()), WithKey(d, "RequestFields", ""), WithKey(d, "RequestFields", 0),
                WithKey(d, "RequestFields", false),
                WithKey(d, "RequestFields", new JsonObject { ["thinking"] = new JsonObject { ["type"] = "disabled" } }),
                WithKey(q, "RequestFields", new JsonObject { ["enable_thinking"] = true }),
                WithKey(d, "Model", "undeclared-model"), new JsonObject { ["Model"] = "not-in-manifest" }, new JsonObject()
            })
                ExpectFail(() => CrossoverPort.ValidateProfile(bad, normDefault), "strict RequestFields rejection");

            JsonObject baseDef = CrossoverPort.BuildDefaultManifest();
            var m0 = WithKey(baseDef["Models"]!.AsArray()[0]!.AsObject(), "RequestFields", new JsonObject());
            var m1 = WithKey(baseDef["Models"]!.AsArray()[1]!.AsObject(), "RequestFields", null);
            JsonObject normEmpty = CrossoverPort.LoadManifest(new JsonObject { ["Schema"] = 1, ["Models"] = new JsonArray(m0, m1) });
            ScenarioJson.Check(CrossoverPort.ValidateProfile(dMissing, normEmpty) == deep &&
                CrossoverPort.ValidateProfile(WithKey(dMissing, "RequestFields", null), normEmpty) == deep &&
                CrossoverPort.ValidateProfile(WithKey(dMissing, "RequestFields", new JsonObject()), normEmpty) == deep,
                "empty RequestFields accepts null/omitted/empty");
            foreach (var badEmpty in new[]
            {
                WithKey(dMissing, "RequestFields", new JsonArray()), WithKey(dMissing, "RequestFields", ""),
                WithKey(dMissing, "RequestFields", 0), WithKey(dMissing, "RequestFields", false),
                WithKey(dMissing, "RequestFields", new JsonObject { ["thinking"] = new JsonObject { ["type"] = "enabled" } })
            })
                ExpectFail(() => CrossoverPort.ValidateProfile(badEmpty, normEmpty), "empty RequestFields rejects extra/non-dict");
            foreach (JsonNode? invalidRf in new JsonNode?[]
            {
                new JsonArray(), JsonValue.Create(""), JsonValue.Create(0), JsonValue.Create(false),
                JsonValue.Create("thinking"), JsonValue.Create(123), JsonValue.Create(true),
                new JsonObject { ["stream"] = false }, new JsonObject { [""] = 1 }
            })
            {
                var badM = CrossoverPort.BuildDefaultManifest();
                badM["Models"]!.AsArray()[0]!.AsObject()["RequestFields"] = invalidRf;
                ExpectFail(() => CrossoverPort.ValidateManifest(badM), "invalid manifest RequestFields");
            }
            passed++;
        }

        Console.WriteLine($"SbTestCrossoverPort self-test passed ({passed}/10 tests).");
        return 0;
    }

    internal static JsonObject WithKey(JsonObject src, string key, JsonNode? value)
    {
        JsonObject copy = src.DeepClone().AsObject();
        copy[key] = value?.DeepClone();
        return copy;
    }

    internal static void ExpectFail(Action action, string label)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("SbTestCrossoverPort expected InvalidDataException: " + label);
    }

    internal static void ExpectFailMsg(Action action, string expectedSubstr, string label)
    {
        try { action(); }
        catch (InvalidDataException ex) when (ex.Message.Contains(expectedSubstr, StringComparison.Ordinal)) { return; }
        catch (InvalidDataException ex) { throw new InvalidOperationException($"Expected '{expectedSubstr}' for {label}, got '{ex.Message}'"); }
        throw new InvalidOperationException("Expected InvalidDataException: " + label);
    }

    internal static void WithTempDir(string prefix, Action<string> body)
    {
        string dir = ScenarioJson.CreatePhysicalTempDir(prefix);
        Directory.CreateDirectory(dir);
        try { body(dir); }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    internal static void WriteJsonLineFile(string path, params JsonObject[] rows)
    {
        string? parent = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
        var sb = new StringBuilder();
        foreach (JsonObject r in rows) sb.Append(r.ToJsonString(ScenarioJson.CompactJson)).Append('\n');
        File.WriteAllText(path, sb.ToString(), ScenarioJson.Utf8NoBom);
    }

    private static void WriteMinimalRunForBoundaryTest(string dir, string status, int totalTurnsCompleted)
    {
        var refDoc = new JsonObject
        {
            ["Id"] = "p1", ["GameId"] = "g1", ["LoadId"] = "l1", ["Turn"] = 1, ["StopTurn"] = 2,
            ["SandboxFrame"] = 101, ["FingerprintVersion"] = BankPort.FingerprintVersion,
            ["Fingerprint"] = new string('F', 64), ["Players"] = new JsonArray(0),
            ["Verified"] = true, ["RequireManualBattles"] = true
        };
        WriteJsonLineFile(Path.Combine(dir, "scenario_reference.json"), refDoc);
        WriteManifestStatus(dir, status, totalTurnsCompleted);
        WriteJsonLineFile(Path.Combine(dir, "llm_calls.jsonl"),
            new JsonObject { ["Turn"] = 1, ["EmpireIndex"] = 0, ["Round"] = 1, ["SubPhaseIndex"] = 1, ["HttpStatusCode"] = 200, ["Succeeded"] = true, ["RequestedModel"] = "m", ["ServedModel"] = "m", ["Attempts"] = 1, ["PromptTokens"] = 1, ["CachedTokens"] = 0, ["CompletionTokens"] = 1 });
        WriteJsonLineFile(Path.Combine(dir, "tool_calls.jsonl"));
        WriteJsonLineFile(Path.Combine(dir, "action_audit.jsonl"));
        var view = new JsonObject
        {
            ["Meta"] = new JsonObject { ["EmpireIndex"] = 0, ["Turn"] = 1, ["LoadId"] = "l1", ["GameId"] = "g1", ["SandboxFrame"] = 101, ["WorldSeed"] = null, ["BridgeVersion"] = "0.6.20", ["OwnFame"] = 10, ["NumberOfMajorEmpires"] = 2, ["IsAlive"] = true },
            ["Economy"] = new JsonObject { ["Resources"] = new JsonArray(), ["MoneyStock"] = 0, ["InfluenceStock"] = 0, ["CityCountingTowardCap"] = 0 },
            ["EraAndCulture"] = new JsonObject { ["CurrentEraIndex"] = 1 },
            ["Military"] = new JsonObject { ["OwnArmies"] = new JsonArray(), ["OwnSquadrons"] = new JsonArray() },
            ["Diplomacy"] = new JsonObject { ["NumberOfWars"] = 0 },
            ["Map"] = new JsonObject { ["HexTilesIncluded"] = true, ["ExploredHexTiles"] = new JsonArray() },
            ["UnavailableSections"] = new JsonArray()
        };
        string seatDir = Path.Combine(dir, "turns", "turn_0001", "empire_0");
        Directory.CreateDirectory(seatDir);
        byte[] raw = ScenarioJson.Utf8NoBom.GetBytes(view.ToJsonString(ScenarioJson.CompactJson));
        using var fs = new FileStream(Path.Combine(seatDir, "human_view.json.gz"), FileMode.Create, FileAccess.Write);
        using var gz = new GZipStream(fs, CompressionMode.Compress);
        gz.Write(raw, 0, raw.Length);
    }

    private static void WriteManifestStatus(string dir, string status, int totalTurnsCompleted)
    {
        WriteJsonLineFile(Path.Combine(dir, "match_manifest.json"), new JsonObject
        {
            ["RunId"] = "r", ["GameId"] = "g1", ["LastLoadId"] = "l1", ["NumberOfMajorEmpires"] = 2,
            ["Status"] = status, ["TotalTurnsCompleted"] = totalTurnsCompleted, ["RedactedConfig"] = new JsonObject()
        });
    }
}
