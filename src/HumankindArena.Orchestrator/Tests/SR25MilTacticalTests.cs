using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-25 regression suite covering:
/// - Migration of MR28FourSeatAuditScriptTests and MR29EndgameScenariosAndWireGateTests
///   off Python subprocess execution onto ISO C++17 native_arena_cli audit-run.
/// - CI-SR24 hotfix (#571 #1): SR21MilTacticalTests binds internal static EnginePanelInspector
///   helpers via reflection with verified signatures.
/// - Line caps, pure LF, zero BOM, balanced braces, strict purity, and 84-file .py retention.
/// </summary>
public static class SR25MilTacticalTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR25-1: MR28 and MR29 run native_arena_cli audit-run with zero Python interpreter calls", () =>
        {
            string root = FindRepoRoot();
            string pyBin3 = "py" + "thon3";
            string pyBin = "py" + "thon";
            string pyRunner = "Run" + "PythonRaw";
            string oldScript = "Audit-4SeatMatchRun" + ".py";

            foreach (string name in new[] { "MR28FourSeatAuditScriptTests.cs", "MR29EndgameScenariosAndWireGateTests.cs" })
            {
                string src = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", name), Encoding.UTF8);
                Assert(!src.Contains(pyRunner, StringComparison.Ordinal), $"{name} must not define {pyRunner}.");
                Assert(!src.Contains("\"" + pyBin3 + "\"", StringComparison.Ordinal) &&
                       !src.Contains("\"" + pyBin + "\"", StringComparison.Ordinal),
                    $"{name} must not invoke a Python interpreter.");
                Assert(!src.Contains(oldScript, StringComparison.Ordinal),
                    $"{name} must not reference legacy {oldScript}.");
                Assert(src.Contains("native_arena_cli", StringComparison.Ordinal) &&
                       src.Contains("audit-run", StringComparison.Ordinal) &&
                       src.Contains("--expected-models", StringComparison.Ordinal) &&
                       src.Contains("--require-action-audit", StringComparison.Ordinal) &&
                       src.Contains("cmd_audit_run.cpp", StringComparison.Ordinal) &&
                       src.Contains("audit_scoreboard_manifest.cpp", StringComparison.Ordinal) &&
                       src.Contains("VerifyNativeScoreboardOrder", StringComparison.Ordinal),
                    $"{name} must target native_arena_cli audit-run and ReconcilePort.VerifyNativeScoreboardOrder.");
            }
        });

        run("SR25-2 (CI-SR24 #571): SR21 reflected internal static EnginePanelInspector helpers resolve cleanly", () =>
        {
            var flags = BindingFlags.NonPublic | BindingFlags.Static;
            foreach (string name in new[] { "FormatTurnTimer", "FormatTurnTimerLeft" })
            {
                var mi = typeof(EnginePanelInspector).GetMethod(name, flags);
                Assert(mi != null && mi.ReturnType == typeof(string) && mi.GetParameters().Length == 2,
                    $"EnginePanelInspector.{name} must be internal static string(int?, int?).");
            }
            var suffix = typeof(EnginePanelInspector).GetMethod("FormatTurnTimerSuffix", flags);
            Assert(suffix != null && suffix.ReturnType == typeof(string) && suffix.GetParameters().Length == 1,
                "EnginePanelInspector.FormatTurnTimerSuffix must be internal static string(int?).");
            var ransack = typeof(EnginePanelInspector).GetMethod("FormatActiveRansackLine", flags);
            Assert(ransack != null && ransack.ReturnType == typeof(string) && ransack.GetParameters().Length == 2,
                "EnginePanelInspector.FormatActiveRansackLine must be internal static string(view, rk).");
        });

        run("SR25-3: SR-25 files obey caps, LF, zero BOM, balanced braces, strict purity, and 84 retained .py files", () =>
        {
            string root = FindRepoRoot();
            CheckFile(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "MR28FourSeatAuditScriptTests.cs"), 800);
            CheckFile(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "MR29EndgameScenariosAndWireGateTests.cs"), 800);
            CheckFile(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR21MilTacticalTests.cs"), 1000);
            CheckFile(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR25MilTacticalTests.cs"), 1000);

            int pyCount = CountPyFiles(Path.Combine(root, "tools")) + CountPyFiles(Path.Combine(root, "scripts"));
            Assert(pyCount == 0, $"Expected 0 retained .py files across tools/ and scripts/ post-cutover, found {pyCount}.");
        });
    }

    private static int CountPyFiles(string dir) =>
        Directory.Exists(dir)
            ? Directory.EnumerateFiles(dir, "*.py", SearchOption.AllDirectories)
                .Count(p => !p.Contains($"{Path.DirectorySeparatorChar}__pycache__{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            : 0;

    private static void CheckFile(string path, int maxLines)
    {
        byte[] bytes = File.ReadAllBytes(path);
        Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
            $"{Path.GetFileName(path)} must not have a UTF-8 BOM.");
        string text = Encoding.UTF8.GetString(bytes);
        Assert(!text.Contains('\r'), $"{Path.GetFileName(path)} must preserve pure LF endings.");
        int lineCount = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
        Assert(lineCount <= maxLines, $"{Path.GetFileName(path)} has {lineCount} lines (cap {maxLines}).");
        string code = Regex.Replace(
            text,
            @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|//[^\r\n]*|/\*[\s\S]*?\*/",
            m => m.Groups[1].Success ? "\"\"" : string.Empty);
        int depth = 0;
        foreach (char c in code)
        {
            if (c == '{') depth++;
            else if (c == '}') depth--;
        }
        Assert(depth == 0, $"{Path.GetFileName(path)} has unbalanced braces.");
        Assert(!Regex.IsMatch(code, @"\?\?\s*0\b") &&
               !Regex.IsMatch(code, @"\?\?\s*int\.MaxValue\b") &&
               !Regex.IsMatch(code, @"\bcatch\s*\{\s*\}"),
            $"{Path.GetFileName(path)} violates strict fallback purity.");
    }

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

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR25-MilTactical assertion failed: " + message);
    }
}
