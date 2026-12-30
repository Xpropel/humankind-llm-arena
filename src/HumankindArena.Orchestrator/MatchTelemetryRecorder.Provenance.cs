using System.Security.Cryptography;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// R21 (P2-C4): Persists deterministic build, prompt, and tool-catalog provenance into
/// <see cref="MatchManifestRecord"/> on match start and live game metadata binding.
/// Never exports raw prompt text, API keys, or seat-specific data.
/// </summary>
public sealed class MatchBuildProvenance
{
    public BridgeModulesDto? Game { get; set; }
    public string Contracts { get; set; } = string.Empty;
    public string Host { get; set; } = string.Empty;
    public string Client { get; set; } = string.Empty;
    public string? ManualsSha256 { get; set; }
}

public sealed partial class MatchTelemetryRecorder
{
    internal static string ComputeToolCatalogSha256()
    {
        var ordered = TurnToolCatalog.AllSpecs.Values
            .OrderBy(s => s.Name, StringComparer.Ordinal)
            .Select(s => s.OpenAiDefinition)
            .ToArray();
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(ordered);
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    internal static string ComputeSystemPromptTemplateSha256(ArenaMatchConfig config)
    {
        int visibleMaxTurns = config.ExposeMatchMaxTurnsToLlm ? config.MaxTurns : 0;
        int totalEmpires = Math.Max(1, config.EmpireCount);
        string template = LlmResponseParser.BuildToolCallingSystemPrompt(
            empireIndex: 0,
            empireName: "TemplateEmpire",
            maxTurns: visibleMaxTurns,
            totalEmpires: totalEmpires);
        return Convert.ToHexString(SHA256.HashData(Utf8NoBom.GetBytes(template)));
    }

    private static MatchBuildProvenance CaptureBuildProvenance(BridgeModulesDto? gameModules)
    {
        var stamp = TrialBuild.Current(gameModules, new ManualRepository());
        return new MatchBuildProvenance
        {
            Game = stamp.Game,
            Contracts = stamp.Contracts,
            Host = stamp.Host,
            Client = stamp.Client,
            ManualsSha256 = stamp.ManualsSha256
        };
    }

    private static void PopulateStartupProvenance(MatchManifestRecord manifest, ArenaMatchConfig config)
    {
        manifest.Build = CaptureBuildProvenance(null);
        manifest.SystemPromptSha256 = ComputeSystemPromptTemplateSha256(config);
        manifest.ToolCatalogSha256 = ComputeToolCatalogSha256();
    }

    private static void UpdateOverviewProvenance(MatchManifestRecord manifest, GameOverviewDto overview)
    {
        if (!string.IsNullOrWhiteSpace(overview.PluginVersion))
            manifest.PluginVersion = overview.PluginVersion;
        if (manifest.Build == null || (manifest.Build.Game == null && overview.Modules != null))
            manifest.Build = CaptureBuildProvenance(overview.Modules ?? manifest.Build?.Game);
        if (string.IsNullOrEmpty(manifest.ToolCatalogSha256))
            manifest.ToolCatalogSha256 = ComputeToolCatalogSha256();
        if (string.IsNullOrEmpty(manifest.SystemPromptSha256) && manifest.RedactedConfig != null)
            manifest.SystemPromptSha256 = ComputeSystemPromptTemplateSha256(manifest.RedactedConfig);
    }
}
