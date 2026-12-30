using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

/// <summary>
/// C# port of tools/ScenarioBank/test_crossover_multi_model.py (K&gt;=2 declarative manifest
/// validation, Latin-square rotation, heterogeneous endpoint checks, and arbitrary model swaps).
/// </summary>
public static class SbTestCrossoverMultiModelPort
{
    public static int RunSelfTest(string repoRoot)
    {
        JsonObject manifest3 = SbTestR24CrossoverResultsPort.ThreeModelManifest();
        JsonObject norm3 = CrossoverPort.LoadManifest(manifest3);
        var modelNames = (ScenarioJson.GetArr(norm3, "Models") ?? new JsonArray())
            .Select(m => ScenarioJson.GetStrOrNull(m as JsonObject, "Model")!).ToList();
        ScenarioJson.Check(modelNames.SequenceEqual(new[] { "deepseek-flash", "qwen4-max", "gpt-5.4-arena" }), "3 models loaded");
        foreach (JsonObject spec in (ScenarioJson.GetArr(norm3, "Models") ?? new JsonArray()).OfType<JsonObject>())
            ScenarioJson.Check(CrossoverPort.ValidateProfile(SbTestR24CrossoverResultsPort.ProfileFromSpec(spec), norm3) == ScenarioJson.GetStrOrNull(spec, "Model"), "profile valid");

        // 1. Negative manifest validation cases (schema, count, dup, http, creds, key, stream, core collision).
        JsonObject m0 = (JsonObject)manifest3["Models"]![0]!.DeepClone();
        JsonObject m1 = (JsonObject)manifest3["Models"]![1]!.DeepClone();
        JsonObject With(JsonObject src, string k, JsonNode? v) { var c = (JsonObject)src.DeepClone(); c[k] = v; return c; }
        JsonObject[] badCases =
        {
            new() { ["Schema"] = 2, ["Models"] = manifest3["Models"]!.DeepClone() },
            new() { ["Schema"] = 1, ["Models"] = new JsonArray(m0.DeepClone()) },
            new() { ["Schema"] = 1, ["Models"] = new JsonArray(m0.DeepClone(), m0.DeepClone()) },
            new() { ["Schema"] = 1, ["Models"] = new JsonArray(With(m0, "BaseUrl", "http://api.deepseek.com"), m1.DeepClone()) },
            new() { ["Schema"] = 1, ["Models"] = new JsonArray(With(m0, "BaseUrl", "https://user:pass@api.deepseek.com"), m1.DeepClone()) },
            new() { ["Schema"] = 1, ["Models"] = new JsonArray(With(m0, "ApiKey", "sk" + "-live-secret"), m1.DeepClone()) },
            new() { ["Schema"] = 1, ["Models"] = new JsonArray(With(m0, "Stream", true), m1.DeepClone()) },
            new() { ["Schema"] = 1, ["Models"] = new JsonArray(With(m0, "RequestFields", new JsonObject { ["stream"] = true }), m1.DeepClone()) }
        };
        foreach (JsonObject bad in badCases)
        {
            bool rejected = false;
            try { CrossoverPort.ValidateManifest(bad); } catch (InvalidDataException) { rejected = true; }
            ScenarioJson.Check(rejected, "bad manifest rejected");
        }

        // 2. Balanced K-arm Latin-square rotation (3x3 and 4x4, plus <K seats rejected).
        var rot3 = CrossoverPort.RotationChoices(new[] { 0, 2, 4 }, new[] { "m1", "m2", "m3" });
        ScenarioJson.Check(rot3.Keys.SequenceEqual(new[] { "A", "B", "C" }), "rot3 labels");
        foreach (var arm in rot3.Values) ScenarioJson.Check(arm.Values.ToHashSet(StringComparer.Ordinal).SetEquals(new[] { "m1", "m2", "m3" }), "rot3 arm complete");
        foreach (int seat in new[] { 0, 2, 4 }) ScenarioJson.Check(new[] { "A", "B", "C" }.Select(a => rot3[a][seat]).ToHashSet(StringComparer.Ordinal).SetEquals(new[] { "m1", "m2", "m3" }), "rot3 seat complete");

        var rot4 = CrossoverPort.RotationChoices(new[] { 0, 1, 2, 3 }, new[] { "m1", "m2", "m3", "m4" });
        ScenarioJson.Check(rot4.Keys.SequenceEqual(new[] { "A", "B", "C", "D" }), "rot4 labels");
        for (int seat = 0; seat < 4; seat++)
            ScenarioJson.Check(new[] { "A", "B", "C", "D" }.Select(a => rot4[a][seat]).ToHashSet(StringComparer.Ordinal).SetEquals(new[] { "m1", "m2", "m3", "m4" }), "rot4 seat complete");

        bool fewSeatsRejected = false;
        try { CrossoverPort.RotationChoices(new[] { 0, 1 }, new[] { "m1", "m2", "m3" }); } catch (InvalidDataException) { fewSeatsRejected = true; }
        ScenarioJson.Check(fewSeatsRejected, "fewer seats than models rejected");

        // 3. Repeated arm assignment fails CheckArms.
        var fp = new string('E', 64);
        var pSigs = new Dictionary<string, string>(StringComparer.Ordinal) { ["deepseek-flash"] = "d", ["qwen4-max"] = "q", ["gpt-5.4-arena"] = "g" };
        var rotArms = CrossoverPort.RotationChoices(new[] { 0, 1, 2 }, modelNames);
        CrossoverPort.ArmEnvelope MakeEnv(string id, Dictionary<int, string> map) =>
            new(new JsonObject { ["Id"] = id, ["LoadId"] = "l-" + id, ["GameId"] = "g", ["Turn"] = 1, ["StopTurn"] = 2, ["FingerprintVersion"] = BankPort.FingerprintVersion, ["Fingerprint"] = fp, ["RequireManualBattles"] = true, ["Players"] = new JsonArray(0, 1, 2) }, map, "cfg", pSigs);
        var aEnv = MakeEnv("a", rotArms["A"]);
        var bEnv = MakeEnv("b", rotArms["B"]);
        var cEnv = MakeEnv("c", rotArms["C"]);
        ScenarioJson.Check(CrossoverPort.CheckArms(new[] { aEnv, bEnv, cEnv }, norm3), "3-arm heterogeneous rotation valid");
        bool repeatRejected = false;
        try { CrossoverPort.CheckArms(new[] { aEnv, bEnv, MakeEnv("c-bad", rotArms["A"]) }, norm3); } catch (InvalidDataException) { repeatRejected = true; }
        ScenarioJson.Check(repeatRejected, "repeated arm assignment rejected");

        // 4. Arbitrary non-DeepSeek/Qwen 2-arm swap + 3-model manifest refused for 2-arm Choices.
        var custom2 = new JsonObject
        {
            ["Schema"] = 1,
            ["Models"] = new JsonArray(
                new JsonObject { ["Model"] = "claude-opus-4-6", ["ProviderName"] = "AnthropicRelay", ["BaseUrl"] = "https://api.example.invalid/v1", ["ReasoningEffort"] = "high", ["MaxOutputTokens"] = 65536, ["ThinkingBudget"] = null, ["Stream"] = false, ["ParallelToolCalls"] = false, ["Temperature"] = null, ["RequestFields"] = new JsonObject() },
                new JsonObject { ["Model"] = "gpt-5.4-arena", ["ProviderName"] = "OpenAI", ["BaseUrl"] = "https://api.openai.com/v1", ["ReasoningEffort"] = "high", ["MaxOutputTokens"] = 131072, ["ThinkingBudget"] = null, ["Stream"] = false, ["ParallelToolCalls"] = false, ["Temperature"] = null, ["RequestFields"] = new JsonObject() })
        };
        var swapped = CrossoverPort.Choices(new[] { 0, 1, 2 }, new[] { 2 }, manifest: custom2);
        ScenarioJson.Check(swapped["A"][0] == "claude-opus-4-6" && swapped["A"][2] == "gpt-5.4-arena" && swapped["B"][2] == "claude-opus-4-6", "custom 2-model swap");
        var swappedList = CrossoverPort.Choices(new[] { 0, 3 }, new[] { 0 }, models: new[] { "model-alpha", "model-beta" });
        ScenarioJson.Check(swappedList["A"][0] == "model-beta" && swappedList["B"][0] == "model-alpha", "custom models list swap");
        bool triRejected = false;
        try { CrossoverPort.Choices(new[] { 0, 1, 2 }, new[] { 0 }, manifest: manifest3); } catch (InvalidDataException) { triRejected = true; }
        ScenarioJson.Check(triRejected, "3-model manifest rejected for 2-arm swap");

        // 5. Real LoadProfileTemplates + full-disk 3-arm CompareArms + secret-prompt non-leak check.
        JsonObject defaultNorm = CrossoverPort.LoadManifest((JsonObject?)null);
        var (baseCfg, tplProfiles) = CrossoverPort.LoadProfileTemplates(defaultNorm, repoRoot);
        ScenarioJson.Check(baseCfg.Count > 0 && tplProfiles.Count == 2, "LoadProfileTemplates loads default profiles");
        string release = BankPort.ReadReleaseVersion(repoRoot);
        SbTestCrossoverPort.WithTempDir("sb_mm_3arm_", tmp =>
        {
            string dA = Path.Combine(tmp, "a"), dB = Path.Combine(tmp, "b"), dC = Path.Combine(tmp, "c");
            SbTestCrossoverPort.BuildSyntheticArm(dA, "ma", rotArms["A"], norm3, release, BankPort.FingerprintVersion, "mm3");
            SbTestCrossoverPort.BuildSyntheticArm(dB, "mb", rotArms["B"], norm3, release, BankPort.FingerprintVersion, "mm3");
            SbTestCrossoverPort.BuildSyntheticArm(dC, "mc", rotArms["C"], norm3, release, BankPort.FingerprintVersion, "mm3");
            JsonObject cmp = CrossoverPort.CompareArms(new[] { dA, dB, dC }, repoRoot, allowPaused: false, norm3);
            ScenarioJson.Check(
                ScenarioJson.GetBoolOrFalse(cmp, "StrictPair") &&
                ScenarioJson.GetBoolOrFalse(cmp, "StrictSet") &&
                ScenarioJson.GetArr(cmp, "Rows")?.Count == 9 &&
                !cmp.ToJsonString(ScenarioJson.CompactJson).Contains("secret-prompt", StringComparison.Ordinal),
                "3-arm full-disk CompareArms strict and secret-free");
        });
        Console.WriteLine("SbTestCrossoverMultiModelPort self-test: 5/5 passed");
        return 0;
    }
}
