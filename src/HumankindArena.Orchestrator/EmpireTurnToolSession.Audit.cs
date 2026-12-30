using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public sealed partial class EmpireTurnToolSession
{
    private static string BuildPromptForAudit(
        int round,
        int spentRounds,
        string userPrompt,
        DynamicToolPaletteSnapshot palette,
        List<LlmChatMessage> messages) =>
        round == spentRounds + 1
            ? userPrompt
            : $"[Interactive Tool Round #{round} — Active Tools ({palette.ActiveToolNames.Count}): {string.Join(", ", palette.ActiveToolNames)}]\n" +
              string.Join("\n\n", messages.Where(m => m.Role == "tool").TakeLast(10).Select(m => $"Tool `{m.Name}` (`{m.ToolCallId}`):\n{m.Content}"));

    private void LogLlmCallCompleted(int round, LlmStreamCallResult callRes, LlmCallAuditRecord audit)
    {
        Console.WriteLine($"  [LLM T{_turn} E{_empireIndex} Round#{round}] OK={callRes.Succeeded} | " +
                          $"Time={audit.TotalElapsedMs / 1000.0:F1}s | " +
                          $"Tokens: P={audit.PromptTokens:N0} (Cache={audit.CachedTokens:N0}) C={audit.CompletionTokens:N0} (R={audit.ReasoningTokens:N0}) | " +
                          $"ToolCalls={callRes.ToolCalls.Count} | PromptChars={audit.PromptChars:N0} ContinuationChars={audit.ContinuationChars:N0}");
    }
}
