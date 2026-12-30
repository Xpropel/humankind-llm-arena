using System;
using System.IO;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunTakeover43NoManualDefaultsTests(Action<string, Action> run)
    {
        run("R43 action diagnostics never invent missing native operation, ability, gift amount, constructible or society baseline", () =>
        {
            string Root(string relative) => Path.Combine(TestProjectRoot, "src", "HumankindArena.Orchestrator", relative);
            string simulation = File.ReadAllText(Root(Path.Combine("Tools", "Simulation", "SimulationOrderToolHandler.cs")));
            string dipDir = Root(Path.Combine("Tools", "Simulation", "Diffs"));
            string diplomacy = File.ReadAllText(Path.Combine(dipDir, "SocietyAndDiplomacyDiffVerifier.cs"))
                + "\n" + File.ReadAllText(Path.Combine(dipDir, "SocietyAndDiplomacyDiffVerifier.Affinity.cs"))
                + "\n" + File.ReadAllText(Path.Combine(dipDir, "SocietyAndDiplomacyDiffVerifier.Diplomacy.cs"));
            string validator = File.ReadAllText(Root(Path.Combine("Tools", "Simulation", "Validators", "MilitaryAndSocietyValidator.cs")));
            string settlement = File.ReadAllText(Root(Path.Combine("Tools", "Simulation", "Diffs", "SettlementDiffVerifier.cs")));
            string bilateral = File.ReadAllText(Root(Path.Combine("Tools", "Simulation", "Diffs", "BilateralEvidence.cs")));
            string formation = File.ReadAllText(Path.Combine(TestProjectRoot, "src", "PlayerScope", "BridgeGuard", "FormationMenu.cs"));
            Assert(!simulation.Contains("?? \"affinity_ability\"", StringComparison.Ordinal) &&
                   simulation.Contains("[AffinityState: unknown]", StringComparison.Ordinal),
                "Missing affinity ability must remain unknown.");
            Assert(!diplomacy.Contains("?? \"propose\"", StringComparison.Ordinal) &&
                   !diplomacy.Contains("?? \"purchase\"", StringComparison.Ordinal) &&
                   !diplomacy.Contains("?? \"affinity_ability\"", StringComparison.Ordinal) &&
                   diplomacy.Contains("p.ContainsKey(key) &&", StringComparison.Ordinal) &&
                   !diplomacy.Contains("bAx?.Value ?? 0", StringComparison.Ordinal) &&
                   !diplomacy.Contains("afterRel?.Tier ?? 0", StringComparison.Ordinal) &&
                   diplomacy.Contains("previousTier", StringComparison.Ordinal),
                "Diplomacy receipts must not infer operation, decision, ability, zero gift amount or society baselines.");
            Assert(validator.Contains("MissingOperation", StringComparison.Ordinal) &&
                   validator.Contains("MissingAction", StringComparison.Ordinal) &&
                   !validator.Contains("?? \"propose\"", StringComparison.Ordinal) &&
                   !validator.Contains("?? \"CreateDemand\"", StringComparison.Ordinal),
                "Validator must require explicit native operation and action.");
            Assert(settlement.Contains("?? \"unknown\"", StringComparison.Ordinal) &&
                   !settlement.Contains("?? \"Extractor\"", StringComparison.Ordinal),
                "Construction receipts must preserve an unknown native name.");
            Assert(!bilateral.Contains("draft.Money ?? 0m", StringComparison.Ordinal) &&
                   !bilateral.Contains("draft.Influence ?? 0m", StringComparison.Ordinal) &&
                   !bilateral.Contains("GetValueOrDefault(key)??\"0\"", StringComparison.Ordinal) &&
                   !bilateral.Contains("GetValueOrDefault(\"entityGuid\")??\"0\"", StringComparison.Ordinal) &&
                   bilateral.Contains("p.TryGetValue(key,out var raw)", StringComparison.Ordinal),
                "Gift receipt must require explicit amounts and must not convert missing native values to zero.");
            Assert(!formation.Contains("maxReach=1", StringComparison.Ordinal) &&
                   formation.Contains("MovementSpeed.HasValue", StringComparison.Ordinal) &&
                   formation.Contains("maxReach = -1", StringComparison.Ordinal),
                "Unknown native movement speed must not fabricate one reachable tile.");
        });
    }
}
