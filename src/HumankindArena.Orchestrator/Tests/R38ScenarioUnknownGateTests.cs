using System;
using System.IO;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunR38ScenarioUnknownGateTests(Action<string, Action> run)
    {
        run("R38 scenario-gate reads fail closed when the L1 definition is unavailable", () =>
        {
            string source = File.ReadAllText(Path.Combine(TestProjectRoot, "src", "HumankindLLMBridge", "Extractors", "ScenarioL1Access.cs"));
            Assert(source.Contains("return definition != null;", StringComparison.Ordinal),
                "ScenarioL1Access.TryGetScenarioDefinition must report a null L1 definition as unavailable.");
            Assert(!source.Contains("def == null ||", StringComparison.Ordinal),
                "Scenario gates must not turn a missing native definition into affirmative enabled flags.");
            Assert(source.Contains("return def.FactionSettings.EnableAffinities;", StringComparison.Ordinal) &&
                   source.Contains("return def.TechnologySettings.EnableTechnology;", StringComparison.Ordinal) &&
                   source.Contains("return def.ActionSettings.IsActionValid(actionType);", StringComparison.Ordinal),
                "Scenario gates must forward the native settings when the definition is available.");
            Assert(source.Contains("if (!TryMapArmyActionToActionType(armyAction, out ActionType mapped))", StringComparison.Ordinal) &&
                   source.Contains("enabled = false;", StringComparison.Ordinal),
                "An unmapped native army action must fall back to a guarded UI read or fail closed, never assume enabled.");
        });

        run("R38 buyout receipts use native order type instead of a missing-currency default", () =>
        {
            string source = File.ReadAllText(Path.Combine(TestProjectRoot, "src", "HumankindLLMBridge", "Orders", "OwnBuyoutObserver.cs"));
            Assert(source.Contains("r.OrderType==\"OrderBuyoutAvailableConstructionWithPopulation\"", StringComparison.Ordinal) &&
                   source.Contains("r.OrderType==\"OrderBuyoutConstructionWithPopulationAt\"", StringComparison.Ordinal) &&
                   source.Contains("string observedCurrency=r.OrderCurrencyType;", StringComparison.Ordinal) &&
                   source.Contains("string.IsNullOrEmpty(observedCurrency)", StringComparison.Ordinal),
                "Receipt matching must derive Population only from the exact native population-order type.");
            Assert(!source.Contains("r.OrderCurrencyType??\"Population\"", StringComparison.Ordinal),
                "Buyout receipt matching must not use a Population fallback for a missing currency.");
        });
    }
}
