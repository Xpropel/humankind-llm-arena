using System;
using System.IO;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunTakeover39DlcGateTests(Action<string, Action> run)
    {
        run("R39 DLC gates fail closed when native validation is unavailable", () =>
        {
            string civic = File.ReadAllText(Path.Combine(TestProjectRoot, "src", "HumankindLLMBridge", "CivicChoiceNativeEffects.cs"));
            string society = File.ReadAllText(Path.Combine(TestProjectRoot, "src", "HumankindLLMBridge", "DefinitionInspector.Society.cs"));
            Assert(civic.Contains("if (MiDlcIsValid == null) return false;", StringComparison.Ordinal) &&
                   civic.Replace("\r\n", "\n").Contains("catch\n            {\n                CaptureDiagnostics.Unavailable();\n                return false;", StringComparison.Ordinal),
                "Civic effect DLC validation must suppress unknown or failing native checks.");
            Assert(society.Contains("if (MiSocietyDlcIsValid == null) return false;", StringComparison.Ordinal) &&
                   society.Contains("catch { CaptureDiagnostics.Unavailable(); return false; }", StringComparison.Ordinal),
                "Society effect DLC validation must suppress unknown or failing native checks.");
            Assert(!civic.Contains("if (MiDlcIsValid == null) return true;", StringComparison.Ordinal) &&
                   !society.Contains("if (MiSocietyDlcIsValid == null) return true;", StringComparison.Ordinal) &&
                   !society.Contains("catch { return true; }", StringComparison.Ordinal),
                "A missing or throwing DLC validator must never be interpreted as enabled.");
        });
    }
}
