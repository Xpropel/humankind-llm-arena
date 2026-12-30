using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/test_crossover20.py (all 6 tests).
/// Retargeted directly onto production BankPort, ControlAuditPort, AuditPort, OutcomesPort, and CrossoverPort APIs.
/// </summary>
public static class SbTestCrossover20Port
{
    public static int RunSelfTest(string repoRoot)
    {
        string deep = SbTestCrossoverPort.ReadDeepExampleModel(repoRoot);
        string release = BankPort.ReadReleaseVersion(repoRoot);
        JsonObject norm = CrossoverPort.LoadManifest((JsonObject?)null);
        int passed = 0;

        // 1. test_strict_rejects_historic_or_uncontrolled_seats_and_missing_attempt
        SbTestCrossoverPort.WithTempDir("sb_x20_1_", tmp =>
        {
            string a = Path.Combine(tmp, "a"), b = Path.Combine(tmp, "b");
            SbTestCrossoverPort.BuildSyntheticArm(a, "0", new Dictionary<int, string> { [0] = deep, [1] = "qwen4-max" }, norm, release, BankPort.FingerprintVersion, "test");
            SbTestCrossoverPort.BuildSyntheticArm(b, "1", new Dictionary<int, string> { [0] = "qwen4-max", [1] = deep }, norm, release, BankPort.FingerprintVersion, "test");
            JsonObject report = CrossoverPort.CompareArms(new[] { a, b }, repoRoot, allowPaused: false, norm);
            ScenarioJson.Check(ScenarioJson.GetBoolOrFalse(report, "StrictPair") &&
                !report.ToJsonString().Contains("secret-prompt", StringComparison.Ordinal) &&
                ScenarioJson.GetArr(report, "Rows")!.OfType<JsonObject>().All(r => ScenarioJson.GetBoolOrFalse(r, "OpeningRequestBound") && r["CachedTokens"] == null),
                "baseline strict pair");

            var edits = new (string Rel, Action<JsonObject> Edit)[]
            {
                (Path.Combine("operator_control", "turn_0001.json"), d => d["ManualBattleWait"]!.AsObject()["HookBound"] = false),
                (Path.Combine("operator_control", "turn_0001.json"), d => d["PluginVersion"] = "0.6.19"),
                (Path.Combine("scenario", "turns", "turn_0002", "observation.json"), d => d["Build"]!.AsObject()["Host"] = new string('7', 32)),
                (Path.Combine("scenario", "turns", "turn_0001", "observation.json"), d => d["PluginVersion"] = "0.6.19"),
                ("turn_metrics.jsonl", d => d["RoundCapAutoFinalizedSessions"] = 1)
            };
            foreach (var (rel, edit) in edits)
            {
                string target = Path.Combine(b, rel);
                byte[] orig = File.ReadAllBytes(target);
                JsonObject obj = SbTestCrossoverPort.ReadJsonStrictBytes(orig);
                edit(obj);
                SbTestCrossoverPort.WriteJsonLineFile(target, obj);
                ScenarioJson.Check(!ScenarioJson.GetBoolOrFalse(CrossoverPort.CompareArms(new[] { a, b }, repoRoot, allowPaused: false, norm), "StrictPair"), "mutation must break strict: " + rel);
                File.WriteAllBytes(target, orig);
            }
            string attempt = Directory.EnumerateFiles(Path.Combine(b, "turns", "turn_0001", "empire_0"), "*.attempt").First();
            File.Delete(attempt);
            ScenarioJson.Check(!ScenarioJson.GetBoolOrFalse(CrossoverPort.CompareArms(new[] { a, b }, repoRoot, allowPaused: false, norm), "StrictPair"), "missing attempt must break strict");

            string oldA = Path.Combine(tmp, "oldA"), oldB = Path.Combine(tmp, "oldB");
            SbTestCrossoverPort.BuildSyntheticArm(oldA, "2", new Dictionary<int, string> { [0] = deep, [1] = "qwen4-max" }, norm, release, BankPort.FingerprintVersion - 1, "test");
            SbTestCrossoverPort.BuildSyntheticArm(oldB, "3", new Dictionary<int, string> { [0] = "qwen4-max", [1] = deep }, norm, release, BankPort.FingerprintVersion - 1, "test");
            ScenarioJson.Check(!ScenarioJson.GetBoolOrFalse(CrossoverPort.CompareArms(new[] { oldA, oldB }, repoRoot, allowPaused: false, norm), "StrictPair"), "old fp version must not be strict");
            passed++;
        });

        // 2. test_request_binding_detects_swaps_missing_receipts_and_hidden_context
        SbTestCrossoverPort.WithTempDir("sb_x20_2_", tmp =>
        {
            string a = Path.Combine(tmp, "a"), b = Path.Combine(tmp, "b");
            SbTestCrossoverPort.BuildSyntheticArm(a, "0", new Dictionary<int, string> { [0] = deep, [1] = "qwen4-max" }, norm, release, BankPort.FingerprintVersion, "test");
            SbTestCrossoverPort.BuildSyntheticArm(b, "1", new Dictionary<int, string> { [0] = "qwen4-max", [1] = deep }, norm, release, BankPort.FingerprintVersion, "test");
            string seat0 = Path.Combine(a, "turns", "turn_0001", "empire_0");
            string req = Path.Combine(seat0, "call_01_request.json");
            byte[] origReq = File.ReadAllBytes(req);
            File.WriteAllBytes(req, origReq.Concat(new byte[] { (byte)' ', (byte)' ' }).ToArray());
            SbTestCrossoverPort.ExpectFail(() => CrossoverPort.CompareArms(new[] { a, b }, repoRoot, allowPaused: false, norm), "tampered request whitespace");
            File.WriteAllBytes(req, origReq);

            string meta = Path.Combine(seat0, "call_01_meta.json");
            byte[] origMeta = File.ReadAllBytes(meta);
            File.WriteAllBytes(meta, File.ReadAllBytes(Path.Combine(a, "turns", "turn_0001", "empire_1", "call_01_meta.json")));
            SbTestCrossoverPort.ExpectFail(() => CrossoverPort.CompareArms(new[] { a, b }, repoRoot, allowPaused: false, norm), "swapped meta");
            File.WriteAllBytes(meta, origMeta);

            JsonObject payload = SbTestCrossoverPort.ReadJsonStrictBytes(origReq);
            var badMsgs = payload["messages"]!.DeepClone().AsArray();
            badMsgs[0]!.AsObject()["name"] = "other";
            foreach (var bad in new[]
            {
                SbTestCrossoverPort.WithKey(payload, "prompt", "external"),
                SbTestCrossoverPort.WithKey(payload, "tools", new JsonObject()),
                SbTestCrossoverPort.WithKey(payload, "temperature", 0.1),
                SbTestCrossoverPort.WithKey(payload, "messages", badMsgs)
            })
                SbTestCrossoverPort.ExpectFail(() => CrossoverPort.OpeningRequest(bad, deep, norm), "hidden context payload");

            var calls = ScenarioJson.ReadJsonLines(Path.Combine(a, "llm_calls.jsonl"));
            foreach (var bad in new[]
            {
                SbTestCrossoverPort.WithKey(calls[0], "Attempts", 0),
                SbTestCrossoverPort.WithKey(calls[0], "Attempts", 2),
                SbTestCrossoverPort.WithKey(calls[0], "Attempts", 2),
                SbTestCrossoverPort.WithKey(calls[0], "Attempts", true),
                SbTestCrossoverPort.WithKey(calls[0], "PromptTokens", true),
                SbTestCrossoverPort.WithKey(calls[0], "CachedTokens", 0 - 1)
            })
                ScenarioJson.Check(!CrossoverPort.TransportRecord(bad, deep, norm), "bad transport record");
            var badConn = SbTestCrossoverPort.WithKey(calls[0], "Attempts", 2);
            badConn["PriorConnectionFailures"] = new JsonObject { ["2"] = "net" };
            ScenarioJson.Check(!CrossoverPort.TransportRecord(badConn, deep, norm), "out-of-range retry key");
            calls[0].Remove("RequestSha256");
            SbTestCrossoverPort.WriteJsonLineFile(Path.Combine(a, "llm_calls.jsonl"), calls.ToArray());
            ScenarioJson.Check(!ScenarioJson.GetBoolOrFalse(CrossoverPort.CompareArms(new[] { a, b }, repoRoot, allowPaused: false, norm), "StrictPair"), "missing RequestSha256");
            passed++;
        });

        // 3. test_final_bytes_and_input_hashes_are_not_substitutable
        SbTestCrossoverPort.WithTempDir("sb_x20_3_", tmp =>
        {
            string a = Path.Combine(tmp, "a"), b = Path.Combine(tmp, "b");
            SbTestCrossoverPort.BuildSyntheticArm(a, "0", new Dictionary<int, string> { [0] = deep, [1] = "qwen4-max" }, norm, release, BankPort.FingerprintVersion, "test");
            SbTestCrossoverPort.BuildSyntheticArm(b, "1", new Dictionary<int, string> { [0] = "qwen4-max", [1] = deep }, norm, release, BankPort.FingerprintVersion, "test");
            string finalPath = Path.Combine(a, "scenario", "turns", "turn_0002", "empire_0", "human_view.json.gz");
            byte[] orig = File.ReadAllBytes(finalPath);
            byte[] raw = ScenarioJson.DecompressGzipNoSymlink(finalPath);
            SbTestCrossoverPort.WriteGzipBytes(finalPath, raw.Concat(new byte[] { (byte)' ' }).ToArray());
            SbTestCrossoverPort.ExpectFailMsg(() => CrossoverPort.CompareArms(new[] { a, b }, repoRoot, allowPaused: false, norm), "Modified boundary", "tampered final boundary");
            File.WriteAllBytes(finalPath, orig);

            string viewPath = Path.Combine(a, "turns", "turn_0001", "empire_1", "human_view.json.gz");
            byte[] vRaw = ScenarioJson.DecompressGzipNoSymlink(viewPath);
            SbTestCrossoverPort.WriteGzipBytes(viewPath, vRaw.Concat(new byte[] { (byte)' ' }).ToArray());
            ScenarioJson.Check(!ScenarioJson.GetBoolOrFalse(CrossoverPort.CompareArms(new[] { a, b }, repoRoot, allowPaused: false, norm), "StrictPair"), "tampered personal view");
            passed++;
        });

        // 4. test_long_turn_and_wake_up_with_the_same_number_bind_distinct_requests
        SbTestCrossoverPort.WithTempDir("sb_x20_4_", tmp =>
        {
            string a = Path.Combine(tmp, "a");
            SbTestCrossoverPort.BuildSyntheticArm(a, "0", new Dictionary<int, string> { [0] = deep, [1] = "qwen4-max" }, norm, release, BankPort.FingerprintVersion, "test");
            string m4Path = Path.Combine(a, "match_manifest.json");
            JsonObject m4 = SbTestCrossoverPort.ReadJsonStrictFile(m4Path);
            m4["RedactedConfig"]!.AsObject()["PlayerRoundsPerTurn"] = 20;
            m4["RedactedConfig"]!.AsObject()["TacticalWakeUpRounds"] = 12;
            SbTestCrossoverPort.WriteJsonLineFile(m4Path, m4);
            string seat = Path.Combine(a, "turns", "turn_0001", "empire_0");
            JsonObject opening = SbTestCrossoverPort.ReadJsonStrictFile(Path.Combine(seat, "call_01_meta.json"));
            JsonObject refDoc = SbTestCrossoverPort.ReadJsonStrictFile(Path.Combine(a, "scenario_reference.json"));
            var stream = new List<JsonObject> { opening };
            JsonObject last = opening;
            string lastReqPath = "";
            var waves = new (int Step, int Wave, int Round, int[] Prior)[] { (21, 1, 21, Array.Empty<int>()), (21, 2, 1, new[] { 429 }) };
            for (int i = 0; i < waves.Length; i++)
            {
                var (step, wave, rnd, prior) = waves[i];
                int seq = i + 3;
                string stem = "call_21" + (wave > 1 ? $"_seq{seq:D6}" : "");
                string reqPath = Path.Combine(seat, stem + "_request.json");
                SbTestCrossoverPort.WriteJsonLineFile(reqPath, new JsonObject { ["blind"] = "continuation" + i });
                JsonObject c = opening.DeepClone().AsObject();
                c["CallIndexWithinTurn"] = step; c["Round"] = rnd; c["SubPhaseIndex"] = wave; c["CallSequence"] = seq;
                c["RequestSha256"] = SbTestCrossoverPort.Sha256UpperFile(reqPath);
                c["PriorHttpStatuses"] = new JsonArray(prior.Select(p => (JsonNode)JsonValue.Create(p)!).ToArray());
                c["Attempts"] = prior.Length + 1;
                c["PhaseKind"] = wave == 1 ? "Interactive" : "WakeUp";
                SbTestCrossoverPort.WriteJsonLineFile(Path.Combine(seat, stem + "_meta.json"), c);
                stream.Add(c);
                last = c; lastReqPath = reqPath;
            }
            var reversed = stream.AsEnumerable().Reverse().ToList();
            ScenarioJson.Check(CrossoverPort.RecordedInputs(a, 0, refDoc, deep, reversed, norm), "reversed stream bound");
            string lastMetaPath = Path.Combine(seat, "call_21_seq000004_meta.json");
            JsonObject last499 = SbTestCrossoverPort.WithKey(last, "PriorHttpStatuses", new JsonArray(499));
            SbTestCrossoverPort.WriteJsonLineFile(lastMetaPath, last499);
            var stream499 = new List<JsonObject>(stream.Take(stream.Count - 1)) { last499 };
            ScenarioJson.Check(CrossoverPort.RecordedInputs(a, 0, refDoc, deep, stream499, norm), "HTTP 499 prior retry accepted");
            SbTestCrossoverPort.WriteJsonLineFile(lastMetaPath, last);
            var muts = new[]
            {
                SbTestCrossoverPort.WithKey(last, "CallIndexWithinTurn", 22),
                SbTestCrossoverPort.WithKey(last, "Turn", 2),
                SbTestCrossoverPort.WithKey(last, "EmpireIndex", 1),
                SbTestCrossoverPort.WithKey(last, "PriorHttpStatuses", new JsonArray(200)),
                SbTestCrossoverPort.WithKey(last, "PriorHttpStatuses", new JsonArray(400)),
                SbTestCrossoverPort.WithKey(last, "PriorConnectionFailures", new JsonObject { ["1"] = "ambiguous" }),
                SbTestCrossoverPort.WithKey(last, "Attempts", 4)
            };
            foreach (var bad in muts)
            {
                var mod = new List<JsonObject>(stream.Take(stream.Count - 1)) { bad };
                SbTestCrossoverPort.ExpectFail(() => CrossoverPort.RecordedInputs(a, 0, refDoc, deep, mod, norm), "wake-up mutation");
            }
            File.WriteAllBytes(lastReqPath, File.ReadAllBytes(Path.Combine(seat, "call_21_request.json")));
            SbTestCrossoverPort.ExpectFail(() => CrossoverPort.RecordedInputs(a, 0, refDoc, deep, stream, norm), "swapped continuation bytes");
            passed++;
        });

        // 5. test_multi_subphase_stride_matches_player_and_tactical_rounds
        SbTestCrossoverPort.WithTempDir("sb_x20_5_", tmp =>
        {
            string a = Path.Combine(tmp, "a");
            SbTestCrossoverPort.BuildSyntheticArm(a, "0", new Dictionary<int, string> { [0] = deep, [1] = "qwen4-max" }, norm, release, BankPort.FingerprintVersion, "test");
            string mPath = Path.Combine(a, "match_manifest.json");
            JsonObject manifest = SbTestCrossoverPort.ReadJsonStrictFile(mPath);
            manifest["RedactedConfig"]!.AsObject()["PlayerRoundsPerTurn"] = 55;
            manifest["RedactedConfig"]!.AsObject()["TacticalWakeUpRounds"] = 12;
            SbTestCrossoverPort.WriteJsonLineFile(mPath, manifest);
            ScenarioJson.Check(CrossoverPort.TurnCallStride(manifest["RedactedConfig"]!.AsObject()) == 55L, "stride 55");
            string seat = Path.Combine(a, "turns", "turn_0001", "empire_0");
            JsonObject opening = SbTestCrossoverPort.ReadJsonStrictFile(Path.Combine(seat, "call_01_meta.json"));
            JsonObject refDoc = SbTestCrossoverPort.ReadJsonStrictFile(Path.Combine(a, "scenario_reference.json"));

            string req56 = Path.Combine(seat, "call_56_request.json");
            SbTestCrossoverPort.WriteJsonLineFile(req56, new JsonObject { ["blind"] = "wakeup-stride-55" });
            JsonObject c56 = opening.DeepClone().AsObject();
            c56["CallIndexWithinTurn"] = 56; c56["Round"] = 1; c56["SubPhaseIndex"] = 2; c56["CallSequence"] = 3;
            c56["RequestSha256"] = SbTestCrossoverPort.Sha256UpperFile(req56);
            c56["PriorHttpStatuses"] = new JsonArray(); c56["Attempts"] = 1; c56["PhaseKind"] = "WakeUp";
            SbTestCrossoverPort.WriteJsonLineFile(Path.Combine(seat, "call_56_meta.json"), c56);
            ScenarioJson.Check(CrossoverPort.RecordedInputs(a, 0, refDoc, deep, new[] { opening, c56 }, norm), "stride 55 accepted");

            string req21 = Path.Combine(seat, "call_21_request.json");
            SbTestCrossoverPort.WriteJsonLineFile(req21, new JsonObject { ["blind"] = "legacy-21" });
            JsonObject c21 = SbTestCrossoverPort.WithKey(c56, "CallIndexWithinTurn", 21);
            c21["RequestSha256"] = SbTestCrossoverPort.Sha256UpperFile(req21);
            SbTestCrossoverPort.WriteJsonLineFile(Path.Combine(seat, "call_21_meta.json"), c21);
            SbTestCrossoverPort.ExpectFail(() => CrossoverPort.RecordedInputs(a, 0, refDoc, deep, new[] { opening, c21 }, norm), "legacy 21 rejected");

            manifest["RedactedConfig"]!.AsObject()["PlayerRoundsPerTurn"] = 14;
            manifest["RedactedConfig"]!.AsObject()["TacticalWakeUpRounds"] = 30;
            SbTestCrossoverPort.WriteJsonLineFile(mPath, manifest);
            ScenarioJson.Check(CrossoverPort.TurnCallStride(manifest["RedactedConfig"]!.AsObject()) == 30L, "stride 30");
            var stream = new List<JsonObject> { opening };
            foreach (var (seq, step, wave, rnd) in new[] { (3, 31, 2, 1), (4, 61, 3, 1) })
            {
                string reqP = Path.Combine(seat, $"call_{step:D2}_request.json");
                SbTestCrossoverPort.WriteJsonLineFile(reqP, new JsonObject { ["blind"] = $"tactical-stride-{step}" });
                JsonObject row = opening.DeepClone().AsObject();
                row["CallIndexWithinTurn"] = step; row["Round"] = rnd; row["SubPhaseIndex"] = wave; row["CallSequence"] = seq;
                row["RequestSha256"] = SbTestCrossoverPort.Sha256UpperFile(reqP);
                row["PriorHttpStatuses"] = new JsonArray(); row["Attempts"] = 1; row["PhaseKind"] = "WakeUp";
                SbTestCrossoverPort.WriteJsonLineFile(Path.Combine(seat, $"call_{step:D2}_meta.json"), row);
                stream.Add(row);
            }
            ScenarioJson.Check(CrossoverPort.RecordedInputs(a, 0, refDoc, deep, stream, norm), "stride 30 accepted");
            string req41 = Path.Combine(seat, "call_41_request.json");
            SbTestCrossoverPort.WriteJsonLineFile(req41, new JsonObject { ["blind"] = "legacy-41" });
            JsonObject bad41 = SbTestCrossoverPort.WithKey(stream[stream.Count - 1], "CallIndexWithinTurn", 41);
            bad41["RequestSha256"] = SbTestCrossoverPort.Sha256UpperFile(req41);
            SbTestCrossoverPort.WriteJsonLineFile(Path.Combine(seat, "call_41_meta.json"), bad41);
            SbTestCrossoverPort.ExpectFail(() => CrossoverPort.RecordedInputs(a, 0, refDoc, deep, new[] { opening, stream[1], bad41 }, norm), "legacy 41 rejected");
            passed++;
        });

        // 6. test_retry_budget_is_common_to_both_profiles
        {
            var profs = SbTestCrossoverPort.LoadExampleProfiles(repoRoot, deep);
            JsonObject d = profs[0], q = profs[1];
            foreach (var bad in new[] { SbTestCrossoverPort.WithKey(d, "MaxRetries", 1), SbTestCrossoverPort.WithKey(d, "RequestTimeoutSeconds", 1) })
                SbTestCrossoverPort.ExpectFail(() => CrossoverPort.ProfileSignatures(new[] { q, bad }, norm), "retry/timeout mismatch");
            passed++;
        }

        Console.WriteLine($"SbTestCrossover20Port self-test passed ({passed}/6 tests).");
        return 0;
    }
}
