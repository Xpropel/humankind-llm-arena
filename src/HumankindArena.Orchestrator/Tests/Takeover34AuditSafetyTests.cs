using System;
using System.IO;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunTakeover34AuditSafetyTests(Action<string, Action> run)
    {
        run("R34 audit rejects a partially materialized army row before dereference", () =>
        {
            string source = File.ReadAllText(Path.Combine(TestProjectRoot, "src", "HumankindArena.Orchestrator", "LivePlayerAudit.Tools.cs"));
            int rowRead = source.IndexOf("var old = oldRows[0];", StringComparison.Ordinal);
            if (rowRead < 0)
            {
                Assert(false, "ArmySelectionChanged source anchor is missing.");
                return;
            }
            int nullGuard = source.IndexOf("if (old is null || next is null) return true;", rowRead, StringComparison.Ordinal);
            if (nullGuard < 0)
            {
                Assert(false, "ArmySelectionChanged null-row guard is missing.");
                return;
            }
            int metaGuard = source.IndexOf("var beforeMeta = before?.Meta;", nullGuard, StringComparison.Ordinal);
            int ownerRead = source.IndexOf("old.OwnerEmpireIndex", rowRead, StringComparison.Ordinal);
            Assert(rowRead >= 0 && nullGuard > rowRead && metaGuard > nullGuard && ownerRead > metaGuard,
                "ArmySelectionChanged must fail closed on null rows and metadata before reading ownership or position.");
        });
    }
}
