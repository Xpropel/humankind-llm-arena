using System;
using System.IO;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunTakeover38LateWarForwardingTests(Action<string, Action> run)
    {
        run("R38 attack diagnostics preserve native unknown movement instead of fabricating zero", () =>
        {
            string source = File.ReadAllText(Path.Combine(
                TestProjectRoot, "src", "HumankindArena.Orchestrator", "Tools", "Simulation",
                "Diagnostics", "ActionFailureDiagnostics.cs"));
            Assert(source.Contains("EnginePanelInspector.RemainingMovement(army)", StringComparison.Ordinal) &&
                   source.Contains("EnginePanelInspector.FormatArmyMpDisplay", StringComparison.Ordinal),
                "Attack diagnostics must use the native movement-reading helper and its unknown-safe formatter.");
            Assert(!source.Contains("army.Units.Count > 0 ? army.Units.Min(u => u.MovementRatio) * army.MovementSpeed : 0f", StringComparison.Ordinal),
                "Attack diagnostics must not replace a missing/partial movement sample with MP=0.");
        });

        run("R38 buyout receipts do not infer queue head from a missing index", () =>
        {
            string source = File.ReadAllText(Path.Combine(
                TestProjectRoot, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diffs",
                "SettlementDiffVerifier.cs"));
            Assert(source.Contains("constructionIndex"), "Buyout receipt must keep its native construction identity.");
            Assert(source.Contains("out int qi) ? qi : -1", StringComparison.Ordinal),
                "A missing construction index must remain unknown instead of selecting queue index zero.");
        });

        run("R38 attack diagnostics do not reinterpret an army identity as a city", () =>
        {
            string source = File.ReadAllText(Path.Combine(
                TestProjectRoot, "src", "HumankindArena.Orchestrator", "Tools", "Simulation",
                "Diagnostics", "ActionFailureDiagnostics.cs"));
            Assert(source.Contains("only from the explicitly observed target tile", StringComparison.Ordinal),
                "Foreign attack diagnostics must bind a fallback territory to the observed target tile.");
            Assert(!source.Contains("t.SettlementGuid == targetGuid", StringComparison.Ordinal),
                "A foreign army/district identity must never be looked up as a settlement GUID.");
        });

        run("R38 city-economy diagnostics fail closed when settlement ownership is incomplete", () =>
        {
            string source = File.ReadAllText(Path.Combine(
                TestProjectRoot, "src", "HumankindLLMBridge", "SandboxOrderDiagnostics.CityAndEconomy.cs"));
            Assert(source.Contains("settlement?.Empire == null) return false", StringComparison.Ordinal),
                "A territory with no verified settlement owner must not pass the city-economy observation gate.");
            Assert(!source.Contains("settlement?.Empire == null) return true", StringComparison.Ordinal),
                "Missing settlement ownership must never be treated as an affirmative city-economy observation.");
        });
    }
}
