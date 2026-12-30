using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-24 regression suite verifying retargeting of ScenarioBank test ports onto real production implementations:
/// - SR24-1: SbTestConsolePort calls ConsolePort.{ReadPlan, Lookup, ValidateTrialManifest, CheckOperationArgs}
///   with zero stale clone methods and includes SR-22 NBSP secret, eszett casefold, and sha256 newline assertions.
/// - SR24-2: SbTestSweepPort calls SweepPort.{ResolveGameExe, CheckHealthSnapshot, ValidateRecording, PlanJobs}
///   with zero stale clones and tests real CalibratePort.Verify existing-dir verification, null currentBuild, and file conflict.
/// - SR24-3: SbTestLabPort + SbTestLabPort.Part2 call CalibratePort.{SameFailedStart, CheckHeld, PrivateEnv,
///   ParseTurns, Inventory} and StudioPort.{CompilePage, Prepare} with zero local clones left.
/// - SR24-4: Line caps (&lt;= 500L ports, &lt;= 1000L test), pure LF, zero UTF-8 BOM, balanced delimiters, strict purity.
/// </summary>
public static class SR24EarlyProgressTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR24-1: SbTestConsolePort retargeted directly onto ConsolePort with zero stale clones", () =>
        {
            string src = ReadRepo("tools/ScenarioBank/Src/SbTestConsolePort.cs");
            Assert(src.Contains("ConsolePort.ReadPlan(", StringComparison.Ordinal) &&
                   src.Contains("ConsolePort.Lookup(", StringComparison.Ordinal) &&
                   src.Contains("ConsolePort.ValidateTrialManifest(", StringComparison.Ordinal) &&
                   src.Contains("ConsolePort.CheckOperationArgs(", StringComparison.Ordinal) &&
                   src.Contains("bearer\\u00a0secret", StringComparison.Ordinal) &&
                   src.Contains("casefold eszett duplicate key", StringComparison.Ordinal) &&
                   src.Contains("trailing newline in sha256.txt rejected", StringComparison.Ordinal),
                "SbTestConsolePort must call production ConsolePort and include SR-22 negative checks.");
            Assert(!src.Contains("ParseUniqueCaseInsensitive", StringComparison.Ordinal) &&
                   !src.Contains("private static JsonObject ReadPlan(", StringComparison.Ordinal) &&
                   !src.Contains("Lookup(string bankRoot", StringComparison.Ordinal) &&
                   !src.Contains("SR-13 hook", StringComparison.Ordinal),
                "SbTestConsolePort still contains stale duplicated validation helpers.");
        });

        run("SR24-2: SbTestSweepPort retargeted directly onto SweepPort with real existing-dir verification", () =>
        {
            string src = ReadRepo("tools/ScenarioBank/Src/SbTestSweepPort.cs");
            Assert(src.Contains("SweepPort.ResolveGameExe(", StringComparison.Ordinal) &&
                   src.Contains("SweepPort.CheckHealthSnapshot(", StringComparison.Ordinal) &&
                   src.Contains("SweepPort.ValidateRecording(", StringComparison.Ordinal) &&
                   src.Contains("SweepPort.PlanJobs(", StringComparison.Ordinal) &&
                   src.Contains("PairPort.BuildIdentity(opDoc)", StringComparison.Ordinal) &&
                   src.Contains("null currentBuild must fail closed", StringComparison.Ordinal) &&
                   src.Contains("mismatched currentBuild must reject", StringComparison.Ordinal) &&
                   src.Contains("regular file at turn_0004 must throw IOException", StringComparison.Ordinal),
                "SbTestSweepPort must call production SweepPort and verify existing turn_0003 with CalibratePort.Verify.");
            Assert(!src.Contains("private static string ResolveGameExe(", StringComparison.Ordinal) &&
                   !src.Contains("private static void ValidateRecording(", StringComparison.Ordinal) &&
                   !src.Contains("private static List<SweepJob> PlanJobs(", StringComparison.Ordinal) &&
                   !src.Contains("SR-13 hook", StringComparison.Ordinal),
                "SbTestSweepPort still contains stale duplicated SweepPort helpers.");
        });

        run("SR24-3: SbTestLabPort retargeted directly onto CalibratePort and StudioPort with zero local clones", () =>
        {
            string p1 = ReadRepo("tools/ScenarioBank/Src/SbTestLabPort.cs");
            string p2 = ReadRepo("tools/ScenarioBank/Src/SbTestLabPort.Part2.cs");
            Assert(!p1.Contains("SR-13 hook", StringComparison.Ordinal) &&
                   !p2.Contains("SR-13 hook", StringComparison.Ordinal) &&
                   !p2.Contains("private static bool SameFailedStart(", StringComparison.Ordinal) &&
                   !p2.Contains("private static void CheckHeld(", StringComparison.Ordinal) &&
                   !p2.Contains("private static Dictionary<string, string> PrivateEnv(", StringComparison.Ordinal) &&
                   !p2.Contains("private static HashSet<int> ParseTurns(", StringComparison.Ordinal) &&
                   !p2.Contains("Inventory(string sourceDir", StringComparison.Ordinal) &&
                   !p2.Contains("SafeJsonForHtml", StringComparison.Ordinal) &&
                   !p2.Contains("CompileEditorPage", StringComparison.Ordinal),
                "SbTestLabPort still contains stale local CalibratePort/StudioPort clones.");
            Assert(p2.Contains("CalibratePort.SameFailedStart(", StringComparison.Ordinal) &&
                   p2.Contains("CalibratePort.CheckHeld(", StringComparison.Ordinal) &&
                   p2.Contains("CalibratePort.PrivateEnv(", StringComparison.Ordinal) &&
                   p2.Contains("CalibratePort.ParseTurns(\"2147483647\")", StringComparison.Ordinal) &&
                   p2.Contains("CalibratePort.Inventory(", StringComparison.Ordinal) &&
                   p2.Contains("StudioPort.CompilePage(", StringComparison.Ordinal) &&
                   p2.Contains("StudioPort.Prepare(stIdx)", StringComparison.Ordinal) &&
                   p2.Contains("truthy non-array Seats", StringComparison.Ordinal),
                "SbTestLabPort.Part2 must invoke all real CalibratePort and StudioPort methods plus SR-22 regressions.");
        });

        run("SR24-4: Line caps, pure LF, zero UTF-8 BOM, lexical brace balance, and strict purity", () =>
        {
            var checks = new (string Rel, int MaxLines)[]
            {
                ("tools/ScenarioBank/Src/SbTestConsolePort.cs", 500),
                ("tools/ScenarioBank/Src/SbTestSweepPort.cs", 500),
                ("tools/ScenarioBank/Src/SbTestLabPort.cs", 500),
                ("tools/ScenarioBank/Src/SbTestLabPort.Part2.cs", 500),
                ("src/HumankindArena.Orchestrator/Tests/SR24EarlyProgressTests.cs", 1000)
            };
            string[] banned =
            {
                "?" + "? 0",
                "?" + "? int.MaxValue",
                "GetValueOrDefault" + "()",
                "sk-" + "st-"
            };
            var negOneAssign = new Regex(@"(?<![=!<>])=" + @"\s*-1\b");
            var emptyCatch = new Regex(@"catch\s*(?:\([^)]*\))?\s*\{\s*\}");
            var unsafeGetVal = new Regex(@"(?<!Try)GetValue<\s*(?:int|long|double|decimal|bool|JsonElement)\s*>\(");
            string root = FindRepoRoot();

            foreach (var (rel, maxLines) in checks)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"{rel} must not contain a UTF-8 BOM.");
                string text = File.ReadAllText(full);
                Assert(!text.Contains("\r", StringComparison.Ordinal), $"{rel} must use pure LF.");
                int lineCount = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lineCount <= maxLines, $"{rel} has {lineCount} lines, exceeding cap {maxLines}.");
                Assert(CheckBraceBalance(text) == 0, $"{rel} has unbalanced braces.");
                foreach (string token in banned)
                    Assert(!text.Contains(token, StringComparison.Ordinal), $"{rel} contains banned token {token}.");
                Assert(!negOneAssign.IsMatch(text), $"{rel} contains banned -1 assignment.");
                Assert(!emptyCatch.IsMatch(text), $"{rel} contains empty catch block.");
                Assert(!unsafeGetVal.IsMatch(text), $"{rel} contains unsafe GetValue<T>() call.");
            }
        });
    }

    private static string ReadRepo(string relPath) =>
        File.ReadAllText(Path.Combine(FindRepoRoot(), relPath.Replace('/', Path.DirectorySeparatorChar)));

    private static int CheckBraceBalance(string s)
    {
        int depth = 0, i = 0, n = s.Length;
        var interpStack = new Stack<(bool Verbatim, int EnterDepth)>();
        void ScanInterpolatedText(bool verbatim)
        {
            while (i < n)
            {
                char ch = s[i];
                if (ch == '{')
                {
                    if (i + 1 < n && s[i + 1] == '{') i += 2;
                    else { interpStack.Push((verbatim, depth)); depth++; i++; return; }
                }
                else if (ch == '"')
                {
                    if (verbatim && i + 1 < n && s[i + 1] == '"') i += 2;
                    else { i++; return; }
                }
                else if (!verbatim && ch == '\\') i += 2;
                else i++;
            }
        }
        while (i < n)
        {
            char c = s[i];
            if (c == '/' && i + 1 < n && s[i + 1] == '/') { while (i < n && s[i] != '\n') i++; }
            else if (c == '/' && i + 1 < n && s[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < n && !(s[i] == '*' && s[i + 1] == '/')) i++;
                i += 2;
            }
            else if ((c == '$' && i + 1 < n && s[i + 1] == '"') ||
                     (c == '$' && i + 2 < n && s[i + 1] == '@' && s[i + 2] == '"') ||
                     (c == '@' && i + 2 < n && s[i + 1] == '$' && s[i + 2] == '"'))
            {
                bool verbatim = (i + 1 < n && s[i + 1] == '@') || c == '@';
                i += verbatim ? 3 : 2;
                ScanInterpolatedText(verbatim);
            }
            else if (c == '@' && i + 1 < n && s[i + 1] == '"')
            {
                i += 2;
                while (i < n)
                {
                    if (s[i] == '"') { if (i + 1 < n && s[i + 1] == '"') i += 2; else { i++; break; } }
                    else i++;
                }
            }
            else if (c == '"' || c == '\'')
            {
                char q = c;
                i++;
                while (i < n) { if (s[i] == '\\') i += 2; else if (s[i] == q) { i++; break; } else i++; }
            }
            else if (c == '{') { depth++; i++; }
            else if (c == '}')
            {
                depth--;
                i++;
                if (interpStack.Count > 0 && depth == interpStack.Peek().EnterDepth)
                    ScanInterpolatedText(interpStack.Pop().Verbatim);
            }
            else i++;
        }
        return interpStack.Count == 0 ? depth : depth + interpStack.Count;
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
            throw new InvalidOperationException("SR24EarlyProgress assertion failed: " + message);
    }
}
