using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Orchestrator.Llm;

namespace HumankindArena.Orchestrator;

public sealed partial class EmpireTurnToolSession
{
    internal readonly record struct SessionBudgetResolution(
        PromptBudgetPolicy Policy,
        int EffectiveOutputReserveTokens,
        int? EffectiveInputBudgetTokens,
        string BudgetMode);

    internal static (int SystemChars, int ToolSchemaChars, int EstimatedSystemAndToolTokens) MeasureSystemAndToolOverhead(
        string systemPrompt, IReadOnlyList<object>? openAiTools)
    {
        int sysChars = systemPrompt != null ? systemPrompt.Length : 0;
        int toolChars = openAiTools != null && openAiTools.Count > 0
            ? JsonSerializer.Serialize(openAiTools, OpenAiStreamingClient.CompactJsonOptions).Length
            : 0;
        int tokens = ManualRepository.EstimateTokens(systemPrompt ?? string.Empty)
            + (toolChars > 0 ? (int)Math.Ceiling(toolChars / PromptContextBudgetConfig.ConservativeCharsPerToken) : 0);
        return (sysChars, toolChars, tokens);
    }

    internal static int ResolveMatchCommonOutputReserve(ArenaMatchConfig? config, PromptContextBudgetConfig cb)
    {
        int common = Math.Max(0, cb.OutputReserveTokens);
        if (config == null)
            return common;

        IEnumerable<int> seats = config.PlayerSeats != null && config.PlayerSeats.Length > 0
            ? config.PlayerSeats
            : Enumerable.Range(0, Math.Max(0, config.EmpireCount));
        foreach (int seat in seats)
        {
            var seatProfile = config.ResolveProfileForEmpire(seat);
            if (seatProfile != null && seatProfile.MaxOutputTokens > common)
                common = seatProfile.MaxOutputTokens;
        }
        return common;
    }

    internal static SessionBudgetResolution ResolveSessionPromptPolicy(
        PromptContextBudgetConfig? cb,
        ArenaMatchConfig? config,
        LlmEndpointProfile? profile,
        int actualSystemAndToolSchemaTokens = 0,
        PromptBudgetPolicy? fallbackPolicy = null)
    {
        int profileOutput = profile != null ? Math.Max(0, profile.MaxOutputTokens) : 0;
        if (cb == null)
            return new(PromptBudgetPolicy.Legacy80K, profileOutput, null, "Legacy80K");

        if (cb.EqualBudgetResearchMode && cb.HighContextFullDetailMode)
            throw new InvalidDataException("EqualBudgetResearchMode and HighContextFullDetailMode are mutually exclusive.");

        if (cb.EnableHighCapacityPromptBudget && cb.EqualBudgetResearchMode && cb.ContextWindowTokens <= 0)
            throw new InvalidDataException("Equal budget requires a positive context window.");
        if (!cb.EnableHighCapacityPromptBudget || cb.ContextWindowTokens <= 0)
            return new(PromptBudgetPolicy.Legacy80K, Math.Max(cb.OutputReserveTokens, profileOutput), 20_000, "Legacy80K");

        int schemaReserve = Math.Max(cb.SystemAndToolSchemaReserveTokens, Math.Max(0, actualSystemAndToolSchemaTokens));
        if (cb.EqualBudgetResearchMode)
        {
            if (cb.EqualInputBudgetTokensCap.HasValue && cb.EqualInputBudgetTokensCap.Value <= 0)
                throw new InvalidDataException("EqualInputBudgetTokensCap must be positive when set.");

            int commonOutputReserve = Math.Max(profileOutput, ResolveMatchCommonOutputReserve(config, cb));
            int rawTokens = PromptBudgetPolicy.ComputeDynamicEffectiveInputTokens(
                cb.ContextWindowTokens,
                cb.TargetContextUtilizationRatio,
                cb.EnableHighCapacityPromptBudget,
                commonOutputReserve,
                schemaReserve);
            int effTokens = cb.EqualInputBudgetTokensCap.HasValue
                ? Math.Min(rawTokens, cb.EqualInputBudgetTokensCap.Value)
                : rawTokens;
            var policy = PromptBudgetPolicy.FromExplicitEffectiveInputTokens(effTokens);
            // Keep the same input cap on mixed seats. The smaller CLI reserve
            // leaves exactly the same room as the relay at the tested windows.
            if(profile?.IsCodexCli()==true){
                int local=PromptBudgetPolicy.ComputeDynamicEffectiveInputTokens(
                    Math.Min(cb.ContextWindowTokens,Llm.CodexSeat.EffectiveWindow),cb.TargetContextUtilizationRatio,
                    cb.EnableHighCapacityPromptBudget,profileOutput,schemaReserve);
                if(local<effTokens)throw new InvalidDataException("Shared input budget exceeds the selected Codex context.");
                return new(policy, profileOutput, effTokens, "EqualBudgetResearch");
            }
            return new(policy, commonOutputReserve, effTokens, "EqualBudgetResearch");
        }

        if (cb.HighContextFullDetailMode)
        {
            int dynOut = profileOutput > 0 ? profileOutput : Math.Max(0, cb.OutputReserveTokens);
            int effTokens = PromptBudgetPolicy.ComputeDynamicEffectiveInputTokens(
                cb.ContextWindowTokens,
                cb.TargetContextUtilizationRatio,
                cb.EnableHighCapacityPromptBudget,
                dynOut,
                schemaReserve);
            var policy = PromptBudgetPolicy.FromExplicitEffectiveInputTokens(effTokens);
            return new(policy, dynOut, effTokens, "HighContextFullDetail");
        }

        if (cb.UseDynamicProfileBudget)
        {
            int dynOut = profileOutput > 0 ? profileOutput : Math.Max(0, cb.OutputReserveTokens);
            int effTokens = PromptBudgetPolicy.ComputeDynamicEffectiveInputTokens(
                cb.ContextWindowTokens,
                cb.TargetContextUtilizationRatio,
                cb.EnableHighCapacityPromptBudget,
                dynOut,
                schemaReserve);
            var policy = fallbackPolicy ?? ResolvePromptPolicy(cb, profile, actualSystemAndToolSchemaTokens);
            return new(policy, dynOut, effTokens, "DynamicPerProfile");
        }

        int staticOut = Math.Max(cb.OutputReserveTokens, profileOutput);
        int staticTokens = PromptBudgetPolicy.ComputeEffectiveInputTokens(
            cb.ContextWindowTokens,
            cb.TargetContextUtilizationRatio,
            cb.EnableHighCapacityPromptBudget,
            staticOut,
            schemaReserve);
        var staticPolicy = fallbackPolicy ?? ResolvePromptPolicy(cb, profile, actualSystemAndToolSchemaTokens);
        return new(staticPolicy, staticOut, staticTokens, "StaticHighCap570K");
    }

    private SessionBudgetResolution ResolveSessionBudget(
        PromptContextBudgetConfig? cb,
        LlmEndpointProfile? profile,
        int actualSystemAndToolSchemaTokens,
        PromptBudgetPolicy? fallbackPolicy = null) =>
        ResolveSessionPromptPolicy(cb, _config, profile, actualSystemAndToolSchemaTokens, fallbackPolicy);
}
