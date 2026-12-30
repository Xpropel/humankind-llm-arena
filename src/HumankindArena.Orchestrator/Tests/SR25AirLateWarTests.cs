using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-25 migration checks: MR14/MR15/MR30 drop Python subprocess/file pins in favor of C#/C++17 ports,
/// Observer Program.cs clears CS8629, and all owned files obey strict hygiene gates.
/// </summary>
public static class SR25AirLateWarTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR25-OBS-1: MR14, MR15, and MR30 drop Python subprocesses and retired .py text readers", () =>
        {
            string root = FindRepoRoot();
            string mr14 = ReadRepo(root, "src/HumankindArena.Orchestrator/Tests/MR14AirManualsAndScenariosTests.cs");
            string mr15 = ReadRepo(root, "src/HumankindArena.Orchestrator/Tests/MR15ManualsStealthAndScenariosTests.cs");
            string mr30 = ReadRepo(root, "src/HumankindArena.Orchestrator/Tests/MR30FinalZeroFallbackAndPuritySealTests.cs");

            foreach (var (name, text) in new[] { ("MR14", mr14), ("MR15", mr15) })
            {
                Assert(!text.Contains("RunPython", StringComparison.Ordinal) &&
                       !text.Contains("ExtractPyScriptFromAllowlistCs", StringComparison.Ordinal) &&
                       !text.Contains("pyScript", StringComparison.Ordinal) &&
                       !text.Contains("probe.py", StringComparison.Ordinal) &&
                       !text.Contains("\"python3\"", StringComparison.Ordinal) &&
                       !text.Contains("\"python\"", StringComparison.Ordinal) &&
                       text.Contains("--fallback-audit", StringComparison.Ordinal) &&
                       text.Contains("--self-test", StringComparison.Ordinal),
                    name + " must migrate off Python subprocess probes onto FallbackAudit --self-test.");
            }
            Assert(mr14.Contains("RecordWatchCore.OwnActiveTradeTheftCount", StringComparison.Ordinal),
                "MR14 must check RecordWatchCore.OwnActiveTradeTheftCount directly.");

            Assert(!mr30.Contains("Audit-4SeatMatchRun.py", StringComparison.Ordinal) &&
                   !mr30.Contains("export_watch.py", StringComparison.Ordinal) &&
                   mr30.Contains("!buildScript.Contains(\"--include-python\"", StringComparison.Ordinal) &&
                   mr30.Contains("cmd_audit_run.cpp", StringComparison.Ordinal) &&
                   mr30.Contains("ExportWatchValidators.cs", StringComparison.Ordinal) &&
                   mr30.Contains("ReconcilePort.cs", StringComparison.Ordinal) &&
                   mr30.Contains("Directory.GetFiles(obsSrcDir, \"*.cs\")", StringComparison.Ordinal) &&
                   mr30.Contains("Directory.GetFiles(obsDir, \"*.py\").Length == 0", StringComparison.Ordinal) &&
                   mr30.Contains("ExpectedAllowlistSymbols", StringComparison.Ordinal),
                "MR30 must retarget Build-Arena/Audit/ExportWatch checks onto Observer C# modules with 0 .py and 4 allowlist entries.");
        });

        run("SR25-OBS-2: Observer Program.cs clears CS8629 on RunChronicle opening turn path", () =>
        {
            string root = FindRepoRoot();
            string prog = ReadRepo(root, "tools/Observer/Src/Program.cs");
            Assert(prog.Contains("if (!first.HasValue || !last.HasValue)", StringComparison.Ordinal) &&
                   prog.Contains("long firstTurn = first.Value, lastTurn = last.Value;", StringComparison.Ordinal) &&
                   prog.Contains("turn_{firstTurn:D4}", StringComparison.Ordinal) &&
                   !prog.Contains("turn_{first.Value:D4}", StringComparison.Ordinal),
                "Observer Program.cs must narrow nullable first/last before formatting turn path.");
        });

        run("SR25-OBS-3: SR-25 Air/LateWar/Observer owned files obey LF, zero BOM, caps, delimiters, and strict purity", () =>
        {
            string root = FindRepoRoot();
            var checks = new (string Rel, int MaxLines)[]
            {
                ("tools/Observer/Src/Program.cs", 500),
                ("src/HumankindArena.Orchestrator/Tests/MR14AirManualsAndScenariosTests.cs", 1000),
                ("src/HumankindArena.Orchestrator/Tests/MR15ManualsStealthAndScenariosTests.cs", 1000),
                ("src/HumankindArena.Orchestrator/Tests/MR30FinalZeroFallbackAndPuritySealTests.cs", 1000),
                ("src/HumankindArena.Orchestrator/Tests/SR25AirLateWarTests.cs", 1000)
            };
            string forbiddenPrefix = "sk-" + "st-";
            foreach (var (rel, maxLines) in checks)
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), rel + " must not have UTF-8 BOM.");
                Assert(!bytes.Contains((byte)'\r'), rel + " must use pure LF.");
                string raw = Encoding.UTF8.GetString(bytes);
                int lines = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= maxLines, $"{rel} has {lines} lines (>{maxLines}).");
                string stripped = StripCommentsAndStrings(raw);
                Assert(CountChars(stripped, '{', '}') == 0 && CountChars(stripped, '(', ')') == 0 && CountChars(stripped, '[', ']') == 0,
                    rel + " has unbalanced delimiters.");
                Assert(!Regex.IsMatch(stripped, @"catch\s*\{\s*\}") &&
                       !Regex.IsMatch(stripped, @"\?\?\s*0\b") &&
                       !Regex.IsMatch(stripped, @"(?<!Try)GetValue<\s*(?:int|long|double|decimal|bool|JsonElement)\s*>") &&
                       !raw.Contains("must" + "Purge", StringComparison.Ordinal) &&
                       !raw.Contains(forbiddenPrefix, StringComparison.Ordinal) &&
                       !Regex.IsMatch(stripped, @"\.GetValueOrDefault\s*\(\s*\)"),
                    rel + " violates strict hygiene gate.");
            }
        });
    }

    private static string ReadRepo(string root, string rel) =>
        File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)), Encoding.UTF8);

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from " + AppContext.BaseDirectory);
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|//[^\r\n]*|/\*[\s\S]*?\*/",
            m => m.Groups[1].Success ? "\"\"" : string.Empty);

    private static int CountChars(string code, char open, char close)
    {
        int depth = 0;
        foreach (char c in code)
        {
            if (c == open) depth++;
            else if (c == close) depth--;
        }
        return depth;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR25-AirLateWar assertion failed: " + message);
    }
}
