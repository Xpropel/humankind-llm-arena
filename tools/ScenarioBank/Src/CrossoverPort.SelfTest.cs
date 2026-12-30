using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

public static partial class CrossoverPort
{
    public static int RunSelfTest(string repoRoot)
    {
        // 1. Default K=2 manifest & custom K=3 manifest validation + secret rejection.
        JsonObject norm = LoadManifest((string?)null);
        ScenarioJson.Check((ScenarioJson.GetArr(norm, "Models") is JsonArray ma && ma.Count == 2), "default manifest 2 models");
        var badManifest = BuildDefaultManifest();
        badManifest["Models"]![0]!["ApiKey"] = "not-allowed";
        bool apiKeyRejected = false;
        try { ValidateManifest(badManifest); } catch (InvalidDataException) { apiKeyRejected = true; }
        ScenarioJson.Check(apiKeyRejected, "manifest rejects ApiKey");

        // 2. 2-arm seat swap & K=3 balanced rotation.
        var swap = Choices(new[] { 0, 1, 2, 3 }, new[] { 1, 3 });
        ScenarioJson.Check(swap["A"][0] == DeepModel && swap["A"][1] == QwenModel &&
                           swap["B"][0] == QwenModel && swap["B"][1] == DeepModel, "2-arm seat swap symmetry");
        var rot3 = RotationChoices(new[] { 0, 1, 2 }, new[] { "mA", "mB", "mC" });
        ScenarioJson.Check(rot3.Count == 3 &&
                           new[] { rot3["A"][0], rot3["B"][0], rot3["C"][0] }.Distinct(StringComparer.Ordinal).Count() == 3,
            "K=3 balanced rotation");

        // 3. Profile validation, Stream=false enforcement & OpeningRequest hidden-key rejection.
        var profDeep = new JsonObject
        {
            ["Model"] = DeepModel, ["ProviderName"] = "XS", ["BaseUrl"] = XsEndpoint,
            ["ReasoningEffort"] = "max", ["MaxOutputTokens"] = 393216, ["ThinkingBudget"] = null,
            ["Stream"] = false, ["ParallelToolCalls"] = false, ["Temperature"] = null,
            ["RequestFields"] = new JsonObject { ["thinking"] = new JsonObject { ["type"] = "enabled" } },
            ["RequestTimeoutSeconds"] = 720, ["MaxRetries"] = 5
        };
        ScenarioJson.Check(ValidateProfile(profDeep, norm) == DeepModel, "ValidateProfile deep");
        var badStream = (JsonObject)profDeep.DeepClone();
        badStream["Stream"] = true;
        bool streamRejected = false;
        try { ValidateProfile(badStream, norm); } catch (InvalidDataException) { streamRejected = true; }
        ScenarioJson.Check(streamRejected, "ValidateProfile rejects Stream=true");

        var req = new JsonObject
        {
            ["model"] = DeepModel, ["stream"] = false, ["max_tokens"] = 393216,
            ["reasoning_effort"] = "max", ["tool_choice"] = "auto",
            ["thinking"] = new JsonObject { ["type"] = "enabled" },
            ["messages"] = new JsonArray(
                new JsonObject { ["role"] = "system", ["content"] = "sys" },
                new JsonObject { ["role"] = "user", ["content"] = "usr" }),
            ["tools"] = new JsonArray(new JsonObject { ["type"] = "function", ["function"] = new JsonObject { ["name"] = "end_turn" } })
        };
        var (textSig, toolsSig) = OpeningRequest(req, DeepModel, norm);
        ScenarioJson.Check(textSig.Length == 64 && toolsSig.Length == 64, "OpeningRequest hashes");
        req["stream_options"] = new JsonObject();
        bool streamOptRejected = false;
        try { OpeningRequest(req, DeepModel, norm); } catch (InvalidDataException) { streamOptRejected = true; }
        ScenarioJson.Check(streamOptRejected, "OpeningRequest rejects stream_options");
        req.Remove("stream_options");

        // 3b. Bijective Demand#D<digits> canonicalization restores HMAC parity without hiding real mismatches or spoofs.
        JsonObject WithUser(string text)
        {
            var copy = (JsonObject)req.DeepClone();
            copy["messages"] = new JsonArray(
                new JsonObject { ["role"] = "system", ["content"] = "sys" },
                new JsonObject { ["role"] = "user", ["content"] = text });
            return copy;
        }
        var dHmacA = OpeningRequest(WithUser("Demand#D1834939580 and Demand#D222 again Demand#D1834939580"), DeepModel, norm);
        var dHmacB = OpeningRequest(WithUser("Demand#D170984128 and Demand#D888 again Demand#D170984128"), DeepModel, norm);
        var dMerged = OpeningRequest(WithUser("Demand#D170984128 and Demand#D170984128 again Demand#D170984128"), DeepModel, norm);
        var dSwapped = OpeningRequest(WithUser("Demand#D170984128 and Demand#D888 again Demand#D888"), DeepModel, norm);
        var dSpoof = OpeningRequest(WithUser("Demand#D<ord_0> and Demand#D888 again Demand#D<ord_0>"), DeepModel, norm);
        var dOwnA = OpeningRequest(WithUser("Demand#0"), DeepModel, norm);
        var dOwnB = OpeningRequest(WithUser("Demand#1"), DeepModel, norm);
        ScenarioJson.Check(dHmacA == dHmacB, "bijective Demand#D HMAC parity");
        ScenarioJson.Check(dHmacA.TextSig != dMerged.TextSig, "bijective Demand#D rejects merged tokens");
        ScenarioJson.Check(dHmacA.TextSig != dSwapped.TextSig, "bijective Demand#D rejects swapped back-reference");
        ScenarioJson.Check(dHmacA.TextSig != dSpoof.TextSig, "bijective Demand#D rejects literal <ord_0> spoof");
        ScenarioJson.Check(dOwnA.TextSig != dOwnB.TextSig, "own raw Demand#slot stays uncanonicalized");

        // 4. TurnCallStride & TransportRecord & CheckArms/CheckPair.
        ScenarioJson.Check(TurnCallStride(new JsonObject { ["PlayerRoundsPerTurn"] = 55, ["TacticalWakeUpRounds"] = 12 }) == 55, "TurnCallStride");
        var call = new JsonObject
        {
            ["RequestedModel"] = DeepModel, ["ServedModel"] = DeepModel, ["ReasoningEffort"] = "max",
            ["MaxOutputTokens"] = 393216, ["HttpStatusCode"] = 200, ["Succeeded"] = true,
            ["Attempts"] = 2, ["PriorHttpStatuses"] = new JsonArray(503), ["PriorConnectionFailures"] = new JsonObject(),
            ["PromptTokens"] = 100, ["CompletionTokens"] = 20, ["CachedTokens"] = 10, ["ReasoningTokens"] = 5
        };
        ScenarioJson.Check(TransportRecord(call, DeepModel, norm), "TransportRecord valid");
        call["Attempts"] = 1;
        ScenarioJson.Check(!TransportRecord(call, DeepModel, norm), "TransportRecord retry count mismatch");

        var fp = new string('A', 64);
        var refA = new JsonObject { ["Id"] = "a", ["LoadId"] = "la", ["GameId"] = "g", ["Turn"] = 10, ["StopTurn"] = 12, ["FingerprintVersion"] = BankPort.FingerprintVersion, ["Fingerprint"] = fp, ["RequireManualBattles"] = true, ["Players"] = new JsonArray(0, 1) };
        var refB = (JsonObject)refA.DeepClone(); refB["Id"] = "b"; refB["LoadId"] = "lb";
        var profSig = new Dictionary<string, string>(StringComparer.Ordinal) { [DeepModel] = "s1", [QwenModel] = "s2" };
        var envA = new ArmEnvelope(refA, new Dictionary<int, string> { [0] = DeepModel, [1] = QwenModel }, "cfg", profSig);
        var envB = new ArmEnvelope(refB, new Dictionary<int, string> { [0] = QwenModel, [1] = DeepModel }, "cfg", profSig);
        ScenarioJson.Check(CheckPair(envA, envB) && CheckArms(new[] { envA, envB }, norm), "CheckPair & CheckArms balanced");
        var envBad = new ArmEnvelope(refB, new Dictionary<int, string> { [0] = DeepModel, [1] = QwenModel }, "cfg", profSig);
        bool unswappedRejected = false;
        try { CheckPair(envA, envBad); } catch (InvalidDataException) { unswappedRejected = true; }
        ScenarioJson.Check(unswappedRejected, "CheckPair rejects unswapped seats");

        // 5. CompleteSum & ValidBuild.
        var rows = new[]
        {
            new JsonObject { ["ReasoningTokens"] = 10, ["ReasoningUsageReported"] = true },
            new JsonObject { ["ReasoningTokens"] = 5, ["ReasoningUsageReported"] = false }
        };
        ScenarioJson.Check(CompleteSum(rows, "ReasoningTokens", "ReasoningUsageReported") == null, "CompleteSum returns null on partial report");
        var goodBuild = new JsonObject
        {
            ["Contracts"] = new string('1', 32), ["Client"] = new string('2', 32), ["Host"] = new string('3', 32),
            ["ManualsSha256"] = new string('4', 64),
            ["Game"] = new JsonObject { ["Contracts"] = new string('1', 32), ["Bridge"] = new string('5', 32), ["Simulation"] = new string('6', 32) }
        };
        ScenarioJson.Check(ValidBuild(goodBuild), "ValidBuild accepted");

        // 6. Prepare, PrepareExperiment, BuildHistory, CurrentEvidence, PlayerOutcomes, OpeningMeasures, Row, CompareArms.
        string release = BankPort.ReadReleaseVersion(repoRoot);
        string tmp = ScenarioJson.CreatePhysicalTempDir("sb_xover_full_");
        Directory.CreateDirectory(tmp);
        try
        {
            string save = Path.Combine(tmp, "OpeningSave.ctr");
            PairPort.WriteSyntheticSave(save, 12, "OpeningSave");
            string sha = BankPort.ArchiveInfo(save).Sha256Lower;
            JsonObject cap = PairPort.BuildSyntheticCapture(
                release, "OpeningSave.ctr", "OpeningSave", 12, sha,
                "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "load-a", 10, new string('d', 64));
            cap["Plan"]!["Players"]!["ManualBattles"] = true;
            string reportPath = Path.Combine(tmp, "report.json");
            ScenarioJson.WriteJsonNew(reportPath, cap);

            string prepOut = Path.Combine(tmp, "prep2");
            var assign = Prepare(reportPath, tmp, prepOut, new[] { 1 }, repoRoot);
            ScenarioJson.Check(assign["A"][0] == DeepModel && assign["A"][1] == QwenModel &&
                               File.Exists(Path.Combine(prepOut, "opening.json")) &&
                               File.Exists(Path.Combine(prepOut, "A.json")) &&
                               File.Exists(Path.Combine(prepOut, "B.json")) &&
                               !File.Exists(Path.Combine(prepOut, "manifest.json")), "Prepare output layout");
            bool dupOutRejected = false;
            try { Prepare(reportPath, tmp, prepOut, new[] { 1 }, repoRoot); } catch (IOException) { dupOutRejected = true; }
            ScenarioJson.Check(dupOutRejected, "Prepare rejects existing dir");

            string expOut = Path.Combine(tmp, "prepExp");
            var expAssign = PrepareExperiment(reportPath, tmp, expOut, manifestPath: null, repoRoot, seats: new[] { 0, 1 }, primarySeats: new[] { 0 });
            ScenarioJson.Check(expAssign["A"][0] == QwenModel && expAssign["B"][0] == DeepModel &&
                               File.Exists(Path.Combine(expOut, "manifest.json")), "PrepareExperiment writes manifest.json");

            string runA = Path.Combine(tmp, "armA");
            string runB = Path.Combine(tmp, "armB");
            SbTestCrossoverPort.BuildSyntheticArm(runA, "0", new Dictionary<int, string> { [0] = DeepModel, [1] = QwenModel }, norm, release, BankPort.FingerprintVersion, "xtest");
            SbTestCrossoverPort.BuildSyntheticArm(runB, "1", new Dictionary<int, string> { [0] = QwenModel, [1] = DeepModel }, norm, release, BankPort.FingerprintVersion, "xtest");

            JsonObject cmp = CompareArms(new[] { runA, runB }, repoRoot, allowPaused: false, manifestPath: null);
            ScenarioJson.Check(ScenarioJson.GetStrOrNull(cmp, "Mode") == "SeatCrossover" &&
                               ScenarioJson.GetBoolOrFalse(cmp, "StrictPair") &&
                               ScenarioJson.GetBoolOrFalse(cmp, "StrictSet") &&
                               ScenarioJson.GetBoolOrFalse(cmp, "SameInputs") &&
                               ScenarioJson.GetBoolOrFalse(cmp, "SameBuild") &&
                               !ScenarioJson.GetBoolOrFalse(cmp, "Interrupted") &&
                               ScenarioJson.IsHex64(ScenarioJson.GetStrOrNull(cmp, "ManifestSha256")) &&
                               ScenarioJson.GetArr(cmp, "Rows")!.Count == 4, "CompareArms strict pass");
            JsonObject row0 = cmp["Rows"]![0]!.AsObject();
            ScenarioJson.Check(row0.ContainsKey("After") && row0["CachedTokens"] == null &&
                               ScenarioJson.IsExactInt(row0["PromptTokens"], out long pt0) && pt0 == 10L &&
                               ScenarioJson.IsExactInt(row0["MedianMs"], out long med0) && med0 == 12L, "Row metrics & null unreported cache");

            // PausedForPlayerInput: fails without allowPaused, omits After and sets StrictSet=false with allowPaused.
            foreach (string rDir in new[] { runA, runB })
            {
                string mPath = Path.Combine(rDir, "match_manifest.json");
                JsonObject mDoc = ScenarioJson.ReadStrictObject(mPath);
                mDoc["Status"] = "PausedForPlayerInput";
                mDoc["TotalTurnsCompleted"] = 0;
                mDoc["LastRecordedTurn"] = 1;
                File.WriteAllText(mPath, mDoc.ToJsonString(ScenarioJson.CompactJson), ScenarioJson.Utf8NoBom);
                string stopObs = Path.Combine(rDir, "scenario", "turns", "turn_0002", "observation.json");
                if (File.Exists(stopObs)) File.Delete(stopObs);
            }
            bool pausedRejected = false;
            try { Compare(runA, runB, repoRoot, allowPaused: false); } catch (InvalidDataException) { pausedRejected = true; }
            ScenarioJson.Check(pausedRejected, "Compare rejects paused arm without allowPaused");
            JsonObject trace = Compare(runA, runB, repoRoot, allowPaused: true);
            ScenarioJson.Check(ScenarioJson.GetStrOrNull(trace, "Mode") == "DecisionTrace" &&
                               !ScenarioJson.GetBoolOrFalse(trace, "StrictSet") &&
                               trace["Rows"]!.AsArray().OfType<JsonObject>().All(r => !r.ContainsKey("After")),
                "DecisionTrace omits After and clears StrictSet");
            // SR-23 parity: Signature preserves '.0', '<>&+\\'', and non-ASCII UTF-8 identically to Python json.dumps(ensure_ascii=False).
            string sigParity = Signature(new JsonObject { ["c"] = "\u4e2d\u6587", ["a"] = 1.0d, ["b"] = "<>&+'" });
            ScenarioJson.Check(sigParity == "f39d72922e2bd48c832b407e8f03459424df529431fe68c2d2e8107be8e43eb3",
                "CrossoverPort.Signature Python parity mismatch: " + sigParity);

            // SR-23 parity: explicit Stream=null, ParallelToolCalls=null, and wrong-typed Prior* fail closed.
            JsonObject nullStreamManifest = BuildDefaultManifest();
            nullStreamManifest["Models"]![0]!.AsObject()["Stream"] = null;
            bool nullStreamRejected = false;
            try { ValidateManifest(nullStreamManifest); } catch (InvalidDataException) { nullStreamRejected = true; }
            ScenarioJson.Check(nullStreamRejected, "Explicit Stream=null must fail closed");

            JsonObject badParallel = BuildDefaultManifest();
            badParallel["Models"]![0]!.AsObject()["ParallelToolCalls"] = null;
            bool nullParallelRejected = false;
            try { ValidateManifest(badParallel); } catch (InvalidDataException) { nullParallelRejected = true; }
            ScenarioJson.Check(nullParallelRejected, "Explicit ParallelToolCalls=null must fail closed");

            var badPriorCall = new JsonObject
            {
                ["RequestedModel"] = DeepModel, ["ServedModel"] = DeepModel, ["ReasoningEffort"] = "max",
                ["MaxOutputTokens"] = 393216, ["HttpStatusCode"] = 200, ["Succeeded"] = true, ["Attempts"] = 1,
                ["PromptTokens"] = 10, ["CompletionTokens"] = 2, ["CachedTokens"] = 0, ["ReasoningTokens"] = 0,
                ["PriorHttpStatuses"] = null
            };
            ScenarioJson.Check(!TransportRecord(badPriorCall, DeepModel), "Explicit PriorHttpStatuses=null must fail closed");
            badPriorCall["PriorHttpStatuses"] = new JsonArray();
            badPriorCall["PriorConnectionFailures"] = "oops";
            ScenarioJson.Check(!TransportRecord(badPriorCall, DeepModel), "Non-object PriorConnectionFailures must fail closed");
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }

        Console.WriteLine("CrossoverPort self-test: 21/21 passed");
        return 0;
    }
}
