using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// v0.6.6 hotfix regression tests (#254-#256) for the three residual offline-test blind spots:
/// (1) MajorEmpire.EraLevel must read EditableProperty.Value as a PROPERTY (HUMANKIND build), not a field;
/// (2) MoneyStock lives on MajorEmpire (EditableProperty), not DepartmentOfTheTreasury; insufficient-money
///     diagnostics must print the real treasury rather than a fabricated 0.0;
/// (3) extreme continuation compaction must never null an assistant reasoning_content (thinking-mode
///     tool chains may reject a missing key).
/// All engine-free; source scans are comment-aware.
/// </summary>
public static partial class ArchitectureUnitTests
{
    private static void RunV065HotfixTests(Action<string, Action> Run)
    {
        Run("254. V065.6 Hotfix (EraLevel): EditableProperty.Value is read through the Value PROPERTY and EraLevel is resolved from the declaring Empire base type", () =>
        {
            string sandbox = V065Code("src/HumankindLLMBridge/SandboxAccess.cs")+
                V065Code("src/HumankindLLMBridge/SandboxAccess.ArmyCare.cs");
            Assert(sandbox.Contains("TryReadEditableFixedPoint", StringComparison.Ordinal),
                "SandboxAccess must use the shared EditableProperty.Value reader (never a field named Value).");
            Assert(sandbox.Contains("AccessTools.Property(EditablePropertyType,", StringComparison.Ordinal),
                "EditableProperty.Value must be resolved with AccessTools.Property on Amplitude.Framework.Simulation.EditableProperty.");
            Assert(sandbox.Contains("AccessTools.Field(EmpireSimType,", StringComparison.Ordinal),
                "EraLevel is declared on Simulation.Empire; resolve it from the base type, not MajorEmpire.");
            Assert(!sandbox.Contains("AccessTools.Field(eraProp.GetType(),", StringComparison.Ordinal),
                "the old eraProp.GetType() + Field(\"Value\") reflection (always null) must not come back.");
            Assert(!sandbox.Contains("AccessTools.Field(eraProp.GetType(),", StringComparison.Ordinal),
                "the old lower-case value field fallback must not come back.");
        });

        Run("255. V065.6 Hotfix (MoneyStock): treasury reads MajorEmpire.MoneyStock EditableProperty via its Value property in both the heal diagnostics and order diagnostics", () =>
        {
            string sandbox = V065Code("src/HumankindLLMBridge/SandboxAccess.cs")+
                V065Code("src/HumankindLLMBridge/SandboxAccess.ArmyCare.cs");
            string engine = V065Code("src/HumankindLLMBridge/SandboxOrderDiagnostics.EngineAccess.cs");
            Assert(sandbox.Contains("FiMajorMoneyStock") && sandbox.Contains("AccessTools.Property(EditablePropertyType,") &&
                   !sandbox.Contains("FiTreasuryMoneyStock"),"The economy reader must read the native major empire property.");
            Assert(!engine.Contains("FiTreasuryMoneyStock") && !engine.Contains("FiMajorMoneyStock") &&
                   !engine.Contains("NotEnoughMoney"),"Order diagnostics may not infer rejection from a balance.");
            Assert(sandbox.Contains("ValidateOrderHealUnits") && sandbox.Contains("ValidateOrderUpgradeUnits"),
                "Read the actual army-care validators.");
        });

        Run("256. V065.6 Hotfix (reasoning_content): extreme 5-level/final continuation compaction keeps a non-null reasoning_content marker on every assistant turn", () =>
        {
            string code = V065Code("src/HumankindArena.Orchestrator/Tools/WonderPlacementEnricher.cs");
            Assert(!code.Contains("ReasoningContent = null", StringComparison.Ordinal),
                "continuation compaction must never assign null to ReasoningContent (OpenAI clients omit the key).");
            Assert(V065Source("src/HumankindArena.Orchestrator/Tools/WonderPlacementEnricher.cs").Contains("ReasoningContent = \"[compacted]\"", StringComparison.Ordinal),
                "compacted reasoning must carry the explicit non-empty \"[compacted]\" marker.");

            // Force the extreme level: 120 reasoning-bearing assistant turns + 120 tool rows at ~1.2K each.
            // Levels 1-4 still leave >80K; level 5 (cap=0) must replace reasoning with the marker, not null.
            var messages = new List<LlmChatMessage>
            {
                new() { Role = "system", Content = new string('S', 300) },
                new() { Role = "user", Content = new string('U', 500) }
            };
            for (int i = 0; i < 120; i++)
            {
                messages.Add(new LlmChatMessage
                {
                    Role = "assistant",
                    Content = null,
                    ReasoningContent = new string('R', 5_000),
                    ToolCalls = new List<LlmToolCall>
                    {
                        new() { Id = $"call_{i}", Name = "view_panel", ArgumentsJson = "{\"tab\":\"cities\"}" }
                    }
                });
                messages.Add(new LlmChatMessage
                {
                    Role = "tool",
                    ToolCallId = $"call_{i}",
                    Name = "view_panel",
                    Content = "row " + i + ": " + new string('T', 1_200)
                });
            }

            int assistantWithReasoning = messages.Count(m => m.Role == "assistant" && !string.IsNullOrEmpty(m.ReasoningContent));
            Assert(assistantWithReasoning == 120, "fixture must start with 120 reasoning-bearing assistant turns.");
            var metrics = ContinuationPromptBudget.Apply(messages);
            Assert(metrics.RawChars > 80_000, $"fixture must exceed the continuation budget before compaction (raw={metrics.RawChars}).");
            Assert(metrics.Chars <= 80_000, $"extreme compaction must converge to <=80,000 chars (got {metrics.Chars}).");
            var nulled = messages.Where(m => m.Role == "assistant" && m.ReasoningContent == null).ToList();
            Assert(nulled.Count == 0,
                $"every assistant reasoning_content must remain non-null after compaction (nulled={nulled.Count}).");
            Assert(messages.Any(m => m.Role == "assistant" && m.ReasoningContent == "[compacted]"),
                "the extreme level must mark compacted reasoning with \"[compacted]\" instead of suppressing the key.");
            Assert(messages.Count(m => m.Role == "tool") == 120,
                "compaction must not delete tool messages (tool-call pairing stays protocol-valid).");
        });
    }
}
