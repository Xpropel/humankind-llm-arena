using System;
using System.IO;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunTakeover42NoInferredReceiptTests(Action<string, Action> run)
    {
        run("R42 receipts preserve unknown casualties and never infer a missing trade quantity", () =>
        {
            string military = File.ReadAllText(Path.Combine(TestProjectRoot, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diffs", "MilitaryDiffVerifier.cs"));
            string diffDir = Path.Combine(TestProjectRoot, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diffs");
            string diplomacy = File.ReadAllText(Path.Combine(diffDir, "SocietyAndDiplomacyDiffVerifier.cs"))
                + "\n" + File.ReadAllText(Path.Combine(diffDir, "SocietyAndDiplomacyDiffVerifier.Affinity.cs"))
                + "\n" + File.ReadAllText(Path.Combine(diffDir, "SocietyAndDiplomacyDiffVerifier.Diplomacy.cs"));
            Assert(military.Contains("GetValueOrDefault(\"AttackerDeadUnits\") ?? \"unknown\"", StringComparison.Ordinal) &&
                   military.Contains("GetValueOrDefault(\"DefenderDeadUnits\") ?? \"unknown\"", StringComparison.Ordinal),
                "Missing battle casualty fields must remain unknown.");
            Assert(diplomacy.Contains("if (recorded == null) continue;", StringComparison.Ordinal) &&
                   !diplomacy.Contains("recorded=\"1\"", StringComparison.Ordinal) &&
                   !diplomacy.Contains("recorded = \"1\"", StringComparison.Ordinal),
                "Historical trade receipts must not infer count=1 when the command omitted quantity.");
        });
    }
}
