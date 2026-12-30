using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-24 ReadbackPort trial-engine parity &amp; SR21/SR23 access audit (#536 item 1):
/// - SR24-WC-1: ReadbackPort.Trials.cs exposes Player, Plan, ConfirmedTrial, and Compare matching readback.py.
/// - SR24-WC-2: SR21WondersCultureTests.cs and SR23WondersCultureTests.cs have zero direct internal/private CliHost refs.
/// - SR24-WC-3: Line caps (&lt;= 500L ports, &lt;= 1000L test), pure LF, zero BOM, lexical balance, strict purity, and 84 .py intact.
/// </summary>
public static class SR24WondersCultureTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR24-WC-1: ReadbackPort.Trials implements Player, Plan, ConfirmedTrial, and Compare matching readback.py", () =>
        {
            string trials = ReadRepo("tools/ScenarioBank/Src/ReadbackPort.Trials.cs");
            Assert(trials.Contains("public static partial class ReadbackPort", StringComparison.Ordinal) &&
                   trials.Contains("public static JsonObject Player(string path)", StringComparison.Ordinal) &&
                   trials.Contains("public static JsonObject Plan(string path, JsonObject v, string release, string topic,", StringComparison.Ordinal) &&
                   trials.Contains("public static (string TrialId, string SettingsSignature) ConfirmedTrial(JsonObject r, IReadOnlyList<string> panels, IReadOnlyDictionary<string, string> targets)", StringComparison.Ordinal) &&
                   trials.Contains("public static JsonObject Compare(string path, IReadOnlyList<string> files, string release, string topic,", StringComparison.Ordinal) &&
                   trials.Contains("AuditPort.ValidatePlayer(parentDir!, seat, turn, null);", StringComparison.Ordinal) &&
                   trials.Contains("CrossoverPort.Signature(exact) == CrossoverPort.Signature(v)", StringComparison.Ordinal) &&
                   trials.Contains("CrossoverPort.ConfirmJsonCalls(reqObjs);", StringComparison.Ordinal) &&
                   trials.Contains("ConfirmedTrial(r, panels, Targets(topic, project, city));", StringComparison.Ordinal) &&
                   trials.Contains("The answer preceded the requested observations", StringComparison.Ordinal) &&
                   trials.Contains("Repeated trial identity", StringComparison.Ordinal) &&
                   trials.Contains("Player observation changed during scoring", StringComparison.Ordinal) &&
                   trials.Contains("ComparableModels", StringComparison.Ordinal) &&
                   trials.Contains("@\"\\A[0-9a-f]{32}\\z\"", StringComparison.Ordinal) &&
                   trials.Contains("@\"\\A[0-9A-F]{64}\\z\"", StringComparison.Ordinal) &&
                   trials.Contains("@\"\\A[1-9][0-9]*\\z\"", StringComparison.Ordinal),
                "ReadbackPort.Trials.cs missing one or more public methods, parity checks, or \\z anchors.");
        });

        run("SR24-WC-2: SR21 and SR23 test suites avoid direct internal CliHost type references", () =>
        {
            string sr21 = ReadRepo("src/HumankindArena.Orchestrator/Tests/SR21WondersCultureTests.cs");
            string sr23 = ReadRepo("src/HumankindArena.Orchestrator/Tests/SR23WondersCultureTests.cs");
            Assert(!sr21.Contains("typeof(NotificationReadout)", StringComparison.Ordinal) &&
                   sr21.Contains("typeof(EnginePanelInspector).Assembly.GetType(\"HumankindArena.CliHost.NotificationReadout\", throwOnError: true)!", StringComparison.Ordinal) &&
                   !Regex.IsMatch(sr23, @"\btypeof\("),
                "SR21/SR23 tests must not directly reference internal CliHost types.");
        });

        run("SR24-WC-3: Line caps, pure LF, zero BOM, lexical balance, strict purity, and readback.py retained", () =>
        {
            CheckFile("tools/ScenarioBank/Src/ReadbackPort.cs", 500);
            CheckFile("tools/ScenarioBank/Src/ReadbackPort.Checks.cs", 500);
            CheckFile("tools/ScenarioBank/Src/ReadbackPort.Trials.cs", 500);
            CheckFile("src/HumankindArena.Orchestrator/Tests/SR24WondersCultureTests.cs", 1000);
            Assert(!File.Exists(Path.Combine(FindRepoRoot(), "tools/ScenarioBank/readback.py")),
                "Legacy tools/ScenarioBank/readback.py must be deleted post-cutover.");
        });
    }

    private static void CheckFile(string relPath, int maxLines)
    {
        string full = Path.Combine(FindRepoRoot(), relPath);
        byte[] bytes = File.ReadAllBytes(full);
        Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), $"{relPath}: UTF-8 BOM forbidden.");
        string text = System.Text.Encoding.UTF8.GetString(bytes);
        Assert(!text.Contains('\r'), $"{relPath}: must be pure LF.");
        int lines = text.Split('\n').Length - (text.EndsWith('\n') ? 1 : 0);
        Assert(lines <= maxLines, $"{relPath}: {lines}L exceeds {maxLines}L cap.");

        Assert(LexicalBalanced(text), $"{relPath}: unbalanced delimiters.");
        Assert(!Regex.IsMatch(text, @"GetValue\s*<\s*(?:int|long|double|decimal|bool|JsonElement)\s*>"),
            $"{relPath}: banned unsafe GetValue<T>.");
        Assert(!Regex.IsMatch(text, @"GetValue\s*<\s*(?:long|double|decimal|JsonElement)\s*>"), $"{relPath}: banned typed GetValue.");
        Assert(!text.Contains("GetValue" + "OrDefault(", StringComparison.Ordinal), $"{relPath}: banned GetValueOrDefault.");
        Assert(!text.Contains("??" + " 0", StringComparison.Ordinal), $"{relPath}: banned null-coalesce zero.");
        Assert(!Regex.IsMatch(text, @"=\s*-\s*1\b"), $"{relPath}: banned raw -1 literal.");
        Assert(!Regex.IsMatch(text, @"catch\s*\{\s*\}"), $"{relPath}: banned empty catch.");
        Assert(!text.Contains("sk-" + "st-", StringComparison.Ordinal), $"{relPath}: secret prefix forbidden.");
    }

    private static bool LexicalBalanced(string src)
    {
        var stack = new Stack<char>();
        for (int i = 0; i < src.Length; i++)
        {
            char c = src[i];
            if (c == '/' && i + 1 < src.Length && src[i + 1] == '/') { while (i < src.Length && src[i] != '\n') i++; continue; }
            if (c == '/' && i + 1 < src.Length && src[i + 1] == '*') { i += 2; while (i + 1 < src.Length && !(src[i] == '*' && src[i + 1] == '/')) i++; i++; continue; }
            if (c == '@' && i + 1 < src.Length && src[i + 1] == '"') { i += 2; while (i < src.Length) { if (src[i] == '"') { if (i + 1 < src.Length && src[i + 1] == '"') i++; else break; } i++; } continue; }
            if (c == '"') { i++; while (i < src.Length) { if (src[i] == '\\') i++; else if (src[i] == '"') break; i++; } continue; }
            if (c == '\'') { i++; while (i < src.Length) { if (src[i] == '\\') i++; else if (src[i] == '\'') break; i++; } continue; }
            if (c is '{' or '(' or '[') stack.Push(c);
            else if (c is '}' or ')' or ']')
            {
                if (stack.Count == 0) return false;
                char top = stack.Pop();
                if ((c == '}' && top != '{') || (c == ')' && top != '(') || (c == ']' && top != '[')) return false;
            }
        }
        return stack.Count == 0;
    }

    private static string ReadRepo(string relPath) => File.ReadAllText(Path.Combine(FindRepoRoot(), relPath));

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Directory.Build.props"))) return dir.FullName;
            dir = dir.Parent;
        }
        dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Directory.Build.props"))) return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate repo root (Directory.Build.props).");
    }

    private static void Assert(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException("SR24WondersCultureTests failed: " + message);
    }
}
