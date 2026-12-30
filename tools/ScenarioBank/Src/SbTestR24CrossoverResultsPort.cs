using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/test_r24_crossover_results.py (R24 C-P0-5:
/// RequestFields propagation, 4-seat/3-model rotation, 3-seat/2-model swap, and missing-model rejection).
/// </summary>
public static class SbTestR24CrossoverResultsPort
{
    public static int RunSelfTest(string repoRoot)
    {
        JsonObject manifest3 = ThreeModelManifest();
        JsonObject norm3 = CrossoverPort.LoadManifest(manifest3);
        JsonObject deepSpec = ScenarioJson.GetObj(ScenarioJson.GetObj(norm3, "ByModel"), "deepseek-flash")!;
        JsonObject qwenSpec = ScenarioJson.GetObj(ScenarioJson.GetObj(norm3, "ByModel"), "qwen4-max")!;
        JsonObject gptSpec = ScenarioJson.GetObj(ScenarioJson.GetObj(norm3, "ByModel"), "gpt-5.4-arena")!;

        // 1. RequestFields propagation & strict ValidateProfile rejection on mutation.
        ScenarioJson.Check(ScenarioJson.SameJson(deepSpec["RequestFields"], new JsonObject { ["thinking"] = new JsonObject { ["type"] = "enabled" } }), "deep RequestFields");
        ScenarioJson.Check(ScenarioJson.SameJson(qwenSpec["RequestFields"], new JsonObject { ["enable_thinking"] = true, ["thinking_budget"] = 262144 }), "qwen RequestFields");
        ScenarioJson.Check((ScenarioJson.GetObj(gptSpec, "RequestFields") is JsonObject gr && gr.Count == 0), "gpt RequestFields empty");

        JsonObject deepProf = ProfileFromSpec(deepSpec);
        ScenarioJson.Check(CrossoverPort.ValidateProfile(deepProf, norm3) == "deepseek-flash", "valid deep profile");
        var badProf = (JsonObject)deepProf.DeepClone();
        badProf["RequestFields"] = new JsonObject { ["thinking"] = new JsonObject { ["type"] = "disabled" } };
        bool badRejected = false;
        try { CrossoverPort.ValidateProfile(badProf, norm3); } catch (InvalidDataException) { badRejected = true; }
        ScenarioJson.Check(badRejected, "mutated RequestFields rejected");

        // 2. 4-seat x 3-model balanced rotation passes CheckArms.
        var modelNames = new[] { "deepseek-flash", "qwen4-max", "gpt-5.4-arena" };
        var rot = CrossoverPort.RotationChoices(new[] { 0, 1, 2, 3 }, modelNames);
        ScenarioJson.Check(rot.Keys.SequenceEqual(new[] { "A", "B", "C" }), "3-arm labels");
        var fp = new string('E', 64);
        var pSigs = new Dictionary<string, string>(StringComparer.Ordinal) { ["deepseek-flash"] = "d", ["qwen4-max"] = "q", ["gpt-5.4-arena"] = "g" };
        var envs3 = new List<CrossoverPort.ArmEnvelope>();
        for (int i = 0; i < 3; i++)
        {
            string lbl = CrossoverPort.ArmLabels[i].ToString();
            var refDoc = new JsonObject { ["Id"] = "p" + i, ["LoadId"] = "l" + i, ["GameId"] = "g", ["Turn"] = 1, ["StopTurn"] = 2, ["FingerprintVersion"] = BankPort.FingerprintVersion, ["Fingerprint"] = fp, ["RequireManualBattles"] = true, ["Players"] = new JsonArray(0, 1, 2, 3) };
            envs3.Add(new CrossoverPort.ArmEnvelope(refDoc, rot[lbl], "cfg", pSigs));
        }
        ScenarioJson.Check(CrossoverPort.CheckArms(envs3, norm3), "4x3 rotation passes CheckArms");

        // 3. 3-seat x 2-model swap passes CheckArms.
        var manifest2 = new JsonObject { ["Schema"] = 1, ["Models"] = new JsonArray(manifest3["Models"]![0]!.DeepClone(), manifest3["Models"]![1]!.DeepClone()) };
        JsonObject norm2 = CrossoverPort.LoadManifest(manifest2);
        var swap = CrossoverPort.Choices(new[] { 0, 1, 2 }, new[] { 0 }, manifest: norm2);
        ScenarioJson.Check(swap["A"][0] == "qwen4-max" && swap["B"][0] == "deepseek-flash", "3x2 seat swap");
        var pSigs2 = new Dictionary<string, string>(StringComparer.Ordinal) { ["deepseek-flash"] = "d", ["qwen4-max"] = "q" };
        var envA = new CrossoverPort.ArmEnvelope(new JsonObject { ["Id"] = "sa", ["LoadId"] = "la", ["GameId"] = "g", ["Turn"] = 1, ["StopTurn"] = 2, ["FingerprintVersion"] = BankPort.FingerprintVersion, ["Fingerprint"] = fp, ["RequireManualBattles"] = true, ["Players"] = new JsonArray(0, 1, 2) }, swap["A"], "cfg", pSigs2);
        var envB = new CrossoverPort.ArmEnvelope(new JsonObject { ["Id"] = "sb", ["LoadId"] = "lb", ["GameId"] = "g", ["Turn"] = 1, ["StopTurn"] = 2, ["FingerprintVersion"] = BankPort.FingerprintVersion, ["Fingerprint"] = fp, ["RequireManualBattles"] = true, ["Players"] = new JsonArray(0, 1, 2) }, swap["B"], "cfg", pSigs2);
        ScenarioJson.Check(CrossoverPort.CheckArms(new[] { envA, envB }, norm2), "3x2 swap passes CheckArms");

        // 4. Missing declared model in Arm A rejected by CheckArms.
        var badMap = new Dictionary<int, string>(rot["A"]);
        foreach (int k in badMap.Keys.ToList()) if (badMap[k] == "gpt-5.4-arena") badMap[k] = "deepseek-flash";
        var envsBad = new[] { new CrossoverPort.ArmEnvelope(envs3[0].Ref, badMap, "cfg", pSigs), envs3[1], envs3[2] };
        bool missRejected = false;
        try { CrossoverPort.CheckArms(envsBad, norm3); } catch (InvalidDataException) { missRejected = true; }
        ScenarioJson.Check(missRejected, "arm missing declared model rejected");

        // 5. Full-disk 3-arm CompareArms -> ResultsPort.AttachCrossover -> ResultsPort.Render HTML check.
        string release = BankPort.ReadReleaseVersion(repoRoot);
        SbTestCrossoverPort.WithTempDir("sb_r24_xres_", tmp =>
        {
            var dirs = new string[3];
            for (int i = 0; i < 3; i++)
            {
                string lbl = CrossoverPort.ArmLabels[i].ToString();
                dirs[i] = Path.Combine(tmp, "arm_" + lbl);
                SbTestCrossoverPort.BuildSyntheticArm(dirs[i], "r24" + lbl, rot[lbl], norm3, release, BankPort.FingerprintVersion, "r24x");
            }
            JsonObject report = CrossoverPort.CompareArms(dirs, repoRoot, allowPaused: false, norm3);
            var rows = (ScenarioJson.GetArr(report, "Rows") ?? new JsonArray()).OfType<JsonObject>().ToList();
            var data = new JsonObject();
            foreach (int seat in new[] { 0, 1, 2, 3 })
            {
                var seatData = new JsonObject();
                var seatRows = CrossoverPort.ArmLabels.Substring(0, 3)
                    .Select(lbl => rows.First(r => ScenarioJson.IsExactInt(r["Seat"], out long rs) && rs == seat && ScenarioJson.GetStrOrNull(r, "Arm") == lbl.ToString()))
                    .ToList();
                var metricKeys = ScenarioJson.GetObj(seatRows[0], "Before")!.Select(kv => kv.Key).ToList();
                foreach (string mk in metricKeys)
                    seatData[mk] = new JsonArray(seatRows.Select(sr => (JsonNode)new JsonArray(
                        ScenarioJson.CloneOrNull(ScenarioJson.GetObj(sr, "Before")![mk]),
                        ScenarioJson.CloneOrNull(ScenarioJson.GetObj(sr, "After")![mk]))).ToArray());
                data[seat.ToString()] = seatData;
            }
            var item = new JsonObject
            {
                ["title"] = "r24-3arm", ["start"] = 1, ["end"] = 2, ["change"] = null,
                ["arms"] = new JsonArray(
                    Enumerable.Range(0, 3).Select(_ => (JsonNode)new JsonObject
                    {
                        ["manual"] = true, ["seats"] = new JsonArray(0, 1, 2, 3)
                    }).ToArray()),
                ["data"] = data
            };
            JsonObject attached = ResultsPort.AttachCrossover(item, report, modelNames);
            ScenarioJson.Check(ScenarioJson.GetObj(attached, "crossover") != null, "AttachCrossover populated crossover node");
            string html = ResultsPort.Render(new JsonArray(attached), null, "<html><!-- REPORT --></html>");
            ScenarioJson.Check(
                html.Contains("deepseek-flash", StringComparison.Ordinal) &&
                html.Contains("qwen4-max", StringComparison.Ordinal) &&
                html.Contains("gpt-5.4-arena", StringComparison.Ordinal) &&
                !html.Contains("secret-prompt", StringComparison.Ordinal),
                "ResultsPort.Render emits all 3 model names without secret-prompt leak");
        });
        Console.WriteLine("SbTestR24CrossoverResultsPort self-test: 5/5 passed");
        return 0;
    }

    internal static JsonObject ThreeModelManifest() => new()
    {
        ["Schema"] = 1,
        ["Models"] = new JsonArray(
            new JsonObject { ["Model"] = "deepseek-flash", ["ProviderName"] = "DeepSeek", ["BaseUrl"] = "https://api.deepseek.com", ["ReasoningEffort"] = "max", ["MaxOutputTokens"] = 393216, ["ThinkingBudget"] = null, ["Stream"] = false, ["ParallelToolCalls"] = false, ["Temperature"] = null, ["RequestFields"] = new JsonObject { ["thinking"] = new JsonObject { ["type"] = "enabled" } } },
            new JsonObject { ["Model"] = "qwen4-max", ["ProviderName"] = "XS", ["BaseUrl"] = "https://relay.example.invalid/v1", ["ReasoningEffort"] = "xhigh", ["MaxOutputTokens"] = 262144, ["ThinkingBudget"] = 262144, ["Stream"] = false, ["ParallelToolCalls"] = false, ["Temperature"] = null, ["RequestFields"] = new JsonObject { ["enable_thinking"] = true, ["thinking_budget"] = 262144 } },
            new JsonObject { ["Model"] = "gpt-5.4-arena", ["ProviderName"] = "OpenAI", ["BaseUrl"] = "https://api.openai.com/v1", ["ReasoningEffort"] = "high", ["MaxOutputTokens"] = 131072, ["ThinkingBudget"] = null, ["Stream"] = false, ["ParallelToolCalls"] = false, ["Temperature"] = null, ["RequestFields"] = new JsonObject() })
    };

    internal static JsonObject ProfileFromSpec(JsonObject spec)
    {
        var p = new JsonObject
        {
            ["ProviderName"] = ScenarioJson.CloneOrNull(spec["ProviderName"]),
            ["BaseUrl"] = ScenarioJson.CloneOrNull(spec["BaseUrl"]),
            ["Model"] = ScenarioJson.CloneOrNull(spec["Model"]),
            ["ReasoningEffort"] = ScenarioJson.CloneOrNull(spec["ReasoningEffort"]),
            ["MaxOutputTokens"] = ScenarioJson.CloneOrNull(spec["MaxOutputTokens"]),
            ["Stream"] = false,
            ["ParallelToolCalls"] = ScenarioJson.CloneOrNull(spec["ParallelToolCalls"]),
            ["RequestTimeoutSeconds"] = 720, ["MaxRetries"] = 3
        };
        if (ScenarioJson.Prop(spec, "ThinkingBudget") is JsonNode tb) p["ThinkingBudget"] = tb.DeepClone();
        if (ScenarioJson.Prop(spec, "Temperature") is JsonNode tm) p["Temperature"] = tm.DeepClone();
        if (ScenarioJson.GetObj(spec, "RequestFields") is JsonObject rf && rf.Count > 0) p["RequestFields"] = rf.DeepClone();
        return p;
    }
}
