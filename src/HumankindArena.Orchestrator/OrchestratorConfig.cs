using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public sealed class ArenaMatchConfig
{
    public static string ResolveDefaultRunsDirectory()
    {
        string? envRuns = Environment.GetEnvironmentVariable("HK_ARENA_RUNS_DIR");
        return !string.IsNullOrWhiteSpace(envRuns) ? envRuns.Trim() : Path.GetFullPath("runs");
    }

    public string RunName { get; set; } = "humankind_4llm_150turns";
    public string BridgeBaseUrl { get; set; } = "http://127.0.0.1:18765";
    public string RunsOutputDirectory { get; set; } = ResolveDefaultRunsDirectory();
    // Applies only to new prepared recordings. Resumes honor the original manifest.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CompactActionViews { get; set; }
    // Optional operator pause at an unused prepared turn. No native result is inferred.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool PauseOnSoleSurvivor { get; set; }
    public string RenderMode { get; set; } = "ZeroRender";

    // Native battle automation is still available as an explicit choice in the player tool.
    public bool EnableTacticalBattles { get; set; } = true;
    public bool RequireManualBattles {get;set;}
    // Operator opt-in for continuing an interrupted XS trial on the official
    // endpoint. Such a trial is permanently excluded from model comparisons.
    public bool ResumeOnOfficialDeepSeek { get; set; }
    public int EmpireCount { get; set; } = 4;
    public int[]? PlayerSeats { get; set; }

    public List<int> SelectPlayerSeats(GameOverviewDto game)
    {
        var alive = game.MajorEmpires.Where(e => e.IsAlive).Select(e => e.EmpireIndex).Order().ToList();
        if (PlayerSeats == null) return alive.Take(Math.Max(1,EmpireCount)).ToList();
        if (PlayerSeats.Length == 0 || PlayerSeats.Length != PlayerSeats.Distinct().Count() ||
            PlayerSeats.Any(i => i < 0 || !game.MajorEmpires.Any(e => e.EmpireIndex == i)))
            throw new InvalidDataException("Select unique player seats in the current game.");
        return alive.Where(PlayerSeats.Contains).ToList();
    }

    public int MaxTurns { get; set; } = 150;
    public bool ExposeMatchMaxTurnsToLlm { get; set; } = false;
    public int PlayerRoundsPerTurn { get; set; } = 14;
    public int MaxParallelLlmCalls { get; set; } = 4;
    public int MaxSubPhasesPerTurn { get; set; } = 4;
    public int MaxSameTurnWakeUpWaves { get; set; } = 3;
    public int AutoSaveEveryNTurns { get; set; } = 10;
    public int FullHexSnapshotEveryNTurns { get; set; } = 10;
    public int TurnAdvanceTimeoutSeconds { get; set; } = 120;
    public int BattleInactivityTimeoutSeconds { get; set; } = 360;
    public int MaxBattleWaitSeconds { get; set; } = 1800;
    // In research runs, hold the game rather than interpreting an exhausted budget as a decision.
    public bool RequireModelDecisions { get; set; } = true;
    // If explicitly enabled, a successful final response without end_turn
    // can use the existing response-only waves. It never grants a new strategy phase.
    public bool AllowClosingReplyAtLimit { get; set; }
    // Separately opt in to inspection and explicit re-confirmation after a
    // rejected final tool. Never repeat an order or renew strategic actions.
    public bool AllowClosingReviewAfterRejection { get; set; }
    // Pre-declared opt-in allowing a seat that finishes its final strategic round
    // with a verified Applied manual battle/siege command (e.g. end_round) to continue
    // only its own active manual battle in the existing tactical reply budget.
    // Never grants strategic actions or replays prior commands.
    public bool AllowTacticalContinuationAtLimit { get; set; }
    public int MaxTacticalWakeUpWaves { get; set; } = 24;
    public int TacticalWakeUpRounds { get; set; } = 12;
    public int SoftGateDegradeAfterRound { get; set; } = 10;
    public string MapDiskSyncMode { get; set; } = "TurnEnd";

    // Only the operator's explicitly supplied lobby overrides are forwarded.
    public SessionNewGameRequest NewGameOptions { get; set; } = new();

    public PromptContextBudgetConfig ContextBudget { get; set; } = new();

    public LlmEndpointProfile DefaultModelProfile { get; set; } = new();
    public Dictionary<int, LlmEndpointProfile> EmpireModelOverrides { get; set; } = new();

    public LlmEndpointProfile ResolveProfileForEmpire(int empireIndex)
    {
        if (EmpireModelOverrides != null && EmpireModelOverrides.TryGetValue(empireIndex, out var ov) && ov != null)
            return ov;
        return DefaultModelProfile;
    }

    internal bool MissingPlayerCredential(IEnumerable<int>? seats = null)
    {
        var selected = seats ?? PlayerSeats;
        return selected is null
            ? DefaultModelProfile.MissingCredential() || EmpireModelOverrides.Values.Any(p => p.MissingCredential())
            : selected.Select(ResolveProfileForEmpire).Any(p => p.MissingCredential());
    }

    public static ArenaMatchConfig LoadFromFile(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"Config file not found: {path}");

        return LoadSettings(File.ReadAllText(path), Environment.GetEnvironmentVariable);
    }

    internal static ArenaMatchConfig LoadSettings(string raw, Func<string,string?> readCredential)
    {
        CodexEndpointValidation.CheckSource(raw);
        var cfg = JsonSerializer.Deserialize<ArenaMatchConfig>(raw, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        }) ?? new ArenaMatchConfig();

        // Migrate external (including per-seat) legacy launch profiles in memory
        // before we record effective settings or compare a continuation. Never
        // rewrite archived settings or infer the transport of a past request.
        if (cfg.DefaultModelProfile==null || cfg.EmpireModelOverrides==null ||
            cfg.EmpireModelOverrides.Values.Any(p=>p==null))
            throw new InvalidDataException("An endpoint profile is missing.");
        foreach (var profile in cfg.EmpireModelOverrides.Values.Prepend(cfg.DefaultModelProfile))
        {
            profile.ValidateCodexRoute();
            if (!profile.Stream) continue;
            Console.Error.WriteLine("Legacy Stream=true in launch settings. This run uses non-streaming JSON.");
            profile.Stream=false;
        }

        if (cfg.RequireManualBattles && (!cfg.EnableTacticalBattles || !cfg.RequireModelDecisions))
            throw new InvalidDataException("Manual combat requires tactical input and explicit model decisions.");
        if (cfg.ContextBudget != null && cfg.ContextBudget.EqualBudgetResearchMode && cfg.ContextBudget.HighContextFullDetailMode)
            throw new InvalidDataException("EqualBudgetResearchMode and HighContextFullDetailMode are mutually exclusive.");
        if (cfg.ContextBudget != null && cfg.ContextBudget.EqualBudgetResearchMode &&
            cfg.ContextBudget.EqualInputBudgetTokensCap.HasValue && cfg.ContextBudget.EqualInputBudgetTokensCap.Value <= 0)
            throw new InvalidDataException("EqualInputBudgetTokensCap must be positive when set.");
        if (cfg.DefaultModelProfile.IsLocalCli() && cfg.EmpireModelOverrides.Values.All(p => p.IsLocalCli()))
            return cfg;
        var envKey = readCredential("HUMANKIND_ARENA_API_KEY");
        if (!string.IsNullOrWhiteSpace(envKey))
        {
            if (!cfg.DefaultModelProfile.IsLocalCli())
                cfg.DefaultModelProfile.ApiKey = envKey.Trim();
            foreach (var ov in cfg.EmpireModelOverrides.Values)
            {
                if (!ov.IsLocalCli() && string.IsNullOrWhiteSpace(ov.ApiKey))
                    ov.ApiKey = envKey.Trim();
            }
        }

        // The dedicated provider key can never flow into a custom endpoint or model override.
        string? providerKey = readCredential("DEEPSEEK_API_KEY");
        if (!string.IsNullOrWhiteSpace(providerKey))
            foreach (var p in cfg.EmpireModelOverrides.Values.Prepend(cfg.DefaultModelProfile))
                if (p != null && !p.IsLocalCli() && p.IsOfficialDeepSeek()) p.ApiKey = providerKey.Trim();
        var relayKey=readCredential("ARENA_XS_API_KEY");
        if (!string.IsNullOrWhiteSpace(relayKey))
            foreach (var p in cfg.EmpireModelOverrides.Values.Prepend(cfg.DefaultModelProfile))
                if (p != null && !p.IsLocalCli() && p.IsXsRelay()) p.ApiKey=relayKey.Trim();
        return cfg;
    }

    public ArenaMatchConfig CreateRedactedClone()
    {
        var json = JsonSerializer.Serialize(this);
        var clone = JsonSerializer.Deserialize<ArenaMatchConfig>(json)!;
        clone.DefaultModelProfile.ApiKey = RedactSecret(clone.DefaultModelProfile.ApiKey);
        foreach (var kv in clone.EmpireModelOverrides)
        {
            kv.Value.ApiKey = RedactSecret(kv.Value.ApiKey);
        }
        return clone;
    }

    public static string RedactSecret(string? secret)
    {
        if (string.IsNullOrWhiteSpace(secret)) return string.Empty;
        return "****";
    }
}

public sealed class LlmEndpointProfile
{
    public bool IsCodexCli() => CodexEndpointValidation.Exact(this);
    internal bool ClaimsCodexRoute() => CodexEndpointValidation.Claimed(this);
    public bool IsLocalCli() => IsCodexCli() || (IsAgyCli() && !ClaimsCodexRoute());

    public void ValidateCodexRoute()
    {
        if (!IsCodexCli() && ClaimsCodexRoute())
            throw new InvalidDataException("Invalid or incomplete Codex CLI route.");
    }

    internal bool MissingCredential()
    {
        ValidateCodexRoute();
        return !IsLocalCli() && string.IsNullOrWhiteSpace(ApiKey);
    }

    public bool IsOfficialDeepSeek() =>
        Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri) && uri.Scheme == "https" &&
        uri.Host.Equals("api.deepseek.com", StringComparison.OrdinalIgnoreCase) && uri.IsDefaultPort &&
        uri.UserInfo.Length == 0 && uri.Query.Length == 0 && uri.Fragment.Length == 0 &&
        uri.AbsolutePath.TrimEnd('/') is "" or "/v1";

    public bool IsXsRelay() =>
        Uri.TryCreate(BaseUrl,UriKind.Absolute,out var u) && u.Scheme=="https" && u.IsDefaultPort &&
        u.Host.Equals("relay.example.invalid",StringComparison.OrdinalIgnoreCase) && u.AbsolutePath.TrimEnd('/')=="/v1" &&
        u.UserInfo.Length==0 && u.Query.Length==0 && u.Fragment.Length==0;

    public bool DeepSeekTools() => IsOfficialDeepSeek() ||
        (IsXsRelay() && !string.IsNullOrWhiteSpace(Model) &&
         Model.StartsWith("deepseek", StringComparison.OrdinalIgnoreCase));
    public bool QwenTools() => IsXsRelay() && !string.IsNullOrWhiteSpace(Model) &&
        Model.StartsWith("qwen", StringComparison.OrdinalIgnoreCase);
    public bool XsRelayThinkingTools() => IsXsRelay() && !string.IsNullOrWhiteSpace(Model) &&
        (!string.IsNullOrWhiteSpace(ReasoningEffort) || ThinkingBudget.HasValue ||
         Model.StartsWith("deepseek", StringComparison.OrdinalIgnoreCase) ||
         Model.StartsWith("qwen", StringComparison.OrdinalIgnoreCase) ||
         Model.StartsWith("glm-", StringComparison.OrdinalIgnoreCase) ||
         Model.StartsWith("minimax-", StringComparison.OrdinalIgnoreCase) ||
         Model.StartsWith("kimi-", StringComparison.OrdinalIgnoreCase));
    public bool IsAgyCli() =>
        string.Equals(ProviderName, "agy-cli", StringComparison.OrdinalIgnoreCase) ||
        (Uri.TryCreate(BaseUrl, UriKind.Absolute, out var u) &&
         u.Host.Equals("agy-cli.local", StringComparison.OrdinalIgnoreCase));

    public bool PreserveToolHistory() => DeepSeekTools() || QwenTools() || XsRelayThinkingTools() || IsLocalCli();
    public int? ThinkingBudget {get;set;}

    public string ProviderName { get; set; } = "XS";
    public string BaseUrl { get; set; } = "https://relay.example.invalid/v1";
    public string? AgyCliExecutablePath { get; set; }
    public string ApiKey { get; set; } = string.Empty;
    public string Model { get; set; } = "deepseek-v4.1-flash-1214";
    public string ReasoningEffort { get; set; } = "max";
    public int MaxOutputTokens { get; set; } = 262144;
    public bool Stream { get; set; } = false;
    public bool ParallelToolCalls { get; set; } = true;
    public double? Temperature { get; set; }
    public int RequestTimeoutSeconds { get; set; } = 600;
    // Retained for deserializing archived settings. No per-event timer is used.
    public int PerChunkIdleTimeoutSeconds { get; set; } = 180;
    public int MaxRetries { get; set; } = 3;
    public bool RequireServedModelMatch { get; set; } = true;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonObject? RequestFields { get; set; }
}

public sealed class PromptContextBudgetConfig
{
    public const int DefaultOutputReserveTokens = 393_216;
    public const int DefaultSystemAndToolSchemaReserveTokens = 36_000;
    public const int MaxSafeEffectiveInputTokens = 570_000;
    public const double ConservativeCharsPerToken = 2.5;
    public const double DynamicCharsPerToken = 4.0;
    public const int MaxSafeEffectiveInputChars = 1_250_000;

    public int ContextWindowTokens { get; set; } = 1_000_000;
    public double TargetContextUtilizationRatio { get; set; } = 0.70;
    public int OutputReserveTokens { get; set; } = DefaultOutputReserveTokens;
    public int SystemAndToolSchemaReserveTokens { get; set; } = DefaultSystemAndToolSchemaReserveTokens;
    public bool EnableHighCapacityPromptBudget { get; set; } = true;
    /// <summary>
    /// Opt-in per-match switch enabling <see cref="PromptBudgetPolicy.FromDynamicProfileBudget"/>
    /// (e.g., 700,000 effective input tokens on 1M/0.70 seats with 262,144 output reserve).
    /// Defaults to false to preserve legacy 570K/1.25M tests and archived profiles unchanged.
    /// </summary>
    public bool UseDynamicProfileBudget { get; set; } = false;

    /// <summary>
    /// Opt-in research fairness switch: pins every seat's effective input budget to the match-wide
    /// common denominator (max MaxOutputTokens across configured PlayerSeats, or EqualInputBudgetTokensCap
    /// when lower), removing output-reserve asymmetry in mixed-model games.
    /// </summary>
    public bool EqualBudgetResearchMode { get; set; } = false;

    /// <summary>
    /// Optional explicit ceiling (tokens) applied when EqualBudgetResearchMode is true.
    /// Must be positive when set; null uses the match-wide common denominator.
    /// </summary>
    public int? EqualInputBudgetTokensCap { get; set; }

    /// <summary>
    /// Opt-in explicit mode switch for unthrottled high-context full-detail engineering runs.
    /// Mutually exclusive with EqualBudgetResearchMode.
    /// </summary>
    public bool HighContextFullDetailMode { get; set; } = false;

    public int EffectiveInputTokenBudget
    {
        get
        {
            if (!EnableHighCapacityPromptBudget || ContextWindowTokens <= 0)
                return 20_000;
            double ratio = double.IsFinite(TargetContextUtilizationRatio)
                ? Math.Clamp(TargetContextUtilizationRatio, 0.10, 0.90)
                : 0.70;
            long byRatio = (long)Math.Floor(ContextWindowTokens * ratio);
            long reserve = Math.Max(0L, OutputReserveTokens) + Math.Max(0L, SystemAndToolSchemaReserveTokens);
            long availableAfterReserve = Math.Max(0L, ContextWindowTokens - reserve);
            long effective = Math.Min(byRatio, Math.Min(availableAfterReserve, MaxSafeEffectiveInputTokens));
            return (int)Math.Max(0L, effective);
        }
    }

    public int EffectiveInputCharBudget =>
        !EnableHighCapacityPromptBudget
            ? 80_000
            : (int)Math.Clamp((long)Math.Floor(EffectiveInputTokenBudget * ConservativeCharsPerToken), 0L, MaxSafeEffectiveInputChars);

    /// <summary>
    /// Computes effective input tokens dynamically from the model's context window, utilization ratio,
    /// and actual output/schema reserves without the legacy 570K static cap (e.g., 1M @ 0.70 with
    /// 262,144 output reserve and 36,000 schema reserve reaches the full 700,000-token target).
    /// </summary>
    public int ResolveDynamicInputTokenBudget(int outputReserveTokens, int? schemaReserveTokens = null)
    {
        if (!EnableHighCapacityPromptBudget || ContextWindowTokens <= 0)
            return 20_000;
        double ratio = double.IsFinite(TargetContextUtilizationRatio)
            ? Math.Clamp(TargetContextUtilizationRatio, 0.10, 0.90)
            : 0.70;
        long byRatio = (long)Math.Floor(ContextWindowTokens * ratio);
        long reserve = Math.Max(0L, outputReserveTokens) + Math.Max(0L, schemaReserveTokens ?? SystemAndToolSchemaReserveTokens);
        long availableAfterReserve = Math.Max(0L, ContextWindowTokens - reserve);
        return (int)Math.Clamp(Math.Min(byRatio, availableAfterReserve), 0L, int.MaxValue);
    }

    public int ResolveDynamicInputCharBudget(
        int outputReserveTokens,
        int? schemaReserveTokens = null,
        double charsPerToken = DynamicCharsPerToken)
    {
        if (!EnableHighCapacityPromptBudget)
            return 80_000;
        double effectiveCharsPerToken = double.IsFinite(charsPerToken) && charsPerToken > 0.0 ? charsPerToken : DynamicCharsPerToken;
        long tokens = ResolveDynamicInputTokenBudget(outputReserveTokens, schemaReserveTokens);
        return (int)Math.Clamp((long)Math.Floor(tokens * effectiveCharsPerToken), 0L, int.MaxValue);
    }

    /// <summary>
    /// Computes the profile's dynamic input token budget and a nominal 4.0 chars/token estimate.
    /// Runtime prompt assembly enforces the stricter scaled <see cref="PromptBudgetPolicy.ContinuationHardBudgetChars"/>
    /// (~1.719 chars/token) via <see cref="PromptBudgetPolicy.FromDynamicProfileBudget"/>.
    /// </summary>
    public (int InputTokens, int InputChars) ResolveForProfile(LlmEndpointProfile? profile, int? actualSchemaTokens = null)
    {
        int outReserve = profile != null ? Math.Max(0, profile.MaxOutputTokens) : Math.Max(0, OutputReserveTokens);
        int tokens = ResolveDynamicInputTokenBudget(outReserve, actualSchemaTokens);
        int chars = ResolveDynamicInputCharBudget(outReserve, actualSchemaTokens);
        return (tokens, chars);
    }
}
