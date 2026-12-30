using System.Text.Json.Nodes;

namespace HumankindArena.ScenarioBank;

public static partial class CrossoverPort
{
    private const int DefaultRequestTimeoutSeconds = 720;
    private const int DefaultMaxRetries = 3;

    private static JsonObject BuildDefaultArenaSettings() => new()
    {
        ["RunName"] = "xs_arena",
        ["RunsOutputDirectory"] = @".\runs",
        ["BridgeBaseUrl"] = "http://127.0.0.1:18765",
        ["RenderMode"] = "ZeroRender",
        ["ExposeMatchMaxTurnsToLlm"] = false,
        ["PlayerRoundsPerTurn"] = 55,
        ["MaxParallelLlmCalls"] = 4,
        ["MaxSameTurnWakeUpWaves"] = 4,
        ["MaxSubPhasesPerTurn"] = 4,
        ["MaxTacticalWakeUpWaves"] = 20,
        ["TacticalWakeUpRounds"] = 12,
        ["SoftGateDegradeAfterRound"] = 34,
        ["AutoSaveEveryNTurns"] = 0,
        ["FullHexSnapshotEveryNTurns"] = 1,
        ["TurnAdvanceTimeoutSeconds"] = 180,
        ["BattleInactivityTimeoutSeconds"] = 420,
        ["MaxBattleWaitSeconds"] = 2400,
        ["EnableTacticalBattles"] = true,
        ["RequireModelDecisions"] = true
    };

    public static (JsonObject BaseCfg, Dictionary<string, JsonObject> Profiles) LoadProfileTemplates(
        JsonObject normManifest, string repoRoot, string? manifestDir = null)
    {
        JsonObject? baseCfg = null;
        var profiles = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        JsonArray models = ScenarioJson.GetArr(normManifest, "Models")
            ?? throw new InvalidDataException("Experiment manifest requires at least 2 declared models");

        foreach (JsonNode? node in models)
        {
            if (node is not JsonObject spec)
                throw new InvalidDataException("Each manifest model entry must be an object");
            string? path = ScenarioJson.GetStrOrNull(spec, "ProfilePath");
            JsonObject cfg, prof;
            if (!string.IsNullOrEmpty(path))
            {
                string resolved = ResolveProfilePath(path, repoRoot, manifestDir);
                cfg = ScenarioJson.ReadStrictObject(resolved);
                JsonObject rawProf = ScenarioJson.GetObj(cfg, "DefaultModelProfile")
                    ?? throw new InvalidDataException("Select unmodified credential-free profiles");
                prof = rawProf.DeepClone().AsObject();
                cfg.Remove("DefaultModelProfile");
                JsonObject? overrides = ScenarioJson.GetObj(cfg, "EmpireModelOverrides");
                bool ok = string.IsNullOrEmpty(ScenarioJson.GetStrOrNull(prof, "ApiKey")) &&
                          (overrides == null || overrides.Count == 0) &&
                          ScenarioJson.GetStrOrNull(cfg, "BridgeBaseUrl") == "http://127.0.0.1:18765" &&
                          ScenarioJson.GetBoolOrFalse(cfg, "RequireModelDecisions") &&
                          ScenarioJson.GetBoolOrFalse(cfg, "EnableTacticalBattles") &&
                          ScenarioJson.IsExactInt(cfg["AutoSaveEveryNTurns"], out long ase) && ase == 0;
                ScenarioJson.Require(ok, "Select unmodified credential-free profiles");
                JsonObject specRf = ScenarioJson.GetObj(spec, "RequestFields") ?? new JsonObject();
                if (specRf.Count > 0 && !prof.ContainsKey("RequestFields"))
                    prof["RequestFields"] = specRf.DeepClone();
            }
            else
            {
                cfg = BuildDefaultArenaSettings();
                prof = new JsonObject
                {
                    ["ProviderName"] = ScenarioJson.CloneOrNull(spec["ProviderName"]),
                    ["BaseUrl"] = ScenarioJson.CloneOrNull(spec["BaseUrl"]),
                    ["Model"] = ScenarioJson.CloneOrNull(spec["Model"]),
                    ["ReasoningEffort"] = ScenarioJson.CloneOrNull(spec["ReasoningEffort"]),
                    ["MaxOutputTokens"] = ScenarioJson.CloneOrNull(spec["MaxOutputTokens"]),
                    ["Stream"] = ScenarioJson.CloneOrNull(spec["Stream"]),
                    ["ParallelToolCalls"] = ScenarioJson.CloneOrNull(spec["ParallelToolCalls"]),
                    ["RequestTimeoutSeconds"] = DefaultRequestTimeoutSeconds,
                    ["MaxRetries"] = DefaultMaxRetries
                };
                if (ScenarioJson.Prop(spec, "ThinkingBudget") != null)
                    prof["ThinkingBudget"] = spec["ThinkingBudget"]!.DeepClone();
                if (ScenarioJson.Prop(spec, "Temperature") != null)
                    prof["Temperature"] = spec["Temperature"]!.DeepClone();
                JsonObject specRf = ScenarioJson.GetObj(spec, "RequestFields") ?? new JsonObject();
                if (specRf.Count > 0)
                    prof["RequestFields"] = specRf.DeepClone();
            }

            if (baseCfg == null) baseCfg = cfg;
            else ScenarioJson.Require(SameValue(cfg, baseCfg), "The profiles change non-model settings");
            profiles[ValidateProfile(prof, normManifest)] = prof;
        }

        JsonObject byModel = ScenarioJson.GetObj(normManifest, "ByModel") ?? new JsonObject();
        ScenarioJson.Require(profiles.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(byModel.Select(kv => kv.Key)),
            "Profiles do not match declared manifest models");
        ProfileSignatures(profiles.Values, normManifest);
        return (baseCfg!, profiles);
    }

    public static Dictionary<string, Dictionary<int, string>> Prepare(
        string reportPath, string? savesFolder, string outDir, IReadOnlyList<int> swapSeats,
        string repoRoot, string? manifestPath = null)
    {
        if (!string.IsNullOrEmpty(manifestPath))
            return PrepareExperiment(reportPath, savesFolder, outDir, manifestPath, repoRoot, seats: null, primarySeats: swapSeats);

        var (capture, sourcePath) = PairPort.CheckedCapture(reportPath, repoRoot, savesFolder);
        var playerSeats = ReadValidatedPlanSeats(capture);
        var assignment = Choices(playerSeats, swapSeats);
        ValidateLiveParticipants(capture, assignment["A"].Keys);
        JsonObject norm = LoadManifest((string?)null);
        var (baseCfg, profiles) = LoadProfileTemplates(norm, repoRoot);
        string defaultModel = ScenarioJson.GetStrOrNull(ScenarioJson.GetArr(norm, "Models")![0] as JsonObject, "Model")!;
        WritePreparedExperiment(outDir, capture, sourcePath, baseCfg, profiles, defaultModel, assignment, manifestToWrite: null);
        return assignment;
    }

    public static Dictionary<string, Dictionary<int, string>> PrepareExperiment(
        string reportPath, string? savesFolder, string outDir, string? manifestPath,
        string repoRoot, IReadOnlyList<int>? seats = null, IReadOnlyList<int>? primarySeats = null)
    {
        string? manifestDir = !string.IsNullOrEmpty(manifestPath)
            ? Path.GetDirectoryName(Path.GetFullPath(manifestPath))
            : null;
        JsonObject norm = LoadManifest(manifestPath);
        var (capture, sourcePath) = PairPort.CheckedCapture(reportPath, repoRoot, savesFolder);
        var planSeats = ReadValidatedPlanSeats(capture);
        IReadOnlyList<int> targetSeats = seats != null ? seats.ToList() : planSeats;
        var modelNames = ScenarioJson.GetArr(norm, "Models")!
            .OfType<JsonObject>()
            .Select(m => ScenarioJson.GetStrOrNull(m, "Model")!)
            .ToList();

        Dictionary<string, Dictionary<int, string>> assignment;
        if (primarySeats != null)
        {
            ScenarioJson.Require(modelNames.Count == 2, "Custom swap-seat subset requires a 2-model manifest");
            assignment = Choices(targetSeats, primarySeats.ToList(), models: modelNames);
        }
        else
        {
            assignment = RotationChoices(targetSeats, modelNames);
        }

        ValidateLiveParticipants(capture, assignment["A"].Keys);
        var (baseCfg, profiles) = LoadProfileTemplates(norm, repoRoot, manifestDir);
        var manifestDoc = new JsonObject
        {
            ["Schema"] = 1,
            ["Models"] = ScenarioJson.GetArr(norm, "Models")!.DeepClone()
        };
        WritePreparedExperiment(outDir, capture, sourcePath, baseCfg, profiles, modelNames[0], assignment, manifestDoc);
        return assignment;
    }

    private static string ResolveProfilePath(string rawPath, string repoRoot, string? manifestDir)
    {
        string normalized = rawPath.Replace('/', Path.DirectorySeparatorChar);
        if (Path.IsPathRooted(normalized)) return normalized;
        if (!string.IsNullOrEmpty(manifestDir))
        {
            string candidate = Path.Combine(manifestDir, normalized);
            if (File.Exists(candidate)) return candidate;
        }
        return Path.Combine(Path.GetFullPath(repoRoot), normalized);
    }

    private static List<int> ReadValidatedPlanSeats(JsonObject capture)
    {
        JsonObject plan = ScenarioJson.GetObj(capture, "Plan") ?? new JsonObject();
        JsonObject players = ScenarioJson.GetObj(plan, "Players") ?? new JsonObject();
        ScenarioJson.Require(
            ScenarioJson.GetBoolOrFalse(players, "ManualBattles") &&
            ScenarioJson.IsExactInt(players["Turns"], out long turns) && turns > 0,
            "Select manual battles, a seat list and a positive trial duration");
        JsonArray seatsArr = ScenarioJson.GetArr(players, "Seats")
            ?? throw new InvalidDataException("Select manual battles, a seat list and a positive trial duration");
        var list = new List<int>(seatsArr.Count);
        foreach (JsonNode? n in seatsArr)
        {
            ScenarioJson.Require(ScenarioJson.IsExactInt(n, out long s) && s >= int.MinValue && s <= int.MaxValue,
                "Select a nonempty strict subset of the participating seats for the swapped model in arm A");
            list.Add((int)s);
        }
        return list;
    }

    private static void ValidateLiveParticipants(JsonObject capture, IEnumerable<int> selectedSeats)
    {
        JsonArray seats = ScenarioJson.GetArr(capture, "Seats") ?? new JsonArray();
        foreach (int s in selectedSeats)
        {
            bool ok = s >= 0 && s < seats.Count &&
                      seats[s] is JsonObject row &&
                      ScenarioJson.GetBoolOrFalse(row, "IsAlive") &&
                      ScenarioJson.IsExactInt(row["Seat"], out long seatIdx) && seatIdx == s;
            ScenarioJson.Require(ok, "Select live participants");
        }
    }

    private static void WritePreparedExperiment(
        string outDir, JsonObject capture, string sourcePath, JsonObject baseCfg,
        Dictionary<string, JsonObject> profiles, string defaultModel,
        Dictionary<string, Dictionary<int, string>> assignment, JsonObject? manifestToWrite)
    {
        string fullOut = Path.GetFullPath(outDir);
        if (Directory.Exists(fullOut) || File.Exists(fullOut))
            throw new IOException("Output directory already exists: " + fullOut);
        Directory.CreateDirectory(fullOut);

        ScenarioJson.WriteJsonNew(Path.Combine(fullOut, "opening.json"), PairPort.MakePlan(capture, sourcePath, fullOut));
        if (manifestToWrite != null)
            ScenarioJson.WriteJsonNew(Path.Combine(fullOut, "manifest.json"), manifestToWrite);

        foreach (var (arm, models) in assignment)
        {
            var armCfg = baseCfg.DeepClone().AsObject();
            armCfg["RunName"] = "crossover_" + arm;
            armCfg["RunsOutputDirectory"] = Path.Combine(fullOut, arm, "runs");
            armCfg["PlayerSeats"] = new JsonArray(models.Keys.OrderBy(s => s).Select(s => (JsonNode)JsonValue.Create(s)!).ToArray());
            armCfg["RequireManualBattles"] = true;
            armCfg["DefaultModelProfile"] = profiles[defaultModel].DeepClone();
            var overrides = new JsonObject();
            foreach (var (seat, model) in models)
                overrides[seat.ToString()] = profiles[model].DeepClone();
            armCfg["EmpireModelOverrides"] = overrides;
            ScenarioJson.WriteJsonNew(Path.Combine(fullOut, arm + ".json"), armCfg);
        }
    }
}
