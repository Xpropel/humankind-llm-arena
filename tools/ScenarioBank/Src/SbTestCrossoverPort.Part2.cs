using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

public static partial class SbTestCrossoverPort
{
    private const string XsBaseUrl = "https://relay.example.invalid/v1";
    private const string QwenModel = "qwen4-max";

    internal static JsonObject ReadJsonStrictFile(string path) =>
        ScenarioJson.ReadStrictObject(path, rejectDuplicateKeys: true);

    internal static JsonObject ReadJsonStrictBytes(byte[] raw) =>
        ScenarioJson.ReadStrictObjectFromBytes(raw, rejectDuplicateKeys: true);

    internal static string Sha256UpperFile(string path) =>
        ScenarioJson.Sha256HexUpper(ScenarioJson.ReadAllBytesNoSymlink(path));

    internal static string ReadDeepExampleModel(string repoRoot)
    {
        string p = Path.Combine(Path.GetFullPath(repoRoot), "scripts", "profiles", "xs-deepseek-1214.example.json");
        JsonObject doc = ReadJsonStrictFile(p);
        JsonObject prof = ScenarioJson.GetObj(doc, "DefaultModelProfile")
            ?? throw new InvalidDataException("Missing DefaultModelProfile in xs-deepseek-1214.example.json");
        return ScenarioJson.GetStrOrNull(prof, "Model")
            ?? throw new InvalidDataException("Missing Model in xs-deepseek-1214.example.json");
    }

    internal static JsonObject BuildDefaultArenaSettings() => new()
    {
        ["RunName"] = "xs_arena", ["RunsOutputDirectory"] = @".\runs",
        ["BridgeBaseUrl"] = "http://127.0.0.1:18765", ["RenderMode"] = "ZeroRender",
        ["ExposeMatchMaxTurnsToLlm"] = false, ["PlayerRoundsPerTurn"] = 55,
        ["MaxParallelLlmCalls"] = 4, ["MaxSameTurnWakeUpWaves"] = 4, ["MaxSubPhasesPerTurn"] = 4,
        ["MaxTacticalWakeUpWaves"] = 20, ["TacticalWakeUpRounds"] = 12,
        ["SoftGateDegradeAfterRound"] = 34, ["AutoSaveEveryNTurns"] = 0,
        ["FullHexSnapshotEveryNTurns"] = 1, ["TurnAdvanceTimeoutSeconds"] = 180,
        ["BattleInactivityTimeoutSeconds"] = 420, ["MaxBattleWaitSeconds"] = 2400,
        ["EnableTacticalBattles"] = true, ["RequireModelDecisions"] = true
    };

    internal static List<JsonObject> LoadExampleProfiles(string repoRoot, string deepModel)
    {
        string baseDir = Path.Combine(Path.GetFullPath(repoRoot), "scripts", "profiles");
        JsonObject norm = CrossoverPort.LoadManifest((JsonObject?)null);
        var byModel = ScenarioJson.GetObj(norm, "ByModel")!;
        var outList = new List<JsonObject>();
        foreach (string name in new[] { "deepseek", "qwen" })
        {
            string profileFile = name == "deepseek" ? "xs-deepseek-1214.example.json" : $"xs-{name}.example.json";
            JsonObject cfg = ReadJsonStrictFile(Path.Combine(baseDir, profileFile));
            JsonObject prof = ScenarioJson.GetObj(cfg, "DefaultModelProfile")!.DeepClone().AsObject();
            string m = ScenarioJson.GetStrOrNull(prof, "Model") ?? "";
            if (name == "deepseek") ScenarioJson.Check(m == deepModel, "example deep model matches manifest");
            JsonObject rf = ScenarioJson.GetObj(ScenarioJson.GetObj(byModel, m), "RequestFields") ?? new JsonObject();
            if (rf.Count > 0 && !prof.ContainsKey("RequestFields"))
                prof["RequestFields"] = rf.DeepClone();
            outList.Add(prof);
        }
        return outList;
    }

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
