using System;
using System.IO;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunTakeover40DefaultValueTests(Action<string, Action> run)
    {
        run("R40 military receipt prose does not guess an era for a star label", () =>
        {
            string source = File.ReadAllText(Path.Combine(TestProjectRoot, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diffs", "MilitaryDiffVerifier.cs"));
            Assert(source.Contains("after.EraAndCulture?.CurrentEraIndex is int era", StringComparison.Ordinal) &&
                   source.Contains("? (era == 0 ? \"HunterStar\" : \"MilitaristStar\")", StringComparison.Ordinal) &&
                   source.Contains(": \"EraStar\"", StringComparison.Ordinal),
                "A missing current era must use a generic observed label instead of assuming era 1.");
            Assert(!source.Contains("CurrentEraIndex ?? 1", StringComparison.Ordinal),
                "Military receipt prose must not substitute a fixed era when the native era is unknown.");
        });
    }
}
